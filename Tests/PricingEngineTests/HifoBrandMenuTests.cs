using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// تب «برند و منو» ماژول HIFO: برند → منو → تخصیص غذا با تاریخ اعتبار، فودکاست ٪ وزنی هر منو و برند از همان ردیف‌های
/// تب «فودکاست ٪ (سپیدز)» (همه‌ی ردیف‌های ماتریس طرح، seed، جایگزینی هم‌تاریخ، نقش‌ها و تطبیق جمع کل).
/// </summary>
public class HifoBrandMenuTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 30);
    // ۱۴۰۵/۰۸/۰۱ = 2026-10-23 … ۱۴۰۵/۰۸/۰۴ = 2026-10-26، ۱۴۰۵/۰۸/۱۰ = 2026-11-01
    private static readonly DateOnly D0801 = new(2026, 10, 23), D0802 = new(2026, 10, 24), D0803 = new(2026, 10, 25), D0804 = new(2026, 10, 26), D0810 = new(2026, 11, 1);
    private const int Kabab = 900, Pasta = 901, Burger = 902, Sauce = 950;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _tajrish, _jordan;

    public HifoBrandMenuTests()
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

    private void SeedRun(DateOnly date, params (int Pfa, decimal? Hifo, string Kind)[] items)
    {
        using var db = Db();
        db.HifoRuns.Add(new HifoRun
        {
            RunDate = date, SavedBy = "admin",
            Items = items.Select(i => new HifoRunItem
            {
                PfaId = i.Pfa, ProductId = i.Pfa, Code = "C" + i.Pfa, Title = "غذا " + i.Pfa, Kind = i.Kind, Unit = "عدد",
                HifoPrice = i.Hifo, HifoSource = HifoSources.Bom
            }).ToList()
        });
        db.SaveChanges();
    }

    private static (int, decimal?, string) F(int pfa, decimal? hifo) => (pfa, hifo, ProductKinds.Final);

    private void Sale(DateOnly day, int sepidzBranch, long item, decimal qty, decimal net)
    {
        using var db = Db();
        db.SepidzItemSales.Add(new SepidzItemSale { SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = "کالا " + item, Quantity = qty, GrossTotal = net, NetSales = net, FetchedBy = "t" });
        db.SaveChanges();
    }

    private void Link(long item, int pfa, bool confirmed = true)
    {
        using var db = Db();
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = item, ItemTitle = "کالا " + item, PfaId = pfa, Confirmed = confirmed, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    private HifoBrandMenuService Svc(AppDbContext db, DateOnly? today = null)
    {
        var t = today ?? Today;
        return new HifoBrandMenuService(db, new HifoFoodCostService(db, () => t), () => t);
    }

    private async Task<int> Brand(string title)
    {
        using var db = Db();
        var (b, e) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = title }, "fin");
        Assert.Null(e);
        return b!.Id;
    }

    private async Task<int> Menu(int brand, string title)
    {
        using var db = Db();
        var (m, e) = await Svc(db).CreateMenuAsync(new MenuSaveRequest { BrandId = brand, Title = title }, "fin");
        Assert.Null(e);
        return m!.Id;
    }

    private async Task Assign(int menu, DateOnly from, params int[] pfas)
    {
        using var db = Db();
        var (n, e) = await Svc(db, from > Today ? from : null).AssignAsync(new MenuAssignRequest { PfaIds = pfas.ToList(), MenuId = menu, EffectiveFrom = from.ToString("yyyy-MM-dd") }, "fin");
        Assert.Null(e);
        Assert.Equal(pfas.Length, n!.Saved);
    }

    private async Task<BrandMenuReport> Report(DateOnly from, DateOnly to, int? branch = null)
    {
        using var db = Db();
        var (r, err) = await Svc(db).ReportAsync(new FoodCostQuery { From = from, To = to, BranchId = branch });
        Assert.Null(err);
        return r!;
    }

    private async Task<FoodCostResult> FoodCost(DateOnly from, DateOnly to, int? branch = null)
    {
        using var db = Db();
        var (r, err) = await new HifoFoodCostService(db, () => Today).GetAsync(new FoodCostQuery { From = from, To = to, BranchId = branch });
        Assert.Null(err);
        return r!;
    }

    private static BrandMenuGroup MenuG(BrandMenuReport r, int menu) => r.Brands.SelectMany(b => b.Menus!).Single(m => m.Id == menu);

    // ======================= ماتریس طرح =======================

    [Fact]
    public async Task MenuFc_IsSalesWeighted()
    {
        SeedRun(D0801, F(Kabab, 400_000m), F(Pasta, 200_000m));
        Link(1, Kabab); Link(2, Pasta);
        Sale(D0801, 2, 1, 10, 6_000_000m);
        Sale(D0801, 2, 2, 20, 10_000_000m);
        var m = await Menu(await Brand("برند الف"), "منو M");
        await Assign(m, D0801, Kabab, Pasta);

        var r = await Report(D0801, D0801);
        var g = MenuG(r, m);
        Assert.Equal(16_000_000m, g.NetSales);
        Assert.Equal(8_000_000m, g.HifoCostTotal);
        Assert.Equal(50.00m, g.FoodCostPct);
        Assert.Equal(2, g.DishCount);
        Assert.Equal(50.00m, r.Brands.Single().FoodCostPct);
        Assert.Equal(50.00m, r.TotalFoodCostPct);
    }

    [Fact]
    public async Task BrandFc_IsWeightedAcrossMenus()
    {
        SeedRun(D0801, F(Kabab, 400_000m), F(Pasta, 200_000m), F(Burger, 300_000m));
        Link(1, Kabab); Link(2, Pasta); Link(3, Burger);
        Sale(D0801, 2, 1, 10, 6_000_000m);   // 4M / 6M
        Sale(D0801, 2, 2, 20, 10_000_000m);  // 4M / 10M
        Sale(D0801, 2, 3, 10, 4_000_000m);   // 3M / 4M
        var b = await Brand("برند الف");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab, Pasta);
        await Assign(m2, D0801, Burger);

        var r = await Report(D0801, D0801);
        Assert.Equal(50.00m, MenuG(r, m1).FoodCostPct);
        Assert.Equal(75.00m, MenuG(r, m2).FoodCostPct);
        var brand = r.Brands.Single();
        Assert.Equal(20_000_000m, brand.NetSales);
        Assert.Equal(11_000_000m, brand.HifoCostTotal);
        Assert.Equal(55.00m, brand.FoodCostPct);
    }

    [Fact]
    public async Task MoveMidPeriod_SplitsSalesByEffectiveDate()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        Link(1, Kabab);
        foreach (var d in new[] { D0801, D0802, D0803, D0804 }) Sale(d, 2, 1, 10, 6_000_000m);
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab);
        await Assign(m2, D0803, Kabab);

        var r = await Report(D0801, D0804);
        var a1 = Assert.Single(MenuG(r, m1).Dishes!);
        var a2 = Assert.Single(MenuG(r, m2).Dishes!);
        Assert.Equal(12_000_000m, a1.NetSales);
        Assert.Equal("2026-10-23", a1.FirstDay); Assert.Equal("2026-10-24", a1.LastDay);
        Assert.Equal(12_000_000m, a2.NetSales);
        Assert.Equal("2026-10-25", a2.FirstDay); Assert.Equal("2026-10-26", a2.LastDay);
        Assert.Equal(66.67m, a1.FoodCostPct);
        Assert.Equal(24_000_000m, r.TotalNetSales);
        Assert.Empty(r.Unassigned.Dishes!);
    }

    [Fact]
    public async Task MoveLater_PastRangeStaysInOldMenu()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        Link(1, Kabab);
        foreach (var d in new[] { D0801, D0802, D0803, D0804 }) Sale(d, 2, 1, 10, 6_000_000m);
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab);
        await Assign(m2, D0810, Kabab); // «امروز» آن روز = 08/10

        var r = await Report(D0801, D0804);
        Assert.Equal(24_000_000m, MenuG(r, m1).NetSales);
        Assert.Empty(MenuG(r, m2).Dishes!);
        Assert.Equal(0m, MenuG(r, m2).NetSales);
    }

    [Fact]
    public async Task DishMovedToday_PastRangeUnchanged()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0801, 2, 1, 10, 6_000_000m);
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab);
        var before = MenuG(await Report(D0801, D0801), m1).NetSales;
        await Assign(m2, Today, Kabab);
        var after = await Report(D0801, D0801);
        Assert.Equal(before, MenuG(after, m1).NetSales);
        Assert.Equal(6_000_000m, MenuG(after, m1).NetSales);
        Assert.Empty(MenuG(after, m2).Dishes!);
    }

    [Fact]
    public async Task UnassignedDish_IsListed_AndIncludedInGrandTotal()
    {
        SeedRun(D0801, F(Kabab, 400_000m), F(Pasta, 200_000m));
        Link(1, Kabab); Link(2, Pasta);
        Sale(D0801, 2, 1, 10, 6_000_000m);
        Sale(D0801, 2, 2, 20, 10_000_000m);
        var m = await Menu(await Brand("برند"), "M");
        await Assign(m, D0801, Kabab);

        var r = await Report(D0801, D0801);
        var u = Assert.Single(r.Unassigned.Dishes!);
        Assert.Equal(Pasta, u.PfaId);
        Assert.Equal(HifoBrandMenuService.UnassignedTitle, r.Unassigned.Title);
        Assert.Equal(10_000_000m, r.Unassigned.NetSales);
        Assert.Equal(40.00m, r.Unassigned.FoodCostPct);
        Assert.Equal(16_000_000m, r.TotalNetSales);
        Assert.Equal(50.00m, r.TotalFoodCostPct);
    }

    [Fact]
    public async Task DishWithoutFc_NetShown_ExcludedFromFc_WithCoverageNote()
    {
        SeedRun(D0801, F(Kabab, 400_000m)); // Pasta در اجرا نیست
        Link(1, Kabab); Link(2, Pasta);
        Sale(D0801, 2, 1, 10, 6_000_000m);
        Sale(D0801, 2, 2, 20, 10_000_000m);
        var m = await Menu(await Brand("برند"), "M");
        await Assign(m, D0801, Kabab);
        using (var db = Db()) // Pasta در هیچ اجرایی نیست؛ تخصیص مستقیم در جدول برای آزمون گزارش
        {
            db.HifoMenuAssignments.Add(new HifoMenuAssignment { PfaId = Pasta, MenuId = m, EffectiveFrom = D0801, CreatedBy = "t" });
            db.SaveChanges();
        }

        var g = MenuG(await Report(D0801, D0801), m);
        Assert.Equal(16_000_000m, g.NetSales);
        Assert.Equal(6_000_000m, g.CoveredNet);
        Assert.Equal(10_000_000m, g.UncoveredNet);
        Assert.Equal(66.67m, g.FoodCostPct);
        Assert.Equal(1, g.DishesWithoutFc);
        var p = g.Dishes!.Single(d => d.PfaId == Pasta);
        Assert.Null(p.FoodCostPct);
        Assert.Equal(HifoFoodCostService.ReasonNotInRun, p.Reason);
        Assert.Equal(10_000_000m, p.NetSales);
    }

    [Fact]
    public async Task DeactivatedMenuWithHistory_StaysInPastReports_HiddenFromAssignment()
    {
        SeedRun(D0801, F(Kabab, 400_000m), F(Pasta, 200_000m));
        Link(1, Kabab);
        Sale(D0801, 2, 1, 10, 6_000_000m);
        var b = await Brand("برند");
        var m = await Menu(b, "M");
        await Assign(m, D0801, Kabab);
        using (var db = Db())
        {
            var (_, e) = await Svc(db).UpdateMenuAsync(m, new MenuSaveRequest { IsActive = false }, "fin");
            Assert.Null(e);
        }

        var g = MenuG(await Report(D0801, D0801), m);
        Assert.False(g.IsActive);
        Assert.Equal(6_000_000m, g.NetSales);

        using var db2 = Db();
        var (_, err) = await Svc(db2).AssignAsync(new MenuAssignRequest { PfaIds = new() { Pasta }, MenuId = m }, "fin");
        Assert.Equal(400, err!.Status);
        // منوی غیرفعال بدون فروش در بازه از گزارش بیرون است
        var empty = await Report(D0802, D0802);
        Assert.DoesNotContain(empty.Brands.SelectMany(x => x.Menus!), x => x.Id == m);
        // برند غیرفعال هم منوهایش را برای تخصیص می‌بندد
        var m2 = await Menu(b, "M2");
        Assert.Null((await Svc(db2).UpdateBrandAsync(b, new BrandSaveRequest { IsActive = false }, "fin")).Error);
        Assert.Equal(400, (await Svc(db2).AssignAsync(new MenuAssignRequest { PfaIds = new() { Pasta }, MenuId = m2 }, "fin")).Error!.Status);
    }

    [Fact]
    public async Task Delete_WithHistory_Is409_WithoutHistory_Deletes()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        var b = await Brand("برند");
        var used = await Menu(b, "M1");
        var free = await Menu(b, "M2");
        await Assign(used, D0801, Kabab);
        using var db = Db();
        var s = Svc(db);
        var e = await s.DeleteMenuAsync(used);
        Assert.Equal(409, e!.Status);
        Assert.Equal(HifoBrandMenuService.MenuHasHistoryMessage, e.Message);
        Assert.Equal(409, (await s.DeleteBrandAsync(b))!.Status);
        Assert.Null(await s.DeleteMenuAsync(free));
        Assert.Equal(404, (await s.DeleteMenuAsync(free))!.Status);

        var b2 = await Brand("برند خالی");
        await Menu(b2, "منو");
        Assert.Null(await s.DeleteBrandAsync(b2));
        Assert.False(await db.HifoBrands.AnyAsync(x => x.Id == b2));
        Assert.False(await db.HifoMenus.AnyAsync(x => x.BrandId == b2));

        var tree = await s.GetTreeAsync();
        var bt = Assert.Single(tree);
        Assert.True(bt.HasHistory);
        Assert.True(Assert.Single(bt.Menus).HasHistory);
    }

    [Fact]
    public async Task Controller_DeleteMenuWithHistory_Returns409_PersianMessage()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        var m = await Menu(await Brand("برند"), "M");
        await Assign(m, D0801, Kabab);
        using var db = Db();
        var c = Controller(db);
        var res = Assert.IsType<ObjectResult>(await c.DeleteMenu(m, default));
        Assert.Equal(409, res.StatusCode);
        Assert.Contains("غیرفعال", JsonSerializer.Serialize(res.Value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public async Task Seed_FromMappedNonIgnoredSepidzBranches_OnlyWhenEmpty_Idempotent()
    {
        using var db = Db();
        var s = Svc(db);
        var (n, _) = await s.SeedFromSepidzAsync("fin");
        Assert.Equal(2, n);
        var tree = await s.GetTreeAsync();
        Assert.Equal(new[] { "شیکاگو گریل قائم", "فرش باکس جردن" }, tree.Select(b => b.Title));
        Assert.All(tree, b => Assert.Equal(HifoBrandMenuService.DefaultMenuTitle, Assert.Single(b.Menus).Title));
        Assert.Empty(await db.HifoMenuAssignments.ToListAsync());

        var (again, msg) = await s.SeedFromSepidzAsync("fin");
        Assert.Equal(0, again);
        Assert.Contains("از قبل", msg);
        Assert.Equal(2, await db.HifoBrands.CountAsync());

        // برندها بعد از seed کاملاً ویرایش‌پذیرند
        Assert.Null((await s.UpdateBrandAsync(tree[0].Id, new BrandSaveRequest { Title = "شیکاگو گریل" }, "fin")).Error);
        Assert.Null((await s.CreateMenuAsync(new MenuSaveRequest { BrandId = tree[0].Id, Title = "منوی شب" }, "fin")).Error);
    }

    [Fact]
    public async Task Seed_DoesNothing_WhenABrandExists()
    {
        await Brand("دستی");
        using var db = Db();
        Assert.Equal(0, (await Svc(db).SeedFromSepidzAsync("fin")).Created);
        Assert.Equal(1, await db.HifoBrands.CountAsync());
    }

    [Fact]
    public async Task SameDateMove_ReplacesEarlierOne()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0803, Kabab);
        await Assign(m2, D0803, Kabab);
        using var db = Db();
        var row = Assert.Single(await db.HifoMenuAssignments.ToListAsync());
        Assert.Equal(m2, row.MenuId);
        var hist = Assert.Single(await Svc(db).GetHistoryAsync(Kabab));
        Assert.Equal("M2", hist.MenuTitle);
        Assert.Null(hist.EffectiveTo);
    }

    [Fact]
    public async Task Assign_Validation_FutureDate_NonFinal_Unknown_Empty()
    {
        SeedRun(D0801, F(Kabab, 400_000m), (Sauce, 50_000m, ProductKinds.Semi));
        var m = await Menu(await Brand("برند"), "M");
        using var db = Db();
        var s = Svc(db);
        async Task<BrandMenuError?> Try(List<int> pfas, string? date, int menu) => (await s.AssignAsync(new MenuAssignRequest { PfaIds = pfas, MenuId = menu, EffectiveFrom = date }, "fin")).Error;
        Assert.Equal(400, (await Try(new() { Kabab }, "2026-10-31", m))!.Status);   // فردا
        Assert.Equal(400, (await Try(new() { Kabab }, "bad", m))!.Status);
        Assert.Contains("محصول نهایی", (await Try(new() { Sauce }, null, m))!.Message);
        Assert.Equal(400, (await Try(new() { 12345 }, null, m))!.Status);
        Assert.Equal(400, (await Try(new(), null, m))!.Status);
        Assert.Equal(404, (await Try(new() { Kabab }, null, 9999))!.Status);
        Assert.Empty(await db.HifoMenuAssignments.ToListAsync());
        // تاریخ خالی = امروز
        Assert.Null(await Try(new() { Kabab }, null, m));
        Assert.Equal(Today, (await db.HifoMenuAssignments.SingleAsync()).EffectiveFrom);
    }

    [Fact]
    public async Task Titles_UniqueBrand_UniqueMenuPerBrand_NormalizedArabicLetters()
    {
        var b1 = await Brand("کافه یاس");
        var b2 = await Brand("برند دو");
        using var db = Db();
        var s = Svc(db);
        Assert.Equal(409, (await s.CreateBrandAsync(new BrandSaveRequest { Title = " كافه  ياس " }, "fin")).Error!.Status);
        Assert.Equal(400, (await s.CreateBrandAsync(new BrandSaveRequest { Title = "  " }, "fin")).Error!.Status);
        Assert.Null((await s.CreateMenuAsync(new MenuSaveRequest { BrandId = b1, Title = "منوی اصلی" }, "fin")).Error);
        Assert.Equal(409, (await s.CreateMenuAsync(new MenuSaveRequest { BrandId = b1, Title = "منوی اصلی" }, "fin")).Error!.Status);
        Assert.Null((await s.CreateMenuAsync(new MenuSaveRequest { BrandId = b2, Title = "منوی اصلی" }, "fin")).Error);
        Assert.Equal(409, (await s.UpdateBrandAsync(b2, new BrandSaveRequest { Title = "کافه یاس" }, "fin")).Error!.Status);
    }

    [Fact]
    public async Task Dishes_CurrentMenu_LinkedFlag_History()
    {
        SeedRun(D0801, F(Kabab, 400_000m), F(Pasta, 200_000m), (Sauce, 1m, ProductKinds.Semi));
        Link(1, Kabab);
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab);
        await Assign(m2, D0803, Kabab);
        using var db = Db();
        var s = Svc(db);
        var dishes = await s.GetDishesAsync();
        Assert.Equal(new[] { Kabab, Pasta }, dishes.Select(d => d.PfaId)); // نیمه‌ساخته نیست
        var k = dishes[0];
        Assert.True(k.Linked);
        Assert.Equal(m2, k.MenuId);
        Assert.Equal("برند", k.BrandTitle);
        Assert.Equal("2026-10-25", k.EffectiveFrom);
        Assert.Equal(2, k.HistoryCount);
        Assert.False(dishes[1].Linked);
        Assert.Null(dishes[1].MenuId);
        var h = await s.GetHistoryAsync(Kabab);
        Assert.Equal(new[] { "M2", "M1" }, h.Select(x => x.MenuTitle));
        Assert.Equal("2026-10-24", h[1].EffectiveTo);
        var tree = await s.GetTreeAsync();
        Assert.Equal(0, tree[0].Menus.Single(x => x.Id == m1).CurrentDishes);
        Assert.Equal(1, tree[0].Menus.Single(x => x.Id == m2).CurrentDishes);
    }

    // ======================= تطبیق با تب فودکاست =======================

    private async Task<(int M1, int M2)> ComplexScenario()
    {
        // دو اجرای HIFO، دو شعبه، پوشش جزئی، کالای اتصال‌نشده، غذای تخصیص‌نشده، جابه‌جایی وسط بازه، فروش منفی، غذای بی‌HIFO
        SeedRun(D0802, F(Kabab, 400_000m), F(Pasta, 210_000m), F(Burger, null));
        SeedRun(D0804, F(Kabab, 455_555.55m), F(Pasta, 199_999.99m), F(Burger, 333_333.33m));
        Link(1, Kabab); Link(2, Pasta); Link(3, Burger); Link(4, 903);
        Sale(D0801, 2, 1, 3, 1_850_000m);            // بدون HIFO (پیش از اولین اجرا)
        Sale(D0802, 2, 1, 7, 4_100_000.5m);
        Sale(D0803, 11, 1, 11, 6_666_666.67m);
        Sale(D0804, 2, 1, 5, 3_000_000m);
        Sale(D0804, 11, 1, 9, 5_400_000m);
        Sale(D0802, 2, 2, 13, 7_777_777.77m);
        Sale(D0803, 2, 2, 17, 9_999_999.99m);
        Sale(D0804, 11, 2, -1, -600_000m);           // مرجوعی
        Sale(D0803, 2, 3, 4, 1_600_000m);            // HIFO null
        Sale(D0804, 2, 3, 6, 2_500_000m);
        Sale(D0803, 2, 99, 5, 1_000_000m);           // اتصال‌نشده
        var b1 = await Brand("برند ۱");
        var b2 = await Brand("برند ۲");
        var m1 = await Menu(b1, "M1");
        var m2 = await Menu(b2, "M2");
        await Assign(m1, D0801, Kabab, Pasta);
        await Assign(m2, D0803, Kabab);              // کباب وسط بازه به برند ۲
        // Burger تخصیص‌نشده
        return (m1, m2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GrandTotal_ReconcilesWithFoodCostTab(bool branchFilter)
    {
        await ComplexScenario();
        int? branch = branchFilter ? _tajrish : null;
        var fc = await FoodCost(D0801, D0804, branch);
        var r = await Report(D0801, D0804, branch);
        Assert.Equal(fc.LinkedNetSales, r.TotalNetSales);
        Assert.Equal(fc.TotalHifoCost, r.TotalHifoCost);
        Assert.Equal(fc.TotalCoveredNet, r.TotalCoveredNet);
        Assert.Equal(fc.TotalFoodCostPct, r.TotalFoodCostPct);
        Assert.NotNull(r.TotalFoodCostPct);
        Assert.Equal(fc.TotalFoodCostPct, r.FcTotalFoodCostPct);
        Assert.Equal(fc.UnlinkedNetSales, r.UnlinkedNetSales);
        // برندها + تخصیص‌نشده = جمع کل
        Assert.Equal(r.TotalNetSales, r.Brands.Sum(b => b.NetSales) + r.Unassigned.NetSales);
        Assert.Contains(r.Unassigned.Dishes!, d => d.PfaId == Burger);
    }

    [Fact]
    public async Task MidPeriodMove_PerDishSegmentsSumToDishLine()
    {
        var (m1, m2) = await ComplexScenario();
        var fc = await FoodCost(D0801, D0804);
        var r = await Report(D0801, D0804);
        var k1 = MenuG(r, m1).Dishes!.Single(d => d.PfaId == Kabab);
        var k2 = MenuG(r, m2).Dishes!.Single(d => d.PfaId == Kabab);
        var kfc = fc.Dishes.Single(d => d.PfaId == Kabab);
        Assert.Equal(kfc.NetSales, k1.NetSales + k2.NetSales);
        Assert.Equal(kfc.Quantity, k1.Quantity + k2.Quantity);
        Assert.Equal(10m, k1.Quantity);  // 08/01 + 08/02
        Assert.Equal(25m, k2.Quantity);  // 08/03 + 08/04
        Assert.Single(k1.Warnings);      // 08/01 بدون HIFO
    }

    [Fact]
    public async Task GetDailyAsync_LeavesGetAsyncOutputUnchanged()
    {
        await ComplexScenario();
        using var db = Db();
        var svc = new HifoFoodCostService(db, () => Today);
        var q = new FoodCostQuery { From = D0801, To = D0804 };
        var (a, _) = await svc.GetAsync(q);
        var (b, days, _) = await svc.GetDailyAsync(q);
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Equal(JsonSerializer.Serialize(a, o), JsonSerializer.Serialize(b, o));
        // Σ روزها = خط غذا
        foreach (var d in a!.Dishes)
        {
            var mine = days!.Where(x => x.PfaId == d.PfaId).ToList();
            Assert.Equal(d.Quantity, mine.Sum(x => x.Quantity));
            Assert.Equal(d.NetSales, Math.Round(mine.Sum(x => x.NetSales), 2));
            Assert.Equal(d.SalesDays, mine.Count);
            Assert.Equal(d.CoveredDays, mine.Count(x => x.Covered));
        }
    }

    [Fact]
    public async Task Report_Validation_SameAsFoodCost()
    {
        using var db = Db();
        var (r, err) = await Svc(db).ReportAsync(new FoodCostQuery { From = D0802, To = D0801 });
        Assert.Null(r);
        Assert.NotNull(err);
    }

    // ======================= اصلاحات بازبینی =======================

    [Fact]
    public async Task BrandDishCount_DishMovedInsideOneBrand_CountsOnce()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        Link(1, Kabab);
        foreach (var d in new[] { D0801, D0802, D0803, D0804 }) Sale(d, 2, 1, 10, 6_000_000m);
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab);
        await Assign(m2, D0803, Kabab);

        var r = await Report(D0801, D0804);
        Assert.Equal(1, MenuG(r, m1).DishCount);
        Assert.Equal(1, MenuG(r, m2).DishCount);
        var brand = r.Brands.Single();
        Assert.Equal(1, brand.DishCount);
        Assert.Equal(0, brand.DishesWithoutFc);
        Assert.Equal(1, r.TotalDishCount);
        Assert.Equal(0, r.TotalDishesWithoutFc);
    }

    [Fact]
    public async Task MixedReasonSegment_ReasonEqualsFoodCostTab()
    {
        // 08/01: اجرایی نیست؛ 08/02: پاستا در اجرا نیست؛ 08/03: پاستا قیمت ندارد → علت تب فودکاست «قیمت ندارد»
        SeedRun(D0802, F(Kabab, 400_000m));
        SeedRun(D0803, F(Pasta, null));
        Link(2, Pasta);
        foreach (var d in new[] { D0801, D0802, D0803 }) Sale(d, 2, 2, 10, 2_000_000m);
        var m = await Menu(await Brand("برند"), "M");
        await Assign(m, D0801, Pasta);

        var fc = Assert.Single((await FoodCost(D0801, D0803)).Dishes);
        var seg = Assert.Single(MenuG(await Report(D0801, D0803), m).Dishes!);
        Assert.Equal(HifoFoodCostService.ReasonNoPrice, fc.Reason);
        Assert.Equal(fc.Reason, seg.Reason);
        Assert.Null(seg.FoodCostPct);
    }

    [Fact]
    public async Task SegmentWarnings_MatchFoodCostTab_IncludingStaleRun()
    {
        // اجرای 40 روز قبل (قدیمی) و یک روز بدون HIFO در همان منو
        SeedRun(D0802.AddDays(-40), F(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0801.AddDays(-45), 2, 1, 10, 6_000_000m); // پیش از اولین اجرا
        Sale(D0802, 2, 1, 10, 6_000_000m);
        var m = await Menu(await Brand("برند"), "M");
        await Assign(m, D0801.AddDays(-45), Kabab);

        var fc = Assert.Single((await FoodCost(D0801.AddDays(-45), D0802)).Dishes);
        var seg = Assert.Single(MenuG(await Report(D0801.AddDays(-45), D0802), m).Dishes!);
        Assert.Equal(2, fc.Warnings.Count);
        Assert.Equal(fc.Warnings, seg.Warnings);
        Assert.Contains("قدیمی", seg.Warnings[1]);
    }

    [Fact]
    public async Task InactiveBrand_WithoutSalesAbsent_WithSalesPresentAsInactive()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        Link(1, Kabab);
        Sale(D0801, 2, 1, 10, 6_000_000m);
        var sold = await Brand("فروش‌دار");
        var idle = await Brand("بی‌فروش");
        var m = await Menu(sold, "M");
        await Menu(idle, "M");
        await Assign(m, D0801, Kabab);
        using (var db = Db())
        {
            Assert.Null((await Svc(db).UpdateBrandAsync(sold, new BrandSaveRequest { IsActive = false }, "fin")).Error);
            Assert.Null((await Svc(db).UpdateBrandAsync(idle, new BrandSaveRequest { IsActive = false }, "fin")).Error);
        }

        var r = await Report(D0801, D0801);
        Assert.DoesNotContain(r.Brands, b => b.Id == idle);
        var g = Assert.Single(r.Brands);
        Assert.Equal(sold, g.Id);
        Assert.False(g.IsActive);
        Assert.Equal(6_000_000m, g.NetSales);
    }

    [Fact]
    public async Task UpdateMenu_OtherBrand_Is400_NothingChanged()
    {
        var b1 = await Brand("برند ۱");
        var b2 = await Brand("برند ۲");
        var m = await Menu(b1, "M");
        using var db = Db();
        var (menu, e) = await Svc(db).UpdateMenuAsync(m, new MenuSaveRequest { BrandId = b2, Title = "تازه", IsActive = false }, "fin");
        Assert.Null(menu);
        Assert.Equal(400, e!.Status);
        using var db2 = Db();
        var saved = await db2.HifoMenus.SingleAsync(x => x.Id == m);
        Assert.Equal(b1, saved.BrandId);
        Assert.Equal("M", saved.Title);
        Assert.True(saved.IsActive);
    }

    [Fact]
    public async Task Reassign_ToSameEffectiveMenu_IsNoOp_NoHistoryRow()
    {
        SeedRun(D0801, F(Kabab, 400_000m), F(Pasta, 200_000m));
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        await Assign(m1, D0801, Kabab);
        using var db = Db();
        var (res, e) = await Svc(db).AssignAsync(new MenuAssignRequest { PfaIds = new() { Kabab, Pasta }, MenuId = m1, EffectiveFrom = "2026-10-25" }, "fin");
        Assert.Null(e);
        Assert.Equal(1, res!.Saved);    // Pasta
        Assert.Equal(1, res.Skipped);   // Kabab از قبل در M1
        Assert.Single(await db.HifoMenuAssignments.Where(a => a.PfaId == Kabab).ToListAsync());
    }

    [Fact]
    public async Task Assign_BeforeALaterAssignment_SavesWithPersianNote()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m2, D0803, Kabab);
        using var db = Db();
        var (res, e) = await Svc(db).AssignAsync(new MenuAssignRequest { PfaIds = new() { Kabab }, MenuId = m1, EffectiveFrom = "2026-10-23" }, "fin");
        Assert.Null(e);
        Assert.Equal(1, res!.Saved);
        var note = Assert.Single(res.Notes);
        Assert.Contains("از تاریخ 1405/08/03", note);
        Assert.Contains("«M2»", note);
        Assert.Equal(2, await db.HifoMenuAssignments.CountAsync());
    }

    [Fact]
    public async Task Dishes_NonAssignableFlagged_AndInactiveMenuHint()
    {
        SeedRun(D0801, F(Kabab, 400_000m), (Sauce, 50_000m, ProductKinds.Semi));
        Link(1, Kabab); Link(2, Sauce); Link(3, 777); // 777 در هیچ اجرایی نیست
        var m = await Menu(await Brand("برند"), "M");
        await Assign(m, D0801, Kabab);
        using (var db0 = Db()) Assert.Null((await Svc(db0).UpdateMenuAsync(m, new MenuSaveRequest { IsActive = false }, "fin")).Error);
        using var db = Db();
        var dishes = (await Svc(db).GetDishesAsync()).ToDictionary(d => d.PfaId);
        Assert.True(dishes[Kabab].Assignable);
        Assert.Null(dishes[Kabab].NotAssignableReason);
        Assert.False(dishes[Kabab].MenuActive);
        Assert.False(dishes[Sauce].Assignable);
        Assert.Equal(HifoBrandMenuService.NotFinalReason, dishes[Sauce].NotAssignableReason);
        Assert.False(dishes[777].Assignable);
        Assert.Equal(HifoBrandMenuService.NotInRunReason, dishes[777].NotAssignableReason);
        Assert.True(dishes[777].MenuActive); // بدون منو
    }

    [Fact]
    public async Task FractionalNet_TotalsEqualFoodCostTabExactly()
    {
        SeedRun(D0801, F(Kabab, 123_456.78m), F(Pasta, 98_765.43m), F(Burger, 77_777.77m));
        Link(1, Kabab); Link(2, Pasta); Link(3, Burger);
        Sale(D0801, 2, 1, 0.333m, 41_152.26m);
        Sale(D0802, 11, 1, 1.667m, 205_761.73m);
        Sale(D0801, 2, 2, 2.5m, 333_333.33m);
        Sale(D0803, 11, 2, 3.125m, 416_666.67m);
        Sale(D0802, 2, 3, 7.777m, 999_999.99m);
        var b = await Brand("برند");
        var m1 = await Menu(b, "M1");
        var m2 = await Menu(b, "M2");
        await Assign(m1, D0801, Kabab, Pasta);
        await Assign(m2, D0802, Kabab);
        var fc = await FoodCost(D0801, D0803);
        var r = await Report(D0801, D0803);
        Assert.Equal(fc.LinkedNetSales, r.TotalNetSales);
        Assert.Equal(fc.TotalHifoCost, r.TotalHifoCost);
        Assert.Equal(fc.TotalCoveredNet, r.TotalCoveredNet);
        Assert.Equal(fc.TotalFoodCostPct, r.TotalFoodCostPct);
        Assert.Equal(3, r.TotalDishCount);
    }

    [Fact]
    public async Task ConcurrentUniqueViolation_Is409_NotException()
    {
        var b = await Brand("برند");
        using var db = Db();
        var s = Svc(db);
        // رقابت: عنوان پس از بررسی و پیش از ذخیره در دیتابیس ثبت شود — شبیه‌سازی با افزودن مستقیم ردیف هم‌نام بی‌اعتنا به بررسی نرمال‌شده
        db.HifoMenus.Add(new HifoMenu { BrandId = b, Title = "M", CreatedBy = "x", UpdatedBy = "x" });
        await db.SaveChangesAsync();
        db.HifoMenus.Add(new HifoMenu { BrandId = b, Title = "M", CreatedBy = "y", UpdatedBy = "y" });
        var (m, e) = await s.UpdateMenuAsync((await db.HifoMenus.AsNoTracking().FirstAsync()).Id, new MenuSaveRequest { SortOrder = 5 }, "fin");
        Assert.Null(m);
        Assert.Equal(409, e!.Status);
        Assert.Equal(HifoBrandMenuService.ConcurrentMessage, e.Message);
    }

    // ======================= ردلاین فودکاست برند =======================

    private async Task<HifoBrand> BrandRow(int id)
    {
        using var db = Db();
        return await db.HifoBrands.AsNoTracking().SingleAsync(b => b.Id == id);
    }

    [Fact]
    public async Task Redline_AddWithRedline_TreeShowsIt()
    {
        int id;
        using (var db = Db())
        {
            var (b, e) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "فرشباکس", FoodCostRedlinePct = 32m }, "fin");
            Assert.Null(e);
            id = b!.Id;
        }
        Assert.Equal(32m, (await BrandRow(id)).FoodCostRedlinePct);
        using var db2 = Db();
        Assert.Equal(32m, Assert.Single(await Svc(db2).GetTreeAsync()).FoodCostRedlinePct);
        // بدون ردلاین → null
        var other = await Brand("برند بدون ردلاین");
        Assert.Null((await BrandRow(other)).FoodCostRedlinePct);
    }

    [Fact]
    public async Task Redline_Edit_Clear_OldClientUnchanged()
    {
        var id = await Brand("فرشباکس");
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { FoodCostRedlinePct = 30m }, "fin")).Error);
        Assert.Equal(30m, (await BrandRow(id)).FoodCostRedlinePct);

        // کلاینت قدیمی: فقط عنوان → ردلاین بدون تغییر
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { Title = "فرش باکس" }, "fin")).Error);
        var row = await BrandRow(id);
        Assert.Equal("فرش باکس", row.Title);
        Assert.Equal(30m, row.FoodCostRedlinePct);

        // فعال/غیرفعال هم ردلاین را دست نمی‌زند
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { IsActive = false }, "fin")).Error);
        Assert.Equal(30m, (await BrandRow(id)).FoodCostRedlinePct);

        // پاک کردن → NULL
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { ClearRedline = true }, "fin")).Error);
        Assert.Null((await BrandRow(id)).FoodCostRedlinePct);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("150")]
    [InlineData("100.01")]
    [InlineData("32.123")]
    public async Task Redline_Invalid_Is400_PersianMessage_NothingSaved(string value)
    {
        var v = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var id = await Brand("فرشباکس");
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { FoodCostRedlinePct = 30m }, "fin")).Error);
        using (var db = Db())
        {
            var (_, e) = await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { Title = "عنوان تازه", FoodCostRedlinePct = v }, "fin");
            Assert.Equal(400, e!.Status);
            Assert.Contains("ردلاین", e.Message);
            var (b, ce) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "برند تازه", FoodCostRedlinePct = v }, "fin");
            Assert.Null(b);
            Assert.Equal(400, ce!.Status);
        }
        var row = await BrandRow(id);
        Assert.Equal("فرشباکس", row.Title);
        Assert.Equal(30m, row.FoodCostRedlinePct);
        using var db2 = Db();
        Assert.Equal(1, await db2.HifoBrands.CountAsync());
    }

    [Fact]
    public async Task Redline_Boundaries_100And2Decimals_Accepted()
    {
        using var db = Db();
        var (b1, e1) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "الف", FoodCostRedlinePct = 100m }, "fin");
        Assert.Null(e1);
        var (b2, e2) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "ب", FoodCostRedlinePct = 0.01m }, "fin");
        Assert.Null(e2);
        var (b3, e3) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "ج", FoodCostRedlinePct = 32.50m }, "fin");
        Assert.Null(e3);
        Assert.Equal(new decimal?[] { 100m, 0.01m, 32.5m }, new[] { b1!.FoodCostRedlinePct, b2!.FoodCostRedlinePct, b3!.FoodCostRedlinePct });
    }

    [Fact]
    public void Redline_Json_LenientParsing()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        BrandSaveRequest P(string json) => JsonSerializer.Deserialize<BrandSaveRequest>(json, o)!;
        Assert.Equal(32m, P("{\"foodCostRedlinePct\":32}").FoodCostRedlinePct);
        Assert.Equal(32.5m, P("{\"foodCostRedlinePct\":\"۳۲٫۵\"}").FoodCostRedlinePct);
        Assert.Null(P("{\"foodCostRedlinePct\":\"\"}").FoodCostRedlinePct);
        Assert.Null(P("{\"foodCostRedlinePct\":null}").FoodCostRedlinePct);
        Assert.Null(P("{\"title\":\"x\"}").FoodCostRedlinePct);
        Assert.Equal(LenientRedlineConverter.Invalid, P("{\"foodCostRedlinePct\":\"abc\"}").FoodCostRedlinePct);
        Assert.Equal(LenientRedlineConverter.Invalid, P("{\"foodCostRedlinePct\":true}").FoodCostRedlinePct);
        Assert.True(P("{\"clearRedline\":true}").ClearRedline);
        // جداکننده‌ی هزارگان پذیرفته نمی‌شود (۳٬۲ ≠ ۳۲)
        Assert.Equal(LenientRedlineConverter.Invalid, P("{\"foodCostRedlinePct\":\"3,2\"}").FoodCostRedlinePct);
        Assert.Equal(LenientRedlineConverter.Invalid, P("{\"foodCostRedlinePct\":\"1,00\"}").FoodCostRedlinePct);
        Assert.Equal(LenientRedlineConverter.Invalid, P("{\"foodCostRedlinePct\":\"۳٬۲\"}").FoodCostRedlinePct);
        Assert.Equal(32.5m, P("{\"foodCostRedlinePct\":\" 32.5 \"}").FoodCostRedlinePct);
    }

    [Fact]
    public async Task Redline_ClearWithInvalidValue_Is400_NothingChanged()
    {
        var id = await Brand("فرشباکس");
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(id, new BrandSaveRequest { FoodCostRedlinePct = 30m }, "fin")).Error);
        var req = JsonSerializer.Deserialize<BrandSaveRequest>("{\"foodCostRedlinePct\":\"abc\",\"clearRedline\":true}", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        using (var db = Db())
        {
            var (_, e) = await Svc(db).UpdateBrandAsync(id, req, "fin");
            Assert.Equal(400, e!.Status);
            var (b, ce) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "تازه", FoodCostRedlinePct = LenientRedlineConverter.Invalid, ClearRedline = true }, "fin");
            Assert.Null(b);
            Assert.Equal(400, ce!.Status);
        }
        Assert.Equal(30m, (await BrandRow(id)).FoodCostRedlinePct);
    }

    [Fact]
    public async Task Redline_Controller_AbcIs400_PersianMessage()
    {
        var id = await Brand("فرشباکس");
        var req = JsonSerializer.Deserialize<BrandSaveRequest>("{\"foodCostRedlinePct\":\"abc\"}", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        using var db = Db();
        var c = Controller(db);
        var res = Assert.IsType<ObjectResult>(await c.UpdateBrand(id, req, default));
        Assert.Equal(400, res.StatusCode);
        Assert.Contains("ردلاین باید بین ۰ و ۱۰۰ باشد", JsonSerializer.Serialize(res.Value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        var bad = Assert.IsType<ObjectResult>(await c.CreateBrand(new BrandSaveRequest { Title = "تازه", FoodCostRedlinePct = 150m }, default));
        Assert.Equal(400, bad.StatusCode);
        Assert.IsType<OkObjectResult>(await c.CreateBrand(new BrandSaveRequest { Title = "تازه", FoodCostRedlinePct = 32m }, default));
    }

    [Fact]
    public async Task Redline_Report_BrandAndMenuGroupsCarryIt_AboveRedline()
    {
        // برند «فرشباکس» با ردلاین ۳۲ و فودکاست ۳۵٪ (معیار پذیرش)
        SeedRun(D0801, F(Kabab, 350_000m), F(Pasta, 200_000m));
        Link(1, Kabab); Link(2, Pasta);
        Sale(D0801, 2, 1, 10, 10_000_000m);
        Sale(D0801, 2, 2, 10, 10_000_000m);
        int brand;
        using (var db = Db())
        {
            var (b, e) = await Svc(db).CreateBrandAsync(new BrandSaveRequest { Title = "فرشباکس", FoodCostRedlinePct = 32m }, "fin");
            Assert.Null(e);
            brand = b!.Id;
        }
        var m = await Menu(brand, "منوی اصلی");
        await Assign(m, D0801, Kabab);
        var other = await Menu(await Brand("بدون ردلاین"), "M");
        await Assign(other, D0801, Pasta);

        var r = await Report(D0801, D0801);
        var fb = r.Brands.Single(x => x.Id == brand);
        Assert.Equal(35.00m, fb.FoodCostPct);
        Assert.Equal(32m, fb.FoodCostRedlinePct);
        Assert.True(fb.FoodCostPct > fb.FoodCostRedlinePct);
        Assert.Equal(32m, MenuG(r, m).FoodCostRedlinePct);
        Assert.Null(r.Brands.Single(x => x.Id != brand).FoodCostRedlinePct);
        Assert.Null(MenuG(r, other).FoodCostRedlinePct);
        Assert.Null(r.Unassigned.FoodCostRedlinePct);

        // پاک کردن → گزارش بدون ردلاین (رنگ‌بندی ۳۰/۴۰)؛ فرمول فودکاست بی‌تغییر
        using (var db = Db())
            Assert.Null((await Svc(db).UpdateBrandAsync(brand, new BrandSaveRequest { ClearRedline = true }, "fin")).Error);
        var r2 = await Report(D0801, D0801);
        Assert.Null(r2.Brands.Single(x => x.Id == brand).FoodCostRedlinePct);
        Assert.Equal(35.00m, r2.Brands.Single(x => x.Id == brand).FoodCostPct);
    }

    [Fact]
    public void FrontEnd_RedlineInputs_ChartAndHighlight()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "hifo.js"));
        var ui = File.ReadAllText(Path.Combine(root, "wwwroot", "shared", "js", "ui.js"));
        Assert.Contains("id=\"bm-newredline\"", html);
        Assert.Contains("id=\"bm-chart\"", html);
        Assert.Contains("id=\"m2-chart\"", html);
        Assert.Contains("refLines", js);
        Assert.Contains("clearRedline", js);
        Assert.Contains("foodCostRedlinePct", js);
        Assert.Contains("cfg.refLines", ui);
        Assert.Contains("opts.inputs", ui);
    }

    // ======================= کنترلر، اکسل و نقش‌ها =======================

    private HifoBrandMenuController Controller(AppDbContext db)
    {
        var c = new HifoBrandMenuController(Svc(db), new NSShemroonPricingApp.Application.Services.SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey())), db)
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() }
        };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new NSShemroonPricingApp.Application.Interfaces.CurrentUserInfo { UserId = 1, Username = "fin", Role = Roles.Finance };
        return c;
    }

    [Fact]
    public async Task Excel_HasBrandMenuDishSheets_AndTotals()
    {
        var (m1, _) = await ComplexScenario();
        using var db = Db();
        var c = Controller(db);
        var file = Assert.IsType<FileContentResult>(await c.Excel("2026-10-23", "2026-10-26", 0, default));
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        Assert.Equal(new[] { "برندها", "منوها", "غذاها", "مشخصات" }, wb.Worksheets.Select(w => w.Name));
        var bs = wb.Worksheet("برندها");
        Assert.Equal("برند ۱", bs.Cell(2, 1).GetString());
        Assert.Equal(HifoBrandMenuService.UnassignedTitle, bs.Cell(4, 1).GetString());
        Assert.Equal("جمع کل", bs.Cell(5, 1).GetString());
        var r = await Report(D0801, D0804);
        Assert.Equal((double)r.TotalFoodCostPct!.Value, bs.Cell(5, 6).GetDouble());
        // غذاهای یکتا: کباب (M1 و M2) یک‌بار، پاستا، برگر
        Assert.Equal(3, r.TotalDishCount);
        Assert.Equal(3, bs.Cell(5, 7).GetDouble());
        Assert.Equal(r.TotalDishesWithoutFc, (int)bs.Cell(5, 8).GetDouble());
        Assert.Equal("M1", wb.Worksheet("منوها").Cell(2, 2).GetString());
        // سرستون + کباب (M1) + پاستا (M1) + کباب (M2) + برگر (تخصیص‌نشده)
        Assert.Equal(5, wb.Worksheet("غذاها").RowsUsed().Count());
        Assert.Equal("همه‌ی شعب", wb.Worksheet("مشخصات").Cell(2, 2).GetString());
        Assert.IsType<BadRequestObjectResult>(await c.Report("bad", "2026-10-26", null, default));
        var ok = Assert.IsType<OkObjectResult>(await c.Report("2026-10-23", "2026-10-26", 0, default));
        Assert.Null(((BrandMenuReport)ok.Value!).BranchId);
    }

    [Fact]
    public async Task Controller_Seed_Assign_Flow()
    {
        SeedRun(D0801, F(Kabab, 400_000m));
        using var db = Db();
        var c = Controller(db);
        Assert.IsType<OkObjectResult>(await c.Seed(default));
        var menu = await db.HifoMenus.FirstAsync();
        Assert.IsType<OkObjectResult>(await c.Assign(new MenuAssignRequest { PfaIds = new() { Kabab }, MenuId = menu.Id, EffectiveFrom = "2026-10-23" }, default));
        var bad = Assert.IsType<ObjectResult>(await c.Assign(new MenuAssignRequest { PfaIds = new() { Kabab }, MenuId = menu.Id, EffectiveFrom = "2026-12-01" }, default));
        Assert.Equal(400, bad.StatusCode);
        Assert.Equal("fin", (await db.HifoMenuAssignments.SingleAsync()).CreatedBy);
    }

    public static readonly string[] ViewActions = { "GetBrands", "GetDishes", "GetHistory", "Report" };
    public static readonly string[] EditActions = { "CreateBrand", "UpdateBrand", "DeleteBrand", "Seed", "CreateMenu", "UpdateMenu", "DeleteMenu", "Assign", "Excel" };

    [Theory]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(Roles.Warehouse, 403, 403)]
    public async Task RoleGates(string role, int view, int edit)
    {
        foreach (var a in ViewActions) Assert.Equal(view, await PlatformMatrixTests.StatusFor(typeof(HifoBrandMenuController), a, role));
        foreach (var a in EditActions) Assert.Equal(edit, await PlatformMatrixTests.StatusFor(typeof(HifoBrandMenuController), a, role));
    }

    [Fact]
    public async Task RoleGates_NoTokenIs401()
        => Assert.Equal(401, await PlatformMatrixTests.StatusFor(typeof(HifoBrandMenuController), "Report", null));

    [Fact]
    public void FrontEnd_FifthTab_WriteControlsGatedForViewer()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "hifo.js"));
        Assert.Contains("data-hftab=\"bm\"", html);
        Assert.Contains("id=\"hf-p-bm\"", html);
        foreach (var id in new[] { "bm-seed", "bm-bulk", "bm-xls" })
            Assert.Matches("id=\"" + id + "\" data-bmw hidden", html);
        Assert.Contains("[data-bmw]').forEach(function (el) { el.hidden = !canWrite(); }", js);
        Assert.Contains("'/api/hifo/brand-menu-report?'", js);
        Assert.Contains("'/api/hifo/assignments'", js);
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
