using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// از توکن نشست، کاربر فعال و ماژول نشست را پیدا می‌کند (نتیجه در همان درخواست کش می‌شود).
    /// </summary>
    public class CurrentUserService : ICurrentUserService
    {
        private readonly AppDbContext _db;
        private string? _cachedToken;
        private CurrentUserInfo? _cached;

        public CurrentUserService(AppDbContext db)
        {
            _db = db;
        }

        public async Task<CurrentUserInfo?> GetCurrentUserAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            if (_cachedToken == token) return _cached;

            var now = DateTime.UtcNow;
            var row = await (
                from s in _db.UserSessions
                join u in _db.AppUsers on s.AppUserId equals u.Id
                where s.Token == token && !s.IsRevoked && s.ExpiresAt > now && u.IsActive
                select new CurrentUserInfo
                {
                    UserId = u.Id,
                    Username = u.Username,
                    DisplayName = u.DisplayName,
                    Role = u.PricingRole ?? "",
                    Module = s.Module,
                    ImpersonatorUserId = s.ImpersonatorUserId
                }).AsNoTracking().FirstOrDefaultAsync();

            _cachedToken = token;
            _cached = row;
            return row;
        }
    }
}
