namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// «قیمت دستی» یک کالا (PFA): بهای واحد پایه (ریال به ازای واحد پایه‌ی کالا، همان واحد قیمت snapshot) از تاریخ اجرا به بعد.
    /// در همه‌ی فاکتورهای بعدی (حواله‌ی کالا، SM-، CC-، دستی، صدور خودکار شبانه) بر قیمت snapshot مقدم است.
    /// تغییر = ردیف جدید (سابقه حفظ می‌شود)؛ حذف = غیرفعال‌سازی با نام و زمان (هرگز حذف فیزیکی نمی‌شود).
    /// هرگز وارد PricingEngine، snapshotها، کاردکس یا BOM نمی‌شود و به ERP نوشته نمی‌شود.
    /// </summary>
    public class ManualItemPrice
    {
        public int Id { get; set; }

        public int PfaId { get; set; }

        /// <summary>کد کالا در لحظه‌ی ثبت (برای کالای بیرون از snapshot در فاکتور دستی)</summary>
        public string Code { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        /// <summary>واحد پایه‌ی کالا (واحد قیمت)</summary>
        public string Unit { get; set; } = string.Empty;

        /// <summary>بهای واحد پایه (ریال)، پیش از ٪ افزایش</summary>
        public decimal UnitPrice { get; set; }

        /// <summary>از این روز (تهران) به بعد اعمال می‌شود</summary>
        public DateOnly EffectiveFrom { get; set; }

        public bool IsActive { get; set; } = true;

        public string? Note { get; set; }

        public string CreatedBy { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string? DeactivatedBy { get; set; }
        public DateTime? DeactivatedAt { get; set; }
    }

    /// <summary>منبع بهای پایه‌ی یک قلم فاکتور (InvoiceLine.PriceSource).</summary>
    public static class InvoicePriceSources
    {
        /// <summary>قیمت ذخیره‌شده‌ی روز (snapshot)؛ اقلام قدیمی null دارند که همین معنا را دارد</summary>
        public const string Snapshot = "snapshot";

        /// <summary>«قیمت دستی» ذخیره‌شده برای کالا (ManualItemPrice)</summary>
        public const string ManualItem = "manual_item";

        /// <summary>«قیمت دستی» فقط برای همین فاکتور</summary>
        public const string ManualLine = "manual_line";

        public static bool IsManual(string? s) => s is ManualItem or ManualLine;

        public static string Label(string? s) => s switch
        {
            ManualItem => "قیمت دستی (کالا)",
            ManualLine => "قیمت دستی (این فاکتور)",
            _ => "قیمت روز"
        };
    }
}
