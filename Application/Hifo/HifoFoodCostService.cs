using System.Globalization;
using System.Text.Json.Serialization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    public sealed class FoodCostQuery
    {
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        /// <summary>شعبه‌ی اپ؛ null = همه‌ی شعب</summary>
        public int? BranchId { get; init; }
        /// <summary>افزودنی (کارت داشبورد): چند شعبه‌ی اپ؛ null یا خالی = بدون این فیلتر (همان رفتار قبلی)</summary>
        public IReadOnlyList<int>? BranchIds { get; init; }
        /// <summary>افزودنی (کارت داشبورد): فقط این غذاها (PFA)؛ null یا خالی = همه‌ی غذاهای متصل (همان رفتار قبلی)</summary>
        public IReadOnlyList<int>? PfaIds { get; init; }
    }

    /// <summary>
    /// یک روز نمودار «بهای تمام‌شده و فودکاست» (جمع غذاها و شعب فیلترشده). null = بدون مقدار (شکاف نمودار، نه صفر).
    /// </summary>
    public sealed class CostTrendPoint
    {
        /// <summary>yyyy-MM-dd</summary>
        public string Date { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>قیمت فروش واحد = Σ خالص ÷ Σ مقدار</summary>
        public decimal? Price { get; set; }
        /// <summary>بهای HIFO واحد = Σ مقدار×HIFO ÷ Σ مقدار پوشش‌دار</summary>
        public decimal? HifoUnit { get; set; }
        /// <summary>فودکاست ٪ مدل اول = Σ مقدار×HIFO ÷ Σ خالص پوشش‌دار × ۱۰۰</summary>
        public decimal? Fc1 { get; set; }
        /// <summary>فودکاست ٪ مدل دوم = Σ بهای روز مدل دوم ÷ Σ خالص پوشش‌دار × ۱۰۰ (فقط وقتی نتیجه‌ی مدل دوم هست)</summary>
        public decimal? Fc2 { get; set; }
        public decimal CoveredQuantity { get; set; }
        public decimal CoveredNet { get; set; }
        public decimal HifoCostTotal { get; set; }
    }

    /// <summary>
    /// یک ردیف فودکاست: یک غذا (PFA) در کل بازه، یا همان غذا در یک شعبه، یا در یک روز.
    /// قیمت فروش = Σ فروش خالص ÷ Σ مقدار؛ HIFO دوره = Σ(مقدار روز × HIFO روز) ÷ Σ مقدار؛ فودکاست ٪ = HIFO ÷ قیمت × ۱۰۰.
    /// </summary>
    public sealed class FoodCostLine
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        /// <summary>yyyy-MM-dd فقط برای ردیف روزانه</summary>
        public string? Date { get; set; }
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>میانگین قیمت فروش واقعی = فروش خالص ÷ مقدار (کل روزهای فروش)</summary>
        public decimal? AvgPrice { get; set; }
        /// <summary>HIFO وزنی با مقدار، فقط روزهایی که HIFO داشتند</summary>
        public decimal? HifoCost { get; set; }
        /// <summary>فودکاست ٪ (۲ رقم اعشار)؛ null = «—» با <see cref="Reason"/></summary>
        public decimal? FoodCostPct { get; set; }
        /// <summary>HIFO به‌کاررفته ناقص بود (جزئی بی‌قیمت)</summary>
        public bool Incomplete { get; set; }
        /// <summary>تاریخ اجراهای HIFO به‌کاررفته (yyyy-MM-dd، صعودی)</summary>
        public List<string> HifoRunDates { get; set; } = new();
        public int SalesDays { get; set; }
        public int CoveredDays { get; set; }
        public string? Reason { get; set; }
        public List<string> Warnings { get; set; } = new();
        /// <summary>کالاهای سپیدز متصل به این غذا (عنوان)</summary>
        public List<string> SepidzItems { get; set; } = new();
        public List<FoodCostLine>? Branches { get; set; }
    }

    public sealed class FoodCostUnlinked
    {
        public long ItemNumber { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        public string GoodsCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        public int? SuggestedPfaId { get; set; }
        public string SuggestedCode { get; set; } = string.Empty;
        public string SuggestedTitle { get; set; } = string.Empty;
        public string SuggestedSource { get; set; } = string.Empty;
    }

    public sealed class FoodCostBranchOption
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public sealed class FoodCostResult
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public List<FoodCostLine> Dishes { get; set; } = new();
        /// <summary>ردیف‌های روز به روز — فقط برای برگه‌ی اکسل؛ در پاسخ JSON نمی‌آید (حجم)</summary>
        [JsonIgnore]
        public List<FoodCostLine> Days { get; set; } = new();
        public List<FoodCostUnlinked> Unlinked { get; set; } = new();
        /// <summary>Σ فروش خالص غذاهای متصل</summary>
        public decimal LinkedNetSales { get; set; }
        /// <summary>Σ فروش خالص کالاهای اتصال‌نشده</summary>
        public decimal UnlinkedNetSales { get; set; }
        /// <summary>فودکاست ٪ کل = Σ بهای HIFO ÷ Σ فروش خالص، روی غذاهایی که فودکاست دارند</summary>
        public decimal? TotalFoodCostPct { get; set; }
        public decimal TotalHifoCost { get; set; }
        public decimal TotalCoveredNet { get; set; }
        public int IgnoredItems { get; set; }
        /// <summary>روزهای بازه (تا امروز) که فروش کالایشان دریافت شده / نشده</summary>
        public int FetchedDays { get; set; }
        public List<string> MissingDays { get; set; } = new();
        /// <summary>همه‌ی اجراهای HIFO ذخیره‌شده تا پایان بازه (yyyy-MM-dd)</summary>
        public List<string> HifoRuns { get; set; } = new();
        public List<FoodCostBranchOption> BranchOptions { get; set; } = new();
    }

    /// <summary>
    /// یک غذا در یک روز (همه‌ی شعب فیلترشده) با مقادیر خام بدون گرد کردن؛ برای تقسیم بازه بر اساس تاریخ تخصیص منو.
    /// Σ این ردیف‌ها برای یک غذا همان جمع‌کننده‌ی دوره‌ی <see cref="FoodCostLine"/> است.
    /// </summary>
    public sealed class FoodCostDayRow
    {
        public int PfaId { get; set; }
        public DateOnly Day { get; set; }
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>مقدار و فروش خالص روزهای دارای HIFO (در یک روز یا همه یا هیچ)</summary>
        public decimal CoveredQuantity { get; set; }
        public decimal CoveredNet { get; set; }
        /// <summary>Σ مقدار × HIFO روز</summary>
        public decimal HifoCostTotal { get; set; }
        public bool Covered { get; set; }
        public bool Incomplete { get; set; }
        public string? UncoveredReason { get; set; }
        public DateOnly? HifoRunDate { get; set; }
    }

    public interface IHifoFoodCostService
    {
        Task<(FoodCostResult? Result, string? Error)> GetAsync(FoodCostQuery q, CancellationToken ct = default);

        /// <summary>همان گزارش به‌همراه ردیف‌های غذا × روز (افزودنی؛ GetAsync تغییری نمی‌کند)</summary>
        Task<(FoodCostResult? Result, List<FoodCostDayRow>? Days, string? Error)> GetDailyAsync(FoodCostQuery q, CancellationToken ct = default);
    }

    /// <summary>
    /// «فودکاست ٪ (سپیدز)»: بهای HIFO هر غذا (از آخرین اجرای HIFO ذخیره‌شده در همان روز یا قبل از آن) در برابر
    /// میانگین قیمت فروش واقعی همان غذا در سپیدز (فروش خالص بدون مالیات، سرویس و کرایه ÷ مقدار). فقط از دیتابیس اپ؛
    /// محاسبه‌ی HIFO دست نمی‌خورد. هر غذا با واحد خودش (بدون تبدیل پرس).
    /// </summary>
    public sealed class HifoFoodCostService : IHifoFoodCostService
    {
        public const int MaxRangeDays = 366;
        public const string ReasonZeroSales = "فروش صفر یا منفی (مقدار یا فروش خالص)";
        public const string ReasonNoRun = "اجرای HIFO پیش از این روز نیست";
        public const string ReasonNotInRun = "این کالا در اجرای HIFO نیست";
        public const string ReasonNoPrice = "HIFO این کالا قیمت ندارد";
        /// <summary>اجرای HIFO به‌کاررفته برای روزی بیش از این تعداد روز قدیمی‌تر باشد → هشدار</summary>
        public const int StaleRunDays = 30;

        private readonly AppDbContext _db;
        private readonly Func<DateOnly> _today;

        public HifoFoodCostService(AppDbContext db, Func<DateOnly>? today = null)
        {
            _db = db;
            _today = today ?? TehranTime.Today;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        // ---------- فرمول‌های وزنی (یک منبع: Acc.ToLine و نمودار داشبورد) ----------

        /// <summary>میانگین قیمت فروش = Σ خالص ÷ Σ مقدار (۲ رقم)؛ مقدار یا خالص صفر/منفی → null</summary>
        public static decimal? AvgPriceOf(decimal qty, decimal net) => qty > 0 && net > 0 ? R2(net / qty) : null;

        /// <summary>HIFO وزنی = Σ مقدار×HIFO ÷ Σ مقدار پوشش‌دار (۲ رقم)؛ بدون پوشش → null</summary>
        public static decimal? HifoUnitOf(decimal cost, decimal qtyCovered) => qtyCovered > 0 ? R2(cost / qtyCovered) : null;

        /// <summary>
        /// فودکاست ٪ = Σ مقدار×HIFO ÷ Σ خالص پوشش‌دار × ۱۰۰ (۲ رقم)؛ همان شرط‌های علت «—» تب فودکاست
        /// (فروش صفر یا منفی، بدون روز پوشش‌دار، مقدار/خالص پوشش‌دار صفر) → null.
        /// </summary>
        public static decimal? FoodCostPctOf(decimal qty, decimal net, bool anyCovered, decimal qtyCovered, decimal netCovered, decimal cost)
            => qty <= 0 || net <= 0 || !anyCovered || qtyCovered <= 0 || netCovered <= 0 ? null : R2(cost / netCovered * 100m);

        /// <summary>
        /// ردیف‌های غذا×روز (<see cref="GetDailyAsync"/>) → یک نقطه برای هر روز (جمع غذاها و شعب) با همان فرمول‌های وزنی تب فودکاست.
        /// روزهای بدون ردیف اینجا نیستند (شکاف را فراخواننده با null می‌سازد).
        /// </summary>
        public static List<CostTrendPoint> SumByDay(IEnumerable<FoodCostDayRow> rows)
            => rows.GroupBy(r => r.Day).OrderBy(g => g.Key).Select(g => Sum(Iso(g.Key), g)).ToList();

        /// <summary>جمع چند ردیف غذا×روز در یک نقطه (یک روز یا کل دوره) با همان فرمول‌ها.</summary>
        public static CostTrendPoint Sum(string date, IEnumerable<FoodCostDayRow> rows)
        {
            decimal qty = 0, net = 0, qtyCov = 0, netCov = 0, cost = 0;
            var any = false;
            foreach (var r in rows)
            {
                qty += r.Quantity; net += r.NetSales;
                if (r.Covered) { any = true; qtyCov += r.CoveredQuantity; netCov += r.CoveredNet; cost += r.HifoCostTotal; }
            }
            return new CostTrendPoint
            {
                Date = date, Quantity = qty, NetSales = R2(net), CoveredQuantity = qtyCov, CoveredNet = R2(netCov), HifoCostTotal = R2(cost),
                Price = AvgPriceOf(qty, net),
                HifoUnit = any ? HifoUnitOf(cost, qtyCov) : null,
                Fc1 = FoodCostPctOf(qty, net, any, qtyCov, netCov, cost)
            };
        }

        public async Task<(FoodCostResult? Result, string? Error)> GetAsync(FoodCostQuery q, CancellationToken ct = default)
        {
            var (r, err, _) = await BuildAsync(q, ct);
            return (r, err);
        }

        /// <summary>
        /// همان گزارش <see cref="GetAsync"/> به‌همراه ردیف‌های خام هر غذا در هر روز (برای تب «برند و منو»): یک منبع محاسبه.
        /// خروجی GetAsync تغییری نمی‌کند.
        /// </summary>
        public async Task<(FoodCostResult? Result, List<FoodCostDayRow>? Days, string? Error)> GetDailyAsync(FoodCostQuery q, CancellationToken ct = default)
        {
            var (r, err, days) = await BuildAsync(q, ct);
            return (r, days, err);
        }

        private async Task<(FoodCostResult? Result, string? Error, List<FoodCostDayRow>? Days)> BuildAsync(FoodCostQuery q, CancellationToken ct)
        {
            if (q.From > q.To) return (null, "«از تاریخ» بعد از «تا تاریخ» است.", null);
            if (q.To.DayNumber - q.From.DayNumber + 1 > MaxRangeDays) return (null, "حداکثر " + MaxRangeDays + " روز در هر گزارش.", null);

            // شعبه‌ی اپ هر شعبه‌ی سپیدز از نگاشت فعلی (نگاشت‌نشده و «نادیده» بیرون)
            var branchMap = await _db.SepidzBranchMaps.AsNoTracking()
                .Where(m => !m.Ignored && m.BranchId != null)
                .ToDictionaryAsync(m => m.SepidzBranchId, m => m.BranchId!.Value, ct);
            var appBranches = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
            var mappedSepidz = branchMap.Keys.ToList();

            var sales = await _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To && mappedSepidz.Contains(s.SepidzBranchId))
                .Select(s => new { s.SaleDate, s.SepidzBranchId, s.ItemNumber, s.ItemTitle, s.GoodsCode, s.Quantity, s.NetSales })
                .ToListAsync(ct);
            if (q.BranchId != null) sales = sales.Where(s => branchMap[s.SepidzBranchId] == q.BranchId).ToList();
            if (q.BranchIds is { Count: > 0 })
            {
                var bset = q.BranchIds.ToHashSet();
                sales = sales.Where(s => bset.Contains(branchMap[s.SepidzBranchId])).ToList();
            }
            // فیلتر غذا (افزودنی): غذای انتخاب‌نشده در هیچ جمعی نیست؛ null = همه
            var pfaSet = q.PfaIds is { Count: > 0 } ? q.PfaIds.ToHashSet() : null;
            // روزهای دریافت‌شده بعد از فیلتر شعبه (شعبه‌ی انتخاب‌شده)
            var fetchedDays = sales.Select(s => s.SaleDate).Distinct().ToHashSet();

            var numbers = sales.Select(s => s.ItemNumber).Distinct().ToList();
            var maps = await _db.SepidzItemMaps.AsNoTracking().Where(m => numbers.Contains(m.ItemNumber)).ToDictionaryAsync(m => m.ItemNumber, ct);

            var runs = await _db.HifoRuns.AsNoTracking().Where(r => r.RunDate <= q.To).OrderBy(r => r.RunDate)
                .Select(r => new { r.Id, r.RunDate }).ToListAsync(ct);
            // آخرین اجرای ذخیره‌شده در همان روز یا قبل از آن
            var runFor = new Dictionary<DateOnly, (int Id, DateOnly Date)?>();
            for (var d = q.From; d <= q.To; d = d.AddDays(1))
            {
                var r = runs.LastOrDefault(x => x.RunDate <= d);
                runFor[d] = r == null ? null : (r.Id, r.RunDate);
            }

            var linkedPfas = maps.Values.Where(m => m.Confirmed && !m.Ignored && m.PfaId != null).Select(m => m.PfaId!.Value).Distinct().ToList();
            var usedRunIds = runFor.Values.Where(v => v != null).Select(v => v!.Value.Id).Distinct().ToList();
            var runItems = (await _db.HifoRunItems.AsNoTracking()
                    .Where(i => usedRunIds.Contains(i.HifoRunId) && linkedPfas.Contains(i.PfaId))
                    .Select(i => new RunItem { RunId = i.HifoRunId, PfaId = i.PfaId, Code = i.Code, Title = i.Title, Kind = i.Kind, Unit = i.Unit, HifoPrice = i.HifoPrice, Incomplete = i.Incomplete })
                    .ToListAsync(ct))
                .GroupBy(i => (i.RunId, i.PfaId)).ToDictionary(g => g.Key, g => g.First());

            var dishes = new Dictionary<int, Acc>();
            var byBranch = new Dictionary<(int Pfa, int Branch), Acc>();
            var byDay = new Dictionary<(int Pfa, DateOnly Day), Acc>();
            var unlinked = new Dictionary<long, FoodCostUnlinked>();
            var ignored = new HashSet<long>();
            var meta = new Dictionary<int, (RunItem? Item, DateOnly RunDate, SepidzItemMap Map)>();
            decimal unlinkedNet = 0;

            foreach (var s in sales)
            {
                maps.TryGetValue(s.ItemNumber, out var map);
                if (map is { Ignored: true }) { ignored.Add(s.ItemNumber); continue; }
                if (map == null || !map.Confirmed || map.PfaId == null)
                {
                    // فیلتر غذا: کالای اتصال‌نشده جزو هیچ غذای انتخاب‌شده‌ای نیست
                    if (pfaSet != null) continue;
                    if (!unlinked.TryGetValue(s.ItemNumber, out var u))
                        unlinked[s.ItemNumber] = u = new FoodCostUnlinked { ItemNumber = s.ItemNumber, ItemTitle = s.ItemTitle, GoodsCode = s.GoodsCode };
                    u.Quantity += s.Quantity;
                    u.NetSales += s.NetSales;
                    unlinkedNet += s.NetSales;
                    continue;
                }
                var pfa = map.PfaId.Value;
                if (pfaSet != null && !pfaSet.Contains(pfa)) continue;
                var run = runFor[s.SaleDate];
                var h = new DayHifo();
                if (run == null) h.Status = HifoStatus.NoRun;
                else
                {
                    h.RunDate = run.Value.Date;
                    runItems.TryGetValue((run.Value.Id, pfa), out var item);
                    if (item == null) h.Status = HifoStatus.NotInRun;
                    else if (item.HifoPrice is not > 0) { h.Status = HifoStatus.NoPrice; Remember(meta, pfa, item, run.Value.Date, map); }
                    else
                    {
                        h.Status = HifoStatus.Ok; h.Price = item.HifoPrice.Value; h.Incomplete = item.Incomplete;
                        Remember(meta, pfa, item, run.Value.Date, map);
                    }
                }
                if (!meta.ContainsKey(pfa)) meta[pfa] = (null, DateOnly.MinValue, map);

                var branch = branchMap[s.SepidzBranchId];
                Get(dishes, pfa).Add(s.SaleDate, s.Quantity, s.NetSales, h, s.ItemTitle);
                Get(byBranch, (pfa, branch)).Add(s.SaleDate, s.Quantity, s.NetSales, h, s.ItemTitle);
                Get(byDay, (pfa, s.SaleDate)).Add(s.SaleDate, s.Quantity, s.NetSales, h, s.ItemTitle);
            }

            FoodCostLine Line(int pfa, Acc acc)
            {
                var (item, _, map) = meta[pfa];
                var line = acc.ToLine();
                line.PfaId = pfa;
                line.Code = item?.Code ?? map.PfaCode;
                line.Title = item?.Title ?? map.PfaTitle;
                line.Kind = item?.Kind ?? string.Empty;
                line.Unit = item?.Unit ?? string.Empty;
                return line;
            }

            var result = new FoodCostResult { From = Iso(q.From), To = Iso(q.To), BranchId = q.BranchId };
            foreach (var (pfa, acc) in dishes)
            {
                var line = Line(pfa, acc);
                line.Branches = byBranch.Where(kv => kv.Key.Pfa == pfa).Select(kv =>
                {
                    var b = Line(pfa, kv.Value);
                    b.BranchId = kv.Key.Branch;
                    b.BranchTitle = appBranches.TryGetValue(kv.Key.Branch, out var t) ? t : "#" + kv.Key.Branch;
                    return b;
                }).OrderByDescending(b => b.NetSales).ThenBy(b => b.BranchTitle, StringComparer.Ordinal).ToList();
                result.Dishes.Add(line);
                if (line.FoodCostPct != null) { result.TotalHifoCost += acc.Cost; result.TotalCoveredNet += acc.NetCov; }
                result.LinkedNetSales += acc.Net;
            }
            result.Dishes = result.Dishes.OrderByDescending(d => d.NetSales).ThenBy(d => d.Code, StringComparer.Ordinal).ToList();
            result.Days = byDay.Select(kv => { var l = Line(kv.Key.Pfa, kv.Value); l.Date = Iso(kv.Key.Day); return l; })
                .OrderBy(l => l.Date, StringComparer.Ordinal).ThenBy(l => l.Code, StringComparer.Ordinal).ToList();
            result.TotalHifoCost = Math.Round(result.TotalHifoCost, 2, MidpointRounding.AwayFromZero);
            result.TotalFoodCostPct = result.TotalCoveredNet > 0 ? Math.Round(result.TotalHifoCost / result.TotalCoveredNet * 100m, 2, MidpointRounding.AwayFromZero) : null;
            result.UnlinkedNetSales = unlinkedNet;
            result.IgnoredItems = ignored.Count;

            // پیشنهاد اتصال برای کالاهای اتصال‌نشده (از آخرین اجرای HIFO)
            if (unlinked.Count > 0)
            {
                var latest = await _db.HifoRuns.AsNoTracking().OrderByDescending(r => r.RunDate).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
                var candidates = latest == null ? new List<HifoLinkCandidate>() : await _db.HifoRunItems.AsNoTracking()
                    .Where(i => i.HifoRunId == latest && i.Kind == ProductKinds.Final)
                    .Select(i => new HifoLinkCandidate { PfaId = i.PfaId, Code = i.Code, Title = i.Title, Kind = i.Kind, Unit = i.Unit, HifoPrice = i.HifoPrice })
                    .ToListAsync(ct);
                foreach (var u in unlinked.Values)
                {
                    maps.TryGetValue(u.ItemNumber, out var m);
                    var (c, src) = SepidzItemMatcher.Suggest(u.ItemNumber, u.GoodsCode, u.ItemTitle, candidates);
                    if (c == null && m?.PfaId != null) { u.SuggestedPfaId = m.PfaId; u.SuggestedCode = m.PfaCode; u.SuggestedTitle = m.PfaTitle; u.SuggestedSource = m.Source; }
                    else if (c != null) { u.SuggestedPfaId = c.PfaId; u.SuggestedCode = c.Code; u.SuggestedTitle = c.Title; u.SuggestedSource = src; }
                    else u.SuggestedSource = SepidzItemMapSources.None;
                }
            }
            result.Unlinked = unlinked.Values.OrderByDescending(u => u.NetSales).ThenBy(u => u.ItemNumber).ToList();

            var today = _today();
            for (var d = q.From; d <= q.To && d <= today; d = d.AddDays(1))
                if (fetchedDays.Contains(d)) result.FetchedDays++; else result.MissingDays.Add(Iso(d));
            result.HifoRuns = runs.Select(r => Iso(r.RunDate)).ToList();
            result.BranchOptions = branchMap.Values.Distinct()
                .Select(id => new FoodCostBranchOption { Id = id, Title = appBranches.TryGetValue(id, out var t) ? t : "#" + id })
                .OrderBy(o => o.Title, StringComparer.Ordinal).ToList();

            var dayRows = byDay.Select(kv => new FoodCostDayRow
            {
                PfaId = kv.Key.Pfa,
                Day = kv.Key.Day,
                Quantity = kv.Value.Qty,
                NetSales = kv.Value.Net,
                CoveredQuantity = kv.Value.QtyCov,
                CoveredNet = kv.Value.NetCov,
                HifoCostTotal = kv.Value.Cost,
                Covered = kv.Value.CovDays.Count > 0,
                Incomplete = kv.Value.Incomplete,
                UncoveredReason = kv.Value.CovDays.Count > 0 ? null
                    : kv.Value.NoPrice.Count > 0 ? ReasonNoPrice : kv.Value.NotInRun.Count > 0 ? ReasonNotInRun : ReasonNoRun,
                HifoRunDate = kv.Value.RunDates.Count > 0 ? kv.Value.RunDates.Max : null
            }).OrderBy(d => d.Day).ThenBy(d => d.PfaId).ToList();
            return (result, null, dayRows);
        }

        private static void Remember(Dictionary<int, (RunItem? Item, DateOnly RunDate, SepidzItemMap Map)> meta, int pfa, RunItem item, DateOnly runDate, SepidzItemMap map)
        {
            // نام، کد و واحد از تازه‌ترین اجرای به‌کاررفته
            if (!meta.TryGetValue(pfa, out var m) || m.Item == null || runDate >= m.RunDate) meta[pfa] = (item, runDate, map);
        }

        private static Acc Get<TKey>(Dictionary<TKey, Acc> d, TKey key) where TKey : notnull
        {
            if (!d.TryGetValue(key, out var a)) d[key] = a = new Acc();
            return a;
        }

        private sealed class RunItem
        {
            public int RunId { get; set; }
            public int PfaId { get; set; }
            public string Code { get; set; } = string.Empty;
            public string Title { get; set; } = string.Empty;
            public string Kind { get; set; } = string.Empty;
            public string Unit { get; set; } = string.Empty;
            public decimal? HifoPrice { get; set; }
            public bool Incomplete { get; set; }
        }

        private enum HifoStatus { Ok, NoRun, NotInRun, NoPrice }

        private struct DayHifo
        {
            public HifoStatus Status;
            public decimal Price;
            public bool Incomplete;
            public DateOnly? RunDate;
        }

        /// <summary>جمع‌کننده‌ی یک غذا (در کل، در یک شعبه یا در یک روز). وضعیت HIFO هر روز برای همه‌ی ردیف‌های آن روز یکی است.</summary>
        private sealed class Acc
        {
            public decimal Qty, Net, QtyCov, NetCov, Cost;
            public bool Incomplete;
            public readonly SortedSet<DateOnly> RunDates = new();
            public readonly HashSet<DateOnly> Days = new(), CovDays = new(), NoRun = new(), NotInRun = new(), NoPrice = new(), StaleDays = new();
            public int MaxRunAge;
            public readonly SortedSet<string> Items = new(StringComparer.Ordinal);

            public void Add(DateOnly day, decimal qty, decimal net, DayHifo h, string itemTitle)
            {
                Qty += qty; Net += net; Days.Add(day);
                if (!string.IsNullOrWhiteSpace(itemTitle)) Items.Add(itemTitle);
                switch (h.Status)
                {
                    case HifoStatus.Ok:
                        QtyCov += qty; NetCov += net; Cost += qty * h.Price;
                        CovDays.Add(day); RunDates.Add(h.RunDate!.Value);
                        if (h.Incomplete) Incomplete = true;
                        var age = day.DayNumber - h.RunDate!.Value.DayNumber;
                        if (age > StaleRunDays) { StaleDays.Add(day); if (age > MaxRunAge) MaxRunAge = age; }
                        break;
                    case HifoStatus.NoRun: NoRun.Add(day); break;
                    case HifoStatus.NotInRun: NotInRun.Add(day); break;
                    default: NoPrice.Add(day); break;
                }
            }

            public FoodCostLine ToLine()
            {
                var line = new FoodCostLine
                {
                    Quantity = Qty,
                    NetSales = R2(Net),
                    AvgPrice = AvgPriceOf(Qty, Net),
                    SalesDays = Days.Count,
                    CoveredDays = CovDays.Count,
                    HifoRunDates = RunDates.Select(Iso).ToList(),
                    SepidzItems = Items.ToList()
                };
                line.HifoCost = HifoUnitOf(Cost, QtyCov);
                if (Qty <= 0 || Net <= 0) line.Reason = ReasonZeroSales;
                else if (CovDays.Count == 0)
                    line.Reason = NoPrice.Count > 0 ? ReasonNoPrice : NotInRun.Count > 0 ? ReasonNotInRun : ReasonNoRun;
                else if (QtyCov <= 0 || NetCov <= 0) line.Reason = ReasonZeroSales;
                else
                {
                    // HIFO دوره ÷ قیمت دوره = (Σ مقدار×HIFO ÷ Σ مقدار) ÷ (Σ خالص ÷ Σ مقدار) = Σ مقدار×HIFO ÷ Σ خالص
                    line.FoodCostPct = FoodCostPctOf(Qty, Net, true, QtyCov, NetCov, Cost);
                    line.Incomplete = Incomplete;
                }
                var uncovered = Days.Count - CovDays.Count;
                if (CovDays.Count > 0 && uncovered > 0)
                {
                    var why = NoRun.Count > 0 ? ReasonNoRun : NotInRun.Count > 0 ? ReasonNotInRun : ReasonNoPrice;
                    line.Warnings.Add(uncovered.ToString(CultureInfo.InvariantCulture) + " روز از " + Days.Count.ToString(CultureInfo.InvariantCulture) +
                                      " روز فروش بدون HIFO (" + why + ")؛ فودکاست فقط روی روزهای دارای HIFO است.");
                }
                if (line.FoodCostPct != null && Incomplete) line.Warnings.Add("HIFO ناقص: برخی اجزای BOM قیمت ندارند.");
                if (StaleDays.Count > 0)
                    line.Warnings.Add("اجرای HIFO قدیمی: برای " + StaleDays.Count.ToString(CultureInfo.InvariantCulture) + " روز، اجرای HIFO به‌کاررفته بیش از " +
                                      StaleRunDays.ToString(CultureInfo.InvariantCulture) + " روز قدیمی‌تر است (تا " + MaxRunAge.ToString(CultureInfo.InvariantCulture) + " روز)؛ HIFO تازه ذخیره کنید.");
                return line;
            }
        }
    }

    /// <summary>خروجی اکسل فودکاست: «فودکاست غذاها»، «به تفکیک شعبه»، «روز به روز»، «اتصال‌نشده» و «مشخصات».</summary>
    public static class HifoFoodCostExcel
    {
        public static byte[] Build(FoodCostResult r, string? branchTitle, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            string[] lineHeaders =
            {
                "کد", "غذا", "واحد", "مقدار", "فروش خالص (" + currency + ")", "میانگین قیمت فروش (" + currency + ")",
                "HIFO (" + currency + ")", "فودکاست ٪", "اجرای HIFO", "ناقص", "علت / هشدار"
            };

            void Lines(IXLWorksheet ws, IEnumerable<FoodCostLine> lines, string? firstHeader, Func<FoodCostLine, string>? first)
            {
                ws.RightToLeft = true;
                var headers = first == null ? lineHeaders : new[] { firstHeader! }.Concat(lineHeaders).ToArray();
                for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
                var h = ws.Range(1, 1, 1, headers.Length);
                h.Style.Font.Bold = true;
                h.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
                var row = 2;
                var o = first == null ? 0 : 1;
                foreach (var l in lines)
                {
                    if (first != null) ws.Cell(row, 1).Value = first(l);
                    ws.Cell(row, o + 1).Value = l.Code;
                    ws.Cell(row, o + 2).Value = l.Title;
                    ws.Cell(row, o + 3).Value = l.Unit;
                    ws.Cell(row, o + 4).Value = l.Quantity;
                    ws.Cell(row, o + 5).Value = Math.Round(l.NetSales / div, 0, MidpointRounding.AwayFromZero);
                    if (l.AvgPrice != null) ws.Cell(row, o + 6).Value = Math.Round(l.AvgPrice.Value / div, 0, MidpointRounding.AwayFromZero);
                    if (l.HifoCost != null) ws.Cell(row, o + 7).Value = Math.Round(l.HifoCost.Value / div, 0, MidpointRounding.AwayFromZero);
                    if (l.FoodCostPct != null) ws.Cell(row, o + 8).Value = l.FoodCostPct.Value; else ws.Cell(row, o + 8).Value = "—";
                    ws.Cell(row, o + 9).Value = string.Join("، ", l.HifoRunDates.Select(d => TehranTime.ToJalali(DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture))));
                    ws.Cell(row, o + 10).Value = l.Incomplete ? "ناقص" : "";
                    ws.Cell(row, o + 11).Value = string.Join(" | ", new[] { l.Reason }.Concat(l.Warnings).Where(x => !string.IsNullOrEmpty(x)));
                    row++;
                }
                if (row == 2) ws.Cell(2, 1).Value = "بدون داده";
                foreach (var c in new[] { o + 5, o + 6, o + 7 }) ws.Column(c).Style.NumberFormat.Format = "#,##0";
                ws.Column(o + 4).Style.NumberFormat.Format = "#,##0.###";
                ws.Column(o + 8).Style.NumberFormat.Format = "0.0";
                ws.Columns(1, headers.Length - 1).AdjustToContents(1, Math.Min(row, 500));
                ws.Column(headers.Length).Width = 60;
                ws.SheetView.FreezeRows(1);
            }

            Lines(wb.Worksheets.Add("فودکاست غذاها"), r.Dishes, null, null);
            Lines(wb.Worksheets.Add("به تفکیک شعبه"), r.Dishes.SelectMany(d => d.Branches ?? new List<FoodCostLine>()), "شعبه", l => l.BranchTitle);
            Lines(wb.Worksheets.Add("روز به روز"), r.Days, "روز", l => TehranTime.ToJalali(DateOnly.ParseExact(l.Date!, "yyyy-MM-dd", CultureInfo.InvariantCulture)));

            var un = wb.Worksheets.Add("اتصال‌نشده");
            un.RightToLeft = true;
            var uh = new[] { "کد سپیدز", "کالای سپیدز", "کد کالای انبار", "مقدار", "فروش خالص (" + currency + ")", "پیشنهاد اتصال" };
            for (var c = 0; c < uh.Length; c++) un.Cell(1, c + 1).Value = uh[c];
            un.Range(1, 1, 1, uh.Length).Style.Font.Bold = true;
            var ur = 2;
            foreach (var u in r.Unlinked)
            {
                un.Cell(ur, 1).Value = u.ItemNumber;
                un.Cell(ur, 2).Value = u.ItemTitle;
                un.Cell(ur, 3).Value = u.GoodsCode;
                un.Cell(ur, 4).Value = u.Quantity;
                un.Cell(ur, 5).Value = Math.Round(u.NetSales / div, 0, MidpointRounding.AwayFromZero);
                un.Cell(ur, 6).Value = u.SuggestedPfaId == null ? "" : u.SuggestedCode + " — " + u.SuggestedTitle;
                ur++;
            }
            if (ur == 2) un.Cell(2, 1).Value = "همه‌ی کالاهای فروخته‌شده متصل یا نادیده‌اند";
            un.Column(5).Style.NumberFormat.Format = "#,##0";
            un.Columns().AdjustToContents(1, Math.Min(ur, 500));

            var spec = wb.Worksheets.Add("مشخصات");
            spec.RightToLeft = true;
            var info = new (string, string)[]
            {
                ("بازه", TehranTime.ToJalali(DateOnly.ParseExact(r.From, "yyyy-MM-dd", CultureInfo.InvariantCulture)) + " تا " + TehranTime.ToJalali(DateOnly.ParseExact(r.To, "yyyy-MM-dd", CultureInfo.InvariantCulture))),
                ("شعبه", branchTitle ?? "همه‌ی شعب"),
                ("فروش خالص", "TotalPrice − TotalDiscount گزارش «خلاصه فروش به تفکیک کالا» سپیدز (بدون مالیات، سرویس و کرایه؛ فاکتورهای باطل‌شده بیرون)"),
                ("میانگین قیمت فروش", "Σ فروش خالص ÷ Σ مقدار (همه‌ی شعب با وزن مقدار)"),
                ("HIFO روز", "آخرین اجرای HIFO ذخیره‌شده در همان روز یا قبل از آن"),
                ("HIFO دوره", "Σ(مقدار روز × HIFO روز) ÷ Σ مقدار (فقط روزهای دارای HIFO)"),
                ("فودکاست ٪", "HIFO دوره ÷ قیمت فروش همان روزها × ۱۰۰"),
                ("فودکاست ٪ کل", r.TotalFoodCostPct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"),
                ("روزهای دریافت‌نشده", r.MissingDays.Count == 0 ? "—" : string.Join("، ", r.MissingDays.Select(d => TehranTime.ToJalali(DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture))))),
                ("واحد پول", currency)
            };
            for (var i = 0; i < info.Length; i++) { spec.Cell(i + 1, 1).Value = info[i].Item1; spec.Cell(i + 1, 2).Value = info[i].Item2; }
            spec.Column(1).Style.Font.Bold = true;
            spec.Column(1).Width = 22;
            spec.Column(2).Width = 100;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
