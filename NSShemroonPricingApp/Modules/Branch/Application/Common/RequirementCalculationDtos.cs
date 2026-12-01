namespace NSSemroonBranchApp.Application.Common
{
    public class CountedItemInputDto
    {
        public int ItemId { get; set; }
        public int UnitId { get; set; }
        public decimal CountedQty { get; set; }
    }

    public class RunRequirementCalculationRequest
    {
        public DateOnly WorkingDate { get; set; }
        public List<CountedItemInputDto> CountedItems { get; set; } = new();
    }

    public class RequirementCalculationItemResultDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal RequiredQty { get; set; }
        public decimal OnHandQty { get; set; }
        public decimal ShortageQty { get; set; }
        public int UnitId { get; set; }
    }

    public class RequirementCalculationRunResultDto
    {
        public int CalculationId { get; set; }
        public List<RequirementCalculationItemResultDto> ShortageItems { get; set; } = new();
        public string Message { get; set; } = string.Empty;

        /// <summary>تعداد کالاهایی که موجودی‌شان از شمارش ذخیره‌شده‌ی همان تاریخ آمد (شمارش ۰ هم حساب است).</summary>
        public int CountedItemsUsed { get; set; }

        /// <summary>تعداد کالاهای بدون شمارش که موجودی‌شان از آخرین موجودی انبار شعبه در ERP خوانده شد.</summary>
        public int ErpItemsUsed { get; set; }
    }

    /// <summary>
    /// نتیجه‌ی صدور حواله‌ی مرحله۵.
    /// </summary>
    public class IssueRequirementResultDto
    {
        public bool Success { get; set; }
        public string? IssuanceReferenceNo { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}