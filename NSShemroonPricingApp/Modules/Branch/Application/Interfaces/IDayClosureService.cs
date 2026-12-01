using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// «بستن روز» و «بستن دوره» در ماژول محاسبات فروش — فقط ادمین کل.
    /// بستن یک روز فقط وقتی مجاز است که موجودی واقعی/انحراف آن روز (از snapshot شبانه) محاسبه شده باشد.
    /// روزهای بسته، هم توسط اجرای دستیِ کاربر و هم توسط snapshot شبانه، دیگر دوباره محاسبه نمی‌شوند.
    /// </summary>
    public interface IDayClosureService
    {
        Task<bool> IsClosedAsync(int facilityId, DateOnly date);

        Task<DayClosureStatusDto> GetStatusAsync(int facilityId, DateOnly date);

        Task<List<DayClosureStatusDto>> GetStatusRangeAsync(int facilityId, DateOnly from, DateOnly to);

        Task<DayClosureResultDto> CloseDayAsync(int facilityId, DateOnly date, int adminUserId);

        Task<DayClosureResultDto> ReopenDayAsync(int facilityId, DateOnly date, int adminUserId);

        Task<PeriodClosureResultDto> ClosePeriodAsync(int facilityId, DateOnly from, DateOnly to, int adminUserId);
    }
}
