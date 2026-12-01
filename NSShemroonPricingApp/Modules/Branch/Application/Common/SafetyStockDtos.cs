namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// درخواست ثبت/به‌روزرسانی Safety Stock یک کالا برای یک شعبه.
    /// </summary>
    public class SaveSafetyStockRequest
    {
        public int FacilityId { get; set; }
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal MinimumQty { get; set; }
    }

    /// <summary>
    /// نمایش یک ردیف Safety Stock برای برگرداندن به کاربر.
    /// </summary>
    public class SafetyStockItemDto
    {
        public int Id { get; set; }
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal MinimumQty { get; set; }
        public bool IsActive { get; set; }
    }

    /// <summary>
    /// ذخیره‌ی گروهی Safety Stock از جدول صفحه‌ی MRP (POST /api/branch/SafetyStock/bulk).
    /// FacilityId روی بدنه است تا FacilityScope آن را بررسی کند.
    /// </summary>
    public class SaveSafetyStockBulkRequest
    {
        public int FacilityId { get; set; }
        public List<SafetyStockBulkItem>? Items { get; set; }
    }

    /// <summary>
    /// یک ردیف ذخیره‌ی گروهی؛ MinimumQty = null یعنی پاک‌کردن (غیرفعال‌سازی ردیف ذخیره‌شده).
    /// </summary>
    public class SafetyStockBulkItem
    {
        public int ItemId { get; set; }
        public string? ItemName { get; set; }
        public decimal? MinimumQty { get; set; }
    }

    public class SafetyStockBulkResultDto
    {
        public string Message { get; set; } = string.Empty;
        public int SavedCount { get; set; }
        public int ClearedCount { get; set; }
        public int UnchangedCount { get; set; }
    }
}