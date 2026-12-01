namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// فاکتور ارسال کالا از آشپزخانه‌ی مرکزی به شعبه، به بهای تمام‌شده. بعد از ذخیره تغییرناپذیر است:
    /// اصلاح = ابطال و صدور فاکتور جدید (شماره‌ی فاکتور باطل‌شده حفظ می‌شود). هیچ‌وقت حذف نمی‌شود و به ERP نوشته نمی‌شود.
    /// مبالغ به ریال‌اند. بهای واحد هر قلم موقع ذخیره از PriceSnapshotItem کپی می‌شود.
    /// </summary>
    public class Invoice
    {
        public int Id { get; set; }

        /// <summary>yyMMdd-NNN (تاریخ صدور شمسی) — یکتا، روی سرور</summary>
        public string Number { get; set; } = string.Empty;

        /// <summary>تاریخ صدور (تهران)</summary>
        public DateOnly IssueDate { get; set; }

        /// <summary>تاریخ ارسال (تهران)</summary>
        public DateOnly SendDate { get; set; }

        /// <summary>شعبه‌ی گیرنده؛ null فقط برای «برآورد ریالی مصرف پرسنلی مرکز» (Kind = center_consumption، گیرنده «مرکز»)</summary>
        public int? BranchId { get; set; }

        /// <summary>عنوان شعبه در لحظه‌ی صدور («مرکز» برای برآورد مصرف مرکز)</summary>
        public string BranchTitle { get; set; } = string.Empty;

        /// <summary>
        /// snapshot قیمتی که بهای واحد از آن برداشته شد (بدون کلید خارجی: ذخیره‌ی دوباره‌ی همان روز snapshot را جایگزین می‌کند،
        /// ولی قیمت‌های کپی‌شده روی اقلام تغییر نمی‌کنند).
        /// </summary>
        public int PriceSnapshotId { get; set; }

        /// <summary>روز مبنای قیمت</summary>
        public DateOnly PriceDate { get; set; }

        /// <summary>last / avg</summary>
        public string Method { get; set; } = InvoiceMethods.Last;

        public string Note { get; set; } = string.Empty;

        /// <summary>جمع کل (ریال) = Σ بهای کل اقلام</summary>
        public decimal Total { get; set; }

        /// <summary>Active / Cancelled</summary>
        public string Status { get; set; } = InvoiceStatuses.Active;

        public string CreatedBy { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string? CancelledBy { get; set; }
        public DateTime? CancelledAt { get; set; }
        public string? CancelReason { get; set; }

        /// <summary>manual = فاکتور دستی، transfer = صادرشده از حواله‌ی انتقال ERP</summary>
        public string Source { get; set; } = InvoiceSources.Manual;

        /// <summary>
        /// نوع سند: goods = کالا (از انبار مرکزی، یا دستی؛ همه‌ی فاکتورهای قبلی)،
        /// staff_meal = غذای پرسنلی (حواله‌ی انتقال از «انبار غذای پرسنلی» به شعبه، یا دستی؛ شماره SM-…)،
        /// center_consumption = برآورد ریالی مصرف پرسنلی مرکز (حواله‌ی «ملزومات مصرفی» همان انبار؛ بدون شعبه؛ شماره CC-…)
        /// </summary>
        public string Kind { get; set; } = InvoiceKinds.Goods;

        /// <summary>
        /// شناسه‌ی حواله‌ی انتقال ERP (فقط فاکتور حواله). ایندکس یکتای فیلترشده روی فاکتورهای فعال:
        /// هر حواله حداکثر یک فاکتور فعال دارد؛ بعد از ابطال دوباره قابل صدور است.
        /// </summary>
        public int? ErpIssuanceId { get; set; }

        /// <summary>انبار مبدأ حواله در ERP (انبار مرکزیِ زمان صدور)؛ تغییر وضعیت ERP فقط برای فاکتورهای همان انبار بررسی می‌شود</summary>
        public int? ErpSourceFacilityId { get; set; }

        /// <summary>شماره‌ی حواله در ERP (مثل 1405-01-02-0000003)</summary>
        public string? ErpReferenceNo { get; set; }

        /// <summary>هشدار قیمت (مثلاً قیمت روز حواله ذخیره نشده بود و از روز قبل‌تر استفاده شد)</summary>
        public string? PriceWarning { get; set; }

        /// <summary>
        /// وضعیت حواله در ERP بعد از صدور تغییر کرده (رد/ابطال/حذف): متن وضعیت فعلی ERP؛ null = بدون تغییر.
        /// فقط علامت است؛ فاکتور خودکار باطل نمی‌شود.
        /// </summary>
        public string? ErpStatusDrift { get; set; }

        public List<InvoiceLine> Lines { get; set; } = new();
    }

    public static class InvoiceStatuses
    {
        public const string Active = "Active";
        public const string Cancelled = "Cancelled";
    }

    public static class InvoiceSources
    {
        /// <summary>«دستی»</summary>
        public const string Manual = "manual";

        /// <summary>«حواله»</summary>
        public const string Transfer = "transfer";

        public static string Label(string? s) => s == Transfer ? "حواله" : "دستی";
    }

    public static class InvoiceKinds
    {
        /// <summary>«کالا»</summary>
        public const string Goods = "goods";

        /// <summary>«غذای پرسنلی» (فاکتور شعبه)</summary>
        public const string StaffMeal = "staff_meal";

        /// <summary>«مصرف مرکز»: برآورد ریالی مصرف پرسنلی مرکز — فاکتور شعبه نیست؛ بدون شعبه، گیرنده «مرکز»، بدون ٪ افزایش</summary>
        public const string CenterConsumption = "center_consumption";

        /// <summary>گیرنده‌ی برآورد مصرف مرکز (BranchTitle)</summary>
        public const string CenterTitle = "مرکز";

        public static bool IsValid(string? k) => k is Goods or StaffMeal or CenterConsumption;

        /// <summary>فاکتور شعبه (کالا یا غذای پرسنلی) — نه برآورد مصرف مرکز</summary>
        public static bool IsBranchInvoice(string? k) => k != CenterConsumption;

        public static string Label(string? k) => k switch
        {
            StaffMeal => "غذای پرسنلی",
            CenterConsumption => "مصرف مرکز",
            _ => "کالا"
        };

        /// <summary>
        /// پیشوند شماره (ASCII؛ شمارنده‌ی روزانه‌ی جدا برای هر نوع): کالا yyMMdd-NNN (مثل قبل)،
        /// غذای پرسنلی SM-yyMMdd-NNN، مصرف مرکز CC-yyMMdd-NNN.
        /// </summary>
        public static string NumberPrefix(string? k) => k switch
        {
            StaffMeal => "SM-",
            CenterConsumption => "CC-",
            _ => ""
        };

        /// <summary>عنوان سند (چاپ A5 و اکسل همان سند)؛ هم‌سو با kindTitle در app.js</summary>
        public static string Title(string? k) => k switch
        {
            StaffMeal => "فاکتور غذای پرسنلی ارسالی به شعبه",
            CenterConsumption => "برآورد ریالی مصرف پرسنلی مرکز",
            _ => "فاکتور ارسال کالا به شعبه"
        };
    }

    public static class InvoiceMethods
    {
        /// <summary>آخرین قیمت خرید</summary>
        public const string Last = "last";

        /// <summary>میانگین متحرک</summary>
        public const string Avg = "avg";

        public static bool IsValid(string? m) => m is Last or Avg;

        public static string Label(string? m) => m == Avg ? "میانگین متحرک" : "آخرین قیمت خرید";

        /// <summary>قاعده‌ی پرچم ناقص هر روش: «last» = IncompleteLast، هر روش دیگر = IncompleteAvg (فاکتور و داشبورد)</summary>
        public static bool UsesLastFlag(string? m) => m == Last;

        /// <summary>پرچم ناقصِ همان روش (UsesLastFlag)</summary>
        public static bool IncompleteFlag(string? m, bool incompleteLast, bool incompleteAvg) => UsesLastFlag(m) ? incompleteLast : incompleteAvg;
    }
}
