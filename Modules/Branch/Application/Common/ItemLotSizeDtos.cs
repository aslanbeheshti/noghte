namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>یک ردیف صفحه‌ی «لات سایز کالاها»: کالای کاتالوگ ERP (فقط خواندنی) + لات ذخیره‌شده.</summary>
    public class ItemLotSizeRowDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        /// <summary>کد کالا در ERP (اگر فرستاد)</summary>
        public string? Code { get; set; }
        public string? UnitTitle { get; set; }
        public int? ProductType { get; set; }
        public string? ProductTypeTitle { get; set; }
        public int? CategoryId { get; set; }
        public string? CategoryTitle { get; set; }
        /// <summary>لات سایز به واحد سفارش کالا؛ null = بدون لات</summary>
        public decimal? LotSize { get; set; }
        public DateTime? LotUpdatedAt { get; set; }
        /// <summary>false = لات ذخیره شده ولی کالا در کاتالوگ خوانده‌شده‌ی ERP نیست</summary>
        public bool InCatalog { get; set; } = true;
    }

    public class ItemLotSizeCatalogDto
    {
        public List<ItemLotSizeRowDto> Items { get; set; } = new();
        /// <summary>true = کاتالوگ ERP کامل خوانده نشد (فهرست ممکن است ناقص باشد)</summary>
        public bool Partial { get; set; }
        public int LotCount { get; set; }
    }

    /// <summary>ادمین کل: تعیین یا پاک کردن لات یک کالا. LotSize = null یعنی پاک کردن.</summary>
    public class SetItemLotSizeRequest
    {
        public int ItemId { get; set; }
        public decimal? LotSize { get; set; }
    }

    public class SetItemLotSizeResultDto
    {
        public int ItemId { get; set; }
        public decimal? LotSize { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class ItemLotSizeImportErrorDto
    {
        public int Row { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>نتیجه‌ی ورود اکسل لات سایز: ردیف‌های معتبر ذخیره، ردیف‌های نامعتبر جدا گزارش می‌شوند.</summary>
    public class ItemLotSizeImportResultDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int TotalRowsRead { get; set; }
        public int SavedCount { get; set; }
        public int UnchangedCount { get; set; }
        /// <summary>ردیف‌های «حذف» که لات موجودی را برداشتند</summary>
        public int ClearedCount { get; set; }
        public List<ItemLotSizeImportErrorDto> Errors { get; set; } = new();
    }

    /// <summary>یک کالای ردشده در اعتبارسنجی لات سفارش (پاسخ ۴۰۰ not_lot_multiple).</summary>
    public class LotViolationDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal Qty { get; set; }
        public decimal LotSize { get; set; }
        /// <summary>نزدیک‌ترین مضرب بالاتر (پیشنهاد)</summary>
        public decimal SuggestedQty { get; set; }
    }
}
