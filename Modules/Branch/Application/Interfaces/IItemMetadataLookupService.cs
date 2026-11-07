using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// متادیتای کالا (واحد، دسته‌بندی، محصول) برای یک شعبه — منبعش اندپوینت inventory-items
    /// چون این یکی، برخلاف product-feature-applicabilities، هم categoryTitle و هم productTitle
    /// را کنار unitTitle برمی‌گرداند. برای استفاده در ماژول «محاسبات فروش».
    /// </summary>
    public interface IItemMetadataLookupService
    {
        Task<Dictionary<int, ItemMetadataDto>> GetForFacilityAsync(IErpClient erpClient, int facilityId);

        /// <summary>
        /// مثل GetForFacilityAsync، به‌علاوه‌ی این‌که فهرست ERP کامل خوانده شد یا نه (Complete=false یعنی متادیتای
        /// بعضی کالاها ممکن است جا مانده باشد). پیاده‌سازی پیش‌فرض برای جعلی‌ها: همیشه کامل.
        /// </summary>
        async Task<(Dictionary<int, ItemMetadataDto> Items, bool Complete)> GetForFacilityWithStatusAsync(IErpClient erpClient, int facilityId)
            => (await GetForFacilityAsync(erpClient, facilityId), true);
    }
}
