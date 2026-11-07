namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// فروش یک کالای سپیدز در یک روز (تهران) و یک شعبه‌ی سپیدز، از گزارش «خلاصه فروش به تفکیک کالا»
    /// (SaleReview/ItemSalesSummaryList، فاکتورهای باطل‌شده بیرون). فقط خوانده و ذخیره می‌شود؛ هرگز به سپیدز یا ERP نوشته نمی‌شود.
    /// یکتا روی (SaleDate, SepidzBranchId, ItemNumber): دریافت دوباره‌ی همان روز و شعبه ردیف‌ها را به‌روز می‌کند (upsert).
    /// شعبه‌ی اپ ذخیره نمی‌شود؛ هنگام گزارش از جدول نگاشت شعب سپیدز (SepidzBranchMaps) خوانده می‌شود. مبالغ به ریال.
    /// </summary>
    public class SepidzItemSale
    {
        public int Id { get; set; }

        /// <summary>روز فروش (تقویم تهران)</summary>
        public DateOnly SaleDate { get; set; }

        public int SepidzBranchId { get; set; }

        /// <summary>کد کالای سپیدز (Number)</summary>
        public long ItemNumber { get; set; }

        /// <summary>عنوان کالا در سپیدز در لحظه‌ی دریافت</summary>
        public string ItemTitle { get; set; } = string.Empty;

        /// <summary>کد کالای انبار سپیدز (GoodsCode)</summary>
        public string GoodsCode { get; set; } = string.Empty;

        /// <summary>تعداد/مقدار فروخته‌شده (ItemQuantity) به واحد فروش همان کالا</summary>
        public decimal Quantity { get; set; }

        /// <summary>جمع ناخالص (TotalPrice = فی × مقدار)</summary>
        public decimal GrossTotal { get; set; }

        public decimal TotalDiscount { get; set; }

        public decimal TotalTax { get; set; }

        public decimal TotalService { get; set; }

        /// <summary>فروش خالص = ناخالص − تخفیف (بدون مالیات، سرویس و کرایه) — کشف زنده‌ی ۲۰۲۶-۱۰-۲۵</summary>
        public decimal NetSales { get; set; }

        public DateTime FetchedAt { get; set; } = DateTime.UtcNow;

        public string FetchedBy { get; set; } = string.Empty;

        public static decimal Net(decimal grossTotal, decimal totalDiscount) => grossTotal - totalDiscount;
    }
}
