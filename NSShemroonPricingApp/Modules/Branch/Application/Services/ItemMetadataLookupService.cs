using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Services
{
    public class ItemMetadataLookupService : IItemMetadataLookupService
    {
        public async Task<Dictionary<int, ItemMetadataDto>> GetForFacilityAsync(IErpClient erpClient, int facilityId)
            => (await GetForFacilityWithStatusAsync(erpClient, facilityId)).Items;

        public async Task<(Dictionary<int, ItemMetadataDto> Items, bool Complete)> GetForFacilityWithStatusAsync(IErpClient erpClient, int facilityId)
        {
            var result = new Dictionary<int, ItemMetadataDto>();

            // همه‌ی صفحه‌ها (قبلاً فقط صفحه‌ی اول ۲۰۰۰تایی)؛ Complete=false یعنی خواندن وسط فهرست قطع شد
            var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erpClient, facilityId);

            foreach (var el in read.Rows)
            {
                if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp)) continue;
                var itemId = idProp.GetInt32();

                var dto = new ItemMetadataDto { ItemId = itemId };

                if (el.TryGetProperty("unitId", out var unitIdProp)) dto.UnitId = unitIdProp.GetInt32();
                if (el.TryGetProperty("unitTitle", out var unitTitleProp)) dto.UnitTitle = unitTitleProp.GetString() ?? "";
                if (el.TryGetProperty("categoryId", out var catIdProp)) dto.CategoryId = catIdProp.GetInt32();
                if (el.TryGetProperty("categoryTitle", out var catTitleProp)) dto.CategoryTitle = catTitleProp.GetString();
                if (el.TryGetProperty("productId", out var prodIdProp)) dto.ProductId = prodIdProp.GetInt32();
                if (el.TryGetProperty("productTitle", out var prodTitleProp)) dto.ProductTitle = prodTitleProp.GetString();

                result[itemId] = dto;
            }

            return (result, read.Complete);
        }
    }
}
