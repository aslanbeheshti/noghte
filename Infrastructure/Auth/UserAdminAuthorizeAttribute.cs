using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// احراز هویت صفحه‌ی مشترک کاربران (/api/admin/users): نشست معتبر از هر ماژول (قیمت‌گذاری یا شعبه)،
    /// نه «ورود به‌جای کاربر»، و فراخوانی که UserAdminRights.CanOpenPage دارد (مدیر پنل مرکزی یا ادمین کل با دسترسی همه‌ی شعب).
    /// بدون توکن معتبر 401؛ بقیه 403. اجازه‌ها هر بار از دیتابیس خوانده می‌شوند (نه از نشست).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class UserAdminAuthorizeAttribute : Attribute, IAsyncAuthorizationFilter, IExplicitAuthMetadata
    {
        public const string RightsKey = "UserAdminRights";
        public const string Denied = "فقط مدیر پنل مرکزی یا ادمین کل شعبه (با دسترسی همه‌ی شعب) به مدیریت کاربران دسترسی دارد.";

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var session = await SessionAuth.ResolveAsync(context);
            if (session == null) return;
            if (session.ImpersonatorUserId != null)
            {
                context.Result = SessionAuth.Forbidden("در حالت «ورود به‌جای کاربر» مدیریت کاربران ممکن نیست.");
                return;
            }

            var rights = await LoadRightsAsync(context.HttpContext.RequestServices, session.UserId);
            if (!rights.CanOpenPage)
            {
                context.Result = SessionAuth.Forbidden(Denied);
                return;
            }

            context.HttpContext.Items[CurrentUserAccessor.ItemKey] = session;
            context.HttpContext.Items[RightsKey] = rights;
        }

        public static async Task<UserAdminRights> LoadRightsAsync(IServiceProvider services, int userId)
        {
            var db = services.GetRequiredService<AppDbContext>();
            var branchDb = services.GetRequiredService<BranchDbContext>();
            var user = await db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
            var profile = user == null ? null : await branchDb.BranchProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AppUserId == userId && p.IsActive);
            return UserAdminRights.Of(user, profile);
        }

        public static UserAdminRights Rights(HttpContext http)
            => http.Items[RightsKey] as UserAdminRights
               ?? throw new InvalidOperationException("UserAdminAuthorize روی این endpoint اعمال نشده است.");
    }
}
