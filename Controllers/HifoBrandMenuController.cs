using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// تب «برند و منو» ماژول HIFO: مشاهده (Admin، Finance و Viewer)؛ تعریف برند و منو، تخصیص/جابه‌جایی غذا، ساخت برندها از شعب سپیدز
    /// و اکسل (Admin و Finance). فقط دیتابیس اپ؛ ERP و سپیدز دست نمی‌خورند.
    /// </summary>
    [ApiController]
    [Route("api/hifo")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class HifoBrandMenuController : ControllerBase
    {
        private readonly IHifoBrandMenuService _svc;
        private readonly ISettingsService _pricing;
        private readonly AppDbContext _db;

        public HifoBrandMenuController(IHifoBrandMenuService svc, ISettingsService pricing, AppDbContext db)
        {
            _svc = svc;
            _pricing = pricing;
            _db = db;
        }

        private string User_ => CurrentUserAccessor.Get(HttpContext).Username;

        private IActionResult Fail(BrandMenuError e) => StatusCode(e.Status, new { message = e.Message });

        // ---------- برند و منو ----------

        [HttpGet("brands")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetBrands(CancellationToken ct) => Ok(await _svc.GetTreeAsync(ct));

        [HttpPost("brands")]
        public async Task<IActionResult> CreateBrand([FromBody] BrandSaveRequest request, CancellationToken ct)
        {
            var (b, e) = await _svc.CreateBrandAsync(request ?? new BrandSaveRequest(), User_, ct);
            return e != null ? Fail(e) : Ok(new { id = b!.Id, tree = await _svc.GetTreeAsync(ct) });
        }

        [HttpPut("brands/{id:int}")]
        public async Task<IActionResult> UpdateBrand(int id, [FromBody] BrandSaveRequest request, CancellationToken ct)
        {
            var (_, e) = await _svc.UpdateBrandAsync(id, request ?? new BrandSaveRequest(), User_, ct);
            return e != null ? Fail(e) : Ok(await _svc.GetTreeAsync(ct));
        }

        [HttpDelete("brands/{id:int}")]
        public async Task<IActionResult> DeleteBrand(int id, CancellationToken ct)
        {
            var e = await _svc.DeleteBrandAsync(id, ct);
            return e != null ? Fail(e) : Ok(await _svc.GetTreeAsync(ct));
        }

        /// <summary>«ساخت برندها از شعب سپیدز»: فقط وقتی هیچ برندی نیست؛ بار دوم کاری نمی‌کند.</summary>
        [HttpPost("brands/seed")]
        public async Task<IActionResult> Seed(CancellationToken ct)
        {
            var (created, message) = await _svc.SeedFromSepidzAsync(User_, ct);
            return Ok(new { created, message, tree = await _svc.GetTreeAsync(ct) });
        }

        [HttpPost("menus")]
        public async Task<IActionResult> CreateMenu([FromBody] MenuSaveRequest request, CancellationToken ct)
        {
            var (m, e) = await _svc.CreateMenuAsync(request ?? new MenuSaveRequest(), User_, ct);
            return e != null ? Fail(e) : Ok(new { id = m!.Id, tree = await _svc.GetTreeAsync(ct) });
        }

        [HttpPut("menus/{id:int}")]
        public async Task<IActionResult> UpdateMenu(int id, [FromBody] MenuSaveRequest request, CancellationToken ct)
        {
            var (_, e) = await _svc.UpdateMenuAsync(id, request ?? new MenuSaveRequest(), User_, ct);
            return e != null ? Fail(e) : Ok(await _svc.GetTreeAsync(ct));
        }

        [HttpDelete("menus/{id:int}")]
        public async Task<IActionResult> DeleteMenu(int id, CancellationToken ct)
        {
            var e = await _svc.DeleteMenuAsync(id, ct);
            return e != null ? Fail(e) : Ok(await _svc.GetTreeAsync(ct));
        }

        // ---------- غذاها و تخصیص ----------

        [HttpGet("assignments/dishes")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetDishes(CancellationToken ct) => Ok(await _svc.GetDishesAsync(ct));

        [HttpGet("assignments/{pfaId:int}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetHistory(int pfaId, CancellationToken ct) => Ok(await _svc.GetHistoryAsync(pfaId, ct));

        /// <summary>تخصیص یا جابه‌جایی یک یا چند غذا به منو از تاریخ اعتبار (پیش‌فرض امروز)</summary>
        [HttpPost("assignments")]
        public async Task<IActionResult> Assign([FromBody] MenuAssignRequest request, CancellationToken ct)
        {
            var (result, e) = await _svc.AssignAsync(request ?? new MenuAssignRequest(), User_, ct);
            return e != null ? Fail(e) : Ok(result);
        }

        // ---------- گزارش ----------

        [HttpGet("brand-menu-report")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Report([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            var (r, err) = await _svc.ReportAsync(new FoodCostQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null }, ct);
            return r == null ? BadRequest(new { message = err }) : Ok(r);
        }

        /// <summary>اکسل (مثل اکسل تب فودکاست: Admin و Finance)</summary>
        [HttpGet("brand-menu-report/excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            var q = new FoodCostQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null };
            var (r, err) = await _svc.ReportAsync(q, ct);
            if (r == null) return BadRequest(new { message = err });
            var settings = await _pricing.GetAsync(ct);
            var branchTitle = q.BranchId == null ? null
                : r.BranchOptions.FirstOrDefault(o => o.Id == q.BranchId)?.Title
                  ?? await _db.Branches.AsNoTracking().Where(b => b.Id == q.BranchId).Select(b => b.Title).FirstOrDefaultAsync(ct)
                  ?? "#" + q.BranchId;
            var bytes = HifoBrandMenuExcel.Build(r, branchTitle, settings.Currency);
            return File(bytes, ExcelExportService.ContentType, "hifo-brand-menu-" + r.From + "-" + r.To + ".xlsx");
        }
    }
}
