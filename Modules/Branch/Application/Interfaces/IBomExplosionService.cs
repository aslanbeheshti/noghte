using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد مرحله۲ فرایند۱: شکستن BOM.
    /// </summary>
    public interface IBomExplosionService
    {
        /// <summary>
        /// applySemiFinishedException: استثنای شعبه‌ی ایرانی — کالاهای دسته «نیمه‌ساخته» شکسته نمی‌شوند.
        /// </summary>
        Task<List<BomLeafIngredientDto>> ExplodeManyAsync(
            IErpClient erpClient,
            Dictionary<int, decimal> rootItemsWithQty,
            DateOnly date,
            bool applySemiFinishedException = false);
    }
}