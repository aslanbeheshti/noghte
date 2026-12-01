using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Facility = NSSemroonBranchApp.Domain.Entities.Facility;

namespace PricingEngineTests;

/// <summary>
/// «انحراف مصرف روزانه» فاز ۱: همه‌ی ردیف‌های جدول ورودی/خروجی پلن (شکستن لایه‌ی ۱، کانال، واحد، بدون اتصال/BOM، ثبت حواله،
/// تکرار، تایم‌اوت، انحراف، بدون شمارش، بستن روز، دسترسی، ادمین) + خواندن سخت‌گیر و پل سپیدز.
/// ERP و سپیدز جعلی؛ هیچ تماس واقعی و هیچ نوشتن واقعی. نام شعب از FacilityIds سراسری → کالکشن غیرموازی.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class ConsumptionVarianceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 21);
    private static readonly DateOnly D = new(2026, 11, 20);
    private const int Fid = 11;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public ConsumptionVarianceTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        Configure();
    }

    public void Dispose()
    {
        Configure();
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static void Configure() => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = 1044,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    // ------------------------------------------------------------------ کاربرها

    private static CurrentUserInfo Clerk(bool flag = true) => new()
    {
        UserId = 7, Username = "clerk", FacilityId = Fid, Role = BranchRoles.Branch,
        ErpUsername = "erp-11", ErpPasswordDecrypted = "p", CanUseConsumptionVariance = flag
    };

    private static CurrentUserInfo Admin() => new()
    {
        UserId = 1, Username = "boss", FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true
    };

    // ------------------------------------------------------------------ ERP جعلی

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });
    private static string Page(params object[] items) => Ok(new { items, totalItems = items.Length });

    private sealed class FakeErp : IErpClient
    {
        public Func<string, string?>? Extra;
        public readonly List<string> Gets = new();
        public readonly List<string> Posts = new();
        public readonly List<string> Bodies = new();
        public readonly List<string> Puts = new();
        public readonly Queue<Func<string>> PostResults = new();
        public readonly Queue<Func<string>> PutResults = new();
        public object[] Receipts = Array.Empty<object>();
        public object[] Issuances = Array.Empty<object>();
        public object[] Opening = Array.Empty<object>();
        public object[] Found = Array.Empty<object>();
        public object[] SalesIssuances = Array.Empty<object>();
        public bool ReceiptsRefused;
        // پیش‌فرض: موجودی فراوان برای همه‌ی کالاهای تست (حواله‌ی مرحله‌ای با موجودی محدود می‌شود؛ تست‌های موجودی آن را عوض می‌کنند)
        public object[] CurrentStock = AmpleStock();
        public bool CurrentStockRefused;

        public Task<string> GetAsync(string path)
        {
            Gets.Add(path);
            var extra = Extra?.Invoke(path);
            if (extra != null) return Task.FromResult(extra);
            return Task.FromResult(Route(path));
        }

        private string Route(string path)
        {
            if (path.StartsWith("boms/", StringComparison.Ordinal))
                return Ok(new { items = new object[] { new { id = 1, productFeatureApplicabilityId = 500, type = 3, version = 1, applyingDate = "2026-01-01T00:00:00" } } });
            if (path.StartsWith("product-feature-applicabilities/500/boms/", StringComparison.Ordinal))
                return Ok(new { items = PastaIngredients(), totalItems = 11 });
            if (path.StartsWith("products?", StringComparison.Ordinal))
                return Page(Enumerable.Range(101, 10).Select(i => (object)new { id = i, type = 1, title = "ماده " + i, unitId = 8 })
                    .Append(new { id = 120, type = 1, title = "ظرف پاستا", unitId = 9 })
                    .Append(new { id = 50, type = 3, title = "پاستا", unitId = 9 }).ToArray());
            if (path.StartsWith("product-feature-applicabilities?", StringComparison.Ordinal))
                return Page(Enumerable.Range(101, 10).Select(i => (object)new { id = 1000 + i, productId = i, title = "ماده " + i, unitId = 8, unitFactor = 1m, unitTitle = "کیلوگرم" })
                    .Append(new { id = 1120, productId = 120, title = "ظرف پاستا", unitId = 9, unitFactor = 1m, unitTitle = "عدد" })
                    .Append(new { id = 500, productId = 50, title = "پاستا", unitId = 9, unitFactor = 1m, unitTitle = "پرس" }).ToArray());
            if (path.StartsWith("inventory-items/qty/product-feature-applicabily?", StringComparison.Ordinal)) return Page(Opening);
            // موجودی فعلی انبار شعبه (ستون «موجودی ERP» پیش‌نمایش)
            if (path.StartsWith("inventory-items?FacilityId=", StringComparison.Ordinal))
                return CurrentStockRefused ? JsonSerializer.Serialize(new { succeeded = false, error = new { message = "boom" } }) : Page(CurrentStock);
            if (path.StartsWith("receipts?", StringComparison.Ordinal))
                return ReceiptsRefused ? JsonSerializer.Serialize(new { succeeded = false, error = new { message = "boom" } }) : Page(Receipts);
            if (path.StartsWith("issuances?", StringComparison.Ordinal) && path.Contains("&Status=2", StringComparison.Ordinal)) return Page(Issuances);
            if (path.StartsWith("issuances?", StringComparison.Ordinal) && path.Contains("&ReferenceNo=", StringComparison.Ordinal)) return Page(Found);
            if (path.StartsWith("issuances?", StringComparison.Ordinal) && path.Contains("&Purpose=9", StringComparison.Ordinal)) return Page(SalesIssuances);
            throw new InvalidOperationException("unexpected GET: " + path);
        }

        public Task<string> PostAsync(string path, object body)
        {
            Posts.Add(path);
            Bodies.Add(JsonSerializer.Serialize(body));
            if (PostResults.Count == 0) throw new InvalidOperationException("unexpected POST: " + path);
            return Task.FromResult(PostResults.Dequeue()());
        }

        public Task<string> PostAsync(string path) => PostAsync(path, new object());

        public Task<string> PutAsync(string path, object body)
        {
            Puts.Add(path);
            if (PutResults.Count == 0) throw new InvalidOperationException("unexpected PUT: " + path);
            return Task.FromResult(PutResults.Dequeue()());
        }

        public Task<string> PutAsync(string path) => PutAsync(path, new object());
    }

    /// <summary>موجودی فراوان (۱۰۰۰) برای همه‌ی PFAهای تست‌ها، به واحد انبار هر کالا.</summary>
    private static object[] AmpleStock()
        => Enumerable.Range(1101, 10).Select(p => Stock(p, 1000m, 8))
            .Concat(new[] { 1120, 1140, 1150, 1160 }.Select(p => Stock(p, 1000m, 9)))
            .Append(Stock(1161, 1000m, 8)).ToArray();

    /// <summary>پکیج فروش پاستا: ۱۰ ردیف غذا روی کانال‌های ۱ تا ۴ (۰٫۱ کیلو) + ظرف روی ۱،۲،۳ (بسته‌بندی).</summary>
    private static object[] PastaIngredients()
        => Enumerable.Range(101, 10).Select(i => (object)new
            {
                id = i, productId = i, qty = 0.1m, unitId = 8, productTitle = "ماده " + i,
                productFeatureApplicabilities = new[] { 1000 + i }, salesChannels = new[] { 1, 2, 3, 4 }, ingredientType = 1
            })
            .Append(new { id = 120, productId = 120, qty = 1m, unitId = 9, productTitle = "ظرف پاستا", productFeatureApplicabilities = new[] { 1120 }, salesChannels = new[] { 1, 2, 3 }, ingredientType = 5 })
            .ToArray();

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _c;
        public readonly List<string> Usernames = new();
        public Factory(IErpClient c) { _c = c; }
        public IErpClient CreateForBranch(string username, string password) { Usernames.Add(username); return _c; }
    }

    private sealed class Resolver : IFacilityErpCredentialResolver
    {
        public readonly List<int> Asked = new();
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId)
        {
            Asked.Add(facilityId);
            return Task.FromResult<CurrentUserInfo?>(new CurrentUserInfo { UserId = 99, FacilityId = facilityId, Role = BranchRoles.Branch, ErpUsername = "branch-erp-" + facilityId, ErpPasswordDecrypted = "p" });
        }
    }

    private sealed class FakeSource : IConsumptionVarianceSource
    {
        public BranchDaySales Sales = new() { FacilityId = Fid, Date = D, SepidzBranchIds = { 2 } };
        public readonly List<(int, DateOnly)> Fetched = new();
        public Dictionary<int, decimal> Prices = new();

        public Task<List<int>> SepidzBranchesOfFacilityAsync(int facilityId, CancellationToken ct = default) => Task.FromResult(Sales.SepidzBranchIds);
        public Task<SepidzFetchResult> FetchDayAsync(int facilityId, DateOnly day, string by, CancellationToken ct = default)
        {
            Fetched.Add((facilityId, day));
            return Task.FromResult(new SepidzFetchResult { From = day, To = day, Days = 1, Rows = 3 });
        }
        public Task<BranchDaySales> GetDaySalesAsync(int facilityId, DateOnly day, CancellationToken ct = default) => Task.FromResult(Sales);
        public Task<Dictionary<int, decimal>> LatestHifoPricesAsync(DateOnly asOf, IReadOnlyCollection<int> pfaIds, CancellationToken ct = default)
            => Task.FromResult(Prices.Where(kv => pfaIds.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    private static FakeSource PastaSold(decimal qty, string method, params int[] channels)
    {
        var s = new FakeSource();
        s.Sales.HasItemSales = s.Sales.HasChannelSales = true;
        s.Sales.ItemSalesQuantity = s.Sales.ChannelSalesQuantity = qty;
        s.Sales.Lines.Add(new BranchDaySaleLine
        {
            ItemNumber = 9001, ItemTitle = "پاستا", SaleMethodTitle = method, Channels = channels.ToList(),
            Quantity = qty, PfaId = 500, MapState = BranchDaySaleMapStates.Confirmed
        });
        return s;
    }

    private ConsumptionVarianceService Svc(BranchDbContext db, FakeErp erp, FakeSource src, Factory? f = null, Resolver? r = null)
        => new(db, f ?? new Factory(erp), r ?? new Resolver(), src, null, () => Today);

    /// <summary>
    /// «کالاهای حذف‌شده از BOM» (پلن bom-excluded-codes): فهرست غیرپیش‌فرضِ ذخیره‌شده در تنظیمات از راه سرویس به پیش‌نمایش می‌رسد
    /// (ردیف کالای ۱۰۵ = PFA 1105 نه در ردیف‌ها و نه در هش؛ بقیه همان).
    /// </summary>
    [Fact]
    public async Task Preview_StoredBomExcludedList_ReachesExplosionThroughSettings()
    {
        using var appConn = new SqliteConnection("DataSource=:memory:");
        appConn.Open();
        var appOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(appConn).Options;
        using (var app = new AppDbContext(appOptions))
        {
            app.Database.EnsureCreated();
            app.AppSettings.Add(new AppSetting { Key = nameof(PricingSettings.BomExcludedCodes), Value = JsonSerializer.Serialize("105"), UpdatedBy = "t" });
            app.SaveChanges();
        }
        using var appDb = new AppDbContext(appOptions);
        var settings = new NSShemroonPricingApp.Application.Services.SettingsService(appDb,
            new NSShemroonPricingApp.Infrastructure.Auth.ErpCredentialProtector(NSShemroonPricingApp.Infrastructure.Auth.ErpCredentialProtector.GenerateNewKey()));

        var src = PastaSold(10, "اسنپ فود", 1);
        using var db = NewDb();
        var plain = await Svc(db, new FakeErp(), src).PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(11, plain.Lines.Count); // پیش‌فرض (۱۰۱۲۰۰۱) روی پاستا اثری ندارد

        var erp = new FakeErp();
        var svc = new ConsumptionVarianceService(db, new Factory(erp), new Resolver(), src, null, () => Today, settings);
        var preview = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(10, preview.Lines.Count);
        Assert.DoesNotContain(preview.Lines, l => l.ItemId == 1105);
        Assert.Equal(ConsumptionVarianceExplosion.Hash(plain.Lines.Where(l => l.ItemId != 1105)), preview.LinesHash);
        Assert.Empty(erp.Posts);
    }

    private static async Task<BranchOrderException> Refused(Func<Task> act)
        => await Assert.ThrowsAsync<BranchOrderException>(act);

    // ------------------------------------------------------------------ شکستن لایه‌ی ۱ (خالص)

    private static ExplosionCatalog PastaCatalog()
    {
        var ings = JsonSerializer.Deserialize<List<ErpIngredient>>(JsonSerializer.Serialize(PastaIngredients()), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var pfas = Enumerable.Range(101, 10).Select(i => new ErpPfa { Id = 1000 + i, ProductId = i, Title = "ماده " + i, UnitId = 8, UnitFactor = 1m, UnitTitle = "کیلوگرم" })
            .Append(new ErpPfa { Id = 1120, ProductId = 120, Title = "ظرف پاستا", UnitId = 9, UnitFactor = 1m, UnitTitle = "عدد" })
            .Append(new ErpPfa { Id = 500, ProductId = 50, Title = "پاستا", UnitId = 9, UnitFactor = 1m })
            .ToDictionary(p => p.Id);
        var products = Enumerable.Range(101, 10).Select(i => new ErpProduct { Id = i, UnitId = 8 })
            .Append(new ErpProduct { Id = 120, UnitId = 9 }).ToDictionary(p => p.Id);
        return new ExplosionCatalog
        {
            Pfas = pfas, Products = products,
            Boms = new() { [500] = new ErpBom { Id = 1, ProductFeatureApplicabilityId = 500, Type = ErpBomTypes.SalesPackageScheduled } },
            Ingredients = new() { [500] = ings }
        };
    }

    private static BranchDaySaleLine Sale(decimal qty, params int[] channels) => new()
    {
        ItemNumber = 9001, ItemTitle = "پاستا", SaleMethodTitle = "x", Channels = channels.ToList(), Quantity = qty, PfaId = 500, MapState = BranchDaySaleMapStates.Confirmed
    };

    [Fact]
    public void Explosion_SnappFood_EveryLineTimesTen_PackagingIncluded()
    {
        var r = ConsumptionVarianceExplosion.Explode(new[] { Sale(10, 1) }, PastaCatalog());
        Assert.Equal(11, r.Lines.Count);
        Assert.All(r.Lines.Where(l => l.ItemId != 1120), l => Assert.Equal(1.0m, l.Qty)); // ۰٫۱ × ۱۰
        Assert.Equal(10m, r.Lines.Single(l => l.ItemId == 1120).Qty);                       // بسته‌بندی × ۱۰
        Assert.Empty(r.Skipped);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Explosion_Subscribers_FoodOnly_NoPackaging()
    {
        var r = ConsumptionVarianceExplosion.Explode(new[] { Sale(4, 4, 5) }, PastaCatalog());
        Assert.Equal(10, r.Lines.Count);
        Assert.DoesNotContain(r.Lines, l => l.ItemId == 1120);
        Assert.All(r.Lines, l => Assert.Equal(0.4m, l.Qty));
    }

    [Fact]
    public void Explosion_NoChannelSale_UsesAllLines_AndOnlyLayerOne()
    {
        var c = PastaCatalog();
        // ماده ۱۰۱ خودش BOM دارد؛ هرگز پایین‌تر شکسته نمی‌شود (Ingredients فقط برای PFA فروخته‌شده خوانده می‌شود)
        c.Boms[1101] = new ErpBom { Id = 9, ProductFeatureApplicabilityId = 1101, Type = 2 };
        c.Ingredients[1101] = new List<ErpIngredient> { new() { ProductId = 999, Qty = 5, UnitId = 8 } };
        var r = ConsumptionVarianceExplosion.Explode(new[] { Sale(2) }, c);
        Assert.Equal(11, r.Lines.Count);
        Assert.Equal(2m, r.Lines.Single(l => l.ItemId == 1120).Qty);
        Assert.Equal(0.2m, r.Lines.Single(l => l.ItemId == 1101).Qty);
    }

    [Fact]
    public void Explosion_GramsLine_ConvertedToKg_MissingRate_WarnsAndExcludes()
    {
        var c = PastaCatalog();
        var ings = c.Ingredients[500];
        ings[0].Qty = 100m; ings[0].UnitId = 7; // ۱۰۰ گرم؛ واحد کالا کیلو (۸)
        ings[1].Qty = 50m; ings[1].UnitId = 6;  // تبدیلی تعریف نشده
        c.Conversions[(7, 8)] = 0.001m;
        c.Conversions[(6, 8)] = null;
        var r = ConsumptionVarianceExplosion.Explode(new[] { Sale(10, 1) }, c);
        Assert.Equal(1.0m, r.Lines.Single(l => l.ItemId == 1101).Qty);
        Assert.Equal("کیلوگرم", r.Lines.Single(l => l.ItemId == 1101).UnitTitle);
        Assert.DoesNotContain(r.Lines, l => l.ItemId == 1102);
        Assert.Contains(r.Warnings, w => w.Contains("تبدیل واحد") && w.Contains("ماده 102"));
        Assert.Contains((7, 8), ConsumptionVarianceExplosion.NeededConversions(new[] { Sale(1) }, c));
    }

    [Fact]
    public void Explosion_UnitFactor_SameMathAsPricingEngine()
    {
        var c = PastaCatalog();
        c.Pfas[1101].UnitFactor = 1000m; // واحد PFA = ۱۰۰۰ برابر واحد کالا
        var r = ConsumptionVarianceExplosion.Explode(new[] { Sale(10, 1) }, c);
        Assert.Equal(0.001m, r.Lines.Single(l => l.ItemId == 1101).Qty); // ۱ ÷ ۱۰۰۰ (UnitBasis)
    }

    [Fact]
    public void Explosion_NoMapOrNoBom_ListedAsSkipped_NotPosted()
    {
        var c = PastaCatalog();
        var sales = new[]
        {
            new BranchDaySaleLine { ItemNumber = 1, ItemTitle = "نوشابه", SaleMethodTitle = "سالن", Quantity = 3, MapState = BranchDaySaleMapStates.Unconfirmed },
            new BranchDaySaleLine { ItemNumber = 2, ItemTitle = "کاتلری", SaleMethodTitle = "سالن", Quantity = 3, MapState = BranchDaySaleMapStates.Ignored },
            new BranchDaySaleLine { ItemNumber = 3, ItemTitle = "سالاد", SaleMethodTitle = "سالن", Quantity = 2, PfaId = 777, MapState = BranchDaySaleMapStates.Confirmed }
        };
        var r = ConsumptionVarianceExplosion.Explode(sales, c);
        Assert.Empty(r.Lines);
        Assert.Equal(3, r.Skipped.Count);
        Assert.Contains(r.Skipped, s => s.ItemTitle == "نوشابه" && s.Reason.Contains("اتصال"));
        Assert.Contains(r.Skipped, s => s.ItemTitle == "کاتلری" && s.Reason.Contains("نادیده"));
        Assert.Contains(r.Skipped, s => s.ItemTitle == "سالاد" && s.Reason.Contains("BOM"));
    }

    [Theory]
    [InlineData(new int[0], new int[] { 1 }, true)]
    [InlineData(new int[] { 1, 2 }, new int[0], true)]
    [InlineData(new int[] { 1, 2, 3 }, new int[] { 4, 5 }, false)]
    [InlineData(new int[] { 1, 2, 3, 4 }, new int[] { 4, 5 }, true)]
    [InlineData(new int[] { -1 }, new int[] { 1 }, false)]
    public void LineApplies_ChannelRule(int[] line, int[] sale, bool expected)
        => Assert.Equal(expected, ConsumptionVarianceExplosion.LineApplies(line.ToList(), sale));

    [Fact]
    public void Hash_IsOrderIndependent_AndQtySensitive()
    {
        var a = new[] { new SalesIssuanceLineDto { ItemId = 1, UnitId = 8, Qty = 1.5m }, new SalesIssuanceLineDto { ItemId = 2, UnitId = 9, Qty = 2m } };
        var b = new[] { a[1], a[0] };
        Assert.Equal(ConsumptionVarianceExplosion.Hash(a), ConsumptionVarianceExplosion.Hash(b));
        Assert.NotEqual(ConsumptionVarianceExplosion.Hash(a), ConsumptionVarianceExplosion.Hash(new[] { a[0] }));
    }

    // ------------------------------------------------------------------ حواله‌ی فروش

    private static Func<string> Json(object o) => () => JsonSerializer.Serialize(o);

    [Fact]
    public async Task Post_OneConfirmedPurpose9Issuance_ThenDuplicateRefused()
    {
        var erp = new FakeErp { Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        var src = PastaSold(10, "اسنپ فود", 1);
        using var db = NewDb();
        var svc = Svc(db, erp, src);

        var preview = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.True(preview.CanPost);
        Assert.Equal(11, preview.Lines.Count);
        Assert.Empty(erp.Posts); // پیش‌نمایش فقط GET

        var res = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = preview.LinesHash });
        Assert.Contains("SI-1", res.Message);
        Assert.Equal(new[] { "issuances" }, erp.Posts);
        using (var body = JsonDocument.Parse(erp.Bodies.Single()))
        {
            var root = body.RootElement;
            Assert.Equal(9, root.GetProperty("purpose").GetInt32());
            Assert.Equal(Fid, root.GetProperty("facilityId").GetInt32());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("destinationFacilityId").ValueKind);
            Assert.Equal("2026-11-20T00:00:00", root.GetProperty("date").GetString());
            var items = root.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(11, items.Count);
            Assert.Contains(items, i => i.GetProperty("productFeatureApplicabilityId").GetInt32() == 1120 && i.GetProperty("qty").GetDecimal() == 10m && i.GetProperty("unitId").GetInt32() == 9);
        }
        Assert.Equal(new[] { "issuances/9001/status/accept" }, erp.Puts);

        using (var check = NewDb())
        {
            var day = check.ConsumptionVarianceDays.Single();
            Assert.Equal(SalesIssuanceStatus.Issued, day.SalesIssuanceStatus);
            Assert.Equal("SI-1", day.SalesIssuanceReferenceNo);
            Assert.Equal(9001, day.SalesIssuanceErpId);
            Assert.Equal(preview.LinesHash, day.SalesLinesHash);
            Assert.Equal(11, ConsumptionVarianceService.ReadLines(day.SalesLinesJson).Count);
        }

        // دوباره: ۴۰۹ بدون هیچ POST تازه
        var dup = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = preview.LinesHash }));
        Assert.Equal(409, dup.StatusCode);
        Assert.Equal("حواله‌ی فروش این روز ثبت شده", dup.Message);
        Assert.Single(erp.Posts);

        // بعد از Issued، پیش‌نمایش همان ردیف‌های ثبت‌شده (قفل) و دریافت دوباره‌ی فروش بسته
        var locked = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.True(locked.Locked);
        Assert.False(locked.CanPost);
        Assert.Equal(409, (await Refused(() => svc.FetchSalesAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }))).StatusCode);
    }

    [Fact]
    public async Task Post_StaleHash_Refused_NoPost()
    {
        var erp = new FakeErp();
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = "old" }));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("stale_view", ex.Code);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Post_Timeout_Unknown_RetryBlocked_UntilChecked()
    {
        var erp = new FakeErp();
        erp.PostResults.Enqueue(() => throw new TaskCanceledException("timeout"));
        var src = PastaSold(10, "اسنپ فود", 1);
        using var db = NewDb();
        var svc = Svc(db, erp, src);
        var hash = (await svc.PreviewAsync(Clerk(), Fid, D)).LinesHash;

        var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash }));
        Assert.Contains("بررسی", ex.Message);
        using (var check = NewDb()) Assert.Equal(SalesIssuanceStatus.Unknown, check.ConsumptionVarianceDays.Single().SalesIssuanceStatus);

        var blocked = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash }));
        Assert.Equal("outcome_unknown", blocked.Code);
        Assert.Single(erp.Posts);

        // بررسی بلافاصله: ERP هنوز چیزی نشان نمی‌دهد → آزادسازی فقط با تأیید صریح؛ با تأیید هم تا ۱۰ دقیقه صبر
        var noConfirm = await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D }));
        Assert.Equal("confirm_release", noConfirm.Code);
        var soon = await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D, ConfirmRelease = true }));
        Assert.Equal("check_later", soon.Code);
        using (var still = NewDb()) Assert.Equal(SalesIssuanceStatus.Unknown, still.ConsumptionVarianceDays.Single().SalesIssuanceStatus);

        // بعد، حواله‌ی فروش (موقت) با توضیحات همین ماژول پیدا شد → Posted؛ حواله‌ی فروش دیگری بدون این توضیحات پذیرفته نمی‌شود
        erp.SalesIssuances = new object[]
        {
            new { id = 9100, referenceNo = "MANUAL-1", status = 1, purpose = 9, description = "دستی", items = Array.Empty<object>() },
            new { id = 9101, referenceNo = "REJ-1", status = 3, purpose = 9, description = ConsumptionVarianceService.SalesIssuanceDescription, items = Array.Empty<object>() },
            new { id = 9002, referenceNo = "SI-2", status = 1, purpose = 9, description = ConsumptionVarianceService.SalesIssuanceDescription, items = PastaIssuanceItems(10) }
        };
        erp.Found = new object[] { new { id = 9002, referenceNo = "SI-2", status = 1 } };
        var found = await svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D });
        Assert.Equal("posted", found.State!.SalesIssuanceStatus);
        Assert.Equal("SI-2", found.State.SalesIssuanceReferenceNo);
        Assert.Empty(found.Warnings); // ردیف‌ها همان ثبت‌شده‌ها

        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        var accepted = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D });
        Assert.Equal("issued", accepted.State!.SalesIssuanceStatus);
        Assert.Single(erp.Posts); // هیچ POST دوم
        Assert.Equal(new[] { "issuances/9002/status/accept" }, erp.Puts);
    }

    /// <summary>ردیف‌های حواله‌ی فروش پاستا (۱۰ پرس اسنپ‌فود) به شکل ردیف سند ERP.</summary>
    private static object[] PastaIssuanceItems(decimal qty)
        => Enumerable.Range(101, 10).Select(i => (object)new { productFeatureApplicabilityId = 1000 + i, qty = 0.1m * qty, unitId = 8 })
            .Append(new { productFeatureApplicabilityId = 1120, qty, unitId = 9 }).ToArray();

    private void SeedDay(SalesIssuanceStatus status, DateTime updatedAt, string? referenceNo = null, string linesJson = "[]")
    {
        using var seed = NewDb();
        seed.ConsumptionVarianceDays.Add(new ConsumptionVarianceDay
        {
            FacilityId = Fid, Date = D, SalesIssuanceStatus = status, SalesIssuanceUpdatedAt = updatedAt, SalesIssuanceReferenceNo = referenceNo, SalesLinesJson = linesJson
        });
        seed.SaveChanges();
    }

    [Fact]
    public async Task Check_UnknownWithNothingInErp_ReleaseNeedsConfirm_AndTenMinuteGrace()
    {
        var erp = new FakeErp();
        SeedDay(SalesIssuanceStatus.Unknown, DateTime.UtcNow.AddMinutes(-11));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        Assert.Equal("confirm_release", (await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D }))).Code);
        using (var still = NewDb()) Assert.Equal(SalesIssuanceStatus.Unknown, still.ConsumptionVarianceDays.Single().SalesIssuanceStatus);

        var r = await svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D, ConfirmRelease = true });
        Assert.Contains("آزاد", r.Message);
        Assert.Equal("none", r.State!.SalesIssuanceStatus);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Check_MultipleFound_409_AdminAdoptsSpecificReference_MismatchStoresErpLines()
    {
        var erp = new FakeErp
        {
            SalesIssuances = new object[]
            {
                new { id = 9201, referenceNo = "SI-A", status = 1, purpose = 9, description = ConsumptionVarianceService.SalesIssuanceDescription, items = PastaIssuanceItems(10) },
                new { id = 9202, referenceNo = "SI-B", status = 2, purpose = 9, description = ConsumptionVarianceService.SalesIssuanceDescription, items = PastaIssuanceItems(7) }
            }
        };
        var stored = JsonSerializer.Serialize(new[] { new SalesIssuanceLineDto { ItemId = 1120, ItemName = "ظرف پاستا", UnitId = 9, Qty = 10 } });
        SeedDay(SalesIssuanceStatus.Unknown, DateTime.UtcNow.AddMinutes(-20), linesJson: stored);
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));

        var multi = await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D }));
        Assert.Equal("multiple_found", multi.Code);
        // کاربر شعبه نمی‌تواند شماره‌ی مشخص را بپذیرد
        Assert.Equal(403, (await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D, AdoptReferenceNo = "SI-B" }))).StatusCode);

        var adopted = await svc.CheckSalesIssuanceAsync(Admin(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D, AdoptReferenceNo = "SI-B" });
        Assert.Equal("issued", adopted.State!.SalesIssuanceStatus); // SI-B تأییدشده
        Assert.Equal("SI-B", adopted.State.SalesIssuanceReferenceNo);
        Assert.Contains(adopted.Warnings, w => w.Contains("برابر نیست"));
        using var check = NewDb();
        // حواله‌ی مرحله‌ای: ردیف‌های واقعی ERP برای همان مرحله (۱) ذخیره می‌شوند؛ «مصرف طبق فروش» روز یخ‌زده می‌ماند
        var stage = check.ConsumptionVarianceIssuances.Single();
        Assert.Equal(1, stage.StageNo);
        Assert.Equal(SalesIssuanceStatus.Issued, stage.Status);
        Assert.Equal(9202, stage.ErpId);
        var lines = ConsumptionVarianceService.ReadLines(stage.LinesJson);
        Assert.Equal(11, lines.Count);                                 // ردیف‌های واقعی ERP
        Assert.Equal(7m, lines.Single(l => l.ItemId == 1120).Qty);
        Assert.Equal(stored, check.ConsumptionVarianceDays.Single().SalesLinesJson);
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
    }

    [Fact]
    public async Task Check_MultipleFound_AdminCanReleaseExplicitly()
    {
        var erp = new FakeErp
        {
            SalesIssuances = new object[]
            {
                new { id = 9201, referenceNo = "SI-A", status = 1, purpose = 9, description = ConsumptionVarianceService.SalesIssuanceDescription },
                new { id = 9202, referenceNo = "SI-B", status = 1, purpose = 9, description = ConsumptionVarianceService.SalesIssuanceDescription }
            }
        };
        SeedDay(SalesIssuanceStatus.Unknown, DateTime.UtcNow.AddMinutes(-20));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        Assert.Equal("multiple_found", (await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D, ConfirmRelease = true }))).Code);
        var r = await svc.CheckSalesIssuanceAsync(Admin(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D, ConfirmRelease = true });
        Assert.Equal("none", r.State!.SalesIssuanceStatus);
    }

    [Fact]
    public async Task Accept_Refused_StaysPosted_RetrySendsPutOnly()
    {
        var erp = new FakeErp { Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(Json(new { succeeded = false, error = new { message = "موجودی کافی نیست" } }));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var hash = (await svc.PreviewAsync(Clerk(), Fid, D)).LinesHash;
        var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash }));
        Assert.Equal("accept_refused", ex.Code);
        Assert.Equal("SI-1", ex.ErpReferenceNo);
        using (var check = NewDb()) Assert.Equal(SalesIssuanceStatus.Posted, check.ConsumptionVarianceDays.Single().SalesIssuanceStatus);

        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        var ok = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D });
        Assert.Equal("issued", ok.State!.SalesIssuanceStatus);
        Assert.Single(erp.Posts);
        Assert.Equal(2, erp.Puts.Count);
    }

    [Fact]
    public async Task Accept_Timeout_Unknown_ThenCheckByReference()
    {
        var erp = new FakeErp { Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(() => throw new TaskCanceledException("timeout"));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var hash = (await svc.PreviewAsync(Clerk(), Fid, D)).LinesHash;
        await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash }));
        using (var check = NewDb())
        {
            var d = check.ConsumptionVarianceDays.Single();
            Assert.Equal(SalesIssuanceStatus.Unknown, d.SalesIssuanceStatus);
            Assert.Equal("SI-1", d.SalesIssuanceReferenceNo);
        }
        // بررسی با شماره‌ی سند: ERP آن را تأیید کرده بود → Issued بدون PUT دوباره
        erp.Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 2 } };
        var r = await svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D });
        Assert.Equal("issued", r.State!.SalesIssuanceStatus);
        Assert.Single(erp.Puts);
    }

    [Fact]
    public async Task Accept_AlreadyAcceptedInErp_IssuedWithoutPut()
    {
        var erp = new FakeErp { Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 2 } } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var hash = (await svc.PreviewAsync(Clerk(), Fid, D)).LinesHash;
        var r = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash });
        Assert.Equal("issued", r.State!.SalesIssuanceStatus);
        Assert.Empty(erp.Puts);
    }

    [Fact]
    public async Task Pending_StaleIsUnknown_FreshIsInProgress()
    {
        SeedDay(SalesIssuanceStatus.Pending, DateTime.UtcNow.AddMinutes(-1));
        using (var db = NewDb())
        {
            var svc = Svc(db, new FakeErp(), PastaSold(10, "اسنپ فود", 1));
            Assert.Equal("in_progress", (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D }))).Code);
            Assert.Equal("in_progress", (await Refused(() => svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D }))).Code);
        }
        using (var age = NewDb())
        {
            var d = age.ConsumptionVarianceDays.Single();
            d.SalesIssuanceUpdatedAt = DateTime.UtcNow.AddMinutes(-20);
            d.UpdatedAt = DateTime.UtcNow.AddMinutes(-20);
            // حواله‌ی مرحله‌ای: روز قدیمی با اولین درخواست مرحله‌ی ۱ گرفت؛ کهنه شدن Pending روی همان مرحله است
            var stage = age.ConsumptionVarianceIssuances.Single();
            Assert.Equal(1, stage.StageNo);
            stage.UpdatedAt = DateTime.UtcNow.AddMinutes(-20);
            age.SaveChanges();
        }
        using (var db = NewDb())
        {
            var svc = Svc(db, new FakeErp(), PastaSold(10, "اسنپ فود", 1));
            Assert.Equal("outcome_unknown", (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D }))).Code);
            Assert.Equal("unknown", (await svc.GetStateAsync(Clerk(), Fid, D)).SalesIssuanceStatus);
        }
    }

    [Fact]
    public async Task Post_Definite4xxRefusal_Is400ErpRefused_WithErpMessage()
    {
        var erp = new FakeErp();
        erp.PostResults.Enqueue(() => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("Bad Request", 400,
            JsonSerializer.Serialize(new { succeeded = false, error = new { message = "انبار قفل است" } })));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var hash = (await svc.PreviewAsync(Clerk(), Fid, D)).LinesHash;
        var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash }));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("erp_refused", ex.Code);
        Assert.Contains("انبار قفل است", ex.Message);
        using var check = NewDb();
        Assert.Equal(SalesIssuanceStatus.None, check.ConsumptionVarianceDays.Single().SalesIssuanceStatus);
    }

    [Fact]
    public async Task Post_ForToday_RequiresConfirmToday()
    {
        var erp = new FakeErp { Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 2 } } };
        var src = PastaSold(10, "اسنپ فود", 1);
        src.Sales.Date = Today;
        using var db = NewDb();
        var svc = Svc(db, erp, src);
        var hash = (await svc.PreviewAsync(Clerk(), Fid, Today)).LinesHash;
        var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = Today, LinesHash = hash }));
        Assert.Equal("confirm_today", ex.Code);
        Assert.Empty(erp.Posts);

        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        var ok = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = Today, LinesHash = hash, ConfirmToday = true });
        Assert.Equal("issued", ok.State!.SalesIssuanceStatus);
    }

    [Fact]
    public async Task CentralWarehouse_Refused400()
    {
        using var db = NewDb();
        var svc = Svc(db, new FakeErp(), PastaSold(10, "اسنپ فود", 1));
        var ex = await Refused(() => svc.ComputeAsync(Admin(), new ConsumptionVarianceDayRequest { FacilityId = 1044, Date = D }));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("central_warehouse", ex.Code);
    }

    [Fact]
    public async Task Post_ErpRefusal_ReleasesDay_ForRetry()
    {
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Json(new { succeeded = false, error = new { message = "موجودی کافی نیست" } }));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var hash = (await svc.PreviewAsync(Clerk(), Fid, D)).LinesHash;
        var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = hash }));
        Assert.Equal("erp_refused", ex.Code);
        using var check = NewDb();
        Assert.Equal(SalesIssuanceStatus.None, check.ConsumptionVarianceDays.Single().SalesIssuanceStatus);
        Assert.Null(check.ConsumptionVarianceDays.Single().SalesLinesJson);
    }

    [Fact]
    public async Task Preview_UnmappedOnly_NothingToPost_AndMissingChannelSalesBlocks()
    {
        var src = new FakeSource();
        src.Sales.HasItemSales = src.Sales.HasChannelSales = true;
        src.Sales.Lines.Add(new BranchDaySaleLine { ItemNumber = 1, ItemTitle = "نوشابه", SaleMethodTitle = "سالن", Quantity = 3, MapState = BranchDaySaleMapStates.None });
        var erp = new FakeErp();
        using var db = NewDb();
        var p = await Svc(db, erp, src).PreviewAsync(Clerk(), Fid, D);
        Assert.False(p.CanPost);
        Assert.Single(p.Skipped);
        Assert.Empty(erp.Gets); // هیچ PFA فروخته‌شده‌ی متصل → بدون خواندن BOM

        src.Sales.HasChannelSales = false;
        var blocked = await Svc(db, erp, src).PreviewAsync(Clerk(), Fid, D);
        Assert.False(blocked.CanPost);
        Assert.Contains("کانال", blocked.BlockReason);
    }

    // ------------------------------------------------------------------ محاسبه‌ی انحراف

    private void SeedIssuedDay(decimal salesQty)
    {
        using var db = NewDb();
        db.ConsumptionVarianceDays.Add(new ConsumptionVarianceDay
        {
            FacilityId = Fid, Date = D, SalesIssuanceStatus = SalesIssuanceStatus.Issued, SalesIssuanceErpId = 9001, SalesIssuanceReferenceNo = "SI-1",
            SalesLinesJson = JsonSerializer.Serialize(new[] { new SalesIssuanceLineDto { ItemId = 1101, ItemName = "ماده 101", UnitId = 8, UnitTitle = "کیلوگرم", Qty = salesQty } })
        });
        db.SaveChanges();
    }

    private static FakeErp VarianceErp() => new()
    {
        Opening = new object[] { new { productFeatureApplicabilityId = 1101, productTitle = "ماده 101", unitTitle = "کیلوگرم", onHandQty = 10m } },
        Receipts = new object[] { new { id = 1, status = 2, referenceNo = "R-1", items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 5m, unitId = 8 } } } },
        Issuances = new object[]
        {
            new { id = 7000, status = 2, referenceNo = "W-1", purpose = 2, purposeTitle = "ضایعات", items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 2m, unitId = 8 } } },
            // حواله‌ی فروش همین ماژول: در «حواله‌های خروج» نمی‌آید
            new { id = 9001, status = 2, referenceNo = "SI-1", purpose = 9, purposeTitle = "فروش", items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 8m, unitId = 8 } } },
            // پیش‌نویس (status 1) شمرده نمی‌شود حتی اگر ERP فیلتر را نادیده بگیرد
            new { id = 7001, status = 1, referenceNo = "W-2", purpose = 2, items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 100m, unitId = 8 } } }
        },
        // مبنای انحراف (۲۰۲۶-۱۱-۲۳): موجودی زنده‌ی ERP انبار شعبه = ۴ ⇒ انحراف = ۴ − ۵ = −۱
        CurrentStock = new[] { Stock(1101, 4m, 8) }
    };

    [Fact]
    public async Task Compute_Variance_MatchesFormula_SavesSnapshot()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, ItemName = "ماده 101", UnitId = 8, CountedQty = 4, IsConfirmed = true });
            db.SaveChanges();
        }
        var src = PastaSold(10, "اسنپ فود", 1);
        src.Prices[1101] = 1000m;
        var erp = VarianceErp();
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, src).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });

        var line = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal(10m, line.OpeningQty);
        Assert.Equal(5m, line.ReceiptsQty);
        Assert.Equal(2m, line.IssuancesQty);
        Assert.Equal(8m, line.SalesQty);
        Assert.Equal(5m, line.ComputedClosingQty);
        Assert.Equal(4m, line.ErpClosingQty);
        Assert.Equal(4m, line.CountedQty);
        Assert.Equal(-1m, line.VarianceQty);
        Assert.Equal(1000m, line.UnitPrice);
        Assert.Equal(-1000m, line.VarianceAmount);
        Assert.Equal(2m, line.IssuancesByPurpose["ضایعات"]);
        Assert.True(r.State.CountedExists);
        Assert.NotNull(r.State.ErpStockReadAt);
        Assert.Equal(-1000m, r.State.TotalVarianceAmount);
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
        Assert.All(erp.Gets.Where(g => g.StartsWith("receipts?") || g.Contains("&Status=2")), g => Assert.Contains("&Status=2", g));
        // موجودی زنده با همان خواننده‌ی ستون موجودی پیش‌نمایش (BranchInventoryReader) خوانده شد
        Assert.Contains(erp.Gets, g => g.StartsWith("inventory-items?FacilityId=" + Fid, StringComparison.Ordinal));

        using var check = NewDb();
        var stored = check.ConsumptionVarianceLines.Single();
        Assert.Equal((4m, -1m), (stored.ErpClosingQty, stored.VarianceQty));
        Assert.NotNull(check.ConsumptionVarianceDays.Single().ComputedAt);
        Assert.NotNull(check.ConsumptionVarianceDays.Single().ErpStockReadAt);
    }

    /// <summary>ماتریس «بدون شمارش»: انحراف از موجودی ERP حساب می‌شود، ستون شمارش خالی؛ بستن روز مجاز.</summary>
    [Fact]
    public async Task Compute_NoCount_VarianceFromErp_ThenCloseAllowed()
    {
        SeedIssuedDay(8);
        using var ctx = NewDb();
        var svc = Svc(ctx, VarianceErp(), PastaSold(10, "اسنپ فود", 1));
        var r = await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.False(r.State!.CountedExists);
        var line = r.State.Lines.Single(l => l.ItemId == 1101);
        Assert.Null(line.CountedQty);
        Assert.Equal((4m, -1m), (line.ErpClosingQty, line.VarianceQty));
        Assert.DoesNotContain(r.Warnings, w => w.Contains("انحراف محاسبه نشد"));

        var closed = await svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("closed", closed.State!.DayStatus);
        Assert.Contains("بدون شمارش", closed.Message);

        var again = await Refused(() => svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
        Assert.Equal(409, again.StatusCode);
        Assert.Equal("day_closed", again.Code);
    }

    /// <summary>ماتریس «با شمارش»: شمارش ۴٫۵ تأییدشده فقط نمایشی؛ انحراف همچنان ERP − محاسبه.</summary>
    [Fact]
    public async Task Compute_WithCount_VarianceStillErpBased_CountDisplayed()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, CountedQty = 4.5m, IsConfirmed = true });
            db.SaveChanges();
        }
        using var ctx = NewDb();
        var r = await Svc(ctx, VarianceErp(), PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var line = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal(4.5m, line.CountedQty);
        Assert.Equal((5m, 4m, -1m), (line.ComputedClosingQty!.Value, line.ErpClosingQty!.Value, line.VarianceQty!.Value));
        Assert.True(r.State.CountedExists);
    }

    /// <summary>ماتریس «بدون ردیف موجودی»: کالا در موجودی ERP نیست ⇒ موجودی ERP = ۰.</summary>
    [Fact]
    public async Task Compute_ItemAbsentFromErpInventory_ErpStockZero()
    {
        SeedIssuedDay(8);
        var erp = VarianceErp();
        erp.CurrentStock = new[] { Stock(1102, 9m, 8) };
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var line = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal((0m, -5m), (line.ErpClosingQty!.Value, line.VarianceQty!.Value));
        Assert.DoesNotContain(r.State.Lines, l => l.ItemId == 1102); // موجودی ERP کالای بی‌حرکت را به snapshot اضافه نمی‌کند
    }

    /// <summary>ماتریس «خواندن موجودی ناموفق»: رد ERP (فهرست ناقص) یا خطای شبکه ⇒ ۵۰۲ و هیچ ذخیره‌ای.</summary>
    [Fact]
    public async Task Compute_StockReadFailsOrIncomplete_502_SavesNothing()
    {
        SeedIssuedDay(8);
        var refused = VarianceErp();
        refused.CurrentStockRefused = true;
        var down = VarianceErp();
        down.Extra = path => path.StartsWith("inventory-items?FacilityId=", StringComparison.Ordinal) ? throw new HttpRequestException("down") : null;
        foreach (var erp in new[] { refused, down })
        {
            using var ctx = NewDb();
            var ex = await Refused(() => Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
            Assert.Equal((502, "stock_unavailable"), (ex.StatusCode, ex.Code));
            Assert.StartsWith(ConsumptionVarianceService.ErpStockFailedMessage, ex.Message);
            Assert.Empty(erp.Posts);
            Assert.Empty(erp.Puts);
            using var check = NewDb();
            Assert.Empty(check.ConsumptionVarianceLines);
            var day = check.ConsumptionVarianceDays.Single();
            Assert.Null(day.ComputedAt);
            Assert.Null(day.ErpStockReadAt);
        }
    }

    /// <summary>ماتریس «روز بستن»: شمارش بعد از محاسبه تأیید شد ⇒ بستن روز مجاز (دیگر قید شمارش نیست).</summary>
    [Fact]
    public async Task Close_CountConfirmedAfterCompute_Allowed()
    {
        SeedIssuedDay(8);
        using var ctx = NewDb();
        var svc = Svc(ctx, VarianceErp(), PastaSold(10, "اسنپ فود", 1));
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, CountedQty = 4, IsConfirmed = true });
            db.SaveChanges();
        }
        var closed = await svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("closed", closed.State!.DayStatus);
        // snapshot همان لحظه‌ی محاسبه ماند (شمارش بعدی در آن نیست)
        Assert.Null(closed.State.Lines.Single(l => l.ItemId == 1101).CountedQty);
    }

    /// <summary>ماتریس «snapshot قدیمی»: محاسبه‌ی پیش از تغییر مبنا همان‌طور ذخیره‌شده نمایش داده می‌شود تا محاسبه‌ی دوباره.</summary>
    [Fact]
    public async Task OldSnapshot_ShownAsStored_UntilRecompute()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            var day = db.ConsumptionVarianceDays.Single();
            day.ComputedAt = DateTime.UtcNow.AddDays(-1);
            day.CountedExists = true;
            db.ConsumptionVarianceLines.Add(new ConsumptionVarianceLine
            {
                ConsumptionVarianceDayId = day.Id, ItemId = 1101, ItemName = "ماده 101", UnitId = 8, OpeningQty = 10, ReceiptsQty = 5, IssuancesQty = 2, SalesQty = 8,
                ComputedClosingQty = 5, CountedQty = 7, VarianceQty = 2, UnitPrice = 1000, VarianceAmount = 2000
            });
            db.SaveChanges();
        }
        using var ctx = NewDb();
        var svc = Svc(ctx, VarianceErp(), PastaSold(10, "اسنپ فود", 1));
        var st = await svc.GetStateAsync(Clerk(), Fid, D);
        Assert.Null(st.ErpStockReadAt);
        var old = st.Lines.Single();
        Assert.Equal((7m, 2m, 2000m), (old.CountedQty!.Value, old.VarianceQty!.Value, old.VarianceAmount!.Value));
        Assert.Null(old.ErpClosingQty);

        var r = await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.NotNull(r.State!.ErpStockReadAt);
        Assert.Equal((4m, -1m), (r.State.Lines.Single().ErpClosingQty!.Value, r.State.Lines.Single().VarianceQty!.Value));
    }

    /// <summary>اکسل انحراف هم‌ترتیب صفحه: پایان روز، موجودی ERP، انحراف، فی، مبلغ، شمارش‌شده (اختیاری).</summary>
    [Fact]
    public async Task VarianceExcel_ErpColumnsInPageOrder()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, CountedQty = 4.5m, IsConfirmed = true });
            db.SaveChanges();
        }
        var src = PastaSold(10, "اسنپ فود", 1);
        src.Prices[1101] = 1000m;
        using var ctx = NewDb();
        var svc = Svc(ctx, VarianceErp(), src);
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var (content, _) = await svc.ExportExcelAsync(Clerk(), Fid, D);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(content));
        var sheet = wb.Worksheet(1);
        var head = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "کالا");
        Assert.Equal(new[] { "موجودی پایان روز (محاسبه)", "موجودی ERP (لحظه‌ی محاسبه)", "انحراف از مصرف", "فی واحد", "مبلغ انحراف", "شمارش‌شده (اختیاری)" },
            Enumerable.Range(8, 6).Select(c => head.Cell(c).GetString()).ToArray());
        var row = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "ماده 101");
        Assert.Equal((5m, 4m, -1m, -1000m, 4.5m),
            (row.Cell(8).GetValue<decimal>(), row.Cell(9).GetValue<decimal>(), row.Cell(10).GetValue<decimal>(), row.Cell(12).GetValue<decimal>(), row.Cell(13).GetValue<decimal>()));
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "موجودی ERP (لحظه‌ی محاسبه)" && c.Address.ColumnNumber == 1);
    }

    [Fact]
    public async Task Compute_SalesNotIssued_Refused()
    {
        using var ctx = NewDb();
        var erp = new FakeErp();
        var ex = await Refused(() => Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
        Assert.Equal("sales_not_issued", ex.Code);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Compute_IncompleteErpList_SavesNothing()
    {
        SeedIssuedDay(8);
        var erp = VarianceErp();
        erp.ReceiptsRefused = true;
        using var ctx = NewDb();
        await Assert.ThrowsAsync<ErpIncompleteListException>(() => Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
        using var check = NewDb();
        Assert.Empty(check.ConsumptionVarianceLines);
        Assert.Null(check.ConsumptionVarianceDays.Single().ComputedAt);
    }

    [Fact]
    public async Task Compute_UnitPrice_TimesUnitFactor()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, CountedQty = 4, IsConfirmed = true });
            db.SaveChanges();
        }
        var erp = VarianceErp();
        // PFA ۱۱۰۱ با unitFactor ۱۰۰۰ (HIFO به ازای واحد پایه‌ی کالا)
        erp.Extra = p => p.StartsWith("product-feature-applicabilities?", StringComparison.Ordinal)
            ? Page(new { id = 1101, productId = 101, title = "ماده 101", unitId = 8, unitFactor = 1000m, unitTitle = "کیسه" })
            : null;
        var src = PastaSold(10, "اسنپ فود", 1);
        src.Prices[1101] = 2m;
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, src).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var line = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal(2000m, line.UnitPrice);
        Assert.Equal(-2000m, line.VarianceAmount);
    }

    [Fact]
    public async Task Compute_NonStockUnitLine_ConvertedOrLeftNull()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, CountedQty = 4, IsConfirmed = true });
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1102, CountedQty = 1, IsConfirmed = true });
            db.SaveChanges();
        }
        var erp = VarianceErp();
        // رسید ۵۰۰۰ گرم (واحد ۷) برای ۱۱۰۱ (واحد انبار کیلو) و ۳ «بسته» (واحد ۶، بدون تبدیل) برای ۱۱۰۲
        erp.Receipts = new object[] { new { id = 1, status = 2, items = new object[]
        {
            new { productFeatureApplicabilityId = 1101, qty = 5000m, unitId = 7 },
            new { productFeatureApplicabilityId = 1102, qty = 3m, unitId = 6 }
        } } };
        erp.Extra = p => p == "unit-of-measures/7/conversions/8" ? Ok(new { rate = 0.001m })
            : p.StartsWith("unit-of-measures/", StringComparison.Ordinal) ? Ok(new { }) : null;
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var a = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal(5m, a.ReceiptsQty);
        Assert.Equal(-1m, a.VarianceQty);
        var b = r.State.Lines.Single(l => l.ItemId == 1102);
        Assert.True(b.HasUnconvertedUnits);
        Assert.Null(b.ComputedClosingQty);
        Assert.Null(b.VarianceQty);
        Assert.Equal(0m, b.ErpClosingQty); // موجودی ERP خوانده شد (بدون ردیف = ۰) ولی پایان روز نامعلوم ⇒ انحراف خالی
        Assert.Contains(r.Warnings, w => w.Contains("ضریب تبدیل"));
    }

    /// <summary>ماتریس «واحد بی‌تبدیل» در خود موجودی ERP: ردیف موجودی با واحد دیگر و بدون ضریب ⇒ موجودی ERP و انحراف خالی؛ با ضریب ⇒ تبدیل مثل پیش‌نمایش.</summary>
    [Fact]
    public async Task Compute_ErpStockInOtherUnit_ConvertedOrLeftEmpty()
    {
        SeedIssuedDay(8);
        var erp = VarianceErp();
        erp.CurrentStock = new[] { Stock(1101, 4000m, 7) };
        erp.Extra = p => p == "unit-of-measures/7/conversions/8" ? Ok(new { rate = 0.001m })
            : p.StartsWith("unit-of-measures/", StringComparison.Ordinal) ? Ok(new { }) : null;
        using (var ctx = NewDb())
        {
            var r = await Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
            Assert.Equal((4m, -1m), (r.State!.Lines.Single().ErpClosingQty!.Value, r.State.Lines.Single().VarianceQty!.Value));
        }

        erp.CurrentStock = new[] { Stock(1101, 4m, 77) };
        using (var ctx = NewDb())
        {
            var r = await Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
            var line = r.State!.Lines.Single();
            Assert.Equal(5m, line.ComputedClosingQty);
            Assert.Null(line.ErpClosingQty);
            Assert.Null(line.VarianceQty);
            Assert.Null(line.VarianceAmount);
            Assert.Contains(r.Warnings, w => w.StartsWith("موجودی ERP این کالاها", StringComparison.Ordinal) && w.Contains("ماده 101"));
        }
    }

    [Fact]
    public async Task Compute_NonNumberIdsAndStatuses_DoNotCrash()
    {
        SeedIssuedDay(8);
        var erp = VarianceErp();
        erp.Issuances = new object[]
        {
            new { id = "abc", status = "2", purpose = "x", items = new object[] { new { productFeatureApplicabilityId = "1101", qty = "2", unitId = (int?)null } } },
            new { id = (int?)null, status = 2, purpose = 2, items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 1m, unitId = "8" } } }
        };
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal(1m, r.State!.Lines.Single(l => l.ItemId == 1101).IssuancesQty); // ردیف با شناسه‌ی رشته‌ای کالا کنار رفت، بدون ۵۰۰
    }

    [Fact]
    public async Task Compute_DocumentsOfOtherDays_Ignored_AndWindowEndsNextMidnight()
    {
        SeedIssuedDay(8);
        var erp = VarianceErp();
        erp.Receipts = new object[]
        {
            new { id = 1, status = 2, occuredOn = "2026-11-20T23:59:59.900", items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 5m, unitId = 8 } } },
            new { id = 2, status = 2, occuredOn = "2026-11-21T00:00:00", items = new object[] { new { productFeatureApplicabilityId = 1101, qty = 100m, unitId = 8 } } }
        };
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal(5m, r.State!.Lines.Single(l => l.ItemId == 1101).ReceiptsQty);
        Assert.Contains(erp.Gets, g => g.StartsWith("receipts?") && g.Contains("OccuredOnThru=2026-11-21T00:00:00"));
    }

    /// <summary>SaveChanges را با نقض یکتایی می‌شکند (شبیه دو محاسبه‌ی هم‌زمان روی یک روز).</summary>
    private sealed class UniqueViolationHook : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<ConsumptionVarianceLine>().Any(e => e.State == EntityState.Added))
                throw new DbUpdateException("save failed (test)", new Exception("UNIQUE constraint failed: ConsumptionVarianceLines.ConsumptionVarianceDayId, ConsumptionVarianceLines.ItemId"));
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Compute_Concurrent_UniqueViolation_Is409InProgress_NothingSaved()
    {
        SeedIssuedDay(8);
        using var ctx = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).AddInterceptors(new UniqueViolationHook()).Options);
        var ex = await Refused(() => Svc(ctx, VarianceErp(), PastaSold(10, "اسنپ فود", 1)).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("in_progress", ex.Code);
        using var check = NewDb();
        Assert.Null(check.ConsumptionVarianceDays.Single().ComputedAt);
    }

    [Fact]
    public async Task Close_AfterCountEdit_NoRecomputeNeeded_AdminReopen()
    {
        SeedIssuedDay(8);
        using (var db = NewDb())
        {
            db.InventoryCountEntries.Add(new InventoryCountEntry { FacilityId = Fid, WorkingDate = D, ItemId = 1101, CountedQty = 4, IsConfirmed = true });
            db.SaveChanges();
        }
        using var ctx = NewDb();
        var svc = Svc(ctx, VarianceErp(), PastaSold(10, "اسنپ فود", 1));
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        using (var db = NewDb())
        {
            var c = db.InventoryCountEntries.Single();
            c.CountedQty = 5;
            c.UpdatedAt = DateTime.UtcNow.AddSeconds(5); // ویرایش شمارش بعد از محاسبه
            db.SaveChanges();
        }
        // مبنای ERP (۲۰۲۶-۱۱-۲۳): ویرایش شمارش بعد از محاسبه دیگر محاسبه‌ی دوباره نمی‌خواهد
        var closed = await svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("closed", closed.State!.DayStatus);
        Assert.Equal("clerk", closed.State.ClosedBy);

        Assert.Equal(403, (await Refused(() => svc.ReopenDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }))).StatusCode);
        var reopened = await svc.ReopenDayAsync(Admin(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("open", reopened.State!.DayStatus);
        Assert.Equal("boss", reopened.State.ReopenedBy);
        Assert.Equal("issued", reopened.State.SalesIssuanceStatus); // حواله دست نخورد
    }

    [Fact]
    public void Explosion_NegativeSales_Warned_NetNonPositiveDropped()
    {
        var r = ConsumptionVarianceExplosion.Explode(new[] { Sale(10, 1), Sale(-12, 1) }, PastaCatalog());
        Assert.Empty(r.Lines);
        Assert.Contains(r.Warnings, w => w.Contains("فروش منفی"));
        Assert.Contains(r.Warnings, w => w.Contains("صفر یا منفی") && w.Contains("ظرف پاستا"));
    }

    // ------------------------------------------------------------------ دسترسی و ادمین

    [Fact]
    public async Task Access_BranchUserWithSwitchOff_403()
    {
        using var ctx = NewDb();
        var svc = Svc(ctx, new FakeErp(), PastaSold(10, "اسنپ فود", 1));
        var ex = await Refused(() => svc.GetStateAsync(Clerk(flag: false), Fid, D));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("no_access", ex.Code);
        Assert.Equal(403, (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(flag: false), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D }))).StatusCode);
        // نشست «ورود به‌جای کاربر» همیشه مجاز
        var imp = Clerk(flag: false);
        imp.ImpersonatorUserId = 1;
        Assert.Equal(Fid, (await svc.GetStateAsync(imp, Fid, D)).FacilityId);
    }

    [Theory]
    [InlineData(BranchRoles.Branch, false, false, false)]
    [InlineData(BranchRoles.Branch, false, true, true)]
    [InlineData(BranchRoles.Branch, true, false, true)]
    [InlineData(BranchRoles.SuperAdmin, false, false, true)]
    public void MayUseConsumptionVariance_Rule(string role, bool impersonated, bool flag, bool expected)
        => Assert.Equal(expected, BranchRoles.MayUseConsumptionVariance(role, impersonated, flag));

    [Fact]
    public async Task Admin_PicksBranch_RunsAllSteps_WithFacilityCredentials()
    {
        var erp = new FakeErp { Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        var factory = new Factory(erp);
        var resolver = new Resolver();
        var src = PastaSold(10, "اسنپ فود", 1);
        using var ctx = NewDb();
        var svc = Svc(ctx, erp, src, factory, resolver);

        var none = await svc.GetStateAsync(Admin(), 0, D);
        Assert.True(none.NeedsFacility);
        Assert.Contains(none.Facilities, f => f.Id == 44);
        Assert.DoesNotContain(none.Facilities, f => f.Id == 1044);

        await svc.FetchSalesAsync(Admin(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal(new[] { (Fid, D) }, src.Fetched);
        var p = await svc.PreviewAsync(Admin(), Fid, D);
        await svc.PostSalesIssuanceAsync(Admin(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash });
        Assert.Contains(Fid, resolver.Asked);
        Assert.All(factory.Usernames, u => Assert.Equal("branch-erp-11", u));
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task FutureDate_And_MissingDate_Refused()
    {
        using var ctx = NewDb();
        var svc = Svc(ctx, new FakeErp(), PastaSold(1, "x"));
        Assert.Equal("future_date", (await Refused(() => svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = Today.AddDays(1) }))).Code);
        Assert.Equal("date_missing", (await Refused(() => svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid }))).Code);
    }

    [Fact]
    public void BranchProfile_FlagDefaultsOff()
    {
        using (var db = NewDb())
        {
            db.BranchProfiles.Add(new BranchProfile { AppUserId = 501, FacilityId = Fid, ErpPasswordEncrypted = "x" });
            db.SaveChanges();
        }
        using var check = NewDb();
        Assert.False(check.BranchProfiles.Single(p => p.AppUserId == 501).CanUseConsumptionVariance);
    }

    // ------------------------------------------------------------------ پل سپیدز (پنل مرکزی)

    private sealed class FakeItemSales : ISepidzItemSalesService
    {
        public readonly List<(DateOnly, List<int>)> Asked = new();
        public Task<SepidzFetchResult> FetchBranchesDayAsync(DateOnly day, IReadOnlyCollection<int> sepidzBranchIds, string by, CancellationToken ct)
        {
            Asked.Add((day, sepidzBranchIds.ToList()));
            return Task.FromResult(new SepidzFetchResult { From = day, To = day, Days = 1 });
        }
        public Task<SepidzFetchResult> FetchRangeAsync(DateOnly from, DateOnly to, string by, IProgress<SepidzFetchProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> UpsertDayAsync(DateOnly day, IReadOnlyDictionary<int, List<SepidzItemSaleRow>> byBranch, string by, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> UpsertChannelDayAsync(DateOnly day, IReadOnlyDictionary<int, SepidzChannelAggregation.Result> byBranch, string by, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<SepidzItemMapRow>> GetMapsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveMapsAsync(IReadOnlyList<SepidzItemMapUpdate> updates, string by, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<HifoLinkCandidate>> CandidatesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<DateOnly>> MissingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<DateOnly>> ChannelMissingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Source_MapsFacilityToSepidzBranches_ChannelsAndConfirmedMaps()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        var tajrish = new Branch { Title = "تجریش", ErpFacilityId = Fid };
        var other = new Branch { Title = "نیاوران", ErpFacilityId = 44 };
        db.Branches.AddRange(tajrish, other);
        db.SaveChanges();
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, BranchId = tajrish.Id },
            new SepidzBranchMap { SepidzBranchId = 3, BranchId = tajrish.Id, Ignored = true },
            new SepidzBranchMap { SepidzBranchId = 4, BranchId = other.Id });
        db.SepidzItemMaps.AddRange(
            new SepidzItemMap { ItemNumber = 9001, ItemTitle = "پاستا", PfaId = 500, Confirmed = true },
            new SepidzItemMap { ItemNumber = 9002, ItemTitle = "سالاد", PfaId = 501, Confirmed = false },
            new SepidzItemMap { ItemNumber = 9003, ItemTitle = "کاتلری", Ignored = true });
        db.SepidzItemSales.Add(new SepidzItemSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9001, Quantity = 14 });
        db.SepidzItemChannelSales.AddRange(
            new SepidzItemChannelSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9001, ItemTitle = "پاستا", SaleMethodTitle = "اسنپ فود", Quantity = 10 },
            new SepidzItemChannelSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9001, ItemTitle = "پاستا", SaleMethodTitle = "مشترکین", Quantity = 4 },
            new SepidzItemChannelSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9002, ItemTitle = "سالاد", SaleMethodTitle = SepidzItemChannelSale.UnknownMethod, Quantity = 1 },
            new SepidzItemChannelSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9003, ItemTitle = "کاتلری", SaleMethodTitle = "سالن", Quantity = 2 },
            new SepidzItemChannelSale { SaleDate = D, SepidzBranchId = 4, ItemNumber = 9001, ItemTitle = "پاستا", SaleMethodTitle = "سالن", Quantity = 99 });
        db.SaveChanges();

        var items = new FakeItemSales();
        var src = new ConsumptionVarianceSource(db, items, new SepidzChannelSalesService(db));
        Assert.Equal(new List<int> { 2 }, await src.SepidzBranchesOfFacilityAsync(Fid));

        var sales = await src.GetDaySalesAsync(Fid, D);
        Assert.True(sales.HasItemSales);
        Assert.True(sales.HasChannelSales);
        Assert.Equal(17m, sales.ChannelSalesQuantity); // نیاوران (شعبه‌ی سپیدز ۴) نمی‌آید
        var snapp = sales.Lines.Single(l => l.ItemNumber == 9001 && l.SaleMethodTitle == "اسنپ فود");
        Assert.Equal(new List<int> { 1 }, snapp.Channels);
        Assert.Equal(500, snapp.PfaId);
        Assert.Equal(new List<int> { 4, 5 }, sales.Lines.Single(l => l.SaleMethodTitle == "مشترکین").Channels);
        var salad = sales.Lines.Single(l => l.ItemNumber == 9002);
        Assert.Empty(salad.Channels);           // «نامشخص» = بدون کانال
        Assert.Null(salad.PfaId);
        Assert.Equal(BranchDaySaleMapStates.Unconfirmed, salad.MapState);
        Assert.Equal(BranchDaySaleMapStates.Ignored, sales.Lines.Single(l => l.ItemNumber == 9003).MapState);

        await src.FetchDayAsync(Fid, D, "clerk");
        Assert.Equal(new List<int> { 2 }, items.Asked.Single().Item2);
        await Assert.ThrowsAsync<SepidzException>(() => src.FetchDayAsync(1044, D, "clerk"));

        db.HifoRuns.Add(new HifoRun { RunDate = D.AddDays(-3), Items = { new HifoRunItem { PfaId = 1101, HifoPrice = 1200m }, new HifoRunItem { PfaId = 1102, HifoPrice = null } } });
        db.HifoRuns.Add(new HifoRun { RunDate = D.AddDays(5), Items = { new HifoRunItem { PfaId = 1101, HifoPrice = 9999m } } });
        db.SaveChanges();
        var prices = await src.LatestHifoPricesAsync(D, new[] { 1101, 1102 });
        Assert.Equal(1200m, prices[1101]);  // آخرین اجرا تا همان روز، نه اجرای بعدی
        Assert.False(prices.ContainsKey(1102));
    }

    // ------------------------------------------------------------------ موجودی ERP و اختلاف در پیش‌نمایش (پلن variance-issuance-stock)

    private static object Stock(int pfa, decimal qty, int unitId) => new { productFeatureApplicabilityId = pfa, onHandQty = qty, unitId, productTitle = "x" };

    /// <summary>
    /// پاستا ۱۰ عدد: ۱۰ ماده‌ی ۱ کیلویی (۱۱۰۱..۱۱۱۰) + ظرف ۱۰ عدد (۱۱۲۰). کافی: ۱۱۰۱ با ۲٫۵ کیلو → +۱٫۵؛ کسری: ظرف ۴ عدد → −۶؛
    /// بدون ردیف موجودی: ۱۱۰۳ → ۰ و −۱؛ بقیه ۵ کیلو. خلاصه = ۲ کسری.
    /// </summary>
    private static FakeErp StockErp() => new()
    {
        CurrentStock = new[] { Stock(1101, 2.5m, 8), Stock(1120, 4m, 9) }
            .Concat(Enumerable.Range(1102, 9).Where(p => p != 1103).Select(p => Stock(p, 5m, 8))).ToArray()
    };

    [Fact]
    public async Task PreviewStock_Enough_Shortage_NotStocked_DiffAndShortageCount()
    {
        var erp = StockErp();
        using var db = NewDb();
        var p = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);

        Assert.True(p.StockAvailable);
        Assert.NotNull(p.StockReadAt);
        Assert.Null(p.StockWarning);
        Assert.Equal(ConsumptionVarianceService.ErpStockLabel, p.StockLabel);

        var enough = p.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal(1m, enough.Qty);
        Assert.Equal(2.5m, enough.ErpStockQty);
        Assert.Equal(1.5m, enough.StockDiff);

        var shortage = p.Lines.Single(l => l.ItemId == 1120);
        Assert.Equal(4m, shortage.ErpStockQty);
        Assert.Equal(-6m, shortage.StockDiff);

        var notStocked = p.Lines.Single(l => l.ItemId == 1103);
        Assert.Equal(0m, notStocked.ErpStockQty);
        Assert.Equal(-1m, notStocked.StockDiff);

        Assert.Equal(2, p.ShortageCount);
        Assert.True(p.CanPost); // کسری ثبت را نمی‌بندد
        Assert.Contains(erp.Gets, g => g.StartsWith("inventory-items?FacilityId=11", StringComparison.Ordinal));
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);

        // پاسخ API: فیلدها با نام camelCase
        var json = JsonSerializer.Serialize(p, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"erpStockQty\":4", json);
        Assert.Contains("\"stockDiff\":-6", json);
        Assert.Contains("\"shortageCount\":2", json);
    }

    [Fact]
    public async Task PreviewStock_OnlyOneShortage_SummaryCountsOne()
    {
        var erp = new FakeErp
        {
            CurrentStock = Enumerable.Range(1101, 10).Select(p => Stock(p, 3m, 8)).Append(Stock(1120, 6m, 9)).ToArray()
        };
        using var db = NewDb();
        var p = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(1, p.ShortageCount);
        Assert.Equal(-4m, p.Lines.Single(l => l.ItemId == 1120).StockDiff);
    }

    [Fact]
    public async Task PreviewStock_OtherUnit_ConvertedToLineUnit_OrLeftEmpty()
    {
        var erp = StockErp();
        erp.CurrentStock[0] = Stock(1101, 4m, 77);  // واحد دیگر با ضریب ۰٫۵ → ۲ کیلو
        erp.CurrentStock[1] = Stock(1120, 4m, 78);  // واحد دیگر بدون ضریب → خالی
        erp.Extra = path => path switch
        {
            "unit-of-measures/77/conversions/8" => Ok(new { rate = 0.5m }),
            _ when path.StartsWith("unit-of-measures/", StringComparison.Ordinal) => Ok(new { }),
            _ => null
        };
        using var db = NewDb();
        var p = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(2m, p.Lines.Single(l => l.ItemId == 1101).ErpStockQty);
        Assert.Equal(1m, p.Lines.Single(l => l.ItemId == 1101).StockDiff);
        Assert.Null(p.Lines.Single(l => l.ItemId == 1120).ErpStockQty);
        Assert.Null(p.Lines.Single(l => l.ItemId == 1120).StockDiff);
        Assert.Contains(p.Warnings, w => w.Contains("ضریب تبدیل") && w.Contains("ظرف پاستا"));
        Assert.Equal(1, p.ShortageCount); // فقط ۱۱۰۳ (بدون ردیف)
    }

    [Fact]
    public async Task PreviewStock_ReadFails_PreviewStillWorks_ColumnsEmpty_Warning()
    {
        // ۱) ERP صریحاً رد کرد (فهرست ناقص)
        var refused = StockErp();
        refused.CurrentStockRefused = true;
        using var db = NewDb();
        var p = await Svc(db, refused, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        AssertStockFailed(p);

        // ۲) خطای شبکه
        var down = StockErp();
        down.Extra = path => path.StartsWith("inventory-items?FacilityId=", StringComparison.Ordinal) ? throw new HttpRequestException("down") : null;
        var q = await Svc(db, down, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        AssertStockFailed(q);
        Assert.Equal(p.LinesHash, q.LinesHash);

        static void AssertStockFailed(SalesExplosionDto p)
        {
            Assert.Equal(11, p.Lines.Count);
            // حواله‌ی مرحله‌ای: بدون موجودی ERP مرحله ساخته نمی‌شود (پیش‌نمایش کار می‌کند)
            Assert.False(p.CanPost);
            Assert.Equal(ConsumptionVarianceService.StockRequiredMessage, p.BlockReason);
            Assert.Empty(p.StageLines);
            Assert.False(p.StockAvailable);
            Assert.Null(p.StockReadAt);
            Assert.Equal(0, p.ShortageCount);
            Assert.All(p.Lines, l => { Assert.Null(l.ErpStockQty); Assert.Null(l.StockDiff); });
            Assert.StartsWith(ConsumptionVarianceService.StockReadFailedMessage, p.StockWarning);
            Assert.Contains(p.Warnings, w => w.StartsWith("موجودی ERP خوانده نشد", StringComparison.Ordinal));
            var json = JsonSerializer.Serialize(p, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.DoesNotContain("erpStockQty", json);
        }
    }

    [Fact]
    public async Task PreviewStock_HashFollowsStageLines_PostReadsStock_StoresNoStock()
    {
        // حواله‌ی مرحله‌ای (۲۰۲۶-۱۱-۲۳): هش روی ردیف‌های همین مرحله است که با موجودی عوض می‌شوند
        var src = PastaSold(10, "اسنپ فود", 1);
        using var db = NewDb();
        var low = await Svc(db, new FakeErp { CurrentStock = new[] { Stock(1101, 0.2m, 8) } }, src).PreviewAsync(Clerk(), Fid, D);
        var high = await Svc(db, StockErp(), src).PreviewAsync(Clerk(), Fid, D);
        Assert.NotEqual(low.Lines.Single(l => l.ItemId == 1101).ErpStockQty, high.Lines.Single(l => l.ItemId == 1101).ErpStockQty);
        Assert.NotEqual(low.LinesHash, high.LinesHash);
        Assert.Equal(ConsumptionVarianceExplosion.Hash(high.StageLines), high.LinesHash);
        Assert.Equal(0.2m, Assert.Single(low.StageLines).Qty);

        // ثبت با هش کهنه (موجودی عوض شد) = ۴۰۹ بدون POST
        var erp = StockErp();
        Assert.Equal("stale_view", (await Refused(() => Svc(db, erp, src).PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = low.LinesHash }))).Code);
        Assert.Empty(erp.Posts);

        // ثبت با همان هش: موجودی دوباره خوانده می‌شود؛ بدنه‌ی ERP و JSONهای ذخیره‌شده بدون موجودی
        erp.Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        await Svc(db, erp, src).PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = high.LinesHash });
        Assert.Single(erp.Posts);
        Assert.DoesNotContain("Stock", erp.Bodies.Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(erp.Gets, g => g.StartsWith("inventory-items?FacilityId=", StringComparison.Ordinal));
        using var check = NewDb();
        var day = check.ConsumptionVarianceDays.Single();
        Assert.DoesNotContain("Stock", day.SalesLinesJson);
        Assert.Equal(11, ConsumptionVarianceService.ReadLines(day.SalesLinesJson).Count); // مصرف طبق فروش کامل
        var stage = check.ConsumptionVarianceIssuances.Single();
        Assert.DoesNotContain("Stock", stage.LinesJson);
        Assert.Equal(high.LinesHash, stage.LinesHash);
        Assert.Equal(10, ConsumptionVarianceService.ReadLines(stage.LinesJson).Count); // ۱۱۰۳ بدون موجودی نیامد
    }

    [Fact]
    public async Task PreviewStock_LockedIssuedDay_LockedLinesWithLiveStock_LabelledCurrent()
    {
        SeedIssuedDay(3m);
        var erp = new FakeErp { CurrentStock = new[] { Stock(1101, 1m, 8) } };
        using var db = NewDb();
        var p = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        Assert.True(p.Locked);
        Assert.False(p.CanPost);
        var line = Assert.Single(p.Lines);
        Assert.Equal(3m, line.Qty);                 // همان ردیف ثبت‌شده
        Assert.Equal(1m, line.ErpStockQty);         // موجودی زنده
        Assert.Equal(-2m, line.StockDiff);
        Assert.Equal(1, p.ShortageCount);
        Assert.Equal(ConsumptionVarianceService.CurrentStockLabel, p.StockLabel);
        Assert.Equal("موجودی فعلی", p.StockLabel);
        // روز قدیمی = مرحله‌ی ۱ (همه صادرشده): چیزی برای مرحله‌ی بعد نیست
        Assert.Empty(p.StageLines);
        Assert.Equal(2, p.StageNo);
        Assert.Equal(ConsumptionVarianceService.AlreadyIssuedMessage, p.BlockReason);
        Assert.Equal("complete", Assert.Single(p.Items).Status);
        Assert.Equal(3m, p.Items[0].IssuedQty);
        Assert.DoesNotContain(erp.Gets, g => g.StartsWith("boms/", StringComparison.Ordinal)); // ردیف‌ها دوباره ساخته نمی‌شوند
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);

        // روز قفل بدون اکانت ERP: پیش‌نمایش کار می‌کند، فقط هشدار
        var noErp = Clerk();
        noErp.ErpUsername = "";
        var q = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(noErp, Fid, D);
        Assert.True(q.Locked);
        Assert.False(q.StockAvailable);
        Assert.Null(Assert.Single(q.Lines).ErpStockQty);
        Assert.StartsWith(ConsumptionVarianceService.StockReadFailedMessage, q.StockWarning);
    }

    [Fact]
    public async Task PreviewExcel_LinesWithStockColumns_HeaderInfo_SkippedSheet()
    {
        var src = PastaSold(10, "اسنپ فود", 1);
        src.Sales.Lines.Add(new BranchDaySaleLine { ItemNumber = 1, ItemTitle = "نوشابه", SaleMethodTitle = "سالن", Quantity = 3, MapState = BranchDaySaleMapStates.None });
        var erp = StockErp();
        using var db = NewDb();
        var (content, name) = await Svc(db, erp, src).ExportPreviewExcelAsync(Clerk(), Fid, D);
        Assert.Equal("sales-issuance-preview-11-2026-11-20.xlsx", name);
        Assert.Empty(erp.Posts);

        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(content));
        var sheet = wb.Worksheet(1);
        Assert.True(sheet.RightToLeft);
        var cells = sheet.CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains(cells, c => c.Contains("انبار شعبه تجریش"));
        foreach (var label in new[] { "شعبه", "تاریخ", "زمان خواندن موجودی", "تعداد ردیف کسری", "کالا", "واحد", "مصرف طبق فروش", "اختلاف", "کسری" })
            Assert.Contains(label, cells);
        Assert.Contains(cells, c => c.StartsWith("موجودی ERP", StringComparison.Ordinal));
        var countRow = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "تعداد ردیف کسری");
        Assert.Equal("2", countRow.Cell(2).GetString());

        var shortRow = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "ظرف پاستا");
        Assert.Equal(10m, shortRow.Cell(3).GetValue<decimal>());
        Assert.Equal(4m, shortRow.Cell(4).GetValue<decimal>());
        Assert.Equal(-6m, shortRow.Cell(5).GetValue<decimal>());
        Assert.Equal("کسری", shortRow.Cell(6).GetString());
        Assert.Equal(ClosedXML.Excel.XLColor.Red, shortRow.Cell(5).Style.Font.FontColor);
        var okRow = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "ماده 101");
        Assert.Equal(1.5m, okRow.Cell(5).GetValue<decimal>());
        Assert.Equal("", okRow.Cell(6).GetString());

        var skipped = wb.Worksheet(2);
        Assert.Equal("در حواله نیامد", skipped.Name);
        Assert.True(skipped.RightToLeft);
        Assert.Contains(skipped.CellsUsed(), c => c.GetString() == "نوشابه");
    }

    [Fact]
    public async Task PreviewExcel_LockedDay_SkippedFromStoredJson_StockStillLive()
    {
        SeedIssuedDay(3m);
        using (var db0 = NewDb())
        {
            var d0 = db0.ConsumptionVarianceDays.Single();
            d0.SkippedJson = JsonSerializer.Serialize(new[] { new SalesExplosionSkippedDto { ItemTitle = "نوشابه", SaleMethodTitle = "سالن", Quantity = 3, Reason = "بدون اتصال" } });
            db0.SaveChanges();
        }
        var erp = new FakeErp { CurrentStock = new[] { Stock(1101, 5m, 8) } };
        using var db = NewDb();
        var (content, _) = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).ExportPreviewExcelAsync(Clerk(), Fid, D);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(content));
        Assert.Contains(wb.Worksheet(1).CellsUsed(), c => c.GetString().StartsWith("موجودی فعلی", StringComparison.Ordinal));
        var row = wb.Worksheet(1).RowsUsed().Single(r => r.Cell(1).GetString() == "ماده 101");
        Assert.Equal(2m, row.Cell(5).GetValue<decimal>());
        Assert.Contains(wb.Worksheet(2).CellsUsed(), c => c.GetString() == "نوشابه");
    }

    [Fact]
    public async Task PreviewExcel_AccessSameAsPreview()
    {
        using var db = NewDb();
        var svc = Svc(db, StockErp(), PastaSold(10, "اسنپ فود", 1));
        Assert.Equal(403, (await Refused(() => svc.ExportPreviewExcelAsync(Clerk(flag: false), Fid, D))).StatusCode);
        Assert.Equal(403, (await Refused(() => svc.ExportPreviewExcelAsync(Clerk(), 44, D))).StatusCode);
        Assert.Equal(400, (await Refused(() => svc.ExportPreviewExcelAsync(Clerk(), Fid, Today.AddDays(1)))).StatusCode);
        Assert.Equal(400, (await Refused(() => svc.ExportPreviewExcelAsync(Admin(), 0, D))).StatusCode);
        var controller = typeof(NSSemroonBranchApp.Controllers.ConsumptionVarianceController);
        Assert.NotNull(controller.GetCustomAttributes(typeof(NSSemroonBranchApp.Infrastructure.Auth.FacilityScopeAttribute), true).SingleOrDefault());
        Assert.NotNull(controller.GetCustomAttributes(typeof(NSSemroonBranchApp.Infrastructure.Auth.BranchAuthorizeAttribute), true).FirstOrDefault());
    }

    [Fact]
    public void Ui_PreviewStockColumns_ShortageTag_AndExcelButton()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "variance.html"));
        foreach (var t in new[] { "مقدار حواله", "موجودی ERP", "(لحظه‌ی پیش‌نمایش)", "اختلاف", "کسری", "موجودی فعلی", "stockReadAt", "shortageCount",
                                  "erpStockQty", "stockDiff", "previewExcelBtn", "/preview/excel" })
            Assert.Contains(t, page);
        Assert.DoesNotContain("\r", page);
    }

    // ------------------------------------------------------------------ UI و استقرار (بررسی متنی)

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void Ui_PageNavAndUserToggle_Exist()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "variance.html"));
        foreach (var t in new[] { "انحراف مصرف روزانه", "دریافت فروش سپیدز", "ثبت حواله‌ی فروش", "محاسبه‌ی انحراف", "بستن روز", "موجودی ابتدای روز",
                                  "رسیدهای دریافتی", "حواله‌های خروج", "حواله‌ی فروش", "موجودی پایان روز (محاسبه)", "موجودی ERP (لحظه‌ی محاسبه)", "شمارش‌شده (اختیاری)", "erpStockReadAt", "erpClosingQty", "انحراف از مصرف",
                                  "/api/branch/ConsumptionVariance", "width=device-width" })
            Assert.Contains(t, page);
        var shell = File.ReadAllText(Path.Combine(Root(), "wwwroot", "shared", "js", "shell.js"));
        Assert.Contains("/branch/variance.html", shell);
        Assert.Contains("canUseConsumptionVariance", shell);
        var users = File.ReadAllText(Path.Combine(Root(), "wwwroot", "users.html"));
        Assert.Contains("دسترسی انحراف مصرف", users);
        Assert.Contains("canUseConsumptionVariance", users);
        Assert.DoesNotContain("\r", page);
    }

    [Fact]
    public void Deploy_DocumentsMigrationAndSchemaCheck()
    {
        var deploy = File.ReadAllText(Path.Combine(Root(), "DEPLOY.md"));
        Assert.Contains("ConsumptionVariance", deploy);
        Assert.Contains("SELECT COL_LENGTH('branch.BranchProfiles','CanUseConsumptionVariance');", deploy);
    }

    // ------------------------------------------------------------------ بسته‌بندی تا آخرین لایه (پلن variance-packaging-deep)

    private static ErpIngredient Ing(int productId, decimal qty, int unitId, int type = 1, int[]? channels = null)
        => new() { ProductId = productId, Qty = qty, UnitId = unitId, ProductTitle = "کالا " + productId, IngredientType = type,
                   ProductFeatureApplicabilities = new List<int> { 1000 + productId }, SalesChannels = channels?.ToList() };

    /// <summary>
    /// شیکاگو گریل (PFA 600، پکیج فروش): غذای ۲۰۱ (۰٫۲ کیلو، خودش BOM دارد) + کیت بسته‌بندی ۱۳۰ (×۱، کانال ۱/۳/۴).
    /// BOM کیت (PFA 1130): بشقاب ۱۴۰ ×۱ + درب ۱۴۱ ×۱. کالای n ↔ PFA 1000+n؛ واحد ۹ = عدد، ۸ = کیلو، ۷ = گرم.
    /// </summary>
    private static ExplosionCatalog KitCatalog()
    {
        var c = new ExplosionCatalog();
        void Item(int productId, int unit, string title)
        {
            c.Products[productId] = new ErpProduct { Id = productId, UnitId = unit, Title = title };
            c.Pfas[1000 + productId] = new ErpPfa { Id = 1000 + productId, ProductId = productId, Title = title, UnitId = unit, UnitFactor = 1m, UnitTitle = unit == 8 ? "کیلوگرم" : "عدد" };
        }
        Item(201, 8, "مرغ"); Item(130, 9, "بسته بندی بشقاب‌های شیکاگو گریل"); Item(140, 9, "بشقاب"); Item(141, 9, "درب");
        Item(150, 9, "زیرکیت"); Item(160, 9, "لیوان"); Item(161, 8, "سس"); Item(170, 9, "آب شرب");
        c.Pfas[600] = new ErpPfa { Id = 600, ProductId = 60, Title = "شیکاگو گریل", UnitId = 9, UnitFactor = 1m };
        c.Pfas[700] = new ErpPfa { Id = 700, ProductId = 70, Title = "برگر", UnitId = 9, UnitFactor = 1m };
        Bom(c, 600, ErpBomTypes.SalesPackageScheduled, Ing(201, 0.2m, 8, 1, new[] { 1, 2, 3, 4 }), Ing(130, 1m, 9, 5, new[] { 1, 3, 4 }));
        Bom(c, 1201, 2, Ing(999, 5m, 8));                 // غذای نیمه‌آماده با BOM خودش: هرگز شکسته نمی‌شود
        Bom(c, 1130, 2, Ing(140, 1m, 9), Ing(141, 1m, 9));
        return c;
    }

    private static void Bom(ExplosionCatalog c, int pfa, int type, params ErpIngredient[] ings)
    {
        c.Boms[pfa] = new ErpBom { Id = pfa, ProductFeatureApplicabilityId = pfa, Type = type };
        c.Ingredients[pfa] = ings.ToList();
    }

    private static BranchDaySaleLine KitSale(decimal qty, int pfa = 600, params int[] channels) => new()
    {
        ItemNumber = pfa, ItemTitle = "فروش " + pfa, SaleMethodTitle = "x", Channels = channels.ToList(), Quantity = qty, PfaId = pfa, MapState = BranchDaySaleMapStates.Confirmed
    };

    private static decimal QtyOf(ExplosionResult r, int pfa) => r.Lines.Single(l => l.ItemId == pfa).Qty;

    [Fact]
    public void Packaging_Kit_ExplodedToParts_TimesDishes_KitNotListed_FoodStaysLayerOne()
    {
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, KitCatalog());
        Assert.Equal(5m, QtyOf(r, 1140));
        Assert.Equal(5m, QtyOf(r, 1141));
        Assert.Equal(1.0m, QtyOf(r, 1201));                 // غذای نیمه‌آماده خودش (۰٫۲ × ۵)، نه اجزایش
        Assert.DoesNotContain(r.Lines, l => l.ItemId is 1130 or 1999);
        Assert.Equal(3, r.Lines.Count);
        Assert.Empty(r.Warnings);
        Assert.True(r.Complete);
    }

    [Fact]
    public void Packaging_NestedKit_QuantitiesMultiplyToLastLayer()
    {
        var c = KitCatalog();
        c.Ingredients[1130].Add(Ing(150, 3m, 9, 5));        // زیرکیت ×۳
        Bom(c, 1150, 2, Ing(160, 2m, 9));                   // لیوان ×۲
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.Equal(30m, QtyOf(r, 1160));                  // ۵ × ۱ × ۳ × ۲
        Assert.DoesNotContain(r.Lines, l => l.ItemId == 1150);
        Assert.Equal(5m, QtyOf(r, 1140));
    }

    [Fact]
    public void Packaging_DeeperNonPackagingLineWithBom_AlsoExploded_ToLastLayer()
    {
        var c = KitCatalog();
        c.Ingredients[1130] = new List<ErpIngredient> { Ing(150, 1m, 9, 1) }; // نوع ردیف زیر لایه‌ی ۱ مهم نیست
        Bom(c, 1150, 2, Ing(160, 4m, 9));
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(2, 600, 1) }, c);
        Assert.Equal(8m, QtyOf(r, 1160));
    }

    [Fact]
    public void Packaging_WithoutBom_StaysItself()
    {
        var c = KitCatalog();
        c.Boms.Remove(1130); c.Ingredients.Remove(1130);
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.Equal(5m, QtyOf(r, 1130));
        Assert.DoesNotContain(r.Lines, l => l.ItemId is 1140 or 1141);
        Assert.True(r.Complete);

        // BOM خالی هم همان خودش
        Bom(c, 1130, 2);
        Assert.Equal(5m, QtyOf(ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c), 1130));
    }

    [Fact]
    public void Packaging_ChannelOnlyAtLayerOne_SalonSale_NoKitNoParts()
    {
        var c = KitCatalog();
        c.Ingredients[1130][0].SalesChannels = new List<int> { 2 }; // کانال ردیف زیرین نادیده
        var salon = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 2) }, c);
        Assert.DoesNotContain(salon.Lines, l => l.ItemId is 1130 or 1140 or 1141);
        Assert.Equal(1.0m, QtyOf(salon, 1201));

        // فروش اسنپ‌فود (۱): کیت حساب می‌شود و بشقاب با وجود کانال ۲ در زیر BOM هم می‌آید
        var snapp = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.Equal(5m, QtyOf(snapp, 1140));
    }

    [Fact]
    public void Packaging_UnitsConvertedAtEachStep_UnitFactorApplied_MissingRateWarnsAndExcludes()
    {
        var c = KitCatalog();
        c.Ingredients[1130].Add(Ing(161, 250m, 7));       // ۲۵۰ گرم سس؛ واحد کالا کیلو
        c.Ingredients[1130].Add(Ing(160, 3m, 6));         // واحد بی‌تبدیل
        c.Conversions[(7, 8)] = 0.001m;
        c.Conversions[(6, 9)] = null;
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(4, 600, 1) }, c);
        Assert.Equal(1.0m, QtyOf(r, 1161));                // ۴ × ۰٫۲۵ کیلو
        Assert.Equal("کیلوگرم", r.Lines.Single(l => l.ItemId == 1161).UnitTitle);
        Assert.DoesNotContain(r.Lines, l => l.ItemId == 1160);
        Assert.Contains(r.Warnings, w => w.Contains("تبدیل واحد") && w.Contains("کالا 160"));
        Assert.True(r.Complete);

        // ضریب واحد PFA کیت ۱۰: کیت = ۴ × ۱ ÷ ۱۰ = ۰٫۴ واحد PFA کیت؛ BOM کیت به ازای ۱ واحد PFA است، پس بشقاب = ۰٫۴ × ۱ = ۰٫۴
        // (ضریب کیت فقط یک بار، مثل SumBom/BomCostOn؛ نه ۰٫۰۴)
        c.Pfas[1130].UnitFactor = 10m;
        var f = ConsumptionVarianceExplosion.Explode(new[] { KitSale(4, 600, 1) }, c);
        Assert.Equal(0.4m, QtyOf(f, 1140));

        // تبدیلِ هنوز خوانده‌نشده‌ی لایه‌ی پایین‌تر: «در انتظار»
        var p = KitCatalog();
        p.Ingredients[1130].Add(Ing(161, 250m, 7));
        var pending = ConsumptionVarianceExplosion.Explode(new[] { KitSale(4, 600, 1) }, p);
        Assert.Contains((7, 8), pending.PendingConversions);
        Assert.False(pending.Complete);
    }

    [Fact]
    public void Packaging_ExcludedPart_Dropped_ExcludedKit_NoParts()
    {
        var c = KitCatalog();
        c.Products[170].Code = "1012001";
        c.Ingredients[1130].Add(Ing(170, 1m, 9));
        c.ExcludedCodes = ZeroCostCodeList.ToSet("1012001");
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.DoesNotContain(r.Lines, l => l.ItemId == 1170);
        Assert.Equal(5m, QtyOf(r, 1140));

        c.Products[130].Code = "2026001";
        c.ExcludedCodes = ZeroCostCodeList.ToSet("2026001");
        var kit = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.DoesNotContain(kit.Lines, l => l.ItemId is 1130 or 1140 or 1141);
    }

    [Fact]
    public void Packaging_SamePartFromTwoDishes_MergedIntoOneLine()
    {
        var c = KitCatalog();
        Bom(c, 700, ErpBomTypes.SalesPackageScheduled, Ing(130, 1m, 9, 5), Ing(140, 2m, 9, 5));
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1), KitSale(3, 700, 1) }, c);
        Assert.Single(r.Lines, l => l.ItemId == 1140);
        Assert.Equal(14m, QtyOf(r, 1140));                 // ۵ + ۳ (کیت) + ۳ × ۲ (ردیف مستقیم بشقاب)
        Assert.Equal(8m, QtyOf(r, 1141));
    }

    [Fact]
    public void Packaging_Cycle_And_DepthCap_PersianError_NoPartialResult()
    {
        var c = KitCatalog();
        c.Ingredients[1130].Add(Ing(130, 1m, 9, 5));        // کیت به خودش
        var cycle = Assert.Throws<BranchOrderException>(() => ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c));
        Assert.Equal("bom_cycle", cycle.Code);
        Assert.Contains("حلقه", cycle.Message);

        // زنجیره‌ی کیت‌ها: لایه‌ی ۱ = کیت ۳۰۱، هر کیت ← کیت بعدی، برگ = بشقاب
        ExplosionCatalog Chain(int layers)
        {
            var k = KitCatalog();
            k.Ingredients[600] = new List<ErpIngredient> { Ing(301, 1m, 9, 5) };
            for (var i = 0; i < layers; i++)
            {
                var pid = 301 + i;
                k.Products[pid] = new ErpProduct { Id = pid, UnitId = 9 };
                k.Pfas[1000 + pid] = new ErpPfa { Id = 1000 + pid, ProductId = pid, UnitId = 9, UnitFactor = 1m, Title = "کیت " + pid };
                Bom(k, 1000 + pid, 2, i == layers - 1 ? Ing(140, 1m, 9) : Ing(pid + 1, 1m, 9));
            }
            return k;
        }
        // ۹ کیت تو در تو → بشقاب در لایه‌ی ۱۰: مجاز
        Assert.Equal(5m, QtyOf(ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, Chain(9)), 1140));
        // ۱۰ کیت → بشقاب در لایه‌ی ۱۱: خطا
        var deep = Assert.Throws<BranchOrderException>(() => ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, Chain(10)));
        Assert.Equal("bom_too_deep", deep.Code);
        Assert.Contains("لایه", deep.Message);
    }

    /// <summary>
    /// یافته‌ی بازبینی ۱ (ضریب کیت دو بار تقسیم می‌شد). قاعده‌ی موتور قیمت‌گذاری: بهای واحد پایه‌ی هر PFA BOM‌دار = Σ(مقدار ردیف × تبدیل × بهای
    /// واحد پایه‌ی جزء) ÷ unitFactor همان PFA (BomCostOn/SumBom + UnitBasis) — هر BOM یک بار بر ضریب صاحبش. واحد حواله‌ی هر جزء
    /// = واحد PFA آن = واحد پایه ÷ ضریب جزء. فروش ۲۰ (واحد پایه)، شیکاگو 600 ضریب ۲، کیت 1130 ضریب ۱۰، بشقاب 1140 ضریب ۴ (×۸)، درب 1141 ضریب ۱ (×۵):
    /// - کیت = ۲۰ × UnitBasis(۱، ۱۰) ÷ ۲ = ۲۰ × ۰٫۱ ÷ ۲ = ۱ واحد PFA کیت
    /// - بشقاب = ۱ × UnitBasis(۸، ۴) = ۲ (بررسی: ۲۰ × ½ × ۱ × ⅒ × ۸ × ¼ = ۲)؛ کد قبلی ÷ ۱۰ دوباره = ۰٫۲
    /// - درب = ۱ × ۵ ÷ ۱ = ۵
    /// - غذا 1201 (لایه‌ی ۱، ضریب ۱) = ۲۰ × ۰٫۲ ÷ ۲ = ۲
    /// </summary>
    [Fact]
    public void Packaging_NonOneFactors_SoldKitChild_EachFactorOnce()
    {
        var c = KitCatalog();
        c.Pfas[600].UnitFactor = 2m;
        c.Pfas[1130].UnitFactor = 10m;
        c.Pfas[1140].UnitFactor = 4m;
        c.Ingredients[1130] = new List<ErpIngredient> { Ing(140, 8m, 9), Ing(141, 5m, 9) };
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(20, 600, 1) }, c);
        Assert.Equal(2m, QtyOf(r, 1140));
        Assert.Equal(5m, QtyOf(r, 1141));
        Assert.Equal(2m, QtyOf(r, 1201));
    }

    [Fact]
    public void Packaging_PendingConversionOnKitLine_AlsoMarksKitBomPending()
    {
        var c = KitCatalog();
        c.Ingredients[600][1].UnitId = 21;                 // ردیف کیت با واحد بی‌تبدیل (۲۱ → ۹)
        c.Boms.Remove(1130); c.Ingredients.Remove(1130);
        c.DayBoms[1130] = new ErpBom { Id = 1130, ProductFeatureApplicabilityId = 1130, Type = 2 };
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.Contains((21, 9), r.PendingConversions);
        Assert.Contains(1130, r.PendingBomPfas);           // در همان دور، نه یک دور بعد

        // ردیف غیر بسته‌بندی با تبدیل در انتظار: زیر BOM آن خوانده نمی‌شود
        c.Ingredients[600][1].IngredientType = 1;
        Assert.DoesNotContain(1130, ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c).PendingBomPfas);
    }

    [Fact]
    public void Packaging_BelowLayerOne_PrefersNonSalesPackageBom_WarnsWhenOnlySalesPackage()
    {
        var list = new List<ErpBom>
        {
            new() { Id = 1, ProductFeatureApplicabilityId = 1130, Type = ErpBomTypes.SalesPackageScheduled, ApplyingDate = "2026-02-01" },
            new() { Id = 2, ProductFeatureApplicabilityId = 1130, Type = 2, ApplyingDate = "2026-01-01" },
            new() { Id = 3, ProductFeatureApplicabilityId = 1150, Type = ErpBomTypes.SalesPackageOnDemand }
        };
        var sub = ConsumptionVarianceErp.PickDayBoms(list, preferSalesPackage: false);
        Assert.Equal(2, sub[1130].Id);                     // غیر پکیج مقدم، حتی قدیمی‌تر
        Assert.Equal(3, sub[1150].Id);                     // فقط پکیج فروش: همان
        Assert.Equal(1, ConsumptionVarianceErp.PickDayBoms(list)[1130].Id); // لایه‌ی ۱ (فروخته‌شده): پکیج فروش مقدم، مثل قبل

        var c = KitCatalog();
        c.DayBoms[1130] = new ErpBom { Id = 1130, ProductFeatureApplicabilityId = 1130, Type = 2 };
        Assert.Empty(ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c).Warnings);

        c.DayBoms[1130] = new ErpBom { Id = 1130, ProductFeatureApplicabilityId = 1130, Type = ErpBomTypes.SalesPackageScheduled };
        var r = ConsumptionVarianceExplosion.Explode(new[] { KitSale(5, 600, 1) }, c);
        Assert.Equal(5m, QtyOf(r, 1140));                  // همچنان شکسته می‌شود، بدون کانال
        Assert.Contains(r.Warnings, w => w.Contains("پکیج فروش") && w.Contains("بسته بندی بشقاب‌های شیکاگو گریل"));
    }

    // ---- از راه سرویس با ERP جعلی: خواندن تکراری زیر BOMها و تبدیل‌ها

    /// <summary>
    /// ظرف پاستا (1120، بسته‌بندی) در ERP BOM دارد: زیرکیت ۱۵۰ ×۲ + بشقاب ۱۴۰ ×۱؛ زیرکیت (1150): لیوان ۱۶۰ ×۳ + سس ۱۶۱ ۲۵۰ گرم.
    /// </summary>
    private static FakeErp KitErp(Func<string, string?>? more = null, Dictionary<int, decimal>? factors = null)
    {
        var erp = new FakeErp();
        decimal F(int pfa) => factors != null && factors.TryGetValue(pfa, out var f) ? f : 1m;
        object Ingr(int productId, decimal qty, int unitId) => new
        {
            id = productId, productId, qty, unitId, productTitle = "کالا " + productId, productFeatureApplicabilities = new[] { 1000 + productId }, ingredientType = 1
        };
        erp.Extra = path =>
        {
            var m = more?.Invoke(path);
            if (m != null) return m;
            if (path.StartsWith("boms/", StringComparison.Ordinal))
                return Page(new { id = 1, productFeatureApplicabilityId = 500, type = 3, version = 1, applyingDate = "2026-01-01T00:00:00" },
                            new { id = 2, productFeatureApplicabilityId = 1120, type = 2, version = 1, applyingDate = "2026-01-01T00:00:00" },
                            new { id = 3, productFeatureApplicabilityId = 1150, type = 2, version = 1, applyingDate = "2026-01-01T00:00:00" });
            if (path.StartsWith("product-feature-applicabilities/1120/boms/", StringComparison.Ordinal))
                return Page(Ingr(150, 2m, 9), Ingr(140, 1m, 9));
            if (path.StartsWith("product-feature-applicabilities/1150/boms/", StringComparison.Ordinal))
                return Page(Ingr(160, 3m, 9), Ingr(161, 250m, 7));
            if (path.StartsWith("unit-of-measures/7/conversions/8", StringComparison.Ordinal))
                return Ok(new { rate = 0.001m });
            if (path.StartsWith("products?", StringComparison.Ordinal))
                return Page(Enumerable.Range(101, 10).Select(i => (object)new { id = i, type = 1, title = "ماده " + i, unitId = 8 })
                    .Append(new { id = 120, type = 1, title = "ظرف پاستا", unitId = 9 })
                    .Append(new { id = 50, type = 3, title = "پاستا", unitId = 9 })
                    .Concat(new[] { 140, 150, 160 }.Select(i => (object)new { id = i, type = 1, title = "کالا " + i, unitId = 9 }))
                    .Append(new { id = 161, type = 1, title = "کالا 161", unitId = 8 }).ToArray());
            if (path.StartsWith("product-feature-applicabilities?", StringComparison.Ordinal))
                return Page(Enumerable.Range(101, 10).Select(i => (object)new { id = 1000 + i, productId = i, title = "ماده " + i, unitId = 8, unitFactor = 1m, unitTitle = "کیلوگرم" })
                    .Append(new { id = 1120, productId = 120, title = "ظرف پاستا", unitId = 9, unitFactor = F(1120), unitTitle = "عدد" })
                    .Append(new { id = 500, productId = 50, title = "پاستا", unitId = 9, unitFactor = F(500), unitTitle = "پرس" })
                    .Concat(new[] { 140, 150, 160 }.Select(i => (object)new { id = 1000 + i, productId = i, title = "کالا " + i, unitId = 9, unitFactor = F(1000 + i), unitTitle = "عدد" }))
                    .Append(new { id = 1161, productId = 161, title = "کالا 161", unitId = 8, unitFactor = F(1161), unitTitle = "کیلوگرم" }).ToArray());
            return null;
        };
        return erp;
    }

    [Fact]
    public async Task Service_PackagingKit_SubBomsReadIteratively_PreviewHashAndPostUseParts()
    {
        var erp = KitErp();
        erp.Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        using var db = NewDb();
        var svc = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var preview = await svc.PreviewAsync(Clerk(), Fid, D);

        Assert.Equal(13, preview.Lines.Count);             // ۱۰ غذا + بشقاب + لیوان + سس
        Assert.DoesNotContain(preview.Lines, l => l.ItemId is 1120 or 1150);
        Assert.Equal(10m, preview.Lines.Single(l => l.ItemId == 1140).Qty);
        Assert.Equal(60m, preview.Lines.Single(l => l.ItemId == 1160).Qty);  // ۱۰ × ۲ × ۳
        Assert.Equal(5m, preview.Lines.Single(l => l.ItemId == 1161).Qty);   // ۱۰ × ۲ × ۰٫۲۵ کیلو
        Assert.Equal(ConsumptionVarianceExplosion.Hash(preview.Lines), preview.LinesHash);
        Assert.Single(erp.Gets, g => g.StartsWith("product-feature-applicabilities/1120/boms/", StringComparison.Ordinal));
        Assert.Single(erp.Gets, g => g.StartsWith("product-feature-applicabilities/1150/boms/", StringComparison.Ordinal));
        Assert.Contains(erp.Gets, g => g.StartsWith("unit-of-measures/7/conversions/8", StringComparison.Ordinal));
        Assert.Single(erp.Gets, g => g.StartsWith("boms/", StringComparison.Ordinal)); // فهرست BOM روز یک بار

        await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = preview.LinesHash });
        using (var body = JsonDocument.Parse(erp.Bodies.Single()))
        {
            var items = body.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(13, items.Count);
            Assert.Contains(items, i => i.GetProperty("productFeatureApplicabilityId").GetInt32() == 1160 && i.GetProperty("qty").GetDecimal() == 60m);
            Assert.DoesNotContain(items, i => i.GetProperty("productFeatureApplicabilityId").GetInt32() == 1120);
        }
    }

    /// <summary>
    /// ضریب‌های غیر ۱ (یافته‌ی بازبینی ۱). قاعده‌ی موتور قیمت‌گذاری (SumBom/BomCostOn): BOM هر PFA به ازای ۱ واحد PFA است و بهای
    /// واحد پایه = جمع BOM ÷ unitFactor همان PFA (هر BOM یک بار). پس مصرف جزء به واحد PFA خودش = فروش × Π(مقدار ردیف) ÷ Π(ضریب‌ها)،
    /// هر ضریب یک بار. فروش ۱۰، پاستا ۵۰۰ ضریب ۲، ظرف 1120 ضریب ۵، زیرکیت 1150 ضریب ۴، لیوان 1160 ضریب ۳، بشقاب/سس ضریب ۱:
    /// - ظرف = ۱۰ × (۱ ÷ ۵) ÷ ۲ = ۱ واحد PFA ظرف
    /// - زیرکیت = ۱ × ۲ ÷ ۴ = ۰٫۵؛ بشقاب = ۱ × ۱ ÷ ۱ = ۱
    /// - لیوان = ۰٫۵ × ۳ ÷ ۳ = ۰٫۵ (بررسی: ۱۰ × ½ × ۱ × ⅕ × ۲ × ¼ × ۳ × ⅓ = ۰٫۵)
    /// - سس = ۰٫۵ × (۲۵۰ × ۰٫۰۰۱) ÷ ۱ = ۰٫۱۲۵ کیلو
    /// - غذا = ۱۰ × ۰٫۱ ÷ ۲ = ۰٫۵ کیلو
    /// </summary>
    [Fact]
    public async Task Service_PackagingKit_NonOneUnitFactors_SameMathAsPricingEngine()
    {
        var erp = KitErp(factors: new() { [500] = 2m, [1120] = 5m, [1150] = 4m, [1160] = 3m });
        using var db = NewDb();
        var preview = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(1m, preview.Lines.Single(l => l.ItemId == 1140).Qty);
        Assert.Equal(0.5m, preview.Lines.Single(l => l.ItemId == 1160).Qty);
        Assert.Equal(0.125m, preview.Lines.Single(l => l.ItemId == 1161).Qty);
        Assert.Equal(0.5m, preview.Lines.Single(l => l.ItemId == 1101).Qty);
        Assert.DoesNotContain(preview.Lines, l => l.ItemId is 1120 or 1150);
    }

    /// <summary>
    /// یافته‌ی بازبینی ۲: زنجیره‌ی ۵ کیت که ردیف هر کیت واحد جدای بی‌تبدیل‌خوانده دارد (۲۱..۲۵ → ۹). تبدیل و اجزای هر کیت در همان
    /// دور خوانده می‌شوند، پس ۶ بار شکستن (دور ۰..۵) کافی است (بدون رفع ~۱۱). سقف ۵ = موفق؛ سقف ۴ = bom_too_deep (مسیر سقف دور).
    /// </summary>
    [Fact]
    public async Task Service_PendingConversionOnKit_ReadsSubBomSameRound_RoundCapPath()
    {
        const int kits = 5;
        ExplosionCatalog Cat()
        {
            var c = KitCatalog();
            c.Ingredients[600] = new List<ErpIngredient> { Ing(301, 1m, 21, 5) };
            for (var i = 0; i < kits; i++)
            {
                var pid = 301 + i;
                c.Products[pid] = new ErpProduct { Id = pid, UnitId = 9 };
                c.Pfas[1000 + pid] = new ErpPfa { Id = 1000 + pid, ProductId = pid, UnitId = 9, UnitFactor = 1m, Title = "کیت " + pid };
                c.DayBoms[1000 + pid] = new ErpBom { Id = pid, ProductFeatureApplicabilityId = 1000 + pid, Type = 2 };
            }
            return c;
        }
        var erp = new FakeErp
        {
            Extra = path =>
            {
                for (var i = 0; i < kits; i++)
                {
                    var pid = 301 + i;
                    if (path.StartsWith("product-feature-applicabilities/" + (1000 + pid) + "/boms/", StringComparison.Ordinal))
                        return Page(i == kits - 1
                            ? new { id = 140, productId = 140, qty = 1m, unitId = 9, productFeatureApplicabilities = new[] { 1140 } }
                            : new { id = pid + 1, productId = pid + 1, qty = 1m, unitId = 22 + i, productFeatureApplicabilities = new[] { 1001 + pid } });
                    if (path.StartsWith("unit-of-measures/" + (21 + i) + "/conversions/9", StringComparison.Ordinal)) return Ok(new { rate = 1m });
                }
                return null;
            }
        };
        var sales = new[] { KitSale(5, 600, 1) };
        var ok = await ConsumptionVarianceService.ExplodeWithPackagingAsync(erp, D, sales, Cat(), maxRounds: kits);
        Assert.Equal(5m, QtyOf(ok, 1140));
        Assert.Empty(ok.Warnings);

        var capped = await Assert.ThrowsAsync<BranchOrderException>(() => ConsumptionVarianceService.ExplodeWithPackagingAsync(new FakeErp { Extra = erp.Extra }, D, sales, Cat(), maxRounds: kits - 1));
        Assert.Equal("bom_too_deep", capped.Code);

        // پیش‌فرض سقف (۲ × ۱۰ + ۲) هم موفق
        Assert.Equal(5m, QtyOf(await ConsumptionVarianceService.ExplodeWithPackagingAsync(new FakeErp { Extra = erp.Extra }, D, sales, Cat()), 1140));
    }

    [Fact]
    public async Task Service_PackagingKit_SubscriberChannel_NoSubBomRead()
    {
        var erp = KitErp();
        using var db = NewDb();
        var preview = await Svc(db, erp, PastaSold(4, "اشتراک", 4)).PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(10, preview.Lines.Count);
        Assert.DoesNotContain(erp.Gets, g => g.StartsWith("product-feature-applicabilities/1120/boms/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Service_PackagingSubBomReadFails_StopsWithError_NoPartialPreview()
    {
        var refused = JsonSerializer.Serialize(new { succeeded = false, error = new { message = "boom" } });
        var erp = KitErp(p => p.StartsWith("product-feature-applicabilities/1150/boms/", StringComparison.Ordinal) ? refused : null);
        using var db = NewDb();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D));
        Assert.True(MrpPreconditions.IsErpReadFailure(ex), ex.GetType().Name);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Service_PackagingCycleInErp_PersianError()
    {
        var erp = KitErp(p => p.StartsWith("product-feature-applicabilities/1150/boms/", StringComparison.Ordinal)
            ? Page(new { id = 120, productId = 120, qty = 1m, unitId = 9, productTitle = "ظرف پاستا", productFeatureApplicabilities = new[] { 1120 }, ingredientType = 5 })
            : null);
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D));
        Assert.Equal("bom_cycle", ex.Code);
        Assert.Contains("ظرف پاستا", ex.Message);
        Assert.Empty(erp.Posts);
    }

    [Theory]
    [InlineData(SalesIssuanceStatus.Posted)]
    [InlineData(SalesIssuanceStatus.Issued)]
    public async Task Service_PostedOrIssuedDay_KeepsSavedLines(SalesIssuanceStatus status)
    {
        SeedDay(status, DateTime.UtcNow, "SI-1",
            JsonSerializer.Serialize(new[] { new SalesIssuanceLineDto { ItemId = 1120, ItemName = "ظرف پاستا", UnitId = 9, UnitTitle = "عدد", Qty = 10m } }));
        var erp = KitErp();
        using var db = NewDb();
        var preview = await Svc(db, erp, PastaSold(10, "اسنپ فود", 1)).PreviewAsync(Clerk(), Fid, D);
        Assert.True(preview.Locked);
        Assert.Equal(1120, preview.Lines.Single().ItemId);
        Assert.DoesNotContain(erp.Gets, g => g.Contains("/boms/", StringComparison.Ordinal) || g.StartsWith("boms/", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ حواله‌ی مرحله‌ای (پلن variance-staged-issuance، ۲۰۲۶-۱۱-۲۳)

    /// <summary>
    /// پاستا ۶۰ پرس اسنپ‌فود: هر ماده ۶ کیلو (۱۱۰۱..۱۱۱۰) + ظرف ۶۰. موجودی: A=۱۱۰۱ ده کیلو، B=۱۱۰۲ «b»، C=۱۱۰۳ «c» (۰ = بدون ردیف)، بقیه فراوان.
    /// </summary>
    private static object[] StageStock(decimal b, decimal c)
        => new[] { Stock(1101, 10m, 8), Stock(1102, b, 8) }
            .Concat(c > 0 ? new[] { Stock(1103, c, 8) } : Array.Empty<object>())
            .Concat(Enumerable.Range(1104, 7).Select(p => Stock(p, 1000m, 8)))
            .Append(Stock(1120, 1000m, 9)).ToArray();

    private static FakeSource Pasta60() => PastaSold(60, "اسنپ فود", 1);

    /// <summary>پیش‌نمایش + ثبت یک مرحله با شماره‌ی سند داده‌شده (ERP جعلی: POST موفق، حواله موقت، تأیید موفق).</summary>
    private async Task<(SalesExplosionDto Preview, ConsumptionVarianceActionResultDto Result)> PostStageAsync(FakeErp erp, string refNo, int erpId)
    {
        erp.Found = new object[] { new { id = erpId, referenceNo = refNo, status = 1 } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = refNo }));
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        var r = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, StageNo = p.StageNo });
        return (p, r);
    }

    private static JsonElement LastBody(FakeErp erp) => JsonDocument.Parse(erp.Bodies.Last()).RootElement;

    private static decimal? BodyQty(JsonElement body, int pfa)
        => body.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("productFeatureApplicabilityId").GetInt32() == pfa)
            .Select(i => (decimal?)i.GetProperty("qty").GetDecimal()).SingleOrDefault();

    /// <summary>مرحله‌ی ۱ با B=۲ و C=۰؛ خروجی ERP جعلی (برای مرحله‌های بعد).</summary>
    private async Task<FakeErp> Stage1Async()
    {
        var erp = new FakeErp { CurrentStock = StageStock(2m, 0m) };
        await PostStageAsync(erp, "SI-1", 9001);
        return erp;
    }

    [Fact]
    public async Task Stage1_IssuesUpToStock_ShortItemsTagged()
    {
        var erp = new FakeErp { CurrentStock = StageStock(2m, 0m) };
        var (p, r) = await PostStageAsync(erp, "SI-1", 9001);

        Assert.Equal(1, p.StageNo);
        Assert.True(p.CanPost);
        var a = p.Items.Single(i => i.ItemId == 1101);
        Assert.Equal((6m, 6m, 0m, "complete"), (a.RequiredQty, a.ProposedQty, a.MissingQty, a.Status));
        var b = p.Items.Single(i => i.ItemId == 1102);
        Assert.Equal((6m, 2m, 2m, 4m, "short", "ناقص"), (b.RemainingQty, b.ErpStockQty!.Value, b.ProposedQty, b.MissingQty, b.Status, b.StatusLabel));
        var c = p.Items.Single(i => i.ItemId == 1103);
        Assert.Equal((0m, 0m, 6m, "short"), (c.ErpStockQty!.Value, c.ProposedQty, c.MissingQty, c.Status));
        Assert.Equal(2, p.ShortItemCount);
        Assert.Equal(10, p.StageLines.Count);
        Assert.DoesNotContain(p.StageLines, l => l.ItemId == 1103);
        Assert.Equal(ConsumptionVarianceExplosion.Hash(p.StageLines), p.LinesHash);

        // ERP: فقط همان مقادیر موجود، با «مرحله‌ی 1» در توضیحات
        var body = LastBody(erp);
        Assert.Equal(9, body.GetProperty("purpose").GetInt32());
        Assert.Equal(ConsumptionVarianceService.StageDescription(1), body.GetProperty("description").GetString());
        Assert.Contains("مرحله‌ی 1", body.GetProperty("description").GetString());
        Assert.Equal(6m, BodyQty(body, 1101));
        Assert.Equal(2m, BodyQty(body, 1102));
        Assert.Null(BodyQty(body, 1103));
        Assert.Equal(new[] { "issuances/9001/status/accept" }, erp.Puts);

        Assert.Contains("مرحله‌ی 1", r.Message);
        Assert.Contains("ناقص", r.Message);
        var st = r.State!;
        Assert.Equal("issued", st.SalesIssuanceStatus);
        Assert.True(st.AnyStageIssued);
        Assert.Equal(2, st.NextStageNo);
        Assert.Null(st.InFlightStageNo);
        var stage = Assert.Single(st.Stages);
        Assert.Equal((1, "issued", "SI-1", 10), (stage.StageNo, stage.Status, stage.ReferenceNo, stage.LineCount));
        Assert.Equal(new[] { (1102, 4m), (1103, 6m) }, st.ShortItems.OrderBy(i => i.ItemId).Select(i => (i.ItemId, i.RemainingQty)).ToArray());
        using var check = NewDb();
        Assert.Equal(11, ConsumptionVarianceService.ReadLines(check.ConsumptionVarianceDays.Single().SalesLinesJson).Count); // مصرف طبق فروش یخ زد
    }

    [Fact]
    public async Task VarianceAfterStage1_UsesConsumptionPerSales_IssuedAndNotIssuedColumns()
    {
        var erp = await Stage1Async();
        erp.Opening = new object[] { new { productFeatureApplicabilityId = 1102, productTitle = "ماده 102", unitTitle = "کیلوگرم", onHandQty = 10m } };
        erp.Issuances = new object[]
        {
            new { id = 7000, status = 2, referenceNo = "W-1", purpose = 2, purposeTitle = "ضایعات", items = new object[] { new { productFeatureApplicabilityId = 1102, qty = 1m, unitId = 8 } } },
            // مرحله‌ی ۱ همین ماژول: از «حواله‌های خروج» کنار می‌رود
            new { id = 9001, status = 2, referenceNo = "SI-1", purpose = 9, items = new object[] { new { productFeatureApplicabilityId = 1102, qty = 2m, unitId = 8 } } }
        };
        using var ctx = NewDb();
        var r = await Svc(ctx, erp, Pasta60()).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });

        var a = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal((6m, 6m, 6m, 0m), (a.SalesQty, a.RequiredSalesQty!.Value, a.IssuedSalesQty!.Value, a.NotIssuedQty!.Value));
        Assert.Null(a.NotIssuedTag);
        var b = r.State.Lines.Single(l => l.ItemId == 1102);
        Assert.Equal((6m, 6m, 2m, 4m), (b.SalesQty, b.RequiredSalesQty!.Value, b.IssuedSalesQty!.Value, b.NotIssuedQty!.Value));
        Assert.Equal(1m, b.IssuancesQty);
        Assert.Equal(10m - 1m - 6m, b.ComputedClosingQty); // ابتدا + رسید − حواله‌های دیگر − مصرف طبق فروش
        Assert.Equal("ناقص", b.NotIssuedTag);
        var c = r.State.Lines.Single(l => l.ItemId == 1103);
        Assert.Equal((6m, 0m, 6m), (c.RequiredSalesQty!.Value, c.IssuedSalesQty!.Value, c.NotIssuedQty!.Value));
        Assert.Equal("بدون حواله", c.NotIssuedTag); // هیچ صادرشده‌ای ندارد
        Assert.Equal(2, r.NotIssuedCount);
        Assert.Equal(2, r.State.NotIssuedItemCount);
        Assert.Contains("بدون حواله", r.Message);
        Assert.Contains(r.Warnings, w => w.Contains("بدون حواله"));
        Assert.Single(erp.Posts); // محاسبه هیچ نوشتن ERP ندارد
        using var check = NewDb();
        Assert.Equal(4m, check.ConsumptionVarianceLines.Single(l => l.ItemId == 1102).NotIssuedQty);
    }

    [Fact]
    public async Task Stage2_IssuesOnlyRemainingNowInStock_CStillShort()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(5m, 0m);
        var bomsBefore = erp.Gets.Count(g => g.StartsWith("boms/", StringComparison.Ordinal));
        var (p, r) = await PostStageAsync(erp, "SI-2", 9002);

        Assert.Equal(2, p.StageNo);
        Assert.True(p.Locked);
        var line = Assert.Single(p.StageLines);
        Assert.Equal((1102, 4m), (line.ItemId, line.Qty));
        Assert.Equal(6m, p.Items.Single(i => i.ItemId == 1101).IssuedQty);
        Assert.Equal(0m, p.Items.Single(i => i.ItemId == 1101).ProposedQty); // A موجودی دارد ولی باقی‌مانده ندارد
        Assert.Equal(2, erp.Posts.Count);
        var body = LastBody(erp);
        Assert.Equal(ConsumptionVarianceService.StageDescription(2), body.GetProperty("description").GetString());
        Assert.Equal(4m, BodyQty(body, 1102));
        Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(bomsBefore, erp.Gets.Count(g => g.StartsWith("boms/", StringComparison.Ordinal))); // مصرف طبق فروش یخ‌زده؛ BOM دوباره خوانده نمی‌شود

        var st = r.State!;
        Assert.Equal(new[] { 1, 2 }, st.Stages.Select(s => s.StageNo).ToArray());
        Assert.All(st.Stages, s => Assert.Equal("issued", s.Status));
        Assert.Equal(1103, Assert.Single(st.ShortItems).ItemId);
        Assert.Equal("SI-1، SI-2", st.SalesIssuanceReferenceNo);
        using var check = NewDb();
        var issued = ConsumptionVarianceService.IssuedByItem(check.ConsumptionVarianceIssuances.ToList(), includePosted: true);
        Assert.Equal(6m, issued[1102]); // هرگز بیش از مصرف طبق فروش
        Assert.False(issued.ContainsKey(1103));
    }

    [Fact]
    public async Task CloseWithoutIssuance_AdminOnly_ReasonRequired_TaggedClosed_Undo()
    {
        var erp = await Stage1Async();
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var req = new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103, Reason = "کالا در شعبه مصرف نشد" };

        Assert.Equal(403, (await Refused(() => svc.CloseSalesItemAsync(Clerk(), req))).StatusCode);
        Assert.Equal("reason_required", (await Refused(() => svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103, Reason = "  " }))).Code);
        Assert.Equal("nothing_remaining", (await Refused(() => svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1101, Reason = "x" }))).Code);
        Assert.Equal(404, (await Refused(() => svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 777, Reason = "x" }))).StatusCode);

        var closed = await svc.CloseSalesItemAsync(Admin(), req);
        var cl = Assert.Single(closed.State!.Closures);
        Assert.Equal((1103, 6m, "کالا در شعبه مصرف نشد", "boss"), (cl.ItemId, cl.ClosedQty, cl.Reason, cl.ClosedBy));
        Assert.Equal(1102, Assert.Single(closed.State.ShortItems).ItemId);
        Assert.Equal("already_closed", (await Refused(() => svc.CloseSalesItemAsync(Admin(), req))).Code);

        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        var c = p.Items.Single(i => i.ItemId == 1103);
        Assert.Equal((0m, 6m, 0m, "closed", "بسته بدون حواله"), (c.RemainingQty, c.ClosedQty, c.MissingQty, c.Status, c.StatusLabel));
        Assert.Equal(1, p.ShortItemCount);

        // محاسبه: «بدون حواله» همان ۶ و برچسب «بسته بدون حواله»
        var comp = await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var line = comp.State!.Lines.Single(l => l.ItemId == 1103);
        Assert.Equal(6m, line.NotIssuedQty);
        Assert.Equal("بسته بدون حواله", line.NotIssuedTag);
        Assert.Equal("ناقص", comp.State.Lines.Single(l => l.ItemId == 1102).NotIssuedTag);

        // برگرداندن: فقط ادمین کل؛ کالا دوباره «ناقص»؛ ردیف تاریخچه می‌ماند
        Assert.Equal(403, (await Refused(() => svc.UndoCloseSalesItemAsync(Clerk(), new UndoCloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103 }))).StatusCode);
        var undone = await svc.UndoCloseSalesItemAsync(Admin(), new UndoCloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103 });
        Assert.Empty(undone.State!.Closures);
        Assert.Equal(2, undone.State.ShortItems.Count);
        Assert.Equal("بدون حواله", undone.State.Lines.Single(l => l.ItemId == 1103).NotIssuedTag);
        Assert.Equal("not_closed", (await Refused(() => svc.UndoCloseSalesItemAsync(Admin(), new UndoCloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103 }))).Code);
        using (var check = NewDb()) Assert.True(check.ConsumptionVarianceItemClosures.Single().Undone);

        // روز بسته: بستن و برگرداندن ۴۰۹
        await svc.CloseSalesItemAsync(Admin(), req);
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        await svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("day_closed", (await Refused(() => svc.UndoCloseSalesItemAsync(Admin(), new UndoCloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103 }))).Code);
        Assert.Equal("day_closed", (await Refused(() => svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1102, Reason = "x" }))).Code);
        Assert.Single(erp.Posts); // «بستن بدون حواله» هیچ تماس نوشتنی ERP ندارد
    }

    [Fact]
    public async Task OverIssueGuard_StaleView_NeverBeyondRemaining()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(5m, 0m);
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var old = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(4m, Assert.Single(old.StageLines).Qty);

        // ۱) نمای کهنه: بعد از پیش‌نمایش، ادمین B را بست → هش دیگر نمی‌خواند
        await svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1102, Reason = "x" });
        var stale = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = old.LinesHash, StageNo = 2 }));
        Assert.Equal((409, "stale_view"), (stale.StatusCode, stale.Code));
        await svc.UndoCloseSalesItemAsync(Admin(), new UndoCloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1102 });

        // ۲) تغییر هم‌زمان بین بررسی هش و گرفتن مرحله: بررسی دوباره‌ی داخل تراکنش، بیش از باقی‌مانده را رد می‌کند
        var dayId = db.ConsumptionVarianceDays.AsNoTracking().Single().Id;
        var armed = true;
        erp.Extra = path =>
        {
            if (armed && path.StartsWith("inventory-items?FacilityId=", StringComparison.Ordinal))
            {
                armed = false;
                using var other = NewDb();
                other.ConsumptionVarianceItemClosures.Add(new ConsumptionVarianceItemClosure { ConsumptionVarianceDayId = dayId, ItemId = 1102, ItemName = "ماده 102", UnitId = 8, ClosedQty = 4m, Reason = "هم‌زمان" });
                other.SaveChanges();
            }
            return null;
        };
        var race = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = old.LinesHash, StageNo = 2 }));
        Assert.Equal((409, "stale_view"), (race.StatusCode, race.Code));
        Assert.Single(erp.Posts); // هیچ POST تازه
        using (var check = NewDb()) Assert.Single(check.ConsumptionVarianceIssuances);

        // ۳) شماره‌ی مرحله‌ی کهنه (مرحله‌ی ۱ دوباره) = ۴۰۹
        Assert.Equal("stale_view", (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = old.LinesHash, StageNo = 1 }))).Code);
    }

    [Fact]
    public async Task InFlight_PostedStage_BlocksNextStage_CloseDay_AndClosure_AggregationShowsPosted()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(5m, 0m);
        erp.Found = new object[] { new { id = 9002, referenceNo = "SI-2", status = 1 } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-2" }));
        erp.PutResults.Enqueue(Json(new { succeeded = false, error = new { message = "قفل" } }));
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.Equal("accept_refused", (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, StageNo = 2 }))).Code);

        var state = await svc.GetStateAsync(Clerk(), Fid, D);
        Assert.Equal(2, state.InFlightStageNo);
        Assert.Equal("posted", state.SalesIssuanceStatus);
        Assert.Null(state.ComputedAt); // ثبت مرحله محاسبه را بی‌اعتبار کرد

        var next = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = "x", StageNo = 3 }));
        Assert.Equal((409, "stage_in_flight"), (next.StatusCode, next.Code));
        Assert.Equal("stage_in_flight", (await Refused(() => svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }))).Code);
        Assert.Equal("stage_in_flight", (await Refused(() => svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103, Reason = "x" }))).Code);
        var inFlightPreview = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.True(inFlightPreview.StageInFlight);
        Assert.Equal(2, inFlightPreview.StageNo);
        Assert.True(inFlightPreview.CanPost); // فقط تأیید
        Assert.Single(erp.Posts.Skip(1));

        // هش ردیف‌های مرحله‌ی دیگری (نمای کهنه) بدون شماره‌ی مرحله: نه تأیید بی‌صدا، نه POST
        var putsBefore = erp.Puts.Count;
        var wrongView = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.Items.Count + "-old-hash" }));
        Assert.Equal((409, "stale_view"), (wrongView.StatusCode, wrongView.Code));
        Assert.Equal(putsBefore, erp.Puts.Count);
        Assert.Equal(2, erp.Posts.Count);

        // جمع‌بندی ادمین از خلاصه‌ی روز: posted و پرچم‌دار
        var agg = ConsumptionVarianceAggregationService.Build(new[] { Fid }, D, D, NewDb().ConsumptionVarianceDays.Include(d => d.Lines).AsNoTracking().ToList());
        var aggDay = agg.Branches.Single().Days.Single();
        Assert.Equal("posted", aggDay.SalesIssuanceStatus);
        Assert.True(aggDay.IssuanceFlagged);

        // تأیید همان مرحله (بدون POST تازه) → issued
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        var ok = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, StageNo = 2 });
        Assert.Equal("issued", ok.State!.SalesIssuanceStatus);
        Assert.Equal(2, erp.Posts.Count);
        agg = ConsumptionVarianceAggregationService.Build(new[] { Fid }, D, D, NewDb().ConsumptionVarianceDays.Include(d => d.Lines).AsNoTracking().ToList());
        Assert.Equal("issued", agg.Branches.Single().Days.Single().SalesIssuanceStatus);
        Assert.Equal(1, agg.Branches.Single().IssuedDays);
    }

    [Fact]
    public async Task Stage2_Timeout_Unknown_CheckFindsOnlyItsOwnStageDocument()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(5m, 0m);
        erp.PostResults.Enqueue(() => throw new TaskCanceledException("timeout"));
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, StageNo = 2 }));
        Assert.Equal("unknown", (await svc.GetStateAsync(Clerk(), Fid, D)).SalesIssuanceStatus);
        Assert.Equal("outcome_unknown", (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D }))).Code);

        // پیش‌نمایش: کالای مرحله‌ی نامشخص «در جریان» (نه «ناقص») و در شمار ناقص‌ها نیست
        var during = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.Equal(("inflight", "در جریان"), (during.Items.Single(i => i.ItemId == 1102).Status, during.Items.Single(i => i.ItemId == 1102).StatusLabel));
        Assert.Equal("short", during.Items.Single(i => i.ItemId == 1103).Status);
        Assert.Equal(1, during.ShortItemCount);

        // محاسبه هنوز مجاز است (مرحله‌ی ۱ تأیید شده) و هشدار مرحله‌ی در جریان
        var comp = await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Contains(comp.Warnings, w => w.Contains("مرحله‌ی 2"));

        erp.SalesIssuances = new object[]
        {
            new { id = 9001, referenceNo = "SI-1", status = 2, purpose = 9, description = ConsumptionVarianceService.StageDescription(1), items = Array.Empty<object>() },
            // سند آزاد (پذیرفته‌نشده) با توضیحات مرحله‌ی ۱: مرحله‌ی ۲ نباید آن را بپذیرد
            new { id = 9050, referenceNo = "SI-X", status = 1, purpose = 9, description = ConsumptionVarianceService.StageDescription(1),
                  items = new object[] { new { productFeatureApplicabilityId = 1103, qty = 6m, unitId = 8 } } },
            new { id = 9002, referenceNo = "SI-2", status = 1, purpose = 9, description = ConsumptionVarianceService.StageDescription(2),
                  items = new object[] { new { productFeatureApplicabilityId = 1102, qty = 4m, unitId = 8 } } }
        };
        erp.Found = new object[] { new { id = 9002, referenceNo = "SI-2", status = 1 } };
        var found = await svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D });
        Assert.Equal("posted", found.State!.SalesIssuanceStatus);
        Assert.Empty(found.Warnings);
        Assert.Equal(("SI-1", "issued"), (found.State.Stages[0].ReferenceNo, found.State.Stages[0].Status));
        Assert.Equal(("SI-2", "posted"), (found.State.Stages[1].ReferenceNo, found.State.Stages[1].Status));
        Assert.DoesNotContain(found.State.Stages, s => s.ReferenceNo == "SI-X");
        using (var check = NewDb()) Assert.Equal(9002, check.ConsumptionVarianceIssuances.Single(s => s.StageNo == 2).ErpId);
        Assert.Equal(2, erp.Posts.Count);
    }

    [Fact]
    public async Task NothingToIssue_AllRemainingWithoutStock_ButtonBlockedWithMessage()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(0m, 0m);
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.False(p.CanPost);
        Assert.Equal(ConsumptionVarianceService.NothingInStockMessage, p.BlockReason);
        Assert.Empty(p.StageLines);
        Assert.Equal(2, p.ShortItemCount);
        var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, StageNo = 2 }));
        Assert.Equal((400, "nothing_to_post"), (ex.StatusCode, ex.Code));
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task Compute_RefusedUntilAStageIsIssued()
    {
        SeedDay(SalesIssuanceStatus.Unknown, DateTime.UtcNow.AddMinutes(-20), "SI-1",
            JsonSerializer.Serialize(new[] { new SalesIssuanceLineDto { ItemId = 1101, ItemName = "ماده 101", UnitId = 8, Qty = 1m } }));
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, VarianceErp(), Pasta60()).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
        Assert.Equal("sales_unresolved", ex.Code);
    }

    [Fact]
    public async Task LegacyDay_AppearsAsStage1_TotalsCorrect()
    {
        SeedIssuedDay(8);
        using var db = NewDb();
        var svc = Svc(db, VarianceErp(), Pasta60());
        var st = await svc.GetStateAsync(Clerk(), Fid, D);
        var stage = Assert.Single(st.Stages);
        Assert.Equal((1, "issued", "SI-1", 1), (stage.StageNo, stage.Status, stage.ReferenceNo, stage.LineCount));
        Assert.Empty(st.ShortItems);
        Assert.Equal(2, st.NextStageNo);

        var r = await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var line = r.State!.Lines.Single(l => l.ItemId == 1101);
        Assert.Equal((8m, 8m, 0m), (line.RequiredSalesQty!.Value, line.IssuedSalesQty!.Value, line.NotIssuedQty!.Value));
        Assert.Equal(2m, line.IssuancesQty); // SI-1 (id 9001) کنار رفت
        Assert.Equal(0, r.NotIssuedCount);
        using var check = NewDb();
        var row = check.ConsumptionVarianceIssuances.Single();
        Assert.Equal((9001, "SI-1", SalesIssuanceStatus.Issued), (row.ErpId!.Value, row.ReferenceNo!, row.Status));
    }

    [Fact]
    public void LegacyMigration_CopiesOldIssuanceToStage1_SameMappingAsService_Idempotent()
    {
        using (var seed = NewDb())
        {
            seed.ConsumptionVarianceDays.Add(new ConsumptionVarianceDay
            {
                FacilityId = Fid, Date = D, SalesIssuanceStatus = SalesIssuanceStatus.Issued, SalesIssuanceErpId = 9001, SalesIssuanceReferenceNo = "SI-1",
                SalesLinesJson = "[{\"ItemId\":1101,\"Qty\":8}]", SalesLinesHash = "h1", SalesIssuanceByUserId = 7,
                SalesIssuanceAt = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc), SalesIssuanceUpdatedAt = new DateTime(2026, 11, 20, 19, 0, 0, DateTimeKind.Utc)
            });
            seed.ConsumptionVarianceDays.Add(new ConsumptionVarianceDay { FacilityId = Fid, Date = D.AddDays(-1), SalesIssuanceStatus = SalesIssuanceStatus.Posted, SalesIssuanceReferenceNo = "SI-0" });
            seed.ConsumptionVarianceDays.Add(new ConsumptionVarianceDay { FacilityId = Fid, Date = D.AddDays(-2) }); // None: کپی نمی‌شود
            seed.SaveChanges();
        }
        var sql = NSShemroonPricingApp.Migrations.Branch.ConsumptionVarianceIssuanceStages.LegacyStageCopySql.Replace("[branch].", "", StringComparison.Ordinal);
        Assert.Contains("[branch].[ConsumptionVarianceIssuances]", NSShemroonPricingApp.Migrations.Branch.ConsumptionVarianceIssuanceStages.LegacyStageCopySql);
        for (var i = 0; i < 2; i++)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        using var db = NewDb();
        var rows = db.ConsumptionVarianceIssuances.AsNoTracking().OrderBy(x => x.ConsumptionVarianceDayId).ToList();
        Assert.Equal(2, rows.Count); // تکرار بی‌اثر؛ روز None کپی نشد
        Assert.All(rows, r => Assert.Equal(1, r.StageNo));
        var days = db.ConsumptionVarianceDays.AsNoTracking().ToDictionary(d => d.Id);
        foreach (var r in rows)
        {
            var expected = ConsumptionVarianceService.LegacyStage(days[r.ConsumptionVarianceDayId]);
            Assert.Equal((expected.Status, expected.ErpId, expected.ReferenceNo, expected.LinesJson, expected.LinesHash, expected.CreatedByUserId, expected.AcceptedByUserId),
                         (r.Status, r.ErpId, r.ReferenceNo, r.LinesJson, r.LinesHash, r.CreatedByUserId, r.AcceptedByUserId));
            Assert.Equal(expected.UpdatedAt, r.UpdatedAt);
            Assert.Equal(expected.AcceptedAt, r.AcceptedAt);
        }
        Assert.Equal(7, rows[0].AcceptedByUserId);
    }

    [Fact]
    public async Task CloseDay_WithShortItems_Allowed_MessageListsThem()
    {
        var erp = await Stage1Async();
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var closed = await svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("closed", closed.State!.DayStatus);
        Assert.Contains("ناقص", closed.Message);
        Assert.Equal(2, closed.State.ShortItems.Count);
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.False(p.CanPost);
        Assert.Equal(ConsumptionVarianceService.DayClosedMessage, p.BlockReason);
    }

    [Fact]
    public async Task PreviewExcel_StageColumns()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(3m, 0m);
        using var db = NewDb();
        var (content, _) = await Svc(db, erp, Pasta60()).ExportPreviewExcelAsync(Clerk(), Fid, D);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(content));
        var sheet = wb.Worksheet(1);
        var cells = sheet.CellsUsed().Select(c => c.GetString()).ToList();
        foreach (var label in new[] { "صادرشده", "بسته بدون حواله", "باقی‌مانده", "این مرحله", "وضعیت مرحله", "مرحله", "تعداد کالای ناقص" })
            Assert.Contains(label, cells);
        var b = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "ماده 102");
        Assert.Equal((2m, 4m, 3m), (b.Cell(7).GetValue<decimal>(), b.Cell(9).GetValue<decimal>(), b.Cell(10).GetValue<decimal>()));
        Assert.StartsWith("ناقص", b.Cell(11).GetString());
    }

    [Fact]
    public void Ui_StagedIssuance_ColumnsButtonsAndTags()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "variance.html"));
        foreach (var t in new[] { "مصرف طبق فروش", "صادرشده", "باقی‌مانده", "این مرحله", "وضعیت", "صدور حواله‌ی مرحله‌ی", "بستن بدون حواله", "ناقص",
                                  "حواله‌ی فروش صادرشده", "بدون حواله", "/sales-issuance/close-item", "/sales-issuance/undo-close-item", "stageNo",
                                  "shortItems", "notIssuedItemCount", "stagesBox",
                                  // تثبیت مصرف بدون حواله، برچسب‌ها و یادداشت «صادرشده»
                                  "freezeBtn", "تثبیت مصرف بدون حواله", "/sales-issuance/freeze", "requiredHash", "در جریان",
                                  "«صادرشده» مرحله‌های ثبت‌شده‌ی در انتظار تأیید (Posted) را هم دارد",
                                  // عبارت‌های فعال/غیرفعال دکمه‌ها و تأیید بستن روز
                                  "var canPost = !closed && (stagePosted || (!inFlight && S.preview && !S.preview.stageInFlight && S.preview.canPost));",
                                  "var canFreeze = !closed && !inFlight && !st.requiredFrozen && !!(S.preview && S.preview.canFreeze);",
                                  "$('closeBtn').disabled = S.busy || closed || !st.computedAt || st.inFlightStageNo != null;",
                                  "var shorts = st.shortItems || [];",
                                  "var canClose = st.isAdmin && st.dayStatus === 'open' && st.inFlightStageNo == null && !!st.requiredFrozen;" })
            Assert.Contains(t, page);
        Assert.DoesNotContain("\r", page);
        var claude = File.ReadAllText(Path.Combine(Root(), "CLAUDE.md"));
        Assert.Contains("staged: several per branch per day", claude);
        var deploy = File.ReadAllText(Path.Combine(Root(), "DEPLOY.md"));
        Assert.Contains("ConsumptionVarianceIssuanceStages", deploy);
        Assert.Contains("ConsumptionVarianceErpStockBasis", deploy);
    }

    // ------------------------------------------------------------------ یافته‌های بازبینی و تصمیم‌های کاربر (۲۰۲۶-۱۱-۲۳)

    /// <summary>
    /// تصمیم (A): مرحله‌ی ۱ بدون هیچ موجودی ⇒ «تثبیت مصرف بدون حواله» (بدون نوشتن ERP)؛ بعد محاسبه، «بستن بدون حواله» و مرحله‌ی بعد ممکن‌اند.
    /// </summary>
    [Fact]
    public async Task Freeze_NothingInStock_FreezesWithoutErpWrite_ThenComputeClosureAndStage1()
    {
        var erp = new FakeErp { CurrentStock = StageStock(2m, 0m) };
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());

        // موجودی دارد: دکمه خاموش و سرور ۴۰۹
        var withStock = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.False(withStock.CanFreeze);
        Assert.Equal("stock_available", (await Refused(() => svc.FreezeRequiredSalesAsync(Clerk(), new FreezeRequiredSalesRequest { FacilityId = Fid, Date = D, RequiredHash = withStock.RequiredHash }))).Code);

        erp.CurrentStock = Array.Empty<object>();
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.False(p.CanPost);
        Assert.True(p.CanFreeze);
        Assert.Equal(ConsumptionVarianceService.NothingInStockMessage, p.BlockReason);
        Assert.Equal(ConsumptionVarianceExplosion.Hash(p.Lines), p.RequiredHash);
        Assert.Equal("stale_view", (await Refused(() => svc.FreezeRequiredSalesAsync(Clerk(), new FreezeRequiredSalesRequest { FacilityId = Fid, Date = D, RequiredHash = "old" }))).Code);

        var frozen = await svc.FreezeRequiredSalesAsync(Clerk(), new FreezeRequiredSalesRequest { FacilityId = Fid, Date = D, RequiredHash = p.RequiredHash });
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
        var st = frozen.State!;
        Assert.True(st.RequiredFrozen);
        Assert.NotNull(st.SalesLinesFrozenAt);
        Assert.Equal("clerk", st.SalesLinesFrozenBy);
        Assert.Equal("none", st.SalesIssuanceStatus);
        Assert.Empty(st.Stages);
        Assert.Equal(11, st.ShortItems.Count);
        Assert.Equal("already_frozen", (await Refused(() => svc.FreezeRequiredSalesAsync(Clerk(), new FreezeRequiredSalesRequest { FacilityId = Fid, Date = D, RequiredHash = p.RequiredHash }))).Code);
        Assert.Equal("sales_locked", (await Refused(() => svc.FetchSalesAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }))).Code);
        var locked = await svc.PreviewAsync(Clerk(), Fid, D);
        Assert.True(locked.Locked);
        Assert.False(locked.CanFreeze);
        Assert.Equal(1, locked.StageNo);

        // محاسبه بدون هیچ مرحله‌ی Issued مجاز است؛ همه «بدون حواله»
        var comp = await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal(11, comp.NotIssuedCount);
        Assert.All(comp.State!.Lines.Where(l => l.RequiredSalesQty > 0), l => Assert.Equal("بدون حواله", l.NotIssuedTag));

        // «بستن بدون حواله» بعد از تثبیت
        await svc.CloseSalesItemAsync(Admin(), new CloseSalesItemRequest { FacilityId = Fid, Date = D, ItemId = 1103, Reason = "مصرف نشد" });

        // بعد از رسید: مرحله‌ی ۱ از همان مصرف یخ‌زده (بدون شکستن دوباره‌ی BOM)؛ رد صریح ERP مصرف یخ‌زده را آزاد نمی‌کند
        erp.CurrentStock = StageStock(2m, 0m);
        var bomsBefore = erp.Gets.Count(g => g.StartsWith("boms/", StringComparison.Ordinal));
        var s1 = await svc.PreviewAsync(Clerk(), Fid, D);
        erp.PostResults.Enqueue(Json(new { succeeded = false, error = new { message = "قفل" } }));
        Assert.Equal("erp_refused", (await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = s1.LinesHash, StageNo = 1 }))).Code);
        using (var check = NewDb())
        {
            var d = check.ConsumptionVarianceDays.Single();
            Assert.NotNull(d.SalesLinesFrozenAt);
            Assert.Equal(11, ConsumptionVarianceService.ReadLines(d.SalesLinesJson).Count);
            Assert.Empty(check.ConsumptionVarianceIssuances);
        }
        erp.Found = new object[] { new { id = 9001, referenceNo = "SI-1", status = 1 } };
        erp.PostResults.Enqueue(Json(new { succeeded = true, result = "SI-1" }));
        erp.PutResults.Enqueue(Json(new { succeeded = true }));
        var posted = await svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = s1.LinesHash, StageNo = 1 });
        Assert.Equal(bomsBefore, erp.Gets.Count(g => g.StartsWith("boms/", StringComparison.Ordinal)));
        var body = LastBody(erp);
        Assert.Equal(2m, BodyQty(body, 1102));
        Assert.Null(BodyQty(body, 1103));
        Assert.Equal(1102, Assert.Single(posted.State!.ShortItems).ItemId); // ۱۱۰۳ بسته، ۱۱۰۲ ناقص
    }

    /// <summary>یافته‌ی ۱: مرحله‌ها وسط محاسبه عوض شدند ⇒ ۴۰۹ recompute_needed و هیچ snapshot؛ تغییر بعد از محاسبه ⇒ بستن روز ۴۰۹.</summary>
    [Fact]
    public async Task Compute_StageChangedDuringCompute_RecomputeNeeded_AndCloseDayComparesFingerprint()
    {
        var erp = await Stage1Async();
        var armed = true;
        erp.Extra = path =>
        {
            if (armed && path.StartsWith("receipts?", StringComparison.Ordinal))
            {
                armed = false;
                using var other = NewDb();
                var s = other.ConsumptionVarianceIssuances.Single();
                s.ErpId = 9999; // پذیرفتن هم‌زمان سند دیگری برای همان مرحله
                other.SaveChanges();
            }
            return null;
        };
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var race = await Refused(() => svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }));
        Assert.Equal((409, "recompute_needed"), (race.StatusCode, race.Code));
        using (var check = NewDb())
        {
            Assert.Null(check.ConsumptionVarianceDays.Single().ComputedAt);
            Assert.Empty(check.ConsumptionVarianceLines);
        }

        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        using (var other = NewDb())
        {
            var s = other.ConsumptionVarianceIssuances.Single();
            s.LinesHash = "changed-after-compute"; // ردیف‌های مرحله بعد از محاسبه عوض شد (بدون هم‌گام‌سازی خلاصه)
            other.SaveChanges();
        }
        Assert.Equal("recompute_needed", (await Refused(() => svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D }))).Code);
        await svc.ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        Assert.Equal("closed", (await svc.CloseDayAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D })).State!.DayStatus);
    }

    /// <summary>SQL حذف مرحله را می‌شکند (شبیه خطای پایگاه داده وسط آزادسازی).</summary>
    private sealed class FailStageDeleteHook : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public bool Armed;
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && command.CommandText.Contains("DELETE", StringComparison.OrdinalIgnoreCase) && command.CommandText.Contains("ConsumptionVarianceIssuances", StringComparison.Ordinal))
                throw new InvalidOperationException("db down (test)");
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>
    /// یافته‌ی ۲: آزادسازی (حذف + هم‌گام‌سازی) یک تراکنش زیر قفل روز؛ خطای آن هرگز ۵۰۰ نیست (همان ۴۰۰ erp_refused) و حالت میانی نمی‌ماند
    /// (مرحله Pending و خلاصه Pending، هم‌خوان؛ هیچ مرحله‌ی ۱ شبح). آزادسازی موفق هم مرحله‌ی شبح نمی‌سازد.
    /// </summary>
    [Fact]
    public async Task Release_IsAtomic_FailureStays400_NoPhantomStage()
    {
        var hook = new FailStageDeleteHook();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Json(new { succeeded = false, error = new { message = "قفل" } }));
        using (var ctx = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).AddInterceptors(hook).Options))
        {
            var svc = Svc(ctx, erp, PastaSold(10, "اسنپ فود", 1));
            var p = await svc.PreviewAsync(Clerk(), Fid, D);
            hook.Armed = true;
            var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, RequiredHash = p.RequiredHash }));
            Assert.Equal((400, "erp_refused"), (ex.StatusCode, ex.Code));
            hook.Armed = false;
        }
        using (var check = NewDb())
        {
            var stage = check.ConsumptionVarianceIssuances.Single();
            Assert.Equal(SalesIssuanceStatus.Pending, stage.Status); // آزاد نشد ولی هم‌خوان: ثبت دوباره بسته تا «بررسی»
            Assert.Equal(SalesIssuanceStatus.Pending, check.ConsumptionVarianceDays.Single().SalesIssuanceStatus);
            check.ConsumptionVarianceIssuances.Remove(stage);
            check.SaveChanges();
        }

        // آزادسازی موفق: مرحله و خلاصه با هم؛ وضعیت روز بعدش مرحله‌ی شبح نمی‌سازد
        using (var reset = NewDb())
        {
            var d = reset.ConsumptionVarianceDays.Single();
            d.SalesIssuanceStatus = SalesIssuanceStatus.None; d.SalesLinesJson = null; d.SalesLinesHash = null; d.SkippedJson = null;
            reset.SaveChanges();
        }
        erp.PostResults.Enqueue(Json(new { succeeded = false, error = new { message = "قفل" } }));
        using var db = NewDb();
        var svc2 = Svc(db, erp, PastaSold(10, "اسنپ فود", 1));
        var p2 = await svc2.PreviewAsync(Clerk(), Fid, D);
        Assert.Equal("erp_refused", (await Refused(() => svc2.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p2.LinesHash }))).Code);
        var st = await svc2.GetStateAsync(Clerk(), Fid, D);
        Assert.Equal("none", st.SalesIssuanceStatus);
        Assert.Empty(st.Stages);
        using var after = NewDb();
        Assert.Empty(after.ConsumptionVarianceIssuances);
        Assert.Null(after.ConsumptionVarianceDays.Single().SalesLinesJson);
    }

    /// <summary>یافته‌ی ۳: فروش کالایی که در مرحله‌ی ۱ موجودی ندارد بین پیش‌نمایش و ثبت عوض شد ⇒ هش ردیف‌ها همان، requiredHash نه ⇒ ۴۰۹.</summary>
    [Fact]
    public async Task Stage1_RequiredHashBindsPreview_NoStockItemSalesChanged_StaleView()
    {
        var erp = new FakeErp { CurrentStock = new[] { Stock(1101, 1m, 8) } };
        using var db = NewDb();
        var p = await Svc(db, erp, Pasta60()).PreviewAsync(Clerk(), Fid, D);
        Assert.Equal((1101, 1m), (Assert.Single(p.StageLines).ItemId, p.StageLines[0].Qty));

        var later = Svc(db, erp, PastaSold(120, "اسنپ فود", 1)); // فروش بیشتر: ۱۱۰۱ باز هم ۱ (سقف موجودی)، بقیه بی‌موجودی
        var ex = await Refused(() => later.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, RequiredHash = p.RequiredHash, StageNo = 1 }));
        Assert.Equal((409, "stale_view"), (ex.StatusCode, ex.Code));
        Assert.Empty(erp.Posts);
        using var check = NewDb();
        Assert.Empty(check.ConsumptionVarianceIssuances);
    }

    /// <summary>یافته‌ی ۱۵: محاسبه بعد از تأیید مرحله‌ی ۲ هر دو حواله‌ی فروش (SI-1 و SI-2) را از «حواله‌های خروج» کنار می‌گذارد.</summary>
    [Fact]
    public async Task Compute_AfterStage2Issued_ExcludesBothStageIssuances()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(5m, 0m);
        await PostStageAsync(erp, "SI-2", 9002);
        erp.Issuances = new object[]
        {
            new { id = 7000, status = 2, referenceNo = "W-1", purpose = 2, purposeTitle = "ضایعات", items = new object[] { new { productFeatureApplicabilityId = 1102, qty = 1m, unitId = 8 } } },
            new { id = 9001, status = 2, referenceNo = "SI-1", purpose = 9, items = new object[] { new { productFeatureApplicabilityId = 1102, qty = 2m, unitId = 8 } } },
            new { id = 9002, status = 2, referenceNo = "SI-2", purpose = 9, items = new object[] { new { productFeatureApplicabilityId = 1102, qty = 4m, unitId = 8 } } }
        };
        using var db = NewDb();
        var r = await Svc(db, erp, Pasta60()).ComputeAsync(Clerk(), new ConsumptionVarianceDayRequest { FacilityId = Fid, Date = D });
        var b = r.State!.Lines.Single(l => l.ItemId == 1102);
        Assert.Equal(1m, b.IssuancesQty);
        Assert.Equal((6m, 6m, 0m), (b.SalesQty, b.IssuedSalesQty!.Value, b.NotIssuedQty!.Value));
        Assert.Null(b.NotIssuedTag);
        Assert.Equal(1, r.NotIssuedCount); // فقط ۱۱۰۳
    }

    /// <summary>یافته‌ی ۱۵: رد صریح ERP روی مرحله‌ی ۲ مصرف یخ‌زده را نگه می‌دارد و به مرحله‌ی ۱ دست نمی‌زند.</summary>
    [Fact]
    public async Task Stage2_DefiniteRefusal_KeepsFrozenRequired_Stage1Untouched()
    {
        var erp = await Stage1Async();
        string requiredBefore;
        ConsumptionVarianceIssuance stage1Before;
        using (var b = NewDb())
        {
            requiredBefore = b.ConsumptionVarianceDays.Single().SalesLinesJson!;
            stage1Before = b.ConsumptionVarianceIssuances.AsNoTracking().Single();
        }
        erp.CurrentStock = StageStock(5m, 0m);
        erp.PostResults.Enqueue(() => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("Bad Request", 400,
            JsonSerializer.Serialize(new { succeeded = false, error = new { message = "انبار قفل است" } })));
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        var ex = await Refused(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, StageNo = 2 }));
        Assert.Equal((400, "erp_refused"), (ex.StatusCode, ex.Code));
        using var check = NewDb();
        var day = check.ConsumptionVarianceDays.Single();
        Assert.Equal(requiredBefore, day.SalesLinesJson);
        Assert.Equal(SalesIssuanceStatus.Issued, day.SalesIssuanceStatus);
        Assert.Equal("SI-1", day.SalesIssuanceReferenceNo);
        var s1 = check.ConsumptionVarianceIssuances.Single();
        Assert.Equal((stage1Before.Id, stage1Before.Status, stage1Before.LinesJson, stage1Before.ErpId), (s1.Id, s1.Status, s1.LinesJson, s1.ErpId));
        Assert.Equal(2, (await svc.PreviewAsync(Clerk(), Fid, D)).StageNo);
    }

    /// <summary>یافته‌های ۱۱ و ۱۳: پذیرفتن ردیف‌های ERP با واحد دیگر یا بیش از مصرف ⇒ هشدار با نام کالا.</summary>
    [Fact]
    public async Task Check_AdoptedErpLines_OtherUnitAndOverRequired_WarnWithItemNames()
    {
        var erp = await Stage1Async();
        erp.CurrentStock = StageStock(5m, 0m);
        erp.PostResults.Enqueue(() => throw new TaskCanceledException("timeout"));
        using var db = NewDb();
        var svc = Svc(db, erp, Pasta60());
        var p = await svc.PreviewAsync(Clerk(), Fid, D);
        await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => svc.PostSalesIssuanceAsync(Clerk(), new PostSalesIssuanceRequest { FacilityId = Fid, Date = D, LinesHash = p.LinesHash, StageNo = 2 }));
        erp.SalesIssuances = new object[]
        {
            new { id = 9002, referenceNo = "SI-2", status = 2, purpose = 9, description = ConsumptionVarianceService.StageDescription(2),
                  items = new object[]
                  {
                      new { productFeatureApplicabilityId = 1102, qty = 9m, unitId = 8, productFeatureApplicabilityTitle = "ماده 102" },
                      new { productFeatureApplicabilityId = 1104, qty = 1000m, unitId = 7, productFeatureApplicabilityTitle = "ماده 104" }
                  } }
        };
        var r = await svc.CheckSalesIssuanceAsync(Clerk(), new CheckSalesIssuanceRequest { FacilityId = Fid, Date = D });
        Assert.Contains(r.Warnings, w => w.Contains("برابر نیست"));
        Assert.Contains(r.Warnings, w => w.Contains("واحد") && w.Contains("ماده 104"));
        Assert.Contains(r.Warnings, w => w.Contains("بیشتر است") && w.Contains("ماده 102"));
        Assert.DoesNotContain(r.Warnings, w => w.Contains("#1102"));
    }
}
