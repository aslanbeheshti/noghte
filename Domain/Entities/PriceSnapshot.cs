namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// قیمت‌های ذخیره‌شده‌ی یک روز (تاریخ تهران). برای هر PriceDate فقط یک snapshot وجود دارد؛
    /// ذخیره‌ی دوباره‌ی همان روز (با تأیید کاربر) کل snapshot قبلی را در یک تراکنش جایگزین می‌کند.
    /// </summary>
    public class PriceSnapshot
    {
        public int Id { get; set; }

        /// <summary>تاریخ مبنا (تهران) — یکتا</summary>
        public DateOnly PriceDate { get; set; }

        public int? PeriodId { get; set; }
        public string PeriodTitle { get; set; } = string.Empty;

        /// <summary>انبار مبنای میانگین متحرک</summary>
        public int? FacilityId { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;

        /// <summary>قاعده‌ی چند واریانت در زمان محاسبه (avg/max/first)</summary>
        public string MultiVariantRule { get; set; } = string.Empty;

        /// <summary>Manual یا Nightly</summary>
        public string Source { get; set; } = SnapshotSources.Manual;

        public string CreatedBy { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public List<PriceSnapshotItem> Items { get; set; } = new();
    }

    public static class SnapshotSources
    {
        public const string Manual = "Manual";
        public const string Nightly = "Nightly";
    }
}
