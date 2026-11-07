using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Invoices
{
    /// <summary>خطای کسب‌وکاری فاکتور با پیام فارسی و کد HTTP مناسب.</summary>
    public class InvoiceException : Exception
    {
        public int StatusCode { get; }
        public InvoiceException(string message, int statusCode = 400) : base(message) => StatusCode = statusCode;
    }

    public class CreateInvoiceRequest
    {
        public int BranchId { get; set; }
        /// <summary>yyyy-MM-dd</summary>
        public string? SendDate { get; set; }
        /// <summary>روز مبنای قیمت (snapshot)، yyyy-MM-dd</summary>
        public string? PriceDate { get; set; }
        /// <summary>last / avg</summary>
        public string? Method { get; set; }
        public string? Note { get; set; }
        /// <summary>نوع فاکتور دستی: goods (پیش‌فرض، «کالا») / staff_meal («غذای پرسنلی»)</summary>
        public string? Kind { get; set; }
        /// <summary>فقط PFA و مقدار خوانده می‌شود؛ قیمت و جمع روی سرور محاسبه می‌شوند.</summary>
        public List<CreateInvoiceLine>? Lines { get; set; }
    }

    public class CreateInvoiceLine
    {
        public int PfaId { get; set; }
        public decimal? Qty { get; set; }
        /// <summary>
        /// «٪ افزایش» این قلم (۰ تا ۱۰۰۰). در فاکتور دستی: null = «درصد افزایش پیش‌فرض» تنظیمات؛
        /// برای نقش‌های غیر از Admin و Finance نادیده گرفته و پیش‌فرض اعمال می‌شود (InvoicesController).
        /// </summary>
        public decimal? MarkupPct { get; set; }

        /// <summary>
        /// اختیاری: «قیمت دستی — فقط برای این فاکتور» (بهای واحد پایه به ریال، پیش از ٪ افزایش؛ بیشتر از ۰ و حداکثر ۱۰^۱۲).
        /// بر قیمت دستی کالا و قیمت snapshot مقدم است؛ قلم با PriceSource = manual_line ذخیره می‌شود.
        /// </summary>
        public decimal? UnitPrice { get; set; }
    }

    /// <summary>مشخصات قلمی که در snapshot نیست (از کالای ERP / سطر حواله)</summary>
    public class InvoiceLineMeta
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
    }

    /// <summary>فاکتور آماده‌ی صدور از یک حواله‌ی انتقال ERP (TransferInvoiceService می‌سازد).</summary>
    public class TransferInvoiceDraft
    {
        /// <summary>شعبه‌ی گیرنده؛ null فقط برای برآورد مصرف مرکز</summary>
        public int? BranchId { get; set; }
        /// <summary>goods / staff_meal / center_consumption</summary>
        public string Kind { get; set; } = InvoiceKinds.Goods;
        /// <summary>روز تهرانِ occuredOn حواله</summary>
        public DateOnly SendDate { get; set; }
        /// <summary>روز snapshot قیمت (روز حواله، یا آخرین روز قبل از آن)</summary>
        public DateOnly PriceDate { get; set; }
        public string Method { get; set; } = InvoiceMethods.Avg;
        public string? Note { get; set; }
        public int ErpIssuanceId { get; set; }
        public string ErpReferenceNo { get; set; } = string.Empty;
        public string? PriceWarning { get; set; }
        /// <summary>انبار مبدأ حواله در ERP (انبار مرکزی)</summary>
        public int? SourceFacilityId { get; set; }
        /// <summary>PFA و مقدار به واحد پایه‌ی کالا (واحد قیمت snapshot)</summary>
        public List<CreateInvoiceLine> Lines { get; set; } = new();
        /// <summary>مشخصات اقلام بیرون از snapshot (کلید PFA؛ فقط وقتی قیمت دستی دارند)</summary>
        public Dictionary<int, InvoiceLineMeta> LineMeta { get; set; } = new();
    }

    public class InvoiceFilter
    {
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }
        public int? BranchId { get; set; }
        public string? Status { get; set; }
        /// <summary>goods / staff_meal / center_consumption؛ null = همه</summary>
        public string? Kind { get; set; }
    }

    public class PickerItem
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string CategoryTitle { get; set; } = string.Empty;
        /// <summary>موجودی به واحد قیمت</summary>
        public decimal Stock { get; set; }
        public decimal ErpStock { get; set; }
        public string ErpUnit { get; set; } = string.Empty;
        /// <summary>بهای واحد (ریال) به روش انتخابی؛ null = قیمت ندارد</summary>
        public decimal? Price { get; set; }
        public bool Incomplete { get; set; }
        public bool Selectable { get; set; }
        public string? Reason { get; set; }
        /// <summary>منبع قیمت: snapshot / manual_item؛ null = قیمت ندارد</summary>
        public string? PriceSource { get; set; }
        /// <summary>در snapshot روز مبنا هست (برای «فقط این فاکتور» لازم است؛ وگرنه قیمت باید برای کالا ذخیره شود)</summary>
        public bool InSnapshot { get; set; }
        /// <summary>«قیمت دستی — فقط این فاکتور» ممکن است: در snapshot هست، یا عنوان و واحد از قیمت دستی کالا / کاتالوگ ERP معلوم است</summary>
        public bool LineAllowed { get; set; }
        /// <summary>کالای بیرون از snapshot: واحد پایه‌ی کالا از کاتالوگ ERP (واحد قیمت دستی)؛ null = نامعلوم یا در snapshot</summary>
        public string? CatalogUnit { get; set; }
    }

    public class PickerResult
    {
        public int SnapshotId { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;
        public List<PickerItem> Items { get; set; } = new();
    }

    public interface IInvoiceService
    {
        Task<Invoice> CreateAsync(CreateInvoiceRequest request, string createdBy, CancellationToken ct = default);
        Task<Invoice> CreateFromTransferAsync(TransferInvoiceDraft draft, string createdBy, CancellationToken ct = default);
        Task<Invoice> CancelAsync(int id, string? reason, string cancelledBy, CancellationToken ct = default);
        Task<Invoice?> GetAsync(int id, CancellationToken ct = default);
        IQueryable<Invoice> Query(InvoiceFilter filter);
        Task<PickerResult> PickerAsync(DateOnly sendDate, DateOnly priceDate, string method, CancellationToken ct = default);
    }

    /// <summary>
    /// صدور، ابطال و جستجوی فاکتورهای شعب. بهای واحد هر قلم از ردیف snapshot انتخابی کپی می‌شود و جمع‌ها روی سرور محاسبه می‌شوند
    /// (مقادیر قیمت/جمعِ کلاینت نادیده گرفته می‌شوند). هیچ‌چیز به ERP نوشته نمی‌شود.
    /// </summary>
    public class InvoiceService : IInvoiceService
    {
        public const int MaxLines = 300;
        public const int MaxNoteLength = 1000;
        public const int MaxReasonLength = 500;
        internal const int MaxNumberAttempts = 3;
        /// <summary>سقف «٪ افزایش» هر قلم</summary>
        public const decimal MaxMarkupPct = 1000m;
        public const string MarkupRangeMessage = "درصد افزایش باید عددی بین ۰ تا ۱۰۰۰ باشد.";

        private readonly AppDbContext _db;
        private readonly ICentralStockService _stock;
        private readonly ISettingsService? _settings;
        private readonly IErpClientFactory? _factory;

        /// <param name="settings">اختیاری: کاتالوگ کالای ERP برای «قیمت دستی — فقط این فاکتور» کالای بیرون از snapshot</param>
        public InvoiceService(AppDbContext db, ICentralStockService stock, ISettingsService? settings = null, IErpClientFactory? factory = null)
        {
            _db = db;
            _stock = stock;
            _settings = settings;
            _factory = factory;
        }

        /// <summary>
        /// مشخصات کالاها از کاتالوگ ERP (کد، عنوان، واحد پایه، نوع). فقط PFAهایی که عنوان و واحد دارند برگردانده می‌شوند.
        /// ERP تنظیم نشده یا خطا: throwOnError → InvoiceException (502)، وگرنه null.
        /// </summary>
        private async Task<Dictionary<int, InvoiceLineMeta>?> ErpMetaAsync(IReadOnlyCollection<int> pfaIds, bool throwOnError, CancellationToken ct)
        {
            if (pfaIds.Count == 0) return new Dictionary<int, InvoiceLineMeta>();
            const string fail = "مشخصات کالا (عنوان و واحد) از ERP خوانده نشد؛ فاکتور ذخیره نشد. ";
            if (_settings == null || _factory == null)
                return throwOnError ? throw new InvoiceException(fail + "اتصال ERP در دسترس نیست.", 502) : null;
            try
            {
                var connection = _settings.GetConnection(await _settings.GetAsync(ct));
                if (connection == null)
                    return throwOnError ? throw new InvoiceException(fail + "اتصال ERP در «تنظیمات و اتصال» کامل نشده است.", 502) : null;
                var catalog = await ManualPriceService.ErpCatalogAsync(_factory.CreateReader(connection), ct);
                return pfaIds.Distinct().Where(id => catalog.TryGetValue(id, out var c) && c.Title.Length > 0 && c.Unit.Length > 0)
                    .ToDictionary(id => id, id =>
                    {
                        var c = catalog[id];
                        return new InvoiceLineMeta { Code = c.Code, Title = c.Title, Unit = c.Unit, Kind = c.Kind };
                    });
            }
            catch (InvoiceException) { throw; }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                if (!throwOnError) return null;
                var why = ex is ErpException or AggregateException or HttpRequestException ? Pricing.PricingRunService.DescribeError(ex) : ex.Message;
                throw new InvoiceException(fail + why, 502);
            }
        }

        /// <summary>امروزِ تهران (قابل تعویض در تست)</summary>
        internal Func<DateOnly> Today { get; set; } = TehranTime.Today;

        /// <summary>فقط تست: بعد از تعیین شماره و پیش از درج صدا زده می‌شود (شبیه‌سازی ذخیره‌ی هم‌زمان).</summary>
        internal Func<string, Task>? BeforeInsertForTest { get; set; }

        public async Task<Invoice> CreateAsync(CreateInvoiceRequest r, string createdBy, CancellationToken ct = default)
        {
            var sendDate = ParseDate(r.SendDate, "تاریخ ارسال");
            var priceDate = ParseDate(r.PriceDate, "روز مبنای قیمت");
            var method = (r.Method ?? "").Trim();
            if (!InvoiceMethods.IsValid(method)) throw new InvoiceException("روش قیمت‌گذاری باید «آخرین قیمت خرید» یا «میانگین متحرک» باشد.");
            var note = (r.Note ?? "").Trim();
            if (note.Length > MaxNoteLength) throw new InvoiceException($"توضیحات حداکثر {MaxNoteLength} کاراکتر باشد.");
            var kind = string.IsNullOrWhiteSpace(r.Kind) ? InvoiceKinds.Goods : r.Kind.Trim();
            // فاکتور دستی فقط برای شعبه: کالا یا غذای پرسنلی (برآورد مصرف مرکز فقط از حواله‌ی ERP)
            if (kind != InvoiceKinds.Goods && kind != InvoiceKinds.StaffMeal) throw new InvoiceException("نوع فاکتور دستی باید «کالا» یا «غذای پرسنلی» باشد.");

            var branch = await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == r.BranchId, ct);
            if (branch == null || !branch.IsActive) throw new InvoiceException("شعبه‌ی گیرنده معتبر نیست.");

            var snapshot = await _db.PriceSnapshots.AsNoTracking().Include(s => s.Items)
                .FirstOrDefaultAsync(s => s.PriceDate == priceDate, ct)
                ?? throw new InvoiceException("برای روز " + TehranTime.ToJalali(priceDate) + " قیمتی ذخیره نشده است.");
            var prices = snapshot.Items.GroupBy(i => i.PfaId).ToDictionary(g => g.Key, g => g.First());

            // قلم با مقدار خالی یا ≤ ۰ نادیده گرفته می‌شود
            var input = (r.Lines ?? new List<CreateInvoiceLine>())
                .Where(l => l != null)
                .Select(l => new { l.PfaId, Qty = Math.Round(l.Qty ?? 0, 3, MidpointRounding.AwayFromZero), Markup = l.MarkupPct ?? 0, Override = l.UnitPrice })
                .Where(l => l.Qty > 0)
                .ToList();
            if (input.Count == 0) throw new InvoiceException("حداقل یک قلم با مقدار بیشتر از صفر وارد کنید.");
            if (input.Count > MaxLines) throw new InvoiceException($"هر فاکتور حداکثر {MaxLines} قلم دارد.");
            foreach (var l in input) ValidateMarkup(l.Markup);
            foreach (var l in input.Where(l => l.Override != null)) ManualPriceService.ValidatePrice(l.Override);

            // هر کالا فقط یک ردیف
            var duplicate = input.GroupBy(l => l.PfaId).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
            {
                var name = prices.TryGetValue(duplicate.Key, out var d) ? "«" + d.Title + "»" : "#" + duplicate.Key;
                throw new InvoiceException($"کالای {name} بیش از یک‌بار در فاکتور آمده است؛ مقدارها را در یک ردیف وارد کنید.");
            }

            // قیمت دستی کالا: مؤثر در روز مبنای قیمت
            var manual = await ManualPriceService.ResolveAsync(_db, input.Select(l => l.PfaId), priceDate, ct);
            // «فقط این فاکتور» برای کالای بیرون از snapshot و بدون قیمت دستی کالا: مشخصات از کاتالوگ ERP (خطای ERP = بدون فاکتور)
            var needMeta = input.Where(l => l.Override != null && !prices.ContainsKey(l.PfaId) && !manual.ContainsKey(l.PfaId)).Select(l => l.PfaId).ToList();
            var meta = await ErpMetaAsync(needMeta, throwOnError: true, ct);
            var lines = BuildLines(prices, manual, input.Select(l => (l.PfaId, l.Qty, l.Markup, l.Override)), method, priceDate, meta);

            // موجودی فقط برای اطلاع ذخیره می‌شود (هیچ سقفی ندارد)؛ اگر ERP جواب ندهد صدور متوقف می‌شود
            var stock = await _stock.GetAsync(sendDate, ct);
            foreach (var line in lines)
                line.StockAtIssue = stock.Items.TryGetValue(line.PfaId, out var s) ? Math.Round(s.Qty, 3, MidpointRounding.AwayFromZero) : null;

            var issueDate = Today();
            var invoice = new Invoice
            {
                IssueDate = issueDate,
                SendDate = sendDate,
                BranchId = branch.Id,
                BranchTitle = branch.Title,
                PriceSnapshotId = snapshot.Id,
                PriceDate = snapshot.PriceDate,
                Method = method,
                Note = note,
                Total = lines.Sum(x => x.LineTotal),
                Status = InvoiceStatuses.Active,
                CreatedBy = createdBy,
                CreatedAt = DateTime.UtcNow,
                Source = InvoiceSources.Manual,
                Kind = kind,
                Lines = lines
            };

            return await SaveWithNumberAsync(invoice, ct);
        }

        /// <summary>
        /// فاکتور از حواله‌ی انتقال ERP: مقدارها از قبل به واحد پایه‌ی کالا (واحد قیمت snapshot) تبدیل شده‌اند.
        /// همان قیمت‌گذاری snapshot، گرد کردن، علامت «ناقص» و شماره‌گذاری فاکتور دستی؛ موجودی انبار خوانده نمی‌شود (StockAtIssue = null).
        /// اگر حواله فاکتور فعال داشته باشد، 409.
        /// </summary>
        public async Task<Invoice> CreateFromTransferAsync(TransferInvoiceDraft d, string createdBy, CancellationToken ct = default)
        {
            if (!InvoiceMethods.IsValid(d.Method)) throw new InvoiceException("روش قیمت‌گذاری باید «آخرین قیمت خرید» یا «میانگین متحرک» باشد.");
            if (d.ErpIssuanceId <= 0) throw new InvoiceException("شناسه‌ی حواله معتبر نیست.");

            if (!InvoiceKinds.IsValid(d.Kind)) throw new InvoiceException("نوع فاکتور معتبر نیست.");
            // برآورد مصرف مرکز: بدون شعبه (گیرنده «مرکز») و بدون ٪ افزایش؛ فاکتور شعبه: شعبه‌ی فعال لازم است
            var center = d.Kind == InvoiceKinds.CenterConsumption;
            Branch? branch = null;
            if (!center)
            {
                branch = await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == d.BranchId, ct);
                if (branch == null || !branch.IsActive) throw new InvoiceException("شعبه‌ی گیرنده معتبر نیست.");
            }

            var snapshot = await _db.PriceSnapshots.AsNoTracking().Include(s => s.Items)
                .FirstOrDefaultAsync(s => s.PriceDate == d.PriceDate, ct)
                ?? throw new InvoiceException("برای روز " + TehranTime.ToJalali(d.PriceDate) + " قیمتی ذخیره نشده است.");
            var prices = snapshot.Items.GroupBy(i => i.PfaId).ToDictionary(g => g.Key, g => g.First());

            var input = d.Lines.Select(l => (l.PfaId, Qty: Math.Round(l.Qty ?? 0, 3, MidpointRounding.AwayFromZero), Markup: center ? 0m : l.MarkupPct ?? 0, Override: l.UnitPrice)).ToList();
            if (input.Count == 0 || input.Any(l => l.Qty <= 0)) throw new InvoiceException("حواله قلم معتبری با مقدار بیشتر از صفر ندارد.");
            foreach (var l in input) ValidateMarkup(l.Markup);
            foreach (var l in input.Where(l => l.Override != null)) ManualPriceService.ValidatePrice(l.Override);
            if (input.Count > MaxLines) throw new InvoiceException($"هر فاکتور حداکثر {MaxLines} قلم دارد.");
            if (input.GroupBy(l => l.PfaId).Any(g => g.Count() > 1)) throw new InvoiceException("کالای تکراری در اقلام حواله.");

            if (await HasActiveTransferInvoiceAsync(d.ErpIssuanceId, ct))
                throw new InvoiceException("حواله‌ی " + d.ErpReferenceNo + " قبلاً فاکتور فعال دارد.", 409);

            // قیمت دستی کالا: مؤثر در روز حواله (روز snapshot ممکن است روز قبل‌تر باشد؛ قیمت دستی از روز خود حواله)
            var manual = await ManualPriceService.ResolveAsync(_db, input.Select(l => l.PfaId), ManualPriceDateOf(d), ct);
            var lines = BuildLines(prices, manual, input, d.Method, d.PriceDate, d.LineMeta);
            foreach (var line in lines) line.StockAtIssue = null;

            var note = (d.Note ?? "").Trim();
            if (note.Length > MaxNoteLength) note = note[..MaxNoteLength];

            var invoice = new Invoice
            {
                IssueDate = Today(),
                SendDate = d.SendDate,
                BranchId = branch?.Id,
                BranchTitle = branch?.Title ?? InvoiceKinds.CenterTitle,
                Kind = d.Kind,
                PriceSnapshotId = snapshot.Id,
                PriceDate = snapshot.PriceDate,
                Method = d.Method,
                Note = note,
                Total = lines.Sum(x => x.LineTotal),
                Status = InvoiceStatuses.Active,
                CreatedBy = createdBy,
                CreatedAt = DateTime.UtcNow,
                Source = InvoiceSources.Transfer,
                ErpIssuanceId = d.ErpIssuanceId,
                ErpSourceFacilityId = d.SourceFacilityId,
                ErpReferenceNo = Trunc(d.ErpReferenceNo, 100),
                PriceWarning = Trunc(d.PriceWarning, 500),
                Lines = lines
            };

            return await SaveWithNumberAsync(invoice, ct);
        }

        private Task<bool> HasActiveTransferInvoiceAsync(int erpIssuanceId, CancellationToken ct)
            => _db.Invoices.AsNoTracking().AnyAsync(i => i.ErpIssuanceId == erpIssuanceId && i.Status == InvoiceStatuses.Active, ct);

        private static string? Trunc(string? s, int max)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            return s.Length > max ? s[..max] : s;
        }

        /// <summary>
        /// اقلام فاکتور. بهای پایه با تقدم: قیمت دستی همان قلم (override) ← قیمت دستی کالا (manual) ← snapshot به روش انتخابی.
        /// UnitPrice = round(BaseUnitPrice × (1 + MarkupPct/100)) به ریال، LineTotal = round(UnitPrice × Qty) به ریال، Incomplete فقط از ردیف snapshot.
        /// مشخصات کالا: snapshot ← meta (سطر حواله/کالای ERP) ← ردیف قیمت دستی؛ عنوان یا واحد نامشخص → 400.
        /// کالای بیرون از snapshot بدون قیمت دستی، یا بدون قیمت به این روش → InvoiceException (400) با نام کالا.
        /// </summary>
        internal static List<InvoiceLine> BuildLines(IReadOnlyDictionary<int, PriceSnapshotItem> prices,
            IReadOnlyDictionary<int, ManualItemPrice> manual,
            IEnumerable<(int PfaId, decimal Qty, decimal MarkupPct, decimal? Override)> input, string method, DateOnly priceDate,
            IReadOnlyDictionary<int, InvoiceLineMeta>? meta = null)
        {
            var methodLabel = InvoiceMethods.Label(method);
            var priceDay = TehranTime.ToJalali(priceDate);
            var lines = new List<InvoiceLine>();
            foreach (var l in input)
            {
                prices.TryGetValue(l.PfaId, out var item);
                manual.TryGetValue(l.PfaId, out var man);
                InvoiceLineMeta? m = null;
                meta?.TryGetValue(l.PfaId, out m);
                if (item == null && man == null && l.Override == null)
                    throw new InvoiceException($"کالای #{l.PfaId} در قیمت‌های روز {priceDay} نیست.");
                var resolved = ResolvePrice(item, man, l.Override, method);
                if (resolved == null)
                    throw new InvoiceException($"«{item?.Title ?? m?.Title ?? ("#" + l.PfaId)}» با روش {methodLabel} در قیمت‌های روز {priceDay} قیمت ندارد.");

                // کالای snapshot: مشخصات همان ردیف (مثل قبل)؛ بیرون از snapshot: سطر حواله/کالای ERP، وگرنه ردیف قیمت دستی
                var title = item != null ? item.Title : FirstText(m?.Title, man?.Title);
                var unit = item != null ? item.Unit : FirstText(m?.Unit, man?.Unit);
                if (title == null || unit == null)
                    throw new InvoiceException(UnknownMetaReason(l.PfaId, title));

                ValidateMarkup(l.MarkupPct);
                var basePrice = resolved.Value.Price;
                var finalPrice = MarkupPriceOf(basePrice, l.MarkupPct);

                lines.Add(new InvoiceLine
                {
                    RowNo = lines.Count + 1,
                    PfaId = l.PfaId,
                    Code = item != null ? item.Code : FirstText(m?.Code, man?.Code) ?? string.Empty,
                    Title = title,
                    Kind = item != null ? item.Kind : FirstText(m?.Kind) ?? string.Empty,
                    Unit = unit,
                    Qty = l.Qty,
                    BaseUnitPrice = basePrice,
                    MarkupPct = l.MarkupPct,
                    UnitPrice = finalPrice,
                    LineTotal = LineTotalOf(finalPrice, l.Qty),
                    Incomplete = resolved.Value.Incomplete,
                    PriceSource = resolved.Value.Source,
                    ManualPriceId = resolved.Value.ManualPriceId
                });
            }
            return lines;
        }

        /// <summary>«واحد/عنوان نامشخص»: کالای بیرون از snapshot که نه سطر ERP و نه ردیف قیمت دستی عنوان/واحد پایه‌اش را دارد</summary>
        internal static string UnknownMetaReason(int pfaId, string? title)
            => $"واحد/عنوان نامشخص برای «{title ?? ("#" + pfaId)}»: کالا در قیمت‌های ذخیره‌شده نیست؛ قیمت دستی را برای کالا (با عنوان و واحد) ذخیره کنید.";

        private static string? FirstText(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        /// <summary>بهای پایه‌ی یک قلم با تقدم قیمت دستی قلم ← قیمت دستی کالا ← snapshot؛ null = قیمت ندارد.</summary>
        internal static (decimal Price, string Source, int? ManualPriceId, bool Incomplete)? ResolvePrice(
            PriceSnapshotItem? snap, ManualItemPrice? manual, decimal? lineOverride, string method)
        {
            if (lineOverride is decimal o) return (ManualPriceService.Normalize(o), InvoicePriceSources.ManualLine, null, false);
            if (manual != null) return (manual.UnitPrice, InvoicePriceSources.ManualItem, manual.Id, false);
            if (snap != null && UnitPriceOf(snap, method) is decimal p) return (p, InvoicePriceSources.Snapshot, null, IncompleteOf(snap, method));
            return null;
        }

        /// <summary>روز اعمال قیمت دستی کالا برای فاکتور حواله: روز خود حواله (SendDate)</summary>
        internal static DateOnly ManualPriceDateOf(TransferInvoiceDraft d) => d.SendDate == default ? d.PriceDate : d.SendDate;

        internal static decimal? UnitPriceOf(PriceSnapshotItem item, string method) => method == InvoiceMethods.Last ? item.LastPrice : item.AvgPrice;

        internal static bool IncompleteOf(PriceSnapshotItem item, string method) => InvoiceMethods.IncompleteFlag(method, item.IncompleteLast, item.IncompleteAvg);

        internal static decimal LineTotalOf(decimal unitPrice, decimal qty) => Math.Round(unitPrice * qty, 0, MidpointRounding.AwayFromZero);

        /// <summary>بهای واحد نهایی = round(بهای پایه × (۱ + درصد/۱۰۰)) به ریال، با همان گرد کردن قیمت‌های snapshot (بدون اعشار، AwayFromZero)</summary>
        internal static decimal MarkupPriceOf(decimal basePrice, decimal markupPct)
            => markupPct == 0 ? basePrice : Math.Round(basePrice * (1m + markupPct / 100m), 0, MidpointRounding.AwayFromZero);

        public static bool IsValidMarkup(decimal pct) => pct >= 0 && pct <= MaxMarkupPct;

        internal static void ValidateMarkup(decimal pct)
        {
            if (!IsValidMarkup(pct)) throw new InvoiceException(MarkupRangeMessage);
        }

        /// <summary>
        /// فاکتور دستی: «٪ افزایش» خالی = پیش‌فرض تنظیمات؛ نقشی که درصد را نمی‌بیند (انبار) نمی‌تواند تعیین کند و پیش‌فرض می‌گیرد.
        /// </summary>
        internal static void ApplyMarkupPolicy(IEnumerable<CreateInvoiceLine>? lines, decimal defaultPct, bool canSetMarkup)
        {
            foreach (var l in lines ?? Enumerable.Empty<CreateInvoiceLine>())
            {
                if (l == null) continue;
                if (!canSetMarkup || l.MarkupPct == null) l.MarkupPct = defaultPct;
            }
        }

        /// <summary>شماره‌ی yyMMdd-NNN با تلاش دوباره روی تصادم شماره (ایندکس یکتای Number).</summary>
        private async Task<Invoice> SaveWithNumberAsync(Invoice invoice, CancellationToken ct)
        {
            var lines = invoice.Lines;
            // هر نوع شمارنده‌ی روزانه‌ی خودش را دارد: 050712-001 (کالا)، SM-050712-001، CC-050712-001
            var prefix = InvoiceKinds.NumberPrefix(invoice.Kind) + NumberPrefix(invoice.IssueDate);
            for (var attempt = 1; attempt <= MaxNumberAttempts; attempt++)
            {
                invoice.Number = await NextNumberAsync(prefix, ct);
                if (BeforeInsertForTest != null) await BeforeInsertForTest(invoice.Number);

                _db.Invoices.Add(invoice);
                try
                {
                    // سرفاکتور و اقلام در یک تراکنش درج می‌شوند؛ ایندکس یکتای Number جلوی شماره‌ی تکراری را می‌گیرد
                    await _db.SaveChangesAsync(ct);
                    return invoice;
                }
                catch (DbUpdateException)
                {
                    _db.ChangeTracker.Clear();
                    invoice.Id = 0;
                    foreach (var line in lines) { line.Id = 0; line.InvoiceId = 0; }
                    // حواله‌ای که هم‌زمان فاکتور فعال گرفت (ایندکس یکتای ErpIssuanceId): تکرار ساخته نمی‌شود
                    if (invoice.ErpIssuanceId is int issuanceId && await HasActiveTransferInvoiceAsync(issuanceId, ct))
                        throw new InvoiceException("حواله‌ی " + invoice.ErpReferenceNo + " هم‌زمان فاکتور فعال گرفت.", 409);
                    // فقط تصادم شماره دوباره امتحان می‌شود؛ خطای دیگر بالا می‌رود
                    if (!await _db.Invoices.AsNoTracking().AnyAsync(i => i.Number == invoice.Number, ct)) throw;
                }
            }
            throw new InvoiceException("چند فاکتور هم‌زمان ذخیره شد و شماره‌ی یکتا گرفته نشد؛ دوباره «ذخیره» را بزنید.", 409);
        }

        /// <summary>«yyMMdd» تاریخ شمسی، مثل نمونه‌ی اولیه: ۱۴۰۵/۰۷/۱۲ ← 050712</summary>
        internal static string NumberPrefix(DateOnly issueDate)
        {
            var j = TehranTime.ToJalali(issueDate); // yyyy/MM/dd
            return j.Substring(2, 2) + j.Substring(5, 2) + j.Substring(8, 2);
        }

        private async Task<string> NextNumberAsync(string prefix, CancellationToken ct)
        {
            var start = prefix + "-";
            var existing = await _db.Invoices.AsNoTracking()
                .Where(i => i.Number.StartsWith(start))
                .Select(i => i.Number)
                .ToListAsync(ct);
            var max = 0;
            foreach (var n in existing)
            {
                if (int.TryParse(n.AsSpan(start.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var seq) && seq > max) max = seq;
            }
            return start + (max + 1).ToString("000", CultureInfo.InvariantCulture);
        }

        public async Task<Invoice> CancelAsync(int id, string? reason, string cancelledBy, CancellationToken ct = default)
        {
            var why = (reason ?? "").Trim();
            if (why.Length > MaxReasonLength) throw new InvoiceException($"دلیل ابطال حداکثر {MaxReasonLength} کاراکتر باشد.");

            var now = DateTime.UtcNow;
            // به‌روزرسانی شرطی: دو ابطال هم‌زمان فقط یکی موفق می‌شود
            var affected = await _db.Invoices
                .Where(i => i.Id == id && i.Status == InvoiceStatuses.Active)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.Status, InvoiceStatuses.Cancelled)
                    .SetProperty(i => i.CancelledBy, cancelledBy)
                    .SetProperty(i => i.CancelledAt, now)
                    .SetProperty(i => i.CancelReason, why), ct);

            var invoice = await GetAsync(id, ct) ?? throw new InvoiceException("فاکتور پیدا نشد.", 404);
            if (affected == 0) throw new InvoiceException("فاکتور " + invoice.Number + " قبلاً باطل شده است.", 409);
            return invoice;
        }

        public Task<Invoice?> GetAsync(int id, CancellationToken ct = default)
            => _db.Invoices.AsNoTracking().Include(i => i.Lines.OrderBy(l => l.RowNo)).FirstOrDefaultAsync(i => i.Id == id, ct);

        public IQueryable<Invoice> Query(InvoiceFilter f)
        {
            var q = _db.Invoices.AsNoTracking();
            if (f.From != null) q = q.Where(i => i.SendDate >= f.From);
            if (f.To != null) q = q.Where(i => i.SendDate <= f.To);
            if (f.BranchId != null) q = q.Where(i => i.BranchId == f.BranchId);
            if (!string.IsNullOrWhiteSpace(f.Status)) q = q.Where(i => i.Status == f.Status);
            if (!string.IsNullOrWhiteSpace(f.Kind))
            {
                // یک نوع یا چند نوع با کاما (صفحه‌ی «غذای پرسنلی»: staff_meal,center_consumption)
                var kinds = f.Kind.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                q = q.Where(i => kinds.Contains(i.Kind));
            }
            return q.OrderByDescending(i => i.IssueDate).ThenByDescending(i => i.Number);
        }

        public async Task<PickerResult> PickerAsync(DateOnly sendDate, DateOnly priceDate, string method, CancellationToken ct = default)
        {
            if (!InvoiceMethods.IsValid(method)) throw new InvoiceException("روش قیمت‌گذاری معتبر نیست.");
            var snapshot = await _db.PriceSnapshots.AsNoTracking().Include(s => s.Items)
                .FirstOrDefaultAsync(s => s.PriceDate == priceDate, ct)
                ?? throw new InvoiceException("برای روز " + TehranTime.ToJalali(priceDate) + " قیمتی ذخیره نشده است.", 404);
            var prices = snapshot.Items.GroupBy(i => i.PfaId).ToDictionary(g => g.Key, g => g.First());

            var stock = await _stock.GetAsync(sendDate, ct);
            var inStock = stock.Items.Values.Where(x => x.ErpQty > 0).ToList();
            // قیمت دستی کالا (مؤثر در روز مبنا، مثل صدور) بر snapshot مقدم است و کالای بدون قیمت را قابل انتخاب می‌کند
            var manual = await ManualPriceService.ResolveAsync(_db, inStock.Select(x => x.PfaId), priceDate, ct);
            // کالای بیرون از snapshot و بدون قیمت دستی: عنوان/واحد از کاتالوگ ERP تا «فقط این فاکتور» ممکن شود (خطای ERP: فقط ممکن نمی‌شود)
            var catalog = await ErpMetaAsync(inStock.Where(x => !prices.ContainsKey(x.PfaId) && !manual.ContainsKey(x.PfaId)).Select(x => x.PfaId).ToList(), throwOnError: false, ct)
                ?? new Dictionary<int, InvoiceLineMeta>();
            var items = new List<PickerItem>();
            foreach (var s in inStock)
            {
                prices.TryGetValue(s.PfaId, out var p);
                manual.TryGetValue(s.PfaId, out var man);
                var resolved = ResolvePrice(p, man, null, method);
                // کالای بیرون از snapshot: عنوان و واحد از ردیف قیمت دستی (بدون واحد = «واحد/عنوان نامشخص»)
                var unknownMeta = p == null && man != null && (string.IsNullOrWhiteSpace(man.Unit) || string.IsNullOrWhiteSpace(man.Title));
                var price = unknownMeta ? null : resolved?.Price;
                items.Add(new PickerItem
                {
                    PfaId = s.PfaId,
                    Code = p?.Code ?? FirstText(man?.Code) ?? string.Empty,
                    Title = p?.Title ?? FirstText(man?.Title) ?? s.Title,
                    Kind = p?.Kind ?? string.Empty,
                    Unit = p?.Unit ?? FirstText(man?.Unit) ?? s.ErpUnit,
                    CategoryTitle = s.CategoryTitle,
                    Stock = s.Qty,
                    ErpStock = s.ErpQty,
                    ErpUnit = s.ErpUnit,
                    Price = price,
                    Incomplete = price != null && resolved!.Value.Incomplete,
                    Selectable = price != null,
                    PriceSource = price == null ? null : resolved!.Value.Source,
                    InSnapshot = p != null,
                    LineAllowed = p != null || (man != null && !unknownMeta) || catalog.ContainsKey(s.PfaId),
                    CatalogUnit = catalog.TryGetValue(s.PfaId, out var cat) ? cat.Unit : null,
                    Reason = unknownMeta ? UnknownMetaReason(s.PfaId, FirstText(man?.Title))
                        : price != null ? null
                        : p == null ? "در قیمت‌های این روز نیست" : "با این روش قیمت ندارد"
                });
            }

            return new PickerResult
            {
                SnapshotId = snapshot.Id,
                FacilityTitle = stock.FacilityTitle,
                Items = items
                    .OrderBy(i => i.Selectable ? 0 : 1)
                    .ThenBy(i => i.Kind == "semi" ? 0 : i.Kind == "final" ? 1 : i.Kind == "raw" ? 2 : 3)
                    .ThenBy(i => i.Code, StringComparer.Ordinal)
                    .ThenBy(i => i.Title, StringComparer.Ordinal)
                    .ToList()
            };
        }

        internal static DateOnly ParseDate(string? s, string label)
        {
            if (string.IsNullOrWhiteSpace(s) ||
                !DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                throw new InvoiceException(label + " معتبر نیست.");
            return d;
        }
    }
}
