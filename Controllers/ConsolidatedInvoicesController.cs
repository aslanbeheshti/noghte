using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// «فاکتور تجمیعی»: جمع فاکتورهای صادرشده‌ی یک شعبه و یک نوع در یک روز یا یک هفته‌ی شمسی، در یک سند جدا.
    /// نقش‌ها: Admin، Finance و Warehouse پیش‌نمایش/صدور/مشاهده/چاپ/اکسل؛ ابطال فقط Admin و Finance؛ Viewer دسترسی ندارد.
    /// بهای پایه و ٪ افزایش اقلام فقط برای Roles.CanSeeMarkup. فاکتورهای مبدأ و گزارش‌ها دست نمی‌خورند.
    /// </summary>
    [ApiController]
    [Route("api/consolidated-invoices")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
    public class ConsolidatedInvoicesController : ControllerBase
    {
        private const int MaxRows = 2000;

        private readonly IConsolidatedInvoiceService _service;
        private readonly ISettingsService _settings;

        public ConsolidatedInvoicesController(IConsolidatedInvoiceService service, ISettingsService settings)
        {
            _service = service;
            _settings = settings;
        }

        /// <summary>GET /api/consolidated-invoices/preview?branchId=&amp;kind=&amp;periodType=day|week&amp;date=yyyy-MM-dd</summary>
        [HttpGet("preview")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> Preview([FromQuery] int branchId, [FromQuery] string? kind, [FromQuery] string? periodType, [FromQuery] string? date, CancellationToken ct)
        {
            try
            {
                var p = await _service.PreviewAsync(branchId, kind, periodType, date, ct);
                return Ok(new
                {
                    p.BranchId,
                    p.BranchTitle,
                    p.Kind,
                    kindLabel = InvoiceKinds.Label(p.Kind),
                    p.PeriodType,
                    periodLabel = ConsolidatedPeriodTypes.Label(p.PeriodType),
                    from = Iso(p.From),
                    to = Iso(p.To),
                    freeCount = p.Invoices.Count(i => i.Selectable),
                    freeTotal = p.Invoices.Where(i => i.Selectable).Sum(i => i.Total),
                    invoices = p.Invoices.Select(i => new
                    {
                        i.Id, i.Number, sendDate = Iso(i.SendDate), i.Total, i.LineCount, i.Source, sourceLabel = InvoiceSources.Label(i.Source),
                        i.ErpReferenceNo, i.ConsolidatedId, i.ConsolidatedNumber, i.Selectable,
                        // افزودنی: همه‌ی تجمیعی‌های فعال این فاکتور (نوع‌های دیگر فقط برای اطلاع)
                        consolidations = i.Consolidations.Select(m => new { m.Id, m.Number, m.PeriodType, m.PeriodLabel })
                    })
                });
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>POST /api/consolidated-invoices — صدور. فاکتوری که در فاکتور تجمیعیِ فعال دیگری است → 409؛ چیزی برای تجمیع نیست → 400.</summary>
        [HttpPost]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> Create([FromBody] CreateConsolidatedInvoiceRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                var c = await _service.CreateAsync(request ?? new CreateConsolidatedInvoiceRequest(), user.Username, ct);
                return Ok(Detail(c, new List<string>(), Roles.CanSeeMarkup(user.Role)));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET /api/consolidated-invoices?from=&amp;to=&amp;branchId=&amp;status=&amp;kind= (هم‌پوشانی دوره با بازه)</summary>
        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> List([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, [FromQuery] string? status, [FromQuery] string? kind, CancellationToken ct)
        {
            var filter = new ConsolidatedInvoiceFilter { BranchId = branchId is > 0 ? branchId : null };
            if (!TryDate(from, out var f)) return BadRequest(new { message = "تاریخ «از» معتبر نیست." });
            if (!TryDate(to, out var t)) return BadRequest(new { message = "تاریخ «تا» معتبر نیست." });
            filter.From = f; filter.To = t;
            var s = (status ?? "").Trim();
            if (s.Length > 0)
            {
                if (s != InvoiceStatuses.Active && s != InvoiceStatuses.Cancelled) return BadRequest(new { message = "وضعیت معتبر نیست." });
                filter.Status = s;
            }
            var k = (kind ?? "").Trim();
            if (k.Length > 0)
            {
                if (k != InvoiceKinds.Goods && k != InvoiceKinds.StaffMeal) return BadRequest(new { message = "نوع فاکتور معتبر نیست." });
                filter.Kind = k;
            }

            var query = _service.Query(filter);
            var total = await query.CountAsync(ct);
            var rows = await query.Take(MaxRows).ToListAsync(ct);
            return Ok(new
            {
                total,
                truncated = total > MaxRows,
                rows = rows.Select(c => new
                {
                    c.Id, c.Number, issueDate = Iso(c.IssueDate), c.BranchId, c.BranchTitle, c.Kind, kindLabel = InvoiceKinds.Label(c.Kind),
                    c.PeriodType, periodLabel = ConsolidatedPeriodTypes.Label(c.PeriodType), periodFrom = Iso(c.PeriodFrom), periodTo = Iso(c.PeriodTo),
                    c.Total, c.InvoiceCount, c.Status, c.CreatedBy, c.CreatedAt, c.CancelledBy, c.CancelledAt, c.CancelReason
                })
            });
        }

        /// <summary>GET /api/consolidated-invoices/{id} — با هشدار فاکتورهای مبدأیی که بعد از صدور باطل شده‌اند.</summary>
        [HttpGet("{id:int}")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> Get(int id, CancellationToken ct)
        {
            var c = await _service.GetAsync(id, ct);
            if (c == null) return NotFound(new { message = "فاکتور تجمیعی پیدا نشد." });
            var cancelled = await _service.CancelledMembersAsync(id, ct);
            return Ok(Detail(c, cancelled, Roles.CanSeeMarkup(CurrentUserAccessor.Get(HttpContext).Role)));
        }

        /// <summary>GET /api/consolidated-invoices/{id}/excel — همان محتوای چاپ با فهرست فاکتورهای مبدأ (بدون ٪ افزایش).</summary>
        [HttpGet("{id:int}/excel")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
        public async Task<IActionResult> Excel(int id, CancellationToken ct)
        {
            var c = await _service.GetAsync(id, ct);
            if (c == null) return NotFound(new { message = "فاکتور تجمیعی پیدا نشد." });
            var cancelled = await _service.CancelledMembersAsync(id, ct);
            var settings = await _settings.GetAsync(ct);
            var bytes = ExcelExportService.BuildConsolidatedInvoiceSheet(c, cancelled, settings.Currency, settings.CompanyName);
            return File(bytes, ExcelExportService.ContentType, "consolidated-invoice-" + c.Number + ".xlsx");
        }

        /// <summary>POST /api/consolidated-invoices/{id}/cancel — ابطال (Admin، Finance)؛ فاکتورهای مبدأ آزاد می‌شوند. ابطال دوباره → 409.</summary>
        [HttpPost("{id:int}/cancel")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public async Task<IActionResult> Cancel(int id, [FromBody] CancelInvoiceRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                var c = await _service.CancelAsync(id, request?.Reason, user.Username, ct);
                var cancelled = await _service.CancelledMembersAsync(id, ct);
                return Ok(Detail(c, cancelled, Roles.CanSeeMarkup(user.Role)));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        private ObjectResult Error(InvoiceException ex) => StatusCode(ex.StatusCode, new { message = ex.Message });

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static bool TryDate(string? s, out DateOnly? d)
        {
            d = null;
            if (string.IsNullOrWhiteSpace(s)) return true;
            if (!DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v)) return false;
            d = v;
            return true;
        }

        /// <summary>جزئیات؛ showMarkup = Admin/Finance: baseUnitPrice و markupPct هر قلم (برای بقیه اصلاً در پاسخ نیستند).</summary>
        internal static object Detail(ConsolidatedInvoice c, IReadOnlyCollection<string> cancelledMembers, bool showMarkup)
        {
            var cancelled = new HashSet<string>(cancelledMembers);
            return new
            {
                c.Id,
                c.Number,
                issueDate = Iso(c.IssueDate),
                c.BranchId,
                c.BranchTitle,
                c.Kind,
                kindLabel = InvoiceKinds.Label(c.Kind),
                title = ExcelExportService.ConsolidatedTitle(c.Kind),
                c.PeriodType,
                periodLabel = ConsolidatedPeriodTypes.Label(c.PeriodType),
                periodFrom = Iso(c.PeriodFrom),
                periodTo = Iso(c.PeriodTo),
                c.Total,
                c.InvoiceCount,
                c.Status,
                c.CreatedBy,
                c.CreatedAt,
                c.CancelledBy,
                c.CancelledAt,
                c.CancelReason,
                warnings = c.Members.Where(m => cancelled.Contains(m.InvoiceNumber))
                    .OrderBy(m => m.SendDate).ThenBy(m => m.InvoiceNumber, StringComparer.Ordinal)
                    .Select(m => ConsolidatedInvoiceService.CancelledMemberWarning(m.InvoiceNumber)).ToList(),
                members = c.Members.OrderBy(m => m.SendDate).ThenBy(m => m.InvoiceNumber, StringComparer.Ordinal).Select(m => new
                {
                    m.InvoiceId, number = m.InvoiceNumber, sendDate = Iso(m.SendDate), total = m.InvoiceTotal, m.ErpReferenceNo,
                    cancelled = cancelled.Contains(m.InvoiceNumber)
                }),
                lines = c.Lines.OrderBy(l => l.RowNo).Select(l => showMarkup
                    ? (object)new { l.RowNo, l.PfaId, l.Code, l.Title, l.Kind, l.Unit, l.Qty, l.UnitPrice, l.LineTotal, l.BaseUnitPrice, l.MarkupPct }
                    : new { l.RowNo, l.PfaId, l.Code, l.Title, l.Kind, l.Unit, l.Qty, l.UnitPrice, l.LineTotal })
            };
        }
    }
}
