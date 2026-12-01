namespace NSSemroonBranchApp.Application.Common
{
    public class FacilityOptionListDto
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public class PurposeOptionDto
    {
        public int Code { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public class StatusOptionDto
    {
        public int Code { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public class ItemSearchResultDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
    }

    public sealed record WasteReasonSettingsDto(List<PurposeOptionDto> Options, int[]? AllowedCodes);

    public sealed record SetWasteReasonSettingsRequest(int[]? AllowedCodes);

    public sealed record FacilityCostCenterSettingsDto(List<PurposeOptionDto> Options, int? AssignedCode, int? AutomaticCode);

    public sealed record SetFacilityCostCenterRequest([property: System.Text.Json.Serialization.JsonRequired] int? CostCenter);

    public class RegisterIssuanceItemInput
    {
        public int ItemId { get; set; }
        public int UnitId { get; set; }
        public decimal Qty { get; set; }
    }

    public class RegisterIssuanceRequest
    {
        public int? DestinationFacilityId { get; set; }
        public int Purpose { get; set; }
        public DateOnly Date { get; set; }
        public List<RegisterIssuanceItemInput> Items { get; set; } = new();
        public int? WasteReason { get; set; }
        /// <summary>کد «مرکز هزینه» (enums/COST-CENTER)؛ فقط برای دلیل پرسنلی (۴) و ملزومات مصرفی (۱۰) الزامی و ارسالی است.</summary>
        public int? CostCenter { get; set; }
    }

    public class RegisterIssuanceResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? ReferenceNo { get; set; }
    }

    public class IssuanceListItemDto
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public DateTime OccuredOn { get; set; }
        public string PurposeTitle { get; set; } = string.Empty;
        public string DestinationFacilityTitle { get; set; } = string.Empty;
        public string StatusName { get; set; } = string.Empty;
        /// <summary>کد مرکز هزینه‌ی حواله در ERP (اگر داشته باشد).</summary>
        public int? CostCenter { get; set; }
        /// <summary>عنوان مرکز هزینه (از enums/COST-CENTER، یا costCenterTitle اگر ERP بدهد).</summary>
        public string? CostCenterTitle { get; set; }
    }

    public class IssuanceFilterRequest
    {
        public string? Search { get; set; }
        public int? Purpose { get; set; }
        public int? Status { get; set; }
        public DateOnly? DateFrom { get; set; }
        public DateOnly? DateTo { get; set; }
    }

    public class IssuanceDetailItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal Qty { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
    }

    public class IssuanceDetailDto
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public DateTime OccuredOn { get; set; }
        public string PurposeTitle { get; set; } = string.Empty;
        public string SourceFacilityTitle { get; set; } = string.Empty;
        public string DestinationFacilityTitle { get; set; } = string.Empty;
        public string StatusName { get; set; } = string.Empty;
        public int Status { get; set; }
        /// <summary>کد مرکز هزینه‌ی حواله در ERP (اگر داشته باشد).</summary>
        public int? CostCenter { get; set; }
        /// <summary>عنوان مرکز هزینه (از enums/COST-CENTER، یا costCenterTitle اگر ERP بدهد).</summary>
        public string? CostCenterTitle { get; set; }
        public List<IssuanceDetailItemDto> Items { get; set; } = new();
    }
}
