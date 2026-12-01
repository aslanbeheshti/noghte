using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// یک تست برای هر ردیف جدول I/O پلن plan-ns-shemroon-pricing-in-app-price-sources.md
/// (منبع قیمت «محاسبه داخل اپ»، اجزای BOM به ازای PFA، کش فاکتورها).
/// تاریخ‌ها: ۲۰۲۶-۰۹-۲۳ = ۱۴۰۵/۰۷/۰۱ ... ۲۰۲۶-۰۹-۲۷ = ۱۴۰۵/۰۷/۰۵.
/// </summary>
public sealed class AppPriceSourceTests : IDisposable
{
    private const int Kg = 1, Gram = 2, Liter = 5, Raw = 1, Semi = 2, Final = 3, Facility = 1;
    private static readonly DateOnly Today = new(2026, 10, 4);
    private const int Spinach = 10; // PFA اسفناج (کالا ۱)

    private static PricingEngineOptions Options(FakeErpReader erp, DateOnly? date = null, Dictionary<int, decimal>? openingFees = null,
        string source = PriceSources.App) => new()
    {
        PriceSource = source,
        Invoices = Index(erp),
        OpeningFees = openingFees,
        Date = date ?? Today,
        Today = Today,
        FacilityId = Facility,
        MaxConcurrency = 6
    };

    /// <summary>نمایه از جزئیات فاکتورهای fake (مثل آنچه کش SQL می‌سازد).</summary>
    private static PurchaseInvoiceIndex Index(FakeErpReader erp)
        => new(erp.InvoiceDetails.Values.Where(d => d != null).Select(d => new CachedPurchaseInvoice
        {
            Id = d!.Id,
            Date = TehranTime.DayOf(d.Date),
            Status = d.Status,
            ReferenceNos = (d.InventoryTransactions ?? new()).Select(t => t.ReferenceNo ?? "").ToList(),
            Lines = (d.Items ?? new()).Select(i => (i.ProductFeatureApplicabilityId, i.Qty, i.UnitId, i.Fee)).ToList()
        }));

    private static Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions o)
        => new PricingEngine(erp, o).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>اسفناج (خام) ← غذا (نهایی، ۱ کیلو اسفناج)، BOM مثل ERP واقعی (ingredients = null).</summary>
    private static FakeErpReader SpinachDish()
        => new FakeErpReader()
            .Product(1, Raw, "1001037", "اسفناج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .RealBom(300, Ing(1, 1m, Kg));

    private static PricedRow RawRow(PricingRunResult r, int pfaId = Spinach) => Assert.Single(r.Rows, x => x.PfaId == pfaId);

    // ------------------------------------------------------------------ BOM ingredients

    [Fact]
    public async Task BomIngredients_NullInBomsList_ReadPerPfa_CostsRollUp()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-101", "پیاز", Kg, "کیلوگرم")
            .Product(20, Semi, "S-201", "پیاز داغ", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "خورش", Kg, "پرس")
            .RealBom(200, Ing(1, 2m, Kg))
            .RealBom(300, Ing(20, 0.5m, Kg))
            .Invoice(1, "2026-09-23", 10, 100m, referenceNos: "R-1")
            .Moves(10, Tx(1, "خرید", 4, "2026-09-23", "R-1"));

        var result = await Run(erp, Options(erp));

        Assert.Equal(new[] { 200, 300 }, erp.BomIngredientCalls.OrderBy(x => x));
        var semi = Assert.Single(result.Rows, r => r.PfaId == 200);
        Assert.Equal(200m, semi.LastPrice);
        Assert.Equal(200m, semi.AvgPrice);
        var final = Assert.Single(result.Rows, r => r.PfaId == 300);
        Assert.Equal(100m, final.LastPrice);
        Assert.Equal(100m, final.AvgPrice);
        Assert.False(final.IncompleteLast);
        Assert.DoesNotContain(PricingWarnings.EmptyBom, final.Warnings);
        Assert.Null(result.Period);
        Assert.DoesNotContain(PricingWarnings.NoPeriod, result.RunWarnings);
    }

    [Fact]
    public async Task BomIngredients_ReadFailsForOnePfa_RowIncompleteWithWarning_OthersPriced()
    {
        var erp = SpinachDish()
            .Product(31, Final, "F-302", "سالاد", Kg, "پرس")
            .RealBom(310, Ing(1, 1m, Kg))
            .Invoice(1, "2026-09-23", Spinach, 100m, referenceNos: "R-1")
            .Moves(Spinach, Tx(1, "خرید", 4, "2026-09-23", "R-1"));
        erp.BomIngredients[310] = null; // ERP: succeeded=false

        var result = await Run(erp, Options(erp));

        var broken = Assert.Single(result.Rows, r => r.PfaId == 310);
        Assert.True(broken.IncompleteLast);
        Assert.True(broken.IncompleteAvg);
        Assert.Contains(PricingWarnings.BomIngredientsUnavailable, broken.Warnings);
        Assert.Contains(PricingWarnings.IncompleteRow, broken.Warnings);
        Assert.DoesNotContain(PricingWarnings.EmptyBom, broken.Warnings);

        Assert.Equal(100m, Assert.Single(result.Rows, r => r.PfaId == 300).LastPrice);
    }

    [Fact]
    public async Task BomIngredients_FatalErrorStopsRun()
    {
        var erp = SpinachDish();
        erp.BomIngredientsError = new ErpException("down", 503, "");
        await Assert.ThrowsAsync<ErpException>(() => Run(erp, Options(erp)));
    }

    // ------------------------------------------------------------------ last price

    [Fact]
    public async Task LastPrice_LatestApprovedInvoiceOnOrBeforeBaseDate()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 100m)  // ۰۷/۰۱
            .Invoice(2, "2026-09-27", Spinach, 120m); // ۰۷/۰۵

        var result = await Run(erp, Options(erp, date: new DateOnly(2026, 9, 26))); // ۰۷/۰۴

        Assert.Equal(100m, RawRow(result).LastPrice);
        Assert.Equal(100m, Assert.Single(result.Rows, r => r.PfaId == 300).LastPrice);
        Assert.Equal(0, erp.LastPriceCalls); // بدون fallback به endpoint ERP
        Assert.DoesNotContain(PricingWarnings.LastPriceIsToday, RawRow(result).Warnings);

        Assert.Equal(120m, RawRow(await Run(erp, Options(erp))).LastPrice);
    }

    [Fact]
    public async Task LastPrice_SameDate_HigherInvoiceIdWins()
    {
        var erp = SpinachDish()
            .Invoice(7, "2026-09-23", Spinach, 90m)
            .Invoice(5, "2026-09-23", Spinach, 80m);

        Assert.Equal(90m, RawRow(await Run(erp, Options(erp))).LastPrice);
    }

    [Fact]
    public async Task LastPrice_UnapprovedLatestInvoiceIgnored()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 100m)
            .Invoice(2, "2026-09-27", Spinach, 999m, status: 1);

        Assert.Equal(100m, RawRow(await Run(erp, Options(erp))).LastPrice);
    }

    [Fact]
    public async Task LastPrice_LineInGrams_ConvertedPerKg_MissingConversionIsRateOneWithWarning()
    {
        var erp = SpinachDish()
            .Product(2, Raw, "R-102", "روغن", Kg, "کیلوگرم")
            .Product(31, Final, "F-302", "سرخ‌کرده", Kg, "پرس")
            .RealBom(310, Ing(2, 1m, Kg))
            .Invoice(1, "2026-09-23", Spinach, 0.1m, unitId: Gram, qty: 5000)
            .Invoice(2, "2026-09-23", 20, 300m, unitId: Liter);
        erp.Conversions[(Kg, Gram)] = 1000m; // فقط جهت معکوس تعریف شده

        var result = await Run(erp, Options(erp));

        var spinach = RawRow(result);
        Assert.Equal(100m, spinach.LastPrice); // 0.1 ریال/گرم = ۱۰۰ ریال/کیلو
        Assert.DoesNotContain(spinach.Warnings, w => w.Contains("تبدیل واحد"));

        var oil = RawRow(result, 20);
        Assert.Equal(300m, oil.LastPrice);
        Assert.Contains(oil.Warnings, w => w.Contains("تبدیل واحد #5 به کیلوگرم"));
    }

    // ------------------------------------------------------------------ moving average walk

    [Fact]
    public async Task SpinachWalk_StocktakeImportedFee_LinkedPurchase_TransferOut()
    {
        var erp = SpinachDish()
            .Invoice(18656, "2026-09-23", Spinach, 60m, qty: 10, referenceNos: "1405-01-01-0000010")
            .Moves(Spinach,
                Tx(-1, "انتقال", 10, "2026-09-24"),                         // ERP جدیدترین را اول می‌دهد
                Tx(1, "خرید", 10, "2026-09-23", "1405-01-01-0000010"),
                Tx(1, "انبارگردانی", 18, "2026-09-22"));

        var result = await Run(erp, Options(erp, openingFees: new() { [Spinach] = 50m }));

        // Q: 18 → 28 → 18؛ A: 900 → 1500 → 1500 − 10 × 53.57
        var row = RawRow(result);
        Assert.Equal(Math.Round(1500m / 28m, 6), Math.Round(row.AvgPrice!.Value, 6));
        Assert.Equal(53.57m, Math.Round(row.AvgPrice!.Value, 2));
        Assert.Equal(60m, row.LastPrice);
        Assert.Empty(row.Warnings);
        Assert.Equal(row.AvgPrice, Assert.Single(result.Rows, r => r.PfaId == 300).AvgPrice);
    }

    [Fact]
    public async Task StocktakeWithoutImport_ValuedAtFirstApprovedPurchaseAfter_WithWarning()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 60m, qty: 10, referenceNos: "R-1")
            .Moves(Spinach, Tx(1, "انبارگردانی", 18, "2026-09-22"), Tx(1, "خرید", 10, "2026-09-23", "R-1"));

        var row = RawRow(await Run(erp, Options(erp)));

        Assert.Equal(60m, row.AvgPrice);
        Assert.Contains(PricingWarnings.StocktakeFromFirstPurchase, row.Warnings);
        Assert.Equal("فی انبارگردانی از اولین خرید", PricingWarnings.StocktakeFromFirstPurchase);
    }

    [Fact]
    public async Task ReceiptWithoutLinkedInvoice_ValuedAtLatestApprovedFeeBefore_WithWarning()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-20", Spinach, 80m, referenceNos: "OTHER")
            .Invoice(2, "2026-09-25", Spinach, 999m, referenceNos: "LATER") // بعد از رسید؛ مبنا نیست
            .Moves(Spinach, Tx(1, "انبارگردانی", 10, "2026-09-22"), Tx(1, "خرید", 10, "2026-09-23", "R-NOINVOICE"));

        var row = RawRow(await Run(erp, Options(erp, openingFees: new() { [Spinach] = 50m })));

        Assert.Equal(65m, row.AvgPrice); // (500 + 800) / 20
        Assert.Contains(PricingWarnings.ReceiptWithoutInvoice, row.Warnings);
        Assert.Equal("رسید بدون فاکتور تأییدشده", PricingWarnings.ReceiptWithoutInvoice);
    }

    [Fact]
    public async Task ProductionAndTransferInflows_RaiseQtyKeepAverage()
    {
        var erp = SpinachDish()
            .Moves(Spinach,
                Tx(1, "انبارگردانی", 10, "2026-09-22"),
                Tx(1, "انتقال", 5, "2026-09-23"),
                Tx(1, "تولید", 5, "2026-09-24"),
                Tx(-1, "انتقال", 15, "2026-09-25"));

        var row = RawRow(await Run(erp, Options(erp, openingFees: new() { [Spinach] = 50m })));

        Assert.Equal(50m, row.AvgPrice);
        Assert.DoesNotContain(PricingWarnings.ZeroStock, row.Warnings);
    }

    [Fact]
    public async Task NegativeStockThenInflow_AverageIsInflowCost()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 100m, qty: 10, referenceNos: "R-1")
            .Moves(Spinach, Tx(-1, "انتقال", 5, "2026-09-22"), Tx(1, "خرید", 10, "2026-09-23", "R-1"));

        var row = RawRow(await Run(erp, Options(erp)));

        // خروجِ پیش از هر نرخ معلوم با نرخ اولین ورود بعدی ارزش می‌گیرد؛ Q منفی = گردش ناقص
        Assert.Equal(100m, row.AvgPrice);
        Assert.DoesNotContain(PricingWarnings.ZeroStock, row.Warnings);
        Assert.Contains(row.Warnings, w => w.Contains(PricingWarnings.ComputedStockNegative));
    }

    // تصمیم ۲۰۲۶-۱۰-۰۵: میانگین بعد از Q ≤ ۰ از نو شروع نمی‌شود؛ خروج با آخرین میانگین، ورود ترکیب می‌شود
    [Fact]
    public void NegativeStock_KeepsLastAverage_InflowBlends()
    {
        var walk = AppMovingAverage.Walk(new[]
        {
            Tx(1, "خرید", 5, "2026-09-22", "R-1"),
            Tx(-1, "انتقال", 8, "2026-09-23"),
            Tx(1, "خرید", 10, "2026-09-24", "R-2")
        }, Today, new AppWalkPrices { LinkedFee = r => r == "R-1" ? 100m : r == "R-2" ? 140m : null });

        Assert.Equal(7m, walk.Qty);
        Assert.Equal(1100m, walk.Amount);
        Assert.Equal(157.14m, Math.Round(walk.Value!.Value, 2));
        Assert.Contains(PricingWarnings.ComputedStockNegative, walk.Warnings);
    }

    [Fact]
    public void LaterStocktake_WhenStockNegative_RebasesAtLastPurchaseFee()
    {
        var walk = AppMovingAverage.Walk(new[]
        {
            Tx(1, "انبارگردانی", 5, "2026-09-22"),
            Tx(-1, "انتقال", 8, "2026-09-23"),
            Tx(1, "انبارگردانی", 13, "2026-09-24")
        }, Today, new AppWalkPrices { OpeningFee = 100m, LastFeeOnOrBefore = _ => 120m });

        Assert.Equal(10m, walk.Qty);
        Assert.Equal(1200m, walk.Amount);
        Assert.Equal(120m, walk.Value);
        Assert.Contains(PricingWarnings.StocktakeRebased, walk.Warnings);
    }

    [Fact]
    public void LaterStocktake_WhenStockPositive_AppliesAtCurrentAverage()
    {
        var walk = AppMovingAverage.Walk(new[]
        {
            Tx(1, "انبارگردانی", 10, "2026-09-22"),
            Tx(1, "انبارگردانی", 2, "2026-09-24")
        }, Today, new AppWalkPrices { OpeningFee = 100m, LastFeeOnOrBefore = _ => 999m });

        Assert.Equal(12m, walk.Qty);
        Assert.Equal(100m, walk.Value);
        Assert.DoesNotContain(PricingWarnings.StocktakeRebased, walk.Warnings);
    }

    [Fact]
    public async Task StockToZero_FallsBackToLastInflowCost_ZeroStockWarning()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 100m, qty: 10, referenceNos: "R-1")
            .Moves(Spinach, Tx(1, "خرید", 10, "2026-09-23", "R-1"), Tx(-1, "انتقال", 10, "2026-09-24"));

        var row = RawRow(await Run(erp, Options(erp)));

        Assert.Equal(100m, row.AvgPrice);
        Assert.Contains(PricingWarnings.ZeroStock, row.Warnings);
    }

    [Fact]
    public async Task MovementsAfterBaseDate_AreIgnored_NoInventoryItemWarns()
    {
        var erp = SpinachDish()
            .Product(2, Raw, "R-102", "روغن", Kg, "کیلوگرم")
            .Product(31, Final, "F-302", "سرخ‌کرده", Kg, "پرس")
            .RealBom(310, Ing(2, 1m, Kg))
            .Moves(Spinach, Tx(1, "انبارگردانی", 10, "2026-09-22"), Tx(1, "انبارگردانی", 10, "2026-10-10"));

        var result = await Run(erp, Options(erp, openingFees: new() { [Spinach] = 50m }));

        Assert.Equal(50m, RawRow(result).AvgPrice);
        var oil = RawRow(result, 20); // قلم موجودی ندارد
        Assert.Null(oil.AvgPrice);
        Assert.Contains(PricingWarnings.NoInventoryItem, oil.Warnings);
    }

    [Fact]
    public void Walk_StocktakeWithNoFeeAtAll_NoAverageUntilStockResets()
    {
        // نه فی ایمپورت، نه خرید بعدی: میانگین صفر نمی‌دهد
        var stuck = AppMovingAverage.Walk(new[] { Tx(1, "انبارگردانی", 5, "2026-09-22"), Tx(1, "تولید", 5, "2026-09-23") }, Today, new AppWalkPrices());
        Assert.Null(stuck.Value);
        Assert.Contains(PricingWarnings.InflowWithoutCost, stuck.Warnings);
        Assert.Contains(PricingWarnings.StocktakeWithoutFee, stuck.Warnings);

        // مقدار بی‌نرخ کامل مصرف شد، بعد خرید: ترکیب از نو شروع می‌شود و میانگین معتبر است
        var reset = AppMovingAverage.Walk(new[]
        {
            Tx(1, "انبارگردانی", 5, "2026-09-22"),
            Tx(-1, "انتقال", 5, "2026-09-23"),
            Tx(1, "خرید", 10, "2026-09-24", "R")
        }, Today, new AppWalkPrices { LinkedFee = r => r == "R" ? 100m : null });
        Assert.Equal(100m, reset.Value);
    }

    [Fact]
    public void Walk_PureFunction_MatchesMatrix()
    {
        var walk = AppMovingAverage.Walk(new[]
        {
            Tx(1, "انبارگردانی", 18, "2026-09-22"),
            Tx(1, "خرید", 10, "2026-09-23", "R"),
            Tx(-1, "انتقال", 10, "2026-09-24")
        }, Today, new AppWalkPrices { OpeningFee = 50m, LinkedFee = r => r == "R" ? 60m : null });

        Assert.Equal(18m, walk.Qty);
        Assert.Equal(Math.Round(18m * 1500m / 28m, 6), Math.Round(walk.Amount, 6));
        Assert.Equal(3, walk.Steps);
        Assert.Empty(walk.Warnings);
    }

    // ------------------------------------------------------------------ source = ERP

    [Fact]
    public async Task SourceErp_UsesInvoiceIndexForLastPriceAndFinancialKardexForAverage()
    {
        var erp = SpinachDish().WithDefaultPeriod()
            .Invoice(1, "2026-09-23", Spinach, 60m, referenceNos: "R-1")
            .Moves(Spinach, Tx(1, "خرید", 10, "2026-09-23", "R-1"))
            .SimpleKardex(1, 10m, 700m);
        erp.LastPrices[Spinach] = 75m;

        var result = await Run(erp, Options(erp, source: PriceSources.Erp));

        var row = RawRow(result);
        Assert.Equal(60m, row.LastPrice);
        Assert.Equal(70m, row.AvgPrice);   // مانده‌ی کاردکس
        Assert.Equal(0, erp.LastPriceCalls);
        Assert.Equal(2, result.Period!.Id);
        Assert.Empty(erp.TransactionCalls);
        Assert.NotEmpty(erp.KardexCalls);

        // و برعکس: App هیچ last-price/کاردکسی صدا نمی‌زند
        var app = SpinachDish().WithDefaultPeriod().Invoice(1, "2026-09-23", Spinach, 60m).Moves(Spinach, Tx(1, "خرید", 1, "2026-09-23"));
        await Run(app, Options(app));
        Assert.Equal(0, app.LastPriceCalls);
        Assert.Empty(app.KardexCalls);
    }

    // ------------------------------------------------------------------ invoice cache (SQLite)

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _db;

    public AppPriceSourceTests()
    {
        _connection.Open();
        _db = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_db);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private async Task<PurchaseInvoiceRefreshResult> Refresh(FakeErpReader erp)
    {
        using var db = new AppDbContext(_db);
        return await new PurchaseInvoiceCacheService(db).RefreshAsync(erp, null);
    }

    [Fact]
    public async Task InvoiceCache_SecondRunUnchanged_NoDetailCalls_ChangedOrNewRefetched()
    {
        var erp = new FakeErpReader()
            .Invoice(1, "2026-09-23", Spinach, 100m, referenceNos: "R-1")
            .Invoice(2, "2026-09-24", Spinach, 110m)
            .Invoice(3, "2026-09-25", Spinach, 999m, status: 1); // تأییدنشده: جزئیات لازم نیست

        var first = await Refresh(erp);
        Assert.Equal(new[] { 1, 2 }, erp.InvoiceDetailCalls.OrderBy(x => x));
        Assert.Equal(2, first.Index.ApprovedInvoiceCount);
        Assert.Equal(100m, first.Index.ByReference("R-1", Spinach)!.Fee);

        var second = await Refresh(erp);
        Assert.Equal(2, erp.InvoiceDetailCalls.Count); // هیچ فراخوانی جزئیات جدیدی نیست
        Assert.Equal(110m, second.Index.LastOnOrBefore(Spinach, Today)!.Fee);

        // فاکتور ۳ تأیید شد، ۲ حذف شد، ۱ مبلغش عوض شد
        erp.InvoiceHeaders.Single(h => h.Id == 3).Status = 2;
        erp.InvoiceDetails[3]!.Status = 2;
        erp.InvoiceHeaders.RemoveAll(h => h.Id == 2);
        erp.InvoiceHeaders.Single(h => h.Id == 1).Total = 5;
        var third = await Refresh(erp);
        Assert.Equal(new[] { 1, 1, 2, 3 }, erp.InvoiceDetailCalls.OrderBy(x => x));
        Assert.Equal(999m, third.Index.LastOnOrBefore(Spinach, Today)!.Fee);
        Assert.Equal(1, third.Index.LastOnOrBefore(Spinach, new DateOnly(2026, 9, 24))!.InvoiceId); // فاکتور حذف‌شده‌ی ۲ دیگر نیست

        using var db = new AppDbContext(_db);
        Assert.Equal(new[] { 1, 3 }, db.PurchaseInvoiceCaches.Select(c => c.Id).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task InvoiceCache_LegacyGrossPriceExcludedAndRefetchedAsNetPrice()
    {
        var erp = new FakeErpReader().Invoice(1, "2026-09-23", Spinach, 100m, qty: 2, referenceNos: "R-1");
        using (var db = new AppDbContext(_db))
        {
            db.PurchaseInvoiceCaches.Add(new PurchaseInvoiceCache
            {
                Id = 1, Status = 2, InvoiceDate = new DateOnly(2026, 9, 23), ReferenceNos = "R-1",
                Signature = "2|2026-09-23|||",
                Lines = new() { new() { PfaId = Spinach, Qty = 2, UnitId = 1, Fee = 100m } }
            });
            await db.SaveChangesAsync();
            Assert.Null((await new PurchaseInvoiceCacheService(db).LoadIndexAsync()).ByReference("R-1", Spinach));
        }

        erp.InvoiceDetails[1]!.Items![0].DiscountAmount = 200m;
        var result = await Refresh(erp);
        Assert.Single(erp.InvoiceDetailCalls);
        Assert.Equal(0m, result.Index.ByReference("R-1", Spinach)!.Fee);
        Assert.Equal(0m, result.Index.LastOnOrBefore(Spinach, Today)!.Fee);
    }

    [Fact]
    public async Task InvoiceCache_UnreadableDetail_NotCached_RetriedNextRun()
    {
        var erp = new FakeErpReader().Invoice(1, "2026-09-23", Spinach, 100m);
        erp.InvoiceDetails[1] = null;

        var first = await Refresh(erp);
        Assert.Equal(1, first.Failed);
        Assert.Equal(0, first.Index.ApprovedInvoiceCount);

        erp.Invoice(1, "2026-09-23", Spinach, 100m);
        erp.InvoiceHeaders.RemoveAt(1); // همان سرفاکتور قبلی
        var second = await Refresh(erp);
        Assert.Equal(2, erp.InvoiceDetailCalls.Count);
        Assert.Equal(1, second.Index.ApprovedInvoiceCount);
    }

    // ------------------------------------------------------------------ run service, App mode

    [Fact]
    public async Task RunService_AppMode_LoadsInvoiceCacheAndOpeningFees()
    {
        var erp = SpinachDish()
            .Invoice(18656, "2026-09-23", Spinach, 80m, qty: 10, referenceNos: "1405-01-01-0000010")
            .Moves(Spinach,
                Tx(1, "انبارگردانی", 18, "2026-09-22"),
                Tx(1, "خرید", 10, "2026-09-23", "1405-01-01-0000010"),
                Tx(-1, "انتقال", 10, "2026-09-24"));
        erp.InvoiceDetails[18656]!.Items![0].DiscountAmount = 200m;
        using (var db = new AppDbContext(_db))
        {
            db.OpeningBalances.Add(new OpeningBalance { FacilityId = Facility, PfaId = Spinach, ProductId = 1, ProductCode = "1001037", Fee = 50m });
            db.OpeningBalances.Add(new OpeningBalance { FacilityId = 99, PfaId = Spinach, ProductId = 1, ProductCode = "1001037", Fee = 1m });
            db.SaveChanges();
        }

        var services = new ServiceCollection();
        services.AddSingleton<ISettingsService>(new OpeningBalanceTests.Settings(new PricingSettings
        {
            ErpBaseUrl = "http://erp.test", ErpUsername = "u", ErpPasswordEncrypted = "e", ReferenceFacilityId = Facility
        }));
        services.AddSingleton<IErpClientFactory>(new OpeningBalanceTests.Factory(erp));
        services.AddScoped(_ => new AppDbContext(_db));
        services.AddScoped<IOpeningBalanceStore, OpeningBalanceStore>();
        services.AddScoped<IPurchaseInvoiceCacheService, PurchaseInvoiceCacheService>();
        var sp = services.BuildServiceProvider();
        var runs = new PricingRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<PricingRunService>.Instance);

        var (result, _) = await runs.ComputeAsync(Today, SnapshotSources.Manual, "fin", null, CancellationToken.None);
        Assert.Equal(53.57m, Math.Round(RawRow(result).AvgPrice!.Value, 2));
        Assert.Equal(60m, RawRow(result).LastPrice);

        await runs.ComputeAsync(Today, SnapshotSources.Manual, "fin", null, CancellationToken.None);
        Assert.Single(erp.InvoiceDetailCalls); // اجرای دوم از کش
        Assert.Equal(2, erp.InvoiceListCalls);
    }

    // ------------------------------------------------------------------ review fixes

    [Fact]
    public void Walk_SecondStocktake_EntersAtCurrentAverage_NotOpeningFee()
    {
        var walk = AppMovingAverage.Walk(new[]
        {
            Tx(1, "انبارگردانی", 10, "2026-09-22"),
            Tx(1, "خرید", 10, "2026-09-23", "R"),
            Tx(1, "انبارگردانی", 10, "2026-09-24")
        }, Today, new AppWalkPrices { OpeningFee = 50m, LinkedFee = r => r == "R" ? 70m : null });

        // ۱۰ @ ۵۰ + ۱۰ @ ۷۰ = میانگین ۶۰؛ انبارگردانی دوم به ۶۰ (نه ۵۰ ← ۵۶٫۶۷)
        Assert.Equal(60m, walk.Value);
        Assert.Equal(30m, walk.Qty);
        Assert.Empty(walk.Warnings);
    }

    [Fact]
    public void Walk_MovementWithoutAnyDate_SkippedWithWarning_CreationDateFallbackKept()
    {
        var undated = new ErpInventoryTransaction { InventoryItemTransactionType = 1, Purpose = "خرید", Qty = 99 };
        var creationOnly = new ErpInventoryTransaction { InventoryItemTransactionType = -1, Purpose = "انتقال", Qty = 5, CreationDate = "2026-09-24T10:00:00" };

        var walk = AppMovingAverage.Walk(new[] { Tx(1, "انبارگردانی", 10, "2026-09-22"), undated, creationOnly }, Today,
            new AppWalkPrices { OpeningFee = 50m });

        Assert.Equal(50m, walk.Value);
        Assert.Equal(5m, walk.Qty); // خروج با creationDate پیموده شد
        Assert.Contains(PricingWarnings.MovementsWithoutDate(1), walk.Warnings);
    }

    /// <summary>
    /// شکر: واحد کالا گرم، PFA = کیسه‌ی ۱۰۰۰ گرمی (unitFactor ۱۰۰۰). سطر فاکتور به واحد PFA → ÷ ۱۰۰۰؛
    /// سطر به واحد گرم → بدون تقسیم دوباره. گردش‌ها به کیسه‌اند و × ۱۰۰۰ به گرم می‌روند.
    /// </summary>
    [Fact]
    public async Task UnitFactor1000Variant_LastAndAveragePerBaseUnit()
    {
        const int Bag = 9, Sugar = 70;
        var erp = new FakeErpReader()
            .Product(7, Raw, "R-107", "شکر", Gram, "گرم", unitFactor: 1000)
            .Product(30, Final, "F-301", "شیرینی", Kg, "پرس")
            .RealBom(300, Ing(7, 500m, Gram))
            .Invoice(1, "2026-09-23", Sugar, 50_000m, unitId: Bag, qty: 2, referenceNos: "R-1")  // ۵۰ ریال/گرم
            .Invoice(2, "2026-09-24", Sugar, 60m, unitId: Gram, qty: 1000, referenceNos: "R-2")  // ۶۰ ریال/گرم
            .Moves(Sugar, Tx(1, "خرید", 2, "2026-09-23", "R-1"), Tx(1, "خرید", 1, "2026-09-24", "R-2"));
        erp.Pfas.Single(p => p.Id == Sugar).UnitId = Bag;

        var result = await Run(erp, Options(erp));

        var sugar = RawRow(result, Sugar);
        Assert.Equal(60m, sugar.LastPrice);                                   // سطر گرمی: بدون ÷ ۱۰۰۰
        Assert.Equal(Math.Round(160_000m / 3000m, 6), Math.Round(sugar.AvgPrice!.Value, 6)); // 2000 g @50 + 1000 g @60
        Assert.DoesNotContain(sugar.Warnings, w => w.Contains("تبدیل واحد"));

        var older = RawRow(await Run(erp, Options(erp, date: new DateOnly(2026, 9, 23))), Sugar);
        Assert.Equal(50m, older.LastPrice);                                   // سطر کیسه‌ای: 50,000 ÷ 1000
        Assert.Equal(50m, older.AvgPrice);
        Assert.Equal(30_000m, Assert.Single(result.Rows, r => r.PfaId == 300).LastPrice); // 500 g × 60
    }

    [Fact]
    public async Task UseStock_ActiveInventoryItemPreferredOverEarlierInactive()
    {
        var erp = SpinachDish();
        erp.Inventory!.Add(new ErpInventoryItem { Id = 111, FacilityId = Facility, PfaId = Spinach, ProductId = 1, IsActive = false });
        erp.Inventory!.Add(new ErpInventoryItem { Id = 222, FacilityId = Facility, PfaId = Spinach, ProductId = 1, IsActive = true });
        erp.Transactions[111] = new List<ErpInventoryTransaction> { Tx(1, "انبارگردانی", 1, "2026-09-22") };
        erp.Transactions[222] = new List<ErpInventoryTransaction> { Tx(1, "انبارگردانی", 1, "2026-09-22") };

        await Run(erp, Options(erp, openingFees: new() { [Spinach] = 50m }));

        Assert.Equal(new[] { 222 }, erp.TransactionCalls.ToArray());
        Assert.Empty(erp.InventoryItemIdCalls); // از موجودی انبار پیدا شد
    }

    [Theory]
    [InlineData(MultiVariantRules.Average, 200)]
    [InlineData(MultiVariantRules.Max, 300)]
    public async Task MultiVariant_TwoPricedOneUnpriced_CombinedByRule(string rule, int expected)
    {
        var erp = new FakeErpReader()
            .Product(2, Raw, "R-102", "ران مرغ", Kg, "کیلوگرم", 1, 21, 22)
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .RealBom(300, Ing(2, 1m, Kg, 20, 21, 22))
            .Invoice(1, "2026-09-23", 20, 100m, referenceNos: "R-20")
            .Invoice(2, "2026-09-23", 21, 300m, referenceNos: "R-21")
            .Moves(20, Tx(1, "خرید", 1, "2026-09-23", "R-20"))
            .Moves(21, Tx(1, "خرید", 1, "2026-09-23", "R-21"));   // ۲۲: نه فاکتور، نه قلم موجودی

        var o = Options(erp);
        o.MultiVariantRule = rule;
        var row = Assert.Single((await Run(erp, o)).Rows, r => r.PfaId == 300);

        Assert.Equal(expected, row.LastPrice);
        Assert.Equal(expected, row.AvgPrice);
        Assert.False(row.IncompleteAvg);
    }

    [Fact]
    public void Index_WeightedSameUnitLines_IncludesZeroFee_SameReferenceLaterInvoiceWins()
    {
        var d1 = new DateOnly(2026, 9, 23);
        var d2 = new DateOnly(2026, 9, 24);
        var index = new PurchaseInvoiceIndex(new[]
        {
            new CachedPurchaseInvoice { Id = 1, Date = d1, Status = 2, Lines = new[] { (11, 1m, 1, 100m), (11, 3m, 1, 200m), (11, 5m, 1, 0m) } },
            new CachedPurchaseInvoice { Id = 3, Date = d2, Status = 2, ReferenceNos = new[] { "R" }, Lines = new[] { (10, 1m, 1, 70m) } },
            new CachedPurchaseInvoice { Id = 2, Date = d1, Status = 2, ReferenceNos = new[] { "R" }, Lines = new[] { (10, 1m, 1, 50m) } },
            new CachedPurchaseInvoice { Id = 4, Date = d2, Status = 1, ReferenceNos = new[] { "R" }, Lines = new[] { (10, 1m, 1, 999m) } }
        });

        Assert.Equal(700m / 9m, index.LastOnOrBefore(11, d1)!.Fee);
        Assert.Equal(70m, index.ByReference("R", 10)!.Fee);    // دو فاکتور تأییدشده با یک رسید: جدیدتر
        Assert.Equal(3, index.ApprovedInvoiceCount);
        Assert.Equal(2, index.FirstOnOrAfter(10, d1)!.InvoiceId);
        Assert.Null(index.ByReference("R", 11));
    }

    [Fact]
    public async Task InvoiceCache_ApprovedDetailOlderThan24h_Refetched()
    {
        var erp = new FakeErpReader()
            .Invoice(1, "2026-09-23", Spinach, 100m)
            .Invoice(2, "2026-09-24", Spinach, 110m);
        await Refresh(erp);
        Assert.Equal(2, erp.InvoiceDetailCalls.Count);

        using (var db = new AppDbContext(_db))
        {
            db.PurchaseInvoiceCaches.Single(c => c.Id == 1).FetchedAt = DateTime.UtcNow.AddHours(-25);
            db.SaveChanges();
        }
        // ویرایش سطر در ERP بدون تغییر امضا (مثل ERP واقعی که lastModified ندارد)
        erp.InvoiceDetails[1]!.Items![0].Fee = 105m;

        var result = await Refresh(erp);
        Assert.Equal(new[] { 1, 1, 2 }, erp.InvoiceDetailCalls.OrderBy(x => x));
        Assert.Equal(105m, result.Index.LastOnOrBefore(Spinach, new DateOnly(2026, 9, 23))!.Fee);

        await Refresh(erp); // تازه شد؛ دوباره خوانده نمی‌شود
        Assert.Equal(3, erp.InvoiceDetailCalls.Count);
    }

    [Fact]
    public async Task InvoiceCache_EmptyListWhileCacheHasRows_KeepsCache()
    {
        var erp = new FakeErpReader().Invoice(1, "2026-09-23", Spinach, 100m);
        await Refresh(erp);

        erp.InvoiceHeaders.Clear();
        var result = await Refresh(erp);

        Assert.Equal(1, result.Index.ApprovedInvoiceCount);
        using var db = new AppDbContext(_db);
        Assert.Equal(1, db.PurchaseInvoiceCaches.Count());
    }

    [Fact]
    public async Task InvoiceCache_NonFatalListError_KeepsCacheAndFlags_FatalThrows()
    {
        var erp = new FakeErpReader().Invoice(1, "2026-09-23", Spinach, 100m);
        await Refresh(erp);

        erp.InvoiceListError = new ErpException("bad request", 422, "");
        var result = await Refresh(erp);
        Assert.True(result.ListUnavailable);
        Assert.Equal(1, result.Index.ApprovedInvoiceCount);

        erp.InvoiceListError = new ErpException("down", 503, "");
        await Assert.ThrowsAsync<ErpException>(() => Refresh(erp));
    }

    private PricingRunService AppRunService(FakeErpReader erp)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISettingsService>(new OpeningBalanceTests.Settings(new PricingSettings
        {
            ErpBaseUrl = "http://erp.test", ErpUsername = "u", ErpPasswordEncrypted = "e", ReferenceFacilityId = Facility
        }));
        services.AddSingleton<IErpClientFactory>(new OpeningBalanceTests.Factory(erp));
        services.AddScoped(_ => new AppDbContext(_db));
        services.AddScoped<IOpeningBalanceStore, OpeningBalanceStore>();
        services.AddScoped<IPurchaseInvoiceCacheService, PurchaseInvoiceCacheService>();
        return new PricingRunService(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<PricingRunService>.Instance);
    }

    [Fact]
    public async Task RunService_AppMode_UnreadableInvoiceAndListError_BecomeRunWarnings()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 100m)
            .Invoice(2, "2026-09-24", Spinach, 110m)
            .Moves(Spinach, Tx(1, "خرید", 1, "2026-09-23"));
        erp.InvoiceDetails[2] = null; // succeeded=false

        var runs = AppRunService(erp);
        var (first, _) = await runs.ComputeAsync(Today, SnapshotSources.Manual, "fin", null, CancellationToken.None);
        Assert.Contains(PricingWarnings.InvoicesUnreadable(1), first.RunWarnings);
        Assert.Equal(100m, RawRow(first).LastPrice);

        erp.InvoiceListError = new ErpException("bad request", 422, "");
        var (second, _) = await runs.ComputeAsync(Today, SnapshotSources.Manual, "fin", null, CancellationToken.None);
        Assert.Contains(PricingWarnings.InvoiceListUnavailable, second.RunWarnings);
        Assert.Equal(100m, RawRow(second).LastPrice); // از کش قبلی

        erp.InvoiceListError = new ErpException("down", 503, "");
        await Assert.ThrowsAsync<ErpException>(() => runs.ComputeAsync(Today, SnapshotSources.Manual, "fin", null, CancellationToken.None));
    }

    // ------------------------------------------------------------------ ERP reader paths

    private sealed class StubClient : IErpClient
    {
        private readonly Func<string, string> _handler;
        public List<string> Paths { get; } = new();
        public StubClient(Func<string, string> handler) => _handler = handler;
        public Task<string> GetAsync(string path, CancellationToken ct = default)
        {
            Paths.Add(path);
            try { return Task.FromResult(_handler(path)); }
            catch (Exception ex) { return Task.FromException<string>(ex); }
        }
    }

    [Fact]
    public async Task ErpReader_NewReads_PathsShapesAndNonFatalNull()
    {
        var client = new StubClient(path => path switch
        {
            _ when path.StartsWith("product-feature-applicabilities/2001001/boms/2026-10-04/ingredients") =>
                """{"succeeded":true,"result":{"totalItems":1,"items":[{"id":1,"productId":1001037,"qty":1.64572,"unitId":3,"productFeatureApplicabilities":[]}]}}""",
            _ when path.StartsWith("purchase-invoices/18656") =>
                """{"succeeded":true,"result":{"id":18656,"date":"2026-09-23T00:00:00","status":2,"items":[{"productFeatureApplicabilityId":1005001,"qty":20,"unitId":3,"fee":8068350.00}],"inventoryTransactions":[{"inventoryTransactionId":16,"referenceNo":"1405-01-01-0000010"}]}}""",
            _ when path.StartsWith("purchase-invoices?") =>
                """{"succeeded":true,"result":{"totalItems":1,"items":[{"id":18656,"date":"2026-09-23T00:00:00","status":2,"total":177503700.00,"items":null}]}}""",
            _ when path.StartsWith("inventory-items?FacilityId=1044&ProductFeatureApplicabilityId=1001037") =>
                """{"succeeded":true,"result":{"totalItems":1,"items":[{"id":20903,"facilityId":1044,"productFeatureApplicabilityId":1001037,"isActive":true}]}}""",
            _ when path.StartsWith("inventory-items/20903/transactions") =>
                """{"succeeded":true,"result":{"totalItems":1,"items":[{"inventoryItemTransactionType":-1,"purpose":"انتقال","referenceNo":"1405-01-02-0000229","creationDate":"2026-10-03T13:24:54.963","occuredOn":"2026-10-03T00:00:00","qty":10.0,"remaining":22.8}]}}""",
            _ => """{"succeeded":false,"result":null,"error":{"code":4001,"message":"خطایی رخ داده است"}}"""
        });
        var reader = new ErpReader(client);

        var ing = Assert.Single((await reader.GetBomIngredientsAsync(2001001, Today))!);
        Assert.Equal((1001037, 1.64572m, 3), (ing.ProductId, ing.Qty, ing.UnitId));
        Assert.Null(await reader.GetBomIngredientsAsync(1001037, Today)); // succeeded=false → null

        var header = Assert.Single(await reader.GetPurchaseInvoicesAsync());
        Assert.Equal((18656, 2, 177503700.00m), (header.Id, header.Status, header.Total));

        var inv = (await reader.GetPurchaseInvoiceAsync(18656))!;
        Assert.Equal(8068350.00m, Assert.Single(inv.Items!).Fee);
        Assert.Equal("1405-01-01-0000010", Assert.Single(inv.InventoryTransactions!).ReferenceNo);
        Assert.Null(await reader.GetPurchaseInvoiceAsync(1));

        Assert.Equal(20903, await reader.GetInventoryItemIdAsync(1044, 1001037));
        var tx = Assert.Single((await reader.GetInventoryItemTransactionsAsync(20903))!);
        Assert.Equal((-1, "انتقال", 10m), (tx.InventoryItemTransactionType, tx.Purpose, tx.Qty));
        Assert.Null(await reader.GetInventoryItemTransactionsAsync(1));

        var fatal = new ErpReader(new StubClient(_ => throw new ErpException("down", 503, "")));
        await Assert.ThrowsAsync<ErpException>(() => fatal.GetBomIngredientsAsync(1, Today));
        await Assert.ThrowsAsync<ErpException>(() => fatal.GetInventoryItemTransactionsAsync(1));
    }
}
