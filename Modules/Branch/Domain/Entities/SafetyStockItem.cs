namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// حداقل موجودی مجاز (Safety Stock) یک کالا برای یک شعبه مشخص.
    /// این عدد کاملاً محلی است (فقط در SQL Server ما)، در خود ERP وجود ندارد.
    /// استفاده در فرایند ۳: مقایسه با موجودی زنده، و اگر کمتر بود، درخواست (Issuance پیش‌نویس) صادر می‌شود.
    /// </summary>
    public class SafetyStockItem
    {
        public int Id { get; set; }

        /// <summary>شناسه‌ی شعبه (FacilityIds)</summary>
        public int FacilityId { get; set; }

        /// <summary>شناسه‌ی کالا در ERP</summary>
        public int ItemId { get; set; }

        /// <summary>نام کالا (برای نمایش راحت‌تر)</summary>
        public string ItemName { get; set; } = string.Empty;

        /// <summary>حداقل موجودی مجاز؛ اگر موجودی زنده کمتر از این بود، کسری محسوب می‌شود</summary>
        public decimal MinimumQty { get; set; }

        public bool IsActive { get; set; } = true;

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}