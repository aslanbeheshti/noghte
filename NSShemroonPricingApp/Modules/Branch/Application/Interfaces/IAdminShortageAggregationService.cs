using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد ماژول ادمین «جمع‌بندی کسری شعب»: دیدن کسری‌های هنوز تسویه‌نشده (Draft) هر شعبه
    /// (هم از فرایند۱ «درخواست نیازمندی خودکار» هم از MRP) برای یک تاریخ مشخص، و ترکیب چند شعبه‌ی
    /// انتخاب‌شده در یک لیست نیازمندی جمع‌شده (فقط گزارش — بدون ساخت سند واقعی در ERP).
    /// </summary>
    public interface IAdminShortageAggregationService
    {
        Task<List<BranchShortageSummaryDto>> GetBranchShortagesAsync(DateOnly date);

        Task<CombinedShortageResultDto> GetCombinedShortageAsync(List<int> facilityIds, DateOnly date);

        Task<byte[]> ExportCombinedShortageExcelAsync(List<int> facilityIds, DateOnly date);
    }
}
