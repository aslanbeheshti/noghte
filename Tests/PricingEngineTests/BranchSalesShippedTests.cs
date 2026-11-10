using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using BranchRoles = NSSemroonBranchApp.Domain.Entities.BranchRoles;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-branch-dashboard-sales-vs-shipped.md: داشبورد شعبه «فروش در برابر مواد ارسالی از مرکز»
/// فقط برای ماه‌های «تأیید نهایی»شده (و فقط تا امروز)، با همان عددهای گزارش مرکزی؛ جدول تأیید با سابقه و «تغییر بعد از تأیید».
/// </summary>
public class BranchSalesShippedTests : IDisposable
{
    /// <summary>۱۸ آبان ۱۴۰۵</summary>
    private static readonly DateOnly Today = new(2026, 11, 9);
    private const int Mehr = 7, Aban = 8;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());

    public BranchSalesShippedTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    private (int T, int J, int S) Seed()
    {
        using var db = Db();
        var t = new Branch { Title = "انبار شعبه تجریش", ErpFacilityId = 11 };
        var j = new Branch { Title = "انبار شعبه جردن", ErpFacilityId = 37 };
        var s = new Branch { Title = "انبار شعبه سازمانی", ErpFacilityId = 41 };
        db.Branches.AddRange(t, j, s);
        db.SaveChanges();
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, SepidzTitle = "شیکاگو گریل قائم", BranchId = t.Id, Source = SepidzMapSources.Alias },
            new SepidzBranchMap { SepidzBranchId = 11, SepidzTitle = "فرش باکس جردن", BranchId = j.Id, Source = SepidzMapSources.Auto });
        Sale(db, t.Id, "2026-03-01", 800);                 // اسفند ۱۴۰۴
        Sale(db, t.Id, "2026-10-09", 1000, 90, 10);        // مهر: خالص ۹۰۰
        Sale(db, t.Id, "2026-10-10", 2000, debit: 500);    // مهر: ۲۰۰۰ (۵۰۰ اعتباری)
        Sale(db, t.Id, "2026-11-01", 5000);                // آبان
        Sale(db, j.Id, "2026-10-10", 500, 50, 50, sep: 11);
        Inv(db, t.Id, "2026-03-01", 200);
        Inv(db, t.Id, "2026-10-09", 270);
        Inv(db, t.Id, "2026-10-10", 600);
        Inv(db, t.Id, "2026-10-10", 100, InvoiceKinds.StaffMeal);
        Inv(db, t.Id, "2026-10-10", 999, status: InvoiceStatuses.Cancelled);
        Inv(db, t.Id, "2026-11-01", 1500);
        Inv(db, j.Id, "2026-10-10", 50);
        Inv(db, s.Id, "2026-10-10", 40);
        db.SaveChanges();
        return (t.Id, j.Id, s.Id);
    }

    private static void Sale(AppDbContext db, int branch, string day, decimal payable, decimal tax = 0, decimal ship = 0, decimal debit = 0, int sep = 2)
        => db.SepidzDailySales.Add(new SepidzDailySale { SepidzBranchId = sep, BranchId = branch, SaleDate = DateOnly.Parse(day), SepidzBranchTitle = "#" + sep, PayableTotal = payable, TotalTax = tax, TotalShippingCost = ship, TotalDebit = debit, InvoiceCount = 1 });

    private static int _n;
    private static void Inv(AppDbContext db, int? branch, string day, decimal total, string kind = InvoiceKinds.Goods, string status = InvoiceStatuses.Active)
        => db.Invoices.Add(new Invoice { Number = "T-" + Interlocked.Increment(ref _n), BranchId = branch, BranchTitle = "x", IssueDate = DateOnly.Parse(day), SendDate = DateOnly.Parse(day), PriceDate = DateOnly.Parse(day), Total = total, Kind = kind, Status = status, CreatedBy = "t" });

    private SalesComparisonService Cmp(AppDbContext db) => new(db, new SepidzSettingsService(db, _protector));

    private static InvoicePeriodApprovalRequest Req(int branch, int year, int month) => new() { BranchId = branch, Year = year, Month = month };

    private async Task Approve(int branch, int year, int month, DateOnly? today = null)
    {
        using var db = Db();
        Assert.Null(await new InvoicePeriodApprovalService(db).ApproveAsync(Req(branch, year, month), "fin", today ?? Today));
    }

    private async Task Withdraw(int branch, int year, int month)
    {
        using var db = Db();
        Assert.Null(await new InvoicePeriodApprovalService(db).WithdrawAsync(Req(branch, year, month), "fin", Today));
    }

    private async Task<BranchSalesShippedResult> View(int branch, string period, bool credit = true, bool meal = false, DateOnly? today = null)
    {
        using var db = Db();
        var (r, err) = await Cmp(db).GetBranchViewAsync(new BranchSalesShippedQuery { BranchId = branch, Period = period, IncludeCredit = credit, IncludeStaffMeal = meal, Today = today ?? Today });
        Assert.Null(err);
        return r!;
    }

    private async Task<SalesComparisonResult> Central(string from, string to, string g, int branch, bool credit = true, bool meal = false)
    {
        using var db = Db();
        var (r, err) = await Cmp(db).GetAsync(new SalesComparisonQuery { From = DateOnly.Parse(from), To = DateOnly.Parse(to), Granularity = g, BranchId = branch, IncludeCredit = credit, IncludeStaffMeal = meal });
        Assert.Null(err);
        return r!;
    }

    // ======================= ردیف‌های جدول پلن =======================

    [Fact]
    public async Task MonthApproved_YearView_MehrEqualsCentralTajrish_PastMonthsPending_LaterMonthsFuture()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr);
        var v = await View(t, BranchSalesPeriods.Year);

        Assert.Equal(SalesGranularity.Monthly, v.Granularity);
        Assert.Equal("2026-03-21", v.From); Assert.Equal("2027-03-20", v.To);
        Assert.Equal(12, v.Buckets.Count);
        Assert.Equal("فروردین", v.Buckets[0].Short); Assert.Equal("اسفند", v.Buckets[11].Short);

        var central = await Central("2026-03-21", "2027-03-20", SalesGranularity.Monthly, t);
        var cm = central.Overall.Single(b => b.Label == "مهر 1405");
        var mehr = v.Buckets.Single(b => b.Label == "مهر 1405");
        Assert.Equal(BranchBucketStatus.Approved, mehr.Status);
        Assert.Equal(cm.NetSales, mehr.NetSales); Assert.Equal(cm.Shipped, mehr.Shipped); Assert.Equal(cm.FoodCostPct, mehr.FoodCostPct);
        Assert.Equal(2900m, mehr.NetSales); Assert.Equal(870m, mehr.Shipped); Assert.Equal(30m, mehr.FoodCostPct);

        // آبان (ماه جاری) داده دارد ولی تأیید نشده: هیچ عددی؛ آذر تا اسفند «هنوز نیامده»
        var aban = v.Buckets.Single(b => b.Label == "آبان 1405");
        Assert.Equal(BranchBucketStatus.Pending, aban.Status);
        Assert.Null(aban.NetSales); Assert.Null(aban.Shipped); Assert.Null(aban.FoodCostPct);
        Assert.All(v.Buckets.Take(6), b => { Assert.Equal(BranchBucketStatus.Pending, b.Status); Assert.Null(b.NetSales); });
        Assert.All(v.Buckets.Skip(8), b => { Assert.Equal(BranchBucketStatus.Future, b.Status); Assert.Null(b.NetSales); Assert.Null(b.Shipped); });

        Assert.True(v.AnyApproved);
        Assert.Equal(2900m, v.Totals.NetSales); Assert.Equal(870m, v.Totals.Shipped); Assert.Equal(30m, v.Totals.FoodCostPct);
        Assert.Equal(new[] { "مهر 1405" }, v.ApprovedMonths);
        Assert.True(v.HasSepidzMapping);
    }

    [Fact]
    public async Task NothingApproved_NoNumbersAtAll()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr); // ماه دیگری؛ آبان (ماه جاری) تأیید نشده
        var v = await View(t, BranchSalesPeriods.Month);
        Assert.False(v.AnyApproved);
        Assert.All(v.Buckets, b => { Assert.Contains(b.Status, new[] { BranchBucketStatus.Pending, BranchBucketStatus.Future }); Assert.Null(b.NetSales); Assert.Null(b.Shipped); Assert.Null(b.FoodCostPct); });
        Assert.Null(v.Totals.NetSales); Assert.Null(v.Totals.Shipped); Assert.Null(v.Totals.FoodCostPct);
        Assert.Empty(v.ApprovedMonths);
    }

    [Fact]
    public async Task WeekAxis_SevenDays_FutureDaysNeverCounted()
    {
        var (t, _, _) = Seed();
        using (var db = Db())
        {
            Sale(db, t, "2026-10-15", 7777);   // پنجشنبه، بعد از «امروز»
            Inv(db, t, "2026-10-16", 3333);
            db.SaveChanges();
        }
        await Approve(t, 1405, Mehr);
        var v = await View(t, BranchSalesPeriods.Week, today: new DateOnly(2026, 10, 14)); // چهارشنبه ۲۲ مهر
        Assert.Equal(SalesGranularity.Daily, v.Granularity);
        Assert.Equal(new[] { "شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه" }, v.Buckets.Select(b => b.Short));
        Assert.Equal("2026-10-10", v.Buckets[0].Key); Assert.Equal("2026-10-16", v.Buckets[6].Key);
        Assert.All(v.Buckets.Take(5), b => Assert.Equal(BranchBucketStatus.Approved, b.Status));
        Assert.All(v.Buckets.Skip(5), b => { Assert.Equal(BranchBucketStatus.Future, b.Status); Assert.Null(b.NetSales); Assert.Null(b.Shipped); });
        Assert.Equal(2000m, v.Buckets[0].NetSales);
        Assert.Equal(600m, v.Buckets[0].Shipped);   // فقط کالای تجریش
        Assert.Equal(0m, v.Buckets[1].NetSales);    // روز تأییدشده‌ی بی‌داده = صفر
        Assert.Equal(2000m, v.Totals.NetSales);     // پنجشنبه (۷۷۷۷) و جمعه (۳۳۳۳) شمرده نمی‌شوند
        Assert.Equal(600m, v.Totals.Shipped);
    }

    [Fact]
    public async Task WeekStraddlingApprovedAndUnapprovedMonth()
    {
        var (t, _, _) = Seed();
        using (var db = Db())
        {
            Sale(db, t, "2026-10-22", 400);    // ۳۰ مهر
            Sale(db, t, "2026-10-23", 900);    // ۱ آبان
            Inv(db, t, "2026-10-23", 300);
            db.SaveChanges();
        }
        await Approve(t, 1405, Mehr, new DateOnly(2026, 10, 23));
        var v = await View(t, BranchSalesPeriods.Week, today: new DateOnly(2026, 10, 23)); // جمعه ۱ آبان
        Assert.Equal("2026-10-17", v.Buckets[0].Key);
        Assert.All(v.Buckets.Take(6), b => Assert.Equal(BranchBucketStatus.Approved, b.Status));
        Assert.Equal(400m, v.Buckets[5].NetSales);
        var fri = v.Buckets[6];
        Assert.Equal(BranchBucketStatus.Pending, fri.Status);
        Assert.Null(fri.NetSales); Assert.Null(fri.Shipped);
        Assert.Equal(400m, v.Totals.NetSales); Assert.Equal(0m, v.Totals.Shipped);
    }

    [Fact]
    public async Task MonthAxis_SaturdayWeeksClippedToMonth_ShortWeeksShowDayCount_FutureWeeks()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Aban);
        var v = await View(t, BranchSalesPeriods.Month);
        Assert.Equal(SalesGranularity.Weekly, v.Granularity);
        Assert.Equal(new[] { "2026-10-23", "2026-10-24", "2026-10-31", "2026-11-07", "2026-11-14", "2026-11-21" }, v.Buckets.Select(b => b.Key));
        Assert.Equal(new[] { "2026-10-23", "2026-10-30", "2026-11-06", "2026-11-13", "2026-11-20", "2026-11-21" }, v.Buckets.Select(b => b.End));
        Assert.Equal(new[] { "هفته 1 (1 روز)", "هفته 2", "هفته 3", "هفته 4", "هفته 5", "هفته 6 (1 روز)" }, v.Buckets.Select(b => b.Short));
        Assert.EndsWith("(1 روز)", v.Buckets[0].Label);
        Assert.Equal(new[] { 1, 7, 7, 7, 7, 1 }, v.Buckets.Select(b => b.Days));
        Assert.Equal(new[] { "approved", "approved", "approved", "approved", "future", "future" }, v.Buckets.Select(b => b.Status));
        Assert.Equal(5000m, v.Buckets[2].NetSales); Assert.Equal(1500m, v.Buckets[2].Shipped);
        Assert.Equal(5000m, v.Totals.NetSales);
    }

    [Fact]
    public async Task Yearly_StartsAtFirstApprovedYear_OnlyApprovedMonthsSummed_Partial()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1404, 12);
        await Approve(t, 1405, Mehr);
        var v = await View(t, BranchSalesPeriods.All);
        Assert.Equal(SalesGranularity.Yearly, v.Granularity);
        Assert.Equal(new[] { "1404", "1405" }, v.Buckets.Select(b => b.Short));
        Assert.Equal(new[] { "سال 1404", "سال 1405" }, v.Buckets.Select(b => b.Label));
        Assert.All(v.Buckets, b => Assert.Equal(BranchBucketStatus.Partial, b.Status));
        Assert.Equal(800m, v.Buckets[0].NetSales); Assert.Equal(200m, v.Buckets[0].Shipped);
        Assert.Equal(2900m, v.Buckets[1].NetSales); Assert.Equal(870m, v.Buckets[1].Shipped); // آبان (۵۰۰۰/۱۵۰۰) نیست
        Assert.Equal(3700m, v.Totals.NetSales);
        Assert.Equal(new[] { "اسفند 1404", "مهر 1405" }, v.ApprovedMonths);
        Assert.False(v.EarlierPending);

        // بدون تأیید ۱۴۰۴: نمودار از ۱۴۰۵ شروع می‌شود و داده‌ی قبلی فقط «قبل از آن: در انتظار تأیید» است
        await Withdraw(t, 1404, 12);
        var v2 = await View(t, BranchSalesPeriods.All);
        Assert.Equal(new[] { "1405" }, v2.Buckets.Select(b => b.Short));
        Assert.True(v2.EarlierPending);
    }

    [Fact]
    public async Task Yearly_MultiYearRange_StartsAtFirstApprovedYear_CappedAt15Years()
    {
        var (t, _, _) = Seed();
        using (var db = Db())
        {
            Sale(db, t, "2022-06-01", 111);   // ۱۴۰۱ (بدون تأیید)
            Sale(db, t, "2023-06-01", 222);   // ۱۴۰۲
            db.SaveChanges();
        }
        await Approve(t, 1402, 3);
        var v = await View(t, BranchSalesPeriods.All);
        Assert.Equal(new[] { "1402", "1403", "1404", "1405" }, v.Buckets.Select(b => b.Short));
        Assert.Equal(222m, v.Buckets[0].NetSales);
        Assert.Equal(new[] { "partial", "pending", "pending", "pending" }, v.Buckets.Select(b => b.Status));
        Assert.True(v.EarlierPending);

        // سقف ۱۵ سال
        using (var db = Db())
        {
            db.InvoicePeriodApprovals.Add(new InvoicePeriodApproval { BranchId = t, JalaliYear = 1385, JalaliMonth = 1, ApprovedBy = "old" });
            db.SaveChanges();
        }
        var capped = await View(t, BranchSalesPeriods.All);
        Assert.Equal(BranchSalesPeriods.MaxYears, capped.Buckets.Count);
        Assert.Equal("1391", capped.Buckets[0].Short);
    }

    [Fact]
    public async Task Yearly_BucketAcrossEsfandOfLeapYear()
    {
        var (t, _, _) = Seed();
        var esfandEnd = JalaliPeriod.MonthEnd(1403, 12);
        Assert.Equal(new DateOnly(2025, 3, 20), esfandEnd);              // ۱۴۰۳ کبیسه: ۳۰ اسفند
        Assert.Equal((1403, 12), JalaliPeriod.Of(esfandEnd));
        using (var db = Db())
        {
            Sale(db, t, "2025-03-20", 600);   // ۳۰ اسفند ۱۴۰۳ (تأییدشده)
            Sale(db, t, "2025-03-21", 900);   // ۱ فروردین ۱۴۰۴ (تأییدنشده)
            db.SaveChanges();
        }
        await Approve(t, 1403, 12);
        var v = await View(t, BranchSalesPeriods.All);
        Assert.Equal(new[] { "1403", "1404", "1405" }, v.Buckets.Select(b => b.Short));
        Assert.Equal("2025-03-20", v.Buckets[0].End);
        Assert.Equal("2025-03-21", v.Buckets[1].Key);
        Assert.Equal(600m, v.Buckets[0].NetSales);
        Assert.Equal(BranchBucketStatus.Pending, v.Buckets[1].Status);
        Assert.Null(v.Buckets[1].NetSales);
    }

    [Fact]
    public async Task Toggles_SameEffectAsCentral()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr);
        var v = await View(t, BranchSalesPeriods.Year, credit: false, meal: true);
        var c = await Central("2026-03-21", "2027-03-20", SalesGranularity.Monthly, t, credit: false, meal: true);
        var mehr = v.Buckets.Single(b => b.Label == "مهر 1405");
        var cm = c.Overall.Single(b => b.Label == "مهر 1405");
        Assert.Equal(2400m, mehr.NetSales); Assert.Equal(970m, mehr.Shipped);
        Assert.Equal(cm.NetSales, mehr.NetSales); Assert.Equal(cm.Shipped, mehr.Shipped); Assert.Equal(cm.FoodCostPct, mehr.FoodCostPct);
        Assert.False(v.IncludeCredit); Assert.True(v.IncludeStaffMeal);
    }

    // ======================= تأیید، لغو، سابقه =======================

    [Fact]
    public async Task ApproveThenWithdraw_BranchSeesThenNoLonger_AuditLogged()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr);
        await Approve(t, 1405, Mehr); // تأیید دوباره: همان یک ردیف، سابقه‌ی دوم
        using (var db = Db())
        {
            var row = Assert.Single(db.InvoicePeriodApprovals.ToList());
            Assert.Equal("fin", row.ApprovedBy);
            Assert.Equal(2900m, row.ApprovedNetSales);        // شامل اعتباری
            Assert.Equal(870m, row.ApprovedShippedGoods);
            Assert.Equal(100m, row.ApprovedShippedStaffMeal);
            Assert.Equal(2, db.InvoicePeriodApprovalLogs.Count(l => l.Action == InvoicePeriodApprovalActions.Approve));
        }
        Assert.Equal(2900m, (await View(t, BranchSalesPeriods.Year)).Buckets.Single(b => b.Label == "مهر 1405").NetSales);

        using (var db = Db())
        {
            var grid = await new InvoicePeriodApprovalService(db).GridAsync(1405, Today);
            var cell = grid.Branches.Single(b => b.BranchId == t).Months[Mehr - 1];
            Assert.True(cell.Approved); Assert.Equal("fin", cell.ApprovedBy);
            Assert.False(cell.ChangedSinceApproval);
            Assert.Equal(InvoicePeriodApprovalActions.Approve, cell.LastAction); Assert.Equal("fin", cell.LastBy); Assert.NotNull(cell.LastAt);
            Assert.True(grid.Branches.Single(b => b.BranchId == t).Months[Aban].IsFuture); // آذر
        }

        await Withdraw(t, 1405, Mehr);
        await Withdraw(t, 1405, Mehr); // دوباره: بی‌اثر و بی‌خطا
        using (var db = Db())
        {
            Assert.Equal(0, db.InvoicePeriodApprovals.Count());
            var w = Assert.Single(db.InvoicePeriodApprovalLogs.Where(l => l.Action == InvoicePeriodApprovalActions.Withdraw).ToList());
            Assert.Equal("fin", w.By); Assert.Equal(2900m, w.NetSales); Assert.Equal(870m, w.ShippedGoods); Assert.Equal(100m, w.ShippedStaffMeal);
            var cell = (await new InvoicePeriodApprovalService(db).GridAsync(1405, Today)).Branches.Single(b => b.BranchId == t).Months[Mehr - 1];
            Assert.False(cell.Approved);
            Assert.Equal(InvoicePeriodApprovalActions.Withdraw, cell.LastAction);
        }
        var after = await View(t, BranchSalesPeriods.Year);
        Assert.False(after.AnyApproved);
        Assert.Null(after.Buckets.Single(b => b.Label == "مهر 1405").NetSales);
    }

    [Fact]
    public async Task ChangedSinceApproval_AfterLaterInvoice_ClearedByReapprove()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr);
        using (var db = Db())
        {
            Inv(db, t, "2026-10-12", 55);   // فاکتور بعد از تأیید
            db.SaveChanges();
        }
        using (var db = Db())
        {
            var cell = (await new InvoicePeriodApprovalService(db).GridAsync(1405, Today)).Branches.Single(b => b.BranchId == t).Months[Mehr - 1];
            Assert.True(cell.ChangedSinceApproval);
        }
        // عدد شعبه زنده است
        Assert.Equal(925m, (await View(t, BranchSalesPeriods.Year)).Buckets.Single(b => b.Label == "مهر 1405").Shipped);
        await Approve(t, 1405, Mehr);
        using (var db = Db())
        {
            var cell = (await new InvoicePeriodApprovalService(db).GridAsync(1405, Today)).Branches.Single(b => b.BranchId == t).Months[Mehr - 1];
            Assert.False(cell.ChangedSinceApproval);
            Assert.Equal(925m, db.InvoicePeriodApprovals.Single().ApprovedShippedGoods);
        }
    }

    [Fact]
    public async Task Approve_Validation()
    {
        var (t, _, _) = Seed();
        using var db = Db();
        var svc = new InvoicePeriodApprovalService(db);
        Assert.Equal(400, (await svc.ApproveAsync(Req(t, 1405, 9), "fin", Today))!.Value.Status); // آذر هنوز نیامده
        Assert.Equal(400, (await svc.ApproveAsync(Req(t, 1405, 13), "fin", Today))!.Value.Status);
        Assert.Equal(404, (await svc.ApproveAsync(Req(9999, 1405, 7), "fin", Today))!.Value.Status);
        Assert.Equal(400, (await svc.ApproveAsync(Req(t, 1405, 7), null, Today))!.Value.Status);
        Assert.Equal(400, (await svc.ApproveAsync(Req(t, 1405, 7), "  ", Today))!.Value.Status);
        Assert.Equal(400, (await svc.WithdrawAsync(Req(t, 1405, 7), null, Today))!.Value.Status);
        Assert.Equal(400, (await svc.WithdrawAsync(Req(t, 1405, 7), "", Today))!.Value.Status);
        Assert.Null(await svc.ApproveAsync(Req(t, 1405, Aban), "fin", Today)); // ماه جاری مجاز
        Assert.Equal(0, db.InvoicePeriodApprovalLogs.Count(l => l.JalaliMonth == 7));
    }

    /// <summary>پیش از SaveChanges یک کار (یک‌بار) اجرا می‌کند: شبیه‌سازی مسابقه‌ی کاربر دیگر.</summary>
    private sealed class BeforeSave : SaveChangesInterceptor
    {
        public Action? Run;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            var r = Run; Run = null;
            r?.Invoke();
            return ValueTask.FromResult(result);
        }
    }

    private AppDbContext Hooked(BeforeSave hook) => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).AddInterceptors(hook).Options);

    [Fact]
    public async Task ApproveRace_UniqueViolationWithRowPresent_IsSuccess_OtherDbErrorRethrown()
    {
        var (t, _, _) = Seed();
        var hook = new BeforeSave
        {
            // کاربر دیگری همان لحظه همین ماه را تأیید می‌کند → درج ما به ایندکس یکتا می‌خورد
            Run = () => { using var other = Db(); other.InvoicePeriodApprovals.Add(new InvoicePeriodApproval { BranchId = t, JalaliYear = 1405, JalaliMonth = Mehr, ApprovedBy = "other" }); other.SaveChanges(); }
        };
        using (var db = Hooked(hook))
            Assert.Null(await new InvoicePeriodApprovalService(db).ApproveAsync(Req(t, 1405, Mehr), "fin", Today));
        using (var db = Db())
            Assert.Equal("other", db.InvoicePeriodApprovals.Single().ApprovedBy);

        // خطای دیگر دیتابیس (ردیفی ساخته نشده) بالا می‌رود
        var boom = new BeforeSave { Run = () => throw new DbUpdateException("disk full") };
        using (var db = Hooked(boom))
            await Assert.ThrowsAsync<DbUpdateException>(() => new InvoicePeriodApprovalService(db).ApproveAsync(Req(t, 1405, 6), "fin", Today));
        using (var db = Db())
            Assert.False(db.InvoicePeriodApprovals.Any(a => a.JalaliMonth == 6));
    }

    [Fact]
    public async Task WithdrawRace_ConcurrentWithdraw_IsIdempotent()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr);
        var hook = new BeforeSave
        {
            Run = () => { using var other = Db(); other.InvoicePeriodApprovals.RemoveRange(other.InvoicePeriodApprovals); other.SaveChanges(); }
        };
        using (var db = Hooked(hook))
            Assert.Null(await new InvoicePeriodApprovalService(db).WithdrawAsync(Req(t, 1405, Mehr), "fin", Today));
        using (var db = Db())
            Assert.Equal(0, db.InvoicePeriodApprovals.Count());
    }

    [Fact]
    public async Task Grid_Years_Clamp_InactiveBranchVisibility()
    {
        var (t, _, _) = Seed();
        int withData, idle;
        using (var db = Db())
        {
            var a = new Branch { Title = "انبار شعبه قدیمی", ErpFacilityId = 60, IsActive = false };
            var b = new Branch { Title = "انبار شعبه بسته", ErpFacilityId = 61, IsActive = false };
            db.Branches.AddRange(a, b);
            db.SaveChanges();
            Inv(db, a.Id, "2026-05-01", 10);   // ۱۴۰۵
            db.SaveChanges();
            withData = a.Id; idle = b.Id;
        }
        using (var db = Db())
        {
            var svc = new InvoicePeriodApprovalService(db);
            var g = await svc.GridAsync(null, Today);
            Assert.Equal(new[] { 1405, 1404 }, g.Years);   // از اولین سال دارای فروش/فاکتور (اسفند ۱۴۰۴)
            Assert.Equal(1405, g.Year);
            Assert.Contains(g.Branches, x => x.BranchId == withData && !x.IsActive);
            Assert.DoesNotContain(g.Branches, x => x.BranchId == idle);
            Assert.Contains(g.Branches, x => x.BranchId == t);

            Assert.Equal(1404, (await svc.GridAsync(1404, Today)).Year);
            Assert.DoesNotContain((await svc.GridAsync(1404, Today)).Branches, x => x.BranchId == withData);
            Assert.Equal(1405, (await svc.GridAsync(1399, Today)).Year);   // بیرون از فهرست → سال جاری
            Assert.Equal(1405, (await svc.GridAsync(1406, Today)).Year);   // آینده → سال جاری
        }
    }

    [Theory]
    [InlineData(Roles.Admin, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Warehouse, 403)]
    [InlineData(Roles.Viewer, 403)]
    public async Task ApprovalRoles(string role, int expected)
    {
        foreach (var a in new[] { "Grid", "Approve", "Withdraw" })
            Assert.Equal(expected, await PlatformMatrixTests.StatusFor(typeof(InvoicePeriodApprovalsController), a, role));
    }

    // ======================= endpoint شعبه =======================

    private BranchSalesShippedService Branch(AppDbContext db) => new(db, Cmp(db), new SettingsService(db, _protector));

    private static CurrentUserInfo Clerk(int facility) => new() { UserId = 1, FacilityId = facility, Role = BranchRoles.Branch };
    private static CurrentUserInfo Admin(bool all, params int[] allowed) => new() { UserId = 2, FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = all, AllowedFacilityIds = allowed };

    [Fact]
    public async Task BranchUser_SeesOwnBranch_OtherFacilityIs403_NoFacilityIs403()
    {
        var (t, _, _) = Seed();
        await Approve(t, 1405, Mehr);
        using var db = Db();
        var (r, err, status) = await Branch(db).GetAsync(Clerk(11), null, "year", true, false, Today);
        Assert.Equal(200, status); Assert.Null(err);
        Assert.True(r!.HasBranch); Assert.False(r.NeedsFacility); Assert.Empty(r.Facilities);
        Assert.Equal(t, r.Data!.BranchId);
        Assert.Equal(2900m, r.Data.Totals.NetSales);

        var (other, msg, st) = await Branch(db).GetAsync(Clerk(11), 37, "year", true, false, Today);
        Assert.Null(other); Assert.Equal(403, st); Assert.NotNull(msg);
        Assert.Equal(400, (await Branch(db).GetAsync(Clerk(11), null, "hourly", true, false, Today)).Status);

        // کاربر شعبه‌ی بی‌شعبه: ۴۰۳ (نه «شعبه انتخاب کنید»)
        var (none, noneMsg, noneSt) = await Branch(db).GetAsync(Clerk(0), null, "year", true, false, Today);
        Assert.Null(none); Assert.Equal(403, noneSt); Assert.Contains("شعبه", noneMsg);

        var ctl = typeof(SalesShippedController);
        Assert.Single(ctl.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false));
        Assert.Single(ctl.GetCustomAttributes(typeof(FacilityScopeAttribute), false));
        Assert.Equal(new[] { 37 }, FacilityScopeAttribute.RequestedFacilities(new Dictionary<string, object?> { ["facilityId"] = (int?)37 }));
    }

    [Fact]
    public void DuplicateErpFacility_ResolvesToActiveBranch_SameHelperForInvoicesAndDashboard()
    {
        // دیتابیس با ایندکس یکتای فیلترشده (ErpFacilityId) تکرار را نمی‌پذیرد؛ نگاشت در حافظه باز هم یکتا و قطعی است
        var map = BranchFacilityMap.Build(new[]
        {
            new Branch { Id = 3, Title = "ونک (قدیمی)", ErpFacilityId = 50, IsActive = false },
            new Branch { Id = 7, Title = "ونک", ErpFacilityId = 50, IsActive = true },
            new Branch { Id = 2, Title = "دستی", ErpFacilityId = null }
        });
        Assert.Equal(7, map[50].Id);
        Assert.Single(map);
        // هر دو فعال: کوچک‌ترین Id
        Assert.Equal(1, BranchFacilityMap.Build(new[] { new Branch { Id = 2, ErpFacilityId = 9 }, new Branch { Id = 1, ErpFacilityId = 9, IsActive = true } })[9].Id);

        // فاکتورهای انتقال و داشبورد شعبه هر دو همین تابع را صدا می‌زنند (هیچ GroupBy جدای دیگری نیست)
        foreach (var file in new[] { Path.Combine("Application", "Invoices", "TransferInvoiceService.cs"), Path.Combine("Modules", "Branch", "Application", "Services", "BranchSalesShippedService.cs") })
        {
            var src = File.ReadAllText(Path.Combine(SourceRoot(), file));
            Assert.Contains("BranchFacilityMap.Build(branches)", src);
            Assert.DoesNotContain("GroupBy(b => b.ErpFacilityId", src);
        }
    }

    [Fact]
    public async Task NoSepidzMapping_IsReported()
    {
        var (_, _, s) = Seed();
        await Approve(s, 1405, Mehr);
        using var db = Db();
        var (r, _, _) = await Branch(db).GetAsync(Clerk(41), null, "year", true, false, Today);
        Assert.False(r!.Data!.HasSepidzMapping);
        Assert.Equal(40m, r.Data.Totals.Shipped);
    }

    [Fact]
    public async Task SuperAdmin_PicksAllowedFacility_UnknownFacilityHasNoBranch()
    {
        var (t, _, _) = Seed();
        using var db = Db();
        var (none, _, _) = await Branch(db).GetAsync(Admin(false, 11, 37), null, "month", true, false, Today);
        Assert.True(none!.NeedsFacility); Assert.Null(none.Data);
        Assert.Equal(new[] { 11, 37 }, none.Facilities.Select(f => f.FacilityId).OrderBy(x => x));

        var (pick, _, _) = await Branch(db).GetAsync(Admin(false, 11, 37), 11, "month", true, false, Today);
        Assert.Equal(t, pick!.Data!.BranchId);
        Assert.Equal(403, (await Branch(db).GetAsync(Admin(false, 11), 41, "month", true, false, Today)).Status);

        var (unknown, _, _) = await Branch(db).GetAsync(Clerk(999), null, "month", true, false, Today);
        Assert.False(unknown!.HasBranch); Assert.Null(unknown.Data);
    }

    [Fact]
    public async Task Central_StillRejectsYearly()
    {
        using var db = Db();
        var (r, err) = await Cmp(db).GetAsync(new SalesComparisonQuery { From = Today, To = Today, Granularity = SalesGranularity.Yearly });
        Assert.Null(r); Assert.NotNull(err);
    }

    // ======================= صفحه‌ها =======================

    [Fact]
    public void BranchDashboardPage_OnlyTheNewCard_OldCardsHidden()
    {
        var html = Read("wwwroot", "branch", "dashboard.html");
        Assert.Contains("فروش در برابر مواد ارسالی از مرکز", html);
        Assert.Contains("/api/branch/SalesShipped", html);
        foreach (var s in new[] { "هفته جاری", "ماه جاری", "سال جاری", "سالانه", "شامل فروش اعتباری", "شامل غذای پرسنلی", "جمع فروش", "جمع مواد ارسالی از مرکز", "درصد (مواد ÷ فروش)", "در انتظار تأیید نهایی", "هنوز نیامده", "قبل از آن", "فروش سپیدز برای این شعبه وصل نیست", "UI.comboChart" })
            Assert.Contains(s, html);
        // شعبه‌ی به‌خاطرسپرده فقط با ۴۰۳/۴۰۴ پاک می‌شود
        Assert.Contains("(r.status === 403 || r.status === 404)", html);
        foreach (var s in new[] { "id=\"trendChart\"", "id=\"consChart\"", "id=\"stockoutList\"", "id=\"cmpTable\"", "'/api/branch/Dashboard'" })
            Assert.DoesNotContain(s, html);
        Assert.True(File.Exists(Path.Combine(SourceRoot(), "Modules", "Branch", "Application", "Services", "BranchDashboardService.cs")));
    }

    [Fact]
    public void CentralSalesPage_HasFinalApprovalPanel_AdminFinanceOnly()
    {
        var html = Read("wwwroot", "pricing", "index.html");
        Assert.Contains("تأیید نهایی فاکتورها", html);
        Assert.Contains("id=\"ap-grid\"", html);
        Assert.Contains("<div class=\"card\" id=\"ap-card\" hidden>", html);
        var js = Read("wwwroot", "pricing", "js", "app.js");
        Assert.Contains("/api/invoice-period-approvals", js);
        Assert.Contains("'/api/invoice-period-approvals/' + (on ? 'withdraw' : 'approve')", js);
        Assert.Contains("function apCan() { return ME.role === 'Admin' || ME.role === 'Finance'; }", js);
        Assert.Contains("تغییر بعد از تأیید", js);
        Assert.Contains("s + 'Z'", js);   // زمان UTC بدون منطقه
    }

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
