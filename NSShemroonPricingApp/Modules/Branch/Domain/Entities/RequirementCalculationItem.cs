namespace NSSemroonBranchApp.Domain.Entities
{
    public class RequirementCalculationItem
    {
        public int Id { get; set; }

        public int RequirementCalculationId { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public decimal RequiredQty { get; set; }

        public decimal OnHandQty { get; set; }

        public decimal ShortageQty { get; set; }

        public bool IncludedInIssuance { get; set; } = true;

        /// <summary>
        /// آیا این آیتم به‌دلیل استثنای دسته‌کالای نیمه‌ساخته (فقط شعبه ایرانی) شکسته نشده است.
        /// اگر true باشد، حواله‌ی این آیتم باید از انبار مرکزی نیمه‌ساخته (نه انبار مرکزی اصلی) صادر شود.
        /// </summary>
        public bool IsSemiFinishedItem { get; set; }
    }
}