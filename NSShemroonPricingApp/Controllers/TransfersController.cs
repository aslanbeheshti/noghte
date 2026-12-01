using System.Globalization;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    public class IssueTransfersRequest
    {
        public List<int>? Ids { get; set; }
        /// <summary>avg / last</summary>
        public string? Method { get; set; }
        /// <summary>
        /// اختیاری: «٪ افزایش» هر حواله — { [issuanceId]: { all?: pct, lines?: { [pfaId]: pct } } }.
        /// فقط از Admin و Finance پذیرفته می‌شود؛ برای انبار نادیده گرفته و پیش‌فرض تنظیمات اعمال می‌شود.
        /// </summary>
        public Dictionary<int, TransferMarkup>? Markups { get; set; }
        /// <summary>goods (پیش‌فرض) / staff_meal / center_consumption</summary>
        public string? Kind { get; set; }
        /// <summary>
        /// اختیاری: «قیمت دستی — فقط برای این فاکتور» — { [issuanceId]: { [pfaId]: بهای واحد پایه (ریال) } }.
        /// Admin، Finance و Warehouse؛ بیشتر از ۰ و حداکثر ۱۰^۱۲، وگرنه 400. پیش از صدور ذخیره نمی‌شود.
        /// </summary>
        public Dictionary<int, Dictionary<int, decimal>>? Prices { get; set; }
    }

    public class IssueAllTransfersRequest
    {
        /// <summary>yyyy-MM-dd</summary>
        public string? From { get; set; }
        public string? To { get; set; }
        public string? Method { get; set; }
        /// <summary>goods (پیش‌فرض) / staff_meal / center_consumption</summary>
        public string? Kind { get; set; }
    }

    /// <summary>
    /// «حواله‌های انتقال»: بررسی حواله‌های انتقال انبار مرکزی در ERP و صدور فاکتور شعبه از آن‌ها.
    /// Admin، Finance و Warehouse. از ERP فقط خوانده می‌شود.
    /// </summary>
    [ApiController]
    [Route("api/transfers")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse)]
    public class TransfersController : ControllerBase
    {
        /// <summary>سقف بازه (روز) برای جلوگیری از خواندن جزئیات تعداد زیادی حواله در یک درخواست</summary>
        internal const int MaxRangeDays = TransferInvoiceService.MaxRangeDays;

        private readonly ITransferInvoiceService _transfers;

        public TransfersController(ITransferInvoiceService transfers)
        {
            _transfers = transfers;
        }

        /// <summary>
        /// GET /api/transfers?from=&amp;to=&amp;method=&amp;branchId= — فهرست و پیش‌نمایش (فقط خواندن).
        /// branchId اختیاری: فقط حواله‌های همان شعبه، بدون انبار داخلی (فعلاً بدون استفاده در UI؛ «حواله‌های انتقال» فیلتر شعبه را سمت مرورگر اعمال می‌کند).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? method,
            [FromQuery] int? branchId, [FromQuery] string? kind, CancellationToken ct)
        {
            try
            {
                var (f, t) = Range(from, to);
                if (branchId is <= 0) throw new InvoiceException("شعبه معتبر نیست.");
                return Ok(await _transfers.ListAsync(Kind(kind), f, t, Method(method), branchId, ct));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>
        /// GET /api/transfers/excel?kind=&amp;from=&amp;to=&amp;method=&amp;branchId=&amp;dest=&amp;state=&amp;q= — «خروجی اکسل» همان تب
        /// (برگه‌های «حواله‌ها»، «ریز اقلام»، «مشخصات»). فقط خواندن: همان ListAsync، بدون نوشتن در ERP و بدون ساختن سند.
        /// branchId = فیلتر شعبه؛ dest = مقصد غیرشعبه (شناسه‌ی انبار ERP یا عنوان)؛ state = وضعیت حواله؛ q = جستجوی شماره حواله.
        /// ستون‌های «٪ افزایش» و «بهای واحد نهایی» فقط برای Admin و Finance (سمت سرور).
        /// </summary>
        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? method,
            [FromQuery] string? kind, [FromQuery] int? branchId, [FromQuery] string? dest, [FromQuery] string? state, [FromQuery] string? q,
            CancellationToken ct)
        {
            try
            {
                var (f, t) = Range(from, to);
                var k = Kind(kind);
                var filter = new TransferExportFilter
                {
                    BranchId = branchId,
                    Dest = string.IsNullOrWhiteSpace(dest) ? null : dest.Trim(),
                    State = string.IsNullOrWhiteSpace(state) ? null : state.Trim(),
                    Q = string.IsNullOrWhiteSpace(q) ? null : q.Trim()
                };
                if (filter.State != null && !TransferStates.IsValid(filter.State)) throw new InvoiceException("وضعیت حواله معتبر نیست.");
                if (filter.Q is { Length: > 100 }) throw new InvoiceException("عبارت جستجو طولانی است.");
                var export = await _transfers.ExportAsync(k, f, t, Method(method), filter, ct);
                var showMarkup = Roles.CanSeeMarkup(CurrentUserAccessor.Get(HttpContext).Role);
                var bytes = TransferExcel.Build(export, showMarkup);
                return File(bytes, NSShemroonPricingApp.Application.Services.ExcelExportService.ContentType, TransferExcel.FileName(k, f, t));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>POST /api/transfers/issue {ids, method, markups?} — صدور حواله‌های انتخاب‌شده.</summary>
        [HttpPost("issue")]
        public async Task<IActionResult> Issue([FromBody] IssueTransfersRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                var ids = request?.Ids ?? new List<int>();
                if (ids.Count > TransferInvoiceService.MaxIssueIds)
                    throw new InvoiceException("در هر درخواست حداکثر " + TransferInvoiceService.MaxIssueIds.ToString(CultureInfo.InvariantCulture) + " حواله را انتخاب کنید.");
                // درصد افزایش فقط از نقش‌هایی که آن را می‌بینند (Admin، Finance)
                var markups = Roles.CanSeeMarkup(user.Role) ? request?.Markups : null;
                var prices = request?.Prices is { Count: > 0 } p ? p : null;
                return Ok(prices == null
                    ? await _transfers.IssueAsync(Kind(request?.Kind), ids, Method(request?.Method), user.Username, markups, ct)
                    : await _transfers.IssueAsync(Kind(request?.Kind), ids, Method(request?.Method), user.Username, markups, prices, ct));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>
        /// POST /api/transfers/markup-summary/excel {ids, method, kind, markups?, prices?} — اکسل داخلی «قبل و بعد از ٪ افزایش» حواله‌های انتخاب‌شده،
        /// پیش از صدور (همان بدنه‌ی صدور). فقط Admin و Finance (بقیه 403)؛ فقط خواندن، بدون ساختن سند و بدون نوشتن در ERP.
        /// </summary>
        [HttpPost("markup-summary/excel")]
        [RoleAuthorize(Roles.Admin, Roles.Finance)]
        public async Task<IActionResult> MarkupSummaryExcel([FromBody] IssueTransfersRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            // دفاع دوم (همان قاعده‌ی RoleAuthorize): درصد و بهای پایه فقط برای نقش‌هایی که ٪ افزایش را می‌بینند
            if (!Roles.CanSeeMarkup(user.Role)) return StatusCode(403, new { message = "به این بخش دسترسی ندارید." });
            try
            {
                var ids = request?.Ids ?? new List<int>();
                if (ids.Count > TransferInvoiceService.MaxIssueIds)
                    throw new InvoiceException("در هر درخواست حداکثر " + TransferInvoiceService.MaxIssueIds.ToString(CultureInfo.InvariantCulture) + " حواله را انتخاب کنید.");
                var kind = Kind(request?.Kind);
                var prices = request?.Prices is { Count: > 0 } p ? p : null;
                var summary = await _transfers.MarkupSummaryAsync(kind, ids, Method(request?.Method), request?.Markups, prices, ct);
                return File(TransferMarkupSummaryBuilder.Excel(summary), NSShemroonPricingApp.Application.Services.ExcelExportService.ContentType,
                    TransferMarkupSummaryBuilder.FileName(kind));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>POST /api/transfers/issue-all {from, to, method} — صدور همه‌ی حواله‌های در انتظار بازه.</summary>
        [HttpPost("issue-all")]
        public async Task<IActionResult> IssueAll([FromBody] IssueAllTransfersRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            try
            {
                var (f, t) = Range(request?.From, request?.To);
                return Ok(await _transfers.IssueRangeAsync(Kind(request?.Kind), f, t, Method(request?.Method), user.Username, ct));
            }
            catch (InvoiceException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>نوع حواله‌ها: خالی = goods (صفحه‌ی «حواله انتقال و صدور فاکتور»)؛ staff_meal و center_consumption صفحه‌ی «غذای پرسنلی»</summary>
        private static string Kind(string? k)
        {
            var kind = string.IsNullOrWhiteSpace(k) ? InvoiceKinds.Goods : k.Trim();
            if (!InvoiceKinds.IsValid(kind)) throw new InvoiceException("نوع حواله معتبر نیست.");
            return kind;
        }

        private static string Method(string? m)
        {
            var method = (m ?? "").Trim();
            if (!InvoiceMethods.IsValid(method)) throw new InvoiceException("روش قیمت‌گذاری باید «آخرین قیمت خرید» یا «میانگین متحرک» باشد.");
            return method;
        }

        internal static (DateOnly From, DateOnly To) Range(string? from, string? to)
        {
            var f = InvoiceService.ParseDate(from, "تاریخ «از»");
            var t = InvoiceService.ParseDate(to, "تاریخ «تا»");
            if (t < f) throw new InvoiceException("تاریخ «تا» قبل از «از» است.");
            if (t.DayNumber - f.DayNumber + 1 > MaxRangeDays)
                throw new InvoiceException("بازه حداکثر " + MaxRangeDays.ToString(CultureInfo.InvariantCulture) + " روز باشد.");
            return (f, t);
        }

        private ObjectResult Error(InvoiceException ex) => StatusCode(ex.StatusCode, new { message = ex.Message });
    }
}
