using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Infrastructure.Auth
{
    /// <summary>
    /// محدوده‌ی شعبه برای endpointهایی که شناسه‌ی شعبه را از درخواست می‌گیرند (بعد از BranchAuthorize اجرا می‌شود).
    /// ورودی‌های بررسی‌شده: پارامتر int به نام facilityId، پارامتر رشته‌ای facilityIds (با کاما)،
    /// و ویژگی int به نام FacilityId روی بدنه‌ی درخواست (مثل SaveSafetyStockRequest).
    /// قاعده (CurrentUserInfo.CanAccessFacility): کاربر شعبه فقط شعبه‌ی خودش؛ ادمین کل طبق HasAllFacilityAccess / AdminFacilityAccesses؛
    /// بقیه 403. endpointی که شعبه را از ورودی می‌گیرد و این برچسب را ندارد، در تست EndpointTable رد می‌شود.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public sealed class FacilityScopeAttribute : Attribute, IAsyncActionFilter
    {
        public const string DeniedMessage = "به داده‌ی این شعبه دسترسی ندارید.";

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var user = context.HttpContext.Items[BranchCurrentUser.ItemKey] as CurrentUserInfo;
            if (user == null || RequestedFacilities(context.ActionArguments).Any(id => !user.CanAccessFacility(id)))
            {
                context.Result = Forbidden();
                return;
            }
            await next();
        }

        public static ObjectResult Forbidden()
            => new(new { message = DeniedMessage }) { StatusCode = StatusCodes.Status403Forbidden };

        /// <summary>همه‌ی شناسه‌های شعبه‌ای که درخواست به آن‌ها اشاره می‌کند.</summary>
        public static IEnumerable<int> RequestedFacilities(IDictionary<string, object?> arguments)
        {
            foreach (var (name, value) in arguments)
            {
                if (value == null) continue;
                if (string.Equals(name, "facilityId", StringComparison.OrdinalIgnoreCase) && value is int id)
                {
                    yield return id;
                }
                else if (string.Equals(name, "facilityIds", StringComparison.OrdinalIgnoreCase) && value is string csv)
                {
                    foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(part.Trim(), out var fid)) yield return fid;
                }
                else if (BodyFacilityProperty(value.GetType()) is { } prop)
                {
                    yield return (int)prop.GetValue(value)!;
                }
            }
        }

        /// <summary>ویژگی int FacilityId روی یک نوع بدنه (کلاس، نه رشته)؛ وگرنه null.</summary>
        public static PropertyInfo? BodyFacilityProperty(Type type)
        {
            if (!type.IsClass || type == typeof(string)) return null;
            var p = type.GetProperty("FacilityId", BindingFlags.Public | BindingFlags.Instance);
            return p != null && p.PropertyType == typeof(int) ? p : null;
        }
    }
}
