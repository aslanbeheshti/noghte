namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// تنظیمات اپ به‌صورت کلید/مقدار (اتصال ERP، انبار مبنا، دوره، کدهای نوع کالا، ساعت شبانه، اجزای هزینه).
    /// رمز ERP رمزنگاری‌شده (AES) ذخیره می‌شود.
    /// </summary>
    public class AppSetting
    {
        public string Key { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public string UpdatedBy { get; set; } = string.Empty;
    }
}
