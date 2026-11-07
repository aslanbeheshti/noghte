namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// یک اجرای ذخیره‌شده‌ی ماژول «بهای تمام‌شده HIFO» برای یک روز (تاریخ تهران). برای هر RunDate فقط یک اجرا؛
    /// ذخیره‌ی دوباره‌ی همان روز کل اجرای قبلی را در یک تراکنش جایگزین می‌کند.
    /// جدا از snapshotهای قیمت‌گذاری روز (PriceSnapshot) و هرگز در فاکتورها استفاده نمی‌شود.
    /// </summary>
    public class HifoRun
    {
        public int Id { get; set; }

        /// <summary>تاریخ مبنا (تهران) — یکتا</summary>
        public DateOnly RunDate { get; set; }

        public int? PeriodId { get; set; }
        public string PeriodTitle { get; set; } = string.Empty;

        /// <summary>انبار مبنای میانگین متحرک در زمان محاسبه</summary>
        public int? FacilityId { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;

        /// <summary>قاعده‌ی چند واریانت در زمان محاسبه (avg/max/first)</summary>
        public string MultiVariantRule { get; set; } = string.Empty;

        /// <summary>هشدارهای کلی اجرا، هر هشدار در یک خط</summary>
        public string RunWarnings { get; set; } = string.Empty;

        public string SavedBy { get; set; } = string.Empty;

        public DateTime SavedAt { get; set; } = DateTime.UtcNow;

        public List<HifoRunItem> Items { get; set; } = new();
    }
}
