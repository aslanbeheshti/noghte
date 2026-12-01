using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// «قیمت دستی» کالاها (بهای واحد پایه از تاریخ اجرا؛ در همه‌ی فاکتورهای بعدی بر قیمت روز مقدم است).
    /// Admin، Finance و Warehouse؛ Viewer دسترسی ندارد. حذف = غیرفعال‌سازی (سابقه می‌ماند). به ERP چیزی نوشته نمی‌شود.
    /// </summary>
    [ApiController]
    [Route("api/manual-prices")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
    public class ManualPricesController : ControllerBase
    {
        private readonly IManualPriceService _service;

        public ManualPricesController(IManualPriceService service)
        {
            _service = service;
        }

        /// <summary>GET /api/manual-prices?pfaId= — همه‌ی ردیف‌ها (فعال و غیرفعال) با علامت «جاری»/«آینده».</summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] int? pfaId, CancellationToken ct)
            => Ok(await _service.ListAsync(pfaId is > 0 ? pfaId : null, ct));

        /// <summary>GET /api/manual-prices/items — انتخاب‌گر کالا (آخرین قیمت ذخیره‌شده + کاتالوگ کالاهای ERP).</summary>
        [HttpGet("items")]
        public async Task<IActionResult> Items(CancellationToken ct)
            => Ok(await _service.ItemsAsync(ct));

        /// <summary>POST /api/manual-prices {pfaId, unitPrice, effectiveFrom, note?, code?, title?, unit?} — ردیف جدید.</summary>
        [HttpPost]
        public async Task<IActionResult> Add([FromBody] AddManualPriceRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                return Ok(await _service.AddAsync(request ?? new AddManualPriceRequest(), user.Username, ct));
            }
            catch (InvoiceException ex)
            {
                return StatusCode(ex.StatusCode, new { message = ex.Message });
            }
        }

        /// <summary>POST /api/manual-prices/{id}/deactivate — حذف (غیرفعال‌سازی با نام و زمان؛ ردیف می‌ماند).</summary>
        [HttpPost("{id:int}/deactivate")]
        public async Task<IActionResult> Deactivate(int id, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                return Ok(await _service.DeactivateAsync(id, user.Username, ct));
            }
            catch (InvoiceException ex)
            {
                return StatusCode(ex.StatusCode, new { message = ex.Message });
            }
        }
    }
}
