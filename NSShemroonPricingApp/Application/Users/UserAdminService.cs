using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Users
{
    // ------------------------------------------------------------------ قرارداد API (/api/admin/users)

    public class BranchAccessDto
    {
        public string Role { get; set; } = BranchRoles.Branch;
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public string ErpUsername { get; set; } = string.Empty;
        /// <summary>فقط «رمز ERP ثبت شده یا نه» — خود رمز هرگز به مرورگر نمی‌رود</summary>
        public bool HasErpPassword { get; set; }
        public bool HasAllFacilityAccess { get; set; }
        public List<int> AllowedFacilityIds { get; set; } = new();
        public bool IsActive { get; set; }
        /// <summary>«اجازه‌ی ثبت اصلاحات رسید» (تنظیم پروفایل؛ ادمین کل و ورود به‌جای کاربر همیشه مجازند)</summary>
        public bool CanEditReceipts { get; set; } = true;
        /// <summary>«دسترسی انحراف مصرف» (تنظیم پروفایل؛ پیش‌فرض خاموش؛ ادمین کل و ورود به‌جای کاربر همیشه مجازند)</summary>
        public bool CanUseConsumptionVariance { get; set; }
    }

    public class AdminUserDto
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>null = بدون دسترسی پنل مرکزی</summary>
        public string? PricingRole { get; set; }
        /// <summary>null = هیچ‌وقت پروفایل شعبه نداشته؛ IsActive=false = دسترسی شعبه بسته</summary>
        public BranchAccessDto? Branch { get; set; }
    }

    public class BranchAccessRequest
    {
        /// <summary>false = بستن دسترسی شعبه (پروفایل غیرفعال می‌شود و تنظیماتش می‌ماند)</summary>
        public bool Enabled { get; set; } = true;
        public string Role { get; set; } = BranchRoles.Branch;
        public int FacilityId { get; set; }
        public string? ErpUsername { get; set; }
        /// <summary>فقط نوشتنی؛ خالی = رمز فعلی بماند</summary>
        public string? ErpPassword { get; set; }
        public bool HasAllFacilityAccess { get; set; }
        public List<int> AllowedFacilityIds { get; set; } = new();
        /// <summary>«اجازه‌ی ثبت اصلاحات رسید»؛ null (کلاینت قدیمی/فیلد نفرستاده) = بدون تغییر (پروفایل تازه: true)</summary>
        public bool? CanEditReceipts { get; set; }
        /// <summary>«دسترسی انحراف مصرف»؛ null (کلاینت قدیمی/فیلد نفرستاده) = بدون تغییر (پروفایل تازه: false)</summary>
        public bool? CanUseConsumptionVariance { get; set; }
    }

    public class CreateAdminUserRequest
    {
        public string Username { get; set; } = string.Empty;
        public string? DisplayName { get; set; }
        public string Password { get; set; } = string.Empty;
        /// <summary>null = بدون دسترسی پنل مرکزی</summary>
        public string? PricingRole { get; set; }
        /// <summary>null = بدون دسترسی شعبه</summary>
        public BranchAccessRequest? Branch { get; set; }
    }

    public class UpdateAccountRequest
    {
        public string? DisplayName { get; set; }
        public bool IsActive { get; set; } = true;
        /// <summary>خالی = رمز تغییر نکند</summary>
        public string? NewPassword { get; set; }
    }

    public class PricingAccessRequest
    {
        /// <summary>null یا خالی = بدون دسترسی پنل مرکزی</summary>
        public string? Role { get; set; }
    }

    /// <summary>پاسخ ورود به‌جای کاربر — همان شکل قبلی برای Session.startImpersonation</summary>
    public class ImpersonationDto
    {
        public string Token { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
    }

    /// <summary>فراخوان: کاربر نشست، ماژول نشست، توکن فعلی (برای باطل نکردن نشست خودش) و اجازه‌ها</summary>
    public sealed record UserAdminCaller(int UserId, string Module, string? Token, UserAdminRights Rights);

    public sealed class UserAdminResult
    {
        public int Status { get; init; } = 200;
        public string? Message { get; init; }
        public object? Data { get; init; }
        public bool Ok => Status == 200;
        public static UserAdminResult Success(string message, object? data = null) => new() { Message = message, Data = data };
        public static UserAdminResult Fail(int status, string message) => new() { Status = status, Message = message };
    }

    /// <summary>
    /// صفحه‌ی مشترک کاربران هر دو ماژول (جایگزین «کاربران» قیمت‌گذاری و usermanagement شعبه).
    /// قواعد اجازه در UserAdminRights. نگهبان‌ها: آخرین مدیر فعال قیمت‌گذاری و آخرین ادمین کل فعال با دسترسی همه‌ی شعب
    /// حذف نمی‌شوند؛ کسی خودش را غیرفعال نمی‌کند یا دسترسی مدیریتی خودش را برنمی‌دارد.
    /// هر تغییر دسترسی، نشست‌های همان ماژول کاربر (و نشست‌های «به‌جای کاربر» که او ساخته) را باطل می‌کند.
    /// </summary>
    public class UserAdminService
    {
        public const int MinPasswordLength = 8;
        private readonly AppDbContext _db;
        private readonly BranchDbContext _branchDb;
        private readonly ErpCredentialProtector _protector;

        public UserAdminService(AppDbContext db, BranchDbContext branchDb, ErpCredentialProtector protector)
        {
            _db = db;
            _branchDb = branchDb;
            _protector = protector;
        }

        // ------------------------------------------------------------------ خواندن

        public async Task<List<AdminUserDto>> ListAsync()
        {
            var users = await _db.AppUsers.AsNoTracking().OrderBy(u => u.Username).ToListAsync();
            var profiles = await _branchDb.BranchProfiles.AsNoTracking().ToDictionaryAsync(p => p.AppUserId);
            var access = (await _branchDb.AdminFacilityAccesses.AsNoTracking().ToListAsync())
                .GroupBy(a => a.AppUserId).ToDictionary(g => g.Key, g => g.Select(a => a.FacilityId).OrderBy(x => x).ToList());
            return users.Select(u => ToDto(u, profiles.GetValueOrDefault(u.Id), access.GetValueOrDefault(u.Id))).ToList();
        }

        public async Task<AdminUserDto?> GetAsync(int id)
        {
            var u = await _db.AppUsers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (u == null) return null;
            var p = await _branchDb.BranchProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.AppUserId == id);
            var a = await _branchDb.AdminFacilityAccesses.AsNoTracking().Where(x => x.AppUserId == id).Select(x => x.FacilityId).OrderBy(x => x).ToListAsync();
            return ToDto(u, p, a);
        }

        private static AdminUserDto ToDto(AppUser u, BranchProfile? p, List<int>? allowed) => new()
        {
            Id = u.Id,
            Username = u.Username,
            DisplayName = u.DisplayName,
            IsActive = u.IsActive,
            CreatedAt = u.CreatedAt,
            PricingRole = u.PricingRole,
            Branch = p == null ? null : new BranchAccessDto
            {
                Role = p.BranchRole,
                FacilityId = p.FacilityId,
                FacilityName = AuthService.FacilityDisplayName(p),
                ErpUsername = p.ErpUsername,
                HasErpPassword = !string.IsNullOrEmpty(p.ErpPasswordEncrypted),
                HasAllFacilityAccess = p.HasAllFacilityAccess,
                AllowedFacilityIds = p.BranchRole == BranchRoles.SuperAdmin && !p.HasAllFacilityAccess ? allowed ?? new List<int>() : new List<int>(),
                IsActive = p.IsActive,
                CanEditReceipts = p.CanEditReceipts,
                CanUseConsumptionVariance = p.CanUseConsumptionVariance
            }
        };

        /// <summary>شعب قابل انتخاب (Branch:Facilities)</summary>
        public static List<object> FacilityOptions()
            => Facility.All.Select(f => (object)new { id = f.Id, name = f.Name }).ToList();

        // ------------------------------------------------------------------ ساخت

        public async Task<UserAdminResult> CreateAsync(UserAdminCaller caller, CreateAdminUserRequest request)
        {
            var username = (request.Username ?? "").Trim();
            if (username.Length is < 3 or > 100) return UserAdminResult.Fail(400, "نام کاربری باید بین ۳ تا ۱۰۰ کاراکتر باشد.");
            if ((request.Password ?? "").Length < MinPasswordLength) return UserAdminResult.Fail(400, $"رمز عبور حداقل {MinPasswordLength} کاراکتر باشد.");

            var pricingRole = NormalizePricingRole(request.PricingRole, out var roleError);
            if (roleError != null) return UserAdminResult.Fail(400, roleError);
            var wantsBranch = request.Branch != null && request.Branch.Enabled;
            if (pricingRole == null && !wantsBranch) return UserAdminResult.Fail(400, "حداقل دسترسی به یکی از ماژول‌ها (پنل مرکزی یا شعبه) را انتخاب کنید.");
            if (pricingRole != null && !caller.Rights.CanManagePricing) return UserAdminResult.Fail(403, "فقط مدیر پنل مرکزی می‌تواند دسترسی پنل مرکزی بدهد.");
            if (wantsBranch && !caller.Rights.CanManageBranch) return UserAdminResult.Fail(403, "فقط ادمین کل با دسترسی همه‌ی شعب می‌تواند دسترسی شعبه بدهد.");
            if (wantsBranch)
            {
                var err = ValidateBranch(request.Branch!);
                if (err != null) return UserAdminResult.Fail(400, err);
            }
            if (await _db.AppUsers.AnyAsync(u => u.Username == username)) return UserAdminResult.Fail(409, "این نام کاربری قبلاً ثبت شده است.");

            var user = new AppUser
            {
                Username = username,
                DisplayName = (request.DisplayName ?? "").Trim(),
                PasswordHash = PasswordHasher.Hash(request.Password!),
                PricingRole = pricingRole,
                IsActive = true
            };
            _db.AppUsers.Add(user);
            await _db.SaveChangesAsync();

            if (wantsBranch)
            {
                try
                {
                    var profile = new BranchProfile { AppUserId = user.Id };
                    _branchDb.BranchProfiles.Add(profile);
                    await ApplyBranchAsync(profile, request.Branch!);
                }
                catch
                {
                    // دو DbContext جدا: اگر پروفایل ثبت نشد، حساب نیمه‌کاره نماند
                    _db.AppUsers.Remove(user);
                    await _db.SaveChangesAsync();
                    throw;
                }
            }
            else if (pricingRole == Roles.Admin && request.Branch == null)
            {
                // قاعده‌ی سرور (نه ویرایش کاربر): Admin پنل مرکزی خودکار «ادمین کل» شعبه هم می‌شود، حتی اگر فراخوان
                // فقط مدیر پنل مرکزی باشد و اجازه‌ی تغییر شعبه نداشته باشد. اگر درخواست صریحاً شعبه را تعیین کرده
                // (حتی Enabled=false)، همان رعایت می‌شود.
                try
                {
                    await EnsureAdminBranchProfileAsync(user.Id);
                }
                catch
                {
                    _db.AppUsers.Remove(user);
                    await _db.SaveChangesAsync();
                    throw;
                }
            }

            return UserAdminResult.Success("کاربر " + username + " ساخته شد.", await GetAsync(user.Id));
        }

        // ------------------------------------------------------------------ حساب (نام، فعال، رمز)

        public async Task<UserAdminResult> UpdateAccountAsync(UserAdminCaller caller, int id, UpdateAccountRequest request)
        {
            var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return UserAdminResult.Fail(404, "کاربر پیدا نشد.");
            var profile = await _branchDb.BranchProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AppUserId == id);
            if (!caller.Rights.CoversAccount(user.PricingRole != null, profile != null && profile.IsActive))
                return UserAdminResult.Fail(403, "این کاربر به ماژولی دسترسی دارد که مدیریتش با شما نیست؛ حسابش را نمی‌توانید تغییر دهید.");
            if (!string.IsNullOrEmpty(request.NewPassword) && request.NewPassword.Length < MinPasswordLength)
                return UserAdminResult.Fail(400, $"رمز عبور حداقل {MinPasswordLength} کاراکتر باشد.");

            if (user.IsActive && !request.IsActive)
            {
                if (user.Id == caller.UserId) return UserAdminResult.Fail(400, "نمی‌توانید خودتان را غیرفعال کنید.");
                var guard = await LastAdminGuardAsync(user, profile, losesPricingAdmin: user.PricingRole == Roles.Admin, losesSuperAdmin: IsEffectiveSuperAdmin(user, profile));
                if (guard != null) return guard;
            }

            var statusChanged = user.IsActive != request.IsActive;
            var passwordChanged = !string.IsNullOrEmpty(request.NewPassword);
            user.DisplayName = (request.DisplayName ?? "").Trim();
            user.IsActive = request.IsActive;
            if (passwordChanged) user.PasswordHash = PasswordHasher.Hash(request.NewPassword!);

            // رمز/وضعیت حساب واحد → همه‌ی نشست‌ها (هر دو ماژول)
            if (statusChanged || passwordChanged) await RevokeAsync(caller, user.Id, module: null);
            await _db.SaveChangesAsync();
            return UserAdminResult.Success("حساب " + user.Username + " ذخیره شد.", await GetAsync(id));
        }

        // ------------------------------------------------------------------ دسترسی پنل مرکزی

        public async Task<UserAdminResult> SetPricingAsync(UserAdminCaller caller, int id, PricingAccessRequest request)
        {
            if (!caller.Rights.CanManagePricing) return UserAdminResult.Fail(403, "فقط مدیر پنل مرکزی می‌تواند دسترسی پنل مرکزی را تغییر دهد.");
            var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return UserAdminResult.Fail(404, "کاربر پیدا نشد.");
            var role = NormalizePricingRole(request.Role, out var roleError);
            if (roleError != null) return UserAdminResult.Fail(400, roleError);
            if (user.PricingRole == role) return UserAdminResult.Success("تغییری نبود.", await GetAsync(id));

            if (user.PricingRole == Roles.Admin && role != Roles.Admin)
            {
                if (user.Id == caller.UserId) return UserAdminResult.Fail(400, "نمی‌توانید نقش مدیر پنل مرکزی خودتان را بردارید.");
                if (user.IsActive && await _db.AppUsers.CountAsync(u => u.PricingRole == Roles.Admin && u.IsActive && u.Id != user.Id) == 0)
                    return UserAdminResult.Fail(400, "حداقل یک مدیر فعال قیمت‌گذاری باید باقی بماند.");
            }

            user.PricingRole = role;
            await RevokeAsync(caller, user.Id, AppModules.Pricing);
            await _db.SaveChangesAsync();
            // قاعده‌ی سرور (نه ویرایش کاربر؛ اجازه‌ی CanManageBranch لازم نیست): کسی که Admin پنل مرکزی شد و هیچ
            // پروفایل شعبه‌ای ندارد، خودکار «ادمین کل» شعبه می‌شود. پروفایل موجود (حتی غیرفعال/Branch) دست نمی‌خورد.
            if (role == Roles.Admin) await EnsureAdminBranchProfileAsync(user.Id);
            return UserAdminResult.Success(role == null ? "دسترسی پنل مرکزی " + user.Username + " بسته شد." : "دسترسی پنل مرکزی " + user.Username + " ذخیره شد.", await GetAsync(id));
        }

        // ------------------------------------------------------------------ دسترسی شعبه

        public async Task<UserAdminResult> SetBranchAsync(UserAdminCaller caller, int id, BranchAccessRequest request)
        {
            if (!caller.Rights.CanManageBranch) return UserAdminResult.Fail(403, "فقط ادمین کل با دسترسی همه‌ی شعب می‌تواند دسترسی شعبه را تغییر دهد.");
            var user = await _db.AppUsers.FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return UserAdminResult.Fail(404, "کاربر پیدا نشد.");
            var profile = await _branchDb.BranchProfiles.FirstOrDefaultAsync(p => p.AppUserId == id);

            if (!request.Enabled)
            {
                if (profile == null || !profile.IsActive) return UserAdminResult.Success("دسترسی شعبه از قبل بسته است.", await GetAsync(id));
                if (IsEffectiveSuperAdmin(user, profile))
                {
                    if (user.Id == caller.UserId) return UserAdminResult.Fail(400, "نمی‌توانید دسترسی ادمین کل خودتان را بردارید.");
                    if (await OtherEffectiveSuperAdminsAsync(user.Id) == 0) return UserAdminResult.Fail(400, "حداقل یک ادمین کل فعال با دسترسی همه‌ی شعب باید باقی بماند.");
                }
                profile.IsActive = false;
                await _branchDb.SaveChangesAsync();
                await RevokeAsync(caller, user.Id, AppModules.Branch);
                await _db.SaveChangesAsync();
                return UserAdminResult.Success("دسترسی شعبه‌ی " + user.Username + " بسته شد.", await GetAsync(id));
            }

            var err = ValidateBranch(request);
            if (err != null) return UserAdminResult.Fail(400, err);

            var keepsSuperAdmin = request.Role == BranchRoles.SuperAdmin && request.HasAllFacilityAccess;
            if (profile != null && IsEffectiveSuperAdmin(user, profile) && !keepsSuperAdmin)
            {
                if (user.Id == caller.UserId) return UserAdminResult.Fail(400, "نمی‌توانید دسترسی ادمین کل خودتان را بردارید.");
                if (await OtherEffectiveSuperAdminsAsync(user.Id) == 0) return UserAdminResult.Fail(400, "حداقل یک ادمین کل فعال با دسترسی همه‌ی شعب باید باقی بماند.");
            }

            if (profile == null)
            {
                profile = new BranchProfile { AppUserId = user.Id };
                _branchDb.BranchProfiles.Add(profile);
            }
            await ApplyBranchAsync(profile, request);

            // هر تغییر پروفایل شعبه: نشست‌های شعبه‌ی کاربر از نو (شعبه/نقش/اکانت ERP تازه)
            await RevokeAsync(caller, user.Id, AppModules.Branch);
            await _db.SaveChangesAsync();
            return UserAdminResult.Success("دسترسی شعبه‌ی " + user.Username + " ذخیره شد.", await GetAsync(id));
        }

        private static string? ValidateBranch(BranchAccessRequest r)
        {
            if (!BranchRoles.IsValid(r.Role)) return "نقش شعبه معتبر نیست.";
            var known = Facility.All.Select(f => f.Id).ToHashSet();
            if (r.Role == BranchRoles.Branch && (r.FacilityId == 0 || !known.Contains(r.FacilityId)))
                return "شعبه‌ی کاربر شعبه را از فهرست شعب انتخاب کنید.";
            if (r.Role == BranchRoles.SuperAdmin && r.FacilityId != 0 && !known.Contains(r.FacilityId))
                return "شعبه‌ی انتخاب‌شده در فهرست شعب نیست.";
            if (r.Role == BranchRoles.SuperAdmin && !r.HasAllFacilityAccess && (r.AllowedFacilityIds ?? new()).Any(f => !known.Contains(f)))
                return "یکی از شعب مجاز در فهرست شعب نیست.";
            if ((r.ErpUsername ?? "").Trim().Length > 100) return "یوزرنیم ERP بیش از حد بلند است.";
            return null;
        }

        private async Task ApplyBranchAsync(BranchProfile profile, BranchAccessRequest r)
        {
            profile.BranchRole = r.Role;
            profile.FacilityId = r.FacilityId;
            profile.FacilityName = r.FacilityId == 0 ? "ادمین کل" : Facility.All.First(f => f.Id == r.FacilityId).Name;
            profile.ErpUsername = (r.ErpUsername ?? "").Trim();
            if (!string.IsNullOrEmpty(r.ErpPassword)) profile.ErpPasswordEncrypted = _protector.Encrypt(r.ErpPassword);
            profile.HasAllFacilityAccess = r.Role == BranchRoles.SuperAdmin && r.HasAllFacilityAccess;
            if (r.CanEditReceipts.HasValue) profile.CanEditReceipts = r.CanEditReceipts.Value;
            if (r.CanUseConsumptionVariance.HasValue) profile.CanUseConsumptionVariance = r.CanUseConsumptionVariance.Value;
            profile.IsActive = true;
            await _branchDb.SaveChangesAsync();

            var existing = _branchDb.AdminFacilityAccesses.Where(a => a.AppUserId == profile.AppUserId);
            _branchDb.AdminFacilityAccesses.RemoveRange(existing);
            if (profile.BranchRole == BranchRoles.SuperAdmin && !profile.HasAllFacilityAccess)
            {
                foreach (var fid in (r.AllowedFacilityIds ?? new()).Distinct())
                    _branchDb.AdminFacilityAccesses.Add(new AdminFacilityAccess { AppUserId = profile.AppUserId, FacilityId = fid });
            }
            await _branchDb.SaveChangesAsync();
        }

        // ------------------------------------------------------------------ ورود به‌جای کاربر (فقط از نشست شعبه)

        public async Task<UserAdminResult> ImpersonateAsync(UserAdminCaller caller, int targetUserId)
        {
            if (caller.Module != AppModules.Branch) return UserAdminResult.Fail(403, "ورود به‌جای کاربر فقط از ماژول شعبه ممکن است.");
            if (targetUserId == caller.UserId) return UserAdminResult.Fail(400, "نمی‌توانید به‌جای خودتان وارد شوید.");

            var target = await _branchDb.BranchProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AppUserId == targetUserId && p.IsActive);
            var targetUser = target == null ? null : await _db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == targetUserId && u.IsActive);
            if (target == null || targetUser == null) return UserAdminResult.Fail(400, "کاربر مقصد پیدا نشد یا دسترسی شعبه‌اش غیرفعال است.");

            var callerProfile = await _branchDb.BranchProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AppUserId == caller.UserId && p.IsActive);
            if (callerProfile == null || callerProfile.BranchRole != BranchRoles.SuperAdmin)
                return UserAdminResult.Fail(403, "فقط ادمین کل شعبه می‌تواند به‌جای کاربر وارد شود.");
            if (!callerProfile.HasAllFacilityAccess)
            {
                var allowed = await _branchDb.AdminFacilityAccesses.Where(a => a.AppUserId == caller.UserId).Select(a => a.FacilityId).ToListAsync();
                if (!allowed.Contains(target.FacilityId))
                    return UserAdminResult.Fail(403, "شما به شعبه‌ی «" + AuthService.FacilityDisplayName(target) + "» دسترسی ندارید.");
            }

            // نشست شعبه به نام کاربر مقصد، با ثبت ادمینی که وارد شده (این نشست تغییر ماژول و مدیریت کاربران ندارد)
            var token = await AuthService.CreateSessionAsync(_db, targetUser.Id, AppModules.Branch, impersonatorUserId: caller.UserId);
            return UserAdminResult.Success("ورود به‌جای " + targetUser.Username, new ImpersonationDto
            {
                Token = token,
                Username = targetUser.Username,
                DisplayName = string.IsNullOrWhiteSpace(targetUser.DisplayName) ? targetUser.Username : targetUser.DisplayName,
                FacilityId = target.FacilityId,
                FacilityName = AuthService.FacilityDisplayName(target),
                Role = target.BranchRole
            });
        }

        // ------------------------------------------------------------------ کمکی‌ها

        /// <summary>اگر کاربر هیچ ردیف پروفایل شعبه ندارد، پروفایل «ادمین کل» (همان IdentityBootstrap) ساخته می‌شود.</summary>
        private async Task EnsureAdminBranchProfileAsync(int userId)
        {
            if (await _branchDb.BranchProfiles.AnyAsync(p => p.AppUserId == userId)) return;
            _branchDb.BranchProfiles.Add(IdentityBootstrap.NewAdminBranchProfile(userId));
            await _branchDb.SaveChangesAsync();
        }

        private static string? NormalizePricingRole(string? role, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(role)) return null;
            if (!Roles.IsValid(role)) { error = "نقش پنل مرکزی معتبر نیست."; return null; }
            return role;
        }

        /// <summary>ادمین کل مؤثر: حساب فعال + پروفایل فعال SuperAdmin با دسترسی همه‌ی شعب</summary>
        private static bool IsEffectiveSuperAdmin(AppUser user, BranchProfile? p)
            => user.IsActive && p != null && p.IsActive && p.BranchRole == BranchRoles.SuperAdmin && p.HasAllFacilityAccess;

        private async Task<int> OtherEffectiveSuperAdminsAsync(int exceptUserId)
        {
            var ids = await _branchDb.BranchProfiles.AsNoTracking()
                .Where(p => p.IsActive && p.BranchRole == BranchRoles.SuperAdmin && p.HasAllFacilityAccess && p.AppUserId != exceptUserId)
                .Select(p => p.AppUserId).ToListAsync();
            if (ids.Count == 0) return 0;
            return await _db.AppUsers.CountAsync(u => ids.Contains(u.Id) && u.IsActive);
        }

        private async Task<UserAdminResult?> LastAdminGuardAsync(AppUser user, BranchProfile? profile, bool losesPricingAdmin, bool losesSuperAdmin)
        {
            if (losesPricingAdmin && await _db.AppUsers.CountAsync(u => u.PricingRole == Roles.Admin && u.IsActive && u.Id != user.Id) == 0)
                return UserAdminResult.Fail(400, "حداقل یک مدیر فعال قیمت‌گذاری باید باقی بماند.");
            if (losesSuperAdmin && await OtherEffectiveSuperAdminsAsync(user.Id) == 0)
                return UserAdminResult.Fail(400, "حداقل یک ادمین کل فعال با دسترسی همه‌ی شعب باید باقی بماند.");
            return null;
        }

        /// <summary>
        /// نشست‌های کاربر (module=null یعنی همه) و نشست‌های «به‌جای کاربر» که او ساخته باطل می‌شوند؛
        /// نشست فعلی خود فراخوان (اگر کاربر خودش است) می‌ماند. SaveChanges با فراخوان است.
        /// </summary>
        private async Task RevokeAsync(UserAdminCaller caller, int userId, string? module)
        {
            var keep = userId == caller.UserId ? caller.Token : null;
            var sessions = await _db.UserSessions
                .Where(s => !s.IsRevoked && (s.AppUserId == userId || s.ImpersonatorUserId == userId) && (module == null || s.Module == module))
                .ToListAsync();
            foreach (var s in sessions)
            {
                if (keep != null && s.Token == keep) continue;
                s.IsRevoked = true;
            }
        }
    }
}
