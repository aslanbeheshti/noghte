using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSShemroonPricingApp.Infrastructure.BackgroundJobs
{
    /// <summary>
    /// دریافت شبانه‌ی فروش دیروزِ شعب از سپیدز (کنار NightlyPricingService، به وقت تهران): هر روز یک‌بار بعد از
    /// «ساعت دریافت شبانه» (پیش‌فرض ۰۵:۰۰)، اگر کلید روشن و اتصال تنظیم شده باشد. upsert است، پس تکرار بی‌خطر است.
    /// با دریافت دستی یک قفل مشترک دارد (ISepidzFetchRunner)؛ شکست فقط لاگ می‌شود و شب بعد دوباره امتحان می‌شود.
    /// </summary>
    public class SepidzNightlyService : BackgroundService
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

        private readonly IServiceScopeFactory _scopes;
        private readonly ISepidzFetchRunner _runner;
        private readonly ILogger<SepidzNightlyService> _logger;
        private DateOnly? _lastAttempt;

        public SepidzNightlyService(IServiceScopeFactory scopes, ISepidzFetchRunner runner, ILogger<SepidzNightlyService> logger)
        {
            _scopes = scopes;
            _runner = runner;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await TickAsync(TehranTime.Now(), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { _logger.LogError(ex, "خطا در بررسی دریافت شبانه‌ی فروش سپیدز"); }

                try { await Task.Delay(PollInterval, stoppingToken); }
                catch (TaskCanceledException) { break; }
            }
        }

        /// <returns>روزی که دریافت شد، یا null</returns>
        internal async Task<DateOnly?> TickAsync(DateTime nowTehran, CancellationToken ct)
        {
            SepidzSettings s;
            using (var scope = _scopes.CreateScope())
                s = await scope.ServiceProvider.GetRequiredService<ISepidzSettingsService>().GetAsync(ct);

            if (!NightlyPricingService.ShouldAttempt(nowTehran, s.NightlyEnabled && s.IsConfigured, s.NightlyTimeOfDay, _lastAttempt))
                return null;
            var today = DateOnly.FromDateTime(nowTehran);
            _lastAttempt = today;
            var yesterday = today.AddDays(-1);
            var job = await _runner.RunAsync(yesterday, yesterday, "system", ct);
            if (job.State == "succeeded")
                _logger.LogInformation("دریافت شبانه‌ی فروش سپیدز {Day}: {Rows} شعبه.", yesterday, job.Rows);
            else
                _logger.LogWarning("دریافت شبانه‌ی فروش سپیدز {Day} ناموفق بود: {Error}. شب بعد دوباره تلاش می‌شود (یا دستی «دریافت فروش»).", yesterday, job.Error);

            // گام «فروش کالا» برای فودکاست HIFO (فقط اگر سرویسش ثبت شده باشد)، حتی اگر فروش شعب امشب ناموفق بود (اتصال تنظیم شده است):
            // هر روزِ ۷ روز اخیر (تا دیروز) که هیچ ردیف فروش کالا برای شعب نگاشت‌شده ندارد، زیر همان قفل مشترک
            if (_runner is ISepidzItemFetchRunner items)
            {
                List<DateOnly>? missing;
                using (var scope = _scopes.CreateScope())
                {
                    var svc = scope.ServiceProvider.GetService<ISepidzItemSalesService>();
                    var start = yesterday.AddDays(-(ItemBackfillDays - 1));
                    missing = svc == null ? null : await svc.MissingDaysAsync(start, yesterday, ct);
                    // + روزهایی که فروش کالا دارند ولی بخش «فروش به تفکیک کانال» یک شعبه‌شان ناموفق ماند (دریافت دوباره بی‌خطر است)
                    if (missing != null) missing = missing.Union(await svc!.ChannelMissingDaysAsync(start, yesterday, ct)).ToList();
                }
                foreach (var (from, to) in Contiguous(missing ?? new List<DateOnly>()))
                {
                    var itemJob = await items.RunItemsAsync(from, to, "system", ct);
                    if (itemJob.State == "succeeded")
                        _logger.LogInformation("دریافت شبانه‌ی فروش کالای سپیدز {From}..{To}: {Rows} ردیف. {Warnings}", from, to, itemJob.Rows, string.Join(" ", itemJob.Warnings));
                    else
                        _logger.LogWarning("دریافت شبانه‌ی فروش کالای سپیدز {From}..{To} ناموفق بود: {Error}.", from, to, itemJob.Error);
                }
            }
            return yesterday;
        }

        /// <summary>جبران شبانه‌ی فروش کالا: چند روز اخیر (تا دیروز)</summary>
        internal const int ItemBackfillDays = 7;

        /// <summary>روزهای مرتب → بازه‌های پیوسته (هر بازه یک دریافت با یک ورود)</summary>
        internal static IEnumerable<(DateOnly From, DateOnly To)> Contiguous(IEnumerable<DateOnly> days)
        {
            DateOnly? start = null, prev = null;
            foreach (var d in days.OrderBy(x => x))
            {
                if (prev != null && d.DayNumber == prev.Value.DayNumber + 1) { prev = d; continue; }
                if (start != null) yield return (start.Value, prev!.Value);
                start = prev = d;
            }
            if (start != null) yield return (start.Value, prev!.Value);
        }
    }
}
