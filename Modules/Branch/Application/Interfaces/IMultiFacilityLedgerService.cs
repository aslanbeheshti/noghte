using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// نمای «همه‌ی شعب باهم» برای پنل ادمین — فقط SuperAdmin (چک نقش در کنترلر انجام می‌شود).
    /// </summary>
    public interface IMultiFacilityLedgerService
    {
        Task<MultiFacilityLedgerResultDto> GetAllFacilitiesDayAsync(DateOnly date);

        Task<MultiFacilityLedgerResultDto> GetAllFacilitiesPeriodAsync(DateOnly from, DateOnly to);

        Task<MultiFacilityLedgerResultDto> RunAllFacilitiesAsync(DateOnly date);
    }
}
