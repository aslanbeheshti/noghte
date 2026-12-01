using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Controllers
{
    public class CreateBranchRequest
    {
        public string? Title { get; set; }
    }

    public class UpdateBranchRequest
    {
        public string? Title { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class ImportBranchesRequest
    {
        public List<ImportBranchItem>? Facilities { get; set; }
    }

    public class ImportBranchItem
    {
        public int Id { get; set; }
        public string? Title { get; set; }
    }

    /// <summary>
    /// شعب گیرنده‌ی فاکتور. فهرست برای همه‌ی نقش‌های فاکتور؛ افزودن دستی، افزودن از انبارهای ERP و غیرفعال‌سازی فقط Admin.
    /// شعبه حذف نمی‌شود (فاکتورها به آن ارجاع دارند).
    /// </summary>
    [ApiController]
    [Route("api/branches")]
    [RoleAuthorize(Roles.Admin)]
    public class BranchesController : ControllerBase
    {
        private const int MaxTitle = 200;
        private readonly AppDbContext _db;
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _erpFactory;
        private readonly ILogger<BranchesController> _logger;

        public BranchesController(AppDbContext db, ISettingsService settings, IErpClientFactory erpFactory, ILogger<BranchesController> logger)
        {
            _db = db;
            _settings = settings;
            _erpFactory = erpFactory;
            _logger = logger;
        }

        /// <summary>GET /api/branches?all=true — پیش‌فرض فقط فعال‌ها؛ all=true (برای مدیریت) همه.</summary>
        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> List([FromQuery] bool all, CancellationToken ct)
        {
            var q = _db.Branches.AsNoTracking();
            if (!all) q = q.Where(b => b.IsActive);
            var list = await q.OrderBy(b => b.Title)
                .Select(b => new { b.Id, b.Title, b.ErpFacilityId, b.IsActive })
                .ToListAsync(ct);
            return Ok(list);
        }

        /// <summary>POST /api/branches — شعبه‌ی دستی.</summary>
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateBranchRequest request, CancellationToken ct)
        {
            var title = (request.Title ?? "").Trim();
            if (title.Length is 0 or > MaxTitle) return BadRequest(new { message = $"نام شعبه را وارد کنید (حداکثر {MaxTitle} کاراکتر)." });
            if (await _db.Branches.AnyAsync(b => b.Title == title && b.IsActive, ct))
                return Conflict(new { message = "شعبه‌ای با همین نام فعال است." });

            var branch = new Branch { Title = title, IsActive = true };
            _db.Branches.Add(branch);
            await _db.SaveChangesAsync(ct);
            return Ok(new { branch.Id, branch.Title, branch.ErpFacilityId, branch.IsActive });
        }

        /// <summary>GET /api/branches/erp-facilities — انبارهای ERP برای انتخاب به‌عنوان شعبه.</summary>
        [HttpGet("erp-facilities")]
        public async Task<IActionResult> ErpFacilities(CancellationToken ct)
        {
            var s = await _settings.GetAsync(ct);
            var connection = _settings.GetConnection(s);
            if (connection == null) return BadRequest(new { message = "اتصال ERP در «تنظیمات و اتصال» کامل نشده است." });
            try
            {
                var facilities = await _erpFactory.CreateReader(connection).GetFacilitiesAsync(ct);
                var used = await _db.Branches.Where(b => b.ErpFacilityId != null).Select(b => b.ErpFacilityId!.Value).ToListAsync(ct);
                return Ok(facilities
                    .OrderBy(f => f.Title)
                    .Select(f => new
                    {
                        id = f.Id,
                        title = f.Title ?? ("#" + f.Id),
                        branchTitle = f.BranchTitle,
                        added = used.Contains(f.Id),
                        isReference = s.ReferenceFacilityId == f.Id
                    }));
            }
            catch (Exception ex) when (ex is Application.Common.ErpException or AggregateException)
            {
                _logger.LogWarning(ex, "خواندن انبارهای ERP برای شعب ناموفق بود");
                return BadRequest(new { message = PricingRunService.DescribeError(ex) });
            }
        }

        /// <summary>POST /api/branches/import — انبارهای انتخاب‌شده‌ی ERP را شعبه می‌کند (تکراری‌ها دوباره فعال می‌شوند).</summary>
        [HttpPost("import")]
        public async Task<IActionResult> Import([FromBody] ImportBranchesRequest request, CancellationToken ct)
        {
            var items = (request.Facilities ?? new List<ImportBranchItem>()).Where(f => f != null && f.Id > 0).GroupBy(f => f.Id).Select(g => g.First()).ToList();
            if (items.Count == 0) return BadRequest(new { message = "هیچ انباری انتخاب نشده است." });

            // انبار مرکزی (انبار مبنا) فرستنده‌ی کالاست، نه شعبه‌ی گیرنده
            var settings = await _settings.GetAsync(ct);
            if (settings.ReferenceFacilityId is int refId && items.Any(i => i.Id == refId))
                return BadRequest(new { message = "انبار مرکزی (انبار مبنا) نمی‌تواند شعبه‌ی گیرنده باشد." });

            var ids = items.Select(i => i.Id).ToList();
            var existing = await _db.Branches.Where(b => b.ErpFacilityId != null && ids.Contains(b.ErpFacilityId.Value)).ToListAsync(ct);
            var activeTitles = (await _db.Branches.Where(b => b.IsActive).Select(b => b.Title).ToListAsync(ct)).ToHashSet();
            var added = 0; var reactivated = 0;
            foreach (var f in items)
            {
                var title = (f.Title ?? "").Trim();
                if (title.Length == 0) title = "انبار #" + f.Id;
                if (title.Length > MaxTitle) title = title[..MaxTitle];

                var b = existing.FirstOrDefault(x => x.ErpFacilityId == f.Id);
                if (b != null && b.IsActive) continue;
                var finalTitle = b?.Title ?? title;
                if (!activeTitles.Add(finalTitle))
                    return Conflict(new { message = $"شعبه‌ای با نام «{finalTitle}» فعال است." });

                if (b == null)
                {
                    _db.Branches.Add(new Branch { Title = title, ErpFacilityId = f.Id, IsActive = true });
                    added++;
                }
                else
                {
                    b.IsActive = true;
                    reactivated++;
                }
            }
            await _db.SaveChangesAsync(ct);
            return Ok(new { added, reactivated });
        }

        /// <summary>PUT /api/branches/{id} — تغییر نام یا فعال/غیرفعال (فاکتورهای قبلی عنوان خودشان را دارند).</summary>
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateBranchRequest request, CancellationToken ct)
        {
            var branch = await _db.Branches.FirstOrDefaultAsync(b => b.Id == id, ct);
            if (branch == null) return NotFound(new { message = "شعبه پیدا نشد." });
            var title = (request.Title ?? "").Trim();
            if (title.Length is 0 or > MaxTitle) return BadRequest(new { message = $"نام شعبه را وارد کنید (حداکثر {MaxTitle} کاراکتر)." });
            if (request.IsActive && await _db.Branches.AnyAsync(b => b.Id != id && b.Title == title && b.IsActive, ct))
                return Conflict(new { message = "شعبه‌ای با همین نام فعال است." });

            branch.Title = title;
            branch.IsActive = request.IsActive;
            await _db.SaveChangesAsync(ct);
            return Ok(new { branch.Id, branch.Title, branch.ErpFacilityId, branch.IsActive });
        }

        /// <summary>DELETE /api/branches/{id} — غیرفعال‌سازی (حذف واقعی نداریم).</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Deactivate(int id, CancellationToken ct)
        {
            var branch = await _db.Branches.FirstOrDefaultAsync(b => b.Id == id, ct);
            if (branch == null) return NotFound(new { message = "شعبه پیدا نشد." });
            branch.IsActive = false;
            await _db.SaveChangesAsync(ct);
            return Ok(new { ok = true });
        }
    }
}
