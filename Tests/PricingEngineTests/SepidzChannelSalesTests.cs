using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Infrastructure.Sepidz;
using FakeItems = PricingEngineTests.HifoFoodCostTests.FakeItems;

namespace PricingEngineTests;

/// <summary>
/// فاز A هزینه‌ی کانال: «مرور فروش» سپیدز (فاکتور + ردیف کالا؛ فقط خواندن، سپیدز جعلی) → جدول SepidzItemChannelSales،
/// نگاشت روش فروش → کانال ERP (SepidzChannelMap) و گزارش «فروش کالا به تفکیک کانال».
/// </summary>
public class SepidzChannelSalesTests : IDisposable
{
    private const string BaseUrl = "http://93.118.106.1:44800";
    private const string Password = "pw-secret-۱۲۳";
    private static readonly DateOnly Today = new(2026, 11, 17);
    private static readonly DateOnly D1 = new(2026, 11, 15), D2 = new(2026, 11, 16);

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());
    private readonly int _tajrish;

    public SepidzChannelSalesTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        var t = new Branch { Title = "انبار شعبه تجریش", ErpFacilityId = 11 };
        db.Branches.Add(t);
        db.SaveChanges();
        _tajrish = t.Id;
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, SepidzTitle = "شیکاگو گریل قائم", BranchId = t.Id, Source = SepidzMapSources.Alias },
            new SepidzBranchMap { SepidzBranchId = 1, SepidzTitle = "دفتر مرکزی", Ignored = true, Source = SepidzMapSources.Manual });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    // ======================= «انحراف مصرف روزانه»: دریافت تک‌شعبه و جبران شبانه به تفکیک شعبه =======================

    /// <summary>یک شعبه‌ی نگاشت‌شده‌ی دوم (سپیدز ۵ → نیاوران) با فروش ذخیره‌شده‌ی قبلی در D1.</summary>
    private void AddSecondBranchWithRows()
    {
        using var db = Db();
        var other = new Branch { Title = "انبار شعبه نیاوران", ErpFacilityId = 44 };
        db.Branches.Add(other);
        db.SaveChanges();
        db.SepidzBranchMaps.Add(new SepidzBranchMap { SepidzBranchId = 5, SepidzTitle = "نیاوران", BranchId = other.Id, Source = SepidzMapSources.Manual });
        db.SepidzItemSales.Add(new SepidzItemSale { SaleDate = D1, SepidzBranchId = 5, ItemNumber = 777, ItemTitle = "x", Quantity = 9, FetchedBy = "t" });
        db.SepidzItemChannelSales.Add(new SepidzItemChannelSale { SaleDate = D1, SepidzBranchId = 5, ItemNumber = 777, ItemTitle = "x", SaleMethodTitle = "سالن", Quantity = 9, FetchedBy = "t" });
        db.SaveChanges();
    }

    private static List<int> QueriedBranches(FakeItems fake)
    {
        var list = new List<int>();
        foreach (var c in fake.Calls.Where(c => c.Body != null && c.Body.Contains("BranchIds")))
        {
            var node = JsonNode.Parse(c.Body!);
            var filters = node as JsonArray ?? node?["Filters"] as JsonArray ?? node?["filters"] as JsonArray;
            var f = filters?.FirstOrDefault(x => (string?)x?["Filed"] == "BranchIds");
            if (f?["Value"] is JsonArray ids) list.AddRange(ids.Select(i => (int)i!));
        }
        return list.Distinct().ToList();
    }

    [Fact]
    public async Task FetchBranchesDay_OnlyRequestedBranch_QueriedAndUpserted_OtherBranchRowsStay()
    {
        AddSecondBranchWithRows();
        var fake = SampleDay();
        using var db = Db();
        var s = new SepidzSettingsService(db, _protector);
        Assert.Null(await s.SaveAsync(new SepidzSettingsUpdate { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1, LoginBranchTitle = "دفتر مرکزی" }, "admin"));
        await new SepidzItemSalesService(db, s, new Factory(fake), () => Today).FetchBranchesDayAsync(D1, new[] { 2 }, "clerk", CancellationToken.None);

        var queried = QueriedBranches(fake);
        Assert.NotEmpty(queried);
        Assert.Equal(new List<int> { 2 }, queried);
        using var check = Db();
        Assert.Equal(3, check.SepidzItemSales.Count(x => x.SaleDate == D1 && x.SepidzBranchId == 2));
        Assert.Equal(3, check.SepidzItemChannelSales.Count(x => x.SaleDate == D1 && x.SepidzBranchId == 2));
        // شعبه‌ی دیگر دست نخورد
        Assert.Equal(9m, check.SepidzItemSales.Single(x => x.SepidzBranchId == 5).Quantity);
        Assert.Single(check.SepidzItemChannelSales.Where(x => x.SepidzBranchId == 5));
    }

    [Fact]
    public async Task MissingDays_PerBranch_DayMissingIfAnyMappedBranchLacksRows()
    {
        AddSecondBranchWithRows(); // فقط شعبه‌ی سپیدز ۵ در D1 ردیف دارد؛ شعبه‌ی ۲ (نگاشت‌شده) ندارد
        using var db = Db();
        var svc = new SepidzItemSalesService(db, new SepidzSettingsService(db, _protector), new Factory(new FakeItems()), () => Today);
        Assert.Contains(D1, await svc.MissingDaysAsync(D1, D2));

        db.SepidzItemSales.Add(new SepidzItemSale { SaleDate = D1, SepidzBranchId = 2, ItemNumber = 1, ItemTitle = "y", Quantity = 1, FetchedBy = "t" });
        db.SaveChanges();
        var missing = await svc.MissingDaysAsync(D1, D2);
        Assert.DoesNotContain(D1, missing);  // همه‌ی شعب نگاشت‌شده (غیر «نادیده») ردیف دارند
        Assert.Contains(D2, missing);
    }

    private sealed class Factory : ISepidzClientFactory
    {
        private readonly FakeItems _h;
        public Factory(FakeItems h) => _h = h;
        public ISepidzClient Create(SepidzConnection c) => new SepidzClient(new HttpClient(_h, false), c);
    }

    private static string Day(DateOnly d) => SepidzClient.TehranDayStartUtc(d);

    /// <summary>ردیف «خلاصه فروش به تفکیک کالا»</summary>
    private static object Item(long number, string title, decimal qty, decimal unit, decimal discount = 0) => new
    {
        Number = number, ItemTitle = title, GoodsCode = "G" + number, UnitPrice = unit, TotalPrice = qty * unit, ItemQuantity = qty,
        TotalDiscount = discount, TotalTax = 0m, TotalService = 0m
    };

    private static object Invoice(object code, string method) => new { Code = code, SaleMethodTitle = method, Status = 1, BranchTitle = "قائم" };

    /// <summary>ردیف کالای فاکتور با شکل واقعی (۲۰۲۶-۱۱-۱۷): TotalPrice = فی × مقدار − تخفیف</summary>
    private static object Line(long number, object invoiceCode, decimal qty, decimal unit, decimal discount = 0, decimal tax = 0) => new
    {
        ItemNumber = number, InvoiceCode = invoiceCode, ItemTitle = "کالا " + number, UnitPrice = unit, Quantity = qty, TotalPrice = qty * unit - discount,
        TotalDiscount = discount, TotalTax = tax, TotalService = 0m, BranchTitle = "قائم"
    };

    private async Task<SepidzFetchResult> Fetch(FakeItems fake, DateOnly from, DateOnly to)
    {
        using var db = Db();
        var s = new SepidzSettingsService(db, _protector);
        Assert.Null(await s.SaveAsync(new SepidzSettingsUpdate { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1, LoginBranchTitle = "دفتر مرکزی" }, "admin"));
        return await new SepidzItemSalesService(db, s, new Factory(fake), () => Today).FetchRangeAsync(from, to, "fin", null, CancellationToken.None);
    }

    private async Task<ChannelSalesReport> Report(DateOnly from, DateOnly to, int? branch = null)
    {
        using var db = Db();
        var (r, err) = await new SepidzChannelSalesService(db).ReportAsync(new ChannelSalesQuery { From = from, To = to, BranchId = branch });
        Assert.Null(err);
        return r!;
    }

    /// <summary>روز نمونه: فاکتور ۴۸۲۴ «اسنپ فود» با دو کالا و فاکتور ۴۸۲۵ «سالن» (یک کالا دو بار)</summary>
    private static FakeItems SampleDay()
    {
        var fake = new FakeItems { MaxRowsPerPage = 2 };
        fake.Rows[(Day(D1), 2)] = new() { Item(5021003, "برگر", 1, 2_000_000m), Item(5001009, "سالاد", 1, 1_000_000m, 100_000m), Item(5009001, "کباب", 3, 3_000_000m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(4824, "اسنپ فود"), Invoice(4825, "سالن") };
        fake.Lines[(Day(D1), 2)] = new()
        {
            Line(5021003, 4824, 1, 2_000_000m, tax: 180_000m), Line(5001009, 4824, 1, 1_000_000m, discount: 100_000m),
            Line(5009001, 4825, 2, 3_000_000m), Line(5009001, 4825, 1, 3_000_000m)
        };
        return fake;
    }

    // ======================= جوین، جمع، تطبیق =======================

    [Fact]
    public async Task Acceptance_SnappAndSalon_JoinAggregateParity_ReportUnderMappedChannels()
    {
        var fake = SampleDay();
        var r = await Fetch(fake, D1, D1);

        Assert.Empty(r.Warnings); // تطبیق برقرار، بدون ردیف بی‌فاکتور
        using (var db = Db())
        {
            var rows = db.SepidzItemChannelSales.AsNoTracking().ToList();
            Assert.Equal(3, rows.Count);
            var snapp = rows.Where(x => x.SaleMethodTitle == "اسنپ فود").OrderBy(x => x.ItemNumber).ToList();
            Assert.Equal(new long[] { 5001009, 5021003 }, snapp.Select(x => x.ItemNumber));
            Assert.Equal(900_000m, snapp[0].NetSales); // ناخالص − تخفیف (= TotalPrice ردیف فاکتور)
            Assert.Equal(1_000_000m, snapp[0].GrossTotal); // TotalPrice + TotalDiscount
            Assert.Equal(100_000m, snapp[0].TotalDiscount);
            Assert.Equal(180_000m, snapp[1].TotalTax);
            Assert.Equal("G5021003", snapp[1].GoodsCode); // از خلاصه‌ی کالا وقتی ردیف فاکتور ندارد
            var kabab = Assert.Single(rows, x => x.SaleMethodTitle == "سالن");
            Assert.Equal(3m, kabab.Quantity); // دو ردیف یک کالا → یک ردیف
            Assert.Equal(9_000_000m, kabab.NetSales);
            Assert.Equal("fin", kabab.FetchedBy);
            // جمع‌ها = SepidzItemSales همان روز
            Assert.Equal(db.SepidzItemSales.AsNoTracking().ToList().Sum(x => x.Quantity), rows.Sum(x => x.Quantity));
            Assert.Equal(db.SepidzItemSales.AsNoTracking().ToList().Sum(x => x.NetSales), rows.Sum(x => x.NetSales));
        }

        var rep = await Report(D1, D1);
        Assert.Equal(rep.ItemSalesNet, rep.NetSales);
        Assert.Equal(rep.ItemSalesQuantity, rep.Quantity);
        Assert.Empty(rep.MissingChannelDays);
        var m = rep.Methods.ToDictionary(x => x.Title);
        Assert.Equal(new[] { 1 }, m["اسنپ فود"].Channels);
        Assert.Equal("اسنپ‌فود", m["اسنپ فود"].ChannelLabel);
        Assert.Equal(new[] { 2 }, m["سالن"].Channels);
        Assert.Equal(2, m["اسنپ فود"].Items.Count);
        Assert.Equal(new[] { "اسنپ‌فود", "سالن" }, rep.Groups.Select(g => g.Label));
        Assert.Equal(_tajrish, Assert.Single(rep.BranchOptions).Id);
    }

    [Fact]
    public async Task InvoiceRequests_UseItemSalesFilter_BranchAndNoCancelled_Paged_OnlyAllowedEndpoints()
    {
        var fake = SampleDay();
        await Fetch(fake, D1, D1);
        foreach (var path in new[] { SepidzClient.PathInvoiceSales, SepidzClient.PathInvoiceItemSales })
        {
            var calls = fake.To(path).ToList();
            Assert.NotEmpty(calls);
            Assert.All(calls, c => Assert.Equal("POST", c.Method));
            var body = JsonNode.Parse(calls[0].Body!)!.AsArray();
            Assert.False((bool)body.First(x => (string?)x!["Filed"] == "IncludeCancelled")!["Value"]!);
            Assert.Equal(2, (int)body.First(x => (string?)x!["Filed"] == "BranchIds")!["Value"]!.AsArray()[0]!);
            Assert.Equal(Day(D1), (string?)body.First(x => (string?)x!["Filed"] == "VoucherDate")!["Value"]);
        }
        // ۴ ردیف با صفحه‌ی ۲تایی → دو صفحه (Skip 0 و 2)
        Assert.Equal(new[] { 0, 2 }, fake.To(SepidzClient.PathInvoiceItemSales).Select(c => (int)JsonNode.Parse(c.Body!)!.AsArray()[0]!["Skip"]!));
        Assert.All(fake.Calls, c => Assert.True(SepidzClient.AllowedEndpoints.TryGetValue(c.Path, out var m) && m.Method == c.Method, c.Path));
        Assert.Single(fake.To(SepidzClient.PathLogin));
        Assert.Single(fake.To(SepidzClient.PathLogout));
    }

    [Fact]
    public async Task LineGross_IsUnitPriceTimesQuantity_WhetherOrNotTotalPriceAlreadyHasTheDiscount()
    {
        // واقعی ۲۰۲۶-۱۱-۱۷: تخفیف ردیف از TotalPrice کم شده ولی تخفیف سطح فاکتور نه؛ هر دو در TotalDiscount
        var fake = new FakeItems();
        // + افزودنی (AdditiveAndDescription) که در TotalPrice هست ولی در فی نیست
        fake.Rows[(Day(D1), 2)] = new()
        {
            Item(1, "کباب", 2, 1_000m, discount: 300m),
            new { Number = 2L, ItemTitle = "برگر", UnitPrice = 4_050m, TotalPrice = 4_550m, ItemQuantity = 1m, TotalDiscount = 0m }
        };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "سالن"), Invoice(2, "سالن") };
        fake.Lines[(Day(D1), 2)] = new()
        {
            new { ItemNumber = 1, InvoiceCode = 1, UnitPrice = 1_000m, Quantity = 1m, TotalPrice = 800m, TotalDiscount = 200m },
            new { ItemNumber = 1, InvoiceCode = 2, UnitPrice = 1_000m, Quantity = 1m, TotalPrice = 1_000m, TotalDiscount = 100m },
            new { ItemNumber = 2, InvoiceCode = 2, UnitPrice = 4_050m, Quantity = 1m, TotalPrice = 4_550m, TotalDiscount = 0m }
        };
        Assert.Empty((await Fetch(fake, D1, D1)).Warnings);
        using var db = Db();
        var rows = db.SepidzItemChannelSales.AsNoTracking().OrderBy(x => x.ItemNumber).ToList();
        Assert.Equal(2_000m, rows[0].GrossTotal);
        Assert.Equal(1_700m, rows[0].NetSales);
        Assert.Equal(4_550m, rows[1].NetSales);
    }

    [Fact]
    public void Aggregate_SameItemTwiceInOneMethod_OneRowSummed_InvalidNumbersSkipped()
    {
        var r = SepidzChannelAggregation.Aggregate(
            new[] { new SepidzInvoiceRow { Code = "10", SaleMethodTitle = "سالن" }, new SepidzInvoiceRow { Code = "11", SaleMethodTitle = "سالن" } },
            new[]
            {
                new SepidzInvoiceLineRow { ItemNumber = 7, InvoiceCode = "10", Quantity = 1, GrossTotal = 100 },
                new SepidzInvoiceLineRow { ItemNumber = 7, InvoiceCode = "11", Quantity = 2, GrossTotal = 200, TotalDiscount = 20 },
                new SepidzInvoiceLineRow { ItemNumber = 0, InvoiceCode = "11", Quantity = 5, GrossTotal = 999 }
            });
        var row = Assert.Single(r.Rows);
        Assert.Equal(3m, row.Quantity);
        Assert.Equal(280m, row.NetSales);
        Assert.Equal(1, r.InvalidLines);
        Assert.Equal(0, r.OrphanLines);
    }

    [Fact]
    public async Task Subscribers_MapToChannels4And5_LunchTime_IsNoChannel()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 2, 100m), Item(2, "پاستا", 1, 50m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice("A1", "مشترکین"), Invoice("A2", "ناهار تایم") };
        fake.Lines[(Day(D1), 2)] = new() { Line(1, "A1", 2, 100m), Line(2, "A2", 1, 50m) };
        Assert.Empty((await Fetch(fake, D1, D1)).Warnings);

        var rep = await Report(D1, D1);
        var m = rep.Methods.ToDictionary(x => x.Title);
        Assert.Equal(new[] { 4, 5 }, m["مشترکین"].Channels);
        Assert.Equal("مشترکین + سازمانی", m["مشترکین"].ChannelLabel);
        Assert.Empty(m["ناهار تایم"].Channels);
        Assert.Equal(ErpSalesChannels.NoChannelLabel, m["ناهار تایم"].ChannelLabel);
        // گروه «بدون کانال» آخر است و شمارش دوباره ندارد
        Assert.Equal(new[] { "مشترکین + سازمانی", ErpSalesChannels.NoChannelLabel }, rep.Groups.Select(g => g.Label));
        Assert.Equal(rep.NetSales, rep.Groups.Sum(g => g.NetSales));
    }

    [Fact]
    public async Task OrphanLine_StoredUnderUnknown_WithWarningCount()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 2, 100m), Item(2, "پاستا", 1, 50m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "سالن") };
        fake.Lines[(Day(D1), 2)] = new() { Line(1, 1, 2, 100m), Line(2, 999, 1, 50m) };
        var r = await Fetch(fake, D1, D1);

        var w = Assert.Single(r.Warnings);
        Assert.StartsWith("1 ردیف", w);
        Assert.Contains(SepidzItemChannelSale.UnknownMethod, w);
        using var db = Db();
        var orphan = Assert.Single(db.SepidzItemChannelSales.AsNoTracking().Where(x => x.SaleMethodTitle == SepidzItemChannelSale.UnknownMethod));
        Assert.Equal(2, orphan.ItemNumber);
        var rep = await Report(D1, D1);
        Assert.True(rep.Methods.Single(x => x.Title == SepidzItemChannelSale.UnknownMethod).Unknown);
    }

    [Fact]
    public async Task Refetch_SameDayTwice_NoDuplicates_LatestValues_StaleMethodRemoved()
    {
        var fake = SampleDay();
        await Fetch(fake, D1, D1);
        await Fetch(fake, D1, D1);
        using (var db = Db()) Assert.Equal(3, db.SepidzItemChannelSales.Count());

        // فاکتور اسنپ‌فود باطل شد، کباب در سالن بیشتر شد
        fake.Rows[(Day(D1), 2)] = new() { Item(5009001, "کباب", 4, 3_000_000m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(4825, "سالن") };
        fake.Lines[(Day(D1), 2)] = new() { Line(5009001, 4825, 4, 3_000_000m) };
        Assert.Empty((await Fetch(fake, D1, D1)).Warnings);

        using var check = Db();
        var row = Assert.Single(check.SepidzItemChannelSales.AsNoTracking());
        Assert.Equal(4m, row.Quantity);
        Assert.Equal("سالن", row.SaleMethodTitle);
    }

    [Fact]
    public async Task ParityMismatch_IsAWarning_FetchStillSucceeds()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 3, 100m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "سالن") };
        fake.Lines[(Day(D1), 2)] = new() { Line(1, 1, 2, 100m) }; // یک واحد کم
        var r = await Fetch(fake, D1, D1);

        Assert.Equal(1, r.Days);
        var w = Assert.Single(r.Warnings);
        Assert.Contains("برابر نیست", w);
        Assert.Contains("1405/08/24", w);
        using var db = Db();
        Assert.Single(db.SepidzItemChannelSales.AsNoTracking());
        Assert.Equal(3m, db.SepidzItemSales.AsNoTracking().Single().Quantity);
        var rep = await Report(D1, D1);
        Assert.NotEqual(rep.ItemSalesQuantity, rep.Quantity);
    }

    [Fact]
    public async Task ChannelReportFailure_KeepsItemSales_AndOldChannelRows_WarnsAndListsMissingDay()
    {
        var fake = SampleDay();
        fake.Rows[(Day(D2), 2)] = new() { Item(1, "کباب", 1, 100m) };
        await Fetch(fake, D1, D1);
        fake.FailInvoiceItems[Day(D1)] = 500;
        fake.FailInvoiceItems[Day(D2)] = 500;
        var r = await Fetch(fake, D1, D2);

        Assert.Equal(2, r.Days); // فروش کالا هر دو روز ذخیره شد
        var w = Assert.Single(r.Warnings);
        Assert.Contains("به تفکیک کانال 2 روز دریافت نشد", w);
        using (var db = Db())
        {
            Assert.Equal(3, db.SepidzItemChannelSales.Count(x => x.SaleDate == D1)); // ردیف‌های قبلی دست نخورد
            Assert.True(db.SepidzItemSales.Any(x => x.SaleDate == D2));
        }
        var rep = await Report(D1, D2);
        Assert.Equal(new[] { "2026-11-16" }, rep.MissingChannelDays);
    }

    // ======================= نگاشت =======================

    [Fact]
    public async Task Map_DefaultsWhenUnsaved_NewMethodListedAsUnmapped_SaveRoundTrip()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 1, 100m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "تحویل حضوری") };
        fake.Lines[(Day(D1), 2)] = new() { Line(1, 1, 1, 100m) };
        await Fetch(fake, D1, D1);

        using var db = Db();
        var svc = new SepidzChannelSalesService(db);
        var ui = await svc.GetMapForUiAsync();
        Assert.True(ui.IsDefault);
        Assert.Equal(5, ui.Channels.Count);
        Assert.Equal(new[] { "اسنپ فود", "سالن", "دلینو", "مشترکین", "سالنی رستورانی", "بیرون بر", "ناهار تایم", "تحویل حضوری" }, ui.Methods.Select(m => m.Title));
        var fresh = ui.Methods.Last();
        Assert.True(fresh.Seen); Assert.False(fresh.Configured); Assert.Empty(fresh.Channels);
        Assert.Equal("2026-11-15", fresh.LastSeen);
        Assert.Equal(ErpSalesChannels.NoChannelLabel, (await Report(D1, D1)).Methods.Single().ChannelLabel);

        var cfg = new SepidzChannelMapConfig { Methods = ui.Methods.Select(m => new SepidzChannelMapEntry { Title = m.Title, Channels = m.Channels }).ToList() };
        cfg.Methods.Last().Channels = new() { 2 };
        Assert.Null(await svc.SaveAsyncOk(cfg));
        var after = await svc.GetMapForUiAsync();
        Assert.False(after.IsDefault);
        Assert.Equal("admin", after.UpdatedBy);
        Assert.Equal(new[] { 2 }, after.Methods.Single(m => m.Title == "تحویل حضوری").Channels);
        Assert.Equal(new[] { 2 }, (await Report(D1, D1)).Methods.Single().Channels);
        // یکسان‌سازی ی/ک و فاصله در تطبیق عنوان
        Assert.Equal(new[] { 4, 5 }, (await svc.GetMapAsync()).ChannelsOf("مشتركين"));
    }

    [Theory]
    [InlineData("سالن", 6, "کانال نامعتبر")]
    [InlineData("", 1, "خالی")]
    [InlineData("نامشخص", 1, "نگاشت نمی‌شود")]
    public async Task Map_Validation_RejectsBadInput(string title, int channel, string expected)
    {
        using var db = Db();
        var err = await new SepidzChannelSalesService(db).SaveMapAsync(new SepidzChannelMapConfig { Methods = new() { new() { Title = title, Channels = new() { channel } } } }, "a");
        Assert.Contains(expected, err);
        Assert.False(db.AppSettings.Any(s => s.Key == SepidzChannelMapConfig.SettingKey));
    }

    [Fact]
    public async Task Map_Validation_DuplicateTitles_AndCorruptStoredJsonFallsBackToDefaults()
    {
        using var db = Db();
        var svc = new SepidzChannelSalesService(db);
        var err = await svc.SaveMapAsync(new SepidzChannelMapConfig { Methods = new() { new() { Title = "سالن" }, new() { Title = " سالن " } } }, "a");
        Assert.Contains("تکراری", err);
        db.AppSettings.Add(new AppSetting { Key = SepidzChannelMapConfig.SettingKey, Value = "{not json" });
        db.SaveChanges();
        Assert.Equal(new[] { 1 }, (await svc.GetMapAsync()).ChannelsOf("اسنپ فود"));
        Assert.True((await svc.GetMapForUiAsync()).IsDefault);
    }

    [Fact]
    public async Task Report_BranchFilterAndRangeGuard()
    {
        await Fetch(SampleDay(), D1, D1);
        Assert.Empty((await Report(D1, D1, branch: _tajrish + 99)).Methods);
        Assert.NotEmpty((await Report(D1, D1, branch: _tajrish)).Methods);
        using var db = Db();
        var (r, err) = await new SepidzChannelSalesService(db).ReportAsync(new ChannelSalesQuery { From = D2, To = D1 });
        Assert.Null(r);
        Assert.NotNull(err);
        (r, err) = await new SepidzChannelSalesService(db).ReportAsync(new ChannelSalesQuery { From = D1.AddDays(-400), To = D1 });
        Assert.Null(r);
    }

    // ======================= بازبینی: پارس، صفحه‌بندی، خطای دیتابیس، تعارض کد، نگاشت، شبانه، کنترلر =======================

    [Fact]
    public async Task NegativeQuantity_GrossIsTheMoreNegative_AndQuantityFallsBackToItemQuantity()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 2, 1_000m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "سالن") };
        fake.Lines[(Day(D1), 2)] = new()
        {
            // مرجوعی: فی × مقدار = −۱۰۰۰ ولی TotalPrice بعد از تخفیف −۸۰۰ → ناخالص −۱۰۰۰ (نه −۸۰۰)
            new { ItemNumber = 1, InvoiceCode = 1, UnitPrice = 1_000m, Quantity = -1m, TotalPrice = -800m, TotalDiscount = -200m },
            // Quantity تهی و غیرعددی → ItemQuantity
            new { ItemNumber = 2, InvoiceCode = 1, UnitPrice = 10m, Quantity = (decimal?)null, ItemQuantity = 3m, TotalPrice = 30m, TotalDiscount = 0m },
            new { ItemNumber = 3, InvoiceCode = 1, UnitPrice = 10m, Quantity = "abc", ItemQuantity = 2m, TotalPrice = 20m, TotalDiscount = 0m },
            // UnitPrice غیرعددی → ناخالص = TotalPrice
            new { ItemNumber = 4, InvoiceCode = 1, UnitPrice = "x", Quantity = 1m, TotalPrice = 70m, TotalDiscount = 0m }
        };
        await Fetch(fake, D1, D1);
        using var db = Db();
        var rows = db.SepidzItemChannelSales.AsNoTracking().ToList().ToDictionary(r => r.ItemNumber);
        Assert.Equal(-1_000m, rows[1].GrossTotal);
        Assert.Equal(-800m, rows[1].NetSales);
        Assert.Equal(3m, rows[2].Quantity);
        Assert.Equal(2m, rows[3].Quantity);
        Assert.Equal(70m, rows[4].GrossTotal);
    }

    [Fact]
    public async Task Paging_WithoutTotalPage_ContinuesUntilAnEmptyPage()
    {
        var fake = SampleDay(); // ۴ ردیف کالا، صفحه‌ی ۲تایی
        fake.NoTotalPage = true;
        Assert.Empty((await Fetch(fake, D1, D1)).Warnings);
        Assert.Equal(new[] { 0, 2, 4 }, fake.To(SepidzClient.PathInvoiceItemSales).Select(c => (int)JsonNode.Parse(c.Body!)!.AsArray()[0]!["Skip"]!));
        using var db = Db();
        Assert.Equal(3, db.SepidzItemChannelSales.Count());
    }

    [Fact]
    public async Task DatabaseFailure_WhileSavingChannelRows_IsAWarning_ItemSalesKept_NextDayContinues()
    {
        var fake = SampleDay();
        fake.Rows[(Day(D2), 2)] = new() { Item(1, "کباب", 1, 100m) };
        using (var db = Db())
            db.Database.ExecuteSqlRaw("CREATE TRIGGER fail_d1 BEFORE INSERT ON SepidzItemChannelSales WHEN NEW.SaleDate = '2026-11-15' BEGIN SELECT RAISE(ABORT, 'boom'); END;");
        var r = await Fetch(fake, D1, D2);

        Assert.Equal(2, r.Days);
        var w = Assert.Single(r.Warnings);
        Assert.Contains("به تفکیک کانال 1 روز دریافت نشد", w);
        Assert.Contains("1405/08/24", w);
        using var check = Db();
        Assert.Equal(3, check.SepidzItemSales.Count(x => x.SaleDate == D1));
        Assert.Equal(0, check.SepidzItemChannelSales.Count(x => x.SaleDate == D1));
        Assert.Equal(1, check.SepidzItemChannelSales.Count(x => x.SaleDate == D2));
    }

    [Fact]
    public async Task DuplicateInvoiceCode_WithAnotherMethod_IsCountedInAWarning_AndSepidzUnknownTitleIsKeptApart()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 1, 100m), Item(2, "پاستا", 1, 50m), Item(3, "سالاد", 1, 10m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "سالن"), Invoice(1, "اسنپ فود"), Invoice(2, "نامشخص") };
        fake.Lines[(Day(D1), 2)] = new() { Line(1, 1, 1, 100m), Line(2, 2, 1, 50m), Line(3, 99, 1, 10m) };
        var r = await Fetch(fake, D1, D1);

        Assert.Contains(r.Warnings, w => w.StartsWith("1 کد فاکتور") && w.Contains("تکرار"));
        using var db = Db();
        var rows = db.SepidzItemChannelSales.AsNoTracking().ToList().ToDictionary(x => x.ItemNumber, x => x.SaleMethodTitle);
        Assert.Equal("سالن", rows[1]); // اولی برنده
        Assert.Equal(SepidzChannelAggregation.SepidzUnknownTitle, rows[2]); // «نامشخص» خود سپیدز
        Assert.Equal(SepidzItemChannelSale.UnknownMethod, rows[3]); // بی‌فاکتور
    }

    [Fact]
    public void MethodTitles_AreKeyedNormalized_FirstSpellingStored()
    {
        var r = SepidzChannelAggregation.Aggregate(
            new[] { new SepidzInvoiceRow { Code = "1", SaleMethodTitle = "اسنپ فود" }, new SepidzInvoiceRow { Code = "2", SaleMethodTitle = "اسنپ‌فود" } },
            new[]
            {
                new SepidzInvoiceLineRow { ItemNumber = 7, InvoiceCode = "1", Quantity = 1, GrossTotal = 10 },
                new SepidzInvoiceLineRow { ItemNumber = 7, InvoiceCode = "2", Quantity = 2, GrossTotal = 20 },
                new SepidzInvoiceLineRow { ItemNumber = 0, InvoiceCode = "2", Quantity = 1, GrossTotal = 5 }
            });
        var row = Assert.Single(r.Rows);
        Assert.Equal("اسنپ فود", row.SaleMethodTitle);
        Assert.Equal(3m, row.Quantity);
        Assert.Equal(1, r.InvalidLines);
        Assert.Equal(5m, r.InvalidNet);
    }

    [Fact]
    public async Task InvalidLines_AreReportedInAWarning()
    {
        var fake = new FakeItems();
        fake.Rows[(Day(D1), 2)] = new() { Item(1, "کباب", 1, 100m) };
        fake.Invoices[(Day(D1), 2)] = new() { Invoice(1, "سالن") };
        fake.Lines[(Day(D1), 2)] = new() { Line(1, 1, 1, 100m), Line(0, 1, 1, 40m) };
        var r = await Fetch(fake, D1, D1);
        Assert.Contains(r.Warnings, w => w.StartsWith("1 ردیف کالای فاکتور") && w.Contains("ItemNumber") && w.Contains("40"));
    }

    [Fact]
    public async Task Map_NullChannels_CaseInsensitiveJson_TreatedAsEmpty_InvalidStoredShowsNotice()
    {
        using var db = Db();
        db.AppSettings.Add(new AppSetting { Key = SepidzChannelMapConfig.SettingKey, Value = "{\"methods\":[{\"title\":\"سالن\",\"channels\":null},{\"TITLE\":\"اسنپ فود\",\"Channels\":[1]}]}", UpdatedBy = "x" });
        db.SaveChanges();
        var svc = new SepidzChannelSalesService(db);
        var map = await svc.GetMapAsync();
        Assert.Empty(map.ChannelsOf("سالن"));
        Assert.Equal(new[] { 1 }, map.ChannelsOf("اسنپ فود"));
        var ui = await svc.GetMapForUiAsync();
        Assert.False(ui.IsDefault);
        Assert.False(ui.StoredInvalid);
        Assert.Empty(ui.Methods.Single(m => m.Title == "سالن").Channels);
        Assert.Null(await svc.SaveMapAsync(new SepidzChannelMapConfig { Methods = new() { new() { Title = "سالن", Channels = null! } } }, "a"));

        // ذخیره‌شده‌ی نامعتبر (کانال ۹) → پیش‌فرض‌ها با پیام
        var row = db.AppSettings.Single(s => s.Key == SepidzChannelMapConfig.SettingKey);
        row.Value = "{\"Methods\":[{\"Title\":\"سالن\",\"Channels\":[9]}]}";
        db.SaveChanges();
        var bad = await svc.GetMapForUiAsync();
        Assert.True(bad.IsDefault);
        Assert.True(bad.StoredInvalid);
        Assert.Equal(SepidzChannelSalesService.InvalidStoredMessage, bad.Notice);
    }

    [Fact]
    public async Task Nightly_RefetchesRecentDaysThatHaveItemSalesButNoChannelRows()
    {
        var fake = SampleDay();
        // ۱۵ نوامبر فروش کالا دارد ولی کانالش ناموفق مانده بود
        using (var db = Db())
        {
            db.SepidzItemSales.Add(new SepidzItemSale { SaleDate = D1, SepidzBranchId = 2, ItemNumber = 5009001, ItemTitle = "کباب", Quantity = 3, GrossTotal = 9_000_000m, NetSales = 9_000_000m, FetchedBy = "t" });
            db.SaveChanges();
        }
        var sc = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.LoggingServiceCollectionExtensions.AddLogging(sc);
        Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions.AddDbContext<AppDbContext>(sc, o => o.UseSqlite(_conn));
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(sc, _protector);
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<ISepidzSettingsService, SepidzSettingsService>(sc);
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<ISepidzClientFactory>(sc, new Factory(fake));
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<ISepidzSalesService>(sc, sp => new SepidzSalesService(
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppDbContext>(sp),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ISepidzSettingsService>(sp),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ISepidzClientFactory>(sp), () => Today));
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<ISepidzItemSalesService>(sc, sp => new SepidzItemSalesService(
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppDbContext>(sp),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ISepidzSettingsService>(sp),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ISepidzClientFactory>(sp), () => Today));
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<SepidzFetchRunner>(sc);
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<ISepidzFetchRunner>(sc, sp => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<SepidzFetchRunner>(sp));
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<ISepidzItemFetchRunner>(sc, sp => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<SepidzFetchRunner>(sp));
        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(sc);
        using (var db = Db())
        {
            var s = new SepidzSettingsService(db, _protector);
            Assert.Null(await s.SaveAsync(new SepidzSettingsUpdate { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1, LoginBranchTitle = "دفتر مرکزی" }, "admin"));
        }
        var nightly = new NSShemroonPricingApp.Infrastructure.BackgroundJobs.SepidzNightlyService(
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(sp),
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ISepidzFetchRunner>(sp),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<NSShemroonPricingApp.Infrastructure.BackgroundJobs.SepidzNightlyService>.Instance);

        await nightly.TickAsync(new DateTime(2026, 11, 17, 5, 0, 0), default);

        var asked = fake.To(SepidzClient.PathInvoiceItemSales)
            .Select(c => (string)JsonNode.Parse(c.Body!)!.AsArray().First(x => (string?)x!["Filed"] == "VoucherDate")!["Value"]!).Distinct().ToList();
        Assert.Contains(Day(D1), asked);
        using var check = Db();
        Assert.Equal(3, check.SepidzItemChannelSales.Count(x => x.SaleDate == D1));
        using var db2 = Db();
        Assert.Empty(await new SepidzItemSalesService(db2, new SepidzSettingsService(db2, _protector), new Factory(fake), () => Today).ChannelMissingDaysAsync(D1, D1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task Controller_BranchIdZeroOrNegative_Is400_AbsentMeansAll(int branchId)
    {
        using var db = Db();
        var c = new NSShemroonPricingApp.Controllers.SepidzChannelSalesController(new SepidzChannelSalesService(db));
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await c.Report("2026-11-15", "2026-11-15", branchId, CancellationToken.None));
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.Report("2026-11-15", "2026-11-15", null, CancellationToken.None));
    }

    // ======================= UI =======================

    [Fact]
    public void Ui_ViewNavScriptAndRoles()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "chsales.js"));
        var app = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "app.js"));
        Assert.Contains("<button data-v=\"chsales\" data-roles=\"Admin,Finance,Viewer\" hidden>", html);
        Assert.Contains("<section class=\"view\" id=\"v-chsales\">", html);
        Assert.Contains("فروش کالا به تفکیک کانال", html);
        Assert.Contains("<script src=\"js/chsales.js\"></script>", html);
        Assert.Contains("ChannelSalesView.open", app);
        Assert.Contains("/api/sepidz-channel-sales", js);
        // ویرایش نگاشت فقط Admin و Finance (سرور هم ۴۰۳ می‌دهد)
        Assert.Contains("S.role === 'Admin' || S.role === 'Finance'", js);
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string f = "") => f;
}

internal static class ChannelSalesTestExtensions
{
    public static Task<string?> SaveAsyncOk(this SepidzChannelSalesService svc, SepidzChannelMapConfig c) => svc.SaveMapAsync(c, "admin");
}
