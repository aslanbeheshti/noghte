namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>منوی یک برند (عنوان یکتا در همان برند). منوی غیرفعال در گزارش‌های گذشته می‌ماند ولی برای تخصیص انتخاب نمی‌شود.</summary>
    public class HifoMenu
    {
        public int Id { get; set; }

        public int BrandId { get; set; }

        public string Title { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;

        public int SortOrder { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public string UpdatedBy { get; set; } = string.Empty;
    }
}
