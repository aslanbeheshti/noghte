using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// فرایند ۳ (بخش دوم): کالاهای انبار شعبه + اجرای MRP.
    /// شعبه همیشه از نشست کاربر است (BranchAuthorize)، نه از درخواست.
    /// ادمین کل با FacilityId=0 انبار ندارد → 400 با پیام روشن؛ کاربر بدون اعتبار ERP → 400؛ ERP در دسترس نیست → 502.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class MrpController : ControllerBase
    {
        private readonly IMrpService _mrpService;
        private readonly ILogger<MrpController>? _logger;

        public MrpController(IMrpService mrpService, ILogger<MrpController>? logger = null)
        {
            _mrpService = mrpService;
            _logger = logger;
        }

        /// <summary>
        /// GET /api/branch/Mrp/items
        /// همه‌ی کالاهای انبار شعبه‌ی کاربر از ERP (با صفحه‌بندی کامل) + Safety Stock ذخیره‌شده. فقط خواندنی.
        /// </summary>
        [HttpGet("items")]
        public async Task<IActionResult> Items()
        {
            var user = BranchCurrentUser.Get(HttpContext);
            var blocked = Precondition(user);
            if (blocked != null) return blocked;

            try
            {
                return Ok(await _mrpService.GetItemsAsync(user));
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                return ErpFailure(ex);
            }
        }

        /// <summary>
        /// POST /api/branch/Mrp/run?workingDate=2026-09-05
        /// موجودی زنده‌ی شعبه‌ی کاربر لاگین‌شده را با Safety Stock مقایسه می‌کند
        /// و کسری‌ها را به‌عنوان پیش‌نویس ذخیره می‌کند (بدون صدور حواله).
        /// </summary>
        [HttpPost("run")]
        public async Task<IActionResult> Run([FromQuery] DateOnly workingDate)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            var blocked = Precondition(user);
            if (blocked != null) return blocked;

            try
            {
                return Ok(await _mrpService.RunAsync(user, workingDate));
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                return ErpFailure(ex);
            }
        }

        /// <summary>
        /// POST /api/branch/Mrp/{calculationId}/issue
        /// حواله‌ی نهایی را برای یک محاسبه‌ی قبلی صادر می‌کند (مسیر نوشتن ERP بدون تغییر در MrpService).
        /// </summary>
        [HttpPost("{calculationId}/issue")]
        public async Task<IActionResult> Issue(
            int calculationId,
            [FromQuery] string mode = IssuanceModes.Issuance,
            [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DryGoodsTagRequest? request = null)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            var blocked = Precondition(user);
            if (blocked != null) return blocked;

            // رسید داخلی حذف شده؛ mode نامعتبر = ۴۰۰ بدون هیچ تماس ERP (سرویس هم همین گارد را دارد)
            if (!IssuanceModes.IsSupportedForNewIssue(mode))
            {
                return BadRequest(new { message = IssuanceModes.UnsupportedModeMessage(mode) });
            }

            try
            {
                // بدنه‌ی اختیاری {dryGoods}: بدون بدنه = بدون تگ (کلاینت قدیمی مثل قبل)
                return Ok(await _mrpService.IssueAsync(user, calculationId, mode, request?.DryGoods == true));
            }
            catch (ErpWriteOutcomeUnknownException ex)
            {
                // تایم‌اوت حین POST حواله: نتیجه نامعلوم → کد جدا تا کاربر کورکورانه دوباره صادر نکند
                return ErpWriteUnknown(ex, _logger);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                return ErpFailure(ex);
            }
        }

        /// <summary>
        /// GET /api/branch/Mrp/{calculationId}/export
        /// خروجی اکسل لیست کسری‌های یک محاسبه‌ی قبلی (فقط محاسبه‌های شعبه‌ی خود کاربر).
        /// </summary>
        [HttpGet("{calculationId}/export")]
        public async Task<IActionResult> Export(int calculationId)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            byte[] fileBytes;
            try
            {
                fileBytes = await _mrpService.ExportShortageExcelAsync(user, calculationId);
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { message = ex.Message });
            }

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "mrp-shortage.xlsx");
        }

        internal static IActionResult? Precondition(CurrentUserInfo user, bool needsErp = true)
        {
            var problem = MrpPreconditions.Check(user, needsErp);
            return problem == null ? null : new BadRequestObjectResult(new { message = problem.Value.Message, code = problem.Value.Code });
        }

        /// <summary>
        /// ۵۰۴ + code=erp_write_unknown: پاسخ POST حواله نرسید و معلوم نیست در ERP ثبت شده یا نه
        /// (محاسبه IssuanceCreated نشده). مشترک با RequirementCalculationController.
        /// </summary>
        internal static IActionResult ErpWriteUnknown(ErpWriteOutcomeUnknownException ex, ILogger? logger)
        {
            logger?.LogWarning(ex, "Issuance: ERP write outcome unknown (timeout/transport failure during POST)");
            return new ObjectResult(new { message = ex.Message, code = ErpWriteOutcomeUnknownException.Code, createdReferenceNumbers = ex.CreatedReferenceNumbers })
            {
                StatusCode = StatusCodes.Status504GatewayTimeout
            };
        }

        private IActionResult ErpFailure(Exception ex)
        {
            _logger?.LogWarning(ex, "MRP: ERP call failed");
            return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
        }
    }
}
