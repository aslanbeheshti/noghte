namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// روش تسویه‌ی کسری در فرایند۱ (درخواست نیازمندی خودکار) و MRP.
    /// از تصمیم ۲۰۲۶-۱۰-۱۲ فقط حواله‌ی انتقال (Issuance) صادر می‌شود؛ ثابت InternalReceipt
    /// فقط برای ردیف‌های تاریخی دیتابیس (پیام «قبلاً رسید داخلی ثبت شده») نگه داشته شده است.
    /// </summary>
    public static class IssuanceModes
    {
        public const string Issuance = "Issuance";
        public const string InternalReceipt = "InternalReceipt";

        /// <summary>
        /// mode خالی (پیش‌فرض) یا Issuance قابل قبول است؛ هر چیز دیگری (از جمله InternalReceipt)
        /// باید قبل از هر تماس ERP رد شود تا بی‌صدا به حواله‌ی انتقال تبدیل نشود.
        /// </summary>
        public static bool IsSupportedForNewIssue(string? mode)
            => string.IsNullOrWhiteSpace(mode)
               || string.Equals(mode.Trim(), Issuance, StringComparison.OrdinalIgnoreCase);

        /// <summary>پیام خطای فارسی برای mode پشتیبانی‌نشده.</summary>
        public static string UnsupportedModeMessage(string? mode)
            => string.Equals(mode?.Trim(), InternalReceipt, StringComparison.OrdinalIgnoreCase)
                ? "رسید داخلی دیگر پشتیبانی نمی‌شود؛ صفحه را تازه کنید."
                : "روش تسویه‌ی انتخاب‌شده معتبر نیست؛ صفحه را تازه کنید.";
    }
}
