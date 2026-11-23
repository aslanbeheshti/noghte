using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// «انحراف مصرف روزانه» (/api/branch/ConsumptionVariance؛ افزوده‌ی ۲۰۲۶-۱۱-۲۲، فاز ۱).
    /// هر کاربر شعبه با «دسترسی انحراف مصرف» (فقط شعبه‌ی خودش، FacilityScope) و ادمین کل (هر شعبه‌ی مجاز، با انتخاب شعبه).
    /// گارد دسترسی در سرویس (۴۰۳ no_access). خطای خواندن ERP = ۵۰۲ erp_unavailable؛ نتیجه‌ی نامعلوم نوشتن = ۵۰۴ erp_write_unknown؛
    /// خطای سپیدز = ۴۰۰/۵۰۲ با پیام فارسی.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class ConsumptionVarianceController : ControllerBase
    {
        private readonly IConsumptionVarianceService _service;
        private readonly ILogger<ConsumptionVarianceController>? _logger;

        public ConsumptionVarianceController(IConsumptionVarianceService service, ILogger<ConsumptionVarianceController>? logger = null)
        {
            _service = service;
            _logger = logger;
        }

        /// <summary>GET ?facilityId=&amp;date= — وضعیت روز (بدون ERP): مرحله‌ها، شمارش و snapshot انحراف.</summary>
        [HttpGet]
        public Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly? date)
            => Run(user => _service.GetStateAsync(user, facilityId, date));

        /// <summary>POST fetch-sales — مرحله‌ی ۱: دریافت فروش سپیدز همین شعبه و روز (فقط خواندن از سپیدز).</summary>
        [HttpPost("fetch-sales")]
        public Task<IActionResult> FetchSales([FromBody] ConsumptionVarianceDayRequest request)
            => Run(user => _service.FetchSalesAsync(user, request));

        /// <summary>GET preview?facilityId=&amp;date= — مرحله‌ی ۲: شکستن لایه‌ی ۱ BOM فروش (فقط GET از ERP).</summary>
        [HttpGet("preview")]
        public Task<IActionResult> Preview([FromQuery] int facilityId, [FromQuery] DateOnly? date)
            => Run(user => _service.PreviewAsync(user, facilityId, date));

        /// <summary>POST sales-issuance — مرحله‌ی ۳: یک حواله‌ی فروش (purpose 9) ثبت + تأیید نهایی؛ دومی ۴۰۹.</summary>
        [HttpPost("sales-issuance")]
        public Task<IActionResult> PostSalesIssuance([FromBody] PostSalesIssuanceRequest request)
            => Run(user => _service.PostSalesIssuanceAsync(user, request));

        /// <summary>
        /// POST sales-issuance/check — «بررسی در ERP» برای حواله‌ی نامشخص (فقط GET از ERP). confirmRelease=true = آزادسازی صریح؛
        /// adoptReferenceNo (فقط ادمین کل) = پذیرفتن یک حواله‌ی مشخص.
        /// </summary>
        [HttpPost("sales-issuance/check")]
        public Task<IActionResult> CheckSalesIssuance([FromBody] CheckSalesIssuanceRequest request)
            => Run(user => _service.CheckSalesIssuanceAsync(user, request));

        /// <summary>POST compute — مرحله‌ی ۵: محاسبه و ذخیره‌ی snapshot انحراف (روز بسته = ۴۰۹).</summary>
        [HttpPost("compute")]
        public Task<IActionResult> Compute([FromBody] ConsumptionVarianceDayRequest request)
            => Run(user => _service.ComputeAsync(user, request));

        /// <summary>POST close — مرحله‌ی ۶: بستن روز و یخ زدن snapshot.</summary>
        [HttpPost("close")]
        public Task<IActionResult> Close([FromBody] ConsumptionVarianceDayRequest request)
            => Run(user => _service.CloseDayAsync(user, request));

        /// <summary>POST reopen — فقط ادمین کل: بازگشایی روز بسته (ثبت چه کسی/کی؛ حواله‌ی فروش دست نمی‌خورد).</summary>
        [HttpPost("reopen")]
        [BranchAuthorize(Domain.Entities.BranchRoles.SuperAdmin)]
        public Task<IActionResult> Reopen([FromBody] ConsumptionVarianceDayRequest request)
            => Run(user => _service.ReopenDayAsync(user, request));

        /// <summary>GET excel?facilityId=&amp;date= — خروجی اکسل snapshot.</summary>
        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] int facilityId, [FromQuery] DateOnly? date)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                var (content, name) = await _service.ExportExcelAsync(user, facilityId, date);
                return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
            }
            catch (BranchOrderException ex)
            {
                return new ObjectResult(new { message = ex.Message, code = ex.Code }) { StatusCode = ex.StatusCode };
            }
        }

        /// <summary>
        /// GET preview/excel?facilityId=&amp;date= — خروجی اکسل پیش‌نمایش حواله‌ی فروش (مرحله‌ی ۲) با موجودی لحظه‌ای ERP و اختلاف
        /// (افزوده‌ی ۲۰۲۶-۱۱-۲۳). همان دسترسی پیش‌نمایش؛ فقط GET از ERP.
        /// </summary>
        [HttpGet("preview/excel")]
        public async Task<IActionResult> PreviewExcel([FromQuery] int facilityId, [FromQuery] DateOnly? date)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                var (content, name) = await _service.ExportPreviewExcelAsync(user, facilityId, date);
                return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
            }
            catch (BranchOrderException ex)
            {
                return new ObjectResult(new { message = ex.Message, code = ex.Code }) { StatusCode = ex.StatusCode };
            }
            catch (SepidzException ex)
            {
                return BadRequest(new { message = ex.Message, code = "sepidz_error" });
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "ConsumptionVariance preview excel: ERP call failed");
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }
        }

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
            catch (SepidzException ex)
            {
                return BadRequest(new { message = ex.Message, code = "sepidz_error" });
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "ConsumptionVariance: ERP call failed");
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }
        }
    }
}
