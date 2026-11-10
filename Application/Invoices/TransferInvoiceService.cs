using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Invoices
{
    /// <summary>وضعیت یک حواله‌ی انتقال در صفحه‌ی «حواله‌های انتقال».</summary>
    public static class TransferStates
    {
        /// <summary>«در انتظار»: تأییدشده، به شعبه‌ی فعال، قابل صدور</summary>
        public const string Pending = "pending";
        /// <summary>«مسدود»: قلمی قیمت/تبدیل واحد ندارد، snapshot نیست، تاریخ نامعتبر، …</summary>
        public const string Blocked = "blocked";
        /// <summary>«صادرشده»: فاکتور فعال دارد</summary>
        public const string Issued = "issued";
        /// <summary>«انبار داخلی — بدون فاکتور»: مقصد شعبه نیست</summary>
        public const string Internal = "internal";
        /// <summary>«باطل‌شده»: فاکتورش باطل شده؛ شبانه هرگز دوباره صادر نمی‌کند، فقط کاربر با انتخاب صریح</summary>
        public const string Cancelled = "cancelled";

        public static bool IsValid(string? s) => s is Pending or Blocked or Issued or Internal or Cancelled;

        /// <summary>برچسب وضعیت، همان صفحه (برآورد مصرف مرکزِ صادرشده = «ثبت‌شده»)</summary>
        public static string Label(string? s, string? kind = null) => s switch
        {
            Pending => "در انتظار",
            Blocked => "مسدود",
            Issued => kind == InvoiceKinds.CenterConsumption ? "ثبت‌شده" : "صادرشده",
            Internal => "داخلی",
            Cancelled => "باطل‌شده",
            _ => s ?? string.Empty
        };
    }

    public class TransferLinePreview
    {
        public int RowNo { get; set; }
        public int PfaId { get; set; }
        /// <summary>کد کالا (snapshot، وگرنه کالای ERP)</summary>
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>جمع مقدار سطرهای ERP همین کالا (null وقتی واحدهای سطرها فرق دارند؛ متن در ErpUnit)</summary>
        public decimal? ErpQty { get; set; }
        public string ErpUnit { get; set; } = string.Empty;
        /// <summary>مقدار به واحد پایه‌ی کالا (واحد قیمت)، گرد‌شده مثل فاکتور</summary>
        public decimal? Qty { get; set; }
        public string Unit { get; set; } = string.Empty;
        public decimal? UnitPrice { get; set; }
        public decimal? LineTotal { get; set; }
        public bool Incomplete { get; set; }
        public string? Reason { get; set; }
        /// <summary>منبع بهای واحد: snapshot / manual_item / manual_line؛ null = قیمت ندارد</summary>
        public string? PriceSource { get; set; }
        /// <summary>تنها مشکل این قلم نبودِ قیمت است (با «افزودن قیمت» رفع می‌شود)</summary>
        public bool PriceMissing { get; set; }
        /// <summary>در snapshot روز قیمت هست (کد/عنوان/واحد از snapshot)</summary>
        public bool InSnapshot { get; set; }
    }

    public class TransferRow
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        /// <summary>روز تهرانِ حواله (yyyy-MM-dd)؛ null = تاریخ ERP نامعتبر</summary>
        public string? Date { get; set; }
        public int? DestinationFacilityId { get; set; }
        public string DestinationTitle { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public string? BranchTitle { get; set; }
        public string State { get; set; } = TransferStates.Pending;
        /// <summary>
        /// نوع حواله = نوع فاکتور (InvoiceKinds): goods = از انبار مرکزی، staff_meal = از «انبار غذای پرسنلی».
        /// برای صادرشده‌ها نوع خود فاکتور.
        /// </summary>
        public string Type { get; set; } = InvoiceKinds.Goods;
        /// <summary>انبار مبدأ حواله در ERP</summary>
        public int SourceFacilityId { get; set; }
        public int Status { get; set; }
        public string StatusName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int LineCount { get; set; }
        /// <summary>جمع پیش‌نمایش (ریال) به روش انتخابی؛ برای صادرشده‌ها جمع فاکتور</summary>
        public decimal? Total { get; set; }
        public string? PriceDate { get; set; }
        public string? PriceWarning { get; set; }
        public bool Incomplete { get; set; }
        public List<string> Reasons { get; set; } = new();
        /// <summary>هشدارهای غیرمسدودکننده (مثلاً سطر با مقدار ≤ ۰ که نادیده گرفته شد)</summary>
        public List<string> Warnings { get; set; } = new();
        public List<TransferLinePreview> Lines { get; set; } = new();
        /// <summary>مسدود فقط به خاطر قلم‌های بدون قیمت: با قیمت دستی همه‌ی آن قلم‌ها قابل صدور می‌شود</summary>
        public bool PriceMissingOnly { get; set; }
        public int? InvoiceId { get; set; }
        public string? InvoiceNumber { get; set; }
        /// <summary>شماره‌ی آخرین فاکتور باطل‌شده‌ی این حواله (اگر فاکتور فعال ندارد)</summary>
        public string? CancelledInvoiceNumber { get; set; }
        public string? ErpStatusDrift { get; set; }

        /// <summary>فاکتور آماده‌ی صدور (در انتظار / باطل‌شده‌ی قابل صدور؛ به کلاینت فرستاده نمی‌شود)</summary>
        internal TransferInvoiceDraft? Draft { get; set; }
    }

    public class TransferListResult
    {
        /// <summary>goods / staff_meal / center_consumption</summary>
        public string Kind { get; set; } = InvoiceKinds.Goods;
        /// <summary>انبار مبدأ حواله‌ها (انبار مرکزی برای کالا؛ «انبار غذای پرسنلی» برای دو نوع دیگر)</summary>
        public string FacilityTitle { get; set; } = string.Empty;
        /// <summary>هدف حواله‌های فهرست (۷ «انتقال»، یا «هدف حواله‌ی ملزومات مصرفی»)</summary>
        public string PurposeTitle { get; set; } = string.Empty;
        /// <summary>غیر null = این نوع در تنظیمات خاموش است (فهرست خالی، متن فارسی دلیل)</summary>
        public string? Disabled { get; set; }
        public string Method { get; set; } = InvoiceMethods.Avg;
        public string? From { get; set; }
        public string? To { get; set; }
        public int Pending { get; set; }
        public int Blocked { get; set; }
        public int Issued { get; set; }
        public int Internal { get; set; }
        public int Cancelled { get; set; }
        /// <summary>جمع پیش‌نمایش حواله‌های در انتظار (ریال)</summary>
        public decimal PendingTotal { get; set; }
        public List<TransferRow> Rows { get; set; } = new();
    }

    /// <summary>
    /// «٪ افزایش» اقلام یک حواله هنگام صدور: درصد خود قلم (Lines[pfaId]) بر «اعمال به همه» (All) اولویت دارد؛
    /// نبودِ هر دو = «درصد افزایش پیش‌فرض» تنظیمات. مقدارها ۰ تا ۱۰۰۰.
    /// </summary>
    public class TransferMarkup
    {
        public decimal? All { get; set; }
        public Dictionary<int, decimal>? Lines { get; set; }
    }

    public class TransferIssueResult
    {
        public List<IssuedTransfer> Issued { get; set; } = new();
        public List<SkippedTransfer> Skipped { get; set; } = new();
    }

    public class IssuedTransfer
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public int InvoiceId { get; set; }
        public string Number { get; set; } = string.Empty;
        public string BranchTitle { get; set; } = string.Empty;
        public decimal Total { get; set; }
    }

    public class SkippedTransfer
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    public interface ITransferInvoiceService
    {
        /// <summary>
        /// حواله‌های انتقال انبار مرکزی (فاکتور «کالا») در بازه‌ی روز تهران، با وضعیت و پیش‌نمایش قیمت به روش انتخابی. فقط خواندن از ERP.
        /// branchId (اختیاری): فقط حواله‌های همان شعبه (انبار داخلی نمایش داده نمی‌شود؛ صادرشده‌ها با شعبه‌ی فاکتور).
        /// </summary>
        Task<TransferListResult> ListAsync(DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default);

        /// <summary>
        /// همان فهرست برای یک نوع: goods (انبار مرکزی → شعب)، staff_meal («انبار غذای پرسنلی» → شعب، هدف انتقال)،
        /// center_consumption («انبار غذای پرسنلی»، هدف «ملزومات مصرفی»؛ بدون شعبه). نوع خاموش = فهرست خالی با Disabled.
        /// </summary>
        Task<TransferListResult> ListAsync(string kind, DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <summary>صدور فاکتور برای حواله‌های انتخاب‌شده (در انتظار و باطل‌شده؛ بقیه با دلیل رد می‌شوند). حداکثر MaxIssueIds. درصد افزایش = پیش‌فرض.</summary>
        Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy, CancellationToken ct = default);

        /// <summary>
        /// همان صدور، با «٪ افزایش» هر حواله (کلید: شناسه‌ی حواله). حواله یا قلمی که درصد ندارد پیش‌فرض تنظیمات را می‌گیرد.
        /// درصد خارج از ۰ تا ۱۰۰۰ → 400 پیش از صدور هر فاکتور.
        /// </summary>
        Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, CancellationToken ct = default);

        /// <summary>صدور برای یک نوع (برآورد مصرف مرکز: «ثبت برآورد»، بدون ٪ افزایش).</summary>
        Task<TransferIssueResult> IssueAsync(string kind, IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, CancellationToken ct = default) => throw new NotSupportedException();

        /// <summary>
        /// همان صدور، با «قیمت دستی — فقط برای این فاکتور» هر قلم: { [issuanceId]: { [pfaId]: بهای واحد پایه (ریال) } }.
        /// بر قیمت دستی کالا و snapshot مقدم است؛ حواله‌ای که فقط به خاطر قیمت مسدود بود با پوشش همه‌ی قلم‌های بدون قیمت صادر می‌شود.
        /// قیمت ≤ ۰ یا بیشتر از ۱۰^۱۲ → 400 پیش از صدور هر فاکتور.
        /// </summary>
        Task<TransferIssueResult> IssueAsync(string kind, IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, IReadOnlyDictionary<int, Dictionary<int, decimal>>? prices,
            CancellationToken ct = default) => throw new NotSupportedException();

        /// <summary>
        /// «فهرست قبل و بعد از ٪ افزایش» حواله‌های انتخاب‌شده، پیش از صدور (همان درصدها و قیمت‌های دستی درخواست صدور، همان فرمول).
        /// فقط خواندن از ERP؛ هیچ سندی ساخته نمی‌شود. برآورد مصرف مرکز ٪ افزایش ندارد → 400. نقش را کنترلر بررسی می‌کند (فقط Admin و Finance).
        /// </summary>
        Task<TransferMarkupSummary> MarkupSummaryAsync(string kind, IReadOnlyCollection<int> issuanceIds, string method,
            IReadOnlyDictionary<int, TransferMarkup>? markups, IReadOnlyDictionary<int, Dictionary<int, decimal>>? prices,
            CancellationToken ct = default) => throw new NotSupportedException();

        /// <summary>«صدور همه»: همه‌ی حواله‌های در انتظار بازه (باطل‌شده‌ها فقط با انتخاب صریح).</summary>
        Task<TransferIssueResult> IssueRangeAsync(DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct = default);

        /// <summary>«صدور همه» برای یک نوع.</summary>
        Task<TransferIssueResult> IssueRangeAsync(string kind, DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <summary>
        /// مرحله‌ی شبانه: حواله‌های در انتظارِ از «صدور خودکار از تاریخ» تا دیروز (حداکثر MaxRangeDays روز آخر) با کاربر system،
        /// برای هر نوعِ روشن (کالا، غذای پرسنلی، برآورد مصرف مرکز)؛
        /// باطل‌شده‌ها هرگز، مسدودها رد و گزارش می‌شوند و در انتظار می‌مانند.
        /// </summary>
        Task<TransferIssueResult> RunNightlyAsync(DateOnly today, DateOnly autoIssueFrom, string method, CancellationToken ct = default);

        /// <summary>
        /// داده‌ی «خروجی اکسل» یک تب حواله‌ها: همان ListAsync (فقط خواندن از ERP؛ هیچ سندی ساخته نمی‌شود) با فیلترهای صفحه
        /// (شعبه / مقصد داخلی، وضعیت، جستجوی شماره حواله) و اقلام اسناد صادرشده از دیتابیس.
        /// </summary>
        Task<TransferExport> ExportAsync(string kind, DateOnly from, DateOnly to, string method, TransferExportFilter? filter, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    /// <summary>فیلترهای سمت مرورگرِ تب حواله‌ها، برای اینکه اکسل دقیقاً همان ردیف‌های دیده‌شده را داشته باشد.</summary>
    public class TransferExportFilter
    {
        /// <summary>شعبه (کلید «b…» فیلتر شعبه / مقصد)</summary>
        public int? BranchId { get; set; }
        /// <summary>مقصد غیرشعبه (کلید «d…»): شناسه‌ی انبار ERP، یا عنوان مقصد وقتی شناسه ندارد</summary>
        public string? Dest { get; set; }
        /// <summary>pending / blocked / issued / internal / cancelled؛ خالی = همه</summary>
        public string? State { get; set; }
        /// <summary>جستجوی شماره حواله (ارقام فارسی/لاتین یکسان)</summary>
        public string? Q { get; set; }
    }

    public class TransferExport
    {
        /// <summary>فهرست با ردیف‌ها و شمارش‌های فیلترشده</summary>
        public TransferListResult List { get; set; } = new();
        public TransferExportFilter Filter { get; set; } = new();
        /// <summary>اسناد فعال ردیف‌های صادرشده (با اقلام)، کلید = شناسه‌ی سند</summary>
        public Dictionary<int, Invoice> Invoices { get; set; } = new();
        public string Currency { get; set; } = "ریال";
        public decimal DefaultMarkupPct { get; set; }
    }

    /// <summary>
    /// فاکتور شعب از حواله‌های ERP (هیچ‌چیز به ERP نوشته نمی‌شود). سه نوع، هر حواله دقیقاً یک سند فعال، با قیمت snapshot روز حواله
    /// (یا آخرین روز قبل از آن، با هشدار):
    /// - کالا (goods): حواله‌ی تأییدشده (status 2) با هدف «انتقال» (purpose 7) از انبار مرکزی به انبار یک شعبه.
    /// - غذای پرسنلی (staff_meal): همان، از «انبار غذای پرسنلی» (تنظیمات، پیش‌فرض ۴۵) به انبار یک شعبه؛ به مقصد غیرشعبه = داخلی.
    /// - مصرف مرکز (center_consumption): حواله‌ی تأییدشده‌ی «انبار غذای پرسنلی» با «هدف حواله‌ی ملزومات مصرفی» (تنظیمات) →
    ///   «برآورد ریالی مصرف پرسنلی مرکز»: سند بدون شعبه (گیرنده «مرکز») و بدون ٪ افزایش.
    /// </summary>
    public class TransferInvoiceService : ITransferInvoiceService
    {
        public const string SystemUser = "system";
        /// <summary>سقف بازه (روز) برای صفحه‌ی بررسی و برای پنجره‌ی شبانه</summary>
        public const int MaxRangeDays = 93;
        /// <summary>سقف تعداد حواله‌ی انتخاب‌شده در یک درخواست صدور</summary>
        public const int MaxIssueIds = 500;
        internal const int MaxDetailConcurrency = 4;
        internal const string DriftMissing = "در ERP پیدا نشد";
        internal const string InvalidDateReason = "تاریخ حواله معتبر نیست";
        internal const string StaffMealOff = "فاکتور غذای پرسنلی خاموش است: «انبار غذای پرسنلی» در «تنظیمات و اتصال» انتخاب نشده (یا همان انبار مرکزی است).";
        internal const string CenterOff = "برآورد مصرف پرسنلی مرکز خاموش است: «هدف حواله‌ی ملزومات مصرفی» در «تنظیمات و اتصال» انتخاب نشده است.";

        private readonly AppDbContext _db;
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _factory;
        private readonly IInvoiceService _invoices;

        public TransferInvoiceService(AppDbContext db, ISettingsService settings, IErpClientFactory factory, IInvoiceService invoices)
        {
            _db = db;
            _settings = settings;
            _factory = factory;
            _invoices = invoices;
        }

        /// <summary>دامنه‌ی به‌روزرسانی علامت تغییر وضعیت ERP: یا بازه‌ی تاریخ ارسال، یا شناسه‌های حواله.</summary>
        private sealed record DriftScope(DateOnly? From, DateOnly? To, IReadOnlyCollection<int>? Ids);

        /// <summary>منبع حواله‌های یک نوع: انبار مبدأ و هدف حواله در ERP.</summary>
        private sealed record Scope(string Kind, int FacilityId, string FacilityTitle, int Purpose, string PurposeTitle)
        {
            /// <summary>فاکتور شعبه (مقصد باید انبار شعبه باشد)؛ برآورد مصرف مرکز شعبه ندارد</summary>
            public bool ToBranch => Kind != InvoiceKinds.CenterConsumption;
        }

        /// <summary>حواله‌ی با تاریخ نامعتبر در هر بازه دیده می‌شود (مسدود) تا گم نشود.</summary>
        private static Func<ErpIssuanceHeader, DateOnly?, bool> InRange(DateOnly from, DateOnly to)
            => (_, day) => day == null || (day >= from && day <= to);

        private static string NormKind(string? kind)
        {
            var k = string.IsNullOrWhiteSpace(kind) ? InvoiceKinds.Goods : kind.Trim();
            if (!InvoiceKinds.IsValid(k)) throw new InvoiceException("نوع حواله معتبر نیست (goods، staff_meal یا center_consumption).");
            return k;
        }

        /// <summary>
        /// منبع حواله‌های یک نوع از تنظیمات؛ نوع خاموش → (null، دلیل). کالا بدون انبار مرکزی → 400 (مثل قبل).
        /// </summary>
        private static (Scope? Scope, string? Disabled) ResolveScope(PricingSettings s, string kind)
        {
            switch (kind)
            {
                case InvoiceKinds.StaffMeal:
                    if (!s.StaffMealActive) return (null, StaffMealOff);
                    return (new Scope(kind, s.StaffMealFacilityId, s.StaffMealFacilityTitle, ErpIssuancePurposes.Transfer, "انتقال"), null);
                case InvoiceKinds.CenterConsumption:
                    if (!s.StaffMealActive) return (null, StaffMealOff);
                    if (!s.CenterConsumptionActive) return (null, CenterOff);
                    return (new Scope(kind, s.StaffMealFacilityId, s.StaffMealFacilityTitle, s.CenterConsumptionPurpose, s.CenterConsumptionPurposeTitle), null);
                default:
                    if (s.ReferenceFacilityId is not int refId)
                        throw new InvoiceException("انبار مرکزی (انبار مبنا) در «تنظیمات و اتصال» انتخاب نشده است.");
                    return (new Scope(InvoiceKinds.Goods, refId, s.ReferenceFacilityTitle, ErpIssuancePurposes.Transfer, "انتقال"), null);
            }
        }

        public Task<TransferListResult> ListAsync(DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default)
            => ListAsync(InvoiceKinds.Goods, from, to, method, branchId, ct);

        public async Task<TransferListResult> ListAsync(string kind, DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default)
        {
            kind = NormKind(kind);
            var built = await BuildAsync(kind, InRange(from, to), new DriftScope(from, to, null), method, ct, branchId);
            var rows = built.Rows;
            var result = new TransferListResult
            {
                Kind = kind,
                FacilityTitle = built.Scope?.FacilityTitle ?? string.Empty,
                PurposeTitle = built.Scope?.PurposeTitle ?? string.Empty,
                Disabled = built.Disabled,
                Method = method,
                From = Iso(from),
                To = Iso(to),
                Rows = rows
            };
            result.Pending = rows.Count(r => r.State == TransferStates.Pending);
            result.Blocked = rows.Count(r => r.State == TransferStates.Blocked);
            result.Issued = rows.Count(r => r.State == TransferStates.Issued);
            result.Internal = rows.Count(r => r.State == TransferStates.Internal);
            result.Cancelled = rows.Count(r => r.State == TransferStates.Cancelled);
            result.PendingTotal = rows.Where(r => r.State == TransferStates.Pending).Sum(r => r.Total ?? 0);
            return result;
        }

        public async Task<TransferExport> ExportAsync(string kind, DateOnly from, DateOnly to, string method, TransferExportFilter? filter, CancellationToken ct = default)
        {
            filter ??= new TransferExportFilter();
            var state = (filter.State ?? string.Empty).Trim();
            if (state.Length > 0 && !TransferStates.IsValid(state)) throw new InvoiceException("وضعیت حواله معتبر نیست.");
            if (filter.BranchId is <= 0) throw new InvoiceException("شعبه معتبر نیست.");

            var list = await ListAsync(kind, from, to, method, filter.BranchId, ct);
            if (list.Disabled != null) throw new InvoiceException(list.Disabled);

            IEnumerable<TransferRow> rows = list.Rows;
            if (filter.BranchId != null)
                rows = rows.Where(r => r.BranchId == filter.BranchId);
            else if (!string.IsNullOrWhiteSpace(filter.Dest))
            {
                // همان کلید trDestKey در app.js: 'd' + (destinationFacilityId || destinationTitle)
                var dest = filter.Dest.Trim();
                rows = rows.Where(r => r.BranchId == null && DestKey(r) == dest);
            }
            if (state.Length > 0) rows = rows.Where(r => r.State == state);
            var q = NormSearch(filter.Q);
            if (q.Length > 0) rows = rows.Where(r => NormSearch(r.ReferenceNo).Contains(q, StringComparison.Ordinal));
            var kept = rows.ToList();

            list.Rows = kept;
            list.Pending = kept.Count(r => r.State == TransferStates.Pending);
            list.Blocked = kept.Count(r => r.State == TransferStates.Blocked);
            list.Issued = kept.Count(r => r.State == TransferStates.Issued);
            list.Internal = kept.Count(r => r.State == TransferStates.Internal);
            list.Cancelled = kept.Count(r => r.State == TransferStates.Cancelled);
            list.PendingTotal = kept.Where(r => r.State == TransferStates.Pending).Sum(r => r.Total ?? 0);

            // اقلام اسناد صادرشده فقط خوانده می‌شوند (AsNoTracking)
            var invoiceIds = kept.Where(r => r.InvoiceId != null).Select(r => r.InvoiceId!.Value).Distinct().ToList();
            var invoices = invoiceIds.Count == 0
                ? new Dictionary<int, Invoice>()
                : await _db.Invoices.AsNoTracking().Include(i => i.Lines).Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            var s = await _settings.GetAsync(ct);
            return new TransferExport
            {
                List = list,
                Filter = new TransferExportFilter { BranchId = filter.BranchId, Dest = filter.Dest?.Trim(), State = state.Length > 0 ? state : null, Q = filter.Q?.Trim() },
                Invoices = invoices,
                Currency = s.Currency,
                DefaultMarkupPct = s.DefaultMarkupPct
            };
        }

        /// <summary>کلید مقصد غیرشعبه، همان trDestKey در app.js (بدون پیشوند «d»)</summary>
        internal static string DestKey(TransferRow r)
            => r.DestinationFacilityId is int f && f != 0 ? f.ToString(CultureInfo.InvariantCulture) : r.DestinationTitle ?? string.Empty;

        /// <summary>همان normSearch در ui.js: ی/ک عربی، ارقام فارسی/عربی → لاتین، حروف کوچک</summary>
        internal static string NormSearch(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;
            var chars = s.Trim().Select(c => c switch
            {
                'ي' => 'ی',
                'ك' => 'ک',
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                _ => char.ToLowerInvariant(c)
            });
            return new string(chars.ToArray());
        }

        public Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy, CancellationToken ct = default)
            => IssueAsync(InvoiceKinds.Goods, issuanceIds, method, createdBy, null, ct);

        public Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, CancellationToken ct = default)
            => IssueAsync(InvoiceKinds.Goods, issuanceIds, method, createdBy, markups, ct);

        public Task<TransferIssueResult> IssueAsync(string kind, IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, CancellationToken ct = default)
            => IssueAsync(kind, issuanceIds, method, createdBy, markups, null, ct);

        public async Task<TransferIssueResult> IssueAsync(string kind, IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, IReadOnlyDictionary<int, Dictionary<int, decimal>>? prices, CancellationToken ct = default)
        {
            kind = NormKind(kind);
            var ids = (issuanceIds ?? Array.Empty<int>()).Where(i => i > 0).Distinct().ToHashSet();
            if (ids.Count == 0) throw new InvoiceException("هیچ حواله‌ای انتخاب نشده است.");
            if (ids.Count > MaxIssueIds) throw new InvoiceException($"در هر درخواست حداکثر {MaxIssueIds} حواله را انتخاب کنید.");
            ValidateMarkups(markups);
            ValidatePrices(prices);
            var built = await BuildAsync(kind, (h, _) => ids.Contains(h.Id), new DriftScope(null, null, ids), method, ct, null, prices);
            if (built.Disabled != null) throw new InvoiceException(built.Disabled);
            var rows = built.Rows;

            var result = new TransferIssueResult();
            foreach (var id in ids.Where(i => rows.All(r => r.IssuanceId != i)))
                result.Skipped.Add(new SkippedTransfer { IssuanceId = id, ReferenceNo = "#" + id, Reason = NotFoundReason(built.Scope!) });
            // انتخاب صریح کاربر: باطل‌شده‌ها هم دوباره صادر می‌شوند
            var defaultPct = (await _settings.GetAsync(ct)).DefaultMarkupPct;
            await IssueRowsAsync(rows, createdBy, allowCancelled: true, markups, defaultPct, result, ct);
            return result;
        }

        public async Task<TransferMarkupSummary> MarkupSummaryAsync(string kind, IReadOnlyCollection<int> issuanceIds, string method,
            IReadOnlyDictionary<int, TransferMarkup>? markups, IReadOnlyDictionary<int, Dictionary<int, decimal>>? prices, CancellationToken ct = default)
        {
            kind = NormKind(kind);
            if (kind == InvoiceKinds.CenterConsumption) throw new InvoiceException("برآورد مصرف مرکز ٪ افزایش ندارد.");
            var ids = (issuanceIds ?? Array.Empty<int>()).Where(i => i > 0).Distinct().ToHashSet();
            if (ids.Count == 0) throw new InvoiceException("هیچ حواله‌ای انتخاب نشده است.");
            if (ids.Count > MaxIssueIds) throw new InvoiceException($"در هر درخواست حداکثر {MaxIssueIds} حواله را انتخاب کنید.");
            ValidateMarkups(markups);
            ValidatePrices(prices);
            var built = await BuildAsync(kind, (h, _) => ids.Contains(h.Id), new DriftScope(null, null, ids), method, ct, null, prices);
            if (built.Disabled != null) throw new InvoiceException(built.Disabled);
            var s = await _settings.GetAsync(ct);
            var summary = TransferMarkupSummaryBuilder.Compute(kind, (method ?? "").Trim(), built.Rows, ids, markups, s.DefaultMarkupPct,
                NotFoundReason(built.Scope!), SkipReason);
            summary.Currency = s.Currency;
            return summary;
        }

        private static string NotFoundReason(Scope scope) => scope.Kind switch
        {
            InvoiceKinds.StaffMeal => "حواله‌ی انتقالِ تأییدشده‌ای با این شناسه در انبار غذای پرسنلی پیدا نشد.",
            InvoiceKinds.CenterConsumption => "حواله‌ی تأییدشده‌ی «ملزومات مصرفی» با این شناسه در انبار غذای پرسنلی پیدا نشد.",
            _ => "حواله‌ی انتقالِ تأییدشده‌ای با این شناسه در انبار مرکزی پیدا نشد."
        };

        /// <summary>همه‌ی درصدهای درخواست پیش از صدور بررسی می‌شوند (۰ تا ۱۰۰۰)؛ هیچ فاکتوری با درصد نامعتبر ساخته نمی‌شود.</summary>
        internal static void ValidateMarkups(IReadOnlyDictionary<int, TransferMarkup>? markups)
        {
            if (markups == null) return;
            foreach (var m in markups.Values)
            {
                if (m == null) continue;
                if (m.All is decimal all) InvoiceService.ValidateMarkup(all);
                foreach (var pct in (m.Lines ?? new Dictionary<int, decimal>()).Values) InvoiceService.ValidateMarkup(pct);
            }
        }

        /// <summary>همه‌ی قیمت‌های دستی قلم‌ها پیش از صدور بررسی می‌شوند (بیشتر از ۰ و حداکثر ۱۰^۱۲)؛ هیچ فاکتوری با قیمت نامعتبر ساخته نمی‌شود.</summary>
        internal static void ValidatePrices(IReadOnlyDictionary<int, Dictionary<int, decimal>>? prices)
        {
            if (prices == null) return;
            foreach (var lines in prices.Values)
                foreach (var p in (lines ?? new Dictionary<int, decimal>()).Values) ManualPriceService.ValidatePrice(p);
        }

        /// <summary>درصد یک قلم: درصد خود قلم ← «اعمال به همه»ی همان حواله ← پیش‌فرض تنظیمات.</summary>
        internal static decimal MarkupOf(IReadOnlyDictionary<int, TransferMarkup>? markups, int issuanceId, int pfaId, decimal defaultPct)
        {
            if (markups == null || !markups.TryGetValue(issuanceId, out var m) || m == null) return defaultPct;
            if (m.Lines != null && m.Lines.TryGetValue(pfaId, out var own)) return own;
            return m.All ?? defaultPct;
        }

        public Task<TransferIssueResult> IssueRangeAsync(DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct = default)
            => IssueRangeAsync(InvoiceKinds.Goods, from, to, method, createdBy, ct);

        public async Task<TransferIssueResult> IssueRangeAsync(string kind, DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct = default)
        {
            kind = NormKind(kind);
            var (result, disabled) = await IssueRangeCoreAsync(kind, from, to, method, createdBy, ct);
            if (disabled != null) throw new InvoiceException(disabled);
            return result;
        }

        /// <summary>
        /// شبانه: کالا، سپس غذای پرسنلی و برآورد مصرف مرکز (هر کدام فقط اگر در تنظیمات روشن است). خطای یک نوع بقیه را متوقف نمی‌کند
        /// مگر خطای کلی ERP/کالا (همان رفتار قبلی: پرتاب و لاگ در NightlyPricingService).
        /// </summary>
        public async Task<TransferIssueResult> RunNightlyAsync(DateOnly today, DateOnly autoIssueFrom, string method, CancellationToken ct = default)
        {
            var to = today.AddDays(-1);
            var cap = to.AddDays(-(MaxRangeDays - 1));
            var from = autoIssueFrom > cap ? autoIssueFrom : cap;
            var all = new TransferIssueResult();
            if (from > to) return all;
            foreach (var kind in new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption })
            {
                var (r, _) = await IssueRangeCoreAsync(kind, from, to, method, SystemUser, ct); // نوع خاموش: بی‌صدا رد می‌شود
                all.Issued.AddRange(r.Issued);
                all.Skipped.AddRange(r.Skipped);
            }
            return all;
        }

        /// <summary>
        /// در انتظارها صادر و مسدودها گزارش می‌شوند؛ صادرشده/داخلی/باطل‌شده کنار گذاشته می‌شوند.
        /// «صدور همه» و شبانه: همه‌ی اقلام با «درصد افزایش پیش‌فرض» تنظیمات (برآورد مصرف مرکز: بدون افزایش).
        /// </summary>
        private async Task<(TransferIssueResult Result, string? Disabled)> IssueRangeCoreAsync(string kind, DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct)
        {
            var built = await BuildAsync(kind, InRange(from, to), new DriftScope(from, to, null), method, ct);
            var result = new TransferIssueResult();
            if (built.Disabled != null) return (result, built.Disabled);
            var defaultPct = (await _settings.GetAsync(ct)).DefaultMarkupPct;
            await IssueRowsAsync(built.Rows.Where(r => r.State is TransferStates.Pending or TransferStates.Blocked).ToList(), createdBy, allowCancelled: false,
                null, defaultPct, result, ct);
            return (result, null);
        }

        private async Task IssueRowsAsync(List<TransferRow> rows, string createdBy, bool allowCancelled,
            IReadOnlyDictionary<int, TransferMarkup>? markups, decimal defaultPct, TransferIssueResult result, CancellationToken ct)
        {
            foreach (var row in rows.OrderBy(r => r.Date, StringComparer.Ordinal).ThenBy(r => r.ReferenceNo, StringComparer.Ordinal))
            {
                var issuable = row.Draft != null &&
                               (row.State == TransferStates.Pending || (allowCancelled && row.State == TransferStates.Cancelled));
                if (!issuable)
                {
                    result.Skipped.Add(new SkippedTransfer { IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo, Reason = SkipReason(row) });
                    continue;
                }
                // برآورد مصرف مرکز فاکتور شعبه نیست: ٪ افزایش ندارد
                var center = row.Draft!.Kind == InvoiceKinds.CenterConsumption;
                foreach (var line in row.Draft!.Lines)
                    line.MarkupPct = center ? 0 : MarkupOf(markups, row.IssuanceId, line.PfaId, defaultPct);
                try
                {
                    var invoice = await _invoices.CreateFromTransferAsync(row.Draft!, createdBy, ct);
                    result.Issued.Add(new IssuedTransfer
                    {
                        IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo, InvoiceId = invoice.Id,
                        Number = invoice.Number, BranchTitle = invoice.BranchTitle, Total = invoice.Total
                    });
                }
                catch (InvoiceException ex)
                {
                    result.Skipped.Add(new SkippedTransfer { IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo, Reason = ex.Message });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // خطای ذخیره (دیتابیس، …) فقط همین حواله را رد می‌کند؛ بقیه‌ی دسته ادامه می‌دهند
                    _db.ChangeTracker.Clear();
                    result.Skipped.Add(new SkippedTransfer
                    {
                        IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo,
                        Reason = "ذخیره‌ی فاکتور این حواله ناموفق بود؛ دوباره تلاش کنید. (" + ex.GetBaseException().Message + ")"
                    });
                }
            }
        }

        private static string SkipReason(TransferRow row) => row.State switch
        {
            TransferStates.Issued => "قبلاً سند " + row.InvoiceNumber + " صادر شده است.",
            TransferStates.Internal => "انبار داخلی — بدون فاکتور.",
            TransferStates.Cancelled => "سند قبلی (" + row.CancelledInvoiceNumber + ") باطل شده؛ فقط با انتخاب دستی دوباره صادر می‌شود.",
            _ => row.Reasons.Count > 0 ? string.Join(" | ", row.Reasons) : "قابل صدور نیست."
        };

        // ------------------------------------------------------------------ classification

        private sealed class Ctx
        {
            public Scope Scope = null!;
            public string Method = InvoiceMethods.Avg;
            public IErpReader Reader = null!;
            public Dictionary<int, ErpPfa> Pfas = new();
            public Dictionary<int, ErpProduct> Products = new();
            public readonly Dictionary<(int, int), decimal?> Conversions = new();
            public readonly Dictionary<int, Dictionary<int, PriceSnapshotItem>> SnapshotItems = new();
            /// <summary>قیمت دستی «فقط این فاکتور» از درخواست صدور: issuanceId → pfaId → بهای واحد پایه</summary>
            public IReadOnlyDictionary<int, Dictionary<int, decimal>>? PriceOverrides;
            /// <summary>ردیف‌های فعال قیمت دستی کالاهای این حواله‌ها (برای Pick در روز هر حواله)</summary>
            public List<ManualItemPrice> ManualRows = new();
        }

        private sealed record Built(List<TransferRow> Rows, Scope? Scope, string? Disabled);

        /// <summary>
        /// حواله‌های یک نوع (انبار مبدأ و هدف همان نوع) را می‌خواند، علامت تغییر وضعیت ERP اسناد همان نوع و همان دامنه را به‌روز می‌کند و هر
        /// حواله‌ی پذیرفته‌شده توسط include را دسته‌بندی و (برای واجدین) قیمت‌گذاری می‌کند. حواله‌ی تأییدنشده‌ی بدون سند فهرست نمی‌شود.
        /// نوع خاموش: بدون خواندن ERP، (خالی، دلیل).
        /// </summary>
        private async Task<Built> BuildAsync(string kind,
            Func<ErpIssuanceHeader, DateOnly?, bool> include, DriftScope drift, string method, CancellationToken ct, int? branchId = null,
            IReadOnlyDictionary<int, Dictionary<int, decimal>>? priceOverrides = null)
        {
            method = (method ?? "").Trim();
            if (!InvoiceMethods.IsValid(method)) throw new InvoiceException("روش قیمت‌گذاری باید «آخرین قیمت خرید» یا «میانگین متحرک» باشد.");

            var s = await _settings.GetAsync(ct);
            var (scope, disabled) = ResolveScope(s, kind);
            if (scope == null) return new Built(new List<TransferRow>(), null, disabled);
            var connection = _settings.GetConnection(s)
                ?? throw new InvoiceException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).");

            var ctx = new Ctx { Scope = scope, Method = method, Reader = _factory.CreateReader(connection), PriceOverrides = priceOverrides };
            try
            {
                return new Built(await BuildCoreAsync(ctx, include, drift, branchId, ct), scope, null);
            }
            catch (Exception ex) when (ex is ErpException or AggregateException or HttpRequestException)
            {
                var source = scope.Kind == InvoiceKinds.Goods ? "انبار مرکزی" : "انبار غذای پرسنلی";
                throw new InvoiceException("حواله‌های " + source + " از ERP خوانده نشد. " + PricingRunService.DescribeError(ex), 502);
            }
        }

        private async Task<List<TransferRow>> BuildCoreAsync(Ctx ctx, Func<ErpIssuanceHeader, DateOnly?, bool> include, DriftScope drift, int? branchId, CancellationToken ct)
        {
            var scope = ctx.Scope;
            var headers = await ctx.Reader.GetIssuancesAsync(scope.FacilityId, ct);
            var transfers = headers
                .Where(h => h.Id > 0 && h.Purpose == scope.Purpose && (h.FacilityId == null || h.FacilityId == scope.FacilityId))
                .GroupBy(h => h.Id).Select(g => g.First())
                .ToList();

            await UpdateDriftAsync(transfers, scope, drift, ct);

            var selected = transfers.Select(h => (H: h, Day: TehranTime.DayOf(h.OccuredOn))).Where(x => include(x.H, x.Day)).ToList();
            var ids = selected.Select(x => x.H.Id).ToList();
            var invoices = await _db.Invoices.AsNoTracking()
                .Where(i => i.ErpIssuanceId != null && ids.Contains(i.ErpIssuanceId.Value))
                .Select(i => new { i.Id, i.Number, i.Status, i.Total, i.ErpIssuanceId, i.BranchId, i.BranchTitle, i.PriceDate, i.PriceWarning, i.CreatedAt, i.Kind, LineCount = i.Lines.Count })
                .ToListAsync(ct);
            var activeByIssuance = invoices.Where(i => i.Status == InvoiceStatuses.Active)
                .GroupBy(i => i.ErpIssuanceId!.Value).ToDictionary(g => g.Key, g => g.First());
            var cancelledByIssuance = invoices.Where(i => i.Status == InvoiceStatuses.Cancelled)
                .GroupBy(i => i.ErpIssuanceId!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAt).First().Number);

            var branches = await _db.Branches.AsNoTracking().Where(b => b.ErpFacilityId != null).ToListAsync(ct);
            // همان نگاشت داشبورد شعبه: ردیف فعال مقدم، سپس کوچک‌ترین Id
            var branchByFacility = BranchFacilityMap.Build(branches);

            var rows = new List<TransferRow>();
            var toPrice = new List<TransferRow>();
            foreach (var (h, day) in selected)
            {
                var row = new TransferRow
                {
                    IssuanceId = h.Id,
                    ReferenceNo = string.IsNullOrWhiteSpace(h.ReferenceNo) ? "#" + h.Id : h.ReferenceNo.Trim(),
                    Date = day == null ? null : Iso(day.Value),
                    DestinationFacilityId = h.DestinationFacilityId,
                    DestinationTitle = h.DestinationFacilityTitle ?? (h.DestinationFacilityId == null ? "—" : "انبار #" + h.DestinationFacilityId),
                    Type = scope.Kind,
                    SourceFacilityId = scope.FacilityId,
                    Status = h.Status,
                    StatusName = h.StatusName ?? string.Empty,
                    Description = (h.Description ?? string.Empty).Trim()
                };
                if (!scope.ToBranch)
                {
                    // برآورد مصرف مرکز: گیرنده «مرکز»؛ فیلتر شعبه معنا ندارد
                    if (branchId != null) continue;
                    row.BranchTitle = InvoiceKinds.CenterTitle;
                }
                else if (h.DestinationFacilityId is int destId && branchByFacility.TryGetValue(destId, out var b))
                {
                    row.BranchId = b.Id;
                    row.BranchTitle = b.Title;
                }

                if (activeByIssuance.TryGetValue(h.Id, out var inv))
                {
                    // فیلتر شعبه: صادرشده با شعبه‌ی خود فاکتور
                    if (branchId != null && inv.BranchId != branchId) continue;
                    row.State = TransferStates.Issued;
                    row.Type = inv.Kind;
                    row.InvoiceId = inv.Id;
                    row.InvoiceNumber = inv.Number;
                    row.Total = inv.Total;
                    row.LineCount = inv.LineCount;
                    row.BranchId = inv.BranchId;
                    row.BranchTitle = inv.BranchTitle;
                    row.PriceDate = Iso(inv.PriceDate);
                    row.PriceWarning = inv.PriceWarning;
                    row.ErpStatusDrift = DriftOf(h);
                    rows.Add(row);
                    continue;
                }

                // تأییدنشده (موقت/ردشده/…) و بدون سند فعال: فهرست نمی‌شود
                if (h.Status != ErpIssuanceStatuses.Approved) continue;

                if (scope.ToBranch)
                {
                    if (h.DestinationFacilityId is not int dest || dest == scope.FacilityId || !branchByFacility.TryGetValue(dest, out var branch))
                    {
                        // فیلتر شعبه: انبار داخلی نمایش داده نمی‌شود
                        if (branchId != null) continue;
                        row.State = TransferStates.Internal;
                        row.BranchId = null;
                        row.BranchTitle = null;
                        rows.Add(row);
                        continue;
                    }

                    // فیلتر شعبه قبل از قیمت‌گذاری، تا جزئیات حواله‌های شعب دیگر از ERP خوانده نشود
                    if (branchId != null && branch.Id != branchId) continue;

                    row.CancelledInvoiceNumber = cancelledByIssuance.GetValueOrDefault(h.Id);
                    rows.Add(row);
                    if (!branch.IsActive) { Block(row, "شعبه‌ی مقصد («" + branch.Title + "») غیرفعال است."); continue; }
                }
                else
                {
                    row.CancelledInvoiceNumber = cancelledByIssuance.GetValueOrDefault(h.Id);
                    rows.Add(row);
                }
                if (day == null) { Block(row, InvalidDateReason); continue; }
                toPrice.Add(row);
            }

            if (toPrice.Count > 0) await PriceAsync(ctx, toPrice, ct);

            // باطل‌شده‌ی قابل صدور: «باطل‌شده» (شبانه صادر نمی‌کند؛ کاربر با انتخاب صریح)
            foreach (var row in toPrice.Where(r => r.State == TransferStates.Pending && r.CancelledInvoiceNumber != null))
                row.State = TransferStates.Cancelled;

            return rows
                .OrderByDescending(r => r.Date, StringComparer.Ordinal)
                .ThenByDescending(r => r.ReferenceNo, StringComparer.Ordinal)
                .ToList();
        }

        private static void Block(TransferRow row, string reason)
        {
            row.State = TransferStates.Blocked;
            row.Reasons.Add(reason);
            row.Draft = null;
        }

        private static string? DriftOf(ErpIssuanceHeader? h)
        {
            if (h == null) return DriftMissing;
            if (h.Status == ErpIssuanceStatuses.Approved) return null;
            var name = string.IsNullOrWhiteSpace(h.StatusName) ? "وضعیت " + h.Status.ToString(CultureInfo.InvariantCulture) : h.StatusName.Trim();
            return name.Length > 200 ? name[..200] : name;
        }

        /// <summary>
        /// «حواله در ERP تغییر کرده»: فقط اسناد فعالِ همین نوع، از همین انبار مبدأ (ErpSourceFacilityId) و در دامنه‌ی درخواست
        /// (بازه‌ی تاریخ ارسال یا شناسه‌های انتخاب‌شده) بررسی می‌شوند؛ وضعیت فعلی ERP (غیر از تأییدشده یا حذف‌شده) ذخیره و
        /// برگشت به تأییدشده علامت را پاک می‌کند. سند خودکار باطل نمی‌شود.
        /// </summary>
        private async Task UpdateDriftAsync(List<ErpIssuanceHeader> transfers, Scope scope, DriftScope drift, CancellationToken ct)
        {
            var q = _db.Invoices.AsNoTracking()
                .Where(i => i.ErpIssuanceId != null && i.Status == InvoiceStatuses.Active && i.ErpSourceFacilityId == scope.FacilityId && i.Kind == scope.Kind);
            if (drift.Ids != null)
            {
                var ids = drift.Ids.ToList();
                q = q.Where(i => ids.Contains(i.ErpIssuanceId!.Value));
            }
            else
            {
                q = q.Where(i => i.SendDate >= drift.From && i.SendDate <= drift.To);
            }
            var active = await q.Select(i => new { i.Id, IssuanceId = i.ErpIssuanceId!.Value, i.ErpStatusDrift }).ToListAsync(ct);
            if (active.Count == 0) return;

            var byId = transfers.ToDictionary(h => h.Id);
            foreach (var inv in active)
            {
                var d = DriftOf(byId.GetValueOrDefault(inv.IssuanceId));
                if (d == inv.ErpStatusDrift) continue;
                await _db.Invoices.Where(i => i.Id == inv.Id).ExecuteUpdateAsync(u => u.SetProperty(i => i.ErpStatusDrift, d), ct);
            }
        }

        // ------------------------------------------------------------------ pricing

        private async Task PriceAsync(Ctx ctx, List<TransferRow> rows, CancellationToken ct)
        {
            var snapshots = await _db.PriceSnapshots.AsNoTracking()
                .OrderBy(s => s.PriceDate)
                .Select(s => new { s.Id, s.PriceDate })
                .ToListAsync(ct);

            // روز قیمت: snapshot همان روز، وگرنه آخرین روز قبل از آن (با هشدار)؛ هیچ → مسدود
            var plans = new List<(TransferRow Row, int SnapshotId, DateOnly PriceDate)>();
            foreach (var row in rows)
            {
                var day = DateOnly.ParseExact(row.Date!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var snap = snapshots.LastOrDefault(s => s.PriceDate <= day);
                if (snap == null)
                {
                    Block(row, "تا روز " + TehranTime.ToJalali(day) + " هیچ قیمتی ذخیره نشده است.");
                    continue;
                }
                row.PriceDate = Iso(snap.PriceDate);
                if (snap.PriceDate != day)
                    row.PriceWarning = "قیمت روز حواله ذخیره نشده؛ از " + TehranTime.ToJalali(snap.PriceDate) + " استفاده شد";
                plans.Add((row, snap.Id, snap.PriceDate));
            }
            if (plans.Count == 0) return;

            // جزئیات حواله‌ها با سقف هم‌زمانی
            var details = new Dictionary<int, ErpIssuance?>();
            using (var gate = new SemaphoreSlim(MaxDetailConcurrency))
            {
                var tasks = plans.Select(async p =>
                {
                    await gate.WaitAsync(ct);
                    try { return (p.Row.IssuanceId, Detail: await ctx.Reader.GetIssuanceAsync(p.Row.IssuanceId, ct)); }
                    finally { gate.Release(); }
                }).ToList();
                foreach (var (id, detail) in await Task.WhenAll(tasks)) details[id] = detail;
            }

            ctx.Pfas = (await ctx.Reader.GetPfasAsync(ct)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            ctx.Products = (await ctx.Reader.GetProductsAsync(ct)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());

            foreach (var snapshotId in plans.Select(p => p.SnapshotId).Distinct())
            {
                var items = await _db.PriceSnapshotItems.AsNoTracking().Where(i => i.PriceSnapshotId == snapshotId).ToListAsync(ct);
                ctx.SnapshotItems[snapshotId] = items.GroupBy(i => i.PfaId).ToDictionary(g => g.Key, g => g.First());
            }

            // قیمت دستی کالاهای همه‌ی این حواله‌ها (یک‌بار؛ انتخاب ردیف مؤثر به روز هر حواله)
            var pfaIds = details.Values.Where(d => d?.Items != null).SelectMany(d => d!.Items!).Where(i => i != null).Select(i => i.ProductFeatureApplicabilityId);
            ctx.ManualRows = await ManualPriceService.ActiveRowsAsync(_db, pfaIds, ct);

            foreach (var (row, snapshotId, priceDate) in plans)
            {
                var detail = details.GetValueOrDefault(row.IssuanceId);
                if (detail == null)
                {
                    Block(row, "جزئیات حواله از ERP خوانده نشد؛ بعداً دوباره تلاش کنید.");
                    continue;
                }
                await PriceRowAsync(ctx, row, detail, ctx.SnapshotItems[snapshotId], priceDate, ct);
            }
        }

        /// <summary>
        /// سطرهای حواله به واحد پایه‌ی کالا تبدیل و سطرهای یک کالا جمع می‌شوند؛ پیش‌نمایش از همان اقلام جمع‌شده ساخته می‌شود
        /// (بهای کل هر قلم = round(بهای واحد × مقدار گرد‌شده)، پس جمع اقلام = جمع حواله = جمع فاکتور).
        /// </summary>
        private async Task PriceRowAsync(Ctx ctx, TransferRow row, ErpIssuance detail, Dictionary<int, PriceSnapshotItem> prices,
            DateOnly priceDate, CancellationToken ct)
        {
            var priceDay = TehranTime.ToJalali(priceDate);
            var methodLabel = InvoiceMethods.Label(ctx.Method);
            var all = (detail.Items ?? new List<ErpIssuanceItem>()).Where(i => i != null).OrderBy(i => i.RowNo).ToList();

            // سطر با مقدار ≤ ۰ نادیده گرفته می‌شود، ولی با هشدار
            foreach (var z in all.Where(i => i.Qty <= 0))
            {
                var t = prices.GetValueOrDefault(z.ProductFeatureApplicabilityId)?.Title ?? z.ProductFeatureApplicabilityTitle ?? ("#" + z.ProductFeatureApplicabilityId);
                row.Warnings.Add($"سطر {z.RowNo} («{t}») با مقدار {z.Qty.ToString("0.###", CultureInfo.InvariantCulture)} نادیده گرفته شد.");
            }
            var items = all.Where(i => i.Qty > 0).ToList();
            row.LineCount = items.Count;
            if (items.Count == 0) { Block(row, "حواله قلمی با مقدار بیشتر از صفر ندارد."); return; }

            // روز اعمال قیمت دستی کالا = روز خود حواله (مثل CreateFromTransferAsync)
            var transferDay = DateOnly.ParseExact(row.Date!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Dictionary<int, decimal>? overrides = null;
            ctx.PriceOverrides?.TryGetValue(row.IssuanceId, out overrides);

            var reasons = new List<string>();
            var priceOnly = true; // همه‌ی دلیل‌ها «قیمت ندارد» هستند
            var merged = new List<TransferLinePreview>();
            var meta = new Dictionary<int, InvoiceLineMeta>();
            foreach (var group in items.GroupBy(i => i.ProductFeatureApplicabilityId))
            {
                var pfaId = group.Key;
                var first = group.First();
                prices.TryGetValue(pfaId, out var snap);
                var man = ManualPriceService.Pick(ctx.ManualRows, pfaId, transferDay);
                decimal? ov = overrides != null && overrides.TryGetValue(pfaId, out var o) ? o : null;
                ctx.Pfas.TryGetValue(pfaId, out var pfa);
                var product = pfa != null ? ctx.Products.GetValueOrDefault(pfa.ProductId) : null;
                // نام کالا: snapshot، وگرنه کالای ERP (غذای بدون BOM در snapshot نیست)، وگرنه متن سطر حواله، وگرنه ردیف قیمت دستی
                var erpTitle = pfa != null && !string.IsNullOrWhiteSpace(pfa.Title) ? pfa.Title : null;
                var lineTitle = string.IsNullOrWhiteSpace(first.ProductFeatureApplicabilityTitle) ? null : first.ProductFeatureApplicabilityTitle;
                var manTitle = string.IsNullOrWhiteSpace(man?.Title) ? null : man!.Title;
                var title = snap?.Title ?? erpTitle ?? lineTitle ?? manTitle ?? ("#" + pfaId);
                // واحد قیمت: snapshot، وگرنه واحد پایه‌ی کالای ERP (مقدار به همین واحد تبدیل می‌شود)، وگرنه ردیف قیمت دستی
                var baseUnitTitle = product != null && !string.IsNullOrWhiteSpace(product.UnitTitle) ? product.UnitTitle : null;
                var unit = snap?.Unit ?? baseUnitTitle ?? (string.IsNullOrWhiteSpace(man?.Unit) ? null : man!.Unit);
                var units = group.Select(i => i.UnitId).Distinct().Count();
                var preview = new TransferLinePreview
                {
                    RowNo = merged.Count + 1, PfaId = pfaId, Title = title,
                    Code = snap?.Code ?? pfa?.Code ?? product?.Code ?? man?.Code ?? string.Empty, Unit = unit ?? string.Empty,
                    InSnapshot = snap != null,
                    ErpQty = units == 1 ? group.Sum(i => i.Qty) : null,
                    ErpUnit = units == 1
                        ? first.UnitTitle ?? string.Empty
                        : string.Join(" + ", group.Select(i => i.Qty.ToString("0.###", CultureInfo.InvariantCulture) + " " + (i.UnitTitle ?? "")))
                };
                merged.Add(preview);

                void Fail(string reason, bool priceReason = false)
                {
                    preview.Reason = reason;
                    preview.PriceMissing = priceReason;
                    reasons.Add(reason);
                    if (!priceReason) priceOnly = false;
                }

                // مسدودی‌های غیرقیمتی (کالای ERP، تبدیل واحد، مقدار) با قیمت دستی رفع نمی‌شوند
                if (pfa == null) { Fail($"«{title}» (#{pfaId}) در کالاهای ERP پیدا نشد."); continue; }

                decimal sum = 0;
                string? convReason = null;
                foreach (var it in group)
                {
                    var q = await ToBaseUnitAsync(ctx, it, pfa, ct);
                    if (q == null)
                    {
                        var baseUnit = baseUnitTitle ?? snap?.Unit ?? man?.Unit ?? string.Empty;
                        convReason = $"تبدیل واحد «{it.UnitTitle ?? ("#" + it.UnitId)}» به «{baseUnit}» برای «{title}» در ERP تعریف نشده است.";
                        break;
                    }
                    sum += q.Value;
                }
                if (convReason != null) { Fail(convReason); continue; }

                var qty = Math.Round(sum, 3, MidpointRounding.AwayFromZero);
                if (qty <= 0) { Fail($"مقدار «{title}» بعد از تبدیل به واحد کالا صفر می‌شود."); continue; }
                preview.Qty = qty;

                var resolved = InvoiceService.ResolvePrice(snap, man, ov, ctx.Method);
                if (resolved == null)
                {
                    Fail(snap == null
                        ? ctx.Scope.Kind == InvoiceKinds.Goods
                            ? $"«{title}» در قیمت‌های روز {priceDay} نیست."
                            // غذا (محصول نهایی/نیمه‌ساخته) فقط با BOM در snapshot قیمت می‌گیرد
                            : $"قیمت «{title}» در قیمت‌های ذخیره‌شده‌ی روز {priceDay} نیست (BOM در ERP تعریف نشده یا قیمت روز ذخیره نشده)."
                        : $"«{title}» با روش {methodLabel} در قیمت‌های روز {priceDay} قیمت ندارد.", priceReason: true);
                    continue;
                }

                if (snap == null)
                {
                    // بیرون از snapshot: مشخصات قلم از کالای ERP / سطر حواله / ردیف قیمت دستی
                    var metaTitle = erpTitle ?? lineTitle ?? manTitle;
                    if (metaTitle == null || unit == null) { Fail(InvoiceService.UnknownMetaReason(pfaId, metaTitle)); continue; }
                    // قیمت دستی کالا به واحدی دیگر از واحد پایه‌ای که مقدار به آن تبدیل شد: قیمت×مقدار بی‌معناست
                    var manUnit = man?.Unit?.Trim();
                    if (resolved.Value.Source == InvoicePriceSources.ManualItem && !string.IsNullOrEmpty(manUnit) && baseUnitTitle != null && manUnit != baseUnitTitle.Trim())
                    {
                        Fail($"واحد قیمت دستی ({manUnit}) با واحد پایه‌ی کالا ({baseUnitTitle.Trim()}) یکی نیست");
                        continue;
                    }
                    meta[pfaId] = new InvoiceLineMeta
                    {
                        Code = preview.Code, Title = metaTitle, Unit = unit,
                        Kind = ManualPriceService.KindOfType(product?.Type)
                    };
                }

                preview.UnitPrice = resolved.Value.Price;
                preview.LineTotal = InvoiceService.LineTotalOf(resolved.Value.Price, qty);
                preview.Incomplete = resolved.Value.Incomplete;
                preview.PriceSource = resolved.Value.Source;
            }
            row.Lines.AddRange(merged);

            if (merged.Count > InvoiceService.MaxLines) { reasons.Add($"حواله بیش از {InvoiceService.MaxLines} قلم دارد."); priceOnly = false; }
            if (reasons.Count > 0)
            {
                row.State = TransferStates.Blocked;
                row.Reasons.AddRange(reasons.Distinct());
                row.PriceMissingOnly = priceOnly;
                return;
            }

            row.State = TransferStates.Pending;
            row.Total = row.Lines.Sum(l => l.LineTotal!.Value);
            row.Incomplete = row.Lines.Any(l => l.Incomplete);
            row.Draft = new TransferInvoiceDraft
            {
                Kind = ctx.Scope.Kind,
                BranchId = ctx.Scope.ToBranch ? row.BranchId!.Value : null,
                SendDate = DateOnly.ParseExact(row.Date!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                PriceDate = priceDate,
                Method = ctx.Method,
                Note = string.IsNullOrWhiteSpace(row.Description) ? DefaultNote(ctx.Scope.Kind) + row.ReferenceNo : row.Description,
                ErpIssuanceId = row.IssuanceId,
                ErpReferenceNo = row.ReferenceNo,
                PriceWarning = row.PriceWarning,
                SourceFacilityId = ctx.Scope.FacilityId,
                Lines = row.Lines.Select(l => new CreateInvoiceLine
                {
                    PfaId = l.PfaId, Qty = l.Qty,
                    // «فقط این فاکتور»: همان بهای درخواست صدور
                    UnitPrice = l.PriceSource == InvoicePriceSources.ManualLine ? l.UnitPrice : null
                }).ToList(),
                LineMeta = meta
            };
        }

        private static string DefaultNote(string kind) => kind switch
        {
            InvoiceKinds.StaffMeal => "غذای پرسنلی — حواله‌ی انتقال ",
            InvoiceKinds.CenterConsumption => "مصرف پرسنلی مرکز — حواله‌ی ملزومات مصرفی ",
            _ => "حواله‌ی انتقال "
        };

        /// <summary>
        /// مقدار سطر حواله (به واحد unitId سطر) به واحد پایه‌ی کالا (واحد قیمت snapshot؛ PricingEngine.UnitBasis):
        /// هم‌واحد PFA → qty × unitFactor؛ هم‌واحد پایه‌ی کالا → qty؛ وگرنه تبدیل واحد ERP (یا عکس آن).
        /// null = تبدیلی نیست (از جمله واحد نامشخص ۰ در سطر ERP) → حواله مسدود.
        /// </summary>
        internal static async Task<decimal?> ToBaseUnitAsync(IErpReader reader, Dictionary<(int, int), decimal?> cache,
            ErpIssuanceItem it, ErpPfa pfa, ErpProduct? product, CancellationToken ct)
        {
            if (it.UnitId <= 0) return null;
            var factor = pfa.UnitFactor > 0 ? pfa.UnitFactor : 1m;
            if (it.UnitId == pfa.UnitId) return it.Qty * factor;

            var baseUnit = product != null && product.UnitId > 0 ? product.UnitId : pfa.UnitId;
            if (it.UnitId == baseUnit) return it.Qty;

            if (!cache.TryGetValue((it.UnitId, baseUnit), out var rate))
            {
                rate = await reader.GetConversionRateAsync(it.UnitId, baseUnit, ct);
                if (rate is not > 0)
                {
                    var reverse = await reader.GetConversionRateAsync(baseUnit, it.UnitId, ct);
                    rate = reverse is > 0 ? 1m / reverse.Value : null;
                }
                cache[(it.UnitId, baseUnit)] = rate;
            }
            return rate is > 0 ? it.Qty * rate.Value : null;
        }

        private static Task<decimal?> ToBaseUnitAsync(Ctx ctx, ErpIssuanceItem it, ErpPfa pfa, CancellationToken ct)
            => ToBaseUnitAsync(ctx.Reader, ctx.Conversions, it, pfa, ctx.Products.GetValueOrDefault(pfa.ProductId), ct);

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
