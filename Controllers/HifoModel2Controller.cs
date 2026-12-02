using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    public class Model2RunRequest
    {
        public string? From { get; set; }
        public string? To { get; set; }
        /// <summary>yyyy-MM-dd؛ خالی = امروز</summary>
        public string? EvalDate { get; set; }
        public int? BranchId { get; set; }
        public int[]? BranchIds { get; set; }
    }

    /// <summary>
    /// تب «فودکاست ٪ — مدل دوم» ماژول HIFO (BOM روز فروش × قیمت HIFO روز ارزیابی): محاسبه‌ی پس‌زمینه، پیگیری و اکسل (Admin و Finance)؛
    /// نتیجه‌ی کش‌شده، جزئیات یک غذا و گزینه‌ها (Admin، Finance و Viewer). ERP و سپیدز فقط خوانده می‌شوند؛ چیزی ذخیره نمی‌شود.
    /// </summary>
    [ApiController]
    [Route("api/hifo/model2")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class HifoModel2Controller : ControllerBase
    {
        private readonly IHifoModel2RunService _runs;
        private readonly IHifoFoodCostService _fc;
        private readonly ISettingsService _settings;
        private readonly AppDbContext _db;

        public HifoModel2Controller(IHifoModel2RunService runs, IHifoFoodCostService fc, ISettingsService settings, AppDbContext db)
        {
            _runs = runs;
            _fc = fc;
            _settings = settings;
            _db = db;
        }

        private HifoModel2Service Svc() => new(_db, _fc);

        /// <summary>مهر داده‌ی کلید کش (فروش، اتصال، تخصیص و تنظیمات موتور)</summary>
        private async Task<string> StampAsync(CancellationToken ct)
            => await Svc().StampAsync(HifoModel2Service.EngineSettings(await _settings.GetAsync(ct)), ct);

        private static bool TryQuery(string? from, string? to, string? evalDate, int? branchId, out Model2Query q)
        {
            q = new Model2Query();
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t)) return false;
            DateOnly e;
            if (string.IsNullOrWhiteSpace(evalDate)) e = TehranTime.Today();
            else if (!SepidzController.TryDay(evalDate, out e)) return false;
            q = new Model2Query { From = f, To = t, EvalDate = e, BranchId = branchId is > 0 ? branchId : null };
            return true;
        }

        private IActionResult CheckError(Model2Check c)
            => c.Status == 409 ? Conflict(new { message = c.Error, noRun = c.NoRun }) : BadRequest(new { message = c.Error, noRun = c.NoRun });

        /// <summary>نتیجه‌ی کش‌شده‌ی همان (بازه، شعبه، تاریخ ارزیابی، اجرا)؛ وگرنه پاسخ خطا</summary>
        private async Task<(Model2Result? Result, IActionResult? Error)> CachedAsync(string? from, string? to, string? evalDate, int? branchId, CancellationToken ct)
        {
            if (!TryQuery(from, to, evalDate, branchId, out var q)) return (null, BadRequest(new { message = "بازه یا تاریخ ارزیابی معتبر نیست." }));
            var check = await Svc().CheckAsync(q, ct);
            if (!check.Ok) return (null, CheckError(check));
            var r = _runs.Cached(q, check.RunId, await StampAsync(ct));
            if (r == null)
                return (null, NotFound(new { message = "این بازه با این تاریخ ارزیابی هنوز محاسبه نشده (یا نتیجه منقضی شده)؛ «محاسبه» را بزنید.", notComputed = true }));
            return (r, null);
        }

        /// <summary>شروع محاسبه‌ی پس‌زمینه (همیشه تازه). نبودِ اجرای HIFO روز ارزیابی → 409 با noRun.</summary>
        [HttpPost("runs")]
        public async Task<IActionResult> Start([FromBody] Model2RunRequest request, CancellationToken ct)
        {
            if (!TryQuery(request?.From, request?.To, request?.EvalDate, request?.BranchId, out var q))
                return BadRequest(new { message = "بازه یا تاریخ ارزیابی معتبر نیست." });
            if (request?.BranchIds is { Length: > 0 } branches)
            {
                if (branches.Any(id => id <= 0)) return BadRequest(new { message = "شناسهٔ شعبه معتبر نیست." });
                var selection = branches.Append(q.BranchId ?? branches[0]).Distinct().Order().ToArray();
                q = new Model2Query
                {
                    From = q.From, To = q.To, EvalDate = q.EvalDate,
                    BranchId = selection.Length == 1 ? selection[0] : null,
                    BranchIds = selection.Length > 1 ? selection : null
                };
            }
            var check = await Svc().CheckAsync(q, ct);
            if (!check.Ok) return CheckError(check);
            try
            {
                var job = _runs.Start(q, check.RunId, await StampAsync(ct), CurrentUserAccessor.Get(HttpContext).Username);
                return Accepted(JobDto(job));
            }
            catch (PricingException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        [HttpGet("runs/{id:guid}")]
        public IActionResult Status(Guid id)
        {
            var job = _runs.Get(id);
            return job == null ? NotFound(new { message = "این محاسبه پیدا نشد یا منقضی شده؛ دوباره محاسبه کنید." }) : Ok(JobDto(job));
        }

        [HttpGet("runs/{id:guid}/result")]
        public IActionResult RunResult(Guid id)
        {
            var job = _runs.Get(id);
            if (job == null) return NotFound(new { message = "این محاسبه پیدا نشد یا منقضی شده؛ دوباره محاسبه کنید." });
            if (job.Status != RunStatuses.Succeeded || job.Result == null) return Conflict(new { message = job.Status == RunStatuses.Failed ? job.Message : "محاسبه هنوز تمام نشده است." });
            return Ok(job.Result);
        }

        /// <summary>نتیجه‌ی محاسبه‌شده (کش حافظه) برای همه‌ی نقش‌های مشاهده</summary>
        [HttpGet("result")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Result([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? evalDate, [FromQuery] int? branchId, CancellationToken ct)
        {
            var (r, error) = await CachedAsync(from, to, evalDate, branchId, ct);
            return error ?? Ok(r);
        }

        [HttpGet("dish/{pfaId:int}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Dish(int pfaId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? evalDate, [FromQuery] int? branchId, CancellationToken ct)
        {
            var (r, error) = await CachedAsync(from, to, evalDate, branchId, ct);
            if (error != null) return error;
            var (b, err) = HifoModel2Service.Breakdown(r!, pfaId);
            return b == null ? NotFound(new { message = err }) : Ok(b);
        }

        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? evalDate, [FromQuery] int? branchId, CancellationToken ct)
        {
            var (r, error) = await CachedAsync(from, to, evalDate, branchId, ct);
            if (error != null) return error;
            var settings = await _settings.GetAsync(ct);
            return File(HifoModel2Excel.Build(r!, settings.Currency), ExcelExportService.ContentType, HifoModel2Excel.FileName(r!));
        }

        [HttpGet("dish/{pfaId:int}/excel")]
        public async Task<IActionResult> DishExcel(int pfaId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? evalDate, [FromQuery] int? branchId, CancellationToken ct)
        {
            var (r, error) = await CachedAsync(from, to, evalDate, branchId, ct);
            if (error != null) return error;
            var (b, err) = HifoModel2Service.Breakdown(r!, pfaId);
            if (b == null) return NotFound(new { message = err });
            var settings = await _settings.GetAsync(ct);
            return File(HifoModel2DishExcel.Build(b, settings.Currency), ExcelExportService.ContentType, HifoModel2DishExcel.FileName(b));
        }

        /// <summary>گزینه‌های فرم: شعب نگاشت‌شده و تاریخ اجراهای HIFO ذخیره‌شده (برای انتخاب تاریخ ارزیابی).</summary>
        [HttpGet("options")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Options(CancellationToken ct)
        {
            var branchIds = await _db.SepidzBranchMaps.AsNoTracking().Where(m => !m.Ignored && m.BranchId != null).Select(m => m.BranchId!.Value).Distinct().ToListAsync(ct);
            var branches = await _db.Branches.AsNoTracking().Where(b => branchIds.Contains(b.Id)).Select(b => new { b.Id, b.Title }).ToListAsync(ct);
            var runDates = await _db.HifoRuns.AsNoTracking().OrderByDescending(r => r.RunDate).Select(r => r.RunDate).ToListAsync(ct);
            return Ok(new
            {
                branchOptions = branches.OrderBy(b => b.Title, StringComparer.Ordinal).Select(b => new { id = b.Id, title = b.Title }),
                runDates = runDates.Select(HifoModel2Service.Iso),
                today = HifoModel2Service.Iso(TehranTime.Today()),
                maxRangeDays = HifoModel2Service.MaxRangeDays
            });
        }

        internal static object JobDto(Model2Job j) => new
        {
            id = j.Id,
            from = HifoModel2Service.Iso(j.Query.From),
            to = HifoModel2Service.Iso(j.Query.To),
            evalDate = HifoModel2Service.Iso(j.Query.EvalDate),
            branchId = j.Query.BranchId,
            status = j.Status,
            message = j.Message,
            done = Volatile.Read(ref j.Done),
            total = Volatile.Read(ref j.Total),
            startedBy = j.StartedBy
        };
    }
}
