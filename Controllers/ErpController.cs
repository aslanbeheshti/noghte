using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>وضعیت اتصال ERP (چیپ نوار بالا) و گرم کردن کش در پس‌زمینه. فقط خواندن از ERP.</summary>
    [ApiController]
    [Route("api/[controller]")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse, Roles.Viewer)]
    public class ErpController : ControllerBase
    {
        private readonly IErpStatusService _status;

        public ErpController(IErpStatusService status) => _status = status;

        /// <summary>GET /api/erp/status — {configured, connected, checkedAt, message, referenceFacilityTitle}؛ ~۶۰ ثانیه کش.</summary>
        [HttpGet("status")]
        public async Task<IActionResult> Status(CancellationToken ct) => Ok(await _status.GetAsync(ct));

        /// <summary>POST /api/erp/warmup — تازه کردن کش فاکتورهای خرید در پس‌زمینه (حداکثر هر ۳۰ دقیقه یک بار).</summary>
        [HttpPost("warmup")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public IActionResult Warmup() => Accepted(new { started = _status.TryStartPurchaseWarmup() });
    }
}
