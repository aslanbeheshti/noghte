using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    public interface IMonthlyInventoryService
    {
        Task<List<MonthlyCountItemDto>> GetAsync(int facilityId, DateOnly workingDate);

        Task<int> SaveAsync(SaveMonthlyCountRequest request, int? userId);

        Task<ConfirmMonthlyCountResultDto> ConfirmAsync(CurrentUserInfo user, DateOnly workingDate);

        Task<byte[]> ExportExcelAsync(CurrentUserInfo user, DateOnly workingDate);

        Task<MonthlyCountImportResultDto> ImportExcelAsync(int facilityId, DateOnly workingDate, int? userId, Stream excelFileStream);

        /// <summary>تاریخچه‌ی ارسال‌های قبلی موفق برای این شعبه/تاریخ (برای هشدار قبل از ارسال تکراری)</summary>
        Task<List<MonthlyConfirmationLogDto>> GetConfirmationHistoryAsync(int facilityId, DateOnly workingDate);
    }
}