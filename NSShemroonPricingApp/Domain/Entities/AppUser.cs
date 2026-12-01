namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// کاربر واحد اپ (قیمت‌گذاری + شعبه)، جدا از کاربر ERP. یک یوزرنیم و یک رمز برای هر دو ماژول.
    /// دسترسی قیمت‌گذاری با PricingRole (Admin، Finance، Warehouse، Viewer؛ null = بدون دسترسی)؛
    /// دسترسی شعبه با ردیف فعال در branch.BranchProfiles.
    /// </summary>
    public class AppUser
    {
        public int Id { get; set; }

        /// <summary>یوزرنیم ورود به همین اپ</summary>
        public string Username { get; set; } = string.Empty;

        /// <summary>نام نمایشی (اختیاری)</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>هش PBKDF2 پسورد (هرگز پسورد خام ذخیره نمی‌شود)</summary>
        public string PasswordHash { get; set; } = string.Empty;

        /// <summary>نقش ماژول قیمت‌گذاری: یکی از مقادیر Roles، یا null = بدون دسترسی به قیمت‌گذاری</summary>
        public string? PricingRole { get; set; }

        /// <summary>غیرفعال = بدون ورود به هیچ ماژولی</summary>

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>تلاش‌های ناموفق پیاپی ورود (با ورود موفق یا قفل شدن صفر می‌شود)</summary>
        public int FailedLoginCount { get; set; }

        /// <summary>قفل موقت ورود بعد از چند تلاش ناموفق (UTC)؛ null = قفل نیست</summary>
        public DateTime? LockedUntil { get; set; }
    }

    public static class Roles
    {
        /// <summary>همه‌چیز، شامل تنظیمات و کاربران</summary>
        public const string Admin = "Admin";

        /// <summary>اجرا و ذخیره‌ی قیمت‌گذاری + سابقه + فهرست، چاپ و ابطال فاکتورها</summary>
        public const string Finance = "Finance";

        /// <summary>انبار: صدور، چاپ و فهرست فاکتورهای شعب</summary>
        public const string Warehouse = "Warehouse";

        /// <summary>فقط سابقه</summary>
        public const string Viewer = "Viewer";

        public static readonly string[] All = { Admin, Finance, Warehouse, Viewer };

        public static bool IsValid(string? role) => role != null && All.Contains(role);

        /// <summary>
        /// «درصد افزایش» و بهای پایه‌ی اقلام فاکتور فقط برای Admin و Finance (جزئیات داخلی و اکسل).
        /// برای بقیه‌ی نقش‌ها از API حذف و درصد واردشده‌شان نادیده گرفته می‌شود (پیش‌فرض تنظیمات اعمال می‌شود).
        /// </summary>
        public static bool CanSeeMarkup(string? role) => role is Admin or Finance;
    }
}
