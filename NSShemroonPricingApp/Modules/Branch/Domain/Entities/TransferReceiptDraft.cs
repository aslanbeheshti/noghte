namespace NSSemroonBranchApp.Domain.Entities;

public sealed class TransferReceiptDraft
{
    public int IssuanceId { get; set; }
    public int SourceFacilityId { get; set; }
    public string SourceFacilityTitle { get; set; } = "";
    public int DestinationFacilityId { get; set; }
    public string DestinationFacilityTitle { get; set; } = "";
    public string ReferenceNo { get; set; } = "";
    public DateTime OccuredOn { get; set; }
    public string OriginalItemsJson { get; set; } = "";
    public string ProposedItemsJson { get; set; } = "";
    public int SubmittedByUserId { get; set; }
    public string SubmittedBy { get; set; } = "";
    public DateTime SubmittedAtUtc { get; set; }
    public int? SubmittedByImpersonatorUserId { get; set; }
    public bool CreationAttempted { get; set; }
    public int? ApprovedByUserId { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public int? ReceiptId { get; set; }
    public string? ReceiptReferenceNo { get; set; }
}
