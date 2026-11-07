using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد خروجی/ورودی اکسل برای Safety Stock.
    /// خروجی: قالب آماده با لیست کامل کالاهای شعبه (شناسه، نام، موجودی فعلی، ستون خالی حداقل موجودی).
    /// ورودی: همون فایل پرشده، مستقیم بر اساس شناسه‌ی PFA (بدون نیاز به جست‌وجوی نام).
    /// </summary>
    public interface ISafetyStockExcelService
    {
        Task<byte[]> GenerateTemplateAsync(CurrentUserInfo user);

        Task<SafetyStockImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream);
    }
}