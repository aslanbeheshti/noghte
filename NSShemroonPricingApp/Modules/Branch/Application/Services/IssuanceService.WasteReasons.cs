using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Application.Services;

public partial class IssuanceService
{
    private const string WasteReasonSettingKey = "BranchWasteIssuanceReasonCodes";
    private readonly AppDbContext? _db;
    private readonly IFacilityErpCredentialResolver? _credentialResolver;

    public async Task<WasteReasonSettingsDto> GetWasteReasonSettingsAsync(CurrentUserInfo user)
        => new(await ReadAdminWasteReasonsAsync(user), await GetAllowedWasteReasonsAsync());

    public async Task<WasteReasonSettingsDto?> SetWasteReasonSettingsAsync(CurrentUserInfo user, int[]? allowedCodes)
    {
        if (allowedCodes is not { Length: > 0 } || allowedCodes.Any(code => code <= 0)) return null;
        var options = await ReadAdminWasteReasonsAsync(user);
        var selection = allowedCodes.ToHashSet();
        var selected = options.Where(option => selection.Contains(option.Code)).Select(option => option.Code).ToArray();
        if (selected.Length != selection.Count) return null;

        await SaveIssuanceSettingAsync(WasteReasonSettingKey, selected, user);
        return new WasteReasonSettingsDto(options, selected);
    }

    private async Task SaveIssuanceSettingAsync<T>(string key, T value, CurrentUserInfo user)
    {
        var db = _db ?? throw new InvalidOperationException("تنظیمات حواله به پایگاه داده دسترسی ندارد.");
        var setting = await db.AppSettings.FindAsync(key);
        if (setting == null)
        {
            setting = new AppSetting { Key = key };
            db.AppSettings.Add(setting);
        }
        setting.Value = JsonSerializer.Serialize(value);
        setting.UpdatedAt = DateTime.UtcNow;
        setting.UpdatedBy = user.Username;
        await db.SaveChangesAsync();
    }

    private async Task<int[]?> GetAllowedWasteReasonsAsync()
    {
        if (_db == null) return null;
        var value = await _db.AppSettings.AsNoTracking().Where(setting => setting.Key == WasteReasonSettingKey)
            .Select(setting => setting.Value).SingleOrDefaultAsync();
        return value == null ? null : JsonSerializer.Deserialize<int[]>(value) ?? throw new JsonException();
    }

    private async Task<RegisterIssuanceResultDto?> ValidateWasteReasonAsync(IErpClient erpClient, int code)
    {
        try
        {
            var allowed = await GetAllowedWasteReasonsAsync();
            if (allowed == null) return null;
            if (allowed.Contains(code) && (await ReadWasteReasonsAsync(erpClient))
                .Any(reason => reason.Code == code)) return null;
            return new RegisterIssuanceResultDto { Message = "این ریزعلت ضایعات برای شعبه مجاز نیست. از فهرست فعلی انتخاب کنید." };
        }
        catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
        {
            return new RegisterIssuanceResultDto { Message = "بررسی ریزعلت ضایعات ناموفق بود. دوباره تلاش کنید." };
        }
    }

    private Task<List<PurposeOptionDto>> ReadAdminWasteReasonsAsync(CurrentUserInfo user)
        => ReadAdminIssuanceCatalogAsync(user, ReadWasteReasonsAsync);

    private async Task<T> ReadAdminIssuanceCatalogAsync<T>(CurrentUserInfo user, Func<IErpClient, Task<T>> read)
    {
        if (HasIssuanceReaderCredentials(user))
        {
            try { return await read(_erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted)); }
            catch (ErpException ex) when (ex.IsAuthFailure || ex.StatusCode is 401 or 403) { }
        }

        if (_credentialResolver != null)
        {
            foreach (var facilityId in Facility.All.Select(facility => facility.Id).Prepend(user.FacilityId)
                .Where(id => id > 0 && user.CanAccessFacility(id)).Distinct())
            {
                var credentials = await _credentialResolver.ResolveAsync(facilityId);
                if (credentials == null || !HasIssuanceReaderCredentials(credentials)) continue;
                try { return await read(_erpClientFactory.CreateForBranch(credentials.ErpUsername, credentials.ErpPasswordDecrypted)); }
                catch (ErpException ex) when (ex.IsAuthFailure || ex.StatusCode is 401 or 403) { }
            }
        }
        throw new ErpRequestFailedException("برای خواندن فهرست، حساب ERP فعالی در دسترس نیست.");
    }

    private static bool HasIssuanceReaderCredentials(CurrentUserInfo user)
        => !string.IsNullOrWhiteSpace(user.ErpUsername) && !string.IsNullOrEmpty(user.ErpPasswordDecrypted);
}
