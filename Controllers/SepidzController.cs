using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    public class SepidzFetchRequest
    {
        /// <summary>yyyy-MM-dd (روز تهران)</summary>
        public string? From { get; set; }
        public string? To { get; set; }
    }

    /// <summary>
    /// «اتصال سپیدز»: تنظیمات و نگاشت شعب (فقط Admin)، و «دریافت فروش» دستی (Admin و Finance).
    /// همه‌ی فراخوانی‌های سپیدز فقط‌خواندنی‌اند؛ رمز هرگز برگردانده نمی‌شود.
    /// </summary>
    [ApiController]
    [Route("api/sepidz")]
    [RoleAuthorize(Roles.Admin)]
    public class SepidzController : ControllerBase
    {
        private readonly ISepidzSettingsService _settings;
        private readonly ISepidzSalesService _sales;
        private readonly ISepidzFetchRunner _runner;
        private readonly AppDbContext _db;
        private readonly ILogger<SepidzController> _logger;

        public SepidzController(ISepidzSettingsService settings, ISepidzSalesService sales, ISepidzFetchRunner runner, AppDbContext db, ILogger<SepidzController> logger)
        {
            _settings = settings;
            _sales = sales;
            _runner = runner;
            _db = db;
            _logger = logger;
        }

        private string User_ => CurrentUserAccessor.Get(HttpContext).Username;

        [HttpGet("settings")]
        public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(await _settings.GetForUiAsync(ct));

        [HttpPut("settings")]
        public async Task<IActionResult> SaveSettings([FromBody] SepidzSettingsUpdate request, CancellationToken ct)
        {
            var error = await _settings.SaveAsync(request ?? new SepidzSettingsUpdate(), User_, ct);
            if (error != null) return BadRequest(new { message = error });
            return Ok(await _settings.GetForUiAsync(ct));
        }

        /// <summary>
        /// «تست اتصال»: فهرست شعب سپیدز (و اگر شعبه‌ی ورود انتخاب شده، ورود و خروج). شعب جدید با پیشنهاد خودکار به جدول نگاشت اضافه می‌شوند.
        /// مقادیر فرم بر ذخیره‌شده اولویت دارند؛ رمز خالی = رمز ذخیره‌شده (فقط برای همان آدرس و کاربر).
        /// </summary>
        [HttpPost("test-connection")]
        public async Task<IActionResult> TestConnection([FromBody] SepidzSettingsUpdate? request, CancellationToken ct)
        {
            var saved = await _settings.GetAsync(ct);
            var (conn, error) = _settings.ResolveForTest(saved, request);
            if (conn == null) return BadRequest(new { message = error });
            try
            {
                var r = await _sales.TestAsync(conn, User_, ct);
                return Ok(new
                {
                    loggedIn = r.LoggedIn,
                    message = r.LoggedIn ? "ورود به سپیدز موفق بود و " + r.Branches.Count + " شعبه خوانده شد."
                        : "فهرست شعب سپیدز خوانده شد؛ «شعبه‌ی ورود» را انتخاب و دوباره «تست اتصال» را بزنید تا ورود هم بررسی شود.",
                    branches = r.Branches.Select(b => new { id = b.Id, title = b.Title }),
                    mappings = r.Mappings,
                    appBranches = await AppBranchesAsync(ct)
                });
            }
            catch (SepidzException ex)
            {
                _logger.LogWarning(ex, "تست اتصال سپیدز ناموفق بود");
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("mappings")]
        public async Task<IActionResult> GetMappings(CancellationToken ct)
            => Ok(new { mappings = await _sales.GetMappingsAsync(ct), appBranches = await AppBranchesAsync(ct) });

        [HttpPut("mappings")]
        public async Task<IActionResult> SaveMappings([FromBody] List<SepidzMapUpdate> updates, CancellationToken ct)
        {
            var error = await _sales.SaveMappingsAsync(updates ?? new List<SepidzMapUpdate>(), User_, ct);
            if (error != null) return BadRequest(new { message = error });
            return Ok(new { mappings = await _sales.GetMappingsAsync(ct), appBranches = await AppBranchesAsync(ct) });
        }

        /// <summary>«دریافت فروش» دستی برای بازه (حداکثر ۹۳ روز) در پس‌زمینه؛ پیشرفت با GET fetch/{id}.</summary>
        [HttpPost("fetch")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public async Task<IActionResult> Fetch([FromBody] SepidzFetchRequest request, CancellationToken ct)
        {
            if (!TryDay(request?.From, out var from) || !TryDay(request?.To, out var to))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            if (!(await _settings.GetAsync(ct)).IsConfigured)
                return BadRequest(new { message = SepidzSalesService.NotConfiguredMessage });
            var (job, error) = _runner.Start(from, to, User_);
            if (job == null) return BadRequest(new { message = error });
            return Accepted(JobDto(job));
        }

        [HttpGet("fetch/{id:guid}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public IActionResult FetchStatus(Guid id)
        {
            var job = _runner.Get(id);
            return job == null ? NotFound(new { message = "دریافت پیدا نشد." }) : Ok(JobDto(job));
        }

        [HttpGet("fetch/latest")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public IActionResult FetchLatest()
        {
            var job = _runner.Latest;
            return Ok(job == null ? null : JobDto(job));
        }

        internal static object JobDto(SepidzFetchJob j) => new
        {
            id = j.Id,
            from = j.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            to = j.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            state = j.State,
            total = j.Total,
            done = j.Done,
            current = j.Current?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            rows = j.Rows,
            error = j.Error,
            unmapped = j.Unmapped,
            startedBy = j.StartedBy
        };

        private async Task<object> AppBranchesAsync(CancellationToken ct)
            => await _db.Branches.AsNoTracking().OrderBy(b => b.Title)
                .Select(b => new { id = b.Id, title = b.Title, erpFacilityId = b.ErpFacilityId, isActive = b.IsActive }).ToListAsync(ct);

        internal static bool TryDay(string? s, out DateOnly d)
            => DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
    }

    /// <summary>«مقایسه فروش و بهای ارسالی» (Admin و Finance): فقط از دیتابیس اپ.</summary>
    [ApiController]
    [Route("api/sales-comparison")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class SalesComparisonController : ControllerBase
    {
        private readonly ISalesComparisonService _svc;
        private readonly ISettingsService _pricing;

        public SalesComparisonController(ISalesComparisonService svc, ISettingsService pricing)
        {
            _svc = svc;
            _pricing = pricing;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId,
            [FromQuery] string? granularity, [FromQuery] bool staffMeal = false, [FromQuery] bool credit = true, CancellationToken ct = default)
        {
            var (q, error) = Query(from, to, branchId, granularity, staffMeal, credit);
            if (q == null) return BadRequest(new { message = error });
            var (r, err) = await _svc.GetAsync(q, ct);
            return r == null ? BadRequest(new { message = err }) : Ok(r);
        }

        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId,
            [FromQuery] string? granularity, [FromQuery] bool staffMeal = false, [FromQuery] bool credit = true, CancellationToken ct = default)
        {
            var (q, error) = Query(from, to, branchId, granularity, staffMeal, credit);
            if (q == null) return BadRequest(new { message = error });
            var (r, err) = await _svc.GetAsync(q, ct);
            if (r == null) return BadRequest(new { message = err });
            var settings = await _pricing.GetAsync(ct);
            var branchTitle = q.BranchId == null ? null : r.BranchOptions.FirstOrDefault(o => o.Id == q.BranchId)?.Title;
            var bytes = SalesComparisonService.BuildExcel(r, branchTitle, settings.Currency);
            return File(bytes, ExcelExportService.ContentType, "sales-vs-shipped-" + r.From + "-" + r.To + ".xlsx");
        }

        internal static (SalesComparisonQuery? Query, string? Error) Query(string? from, string? to, int? branchId, string? granularity, bool staffMeal, bool credit)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return (null, "بازه‌ی تاریخ معتبر نیست.");
            var g = string.IsNullOrWhiteSpace(granularity) ? SalesGranularity.Daily : granularity.Trim().ToLowerInvariant();
            if (!SalesGranularity.IsValid(g)) return (null, "دوره‌ی نمودار باید روزانه، هفتگی یا ماهانه باشد.");
            return (new SalesComparisonQuery { From = f, To = t, BranchId = branchId is > 0 ? branchId : null, Granularity = g, IncludeStaffMeal = staffMeal, IncludeCredit = credit }, null);
        }
    }
}
