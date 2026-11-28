using System.Text.Json;
using System.Text.Json.Serialization;

namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// نوع سندهای ERP که «گزارش وضعیت ERP» می‌شمارد (هر کدام یک مسیر GET فقط‌خواندنی با فیلتر تاریخ، اگر ERP داشته باشد).
    /// </summary>
    public enum ErpDocKind
    {
        /// <summary>receipts (OccuredOnFrom/Thru، IncludeItems)</summary>
        Receipts,
        /// <summary>issuances (همه‌ی انبارها؛ OccuredOnFrom/Thru، IncludeItems)</summary>
        Issuances,
        /// <summary>plans (DateFrom/Thru، IncludeItems)</summary>
        Plans,
        /// <summary>productions (OccuredOnFrom/Thru، IncludeItems)</summary>
        Productions,
        /// <summary>adjustments (OccuredOnFrom/Thru، IncludeItems)</summary>
        Adjustments,
        /// <summary>purchase-invoices (DateFrom/Thru)</summary>
        PurchaseInvoices,
        /// <summary>returned-purchase-invoices (DateFrom/Thru)</summary>
        ReturnedPurchaseInvoices,
        /// <summary>purchase-orders (DateFrom/Thru)</summary>
        PurchaseOrders,
        /// <summary>sales-items (OccuredOnFrom/Thru)</summary>
        SalesItems,
        /// <summary>requirements (ERP فیلتر بازه ندارد؛ بر اساس creationDate در اپ فیلتر می‌شود)</summary>
        Requirements
    }

    /// <summary>
    /// سرِ یک سند ERP برای شمارش (فیلدهای مشترک رسید، حواله، برنامه، سند تولید، تعدیل، صورتحساب، سفارش خرید، قلم فروش و نیازمندی).
    /// همه‌ی فیلدها nullable تا یک فیلد null/ناآشنا کل فهرست را خراب نکند؛ سطرها فقط شمرده می‌شوند (JsonElement).
    /// </summary>
    public class ErpDocHeader
    {
        public int Id { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Number { get; set; }
        /// <summary>رسید/حواله/سند تولید/تعدیل/قلم فروش</summary>
        public string? OccuredOn { get; set; }
        /// <summary>برنامه/صورتحساب/سفارش خرید</summary>
        public string? Date { get; set; }
        public string? CreationDate { get; set; }
        public int? Status { get; set; }
        public string? StatusName { get; set; }
        /// <summary>نیازمندی: statusTitle</summary>
        public string? StatusTitle { get; set; }
        public int? Purpose { get; set; }
        public string? PurposeTitle { get; set; }
        public int? FacilityId { get; set; }
        public string? FacilityTitle { get; set; }
        public int? SourceFacilityId { get; set; }
        public int? DestinationFacilityId { get; set; }
        public string? DestinationFacilityTitle { get; set; }
        /// <summary>تأمین‌کننده (صورتحساب: int، رسید: int?)</summary>
        public int? Supplier { get; set; }
        public string? SupplierName { get; set; }
        /// <summary>سفارش خرید</summary>
        public int? SupplierId { get; set; }
        public decimal? Total { get; set; }
        public string? MealTitle { get; set; }
        /// <summary>قلم فروش</summary>
        public int? BranchId { get; set; }
        /// <summary>سطرهای سند (null = ERP سطر نداد). فاز ۲: شناسه‌ی PFA و مقدار هر سطر از همین‌ها خوانده می‌شود (ErpDocLines).</summary>
        public List<JsonElement>? Items { get; set; }

        // ---------- فاز ۲ «گزارش وضعیت ERP» (افزودنی): شناسه‌های پیوند اسناد ----------
        // عدد رشته‌ای هم پذیرفته می‌شود تا یک فیلد ناآشنا کل فهرست را خراب نکند.

        /// <summary>رسید انتقال: شناسه‌ی حواله‌ی انتقال مبدأ</summary>
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? RelatedToInventoryTransactionId { get; set; }
        /// <summary>رسید خرید: سفارش خرید</summary>
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? PurchaseOrderId { get; set; }
        /// <summary>رسید تولید / حواله‌ی مصرف تولید: برنامه‌ی تولید</summary>
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? ProductionPlanId { get; set; }
        /// <summary>سند تولید: برنامه‌ی تولید</summary>
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? RelatedToPlanId { get; set; }
        /// <summary>برنامه: خط تولید</summary>
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? ProductionLineCode { get; set; }
        public string? ProductionLineDescription { get; set; }
        /// <summary>قلم فروش: PFA و مقدار (قلم فروش سطر ندارد)</summary>
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public int? ProductFeatureApplicabilityId { get; set; }
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public decimal? Qty { get; set; }
        /// <summary>قلم فروش: عنوان شعبه</summary>
        public string? BranchTitle { get; set; }
        /// <summary>صورتحساب خرید: رسیدهای متصل (از فهرست، یا از جزئیات purchase-invoices/{id})؛ null = معلوم نیست</summary>
        public List<ErpInvoiceInventoryTransaction>? InventoryTransactions { get; set; }
    }

    /// <summary>سندهای داخل بازه + تعداد سندهایی که تاریخشان خالی یا ناخوانا بود (شمرده نشدند)</summary>
    public class ErpDocList : List<ErpDocHeader>
    {
        public ErpDocList() { }
        public ErpDocList(IEnumerable<ErpDocHeader> items) : base(items) { }
        public int Undated { get; set; }
        public int InvalidRecords { get; set; }
    }

    /// <summary>یک BOM در boms/{date} با نوعش (فقط برای شمارش و پوشش).</summary>
    public class ErpBomInfo
    {
        public int Id { get; set; }
        public int ProductFeatureApplicabilityId { get; set; }
        public int? Type { get; set; }
        public int? Version { get; set; }
        public string? ApplyingDate { get; set; }
    }

    /// <summary>طرف حساب (parties): نوع حقوقی/حقیقی.</summary>
    public class ErpParty
    {
        public int Id { get; set; }
        public int? Type { get; set; }
        public string? TypeName { get; set; }
    }

    /// <summary>ردیف ساده‌ی داده‌ی پایه (دسته، بارکد، ویژگی کالا، واحد) — فقط شمارش و عنوان.</summary>
    public class ErpNamedItem
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Code { get; set; }
    }

    /// <summary>فهرست‌های داده‌ی پایه برای «گزارش وضعیت ERP».</summary>
    public enum ErpMasterKind
    {
        /// <summary>productcategries (املای خود ERP)</summary>
        Categories,
        /// <summary>barcodes (صفحه‌بندی‌شده)</summary>
        Barcodes,
        /// <summary>product-features (صفحه‌بندی‌شده)</summary>
        ProductFeatures,
        /// <summary>unit-of-measures</summary>
        Units
    }
}
