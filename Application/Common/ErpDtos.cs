namespace NSShemroonPricingApp.Application.Common
{
    // مدل‌های فقط-خواندنی پاسخ‌های ERP (Swagger: swagger (6).json). فقط فیلدهایی که لازم داریم.

    public class ErpProduct
    {
        public int Id { get; set; }
        public int Type { get; set; }
        public string? Code { get; set; }
        public string? Title { get; set; }
        public bool IsActive { get; set; } = true;
        public int UnitId { get; set; }
        public string? UnitTitle { get; set; }
    }

    public class ErpPfa
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string? ProductTitle { get; set; }
        public string? Title { get; set; }
        public string? Code { get; set; }
        public int UnitId { get; set; }
        public decimal UnitFactor { get; set; }
        public string? UnitTitle { get; set; }
    }

    public class ErpBom
    {
        public int Id { get; set; }
        public int ProductFeatureApplicabilityId { get; set; }
        /// <summary>رشته‌ی خام تاریخ ERP (ISO؛ برای مقایسه‌ی ترتیبی کافی است)</summary>
        public string? ApplyingDate { get; set; }
        public int Version { get; set; }
        public string? Title { get; set; }
        /// <summary>
        /// ERP واقعی در boms/{date} همیشه null برمی‌گرداند (آزمایش ۲۰۲۶-۱۰-۰۴)؛ اجزا از
        /// product-feature-applicabilities/{id}/boms/{date}/ingredients خوانده می‌شوند (PricingEngine).
        /// </summary>
        public List<ErpIngredient>? Ingredients { get; set; } = new();
    }

    public class ErpIngredient
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public decimal Qty { get; set; }
        public int UnitId { get; set; }
        public string? ProductTitle { get; set; }
        public string? UnitTitle { get; set; }
        public List<int>? ProductFeatureApplicabilities { get; set; }
    }

    public class ErpFacility
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? BranchTitle { get; set; }
    }

    public class ErpFinancialPeriod
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        /// <summary>رشته‌ی خام تاریخ ERP (ممکن است با Z یا بدون منطقه‌ی زمانی باشد)</summary>
        public string? StartDate { get; set; }
        public string? EndDate { get; set; }
        public int Status { get; set; }
    }

    public class ErpKardexItem
    {
        public long Id { get; set; }
        public string? TypeTitle { get; set; }
        /// <summary>رشته‌ی خام تاریخ ERP</summary>
        public string? OccuredOn { get; set; }
        public decimal? ProductQtyIn { get; set; }
        public decimal? ProductQtyOut { get; set; }
        public decimal? RunningQtyBalance { get; set; }
        public decimal? RunningAmountBalance { get; set; }
        public decimal? Fee { get; set; }
        public decimal? AverageFee { get; set; }
        public decimal? AmountIn { get; set; }
        public decimal? AmountOut { get; set; }
    }

    /// <summary>
    /// یک ردیف خلاصه‌ی کاردکس مالی دوره (financial-periods/{id}/financial-kardices): موجودی اول دوره‌ی هر کالا در یک انبار.
    /// </summary>
    public class ErpKardexSummary
    {
        public int ProductId { get; set; }
        public int FacilityId { get; set; }
        public string? ProductTitle { get; set; }
        public decimal? InitialQty { get; set; }
        public decimal? InitialFee { get; set; }
    }

    /// <summary>
    /// یک ردیف موجودی انبار (GET inventory-items?FacilityId=&amp;IsActive=true&amp;Date=) — فقط فیلدهای لازم.
    /// onHandQty همان عددی است که ERP می‌دهد (به واحد unitTitle همین ردیف).
    /// </summary>
    public class ErpInventoryItem
    {
        public int? Id { get; set; }
        public int? FacilityId { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("productFeatureApplicabilityId")]
        public int? PfaId { get; set; }
        public int? ProductId { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("productFeatureApplicabilityTitle")]
        public string? PfaTitle { get; set; }
        public string? ProductTitle { get; set; }
        public decimal? OnHandQty { get; set; }
        public int? UnitId { get; set; }
        public string? UnitTitle { get; set; }
        public decimal? UnitFactor { get; set; }
        public string? CategoryTitle { get; set; }
        public bool IsActive { get; set; } = true;
        /// <summary>میانگین قیمت ردیف (فاز ۲ «گزارش وضعیت ERP»: ردیف با میانگین صفر)؛ null = ERP نداد</summary>
        [System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)]
        public decimal? AveragePrice { get; set; }
    }

    /// <summary>
    /// سرفاکتور خرید (GET purchase-invoices، صفحه‌بندی‌شده). فقط status == 2 («تایید شده») در قیمت اثر دارد.
    /// پاسخ واقعی lastModified ندارد (۲۰۲۶-۱۰-۰۴)؛ برای تشخیص تغییر از status/date/total/creationDate (+ lastModifiedOn اگر بیاید) استفاده می‌شود.
    /// </summary>
    public class ErpPurchaseInvoiceHeader
    {
        public int Id { get; set; }
        /// <summary>رشته‌ی خام تاریخ فاکتور</summary>
        public string? Date { get; set; }
        public int Status { get; set; }
        public string? StatusName { get; set; }
        public string? CreationDate { get; set; }
        public string? LastModifiedOn { get; set; }
        public decimal? Total { get; set; }
    }

    /// <summary>جزئیات یک فاکتور خرید (GET purchase-invoices/{id}).</summary>
    public class ErpPurchaseInvoice : ErpPurchaseInvoiceHeader
    {
        public List<ErpPurchaseInvoiceItem>? Items { get; set; }
        /// <summary>رسیدهای انبار متصل به فاکتور (در سطح فاکتور، نه سطر)</summary>
        public List<ErpInvoiceInventoryTransaction>? InventoryTransactions { get; set; }
    }

    public class ErpPurchaseInvoiceItem
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public int ProductFeatureApplicabilityId { get; set; }
        public decimal Qty { get; set; }
        public int UnitId { get; set; }
        /// <summary>فی به ازای واحد سطر (unitId)، بدون مالیات</summary>
        public decimal Fee { get; set; }
    }

    public class ErpInvoiceInventoryTransaction
    {
        public long InventoryTransactionId { get; set; }
        public string? ReferenceNo { get; set; }
    }

    /// <summary>
    /// یک گردش قلم موجودی (GET inventory-items/{id}/transactions). ERP جدیدترین را اول می‌دهد.
    /// InventoryItemTransactionType: +1 ورود، −1 خروج. Purpose: خرید / انتقال / تولید / انبارگردانی.
    /// </summary>
    public class ErpInventoryTransaction
    {
        public int InventoryItemTransactionType { get; set; }
        public string? Purpose { get; set; }
        public string? ReferenceNo { get; set; }
        public string? OccuredOn { get; set; }
        public string? CreationDate { get; set; }
        /// <summary>زمان ثبت قطعی در ERP؛ ERP مانده را به همین ترتیب حساب می‌کند (ترتیب پیمایش)</summary>
        public string? ApplyingDate { get; set; }
        public decimal Qty { get; set; }
        public decimal? Remaining { get; set; }
    }

    /// <summary>
    /// سرحواله‌ی انبار (GET issuances?FacilityId=، صفحه‌بندی‌شده). حواله‌ی انتقال در ERP واقعی: purpose = 7 «انتقال»،
    /// status = 2 «تایید شده»، destinationFacilityId = انبار مقصد. فقط خوانده می‌شود.
    /// </summary>
    public class ErpIssuanceHeader
    {
        public int Id { get; set; }
        public string? ReferenceNo { get; set; }
        /// <summary>رشته‌ی خام تاریخ ERP</summary>
        public string? OccuredOn { get; set; }
        public int Status { get; set; }
        public string? StatusName { get; set; }
        public int Purpose { get; set; }
        public string? PurposeTitle { get; set; }
        /// <summary>انبار مبدأ، اگر ERP بدهد (در نمونه‌ی واقعی نیست؛ فیلتر FacilityId خود ERP مبناست)</summary>
        public int? FacilityId { get; set; }
        public int? DestinationFacilityId { get; set; }
        public string? DestinationFacilityTitle { get; set; }
        public string? Description { get; set; }
    }

    /// <summary>جزئیات یک حواله (GET issuances/{id}). unitPrice سطرها در ERP «0» است و خوانده نمی‌شود.</summary>
    public class ErpIssuance : ErpIssuanceHeader
    {
        public List<ErpIssuanceItem>? Items { get; set; }
    }

    public class ErpIssuanceItem
    {
        public int ProductFeatureApplicabilityId { get; set; }
        public string? ProductFeatureApplicabilityTitle { get; set; }
        /// <summary>مقدار به واحد unitId همین سطر</summary>
        public decimal Qty { get; set; }
        public int UnitId { get; set; }
        public string? UnitTitle { get; set; }
        public int RowNo { get; set; }
    }

    /// <summary>یک گزینه‌ی enum در ERP (GET enums/{name}): code، title، isActive.</summary>
    public class ErpEnumOption
    {
        public int Code { get; set; }
        public string? Title { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public static class ErpIssuancePurposes
    {
        /// <summary>«انتقال»</summary>
        public const int Transfer = 7;
        /// <summary>«ملزومات مصرفی» — مصرف غذای پرسنلی در مرکز (ثابت در کد؛ از تنظیمات قابل تغییر نیست)</summary>
        public const int Consumables = 10;
        public const string ConsumablesTitle = "ملزومات مصرفی";
    }

    public static class ErpIssuanceStatuses
    {
        /// <summary>«تایید شده»</summary>
        public const int Approved = 2;
    }

    /// <summary>داده‌های پایه‌ی یک اجرای قیمت‌گذاری که یک‌بار از ERP خوانده می‌شود.</summary>
    public class PricingCatalog
    {
        public List<ErpProduct> Products { get; set; } = new();
        public List<ErpPfa> Pfas { get; set; } = new();
        public List<ErpBom> Boms { get; set; } = new();
        public List<ErpFinancialPeriod> Periods { get; set; } = new();
    }
}
