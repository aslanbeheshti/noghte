namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// یک ردیف کالای شمارش‌شده برای ثبت در تصحیح موجودی.
    /// </summary>
    public class InventoryCorrectionItemDto
    {
        public int ItemId { get; set; }
        public int UnitId { get; set; }
        public decimal CountedQty { get; set; }
    }

    /// <summary>
    /// درخواست ثبت تصحیح موجودی (مرحله۱ فرایند۱).
    /// </summary>
    public class RunInventoryCorrectionRequest
    {
        public DateOnly WorkingDate { get; set; }
        public List<InventoryCorrectionItemDto> Items { get; set; } = new();
    }

    /// <summary>
    /// نتیجه‌ی ثبت تصحیح موجودی.
    /// </summary>
    public class InventoryCorrectionResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}