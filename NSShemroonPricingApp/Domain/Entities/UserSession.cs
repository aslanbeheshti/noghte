namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// نشست فعال کاربر بعد از ورود موفق. Token مات (opaque) در هر درخواست به‌صورت Bearer فرستاده می‌شود.
    /// </summary>
    public class UserSession
    {
        public int Id { get; set; }

        public int AppUserId { get; set; }

        public string Token { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; }

        public bool IsRevoked { get; set; } = false;

        /// <summary>ماژولی که این توکن برایش صادر شده (AppModules: "pricing" یا "branch")؛ توکن ماژول دیگر رد می‌شود</summary>
        public string Module { get; set; } = AppModules.Pricing;

        /// <summary>اگر نشست با «ورود به‌جای کاربر» ساخته شده: شناسه‌ی ادمینی که وارد شده (فقط ماژول شعبه)</summary>
        public int? ImpersonatorUserId { get; set; }
    }
}
