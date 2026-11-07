using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// داشبورد شعبه: جمع‌های دیتابیسی (فروش دیروز در برابر هفته‌ی قبل، روند ۳۰ روزه با پیش‌بینی، پرمصرف‌ترین مواد اولیه،
/// بستن روز)، محدوده‌ی شعبه (کاربر شعبه / مقایسه‌ی شعب مجاز ادمین) و بخش ERP (بدون اعتبار، کش، ترتیب نزدیک به اتمام).
/// ERP جعلی روی هر نوشتن استثنا می‌دهد.
/// </summary>
public class BranchDashboardTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 12);
    private static readonly DateOnly Yesterday = Today.AddDays(-1);

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    private static readonly List<Facility> Facilities = new()
    {
        new Facility { Id = 1044, Name = "انبار مرکزی" },
        new Facility { Id = 11, Name = "شعبه ۱۱" },
        new Facility { Id = 44, Name = "شعبه ۴۴" }
    };

    public BranchDashboardTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);
    private BranchDashboardService Dash(BranchDbContext db) => new(db, () => Facilities);

    private static CurrentUserInfo Clerk(int facility = 11, bool creds = true) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = creds ? "erp-user" : "", ErpPasswordDecrypted = creds ? "x" : ""
    };

    private static CurrentUserInfo Admin(bool all, params int[] allowed) => new()
    {
        UserId = 2, FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = all, AllowedFacilityIds = allowed
    };

    private static SalesActualEntry Sale(int facility, DateOnly date, int item, decimal qty)
        => new() { FacilityId = facility, SaleDate = date, ItemId = item, ItemName = "غذا " + item, QtySold = qty, UnitTitle = "پرس" };

    private static SalesConsumptionEntry Use(int facility, DateOnly date, int item, decimal qty, string unit = "کیلوگرم")
        => new() { FacilityId = facility, ConsumptionDate = date, ItemId = item, ItemName = "ماده " + item, UnitTitle = unit, ConsumedQty = qty };

    // ------------------------------------------------------------------ جمع‌های دیتابیسی

    [Fact]
    public async Task Sales_YesterdayVsSameWeekdayLastWeek_OwnFacilityOnly()
    {
        using (var db = NewDb())
        {
            db.SalesActualEntries.AddRange(
                Sale(11, Yesterday, 1, 10), Sale(11, Yesterday, 2, 5),          // دیروز = ۱۵
                Sale(11, Yesterday.AddDays(-7), 1, 10),                         // هفته‌ی قبل = ۱۰
                Sale(11, Yesterday.AddDays(-6), 1, 999),                        // روز دیگر، در مقایسه نیست
                Sale(44, Yesterday, 1, 500));                                   // شعبه‌ی دیگر
            db.SaveChanges();
        }

        using var db2 = NewDb();
        var dto = await Dash(db2).GetAsync(Clerk(11), Today);

        Assert.Equal(BranchDashboardDto.ModeFacility, dto.Mode);
        Assert.Equal(Yesterday, dto.Yesterday);
        Assert.Equal(15m, dto.Sales.YesterdayQty);
        Assert.Equal(10m, dto.Sales.LastWeekQty);
        Assert.Equal(50m, dto.Sales.ChangePct);
        Assert.True(dto.Sales.HasAnySales);
        Assert.Equal(Yesterday, dto.Sales.LastSaleDate);

        // هفته‌ی قبل ثبت نشده → درصد تغییر null (نه بی‌نهایت)
        var other = await Dash(db2).GetAsync(Clerk(44), Today);
        Assert.Equal(500m, other.Sales.YesterdayQty);
        Assert.Null(other.Sales.LastWeekQty);
        Assert.Null(other.Sales.ChangePct);

        // شعبه‌ی بی‌داده
        var empty = await Dash(db2).GetAsync(Clerk(1044), Today);
        Assert.Null(empty.Sales.YesterdayQty);
        Assert.False(empty.Sales.HasAnySales);
        Assert.Empty(empty.TopConsumption7);
    }

    [Fact]
    public async Task Trend_Is30DaysUpToYesterday_WithForecastOverlay()
    {
        using (var db = NewDb())
        {
            db.SalesActualEntries.AddRange(
                Sale(11, Yesterday, 1, 4), Sale(11, Yesterday, 2, 6),
                Sale(11, Yesterday.AddDays(-29), 1, 3),
                Sale(11, Yesterday.AddDays(-30), 1, 77),   // بیرون از بازه
                Sale(11, Today, 1, 88));                   // امروز در روند نیست
            db.SalesForecastEntries.AddRange(
                new SalesForecastEntry { FacilityId = 11, ItemId = 1, ForecastDate = Yesterday, Quantity = 8 },
                new SalesForecastEntry { FacilityId = 11, ItemId = 2, ForecastDate = Yesterday, Quantity = 4 },
                new SalesForecastEntry { FacilityId = 11, ItemId = 1, ForecastDate = Yesterday.AddDays(-3), Quantity = 5 },
                new SalesForecastEntry { FacilityId = 44, ItemId = 1, ForecastDate = Yesterday.AddDays(-2), Quantity = 50 });
            db.SaveChanges();
        }

        using var db2 = NewDb();
        var dto = await Dash(db2).GetAsync(Clerk(11), Today);

        Assert.Equal(30, dto.Trend.Count);
        Assert.Equal(Yesterday.AddDays(-29), dto.Trend[0].Date);
        Assert.Equal(Yesterday, dto.Trend[^1].Date);
        Assert.Equal(3m, dto.Trend[0].Actual);
        Assert.Equal(10m, dto.Trend[^1].Actual);
        Assert.Equal(12m, dto.Trend[^1].Forecast);
        Assert.Equal(5m, dto.Trend[^4].Forecast);
        Assert.Null(dto.Trend[^4].Actual);            // روز بدون فروش ثبت‌شده = null (شکاف)، نه صفر
        Assert.Null(dto.Trend[^3].Forecast);          // پیش‌بینی شعبه‌ی ۴۴ نیامده
        Assert.True(dto.HasForecast);
        Assert.DoesNotContain(dto.Trend, p => p.Actual == 77m || p.Actual == 88m);

        var noForecast = await Dash(db2).GetAsync(Clerk(44), Today);
        Assert.True(noForecast.HasForecast);          // شعبه‌ی ۴۴ یک پیش‌بینی دارد
        var none = await Dash(db2).GetAsync(Clerk(1044), Today);
        Assert.False(none.HasForecast);
        Assert.All(none.Trend, p => { Assert.Null(p.Actual); Assert.Null(p.Forecast); });
    }

    [Fact]
    public async Task TopConsumption_7And30Days_RankedAndCapped()
    {
        using (var db = NewDb())
        {
            // ۱۲ ماده در ۳ روز اخیر (برای سقف ۱۰)
            for (var i = 1; i <= 12; i++) db.SalesConsumptionEntries.Add(Use(11, Yesterday.AddDays(-2), 100 + i, i));
            db.SalesConsumptionEntries.AddRange(
                Use(11, Yesterday, 112, 3),                       // ماده‌ی ۱۱۲ = ۱۵ در ۷ روز
                Use(11, Yesterday.AddDays(-20), 500, 1000),       // فقط در ۳۰ روز
                Use(11, Yesterday.AddDays(-7), 501, 900),         // روز هشتم: فقط در ۳۰ روز
                Use(11, Yesterday.AddDays(-30), 502, 5000),       // بیرون از ۳۰ روز
                Use(11, Today, 503, 7000),                        // امروز حساب نمی‌شود
                Use(44, Yesterday, 600, 9999));                   // شعبه‌ی دیگر
            db.SaveChanges();
        }

        using var db2 = NewDb();
        var dto = await Dash(db2).GetAsync(Clerk(11), Today);

        Assert.Equal(10, dto.TopConsumption7.Count);
        Assert.Equal(112, dto.TopConsumption7[0].ItemId);
        Assert.Equal(15m, dto.TopConsumption7[0].Qty);
        Assert.Equal("کیلوگرم", dto.TopConsumption7[0].UnitTitle);
        Assert.Equal(111, dto.TopConsumption7[1].ItemId);
        Assert.DoesNotContain(dto.TopConsumption7, c => c.ItemId is 500 or 501 or 502 or 503 or 600);

        Assert.Equal(10, dto.TopConsumption30.Count);
        Assert.Equal(new[] { 500, 501, 112 }, dto.TopConsumption30.Take(3).Select(c => c.ItemId));
        Assert.DoesNotContain(dto.TopConsumption30, c => c.ItemId is 502 or 503 or 600);
        Assert.True(dto.TopConsumption30.Zip(dto.TopConsumption30.Skip(1)).All(p => p.First.Qty >= p.Second.Qty));
    }

    [Fact]
    public async Task DayClosure_YesterdayAndToday()
    {
        var closedAt = new DateTime(2026, 10, 12, 6, 0, 0, DateTimeKind.Utc);
        using (var db = NewDb())
        {
            db.DayClosureRecords.AddRange(
                new DayClosureRecord { FacilityId = 11, LedgerDate = Yesterday, IsClosed = true, ClosedAt = closedAt },
                new DayClosureRecord { FacilityId = 11, LedgerDate = Today, IsClosed = false, ReopenedAt = closedAt }, // بازگشایی‌شده
                new DayClosureRecord { FacilityId = 44, LedgerDate = Today, IsClosed = true, ClosedAt = closedAt });
            db.SaveChanges();
        }

        using var db2 = NewDb();
        var dto = await Dash(db2).GetAsync(Clerk(11), Today);
        Assert.True(dto.Closure.Yesterday.IsClosed);
        Assert.Equal(Yesterday, dto.Closure.Yesterday.Date);
        Assert.Equal(closedAt, dto.Closure.Yesterday.ClosedAt);
        Assert.False(dto.Closure.Today.IsClosed);
        Assert.Equal(Today, dto.Closure.Today.Date);

        var other = await Dash(db2).GetAsync(Clerk(44), Today);
        Assert.False(other.Closure.Yesterday.IsClosed);
        Assert.True(other.Closure.Today.IsClosed);
    }

    // ------------------------------------------------------------------ مقایسه‌ی شعب (ادمین کل)

    [Fact]
    public async Task Compare_CoversOnlyAllowedFacilities_WithDbOnlyStatus()
    {
        using (var db = NewDb())
        {
            db.SalesActualEntries.AddRange(
                Sale(11, Yesterday, 1, 20), Sale(11, Yesterday.AddDays(-7), 1, 40), Sale(11, Yesterday.AddDays(-10), 1, 5),
                Sale(44, Yesterday, 1, 70), Sale(1044, Yesterday, 1, 1));
            db.DayClosureRecords.Add(new DayClosureRecord { FacilityId = 11, LedgerDate = Yesterday, IsClosed = true });
            db.SafetyStockItems.AddRange(
                new SafetyStockItem { FacilityId = 11, ItemId = 1, MinimumQty = 10, IsActive = true },
                new SafetyStockItem { FacilityId = 11, ItemId = 2, MinimumQty = 10, IsActive = true },
                new SafetyStockItem { FacilityId = 11, ItemId = 3, MinimumQty = 10, IsActive = true },   // در snapshot نیست
                new SafetyStockItem { FacilityId = 11, ItemId = 4, MinimumQty = 10, IsActive = false },
                new SafetyStockItem { FacilityId = 44, ItemId = 1, MinimumQty = 10, IsActive = true });
            // snapshot شبانه: قدیمی‌تر (نادیده) و آخرین
            db.DailyInventoryLedgerEntries.AddRange(
                new DailyInventoryLedgerEntry { FacilityId = 11, ItemId = 1, LedgerDate = Yesterday.AddDays(-1), ActualClosingQty = 100 },
                new DailyInventoryLedgerEntry { FacilityId = 11, ItemId = 1, LedgerDate = Yesterday, ActualClosingQty = 4 },
                new DailyInventoryLedgerEntry { FacilityId = 11, ItemId = 2, LedgerDate = Yesterday, ActualClosingQty = 12 },
                new DailyInventoryLedgerEntry { FacilityId = 11, ItemId = 2, LedgerDate = Today, ActualClosingQty = null });
            db.SaveChanges();
        }

        using var db2 = NewDb();
        var limited = await Dash(db2).GetAsync(Admin(false, 11), Today);
        Assert.Equal(BranchDashboardDto.ModeCompare, limited.Mode);
        var row = Assert.Single(limited.Facilities);
        Assert.Equal(11, row.FacilityId);
        Assert.Equal("شعبه ۱۱", row.FacilityName);
        Assert.Equal(20m, row.YesterdayQty);
        Assert.Equal(-50m, row.ChangePct);
        Assert.Equal(65m, row.Total30);
        Assert.Equal(30, row.Trend.Count);
        Assert.Equal(20m, row.Trend[^1]);
        Assert.True(row.YesterdayClosed);
        Assert.False(row.TodayClosed);
        Assert.Equal(3, row.SafetyCount);
        Assert.Equal(1, row.UnderSafety);            // فقط کالای ۱ (۴ < ۱۰)؛ کالای ۳ در snapshot نیست
        Assert.Equal(Yesterday, row.UnderSafetyAsOf);
        Assert.Equal(20m, limited.Sales.YesterdayQty); // جمع کلی فقط شعب مجاز
        Assert.Empty(limited.TopConsumption7);         // نمای مقایسه مصرف شعبه‌ای ندارد

        var all = await Dash(db2).GetAsync(Admin(true), Today);
        Assert.Equal(new[] { 1044, 11, 44 }, all.Facilities.Select(f => f.FacilityId));
        Assert.Equal(91m, all.Sales.YesterdayQty);
        var f44 = all.Facilities.Single(f => f.FacilityId == 44);
        Assert.Null(f44.UnderSafety);                // snapshot ندارد → «—»
        Assert.Equal(1, f44.SafetyCount);

        var none = await Dash(db2).GetAsync(Admin(false), Today);
        Assert.Empty(none.Facilities);
    }

    [Fact]
    public async Task ImpersonatingAdmin_SeesThatBranchView()
    {
        using (var db = NewDb())
        {
            db.SalesActualEntries.AddRange(Sale(11, Yesterday, 1, 9), Sale(44, Yesterday, 1, 70));
            db.SaveChanges();
        }
        // نشست «ورود به‌جای» کاربر شعبه‌ی ۴۴: نقش Branch، شعبه‌ی ۴۴ و ImpersonatorUserId
        var impersonated = Clerk(44);
        impersonated.ImpersonatorUserId = 2;
        using var db2 = NewDb();
        var dto = await Dash(db2).GetAsync(impersonated, Today);
        Assert.Equal(BranchDashboardDto.ModeFacility, dto.Mode);
        Assert.Equal(70m, dto.Sales.YesterdayQty);
        Assert.Empty(dto.Facilities);
    }

    [Fact]
    public void Controller_IsBranchAuthorized_FacilityScoped_AndTakesNoFacilityFromRequest()
    {
        var t = typeof(BranchDashboardController);
        Assert.NotNull(t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).SingleOrDefault());
        Assert.NotNull(t.GetCustomAttributes(typeof(FacilityScopeAttribute), false).SingleOrDefault());
        var route = (RouteAttribute)t.GetCustomAttributes(typeof(RouteAttribute), false).Single();
        Assert.Equal("api/Dashboard", route.Template); // BranchRouteConvention → api/branch/Dashboard
        foreach (var m in new[] { "Get", "Erp" })
            Assert.Empty(t.GetMethod(m)!.GetParameters());
    }

    // ------------------------------------------------------------------ بخش ERP

    private sealed class FakeErp : IErpClient
    {
        private readonly Func<string, string> _get;
        public readonly List<string> Paths = new();
        public FakeErp(Func<string, string> get) { _get = get; }
        public Task<string> GetAsync(string path) { Paths.Add(path); return Task.FromResult(_get(path)); }
        public Task<string> PostAsync(string path, object body) => throw new InvalidOperationException("ERP write in test: " + path);
        public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("ERP write in test: " + path);
        public Task<string> PutAsync(string path) => throw new InvalidOperationException("ERP write in test: " + path);
        public Task<string> PostAsync(string path) => throw new InvalidOperationException("ERP write in test: " + path);
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public int Created;
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) { Created++; return _client; }
    }

    private static string Envelope(IEnumerable<object> items, int? total)
    {
        var result = new Dictionary<string, object> { ["items"] = items.ToList() };
        if (total.HasValue) result["totalItems"] = total.Value;
        return JsonSerializer.Serialize(new { succeeded = true, result });
    }

    private static object Inv(int id, decimal onHand) => new
    {
        productFeatureApplicabilityId = id, productTitle = "کالا " + id, unitId = 3, unitTitle = "کیلوگرم", onHandQty = onHand
    };

    /// <summary>ERP جعلی: موجودی انبار شعبه + حواله‌های ناتمام (۳ عدد).</summary>
    private static FakeErp StockErp() => new(path =>
    {
        if (path.StartsWith("inventory-items?"))
            return Envelope(new[] { Inv(1, 9), Inv(2, 0), Inv(3, 50), Inv(4, 2), Inv(5, 1), Inv(6, 5), Inv(7, 3) }, 7);
        if (path.StartsWith("issuances?"))
        {
            Assert.Contains("incompleteTransfer=true", path);
            return Envelope(new object[] { new { id = 91, destinationFacilityId = 11 }, new { id = 92, destinationFacilityId = 11 }, new { id = 93, destinationFacilityId = 11 } }, 3);
        }
        throw new InvalidOperationException("unexpected ERP GET " + path);
    });

    private BranchDashboardErpService ErpService(BranchDbContext db, IErpClientFactory factory, IMemoryCache cache)
        => new(db, factory, new TransferService(factory, NullLogger<TransferService>.Instance), cache, NullLogger<BranchDashboardErpService>.Instance);

    private void SeedSafety()
    {
        using var db = NewDb();
        db.SafetyStockItems.AddRange(
            new SafetyStockItem { FacilityId = 11, ItemId = 1, ItemName = "کالا ۱", MinimumQty = 10, IsActive = true },   // ۰٫۹
            new SafetyStockItem { FacilityId = 11, ItemId = 2, ItemName = "کالا ۲", MinimumQty = 4, IsActive = true },    // ۰ (کمبود ۴)
            new SafetyStockItem { FacilityId = 11, ItemId = 3, ItemName = "کالا ۳", MinimumQty = 10, IsActive = true },   // ۵ (بالای Safety)
            new SafetyStockItem { FacilityId = 11, ItemId = 4, ItemName = "کالا ۴", MinimumQty = 8, IsActive = true },    // ۰٫۲۵
            new SafetyStockItem { FacilityId = 11, ItemId = 5, ItemName = "کالا ۵", MinimumQty = 4, IsActive = true },    // ۰٫۲۵ (کمبود کمتر)
            new SafetyStockItem { FacilityId = 11, ItemId = 6, ItemName = "کالا ۶", MinimumQty = 5, IsActive = true },    // ۱ (برابر، کسری نیست)
            new SafetyStockItem { FacilityId = 11, ItemId = 8, ItemName = "کالا ۸ (نه در ERP)", MinimumQty = 6, IsActive = true }, // ۰ (کمبود ۶)
            new SafetyStockItem { FacilityId = 11, ItemId = 7, ItemName = "کالا ۷", MinimumQty = 100, IsActive = false },
            new SafetyStockItem { FacilityId = 44, ItemId = 1, ItemName = "شعبه‌ی دیگر", MinimumQty = 1000, IsActive = true });
        db.SaveChanges();
    }

    [Fact]
    public async Task Erp_NoCredentials_OrNoFacility_IsGraceful_WithoutErpCall()
    {
        SeedSafety();
        var factory = new Factory(StockErp());
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var svc = ErpService(db, factory, cache);

        var noCreds = await svc.GetAsync(Clerk(11, creds: false));
        Assert.Equal("no_erp_credentials", noCreds.Code);
        Assert.False(string.IsNullOrWhiteSpace(noCreds.Reason));
        Assert.Null(noCreds.UnderSafetyCount);
        Assert.Null(noCreds.PendingTransfers);

        var admin = await svc.GetAsync(Admin(true));
        Assert.Equal("no_facility", admin.Code);
        Assert.Equal(0, factory.Created);
    }

    [Fact]
    public async Task Erp_NearStockout_OrderedByRatio_AndUnderSafetyCount()
    {
        SeedSafety();
        var erp = StockErp();
        var factory = new Factory(erp);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var dto = await ErpService(db, factory, cache).GetAsync(Clerk(11));

        Assert.Null(dto.Code);
        Assert.Equal(7, dto.SafetyCount);
        Assert.Equal(5, dto.UnderSafetyCount);                // ۱، ۲، ۴، ۵، ۸ → کمبود؛ ۶ برابر است، ۳ بالاتر
        Assert.Equal(new[] { 8, 2, 4, 5, 1 }, dto.NearStockout.Select(r => r.ItemId));
        Assert.False(dto.NearStockout[0].InErp);
        Assert.Equal(0m, dto.NearStockout[0].OnHandQty);
        Assert.Equal(0.25m, dto.NearStockout[2].Ratio);
        Assert.Equal("کیلوگرم", dto.NearStockout[1].UnitTitle);
        Assert.Equal(3, dto.PendingTransfers);
        Assert.Null(dto.StockReason);
        Assert.Null(dto.TransfersReason);
        // فهرست حواله‌ها بدون GET جزئیات هر حواله؛ هیچ نوشتنی
        Assert.DoesNotContain(erp.Paths, p => p.StartsWith("issuances/"));
    }

    [Fact]
    public async Task Erp_UnderSafetyCount_CountsShortages()
    {
        // نسخه‌ی صریح قاعده: کمبود = Safety − موجودی > 0 (۱:۹<۱۰، ۲:۰<۴، ۴:۲<۸، ۵:۱<۴، ۸: نه در ERP = ۰ < ۶)
        SeedSafety();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var dto = await ErpService(db, new Factory(StockErp()), cache).GetAsync(Clerk(11));
        Assert.Equal(5, dto.UnderSafetyCount);
    }

    [Fact]
    public async Task Erp_IsCachedPerFacility()
    {
        SeedSafety();
        var erp = StockErp();
        var factory = new Factory(erp);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var svc = ErpService(db, factory, cache);

        var first = await svc.GetAsync(Clerk(11));
        var calls = erp.Paths.Count;
        Assert.False(first.Cached);

        var second = await svc.GetAsync(Clerk(11));
        Assert.True(second.Cached);
        Assert.Equal(calls, erp.Paths.Count);                 // بدون تماس دوباره با ERP
        Assert.Equal(first.UnderSafetyCount, second.UnderSafetyCount);
        Assert.Equal(first.AsOfUtc, second.AsOfUtc);
        Assert.False(first.Cached);                           // نسخه‌ی کش‌شده دست نخورده

        // شعبه‌ی دیگر کلید جدا دارد
        var other = await svc.GetAsync(Clerk(44));
        Assert.False(other.Cached);
        Assert.True(erp.Paths.Count > calls);
        Assert.True(cache.TryGetValue(BranchDashboardErpService.CacheKey(11), out _));
        Assert.True(cache.TryGetValue(BranchDashboardErpService.CacheKey(44), out _));
    }

    [Fact]
    public async Task Erp_Down_ReturnsReasons_NeverThrows_AndHidesAddress()
    {
        SeedSafety();
        var erp = new FakeErp(_ => throw new HttpRequestException("No connection could be made 10.0.0.5:443"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var dto = await ErpService(db, new Factory(erp), cache).GetAsync(Clerk(11));

        Assert.Null(dto.Code);
        Assert.Null(dto.UnderSafetyCount);
        Assert.Null(dto.PendingTransfers);
        Assert.Empty(dto.NearStockout);
        Assert.StartsWith(MrpPreconditions.ErpUnavailablePrefix, dto.StockReason);
        Assert.DoesNotContain("10.0.0.5", dto.StockReason);
        Assert.False(string.IsNullOrWhiteSpace(dto.TransfersReason));
    }

    [Fact]
    public async Task Erp_NoSafetyDefined_SkipsInventoryRead()
    {
        var erp = StockErp();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var dto = await ErpService(db, new Factory(erp), cache).GetAsync(Clerk(11));
        Assert.Equal(0, dto.SafetyCount);
        Assert.Equal(0, dto.UnderSafetyCount);
        Assert.Empty(dto.NearStockout);
        Assert.DoesNotContain(erp.Paths, p => p.StartsWith("inventory-items"));
        Assert.Equal(3, dto.PendingTransfers);
    }

    /// <summary>کش ضبط‌کننده: مدت اعتبار هر Set را نگه می‌دارد (برای بررسی کش موفق ۵ دقیقه در برابر کش خطا ۱ دقیقه).</summary>
    private sealed class RecordingCache : IMemoryCache
    {
        private readonly MemoryCache _inner = new(new MemoryCacheOptions());
        public readonly List<ICacheEntry> Entries = new();
        public ICacheEntry CreateEntry(object key) { var e = _inner.CreateEntry(key); Entries.Add(e); return e; }
        public void Remove(object key) => _inner.Remove(key);
        public bool TryGetValue(object key, out object? value) => _inner.TryGetValue(key, out value);
        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public async Task Erp_TransfersRefused_ShowsReason_NotZero_WithFailureTtl()
    {
        SeedSafety();
        // موجودی سالم؛ فقط فهرست حواله‌ها را ERP رد می‌کند (succeeded=false)
        var erp = new FakeErp(path =>
        {
            if (path.StartsWith("inventory-items?"))
                return Envelope(new[] { Inv(1, 9), Inv(2, 0) }, 2);
            if (path.StartsWith("issuances?"))
                return "{\"succeeded\":false,\"error\":{\"message\":\"دسترسی به حواله‌ها ندارید\"}}";
            throw new InvalidOperationException("unexpected ERP GET " + path);
        });
        using var cache = new RecordingCache();
        using var db = NewDb();
        var dto = await ErpService(db, new Factory(erp), cache).GetAsync(Clerk(11));

        Assert.Null(dto.PendingTransfers);                    // «—»، نه ۰
        Assert.StartsWith("حواله‌ها از ERP خوانده نشد: ", dto.TransfersReason);
        Assert.Contains("دسترسی به حواله‌ها ندارید", dto.TransfersReason);
        Assert.Null(dto.StockReason);
        Assert.NotNull(dto.UnderSafetyCount);
        Assert.Equal(BranchDashboardErpService.FailureCacheTtl, Assert.Single(cache.Entries).AbsoluteExpirationRelativeToNow);
    }

    [Fact]
    public async Task Erp_TransfersOk_CountsAndUsesSuccessTtl()
    {
        SeedSafety();
        using var cache = new RecordingCache();
        using var db = NewDb();
        var dto = await ErpService(db, new Factory(StockErp()), cache).GetAsync(Clerk(11));

        Assert.Equal(3, dto.PendingTransfers);
        Assert.Null(dto.TransfersReason);
        Assert.Equal(BranchDashboardErpService.CacheTtl, Assert.Single(cache.Entries).AbsoluteExpirationRelativeToNow);
    }

    /// <summary>سرویس حواله‌ی جعلی که فقط شمارش را با استثنای داده‌شده می‌شکند (بقیه نباید صدا زده شوند).</summary>
    private sealed class ThrowingTransferService : ITransferService
    {
        private readonly Exception _ex;
        public ThrowingTransferService(Exception ex) { _ex = ex; }
        public Task<int> CountIncomingPendingTransfersAsync(CurrentUserInfo user) => throw _ex;
        public Task<List<IncomingTransferDto>> GetIncomingPendingTransfersAsync(CurrentUserInfo user) => throw new NotSupportedException();
        public Task<ReceiveTransferResultDto> ReceiveTransferAsync(CurrentUserInfo user, int issuanceId, ReceiveTransferRequest request) => throw new NotSupportedException();
        public Task<List<ConfirmedReceiptDto>> GetConfirmedReceiptsAsync(CurrentUserInfo user) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Erp_NonErpErrorFromStockReader_Propagates_AndNothingCached()
    {
        // باگ/خطای غیر ERP نباید «ERP در دسترس نیست» شود و ۱ دقیقه کش شود؛ به هندلر سراسری می‌رسد
        SeedSafety();
        var erp = new FakeErp(path => path.StartsWith("inventory-items?")
            ? throw new InvalidOperationException("bug in stock reader")
            : Envelope(new object[] { new { id = 91 } }, 1));
        using var cache = new RecordingCache();
        using var db = NewDb();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ErpService(db, new Factory(erp), cache).GetAsync(Clerk(11)));
        Assert.Equal("bug in stock reader", ex.Message);
        Assert.Empty(cache.Entries);
    }

    [Fact]
    public async Task Erp_NonErpErrorFromTransferService_Propagates_AndNothingCached()
    {
        SeedSafety();
        var factory = new Factory(StockErp());
        using var cache = new RecordingCache();
        using var db = NewDb();
        var svc = new BranchDashboardErpService(db, factory, new ThrowingTransferService(new InvalidOperationException("db down")),
            cache, NullLogger<BranchDashboardErpService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GetAsync(Clerk(11)));
        Assert.Empty(cache.Entries);
    }

    [Fact]
    public async Task Erp_CallerCancellation_Propagates_AndNothingCached()
    {
        SeedSafety();
        using var cache = new RecordingCache();
        using var db = NewDb();
        var svc = new BranchDashboardErpService(db, new Factory(StockErp()), new ThrowingTransferService(new OperationCanceledException()),
            cache, NullLogger<BranchDashboardErpService>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() => svc.GetAsync(Clerk(11)));
        Assert.Empty(cache.Entries);
    }

    [Theory]
    [InlineData("incomplete")]
    [InlineData("refused")]
    [InlineData("timeout")]
    public async Task Erp_TransferReadFailures_ShowReason_WithFailureTtl(string kind)
    {
        // فهرست ناقص، رد ERP و تایم‌اوت HttpClient همچنان خطای ERP حساب می‌شوند: «—» با دلیل و کش ۱ دقیقه
        SeedSafety();
        Exception ex = kind switch
        {
            "incomplete" => new ErpIncompleteListException("فهرست ناقص"),
            "refused" => new ErpRequestFailedException("دسترسی ندارید"),
            _ => new TaskCanceledException("timeout")
        };
        using var cache = new RecordingCache();
        using var db = NewDb();
        var svc = new BranchDashboardErpService(db, new Factory(StockErp()), new ThrowingTransferService(ex),
            cache, NullLogger<BranchDashboardErpService>.Instance);

        var dto = await svc.GetAsync(Clerk(11));
        Assert.Null(dto.PendingTransfers);
        Assert.StartsWith("حواله‌ها از ERP خوانده نشد: ", dto.TransfersReason);
        Assert.NotNull(dto.UnderSafetyCount);
        Assert.Equal(BranchDashboardErpService.FailureCacheTtl, Assert.Single(cache.Entries).AbsoluteExpirationRelativeToNow);
    }
}
