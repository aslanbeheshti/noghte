using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// منبع داخل اپ: «اگر کالایی خرید در هیچ دوره‌ای نداشت، جایگزین آخرین خرید فی ابتدای دوره گذاشته شود».
/// برنج (خام، PFA 10): انبارگردانی ۱۰ در ۰۹-۲۲ با فی ابتدای دوره ۸۰. غذا (نهایی، PFA 300، BOM = ۲ کیلو برنج). تاریخ مبنا ۱۰-۰۴.
/// </summary>
public sealed class LastPriceOpeningFeeTests
{
    private const int Kg = 1, Raw = 1, Final = 3, Facility = 1, Rice = 10, Dish = 300;
    private const decimal OpeningFee = 80m;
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

    private static PricingEngineOptions Options(FakeErpReader erp, Dictionary<int, decimal>? fees, string source = PriceSources.App) => new()
    {
        PriceSource = source,
        Invoices = Index(erp),
        OpeningFees = fees,
        Date = Today,
        Today = Today,
        FacilityId = Facility,
        MaxConcurrency = 6
    };

    private static Dictionary<int, decimal> Fees => new() { [Rice] = OpeningFee };

    private static Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions o)
        => new PricingEngine(erp, o).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    private static FakeErpReader RiceDish()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "1001001", "برنج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "چلو", Kg, "پرس")
            .RealBom(Dish, Ing(1, 2m, Kg));
        erp.Moves(Rice, Tx(1, "انبارگردانی", 10, "2026-09-22"));
        return erp;
    }

    private static PricedRow Row(PricingRunResult r, int pfaId) => Assert.Single(r.Rows, x => x.PfaId == pfaId);

    [Fact]
    public async Task NoInvoice_OpeningFee_LastIsOpeningFee_WithWarning_ParentBomLineUsesIt()
    {
        var erp = RiceDish();
        var result = await Run(erp, Options(erp, Fees));

        var rice = Row(result, Rice);
        Assert.Equal(OpeningFee, rice.LastPrice);
        Assert.Contains(PricingWarnings.LastFromOpeningFee, rice.Warnings);
        Assert.DoesNotContain(PricingWarnings.NoLastPrice, rice.Warnings);
        Assert.Equal(OpeningFee, rice.AvgPrice); // میانگین از همان انبارگردانی، بدون تغییر

        var dish = Row(result, Dish);
        Assert.Equal(2 * OpeningFee, dish.LastPrice);
        Assert.False(dish.IncompleteLast);
        var line = Assert.Single(dish.Detail.Children);
        Assert.Equal(OpeningFee, line.UnitLast);
        Assert.False(line.IncompleteLast);
        Assert.DoesNotContain(dish.Warnings, w => w.Contains(PricingWarnings.NoLastPrice));
    }

    [Fact]
    public async Task InvoiceOnOrBeforeDate_AndOpeningFee_LastIsInvoiceFee_NoFallbackWarning()
    {
        var erp = RiceDish().Invoice(1, "2026-09-25", Rice, 120m, qty: 5);
        var result = await Run(erp, Options(erp, Fees));

        var rice = Row(result, Rice);
        Assert.Equal(120m, rice.LastPrice);
        Assert.DoesNotContain(PricingWarnings.LastFromOpeningFee, rice.Warnings);
        Assert.DoesNotContain(PricingWarnings.NoLastPrice, rice.Warnings);
        Assert.Equal(240m, Row(result, Dish).LastPrice);
    }

    [Fact]
    public async Task InvoiceOnlyAfterDate_AndOpeningFee_LastIsOpeningFee()
    {
        var erp = RiceDish().Invoice(1, "2026-10-10", Rice, 120m, qty: 5); // بعد از تاریخ مبنا
        var result = await Run(erp, Options(erp, Fees));

        var rice = Row(result, Rice);
        Assert.Equal(OpeningFee, rice.LastPrice);
        Assert.Contains(PricingWarnings.LastFromOpeningFee, rice.Warnings);
        Assert.DoesNotContain(PricingWarnings.NoLastPrice, rice.Warnings);
        Assert.Null(rice.Last3Price); // میانگین ۳ خرید آخر جایگزین ندارد
        Assert.Equal(2 * OpeningFee, Row(result, Dish).LastPrice);
    }

    [Fact]
    public async Task NoInvoice_NoOpeningFee_NoLastPrice_Unchanged()
    {
        var erp = RiceDish();
        var result = await Run(erp, Options(erp, new Dictionary<int, decimal>()));

        var rice = Row(result, Rice);
        Assert.Null(rice.LastPrice);
        Assert.Contains(PricingWarnings.NoLastPrice, rice.Warnings);
        Assert.DoesNotContain(PricingWarnings.LastFromOpeningFee, rice.Warnings);

        var dish = Row(result, Dish);
        Assert.Null(dish.LastPrice);
        Assert.True(dish.IncompleteLast);
    }

    [Fact]
    public async Task ErpSource_NoErpLastPrice_NoOpeningFeeFallback()
    {
        var erp = RiceDish().WithDefaultPeriod().SimpleKardex(1, 10m, 1000m); // ERP: آخرین قیمت ندارد
        var result = await Run(erp, Options(erp, Fees, PriceSources.Erp));

        var rice = Row(result, Rice);
        Assert.Null(rice.LastPrice);
        Assert.Contains(PricingWarnings.NoLastPrice, rice.Warnings);
        Assert.DoesNotContain(PricingWarnings.LastFromOpeningFee, rice.Warnings);
        Assert.Equal(100m, rice.AvgPrice); // میانگین کاردکس ERP، بدون تغییر

        var dish = Row(result, Dish);
        Assert.Null(dish.LastPrice);
        Assert.True(dish.IncompleteLast);
    }
}
