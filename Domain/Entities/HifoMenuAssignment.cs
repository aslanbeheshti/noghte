namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// تخصیص یک غذا (PFA محصول نهایی) به یک منو از تاریخ <see cref="EffectiveFrom"/> (تاریخ تهران) تا تخصیص بعدی.
    /// هر روز فروش در منویی شمرده می‌شود که آن روز معتبر بود؛ پس جابه‌جایی گزارش‌های گذشته را تغییر نمی‌دهد.
    /// برای هر (PfaId، EffectiveFrom) یک ردیف؛ جابه‌جایی دوباره در همان تاریخ جایگزین می‌شود.
    /// </summary>
    public class HifoMenuAssignment
    {
        public int Id { get; set; }

        public int PfaId { get; set; }

        public int MenuId { get; set; }

        public DateOnly EffectiveFrom { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string CreatedBy { get; set; } = string.Empty;
    }
}
