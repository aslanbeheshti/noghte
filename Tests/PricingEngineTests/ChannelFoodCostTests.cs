using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-channel-food-cost.md (هزینه‌ی کانال، فاز B): گروه‌های هزینه‌ی کانال در موتور، ذخیره در اجرای HIFO،
/// «فودکاست به تفکیک کانال» مدل ۱ و ۲، کلید بسته‌بندی، «بدون کانال»، اجرای قدیمی، DTO و نقش‌ها. ERP جعلی؛ هیچ تماس واقعی.
/// </summary>
public sealed class ChannelFoodCostTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 30);
    private static readonly DateOnly Eval = new(2026, 10, 20);
    private static DateOnly Oct(int d) => new(2026, 10, d);
    // پاستا 5003001: PFA 5000 (کالا 500)؛ ۱۰ ماده اولیه‌ی غذا 100..109 (PFA 1000..1090)، بسته‌بندی 110 (PFA 1100)
    private const int Pasta = 5000, Box = 1100;
    private const int Unit = 1;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;

    public ChannelFoodCostTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        var t = new Branch { Title = "انبار شعبه تجریش", ErpFacilityId = 11 };
        db.Branches.Add(t);
        db.SaveChanges();
        db.SepidzBranchMaps.Add(new SepidzBranchMap { SepidzBranchId = 2, SepidzTitle = "شیکاگو گریل قائم", BranchId = t.Id, Source = SepidzMapSources.Alias });
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = 1, ItemTitle = "پاستا", PfaId = Pasta, PfaCode = "5003001", PfaTitle = "پاستا", Confirmed = true, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    private static ChannelFoodCostAnalysisController DashboardController(AppDbContext db, IHifoModel2RunService? runs = null)
        => new(db, new SepidzChannelSalesService(db), runs ?? new HifoModel2Tests.StubRuns(),
            new HifoFoodCostService(db), new HifoModel2Tests.Model2Settings());

    private AppDbContext Db() => new(_options);

    // ======================= داده‌ی آزمون =======================

    private static ErpIngredient Line(int productId, decimal qty, int[] channels, bool packaging = false)
    {
        var i = Ing(productId, qty, Unit);
        i.SalesChannels = channels.ToList();
        i.IngredientType = packaging ? ErpBomTypes.PackagingIngredient : 1;
        return i;
    }

    /// <summary>هر ماده اولیه‌ی غذا ۱۰٬۰۰۰ ریال (×۱ واحد) → غذا ۱۰۰٬۰۰۰؛ بسته‌بندی ۵٬۰۰۰</summary>
    private static Dictionary<int, decimal> Prices()
    {
        var p = Enumerable.Range(100, 10).ToDictionary(id => id * 10, _ => 10_000m);
        p[Box] = 5_000m;
        return p;
    }

    private static FakeErpReader PastaErp(int bomType, params ErpIngredient[] lines)
    {
        var erp = new FakeErpReader().Product(500, 3, "5003001", "پاستا", Unit, "عدد");
        for (var id = 100; id <= 110; id++) erp.Product(id, 1, "R" + id, "ماده " + id, Unit, "عدد");
        erp.Bom(Pasta, lines);
        erp.Boms.Single(b => b.ProductFeatureApplicabilityId == Pasta).Type = bomType;
        return erp;
    }

    private static ErpIngredient[] PastaLines(int[]? packChannels = null)
        => Enumerable.Range(100, 10).Select(id => Line(id, 1m, new[] { 1, 2, 3, 4 }))
            .Append(Line(110, 1m, packChannels ?? new[] { 1, 2, 3 }, packaging: true)).ToArray();

    private static async Task<PricedRow> EngineRow(FakeErpReader erp)
    {
        var r = await new PricingEngine(erp, new PricingEngineOptions
        {
            Date = Eval, Today = Today, ComputeHifo = true, FixedRawPrices = Prices(), MaxConcurrency = 4
        }).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        return Assert.Single(r.Rows, x => x.PfaId == Pasta);
    }

    private static int M(params int[] ch) => ChannelCostGroup.MaskOf(ch);

    private void SeedRun(DateOnly date, decimal? hifo, string? channelJson, string source = HifoSources.Bom, string detailJson = "")
    {
        using var db = Db();
        db.HifoRuns.Add(new HifoRun
        {
            RunDate = date, SavedBy = "admin",
            Items = new List<HifoRunItem>
            {
                new() { PfaId = Pasta, ProductId = 500, Code = "5003001", Title = "پاستا", Kind = ProductKinds.Final, Unit = "عدد",
                        HifoPrice = hifo, HifoSource = source, ChannelCostJson = channelJson, DetailJson = detailJson }
            }
        });
        db.SaveChanges();
    }

    private void ChannelSale(DateOnly day, string method, decimal qty, decimal net, long item = 1, int sepidzBranch = 2, bool itemSale = true, bool channelSale = true)
    {
        using var db = Db();
        if (channelSale)
            db.SepidzItemChannelSales.Add(new SepidzItemChannelSale
            {
                SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = "پاستا", SaleMethodTitle = method,
                Quantity = qty, GrossTotal = net, NetSales = net, FetchedBy = "t"
            });
        // «خلاصه فروش به تفکیک کالا» همان روز = جمع روش‌ها (یکتا روی روز × شعبه × کالا)
        var s = itemSale ? db.SepidzItemSales.FirstOrDefault(x => x.SaleDate == day && x.SepidzBranchId == sepidzBranch && x.ItemNumber == item) : null;
        if (itemSale && s == null)
            db.SepidzItemSales.Add(new SepidzItemSale
            {
                SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = "پاستا", Quantity = qty, GrossTotal = net, TotalDiscount = 0, NetSales = net, FetchedBy = "t"
            });
        else if (s != null) { s.Quantity += qty; s.GrossTotal += net; s.NetSales += net; }
        db.SaveChanges();
    }

    private async Task<(ChannelFoodCostResult? Result, string? Error)> TryReport(DateOnly from, DateOnly to, int model = 1, Model2Result? m2 = null, string? channel = null, int? branch = null,
        int? brand = null, int? menu = null)
    {
        using var db = Db();
        return await new ChannelFoodCostService(db, new SepidzChannelSalesService(db))
            .BuildAsync(new ChannelFoodCostQuery { From = from, To = to, Model = model, Channel = channel, BranchId = branch, EvalDate = model == 2 ? Eval : null, BrandId = brand, MenuId = menu }, m2);
    }

    private async Task<ChannelFoodCostResult> Report(DateOnly from, DateOnly to, int model = 1, Model2Result? m2 = null, string? channel = null, int? branch = null,
        int? brand = null, int? menu = null)
    {
        var (r, err) = await TryReport(from, to, model, m2, channel, branch, brand, menu);
        Assert.Null(err);
        return r!;
    }

    // ======================= موتور =======================

    [Fact]
    public async Task Engine_PastaPackage_FoodAndPackagingPerChannel_SumEqualsHifo()
    {
        var row = await EngineRow(PastaErp(ErpBomTypes.SalesPackageOnDemand, PastaLines()));
        Assert.Equal(105_000m, row.HifoPrice); // HIFO کل بی‌تغییر (همه‌ی ردیف‌ها)
        var g = row.ChannelGroups!;
        Assert.Equal(2, g.Count);
        Assert.Equal(row.HifoPrice, g.Sum(x => x.Cost));
        Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(g, M(1)));   // اسنپ‌فود
        Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(g, M(2)));   // سالن
        Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(g, M(3)));   // سایت
        Assert.Equal((100_000m, 0m), ChannelCostGroup.For(g, M(4, 5)));    // مشترکین
        var ingredients = Assert.IsType<List<ChannelIngredient>>(row.Detail.ChannelIngredients);
        var box = Assert.Single(ingredients, i => i.Packaging);
        Assert.Equal((110, M(1, 2, 3), 1m, 5_000m), (box.ProductId, box.Mask, box.Norm, box.Rate));
    }

    [Fact]
    public async Task Dashboard_SeparatesNormAndRateAndReconcilesToReportedFoodCost()
    {
        static string Details(decimal qty, decimal rate, bool added)
        {
            var ingredients = new List<ChannelIngredient>
            {
                new(100, "R100", "مرغ", "کیلوگرم", M(1), false, qty, rate),
                new(110, "R110", "ظرف", "عدد", M(2), true, 1, 5_000)
            };
            if (added) ingredients.Add(new(101, "R101", "ادویه", "کیلوگرم", M(1), false, 1, 100));
            return JsonSerializer.Serialize(new { channelIngredients = ingredients }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        SeedRun(Oct(1), 15_000m, Json((false, new[] { 1 }, 10_000m), (true, new[] { 2 }, 5_000m)),
            detailJson: Details(1, 10_000, false));
        SeedRun(Oct(3), 29_100m, Json((false, new[] { 1 }, 24_100m), (true, new[] { 2 }, 5_000m)),
            detailJson: Details(2, 12_000, true));
        ChannelSale(Oct(2), "اسنپ فود", 5, 500_000);
        ChannelSale(Oct(4), "اسنپ فود", 10, 1_000_000);

        using var db = Db();
        var (result, error) = await new ChannelFoodCostAnalysisService(db, new SepidzChannelSalesService(db)).BuildAsync(
            new ChannelFoodCostQuery { From = Oct(2), To = Oct(2), Channel = "1" },
            new ChannelFoodCostQuery { From = Oct(4), To = Oct(4), Channel = "1" }, default);
        Assert.Null(error);
        Assert.NotNull(result);
        Assert.Equal(10m, result.Base.FoodCostPct);
        Assert.Equal(24.1m, result.Current.FoodCostPct);
        Assert.Equal(759_000m, result.Current.Margin);
        Assert.Equal(24.1m, Assert.Single(result.Trend).FoodCostPct);
        Assert.True(result.Effects.AttributionAvailable);
        Assert.Equal(14.1m, result.Effects.DeltaPct);
        Assert.Equal(10.1m, result.Effects.NormPct);
        Assert.Equal(4m, result.Effects.RatePct);
        Assert.Equal(0m, result.Effects.OtherPct);
        Assert.Equal(100m, result.Effects.ComparableCurrentPct);
        Assert.Equal(2, result.Ingredients.Count);
        var chicken = result.Ingredients.First();
        Assert.Equal((100, 100_000m, 40_000m), (chicken.ProductId, chicken.NormCost, chicken.RateCost));
        Assert.False(chicken.Packaging);
        var dish = Assert.Single(chicken.Dishes);
        Assert.Equal((1m, 2m, 10_000m, 12_000m), (dish.BaseNorm, dish.CurrentNorm, dish.BaseRate, dish.CurrentRate));
        Assert.Equal(0m, result.Ingredients.Last().RateCost);
    }

    [Fact]
    public async Task Dashboard_Model2UsesBothCachedPeriodsAndAttributesRecipeChangeAtEvaluationRates()
    {
        SeedRun(Eval, 35_000m, PastaJson());
        ChannelSale(Oct(2), "اسنپ فود", 2, 200_000m);
        ChannelSale(Oct(3), "اسنپ فود", 3, 300_000m);
        using var db = Db();
        var cache = new HifoModel2Tests.StubRuns();
        var controller = DashboardController(db, cache);
        Task<IActionResult> Load(string? eval = "2026-10-20") =>
            controller.Get("2026-10-03", "2026-10-03", "2026-10-02", "2026-10-02",
                null, null, null, null, default, model: 2, evalDate: eval);

        Assert.Equal(409, Assert.IsType<ObjectResult>(await Load("2026-10-19")).StatusCode);
        Assert.IsType<NotFoundObjectResult>(await Load());
        cache.Lookup = query =>
        {
            Assert.Equal(Eval, query.EvalDate);
            var norm = query.From == Oct(2) ? 1m : 2m;
            return new Model2Result
            {
                EvalDate = "2026-10-20",
                Dishes = [new Model2Line
                {
                    PfaId = Pasta, Title = "پاستا",
                    Days = [new Model2DayRow
                    {
                        Date = HifoModel2Service.Iso(query.From), Covered = true, UnitCost = norm * 10_000,
                        ChannelGroups = [new ChannelCostGroup { Cost = norm * 10_000 }],
                        ChannelIngredients = [new ChannelIngredient(100, "R100", "مرغ", "کیلوگرم", 0, false, norm, 10_000)]
                    }]
                }]
            };
        };
        var report = Assert.IsType<ChannelFoodCostAnalysis>(Assert.IsType<OkObjectResult>(await Load()).Value);
        Assert.Equal(2, report.Model);
        Assert.Equal("2026-10-20", report.EvalDate);
        Assert.Equal(10m, report.Base.FoodCostPct);
        Assert.Equal(20m, report.Current.FoodCostPct);
        Assert.True(report.Effects.AttributionAvailable);
        Assert.Equal(10m, report.Effects.NormPct);
        Assert.Equal(0m, report.Effects.RatePct);
        Assert.Equal(30_000m, Assert.Single(report.Ingredients).NormCost);
    }

    [Fact]
    public async Task Dashboard_LegacySnapshotsShowFinancialsWithAttributionUnavailable()
    {
        SeedRun(Oct(1), 10_000m, Json((false, new[] { 1 }, 10_000m)));
        SeedRun(Oct(3), 20_000m, Json((false, new[] { 1 }, 20_000m)));
        ChannelSale(Oct(2), "اسنپ فود", 5, 500_000);
        ChannelSale(Oct(4), "اسنپ فود", 5, 500_000);
        ChannelSale(Oct(4), "روش ناشناخته", 5, 500_000);
        using var db = Db();
        var (result, error) = await new ChannelFoodCostAnalysisService(db, new SepidzChannelSalesService(db)).BuildAsync(
            new ChannelFoodCostQuery { From = Oct(2), To = Oct(2) },
            new ChannelFoodCostQuery { From = Oct(4), To = Oct(4) }, default);
        Assert.Null(error);
        Assert.NotNull(result);
        Assert.Equal(500_000m, result.Current.NetSales);
        Assert.Equal(100_000m, result.Current.FoodCost);
        Assert.Single(result.Trend);
        Assert.False(result.Effects.AttributionAvailable);
        Assert.Equal(10m, result.Effects.DeltaPct);
        Assert.Null(result.Effects.NormPct);
        Assert.Empty(result.Ingredients);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public async Task Dashboard_IngredientRateChangeWithSameFractionalNormHasNoNormEffect()
    {
        const decimal third = 1m / 3m;
        static string Details(decimal rate) => JsonSerializer.Serialize(new
        {
            channelIngredients = new[] { new ChannelIngredient(100, "R100", "مرغ", "کیلوگرم", 0, false, third, rate) }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        SeedRun(Oct(1), 10_000m, Json((false, Array.Empty<int>(), 10_000m)), detailJson: Details(30_000));
        SeedRun(Oct(3), 12_000m, Json((false, Array.Empty<int>(), 12_000m)), detailJson: Details(36_000));
        ChannelSale(Oct(2), "اسنپ فود", 7, 700_000);
        ChannelSale(Oct(4), "اسنپ فود", 29, 2_900_000);

        using var db = Db();
        var (result, error) = await new ChannelFoodCostAnalysisService(db, new SepidzChannelSalesService(db)).BuildAsync(
            new ChannelFoodCostQuery { From = Oct(2), To = Oct(2) },
            new ChannelFoodCostQuery { From = Oct(4), To = Oct(4) }, default);
        Assert.Null(error);
        Assert.NotNull(result);
        Assert.True(result.Effects.AttributionAvailable);
        Assert.Equal(0m, result.Effects.NormPct);
        Assert.Equal(2m, Math.Round(result.Effects.RatePct!.Value, 6));
        var ingredient = Assert.Single(result.Ingredients);
        Assert.Equal(0m, ingredient.NormCost);
        Assert.Equal(58_000m, Math.Round(ingredient.RateCost, 4));
    }

    [Fact]
    public async Task Engine_IngredientNormUsesConvertedQuantityAndBothBomFactors()
    {
        var erp = new FakeErpReader()
            .Product(500, 3, "5003001", "پاستا", Unit, "عدد", 2)
            .Product(200, 2, "S200", "سس", Unit, "عدد", 4)
            .Product(100, 1, "R100", "آرد", Unit, "کیلوگرم")
            .Bom(Pasta, Line(200, 2, [1]))
            .Bom(2000, Ing(100, 8, 2));
        erp.Boms.Single(b => b.ProductFeatureApplicabilityId == Pasta).Type = ErpBomTypes.SalesPackageOnDemand;
        erp.Conversions[(2, Unit)] = 0.5m;

        var row = await EngineRow(erp);
        var ingredient = Assert.Single(row.Detail.ChannelIngredients!);
        Assert.Equal((100, M(1), 1m, 10_000m), (ingredient.ProductId, ingredient.Mask, ingredient.Norm, ingredient.Rate));
        Assert.Equal((10_000m, 0m), ChannelCostGroup.For(row.ChannelGroups!, M(1)));

        erp.Conversions.Clear();
        var unconverted = await EngineRow(erp);
        Assert.Null(unconverted.Detail.ChannelIngredients);
        Assert.Equal((20_000m, 0m), ChannelCostGroup.For(unconverted.ChannelGroups!, M(1)));
    }

    [Fact]
    public async Task Engine_LineProductionBom_SingleFoodGroupAllChannels()
    {
        var row = await EngineRow(PastaErp(2, PastaLines()));
        var g = Assert.Single(row.ChannelGroups!);
        Assert.False(g.Packaging);
        Assert.Equal(0, g.Mask);
        Assert.Equal(105_000m, g.Cost);
        Assert.Equal((105_000m, 0m), ChannelCostGroup.For(row.ChannelGroups!, M(4, 5)));
    }

    [Fact]
    public async Task Engine_ChannelOnlyLine_CountsForSubscribersNotSalon()
    {
        var lines = PastaLines().Take(10).Append(Line(110, 1m, new[] { 5 })).ToArray(); // ردیف فقط «سازمانی»، غذا
        var row = await EngineRow(PastaErp(ErpBomTypes.SalesPackageScheduled, lines));
        Assert.Equal((105_000m, 0m), ChannelCostGroup.For(row.ChannelGroups!, M(4, 5)));
        Assert.Equal((100_000m, 0m), ChannelCostGroup.For(row.ChannelGroups!, M(2)));
    }

    [Fact]
    public async Task Engine_EmptyChannels_TreatedAsAllChannels()
    {
        var row = await EngineRow(PastaErp(ErpBomTypes.SalesPackageScheduled, PastaLines(packChannels: Array.Empty<int>())));
        Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(row.ChannelGroups!, M(4, 5)));
        Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(row.ChannelGroups!, M(2)));
    }

    [Fact]
    public async Task Engine_UnknownBomType_UsesLineMarkers()
    {
        var row = await EngineRow(PastaErp(0, PastaLines()));
        Assert.Equal((100_000m, 0m), ChannelCostGroup.For(row.ChannelGroups!, M(4, 5)));
        Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(row.ChannelGroups!, M(1)));
    }

    [Fact]
    public void ErpDtos_ReadNewFields_LenientShapes_OldShapeStillReads()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var a = JsonSerializer.Deserialize<ErpIngredient>("{\"productId\":7,\"qty\":1,\"salesChannels\":[1,2,3],\"ingredientType\":5,\"ingredientTypeTitle\":\"بسته‌بندی\",\"excludedFromWaste\":true}", o)!;
        Assert.Equal(new[] { 1, 2, 3 }, a.SalesChannels);
        Assert.Equal(5, a.IngredientType);
        Assert.True(a.ExcludedFromWaste);
        var b = JsonSerializer.Deserialize<ErpIngredient>("{\"productId\":7,\"salesChannels\":[{\"id\":4,\"title\":\"x\"},\"5\"],\"ingredientType\":{\"id\":5}}", o)!;
        Assert.Equal(new[] { 4, 5 }, b.SalesChannels);
        Assert.Equal(5, b.IngredientType);
        var c = JsonSerializer.Deserialize<ErpIngredient>("{\"productId\":7,\"salesChannels\":null,\"ingredientType\":null}", o)!;
        Assert.Null(c.SalesChannels);
        Assert.Null(c.IngredientType);
        var d = JsonSerializer.Deserialize<ErpIngredient>("{\"productId\":7,\"qty\":2}", o)!;
        Assert.Equal(2m, d.Qty);
        Assert.Null(d.SalesChannels);
        Assert.Equal(3, JsonSerializer.Deserialize<ErpBom>("{\"id\":1,\"type\":3}", o)!.Type);
        Assert.Equal(4, JsonSerializer.Deserialize<ErpBom>("{\"id\":1,\"type\":{\"id\":4,\"title\":\"t\"}}", o)!.Type);
        Assert.Equal(0, JsonSerializer.Deserialize<ErpBom>("{\"id\":1}", o)!.Type);
    }

    // ======================= ذخیره (مدل ۱) =======================

    [Fact]
    public async Task Storage_FillAndSave_WritesChannelCostJson_OnlyForBomRows()
    {
        var erp = PastaErp(ErpBomTypes.SalesPackageOnDemand, PastaLines());
        var result = await new PricingEngine(erp, new PricingEngineOptions { Date = Eval, Today = Today, ComputeHifo = true, FixedRawPrices = Prices() })
            .RunAsync(null, CancellationToken.None);
        var run = new HifoRunState { Date = Eval, StartedBy = "admin" };
        HifoRunService.Fill(run, result, new SnapshotMeta { FacilityId = 1, FacilityTitle = "انبار", MultiVariantRule = "avg" });
        using (var db = Db()) await new HifoStore(db).SaveAsync(run, "admin", replace: false);
        using (var db = Db())
        {
            var items = await db.HifoRunItems.AsNoTracking().ToListAsync();
            var pasta = items.Single(i => i.PfaId == Pasta);
            var g = ChannelCostGroup.Parse(pasta.ChannelCostJson)!;
            Assert.Equal((100_000m, 5_000m), ChannelCostGroup.For(g, M(1)));
            Assert.Equal(105_000m, pasta.HifoPrice);
            Assert.All(items.Where(i => i.HifoSource != HifoSources.Bom), i => Assert.Null(i.ChannelCostJson));
        }
    }

    // ======================= گزارش =======================

    private static string Json(params (bool P, int[] Ch, decimal C)[] g)
        => ChannelCostGroup.Serialize(g.Select(x => new ChannelCostGroup { Packaging = x.P, Mask = ChannelCostGroup.MaskOf(x.Ch), Cost = x.C }));

    [Fact]
    public async Task Toggle_WithAndWithoutPackaging_PercentagesAndPackagingColumn()
    {
        SeedRun(Oct(1), 35_000m, Json((false, new[] { 1, 2, 3, 4 }, 30_000m), (true, new[] { 1, 2, 3 }, 5_000m)));
        ChannelSale(Oct(2), "اسنپ فود", 10, 1_000_000m);
        var r = await Report(Oct(1), Oct(3));
        var line = Assert.Single(r.Rows);
        Assert.Equal("1", line.ChannelKey);
        Assert.Equal(300_000m, line.FoodCost);
        Assert.Equal(50_000m, line.PackagingCost);
        Assert.Equal(30m, line.FoodCostPct);
        Assert.Equal(35m, line.FoodCostPctWithPackaging);
        Assert.Equal(30m, r.Total.FoodCostPct);
        Assert.Equal(35m, r.Total.FoodCostPctWithPackaging);
        Assert.Equal(50_000m, r.Total.PackagingCost);
    }

    [Fact]
    public async Task UnitDetail_UsesLatestStandardPriceThroughEndDateAcrossChannels()
    {
        SeedRun(Oct(1), 35_000m, Json((false, new[] { 1, 2 }, 30_000m), (true, new[] { 1 }, 5_000m)));
        ChannelSale(Oct(2), "اسنپ فود", 10, 900_000m, itemSale: false);
        ChannelSale(Oct(2), "سالن", 3, 450_000m, itemSale: false);
        using (var db = Db())
        {
            db.SepidzItemSales.AddRange(
                new SepidzItemSale { SaleDate = Oct(1), SepidzBranchId = 2, ItemNumber = 1, Quantity = 2, GrossTotal = 200_000m },
                new SepidzItemSale { SaleDate = Oct(4), SepidzBranchId = 2, ItemNumber = 1, Quantity = 2, GrossTotal = 240_000m, TotalDiscount = 60_000m, NetSales = 180_000m },
                new SepidzItemSale { SaleDate = Oct(5), SepidzBranchId = 2, ItemNumber = 1, Quantity = 1, GrossTotal = 999_000m });
            await db.SaveChangesAsync();
        }

        Task<IReadOnlyDictionary<int, List<SepidzItemSaleRow>>> Read(DateOnly day, IReadOnlyList<int> branches, CancellationToken _)
        {
            Assert.Equal(2, Assert.Single(branches));
            // مبلغ تجمیعی آرشیو در روز ۴ فی ۱۲۰٬۰۰۰ می‌دهد، ولی قیمت گزارش اصلی ۱۲۵٬۰۰۰ است.
            return Task.FromResult<IReadOnlyDictionary<int, List<SepidzItemSaleRow>>>(new Dictionary<int, List<SepidzItemSaleRow>>
            {
                [2] = day == Oct(5) ? new() : new() { new() { Number = 1, Quantity = 2, UnitPrice = day == Oct(4) ? 125_000m : 100_000m } }
            });
        }

        using var lookupDb = Db();
        var latest = await HifoStandardSalePriceService.FindAsync(lookupDb, Pasta, null, Oct(4), Read, default);
        Assert.Equal(new HifoStandardSalePrice(Oct(4), 125_000m), latest);
        var afterCancellation = await HifoStandardSalePriceService.FindAsync(lookupDb, Pasta, null, Oct(5), Read, default);
        Assert.Equal(latest, afterCancellation);
        var earlier = await HifoStandardSalePriceService.FindAsync(lookupDb, Pasta, null, Oct(2), Read, default);
        Assert.Equal(new HifoStandardSalePrice(Oct(1), 100_000m), earlier);

        var snap = Assert.Single((await Report(Oct(2), Oct(4), channel: "1")).Rows);
        Assert.Equal(900_000m, snap.NetSales);
        Assert.Equal(50_000m, snap.PackagingCost);
        Assert.Equal(33.33m, snap.FoodCostPct);
        Assert.Equal(30_000m, snap.UnitFoodCost);
    }

    [Fact]
    public async Task UnitDetail_DetectsConflictsInsideOneBranchAndUsesSelectedBranch()
    {
        ChannelSale(Oct(2), "اسنپ فود", 10, 900_000m, itemSale: false);
        int branchId, otherId;
        using (var db = Db())
        {
            branchId = await db.Branches.Select(b => b.Id).SingleAsync();
            var other = new Branch { Title = "شعبه دیگر", ErpFacilityId = 12 };
            db.Branches.Add(other);
            await db.SaveChangesAsync();
            otherId = other.Id;
            db.SepidzBranchMaps.Add(new SepidzBranchMap { SepidzBranchId = 3, BranchId = other.Id });
            db.SepidzItemSales.AddRange(
                new SepidzItemSale { SaleDate = Oct(2), SepidzBranchId = 2, ItemNumber = 1, Quantity = 2, GrossTotal = 200_000m },
                new SepidzItemSale { SaleDate = Oct(2), SepidzBranchId = 3, ItemNumber = 1, Quantity = 1, GrossTotal = 120_000m });
            await db.SaveChangesAsync();
        }

        Task<IReadOnlyDictionary<int, List<SepidzItemSaleRow>>> Read(DateOnly day, IReadOnlyList<int> branches, CancellationToken _)
        {
            Assert.Equal(Oct(2), day);
            return Task.FromResult<IReadOnlyDictionary<int, List<SepidzItemSaleRow>>>(branches.ToDictionary(id => id,
                id => id == 2 ? new List<SepidzItemSaleRow> { new() { Number = 1, Quantity = 1, UnitPrice = 100_000m },
                                                             new() { Number = 1, Quantity = 1, UnitPrice = 120_000m } }
                              : new List<SepidzItemSaleRow> { new() { Number = 1, Quantity = 1, UnitPrice = 120_000m } }));
        }

        using var lookupDb = Db();
        var conflict = await HifoStandardSalePriceService.FindAsync(lookupDb, Pasta, branchId, Oct(2), Read, default);
        Assert.Equal(new HifoStandardSalePrice(Oct(2), null, true), conflict);
        var selected = await HifoStandardSalePriceService.FindAsync(lookupDb, Pasta, otherId, Oct(2), Read, default);
        Assert.Equal(new HifoStandardSalePrice(Oct(2), 120_000m), selected);
        Assert.Null(Assert.Single((await Report(Oct(2), Oct(2))).Rows).UnitFoodCost);
    }

    [Fact]
    public async Task UnmappedMethod_SeparateNoChannelRow_NotInChannelTotals()
    {
        SeedRun(Oct(1), 35_000m, Json((false, new[] { 1, 2, 3, 4 }, 30_000m), (true, new[] { 1, 2, 3 }, 5_000m)));
        ChannelSale(Oct(2), "اسنپ فود", 10, 1_000_000m);
        ChannelSale(Oct(2), "ناهار تایم", 4, 400_000m, item: 1);
        var r = await Report(Oct(1), Oct(3));
        Assert.Single(r.Rows);
        var none = Assert.Single(r.NoChannelRows);
        Assert.True(none.NoChannel);
        Assert.Equal(new[] { "ناهار تایم" }, none.Methods);
        Assert.Equal(4m, none.Quantity);
        Assert.Equal(1_000_000m, r.Total.NetSales);
        Assert.Equal(10m, r.Total.Quantity);
        Assert.NotNull(r.NoChannelTotal);
        Assert.DoesNotContain(r.Channels, c => c.NoChannel);
        // فیلتر کانال «none» فقط بدون کانال
        var only = await Report(Oct(1), Oct(3), channel: ChannelFoodCostService.NoChannelKey);
        Assert.Empty(only.Rows);
        Assert.Single(only.NoChannelRows);
    }

    [Fact]
    public async Task OldRun_WithoutChannelData_RecomputeNotice_NoInventedNumbers()
    {
        SeedRun(Oct(1), 35_000m, null);
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        var r = await Report(Oct(1), Oct(3));
        var line = Assert.Single(r.Rows);
        Assert.Null(line.FoodCostPct);
        Assert.Null(line.FoodCostPctWithPackaging);
        Assert.Equal(0m, line.FoodCost);
        Assert.Equal(ChannelFoodCostService.ReasonRecompute, line.Reason);
        Assert.Equal(new[] { "2026-10-01" }, r.RecomputeDays);
        Assert.Contains(r.Warnings, w => w.Contains(ChannelFoodCostService.RecomputeMessage));
    }

    [Fact]
    public async Task NonBomFinalItem_OneFoodGroup_NoRecompute()
    {
        SeedRun(Oct(1), 20_000m, null, source: HifoSources.Last);
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        var line = Assert.Single((await Report(Oct(1), Oct(3))).Rows);
        Assert.Equal(20m, line.FoodCostPct);
        Assert.Equal(0m, line.PackagingCost);
    }

    /// <summary>معیار پذیرش: پاستا با فروش اسنپ‌فود و مشترکین، مدل ۲ (BOM روز فروش × قیمت روز ارزیابی) و مدل ۱.</summary>
    [Fact]
    public async Task Acceptance_PastaSnappAndSubscribers_Model2AndModel1()
    {
        // اجرای روز ارزیابی: قیمت مواد اولیه
        using (var db = Db())
        {
            db.HifoRuns.Add(new HifoRun
            {
                RunDate = Eval, SavedBy = "admin",
                Items = Prices().Select(kv => new HifoRunItem { PfaId = kv.Key, ProductId = kv.Key / 10, Code = "R", Title = "ماده", Kind = ProductKinds.Raw, Unit = "عدد", HifoPrice = kv.Value, HifoSource = HifoSources.Last })
                    .Append(new HifoRunItem { PfaId = Pasta, ProductId = 500, Code = "5003001", Title = "پاستا", Kind = ProductKinds.Final, Unit = "عدد", HifoPrice = 105_000m, HifoSource = HifoSources.Bom,
                        ChannelCostJson = Json((false, new[] { 1, 2, 3, 4 }, 100_000m), (true, new[] { 1, 2, 3 }, 5_000m)) })
                    .ToList()
            });
            db.SaveChanges();
        }
        // مدل ۱: اجرای ذخیره‌شده‌ی پیش از روز فروش با همان گروه‌ها
        SeedRun(Oct(1), 105_000m, Json((false, new[] { 1, 2, 3, 4 }, 100_000m), (true, new[] { 1, 2, 3 }, 5_000m)));
        ChannelSale(Oct(2), "اسنپ فود", 10, 2_000_000m);
        ChannelSale(Oct(2), "مشترکین", 5, 1_000_000m);

        var erp = new FakeErpReader().Product(500, 3, "5003001", "پاستا", Unit, "عدد");
        for (var id = 100; id <= 110; id++) erp.Product(id, 1, "R" + id, "ماده " + id, Unit, "عدد");
        erp.DatedBom(Oct(1), Oct(3), 77, Pasta, "2026-09-01", 1, PastaLines());
        foreach (var l in erp.BomsByDate.Values) foreach (var b in l) b.Type = ErpBomTypes.SalesPackageOnDemand;

        Model2Result m2;
        using (var db = Db())
            m2 = await new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today)
                .ComputeAsync(new Model2Query { From = Oct(1), To = Oct(3), EvalDate = Eval }, erp, new Model2EngineSettings(), "fin");
        // مدل دوم خودش بی‌تغییر: بهای واحد = همه‌ی ردیف‌ها
        Assert.Equal(105_000m, Assert.Single(m2.Dishes).UnitCost);
        Assert.Equal(11, Assert.Single(Assert.Single(m2.Dishes).Days).ChannelIngredients!.Count);

        foreach (var model in new[] { 2, 1 })
        {
            var r = await Report(Oct(1), Oct(3), model, model == 2 ? m2 : null);
            var snapp = Assert.Single(r.Rows, x => x.ChannelKey == "1");
            var subs = Assert.Single(r.Rows, x => x.ChannelKey == "4,5");
            Assert.Equal(1_000_000m, snapp.FoodCost);       // ۱۰ × Σ۱۰ ردیف
            Assert.Equal(50_000m, snapp.PackagingCost);     // ۱۰ × ردیف بسته‌بندی
            Assert.Equal(500_000m, subs.FoodCost);          // همان غذای واحد
            Assert.Equal(0m, subs.PackagingCost);
            Assert.Equal(50m, snapp.FoodCostPct);
            Assert.Equal(52.5m, snapp.FoodCostPctWithPackaging);
            Assert.Equal(50m, subs.FoodCostPct);
            Assert.Equal(50m, subs.FoodCostPctWithPackaging);
            Assert.Equal(r.Model, model);
        }
    }

    [Fact]
    public async Task Model2_DayWithoutModel2Price_IsUncovered()
    {
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        var m2 = new Model2Result { EvalDate = "2026-10-20", Dishes = new() { new Model2Line { PfaId = Pasta, Code = "5003001", Title = "پاستا" } } };
        var r = await Report(Oct(1), Oct(3), 2, m2);
        var line = Assert.Single(r.Rows);
        Assert.Null(line.FoodCostPct);
        Assert.Equal(ChannelFoodCostService.ReasonNoModel2Day, line.Reason);
    }

    [Fact]
    public async Task Excel_Builds_WithAllSheets()
    {
        SeedRun(Oct(1), 35_000m, Json((false, new[] { 1, 2, 3, 4 }, 30_000m), (true, new[] { 1, 2, 3 }, 5_000m)));
        ChannelSale(Oct(2), "اسنپ فود", 10, 1_000_000m);
        var bytes = ChannelFoodCostExcel.Build(await Report(Oct(1), Oct(3)), null, true, "ریال");
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(new[] { "جمع کانال‌ها", "غذا به تفکیک کانال", "بدون کانال", "مشخصات" }, wb.Worksheets.Select(w => w.Name));
    }

    // ======================= بازبینی: فیلتر، شعبه، هشدارها، اجراها، ماسک‌ها =======================

    private static string PastaJson() => Json((false, new[] { 1, 2, 3, 4 }, 30_000m), (true, new[] { 1, 2, 3 }, 5_000m));

    [Fact]
    public async Task ChannelFilter_Explicit45_OnlySubscribers_InvalidValuesRejected()
    {
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(2), "اسنپ فود", 10, 1_000_000m);
        ChannelSale(Oct(2), "مشترکین", 5, 500_000m);
        ChannelSale(Oct(2), "ناهار تایم", 2, 200_000m);
        var r = await Report(Oct(1), Oct(3), channel: "4,5");
        var line = Assert.Single(r.Rows);
        Assert.Equal("4,5", line.ChannelKey);
        Assert.Empty(r.NoChannelRows);
        Assert.Equal("4,5", r.Channel);
        Assert.Equal("4,5", Assert.Single((await Report(Oct(1), Oct(3), channel: " 5 , 4 ")).Rows).ChannelKey);
        var all = await Report(Oct(1), Oct(3), channel: "");
        Assert.Equal(2, all.Rows.Count);
        Assert.Single(all.NoChannelRows);
        foreach (var bad in new[] { "abc", "0", "9", ",", "1,", "NONE", "-1" })
        {
            var (res, err) = await TryReport(Oct(1), Oct(3), channel: bad);
            Assert.Null(res);
            Assert.Equal(ChannelFoodCostService.InvalidChannelMessage, err);
        }
    }

    [Fact]
    public async Task BranchFilter_TwoMappedBranches_OnlySelectedBranch()
    {
        int jordan;
        using (var db = Db())
        {
            var j = new Branch { Title = "انبار شعبه جردن", ErpFacilityId = 37 };
            db.Branches.Add(j);
            db.SaveChanges();
            jordan = j.Id;
            db.SepidzBranchMaps.Add(new SepidzBranchMap { SepidzBranchId = 11, SepidzTitle = "فرش باکس جردن", BranchId = j.Id, Source = SepidzMapSources.Auto });
            db.SaveChanges();
        }
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m, sepidzBranch: 2);
        ChannelSale(Oct(2), "سالن", 4, 400_000m, sepidzBranch: 11);
        Assert.Equal(14m, Assert.Single((await Report(Oct(1), Oct(3))).Rows).Quantity);
        var r = await Report(Oct(1), Oct(3), branch: jordan);
        Assert.Equal(4m, Assert.Single(r.Rows).Quantity);
        Assert.Equal(jordan, r.BranchId);
        Assert.Equal(2, r.BranchOptions.Count);
    }

    [Fact]
    public async Task MissingChannelDays_And_UnlinkedNetSales_Warned()
    {
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        ChannelSale(Oct(3), "سالن", 3, 300_000m, channelSale: false);   // فروش کالا هست، کانال نه
        ChannelSale(Oct(2), "سالن", 2, 70_000m, item: 99);              // کالای اتصال‌نشده
        var r = await Report(Oct(1), Oct(3));
        Assert.Equal(new[] { "2026-10-03" }, r.MissingChannelDays);
        Assert.Contains(r.Warnings, w => w.Contains("فروش به تفکیک کانال نیست"));
        Assert.Equal(70_000m, r.UnlinkedNetSales);
        Assert.Contains(r.Warnings, w => w.Contains("اتصال‌نشده"));
        Assert.Equal(10m, Assert.Single(r.Rows).Quantity);
    }

    [Fact]
    public async Task Model2_CoveredDayWithoutChannelGroups_NotBookedAsFood()
    {
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        var m2 = new Model2Result
        {
            EvalDate = "2026-10-20",
            Dishes = new() { new Model2Line { PfaId = Pasta, Code = "5003001", Title = "پاستا", Unit = "عدد",
                Days = new() { new Model2DayRow { Date = "2026-10-02", Covered = true, UnitCost = 35_000m, ChannelGroups = null } } } }
        };
        var r = await Report(Oct(1), Oct(3), 2, m2);
        var line = Assert.Single(r.Rows);
        Assert.Null(line.FoodCostPct);
        Assert.Equal(0m, line.FoodCost);
        Assert.Equal(ChannelFoodCostService.ReasonModel2NoChannel, line.Reason);
        Assert.Contains(r.Warnings, w => w.Contains(ChannelFoodCostService.ReasonModel2NoChannel));
    }

    [Fact]
    public async Task RunSelection_LatestOnOrBeforeFrom_ThenRunsInsideRange_MetaFromLatestRun()
    {
        // پایگاه داده یک اجرا در هر روز را تضمین می‌کند (ایندکس یکتا)؛ ترتیب RunDate سپس Id
        SeedRun(new DateOnly(2026, 9, 1), 10_000m, Json((false, Array.Empty<int>(), 10_000m)));
        SeedRun(new DateOnly(2026, 9, 20), 20_000m, Json((false, Array.Empty<int>(), 20_000m)));
        SeedRun(Oct(2), 30_000m, Json((false, Array.Empty<int>(), 30_000m)));
        using (var db = Db())
        {
            var runId = db.HifoRuns.Single(r => r.RunDate == Oct(2)).Id;
            var it = db.HifoRunItems.Single(i => i.HifoRunId == runId);
            it.Title = "پاستای تازه"; it.Unit = "پرس";
            db.SaveChanges();
        }
        ChannelSale(Oct(1), "سالن", 1, 100_000m);
        ChannelSale(Oct(2), "سالن", 1, 100_000m);
        var line = Assert.Single((await Report(Oct(1), Oct(3))).Rows);
        Assert.Equal(50_000m, line.FoodCost);   // ۲۰٬۰۰۰ (اجرای ۲۰ شهریور) + ۳۰٬۰۰۰ (اجرای داخل بازه)
        Assert.Equal("پاستای تازه", line.Title);
        Assert.Equal("پرس", line.Unit);
    }

    [Fact]
    public async Task UnknownDish_UnitIsDash_TotalCountsDishOnce()
    {
        ChannelSale(Oct(2), "سالن", 1, 100_000m);
        ChannelSale(Oct(2), "اسنپ فود", 1, 100_000m);
        var r = await Report(Oct(1), Oct(3));
        Assert.All(r.Rows, l => Assert.Equal(ChannelFoodCostService.NoUnit, l.Unit));
        Assert.Equal(2, r.Rows.Count);
        Assert.Equal(1, r.Total.Dishes);
    }

    [Fact]
    public void GroupLines_CountOrProductMismatch_NullGroupsWithWarning()
    {
        var bom = new ErpBom { Id = 1, ProductFeatureApplicabilityId = Pasta, Type = 3 };
        var ings = new List<ErpIngredient> { Line(100, 1, new[] { 1 }), Line(101, 1, new[] { 2 }) };
        var one = new List<CostNode> { new() { ProductId = 100, LineHifo = 5 } };
        var (g1, w1) = PricingEngine.GroupLines(bom, ings, one, 1);
        Assert.Null(g1);
        Assert.Contains(PricingEngine.ChannelLinesMismatch, w1);
        var swapped = new List<CostNode> { new() { ProductId = 101, LineHifo = 5 }, new() { ProductId = 100, LineHifo = 7 } };
        Assert.Null(PricingEngine.GroupLines(bom, ings, swapped, 1).Groups);
        var ok = new List<CostNode> { new() { ProductId = 100, LineHifo = 5 }, new() { ProductId = 101, LineHifo = 7 } };
        Assert.Equal(2, PricingEngine.GroupLines(bom, ings, ok, 1).Groups!.Count);
    }

    [Fact]
    public async Task OutOfRangeChannelIds_MatchNoChannel_NotAll_WithWarning()
    {
        var lines = PastaLines().Take(10).Append(Line(110, 1m, new[] { 31, 40 }, packaging: true)).ToArray();
        var row = await EngineRow(PastaErp(ErpBomTypes.SalesPackageScheduled, lines));
        foreach (var ch in new[] { 1, 2, 3, 4, 5 })
            Assert.Equal(0m, ChannelCostGroup.For(row.ChannelGroups!, M(ch)).Packaging);
        Assert.Contains(row.HifoWarnings!, w => w.Contains("کانال نامعتبر") && w.Contains("هیچ کانالی"));
        Assert.Equal(105_000m, row.HifoPrice);   // HIFO کل بی‌تغییر

        Assert.Equal(0, ChannelCostGroup.MaskOf(new List<int>()));
        Assert.Equal(0, ChannelCostGroup.MaskOf(null));
        Assert.Equal(ChannelCostGroup.NoChannelMask, ChannelCostGroup.MaskOf(new[] { 0, 31, -1 }));
        Assert.Equal(M(2), ChannelCostGroup.MaskOf(new[] { 2, 99 }));
        Assert.False(new ChannelCostGroup { Mask = ChannelCostGroup.NoChannelMask }.ActiveIn(ChannelFoodCostService.AllChannelsMask));
    }

    [Fact]
    public void LenientErpJson_EdgeCases()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        List<int>? Ch(string json) => JsonSerializer.Deserialize<ErpIngredient>("{\"salesChannels\":" + json + "}", o)!.SalesChannels;
        int? It(string json) => JsonSerializer.Deserialize<ErpIngredient>("{\"ingredientType\":" + json + ",\"qty\":3}", o)!.IngredientType;
        const int U = LenientErpIntListConverter.Unreadable;
        Assert.Equal(new[] { 2 }, Ch("[2.0]"));
        Assert.Equal(new[] { U }, Ch("[2.5]"));
        Assert.Equal(new[] { U, 3 }, Ch("[[1,2],3]"));
        Assert.Equal(new[] { 4 }, Ch("[{\"id\":4,\"value\":9}]"));
        Assert.Equal(new[] { 9 }, Ch("[{\"value\":9,\"id\":4}]"));
        Assert.Equal(new[] { U }, Ch("[{\"title\":\"x\",\"nested\":{\"id\":2}}]"));
        Assert.Equal(new[] { 3 }, Ch("3"));
        Assert.Equal(new[] { 3 }, Ch("\"3\""));
        Assert.Equal(new[] { U }, Ch("\"abc\""));
        Assert.Equal(new[] { U }, Ch("[null]"));
        Assert.Empty(Ch("[]")!);
        Assert.Null(Ch("null"));
        Assert.Equal(5, It("5.0"));
        Assert.Null(It("5.5"));
        Assert.Null(It("[5]"));
        Assert.Equal(5, It("{\"value\":5}"));
        Assert.Null(It("true"));
        // بعد از شیء/آرایه‌ی ردشده، فیلدهای بعدی درست خوانده می‌شوند
        Assert.Equal(3m, JsonSerializer.Deserialize<ErpIngredient>("{\"ingredientType\":{\"a\":[1,{\"b\":2}],\"id\":5},\"qty\":3}", o)!.Qty);
        Assert.Equal(5, JsonSerializer.Deserialize<ErpIngredient>("{\"ingredientType\":{\"a\":[1,{\"b\":2}],\"id\":5},\"qty\":3}", o)!.IngredientType);
        Assert.Equal(3m, JsonSerializer.Deserialize<ErpIngredient>("{\"ingredientType\":[1,[2]],\"qty\":3}", o)!.Qty);
    }

    // ======================= فیلتر برند و منو (plan-ns-shemroon-channel-food-cost-brand-menu-filter.md) =======================

    /// <summary>غذای دوم: کالای سپیدز 2 → PFA 6000</summary>
    private const int Soup = 6000;

    private void SeedSoup()
    {
        using var db = Db();
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = 2, ItemTitle = "سوپ", PfaId = Soup, PfaCode = "5003002", PfaTitle = "سوپ", Confirmed = true, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    private int AddBrand(string title, bool active = true, int sort = 1)
    {
        using var db = Db();
        var b = new HifoBrand { Title = title, IsActive = active, SortOrder = sort };
        db.HifoBrands.Add(b);
        db.SaveChanges();
        return b.Id;
    }

    private int AddMenu(int brandId, string title, bool active = true, int sort = 1)
    {
        using var db = Db();
        var m = new HifoMenu { BrandId = brandId, Title = title, IsActive = active, SortOrder = sort };
        db.HifoMenus.Add(m);
        db.SaveChanges();
        return m.Id;
    }

    private void Assign(int pfa, int menuId, DateOnly from)
    {
        using var db = Db();
        db.HifoMenuAssignments.Add(new HifoMenuAssignment { PfaId = pfa, MenuId = menuId, EffectiveFrom = from, CreatedBy = "t" });
        db.SaveChanges();
    }

    [Fact]
    public async Task Dashboard_BrandAndMenuFilterUsesSaleDayAssignmentsAcrossBothPeriodsAndListsFullCatalog()
    {
        var oldBrand = AddBrand("فرش باکس");
        var newBrand = AddBrand("شیکاگو گریل");
        var inactiveBrand = AddBrand("آرشیو", active: false);
        var oldMenu = AddMenu(oldBrand, "پاستا");
        var newMenu = AddMenu(newBrand, "پاستا");
        var inactiveMenu = AddMenu(inactiveBrand, "پاستای قدیمی", active: false);
        Assign(Pasta, oldMenu, Oct(1));
        Assign(Pasta, newMenu, Oct(10));
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(5), "سالن", 3, 300_000m);
        ChannelSale(Oct(10), "سالن", 7, 700_000m);

        using var db = Db();
        var controller = DashboardController(db);
        Task<IActionResult> Report(int? brandId, int? menuId) => controller.Get("2026-10-10", "2026-10-10",
            "2026-10-05", "2026-10-05", null, null, brandId, menuId, default);

        var brandReport = Assert.IsType<ChannelFoodCostAnalysis>(Assert.IsType<OkObjectResult>(await Report(oldBrand, null)).Value);
        Assert.Equal(300_000m, brandReport.Base.NetSales);
        Assert.Equal(0m, brandReport.Current.NetSales);
        Assert.Empty(brandReport.Trend);
        Assert.Contains(brandReport.BrandOptions, o => o.Id == inactiveBrand && !o.IsActive);
        Assert.Contains(brandReport.MenuOptions, o => o.Id == inactiveMenu && o.BrandId == inactiveBrand && !o.IsActive);

        var menuReport = Assert.IsType<ChannelFoodCostAnalysis>(Assert.IsType<OkObjectResult>(await Report(null, newMenu)).Value);
        Assert.Equal(0m, menuReport.Base.NetSales);
        Assert.Equal(700_000m, menuReport.Current.NetSales);
        Assert.Equal(700_000m, Assert.Single(menuReport.Trend).NetSales);
        Assert.IsType<BadRequestObjectResult>(await Report(oldBrand, newMenu));
        Assert.IsType<BadRequestObjectResult>(await Report(null, -1));
    }

    [Fact]
    public async Task Dashboard_MultipleSelectionsCombineWithinFiltersWithoutDuplicatingSales()
    {
        SeedSoup();
        var brandA = AddBrand("فرش باکس");
        var brandB = AddBrand("شیکاگو گریل");
        var menuA = AddMenu(brandA, "پاستا");
        var menuB = AddMenu(brandB, "سوپ");
        Assign(Pasta, menuA, Oct(1));
        Assign(Soup, menuB, Oct(1));
        SeedRun(Oct(1), 35_000m, PastaJson());
        using var db = Db();
        var originalBranch = db.Branches.Single();
        var otherBranch = new Branch { Title = "شعبه دوم", ErpFacilityId = 12 };
        var excludedBranch = new Branch { Title = "شعبه سوم", ErpFacilityId = 13 };
        db.Branches.AddRange(otherBranch, excludedBranch);
        db.SaveChanges();
        db.SepidzBranchMaps.AddRange(new SepidzBranchMap { SepidzBranchId = 3, BranchId = otherBranch.Id },
            new SepidzBranchMap { SepidzBranchId = 4, BranchId = excludedBranch.Id });
        db.SaveChanges();
        foreach (var day in new[] { Oct(5), Oct(10) })
        {
            ChannelSale(day, "اسنپ فود", 1, 100_000m);
            ChannelSale(day, "مشترکین", 2, 200_000m, item: 2, sepidzBranch: 3);
            ChannelSale(day, "روش ناشناخته", 3, 300_000m, sepidzBranch: 3);
            ChannelSale(day, "سالن", 4, 400_000m);
            ChannelSale(day, "اسنپ فود", 5, 500_000m, sepidzBranch: 4);
        }

        var controller = DashboardController(db);
        var action = await controller.Get("2026-10-10", "2026-10-10", "2026-10-05", "2026-10-05",
            null, null, null, null, default, [originalBranch.Id, otherBranch.Id, otherBranch.Id],
            ["1", "5,4", "4,5", "none"], [brandA, brandB], [menuA, menuB]);
        var result = Assert.IsType<ChannelFoodCostAnalysis>(Assert.IsType<OkObjectResult>(action).Value);
        Assert.Equal(600_000m, result.Base.NetSales);
        Assert.Equal(600_000m, result.Current.NetSales);
        Assert.Equal(6m, result.Current.Quantity);
        Assert.Equal(400_000m, result.Current.CoveredNet);
        Assert.Equal(new[] { "1", "4,5", "none" }, result.Current.Channels.Select(c => c.ChannelKey));
        Assert.Equal(600_000m, result.Trend.Sum(row => row.NetSales));
        Assert.IsType<BadRequestObjectResult>(await controller.Get("2026-10-10", "2026-10-10", "2026-10-05", "2026-10-05",
            null, null, null, null, default, brandIds: [brandA], menuIds: [menuA, menuB]));
    }

    [Fact]
    public async Task BrandFilter_OnlyBrandDishes_InRowsNoChannelRowsAndTotals()
    {
        SeedSoup();
        var a = AddBrand("شیکاگو گریل", sort: 1);
        var b = AddBrand("فرش باکس", sort: 2);
        var ma = AddMenu(a, "منوی اصلی");
        var mb = AddMenu(b, "منوی اصلی");
        Assign(Pasta, ma, new DateOnly(2026, 9, 1));
        Assign(Soup, mb, new DateOnly(2026, 9, 1));
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        ChannelSale(Oct(2), "ناهار تایم", 1, 100_000m);
        ChannelSale(Oct(2), "سالن", 4, 400_000m, item: 2);
        ChannelSale(Oct(2), "ناهار تایم", 2, 200_000m, item: 2);

        var ra = await Report(Oct(1), Oct(3), brand: a);
        Assert.Equal(Pasta, Assert.Single(ra.Rows).PfaId);
        Assert.Equal(Pasta, Assert.Single(ra.NoChannelRows).PfaId);
        Assert.Equal(10m, ra.Total.Quantity);
        Assert.Equal(1_000_000m, ra.Total.NetSales);
        Assert.Equal(1m, ra.NoChannelTotal!.Quantity);
        Assert.Equal(10m, Assert.Single(ra.Channels).Quantity);
        Assert.Equal(a, ra.BrandId);

        var rb = await Report(Oct(1), Oct(3), brand: b);
        Assert.Equal(Soup, Assert.Single(rb.Rows).PfaId);
        Assert.Equal(4m, rb.Total.Quantity);
        Assert.Equal(2m, rb.NoChannelTotal!.Quantity);

        // اکسل همان ردیف‌ها و فیلتر را دارد
        var bytes = ChannelFoodCostExcel.Build(ra, null, false, "ریال");
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        var lines = wb.Worksheet("غذا به تفکیک کانال");
        Assert.Equal("5003001", lines.Cell(2, 2).GetString());
        Assert.True(lines.Cell(3, 1).IsEmpty());
        var spec = wb.Worksheet("مشخصات");
        Assert.Contains(spec.Column(1).CellsUsed(), c => c.GetString() == "فیلتر برند" && c.CellRight().GetString() == "شیکاگو گریل");

        // گزینه‌ها: هر دو برند و منوها با شناسه‌ی برند، به ترتیب برند
        Assert.Equal(new[] { a, b }, ra.BrandOptions.Select(o => o.Id));
        Assert.Equal(new[] { (ma, a), (mb, b) }, ra.MenuOptions.Select(o => (o.Id, o.BrandId)));
    }

    [Fact]
    public async Task MenuFilter_OnlyDishesInThatMenu_BrandCoversAllItsMenus()
    {
        SeedSoup();
        var a = AddBrand("شیکاگو گریل");
        var m1 = AddMenu(a, "منوی ناهار", sort: 1);
        var m2 = AddMenu(a, "منوی شام", sort: 2);
        Assign(Pasta, m1, Oct(1));
        Assign(Soup, m2, Oct(1));
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        ChannelSale(Oct(2), "سالن", 4, 400_000m, item: 2);
        Assert.Equal(Pasta, Assert.Single((await Report(Oct(1), Oct(3), menu: m1)).Rows).PfaId);
        Assert.Equal(Soup, Assert.Single((await Report(Oct(1), Oct(3), menu: m2)).Rows).PfaId);
        Assert.Equal(Pasta, Assert.Single((await Report(Oct(1), Oct(3), brand: a, menu: m1)).Rows).PfaId);
        Assert.Equal(14m, (await Report(Oct(1), Oct(3), brand: a)).Total.Quantity);
    }

    [Fact]
    public async Task EffectiveDate_DishMovedOnDay10_EarlierDaysOldMenu_LaterDaysNewMenu_Model1And2()
    {
        var a = AddBrand("شیکاگو گریل");
        var m1 = AddMenu(a, "منوی ۱", sort: 1);
        var m2 = AddMenu(a, "منوی ۲", sort: 2);
        Assign(Pasta, m1, Oct(1));
        Assign(Pasta, m2, Oct(10));
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(5), "سالن", 3, 300_000m);
        ChannelSale(Oct(9), "سالن", 2, 200_000m);
        ChannelSale(Oct(10), "سالن", 7, 700_000m);
        ChannelSale(Oct(12), "سالن", 1, 100_000m);

        var r1 = await Report(Oct(1), Oct(15), menu: m1);
        var l1 = Assert.Single(r1.Rows);
        Assert.Equal(5m, l1.Quantity);
        Assert.Equal(2, l1.SalesDays);
        Assert.Equal(150_000m, l1.FoodCost);   // ۵ × ۳۰٬۰۰۰
        Assert.Equal(8m, Assert.Single((await Report(Oct(1), Oct(15), menu: m2)).Rows).Quantity);
        Assert.Equal(13m, Assert.Single((await Report(Oct(1), Oct(15), brand: a)).Rows).Quantity);

        // مدل ۲: همان قاعده روی روزهای نتیجه‌ی کش‌شده
        var groups = ChannelCostGroup.Parse(PastaJson());
        var m2r = new Model2Result
        {
            EvalDate = "2026-10-20",
            Dishes = new() { new Model2Line { PfaId = Pasta, Code = "5003001", Title = "پاستا", Unit = "عدد",
                Days = new[] { 5, 9, 10, 12 }.Select(d => new Model2DayRow { Date = "2026-10-" + d.ToString("00"), Covered = true, UnitCost = 35_000m, ChannelGroups = groups }).ToList() } }
        };
        var r2 = await Report(Oct(1), Oct(15), 2, m2r, menu: m2);
        var l2 = Assert.Single(r2.Rows);
        Assert.Equal(8m, l2.Quantity);
        Assert.Equal(240_000m, l2.FoodCost);   // ۸ × ۳۰٬۰۰۰
        Assert.Equal(2, r2.Model);
    }

    [Fact]
    public async Task NoMenuOnSaleDay_ExcludedWhenBrandOrMenuSet_IncludedWithoutFilter()
    {
        SeedSoup();
        var a = AddBrand("شیکاگو گریل");
        var m1 = AddMenu(a, "منوی اصلی");
        Assign(Pasta, m1, Oct(3));          // پیش از ۳ مهر منو ندارد
        ChannelSale(Oct(2), "سالن", 6, 600_000m);
        ChannelSale(Oct(3), "سالن", 1, 100_000m);
        ChannelSale(Oct(2), "سالن", 4, 400_000m, item: 2);   // سوپ هیچ تخصیصی ندارد
        var r = await Report(Oct(1), Oct(3), brand: a);
        var line = Assert.Single(r.Rows);
        Assert.Equal(Pasta, line.PfaId);
        Assert.Equal(1m, line.Quantity);
        Assert.Equal(1m, (await Report(Oct(1), Oct(3), menu: m1)).Total.Quantity);
        Assert.Equal(11m, (await Report(Oct(1), Oct(3))).Total.Quantity);
    }

    [Fact]
    public async Task InvalidBrandMenu_UnknownOrMismatch_Rejected_ServiceAndController()
    {
        var a = AddBrand("شیکاگو گریل");
        var b = AddBrand("فرش باکس");
        var ma = AddMenu(a, "منوی اصلی");
        AddMenu(b, "منوی اصلی");
        ChannelSale(Oct(2), "سالن", 1, 100_000m);
        foreach (var (brand, menu, msg) in new (int?, int?, string)[]
                 {
                     (999, null, ChannelFoodCostService.InvalidBrandMessage),
                     (null, 999, ChannelFoodCostService.InvalidMenuMessage),
                     (0, null, ChannelFoodCostService.InvalidBrandMessage),
                     (b, ma, ChannelFoodCostService.MenuBrandMismatchMessage)
                 })
        {
            var (res, err) = await TryReport(Oct(1), Oct(3), brand: brand, menu: menu);
            Assert.Null(res);
            Assert.Equal(msg, err);
            using var db = Db();
            var ctl = new HifoChannelFoodCostController(db, new SepidzChannelSalesService(db), null!, null!, null!);
            var bad = Assert.IsType<BadRequestObjectResult>(await ctl.Report("2026-10-01", "2026-10-03", null, null, brand, menu, 1, null, CancellationToken.None));
            Assert.Equal(msg, bad.Value!.GetType().GetProperty("message")!.GetValue(bad.Value));
        }
        Assert.Null((await TryReport(Oct(1), Oct(3), brand: a, menu: ma)).Error);
    }

    [Fact]
    public async Task NoFilter_SameTotalsAsBefore_InactiveOptionsOnlyWithAssignmentsInRange()
    {
        SeedSoup();
        SeedRun(Oct(1), 35_000m, PastaJson());
        ChannelSale(Oct(2), "سالن", 10, 1_000_000m);
        ChannelSale(Oct(2), "ناهار تایم", 1, 100_000m);
        ChannelSale(Oct(2), "سالن", 4, 400_000m, item: 2);
        var before = await Report(Oct(1), Oct(3));
        Assert.Empty(before.BrandOptions);

        var active = AddBrand("فعال", sort: 1);
        var oldBrand = AddBrand("قدیمی با تخصیص", active: false, sort: 2);
        var goneBrand = AddBrand("قدیمی بی‌تخصیص", active: false, sort: 3);
        var mActive = AddMenu(active, "منوی فعال", sort: 1);
        var mInactiveUsed = AddMenu(active, "منوی غیرفعال با تخصیص", active: false, sort: 2);
        var mInactiveUnused = AddMenu(active, "منوی غیرفعال بی‌تخصیص", active: false, sort: 3);
        var mOld = AddMenu(oldBrand, "منوی برند قدیمی", active: false);
        var mGone = AddMenu(goneBrand, "منوی برند حذفی", active: false);
        Assign(Pasta, mInactiveUsed, new DateOnly(2026, 9, 1));
        Assign(Soup, mOld, Oct(1));
        Assign(Soup, mGone, new DateOnly(2026, 8, 1));   // پیش از شروع بازه جایگزین شد → در بازه نیست
        Assign(Pasta, mInactiveUnused, Oct(20));         // بعد از بازه

        var after = await Report(Oct(1), Oct(3));
        Assert.Equal(before.Total.Quantity, after.Total.Quantity);
        Assert.Equal(before.Total.NetSales, after.Total.NetSales);
        Assert.Equal(before.Total.FoodCost, after.Total.FoodCost);
        Assert.Equal(before.Rows.Count, after.Rows.Count);
        Assert.Equal(before.NoChannelTotal!.Quantity, after.NoChannelTotal!.Quantity);
        Assert.Null(after.BrandId);
        Assert.Null(after.MenuId);

        Assert.Equal(new[] { active, oldBrand }, after.BrandOptions.Select(o => o.Id));
        Assert.False(after.BrandOptions[1].IsActive);
        Assert.Equal(new[] { mActive, mInactiveUsed, mOld }, after.MenuOptions.Select(o => o.Id));
        Assert.DoesNotContain(after.MenuOptions, o => o.Id == mGone || o.Id == mInactiveUnused);
    }

    // ======================= مسیرها، نقش‌ها و UI =======================

    [Fact]
    public void Controller_RoutesAndRoles()
    {
        Assert.Equal("api/hifo/channel-food-cost", ((RouteAttribute)typeof(HifoChannelFoodCostController).GetCustomAttributes(typeof(RouteAttribute), false).Single()).Template);
        string[] RolesOf(string action)
        {
            var m = typeof(HifoChannelFoodCostController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoChannelFoodCostController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf("Report"));
        Assert.Equal(new[] { "Admin", "Finance" }, RolesOf("Excel"));
        Assert.DoesNotContain(typeof(HifoChannelFoodCostController).GetMethods(), m => m.GetCustomAttributes(typeof(HttpPostAttribute), false).Any()
            || m.GetCustomAttributes(typeof(HttpPutAttribute), false).Any() || m.GetCustomAttributes(typeof(HttpDeleteAttribute), false).Any());
    }

    [Fact]
    public void Ui_TabPanelTogglesAndScript()
    {
        var root = SourceRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        Assert.Contains("data-hftab=\"cf\"", html);
        Assert.Contains("فودکاست به تفکیک کانال", html);
        Assert.Contains("id=\"hf-p-cf\"", html);
        Assert.Contains("data-cfmodel=\"2\"", html);
        Assert.Contains("data-cfpack=\"1\"", html);
        Assert.Contains("هزینه بسته‌بندی", html);
        Assert.Contains("<script src=\"js/chfc.js\"></script>", html);
        // تب‌های قبلی همه سر جایشان
        foreach (var t in new[] { "raw", "prod", "saved", "fc", "bm", "m2" }) Assert.Contains("data-hftab=\"" + t + "\"", html);
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "chfc.js"));
        Assert.Contains("/api/hifo/channel-food-cost", js);
        Assert.Contains("foodCostPctWithPackaging", js);
        // فیلتر برند و منو
        Assert.Contains("id=\"cf-brand\"", html);
        Assert.Contains("id=\"cf-menu\"", html);
        Assert.Contains("&brandId=", js);
        Assert.Contains("&menuId=", js);
        Assert.Contains("menuOptions", js);
    }

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
