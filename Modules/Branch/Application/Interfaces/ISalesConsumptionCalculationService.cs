using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// مرحله۱ ماژول «محاسبات فروش»: شکست BOM فروش واقعی یک روز به مصرف مواد اولیه،
    /// با همان مکانیزم شکست BOM موجود برای پیش‌بینی فروش (BomExplosionService).
    /// </summary>
    public interface ISalesConsumptionCalculationService
    {
        Task<SalesConsumptionRunResultDto> RunAsync(CurrentUserInfo user, DateOnly date);

        Task<List<SalesConsumptionItemDto>> GetDayAsync(int facilityId, DateOnly date);

        Task<byte[]> ExportExcelAsync(int facilityId, DateOnly from, DateOnly to);
    }
}
