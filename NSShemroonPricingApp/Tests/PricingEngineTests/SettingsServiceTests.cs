using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>SettingsService روی SQLite درون‌حافظه با ErpCredentialProtector واقعی.</summary>
public sealed class SettingsServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());

    public SettingsServiceTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private SettingsService Service(out AppDbContext db)
    {
        db = new AppDbContext(_options);
        return new SettingsService(db, _protector);
    }

    private static SettingsUpdateRequest Request(string? password, string url = "https://erp.example/api", string user = "erp-user") => new()
    {
        ErpBaseUrl = url,
        ErpApiVersion = "v1.0",
        ErpUsername = user,
        ErpPassword = password,
        ReferenceFacilityId = 11,
        ReferenceFacilityTitle = "انبار مرکزی",
        PeriodId = 7,
        TypeRaw = "1",
        TypeSemi = "2",
        TypeFinal = "3",
        MultiVariantRule = MultiVariantRules.Max,
        CompanyName = "نگین سلامت شمرون",
        Currency = "تومان",
        NightlyEnabled = false,
        NightlyTime = "05:30"
    };

    [Fact]
    public async Task Save_ValuesRoundTrip_AndPasswordIsEncrypted()
    {
        var svc = Service(out var db);
        using (db) Assert.Null(await svc.SaveAsync(Request("secret-1"), "admin"));

        var reader = Service(out var db2);
        using (db2)
        {
            var s = await reader.GetAsync();
            Assert.Equal("https://erp.example/api", s.ErpBaseUrl);
            Assert.Equal("erp-user", s.ErpUsername);
            Assert.Equal(11, s.ReferenceFacilityId);
            Assert.Equal("انبار مرکزی", s.ReferenceFacilityTitle);
            Assert.Equal(7, s.PeriodId);
            Assert.Equal(MultiVariantRules.Max, s.MultiVariantRule);
            Assert.Equal("تومان", s.Currency);
            Assert.False(s.NightlyEnabled);
            Assert.Equal("05:30", s.NightlyTime);
            Assert.False(s.OverheadEnabled);
            Assert.DoesNotContain("secret-1", s.ErpPasswordEncrypted);
            Assert.Equal("secret-1", reader.GetConnection(s)!.Password);
            Assert.DoesNotContain(db2.AppSettings.ToList(), r => r.Value.Contains("secret-1"));
        }
    }

    [Fact]
    public async Task Save_EmptyPassword_KeepsStoredPassword()
    {
        var svc = Service(out var db);
        using (db)
        {
            Assert.Null(await svc.SaveAsync(Request("secret-1"), "admin"));
            Assert.Null(await svc.SaveAsync(Request(""), "admin"));
            Assert.Equal("secret-1", svc.GetConnection(await svc.GetAsync())!.Password);
        }
    }

    [Fact]
    public async Task ErpUrl_IsWriteOnly_NotSentToUi_EmptyKeepsSaved()
    {
        var svc = Service(out var db);
        using (db)
        {
            Assert.Null(await svc.SaveAsync(Request("secret-1"), "admin"));

            var ui = await svc.GetForUiAsync();
            Assert.True(ui.HasErpBaseUrl);
            Assert.DoesNotContain("erp.example", System.Text.Json.JsonSerializer.Serialize(ui));

            // آدرس خالی (فرم تنظیمات بعد از بارگذاری) = همان آدرس و همان رمز ذخیره‌شده
            Assert.Null(await svc.SaveAsync(Request(null, url: ""), "admin"));
            var s = await svc.GetAsync();
            Assert.Equal("https://erp.example/api", s.ErpBaseUrl);
            Assert.Equal("secret-1", svc.GetConnection(s)!.Password);
        }
    }

    [Theory]
    [InlineData("https://evil.example/api", "erp-user")]
    [InlineData("https://erp.example/api", "other-user")]
    public async Task Save_ChangedUrlOrUserWithoutPassword_IsRejected(string url, string user)
    {
        var svc = Service(out var db);
        using (db)
        {
            Assert.Null(await svc.SaveAsync(Request("secret-1"), "admin"));

            var error = await svc.SaveAsync(Request(null, url, user), "admin");

            Assert.Equal(SettingsService.ErpPasswordRequiredMessage, error);
            var s = await svc.GetAsync();
            Assert.Equal("https://erp.example/api", s.ErpBaseUrl);
            Assert.Equal("erp-user", s.ErpUsername);

            // با رمز جدید پذیرفته می‌شود
            Assert.Null(await svc.SaveAsync(Request("secret-2", url, user), "admin"));
            Assert.Equal("secret-2", svc.GetConnection(await svc.GetAsync())!.Password);
        }
    }

    [Fact]
    public void SameErpTarget_IgnoresTrailingSlashAndCaseOfUrl()
    {
        Assert.True(SettingsService.SameErpTarget("https://ERP.example/api/", "u", "https://erp.example/api", "u"));
        Assert.False(SettingsService.SameErpTarget("https://erp.example/api", "U", "https://erp.example/api", "u"));
    }

    [Fact]
    public async Task PriceSource_DefaultsToApp_ErpPersists_NullKeepsPrevious_InvalidRejected()
    {
        var svc = Service(out var db);
        using (db)
        {
            Assert.Equal(PriceSources.App, (await svc.GetAsync()).PriceSource);

            var erp = Request("secret-1");
            erp.PriceSource = PriceSources.Erp;
            Assert.Null(await svc.SaveAsync(erp, "admin"));
        }

        var svc2 = Service(out var db2);
        using (db2)
        {
            Assert.Equal(PriceSources.Erp, (await svc2.GetAsync()).PriceSource);
            Assert.Equal(PriceSources.Erp, (await svc2.GetForUiAsync()).PriceSource);

            var keep = Request(null);
            keep.PriceSource = null;
            Assert.Null(await svc2.SaveAsync(keep, "admin"));
        }

        var svc3 = Service(out var db3);
        using (db3)
        {
            Assert.Equal(PriceSources.Erp, (await svc3.GetAsync()).PriceSource);

            var bad = Request(null);
            bad.PriceSource = "xyz";
            Assert.Equal("منبع قیمت معتبر نیست.", await svc3.SaveAsync(bad, "admin"));
            Assert.Equal(PriceSources.Erp, (await svc3.GetAsync()).PriceSource);
        }
    }
}
