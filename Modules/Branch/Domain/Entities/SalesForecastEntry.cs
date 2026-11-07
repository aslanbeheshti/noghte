namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// پیش‌بینی فروش یک کالا برای یک شعبه در یک تاریخ مشخص.
    /// جایگزین فایل JSON محلی (store.py) نسخه‌ی پایتون می‌شود.
    /// هر (شعبه + کالا + تاریخ) یک ردیف جدا دارد تا بتوان تا ۱۲ ماه جلوتر ذخیره کرد.
    /// </summary>
    public class SalesForecastEntry
    {
        public int Id { get; set; }

        /// <summary>شناسه‌ی شعبه (FacilityIds)</summary>
        public int FacilityId { get; set; }

        /// <summary>شناسه‌ی کالا در ERP (PFA id)</summary>
        public int ItemId { get; set; }

        /// <summary>نام کالا (برای نمایش راحت‌تر، بدون نیاز به کوئری مجدد از ERP)</summary>
        public string ItemName { get; set; } = string.Empty;

        /// <summary>تاریخی که این پیش‌بینی برای آن است (تاریخ کاری، نه تاریخ ثبت)</summary>
        public DateOnly ForecastDate { get; set; }

        /// <summary>مقدار پیش‌بینی‌شده</summary>
        public decimal Quantity { get; set; }

        /// <summary>کاربری که این عدد را وارد/ویرایش کرده</summary>
        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}