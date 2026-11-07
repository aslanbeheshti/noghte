using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// ثبت انواع حواله (فرایند ۲، بخش دوم).
    /// ✅ تایید‌شده روی ERP واقعی: حواله ابتدا در وضعیت «موقت» ساخته می‌شود؛ برای نهایی‌شدن باید
    ///    PUT /issuances/{id}/status/accept هم صدا زده شود (دقیقاً هم‌الگو با رسیدها).
    /// مبدأ حواله همیشه خودکار شعبه‌ی خود کاربر است؛ مقصد فقط برای دلیل «انتقال» (کد ۷) لازم است.
    /// </summary>
    public class IssuanceService : IIssuanceService
    {
        private const int TransferPurposeCode = 7; // ✅ تایید‌شده روی ERP واقعی (/enums/ISSUANCE-PURPOSE-TYPE)
        private const int WastePurposeCode = 2; // ✅ تایید‌شده روی ERP واقعی (/enums/ISSUANCE-PURPOSE-TYPE)

        private readonly IErpClientFactory _erpClientFactory;

        public IssuanceService(IErpClientFactory erpClientFactory)
        {
            _erpClientFactory = erpClientFactory;
        }

        public async Task<List<FacilityOptionListDto>> GetFacilitiesAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            // همه‌ی صفحه‌ها (قبلاً یک درخواست بدون PageSize). پاسخ آرایه‌ای (result: [...]) مثل قبل با همان یک درخواست تمام می‌شود.
            var rows = (await ErpPagedReader.ReadAllAsync(
                erpClient, "facilities", ErpPagedReader.KeyOf("id"),
                new ErpPagedReader.Options { ThrowOnFailure = false })).Rows;

            var result = new List<FacilityOptionListDto>();

            foreach (var el in rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                if (el.TryGetProperty("id", out var idProp) && el.TryGetProperty("title", out var titleProp))
                {
                    var dto = new FacilityOptionListDto();
                    dto.Id = idProp.GetInt32();
                    dto.Title = titleProp.GetString() ?? "";

                    if (dto.Id != user.FacilityId)
                    {
                        result.Add(dto);
                    }
                }
            }

            return result;
        }

        public async Task<List<PurposeOptionDto>> GetPurposesAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var json = await erpClient.GetAsync("enums/ISSUANCE-PURPOSE-TYPE");

            var result = new List<PurposeOptionDto>();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Array) return result;

            foreach (var el in resultEl.EnumerateArray())
            {
                var isActive = el.TryGetProperty("isActive", out var activeProp) && activeProp.ValueKind == JsonValueKind.True;
                if (!isActive) continue;

                var dto = new PurposeOptionDto();
                if (el.TryGetProperty("code", out var codeProp)) dto.Code = codeProp.GetInt32();
                if (el.TryGetProperty("title", out var titleProp)) dto.Title = titleProp.GetString() ?? "";

                result.Add(dto);
            }

            return result;
        }

        public async Task<List<PurposeOptionDto>> GetWasteReasonsAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var json = await erpClient.GetAsync("enums/WASTE-REASON-TYPE");

            var result = new List<PurposeOptionDto>();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Array) return result;

            foreach (var el in resultEl.EnumerateArray())
            {
                var isActive = el.TryGetProperty("isActive", out var activeProp) && activeProp.ValueKind == JsonValueKind.True;
                if (!isActive) continue;

                var dto = new PurposeOptionDto();
                if (el.TryGetProperty("code", out var codeProp)) dto.Code = codeProp.GetInt32();
                if (el.TryGetProperty("title", out var titleProp)) dto.Title = titleProp.GetString() ?? "";

                result.Add(dto);
            }

            return result;
        }

        public async Task<List<StatusOptionDto>> GetStatusesAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var json = await erpClient.GetAsync("enums/INVENTORY-TRANSACTION-STATUS-TYPE");

            var result = new List<StatusOptionDto>();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Array) return result;

            foreach (var el in resultEl.EnumerateArray())
            {
                var isActive = el.TryGetProperty("isActive", out var activeProp) && activeProp.ValueKind == JsonValueKind.True;
                if (!isActive) continue;

                var dto = new StatusOptionDto();
                if (el.TryGetProperty("code", out var codeProp)) dto.Code = codeProp.GetInt32();
                if (el.TryGetProperty("title", out var titleProp)) dto.Title = titleProp.GetString() ?? "";

                result.Add(dto);
            }

            return result;
        }

        public async Task<List<ItemSearchResultDto>> SearchItemsAsync(CurrentUserInfo user, string query)
        {
            var result = new List<ItemSearchResultDto>();

            if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
            {
                return result;
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var encoded = Uri.EscapeDataString(query.Trim());
            var json = await erpClient.GetAsync("product-feature-applicabilities?Title=" + encoded + "&PageSize=20");

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object) return result;
            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return result;
            if (!resultEl.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array) return result;

            foreach (var el in itemsEl.EnumerateArray())
            {
                var dto = new ItemSearchResultDto();
                if (el.TryGetProperty("id", out var idProp)) dto.ItemId = idProp.GetInt32();
                if (el.TryGetProperty("title", out var titleProp)) dto.ItemName = titleProp.GetString() ?? "";
                if (el.TryGetProperty("unitId", out var unitProp)) dto.UnitId = unitProp.GetInt32();
                if (el.TryGetProperty("unitTitle", out var unitTitleProp)) dto.UnitTitle = unitTitleProp.GetString() ?? "";

                result.Add(dto);
            }

            return result;
        }

        public async Task<RegisterIssuanceResultDto> RegisterAsync(CurrentUserInfo user, RegisterIssuanceRequest request)
        {
            if (request.Items.Count == 0)
            {
                return new RegisterIssuanceResultDto { Success = false, Message = "حداقل یک قلم کالا لازم است." };
            }

            if (request.Purpose == TransferPurposeCode && request.DestinationFacilityId == null)
            {
                return new RegisterIssuanceResultDto { Success = false, Message = "برای دلیل «انتقال»، انتخاب مقصد الزامی است." };
            }

            if (request.Purpose == WastePurposeCode && request.WasteReason == null)
            {
                return new RegisterIssuanceResultDto { Success = false, Message = "برای دلیل «ضایعات»، انتخاب ریزعلت الزامی است." };
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            var itemsPayload = new List<object>();
            foreach (var item in request.Items)
            {
                itemsPayload.Add(new
                {
                    productFeatureApplicabilityId = item.ItemId,
                    unitId = item.UnitId,
                    qty = item.Qty
                });
            }

            var destinationToSend = request.Purpose == TransferPurposeCode ? request.DestinationFacilityId : null;
            var wasteReasonToSend = request.Purpose == WastePurposeCode ? request.WasteReason : null;

            var body = new
            {
                facilityId = user.FacilityId,
                destinationFacilityId = destinationToSend,
                purpose = request.Purpose,
                date = request.Date.ToString("yyyy-MM-dd") + "T00:00:00",
                items = itemsPayload,
                wasteReason = wasteReasonToSend
            };

            var createResponse = await erpClient.PostAsync("issuances", body);

            var errorMsg = ExtractErpErrorMessage(createResponse);
            if (errorMsg != null)
            {
                return new RegisterIssuanceResultDto { Success = false, Message = errorMsg };
            }

            var referenceNo = ExtractStringResult(createResponse);

            if (referenceNo == null)
            {
                return new RegisterIssuanceResultDto
                {
                    Success = false,
                    Message = "حواله ساخته شد ولی شماره‌ی سندش قابل‌خواندن نبود؛ لطفاً دستی در ERP بررسی کنید."
                };
            }

            return new RegisterIssuanceResultDto
            {
                Success = true,
                Message = "حواله با موفقیت ثبت شد (وضعیت: موقت). تأیید نهایی توسط ادمین کل انجام می‌شود.",
                ReferenceNo = referenceNo
            };
        }

        public async Task<RegisterIssuanceResultDto> ConfirmAsync(CurrentUserInfo user, int issuanceId)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var acceptResponse = await erpClient.PutAsync("issuances/" + issuanceId.ToString() + "/status/accept", new { description = (string?)null });

            var errorMsg = ExtractErpErrorMessage(acceptResponse);
            if (errorMsg != null)
            {
                var insufficientItems = await TryGetInsufficientItemsAsync(erpClient, issuanceId);
                if (insufficientItems.Count > 0)
                {
                    errorMsg = "تأیید نهایی ناموفق بود چون موجودی این کالاها کافی نیست: " + string.Join("، ", insufficientItems);
                }

                return new RegisterIssuanceResultDto { Success = false, Message = errorMsg };
            }

            return new RegisterIssuanceResultDto { Success = true, Message = "حواله با موفقیت تأیید نهایی شد." };
        }

        /// <summary>
        /// در صورت شکست تأیید حواله، این متد با GET /issuances/{id}/insufficientQty بررسی می‌کند
        /// که آیا دلیل واقعی «کسری موجودی» است تا پیام دقیق (به‌جای پیام گمراه‌کننده‌ی ERP) نشان داده شود.
        /// </summary>
        private static async Task<List<string>> TryGetInsufficientItemsAsync(Application.Interfaces.IErpClient erpClient, int issuanceId)
        {
            var result = new List<string>();

            try
            {
                var json = await erpClient.GetAsync("issuances/" + issuanceId.ToString() + "/insufficientQty");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == JsonValueKind.Object &&
                    resultEl.TryGetProperty("items", out var itemsEl) &&
                    itemsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in itemsEl.EnumerateArray())
                    {
                        if (el.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
                        {
                            var title = titleProp.GetString();
                            if (!string.IsNullOrEmpty(title))
                            {
                                result.Add(title);
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            return result;
        }

        public async Task<List<IssuanceListItemDto>> GetMyIssuancesAsync(CurrentUserInfo user, IssuanceFilterRequest filter)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            var path = "issuances?FacilityId=" + user.FacilityId.ToString() +
                       "&PageSize=50&PageNo=1&SortDirection=2&SortPropertyName=Id";

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                path += "&ReferenceNo=" + Uri.EscapeDataString(filter.Search.Trim());
            }
            if (filter.Purpose.HasValue)
            {
                path += "&Purpose=" + filter.Purpose.Value.ToString();
            }
            if (filter.Status.HasValue)
            {
                path += "&Status=" + filter.Status.Value.ToString();
            }
            if (filter.DateFrom.HasValue)
            {
                path += "&OccuredOnFrom=" + filter.DateFrom.Value.ToString("yyyy-MM-dd") + "T00:00:00";
            }
            if (filter.DateTo.HasValue)
            {
                path += "&OccuredOnThru=" + filter.DateTo.Value.ToString("yyyy-MM-dd") + "T23:59:59";
            }

            var json = await erpClient.GetAsync(path);

            var result = new List<IssuanceListItemDto>();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object) return result;
            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return result;
            if (!resultEl.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array) return result;

            foreach (var el in itemsEl.EnumerateArray())
            {
                var dto = new IssuanceListItemDto();

                if (el.TryGetProperty("id", out var idProp)) dto.IssuanceId = idProp.GetInt32();
                if (el.TryGetProperty("referenceNo", out var refProp)) dto.ReferenceNo = refProp.GetString() ?? "";
                if (el.TryGetProperty("occuredOn", out var dateProp)) dto.OccuredOn = dateProp.GetDateTime();
                if (el.TryGetProperty("purposeTitle", out var purposeProp)) dto.PurposeTitle = purposeProp.GetString() ?? "";
                if (el.TryGetProperty("destinationFacilityTitle", out var destProp)) dto.DestinationFacilityTitle = destProp.GetString() ?? "";
                if (el.TryGetProperty("statusName", out var statusProp)) dto.StatusName = statusProp.GetString() ?? "";

                result.Add(dto);
            }

            return result;
        }

        public async Task<IssuanceDetailDto?> GetDetailAsync(CurrentUserInfo user, int issuanceId)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var json = await erpClient.GetAsync("issuances/" + issuanceId.ToString() + "?IncludeItems=true");

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return null;

            var dto = new IssuanceDetailDto();

            if (resultEl.TryGetProperty("id", out var idProp)) dto.IssuanceId = idProp.GetInt32();
            if (resultEl.TryGetProperty("referenceNo", out var refProp)) dto.ReferenceNo = refProp.GetString() ?? "";
            if (resultEl.TryGetProperty("occuredOn", out var dateProp)) dto.OccuredOn = dateProp.GetDateTime();
            if (resultEl.TryGetProperty("purposeTitle", out var purposeProp)) dto.PurposeTitle = purposeProp.GetString() ?? "";
            if (resultEl.TryGetProperty("facilityTitle", out var facTitleProp)) dto.SourceFacilityTitle = facTitleProp.GetString() ?? "";
            if (resultEl.TryGetProperty("destinationFacilityTitle", out var destTitleProp)) dto.DestinationFacilityTitle = destTitleProp.GetString() ?? "";
            if (resultEl.TryGetProperty("statusName", out var statusProp)) dto.StatusName = statusProp.GetString() ?? "";
            if (resultEl.TryGetProperty("status", out var statusCodeProp) && statusCodeProp.ValueKind == JsonValueKind.Number) dto.Status = statusCodeProp.GetInt32();

            if (resultEl.TryGetProperty("items", out var lineItemsEl) && lineItemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var lineEl in lineItemsEl.EnumerateArray())
                {
                    var lineDto = new IssuanceDetailItemDto();

                    if (lineEl.TryGetProperty("productFeatureApplicabilityId", out var pfaProp)) lineDto.ItemId = pfaProp.GetInt32();
                    if (lineEl.TryGetProperty("productFeatureApplicabilityTitle", out var titleProp)) lineDto.ItemName = titleProp.GetString() ?? "";
                    if (lineEl.TryGetProperty("qty", out var qtyProp) && qtyProp.ValueKind == JsonValueKind.Number) lineDto.Qty = qtyProp.GetDecimal();
                    if (lineEl.TryGetProperty("unitTitle", out var unitTitleProp)) lineDto.UnitTitle = unitTitleProp.GetString() ?? "";

                    dto.Items.Add(lineDto);
                }
            }

            return dto;
        }

        private static string? ExtractStringResult(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out var resultEl))
                {
                    if (resultEl.ValueKind == JsonValueKind.String) return resultEl.GetString();
                    if (resultEl.ValueKind == JsonValueKind.Number) return resultEl.GetInt32().ToString();
                }
            }
            catch
            {
            }

            return null;
        }

        private static string? ExtractErpErrorMessage(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("succeeded", out var succeededProp) &&
                    succeededProp.ValueKind == JsonValueKind.False &&
                    root.TryGetProperty("error", out var errorEl) &&
                    errorEl.ValueKind == JsonValueKind.Object &&
                    errorEl.TryGetProperty("message", out var msgProp))
                {
                    return msgProp.GetString();
                }
            }
            catch
            {
            }

            return null;
        }
    }
}