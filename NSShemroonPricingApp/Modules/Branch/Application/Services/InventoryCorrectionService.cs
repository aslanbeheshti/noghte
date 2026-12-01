using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Services
{
    public class InventoryCorrectionService : IInventoryCorrectionService
    {
        private readonly IErpClientFactory _erpClientFactory;

        public InventoryCorrectionService(IErpClientFactory erpClientFactory)
        {
            _erpClientFactory = erpClientFactory;
        }

        public async Task<InventoryCorrectionResultDto> RunAsync(CurrentUserInfo user, RunInventoryCorrectionRequest request)
        {
            if (request.Items.Count == 0)
            {
                var emptyResult = new InventoryCorrectionResultDto();
                emptyResult.Success = false;
                emptyResult.Message = "حداقل یک قلم کالا برای ثبت لازم است.";
                return emptyResult;
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            var itemsList = new List<object>();
            foreach (var item in request.Items)
            {
                var itemObj = new
                {
                    productFeatureApplicabilityId = item.ItemId,
                    unitId = item.UnitId,
                    qty = item.CountedQty
                };
                itemsList.Add(itemObj);
            }

            var dateString = request.WorkingDate.ToString("yyyy-MM-dd") + "T00:00:00";

            var body = new
            {
                facilityId = user.FacilityId,
                date = dateString,
                autoAccept = true,
                purpose = 1,
                items = itemsList
            };

            var responseJson = await erpClient.PostAsync("adjustments/correction", body);

            var result = new InventoryCorrectionResultDto();
            result.Success = true;
            result.Message = "تصحیح موجودی با موفقیت ثبت شد. پاسخ خام: " + responseJson;
            return result;
        }
    }
}