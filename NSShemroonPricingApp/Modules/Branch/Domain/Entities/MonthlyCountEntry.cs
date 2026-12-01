namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// موجودی شمارش‌شده‌ی فرایند۶ (انبارگردانی ماهانه)، جدا از تصحیح موجودی روزانه.
    /// بعد از تایید نهایی، به‌عنوان سند «موقت» (autoAccept=false) به ERP ارسال می‌شود.
    /// </summary>
    public class MonthlyCountEntry
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        public DateOnly WorkingDate { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public decimal CountedQty { get; set; }

        public bool IsConfirmed { get; set; } = false;

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}