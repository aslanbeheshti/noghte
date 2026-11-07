namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// یک اجرای کامل «درخواست نیازمندی خودکار» (فرایند ۱) برای یک شعبه در یک تاریخ کاری مشخص.
    /// شامل نتیجه‌ی نهایی مرحله‌ی «مقایسه و کسری» است.
    /// </summary>
    public class RequirementCalculation
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        /// <summary>تاریخ کاری‌ای که این محاسبه برای آن انجام شده (نه لزوماً تاریخ امروز)</summary>
        public DateOnly WorkingDate { get; set; }

        /// <summary>وضعیت این اجرا</summary>
        public RequirementCalculationStatus Status { get; set; } = RequirementCalculationStatus.Draft;

        /// <summary>شماره‌ی سند حواله/رسیدی که در پایان (مرحله۵) صادر شد، اگر صادر شده باشد</summary>
        public string? IssuanceReferenceNo { get; set; }

        /// <summary>روش تسویه‌ی کسری: "Issuance" (حواله انتقال) یا "InternalReceipt" (رسید داخلی)</summary>
        public string? IssuanceMode { get; set; }

        /// <summary>
        /// شماره‌ی حواله‌ی اول (نیمه‌ساخته) در صدور دوبخشی، که بلافاصله بعد از ثبت در ERP ذخیره می‌شود.
        /// اگر حواله‌ی دوم رد/نامعلوم شود، وضعیت Draft می‌ماند و صدور دوباره فقط حواله‌ی دوم را می‌فرستد.
        /// </summary>
        public string? SemiFinishedIssuanceReferenceNo { get; set; }

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? CompletedAt { get; set; }

        public List<RequirementCalculationItem> Items { get; set; } = new();
    }

    public enum RequirementCalculationStatus
    {
        /// <summary>محاسبه انجام شده ولی هنوز حواله صادر نشده</summary>
        Draft = 1,

        /// <summary>حواله با موفقیت صادر شد</summary>
        IssuanceCreated = 2
    }
}