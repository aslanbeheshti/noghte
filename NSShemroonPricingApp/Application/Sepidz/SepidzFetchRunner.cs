using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>وضعیت یک دریافت فروش (دستی یا شبانه) برای نوار پیشرفت UI.</summary>
    public class SepidzFetchJob
    {
        public Guid Id { get; } = Guid.NewGuid();
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        public string StartedBy { get; init; } = string.Empty;
        public DateTime StartedAt { get; } = DateTime.UtcNow;
        /// <summary>running / succeeded / failed</summary>
        public string State { get; set; } = "running";
        public int Total { get; set; }
        public int Done { get; set; }
        public DateOnly? Current { get; set; }
        public int Rows { get; set; }
        public string? Error { get; set; }
        public List<string> Unmapped { get; set; } = new();
        public DateTime? FinishedAt { get; set; }
        /// <summary>branch = «مقایسه فروش شعب»؛ items = «خلاصه فروش به تفکیک کالا» (فودکاست HIFO)</summary>
        public string Kind { get; init; } = SepidzFetchKinds.Branch;
        /// <summary>هشدارهای دریافت (روزهای ناموفق، ردیف‌های بی‌کد)؛ کار با هشدار همچنان succeeded است</summary>
        public List<string> Warnings { get; set; } = new();
    }

    public static class SepidzFetchKinds
    {
        public const string Branch = "branch";
        public const string Items = "items";
    }

    /// <summary>
    /// دریافت «فروش کالا» سپیدز (فودکاست HIFO) — همان نمونه‌ی <see cref="SepidzFetchRunner"/> و همان قفل سراسری،
    /// پس هیچ‌وقت هم‌زمان با دریافت فروش شعب وارد سپیدز نمی‌شود.
    /// </summary>
    public interface ISepidzItemFetchRunner
    {
        SepidzFetchJob? LatestItems { get; }
        /// <summary>دریافت items با این شناسه (کار نوع دیگر = null)</summary>
        SepidzFetchJob? GetItems(Guid id);
        (SepidzFetchJob? Job, string? Error) StartItems(DateOnly from, DateOnly to, string by);
        Task<SepidzFetchJob> RunItemsAsync(DateOnly from, DateOnly to, string by, CancellationToken ct);
    }

    public interface ISepidzFetchRunner
    {
        /// <summary>آخرین دریافت (در جریان یا تمام‌شده)</summary>
        SepidzFetchJob? Latest { get; }
        SepidzFetchJob? Get(Guid id);
        /// <summary>دریافت دستی در پس‌زمینه. اگر دریافت دیگری در جریان است → خطا (سپیدز یک نشست برای هر کاربر دارد).</summary>
        (SepidzFetchJob? Job, string? Error) Start(DateOnly from, DateOnly to, string by);
        /// <summary>دریافت هم‌زمان (شبانه): منتظر پایان دریافت دیگر می‌ماند.</summary>
        Task<SepidzFetchJob> RunAsync(DateOnly from, DateOnly to, string by, CancellationToken ct);
    }

    /// <summary>
    /// اجرای دریافت فروش سپیدز با یک قفل سراسری (دستی و شبانه هیچ‌وقت هم‌زمان وارد سپیدز نمی‌شوند).
    /// هر روز یک درخواست؛ upsert پس اجرای دوباره بی‌خطر است.
    /// </summary>
    public class SepidzFetchRunner : ISepidzFetchRunner, ISepidzItemFetchRunner
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<SepidzFetchRunner> _logger;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private readonly Dictionary<Guid, SepidzFetchJob> _jobs = new();
        private readonly object _sync = new();
        private SepidzFetchJob? _latest;
        private SepidzFetchJob? _latestItems;

        public SepidzFetchRunner(IServiceScopeFactory scopes, ILogger<SepidzFetchRunner> logger)
        {
            _scopes = scopes;
            _logger = logger;
        }

        public SepidzFetchJob? Latest { get { lock (_sync) return _latest; } }

        /// <summary>فقط دریافت‌های فروش شعب (endpoint وضعیت «دریافت فروش»)؛ دریافت کالا با <see cref="GetItems"/></summary>
        public SepidzFetchJob? Get(Guid id) { var j = Find(id); return j?.Kind == SepidzFetchKinds.Branch ? j : null; }

        private SepidzFetchJob? Find(Guid id) { lock (_sync) return _jobs.TryGetValue(id, out var j) ? j : null; }

        public SepidzFetchJob? LatestItems { get { lock (_sync) return _latestItems; } }

        public SepidzFetchJob? GetItems(Guid id) { var j = Find(id); return j?.Kind == SepidzFetchKinds.Items ? j : null; }

        public (SepidzFetchJob? Job, string? Error) StartItems(DateOnly from, DateOnly to, string by)
        {
            var err = SepidzSalesService.ValidateRange(from, to, TehranTime.Today());
            if (err != null) return (null, err);
            if (!_lock.Wait(0)) return (null, "دریافت دیگری از سپیدز در جریان است؛ تا پایان آن صبر کنید.");
            var job = NewJob(from, to, by, SepidzFetchKinds.Items);
            _ = Task.Run(async () =>
            {
                try { await ExecuteItemsAsync(job, CancellationToken.None); }
                finally { _lock.Release(); }
            });
            return (job, null);
        }

        public async Task<SepidzFetchJob> RunItemsAsync(DateOnly from, DateOnly to, string by, CancellationToken ct)
        {
            await _lock.WaitAsync(ct);
            try
            {
                var job = NewJob(from, to, by, SepidzFetchKinds.Items);
                await ExecuteItemsAsync(job, ct);
                return job;
            }
            finally { _lock.Release(); }
        }

        private async Task ExecuteItemsAsync(SepidzFetchJob job, CancellationToken ct)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<ISepidzItemSalesService>();
                var result = await svc.FetchRangeAsync(job.From, job.To, job.StartedBy, new SyncProgress(job), ct);
                job.Done = result.Days; job.Rows = result.Rows; job.Current = null; job.Unmapped = result.Unmapped; job.Warnings = result.Warnings;
                job.State = "succeeded";
                _logger.LogInformation("دریافت فروش کالای سپیدز {From}..{To}: {Days} روز، {Rows} ردیف.", job.From, job.To, result.Days, result.Rows);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // لغو (خاموش شدن سرور و …): کار «در جریان» نماند
                job.State = "failed";
                job.Error = "لغو شد";
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                job.State = "failed";
                job.Error = ex is SepidzException se ? se.Message : "دریافت فروش کالای سپیدز با خطای داخلی متوقف شد.";
                _logger.LogWarning(ex, "دریافت فروش کالای سپیدز {From}..{To} ناموفق بود: {Message}", job.From, job.To, job.Error);
            }
            finally
            {
                job.FinishedAt = DateTime.UtcNow;
            }
        }

        private SepidzFetchJob NewJob(DateOnly from, DateOnly to, string by, string kind = SepidzFetchKinds.Branch)
        {
            var job = new SepidzFetchJob { From = from, To = to, StartedBy = by, Total = Math.Max(0, to.DayNumber - from.DayNumber + 1), Kind = kind };
            lock (_sync)
            {
                _jobs[job.Id] = job;
                if (kind == SepidzFetchKinds.Items) _latestItems = job; else _latest = job;
                // فقط چند دریافت آخر نگه داشته می‌شوند
                foreach (var old in _jobs.Values.Where(j => j.State != "running").OrderByDescending(j => j.StartedAt).Skip(20).ToList())
                    _jobs.Remove(old.Id);
            }
            return job;
        }

        public (SepidzFetchJob? Job, string? Error) Start(DateOnly from, DateOnly to, string by)
        {
            var err = SepidzSalesService.ValidateRange(from, to, TehranTime.Today());
            if (err != null) return (null, err);
            if (!_lock.Wait(0)) return (null, "دریافت فروش دیگری در جریان است؛ تا پایان آن صبر کنید.");
            var job = NewJob(from, to, by);
            _ = Task.Run(async () =>
            {
                try { await ExecuteAsync(job, CancellationToken.None); }
                finally { _lock.Release(); }
            });
            return (job, null);
        }

        public async Task<SepidzFetchJob> RunAsync(DateOnly from, DateOnly to, string by, CancellationToken ct)
        {
            await _lock.WaitAsync(ct);
            try
            {
                var job = NewJob(from, to, by);
                await ExecuteAsync(job, ct);
                return job;
            }
            finally { _lock.Release(); }
        }

        private async Task ExecuteAsync(SepidzFetchJob job, CancellationToken ct)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<ISepidzSalesService>();
                var result = await svc.FetchRangeAsync(job.From, job.To, job.StartedBy, new SyncProgress(job), ct);
                job.Done = result.Days; job.Rows = result.Rows; job.Current = null; job.Unmapped = result.Unmapped;
                job.State = "succeeded";
                _logger.LogInformation("دریافت فروش سپیدز {From}..{To}: {Days} روز، {Rows} ردیف.", job.From, job.To, result.Days, result.Rows);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // لغو (خاموش شدن سرور و …): کار «در جریان» نماند
                job.State = "failed";
                job.Error = "لغو شد";
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                job.State = "failed";
                job.Error = ex is SepidzException se ? se.Message : "دریافت فروش سپیدز با خطای داخلی متوقف شد.";
                // پیام SepidzException آدرس و رمز ندارد؛ جزئیات فنی فقط در لاگ سرور
                _logger.LogWarning(ex, "دریافت فروش سپیدز {From}..{To} ناموفق بود: {Message}", job.From, job.To, job.Error);
            }
            finally
            {
                job.FinishedAt = DateTime.UtcNow;
            }
        }

        /// <summary>گزارش پیشرفت هم‌زمان (بدون SynchronizationContext)</summary>
        private sealed class SyncProgress : IProgress<SepidzFetchProgress>
        {
            private readonly SepidzFetchJob _job;
            public SyncProgress(SepidzFetchJob job) => _job = job;
            public void Report(SepidzFetchProgress p) { _job.Done = p.Done; _job.Total = p.Total; _job.Current = p.Current; _job.Rows = p.Rows; }
        }
    }
}
