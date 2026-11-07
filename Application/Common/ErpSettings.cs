namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// تنظیمات ثابت ارتباط با ERP از appsettings.json (بخش "ErpSettings").
    /// آدرس، نام کاربری و رمز ERP در جدول تنظیمات (صفحه‌ی «تنظیمات و اتصال») نگه‌داری می‌شوند، نه اینجا.
    /// </summary>
    public class ErpSettings
    {
        public string ApiVersion { get; set; } = "v1.0";
        public string AcceptLanguage { get; set; } = "fa";
        public int TokenCacheMinutes { get; set; } = 20;
        public int RequestTimeoutSeconds { get; set; } = 60;
    }

    /// <summary>
    /// مشخصات یک اتصال ERP (از تنظیمات ذخیره‌شده؛ رمز رمزگشایی‌شده فقط در حافظه‌ی سرور).
    /// </summary>
    public class ErpConnection
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiVersion { get; set; } = "v1.0";
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        /// <summary>true = از پراکسی/VPN ویندوز عبور کن؛ پیش‌فرض false = اتصال مستقیم (ERP سرور داخلی است)</summary>
        public bool UseSystemProxy { get; set; }
    }

    public static class ErpUrl
    {
        /// <summary>آدرس پایه‌ی API: فاصله و / آخر حذف، و آدرس صفحه‌ی Swagger (/index.html، /swagger…) به ریشه برمی‌گردد.</summary>
        public static string Normalize(string? url)
        {
            var u = (url ?? string.Empty).Trim().TrimEnd('/');
            foreach (var suffix in new[] { "/swagger/index.html", "/swagger", "/index.html" })
            {
                if (u.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) u = u[..^suffix.Length].TrimEnd('/');
            }
            return u;
        }
    }
}
