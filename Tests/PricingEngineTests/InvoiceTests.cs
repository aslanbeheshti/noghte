using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>جدول I/O پلن فاز ۲ (فاکتور شعب): یک تست به ازای هر ردیف (چاپ دستی بررسی می‌شود).</summary>
public class InvoiceTests : IDisposable
{
    private static readonly DateOnly PriceDate = new(2026, 10, 3);
    private static readonly DateOnly SendDate = new(2026, 10, 4);
    private static readonly DateOnly IssueDate = new(2026, 10, 4); // ۱۴۰۵/۰۷/۱۲

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _branchId;

    public InvoiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
        var branch = new Branch { Title = "شعبه تجریش", ErpFacilityId = 11, IsActive = true };
        db.Branches.Add(branch);
        db.SaveChanges();
        _branchId = branch.Id;
        new SnapshotService(db).SaveAsync(Snapshot(PriceDate), new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    public void Dispose() => _connection.Dispose();

    // 300: نهایی، هر دو قیمت | 310: میانگین ندارد | 320: ماده اولیه | 330: آخرین قیمت ناقص
    private static PricingRunResult Snapshot(DateOnly date, decimal price300 = 1000m) => new()
    {
        Date = date,
        Rows =
        {
            Row(300, ProductKinds.Final, "F-301", "چلو مرغ", "پرس", price300, 900m),
            Row(310, ProductKinds.Final, "F-302", "چلو قیمه", "پرس", 2500m, null),
            Row(320, ProductKinds.Raw, "R-101", "برنج", "کیلوگرم", 333m, 350m),
            Row(330, ProductKinds.Semi, "S-201", "پیاز داغ", "کیلوگرم", 1200m, 1100m, incompleteLast: true)
        }
    };

    private static PricedRow Row(int pfa, string kind, string code, string title, string unit, decimal? last, decimal? avg, bool incompleteLast = false) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = unit,
        LastPrice = last, AvgPrice = avg, IncompleteLast = incompleteLast, Detail = new CostNode()
    };

    private static CentralStock StockOf(params (int PfaId, decimal Qty)[] items) => new()
    {
        FacilityId = 1,
        FacilityTitle = "انبار مرکزی",
        Items = items.ToDictionary(i => i.PfaId, i => new StockItem { PfaId = i.PfaId, Title = "#" + i.PfaId, ErpQty = i.Qty, Qty = i.Qty, ErpUnit = "واحد" })
    };

    private sealed class FixedStock : ICentralStockService
    {
        public CentralStock Stock { get; set; } = StockOf((300, 10m), (310, 4m), (320, 50m), (330, 3m));
        public Exception? Error { get; set; }
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default)
            => Error != null ? Task.FromException<CentralStock>(Error) : Task.FromResult(Stock);
    }

    private InvoiceService Service(AppDbContext db, ICentralStockService? stock = null)
        => new(db, stock ?? new FixedStock()) { Today = () => IssueDate };

    private CreateInvoiceRequest Request(string method = InvoiceMethods.Last, params (int PfaId, decimal? Qty)[] lines) => new()
    {
        BranchId = _branchId,
        SendDate = SendDate.ToString("yyyy-MM-dd"),
        PriceDate = PriceDate.ToString("yyyy-MM-dd"),
        Method = method,
        Note = "ارسال صبح",
        Lines = lines.Select(l => new CreateInvoiceLine { PfaId = l.PfaId, Qty = l.Qty }).ToList()
    };

    // Happy path
    [Fact]
    public async Task HappyPath_NumberFromJalaliIssueDate_PricesFromSnapshot_TotalIsSumOfRoundedLines()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);

        var inv = await svc.CreateAsync(Request(InvoiceMethods.Last, (300, 2m), (310, 1.5m), (320, 0.333m)), "anbar");

        Assert.Equal("050712-001", inv.Number);
        Assert.Equal(IssueDate, inv.IssueDate);
        Assert.Equal(SendDate, inv.SendDate);
        Assert.Equal(PriceDate, inv.PriceDate);
        Assert.Equal("شعبه تجریش", inv.BranchTitle);
        Assert.Equal(InvoiceStatuses.Active, inv.Status);

        db.ChangeTracker.Clear();
        var saved = await db.Invoices.Include(i => i.Lines).SingleAsync();
        var lines = saved.Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(new[] { 1000m, 2500m, 333m }, lines.Select(l => l.UnitPrice));
        Assert.Equal(new[] { 2000m, 3750m, 111m }, lines.Select(l => l.LineTotal)); // round(333 × 0.333 = 110.889)
        Assert.Equal(5861m, saved.Total);
        Assert.Equal(new[] { "F-301", "F-302", "R-101" }, lines.Select(l => l.Code));
        Assert.Equal(ProductKinds.Raw, lines[2].Kind);
        Assert.Equal("anbar", saved.CreatedBy);
    }

    [Fact]
    public async Task HappyPath_AvgMethod_UsesMovingAveragePrice()
    {
        using var db = new AppDbContext(_options);
        var inv = await Service(db).CreateAsync(Request(InvoiceMethods.Avg, (300, 3m)), "anbar");
        Assert.Equal(900m, Assert.Single(inv.Lines).UnitPrice);
        Assert.Equal(2700m, inv.Total);
    }

    // Second invoice same day
    [Fact]
    public async Task SecondInvoiceSameDay_GetsNextSequence()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);
        var a = await svc.CreateAsync(Request(lines: (300, 1m)), "anbar");
        var b = await svc.CreateAsync(Request(lines: (300, 1m)), "anbar");
        Assert.Equal("050712-001", a.Number);
        Assert.Equal("050712-002", b.Number);

        // روز بعد از ۰۰۱ شروع می‌شود
        svc.Today = () => IssueDate.AddDays(1);
        Assert.Equal("050713-001", (await svc.CreateAsync(Request(lines: (300, 1m)), "anbar")).Number);
    }

    // Concurrent saves
    [Fact]
    public async Task ConcurrentSave_UniqueIndexViolationRetries_TwoDistinctNumbers()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);
        var calls = 0;
        // ذخیره‌ی دیگری همان شماره را بین محاسبه‌ی شماره و درج ما می‌گیرد
        svc.BeforeInsertForTest = async number =>
        {
            if (calls++ > 0) return;
            await InsertCompetitorAsync(number);
        };

        var inv = await svc.CreateAsync(Request(lines: (300, 1m)), "anbar");

        Assert.Equal(2, calls);
        Assert.Equal("050712-002", inv.Number);
        using var check = new AppDbContext(_options);
        Assert.Equal(new[] { "050712-001", "050712-002" }, check.Invoices.OrderBy(i => i.Number).Select(i => i.Number).ToArray());
        Assert.Single(check.InvoiceLines.Where(l => l.InvoiceId == inv.Id));
    }

    [Fact]
    public async Task ConcurrentSave_GivesUpAfterThreeAttempts_With409()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);
        var calls = 0;
        svc.BeforeInsertForTest = async number => { calls++; await InsertCompetitorAsync(number); };

        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Request(lines: (300, 1m)), "anbar"));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(3, calls);
        using var check = new AppDbContext(_options);
        Assert.Equal(3, check.Invoices.Count()); // فقط سه رقیب؛ فاکتور ما ذخیره نشد
        Assert.Empty(check.InvoiceLines);
    }

    private async Task InsertCompetitorAsync(string number)
    {
        using var other = new AppDbContext(_options);
        other.Invoices.Add(new Invoice
        {
            Number = number, IssueDate = IssueDate, SendDate = SendDate, BranchId = _branchId, BranchTitle = "x",
            PriceSnapshotId = 1, PriceDate = PriceDate, Method = InvoiceMethods.Last, Status = InvoiceStatuses.Active
        });
        await other.SaveChangesAsync();
    }

    // Line with no price
    [Fact]
    public async Task LineWithoutPriceForMethod_Rejected400NamingItem()
    {
        using var db = new AppDbContext(_options);
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => Service(db).CreateAsync(Request(InvoiceMethods.Avg, (300, 1m), (310, 2m)), "anbar"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("«چلو قیمه»", ex.Message);
        Assert.Contains("میانگین متحرک", ex.Message);
        Assert.Empty(db.Invoices);
    }

    // Incomplete price
    [Fact]
    public async Task IncompletePrice_AllowedAndLineFlagged()
    {
        using var db = new AppDbContext(_options);
        var inv = await Service(db).CreateAsync(Request(InvoiceMethods.Last, (330, 2m), (300, 1m)), "anbar");
        var lines = inv.Lines.OrderBy(l => l.RowNo).ToList();
        Assert.True(lines[0].Incomplete);
        Assert.False(lines[1].Incomplete);
        Assert.Equal(3400m, inv.Total);

        // با روش میانگین همان قلم ناقص نیست
        var avg = await Service(db).CreateAsync(Request(InvoiceMethods.Avg, (330, 1m)), "anbar");
        Assert.False(Assert.Single(avg.Lines).Incomplete);
    }

    // Qty ≤ 0 or empty
    [Fact]
    public async Task ZeroNegativeOrEmptyQty_Ignored_NoValidLineRejected()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);

        var inv = await svc.CreateAsync(Request(InvoiceMethods.Last, (300, 0m), (310, -2m), (320, null), (330, 1m)), "anbar");
        var line = Assert.Single(inv.Lines);
        Assert.Equal(330, line.PfaId);
        Assert.Equal(1, line.RowNo);

        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Request(InvoiceMethods.Last, (300, 0m), (310, null)), "anbar"));
        Assert.Equal(400, ex.StatusCode);
        var none = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Request(InvoiceMethods.Last), "anbar"));
        Assert.Equal(400, none.StatusCode);
        Assert.Equal(1, db.Invoices.Count());
    }

    // Unknown item
    [Fact]
    public async Task PfaNotInSnapshot_Rejected400()
    {
        using var db = new AppDbContext(_options);
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => Service(db).CreateAsync(Request(InvoiceMethods.Last, (300, 1m), (999, 1m)), "anbar"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("#999", ex.Message);
        Assert.Empty(db.Invoices);
    }

    [Fact]
    public async Task BadHeader_Rejected400()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);

        var noSnap = Request(lines: (300, 1m)); noSnap.PriceDate = "2026-09-01";
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(noSnap, "a"))).StatusCode);

        var badMethod = Request(lines: (300, 1m)); badMethod.Method = "max";
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(badMethod, "a"))).StatusCode);

        var badBranch = Request(lines: (300, 1m)); badBranch.BranchId = 999;
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(badBranch, "a"))).StatusCode);

        db.Branches.Single().IsActive = false; db.SaveChanges();
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Request(lines: (300, 1m)), "a"))).StatusCode);
    }

    // Snapshot replaced later
    [Fact]
    public async Task SnapshotResavedLater_ExistingInvoiceKeepsStoredPrices()
    {
        int id;
        using (var db = new AppDbContext(_options))
        {
            id = (await Service(db).CreateAsync(Request(lines: (300, 2m)), "anbar")).Id;
        }
        using (var db = new AppDbContext(_options))
        {
            await new SnapshotService(db).SaveAsync(Snapshot(PriceDate, price300: 5000m), new SnapshotMeta { CreatedBy = "fin2" });
        }
        using (var db = new AppDbContext(_options))
        {
            var inv = await Service(db).GetAsync(id);
            Assert.Equal(1000m, Assert.Single(inv!.Lines).UnitPrice);
            Assert.Equal(2000m, inv.Total);
            Assert.Equal(5000m, db.PriceSnapshotItems.Single(i => i.PfaId == 300).LastPrice);

            // فاکتور جدید قیمت جدید را می‌گیرد
            var fresh = await Service(db).CreateAsync(Request(lines: (300, 1m)), "anbar");
            Assert.Equal(5000m, fresh.Total);
        }
    }

    // Cancel
    [Fact]
    public async Task Cancel_StoresWhoAndWhen_KeepsNumber_SecondCancel409()
    {
        int id;
        using (var db = new AppDbContext(_options))
        {
            id = (await Service(db).CreateAsync(Request(lines: (300, 1m)), "anbar")).Id;
        }
        using (var db = new AppDbContext(_options))
        {
            var svc = Service(db);
            var cancelled = await svc.CancelAsync(id, "  مقدار اشتباه  ", "fin");
            Assert.Equal(InvoiceStatuses.Cancelled, cancelled.Status);
            Assert.Equal("fin", cancelled.CancelledBy);
            Assert.NotNull(cancelled.CancelledAt);
            Assert.Equal("مقدار اشتباه", cancelled.CancelReason);
            Assert.Equal("050712-001", cancelled.Number);

            var again = await Assert.ThrowsAsync<InvoiceException>(() => svc.CancelAsync(id, null, "admin"));
            Assert.Equal(409, again.StatusCode);
            Assert.Equal(404, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CancelAsync(9999, null, "admin"))).StatusCode);

            // در فهرست می‌ماند؛ شماره‌ی بعدی تکرار نمی‌شود
            Assert.Single(svc.Query(new InvoiceFilter()).ToList());
            Assert.Single(svc.Query(new InvoiceFilter { Status = InvoiceStatuses.Cancelled }).ToList());
            Assert.Equal("050712-002", (await svc.CreateAsync(Request(lines: (300, 1m)), "anbar")).Number);
        }
    }

    // Unauthorized
    [Theory]
    [InlineData(Roles.Viewer, 403, 403, 403, 403)]
    [InlineData(Roles.Warehouse, 200, 200, 403, 200)]
    [InlineData(Roles.Finance, 403, 200, 200, 403)]
    [InlineData(Roles.Admin, 200, 200, 200, 200)]
    [InlineData(null, 401, 401, 401, 401)]
    public async Task RoleFilter_InvoiceEndpoints(string? role, int issue, int list, int cancel, int picker)
    {
        var c = typeof(InvoicesController);
        Assert.Equal(issue, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.Create), role));
        Assert.Equal(issue, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.PriceDates), role));
        Assert.Equal(list, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.List), role));
        Assert.Equal(list, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.Get), role));
        Assert.Equal(list, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.Excel), role));
        Assert.Equal(cancel, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.Cancel), role));
        Assert.Equal(picker, await PlatformMatrixTests.StatusFor(c, nameof(InvoicesController.Picker), role));
        // فهرست شعب برای همه‌ی نقش‌های فاکتور؛ مدیریت شعب فقط Admin
        Assert.Equal(list, await PlatformMatrixTests.StatusFor(typeof(BranchesController), nameof(BranchesController.List), role));
        Assert.Equal(role == null ? 401 : role == Roles.Admin ? 200 : 403,
            await PlatformMatrixTests.StatusFor(typeof(BranchesController), nameof(BranchesController.Import), role));
        Assert.Equal(role == null ? 401 : 200,
            await PlatformMatrixTests.StatusFor(typeof(PublicSettingsController), nameof(PublicSettingsController.Get), role));
    }

    [Fact]
    public void WarehouseRole_IsValidForUsers()
    {
        Assert.True(Roles.IsValid(Roles.Warehouse));
        Assert.Contains(Roles.Warehouse, Roles.All);
    }

    // Item picker
    [Fact]
    public async Task Picker_ListsStockAboveZero_WithSnapshotPrice_UnpricedShownButNotSelectable()
    {
        using var db = new AppDbContext(_options);
        var stock = new FixedStock { Stock = StockOf((300, 10m), (310, 4m), (320, 0m), (777, 5m)) };

        var last = await Service(db, stock).PickerAsync(SendDate, PriceDate, InvoiceMethods.Last);
        Assert.Equal(new[] { 300, 310, 777 }, last.Items.Select(i => i.PfaId).OrderBy(x => x)); // موجودی صفر نمایش داده نمی‌شود
        Assert.Equal(1000m, last.Items.Single(i => i.PfaId == 300).Price);
        Assert.True(last.Items.Single(i => i.PfaId == 310).Selectable);
        var unknown = last.Items.Single(i => i.PfaId == 777);
        Assert.False(unknown.Selectable);
        Assert.Null(unknown.Price);
        Assert.NotNull(unknown.Reason);
        Assert.Equal("انبار مرکزی", last.FacilityTitle);

        var avg = await Service(db, stock).PickerAsync(SendDate, PriceDate, InvoiceMethods.Avg);
        var noAvg = avg.Items.Single(i => i.PfaId == 310);
        Assert.False(noAvg.Selectable);
        Assert.Null(noAvg.Price);
        Assert.Equal(10m, avg.Items.Single(i => i.PfaId == 300).Stock);
        Assert.Equal(900m, avg.Items.Single(i => i.PfaId == 300).Price);
    }

    [Fact]
    public async Task Picker_ErpDown_PersianErrorAndIssuingBlocked()
    {
        var erp = new FakeErpReader { InventoryError = new ErpException("connection refused", 0, "") };
        var central = new CentralStockService(new StubSettings(new PricingSettings { ReferenceFacilityId = 1, ReferenceFacilityTitle = "انبار مرکزی" }), new StubFactory(erp));
        using var db = new AppDbContext(_options);

        var ex = await Assert.ThrowsAsync<InvoiceException>(() => Service(db, central).PickerAsync(SendDate, PriceDate, InvoiceMethods.Last));
        Assert.Equal(502, ex.StatusCode);
        Assert.Contains("ERP در دسترس نیست", ex.Message);

        var issue = await Assert.ThrowsAsync<InvoiceException>(() => Service(db, central).CreateAsync(Request(lines: (300, 1m)), "anbar"));
        Assert.Equal(502, issue.StatusCode);
        Assert.Empty(db.Invoices);

        // پاسخ غیرکلی (null) هم صدور را متوقف می‌کند
        erp.InventoryError = null; erp.Inventory = null;
        Assert.Equal(502, (await Assert.ThrowsAsync<InvoiceException>(() => Service(db, central).PickerAsync(SendDate, PriceDate, InvoiceMethods.Last))).StatusCode);
    }

    [Fact]
    public async Task CentralStock_ReadsReferenceFacilityAtSendDate_SumsPerPfa_SkipsInactive()
    {
        var erp = new FakeErpReader();
        erp.Stock(30, 2m).Stock(30, 3m).Stock(1, 1.5m, unitFactor: 1000m);
        erp.Inventory!.Add(new ErpInventoryItem { PfaId = 40, ProductId = 4, OnHandQty = 9, IsActive = false });
        var central = new CentralStockService(new StubSettings(new PricingSettings { ReferenceFacilityId = 1, ReferenceFacilityTitle = "انبار مرکزی" }), new StubFactory(erp));

        var stock = await central.GetAsync(SendDate);

        Assert.Equal((1, SendDate), Assert.Single(erp.InventoryCalls));
        Assert.Equal(5m, stock.Items[300].Qty);
        Assert.Equal(1.5m, stock.Items[10].ErpQty);
        Assert.Equal(1500m, stock.Items[10].Qty); // واحد PFA × unitFactor = واحد پایه‌ی قیمت
        Assert.False(stock.Items.ContainsKey(40));

        var noFacility = new CentralStockService(new StubSettings(new PricingSettings()), new StubFactory(erp));
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => noFacility.GetAsync(SendDate))).StatusCode);
    }

    // Qty above stock
    [Fact]
    public async Task QtyAboveStock_AllowedAndStockAtIssueStored()
    {
        using var db = new AppDbContext(_options);
        var stock = new FixedStock { Stock = StockOf((300, 1.25m)) };
        var inv = await Service(db, stock).CreateAsync(Request(InvoiceMethods.Last, (300, 7m), (310, 1m)), "anbar");

        var lines = inv.Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(7m, lines[0].Qty);
        Assert.Equal(1.25m, lines[0].StockAtIssue);
        Assert.Null(lines[1].StockAtIssue); // در موجودی نبود
        Assert.Equal(9500m, inv.Total);
    }

    // Raw-material rows in snapshot
    [Fact]
    public async Task Engine_AddsRawRowsForBomLeavesAndCentralStock_SortedSemiFinalRaw()
    {
        var today = new DateOnly(2026, 10, 3);
        var erp = new FakeErpReader().WithDefaultPeriod();
        erp.Product(1, 1, "R-101", "برنج", 1, "کیلوگرم", unitFactor: 2m)
           .Product(8, 1, "R-108", "لپه", 1, "کیلوگرم")
           .Product(9, 1, "R-109", "نمک", 1, "کیلوگرم")
           .Product(20, 2, "S-201", "برنج پخته", 1, "کیلوگرم")
           .Product(30, 3, "F-301", "چلو", 4, "پرس")
           .Bom(200, Ing(1, 0.5m, 1))
           .Bom(300, Ing(20, 2m, 1))
           .SimpleKardex(1, 10m, 1500m)
           .SimpleKardex(9, 10m, 600m);
        erp.LastPrices[10] = 300m;  // ÷ unitFactor 2 = 150
        erp.LastPrices[90] = 50m;
        erp.Stock(9, 4m).Stock(8, 1m).Stock(20, 6m).Stock(30, 2m);
        erp.Inventory!.Add(new ErpInventoryItem { PfaId = 777, ProductId = 77, OnHandQty = 1, IsActive = true }); // PFA ناشناخته

        var result = await new PricingEngine(erp, new PricingEngineOptions { PriceSource = PriceSources.Erp, Date = today, Today = today, FacilityId = 1 })
            .RunAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new[] { ProductKinds.Semi, ProductKinds.Final, ProductKinds.Raw, ProductKinds.Raw, ProductKinds.Raw }, result.Rows.Select(r => r.Kind));
        Assert.Equal(new[] { 200, 300, 10, 80, 90 }, result.Rows.Select(r => r.PfaId));
        Assert.Equal((1, today), Assert.Single(erp.InventoryCalls));

        var rice = result.Rows.Single(r => r.PfaId == 10);   // برگ BOM
        Assert.Equal(150m, rice.LastPrice);
        Assert.Equal(150m, rice.AvgPrice);
        Assert.Equal("R-101", rice.Code);
        Assert.Equal(1, rice.ProductId);

        var salt = result.Rows.Single(r => r.PfaId == 90);   // فقط در انبار
        Assert.Equal(50m, salt.LastPrice);
        Assert.Equal(60m, salt.AvgPrice);
        Assert.Empty(salt.Warnings);

        var split = result.Rows.Single(r => r.PfaId == 80);  // در انبار، بدون قیمت
        Assert.Null(split.LastPrice);
        Assert.Null(split.AvgPrice);
        Assert.Contains(PricingWarnings.NoLastPrice, split.Warnings);
        Assert.Contains(PricingWarnings.NoKardex, split.Warnings);

        // نیمه‌ساخته و نهایی مثل قبل
        Assert.Equal(75m, result.Rows.Single(r => r.PfaId == 200).LastPrice);   // 0.5 × 150
        Assert.Equal(150m, result.Rows.Single(r => r.PfaId == 300).LastPrice);  // 2 × 75
        Assert.DoesNotContain(PricingWarnings.StockUnavailable, result.RunWarnings);
    }

    [Fact]
    public async Task Engine_StockUnreadableOrNoFacility_StillPricesBomLeavesWithWarning()
    {
        var today = new DateOnly(2026, 10, 3);
        FakeErpReader Erp()
        {
            var erp = new FakeErpReader().WithDefaultPeriod();
            erp.Product(1, 1, "R-101", "برنج", 1, "کیلوگرم").Product(30, 3, "F-301", "چلو", 4, "پرس").Bom(300, Ing(1, 2m, 1));
            erp.LastPrices[10] = 100m;
            return erp;
        }

        var unreadable = Erp(); unreadable.Inventory = null;
        var r1 = await new PricingEngine(unreadable, new PricingEngineOptions { PriceSource = PriceSources.Erp, Date = today, Today = today, FacilityId = 1 }).RunAsync();
        Assert.Contains(PricingWarnings.StockUnavailable, r1.RunWarnings);
        Assert.Equal(new[] { 300, 10 }, r1.Rows.Select(r => r.PfaId));

        var noFacility = Erp();
        var r2 = await new PricingEngine(noFacility, new PricingEngineOptions { PriceSource = PriceSources.Erp, Date = today, Today = today }).RunAsync();
        Assert.Empty(noFacility.InventoryCalls);
        Assert.Equal(100m, r2.Rows.Single(r => r.PfaId == 10).LastPrice);

        // خطای کلی ERP روی موجودی هم اجرا (و snapshot شبانه) را متوقف نمی‌کند؛ فقط هشدار
        var down = Erp(); down.InventoryError = new ErpException("down", 503, "");
        var r3 = await new PricingEngine(down, new PricingEngineOptions { PriceSource = PriceSources.Erp, Date = today, Today = today, FacilityId = 1 }).RunAsync();
        Assert.Contains(PricingWarnings.StockUnavailable, r3.RunWarnings);
        Assert.Equal(new[] { 300, 10 }, r3.Rows.Select(r => r.PfaId));
    }

    [Fact]
    public async Task ErpReader_InventoryItems_PagedQueryAndNonFatalNull()
    {
        var paths = new List<string>();
        var reader = new ErpReader(new StubClient(p =>
        {
            paths.Add(p);
            return "{\"succeeded\":true,\"result\":{\"pageNo\":1,\"pageSize\":500,\"totalItems\":1,\"items\":[{\"id\":5,\"facilityId\":1,\"productFeatureApplicabilityId\":90,\"productFeatureApplicabilityTitle\":\"نمک\",\"productId\":9,\"onHandQty\":4.5,\"unitId\":1,\"unitTitle\":\"کیلوگرم\",\"unitFactor\":1,\"categoryTitle\":\"ادویه\",\"isActive\":true}]}}";
        }));

        var item = Assert.Single((await reader.GetInventoryItemsAsync(1, new DateOnly(2026, 10, 4)))!);
        Assert.Equal("inventory-items?FacilityId=1&IsActive=true&Date=2026-10-04&PageNo=1&PageSize=500", Assert.Single(paths));
        Assert.Equal(90, item.PfaId);
        Assert.Equal("نمک", item.PfaTitle);
        Assert.Equal(4.5m, item.OnHandQty);
        Assert.Equal("ادویه", item.CategoryTitle);

        var notFound = new ErpReader(new StubClient(_ => throw new ErpException("nf", 404, "")));
        Assert.Null(await notFound.GetInventoryItemsAsync(1, new DateOnly(2026, 10, 4)));
        var fatal = new ErpReader(new StubClient(_ => throw new ErpException("down", 502, "")));
        await Assert.ThrowsAsync<ErpException>(() => fatal.GetInventoryItemsAsync(1, new DateOnly(2026, 10, 4)));
    }

    // Excel: خلاصه + اقلام، دقیقاً فاکتورهای فهرست، تومان = ÷۱۰
    [Fact]
    public async Task Excel_SummaryAndLineSheets_ContainExactlyListedInvoices_InToman()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);
        var other = new Branch { Title = "شعبه ونک", IsActive = true };
        db.Branches.Add(other); db.SaveChanges();

        await svc.CreateAsync(Request(InvoiceMethods.Last, (300, 2m), (320, 1m)), "anbar");
        var r2 = Request(lines: (310, 1m)); r2.BranchId = other.Id;
        await svc.CreateAsync(r2, "anbar");
        var c = await svc.CreateAsync(Request(lines: (300, 1m)), "anbar");
        await svc.CancelAsync(c.Id, "اشتباه", "fin");

        var listed = await svc.Query(new InvoiceFilter { BranchId = _branchId, From = new DateOnly(2026, 9, 23), To = new DateOnly(2026, 10, 22) })
            .Include(i => i.Lines).ToListAsync();
        Assert.Equal(2, listed.Count);

        using var wb = new XLWorkbook(new MemoryStream(ExcelExportService.BuildInvoices(listed, "تومان")));
        var sum = wb.Worksheet("خلاصه فاکتورها");
        var lines = wb.Worksheet("اقلام");
        Assert.Equal(3, sum.LastRowUsed()!.RowNumber());      // سرستون + ۲ فاکتور
        Assert.Equal(4, lines.LastRowUsed()!.RowNumber());    // سرستون + ۳ قلم
        Assert.Equal(new[] { "050712-003", "050712-001" }, new[] { sum.Cell(2, 1).GetString(), sum.Cell(3, 1).GetString() });
        Assert.Equal("باطل شده", sum.Cell(2, 10).GetString());
        Assert.Equal(233m, sum.Cell(3, 9).GetValue<decimal>()); // (2000 + 333) ریال ÷ ۱۰ = ۲۳۳٫۳ → ۲۳۳ تومان
        Assert.Contains("تومان", sum.Cell(1, 9).GetString());
        Assert.Equal("1405/07/12", sum.Cell(3, 3).GetString());
        Assert.Equal("مهر 1405", sum.Cell(3, 4).GetString());
        Assert.All(Enumerable.Range(2, 3), r => Assert.Equal("شعبه تجریش", lines.Cell(r, 5).GetString()));
        Assert.DoesNotContain("شعبه ونک", Enumerable.Range(2, 3).Select(r => lines.Cell(r, 5).GetString()));
    }

    // ---------------------------------------------------------------- اصلاحات بازبینی

    [Fact]
    public async Task DuplicatePfaLines_Rejected400NamingItem_NullLinesSkipped()
    {
        using var db = new AppDbContext(_options);
        var svc = Service(db);

        var dup = Request(InvoiceMethods.Last, (300, 1m), (310, 1m), (300, 2m));
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(dup, "anbar"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("«چلو مرغ»", ex.Message);
        Assert.Empty(db.Invoices);

        // ردیف null رد می‌شود و تکرارِ با مقدار صفر نادیده گرفته می‌شود
        var withNull = Request(InvoiceMethods.Last, (300, 1m), (300, 0m));
        withNull.Lines!.Insert(0, null!);
        var inv = await svc.CreateAsync(withNull, "anbar");
        Assert.Equal(300, Assert.Single(inv.Lines).PfaId);
    }

    [Fact]
    public void CentralStock_MixedUnitsPerPfa_EachRowConvertedWithItsOwnFactor_NullsHandled()
    {
        var stock = CentralStockService.Build(1, "انبار مرکزی", new[]
        {
            new ErpInventoryItem { PfaId = 10, ProductId = 1, OnHandQty = 2, UnitFactor = 1000, UnitTitle = "کیلوگرم" },
            new ErpInventoryItem { PfaId = 10, ProductId = 1, OnHandQty = 500, UnitFactor = 1, UnitTitle = "گرم" },
            new ErpInventoryItem { PfaId = 10, ProductId = null, OnHandQty = 3, UnitFactor = null, UnitTitle = "گرم" },
            new ErpInventoryItem { PfaId = null, ProductId = 9, OnHandQty = 7 },
        });

        var item = Assert.Single(stock.Items.Values);
        Assert.Equal(2503m, item.Qty);          // 2×1000 + 500×1 + 3×(null → 1)
        Assert.Equal(505m, item.ErpQty);
        Assert.Equal(1, item.ProductId);
        Assert.Equal("کیلوگرم/گرم", item.ErpUnit);
    }

    [Fact]
    public async Task ErpReader_InventoryItems_JsonNullsDoNotThrow()
    {
        var reader = new ErpReader(new StubClient(_ =>
            "{\"succeeded\":true,\"result\":{\"totalItems\":2,\"items\":[" +
            "{\"id\":null,\"facilityId\":null,\"productFeatureApplicabilityId\":90,\"productId\":null,\"onHandQty\":null,\"unitId\":null,\"unitFactor\":null,\"isActive\":true}," +
            "{\"id\":6,\"productFeatureApplicabilityId\":null,\"productId\":9,\"onHandQty\":1}]}}"));

        var items = (await reader.GetInventoryItemsAsync(1, new DateOnly(2026, 10, 4)))!;
        Assert.Equal(2, items.Count);
        Assert.Null(items[0].UnitFactor);
        Assert.Null(items[1].PfaId);
        var stock = CentralStockService.Build(1, "", items);
        Assert.Equal(0m, Assert.Single(stock.Items.Values).Qty);
    }

    [Fact]
    public async Task Engine_StockedPfaWithoutBom_KeepsProductTypeKind()
    {
        var today = new DateOnly(2026, 10, 3);
        var erp = new FakeErpReader().WithDefaultPeriod();
        erp.Product(1, 1, "R-101", "برنج", 1, "کیلوگرم")
           .Product(7, 2, "S-207", "سس آماده", 1, "کیلوگرم")   // نوع نیمه‌ساخته، بدون BOM
           .Product(8, 3, "F-308", "نوشابه", 3, "عدد")          // نوع نهایی، بدون BOM
           .Product(30, 3, "F-301", "چلو", 4, "پرس")
           .Bom(300, Ing(1, 2m, 1));
        erp.LastPrices[10] = 100m; erp.LastPrices[70] = 40m; erp.LastPrices[80] = 25m;
        erp.Stock(7, 3m).Stock(8, 12m);

        var result = await new PricingEngine(erp, new PricingEngineOptions { PriceSource = PriceSources.Erp, Date = today, Today = today, FacilityId = 1 }).RunAsync();

        Assert.Equal(new[] { 70, 300, 80, 10 }, result.Rows.Select(r => r.PfaId));
        Assert.Equal(new[] { ProductKinds.Semi, ProductKinds.Final, ProductKinds.Final, ProductKinds.Raw }, result.Rows.Select(r => r.Kind));
        Assert.Equal(40m, result.Rows.Single(r => r.PfaId == 70).LastPrice);
        Assert.Equal(ProductKinds.Semi, result.Rows.Single(r => r.PfaId == 70).Detail.Kind);
    }

    [Fact]
    public async Task History_KindFilter_AndRawAfterFinalOrdering()
    {
        using var db = new AppDbContext(_options); // snapshot 2026-10-03: final 300, 310 | raw 320 | semi 330
        var controller = new HistoryController(db, null!);

        static List<(string Kind, string Code)> Rows(IActionResult r)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(r).Value);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("rows").EnumerateArray()
                .Select(x => (x.GetProperty("Kind").GetString()!, x.GetProperty("Code").GetString()!)).ToList();
        }

        var all = Rows(await controller.Query(null, null, null, "all", CancellationToken.None));
        Assert.Equal(new[] { "semi", "final", "final", "raw" }, all.Select(x => x.Kind));
        Assert.Equal(all, Rows(await controller.Query(null, null, null, null, CancellationToken.None)));

        var raw = Rows(await controller.Query(null, null, null, "raw", CancellationToken.None));
        Assert.Equal(("raw", "R-101"), Assert.Single(raw));
        Assert.Equal(2, Rows(await controller.Query(null, null, null, "final", CancellationToken.None)).Count);
    }

    private BranchesController Branches(AppDbContext db) => new(
        db,
        new StubSettings(new PricingSettings { ReferenceFacilityId = 1, ReferenceFacilityTitle = "انبار مرکزی" }),
        null!,
        Microsoft.Extensions.Logging.Abstractions.NullLogger<BranchesController>.Instance);

    private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : -1;

    [Fact]
    public async Task Branches_ImportDeactivateReimport_ReactivatesSameRow_DuplicateIdsOnce()
    {
        using var db = new AppDbContext(_options);
        var c = Branches(db);
        var ct = CancellationToken.None;

        var first = await c.Import(new ImportBranchesRequest { Facilities = new() { new() { Id = 12, Title = "شعبه ونک" }, new() { Id = 12, Title = "شعبه ونک" } } }, ct);
        Assert.Equal(200, Status(first));
        var row = Assert.Single(db.Branches.Where(b => b.ErpFacilityId == 12).ToList());

        Assert.Equal(200, Status(await c.Deactivate(row.Id, ct)));
        db.ChangeTracker.Clear();
        Assert.False(db.Branches.Single(b => b.Id == row.Id).IsActive);

        var again = await c.Import(new ImportBranchesRequest { Facilities = new() { new() { Id = 12, Title = "شعبه ونک" } } }, ct);
        Assert.Contains("reactivated = 1", Assert.IsType<OkObjectResult>(again).Value!.ToString());
        db.ChangeTracker.Clear();
        var only = Assert.Single(db.Branches.Where(b => b.ErpFacilityId == 12).ToList());
        Assert.Equal(row.Id, only.Id);
        Assert.True(only.IsActive);
    }

    [Fact]
    public async Task Branches_ReferenceFacility400_DuplicateActiveTitle409OnCreateUpdateAndReactivate()
    {
        using var db = new AppDbContext(_options); // «شعبه تجریش» (ERP 11) فعال است
        var c = Branches(db);
        var ct = CancellationToken.None;

        Assert.Equal(400, Status(await c.Import(new ImportBranchesRequest { Facilities = new() { new() { Id = 1, Title = "انبار مرکزی" } } }, ct)));
        Assert.Empty(db.Branches.Where(b => b.ErpFacilityId == 1));

        Assert.Equal(409, Status(await c.Create(new CreateBranchRequest { Title = "شعبه تجریش" }, ct)));
        Assert.Equal(200, Status(await c.Create(new CreateBranchRequest { Title = "شعبه ونک" }, ct)));
        var vanakId = db.Branches.Single(b => b.Title == "شعبه ونک").Id;

        Assert.Equal(409, Status(await c.Update(vanakId, new UpdateBranchRequest { Title = "شعبه تجریش", IsActive = true }, ct)));
        // غیرفعال با نام تکراری مجاز است، ولی فعال‌سازی دوباره‌اش نه
        Assert.Equal(200, Status(await c.Update(vanakId, new UpdateBranchRequest { Title = "شعبه تجریش", IsActive = false }, ct)));
        Assert.Equal(409, Status(await c.Update(vanakId, new UpdateBranchRequest { Title = "شعبه تجریش", IsActive = true }, ct)));
        Assert.Equal(409, Status(await c.Import(new ImportBranchesRequest { Facilities = new() { new() { Id = 13, Title = "شعبه تجریش" } } }, ct)));
        db.ChangeTracker.Clear();
        Assert.Single(db.Branches.Where(b => b.Title == "شعبه تجریش" && b.IsActive));
    }

    [Fact]
    public async Task RoleFilter_ClassAndMethodScopes_FinanceAndWarehouseListBranches_FinanceCannotIssue()
    {
        Assert.Equal(200, await PlatformMatrixTests.StatusFor(typeof(BranchesController), nameof(BranchesController.List), Roles.Finance));
        Assert.Equal(200, await PlatformMatrixTests.StatusFor(typeof(BranchesController), nameof(BranchesController.List), Roles.Warehouse));
        Assert.Equal(403, await PlatformMatrixTests.StatusFor(typeof(InvoicesController), nameof(InvoicesController.Create), Roles.Finance));
        Assert.Equal(403, await PlatformMatrixTests.StatusFor(typeof(BranchesController), nameof(BranchesController.Create), Roles.Finance));
    }

    private sealed class StubClient : IErpClient
    {
        private readonly Func<string, string> _handler;
        public StubClient(Func<string, string> handler) => _handler = handler;
        public Task<string> GetAsync(string path, CancellationToken ct = default)
        {
            try { return Task.FromResult(_handler(path)); }
            catch (Exception ex) { return Task.FromException<string>(ex); }
        }
    }

    private sealed class StubFactory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public StubFactory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => _reader;
    }

    private sealed class StubSettings : ISettingsService
    {
        private readonly PricingSettings _s;
        public StubSettings(PricingSettings s) => _s = s;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_s);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "http://erp", Username = "u", Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }
}
