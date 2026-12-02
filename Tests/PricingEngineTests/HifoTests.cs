using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-hifo-chosenprice-cogs.md: یک تست برای هر ردیف جدول I/O، چند واریانت، تبدیل واحد، منبع ERP،
/// ذخیره/جایگزینی/بازکردن، نقش‌ها، و اینکه با مسیر HIFO خاموش خروجی قیمت‌گذاری روز عوض نمی‌شود.
/// تاریخ‌ها: ۲۰۲۶-۰۹-۲۲ = ۱۴۰۴/۰۶/۳۱ … امروز = ۲۰۲۶-۱۰-۰۴.
/// </summary>
public sealed class HifoTests
{
    private const int Kg = 1, Gram = 2, Raw = 1, Semi = 2, Final = 3, Facility = 1;
    private const int Spinach = 10, Dish = 300;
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

    private static PricingEngineOptions Options(FakeErpReader erp, Dictionary<int, decimal>? fees = null, bool hifo = true,
        string rule = "avg", string source = PriceSources.App) => new()
    {
        PriceSource = source,
        Invoices = source == PriceSources.App ? Index(erp) : null,
        OpeningFees = fees,
        Date = Today,
        Today = Today,
        FacilityId = Facility,
        MultiVariantRule = rule,
        MaxConcurrency = 6,
        ComputeHifo = hifo
    };

    private static Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions o)
        => new PricingEngine(erp, o).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    private static PricedRow Row(PricingRunResult r, int pfaId) => Assert.Single(r.Rows, x => x.PfaId == pfaId);

    /// <summary>اسفناج (خام، PFA 10) ← غذا (نهایی، PFA 300، ۱ کیلو اسفناج).</summary>
    internal static FakeErpReader SpinachDish()
        => new FakeErpReader()
            .Product(1, Raw, "1001037", "اسفناج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .RealBom(Dish, Ing(1, 1m, Kg));

    /// <summary>میانگین متحرک ثابت: فقط انبارگردانی ابتدای کار با فی ایمپورت‌شده (خریدها رسید متصل ندارند).</summary>
    private static Dictionary<int, decimal> OpeningAvg(FakeErpReader erp, decimal fee)
    {
        erp.Moves(Spinach, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        return new Dictionary<int, decimal> { [Spinach] = fee };
    }

    // ------------------------------------------------------------------ I/O matrix

    [Fact]
    public async Task LastHighest_Last3IsQuantityWeighted_ChosenIsLast()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-23", Spinach, 500m, qty: 1)     // چهارمی: بیرون از ۳ خرید آخر
            .Invoice(2, "2026-09-25", Spinach, 90m, qty: 10)
            .Invoice(3, "2026-09-26", Spinach, 110m, qty: 30)
            .Invoice(4, "2026-09-27", Spinach, 120m, qty: 10);
        var fees = OpeningAvg(erp, 100m);

        var r = await Run(erp, Options(erp, fees));

        var raw = Row(r, Spinach);
        Assert.Equal(120m, raw.LastPrice);
        Assert.Equal(100m, raw.AvgPrice);
        Assert.Equal(108m, raw.Last3Price);
        Assert.Equal(3, raw.Last3Count);
        Assert.Equal(120m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last, raw.HifoSource);
        Assert.False(raw.IncompleteHifo);
        Assert.DoesNotContain(HifoWarnings.FewerThan3, raw.HifoWarnings!);
        Assert.Equal(120m, Row(r, Dish).HifoPrice);
    }

    [Fact]
    public async Task AvgHighest_ChosenIsAvg()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 100m, qty: 10)
            .Invoice(2, "2026-09-26", Spinach, 95m, qty: 10)
            .Invoice(3, "2026-09-27", Spinach, 90m, qty: 10);
        var fees = OpeningAvg(erp, 105m);

        var raw = Row(await Run(erp, Options(erp, fees)), Spinach);

        Assert.Equal(90m, raw.LastPrice);
        Assert.Equal(105m, raw.AvgPrice);
        Assert.Equal(95m, raw.Last3Price);
        Assert.Equal(105m, raw.HifoPrice);
        Assert.Equal(HifoSources.Avg, raw.HifoSource);
    }

    [Fact]
    public async Task Last3Highest_ChosenIsLast3()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 200m, qty: 30)
            .Invoice(2, "2026-09-26", Spinach, 100m, qty: 10)
            .Invoice(3, "2026-09-27", Spinach, 100m, qty: 10);
        var fees = OpeningAvg(erp, 120m);

        var raw = Row(await Run(erp, Options(erp, fees)), Spinach);

        Assert.Equal(160m, raw.Last3Price); // (6000+1000+1000)/50
        Assert.Equal(160m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last3, raw.HifoSource);
    }

    [Fact]
    public async Task FewerThan3Purchases_AveragesExisting_WithWarning()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 80m, qty: 30)
            .Invoice(2, "2026-09-27", Spinach, 100m, qty: 10);
        var fees = OpeningAvg(erp, 88m);

        var r = await Run(erp, Options(erp, fees));

        var raw = Row(r, Spinach);
        Assert.Equal(85m, raw.Last3Price);
        Assert.Equal(2, raw.Last3Count);
        Assert.Equal(100m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last, raw.HifoSource);
        Assert.Contains(raw.HifoWarnings!, w => w.Contains("کمتر از ۳ خرید"));
        Assert.False(raw.IncompleteHifo);
        // هشدار به ردیف والد هم می‌رسد (با نام جزء)، ولی ناقص نمی‌کند
        var dish = Row(r, Dish);
        Assert.Contains(dish.HifoWarnings!, w => w.Contains("اسفناج") && w.Contains("کمتر از ۳ خرید"));
        Assert.False(dish.IncompleteHifo);
        // مسیر HIFO در هشدارهای قیمت‌گذاری روز چیزی اضافه نمی‌کند
        Assert.DoesNotContain(raw.Warnings, w => w.Contains("کمتر از ۳ خرید"));
    }

    [Fact]
    public async Task NoPurchases_OpeningBalanceFee_LastEqualsAvg_ChosenIsLast()
    {
        // بدون هیچ خرید: آخرین قیمت = فی ابتدای دوره (با هشدار)، میانگین هم همان فی؛ تساوی last = avg → ترتیب last > avg > last3
        var erp = SpinachDish();
        var fees = OpeningAvg(erp, 70m);

        var raw = Row(await Run(erp, Options(erp, fees)), Spinach);

        Assert.Equal(70m, raw.LastPrice);
        Assert.Contains(PricingWarnings.LastFromOpeningFee, raw.Warnings);
        Assert.DoesNotContain(PricingWarnings.NoLastPrice, raw.Warnings);
        Assert.Equal(70m, raw.AvgPrice);
        Assert.Null(raw.Last3Price);
        Assert.Equal(0, raw.Last3Count);
        Assert.Equal(70m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last, raw.HifoSource);
        Assert.False(raw.IncompleteHifo);
        Assert.DoesNotContain(HifoWarnings.FewerThan3, raw.HifoWarnings!);
    }

    [Fact]
    public async Task NoPrice_ItemAndParentsIncomplete_WithPersianWarning()
    {
        var erp = SpinachDish()
            .Product(2, Raw, "R-2", "نمک", Kg, "کیلوگرم")
            .Product(20, Semi, "S-20", "سس", Kg, "کیلوگرم")
            .RealBom(200, Ing(1, 1m, Kg), Ing(2, 1m, Kg))
            .RealBom(310, Ing(20, 2m, Kg))
            .Product(31, Final, "F-310", "غذای سس‌دار", Kg, "پرس")
            .Invoice(1, "2026-09-25", 20, 10m, qty: 1); // فقط نمک قیمت دارد

        var r = await Run(erp, Options(erp));

        var spinach = Row(r, Spinach);
        Assert.Null(spinach.HifoPrice);
        Assert.Null(spinach.HifoSource);
        Assert.True(spinach.IncompleteHifo);
        Assert.Contains(HifoWarnings.NoPrice, spinach.HifoWarnings!);

        var sauce = Row(r, 200);
        Assert.Equal(10m, sauce.HifoPrice); // جمع ناقص: فقط نمک
        Assert.True(sauce.IncompleteHifo);
        Assert.Contains(HifoWarnings.Incomplete, sauce.HifoWarnings!);
        Assert.Contains(sauce.HifoWarnings!, w => w.StartsWith("اسفناج: ") && w.Contains(HifoWarnings.NoPrice));

        var parent = Row(r, 310);
        Assert.Equal(20m, parent.HifoPrice);
        Assert.True(parent.IncompleteHifo); // ناقص بودن از نیمه‌ساخته بالا می‌رود
        var dish = Row(r, Dish);
        Assert.Null(dish.HifoPrice);
        Assert.True(dish.IncompleteHifo);
    }

    [Fact]
    public async Task MultiLevelBom_FinalIsSumOfQtyTimesChildHifo_WithUnitConversion()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "پیاز", Kg, "کیلوگرم")
            .Product(2, Raw, "R-2", "روغن", Kg, "کیلوگرم")
            .Product(20, Semi, "S-20", "پیاز داغ", Kg, "کیلوگرم")
            .Product(30, Final, "F-30", "خوراک", Kg, "پرس")
            .RealBom(200, Ing(1, 2m, Kg), Ing(2, 500m, Gram))   // ۲ کیلو پیاز + ۵۰۰ گرم روغن
            .RealBom(300, Ing(20, 0.5m, Kg), Ing(1, 1m, Kg))     // نیم کیلو پیاز داغ + ۱ کیلو پیاز
            .Invoice(1, "2026-09-25", 10, 100m, qty: 5)
            .Invoice(2, "2026-09-25", 20, 300m, qty: 2);
        erp.Conversions[(Gram, Kg)] = 0.001m;

        var r = await Run(erp, Options(erp));

        Assert.Equal(100m, Row(r, 10).HifoPrice);
        Assert.Equal(300m, Row(r, 20).HifoPrice);
        var semi = Row(r, 200);
        Assert.Equal(350m, semi.HifoPrice); // 2×100 + 0.5×300
        Assert.Equal(HifoSources.Bom, semi.HifoSource);
        Assert.False(semi.IncompleteHifo);
        var final = Row(r, 300);
        Assert.Equal(275m, final.HifoPrice); // 0.5×350 + 1×100
        Assert.False(final.IncompleteHifo);

        // درخت: خط نیمه‌ساخته با HIFO واحد و خط، و زیرشاخه‌های خودش
        var semiLine = final.Detail.Children.Single(c => c.ProductId == 20);
        Assert.Equal(350m, semiLine.UnitHifo);
        Assert.Equal(175m, semiLine.LineHifo);
        var oilLine = semiLine.Children.Single(c => c.ProductId == 2);
        Assert.Equal(0.5m, oilLine.Qty);
        Assert.Equal(150m, oilLine.LineHifo);
        Assert.Equal(HifoSources.Last, oilLine.HifoSource);
        Assert.Equal(275m, final.Detail.UnitHifo);
    }

    [Fact]
    public async Task StockedSemi_HifoFromBom_OwnStockAverageIgnored()
    {
        // همان داده‌ی BomOwnAverageTests: میانگین گردش خود «پیاز آماده» ≈ ۲۱۶٫۶۷، ولی HIFO از BOM = ۲ × HIFO پیاز
        var erp = new FakeErpReader()
            .Product(1, Raw, "1001001", "پیاز", Kg, "کیلوگرم")
            .Product(20, Semi, "2003002", "پیاز آماده", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "خوراک", Kg, "پرس")
            .RealBom(200, Ing(1, 2m, Kg))
            .RealBom(300, Ing(20, 1m, Kg))
            .Invoice(1, "2026-09-24", 10, 200m, qty: 10, referenceNos: "R-1");
        Stocked(erp, 1, 10, Tx(1, "انبارگردانی", 10, "2026-09-22"), Tx(1, "خرید", 10, "2026-09-24", "R-1"));
        Stocked(erp, 20, 200,
            Tx(1, "انبارگردانی", 5, "2026-09-22"),
            Tx(1, "تولید", 5, "2026-09-23"),
            Tx(1, "تولید", 5, "2026-09-25"),
            Tx(-1, "انتقال", 5, "2026-09-26"));

        var r = await Run(erp, Options(erp, new Dictionary<int, decimal> { [10] = 100m, [200] = 150m }));

        var onion = Row(r, 10);
        Assert.Equal(200m, onion.HifoPrice); // آخرین خرید ۲۰۰ > میانگین ۱۵۰
        var prep = Row(r, 200);
        Assert.NotNull(prep.AvgPrice);
        Assert.Equal(216.67m, Math.Round(prep.AvgPrice!.Value, 2)); // ستون میانگین قیمت‌گذاری روز همان پیمایش خودش
        Assert.Equal(400m, prep.HifoPrice);
        Assert.Equal(HifoSources.Bom, prep.HifoSource);
        var dish = Row(r, 300);
        Assert.Equal(400m, dish.HifoPrice); // والد هم HIFO جزء را از BOM می‌گیرد، نه میانگین گردش خودش
        var line = Assert.Single(dish.Detail.Children);
        Assert.Equal(400m, line.UnitHifo);
        Assert.Equal(216.67m, Math.Round(line.UnitAvg!.Value, 2)); // ستون میانگین خط مثل قبل از گردش خود جزء؛ HIFO از BOM
        Assert.Equal(400m, Assert.Single(line.Children).LineHifo);
    }

    private static void Stocked(FakeErpReader erp, int productId, int pfaId, params ErpInventoryTransaction[] txs)
    {
        erp.Moves(pfaId, txs);
        erp.Inventory!.Add(new ErpInventoryItem { Id = 20000 + pfaId, FacilityId = Facility, PfaId = pfaId, ProductId = productId, OnHandQty = 1, IsActive = true });
    }

    [Fact]
    public async Task Cycle_BranchZeroAndIncomplete_WithCycleWarning()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-101", "آب", Kg, "کیلوگرم")
            .Product(20, Semi, "S-A", "الف", Kg, "کیلوگرم")
            .Product(21, Semi, "S-B", "ب", Kg, "کیلوگرم")
            .Product(30, Final, "F-1", "نهایی", Kg, "پرس")
            .RealBom(200, Ing(21, 1m, Kg), Ing(1, 1m, Kg))
            .RealBom(210, Ing(20, 1m, Kg))
            .RealBom(300, Ing(20, 1m, Kg), Ing(21, 1m, Kg))
            .Invoice(1, "2026-09-25", 10, 5m);

        var r = await Run(erp, Options(erp));

        var a = Row(r, 200);
        Assert.Equal(5m, a.HifoPrice);
        Assert.True(a.IncompleteHifo);
        Assert.Contains(a.HifoWarnings!, w => w.Contains(PricingWarnings.Cycle));
        var final = Row(r, 300);
        Assert.NotNull(final.HifoPrice);
        Assert.True(final.IncompleteHifo);
        Assert.Contains(final.HifoWarnings!, w => w.Contains(PricingWarnings.Cycle));
    }

    // ------------------------------------------------------------------ variants, units, ERP

    [Theory]
    [InlineData("avg", 150)]
    [InlineData("max", 200)]
    [InlineData("first", 100)]
    public async Task MultiVariant_CombinedWithTheSameRule(string rule, int expected)
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-1", "برنج", Kg, "کیلوگرم", 1, 11)
            .Product(30, Final, "F-30", "چلو", Kg, "پرس")
            .RealBom(300, Ing(1, 1m, Kg, 10, 11))
            .Invoice(1, "2026-09-25", 10, 100m, qty: 1)
            .Invoice(2, "2026-09-25", 11, 200m, qty: 1);

        var r = await Run(erp, Options(erp, rule: rule));

        Assert.Equal(100m, Row(r, 10).HifoPrice);
        Assert.Equal(200m, Row(r, 11).HifoPrice);
        var line = Assert.Single(Row(r, 300).Detail.Children);
        Assert.Equal(expected, line.UnitLast3);
        Assert.Equal(expected, Row(r, 300).HifoPrice);
    }

    [Fact]
    public async Task Last3_InvoiceLinesInOtherUnits_ConvertedToBaseUnit()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 0.09m, unitId: Gram, qty: 1000) // ۹۰ ریال/کیلو، ۱ کیلو
            .Invoice(2, "2026-09-26", Spinach, 110m, qty: 3)                    // ۳ کیلو
            .Invoice(3, "2026-09-27", Spinach, 0.12m, unitId: Gram, qty: 1000); // ۱۲۰ ریال/کیلو، ۱ کیلو
        erp.Conversions[(Kg, Gram)] = 1000m; // فقط جهت معکوس تعریف شده

        var raw = Row(await Run(erp, Options(erp)), Spinach);

        Assert.Equal(120m, raw.LastPrice);
        Assert.Equal(108m, raw.Last3Price); // (90 + 330 + 120) / 5
        Assert.Equal(3, raw.Last3Count);
    }

    [Fact]
    public async Task ErpSource_Last3IsNull_MaxOfLastAndAvg()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(1, Raw, "R-101", "برنج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "چلو", Kg, "پرس")
            .Bom(300, Ing(1, 2m, Kg))
            .SimpleKardex(1, 10m, 1000m);
        erp.LastPrices[10] = 120m;

        var r = await Run(erp, Options(erp, source: PriceSources.Erp));

        var raw = Row(r, 10);
        Assert.Null(raw.Last3Price);
        Assert.Equal(100m, raw.AvgPrice);
        Assert.Equal(120m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last, raw.HifoSource);
        Assert.Contains(HifoWarnings.ErpLast3, raw.HifoWarnings!);
        Assert.Equal(240m, Row(r, 300).HifoPrice);
    }

    // ------------------------------------------------------------------ lane off = unchanged

    [Fact]
    public async Task LaneOff_LastAvgRowsAndDetailJsonUnchanged_NoHifoFields()
    {
        static FakeErpReader Build()
        {
            var erp = new FakeErpReader()
                .Product(1, Raw, "1001001", "پیاز", Kg, "کیلوگرم")
                .Product(2, Raw, "R-2", "روغن", Kg, "کیلوگرم")
                .Product(20, Semi, "2003002", "پیاز آماده", Kg, "کیلوگرم")
                .Product(30, Final, "F-301", "خوراک", Kg, "پرس")
                .RealBom(200, Ing(1, 2m, Kg), Ing(2, 500m, Gram))
                .RealBom(300, Ing(20, 1m, Kg), Ing(1, 0.2m, Kg))
                .Invoice(1, "2026-09-24", 10, 200m, qty: 10, referenceNos: "R-1")
                .Invoice(2, "2026-09-20", 20, 300m, qty: 2);
            erp.Conversions[(Gram, Kg)] = 0.001m;
            Stocked(erp, 1, 10, Tx(1, "انبارگردانی", 10, "2026-09-22"), Tx(1, "خرید", 10, "2026-09-24", "R-1"));
            Stocked(erp, 20, 200, Tx(1, "انبارگردانی", 5, "2026-09-22"), Tx(1, "تولید", 5, "2026-09-25"));
            return erp;
        }
        var fees = new Dictionary<int, decimal> { [10] = 100m, [200] = 150m };
        var erpOff = Build();
        var off = await Run(erpOff, Options(erpOff, fees, hifo: false));
        var erpOn = Build();
        var on = await Run(erpOn, Options(erpOn, fees, hifo: true));

        Assert.Equal(off.Rows.Select(r => r.PfaId), on.Rows.Select(r => r.PfaId));
        foreach (var (a, b) in off.Rows.Zip(on.Rows))
        {
            Assert.Equal(a.LastPrice, b.LastPrice);
            Assert.Equal(a.AvgPrice, b.AvgPrice);
            Assert.Equal(a.IncompleteLast, b.IncompleteLast);
            Assert.Equal(a.IncompleteAvg, b.IncompleteAvg);
            Assert.Equal(a.Warnings, b.Warnings);
            Assert.Equal(a.Kind, b.Kind);
            Assert.Equal(a.Unit, b.Unit);

            // خاموش: هیچ فیلد HIFO
            Assert.Null(a.HifoPrice);
            Assert.Null(a.Last3Price);
            Assert.Null(a.HifoSource);
            Assert.Null(a.HifoWarnings);
            var jsonOff = JsonSerializer.Serialize(a.Detail, SnapshotService.DetailJsonOptions);
            Assert.DoesNotContain("hifo", jsonOff, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("last3", jsonOff, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("channelIngredients", jsonOff, StringComparison.Ordinal);

            // روشن: درخت همان درخت است به‌علاوه‌ی فیلدهای HIFO
            var jsonOn = JsonNode.Parse(JsonSerializer.Serialize(b.Detail, SnapshotService.DetailJsonOptions))!;
            StripHifo(jsonOn);
            Assert.Equal(jsonOff, jsonOn.ToJsonString(SnapshotService.DetailJsonOptions));
        }
        Assert.NotNull(Row(on, 300).HifoPrice);
    }

    private static void StripHifo(JsonNode node)
    {
        if (node is JsonObject o)
        {
            foreach (var k in new[] { "unitLast3", "unitHifo", "lineHifo", "hifoSource", "incompleteHifo", "hifoWarnings", "channelIngredients" }) o.Remove(k);
            foreach (var kv in o.ToList()) if (kv.Value != null) StripHifo(kv.Value);
        }
        else if (node is JsonArray a)
        {
            foreach (var x in a) if (x != null) StripHifo(x);
        }
    }

    // ------------------------------------------------------------------ PurchaseInvoiceIndex

    [Fact]
    public void Index_LastNOnOrBefore_NewestFirst_KeepsAggregatedQty()
    {
        var index = new PurchaseInvoiceIndex(new[]
        {
            new CachedPurchaseInvoice { Id = 1, Date = new DateOnly(2026, 9, 20), Status = 2, Lines = new List<(int, decimal, int, decimal)> { (10, 2m, 1, 50m), (10, 6m, 1, 70m) } },
            new CachedPurchaseInvoice { Id = 2, Date = new DateOnly(2026, 9, 21), Status = 2, Lines = new List<(int, decimal, int, decimal)> { (10, 3m, 1, 60m) } },
            new CachedPurchaseInvoice { Id = 5, Date = new DateOnly(2026, 9, 22), Status = 2, Lines = new List<(int, decimal, int, decimal)> { (10, 1m, 1, 80m) } },
            new CachedPurchaseInvoice { Id = 4, Date = new DateOnly(2026, 9, 22), Status = 2, Lines = new List<(int, decimal, int, decimal)> { (10, 1m, 1, 81m) } },
            new CachedPurchaseInvoice { Id = 6, Date = new DateOnly(2026, 9, 25), Status = 1, Lines = new List<(int, decimal, int, decimal)> { (10, 1m, 1, 999m) } },
            new CachedPurchaseInvoice { Id = 7, Date = new DateOnly(2026, 9, 30), Status = 2, Lines = new List<(int, decimal, int, decimal)> { (10, 1m, 1, 999m) } }
        });

        var last = index.LastNOnOrBefore(10, new DateOnly(2026, 9, 25), 3);
        Assert.Equal(new[] { 5, 4, 2 }, last.Select(l => l.InvoiceId));
        Assert.Equal(index.LastOnOrBefore(10, new DateOnly(2026, 9, 25))!.InvoiceId, last[0].InvoiceId);

        var all = index.LastNOnOrBefore(10, new DateOnly(2026, 9, 25), 10);
        var first = all.Last();
        Assert.Equal(1, first.InvoiceId);
        Assert.Equal(8m, first.Qty);       // سطرهای یک فاکتور: جمع مقدار
        Assert.Equal(65m, first.Fee);      // میانگین وزنی (2×50 + 6×70)/8
        Assert.Empty(index.LastNOnOrBefore(99, new DateOnly(2026, 9, 25), 3));
        Assert.Empty(index.LastNOnOrBefore(10, new DateOnly(2026, 9, 1), 3));
    }

    // ------------------------------------------------------------------ save / replace / load

    [Fact]
    public async Task Save_Reopen_MatchesRunExactly_AndResaveReplaces()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 80m, qty: 30)
            .Invoice(2, "2026-09-27", Spinach, 100.333m, qty: 10);
        var fees = OpeningAvg(erp, 88.555m);
        var result = await Run(erp, Options(erp, fees));

        var run = new HifoRunState { Date = Today, StartedBy = "admin" };
        HifoRunService.Fill(run, result, new SnapshotMeta { FacilityId = 1, FacilityTitle = "انبار مرکزی", MultiVariantRule = "avg" });

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using (var db = new AppDbContext(options)) db.Database.EnsureCreated();

        int savedId;
        using (var db = new AppDbContext(options))
        {
            var store = new HifoStore(db);
            Assert.False(await store.ExistsAsync(Today));
            savedId = (await store.SaveAsync(run, "admin", replace: false))!.Id;
            Assert.True(await store.ExistsAsync(Today));
        }

        using (var db = new AppDbContext(options))
        {
            var store = new HifoStore(db);
            var found = await store.GetAsync(savedId);
            Assert.NotNull(found);
            var (saved, rows) = found!.Value;
            Assert.Equal(Today, saved.RunDate);
            Assert.Equal("admin", saved.SavedBy);
            Assert.Equal("انبار مرکزی", saved.FacilityTitle);
            Assert.Equal(run.Rows!.Count, rows.Count);
            foreach (var expected in run.Rows!)
            {
                var got = Assert.Single(rows, x => x.PfaId == expected.PfaId);
                Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(got));
                Assert.Equal(run.Details[expected.PfaId], await store.GetDetailJsonAsync(savedId, expected.PfaId));
            }
            var spinach = Assert.Single(rows, x => x.PfaId == Spinach);
            Assert.Equal(HifoSources.Last, spinach.HifoSource);
            Assert.Equal(100.33m, spinach.HifoPrice);
            Assert.False(spinach.IsProduct);
            Assert.True(Assert.Single(rows, x => x.PfaId == Dish).IsProduct);

            var list = Assert.Single(await store.ListAsync());
            Assert.Equal(1, list.RawCount);
            Assert.Equal(1, list.ProductCount);
        }

        // ذخیره‌ی دوباره‌ی همان روز جایگزین می‌کند
        var run2 = new HifoRunState { Date = Today, StartedBy = "finance" };
        HifoRunService.Fill(run2, result, new SnapshotMeta { FacilityTitle = "انبار ۲" });
        using (var db = new AppDbContext(options))
        {
            // بدون replace: null و اجرای قبلی دست‌نخورده
            Assert.Null(await new HifoStore(db).SaveAsync(run2, "finance", replace: false));
        }
        using (var db = new AppDbContext(options))
        {
            Assert.Equal("admin", Assert.Single(await new HifoStore(db).ListAsync()).SavedBy);
            Assert.NotNull(await new HifoStore(db).SaveAsync(run2, "finance", replace: true));
        }
        using (var db = new AppDbContext(options))
        {
            var only = Assert.Single(await new HifoStore(db).ListAsync());
            Assert.Equal("finance", only.SavedBy);
            Assert.Equal("انبار ۲", only.FacilityTitle);
            Assert.Equal(2, await db.HifoRunItems.CountAsync());
            Assert.Null(await new HifoStore(db).GetAsync(savedId));
        }
    }

    // ------------------------------------------------------------------ Last3 edge cases, ties, zero prices, empty BOM

    [Fact]
    public async Task Last3_AllZeroQuantities_SimpleAverage_FullCount()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 90m, qty: 0)
            .Invoice(2, "2026-09-26", Spinach, 100m, qty: 0)
            .Invoice(3, "2026-09-27", Spinach, 110m, qty: 0);

        var raw = Row(await Run(erp, Options(erp)), Spinach);

        Assert.Equal(100m, raw.Last3Price);
        Assert.Equal(3, raw.Last3Count);
        Assert.DoesNotContain(HifoWarnings.FewerThan3, raw.HifoWarnings!);
    }

    [Fact]
    public async Task Last3_OneOfThreeZeroQty_WeightedOverTwo_CountTwoWithWarning()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 80m, qty: 30)
            .Invoice(2, "2026-09-26", Spinach, 100m, qty: 0)
            .Invoice(3, "2026-09-27", Spinach, 120m, qty: 10);

        var raw = Row(await Run(erp, Options(erp)), Spinach);

        Assert.Equal(90m, raw.Last3Price); // (1200 + 2400) / 40
        Assert.Equal(2, raw.Last3Count);
        Assert.Contains(HifoWarnings.FewerThan3, raw.HifoWarnings!);
    }

    [Fact]
    public async Task Last3_MixedUnitsInsideOneInvoice_LargestLineConvertedToBase()
    {
        var erp = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 100m, qty: 1)
            .Invoice(2, "2026-09-27", Spinach, 100m, qty: 2);
        // فاکتور ۲: یک سطر کیلو و یک سطر گرم → واحدها مختلط، سطر با بیشترین مقدار (۵۰۰ گرم × ۰٫۲) مبناست
        erp.InvoiceDetails[2]!.Items!.Add(new ErpPurchaseInvoiceItem { Id = 21, ProductFeatureApplicabilityId = Spinach, Qty = 500, UnitId = Gram, Fee = 0.2m });
        erp.Conversions[(Kg, Gram)] = 1000m;

        var raw = Row(await Run(erp, Options(erp)), Spinach);

        Assert.Equal(200m, raw.LastPrice);
        Assert.Equal(133.33m, Math.Round(raw.Last3Price!.Value, 2)); // (1×100 + 0.5×200) / 1.5
        Assert.Equal(2, raw.Last3Count);
    }

    [Fact]
    public async Task Ties_LastBeatsAvgBeatsLast3()
    {
        var erp = SpinachDish().Invoice(1, "2026-09-27", Spinach, 100m, qty: 1);
        var raw = Row(await Run(erp, Options(erp, OpeningAvg(erp, 100m))), Spinach);
        Assert.Equal(100m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last, raw.HifoSource); // last = avg = last3

        var erp2 = SpinachDish()
            .Invoice(1, "2026-09-25", Spinach, 110m, qty: 10)
            .Invoice(2, "2026-09-27", Spinach, 90m, qty: 10);
        var raw2 = Row(await Run(erp2, Options(erp2, OpeningAvg(erp2, 100m))), Spinach);
        Assert.Equal(100m, raw2.Last3Price);
        Assert.Equal(HifoSources.Avg, raw2.HifoSource); // avg = last3 > last
    }

    [Fact]
    public async Task ZeroAverage_NeverChosen_IncompleteWhenNothingPositive()
    {
        FakeErpReader Erp() => new FakeErpReader().WithDefaultPeriod()
            .Product(1, Raw, "R-101", "برنج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "چلو", Kg, "پرس")
            .Bom(300, Ing(1, 1m, Kg))
            .SimpleKardex(1, 10m, 0m); // میانگین = ۰

        var r = await Run(Erp(), Options(Erp(), source: PriceSources.Erp));
        var raw = Row(r, 10);
        Assert.Equal(0m, raw.AvgPrice);
        Assert.Null(raw.HifoPrice);
        Assert.Null(raw.HifoSource);
        Assert.True(raw.IncompleteHifo);
        Assert.Contains(HifoWarnings.NoPrice, raw.HifoWarnings!);
        Assert.True(Row(r, 300).IncompleteHifo);

        var erp2 = Erp();
        erp2.LastPrices[10] = 50m;
        var raw2 = Row(await Run(erp2, Options(erp2, source: PriceSources.Erp)), 10);
        Assert.Equal(50m, raw2.HifoPrice);
        Assert.Equal(HifoSources.Last, raw2.HifoSource);
        Assert.False(raw2.IncompleteHifo);
    }

    [Fact]
    public async Task EmptyBom_RowAndSubNodeIncomplete_WithEmptyBomWarning()
    {
        var erp = SpinachDish()
            .Product(20, Semi, "S-20", "سس خالی", Kg, "کیلوگرم")
            .Product(31, Final, "F-310", "بی‌جزء", Kg, "پرس")
            .Product(32, Final, "F-320", "غذا با سس خالی", Kg, "پرس")
            .RealBom(200)
            .RealBom(310)
            .RealBom(320, Ing(20, 1m, Kg), Ing(1, 1m, Kg))
            .Invoice(1, "2026-09-25", Spinach, 100m);

        var r = await Run(erp, Options(erp));

        var empty = Row(r, 310);
        Assert.Null(empty.HifoPrice);
        Assert.True(empty.IncompleteHifo);
        Assert.Contains(PricingWarnings.EmptyBom, empty.HifoWarnings!);

        var parent = Row(r, 320);
        Assert.Equal(100m, parent.HifoPrice);
        Assert.True(parent.IncompleteHifo);
        var line = parent.Detail.Children.Single(c => c.ProductId == 20);
        Assert.True(line.IncompleteHifo);
        Assert.Equal(new[] { PricingWarnings.EmptyBom }, line.HifoWarnings);
        Assert.Contains(parent.HifoWarnings!, w => w == "سس خالی: " + PricingWarnings.EmptyBom);
    }

    // ------------------------------------------------------------------ run services (DI)

    internal static (IServiceProvider Services, SqliteConnection Connection) RunServices(FakeErpReader erp, Action<IServiceCollection>? extra = null)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using (var db = new AppDbContext(options)) db.Database.EnsureCreated();
        var services = new ServiceCollection();
        services.AddSingleton<ISettingsService>(new OpeningBalanceTests.Settings(new PricingSettings
        {
            ErpBaseUrl = "http://erp.test", ErpUsername = "u", ErpPasswordEncrypted = "e", ReferenceFacilityId = Facility
        }));
        services.AddSingleton<IErpClientFactory>(new OpeningBalanceTests.Factory(erp));
        services.AddScoped(_ => new AppDbContext(options));
        services.AddScoped<IOpeningBalanceStore, OpeningBalanceStore>();
        services.AddScoped<IPurchaseInvoiceCacheService, PurchaseInvoiceCacheService>();
        extra?.Invoke(services);
        return (services.BuildServiceProvider(), connection);
    }

    private static IServiceScopeFactory ScopeFactory(IServiceProvider sp) => sp.GetRequiredService<IServiceScopeFactory>();

    [Fact]
    public async Task Start_RunsEngineWithHifoLane_RowsCarryHifo()
    {
        var erp = SpinachDish().Invoice(1, "2026-09-25", Spinach, 125m, qty: 2);
        erp.InvoiceDetails[1]!.Items![0].DiscountAmount = 50m;
        var (sp, connection) = RunServices(erp);
        using var _ = connection;
        var runs = new HifoRunService(ScopeFactory(sp), Microsoft.Extensions.Logging.Abstractions.NullLogger<HifoRunService>.Instance);

        var run = runs.Start(Today, "fin");
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (run.Status == RunStatuses.Running && DateTime.UtcNow < deadline) await Task.Delay(20);

        Assert.Equal(RunStatuses.Succeeded, run.Status);
        Assert.Same(run, runs.Get(run.Id));
        var raw = Assert.Single(run.Rows!, r => !r.IsProduct);
        Assert.Equal(Spinach, raw.PfaId);
        Assert.Equal(100m, raw.HifoPrice);
        Assert.Equal(100m, raw.Last3Price);
        Assert.Equal(HifoSources.Last, raw.HifoSource);
        var dish = Assert.Single(run.Rows!, r => r.IsProduct);
        Assert.Equal(Dish, dish.PfaId);
        Assert.Equal(100m, dish.HifoPrice);
        Assert.Equal(HifoSources.Bom, dish.HifoSource);
        Assert.Contains("unitHifo", run.Details[Dish]);
    }

    [Fact]
    public async Task RunSlots_FullWhileSingleRunsRunning_FreeAfterTheyFinish()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var erp = SpinachDish().Invoice(1, "2026-09-25", Spinach, 100m, qty: 2);
        erp.ProductsGate = gate.Task;
        var (sp, connection) = RunServices(erp);
        using var _ = connection;
        var runs = new HifoRunService(ScopeFactory(sp), Microsoft.Extensions.Logging.Abstractions.NullLogger<HifoRunService>.Instance);

        var a = runs.Start(Today, "fin");
        var b = runs.Start(Today, "admin");
        // دو اجرای تک‌روزه‌ی در جریان = سقف؛ HIFO بازه‌ای جایگاه نمی‌گیرد
        Assert.False(runs.TryAcquireSlot());

        gate.SetResult();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while ((a.Status == RunStatuses.Running || b.Status == RunStatuses.Running) && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.Equal(RunStatuses.Succeeded, a.Status);
        Assert.Equal(RunStatuses.Succeeded, b.Status);
        Assert.True(runs.TryAcquireSlot());
        runs.ReleaseSlot();
    }

    [Fact]
    public async Task DailyPricing_ComputeAsync_HasNoHifoFields()
    {
        var erp = SpinachDish().Invoice(1, "2026-09-25", Spinach, 100m, qty: 2);
        var (sp, connection) = RunServices(erp);
        using var _ = connection;
        var daily = new PricingRunService(ScopeFactory(sp), Microsoft.Extensions.Logging.Abstractions.NullLogger<PricingRunService>.Instance);

        var (result, _) = await daily.ComputeAsync(Today, SnapshotSources.Manual, "fin", null, CancellationToken.None);

        Assert.Equal(100m, Row(result, Spinach).LastPrice);
        foreach (var r in result.Rows)
        {
            Assert.Null(r.HifoPrice);
            Assert.Null(r.Last3Price);
            Assert.Null(r.Last3Count);
            Assert.Null(r.HifoSource);
            Assert.Null(r.HifoWarnings);
            Assert.False(r.IncompleteHifo);
            var json = JsonSerializer.Serialize(r.Detail, SnapshotService.DetailJsonOptions);
            Assert.DoesNotContain("hifo", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("last3", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ------------------------------------------------------------------ Excel

    [Fact]
    public void Excel_SplitsSheetsAndMapsColumns()
    {
        var rows = new List<HifoRowView>
        {
            new() { PfaId = 10, Code = "R-1", Title = "اسفناج", Kind = "raw", Unit = "کیلوگرم", LastPrice = 1005m, AvgPrice = 900m, Last3Price = 950m, Last3Count = 2, HifoPrice = 1005m, HifoSource = HifoSources.Last },
            new() { PfaId = 300, Code = "F-1", Title = "غذا", Kind = "final", Unit = "پرس", LastPrice = 1500m, AvgPrice = 1400m, HifoPrice = 2005m, HifoSource = HifoSources.Bom, Incomplete = true, Warnings = { "w1", "w2" } }
        };

        var bytes = HifoExcel.Build(Today, rows, "تومان");

        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        var raw = wb.Worksheet("قیمت مواد اولیه");
        Assert.Contains("HIFO", raw.Cell(1, 10).GetString());
        Assert.Contains("تومان", raw.Cell(1, 10).GetString());
        Assert.Equal("R-1", raw.Cell(2, 2).GetString());
        Assert.Equal(101m, raw.Cell(2, 6).GetValue<decimal>());  // 1005 / 10 → گرد
        Assert.Equal(90m, raw.Cell(2, 7).GetValue<decimal>());
        Assert.Equal(95m, raw.Cell(2, 8).GetValue<decimal>());
        Assert.Equal(2, raw.Cell(2, 9).GetValue<int>());
        Assert.Equal(101m, raw.Cell(2, 10).GetValue<decimal>());
        Assert.Equal(HifoSources.Label(HifoSources.Last), raw.Cell(2, 11).GetString());
        Assert.True(raw.Cell(3, 2).IsEmpty()); // محصول در برگه‌ی مواد اولیه نیست

        var prod = wb.Worksheet("بهای تمام‌شده محصولات");
        Assert.Contains("HIFO", prod.Cell(1, 6).GetString());
        Assert.Equal("F-1", prod.Cell(2, 2).GetString());
        Assert.Equal(201m, prod.Cell(2, 6).GetValue<decimal>()); // 2005 / 10 → گرد
        Assert.Equal(150m, prod.Cell(2, 7).GetValue<decimal>());
        Assert.Equal("بله", prod.Cell(2, 9).GetString());
        Assert.Equal("w1 | w2", prod.Cell(2, 10).GetString());
        Assert.True(prod.Cell(3, 2).IsEmpty());
    }

    // ------------------------------------------------------------------ controller

    private sealed class FixedRuns : IHifoRunService
    {
        public HifoRunState Run { get; } = new() { Date = Today, StartedBy = "fin" };
        public HifoRunState Start(DateOnly date, string startedBy) => Run;
        public HifoRunState? Get(Guid id) => id == Run.Id ? Run : null;
    }

    private static HifoController Controller(IHifoRunService runs, AppDbContext db, string user)
    {
        var c = new HifoController(runs, new HifoStore(db), new OpeningBalanceTests.Settings(new PricingSettings()));
        c.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        c.HttpContext.Items[NSShemroonPricingApp.Infrastructure.Auth.CurrentUserAccessor.ItemKey] =
            new NSShemroonPricingApp.Application.Interfaces.CurrentUserInfo { UserId = 1, Username = user, Role = Roles.Finance };
        return c;
    }

    [Fact]
    public async Task Controller_Save_ExistingWithoutReplace409_ReplaceTrueReplaces_FutureDate400()
    {
        var erp = SpinachDish().Invoice(1, "2026-09-25", Spinach, 100m, qty: 2);
        var result = await Run(erp, Options(erp));
        var runs = new FixedRuns();
        HifoRunService.Fill(runs.Run, result, new SnapshotMeta { FacilityTitle = "انبار مرکزی" });
        runs.Run.Status = RunStatuses.Succeeded;

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using (var db = new AppDbContext(options))
        {
            db.Database.EnsureCreated();
            var first = new HifoRunState { Date = Today, StartedBy = "admin" };
            HifoRunService.Fill(first, result, new SnapshotMeta());
            await new HifoStore(db).SaveAsync(first, "admin", replace: false);
        }

        using (var db = new AppDbContext(options))
        {
            var res = await Controller(runs, db, "fin").Save(runs.Run.Id, new SaveRunRequest { Replace = false }, CancellationToken.None);
            var conflict = Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(res);
            Assert.Contains("\"needsConfirm\":true", JsonSerializer.Serialize(conflict.Value));
            Assert.False(runs.Run.Saved);
        }
        using (var db = new AppDbContext(options))
        {
            Assert.Equal("admin", Assert.Single(await new HifoStore(db).ListAsync()).SavedBy); // دست‌نخورده
            var res = await Controller(runs, db, "fin").Save(runs.Run.Id, new SaveRunRequest { Replace = true }, CancellationToken.None);
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(res);
            Assert.True(runs.Run.Saved);
        }
        using (var db = new AppDbContext(options))
        {
            var only = Assert.Single(await new HifoStore(db).ListAsync());
            Assert.Equal("fin", only.SavedBy);
            Assert.Equal("انبار مرکزی", only.FacilityTitle);

            var future = TehranTime.Today().AddDays(1).ToString("yyyy-MM-dd");
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(Controller(runs, db, "fin").Start(new StartRunRequest { Date = future }));
            Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(Controller(runs, db, "fin").Start(new StartRunRequest { Date = "bad" }));
        }
    }

    [Fact]
    public async Task Controller_RunExcel_RequiresSucceeded()
    {
        var runs = new FixedRuns();
        runs.Run.Rows = new List<HifoRowView>(); // ردیف دارد ولی هنوز Running
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundObjectResult>(await Controller(runs, db, "fin").Excel(runs.Run.Id, CancellationToken.None));
        runs.Run.Status = RunStatuses.Succeeded;
        Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(await Controller(runs, db, "fin").Excel(runs.Run.Id, CancellationToken.None));
    }

    // ------------------------------------------------------------------ roles

    [Theory]
    [InlineData(Roles.Admin, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Viewer, 403)]
    [InlineData(Roles.Warehouse, 403)]
    public async Task Roles_RunSaveExcel_AdminAndFinanceOnly(string role, int expected)
    {
        foreach (var name in new[] { nameof(HifoController.Start), nameof(HifoController.Get), nameof(HifoController.GetDetail),
                     nameof(HifoController.Save), nameof(HifoController.Excel), nameof(HifoController.SavedExcel) })
            Assert.Equal(expected, await PlatformMatrixTests.StatusFor(typeof(HifoController), name, role));
    }

    [Theory]
    [InlineData(Roles.Admin, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Viewer, 200)]
    [InlineData(Roles.Warehouse, 403)]
    public async Task Roles_SavedRuns_ViewableByViewer_NotWarehouse(string role, int expected)
    {
        foreach (var name in new[] { nameof(HifoController.Saved), nameof(HifoController.GetSaved), nameof(HifoController.GetSavedDetail) })
            Assert.Equal(expected, await PlatformMatrixTests.StatusFor(typeof(HifoController), name, role));
    }

    [Fact]
    public void Sidebar_HifoEntry_VisibleToAdminFinanceViewer_WriteControlsMarked()
    {
        var html = File.ReadAllText(Path.Combine(SourceRoot(), "wwwroot", "pricing", "index.html"));
        Assert.Contains("data-v=\"hifo\" data-roles=\"Admin,Finance,Viewer\"", html);
        Assert.Contains("id=\"v-hifo\"", html);
        // نام ماژول در منو و عنوان صفحه (پیش‌تر «بهای تمام‌شده HIFO»؛ شناسه‌ها و نشانی‌ها همان hifo)
        Assert.Contains("<span>محاسبات بهای تمام‌شده</span>", html);
        Assert.Contains("<h1>محاسبات بهای تمام‌شده</h1>", html);
        // «محاسبه» و «ذخیره» فقط برای نقش‌های نویسنده (hifo.js آن‌ها را برای Viewer پنهان می‌کند)
        Assert.Matches("id=\"hf-save\"[^>]*data-hfw", html);
        Assert.Matches("id=\"hf-runcard\"[^>]*data-hfw", html);
        Assert.Contains("<script src=\"js/hifo.js\"></script>", html);
    }

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
