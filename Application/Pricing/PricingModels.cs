using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>ورودی یک اجرای موتور قیمت‌گذاری.</summary>
    public class PricingEngineOptions
    {
        /// <summary>تاریخ مبنا (تهران)</summary>
        public DateOnly Date { get; set; }

        /// <summary>امروزِ تهران (برای هشدار «آخرین قیمت خرید تا امروز است»)</summary>
        public DateOnly Today { get; set; }

        /// <summary>انبار مبنای میانگین متحرک</summary>
        public int? FacilityId { get; set; }

        /// <summary>null = خودکار</summary>
        public int? FixedPeriodId { get; set; }

        public string TypeRaw { get; set; } = "1";
        public string TypeSemi { get; set; } = "2";
        public string TypeFinal { get; set; } = "3";

        public string MultiVariantRule { get; set; } = "avg";

        public int MaxConcurrency { get; set; } = 6;

        /// <summary>
        /// منبع قیمت مواد اولیه: app (پیش‌فرض) = آخرین فاکتور خرید تأییدشده و میانگین متحرک از گردش قلم موجودی،
        /// erp = last-purchase-price و کاردکس مالی ERP (روش فاز ۱).
        /// </summary>
        public string PriceSource { get; set; } = PriceSources.App;

        /// <summary>فقط App: نمایه‌ی فاکتورهای خرید تأییدشده (null = خالی)</summary>
        public PurchaseInvoiceIndex? Invoices { get; set; }

        /// <summary>فقط App: فی اولین انبارگردانی ایمپورت‌شده به ازای PFA در انبار FacilityId (مواد اولیه و کالاهای BOM‌دار موجود در انبار)</summary>
        public IReadOnlyDictionary<int, decimal>? OpeningFees { get; set; }

        /// <summary>
        /// مسیر داخلی «بهای تمام‌شده HIFO» (فقط ماژول HIFO آن را روشن می‌کند؛ پیش‌فرض خاموش).
        /// خاموش = خروجی آخرین قیمت/میانگین و درخت هزینه دقیقاً مثل قبل (فیلدهای HIFO null می‌مانند).
        /// </summary>
        public bool ComputeHifo { get; set; }

        /// <summary>
        /// مدل دوم فودکاست: تاریخ خواندن BOMها و اجزایشان (روز فروش) جدا از <see cref="Date"/>؛ null = همان Date (پیش‌فرض، بدون تغییر).
        /// </summary>
        public DateOnly? BomDate { get; set; }

        /// <summary>
        /// مدل دوم فودکاست: قیمت ثابت HIFO هر PFA ماده اولیه (به ازای واحد پایه‌ی کالا، از اجرای ذخیره‌شده‌ی روز ارزیابی).
        /// null = خاموش (پیش‌فرض). روشن = هیچ قیمت، کاردکس یا گردشی از ERP خوانده نمی‌شود و فقط مسیر HIFO معتبر است (ComputeHifo لازم).
        /// </summary>
        public IReadOnlyDictionary<int, decimal>? FixedRawPrices { get; set; }

        internal bool IncludeZeroFixedRawPrices { get; set; }

        /// <summary>
        /// «کالاهای بی‌هزینه» (تنظیمات): کد کالا یا کد PFA یکسان‌شده (<see cref="ZeroCostCodeList.Normalize"/>).
        /// کالای بدون BOM با این کد در همه‌ی روش‌ها (آخرین قیمت، میانگین، HIFO، قیمت ثابت مدل دوم) ۰ و کامل است.
        /// null یا خالی = خاموش (خروجی دقیقاً مثل قبل).
        /// </summary>
        public HashSet<string>? ZeroCostCodes { get; set; }

        /// <summary>
        /// «کالاهای حذف‌شده از BOM» (تنظیمات): کد کالا یا کد PFA یکسان‌شده. ردیف BOM با این کد در هر لایه از اجزای BOM کنار گذاشته
        /// می‌شود (نه در بها، نه در درخت هزینه، نه در گردش). کد کالای ردیف، یا کد همه‌ی واریانت‌های نامزدش (CandidatePfas).
        /// null یا خالی = خاموش (خروجی دقیقاً مثل قبل).
        /// </summary>
        public HashSet<string>? BomExcludedCodes { get; set; }
    }

    public class PricingProgress
    {
        public string Message { get; set; } = string.Empty;
        public int Done { get; set; }
        public int Total { get; set; }
    }

    public class PeriodInfo
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public DateOnly? StartDay { get; set; }
        public DateOnly? EndDay { get; set; }
    }

    public class PricingRunResult
    {
        public DateOnly Date { get; set; }
        public PeriodInfo? Period { get; set; }
        public List<PricedRow> Rows { get; set; } = new();
        /// <summary>هشدارهای کلی اجرا (مثلاً دوره یا انبار مبنا پیدا نشد)</summary>
        public List<string> RunWarnings { get; set; } = new();
    }

    /// <summary>یک ردیف قیمت (یک PFA دارای BOM). مبالغ به ازای هر واحد پایه‌ی محصول (خروجی UnitBasis: جمع BOM ÷ unitFactor).</summary>
    public class PricedRow
    {
        public int PfaId { get; set; }
        public int ProductId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>semi / final (PFA دارای BOM) یا raw (PFA بدون BOM: برگ BOMها یا موجود در انبار مبنا)</summary>
        public string Kind { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal? LastPrice { get; set; }
        public decimal? AvgPrice { get; set; }
        /// <summary>اجزای هزینه — فاز ۱ غیرفعال و ۰</summary>
        public decimal Waste { get; set; }
        public decimal Overhead { get; set; }
        public decimal Labor { get; set; }
        public bool IncompleteLast { get; set; }
        public bool IncompleteAvg { get; set; }
        public List<string> Warnings { get; set; } = new();
        public CostNode Detail { get; set; } = new();

        // ---- مسیر HIFO (فقط وقتی PricingEngineOptions.ComputeHifo روشن است؛ وگرنه null/false) ----

        /// <summary>میانگین وزنی (با مقدار) ۳ خرید تأییدشده‌ی آخر تا تاریخ مبنا، به ازای واحد پایه (فقط ماده اولیه)</summary>
        public decimal? Last3Price { get; set; }
        /// <summary>تعداد خریدهایی که در Last3Price آمد (۰ تا ۳؛ چند واریانت = بیشترین)</summary>
        public int? Last3Count { get; set; }
        /// <summary>«قیمت انتخابی HIFO»: ماده اولیه = بیشترینِ سه قیمت موجود؛ نیمه‌ساخته/نهایی = Σ مقدار × HIFO جزء (فقط BOM)</summary>
        public decimal? HifoPrice { get; set; }
        /// <summary>last / avg / last3 (برنده‌ی ماده اولیه)، bom (کالای BOM‌دار)، یا null (هیچ قیمتی نبود)</summary>
        public string? HifoSource { get; set; }
        public bool IncompleteHifo { get; set; }
        /// <summary>هشدارهای مسیر HIFO (جدا از Warnings تا خروجی قیمت‌گذاری روز عوض نشود)</summary>
        public List<string>? HifoWarnings { get; set; }

        /// <summary>
        /// افزودنی (هزینه‌ی کانال، فاز B؛ فقط کالای BOM‌دار با مسیر HIFO روشن): بهای HIFO ردیف‌های سطح اول BOM انتخاب‌شده،
        /// گروه‌بندی‌شده به (بسته‌بندی/غذا، مجموعه‌ی کانال). BOM غیر پکیج فروش = یک گروه «غذا، همه‌ی کانال‌ها».
        /// Σ گروه‌ها = <see cref="HifoPrice"/> (پیش از گرد کردن). در JSON پاسخ‌ها نمی‌آید.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public List<ChannelCostGroup>? ChannelGroups { get; set; }
    }

    /// <summary>
    /// یک گروه هزینه‌ی کانال: ردیف‌های سطح اول BOM با یک نوع (بسته‌بندی یا غذا) و یک مجموعه‌ی کانال.
    /// شکل فشرده‌ی ذخیره در HifoRunItems.ChannelCostJson: {"p":bool,"m":mask,"c":unitCost}.
    /// </summary>
    public sealed class ChannelCostGroup
    {
        /// <summary>بسته‌بندی (ingredientType = ۵)</summary>
        [System.Text.Json.Serialization.JsonPropertyName("p")]
        public bool Packaging { get; set; }
        /// <summary>ماسک بیتی کانال‌ها (بیت ۱&lt;&lt;کانال)؛ ۰ = همه‌ی کانال‌ها</summary>
        [System.Text.Json.Serialization.JsonPropertyName("m")]
        public int Mask { get; set; }
        /// <summary>بهای واحد (همان مبنای UnitBasis قیمت HIFO کالا)</summary>
        [System.Text.Json.Serialization.JsonPropertyName("c")]
        public decimal Cost { get; set; }

        /// <summary>
        /// ماسک «هیچ کانال»: بیت ۰ که هیچ کانال فروشی (۱..۳۰) ندارد؛ برای ردیفی که کانال‌هایش همه نامعتبرند (نه «همه‌ی کانال‌ها»).
        /// </summary>
        public const int NoChannelMask = 1;

        /// <summary>
        /// مجموعه‌ی کانال → ماسک. null یا [] = ۰ = همه‌ی کانال‌ها. شناسه‌های بیرون از ۱..۳۰ (یا توکن ناخوانا که خواننده‌ی ERP
        /// به -۱ تبدیل می‌کند) نادیده؛ اگر فهرست ناتهی هیچ شناسه‌ی معتبری نداشت = <see cref="NoChannelMask"/> (با هیچ کانالی جور نمی‌شود).
        /// </summary>
        public static int MaskOf(IEnumerable<int>? channels)
        {
            var m = 0;
            var any = false;
            foreach (var c in channels ?? Enumerable.Empty<int>())
            {
                any = true;
                if (c is >= 1 and <= 30) m |= 1 << c;
            }
            return any && m == 0 ? NoChannelMask : m;
        }

        /// <summary>شناسه‌های نامعتبر (بیرون از ۱..۳۰) یک فهرست کانال، برای هشدار</summary>
        public static List<int> InvalidIds(IEnumerable<int>? channels)
            => (channels ?? Enumerable.Empty<int>()).Where(c => c is < 1 or > 30).Distinct().ToList();

        /// <summary>این گروه در مجموعه‌ی کانال فروش (ماسک) فعال است: «همه‌ی کانال‌ها» یا اشتراک ناتهی</summary>
        public bool ActiveIn(int saleMask) => Mask == 0 || (Mask & saleMask) != 0;

        /// <summary>(غذا، بسته‌بندی) برای مجموعه‌ی کانال فروش: جمع گروه‌هایی که در «هر کدام» از کانال‌ها فعال‌اند</summary>
        public static (decimal Food, decimal Packaging) For(IEnumerable<ChannelCostGroup> groups, int saleMask)
        {
            decimal food = 0, pack = 0;
            foreach (var g in groups)
            {
                if (!g.ActiveIn(saleMask)) continue;
                if (g.Packaging) pack += g.Cost; else food += g.Cost;
            }
            return (food, pack);
        }

        private static readonly System.Text.Json.JsonSerializerOptions CompactJson = new();

        /// <summary>شکل ذخیره‌ی HifoRunItems.ChannelCostJson (بها گرد به ۴ رقم اعشار)</summary>
        public static string Serialize(IEnumerable<ChannelCostGroup> groups)
            => System.Text.Json.JsonSerializer.Serialize(groups.Select(g => new ChannelCostGroup
            {
                Packaging = g.Packaging, Mask = g.Mask, Cost = Math.Round(g.Cost, 4, MidpointRounding.AwayFromZero)
            }).ToList(), CompactJson);

        /// <summary>ChannelCostJson ذخیره‌شده → گروه‌ها؛ null، خالی یا خراب = null (اجرای قدیمی / بدون داده‌ی کانال)</summary>
        public static List<ChannelCostGroup>? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return System.Text.Json.JsonSerializer.Deserialize<List<ChannelCostGroup>>(json, CompactJson); }
            catch (System.Text.Json.JsonException) { return null; }
        }
    }

    /// <summary>
    /// گره‌ی درخت هزینه. برای ریشه، Children همان خطوط BOM است.
    /// UnitLast/UnitAvg بهای یک واحدِ کالای این گره است؛ LineLast/LineAvg = Qty × بهای واحد.
    /// </summary>
    public class CostNode
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<ChannelIngredient>? ChannelIngredients { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        internal bool HasKnownQuantity { get; set; } = true;

        public int ProductId { get; set; }
        public int? PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>raw / semi / cycle</summary>
        public string Kind { get; set; } = string.Empty;
        /// <summary>مقدار مصرف تبدیل‌شده به واحد کالای این گره</summary>
        public decimal Qty { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal? UnitLast { get; set; }
        public decimal? UnitAvg { get; set; }
        public decimal? LineLast { get; set; }
        public decimal? LineAvg { get; set; }
        public bool IncompleteLast { get; set; }
        public bool IncompleteAvg { get; set; }
        public List<string> Warnings { get; set; } = new();
        public List<CostNode> Children { get; set; } = new();

        // ---- مسیر HIFO: وقتی خاموش است null می‌مانند و در JSON (DetailJson snapshot) نوشته نمی‌شوند ----

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public decimal? UnitLast3 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public decimal? UnitHifo { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public decimal? LineHifo { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? HifoSource { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? IncompleteHifo { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? HifoWarnings { get; set; }

        /// <summary>
        /// میانگین متحرک این گره از گردش خود کالا در انبار مبناست (نه جمع BOM)؛ زیرشاخه‌هایش ستون میانگین ندارند
        /// و UI به‌جای «—» برچسب «از گردش خود ‹این گره›» نشان می‌دهد. فقط نمایشی؛ false در JSON نوشته نمی‌شود.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool AvgFromOwnWalk { get; set; }
    }

    /// <summary>Historical ingredient quantities and rates per base unit of the sold product.</summary>
    public sealed record ChannelIngredient(int ProductId, string Code, string Title, string Unit, int Mask,
        bool Packaging, decimal Norm, decimal Rate);

    /// <summary>منبع «قیمت انتخابی HIFO» یک ردیف/گره.</summary>
    public static class HifoSources
    {
        public const string Last = "last";
        public const string Avg = "avg";
        public const string Last3 = "last3";
        public const string Bom = "bom";
        /// <summary>مدل دوم فودکاست: قیمت ماده اولیه از اجرای HIFO ذخیره‌شده‌ی روز ارزیابی</summary>
        public const string Fixed = "run";
        /// <summary>«کالای بی‌هزینه» طبق تنظیمات (قیمت ۰)</summary>
        public const string Zero = "zero";

        public static string Label(string? source) => source switch
        {
            Zero => "بی‌هزینه",
            Last => "آخرین قیمت خرید",
            Avg => "میانگین متحرک",
            Last3 => "میانگین ۳ خرید آخر",
            Bom => "BOM (جمع اجزا)",
            Fixed => "اجرای HIFO روز ارزیابی",
            _ => "—"
        };
    }

    public static class HifoWarnings
    {
        public const string FewerThan3 = "کمتر از ۳ خرید؛ میانگین روی خریدهای موجود حساب شد";
        public const string NoPrice = "هیچ‌کدام از سه قیمت (آخرین خرید، میانگین متحرک، میانگین ۳ خرید آخر) موجود نیست؛ قیمت HIFO ندارد";
        public const string Incomplete = "برخی اجزا قیمت HIFO ندارند؛ جمع HIFO ناقص است";
        public const string ErpLast3 = "در منبع قیمت ERP میانگین ۳ خرید آخر محاسبه نمی‌شود";
        /// <summary>مدل دوم فودکاست: این ماده اولیه در اجرای HIFO روز ارزیابی قیمت ندارد</summary>
        public const string NotInFixedRun = "در اجرای HIFO روز ارزیابی قیمت ندارد";
        /// <summary>مدل دوم فودکاست: فقط بعضی واریانت‌های این ماده اولیه در اجرای روز ارزیابی قیمت دارند</summary>
        public const string SomeVariantsNotInFixedRun = "برخی واریانت‌های این ماده اولیه در اجرای HIFO روز ارزیابی قیمت ندارند؛ قیمت از واریانت‌های قیمت‌دار است";
    }

    public static class ProductKinds
    {
        public const string Raw = "raw";
        public const string Semi = "semi";
        public const string Final = "final";
        public const string Cycle = "cycle";

        public static string Label(string kind) => kind switch
        {
            Raw => "ماده اولیه",
            Semi => "نیمه‌ساخته",
            Final => "نهایی",
            Cycle => "حلقه",
            _ => kind
        };
    }

    public static class PricingWarnings
    {
        public const string Cycle = "حلقه در BOM";
        public const string NoLastPrice = "آخرین قیمت خرید یافت نشد";
        /// <summary>منبع داخل اپ: کالا تا تاریخ مبنا هیچ خرید تأییدشده‌ای ندارد؛ آخرین قیمت = فی ایمپورت‌شده‌ی ابتدای دوره</summary>
        public const string LastFromOpeningFee = "آخرین خرید ندارد؛ فی ابتدای دوره جایگزین شد";
        /// <summary>«کالاهای بی‌هزینه» تنظیمات: قیمت ۰ و کامل در همه‌ی روش‌ها (یادداشت خط؛ به هشدارهای ردیف والد منتقل نمی‌شود)</summary>
        public const string ZeroCostItem = "کالای بی‌هزینه طبق تنظیمات";
        /// <summary>خط BOM با چند واریانت که فقط بعضی در «کالاهای بی‌هزینه» هستند: قیمت عادی حساب می‌شود</summary>
        public const string ZeroCostPartial = "فقط برخی واریانت‌های این کالا در «کالاهای بی‌هزینه» هستند؛ قیمت عادی حساب شد (برای صفر شدن، کد کالا یا همه‌ی واریانت‌ها را اضافه کنید)";
        /// <summary>کاردکس قیمت کالا: کالای بی‌هزینه (موتور ۰ می‌گذارد؛ گردش واقعی فقط برای اطلاع)</summary>
        public const string ZeroCostKardex = "کالای بی‌هزینه طبق تنظیمات: موتور قیمت این کالا را در همه‌ی روش‌ها ۰ می‌گذارد؛ گردش زیر فقط برای اطلاع است";
        public const string LastPriceIsToday = "آخرین قیمت خرید تا امروز است، نه تا تاریخ مبنا";
        public const string NoKardex = "تا این تاریخ در دوره، موجودی ابتدای دوره یا ورودی ثبت نشده";
        public const string ZeroStock = "موجودی صفر در انبار مبنا؛ آخرین نرخ ورود مبنا شد";
        public const string NoPeriod = "دوره مالی شامل این تاریخ پیدا نشد (میانگین متحرک محاسبه نمی‌شود)";
        public const string NoFacility = "انبار مبنای میانگین متحرک در تنظیمات انتخاب نشده";
        public const string IncompleteRow = "برخی اجزا قیمت ندارند؛ جمع ناقص است";
        /// <summary>ردیف BOM‌دار: فقط آخرین قیمت خرید ناقص است (هر دو ناقص = IncompleteRow)</summary>
        public const string IncompleteLastOnly = "آخرین قیمت خرید ناقص است (برخی اجزا آخرین قیمت خرید ندارند)؛ میانگین متحرک کامل است";
        /// <summary>ردیف BOM‌دار: فقط میانگین متحرک ناقص است (هر دو ناقص = IncompleteRow)</summary>
        public const string IncompleteAvgOnly = "میانگین متحرک ناقص است (برخی اجزا میانگین ندارند)؛ آخرین قیمت خرید کامل است";

        /// <summary>کالای BOM‌دار با گردش خودش: میانگین پیمایش خود کالا ناقص است (نه به خاطر اجزا)؛ آخرین قیمت کامل</summary>
        public const string OwnWalkAvgIncomplete = "میانگین گردش خود کالا ناقص است؛ آخرین قیمت خرید کامل است";
        /// <summary>کالای BOM‌دار با گردش خودش: میانگین پیمایش خود کالا و آخرین قیمت (از اجزا) هر دو ناقص‌اند</summary>
        public const string OwnWalkAvgAndLastIncomplete = "میانگین گردش خود کالا ناقص است؛ آخرین قیمت خرید هم ناقص است (برخی اجزا آخرین قیمت خرید ندارند)";

        /// <summary>
        /// هشدار ناقص ردیف/گره BOM‌دار (فقط BOM‌دار؛ ماده اولیه این هشدار را ندارد) بر اساس اینکه کدام روش ناقص است؛ هیچ‌کدام = null.
        /// اجزای خوانده‌نشده = متن عمومی. ownWalk = میانگین از گردش خود کالاست، پس ناقص بودن میانگین به اجزا ربطی ندارد.
        /// </summary>
        public static string? IncompleteFor(bool incompleteLast, bool incompleteAvg, bool ingredientsFailed = false, bool ownWalk = false)
            => !incompleteLast && !incompleteAvg ? null
             : ingredientsFailed ? IncompleteRow
             : ownWalk && incompleteAvg ? (incompleteLast ? OwnWalkAvgAndLastIncomplete : OwnWalkAvgIncomplete)
             : incompleteLast && incompleteAvg ? IncompleteRow
             : incompleteLast ? IncompleteLastOnly
             : IncompleteAvgOnly;
        public const string EmptyBom = "BOM هیچ جزئی ندارد";
        public const string UnknownProduct = "کالا در فهرست محصولات ERP نیست";
        public const string BomIngredientsUnavailable = "اجزای BOM از ERP خوانده نشد؛ جمع ناقص است";

        // منبع «محاسبه داخل اپ»
        public const string NoMovements = "تا این تاریخ گردشی در انبار مبنا ثبت نشده";
        public const string NoInventoryItem = "این کالا در انبار مبنا قلم موجودی ندارد";
        public const string TransactionsUnavailable = "گردش قلم موجودی از ERP خوانده نشد";
        public const string StocktakeFromFirstPurchase = "فی انبارگردانی از اولین خرید";
        public const string StocktakeWithoutFee = "انبارگردانی بدون فی (نه ایمپورت، نه خرید بعدی)؛ به میانگین جاری وارد شد";
        public const string ReceiptWithoutInvoice = "رسید بدون فاکتور تأییدشده";
        public const string ReceiptWithoutFee = "رسید خرید بدون هیچ فاکتور تأییدشده؛ به میانگین جاری وارد شد";
        public const string InflowWithoutCost = "ورودی بدون نرخ (نه فی انبارگردانی، نه خرید تأییدشده)؛ میانگین محاسبه نشد — فی انبارگردانی را ایمپورت کنید";
        public const string ComputedStockNegative = "موجودی محاسبه‌شده منفی شد؛ گردش انبار ناقص است";
        public const string StocktakeRebased = "پایه‌گذاری دوباره در انبارگردانی (موجودی منفی بود)";
        /// <summary>متن «n گردش بدون تاریخ» بعد از عدد (مشترک بین متن و IsAverageWalkWarning)</summary>
        public const string MovementsWithoutDateTail = " گردش بدون تاریخ (occuredOn و creationDate) کنار گذاشته شد";
        public static string MovementsWithoutDate(int count) => count + MovementsWithoutDateTail;
        public const string InvoiceListUnavailable = "فهرست فاکتورهای خرید از ERP خوانده نشد؛ با فاکتورهای کش‌شده‌ی قبلی محاسبه شد";
        public static string InvoicesUnreadable(int count) => $"جزئیات {count} فاکتور خرید از ERP خوانده نشد؛ در این محاسبه اثر ندارند";

        public const string StockUnavailable = "موجودی انبار مبنا از ERP خوانده نشد؛ فقط مواد اولیه‌ی به‌کاررفته در BOMها قیمت خوردند";

        // کالای BOM‌دار با گردش خودش در انبار مبنا (میانگین متحرک خود کالا، تصمیم ۲۰۲۶-۱۰-۰۷)
        public const string StocktakeFromBomCost = "فی انبارگردانی ایمپورت نشده؛ از بهای BOM همان روز";
        public const string InflowWithoutBomCost = "بهای BOM روز ورود معلوم نبود (هیچ جزئی تا آن روز میانگین نداشت)؛ به میانگین جاری وارد شد";
        public const string BomCostIncomplete = "بهای BOM روز ورود ناقص است (برخی اجزا تا آن روز میانگین نداشتند)";
        /// <summary>یادداشت خط BOM والد: میانگین این جزء از گردش خودش است، نه جمع BOM (به هشدارهای ردیف والد منتقل نمی‌شود)</summary>
        public const string OwnStockAverageLine = "میانگین این جزء از روی موجودی خودش در انبار مرکزی حساب شده، نه از قیمت اجزایش؛ جزئیات در صفحه‌ی «کاردکس قیمت کالا»";
        public const string OwnWalkUnavailable = "میانگین گردش خود کالا در انبار مبنا محاسبه نشد؛ میانگین از BOM روز مبنا";
        public const string StockUnavailableBomWalk = "موجودی انبار مبنا خوانده نشد؛ کالاهای BOM‌دار از BOM روز مبنا قیمت خوردند، نه از گردش خودشان";

        /// <summary>یادداشت ردیف کالای BOM‌دار با گردش خودش: مانده و میانگین پایانی پیمایش (درخت BOM فقط برای مقایسه است)</summary>
        public static string OwnStockAverage(decimal qty, decimal? avg, string unit)
            => "میانگین متحرک این کالا از روی موجودی خودش در انبار مرکزی حساب شده، نه از قیمت اجزا" +
               " (موجودی فعلی: " + FaNumber(qty.ToString("#,0.###", System.Globalization.CultureInfo.InvariantCulture)) +
               (string.IsNullOrWhiteSpace(unit) ? "" : " " + unit.Trim()) +
               (avg is decimal a ? "، میانگین هر واحد: " + FaNumber(Math.Round(a, 0, MidpointRounding.AwayFromZero).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture)) + " ریال" : "") +
               "). برای دیدن جزئیات، این کالا را در صفحه‌ی «کاردکس قیمت کالا» باز کنید.";

        /// <summary>ارقام فارسی با جداکننده‌ی هزارگان و اعشار فارسی (برای متن هشدارها).</summary>
        private static string FaNumber(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (var ch in s)
                sb.Append(ch switch { >= '0' and <= '9' => (char)('۰' + (ch - '0')), ',' => '٬', '.' => '٫', _ => ch });
            return sb.ToString();
        }

        /// <summary>
        /// هشدارهای پیمایش میانگین متحرک (کاردکس/گردش انبار مبنا). کالای BOM‌دار با گردش خودش (قاعده‌ی ۷) میانگین اجزا را
        /// به کار نمی‌برد، پس این هشدارهای اجزا به ردیف آن منتقل نمی‌شوند. هشدارهای آخرین قیمت و ساختاری می‌مانند.
        /// فقط برای هشدارهای گره‌های زیرشاخه به کار می‌رود (CollectWarnings)؛ یادداشت OwnWalkUnavailable خود ردیف همیشه می‌ماند.
        /// </summary>
        public static readonly IReadOnlySet<string> AverageWalkWarnings = new HashSet<string>(StringComparer.Ordinal)
        {
            ZeroStock, NoKardex, NoPeriod, NoFacility, NoMovements, NoInventoryItem, TransactionsUnavailable,
            StocktakeFromFirstPurchase, StocktakeWithoutFee, ReceiptWithoutInvoice, ReceiptWithoutFee, InflowWithoutCost,
            ComputedStockNegative, StocktakeRebased, StocktakeFromBomCost, InflowWithoutBomCost, BomCostIncomplete, OwnStockAverageLine,
            OwnWalkUnavailable,
            // هشدار ناقصِ فقط-میانگین یک جزء BOM‌دار: زیر کالای گردش‌دار همان نویز میانگین اجزاست
            IncompleteAvgOnly, OwnWalkAvgIncomplete
        };

        /// <summary>هشدار پیمایش میانگین متحرک است؟ (شامل «n گردش بدون تاریخ…»)</summary>
        public static bool IsAverageWalkWarning(string warning)
            => AverageWalkWarnings.Contains(warning) ||
               (warning.Length > MovementsWithoutDateTail.Length && warning.EndsWith(MovementsWithoutDateTail, StringComparison.Ordinal));

        public static string MissingConversion(string from, string to) => $"تبدیل واحد {from} به {to} تعریف نشده (۱ فرض شد)";
    }
}
