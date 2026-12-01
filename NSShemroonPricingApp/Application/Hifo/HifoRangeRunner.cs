using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>
    /// جایگاه‌های سقف هم‌زمانی محاسبه‌ی HIFO (همان سقف اجرای تک‌روزه). HIFO بازه‌ای برای هر روز یک جایگاه می‌گیرد
    /// تا از سقف رد نشود؛ اگر پر بود منتظر می‌ماند.
    /// </summary>
    public interface IHifoRunSlots
    {
        bool TryAcquireSlot();
        void ReleaseSlot();
    }

    public interface IHifoRangeRunner
    {
        PricingRangeJob? Latest { get; }
        PricingRangeJob? Get(Guid id);

        /// <summary>
        /// HIFO بازه‌ای را در پس‌زمینه شروع می‌کند. خطای اعتبارسنجی یا اتصال ERP ناقص → Error.
        /// اگر کار دیگری در جریان است، همان کار با AlreadyRunning=true برمی‌گردد.
        /// </summary>
        Task<(PricingRangeJob? Job, string? Error, bool AlreadyRunning)> StartAsync(DateOnly from, DateOnly to, bool recompute, string by, CancellationToken ct = default);

        /// <summary>
        /// درخواست توقف: روزِ در حال محاسبه تمام و ذخیره می‌شود؛ انتظار برای جایگاه سقف قطع می‌شود
        /// و روزهای باقی‌مانده «لغو شد» می‌شوند.
        /// </summary>
        PricingRangeJob? Cancel(Guid id, string by);
    }

    /// <summary>محاسبه‌ی موتور برای یک روز با مسیر HIFO (در تست‌ها جایگزین می‌شود).</summary>
    internal delegate Task<(PricingRunResult Result, SnapshotMeta Meta)> HifoDayCompute(IServiceProvider services, DateOnly date, string createdBy,
        IProgress<PricingProgress>? progress, CancellationToken ct);

    /// <summary>
    /// HIFO بازه‌ای: هر روز جدا (قدیمی‌ترین اول) با همان مسیر اجرای تک‌روزه (ComputeInScopeAsync با computeHifo + Fill)
    /// محاسبه و با HifoStore.SaveAsync ذخیره می‌شود؛ پس اجرای ذخیره‌شده‌ی هر روز همان «محاسبه + ذخیره»ی دستی است.
    /// Singleton؛ هر بار فقط یک کار؛ برای هر روز scope جدید. حالت‌ها و شکل نمایش همان قیمت‌گذاری بازه‌ای است.
    /// </summary>
    public class HifoRangeRunner : IHifoRangeRunner
    {
        private const int KeepJobs = 20;
        internal const string NoRowsMessage = "هیچ کالایی محاسبه نشد؛ برای این روز چیزی ذخیره نشد.";
        internal const string WaitingSlotMessage = "در انتظار پایان محاسبه‌ی HIFO دیگر…";

        private readonly IServiceScopeFactory _scopes;
        private readonly IHifoRunSlots _slots;
        private readonly ILogger<HifoRangeRunner> _logger;
        private readonly IHostApplicationLifetime? _lifetime;
        private readonly HifoDayCompute _compute;
        private readonly object _sync = new();
        private readonly Dictionary<Guid, PricingRangeJob> _jobs = new();
        private PricingRangeJob? _latest;

        /// <summary>فاصله‌ی بررسی دوباره‌ی جایگاه آزاد وقتی سقف پر است.</summary>
        internal TimeSpan SlotWait { get; set; } = TimeSpan.FromSeconds(1);

        public HifoRangeRunner(IServiceScopeFactory scopes, IHifoRunSlots slots, ILogger<HifoRangeRunner> logger,
            IHostApplicationLifetime? lifetime = null)
            : this(scopes, slots, logger, lifetime, DefaultCompute)
        {
        }

        internal HifoRangeRunner(IServiceScopeFactory scopes, IHifoRunSlots slots, ILogger<HifoRangeRunner> logger,
            IHostApplicationLifetime? lifetime, HifoDayCompute compute)
        {
            _scopes = scopes;
            _slots = slots;
            _logger = logger;
            _lifetime = lifetime;
            _compute = compute;
        }

        private static Task<(PricingRunResult Result, SnapshotMeta Meta)> DefaultCompute(IServiceProvider services, DateOnly date, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct)
            => PricingRunService.ComputeInScopeAsync(services, date, SnapshotSources.Manual, createdBy, computeHifo: true, progress, ct);

        public PricingRangeJob? Latest { get { lock (_sync) return _latest; } }

        public PricingRangeJob? Get(Guid id) { lock (_sync) return _jobs.TryGetValue(id, out var j) ? j : null; }

        public async Task<(PricingRangeJob? Job, string? Error, bool AlreadyRunning)> StartAsync(DateOnly from, DateOnly to, bool recompute, string by, CancellationToken ct = default)
        {
            var err = PricingRangeRunner.ValidateRange(from, to, TehranTime.Today());
            if (err != null) return (null, err, false);

            using (var scope = _scopes.CreateScope())
            {
                var settings = await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetAsync(ct);
                if (!settings.IsErpConfigured) return (null, PricingRangeRunner.ErpNotConfiguredMessage, false);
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
                job.Completion = Task.Run(() => ExecuteAsync(job));
            }
            _logger.LogInformation("HIFO بازه‌ای {From}..{To} توسط {User} شروع شد (محاسبه‌ی مجدد: {Recompute}).", from, to, by, recompute);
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
                _logger.LogInformation("HIFO بازه‌ای {From}..{To} (شروع توسط {StartedBy}) توسط {User} متوقف شد.", job.From, job.To, job.StartedBy, by);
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
                        day.Status = r.Status; day.Message = r.Message; day.Items = r.Items; day.HasWarnings = r.HasWarnings; day.SavedRunId = r.SavedRunId;
                        job.Done++;
                    }
                }
            }
            catch (Exception ex)
            {
                fault = "HIFO بازه‌ای با خطای داخلی متوقف شد: " + PricingRunService.DescribeError(ex);
                _logger.LogError(ex, "HIFO بازه‌ای {From}..{To} با خطای داخلی متوقف شد.", job.From, job.To);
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
                        : job.CancelledBy != null || job.Days.Any(d => d.Status == RangeDayStatuses.Cancelled) ? RangeJobStates.Cancelled
                        : RangeJobStates.Done;
                    job.FinishedAt = DateTime.UtcNow;
                }
                _logger.LogInformation("HIFO بازه‌ای {From}..{To} توسط {User} پایان یافت ({State}).", job.From, job.To, job.StartedBy, job.State);
            }
        }

        private readonly record struct DayResult(string Status, string Message, int Items = 0, bool HasWarnings = false, int? SavedRunId = null);

        private static Task<int?> SavedIdAsync(IServiceProvider services, DateOnly date)
            => services.GetRequiredService<AppDbContext>().HifoRuns.AsNoTracking().Where(r => r.RunDate == date)
                .OrderByDescending(r => r.Id).Select(r => (int?)r.Id).FirstOrDefaultAsync(CancellationToken.None);

        /// <summary>یک روز: رد (قبلاً ذخیره شده) / گرفتن جایگاه سقف / محاسبه / ذخیره (بدون token؛ روز محاسبه‌شده کامل ذخیره می‌شود).</summary>
        private async Task<DayResult> RunDayAsync(PricingRangeJob job, DateOnly date, CancellationToken ct)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IHifoStore>();

                if (!job.Recompute && await store.ExistsAsync(date, ct))
                    return new DayResult(RangeDayStatuses.Skipped, "قبلاً ذخیره شده", SavedRunId: await SavedIdAsync(scope.ServiceProvider, date));

                // سقف هم‌زمانی HIFO: تا آزاد شدن جایگاه منتظر می‌مانیم (توقف کاربر انتظار را قطع می‌کند)
                var waiting = false;
                while (!_slots.TryAcquireSlot())
                {
                    if (!waiting)
                    {
                        waiting = true;
                        lock (job.Sync) { if (!ct.IsCancellationRequested) job.DayMessage = WaitingSlotMessage; }
                    }
                    await Task.Delay(SlotWait, ct);
                }

                try
                {
                    var progress = new InlineProgress(p =>
                    {
                        if (ct.IsCancellationRequested) return; // «در حال توقف…» پاک نشود
                        lock (job.Sync) { job.DayMessage = p.Message; job.DayDone = p.Done; job.DayTotal = p.Total; }
                    });
                    // «توقف» کاربر روزِ در حال محاسبه را قطع نمی‌کند (روز جاری تمام و ذخیره می‌شود)؛ فقط خاموش شدن برنامه
                    var (result, meta) = await _compute(scope.ServiceProvider, date, job.StartedBy, progress, _lifetime?.ApplicationStopping ?? CancellationToken.None);

                    if (result.Rows.Count == 0)
                        return new DayResult(RangeDayStatuses.Failed, NoRowsMessage);

                    var state = new HifoRunState { Date = date, StartedBy = job.StartedBy };
                    HifoRunService.Fill(state, result, meta);

                    HifoRun? saved;
                    try
                    {
                        // بررسی «قبلاً ذخیره شده» داخل تراکنش SaveAsync؛ replace فقط با «محاسبه‌ی مجدد»
                        saved = await store.SaveAsync(state, job.StartedBy, replace: job.Recompute, CancellationToken.None);
                    }
                    catch (DbUpdateException) when (!job.Recompute)
                    {
                        // ذخیره‌ی هم‌زمان همان روز (ایندکس یکتای RunDate) فقط وقتی آن روز واقعاً ذخیره شده باشد؛ خطای دیگر → «ناموفق»
                        if (!await store.ExistsAsync(date, CancellationToken.None)) throw;
                        saved = null;
                    }
                    if (saved == null)
                        return new DayResult(RangeDayStatuses.Skipped, "در حین محاسبه ذخیره شد", SavedRunId: await SavedIdAsync(scope.ServiceProvider, date));

                    state.Saved = true;
                    var raw = state.Rows!.Count(r => !r.IsProduct);
                    var prod = state.Rows!.Count(r => r.IsProduct);
                    var message = raw + " ماده اولیه و " + prod + " محصول ذخیره شد";
                    var warn = state.RunWarnings.Count > 0;
                    if (warn) message += " — هشدار: " + string.Join("؛ ", state.RunWarnings);
                    return new DayResult(RangeDayStatuses.Saved, message, state.Rows!.Count, warn, saved.Id);
                }
                finally
                {
                    _slots.ReleaseSlot();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return new DayResult(RangeDayStatuses.Cancelled, "لغو شد");
            }
            catch (OperationCanceledException ex)
            {
                _logger.LogWarning(ex, "HIFO بازه‌ای: روز {Date} به‌دلیل پایان زمان انتظار متوقف شد.", date);
                return new DayResult(RangeDayStatuses.Failed, PricingRangeRunner.TimeoutMessage);
            }
            catch (ObjectDisposedException ex)
            {
                _logger.LogWarning(ex, "HIFO بازه‌ای: روز {Date} به‌دلیل توقف برنامه لغو شد.", date);
                try { job.Cts.Cancel(); } catch (ObjectDisposedException) { }
                return new DayResult(RangeDayStatuses.Cancelled, PricingRangeRunner.ShutdownMessage);
            }
            catch (Exception ex)
            {
                var message = PricingRunService.DescribeError(ex);
                _logger.LogWarning(ex, "HIFO بازه‌ای: روز {Date} ناموفق بود: {Message}", date, message);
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
