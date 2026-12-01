using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    public interface IIssuanceService
    {
        Task<List<FacilityOptionListDto>> GetFacilitiesAsync(CurrentUserInfo user);

        Task<List<PurposeOptionDto>> GetPurposesAsync(CurrentUserInfo user);

        Task<List<PurposeOptionDto>> GetWasteReasonsAsync(CurrentUserInfo user);

        Task<WasteReasonSettingsDto> GetWasteReasonSettingsAsync(CurrentUserInfo user);

        Task<WasteReasonSettingsDto?> SetWasteReasonSettingsAsync(CurrentUserInfo user, int[]? allowedCodes);

        Task<List<PurposeOptionDto>> GetCostCentersAsync(CurrentUserInfo user);

        Task<FacilityCostCenterSettingsDto> GetFacilityCostCenterSettingsAsync(CurrentUserInfo user, int facilityId);

        Task<FacilityCostCenterSettingsDto?> SetFacilityCostCenterSettingsAsync(CurrentUserInfo user, int facilityId, int? costCenter);

        Task<List<StatusOptionDto>> GetStatusesAsync(CurrentUserInfo user);

        Task<List<ItemSearchResultDto>> SearchItemsAsync(CurrentUserInfo user, string query);

        Task<RegisterIssuanceResultDto> RegisterAsync(CurrentUserInfo user, RegisterIssuanceRequest request);

        Task<RegisterIssuanceResultDto> ConfirmAsync(CurrentUserInfo user, int issuanceId);

        Task<List<IssuanceListItemDto>> GetMyIssuancesAsync(CurrentUserInfo user, IssuanceFilterRequest filter);

        Task<IssuanceDetailDto?> GetDetailAsync(CurrentUserInfo user, int issuanceId);
    }
}
