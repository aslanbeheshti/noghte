using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// مرحله۰ ماژول «محاسبات فروش»: ورود فروش واقعی (اکسل سپیدز).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class SalesActualController : ControllerBase
    {
        private readonly BranchDbContext _db;
        private readonly ICurrentUserService _currentUserService;
        private readonly ISalesActualImportService _importService;

        public SalesActualController(
            BranchDbContext db,
            ICurrentUserService currentUserService,
            ISalesActualImportService importService)
        {
            _db = db;
            _currentUserService = currentUserService;
            _importService = importService;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var items = await _db.SalesActualEntries
                .Where(f => f.FacilityId == facilityId && f.SaleDate == date)
                .Select(f => new SalesActualItemDto
                {
                    ItemId = f.ItemId,
                    ItemName = f.ItemName,
                    SaleDate = f.SaleDate,
                    QtySold = f.QtySold,
                    Price = f.Price,
                    UnitTitle = f.UnitTitle,
                    CategoryTitle = f.CategoryTitle,
                    ProductTitle = f.ProductTitle
                })
                .ToListAsync();

            return Ok(items);
        }

        [HttpGet("period")]
        public async Task<IActionResult> GetPeriod([FromQuery] int facilityId, [FromQuery] DateOnly from, [FromQuery] DateOnly to)
        {
            var items = await _db.SalesActualEntries
                .Where(f => f.FacilityId == facilityId && f.SaleDate >= from && f.SaleDate <= to)
                .OrderBy(f => f.SaleDate).ThenBy(f => f.ItemName)
                .Select(f => new SalesActualItemDto
                {
                    ItemId = f.ItemId,
                    ItemName = f.ItemName,
                    SaleDate = f.SaleDate,
                    QtySold = f.QtySold,
                    Price = f.Price,
                    UnitTitle = f.UnitTitle,
                    CategoryTitle = f.CategoryTitle,
                    ProductTitle = f.ProductTitle
                })
                .ToListAsync();

            return Ok(items);
        }

        [HttpGet("template")]
        public async Task<IActionResult> DownloadTemplate()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            var fileBytes = await _importService.GenerateTemplateAsync(user);

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "sales-actual-template.xlsx");
        }

        [HttpPost("import-excel")]
        public async Task<IActionResult> ImportExcel(IFormFile file)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null) return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });

            if (file == null || file.Length == 0)
            {
                return BadRequest(new { message = "فایلی انتخاب نشده است." });
            }

            using var stream = file.OpenReadStream();
            var result = await _importService.ImportAsync(user, stream);

            return Ok(result);
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SalesActualItemDto item, [FromQuery] int facilityId)
        {
            var existing = await _db.SalesActualEntries.FirstOrDefaultAsync(f =>
                f.FacilityId == facilityId &&
                f.ItemId == item.ItemId &&
                f.SaleDate == item.SaleDate);

            if (existing != null)
            {
                existing.QtySold = item.QtySold;
                existing.Price = item.Price;
                existing.ItemName = item.ItemName;
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                _db.SalesActualEntries.Add(new SalesActualEntry
                {
                    FacilityId = facilityId,
                    ItemId = item.ItemId,
                    ItemName = item.ItemName,
                    SaleDate = item.SaleDate,
                    QtySold = item.QtySold,
                    Price = item.Price
                });
            }

            await _db.SaveChangesAsync();

            return Ok(new { message = "فروش واقعی ذخیره شد." });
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
