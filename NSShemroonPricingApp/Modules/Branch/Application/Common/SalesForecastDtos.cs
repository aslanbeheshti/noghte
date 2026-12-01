namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// یک ردیف ورودی برای ثبت/به‌روزرسانی پیش‌بینی فروش یک کالا در یک تاریخ.
    /// </summary>
    public class SalesForecastInputDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
    }

    /// <summary>
    /// درخواست ثبت گروهی پیش‌بینی فروش برای یک شعبه در یک تاریخ مشخص.
    /// </summary>
    public class SaveSalesForecastRequest
    {
        public int FacilityId { get; set; }
        public DateOnly ForecastDate { get; set; }
        public List<SalesForecastInputDto> Items { get; set; } = new();
    }

    /// <summary>
    /// نمایش یک ردیف پیش‌بینی فروش برای برگرداندن به کاربر.
    /// </summary>
    public class SalesForecastItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
    }
}