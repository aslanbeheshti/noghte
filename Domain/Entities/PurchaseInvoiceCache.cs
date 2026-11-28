namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// کش جزئیات یک فاکتور خرید ERP (کلید = شناسه‌ی فاکتور در ERP). جزئیات فقط وقتی دوباره خوانده می‌شود که
    /// فاکتور جدید باشد یا امضای سرفاکتور (وضعیت، تاریخ، مبلغ، ...) عوض شده باشد. فقط خواندنی از ERP.
    /// </summary>
    public class PurchaseInvoiceCache
    {
        /// <summary>شناسه‌ی فاکتور در ERP (identity نیست)</summary>
        public int Id { get; set; }

        public DateOnly? InvoiceDate { get; set; }
        public int Status { get; set; }

        /// <summary>نسخهٔ مبنای قیمت و امضای سرفاکتور برای تشخیص نیاز به بازخوانی.</summary>
        public string Signature { get; set; } = string.Empty;

        /// <summary>شماره‌ی رسیدهای انبار متصل (referenceNo)، با «,» جدا شده</summary>
        public string ReferenceNos { get; set; } = string.Empty;

        public DateTime FetchedAt { get; set; } = DateTime.UtcNow;

        public List<PurchaseInvoiceCacheLine> Lines { get; set; } = new();
    }

    public class PurchaseInvoiceCacheLine
    {
        public long Id { get; set; }
        public int PurchaseInvoiceCacheId { get; set; }
        public int PfaId { get; set; }
        public decimal Qty { get; set; }
        public int UnitId { get; set; }
        /// <summary>فی خالص به ازای واحد سطر (UnitId)، پس از تخفیف و بدون مالیات.</summary>
        public decimal Fee { get; set; }
    }
}
