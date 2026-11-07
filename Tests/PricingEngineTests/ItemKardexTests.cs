using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// یک تست برای هر ردیف جدول I/O پلن plan-ns-shemroon-pricing-item-kardex.md (کاردکس قیمت کالا)،
/// به‌علاوه‌ی «میانگین آخرین گام ردیابی == Walk == موتور».
/// تاریخ‌ها: ۲۰۲۶-۰۹-۲۳ = ۱۴۰۵/۰۷/۰۱ (اول مهر) ... ۲۰۲۶-۱۰-۲۲ = ۱۴۰۵/۰۷/۳۰.
/// </summary>
public sealed class ItemKardexTests : IDisposable
{
    private const int Kg = 1, Raw = 1, Final = 3, Facility = 1, Spinach = 10;
    private static readonly DateOnly From = new(2026, 9, 23), To = new(2026, 10, 22);

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;

    public ItemKardexTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private static PricingSettings Settings(string source = PriceSources.App) => new()
    {
        PriceSource = source,
        ReferenceFacilityId = Facility,
        ReferenceFacilityTitle = "انبار مرکزی",
        ErpUsername = "u",
        ErpPasswordEncrypted = "x"
    };

    private static PurchaseInvoiceIndex Index(FakeErpReader erp)
        => new(erp.InvoiceDetails.Values.Where(d => d != null).Select(d => new CachedPurchaseInvoice
        {
            Id = d!.Id,
            Date = TehranTime.DayOf(d.Date),
            Status = d.Status,
            ReferenceNos = (d.InventoryTransactions ?? new()).Select(t => t.ReferenceNo ?? "").ToList(),
            Lines = (d.Items ?? new()).Select(i => (i.ProductFeatureApplicabilityId, i.Qty, i.UnitId, i.Fee)).ToList()
        }));

    private static readonly Dictionary<int, decimal> SpinachOpeningFee = new() { [Spinach] = 90m };

    /// <summary>
    /// اسفناج: انبارگردانی ۱۰ (فی ایمپورت ۹۰) و خروج ۴ پیش از بازه؛ در بازه خرید ۴ با فاکتور متصل (۱۰۰)، خروج ۲،
    /// خرید ۲ بدون فاکتور (آخرین خرید ۱۰۰) و انتقال ۵ (میانگین جاری).
    /// </summary>
    private static FakeErpReader SpinachErp()
        => new FakeErpReader()
            .Product(1, Raw, "1001037", "اسفناج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .RealBom(300, Ing(1, 1m, Kg))
            .Invoice(1, "2026-09-24", Spinach, 100m, referenceNos: "R-1")
            .Moves(Spinach,
                Tx(1, "انبارگردانی", 10, "2026-09-20"),
                Tx(-1, "تولید", 4, "2026-09-21"),
                Tx(1, "خرید", 4, "2026-09-24", "R-1"),
                Tx(-1, "تولید", 2, "2026-09-24"),
                Tx(1, "خرید", 2, "2026-09-26", "R-2"),
                Tx(1, "انتقال", 5, "2026-09-27"));

    private static Task<RawKardex> Trace(FakeErpReader erp, DateOnly from, DateOnly to, IReadOnlyDictionary<int, decimal>? fees = null, int pfaId = Spinach)
        => ItemKardexService.TraceAsync(erp, Settings(), Index(erp), fees ?? SpinachOpeningFee, pfaId, from, to, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

    // ------------------------------------------------------------------ Raw item, details

    [Fact]
    public async Task RawDetails_OneRowPerMovement_WithFeeSourceAndRunningAverage()
    {
        var k = await Trace(SpinachErp(), From, To);

        Assert.Equal(PriceSources.App, k.Mode);
        Assert.Equal("1001037", k.Code);
        Assert.Equal(4, k.Rows.Count);
        Assert.Equal(4, k.Movements);

        var buy = k.Rows[0];
        Assert.Equal(new DateOnly(2026, 9, 24), buy.Date);
        Assert.Equal("خرید", buy.Purpose);
        Assert.Equal("R-1", buy.ReferenceNo);
        Assert.Equal(4m, buy.InQty);
        Assert.Equal(100m, buy.UnitCost);
        Assert.Equal(nameof(AppCostSource.LinkedInvoice), buy.CostSource);
        Assert.Equal("فاکتور متصل", buy.CostSourceLabel);
        Assert.Equal(400m, buy.ValueIn);
        Assert.Equal(10m, buy.Qty);
        Assert.Equal(940m, buy.Value);
        Assert.Equal(94m, buy.Avg);

        var exit = k.Rows[1];
        Assert.Equal(2m, exit.OutQty);
        Assert.Equal(94m, exit.UnitCost);
        Assert.Equal(nameof(AppCostSource.CurrentAverage), exit.CostSource);
        Assert.Equal(188m, exit.ValueOut);
        Assert.Equal(94m, exit.Avg);

        var noInvoice = k.Rows[2];
        Assert.Equal(nameof(AppCostSource.LastPurchase), noInvoice.CostSource);
        Assert.Equal(100m, noInvoice.UnitCost);
        Assert.Contains(PricingWarnings.ReceiptWithoutInvoice, noInvoice.Warnings);
        Assert.Equal(95.2m, noInvoice.Avg);

        var transfer = k.Rows[3];
        Assert.Equal(nameof(AppCostSource.CurrentAverage), transfer.CostSource);
        Assert.Equal(95.2m, transfer.UnitCost);
        Assert.Equal(15m, transfer.Qty);
        Assert.Equal(95.2m, transfer.Avg);

        // هر ردیف قابل دنبال کردن با دست: مانده‌ی قبل + ورود − خروج = مانده، میانگین = ارزش ÷ مقدار
        decimal q = k.Opening!.Qty, v = k.Opening.Value;
        foreach (var r in k.Rows)
        {
            q += r.InQty - r.OutQty;
            v += r.ValueIn - r.ValueOut;
            Assert.Equal(q, r.Qty);
            Assert.Equal(v, r.Value);
            Assert.Equal(r.Value / r.Qty, r.Avg);
        }

        // آخرین ردیف = میانگین پایان بازه = KPI
        Assert.Equal(k.Rows[^1].Avg, k.ClosingAvg);
        Assert.Equal(15m, k.ClosingQty);
        Assert.Equal(100m, k.LastPrice);
    }

    [Fact]
    public async Task TraceFinalAvg_EqualsWalkAvg_EqualsEngineAvg()
    {
        // ضریب واحد ۲ و چند سناریوی فی، در چند تاریخ مبنا
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "برنج", Kg, "کیلوگرم", unitFactor: 2)
            .Product(30, Final, "F-301", "پلو", Kg, "پرس")
            .RealBom(300, Ing(1, 1m, Kg))
            .Invoice(1, "2026-09-24", Spinach, 300m, referenceNos: "R-1")
            .Invoice(2, "2026-10-02", Spinach, 360m)
            .Moves(Spinach,
                Tx(1, "انبارگردانی", 3, "2026-09-20"),
                Tx(-1, "تولید", 1, "2026-09-22"),
                Tx(1, "خرید", 4, "2026-09-24", "R-1"),
                Tx(-1, "تولید", 5, "2026-09-30"),
                Tx(1, "خرید", 2, "2026-10-03", "R-9"),
                Tx(-1, "انتقال", 1.5m, "2026-10-04"),
                Tx(1, "تولید", 1, "2026-10-06"));
        var fees = new Dictionary<int, decimal> { [Spinach] = 140m };

        foreach (var to in new[] { new DateOnly(2026, 9, 24), new DateOnly(2026, 10, 3), new DateOnly(2026, 10, 10) })
        {
            var k = await Trace(erp, From, to, fees);

            var engine = await new PricingEngine(erp, new PricingEngineOptions
            {
                PriceSource = PriceSources.App, Invoices = Index(erp), OpeningFees = fees, Date = to, Today = to, FacilityId = Facility
            }).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            var engineAvg = Assert.Single(engine.Rows, r => r.PfaId == Spinach).AvgPrice;

            var index = Index(erp);
            decimal? Fee(PurchasePriceLine? l) => l == null ? null : l.Fee / 2m; // UnitBasis(fee, 2)
            var walk = AppMovingAverage.Walk(erp.Transactions[20000 + Spinach]!, to, new AppWalkPrices
            {
                OpeningFee = 140m,
                LinkedFee = r => Fee(index.ByReference(r, Spinach)),
                LastFeeOnOrBefore = d => Fee(index.LastOnOrBefore(Spinach, d)),
                FirstFeeOnOrAfter = d => Fee(index.FirstOnOrAfter(Spinach, d)),
                QtyFactor = 2m
            });

            Assert.NotNull(engineAvg);
            Assert.Equal(engineAvg, walk.Value);
            Assert.Equal(engineAvg, k.ClosingAvg);
            var lastAvg = k.Rows.Count > 0 ? k.Rows[^1].Avg : k.Opening!.Avg;
            Assert.Equal(engineAvg, lastAvg);
            Assert.Equal(walk.Qty, k.ClosingQty);
        }
    }

    [Fact]
    public void WalkWithSteps_ReturnsIdenticalResult()
    {
        var erp = SpinachErp();
        var txs = erp.Transactions[20000 + Spinach]!;
        AppWalkPrices Prices() => new()
        {
            OpeningFee = 90m,
            LinkedFee = r => r == "R-1" ? 100m : null,
            LastFeeOnOrBefore = d => d >= new DateOnly(2026, 9, 24) ? 100m : null,
            FirstFeeOnOrAfter = _ => 100m
        };
        var plain = AppMovingAverage.Walk(txs, To, Prices());
        var steps = new List<AppWalkStep>();
        var traced = AppMovingAverage.Walk(txs, To, Prices(), steps);

        Assert.Equal(plain.Value, traced.Value);
        Assert.Equal(plain.Qty, traced.Qty);
        Assert.Equal(plain.Amount, traced.Amount);
        Assert.Equal(plain.Steps, traced.Steps);
        Assert.Equal(plain.Warnings, traced.Warnings);
        Assert.Equal(plain.Steps, steps.Count);
        Assert.Equal(plain.Value, steps[^1].AvgAfter);
    }

    // ------------------------------------------------------------------ Raw item, daily

    [Fact]
    public async Task RawDaily_OneRowPerDayWithMovement_ClosingOfDayIsOpeningOfNext()
    {
        var k = await Trace(SpinachErp(), From, To);

        Assert.Equal(new[] { new DateOnly(2026, 9, 24), new DateOnly(2026, 9, 26), new DateOnly(2026, 9, 27) }, k.Daily.Select(d => d.Date));
        var d24 = k.Daily[0];
        Assert.Equal(6m, d24.OpeningQty);
        Assert.Equal(540m, d24.OpeningValue);
        Assert.Equal(4m, d24.InQty);
        Assert.Equal(400m, d24.InValue);
        Assert.Equal(2m, d24.OutQty);
        Assert.Equal(188m, d24.OutValue);
        Assert.Equal(8m, d24.ClosingQty);
        Assert.Equal(752m, d24.ClosingValue);
        Assert.Equal(94m, d24.Avg);
        Assert.Equal(100m, d24.LastPrice);
        Assert.Equal(2, d24.Movements);

        Assert.Equal(k.Opening!.Qty, k.Daily[0].OpeningQty);
        for (var i = 0; i < k.Daily.Count; i++)
        {
            var d = k.Daily[i];
            Assert.Equal(d.ClosingQty, d.OpeningQty + d.InQty - d.OutQty);
            Assert.Equal(d.ClosingValue, d.OpeningValue + d.InValue - d.OutValue);
            if (i + 1 < k.Daily.Count)
            {
                Assert.Equal(d.ClosingQty, k.Daily[i + 1].OpeningQty);
                Assert.Equal(d.ClosingValue, k.Daily[i + 1].OpeningValue);
            }
        }
        Assert.Equal(k.ClosingAvg, k.Daily[^1].Avg);
        Assert.Contains(PricingWarnings.ReceiptWithoutInvoice, k.Daily[1].Warnings);
    }

    // ------------------------------------------------------------------ Opening row

    [Fact]
    public async Task OpeningRow_RangeStartsMidHistory_CarriesBalance()
    {
        var k = await Trace(SpinachErp(), new DateOnly(2026, 9, 25), To);

        Assert.NotNull(k.Opening);
        Assert.Equal(new DateOnly(2026, 9, 25), k.Opening!.Date);
        Assert.Equal(4, k.Opening.Movements);
        Assert.Equal(8m, k.Opening.Qty);
        Assert.Equal(752m, k.Opening.Value);
        Assert.Equal(94m, k.Opening.Avg);
        Assert.Equal(2, k.Rows.Count);
        Assert.Equal(new DateOnly(2026, 9, 26), k.Rows[0].Date);

        // بازه‌ی بدون گردش: فقط مانده؛ مانده‌ی پایان = مانده‌ی ابتدا
        var empty = await Trace(SpinachErp(), new DateOnly(2026, 10, 1), To);
        Assert.Empty(empty.Rows);
        Assert.Equal(15m, empty.Opening!.Qty);
        Assert.Equal(empty.Opening.Qty, empty.ClosingQty);
        Assert.Equal(empty.Opening.Avg, empty.ClosingAvg);
    }

    // ------------------------------------------------------------------ Re-base / negative

    [Fact]
    public async Task RebaseAndNegativeStock_RowsFlaggedWithWarning()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "اسفناج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .RealBom(300, Ing(1, 1m, Kg))
            .Invoice(1, "2026-09-20", Spinach, 120m)
            .Moves(Spinach,
                Tx(1, "انبارگردانی", 5, "2026-09-23"),
                Tx(-1, "تولید", 8, "2026-09-24"),
                Tx(1, "انبارگردانی", 10, "2026-09-25"));

        var k = await Trace(erp, From, To, new Dictionary<int, decimal> { [Spinach] = 100m });

        Assert.Equal(3, k.Rows.Count);
        var negative = k.Rows[1];
        Assert.Equal(-3m, negative.Qty);
        Assert.Contains(PricingWarnings.ComputedStockNegative, negative.Warnings);

        var rebase = k.Rows[2];
        Assert.True(rebase.Rebase);
        Assert.Contains(PricingWarnings.StocktakeRebased, rebase.Warnings);
        Assert.Equal(nameof(AppCostSource.LastPurchase), rebase.CostSource);
        Assert.Equal(120m, rebase.UnitCost);
        Assert.Equal(7m, rebase.Qty);
        Assert.Equal(840m, rebase.Value);
        // ارزش ورود پایه‌گذاری = خالص تغییر ارزش، تا مانده‌ها جمع‌پذیر بمانند
        Assert.Equal(840m - negative.Value, rebase.ValueIn);
        Assert.Equal(120m, k.ClosingAvg);
        Assert.Contains(k.Daily, d => d.Warnings.Contains(PricingWarnings.StocktakeRebased));
    }

    // ------------------------------------------------------------------ No movements

    [Fact]
    public async Task NoInventoryItem_EmptyWithReason()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "اسفناج", Kg, "کیلوگرم")
            .Invoice(1, "2026-09-24", Spinach, 100m);

        var k = await Trace(erp, From, To);

        Assert.Equal(PricingWarnings.NoInventoryItem, k.EmptyReason);
        Assert.Empty(k.Rows);
        Assert.Empty(k.Daily);
        Assert.Null(k.Opening);
        Assert.Null(k.ClosingAvg);
        Assert.Equal(100m, k.LastPrice);
    }

    [Fact]
    public async Task SemiTypeInErp_RawTraceCarriesBomNotice()
    {
        var erp = new FakeErpReader()
            .Product(1, 2, "S-1", "اسفناج پاک شده", Kg, "کیلوگرم")
            .Moves(Spinach, Tx(1, "تولید", 3, "2026-09-24"));

        var k = await Trace(erp, From, To);

        Assert.Equal(ProductKinds.Semi, k.Kind);
        Assert.Equal(ItemKardexService.BomItemNotice, k.Warnings[0]);
    }

    [Fact]
    public async Task NoMovementsUntilRangeEnd_EmptyWithReason()
    {
        var erp = SpinachErp();
        var k = await Trace(erp, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 10));
        Assert.Equal(PricingWarnings.NoMovements, k.EmptyReason);
        Assert.Empty(k.Rows);
    }

    // ------------------------------------------------------------------ BOM item

    private static CostNode Line(string title, decimal qty, decimal unitLast, decimal unitAvg) => new()
    {
        Title = title, Kind = ProductKinds.Raw, Qty = qty, UnitTitle = "کیلوگرم",
        UnitLast = unitLast, UnitAvg = unitAvg, LineLast = qty * unitLast, LineAvg = qty * unitAvg
    };

    private async Task Save(DateOnly date, int pfaId, decimal last, decimal avg, params CostNode[] lines)
    {
        await using var db = new AppDbContext(_options);
        await new SnapshotService(db).SaveAsync(new PricingRunResult
        {
            Date = date,
            Rows =
            {
                new PricedRow
                {
                    PfaId = pfaId, ProductId = pfaId / 10, Code = "S-" + pfaId, Title = "سس " + pfaId, Kind = ProductKinds.Semi, Unit = "کیلوگرم",
                    LastPrice = last, AvgPrice = avg,
                    Detail = new CostNode { PfaId = pfaId, Title = "سس", Qty = 1, LineLast = last, LineAvg = avg, UnitLast = last, UnitAvg = avg, Children = lines.ToList() }
                }
            }
        }, new SnapshotMeta { CreatedBy = "t", Source = SnapshotSources.Nightly });
    }

    private ItemKardexService Service(FakeErpReader? erp = null, PricingSettings? settings = null, PurchaseInvoiceIndex? index = null)
        => new(new AppDbContext(_options), new KardexSettings(settings ?? Settings()), new KardexFactory(erp ?? new FakeErpReader()),
            new FixedInvoiceCache(index ?? PurchaseInvoiceIndex.Empty), new FixedOpenings(SpinachOpeningFee));

    [Fact]
    public async Task BomItem_SavedDaysWithBothPricesAndChange_TreeSharesSumTo100()
    {
        await Save(new DateOnly(2026, 9, 20), 200, 80m, 75m, Line("گوجه", 2, 30m, 25m), Line("پیاز", 1, 20m, 25m));    // پیش از بازه
        await Save(new DateOnly(2026, 9, 24), 200, 100m, 90m, Line("گوجه", 2, 30m, 25m), Line("پیاز", 1, 40m, 40m));
        await Save(new DateOnly(2026, 9, 25), 200, 110m, 99m, Line("گوجه", 2, 35m, 30m), Line("پیاز", 1, 40m, 39m));
        await Save(new DateOnly(2026, 9, 26), 999, 5m, 5m);                                                            // روز بدون این کالا
        await Save(new DateOnly(2026, 9, 27), 200, 99m, 99m, Line("گوجه", 2, 29.5m, 30m), Line("پیاز", 1, 40m, 39m));

        var k = await Service().BomAsync(200, From, To);

        Assert.Null(k.EmptyReason);
        Assert.Equal("S-200", k.Code);
        Assert.Equal(new[] { new DateOnly(2026, 9, 24), new DateOnly(2026, 9, 25), new DateOnly(2026, 9, 27) }, k.Days.Select(d => d.Date));
        Assert.Equal(25m, k.Days[0].ChangeLast);   // نسبت به روز ذخیره‌شده‌ی پیش از بازه (۸۰ → ۱۰۰)
        Assert.Equal(20m, k.Days[0].ChangeAvg);    // ۷۵ → ۹۰
        Assert.Equal(10m, k.Days[1].ChangeLast);
        Assert.Equal(10m, k.Days[1].ChangeAvg);
        Assert.Equal(-10m, k.Days[2].ChangeLast);
        Assert.Equal(0m, k.Days[2].ChangeAvg);
        Assert.Equal(SnapshotSources.Nightly, k.Days[0].Source);

        foreach (var day in k.Days)
        {
            var tree = day.Tree!;
            Assert.Equal(2, tree.Lines.Count);
            Assert.Equal(100m, Math.Round(tree.Lines.Sum(l => l.ShareLast!.Value), 6));
            Assert.Equal(100m, Math.Round(tree.Lines.Sum(l => l.ShareAvg!.Value), 6));
            // خطوط BOM جمعشان همان قیمت ذخیره‌شده‌ی آن روز است
            Assert.Equal(day.LastPrice, tree.TotalLast);
            Assert.Equal(day.AvgPrice, tree.TotalAvg);
        }
        Assert.Equal(60m, k.Days[0].Tree!.Lines[0].ShareLast);
        Assert.Equal(40m, k.Days[0].Tree!.Lines[1].ShareLast);
    }

    [Fact]
    public async Task BomTree_UnitFactorPfa_LinesScaledToSavedPerBaseUnitPrice()
    {
        // BOM به ازای ۱ واحد PFA (۱۰۰) و قیمت ذخیره‌شده به ازای واحد پایه (÷ ۲ = ۵۰)
        await Save(new DateOnly(2026, 9, 24), 200, 50m, 50m, Line("گوجه", 2, 30m, 30m), Line("پیاز", 1, 40m, 40m));

        var tree = Assert.Single((await Service().BomAsync(200, From, To)).Days).Tree!;

        Assert.Equal(2m, tree.UnitFactor);
        Assert.Equal(50m, tree.TotalLast);
        Assert.Equal(1m, tree.Lines[0].Qty);
        Assert.Equal(30m, tree.Lines[0].LineLast);
        Assert.Equal(60m, tree.Lines[0].ShareLast);
    }

    [Fact]
    public async Task BomItem_NoSnapshotInRange_EmptyWithReason()
    {
        await Save(new DateOnly(2026, 9, 1), 200, 80m, 75m, Line("گوجه", 2, 40m, 37.5m));
        var k = await Service().BomAsync(200, From, To);
        Assert.Empty(k.Days);
        Assert.NotNull(k.EmptyReason);
        Assert.Equal("S-200", k.Code); // مشخصات از آخرین روز ذخیره‌شده‌ی قبلی
    }

    // ------------------------------------------------------------------ ERP down

    [Fact]
    public async Task ErpDown_RawReturns502WithPersianMessage()
    {
        var erp = SpinachErp();
        erp.ProductsError = new ErpException("connection refused", 0, "");

        var ex = await Assert.ThrowsAsync<KardexException>(() => Service(erp, index: Index(erp)).RawAsync(Spinach, From, To));
        Assert.Equal(502, ex.StatusCode);
        Assert.StartsWith("ERP در دسترس نیست", ex.Message);

        var controller = new KardexController(Service(erp, index: Index(erp)), new KardexSettings(Settings()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var result = Assert.IsType<ObjectResult>(await controller.Raw(Spinach, "2026-09-23", "2026-10-22", CancellationToken.None));
        Assert.Equal(502, result.StatusCode);
    }

    [Fact]
    public async Task RawViaService_AppMode_UsesInvoiceCacheAndOpeningFees()
    {
        var erp = SpinachErp();
        var k = await Service(erp, index: Index(erp)).RawAsync(Spinach, From, To);
        Assert.Equal(95.2m, k.ClosingAvg);
        Assert.Equal("انبار مرکزی", k.FacilityTitle);
        Assert.Equal(nameof(AppCostSource.LinkedInvoice), k.Rows[0].CostSource);
    }

    [Fact]
    public async Task ErpPriceSource_RawShowsNoticeAndSavedDailyPrices()
    {
        await Save(new DateOnly(2026, 9, 24), Spinach, 100m, 95m);
        var erp = SpinachErp();

        var k = await Service(erp, Settings(PriceSources.Erp)).RawAsync(Spinach, From, To);

        Assert.Equal(PriceSources.Erp, k.Mode);
        Assert.Equal(ItemKardexService.ErpModeNotice, k.Notice);
        Assert.Empty(k.Rows);
        var day = Assert.Single(k.Saved!);
        Assert.Equal(100m, day.LastPrice);
        Assert.Empty(erp.TransactionCalls); // بدون خواندن گردش از ERP
    }

    // ------------------------------------------------------------------ Excel

    [Fact]
    public async Task Excel_SameRowsAsScreen_WithJalaliDates()
    {
        var k = await Trace(SpinachErp(), From, To);

        using (var wb = new XLWorkbook(new MemoryStream(ExcelExportService.BuildKardexDetails("کاردکس", k, "ریال"))))
        {
            var ws = wb.Worksheet("ریز اسناد");
            Assert.True(ws.RightToLeft);
            Assert.Equal("شماره سند ERP", ws.Cell(2, 3).GetString());
            Assert.Equal("مانده ابتدای بازه", ws.Cell(3, 2).GetString());
            Assert.Equal(3 + k.Rows.Count, ws.LastRowUsed()!.RowNumber()); // ردیف مانده + یک ردیف به ازای هر گردش
            Assert.Equal("1405/07/02", ws.Cell(4, 1).GetString());
            Assert.Equal("R-1", ws.Cell(4, 3).GetString());
            Assert.Equal("فاکتور متصل", ws.Cell(4, 7).GetString());
            Assert.Equal(94m, ws.Cell(4, 12).GetValue<decimal>());
        }

        using (var wb = new XLWorkbook(new MemoryStream(ExcelExportService.BuildKardexDaily("کاردکس", k, "تومان"))))
        {
            var ws = wb.Worksheet("خلاصه روزانه");
            Assert.Equal(3 + k.Daily.Count, ws.LastRowUsed()!.RowNumber());
            Assert.Equal("1405/07/02", ws.Cell(4, 1).GetString());
            Assert.Equal(75m, ws.Cell(4, 9).GetValue<decimal>()); // ۷۵۲ ریال → ۷۵ تومان (گرد)
        }

        await Save(new DateOnly(2026, 9, 24), 200, 100m, 90m, Line("گوجه", 2, 30m, 25m), Line("پیاز", 1, 40m, 40m));
        var bom = await Service().BomAsync(200, From, To, false);
        using (var wb = new XLWorkbook(new MemoryStream(ExcelExportService.BuildKardexSaved("کاردکس", bom.Days, "ریال"))))
        {
            var ws = wb.Worksheet("قیمت روزانه");
            Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
            Assert.Equal("1405/07/02", ws.Cell(3, 1).GetString());
            Assert.Equal(100m, ws.Cell(3, 4).GetValue<decimal>());
        }
    }

    // ------------------------------------------------------------------ Role

    [Theory]
    [InlineData(Roles.Warehouse, 403)]
    [InlineData(Roles.Viewer, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Admin, 200)]
    [InlineData(null, 401)]
    public async Task RoleFilter_WarehouseGets403(string? role, int expected)
    {
        foreach (var name in new[] { "Items", "Raw", "Bom", "Excel" })
            Assert.Equal(expected, await PlatformMatrixTests.StatusFor(typeof(KardexController), name, role));
    }

    [Fact]
    public void Nav_KardexHiddenForWarehouse()
    {
        var html = File.ReadAllText(Path.Combine(SourceRoot(), "wwwroot", "pricing", "index.html"));
        Assert.Contains("data-v=\"kardex\" data-roles=\"Admin,Finance,Viewer\"", html);
        Assert.Contains("id=\"v-kardex\"", html);
    }

    /// <summary>ریشه‌ی پروژه از مسیر همین فایل (نه پوشه‌ی خروجی بیلد، که با OutDir جدا پیدا نمی‌شد)</summary>
    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    // ------------------------------------------------------------------ range

    [Fact]
    public void DefaultRange_IsCurrentJalaliMonth_AndInvalidRangeRejected()
    {
        Assert.Equal((From, To), ItemKardexService.JalaliMonth(new DateOnly(2026, 10, 5)));
        Assert.Throws<KardexException>(() => ItemKardexService.ValidateRange(To, From));
        Assert.Throws<KardexException>(() => ItemKardexService.ValidateRange(From, From.AddDays(400)));
    }

    // ------------------------------------------------------------------ trace branches

    [Fact]
    public async Task TraceBranches_UnvaluedExit_FirstPurchaseStocktake_RebaseAtZero_OpeningFee_UnvaluedInflow()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "اسفناج", Kg, "کیلوگرم")
            .Product(2, Raw, "R-2", "پیاز", Kg, "کیلوگرم")
            .Product(3, Raw, "R-3", "سیر", Kg, "کیلوگرم")
            .Invoice(1, "2026-09-25", Spinach, 50m)
            .Moves(Spinach,
                Tx(-1, "تولید", 2, "2026-09-23"),          // خروج پیش از هر نرخ
                Tx(1, "انبارگردانی", 10, "2026-09-24"),    // اولین انبارگردانی بدون فی ایمپورت → اولین خرید
                Tx(-1, "تولید", 8, "2026-09-25"),          // موجودی دقیقاً صفر
                Tx(1, "انبارگردانی", 5, "2026-09-26"))     // پایه‌گذاری دوباره در موجودی صفر
            .Moves(20, Tx(1, "انبارگردانی", 3, "2026-09-24"))
            .Moves(30, Tx(1, "انتقال", 4, "2026-09-24"));
        var fees = new Dictionary<int, decimal> { [20] = 70m };

        var k = await Trace(erp, From, To, fees);
        Assert.Equal(4, k.Rows.Count);

        var exit = k.Rows[0];
        Assert.Equal(nameof(AppCostSource.None), exit.CostSource);
        Assert.Null(exit.UnitCost);
        Assert.Equal(0m, exit.ValueOut);
        Assert.Contains(AppMovingAverage.TraceUnvaluedOut, exit.Warnings);
        Assert.Contains(PricingWarnings.ComputedStockNegative, exit.Warnings);

        var first = k.Rows[1];
        Assert.Equal(nameof(AppCostSource.FirstPurchase), first.CostSource);
        Assert.Equal(50m, first.UnitCost);
        Assert.Equal(100m, first.ValueOut); // ۲ خروج قبلی با نرخ همین ورود
        Assert.Contains(AppMovingAverage.TraceDeferredOutValued, first.Warnings);
        Assert.Contains(PricingWarnings.StocktakeFromFirstPurchase, first.Warnings);
        Assert.Equal(400m, first.Value);

        var zeroRebase = k.Rows[3];
        Assert.True(zeroRebase.Rebase);
        Assert.Equal(nameof(AppCostSource.LastPurchase), zeroRebase.CostSource);
        Assert.Contains(AppMovingAverage.TraceRebasedAtZero, zeroRebase.Warnings);
        Assert.DoesNotContain(PricingWarnings.StocktakeRebased, zeroRebase.Warnings);
        Assert.Equal(250m, zeroRebase.Value);

        decimal q = k.Opening!.Qty, v = k.Opening.Value;
        foreach (var r in k.Rows)
        {
            q += r.InQty - r.OutQty;
            v += r.ValueIn - r.ValueOut;
            Assert.Equal(q, r.Qty);
            Assert.Equal(v, r.Value);
        }

        var opening = Assert.Single((await Trace(erp, From, To, fees, 20)).Rows);
        Assert.Equal(nameof(AppCostSource.OpeningFee), opening.CostSource);
        Assert.Equal(70m, opening.UnitCost);

        var unvaluedIn = Assert.Single((await Trace(erp, From, To, fees, 30)).Rows);
        Assert.Equal(nameof(AppCostSource.None), unvaluedIn.CostSource);
        Assert.Null(unvaluedIn.UnitCost);
        Assert.Null(unvaluedIn.Avg);
        Assert.Contains(PricingWarnings.InflowWithoutCost, unvaluedIn.Warnings);
    }

    // ------------------------------------------------------------------ picker items

    private async Task SaveRows(DateOnly date, params PricedRow[] rows)
    {
        await using var db = new AppDbContext(_options);
        var result = new PricingRunResult { Date = date };
        result.Rows.AddRange(rows);
        await new SnapshotService(db).SaveAsync(result, new SnapshotMeta { CreatedBy = "t" });
    }

    private static PricedRow Row(int pfaId, string code, string title, string kind)
        => new() { PfaId = pfaId, ProductId = pfaId / 10, Code = code, Title = title, Kind = kind, Unit = "کیلوگرم", LastPrice = 1, AvgPrice = 1 };

    [Fact]
    public async Task Items_MergeSnapshotAndStock_SnapshotWins_SearchArabicLetters_SemiFirst_StockHasCode()
    {
        await SaveRows(new DateOnly(2026, 9, 1), Row(10, "OLD", "قدیمی", ProductKinds.Raw));
        await SaveRows(new DateOnly(2026, 9, 20),
            Row(10, "SNAP-10", "كاهو", ProductKinds.Raw),          // ك عربی
            Row(200, "S-200", "سس کاهو", ProductKinds.Semi));
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "کاهو استاک", Kg, "کیلوگرم")
            .Product(2, Raw, "R-2", "پیاز", Kg, "کیلوگرم")
            .Stock(1, 5)          // PFA 10، تکراری با snapshot
            .Stock(2, 3);         // PFA 20، فقط در انبار

        var all = await Service(erp).ItemsAsync(null);
        Assert.False(all.StockUnavailable);
        Assert.Equal(new DateOnly(2026, 9, 20), all.SnapshotDate);
        Assert.Equal(new[] { 200, 20, 10 }, all.Items.Select(i => i.PfaId));       // نیمه‌ساخته اول، بعد بر اساس کد
        Assert.Equal("SNAP-10", all.Items.Single(i => i.PfaId == 10).Code);         // snapshot برنده
        Assert.Equal("R-2", all.Items.Single(i => i.PfaId == 20).Code);             // کد از کاتالوگ

        var found = await Service(erp).ItemsAsync("کاهو");                          // ک فارسی
        Assert.Equal(new[] { 200, 10 }, found.Items.Select(i => i.PfaId));
    }

    [Fact]
    public async Task Items_StockUnavailable_WhenNullThrowsOrNotConfigured()
    {
        var nullStock = new FakeErpReader { Inventory = null };
        Assert.True((await Service(nullStock).ItemsAsync(null)).StockUnavailable);

        var failing = new FakeErpReader { InventoryError = new ErpException("down", 503, "") };
        Assert.True((await Service(failing).ItemsAsync(null)).StockUnavailable);

        var timeout = new FakeErpReader { InventoryError = new TaskCanceledException("timeout") };
        Assert.True((await Service(timeout).ItemsAsync(null)).StockUnavailable);

        var noFacility = Settings();
        noFacility.ReferenceFacilityId = null;
        Assert.True((await Service(new FakeErpReader(), noFacility).ItemsAsync(null)).StockUnavailable);
    }

    // ------------------------------------------------------------------ controller excel / errors

    private KardexController Controller(FakeErpReader erp, PricingSettings? settings = null)
        => new(Service(erp, settings, Index(erp)), new KardexSettings(settings ?? Settings()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static List<string> Sheets(IActionResult result)
    {
        var file = Assert.IsType<FileContentResult>(result);
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        return wb.Worksheets.Select(w => w.Name).ToList();
    }

    [Fact]
    public async Task ExcelController_DispatchesByKindViewAndMode()
    {
        var erp = SpinachErp();
        Assert.Equal("ریز اسناد", Sheets(await Controller(erp).Excel(Spinach, "raw", "details", "2026-09-23", "2026-10-22", CancellationToken.None))[0]);
        Assert.Equal("خلاصه روزانه", Sheets(await Controller(erp).Excel(Spinach, "raw", "daily", "2026-09-23", "2026-10-22", CancellationToken.None))[0]);

        await Save(new DateOnly(2026, 9, 24), 200, 100m, 90m, Line("گوجه", 2, 30m, 25m), Line("پیاز", 1, 40m, 40m));
        Assert.Equal(new[] { "قیمت روزانه" }, Sheets(await Controller(erp).Excel(200, "bom", null, "2026-09-23", "2026-10-22", CancellationToken.None)));

        var erpMode = Sheets(await Controller(erp, Settings(PriceSources.Erp)).Excel(Spinach, "raw", "details", "2026-09-23", "2026-10-22", CancellationToken.None));
        Assert.Equal(new[] { "قیمت روزانه", "یادداشت‌ها" }, erpMode);

        // هشدارهای گزارش (گردش ناقص، رسید بدون فاکتور) در برگه‌ی یادداشت‌ها
        var file = Assert.IsType<FileContentResult>(await Controller(erp).Excel(Spinach, "raw", "details", "2026-09-23", "2026-10-22", CancellationToken.None));
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        var notes = wb.Worksheet("یادداشت‌ها");
        Assert.Contains(notes.Column(1).CellsUsed(), c => c.GetString() == "انبار مبنا: انبار مرکزی");
        Assert.Contains(notes.Column(1).CellsUsed(), c => c.GetString() == PricingWarnings.ReceiptWithoutInvoice);
    }

    [Fact]
    public async Task UnknownPfa_Returns404WithPersianMessage()
    {
        var erp = SpinachErp();
        var ex = await Assert.ThrowsAsync<KardexException>(() => Service(erp, index: Index(erp)).RawAsync(999, From, To));
        Assert.Equal(404, ex.StatusCode);
        Assert.Equal("این کالا در فهرست کالاهای ERP پیدا نشد.", ex.Message);
    }

    [Fact]
    public async Task ErpTimeout_RawReturns502()
    {
        var erp = SpinachErp();
        erp.ProductsError = new TaskCanceledException("timeout");
        var ex = await Assert.ThrowsAsync<KardexException>(() => Service(erp, index: Index(erp)).RawAsync(Spinach, From, To));
        Assert.Equal(502, ex.StatusCode);
        Assert.Contains("ERP", ex.Message);
    }

    // ------------------------------------------------------------------ tree factor / nested shares

    [Fact]
    public void BuildTree_RoundedSavedPrice_FactorOne_GapReported_NestedSharesOfTotal()
    {
        var semi = new CostNode
        {
            Title = "سس", Kind = ProductKinds.Semi, Qty = 100m, UnitLast = 4.004m, LineLast = 400.4m,
            Children = { new CostNode { Title = "گوجه", Kind = ProductKinds.Raw, Qty = 1, UnitLast = 3m, LineLast = 3m },
                         new CostNode { Title = "نمک", Kind = ProductKinds.Raw, Qty = 1, UnitLast = 1m, LineLast = 1m } }
        };
        var root = new CostNode { Title = "خورش", LineLast = null, Children = { new CostNode { Title = "برنج", Kind = ProductKinds.Raw, Qty = 2, UnitLast = 300m, LineLast = 600m }, semi } };
        var json = System.Text.Json.JsonSerializer.Serialize(root, SnapshotService.DetailJsonOptions);

        var tree = ItemKardexService.BuildTree(json, 1000m, null)!; // قیمت ذخیره‌شده ۱۰۰۰.۴ به ۱۰۰۰ ریال گرد شده

        Assert.Equal(1m, tree.UnitFactor);
        Assert.Equal(1000.4m, tree.TotalLast);
        Assert.Equal(-0.4m, tree.GapLast);
        Assert.True(Math.Abs(tree.TotalLast!.Value - 1000m) < 1m);
        Assert.Equal(100m, Math.Round(tree.Lines.Sum(l => l.ShareLast!.Value), 6));

        var s = tree.Lines[1];
        Assert.Equal(Math.Round(400.4m / 1000.4m * 100m, 6), Math.Round(s.ShareLast!.Value, 6));
        Assert.Equal(Math.Round(3m / 4m * 400.4m / 1000.4m * 100m, 6), Math.Round(s.Children[0].ShareLast!.Value, 6));
        Assert.Equal(Math.Round(s.ShareLast.Value, 6), Math.Round(s.Children.Sum(c => c.ShareLast!.Value), 6));

        Assert.Equal(1m, ItemKardexService.SnapFactor(1.009m));
        Assert.Equal(2m, ItemKardexService.SnapFactor(2.004m));
        Assert.Equal(0.5m, ItemKardexService.SnapFactor(0.5001m));
    }

    // ------------------------------------------------------------------ stubs

    private sealed class KardexSettings : ISettingsService
    {
        private readonly PricingSettings _s;
        public KardexSettings(PricingSettings s) => _s = s;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_s);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "http://erp", Username = "u", Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    private sealed class KardexFactory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public KardexFactory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => _reader;
    }

    private sealed class FixedInvoiceCache : IPurchaseInvoiceCacheService
    {
        private readonly PurchaseInvoiceIndex _index;
        public FixedInvoiceCache(PurchaseInvoiceIndex index) => _index = index;
        public Task<PurchaseInvoiceRefreshResult> RefreshAsync(IErpReader reader, IProgress<PricingProgress>? progress, CancellationToken ct = default)
            => Task.FromResult(new PurchaseInvoiceRefreshResult { Index = _index });
        public Task<PurchaseInvoiceIndex> LoadIndexAsync(CancellationToken ct = default) => Task.FromResult(_index);
    }

    private sealed class FixedOpenings : IOpeningBalanceStore
    {
        private readonly IReadOnlyDictionary<int, decimal> _fees;
        public FixedOpenings(IReadOnlyDictionary<int, decimal> fees) => _fees = fees;
        public Task<IReadOnlyDictionary<int, decimal>> LoadFeesAsync(int facilityId, CancellationToken ct = default) => Task.FromResult(_fees);
    }
}
