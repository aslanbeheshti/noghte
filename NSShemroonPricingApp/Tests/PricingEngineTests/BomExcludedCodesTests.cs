using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-bom-excluded-codes (۲۰۲۶-۱۱-۲۳): «کالاهای حذف‌شده از BOM» (پیش‌فرض ۱۰۱۲۰۰۱ آب شرب) — یک یا چند تست برای هر ردیف
/// جدول I/O: پیش‌فرض، محاسبه مصرف، لایه‌ی پایین‌تر، انحراف مصرف، نیازمندی/MRP، قیمت‌گذاری، ویرایش فهرست و فهرست خالی.
/// ERP جعلی (فقط GET)؛ هیچ تماس یا نوشتن واقعی.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public sealed class BomExcludedCodesTests : IDisposable
{
    private const string WaterCode = "1012001";
    private static readonly DateOnly D = new(2026, 11, 21);
    private const string Day = "2026-11-21T00:00:00";

    private readonly SqliteConnection _appConn = new("DataSource=:memory:");
    private readonly SqliteConnection _branchConn = new("DataSource=:memory:");

    public BomExcludedCodesTests()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        _appConn.Open();
        using (var db = NewAppDb()) db.Database.EnsureCreated();
        _branchConn.Open();
        using (var db = NewBranchDb()) db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        _appConn.Dispose();
        _branchConn.Dispose();
    }

    private AppDbContext NewAppDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_appConn).Options);
    private BranchDbContext NewBranchDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_branchConn).Options);

    private SettingsService Settings(AppDbContext db) => new(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));

    /// <summary>مقدار ذخیره‌شده‌ی تنظیم (مثل ذخیره از صفحه‌ی تنظیمات؛ JSON رشته)</summary>
    private void Store(string codes)
    {
        using var db = NewAppDb();
        db.AppSettings.Add(new AppSetting { Key = nameof(PricingSettings.BomExcludedCodes), Value = JsonSerializer.Serialize(codes), UpdatedBy = "t" });
        db.SaveChanges();
    }

    private static SettingsUpdateRequest Request(string? bomExcluded) => new()
    {
        ErpBaseUrl = "https://erp.example/api",
        ErpUsername = "erp-user",
        ErpPassword = "secret-1",
        TypeRaw = "1",
        TypeSemi = "2",
        TypeFinal = "3",
        BomExcludedCodes = bomExcluded
    };

    // ================================================================== تنظیم: پیش‌فرض، ویرایش، خالی

    [Fact]
    public async Task Default_NeverSaved_ListIsWater()
    {
        Assert.Equal(WaterCode, new PricingSettings().BomExcludedCodes);
        using var db = NewAppDb();
        var svc = Settings(db);
        Assert.Equal(WaterCode, (await svc.GetAsync()).BomExcludedCodes);
        Assert.Equal(new[] { WaterCode }, (await svc.GetForUiAsync()).BomExcludedCodes);
        Assert.Equal(new HashSet<string> { WaterCode }, await BomExclusion.LoadAsync(svc));
        Assert.Equal(new HashSet<string> { WaterCode }, await BomExclusion.LoadAsync(null)); // بدون سرویس (تست‌ها) = پیش‌فرض
        // ذخیره‌ی فرم قدیمی (بدون این فیلد) پیش‌فرض را نگه می‌دارد
        Assert.Null(await svc.SaveAsync(Request(null), "admin"));
        Assert.Equal(WaterCode, (await svc.GetAsync()).BomExcludedCodes);
        // «کالاهای بی‌هزینه» دست نخورده
        Assert.Equal("", (await svc.GetAsync()).ZeroCostCodes);
    }

    [Fact]
    public async Task EditList_SecondCodeNormalised_InvalidRejectedWithZeroCostStyleMessage_EmptyClears()
    {
        using var db = NewAppDb();
        var svc = Settings(db);

        Assert.Null(await svc.SaveAsync(Request("1012001, ۱۰۰۹۰۰۲\nw-7 1012001"), "admin"));
        Assert.Equal("1012001,1009002,W-7", (await svc.GetAsync()).BomExcludedCodes);
        Assert.Equal(new[] { "1012001", "1009002", "W-7" }, (await svc.GetForUiAsync()).BomExcludedCodes);

        // همان قواعد و قالب پیام «کالاهای بی‌هزینه»
        var tooLong = await svc.SaveAsync(Request(new string('9', 51)), "admin");
        Assert.Equal("کد کالای حذف‌شده از BOM حداکثر 50 نویسه است.", tooLong);
        var tooMany = await svc.SaveAsync(Request(string.Join(",", Enumerable.Range(1, 201))), "admin");
        Assert.Equal("حداکثر 200 کالای حذف‌شده از BOM مجاز است.", tooMany);
        Assert.Equal("1012001,1009002,W-7", (await svc.GetAsync()).BomExcludedCodes);

        // فهرست خالی = هیچ حذفی (نه پیش‌فرض)
        Assert.Null(await svc.SaveAsync(Request(""), "admin"));
        Assert.Equal("", (await svc.GetAsync()).BomExcludedCodes);
        Assert.Empty((await svc.GetForUiAsync()).BomExcludedCodes);
        Assert.Null(await BomExclusion.LoadAsync(svc));
    }

    // ================================================================== شعبه: BomExplosionService (محاسبه مصرف / نیازمندی)

    private const int Americano = 100;
    private const int Coffee = 9001, Water = 9002, Syrup = 9003, Packaging = 9004, SyrupBase = 9005;

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });

    /// <summary>ردیف آب در ERP جعلی چطور «آب» شناخته می‌شود.</summary>
    public enum WaterMatch
    {
        /// <summary>شکل ERP واقعی: productFeatureApplicabilities = ["1012001"]؛ جست‌وجوی PFA هیچ کدی نمی‌دهد</summary>
        PfaArray,
        /// <summary>فقط عنوان «1012001 - آب شرب»</summary>
        TitlePrefix,
        /// <summary>productId = 1012001 (در ERP شمرون شناسه = کد)</summary>
        ProductIdIsCode,
        /// <summary>فقط code جست‌وجوی ?ProductId= (پشتیبان)</summary>
        LookupCode,
        /// <summary>دو کد واریانت که فقط اولی ۱۰۱۲۰۰۱ است</summary>
        TwoVariantsOneListed,
        /// <summary>هیچ نشانه‌ای (ردیف باید بماند)</summary>
        None
    }

    /// <summary>
    /// ۱۰۰ «آمریکانو» → قهوه ×۱ + آب ۰٫۱۶ + شربت نیمه‌آماده ×۲ + بسته‌بندی ×۱؛ شربت ۹۰۰۳ (لایه‌ی ۲) → پایه‌ی شربت ×۱ + آب ×۰٫۵.
    /// جست‌وجوی ?ProductId= هرگز productCode نمی‌دهد (و code فقط در حالت LookupCode). هیچ کالایی فعال انبار مرکزی نیست؛ موجودی شعبه خالی.
    /// </summary>
    private static GapFakeErp BranchErp(WaterMatch mode = WaterMatch.PfaArray)
    {
        var waterProduct = mode == WaterMatch.ProductIdIsCode ? 1012001 : 72;
        var waterTitle = mode == WaterMatch.TitlePrefix ? "1012001 - آب شرب" : "آب شرب";
        var waterPfas = mode switch
        {
            WaterMatch.PfaArray => new[] { WaterCode },
            WaterMatch.TwoVariantsOneListed => new[] { WaterCode, "1012002" },
            _ => Array.Empty<string>()
        };
        object WaterLine(decimal qty) => new { productId = waterProduct, qty, unitId = 1, productTitle = waterTitle, productFeatureApplicabilities = waterPfas };

        return new GapFakeErp(path =>
        {
            if (path.StartsWith("facilities/1044/active-items?"))
                return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
            if (path.StartsWith("product-feature-applicabilities?ProductType=2"))
                return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
            if (path.StartsWith("inventory-items?FacilityId=11&"))
                return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
            if (path.StartsWith("product-feature-applicabilities?ProductId="))
            {
                var productId = int.Parse(path.Split('=')[1]);
                var pfa = productId switch { 71 => Coffee, 72 or 1012001 => Water, 73 => Syrup, 74 => Packaging, 75 => SyrupBase, _ => 0 };
                if (pfa == 0) return null;
                if (pfa == Water && mode == WaterMatch.LookupCode)
                    return Ok(new { items = new[] { new { id = pfa, productTitle = "آب شرب", unitId = 3, categoryId = 5, code = WaterCode } } });
                return Ok(new { items = new[] { new { id = pfa, productTitle = "کالا " + pfa, unitId = 3, categoryId = 5 } } });
            }
            if (path == "product-feature-applicabilities/100/boms/" + Day + "/ingredients")
                return Ok(new
                {
                    items = new object[]
                    {
                        new { productId = 71, qty = 1.0m, unitId = 1, productTitle = "قهوه", productFeatureApplicabilities = new[] { "C-9001" } },
                        WaterLine(0.16m),
                        new { productId = 73, qty = 2.0m, unitId = 1, productTitle = "شربت" },
                        new { productId = 74, qty = 1.0m, unitId = 1, productTitle = "بسته بندی", productFeatureApplicabilities = new[] { "C-9004" } }
                    }
                });
            if (path == "product-feature-applicabilities/" + Syrup + "/boms/" + Day + "/ingredients")
                return Ok(new
                {
                    items = new object[]
                    {
                        new { productId = 75, qty = 1.0m, unitId = 1, productTitle = "پایه شربت" },
                        WaterLine(0.5m)
                    }
                });
            if (path.Contains("/boms/"))
                return Ok(new { items = Array.Empty<object>() });
            if (path.StartsWith("product-feature-applicabilities/"))
            {
                var id = int.Parse(path.Substring("product-feature-applicabilities/".Length));
                return Ok(new { id, title = "کالا " + id, unitId = 3, categoryId = 5 });
            }
            return null;
        });
    }

    private static async Task<Dictionary<int, decimal>> Consumption(BomExplosionService svc, GapFakeErp erp, decimal qty = 10)
    {
        var leaves = await svc.ExplodeManyAsync(erp, new Dictionary<int, decimal> { [Americano] = qty }, D, alwaysExplodeRoot: true);
        Assert.Empty(erp.Posts);
        return leaves.ToDictionary(l => l.PfaId, l => l.TotalQty);
    }

    [Fact]
    public async Task Consumption_Default_WaterAbsent_OthersUnchanged()
    {
        var r = await Consumption(new BomExplosionService(), BranchErp());
        Assert.False(r.ContainsKey(Water));
        Assert.Equal(10m, r[Coffee]);
        Assert.Equal(10m, r[Packaging]);
        Assert.Equal(20m, r[SyrupBase]); // ۱۰ × ۲ × ۱
        Assert.Equal(3, r.Count);
    }

    [Fact]
    public async Task Consumption_DeeperLayer_WaterInsideSubBomDroppedToo_SettingFromDb()
    {
        using var db = NewAppDb();
        var r = await Consumption(new BomExplosionService(Settings(db)), BranchErp());
        Assert.False(r.ContainsKey(Water)); // نه از لایه‌ی ۱ (۱٫۶) و نه از شربت (۱۰ × ۲ × ۰٫۵)
        Assert.Equal(20m, r[SyrupBase]);
    }

    [Fact]
    public async Task Consumption_DefaultMode_MatchesOnPfaCodeArray_LookupHasNoCodes()
    {
        var erp = BranchErp(WaterMatch.PfaArray);
        var r = await Consumption(new BomExplosionService(), erp);
        Assert.False(r.ContainsKey(Water));
        // ردیف آب پیش از جست‌وجوی PFA کنار رفت (هیچ ?ProductId=72)
        Assert.DoesNotContain("product-feature-applicabilities?ProductId=72", erp.Gets);
    }

    [Theory]
    [InlineData(WaterMatch.TitlePrefix)]
    [InlineData(WaterMatch.ProductIdIsCode)]
    [InlineData(WaterMatch.LookupCode)]
    public async Task Consumption_OtherMatchRules_WaterDropped(WaterMatch mode)
    {
        var r = await Consumption(new BomExplosionService(), BranchErp(mode));
        Assert.False(r.ContainsKey(Water));
        Assert.Equal(20m, r[SyrupBase]);
    }

    [Fact]
    public async Task Consumption_NothingIdentifiesWater_LineKept_NoFalsePositive()
    {
        var r = await Consumption(new BomExplosionService(), BranchErp(WaterMatch.None));
        Assert.Equal(11.6m, r[Water]);
    }

    [Fact]
    public async Task Consumption_PartialPfaArrayListed_LineKept()
    {
        Store("1012001"); // ردیف آب با دو کد واریانت که فقط یکی در فهرست است
        using var db = NewAppDb();
        var r = await Consumption(new BomExplosionService(Settings(db)), BranchErp(WaterMatch.TwoVariantsOneListed));
        Assert.Equal(11.6m, r[Water]);
    }

    [Fact]
    public async Task Consumption_EmptyList_NothingExcluded_WaterBackAtEveryLayer()
    {
        Store("");
        using var db = NewAppDb();
        var r = await Consumption(new BomExplosionService(Settings(db)), BranchErp());
        Assert.Equal(11.6m, r[Water]); // ۱۰ × ۰٫۱۶ + ۱۰ × ۲ × ۰٫۵
        Assert.Equal(4, r.Count);
    }

    [Fact]
    public async Task Consumption_EditedList_AppliesToNextRun()
    {
        Store("C-9004"); // فقط بسته‌بندی؛ آب برمی‌گردد
        using var db = NewAppDb();
        var r = await Consumption(new BomExplosionService(Settings(db)), BranchErp());
        Assert.False(r.ContainsKey(Packaging));
        Assert.Equal(11.6m, r[Water]);
    }

    [Fact]
    public async Task Requirement_Mrp_NeedHasNoWater()
    {
        using (var b = NewBranchDb())
        {
            b.SalesForecastEntries.Add(new SalesForecastEntry { FacilityId = 11, ForecastDate = D, ItemId = Americano, Quantity = 10 });
            b.SaveChanges();
        }
        var erp = BranchErp();
        using var db = NewBranchDb();
        var result = await new RequirementCalculationService(db, new GapFactory(erp), new BomExplosionService())
            .RunAsync(new CurrentUserInfo { UserId = 7, FacilityId = 11, FacilityName = "شعبه", Role = BranchRoles.Branch, ErpUsername = "u", ErpPasswordDecrypted = "x" },
                new RunRequirementCalculationRequest { WorkingDate = D, CountedItems = new List<CountedItemInputDto>() });

        var items = result.ShortageItems.ToDictionary(i => i.ItemId);
        Assert.False(items.ContainsKey(Water));
        Assert.Equal(10m, items[Coffee].RequiredQty);
        Assert.Equal(20m, items[SyrupBase].RequiredQty);
        Assert.Empty(erp.Posts);
        // ذخیره‌شده (مبنای سفارش انبار مرکزی) هم آب ندارد
        using var check = NewBranchDb();
        Assert.DoesNotContain(check.RequirementCalculationItems, i => i.ItemId == Water);
    }

    // ================================================================== شعبه: انحراف مصرف روزانه (لایه‌ی ۱)

    private static ExplosionCatalog CoffeeCatalog(HashSet<string>? excluded) => new()
    {
        Products = new()
        {
            [71] = new ErpProduct { Id = 71, Code = "C-71", UnitId = 1 },
            [72] = new ErpProduct { Id = 72, Code = WaterCode, UnitId = 1 },
            [74] = new ErpProduct { Id = 74, Code = "C-74", UnitId = 1 }
        },
        Pfas = new()
        {
            [Coffee] = new ErpPfa { Id = Coffee, ProductId = 71, Code = "C-71", Title = "قهوه", UnitId = 1, UnitFactor = 1 },
            [Water] = new ErpPfa { Id = Water, ProductId = 72, Code = WaterCode, Title = "آب شرب", UnitId = 1, UnitFactor = 1 },
            [Packaging] = new ErpPfa { Id = Packaging, ProductId = 74, Code = "C-74", Title = "بسته بندی", UnitId = 1, UnitFactor = 1 },
            [Americano] = new ErpPfa { Id = Americano, ProductId = 70, Code = "F-70", Title = "آمریکانو", UnitId = 1, UnitFactor = 1 }
        },
        Boms = new() { [Americano] = new ErpBom { Id = 1, ProductFeatureApplicabilityId = Americano } },
        Ingredients = new()
        {
            [Americano] = new List<ErpIngredient>
            {
                new() { ProductId = 71, Qty = 1m, UnitId = 1 },
                new() { ProductId = 72, Qty = 0.16m, UnitId = 1 },
                new() { ProductId = 74, Qty = 1m, UnitId = 1 }
            }
        },
        ExcludedCodes = excluded
    };

    private static BranchDaySaleLine AmericanoSale(decimal qty) => new()
    {
        ItemNumber = 1, ItemTitle = "آمریکانو", SaleMethodTitle = "سالن", Quantity = qty, PfaId = Americano, MapState = BranchDaySaleMapStates.Confirmed
    };

    [Fact]
    public void Variance_DefaultList_NoWaterInLinesOrHash()
    {
        var with = ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(10) }, CoffeeCatalog(null));
        Assert.Contains(with.Lines, l => l.ItemId == Water); // خاموش = مثل قبل

        var r = ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(10) }, CoffeeCatalog(ZeroCostCodeList.ToSet(PricingSettings.DefaultBomExcludedCodes)));
        Assert.DoesNotContain(r.Lines, l => l.ItemId == Water);
        Assert.Equal(new[] { Coffee, Packaging }, r.Lines.Select(l => l.ItemId).OrderBy(x => x));
        Assert.Empty(r.Warnings);
        // هش حواله‌ی فروش = هش همان ردیف‌ها بدون آب
        Assert.Equal(ConsumptionVarianceExplosion.Hash(with.Lines.Where(l => l.ItemId != Water)), ConsumptionVarianceExplosion.Hash(r.Lines));
        Assert.NotEqual(ConsumptionVarianceExplosion.Hash(with.Lines), ConsumptionVarianceExplosion.Hash(r.Lines));
    }

    [Fact]
    public void Variance_MatchByCatalogPfaCode_AndNoConversionNeededForExcludedLine()
    {
        var c = CoffeeCatalog(ZeroCostCodeList.ToSet(WaterCode));
        c.Products[72].Code = "P-72"; // فقط کد PFA (کاتالوگ) در فهرست
        c.Products[72].UnitId = 5;    // واحد متفاوت: بدون حذف تبدیل لازم بود
        Assert.Empty(ConsumptionVarianceExplosion.NeededConversions(new[] { AmericanoSale(1) }, c));
        var r = ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(1) }, c);
        Assert.DoesNotContain(r.Lines, l => l.ItemId == Water);
        Assert.Empty(r.Warnings); // هشدار «تبدیل واحد» برای ردیف حذف‌شده نمی‌آید
    }

    [Fact]
    public void Variance_TwoVariants_OneListedKept_BothListedDropped_ConversionsSkipSameLines()
    {
        // کالای ۷۲ دو واریانت دارد: ۹۰۰۲ (کد ۱۰۱۲۰۰۱) و ۹۰۱۲ (کد ۱۰۱۲۰۰۲)؛ کد کالا در فهرست نیست؛ واحد ردیف ≠ واحد کالا
        ExplosionCatalog Cat(string codes)
        {
            var c = CoffeeCatalog(ZeroCostCodeList.ToSet(codes));
            c.Products[72].Code = "P-72";
            c.Products[72].UnitId = 5;
            c.Pfas[9012] = new ErpPfa { Id = 9012, ProductId = 72, Code = "1012002", Title = "آب شرب ۲", UnitId = 5, UnitFactor = 1 };
            c.Conversions[(1, 5)] = 1m;
            return c;
        }

        var one = Cat(WaterCode);
        Assert.Contains((1, 5), ConsumptionVarianceExplosion.NeededConversions(new[] { AmericanoSale(1) }, one));
        Assert.Contains(ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(1) }, one).Lines, l => l.ItemId is Water or 9012);

        var both = Cat(WaterCode + ",1012002");
        Assert.Empty(ConsumptionVarianceExplosion.NeededConversions(new[] { AmericanoSale(1) }, both));
        var r = ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(1) }, both);
        Assert.DoesNotContain(r.Lines, l => l.ItemId is Water or 9012);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Variance_RealErpShape_PfaCodeListOnLine_TitlePrefix()
    {
        // ERP واقعی: productFeatureApplicabilities = ["1012001"] (Web JSON → عدد ۱۰۱۲۰۰۱، ناشناخته در کاتالوگ = همان مقدار)
        var c = CoffeeCatalog(ZeroCostCodeList.ToSet(WaterCode));
        c.Products[72].Code = "P-72";
        c.Ingredients[Americano][1].ProductFeatureApplicabilities = new List<int> { 1012001 };
        var rc = ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(1) }, c);
        Assert.DoesNotContain(rc.Lines, l => l.ItemId == Water);
        Assert.Empty(rc.Warnings); // حذف شد، نه «کالای ERP ردیف پیدا نشد»

        var t = CoffeeCatalog(ZeroCostCodeList.ToSet(WaterCode));
        t.Products[72].Code = "P-72";
        t.Pfas[Water].Code = "X";
        t.Ingredients[Americano][1].ProductTitle = "1012001 - آب شرب";
        Assert.DoesNotContain(ConsumptionVarianceExplosion.Explode(new[] { AmericanoSale(1) }, t).Lines, l => l.ItemId == Water);
    }

    // ================================================================== پنل مرکزی: موتور قیمت‌گذاری

    private const int Kg = 1;
    private const int RicePfa = 10, WaterPfa = 50, SauceSemi = 200, Soup = 300;

    /// <summary>سوپ (۳۰۰) = ۲ برنج + ۰٫۸ آب + ۱ سس نیمه‌ساخته؛ سس (۲۰۰) = ۱ برنج + ۰٫۵ آب. آب بدون خرید و گردش.</summary>
    private static FakeErpReader SoupErp(bool embedded = false)
    {
        var erp = new FakeErpReader()
            .Product(1, 1, "1001001", "برنج", Kg, "کیلوگرم")
            .Product(5, 1, WaterCode, "آب شرب", Kg, "کیلوگرم")
            .Product(20, 2, "2001", "سس", Kg, "کیلوگرم")
            .Product(30, 3, "3001", "سوپ", Kg, "کیلوگرم")
            .Invoice(1, "2026-09-25", RicePfa, 120m, qty: 1);
        erp.Moves(RicePfa, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        if (embedded)
        {
            erp.Bom(Soup, Ing(1, 2m, Kg), Ing(5, 0.8m, Kg), Ing(20, 1m, Kg));
            erp.Bom(SauceSemi, Ing(1, 1m, Kg), Ing(5, 0.5m, Kg));
        }
        else
        {
            erp.RealBom(Soup, Ing(1, 2m, Kg), Ing(5, 0.8m, Kg), Ing(20, 1m, Kg));
            erp.RealBom(SauceSemi, Ing(1, 1m, Kg), Ing(5, 0.5m, Kg));
        }
        return erp;
    }

    private static PricingEngineOptions Options(FakeErpReader erp, string? excluded, string? zero = null) => new()
    {
        PriceSource = PriceSources.App,
        Invoices = new PurchaseInvoiceIndex(erp.InvoiceDetails.Values.Where(d => d != null).Select(d => new CachedPurchaseInvoice
        {
            Id = d!.Id,
            Date = TehranTime.DayOf(d.Date),
            Status = d.Status,
            ReferenceNos = (d.InventoryTransactions ?? new()).Select(t => t.ReferenceNo ?? "").ToList(),
            Lines = (d.Items ?? new()).Select(i => (i.ProductFeatureApplicabilityId, i.Qty, i.UnitId, i.Fee)).ToList()
        })),
        OpeningFees = new Dictionary<int, decimal> { [RicePfa] = 100m },
        Date = new DateOnly(2026, 10, 4),
        Today = new DateOnly(2026, 10, 4),
        FacilityId = 1,
        MaxConcurrency = 6,
        ComputeHifo = true,
        ZeroCostCodes = ZeroCostCodeList.ToSet(zero),
        BomExcludedCodes = ZeroCostCodeList.ToSet(excluded)
    };

    private static async Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions o)
        => await new PricingEngine(erp, o).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task Pricing_WaterLineAbsentFromBreakdownAtEveryLayer_CostSameAsZeroCost()
    {
        var erp = SoupErp();
        var result = await Run(erp, Options(erp, WaterCode));
        var soup = Assert.Single(result.Rows, r => r.PfaId == Soup);
        Assert.DoesNotContain(soup.Detail.Children, c => c.ProductId == 5);
        var sauceNode = Assert.Single(soup.Detail.Children, c => c.ProductId == 20);
        Assert.DoesNotContain(sauceNode.Children, c => c.ProductId == 5);
        var sauce = Assert.Single(result.Rows, r => r.PfaId == SauceSemi);
        Assert.DoesNotContain(sauce.Detail.Children, c => c.ProductId == 5);
        Assert.False(soup.IncompleteLast);
        Assert.False(soup.IncompleteAvg);
        Assert.DoesNotContain(result.Rows, r => r.PfaId == WaterPfa); // آب دیگر برگ هیچ BOMی نیست

        // بها همان «آب بی‌هزینه» قبلی (آب ۰ بود)
        var erp0 = SoupErp();
        var zeroRun = await Run(erp0, Options(erp0, "", zero: WaterCode));
        var soup0 = Assert.Single(zeroRun.Rows, r => r.PfaId == Soup);
        Assert.Contains(soup0.Detail.Children, c => c.ProductId == 5);
        Assert.Equal(soup0.LastPrice, soup.LastPrice);
        Assert.Equal(soup0.AvgPrice, soup.AvgPrice);
        Assert.Equal(soup0.HifoPrice, soup.HifoPrice);
    }

    [Fact]
    public async Task Pricing_EmbeddedIngredients_FilteredToo_AllWaterBomNotReRead()
    {
        var erp = SoupErp(embedded: true).Product(6, 3, "3002", "آب بطری", Kg, "کیلوگرم");
        erp.Bom(60, Ing(5, 1m, Kg)); // BOMی که فقط آب دارد
        var result = await Run(erp, Options(erp, WaterCode));
        var soup = Assert.Single(result.Rows, r => r.PfaId == Soup);
        Assert.DoesNotContain(soup.Detail.Children, c => c.ProductId == 5);
        Assert.DoesNotContain(60, erp.BomIngredientCalls);
    }

    /// <summary>
    /// بازبینی (MEDIUM): «یخ» نیمه‌ساخته (۴۰۰) = فقط آب؛ «نوشابه با یخ» (۵۰۰) = ۱ برنج + ۰٫۲ یخ. با حذف آب، یخ ۰ و کامل است (بدون «BOM خالی»)
    /// و والد هم کامل است — هم وقتی اجزا از ERP خوانده می‌شوند (RealBom) و هم وقتی همراه boms/{date} آمده‌اند.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pricing_AllLinesExcludedSemi_ZeroComplete_ParentComplete(bool embedded)
    {
        var erp = new FakeErpReader()
            .Product(1, 1, "1001001", "برنج", Kg, "کیلوگرم")
            .Product(5, 1, WaterCode, "آب شرب", Kg, "کیلوگرم")
            .Product(40, 2, "4001", "یخ", Kg, "کیلوگرم")
            .Product(50, 3, "5001", "نوشابه با یخ", Kg, "کیلوگرم")
            .Invoice(1, "2026-09-25", RicePfa, 120m, qty: 1);
        erp.Moves(RicePfa, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        if (embedded)
        {
            erp.Bom(400, Ing(5, 1m, Kg));
            erp.Bom(500, Ing(1, 1m, Kg), Ing(40, 0.2m, Kg));
        }
        else
        {
            erp.RealBom(400, Ing(5, 1m, Kg));
            erp.RealBom(500, Ing(1, 1m, Kg), Ing(40, 0.2m, Kg));
        }

        var result = await Run(erp, Options(erp, WaterCode));

        var ice = Assert.Single(result.Rows, r => r.PfaId == 400);
        Assert.Equal(0m, ice.LastPrice);
        Assert.Equal(0m, ice.AvgPrice);
        Assert.Equal(0m, ice.HifoPrice);
        Assert.False(ice.IncompleteLast);
        Assert.False(ice.IncompleteAvg);
        Assert.False(ice.IncompleteHifo);
        Assert.DoesNotContain(PricingWarnings.EmptyBom, ice.Warnings);
        Assert.DoesNotContain(PricingWarnings.EmptyBom, ice.HifoWarnings ?? new List<string>());
        Assert.Empty(ice.Detail.Children);

        var drink = Assert.Single(result.Rows, r => r.PfaId == 500);
        Assert.False(drink.IncompleteLast);
        Assert.False(drink.IncompleteAvg);
        Assert.False(drink.IncompleteHifo);
        var iceLine = Assert.Single(drink.Detail.Children, c => c.ProductId == 40);
        Assert.Equal(0m, iceLine.LineLast);
        Assert.False(iceLine.IncompleteLast);
        Assert.DoesNotContain(PricingWarnings.EmptyBom, iceLine.Warnings);
        // بها = فقط برنج (همان اجرا با یخِ بی‌هزینه)
        var rice = Assert.Single(drink.Detail.Children, c => c.ProductId == 1);
        Assert.Equal(rice.LineLast, drink.LastPrice);
        Assert.Equal(rice.LineAvg, drink.AvgPrice);
        Assert.Equal(rice.LineHifo, drink.HifoPrice);
        if (embedded) Assert.DoesNotContain(400, erp.BomIngredientCalls);
    }

    [Fact]
    public async Task Pricing_AllCandidatePfaCodesListed_ProductCodeNot_LineDropped()
    {
        FakeErpReader Erp()
        {
            var erp = new FakeErpReader()
                .Product(1, 1, "1001001", "برنج", Kg, "کیلوگرم")
                .Product(30, 3, "3001", "سوپ", Kg, "کیلوگرم");
            erp.Products.Add(new ErpProduct { Id = 9, Type = 1, Code = "P-9", Title = "یخ", UnitId = Kg, UnitTitle = "کیلوگرم" });
            erp.Pfas.Add(new ErpPfa { Id = 91, ProductId = 9, Code = "V-91", Title = "یخ ۱", UnitId = Kg, UnitFactor = 1, UnitTitle = "کیلوگرم" });
            erp.Pfas.Add(new ErpPfa { Id = 92, ProductId = 9, Code = "V-92", Title = "یخ ۲", UnitId = Kg, UnitFactor = 1, UnitTitle = "کیلوگرم" });
            erp.Bom(Soup, Ing(1, 1m, Kg), Ing(9, 1m, Kg, 91, 92));
            return erp;
        }
        var both = Assert.Single((await Run(Erp(), Options(Erp(), "v-91, V-92"))).Rows, r => r.PfaId == Soup);
        Assert.DoesNotContain(both.Detail.Children, c => c.ProductId == 9);
        var one = Assert.Single((await Run(Erp(), Options(Erp(), "V-91"))).Rows, r => r.PfaId == Soup);
        Assert.Contains(one.Detail.Children, c => c.ProductId == 9);
    }

    // ================================================================== UI تنظیمات (بررسی متنی wwwroot)

    [Fact]
    public void SettingsUi_CardNextToZeroCost_SendsAndLoadsList()
    {
        var html = ReadSource("wwwroot", "pricing", "index.html");
        var js = ReadSource("wwwroot", "pricing", "js", "app.js");
        var zcCard = html.IndexOf("id=\"s-zc-card\"", StringComparison.Ordinal);
        var bx = html.IndexOf("id=\"s-bx-list\"", StringComparison.Ordinal);
        var esCard = html.IndexOf("id=\"s-es-card\"", StringComparison.Ordinal);
        Assert.True(zcCard > 0 && bx > zcCard && esCard > bx, "فهرست «کالاهای حذف‌شده از BOM» کنار «کالاهای بی‌هزینه» است");
        Assert.Contains("کالاهای حذف‌شده از BOM", html);
        Assert.Contains("id=\"s-bx-code\"", html);
        Assert.Contains("id=\"s-bx-add\"", html);
        Assert.Contains("bomExcludedCodes: BX.loaded ? BX.codes.join(',') : null", js);
        Assert.Contains("bxSet(SET.bomExcludedCodes)", js);
    }

    private static string ReadSource(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [Fact]
    public async Task Pricing_EmptyList_OutputUnchanged_WaterLineStays()
    {
        var erp = SoupErp();
        var result = await Run(erp, Options(erp, ""));
        var soup = Assert.Single(result.Rows, r => r.PfaId == Soup);
        Assert.Contains(soup.Detail.Children, c => c.ProductId == 5);
        Assert.Contains(Assert.Single(soup.Detail.Children, c => c.ProductId == 20).Children, c => c.ProductId == 5);
    }

    [Fact]
    public async Task Pricing_ProductCodeOrAllCandidatePfaCodes()
    {
        // کالا با دو واریانت: فقط کد یکی در فهرست → ردیف می‌ماند؛ هر دو → حذف
        FakeErpReader Erp() => new FakeErpReader()
            .Product(1, 1, "1001001", "برنج", Kg, "کیلوگرم")
            .Product(7, 1, "7007", "یخ", Kg, "کیلوگرم", 1, 71)
            .Product(30, 3, "3001", "سوپ", Kg, "کیلوگرم")
            .Bom(Soup, Ing(1, 1m, Kg), Ing(7, 1m, Kg, 70, 71));
        var partial = Assert.Single((await Run(Erp(), Options(Erp(), "7007"))).Rows, r => r.PfaId == Soup);
        Assert.DoesNotContain(partial.Detail.Children, c => c.ProductId == 7); // کد کالا = همه‌ی واریانت‌ها
        var onePfa = Assert.Single((await Run(Erp(), Options(Erp(), "7007-71"))).Rows, r => r.PfaId == Soup);
        Assert.Contains(onePfa.Detail.Children, c => c.ProductId == 7);
    }
}
