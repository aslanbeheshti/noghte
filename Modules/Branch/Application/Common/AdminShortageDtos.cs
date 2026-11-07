namespace NSSemroonBranchApp.Application.Common
{
    public class BranchShortageItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public decimal ShortageQty { get; set; }
    }

    /// <summary>یک محاسبه‌ی کسری (نیازمندی خودکار یا MRP) هنوز تسویه‌نشده (Draft) برای یک شعبه در یک تاریخ.</summary>
    public class BranchShortageCalculationDto
    {
        public int CalculationId { get; set; }
        public List<BranchShortageItemDto> Items { get; set; } = new();
    }

    public class BranchShortageSummaryDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public BranchShortageCalculationDto? RequirementShortage { get; set; }
        public BranchShortageCalculationDto? MrpShortage { get; set; }
    }

    public class CombinedShortageContributionDto
    {
        public string FacilityName { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public decimal Qty { get; set; }
    }

    public class CombinedShortageItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public string? UnitTitle { get; set; }
        public decimal TotalShortageQty { get; set; }
        public List<CombinedShortageContributionDto> Contributions { get; set; } = new();
    }

    public class CombinedShortageResultDto
    {
        public List<CombinedShortageItemDto> Items { get; set; } = new();
        public int FacilityCount { get; set; }
    }
}
