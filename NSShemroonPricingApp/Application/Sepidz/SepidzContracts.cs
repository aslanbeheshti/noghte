namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>
    /// خطای ارتباط با سپیدز با پیام فارسی قابل نمایش. پیام هرگز آدرس سرور، توکن یا رمز را ندارد.
    /// StatusCode = 0 یعنی پاسخی نرسید (شبکه/timeout).
    /// </summary>
    public class SepidzException : Exception
    {
        public int StatusCode { get; }

        public SepidzException(string message, int statusCode = 0, Exception? inner = null) : base(message, inner)
        {
            StatusCode = statusCode;
        }
    }

    public class SepidzBranch
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    /// <summary>یک ردیف گزارش «مقایسه فروش شعب» سپیدز برای یک روز.</summary>
    public class SepidzBranchSale
    {
        public int BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public decimal PayableTotal { get; set; }
        public decimal TotalTax { get; set; }
        public decimal TotalShippingCost { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalDebit { get; set; }
        public int InvoiceCount { get; set; }
    }

    /// <summary>
    /// یک ردیف گزارش «خلاصه فروش به تفکیک کالا» سپیدز (SaleReview/ItemSalesSummaryList) برای یک روز و یک شعبه.
    /// کشف زنده‌ی ۲۰۲۶-۱۰-۲۵: TotalPrice = UnitPrice × ItemQuantity (ناخالص، قبل از تخفیف)؛
    /// TotalPriceInclServiceInclTax = TotalPrice − TotalDiscount + TotalService + TotalTax؛ PayableTotal سهم کرایه را هم دارد.
    /// پس فروش خالص کالا (بدون مالیات، سرویس و کرایه) = TotalPrice − TotalDiscount (<see cref="Net"/>).
    /// </summary>
    public class SepidzItemSaleRow
    {
        /// <summary>کد کالای سپیدز (Number)؛ ۰ = کد نداشت/نامعتبر بود (ذخیره نمی‌شود، فقط در هشدار شمرده می‌شود)</summary>
        public long Number { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        /// <summary>کد کالای انبار (GoodsCode) — برای پیشنهاد اتصال به کد کالای ERP</summary>
        public string GoodsCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        /// <summary>TotalPrice: ناخالص (فی × مقدار)</summary>
        public decimal GrossTotal { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTax { get; set; }
        public decimal TotalService { get; set; }

        public decimal Net => GrossTotal - TotalDiscount;
    }

    /// <summary>
    /// یک فاکتور گزارش «مرور فروش» سپیدز (SaleReview/InvoiceSalesSummaryList) برای یک روز و یک شعبه —
    /// فقط آنچه برای «فروش کالا به تفکیک کانال» لازم است: کد فاکتور و روش فروش (SaleMethodTitle). کشف زنده‌ی ۲۰۲۶-۱۱-۱۷.
    /// </summary>
    public class SepidzInvoiceRow
    {
        /// <summary>کد فاکتور (Code)؛ با InvoiceCode ردیف‌های کالای فاکتور جوین می‌شود</summary>
        public string Code { get; set; } = string.Empty;
        /// <summary>روش فروش سپیدز (مثل «اسنپ فود»، «سالن»، «مشترکین»)</summary>
        public string SaleMethodTitle { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
    }

    /// <summary>
    /// یک ردیف کالای فاکتور از «مرور فروش» سپیدز (SaleReview/InvoiceItemSalesSummaryList) برای یک روز و یک شعبه.
    /// همان فرمول فروش خالص <see cref="SepidzItemSaleRow"/>: TotalPrice − TotalDiscount.
    /// </summary>
    public class SepidzInvoiceLineRow
    {
        /// <summary>کد کالای سپیدز (ItemNumber)؛ ۰ = نامعتبر (ذخیره نمی‌شود)</summary>
        public long ItemNumber { get; set; }
        public string InvoiceCode { get; set; } = string.Empty;
        public string ItemTitle { get; set; } = string.Empty;
        public string GoodsCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        /// <summary>ناخالص = بیشینه‌ی (UnitPrice × Quantity، TotalPrice): TotalPrice این گزارش بعد از تخفیف ردیف و با افزودنی است — کشف زنده‌ی ۲۰۲۶-۱۱-۱۷</summary>
        public decimal GrossTotal { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTax { get; set; }
        public decimal TotalService { get; set; }

        public decimal Net => GrossTotal - TotalDiscount;
    }

    /// <summary>
    /// کلاینت فقط‌خواندنی سپیدز. فقط این فراخوانی‌ها مجازند (هیچ نوشتنی): فهرست کاربران فرم ورود و ورود،
    /// فهرست شعب، سال مالی، گزارش «مقایسه فروش شعب»، خروج. توکن در خود نمونه کش می‌شود؛ روی ۴۰۱ یک‌بار دوباره وارد می‌شود.
    /// </summary>
    public interface ISepidzClient : IAsyncDisposable
    {
        Task LoginAsync(CancellationToken ct = default);
        /// <summary>فهرست شعب سپیدز (همان فهرست فرم ورود؛ بدون نیاز به ورود)</summary>
        Task<List<SepidzBranch>> GetBranchesAsync(CancellationToken ct = default);
        /// <summary>فروش همه‌ی شعب در یک روز تهران (همه‌ی صفحه‌ها)</summary>
        Task<List<SepidzBranchSale>> GetBranchSalesAsync(DateOnly day, CancellationToken ct = default);
        /// <summary>«خلاصه فروش به تفکیک کالا» یک روز تهران برای یک شعبه‌ی سپیدز (همه‌ی صفحه‌ها؛ فاکتورهای باطل‌شده بیرون)</summary>
        Task<List<SepidzItemSaleRow>> GetItemSalesAsync(DateOnly day, int sepidzBranchId, CancellationToken ct = default);
        /// <summary>فاکتورهای «مرور فروش» یک روز تهران برای یک شعبه (همه‌ی صفحه‌ها؛ باطل‌شده‌ها بیرون) — برای روش فروش هر فاکتور</summary>
        Task<List<SepidzInvoiceRow>> GetInvoiceSalesAsync(DateOnly day, int sepidzBranchId, CancellationToken ct = default);
        /// <summary>ردیف‌های کالای فاکتورهای «مرور فروش» یک روز تهران برای یک شعبه (همه‌ی صفحه‌ها؛ باطل‌شده‌ها بیرون)</summary>
        Task<List<SepidzInvoiceLineRow>> GetInvoiceItemSalesAsync(DateOnly day, int sepidzBranchId, CancellationToken ct = default);
        /// <summary>خروج (اگر وارد شده بود)؛ خطا را نادیده می‌گیرد</summary>
        Task LogoutAsync(CancellationToken ct = default);
    }

    public interface ISepidzClientFactory
    {
        ISepidzClient Create(SepidzConnection connection);
    }
}
