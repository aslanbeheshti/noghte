namespace NSShemroonPricingApp.Application.Interfaces
{
    /// <summary>
    /// نتیجه‌ی ورود/تغییر ماژول. Status: 200 موفق، 400 ورودی نامعتبر، 401 نام کاربری/رمز اشتباه، 403 بدون دسترسی به ماژول، 429 قفل موقت بعد از چند تلاش ناموفق.
    /// </summary>
    public class LoginResult
    {
        public bool Success { get; set; }
        public int Status { get; set; } = 200;
        public string? ErrorMessage { get; set; }
        public int? UserId { get; set; }
        public string? Username { get; set; }
        public string? DisplayName { get; set; }
        public string? Token { get; set; }
        public string? Module { get; set; }
        /// <summary>همه‌ی ماژول‌هایی که کاربر به آن‌ها دسترسی دارد (برای دکمه‌ی «تغییر ماژول»)</summary>
        public List<string> Modules { get; set; } = new();
        /// <summary>نقش در همان ماژول: PricingRole یا BranchRole</summary>
        public string? Role { get; set; }
        public int? FacilityId { get; set; }
        public string? FacilityName { get; set; }
        public string? Redirect { get; set; }
        /// <summary>نشست با «ورود به‌جای کاربر» ساخته شده است</summary>
        public bool Impersonated { get; set; }
        /// <summary>فقط /api/auth/me: آیا صفحه‌ی مشترک کاربران برای این نشست باز است (UserAdminRights)</summary>
        public bool CanManageUsers { get; set; }
        /// <summary>فقط /api/auth/me، ماژول شعبه: «ثبت اصلاحات رسید» مجاز است (BranchRoles.MayEditReceipts)</summary>
        public bool CanEditReceipts { get; set; }
        /// <summary>فقط /api/auth/me، ماژول شعبه: صفحه‌ی «انحراف مصرف روزانه» باز است (BranchRoles.MayUseConsumptionVariance)</summary>
        public bool CanUseConsumptionVariance { get; set; }

        public static LoginResult Fail(int status, string message) => new() { Success = false, Status = status, ErrorMessage = message };
    }

    /// <summary>
    /// احراز هویت واحد (PBKDF2 + توکن نشست مات در دیتابیس، هر توکن بسته به یک ماژول).
    /// </summary>
    public interface IAuthService
    {
        /// <summary>بعد از ۵ رمز اشتباه پیاپی، یوزرنیم ۵ دقیقه قفل است (429). clientIp فقط برای لاگ و محدودیت یوزرنیم‌های ناموجود.</summary>
        Task<LoginResult> LoginAsync(string username, string password, string module, string? clientIp = null);

        /// <summary>توکن تازه برای ماژول دیگر (بدون رمز) با همان انقضای نشست فعلی، و باطل کردن توکن فعلی. نشست «ورود به‌جای کاربر» مجاز نیست.</summary>
        Task<LoginResult> SwitchModuleAsync(string token, string module);

        /// <summary>اطلاعات نشست فعلی برای /api/auth/me (null = توکن نامعتبر)</summary>
        Task<LoginResult?> DescribeSessionAsync(string token);

        Task LogoutAsync(string token);

        /// <summary>ماژول‌های در دسترس یک کاربر فعال</summary>
        Task<List<string>> GetModulesAsync(int userId);
    }

    /// <summary>
    /// کاربرِ نشست فعلی. Role همان PricingRole است ("" = بدون دسترسی قیمت‌گذاری).
    /// RoleAuthorize فقط نشست Module="pricing" را می‌پذیرد.
    /// </summary>
    public class CurrentUserInfo
    {
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string Module { get; set; } = string.Empty;
        public int? ImpersonatorUserId { get; set; }
    }

    public interface ICurrentUserService
    {
        /// <summary>اگر توکن معتبر و منقضی‌نشده و کاربر فعال بود، اطلاعات نشست (هر ماژولی)؛ وگرنه null.</summary>
        Task<CurrentUserInfo?> GetCurrentUserAsync(string token);
    }
}
