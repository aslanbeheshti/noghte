namespace NSSemroonBranchApp.Domain.Enums
{
    /// <summary>
    /// نوع هدف سند اصلاح موجودی (POST /adjustments).
    /// طبق Swagger schema فقط مقادیر [1, 2] معتبرند.
    /// ⚠️ این مقادیر حدسی‌اند و روی سیستم واقعی جواب داده‌اند، ولی تایید قطعی نشده‌اند —
    /// بهتر است با تیم ERP چک شود.
    /// </summary>
    public enum AdjustmentPurposeType
    {
        /// <summary>
        /// حدس: همان چیزی که /adjustments/correction به‌طور ضمنی می‌فرستد (تصحیح روزانه خودکار)
        /// </summary>
        DailyCorrection = 1,

        /// <summary>
        /// حدس: انبارگردانی رسمی (سند "موقت"، نیاز به تایید دستی)
        /// </summary>
        PhysicalCount = 2
    }
}