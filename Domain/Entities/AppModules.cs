namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// ماژول‌های اپ واحد. هر نشست (توکن) فقط به یک ماژول بسته است؛ جابه‌جایی با /api/auth/switch-module (توکن تازه).
    /// </summary>
    public static class AppModules
    {
        /// <summary>قیمت‌گذاری — دسترسی با AppUser.PricingRole (null = بدون دسترسی)</summary>
        public const string Pricing = "pricing";

        /// <summary>شعبه — دسترسی با branch.BranchProfiles فعال</summary>
        public const string Branch = "branch";

        public static readonly string[] All = { Pricing, Branch };

        public static bool IsValid(string? module) => module != null && All.Contains(module);

        /// <summary>نام فارسی ماژول برای پیام‌ها</summary>
        public static string Title(string module) => module == Branch ? "شعبه" : "پنل مرکزی";

        /// <summary>صفحه‌ی شروع هر ماژول بعد از ورود</summary>
        public static string Redirect(string module) => module == Branch ? "/branch/dashboard.html" : "/pricing/";
    }
}
