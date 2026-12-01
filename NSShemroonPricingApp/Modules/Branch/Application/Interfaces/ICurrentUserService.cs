namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// اطلاعات کاربری که بر اساس Token درخواست شناسایی شده است.
    /// </summary>
    public class CurrentUserInfo
    {
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public string ErpUsername { get; set; } = string.Empty;
        public string ErpPasswordDecrypted { get; set; } = string.Empty;

        /// <summary>"Branch" یا "SuperAdmin"</summary>
        public string Role { get; set; } = "Branch";

        /// <summary>اگر نشست «ورود به‌جای کاربر» است: شناسه‌ی ادمینی که وارد شده؛ وگرنه null</summary>
        public int? ImpersonatorUserId { get; set; }

        /// <summary>فقط SuperAdmin: true = دسترسی به داده‌ی همه‌ی شعب (پروفایل HasAllFacilityAccess)</summary>
        public bool HasAllFacilityAccess { get; set; }

        /// <summary>تنظیم پروفایل شعبه «اجازه‌ی ثبت اصلاحات رسید» (پیش‌فرض true). قاعده‌ی کامل: BranchRoles.MayEditReceipts</summary>
        public bool CanEditReceipts { get; set; } = true;

        /// <summary>تنظیم پروفایل شعبه «دسترسی انحراف مصرف» (پیش‌فرض false). قاعده‌ی کامل: BranchRoles.MayUseConsumptionVariance</summary>
        public bool CanUseConsumptionVariance { get; set; }

        /// <summary>فقط SuperAdmin بدون دسترسی کامل: شعب مجاز از AdminFacilityAccesses</summary>
        public IReadOnlyList<int> AllowedFacilityIds { get; set; } = Array.Empty<int>();

        /// <summary>
        /// قاعده‌ی دسترسی به داده‌ی یک شعبه: شعبه‌ی خود کاربر همیشه؛ کاربر شعبه فقط همان؛
        /// ادمین کل با HasAllFacilityAccess همه، وگرنه فقط شعب AdminFacilityAccesses.
        /// </summary>
        public bool CanAccessFacility(int facilityId)
        {
            if (facilityId == FacilityId) return true;
            if (Role != "SuperAdmin") return false;
            return HasAllFacilityAccess || AllowedFacilityIds.Contains(facilityId);
        }
    }

    /// <summary>
    /// از روی Token درخواست، کاربر لاگین‌کرده را پیدا می‌کند.
    /// برای فرایندهایی که نیاز به اتصال ERP دارند (باید بدانیم کدام شعبه/کدام پسورد ERP).
    /// </summary>
    public interface ICurrentUserService
    {
        /// <summary>
        /// Token را بررسی می‌کند؛ اگر نشست معتبر ماژول شعبه و پروفایل شعبه‌ی فعال بود، اطلاعات کاربر را برمی‌گرداند، وگرنه null.
        /// </summary>
        Task<CurrentUserInfo?> GetCurrentUserAsync(string token);
    }
}