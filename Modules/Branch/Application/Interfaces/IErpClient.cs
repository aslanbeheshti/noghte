namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد ارتباط با ERP اصلی (Snapp.Kitchen).
    /// پیاده‌سازی واقعی در Infrastructure/ErpClient قرار دارد.
    /// </summary>
    public interface IErpClient
    {
        /// <summary>
        /// درخواست GET به ERP. path شامل query string هم می‌شود، مثلاً "issuances?FacilityId=43"
        /// </summary>
        Task<string> GetAsync(string path);

        /// <summary>
        /// درخواست POST به ERP با بدنه‌ی JSON. body باید از قبل serialize شده باشد یا object باشد.
        /// </summary>
        Task<string> PostAsync(string path, object body);

        /// <summary>
        /// درخواست PUT به ERP با بدنه‌ی JSON.
        /// </summary>
        Task<string> PutAsync(string path, object body);

        /// <summary>
        /// درخواست PUT بدون بدنه (مثلاً status/accept که فقط id مسیر دارد).
        /// </summary>
        Task<string> PutAsync(string path);

        /// <summary>
        /// درخواست POST بدون بدنه (مثلاً receipts/transfer-from/{id}).
        /// </summary>
        Task<string> PostAsync(string path);
    }
}