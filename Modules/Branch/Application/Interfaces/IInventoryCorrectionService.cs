using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد مرحله۱ فرایند۱: تصحیح موجودی (POST /adjustments/correction با autoAccept=true).
    /// </summary>
    public interface IInventoryCorrectionService
    {
        Task<InventoryCorrectionResultDto> RunAsync(CurrentUserInfo user, RunInventoryCorrectionRequest request);
    }
}