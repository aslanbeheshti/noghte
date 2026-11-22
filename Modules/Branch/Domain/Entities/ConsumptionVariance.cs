namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// «انحراف مصرف روزانه» (افزوده‌ی ۲۰۲۶-۱۱-۲۲، فاز ۱): وضعیت یک روزِ یک شعبه.
    /// یکتا روی (FacilityId, Date). ردیف با اولین مرحله (دریافت فروش، ثبت حواله‌ی فروش یا محاسبه) ساخته می‌شود.
    /// - حواله‌ی فروش (purpose 9، از انبار شعبه): فقط یکی برای هر روز؛ قبل از POST وضعیت Pending می‌گیرد (به‌روزرسانی شرطی)،
    ///   تایم‌اوت = Unknown (تلاش دوباره بسته تا «بررسی» شود)، بعد از POST موفق و پیش از تأیید = Posted، بعد از تأیید = Issued.
    ///   بعد از Issued، مقادیر فروش همان روز به SalesLinesJson (همان چیزی که ثبت شد) قفل است.
    /// - Status Open/Closed: بعد از «بستن روز» snapshot (ConsumptionVarianceLines) یخ می‌زند و محاسبه‌ی دوباره رد می‌شود.
    /// </summary>
    public class ConsumptionVarianceDay
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        /// <summary>روز (میلادی؛ تاریخ تهران)</summary>
        public DateOnly Date { get; set; }

        public ConsumptionVarianceDayStatus Status { get; set; } = ConsumptionVarianceDayStatus.Open;

        // ---- حواله‌ی فروش ----

        public SalesIssuanceStatus SalesIssuanceStatus { get; set; } = SalesIssuanceStatus.None;

        /// <summary>شناسه‌ی حواله در ERP (برای تأیید و کنار گذاشتن از «حواله‌های خروج»)</summary>
        public int? SalesIssuanceErpId { get; set; }

        /// <summary>شماره‌ی سند حواله در ERP</summary>
        public string? SalesIssuanceReferenceNo { get; set; }

        /// <summary>هش ردیف‌های حواله (کالا|واحد|مقدار مرتب‌شده) لحظه‌ی ثبت؛ برای تشخیص نمای کهنه</summary>
        public string? SalesLinesHash { get; set; }

        /// <summary>ردیف‌های حواله‌ی فروش به JSON (همان چیزی که به ERP فرستاده شد؛ بعد از Issued قفل)</summary>
        public string? SalesLinesJson { get; set; }

        public DateTime? SalesIssuanceAt { get; set; }

        public int? SalesIssuanceByUserId { get; set; }

        /// <summary>آخرین زمان تغییر وضعیت حواله (برای Pending کهنه)</summary>
        public DateTime? SalesIssuanceUpdatedAt { get; set; }

        // ---- فروش سپیدز ----

        public DateTime? SalesFetchedAt { get; set; }

        public string? SalesFetchedBy { get; set; }

        // ---- محاسبه ----

        public DateTime? ComputedAt { get; set; }

        public int? ComputedByUserId { get; set; }

        public string? ComputedBy { get; set; }

        /// <summary>شمارش تأییدشده‌ی همان روز لحظه‌ی محاسبه وجود داشت</summary>
        public bool CountedExists { get; set; }

        /// <summary>هشدارهای آخرین محاسبه / پیش‌نمایش (JSON آرایه‌ی رشته)</summary>
        public string? WarningsJson { get; set; }

        /// <summary>وضعیت حواله‌ی فروش لحظه‌ی آخرین محاسبه (بستن روز اگر عوض شده باشد ۴۰۹ recompute_needed)</summary>
        public SalesIssuanceStatus? ComputedSalesStatus { get; set; }

        /// <summary>تعداد ردیف‌های شمارش تأییدشده لحظه‌ی آخرین محاسبه</summary>
        public int ComputedCountRows { get; set; }

        /// <summary>آخرین UpdatedAt ردیف‌های شمارش تأییدشده لحظه‌ی آخرین محاسبه</summary>
        public DateTime? ComputedCountUpdatedAt { get; set; }

        /// <summary>کالاهای فروخته‌شده‌ای که در حواله‌ی فروش نیامدند (JSON، لحظه‌ی ثبت حواله؛ برای اکسل)</summary>
        public string? SkippedJson { get; set; }

        public DateTime? ClosedAt { get; set; }

        public int? ClosedByUserId { get; set; }

        public string? ClosedBy { get; set; }

        /// <summary>آخرین «بازگشایی» ادمین کل (Closed → Open؛ حواله دست نمی‌خورد)</summary>
        public DateTime? ReopenedAt { get; set; }

        public int? ReopenedByUserId { get; set; }

        public string? ReopenedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public List<ConsumptionVarianceLine> Lines { get; set; } = new();
    }

    /// <summary>یک کالا در snapshot انحراف یک روز (مقادیر به واحد انبار کالا).</summary>
    public class ConsumptionVarianceLine
    {
        public int Id { get; set; }

        public int ConsumptionVarianceDayId { get; set; }

        /// <summary>productFeatureApplicabilityId</summary>
        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public string UnitTitle { get; set; } = string.Empty;

        /// <summary>موجودی ابتدای روز (موجودی ERP در ساعت ۰ همان روز)</summary>
        public decimal OpeningQty { get; set; }

        /// <summary>رسیدهای تأییدشده‌ی همان روز</summary>
        public decimal ReceiptsQty { get; set; }

        /// <summary>حواله‌های خروج تأییدشده‌ی همان روز (همه‌ی دلیل‌ها جز حواله‌ی فروش همین ماژول)</summary>
        public decimal IssuancesQty { get; set; }

        /// <summary>تفکیک حواله‌های خروج به دلیل (JSON {purpose: qty})</summary>
        public string? IssuancesByPurposeJson { get; set; }

        /// <summary>حواله‌ی فروش ثبت‌شده</summary>
        public decimal SalesQty { get; set; }

        /// <summary>موجودی پایان روز (محاسبه) = ابتدا + رسید − حواله − فروش؛ null = رسید/حواله با واحدی بدون تبدیل (عدد غلط نشان داده نمی‌شود)</summary>
        public decimal? ComputedClosingQty { get; set; }

        /// <summary>ردیف رسید/حواله‌ای با واحد غیر انبار و بدون ضریب تبدیل داشت (پایان روز و انحراف خالی)</summary>
        public bool HasUnconvertedUnits { get; set; }

        /// <summary>موجودی شمارش‌شده‌ی تأییدشده؛ null = شمارش نشده</summary>
        public decimal? CountedQty { get; set; }

        /// <summary>انحراف = شمارش − محاسبه؛ null بدون شمارش</summary>
        public decimal? VarianceQty { get; set; }

        /// <summary>فی واحد انبار (آخرین HIFO ذخیره‌شده)؛ null = نامعلوم</summary>
        public decimal? UnitPrice { get; set; }

        /// <summary>مبلغ انحراف (ریال)؛ null بدون فی یا بدون شمارش</summary>
        public decimal? VarianceAmount { get; set; }
    }

    public enum ConsumptionVarianceDayStatus
    {
        Open = 1,
        Closed = 2
    }

    public enum SalesIssuanceStatus
    {
        /// <summary>هنوز ثبت نشده</summary>
        None = 0,

        /// <summary>POST به ERP در جریان است</summary>
        Pending = 1,

        /// <summary>تایم‌اوت/پاسخ نامعلوم: باید «بررسی» شود؛ ثبت دوباره بسته</summary>
        Unknown = 2,

        /// <summary>حواله ساخته شد (موقت) ولی هنوز تأیید نهایی نشده؛ فقط «تأیید» دوباره مجاز است</summary>
        Posted = 3,

        /// <summary>حواله ثبت و تأیید نهایی شد</summary>
        Issued = 4
    }
}
