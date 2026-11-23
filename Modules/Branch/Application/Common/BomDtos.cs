namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// یک ماده‌ی خام از پاسخ GET /product-feature-applicabilities/{id}/boms/{date}/ingredients
    /// </summary>
    public class BomIngredientRawDto
    {
        public int ProductId { get; set; } // در واقع شناسه‌ی دسته‌کالا
        public string ProductTitle { get; set; } = string.Empty;
        public decimal Qty { get; set; }
        public int UnitId { get; set; }

        /// <summary>کانال‌های فروش ردیف (salesChannels در ERP)؛ خالی = همه‌ی کانال‌ها (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public List<int> SalesChannels { get; set; } = new();

        /// <summary>
        /// کد واریانت‌های ردیف (productFeatureApplicabilities در ERP؛ مثلاً ["1012001"])؛ برای «کالاهای حذف‌شده از BOM» (افزوده‌ی ۲۰۲۶-۱۱-۲۳)
        /// </summary>
        public List<string> PfaCodes { get; set; } = new();
    }

    /// <summary>
    /// نتیجه‌ی جست‌وجوی PFA واقعی از روی شناسه‌ی دسته‌کالا (GET /product-feature-applicabilities?ProductId=...)
    /// </summary>
    public class PfaLookupResultDto
    {
        public int PfaId { get; set; }
        public string Title { get; set; } = string.Empty;
        public int UnitId { get; set; }

        /// <summary>شناسه‌ی دسته‌کالای این PFA (برای تشخیص استثناهای شعبه‌ای، مثلاً دسته‌ی نیمه‌ساخته)</summary>
        public int? CategoryId { get; set; }

        /// <summary>کد PFA (code در ERP، اگر داد)؛ فقط پشتیبان قاعده‌ی «کالاهای حذف‌شده از BOM» (افزوده‌ی ۲۰۲۶-۱۱-۲۳)</summary>
        public string Code { get; set; } = string.Empty;
    }

    /// <summary>
    /// یک ماده‌ی پایه (leaf) بعد از شکستن کامل BOM.
    /// </summary>
    public class BomLeafIngredientDto
    {
        public int PfaId { get; set; }
        public string Title { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public decimal TotalQty { get; set; }

        /// <summary>آیا این ماده به‌دلیل تعلق به دسته‌کالای نیمه‌ساخته (استثنای شعبه ایرانی) متوقف شده، نه اینکه واقعاً BOM نداشته باشد</summary>
        public bool IsSemiFinishedException { get; set; }
    }
}