using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>ورودی کارت داشبورد «بهای تمام‌شده و فودکاست»: بازه، شعب (خالی = همه) و غذاها (خالی = همه‌ی غذاهای متصل).</summary>
    public sealed class CostTrendQuery
    {
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        public IReadOnlyList<int>? BranchIds { get; init; }
        public IReadOnlyList<int>? PfaIds { get; init; }
    }

    public static class CostTrendModel2Statuses
    {
        public const string Ok = "ok";
        public const string NoRun = "noRun";
        public const string TooLong = "tooLong";
        public const string NotComputed = "notComputed";
        public const string Running = "running";
    }

    public sealed class CostTrendDishOption
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
    }

    public sealed class CostTrendResult
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public List<int> BranchIds { get; set; } = new();
        public List<int> PfaIds { get; set; } = new();
        /// <summary>یک نقطه برای هر روز تقویم from..to؛ روز بدون فروش = همه‌ی مقادیر null (شکاف)</summary>
        public List<CostTrendPoint> Points { get; set; } = new();
        /// <summary>جمع کل دوره با همان فرمول‌ها (Fc2 = فودکاست دوره‌ی مدل دوم وقتی نتیجه هست)</summary>
        public CostTrendPoint Period { get; set; } = new();
        public int SalesDays { get; set; }
        public int CoveredDays { get; set; }
        /// <summary>ok، noRun، tooLong، notComputed یا running</summary>
        public string Model2Status { get; set; } = CostTrendModel2Statuses.NotComputed;
        public string? Model2Note { get; set; }
        /// <summary>تاریخ اجرای HIFO مدل دوم (= پایان بازه) yyyy-MM-dd</summary>
        public string Model2EvalDate { get; set; } = string.Empty;
        public Guid? Model2JobId { get; set; }
        public DateTime? Model2ComputedAt { get; set; }
        public List<CostTrendDishOption> DishOptions { get; set; } = new();
        public List<FoodCostBranchOption> BranchOptions { get; set; } = new();
        public List<string> HifoRuns { get; set; } = new();
        public List<string> MissingDays { get; set; } = new();
        public decimal UnlinkedNetSales { get; set; }
    }

    /// <summary>
    /// کارت داشبورد «بهای تمام‌شده و فودکاست»: قیمت فروش، بهای HIFO واحد و فودکاست ٪ مدل اول و دوم برای هر روز فروش.
    /// هیچ فرمول تازه‌ای ندارد: مدل اول = ردیف‌های <see cref="IHifoFoodCostService.GetDailyAsync"/> (جمع با
    /// <see cref="HifoFoodCostService.SumByDay"/>)، مدل دوم = نتیجه‌ی کش‌شده‌ی <see cref="IHifoModel2RunService"/> (جمع با
    /// <see cref="HifoModel2Service.DaySums"/>) با اجرای HIFO روز پایان بازه. محاسبه‌ی مدل دوم هرگز خودکار شروع نمی‌شود.
    /// </summary>
    public sealed class CostTrendService
    {
        private readonly AppDbContext _db;
        private readonly IHifoFoodCostService _fc;
        private readonly IHifoModel2RunService _runs;
        private readonly ISettingsService _settings;
        private readonly Func<DateOnly> _today;
        private readonly ILogger? _logger;

        public const string StartFailedMessage = "شروع محاسبه‌ی مدل دوم با خطا روبه‌رو شد؛ کمی بعد دوباره امتحان کنید.";

        public CostTrendService(AppDbContext db, IHifoFoodCostService fc, IHifoModel2RunService runs, ISettingsService settings, Func<DateOnly>? today = null, ILogger? logger = null)
        {
            _logger = logger;
            _db = db;
            _fc = fc;
            _runs = runs;
            _settings = settings;
            _today = today ?? TehranTime.Today;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static List<int> Ids(IReadOnlyList<int>? ids) => (ids ?? Array.Empty<int>()).Where(x => x > 0).Distinct().OrderBy(x => x).ToList();

        /// <summary>
        /// پرس‌وجوی مدل دوم با اجرای روز پایان بازه. یک شعبه → BranchId (همان کلید کش تب «مدل دوم»)؛ بدون فیلتر → همان کلید قبلی.
        /// </summary>
        public static Model2Query Model2QueryOf(CostTrendQuery q)
        {
            var b = Ids(q.BranchIds);
            var p = Ids(q.PfaIds);
            return new Model2Query
            {
                From = q.From, To = q.To, EvalDate = q.To,
                BranchId = b.Count == 1 ? b[0] : null,
                BranchIds = b.Count > 1 ? b : null,
                PfaIds = p.Count > 0 ? p : null
            };
        }

        public string? Validate(CostTrendQuery q)
        {
            if (q.From > q.To) return "«از تاریخ» بعد از «تا تاریخ» است.";
            if (q.To > _today()) return "«تا تاریخ» نمی‌تواند بعد از امروز باشد.";
            if (q.To.DayNumber - q.From.DayNumber + 1 > HifoFoodCostService.MaxRangeDays) return "حداکثر " + HifoFoodCostService.MaxRangeDays + " روز در هر گزارش.";
            return null;
        }

        public static string TooLongNote(DateOnly from, DateOnly to)
            => "بازه " + (to.DayNumber - from.DayNumber + 1).ToString(CultureInfo.InvariantCulture) + " روز است؛ مدل دوم حداکثر " +
               HifoModel2Service.MaxRangeDays.ToString(CultureInfo.InvariantCulture) + " روز را محاسبه می‌کند. بازه را کوتاه‌تر کنید (مثلاً یک ماه).";

        public static string NoRunNote(DateOnly to)
            => "مدل دوم رسم نمی‌شود: روز ارزیابی مدل دوم پایان بازه (" + TehranTime.ToJalali(to) + ") است و مدل دوم به اجرای HIFO ذخیره‌شده‌ی دقیقاً همین تاریخ نیاز دارد که ذخیره نشده. " +
               "در تب «قیمت مواد اولیه» این روز را (تک‌روز یا «بازه») محاسبه و ذخیره کنید، یا بازه‌ای انتخاب کنید که به یک روز دارای اجرای ذخیره‌شده ختم شود.";

        public const string NotComputedNote = "مدل دوم برای این بازه و فیلترها هنوز محاسبه نشده (یا نتیجه منقضی شده)؛ «محاسبه‌ی مدل دوم» را بزنید.";
        public const string RunningNote = "محاسبه‌ی مدل دوم برای همین فیلترها در جریان است…";

        private HifoModel2Service Model2() => new(_db, _fc, _today);

        private async Task<string> StampAsync(HifoModel2Service svc, CancellationToken ct)
            => await svc.StampAsync(HifoModel2Service.EngineSettings(await _settings.GetAsync(ct)), ct);

        public async Task<(CostTrendResult? Result, string? Error)> GetAsync(CostTrendQuery q, CancellationToken ct = default)
        {
            var err = Validate(q);
            if (err != null) return (null, err);
            var m2q = Model2QueryOf(q);
            var (fc, days, fcErr) = await _fc.GetDailyAsync(m2q.ToFoodCost(), ct);
            if (fc == null || days == null) return (null, fcErr ?? "فروش سپیدز خوانده نشد.");

            var byDay = HifoFoodCostService.SumByDay(days).ToDictionary(p => p.Date, StringComparer.Ordinal);
            var r = new CostTrendResult
            {
                From = Iso(q.From), To = Iso(q.To), BranchIds = Ids(q.BranchIds), PfaIds = Ids(q.PfaIds),
                Period = PeriodOf(fc, days),
                SalesDays = byDay.Count,
                CoveredDays = byDay.Values.Count(p => p.CoveredQuantity > 0),
                Model2EvalDate = Iso(q.To),
                BranchOptions = fc.BranchOptions, HifoRuns = fc.HifoRuns, MissingDays = fc.MissingDays, UnlinkedNetSales = fc.UnlinkedNetSales
            };
            for (var d = q.From; d <= q.To; d = d.AddDays(1))
                r.Points.Add(byDay.TryGetValue(Iso(d), out var p) ? p : new CostTrendPoint { Date = Iso(d) });

            // غذاهای قابل انتخاب: همه‌ی کالاهای سپیدز تأییدشده و متصل (نه فقط فروش این بازه)
            var maps = await _db.SepidzItemMaps.AsNoTracking()
                .Where(m => m.Confirmed && !m.Ignored && m.PfaId != null)
                .Select(m => new { PfaId = m.PfaId!.Value, m.PfaCode, m.PfaTitle })
                .ToListAsync(ct);
            r.DishOptions = maps.GroupBy(m => m.PfaId).Select(g => new CostTrendDishOption
            {
                PfaId = g.Key,
                Code = g.Select(x => x.PfaCode).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? string.Empty,
                Title = g.Select(x => x.PfaTitle).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? ("#" + g.Key)
            }).OrderBy(o => o.Title, StringComparer.Ordinal).ThenBy(o => o.PfaId).ToList();

            await AttachModel2Async(r, q, m2q, ct);
            return (r, null);
        }

        /// <summary>
        /// جمع دوره از جمع‌های همان گزارش تب «فودکاست ٪ (سپیدز)» (نه جمع دوباره‌ی روزها): فودکاست = TotalFoodCostPct،
        /// HIFO واحد = TotalHifoCost ÷ مقدار پوشش‌دار همان غذاهای دارای فودکاست، قیمت = فروش خالص متصل ÷ مقدار.
        /// </summary>
        internal static CostTrendPoint PeriodOf(FoodCostResult fc, List<FoodCostDayRow> days)
        {
            var p = HifoFoodCostService.Sum(string.Empty, days);
            var withFc = fc.Dishes.Where(d => d.FoodCostPct != null).Select(d => d.PfaId).ToHashSet();
            var qtyCov = days.Where(d => d.Covered && withFc.Contains(d.PfaId)).Sum(d => d.CoveredQuantity);
            p.Price = HifoFoodCostService.AvgPriceOf(fc.Dishes.Sum(d => d.Quantity), fc.LinkedNetSales);
            p.HifoUnit = HifoFoodCostService.HifoUnitOf(fc.TotalHifoCost, qtyCov);
            p.Fc1 = fc.TotalFoodCostPct;
            return p;
        }

        /// <summary>مدل دوم فقط از کش (یا وضعیت کار در جریان)؛ هرگز محاسبه را شروع نمی‌کند.</summary>
        private async Task AttachModel2Async(CostTrendResult r, CostTrendQuery q, Model2Query m2q, CancellationToken ct)
        {
            if (q.To.DayNumber - q.From.DayNumber + 1 > HifoModel2Service.MaxRangeDays)
            {
                r.Model2Status = CostTrendModel2Statuses.TooLong;
                r.Model2Note = TooLongNote(q.From, q.To);
                return;
            }
            var svc = Model2();
            var check = await svc.CheckAsync(m2q, ct);
            if (!check.Ok)
            {
                r.Model2Status = check.NoRun ? CostTrendModel2Statuses.NoRun : CostTrendModel2Statuses.NotComputed;
                r.Model2Note = check.NoRun ? NoRunNote(q.To) : check.Error;
                return;
            }
            var stamp = await StampAsync(svc, ct);
            var cached = _runs.Cached(m2q, check.RunId, stamp);
            if (cached == null)
            {
                var running = _runs.Running(m2q, check.RunId, stamp);
                r.Model2Status = running != null ? CostTrendModel2Statuses.Running : CostTrendModel2Statuses.NotComputed;
                r.Model2JobId = running?.Id;
                r.Model2Note = running != null ? RunningNote : NotComputedNote;
                return;
            }
            r.Model2Status = CostTrendModel2Statuses.Ok;
            r.Model2ComputedAt = cached.ComputedAt;
            var sums = HifoModel2Service.DaySums(cached);
            var byDay = sums.ToDictionary(s => Iso(s.Day), StringComparer.Ordinal);
            foreach (var p in r.Points)
                if (byDay.TryGetValue(p.Date, out var s)) p.Fc2 = s.FoodCostPct;
            // جمع دوره = همان «فودکاست ٪ کل» تب مدل دوم
            r.Period.Fc2 = cached.TotalFoodCostPct;
            r.Model2Note = "مدل دوم: BOM معتبر هر روز فروش × قیمت مواد اولیه‌ی اجرای HIFO " + TehranTime.ToJalali(q.To) + " (پایان بازه).";
        }

        /// <summary>
        /// شروع محاسبه‌ی مدل دوم برای همین فیلترها (دکمه‌ی «محاسبه‌ی مدل دوم»)؛ همان <see cref="IHifoModel2RunService"/> تب «مدل دوم».
        /// Status: ۰ = شروع شد؛ ۴۰۰ = ورودی/بازه‌ی طولانی؛ ۴۰۹ = نبودِ اجرای پایان بازه یا شلوغی.
        /// </summary>
        public async Task<(Model2Job? Job, int Status, string? Error, bool NoRun)> StartModel2Async(CostTrendQuery q, string by, CancellationToken ct = default)
        {
            var err = Validate(q);
            if (err != null) return (null, 400, err, false);
            if (q.To.DayNumber - q.From.DayNumber + 1 > HifoModel2Service.MaxRangeDays) return (null, 400, TooLongNote(q.From, q.To), false);
            var m2q = Model2QueryOf(q);
            var svc = Model2();
            var check = await svc.CheckAsync(m2q, ct);
            if (!check.Ok) return (null, check.Status == 0 ? 400 : check.Status, check.NoRun ? NoRunNote(q.To) : check.Error, check.NoRun);
            try
            {
                var stamp = await StampAsync(svc, ct);
                return (_runs.Start(m2q, check.RunId, stamp, by), 0, null, false);
            }
            catch (PricingException ex)
            {
                return (null, 409, ex.Message, false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogWarning(ex, "شروع مدل دوم از داشبورد شکست خورد");
                return (null, 500, StartFailedMessage, false);
            }
        }
    }
}
