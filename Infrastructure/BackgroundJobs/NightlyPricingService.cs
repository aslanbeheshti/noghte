using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Infrastructure.BackgroundJobs
{
    /// <summary>
    /// snapshot شبانه: هر روز در ساعت تنظیم‌شده (پیش‌فرض ۰۶:۰۰ به وقت تهران، نه ساعت سرور)، اگر برای امروزِ تهران
    /// هنوز snapshotی ذخیره نشده، قیمت‌ها را محاسبه و با Source=Nightly ذخیره می‌کند.
    /// در هر روز فقط یک‌بار تلاش می‌شود؛ اگر شکست خورد، لاگ می‌شود و شب بعد دوباره تلاش می‌شود.
    /// اگر اپ بعد از ساعت اجرا بالا بیاید و امروز snapshot نداشته باشد، همان موقع اجرا می‌شود.
    /// </summary>
    public class NightlyPricingService : BackgroundService
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IPricingRunService _runs;
        private readonly ILogger<NightlyPricingService> _logger;
        private DateOnly? _lastAttempt;
        private DateOnly? _lastTransferAttempt;

        public NightlyPricingService(IServiceScopeFactory scopeFactory, IPricingRunService runs, ILogger<NightlyPricingService> logger)
        {
            _scopeFactory = scopeFactory;
            _runs = runs;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await TickAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "خطا در بررسی snapshot شبانه‌ی قیمت");
                }

                try
                {
                    await Task.Delay(PollInterval, stoppingToken);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }

        /// <summary>آیا الان (به وقت تهران) باید snapshot شبانه‌ی امروز امتحان شود؟</summary>
        internal static bool ShouldAttempt(DateTime nowTehran, bool enabled, TimeOnly runAt, DateOnly? lastAttempt)
        {
            if (!enabled) return false;
            var today = DateOnly.FromDateTime(nowTehran);
            if (lastAttempt == today) return false;
            return TimeOnly.FromDateTime(nowTehran) >= runAt;
        }

        internal async Task TickAsync(CancellationToken ct)
        {
            var now = TehranTime.Now();
            var today = DateOnly.FromDateTime(now);

            PricingSettings settings;
            using (var scope = _scopeFactory.CreateScope())
            {
                settings = await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetAsync(ct);
            }

            // دو مرحله با کلیدهای جدا: snapshot با «ذخیره‌ی خودکار شبانه»، فاکتور حواله با «صدور خودکار فاکتور حواله» + «از تاریخ».
            // اگر هر دو در یک نوبت اجرا شوند، snapshot اول است.
            if (ShouldAttempt(now, settings.NightlyEnabled, settings.NightlyTimeOfDay, _lastAttempt))
            {
                _lastAttempt = today;
                await SnapshotStepAsync(today, settings, ct);
            }

            if (ShouldAttempt(now, settings.TransferAutoIssueActive, settings.NightlyTimeOfDay, _lastTransferAttempt))
            {
                _lastTransferAttempt = today;
                await TransferStepAsync(today, settings, ct);
            }
        }

        /// <summary>
        /// بعد از snapshot: فاکتور حواله‌های انتقالِ واجد شرایطِ قبل از امروز (تهران) با کاربر system صادر می‌شود
        /// («صدور خودکار فاکتور حواله»، به «روش قیمت فاکتور حواله»). مسدودها فقط لاگ می‌شوند و در انتظار می‌مانند.
        /// </summary>
        internal async Task TransferStepAsync(DateOnly today, PricingSettings settings, CancellationToken ct)
        {
            if (!settings.TransferAutoIssue || settings.TransferAutoIssueFrom is not DateOnly autoFrom)
            {
                _logger.LogInformation("فاکتور حواله‌ی شبانه: «صدور خودکار فاکتور حواله» خاموش است یا «صدور خودکار از تاریخ» خالی است.");
                return;
            }
            if (!settings.IsErpConfigured || settings.ReferenceFacilityId == null)
            {
                _logger.LogWarning("فاکتور حواله‌ی شبانه: اتصال ERP یا انبار مرکزی تنظیم نشده؛ شب بعد دوباره تلاش می‌شود.");
                return;
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var transfers = scope.ServiceProvider.GetRequiredService<ITransferInvoiceService>();
                var result = await transfers.RunNightlyAsync(today, autoFrom, settings.TransferInvoiceMethod, ct);
                _logger.LogInformation("فاکتور حواله‌ی شبانه: {Issued} فاکتور صادر شد، {Skipped} حواله صادر نشد.", result.Issued.Count, result.Skipped.Count);
                foreach (var s in result.Skipped)
                    _logger.LogWarning("فاکتور حواله‌ی شبانه: حواله‌ی {Ref} صادر نشد (در انتظار می‌ماند): {Reason}", s.ReferenceNo, s.Reason);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogError(ex, "فاکتور حواله‌ی شبانه‌ی {Date} شکست خورد: {Message}. شب بعد دوباره تلاش می‌شود.",
                    today, ex is InvoiceException ie ? ie.Message : PricingRunService.DescribeError(ex));
            }
        }

        private async Task SnapshotStepAsync(DateOnly today, PricingSettings settings, CancellationToken ct)
        {
            using (var scope = _scopeFactory.CreateScope())
            {
                var snapshots = scope.ServiceProvider.GetRequiredService<ISnapshotService>();
                if (await snapshots.ExistsAsync(today, ct))
                {
                    _logger.LogInformation("snapshot شبانه: برای {Date} قبلاً قیمت ذخیره شده؛ کاری انجام نشد.", today);
                    return;
                }

                if (!settings.IsErpConfigured)
                {
                    _logger.LogWarning("snapshot شبانه: اتصال ERP تنظیم نشده؛ شب بعد دوباره تلاش می‌شود.");
                    return;
                }

                try
                {
                    _logger.LogInformation("snapshot شبانه: شروع محاسبه‌ی قیمت‌های {Date}", today);
                    var (result, meta) = await _runs.ComputeAsync(today, SnapshotSources.Nightly, "system", null, ct);

                    // ممکن است در حین محاسبه کاربری دستی ذخیره کرده باشد؛ ذخیره‌ی دستی را بازنویسی نمی‌کنیم
                    if (await snapshots.ExistsAsync(today, ct))
                    {
                        _logger.LogInformation("snapshot شبانه: در حین محاسبه، قیمت {Date} دستی ذخیره شد؛ نتیجه‌ی شبانه دور ریخته شد.", today);
                        return;
                    }

                    await snapshots.SaveAsync(result, meta, ct);
                    _logger.LogInformation("snapshot شبانه‌ی {Date} ذخیره شد ({Count} محصول).", today, result.Rows.Count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _logger.LogError(ex, "snapshot شبانه‌ی {Date} شکست خورد: {Message}. شب بعد دوباره تلاش می‌شود.",
                        today, PricingRunService.DescribeError(ex));
                }
            }
        }
    }
}
