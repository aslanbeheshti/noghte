namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// همه‌ی تنظیمات قابل‌ویرایش اپ (جدول AppSettings). رمز ERP اینجا فقط به‌صورت رمزنگاری‌شده است.
    /// </summary>
    public class PricingSettings
    {
        public const string DefaultBaseUrl = "https://nsshemroon-api.snappkitchen.ir";
        public const string DefaultCompany = "نگین سلامت شمرون";

        // اتصال ERP
        public string ErpBaseUrl { get; set; } = DefaultBaseUrl;
        public string ErpApiVersion { get; set; } = "v1.0";
        public string ErpUsername { get; set; } = string.Empty;
        public string ErpPasswordEncrypted { get; set; } = string.Empty;

        /// <summary>اتصال به ERP از طریق پراکسی/VPN ویندوز (پیش‌فرض خاموش: مستقیم)</summary>
        public bool ErpUseSystemProxy { get; set; }

        // پارامترهای محاسبه
        /// <summary>
        /// «منبع قیمت»: app = محاسبه داخل اپ از اسناد خام ERP (فاکتورهای خرید تأییدشده و گردش قلم موجودی)،
        /// erp = آخرین قیمت خرید و کاردکس مالی خود ERP (روش فاز ۱).
        /// </summary>
        public string PriceSource { get; set; } = PriceSources.App;

        /// <summary>انبار مبنای میانگین متحرک</summary>
        public int? ReferenceFacilityId { get; set; }
        public string ReferenceFacilityTitle { get; set; } = string.Empty;

        /// <summary>null = خودکار (دوره‌ای که تاریخ مبنا در آن است)</summary>
        public int? PeriodId { get; set; }

        /// <summary>کدهای ProductType در ERP</summary>
        public string TypeRaw { get; set; } = "1";
        public string TypeSemi { get; set; } = "2";
        public string TypeFinal { get; set; } = "3";

        /// <summary>avg / max / first</summary>
        public string MultiVariantRule { get; set; } = MultiVariantRules.Average;

        // نمایش
        public string CompanyName { get; set; } = DefaultCompany;
        public string Currency { get; set; } = "ریال";

        // snapshot شبانه
        public bool NightlyEnabled { get; set; } = true;
        /// <summary>HH:mm به وقت تهران</summary>
        public string NightlyTime { get; set; } = "06:00";

        // فاکتور حواله‌های انتقال (بعد از snapshot شبانه)
        /// <summary>«صدور خودکار فاکتور حواله»</summary>
        public bool TransferAutoIssue { get; set; } = true;
        /// <summary>«روش قیمت فاکتور حواله»: avg / last</summary>
        public string TransferInvoiceMethod { get; set; } = "avg";
        /// <summary>
        /// «صدور خودکار از تاریخ»: شبانه فقط حواله‌های این روز به بعد را صادر می‌کند؛ null (پیش‌فرض) = بدون صدور خودکار.
        /// حواله‌های قبل‌تر از صفحه‌ی «حواله‌های انتقال» دستی صادر می‌شوند.
        /// </summary>
        public DateOnly? TransferAutoIssueFrom { get; set; }

        /// <summary>
        /// «درصد افزایش پیش‌فرض» قیمت اقلام فاکتور شعبه (۰ تا ۱۰۰۰): پیش‌فرض ورودی هر قلم در UI، و درصد صدور خودکار شبانه،
        /// «صدور همه» و هر قلمی که درصد جدا ندارد. فقط Admin و Finance می‌بینند.
        /// </summary>
        public decimal DefaultMarkupPct { get; set; }

        /// <summary>
        /// «انبار غذای پرسنلی»: انبار ERP که غذای پرسنلی از آن با حواله‌ی انتقال (purpose 7، تأییدشده) به انبار شعب می‌رود
        /// (پیش‌فرض ۴۵ «انبار تولید غذای ایرانی»). هر حواله‌ی آن به یک شعبه = یک فاکتور «غذای پرسنلی» جدا از فاکتور کالا.
        /// ۰ = خاموش.
        /// </summary>
        public int StaffMealFacilityId { get; set; } = DefaultStaffMealFacilityId;
        public string StaffMealFacilityTitle { get; set; } = DefaultStaffMealFacilityTitle;

        public const int DefaultStaffMealFacilityId = 45;
        public const string DefaultStaffMealFacilityTitle = "انبار تولید غذای ایرانی";

        /// <summary>فاکتور غذای پرسنلی فعال است (انبار تنظیم شده و همان انبار مرکزی نیست)</summary>
        public bool StaffMealActive => StaffMealFacilityId > 0 && StaffMealFacilityId != ReferenceFacilityId;

        /// <summary>
        /// «هدف حواله‌ی ملزومات مصرفی» در ERP = کد ۱۰ (تصمیم ۲۰۲۶-۱۰-۱۴: ثابت در کد، نه در تنظیمات):
        /// حواله‌ی تأییدشده‌ی «انبار غذای پرسنلی» با این هدف = غذای پرسنلی مصرف‌شده در مرکز → سند «برآورد ریالی مصرف پرسنلی مرکز».
        /// فقط‌خواندنی است تا در جدول AppSettings ذخیره نشود.
        /// </summary>
        public int CenterConsumptionPurpose => ErpIssuancePurposes.Consumables;
        public string CenterConsumptionPurposeTitle => ErpIssuancePurposes.ConsumablesTitle;

        /// <summary>برآورد مصرف پرسنلی مرکز فعال است (انبار غذای پرسنلی و هدف حواله تنظیم شده‌اند)</summary>
        public bool CenterConsumptionActive => StaffMealActive && CenterConsumptionPurpose > 0 && CenterConsumptionPurpose != ErpIssuancePurposes.Transfer;

        /// <summary>صدور خودکار شبانه‌ی حواله‌ها فعال است (کلید روشن و تاریخ شروع تنظیم شده)</summary>
        public bool TransferAutoIssueActive => TransferAutoIssue && TransferAutoIssueFrom != null;

        /// <summary>
        /// «کالاهای بی‌هزینه»: کد کالا یا کد PFA (جدا با ویرگول یا خط جدید؛ مثلاً آب شرب، یخ). موتور قیمت این کالاها را در همه‌ی روش‌ها
        /// (آخرین قیمت، میانگین، HIFO، قیمت ثابت مدل دوم) ۰ و کامل می‌گذارد. خالی (پیش‌فرض) = بدون اثر.
        /// </summary>
        public string ZeroCostCodes { get; set; } = string.Empty;

        /// <summary>
        /// «کالاهای حذف‌شده از BOM» (۲۰۲۶-۱۱-۲۳): کد کالا یا کد PFA (همان قالب و یکسان‌سازی <see cref="ZeroCostCodeList"/>).
        /// هر ردیف BOM با این کد در هر لایه کنار گذاشته می‌شود: موتور قیمت/HIFO/کاردکس، «محاسبه مصرف» شعبه، «انحراف مصرف روزانه»
        /// و نیازمندی/MRP شعبه. ذخیره‌نشده = پیش‌فرض ۱۰۱۲۰۰۱ (آب شرب)؛ "" = هیچ ردیفی حذف نمی‌شود. نتایج ذخیره‌شده‌ی قبلی بازنویسی نمی‌شوند.
        /// </summary>
        public string BomExcludedCodes { get; set; } = DefaultBomExcludedCodes;
        public const string DefaultBomExcludedCodes = "1012001";

        /// <summary>
        /// «گزارش وضعیت ERP» فاز ۲: حواله‌ی انتقال تأییدشده‌ی بدون رسید که بیش از این تعداد روز تقویمی از صدورش گذشته «دیرکرد» است
        /// (پیش‌فرض ۲؛ ۰ تا ۶۰). فقط محاسبه‌های بعدی را عوض می‌کند.
        /// </summary>
        public int ErpStatusLateTransferDays { get; set; } = DefaultErpStatusLateTransferDays;
        public const int DefaultErpStatusLateTransferDays = 2;
        public const int MaxErpStatusLateTransferDays = 60;

        /// <summary>
        /// «فلوهای گزارش وضعیت ERP» (فاز ۳؛ کلید AppSettings «ErpStatusFlows»، JSON): خطوط تولید و انبار هر فلو، خطوط آزمایشی،
        /// کانال‌های فروش و انبارهای «سایر». null یا مقدار خراب = پیش‌فرض‌ها (<see cref="ErpStatusFlowConfig.Defaults"/>).
        /// </summary>
        public ErpStatusFlowConfig? ErpStatusFlows { get; set; }

        /// <summary>تعریف فلوهای مؤثر (تنظیم یا پیش‌فرض)</summary>
        public ErpStatusFlowConfig ErpStatusFlowsOrDefault => ErpStatusFlows ?? ErpStatusFlowConfig.Defaults();

        // اجزای هزینه — فاز ۱ همه غیرفعال (مقدار ۰ و در UI «غیرفعال»)
        public bool WasteEnabled { get; set; }
        public decimal WastePercent { get; set; }
        public bool OverheadEnabled { get; set; }
        public decimal OverheadAmount { get; set; }
        public bool LaborEnabled { get; set; }
        public decimal LaborAmount { get; set; }

        public bool IsErpConfigured =>
            !string.IsNullOrWhiteSpace(ErpBaseUrl) &&
            !string.IsNullOrWhiteSpace(ErpUsername) &&
            !string.IsNullOrWhiteSpace(ErpPasswordEncrypted);

        public TimeOnly NightlyTimeOfDay =>
            TimeOnly.TryParseExact(NightlyTime, "HH:mm", out var t) ? t : new TimeOnly(6, 0);
    }

    /// <summary>فهرست کدهای «کالاهای بی‌هزینه»: جداسازی، یکسان‌سازی ارقام فارسی/عربی و trim.</summary>
    public static class ZeroCostCodeList
    {
        public const int MaxCodes = 200;
        public const int MaxCodeLength = 50;
        /// <summary>سقف طول ?codes= در api/settings/zero-cost-items (۲۰۰ × ۵۰ + جداکننده‌ها)</summary>
        public const int MaxQueryLength = MaxCodes * (MaxCodeLength + 1);

        /// <summary>جداکننده‌ها (همان فهرست zcSplit در app.js)؛ کد فاصله ندارد</summary>
        private static readonly char[] Separators = { ',', '،', ';', '؛', '\n', '\r', '\t', ' ', ' ', '‌' };

        /// <summary>کد trim‌شده با ارقام لاتین (۰-۹ فارسی و ٠-٩ عربی → 0-9) و حروف بزرگ (مقایسه‌ی بدون حساسیت به حروف).</summary>
        public static string Normalize(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return string.Empty;
            var sb = new System.Text.StringBuilder(code.Length);
            foreach (var ch in code.Trim())
            {
                sb.Append(ch switch
                {
                    >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                    >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                    _ => char.ToUpperInvariant(ch)
                });
            }
            return sb.ToString();
        }

        /// <summary>کدهای یکتا (به ترتیب ورود)، بدون خالی.</summary>
        public static List<string> Parse(string? raw)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return list;
            foreach (var part in raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                var c = Normalize(part);
                if (c.Length > 0 && !list.Contains(c, StringComparer.Ordinal)) list.Add(c);
            }
            return list;
        }

        public static string Join(IEnumerable<string> codes) => string.Join(",", codes);

        /// <summary>مجموعه برای موتور؛ فهرست خالی = null (خاموش، خروجی بدون تغییر).</summary>
        public static HashSet<string>? ToSet(string? raw)
        {
            var list = Parse(raw);
            return list.Count == 0 ? null : new HashSet<string>(list, StringComparer.Ordinal);
        }

        /// <summary>کد (کالا یا PFA) پس از یکسان‌سازی در مجموعه هست؟ مجموعه‌ی null/خالی یا کد خالی = خیر.</summary>
        public static bool Contains(IReadOnlySet<string>? set, string? code)
        {
            if (set == null || set.Count == 0) return false;
            var c = Normalize(code);
            return c.Length > 0 && set.Contains(c);
        }
    }

    public static class PriceSources
    {
        public const string App = "app";
        public const string Erp = "erp";

        public static bool IsValid(string? v) => v is App or Erp;

        public static string Label(string? v) => v == Erp ? "ERP" : "محاسبه داخل اپ";
    }

    public static class MultiVariantRules
    {
        public const string Average = "avg";
        public const string Max = "max";
        public const string First = "first";

        public static bool IsValid(string? v) => v is Average or Max or First;
    }
}
