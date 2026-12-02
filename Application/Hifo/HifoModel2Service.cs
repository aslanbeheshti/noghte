using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    // ======================================================================= ورودی و خروجی

    /// <summary>ورودی «فودکاست ٪ — مدل دوم»: بازه‌ی فروش، تاریخ ارزیابی (قیمت‌ها) و فیلتر شعبه.</summary>
    public sealed class Model2Query
    {
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        /// <summary>روزی که قیمت مواد اولیه از اجرای HIFO ذخیره‌شده‌ی دقیقاً همان روز خوانده می‌شود</summary>
        public DateOnly EvalDate { get; init; }
        /// <summary>شعبه‌ی اپ؛ null = همه‌ی شعب</summary>
        public int? BranchId { get; init; }
        /// <summary>افزودنی (کارت داشبورد): چند شعبه؛ null یا خالی = بدون این فیلتر</summary>
        public IReadOnlyList<int>? BranchIds { get; init; }
        /// <summary>افزودنی (کارت داشبورد): فقط این غذاها؛ null یا خالی = همه</summary>
        public IReadOnlyList<int>? PfaIds { get; init; }

        public FoodCostQuery ToFoodCost() => new() { From = From, To = To, BranchId = BranchId, BranchIds = BranchIds, PfaIds = PfaIds };

        /// <summary>بخش کلید کش برای فیلترهای افزودنی (مرتب و یکتا)؛ بدون فیلتر = رشته‌ی خالی (کلید قبلی بی‌تغییر)</summary>
        internal string FilterKey()
        {
            static string L(IReadOnlyList<int>? ids) => ids is { Count: > 0 }
                ? string.Join(",", ids.Distinct().OrderBy(x => x).Select(x => x.ToString(CultureInfo.InvariantCulture)))
                : string.Empty;
            var b = L(BranchIds);
            var p = L(PfaIds);
            return b.Length == 0 && p.Length == 0 ? string.Empty : "|b:" + b + "|p:" + p;
        }
    }

    /// <summary>جمع یک روز مدل دوم روی همه‌ی غذاهای نتیجه (برای نمودار داشبورد).</summary>
    public sealed class Model2DaySum
    {
        public DateOnly Day { get; init; }
        public decimal DayCost { get; init; }
        public decimal CoveredNet { get; init; }
        public decimal CoveredQuantity { get; init; }
        /// <summary>Σ بهای روز ÷ Σ فروش خالص پوشش‌دار × ۱۰۰ (۲ رقم)؛ بدون پوشش → null</summary>
        public decimal? FoodCostPct { get; init; }
    }

    /// <summary>نتیجه‌ی اعتبارسنجی ورودی و پیدا کردن اجرای روز ارزیابی.</summary>
    public sealed class Model2Check
    {
        /// <summary>کد HTTP خطا (۴۰۰ یا ۴۰۹)؛ ۰ = بدون خطا</summary>
        public int Status { get; init; }
        public string? Error { get; init; }
        /// <summary>اجرای HIFO برای تاریخ ارزیابی ذخیره نشده (UI میان‌بُر تب «قیمت مواد اولیه» را نشان می‌دهد)</summary>
        public bool NoRun { get; init; }
        public int RunId { get; init; }
        public DateOnly RunDate { get; init; }
        public bool Ok => Error == null;
    }

    /// <summary>یک غذا در یک روز فروش (جمع شعب فیلترشده): BOM همان روز × قیمت HIFO روز ارزیابی.</summary>
    public sealed class Model2DayRow
    {
        /// <summary>yyyy-MM-dd</summary>
        public string Date { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>قیمت فروش واحد = فروش خالص ÷ تعداد</summary>
        public decimal? UnitPrice { get; set; }
        /// <summary>بهای هر واحد غذا با BOM همان روز × قیمت‌های HIFO روز ارزیابی (بدون گرد کردن)</summary>
        public decimal? UnitCost { get; set; }
        public bool Covered { get; set; }
        public bool Incomplete { get; set; }
        /// <summary>BOM خود غذا در روز فروش (شناسه، نسخه و تاریخ اعمال yyyy-MM-dd)</summary>
        public int? BomId { get; set; }
        public int? BomVersion { get; set; }
        public string? BomDate { get; set; }
        /// <summary>کلید «مجموعه‌ی قیمت» در جدول BOMهای جزئیات و اکسل (فقط روز پوشش‌دار)</summary>
        public string? BomKey { get; set; }
        /// <summary>بهای روز = تعداد × بهای واحد (فقط پوشش‌دار)</summary>
        public decimal DayCost { get; set; }
        public decimal CoveredNet { get; set; }
        public decimal CoveredQuantity { get; set; }
        /// <summary>فودکاست ٪ روز (۲ رقم)</summary>
        public decimal? FoodCostPct { get; set; }
        public string? Reason { get; set; }
        /// <summary>منبع بهای روز وقتی از BOM نیست: «قیمت مستقیم از اجرای HIFO» (کالای نهایی بدون BOM)</summary>
        public string? SourceNote { get; set; }
        /// <summary>برای مقایسه: بهای HIFO واحد همان روز در مدل اول (اجرای معتبر روز فروش)</summary>
        public decimal? Model1UnitCost { get; set; }
        public string? Model1RunDate { get; set; }
        /// <summary>افزودنی (هزینه‌ی کانال، فاز B): گروه‌های بهای واحد همان روز (فقط پوشش‌دار)؛ در JSON نمی‌آید</summary>
        [JsonIgnore]
        public List<ChannelCostGroup>? ChannelGroups { get; set; }
        [JsonIgnore]
        public IReadOnlyList<ChannelIngredient>? ChannelIngredients { get; set; }
    }

    /// <summary>یک غذا در کل بازه با مدل دوم، به‌همراه فودکاست مدل اول برای مقایسه.</summary>
    public sealed class Model2Line
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>میانگین قیمت فروش (همه‌ی روزها) = همان ستون تب فودکاست</summary>
        public decimal? AvgPrice { get; set; }
        /// <summary>بهای واحد مدل دوم = Σ (تعداد × بهای واحد روز) ÷ Σ تعداد روزهای پوشش‌دار (وزنی با تعداد)</summary>
        public decimal? UnitCost { get; set; }
        public decimal CostTotal { get; set; }
        public decimal CoveredNet { get; set; }
        public decimal CoveredQuantity { get; set; }
        public decimal? FoodCostPct { get; set; }
        public bool Incomplete { get; set; }
        public string? Reason { get; set; }
        /// <summary>فودکاست ٪ همین غذا در تب «فودکاست ٪ (سپیدز)» (مدل اول) برای همان بازه و شعبه</summary>
        public decimal? Model1FoodCostPct { get; set; }
        public decimal? Model1HifoCost { get; set; }
        public string? Model1Reason { get; set; }
        /// <summary>اختلاف = مدل دوم − مدل اول (واحد درصد)</summary>
        public decimal? DeltaPct { get; set; }
        public int SalesDays { get; set; }
        public int CoveredDays { get; set; }
        /// <summary>تاریخ اعمال BOMهای خود غذا در روزهای فروش (yyyy-MM-dd، یکتا و صعودی)</summary>
        public List<string> BomDates { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public List<string> SepidzItems { get; set; } = new();
        /// <summary>روز به روز — برای «جزئیات محاسبه» و اکسل؛ در JSON گزارش نمی‌آید (حجم)</summary>
        [JsonIgnore]
        public List<Model2DayRow> Days { get; set; } = new();
    }

    public sealed class Model2Result
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string EvalDate { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public int RunId { get; set; }
        public string RunDate { get; set; } = string.Empty;
        public List<Model2Line> Dishes { get; set; } = new();
        /// <summary>فودکاست ٪ کل مدل دوم = Σ بها ÷ Σ فروش خالص پوشش‌دار غذاهای دارای فودکاست (مثل تب فودکاست)</summary>
        public decimal? TotalFoodCostPct { get; set; }
        public decimal TotalCost { get; set; }
        public decimal TotalCoveredNet { get; set; }
        /// <summary>فودکاست ٪ کل تب «فودکاست ٪ (سپیدز)» برای همان بازه و شعبه</summary>
        public decimal? Model1TotalFoodCostPct { get; set; }
        public decimal? DeltaPct { get; set; }
        /// <summary>هم‌سنج: فقط غذاهایی که در هر دو مدل فودکاست دارند</summary>
        public decimal? ComparableModel2Pct { get; set; }
        public decimal? ComparableModel1Pct { get; set; }
        public decimal? ComparableDelta { get; set; }
        public int ComparableDishCount { get; set; }
        public decimal LinkedNetSales { get; set; }
        public decimal UnlinkedNetSales { get; set; }
        public List<string> MissingDays { get; set; } = new();
        public List<FoodCostBranchOption> BranchOptions { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        /// <summary>برند → منو با فودکاست مدل دوم (همان تخصیص‌های تاریخ‌دار و قاعده‌ی وزنی تب «برند و منو»)</summary>
        public BrandMenuReport? BrandMenu { get; set; }
        public int SaleDays { get; set; }
        /// <summary>تعداد مجموعه‌های متفاوت BOM (هر مجموعه یک بار محاسبه شد)</summary>
        public int BomGroups { get; set; }
        /// <summary>روزهایی که ERP برایشان هیچ BOMی نداد (yyyy-MM-dd)</summary>
        public List<string> DaysWithoutBoms { get; set; } = new();
        public DateTime ComputedAt { get; set; }
        public string ComputedBy { get; set; } = string.Empty;
    }

    /// <summary>تنظیمات موتور (از «تنظیمات و اتصال»): نوع کالاها و قاعده‌ی چند واریانت.</summary>
    public sealed class Model2EngineSettings
    {
        public string TypeRaw { get; init; } = "1";
        public string TypeSemi { get; init; } = "2";
        public string TypeFinal { get; init; } = "3";
        public string MultiVariantRule { get; init; } = MultiVariantRules.Average;
        /// <summary>«کالاهای بی‌هزینه» (کدهای یکسان‌شده جدا با ویرگول)؛ خالی = خاموش</summary>
        public string ZeroCostCodes { get; init; } = string.Empty;
        /// <summary>«کالاهای حذف‌شده از BOM» (کدهای یکسان‌شده جدا با ویرگول)؛ خالی = خاموش. از تنظیمات (EngineSettings) پیش‌فرض ۱۰۱۲۰۰۱ می‌آید.</summary>
        public string BomExcludedCodes { get; init; } = string.Empty;
    }

    // ======================================================================= جزئیات یک غذا

    /// <summary>یک «مجموعه‌ی قیمت»: BOM خود غذا (و BOMهای زیرشاخه‌اش در آن روزها) با بهای واحد روز ارزیابی.</summary>
    public sealed class Model2PriceSet
    {
        public string Key { get; set; } = string.Empty;
        public int? BomId { get; set; }
        public int? BomVersion { get; set; }
        public string? BomDate { get; set; }
        public decimal? UnitCost { get; set; }
        public bool Incomplete { get; set; }
        public int Days { get; set; }
    }

    public sealed class Model2Period
    {
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        public decimal CoveredQuantity { get; set; }
        public decimal CostTotal { get; set; }
        public decimal CoveredNet { get; set; }
        public decimal? FoodCostPct { get; set; }
        public decimal? AvgUnitCost { get; set; }
        public decimal? AvgCoveredPrice { get; set; }
        public decimal? ControlPct { get; set; }
        public decimal? AvgPriceAllDays { get; set; }
        public decimal? Model1FoodCostPct { get; set; }
        public decimal? DeltaPct { get; set; }
        public int CoveredDays { get; set; }
        public int SalesDays { get; set; }
        public string CoverageText { get; set; } = string.Empty;
        public bool Incomplete { get; set; }
        public string? Reason { get; set; }
    }

    public sealed class Model2Breakdown
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string EvalDate { get; set; } = string.Empty;
        public string RunDate { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public List<string> SepidzItems { get; set; } = new();
        public List<Model2PriceSet> PriceSets { get; set; } = new();
        public List<Model2DayRow> Days { get; set; } = new();
        public Model2Period Period { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public List<string> Notes { get; set; } = new();
    }

    // ======================================================================= محاسبه

    /// <summary>
    /// «فودکاست ٪ — مدل دوم»: بهای هر روز فروش = BOM معتبر همان روز × قیمت HIFO مواد اولیه از اجرای ذخیره‌شده‌ی دقیقاً
    /// روز ارزیابی (بدون بازگشت به اجرای قدیمی‌تر). فروش (مقدار، خالص، شعبه، اتصال‌ها) همان <see cref="IHifoFoodCostService.GetDailyAsync"/>
    /// تب «فودکاست ٪ (سپیدز)» است. ERP فقط خوانده می‌شود: یک boms/{date} برای هر روز فروش و اجزای هر BOM (شناسه) فقط یک بار.
    /// نتیجه در دیتابیس ذخیره نمی‌شود (کش حافظه در <see cref="HifoModel2RunService"/>).
    /// </summary>
    public sealed class HifoModel2Service
    {
        public const int MaxRangeDays = 93;
        public const string ReasonNoBom = "BOM این روز در ERP نیست";
        public const string ReasonNoPrice = "اجزای BOM این روز در اجرای HIFO روز ارزیابی قیمت ندارند";
        public const string IncompleteNote = "ناقص: برخی اجزای BOM در اجرای HIFO روز ارزیابی قیمت ندارند؛ بخش قیمت‌دار جمع شد.";
        public const string NotFoundMessage = "این غذا در این بازه و شعبه فروشی ندارد.";
        public const string AllBranches = "همه‌ی شعب";

        public const string ReasonEngineError = "محاسبه‌ی بهای این روز با خطا روبه‌رو شد";
        public const string DirectPriceNote = "قیمت مستقیم از اجرای HIFO";
        public const string RunReplacedMessage = "اجرای HIFO روز ارزیابی در حین محاسبه جایگزین شد؛ دوباره «محاسبه» را بزنید.";

        private readonly AppDbContext _db;
        private readonly IHifoFoodCostService _fc;
        private readonly Func<DateOnly> _today;
        private readonly ILogger? _logger;

        public HifoModel2Service(AppDbContext db, IHifoFoodCostService fc, Func<DateOnly>? today = null, ILogger? logger = null)
        {
            _db = db;
            _fc = fc;
            _today = today ?? TehranTime.Today;
            _logger = logger;
        }

        /// <summary>علت بی‌پوششی: یک نوع = همان متن؛ چند نوع = هر کدام با شمار روزها</summary>
        internal static string Why(int noBom, int noPrice, int engErr)
        {
            var parts = new List<(string Text, int N)>();
            if (noBom > 0) parts.Add((ReasonNoBom, noBom));
            if (noPrice > 0) parts.Add((ReasonNoPrice, noPrice));
            if (engErr > 0) parts.Add((ReasonEngineError, engErr));
            if (parts.Count == 0) return ReasonNoBom;
            if (parts.Count == 1) return parts[0].Text;
            return string.Join("؛ ", parts.Select(p => p.Text + " (" + p.N.ToString(CultureInfo.InvariantCulture) + " روز)"));
        }

        /// <summary>
        /// مهر داده برای کلید کش: آخرین دریافت فروش سپیدز، آخرین تغییر اتصال کالا و تخصیص منو (با شمار ردیف‌ها، تا حذف هم دیده شود)
        /// و تنظیمات موتور. هر تغییر → کلید تازه → نتیجه‌ی کش‌شده‌ی قبلی دیگر برنمی‌گردد.
        /// </summary>
        public async Task<string> StampAsync(Model2EngineSettings s, CancellationToken ct = default)
        {
            var sales = await _db.SepidzItemSales.AsNoTracking().Select(x => (DateTime?)x.FetchedAt).MaxAsync(ct);
            var salesN = await _db.SepidzItemSales.AsNoTracking().CountAsync(ct);
            var maps = await _db.SepidzItemMaps.AsNoTracking().Select(x => (DateTime?)x.UpdatedAt).MaxAsync(ct);
            var mapsN = await _db.SepidzItemMaps.AsNoTracking().CountAsync(ct);
            var asg = await _db.HifoMenuAssignments.AsNoTracking().Select(x => (DateTime?)x.CreatedAt).MaxAsync(ct);
            var asgN = await _db.HifoMenuAssignments.AsNoTracking().CountAsync(ct);
            static string T(DateTime? d) => d?.Ticks.ToString(CultureInfo.InvariantCulture) ?? "-";
            var stamp = string.Join("/", T(sales), salesN, T(maps), mapsN, T(asg), asgN, s.TypeRaw, s.TypeSemi, s.TypeFinal, s.MultiVariantRule);
            // «کالاهای بی‌هزینه» فقط وقتی تنظیم شده (فهرست خالی = همان مهر قبلی)
            var zero = ZeroCostCodeList.Join(ZeroCostCodeList.Parse(s.ZeroCostCodes).OrderBy(c => c, StringComparer.Ordinal));
            if (zero.Length > 0) stamp += "/zero:" + zero;
            // «کالاهای حذف‌شده از BOM» هم فقط وقتی تنظیم شده (فهرست خالی = همان مهر قبلی)
            var bomx = ZeroCostCodeList.Join(ZeroCostCodeList.Parse(s.BomExcludedCodes).OrderBy(c => c, StringComparer.Ordinal));
            return bomx.Length == 0 ? stamp : stamp + "/bomx:" + bomx;
        }

        public static Model2EngineSettings EngineSettings(PricingSettings s) => new()
        {
            TypeRaw = s.TypeRaw, TypeSemi = s.TypeSemi, TypeFinal = s.TypeFinal, MultiVariantRule = s.MultiVariantRule,
            // مرتب و یکسان‌شده: همان فهرست با ترتیب دیگر = همان مهر کش
            ZeroCostCodes = ZeroCostCodeList.Join(ZeroCostCodeList.Parse(s.ZeroCostCodes).OrderBy(c => c, StringComparer.Ordinal)),
            BomExcludedCodes = ZeroCostCodeList.Join(ZeroCostCodeList.Parse(s.BomExcludedCodes).OrderBy(c => c, StringComparer.Ordinal))
        };

        internal static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        internal static string Jal(string iso) => TehranTime.ToJalali(DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture));

        public static string NoRunMessage(DateOnly evalDate)
            => "برای تاریخ " + TehranTime.ToJalali(evalDate) + " اجرای HIFO ذخیره نشده؛ اول در تب «قیمت مواد اولیه» محاسبه و ذخیره کنید.";

        /// <summary>اعتبارسنجی بازه و تاریخ ارزیابی و پیدا کردن اجرای HIFO ذخیره‌شده‌ی دقیقاً همان روز (بدون بازگشت به اجرای قدیمی‌تر).</summary>
        public async Task<Model2Check> CheckAsync(Model2Query q, CancellationToken ct = default)
        {
            if (q.From > q.To) return new Model2Check { Status = 400, Error = "«از تاریخ» بعد از «تا تاریخ» است." };
            if (q.To.DayNumber - q.From.DayNumber + 1 > MaxRangeDays) return new Model2Check { Status = 400, Error = "حداکثر " + MaxRangeDays + " روز در هر محاسبه." };
            if (q.EvalDate > _today()) return new Model2Check { Status = 400, Error = "تاریخ ارزیابی نمی‌تواند بعد از امروز باشد." };
            if (q.To > q.EvalDate)
                return new Model2Check { Status = 400, Error = "پایان بازه (" + TehranTime.ToJalali(q.To) + ") باید در تاریخ ارزیابی (" + TehranTime.ToJalali(q.EvalDate) + ") یا قبل از آن باشد." };
            var run = await _db.HifoRuns.AsNoTracking().Where(r => r.RunDate == q.EvalDate).Select(r => new { r.Id, r.RunDate }).FirstOrDefaultAsync(ct);
            if (run == null) return new Model2Check { Status = 409, NoRun = true, Error = NoRunMessage(q.EvalDate) };
            return new Model2Check { RunId = run.Id, RunDate = run.RunDate };
        }

        /// <summary>
        /// محاسبه‌ی کامل (پس‌زمینه). خطای ورودی یا نبودِ اجرای روز ارزیابی → <see cref="PricingException"/> با پیام فارسی؛
        /// خطای کلی ERP بالا می‌رود.
        /// </summary>
        public async Task<Model2Result> ComputeAsync(Model2Query q, IErpReader erp, Model2EngineSettings settings, string by,
            IProgress<PricingProgress>? progress = null, CancellationToken ct = default, int? expectedRunId = null)
        {
            var check = await CheckAsync(q, ct);
            if (!check.Ok) throw new PricingException(check.Error!);
            // اجرای روز ارزیابی بین «محاسبه» و شروع کار جایگزین شد → نتیجه با کلید اجرای قدیمی کش نشود
            if (expectedRunId != null && expectedRunId != check.RunId) throw new PricingException(RunReplacedMessage);

            progress?.Report(new PricingProgress { Message = "در حال خواندن قیمت‌های HIFO روز ارزیابی و فروش سپیدز…" });
            // فی ذخیره‌شدهٔ مواد اولیهٔ اجرای روز ارزیابی، از جمله فی خالص صفر با تخفیف کامل.
            var prices = (await _db.HifoRunItems.AsNoTracking()
                    .Where(i => i.HifoRunId == check.RunId && i.HifoSource != HifoSources.Bom)
                    .Select(i => new { i.PfaId, i.HifoPrice, i.HifoSource }).ToListAsync(ct))
                .Where(i => i.HifoPrice is > 0 || (i.HifoPrice == 0 && i.HifoSource is HifoSources.Last or HifoSources.Last3))
                .GroupBy(i => i.PfaId).ToDictionary(g => g.Key, g => g.First().HifoPrice!.Value);

            var (fc, fcDays, err) = await _fc.GetDailyAsync(q.ToFoodCost(), ct);
            if (fc == null || fcDays == null) throw new PricingException(err ?? "فروش سپیدز خوانده نشد.");

            var reader = new Model2ErpReader(erp, ct);
            var saleDays = fcDays.Select(d => d.Day).Distinct().OrderBy(d => d).ToList();
            var total = saleDays.Count;
            var done = 0;

            // ۱) فهرست BOMهای هر روز فروش (یک فراخوانی برای هر روز، حداکثر ۴ هم‌زمان)
            using (var gate = new SemaphoreSlim(4))
            {
                await Task.WhenAll(saleDays.Select(async day =>
                {
                    await gate.WaitAsync(ct);
                    try { await reader.GetBomsAsync(day, ct); }
                    finally { gate.Release(); }
                    var n = Interlocked.Increment(ref done);
                    progress?.Report(new PricingProgress { Message = "دریافت BOMهای روزهای فروش از ERP", Done = n, Total = total });
                }));
            }

            // ۲) روزهای با مجموعه‌ی BOM یکسان یک گروه‌اند (هر گروه یک بار محاسبه)
            var groups = saleDays.GroupBy(reader.SetKey).Select(g => g.ToList()).ToList();
            var perDay = new Dictionary<DateOnly, Dictionary<int, PricedRow>>();
            var engineFailed = new HashSet<DateOnly>();
            var gi = 0;
            foreach (var g in groups)
            {
                ct.ThrowIfCancellationRequested();
                gi++;
                progress?.Report(new PricingProgress
                {
                    Message = "محاسبه‌ی بهای غذاها با BOM " + TehranTime.ToJalali(g[0]) + (g.Count > 1 ? " (" + g.Count + " روز با BOM یکسان)" : "") + " — گروه " + gi + " از " + groups.Count,
                    Done = gi, Total = groups.Count
                });
                var rows = new Dictionary<int, PricedRow>();
                if (reader.Picked(g[0]).Count > 0)
                {
                    var engine = new PricingEngine(reader, new PricingEngineOptions
                    {
                        Date = q.EvalDate,
                        BomDate = g[0],
                        Today = _today(),
                        TypeRaw = settings.TypeRaw,
                        TypeSemi = settings.TypeSemi,
                        TypeFinal = settings.TypeFinal,
                        MultiVariantRule = settings.MultiVariantRule,
                        MaxConcurrency = 6,
                        ComputeHifo = true,
                        FixedRawPrices = prices,
                        IncludeZeroFixedRawPrices = true,
                        ZeroCostCodes = ZeroCostCodeList.ToSet(settings.ZeroCostCodes),
                        BomExcludedCodes = ZeroCostCodeList.ToSet(settings.BomExcludedCodes)
                    });
                    try
                    {
                        var res = await engine.RunAsync(null, ct);
                        foreach (var r in res.Rows.Where(r => r.HifoSource == HifoSources.Bom))
                            rows.TryAdd(r.PfaId, r);
                    }
                    catch (PricingException ex) when (ex.Message == PricingEngine.NoBomsMessage)
                    {
                        // «هیچ BOMی برای این تاریخ…»: همه‌ی غذاهای این روزها بدون BOM
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException && ex is not ErpException { IsFatal: true })
                    {
                        // خطای دیگر موتور: این روزها بدون پوشش با علت جدا (نه «بدون BOM») و هشدار نتیجه؛ خطای کلی ERP و لغو بالا می‌روند
                        _logger?.LogWarning("مدل دوم: محاسبه‌ی گروه BOM روز {Day} ({Days} روز) شکست خورد: {Type}", g[0], g.Count, ex.GetType().Name);
                        foreach (var d in g) engineFailed.Add(d);
                    }
                }
                foreach (var d in g) perDay[d] = rows;
            }

            // ۳) پیوند با فروش هر غذا در هر روز
            var dishLine = fc.Dishes.ToDictionary(d => d.PfaId);
            var result = new Model2Result
            {
                From = Iso(q.From), To = Iso(q.To), EvalDate = Iso(q.EvalDate), BranchId = q.BranchId,
                BranchTitle = q.BranchId == null && q.BranchIds is { Count: > 0 }
                    ? string.Join("، ", q.BranchIds.Distinct().OrderBy(x => x).Select(id => fc.BranchOptions.FirstOrDefault(o => o.Id == id)?.Title ?? "#" + id))
                    : q.BranchId == null ? AllBranches
                    : fc.BranchOptions.FirstOrDefault(o => o.Id == q.BranchId)?.Title
                      ?? await _db.Branches.AsNoTracking().Where(b => b.Id == q.BranchId).Select(b => b.Title).FirstOrDefaultAsync(ct)
                      ?? "#" + q.BranchId,
                RunId = check.RunId, RunDate = Iso(check.RunDate),
                Model1TotalFoodCostPct = fc.TotalFoodCostPct,
                LinkedNetSales = fc.LinkedNetSales, UnlinkedNetSales = fc.UnlinkedNetSales,
                MissingDays = fc.MissingDays.ToList(), BranchOptions = fc.BranchOptions.ToList(),
                SaleDays = saleDays.Count, BomGroups = groups.Count,
                DaysWithoutBoms = saleDays.Where(d => reader.Picked(d).Count == 0).Select(Iso).ToList(),
                ComputedAt = DateTime.UtcNow, ComputedBy = by
            };

            var adapterDays = new List<FoodCostDayRow>();
            decimal totalCost = 0, totalCovNet = 0;
            // مدل اول هر غذا (Σ بها و فروش پوشش‌دار روزهای دارای HIFO) برای جمع «غذاهای مشترک»
            var m1Sums = fcDays.Where(d => d.Covered).GroupBy(d => d.PfaId)
                .ToDictionary(g => g.Key, g => (Cost: g.Sum(x => x.HifoCostTotal), Net: g.Sum(x => x.CoveredNet)));
            decimal cmpCost2 = 0, cmpNet2 = 0, cmpCost1 = 0, cmpNet1 = 0;
            var onlyOne = 0;
            foreach (var grp in fcDays.GroupBy(d => d.PfaId))
            {
                var pfa = grp.Key;
                dishLine.TryGetValue(pfa, out var m1);
                var line = new Model2Line
                {
                    PfaId = pfa, Code = m1?.Code ?? string.Empty, Title = m1?.Title ?? ("#" + pfa), Unit = m1?.Unit ?? string.Empty,
                    Model1FoodCostPct = m1?.FoodCostPct, Model1HifoCost = m1?.HifoCost, Model1Reason = m1?.Reason,
                    SepidzItems = m1?.SepidzItems.ToList() ?? new List<string>()
                };
                int noBom = 0, noPrice = 0, engErr = 0;
                bool incomplete = false;
                var bomDates = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var d in grp.OrderBy(x => x.Day))
                {
                    var day = new Model2DayRow
                    {
                        Date = Iso(d.Day), Quantity = d.Quantity, NetSales = d.NetSales,
                        UnitPrice = d.Quantity > 0 ? R2(d.NetSales / d.Quantity) : null,
                        Model1UnitCost = d.Covered && d.CoveredQuantity != 0 ? d.HifoCostTotal / d.CoveredQuantity : null,
                        Model1RunDate = d.Covered && d.HifoRunDate != null ? Iso(d.HifoRunDate.Value) : null
                    };
                    if (reader.Picked(d.Day).TryGetValue(pfa, out var bom))
                    {
                        day.BomId = bom.Id; day.BomVersion = bom.Version;
                        var bd = TehranTime.DayOf(bom.ApplyingDate);
                        day.BomDate = bd == null ? null : Iso(bd.Value);
                        if (day.BomDate != null) bomDates.Add(day.BomDate);
                    }
                    perDay[d.Day].TryGetValue(pfa, out var row);
                    decimal? unit = null;
                    var dayIncomplete = false;
                    if (engineFailed.Contains(d.Day)) { day.Reason = ReasonEngineError; engErr++; }
                    else if (row == null && prices.TryGetValue(pfa, out var direct))
                    {
                        // کالای نهایی بدون BOM (خریدنی: نوشیدنی، دسر…): قیمت خودش در اجرای روز ارزیابی
                        unit = direct;
                        day.SourceNote = DirectPriceNote;
                        day.ChannelGroups = new List<ChannelCostGroup> { new() { Packaging = false, Mask = 0, Cost = direct } };
                    }
                    else if (row == null) { day.Reason = ReasonNoBom; noBom++; }
                    else if (row.HifoPrice is not > 0) { day.Reason = ReasonNoPrice; noPrice++; }
                    else
                    {
                        // متادیتای غذا اگر تب فودکاست نداشت (مثلاً هیچ اجرای HIFO پیش از بازه نبود)
                        if (string.IsNullOrEmpty(line.Code)) line.Code = row.Code;
                        if (line.Title.StartsWith('#')) line.Title = row.Title;
                        if (string.IsNullOrEmpty(line.Unit)) line.Unit = row.Unit;
                        unit = row.HifoPrice.Value;
                        dayIncomplete = row.IncompleteHifo;
                        day.ChannelGroups = row.ChannelGroups;
                        day.ChannelIngredients = row.Detail?.ChannelIngredients;
                    }
                    if (unit != null)
                    {
                        day.Covered = true;
                        day.UnitCost = unit.Value;
                        day.Incomplete = dayIncomplete;
                        day.CoveredQuantity = d.Quantity;
                        day.CoveredNet = d.NetSales;
                        day.DayCost = d.Quantity * unit.Value;
                        if (d.NetSales > 0) day.FoodCostPct = R2(day.DayCost / d.NetSales * 100m);
                        if (dayIncomplete) incomplete = true;
                        line.CoveredDays++;
                    }
                    line.Days.Add(day);
                    line.Quantity += day.Quantity;
                    line.NetSales += day.NetSales;
                    line.CoveredQuantity += day.CoveredQuantity;
                    line.CoveredNet += day.CoveredNet;
                    line.CostTotal += day.DayCost;

                    adapterDays.Add(new FoodCostDayRow
                    {
                        PfaId = pfa, Day = d.Day, Quantity = d.Quantity, NetSales = d.NetSales,
                        CoveredQuantity = day.CoveredQuantity, CoveredNet = day.CoveredNet, HifoCostTotal = day.DayCost,
                        Covered = day.Covered, Incomplete = day.Incomplete,
                        // برای گزارش برند و منو: «بدون قیمت» همان شمارنده‌ی NoPrice؛ «بدون BOM» شمارنده‌ی دیگر (متن بعداً برگردانده می‌شود)
                        // «خطای محاسبه» شمارنده‌ی NotInRun را می‌گیرد (متن آن هم برگردانده می‌شود)
                        UncoveredReason = day.Covered ? null : day.Reason == ReasonNoPrice ? HifoFoodCostService.ReasonNoPrice
                            : day.Reason == ReasonEngineError ? HifoFoodCostService.ReasonNotInRun : HifoFoodCostService.ReasonNoRun
                    });
                }
                line.SalesDays = line.Days.Count;
                line.BomDates = bomDates.ToList();

                // همان قاعده‌های Acc.ToLine تب فودکاست
                var qty = line.Quantity; var net = line.NetSales;
                line.AvgPrice = qty > 0 && net > 0 ? R2(net / qty) : null;
                if (line.CoveredQuantity > 0) line.UnitCost = line.CostTotal / line.CoveredQuantity;
                if (qty <= 0 || net <= 0) line.Reason = HifoFoodCostService.ReasonZeroSales;
                else if (line.CoveredDays == 0) line.Reason = Why(noBom, noPrice, engErr);
                else if (line.CoveredQuantity <= 0 || line.CoveredNet <= 0) line.Reason = HifoFoodCostService.ReasonZeroSales;
                else
                {
                    line.FoodCostPct = R2(line.CostTotal / line.CoveredNet * 100m);
                    line.Incomplete = incomplete;
                }
                var uncovered = line.SalesDays - line.CoveredDays;
                if (line.CoveredDays > 0 && uncovered > 0)
                    line.Warnings.Add(uncovered.ToString(CultureInfo.InvariantCulture) + " روز از " + line.SalesDays.ToString(CultureInfo.InvariantCulture) +
                                      " روز فروش بدون بهای مدل دوم (" + Why(noBom, noPrice, engErr) + ")؛ فودکاست فقط روی روزهای پوشش‌دار است.");
                if (line.FoodCostPct != null && incomplete) line.Warnings.Add(IncompleteNote);
                if (line.FoodCostPct != null && line.Model1FoodCostPct != null)
                {
                    line.DeltaPct = R2(line.FoodCostPct.Value - line.Model1FoodCostPct.Value);
                    if (m1Sums.TryGetValue(pfa, out var s1)) { cmpCost2 += line.CostTotal; cmpNet2 += line.CoveredNet; cmpCost1 += s1.Cost; cmpNet1 += s1.Net; }
                }
                else if ((line.FoodCostPct == null) != (line.Model1FoodCostPct == null)) onlyOne++;
                if (line.FoodCostPct != null) { totalCost += line.CostTotal; totalCovNet += line.CoveredNet; }
                line.NetSales = R2(line.NetSales);
                result.Dishes.Add(line);
            }
            result.Dishes = result.Dishes.OrderByDescending(d => d.NetSales).ThenBy(d => d.Code, StringComparer.Ordinal).ToList();
            // همان گرد کردن تب فودکاست: بهای کل به ۲ رقم، سپس ٪
            result.TotalCost = R2(totalCost);
            result.TotalCoveredNet = totalCovNet;
            result.TotalFoodCostPct = totalCovNet > 0 ? R2(result.TotalCost / totalCovNet * 100m) : null;
            if (result.TotalFoodCostPct != null && result.Model1TotalFoodCostPct != null)
                result.DeltaPct = R2(result.TotalFoodCostPct.Value - result.Model1TotalFoodCostPct.Value);

            // جمع هم‌سنج: فقط غذاهایی که در هر دو مدل فودکاست دارند (هر کدام با گرد کردن جمع تب فودکاست)
            result.ComparableDishCount = result.Dishes.Count(d => d.FoodCostPct != null && d.Model1FoodCostPct != null);
            result.ComparableModel2Pct = cmpNet2 > 0 ? R2(R2(cmpCost2) / cmpNet2 * 100m) : null;
            result.ComparableModel1Pct = cmpNet1 > 0 ? R2(R2(cmpCost1) / cmpNet1 * 100m) : null;
            if (result.ComparableModel2Pct != null && result.ComparableModel1Pct != null)
                result.ComparableDelta = R2(result.ComparableModel2Pct.Value - result.ComparableModel1Pct.Value);
            if (onlyOne > 0)
                result.Warnings.Add(onlyOne + " غذا فقط در یکی از دو مدل فودکاست دارد؛ جمع کل دو مدل روی غذاهای یکسانی نیست — «اختلاف روی غذاهای مشترک» را ببینید.");
            if (engineFailed.Count > 0)
                result.Warnings.Add("محاسبه‌ی بهای " + engineFailed.Count + " روز با خطا روبه‌رو شد و آن روزها بدون پوشش‌اند (" +
                                    string.Join("، ", engineFailed.OrderBy(d => d).Take(10).Select(TehranTime.ToJalali)) + (engineFailed.Count > 10 ? " و …" : "") + ")؛ دوباره «محاسبه» را بزنید.");
            if (result.DaysWithoutBoms.Count > 0)
                result.Warnings.Add("ERP برای " + result.DaysWithoutBoms.Count + " روز فروش هیچ BOMی نداد؛ فروش آن روزها بدون بهای مدل دوم است.");
            if (prices.Count == 0)
                result.Warnings.Add("اجرای HIFO روز ارزیابی هیچ ماده اولیه‌ی قیمت‌داری ندارد.");

            // ۴) برند → منو: همان سرویس و قاعده‌ی تب «برند و منو» روی ردیف‌های روزانه‌ی مدل دوم
            var source = new FixedFoodCostSource(ToFoodCostResult(result, fc), adapterDays);
            var (bm, _) = await new HifoBrandMenuService(_db, source, _today).ReportAsync(q.ToFoodCost(), ct);
            if (bm != null)
            {
                bm.HifoRuns = new List<string> { result.RunDate };
                RewriteReasons(bm);
            }
            result.BrandMenu = bm;
            return result;
        }

        /// <summary>
        /// جمع روز به روز مدل دوم روی همه‌ی غذاهای نتیجه: Σ بهای روز ÷ Σ فروش خالص پوشش‌دار (همان ردیف‌های <see cref="Model2DayRow"/>
        /// «جزئیات محاسبه»؛ فرمول دوم ساخته نمی‌شود). روز بدون پوشش → FoodCostPct = null.
        /// </summary>
        public static List<Model2DaySum> DaySums(Model2Result r)
            => r.Dishes.SelectMany(d => d.Days)
                .GroupBy(d => DateOnly.ParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture))
                .OrderBy(g => g.Key)
                .Select(g =>
                {
                    var cov = g.Where(x => x.Covered).ToList();
                    var cost = cov.Sum(x => x.DayCost);
                    var net = cov.Sum(x => x.CoveredNet);
                    return new Model2DaySum
                    {
                        Day = g.Key, DayCost = cost, CoveredNet = net, CoveredQuantity = cov.Sum(x => x.CoveredQuantity),
                        FoodCostPct = cov.Count > 0 && net > 0 ? R2(cost / net * 100m) : null
                    };
                }).ToList();

        /// <summary>غذاهای مدل دوم به شکل FoodCostResult (برای سرویس برند و منو).</summary>
        private static FoodCostResult ToFoodCostResult(Model2Result r, FoodCostResult fc) => new()
        {
            From = r.From, To = r.To, BranchId = r.BranchId,
            Dishes = r.Dishes.Select(d => new FoodCostLine
            {
                PfaId = d.PfaId, Code = d.Code, Title = d.Title, Unit = d.Unit, Quantity = d.Quantity, NetSales = d.NetSales,
                AvgPrice = d.AvgPrice, HifoCost = d.UnitCost, FoodCostPct = d.FoodCostPct, Incomplete = d.Incomplete, Reason = d.Reason,
                SalesDays = d.SalesDays, CoveredDays = d.CoveredDays, Warnings = d.Warnings.ToList()
            }).ToList(),
            LinkedNetSales = fc.LinkedNetSales, UnlinkedNetSales = fc.UnlinkedNetSales,
            TotalFoodCostPct = r.TotalFoodCostPct, TotalHifoCost = r.TotalCost, TotalCoveredNet = r.TotalCoveredNet,
            MissingDays = fc.MissingDays, HifoRuns = new List<string> { r.RunDate }, BranchOptions = fc.BranchOptions
        };

        /// <summary>متن علت‌های مدل اول (اجرا) در گزارش برند و منو → علت‌های مدل دوم (BOM / قیمت روز ارزیابی).</summary>
        private static void RewriteReasons(BrandMenuReport bm)
        {
            string Fix(string s) => s.Replace(HifoFoodCostService.ReasonNoRun, ReasonNoBom, StringComparison.Ordinal)
                .Replace(HifoFoodCostService.ReasonNotInRun, ReasonEngineError, StringComparison.Ordinal)
                .Replace(HifoFoodCostService.ReasonNoPrice, ReasonNoPrice, StringComparison.Ordinal)
                .Replace("روز فروش بدون HIFO", "روز فروش بدون بهای مدل دوم", StringComparison.Ordinal)
                .Replace("روزهای دارای HIFO", "روزهای پوشش‌دار", StringComparison.Ordinal)
                .Replace("HIFO ناقص: برخی اجزای BOM قیمت ندارند.", IncompleteNote, StringComparison.Ordinal);
            void Lines(List<BrandMenuDishLine>? ls)
            {
                foreach (var l in ls ?? new List<BrandMenuDishLine>())
                {
                    if (l.Reason != null) l.Reason = Fix(l.Reason);
                    l.Warnings = l.Warnings.Select(Fix).ToList();
                }
            }
            foreach (var b in bm.Brands) foreach (var m in b.Menus ?? new List<BrandMenuGroup>()) Lines(m.Dishes);
            Lines(bm.Unassigned.Dishes);
        }

        /// <summary>«جزئیات محاسبه»ی یک غذا از نتیجه‌ی محاسبه‌شده (همان اعداد ردیف غذا).</summary>
        public static (Model2Breakdown? Result, string? Error) Breakdown(Model2Result r, int pfaId)
        {
            var line = r.Dishes.FirstOrDefault(d => d.PfaId == pfaId);
            if (line == null) return (null, NotFoundMessage);
            var b = new Model2Breakdown
            {
                PfaId = pfaId, Code = line.Code, Title = line.Title, Unit = line.Unit, From = r.From, To = r.To, EvalDate = r.EvalDate,
                RunDate = r.RunDate, BranchId = r.BranchId, BranchTitle = r.BranchTitle, SepidzItems = line.SepidzItems.ToList(),
                Warnings = line.Warnings.ToList()
            };
            // کپی روزها (کلید مجموعه‌ی قیمت روی کپی نوشته می‌شود)
            b.Days = line.Days.Select(d => new Model2DayRow
            {
                Date = d.Date, Quantity = d.Quantity, NetSales = d.NetSales, UnitPrice = d.UnitPrice, UnitCost = d.UnitCost, Covered = d.Covered,
                Incomplete = d.Incomplete, BomId = d.BomId, BomVersion = d.BomVersion, BomDate = d.BomDate, DayCost = d.DayCost,
                CoveredNet = d.CoveredNet, CoveredQuantity = d.CoveredQuantity, FoodCostPct = d.FoodCostPct, Reason = d.Reason, SourceNote = d.SourceNote,
                Model1UnitCost = d.Model1UnitCost, Model1RunDate = d.Model1RunDate
            }).ToList();

            // مجموعه‌های قیمت: روزهای پوشش‌دار با BOM و بهای واحد یکسان؛ برچسب = تاریخ اعمال و نسخه‌ی BOM غذا (تکراری → شماره)
            var labels = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var g in b.Days.Where(d => d.Covered).GroupBy(d => (d.BomId, d.UnitCost)).OrderBy(g => g.First().Date, StringComparer.Ordinal))
            {
                var f = g.First();
                var label = f.SourceNote ?? ("BOM " + (f.BomDate != null ? Jal(f.BomDate) : "#" + f.BomId) + (f.BomVersion != null ? " v" + f.BomVersion : ""));
                labels[label] = labels.TryGetValue(label, out var n) ? n + 1 : 1;
                if (labels[label] > 1) label += " (" + labels[label] + ")";
                foreach (var d in g) d.BomKey = label;
                b.PriceSets.Add(new Model2PriceSet
                {
                    Key = label, BomId = f.BomId, BomVersion = f.BomVersion, BomDate = f.BomDate, UnitCost = f.UnitCost,
                    Incomplete = g.Any(d => d.Incomplete), Days = g.Count()
                });
            }

            var p = b.Period;
            var pcts = new List<decimal>();
            foreach (var d in b.Days)
            {
                p.Quantity += d.Quantity; p.NetSales += d.NetSales; p.CoveredQuantity += d.CoveredQuantity;
                p.CostTotal += d.DayCost; p.CoveredNet += d.CoveredNet;
                if (d.Covered) p.CoveredDays++;
            }
            p.SalesDays = b.Days.Count;
            var totalsOk = p.Quantity > 0 && p.NetSales > 0;
            decimal? avgCost = p.CoveredQuantity > 0 ? p.CostTotal / p.CoveredQuantity : null;
            decimal? avgPrice = totalsOk && p.CoveredQuantity > 0 && p.CoveredNet > 0 ? p.CoveredNet / p.CoveredQuantity : null;
            p.AvgUnitCost = avgCost == null ? null : R2(avgCost.Value);
            p.AvgCoveredPrice = avgPrice == null ? null : R2(avgPrice.Value);
            p.ControlPct = line.FoodCostPct != null && avgCost != null && avgPrice is > 0 ? R2(avgCost.Value / avgPrice.Value * 100m) : null;
            p.AvgPriceAllDays = totalsOk ? R2(p.NetSales / p.Quantity) : null;
            p.CostTotal = R2(p.CostTotal); p.NetSales = R2(p.NetSales); p.CoveredNet = R2(p.CoveredNet);
            p.CoverageText = HifoDishBreakdownService.FaDigits(p.CoveredDays.ToString(CultureInfo.InvariantCulture) + " از " + p.SalesDays.ToString(CultureInfo.InvariantCulture) + " روز");
            p.FoodCostPct = line.FoodCostPct; p.Reason = line.Reason; p.Incomplete = line.Incomplete;
            p.Model1FoodCostPct = line.Model1FoodCostPct; p.DeltaPct = line.DeltaPct;

            var notes = new List<string>
            {
                "بهای هر روز = BOM معتبر همان روز فروش × قیمت HIFO مواد اولیه از اجرای ذخیره‌شده‌ی " + Jal(r.EvalDate) + " (روز ارزیابی)؛ همه‌ی روزها با قیمت‌های همان یک روز.",
                "فودکاست ٪ دوره = Σ بهای روزها ÷ Σ فروش خالص همان روزها (وزنی با فروش)، مثل مدل اول.",
                "مدل اول برای هر روز اجرای HIFO معتبر همان روز را به کار می‌برد؛ اختلاف = مدل دوم − مدل اول (واحد درصد)."
            };
            var unc = b.Days.Where(d => !d.Covered).ToList();
            if (unc.Count > 0)
                notes.Add("روزهای بدون پوشش: " + string.Join("، ", unc.Take(10).Select(d => Jal(d.Date))) + (unc.Count > 10 ? " و …" : "") +
                          "؛ این روزها از بهای کل و فروش خالص پوشش‌دار بیرون‌اند.");
            notes.Add(b.BranchId == null && (b.BranchTitle.Length == 0 || b.BranchTitle == AllBranches) ? "فروش هر روز جمع همه‌ی شعب نگاشت‌شده است."
                // BranchId خالی با عنوان = چند شعبه (BranchIds)
                : b.BranchId == null ? "فقط فروش شعب «" + b.BranchTitle + "»."
                : "فقط فروش شعبه‌ی «" + b.BranchTitle + "».");
            b.Notes = notes;
            return (b, null);
        }
    }

    /// <summary>منبع ثابت فودکاست برای سرویس برند و منو (ردیف‌های روزانه‌ی مدل دوم به جای مدل اول).</summary>
    internal sealed class FixedFoodCostSource : IHifoFoodCostService
    {
        private readonly FoodCostResult _r;
        private readonly List<FoodCostDayRow> _days;

        public FixedFoodCostSource(FoodCostResult r, List<FoodCostDayRow> days)
        {
            _r = r;
            _days = days;
        }

        public Task<(FoodCostResult? Result, string? Error)> GetAsync(FoodCostQuery q, CancellationToken ct = default)
            => Task.FromResult<(FoodCostResult?, string?)>((_r, null));

        public Task<(FoodCostResult? Result, List<FoodCostDayRow>? Days, string? Error)> GetDailyAsync(FoodCostQuery q, CancellationToken ct = default)
            => Task.FromResult<(FoodCostResult?, List<FoodCostDayRow>?, string?)>((_r, _days, null));
    }

    /// <summary>
    /// خواننده‌ی ERP مدل دوم (فقط GET، روی خواننده‌ی واقعی): کالاها، PFAها و تبدیل واحدها یک بار؛ boms/{date} یک بار برای هر روز؛
    /// اجزای هر BOM (شناسه) فقط یک بار، هر روزی که آن BOM معتبر باشد. BOMهای برگشتی کپی‌اند تا موتورها روی هم اثر نگذارند.
    /// </summary>
    internal sealed class Model2ErpReader : IErpReader
    {
        private readonly IErpReader _r;
        private readonly Lazy<Task<List<ErpProduct>>> _products;
        private readonly Lazy<Task<List<ErpPfa>>> _pfas;
        private readonly ConcurrentDictionary<DateOnly, Lazy<Task<List<ErpBom>>>> _boms = new();
        private readonly ConcurrentDictionary<DateOnly, Dictionary<int, ErpBom>> _picked = new();
        private readonly ConcurrentDictionary<int, Lazy<Task<List<ErpIngredient>?>>> _ingredients = new();
        private readonly ConcurrentDictionary<(int, int), Lazy<Task<decimal?>>> _conversions = new();

        // توکن کل کار (مهلت ۳۰ دقیقه): خواندن‌های مشترک (کش‌شده) با این توکن؛ هر فراخواننده با توکن خودش منتظر می‌ماند
        private readonly CancellationToken _ct;

        public Model2ErpReader(IErpReader inner, CancellationToken jobToken = default)
        {
            _r = inner;
            _ct = jobToken;
            _products = new Lazy<Task<List<ErpProduct>>>(() => _r.GetProductsAsync(_ct));
            _pfas = new Lazy<Task<List<ErpPfa>>>(() => _r.GetPfasAsync(_ct));
        }

        /// <summary>همان قاعده‌ی PricingEngine.Ingest: چند BOM برای یک PFA → جدیدترین (تاریخ اعمال، بعد نسخه، بعد شناسه).</summary>
        internal static Dictionary<int, ErpBom> Pick(IEnumerable<ErpBom> boms) => boms
            .GroupBy(b => b.ProductFeatureApplicabilityId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.ApplyingDate ?? "", StringComparer.Ordinal)
                .ThenByDescending(b => b.Version).ThenByDescending(b => b.Id).First());

        /// <summary>BOM انتخاب‌شده‌ی هر PFA در روز (بعد از GetBomsAsync همان روز)</summary>
        public Dictionary<int, ErpBom> Picked(DateOnly day) => _picked.TryGetValue(day, out var p) ? p : new Dictionary<int, ErpBom>();

        /// <summary>کلید مجموعه‌ی BOM یک روز: روزهای با کلید یکسان یک محاسبه دارند.</summary>
        public string SetKey(DateOnly day)
            => string.Join(";", Picked(day).OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value.Id + ":" + kv.Value.Version));

        private static ErpBom Clone(ErpBom b) => new()
        {
            Id = b.Id, ProductFeatureApplicabilityId = b.ProductFeatureApplicabilityId, ApplyingDate = b.ApplyingDate, Version = b.Version, Type = b.Type,
            Title = b.Title, Ingredients = b.Ingredients?.ToList()
        };

        private async Task<List<ErpBom>> RawBoms(DateOnly date, CancellationToken ct)
        {
            var lazy = _boms.GetOrAdd(date, d => new Lazy<Task<List<ErpBom>>>(async () =>
            {
                var list = await _r.GetBomsAsync(d, _ct);
                _picked[d] = Pick(list);
                return list;
            }));
            return await lazy.Value.WaitAsync(ct);
        }

        public Task<List<ErpProduct>> GetProductsAsync(CancellationToken ct = default) => Copy(_products.Value, ct);
        public Task<List<ErpPfa>> GetPfasAsync(CancellationToken ct = default) => Copy(_pfas.Value, ct);
        private static async Task<List<T>> Copy<T>(Task<List<T>> t, CancellationToken ct) => (await t.WaitAsync(ct)).ToList();

        public async Task<List<ErpBom>> GetBomsAsync(DateOnly date, CancellationToken ct = default)
            => (await RawBoms(date, ct)).Select(Clone).ToList();

        public async Task<List<ErpIngredient>?> GetBomIngredientsAsync(int pfaId, DateOnly date, CancellationToken ct = default)
        {
            await RawBoms(date, ct);
            if (!Picked(date).TryGetValue(pfaId, out var bom)) return await _r.GetBomIngredientsAsync(pfaId, date, ct);
            // اجزای یک BOM (شناسه) در هر روزی که معتبر است یکی است: یک بار خوانده می‌شود.
            // خواندن ناموفق (null یا خطا) کش نمی‌شود تا گروه بعدی دوباره بخواند.
            var lazy = _ingredients.GetOrAdd(bom.Id, _ => new Lazy<Task<List<ErpIngredient>?>>(() => _r.GetBomIngredientsAsync(pfaId, date, _ct)));
            List<ErpIngredient>? list;
            try
            {
                list = await lazy.Value.WaitAsync(ct);
            }
            catch
            {
                if (lazy.Value.IsFaulted || lazy.Value.IsCanceled) _ingredients.TryRemove(KeyValuePair.Create(bom.Id, lazy));
                throw;
            }
            if (list == null) _ingredients.TryRemove(KeyValuePair.Create(bom.Id, lazy));
            return list?.ToList();
        }

        public Task<decimal?> GetConversionRateAsync(int fromUnitId, int toUnitId, CancellationToken ct = default)
            => _conversions.GetOrAdd((fromUnitId, toUnitId), k => new Lazy<Task<decimal?>>(() => _r.GetConversionRateAsync(k.Item1, k.Item2, _ct))).Value.WaitAsync(ct);

        // بقیه فقط عبور (موتور در حالت قیمت ثابت آن‌ها را صدا نمی‌زند)
        public Task<List<ErpFacility>> GetFacilitiesAsync(CancellationToken ct = default) => _r.GetFacilitiesAsync(ct);
        public Task<List<ErpFinancialPeriod>> GetFinancialPeriodsAsync(CancellationToken ct = default) => _r.GetFinancialPeriodsAsync(ct);
        public Task<decimal?> GetLastPurchasePriceAsync(int pfaId, CancellationToken ct = default) => _r.GetLastPurchasePriceAsync(pfaId, ct);
        public Task<List<ErpKardexItem>> GetKardexAsync(int periodId, int facilityId, int productId, CancellationToken ct = default) => _r.GetKardexAsync(periodId, facilityId, productId, ct);
        public Task<List<ErpKardexSummary>?> GetKardexSummaryAsync(int periodId, int facilityId, CancellationToken ct = default) => _r.GetKardexSummaryAsync(periodId, facilityId, ct);
        public Task<List<ErpInventoryItem>?> GetInventoryItemsAsync(int facilityId, DateOnly date, CancellationToken ct = default) => _r.GetInventoryItemsAsync(facilityId, date, ct);
        public Task<List<ErpPurchaseInvoiceHeader>> GetPurchaseInvoicesAsync(CancellationToken ct = default) => _r.GetPurchaseInvoicesAsync(ct);
        public Task<ErpPurchaseInvoice?> GetPurchaseInvoiceAsync(int invoiceId, CancellationToken ct = default) => _r.GetPurchaseInvoiceAsync(invoiceId, ct);
        public Task<int?> GetInventoryItemIdAsync(int facilityId, int pfaId, CancellationToken ct = default) => _r.GetInventoryItemIdAsync(facilityId, pfaId, ct);
        public Task<List<ErpInventoryTransaction>?> GetInventoryItemTransactionsAsync(int inventoryItemId, CancellationToken ct = default) => _r.GetInventoryItemTransactionsAsync(inventoryItemId, ct);
        public Task<List<ErpIssuanceHeader>> GetIssuancesAsync(int facilityId, CancellationToken ct = default) => _r.GetIssuancesAsync(facilityId, ct);
        public Task<ErpIssuance?> GetIssuanceAsync(int issuanceId, CancellationToken ct = default) => _r.GetIssuanceAsync(issuanceId, ct);
        public Task<List<ErpEnumOption>?> GetIssuancePurposesAsync(CancellationToken ct = default) => _r.GetIssuancePurposesAsync(ct);
    }

    // ======================================================================= اجرای پس‌زمینه و کش

    /// <summary>یک محاسبه‌ی پس‌زمینه‌ی مدل دوم (فقط حافظه).</summary>
    public sealed class Model2Job
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Model2Query Query { get; init; } = new();
        public int RunId { get; init; }
        /// <summary>مهر داده (<see cref="HifoModel2Service.StampAsync"/>) که کلید کش با آن ساخته می‌شود</summary>
        public string Stamp { get; init; } = string.Empty;
        public string StartedBy { get; init; } = string.Empty;
        public DateTime StartedAt { get; init; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; set; }
        public volatile string Status = RunStatuses.Running;
        public volatile string Message = "در صف اجرا…";
        public int Done;
        public int Total;
        public Model2Result? Result { get; set; }
    }

    public interface IHifoModel2RunService
    {
        /// <summary>
        /// محاسبه‌ی پس‌زمینه (همیشه تازه؛ نتیجه در کش جایگزین می‌شود). runId = اجرای HIFO روز ارزیابی (از CheckAsync)؛
        /// stamp = مهر داده (StampAsync). همان کلید در جریان → همان کار؛ بیش از سقف → PricingException.
        /// </summary>
        Model2Job Start(Model2Query q, int runId, string stamp, string startedBy);
        Model2Job? Get(Guid id);
        /// <summary>نتیجه‌ی کش‌شده برای (بازه، شعبه، تاریخ ارزیابی، اجرا، مهر داده)؛ null = هنوز محاسبه نشده، داده عوض شده یا منقضی شده</summary>
        Model2Result? Cached(Model2Query q, int runId, string stamp);

        /// <summary>افزودنی: کار در جریان با همین کلید (برای «در حال محاسبه» کارت داشبورد)؛ پیش‌فرض = هیچ</summary>
        Model2Job? Running(Model2Query q, int runId, string stamp) => null;
    }

    /// <summary>
    /// اجرای پس‌زمینه‌ی مدل دوم با پیشرفت (Singleton؛ هر اجرا scope خودش، حداکثر ۳۰ دقیقه). نتیجه فقط در حافظه برای
    /// (بازه، شعبه، تاریخ ارزیابی، شناسه‌ی اجرا، مهر داده) کش می‌شود؛ جایگزینی اجرای HIFO، دریافت فروش، تغییر اتصال یا تخصیص منو و
    /// تنظیمات موتور کلید را عوض می‌کنند و کش قبلی دیگر پیدا نمی‌شود.
    /// </summary>
    public sealed class HifoModel2RunService : IHifoModel2RunService
    {
        private static readonly TimeSpan Retention = TimeSpan.FromHours(3);
        public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);
        public const string TimeoutMessage = "محاسبه‌ی مدل دوم بیش از ۳۰ دقیقه طول کشید و متوقف شد؛ بازه را کوتاه‌تر کنید یا دوباره امتحان کنید.";
        public const string BusyMessage = "چند محاسبه‌ی مدل دوم هم‌اکنون در حال اجراست؛ کمی بعد دوباره امتحان کنید.";
        private const int MaxConcurrentRuns = 2;
        private const int MaxCached = 30;

        private readonly ConcurrentDictionary<Guid, Model2Job> _jobs = new();
        private readonly ConcurrentDictionary<string, (Model2Result Result, DateTime At)> _cache = new();
        private readonly object _startLock = new();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<HifoModel2RunService> _logger;

        public HifoModel2RunService(IServiceScopeFactory scopeFactory, ILogger<HifoModel2RunService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public static string Key(Model2Query q, int runId, string stamp)
            => HifoModel2Service.Iso(q.From) + "|" + HifoModel2Service.Iso(q.To) + "|" + (q.BranchId ?? 0).ToString(CultureInfo.InvariantCulture) + "|" +
               HifoModel2Service.Iso(q.EvalDate) + "|" + runId.ToString(CultureInfo.InvariantCulture) + "|" + stamp + q.FilterKey();

        public Model2Job Start(Model2Query q, int runId, string stamp, string startedBy)
        {
            var job = new Model2Job { Query = q, RunId = runId, Stamp = stamp, StartedBy = startedBy };
            var key = Key(q, runId, stamp);
            lock (_startLock)
            {
                Cleanup();
                // همان محاسبه در جریان است → همان را برگردان
                var same = _jobs.Values.FirstOrDefault(j => j.Status == RunStatuses.Running && Key(j.Query, j.RunId, j.Stamp) == key);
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
                    var settingsService = sp.GetRequiredService<ISettingsService>();
                    var settings = await settingsService.GetAsync(ct);
                    var connection = settingsService.GetConnection(settings)
                        ?? throw new PricingException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).");
                    var reader = sp.GetRequiredService<IErpClientFactory>().CreateReader(connection);
                    var svc = new HifoModel2Service(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<IHifoFoodCostService>(), null, _logger);
                    var result = await svc.ComputeAsync(q, reader, HifoModel2Service.EngineSettings(settings), startedBy, progress, ct, expectedRunId: runId);
                    job.Result = result;
                    Put(key, result);
                    job.Message = result.Dishes.Count + " غذا در " + result.SaleDays + " روز فروش محاسبه شد (" + result.BomGroups + " مجموعه‌ی BOM).";
                    job.FinishedAt = DateTime.UtcNow;
                    job.Status = RunStatuses.Succeeded;
                }
                catch (Exception ex)
                {
                    var timedOut = cts.IsCancellationRequested && ex is OperationCanceledException;
                    _logger.LogWarning("محاسبه‌ی مدل دوم فودکاست شکست خورد ({Type}{Timeout})", ex.GetType().Name, timedOut ? "، پایان مهلت" : "");
                    job.Message = timedOut ? TimeoutMessage : PricingRunService.DescribeError(ex);
                    job.FinishedAt = DateTime.UtcNow;
                    job.Status = RunStatuses.Failed;
                }
            });
            return job;
        }

        public Model2Job? Get(Guid id)
        {
            Cleanup();
            return _jobs.TryGetValue(id, out var j) ? j : null;
        }

        public Model2Result? Cached(Model2Query q, int runId, string stamp)
        {
            Cleanup();
            return _cache.TryGetValue(Key(q, runId, stamp), out var c) ? c.Result : null;
        }

        public Model2Job? Running(Model2Query q, int runId, string stamp)
        {
            var key = Key(q, runId, stamp);
            return _jobs.Values.FirstOrDefault(j => j.Status == RunStatuses.Running && Key(j.Query, j.RunId, j.Stamp) == key);
        }

        /// <summary>نتیجه‌ی یک محاسبه‌ی موفق را زیر کلیدش در کش می‌گذارد (قدیمی‌ترین‌ها بیش از سقف حذف می‌شوند).</summary>
        internal void Put(string key, Model2Result r)
        {
            _cache[key] = (r, DateTime.UtcNow);
            if (_cache.Count > MaxCached)
                foreach (var old in _cache.OrderBy(kv => kv.Value.At).Take(_cache.Count - MaxCached).ToList()) _cache.TryRemove(old.Key, out _);
        }

        /// <summary>فقط آزمون: یک کار ساخته‌شده را مستقیم ثبت می‌کند (بدون اجرا).</summary>
        internal void Adopt(Model2Job job) => _jobs[job.Id] = job;

        /// <summary>
        /// کار تمام‌شده از زمان پایانش (یا شروع اگر ثبت نشده) بیش از ۳ ساعت → حذف. کار در جریان هرگز حذف نمی‌شود،
        /// مگر از مهلت ۳۰ دقیقه به‌وضوح گذشته باشد (که خود مهلت آن را شکست‌خورده کرده است).
        /// </summary>
        private void Cleanup()
        {
            var now = DateTime.UtcNow;
            var cutoff = now - Retention;
            foreach (var kv in _jobs)
            {
                var j = kv.Value;
                var remove = j.Status == RunStatuses.Running
                    ? j.StartedAt < now - Timeout - Retention
                    : (j.FinishedAt ?? j.StartedAt) < cutoff;
                if (remove) _jobs.TryRemove(kv.Key, out _);
            }
            foreach (var kv in _cache)
                if (kv.Value.At < cutoff) _cache.TryRemove(kv.Key, out _);
        }

        private sealed class InlineProgress : IProgress<PricingProgress>
        {
            private readonly Action<PricingProgress> _handler;
            public InlineProgress(Action<PricingProgress> handler) => _handler = handler;
            public void Report(PricingProgress value) => _handler(value);
        }
    }
}
