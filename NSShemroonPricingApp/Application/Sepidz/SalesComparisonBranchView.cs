using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>ابزار ماه و سال شمسی (روز تهران به DateOnly).</summary>
    public static class JalaliPeriod
    {
        private static readonly PersianCalendar Persian = new();

        public static (int Year, int Month) Of(DateOnly d)
        {
            var dt = d.ToDateTime(TimeOnly.MinValue);
            return (Persian.GetYear(dt), Persian.GetMonth(dt));
        }

        public static DateOnly MonthStart(int year, int month)
            => DateOnly.FromDateTime(Persian.ToDateTime(year, month, 1, 0, 0, 0, 0));

        public static DateOnly MonthEnd(int year, int month)
            => MonthStart(year, month).AddDays(Persian.GetDaysInMonth(year, month) - 1);

        public static DateOnly YearStart(int year) => MonthStart(year, 1);

        public static DateOnly YearEnd(int year) => MonthEnd(year, 12);

        private static readonly string[] Months =
            { "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور", "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند" };

        public static string MonthName(int month) => Months[month - 1];

        public static string WeekdayName(DateOnly d) => d.DayOfWeek switch
        {
            DayOfWeek.Saturday => "شنبه",
            DayOfWeek.Sunday => "یکشنبه",
            DayOfWeek.Monday => "دوشنبه",
            DayOfWeek.Tuesday => "سه‌شنبه",
            DayOfWeek.Wednesday => "چهارشنبه",
            DayOfWeek.Thursday => "پنجشنبه",
            _ => "جمعه"
        };
    }

    /// <summary>بازه‌های داشبورد شعبه.</summary>
    public static class BranchSalesPeriods
    {
        public const string Week = "week";
        public const string Month = "month";
        public const string Year = "year";
        public const string All = "all";

        /// <summary>«سالانه»: حداکثر این تعداد سال (از اولین سال دارای ماه تأییدشده)</summary>
        public const int MaxYears = 15;

        public static bool IsValid(string? p) => p is Week or Month or Year or All;

        /// <summary>محور هر بازه: هفته‌ی جاری → روزها، ماه جاری → هفته‌ها، سال جاری → ماه‌ها، سالانه → سال‌ها.</summary>
        public static string Granularity(string p) => p switch
        {
            Week => SalesGranularity.Daily,
            Month => SalesGranularity.Weekly,
            Year => SalesGranularity.Monthly,
            _ => SalesGranularity.Yearly
        };
    }

    public static class BranchBucketStatus
    {
        /// <summary>همه‌ی ماه‌های (گذشته‌ی) دوره تأیید نهایی شده‌اند</summary>
        public const string Approved = "approved";
        /// <summary>فقط بخشی از ماه‌های دوره (سالانه/سال جاری) تأیید شده؛ عدد فقط همان ماه‌ها</summary>
        public const string Partial = "partial";
        /// <summary>«در انتظار تأیید نهایی»: بدون عدد</summary>
        public const string Pending = "pending";
        /// <summary>«هنوز نیامده»: همه‌ی روزهای دوره بعد از امروز است؛ بدون عدد</summary>
        public const string Future = "future";
    }

    public class BranchSalesShippedQuery
    {
        /// <summary>dbo.Branches.Id</summary>
        public int BranchId { get; set; }
        public string Period { get; set; } = BranchSalesPeriods.Month;
        public bool IncludeCredit { get; set; } = true;
        public bool IncludeStaffMeal { get; set; }
        /// <summary>امروز تهران؛ روزهای بعد از آن هرگز شمرده نمی‌شوند</summary>
        public DateOnly Today { get; set; }
    }

    /// <summary>یک دوره‌ی محور نمودار شعبه. عددها فقط وقتی Status approved/partial (و فقط از روزهای ماه‌های تأییدشده تا امروز).</summary>
    public class BranchSalesBucket
    {
        public string Key { get; set; } = string.Empty;
        public string End { get; set; } = string.Empty;
        /// <summary>برچسب کامل (ارقام لاتین)</summary>
        public string Label { get; set; } = string.Empty;
        /// <summary>برچسب کوتاه محور: نام روز، «هفته ۱» (با تعداد روز اگر کوتاه است)، نام ماه یا سال</summary>
        public string Short { get; set; } = string.Empty;
        /// <summary>تعداد روزهای دوره (بعد از بریدن به بازه)</summary>
        public int Days { get; set; }
        public string Status { get; set; } = BranchBucketStatus.Pending;
        public decimal? NetSales { get; set; }
        public decimal? Shipped { get; set; }
        public decimal? FoodCostPct { get; set; }
    }

    public class BranchSalesTotals
    {
        public decimal? NetSales { get; set; }
        public decimal? Shipped { get; set; }
        public decimal? FoodCostPct { get; set; }
    }

    public class BranchSalesShippedResult
    {
        public string Period { get; set; } = string.Empty;
        public string Granularity { get; set; } = string.Empty;
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public bool IncludeCredit { get; set; }
        public bool IncludeStaffMeal { get; set; }
        public int BranchId { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        /// <summary>شعبه‌ای از سپیدز به این شعبه نگاشت شده است</summary>
        public bool HasSepidzMapping { get; set; }
        /// <summary>دست‌کم یک دوره (یا بخشی از آن) تأیید نهایی شده</summary>
        public bool AnyApproved { get; set; }
        /// <summary>«سالانه»: این شعبه پیش از اولین سال نمودار هم فروش یا فاکتور دارد (همه «در انتظار تأیید»)</summary>
        public bool EarlierPending { get; set; }
        public BranchSalesTotals Totals { get; set; } = new();
        public List<BranchSalesBucket> Buckets { get; set; } = new();
        /// <summary>ماه‌های تأییدشده‌ی داخل بازه، مثل «مهر 1405»</summary>
        public List<string> ApprovedMonths { get; set; } = new();
    }

    public partial class SalesComparisonService
    {
        /// <summary>
        /// نمای یک شعبه با همان محاسبه‌ی گزارش مرکزی (ComputeAsync با BranchId)، فقط روی روزهای ماه‌های «تأیید نهایی»شده تا امروز.
        /// دوره‌ای که هیچ ماه تأییدشده‌ای ندارد بدون عدد و «pending» است؛ دوره‌ای که سراسر بعد از امروز است «future».
        /// عدد هر دوره‌ی تأییدشده برابر همان دوره در گزارش مرکزی با فیلتر همین شعبه است.
        /// </summary>
        public async Task<(BranchSalesShippedResult? Result, string? Error)> GetBranchViewAsync(BranchSalesShippedQuery q, CancellationToken ct = default)
        {
            var period = (q.Period ?? "").Trim().ToLowerInvariant();
            if (!BranchSalesPeriods.IsValid(period)) return (null, "بازه باید هفته جاری، ماه جاری، سال جاری یا سالانه باشد.");
            var branch = await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == q.BranchId, ct);
            if (branch == null) return (null, "شعبه پیدا نشد.");

            var approvals = await _db.InvoicePeriodApprovals.AsNoTracking()
                .Where(a => a.BranchId == q.BranchId)
                .Select(a => new { a.JalaliYear, a.JalaliMonth })
                .ToListAsync(ct);
            var approved = approvals.Select(a => (a.JalaliYear, a.JalaliMonth)).ToHashSet();
            var today = q.Today;
            bool Counted(DateOnly d) => d <= today && approved.Contains(JalaliPeriod.Of(d));

            var g = BranchSalesPeriods.Granularity(period);
            var (ty, tm) = JalaliPeriod.Of(today);
            DateOnly from, to;
            var earlierPending = false;
            switch (period)
            {
                case BranchSalesPeriods.Week:
                    from = SalesGranularity.Start(today, SalesGranularity.Weekly);
                    to = from.AddDays(6);
                    break;
                case BranchSalesPeriods.Month:
                    from = JalaliPeriod.MonthStart(ty, tm);
                    to = JalaliPeriod.MonthEnd(ty, tm);
                    break;
                case BranchSalesPeriods.Year:
                    from = JalaliPeriod.YearStart(ty);
                    to = JalaliPeriod.YearEnd(ty);
                    break;
                default:
                    // سالانه: از اولین سال دارای ماه تأییدشده (سال‌های قبل‌تر همه «در انتظار»اند) تا سال جاری؛ حداکثر ۱۵ سال
                    var firstYear = approvals.Count > 0 ? Math.Min(ty, approvals.Min(a => a.JalaliYear)) : ty;
                    firstYear = Math.Max(firstYear, ty - BranchSalesPeriods.MaxYears + 1);
                    from = JalaliPeriod.YearStart(firstYear);
                    to = JalaliPeriod.YearEnd(ty);
                    var kinds = new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal };
                    var start = from;
                    earlierPending =
                        await _db.SepidzDailySales.AsNoTracking().AnyAsync(s => s.BranchId == q.BranchId && s.SaleDate < start, ct) ||
                        await _db.Invoices.AsNoTracking().AnyAsync(i => i.BranchId == q.BranchId && i.Status == InvoiceStatuses.Active && kinds.Contains(i.Kind) && i.SendDate < start, ct);
                    break;
            }

            var (r, err) = await ComputeAsync(new SalesComparisonQuery
            {
                From = from, To = to, BranchId = q.BranchId, Granularity = g,
                IncludeCredit = q.IncludeCredit, IncludeStaffMeal = q.IncludeStaffMeal,
                BranchScoped = true, DayFilter = Counted
            }, ct);
            if (r == null) return (null, err);

            var res = new BranchSalesShippedResult
            {
                Period = period, Granularity = g, From = r.From, To = r.To,
                IncludeCredit = q.IncludeCredit, IncludeStaffMeal = q.IncludeStaffMeal,
                BranchId = branch.Id, BranchTitle = branch.Title, EarlierPending = earlierPending,
                HasSepidzMapping = await _db.SepidzBranchMaps.AsNoTracking().AnyAsync(m => !m.Ignored && m.BranchId == branch.Id, ct)
            };

            var week = 0;
            foreach (var b in r.Overall)
            {
                var start = DateOnly.ParseExact(b.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var end = DateOnly.ParseExact(b.End, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var days = end.DayNumber - start.DayNumber + 1;
                string status;
                if (start > today) status = BranchBucketStatus.Future;
                else
                {
                    // فقط ماه‌هایی که تا امروز شروع شده‌اند (ماه‌های آینده‌ی سال جاری «تأییدنشده» حساب نمی‌شوند)
                    var last = end < today ? end : today;
                    int total = 0, ok = 0;
                    for (var m = SalesGranularity.Start(start, SalesGranularity.Monthly); m <= last; m = SalesGranularity.Next(m, SalesGranularity.Monthly))
                    {
                        total++;
                        if (approved.Contains(JalaliPeriod.Of(m))) ok++;
                    }
                    status = ok == 0 ? BranchBucketStatus.Pending : ok == total ? BranchBucketStatus.Approved : BranchBucketStatus.Partial;
                }
                var (by, bm) = JalaliPeriod.Of(start);
                var shortWeek = g == SalesGranularity.Weekly && days < 7;
                var dayNote = " (" + days.ToString(CultureInfo.InvariantCulture) + " روز)";
                var bucket = new BranchSalesBucket
                {
                    Key = b.Key, End = b.End, Status = status, Days = days,
                    Label = g == SalesGranularity.Daily ? JalaliPeriod.WeekdayName(start) + " " + b.Label : b.Label + (shortWeek ? dayNote : ""),
                    Short = g switch
                    {
                        SalesGranularity.Daily => JalaliPeriod.WeekdayName(start),
                        SalesGranularity.Weekly => "هفته " + (++week).ToString(CultureInfo.InvariantCulture) + (shortWeek ? dayNote : ""),
                        SalesGranularity.Monthly => JalaliPeriod.MonthName(bm),
                        _ => by.ToString(CultureInfo.InvariantCulture)
                    }
                };
                if (status is BranchBucketStatus.Approved or BranchBucketStatus.Partial)
                {
                    bucket.NetSales = b.NetSales;
                    bucket.Shipped = b.Shipped;
                    bucket.FoodCostPct = b.FoodCostPct;
                }
                res.Buckets.Add(bucket);
            }

            res.AnyApproved = res.Buckets.Any(b => b.Status is BranchBucketStatus.Approved or BranchBucketStatus.Partial);
            if (res.AnyApproved)
            {
                res.Totals = new BranchSalesTotals { NetSales = r.Totals.NetSales, Shipped = r.Totals.Shipped, FoodCostPct = r.Totals.FoodCostPct };
                for (var m = SalesGranularity.Start(from, SalesGranularity.Monthly); m <= to && m <= today; m = SalesGranularity.Next(m, SalesGranularity.Monthly))
                {
                    var (y, mo) = JalaliPeriod.Of(m);
                    if (approved.Contains((y, mo))) res.ApprovedMonths.Add(JalaliPeriod.MonthName(mo) + " " + y.ToString(CultureInfo.InvariantCulture));
                }
            }
            return (res, null);
        }
    }
}
