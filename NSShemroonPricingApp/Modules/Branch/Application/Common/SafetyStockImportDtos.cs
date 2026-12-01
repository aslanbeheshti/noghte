namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// نتیجه‌ی ایمپورت اکسل Safety Stock.
    /// </summary>
    public class SafetyStockImportResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int TotalRowsRead { get; set; }
        public int SavedCount { get; set; }
    }
}