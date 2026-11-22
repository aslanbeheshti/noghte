namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// پروفایل ماژول شعبه برای یک کاربر واحد (dbo.AppUsers). نبودِ ردیف یعنی کاربر به ماژول شعبه دسترسی ندارد.
    /// یوزرنیم/رمز ورود در AppUsers است؛ اینجا فقط نقش شعبه، شعبه‌ی کاربر و اکانت ERP مخصوص او نگه‌داری می‌شود.
    /// کلید اصلی همان AppUserId است (کلید خارجی به dbo.AppUsers با SQL خام در مایگریشن).
    /// </summary>
    public class BranchProfile
    {
        public int AppUserId { get; set; }

        /// <summary>یکی از BranchRoles: "Branch" (کاربر شعبه) یا "SuperAdmin" (ادمین کل)</summary>
        public string BranchRole { get; set; } = BranchRoles.Branch;

        /// <summary>شناسه‌ی شعبه در ERP. ادمین کل: 0 (به شعبه‌ی خاصی وصل نیست)</summary>
        public int FacilityId { get; set; }

        /// <summary>نام نمایشی شعبه (برای دراپ‌داون ورود و نمایش)</summary>
        public string FacilityName { get; set; } = string.Empty;

        /// <summary>یوزرنیم ERP مخصوص این کاربر (اسناد ERP به نام او ثبت می‌شوند). ادمین کل: می‌تواند خالی باشد</summary>
        public string ErpUsername { get; set; } = string.Empty;

        /// <summary>رمز ERP، رمزنگاری‌شده با Security:ErpCredentialEncryptionKey (همان کلید ماژول قیمت‌گذاری)</summary>
        public string ErpPasswordEncrypted { get; set; } = string.Empty;

        /// <summary>فقط برای SuperAdmin: true = ورود به‌جای کاربرِ همه‌ی شعب؛ وگرنه فقط شعب AdminFacilityAccess</summary>
        public bool HasAllFacilityAccess { get; set; }

        /// <summary>غیرفعال = بدون دسترسی به ماژول شعبه (حساب کاربری و دسترسی قیمت‌گذاری دست‌نخورده می‌ماند)</summary>
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// «اجازه‌ی ثبت اصلاحات رسید» در صفحه‌ی «رسیدهای دریافتی» (دریافت با مقدار ویرایش‌شده). پیش‌فرض true.
        /// ادمین کل و نشست «ورود به‌جای کاربر» همیشه مجازند (BranchRoles.MayEditReceipts).
        /// </summary>
        public bool CanEditReceipts { get; set; } = true;

        /// <summary>
        /// «دسترسی انحراف مصرف» (صفحه‌ی «انحراف مصرف روزانه»، افزوده‌ی ۲۰۲۶-۱۱-۲۲). پیش‌فرض خاموش.
        /// ادمین کل و نشست «ورود به‌جای کاربر» همیشه مجازند (BranchRoles.MayUseConsumptionVariance).
        /// </summary>
        public bool CanUseConsumptionVariance { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public static class BranchRoles
    {
        public const string Branch = "Branch";
        public const string SuperAdmin = "SuperAdmin";

        public static readonly string[] All = { Branch, SuperAdmin };

        public static bool IsValid(string? role) => role != null && All.Contains(role);

        /// <summary>
        /// قاعده‌ی «ثبت اصلاحات رسید»: ادمین کل همیشه؛ نشست «ورود به‌جای کاربر» همیشه (هر تنظیمی که شعبه دارد)؛
        /// وگرنه همان تنظیم پروفایل شعبه (CanEditReceipts).
        /// </summary>
        public static bool MayEditReceipts(string? role, bool impersonated, bool profileCanEditReceipts)
            => role == SuperAdmin || impersonated || profileCanEditReceipts;

        /// <summary>
        /// قاعده‌ی «انحراف مصرف روزانه»: ادمین کل همیشه؛ نشست «ورود به‌جای کاربر» همیشه؛ وگرنه تنظیم پروفایل (CanUseConsumptionVariance).
        /// </summary>
        public static bool MayUseConsumptionVariance(string? role, bool impersonated, bool profileFlag)
            => role == SuperAdmin || impersonated || profileFlag;
    }
}
