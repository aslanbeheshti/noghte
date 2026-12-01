namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// فروش واقعی یک کالا در یک شعبه در یک تاریخ مشخص (ورودی اکسل از سامانه‌ی سپیدز).
    /// پایه‌ی محاسبه‌ی ماژول «محاسبات فروش» است.
    /// </summary>
    public class SalesActualEntry
    {
        public int Id { get; set; }

        /// <summary>شناسه‌ی شعبه (FacilityIds)</summary>
        public int FacilityId { get; set; }

        /// <summary>شناسه‌ی کالا در ERP (PFA id)</summary>
        public int ItemId { get; set; }

        /// <summary>نام کالا (برای نمایش راحت‌تر، بدون نیاز به کوئری مجدد از ERP)</summary>
        public string ItemName { get; set; } = string.Empty;

        /// <summary>تاریخی که این فروش برای آن ثبت شده</summary>
        public DateOnly SaleDate { get; set; }

        /// <summary>تعداد فروخته‌شده</summary>
        public decimal QtySold { get; set; }

        /// <summary>قیمت واحد در زمان فروش</summary>
        public decimal Price { get; set; }

        /// <summary>شناسه‌ی واحد اندازه‌گیری (از ERP)</summary>
        public int UnitId { get; set; }

        /// <summary>نام واحد اندازه‌گیری (از ERP)</summary>
        public string UnitTitle { get; set; } = string.Empty;

        /// <summary>شناسه‌ی دسته‌بندی کالا در ERP (گروه کالا)</summary>
        public int? CategoryId { get; set; }

        /// <summary>نام دسته‌بندی کالا (ممکن است خالی بماند — ERP همیشه اسم دسته را برای همه‌ی کالاها نمی‌دهد)</summary>
        public string? CategoryTitle { get; set; }

        /// <summary>شناسه‌ی محصول در ERP (دسته کالا)</summary>
        public int? ProductId { get; set; }

        /// <summary>نام محصول در ERP</summary>
        public string? ProductTitle { get; set; }

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
