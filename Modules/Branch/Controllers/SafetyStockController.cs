using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace NSSemroonBranchApp.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    [FacilityScope]
    public class SafetyStockController : ControllerBase
    {
        private readonly BranchDbContext _db;
        private readonly ICurrentUserService _currentUserService;
        private readonly ISafetyStockExcelService _excelService;

        public SafetyStockController(
            BranchDbContext db,
            ICurrentUserService currentUserService,
            ISafetyStockExcelService excelService)
        {
            _db = db;
            _currentUserService = currentUserService;
            _excelService = excelService;
        }

        [HttpGet]
        public async Task<IActionResult> GetByFacility([FromQuery] int facilityId)
        {
            var items = await _db.SafetyStockItems
                .Where(s => s.FacilityId == facilityId && s.IsActive)
                .OrderBy(s => s.ItemName)
                .Select(s => new SafetyStockItemDto
                {
                    Id = s.Id,
                    ItemId = s.ItemId,
                    ItemName = s.ItemName,
                    MinimumQty = s.MinimumQty,
                    IsActive = s.IsActive
                })
                .ToListAsync();

            return Ok(items);
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SaveSafetyStockRequest request)
        {
            if (request.FacilityId <= 0 || request.ItemId <= 0)
            {
                return BadRequest(new { message = request.FacilityId <= 0 ? MrpPreconditions.NoFacilityMessage : "شناسه‌ی کالا نامعتبر است." });
            }

            if (request.MinimumQty < 0)
            {
                return BadRequest(new { message = "مقدار حداقل موجودی نمی‌تواند منفی باشد." });
            }

            // اگر ردیف تکراری قدیمی باشد، همان ردیف منتخب (فعال/آخرین به‌روزرسانی) به‌روز و بقیه غیرفعال می‌شوند
            var now = DateTime.UtcNow;
            var existing = SafetyStockBulkSaver.PickCanonical(
                await _db.SafetyStockItems
                    .Where(s => s.FacilityId == request.FacilityId && s.ItemId == request.ItemId)
                    .ToListAsync(),
                now);

            if (existing != null)
            {
                existing.MinimumQty = request.MinimumQty;
                existing.ItemName = request.ItemName;
                existing.IsActive = true;
                existing.UpdatedAt = now;
            }
            else
            {
                _db.SafetyStockItems.Add(new SafetyStockItem
                {
                    FacilityId = request.FacilityId,
                    ItemId = request.ItemId,
                    ItemName = request.ItemName,
                    MinimumQty = request.MinimumQty,
                    IsActive = true
                });
            }

            try
            {
                await SafetyStockBulkSaver.SaveOrConflictAsync(_db);
            }
            catch (SafetyStockBulkSaver.ConcurrentSaveException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            InvalidateDashboard(request.FacilityId);

            return Ok(new { message = "Safety Stock ذخیره شد." });
        }

        /// <summary>
        /// POST /api/branch/SafetyStock/bulk {facilityId, items:[{itemId, itemName, minimumQty|null}]}
        /// ذخیره‌ی همه‌ی ردیف‌های تغییرکرده‌ی جدول MRP در یک درخواست و یک تراکنش.
        /// minimumQty=null یعنی پاک‌کردن (غیرفعال‌سازی)؛ منفی → 400 و هیچ ردیفی ذخیره نمی‌شود.
        /// </summary>
        [HttpPost("bulk")]
        public async Task<IActionResult> SaveBulk([FromBody] SaveSafetyStockBulkRequest request)
        {
            if (request == null)
            {
                return BadRequest(new { message = "درخواست نامعتبر است." });
            }

            var user = BranchCurrentUser.Get(HttpContext);
            // FacilityScope هم همین را بررسی می‌کند؛ این بررسی صریح دفاع دوم است
            if (!user.CanAccessFacility(request.FacilityId))
            {
                return FacilityScopeAttribute.Forbidden();
            }

            try
            {
                var saved = await SafetyStockBulkSaver.SaveAsync(_db, request, user.UserId);
                InvalidateDashboard(request.FacilityId);
                return Ok(saved);
            }
            catch (SafetyStockBulkSaver.ValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (SafetyStockBulkSaver.ConcurrentSaveException ex)
            {
                // درج هم‌زمان همان کالا (ایندکس یکتا) → ۴۰۹ با پیام روشن، نه ۵۰۰
                return Conflict(new { message = ex.Message });
            }
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Deactivate(int id)
        {
            var item = await _db.SafetyStockItems.FindAsync(id);
            if (item == null)
            {
                return NotFound(new { message = "ردیف مورد نظر پیدا نشد." });
            }

            // شناسه‌ی ردیف از URL است، نه شعبه: شعبه‌ی خود ردیف بررسی می‌شود
            if (!BranchCurrentUser.Get(HttpContext).CanAccessFacility(item.FacilityId))
            {
                return FacilityScopeAttribute.Forbidden();
            }

            item.IsActive = false;
            item.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            InvalidateDashboard(item.FacilityId);

            return Ok(new { message = "غیرفعال شد." });
        }

        /// <summary>
        /// GET /api/SafetyStock/template
        /// دانلود فایل اکسل قالب، شامل لیست کامل کالاهای شعبه با شناسه‌ی دقیق.
        /// </summary>
        [HttpGet("template")]
        public async Task<IActionResult> DownloadTemplate()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر است." });
            }

            var blocked = MrpController.Precondition(user);
            if (blocked != null) return blocked;

            byte[] fileBytes;
            try
            {
                fileBytes = await _excelService.GenerateTemplateAsync(user);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { message = MrpPreconditions.ErpFailureMessage(ex), code = "erp_unavailable" });
            }

            return File(fileBytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "safety-stock-template.xlsx");
        }

        /// <summary>
        /// POST /api/SafetyStock/import-excel
        /// آپلود فایل قالب پرشده برای ثبت گروهی.
        /// </summary>
        [HttpPost("import-excel")]
        public async Task<IActionResult> ImportExcel(IFormFile file)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر است." });
            }

            // ایمپورت به ERP نیاز ندارد، ولی به شعبه‌ی واقعی (نه ادمین کل با شعبه‌ی ۰)
            var blocked = MrpController.Precondition(user, needsErp: false);
            if (blocked != null) return blocked;

            if (file == null || file.Length == 0)
            {
                return BadRequest(new { message = "فایلی انتخاب نشده است." });
            }

            using var stream = file.OpenReadStream();
            var result = await _excelService.ImportAsync(user, stream);
            InvalidateDashboard(user.FacilityId);

            return Ok(result);
        }

        /// <summary>بعد از تغییر Safety، کش ERP داشبورد همان شعبه پاک می‌شود تا کارت «زیر Safety» فوراً به‌روز شود.</summary>
        private void InvalidateDashboard(int facilityId)
            => (HttpContext?.RequestServices?.GetService(typeof(IMemoryCache)) as IMemoryCache)?.Remove(BranchDashboardErpService.CacheKey(facilityId));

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