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
        /// rootChannelSplits (۲۰۲۶-۱۱-۲۳، «محاسبه مصرف» با کانال): برای هر کالای ریشه، فهرست (کانال‌های فروش، مقدار) از فروش ذخیره‌شده‌ی سپیدز.
        /// فقط روی ردیف‌های لایه‌ی ۱ کالای فروخته‌شده (عمق ۰) با قاعده‌ی ConsumptionVarianceExplosion.LineApplies اعمال می‌شود؛ مقدارها فقط
        /// «سهم» از مقدار ریشه‌اند. ریشه‌ی بدون تفکیک یا با جمع تفکیک ≤ ۰ = همه‌ی ردیف‌ها (مثل قبل). لایه‌های پایین‌تر فیلتر نمی‌شوند.
        /// MRP/نیازمندی آن را نمی‌فرستند و رفتارشان عوض نمی‌شود.
        /// </summary>
        Task<List<BomLeafIngredientDto>> ExplodeManyAsync(
            IErpClient erpClient,
            Dictionary<int, decimal> rootItemsWithQty,
            DateOnly date,
            bool applySemiFinishedException = false,
            bool alwaysExplodeRoot = false,
            IReadOnlyDictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>? rootChannelSplits = null);
    }
}