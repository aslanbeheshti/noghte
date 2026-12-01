using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    public class SepidzItemMapsRequest
    {
        public List<SepidzItemMapUpdate>? Items { get; set; }
    }

    /// <summary>
    /// تب «فودکاست ٪ (سپیدز)» ماژول HIFO: گزارش (Admin، Finance و Viewer)، دریافت فروش کالا از سپیدز و اکسل (Admin و Finance)،
    /// اتصال کالاهای سپیدز به کالای ERP (مشاهده: هر سه نقش؛ ویرایش: فقط Admin). سپیدز و ERP فقط خوانده می‌شوند.
    /// </summary>
    [ApiController]
    [Route("api/hifo")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class HifoFoodCostController : ControllerBase
    {
        private readonly IHifoFoodCostService _svc;
        private readonly ISepidzItemSalesService _items;
        private readonly ISepidzItemFetchRunner _runner;
        private readonly ISepidzSettingsService _sepidz;
        private readonly ISettingsService _pricing;
        private readonly AppDbContext _db;
        private readonly IHifoDishBreakdownService _breakdown;

        public HifoFoodCostController(IHifoFoodCostService svc, ISepidzItemSalesService items, ISepidzItemFetchRunner runner,
            ISepidzSettingsService sepidz, ISettingsService pricing, AppDbContext db, IHifoDishBreakdownService? breakdown = null)
        {
            _svc = svc;
            _breakdown = breakdown ?? new HifoDishBreakdownService(db, svc);
            _items = items;
            _runner = runner;
            _sepidz = sepidz;
            _pricing = pricing;
            _db = db;
        }

        private string User_ => CurrentUserAccessor.Get(HttpContext).Username;

        [HttpGet("food-cost")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> FoodCost([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            var (r, err) = await _svc.GetAsync(new FoodCostQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null }, ct);
            if (r == null) return BadRequest(new { message = err });
            var s = await _sepidz.GetAsync(ct);
            return Ok(new { result = r, sepidzConfigured = s.IsConfigured, lastFetch = JobDto(_runner.LatestItems) });
        }

        [HttpGet("food-cost/excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            var q = new FoodCostQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null };
            var (r, err) = await _svc.GetAsync(q, ct);
            if (r == null) return BadRequest(new { message = err });
            var settings = await _pricing.GetAsync(ct);
            // شعبه‌ای که در گزینه‌ها نیست (مثلاً نگاشتش برداشته شد) هم با عنوان واقعی یا #شناسه، نه «همه‌ی شعب»
            var branchTitle = q.BranchId == null ? null
                : r.BranchOptions.FirstOrDefault(o => o.Id == q.BranchId)?.Title
                  ?? await _db.Branches.AsNoTracking().Where(b => b.Id == q.BranchId).Select(b => b.Title).FirstOrDefaultAsync(ct)
                  ?? "#" + q.BranchId;
            var bytes = HifoFoodCostExcel.Build(r, branchTitle, settings.Currency);
            return File(bytes, ExcelExportService.ContentType, "hifo-food-cost-" + r.From + "-" + r.To + ".xlsx");
        }

        /// <summary>«جزئیات محاسبه»ی یک غذا (همان بازه و فیلتر شعبه‌ی تب فودکاست): اجراها، روز به روز، محاسبه‌ی دوره و نکته‌ها.</summary>
        [HttpGet("food-cost/dish/{pfaId:int}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> DishBreakdown(int pfaId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            var (b, err, notFound) = await _breakdown.GetDishBreakdownAsync(new FoodCostQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null }, pfaId, ct);
            if (notFound) return NotFound(new { message = err });
            if (b == null) return BadRequest(new { message = err });
            return Ok(b);
        }

        /// <summary>اکسل «جزئیات محاسبه»ی یک غذا با فرمول‌های زنده (Admin و Finance، مثل اکسل تب فودکاست).</summary>
        [HttpGet("food-cost/dish/{pfaId:int}/excel")]
        public async Task<IActionResult> DishBreakdownExcel(int pfaId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            var (b, err, notFound) = await _breakdown.GetDishBreakdownAsync(new FoodCostQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null }, pfaId, ct);
            if (notFound) return NotFound(new { message = err });
            if (b == null) return BadRequest(new { message = err });
            var settings = await _pricing.GetAsync(ct);
            return File(HifoDishBreakdownExcel.Build(b, settings.Currency), ExcelExportService.ContentType, HifoDishBreakdownExcel.FileName(b));
        }

        /// <summary>«دریافت فروش کالا از سپیدز» برای بازه (حداکثر ۹۳ روز) در پس‌زمینه، زیر همان قفل دریافت فروش شعب.</summary>
        [HttpPost("food-cost/fetch")]
        public async Task<IActionResult> Fetch([FromBody] SepidzFetchRequest request, CancellationToken ct)
        {
            if (!SepidzController.TryDay(request?.From, out var from) || !SepidzController.TryDay(request?.To, out var to))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            if (!(await _sepidz.GetAsync(ct)).IsConfigured)
                return BadRequest(new { message = SepidzSalesService.NotConfiguredMessage });
            var (job, error) = _runner.StartItems(from, to, User_);
            if (job == null) return BadRequest(new { message = error });
            return Accepted(JobDto(job));
        }

        [HttpGet("food-cost/fetch/{id:guid}")]
        public IActionResult FetchStatus(Guid id)
        {
            var job = _runner.GetItems(id);
            return job == null ? NotFound(new { message = "دریافت پیدا نشد." }) : Ok(JobDto(job));
        }

        [HttpGet("food-cost/fetch/latest")]
        public IActionResult FetchLatest() => Ok(JobDto(_runner.LatestItems));

        // ---------- اتصال کالاهای سپیدز ----------

        [HttpGet("item-maps")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetItemMaps(CancellationToken ct) => Ok(await _items.GetMapsAsync(ct));

        [HttpPut("item-maps")]
        [RoleAuthorize(Roles.Admin)]
        public async Task<IActionResult> SaveItemMaps([FromBody] SepidzItemMapsRequest request, CancellationToken ct)
        {
            var error = await _items.SaveMapsAsync(request?.Items ?? new List<SepidzItemMapUpdate>(), User_, ct);
            if (error != null) return BadRequest(new { message = error });
            return Ok(await _items.GetMapsAsync(ct));
        }

        /// <summary>کالاهای قابل اتصال: ردیف‌های آخرین اجرای HIFO ذخیره‌شده (برای ویرایش اتصال؛ فقط Admin).</summary>
        [HttpGet("item-maps/candidates")]
        [RoleAuthorize(Roles.Admin)]
        public async Task<IActionResult> Candidates(CancellationToken ct)
        {
            var runDate = await _db.HifoRuns.AsNoTracking().OrderByDescending(r => r.RunDate).Select(r => (DateOnly?)r.RunDate).FirstOrDefaultAsync(ct);
            return Ok(new { runDate = runDate?.ToString("yyyy-MM-dd"), items = await _items.CandidatesAsync(ct) });
        }

        internal static object? JobDto(SepidzFetchJob? j) => j == null ? null : new
        {
            id = j.Id,
            from = j.From.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            to = j.To.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            state = j.State,
            total = j.Total,
            done = j.Done,
            current = j.Current?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            rows = j.Rows,
            error = j.Error,
            unmapped = j.Unmapped,
            warnings = j.Warnings,
            startedBy = j.StartedBy
        };
    }
}
