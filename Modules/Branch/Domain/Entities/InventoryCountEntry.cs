namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// موجودی شمارش‌شده‌ی یک کالا، به‌صورت پیش‌نویس قابل‌ذخیره‌ی چندباره
    /// (قبل از تایید نهایی و ارسال به ERP به‌عنوان تصحیح موجودی رسمی).
    /// </summary>
    public class InventoryCountEntry
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        public DateOnly WorkingDate { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public decimal CountedQty { get; set; }

        /// <summary>آیا این ردیف نهایی تایید و به ERP ارسال شده است</summary>
        public bool IsConfirmed { get; set; } = false;

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}