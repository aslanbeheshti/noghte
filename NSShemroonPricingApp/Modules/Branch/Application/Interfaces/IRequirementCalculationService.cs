using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد مرحله۴ و ۵ فرایند۱: مقایسه‌ی کسری، و صدور حواله‌ی نهایی.
    /// </summary>
    public interface IRequirementCalculationService
    {
        Task<RequirementCalculationRunResultDto> RunAsync(CurrentUserInfo user, RunRequirementCalculationRequest request);

        Task<IssueRequirementResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false);

        /// <summary>خروجی اکسل لیست کسری‌های یک محاسبه‌ی قبلاً انجام‌شده.</summary>
        Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId);
    }
}