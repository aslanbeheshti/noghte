namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// نتیجه‌ی ایمپورت اکسل پیش‌بینی فروش (فرمت سپیدز، شیت با ستون‌های تاریخ/نام کالا/پیش‌بینی فروش).
    /// </summary>
    public class SalesForecastImportResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int TotalRowsRead { get; set; }
        public int MatchedItemsCount { get; set; }
        public int SavedEntriesCount { get; set; }
        public List<string> UnmatchedItemNames { get; set; } = new();
        public List<string> ImportedDates { get; set; } = new();

        public int SkippedInvalidDateCount { get; set; }

        public int SkippedZeroOrEmptyQtyCount { get; set; }

        public int DuplicateRowsCollapsedCount { get; set; }
    }
}