using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// موجودی شمارش‌شده‌ی پیش‌نویس: ذخیره‌ی جزئی چندباره، خواندن، تایید نهایی، اکسل.
    /// نیاز به Token معتبر دارد.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class InventoryCountController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IInventoryCountService _countService;

        public InventoryCountController(ICurrentUserService currentUserService, IInventoryCountService countService)
        {
            _currentUserService = currentUserService;
            _countService = countService;
        }

        /// <summary>GET /api/InventoryCount?facilityId=&date=</summary>
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var items = await _countService.GetAsync(facilityId, date);
            return Ok(items);
        }

        /// <summary>POST /api/InventoryCount/save — ذخیره‌ی جزئی، قابل تکرار</summary>
        [HttpPost("save")]
        public async Task<IActionResult> Save([FromBody] SaveInventoryCountRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var count = await _countService.SaveAsync(request, user.UserId);
            return Ok(new { message = count.ToString() + " ردیف ذخیره شد.", count = count });
        }

        /// <summary>POST /api/InventoryCount/confirm?date=... — تایید نهایی و ارسال واقعی به ERP</summary>
        [HttpPost("confirm")]
        public async Task<IActionResult> Confirm([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var result = await _countService.ConfirmAsync(user, date);
            return Ok(result);
        }

        /// <summary>GET /api/InventoryCount/export?date=... — دانلود اکسل</summary>
        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] DateOnly date)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var fileBytes = await _countService.ExportExcelAsync(user, date);

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "inventory-count.xlsx");
        }

        /// <summary>POST /api/InventoryCount/import-excel?date=...</summary>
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
            var result = await _countService.ImportExcelAsync(user.FacilityId, date, user.UserId, stream);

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