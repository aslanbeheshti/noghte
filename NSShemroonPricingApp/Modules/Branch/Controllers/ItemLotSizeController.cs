using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// «لات سایز کالاها» (/api/branch/ItemLotSize؛ افزوده‌ی ۲۰۲۶-۱۱-۰۹): فقط ادمین کل (کاربر شعبه ۴۰۳).
    /// کاتالوگ کالاهای ERP فقط خوانده می‌شود (GET)؛ لات‌ها فقط در دیتابیس برنامه ذخیره می‌شوند. خطای خواندن ERP = ۵۰۲ erp_unavailable.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize(BranchRoles.SuperAdmin)]
    public class ItemLotSizeController : ControllerBase
    {
        /// <summary>سقف حجم فایل ورود اکسل (۵ مگابایت)</summary>
        public const long MaxImportBytes = 5L * 1024 * 1024;

        private readonly IItemLotSizeService _service;
        private readonly ILogger<ItemLotSizeController>? _logger;

        public ItemLotSizeController(IItemLotSizeService service, ILogger<ItemLotSizeController>? logger = null)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>GET ?refresh=true — کاتالوگ کالاهای ERP (کش کوتاه؛ refresh = خواندن تازه) با لات هر کالا.</summary>
        [HttpGet]
        public Task<IActionResult> Catalog([FromQuery] bool refresh = false)
            => Run(async user => (IActionResult)Ok(await _service.GetCatalogAsync(user, refresh)));

        /// <summary>POST {itemId, lotSize} — تعیین لات یک کالا؛ lotSize = null پاک می‌کند؛ ۰/منفی = ۴۰۰.</summary>
        [HttpPost]
        public Task<IActionResult> Set([FromBody] SetItemLotSizeRequest request)
            => Run(async user => (IActionResult)Ok(await _service.SetAsync(user, request)));

        /// <summary>GET excel — خروجی اکسل کاتالوگ + لات (همان قالب ورود).</summary>
        [HttpGet("excel")]
        public Task<IActionResult> Excel()
            => Run(async user => (IActionResult)File(await _service.ExportAsync(user),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "item-lot-sizes.xlsx"));

        /// <summary>POST import-excel (multipart: file) — ورود لات‌ها؛ ردیف معتبر ذخیره و ردیف نامعتبر جدا گزارش می‌شود. بدون ERP.</summary>
        [HttpPost("import-excel")]
        public Task<IActionResult> ImportExcel(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return Task.FromResult<IActionResult>(BadRequest(new { message = "فایلی انتخاب نشده است." }));
            // قبل از باز کردن فایل: فایل بزرگ حافظه را پر نکند
            if (file.Length > MaxImportBytes)
                return Task.FromResult<IActionResult>(BadRequest(new { message = "حجم فایل بیش از ۵ مگابایت است.", code = "file_too_large" }));
            return Run(async user =>
            {
                using var stream = file.OpenReadStream();
                return (IActionResult)Ok(await _service.ImportAsync(user, stream));
            });
        }

        private async Task<IActionResult> Run(Func<CurrentUserInfo, Task<IActionResult>> action)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                return await action(user);
            }
            catch (BranchOrderException ex)
            {
                return new ObjectResult(new { message = ex.Message, code = ex.Code }) { StatusCode = ex.StatusCode };
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "ItemLotSize: ERP call failed");
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }
        }
    }
}
