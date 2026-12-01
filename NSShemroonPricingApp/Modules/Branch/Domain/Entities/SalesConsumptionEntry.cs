namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// مقدار مصرف یک ماده‌ی اولیه در یک شعبه در یک روز، حاصل از شکست BOM فروش واقعی همان روز
    /// (با همان مکانیزم شکست BOM موجود برای «پیش‌بینی فروش»).
    /// </summary>
    public class SalesConsumptionEntry
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        /// <summary>شناسه‌ی ماده‌ی اولیه‌ی مصرف‌شده (برگ درخت شکست BOM)</summary>
        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        /// <summary>نام واحد اندازه‌گیری (از ERP)</summary>
        public string UnitTitle { get; set; } = string.Empty;

        /// <summary>شناسه‌ی دسته‌بندی کالا در ERP (گروه کالا)</summary>
        public int? CategoryId { get; set; }

        /// <summary>نام دسته‌بندی کالا</summary>
        public string? CategoryTitle { get; set; }

        /// <summary>شناسه‌ی محصول در ERP (دسته کالا)</summary>
        public int? ProductId { get; set; }

        /// <summary>نام محصول در ERP</summary>
        public string? ProductTitle { get; set; }

        public DateOnly ConsumptionDate { get; set; }

        public decimal ConsumedQty { get; set; }

        /// <summary>آیا این ردیف به‌خاطر استثنای شعبه‌ی ایرانی (کالای نیمه‌ساخته) زودتر متوقف شده</summary>
        public bool IsSemiFinishedException { get; set; }

        public DateTime CalculatedAt { get; set; } = DateTime.UtcNow;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
