namespace NSSemroonBranchApp.Application.Common
{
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
        public List<InventoryCountItemInputDto> Items { get; set; } = new();
    }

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
    }
}