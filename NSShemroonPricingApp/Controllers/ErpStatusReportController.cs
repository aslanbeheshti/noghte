using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    public class ErpStatusComputeRequest
    {
        /// <summary>month / range</summary>
        public string? Type { get; set; }
        /// <summary>yyyy-MM-dd</summary>
        public string? From { get; set; }
        public string? To { get; set; }
    }

    /// <summary>
    /// «گزارش وضعیت ERP» (پنل مرکزی ← گزارش‌ها): گزارش ذخیره‌شده‌ی هر دوره (ماه شمسی یا بازه)، محاسبه‌ی پس‌زمینه و اکسل.
    /// محاسبه و پیگیری: Admin و Finance؛ مشاهده و اکسل: Admin، Finance و Viewer (برای Viewer بدون مبالغ). ERP فقط خوانده می‌شود (GET).
    /// </summary>
    [ApiController]
    [Route("api/erp-status-report")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class ErpStatusReportController : ControllerBase
    {
        public const string InterruptedMessage = "محاسبه‌ی قبلی این دوره نیمه‌کاره ماند (سرور دوباره راه‌اندازی شد)؛ دوباره «محاسبه» را بزنید.";

        private readonly AppDbContext _db;
        private readonly IErpStatusReportRunService _runs;
        private readonly ISettingsService _settings;

        /// <summary>فقط آزمون: امروز تهران</summary>
        public Func<DateOnly> Today { get; set; } = TehranTime.Today;

        public ErpStatusReportController(AppDbContext db, IErpStatusReportRunService runs, ISettingsService settings)
        {
            _db = db;
            _runs = runs;
            _settings = settings;
        }

        private string? Role => CurrentUserAccessor.Get(HttpContext).Role;

        /// <summary>فهرست گزارش‌های ذخیره‌شده (بدون Payload) و امروز تهران.</summary>
        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            var rows = await _db.ErpStatusReports.AsNoTracking()
                .Select(r => new { r.Id, r.PeriodType, r.PeriodFrom, r.PeriodTo, r.Status, r.Error, r.ComputedAt, r.ComputedBy, HasPayload = r.Payload != null })
                .ToListAsync(ct);
            return Ok(new
            {
                today = ErpStatusReportComputer.Iso(Today()),
                canCompute = Roles.CanSeeMarkup(Role),
                reports = rows.OrderByDescending(r => r.PeriodFrom).ThenBy(r => r.PeriodType).Select(r =>
                {
                    var period = new ErpStatusPeriod(r.PeriodType, r.PeriodFrom, r.PeriodTo);
                    var status = EffectiveStatus(r.Status, period);
                    return new
                    {
                        id = r.Id, periodType = r.PeriodType, from = ErpStatusReportComputer.Iso(r.PeriodFrom), to = ErpStatusReportComputer.Iso(r.PeriodTo),
                        status, error = status == ErpStatusReportStatuses.Failed ? r.Error ?? InterruptedMessage : null,
                        computedAt = r.ComputedAt, computedBy = r.ComputedBy, hasPayload = r.HasPayload
                    };
                })
            });
        }

        /// <summary>وضعیت ردیف ذخیره‌شده: «در جریان» بدون کار زنده (سرور دوباره راه‌اندازی شد) = ناموفق.</summary>
        private string EffectiveStatus(string status, ErpStatusPeriod p)
            => status == ErpStatusReportStatuses.Running && _runs.Running(p) == null ? ErpStatusReportStatuses.Failed : status;

        /// <summary>
        /// گزارش ذخیره‌شده‌ی یک دوره (بدون تماس با ERP) با کاشی‌های مبنای Δ (دوره‌ی قبل) و محاسبه‌ی قبلی همین دوره.
        /// نبودِ گزارش → 404 با notComputed (و کار در جریان، اگر هست).
        /// </summary>
        [HttpGet("report")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Report([FromQuery] string? type, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            var (period, error) = ErpStatusReportStore.Resolve(type, from, to, Today());
            if (period == null) return BadRequest(new { message = error });
            var row = await _db.ErpStatusReports.AsNoTracking()
                .FirstOrDefaultAsync(r => r.PeriodType == period.Type && r.PeriodFrom == period.From && r.PeriodTo == period.To, ct);
            var running = _runs.Running(period);
            var payload = ErpStatusReportStore.Read(row?.Payload);
            var status = row == null ? null : EffectiveStatus(row.Status, period);
            var lastError = status == ErpStatusReportStatuses.Failed ? row!.Error ?? InterruptedMessage : null;
            if (payload == null)
                return NotFound(new
                {
                    message = "این دوره هنوز محاسبه نشده است" + (Roles.CanSeeMarkup(Role) ? "؛ «محاسبه» را بزنید." : "."),
                    notComputed = true, status, error = lastError, job = running == null ? null : JobDto(running)
                });

            var prev = await ErpStatusReportStore.PreviousAsync(_db, period, ct);
            var prevPayload = ErpStatusReportStore.Read(prev?.Payload);
            var prevRun = ErpStatusReportStore.Read(row!.PreviousPayload);
            return Ok(new
            {
                id = row.Id,
                status,
                error = lastError,
                computedAt = row.ComputedAt,
                computedBy = row.ComputedBy,
                payload = ErpStatusReportStore.ForRole(payload, Role),
                // کامل/ناقص بودن هر دو طرف Δ: ماه جاری (ناقص) با ماه کامل، یا مبنایی که هنگام محاسبه ناقص بوده
                compare = prevPayload == null ? null : new
                {
                    periodType = prev!.PeriodType, from = ErpStatusReportComputer.Iso(prev.PeriodFrom), to = ErpStatusReportComputer.Iso(prev.PeriodTo),
                    tiles = prevPayload.Tiles,
                    isCurrent = payload.IsCurrent, dataThrough = payload.DataThrough,
                    baseIsCurrent = prevPayload.IsCurrent, baseDataThrough = prevPayload.DataThrough
                },
                previousRun = prevRun == null ? null : new { computedAt = row.PreviousComputedAt, computedBy = prevRun.ComputedBy, tiles = prevRun.Tiles },
                job = running == null ? null : JobDto(running)
            });
        }

        /// <summary>شروع محاسبه‌ی پس‌زمینه (همان دوره در جریان → همان کار). Admin و Finance.</summary>
        [HttpPost("compute")]
        public IActionResult Compute([FromBody] ErpStatusComputeRequest request)
        {
            var (period, error) = ErpStatusReportStore.Resolve(request?.Type, request?.From, request?.To, Today());
            if (period == null) return BadRequest(new { message = error });
            try
            {
                var job = _runs.Start(period, CurrentUserAccessor.Get(HttpContext).Username);
                return Accepted(JobDto(job));
            }
            catch (PricingException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        [HttpGet("jobs/{id:guid}")]
        public IActionResult Job(Guid id)
        {
            var job = _runs.Get(id);
            return job == null ? NotFound(new { message = "این محاسبه پیدا نشد یا منقضی شده است." }) : Ok(JobDto(job));
        }

        /// <summary>اکسل همان گزارش ذخیره‌شده (برای Viewer بدون مبالغ).</summary>
        [HttpGet("excel")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Excel([FromQuery] string? type, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            var (period, error) = ErpStatusReportStore.Resolve(type, from, to, Today());
            if (period == null) return BadRequest(new { message = error });
            var row = await _db.ErpStatusReports.AsNoTracking()
                .FirstOrDefaultAsync(r => r.PeriodType == period.Type && r.PeriodFrom == period.From && r.PeriodTo == period.To, ct);
            var payload = ErpStatusReportStore.Read(row?.Payload);
            if (payload == null) return NotFound(new { message = "این دوره هنوز محاسبه نشده است." });
            var settings = await _settings.GetAsync(ct);
            var p = ErpStatusReportStore.ForRole(payload, Role);
            return File(ErpStatusReportExcel.Build(p, settings.Currency), ExcelExportService.ContentType, ErpStatusReportExcel.FileName(p));
        }

        internal static object JobDto(ErpStatusJob j) => new
        {
            id = j.Id,
            periodType = j.Period.Type,
            from = ErpStatusReportComputer.Iso(j.Period.From),
            to = ErpStatusReportComputer.Iso(j.Period.To),
            status = j.Status,
            message = j.Message,
            done = Volatile.Read(ref j.Done),
            total = Volatile.Read(ref j.Total),
            startedBy = j.StartedBy
        };
    }
}
