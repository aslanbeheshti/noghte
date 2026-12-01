using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// ماژول ادمین «جمع‌بندی کسری شعب»: دیدن کسری هنوز تسویه‌نشده‌ی هر شعبه (فرایند۱ + MRP) و
    /// ترکیب چند شعبه‌ی انتخاب‌شده در یک لیست نیازمندی جمع‌شده (فقط گزارش، بدون اثر روی ERP).
    /// همه‌ی اکشن‌ها فقط ادمین کل.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize(BranchRoles.SuperAdmin)]
    [FacilityScope]
    public class AdminShortageController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IAdminShortageAggregationService _aggregationService;

        public AdminShortageController(ICurrentUserService currentUserService, IAdminShortageAggregationService aggregationService)
        {
            _currentUserService = currentUserService;
            _aggregationService = aggregationService;
        }

        [HttpGet("branches")]
        public async Task<IActionResult> GetBranchShortages([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            if (user.Role != "SuperAdmin") return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این بخش دسترسی دارد." });

            var result = await _aggregationService.GetBranchShortagesAsync(date);
            // ادمین کل با دسترسی محدود فقط شعب مجاز خودش را می‌بیند
            return Ok(result.Where(b => user.CanAccessFacility(b.FacilityId)).ToList());
        }

        [HttpGet("combined")]
        public async Task<IActionResult> GetCombined([FromQuery] string facilityIds, [FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            if (user.Role != "SuperAdmin") return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این بخش دسترسی دارد." });

            var ids = ParseFacilityIds(facilityIds);
            if (ids.Count == 0) return BadRequest(new { message = "حداقل یک شعبه باید انتخاب شود." });

            var result = await _aggregationService.GetCombinedShortageAsync(ids, date);
            return Ok(result);
        }

        [HttpGet("combined/export")]
        public async Task<IActionResult> ExportCombined([FromQuery] string facilityIds, [FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            if (user.Role != "SuperAdmin") return StatusCode(StatusCodes.Status403Forbidden, new { message = "فقط ادمین کل به این بخش دسترسی دارد." });

            var ids = ParseFacilityIds(facilityIds);
            if (ids.Count == 0) return BadRequest(new { message = "حداقل یک شعبه باید انتخاب شود." });

            var fileBytes = await _aggregationService.ExportCombinedShortageExcelAsync(ids, date);
            return File(fileBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "combined-shortage.xlsx");
        }

        private static List<int> ParseFacilityIds(string facilityIds)
        {
            return (facilityIds ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s.Trim(), out var id) ? id : (int?)null)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToList();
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
