using System.Security.Cryptography;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Infrastructure.Auth
{
    /// <summary>
    /// پیاده‌سازی ICurrentUserService ماژول شعبه روی جدول‌های واحد:
    /// نشست (dbo.UserSessions با Module="branch") + کاربر فعال (dbo.AppUsers) + پروفایل فعال شعبه (branch.BranchProfiles).
    /// شکل CurrentUserInfo مثل قبل است (شامل رمز ERP رمزگشایی‌شده) تا کنترلرهای شعبه دست نخورند.
    /// نتیجه در همان درخواست کش می‌شود (BranchAuthorize و کنترلر هر دو صدا می‌زنند).
    /// </summary>
    public class CurrentUserService : ICurrentUserService
    {
        private readonly AppDbContext _db;
        private readonly BranchDbContext _branchDb;
        private readonly ErpCredentialProtector _protector;
        private readonly ILogger<CurrentUserService> _logger;
        private string? _cachedToken;
        private CurrentUserInfo? _cached;

        public CurrentUserService(AppDbContext db, BranchDbContext branchDb, ErpCredentialProtector protector, ILogger<CurrentUserService> logger)
        {
            _db = db;
            _branchDb = branchDb;
            _protector = protector;
            _logger = logger;
        }

        public async Task<CurrentUserInfo?> GetCurrentUserAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            if (_cachedToken == token) return _cached;

            var now = DateTime.UtcNow;
            var row = await (
                from s in _db.UserSessions
                join u in _db.AppUsers on s.AppUserId equals u.Id
                where s.Token == token && !s.IsRevoked && s.ExpiresAt > now && u.IsActive && s.Module == AppModules.Branch
                select new { u.Id, u.Username, s.ImpersonatorUserId }).AsNoTracking().FirstOrDefaultAsync();

            CurrentUserInfo? result = null;
            if (row != null)
            {
                var profile = await _branchDb.BranchProfiles.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.AppUserId == row.Id && p.IsActive);
                if (profile != null)
                {
                    result = new CurrentUserInfo
                    {
                        UserId = row.Id,
                        Username = row.Username,
                        FacilityId = profile.FacilityId,
                        FacilityName = AuthService.FacilityDisplayName(profile),
                        ErpUsername = profile.ErpUsername,
                        ErpPasswordDecrypted = Decrypt(profile.ErpPasswordEncrypted, row.Id),
                        Role = profile.BranchRole,
                        ImpersonatorUserId = row.ImpersonatorUserId,
                        HasAllFacilityAccess = profile.BranchRole == BranchRoles.SuperAdmin && profile.HasAllFacilityAccess,
                        CanEditReceipts = profile.CanEditReceipts,
                        CanUseConsumptionVariance = profile.CanUseConsumptionVariance
                    };
                    // دسترسی ادمین کل محدود به شعب AdminFacilityAccesses (برای FacilityScope و نمای همه‌ی شعب)
                    if (profile.BranchRole == BranchRoles.SuperAdmin && !profile.HasAllFacilityAccess)
                    {
                        result.AllowedFacilityIds = await _branchDb.AdminFacilityAccesses.AsNoTracking()
                            .Where(a => a.AppUserId == row.Id)
                            .Select(a => a.FacilityId)
                            .ToListAsync();
                    }
                }
            }

            _cachedToken = token;
            _cached = result;
            return result;
        }

        private string Decrypt(string encrypted, int userId)
        {
            if (string.IsNullOrEmpty(encrypted)) return string.Empty;
            try
            {
                return _protector.Decrypt(encrypted);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                // رمز با کلید دیگری ذخیره شده؛ ادمین باید رمز ERP این کاربر را دوباره وارد کند (خود رمز لاگ نمی‌شود)
                _logger.LogWarning("رمز ERP پروفایل شعبه‌ی کاربر {UserId} رمزگشایی نشد.", userId);
                return string.Empty;
            }
        }
    }
}
