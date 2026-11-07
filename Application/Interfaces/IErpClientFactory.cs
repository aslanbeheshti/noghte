using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Interfaces
{
    /// <summary>
    /// ساخت کلاینت/خواننده‌ی ERP برای یک اتصال مشخص (آدرس و کاربر ERP از تنظیمات ذخیره‌شده).
    /// </summary>
    public interface IErpClientFactory
    {
        IErpClient Create(ErpConnection connection);

        IErpReader CreateReader(ErpConnection connection);
    }
}
