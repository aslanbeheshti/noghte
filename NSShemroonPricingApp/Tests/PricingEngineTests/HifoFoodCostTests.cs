using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.BackgroundJobs;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Infrastructure.Sepidz;

namespace PricingEngineTests;

/// <summary>
/// «فودکاست ٪ (سپیدز)» ماژول HIFO: دریافت «خلاصه فروش به تفکیک کالا» (سپیدز جعلی؛ هرگز سرور واقعی)، اتصال کالا،
/// و محاسبه‌ی فودکاست (همه‌ی ردیف‌های ماتریس طرح).
/// </summary>
public class HifoFoodCostTests : IDisposable
{
    private const string BaseUrl = "http://93.118.106.1:44800";
    private const string Password = "pw-secret-۱۲۳";
    private static readonly DateOnly Today = new(2026, 10, 30);
    // ۱۴۰۵/۰۸/۰۳ = 2026-10-25، ۱۴۰۵/۰۸/۰۵ = 2026-10-27، ۱۴۰۵/۰۸/۰۶ = 2026-10-28
    private static readonly DateOnly D0803 = new(2026, 10, 25), D0805 = new(2026, 10, 27), D0806 = new(2026, 10, 28);
    private const int Kabab = 900, Pasta = 901, Burger = 902;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());
    private readonly int _tajrish, _jordan;

    public HifoFoodCostTests()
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
            new SepidzBranchMap { SepidzBranchId = 11, SepidzTitle = "فرش باکس جردن", BranchId = j.Id, Source = SepidzMapSources.Auto },
            new SepidzBranchMap { SepidzBranchId = 1, SepidzTitle = "دفتر مرکزی", Ignored = true, Source = SepidzMapSources.Manual },
            new SepidzBranchMap { SepidzBranchId = 5, SepidzTitle = "سهیل", Source = SepidzMapSources.None });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    // ======================= داده‌ی آزمون =======================

    private void SeedRun(DateOnly date, params (int Pfa, string Code, string Title, string Kind, decimal? Hifo, bool Incomplete)[] items)
    {
        using var db = Db();
        db.HifoRuns.Add(new HifoRun
        {
            RunDate = date, SavedBy = "admin",
            Items = items.Select(i => new HifoRunItem
            {
                PfaId = i.Pfa, ProductId = i.Pfa, Code = i.Code, Title = i.Title, Kind = i.Kind, Unit = "عدد",
                HifoPrice = i.Hifo, HifoSource = i.Kind == ProductKinds.Raw ? HifoSources.Last : HifoSources.Bom, Incomplete = i.Incomplete
            }).ToList()
        });
        db.SaveChanges();
    }

    private static (int, string, string, string, decimal?, bool) Final(int pfa, decimal? hifo, bool incomplete = false, string? title = null)
        => (pfa, pfa switch { Kabab => "5001001", Pasta => "5003003", Burger => "5004004", _ => "x" + pfa },
            title ?? (pfa switch { Kabab => "کباب کوبیده", Pasta => "پاستا آلفردو", Burger => "برگر", _ => "غذا" }), ProductKinds.Final, hifo, incomplete);

    private void Sale(DateOnly day, int sepidzBranch, long item, decimal qty, decimal net, string title = "کالا")
    {
        using var db = Db();
        db.SepidzItemSales.Add(new SepidzItemSale
        {
            SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = title, Quantity = qty,
            GrossTotal = net, TotalDiscount = 0, NetSales = net, FetchedBy = "t"
        });
        db.SaveChanges();
    }

    private void Link(long item, int? pfa, bool confirmed = true, bool ignored = false, string title = "کالا")
    {
        using var db = Db();
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = item, ItemTitle = title, PfaId = pfa, Confirmed = confirmed, Ignored = ignored, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    private async Task<FoodCostResult> FoodCost(DateOnly from, DateOnly to, int? branch = null)
    {
        using var db = Db();
        var (r, err) = await new HifoFoodCostService(db, () => Today).GetAsync(new FoodCostQuery { From = from, To = to, BranchId = branch });
        Assert.Null(err);
        return r!;
    }

    // ======================= ماتریس طرح =======================

    [Fact]
    public async Task DayFoodCost_IsHifoOverNetPerQty()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(5001001, Kabab);
        Sale(D0803, 2, 5001001, 10, 6_000_000m);

        var d = Assert.Single((await FoodCost(D0803, D0803)).Dishes);
        Assert.Equal(600_000m, d.AvgPrice);
        Assert.Equal(400_000m, d.HifoCost);
        Assert.Equal(66.67m, d.FoodCostPct);
        Assert.Equal(66.7m, Math.Round(d.FoodCostPct!.Value, 1));
        // معیار پذیرش: HIFO ÷ (خالص ÷ مقدار) × ۱۰۰
        Assert.Equal(Math.Round(400_000m / (6_000_000m / 10m) * 100m, 2), d.FoodCostPct);
        Assert.Equal(new[] { "2026-10-25" }, d.HifoRunDates);
        Assert.Null(d.Reason);
        Assert.Equal("کباب کوبیده", d.Title);
        Assert.Equal("عدد", d.Unit);
    }

    [Fact]
    public async Task Period_TwoBranches_WeightedPrice_AndPerBranchRows()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(5001001, Kabab);
        Sale(D0805, 2, 5001001, 10, 6_000_000m);   // A = تجریش
        Sale(D0806, 11, 5001001, 30, 15_000_000m); // B = جردن

        var r = await FoodCost(D0805, D0806);
        var d = Assert.Single(r.Dishes);
        Assert.Equal(40m, d.Quantity);
        Assert.Equal(525_000m, d.AvgPrice);
        Assert.Equal(76.19m, d.FoodCostPct);
        Assert.Equal(76.2m, Math.Round(d.FoodCostPct!.Value, 1));
        var a = d.Branches!.Single(b => b.BranchId == _tajrish);
        var b2 = d.Branches!.Single(b => b.BranchId == _jordan);
        Assert.Equal(66.67m, a.FoodCostPct);
        Assert.Equal(80.00m, b2.FoodCostPct);
        Assert.Equal("انبار شعبه جردن", b2.BranchTitle);
        Assert.Equal(76.19m, r.TotalFoodCostPct);

        // فیلتر شعبه
        var onlyA = Assert.Single((await FoodCost(D0805, D0806, _tajrish)).Dishes);
        Assert.Equal(66.67m, onlyA.FoodCostPct);
    }

    [Fact]
    public async Task HifoRunFallback_UsesLatestRunOnOrBeforeDay()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        SeedRun(D0806, Final(Kabab, 999_000m));
        Link(5001001, Kabab);
        Sale(D0805, 2, 5001001, 10, 6_000_000m);

        var d = Assert.Single((await FoodCost(D0805, D0805)).Dishes);
        Assert.Equal(new[] { "2026-10-25" }, d.HifoRunDates);
        Assert.Equal("1405/08/03", NSShemroonPricingApp.Application.Common.TehranTime.ToJalali(D0803));
        Assert.Equal(400_000m, d.HifoCost);
    }

    [Fact]
    public async Task Period_HifoChangesInsidePeriod_IsQtyWeighted()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        SeedRun(D0806, Final(Kabab, 500_000m));
        Link(5001001, Kabab);
        Sale(D0805, 2, 5001001, 10, 6_000_000m);  // HIFO 400k
        Sale(D0806, 2, 5001001, 30, 18_000_000m); // HIFO 500k

        var r = await FoodCost(D0805, D0806);
        var d = Assert.Single(r.Dishes);
        Assert.Equal(475_000m, d.HifoCost);    // (10×400k + 30×500k) ÷ 40
        Assert.Equal(600_000m, d.AvgPrice);
        Assert.Equal(79.17m, d.FoodCostPct);   // 475k ÷ 600k
        Assert.Equal(new[] { "2026-10-25", "2026-10-28" }, d.HifoRunDates);
        Assert.Equal(2, r.Days.Count);
        Assert.Equal(66.67m, r.Days.Single(x => x.Date == "2026-10-27").FoodCostPct);
        Assert.Equal(83.33m, r.Days.Single(x => x.Date == "2026-10-28").FoodCostPct);
    }

    [Fact]
    public async Task NoHifoRunOnOrBeforeDay_ShowsDashWithReason()
    {
        SeedRun(D0806, Final(Kabab, 400_000m));
        Link(5001001, Kabab);
        Sale(D0805, 2, 5001001, 10, 6_000_000m);

        var d = Assert.Single((await FoodCost(D0805, D0805)).Dishes);
        Assert.Null(d.FoodCostPct);
        Assert.Equal("اجرای HIFO پیش از این روز نیست", d.Reason);
        Assert.Equal(600_000m, d.AvgPrice);
    }

    [Fact]
    public async Task PartialCoverage_FoodCostOnCoveredDaysOnly_WithWarning()
    {
        SeedRun(D0806, Final(Kabab, 400_000m));
        Link(5001001, Kabab);
        Sale(D0805, 2, 5001001, 10, 9_000_000m); // بدون HIFO
        Sale(D0806, 2, 5001001, 10, 6_000_000m);

        var d = Assert.Single((await FoodCost(D0805, D0806)).Dishes);
        Assert.Equal(66.67m, d.FoodCostPct);
        Assert.Equal(750_000m, d.AvgPrice); // میانگین قیمت همه‌ی روزها
        Assert.Equal(1, d.CoveredDays);
        Assert.Equal(2, d.SalesDays);
        Assert.Contains(d.Warnings, w => w.Contains("بدون HIFO"));
    }

    [Fact]
    public async Task UnlinkedSoldItem_IsListedWithSuggestion_NotInDishes()
    {
        SeedRun(D0803, Final(Kabab, 400_000m), Final(Pasta, 300_000m));
        Link(5003099, Pasta, confirmed: false, title: "پاستا آلفردو"); // پیشنهاد ذخیره‌شده، هنوز تأیید نشده
        Sale(D0803, 2, 5003099, 5, 4_000_000m, "پاستا آلفردو");
        Sale(D0803, 2, 5001001, 2, 1_000_000m, "کباب کوبیده"); // بدون ردیف اتصال

        var r = await FoodCost(D0803, D0803);
        Assert.Empty(r.Dishes);
        Assert.Equal(2, r.Unlinked.Count);
        var pasta = r.Unlinked.Single(u => u.ItemNumber == 5003099);
        Assert.Equal(Pasta, pasta.SuggestedPfaId);
        Assert.Equal(SepidzItemMapSources.Name, pasta.SuggestedSource);
        var kabab = r.Unlinked.Single(u => u.ItemNumber == 5001001);
        Assert.Equal(Kabab, kabab.SuggestedPfaId);
        Assert.Equal(SepidzItemMapSources.Code, kabab.SuggestedSource);
        Assert.Equal(5_000_000m, r.UnlinkedNetSales);
    }

    [Fact]
    public async Task IgnoredItem_IsExcludedEverywhere()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(5011080, null, confirmed: false, ignored: true, title: "کاتلری");
        Sale(D0803, 2, 5011080, 11, 1_100_000m, "کاتلری");
        var r = await FoodCost(D0803, D0803);
        Assert.Empty(r.Dishes);
        Assert.Empty(r.Unlinked);
        Assert.Equal(1, r.IgnoredItems);
    }

    [Fact]
    public async Task LinkedDish_IncompleteHifo_ShowsPctWithTag_NullHifo_ShowsDash()
    {
        SeedRun(D0803, Final(Kabab, 400_000m, incomplete: true), Final(Pasta, null, incomplete: true));
        Link(1, Kabab); Link(2, Pasta);
        Sale(D0803, 2, 1, 10, 6_000_000m);
        Sale(D0803, 2, 2, 10, 6_000_000m);

        var r = await FoodCost(D0803, D0803);
        var k = r.Dishes.Single(d => d.PfaId == Kabab);
        Assert.Equal(66.67m, k.FoodCostPct);
        Assert.True(k.Incomplete);
        var p = r.Dishes.Single(d => d.PfaId == Pasta);
        Assert.Null(p.FoodCostPct);
        Assert.Equal(HifoFoodCostService.ReasonNoPrice, p.Reason);
    }

    [Fact]
    public async Task LinkedPfaMissingFromRun_ShowsDash()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(3, Burger);
        Sale(D0803, 2, 3, 10, 6_000_000m);
        var d = Assert.Single((await FoodCost(D0803, D0803)).Dishes);
        Assert.Null(d.FoodCostPct);
        Assert.Equal(HifoFoodCostService.ReasonNotInRun, d.Reason);
    }

    [Theory]
    [InlineData(0, 6_000_000)]
    [InlineData(10, 0)]
    [InlineData(10, -100)]
    public async Task ZeroQuantityOrNonPositiveNet_ShowsDash(int qty, int net)
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0803, 2, 1, qty, net);
        var d = Assert.Single((await FoodCost(D0803, D0803)).Dishes);
        Assert.Null(d.FoodCostPct);
        Assert.Equal(HifoFoodCostService.ReasonZeroSales, d.Reason);
    }

    [Fact]
    public async Task UnmappedOrIgnoredSepidzBranchSales_AreNotCounted_AndMissingDaysReported()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0803, 2, 1, 10, 6_000_000m);
        Sale(D0803, 5, 1, 99, 99_000_000m); // سهیل: نگاشت‌نشده
        Sale(D0803, 1, 1, 99, 99_000_000m); // دفتر مرکزی: نادیده
        var r = await FoodCost(D0803, D0805);
        var d = Assert.Single(r.Dishes);
        Assert.Equal(10m, d.Quantity);
        Assert.Equal(1, r.FetchedDays);
        Assert.Equal(new[] { "2026-10-26", "2026-10-27" }, r.MissingDays);
        Assert.Equal(2, r.BranchOptions.Count);
    }

    [Fact]
    public async Task Validation_RangeOrderAndLength()
    {
        using var db = Db();
        var svc = new HifoFoodCostService(db, () => Today);
        Assert.NotNull((await svc.GetAsync(new FoodCostQuery { From = D0806, To = D0803 })).Error);
        Assert.NotNull((await svc.GetAsync(new FoodCostQuery { From = new DateOnly(2025, 1, 1), To = new DateOnly(2026, 1, 5) })).Error);
    }

    [Fact]
    public async Task Total_UsesCoveredNetOnly_ExcludesDashDishes()
    {
        SeedRun(D0806, Final(Kabab, 400_000m), Final(Pasta, null));
        Link(1, Kabab); Link(2, Pasta);
        Sale(D0805, 2, 1, 10, 9_000_000m); // بدون اجرای HIFO
        Sale(D0806, 2, 1, 10, 6_000_000m); // HIFO 400k → هزینه ۴٬۰۰۰٬۰۰۰
        Sale(D0806, 2, 2, 5, 2_000_000m);  // «—» (HIFO ندارد)
        var r = await FoodCost(D0805, D0806);
        Assert.Null(r.Dishes.Single(d => d.PfaId == Pasta).FoodCostPct);
        Assert.Equal(6_000_000m, r.TotalCoveredNet);
        Assert.Equal(4_000_000m, r.TotalHifoCost);
        Assert.Equal(66.67m, r.TotalFoodCostPct);
        Assert.Equal(17_000_000m, r.LinkedNetSales);
    }

    [Fact]
    public async Task DishMetadata_ComesFromNewestRunUsed()
    {
        SeedRun(D0803, Final(Kabab, 400_000m, title: "کباب قدیمی"));
        SeedRun(D0806, Final(Kabab, 450_000m, title: "کباب جدید"));
        Link(1, Kabab);
        Sale(D0805, 2, 1, 1, 1_000_000m);
        Sale(D0806, 2, 1, 1, 1_000_000m);
        Assert.Equal("کباب جدید", Assert.Single((await FoodCost(D0805, D0806)).Dishes).Title);
        Assert.Equal("کباب قدیمی", Assert.Single((await FoodCost(D0805, D0805)).Dishes).Title);
    }

    [Fact]
    public async Task MissingDays_FollowTheBranchFilter()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0803, 2, 1, 1, 1_000_000m);  // تجریش
        Sale(D0805, 11, 1, 1, 1_000_000m); // جردن
        var all = await FoodCost(D0803, D0805);
        Assert.Equal(new[] { "2026-10-26" }, all.MissingDays);
        var t = await FoodCost(D0803, D0805, _tajrish);
        Assert.Equal(1, t.FetchedDays);
        Assert.Equal(new[] { "2026-10-26", "2026-10-27" }, t.MissingDays);
    }

    [Fact]
    public async Task OldHifoRun_MoreThan30Days_GivesWarning()
    {
        var old = D0805.AddDays(-(HifoFoodCostService.StaleRunDays + 1));
        SeedRun(old, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0805, 2, 1, 10, 6_000_000m);
        var d = Assert.Single((await FoodCost(D0805, D0805)).Dishes);
        Assert.Equal(66.67m, d.FoodCostPct);
        Assert.Contains(d.Warnings, w => w.Contains("اجرای HIFO قدیمی") && w.Contains("31"));
        // درست ۳۰ روز → بدون هشدار
        using (var db = Db()) { db.HifoRuns.Single().RunDate = D0805.AddDays(-HifoFoodCostService.StaleRunDays); db.SaveChanges(); }
        Assert.DoesNotContain(Assert.Single((await FoodCost(D0805, D0805)).Dishes).Warnings, w => w.Contains("اجرای HIFO قدیمی"));
    }

    [Fact]
    public void Report_Json_ExcludesPerDayRows()
    {
        var json = JsonSerializer.Serialize(new FoodCostResult { Days = { new FoodCostLine { Date = "2026-10-25" } } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("\"days\"", json);
        Assert.Contains("\"dishes\"", json);
    }

    // ---------- فراخوانی کنترلر ----------

    private async Task<(HifoFoodCostController C, ServiceProvider Sp)> Controller(FakeItems fake, AppDbContext db, bool configure)
    {
        var sp = Services(fake);
        var settings = new SepidzSettingsService(db, _protector);
        if (configure) Assert.Null(await settings.SaveAsync(new SepidzSettingsUpdate { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1 }, "admin"));
        var c = new HifoFoodCostController(new HifoFoodCostService(db, () => Today),
            new SepidzItemSalesService(db, settings, new ItemFactory(fake), () => Today), sp.GetRequiredService<ISepidzItemFetchRunner>(),
            settings, new NSShemroonPricingApp.Application.Services.SettingsService(db, _protector), db)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() }
        };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new NSShemroonPricingApp.Application.Interfaces.CurrentUserInfo { UserId = 1, Username = "admin", Role = Roles.Admin };
        return (c, sp);
    }

    [Fact]
    public async Task Controller_BranchIdZero_IsAllBranches()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0803, 2, 1, 10, 6_000_000m);
        Sale(D0803, 11, 1, 30, 15_000_000m);
        using var db = Db();
        var (c, sp) = await Controller(new FakeItems(), db, false);
        using var _ = sp;
        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.FoodCost("2026-10-25", "2026-10-25", 0, default));
        var r = (FoodCostResult)ok.Value!.GetType().GetProperty("result")!.GetValue(ok.Value)!;
        Assert.Null(r.BranchId);
        Assert.Equal(40m, Assert.Single(r.Dishes).Quantity);
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await c.FoodCost("bad", "2026-10-25", null, default));
    }

    [Fact]
    public async Task Controller_Fetch_Returns400_WhenSepidzNotConfigured()
    {
        using var db = Db();
        var fake = new FakeItems();
        var (c, sp) = await Controller(fake, db, false);
        using var _ = sp;
        var bad = Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await c.Fetch(new SepidzFetchRequest { From = "2026-10-10", To = "2026-10-10" }, default));
        Assert.Contains(SepidzSalesService.NotConfiguredMessage, JsonSerializer.Serialize(bad.Value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Controller_FetchStatus_Returns404ForBranchKindJob()
    {
        using var db = Db();
        var fake = new FakeItems();
        var (c, sp) = await Controller(fake, db, true);
        using var _ = sp;
        var runner = sp.GetRequiredService<SepidzFetchRunner>();
        var branchJob = await runner.RunAsync(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin", default);
        var itemJob = await runner.RunItemsAsync(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin", default);
        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundObjectResult>(c.FetchStatus(branchJob.Id));
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(c.FetchStatus(itemJob.Id));
    }

    [Fact]
    public async Task Controller_Excel_UsesChosenBranchTitle_EvenWhenNotAnOption()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0803, 11, 1, 30, 15_000_000m);
        int niavaran;
        using (var db0 = Db()) { var b = new Branch { Title = "انبار شعبه نیاوران", ErpFacilityId = 44 }; db0.Branches.Add(b); db0.SaveChanges(); niavaran = b.Id; }
        using var db = Db();
        var (c, sp) = await Controller(new FakeItems(), db, false);
        using var _ = sp;
        foreach (var (id, title) in new[] { (_jordan, "انبار شعبه جردن"), (niavaran, "انبار شعبه نیاوران"), (99999, "#99999") })
        {
            var file = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(await c.Excel("2026-10-25", "2026-10-25", id, default));
            using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
            Assert.Equal(title, wb.Worksheet("مشخصات").Cell(2, 2).GetString());
        }
    }

    [Fact]
    public async Task Excel_HasSheetsAndValues()
    {
        SeedRun(D0803, Final(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0803, 2, 1, 10, 6_000_000m);
        Sale(D0803, 2, 77, 1, 50_000m, "نوشابه");
        var r = await FoodCost(D0803, D0803);
        using var wb = new XLWorkbook(new MemoryStream(HifoFoodCostExcel.Build(r, null, "تومان")));
        Assert.Equal(new[] { "فودکاست غذاها", "به تفکیک شعبه", "روز به روز", "اتصال‌نشده", "مشخصات" }, wb.Worksheets.Select(w => w.Name));
        var ws = wb.Worksheet("فودکاست غذاها");
        Assert.Equal("کباب کوبیده", ws.Cell(2, 2).GetString());
        Assert.Equal(600_000m, ws.Cell(2, 5).GetValue<decimal>()); // ۶٬۰۰۰٬۰۰۰ ریال = ۶۰۰٬۰۰۰ تومان
        Assert.Equal(66.67m, ws.Cell(2, 8).GetValue<decimal>());
        Assert.Equal("انبار شعبه تجریش", wb.Worksheet("به تفکیک شعبه").Cell(2, 1).GetString());
        Assert.Equal("نوشابه", wb.Worksheet("اتصال‌نشده").Cell(2, 2).GetString());
    }

    // ======================= پیشنهاد و ذخیره‌ی اتصال =======================

    [Fact]
    public void Matcher_GoodsCodeThenNumberThenUniqueNormalizedName()
    {
        var c = new List<HifoLinkCandidate>
        {
            new() { PfaId = 1, Code = "5009002", Title = "لیموناد", Kind = ProductKinds.Final },
            new() { PfaId = 2, Code = "5002002", Title = "استیک فیله گوساله", Kind = ProductKinds.Final },
            new() { PfaId = 3, Code = "1001", Title = "سالاد سبز", Kind = ProductKinds.Final },
            new() { PfaId = 4, Code = "1002", Title = "سالاد  سبز", Kind = ProductKinds.Final },
            new() { PfaId = 5, Code = "5008002", Title = "لیمو (خام)", Kind = ProductKinds.Raw }
        };
        // لیموناد: Number 5008002، GoodsCode 5009002 (واقعی) → کد انبار
        Assert.Equal((1, SepidzItemMapSources.Code), Pick(SepidzItemMatcher.Suggest(5008002, "5009002", "لیموناد", c)));
        Assert.Equal((2, SepidzItemMapSources.Code), Pick(SepidzItemMatcher.Suggest(5002002, "", "x", c)));
        Assert.Equal((2, SepidzItemMapSources.Name), Pick(SepidzItemMatcher.Suggest(9, "", "استيك فيله‌گوساله", c)));
        Assert.Equal((null, SepidzItemMapSources.None), Pick(SepidzItemMatcher.Suggest(9, "", "سالاد سبز", c))); // دو نام برابر → بدون پیشنهاد
        static (int?, string) Pick((HifoLinkCandidate? P, string S) x) => (x.P?.PfaId, x.S);
    }

    [Fact]
    public async Task SaveMaps_ConfirmKeepsSource_EditIsManual_Ignore_AndRejectsUnknownPfa()
    {
        SeedRun(D0803, Final(Kabab, 400_000m), Final(Pasta, 300_000m));
        using (var db = Db())
        {
            db.SepidzItemMaps.AddRange(
                new SepidzItemMap { ItemNumber = 1, ItemTitle = "کباب", PfaId = Kabab, Source = SepidzItemMapSources.Code },
                new SepidzItemMap { ItemNumber = 2, ItemTitle = "پاستا", Source = SepidzItemMapSources.None },
                new SepidzItemMap { ItemNumber = 3, ItemTitle = "کاتلری", Source = SepidzItemMapSources.None });
            db.SaveChanges();
        }
        using (var db = Db())
        {
            var svc = new SepidzItemSalesService(db, new SepidzSettingsService(db, _protector), new ItemFactory(new FakeItems()), () => Today);
            Assert.NotNull(await svc.SaveMapsAsync(new[] { new SepidzItemMapUpdate { ItemNumber = 2, PfaId = 12345 } }, "admin"));
            Assert.NotNull(await svc.SaveMapsAsync(new[] { new SepidzItemMapUpdate { ItemNumber = 999, PfaId = Kabab } }, "admin"));
            Assert.Null(await svc.SaveMapsAsync(new[]
            {
                new SepidzItemMapUpdate { ItemNumber = 1, PfaId = Kabab },
                new SepidzItemMapUpdate { ItemNumber = 2, PfaId = Pasta },
                new SepidzItemMapUpdate { ItemNumber = 3, Ignored = true }
            }, "admin"));
        }
        using (var db = Db())
        {
            var m = db.SepidzItemMaps.AsNoTracking().ToDictionary(x => x.ItemNumber);
            Assert.True(m[1].Confirmed); Assert.Equal(SepidzItemMapSources.Code, m[1].Source); Assert.Equal("5001001", m[1].PfaCode);
            Assert.True(m[2].Confirmed); Assert.Equal(SepidzItemMapSources.Manual, m[2].Source); Assert.Equal("پاستا آلفردو", m[2].PfaTitle);
            Assert.True(m[3].Ignored); Assert.False(m[3].Confirmed); Assert.Null(m[3].PfaId);
            Assert.Equal("admin", m[2].UpdatedBy);
        }
    }

    [Fact]
    public async Task SaveMaps_RejectsNonFinalPfa_IgnoreStillAllowed_CandidatesAreFinalOnly()
    {
        SeedRun(D0803, Final(Kabab, 400_000m), (700, "1001", "گوشت چرخ‌کرده", ProductKinds.Raw, 900_000m, false), (701, "3001", "سس", ProductKinds.Semi, 50_000m, false));
        using (var db = Db())
        {
            db.SepidzItemMaps.AddRange(new SepidzItemMap { ItemNumber = 1, ItemTitle = "گوشت" }, new SepidzItemMap { ItemNumber = 2, ItemTitle = "سس" });
            db.SaveChanges();
        }
        using var db2 = Db();
        var svc = new SepidzItemSalesService(db2, new SepidzSettingsService(db2, _protector), new ItemFactory(new FakeItems()), () => Today);
        foreach (var (item, pfa) in new[] { (1L, 700), (2L, 701) })
        {
            var err = await svc.SaveMapsAsync(new[] { new SepidzItemMapUpdate { ItemNumber = item, PfaId = pfa } }, "admin");
            Assert.NotNull(err);
            Assert.Contains("محصول نهایی نیست", err);
        }
        Assert.Null(await svc.SaveMapsAsync(new[] { new SepidzItemMapUpdate { ItemNumber = 1, PfaId = 700, Ignored = true } }, "admin"));
        Assert.True(db2.SepidzItemMaps.AsNoTracking().Single(m => m.ItemNumber == 1).Ignored);
        Assert.Equal(new[] { Kabab }, (await svc.CandidatesAsync()).Select(c => c.PfaId));
    }

    // ======================= دریافت از سپیدز (جعلی) =======================

    internal sealed record Call(string Method, string Path, string? Body);

    internal sealed class FakeItems : HttpMessageHandler
    {
        public readonly List<Call> Calls = new();
        public string Token = "";
        public int MaxRowsPerPage = 1000;
        /// <summary>(شروع روز UTC، شعبه‌ی سپیدز) → ردیف‌ها</summary>
        public Dictionary<(string, int), List<object>> Rows = new();
        /// <summary>شروع روز UTC → کد خطای گزارش کالا</summary>
        public Dictionary<string, int> FailDay = new();
        public bool FailBranchSales;
        public Action? OnItems;
        /// <summary>«مرور فروش» صریح: (شروع روز UTC، شعبه) → فاکتورها / ردیف‌های کالای فاکتور</summary>
        public Dictionary<(string, int), List<object>> Invoices = new();
        public Dictionary<(string, int), List<object>> Lines = new();
        public Dictionary<string, int> FailInvoices = new();
        public Dictionary<string, int> FailInvoiceItems = new();
        /// <summary>«مرور فروش» بدون TotalPage (صفحه‌بندی فقط تا صفحه‌ی خالی)</summary>
        public bool NoTotalPage;

        public IEnumerable<Call> To(string path) => Calls.Where(c => c.Path == path);

        /// <summary>ردیف «خلاصه فروش به تفکیک کالا» → ردیف کالای فاکتور با کد فاکتور ۱</summary>
        private static object DerivedLine(object itemRow)
        {
            var n = JsonSerializer.SerializeToNode(itemRow)!.AsObject();
            // شکل واقعی «مرور فروش» (۲۰۲۶-۱۱-۱۷): TotalPrice ردیف فاکتور (اینجا) بعد از تخفیف است؛ ناخالص از UnitPrice × Quantity
            var gross = n["TotalPrice"] is JsonValue g && g.TryGetValue<decimal>(out var gv) ? gv : 0m;
            var disc = n["TotalDiscount"] is JsonValue dd && dd.TryGetValue<decimal>(out var dv) ? dv : 0m;
            var o = new JsonObject
            {
                ["ItemNumber"] = n["Number"]?.DeepClone(),
                ["InvoiceCode"] = 1,
                ["ItemTitle"] = n["ItemTitle"]?.DeepClone(),
                ["Quantity"] = n["ItemQuantity"]?.DeepClone(),
                ["UnitPrice"] = n["UnitPrice"]?.DeepClone(),
                ["TotalPrice"] = gross - disc,
                ["TotalDiscount"] = n["TotalDiscount"]?.DeepClone(),
                ["TotalTax"] = n["TotalTax"]?.DeepClone(),
                ["TotalService"] = n["TotalService"]?.DeepClone()
            };
            return o;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var path = req.RequestUri!.AbsolutePath.TrimStart('/');
            var body = req.Content == null ? null : await req.Content.ReadAsStringAsync(ct);
            Calls.Add(new Call(req.Method.Method, path, body));
            var authed = Token.Length > 0 && req.Headers.Authorization?.ToString() == "Bearer " + Token;
            switch (path)
            {
                case "api/Authorization/GetUserList":
                    return Json(200, new object[] { new { Id = 7, UserName = "report", IsEnabled = true, Branches = new[] { new { BranchId = 1, IsActive = true } } } });
                case "api/Authorization/Login":
                    if ((string?)JsonNode.Parse(body!)!["Password"] != Password) return Json(400, "رمز اشتباه است.");
                    Token = "eyJ.t.sig";
                    return Json(200, Token);
                case "api/Authorization/Logout":
                    Token = "";
                    return Json(200, true);
                case "api/FiscalYear/CurrentFiscalYear/":
                    return authed ? Json(200, new { Id = 2, Year = 1405 }) : Json(401, "");
                case "api/SaleReview/BranchSaleComparison":
                    if (!authed) return Json(401, "");
                    return FailBranchSales ? Json(500, "") : Json(200, new { Data = Array.Empty<object>(), TotalPage = 0 });
                case "api/SaleReview/ItemSalesSummaryList":
                {
                    if (!authed) return Json(401, "");
                    if (OnItems != null) { OnItems(); ct.ThrowIfCancellationRequested(); }
                    var f = JsonNode.Parse(body!)!.AsArray();
                    var start = (string)f.First(x => (string?)x!["Filed"] == "VoucherDate")!["Value"]!;
                    if (FailDay.TryGetValue(start, out var st)) return Json(st, "");
                    var branch = (int)f.First(x => (string?)x!["Filed"] == "BranchIds")!["Value"]!.AsArray()[0]!;
                    var skip = (int)f[0]!["Skip"]!;
                    var take = Math.Min((int)f[0]!["Take"]!, MaxRowsPerPage);
                    var rows = Rows.TryGetValue((start, branch), out var l) ? l : new List<object>();
                    return Json(200, new { Data = rows.Skip(skip).Take(take).ToList(), TotalPage = rows.Count });
                }
                case "api/SaleReview/InvoiceSalesSummaryList":
                case "api/SaleReview/InvoiceItemSalesSummaryList":
                {
                    // «مرور فروش»: اگر صریح داده نشده، از همان ردیف‌های فروش کالا ساخته می‌شود (یک فاکتور «سالن» در روز و شعبه)
                    if (!authed) return Json(401, "");
                    var f = JsonNode.Parse(body!)!.AsArray();
                    var start = (string)f.First(x => (string?)x!["Filed"] == "VoucherDate")!["Value"]!;
                    var branch = (int)f.First(x => (string?)x!["Filed"] == "BranchIds")!["Value"]!.AsArray()[0]!;
                    var invoiceLevel = path.EndsWith("InvoiceSalesSummaryList", StringComparison.Ordinal) && !path.Contains("Item");
                    if ((invoiceLevel ? FailInvoices : FailInvoiceItems).TryGetValue(start, out var st)) return Json(st, "");
                    var skip = (int)f[0]!["Skip"]!;
                    var take = Math.Min((int)f[0]!["Take"]!, MaxRowsPerPage);
                    List<object> rows;
                    if (invoiceLevel)
                        rows = Invoices.TryGetValue((start, branch), out var inv) ? inv
                            : Rows.ContainsKey((start, branch)) ? new List<object> { new { Code = 1, SaleMethodTitle = "سالن", Status = 1 } } : new List<object>();
                    else
                        rows = Lines.TryGetValue((start, branch), out var ln) ? ln
                            : Rows.TryGetValue((start, branch), out var src) ? src.Select(DerivedLine).ToList() : new List<object>();
                    var page = rows.Skip(skip).Take(take).ToList();
                    return NoTotalPage ? Json(200, new { Data = page }) : Json(200, new { Data = page, TotalPage = rows.Count });
                }
                default:
                    return Json(404, "");
            }
        }

        private static HttpResponseMessage Json(int status, object? value) => new((HttpStatusCode)status)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
        };
    }

    private sealed class ItemFactory : ISepidzClientFactory
    {
        private readonly FakeItems _h;
        public ItemFactory(FakeItems h) => _h = h;
        public ISepidzClient Create(SepidzConnection c) => new SepidzClient(new HttpClient(_h, false), c);
    }

    /// <summary>ردیف «خلاصه فروش به تفکیک کالا» با همان شکل پاسخ واقعی (کشف ۲۰۲۶-۱۰-۲۵)</summary>
    private static object Row(long number, string title, decimal qty, decimal unitPrice, decimal discount = 0, string goods = "", decimal tax = 0) => new
    {
        Number = number, ItemTitle = title, GoodsCode = goods, NumberOfPeople = 0, UnitPrice = unitPrice, SalePriceTypeTitle = "استاندارد",
        TotalPrice = qty * unitPrice, ItemQuantity = qty, TotalPriceInclServiceInclTax = qty * unitPrice - discount + tax,
        PayableTotal = qty * unitPrice - discount + tax + 123.45m, TotalService = 0.0m, TotalTax = tax, TotalDiscount = discount, TotalShippingCost = 123.45m, State = 0
    };

    private static string Day(DateOnly d) => SepidzClient.TehranDayStartUtc(d);

    private async Task<SepidzItemSalesService> ItemService(AppDbContext db, FakeItems fake)
    {
        var s = new SepidzSettingsService(db, _protector);
        Assert.Null(await s.SaveAsync(new SepidzSettingsUpdate { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1, LoginBranchTitle = "دفتر مرکزی" }, "admin"));
        return new SepidzItemSalesService(db, s, new ItemFactory(fake), () => Today);
    }

    [Fact]
    public async Task Fetch_MappedBranchesOnly_NetIsGrossMinusDiscount_DuplicatesSummed_SuggestionsStored()
    {
        SeedRun(D0803, Final(Kabab, 400_000m), Final(Pasta, 300_000m));
        var fake = new FakeItems { MaxRowsPerPage = 2 };
        fake.Rows[(Day(D0803), 2)] = new() { Row(5009001, "کباب کوبیده", 4, 2_300_000m, discount: 200_000m, goods: "5001001", tax: 900_000m), Row(5009001, "کباب کوبیده", 1, 2_000_000m), Row(42, "پاستا آلفردو", 2, 1_000_000m) };
        fake.Rows[(Day(D0803), 11)] = new() { Row(42, "پاستا آلفردو", 3, 1_000_000m) };
        using var db = Db();
        var svc = await ItemService(db, fake);

        var r = await svc.FetchRangeAsync(D0803, D0803, "fin", null, CancellationToken.None);

        Assert.Equal(1, r.Days);
        Assert.Equal(3, r.Rows);
        var branchesAsked = fake.To(SepidzClient.PathItemSales)
            .Select(c => (int)JsonNode.Parse(c.Body!)!.AsArray().First(x => (string?)x!["Filed"] == "BranchIds")!["Value"]!.AsArray()[0]!).Distinct().OrderBy(x => x);
        Assert.Equal(new[] { 2, 11 }, branchesAsked); // نه دفتر مرکزی (نادیده) و نه سهیل (نگاشت‌نشده)
        // بدنه: فاکتورهای باطل‌شده بیرون، صفحه‌بندی Skip
        var body = JsonNode.Parse(fake.To(SepidzClient.PathItemSales).First().Body!)!.AsArray();
        Assert.False((bool)body.First(x => (string?)x!["Filed"] == "IncludeCancelled")!["Value"]!);
        Assert.Equal("contains", (string?)body.First(x => (string?)x!["Filed"] == "BranchIds")!["Operator"]);
        Assert.Equal(new[] { 0, 2 }, fake.To(SepidzClient.PathItemSales).Where(c => c.Body!.Contains("[2]")).Select(c => (int)JsonNode.Parse(c.Body!)!.AsArray()[0]!["Skip"]!));
        Assert.Single(fake.To(SepidzClient.PathLogin));
        Assert.Single(fake.To(SepidzClient.PathLogout));

        using var check = Db();
        var kabab = check.SepidzItemSales.AsNoTracking().Single(s => s.ItemNumber == 5009001);
        Assert.Equal(5m, kabab.Quantity);
        Assert.Equal(11_200_000m, kabab.GrossTotal);
        Assert.Equal(11_000_000m, kabab.NetSales); // ناخالص − تخفیف؛ بدون مالیات و کرایه
        Assert.Equal(900_000m, kabab.TotalTax);
        var maps = check.SepidzItemMaps.AsNoTracking().ToDictionary(m => m.ItemNumber);
        Assert.Equal(Kabab, maps[5009001].PfaId); Assert.Equal(SepidzItemMapSources.Code, maps[5009001].Source); Assert.False(maps[5009001].Confirmed);
        Assert.Equal(Pasta, maps[42].PfaId); Assert.Equal(SepidzItemMapSources.Name, maps[42].Source);
        Assert.Equal(new[] { "پاستا آلفردو", "کباب کوبیده" }, r.Unmapped);
    }

    [Fact]
    public async Task Refetch_IsIdempotent_UpdatesAndRemovesStaleItems_KeepsConfirmedLinks()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D0803), 2)] = new() { Row(1, "کباب", 2, 100m), Row(2, "پاستا", 1, 50m) };
        using (var db = Db())
            await (await ItemService(db, fake)).FetchRangeAsync(D0803, D0803, "a", null, CancellationToken.None);
        using (var db = Db())
        {
            var m = db.SepidzItemMaps.Single(x => x.ItemNumber == 1);
            m.PfaId = Kabab; m.Confirmed = true; m.Source = SepidzItemMapSources.Manual;
            db.SaveChanges();
        }
        fake.Rows[(Day(D0803), 2)] = new() { Row(1, "کباب ویژه", 3, 100m) }; // پاستا باطل شد
        using (var db = Db())
            await (await ItemService(db, fake)).FetchRangeAsync(D0803, D0803, "b", null, CancellationToken.None);
        using (var db = Db())
            await (await ItemService(db, fake)).FetchRangeAsync(D0803, D0803, "b", null, CancellationToken.None);

        using var check = Db();
        var row = Assert.Single(check.SepidzItemSales.AsNoTracking());
        Assert.Equal(3m, row.Quantity);
        Assert.Equal("کباب ویژه", row.ItemTitle);
        Assert.Equal("b", row.FetchedBy);
        var map = check.SepidzItemMaps.AsNoTracking().Single(x => x.ItemNumber == 1);
        Assert.True(map.Confirmed); Assert.Equal(Kabab, map.PfaId); Assert.Equal("کباب ویژه", map.ItemTitle);
    }

    [Theory]
    [InlineData(500, "خطا")]
    [InlineData(403, "دسترسی ندارد")]
    public async Task SepidzUnavailable_EveryDayFails_PersianError_NothingStored(int status, string expected)
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D0805), 2)] = new() { Row(1, "کباب", 2, 100m) };
        fake.Rows[(Day(D0806), 2)] = new() { Row(1, "کباب", 9, 100m) };
        fake.FailDay[Day(D0805)] = status;
        fake.FailDay[Day(D0806)] = status;
        using var db = Db();
        var svc = await ItemService(db, fake);
        var ex = await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(D0805, D0806, "a", null, CancellationToken.None));
        Assert.Contains(expected, ex.Message);
        Assert.DoesNotContain("93.118", ex.Message);
        Assert.DoesNotContain(Password, ex.Message);
        using var check = Db();
        Assert.Empty(check.SepidzItemSales.AsNoTracking());
        Assert.Single(fake.To(SepidzClient.PathLogout));
    }

    [Fact]
    public async Task PerDayFailure_ContinuesWithNextDays_AndReportsFailedDays()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D0803), 2)] = new() { Row(1, "کباب", 2, 100m) };
        fake.Rows[(Day(D0805), 2)] = new() { Row(1, "کباب", 9, 100m) };
        fake.FailDay[Day(new DateOnly(2026, 10, 26))] = 500; // ۱۴۰۵/۰۸/۰۴
        using var db = Db();
        var svc = await ItemService(db, fake);
        var r = await svc.FetchRangeAsync(D0803, D0805, "a", null, CancellationToken.None);
        Assert.Equal(2, r.Days);
        Assert.Equal(new[] { new DateOnly(2026, 10, 26) }, r.FailedDays);
        var w = Assert.Single(r.Warnings);
        Assert.Contains("1405/08/04", w);
        Assert.Contains("دریافت نشد", w);
        using var check = Db();
        Assert.Equal(new[] { D0803, D0805 }, check.SepidzItemSales.AsNoTracking().Select(s => s.SaleDate).Distinct().OrderBy(x => x).ToList());
    }

    [Fact]
    public async Task RowsWithoutValidNumber_AreCountedInAWarning_NotStored()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D0803), 2)] = new()
        {
            Row(1, "کباب", 2, 100m),
            Row(0, "بی‌کد", 1, 1_000m),
            new { ItemTitle = "بدون Number", ItemQuantity = 1m, TotalPrice = 500m },
            new { Number = "abc", ItemTitle = "غیرعددی", ItemQuantity = 1m, TotalPrice = 250m }
        };
        using var db = Db();
        var r = await (await ItemService(db, fake)).FetchRangeAsync(D0803, D0803, "a", null, CancellationToken.None);
        Assert.Equal(1, r.Rows);
        // هشدار فروش کالا + همان ردیف‌ها در «مرور فروش» (فروش به تفکیک کانال)
        Assert.Equal(2, r.Warnings.Count);
        var w = r.Warnings[0];
        Assert.StartsWith("3 ردیف", w);
        Assert.Contains("1,750", w);
        Assert.StartsWith("3 ردیف کالای فاکتور", r.Warnings[1]);
        using var check = Db();
        Assert.Single(check.SepidzItemSales.AsNoTracking());
        Assert.DoesNotContain(check.SepidzItemMaps.AsNoTracking(), m => m.ItemNumber <= 0);
    }

    [Fact]
    public async Task Fetch_Guards_RangeFutureNoMappedBranch()
    {
        using var db = Db();
        var svc = await ItemService(db, new FakeItems());
        await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(new DateOnly(2026, 5, 1), D0806, "a", null, CancellationToken.None));
        await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(D0806, Today.AddDays(1), "a", null, CancellationToken.None));
        db.SepidzBranchMaps.RemoveRange(db.SepidzBranchMaps.Where(m => m.BranchId != null));
        db.SaveChanges();
        var ex = await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(D0806, D0806, "a", null, CancellationToken.None));
        Assert.Equal(SepidzItemSalesService.NoMappedBranchMessage, ex.Message);
    }

    [Fact]
    public async Task AllowList_OnlyAllowedCalls_AndOtherPathsAreRejectedBeforeSending()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D0803), 2)] = new() { Row(1, "کباب", 2, 100m) };
        using (var db = Db())
            await (await ItemService(db, fake)).FetchRangeAsync(D0803, D0803, "a", null, CancellationToken.None);
        Assert.All(fake.Calls, c =>
        {
            Assert.True(SepidzClient.AllowedEndpoints.TryGetValue(c.Path, out var m), "مسیر غیرمجاز: " + c.Path);
            Assert.Equal(m!.Method, c.Method);
        });
        Assert.Equal(HttpMethod.Post, SepidzClient.AllowedEndpoints[SepidzClient.PathItemSales]);
        Assert.Equal(HttpMethod.Get, SepidzClient.AllowedEndpoints[SepidzClient.PathItemSalesModelInfo]);

        var client = new SepidzClient(new HttpClient(fake, false), new SepidzConnection { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1 });
        var send = typeof(SepidzClient).GetMethod("SendAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var before = fake.Calls.Count;
        foreach (var (method, path) in new[] { (HttpMethod.Post, "api/SaleReview/SaveItem"), (HttpMethod.Get, SepidzClient.PathItemSales), (HttpMethod.Delete, SepidzClient.PathItemSalesModelInfo) })
        {
            var task = (Task)send.Invoke(client, new object?[] { method, path, null, null, false, CancellationToken.None })!;
            await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        }
        Assert.Equal(before, fake.Calls.Count); // هیچ‌کدام ارسال نشد
    }

    // ======================= کار پس‌زمینه، قفل مشترک و شبانه =======================

    private ServiceProvider Services(FakeItems fake)
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(_conn));
        sc.AddSingleton(_protector);
        sc.AddScoped<ISepidzSettingsService, SepidzSettingsService>();
        sc.AddSingleton<ISepidzClientFactory>(new ItemFactory(fake));
        sc.AddScoped<ISepidzSalesService>(sp => new SepidzSalesService(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<ISepidzSettingsService>(), sp.GetRequiredService<ISepidzClientFactory>(), () => Today));
        sc.AddScoped<ISepidzItemSalesService>(sp => new SepidzItemSalesService(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<ISepidzSettingsService>(), sp.GetRequiredService<ISepidzClientFactory>(), () => Today));
        sc.AddSingleton<SepidzFetchRunner>();
        sc.AddSingleton<ISepidzFetchRunner>(sp => sp.GetRequiredService<SepidzFetchRunner>());
        sc.AddSingleton<ISepidzItemFetchRunner>(sp => sp.GetRequiredService<SepidzFetchRunner>());
        return sc.BuildServiceProvider();
    }

    [Fact]
    public async Task ItemFetchJob_RunsInBackground_SeparateLatest_SharedRunnerInstance()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(new DateOnly(2026, 10, 10)), 2)] = new() { Row(1, "کباب", 2, 100m) };
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ItemService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), fake);
        var items = sp.GetRequiredService<ISepidzItemFetchRunner>();
        Assert.Same(items, sp.GetRequiredService<ISepidzFetchRunner>());

        var (job, err) = items.StartItems(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 11), "fin");
        Assert.Null(err);
        for (var i = 0; i < 200 && job!.State == "running"; i++) await Task.Delay(25);
        Assert.Equal("succeeded", job!.State);
        Assert.Equal(SepidzFetchKinds.Items, job.Kind);
        Assert.Same(job, items.LatestItems);
        Assert.Same(job, items.GetItems(job.Id));
        Assert.Null(sp.GetRequiredService<ISepidzFetchRunner>().Latest); // آخرین دریافت فروش شعب دست نخورد
        Assert.NotNull(items.StartItems(new DateOnly(2026, 5, 1), new DateOnly(2026, 10, 11), "fin").Error); // > ۹۳ روز
    }

    [Fact]
    public async Task ItemFetch_WaitsForTheSharedLock()
    {
        var fake = new FakeItems();
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ItemService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), fake);
        var runner = sp.GetRequiredService<SepidzFetchRunner>();
        var lockField = typeof(SepidzFetchRunner).GetField("_lock", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var gate = (SemaphoreSlim)lockField.GetValue(runner)!;
        await gate.WaitAsync(); // دریافت فروش شعب در جریان
        try
        {
            var (job, err) = runner.StartItems(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin");
            Assert.Null(job);
            Assert.Contains("در جریان", err);
            Assert.Null(runner.Start(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin").Job);
        }
        finally { gate.Release(); }
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Nightly_FetchesYesterdaysItemSales_AfterBranchSales()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(new DateOnly(2026, 10, 13)), 2)] = new() { Row(1, "کباب", 2, 100m) };
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ItemService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), fake);
        var nightly = new SepidzNightlyService(sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ISepidzFetchRunner>(), NullLogger<SepidzNightlyService>.Instance);

        Assert.Equal(new DateOnly(2026, 10, 13), await nightly.TickAsync(new DateTime(2026, 10, 14, 5, 0, 0), default));
        Assert.Equal("succeeded", sp.GetRequiredService<ISepidzFetchRunner>().Latest!.State);
        var itemJob = sp.GetRequiredService<ISepidzItemFetchRunner>().LatestItems!;
        Assert.Equal("succeeded", itemJob.State);
        // ترتیب: فروش شعب، بعد فروش کالا (هر کدام ورود و خروج خودش)
        var paths = fake.Calls.Select(c => c.Path).Where(p => p.StartsWith("api/SaleReview/")).ToList();
        Assert.Equal(SepidzClient.PathBranchSales, paths[0]);
        // بعد فروش کالا و پشت سرش «مرور فروش» (فاکتور و ردیف کالا) برای فروش به تفکیک کانال، با همان ورود
        // (هر روز: فروش کالای همه‌ی شعب، بعد فاکتورها و ردیف‌های فاکتور هر شعبه؛ همه صفحه‌ی اول کافی است)
        Assert.Equal(SepidzClient.PathInvoiceItemSales, paths[^1]);
        Assert.True(paths.IndexOf(SepidzClient.PathItemSales) < paths.IndexOf(SepidzClient.PathInvoiceSales));
        Assert.Equal(paths.Count(p => p == SepidzClient.PathItemSales), paths.Count(p => p == SepidzClient.PathInvoiceSales));
        Assert.Equal(paths.Count(p => p == SepidzClient.PathItemSales), paths.Count(p => p == SepidzClient.PathInvoiceItemSales));
        using (var db = Db())
            Assert.Equal(2m, Assert.Single(db.SepidzItemChannelSales.AsNoTracking()).Quantity);
        Assert.Equal(2, fake.To(SepidzClient.PathLogout).Count());
        using (var db = Db())
        {
            var row = Assert.Single(db.SepidzItemSales.AsNoTracking());
            Assert.Equal("system", row.FetchedBy);
            Assert.Equal(new DateOnly(2026, 10, 13), row.SaleDate);
        }

        // شکست فروش شعب → گام کالا باز هم اجرا می‌شود (روزهای بی‌ردیفِ ۷ روز اخیر)
        fake.FailBranchSales = true;
        var before = fake.To(SepidzClient.PathItemSales).Count();
        await nightly.TickAsync(new DateTime(2026, 10, 15, 5, 0, 0), default);
        Assert.Equal("failed", sp.GetRequiredService<ISepidzFetchRunner>().Latest!.State);
        Assert.True(fake.To(SepidzClient.PathItemSales).Count() > before);
        Assert.Equal(new DateOnly(2026, 10, 14), sp.GetRequiredService<ISepidzItemFetchRunner>().LatestItems!.To);
    }

    [Fact]
    public async Task Nightly_BackfillsOnlyDaysWithoutItemRows_InTheLast7Days()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(new DateOnly(2026, 10, 11)), 11)] = new() { Row(5, "پاستا", 1, 100m) };
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ItemService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), fake);
        // ۱۰ و ۱۲ اکتبر قبلاً برای هر دو شعبه‌ی نگاشت‌شده ذخیره شده‌اند (جبران به تفکیک شعبه است، ۲۰۲۶-۱۱-۲۲)؛
        // ۸ اکتبر فقط برای «سهیل» (نگاشت‌نشده) → هنوز گم‌شده
        Sale(new DateOnly(2026, 10, 10), 2, 1, 1, 100m);
        Sale(new DateOnly(2026, 10, 10), 11, 1, 1, 100m);
        Sale(new DateOnly(2026, 10, 12), 2, 1, 1, 100m);
        Sale(new DateOnly(2026, 10, 12), 11, 1, 1, 100m);
        Sale(new DateOnly(2026, 10, 8), 5, 1, 1, 100m);
        // فروش کانال همان شعبه‌-روزها هم هست (وگرنه جبران شبانه‌ی کانال آن‌ها را هم دوباره می‌گیرد)
        using (var cdb = Db())
        {
            foreach (var (d, b) in new[] { (new DateOnly(2026, 10, 10), 2), (new DateOnly(2026, 10, 10), 11), (new DateOnly(2026, 10, 12), 2), (new DateOnly(2026, 10, 12), 11) })
                cdb.SepidzItemChannelSales.Add(new SepidzItemChannelSale { SaleDate = d, SepidzBranchId = b, ItemNumber = 1, SaleMethodTitle = "سالن", Quantity = 1, GrossTotal = 100m, NetSales = 100m, FetchedBy = "t" });
            cdb.SaveChanges();
        }
        var nightly = new SepidzNightlyService(sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ISepidzFetchRunner>(), NullLogger<SepidzNightlyService>.Instance);

        await nightly.TickAsync(new DateTime(2026, 10, 14, 5, 0, 0), default);

        var asked = fake.To(SepidzClient.PathItemSales)
            .Select(c => (string)JsonNode.Parse(c.Body!)!.AsArray().First(x => (string?)x!["Filed"] == "VoucherDate")!["Value"]!).Distinct().ToList();
        var expected = new[] { 7, 8, 9, 11, 13 }.Select(d => Day(new DateOnly(2026, 10, d))).ToList();
        Assert.Equal(expected, asked);
        // سه بازه‌ی پیوسته → سه ورود برای فروش کالا (+ یک ورود فروش شعب)
        Assert.Equal(4, fake.To(SepidzClient.PathLogin).Count());
        using var db = Db();
        Assert.Contains(db.SepidzItemSales.AsNoTracking(), s => s.SaleDate == new DateOnly(2026, 10, 11) && s.ItemNumber == 5);
        Assert.Equal(new[] { (new DateOnly(2026, 10, 7), new DateOnly(2026, 10, 9)), (new DateOnly(2026, 10, 11), new DateOnly(2026, 10, 11)) },
            SepidzNightlyService.Contiguous(new[] { new DateOnly(2026, 10, 9), new DateOnly(2026, 10, 7), new DateOnly(2026, 10, 8), new DateOnly(2026, 10, 11) }).ToArray());
    }

    [Fact]
    public async Task ItemFetch_Cancelled_IsFailedWithLaghvShod()
    {
        using var cts = new CancellationTokenSource();
        var fake = new FakeItems { OnItems = () => cts.Cancel() };
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ItemService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), fake);
        var items = sp.GetRequiredService<ISepidzItemFetchRunner>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => items.RunItemsAsync(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin", cts.Token));
        Assert.Equal("failed", items.LatestItems!.State);
        Assert.Equal("لغو شد", items.LatestItems.Error);
    }

    [Fact]
    public async Task BranchStatus_DoesNotReturnItemJobs_AndViceVersa()
    {
        var fake = new FakeItems();
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ItemService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), fake);
        var runner = sp.GetRequiredService<SepidzFetchRunner>();
        var item = await runner.RunItemsAsync(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin", default);
        var branch = await runner.RunAsync(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 10), "fin", default);
        Assert.Null(runner.Get(item.Id));
        Assert.Same(branch, runner.Get(branch.Id));
        Assert.Null(runner.GetItems(branch.Id));
        Assert.Same(item, runner.GetItems(item.Id));
    }

    // ======================= نقش‌ها و کنترلر =======================

    [Theory]
    [InlineData(Roles.Admin, 200, 200, 200)]
    [InlineData(Roles.Finance, 200, 200, 403)]
    [InlineData(Roles.Viewer, 200, 403, 403)]
    [InlineData(Roles.Warehouse, 403, 403, 403)]
    public async Task RoleGates(string role, int view, int fetch, int linkEdit)
    {
        foreach (var a in new[] { "FoodCost", "GetItemMaps" })
            Assert.Equal(view, await PlatformMatrixTests.StatusFor(typeof(HifoFoodCostController), a, role));
        foreach (var a in new[] { "Fetch", "FetchStatus", "FetchLatest", "Excel" })
            Assert.Equal(fetch, await PlatformMatrixTests.StatusFor(typeof(HifoFoodCostController), a, role));
        foreach (var a in new[] { "SaveItemMaps", "Candidates" })
            Assert.Equal(linkEdit, await PlatformMatrixTests.StatusFor(typeof(HifoFoodCostController), a, role));
    }

    [Fact]
    public async Task RoleGates_NoTokenIs401()
        => Assert.Equal(401, await PlatformMatrixTests.StatusFor(typeof(HifoFoodCostController), "FoodCost", null));

    [Fact]
    public void FrontEnd_ViewerSeesNoFetchOrLinkControls_AndFetchCapMatchesServer()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "hifo.js"));
        Assert.Contains("data-hftab=\"fc\"", html);
        Assert.Matches("id=\"fc-fetch\" data-fcw hidden", html);
        Assert.Matches("id=\"fc-maps\" data-fca hidden", html);
        Assert.Contains("[data-fcw]').forEach(function (el) { el.hidden = !canWrite(); }", js);
        Assert.Contains("[data-fca]').forEach(function (el) { el.hidden = H.role !== 'Admin'; }", js);
        var m = System.Text.RegularExpressions.Regex.Match(js, @"var MAX_FETCH = (\d+);");
        Assert.Equal(SepidzSalesService.MaxRangeDays, int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
