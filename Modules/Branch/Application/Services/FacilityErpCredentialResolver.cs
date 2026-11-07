using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// اولین پروفایل شعبه‌ی فعال (با کاربر واحد فعال و یوزرنیم ERP) برای یک شعبه را پیدا می‌کند
    /// و CurrentUserInfo مصنوعی می‌سازد (snapshot شبانه، نمای «همه‌ی شعب» ادمین).
    /// </summary>
    public class FacilityErpCredentialResolver : IFacilityErpCredentialResolver
    {
        private readonly BranchDbContext _branchDb;
        private readonly AppDbContext _db;
        private readonly ErpCredentialProtector _protector;

        public FacilityErpCredentialResolver(BranchDbContext branchDb, AppDbContext db, ErpCredentialProtector protector)
        {
            _branchDb = branchDb;
            _db = db;
            _protector = protector;
        }

        public async Task<CurrentUserInfo?> ResolveAsync(int facilityId)
        {
            var candidates = await _branchDb.BranchProfiles.AsNoTracking()
                .Where(p => p.FacilityId == facilityId && p.IsActive && p.ErpUsername != "" && p.ErpPasswordEncrypted != "")
                .OrderBy(p => p.AppUserId)
                .ToListAsync();
            if (candidates.Count == 0) return null;

            var ids = candidates.Select(p => p.AppUserId).ToList();
            var activeUsers = await _db.AppUsers.AsNoTracking()
                .Where(u => u.IsActive && ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Username);

            var profile = candidates.FirstOrDefault(p => activeUsers.ContainsKey(p.AppUserId));
            if (profile == null) return null;

            return new CurrentUserInfo
            {
                UserId = profile.AppUserId,
                Username = activeUsers[profile.AppUserId],
                FacilityId = facilityId,
                FacilityName = Facility.All.FirstOrDefault(f => f.Id == facilityId)?.Name ?? profile.FacilityName,
                ErpUsername = profile.ErpUsername,
                ErpPasswordDecrypted = _protector.Decrypt(profile.ErpPasswordEncrypted),
                Role = profile.BranchRole
            };
        }
    }
}
