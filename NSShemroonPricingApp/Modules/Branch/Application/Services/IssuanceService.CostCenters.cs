using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;

namespace NSSemroonBranchApp.Application.Services;

public partial class IssuanceService
{
    public async Task<FacilityCostCenterSettingsDto> GetFacilityCostCenterSettingsAsync(CurrentUserInfo user, int facilityId)
    {
        var centers = await ReadAdminIssuanceCatalogAsync(user, ReadCostCentersAsync);
        return FacilityCostCenterSettings(facilityId, await GetAssignedCostCenterAsync(facilityId), centers);
    }

    public async Task<FacilityCostCenterSettingsDto?> SetFacilityCostCenterSettingsAsync(CurrentUserInfo user, int facilityId, int? costCenter)
    {
        var centers = await ReadAdminIssuanceCatalogAsync(user, ReadCostCentersAsync);
        if (costCenter.HasValue && !centers.Any(center => center.IsActive && center.Code > 0 && center.Code == costCenter))
            return null;

        await SaveIssuanceSettingAsync(CostCenterSettingKey(facilityId), costCenter, user);
        return FacilityCostCenterSettings(facilityId, costCenter, centers);
    }

    private static FacilityCostCenterSettingsDto FacilityCostCenterSettings(int facilityId, int? assigned, List<CostCenterEnumItem> centers)
        => new(ActiveCostCenters(centers), assigned, MatchBranchCostCenter(ConfiguredFacilityName(facilityId), centers));

    private async Task<int?> ResolveBranchCostCenterAsync(CurrentUserInfo user, List<CostCenterEnumItem> centers)
    {
        if (user.FacilityId <= 0) return null;
        var assigned = await GetAssignedCostCenterAsync(user.FacilityId);
        if (assigned.HasValue)
            return centers.Any(center => center.IsActive && center.Code > 0 && center.Code == assigned) ? assigned : null;

        return MatchBranchCostCenter(ConfiguredFacilityName(user.FacilityId) ?? user.FacilityName, centers);
    }

    private async Task<int?> GetAssignedCostCenterAsync(int facilityId)
    {
        if (_db == null) return null;
        var key = CostCenterSettingKey(facilityId);
        var value = await _db.AppSettings.AsNoTracking().Where(setting => setting.Key == key)
            .Select(setting => setting.Value).SingleOrDefaultAsync();
        return value == null ? null : JsonSerializer.Deserialize<int?>(value);
    }

    private static string CostCenterSettingKey(int facilityId) => $"BranchIssuanceCostCenter:{facilityId}";

    private static string? ConfiguredFacilityName(int facilityId) => Facility.All.FirstOrDefault(facility => facility.Id == facilityId)?.Name;

    private static List<PurposeOptionDto> ActiveCostCenters(IEnumerable<CostCenterEnumItem> centers)
        => centers.Where(center => center.IsActive && center.Code > 0).DistinctBy(center => center.Code)
            .Select(center => new PurposeOptionDto { Code = center.Code, Title = center.Title }).ToList();

    private static int? MatchBranchCostCenter(string? facilityName, List<CostCenterEnumItem> centers)
    {
        var name = NormalizeCostCenterName(facilityName);
        if (name.Length == 0) return null;
        var matches = centers.Where(center => center.IsActive && center.Code > 0 && NormalizeCostCenterName(center.Title) == name)
            .Select(center => center.Code).Distinct().Take(2).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static string NormalizeCostCenterName(string? name)
    {
        var normalized = string.Concat((name ?? "").Where(char.IsLetterOrDigit)).Replace('ي', 'ی').Replace('ك', 'ک');
        foreach (var prefix in new[] { "انبارشعبه", "شعبه", "انبار" })
        {
            if (normalized.StartsWith(prefix, StringComparison.Ordinal) && normalized.Length > prefix.Length)
            {
                normalized = normalized[prefix.Length..];
                break;
            }
        }
        return normalized == "شمرنبورانی" ? "شمرونبورانی" : normalized;
    }
}
