using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    public static class SalesGranularity
    {
        public const string Daily = "daily";
        public const string Weekly = "weekly";
        public const string Monthly = "monthly";
        /// <summary>سالانه (سال شمسی) — فقط نمای شعبه (داشبورد شعبه، «سالانه»)؛ گزارش مرکزی آن را نمی‌پذیرد.</summary>
        public const string Yearly = "yearly";

        /// <summary>دوره‌های گزارش مرکزی (api/sales-comparison) — بدون تغییر.</summary>
        public static bool IsValid(string? g) => g is Daily or Weekly or Monthly;

        public static string Label(string? g) => g switch { Weekly => "هفتگی", Monthly => "ماهانه", Yearly => "سالانه", _ => "روزانه" };

        private static readonly PersianCalendar Persian = new();

        /// <summary>شروع دوره: روز خودش، شنبه‌ی همان هفته (هفته‌ی ایرانی)، اول ماه شمسی، یا اول سال شمسی.</summary>
        public static DateOnly Start(DateOnly d, string g)
        {
            if (g == Weekly) return d.AddDays(-(((int)d.DayOfWeek + 1) % 7)); // شنبه = ۰
            if (g == Monthly)
            {
                var dt = d.ToDateTime(TimeOnly.MinValue);
                return DateOnly.FromDateTime(Persian.ToDateTime(Persian.GetYear(dt), Persian.GetMonth(dt), 1, 0, 0, 0, 0));
            }
            if (g == Yearly)
            {
                var dt = d.ToDateTime(TimeOnly.MinValue);
                return DateOnly.FromDateTime(Persian.ToDateTime(Persian.GetYear(dt), 1, 1, 0, 0, 0, 0));
            }
            return d;
        }

        /// <summary>شروع دوره‌ی بعدی.</summary>
        public static DateOnly Next(DateOnly start, string g) => g switch
        {
            Weekly => start.AddDays(7),
            Monthly => Start(start.AddDays(32), Monthly),
            Yearly => Start(start.AddDays(367), Yearly),
            _ => start.AddDays(1)
        };
    }

    public class SalesComparisonQuery
    {
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        /// <summary>dbo.Branches.Id؛ null = همه‌ی شعب</summary>
        public int? BranchId { get; set; }
        public string Granularity { get; set; } = SalesGranularity.Daily;
        /// <summary>«شامل غذای پرسنلی» (پیش‌فرض خاموش: فقط کالا)</summary>
        public bool IncludeStaffMeal { get; set; }
        /// <summary>«شامل فروش اعتباری (بدهکاری)» (پیش‌فرض روشن)</summary>
        public bool IncludeCredit { get; set; } = true;

        /// <summary>
        /// فقط نمای شعبه (GetBranchViewAsync): فروش و فاکتورها از همان ابتدا به BranchId محدود می‌شوند
        /// (هشدار نگاشت‌نشده‌ها ساخته نمی‌شود) و فقط روزهایی که DayFilter می‌پذیرد جمع زده می‌شوند.
        /// گزارش مرکزی هیچ‌کدام را تنظیم نمی‌کند، پس رفتارش دست نمی‌خورد.
        /// </summary>
        internal bool BranchScoped { get; set; }
        internal Func<DateOnly, bool>? DayFilter { get; set; }
    }

    /// <summary>یک دوره (روز/هفته/ماه) یا یک روز × شعبه.</summary>
    public class SalesBucket
    {
        /// <summary>yyyy-MM-dd شروع دوره (بریده‌شده به بازه)</summary>
        public string Key { get; set; } = string.Empty;
        public string End { get; set; } = string.Empty;
        /// <summary>برچسب شمسی با ارقام لاتین</summary>
        public string Label { get; set; } = string.Empty;
        /// <summary>جمع قابل پرداخت</summary>
        public decimal Payable { get; set; }
        public decimal Tax { get; set; }
        public decimal Shipping { get; set; }
        /// <summary>جمع تخفیف (سپیدز)</summary>
        public decimal Discount { get; set; }
        /// <summary>جمع قابل پرداخت − مالیات − کرایه + جمع تخفیف (تصمیم ۲۰۲۶-۱۱-۰۳)</summary>
        public decimal NetSalesAll { get; set; }
        /// <summary>فروش اعتباری (بدهکاری)</summary>
        public decimal Credit { get; set; }
        /// <summary>فروش مبنای مقایسه (با/بدون اعتباری طبق کلید)</summary>
        public decimal NetSales { get; set; }
        public int InvoiceCount { get; set; }
        public decimal ShippedGoods { get; set; }
        public decimal ShippedStaffMeal { get; set; }
        /// <summary>بهای ارسالی مبنای مقایسه (کالا + غذای پرسنلی اگر کلید روشن است)</summary>
        public decimal Shipped { get; set; }
        /// <summary>بهای ارسالی به فروش ٪ (Food Cost %)؛ null وقتی فروش ≤ ۰</summary>
        public decimal? FoodCostPct { get; set; }
        public bool HasSales { get; set; }
    }

    public class SalesBranchSummary
    {
        public int BranchId { get; set; }
        public string Title { get; set; } = string.Empty;
        public List<string> SepidzTitles { get; set; } = new();
        /// <summary>شعبه‌ای از سپیدز به آن نگاشت شده است</summary>
        public bool HasMapping { get; set; }
        public SalesBucket Total { get; set; } = new();
        public int SalesDays { get; set; }
        public List<SalesBucket> Series { get; set; } = new();
    }

    public class SalesDayRow
    {
        public DateOnly Date { get; set; }
        public int BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public string SepidzTitles { get; set; } = string.Empty;
        public SalesBucket Values { get; set; } = new();
    }

    /// <summary>یک فاکتور فعال ارسالی به شعبه (برای برگه‌ی «ریز فاکتورهای ارسالی» اکسل).</summary>
    public class SalesInvoiceRow
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateOnly SendDate { get; set; }
        public int BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public string Kind { get; set; } = InvoiceKinds.Goods;
        public string Source { get; set; } = InvoiceSources.Manual;
        public decimal Total { get; set; }
        /// <summary>در «بهای ارسالی مبنا» شمرده شده (کالا همیشه؛ غذای پرسنلی فقط با کلید)</summary>
        public bool InBase { get; set; }
    }

    public class UnmappedSepidzSales
    {
        public int SepidzBranchId { get; set; }
        public string Title { get; set; } = string.Empty;
        public decimal NetSales { get; set; }
    }

    public class SalesBranchOption
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    public class SalesComparisonResult
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Granularity { get; set; } = string.Empty;
        public bool IncludeStaffMeal { get; set; }
        public bool IncludeCredit { get; set; }
        /// <summary>اتصال سپیدز تنظیم شده</summary>
        public bool Configured { get; set; }
        /// <summary>اصلاً فروشی دریافت شده (هر تاریخی)</summary>
        public bool HasAnySales { get; set; }
        /// <summary>در این بازه فروشی دریافت شده</summary>
        public bool HasSalesInRange { get; set; }
        public DateTime? LastFetchedAt { get; set; }
        public string? LastSaleDate { get; set; }
        public SalesBucket Totals { get; set; } = new();
        public List<SalesBucket> Overall { get; set; } = new();
        public List<SalesBranchSummary> Branches { get; set; } = new();
        public List<UnmappedSepidzSales> Unmapped { get; set; } = new();
        /// <summary>همه‌ی شعب اپ برای فیلتر</summary>
        public List<SalesBranchOption> BranchOptions { get; set; } = new();
        /// <summary>ردیف‌های روز × شعبه (فقط برای اکسل؛ در JSON نمی‌آید)</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public List<SalesDayRow> Days { get; set; } = new();
        /// <summary>ریز فاکتورهای فعال ارسالی بازه (فقط برای اکسل؛ در JSON نمی‌آید)</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public List<SalesInvoiceRow> Invoices { get; set; } = new();
    }

    public interface ISalesComparisonService
    {
        /// <returns>نتیجه یا پیام خطا</returns>
        Task<(SalesComparisonResult? Result, string? Error)> GetAsync(SalesComparisonQuery q, CancellationToken ct = default);

        /// <summary>نمای یک شعبه برای داشبورد شعبه: فقط ماه‌های «تأیید نهایی»شده عدد دارند (بقیه «در انتظار تأیید نهایی»).</summary>
        Task<(BranchSalesShippedResult? Result, string? Error)> GetBranchViewAsync(BranchSalesShippedQuery q, CancellationToken ct = default);
    }

    /// <summary>
    /// «مقایسه فروش و بهای ارسالی»: فروش خالص شعب از سپیدز (ذخیره‌شده) در برابر جمع فاکتورهای فعال ارسالی به همان شعبه
    /// (بر اساس تاریخ ارسال؛ نوع «کالا» و در صورت کلید «غذای پرسنلی»؛ «مصرف مرکز» هرگز). فقط خواندن از دیتابیس اپ.
    /// </summary>
    public partial class SalesComparisonService : ISalesComparisonService
    {
        public const int MaxRangeDays = 400;

        private readonly AppDbContext _db;
        private readonly ISepidzSettingsService _settings;

        public SalesComparisonService(AppDbContext db, ISepidzSettingsService settings)
        {
            _db = db;
            _settings = settings;
        }

        public static decimal? Pct(decimal shipped, decimal sales) => sales > 0 ? Math.Round(shipped / sales * 100m, 2, MidpointRounding.AwayFromZero) : null;

        /// <summary>فروش خالص مقایسه = جمع قابل پرداخت − مالیات − کرایه + جمع تخفیف (تصمیم ۲۰۲۶-۱۱-۰۳). ستون NetSales دیتابیس دست نمی‌خورد.</summary>
        public static decimal ComparisonNet(SepidzDailySale s) => s.NetSales + s.TotalDiscount;

        /// <summary>فروش مبنا: فروش خالص، یا بدون بخش اعتباری (کف صفر)</summary>
        public static decimal BaseSales(decimal netSales, decimal credit, bool includeCredit) => includeCredit ? netSales : Math.Max(0m, netSales - credit);

        public async Task<(SalesComparisonResult? Result, string? Error)> GetAsync(SalesComparisonQuery q, CancellationToken ct = default)
        {
            if (q.From > q.To) return (null, "«از تاریخ» بعد از «تا تاریخ» است.");
            if (q.To.DayNumber - q.From.DayNumber + 1 > MaxRangeDays) return (null, "حداکثر " + MaxRangeDays + " روز در هر گزارش.");
            if (!SalesGranularity.IsValid(q.Granularity)) return (null, "دوره‌ی نمودار باید روزانه، هفتگی یا ماهانه باشد.");
            return await ComputeAsync(q, ct);
        }

        /// <summary>محاسبه‌ی مشترک گزارش مرکزی و نمای شعبه (اعتبارسنجی بازه/دوره با فراخواننده است).</summary>
        private async Task<(SalesComparisonResult? Result, string? Error)> ComputeAsync(SalesComparisonQuery q, CancellationToken ct)
        {
            var settings = await _settings.GetAsync(ct);
            var branches = await _db.Branches.AsNoTracking().OrderBy(b => b.Title).ToListAsync(ct);
            if (q.BranchId != null && branches.All(b => b.Id != q.BranchId)) return (null, "شعبه‌ی انتخاب‌شده پیدا نشد.");

            var salesQuery = _db.SepidzDailySales.AsNoTracking().Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To);
            if (q.BranchScoped) salesQuery = salesQuery.Where(s => s.BranchId == q.BranchId);
            var sales = await salesQuery.ToListAsync(ct);
            var maps = await _db.SepidzBranchMaps.AsNoTracking().ToListAsync(ct);

            // فاکتورهای فعال شعبه (کالا و غذای پرسنلی)؛ «مصرف مرکز» هرگز. جمع در حافظه (SQLite جمع decimal ندارد).
            var kinds = new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal };
            var invoiceQuery = _db.Invoices.AsNoTracking()
                .Where(i => i.Status == InvoiceStatuses.Active && i.BranchId != null && kinds.Contains(i.Kind) &&
                            i.SendDate >= q.From && i.SendDate <= q.To);
            if (q.BranchScoped) invoiceQuery = invoiceQuery.Where(i => i.BranchId == q.BranchId);
            var invoices = await invoiceQuery
                .Select(i => new { i.Id, i.Number, BranchId = i.BranchId!.Value, i.SendDate, i.Kind, i.Source, i.Total })
                .ToListAsync(ct);
            if (q.DayFilter != null)
            {
                // نمای شعبه: فقط روزهای ماه‌های تأییدشده (عدد ماه تأییدنشده هرگز جمع نمی‌شود)
                sales = sales.Where(s => q.DayFilter(s.SaleDate)).ToList();
                invoices = invoices.Where(i => q.DayFilter(i.SendDate)).ToList();
            }

            var res = new SalesComparisonResult
            {
                From = Iso(q.From), To = Iso(q.To), Granularity = q.Granularity,
                IncludeStaffMeal = q.IncludeStaffMeal, IncludeCredit = q.IncludeCredit,
                Configured = settings.IsConfigured,
                HasAnySales = await _db.SepidzDailySales.AnyAsync(ct),
                HasSalesInRange = sales.Count > 0,
                BranchOptions = branches.Select(b => new SalesBranchOption { Id = b.Id, Title = b.Title, IsActive = b.IsActive }).ToList()
            };
            if (res.HasAnySales)
            {
                res.LastFetchedAt = await _db.SepidzDailySales.MaxAsync(s => s.FetchedAt, ct);
                res.LastSaleDate = Iso(await _db.SepidzDailySales.MaxAsync(s => s.SaleDate, ct));
            }

            // فروشِ نگاشت‌نشده (نه «نادیده»): هشدار
            var ignored = maps.Where(m => m.Ignored).Select(m => m.SepidzBranchId).ToHashSet();
            res.Unmapped = sales.Where(s => s.BranchId == null && !ignored.Contains(s.SepidzBranchId))
                .GroupBy(s => s.SepidzBranchId)
                .Select(g => new UnmappedSepidzSales
                {
                    SepidzBranchId = g.Key,
                    Title = maps.FirstOrDefault(m => m.SepidzBranchId == g.Key)?.SepidzTitle is { Length: > 0 } mt ? mt : g.OrderByDescending(x => x.SaleDate).First().SepidzBranchTitle,
                    NetSales = g.Sum(x => ComparisonNet(x))
                })
                .Where(u => u.NetSales != 0)
                .OrderByDescending(u => u.NetSales).ToList();

            var mapped = sales.Where(s => s.BranchId != null && (q.BranchId == null || s.BranchId == q.BranchId)).ToList();
            var inv = invoices.Where(i => q.BranchId == null || i.BranchId == q.BranchId).ToList();

            // روز × شعبه
            var dayRows = new Dictionary<(int, DateOnly), SalesDayRow>();
            SalesDayRow Day(int branchId, DateOnly d)
            {
                if (!dayRows.TryGetValue((branchId, d), out var r))
                {
                    var b = branches.First(x => x.Id == branchId);
                    r = new SalesDayRow { Date = d, BranchId = branchId, BranchTitle = b.Title, Values = new SalesBucket { Key = Iso(d), End = Iso(d), Label = TehranTime.ToJalali(d) } };
                    dayRows[(branchId, d)] = r;
                }
                return r;
            }
            foreach (var s in mapped)
            {
                if (branches.All(b => b.Id != s.BranchId)) continue;
                var r = Day(s.BranchId!.Value, s.SaleDate);
                var v = r.Values;
                v.Payable += s.PayableTotal; v.Tax += s.TotalTax; v.Shipping += s.TotalShippingCost; v.Discount += s.TotalDiscount;
                var net = ComparisonNet(s);
                v.NetSalesAll += net; v.Credit += s.TotalDebit; v.InvoiceCount += s.InvoiceCount;
                v.NetSales += BaseSales(net, s.TotalDebit, q.IncludeCredit);
                v.HasSales = true;
                if (!string.IsNullOrEmpty(s.SepidzBranchTitle) && !r.SepidzTitles.Split("، ").Contains(s.SepidzBranchTitle))
                    r.SepidzTitles = r.SepidzTitles.Length == 0 ? s.SepidzBranchTitle : r.SepidzTitles + "، " + s.SepidzBranchTitle;
            }
            foreach (var i in inv)
            {
                if (branches.All(b => b.Id != i.BranchId)) continue;
                var v = Day(i.BranchId, i.SendDate).Values;
                if (i.Kind == InvoiceKinds.StaffMeal) v.ShippedStaffMeal += i.Total; else v.ShippedGoods += i.Total;
            }
            foreach (var r in dayRows.Values) Finish(r.Values, q.IncludeStaffMeal);
            res.Invoices = inv.Where(i => branches.Any(b => b.Id == i.BranchId))
                .Select(i => new SalesInvoiceRow
                {
                    Id = i.Id, Number = i.Number, SendDate = i.SendDate, BranchId = i.BranchId,
                    BranchTitle = branches.First(b => b.Id == i.BranchId).Title,
                    Kind = i.Kind, Source = i.Source, Total = i.Total,
                    InBase = i.Kind != InvoiceKinds.StaffMeal || q.IncludeStaffMeal
                })
                .OrderBy(i => i.SendDate).ThenBy(i => i.BranchTitle).ThenBy(i => i.Number).ToList();
            res.Days = dayRows.Values.OrderBy(r => r.Date).ThenBy(r => r.BranchTitle).ToList();

            // دوره‌های بازه (همه، حتی بدون داده)
            var buckets = new List<(DateOnly Start, DateOnly End)>();
            for (var d = q.From; d <= q.To;)
            {
                var start = SalesGranularity.Start(d, q.Granularity);
                var next = SalesGranularity.Next(start, q.Granularity);
                var end = next.AddDays(-1);
                buckets.Add((d, end < q.To ? end : q.To));
                d = next;
            }
            List<SalesBucket> Series(IEnumerable<SalesDayRow> rows)
            {
                var list = buckets.Select(b => new SalesBucket { Key = Iso(b.Start), End = Iso(b.End), Label = BucketLabel(b.Start, b.End, q.Granularity) }).ToList();
                foreach (var r in rows)
                {
                    var idx = buckets.FindIndex(b => r.Date >= b.Start && r.Date <= b.End);
                    if (idx >= 0) Add(list[idx], r.Values);
                }
                foreach (var b in list) Finish(b, q.IncludeStaffMeal);
                return list;
            }

            var mappedBranchIds = maps.Where(m => !m.Ignored && m.BranchId != null).Select(m => m.BranchId!.Value).ToHashSet();
            foreach (var g in res.Days.GroupBy(r => r.BranchId))
            {
                var b = branches.First(x => x.Id == g.Key);
                var total = new SalesBucket { Key = res.From, End = res.To, Label = "کل بازه" };
                foreach (var r in g) Add(total, r.Values);
                Finish(total, q.IncludeStaffMeal);
                res.Branches.Add(new SalesBranchSummary
                {
                    BranchId = b.Id,
                    Title = b.Title,
                    HasMapping = mappedBranchIds.Contains(b.Id),
                    SepidzTitles = maps.Where(m => !m.Ignored && m.BranchId == b.Id).Select(m => m.SepidzTitle).ToList(),
                    SalesDays = g.Count(r => r.Values.HasSales),
                    Total = total,
                    Series = Series(g)
                });
            }
            res.Branches = res.Branches.OrderByDescending(b => b.Total.NetSales).ThenBy(b => b.Title).ToList();
            res.Overall = Series(res.Days);
            var all = new SalesBucket { Key = res.From, End = res.To, Label = "کل بازه" };
            foreach (var r in res.Days) Add(all, r.Values);
            Finish(all, q.IncludeStaffMeal);
            res.Totals = all;
            return (res, null);
        }

        private static void Add(SalesBucket to, SalesBucket v)
        {
            to.Payable += v.Payable; to.Tax += v.Tax; to.Shipping += v.Shipping; to.Discount += v.Discount; to.NetSalesAll += v.NetSalesAll;
            to.Credit += v.Credit; to.NetSales += v.NetSales; to.InvoiceCount += v.InvoiceCount;
            to.ShippedGoods += v.ShippedGoods; to.ShippedStaffMeal += v.ShippedStaffMeal;
            to.HasSales |= v.HasSales;
        }

        private static void Finish(SalesBucket b, bool includeStaffMeal)
        {
            b.Shipped = b.ShippedGoods + (includeStaffMeal ? b.ShippedStaffMeal : 0m);
            b.FoodCostPct = Pct(b.Shipped, b.NetSales);
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static string BucketLabel(DateOnly start, DateOnly end, string g) => g switch
        {
            SalesGranularity.Monthly => TehranTime.JalaliMonthLabel(start),
            SalesGranularity.Yearly => "سال " + JalaliPeriod.Of(start).Year.ToString(CultureInfo.InvariantCulture),
            SalesGranularity.Weekly => TehranTime.ToJalali(start) + " تا " + TehranTime.ToJalali(end),
            _ => TehranTime.ToJalali(start)
        };

        // ---------------- اکسل ----------------

        /// <summary>اکسل: «روز به روز» (هر روز × شعبه)، «خلاصه شعب»، «ریز فاکتورهای ارسالی»، «مشخصات». مبالغ به واحد پول تنظیمات.</summary>
        public static byte[] BuildExcel(SalesComparisonResult r, string? branchTitle, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            decimal M(decimal v) => Math.Round(v / div, 0, MidpointRounding.AwayFromZero);
            using var wb = new XLWorkbook();

            var ws = wb.Worksheets.Add("روز به روز");
            ws.RightToLeft = true;
            var cu = " (" + currency + ")";
            var heads = new[]
            {
                "تاریخ", "ماه", "شعبه", "شعبه در سپیدز", "جمع قابل پرداخت" + cu, "مالیات" + cu, "کرایه" + cu,
                "فروش خالص" + cu, "فروش اعتباری (بدهکاری)" + cu, "فروش مبنای مقایسه" + cu, "تعداد فاکتور فروش",
                "بهای ارسالی کالا" + cu, "غذای پرسنلی ارسالی" + cu, "بهای ارسالی مبنا" + cu, "بهای ارسالی به فروش ٪"
            };
            Header(ws, heads);
            var row = 2;
            foreach (var d in r.Days)
            {
                var v = d.Values;
                ws.Cell(row, 1).Value = TehranTime.ToJalali(d.Date);
                ws.Cell(row, 2).Value = TehranTime.JalaliMonthLabel(d.Date);
                ws.Cell(row, 3).Value = d.BranchTitle;
                ws.Cell(row, 4).Value = d.SepidzTitles;
                Money(ws, row, 5, v, M);
                row++;
            }
            if (row == 2) ws.Cell(2, 1).Value = "بدون داده";
            else
            {
                ws.Cell(row, 1).Value = "جمع (" + r.Days.Count + " ردیف)";
                Money(ws, row, 5, r.Totals, M);
                ws.Row(row).Style.Font.Bold = true;
            }
            Format(ws, heads.Length, row);

            var sum = wb.Worksheets.Add("خلاصه شعب");
            sum.RightToLeft = true;
            var sh = new[] { "شعبه", "شعب سپیدز", "روزهای دارای فروش" }.Concat(heads.Skip(4)).ToArray();
            Header(sum, sh);
            row = 2;
            foreach (var b in r.Branches)
            {
                sum.Cell(row, 1).Value = b.Title;
                sum.Cell(row, 2).Value = b.HasMapping ? string.Join("، ", b.SepidzTitles) : "نگاشت نشده";
                sum.Cell(row, 3).Value = b.SalesDays;
                Money(sum, row, 4, b.Total, M);
                row++;
            }
            if (row > 2)
            {
                sum.Cell(row, 1).Value = "جمع";
                Money(sum, row, 4, r.Totals, M);
                sum.Row(row).Style.Font.Bold = true;
            }
            Format(sum, sh.Length, row);

            // ریز فاکتورهای ارسالی: هر فاکتور فعال (کالا و غذای پرسنلی) بازه؛ ستون «در بهای ارسالی مبنا» کلید غذای پرسنلی را نشان می‌دهد
            var det = wb.Worksheets.Add("ریز فاکتورهای ارسالی");
            det.RightToLeft = true;
            var dh = new[] { "شماره فاکتور", "تاریخ ارسال", "ماه", "شعبه", "نوع", "منبع", "در بهای ارسالی مبنا", "مبلغ فاکتور" + cu };
            Header(det, dh);
            row = 2;
            foreach (var i in r.Invoices)
            {
                det.Cell(row, 1).Value = i.Number;
                det.Cell(row, 2).Value = TehranTime.ToJalali(i.SendDate);
                det.Cell(row, 3).Value = TehranTime.JalaliMonthLabel(i.SendDate);
                det.Cell(row, 4).Value = i.BranchTitle;
                det.Cell(row, 5).Value = InvoiceKinds.Label(i.Kind);
                det.Cell(row, 6).Value = InvoiceSources.Label(i.Source);
                det.Cell(row, 7).Value = i.InBase ? "بله" : "خیر";
                det.Cell(row, 8).Value = M(i.Total);
                row++;
            }
            if (row == 2) det.Cell(2, 1).Value = "فاکتور فعالی در این بازه ارسال نشده";
            else
            {
                det.Cell(row, 1).Value = "جمع (" + r.Invoices.Count + " فاکتور)";
                det.Cell(row, 8).Value = M(r.Invoices.Sum(i => i.Total));
                det.Cell(row + 1, 1).Value = "جمع در بهای ارسالی مبنا";
                det.Cell(row + 1, 8).Value = M(r.Invoices.Where(i => i.InBase).Sum(i => i.Total));
                det.Range(row, 1, row + 1, dh.Length).Style.Font.Bold = true;
                row++;
            }
            det.Column(8).Style.NumberFormat.Format = "#,##0";
            det.Columns(1, dh.Length).AdjustToContents(1, Math.Min(row, 400));

            var info = wb.Worksheets.Add("مشخصات");
            info.RightToLeft = true;
            var lines = new List<(string, string)>
            {
                ("گزارش", "مقایسه فروش و بهای ارسالی"),
                ("بازه", TehranTime.ToJalali(DateOnly.Parse(r.From, CultureInfo.InvariantCulture)) + " تا " + TehranTime.ToJalali(DateOnly.Parse(r.To, CultureInfo.InvariantCulture))),
                ("شعبه", branchTitle ?? "همه‌ی شعب"),
                ("فروش خالص", "جمع قابل پرداخت − مالیات − کرایه + جمع تخفیف (سپیدز، گزارش مقایسه فروش شعب)"),
                ("فروش اعتباری (بدهکاری)", r.IncludeCredit ? "در فروش مبنا هست" : "از فروش مبنا کم شده"),
                ("بهای ارسالی", "جمع فاکتورهای فعال ارسالی به شعبه بر اساس تاریخ ارسال؛ کالا" + (r.IncludeStaffMeal ? " + غذای پرسنلی" : " (بدون غذای پرسنلی)") + "؛ برآورد مصرف مرکز هرگز"),
                ("بهای ارسالی به فروش ٪", "بهای ارسالی مبنا ÷ فروش مبنا × ۱۰۰"),
                ("واحد پول", currency),
                ("آخرین دریافت از سپیدز", r.LastFetchedAt == null ? "—" : TehranTime.ToJalali(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(r.LastFetchedAt.Value, TehranTime.Zone))))
            };
            if (r.Unmapped.Count > 0)
                lines.Add(("شعب سپیدز نگاشت‌نشده (در مقایسه نیستند)", string.Join("، ", r.Unmapped.Select(u => u.Title))));
            for (var i = 0; i < lines.Count; i++)
            {
                info.Cell(i + 1, 1).Value = lines[i].Item1;
                info.Cell(i + 1, 2).Value = lines[i].Item2;
            }
            info.Column(1).Style.Font.Bold = true;
            info.Column(1).Width = 34; info.Column(2).Width = 90;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        private static void Header(IXLWorksheet ws, string[] heads)
        {
            for (var c = 0; c < heads.Length; c++) ws.Cell(1, c + 1).Value = heads[c];
            var h = ws.Range(1, 1, 1, heads.Length);
            h.Style.Font.Bold = true;
            h.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
            ws.SheetView.FreezeRows(1);
        }

        private static void Money(IXLWorksheet ws, int row, int col, SalesBucket v, Func<decimal, decimal> m)
        {
            ws.Cell(row, col).Value = m(v.Payable);
            ws.Cell(row, col + 1).Value = m(v.Tax);
            ws.Cell(row, col + 2).Value = m(v.Shipping);
            ws.Cell(row, col + 3).Value = m(v.NetSalesAll);
            ws.Cell(row, col + 4).Value = m(v.Credit);
            ws.Cell(row, col + 5).Value = m(v.NetSales);
            ws.Cell(row, col + 6).Value = v.InvoiceCount;
            ws.Cell(row, col + 7).Value = m(v.ShippedGoods);
            ws.Cell(row, col + 8).Value = m(v.ShippedStaffMeal);
            ws.Cell(row, col + 9).Value = m(v.Shipped);
            if (v.FoodCostPct != null) ws.Cell(row, col + 10).Value = v.FoodCostPct.Value;
        }

        private static void Format(IXLWorksheet ws, int cols, int lastRow)
        {
            ws.Range(2, 1, Math.Max(2, lastRow), cols).Style.NumberFormat.Format = "#,##0";
            ws.Column(cols).Style.NumberFormat.Format = "0.00";
            ws.Columns(1, cols).AdjustToContents(1, Math.Min(lastRow, 400));
        }
    }
}
