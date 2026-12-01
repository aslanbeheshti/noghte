using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-pricing-bom-item-own-average.md: میانگین متحرک خود کالای BOM‌دارِ موجود در انبار مبنا.
/// پیاز (خام، PFA 10): انبارگردانی ۱۰ با فی ۱۰۰ در ۰۹-۲۲، خرید ۱۰ با فاکتور ۲۰۰ در ۰۹-۲۴ → میانگین ۱۰۰ تا ۰۹-۲۳ و ۱۵۰ از ۰۹-۲۴.
/// پیاز آماده (نیمه‌ساخته، PFA 200، BOM = ۲ کیلو پیاز): انبارگردانی ۵ با فی ۱۵۰ در ۰۹-۲۲، تولید ۵ در ۰۹-۲۳ (بهای BOM ۲۰۰)،
/// تولید ۵ در ۰۹-۲۵ (بهای BOM ۳۰۰)، خروج ۵ در ۰۹-۲۶ → میانگین ۳۲۵۰ ÷ ۱۵ = ۲۱۶٫۶۷ (جمع BOM روز مبنا = ۳۰۰).
/// </summary>
public sealed class BomOwnAverageTests
{
    private const int Kg = 1, Raw = 1, Semi = 2, Final = 3, Facility = 1, Onion = 10, Prep = 200, Dish = 300, Sauce = 400;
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

    private static readonly Dictionary<int, decimal> Fees = new() { [Onion] = 100m, [Prep] = 150m };

    private static PricingEngineOptions Options(FakeErpReader erp, Dictionary<int, decimal>? fees = null, string source = PriceSources.App) => new()
    {
        PriceSource = source,
        Invoices = Index(erp),
        OpeningFees = fees ?? Fees,
        Date = Today,
        Today = Today,
        FacilityId = Facility,
        MaxConcurrency = 6
    };

    private static Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions o)
        => new PricingEngine(erp, o).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>قلم موجودی انبار مبنا (شناسه = ۲۰۰۰۰ + PFA، همان قلم گردش‌های fake) با گردش‌ها.</summary>
    private static FakeErpReader Stocked(FakeErpReader erp, int productId, int pfaId, params ErpInventoryTransaction[] txs)
    {
        erp.Moves(pfaId, txs);
        erp.Inventory!.Add(new ErpInventoryItem { Id = 20000 + pfaId, FacilityId = Facility, PfaId = pfaId, ProductId = productId, OnHandQty = 1, IsActive = true });
        return erp;
    }

    private static FakeErpReader OnionErp(bool stockPrep = true)
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "1001001", "پیاز", Kg, "کیلوگرم")
            .Product(20, Semi, "2003002", "پیاز آماده", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "خوراک", Kg, "پرس")
            .RealBom(Prep, Ing(1, 2m, Kg))
            .RealBom(Dish, Ing(20, 1m, Kg))
            .Invoice(1, "2026-09-24", Onion, 200m, qty: 10, referenceNos: "R-1");
        Stocked(erp, 1, Onion,
            Tx(1, "انبارگردانی", 10, "2026-09-22"),
            Tx(1, "خرید", 10, "2026-09-24", "R-1"));
        if (stockPrep)
            Stocked(erp, 20, Prep,
                Tx(1, "انبارگردانی", 5, "2026-09-22"),
                Tx(1, "تولید", 5, "2026-09-23"),
                Tx(1, "تولید", 5, "2026-09-25"),
                Tx(-1, "انتقال", 5, "2026-09-26"));
        return erp;
    }

    private static PricedRow Row(PricingRunResult r, int pfaId) => Assert.Single(r.Rows, x => x.PfaId == pfaId);

    // ------------------------------------------------------------------ engine

    [Fact]
    public async Task StockedSemi_OpeningFee_ProductionAtDayBomCost_OutflowAtAverage_ParentUsesWalk_LastPriceUnchanged()
    {
        var erp = OnionErp();
        var result = await Run(erp, Options(erp));

        var prep = Row(result, Prep);
        Assert.Equal(216.6667m, Math.Round(prep.AvgPrice!.Value, 4)); // نه ۳۰۰ = جمع BOM روز مبنا
        Assert.Equal(400m, prep.LastPrice);                            // قاعده‌ی ۴: ۲ × آخرین خرید پیاز (۲۰۰)
        Assert.False(prep.IncompleteAvg);
        Assert.Contains(prep.Warnings, w => w.StartsWith("میانگین متحرک این کالا از روی موجودی خودش") && w.Contains("موجودی فعلی: ۱۰ کیلوگرم") && w.Contains("میانگین هر واحد: ۲۱۷ ریال"));
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, prep.Warnings);

        // ریشه‌ی DetailJson: میانگین پیمایش؛ اجزا فقط آخرین قیمت دارند (میانگین BOM روز مبنا نمایش داده نمی‌شود)
        Assert.Equal(prep.AvgPrice, prep.Detail.UnitAvg);
        var line = Assert.Single(prep.Detail.Children);
        Assert.Null(line.UnitAvg);
        Assert.Null(line.LineAvg);
        Assert.False(line.IncompleteAvg);
        Assert.Equal(200m, line.UnitLast);

        // والد (نهایی، بدون گردش) میانگین پیمایش جزء را می‌گیرد؛ یادداشت فقط روی خط درخت، نه در هشدارهای ردیف
        var dish = Row(result, Dish);
        Assert.Equal(prep.AvgPrice, dish.AvgPrice);
        Assert.Equal(400m, dish.LastPrice);
        var prepLine = Assert.Single(dish.Detail.Children);
        Assert.Contains(PricingWarnings.OwnStockAverageLine, prepLine.Warnings);
        Assert.Equal(prep.AvgPrice, prepLine.UnitAvg);                 // خط جزء: میانگین پیمایش خودش
        Assert.All(prepLine.Children, c => Assert.Null(c.LineAvg));    // زیرشاخه‌های آن: بدون میانگین BOM روز مبنا
        Assert.DoesNotContain(dish.Warnings, w => w.Contains(PricingWarnings.OwnStockAverageLine));

        // ماده اولیه بدون تغییر؛ گردش هر قلم فقط یک‌بار خوانده شد
        Assert.Equal(150m, Row(result, Onion).AvgPrice);
        Assert.Single(erp.TransactionCalls, id => id == 20000 + Prep);
        Assert.Single(erp.TransactionCalls, id => id == 20000 + Onion);
        Assert.DoesNotContain(erp.InventoryItemIdCalls, c => c.Item2 == Dish); // نهایی در موجودی نیست: پرسیده نمی‌شود
    }

    [Fact]
    public async Task NestedStockedSemi_UsesChildWalkAverageOnThatDay()
    {
        // سس (BOM = ۱ کیلو پیاز آماده) در ۰۹-۲۴ تولید شد: میانگین پیاز آماده در پایان ۰۹-۲۴ = ۱۷۵ (بعد از تولید ۰۹-۲۳)
        var erp = OnionErp()
            .Product(40, Semi, "2019011", "سس سوسیس کاری", Kg, "کیلوگرم")
            .RealBom(Sauce, Ing(20, 1m, Kg));
        Stocked(erp, 40, Sauce, Tx(1, "تولید", 2, "2026-09-24"));

        var sauce = Row(await Run(erp, Options(erp)), Sauce);

        Assert.Equal(175m, sauce.AvgPrice);
        Assert.Equal(400m, sauce.LastPrice);
    }

    [Fact]
    public async Task NoInventoryItem_KeepsBaseDateRollUp()
    {
        var erp = OnionErp(stockPrep: false);
        var prep = Row(await Run(erp, Options(erp)), Prep);

        Assert.Equal(300m, prep.AvgPrice); // ۲ × ۱۵۰
        Assert.DoesNotContain(prep.Warnings, w => w.Contains("گردش موجودی خود کالا"));
        Assert.DoesNotContain(PricingWarnings.OwnWalkUnavailable, prep.Warnings);
    }

    [Fact]
    public async Task StockedButNoMovementsUntilBaseDate_KeepsBaseDateRollUp()
    {
        var erp = OnionErp(stockPrep: false);
        Stocked(erp, 20, Prep, Tx(1, "تولید", 5, "2026-10-10")); // بعد از تاریخ مبنا

        var prep = Row(await Run(erp, Options(erp)), Prep);
        Assert.Equal(300m, prep.AvgPrice);
        Assert.DoesNotContain(PricingWarnings.NoMovements, prep.Warnings);
    }

    [Fact]
    public async Task FirstStocktakeWithoutImportedFee_ValuedAtBomCostThatDay_WithWarning()
    {
        var erp = OnionErp();
        var prep = Row(await Run(erp, Options(erp, new Dictionary<int, decimal> { [Onion] = 100m })), Prep);

        // انبارگردانی ۰۹-۲۲ با بهای BOM همان روز (۲ × ۱۰۰): ۵@۲۰۰ + ۵@۲۰۰ + ۵@۳۰۰ = ۳۵۰۰ ÷ ۱۵
        Assert.Equal(Math.Round(3500m / 15m, 4), Math.Round(prep.AvgPrice!.Value, 4));
        Assert.Contains(PricingWarnings.StocktakeFromBomCost, prep.Warnings);
        Assert.Equal("فی انبارگردانی ایمپورت نشده؛ از بهای BOM همان روز", PricingWarnings.StocktakeFromBomCost);
        Assert.DoesNotContain(PricingWarnings.StocktakeFromFirstPurchase, prep.Warnings);
    }

    [Fact]
    public async Task IngredientWithoutAverageOnProductionDay_PartialBomCost_RowIncompleteWithWarning()
    {
        // نمک فقط از ۰۹-۲۵ گردش دارد: تولید ۰۹-۲۳ فقط بهای پیاز را دارد (ناقص).
        // نمک فاکتورش فقط بعد از تاریخ مبنا و فی ابتدای دوره ندارد → آخرین قیمت هم ندارد (انبارگردانی از اولین خرید)
        var erp = WithLateSaltInvoice(OnionErp(stockPrep: false)
            .Product(2, Raw, "1002002", "نمک", Kg, "کیلوگرم"));
        erp.BomIngredients[Prep] = new List<ErpIngredient> { Ing(1, 2m, Kg), Ing(2, 1m, Kg) };
        Stocked(erp, 2, 20, Tx(1, "انبارگردانی", 10, "2026-09-25"));
        Stocked(erp, 20, Prep, Tx(1, "تولید", 5, "2026-09-23"));

        var prep = Row(await Run(erp, Options(erp, new Dictionary<int, decimal> { [Onion] = 100m })), Prep);

        Assert.Equal(200m, prep.AvgPrice);
        Assert.True(prep.IncompleteAvg);
        Assert.Contains(PricingWarnings.BomCostIncomplete, prep.Warnings);
        // میانگین از گردش خود کالا ناقص است و نمک آخرین قیمت هم ندارد: متن گردش خود کالا، نه «اجزا میانگین ندارند»
        Assert.True(prep.IncompleteLast);
        Assert.Contains(PricingWarnings.OwnWalkAvgAndLastIncomplete, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, prep.Warnings);
    }

    [Fact]
    public async Task OwnWalkAverageIncomplete_LastComplete_OwnWalkText()
    {
        // مثل بالا، ولی نمک آخرین قیمت خرید دارد → فقط میانگین گردش خود کالا ناقص است
        var erp = OnionErp(stockPrep: false)
            .Product(2, Raw, "1002002", "نمک", Kg, "کیلوگرم")
            .Invoice(2, "2026-09-25", 20, 10m, qty: 1, referenceNos: "R-S");
        erp.BomIngredients[Prep] = new List<ErpIngredient> { Ing(1, 2m, Kg), Ing(2, 1m, Kg) };
        Stocked(erp, 2, 20, Tx(1, "انبارگردانی", 10, "2026-09-25"));
        Stocked(erp, 20, Prep, Tx(1, "تولید", 5, "2026-09-23"));

        var prep = Row(await Run(erp, Options(erp, new Dictionary<int, decimal> { [Onion] = 100m, [20] = 10m })), Prep);

        Assert.False(prep.IncompleteLast);
        Assert.True(prep.IncompleteAvg);
        Assert.Contains(PricingWarnings.OwnWalkAvgIncomplete, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteAvgOnly, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, prep.Warnings);
    }

    [Fact]
    public async Task OwnWalk_IngredientsFailed_GenericIncompleteText()
    {
        var erp = OnionErp();
        erp.BomIngredients[Prep] = null; // ERP: succeeded=false

        var prep = Row(await Run(erp, Options(erp)), Prep);

        Assert.True(prep.IncompleteLast);
        Assert.Contains(PricingWarnings.BomIngredientsUnavailable, prep.Warnings);
        Assert.Contains(PricingWarnings.IncompleteRow, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteLastOnly, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.OwnWalkAvgIncomplete, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.OwnWalkAvgAndLastIncomplete, prep.Warnings);
    }

    [Fact]
    public async Task TransactionsUnreadable_FallsBackToRollUp_WithWarnings()
    {
        var erp = OnionErp();
        erp.Transactions[20000 + Prep] = null; // ERP: succeeded=false

        var prep = Row(await Run(erp, Options(erp)), Prep);
        Assert.Equal(300m, prep.AvgPrice);
        Assert.Contains(PricingWarnings.OwnWalkUnavailable, prep.Warnings);
        Assert.Contains(PricingWarnings.TransactionsUnavailable, prep.Warnings);
    }

    [Fact]
    public async Task StockUnavailable_BomItemsUseRollUp_RunWarning_NoItemLookups()
    {
        var erp = OnionErp();
        erp.Inventory = null; // موجودی انبار مبنا خوانده نشد

        var result = await Run(erp, Options(erp));
        Assert.Equal(300m, Row(result, Prep).AvgPrice);
        Assert.Contains(PricingWarnings.StockUnavailableBomWalk, result.RunWarnings);
        Assert.DoesNotContain(erp.InventoryItemIdCalls, c => c.Item2 == Prep || c.Item2 == Dish);
    }

    [Fact]
    public async Task ErpSource_StockedSemiUnchanged_NoTransactionReads()
    {
        var erp = OnionErp().WithDefaultPeriod().SimpleKardex(1, 10m, 1500m);
        erp.LastPrices[Onion] = 200m;

        var result = await Run(erp, Options(erp, source: PriceSources.Erp));

        var prep = Row(result, Prep);
        Assert.Equal(300m, prep.AvgPrice); // ۲ × میانگین کاردکس ۱۵۰
        Assert.Equal(400m, prep.LastPrice);
        Assert.Empty(erp.TransactionCalls);
        Assert.DoesNotContain(prep.Warnings, w => w.Contains("گردش موجودی خود کالا"));
    }

    // ------------------------------------------------------------------ pure walk

    [Fact]
    public void Walk_InflowCost_ProductionTransferAtDayCost_PurchaseAtInvoice_RebaseAtDayCost()
    {
        var txs = new[]
        {
            Tx(1, "انبارگردانی", 4, "2026-09-22"),
            Tx(1, "تولید", 4, "2026-09-23"),
            Tx(1, "انتقال", 2, "2026-09-24"),
            Tx(1, "خرید", 2, "2026-09-25", "R"),
            Tx(-1, "انتقال", 15, "2026-09-26"),
            Tx(1, "انبارگردانی", 6, "2026-09-27")
        };
        decimal? DayCost(DateOnly d) => d.Day * 10m; // ۰۹-۲۳ → ۲۳۰ ...
        var prices = new AppWalkPrices { OpeningFee = 100m, LinkedFee = r => r == "R" ? 500m : null, LastFeeOnOrBefore = _ => 999m, InflowCost = DayCost };
        var steps = new List<AppWalkStep>();
        var walk = AppMovingAverage.Walk(txs, Today, prices, steps);

        Assert.Equal(AppCostSource.OpeningFee, steps[0].CostSource);
        Assert.Equal((AppCostSource.BomCost, 230m), (steps[1].CostSource, steps[1].UnitCost));
        Assert.Equal((AppCostSource.BomCost, 240m), (steps[2].CostSource, steps[2].UnitCost));
        Assert.Equal((AppCostSource.LinkedInvoice, 500m), (steps[3].CostSource, steps[3].UnitCost));
        Assert.Equal(AppCostSource.CurrentAverage, steps[4].CostSource);
        // Q منفی (−۳) → پایه‌گذاری دوباره با بهای BOM روز (۲۷۰)، نه آخرین فی خرید (۹۹۹)
        Assert.True(steps[5].Rebase);
        Assert.Equal((AppCostSource.BomCost, 270m), (steps[5].CostSource, steps[5].UnitCost));
        Assert.Equal(3m, walk.Qty);
        Assert.Equal(270m, walk.Value);

        // بدون InflowCost (ماده اولیه) رفتار قبلی: تولید/انتقال به میانگین جاری، پایه‌گذاری با آخرین فی خرید
        var raw = AppMovingAverage.Walk(txs, Today, new AppWalkPrices { OpeningFee = 100m, LinkedFee = prices.LinkedFee, LastFeeOnOrBefore = _ => 999m });
        Assert.Equal(999m, raw.Value);
    }

    [Fact]
    public void Walk_InflowCostNull_ProductionAtCurrentAverageWithWarning()
    {
        var walk = AppMovingAverage.Walk(new[] { Tx(1, "انبارگردانی", 4, "2026-09-22"), Tx(1, "تولید", 4, "2026-09-23") }, Today,
            new AppWalkPrices { OpeningFee = 100m, InflowCost = _ => null });
        Assert.Equal(100m, walk.Value);
        Assert.Contains(PricingWarnings.InflowWithoutBomCost, walk.Warnings);
    }

    [Fact]
    public void DayAverages_LongestPrefixWithDaysUpToDay_NoFutureLeak()
    {
        // ترتیب ثبت: ۰۹-۲۲، ۰۹-۲۴، ۰۹-۲۳ (دیرثبت‌شده)، ۰۹-۲۵
        var steps = new List<AppWalkStep>
        {
            new() { Day = new DateOnly(2026, 9, 22), AvgAfter = 10m },
            new() { Day = new DateOnly(2026, 9, 24), AvgAfter = 20m },
            new() { Day = new DateOnly(2026, 9, 23), AvgAfter = 30m, Warnings = { "x" } },
            new() { Day = new DateOnly(2026, 9, 25), AvgAfter = 40m }
        };
        var days = new AppDayAverages(steps, s => s.Warnings.Count > 0);

        Assert.Equal((null, false), days.At(new DateOnly(2026, 9, 21)));
        Assert.Equal((10m, false), days.At(new DateOnly(2026, 9, 22)));
        Assert.Equal((10m, false), days.At(new DateOnly(2026, 9, 23))); // گام ۰۹-۲۴ جلوی ۰۹-۲۳ است
        Assert.Equal((30m, true), days.At(new DateOnly(2026, 9, 24)));
        Assert.Equal((40m, true), days.At(new DateOnly(2026, 10, 30)));
    }

    // ------------------------------------------------------------------ kardex

    private static PricingSettings KardexSettings() => new()
    {
        PriceSource = PriceSources.App, ReferenceFacilityId = Facility, ReferenceFacilityTitle = "انبار مرکزی", ErpUsername = "u", ErpPasswordEncrypted = "x"
    };

    private static Task<RawKardex> Trace(FakeErpReader erp, int pfaId)
        => ItemKardexService.TraceAsync(erp, KardexSettings(), Index(erp), Fees, pfaId, new DateOnly(2026, 9, 23), Today, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task Kardex_StockedSemi_RawStyleTrace_ProductionRowsAtBomCostOfDay_ClosingEqualsEngine()
    {
        var erp = OnionErp();
        var k = await Trace(erp, Prep);

        Assert.True(k.OwnWalk);
        Assert.Equal(ProductKinds.Semi, k.Kind);
        Assert.Equal(ItemKardexService.OwnWalkNotice, k.Warnings[0]);
        Assert.Null(k.EmptyReason);

        // مانده‌ی ابتدای بازه: انبارگردانی ۵ با فی ایمپورت‌شده
        Assert.Equal((5m, 750m, 150m), (k.Opening!.Qty, k.Opening.Value, k.Opening.Avg));

        var prod1 = k.Rows[0];
        Assert.Equal(("تولید", nameof(AppCostSource.BomCost), "بهای BOM روز", 200m), (prod1.Purpose, prod1.CostSource, prod1.CostSourceLabel, prod1.UnitCost));
        Assert.Equal(175m, prod1.Avg);
        var prod2 = k.Rows[1];
        Assert.Equal(300m, prod2.UnitCost);
        var exit = k.Rows[2];
        Assert.Equal(nameof(AppCostSource.CurrentAverage), exit.CostSource);
        Assert.Equal(5m, exit.OutQty);

        // میانگین آخرین ردیف = KPI = موتور
        var engine = Row(await Run(OnionErp(), Options(OnionErp())), Prep);
        Assert.Equal(k.Rows[^1].Avg, k.ClosingAvg);
        Assert.Equal(engine.AvgPrice, k.ClosingAvg);
        Assert.Equal(400m, k.LastPrice);
        Assert.Equal(10m, k.ClosingQty);
        Assert.Equal(3, k.Daily.Count);
    }

    [Fact]
    public async Task Kardex_SemiWithoutInventoryItem_EmptyWithBomNotice()
    {
        var erp = OnionErp(stockPrep: false);
        var k = await Trace(erp, Prep);

        Assert.False(k.OwnWalk);
        Assert.Equal(ItemKardexService.BomItemNotice, k.Warnings[0]);
        Assert.Equal(PricingWarnings.NoInventoryItem, k.EmptyReason);
        Assert.Equal(300m, k.ClosingAvg); // همان جمع BOM روز مبنا
        Assert.Equal(400m, k.LastPrice);
    }

    // ------------------------------------------------------------------ هشدار ناقص بر اساس روش (plan-ns-shemroon-own-walk-incomplete-warnings)

    private const string SaltPrefix = "نمک: ";
    private const int SaltPfa = 20;

    /// <summary>
    /// فاکتور نمک فقط بعد از تاریخ مبنا (۱۰-۱۰، فی ۱۰) و فی ابتدای دوره‌ی نمک ایمپورت نشده: تا تاریخ مبنا نه خرید دارد
    /// نه جایگزین «فی ابتدای دوره» → واقعاً آخرین قیمت ندارد؛ ولی انبارگردانی‌اش از «اولین خرید» فی ۱۰ می‌گیرد (میانگین دارد).
    /// </summary>
    private static FakeErpReader WithLateSaltInvoice(FakeErpReader erp)
        => erp.Invoice(9, "2026-10-10", SaltPfa, 10m, qty: 1, referenceNos: "R-LATE");

    /// <summary>
    /// مثل ۲۰۱۱۰۰۲: پیاز آماده (گردش خودش) با BOM = ۲ پیاز + ۱ نمک. نمک آخرین قیمت خرید ندارد ولی میانگین دارد
    /// (انبارگردانی ۱۰ در ۰۹-۲۲ با فی ۱۰ از اولین خرید بعدی + رسید خرید بدون فاکتور در همان روز → «رسید بدون فاکتور تأییدشده»).
    /// </summary>
    private static FakeErpReader OwnWalkLastOnlyErp()
    {
        var erp = WithLateSaltInvoice(OnionErp()
            .Product(2, Raw, "1002002", "نمک", Kg, "کیلوگرم"));
        erp.BomIngredients[Prep] = new List<ErpIngredient> { Ing(1, 2m, Kg), Ing(2, 1m, Kg) };
        Stocked(erp, 2, SaltPfa,
            Tx(1, "انبارگردانی", 10, "2026-09-22"),
            Tx(1, "خرید", 5, "2026-09-22", "R-NONE"));
        return erp;
    }

    // نمک عمداً فی ابتدای دوره ندارد (وگرنه آخرین قیمت = فی ابتدای دوره می‌شد)
    private static Dictionary<int, decimal> OwnWalkFees => new() { [Onion] = 100m, [Prep] = 150m };

    [Fact]
    public async Task OwnWalk_OnlyLastIncomplete_LastOnlyText_NoIngredientAverageWalkWarnings()
    {
        var erp = OwnWalkLastOnlyErp();
        var result = await Run(erp, Options(erp, OwnWalkFees));
        var prep = Row(result, Prep);

        // پرچم‌ها همان قبل: آخرین قیمت ناقص (نمک ندارد)، میانگین (گردش خود کالا) کامل
        Assert.True(prep.IncompleteLast);
        Assert.False(prep.IncompleteAvg);
        Assert.Contains(PricingWarnings.IncompleteLastOnly, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteAvgOnly, prep.Warnings);

        // هشدار آخرین قیمت جزء می‌ماند؛ هشدارهای پیمایش میانگین اجزا نه
        Assert.Contains(SaltPrefix + PricingWarnings.NoLastPrice, prep.Warnings);
        Assert.DoesNotContain(SaltPrefix + PricingWarnings.ReceiptWithoutInvoice, prep.Warnings);
        Assert.DoesNotContain(prep.Warnings, w => w.Contains(": ") && PricingWarnings.IsAverageWalkWarning(w[(w.IndexOf(": ", StringComparison.Ordinal) + 2)..]));

        // خود نمک (ردیف ماده اولیه) هنوز هشدار پیمایش خودش را دارد
        Assert.Contains(PricingWarnings.ReceiptWithoutInvoice, Row(result, SaltPfa).Warnings);

        // والد بدون گردش با جزء تودرتوی گردش‌دار: زیرشاخه‌ی آن جزء هم بدون هشدار پیمایش میانگین؛ همان متن «فقط آخرین قیمت»
        var dish = Row(result, Dish);
        Assert.True(dish.IncompleteLast);
        Assert.False(dish.IncompleteAvg);
        Assert.Contains(PricingWarnings.IncompleteLastOnly, dish.Warnings);
        Assert.Contains(SaltPrefix + PricingWarnings.NoLastPrice, dish.Warnings);
        Assert.DoesNotContain(SaltPrefix + PricingWarnings.ReceiptWithoutInvoice, dish.Warnings);
    }

    [Fact]
    public async Task OwnWalk_PricesAndFlags_UnaffectedByWarningChanges()
    {
        var erp = OwnWalkLastOnlyErp();
        var result = await Run(erp, Options(erp, OwnWalkFees));
        var prep = Row(result, Prep);

        // تولید ۰۹-۲۳ به بهای BOM ۲×۱۰۰+۱۰ = ۲۱۰، تولید ۰۹-۲۵ به ۲×۱۵۰+۱۰ = ۳۱۰ → (۷۵۰+۱۰۵۰+۱۵۵۰) ÷ ۱۵
        Assert.Equal(Math.Round(3350m / 15m, 4), Math.Round(prep.AvgPrice!.Value, 4));
        Assert.Equal(400m, prep.LastPrice); // فقط پیاز؛ نمک آخرین قیمت ندارد
        Assert.Equal((true, false), (prep.Detail.IncompleteLast, prep.Detail.IncompleteAvg));
        var salt = Assert.Single(prep.Detail.Children, c => c.ProductId == 2);
        Assert.True(salt.IncompleteLast);
        Assert.Null(salt.UnitLast);
        Assert.Null(salt.UnitAvg); // درخت کالای گردش‌دار بدون میانگین اجزا (مثل قبل)
        Assert.Contains(PricingWarnings.ReceiptWithoutInvoice, salt.Warnings); // هشدار روی خط درخت دست نخورده

        var dish = Row(result, Dish);
        Assert.Equal(prep.AvgPrice, dish.AvgPrice);
        Assert.Equal(400m, dish.LastPrice);
        var saltRow = Row(result, SaltPfa);
        Assert.Equal(10m, saltRow.AvgPrice);
        Assert.Null(saltRow.LastPrice);
    }

    [Fact]
    public async Task NonOwnBom_OnlyAvgIncomplete_AvgOnlyText_KeepsAllIngredientWarnings()
    {
        // پیاز آماده بدون گردش خودش؛ نمک آخرین قیمت خرید دارد ولی در انبار مبنا گردشی ندارد (میانگین ندارد)
        var erp = OnionErp(stockPrep: false)
            .Product(2, Raw, "1002002", "نمک", Kg, "کیلوگرم")
            .Invoice(2, "2026-09-24", SaltPfa, 50m, qty: 1, referenceNos: "R-2");
        erp.BomIngredients[Prep] = new List<ErpIngredient> { Ing(1, 2m, Kg), Ing(2, 1m, Kg) };

        var result = await Run(erp, Options(erp));
        var prep = Row(result, Prep);

        Assert.False(prep.IncompleteLast);
        Assert.True(prep.IncompleteAvg);
        Assert.Equal(450m, prep.LastPrice);
        Assert.Contains(PricingWarnings.IncompleteAvgOnly, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteLastOnly, prep.Warnings);
        // ردیف بدون گردش خودش: هشدارهای پیمایش میانگین اجزا مثل قبل منتقل می‌شوند
        var saltAvgWarnings = Row(result, SaltPfa).Warnings.Where(PricingWarnings.IsAverageWalkWarning).ToList();
        Assert.NotEmpty(saltAvgWarnings);
        Assert.All(saltAvgWarnings, w => Assert.Contains(SaltPrefix + w, prep.Warnings));
    }

    [Fact]
    public async Task BothIncomplete_KeepsGenericIncompleteRowText()
    {
        // نمک نه آخرین قیمت دارد نه میانگین؛ پیاز آماده بدون گردش خودش
        var erp = OnionErp(stockPrep: false)
            .Product(2, Raw, "1002002", "نمک", Kg, "کیلوگرم");
        erp.BomIngredients[Prep] = new List<ErpIngredient> { Ing(1, 2m, Kg), Ing(2, 1m, Kg) };

        var prep = Row(await Run(erp, Options(erp)), Prep);

        Assert.True(prep.IncompleteLast);
        Assert.True(prep.IncompleteAvg);
        Assert.Contains(PricingWarnings.IncompleteRow, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteLastOnly, prep.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteAvgOnly, prep.Warnings);
    }

    [Fact]
    public async Task NestedOwnWalkNode_KeepsItsOwnWalkWarningsOnParentRow()
    {
        // فی انبارگردانی پیاز آماده ایمپورت نشده → هشدار پیمایش خود آن جزء؛ میانگین والد از همان است، پس می‌ماند
        var erp = OnionErp();
        var dish = Row(await Run(erp, Options(erp, new Dictionary<int, decimal> { [Onion] = 100m })), Dish);

        Assert.Contains("پیاز آماده: " + PricingWarnings.StocktakeFromBomCost, dish.Warnings);
    }

    [Fact]
    public async Task ThreeLevels_OwnWalkTop_UnstockedMiddle_GrandchildAverageWalkWarningDropped()
    {
        // سس (گردش خودش) → پایه‌ی سس (نیمه‌ساخته بدون گردش) → نمک با «رسید بدون فاکتور تأییدشده»
        const int Base = 500;
        var erp = WithLateSaltInvoice(OnionErp()
            .Product(2, Raw, "1002002", "نمک", Kg, "کیلوگرم")
            .Product(50, Semi, "2019050", "پایه‌ی سس", Kg, "کیلوگرم")
            .Product(40, Semi, "2019011", "سس سوسیس کاری", Kg, "کیلوگرم")
            .RealBom(Base, Ing(2, 1m, Kg))
            .RealBom(Sauce, Ing(50, 1m, Kg)));
        Stocked(erp, 2, SaltPfa,
            Tx(1, "انبارگردانی", 10, "2026-09-22"),
            Tx(1, "خرید", 5, "2026-09-22", "R-NONE"));
        Stocked(erp, 40, Sauce, Tx(1, "تولید", 2, "2026-09-24"));

        var result = await Run(erp, Options(erp, OwnWalkFees));

        // ردیف بدون گردش (پایه) هشدار نمک را دارد؛ ردیف گردش‌دار (سس) نه، حتی از دو سطح پایین‌تر
        Assert.Contains(SaltPrefix + PricingWarnings.ReceiptWithoutInvoice, Row(result, Base).Warnings);
        var sauce = Row(result, Sauce);
        Assert.NotNull(sauce.AvgPrice);
        Assert.DoesNotContain(SaltPrefix + PricingWarnings.ReceiptWithoutInvoice, sauce.Warnings);
        Assert.Contains(SaltPrefix + PricingWarnings.NoLastPrice, sauce.Warnings);
    }

    [Fact]
    public async Task RawRow_GetsNoMethodSpecificIncompleteText()
    {
        // ماده اولیه جزء ندارد: متن‌های «برخی اجزا…» (فقط آخرین قیمت / فقط میانگین) به آن نمی‌خورد، مثل قبل
        var erp = OwnWalkLastOnlyErp();
        var salt = Row(await Run(erp, Options(erp, OwnWalkFees)), SaltPfa);

        Assert.Null(salt.LastPrice);
        Assert.Contains(PricingWarnings.NoLastPrice, salt.Warnings);
        Assert.DoesNotContain(PricingWarnings.LastFromOpeningFee, salt.Warnings);
        Assert.Equal(10m, salt.AvgPrice); // مسیر میانگین هنوز کار می‌کند
        Assert.DoesNotContain(PricingWarnings.IncompleteLastOnly, salt.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteAvgOnly, salt.Warnings);
        Assert.DoesNotContain(PricingWarnings.OwnWalkAvgIncomplete, salt.Warnings);
    }

    [Fact]
    public void IncompleteFor_And_AverageWalkPredicate()
    {
        Assert.Null(PricingWarnings.IncompleteFor(false, false));
        Assert.Equal(PricingWarnings.IncompleteRow, PricingWarnings.IncompleteFor(true, true));
        Assert.Equal(PricingWarnings.IncompleteLastOnly, PricingWarnings.IncompleteFor(true, false));
        Assert.Equal(PricingWarnings.IncompleteAvgOnly, PricingWarnings.IncompleteFor(false, true));
        Assert.Equal("برخی اجزا قیمت ندارند؛ جمع ناقص است", PricingWarnings.IncompleteRow); // متن قبلی بدون تغییر
        Assert.Equal(PricingWarnings.IncompleteRow, PricingWarnings.IncompleteFor(true, false, ingredientsFailed: true));
        Assert.Equal(PricingWarnings.OwnWalkAvgIncomplete, PricingWarnings.IncompleteFor(false, true, ownWalk: true));
        Assert.Equal(PricingWarnings.OwnWalkAvgAndLastIncomplete, PricingWarnings.IncompleteFor(true, true, ownWalk: true));
        Assert.Equal(PricingWarnings.IncompleteLastOnly, PricingWarnings.IncompleteFor(true, false, ownWalk: true));
        Assert.Equal("3 گردش بدون تاریخ (occuredOn و creationDate) کنار گذاشته شد", PricingWarnings.MovementsWithoutDate(3)); // متن قبلی
        Assert.True(PricingWarnings.IsAverageWalkWarning(PricingWarnings.OwnWalkUnavailable));

        Assert.True(PricingWarnings.IsAverageWalkWarning(PricingWarnings.ZeroStock));
        Assert.True(PricingWarnings.IsAverageWalkWarning(PricingWarnings.ReceiptWithoutInvoice));
        Assert.True(PricingWarnings.IsAverageWalkWarning(PricingWarnings.MovementsWithoutDate(3)));
        Assert.True(PricingWarnings.IsAverageWalkWarning(PricingWarnings.MovementsWithoutDate(12)));
        Assert.False(PricingWarnings.IsAverageWalkWarning(PricingWarnings.NoLastPrice));
        Assert.False(PricingWarnings.IsAverageWalkWarning(PricingWarnings.LastPriceIsToday));
        Assert.False(PricingWarnings.IsAverageWalkWarning(PricingWarnings.Cycle));
        Assert.False(PricingWarnings.IsAverageWalkWarning(PricingWarnings.EmptyBom));
        Assert.False(PricingWarnings.IsAverageWalkWarning(PricingWarnings.UnknownProduct));
        Assert.False(PricingWarnings.IsAverageWalkWarning(PricingWarnings.MissingConversion("گرم", "کیلوگرم")));
    }
}
