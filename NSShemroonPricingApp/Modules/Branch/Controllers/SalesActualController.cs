using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Sepidz;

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
        private readonly ISalesActualSepidzService _sepidzService;
        private readonly ISalesActualCodeSource? _codeSource;

        /// <param name="codeSource">پل پنل مرکزی برای ستون‌های «کد ERP» و «کد سپیدز» (۲۰۲۶-۱۱-۲۳)؛ در DI همیشه ثبت است.</param>
        public SalesActualController(
            BranchDbContext db,
            ICurrentUserService currentUserService,
            ISalesActualImportService importService,
            ISalesActualSepidzService sepidzService,
            ISalesActualCodeSource? codeSource = null)
        {
            _db = db;
            _currentUserService = currentUserService;
            _importService = importService;
            _sepidzService = sepidzService;
            _codeSource = codeSource;
        }

        /// <summary>
        /// POST fetch-sepidz {facilityId, date, confirmReplace} — «دریافت از سپیدز» (۲۰۲۶-۱۱-۲۲): فروش همین شعبه و روز از سپیدز
        /// (فقط خواندن؛ ERP فقط GET متادیتا) و جایگزینی کامل ردیف‌های همان روز در یک تراکنش.
        /// روزی که ردیف دارد بدون confirmReplace = ۴۰۹ confirm_replace با existingCount؛ خطای سپیدز/بی‌نگاشت = پیام فارسی بدون تغییر.
        /// </summary>
        [HttpPost("fetch-sepidz")]
        public async Task<IActionResult> FetchSepidz([FromBody] SalesActualSepidzRequest request)
        {
            var user = BranchCurrentUser.Get(HttpContext);
            try
            {
                return Ok(await _sepidzService.FetchAsync(user, request));
            }
            catch (BranchOrderException ex)
            {
                object body = ex.Code == "confirm_replace"
                    ? new { message = ex.Message, code = ex.Code, existingCount = ex.Details as int? ?? 0 }
                    : new { message = ex.Message, code = ex.Code };
                return new ObjectResult(body) { StatusCode = ex.StatusCode };
            }
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            return Ok(await DayRowsAsync(facilityId, date));
        }

        /// <summary>
        /// GET export?facilityId=&amp;date= — «خروجی اکسل» فروش واقعی روز (۲۰۲۶-۱۱-۲۳): همه‌ی ردیف‌های روز با کد ERP و کد سپیدز و جمع.
        /// همان دسترسی GET (BranchAuthorize + FacilityScope)؛ روز بدون ردیف = ۴۰۴ با پیام فارسی.
        /// </summary>
        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] int facilityId, [FromQuery] DateOnly date)
        {
            var rows = await DayRowsAsync(facilityId, date);
            if (rows.Count == 0)
                return NotFound(new { message = EmptyDayExportMessage, code = "no_sales" });
            rows = rows.OrderBy(r => r.ItemName, StringComparer.Ordinal).ThenBy(r => r.ItemId).ToList();
            return File(SalesActualExcel.Build(rows, date),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                SalesActualExcel.FileName(date));
        }

        public const string EmptyDayExportMessage = "فروشی برای این روز ثبت نشده است؛ خروجی اکسل خالی ساخته نمی‌شود.";

        private async Task<List<SalesActualItemDto>> DayRowsAsync(int facilityId, DateOnly date)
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
            await FillCodesAsync(items);
            return items;
        }

        /// <summary>کد ERP و کد سپیدز هر ردیف از پل پنل مرکزی (فقط دیتابیس اپ). بدون پل (ساخت دستی در تست‌های قدیمی) = کد ERP همان شناسه‌ی PFA.</summary>
        private async Task FillCodesAsync(List<SalesActualItemDto> items)
        {
            if (items.Count == 0) return;
            var codes = _codeSource == null
                ? new Dictionary<int, SalesActualItemCodes>()
                : await _codeSource.CodesForPfasAsync(items.Select(i => i.ItemId).Distinct().ToList(), HttpContext?.RequestAborted ?? default);
            foreach (var i in items)
            {
                if (codes.TryGetValue(i.ItemId, out var c))
                {
                    i.ErpCode = c.ErpCode;
                    i.SepidzCodes = c.SepidzCodes;
                }
                else
                {
                    i.ErpCode = i.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }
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
            await FillCodesAsync(items);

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
