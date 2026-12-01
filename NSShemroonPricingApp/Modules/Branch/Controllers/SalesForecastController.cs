using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class SalesForecastController : ControllerBase
    {
        private readonly BranchDbContext _db;
        private readonly ICurrentUserService _currentUserService;
        private readonly ISalesForecastImportService _importService;

        public SalesForecastController(
            BranchDbContext db,
            ICurrentUserService currentUserService,
            ISalesForecastImportService importService)
        {
            _db = db;
            _currentUserService = currentUserService;
            _importService = importService;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var items = await _db.SalesForecastEntries
                .Where(f => f.FacilityId == facilityId && f.ForecastDate == date)
                .Select(f => new SalesForecastItemDto
                {
                    ItemId = f.ItemId,
                    ItemName = f.ItemName,
                    Quantity = f.Quantity
                })
                .ToListAsync();

            return Ok(items);
        }

        /// <summary>
        /// GET /api/SalesForecast/items?facilityId=X
        /// لیست distinct کالاهایی که این شعبه تا الان (در هر تاریخی) برایشان پیش‌بینی
        /// ثبت کرده — برای پیش‌فرض‌پرکردن جدول ثبت دستی پیش‌بینی فروش.
        /// </summary>
        [HttpGet("items")]
        public async Task<IActionResult> GetKnownItems([FromQuery] int facilityId)
        {
            var entries = await _db.SalesForecastEntries
                .Where(f => f.FacilityId == facilityId)
                .Select(f => new { f.ItemId, f.ItemName, f.UpdatedAt })
                .ToListAsync();

            var items = entries
                .GroupBy(f => f.ItemId)
                .Select(g => g.OrderByDescending(x => x.UpdatedAt).First())
                .OrderBy(x => x.ItemName)
                .Select(x => new { itemId = x.ItemId, itemName = x.ItemName })
                .ToList();

            return Ok(items);
        }

        /// <summary>
        /// GET /api/SalesForecast/template
        /// دانلود اکسل نمونه برای ایمپورت پیش‌بینی فروش.
        /// </summary>
        [HttpGet("template")]
        public async Task<IActionResult> DownloadTemplate()
        {
            var authHeader = Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer "))
            {
                return Unauthorized(new { message = "توکن ورود لازم است." });
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();
            var user = await _currentUserService.GetCurrentUserAsync(token);

            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر است." });
            }

            var fileBytes = await _importService.GenerateTemplateAsync(user);

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "sales-forecast-template.xlsx");
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SaveSalesForecastRequest request)
        {
            if (request.Items.Count == 0)
            {
                return BadRequest(new { message = "حداقل یک ردیف کالا لازم است." });
            }

            foreach (var itemInput in request.Items)
            {
                var existing = await _db.SalesForecastEntries.FirstOrDefaultAsync(f =>
                    f.FacilityId == request.FacilityId &&
                    f.ItemId == itemInput.ItemId &&
                    f.ForecastDate == request.ForecastDate);

                if (existing != null)
                {
                    existing.Quantity = itemInput.Quantity;
                    existing.ItemName = itemInput.ItemName;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    _db.SalesForecastEntries.Add(new SalesForecastEntry
                    {
                        FacilityId = request.FacilityId,
                        ItemId = itemInput.ItemId,
                        ItemName = itemInput.ItemName,
                        ForecastDate = request.ForecastDate,
                        Quantity = itemInput.Quantity
                    });
                }
            }

            await _db.SaveChangesAsync();

            return Ok(new { message = "پیش‌بینی فروش ذخیره شد.", count = request.Items.Count });
        }

        /// <summary>
        /// POST /api/SalesForecast/import-excel
        /// آپلود فایل اکسل (فرمت سپیدز) برای ثبت گروهی پیش‌بینی فروش.
        /// </summary>
        [HttpPost("import-excel")]
        public async Task<IActionResult> ImportExcel(IFormFile file)
        {
            var authHeader = Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer "))
            {
                return Unauthorized(new { message = "توکن ورود لازم است." });
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();
            var user = await _currentUserService.GetCurrentUserAsync(token);

            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر است." });
            }

            if (file == null || file.Length == 0)
            {
                return BadRequest(new { message = "فایلی انتخاب نشده است." });
            }

            using var stream = file.OpenReadStream();
            var result = await _importService.ImportAsync(user, stream);

            return Ok(result);
        }
    }
}