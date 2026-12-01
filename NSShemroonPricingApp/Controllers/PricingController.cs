using System.Globalization;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    public class StartRunRequest
    {
        /// <summary>تاریخ مبنا (میلادیِ تقویم تهران) yyyy-MM-dd</summary>
        public string Date { get; set; } = string.Empty;
    }

    public class SaveRunRequest
    {
        /// <summary>اگر برای این روز قبلاً snapshot ذخیره شده، فقط با true جایگزین می‌شود (تأیید کاربر).</summary>
        public bool Replace { get; set; }
    }

    public class StartRangeRequest
    {
        /// <summary>از تاریخ (میلادیِ تقویم تهران) yyyy-MM-dd</summary>
        public string From { get; set; } = string.Empty;
        /// <summary>تا تاریخ (میلادیِ تقویم تهران) yyyy-MM-dd</summary>
        public string To { get; set; } = string.Empty;
        /// <summary>روزهای ذخیره‌شده هم دوباره محاسبه و جایگزین شوند.</summary>
        public bool Recompute { get; set; }
    }

    /// <summary>
    /// قیمت‌گذاری روز: اجرای پس‌زمینه با پیگیری پیشرفت، ذخیره‌ی snapshot و خروجی اکسل. Admin و Finance.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class PricingController : ControllerBase
    {
        private readonly IPricingRunService _runs;
        private readonly ISnapshotService _snapshots;
        private readonly ISettingsService _settings;

        public PricingController(IPricingRunService runs, ISnapshotService snapshots, ISettingsService settings)
        {
            _runs = runs;
            _snapshots = snapshots;
            _settings = settings;
        }

        [HttpPost("runs")]
        public IActionResult Start([FromBody] StartRunRequest request)
        {
            if (!DateOnly.TryParseExact((request.Date ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return BadRequest(new { message = "تاریخ مبنا معتبر نیست." });
            if (date > TehranTime.Today())
                return BadRequest(new { message = "تاریخ مبنا نمی‌تواند بعد از امروز باشد." });

            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                var run = _runs.Start(date, user.Username);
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

            var result = run.Status == RunStatuses.Succeeded ? run.Result : null;
            return Ok(new
            {
                id = run.Id,
                date = run.Date.ToString("yyyy-MM-dd"),
                status = run.Status,
                message = run.Message,
                done = Volatile.Read(ref run.Done),
                total = Volatile.Read(ref run.Total),
                saved = run.Saved,
                snapshotExists = result != null && await _snapshots.ExistsAsync(run.Date, ct),
                period = result?.Period == null ? null : new
                {
                    id = result.Period.Id,
                    title = result.Period.Title,
                    startDay = result.Period.StartDay?.ToString("yyyy-MM-dd"),
                    endDay = result.Period.EndDay?.ToString("yyyy-MM-dd")
                },
                facilityTitle = run.Meta?.FacilityTitle,
                runWarnings = result?.RunWarnings,
                rows = result?.Rows.Select(r => new
                {
                    r.PfaId,
                    r.ProductId,
                    r.Code,
                    r.Title,
                    r.Kind,
                    r.Unit,
                    r.LastPrice,
                    r.AvgPrice,
                    r.Waste,
                    r.Overhead,
                    r.Labor,
                    r.IncompleteLast,
                    r.IncompleteAvg,
                    r.Warnings
                })
            });
        }

        /// <summary>درخت هزینه‌ی یک ردیف (جدا، تا پاسخ وضعیت سبک بماند).</summary>
        [HttpGet("runs/{id:guid}/rows/{pfaId:int}")]
        public IActionResult GetDetail(Guid id, int pfaId)
        {
            var row = _runs.Get(id)?.Result?.Rows.FirstOrDefault(r => r.PfaId == pfaId);
            if (row == null) return NotFound(new { message = "ردیف پیدا نشد." });
            return Ok(row.Detail);
        }

        [HttpPost("runs/{id:guid}/save")]
        public async Task<IActionResult> Save(Guid id, [FromBody] SaveRunRequest? request, CancellationToken ct)
        {
            var run = _runs.Get(id);
            if (run?.Result == null || run.Meta == null || run.Status != RunStatuses.Succeeded)
                return NotFound(new { message = "نتیجه‌ی محاسبه پیدا نشد؛ دوباره محاسبه کنید." });

            if (!(request?.Replace ?? false) && await _snapshots.ExistsAsync(run.Date, ct))
            {
                return Conflict(new
                {
                    needsConfirm = true,
                    message = "برای این روز قبلاً قیمت ذخیره شده. جایگزین شود؟"
                });
            }

            var user = CurrentUserAccessor.Get(HttpContext);
            var meta = new SnapshotMeta
            {
                Source = SnapshotSources.Manual,
                CreatedBy = user.Username,
                FacilityId = run.Meta.FacilityId,
                FacilityTitle = run.Meta.FacilityTitle,
                MultiVariantRule = run.Meta.MultiVariantRule
            };
            var snapshot = await _snapshots.SaveAsync(run.Result, meta, ct);
            run.Saved = true;
            return Ok(new { ok = true, snapshotId = snapshot.Id, items = snapshot.Items.Count });
        }

        // ---------- قیمت‌گذاری بازه‌ای (روز به روز، در پس‌زمینه) ----------

        [HttpPost("range")]
        public async Task<IActionResult> StartRange([FromBody] StartRangeRequest? request, [FromServices] IPricingRangeRunner ranges, CancellationToken ct)
        {
            if (request == null || !TryParseDay(request.From, out var from) || !TryParseDay(request.To, out var to))
                return BadRequest(new { message = "«از تاریخ» و «تا تاریخ» را درست وارد کنید." });

            var user = CurrentUserAccessor.Get(HttpContext);
            var (job, error, alreadyRunning) = await ranges.StartAsync(from, to, request.Recompute, user.Username, ct);
            if (error != null || job == null) return BadRequest(new { message = error ?? "شروع قیمت‌گذاری بازه‌ای ناموفق بود." });
            return Ok(RangeView(job, alreadyRunning));
        }

        [HttpGet("range/latest")]
        public IActionResult LatestRange([FromServices] IPricingRangeRunner ranges)
        {
            var job = ranges.Latest;
            return job == null ? NoContent() : Ok(RangeView(job, false));
        }

        [HttpGet("range/{id:guid}")]
        public IActionResult GetRange(Guid id, [FromServices] IPricingRangeRunner ranges)
        {
            var job = ranges.Get(id);
            if (job == null) return NotFound(new { message = "این قیمت‌گذاری بازه‌ای پیدا نشد یا منقضی شده." });
            return Ok(RangeView(job, false));
        }

        [HttpPost("range/{id:guid}/cancel")]
        public IActionResult CancelRange(Guid id, [FromServices] IPricingRangeRunner ranges)
        {
            var job = ranges.Cancel(id, CurrentUserAccessor.Get(HttpContext).Username);
            if (job == null) return NotFound(new { message = "این قیمت‌گذاری بازه‌ای پیدا نشد یا منقضی شده." });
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
                days = v.Days.Select(d => new { date = d.Date.ToString("yyyy-MM-dd"), status = d.Status, message = d.Message, items = d.Items, hasWarnings = d.HasWarnings })
            };
        }

        [HttpGet("runs/{id:guid}/excel")]
        public async Task<IActionResult> Excel(Guid id, CancellationToken ct)
        {
            var run = _runs.Get(id);
            if (run?.Result == null) return NotFound(new { message = "نتیجه‌ی محاسبه پیدا نشد." });

            var settings = await _settings.GetAsync(ct);
            var bytes = ExcelExportService.BuildPrices("قیمت‌ها", run.Result.Rows.Select(r => new PriceExportRow
            {
                Date = run.Date,
                Code = r.Code,
                Title = r.Title,
                Kind = r.Kind,
                Unit = r.Unit,
                LastPrice = r.LastPrice,
                AvgPrice = r.AvgPrice,
                Incomplete = r.IncompleteLast || r.IncompleteAvg,
                Warnings = string.Join(" | ", r.Warnings)
            }), settings.Currency);

            var fileName = "prices-" + TehranTime.ToJalali(run.Date).Replace('/', '-') + ".xlsx";
            return File(bytes, ExcelExportService.ContentType, fileName);
        }
    }
}
