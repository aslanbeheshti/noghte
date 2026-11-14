using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Services
{
    /// <summary>دوره‌ی یک گزارش: ماه شمسی کامل یا بازه‌ی دلخواه (روزهای تهران).</summary>
    public sealed record ErpStatusPeriod(string Type, DateOnly From, DateOnly To)
    {
        public string Key => Type + "|" + ErpStatusReportComputer.Iso(From) + "|" + ErpStatusReportComputer.Iso(To);
    }

    /// <summary>دوره‌ها، ذخیره و خواندن گزارش‌های «وضعیت ERP» (dbo.ErpStatusReports). ERP اینجا خوانده نمی‌شود.</summary>
    public static class ErpStatusReportStore
    {
        public const int MaxRangeDays = 366;
        public static readonly DateOnly MinDate = new(2000, 1, 1);
        public static readonly DateOnly MaxDate = new(2100, 12, 31);
        private static readonly PersianCalendar Persian = new();
        internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        /// <summary>اول و آخر ماه شمسی‌ای که day در آن است.</summary>
        public static (DateOnly From, DateOnly To) JalaliMonthOf(DateOnly day)
        {
            var dt = day.ToDateTime(TimeOnly.MinValue);
            var y = Persian.GetYear(dt);
            var m = Persian.GetMonth(dt);
            var first = DateOnly.FromDateTime(Persian.ToDateTime(y, m, 1, 0, 0, 0, 0));
            return (first, first.AddDays(Persian.GetDaysInMonth(y, m) - 1));
        }

        /// <summary>
        /// اعتبارسنجی دوره. month: from باید اول و to آخر همان ماه شمسی باشد. range: from ≤ to و حداکثر ۳۶۶ روز.
        /// دوره‌ای که هنوز شروع نشده پذیرفته نیست. خطا = پیام فارسی.
        /// </summary>
        public static (ErpStatusPeriod? Period, string? Error) Resolve(string? type, string? from, string? to, DateOnly today)
        {
            type = (type ?? ErpStatusPeriodTypes.Month).Trim().ToLowerInvariant();
            if (type != ErpStatusPeriodTypes.Month && type != ErpStatusPeriodTypes.Range) return (null, "نوع دوره معتبر نیست (month یا range).");
            if (!DateOnly.TryParseExact(from ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ||
                !DateOnly.TryParseExact(to ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                return (null, "تاریخ‌های دوره معتبر نیست.");
            // بیرون از بازه‌ی تقویم شمسی دات‌نت (و هر تاریخ بی‌معنا) → 400، نه استثنا
            if (f < MinDate || t > MaxDate) return (null, "تاریخ‌های دوره باید بین ۲۰۰۰-۰۱-۰۱ و ۲۱۰۰-۱۲-۳۱ باشند.");
            if (f > t) return (null, "«از تاریخ» بعد از «تا تاریخ» است.");
            if (f > today) return (null, "این دوره هنوز شروع نشده است.");
            if (type == ErpStatusPeriodTypes.Month)
            {
                var (mf, mt) = JalaliMonthOf(f);
                if (mf != f || mt != t) return (null, "دوره‌ی ماهانه باید از اول تا آخر یک ماه شمسی باشد.");
            }
            else if (t.DayNumber - f.DayNumber + 1 > MaxRangeDays) return (null, "حداکثر " + MaxRangeDays + " روز در هر گزارش.");
            return (new ErpStatusPeriod(type, f, t), null);
        }

        public static Task<ErpStatusReport?> FindAsync(AppDbContext db, ErpStatusPeriod p, CancellationToken ct = default)
            => db.ErpStatusReports.FirstOrDefaultAsync(r => r.PeriodType == p.Type && r.PeriodFrom == p.From && r.PeriodTo == p.To, ct);

        /// <summary>
        /// گزارش مبنای Δ کاشی‌ها: ماهانه → گزارش ذخیره‌شده‌ی ماه قبل؛ بازه → هر گزارش ذخیره‌شده (ماه مقدم) که دقیقاً روز قبل از شروع این دوره تمام می‌شود.
        /// </summary>
        public static async Task<ErpStatusReport?> PreviousAsync(AppDbContext db, ErpStatusPeriod p, CancellationToken ct = default)
        {
            var end = p.From.AddDays(-1);
            var list = await db.ErpStatusReports.AsNoTracking().Where(r => r.PeriodTo == end && r.Payload != null).ToListAsync(ct);
            if (p.Type == ErpStatusPeriodTypes.Month) return list.FirstOrDefault(r => r.PeriodType == ErpStatusPeriodTypes.Month);
            return list.OrderBy(r => r.PeriodType == ErpStatusPeriodTypes.Month ? 0 : 1).ThenByDescending(r => r.PeriodTo.DayNumber - r.PeriodFrom.DayNumber).FirstOrDefault();
        }

        public static ErpStatusPayload? Read(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<ErpStatusPayload>(json, Json); }
            catch (JsonException) { return null; }
        }

        public static string Write(ErpStatusPayload p) => JsonSerializer.Serialize(p, Json);

        /// <summary>مبالغ (جمع صورتحساب‌ها) فقط برای Admin و Finance (همان قاعده‌ی Roles.CanSeeMarkup)؛ برای بقیه حذف می‌شوند.</summary>
        public static ErpStatusPayload ForRole(ErpStatusPayload p, string? role)
        {
            if (Roles.CanSeeMarkup(role)) return p;
            p.HasAmounts = false;
            foreach (var d in p.OtherDocs) d.ConfirmedAmount = null;
            foreach (var n in p.FlowDiagram?.Nodes ?? new()) n.Amount = null;
            return p;
        }

        /// <summary>اجرا را «در جریان» علامت می‌زند (Payload قبلی دست نمی‌خورد).</summary>
        public static async Task MarkRunningAsync(AppDbContext db, ErpStatusPeriod p, string by, CancellationToken ct = default)
        {
            var row = await FindAsync(db, p, ct);
            if (row == null)
            {
                row = new ErpStatusReport { PeriodType = p.Type, PeriodFrom = p.From, PeriodTo = p.To };
                db.ErpStatusReports.Add(row);
            }
            row.Status = ErpStatusReportStatuses.Running;
            row.Error = null;
            row.StartedAt = DateTime.UtcNow;
            row.StartedBy = Trim(by, 100);
            await db.SaveChangesAsync(ct);
        }

        /// <summary>نتیجه‌ی موفق: Payload قبلی → PreviousPayload، نتیجه‌ی تازه جایگزین.</summary>
        public static async Task SaveDoneAsync(AppDbContext db, ErpStatusPeriod p, ErpStatusPayload payload, CancellationToken ct = default)
        {
            var row = await FindAsync(db, p, ct);
            if (row == null)
            {
                row = new ErpStatusReport { PeriodType = p.Type, PeriodFrom = p.From, PeriodTo = p.To };
                db.ErpStatusReports.Add(row);
            }
            if (row.Payload != null)
            {
                row.PreviousPayload = row.Payload;
                row.PreviousComputedAt = row.ComputedAt;
            }
            row.Payload = Write(payload);
            row.ComputedAt = payload.ComputedAt;
            row.ComputedBy = Trim(payload.ComputedBy, 100);
            row.Status = ErpStatusReportStatuses.Done;
            row.Error = null;
            await db.SaveChangesAsync(ct);
        }

        /// <summary>اجرای ناموفق: فقط Status و Error؛ گزارش ذخیره‌شده‌ی قبلی همچنان نمایش داده می‌شود.</summary>
        public static async Task SaveFailedAsync(AppDbContext db, ErpStatusPeriod p, string error, CancellationToken ct = default)
        {
            var row = await FindAsync(db, p, ct);
            if (row == null)
            {
                row = new ErpStatusReport { PeriodType = p.Type, PeriodFrom = p.From, PeriodTo = p.To };
                db.ErpStatusReports.Add(row);
            }
            row.Status = ErpStatusReportStatuses.Failed;
            row.Error = Trim(error, 1000);
            await db.SaveChangesAsync(ct);
        }

        private static string Trim(string? s, int max) => s == null ? string.Empty : s.Length <= max ? s : s[..max];
    }

    // ======================================================================= اجرای پس‌زمینه

    public sealed class ErpStatusJob
    {
        public Guid Id { get; } = Guid.NewGuid();
        public ErpStatusPeriod Period { get; init; } = new(ErpStatusPeriodTypes.Month, default, default);
        public string StartedBy { get; init; } = string.Empty;
        public DateTime StartedAt { get; init; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; set; }
        public volatile string Status = RunStatuses.Running;
        public volatile string Message = "در صف اجرا…";
        public int Done;
        public int Total;
    }

    public interface IErpStatusReportRunService
    {
        /// <summary>شروع محاسبه‌ی پس‌زمینه؛ همان دوره در جریان → همان کار (درخواست دوم به آن می‌پیوندد).</summary>
        ErpStatusJob Start(ErpStatusPeriod period, string startedBy);
        ErpStatusJob? Get(Guid id);
        /// <summary>کار در جریان همین دوره (یا null)</summary>
        ErpStatusJob? Running(ErpStatusPeriod period);
    }

    /// <summary>
    /// اجرای پس‌زمینه‌ی «گزارش وضعیت ERP» (Singleton؛ الگوی HifoModel2RunService): هر اجرا scope خودش، حداکثر ۲۰ دقیقه،
    /// یک اجرا برای هر دوره. نتیجه در dbo.ErpStatusReports ذخیره می‌شود؛ خطا و پایان مهلت با پیام فارسی «ناموفق» ثبت می‌شوند.
    /// </summary>
    public sealed class ErpStatusReportRunService : IErpStatusReportRunService
    {
        public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(20);
        private static readonly TimeSpan Retention = TimeSpan.FromHours(3);
        public const string TimeoutMessage = "محاسبه‌ی گزارش وضعیت ERP بیش از ۲۰ دقیقه طول کشید و متوقف شد؛ دوباره امتحان کنید.";
        public const string BusyMessage = "چند گزارش وضعیت ERP هم‌اکنون در حال محاسبه است؛ کمی بعد دوباره امتحان کنید.";
        private const int MaxConcurrentRuns = 2;

        private readonly ConcurrentDictionary<Guid, ErpStatusJob> _jobs = new();
        private readonly object _startLock = new();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<ErpStatusReportRunService> _logger;
        private readonly Func<DateOnly> _today;

        public ErpStatusReportRunService(IServiceScopeFactory scopeFactory, ILogger<ErpStatusReportRunService> logger, Func<DateOnly>? today = null)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _today = today ?? TehranTime.Today;
        }

        public ErpStatusJob Start(ErpStatusPeriod period, string startedBy)
        {
            var job = new ErpStatusJob { Period = period, StartedBy = startedBy };
            lock (_startLock)
            {
                Cleanup();
                var same = _jobs.Values.FirstOrDefault(j => j.Status == RunStatuses.Running && j.Period.Key == period.Key);
                if (same != null) return same;
                if (_jobs.Values.Count(j => j.Status == RunStatuses.Running) >= MaxConcurrentRuns) throw new PricingException(BusyMessage);
                _jobs[job.Id] = job;
            }
            var progress = new InlineProgress(p =>
            {
                job.Message = p.Message;
                Volatile.Write(ref job.Done, p.Done);
                Volatile.Write(ref job.Total, p.Total);
            });

            _ = Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(Timeout);
                var ct = cts.Token;
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var sp = scope.ServiceProvider;
                    var db = sp.GetRequiredService<AppDbContext>();
                    await ErpStatusReportStore.MarkRunningAsync(db, period, startedBy, ct);
                    var settingsService = sp.GetRequiredService<ISettingsService>();
                    var settings = await settingsService.GetAsync(ct);
                    var connection = settingsService.GetConnection(settings)
                        ?? throw new PricingException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).");
                    var reader = sp.GetRequiredService<IErpClientFactory>().CreateReader(connection);
                    var branchFacilities = await db.Branches.AsNoTracking().Where(b => b.ErpFacilityId != null).Select(b => b.ErpFacilityId!.Value).ToListAsync(ct);
                    var payload = await ErpStatusReportComputer.ComputeAsync(reader, new ErpStatusComputeOptions
                    {
                        PeriodType = period.Type,
                        From = period.From,
                        To = period.To,
                        Today = _today(),
                        TypeRaw = settings.TypeRaw,
                        TypeSemi = settings.TypeSemi,
                        TypeFinal = settings.TypeFinal,
                        LateTransferDays = settings.ErpStatusLateTransferDays,
                        Flows = settings.ErpStatusFlowsOrDefault,
                        FlowsDefault = settings.ErpStatusFlows == null,
                        CentralFacilityId = settings.ReferenceFacilityId,
                        BranchFacilityIds = branchFacilities.ToHashSet(),
                        By = startedBy
                    }, progress, ct);
                    await ErpStatusReportStore.SaveDoneAsync(db, period, payload, ct);
                    job.Message = "گزارش محاسبه و ذخیره شد" + (payload.Warnings.Count > 0 ? " (" + payload.Warnings.Count.ToString(CultureInfo.InvariantCulture) + " هشدار)." : ".");
                    job.FinishedAt = DateTime.UtcNow;
                    job.Status = RunStatuses.Succeeded;
                }
                catch (Exception ex)
                {
                    var timedOut = cts.IsCancellationRequested && ex is OperationCanceledException;
                    _logger.LogWarning("محاسبه‌ی گزارش وضعیت ERP شکست خورد ({Type}{Timeout})", ex.GetType().Name, timedOut ? "، پایان مهلت" : "");
                    var msg = timedOut ? TimeoutMessage : PricingRunService.DescribeError(ex);
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        await ErpStatusReportStore.SaveFailedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), period, msg);
                    }
                    catch (Exception saveEx)
                    {
                        _logger.LogWarning("ثبت خطای گزارش وضعیت ERP ناموفق بود ({Type})", saveEx.GetType().Name);
                    }
                    job.Message = msg;
                    job.FinishedAt = DateTime.UtcNow;
                    job.Status = RunStatuses.Failed;
                }
            });
            return job;
        }

        public ErpStatusJob? Get(Guid id)
        {
            Cleanup();
            return _jobs.TryGetValue(id, out var j) ? j : null;
        }

        public ErpStatusJob? Running(ErpStatusPeriod period)
            => _jobs.Values.FirstOrDefault(j => j.Status == RunStatuses.Running && j.Period.Key == period.Key);

        private void Cleanup()
        {
            var now = DateTime.UtcNow;
            foreach (var kv in _jobs)
            {
                var j = kv.Value;
                var remove = j.Status == RunStatuses.Running
                    ? j.StartedAt < now - Timeout - Retention
                    : (j.FinishedAt ?? j.StartedAt) < now - Retention;
                if (remove) _jobs.TryRemove(kv.Key, out _);
            }
        }

        private sealed class InlineProgress : IProgress<PricingProgress>
        {
            private readonly Action<PricingProgress> _handler;
            public InlineProgress(Action<PricingProgress> handler) => _handler = handler;
            public void Report(PricingProgress value) => _handler(value);
        }
    }
}
