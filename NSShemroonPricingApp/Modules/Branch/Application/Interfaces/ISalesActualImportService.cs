using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// ایمپورت اکسل فروش واقعی (فرمت سپیدز) — ورودی مرحله‌ی صفر ماژول «محاسبات فروش».
    /// </summary>
    public interface ISalesActualImportService
    {
        Task<byte[]> GenerateTemplateAsync(CurrentUserInfo user);

        Task<SalesActualImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream);
    }
}
