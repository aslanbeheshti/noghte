namespace NSSemroonBranchApp.Domain.Entities;

public sealed class InventoryCountClass
{
    public int FacilityId { get; set; }
    public int ItemId { get; set; }
    public int CountClass { get; set; }
    public string ItemName { get; set; } = string.Empty;
}
