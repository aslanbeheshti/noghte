namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// فروش یک روز (تهران) یک شعبه‌ی سپیدز، از گزارش «مقایسه فروش شعب» سپیدز (SaleReview/BranchSaleComparison).
    /// فقط خوانده و ذخیره می‌شود؛ هیچ‌وقت به سپیدز یا ERP نوشته نمی‌شود. مبالغ به ریال.
    /// یکتا روی (SaleDate, SepidzBranchId): دریافت دوباره‌ی همان روز ردیف را به‌روز می‌کند (upsert).
    /// </summary>
    public class SepidzDailySale
    {
        public int Id { get; set; }

        /// <summary>روز فروش (تقویم تهران)</summary>
        public DateOnly SaleDate { get; set; }

        public int SepidzBranchId { get; set; }

        /// <summary>عنوان شعبه در سپیدز در لحظه‌ی دریافت</summary>
        public string SepidzBranchTitle { get; set; } = string.Empty;

        /// <summary>
        /// شعبه‌ی اپ (dbo.Branches.Id = شعبه‌ی ERP با ErpFacilityId) طبق جدول نگاشت سپیدز؛ null = نگاشت نشده یا «نادیده».
        /// با ذخیره‌ی نگاشت، ردیف‌های قبلی همان شعبه‌ی سپیدز هم به‌روز می‌شوند.
        /// </summary>
        public int? BranchId { get; set; }

        /// <summary>جمع قابل پرداخت</summary>
        public decimal PayableTotal { get; set; }

        /// <summary>مالیات</summary>
        public decimal TotalTax { get; set; }

        /// <summary>کرایه (هزینه‌ی ارسال)</summary>
        public decimal TotalShippingCost { get; set; }

        public decimal TotalDiscount { get; set; }

        /// <summary>فروش اعتباری/سازمانی (بدهکاری) — بخشی از جمع قابل پرداخت</summary>
        public decimal TotalDebit { get; set; }

        public int InvoiceCount { get; set; }

        /// <summary>
        /// فروش خالص = جمع قابل پرداخت − مالیات − کرایه (تصمیم ۲۰۲۶-۱۰-۱۴). ستون محاسبه‌شده‌ی دیتابیس (persisted)؛
        /// در کد فقط خوانده می‌شود (فرمول یکسان: <see cref="Net"/>).
        /// </summary>
        public decimal NetSales { get; set; }

        public DateTime FetchedAt { get; set; } = DateTime.UtcNow;

        public string FetchedBy { get; set; } = string.Empty;

        /// <summary>فرمول فروش خالص (همان ستون محاسبه‌شده‌ی دیتابیس)</summary>
        public static decimal Net(decimal payableTotal, decimal totalTax, decimal totalShippingCost)
            => payableTotal - totalTax - totalShippingCost;

        public const string NetSalesSql = "[PayableTotal] - [TotalTax] - [TotalShippingCost]";
    }

    /// <summary>
    /// نگاشت شعبه‌ی سپیدز → شعبه‌ی اپ (شعبه‌ی ERP) یا «نادیده». پیشنهاد خودکار با تطبیق نام نرمال‌شده یا نام مستعار شناخته‌شده؛
    /// Admin در تنظیمات ویرایش می‌کند.
    /// </summary>
    public class SepidzBranchMap
    {
        /// <summary>شناسه‌ی شعبه در سپیدز (کلید)</summary>
        public int SepidzBranchId { get; set; }

        public string SepidzTitle { get; set; } = string.Empty;

        /// <summary>dbo.Branches.Id؛ null = نگاشت نشده</summary>
        public int? BranchId { get; set; }

        /// <summary>«نادیده»: فروش این شعبه در مقایسه نمی‌آید</summary>
        public bool Ignored { get; set; }

        /// <summary>alias / auto / manual / none</summary>
        public string Source { get; set; } = SepidzMapSources.None;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public string UpdatedBy { get; set; } = string.Empty;
    }

    public static class SepidzMapSources
    {
        /// <summary>نام مستعار شناخته‌شده (مثل «قائم» → تجریش، تأیید انسان ۲۰۲۶-۱۰-۱۴)</summary>
        public const string Alias = "alias";
        /// <summary>تطبیق خودکار نام</summary>
        public const string Auto = "auto";
        /// <summary>ویرایش Admin</summary>
        public const string Manual = "manual";
        /// <summary>پیشنهادی پیدا نشد</summary>
        public const string None = "none";

        public static string Label(string? s) => s switch
        {
            Alias => "نام مستعار",
            Auto => "پیشنهاد خودکار",
            Manual => "دستی",
            _ => "بدون پیشنهاد"
        };
    }
}
