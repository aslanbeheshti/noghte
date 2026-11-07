using System.Globalization;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace NSShemroonPricingApp.Application.Services
{
    public interface IDashboardService
    {
        /// <summary>داده‌ی داشبورد، فیلترشده بر اساس نقش — فقط دیتابیس اپ.</summary>
        Task<DashboardData> GetAsync(string role, CancellationToken ct = default);

        /// <summary>
        /// همان داده؛ کارت‌های «روند فاکتورهای شعب» و «سهم شعب» (Invoices.Range) روی بازه‌ی from..to (تاریخ ارسال).
        /// from/to هر دو null = ماه شمسی جاری (رفتار قبلی). اعتبارسنجی بازه با DashboardService.ParseRange.
        /// </summary>
        Task<DashboardData> GetAsync(string role, DateOnly? from, DateOnly? to, CancellationToken ct = default);

        /// <summary>تعداد حواله‌های در انتظار/مسدود ماه جاری (از ERP، با کش کوتاه سمت سرور).</summary>
        Task<TransfersSummary> TransfersSummaryAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// داده‌ی «داشبورد» — فقط خواندنی و فقط از دیتابیس خود اپ (snapshotها، فاکتورها، شعب)؛ هیچ تماس ERP ندارد
    /// (به‌جز TransfersSummaryAsync که جدا و بعد از باز شدن داشبورد خوانده می‌شود).
    /// بر اساس نقش فیلتر می‌شود: مشاهده‌گر (Viewer) بخش فاکتور ندارد، انبار (Warehouse) بخش قیمت ندارد.
    /// «ماه» یعنی ماه شمسی جاری به تاریخ تهران؛ تاریخ فاکتورها تاریخ ارسال (SendDate) است، مثل فهرست فاکتورها.
    /// </summary>
    public class DashboardService : IDashboardService
    {
        public const int TopItems = 5;
        public const int TrendDays = 60;
        public const int TopItemsWindowDays = 90;
        public const int RecentInvoices = 6;
        public const int MaxWarnings = 8;
        /// <summary>حداکثر طول بازه‌ی دلخواه کارت‌های فاکتور (روز، با احتساب هر دو سر)</summary>
        public const int MaxRangeDays = 400;
        public static readonly TimeSpan TransfersCacheFor = TimeSpan.FromMinutes(5);

        private readonly AppDbContext _db;
        private readonly ITransferInvoiceService? _transfers;
        private readonly ISettingsService? _settings;
        private readonly IMemoryCache? _cache;
        private readonly TimeProvider _clock;

        public DashboardService(AppDbContext db, ITransferInvoiceService? transfers = null, ISettingsService? settings = null,
            IMemoryCache? cache = null, TimeProvider? clock = null)
        {
            _db = db;
            _transfers = transfers;
            _settings = settings;
            _cache = cache;
            _clock = clock ?? TimeProvider.System;
        }

        /// <summary>امروزِ تهران از روی ساعت تزریق‌شده.</summary>
        private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), TehranTime.Zone).DateTime);

        public static bool CanSeePrices(string role) => role is Roles.Admin or Roles.Finance or Roles.Viewer;
        public static bool CanSeeInvoices(string role) => role is Roles.Admin or Roles.Finance or Roles.Warehouse;

        private static readonly PersianCalendar Persian = new();

        /// <summary>اول و آخر ماه شمسیِ یک روز (میلادی).</summary>
        public static (DateOnly Start, DateOnly End) JalaliMonth(DateOnly day)
        {
            var dt = day.ToDateTime(TimeOnly.MinValue);
            int y = Persian.GetYear(dt), m = Persian.GetMonth(dt);
            var start = DateOnly.FromDateTime(Persian.ToDateTime(y, m, 1, 0, 0, 0, 0));
            return (start, start.AddDays(Persian.GetDaysInMonth(y, m) - 1));
        }

        /// <summary>
        /// بازه‌ی «تا امروزِ» ماه قبل: از اول ماه قبل تا همان روزِ ماه؛ اگر ماه قبل کوتاه‌تر است، به آخرین روزش محدود می‌شود
        /// (مثلاً ۳۱ مهر ← آخر شهریور که ۳۱ روزه است، ۳۰ فروردین ← ۲۹ یا ۳۰ اسفند).
        /// </summary>
        public static (DateOnly Start, DateOnly End) PrevMonthToDate(DateOnly today)
        {
            var (monthStart, _) = JalaliMonth(today);
            var (prevStart, prevEnd) = JalaliMonth(monthStart.AddDays(-1));
            var dayIndex = today.DayNumber - monthStart.DayNumber; // ۰ = روز اول
            return (prevStart, prevStart.AddDays(Math.Min(dayIndex, prevEnd.DayNumber - prevStart.DayNumber)));
        }

        /// <summary>
        /// خواندن و اعتبارسنجی from/to کوئری (yyyy-MM-dd). هر دو خالی = بدون بازه (null, null).
        /// خروجی Error = پیام فارسی برای 400؛ null یعنی معتبر.
        /// </summary>
        public static (DateOnly? From, DateOnly? To, string? Error) ParseRange(string? from, string? to)
        {
            bool hasFrom = !string.IsNullOrWhiteSpace(from), hasTo = !string.IsNullOrWhiteSpace(to);
            if (!hasFrom && !hasTo) return (null, null, null);
            if (!hasFrom || !hasTo) return (null, null, "تاریخ «از» و «تا» را هر دو وارد کنید.");
            if (!DateOnly.TryParseExact(from!.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                return (null, null, "تاریخ «از» نامعتبر است.");
            if (!DateOnly.TryParseExact(to!.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                return (null, null, "تاریخ «تا» نامعتبر است.");
            if (f > t) return (null, null, "تاریخ «از» نباید بعد از تاریخ «تا» باشد.");
            if (t.DayNumber - f.DayNumber + 1 > MaxRangeDays)
                return (null, null, "بازه‌ی تاریخ حداکثر " + MaxRangeDays.ToString(CultureInfo.InvariantCulture) + " روز می‌تواند باشد.");
            return (f, t, null);
        }

        public Task<DashboardData> GetAsync(string role, CancellationToken ct = default) => GetAsync(role, null, null, ct);

        public async Task<DashboardData> GetAsync(string role, DateOnly? rangeFrom, DateOnly? rangeTo, CancellationToken ct = default)
        {
            var today = Today();
            var (monthStart, monthEnd) = JalaliMonth(today);
            if (rangeFrom == null || rangeTo == null) { rangeFrom = monthStart; rangeTo = monthEnd; }
            if (rangeFrom > rangeTo) (rangeFrom, rangeTo) = (rangeTo, rangeFrom);
            var data = new DashboardData
            {
                Today = Iso(today),
                MonthStart = Iso(monthStart),
                MonthEnd = Iso(monthEnd),
                MonthLabel = TehranTime.JalaliMonthLabel(today)
            };

            var groups = new List<List<DashboardWarning>>();
            if (CanSeePrices(role))
            {
                var (prices, incomplete) = await PricesAsync(role, today, ct);
                data.Prices = prices;
                data.WarningTotals.Incomplete = prices.IncompleteCount;
                groups.Add(incomplete);
            }
            if (CanSeeInvoices(role))
            {
                var (invoices, drift, price, driftCount, priceCount) = await InvoicesAsync(today, monthStart, monthEnd, ct);
                invoices.Range = await RangeAsync(today, rangeFrom.Value, rangeTo.Value, ct);
                data.Invoices = invoices;
                data.WarningTotals.Drift = driftCount;
                data.WarningTotals.Price = priceCount;
                groups.Add(drift);
                groups.Add(price);
            }
            data.Warnings = MergeWarnings(groups, MaxWarnings);
            return data;
        }

        /// <summary>
        /// ادغام هشدارها با سهمیه‌ی هر نوع: اول به هر نوعِ دارای هشدار سهم برابر (حداقل ۱) داده می‌شود تا یک نوع پرتعداد
        /// بقیه را بیرون نکند، بعد جاهای خالی با جدیدترین‌های باقی‌مانده پر می‌شوند. خروجی: جدیدترین اول.
        /// </summary>
        public static List<DashboardWarning> MergeWarnings(IReadOnlyList<List<DashboardWarning>> groups, int max)
        {
            var lists = groups.Where(g => g.Count > 0)
                .Select(g => g.OrderByDescending(w => w.Date, StringComparer.Ordinal).ToList()).ToList();
            var picked = new List<DashboardWarning>();
            if (lists.Count == 0 || max <= 0) return picked;
            var share = Math.Max(1, max / lists.Count);
            foreach (var l in lists) picked.AddRange(l.Take(share));
            if (picked.Count > max) picked = picked.Take(max).ToList();
            var rest = lists.SelectMany(l => l.Skip(share)).OrderByDescending(w => w.Date, StringComparer.Ordinal).ToList();
            picked.AddRange(rest.Take(max - picked.Count));
            return picked.Select((w, i) => (w, i))
                .OrderByDescending(x => x.w.Date, StringComparer.Ordinal).ThenBy(x => x.i)
                .Select(x => x.w).ToList();
        }

        private async Task<(DashboardPrices, List<DashboardWarning>)> PricesAsync(string role, DateOnly today, CancellationToken ct)
        {
            var latestTwo = await _db.PriceSnapshots.AsNoTracking()
                .OrderByDescending(s => s.PriceDate)
                .Select(s => new { s.Id, s.PriceDate, s.Source })
                .Take(2).ToListAsync(ct);
            var p = new DashboardPrices { SnapshotCount = await _db.PriceSnapshots.CountAsync(ct) };
            if (latestTwo.Count == 0) return (p, new List<DashboardWarning>());

            var latest = latestTwo[0];
            p.LatestDate = Iso(latest.PriceDate);
            p.LatestSource = latest.Source;
            var items = _db.PriceSnapshotItems.AsNoTracking().Where(i => i.PriceSnapshotId == latest.Id);
            p.ItemCount = await items.CountAsync(ct);
            // «اقلام با قیمت ناقص» بر اساس روش فاکتور در تنظیمات (همان پرچمی که فاکتور می‌خواند: InvoiceService.IncompleteOf).
            // روی پرچم‌های ذخیره‌شده است، پس برای snapshotهای قدیمی هم درست است.
            // بدون سرویس تنظیمات (فقط تست) یا خطای خواندن تنظیمات: هر دو پرچم، مثل قبل (روش = null).
            string? method = null;
            if (_settings != null)
            {
                try
                {
                    method = (await _settings.GetAsync(ct)).TransferInvoiceMethod;
                    if (!InvoiceMethods.IsValid(method)) method = InvoiceMethods.Avg;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    method = null;
                }
            }
            p.IncompleteMethod = method;
            p.IncompleteMethodLabel = method == null ? null : InvoiceMethods.Label(method);
            var incompleteItems = method == null ? items.Where(i => i.IncompleteLast || i.IncompleteAvg)
                : InvoiceMethods.UsesLastFlag(method) ? items.Where(i => i.IncompleteLast)
                : items.Where(i => i.IncompleteAvg);
            p.IncompleteCount = await incompleteItems.CountAsync(ct);
            if (latestTwo.Count > 1)
            {
                var prevId = latestTwo[1].Id;
                p.PrevItemCount = await _db.PriceSnapshotItems.CountAsync(i => i.PriceSnapshotId == prevId, ct);
                p.PrevDate = Iso(latestTwo[1].PriceDate);
            }

            var incompleteText = method == null ? "برخی اجزا قیمت ندارند" : p.IncompleteMethodLabel + " ناقص است";
            var incomplete = await incompleteItems
                .OrderBy(i => i.Code).Take(MaxWarnings)
                .Select(i => new DashboardWarning { Kind = "incomplete", Title = i.Title, Text = incompleteText, Ref = i.Code, Go = "history" })
                .ToListAsync(ct);
            foreach (var w in incomplete) w.Date = p.LatestDate;

            var since = latest.PriceDate.AddDays(-TrendDays);
            // فقط اقلامی که در snapshotهای بازه‌ی روند هستند؛ تا تصمیم «پر کردن» روی اقلام واقعاً قابل نمایش گرفته شود
            var recentPfas = from i in _db.PriceSnapshotItems
                             join s in _db.PriceSnapshots on i.PriceSnapshotId equals s.Id
                             where s.PriceDate >= since
                             select i.PfaId;

            // ترتیب اقلام روند: نقش‌های فاکتور = بیشترین ارزش فاکتورهای فعال ۹۰ روز اخیر (جمع در SQL)؛
            // مشاهده‌گر اطلاعات فاکتور نمی‌بیند، پس فقط بر اساس قیمت (گران‌ترین محصولات نهایی/نیمه‌ساخته‌ی آخرین snapshot).
            var top = new List<int>();
            if (CanSeeInvoices(role))
            {
                var windowStart = today.AddDays(-TopItemsWindowDays);
                top = await (from l in _db.InvoiceLines.AsNoTracking()
                             join inv in _db.Invoices.AsNoTracking() on l.InvoiceId equals inv.Id
                             where inv.Status == InvoiceStatuses.Active && inv.SendDate >= windowStart && recentPfas.Contains(l.PfaId)
                             group l by l.PfaId into g
                             orderby g.Sum(x => (double)x.LineTotal) descending, g.Key
                             select g.Key).Take(TopItems).ToListAsync(ct);
                if (top.Count > 0) p.TrendBasis = "invoices";
            }
            if (top.Count < TopItems)
            {
                var latestItems = await items.Where(i => i.Kind != "raw")
                    .Select(i => new { i.PfaId, i.LastPrice, i.AvgPrice }).ToListAsync(ct);
                foreach (var x in latestItems.OrderByDescending(x => x.AvgPrice ?? x.LastPrice ?? 0).ThenBy(x => x.PfaId))
                {
                    if (top.Count >= TopItems) break;
                    if (!top.Contains(x.PfaId)) top.Add(x.PfaId);
                }
                p.TrendBasis ??= "price";
            }

            if (top.Count > 0)
            {
                var pts = await (from i in _db.PriceSnapshotItems.AsNoTracking()
                                 join s in _db.PriceSnapshots.AsNoTracking() on i.PriceSnapshotId equals s.Id
                                 where top.Contains(i.PfaId) && s.PriceDate >= since
                                 select new { i.PfaId, i.Code, i.Title, i.Unit, i.Kind, s.PriceDate, i.LastPrice, i.AvgPrice }).ToListAsync(ct);
                foreach (var pfa in top)
                {
                    var rows = pts.Where(x => x.PfaId == pfa).OrderBy(x => x.PriceDate).ToList();
                    if (rows.Count == 0) continue;
                    var last = rows[^1];
                    // مقایسه روی یک مبنا: میانگین متحرک اگر آخرین روز دارد، وگرنه آخرین قیمت خرید؛ اولین نقطه = اولین مقدارِ غیر null همان مبنا
                    var basis = last.AvgPrice != null ? "avg" : "last";
                    var series = rows.Select(x => basis == "avg" ? x.AvgPrice : x.LastPrice).ToList();
                    decimal? lastV = series[^1];
                    var firstIdx = series.FindIndex(v => v != null);
                    decimal? firstV = firstIdx >= 0 ? series[firstIdx] : null;
                    p.Trends.Add(new DashboardTrend
                    {
                        PfaId = pfa,
                        Code = last.Code,
                        Title = last.Title,
                        Unit = last.Unit,
                        Kind = last.Kind,
                        Basis = basis,
                        Latest = lastV,
                        ChangePct = firstV is > 0 && lastV != null && firstIdx < series.Count - 1
                            ? Math.Round((lastV.Value - firstV.Value) / firstV.Value * 100m, 1) : null,
                        Points = rows.Select(x => new DashboardTrendPoint { Date = Iso(x.PriceDate), Last = x.LastPrice, Avg = x.AvgPrice }).ToList()
                    });
                }
            }
            return (p, incomplete);
        }

        private async Task<(DashboardInvoices, List<DashboardWarning>, List<DashboardWarning>, int, int)> InvoicesAsync(
            DateOnly today, DateOnly monthStart, DateOnly monthEnd, CancellationToken ct)
        {
            var weekStart = today.AddDays(-6);
            var (prevStart, prevToDate) = PrevMonthToDate(today);

            var from = new[] { monthStart, weekStart, prevStart }.Min();
            var to = new[] { monthEnd, today }.Max();
            // جمع decimal در SQLite ترجمه نمی‌شود و حجم یک ماه کم است: ستون‌های لازم خوانده و در حافظه جمع می‌شوند
            var rows = await _db.Invoices.AsNoTracking()
                .Where(i => i.Status == InvoiceStatuses.Active && i.SendDate >= from && i.SendDate <= to)
                .Select(i => new { i.SendDate, i.BranchId, i.BranchTitle, i.Total, i.Kind })
                .ToListAsync(ct);
            // برآورد مصرف مرکز فاکتور شعبه نیست: جمع‌ها و نمودارها فقط فاکتور شعب؛ تفکیک نوع جدا
            var all = rows;
            rows = rows.Where(x => x.Kind != InvoiceKinds.CenterConsumption).ToList();

            var month = rows.Where(r => r.SendDate >= monthStart && r.SendDate <= monthEnd).ToList();
            var mtd = month.Where(r => r.SendDate <= today).ToList();
            var prev = rows.Where(r => r.SendDate >= prevStart && r.SendDate <= prevToDate).ToList();
            var r = new DashboardInvoices
            {
                MonthCount = month.Count,
                MonthTotal = month.Sum(x => x.Total),
                MonthToDateCount = mtd.Count,
                MonthToDateTotal = mtd.Sum(x => x.Total),
                PrevMonthToDateCount = prev.Count,
                PrevMonthToDateTotal = prev.Sum(x => x.Total),
                TodayCount = rows.Count(x => x.SendDate == today),
                CancelledMonthCount = await _db.Invoices.CountAsync(i => i.Status == InvoiceStatuses.Cancelled && i.SendDate >= monthStart && i.SendDate <= monthEnd, ct)
            };
            var monthAll = all.Where(x => x.SendDate >= monthStart && x.SendDate <= monthEnd).ToList();
            r.ByKind = new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption }
                .Select(k => new DashboardKind
                {
                    Kind = k, Label = InvoiceKinds.Label(k),
                    Count = monthAll.Count(x => x.Kind == k), Total = monthAll.Where(x => x.Kind == k).Sum(x => x.Total)
                }).ToList();

            // سری روزانه: ماه = از اول ماه تا امروز (یا آخرین تاریخ ارسالِ آینده در همین ماه)؛ هفته = ۷ روز منتهی به امروز
            var monthLast = month.Count > 0 ? new[] { today, month.Max(x => x.SendDate) }.Max() : today;
            if (monthLast > monthEnd) monthLast = monthEnd;
            r.Month = Series(rows.Select(x => (x.SendDate, x.Total)), monthStart, monthLast);
            r.Week = Series(rows.Select(x => (x.SendDate, x.Total)), weekStart, today);

            var titles = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
            r.ByBranch = month.Where(x => x.BranchId != null).GroupBy(x => x.BranchId!.Value)
                .Select(g => new DashboardBranch
                {
                    BranchId = g.Key,
                    Title = titles.TryGetValue(g.Key, out var t) && !string.IsNullOrWhiteSpace(t) ? t : g.First().BranchTitle,
                    Total = g.Sum(x => x.Total),
                    Count = g.Count()
                })
                .OrderByDescending(b => b.Total).ThenBy(b => b.Title).ToList();

            r.Recent = await _db.Invoices.AsNoTracking()
                .OrderByDescending(i => i.Id).Take(RecentInvoices)
                .Select(i => new DashboardRecentInvoice
                {
                    Id = i.Id, Number = i.Number, BranchTitle = i.BranchTitle, Total = i.Total, Status = i.Status, Source = i.Source, Kind = i.Kind,
                    IssueDateValue = i.IssueDate, SendDateValue = i.SendDate
                }).ToListAsync(ct);
            foreach (var x in r.Recent) { x.IssueDate = Iso(x.IssueDateValue); x.SendDate = Iso(x.SendDateValue); }

            // هشدار فاکتورها: تغییر وضعیت حواله و هشدار قیمت هر کدام جدا (یک فاکتور ممکن است هر دو را داشته باشد)
            var active = _db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatuses.Active);
            var driftQ = active.Where(i => i.ErpStatusDrift != null && i.ErpStatusDrift.Trim() != "");
            var priceQ = active.Where(i => i.PriceWarning != null && i.PriceWarning.Trim() != "");
            var driftCount = await driftQ.CountAsync(ct);
            var priceCount = await priceQ.CountAsync(ct);
            var drift = (await driftQ.OrderByDescending(i => i.SendDate).ThenByDescending(i => i.Id).Take(MaxWarnings)
                    .Select(i => new { i.Id, i.Number, i.BranchTitle, i.SendDate, i.ErpStatusDrift, i.ErpReferenceNo }).ToListAsync(ct))
                .Select(i => new DashboardWarning
                {
                    Kind = "drift", Title = "فاکتور " + i.Number + " — " + i.BranchTitle,
                    Text = "حواله در ERP تغییر کرده (" + i.ErpStatusDrift!.Trim() + ")",
                    Date = Iso(i.SendDate), Ref = i.ErpReferenceNo, InvoiceId = i.Id, Go = "invoices"
                }).ToList();
            var price = (await priceQ.OrderByDescending(i => i.SendDate).ThenByDescending(i => i.Id).Take(MaxWarnings)
                    .Select(i => new { i.Id, i.Number, i.BranchTitle, i.SendDate, i.PriceWarning, i.ErpReferenceNo }).ToListAsync(ct))
                .Select(i => new DashboardWarning
                {
                    Kind = "price", Title = "فاکتور " + i.Number + " — " + i.BranchTitle, Text = i.PriceWarning!.Trim(),
                    Date = Iso(i.SendDate), Ref = i.ErpReferenceNo, InvoiceId = i.Id, Go = "invoices"
                }).ToList();
            return (r, drift, price, driftCount, priceCount);
        }

        /// <summary>
        /// کارت‌های «روند فاکتورهای شعب» و «سهم شعب» روی یک بازه (تاریخ ارسال، فقط فاکتورهای فعالِ شعب — بدون مصرف مرکز، مثل جمع‌های ماه).
        /// سری روزانه: از from تا امروز (یا آخرین تاریخ ارسالِ آینده در بازه)، محدود به to؛ بازه‌ی گذشته = تا to.
        /// سری هفته: ۷ روز منتهی به امروز (یا to اگر بازه گذشته است)، محدود به داخل بازه.
        /// </summary>
        private async Task<DashboardRange> RangeAsync(DateOnly today, DateOnly from, DateOnly to, CancellationToken ct)
        {
            var rows = (await _db.Invoices.AsNoTracking()
                    .Where(i => i.Status == InvoiceStatuses.Active && i.SendDate >= from && i.SendDate <= to)
                    .Select(i => new { i.SendDate, i.BranchId, i.BranchTitle, i.Total, i.Kind })
                    .ToListAsync(ct))
                .Where(x => x.Kind != InvoiceKinds.CenterConsumption).ToList();

            var (ms, me) = JalaliMonth(from);
            var g = new DashboardRange
            {
                From = Iso(from), To = Iso(to),
                IsMonth = ms == from && me == to,
                Count = rows.Count,
                Total = rows.Sum(x => x.Total),
                Days = to.DayNumber - from.DayNumber + 1
            };
            if (g.IsMonth) g.Label = TehranTime.JalaliMonthLabel(from);

            var points = rows.Select(x => (x.SendDate, x.Total)).ToList();
            DateOnly last;
            if (to <= today) last = to;
            else
            {
                last = rows.Count > 0 ? new[] { today, rows.Max(x => x.SendDate) }.Max() : today;
                if (last > to) last = to;
            }
            if (last < from) last = from;
            g.Daily = Series(points, from, last);

            var weekEnd = today < from ? from : today > to ? to : today;
            var weekStart = weekEnd.AddDays(-6);
            if (weekStart < from) weekStart = from;
            g.Week = Series(points, weekStart, weekEnd);

            var titles = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
            g.ByBranch = rows.Where(x => x.BranchId != null).GroupBy(x => x.BranchId!.Value)
                .Select(gr => new DashboardBranch
                {
                    BranchId = gr.Key,
                    Title = titles.TryGetValue(gr.Key, out var t) && !string.IsNullOrWhiteSpace(t) ? t : gr.First().BranchTitle,
                    Total = gr.Sum(x => x.Total),
                    Count = gr.Count()
                })
                .OrderByDescending(b => b.Total).ThenBy(b => b.Title).ToList();
            return g;
        }

        public async Task<TransfersSummary> TransfersSummaryAsync(CancellationToken ct = default)
        {
            if (_transfers == null || _settings == null) throw new InvalidOperationException("سرویس حواله‌ها تنظیم نشده است.");
            var (from, to) = JalaliMonth(Today());
            var method = (await _settings.GetAsync(ct)).TransferInvoiceMethod;
            if (!InvoiceMethods.IsValid(method)) method = InvoiceMethods.Avg;
            var key = "dashboard:transfers:" + Iso(from) + ":" + Iso(to) + ":" + method;
            if (_cache != null && _cache.TryGetValue(key, out TransfersSummary? hit) && hit != null) return hit;

            try
            {
                var list = await _transfers.ListAsync(from, to, method, ct: ct);
                var s = new TransfersSummary
                {
                    Available = true, From = Iso(from), To = Iso(to), Pending = list.Pending, Blocked = list.Blocked,
                    AsOf = _clock.GetUtcNow().UtcDateTime
                };
                _cache?.Set(key, s, TransfersCacheFor);
                return s;
            }
            catch (Exception ex) when (ex is ErpException or InvoiceException or HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                // خطا کش نمی‌شود: بار بعد دوباره امتحان می‌شود
                return new TransfersSummary { Available = false, From = Iso(from), To = Iso(to), Message = ex.Message };
            }
        }

        private static List<DashboardPoint> Series(IEnumerable<(DateOnly Date, decimal Total)> rows, DateOnly from, DateOnly to)
        {
            var byDay = rows.Where(x => x.Date >= from && x.Date <= to)
                .GroupBy(x => x.Date).ToDictionary(g => g.Key, g => (Total: g.Sum(x => x.Total), Count: g.Count()));
            var list = new List<DashboardPoint>();
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                byDay.TryGetValue(d, out var v);
                list.Add(new DashboardPoint { Date = Iso(d), Total = v.Total, Count = v.Count });
            }
            return list;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public class DashboardData
    {
        public string Today { get; set; } = "";
        public string MonthStart { get; set; } = "";
        public string MonthEnd { get; set; } = "";
        public string MonthLabel { get; set; } = "";
        /// <summary>null = این نقش بخش قیمت ندارد</summary>
        public DashboardPrices? Prices { get; set; }
        /// <summary>null = این نقش بخش فاکتور ندارد</summary>
        public DashboardInvoices? Invoices { get; set; }
        /// <summary>آخرین هشدارها (حداکثر MaxWarnings، جدیدترین اول، با سهمیه‌ی هر نوع)</summary>
        public List<DashboardWarning> Warnings { get; set; } = new();
        /// <summary>تعداد واقعی هشدارها (نه فقط فهرست کوتاه‌شده)</summary>
        public DashboardWarningTotals WarningTotals { get; set; } = new();
    }

    public class DashboardWarningTotals
    {
        public int Incomplete { get; set; }
        public int Drift { get; set; }
        public int Price { get; set; }
        public int Total => Incomplete + Drift + Price;
    }

    public class DashboardPrices
    {
        public int SnapshotCount { get; set; }
        public string? LatestDate { get; set; }
        public string? LatestSource { get; set; }
        public int ItemCount { get; set; }
        public int IncompleteCount { get; set; }
        /// <summary>روش فاکتور (avg / last) که IncompleteCount با آن شمرده شد؛ null = هر دو پرچم (بدون سرویس تنظیمات)</summary>
        public string? IncompleteMethod { get; set; }
        /// <summary>برچسب فارسی همان روش، برای راهنمای کارت داشبورد</summary>
        public string? IncompleteMethodLabel { get; set; }
        public string? PrevDate { get; set; }
        public int? PrevItemCount { get; set; }
        /// <summary>invoices / price</summary>
        public string? TrendBasis { get; set; }
        public List<DashboardTrend> Trends { get; set; } = new();
    }

    public class DashboardTrend
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = "";
        public string Title { get; set; } = "";
        public string Unit { get; set; } = "";
        public string Kind { get; set; } = "";
        /// <summary>avg / last — مبنای Latest، ChangePct و اسپارک‌لاین</summary>
        public string Basis { get; set; } = "avg";
        public decimal? Latest { get; set; }
        public decimal? ChangePct { get; set; }
        public List<DashboardTrendPoint> Points { get; set; } = new();
    }

    public class DashboardTrendPoint
    {
        public string Date { get; set; } = "";
        public decimal? Last { get; set; }
        public decimal? Avg { get; set; }
    }

    public class DashboardInvoices
    {
        public int MonthCount { get; set; }
        public decimal MonthTotal { get; set; }
        /// <summary>ماه جاری تا امروز (SendDate ≤ امروز) — مبنای مقایسه با ماه قبل</summary>
        public int MonthToDateCount { get; set; }
        public decimal MonthToDateTotal { get; set; }
        public int PrevMonthToDateCount { get; set; }
        public decimal PrevMonthToDateTotal { get; set; }
        /// <summary>فاکتورهای فعال با تاریخ ارسال امروز</summary>
        public int TodayCount { get; set; }
        public int CancelledMonthCount { get; set; }
        public List<DashboardPoint> Month { get; set; } = new();
        public List<DashboardPoint> Week { get; set; } = new();
        public List<DashboardBranch> ByBranch { get; set; } = new();
        public List<DashboardRecentInvoice> Recent { get; set; } = new();
        /// <summary>تفکیک نوع در ماه جاری (فعال): کالا، غذای پرسنلی، مصرف مرکز (مصرف مرکز در جمع‌های بالا نیست)</summary>
        public List<DashboardKind> ByKind { get; set; } = new();
        /// <summary>کارت‌های روند و سهم شعب روی بازه‌ی انتخابی (پیش‌فرض: ماه جاری)</summary>
        public DashboardRange? Range { get; set; }
    }

    /// <summary>بازه‌ی انتخابی کارت‌های «روند فاکتورهای شعب» و «سهم شعب» (فاکتورهای فعالِ شعب، تاریخ ارسال)</summary>
    public class DashboardRange
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        /// <summary>true = بازه دقیقاً یک ماه شمسی است (Label نام ماه، مثل «مهر 1405»)</summary>
        public bool IsMonth { get; set; }
        public string? Label { get; set; }
        public int Days { get; set; }
        public int Count { get; set; }
        public decimal Total { get; set; }
        /// <summary>سری روزانه‌ی کل بازه (نمای «ماهانه»)</summary>
        public List<DashboardPoint> Daily { get; set; } = new();
        /// <summary>۷ روز آخرِ بازه تا امروز (نمای «هفتگی»)</summary>
        public List<DashboardPoint> Week { get; set; } = new();
        public List<DashboardBranch> ByBranch { get; set; } = new();
    }

    public class DashboardKind
    {
        public string Kind { get; set; } = "";
        public string Label { get; set; } = "";
        public int Count { get; set; }
        public decimal Total { get; set; }
    }

    public class DashboardPoint
    {
        public string Date { get; set; } = "";
        public decimal Total { get; set; }
        public int Count { get; set; }
    }

    public class DashboardBranch
    {
        public int BranchId { get; set; }
        public string Title { get; set; } = "";
        public decimal Total { get; set; }
        public int Count { get; set; }
    }

    public class DashboardRecentInvoice
    {
        public int Id { get; set; }
        public string Number { get; set; } = "";
        public string BranchTitle { get; set; } = "";
        public decimal Total { get; set; }
        public string Status { get; set; } = "";
        public string Source { get; set; } = "";
        public string Kind { get; set; } = "";
        public string IssueDate { get; set; } = "";
        public string SendDate { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public DateOnly IssueDateValue { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public DateOnly SendDateValue { get; set; }
    }

    public class DashboardWarning
    {
        /// <summary>incomplete / price / drift</summary>
        public string Kind { get; set; } = "";
        public string Title { get; set; } = "";
        public string Text { get; set; } = "";
        public string? Date { get; set; }
        public string? Ref { get; set; }
        public int? InvoiceId { get; set; }
        /// <summary>نمای مقصد برای «مشاهده»</summary>
        public string? Go { get; set; }
    }

    public class TransfersSummary
    {
        /// <summary>false = ERP خوانده نشد (Message دلیل را دارد)</summary>
        public bool Available { get; set; }
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public int Pending { get; set; }
        public int Blocked { get; set; }
        public DateTime? AsOf { get; set; }
        public string? Message { get; set; }
    }
}
