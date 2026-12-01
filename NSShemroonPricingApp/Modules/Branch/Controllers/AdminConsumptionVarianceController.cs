using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// «جمع‌بندی انحراف مصرف شعب» (/api/branch/AdminConsumptionVariance؛ فاز ۲ انحراف مصرف، ۲۰۲۶-۱۱-۲۲).
    /// فقط ادمین کل؛ هر شعبه‌ی درخواستی با CanAccessFacility بررسی می‌شود (FacilityScope روی facilityIds + دوباره در سرویس → ۴۰۳).
    /// فقط خواندن snapshotهای ذخیره‌شده از دیتابیس محلی؛ هیچ تماس ERP یا سپیدز. بازه حداکثر ۹۳ روز (۴۰۰ با پیام فارسی).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize(BranchRoles.SuperAdmin)]
    [FacilityScope]
    public class AdminConsumptionVarianceController : ControllerBase
    {
        private readonly IConsumptionVarianceAggregationService _service;

        public AdminConsumptionVarianceController(IConsumptionVarianceAggregationService service)
        {
            _service = service;
        }

        /// <summary>GET branches — شعب مجاز این ادمین (بدون انبار مرکزی) + امروز/دیروز تهران.</summary>
        [HttpGet("branches")]
        public IActionResult Branches()
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                return Ok(_service.GetOptions(user));
            }
            catch (BranchOrderException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET summary?facilityIds=11,44&amp;from=&amp;to= — جمع‌بندی snapshotهای ذخیره‌شده.</summary>
        [HttpGet("summary")]
        public async Task<IActionResult> Summary([FromQuery] string? facilityIds, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                return Ok(await _service.GetSummaryAsync(user, ParseFacilityIds(facilityIds), from, to));
            }
            catch (BranchOrderException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET summary/export — همان جمع‌بندی در اکسل (۳ برگه).</summary>
        [HttpGet("summary/export")]
        public async Task<IActionResult> Export([FromQuery] string? facilityIds, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                var (content, name) = await _service.ExportExcelAsync(user, ParseFacilityIds(facilityIds), from, to);
                return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
            }
            catch (BranchOrderException ex)
            {
                return Error(ex);
            }
        }

        private static ObjectResult Error(BranchOrderException ex)
            => new(new { message = ex.Message, code = ex.Code }) { StatusCode = ex.StatusCode };

        private static List<int> ParseFacilityIds(string? facilityIds)
        {
            return (facilityIds ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s.Trim(), out var id) ? id : (int?)null)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToList();
        }
    }
}
