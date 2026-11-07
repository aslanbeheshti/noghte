namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// شعبه‌ی گیرنده‌ی فاکتور: یا یک انبار ERP که Admin انتخاب کرده (ErpFacilityId پر)، یا شعبه‌ی دستی.
    /// حذف = غیرفعال‌سازی؛ فاکتورهای قبلی عنوان شعبه را جدا نگه می‌دارند.
    /// </summary>
    public class Branch
    {
        public int Id { get; set; }

        public string Title { get; set; } = string.Empty;

        /// <summary>شناسه‌ی انبار ERP؛ null = شعبه‌ی دستی</summary>
        public int? ErpFacilityId { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
