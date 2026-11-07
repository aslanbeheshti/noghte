namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// وضعیت «بسته/باز» بودن یک روز کاردکس برای یک شعبه. فقط ادمین کل می‌تواند ببندد/باز کند.
    /// بستن یک روز، محاسبه‌ی مصرف/کاردکس آن روز را قفل می‌کند (حتی snapshot شبانه دیگر دست‌نمی‌زند)
    /// و فقط وقتی مجاز است که موجودی واقعی/انحراف آن روز از قبل توسط snapshot شبانه محاسبه شده باشد.
    /// </summary>
    public class DayClosureRecord
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        public DateOnly LedgerDate { get; set; }

        public bool IsClosed { get; set; }

        public DateTime? ClosedAt { get; set; }

        public int? ClosedByUserId { get; set; }

        public DateTime? ReopenedAt { get; set; }

        public int? ReopenedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
