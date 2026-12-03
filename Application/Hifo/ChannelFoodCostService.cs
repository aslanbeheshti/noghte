using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    // ======================================================================= ورودی و خروجی

    /// <summary>مشاهدهٔ محاسبه‌شدهٔ فروش و بهای روز برای داشبورد مقایسه.</summary>
    public sealed record ChannelFoodCostFact(DateOnly Date, int PfaId, string Title, string ChannelKey, string ChannelLabel,
        int ChannelMask, int? RunId, bool Covered, bool Incomplete, decimal Quantity, decimal NetSales,
        decimal UnitFood, decimal UnitPackaging, IReadOnlyList<ChannelIngredient>? Ingredients = null, int? BranchId = null,
        int? BrandId = null);

    /// <summary>ورودی «فودکاست به تفکیک کانال» (هزینه‌ی کانال، فاز B).</summary>
    public sealed class ChannelFoodCostQuery
    {
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        /// <summary>شعبه‌ی اپ؛ null = همه‌ی شعب نگاشت‌شده</summary>
        public int? BranchId { get; init; }
        /// <summary>کلید مجموعه‌ی کانال (مثل «1» یا «4,5»)، «none» = بدون کانال؛ null یا خالی = همه</summary>
        public string? Channel { get; init; }
        /// <summary>۱ = اجراهای HIFO ذخیره‌شده (آخرین اجرا تا روز فروش)؛ ۲ = نتیجه‌ی مدل دوم (کش)</summary>
        public int Model { get; init; } = 1;
        /// <summary>فقط مدل ۲: تاریخ ارزیابی</summary>
        public DateOnly? EvalDate { get; init; }
        /// <summary>برند (HifoBrands)؛ هر منوی این برند. null = همه</summary>
        public int? BrandId { get; init; }
        /// <summary>منو (HifoMenus)؛ اگر برند هم داده شده باید متعلق به همان باشد. null = همه</summary>
        public int? MenuId { get; init; }
        public IReadOnlyList<int> BranchIds { get; init; } = [];
        public IReadOnlyList<string> ChannelKeys { get; init; } = [];
        public IReadOnlyList<int> BrandIds { get; init; } = [];
        public IReadOnlyList<int> MenuIds { get; init; } = [];
    }

    /// <summary>گزینه‌ی فیلتر برند</summary>
    public sealed class ChannelFoodCostBrandOption
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    /// <summary>گزینه‌ی فیلتر منو (فهرست منو در UI از برند انتخاب‌شده پیروی می‌کند)</summary>
    public sealed class ChannelFoodCostMenuOption
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public int BrandId { get; set; }
        public bool IsActive { get; set; }
    }

    /// <summary>یک غذا در یک مجموعه‌ی کانال (یا «بدون کانال») در کل بازه.</summary>
    public sealed class ChannelFoodCostLine
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        /// <summary>کلید مجموعه‌ی کانال («1»، «4,5»)؛ خالی = بدون کانال</summary>
        public string ChannelKey { get; set; } = string.Empty;
        public List<int> Channels { get; set; } = new();
        public string ChannelLabel { get; set; } = string.Empty;
        public bool NoChannel { get; set; }
        /// <summary>روش‌های فروش سپیدز این ردیف</summary>
        public List<string> Methods { get; set; } = new();
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        public decimal CoveredQuantity { get; set; }
        public decimal CoveredNet { get; set; }
        /// <summary>Σ مقدار × بهای غذای واحد (بدون بسته‌بندی) روزهای پوشش‌دار</summary>
        public decimal FoodCost { get; set; }
        /// <summary>Σ مقدار × بهای بسته‌بندی واحد روزهای پوشش‌دار</summary>
        public decimal PackagingCost { get; set; }
        public decimal? AvgPrice { get; set; }
        public decimal? UnitFoodCost { get; set; }
        public decimal? UnitPackagingCost { get; set; }
        /// <summary>فودکاست ٪ بدون بسته‌بندی = Σ غذا ÷ Σ فروش خالص پوشش‌دار × ۱۰۰</summary>
        public decimal? FoodCostPct { get; set; }
        /// <summary>فودکاست ٪ با بسته‌بندی = Σ (غذا + بسته‌بندی) ÷ Σ فروش خالص پوشش‌دار × ۱۰۰</summary>
        public decimal? FoodCostPctWithPackaging { get; set; }
        public bool Incomplete { get; set; }
        public int SalesDays { get; set; }
        public int CoveredDays { get; set; }
        public string? Reason { get; set; }
        public List<string> Warnings { get; set; } = new();
    }

    /// <summary>جمع یک مجموعه‌ی کانال روی غذاهایی که فودکاست دارند (همان قاعده‌ی جمع تب فودکاست).</summary>
    public sealed class ChannelFoodCostTotal
    {
        public string ChannelKey { get; set; } = string.Empty;
        public List<int> Channels { get; set; } = new();
        public string ChannelLabel { get; set; } = string.Empty;
        public bool NoChannel { get; set; }
        public List<string> Methods { get; set; } = new();
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        public decimal CoveredNet { get; set; }
        public decimal FoodCost { get; set; }
        public decimal PackagingCost { get; set; }
        public decimal? FoodCostPct { get; set; }
        public decimal? FoodCostPctWithPackaging { get; set; }
        public int Dishes { get; set; }
    }

    public sealed class ChannelFoodCostResult
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public string? Channel { get; set; }
        public int Model { get; set; } = 1;
        public string? EvalDate { get; set; }
        /// <summary>فیلتر برند (null = همه)</summary>
        public int? BrandId { get; set; }
        /// <summary>فیلتر منو (null = همه)</summary>
        public int? MenuId { get; set; }
        /// <summary>ردیف‌های غذا × مجموعه‌ی کانال (فقط کانال‌دار)</summary>
        public List<ChannelFoodCostLine> Rows { get; set; } = new();
        /// <summary>ردیف‌های روش‌های «بدون کانال» (جدا؛ در جمع کانال‌ها نیستند)</summary>
        public List<ChannelFoodCostLine> NoChannelRows { get; set; } = new();
        /// <summary>جمع هر مجموعه‌ی کانال</summary>
        public List<ChannelFoodCostTotal> Channels { get; set; } = new();
        /// <summary>جمع همه‌ی کانال‌ها (بدون «بدون کانال»)</summary>
        public ChannelFoodCostTotal Total { get; set; } = new();
        public ChannelFoodCostTotal? NoChannelTotal { get; set; }
        internal bool IncludeNoChannel { get; init; }
        /// <summary>روزهایی که اجرای HIFO به‌کاررفته‌شان داده‌ی کانال ندارد (پیش از این قابلیت ذخیره شده) — yyyy-MM-dd</summary>
        public List<string> RecomputeDays { get; set; } = new();
        /// <summary>روزهایی که فروش کالا دارند ولی فروش به تفکیک کانال ندارند (yyyy-MM-dd)</summary>
        public List<string> MissingChannelDays { get; set; } = new();
        public decimal UnlinkedNetSales { get; set; }
        public List<FoodCostBranchOption> BranchOptions { get; set; } = new();
        /// <summary>گزینه‌های فیلتر کانال: مجموعه‌های کانال روش‌های نگاشت‌شده + «بدون کانال»</summary>
        public List<ChannelFoodCostTotal> ChannelOptions { get; set; } = new();
        /// <summary>گزینه‌های فیلتر برند: فعال‌ها + غیرفعال‌هایی که در بازه تخصیص دارند</summary>
        public List<ChannelFoodCostBrandOption> BrandOptions { get; set; } = new();
        /// <summary>گزینه‌های فیلتر منو (با برند): فعال‌ها + غیرفعال‌هایی که در بازه تخصیص دارند</summary>
        public List<ChannelFoodCostMenuOption> MenuOptions { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
    }

    // ======================================================================= محاسبه

    /// <summary>
    /// «فودکاست به تفکیک کانال» (فاز B): فروش هر روز × شعبه × کالا × روش فروش سپیدز (<see cref="SepidzItemChannelSale"/>)،
    /// کالا → غذا با اتصال‌های تأییدشده‌ی تب فودکاست، روش فروش → مجموعه‌ی کانال ERP با «SepidzChannelMap».
    /// بهای هر فروش = مقدار × غذا(S) و جدا مقدار × بسته‌بندی(S) از گروه‌های هزینه‌ی کانال BOM غذا
    /// (ردیفی که در «هر کدام» از کانال‌های S فعال است). مدل ۱ از اجرای HIFO ذخیره‌شده‌ی همان روز یا قبل (HifoRunItems.ChannelCostJson)،
    /// مدل ۲ از نتیجه‌ی کش‌شده‌ی مدل دوم. فقط دیتابیس اپ خوانده می‌شود؛ ERP و سپیدز تماس ندارند.
    /// </summary>
    public sealed class ChannelFoodCostService
    {
        public const int MaxRangeDays = 366;
        public const string ReasonRecompute = "اجرای HIFO این روز داده‌ی کانال ندارد؛ برای این تاریخ دوباره محاسبه کنید";
        public const string ReasonNoModel2Day = "مدل دوم برای این روز بهایی ندارد";
        public const string NoChannelKey = "none";
        public const string RecomputeMessage = "برای این تاریخ دوباره محاسبه کنید";
        public const string ReasonModel2NoChannel = "بدون داده‌ی کانال؛ مدل ۲ را دوباره محاسبه کنید";
        public const string InvalidChannelMessage = "کانال نامعتبر است.";
        public const string InvalidBrandMessage = "برند نامعتبر است.";
        public const string InvalidMenuMessage = "منو نامعتبر است.";
        public const string MenuBrandMismatchMessage = "منوی انتخاب‌شده متعلق به این برند نیست.";
        /// <summary>واحد نامعلوم (غذای بیرون از اجرا)</summary>
        public const string NoUnit = "—";

        /// <summary>
        /// فیلتر کانال: خالی = همه (null)؛ دقیقاً «none» = بدون کانال (رشته‌ی خالی)؛ وگرنه فهرست شناسه‌های ۱..۵ جدا با ویرگول
        /// (هر توکن باید معتبر باشد). نامعتبر → false.
        /// </summary>
        internal static bool TryFilter(string? channel, out string? filter)
        {
            filter = null;
            if (string.IsNullOrWhiteSpace(channel)) return true;
            var t = channel.Trim();
            if (t == NoChannelKey) { filter = string.Empty; return true; }
            var ids = new List<int>();
            foreach (var tok in t.Split(','))
            {
                if (!int.TryParse(tok.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || !ErpSalesChannels.Titles.ContainsKey(n)) return false;
                ids.Add(n);
            }
            filter = KeyOf(ids);
            return true;
        }

        /// <summary>«بدون کانال»: بها با همه‌ی ردیف‌های BOM (همه‌ی کانال‌های ۱ تا ۵) — فقط برای نمایش جدا</summary>
        internal static readonly int AllChannelsMask = ChannelCostGroup.MaskOf(ErpSalesChannels.Titles.Keys);

        private readonly AppDbContext _db;
        private readonly ISepidzChannelSalesService _channels;

        public ChannelFoodCostService(AppDbContext db, ISepidzChannelSalesService channels)
        {
            _db = db;
            _channels = channels;
        }

        /// <summary>
        /// بررسی فیلتر برند/منو: برند یا منوی ناموجود → پیام خطا؛ منویی که متعلق به برند داده‌شده نیست → پیام خطا؛ درست → null.
        /// پیش از جست‌وجوی کش مدل ۲ در کنترلر هم صدا زده می‌شود.
        /// </summary>
        public async Task<string?> CheckBrandMenuAsync(int? brandId, int? menuId, CancellationToken ct = default)
        {
            if (brandId != null && !await _db.HifoBrands.AsNoTracking().AnyAsync(b => b.Id == brandId, ct)) return InvalidBrandMessage;
            if (menuId == null) return null;
            var menu = await _db.HifoMenus.AsNoTracking().Where(m => m.Id == menuId).Select(m => new { m.BrandId }).FirstOrDefaultAsync(ct);
            if (menu == null) return InvalidMenuMessage;
            return brandId != null && menu.BrandId != brandId ? MenuBrandMismatchMessage : null;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        internal static string KeyOf(IEnumerable<int> channels)
            => string.Join(",", channels.Distinct().OrderBy(c => c).Select(c => c.ToString(CultureInfo.InvariantCulture)));

        private enum St { Ok, NoRun, NotInRun, NoPrice, Recompute, NoModel2 }

        private struct DayCost
        {
            public St Status;
            public string? Reason;
            public List<ChannelCostGroup>? Groups;
            public bool Incomplete;
            public int? RunId;
            public IReadOnlyList<ChannelIngredient>? Ingredients;
        }

        private sealed class RunItem
        {
            public int RunId { get; set; }
            public int PfaId { get; set; }
            public string Code { get; set; } = string.Empty;
            public string Title { get; set; } = string.Empty;
            public string Unit { get; set; } = string.Empty;
            public decimal? HifoPrice { get; set; }
            public string? HifoSource { get; set; }
            public bool Incomplete { get; set; }
            public string? ChannelCostJson { get; set; }
        }

        /// <param name="model2">مدل ۲: نتیجه‌ی کش‌شده‌ی همان بازه، شعبه و تاریخ ارزیابی (فراخواننده پیدا می‌کند)</param>
        public async Task<(ChannelFoodCostResult? Result, string? Error)> BuildAsync(ChannelFoodCostQuery q, Model2Result? model2 = null,
            CancellationToken ct = default, Action<ChannelFoodCostFact>? observe = null, bool includeAllBrandMenuOptions = false)
        {
            if (q.From > q.To) return (null, "«از تاریخ» بعد از «تا تاریخ» است.");
            if (q.To.DayNumber - q.From.DayNumber + 1 > MaxRangeDays) return (null, "حداکثر " + MaxRangeDays + " روز در هر گزارش.");
            if (q.Model is not (1 or 2)) return (null, "مدل باید ۱ یا ۲ باشد.");
            if (q.Model == 2 && model2 == null) return (null, "نتیجه‌ی مدل دوم برای این بازه پیدا نشد.");
            if (!TryFilter(q.Channel, out var filter)) return (null, InvalidChannelMessage);
            var channelKeys = new HashSet<string>(StringComparer.Ordinal);
            if (filter != null) channelKeys.Add(filter);
            foreach (var channel in q.ChannelKeys)
            {
                if (!TryFilter(channel, out var key) || key == null) return (null, InvalidChannelMessage);
                channelKeys.Add(key);
            }
            var branchIds = SelectedIds(q.BranchIds, q.BranchId);

            // ---- برند و منو: یک بار در هر درخواست؛ منوی هر (غذا، روز) = آخرین تخصیص با EffectiveFrom ≤ روز (همان قاعده‌ی تب «برند و منو») ----
            var brands = await _db.HifoBrands.AsNoTracking().ToListAsync(ct);
            var menus = await _db.HifoMenus.AsNoTracking().ToListAsync(ct);
            var brandIds = SelectedIds(q.BrandIds, q.BrandId);
            var menuIds = SelectedIds(q.MenuIds, q.MenuId);
            if (brandIds.Except(brands.Select(b => b.Id)).Any()) return (null, InvalidBrandMessage);
            var selectedMenus = menus.Where(m => menuIds.Contains(m.Id)).ToList();
            if (selectedMenus.Count != menuIds.Count) return (null, InvalidMenuMessage);
            if (brandIds.Count > 0 && selectedMenus.Any(m => !brandIds.Contains(m.BrandId))) return (null, MenuBrandMismatchMessage);
            var assignments = (await _db.HifoMenuAssignments.AsNoTracking().Select(a => new { a.PfaId, a.MenuId, a.EffectiveFrom }).ToListAsync(ct))
                .GroupBy(a => a.PfaId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.EffectiveFrom).Select(a => (a.EffectiveFrom, a.MenuId)).ToList());
            HashSet<int>? allowedMenus = menuIds.Count > 0 ? menuIds
                : brandIds.Count > 0 ? menus.Where(m => brandIds.Contains(m.BrandId)).Select(m => m.Id).ToHashSet()
                : null;
            var menuBrand = menus.ToDictionary(m => m.Id, m => m.BrandId);
            int? MenuOn(int pfa, DateOnly day)
            {
                if (!assignments.TryGetValue(pfa, out var list)) return null;
                int? m = null;
                foreach (var (eff, menu) in list) { if (eff <= day) m = menu; else break; }
                return m;
            }

            var branchMap = await _db.SepidzBranchMaps.AsNoTracking()
                .Where(m => !m.Ignored && m.BranchId != null)
                .ToDictionaryAsync(m => m.SepidzBranchId, m => m.BranchId!.Value, ct);
            var appBranches = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
            var sepidzIds = branchMap.Where(kv => branchIds.Count == 0 || branchIds.Contains(kv.Value)).Select(kv => kv.Key).ToList();

            // جمع در SQL: روز × کالا × روش فروش (شعبه پس از فیلتر مهم نیست)
            var sales = await _db.SepidzItemChannelSales.AsNoTracking()
                .Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To && sepidzIds.Contains(s.SepidzBranchId))
                .GroupBy(s => new { s.SaleDate, s.ItemNumber, s.SaleMethodTitle })
                .Select(g => new { g.Key.SaleDate, g.Key.ItemNumber, g.Key.SaleMethodTitle, Quantity = g.Sum(x => x.Quantity), NetSales = g.Sum(x => x.NetSales) })
                .ToListAsync(ct);

            var itemDays = await _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To && sepidzIds.Contains(s.SepidzBranchId))
                .Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct);
            var channelDays = (await _db.SepidzItemChannelSales.AsNoTracking()
                    .Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To && sepidzIds.Contains(s.SepidzBranchId))
                    .Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct))
                .Select(x => (x.SaleDate, x.SepidzBranchId)).ToHashSet();

            var numbers = sales.Select(s => s.ItemNumber).Distinct().ToList();
            var maps = await _db.SepidzItemMaps.AsNoTracking().Where(m => numbers.Contains(m.ItemNumber)).ToDictionaryAsync(m => m.ItemNumber, ct);
            var config = await _channels.GetMapAsync(ct);

            // ---- منبع بها ----
            var linkedPfas = maps.Values.Where(m => m.Confirmed && !m.Ignored && m.PfaId != null).Select(m => m.PfaId!.Value).Distinct().ToList();
            var runFor = new Dictionary<DateOnly, (int Id, DateOnly Date)?>();
            var runItems = new Dictionary<(int, int), RunItem>();
            if (q.Model == 1)
            {
                // فقط آخرین اجرا تا «از تاریخ» و اجراهای داخل بازه؛ چند اجرا در یک روز → بزرگ‌ترین شناسه (قطعی)
                var before = await _db.HifoRuns.AsNoTracking().Where(r => r.RunDate <= q.From)
                    .OrderByDescending(r => r.RunDate).ThenByDescending(r => r.Id).Select(r => new { r.Id, r.RunDate }).FirstOrDefaultAsync(ct);
                var inside = await _db.HifoRuns.AsNoTracking().Where(r => r.RunDate > q.From && r.RunDate <= q.To)
                    .Select(r => new { r.Id, r.RunDate }).ToListAsync(ct);
                var runs = (before == null ? inside : inside.Append(before)).OrderBy(r => r.RunDate).ThenBy(r => r.Id).ToList();
                var k = -1;
                for (var d = q.From; ; d = d.AddDays(1))
                {
                    while (k + 1 < runs.Count && runs[k + 1].RunDate <= d) k++;
                    runFor[d] = k < 0 ? null : (runs[k].Id, runs[k].RunDate);
                    if (d == q.To) break;
                }
                var used = runFor.Values.Where(v => v != null).Select(v => v!.Value.Id).Distinct().ToList();
                runItems = (await _db.HifoRunItems.AsNoTracking()
                        .Where(i => used.Contains(i.HifoRunId) && linkedPfas.Contains(i.PfaId))
                        .Select(i => new RunItem
                        {
                            RunId = i.HifoRunId, PfaId = i.PfaId, Code = i.Code, Title = i.Title, Unit = i.Unit, HifoPrice = i.HifoPrice,
                            HifoSource = i.HifoSource, Incomplete = i.Incomplete, ChannelCostJson = i.ChannelCostJson
                        })
                        .ToListAsync(ct))
                    .GroupBy(i => (i.RunId, i.PfaId)).ToDictionary(g => g.Key, g => g.First());
            }
            var m2Lines = model2?.Dishes.ToDictionary(d => d.PfaId) ?? new Dictionary<int, Model2Line>();
            var m2Days = model2?.Dishes.SelectMany(d => d.Days.Select(x => (d.PfaId, x))).GroupBy(t => (t.PfaId, t.x.Date))
                .ToDictionary(g => g.Key, g => g.First().x) ?? new Dictionary<(int, string), Model2DayRow>();

            var parsed = new Dictionary<(int, int), List<ChannelCostGroup>?>();
            var recomputeDays = new SortedSet<DateOnly>();
            var m2NoChannel = false;
            // نام، کد و واحد غذا از تازه‌ترین اجرای به‌کاررفته (مثل HifoFoodCostService.Remember)
            var meta = new Dictionary<int, (string Code, string Title, string Unit, DateOnly At)>();

            DayCost CostOf(int pfa, DateOnly day)
            {
                if (q.Model == 2)
                {
                    if (m2Lines.TryGetValue(pfa, out var ml) && !meta.ContainsKey(pfa))
                        meta[pfa] = (ml.Code, ml.Title, string.IsNullOrEmpty(ml.Unit) ? NoUnit : ml.Unit, DateOnly.MaxValue);
                    if (!m2Days.TryGetValue((pfa, Iso(day)), out var dr)) return new DayCost { Status = St.NoModel2, Reason = ReasonNoModel2Day };
                    if (!dr.Covered || dr.UnitCost == null) return new DayCost { Status = St.NoPrice, Reason = dr.Reason ?? HifoModel2Service.ReasonNoPrice };
                    // بدون گروه کانال (مثلاً نتیجه‌ی کش‌شده‌ی پیش از این قابلیت): بیرون از اعداد کانال، مثل «دوباره محاسبه» مدل ۱
                    if (dr.ChannelGroups == null) { m2NoChannel = true; return new DayCost { Status = St.Recompute, Reason = ReasonModel2NoChannel }; }
                    return new DayCost { Status = St.Ok, Incomplete = dr.Incomplete, Groups = dr.ChannelGroups, Ingredients = dr.ChannelIngredients };
                }
                var run = runFor[day];
                if (run == null) return new DayCost { Status = St.NoRun, Reason = HifoFoodCostService.ReasonNoRun };
                if (!runItems.TryGetValue((run.Value.Id, pfa), out var item)) return new DayCost { Status = St.NotInRun, Reason = HifoFoodCostService.ReasonNotInRun };
                if (!meta.TryGetValue(pfa, out var mm) || run.Value.Date >= mm.At)
                    meta[pfa] = (item.Code, item.Title, string.IsNullOrEmpty(item.Unit) ? NoUnit : item.Unit, run.Value.Date);
                if (item.HifoPrice is not > 0) return new DayCost { Status = St.NoPrice, Reason = HifoFoodCostService.ReasonNoPrice };
                List<ChannelCostGroup>? groups;
                if (item.HifoSource != HifoSources.Bom)
                    // کالای نهایی بدون BOM (نوشیدنی…): همان قیمت HIFO، غذا، همه‌ی کانال‌ها
                    groups = new List<ChannelCostGroup> { new() { Mask = 0, Cost = item.HifoPrice.Value } };
                else
                {
                    if (!parsed.TryGetValue((run.Value.Id, pfa), out groups))
                        parsed[(run.Value.Id, pfa)] = groups = ChannelCostGroup.Parse(item.ChannelCostJson);
                    if (groups == null)
                    {
                        recomputeDays.Add(run.Value.Date);
                        return new DayCost { Status = St.Recompute, Reason = ReasonRecompute };
                    }
                }
                return new DayCost { Status = St.Ok, Groups = groups, Incomplete = item.Incomplete,
                    RunId = item.HifoSource == HifoSources.Bom ? run.Value.Id : null };
            }

            var accs = new Dictionary<(int Pfa, string Key), Acc>();
            decimal unlinkedNet = 0;
            var methodsByKey = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (var s in sales)
            {
                maps.TryGetValue(s.ItemNumber, out var map);
                if (map is { Ignored: true }) continue;
                if (map == null || !map.Confirmed || map.PfaId == null) { unlinkedNet += s.NetSales; continue; }
                var pfa = map.PfaId.Value;
                // فیلتر برند/منو روی منوی روز فروش؛ غذای بدون منو در آن روز بیرون می‌ماند
                if (allowedMenus != null && !(MenuOn(pfa, s.SaleDate) is int saleMenu && allowedMenus.Contains(saleMenu))) continue;
                var channels =s.SaleMethodTitle == SepidzItemChannelSale.UnknownMethod ? new List<int>() : config.ChannelsOf(s.SaleMethodTitle);
                var key = KeyOf(channels);
                if (!methodsByKey.TryGetValue(key, out var ms)) methodsByKey[key] = ms = new SortedSet<string>(StringComparer.Ordinal);
                ms.Add(s.SaleMethodTitle);
                // فیلتر کانال پیش از بها: روزهای «دوباره محاسبه» فقط از ردیف‌های نمایش‌داده‌شده
                if (channelKeys.Count != 0 && !channelKeys.Contains(key)) continue;

                var c = CostOf(pfa, s.SaleDate);
                if (!meta.ContainsKey(pfa)) meta[pfa] = (map.PfaCode, map.PfaTitle, NoUnit, DateOnly.MinValue);
                if (!accs.TryGetValue((pfa, key), out var acc)) accs[(pfa, key)] = acc = new Acc { Channels = channels };
                acc.Methods.Add(s.SaleMethodTitle);
                var mask = channels.Count == 0 ? AllChannelsMask : ChannelCostGroup.MaskOf(channels);
                var (food, pack) = acc.Add(s.SaleDate, s.Quantity, s.NetSales, c, mask);
                var saleMenu = MenuOn(pfa, s.SaleDate);
                int? brandId = saleMenu is int sm && menuBrand.TryGetValue(sm, out var bId) ? bId : null;
                if (observe != null)
                    observe(new ChannelFoodCostFact(s.SaleDate, pfa, meta[pfa].Title, key.Length == 0 ? NoChannelKey : key,
                        ErpSalesChannels.Label(channels), mask, c.RunId, c.Status == St.Ok, c.Incomplete,
                        s.Quantity, s.NetSales, food, pack, c.Ingredients, branchMap.GetValueOrDefault(s.SepidzBranchId), brandId));
            }

            var result = new ChannelFoodCostResult
            {
                From = Iso(q.From), To = Iso(q.To), BranchId = q.BranchId, Channel = filter == null ? null : filter.Length == 0 ? NoChannelKey : filter,
                IncludeNoChannel = channelKeys.Contains(string.Empty),
                Model = q.Model, EvalDate = q.Model == 2 ? model2?.EvalDate : null,
                BrandId = q.BrandId, MenuId = q.MenuId,
                UnlinkedNetSales = unlinkedNet,
                RecomputeDays = recomputeDays.Select(Iso).ToList(),
                MissingChannelDays = itemDays.Where(x => !channelDays.Contains((x.SaleDate, x.SepidzBranchId)))
                    .Select(x => x.SaleDate).Distinct().OrderBy(d => d).Select(Iso).ToList(),
                BranchOptions = branchMap.Values.Distinct()
                    .Select(id => new FoodCostBranchOption { Id = id, Title = appBranches.TryGetValue(id, out var t) ? t : "#" + id })
                    .OrderBy(o => o.Title, StringComparer.Ordinal).ToList()
            };

            // گزینه‌های کانال: همه‌ی مجموعه‌های نگاشت (حتی بدون فروش در این بازه) + «بدون کانال»
            var optionKeys = (config.Methods ?? new()).Where(m => m != null && (m.Channels?.Count ?? 0) > 0)
                .Select(m => KeyOf(m.Channels)).Concat(methodsByKey.Keys.Where(k => k.Length > 0)).Distinct(StringComparer.Ordinal)
                .Select(k => Parse(k)).OrderBy(l => l.FirstOrDefault()).ThenBy(l => l.Count).ToList();
            result.ChannelOptions = optionKeys.Select(l => new ChannelFoodCostTotal
            {
                ChannelKey = KeyOf(l), Channels = l, ChannelLabel = ErpSalesChannels.Label(l),
                Methods = (config.Methods ?? new()).Where(m => m != null && KeyOf(m.Channels ?? new()) == KeyOf(l)).Select(m => m.Title).ToList()
            }).ToList();
            result.ChannelOptions.Add(new ChannelFoodCostTotal { ChannelKey = NoChannelKey, NoChannel = true, ChannelLabel = ErpSalesChannels.NoChannelLabel });

            // گزینه‌های برند و منو: فعال‌ها + غیرفعال‌هایی که در بازه تخصیص دارند (+ همان برند/منوی انتخاب‌شده)
            var menusInRange = new HashSet<int>();
            foreach (var list in assignments.Values)
                for (var i = 0; i < list.Count; i++)
                    if (list[i].EffectiveFrom <= q.To && (i + 1 == list.Count || list[i + 1].EffectiveFrom > q.From)) menusInRange.Add(list[i].MenuId);
            var brandById = brands.ToDictionary(b => b.Id);
            var shownMenus = menus.Where(m => includeAllBrandMenuOptions || m.Id == q.MenuId || menusInRange.Contains(m.Id)
                                            || (m.IsActive && brandById.TryGetValue(m.BrandId, out var mb) && mb.IsActive)).ToList();
            var shownBrands = brands.Where(b => includeAllBrandMenuOptions || b.Id == q.BrandId || b.IsActive || shownMenus.Any(m => m.BrandId == b.Id && menusInRange.Contains(m.Id))
                                                || (q.MenuId != null && shownMenus.Any(m => m.Id == q.MenuId && m.BrandId == b.Id)))
                .OrderBy(b => b.SortOrder).ThenBy(b => b.Title, StringComparer.Ordinal).ToList();
            var brandOrder = shownBrands.Select((b, i) => (b.Id, i)).ToDictionary(x => x.Id, x => x.i);
            result.BrandOptions = shownBrands.Select(b => new ChannelFoodCostBrandOption { Id = b.Id, Title = b.Title, IsActive = b.IsActive }).ToList();
            result.MenuOptions = shownMenus.Where(m => brandOrder.ContainsKey(m.BrandId))
                .OrderBy(m => brandOrder[m.BrandId]).ThenBy(m => m.SortOrder).ThenBy(m => m.Title, StringComparer.Ordinal)
                .Select(m => new ChannelFoodCostMenuOption { Id = m.Id, Title = m.Title, BrandId = m.BrandId, IsActive = m.IsActive })
                .ToList();

            foreach (var ((pfa, key), acc) in accs)
            {
                var line = acc.ToLine(q.Model);
                var (code, title, unit, _) = meta[pfa];
                line.PfaId = pfa; line.Code = code; line.Title = title; line.Unit = unit;
                line.ChannelKey = key; line.Channels = acc.Channels.Distinct().OrderBy(x => x).ToList();
                line.NoChannel = key.Length == 0;
                line.ChannelLabel = ErpSalesChannels.Label(line.Channels);
                line.Methods = acc.Methods.ToList();
                (line.NoChannel ? result.NoChannelRows : result.Rows).Add(line);
            }
            static List<ChannelFoodCostLine> Sort(List<ChannelFoodCostLine> l) => l
                .OrderBy(x => x.Channels.FirstOrDefault()).ThenBy(x => x.ChannelKey, StringComparer.Ordinal)
                .ThenByDescending(x => x.NetSales).ThenBy(x => x.Code, StringComparer.Ordinal).ToList();
            result.Rows = Sort(result.Rows);
            result.NoChannelRows = Sort(result.NoChannelRows);

            result.Channels = result.Rows.GroupBy(r => r.ChannelKey, StringComparer.Ordinal)
                .Select(g => TotalOf(g, g.First().Channels, methodsByKey.TryGetValue(g.Key, out var ms) ? ms.ToList() : new List<string>()))
                .OrderBy(t => t.Channels.FirstOrDefault()).ThenBy(t => t.ChannelKey, StringComparer.Ordinal).ToList();
            result.Total = TotalOf(result.Rows, new List<int>(), new List<string>());
            result.Total.ChannelLabel = "همه‌ی کانال‌ها";
            result.Total.ChannelKey = "*";
            if (result.NoChannelRows.Count > 0)
            {
                result.NoChannelTotal = TotalOf(result.NoChannelRows, new List<int>(), methodsByKey.TryGetValue(string.Empty, out var nm) ? nm.ToList() : new List<string>());
                result.NoChannelTotal.NoChannel = true;
                result.NoChannelTotal.ChannelKey = NoChannelKey;
            }

            if (result.RecomputeDays.Count > 0)
                result.Warnings.Add("اجرای HIFO ذخیره‌شده‌ی " + string.Join("، ", recomputeDays.Take(10).Select(TehranTime.ToJalali)) + (recomputeDays.Count > 10 ? " و …" : "") +
                                    " پیش از هزینه‌ی کانال ذخیره شده و داده‌ی کانال ندارد؛ " + RecomputeMessage + " (فروش روزهایی که به آن اجرا تکیه دارند بدون بها مانده است).");
            if (m2NoChannel)
                result.Warnings.Add("برخی روزهای نتیجه‌ی مدل دوم داده‌ی کانال ندارند؛ " + ReasonModel2NoChannel + " (آن روزها بدون بها مانده‌اند).");
            if (result.MissingChannelDays.Count > 0)
                result.Warnings.Add("برای " + result.MissingChannelDays.Count + " روز فروش کالا هست ولی فروش به تفکیک کانال نیست؛ این روزها را دوباره از سپیدز دریافت کنید.");
            if (unlinkedNet != 0)
                result.Warnings.Add("فروش کالاهای سپیدزِ اتصال‌نشده در این گزارش نیست (اتصال در تب «فودکاست ٪ (سپیدز)»).");
            return (result, null);
        }

        internal static List<int> Parse(string? key)
            => (key ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
                .Where(n => n > 0).Distinct().OrderBy(n => n).ToList();

        private static HashSet<int> SelectedIds(IReadOnlyList<int> ids, int? singleId)
        {
            var selection = ids.ToHashSet();
            if (singleId.HasValue) selection.Add(singleId.Value);
            return selection;
        }

        /// <summary>جمع ردیف‌ها: مقدار و فروش همه؛ بها و فروش پوشش‌دار فقط غذاهای دارای فودکاست (مثل جمع کل تب فودکاست)</summary>
        internal static ChannelFoodCostTotal TotalOf(IEnumerable<ChannelFoodCostLine> lines, List<int> channels, List<string> methods)
        {
            var t = new ChannelFoodCostTotal
            {
                ChannelKey = KeyOf(channels), Channels = channels, ChannelLabel = ErpSalesChannels.Label(channels), Methods = methods
            };
            decimal food = 0, pack = 0, net = 0;
            var list = lines.ToList();
            // یک غذا در چند مجموعه‌ی کانال یک بار شمرده می‌شود
            t.Dishes = list.Select(l => l.PfaId).Distinct().Count();
            foreach (var l in list)
            {
                t.Quantity += l.Quantity; t.NetSales += l.NetSales;
                if (l.FoodCostPct == null) continue;
                food += l.FoodCost; pack += l.PackagingCost; net += l.CoveredNet;
            }
            t.FoodCost = R2(food); t.PackagingCost = R2(pack); t.CoveredNet = R2(net); t.NetSales = R2(t.NetSales);
            t.FoodCostPct = net > 0 ? R2(R2(food) / net * 100m) : null;
            t.FoodCostPctWithPackaging = net > 0 ? R2(R2(food + pack) / net * 100m) : null;
            return t;
        }

        /// <summary>جمع‌کننده‌ی یک غذا × مجموعه‌ی کانال (همان قاعده‌های پوشش و «—» تب فودکاست).</summary>
        private sealed class Acc
        {
            public List<int> Channels = new();
            public readonly SortedSet<string> Methods = new(StringComparer.Ordinal);
            public decimal Qty, Net, QtyCov, NetCov, Food, Pack;
            public bool Incomplete;
            public readonly HashSet<DateOnly> Days = new(), CovDays = new();
            public readonly Dictionary<string, HashSet<DateOnly>> Uncovered = new(StringComparer.Ordinal);

            public (decimal Food, decimal Pack) Add(DateOnly day, decimal qty, decimal net, DayCost c, int saleMask)
            {
                Qty += qty; Net += net; Days.Add(day);
                if (c.Status != St.Ok)
                {
                    var r = c.Reason ?? HifoFoodCostService.ReasonNoRun;
                    if (!Uncovered.TryGetValue(r, out var set)) Uncovered[r] = set = new HashSet<DateOnly>();
                    set.Add(day);
                    return (0m, 0m);
                }
                var (food, pack) = ChannelCostGroup.For(c.Groups!, saleMask);
                QtyCov += qty; NetCov += net; Food += qty * food; Pack += qty * pack;
                CovDays.Add(day);
                if (c.Incomplete) Incomplete = true;
                return (food, pack);
            }

            public ChannelFoodCostLine ToLine(int model)
            {
                var line = new ChannelFoodCostLine
                {
                    Quantity = Qty, NetSales = R2(Net), CoveredQuantity = QtyCov, CoveredNet = R2(NetCov),
                    FoodCost = R2(Food), PackagingCost = R2(Pack),
                    AvgPrice = HifoFoodCostService.AvgPriceOf(Qty, Net),
                    UnitFoodCost = HifoFoodCostService.HifoUnitOf(Food, QtyCov),
                    UnitPackagingCost = HifoFoodCostService.HifoUnitOf(Pack, QtyCov),
                    SalesDays = Days.Count, CoveredDays = CovDays.Count
                };
                // روزی که در هیچ علتی نیست ولی پوشش هم ندارد وجود ندارد؛ روز با چند روش (یکی پوشش‌دار) پوشش‌دار شمرده می‌شود
                var uncoveredReasons = Uncovered.Where(kv => kv.Value.Any(d => !CovDays.Contains(d))).Select(kv => kv.Key).ToList();
                var why = uncoveredReasons.Count > 0 ? string.Join("؛ ", uncoveredReasons) : HifoFoodCostService.ReasonNoRun;
                line.FoodCostPct = HifoFoodCostService.FoodCostPctOf(Qty, Net, CovDays.Count > 0, QtyCov, NetCov, Food);
                line.FoodCostPctWithPackaging = HifoFoodCostService.FoodCostPctOf(Qty, Net, CovDays.Count > 0, QtyCov, NetCov, Food + Pack);
                if (Qty <= 0 || Net <= 0) line.Reason = HifoFoodCostService.ReasonZeroSales;
                else if (CovDays.Count == 0) line.Reason = why;
                else if (QtyCov <= 0 || NetCov <= 0) line.Reason = HifoFoodCostService.ReasonZeroSales;
                else line.Incomplete = Incomplete;
                var unc = Days.Count(d => !CovDays.Contains(d));
                if (CovDays.Count > 0 && unc > 0)
                    line.Warnings.Add(unc.ToString(CultureInfo.InvariantCulture) + " روز از " + Days.Count.ToString(CultureInfo.InvariantCulture) +
                                      " روز فروش بدون بها (" + why + ")؛ فودکاست فقط روی روزهای پوشش‌دار است.");
                if (line.FoodCostPct != null && Incomplete)
                    line.Warnings.Add(model == 2 ? HifoModel2Service.IncompleteNote : "HIFO ناقص: برخی اجزای BOM قیمت ندارند.");
                return line;
            }
        }
    }

    /// <summary>اکسل «فودکاست به تفکیک کانال»: جمع کانال‌ها، غذا × کانال، بدون کانال و مشخصات.</summary>
    public static class ChannelFoodCostExcel
    {
        public static string FileName(ChannelFoodCostResult r)
            => "hifo-channel-food-cost-model" + r.Model + "-" + r.From + "-" + r.To + (r.EvalDate != null ? "-eval-" + r.EvalDate : "") + ".xlsx";

        public static byte[] Build(ChannelFoodCostResult r, string? branchTitle, bool withPackaging, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            decimal M(decimal v) => Math.Round(v / div, 0, MidpointRounding.AwayFromZero);
            static string J(string iso) => TehranTime.ToJalali(DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var wb = new XLWorkbook();

            void Header(IXLWorksheet ws, string[] h)
            {
                ws.RightToLeft = true;
                for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
                var rng = ws.Range(1, 1, 1, h.Length);
                rng.Style.Font.Bold = true;
                rng.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
                ws.SheetView.FreezeRows(1);
            }

            // ---- جمع کانال‌ها ----
            var tw = wb.Worksheets.Add("جمع کانال‌ها");
            Header(tw, new[] { "کانال", "روش‌های فروش", "غذاها", "مقدار", "فروش خالص (" + currency + ")", "فروش پوشش‌دار (" + currency + ")",
                "بهای غذا (" + currency + ")", "هزینه بسته‌بندی (" + currency + ")", "فودکاست ٪ بدون بسته‌بندی", "فودکاست ٪ با بسته‌بندی" });
            var row = 2;
            void TotalRow(ChannelFoodCostTotal t)
            {
                tw.Cell(row, 1).Value = t.ChannelLabel;
                tw.Cell(row, 2).Value = string.Join("، ", t.Methods);
                tw.Cell(row, 3).Value = t.Dishes;
                tw.Cell(row, 4).Value = t.Quantity;
                tw.Cell(row, 5).Value = M(t.NetSales);
                tw.Cell(row, 6).Value = M(t.CoveredNet);
                tw.Cell(row, 7).Value = M(t.FoodCost);
                tw.Cell(row, 8).Value = M(t.PackagingCost);
                if (t.FoodCostPct != null) tw.Cell(row, 9).Value = t.FoodCostPct.Value; else tw.Cell(row, 9).Value = "—";
                if (t.FoodCostPctWithPackaging != null) tw.Cell(row, 10).Value = t.FoodCostPctWithPackaging.Value; else tw.Cell(row, 10).Value = "—";
                row++;
            }
            foreach (var t in r.Channels) TotalRow(t);
            TotalRow(r.Total);
            tw.Row(row - 1).Style.Font.Bold = true;
            if (r.NoChannelTotal != null) { TotalRow(r.NoChannelTotal); tw.Cell(row - 1, 1).Value = ErpSalesChannels.NoChannelLabel + " (جدا؛ در جمع نیست)"; }
            foreach (var c in new[] { 5, 6, 7, 8 }) tw.Column(c).Style.NumberFormat.Format = "#,##0";
            tw.Column(4).Style.NumberFormat.Format = "#,##0.###";
            tw.Columns(1, 10).AdjustToContents(1, Math.Min(row, 200));

            // ---- غذا × کانال ----
            string[] lineHeaders =
            {
                "کانال", "کد", "غذا", "واحد", "روش‌های فروش", "مقدار", "فروش خالص (" + currency + ")", "میانگین قیمت فروش (" + currency + ")",
                "بهای غذا (" + currency + ")", "هزینه بسته‌بندی (" + currency + ")", "بهای غذای واحد (" + currency + ")", "بسته‌بندی واحد (" + currency + ")",
                "فودکاست ٪ بدون بسته‌بندی", "فودکاست ٪ با بسته‌بندی", "روزهای پوشش‌دار", "ناقص", "علت / هشدار"
            };
            void Lines(IXLWorksheet ws, List<ChannelFoodCostLine> lines)
            {
                Header(ws, lineHeaders);
                var i = 2;
                foreach (var l in lines)
                {
                    ws.Cell(i, 1).Value = l.ChannelLabel;
                    ws.Cell(i, 2).Value = l.Code;
                    ws.Cell(i, 3).Value = l.Title;
                    ws.Cell(i, 4).Value = l.Unit;
                    ws.Cell(i, 5).Value = string.Join("، ", l.Methods);
                    ws.Cell(i, 6).Value = l.Quantity;
                    ws.Cell(i, 7).Value = M(l.NetSales);
                    if (l.AvgPrice != null) ws.Cell(i, 8).Value = M(l.AvgPrice.Value);
                    ws.Cell(i, 9).Value = M(l.FoodCost);
                    ws.Cell(i, 10).Value = M(l.PackagingCost);
                    if (l.UnitFoodCost != null) ws.Cell(i, 11).Value = M(l.UnitFoodCost.Value);
                    if (l.UnitPackagingCost != null) ws.Cell(i, 12).Value = M(l.UnitPackagingCost.Value);
                    if (l.FoodCostPct != null) ws.Cell(i, 13).Value = l.FoodCostPct.Value; else ws.Cell(i, 13).Value = "—";
                    if (l.FoodCostPctWithPackaging != null) ws.Cell(i, 14).Value = l.FoodCostPctWithPackaging.Value; else ws.Cell(i, 14).Value = "—";
                    ws.Cell(i, 15).Value = l.CoveredDays + " از " + l.SalesDays;
                    ws.Cell(i, 16).Value = l.Incomplete ? "ناقص" : "";
                    ws.Cell(i, 17).Value = string.Join(" | ", new[] { l.Reason }.Concat(l.Warnings).Where(x => !string.IsNullOrEmpty(x)));
                    i++;
                }
                if (i == 2) ws.Cell(2, 1).Value = "بدون داده";
                foreach (var c in new[] { 7, 8, 9, 10, 11, 12 }) ws.Column(c).Style.NumberFormat.Format = "#,##0";
                ws.Column(6).Style.NumberFormat.Format = "#,##0.###";
                ws.Columns(1, 16).AdjustToContents(1, Math.Min(i, 500));
                ws.Column(17).Width = 60;
            }
            Lines(wb.Worksheets.Add("غذا به تفکیک کانال"), r.Rows);
            Lines(wb.Worksheets.Add("بدون کانال"), r.NoChannelRows);

            var spec = wb.Worksheets.Add("مشخصات");
            spec.RightToLeft = true;
            var info = new List<(string, string)>
            {
                ("بازه", J(r.From) + " تا " + J(r.To)),
                ("شعبه", branchTitle ?? "همه‌ی شعب"),
                ("مدل", r.Model == 2 ? "مدل ۲ — BOM روز فروش × قیمت HIFO روز ارزیابی " + (r.EvalDate != null ? J(r.EvalDate) : "") : "مدل ۱ — آخرین اجرای HIFO ذخیره‌شده تا روز فروش"),
                ("فیلتر کانال", r.Channel == null ? "همه" : r.Channel == ChannelFoodCostService.NoChannelKey ? ErpSalesChannels.NoChannelLabel : ErpSalesChannels.Label(ChannelFoodCostService.Parse(r.Channel))),
                ("فیلتر برند", r.BrandId == null ? "همه" : r.BrandOptions.FirstOrDefault(o => o.Id == r.BrandId)?.Title ?? "#" + r.BrandId),
                ("فیلتر منو", r.MenuId == null ? "همه" : r.MenuOptions.FirstOrDefault(o => o.Id == r.MenuId)?.Title ?? "#" + r.MenuId),
                ("نمایش صفحه", withPackaging ? "با بسته‌بندی" : "بدون بسته‌بندی"),
                ("بهای کانال", "ردیف‌های سطح اول BOM پکیج فروش که در «هر کدام» از کانال‌های روش فروش فعال‌اند (کانال خالی = همه)؛ بسته‌بندی = نوع جزء «بسته‌بندی»؛ BOM غیر پکیج = همه غذا"),
                ("فودکاست ٪ بدون بسته‌بندی", "Σ بهای غذا ÷ Σ فروش خالص پوشش‌دار × ۱۰۰"),
                ("فودکاست ٪ با بسته‌بندی", "Σ (بهای غذا + بسته‌بندی) ÷ Σ فروش خالص پوشش‌دار × ۱۰۰"),
                ("بدون کانال", "روش‌های فروش بدون نگاشت کانال؛ جدا و بیرون از جمع کانال‌ها (بها با همه‌ی ردیف‌های BOM)"),
                ("روزهای «دوباره محاسبه کنید»", r.RecomputeDays.Count == 0 ? "—" : string.Join("، ", r.RecomputeDays.Select(J))),
                ("واحد پول", currency)
            };
            for (var i = 0; i < info.Count; i++) { spec.Cell(i + 1, 1).Value = info[i].Item1; spec.Cell(i + 1, 2).Value = info[i].Item2; }
            spec.Column(1).Style.Font.Bold = true;
            spec.Column(1).Width = 26;
            spec.Column(2).Width = 100;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
