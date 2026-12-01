using System.Globalization;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Controllers
{
    public class CancelInvoiceRequest
    {
        public string? Reason { get; set; }
    }

    /// <summary>
    /// فاکتورهای ارسال به شعب. نقش‌ها: Warehouse صدور/چاپ/فهرست، Finance فهرست/چاپ/ابطال، Admin همه؛ Viewer دسترسی ندارد.
    /// </summary>
    [ApiController]
    [Route("api/invoices")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
    public class InvoicesController : ControllerBase
    {
        private const int MaxRows = 2000;
        private const int MaxExcelInvoices = 20_000;

        private readonly IInvoiceService _invoices;
        private readonly ISettingsService _settings;
        private readonly AppDbContext _db;

        private readonly IConsolidatedInvoiceService _consolidated;

        /// <param name="consolidated">«فاکتور تجمیعی» (برای نشان «تجمیع‌شده در …» فهرست)؛ نبودنش (تست‌های قدیمی) = سرویس روی همین db</param>
        public InvoicesController(IInvoiceService invoices, ISettingsService settings, AppDbContext db, IConsolidatedInvoiceService? consolidated = null)
        {
            _invoices = invoices;
            _settings = settings;
            _db = db;
            _consolidated = consolidated ?? new ConsolidatedInvoiceService(db);
        }

        /// <summary>POST /api/invoices — صدور فاکتور (Warehouse، Admin).</summary>
        [HttpPost]
        [RoleAuthorize(Roles.Admin, Roles.Warehouse)]
        public async Task<IActionResult> Create([FromBody] CreateInvoiceRequest request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                // «٪ افزایش» خالی = پیش‌فرض تنظیمات؛ انبار درصد نمی‌بیند و نمی‌تواند تعیین کند (پیش‌فرض اعمال می‌شود)
                var settings = await _settings.GetAsync(ct);
                InvoiceService.ApplyMarkupPolicy(request?.Lines, settings.DefaultMarkupPct, Roles.CanSeeMarkup(user.Role));
                var invoice = await _invoices.CreateAsync(request ?? new CreateInvoiceRequest(), user.Username, ct);
                return Ok(Detail(invoice, Roles.CanSeeMarkup(user.Role)));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET /api/invoices?from=&amp;to=&amp;branchId=&amp;status= (بازه‌ی تاریخ ارسال)</summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, [FromQuery] string? status, [FromQuery] string? kind, CancellationToken ct)
        {
            if (!TryFilter(from, to, branchId, status, kind, out var filter, out var error)) return BadRequest(new { message = error });

            var query = _invoices.Query(filter);
            var total = await query.CountAsync(ct);
            // جمع فاکتورهای فعال روی کل نتیجه‌ی فیلتر (نه فقط ردیف‌های نمایش‌داده‌شده)
            var activeSum = await query.Where(i => i.Status == InvoiceStatuses.Active).SumAsync(i => (decimal?)i.Total, ct) ?? 0m;
            var rows = await query.Take(MaxRows)
                .Select(i => new
                {
                    i.Id, i.Number, i.IssueDate, i.SendDate, i.BranchId, i.BranchTitle, i.Method, i.PriceDate,
                    i.Total, i.Status, i.CreatedBy, i.CreatedAt, i.CancelledBy, i.CancelledAt, i.CancelReason,
                    i.Source, i.Kind, i.ErpIssuanceId, i.ErpReferenceNo, i.PriceWarning, i.ErpStatusDrift,
                    lineCount = i.Lines.Count
                })
                .ToListAsync(ct);

            // افزودنی: «تجمیع‌شده در TJ-…» — همه‌ی فاکتورهای تجمیعیِ فعالی که فاکتور در آن است (روزانه/هفتگی/ماهانه؛ فاکتور خودش تغییر نمی‌کند)
            var consolidatedOf = await _consolidated.ActiveMembershipsAsync(rows.Select(i => i.Id).ToList(), ct);

            return Ok(new
            {
                total,
                truncated = total > MaxRows,
                sum = activeSum,
                rows = rows.Select(i => new
                {
                    i.Id,
                    i.Number,
                    issueDate = Iso(i.IssueDate),
                    sendDate = Iso(i.SendDate),
                    i.BranchId,
                    i.BranchTitle,
                    i.Method,
                    methodLabel = InvoiceMethods.Label(i.Method),
                    priceDate = Iso(i.PriceDate),
                    i.Total,
                    i.Status,
                    i.lineCount,
                    i.CreatedBy,
                    i.CreatedAt,
                    i.CancelledBy,
                    i.CancelledAt,
                    i.CancelReason,
                    i.Source,
                    sourceLabel = InvoiceSources.Label(i.Source),
                    i.Kind,
                    kindLabel = InvoiceKinds.Label(i.Kind),
                    i.ErpIssuanceId,
                    i.ErpReferenceNo,
                    i.PriceWarning,
                    i.ErpStatusDrift,
                    // کلاینت‌های قدیمی: اولین عضویت (روزانه، هفتگی، ماهانه)
                    consolidatedId = consolidatedOf.TryGetValue(i.Id, out var cj) ? cj[0].Id : (int?)null,
                    consolidatedNumber = consolidatedOf.TryGetValue(i.Id, out var cn) ? cn[0].Number : null,
                    consolidations = (consolidatedOf.TryGetValue(i.Id, out var all) ? all : new List<ConsolidatedMembership>())
                        .Select(m => new { m.Id, m.Number, m.PeriodType, m.PeriodLabel }).ToList()
                })
            });
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id, CancellationToken ct)
        {
            var invoice = await _invoices.GetAsync(id, ct);
            var role = CurrentUserAccessor.Get(HttpContext).Role;
            return invoice == null ? NotFound(new { message = "فاکتور پیدا نشد." }) : Ok(Detail(invoice, Roles.CanSeeMarkup(role)));
        }

        /// <summary>GET /api/invoices/{id}/excel — اکسل همان فاکتور برای شعبه (محتوای چاپ A5، بدون ٪ افزایش و مبنای قیمت).</summary>
        [HttpGet("{id:int}/excel")]
        public async Task<IActionResult> InvoiceExcel(int id, CancellationToken ct)
        {
            var invoice = await _invoices.GetAsync(id, ct);
            if (invoice == null) return NotFound(new { message = "فاکتور پیدا نشد." });
            var settings = await _settings.GetAsync(ct);
            var bytes = ExcelExportService.BuildInvoiceSheet(invoice, settings.Currency, settings.CompanyName);
            return File(bytes, ExcelExportService.ContentType, InvoiceFileName(invoice));
        }

        /// <summary>نام فایل اکسل یک سند: invoice-N (کالا)، staff-meal-invoice-SM-…، center-consumption-CC-…</summary>
        internal static string InvoiceFileName(Invoice invoice) => invoice.Kind switch
        {
            InvoiceKinds.StaffMeal => "staff-meal-invoice-",
            InvoiceKinds.CenterConsumption => "center-consumption-",
            _ => "invoice-"
        } + invoice.Number + ".xlsx";

        /// <summary>POST /api/invoices/{id}/cancel — ابطال (Finance، Admin). ابطال دوباره → 409.</summary>
        [HttpPost("{id:int}/cancel")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public async Task<IActionResult> Cancel(int id, [FromBody] CancelInvoiceRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                var invoice = await _invoices.CancelAsync(id, request?.Reason, user.Username, ct);
                return Ok(Detail(invoice, Roles.CanSeeMarkup(user.Role)));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET /api/invoices/excel — همان فیلترهای فهرست: برگه‌ی خلاصه + برگه‌ی اقلام.</summary>
        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, [FromQuery] string? status, [FromQuery] string? kind, CancellationToken ct)
        {
            if (!TryFilter(from, to, branchId, status, kind, out var filter, out var error)) return BadRequest(new { message = error });

            var invoices = await _invoices.Query(filter)
                .Include(i => i.Lines)
                .Take(MaxExcelInvoices)
                .ToListAsync(ct);
            var settings = await _settings.GetAsync(ct);
            // بهای پایه و ٪ افزایش فقط در اکسل Admin و Finance
            var showMarkup = Roles.CanSeeMarkup(CurrentUserAccessor.Get(HttpContext).Role);
            var bytes = ExcelExportService.BuildInvoices(invoices, settings.Currency, showMarkup);
            return File(bytes, ExcelExportService.ContentType, ExcelFileName(filter));
        }

        /// <summary>
        /// نام فایل اکسل فهرست: «اسناد صادرشده»ی غذای پرسنلی (فقط staff_meal / center_consumption) →
        /// staff-meal-documents-[from]-[to].xlsx (یا center-consumption-documents-… وقتی فقط مصرف مرکز)؛ بقیه branch-invoices.xlsx.
        /// </summary>
        internal static string ExcelFileName(InvoiceFilter filter)
        {
            var kinds = (filter.Kind ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (kinds.Length == 0 || kinds.Contains(InvoiceKinds.Goods)) return "branch-invoices.xlsx";
            var name = kinds.All(k => k == InvoiceKinds.CenterConsumption) ? "center-consumption-documents" : "staff-meal-documents";
            if (filter.From is DateOnly f) name += "-" + Iso(f);
            if (filter.To is DateOnly t) name += "-" + Iso(t);
            return name + ".xlsx";
        }

        /// <summary>
        /// GET /api/invoices/price-dates?sendDate= — روزهایی که snapshot قیمت دارند، به‌اضافه‌ی پیش‌فرض:
        /// آخرین snapshot در همان روز ارسال یا قبل از آن.
        /// </summary>
        [HttpGet("price-dates")]
        [RoleAuthorize(Roles.Admin, Roles.Warehouse)]
        public async Task<IActionResult> PriceDates([FromQuery] string? sendDate, CancellationToken ct)
        {
            DateOnly? send = null;
            if (!string.IsNullOrWhiteSpace(sendDate))
            {
                if (!DateOnly.TryParseExact(sendDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return BadRequest(new { message = "تاریخ ارسال معتبر نیست." });
                send = d;
            }

            var list = await _db.PriceSnapshots.AsNoTracking()
                .OrderByDescending(s => s.PriceDate)
                .Take(400)
                .Select(s => new { s.Id, s.PriceDate, s.Source, items = s.Items.Count })
                .ToListAsync(ct);

            var def = send == null ? list.FirstOrDefault() : list.FirstOrDefault(s => s.PriceDate <= send);
            return Ok(new
            {
                defaultDate = def == null ? null : Iso(def.PriceDate),
                dates = list.Select(s => new { s.Id, date = Iso(s.PriceDate), s.Source, s.items })
            });
        }

        /// <summary>
        /// GET /api/invoices/picker?sendDate=&amp;priceDate=&amp;method= — موجودی انبار مرکزی در تاریخ ارسال (onHandQty &gt; 0)
        /// با قیمت snapshot روز مبنا به روش انتخابی. کالای بدون قیمت نمایش داده می‌شود ولی قابل انتخاب نیست.
        /// </summary>
        [HttpGet("picker")]
        [RoleAuthorize(Roles.Admin, Roles.Warehouse)]
        public async Task<IActionResult> Picker([FromQuery] string? sendDate, [FromQuery] string? priceDate, [FromQuery] string? method, CancellationToken ct)
        {
            try
            {
                var send = InvoiceService.ParseDate(sendDate, "تاریخ ارسال");
                var price = InvoiceService.ParseDate(priceDate, "روز مبنای قیمت");
                var result = await _invoices.PickerAsync(send, price, (method ?? "").Trim(), ct);
                return Ok(result);
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }


        private ObjectResult Error(InvoiceException ex) => StatusCode(ex.StatusCode, new { message = ex.Message });

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>
        /// جزئیات فاکتور. showMarkup = نقش Admin یا Finance: هر قلم baseUnitPrice و markupPct هم دارد؛
        /// برای بقیه این دو فیلد اصلاً در پاسخ نیستند (unitPrice همان بهای نهایی است).
        /// </summary>
        internal static object Detail(Invoice i, bool showMarkup = false) => new
        {
            i.Id,
            i.Number,
            issueDate = Iso(i.IssueDate),
            sendDate = Iso(i.SendDate),
            i.BranchId,
            i.BranchTitle,
            i.PriceSnapshotId,
            priceDate = Iso(i.PriceDate),
            i.Method,
            methodLabel = InvoiceMethods.Label(i.Method),
            i.Note,
            i.Total,
            i.Status,
            i.CreatedBy,
            i.CreatedAt,
            i.CancelledBy,
            i.CancelledAt,
            i.CancelReason,
            i.Source,
            sourceLabel = InvoiceSources.Label(i.Source),
            i.Kind,
            kindLabel = InvoiceKinds.Label(i.Kind),
            kindTitle = InvoiceKinds.Title(i.Kind),
            i.ErpIssuanceId,
            i.ErpReferenceNo,
            i.PriceWarning,
            i.ErpStatusDrift,
            lines = i.Lines.OrderBy(l => l.RowNo).Select(l => showMarkup
                ? (object)new
                {
                    l.RowNo, l.PfaId, l.Code, l.Title, l.Kind, l.Unit, l.Qty, l.UnitPrice, l.LineTotal, l.Incomplete, l.StockAtIssue,
                    l.BaseUnitPrice, l.MarkupPct, l.PriceSource, manualPrice = InvoicePriceSources.IsManual(l.PriceSource)
                }
                : new
                {
                    l.RowNo, l.PfaId, l.Code, l.Title, l.Kind, l.Unit, l.Qty, l.UnitPrice, l.LineTotal, l.Incomplete, l.StockAtIssue,
                    l.PriceSource, manualPrice = InvoicePriceSources.IsManual(l.PriceSource)
                })
        };

        private static bool TryFilter(string? from, string? to, int? branchId, string? status, string? kind, out InvoiceFilter filter, out string? error)
        {
            filter = new InvoiceFilter { BranchId = branchId is > 0 ? branchId : null };
            error = null;
            if (!string.IsNullOrWhiteSpace(from))
            {
                if (!DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)) { error = "تاریخ «از» معتبر نیست."; return false; }
                filter.From = f;
            }
            if (!string.IsNullOrWhiteSpace(to))
            {
                if (!DateOnly.TryParseExact(to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) { error = "تاریخ «تا» معتبر نیست."; return false; }
                filter.To = t;
            }
            var s = (status ?? "").Trim();
            if (s.Length > 0)
            {
                if (s != InvoiceStatuses.Active && s != InvoiceStatuses.Cancelled) { error = "وضعیت معتبر نیست."; return false; }
                filter.Status = s;
            }
            var k = (kind ?? "").Trim();
            if (k.Length > 0)
            {
                if (k.Split(',', StringSplitOptions.TrimEntries).Any(x => !InvoiceKinds.IsValid(x))) { error = "نوع فاکتور معتبر نیست."; return false; }
                filter.Kind = k;
            }
            return true;
        }
    }
}
