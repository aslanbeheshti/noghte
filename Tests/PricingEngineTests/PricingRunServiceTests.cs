using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>تنظیمات ذخیره‌شده واقعاً به موتور و به meta‌ی snapshot می‌رسند.</summary>
public class PricingRunServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    private ServiceCollection CreateServices()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        var services = new ServiceCollection();
        services.AddScoped(_ => new AppDbContext(options));
        services.AddScoped<IPurchaseInvoiceCacheService, PurchaseInvoiceCacheService>();
        return services;
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task ComputeAsync_PassesRulePeriodAndFacilityFromSettings()
    {
        var erp = new FakeErpReader().WithDefaultPeriod() // دوره‌ی ۲ تاریخ را پوشش می‌دهد، ولی تنظیمات دوره‌ی ثابت ۷ را می‌خواهد
            .Product(2, 1, "R-102", "ران مرغ", 1, "کیلوگرم", 1, 21)
            .Product(30, 3, "F-301", "غذا", 1, "پرس")
            .Bom(300, Ing(2, 1m, 1, 20, 21))
            .SimpleKardex(2, 1m, 50m)
            .Invoice(1, "2026-09-23", 20, 100m)
            .Invoice(2, "2026-09-23", 21, 400m, qty: 2);
        erp.InvoiceDetails[2]!.Items![0].DiscountAmount = 200m;
        erp.LastPrices[21] = 900m;

        var settings = new PricingSettings
        {
            ErpBaseUrl = "http://erp.test",
            ErpUsername = "u",
            ErpPasswordEncrypted = "enc",
            PriceSource = PriceSources.Erp,
            MultiVariantRule = MultiVariantRules.Max,
            PeriodId = 7,
            ReferenceFacilityId = 11,
            ReferenceFacilityTitle = "انبار مرکزی"
        };

        var services = CreateServices();
        services.AddSingleton<ISettingsService>(new FakeSettings(settings));
        services.AddSingleton<IErpClientFactory>(new FakeFactory(erp));
        services.AddSingleton<IOpeningBalanceStore>(new NoOpenings());
        var sp = services.BuildServiceProvider();
        var runs = new PricingRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<PricingRunService>.Instance);

        var date = new DateOnly(2026, 10, 1);
        var (result, meta) = await runs.ComputeAsync(date, SnapshotSources.Manual, "fin", null, CancellationToken.None);

        var row = Assert.Single(result.Rows, r => r.Kind != ProductKinds.Raw);
        Assert.Equal(300m, row.LastPrice);             // max، نه میانگین ۲۰۰
        Assert.Equal(50m, row.AvgPrice);
        Assert.Equal(2, erp.InvoiceDetailCalls.Count);
        Assert.Equal(7, result.Period!.Id);            // دوره‌ی ثابت
        Assert.All(erp.KardexCalls, c => { Assert.Equal(7, c.PeriodId); Assert.Equal(11, c.FacilityId); });
        Assert.NotEmpty(erp.KardexCalls);
        Assert.Equal(11, meta.FacilityId);
        Assert.Equal("انبار مرکزی", meta.FacilityTitle);
        Assert.Equal(MultiVariantRules.Max, meta.MultiVariantRule);
        Assert.Equal("fin", meta.CreatedBy);
        Assert.Equal(date, result.Date);
    }

    /// <summary>«کالاهای بی‌هزینه» ذخیره‌شده در تنظیمات به موتور می‌رسد: ردیف آب (که با snapshot ذخیره می‌شود) ۰ و کامل، و غذا کامل.</summary>
    [Fact]
    public async Task ComputeAsync_PassesZeroCostCodesFromSettings()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(2, 1, "R-102", "برنج", 1, "کیلوگرم")
            .Product(5, 1, "W-501", "آب شرب", 1, "کیلوگرم")
            .Product(30, 3, "F-301", "سوپ", 1, "پرس")
            .Bom(300, Ing(2, 1m, 1), Ing(5, 0.8m, 1))
            .SimpleKardex(2, 1m, 50m)
            .Invoice(1, "2026-09-23", 20, 100m);

        var settings = new PricingSettings
        {
            ErpBaseUrl = "http://erp.test",
            ErpUsername = "u",
            ErpPasswordEncrypted = "enc",
            PriceSource = PriceSources.Erp,
            ReferenceFacilityId = 11,
            ZeroCostCodes = "w-۵۰۱" // حروف کوچک و ارقام فارسی
        };

        var services = CreateServices();
        services.AddSingleton<ISettingsService>(new FakeSettings(settings));
        services.AddSingleton<IErpClientFactory>(new FakeFactory(erp));
        services.AddSingleton<IOpeningBalanceStore>(new NoOpenings());
        var sp = services.BuildServiceProvider();
        var runs = new PricingRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<PricingRunService>.Instance);

        var (result, _) = await runs.ComputeAsync(new DateOnly(2026, 10, 1), SnapshotSources.Manual, "fin", null, CancellationToken.None);

        var water = Assert.Single(result.Rows, r => r.PfaId == 50);
        Assert.Equal(0m, water.LastPrice);
        Assert.Equal(0m, water.AvgPrice);
        Assert.Contains(PricingWarnings.ZeroCostItem, water.Warnings);
        var soup = Assert.Single(result.Rows, r => r.PfaId == 300);
        Assert.False(soup.IncompleteLast);
        Assert.False(soup.IncompleteAvg);
        Assert.Equal(100m, soup.LastPrice);
    }

    /// <summary>«کالاهای حذف‌شده از BOM» ذخیره‌شده در تنظیمات به موتور می‌رسد: خط آب از درخت سوپ حذف و سوپ کامل است.</summary>
    [Fact]
    public async Task ComputeAsync_PassesBomExcludedCodesFromSettings()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(2, 1, "R-102", "برنج", 1, "کیلوگرم")
            .Product(5, 1, "W-501", "آب شرب", 1, "کیلوگرم")
            .Product(30, 3, "F-301", "سوپ", 1, "پرس")
            .Bom(300, Ing(2, 1m, 1), Ing(5, 0.8m, 1))
            .SimpleKardex(2, 1m, 50m)
            .Invoice(1, "2026-09-23", 20, 100m);

        var settings = new PricingSettings
        {
            ErpBaseUrl = "http://erp.test",
            ErpUsername = "u",
            ErpPasswordEncrypted = "enc",
            PriceSource = PriceSources.Erp,
            ReferenceFacilityId = 11,
            BomExcludedCodes = "w-۵۰۱"
        };

        var services = CreateServices();
        services.AddSingleton<ISettingsService>(new FakeSettings(settings));
        services.AddSingleton<IErpClientFactory>(new FakeFactory(erp));
        services.AddSingleton<IOpeningBalanceStore>(new NoOpenings());
        var sp = services.BuildServiceProvider();
        var runs = new PricingRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<PricingRunService>.Instance);

        var (result, _) = await runs.ComputeAsync(new DateOnly(2026, 10, 1), SnapshotSources.Manual, "fin", null, CancellationToken.None);

        var soup = Assert.Single(result.Rows, r => r.PfaId == 300);
        Assert.DoesNotContain(soup.Detail.Children, c => c.ProductId == 5);
        Assert.Single(soup.Detail.Children);
        Assert.False(soup.IncompleteLast);
        Assert.Equal(100m, soup.LastPrice);
        Assert.DoesNotContain(result.Rows, r => r.PfaId == 50); // آب دیگر برگ هیچ BOMی نیست
    }

    [Fact]
    public async Task ComputeAsync_ErpNotConfigured_FailsWithPersianMessage()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISettingsService>(new FakeSettings(new PricingSettings(), connection: false));
        services.AddSingleton<IErpClientFactory>(new FakeFactory(new FakeErpReader()));
        var sp = services.BuildServiceProvider();
        var runs = new PricingRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<PricingRunService>.Instance);

        var ex = await Assert.ThrowsAsync<PricingException>(() =>
            runs.ComputeAsync(new DateOnly(2026, 10, 1), SnapshotSources.Manual, "fin", null, CancellationToken.None));
        Assert.Contains("اتصال ERP", PricingRunService.DescribeError(ex));
    }

    private sealed class NoOpenings : IOpeningBalanceStore
    {
        public Task<IReadOnlyDictionary<int, decimal>> LoadFeesAsync(int facilityId, CancellationToken ct = default)
            => throw new InvalidOperationException("منبع ERP نباید فی انبارگردانی بخواند");
    }

    private sealed class FakeFactory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public FakeFactory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => _reader;
    }

    private sealed class FakeSettings : ISettingsService
    {
        private readonly PricingSettings _s;
        private readonly bool _connection;
        public FakeSettings(PricingSettings s, bool connection = true) { _s = s; _connection = connection; }

        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_s);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings)
            => _connection ? new ErpConnection { BaseUrl = settings.ErpBaseUrl, Username = settings.ErpUsername, Password = "p" } : null;
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }
}
