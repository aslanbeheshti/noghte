using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// سفارش‌گذاری شعبه (/api/branch/BranchOrder): لیست کالای شعبه، ثبت موقت، تأیید، برگشت به پیش‌نویس و ارسال به ERP.
    /// کاربر شعبه فقط شعبه‌ی خودش (FacilityScope روی facilityId و FacilityId بدنه)؛ ادمین کل شعبه را انتخاب می‌کند.
    /// ثبت موقت، تأیید، برگشت و ارسال فقط کاربر همان شعبه (در سرویس؛ ادمین کل ۴۰۳ با پیام روشن، چون پیام ثابت BranchAuthorize «فقط ادمین کل» است؛ تغییر کاربر ۲۰۲۶-۱۰-۲۱)؛ ویرایش لیست و کالاهای مرکزی فقط ادمین کل. خطای خواندن ERP = ۵۰۲ erp_unavailable؛ تایم‌اوت حین POST حواله =
    /// ۵۰۴ erp_write_unknown (همان نگاشت MRP).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class BranchOrderController : ControllerBase
    {
        private readonly IBranchOrderService _service;
        private readonly ILogger<BranchOrderController>? _logger;

        public BranchOrderController(IBranchOrderService service, ILogger<BranchOrderController>? logger = null)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>
        /// GET facilities — شعبی که این کاربر می‌تواند برایشان سفارش ببیند (انتخابگر شعبه‌ی ادمین کل):
        /// از Branch:Facilities، بدون انبار مرکزی و بدون ۰؛ کاربر شعبه فقط شعبه‌ی خودش.
        /// </summary>
        [HttpGet("facilities")]
        public IActionResult Facilities()
        {
            var user = BranchCurrentUser.Get(HttpContext);
            var list = Facility.All
                .Where(f => f.Id > 0 && f.Id != FacilityIds.CentralWarehouse && user.CanAccessFacility(f.Id))
                .GroupBy(f => f.Id).Select(g => g.First())
                .Select(f => new { id = f.Id, name = f.Name })
                .ToList();
            return Ok(list);
        }

        /// <summary>GET items?facilityId= — لیست کالای سفارش شعبه (بار اول از انبار ERP شعبه پر و ذخیره می‌شود). facilityId خالی = شعبه‌ی خود کاربر.</summary>
        [HttpGet("items")]
        public Task<IActionResult> Items([FromQuery] int? facilityId)
            => Run(user => _service.GetItemListAsync(user, facilityId ?? user.FacilityId));

        /// <summary>GET central-items?facilityId= — کالاهای فعال انبار مرکزی برای ویرایشگر لیست (فقط ادمین کل).</summary>
        [HttpGet("central-items")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> CentralItems([FromQuery] int facilityId)
            => Run(user => _service.GetCentralItemsAsync(user, facilityId));

        /// <summary>
        /// GET central-order-items?facilityId= — «سفارش از انبار مرکزی»: کالاهای فعال انبار مرکزی که در لیست فعال شعبه نیستند
        /// (بدون موجودی). همان دسترسی items؛ facilityId خالی = شعبه‌ی خود کاربر.
        /// </summary>
        [HttpGet("central-order-items")]
        public Task<IActionResult> CentralOrderItems([FromQuery] int? facilityId)
            // ادمین کل باید شعبه را صریح بدهد (مثل central-items)؛ بدون آن = ۰ → ۴۰۰ «شعبه را انتخاب کنید»
            => Run(user => _service.GetCentralOrderItemsAsync(user, facilityId ?? (user.Role == BranchRoles.SuperAdmin ? 0 : user.FacilityId)));

        /// <summary>POST items/adjust — افزودن/حذف کالای لیست یک شعبه (فقط ادمین کل؛ افزودن فقط از کالاهای فعال انبار مرکزی).</summary>
        [HttpPost("items/adjust")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public Task<IActionResult> AdjustItems([FromBody] AdjustBranchOrderItemsRequest request)
            => Run(user => _service.AdjustItemListAsync(user, request));

        /// <summary>
        /// POST items/pins — «ستاره‌دار / اولویت نمایش»: فهرست کامل و مرتب کالاهای ستاره‌دار شعبه (بقیه ستاره‌نخورده می‌شوند).
        /// فقط کاربر همان شعبه (در سرویس؛ ادمین کل ۴۰۳)؛ FacilityScope روی FacilityId بدنه. بدون تماس ERP.
        /// </summary>
        [HttpPost("items/pins")]
        public Task<IActionResult> SavePins([FromBody] SaveBranchOrderItemPinsRequest request)
            => Run(user => _service.SavePinsAsync(user, request));

        /// <summary>GET orders?facilityId= — سابقه‌ی سفارش‌های شعبه با وضعیت و شماره‌ی ERP.</summary>
        [HttpGet("orders")]
        public Task<IActionResult> Orders([FromQuery] int? facilityId)
            => Run(user => _service.ListOrdersAsync(user, facilityId ?? user.FacilityId));

        /// <summary>GET orders/{orderId} — یک سفارش با ردیف‌هایش.</summary>
        [HttpGet("orders/{orderId}")]
        public Task<IActionResult> Order(int orderId)
            => Run(user => _service.GetOrderAsync(user, orderId));

        /// <summary>GET orders/{orderId}/excel — اکسل یک سفارش در هر وضعیتی (سربرگ + ریز اقلام)؛ همان دسترسی مشاهده‌ی سفارش؛ بدون ERP.</summary>
        [HttpGet("orders/{orderId}/excel")]
        public async Task<IActionResult> OrderExcel(int orderId)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                var order = await _service.GetOrderAsync(user, orderId);
                return File(BranchOrderExcel.Build(order),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", BranchOrderExcel.FileName(order));
            }
            catch (BranchOrderException ex)
            {
                return new ObjectResult(new { message = ex.Message, code = ex.Code }) { StatusCode = ex.StatusCode };
            }
        }

        /// <summary>POST orders — ثبت موقت (سفارش تازه یا ویرایش پیش‌نویس با OrderId؛ فقط کاربر همان شعبه).</summary>
        [HttpPost("orders")]
        public Task<IActionResult> SaveDraft([FromBody] SaveBranchOrderRequest request)
            => Run(user => _service.SaveDraftAsync(user, request));

        /// <summary>POST orders/{orderId}/approve — تأیید (فقط کاربر همان شعبه، فقط پیش‌نویس؛ ادمین کل ۴۰۳).</summary>
        [HttpPost("orders/{orderId}/approve")]
        public Task<IActionResult> Approve(int orderId)
            => Run(user => _service.ApproveAsync(user, orderId));

        /// <summary>POST orders/{orderId}/return-to-draft — برگشت به پیش‌نویس (فقط کاربر همان شعبه، فقط تأییدشده و ارسال‌نشده).</summary>
        [HttpPost("orders/{orderId}/return-to-draft")]
        public Task<IActionResult> ReturnToDraft(int orderId)
            => Run(user => _service.ReturnToDraftAsync(user, orderId));

        /// <summary>POST orders/{orderId}/send — ارسال به ERP: یک حواله‌ی انتقال پیش‌نویس از انبار مرکزی با اعتبار ERP خود کاربر شعبه (فقط کاربر همان شعبه).</summary>
        [HttpPost("orders/{orderId}/send")]
        public Task<IActionResult> Send(
            int orderId,
            [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DryGoodsTagRequest? request = null)
            // بدنه‌ی اختیاری {dryGoods}: تگ «سفارش‌گذاری بار خشک» → description حواله؛ بدون بدنه = مثل قبل
            => Run(user => _service.SendAsync(user, orderId, request?.DryGoods == true));

        private async Task<IActionResult> Run<T>(Func<CurrentUserInfo, Task<T>> action)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                return Ok(await action(user));
            }
            catch (BranchOrderException ex)
            {
                // جزئیات (مثلاً کالاهای ردشده‌ی لات سایز) فقط وقتی هست اضافه می‌شود؛ بقیه‌ی پاسخ‌ها همان شکل قبلی
                object body = ex.Details == null
                    ? new { message = ex.Message, code = ex.Code, erpReferenceNo = ex.ErpReferenceNo }
                    : new { message = ex.Message, code = ex.Code, erpReferenceNo = ex.ErpReferenceNo, items = ex.Details };
                return new ObjectResult(body) { StatusCode = ex.StatusCode };
            }
            catch (ErpWriteOutcomeUnknownException ex)
            {
                return MrpController.ErpWriteUnknown(ex, _logger);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "BranchOrder: ERP call failed");
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }
        }
    }
}
