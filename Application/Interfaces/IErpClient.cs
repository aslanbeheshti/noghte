namespace NSShemroonPricingApp.Application.Interfaces
{
    /// <summary>
    /// ارتباط خام با ERP. این اپ فقط از ERP می‌خواند: تنها POST مجاز /auth است که داخل خود کلاینت انجام می‌شود،
    /// پس این قرارداد عمداً فقط GET دارد (هیچ متد نوشتن یا محاسبه‌ای روی ERP در دسترس نیست).
    /// </summary>
    public interface IErpClient
    {
        /// <summary>درخواست GET به ERP. path نسبی است و می‌تواند query string داشته باشد، مثلاً "products?PageNo=1"</summary>
        Task<string> GetAsync(string path, CancellationToken ct = default);
    }
}
