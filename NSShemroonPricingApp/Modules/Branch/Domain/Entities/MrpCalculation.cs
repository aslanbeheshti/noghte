namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// یک اجرای کامل MRP (فرایند ۳، بخش دوم) برای یک شعبه در یک تاریخ کاری مشخص.
    /// محاسبه (مقایسه‌ی موجودی با Safety Stock) و صدور حواله در دو مرحله‌ی جدا انجام می‌شوند.
    /// </summary>
    public class MrpCalculation
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        /// <summary>تاریخ کاری‌ای که این اجرای MRP برای آن انجام شده</summary>
        public DateOnly WorkingDate { get; set; }

        public MrpCalculationStatus Status { get; set; } = MrpCalculationStatus.Draft;

        /// <summary>شماره‌ی سند حواله/رسیدی که در پایان صادر شد، اگر صادر شده باشد</summary>
        public string? IssuanceReferenceNo { get; set; }

        /// <summary>روش تسویه‌ی کسری: "Issuance" (حواله انتقال) یا "InternalReceipt" (رسید داخلی)</summary>
        public string? IssuanceMode { get; set; }

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? CompletedAt { get; set; }

        public List<MrpCalculationItem> Items { get; set; } = new();
    }

    public class MrpCalculationItem
    {
        public int Id { get; set; }

        public int MrpCalculationId { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public decimal SafetyStockQty { get; set; }

        public decimal OnHandQty { get; set; }

        public decimal ShortageQty { get; set; }
    }

    public enum MrpCalculationStatus
    {
        /// <summary>محاسبه انجام شده ولی هنوز حواله صادر نشده</summary>
        Draft = 1,

        /// <summary>حواله با موفقیت صادر شد</summary>
        IssuanceCreated = 2
    }
}