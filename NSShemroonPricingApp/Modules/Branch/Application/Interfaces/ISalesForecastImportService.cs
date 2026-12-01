using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد ایمپورت اکسل پیش‌بینی فروش (فرمت سپیدز).
    /// </summary>
    public interface ISalesForecastImportService
    {
        Task<SalesForecastImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream);

        Task<byte[]> GenerateTemplateAsync(CurrentUserInfo user);
    }
}