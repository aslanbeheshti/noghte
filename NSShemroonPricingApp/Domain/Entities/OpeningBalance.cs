namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// فی اولین انبارگردانی (موجودی ابتدای کار) یک PFA در انبار مبنا، ایمپورت‌شده از اکسل.
    /// مقدار را ERP (گردش قلم موجودی) می‌دهد؛ اینجا فقط فی نگه داشته می‌شود.
    /// برای هر (انبار، PFA) فقط یک ردیف؛ ایمپورت دوباره جایگزین می‌کند. هیچ‌وقت به ERP نوشته نمی‌شود.
    /// </summary>
    public class OpeningBalance
    {
        public int Id { get; set; }

        /// <summary>انبار مبنای میانگین متحرک در زمان ایمپورت</summary>
        public int FacilityId { get; set; }

        public int PfaId { get; set; }
        public int ProductId { get; set; }

        /// <summary>کد PFA (یا کد کالا) همان‌طور که در ERP است</summary>
        public string ProductCode { get; set; } = string.Empty;
        public string ProductTitle { get; set; } = string.Empty;

        /// <summary>فی به ریال، به ازای واحد پایه‌ی کالا</summary>
        public decimal Fee { get; set; }

        public string ImportedBy { get; set; } = string.Empty;
        public DateTime ImportedAt { get; set; } = DateTime.UtcNow;
    }
}
