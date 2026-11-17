namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// فروش یک کالای سپیدز در یک روز (تهران)، یک شعبه‌ی سپیدز و یک «روش فروش» سپیدز (SaleMethodTitle)، از گزارش «مرور فروش»
    /// (ردیف‌های فاکتور جوین‌شده با فاکتور روی کد فاکتور؛ باطل‌شده‌ها بیرون). فقط خوانده و ذخیره می‌شود؛ هرگز به سپیدز یا ERP نوشته نمی‌شود.
    /// یکتا روی (SaleDate, SepidzBranchId, ItemNumber, SaleMethodTitle). دریافت دوباره‌ی یک روز، ردیف‌های همان روز و شعبه را
    /// حذف و دوباره درج می‌کند. روش فروش → کانال ERP با تنظیم «SepidzChannelMap» (هنگام گزارش، نه ذخیره).
    /// جدول جدا از <see cref="SepidzItemSale"/> است و هیچ عددی از فودکاست فعلی را تغییر نمی‌دهد. مبالغ به ریال.
    /// </summary>
    public class SepidzItemChannelSale
    {
        /// <summary>ردیف کالایی که فاکتورش در همان روز و شعبه پیدا نشد</summary>
        public const string UnknownMethod = "نامشخص";

        public int Id { get; set; }

        public DateOnly SaleDate { get; set; }

        public int SepidzBranchId { get; set; }

        /// <summary>کد کالای سپیدز (ItemNumber = Number گزارش فروش کالا)</summary>
        public long ItemNumber { get; set; }

        public string GoodsCode { get; set; } = string.Empty;

        public string ItemTitle { get; set; } = string.Empty;

        /// <summary>روش فروش سپیدز (SaleMethodTitle فاکتور) یا «نامشخص»</summary>
        public string SaleMethodTitle { get; set; } = string.Empty;

        public decimal Quantity { get; set; }

        /// <summary>جمع ناخالص (TotalPrice)</summary>
        public decimal GrossTotal { get; set; }

        public decimal TotalDiscount { get; set; }

        public decimal TotalTax { get; set; }

        public decimal TotalService { get; set; }

        /// <summary>فروش خالص = ناخالص − تخفیف (همان <see cref="SepidzItemSale.Net"/>)</summary>
        public decimal NetSales { get; set; }

        public DateTime FetchedAt { get; set; } = DateTime.UtcNow;

        public string FetchedBy { get; set; } = string.Empty;
    }
}
