namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// خطای مربوط به ارتباط با ERP، شامل کد وضعیت HTTP و متن خام پاسخ برای دیباگ.
    /// StatusCode = 0 یعنی اصلاً پاسخی از ERP نرسید (شبکه، DNS، timeout).
    /// </summary>
    public class ErpException : Exception
    {
        public int StatusCode { get; }
        public string ResponseBody { get; }

        public ErpException(string message, int statusCode, string responseBody, Exception? inner = null)
            : base(message, inner)
        {
            StatusCode = statusCode;
            ResponseBody = responseBody;
        }

        /// <summary>
        /// خطای «کلی» که کل اجرای قیمت‌گذاری را متوقف می‌کند: ERP در دسترس نیست، احراز هویت رد شد،
        /// دسترسی کاربر ERP کافی نیست یا gateway جلوی ERP خطا داد.
        /// بقیه‌ی خطاها (مثلاً 400/404 یا succeeded=false روی یک کالا) فقط هشدارِ همان کالا هستند.
        /// </summary>
        public bool IsFatal =>
            StatusCode == 0 || StatusCode == 401 || StatusCode == 403 ||
            StatusCode == 408 || StatusCode == 429 || StatusCode >= 500;
    }
}
