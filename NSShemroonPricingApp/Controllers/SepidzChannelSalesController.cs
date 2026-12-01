using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// «فروش کالا به تفکیک کانال» (فاز A هزینه‌ی کانال): گزارش فقط از دیتابیس اپ (Admin، Finance و Viewer) و
    /// نگاشت روش فروش سپیدز → کانال ERP (مشاهده: هر سه نقش؛ ویرایش: Admin و Finance). دریافت داده با همان «دریافت فروش کالا از سپیدز».
    /// </summary>
    [ApiController]
    [Route("api/sepidz-channel-sales")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
    public class SepidzChannelSalesController : ControllerBase
    {
        private readonly ISepidzChannelSalesService _svc;

        public SepidzChannelSalesController(ISepidzChannelSalesService svc) => _svc = svc;

        private string User_ => CurrentUserAccessor.Get(HttpContext).Username;

        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Report([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            // نبود branchId = همه‌ی شعب؛ صفر یا منفی خطاست
            if (branchId is <= 0) return BadRequest(new { message = "شعبه معتبر نیست." });
            var (r, err) = await _svc.ReportAsync(new ChannelSalesQuery { From = f, To = t, BranchId = branchId }, ct);
            return r == null ? BadRequest(new { message = err }) : Ok(r);
        }

        [HttpGet("map")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetMap(CancellationToken ct) => Ok(await _svc.GetMapForUiAsync(ct));

        [HttpPut("map")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public async Task<IActionResult> SaveMap([FromBody] SepidzChannelMapConfig? request, CancellationToken ct)
        {
            if (request?.Methods == null) return BadRequest(new { message = "نگاشت کانال‌ها فرستاده نشد." });
            var error = await _svc.SaveMapAsync(request, User_, ct);
            if (error != null) return BadRequest(new { message = error });
            return Ok(await _svc.GetMapForUiAsync(ct));
        }
    }
}
