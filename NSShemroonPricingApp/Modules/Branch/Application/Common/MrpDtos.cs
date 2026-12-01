namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// یک ردیف موجودی که از ERP برمی‌گردد (GET /inventory-items).
    /// </summary>
    public class ErpInventoryItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal OnHandQty { get; set; }
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;

        // اختیاری (افزوده‌ی سفارش‌گذاری، ۲۰۲۶-۱۰-۲۱): از همان ردیف inventory-items / active-items اگر ERP فرستاد
        public int? CategoryId { get; set; }
        public string? CategoryTitle { get; set; }
        public int? ProductType { get; set; }
        public string? ProductTypeTitle { get; set; }
    }

    /// <summary>
    /// یک ردیف جدول «کالاهای انبار شعبه» در صفحه‌ی MRP: کالای انبار شعبه در ERP (یا کالایی که Safety
    /// ذخیره‌شده دارد ولی دیگر در لیست ERP نیست، با InErp=false و موجودی ۰).
    /// </summary>
    public class MrpItemRowDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal OnHandQty { get; set; }
        /// <summary>Safety Stock ذخیره‌شده‌ی فعال؛ null = تنظیم نشده</summary>
        public decimal? SafetyStockQty { get; set; }
        public bool InErp { get; set; } = true;
    }

    /// <summary>
    /// پاسخ GET /api/branch/Mrp/items.
    /// </summary>
    public class MrpItemsResultDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public int ErpItemCount { get; set; }
        public List<MrpItemRowDto> Items { get; set; } = new();
    }

    /// <summary>
    /// نتیجه‌ی اجرای MRP برای یک کالای مشخص.
    /// </summary>
    public class MrpResultItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal SafetyStockQty { get; set; }
        public decimal OnHandQty { get; set; }
        public decimal ShortageQty { get; set; }
        public int UnitId { get; set; }
    }

    /// <summary>
    /// نتیجه‌ی محاسبه‌ی MRP (بدون صدور حواله؛ فقط ذخیره‌ی پیش‌نویس).
    /// </summary>
    public class MrpRunResultDto
    {
        public int CalculationId { get; set; }
        public List<MrpResultItemDto> ShortageItems { get; set; } = new();
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// نتیجه‌ی صدور حواله برای یک محاسبه‌ی MRP قبلی.
    /// </summary>
    public class IssueMrpResultDto
    {
        public bool Success { get; set; }
        public string? IssuanceReferenceNo { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}