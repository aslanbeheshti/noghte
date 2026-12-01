namespace NSSemroonBranchApp.Application.Common
{
    public class SalesActualImportResultDto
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

    public class SalesActualItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public DateOnly SaleDate { get; set; }
        public decimal QtySold { get; set; }
        public decimal Price { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public string? CategoryTitle { get; set; }
        public string? ProductTitle { get; set; }
        /// <summary>کد ERP (کد PFA) برای نمایش؛ فقط خروجی GET (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public string ErpCode { get; set; } = string.Empty;
        /// <summary>کد کالاهای سپیدز با اتصال تأییدشده و غیر «نادیده» به این PFA، جداشده با «، »؛ فقط خروجی GET (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public string SepidzCodes { get; set; } = string.Empty;
    }

    /// <summary>متادیتای کالا (واحد/دسته‌بندی/محصول) از ERP، منبع اصلی‌اش اندپوینت inventory-items است
    /// چون این اندپوینت — برخلاف product-feature-applicabilities — نام دسته‌بندی (categoryTitle) را هم دارد.</summary>
    public class ItemMetadataDto
    {
        public int ItemId { get; set; }
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public int? CategoryId { get; set; }
        public string? CategoryTitle { get; set; }
        public int? ProductId { get; set; }
        public string? ProductTitle { get; set; }
    }

    public class SalesConsumptionRunResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int ItemCount { get; set; }
        /// <summary>کالاهای فروخته‌شده‌ای که کانال فروش سپیدز روی لایه‌ی ۱ BOM آن‌ها اعمال شد (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public int ChannelAppliedCount { get; set; }
        /// <summary>کالاهای فروخته‌شده‌ای که داده‌ی کانال نداشتند و با همه‌ی ردیف‌ها حساب شدند (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public int ChannelFallbackCount { get; set; }
        /// <summary>یادداشت یک‌خطی کانال برای تب BOM (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public string ChannelNote { get; set; } = string.Empty;
    }

    public class SalesConsumptionItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public string? CategoryTitle { get; set; }
        public string? ProductTitle { get; set; }
        public decimal ConsumedQty { get; set; }
        public bool IsSemiFinishedException { get; set; }
    }

    public class DailyLedgerRunResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int ItemCount { get; set; }
        public List<string> Warnings { get; set; } = new();
    }

    public class DailyLedgerRowDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public string? CategoryTitle { get; set; }
        public string? ProductTitle { get; set; }
        public decimal OpeningQty { get; set; }
        public decimal ReceiptsQty { get; set; }
        public decimal ConsumptionQty { get; set; }
        public decimal IssuancesQty { get; set; }
        public decimal ClosingQty { get; set; }
        public decimal? ActualClosingQty { get; set; }
        public decimal? VarianceQty { get; set; }
    }

    public class DailyLedgerPeriodResultDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public List<DailyLedgerRowDto> Rows { get; set; } = new();
        public List<string> MissingDates { get; set; } = new();
    }

    public class FacilityLedgerGroupDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public List<DailyLedgerRowDto> Rows { get; set; } = new();
        public string? ErrorMessage { get; set; }
    }

    public class MultiFacilityLedgerResultDto
    {
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public List<FacilityLedgerGroupDto> FacilityGroups { get; set; } = new();
    }

    public class DayClosureResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class PeriodClosureResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<string> ClosedDates { get; set; } = new();
        public List<string> BlockedDates { get; set; } = new();
    }

    public class DayClosureStatusDto
    {
        public DateOnly LedgerDate { get; set; }
        public bool IsClosed { get; set; }
        public bool IsReadyToClose { get; set; }
        public DateTime? ClosedAt { get; set; }
    }
}
