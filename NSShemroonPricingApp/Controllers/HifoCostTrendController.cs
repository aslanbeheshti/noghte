using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    public class CostTrendModel2Request
    {
        public string? From { get; set; }
        public string? To { get; set; }
        public List<int>? BranchIds { get; set; }
        public List<int>? PfaIds { get; set; }
    }

    /// <summary>
    /// کارت داشبورد «بهای تمام‌شده و فودکاست»: نقطه‌های روزانه (Admin، Finance و Viewer؛ مثل تب‌های فودکاست — Warehouse نه)،
    /// و شروع محاسبه‌ی مدل دوم برای همان فیلترها (Admin و Finance، مثل «محاسبه» تب مدل دوم؛ پیگیری با api/hifo/model2/runs/{id}).
    /// ERP و سپیدز فقط خوانده می‌شوند.
    /// </summary>
    [ApiController]
    [Route("api/hifo/cost-trend")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class HifoCostTrendController : ControllerBase
    {
        private readonly CostTrendService _svc;

        public const string BadIdsMessage = "فهرست شعب یا غذاها معتبر نیست.";

        public HifoCostTrendController(AppDbContext db, IHifoFoodCostService fc, IHifoModel2RunService runs, ISettingsService settings, ILogger<HifoCostTrendController>? logger = null)
            => _svc = new CostTrendService(db, fc, runs, settings, null, logger);

        /// <summary>«1,2,3» → فهرست شناسه؛ خالی = null؛ نامعتبر = false</summary>
        internal static bool TryIds(string? csv, out List<int>? ids)
        {
            ids = null;
            if (string.IsNullOrWhiteSpace(csv)) return true;
            var list = new List<int>();
            foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0) return false;
                list.Add(id);
            }
            ids = list.Count > 0 ? list : null;
            return true;
        }

        /// <summary>GET ?from=yyyy-MM-dd&amp;to=yyyy-MM-dd[&amp;branchIds=1,2][&amp;pfaIds=10,11]</summary>
        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? branchIds, [FromQuery] string? pfaIds, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            if (!TryIds(branchIds, out var b) || !TryIds(pfaIds, out var p))
                return BadRequest(new { message = BadIdsMessage });
            var (r, err) = await _svc.GetAsync(new CostTrendQuery { From = f, To = t, BranchIds = b, PfaIds = p }, ct);
            return r == null ? BadRequest(new { message = err }) : Ok(r);
        }

        /// <summary>شروع محاسبه‌ی مدل دوم برای همان فیلترها (اجرای HIFO روز پایان بازه). نبودِ اجرا → 409 با noRun.</summary>
        [HttpPost("model2")]
        public async Task<IActionResult> StartModel2([FromBody] CostTrendModel2Request request, CancellationToken ct)
        {
            if (!SepidzController.TryDay(request?.From, out var f) || !SepidzController.TryDay(request?.To, out var t))
                return BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." });
            if ((request!.BranchIds ?? new List<int>()).Any(x => x <= 0) || (request.PfaIds ?? new List<int>()).Any(x => x <= 0))
                return BadRequest(new { message = BadIdsMessage });
            var q = new CostTrendQuery { From = f, To = t, BranchIds = request!.BranchIds, PfaIds = request.PfaIds };
            var (job, status, err, noRun) = await _svc.StartModel2Async(q, CurrentUserAccessor.Get(HttpContext).Username, ct);
            if (job != null) return Accepted(HifoModel2Controller.JobDto(job));
            if (status == 500) return StatusCode(500, new { message = err });
            return status == 409 ? Conflict(new { message = err, noRun }) : BadRequest(new { message = err, noRun });
        }
    }
}
