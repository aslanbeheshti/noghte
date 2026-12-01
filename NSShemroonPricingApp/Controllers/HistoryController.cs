using System.Globalization;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// سابقه‌ی قیمت‌های ذخیره‌شده (همه‌ی نقش‌ها، از جمله Viewer): جستجو بر اساس بازه‌ی تاریخ و متن + خروجی اکسل.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
    public class HistoryController : ControllerBase
    {
        private const int MaxRows = 3000;
        private const int MaxExcelRows = 100_000;

        private readonly AppDbContext _db;
        private readonly ISettingsService _settings;

        public HistoryController(AppDbContext db, ISettingsService settings)
        {
            _db = db;
            _settings = settings;
        }

        /// <summary>GET /api/History?from=yyyy-MM-dd&amp;to=yyyy-MM-dd&amp;q=متن&amp;kind=semi|final|raw</summary>
        [HttpGet]
        public async Task<IActionResult> Query([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? q, [FromQuery] string? kind, CancellationToken ct)
        {
            if (!TryRange(from, to, out var f, out var t, out var error)) return BadRequest(new { message = error });

            var query = BuildQuery(f, t, q, kind);
            var total = await query.CountAsync(ct);
            var rows = await query.Take(MaxRows).ToListAsync(ct);

            return Ok(new
            {
                total,
                truncated = total > MaxRows,
                rows = rows.Select(r => new
                {
                    r.ItemId,
                    date = r.Date.ToString("yyyy-MM-dd"),
                    r.Code,
                    r.Title,
                    r.Kind,
                    r.Unit,
                    r.LastPrice,
                    r.AvgPrice,
                    r.Source,
                    incomplete = r.IncompleteLast || r.IncompleteAvg,
                    // برای سرتیتر هشدار ردیف (rowWarn): کدام روش ناقص است
                    incompleteLast = r.IncompleteLast,
                    incompleteAvg = r.IncompleteAvg,
                    warnings = SplitWarnings(r.Warnings)
                })
            });
        }

        /// <summary>روزهایی که snapshot دارند (برای نمایش در UI).</summary>
        [HttpGet("snapshots")]
        public async Task<IActionResult> Snapshots([FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            if (!TryRange(from, to, out var f, out var t, out var error)) return BadRequest(new { message = error });
            var q = _db.PriceSnapshots.AsNoTracking();
            if (f != null) q = q.Where(s => s.PriceDate >= f);
            if (t != null) q = q.Where(s => s.PriceDate <= t);
            var list = await q.OrderByDescending(s => s.PriceDate)
                .Select(s => new
                {
                    s.Id,
                    s.PriceDate,
                    s.PeriodTitle,
                    s.FacilityTitle,
                    s.Source,
                    s.CreatedBy,
                    s.CreatedAt,
                    items = s.Items.Count
                })
                .ToListAsync(ct);
            return Ok(list.Select(s => new
            {
                s.Id,
                date = s.PriceDate.ToString("yyyy-MM-dd"),
                s.PeriodTitle,
                s.FacilityTitle,
                s.Source,
                s.CreatedBy,
                s.CreatedAt,
                s.items
            }));
        }

        /// <summary>درخت هزینه‌ی یک ردیف ذخیره‌شده.</summary>
        [HttpGet("items/{id:int}")]
        public async Task<IActionResult> Item(int id, CancellationToken ct)
        {
            var item = await (
                from i in _db.PriceSnapshotItems.AsNoTracking()
                join s in _db.PriceSnapshots on i.PriceSnapshotId equals s.Id
                where i.Id == id
                select new { i, s.PriceDate, s.PeriodTitle, s.FacilityTitle, s.Source }).FirstOrDefaultAsync(ct);
            if (item == null) return NotFound(new { message = "ردیف پیدا نشد." });

            JsonElement? detail = null;
            if (!string.IsNullOrEmpty(item.i.DetailJson))
            {
                try { detail = JsonDocument.Parse(item.i.DetailJson).RootElement.Clone(); }
                catch (JsonException) { }
            }

            return Ok(new
            {
                item.i.Id,
                date = item.PriceDate.ToString("yyyy-MM-dd"),
                item.PeriodTitle,
                item.FacilityTitle,
                item.Source,
                item.i.PfaId,
                item.i.Code,
                item.i.Title,
                item.i.Kind,
                item.i.Unit,
                item.i.LastPrice,
                item.i.AvgPrice,
                item.i.Waste,
                item.i.Overhead,
                item.i.Labor,
                item.i.IncompleteLast,
                item.i.IncompleteAvg,
                warnings = SplitWarnings(item.i.Warnings),
                detail
            });
        }

        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? q, [FromQuery] string? kind, CancellationToken ct)
        {
            if (!TryRange(from, to, out var f, out var t, out var error)) return BadRequest(new { message = error });

            var rows = await BuildQuery(f, t, q, kind).Take(MaxExcelRows).ToListAsync(ct);
            var settings = await _settings.GetAsync(ct);
            var bytes = ExcelExportService.BuildPrices("قیمت روزانه", rows.Select(r => new PriceExportRow
            {
                Date = r.Date,
                Code = r.Code,
                Title = r.Title,
                Kind = r.Kind,
                Unit = r.Unit,
                LastPrice = r.LastPrice,
                AvgPrice = r.AvgPrice,
                Incomplete = r.IncompleteLast || r.IncompleteAvg,
                Warnings = r.Warnings.Replace("\n", " | ")
            }), settings.Currency);

            return File(bytes, ExcelExportService.ContentType, "price-history.xlsx");
        }

        private sealed class HistoryRow
        {
            public int ItemId { get; set; }
            public DateOnly Date { get; set; }
            public string Code { get; set; } = string.Empty;
            public string Title { get; set; } = string.Empty;
            public string Kind { get; set; } = string.Empty;
            public string Unit { get; set; } = string.Empty;
            public decimal? LastPrice { get; set; }
            public decimal? AvgPrice { get; set; }
            public string Source { get; set; } = string.Empty;
            public bool IncompleteLast { get; set; }
            public bool IncompleteAvg { get; set; }
            public string Warnings { get; set; } = string.Empty;
        }

        private IQueryable<HistoryRow> BuildQuery(DateOnly? from, DateOnly? to, string? text, string? kind = null)
        {
            var q = from i in _db.PriceSnapshotItems.AsNoTracking()
                    join s in _db.PriceSnapshots.AsNoTracking() on i.PriceSnapshotId equals s.Id
                    select new { i, s };

            if (from != null) q = q.Where(x => x.s.PriceDate >= from);
            if (to != null) q = q.Where(x => x.s.PriceDate <= to);
            // فیلتر نوع: semi / final / raw (خالی یا all = همه)
            var k = (kind ?? "").Trim();
            if (k.Length > 0 && k != "all") q = q.Where(x => x.i.Kind == k);

            // ي/ك عربی و ی/ک فارسی یکسان جستجو شوند (هم در عبارت، هم در ستون‌ها؛ Replace به SQL ترجمه می‌شود)
            var term = (text ?? "").Trim().Replace("ي", "ی").Replace("ك", "ک");
            if (term.Length > 0)
            {
                q = q.Where(x => x.i.Title.Replace("ي", "ی").Replace("ك", "ک").Contains(term) ||
                                 x.i.Code.Replace("ي", "ی").Replace("ك", "ک").Contains(term));
            }

            return q
                .OrderByDescending(x => x.s.PriceDate)
                .ThenBy(x => x.i.Kind == "semi" ? 0 : x.i.Kind == "raw" ? 2 : 1)
                .ThenBy(x => x.i.Code)
                .Select(x => new HistoryRow
                {
                    ItemId = x.i.Id,
                    Date = x.s.PriceDate,
                    Code = x.i.Code,
                    Title = x.i.Title,
                    Kind = x.i.Kind,
                    Unit = x.i.Unit,
                    LastPrice = x.i.LastPrice,
                    AvgPrice = x.i.AvgPrice,
                    Source = x.s.Source,
                    IncompleteLast = x.i.IncompleteLast,
                    IncompleteAvg = x.i.IncompleteAvg,
                    Warnings = x.i.Warnings
                });
        }

        private static string[] SplitWarnings(string w)
            => string.IsNullOrEmpty(w) ? Array.Empty<string>() : w.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        private static bool TryRange(string? from, string? to, out DateOnly? f, out DateOnly? t, out string? error)
        {
            f = null; t = null; error = null;
            if (!string.IsNullOrWhiteSpace(from))
            {
                if (!DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) { error = "تاریخ «از» معتبر نیست."; return false; }
                f = d;
            }
            if (!string.IsNullOrWhiteSpace(to))
            {
                if (!DateOnly.TryParseExact(to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) { error = "تاریخ «تا» معتبر نیست."; return false; }
                t = d;
            }
            return true;
        }
    }
}
