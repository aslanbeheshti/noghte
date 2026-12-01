using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    public class InvoicePeriodApprovalRequest
    {
        public int BranchId { get; set; }
        public int Year { get; set; }
        public int Month { get; set; }
    }

    public class ApprovalGridCell
    {
        public int Month { get; set; }
        public bool Approved { get; set; }
        public string? ApprovedBy { get; set; }
        /// <summary>UTC</summary>
        public DateTime? ApprovedAt { get; set; }
        /// <summary>ماه هنوز شروع نشده (تأیید ممکن نیست)</summary>
        public bool IsFuture { get; set; }
        /// <summary>تأییدشده، ولی جمع‌های زنده (گرد به ریال) با جمع‌های لحظه‌ی تأیید فرق دارد: «تغییر بعد از تأیید»</summary>
        public bool ChangedSinceApproval { get; set; }
        /// <summary>آخرین اقدام سابقه (approve/withdraw)، کاربر و زمان (UTC)</summary>
        public string? LastAction { get; set; }
        public string? LastBy { get; set; }
        public DateTime? LastAt { get; set; }
    }

    public class ApprovalGridBranch
    {
        public int BranchId { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public List<ApprovalGridCell> Months { get; set; } = new();
    }

    public class ApprovalGrid
    {
        public int Year { get; set; }
        public int CurrentYear { get; set; }
        public int CurrentMonth { get; set; }
        /// <summary>سال‌های قابل انتخاب (جدیدترین اول): از اولین سال دارای فاکتور/فروش/تأیید تا سال جاری</summary>
        public List<int> Years { get; set; } = new();
        public List<ApprovalGridBranch> Branches { get; set; } = new();
    }

    /// <summary>جمع‌های یک شعبه × ماه با همان فرمول «مقایسه فروش و بهای ارسالی» (فروش شامل اعتباری).</summary>
    public readonly record struct ApprovalTotals(decimal NetSales, decimal ShippedGoods, decimal ShippedStaffMeal)
    {
        /// <summary>هم‌ارزی گرد به ریال</summary>
        public bool SameAs(ApprovalTotals o)
            => Math.Round(NetSales, 0, MidpointRounding.AwayFromZero) == Math.Round(o.NetSales, 0, MidpointRounding.AwayFromZero)
               && Math.Round(ShippedGoods, 0, MidpointRounding.AwayFromZero) == Math.Round(o.ShippedGoods, 0, MidpointRounding.AwayFromZero)
               && Math.Round(ShippedStaffMeal, 0, MidpointRounding.AwayFromZero) == Math.Round(o.ShippedStaffMeal, 0, MidpointRounding.AwayFromZero);
    }

    public interface IInvoicePeriodApprovalService
    {
        Task<ApprovalGrid> GridAsync(int? year, DateOnly today, CancellationToken ct = default);
        /// <returns>خطا (پیام و کد HTTP) یا null</returns>
        Task<(string Message, int Status)?> ApproveAsync(InvoicePeriodApprovalRequest r, string? by, DateOnly today, CancellationToken ct = default);
        Task<(string Message, int Status)?> WithdrawAsync(InvoicePeriodApprovalRequest r, string? by, DateOnly today, CancellationToken ct = default);
    }

    /// <summary>
    /// «تأیید نهایی فاکتورها» (پنل مرکزی، Admin و Finance): هر شعبه × ماه شمسی تأیید یا لغو می‌شود.
    /// داشبورد شعبه فقط عدد ماه‌های تأییدشده را نشان می‌دهد (زنده). جمع‌های لحظه‌ی تأیید ذخیره می‌شوند و هر تأیید/لغو
    /// یک ردیف سابقه (InvoicePeriodApprovalLogs) دارد. تأیید دوباره‌ی ماه تأییدشده جمع‌های ذخیره‌شده را تازه می‌کند.
    /// چیزی به ERP نوشته نمی‌شود.
    /// </summary>
    public class InvoicePeriodApprovalService : IInvoicePeriodApprovalService
    {
        public const int MinYear = 1390;

        private readonly AppDbContext _db;

        public InvoicePeriodApprovalService(AppDbContext db)
        {
            _db = db;
        }

        /// <summary>جمع‌های زنده‌ی هر (شعبه، سال، ماه) در بازه (روزهای بعد از امروز شمرده نمی‌شوند).</summary>
        internal async Task<Dictionary<(int BranchId, int Year, int Month), ApprovalTotals>> LiveTotalsAsync(int? branchId, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
        {
            if (to > today) to = today;
            var result = new Dictionary<(int, int, int), ApprovalTotals>();
            if (from > to) return result;
            var salesQ = _db.SepidzDailySales.AsNoTracking().Where(s => s.BranchId != null && s.SaleDate >= from && s.SaleDate <= to);
            if (branchId != null) salesQ = salesQ.Where(s => s.BranchId == branchId);
            var kinds = new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal };
            var invQ = _db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatuses.Active && i.BranchId != null && kinds.Contains(i.Kind) && i.SendDate >= from && i.SendDate <= to);
            if (branchId != null) invQ = invQ.Where(i => i.BranchId == branchId);
            // جمع در حافظه (SQLite جمع decimal ندارد)
            foreach (var s in await salesQ.ToListAsync(ct))
            {
                var (y, m) = JalaliPeriod.Of(s.SaleDate);
                var k = (s.BranchId!.Value, y, m);
                result.TryGetValue(k, out var t);
                result[k] = t with { NetSales = t.NetSales + SalesComparisonService.ComparisonNet(s) };
            }
            foreach (var i in await invQ.Select(i => new { BranchId = i.BranchId!.Value, i.SendDate, i.Kind, i.Total }).ToListAsync(ct))
            {
                var (y, m) = JalaliPeriod.Of(i.SendDate);
                var k = (i.BranchId, y, m);
                result.TryGetValue(k, out var t);
                result[k] = i.Kind == InvoiceKinds.StaffMeal ? t with { ShippedStaffMeal = t.ShippedStaffMeal + i.Total } : t with { ShippedGoods = t.ShippedGoods + i.Total };
            }
            return result;
        }

        private async Task<ApprovalTotals> MonthTotalsAsync(InvoicePeriodApprovalRequest r, DateOnly today, CancellationToken ct)
        {
            var live = await LiveTotalsAsync(r.BranchId, JalaliPeriod.MonthStart(r.Year, r.Month), JalaliPeriod.MonthEnd(r.Year, r.Month), today, ct);
            return live.TryGetValue((r.BranchId, r.Year, r.Month), out var t) ? t : default;
        }

        public async Task<ApprovalGrid> GridAsync(int? year, DateOnly today, CancellationToken ct = default)
        {
            var (cy, cm) = JalaliPeriod.Of(today);

            // سال‌ها: از اولین سال دارای فروش سپیدز نگاشت‌شده، فاکتور شعبه یا تأیید، تا سال جاری
            var firstYear = cy;
            var firstSale = await _db.SepidzDailySales.AsNoTracking().Where(s => s.BranchId != null)
                .OrderBy(s => s.SaleDate).Select(s => (DateOnly?)s.SaleDate).FirstOrDefaultAsync(ct);
            var firstInvoice = await _db.Invoices.AsNoTracking().Where(i => i.BranchId != null)
                .OrderBy(i => i.SendDate).Select(i => (DateOnly?)i.SendDate).FirstOrDefaultAsync(ct);
            var firstApproved = await _db.InvoicePeriodApprovals.AsNoTracking().OrderBy(a => a.JalaliYear).Select(a => (int?)a.JalaliYear).FirstOrDefaultAsync(ct);
            if (firstSale is DateOnly fs) firstYear = Math.Min(firstYear, JalaliPeriod.Of(fs).Year);
            if (firstInvoice is DateOnly fi) firstYear = Math.Min(firstYear, JalaliPeriod.Of(fi).Year);
            if (firstApproved is int fa) firstYear = Math.Min(firstYear, fa);
            firstYear = Math.Max(firstYear, MinYear);

            var grid = new ApprovalGrid { CurrentYear = cy, CurrentMonth = cm };
            for (var i = cy; i >= firstYear; i--) grid.Years.Add(i);
            // سال نامعتبر (بیرون از فهرست، مثل آینده) → سال جاری
            var y = year is int v && grid.Years.Contains(v) ? v : cy;
            grid.Year = y;

            var rows = await _db.InvoicePeriodApprovals.AsNoTracking().Where(a => a.JalaliYear == y).ToListAsync(ct);
            var logs = await _db.InvoicePeriodApprovalLogs.AsNoTracking().Where(l => l.JalaliYear == y).ToListAsync(ct);
            var lastLog = logs.GroupBy(l => (l.BranchId, l.JalaliMonth))
                .ToDictionary(g => g.Key, g => g.OrderByDescending(l => l.At).ThenByDescending(l => l.Id).First());
            var live = await LiveTotalsAsync(null, JalaliPeriod.YearStart(y), JalaliPeriod.YearEnd(y), today, ct);
            var withData = live.Keys.Select(k => k.BranchId).ToHashSet();

            var branches = await _db.Branches.AsNoTracking().OrderBy(b => b.Title).ToListAsync(ct);
            // شعبه‌ی غیرفعال فقط اگر در همین سال فروش، فاکتور، تأیید یا سابقه دارد
            foreach (var b in branches.Where(b => b.IsActive || withData.Contains(b.Id) || rows.Any(r => r.BranchId == b.Id) || logs.Any(l => l.BranchId == b.Id)))
            {
                var gb = new ApprovalGridBranch { BranchId = b.Id, Title = b.Title, IsActive = b.IsActive };
                for (var m = 1; m <= 12; m++)
                {
                    var a = rows.FirstOrDefault(r => r.BranchId == b.Id && r.JalaliMonth == m);
                    var cell = new ApprovalGridCell
                    {
                        Month = m, Approved = a != null, ApprovedBy = a?.ApprovedBy, ApprovedAt = a?.ApprovedAt,
                        IsFuture = y > cy || (y == cy && m > cm)
                    };
                    if (a != null)
                    {
                        var now = live.TryGetValue((b.Id, y, m), out var t) ? t : default;
                        cell.ChangedSinceApproval = !now.SameAs(new ApprovalTotals(a.ApprovedNetSales, a.ApprovedShippedGoods, a.ApprovedShippedStaffMeal));
                    }
                    if (lastLog.TryGetValue((b.Id, m), out var l))
                    {
                        cell.LastAction = l.Action; cell.LastBy = l.By; cell.LastAt = l.At;
                    }
                    gb.Months.Add(cell);
                }
                grid.Branches.Add(gb);
            }
            return grid;
        }

        private async Task<(string Message, int Status)?> ValidateAsync(InvoicePeriodApprovalRequest r, string? by, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(by)) return ("کاربر انجام‌دهنده مشخص نیست.", 400);
            if (r.Month < 1 || r.Month > 12 || r.Year < MinYear || r.Year > 1500) return ("ماه یا سال معتبر نیست.", 400);
            if (!await _db.Branches.AnyAsync(b => b.Id == r.BranchId, ct)) return ("شعبه پیدا نشد.", 404);
            return null;
        }

        private static string Cut(string by) => by.Length > 100 ? by[..100] : by;

        private InvoicePeriodApprovalLog Log(InvoicePeriodApprovalRequest r, string action, string by, ApprovalTotals t, DateTime at) => new()
        {
            BranchId = r.BranchId, JalaliYear = r.Year, JalaliMonth = r.Month, Action = action, By = Cut(by), At = at,
            NetSales = t.NetSales, ShippedGoods = t.ShippedGoods, ShippedStaffMeal = t.ShippedStaffMeal
        };

        public async Task<(string Message, int Status)?> ApproveAsync(InvoicePeriodApprovalRequest r, string? by, DateOnly today, CancellationToken ct = default)
        {
            if (await ValidateAsync(r, by, ct) is { } bad) return bad;
            if (JalaliPeriod.MonthStart(r.Year, r.Month) > today) return ("ماهی که هنوز شروع نشده را نمی‌توان تأیید کرد.", 400);
            var totals = await MonthTotalsAsync(r, today, ct);
            var now = DateTime.UtcNow;
            var row = await _db.InvoicePeriodApprovals.FirstOrDefaultAsync(a => a.BranchId == r.BranchId && a.JalaliYear == r.Year && a.JalaliMonth == r.Month, ct);
            var inserting = row == null;
            if (row == null)
            {
                row = new InvoicePeriodApproval { BranchId = r.BranchId, JalaliYear = r.Year, JalaliMonth = r.Month };
                _db.InvoicePeriodApprovals.Add(row);
            }
            // تأیید دوباره (مثلاً بعد از «تغییر بعد از تأیید»): جمع‌های ذخیره‌شده، کاربر و زمان تازه می‌شوند
            row.ApprovedBy = Cut(by!); row.ApprovedAt = now;
            row.ApprovedNetSales = totals.NetSales; row.ApprovedShippedGoods = totals.ShippedGoods; row.ApprovedShippedStaffMeal = totals.ShippedStaffMeal;
            _db.InvoicePeriodApprovalLogs.Add(Log(r, InvoicePeriodApprovalActions.Approve, by!, totals, now));
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (inserting && ex is not DbUpdateConcurrencyException)
            {
                // فقط مسابقه‌ی ایندکس یکتا (کاربر دیگری همزمان همین ماه را تأیید کرد) موفقیت است؛ هر خطای دیگر بالا می‌رود
                _db.ChangeTracker.Clear();
                if (await _db.InvoicePeriodApprovals.AsNoTracking().AnyAsync(a => a.BranchId == r.BranchId && a.JalaliYear == r.Year && a.JalaliMonth == r.Month, ct))
                    return null;
                throw;
            }
            return null;
        }

        public async Task<(string Message, int Status)?> WithdrawAsync(InvoicePeriodApprovalRequest r, string? by, DateOnly today, CancellationToken ct = default)
        {
            if (await ValidateAsync(r, by, ct) is { } bad) return bad;
            var row = await _db.InvoicePeriodApprovals.FirstOrDefaultAsync(a => a.BranchId == r.BranchId && a.JalaliYear == r.Year && a.JalaliMonth == r.Month, ct);
            if (row == null) return null; // تأییدی نبود (یا قبلاً لغو شده)
            var totals = await MonthTotalsAsync(r, today, ct);
            _db.InvoicePeriodApprovals.Remove(row);
            _db.InvoicePeriodApprovalLogs.Add(Log(r, InvoicePeriodApprovalActions.Withdraw, by!, totals, DateTime.UtcNow));
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                // کاربر دیگری همزمان لغو کرد: نتیجه همان است
                _db.ChangeTracker.Clear();
            }
            return null;
        }
    }
}
