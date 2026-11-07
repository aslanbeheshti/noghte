using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// مرحله۲ ماژول «محاسبات فروش»: کاردکس روزانه‌ی موجودی هر کالا.
    /// «موجودی ابتدای روز» و تطبیق با موجودی واقعی، فقط توسط سرویس snapshot شبانه
    /// (DailyInventorySnapshotService) پر می‌شوند — این سرویس فقط فرمول
    /// Opening + Receipts - Consumption - Issuances = Closing را محاسبه می‌کند.
    /// </summary>
    public interface IDailyLedgerService
    {
        Task<DailyLedgerRunResultDto> RunAsync(CurrentUserInfo user, DateOnly date);

        Task<List<DailyLedgerRowDto>> GetDayAsync(int facilityId, DateOnly date);

        Task<DailyLedgerPeriodResultDto> GetPeriodAsync(int facilityId, string facilityName, DateOnly from, DateOnly to);

        Task<byte[]> ExportExcelAsync(int facilityId, DateOnly from, DateOnly to);
    }
}
