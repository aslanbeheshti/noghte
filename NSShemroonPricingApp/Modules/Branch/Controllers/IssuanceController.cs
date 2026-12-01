using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// فرایند ۲ (بخش دوم): ثبت انواع حواله.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    public class IssuanceController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IIssuanceService _issuanceService;

        public IssuanceController(ICurrentUserService currentUserService, IIssuanceService issuanceService)
        {
            _currentUserService = currentUserService;
            _issuanceService = issuanceService;
        }

        [HttpGet("facilities")]
        public async Task<IActionResult> GetFacilities()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _issuanceService.GetFacilitiesAsync(user);
            return Ok(result);
        }

        [HttpGet("purposes")]
        public async Task<IActionResult> GetPurposes()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _issuanceService.GetPurposesAsync(user);
            return Ok(result);
        }

        [HttpGet("waste-reasons")]
        public async Task<IActionResult> GetWasteReasons()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            try { return Ok(await _issuanceService.GetWasteReasonsAsync(user)); }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex)) { return WasteReasonsUnavailable(); }
        }

        [HttpGet("waste-reason-settings")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public async Task<IActionResult> GetWasteReasonSettings()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            if (user.Role != BranchRoles.SuperAdmin || user.ImpersonatorUserId.HasValue) return WasteSettingsForbidden();
            try { return Ok(await _issuanceService.GetWasteReasonSettingsAsync(user)); }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex)) { return WasteReasonsUnavailable(); }
        }

        [HttpPut("waste-reason-settings")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        public async Task<IActionResult> SetWasteReasonSettings([FromBody] SetWasteReasonSettingsRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            if (user.Role != BranchRoles.SuperAdmin || user.ImpersonatorUserId.HasValue) return WasteSettingsForbidden();
            try
            {
                var saved = await _issuanceService.SetWasteReasonSettingsAsync(user, request.AllowedCodes);
                return saved == null
                    ? BadRequest(new { message = "حداقل یک ریزعلت فعال ERP را انتخاب کنید." })
                    : Ok(saved);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex)) { return WasteReasonsUnavailable(); }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                return Conflict(new { message = "این تنظیم هم‌زمان ذخیره شد. دوباره تلاش کنید." });
            }
        }

        private ObjectResult WasteSettingsForbidden()
            => StatusCode(StatusCodes.Status403Forbidden, new { message = "تنظیم ریزعلت‌ها در حساب ادمین کل انجام می‌شود." });

        private ObjectResult WasteReasonsUnavailable()
            => StatusCode(StatusCodes.Status502BadGateway, new { message = "دریافت ریزعلت‌های ضایعات از ERP ناموفق بود. دوباره تلاش کنید." });

        [HttpGet("cost-centers")]
        public async Task<IActionResult> GetCostCenters()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            try
            {
                var result = await _issuanceService.GetCostCentersAsync(user);
                return Ok(result);
            }
            catch (Exception ex) when (IssuanceService.IsCostCenterReadFailure(ex))
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { message = "دریافت مراکز هزینه از ERP ناموفق بود؛ دوباره تلاش کنید." });
            }
        }

        [HttpGet("cost-center-settings")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [FacilityScope]
        public Task<IActionResult> GetFacilityCostCenterSettings([FromQuery] int facilityId)
            => RunFacilityCostCenterSettings(facilityId,
                async user => Ok(await _issuanceService.GetFacilityCostCenterSettingsAsync(user, facilityId)));

        [HttpPut("cost-center-settings")]
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [FacilityScope]
        public Task<IActionResult> SetFacilityCostCenterSettings([FromQuery] int facilityId, [FromBody] SetFacilityCostCenterRequest request)
            => RunFacilityCostCenterSettings(facilityId, async user =>
            {
                var saved = await _issuanceService.SetFacilityCostCenterSettingsAsync(user, facilityId, request.CostCenter);
                return saved == null ? BadRequest(new { message = "یک مرکز هزینهٔ فعال ERP را انتخاب کنید." }) : Ok(saved);
            });

        private async Task<IActionResult> RunFacilityCostCenterSettings(int facilityId, Func<CurrentUserInfo, Task<IActionResult>> action)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            if (user.Role != BranchRoles.SuperAdmin || user.ImpersonatorUserId.HasValue || !user.CanAccessFacility(facilityId))
                return FacilityScopeAttribute.Forbidden();
            if (facilityId <= 0 || !Facility.All.Any(facility => facility.Id == facilityId))
                return BadRequest(new { message = "شعبه را از فهرست انتخاب کنید." });
            try { return await action(user); }
            catch (Exception ex) when (IssuanceService.IsCostCenterReadFailure(ex) || MrpPreconditions.IsErpReadFailure(ex))
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { message = "دریافت مراکز هزینه از ERP ناموفق بود؛ دوباره تلاش کنید." });
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                return Conflict(new { message = "این تنظیم هم‌زمان ذخیره شد. دوباره تلاش کنید." });
            }
        }

        [HttpGet("statuses")]
        public async Task<IActionResult> GetStatuses()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _issuanceService.GetStatusesAsync(user);
            return Ok(result);
        }

        [HttpGet("search-items")]
        public async Task<IActionResult> SearchItems([FromQuery] string query)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _issuanceService.SearchItemsAsync(user, query);
            return Ok(result);
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterIssuanceRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _issuanceService.RegisterAsync(user, request);
            return Ok(result);
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("{issuanceId}/confirm")]
        public async Task<IActionResult> Confirm(int issuanceId)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به تایید نهایی حواله دسترسی دارد." });
            }

            var result = await _issuanceService.ConfirmAsync(user, issuanceId);
            return Ok(result);
        }

        [HttpGet("my-issuances")]
        public async Task<IActionResult> GetMyIssuances(
            [FromQuery] string? search,
            [FromQuery] int? purpose,
            [FromQuery] int? status,
            [FromQuery] DateOnly? dateFrom,
            [FromQuery] DateOnly? dateTo)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var filter = new IssuanceFilterRequest
            {
                Search = search,
                Purpose = purpose,
                Status = status,
                DateFrom = dateFrom,
                DateTo = dateTo
            };

            var result = await _issuanceService.GetMyIssuancesAsync(user, filter);
            return Ok(result);
        }

        [HttpGet("{issuanceId}")]
        public async Task<IActionResult> GetDetail(int issuanceId)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _issuanceService.GetDetailAsync(user, issuanceId);
            if (result == null) return NotFound(new { message = "حواله پیدا نشد." });

            return Ok(result);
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
