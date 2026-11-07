using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class MonthlyInventoryController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IMonthlyInventoryService _monthlyService;

        public MonthlyInventoryController(ICurrentUserService currentUserService, IMonthlyInventoryService monthlyService)
        {
            _currentUserService = currentUserService;
            _monthlyService = monthlyService;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var items = await _monthlyService.GetAsync(facilityId, date);
            return Ok(items);
        }

        [HttpPost("save")]
        public async Task<IActionResult> Save([FromBody] SaveMonthlyCountRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var count = await _monthlyService.SaveAsync(request, user.UserId);
            return Ok(new { message = count.ToString() + " ردیف ذخیره شد.", count = count });
        }

        /// <summary>GET /api/MonthlyInventory/history?date=... — تاریخچه‌ی ارسال‌های قبلی موفق</summary>
        [HttpGet("history")]
        public async Task<IActionResult> History([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var history = await _monthlyService.GetConfirmationHistoryAsync(user.FacilityId, date);
            return Ok(history);
        }

        [HttpPost("confirm")]
        public async Task<IActionResult> Confirm([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var result = await _monthlyService.ConfirmAsync(user, date);
            return Ok(result);
        }

        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var fileBytes = await _monthlyService.ExportExcelAsync(user, date);

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "monthly-inventory-count.xlsx");
        }

        [HttpPost("import-excel")]
        public async Task<IActionResult> ImportExcel([FromQuery] DateOnly date, IFormFile file)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            if (file == null || file.Length == 0)
            {
                return BadRequest(new { message = "فایلی انتخاب نشده است." });
            }

            using var stream = file.OpenReadStream();
            var result = await _monthlyService.ImportExcelAsync(user.FacilityId, date, user.UserId, stream);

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