using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Sepidz;

namespace PricingEngineTests;

/// <summary>
/// «محاسبات فروش ← مصرف مواد (BOM)» با کانال فروش (پلن plan-ns-shemroon-branch-sales-consumption-channels، ۲۰۲۶-۱۱-۲۳):
/// همه‌ی ردیف‌های جدول ورودی/خروجی با BomExplosionService واقعی و ERP جعلی (فقط GET) + یک تست در سطح RunAsync.
/// کانال‌ها: ۱ = اسنپ‌فود، ۲ = سالن، ۳ = سایت آنلاین، ۴ = مشترکین.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class SalesConsumptionChannelTests : IDisposable
{
    private static readonly DateOnly D = new(2026, 11, 21);
    private const string Day = "2026-11-21T00:00:00";
    private const int Fid = 11;
    private const int Coffee = 9001, Packaging = 9002, Syrup = 9003, SyrupBase = 9004, Cup = 9005;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public SalesConsumptionChannelTests()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });

    /// <summary>
    /// ERP جعلی (شکل واقعی ingredients با salesChannels و فیلدهای اضافه):
    /// ۱۰۰ «آمریکانو» → قهوه (بدون کانال، ×۱) + بسته‌بندی {۱،۳،۴} (×۱) + شربت نیمه‌آماده (بدون کانال، ×۲)؛
    /// شربت ۹۰۰۳ (لایه‌ی ۲) → پایه‌ی شربت با کانال {۹} (×۱) که نباید فیلتر شود؛ ۲۰۰ «چای» → بسته‌بندی {۱،۳،۴} + لیوان {۲}.
    /// هیچ کالایی فعال انبار مرکزی نیست.
    /// </summary>
    private static GapFakeErp Erp() => new(path =>
    {
        if (path.StartsWith("facilities/1044/active-items?"))
            return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
        if (path.StartsWith("product-feature-applicabilities?ProductType=2"))
            return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
        if (path.StartsWith("product-feature-applicabilities?ProductId="))
        {
            var productId = int.Parse(path.Split('=')[1]);
            var pfa = productId switch { 71 => Coffee, 72 => Packaging, 73 => Syrup, 74 => SyrupBase, 75 => Cup, 76 => 100, _ => 0 };
            if (pfa == 0) return null;
            return Ok(new { items = new[] { new { id = pfa, productTitle = "کالا " + pfa, unitId = 3, categoryId = 5 } } });
        }
        if (path == "product-feature-applicabilities/100/boms/" + Day + "/ingredients")
            return Ok(new
            {
                items = new object[]
                {
                    new { productId = 71, qty = 1.0m, unitId = 1, productTitle = "قهوه", salesChannels = Array.Empty<int>(), ingredientType = 5 },
                    new { productId = 72, qty = 1.0m, unitId = 1, productTitle = "بسته بندی نوشیدنی گرم360", salesChannels = new[] { 1, 3, 4 }, ingredientType = 5 },
                    new { productId = 73, qty = 2.0m, unitId = 1, productTitle = "شربت", ingredientType = 5 }
                }
            });
        if (path == "product-feature-applicabilities/200/boms/" + Day + "/ingredients")
            return Ok(new
            {
                items = new object[]
                {
                    new { productId = 72, qty = 1.0m, unitId = 1, productTitle = "بسته بندی نوشیدنی گرم360", salesChannels = new[] { 1, 3, 4 } },
                    new { productId = 75, qty = 1.0m, unitId = 1, productTitle = "لیوان سالن", salesChannels = new[] { 2 } }
                }
            });
        // ۳۰۰ «ست» → خود آمریکانو (PFA ۱۰۰، محصول ۷۶) ×۱ با کانال {۲}: ۱۰۰ هم ریشه است و هم فرزند لایه‌ی ۱
        if (path == "product-feature-applicabilities/300/boms/" + Day + "/ingredients")
            return Ok(new { items = new object[] { new { productId = 76, qty = 1.0m, unitId = 1, productTitle = "آمریکانو", salesChannels = new[] { 2 } } } });
        if (path == "product-feature-applicabilities/" + Syrup + "/boms/" + Day + "/ingredients")
            return Ok(new { items = new object[] { new { productId = 74, qty = 1.0m, unitId = 1, productTitle = "پایه شربت", salesChannels = new[] { 9 } } } });
        if (path.Contains("/boms/"))
            return Ok(new { items = Array.Empty<object>() });
        if (path.StartsWith("product-feature-applicabilities/"))
        {
            var id = int.Parse(path.Substring("product-feature-applicabilities/".Length));
            return Ok(new { id, title = "کالا " + id, unitId = 3, categoryId = 5 });
        }
        return null;
    });

    private static List<(IReadOnlyCollection<int> Channels, decimal Qty)> Split(params (int[] Channels, decimal Qty)[] parts)
        => parts.Select(p => ((IReadOnlyCollection<int>)p.Channels.ToList(), p.Qty)).ToList();

    private static async Task<Dictionary<int, decimal>> Explode(decimal qty, List<(IReadOnlyCollection<int> Channels, decimal Qty)>? split, int root = 100)
    {
        var splits = split == null ? null : new Dictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>> { [root] = split };
        var erp = Erp();
        var leaves = await new BomExplosionService().ExplodeManyAsync(erp, new Dictionary<int, decimal> { [root] = qty }, D,
            alwaysExplodeRoot: true, rootChannelSplits: splits);
        Assert.Empty(erp.Posts);
        return leaves.ToDictionary(l => l.PfaId, l => l.TotalQty);
    }

    // ------------------------------------------------------------------ جدول ورودی/خروجی (BomExplosionService واقعی)

    [Fact]
    public async Task MixedChannels_CoffeeForAll_PackagingOnlyForSnappfoodShare()
    {
        // آمریکانو ۵ = سالن ۲ + اسنپ‌فود ۳
        var r = await Explode(5, Split((new[] { 2 }, 2), (new[] { 1 }, 3)));
        Assert.Equal(5m, r[Coffee]);
        Assert.Equal(3m, r[Packaging]);
    }

    [Fact]
    public async Task AllOneChannel_DineIn_PackagingAbsent()
    {
        var r = await Explode(5, Split((new[] { 2 }, 5)));
        Assert.Equal(5m, r[Coffee]);
        Assert.False(r.ContainsKey(Packaging));
    }

    [Fact]
    public async Task EmptyLineChannels_CountedForEverySale()
    {
        // قهوه salesChannels=[]، شربت بدون فیلد salesChannels: هر دو برای هر فروشی
        var r = await Explode(4, Split((new[] { 2 }, 1), (new[] { 3 }, 3)));
        Assert.Equal(4m, r[Coffee]);
        Assert.Equal(8m, r[SyrupBase]);   // ۴ × ۲ × ۱
        Assert.Equal(3m, r[Packaging]);   // فقط سهم سایت آنلاین
    }

    [Fact]
    public async Task NoChannelData_AllLines_AsToday()
    {
        var none = await Explode(5, null);
        Assert.Equal(5m, none[Coffee]);
        Assert.Equal(5m, none[Packaging]);

        // تفکیک برای کالای دیگری = این ریشه بدون داده
        var erp = Erp();
        var other = await new BomExplosionService().ExplodeManyAsync(erp, new Dictionary<int, decimal> { [100] = 5 }, D, alwaysExplodeRoot: true,
            rootChannelSplits: new Dictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>> { [200] = Split((new[] { 2 }, 5)) });
        Assert.Equal(5m, other.Single(l => l.PfaId == Packaging).TotalQty);
    }

    [Fact]
    public async Task SplitTotalZeroOrNegative_AllLines()
    {
        var zero = await Explode(5, Split((new[] { 2 }, 2), (new[] { 1 }, -2)));
        Assert.Equal(5m, zero[Packaging]);
        var negative = await Explode(5, Split((new[] { 2 }, -1)));
        Assert.Equal(5m, negative[Packaging]);
    }

    [Fact]
    public async Task NoChannelSale_AllLinesForThatShare()
    {
        // «بدون کانال» ۲ + سالن ۳ → بسته‌بندی فقط برای سهم بدون کانال
        var r = await Explode(5, Split((Array.Empty<int>(), 2), (new[] { 2 }, 3)));
        Assert.Equal(5m, r[Coffee]);
        Assert.Equal(2m, r[Packaging]);
    }

    [Fact]
    public async Task Shares_ActualSixVsChannelRowsTwoPlusTwo_PackagingThree()
    {
        var r = await Explode(6, Split((new[] { 2 }, 2), (new[] { 1 }, 2)));
        Assert.Equal(6m, r[Coffee]);
        Assert.Equal(3m, r[Packaging]);
    }

    [Fact]
    public async Task DeeperLayers_NotFiltered()
    {
        // پایه‌ی شربت (لایه‌ی ۲) کانال {۹} دارد؛ فروش فقط سالن — باز هم کامل حساب می‌شود
        var r = await Explode(5, Split((new[] { 2 }, 5)));
        Assert.Equal(10m, r[SyrupBase]);
    }

    [Fact]
    public async Task Parse_SalesChannels_FromRealErpShape()
    {
        // چای ۴ تمام سالن: بسته‌بندی {۱،۳،۴} نه، لیوان سالن {۲} بله
        var r = await Explode(4, Split((new[] { 2 }, 4)), root: 200);
        Assert.False(r.ContainsKey(Packaging));
        Assert.Equal(4m, r[Cup]);
    }

    [Fact]
    public async Task PartialOverlap_SaleChannels12_LineChannels134_LineCounts()
    {
        var r = await Explode(5, Split((new[] { 1, 2 }, 5)));
        Assert.Equal(5m, r[Packaging]);
    }

    [Fact]
    public async Task PfaRootAndLayer1Child_FilteredAsRoot_UnfilteredAsChild()
    {
        // آمریکانو ۵ تمام سالن (ریشه: بسته‌بندی حذف) + ست ۲ که آمریکانو را در لایه‌ی ۱ دارد (فرزند: بسته‌بندی کامل)
        var erp = Erp();
        var splits = new Dictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>
        {
            [100] = Split((new[] { 2 }, 5)),
            [300] = Split((new[] { 2 }, 2))
        };
        var leaves = (await new BomExplosionService().ExplodeManyAsync(erp, new Dictionary<int, decimal> { [100] = 5, [300] = 2 }, D,
            alwaysExplodeRoot: true, rootChannelSplits: splits)).ToDictionary(l => l.PfaId, l => l.TotalQty);
        Assert.Equal(5m + 2m, leaves[Coffee]);
        Assert.Equal(2m, leaves[Packaging]);       // فقط از آمریکانوی فرزند (۲ × ۱)، بدون فیلتر
        Assert.Equal(10m + 4m, leaves[SyrupBase]);
    }

    [Fact]
    public async Task Mrp_DefaultCall_Unchanged_AllLines()
    {
        // بدون پارامتر (مثل MRP/نیازمندی): همه‌ی ردیف‌ها، حتی ردیف‌های کانال‌دار
        var erp = Erp();
        var leaves = await new BomExplosionService().ExplodeManyAsync(erp, new Dictionary<int, decimal> { [200] = 4 }, D);
        Assert.Equal(4m, leaves.Single(l => l.PfaId == Packaging).TotalQty);
        Assert.Equal(4m, leaves.Single(l => l.PfaId == Cup).TotalQty);
    }

    // ------------------------------------------------------------------ سطح RunAsync

    private sealed class FakeSource : IConsumptionVarianceSource
    {
        public BranchDaySales Sales = new() { FacilityId = Fid, Date = D, SepidzBranchIds = { 2 } };
        public Exception? Error;
        public int Reads;
        public int Fetches;
        public Task<List<int>> SepidzBranchesOfFacilityAsync(int facilityId, CancellationToken ct = default) => Task.FromResult(new List<int> { 2 });
        public Task<SepidzFetchResult> FetchDayAsync(int facilityId, DateOnly day, string by, CancellationToken ct = default)
        {
            Fetches++;
            throw new InvalidOperationException("Sepidz call in consumption run");
        }
        public Task<BranchDaySales> GetDaySalesAsync(int facilityId, DateOnly day, CancellationToken ct = default)
        {
            Reads++;
            Assert.Equal((Fid, D), (facilityId, day));
            if (Error != null) throw Error;
            return Task.FromResult(Sales);
        }
        public Task<Dictionary<int, decimal>> LatestHifoPricesAsync(DateOnly asOf, IReadOnlyCollection<int> pfaIds, CancellationToken ct = default)
            => Task.FromResult(new Dictionary<int, decimal>());

        public FakeSource Line(int? pfa, string state, decimal qty, params int[] channels)
        {
            Sales.HasChannelSales = true;
            Sales.Lines.Add(new BranchDaySaleLine { ItemNumber = 1, ItemTitle = "x", SaleMethodTitle = "m", Channels = channels.ToList(), Quantity = qty, PfaId = pfa, MapState = state });
            return this;
        }
    }

    private sealed class FakeMetadata : IItemMetadataLookupService
    {
        public Task<Dictionary<int, ItemMetadataDto>> GetForFacilityAsync(IErpClient erpClient, int facilityId)
            => Task.FromResult(new Dictionary<int, ItemMetadataDto>());
    }

    private static CurrentUserInfo Clerk() => new()
    {
        UserId = 7, Username = "clerk", FacilityId = Fid, Role = BranchRoles.Branch, ErpUsername = "erp-11", ErpPasswordDecrypted = "p"
    };

    private void SeedSales(params (int Item, decimal Qty)[] rows)
    {
        using var db = NewDb();
        foreach (var r in rows)
            db.SalesActualEntries.Add(new SalesActualEntry { FacilityId = Fid, ItemId = r.Item, ItemName = "کالا " + r.Item, SaleDate = D, QtySold = r.Qty, Price = 1 });
        db.SaveChanges();
    }

    private async Task<(SalesConsumptionRunResultDto Run, Dictionary<int, decimal> Leaves, GapFakeErp Erp)> Run(FakeSource? source)
    {
        var erp = Erp();
        SalesConsumptionRunResultDto run;
        using (var db = NewDb())
            run = await new SalesConsumptionCalculationService(db, new GapFactory(erp), new BomExplosionService(), new DayClosureService(db), new FakeMetadata(), source)
                .RunAsync(Clerk(), D);
        using var read = NewDb();
        var leaves = read.SalesConsumptionEntries.AsNoTracking().Where(e => e.FacilityId == Fid && e.ConsumptionDate == D)
            .ToDictionary(e => e.ItemId, e => e.ConsumedQty);
        return (run, leaves, erp);
    }

    [Fact]
    public async Task RunAsync_AppliesChannelSharesFromLocalSepidz_FallbackForItemsWithoutData()
    {
        // آمریکانو فروش واقعی ۶ (سپیدز: سالن ۲ + اسنپ‌فود ۲)؛ چای ۴ فقط اتصال تأییدنشده دارد → همه‌ی ردیف‌ها
        SeedSales((100, 6), (200, 4));
        var source = new FakeSource()
            .Line(100, BranchDaySaleMapStates.Confirmed, 2, 2)
            .Line(100, BranchDaySaleMapStates.Confirmed, 2, 1)
            .Line(null, BranchDaySaleMapStates.Unconfirmed, 4, 2);

        var (run, leaves, erp) = await Run(source);

        Assert.True(run.Success, run.Message);
        Assert.Equal(1, run.ChannelAppliedCount);
        Assert.Equal(1, run.ChannelFallbackCount);
        Assert.Equal("برای 1 کالای فروخته‌شده داده‌ی کانال بود و کانال‌ها اعمال شد؛ 1 کالا داده‌ی کانال نداشت و با همه‌ی ردیف‌های BOM حساب شد.", run.ChannelNote);
        Assert.Equal(6m, leaves[Coffee]);
        Assert.Equal(3m + 4m, leaves[Packaging]);   // آمریکانو: ۶ × ۵۰٪؛ چای: همه‌ی ۴
        Assert.Equal(4m, leaves[Cup]);
        Assert.Equal(12m, leaves[SyrupBase]);
        Assert.Equal(1, source.Reads);
        Assert.Equal(0, source.Fetches);            // بدون فراخوانی سپیدز
        Assert.Empty(erp.Posts);                    // بدون نوشتن ERP

        using var db = NewDb();                     // فروش واقعی ذخیره‌شده دست نخورد
        Assert.Equal(new[] { 4m, 6m }, db.SalesActualEntries.OrderBy(e => e.QtySold).Select(e => e.QtySold).ToArray());
    }

    [Fact]
    public async Task RunAsync_ExcelDay_NoChannelRows_AllLinesAsBefore()
    {
        SeedSales((100, 5));
        var (run, leaves, _) = await Run(new FakeSource());
        Assert.True(run.Success);
        Assert.Equal((0, 1), (run.ChannelAppliedCount, run.ChannelFallbackCount));
        Assert.Equal(5m, leaves[Packaging]);
    }

    [Fact]
    public async Task RunAsync_SourceFailsOrMissing_AllLines()
    {
        SeedSales((100, 5));
        var failing = new FakeSource { Error = new InvalidOperationException("db down") };
        var (run, leaves, _) = await Run(failing);
        Assert.True(run.Success);
        Assert.Equal(5m, leaves[Packaging]);
        Assert.Equal(1, run.ChannelFallbackCount);
        Assert.Equal("خواندن کانال‌های فروش ناموفق بود؛ همه‌ی ردیف‌های BOM حساب شد", run.ChannelNote);

        var (run2, leaves2, _) = await Run(null);
        Assert.True(run2.Success);
        Assert.Equal(5m, leaves2[Packaging]);
        Assert.Equal(SalesConsumptionCalculationService.ChannelReadFailedNote, run2.ChannelNote);
    }

    [Fact]
    public async Task RunAsync_NoSepidzBranch_DistinctNote_AllLines()
    {
        SeedSales((100, 5));
        var source = new FakeSource();
        source.Sales.SepidzBranchIds.Clear();
        var (run, leaves, _) = await Run(source);
        Assert.True(run.Success);
        Assert.Equal(5m, leaves[Packaging]);
        Assert.Equal((0, 1), (run.ChannelAppliedCount, run.ChannelFallbackCount));
        Assert.Equal("این شعبه به شعبه‌ی سپیدز نگاشت نشده؛ همه‌ی ردیف‌ها حساب شد", run.ChannelNote);
    }

    [Fact]
    public async Task RunAsync_IgnoredOrNoneMapState_WithPfa_NotUsedForSplit()
    {
        // ردیف‌های «نادیده» / «بدون اتصال» حتی با PfaId پر در تفکیک نمی‌آیند → همه‌ی ردیف‌ها
        SeedSales((100, 5));
        var source = new FakeSource()
            .Line(100, BranchDaySaleMapStates.Ignored, 3, 2)
            .Line(100, BranchDaySaleMapStates.None, 2, 2)
            .Line(100, BranchDaySaleMapStates.Unconfirmed, 1, 2);
        var (run, leaves, _) = await Run(source);
        Assert.True(run.Success);
        Assert.Equal((0, 1), (run.ChannelAppliedCount, run.ChannelFallbackCount));
        Assert.Equal(5m, leaves[Packaging]);
    }

    [Fact]
    public void Ui_BomTab_ShowsChannelNote()
    {
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "saleschanges.html"));
        Assert.Contains("result.channelNote", html);
        Assert.Contains("consumptionChannelNote", html);
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
