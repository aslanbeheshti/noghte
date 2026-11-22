using System.Security.Cryptography;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// ورود واحد برای هر دو ماژول. یک کاربر (AppUsers) و یک رمز؛ توکن هر نشست به یک ماژول بسته است.
    /// قیمت‌گذاری: PricingRole غیر null. شعبه: پروفایل فعال در branch.BranchProfiles.
    /// </summary>
    public class AuthService : IAuthService
    {
        public const int SessionDurationHours = 12;
        /// <summary>بعد از این تعداد رمز اشتباه پیاپی، یوزرنیم قفل می‌شود</summary>
        public const int MaxFailedLogins = 5;
        /// <summary>مدت قفل موقت ورود</summary>
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
        /// <summary>سقف تلاش با یوزرنیم ناموجود از یک IP در پنجره‌ی قفل (جلوی ساختن بی‌حد کلید در حافظه)</summary>
        public const int MaxUnknownUserFailuresPerIp = 20;
        private const string InvalidCredentials = "نام کاربری یا رمز عبور اشتباه است.";
        public const string LockedMessage = "به‌خاطر چند تلاش ناموفق، این حساب تا ۵ دقیقه قفل است.";
        private const string SessionExpired = "نشست شما منقضی شده است. دوباره وارد شوید.";

        private readonly AppDbContext _db;
        private readonly BranchDbContext _branchDb;
        private readonly IMemoryCache _cache;
        private readonly TimeProvider _clock;
        private readonly ILogger<AuthService> _logger;

        // بدون IMemoryCache در DI (فقط تست‌ها): یک کش مشترک، تا شمارش بین درخواست‌ها (scopeها) بماند
        private static readonly Lazy<IMemoryCache> FallbackCache = new(() => new MemoryCache(new MemoryCacheOptions()));

        public AuthService(AppDbContext db, BranchDbContext branchDb, IMemoryCache? cache = null, TimeProvider? clock = null, ILogger<AuthService>? logger = null)
        {
            _db = db;
            _branchDb = branchDb;
            _cache = cache ?? FallbackCache.Value;
            _clock = clock ?? TimeProvider.System;
            _logger = logger ?? NullLogger<AuthService>.Instance;
        }

        public static string NoModuleAccess(string module) => "به ماژول «" + AppModules.Title(module) + "» دسترسی ندارید.";

        public async Task<LoginResult> LoginAsync(string username, string password, string module, string? clientIp = null)
        {
            if (!AppModules.IsValid(module)) return LoginResult.Fail(400, "ماژول را انتخاب کنید.");
            var now = _clock.GetUtcNow().UtcDateTime;
            var ip = string.IsNullOrWhiteSpace(clientIp) ? "-" : clientIp;

            var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Username == username && u.IsActive);
            if (user == null)
            {
                // یوزرنیم ناموجود: هیچ ردیفی در دیتابیس ساخته نمی‌شود؛ شمارش فقط در حافظه (به‌ازای یوزرنیم و به‌ازای IP)
                // و رفتار مثل یوزرنیم واقعی (بعد از ۵ تلاش همان پیام قفل)، تا وجود کاربر لو نرود
                return UnknownUserFailure(username, module, ip, now);
            }

            // حساب قفل است: رمز اصلاً بررسی نمی‌شود
            if (user.LockedUntil != null && user.LockedUntil > now)
            {
                LogFailure(username, module, ip, "locked");
                return LoginResult.Fail(429, LockedMessage);
            }

            if (!PasswordHasher.Verify(password, user.PasswordHash))
            {
                // افزایش اتمی شمارنده (دو درخواست هم‌زمان هر دو شمرده می‌شوند)، سپس قفل در صورت رسیدن به سقف
                await _db.AppUsers.Where(u => u.Id == user.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.FailedLoginCount, u => u.FailedLoginCount + 1));
                var lockUntil = now + LockoutDuration;
                var locked = await _db.AppUsers.Where(u => u.Id == user.Id && u.FailedLoginCount >= MaxFailedLogins)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.LockedUntil, lockUntil).SetProperty(u => u.FailedLoginCount, 0));
                LogFailure(username, module, ip, locked > 0 ? "wrong password, locked" : "wrong password");
                return locked > 0 ? LoginResult.Fail(429, LockedMessage) : LoginResult.Fail(401, InvalidCredentials);
            }

            // رمز درست: شمارنده و قفل منقضی‌شده پاک می‌شوند (حتی اگر بعداً 403 ماژول بگیرد)
            if (user.FailedLoginCount != 0 || user.LockedUntil != null)
            {
                await _db.AppUsers.Where(u => u.Id == user.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.FailedLoginCount, 0).SetProperty(u => u.LockedUntil, (DateTime?)null));
            }

            // رمز درست است؛ حالا دسترسی به ماژول انتخاب‌شده (403 و نه 401: کاربر واقعی است ولی مجاز نیست)
            var profile = await ActiveProfileAsync(user.Id);
            if (!HasAccess(user, profile, module)) return LoginResult.Fail(403, NoModuleAccess(module));

            var token = await CreateSessionAsync(_db, user.Id, module, impersonatorUserId: null);
            return Describe(user, profile, module, token);
        }

        /// <summary>شمارش در حافظه با پایان پنجره (ResetAt) بر اساس TimeProvider؛ انقضای کش فقط برای پاک‌سازی است.</summary>
        private sealed record FailureWindow(int Count, DateTime ResetAt);

        private int PeekFailures(string key, DateTime now)
            => _cache.TryGetValue(key, out FailureWindow? w) && w != null && w.ResetAt > now ? w.Count : 0;

        private int BumpFailures(string key, DateTime now)
        {
            var count = PeekFailures(key, now) + 1;
            _cache.Set(key, new FailureWindow(count, now + LockoutDuration), LockoutDuration);
            return count;
        }

        private LoginResult UnknownUserFailure(string username, string module, string ip, DateTime now)
        {
            var userKey = "login-fail:u:" + (username.Length > 100 ? username[..100] : username).ToLowerInvariant();
            var ipKey = "login-fail:ip:" + ip;

            // به سقف رسیده: «قفل» تا ۵ دقیقه بعد از پنجمین تلاش (شمارش تمدید نمی‌شود)، مثل یوزرنیم واقعی
            var userCount = PeekFailures(userKey, now);
            if (userCount >= MaxFailedLogins)
            {
                LogFailure(username, module, ip, "unknown user, locked");
                return LoginResult.Fail(429, LockedMessage);
            }
            // سقف IP پر شده: کلید یوزرنیم تازه ساخته نمی‌شود (حافظه محدود می‌ماند) و همان پیام قفل.
            // فقط یوزرنیم‌های ناموجود را می‌بندد؛ کاربر واقعی پشت همان IP (مثلاً پراکسی) قفل نمی‌شود
            if (userCount == 0 && PeekFailures(ipKey, now) >= MaxUnknownUserFailuresPerIp)
            {
                LogFailure(username, module, ip, "unknown user, ip throttled");
                return LoginResult.Fail(429, LockedMessage);
            }

            BumpFailures(ipKey, now);
            userCount = BumpFailures(userKey, now);
            var locked = userCount >= MaxFailedLogins;
            LogFailure(username, module, ip, locked ? "unknown user, locked" : "unknown user");
            return locked ? LoginResult.Fail(429, LockedMessage) : LoginResult.Fail(401, InvalidCredentials);
        }

        /// <summary>ثبت هر ورود ناموفق (یوزرنیم، ماژول، IP)؛ رمز هرگز لاگ نمی‌شود.</summary>
        private void LogFailure(string username, string module, string ip, string reason)
            => _logger.LogWarning("ورود ناموفق: کاربر {Username}، ماژول {Module}، IP {Ip} ({Reason})",
                username.Length > 100 ? username[..100] : username, module, ip, reason);

        public async Task<LoginResult> SwitchModuleAsync(string token, string module)
        {
            if (!AppModules.IsValid(module)) return LoginResult.Fail(400, "ماژول معتبر نیست.");
            var now = DateTime.UtcNow;
            var session = await _db.UserSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Token == token && !s.IsRevoked && s.ExpiresAt > now);
            if (session == null) return LoginResult.Fail(401, SessionExpired);
            // «ورود به‌جای کاربر» فقط داخل ماژول شعبه می‌ماند
            if (session.ImpersonatorUserId != null) return LoginResult.Fail(403, "در حالت «ورود به‌جای کاربر» تغییر ماژول ممکن نیست.");
            if (session.Module == module) return LoginResult.Fail(400, "هم‌اکنون در همین ماژول هستید.");

            var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Id == session.AppUserId && u.IsActive);
            if (user == null) return LoginResult.Fail(401, SessionExpired);
            var profile = await ActiveProfileAsync(user.Id);
            if (!HasAccess(user, profile, module)) return LoginResult.Fail(403, NoModuleAccess(module));

            // باطل کردن شرطی (فقط اگر هنوز باطل نشده) و ساخت نشست تازه در یک تراکنش:
            // از دو تغییر ماژول هم‌زمان با یک توکن فقط یکی موفق می‌شود
            await using var tx = await _db.Database.BeginTransactionAsync();
            var revoked = await _db.UserSessions.Where(s => s.Id == session.Id && !s.IsRevoked)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRevoked, true));
            if (revoked == 0) return LoginResult.Fail(401, SessionExpired);
            // نشست تازه همان انقضای نشست اصلی را دارد؛ تغییر ماژول عمر نشست را بدون رمز تمدید نمی‌کند
            var newToken = await CreateSessionAsync(_db, user.Id, module, impersonatorUserId: null, expiresAt: session.ExpiresAt);
            await tx.CommitAsync();
            return Describe(user, profile, module, newToken);
        }

        public async Task<LoginResult?> DescribeSessionAsync(string token)
        {
            var now = DateTime.UtcNow;
            var session = await _db.UserSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Token == token && !s.IsRevoked && s.ExpiresAt > now);
            if (session == null) return null;
            var user = await _db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == session.AppUserId && u.IsActive);
            if (user == null) return null;
            var profile = await ActiveProfileAsync(user.Id);
            var result = Describe(user, profile, session.Module, token: null);
            result.Impersonated = session.ImpersonatorUserId != null;
            // نشست «به‌جای کاربر» تغییر ماژول ندارد
            if (result.Impersonated) result.Modules = new List<string> { AppModules.Branch };
            // صفحه‌ی مشترک کاربران: هرگز در نشست «به‌جای کاربر»
            result.CanManageUsers = !result.Impersonated && UserAdminRights.Of(user, profile).CanOpenPage;
            // «ثبت اصلاحات رسید» (صفحه‌ی رسیدهای دریافتی): همان قاعده‌ی گارد سرور در TransferService
            result.CanEditReceipts = session.Module == AppModules.Branch && profile != null
                && BranchRoles.MayEditReceipts(profile.BranchRole, result.Impersonated, profile.CanEditReceipts);
            // «انحراف مصرف روزانه»: همان قاعده‌ی گارد سرور در ConsumptionVarianceService
            result.CanUseConsumptionVariance = session.Module == AppModules.Branch && profile != null
                && BranchRoles.MayUseConsumptionVariance(profile.BranchRole, result.Impersonated, profile.CanUseConsumptionVariance);
            return result;
        }

        public async Task LogoutAsync(string token)
        {
            var session = await _db.UserSessions.FirstOrDefaultAsync(s => s.Token == token);
            if (session != null && !session.IsRevoked)
            {
                session.IsRevoked = true;
                await _db.SaveChangesAsync();
            }
        }

        public async Task<List<string>> GetModulesAsync(int userId)
        {
            var user = await _db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
            if (user == null) return new List<string>();
            return ModulesOf(user, await ActiveProfileAsync(userId));
        }

        private Task<BranchProfile?> ActiveProfileAsync(int userId)
            => _branchDb.BranchProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AppUserId == userId && p.IsActive);

        private static bool HasAccess(AppUser user, BranchProfile? profile, string module)
            => module == AppModules.Pricing ? Roles.IsValid(user.PricingRole) : profile != null && BranchRoles.IsValid(profile.BranchRole);

        private static List<string> ModulesOf(AppUser user, BranchProfile? profile)
            => AppModules.All.Where(m => HasAccess(user, profile, m)).ToList();

        private static LoginResult Describe(AppUser user, BranchProfile? profile, string module, string? token)
        {
            var isBranch = module == AppModules.Branch;
            return new LoginResult
            {
                Success = true,
                UserId = user.Id,
                Username = user.Username,
                DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName,
                Token = token,
                Module = module,
                Modules = ModulesOf(user, profile),
                Role = isBranch ? profile?.BranchRole : user.PricingRole,
                FacilityId = isBranch ? profile?.FacilityId : null,
                FacilityName = isBranch && profile != null ? FacilityDisplayName(profile) : null,
                Redirect = AppModules.Redirect(module)
            };
        }

        /// <summary>نام شعبه از لیست تأییدشده‌ی تنظیمات (Branch:Facilities:List)، وگرنه نام ذخیره‌شده در پروفایل.</summary>
        public static string FacilityDisplayName(BranchProfile profile)
        {
            var configured = Facility.All.FirstOrDefault(f => f.Id == profile.FacilityId)?.Name;
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            if (string.IsNullOrWhiteSpace(profile.FacilityName) && profile.FacilityId == 0) return "ادمین کل";
            return profile.FacilityName;
        }

        /// <summary>نشست تازه (توکن مات تصادفی) برای یک ماژول می‌سازد و ذخیره می‌کند. expiresAt: پیش‌فرض ۱۲ ساعت بعد.</summary>
        public static async Task<string> CreateSessionAsync(AppDbContext db, int userId, string module, int? impersonatorUserId, DateTime? expiresAt = null)
        {
            var token = GenerateToken();
            var now = DateTime.UtcNow;
            db.UserSessions.Add(new UserSession
            {
                AppUserId = userId,
                Token = token,
                CreatedAt = now,
                ExpiresAt = expiresAt ?? now.AddHours(SessionDurationHours),
                IsRevoked = false,
                Module = module,
                ImpersonatorUserId = impersonatorUserId
            });
            await db.SaveChangesAsync();
            return token;
        }

        private static string GenerateToken()
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").Replace("=", "");
        }
    }
}
