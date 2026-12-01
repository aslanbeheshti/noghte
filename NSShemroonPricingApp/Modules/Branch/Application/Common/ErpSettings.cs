namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// تنظیمات اتصال ماژول شعبه به ERP: نسخه/زبان از بخش مشترک "ErpSettings"، آدرس از "Branch:ErpBaseUrl"
    /// (پیش‌فرض nsshemroon-api). یوزرنیم/رمز ERP برای هر کاربر در پروفایل شعبه‌ی خودش است.
    /// </summary>
    public class ErpSettings
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiVersion { get; set; } = "v1.0";
        public string AcceptLanguage { get; set; } = "fa";
        public int TokenCacheMinutes { get; set; } = 20;
    }
}