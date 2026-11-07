namespace NSSemroonBranchApp.Domain.Enums
{
    /// <summary>
    /// نوع هدف حواله (POST /issuances).
    /// مقادیر تایید‌شده مستقیم از دراپ‌داون ERP گرفته شده‌اند.
    /// </summary>
    public enum IssuancePurposeType
    {
        Production = 1,      // تولید
        Waste = 2,            // ضایعات
        Test = 3,             // تست
        Personnel = 4,         // پرسنلی
        Correction = 5,        // اصلاحی
        Return = 6,            // مرجوعی
        Transfer = 7,          // انتقال
        ProductionSurplus = 8, // مازاد تولید
        Sale = 9               // فروش
    }
}