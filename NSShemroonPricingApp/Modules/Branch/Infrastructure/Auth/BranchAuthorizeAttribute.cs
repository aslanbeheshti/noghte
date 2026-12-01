using NSSemroonBranchApp.Application.Interfaces;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PricingCurrentUser = NSShemroonPricingApp.Application.Interfaces.ICurrentUserService;

namespace NSSemroonBranchApp.Infrastructure.Auth
{
    /// <summary>
    /// احراز هویت endpointهای ماژول شعبه (معادل RoleAuthorize قیمت‌گذاری؛ فیلتر سراسری RequireExplicitAuthFilter آن را می‌شناسد).
    /// بدون توکن معتبر → 401؛ توکن ماژول دیگر، پروفایل شعبه‌ی غیرفعال/نبود، یا نقش شعبه‌ی نامجاز → 403.
    /// کاربر شعبه در HttpContext.Items ذخیره می‌شود (BranchCurrentUser.Get).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class BranchAuthorizeAttribute : Attribute, IAsyncAuthorizationFilter, IExplicitAuthMetadata
    {
        private readonly string[] _branchRoles;

        /// <param name="branchRoles">نقش‌های شعبه‌ی مجاز (BranchRoles)؛ خالی = هر کاربر شعبه.</param>
        public BranchAuthorizeAttribute(params string[] branchRoles)
        {
            _branchRoles = branchRoles;
        }

        public IReadOnlyList<string> AllowedRoles => _branchRoles;

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            // اگر روی متد هم BranchAuthorize هست، فقط همان (نزدیک‌ترین) تصمیم می‌گیرد
            var nearest = context.ActionDescriptor.FilterDescriptors
                .Where(f => f.Filter is BranchAuthorizeAttribute)
                .OrderByDescending(f => f.Scope)
                .Select(f => f.Filter)
                .FirstOrDefault();
            if (nearest != null && !ReferenceEquals(nearest, this)) return;

            var http = context.HttpContext;
            var token = CurrentUserAccessor.ReadBearer(http.Request);
            if (token == null)
            {
                context.Result = new UnauthorizedObjectResult(new { message = "ابتدا وارد شوید." });
                return;
            }

            var session = await http.RequestServices.GetRequiredService<PricingCurrentUser>().GetCurrentUserAsync(token);
            if (session == null)
            {
                context.Result = new UnauthorizedObjectResult(new { message = "نشست شما منقضی شده است. دوباره وارد شوید." });
                return;
            }
            if (session.Module != AppModules.Branch)
            {
                context.Result = Forbidden("این نشست برای ماژول شعبه نیست. از «تغییر ماژول» یا ورود دوباره استفاده کنید.");
                return;
            }

            var user = await http.RequestServices.GetRequiredService<ICurrentUserService>().GetCurrentUserAsync(token);
            if (user == null)
            {
                context.Result = Forbidden("به ماژول شعبه دسترسی ندارید.");
                return;
            }

            if (_branchRoles.Length > 0 && !_branchRoles.Contains(user.Role))
            {
                context.Result = Forbidden("فقط ادمین کل به این بخش دسترسی دارد.");
                return;
            }

            http.Items[BranchCurrentUser.ItemKey] = user;
        }

        private static ObjectResult Forbidden(string message)
            => new(new { message }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    public static class BranchCurrentUser
    {
        public const string ItemKey = "BranchCurrentUser";

        public static CurrentUserInfo Get(HttpContext http)
            => http.Items[ItemKey] as CurrentUserInfo
               ?? throw new InvalidOperationException("BranchAuthorize روی این endpoint اعمال نشده است.");
    }
}
