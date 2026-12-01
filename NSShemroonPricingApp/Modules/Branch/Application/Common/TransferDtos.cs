namespace NSSemroonBranchApp.Application.Common
{
    public class IncomingTransferItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal Qty { get; set; }
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
    }

    /// <summary>
    /// یک حواله‌ی انتقال ناتمام که به‌سمت شعبه‌ی کاربر فعلی ارسال شده و هنوز دریافت نشده است.
    /// </summary>
    public class IncomingTransferDto
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public DateTime OccuredOn { get; set; }
        public int SourceFacilityId { get; set; }
        public string SourceFacilityTitle { get; set; } = string.Empty;
        public int? DestinationFacilityId { get; set; }
        public string DestinationFacilityTitle { get; set; } = string.Empty;
        public List<IncomingTransferItemDto> Items { get; set; } = new();
        public TransferReceiptDraftDto? ReceiptDraft { get; set; }
    }

    public sealed class TransferReceiptDraftDto
    {
        public int IssuanceId { get; init; }
        public string ReferenceNo { get; init; } = "";
        public int DestinationFacilityId { get; init; }
        public string DestinationFacilityTitle { get; init; } = "";
        public string SubmittedBy { get; init; } = "";
        public DateTime SubmittedAtUtc { get; init; }
        public string? ApprovedBy { get; init; }
        public string Status { get; init; } = "";
        public List<IncomingTransferItemDto> OriginalItems { get; init; } = new();
        public List<IncomingTransferItemDto> ProposedItems { get; init; } = new();
        public string? ReceiptReferenceNo { get; init; }
    }

    public class ReceiveTransferItemInput
    {
        public int ItemId { get; set; }
        public int UnitId { get; set; }
        public decimal Qty { get; set; }
    }

    public class ReceiveTransferRequest
    {
        /// <summary>
        /// اگر خالی/null باشد، دریافت کامل (بدون تغییر مقدار) انجام می‌شود.
        /// اگر پر شده باشد (حتی با همان مقادیر اصلی)، دریافت جزئی/دستی در نظر گرفته می‌شود.
        /// </summary>
        public List<ReceiveTransferItemInput>? Items { get; set; }
    }

    public sealed record SaveTransferReceiptDraftRequest(List<TransferReceiptDraftItemInput?>? Items);

    public sealed record TransferReceiptDraftItemInput(int ItemId, int UnitId, decimal? Qty);

    public class ReceiveTransferResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? ReceiptReferenceNo { get; set; }
    }

    /// <summary>
    /// یک رسید دریافتی که در ERP نهایی/تأیید شده (وضعیت «تایید شده»، فقط جهت مشاهده).
    /// </summary>
    public class ConfirmedReceiptDto
    {
        public int ReceiptId { get; set; }
        public TransferReceiptDraftDto? ReceiptDraft { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public DateTime OccuredOn { get; set; }
        public string StatusName { get; set; } = string.Empty;
        public string SourceFacilityTitle { get; set; } = string.Empty;
        /// <summary>انبار مقصد = انبار خود رسید (facilityId/facilityTitle ردیف رسید در ERP)</summary>
        public int? DestinationFacilityId { get; set; }
        public string DestinationFacilityTitle { get; set; } = string.Empty;
        public List<IncomingTransferItemDto> Items { get; set; } = new();
    }
}
