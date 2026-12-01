using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    public class RequirementCalculationController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IRequirementCalculationService _calculationService;

        public RequirementCalculationController(
            ICurrentUserService currentUserService,
            IRequirementCalculationService calculationService)
        {
            _currentUserService = currentUserService;
            _calculationService = calculationService;
        }

        /// <summary>
        /// POST /api/RequirementCalculation/run
        /// مرحله۴: محاسبه‌ی کسری.
        /// </summary>
        [HttpPost("run")]
        public async Task<IActionResult> Run([FromBody] RunRequirementCalculationRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            }

            try
            {
                var result = await _calculationService.RunAsync(user, request);
                return Ok(result);
            }
            catch (Application.Services.BomExplosionLimitException ex)
            {
                // شکستن BOM به سقف ایمنی رسید (۲۰۲۶-۱۱-۲۳): نیاز ناقص ذخیره نمی‌شود
                return StatusCode(ex.StatusCode, new { message = ex.Message, code = ex.Code });
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                // خواندن موجودی شعبه / BOM از ERP ناموفق بود: همان پاسخ ۵۰۲ صفحه‌های MRP (محاسبه‌ای ذخیره نشده است)
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }
        }

        /// <summary>
        /// POST /api/RequirementCalculation/{calculationId}/issue
        /// مرحله۵: صدور حواله‌ی نهایی برای یک محاسبه‌ی قبلی.
        /// </summary>
        [HttpPost("{calculationId}/issue")]
        public async Task<IActionResult> Issue(
            int calculationId,
            [FromQuery] string mode = IssuanceModes.Issuance,
            [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DryGoodsTagRequest? request = null)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            }

            // رسید داخلی حذف شده؛ mode نامعتبر = ۴۰۰ بدون هیچ تماس ERP (سرویس هم همین گارد را دارد)
            if (!IssuanceModes.IsSupportedForNewIssue(mode))
            {
                return BadRequest(new { message = IssuanceModes.UnsupportedModeMessage(mode) });
            }

            try
            {
                // بدنه‌ی اختیاری {dryGoods}: بدون بدنه = بدون تگ (کلاینت قدیمی مثل قبل)
                var result = await _calculationService.IssueAsync(user, calculationId, mode, request?.DryGoods == true);
                return Ok(result);
            }
            catch (ErpWriteOutcomeUnknownException ex)
            {
                // تایم‌اوت حین POST حواله: نتیجه نامعلوم (همان پاسخ MRP)؛ بقیه‌ی خطاها مثل قبل به هندلر سراسری می‌رسند
                return MrpController.ErpWriteUnknown(ex, null);
            }
        }

        /// <summary>
        /// GET /api/RequirementCalculation/{calculationId}/export
        /// خروجی اکسل لیست کسری‌های یک محاسبه‌ی قبلی.
        /// </summary>
        [HttpGet("{calculationId}/export")]
        public async Task<IActionResult> Export(int calculationId)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            }

            var fileBytes = await _calculationService.ExportShortageExcelAsync(user, calculationId);

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "requirement-shortage.xlsx");
        }

        private async Task<CurrentUserInfo?> GetUserFromTokenAsync()
        {
            var authHeader = Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer "))
            {
                return null;
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();
            return await _currentUserService.GetCurrentUserAsync(token);
        }
    }
}