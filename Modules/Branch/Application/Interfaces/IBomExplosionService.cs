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
        /// alwaysExplodeRoot (۲۰۲۶-۱۱-۲۳، «محاسبات فروش»): کالای ریشه حتی اگر در انبار مرکزی فعال باشد شکسته می‌شود
        /// (در ERP شمرون همه‌ی کالاها در انبار مرکزی فعال‌اند). MRP/نیازمندی آن را نمی‌فرستند و رفتارشان عوض نمی‌شود.
        /// </summary>
        Task<List<BomLeafIngredientDto>> ExplodeManyAsync(
            IErpClient erpClient,
            Dictionary<int, decimal> rootItemsWithQty,
            DateOnly date,
            bool applySemiFinishedException = false,
            bool alwaysExplodeRoot = false);
    }
}