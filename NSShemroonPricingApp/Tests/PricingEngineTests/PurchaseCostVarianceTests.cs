using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using Xunit;

namespace PricingEngineTests;

public class PurchaseCostVarianceTests
{
    private static readonly DateOnly Today = new(2026, 11, 28);

    [Fact]
    public void Periods_DefaultToLastClosedMonthAndSupportCurrentAndNewYear()
    {
        Assert.True(PurchaseCostVarianceService.TryGetPeriods(new DateOnly(2026, 3, 25), 1405, 1, out var previous, out var current));
        Assert.Equal((1404, 12, new DateOnly(2026, 3, 20)), (previous.Year, previous.Month, previous.To));
        Assert.Equal(new DateOnly(2026, 3, 25), current.To);
        Assert.True(current.IsCurrent);
        Assert.True(PurchaseCostVarianceService.TryGetPeriods(Today, null, null, out previous, out current));
        Assert.Equal((1405, 8), (current.Year, current.Month));
        Assert.False(current.IsCurrent);
        Assert.False(PurchaseCostVarianceService.TryGetPeriods(Today, 1405, null, out _, out _));
        Assert.False(PurchaseCostVarianceService.TryGetPeriods(Today, 1405, 10, out _, out _));
        Assert.False(PurchaseCostVarianceService.TryGetPeriods(Today, 1403, 8, out _, out _));
    }

    [Fact]
    public void Effects_ReconcileRateQuantityMixAddedRemovedAndIncomparable()
    {
        var oldLines = new[] { Line(10, 1, 1, 10, 100), Line(11, 2, 1, 10, 200), Line(12, 4, 1, 1, 40), Line(13, 2, 2, null, 60) };
        var newLines = new[] { Line(20, 1, 1, 10, 120), Line(21, 2, 1, 20, 360), Line(22, 3, 1, 5, 50), Line(23, 2, null, 2, 70) };
        var report = Calculate(oldLines, newLines);

        Assert.Equal(new PurchaseVarianceEffects(-20, 150, 50, 50, -40, 10, 200), report.Effects);
        Assert.Equal(20m, report.Previous.ComparableKilograms);
        Assert.Equal(30m, report.Current.ComparableKilograms);
        Assert.Equal(37m, report.Current.Kilograms);
        Assert.Equal(1, report.Previous.UnconvertedLines);
        Assert.Equal(1, report.Current.UnknownSupplierLines);
        Assert.Single(report.FirstIncreases);
        Assert.Equal(-12m, Calculate([Line(10, 1, 1, 3, 36)], [Line(20, 1, 1, 3, 24)]).Effects.Rate);
        Assert.Equal(12m, Calculate([Line(10, 1, 1, 3, 24)], [Line(20, 1, 1, 3, 36)]).Effects.Rate);
    }

    [Fact]
    public void Effects_EmptyAndNewOnlyMonthsHaveNoComparisonOrRateIncrease()
    {
        var report = Calculate([], []);
        Assert.Equal(new PurchaseVarianceEffects(0, 0, 0, 0, 0, 0, 0), report.Effects);
        Assert.Empty(report.Documents);
        Assert.Empty(report.FirstIncreases);

        report = Calculate([], [Line(20, 1, 1, 3, 100)]);
        Assert.Equal(new PurchaseVarianceEffects(0, 0, 0, 100, 0, 0, 100), report.Effects);
        Assert.Empty(report.FirstIncreases);
        Assert.Equal(0m, report.Current.ComparableKilograms);

        report = Calculate([Line(10, 1, 1, 3, 100)], [Line(20, 1, 1, 3, 100)]);
        Assert.Equal(new PurchaseVarianceEffects(0, 0, 0, 0, 0, 0, 0), report.Effects);
        Assert.Empty(report.FirstIncreases);
    }

    [Fact]
    public void Effects_UnitChangeWithoutConversionDoesNotInventNewOrRemovedGroups()
    {
        var report = Calculate([Line(10, 1, 1, null, 20), Line(11, 2, 1, 3, 50)],
            [Line(20, 1, 1, 3, 30), Line(21, 2, 1, null, 40)]);

        Assert.Equal(new PurchaseVarianceEffects(0, 0, 0, 0, 0, 0, 0), report.Effects);
        Assert.Empty(report.FirstIncreases);
        Assert.Equal(0m, report.Current.ComparableKilograms);
    }

    [Fact]
    public async Task Report_UsesLastValidBaselineAndDoesNotQuoteRateFromPartialInvoice()
    {
        var erp = new FakeErpReader();
        erp.Pfas.Add(new() { Id = 7, Code = "1007001", Title = "سینه مرغ" });
        erp.MasterLists[ErpMasterKind.Units] = [new() { Id = 39, Code = "kilogram" }];

        AddInvoice(erp, 1, "2026-10-10", 2, Item(1, 39, 20, 0));
        AddInvoice(erp, 2, "2026-10-11", 2, Item(1, 50, 20, 0));
        AddInvoice(erp, 3, "2026-10-24", 2, Item(1, 39, 900, 0),
            new ErpPurchaseInvoiceItem { ProductFeatureApplicabilityId = 7, Qty = 1, UnitId = 39 });
        AddInvoice(erp, 4, "2026-10-25", 2, Item(1, 39, 30, 0));

        var controller = new PurchaseCostVarianceController(new PurchaseCostVarianceService(new Settings(), new Factory(erp), new FixedClock()));
        var report = Assert.IsType<PurchaseVarianceReport>(Assert.IsType<OkObjectResult>(await controller.Report(1405, 8, [7], default)).Value);

        Assert.True(report.Incomplete);
        Assert.Equal(1, report.Current.InvalidLines);
        var partial = Assert.Single(report.Documents, d => d.InvoiceId == 3);
        Assert.Equal(900m, partial.NetAmount);
        Assert.Null(partial.Rate);
        Assert.False(partial.IsFirstIncrease);
        Assert.Equal(10m, report.Effects.Rate);
        Assert.Equal(880m, report.Effects.Incomparable);
        var increase = Assert.Single(report.FirstIncreases);
        Assert.Equal(1, increase.Baseline.InvoiceId);
        Assert.Equal(4, increase.First.InvoiceId);
    }

    [Fact]
    public async Task Report_FailsWithControlledErrorWhenErpDetailReadIsFatal()
    {
        var erp = new FakeErpReader();
        erp.Pfas.Add(new() { Id = 7 });
        AddInvoice(erp, 1, "2026-10-10", 2, Item(1, 39, 20, 0));
        erp.InvoiceDetailErrors[1] = new ErpException("test ERP error", 503, "");

        var controller = new PurchaseCostVarianceController(new PurchaseCostVarianceService(new Settings(), new Factory(erp), new FixedClock()));
        var error = Assert.IsType<ObjectResult>(await controller.Report(1405, 8, [7], default));
        Assert.Equal(502, error.StatusCode);
    }

    [Fact]
    public async Task Report_ReadsApprovedInvoicesAndFindsFirstHigherWeightedRate()
    {
        var erp = new FakeErpReader();
        erp.Products.Add(new() { Id = 10, UnitId = 39 });
        erp.Pfas.Add(new() { Id = 7, ProductId = 10, UnitId = 50, UnitFactor = 2, Code = "1007001", Title = "سینه مرغ" });
        erp.MasterLists[ErpMasterKind.Units] = [new() { Id = 39, Code = "kilogram" }, new() { Id = 40, Code = "gram" }];
        erp.Conversions[(39, 40)] = 1000m;
        AddInvoice(erp, 1, "2026-10-10", 2, Item(1, 39, 10, 6));
        AddInvoice(erp, 2, "2026-10-11", 2, Item(1, 39, 20, 10), Item(500, 40, 0.04m, 0));
        AddInvoice(erp, 3, "2026-10-24", 2, Item(1, 39, 20, 0));
        AddInvoice(erp, 4, "2026-10-25", 2, Item(2, 50, 60, 4), Item(1, 51, 10, 0));
        AddInvoice(erp, 5, "2026-10-26", 2, Item(1, 39, 40, 5), Item(1, 39, 18, 0));
        AddInvoice(erp, 6, "2026-10-27", 1, Item(1, 39, 500, 0));
        AddInvoice(erp, 7, "2026-10-28", 2, Item(1, 39, 30, 31), new ErpPurchaseInvoiceItem { ProductFeatureApplicabilityId = 7, Qty = 1, UnitId = 39 });
        erp.InvoiceDetailErrors[7] = new JsonException();
        AddInvoice(erp, 8, "2026-10-29", 2, Item(1, 39, 30, 31), new ErpPurchaseInvoiceItem { ProductFeatureApplicabilityId = 7, Qty = 1, UnitId = 39 });
        AddInvoice(erp, 9, "2026-10-30", 2, Item(1, 39, 30, 0));
        erp.InvoiceDetails[9]!.Date = "unreadable";
        var increasedInvoice = erp.InvoiceDetails[5]!;
        increasedInvoice.CreationDate = "2026-10-26T22:00:00Z";
        increasedInvoice.StatusHistories =
        [
            new() { Status = 2, CreationDate = "2026-10-28T00:00:00" },
            new() { Status = 1, CreationDate = "2026-10-26T00:00:00" },
            new() { Status = 2, CreationDate = "2026-10-27T02:00:00+03:30" }
        ];

        var service = new PurchaseCostVarianceService(new Settings(), new Factory(erp), new FixedClock());
        var controller = new PurchaseCostVarianceController(service);
        var catalog = Assert.IsType<PurchaseVarianceCatalog>(Assert.IsType<OkObjectResult>(await controller.Items("۱۰۰۷۰۰۱", default)).Value);
        Assert.Equal(7, Assert.Single(catalog.Items).PfaId);
        var report = Assert.IsType<PurchaseVarianceReport>(Assert.IsType<OkObjectResult>(await controller.Report(1405, 8, [7], default)).Value);

        Assert.Equal(34m, report.Previous.NetAmount);
        Assert.Equal(199m, report.Current.NetAmount);
        Assert.Equal(7m, report.Current.Kilograms);
        Assert.Equal(1, report.Current.UnreadInvoices);
        Assert.Equal(1, report.Current.UndatedInvoices);
        Assert.Equal(2, report.Current.InvalidLines);
        Assert.Equal(1, report.Current.UnconvertedLines);
        Assert.True(report.Incomplete);
        Assert.DoesNotContain(6, erp.InvoiceDetailCalls);
        var mixed = Assert.Single(report.Documents, d => d.InvoiceId == 4);
        Assert.Null(mixed.Kilograms);
        Assert.Null(mixed.Rate);
        var increase = Assert.Single(report.FirstIncreases);
        Assert.Equal("INV-2", increase.Baseline.Number);
        Assert.Equal(20m, increase.Baseline.Rate);
        Assert.Equal("INV-5", increase.First.Number);
        Assert.Equal(26.5m, increase.First.Rate);
        Assert.Equal(new DateTime(2026, 10, 27, 1, 30, 0), increase.First.CreatedAt);
        Assert.Equal(new DateTime(2026, 10, 27, 2, 0, 0), increase.First.FirstApprovedAt);
        Assert.Null(increase.Baseline.FirstApprovedAt);
        Assert.Equal(10m, report.Effects.Incomparable);
        Assert.Equal(165m, report.Effects.Rate + report.Effects.Quantity + report.Effects.Mix + report.Effects.Incomparable);
        Assert.IsType<BadRequestObjectResult>(await controller.Report(1405, 8, [99], default));
        Assert.IsType<BadRequestObjectResult>(await controller.Report(1405, 8, [7, 7], default));
        Assert.IsType<BadRequestObjectResult>(await controller.Report(1405, 8, [], default));
    }

    private static PurchaseVarianceReport Calculate(PurchaseVarianceLine[] oldLines, PurchaseVarianceLine[] newLines)
    {
        Assert.True(PurchaseCostVarianceService.TryGetPeriods(Today, null, null, out var previous, out var current));
        return PurchaseCostVarianceService.Calculate(new(previous), new(current), oldLines, newLines, [], true);
    }

    private static PurchaseVarianceLine Line(int invoice, int pfa, int? supplier, decimal? kg, decimal amount)
        => new(invoice, pfa, supplier, null, $"INV-{invoice}", new DateOnly(2026, 10, 1).AddDays(invoice), null, null, kg, amount);

    private static ErpPurchaseInvoiceItem Item(decimal qty, int unit, decimal fee, decimal discount)
        => new() { ProductFeatureApplicabilityId = 7, Qty = qty, UnitId = unit, Fee = fee, DiscountAmount = discount };

    private static void AddInvoice(FakeErpReader reader, int id, string date, int status, params ErpPurchaseInvoiceItem[] items)
    {
        reader.Doc(ErpDocKind.PurchaseInvoices, new() { Id = id, Date = date, Status = status });
        reader.InvoiceDetails[id] = new() { Id = id, Status = status, Date = date, Number = $"INV-{id}", Supplier = 25, SupplierName = "تأمین‌کننده", Items = items.ToList() };
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class Factory(IErpReader reader) : IErpClientFactory
    {
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => reader;
    }

    private sealed class Settings : ISettingsService
    {
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new PricingSettings());
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "https://erp.invalid" };
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public string EncryptPassword(string plain) => throw new NotSupportedException();
        public List<CostComponentDto> CostComponents(PricingSettings settings) => [];
    }
}
