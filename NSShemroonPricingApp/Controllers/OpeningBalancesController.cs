using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// فی اولین انبارگردانی (ایمپورت از اکسل، به ازای PFA در انبار مبنا؛ منبع قیمت «محاسبه داخل اپ»). Admin و Finance.
    /// </summary>
    [ApiController]
    [Route("api/opening-balances")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class OpeningBalancesController : ControllerBase
    {
        private const long MaxFileBytes = 5 * 1024 * 1024;

        private readonly IOpeningBalanceService _service;
        private readonly ILogger<OpeningBalancesController> _logger;

        public OpeningBalancesController(IOpeningBalanceService service, ILogger<OpeningBalancesController> logger)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>GET /api/opening-balances — ردیف‌های انبار مبنا با وضعیت (استفاده می‌شود / بی‌اثر / ERP بررسی نشده).</summary>
        [HttpGet]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            return Ok(await _service.ListAsync(ct));
        }

        /// <summary>GET /api/opening-balances/template — قالب اکسل: PFAهای خام انبار مبنا که اولین گردششان انبارگردانی است و فی ندارند.</summary>
        [HttpGet("template")]
        public async Task<IActionResult> Template(CancellationToken ct)
        {
            try
            {
                var (bytes, fileName) = await _service.TemplateAsync(ct);
                return File(bytes, ExcelExportService.ContentType, fileName);
            }
            catch (OpeningBalanceException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (ErpException ex)
            {
                _logger.LogWarning(ex, "ساخت قالب فی انبارگردانی ناموفق بود");
                return BadRequest(new { message = PricingRunService.DescribeError(ex) });
            }
        }

        /// <summary>POST /api/opening-balances/import (multipart: file) — همه‌یا‌هیچ؛ خطاها فهرست فارسی.</summary>
        [HttpPost("import")]
        [RequestSizeLimit(MaxFileBytes + 64 * 1024)]
        public async Task<IActionResult> Import(IFormFile? file, CancellationToken ct)
        {
            if (file == null || file.Length == 0) return BadRequest(new { message = "فایل اکسل را انتخاب کنید." });
            if (file.Length > MaxFileBytes) return BadRequest(new { message = "حجم فایل بیش از ۵ مگابایت است." });
            if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { message = "فقط فایل xlsx پذیرفته می‌شود (از قالب دانلودی استفاده کنید)." });

            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                ms.Position = 0;
                var result = await _service.ImportAsync(ms, user.Username, ct);
                if (!result.Ok)
                    return BadRequest(new { message = "فایل ایمپورت نشد؛ هیچ ردیفی ذخیره نشد. خطاها را اصلاح و دوباره بارگذاری کنید.", errors = result.Errors });
                return Ok(new { ok = true, inserted = result.Inserted, updated = result.Updated });
            }
            catch (OpeningBalanceException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (ErpException ex)
            {
                _logger.LogWarning(ex, "ایمپورت فی انبارگردانی ناموفق بود");
                return BadRequest(new { message = PricingRunService.DescribeError(ex) });
            }
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id, CancellationToken ct)
        {
            if (!await _service.DeleteAsync(id, ct)) return NotFound(new { message = "ردیف پیدا نشد." });
            return Ok(new { ok = true });
        }
    }
}
