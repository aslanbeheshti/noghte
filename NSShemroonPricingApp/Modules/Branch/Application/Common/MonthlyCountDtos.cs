namespace NSSemroonBranchApp.Application.Common
{
    public class MonthlyCountItemInputDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public decimal CountedQty { get; set; }
    }

    public class SaveMonthlyCountRequest
    {
        public int FacilityId { get; set; }
        public DateOnly WorkingDate { get; set; }
        public List<MonthlyCountItemInputDto> Items { get; set; } = new();
    }

    public class MonthlyCountItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public decimal CountedQty { get; set; }
        public bool IsConfirmed { get; set; }
    }

    public class ConfirmMonthlyCountResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? ReferenceNo { get; set; }
        public int ConfirmedItemsCount { get; set; }
    }

    public class MonthlyCountImportResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int TotalRowsRead { get; set; }
        public int SavedCount { get; set; }
    }

    /// <summary>یک ردیف از تاریخچه‌ی ارسال‌های قبلی موفق</summary>
    public class MonthlyConfirmationLogDto
    {
        public string ReferenceNo { get; set; } = string.Empty;
        public int ItemCount { get; set; }
        public DateTime ConfirmedAt { get; set; }
    }
}