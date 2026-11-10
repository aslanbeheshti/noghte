namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// برند (تب «برند و منو» ماژول HIFO). هر برند چند منو دارد؛ غذا به منو تخصیص می‌یابد و برندش از منو می‌آید.
    /// برند/منوی دارای سابقه‌ی تخصیص حذف نمی‌شود، غیرفعال می‌شود. فقط گزارش؛ به ERP و سپیدز چیزی نوشته نمی‌شود.
    /// </summary>
    public class HifoBrand
    {
        public int Id { get; set; }

        /// <summary>عنوان (یکتا)</summary>
        public string Title { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;

        public int SortOrder { get; set; }

        /// <summary>ردلاین فودکاست ٪ برند (اختیاری، بیشتر از ۰ تا ۱۰۰، حداکثر ۲ رقم اعشار)؛ null = ندارد (رنگ‌بندی ثابت ۳۰/۴۰). فقط نمایش؛ فرمول فودکاست تغییر نمی‌کند.</summary>
        public decimal? FoodCostRedlinePct { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public string UpdatedBy { get; set; } = string.Empty;
    }
}
