using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Invoices
{
    public class CreateConsolidatedInvoiceRequest
    {
        public int BranchId { get; set; }
        /// <summary>goods / staff_meal</summary>
        public string? Kind { get; set; }
        /// <summary>day / week</summary>
        public string? PeriodType { get; set; }
        /// <summary>یک روز از بازه، yyyy-MM-dd (هفتگی: هفته‌ی شنبه تا جمعه‌ی شامل این روز)</summary>
        public string? Date { get; set; }
        /// <summary>فاکتورهای تیک‌خورده؛ null = همه‌ی فاکتورهای آزاد بازه</summary>
        public List<int>? InvoiceIds { get; set; }
    }

    public class ConsolidatedPreviewInvoice
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateOnly SendDate { get; set; }
        public decimal Total { get; set; }
        public int LineCount { get; set; }
        public string Source { get; set; } = string.Empty;
        public string? ErpReferenceNo { get; set; }
        /// <summary>فاکتور تجمیعیِ فعالِ هم‌نوعِ این پیش‌نمایش (روزانه/هفتگی/ماهانه) که این فاکتور در آن است؛ null = آزاد برای این نوع</summary>
        public int? ConsolidatedId { get; set; }
        public string? ConsolidatedNumber { get; set; }
        public bool Selectable => ConsolidatedId == null;
        /// <summary>همه‌ی فاکتورهای تجمیعیِ فعالِ این فاکتور (هر نوع دوره؛ نوع‌های دیگر فقط برای اطلاع)</summary>
        public List<ConsolidatedMembership> Consolidations { get; set; } = new();
    }

    /// <summary>یک فاکتور تجمیعیِ فعال که فاکتور مبدأ در آن است</summary>
    public record ConsolidatedMembership(int Id, string Number, string PeriodType)
    {
        public string PeriodLabel => ConsolidatedPeriodTypes.Label(PeriodType);
    }

    public class ConsolidatedPreview
    {
        public int BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string PeriodType { get; set; } = string.Empty;
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public List<ConsolidatedPreviewInvoice> Invoices { get; set; } = new();
    }

    public class ConsolidatedInvoiceFilter
    {
        /// <summary>بازه‌ی فاکتور تجمیعی با [From, To] هم‌پوشانی دارد</summary>
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }
        public int? BranchId { get; set; }
        public string? Status { get; set; }
        public string? Kind { get; set; }
    }

    public interface IConsolidatedInvoiceService
    {
        Task<ConsolidatedPreview> PreviewAsync(int branchId, string? kind, string? periodType, string? date, CancellationToken ct = default);
        Task<ConsolidatedInvoice> CreateAsync(CreateConsolidatedInvoiceRequest request, string createdBy, CancellationToken ct = default);
        Task<ConsolidatedInvoice> CancelAsync(int id, string? reason, string cancelledBy, CancellationToken ct = default);
        Task<ConsolidatedInvoice?> GetAsync(int id, CancellationToken ct = default);
        IQueryable<ConsolidatedInvoice> Query(ConsolidatedInvoiceFilter filter);
        /// <summary>شماره‌ی فاکتورهای مبدأیی که بعد از صدور باطل شده‌اند (هشدار «فاکتور n لغو شده است»)</summary>
        Task<List<string>> CancelledMembersAsync(int consolidatedId, CancellationToken ct = default);
        /// <summary>فاکتور → فاکتور تجمیعیِ فعالِ همین نوع دوره (day/week/month) که در آن است</summary>
        Task<Dictionary<int, (int Id, string Number)>> ActiveMembershipAsync(IReadOnlyCollection<int> invoiceIds, string periodType, CancellationToken ct = default);
        /// <summary>فاکتور → همه‌ی فاکتورهای تجمیعیِ فعالی که در آن است (روزانه، هفتگی، ماهانه)</summary>
        Task<Dictionary<int, List<ConsolidatedMembership>>> ActiveMembershipsAsync(IReadOnlyCollection<int> invoiceIds, CancellationToken ct = default);
    }

    /// <summary>
    /// «فاکتور تجمیعی»: جمع فاکتورهای فعال یک شعبه و یک نوع در یک روز یا یک هفته‌ی شمسی (شنبه تا جمعه) در یک سند جدا.
    /// فاکتورهای مبدأ تغییر نمی‌کنند، چیزی به ERP نوشته نمی‌شود و گزارش‌ها همچنان فقط Invoices را می‌خوانند.
    /// </summary>
    public class ConsolidatedInvoiceService : IConsolidatedInvoiceService
    {
        public const string NumberPrefixTag = "TJ-";
        public const int MaxReasonLength = InvoiceService.MaxReasonLength;
        public const string NothingToMergeMessage = "فاکتوری برای تجمیع نیست";
        public const string StaleSelectionMessage = "فاکتورهای انتخاب‌شده تغییر کرده‌اند؛ پیش‌نمایش را دوباره بگیرید";
        internal static readonly DateOnly MinDate = new(2000, 1, 1);
        internal static readonly DateOnly MaxDate = new(2100, 12, 31);

        private readonly AppDbContext _db;

        public ConsolidatedInvoiceService(AppDbContext db) => _db = db;

        /// <summary>امروزِ تهران (قابل تعویض در تست)</summary>
        internal Func<DateOnly> Today { get; set; } = TehranTime.Today;

        /// <summary>فقط تست: بعد از تعیین شماره و پیش از درج صدا زده می‌شود (شبیه‌سازی صدور هم‌زمان).</summary>
        internal Func<string, Task>? BeforeInsertForTest { get; set; }

        /// <summary>بازه‌ی روزانه (همان روز)، هفتگی (شنبه تا جمعه‌ی شمسیِ شامل روز) یا ماهانه (اول تا آخر ماه شمسیِ شامل روز)</summary>
        public static (DateOnly From, DateOnly To) PeriodOf(string periodType, DateOnly date)
        {
            if (periodType == ConsolidatedPeriodTypes.Month)
            {
                var pc = new System.Globalization.PersianCalendar();
                var dt = date.ToDateTime(TimeOnly.MinValue);
                int y = pc.GetYear(dt), m = pc.GetMonth(dt);
                var first = DateOnly.FromDateTime(pc.ToDateTime(y, m, 1, 0, 0, 0, 0));
                return (first, first.AddDays(pc.GetDaysInMonth(y, m) - 1));
            }
            if (periodType != ConsolidatedPeriodTypes.Week) return (date, date);
            // شنبه = ۰ … جمعه = ۶
            var back = ((int)date.DayOfWeek + 1) % 7;
            var from = date.AddDays(-back);
            return (from, from.AddDays(6));
        }

        private async Task<(Branch Branch, string Kind, string PeriodType, DateOnly From, DateOnly To)> ResolveAsync(int branchId, string? kind, string? periodType, string? date, CancellationToken ct)
        {
            var k = (kind ?? "").Trim();
            if (k != InvoiceKinds.Goods && k != InvoiceKinds.StaffMeal)
                throw new InvoiceException("نوع فاکتور تجمیعی باید «کالا» یا «غذای پرسنلی» باشد.");
            var p = (periodType ?? "").Trim();
            if (!ConsolidatedPeriodTypes.IsValid(p)) throw new InvoiceException("دوره باید «روزانه»، «هفتگی» یا «ماهانه» باشد.");
            var d = InvoiceService.ParseDate(date, "تاریخ");
            // تاریخ نزدیک MinValue/MaxValue در محاسبه‌ی هفته AddDays را می‌شکند (۵۰۰)
            if (d < MinDate || d > MaxDate) throw new InvoiceException("تاریخ باید بین سال‌های ۲۰۰۰ تا ۲۱۰۰ میلادی باشد.");
            var branch = await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct)
                ?? throw new InvoiceException("شعبه معتبر نیست.");
            var (from, to) = PeriodOf(p, d);
            return (branch, k, p, from, to);
        }

        /// <summary>فاکتورهای فعال همان شعبه و نوع با تاریخ ارسال در بازه (باطل‌شده‌ها هرگز)</summary>
        private IQueryable<Invoice> Candidates(int branchId, string kind, DateOnly from, DateOnly to)
            => _db.Invoices.AsNoTracking()
                .Where(i => i.BranchId == branchId && i.Kind == kind && i.Status == InvoiceStatuses.Active && i.SendDate >= from && i.SendDate <= to);

        public async Task<ConsolidatedPreview> PreviewAsync(int branchId, string? kind, string? periodType, string? date, CancellationToken ct = default)
        {
            var (branch, k, p, from, to) = await ResolveAsync(branchId, kind, periodType, date, ct);
            var rows = await Candidates(branch.Id, k, from, to)
                .OrderBy(i => i.SendDate).ThenBy(i => i.Number)
                .Select(i => new ConsolidatedPreviewInvoice
                {
                    Id = i.Id, Number = i.Number, SendDate = i.SendDate, Total = i.Total, LineCount = i.Lines.Count,
                    Source = i.Source, ErpReferenceNo = i.ErpReferenceNo
                })
                .ToListAsync(ct);
            // «گرفته‌شده» فقط در تجمیعیِ فعالِ هم‌نوع؛ عضویت در نوع‌های دیگر فقط نمایش داده می‌شود
            var all = await ActiveMembershipsAsync(rows.Select(r => r.Id).ToList(), ct);
            foreach (var r in rows)
            {
                if (!all.TryGetValue(r.Id, out var list)) continue;
                r.Consolidations = list;
                var same = list.FirstOrDefault(m => m.PeriodType == p);
                if (same != null) { r.ConsolidatedId = same.Id; r.ConsolidatedNumber = same.Number; }
            }
            return new ConsolidatedPreview { BranchId = branch.Id, BranchTitle = branch.Title, Kind = k, PeriodType = p, From = from, To = to, Invoices = rows };
        }

        private static int PeriodRank(string? p) => p == ConsolidatedPeriodTypes.Day ? 0 : p == ConsolidatedPeriodTypes.Week ? 1 : p == ConsolidatedPeriodTypes.Month ? 2 : 3;

        public Task<Dictionary<int, List<ConsolidatedMembership>>> ActiveMembershipsAsync(IReadOnlyCollection<int> invoiceIds, CancellationToken ct = default)
            => MembershipsAsync(invoiceIds, null, ct);

        public async Task<Dictionary<int, (int Id, string Number)>> ActiveMembershipAsync(IReadOnlyCollection<int> invoiceIds, string periodType, CancellationToken ct = default)
            => (await MembershipsAsync(invoiceIds, periodType, ct)).ToDictionary(kv => kv.Key, kv => (kv.Value[0].Id, kv.Value[0].Number));

        /// <summary>عضویت‌های فعال (periodType = null: همه‌ی نوع‌ها)، به ترتیب روزانه، هفتگی، ماهانه و سپس شناسه</summary>
        private async Task<Dictionary<int, List<ConsolidatedMembership>>> MembershipsAsync(IReadOnlyCollection<int> invoiceIds, string? periodType, CancellationToken ct)
        {
            var result = new Dictionary<int, List<ConsolidatedMembership>>();
            if (invoiceIds.Count == 0) return result;
            // تکه‌تکه تا پارامترهای SQL از سقف نگذرند
            foreach (var chunk in invoiceIds.Distinct().Chunk(1000))
            {
                var ids = chunk.ToList();
                // نوع دوره‌ی عضو (همان نوع سرفاکتور؛ کلید ایندکس یکتای فعال)
                var q = from m in _db.ConsolidatedInvoiceMembers.AsNoTracking()
                        join c in _db.ConsolidatedInvoices.AsNoTracking() on m.ConsolidatedInvoiceId equals c.Id
                        where m.IsActive && ids.Contains(m.InvoiceId)
                        select new { m.InvoiceId, c.Id, c.Number, m.PeriodType };
                if (periodType != null) q = q.Where(x => x.PeriodType == periodType);
                var rows = await q.ToListAsync(ct);
                foreach (var g in rows.GroupBy(r => r.InvoiceId))
                    result[g.Key] = g.OrderBy(r => PeriodRank(r.PeriodType)).ThenBy(r => r.Id)
                        .Select(r => new ConsolidatedMembership(r.Id, r.Number, r.PeriodType)).ToList();
            }
            return result;
        }

        public async Task<ConsolidatedInvoice> CreateAsync(CreateConsolidatedInvoiceRequest r, string createdBy, CancellationToken ct = default)
        {
            r ??= new CreateConsolidatedInvoiceRequest();
            var (branch, k, p, from, to) = await ResolveAsync(r.BranchId, r.Kind, r.PeriodType, r.Date, ct);

            var candidates = await Candidates(branch.Id, k, from, to)
                .Include(i => i.Lines)
                .OrderBy(i => i.SendDate).ThenBy(i => i.Number)
                .ToListAsync(ct);
            // فقط عضویت فعال در تجمیعیِ هم‌نوع مانع است (روزانه → هفتگی → ماهانه مجاز؛ هر کدام مستقیم از فاکتورهای مبدأ)
            var taken = await ActiveMembershipAsync(candidates.Select(i => i.Id).ToList(), p, ct);

            List<Invoice> selected;
            if (r.InvoiceIds == null)
            {
                selected = candidates.Where(i => !taken.ContainsKey(i.Id)).ToList();
            }
            else
            {
                var ids = r.InvoiceIds.Distinct().ToList();
                var byId = candidates.ToDictionary(i => i.Id);
                var outside = ids.FirstOrDefault(id => !byId.ContainsKey(id));
                if (outside != 0 || ids.Contains(0))
                    throw new InvoiceException("فاکتور انتخاب‌شده فعال نیست یا به این شعبه، نوع و بازه تعلق ندارد؛ پیش‌نمایش را دوباره بگیرید.");
                var busy = ids.FirstOrDefault(id => taken.ContainsKey(id));
                if (busy != 0)
                    throw new InvoiceException("فاکتور " + byId[busy].Number + " قبلاً در فاکتور تجمیعی " + taken[busy].Number + " است.", 409);
                selected = candidates.Where(i => ids.Contains(i.Id)).ToList();
            }
            if (selected.Count == 0) throw new InvoiceException(NothingToMergeMessage);

            var lines = MergeLines(selected);
            var consolidated = new ConsolidatedInvoice
            {
                IssueDate = Today(),
                BranchId = branch.Id,
                BranchTitle = branch.Title,
                Kind = k,
                PeriodType = p,
                PeriodFrom = from,
                PeriodTo = to,
                Total = lines.Sum(l => l.LineTotal),
                InvoiceCount = selected.Count,
                Status = InvoiceStatuses.Active,
                CreatedBy = createdBy,
                CreatedAt = DateTime.UtcNow,
                Lines = lines,
                Members = selected.Select(i => new ConsolidatedInvoiceMember
                {
                    InvoiceId = i.Id, InvoiceNumber = i.Number, SendDate = i.SendDate, InvoiceTotal = i.Total,
                    ErpReferenceNo = i.ErpReferenceNo, IsActive = true, PeriodType = p
                }).ToList()
            };
            return await SaveWithNumberAsync(consolidated, ct);
        }

        /// <summary>
        /// ادغام اقلام: همان PfaId + واحد + بهای واحد نهایی → یک ردیف با جمع مقدار و جمع بهای کل؛ بهای واحد متفاوت ردیف جدا.
        /// ترتیب ردیف‌ها = اولین ظهور (فاکتورها به ترتیب تاریخ ارسال و شماره، اقلام به ترتیب ردیف).
        /// بهای پایه و ٪ افزایش (داخلی) فقط وقتی همه‌ی اقلام ادغام‌شده یکسان‌اند نگه داشته می‌شوند.
        /// </summary>
        internal static List<ConsolidatedInvoiceLine> MergeLines(IEnumerable<Invoice> invoices)
        {
            var result = new List<ConsolidatedInvoiceLine>();
            var index = new Dictionary<(int, string, decimal), ConsolidatedInvoiceLine>();
            foreach (var inv in invoices)
            {
                foreach (var l in inv.Lines.OrderBy(x => x.RowNo))
                {
                    var key = (l.PfaId, l.Unit ?? string.Empty, l.UnitPrice);
                    if (index.TryGetValue(key, out var m))
                    {
                        m.Qty += l.Qty;
                        m.LineTotal += l.LineTotal;
                        if (m.BaseUnitPrice != l.BaseUnitPrice) m.BaseUnitPrice = null;
                        if (m.MarkupPct != l.MarkupPct) m.MarkupPct = null;
                        continue;
                    }
                    m = new ConsolidatedInvoiceLine
                    {
                        RowNo = result.Count + 1,
                        PfaId = l.PfaId,
                        Code = l.Code,
                        Title = l.Title,
                        Kind = l.Kind,
                        Unit = l.Unit ?? string.Empty,
                        Qty = l.Qty,
                        UnitPrice = l.UnitPrice,
                        LineTotal = l.LineTotal,
                        BaseUnitPrice = l.BaseUnitPrice,
                        MarkupPct = l.MarkupPct
                    };
                    index[key] = m;
                    result.Add(m);
                }
            }
            return result;
        }

        /// <summary>شماره‌ی TJ-yyMMdd-NNN با تلاش دوباره روی تصادم شماره؛ فاکتوری که هم‌زمان تجمیع شد → 409.</summary>
        private async Task<ConsolidatedInvoice> SaveWithNumberAsync(ConsolidatedInvoice c, CancellationToken ct)
        {
            var lines = c.Lines;
            var members = c.Members;
            // نوع دوره‌ی عضو همیشه همان نوع سرفاکتور (کلید ایندکس یکتای فعال)
            foreach (var m in members) m.PeriodType = c.PeriodType;
            var prefix = NumberPrefixTag + InvoiceService.NumberPrefix(c.IssueDate);
            for (var attempt = 1; attempt <= InvoiceService.MaxNumberAttempts; attempt++)
            {
                c.Number = await NextNumberAsync(prefix, ct);
                if (BeforeInsertForTest != null) await BeforeInsertForTest(c.Number);

                DbUpdateException? clash = null;
                // Serializable: ابطال هم‌زمان فاکتور مبدأ تا پایان درج منتظر می‌ماند (یا پیش از آن دیده می‌شود)
                await using (var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct))
                {
                    try
                    {
                        // فاکتوری که بعد از خواندن نامزدها باطل شد، وارد فاکتور تجمیعی نمی‌شود
                        var ids = members.Select(m => m.InvoiceId).ToList();
                        var stillActive = await _db.Invoices.AsNoTracking().CountAsync(i => ids.Contains(i.Id) && i.Status == InvoiceStatuses.Active, ct);
                        if (stillActive != ids.Count) throw new InvoiceException(StaleSelectionMessage, 409);

                        // سرفاکتور، اقلام و اعضا در یک تراکنش؛ ایندکس یکتای Number و عضو فعال جلوی تکرار را می‌گیرند
                        _db.ConsolidatedInvoices.Add(c);
                        await _db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                        return c;
                    }
                    catch (DbUpdateException ex)
                    {
                        clash = ex;
                    }
                }
                if (clash != null)
                {
                    _db.ChangeTracker.Clear();
                    c.Id = 0;
                    foreach (var l in lines) { l.Id = 0; l.ConsolidatedInvoiceId = 0; }
                    foreach (var m in members) { m.Id = 0; m.ConsolidatedInvoiceId = 0; }
                    var taken = await ActiveMembershipAsync(members.Select(m => m.InvoiceId).ToList(), c.PeriodType, ct);
                    if (taken.Count > 0)
                    {
                        var first = members.First(m => taken.ContainsKey(m.InvoiceId));
                        throw new InvoiceException("فاکتور " + first.InvoiceNumber + " هم‌زمان در فاکتور تجمیعی " + taken[first.InvoiceId].Number + " قرار گرفت؛ پیش‌نمایش را دوباره بگیرید.", 409);
                    }
                    // فقط تصادم شماره دوباره امتحان می‌شود
                    if (!await _db.ConsolidatedInvoices.AsNoTracking().AnyAsync(x => x.Number == c.Number, ct))
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(clash).Throw();
                }
            }
            throw new InvoiceException("چند فاکتور تجمیعی هم‌زمان صادر شد و شماره‌ی یکتا گرفته نشد؛ دوباره «صدور» را بزنید.", 409);
        }

        private async Task<string> NextNumberAsync(string prefix, CancellationToken ct)
        {
            var start = prefix + "-";
            var existing = await _db.ConsolidatedInvoices.AsNoTracking()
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

        public async Task<ConsolidatedInvoice> CancelAsync(int id, string? reason, string cancelledBy, CancellationToken ct = default)
        {
            var why = (reason ?? "").Trim();
            if (why.Length > MaxReasonLength) throw new InvoiceException($"دلیل ابطال حداکثر {MaxReasonLength} کاراکتر باشد.");

            var now = DateTime.UtcNow;
            int affected;
            await using (var tx = await _db.Database.BeginTransactionAsync(ct))
            {
                // به‌روزرسانی شرطی: دو ابطال هم‌زمان فقط یکی موفق می‌شود
                affected = await _db.ConsolidatedInvoices
                    .Where(c => c.Id == id && c.Status == InvoiceStatuses.Active)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.Status, InvoiceStatuses.Cancelled)
                        .SetProperty(c => c.CancelledBy, cancelledBy)
                        .SetProperty(c => c.CancelledAt, now)
                        .SetProperty(c => c.CancelReason, why), ct);
                // فاکتورهای مبدأ آزاد می‌شوند
                if (affected > 0)
                    await _db.ConsolidatedInvoiceMembers
                        .Where(m => m.ConsolidatedInvoiceId == id)
                        .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsActive, false), ct);
                await tx.CommitAsync(ct);
            }

            var c = await GetAsync(id, ct) ?? throw new InvoiceException("فاکتور تجمیعی پیدا نشد.", 404);
            if (affected == 0) throw new InvoiceException("فاکتور تجمیعی " + c.Number + " قبلاً باطل شده است.", 409);
            return c;
        }

        public Task<ConsolidatedInvoice?> GetAsync(int id, CancellationToken ct = default)
            => _db.ConsolidatedInvoices.AsNoTracking()
                .Include(c => c.Lines.OrderBy(l => l.RowNo))
                .Include(c => c.Members.OrderBy(m => m.SendDate).ThenBy(m => m.InvoiceNumber))
                .AsSplitQuery()
                .FirstOrDefaultAsync(c => c.Id == id, ct);

        public async Task<List<string>> CancelledMembersAsync(int consolidatedId, CancellationToken ct = default)
        {
            return await (from m in _db.ConsolidatedInvoiceMembers.AsNoTracking()
                          join i in _db.Invoices.AsNoTracking() on m.InvoiceId equals i.Id
                          where m.ConsolidatedInvoiceId == consolidatedId && i.Status == InvoiceStatuses.Cancelled
                          orderby m.SendDate, m.InvoiceNumber
                          select m.InvoiceNumber).ToListAsync(ct);
        }

        public IQueryable<ConsolidatedInvoice> Query(ConsolidatedInvoiceFilter f)
        {
            var q = _db.ConsolidatedInvoices.AsNoTracking();
            if (f.From != null) q = q.Where(c => c.PeriodTo >= f.From);
            if (f.To != null) q = q.Where(c => c.PeriodFrom <= f.To);
            if (f.BranchId != null) q = q.Where(c => c.BranchId == f.BranchId);
            if (!string.IsNullOrWhiteSpace(f.Status)) q = q.Where(c => c.Status == f.Status);
            if (!string.IsNullOrWhiteSpace(f.Kind)) q = q.Where(c => c.Kind == f.Kind);
            return q.OrderByDescending(c => c.IssueDate).ThenByDescending(c => c.Number);
        }

        /// <summary>متن هشدار ابطال فاکتور مبدأ (بعد از صدور تجمیعی)</summary>
        public static string CancelledMemberWarning(string number) => "فاکتور " + number + " لغو شده است";
    }
}
