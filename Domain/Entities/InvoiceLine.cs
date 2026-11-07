namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// یک قلم فاکتور شعبه. کد، عنوان، نوع، واحد و بهای واحد از ردیف snapshot همان لحظه کپی شده‌اند (تغییرناپذیر).
    /// </summary>
    public class InvoiceLine
    {
        public int Id { get; set; }

        public int InvoiceId { get; set; }

        /// <summary>شماره‌ی ردیف در فاکتور (از ۱)</summary>
        public int RowNo { get; set; }

        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;

        /// <summary>raw / semi / final</summary>
        public string Kind { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        /// <summary>مقدار (به واحد Unit)</summary>
        public decimal Qty { get; set; }

        /// <summary>بهای واحد نهایی (ریال) = round(BaseUnitPrice × (1 + MarkupPct/100)) — همان مبلغ چاپ و فاکتور شعبه</summary>
        public decimal UnitPrice { get; set; }

        /// <summary>
        /// بهای واحد پایه (ریال) از snapshot به روش فاکتور، پیش از افزایش. داخلی: فقط Admin و Finance (جزئیات و اکسل)؛
        /// در چاپ A5 و فاکتور شعبه نمایش داده نمی‌شود.
        /// </summary>
        public decimal BaseUnitPrice { get; set; }

        /// <summary>درصد افزایش قیمت این قلم (۰ تا ۱۰۰۰؛ پیش‌فرض ۰). داخلی، مثل BaseUnitPrice.</summary>
        public decimal MarkupPct { get; set; }

        /// <summary>round(UnitPrice × Qty) به ریال</summary>
        public decimal LineTotal { get; set; }

        /// <summary>قیمت این قلم در snapshot «ناقص» بود</summary>
        public bool Incomplete { get; set; }

        /// <summary>موجودی انبار مرکزی در تاریخ ارسال، لحظه‌ی صدور (فقط برای اطلاع؛ null = در موجودی نبود)</summary>
        public decimal? StockAtIssue { get; set; }

        /// <summary>
        /// منبع بهای پایه: snapshot / manual_item / manual_line (InvoicePriceSources)؛ null = اقلام قبل از «قیمت دستی» (snapshot).
        /// </summary>
        public string? PriceSource { get; set; }

        /// <summary>ردیف ManualItemPrice وقتی PriceSource = manual_item</summary>
        public int? ManualPriceId { get; set; }
    }
}
