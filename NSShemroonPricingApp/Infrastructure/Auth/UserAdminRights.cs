using NSShemroonPricingApp.Domain.Entities;
using NSSemroonBranchApp.Domain.Entities;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// اجازه‌های صفحه‌ی مشترک کاربران (هر دو ماژول). قاعده‌ی امن‌تر (بدون ارتقای دسترسی):
    /// - مدیریت دسترسی قیمت‌گذاری (PricingRole) فقط با PricingRole=Admin.
    /// - مدیریت پروفایل شعبه فقط با پروفایل فعال SuperAdmin که HasAllFacilityAccess دارد.
    /// - باز کردن صفحه با هر کدام از این دو؛ هر ادمین فقط بخش ماژول خودش را تغییر می‌دهد
    ///   (ادمین کل شعبه نمی‌تواند به کسی، از جمله خودش، نقش قیمت‌گذاری بدهد و برعکس).
    /// - تغییر حساب (رمز، فعال/غیرفعال، نام نمایشی) یک کاربر فقط وقتی مجاز است که فراخوان
    ///   برای همه‌ی ماژول‌هایی که آن کاربر دارد اجازه داشته باشد (تغییر رمز = تصاحب همه‌ی دسترسی‌های او).
    /// همیشه فقط حساب فعال، و هرگز در نشست «ورود به‌جای کاربر».
    /// </summary>
    public sealed class UserAdminRights
    {
        public bool CanManagePricing { get; init; }
        public bool CanManageBranch { get; init; }
        public bool CanOpenPage => CanManagePricing || CanManageBranch;

        public static readonly UserAdminRights None = new();

        /// <param name="user">حساب فراخوان</param>
        /// <param name="activeProfile">پروفایل فعال شعبه‌ی فراخوان (یا null)</param>
        public static UserAdminRights Of(AppUser? user, BranchProfile? activeProfile)
        {
            if (user == null || !user.IsActive) return None;
            return new UserAdminRights
            {
                CanManagePricing = user.PricingRole == Roles.Admin,
                CanManageBranch = activeProfile != null && activeProfile.IsActive &&
                                  activeProfile.BranchRole == BranchRoles.SuperAdmin && activeProfile.HasAllFacilityAccess
            };
        }

        /// <summary>آیا فراخوان می‌تواند حساب کاربری را تغییر دهد که این دسترسی‌ها را دارد؟</summary>
        public bool CoversAccount(bool targetHasPricing, bool targetHasBranch)
        {
            if (!CanOpenPage) return false;
            if (targetHasPricing && !CanManagePricing) return false;
            if (targetHasBranch && !CanManageBranch) return false;
            return true;
        }
    }
}
