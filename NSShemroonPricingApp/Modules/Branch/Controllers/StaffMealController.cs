using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// «سفارش غذای پرسنلی» (/api/branch/StaffMeal؛ افزوده‌ی ۲۰۲۶-۱۱-۰۷): تقویم هفتگی غذا، جست‌وجو/افزودن/حذف غذای هر روز
    /// (فقط ادمین کل) و سفارش هر شعبه برای هر روز = یک حواله‌ی انتقال پیش‌نویس از انبار غذای پرسنلی (فقط کاربر همان شعبه؛
    /// ادمین کل ۴۰۳ در سرویس). خطای خواندن ERP = ۵۰۲ erp_unavailable؛ نتیجه‌ی نامعلوم POST = ۵۰۴ erp_write_unknown (همان نگاشت MRP).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class StaffMealController : ControllerBase
    {
        private readonly IStaffMealService _service;
        private readonly ILogger<StaffMealController>? _logger;

        public StaffMealController(IStaffMealService service, ILogger<StaffMealController>? logger = null)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>GET week?start=yyyy-MM-dd — هفته‌ای که start در آن است (شنبه تا جمعه)؛ خالی = هفته‌ی جاری (وقت تهران).</summary>
        [HttpGet("week")]
        public Task<IActionResult> Week([FromQuery] DateOnly? start)
            => Run(user => _service.GetWeekAsync(user, start));

        /// <summary>GET items?q= — کالاهای فعال انبار غذای پرسنلی (فقط ادمین کل؛ بدون موجودی).</summary>
        [HttpGet("items")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> Items([FromQuery] string? q)
            => Run(user => _service.SearchItemsAsync(user, q));

        /// <summary>POST menu — افزودن یک غذا به یک روز (فقط ادمین کل).</summary>
        [HttpPost("menu")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> AddMenuItem([FromBody] AddStaffMealMenuItemRequest request)
            => Run(user => _service.AddMenuItemAsync(user, request));

        /// <summary>DELETE menu/{id} — حذف یک غذا از یک روز (فقط ادمین کل؛ سفارش‌های ثبت‌شده عوض نمی‌شوند).</summary>
        [HttpDelete("menu/{id}")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> RemoveMenuItem(int id)
            => Run(user => _service.RemoveMenuItemAsync(user, id));

        /// <summary>
        /// POST menu/repeat-week — تکرار غذای یک هفته برای هفته‌های بعد تا untilWeekStart (پیش‌فرض: هفته‌ی آخر سال شمسی؛ فقط ادمین کل).
        /// فقط روزهای خالی پر می‌شوند؛ سفارش‌ها دست نمی‌خورند؛ بدون تماس ERP.
        /// </summary>
        [HttpPost("menu/repeat-week")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> RepeatWeek([FromBody] RepeatWeekRequest? request)
            => Run(user => request is null
                ? throw new BranchOrderException(400, "date_missing", StaffMealService.DateMissingMessage)
                : _service.RepeatWeekAsync(user, request));

        /// <summary>POST orders — سفارش یک روز و صدور حواله‌ی موقت در ERP (فقط کاربر همان شعبه؛ FacilityScope روی FacilityId بدنه).</summary>
        [HttpPost("orders")]
        public Task<IActionResult> Order([FromBody] StaffMealOrderRequest request)
            => Run(user => _service.OrderAsync(user, request));

        /// <summary>
        /// POST orders/{id}/resolve — ادمین کل بعد از بررسی ERP، سفارش «در حال ثبت»/«نامشخص» را روشن می‌کند:
        /// {action:"issued", erpReferenceNo} یا {action:"release"} (حذف ردیف تا شعبه دوباره سفارش دهد). بدون تماس ERP.
        /// </summary>
        [HttpPost("orders/{id}/resolve")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> ResolveOrder(int id, [FromBody] ResolveStaffMealOrderRequest request)
            => Run(user => _service.ResolveOrderAsync(user, id, request));

        private async Task<IActionResult> Run<T>(Func<CurrentUserInfo, Task<T>> action)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                return Ok(await action(user));
            }
            catch (BranchOrderException ex)
            {
                return new ObjectResult(new { message = ex.Message, code = ex.Code, erpReferenceNo = ex.ErpReferenceNo }) { StatusCode = ex.StatusCode };
            }
            catch (ErpWriteOutcomeUnknownException ex)
            {
                return MrpController.ErpWriteUnknown(ex, _logger);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "StaffMeal: ERP call failed");
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }
        }
    }
}
