namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// «لات سایز» یک کالا (افزوده‌ی ۲۰۲۶-۱۱-۰۹): انبار مرکزی این کالا را فقط در بسته‌های LotSize‌تایی (به واحد سفارش کالا) می‌فرستد،
    /// پس سفارش شعبه (لیست شعبه و انبار مرکزی) فقط مضرب آن مجاز است. یک عدد برای همه‌ی شعب؛ فقط ادمین کل تعیین می‌کند.
    /// کاملاً محلی (در ERP نیست). نبودن ردیف = بدون محدودیت؛ پاک کردن لات = حذف ردیف.
    /// </summary>
    public class ItemLotSize
    {
        /// <summary>شناسه‌ی کالا در ERP (PFA)؛ کلید اصلی</summary>
        public int ItemId { get; set; }

        /// <summary>اندازه‌ی لات به واحد سفارش کالا؛ همیشه &gt; ۰ (decimal(18,3))</summary>
        public decimal LotSize { get; set; }

        public int? UpdatedByUserId { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
