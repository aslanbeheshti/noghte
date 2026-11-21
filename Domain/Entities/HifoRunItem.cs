namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// یک ردیف اجرای HIFO: ماده اولیه (سه قیمت و قیمت انتخابی) یا کالای BOM‌دار (HIFO از BOM تا مواد اولیه).
    /// مبالغ به ریال و به ازای واحد پایه‌ی کالا (همان مبنای PricingEngine.UnitBasis).
    /// </summary>
    public class HifoRunItem
    {
        public int Id { get; set; }

        public int HifoRunId { get; set; }

        public int PfaId { get; set; }
        public int ProductId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;

        /// <summary>raw / semi / final</summary>
        public string Kind { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        /// <summary>آخرین قیمت خرید (برای کالای BOM‌دار: جمع BOM با آخرین قیمت، فقط برای مقایسه)</summary>
        public decimal? LastPrice { get; set; }

        /// <summary>میانگین متحرک (برای کالای BOM‌دار همان ستون قیمت‌گذاری روز، فقط برای مقایسه)</summary>
        public decimal? AvgPrice { get; set; }

        /// <summary>میانگین وزنی ۳ خرید آخر (فقط ماده اولیه)</summary>
        public decimal? Last3Price { get; set; }

        /// <summary>تعداد خریدهای به‌کاررفته در Last3Price</summary>
        public int? Last3Count { get; set; }

        /// <summary>قیمت انتخابی HIFO</summary>
        public decimal? HifoPrice { get; set; }

        /// <summary>last / avg / last3 / bom؛ null = هیچ قیمتی نبود</summary>
        public string? HifoSource { get; set; }

        /// <summary>HIFO ناقص است (جزئی بی‌قیمت، حلقه، یا ماده اولیه بی‌قیمت)</summary>
        public bool Incomplete { get; set; }

        /// <summary>هشدارهای HIFO ردیف، هر هشدار در یک خط</summary>
        public string Warnings { get; set; } = string.Empty;

        /// <summary>درخت هزینه (JSON) با ستون‌های HIFO</summary>
        public string DetailJson { get; set; } = string.Empty;

        /// <summary>
        /// افزودنی (هزینه‌ی کانال، فاز B): گروه‌های هزینه‌ی ردیف‌های سطح اول BOM به شکل فشرده‌ی [{"p":bool,"m":mask,"c":unitCost}]
        /// (p = بسته‌بندی، m = ماسک کانال‌ها با ۰ = همه، c = بهای واحد). فقط کالای BOM‌دار؛ null = اجرای ذخیره‌شده پیش از این قابلیت
        /// (گزارش کانال برای آن روز «دوباره محاسبه کنید» نشان می‌دهد).
        /// </summary>
        public string? ChannelCostJson { get; set; }
    }
}
