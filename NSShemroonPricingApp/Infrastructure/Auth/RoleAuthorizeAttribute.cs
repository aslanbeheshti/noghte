using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Domain.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace NSShemroonPricingApp.Infrastructure.Auth
{
    /// <summary>
    /// نشانه‌ی «این endpoint صراحتاً احراز هویت دارد» برای فیلتر سراسری RequireExplicitAuthFilter.
    /// RoleAuthorize (قیمت‌گذاری)، BranchAuthorize (شعبه) و SessionAuthorize (فقط /api/auth) آن را دارند.
    /// </summary>
    public interface IExplicitAuthMetadata { }

    /// <summary>
    /// بررسی توکن نشست (Bearer) و نقش پنل مرکزی، برای endpointهای پنل مرکزی.
    /// بدون توکن معتبر → 401؛ توکن ماژول دیگر، نشست «به‌جای کاربر» یا نقش نامجاز → 403.
    /// کاربر پیدا‌شده در HttpContext.Items ذخیره می‌شود (CurrentUserAccessor.Get).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class RoleAuthorizeAttribute : Attribute, IAsyncAuthorizationFilter, IExplicitAuthMetadata
    {
        private readonly string[] _roles;

        /// <param name="roles">نقش‌های مجاز؛ خالی یعنی هر کاربر واردشده با نقش پنل مرکزی.</param>
        public RoleAuthorizeAttribute(params string[] roles)
        {
            _roles = roles;
        }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            // اگر روی متد هم RoleAuthorize هست، فقط همان (نزدیک‌ترین) تصمیم می‌گیرد
            var nearest = context.ActionDescriptor.FilterDescriptors
                .Where(f => f.Filter is RoleAuthorizeAttribute)
                .OrderByDescending(f => f.Scope)
                .Select(f => f.Filter)
                .FirstOrDefault();
            if (nearest != null && !ReferenceEquals(nearest, this)) return;

            var user = await SessionAuth.ResolveAsync(context);
            if (user == null) return;

            // توکن به ماژولش بسته است: توکن شعبه روی API قیمت‌گذاری پذیرفته نمی‌شود
            if (user.Module != AppModules.Pricing || user.ImpersonatorUserId != null)
            {
                context.Result = SessionAuth.Forbidden("این نشست برای پنل مرکزی نیست. از «تغییر ماژول» یا ورود دوباره استفاده کنید.");
                return;
            }

            if (!Roles.IsValid(user.Role) || (_roles.Length > 0 && !_roles.Contains(user.Role)))
            {
                context.Result = SessionAuth.Forbidden("به این بخش دسترسی ندارید.");
                return;
            }

            context.HttpContext.Items[CurrentUserAccessor.ItemKey] = user;
        }
    }

    /// <summary>
    /// هر نشست معتبر، از هر ماژول — فقط برای endpointهای مشترک /api/auth (me، logout، switch-module).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class SessionAuthorizeAttribute : Attribute, IAsyncAuthorizationFilter, IExplicitAuthMetadata
    {
        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var user = await SessionAuth.ResolveAsync(context);
            if (user != null) context.HttpContext.Items[CurrentUserAccessor.ItemKey] = user;
        }
    }

    internal static class SessionAuth
    {
        /// <summary>توکن را می‌خواند و نشست را پیدا می‌کند؛ اگر نبود 401 می‌گذارد و null برمی‌گرداند.</summary>
        public static async Task<CurrentUserInfo?> ResolveAsync(AuthorizationFilterContext context)
        {
            var http = context.HttpContext;
            var token = CurrentUserAccessor.ReadBearer(http.Request);
            if (token == null)
            {
                context.Result = new UnauthorizedObjectResult(new { message = "ابتدا وارد شوید." });
                return null;
            }

            var service = http.RequestServices.GetRequiredService<ICurrentUserService>();
            var user = await service.GetCurrentUserAsync(token);
            if (user == null)
            {
                context.Result = new UnauthorizedObjectResult(new { message = "نشست شما منقضی شده است. دوباره وارد شوید." });
                return null;
            }
            return user;
        }

        public static ObjectResult Forbidden(string message)
            => new(new { message }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    /// <summary>
    /// فیلتر سراسری ایمنی: هر action که نه RoleAuthorize/BranchAuthorize/SessionAuthorize دارد و نه صراحتاً [AllowAnonymous]، رد می‌شود (401).
    /// تا endpoint جدیدی که برچسب نقش را فراموش کرده، بی‌صدا باز نماند.
    /// </summary>
    public sealed class RequireExplicitAuthFilter : IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            var metadata = context.ActionDescriptor.EndpointMetadata;
            if (metadata.Any(m => m is IExplicitAuthMetadata || m is Microsoft.AspNetCore.Authorization.IAllowAnonymous)) return;
            context.Result = new UnauthorizedObjectResult(new { message = "ابتدا وارد شوید." });
        }
    }

    public static class CurrentUserAccessor
    {
        public const string ItemKey = "CurrentUser";

        public static CurrentUserInfo Get(HttpContext http)
            => http.Items[ItemKey] as CurrentUserInfo
               ?? throw new InvalidOperationException("RoleAuthorize روی این endpoint اعمال نشده است.");

        public static string? ReadBearer(HttpRequest request)
        {
            var header = request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
            var token = header.Substring("Bearer ".Length).Trim();
            return token.Length == 0 ? null : token;
        }
    }
}
