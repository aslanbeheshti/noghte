using System.Collections.Concurrent;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Pricing
{
    public static class RunStatuses
    {
        public const string Running = "Running";
        public const string Succeeded = "Succeeded";
        public const string Failed = "Failed";
    }

    /// <summary>وضعیت یک اجرای پس‌زمینه (فقط در حافظه؛ تا ذخیره نشود چیزی در دیتابیس نیست).</summary>
    public class PricingRun
    {
        public Guid Id { get; } = Guid.NewGuid();
        public DateOnly Date { get; init; }
        public string StartedBy { get; init; } = string.Empty;
        public DateTime StartedAt { get; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; set; }

        public volatile string Status = RunStatuses.Running;
        public volatile string Message = "در صف اجرا…";
        public int Done;
        public int Total;

        public PricingRunResult? Result { get; set; }
        public SnapshotMeta? Meta { get; set; }
        public bool Saved { get; set; }
    }

    public interface IPricingRunService
    {
        /// <summary>یک اجرای پس‌زمینه شروع می‌کند و بلافاصله برمی‌گرداند (پیگیری با Get).</summary>
        PricingRun Start(DateOnly date, string startedBy);

        PricingRun? Get(Guid id);

        /// <summary>اجرای همگام (برای snapshot شبانه).</summary>
        Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct);
    }

    /// <summary>
    /// اجرای قیمت‌گذاری در پس‌زمینه با گزارش پیشرفت. Singleton؛ برای هر اجرا scope جدید می‌سازد.
    /// </summary>
    public class PricingRunService : IPricingRunService
    {
        private static readonly TimeSpan RunRetention = TimeSpan.FromHours(3);
        private const int MaxConcurrentRuns = 3;

        private readonly ConcurrentDictionary<Guid, PricingRun> _runs = new();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<PricingRunService> _logger;

        public PricingRunService(IServiceScopeFactory scopeFactory, ILogger<PricingRunService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public PricingRun Start(DateOnly date, string startedBy)
        {
            Cleanup();
            if (_runs.Values.Count(r => r.Status == RunStatuses.Running) >= MaxConcurrentRuns)
                throw new PricingException("چند محاسبه هم‌اکنون در حال اجراست؛ کمی بعد دوباره امتحان کنید.");

            var run = new PricingRun { Date = date, StartedBy = startedBy };
            _runs[run.Id] = run;

            var progress = new InlineProgress(p =>
            {
                run.Message = p.Message;
                Volatile.Write(ref run.Done, p.Done);
                Volatile.Write(ref run.Total, p.Total);
            });

            _ = Task.Run(async () =>
            {
                try
                {
                    var (result, meta) = await ComputeAsync(date, SnapshotSources.Manual, startedBy, progress, CancellationToken.None);
                    run.Result = result;
                    run.Meta = meta;
                    run.Message = $"{result.Rows.Count} محصول محاسبه شد.";
                    run.Status = RunStatuses.Succeeded;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "اجرای قیمت‌گذاری {Date} شکست خورد", date);
                    run.Message = DescribeError(ex);
                    run.Status = RunStatuses.Failed;
                }
                finally
                {
                    run.FinishedAt = DateTime.UtcNow;
                }
            });

            return run;
        }

        public PricingRun? Get(Guid id) => _runs.TryGetValue(id, out var r) ? r : null;

        public async Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            using var scope = _scopeFactory.CreateScope();
            return await ComputeInScopeAsync(scope.ServiceProvider, date, source, createdBy, computeHifo: false, progress, ct);
        }

        /// <summary>
        /// ساخت گزینه‌های موتور از تنظیمات و اجرای آن (مشترک بین قیمت‌گذاری روز و ماژول HIFO، تا هر دو یک مسیر داده داشته باشند).
        /// computeHifo فقط مسیر داخلی HIFO موتور را روشن می‌کند؛ قیمت‌گذاری روز همیشه false می‌دهد.
        /// </summary>
        internal static async Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeInScopeAsync(IServiceProvider services, DateOnly date,
            string source, string createdBy, bool computeHifo, IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            var settingsService = services.GetRequiredService<ISettingsService>();
            var factory = services.GetRequiredService<IErpClientFactory>();

            var settings = await settingsService.GetAsync(ct);
            var connection = settingsService.GetConnection(settings)
                ?? throw new PricingException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).");

            var reader = factory.CreateReader(connection);

            // منبع «محاسبه داخل اپ»: کش فاکتورهای خرید (فقط فاکتورهای جدید/تغییرکرده از ERP خوانده می‌شوند)
            // و فی اولین انبارگردانی ایمپورت‌شده برای انبار مبنا. منبع ERP هیچ‌کدام را لازم ندارد.
            var priceSource = PriceSources.IsValid(settings.PriceSource) ? settings.PriceSource : PriceSources.App;
            PurchaseInvoiceIndex? invoices = null;
            IReadOnlyDictionary<int, decimal>? openingFees = null;
            var unreadInvoices = 0;
            var invoiceListUnavailable = false;
            if (priceSource == PriceSources.App)
            {
                var cache = services.GetRequiredService<IPurchaseInvoiceCacheService>();
                var refreshed = await cache.RefreshAsync(reader, progress, ct);
                invoices = refreshed.Index;
                unreadInvoices = refreshed.Failed;
                invoiceListUnavailable = refreshed.ListUnavailable;
                if (settings.ReferenceFacilityId is int facilityId)
                    openingFees = await services.GetRequiredService<IOpeningBalanceStore>().LoadFeesAsync(facilityId, ct);
            }

            var engine = new PricingEngine(reader, new PricingEngineOptions
            {
                PriceSource = priceSource,
                Invoices = invoices,
                OpeningFees = openingFees,
                Date = date,
                Today = TehranTime.Today(),
                FacilityId = settings.ReferenceFacilityId,
                FixedPeriodId = settings.PeriodId,
                TypeRaw = settings.TypeRaw,
                TypeSemi = settings.TypeSemi,
                TypeFinal = settings.TypeFinal,
                MultiVariantRule = settings.MultiVariantRule,
                MaxConcurrency = 6,
                ComputeHifo = computeHifo,
                // «کالاهای بی‌هزینه»: روز، بازه، شبانه و HIFO همه از همین‌جا
                ZeroCostCodes = ZeroCostCodeList.ToSet(settings.ZeroCostCodes),
                // «کالاهای حذف‌شده از BOM»: ردیف‌های BOM با این کدها در هیچ لایه‌ای حساب نمی‌شوند
                BomExcludedCodes = ZeroCostCodeList.ToSet(settings.BomExcludedCodes)
            });

            var result = await engine.RunAsync(progress, ct);
            if (invoiceListUnavailable) result.RunWarnings.Add(PricingWarnings.InvoiceListUnavailable);
            if (unreadInvoices > 0) result.RunWarnings.Add(PricingWarnings.InvoicesUnreadable(unreadInvoices));
            var meta = new SnapshotMeta
            {
                Source = source,
                CreatedBy = createdBy,
                FacilityId = settings.ReferenceFacilityId,
                FacilityTitle = settings.ReferenceFacilityTitle,
                MultiVariantRule = settings.MultiVariantRule
            };
            return (result, meta);
        }

        /// <summary>پیام فارسی قابل‌فهم برای کاربر از خطای اجرا.</summary>
        public static string DescribeError(Exception ex)
        {
            if (ex is AggregateException agg && agg.InnerException != null) ex = agg.GetBaseException();
            return ex switch
            {
                PricingException pe => pe.Message,
                ErpException { StatusCode: 401 } e => "ورود به ERP ناموفق بود؛ نام کاربری و رمز ERP را در تنظیمات بررسی کنید. (" + e.Message + ")",
                ErpException { StatusCode: 403 } => "کاربر ERP به این داده‌ها دسترسی ندارد.",
                ErpException { StatusCode: 0 } e => "ERP در دسترس نیست: " + e.Message,
                ErpException { StatusCode: >= 500 } e => "ERP با خطای سرور پاسخ داد: " + e.Message,
                ErpException e => "خطای ERP: " + e.Message,
                OperationCanceledException => "محاسبه لغو شد.",
                _ => "خطای غیرمنتظره در محاسبه: " + ex.Message
            };
        }

        private void Cleanup()
        {
            var cutoff = DateTime.UtcNow - RunRetention;
            foreach (var kv in _runs)
            {
                if (kv.Value.Status != RunStatuses.Running && kv.Value.StartedAt < cutoff) _runs.TryRemove(kv.Key, out _);
            }
        }

        /// <summary>Progress بدون SynchronizationContext (به‌روزرسانی فوری وضعیت).</summary>
        private sealed class InlineProgress : IProgress<PricingProgress>
        {
            private readonly Action<PricingProgress> _handler;
            public InlineProgress(Action<PricingProgress> handler) => _handler = handler;
            public void Report(PricingProgress value) => _handler(value);
        }
    }
}
