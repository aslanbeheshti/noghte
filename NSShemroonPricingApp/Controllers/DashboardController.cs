using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// داشبورد (صفحه‌ی اول همه‌ی نقش‌ها): فقط خواندنی، فقط از دیتابیس اپ (بدون تماس ERP).
    /// خروجی بر اساس نقش فیلتر می‌شود — بخش‌های غیرمجاز null برمی‌گردند، نه 403.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse, Roles.Viewer)]
    public class DashboardController : ControllerBase
    {
        private readonly IDashboardService _dashboard;

        public DashboardController(IDashboardService dashboard) => _dashboard = dashboard;

        /// <summary>
        /// GET /api/dashboard[?from=yyyy-MM-dd&amp;to=yyyy-MM-dd] — from/to اختیاری فقط کارت‌های «روند فاکتورهای شعب» و «سهم شعب»
        /// (invoices.range) را روی بازه می‌برد؛ بدون آن‌ها = ماه جاری. بازه‌ی نامعتبر یا بیشتر از ۴۰۰ روز = 400.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            var (f, t, error) = DashboardService.ParseRange(from, to);
            if (error != null) return BadRequest(new { message = error });
            var user = CurrentUserAccessor.Get(HttpContext);
            return Ok(await _dashboard.GetAsync(user.Role, f, t, ct));
        }

        /// <summary>
        /// GET /api/dashboard/transfers-summary — حواله‌های در انتظار/مسدود ماه جاری؛ از ERP با کش ۵ دقیقه‌ای،
        /// بعد از نمایش داشبورد و جدا از آن خوانده می‌شود. خطای ERP = available:false (نه خطای HTTP).
        /// </summary>
        [HttpGet("transfers-summary")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> TransfersSummary(CancellationToken ct)
            => Ok(await _dashboard.TransfersSummaryAsync(ct));
    }
}
