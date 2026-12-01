namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// قیمت یک محصول نیمه‌ساخته/نهایی (یک PFA دارای BOM) در یک snapshot روزانه.
    /// مبالغ به ازای هر واحد پایه‌ی محصول (جمع BOM ÷ unitFactor، PricingEngine.UnitBasis) و به ریال (واحد پول ERP) هستند.
    /// </summary>
    public class PriceSnapshotItem
    {
        public int Id { get; set; }

        public int PriceSnapshotId { get; set; }

        public int PfaId { get; set; }
        public int ProductId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;

        /// <summary>raw / semi / final</summary>
        public string Kind { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        /// <summary>بهای تمام‌شده به روش آخرین قیمت خرید (null یعنی هیچ جزئی قیمت نداشت)</summary>
        public decimal? LastPrice { get; set; }

        /// <summary>بهای تمام‌شده به روش میانگین متحرک دوره در انبار مبنا</summary>
        public decimal? AvgPrice { get; set; }

        /// <summary>اجزای هزینه — فاز ۱ غیرفعال، همیشه ۰</summary>
        public decimal Waste { get; set; }
        public decimal Overhead { get; set; }
        public decimal Labor { get; set; }

        /// <summary>برخی اجزا آخرین قیمت خرید نداشتند (جمع ناقص است)</summary>
        public bool IncompleteLast { get; set; }

        /// <summary>برخی اجزا میانگین متحرک نداشتند (جمع ناقص است)</summary>
        public bool IncompleteAvg { get; set; }

        /// <summary>هشدارهای ردیف، هر هشدار در یک خط</summary>
        public string Warnings { get; set; } = string.Empty;

        /// <summary>درخت هزینه (JSON) برای نمایش جزئیات</summary>
        public string DetailJson { get; set; } = string.Empty;
    }
}
