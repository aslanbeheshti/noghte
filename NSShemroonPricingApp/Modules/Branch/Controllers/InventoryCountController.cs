using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.ComponentModel.DataAnnotations;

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
        public async Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly date, [FromQuery, Range(1, 3)] int? maxClass = null)
        {
            var items = await _countService.GetAsync(facilityId, date, maxClass);
            return Ok(items);
        }

        /// <summary>POST /api/InventoryCount/save — ذخیره‌ی جزئی، قابل تکرار</summary>
        [HttpPost("save")]
        public async Task<IActionResult> Save([FromBody] SaveInventoryCountRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            try
            {
                var count = await _countService.SaveAsync(request, user.UserId);
                return Ok(new { message = count.ToString() + " ردیف ذخیره شد.", count = count });
            }
            catch (InventoryCountScopeException ex)
            {
                return BadRequest(new { message = ex.Message, code = "count_scope_mismatch" });
            }
        }

        /// <summary>POST /api/InventoryCount/confirm?date=... — تایید نهایی و ارسال واقعی به ERP</summary>
        [HttpPost("confirm")]
        public async Task<IActionResult> Confirm([FromQuery] DateOnly date, [FromQuery, Range(1, 3)] int? maxClass = null,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ConfirmInventoryCountRequest? request = null)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            try
            {
                var result = await _countService.ConfirmAsync(user, date, maxClass, request?.ExpectedClassItemIds);
                return Ok(result);
            }
            catch (InventoryCountScopeChangedException ex)
            {
                return Conflict(new { message = ex.Message, code = "count_scope_changed" });
            }
        }

        /// <summary>GET /api/InventoryCount/export?date=... — دانلود اکسل</summary>
        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] DateOnly date, [FromQuery, Range(1, 3)] int? maxClass = null)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            var fileBytes = await _countService.ExportExcelAsync(user, date, maxClass);

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "inventory-count.xlsx");
        }

        /// <summary>POST /api/InventoryCount/import-excel?date=...</summary>
        [HttpPost("import-excel")]
        public async Task<IActionResult> ImportExcel([FromQuery] DateOnly date, IFormFile file, [FromQuery, Range(1, 3)] int? maxClass = null)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر است." });

            if (file == null || file.Length == 0)
            {
                return BadRequest(new { message = "فایلی انتخاب نشده است." });
            }

            using var stream = file.OpenReadStream();
            var result = await _countService.ImportExcelAsync(user.FacilityId, date, user.UserId, stream, maxClass);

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
