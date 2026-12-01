using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSShemroonPricingApp.Application.Common;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// داشبورد شعبه. شعبه همیشه از نشست است (کاربر شعبه = شعبه‌ی خودش؛ ادمین در حال «ورود به‌جای» = همان شعبه؛
    /// ادمین کل بدون شعبه = مقایسه‌ی شعب مجاز). FacilityScope برای یکدستی با بقیه‌ی کنترلرهای شعبه.
    /// GET /api/branch/Dashboard      → فقط دیتابیس (فوری).
    /// GET /api/branch/Dashboard/erp  → اعداد ERP (بعد از رندر)، کش ۵ دقیقه برای هر شعبه؛ هیچ‌وقت 5xx نمی‌دهد.
    /// هیچ مسیر نوشتن ERP اینجا نیست.
    /// </summary>
    [ApiController]
    [Route("api/Dashboard")]
    [BranchAuthorize]
    [FacilityScope]
    public class BranchDashboardController : ControllerBase
    {
        private readonly BranchDashboardService _dashboard;
        private readonly BranchDashboardErpService _erp;

        public BranchDashboardController(BranchDashboardService dashboard, BranchDashboardErpService erp)
        {
            _dashboard = dashboard;
            _erp = erp;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var user = BranchCurrentUser.Get(HttpContext);
            return Ok(await _dashboard.GetAsync(user, TehranTime.Today()));
        }

        [HttpGet("erp")]
        public async Task<IActionResult> Erp()
        {
            var user = BranchCurrentUser.Get(HttpContext);
            return Ok(await _erp.GetAsync(user));
        }
    }
}
