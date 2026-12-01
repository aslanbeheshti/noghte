using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-zero-cost-items-and-tree-labels.md: «کالاهای بی‌هزینه» (یک تست برای هر ردیف جدول I/O)،
/// خروجی بدون تغییر با فهرست خالی، پرچم نمایشی AvgFromOwnWalk و رفت‌وبرگشت تنظیمات.
/// سوپ (نهایی، PFA 300) = ۲ کیلو برنج (خام، PFA 10، قیمت‌دار) + ۰٫۸ کیلو آب شرب (خام، PFA 50، بدون خرید و گردش).
/// </summary>
public sealed class ZeroCostItemsTests
{
    private const int Kg = 1, Raw = 1, Final = 3, Facility = 1;
    private const int Rice = 10, Water = 50, Ice = 60, Soup = 300;
    private const string WaterCode = "1009001", IceCode = "1009002";
    private static readonly DateOnly Today = new(2026, 10, 4);

    private static PurchaseInvoiceIndex Index(FakeErpReader erp)
        => new(erp.InvoiceDetails.Values.Where(d => d != null).Select(d => new CachedPurchaseInvoice
        {
            Id = d!.Id,
            Date = TehranTime.DayOf(d.Date),
            Status = d.Status,
            ReferenceNos = (d.InventoryTransactions ?? new()).Select(t => t.ReferenceNo ?? "").ToList(),
            Lines = (d.Items ?? new()).Select(i => (i.ProductFeatureApplicabilityId, i.Qty, i.UnitId, i.Fee)).ToList()
        }));

    private static PricingEngineOptions Options(FakeErpReader erp, string? zero = null, bool hifo = false) => new()
    {
        PriceSource = PriceSources.App,
        Invoices = Index(erp),
        OpeningFees = new Dictionary<int, decimal> { [Rice] = 100m },
        Date = Today,
        Today = Today,
        FacilityId = Facility,
        MaxConcurrency = 6,
        ComputeHifo = hifo,
        ZeroCostCodes = ZeroCostCodeList.ToSet(zero)
    };

    private static Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions o)
        => new PricingEngine(erp, o).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    private static PricedRow Row(PricingRunResult r, int pfaId) => Assert.Single(r.Rows, x => x.PfaId == pfaId);

    /// <summary>برنج: انبارگردانی با فی ۱۰۰ (میانگین ۱۰۰) و خرید تأییدشده ۱۲۰ (آخرین قیمت)؛ آب: هیچ.</summary>
    private static FakeErpReader SoupErp(bool withIce = false)
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "1001001", "برنج", Kg, "کیلوگرم")
            .Product(5, Raw, WaterCode, "آب شرب", Kg, "کیلوگرم")
            .Product(30, Final, "2002001", "سوپ سبزیجات فله", Kg, "کیلوگرم")
            .Invoice(1, "2026-09-25", Rice, 120m, qty: 1);
        erp.Moves(Rice, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        if (withIce)
        {
            erp.Product(6, Raw, IceCode, "یخ", Kg, "کیلوگرم").Invoice(2, "2026-09-26", Ice, 50m, qty: 1);
            erp.Moves(Ice, Tx(1, "انبارگردانی", 10, "2026-09-22"));
            erp.RealBom(Soup, Ing(1, 2m, Kg), Ing(5, 0.8m, Kg), Ing(6, 1m, Kg));
        }
        else erp.RealBom(Soup, Ing(1, 2m, Kg), Ing(5, 0.8m, Kg));
        return erp;
    }

    // ------------------------------------------------------------------ I/O matrix

    [Fact]
    public async Task WaterListed_LineZeroComplete_SoupNotIncompleteBecauseOfWater_ValueUnchanged()
    {
        var before = Row(await Run(SoupErp(), Options(SoupErp())), Soup);
        Assert.True(before.IncompleteLast);
        Assert.True(before.IncompleteAvg);

        var erp = SoupErp();
        var result = await Run(erp, Options(erp, WaterCode));
        var soup = Row(result, Soup);

        Assert.False(soup.IncompleteLast);
        Assert.False(soup.IncompleteAvg);
        Assert.Equal(before.LastPrice, soup.LastPrice); // ۲ × ۱۲۰ — آب ۰ است
        Assert.Equal(before.AvgPrice, soup.AvgPrice);   // ۲ × ۱۰۰
        Assert.Equal(240m, soup.LastPrice);
        Assert.Equal(200m, soup.AvgPrice);
        // یادداشت فقط روی خط درخت؛ ردیف سوپ هشدار ناقص یا یادداشت آب ندارد
        Assert.DoesNotContain(soup.Warnings, w => w.Contains(PricingWarnings.ZeroCostItem));
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, soup.Warnings);

        var water = Assert.Single(soup.Detail.Children, c => c.ProductId == 5);
        Assert.Equal(0m, water.UnitLast);
        Assert.Equal(0m, water.UnitAvg);
        Assert.Equal(0m, water.LineLast);
        Assert.Equal(0m, water.LineAvg);
        Assert.False(water.IncompleteLast);
        Assert.False(water.IncompleteAvg);
        Assert.Contains(PricingWarnings.ZeroCostItem, water.Warnings);
        Assert.DoesNotContain(PricingWarnings.NoLastPrice, water.Warnings);
    }

    [Fact]
    public async Task RawRow_WaterListed_ZeroZeroWithNote()
    {
        var erp = SoupErp();
        var water = Row(await Run(erp, Options(erp, WaterCode)), Water);

        Assert.Equal(ProductKinds.Raw, water.Kind);
        Assert.Equal(0m, water.LastPrice);
        Assert.Equal(0m, water.AvgPrice);
        Assert.Equal(new[] { PricingWarnings.ZeroCostItem }, water.Warnings);
    }

    [Fact]
    public async Task ListedItemWithRealPrices_StillZero_SettingWins()
    {
        var erp = SoupErp(withIce: true);
        var o = Options(erp, WaterCode + "\n" + IceCode);
        o.OpeningFees = new Dictionary<int, decimal> { [Rice] = 100m, [Ice] = 40m };
        var result = await Run(erp, o);

        var ice = Row(result, Ice);
        Assert.Equal(0m, ice.LastPrice);
        Assert.Equal(0m, ice.AvgPrice);
        Assert.Contains(PricingWarnings.ZeroCostItem, ice.Warnings);
        var soup = Row(result, Soup);
        Assert.Equal(240m, soup.LastPrice);
        Assert.False(soup.IncompleteLast);
    }

    [Fact]
    public async Task Hifo_WaterListed_ZeroSourceComplete_ParentNotIncomplete()
    {
        var erp = SoupErp();
        var result = await Run(erp, Options(erp, WaterCode, hifo: true));

        var water = Row(result, Water);
        Assert.Equal(0m, water.HifoPrice);
        Assert.Equal(HifoSources.Zero, water.HifoSource);
        Assert.Equal("بی‌هزینه", HifoSources.Label(water.HifoSource));
        Assert.False(water.IncompleteHifo);

        var soup = Row(result, Soup);
        Assert.False(soup.IncompleteHifo);
        Assert.Equal(240m, soup.HifoPrice); // بیشترینِ برنج = آخرین خرید ۱۲۰ × ۲
        Assert.DoesNotContain(soup.HifoWarnings!, w => w.Contains(PricingWarnings.ZeroCostItem));
        var line = Assert.Single(soup.Detail.Children, c => c.ProductId == 5);
        Assert.Equal(HifoSources.Zero, line.HifoSource);
        Assert.Equal(0m, line.LineHifo);
        Assert.False(line.IncompleteHifo);
    }

    [Fact]
    public async Task Model2_FixedPrices_WaterMissingFromRun_PricedZero()
    {
        var erp = SoupErp();
        PricingEngineOptions Fixed(string? zero) => new()
        {
            Date = Today,
            Today = Today,
            MaxConcurrency = 6,
            ComputeHifo = true,
            FixedRawPrices = new Dictionary<int, decimal> { [Rice] = 130m, [Water] = 0m },
            ZeroCostCodes = ZeroCostCodeList.ToSet(zero)
        };

        var off = Row(await Run(erp, Fixed(null)), Soup);
        Assert.True(off.IncompleteHifo);

        var on = await Run(erp, Fixed(WaterCode));
        var soup = Row(on, Soup);
        Assert.False(soup.IncompleteHifo);
        Assert.Equal(260m, soup.HifoPrice);
        var line = Assert.Single(soup.Detail.Children, c => c.ProductId == 5);
        Assert.Equal(0m, line.UnitHifo);
        Assert.Equal(HifoSources.Zero, line.HifoSource);
    }

    [Fact]
    public async Task Codes_MatchProductOrPfaCode_PersianAndArabicDigitsNormalised()
    {
        // کد کالا با ارقام فارسی
        var erp = SoupErp();
        Assert.False(Row(await Run(erp, Options(erp, "  ۱۰۰۹۰۰۱ ")), Soup).IncompleteLast);

        // کد PFA (جدا از کد کالا) با ارقام عربی
        var erp2 = SoupErp();
        erp2.Pfas.Single(p => p.Id == Water).Code = "W-7";
        erp2.Products.Single(p => p.Id == 5).Code = "P-5";
        Assert.True(Row(await Run(erp2, Options(erp2, "1009001")), Soup).IncompleteLast);
        var erp3 = SoupErp();
        erp3.Pfas.Single(p => p.Id == Water).Code = "W-٧";
        Assert.False(Row(await Run(erp3, Options(erp3, "W-7")), Soup).IncompleteLast);
    }

    [Fact]
    public void Codes_Parse_TrimDedupeAndSeparators()
    {
        Assert.Equal(new[] { "123", "456", "W-7" }, ZeroCostCodeList.Parse(" ۱۲۳ ,456\n١٢٣،W-7;;"));
        Assert.Empty(ZeroCostCodeList.Parse("  ,\n "));
        Assert.Null(ZeroCostCodeList.ToSet(""));
        Assert.Null(ZeroCostCodeList.ToSet(null));
        // فاصله هم جداکننده است؛ حروف بزرگ (بدون حساسیت به حروف)
        Assert.Equal(new[] { "W-7", "ABC", "123" }, ZeroCostCodeList.Parse("w-7 abc 123 W-7"));
    }

    [Fact]
    public async Task Codes_CaseInsensitive()
    {
        var erp = SoupErp();
        erp.Products.Single(p => p.Id == 5).Code = "Water-A";
        erp.Pfas.Single(p => p.Id == Water).Code = "Water-A";
        Assert.False(Row(await Run(erp, Options(erp, "wATER-a")), Soup).IncompleteLast);

        // گزینه‌ی موتور با کد خام (یکسان‌نشده) هم یکسان‌سازی می‌شود
        var erp2 = SoupErp();
        erp2.Pfas.Single(p => p.Id == Water).Code = "Water-A";
        erp2.Products.Single(p => p.Id == 5).Code = "Water-A";
        var o = Options(erp2);
        o.ZeroCostCodes = new HashSet<string> { " water-a " };
        Assert.False(Row(await Run(erp2, o), Soup).IncompleteLast);
    }

    [Fact]
    public async Task PfaCodeListed_ZeroesOnlyThatPfa_LineWithUnlistedVariantPricedNormallyWithNote()
    {
        // آب با دو واریانت (PFA 50 و 51)؛ فقط کد PFA 50 در فهرست (کد کالا جداست)
        var erp = new FakeErpReader()
            .Product(1, Raw, "1001001", "برنج", Kg, "کیلوگرم")
            .Product(5, Raw, WaterCode, "آب شرب", Kg, "کیلوگرم", 1, 51)
            .Product(30, Final, "2002001", "سوپ", Kg, "کیلوگرم")
            .Product(31, Final, "2002002", "سوپ ۲", Kg, "کیلوگرم")
            .Invoice(1, "2026-09-25", Rice, 120m, qty: 1)
            .RealBom(Soup, Ing(1, 2m, Kg), Ing(5, 0.8m, Kg, 50, 51))   // هر دو واریانت نامزد
            .RealBom(310, Ing(1, 2m, Kg), Ing(5, 0.8m, Kg, 50));       // فقط واریانت فهرست‌شده
        erp.Moves(Rice, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        erp.Products.Single(p => p.Id == 5).Code = "P-5";
        var result = await Run(erp, Options(erp, WaterCode));

        // ردیف خام: فقط PFA فهرست‌شده ۰
        Assert.Equal(0m, Row(result, 50).LastPrice);
        Assert.Null(Row(result, 51).LastPrice);

        // خط با واریانت فهرست‌نشده: قیمت عادی (بی‌قیمت = ناقص) با یادداشت
        var soup = Row(result, Soup);
        Assert.True(soup.IncompleteLast);
        var line = Assert.Single(soup.Detail.Children, c => c.ProductId == 5);
        Assert.Null(line.UnitLast);
        Assert.Contains(PricingWarnings.ZeroCostPartial, line.Warnings);

        // خط فقط با واریانت فهرست‌شده: ۰ و کامل
        var soup2 = Row(result, 310);
        Assert.False(soup2.IncompleteLast);
        Assert.Equal(0m, Assert.Single(soup2.Detail.Children, c => c.ProductId == 5).UnitLast);
    }

    [Fact]
    public async Task OwnWalkSemi_ListedRawChild_DayBomCostComplete()
    {
        // سوپ آماده (نیمه‌ساخته، PFA 200، BOM = ۲ کیلو برنج + ۱ کیلو آب) با گردش خودش: انبارگردانی ۵ با فی ۱۵۰، تولید ۵ در ۰۹-۲۳
        const int Prep = 200;
        FakeErpReader Erp()
        {
            var erp = new FakeErpReader()
                .Product(1, Raw, "1001001", "برنج", Kg, "کیلوگرم")
                .Product(5, Raw, WaterCode, "آب شرب", Kg, "کیلوگرم")
                .Product(20, 2, "2003002", "سوپ آماده", Kg, "کیلوگرم")
                .RealBom(Prep, Ing(1, 2m, Kg), Ing(5, 1m, Kg));
            erp.Moves(Rice, Tx(1, "انبارگردانی", 10, "2026-09-22"));
            erp.Moves(Prep, Tx(1, "انبارگردانی", 5, "2026-09-22"), Tx(1, "تولید", 5, "2026-09-23"));
            erp.Inventory!.Add(new ErpInventoryItem { Id = 20000 + Rice, FacilityId = Facility, PfaId = Rice, ProductId = 1, OnHandQty = 1, IsActive = true });
            erp.Inventory!.Add(new ErpInventoryItem { Id = 20000 + Prep, FacilityId = Facility, PfaId = Prep, ProductId = 20, OnHandQty = 1, IsActive = true });
            return erp;
        }
        PricingEngineOptions O(FakeErpReader erp, string? zero)
        {
            var o = Options(erp, zero);
            o.OpeningFees = new Dictionary<int, decimal> { [Rice] = 100m, [Prep] = 150m };
            return o;
        }

        var e1 = Erp();
        var off = Row(await Run(e1, O(e1, null)), Prep);
        Assert.True(off.Detail.AvgFromOwnWalk);
        Assert.True(off.IncompleteAvg); // بهای BOM روز تولید ناقص (آب میانگین ندارد)

        var e2 = Erp();
        var on = Row(await Run(e2, O(e2, WaterCode)), Prep);
        Assert.True(on.Detail.AvgFromOwnWalk);
        Assert.False(on.IncompleteAvg);
        Assert.Equal(175m, on.AvgPrice); // (۵ × ۱۵۰ + ۵ × ۲۰۰) ÷ ۱۰؛ آب ۰
        Assert.DoesNotContain(PricingWarnings.BomCostIncomplete, on.Warnings);
    }

    [Fact]
    public async Task KardexTrace_ListedItem_HasZeroCostNote_RealWalkKept()
    {
        var erp = SoupErp();
        var listed = await ItemKardexService.TraceAsync(erp, new PricingSettings { ReferenceFacilityId = Facility, ZeroCostCodes = "1001001" },
            Index(erp), new Dictionary<int, decimal> { [Rice] = 100m }, Rice, new DateOnly(2026, 9, 20), Today, CancellationToken.None);
        Assert.Equal(PricingWarnings.ZeroCostKardex, listed.Warnings[0]);
        Assert.NotEmpty(listed.Rows);            // گردش واقعی برای اطلاع می‌ماند
        Assert.Equal(100m, listed.ClosingAvg);

        var erp2 = SoupErp();
        var plain = await ItemKardexService.TraceAsync(erp2, new PricingSettings { ReferenceFacilityId = Facility },
            Index(erp2), new Dictionary<int, decimal> { [Rice] = 100m }, Rice, new DateOnly(2026, 9, 20), Today, CancellationToken.None);
        Assert.DoesNotContain(PricingWarnings.ZeroCostKardex, plain.Warnings);
    }

    [Fact]
    public async Task EmptyList_OutputByteIdentical()
    {
        static async Task<string> Json(PricingEngineOptions o, FakeErpReader erp)
            => JsonSerializer.Serialize(await Run(erp, o), SnapshotService.DetailJsonOptions);

        foreach (var hifo in new[] { false, true })
        {
            var a = SoupErp(); var b = SoupErp(); var c = SoupErp();
            var baseline = await Json(Options(a, null, hifo), a);
            var oEmpty = Options(b, null, hifo);
            oEmpty.ZeroCostCodes = new HashSet<string>();
            Assert.Equal(baseline, await Json(oEmpty, b));
            // کد ناشناخته («پیدا نشد») هم خروجی را عوض نمی‌کند
            Assert.Equal(baseline, await Json(Options(c, "999999", hifo), c));
        }
    }

    // ------------------------------------------------------------------ own-walk flag (display only)

    [Fact]
    public async Task OwnWalkFlag_SetOnRowAndNestedLine_OmittedFromJsonWhenFalse()
    {
        const int Onion = 10, Prep = 200, Dish = 300;
        var erp = new FakeErpReader()
            .Product(1, Raw, "1001001", "اسفناج", Kg, "کیلوگرم")
            .Product(20, 2, "2003002", "اسفناج پاک شده (دورچین)", Kg, "کیلوگرم")
            .Product(30, Final, "2002001", "سوپ", Kg, "پرس")
            .RealBom(Prep, Ing(1, 2m, Kg))
            .RealBom(Dish, Ing(20, 1m, Kg));
        erp.Moves(Onion, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        erp.Moves(Prep, Tx(1, "انبارگردانی", 5, "2026-09-22"));
        erp.Inventory!.Add(new ErpInventoryItem { Id = 20000 + Onion, FacilityId = Facility, PfaId = Onion, ProductId = 1, OnHandQty = 1, IsActive = true });
        erp.Inventory!.Add(new ErpInventoryItem { Id = 20000 + Prep, FacilityId = Facility, PfaId = Prep, ProductId = 20, OnHandQty = 1, IsActive = true });
        var o = Options(erp);
        o.OpeningFees = new Dictionary<int, decimal> { [Onion] = 100m, [Prep] = 150m };
        var result = await Run(erp, o);

        var prep = Row(result, Prep);
        Assert.True(prep.Detail.AvgFromOwnWalk);
        Assert.All(prep.Detail.Children, c => Assert.False(c.AvgFromOwnWalk));

        var dish = Row(result, Dish);
        Assert.False(dish.Detail.AvgFromOwnWalk);
        var prepLine = Assert.Single(dish.Detail.Children);
        Assert.True(prepLine.AvgFromOwnWalk);
        var spinach = Assert.Single(prepLine.Children);
        Assert.Null(spinach.LineAvg); // UI به‌جای «—» برچسب «از گردش خود ‹اسفناج پاک شده (دورچین)›»

        var json = JsonSerializer.Serialize(dish.Detail, SnapshotService.DetailJsonOptions);
        Assert.Equal(1, CountOf(json, "\"avgFromOwnWalk\":true"));
        Assert.DoesNotContain("\"avgFromOwnWalk\":false", json);
        // snapshot قدیمی بدون پرچم: false خوانده می‌شود (UI از متن یادداشت تشخیص می‌دهد)
        var old = JsonSerializer.Deserialize<CostNode>(json.Replace(",\"avgFromOwnWalk\":true", ""), SnapshotService.DetailJsonOptions)!;
        Assert.False(old.Children[0].AvgFromOwnWalk);
        Assert.Contains(PricingWarnings.OwnStockAverageLine, old.Children[0].Warnings);

        // درخت کاردکس هم پرچم را می‌برد
        var tree = ItemKardexService.BuildTree(JsonSerializer.Serialize(prep.Detail, SnapshotService.DetailJsonOptions))!;
        Assert.True(tree.AvgFromOwnWalk);
        var dishTree = ItemKardexService.BuildTree(json)!;
        Assert.True(Assert.Single(dishTree.Lines).AvgFromOwnWalk);
    }

    private static int CountOf(string s, string needle)
    {
        var n = 0;
        for (var i = s.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = s.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    // ------------------------------------------------------------------ settings

    private sealed class Db : IDisposable
    {
        public readonly SqliteConnection Connection = new("DataSource=:memory:");
        public readonly DbContextOptions<AppDbContext> Options;
        public Db()
        {
            Connection.Open();
            Options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Connection).Options;
            using var db = new AppDbContext(Options);
            db.Database.EnsureCreated();
        }
        public void Dispose() => Connection.Dispose();
    }

    private static SettingsUpdateRequest Request(string? zero) => new()
    {
        ErpBaseUrl = "https://erp.example/api",
        ErpUsername = "erp-user",
        ErpPassword = "secret-1",
        TypeRaw = "1",
        TypeSemi = "2",
        TypeFinal = "3",
        ZeroCostCodes = zero
    };

    [Fact]
    public async Task Settings_RoundTrip_NormalisedDeduped_NullKeeps_EmptyClears_Validates()
    {
        using var h = new Db();
        var protector = new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey());
        using var db = new AppDbContext(h.Options);
        var svc = new SettingsService(db, protector);

        Assert.Equal("", (await svc.GetAsync()).ZeroCostCodes);
        Assert.Empty((await svc.GetForUiAsync()).ZeroCostCodes);

        Assert.Null(await svc.SaveAsync(Request(" ۱۰۰۹۰۰۱ ,999999\n1009001"), "admin"));
        Assert.Equal("1009001,999999", (await svc.GetAsync()).ZeroCostCodes);
        Assert.Equal(new[] { "1009001", "999999" }, (await svc.GetForUiAsync()).ZeroCostCodes);

        // null = مقدار قبلی (فرم قدیمی بدون این فیلد)
        Assert.Null(await svc.SaveAsync(Request(null), "admin"));
        Assert.Equal("1009001,999999", (await svc.GetAsync()).ZeroCostCodes);

        Assert.NotNull(await svc.SaveAsync(Request(new string('9', 51)), "admin"));
        Assert.NotNull(await svc.SaveAsync(Request(string.Join(",", Enumerable.Range(1, 201))), "admin"));
        Assert.Equal("1009001,999999", (await svc.GetAsync()).ZeroCostCodes);

        Assert.Null(await svc.SaveAsync(Request(""), "admin"));
        Assert.Equal("", (await svc.GetAsync()).ZeroCostCodes);
    }

    [Fact]
    public async Task ZeroCostItems_TitlesFromLatestSnapshot_UnknownIsNotFound()
    {
        using var h = new Db();
        using (var db = new AppDbContext(h.Options))
        {
            var detail = new CostNode
            {
                Code = "2002001", Title = "سوپ",
                Children =
                {
                    // کد ذخیره‌شده با ارقام فارسی و فاصله؛ و یک نیمه‌ساخته (BOM‌دار)
                    new CostNode { ProductId = 6, Code = " ۱۰۰۹۰۰۲ ", Title = "یخ", Kind = ProductKinds.Raw },
                    new CostNode { ProductId = 7, Code = "s-2003", Title = "سس", Kind = ProductKinds.Semi,
                        Children = { new CostNode { ProductId = 8, Code = "1009003", Title = "نمک", Kind = ProductKinds.Raw } } }
                }
            };
            db.PriceSnapshots.Add(new PriceSnapshot
            {
                PriceDate = new DateOnly(2026, 10, 1),
                Items = { new PriceSnapshotItem { PfaId = 50, Code = "1009001", Title = "آب قدیمی", Kind = ProductKinds.Raw } }
            });
            db.PriceSnapshots.Add(new PriceSnapshot
            {
                PriceDate = new DateOnly(2026, 10, 2),
                Items =
                {
                    new PriceSnapshotItem { PfaId = 50, Code = "1009001", Title = "آب شرب", Kind = ProductKinds.Raw },
                    new PriceSnapshotItem { PfaId = 300, Code = "2002001", Title = "سوپ", Kind = ProductKinds.Final, DetailJson = JsonSerializer.Serialize(detail, SnapshotService.DetailJsonOptions) }
                }
            });
            await db.SaveChangesAsync();
        }

        using var db2 = new AppDbContext(h.Options);
        var items = await SettingsService.ZeroCostItemsAsync(db2, "۱۰۰۹۰۰۱,1009002,999999,2002001,S-2003,1009003");

        Assert.Equal(6, items.Count);
        Assert.True(items[0].Found);
        Assert.Equal("آب شرب", items[0].Title);   // آخرین snapshot
        Assert.False(items[0].HasBom);
        Assert.True(items[1].Found);
        Assert.Equal("یخ", items[1].Title);       // کد کالا فقط در خطوط درخت (ذخیره‌شده با ارقام فارسی)
        Assert.False(items[1].HasBom);
        Assert.False(items[2].Found);
        Assert.Equal("999999", items[2].Code);
        Assert.True(items[3].HasBom);             // ردیف نهایی
        Assert.Equal("سس", items[4].Title);       // حروف بدون حساسیت؛ خط نیمه‌ساخته
        Assert.True(items[4].HasBom);
        Assert.Equal("نمک", items[5].Title);      // زیرشاخه‌ی تودرتو
        Assert.False(items[5].HasBom);
    }
}
