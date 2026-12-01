using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>داشبورد: جمع‌های فقط‌خواندنی از دیتابیس اپ + فیلتر نقش (Viewer بدون فاکتور، Warehouse بدون قیمت).</summary>
public partial class DashboardTests : IDisposable
{
    // ۱۴۰۵/۰۷/۱۳ — ماه مهر ۱۴۰۵ = 2026-09-23 .. 2026-10-22؛ شهریور = 2026-08-23 .. 2026-09-22
    private static readonly DateOnly Today = new(2026, 10, 5);

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private int _b1, _b2, _seq;

    public DashboardTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private static DashboardService Service(AppDbContext db, DateOnly? today = null) => new(db, clock: new FixedClock(today ?? Today));

    private void SeedBranches()
    {
        using var db = new AppDbContext(_options);
        var a = new Branch { Title = "شعبه تجریش", IsActive = true };
        var b = new Branch { Title = "شعبه ونک", IsActive = true };
        db.Branches.AddRange(a, b);
        db.SaveChanges();
        _b1 = a.Id; _b2 = b.Id;
    }

    private void Snapshot(DateOnly date, decimal p300, decimal p310, bool incomplete330 = true)
    {
        using var db = new AppDbContext(_options);
        var r = new PricingRunResult
        {
            Date = date,
            Rows =
            {
                Row(300, ProductKinds.Final, "F-301", "چلو مرغ", p300, p300 - 100m),
                Row(310, ProductKinds.Final, "F-302", "چلو قیمه", p310, p310),
                Row(320, ProductKinds.Raw, "R-101", "برنج", 333m, 350m),
                Row(330, ProductKinds.Semi, "S-201", "پیاز داغ", 1200m, 1100m, incomplete330)
            }
        };
        new SnapshotService(db).SaveAsync(r, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    private static PricedRow Row(int pfa, string kind, string code, string title, decimal? last, decimal? avg, bool incompleteLast = false) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = "پرس",
        LastPrice = last, AvgPrice = avg, IncompleteLast = incompleteLast, Detail = new CostNode()
    };

    private void Invoice(int branchId, DateOnly send, decimal total, string status = InvoiceStatuses.Active, int pfa = 300, string? drift = null, string? priceWarning = null)
    {
        using var db = new AppDbContext(_options);
        var n = ++_seq;
        db.Invoices.Add(new Invoice
        {
            Number = "050713-" + n.ToString("000"), IssueDate = send, SendDate = send, BranchId = branchId,
            BranchTitle = branchId == _b1 ? "شعبه تجریش" : "شعبه ونک", PriceSnapshotId = 1, PriceDate = send, Total = total, Status = status,
            CreatedBy = "wh", ErpStatusDrift = drift, PriceWarning = priceWarning,
            Lines = { new InvoiceLine { RowNo = 1, PfaId = pfa, Code = "C" + pfa, Title = "#" + pfa, Kind = "final", Unit = "پرس", Qty = 1, UnitPrice = total, LineTotal = total } }
        });
        db.SaveChanges();
    }

    private void SeedAll()
    {
        SeedBranches();
        Snapshot(new DateOnly(2026, 10, 1), 1000m, 2000m);
        Snapshot(new DateOnly(2026, 10, 4), 1100m, 2000m);
        Invoice(_b1, new DateOnly(2026, 9, 23), 1000m);                       // اول مهر
        Invoice(_b1, new DateOnly(2026, 10, 4), 4000m, pfa: 310);
        Invoice(_b2, new DateOnly(2026, 10, 4), 2500m);
        Invoice(_b2, new DateOnly(2026, 10, 5), 500m, drift: "رد شده");
        Invoice(_b1, new DateOnly(2026, 10, 3), 9999m, InvoiceStatuses.Cancelled); // باطل: شمرده نمی‌شود
        Invoice(_b2, new DateOnly(2026, 9, 22), 7000m);                       // شهریور
        Invoice(_b1, new DateOnly(2026, 8, 30), 300m, priceWarning: "قیمت روز قبل‌تر");  // شهریور، تا هم‌روزِ ماه قبل
    }

    [Fact]
    public void JalaliMonth_Mehr1405()
    {
        var (s, e) = DashboardService.JalaliMonth(Today);
        Assert.Equal(new DateOnly(2026, 9, 23), s);
        Assert.Equal(new DateOnly(2026, 10, 22), e);
    }

    [Fact]
    public async Task Admin_GetsMonthTotals_Series_BranchSplit_AndRecent()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Admin);

        Assert.Equal("2026-10-05", d.Today);
        Assert.Equal("2026-09-23", d.MonthStart);
        var inv = Assert.IsType<DashboardInvoices>(d.Invoices);
        Assert.Equal(4, inv.MonthCount);
        Assert.Equal(8000m, inv.MonthTotal);
        Assert.Equal(1, inv.CancelledMonthCount);
        Assert.Equal(1, inv.TodayCount);
        // هم‌بازه‌ی ماه قبل: ۱ تا ۱۳ شهریور (2026-08-23 .. 2026-09-04)
        Assert.Equal(1, inv.PrevMonthToDateCount);
        Assert.Equal(300m, inv.PrevMonthToDateTotal);

        // سری ماه: ۲۳ سپتامبر تا امروز = ۱۳ روز، جمع روزانه
        Assert.Equal(13, inv.Month.Count);
        Assert.Equal("2026-09-23", inv.Month[0].Date);
        Assert.Equal(1000m, inv.Month[0].Total);
        Assert.Equal(6500m, inv.Month.Single(p => p.Date == "2026-10-04").Total);
        Assert.Equal(2, inv.Month.Single(p => p.Date == "2026-10-04").Count);
        Assert.Equal(0m, inv.Month.Single(p => p.Date == "2026-10-03").Total); // باطل‌شده
        Assert.Equal(inv.MonthTotal, inv.Month.Sum(p => p.Total));
        // سری هفته: ۷ روز منتهی به امروز
        Assert.Equal(7, inv.Week.Count);
        Assert.Equal("2026-09-29", inv.Week[0].Date);
        Assert.Equal("2026-10-05", inv.Week[^1].Date);
        Assert.Equal(7000m, inv.Week.Sum(p => p.Total));

        // دونات: جمع هر شعبه در این ماه، نزولی
        Assert.Equal(2, inv.ByBranch.Count);
        Assert.Equal("شعبه تجریش", inv.ByBranch[0].Title);
        Assert.Equal(5000m, inv.ByBranch[0].Total);
        Assert.Equal(3000m, inv.ByBranch[1].Total);

        Assert.Equal(6, inv.Recent.Count);
        Assert.True(inv.Recent.Select(r => r.Id).SequenceEqual(inv.Recent.Select(r => r.Id).OrderByDescending(x => x)));

        var p = Assert.IsType<DashboardPrices>(d.Prices);
        Assert.Equal(2, p.SnapshotCount);
        Assert.Equal("2026-10-04", p.LatestDate);
        Assert.Equal(4, p.ItemCount);
        Assert.Equal(1, p.IncompleteCount);
        Assert.Equal(4, p.PrevItemCount);

        Assert.Contains(d.Warnings, w => w.Kind == "incomplete" && w.Ref == "S-201");
        Assert.Contains(d.Warnings, w => w.Kind == "drift");
        Assert.Contains(d.Warnings, w => w.Kind == "price");
        Assert.DoesNotContain(d.Warnings, w => w.Text.Contains("9999"));
    }

    [Fact]
    public async Task Trends_RankByInvoiceValue_WithSnapshotPoints()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var p = (await Service(db).GetAsync(Roles.Finance)).Prices!;

        Assert.Equal("invoices", p.TrendBasis);
        // ۳۰۰: 1000+2500+500+300+7000 = 11300 ؛ ۳۱۰: 4000 → ۳۰۰ اول
        Assert.Equal(300, p.Trends[0].PfaId);
        Assert.Equal(310, p.Trends[1].PfaId);
        var t = p.Trends[0];
        Assert.Equal(2, t.Points.Count);
        Assert.Equal("2026-10-01", t.Points[0].Date);
        Assert.Equal(1000m, t.Latest);            // avg = last - 100 = 1000
        Assert.Equal(11.1m, t.ChangePct);         // 900 → 1000
        Assert.All(p.Trends, x => Assert.NotEqual(320, x.PfaId)); // اقلام فاکتور شده به‌اضافه‌ی تکمیل با غیر ماده‌ی اولیه
    }

    [Fact]
    public async Task Viewer_GetsNoInvoiceData()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Viewer);

        Assert.Null(d.Invoices);
        Assert.NotNull(d.Prices);
        Assert.All(d.Warnings, w => Assert.Equal("incomplete", w.Kind));
        Assert.All(d.Warnings, w => Assert.Null(w.InvoiceId));
    }

    [Fact]
    public async Task Warehouse_GetsNoPriceData()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Warehouse);

        Assert.Null(d.Prices);
        Assert.NotNull(d.Invoices);
        Assert.DoesNotContain(d.Warnings, w => w.Kind == "incomplete");
    }

    [Fact]
    public async Task EmptyDb_ReturnsZeroesAndEmptyLists()
    {
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Admin);

        Assert.Equal(0, d.Prices!.SnapshotCount);
        Assert.Null(d.Prices.LatestDate);
        Assert.Empty(d.Prices.Trends);
        Assert.Equal(0, d.Invoices!.MonthCount);
        Assert.Equal(0m, d.Invoices.MonthTotal);
        Assert.Equal(13, d.Invoices.Month.Count);
        Assert.All(d.Invoices.Month, x => Assert.Equal(0m, x.Total));
        Assert.Empty(d.Invoices.ByBranch);
        Assert.Empty(d.Invoices.Recent);
        Assert.Empty(d.Warnings);
    }

    // ------------------------------------------------------------------ «اقلام با قیمت ناقص» بر اساس روش فاکتور

    /// <summary>snapshot با یک ردیف فقط-آخرین‌قیمت‌ناقص (S-LAST، مثل ۲۰۱۱۰۰۲) و یک ردیف میانگین‌ناقص (S-AVG).</summary>
    private void MethodSnapshot()
    {
        using var db = new AppDbContext(_options);
        var r = new PricingRunResult
        {
            Date = new DateOnly(2026, 10, 4),
            Rows =
            {
                Row(500, ProductKinds.Semi, "S-LAST", "ادویه برگر ساختنی", 900m, 800m, incompleteLast: true),
                new PricedRow
                {
                    PfaId = 510, ProductId = 51, Code = "S-AVG", Title = "سس", Kind = ProductKinds.Semi, Unit = "کیلوگرم",
                    LastPrice = 500m, AvgPrice = 300m, IncompleteAvg = true, Detail = new CostNode()
                },
                Row(520, ProductKinds.Raw, "R-1", "برنج", 100m, 100m)
            }
        };
        new SnapshotService(db).SaveAsync(r, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData(InvoiceMethods.Avg, "S-AVG", "میانگین متحرک")]
    [InlineData(InvoiceMethods.Last, "S-LAST", "آخرین قیمت خرید")]
    public async Task IncompleteCount_FollowsInvoiceMethod(string method, string expectedRef, string label)
    {
        MethodSnapshot();
        using var db = new AppDbContext(_options);
        var d = await new DashboardService(db, settings: new MethodSettings(method), clock: new FixedClock(Today)).GetAsync(Roles.Admin);

        var p = d.Prices!;
        Assert.Equal(1, p.IncompleteCount);
        Assert.Equal(1, d.WarningTotals.Incomplete);
        Assert.Equal(method, p.IncompleteMethod);
        Assert.Equal(label, p.IncompleteMethodLabel);
        var w = Assert.Single(d.Warnings, x => x.Kind == "incomplete");
        Assert.Equal(expectedRef, w.Ref);
        Assert.Contains(label, w.Text);
    }

    [Fact]
    public async Task IncompleteCount_InvalidMethod_FallsBackToAvg_NoSettings_CountsEither()
    {
        MethodSnapshot();
        using (var db = new AppDbContext(_options))
        {
            var p = (await new DashboardService(db, settings: new MethodSettings("??"), clock: new FixedClock(Today)).GetAsync(Roles.Admin)).Prices!;
            Assert.Equal(1, p.IncompleteCount);
            Assert.Equal(InvoiceMethods.Avg, p.IncompleteMethod);
        }
        using (var db = new AppDbContext(_options))
        {
            var p = (await Service(db).GetAsync(Roles.Admin)).Prices!;
            Assert.Equal(2, p.IncompleteCount); // بدون سرویس تنظیمات: هر دو پرچم، مثل قبل
            Assert.Null(p.IncompleteMethod);
        }
    }

    private sealed class MethodSettings : ISettingsService
    {
        private readonly string _method;
        public MethodSettings(string method) => _method = method;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default)
            => Task.FromResult(new PricingSettings { TransferInvoiceMethod = _method });
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => null;
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }
}
