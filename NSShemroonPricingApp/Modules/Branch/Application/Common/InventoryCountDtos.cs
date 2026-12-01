namespace NSSemroonBranchApp.Application.Common
{
    using System.ComponentModel.DataAnnotations;

    /// <summary>یک ردیف ورودی برای ذخیره‌ی جزئی موجودی شمارش‌شده</summary>
    public class InventoryCountItemInputDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public decimal CountedQty { get; set; }
    }

    /// <summary>درخواست ذخیره‌ی جزئی (می‌تواند چندبار صدا زده شود)</summary>
    public class SaveInventoryCountRequest
    {
        public int FacilityId { get; set; }
        public DateOnly WorkingDate { get; set; }
        [Range(1, 3)]
        public int? MaxClass { get; set; }
        public List<InventoryCountItemInputDto> Items { get; set; } = new();
    }

    public sealed class SaveInventoryCountClassesRequest
    {
        public int FacilityId { get; set; }
        public List<InventoryCountClassChangeDto?> Changes { get; set; } = new();
    }

    public sealed class InventoryCountClassChangeDto
    {
        public int ItemId { get; set; }
        [System.Text.Json.Serialization.JsonRequired]
        public int? CountClass { get; set; }
        [MaxLength(300)]
        public string? ItemName { get; set; }
    }

    public sealed record InventoryCountClassEditorItemDto(int ItemId, string ItemName, int? CountClass, bool InLiveInventory);
    public sealed record InventoryCountClassEditorDto(List<InventoryCountClassEditorItemDto> Items, string? Warning);

    public sealed class InventoryCountScopeException(int itemId)
        : Exception($"کالای با شناسهٔ {itemId} در محدودهٔ انتخاب‌شده برای شمارش نیست.");

    public sealed class ConfirmInventoryCountRequest
    {
        public List<int>? ExpectedClassItemIds { get; set; }
    }

    public sealed class InventoryCountScopeChangedException()
        : Exception("کالاهای محدودهٔ شمارش تغییر کرده‌اند. فهرست را دوباره بررسی کنید و سپس تأیید کنید.");

    /// <summary>نمایش یک ردیف موجودی شمارش‌شده‌ی ذخیره‌شده</summary>
    public class InventoryCountItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public decimal CountedQty { get; set; }
        public bool IsConfirmed { get; set; }
    }

    /// <summary>نتیجه‌ی تایید نهایی (ارسال به ERP)</summary>
    public class ConfirmInventoryCountResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int ConfirmedItemsCount { get; set; }
    }

    /// <summary>نتیجه‌ی ایمپورت اکسل موجودی شمارش‌شده</summary>
    public class InventoryCountImportResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int TotalRowsRead { get; set; }
        public int SavedCount { get; set; }
        public IReadOnlyList<int> SavedItemIds { get; set; } = [];
    }
}
