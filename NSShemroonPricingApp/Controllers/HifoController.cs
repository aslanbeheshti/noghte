using System.Globalization;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// ماژول «بهای تمام‌شده HIFO»: محاسبه‌ی پس‌زمینه، پیگیری، ذخیره و اکسل (Admin و Finance)؛
    /// فهرست و مشاهده‌ی اجراهای ذخیره‌شده (Admin، Finance و Viewer). Warehouse دسترسی ندارد.
    /// ERP فقط خوانده می‌شود (همان IErpReader قیمت‌گذاری روز)؛ نتیجه هرگز در فاکتورها استفاده نمی‌شود.
    /// </summary>
    [ApiController]
    [Route("api/hifo")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class HifoController : ControllerBase
    {
        private readonly IHifoRunService _runs;
        private readonly IHifoStore _store;
        private readonly ISettingsService _settings;

        public HifoController(IHifoRunService runs, IHifoStore store, ISettingsService settings)
        {
            _runs = runs;
            _store = store;
            _settings = settings;
        }

        [HttpPost("runs")]
        public IActionResult Start([FromBody] StartRunRequest request)
        {
            if (!DateOnly.TryParseExact((request?.Date ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return BadRequest(new { message = "تاریخ مبنا معتبر نیست." });
            if (date > TehranTime.Today())
                return BadRequest(new { message = "تاریخ مبنا نمی‌تواند بعد از امروز باشد." });

            try
            {
                var run = _runs.Start(date, CurrentUserAccessor.Get(HttpContext).Username);
                return Ok(new { id = run.Id });
            }
            catch (PricingException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        [HttpGet("runs/{id:guid}")]
        public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        {
            var run = _runs.Get(id);
            if (run == null) return NotFound(new { message = "این محاسبه پیدا نشد یا منقضی شده؛ دوباره محاسبه کنید." });

            var ok = run.Status == RunStatuses.Succeeded && run.Rows != null;
            return Ok(new
            {
                id = run.Id,
                date = run.Date.ToString("yyyy-MM-dd"),
                status = run.Status,
                message = run.Message,
                done = Volatile.Read(ref run.Done),
                total = Volatile.Read(ref run.Total),
                saved = run.Saved,
                savedExists = ok && await _store.ExistsAsync(run.Date, ct),
                periodTitle = ok ? run.Period?.Title : null,
                facilityTitle = ok ? run.Meta?.FacilityTitle : null,
                runWarnings = ok ? run.RunWarnings : null,
                rows = ok ? run.Rows!.Select(RowView) : null
            });
        }

        [HttpGet("runs/{id:guid}/rows/{pfaId:int}")]
        public IActionResult GetDetail(Guid id, int pfaId)
        {
            var run = _runs.Get(id);
            if (run?.Rows == null || !run.Details.TryGetValue(pfaId, out var json) || string.IsNullOrEmpty(json))
                return NotFound(new { message = "ردیف پیدا نشد." });
            return Content(json, "application/json");
        }

        [HttpPost("runs/{id:guid}/save")]
        public async Task<IActionResult> Save(Guid id, [FromBody] SaveRunRequest? request, CancellationToken ct)
        {
            var run = _runs.Get(id);
            if (run?.Rows == null || run.Status != RunStatuses.Succeeded)
                return NotFound(new { message = "نتیجه‌ی محاسبه پیدا نشد؛ دوباره محاسبه کنید." });

            var needsConfirm = Conflict(new { needsConfirm = true, message = "برای این روز قبلاً اجرای HIFO ذخیره شده. جایگزین شود؟" });
            HifoRun? saved;
            try
            {
                // بررسی «قبلاً ذخیره شده» داخل تراکنش SaveAsync است
                saved = await _store.SaveAsync(run, CurrentUserAccessor.Get(HttpContext).Username, request?.Replace ?? false, ct);
            }
            catch (DbUpdateException)
            {
                // ذخیره‌ی هم‌زمان همان روز (ایندکس یکتای RunDate): کاربر دوباره با تأیید جایگزینی ذخیره کند
                return needsConfirm;
            }
            if (saved == null) return needsConfirm;
            run.Saved = true;
            return Ok(new { ok = true, id = saved.Id, items = saved.Items.Count });
        }

        [HttpGet("runs/{id:guid}/excel")]
        public async Task<IActionResult> Excel(Guid id, CancellationToken ct)
        {
            var run = _runs.Get(id);
            if (run?.Rows == null || run.Status != RunStatuses.Succeeded) return NotFound(new { message = "نتیجه‌ی محاسبه پیدا نشد." });
            return await ExcelFile(run.Date, run.Rows, ct);
        }

        // ---------- HIFO بازه‌ای (هر روز جدا محاسبه و ذخیره، در پس‌زمینه) ----------

        [HttpPost("range")]
        public async Task<IActionResult> StartRange([FromBody] StartRangeRequest? request, [FromServices] IHifoRangeRunner ranges, CancellationToken ct)
        {
            if (request == null || !TryParseDay(request.From, out var from) || !TryParseDay(request.To, out var to))
                return BadRequest(new { message = "«از تاریخ» و «تا تاریخ» را درست وارد کنید." });

            var user = CurrentUserAccessor.Get(HttpContext);
            var (job, error, alreadyRunning) = await ranges.StartAsync(from, to, request.Recompute, user.Username, ct);
            if (error != null || job == null) return BadRequest(new { message = error ?? "شروع HIFO بازه‌ای ناموفق بود." });
            return Ok(RangeView(job, alreadyRunning));
        }

        [HttpGet("range/latest")]
        public IActionResult LatestRange([FromServices] IHifoRangeRunner ranges)
        {
            var job = ranges.Latest;
            return job == null ? NoContent() : Ok(RangeView(job, false));
        }

        [HttpGet("range/{id:guid}")]
        public IActionResult GetRange(Guid id, [FromServices] IHifoRangeRunner ranges)
        {
            var job = ranges.Get(id);
            if (job == null) return NotFound(new { message = "این HIFO بازه‌ای پیدا نشد یا منقضی شده." });
            return Ok(RangeView(job, false));
        }

        [HttpPost("range/{id:guid}/cancel")]
        public IActionResult CancelRange(Guid id, [FromServices] IHifoRangeRunner ranges)
        {
            var job = ranges.Cancel(id, CurrentUserAccessor.Get(HttpContext).Username);
            if (job == null) return NotFound(new { message = "این HIFO بازه‌ای پیدا نشد یا منقضی شده." });
            return Ok(RangeView(job, false));
        }

        private static bool TryParseDay(string? s, out DateOnly date)
            => DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

        private static object RangeView(PricingRangeJob job, bool alreadyRunning)
        {
            var v = job.View();
            return new
            {
                id = v.Id,
                from = v.From.ToString("yyyy-MM-dd"),
                to = v.To.ToString("yyyy-MM-dd"),
                recompute = v.Recompute,
                startedBy = v.StartedBy,
                startedAt = v.StartedAt,
                finishedAt = v.FinishedAt,
                state = v.State,
                alreadyRunning,
                total = v.Total,
                done = v.Done,
                current = v.Current?.ToString("yyyy-MM-dd"),
                dayDone = v.DayDone,
                dayTotal = v.DayTotal,
                dayMessage = v.DayMessage,
                cancelledBy = v.CancelledBy,
                days = v.Days.Select(d => new { date = d.Date.ToString("yyyy-MM-dd"), status = d.Status, message = d.Message, items = d.Items, hasWarnings = d.HasWarnings, savedRunId = d.SavedRunId })
            };
        }

        // ---------- اجراهای ذخیره‌شده ----------

        [HttpGet("saved")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Saved(CancellationToken ct)
        {
            var list = await _store.ListAsync(ct);
            return Ok(list.Select(s => new
            {
                s.Id,
                date = s.RunDate.ToString("yyyy-MM-dd"),
                s.PeriodTitle,
                s.FacilityTitle,
                s.SavedBy,
                s.SavedAt,
                s.RawCount,
                s.ProductCount,
                s.IncompleteCount
            }));
        }

        [HttpGet("saved/{id:int}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetSaved(int id, CancellationToken ct)
        {
            var found = await _store.GetAsync(id, ct);
            if (found == null) return NotFound(new { message = "اجرای ذخیره‌شده پیدا نشد." });
            var (run, rows) = found.Value;
            return Ok(new
            {
                id = run.Id,
                date = run.RunDate.ToString("yyyy-MM-dd"),
                periodTitle = run.PeriodTitle,
                facilityTitle = run.FacilityTitle,
                savedBy = run.SavedBy,
                savedAt = run.SavedAt,
                runWarnings = string.IsNullOrEmpty(run.RunWarnings) ? new List<string>() : run.RunWarnings.Split('\n').ToList(),
                rows = rows.Select(RowView)
            });
        }

        [HttpGet("saved/{id:int}/rows/{pfaId:int}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> GetSavedDetail(int id, int pfaId, CancellationToken ct)
        {
            var json = await _store.GetDetailJsonAsync(id, pfaId, ct);
            if (string.IsNullOrEmpty(json)) return NotFound(new { message = "ردیف پیدا نشد." });
            return Content(json, "application/json");
        }

        [HttpGet("saved/{id:int}/excel")]
        public async Task<IActionResult> SavedExcel(int id, CancellationToken ct)
        {
            var found = await _store.GetAsync(id, ct);
            if (found == null) return NotFound(new { message = "اجرای ذخیره‌شده پیدا نشد." });
            return await ExcelFile(found.Value.Run.RunDate, found.Value.Rows, ct);
        }

        private async Task<IActionResult> ExcelFile(DateOnly date, IReadOnlyList<HifoRowView> rows, CancellationToken ct)
        {
            var settings = await _settings.GetAsync(ct);
            var bytes = HifoExcel.Build(date, rows, settings.Currency);
            return File(bytes, ExcelExportService.ContentType, "hifo-" + TehranTime.ToJalali(date).Replace('/', '-') + ".xlsx");
        }

        private static object RowView(HifoRowView r) => new
        {
            r.PfaId,
            r.ProductId,
            r.Code,
            r.Title,
            r.Kind,
            r.Unit,
            r.LastPrice,
            r.AvgPrice,
            r.Last3Price,
            r.Last3Count,
            r.HifoPrice,
            r.HifoSource,
            r.IsProduct,
            r.Incomplete,
            r.Warnings
        };
    }
}
