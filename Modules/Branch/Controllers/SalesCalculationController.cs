using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Infrastructure.BackgroundJobs;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// مراحل ۱ تا ۳ ماژول «محاسبات فروش»: شکست BOM به مصرف، کاردکس روزانه/دوره‌ای، و نمای همه‌ی شعب.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class SalesCalculationController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly ISalesConsumptionCalculationService _consumptionService;
        private readonly IDailyLedgerService _ledgerService;
        private readonly IMultiFacilityLedgerService _multiFacilityService;
        private readonly DailyInventorySnapshotService _snapshotService;
        private readonly IDayClosureService _dayClosureService;

        public SalesCalculationController(
            ICurrentUserService currentUserService,
            ISalesConsumptionCalculationService consumptionService,
            IDailyLedgerService ledgerService,
            IMultiFacilityLedgerService multiFacilityService,
            DailyInventorySnapshotService snapshotService,
            IDayClosureService dayClosureService)
        {
            _currentUserService = currentUserService;
            _consumptionService = consumptionService;
            _ledgerService = ledgerService;
            _multiFacilityService = multiFacilityService;
            _snapshotService = snapshotService;
            _dayClosureService = dayClosureService;
        }

        [HttpPost("consumption/run")]
        public async Task<IActionResult> RunConsumption([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            try
            {
                var result = await _consumptionService.RunAsync(user, date);
                return Ok(result);
            }
            catch (Application.Services.BomExplosionLimitException ex)
            {
                // شکستن BOM به سقف ایمنی رسید (۲۰۲۶-۱۱-۲۳): مصرف ناقص ذخیره نمی‌شود
                return StatusCode(ex.StatusCode, new { success = false, message = ex.Message, code = ex.Code });
            }
        }

        [HttpGet("consumption")]
        public async Task<IActionResult> GetConsumption([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var result = await _consumptionService.GetDayAsync(facilityId, date);
            return Ok(result);
        }

        [HttpGet("consumption/export")]
        public async Task<IActionResult> ExportConsumption([FromQuery] int facilityId, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var fileBytes = await _consumptionService.ExportExcelAsync(facilityId, from, to);
            return File(fileBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "sales-consumption.xlsx");
        }

        [HttpPost("ledger/run")]
        public async Task<IActionResult> RunLedger([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            try
            {
                var result = await _ledgerService.RunAsync(user, date);
                return Ok(result);
            }
            catch (Application.Services.BomExplosionLimitException ex)
            {
                return StatusCode(ex.StatusCode, new { success = false, message = ex.Message, code = ex.Code });
            }
        }

        [HttpGet("ledger")]
        public async Task<IActionResult> GetLedgerDay([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var result = await _ledgerService.GetDayAsync(facilityId, date);
            return Ok(result);
        }

        [HttpGet("ledger/period")]
        public async Task<IActionResult> GetLedgerPeriod([FromQuery] int facilityId, [FromQuery] string facilityName, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var result = await _ledgerService.GetPeriodAsync(facilityId, facilityName, from, to);
            return Ok(result);
        }

        [HttpGet("ledger/export")]
        public async Task<IActionResult> ExportLedger([FromQuery] int facilityId, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var fileBytes = await _ledgerService.ExportExcelAsync(facilityId, from, to);
            return File(fileBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "daily-ledger.xlsx");
        }

        /// <summary>
        /// اجرای دستیِ fallback برای snapshot موجودی (مثلاً بعد از قطعی سرور نیمه‌شب) — فقط ادمین کل.
        /// </summary>
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("snapshot/run-manual")]
        public async Task<IActionResult> RunSnapshotManual()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این عملیات دسترسی دارد." });
            }

            if (!user.HasAllFacilityAccess) return AllFacilitiesForbidden();

            await _snapshotService.RunSnapshotForAllFacilitiesAsync();
            return Ok(new { message = "snapshot موجودی برای همه‌ی شعب اجرا شد." });
        }

        /// <summary>
        /// برخلاف snapshot/run-manual (که فقط «دیروز نسبت به امروز واقعی سیستم» را می‌گیرد)،
        /// این اکشن یک تاریخ دلخواه در گذشته می‌گیرد و موجودی همان تاریخ را از endpoint
        /// تاریخ‌دار ERP (inventory-items/qty/product-feature-applicabily) می‌گیرد —
        /// برای جبران روزهایی که snapshot شبانه جا افتاده. فقط ادمین کل.
        /// </summary>
        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("snapshot/reconcile-date")]
        public async Task<IActionResult> ReconcileSnapshotForDate([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این عملیات دسترسی دارد." });
            }

            if (!user.HasAllFacilityAccess) return AllFacilitiesForbidden();

            var messages = await _snapshotService.ReconcileDateForAllFacilitiesAsync(date);
            return Ok(new { message = "reconcile تاریخ " + date.ToString("yyyy-MM-dd") + " برای همه‌ی شعب اجرا شد.", details = messages });
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpGet("admin/all-facilities")]
        public async Task<IActionResult> GetAllFacilitiesDay([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این بخش دسترسی دارد." });
            }

            var result = await _multiFacilityService.GetAllFacilitiesDayAsync(date);
            return Ok(OnlyAccessible(result, user));
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpGet("admin/all-facilities/period")]
        public async Task<IActionResult> GetAllFacilitiesPeriod([FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این بخش دسترسی دارد." });
            }

            var result = await _multiFacilityService.GetAllFacilitiesPeriodAsync(from, to);
            return Ok(OnlyAccessible(result, user));
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("admin/all-facilities/run")]
        public async Task<IActionResult> RunAllFacilities([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این بخش دسترسی دارد." });
            }

            // اجرا روی همه‌ی شعب (فراخوانی ERP هر شعبه) — فقط ادمین کل با دسترسی همه‌ی شعب
            if (!user.HasAllFacilityAccess) return AllFacilitiesForbidden();

            var result = await _multiFacilityService.RunAllFacilitiesAsync(date);
            return Ok(result);
        }

        [HttpGet("closure-status")]
        public async Task<IActionResult> GetClosureStatus([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _dayClosureService.GetStatusAsync(facilityId, date);
            return Ok(result);
        }

        [HttpGet("closure-status/period")]
        public async Task<IActionResult> GetClosureStatusPeriod([FromQuery] int facilityId, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var result = await _dayClosureService.GetStatusRangeAsync(facilityId, from, to);
            return Ok(result);
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("close-day")]
        public async Task<IActionResult> CloseDay([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل می‌تواند روز را ببندد." });
            }

            var result = await _dayClosureService.CloseDayAsync(facilityId, date, user.UserId);
            return Ok(result);
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("reopen-day")]
        public async Task<IActionResult> ReopenDay([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل می‌تواند روز را باز کند." });
            }

            var result = await _dayClosureService.ReopenDayAsync(facilityId, date, user.UserId);
            return Ok(result);
        }

        [BranchAuthorize(BranchRoles.SuperAdmin)]
        [HttpPost("close-period")]
        public async Task<IActionResult> ClosePeriod([FromQuery] int facilityId, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (user.Role != "SuperAdmin")
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل می‌تواند دوره را ببندد." });
            }

            var result = await _dayClosureService.ClosePeriodAsync(facilityId, from, to, user.UserId);
            return Ok(result);
        }

        /// <summary>نمای همه‌ی شعب برای ادمین کل با دسترسی محدود: فقط گروه شعب مجاز.</summary>
        private static MultiFacilityLedgerResultDto OnlyAccessible(MultiFacilityLedgerResultDto result, CurrentUserInfo user)
        {
            if (user.HasAllFacilityAccess) return result;
            result.FacilityGroups = result.FacilityGroups.Where(g => user.CanAccessFacility(g.FacilityId)).ToList();
            return result;
        }

        private static ObjectResult AllFacilitiesForbidden()
            => StatusCode403("این عملیات روی همه‌ی شعب اجرا می‌شود و فقط برای ادمین کل با دسترسی همه‌ی شعب مجاز است.");

        private static ObjectResult StatusCode403(string message)
            => new(new { message }) { StatusCode = StatusCodes.Status403Forbidden };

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
