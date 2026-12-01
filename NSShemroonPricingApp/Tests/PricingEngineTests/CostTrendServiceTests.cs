using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// کارت داشبورد «بهای تمام‌شده و فودکاست»: ماتریس طرح (ماه کامل، فیلتر غذا و شعبه، شکاف، روز بدون HIFO، وضعیت‌های مدل دوم،
/// بازه‌ی نامعتبر، نقش‌ها)، برابری با تب‌های فودکاست و مدل دوم، و بی‌تغییری رفتار قبلی بدون فیلترهای تازه.
/// </summary>
public class CostTrendServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 30);
    private static readonly DateOnly Eval = new(2026, 10, 10);
    private const int Steak = 5000, Pasta = 6000, Burger = 7000, Chicken = 1000;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _tajrish, _jordan;

    public CostTrendServiceTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        var t = new Branch { Title = "انبار شعبه تجریش", ErpFacilityId = 11 };
        var j = new Branch { Title = "انبار شعبه جردن", ErpFacilityId = 37 };
        db.Branches.AddRange(t, j);
        db.SaveChanges();
        _tajrish = t.Id; _jordan = j.Id;
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, SepidzTitle = "شیکاگو گریل قائم", BranchId = t.Id, Source = SepidzMapSources.Alias },
            new SepidzBranchMap { SepidzBranchId = 11, SepidzTitle = "فرش باکس جردن", BranchId = j.Id, Source = SepidzMapSources.Auto });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);
    private static DateOnly Oct(int d) => new(2026, 10, d);

    // ======================= داده‌ی آزمون =======================

    private void SeedRun(DateOnly date, params (int Pfa, string Kind, decimal? Hifo)[] items)
    {
        using var db = Db();
        db.HifoRuns.Add(new HifoRun
        {
            RunDate = date, SavedBy = "admin",
            Items = items.Select(i => new HifoRunItem
            {
                PfaId = i.Pfa, ProductId = i.Pfa / 10, Code = "c" + i.Pfa, Title = i.Pfa == Steak ? "استیک" : i.Pfa == Pasta ? "پاستا" : "کالا " + i.Pfa,
                Kind = i.Kind, Unit = i.Kind == ProductKinds.Final ? "عدد" : "کیلوگرم", HifoPrice = i.Hifo,
                HifoSource = i.Kind == ProductKinds.Raw ? HifoSources.Last : HifoSources.Bom
            }).ToList()
        });
        db.SaveChanges();
    }

    private void Link(long item, int pfa, string title)
    {
        using var db = Db();
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = item, ItemTitle = title, PfaId = pfa, PfaCode = "c" + pfa, PfaTitle = title, Confirmed = true, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    private void Sale(DateOnly day, int sepidzBranch, long item, decimal qty, decimal net)
    {
        using var db = Db();
        db.SepidzItemSales.Add(new SepidzItemSale
        {
            SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = "کالا " + item, Quantity = qty,
            GrossTotal = net, TotalDiscount = 0, NetSales = net, FetchedBy = "t"
        });
        db.SaveChanges();
    }

    /// <summary>استیک (۱) و پاستا (۲) در دو شعبه، روزهای ۲ تا ۶ اکتبر؛ اجرای HIFO اول اکتبر (و روز ارزیابی ۱۰ اکتبر)</summary>
    private void SeedStandard()
    {
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 400_000m), (Pasta, ProductKinds.Final, 200_000m), (Chicken, ProductKinds.Raw, 7_400_000m));
        Link(1, Steak, "استیک");
        Link(2, Pasta, "پاستا");
        for (var d = 2; d <= 6; d++)
        {
            Sale(Oct(d), 2, 1, 10 + d, (10 + d) * 1_000_000m);
            Sale(Oct(d), 11, 1, 5, 5 * 1_100_000m);
            Sale(Oct(d), 2, 2, 8, 8 * 500_000m);
        }
    }

    private sealed class Settings : ISettingsService
    {
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new PricingSettings());
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "http://erp", Username = "u", Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    private sealed class StubRuns : IHifoModel2RunService
    {
        public Model2Result? Result;
        public Model2Job? RunningJob;
        public readonly List<Model2Query> Started = new();
        public readonly List<Model2Query> Asked = new();
        public Model2Job Start(Model2Query q, int runId, string stamp, string startedBy) { Started.Add(q); return new Model2Job { Query = q, RunId = runId, Stamp = stamp, StartedBy = startedBy }; }
        public Model2Job? Get(Guid id) => null;
        public Model2Result? Cached(Model2Query q, int runId, string stamp) { Asked.Add(q); return Result; }
        public Model2Job? Running(Model2Query q, int runId, string stamp) => RunningJob;
    }

    private CostTrendService Svc(AppDbContext db, IHifoModel2RunService? runs = null)
        => new(db, new HifoFoodCostService(db, () => Today), runs ?? new StubRuns(), new Settings(), () => Today);

    private async Task<CostTrendResult> Trend(DateOnly from, DateOnly to, int[]? branches = null, int[]? pfas = null, IHifoModel2RunService? runs = null)
    {
        using var db = Db();
        var (r, err) = await Svc(db, runs).GetAsync(new CostTrendQuery { From = from, To = to, BranchIds = branches, PfaIds = pfas });
        Assert.Null(err);
        return r!;
    }

    private async Task<(FoodCostResult R, List<FoodCostDayRow> Days)> Daily(FoodCostQuery q)
    {
        using var db = Db();
        var (r, days, err) = await new HifoFoodCostService(db, () => Today).GetDailyAsync(q);
        Assert.Null(err);
        return (r!, days!);
    }

    // ======================= ماتریس طرح =======================

    [Fact]
    public async Task Month_AllDishes_EveryCalendarDay_GapsAreNull_SalesWeighted()
    {
        SeedStandard();
        // مهر ۱۴۰۵ = 2026-09-23 … 2026-10-22 (۳۰ روز)
        var r = await Trend(new DateOnly(2026, 9, 23), Oct(22));
        Assert.Equal(30, r.Points.Count);
        Assert.Equal("2026-09-23", r.Points[0].Date);
        Assert.Equal("2026-10-22", r.Points[^1].Date);
        Assert.Equal(5, r.SalesDays);
        // روز بدون فروش: همه null (نه صفر)
        var gap = r.Points.Single(p => p.Date == "2026-10-01");
        Assert.Null(gap.Price); Assert.Null(gap.HifoUnit); Assert.Null(gap.Fc1); Assert.Null(gap.Fc2);
        Assert.Equal(0m, gap.Quantity);
        // روز ۲ اکتبر: استیک ۱۲+۵، پاستا ۸ → وزنی با فروش
        var p2 = r.Points.Single(p => p.Date == "2026-10-02");
        decimal qty = 12 + 5 + 8, net = 12_000_000m + 5_500_000m + 4_000_000m, cost = 17 * 400_000m + 8 * 200_000m;
        Assert.Equal(qty, p2.Quantity);
        Assert.Equal(Math.Round(net / qty, 2), p2.Price);
        Assert.Equal(Math.Round(cost / qty, 2), p2.HifoUnit);
        Assert.Equal(Math.Round(cost / net * 100m, 2), p2.Fc1);
        // دوره = همان «فودکاست ٪ کل» تب فودکاست
        using var db = Db();
        var (fc, _) = await new HifoFoodCostService(db, () => Today).GetAsync(new FoodCostQuery { From = new DateOnly(2026, 9, 23), To = Oct(22) });
        Assert.Equal(fc!.TotalFoodCostPct, r.Period.Fc1);
        Assert.Equal(new[] { Pasta, Steak }.OrderBy(x => x), r.DishOptions.Select(o => o.PfaId).OrderBy(x => x));
        Assert.Equal(2, r.BranchOptions.Count);
    }

    [Fact]
    public async Task OneDishOneBranch_PeriodFc1_MatchesFoodCostTab()
    {
        SeedStandard();
        var r = await Trend(Oct(1), Oct(10), new[] { _tajrish }, new[] { Steak });
        using var db = Db();
        var (fc, _) = await new HifoFoodCostService(db, () => Today).GetAsync(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = _tajrish });
        var steak = fc!.Dishes.Single(d => d.PfaId == Steak);
        Assert.Equal(steak.FoodCostPct, r.Period.Fc1);
        Assert.Equal(steak.AvgPrice, r.Period.Price);
        Assert.Equal(steak.HifoCost, r.Period.HifoUnit);
        Assert.Equal(steak.Quantity, r.Period.Quantity);
        // پاستا و جردن بیرون
        Assert.Equal(Enumerable.Range(2, 5).Sum(d => 10m + d), r.Points.Sum(p => p.Quantity));
    }

    [Fact]
    public async Task BranchIds_EqualSumOfSingleBranchRuns_PfaIdsKeepOnlyThoseDishes()
    {
        SeedStandard();
        var both = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchIds = new[] { _tajrish, _jordan } });
        var t = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = _tajrish });
        var j = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = _jordan });
        foreach (var f in new Func<FoodCostDayRow, decimal>[] { x => x.Quantity, x => x.NetSales, x => x.HifoCostTotal, x => x.CoveredNet, x => x.CoveredQuantity })
            Assert.Equal(t.Days.Sum(f) + j.Days.Sum(f), both.Days.Sum(f));
        // هر روز هم
        foreach (var g in both.Days.GroupBy(d => d.Day))
            Assert.Equal(t.Days.Where(x => x.Day == g.Key).Sum(x => x.HifoCostTotal) + j.Days.Where(x => x.Day == g.Key).Sum(x => x.HifoCostTotal), g.Sum(x => x.HifoCostTotal));

        var onlyPasta = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), PfaIds = new[] { Pasta } });
        Assert.All(onlyPasta.Days, d => Assert.Equal(Pasta, d.PfaId));
        Assert.Equal(new[] { Pasta }, onlyPasta.R.Dishes.Select(d => d.PfaId));
        Assert.Equal(40m, onlyPasta.Days.Sum(d => d.Quantity));
    }

    [Fact]
    public async Task WithoutNewFields_ExistingResultsUnchanged()
    {
        SeedStandard();
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var branch in new int?[] { null, _tajrish })
        {
            var a = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = branch });
            var b = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = branch, BranchIds = Array.Empty<int>(), PfaIds = Array.Empty<int>() });
            Assert.Equal(JsonSerializer.Serialize(a.R, opts), JsonSerializer.Serialize(b.R, opts));
            Assert.Equal(JsonSerializer.Serialize(a.Days, opts), JsonSerializer.Serialize(b.Days, opts));
        }
        // یک شعبه در BranchIds = همان BranchId
        var one = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchIds = new[] { _tajrish } });
        var single = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = _tajrish });
        Assert.Equal(JsonSerializer.Serialize(single.Days, opts), JsonSerializer.Serialize(one.Days, opts));
        // کلید کش مدل دوم بدون فیلترهای تازه دقیقاً همان قبلی است
        var q = new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval };
        Assert.Equal("2026-10-01|2026-10-10|0|2026-10-10|7|s", HifoModel2RunService.Key(q, 7, "s"));
        Assert.NotEqual(HifoModel2RunService.Key(q, 7, "s"), HifoModel2RunService.Key(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval, PfaIds = new[] { Steak } }, 7, "s"));
        Assert.Equal(
            HifoModel2RunService.Key(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval, BranchIds = new[] { 2, 1 } }, 7, "s"),
            HifoModel2RunService.Key(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval, BranchIds = new[] { 1, 2, 2 } }, 7, "s"));
    }

    [Fact]
    public async Task DayWithoutRun_PriceShown_CostAndFcNull()
    {
        SeedRun(Oct(5), (Steak, ProductKinds.Final, 400_000m));
        Link(1, Steak, "استیک");
        Sale(Oct(3), 2, 1, 10, 6_000_000m); // پیش از هر اجرا
        Sale(Oct(6), 2, 1, 10, 6_000_000m);
        var r = await Trend(Oct(1), Oct(10));
        var p3 = r.Points.Single(p => p.Date == "2026-10-03");
        Assert.Equal(600_000m, p3.Price);
        Assert.Null(p3.HifoUnit);
        Assert.Null(p3.Fc1);
        var p6 = r.Points.Single(p => p.Date == "2026-10-06");
        Assert.Equal(400_000m, p6.HifoUnit);
        Assert.Equal(66.67m, p6.Fc1);
        Assert.Equal(1, r.CoveredDays);
        Assert.Equal(2, r.SalesDays);
    }

    [Fact]
    public async Task Model2_NoRunOnEndDate_EmptySeriesWithNote_NeverStarted()
    {
        SeedStandard();
        var runs = new StubRuns();
        var r = await Trend(Oct(1), Oct(10), runs: runs);
        Assert.Equal(CostTrendModel2Statuses.NoRun, r.Model2Status);
        Assert.Contains("قیمت مواد اولیه", r.Model2Note);
        Assert.Contains("بازه", r.Model2Note);
        Assert.Contains(NSShemroonPricingApp.Application.Common.TehranTime.ToJalali(Oct(10)), r.Model2Note);
        Assert.Contains("دقیقاً همین تاریخ", r.Model2Note);
        Assert.All(r.Points, p => Assert.Null(p.Fc2));
        Assert.Null(r.Period.Fc2);
        Assert.Empty(runs.Started);
        // شروع دستی هم 409 با noRun
        using var db = Db();
        var (job, status, err, noRun) = await Svc(db, runs).StartModel2Async(new CostTrendQuery { From = Oct(1), To = Oct(10) }, "fin");
        Assert.Null(job); Assert.Equal(409, status); Assert.True(noRun); Assert.Contains("قیمت مواد اولیه", err);
    }

    [Fact]
    public async Task Model2_RangeTooLong_Model1Works()
    {
        SeedStandard();
        // یک روز بیش از سقف مدل دوم
        var from = Oct(10).AddDays(-HifoModel2Service.MaxRangeDays);
        var r = await Trend(from, Oct(10));
        Assert.Equal(CostTrendModel2Statuses.TooLong, r.Model2Status);
        Assert.Contains(HifoModel2Service.MaxRangeDays.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Model2Note);
        Assert.NotNull(r.Period.Fc1);
        Assert.Equal(HifoModel2Service.MaxRangeDays + 1, r.Points.Count);
        using var db = Db();
        var (job, status, _, _) = await Svc(db).StartModel2Async(new CostTrendQuery { From = from, To = Oct(10) }, "fin");
        Assert.Null(job); Assert.Equal(400, status);
    }

    [Fact]
    public async Task Model2_NotComputed_Running_AndButtonStartsWithNormalizedQuery()
    {
        SeedStandard();
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m));
        var runs = new StubRuns();
        var r = await Trend(Oct(1), Oct(10), new[] { _tajrish }, new[] { Steak }, runs);
        Assert.Equal(CostTrendModel2Statuses.NotComputed, r.Model2Status);
        Assert.Empty(runs.Started); // بارگذاری هرگز محاسبه را شروع نمی‌کند
        // یک شعبه → BranchId (همان کلید تب مدل دوم)؛ روز ارزیابی = پایان بازه
        var asked = runs.Asked.Single();
        Assert.Equal(_tajrish, asked.BranchId);
        Assert.Null(asked.BranchIds);
        Assert.Equal(new[] { Steak }, asked.PfaIds);
        Assert.Equal(Oct(10), asked.EvalDate);

        runs.RunningJob = new Model2Job { Query = asked };
        r = await Trend(Oct(1), Oct(10), new[] { _tajrish }, new[] { Steak }, runs);
        Assert.Equal(CostTrendModel2Statuses.Running, r.Model2Status);
        Assert.Equal(runs.RunningJob.Id, r.Model2JobId);

        using var db = Db();
        var (job, status, _, _) = await Svc(db, runs).StartModel2Async(new CostTrendQuery { From = Oct(1), To = Oct(10), BranchIds = new[] { _jordan, _tajrish } }, "fin");
        Assert.NotNull(job); Assert.Equal(0, status);
        Assert.Equal(new[] { _tajrish, _jordan }.OrderBy(x => x), runs.Started.Single().BranchIds);
        Assert.Null(runs.Started.Single().BranchId);
    }

    [Fact]
    public async Task Model2_Cached_EachDayMatchesBreakdown()
    {
        SeedStandard();
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m));
        var erp = new FakeErpReader()
            .Product(500, 3, "5002005", "استیک", 1, "عدد")
            .Product(600, 3, "5003003", "پاستا", 1, "عدد")
            .Product(100, 1, "1001", "سینه مرغ", 2, "کیلوگرم")
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.05m, 2));
        Model2Result m2;
        using (var db = Db())
        {
            var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
            m2 = await svc.ComputeAsync(CostTrendService.Model2QueryOf(new CostTrendQuery { From = Oct(1), To = Oct(10), PfaIds = new[] { Steak } }), erp, new Model2EngineSettings(), "fin");
        }
        var r = await Trend(Oct(1), Oct(10), pfas: new[] { Steak }, runs: new StubRuns { Result = m2 });
        Assert.Equal(CostTrendModel2Statuses.Ok, r.Model2Status);
        var (b, err) = HifoModel2Service.Breakdown(m2, Steak);
        Assert.Null(err);
        Assert.Equal(5, b!.Days.Count);
        foreach (var d in b.Days) Assert.Equal(d.FoodCostPct, r.Points.Single(p => p.Date == d.Date).Fc2);
        Assert.Null(r.Points.Single(p => p.Date == "2026-10-01").Fc2);
        Assert.Equal(m2.TotalFoodCostPct, r.Period.Fc2);
        // ۰٫۰۵ کیلو × ۸٬۲۰۰٬۰۰۰ = ۴۱۰٬۰۰۰ برای هر عدد
        Assert.All(b.Days, d => Assert.Equal(410_000m, d.UnitCost));
    }

    [Fact]
    public async Task ZeroNetDish_PeriodFc1EqualsTabTotal_NotReSummedDays()
    {
        SeedStandard();
        // برگر با فروش خالص کل صفر/منفی ولی روزهای دارای HIFO: تب فودکاست آن را از جمع کل بیرون می‌گذارد
        SeedRun(Oct(7), (Burger, ProductKinds.Final, 100_000m));
        Link(4, Burger, "برگر");
        Sale(Oct(7), 2, 4, 20, 0m);
        Sale(Oct(8), 2, 4, 10, -1_000_000m);
        var r = await Trend(Oct(1), Oct(10));
        using var db = Db();
        var (fc, days, _) = await new HifoFoodCostService(db, () => Today).GetDailyAsync(new FoodCostQuery { From = Oct(1), To = Oct(10) });
        Assert.Equal(fc!.TotalFoodCostPct, r.Period.Fc1);
        // جمع دوباره‌ی روزها فرق دارد (همین خطا رفع شد)
        Assert.NotEqual(HifoFoodCostService.Sum("", days!).Fc1, r.Period.Fc1);
        Assert.NotNull(fc.Dishes.Single(d => d.PfaId == Steak).FoodCostPct);
        Assert.Null(fc.Dishes.Single(d => d.PfaId == Burger).FoodCostPct);
    }

    [Fact]
    public async Task PfaFilter_UnlinkedSalesNotCounted()
    {
        SeedStandard();
        Sale(Oct(3), 2, 999, 4, 800_000m); // اتصال‌نشده
        var (all, _) = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10) });
        Assert.Equal(800_000m, all.UnlinkedNetSales);
        var (only, _) = await Daily(new FoodCostQuery { From = Oct(1), To = Oct(10), PfaIds = new[] { Steak } });
        Assert.Equal(0m, only.UnlinkedNetSales);
        Assert.Empty(only.Unlinked);
    }

    [Fact]
    public void RunService_Running_MatchesSameKeyOnly_FilterKeysDistinct()
    {
        using var sp = new ServiceCollection().BuildServiceProvider();
        var runs = new HifoModel2RunService(sp.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HifoModel2RunService>.Instance);
        var q = new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Oct(10), BranchIds = new[] { 1, 2 } };
        var job = new Model2Job { Query = q, RunId = 7, Stamp = "s" };
        runs.Adopt(job);
        Assert.Same(job, runs.Running(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Oct(10), BranchIds = new[] { 2, 1 } }, 7, "s"));
        Assert.Null(runs.Running(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Oct(10), BranchIds = new[] { 1, 2 }, PfaIds = new[] { Steak } }, 7, "s"));
        Assert.Null(runs.Running(q, 8, "s"));
        Assert.Null(runs.Running(q, 7, "s2"));
        job.Status = RunStatuses.Succeeded;
        Assert.Null(runs.Running(q, 7, "s"));

        // فقط شعبه در برابر فقط غذا با همان شناسه‌ها: کلیدهای جدا
        var b = new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Oct(10), BranchIds = new[] { 5, 6 } };
        var p = new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Oct(10), PfaIds = new[] { 5, 6 } };
        Assert.NotEqual(b.FilterKey(), p.FilterKey());
        Assert.NotEqual(HifoModel2RunService.Key(b, 7, "s"), HifoModel2RunService.Key(p, 7, "s"));
        Assert.Equal(string.Empty, new Model2Query { BranchIds = Array.Empty<int>(), PfaIds = Array.Empty<int>() }.FilterKey());
    }

    [Fact]
    public async Task Model2_TwoBranchIds_LimitsSales_TitleListsBoth()
    {
        using (var db = Db())
        {
            var x = new Branch { Title = "انبار شعبه ونک", ErpFacilityId = 50 };
            db.Branches.Add(x);
            db.SaveChanges();
            db.SepidzBranchMaps.Add(new SepidzBranchMap { SepidzBranchId = 7, SepidzTitle = "ونک", BranchId = x.Id, Source = SepidzMapSources.Manual });
            db.SaveChanges();
        }
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 400_000m));
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m));
        Link(1, Steak, "استیک");
        for (var d = 2; d <= 4; d++) { Sale(Oct(d), 2, 1, 10, 10_000_000m); Sale(Oct(d), 11, 1, 5, 5_000_000m); Sale(Oct(d), 7, 1, 100, 100_000_000m); }
        var erp = new FakeErpReader()
            .Product(500, 3, "5002005", "استیک", 1, "عدد")
            .Product(100, 1, "1001", "سینه مرغ", 2, "کیلوگرم")
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.05m, 2));
        Model2Result m2;
        using (var db = Db())
        {
            var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
            m2 = await svc.ComputeAsync(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval, BranchIds = new[] { _tajrish, _jordan } }, erp, new Model2EngineSettings(), "fin");
        }
        var steak = Assert.Single(m2.Dishes);
        Assert.Equal(45m, steak.Quantity); // ۳ روز × (۱۰ + ۵)؛ ونک بیرون
        Assert.Contains("تجریش", m2.BranchTitle);
        Assert.Contains("جردن", m2.BranchTitle);
        Assert.DoesNotContain("ونک", m2.BranchTitle);
        Assert.Null(m2.BranchId);
        var (b, _) = HifoModel2Service.Breakdown(m2, Steak);
        Assert.Contains(b!.Notes, n => n.StartsWith("فقط فروش شعب «"));
    }

    [Fact]
    public async Task InvalidRange_PersianError()
    {
        using var db = Db();
        var svc = Svc(db);
        Assert.Equal("«از تاریخ» بعد از «تا تاریخ» است.", (await svc.GetAsync(new CostTrendQuery { From = Oct(10), To = Oct(1) })).Error);
        Assert.Contains("امروز", (await svc.GetAsync(new CostTrendQuery { From = Oct(1), To = Oct(31) })).Error);
        var ctl = new HifoCostTrendController(db, new HifoFoodCostService(db, () => Today), new StubRuns(), new Settings());
        Assert.IsType<BadRequestObjectResult>(await ctl.Get("2026-10-10", "2026-10-01", null, null, default));
        Assert.IsType<BadRequestObjectResult>(await ctl.Get("2026-10-01", "2026-10-10", "1,x", null, default));
        // بدنه‌ی POST با شناسه‌ی صفر یا منفی: همان 400 و پیام GET
        var bad = Assert.IsType<BadRequestObjectResult>(await ctl.StartModel2(new CostTrendModel2Request { From = "2026-10-01", To = "2026-10-10", BranchIds = new List<int> { 0 } }, default));
        Assert.Contains(HifoCostTrendController.BadIdsMessage, JsonSerializer.Serialize(bad.Value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.IsType<BadRequestObjectResult>(await ctl.StartModel2(new CostTrendModel2Request { From = "2026-10-01", To = "2026-10-10", PfaIds = new List<int> { -3 } }, default));
    }

    [Theory]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(Roles.Warehouse, 403, 403)]
    public async Task RoleGates_ViewersSee_WarehouseForbidden_StartAdminFinance(string role, int view, int start)
    {
        Assert.Equal(view, await PlatformMatrixTests.StatusFor(typeof(HifoCostTrendController), nameof(HifoCostTrendController.Get), role));
        Assert.Equal(start, await PlatformMatrixTests.StatusFor(typeof(HifoCostTrendController), nameof(HifoCostTrendController.StartModel2), role));
    }

    [Fact]
    public void FrontEnd_CardHiddenByDefault_UsesNewEndpoints()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "app.js"));
        var ui = File.ReadAllText(Path.Combine(root, "wwwroot", "shared", "js", "ui.js"));
        Assert.Contains("id=\"d-cost\" hidden", html);
        Assert.Contains("بهای تمام‌شده و فودکاست", html);
        Assert.True(html.IndexOf("id=\"d-sales\"", StringComparison.Ordinal) < html.IndexOf("id=\"d-cost\"", StringComparison.Ordinal));
        Assert.Contains("'/api/hifo/cost-trend?'", js);
        Assert.Contains("'/api/hifo/cost-trend/model2'", js);
        Assert.Contains("cfg.lines", ui);
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
