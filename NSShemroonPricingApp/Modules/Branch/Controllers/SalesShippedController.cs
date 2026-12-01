using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSShemroonPricingApp.Application.Common;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// داشبورد شعبه: «فروش در برابر مواد ارسالی از مرکز» (افزوده‌ی ۲۰۲۶-۱۱-۰۹).
    /// GET /api/branch/SalesShipped?period=week|month|year|all&amp;credit=true&amp;meal=false[&amp;facilityId=]
    /// کاربر شعبه فقط شعبه‌ی خودش (facilityId دیگر → 403 با FacilityScope)؛ ادمین کل شعبه‌ی مجاز انتخابی.
    /// فقط ماه‌های «تأیید نهایی»شده در پنل مرکزی عدد دارند. فقط خواندن از دیتابیس اپ؛ هیچ مسیر ERP.
    /// </summary>
    [ApiController]
    [Route("api/SalesShipped")]
    [BranchAuthorize]
    [FacilityScope]
    public class SalesShippedController : ControllerBase
    {
        private readonly BranchSalesShippedService _svc;

        public SalesShippedController(BranchSalesShippedService svc)
        {
            _svc = svc;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? period, [FromQuery] int? facilityId,
            [FromQuery] bool credit = true, [FromQuery] bool meal = false, CancellationToken ct = default)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            var (r, err, status) = await _svc.GetAsync(user, facilityId, period, credit, meal, TehranTime.Today(), ct);
            return r == null ? StatusCode(status, new { message = err }) : Ok(r);
        }
    }
}
