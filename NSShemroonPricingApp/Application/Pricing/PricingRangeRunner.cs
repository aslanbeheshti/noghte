using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Pricing
{
    public static class RangeJobStates
    {
        public const string Running = "running";
        public const string Done = "done";
        public const string Cancelled = "cancelled";
        public const string Failed = "failed";
    }

    public static class RangeDayStatuses
    {
        public const string Pending = "pending";
        public const string Running = "running";
        public const string Saved = "saved";
        public const string Skipped = "skipped";
        public const string Failed = "failed";
        public const string Cancelled = "cancelled";
    }

    /// <summary>نتیجه‌ی یک روز از قیمت‌گذاری بازه‌ای.</summary>
    public class PricingRangeDay
    {
        public DateOnly Date { get; init; }
        public string Status { get; set; } = RangeDayStatuses.Pending;
        public string Message { get; set; } = string.Empty;
        public int Items { get; set; }
        /// <summary>ذخیره شد ولی محاسبه هشدار سراسری (RunWarnings) داشت.</summary>
        public bool HasWarnings { get; set; }
        /// <summary>فقط HIFO بازه‌ای: شناسه‌ی اجرای ذخیره‌شده‌ی این روز (ذخیره شد، یا رد شد چون قبلاً ذخیره بود). قیمت‌گذاری بازه‌ای همیشه null.</summary>
        public int? SavedRunId { get; set; }
    }

    /// <summary>نمای فقط‌خواندنی (کپی) از یک کار بازه‌ای برای API.</summary>
    public record PricingRangeJobView(
        Guid Id, DateOnly From, DateOnly To, bool Recompute, string StartedBy, DateTime StartedAt, DateTime? FinishedAt,
        string State, int Total, int Done, DateOnly? Current, int DayDone, int DayTotal, string DayMessage,
        IReadOnlyList<PricingRangeDay> Days, string? CancelledBy);

    /// <summary>وضعیت یک «قیمت‌گذاری بازه‌ای» (فقط در حافظه).</summary>
    public class PricingRangeJob
    {
        internal readonly object Sync = new();
        internal readonly CancellationTokenSource Cts = new();

        public Guid Id { get; } = Guid.NewGuid();
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        public bool Recompute { get; init; }
        public string StartedBy { get; init; } = string.Empty;
        public DateTime StartedAt { get; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; internal set; }
        public string State { get; internal set; } = RangeJobStates.Running;
        public int Total { get; init; }
        public int Done { get; internal set; }
        public DateOnly? Current { get; internal set; }
        public int DayDone { get; internal set; }
        public int DayTotal { get; internal set; }
        public string DayMessage { get; internal set; } = string.Empty;
        public string? CancelledBy { get; internal set; }
        internal List<PricingRangeDay> Days { get; } = new();

        /// <summary>پایان اجرای پس‌زمینه (برای تست‌ها).</summary>
        public Task Completion { get; internal set; } = Task.CompletedTask;

        public PricingRangeJobView View()
        {
            lock (Sync)
            {
                return new PricingRangeJobView(Id, From, To, Recompute, StartedBy, StartedAt, FinishedAt, State, Total, Done, Current,
                    DayDone, DayTotal, DayMessage,
                    Days.Select(d => new PricingRangeDay { Date = d.Date, Status = d.Status, Message = d.Message, Items = d.Items, HasWarnings = d.HasWarnings, SavedRunId = d.SavedRunId }).ToList(),
                    CancelledBy);
            }
        }
    }

    public interface IPricingRangeRunner
    {
        PricingRangeJob? Latest { get; }
        PricingRangeJob? Get(Guid id);

        /// <summary>
        /// کار بازه‌ای را در پس‌زمینه شروع می‌کند. خطای اعتبارسنجی یا اتصال ERP ناقص → Error.
        /// اگر کار دیگری در جریان است، همان کار با AlreadyRunning=true برمی‌گردد.
        /// </summary>
        Task<(PricingRangeJob? Job, string? Error, bool AlreadyRunning)> StartAsync(DateOnly from, DateOnly to, bool recompute, string by, CancellationToken ct = default);

        /// <summary>درخواست توقف: روز جاری از طریق token لغو می‌شود و روزهای باقی‌مانده «لغو شد» می‌شوند.</summary>
        PricingRangeJob? Cancel(Guid id, string by);
    }

    /// <summary>
    /// قیمت‌گذاری بازه‌ای: روزها یکی‌یکی (قدیمی‌ترین اول) با همان ComputeAsync و SnapshotService.SaveAsync ذخیره‌ی دستی.
    /// Singleton؛ هر بار فقط یک کار؛ برای هر روز scope جدید.
    /// </summary>
    public class PricingRangeRunner : IPricingRangeRunner
    {
        public const int MaxRangeDays = 31;
        private const int KeepJobs = 20;
        internal const string ErpNotConfiguredMessage = "اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).";
        internal const string NoRowsMessage = "هیچ محصولی محاسبه نشد؛ برای این روز چیزی ذخیره نشد.";
        internal const string TimeoutMessage = "محاسبه به‌دلیل پایان زمان انتظار ERP متوقف شد.";
        internal const string ShutdownMessage = "برنامه در حال توقف بود؛ لغو شد.";

        private readonly IServiceScopeFactory _scopes;
        private readonly IPricingRunService _runs;
        private readonly ILogger<PricingRangeRunner> _logger;
        private readonly IHostApplicationLifetime? _lifetime;
        private readonly object _sync = new();
        private readonly Dictionary<Guid, PricingRangeJob> _jobs = new();
        private PricingRangeJob? _latest;

        public PricingRangeRunner(IServiceScopeFactory scopes, IPricingRunService runs, ILogger<PricingRangeRunner> logger,
            IHostApplicationLifetime? lifetime = null)
        {
            _scopes = scopes;
            _runs = runs;
            _logger = logger;
            _lifetime = lifetime;
        }

        public PricingRangeJob? Latest { get { lock (_sync) return _latest; } }

        public PricingRangeJob? Get(Guid id) { lock (_sync) return _jobs.TryGetValue(id, out var j) ? j : null; }

        public static string? ValidateRange(DateOnly from, DateOnly to, DateOnly today)
        {
            if (from > to) return "«از تاریخ» بعد از «تا تاریخ» است.";
            if (to > today) return "قیمت روزهای آینده قابل محاسبه نیست؛ «تا تاریخ» نمی‌تواند بعد از امروز باشد.";
            if (to.DayNumber - from.DayNumber + 1 > MaxRangeDays) return "بازه حداکثر " + MaxRangeDays + " روز می‌تواند باشد.";
            return null;
        }

        public async Task<(PricingRangeJob? Job, string? Error, bool AlreadyRunning)> StartAsync(DateOnly from, DateOnly to, bool recompute, string by, CancellationToken ct = default)
        {
            var err = ValidateRange(from, to, TehranTime.Today());
            if (err != null) return (null, err, false);

            // همان بررسی snapshot شبانه: بدون اتصال ERP همه‌ی روزها شکست می‌خورند، پس اصلاً شروع نمی‌کنیم
            using (var scope = _scopes.CreateScope())
            {
                var settings = await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetAsync(ct);
                if (!settings.IsErpConfigured) return (null, ErpNotConfiguredMessage, false);
            }

            PricingRangeJob job;
            lock (_sync)
            {
                if (_latest is { State: RangeJobStates.Running } running) return (running, null, true);

                job = new PricingRangeJob { From = from, To = to, Recompute = recompute, StartedBy = by, Total = to.DayNumber - from.DayNumber + 1 };
                for (var d = from; d <= to; d = d.AddDays(1)) job.Days.Add(new PricingRangeDay { Date = d });
                _jobs[job.Id] = job;
                _latest = job;
                foreach (var old in _jobs.Values.Where(j => j.State != RangeJobStates.Running).OrderByDescending(j => j.StartedAt).Skip(KeepJobs).ToList())
                {
                    _jobs.Remove(old.Id);
                    old.Cts.Dispose();
                }
                // داخل قفل: تا شروع واقعی، کار دوم همین کار را می‌بیند
                job.Completion = Task.Run(() => ExecuteAsync(job));
            }
            return (job, null, false);
        }

        public PricingRangeJob? Cancel(Guid id, string by)
        {
            var job = Get(id);
            if (job == null) return null;
            var cancelled = false;
            lock (job.Sync)
            {
                if (job.State == RangeJobStates.Running && !job.Cts.IsCancellationRequested)
                {
                    job.CancelledBy = by;
                    job.DayMessage = "در حال توقف…";
                    try { job.Cts.Cancel(); cancelled = true; } catch (ObjectDisposedException) { }
                }
            }
            if (cancelled)
                _logger.LogInformation("قیمت‌گذاری بازه‌ای {From}..{To} (شروع توسط {StartedBy}) توسط {User} متوقف شد.", job.From, job.To, job.StartedBy, by);
            return job;
        }

        private async Task ExecuteAsync(PricingRangeJob job)
        {
            var ct = job.Cts.Token;
            string? fault = null;
            using var stopping = _lifetime?.ApplicationStopping.Register(() =>
            {
                try { job.Cts.Cancel(); } catch (ObjectDisposedException) { }
            });
            try
            {
                foreach (var day in job.Days)
                {
                    if (ct.IsCancellationRequested) break;
                    lock (job.Sync)
                    {
                        job.Current = day.Date;
                        job.DayDone = 0; job.DayTotal = 0; job.DayMessage = "در حال شروع…";
                        day.Status = RangeDayStatuses.Running;
                    }

                    var r = await RunDayAsync(job, day.Date, ct);
                    lock (job.Sync)
                    {
                        day.Status = r.Status; day.Message = r.Message; day.Items = r.Items; day.HasWarnings = r.HasWarnings;
                        job.Done++;
                    }
                }
            }
            catch (Exception ex)
            {
                // نباید رخ دهد (هر روز خطای خودش را می‌گیرد)؛ روزهای باقی‌مانده «ناموفق» می‌شوند نه «لغو شد»
                fault = "قیمت‌گذاری بازه‌ای با خطای داخلی متوقف شد: " + PricingRunService.DescribeError(ex);
                _logger.LogError(ex, "قیمت‌گذاری بازه‌ای {From}..{To} با خطای داخلی متوقف شد.", job.From, job.To);
            }
            finally
            {
                lock (job.Sync)
                {
                    foreach (var d in job.Days.Where(d => d.Status is RangeDayStatuses.Pending or RangeDayStatuses.Running))
                    {
                        d.Status = fault != null ? RangeDayStatuses.Failed : RangeDayStatuses.Cancelled;
                        d.Message = fault ?? "لغو شد";
                    }
                    job.Current = null;
                    job.DayDone = 0; job.DayTotal = 0; job.DayMessage = string.Empty;
                    job.State = fault != null ? RangeJobStates.Failed
                        : job.Days.Any(d => d.Status == RangeDayStatuses.Cancelled) ? RangeJobStates.Cancelled
                        : RangeJobStates.Done;
                    job.FinishedAt = DateTime.UtcNow;
                }
                _logger.LogInformation("قیمت‌گذاری بازه‌ای {From}..{To} توسط {User} پایان یافت ({State}).", job.From, job.To, job.StartedBy, job.State);
            }
        }

        private readonly record struct DayResult(string Status, string Message, int Items = 0, bool HasWarnings = false);

        /// <summary>یک روز: همان الگوی snapshot شبانه (رد / محاسبه / بررسی دوباره / ذخیره)، با منبع Manual.</summary>
        private async Task<DayResult> RunDayAsync(PricingRangeJob job, DateOnly date, CancellationToken ct)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var snapshots = scope.ServiceProvider.GetRequiredService<ISnapshotService>();

                if (!job.Recompute && await snapshots.ExistsAsync(date, ct))
                    return new DayResult(RangeDayStatuses.Skipped, "قبلاً ذخیره شده");

                var progress = new InlineProgress(p =>
                {
                    if (ct.IsCancellationRequested) return; // «در حال توقف…» پاک نشود
                    lock (job.Sync) { job.DayMessage = p.Message; job.DayDone = p.Done; job.DayTotal = p.Total; }
                });
                var (result, meta) = await _runs.ComputeAsync(date, SnapshotSources.Manual, job.StartedBy, progress, ct);

                if (result.Rows.Count == 0)
                    return new DayResult(RangeDayStatuses.Failed, NoRowsMessage);

                // محاسبه تمام شده: بررسی دوباره و ذخیره بدون token (روز جاری کامل می‌شود)
                if (!job.Recompute && await snapshots.ExistsAsync(date, CancellationToken.None))
                    return new DayResult(RangeDayStatuses.Skipped, "در حین محاسبه ذخیره شد");

                var snapshot = await snapshots.SaveAsync(result, meta, CancellationToken.None);
                var message = snapshot.Items.Count + " محصول ذخیره شد";
                var warn = result.RunWarnings.Count > 0;
                if (warn) message += " — هشدار: " + string.Join("؛ ", result.RunWarnings);
                return new DayResult(RangeDayStatuses.Saved, message, snapshot.Items.Count, warn);
            }
            catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
            {
                return new DayResult(RangeDayStatuses.Cancelled, PricingRunService.DescribeError(ex));
            }
            catch (OperationCanceledException ex)
            {
                // token کار لغو نشده: پایان زمان انتظار (مثلاً HttpClient)، نه توقف کاربر
                _logger.LogWarning(ex, "قیمت‌گذاری بازه‌ای: روز {Date} به‌دلیل پایان زمان انتظار متوقف شد.", date);
                return new DayResult(RangeDayStatuses.Failed, TimeoutMessage);
            }
            catch (ObjectDisposedException ex)
            {
                // توقف برنامه: سرویس‌ها dispose شده‌اند؛ مثل لغو رفتار می‌کنیم تا روزهای بعد هم «لغو شد» شوند
                _logger.LogWarning(ex, "قیمت‌گذاری بازه‌ای: روز {Date} به‌دلیل توقف برنامه لغو شد.", date);
                try { job.Cts.Cancel(); } catch (ObjectDisposedException) { }
                return new DayResult(RangeDayStatuses.Cancelled, ShutdownMessage);
            }
            catch (Exception ex)
            {
                var message = PricingRunService.DescribeError(ex);
                _logger.LogWarning(ex, "قیمت‌گذاری بازه‌ای: روز {Date} ناموفق بود: {Message}", date, message);
                return new DayResult(RangeDayStatuses.Failed, message);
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
