namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// تاریخچه‌ی هر بار ارسال موفق سند انبارگردانی به ERP (برای هشدار به کاربر قبل از ارسال تکراری).
    /// </summary>
    public class MonthlyConfirmationLog
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        public DateOnly WorkingDate { get; set; }

        public string ReferenceNo { get; set; } = string.Empty;

        public int ItemCount { get; set; }

        public int? ConfirmedByUserId { get; set; }

        public DateTime ConfirmedAt { get; set; } = DateTime.UtcNow;
    }
}