using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// مدیریت موجودی شمارش‌شده‌ی پیش‌نویس: ذخیره‌ی جزئی چندباره، خواندن، تایید نهایی (ارسال به ERP)، اکسل.
    /// </summary>
    public interface IInventoryCountService
    {
        Task<List<InventoryCountItemDto>> GetAsync(int facilityId, DateOnly workingDate, int? maxClass = null);

        Task<int> SaveAsync(SaveInventoryCountRequest request, int? userId);

        Task<ConfirmInventoryCountResultDto> ConfirmAsync(CurrentUserInfo user, DateOnly workingDate,
            int? maxClass = null, IReadOnlyCollection<int>? expectedClassItemIds = null);

        /// <summary>خروجی اکسل: لیست کامل موجودی زنده‌ی شعبه از ERP، با مقادیر شمارش‌شده‌ی از قبل ذخیره‌شده پر شده</summary>
        Task<byte[]> ExportExcelAsync(CurrentUserInfo user, DateOnly workingDate, int? maxClass = null);

        Task<InventoryCountImportResultDto> ImportExcelAsync(int facilityId, DateOnly workingDate, int? userId, Stream excelFileStream, int? maxClass = null);
    }
}
