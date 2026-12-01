using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>انبار مبنا یا دوره‌ی مالی نیست، یا دوره‌ی ثابت انتخاب شده.</summary>
public class EnginePeriodFacilityTests
{
    private static readonly DateOnly Today = new(2026, 10, 3);

    private static FakeErpReader Erp(bool withPeriod = true)
    {
        var erp = new FakeErpReader();
        if (withPeriod) erp.WithDefaultPeriod();
        erp.Product(1, 1, "R-101", "برنج", 1, "کیلوگرم")
           .Product(30, 3, "F-301", "چلو", 1, "پرس")
           .Bom(300, Ing(1, 2m, 1))
           .SimpleKardex(1, 10m, 1500m);
        erp.LastPrices[10] = 100m;
        return erp;
    }

    private static Task<PricingRunResult> Run(FakeErpReader erp, int? facility = 1, int? fixedPeriod = null)
        => new PricingEngine(erp, new PricingEngineOptions
        {
            PriceSource = PriceSources.Erp,
            Date = Today,
            Today = Today,
            FacilityId = facility,
            FixedPeriodId = fixedPeriod
        }).RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task NoFacility_AvgNullIncompleteWithRunWarning()
    {
        var erp = Erp();
        var result = await Run(erp, facility: null);

        var row = Assert.Single(result.Rows, r => r.Kind != ProductKinds.Raw);
        Assert.Null(row.AvgPrice);
        Assert.True(row.IncompleteAvg);
        Assert.Equal(200m, row.LastPrice);
        Assert.Contains(PricingWarnings.NoFacility, result.RunWarnings);
        Assert.Empty(erp.KardexCalls);
    }

    [Fact]
    public async Task NoMatchingPeriod_AvgNullIncompleteWithRunWarning()
    {
        var erp = Erp(withPeriod: false);
        erp.Periods.Add(new ErpFinancialPeriod { Id = 1, Title = "۱۴۰۴", StartDate = "2025-03-21T00:00:00", EndDate = "2026-03-20T23:59:59" });

        var result = await Run(erp);

        Assert.Null(result.Period);
        var row = Assert.Single(result.Rows, r => r.Kind != ProductKinds.Raw);
        Assert.Null(row.AvgPrice);
        Assert.True(row.IncompleteAvg);
        Assert.Contains(PricingWarnings.NoPeriod, result.RunWarnings);
        Assert.Empty(erp.KardexCalls);
    }

    [Fact]
    public async Task FixedPeriodId_IsUsedForKardex()
    {
        var erp = Erp();
        var result = await Run(erp, facility: 11, fixedPeriod: 9);

        Assert.Equal(9, result.Period!.Id);
        var call = Assert.Single(erp.KardexCalls);
        Assert.Equal((9, 11, 1), call);
        Assert.Equal(300m, Assert.Single(result.Rows, r => r.Kind != ProductKinds.Raw).AvgPrice);
        Assert.Empty(result.RunWarnings);
    }
}
