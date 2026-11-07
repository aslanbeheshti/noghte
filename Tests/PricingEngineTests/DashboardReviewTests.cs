using Microsoft.Extensions.Caching.Memory;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>داشبورد — اصلاحات بازبینی: رتبه‌بندی، هشدارها، بازه‌ی ماه قبل، نقش‌ها، خلاصه‌ی حواله‌ها و وضعیت ERP.</summary>
public partial class DashboardTests
{
    [Fact]
    public async Task Viewer_RanksTrendsByPriceOnly_NeverByInvoices()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var p = (await Service(db).GetAsync(Roles.Viewer)).Prices!;

        Assert.Equal("price", p.TrendBasis);
        // غیر ماده‌ی اولیه به ترتیب میانگین متحرک آخرین snapshot: ۳۱۰ (2000)، ۳۳۰ (1100)، ۳۰۰ (1000)
        Assert.Equal(new[] { 310, 330, 300 }, p.Trends.Select(t => t.PfaId).ToArray());
    }

    [Fact]
    public async Task NoInvoices_FallsBackToPriceRanking_Descending()
    {
        Snapshot(new DateOnly(2026, 10, 4), 1100m, 2000m);
        using var db = new AppDbContext(_options);
        var p = (await Service(db).GetAsync(Roles.Admin)).Prices!;

        Assert.Equal("price", p.TrendBasis);
        Assert.Equal(new[] { 310, 330, 300 }, p.Trends.Select(t => t.PfaId).ToArray());
        Assert.All(p.Trends, t => Assert.Null(t.ChangePct)); // یک روز = بدون مقایسه
    }

    [Fact]
    public async Task ChangePct_UsesSameBasis_FirstNonNullPoint()
    {
        SeedBranches();
        Snapshot(new DateOnly(2026, 10, 1), 1000m, 2000m);
        Snapshot(new DateOnly(2026, 10, 4), 1100m, 2000m);
        using (var db0 = new AppDbContext(_options))
        {
            // روز اول میانگین ۳۰۰ ندارد → اولین نقطه‌ی مبنای avg همان روز آخر است (مقایسه‌ای نیست)
            var firstId = db0.PriceSnapshots.Single(s => s.PriceDate == new DateOnly(2026, 10, 1)).Id;
            var first = db0.PriceSnapshotItems.Single(i => i.PfaId == 300 && i.PriceSnapshotId == firstId);
            first.AvgPrice = null;
            db0.SaveChanges();
        }
        using var db = new AppDbContext(_options);
        var t = (await Service(db).GetAsync(Roles.Finance)).Prices!.Trends.Single(x => x.PfaId == 300);
        Assert.Equal("avg", t.Basis);
        Assert.Equal(1000m, t.Latest);
        Assert.Null(t.ChangePct); // نه مقایسه‌ی avg با last
    }

    [Fact]
    public async Task WarningTotals_AreTrueCounts_DriftAndPriceBothEmitted_BlankIgnored()
    {
        SeedAll();
        Invoice(_b1, new DateOnly(2026, 10, 5), 10m, drift: "حذف شده", priceWarning: "قیمت روز قبل‌تر");
        Invoice(_b1, new DateOnly(2026, 10, 5), 10m, drift: "   ", priceWarning: "");
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Admin);

        Assert.Equal(1, d.WarningTotals.Incomplete);
        Assert.Equal(2, d.WarningTotals.Drift);
        Assert.Equal(2, d.WarningTotals.Price);
        Assert.Equal(5, d.WarningTotals.Total);
        var both = d.Warnings.Where(w => w.InvoiceId != null).GroupBy(w => w.InvoiceId).Single(g => g.Count() == 2);
        Assert.Equal(new[] { "drift", "price" }, both.Select(w => w.Kind).OrderBy(k => k).ToArray());
        Assert.DoesNotContain(d.Warnings, w => w.Text.Contains("()"));
    }

    [Fact]
    public void MergeWarnings_CapsAtMax_ReservesSlotsPerKind_NewestFirst()
    {
        var inc = Enumerable.Range(1, 12).Select(i => new DashboardWarning { Kind = "incomplete", Date = "2026-10-04", Ref = "I" + i }).ToList();
        var drift = new List<DashboardWarning> { new() { Kind = "drift", Date = "2026-09-25" }, new() { Kind = "drift", Date = "2026-09-30" } };
        var price = new List<DashboardWarning> { new() { Kind = "price", Date = "2026-09-20" } };

        var m = DashboardService.MergeWarnings(new[] { inc, drift, price }, 8);

        Assert.Equal(8, m.Count);
        Assert.Equal(2, m.Count(w => w.Kind == "drift"));
        Assert.Single(m, w => w.Kind == "price");
        Assert.Equal(5, m.Count(w => w.Kind == "incomplete"));
        Assert.Equal(m.Select(w => w.Date).OrderByDescending(x => x, StringComparer.Ordinal), m.Select(w => w.Date));
        Assert.Empty(DashboardService.MergeWarnings(new[] { new List<DashboardWarning>() }, 8));
    }

    [Fact]
    public void PrevMonthToDate_FirstDay_And_ClampsToShorterPreviousMonth()
    {
        // ۱ مهر ۱۴۰۵ → فقط ۱ شهریور
        var (s1, e1) = DashboardService.PrevMonthToDate(new DateOnly(2026, 9, 23));
        Assert.Equal(new DateOnly(2026, 8, 23), s1);
        Assert.Equal(s1, e1);

        // ۳۱ فروردین ۱۴۰۵ → اسفند ۱۴۰۴ کوتاه‌تر است: تا آخرین روز اسفند
        var pc = new System.Globalization.PersianCalendar();
        var farv31 = DateOnly.FromDateTime(pc.ToDateTime(1405, 1, 31, 0, 0, 0, 0));
        var esfStart = DateOnly.FromDateTime(pc.ToDateTime(1404, 12, 1, 0, 0, 0, 0));
        var esfEnd = esfStart.AddDays(pc.GetDaysInMonth(1404, 12) - 1);
        var (s2, e2) = DashboardService.PrevMonthToDate(farv31);
        Assert.Equal(esfStart, s2);
        Assert.Equal(esfEnd, e2);
        Assert.True(pc.GetDaysInMonth(1404, 12) < 31);

        // ۳۰ مهر → ۳۰ شهریور (شهریور ۳۱ روزه است؛ محدود نمی‌شود)
        var mehr30 = DateOnly.FromDateTime(pc.ToDateTime(1405, 7, 30, 0, 0, 0, 0));
        Assert.Equal(DateOnly.FromDateTime(pc.ToDateTime(1405, 6, 30, 0, 0, 0, 0)), DashboardService.PrevMonthToDate(mehr30).End);
    }

    [Fact]
    public async Task MonthToDate_ExcludesFutureSends()
    {
        SeedAll();
        Invoice(_b2, new DateOnly(2026, 10, 10), 99000m); // ارسال آینده در همین ماه
        using var db = new AppDbContext(_options);
        var inv = (await Service(db).GetAsync(Roles.Admin)).Invoices!;
        Assert.Equal(5, inv.MonthCount);
        Assert.Equal(107000m, inv.MonthTotal);
        Assert.Equal(4, inv.MonthToDateCount);
        Assert.Equal(8000m, inv.MonthToDateTotal);
    }

    [Theory]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Warehouse, 200, 200)]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(null, 401, 401)]
    public async Task DashboardController_Roles(string? role, int get, int transfers)
    {
        Assert.Equal(get, await PlatformMatrixTests.StatusFor(typeof(DashboardController), "Get", role));
        Assert.Equal(transfers, await PlatformMatrixTests.StatusFor(typeof(DashboardController), "TransfersSummary", role));
    }

    [Theory]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Warehouse, 200, 403)]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(null, 401, 401)]
    public async Task ErpController_Roles(string? role, int status, int warmup)
    {
        Assert.Equal(status, await PlatformMatrixTests.StatusFor(typeof(ErpController), "Status", role));
        Assert.Equal(warmup, await PlatformMatrixTests.StatusFor(typeof(ErpController), "Warmup", role));
    }

    [Fact]
    public async Task TransfersSummary_CachesSuccess_ButNotFailure()
    {
        var fake = new CountingTransfers();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = new AppDbContext(_options);
        var svc = new DashboardService(db, fake, new DashSettings(configured: true), cache, new FixedClock(Today));

        var a = await svc.TransfersSummaryAsync();
        var b = await svc.TransfersSummaryAsync();
        Assert.True(a.Available);
        Assert.Equal(3, a.Pending);
        Assert.Equal(2, a.Blocked);
        Assert.Equal("2026-09-23", a.From);
        Assert.Equal("2026-10-22", a.To);
        Assert.Same(a, b);
        Assert.Equal(1, fake.Calls);

        var failing = new CountingTransfers { Fail = true };
        using var cache2 = new MemoryCache(new MemoryCacheOptions());
        var svc2 = new DashboardService(db, failing, new DashSettings(configured: true), cache2, new FixedClock(Today));
        var f1 = await svc2.TransfersSummaryAsync();
        await svc2.TransfersSummaryAsync();
        Assert.False(f1.Available);
        Assert.False(string.IsNullOrWhiteSpace(f1.Message));
        Assert.Equal(2, failing.Calls);
    }

    [Fact]
    public async Task ErpStatus_NotConfigured()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var factory = new DashFactory();
        var s = await new ErpStatusService(new DashSettings(configured: false), factory, cache, new FixedClock(Today)).GetAsync();
        Assert.False(s.Configured);
        Assert.False(s.Connected);
        Assert.Equal(ErpStatusService.NotConfiguredMessage, s.Message);
        Assert.Equal(0, factory.Created);
    }

    [Fact]
    public async Task ErpStatus_Success_IsCached()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var factory = new DashFactory();
        var svc = new ErpStatusService(new DashSettings(configured: true), factory, cache, new FixedClock(Today));
        var a = await svc.GetAsync();
        var b = await svc.GetAsync();
        Assert.True(a.Configured);
        Assert.True(a.Connected);
        Assert.Equal("انبار مرکزی", a.ReferenceFacilityTitle);
        Assert.Same(a, b);
        Assert.Equal(1, factory.Created);
    }

    [Fact]
    public async Task ErpStatus_Failure_MapsToPersianMessage_AndIsCachedBriefly()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var factory = new DashFactory { Fail = true };
        var svc = new ErpStatusService(new DashSettings(configured: true), factory, cache, new FixedClock(Today));
        var a = await svc.GetAsync();
        await svc.GetAsync();
        Assert.True(a.Configured);
        Assert.False(a.Connected);
        Assert.False(string.IsNullOrWhiteSpace(a.Message));
        Assert.NotEqual(ErpStatusService.ConnectedMessage, a.Message);
        Assert.Equal(1, factory.Created);
    }

    [Fact]
    public void ErpWarmup_ThrottledToOncePerWindow()
    {
        ErpStatusService.ResetWarmupForTests();
        var runs = 0;
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ErpStatusService(new DashSettings(configured: true), new DashFactory(), cache, new FixedClock(Today),
            _ => { Interlocked.Increment(ref runs); return Task.CompletedTask; });
        Assert.True(svc.TryStartPurchaseWarmup());
        SpinWait.SpinUntil(() => Volatile.Read(ref runs) == 1, 2000);
        Assert.False(svc.TryStartPurchaseWarmup());
        Assert.Equal(1, Volatile.Read(ref runs));
        Assert.False(new ErpStatusService(new DashSettings(configured: true), new DashFactory(), cache).TryStartPurchaseWarmup()); // بدون اجراکننده
        ErpStatusService.ResetWarmupForTests();
    }

    // ---------- fakes ----------

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;
        /// <summary>۱۱:۳۰ تهران همان روز</summary>
        public FixedClock(DateOnly tehranDay) => _now = new DateTimeOffset(tehranDay.ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class CountingTransfers : ITransferInvoiceService
    {
        public int Calls;
        public bool Fail;
        public Task<TransferListResult> ListAsync(DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default)
        {
            Calls++;
            if (Fail) throw new ErpException("ERP در دسترس نیست", 503, "");
            return Task.FromResult(new TransferListResult { Pending = 3, Blocked = 2, Issued = 9 });
        }
        public Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy,
            IReadOnlyDictionary<int, TransferMarkup>? markups, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransferIssueResult> IssueRangeAsync(DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransferIssueResult> RunNightlyAsync(DateOnly today, DateOnly autoIssueFrom, string method, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class DashSettings : ISettingsService
    {
        private readonly bool _configured;
        public DashSettings(bool configured) => _configured = configured;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default)
            => Task.FromResult(new PricingSettings { ReferenceFacilityTitle = "انبار مرکزی", TransferInvoiceMethod = InvoiceMethods.Avg });
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => _configured ? new() { BaseUrl = "http://erp", Username = "u", Password = "p" } : null;
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    private sealed class DashFactory : IErpClientFactory
    {
        public int Created;
        public bool Fail;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection)
        {
            Created++;
            if (Fail) throw new ErpException("نام کاربری یا رمز ERP نادرست است", 401, "");
            return new FakeErpReader().WithDefaultPeriod();
        }
    }
}
