using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// ساخت اولین ادمین از Bootstrap:AdminUsername/AdminPassword.
    /// دیتابیس تازه (هیچ Admin قیمت‌گذاری نیست): یک کاربر با PricingRole=Admin + پروفایل شعبه‌ی SuperAdmin با دسترسی همه‌ی شعب.
    /// دیتابیس موجود: اگر کاربر Bootstrap ادمین قیمت‌گذاری است و پروفایل شعبه ندارد، پروفایل SuperAdmin برایش ساخته می‌شود
    /// (رمزش عوض نمی‌شود). بعد از اولین اجرا، مقادیر Bootstrap را از تنظیمات سرور پاک کنید.
    /// </summary>
    public static class IdentityBootstrap
    {
        /// <returns>پیام‌های قابل لاگ (هیچ رمزی در آن‌ها نیست)</returns>
        public static List<string> Run(AppDbContext db, BranchDbContext branchDb, string? bootstrapUsername, string? bootstrapPassword)
        {
            var log = new List<string>();
            if (string.IsNullOrWhiteSpace(bootstrapUsername) || string.IsNullOrWhiteSpace(bootstrapPassword)) return log;
            var username = bootstrapUsername.Trim();

            if (!db.AppUsers.Any(u => u.PricingRole == Roles.Admin))
            {
                var existing = db.AppUsers.FirstOrDefault(u => u.Username == username);
                if (existing != null)
                {
                    existing.PricingRole = Roles.Admin;
                    existing.IsActive = true;
                    existing.PasswordHash = PasswordHasher.Hash(bootstrapPassword);
                }
                else
                {
                    db.AppUsers.Add(new AppUser
                    {
                        Username = username,
                        DisplayName = "مدیر سیستم",
                        PasswordHash = PasswordHasher.Hash(bootstrapPassword),
                        PricingRole = Roles.Admin,
                        IsActive = true
                    });
                }
                db.SaveChanges();
                log.Add("اولین Admin ساخته شد: " + username + ". مقادیر Bootstrap را از تنظیمات پاک کنید.");
            }

            var admin = db.AppUsers.FirstOrDefault(u => u.Username == username && u.PricingRole == Roles.Admin);
            if (admin != null && !branchDb.BranchProfiles.Any(p => p.AppUserId == admin.Id))
            {
                branchDb.BranchProfiles.Add(new BranchProfile
                {
                    AppUserId = admin.Id,
                    BranchRole = BranchRoles.SuperAdmin,
                    FacilityId = 0,
                    FacilityName = "ادمین کل",
                    ErpUsername = "",
                    ErpPasswordEncrypted = "",
                    HasAllFacilityAccess = true,
                    IsActive = true
                });
                branchDb.SaveChanges();
                log.Add("پروفایل شعبه‌ی SuperAdmin برای " + username + " ساخته شد.");
            }

            return log;
        }

        /// <summary>
        /// پروفایل شعبه‌ی «ادمین کل» برای Admin پنل مرکزی: SuperAdmin، شعبه‌ی ۰، دسترسی همه‌ی شعب، بدون اکانت ERP
        /// (همان پروفایلی که Run و مایگریشن Branch_Initial می‌سازند).
        /// </summary>
        public static BranchProfile NewAdminBranchProfile(int appUserId) => new()
        {
            AppUserId = appUserId,
            BranchRole = BranchRoles.SuperAdmin,
            FacilityId = 0,
            FacilityName = "ادمین کل",
            ErpUsername = "",
            ErpPasswordEncrypted = "",
            HasAllFacilityAccess = true,
            IsActive = true
        };

        /// <summary>
        /// خودترمیمی هنگام شروع برنامه (همیشه، مستقل از Bootstrap): هر Admin فعال پنل مرکزی که هیچ ردیف پروفایل شعبه
        /// ندارد، پروفایل «ادمین کل» می‌گیرد. اگر پروفایلی دارد (حتی غیرفعال یا با نقش Branch) دست نمی‌خورد — تصمیم عمدی است.
        /// تکرارپذیر (idempotent). اگر schema/جدول branch هنوز ساخته نشده (مایگریشن اجرا نشده)، خطا گرفته و در پیام‌ها
        /// برگردانده می‌شود تا برنامه بالا بیاید؛ شروع بعدی دوباره تلاش می‌کند.
        /// </summary>
        /// <returns>پیام‌های قابل لاگ (بدون رمز) و اینکه خطایی رخ داد یا نه</returns>
        public static (List<string> Messages, bool Failed) EnsureAdminBranchProfiles(AppDbContext db, BranchDbContext branchDb)
        {
            var log = new List<string>();
            try
            {
                var admins = db.AppUsers.AsNoTracking()
                    .Where(u => u.IsActive && u.PricingRole == Roles.Admin)
                    .Select(u => new { u.Id, u.Username })
                    .ToList();
                if (admins.Count == 0) return (log, false);

                var ids = admins.Select(a => a.Id).ToList();
                var withProfile = branchDb.BranchProfiles.AsNoTracking()
                    .Where(p => ids.Contains(p.AppUserId))
                    .Select(p => p.AppUserId)
                    .ToHashSet();
                var missing = admins.Where(a => !withProfile.Contains(a.Id)).ToList();
                if (missing.Count == 0) return (log, false);

                foreach (var a in missing) branchDb.BranchProfiles.Add(NewAdminBranchProfile(a.Id));
                branchDb.SaveChanges();
                foreach (var a in missing)
                    log.Add("پروفایل شعبه‌ی «ادمین کل» برای Admin پنل مرکزی " + a.Username + " (شناسه " + a.Id + ") خودکار ساخته شد.");
                return (log, false);
            }
            catch (Exception ex)
            {
                // دیتابیس/schema branch آماده نیست: برنامه بالا بیاید
                log.Add("ساخت خودکار پروفایل «ادمین کل» برای Admin‌های پنل مرکزی انجام نشد (" + ex.GetType().Name + ": " + ex.Message +
                        "). اگر مایگریشن BranchDbContext اجرا نشده، «dotnet ef database update --context BranchDbContext» را اجرا کنید.");
                return (log, true);
            }
        }
    }
}
