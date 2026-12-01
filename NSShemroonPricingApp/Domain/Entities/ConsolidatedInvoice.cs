namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// «فاکتور تجمیعی»: سند جدا که فاکتورهای فعال یک شعبه و یک نوع (کالا / غذای پرسنلی) را در یک روز یا یک هفته‌ی شمسی
    /// (شنبه تا جمعه) در یک فاکتور جمع می‌کند. ردیفی از Invoices نیست؛ فاکتورهای مبدأ فعال و بدون تغییر می‌مانند و
    /// گزارش‌ها و داشبوردها فقط Invoices را می‌خوانند (هیچ عددی دوبار شمرده نمی‌شود).
    /// سرفاکتور و اقلام هنگام صدور ثابت می‌شوند (snapshot)؛ ابطال بعدی فاکتور مبدأ فقط هشدار می‌دهد.
    /// </summary>
    public class ConsolidatedInvoice
    {
        public int Id { get; set; }

        /// <summary>TJ-yyMMdd-NNN (تاریخ شمسی صدور) — یکتا</summary>
        public string Number { get; set; } = string.Empty;

        /// <summary>تاریخ صدور (تهران)</summary>
        public DateOnly IssueDate { get; set; }

        public int BranchId { get; set; }

        /// <summary>عنوان شعبه در لحظه‌ی صدور</summary>
        public string BranchTitle { get; set; } = string.Empty;

        /// <summary>goods / staff_meal (InvoiceKinds)</summary>
        public string Kind { get; set; } = InvoiceKinds.Goods;

        /// <summary>day / week / month (ConsolidatedPeriodTypes)</summary>
        public string PeriodType { get; set; } = ConsolidatedPeriodTypes.Day;

        /// <summary>اول بازه (روز، یا شنبه‌ی هفته)</summary>
        public DateOnly PeriodFrom { get; set; }

        /// <summary>آخر بازه (همان روز، یا جمعه‌ی هفته)</summary>
        public DateOnly PeriodTo { get; set; }

        /// <summary>جمع کل (ریال) = Σ بهای کل اقلام = Σ جمع فاکتورهای مبدأ در لحظه‌ی صدور</summary>
        public decimal Total { get; set; }

        /// <summary>تعداد فاکتورهای مبدأ</summary>
        public int InvoiceCount { get; set; }

        /// <summary>Active / Cancelled (InvoiceStatuses)</summary>
        public string Status { get; set; } = InvoiceStatuses.Active;

        public string CreatedBy { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string? CancelledBy { get; set; }
        public DateTime? CancelledAt { get; set; }
        public string? CancelReason { get; set; }

        public List<ConsolidatedInvoiceLine> Lines { get; set; } = new();
        public List<ConsolidatedInvoiceMember> Members { get; set; } = new();
    }

    /// <summary>
    /// یک قلم فاکتور تجمیعی: اقلام فاکتورهای مبدأ با همان PfaId + واحد + بهای واحد در یک ردیف (Qty و LineTotal جمع می‌شوند).
    /// </summary>
    public class ConsolidatedInvoiceLine
    {
        public int Id { get; set; }
        public int ConsolidatedInvoiceId { get; set; }

        /// <summary>شماره‌ی ردیف (از ۱)</summary>
        public int RowNo { get; set; }

        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;

        /// <summary>raw / semi / final</summary>
        public string Kind { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        /// <summary>جمع مقدار</summary>
        public decimal Qty { get; set; }

        /// <summary>بهای واحد نهایی (ریال) — کلید ادغام</summary>
        public decimal UnitPrice { get; set; }

        /// <summary>جمع بهای کل اقلام مبدأ (ریال)</summary>
        public decimal LineTotal { get; set; }

        /// <summary>بهای واحد پایه‌ی اقلام مبدأ (داخلی: Admin/Finance)؛ null = اقلام ادغام‌شده بهای پایه‌ی یکسان نداشتند</summary>
        public decimal? BaseUnitPrice { get; set; }

        /// <summary>٪ افزایش اقلام مبدأ (داخلی: Admin/Finance)؛ null = یکسان نبود</summary>
        public decimal? MarkupPct { get; set; }
    }

    /// <summary>
    /// فاکتور مبدأ یک فاکتور تجمیعی. IsActive هم‌گام با وضعیت سرفاکتور است و ایندکس یکتای فیلترشده‌ی
    /// IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active نمی‌گذارد یک فاکتور در دو فاکتور تجمیعیِ فعالِ هم‌نوع باشد:
    /// یک فاکتور هم‌زمان می‌تواند در یک روزانه، یک هفتگی و یک ماهانه‌ی فعال باشد (هر کدام مستقیم از فاکتورهای مبدأ).
    /// شماره، تاریخ ارسال و جمع فاکتور مبدأ در لحظه‌ی صدور کپی می‌شوند.
    /// </summary>
    public class ConsolidatedInvoiceMember
    {
        public int Id { get; set; }
        public int ConsolidatedInvoiceId { get; set; }
        public int InvoiceId { get; set; }

        public string InvoiceNumber { get; set; } = string.Empty;
        public DateOnly SendDate { get; set; }
        public decimal InvoiceTotal { get; set; }
        public string? ErpReferenceNo { get; set; }

        /// <summary>true تا وقتی فاکتور تجمیعی فعال است؛ با ابطال آن false می‌شود (فاکتور آزاد می‌شود)</summary>
        public bool IsActive { get; set; } = true;

        /// <summary>day / week / month — همان PeriodType سرفاکتور (کلید ایندکس یکتای «یک تجمیعی فعال در هر نوع دوره»)</summary>
        public string PeriodType { get; set; } = ConsolidatedPeriodTypes.Day;
    }

    public static class ConsolidatedPeriodTypes
    {
        /// <summary>«روزانه»</summary>
        public const string Day = "day";

        /// <summary>«هفتگی» (شنبه تا جمعه‌ی شمسی)</summary>
        public const string Week = "week";

        /// <summary>«ماهانه» (اول تا آخر ماه شمسی)</summary>
        public const string Month = "month";

        public static bool IsValid(string? p) => p is Day or Week or Month;

        public static string Label(string? p) => p == Week ? "هفتگی" : p == Month ? "ماهانه" : "روزانه";
    }
}
