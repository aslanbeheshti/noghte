using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.BackgroundJobs;
using NSShemroonPricingApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>جدول I/O پلن «فاکتور از حواله‌های انتقال ERP»: یک تست به ازای هر ردیف + شبانه، نقش‌ها، خواننده‌ی ERP و تنظیمات.</summary>
public sealed class TransferInvoiceTests : IDisposable
{
    private const int RefFacility = 1;
    private const int Tajrish = 11;      // انبار شعبه تجریش
    private const int Production = 5;    // انبار تولید (داخلی)
    private static readonly DateOnly Day = new(2026, 10, 2);        // ۱۴۰۵/۰۷/۱۰
    private static readonly DateOnly IssueDate = new(2026, 10, 4);  // ۱۴۰۵/۰۷/۱۲

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _branchId;
    private readonly FakeErpReader _erp;
    private readonly StubSettings _settings = new(new PricingSettings { ReferenceFacilityId = RefFacility, ReferenceFacilityTitle = "انبار مرکزی" });

    public TransferInvoiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
        var branch = new Branch { Title = "شعبه تجریش", ErpFacilityId = Tajrish, IsActive = true };
        db.Branches.Add(branch);
        db.SaveChanges();
        _branchId = branch.Id;
        SaveSnapshot(Day);

        // 300: پرس (واحد 4) | 310: بدون میانگین | 320: برنج کیلوگرم (واحد 1) | 330: کیسه‌ی ۱۰ کیلویی (واحد 5، ضریب 10، واحد پایه کیلوگرم)
        _erp = new FakeErpReader();
        _erp.Product(30, 3, "F-301", "چلو مرغ", 4, "پرس")
            .Product(31, 3, "F-302", "چلو قیمه", 4, "پرس")
            .Product(32, 1, "R-101", "برنج", 1, "کیلوگرم");
        _erp.Products.Add(new ErpProduct { Id = 33, Type = 1, Code = "R-102", Title = "شکر", UnitId = 1, UnitTitle = "کیلوگرم" });
        _erp.Pfas.Add(new ErpPfa { Id = 330, ProductId = 33, Title = "شکر کیسه ۱۰ کیلویی", Code = "R-102", UnitId = 5, UnitFactor = 10, UnitTitle = "کیسه" });
        _erp.Conversions[(2, 1)] = 0.001m; // گرم → کیلوگرم
    }

    public void Dispose() => _connection.Dispose();

    private void SaveSnapshot(DateOnly date, decimal price300 = 1000m)
    {
        using var db = new AppDbContext(_options);
        new SnapshotService(db).SaveAsync(new PricingRunResult
        {
            Date = date,
            Rows =
            {
                Row(300, ProductKinds.Final, "F-301", "چلو مرغ", "پرس", price300, 900m),
                Row(310, ProductKinds.Final, "F-302", "چلو قیمه", "پرس", 2500m, null),
                Row(320, ProductKinds.Raw, "R-101", "برنج", "کیلوگرم", 333m, 350m),
                Row(330, ProductKinds.Raw, "R-102", "شکر", "کیلوگرم", 50m, 40m, incompleteAvg: true)
            }
        }, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    private static PricedRow Row(int pfa, string kind, string code, string title, string unit, decimal? last, decimal? avg, bool incompleteAvg = false) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = unit,
        LastPrice = last, AvgPrice = avg, IncompleteAvg = incompleteAvg, Detail = new CostNode()
    };

    private sealed class NoStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => throw new InvalidOperationException("فاکتور حواله نباید موجودی بخواند");
    }

    private TransferInvoiceService Service(AppDbContext db)
        => new(db, _settings, new StubFactory(_erp), new InvoiceService(db, new NoStock()) { Today = () => IssueDate });

    private Task<TransferListResult> List(AppDbContext db, string method = InvoiceMethods.Avg) => Service(db).ListAsync(Day.AddDays(-5), Day.AddDays(5), method);

    private Task<TransferIssueResult> IssueAll(AppDbContext db, string method = InvoiceMethods.Avg, string user = "anbar")
        => Service(db).IssueRangeAsync(Day.AddDays(-5), Day.AddDays(5), method, user);

    // Happy path
    [Fact]
    public async Task HappyPath_ApprovedTransferToBranch_OneInvoiceWithErpRef_PricedFromThatDaysSnapshot()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4), (320, 1.5m, 1));
        using var db = new AppDbContext(_options);

        var list = await List(db);
        var row = Assert.Single(list.Rows);
        Assert.Equal(TransferStates.Pending, row.State);
        Assert.Equal(2, row.LineCount);
        Assert.Equal(2325m, row.Total); // 2×900 + 1.5×350
        Assert.Equal("شعبه تجریش", row.BranchTitle);
        Assert.Null(row.PriceWarning);

        var result = await IssueAll(db);
        var issued = Assert.Single(result.Issued);
        Assert.Empty(result.Skipped);

        db.ChangeTracker.Clear();
        var inv = await db.Invoices.Include(i => i.Lines).SingleAsync();
        Assert.Equal(issued.InvoiceId, inv.Id);
        Assert.Equal("050712-001", inv.Number);
        Assert.Equal(InvoiceSources.Transfer, inv.Source);
        Assert.Equal(18, inv.ErpIssuanceId);
        Assert.Equal("1405-REF-00018", inv.ErpReferenceNo);
        Assert.Equal(_branchId, inv.BranchId);
        Assert.Equal(Day, inv.SendDate);
        Assert.Equal(Day, inv.PriceDate);
        Assert.Equal(InvoiceMethods.Avg, inv.Method);
        Assert.Equal(2325m, inv.Total);
        Assert.Null(inv.PriceWarning);
        Assert.Equal("anbar", inv.CreatedBy);
        var lines = inv.Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(new[] { 900m, 350m }, lines.Select(l => l.UnitPrice));
        Assert.Equal(new[] { 1800m, 525m }, lines.Select(l => l.LineTotal));
        Assert.All(lines, l => Assert.Null(l.StockAtIssue));
    }

    // Idempotent
    [Fact]
    public async Task Idempotent_RunAgainManualOrNightly_NoNewInvoice()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        Assert.Single((await IssueAll(db)).Issued);

        var again = await IssueAll(db);
        Assert.Empty(again.Issued);
        Assert.Empty(again.Skipped); // «صدور همه» صادرشده‌ها را اصلاً در نظر نمی‌گیرد

        var picked = await Service(db).IssueAsync(new[] { 18 }, InvoiceMethods.Avg, "anbar");
        Assert.Empty(picked.Issued);
        Assert.Contains("050712-001", Assert.Single(picked.Skipped).Reason);
        Assert.Empty((await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg)).Issued);

        Assert.Equal(1, db.Invoices.Count());
        Assert.Equal(TransferStates.Issued, Assert.Single((await List(db)).Rows).State);
    }

    [Fact]
    public async Task Idempotent_DirectDuplicateCreate_Rejected409_UniqueIndexHolds()
    {
        using var db = new AppDbContext(_options);
        var svc = new InvoiceService(db, new NoStock()) { Today = () => IssueDate };
        TransferInvoiceDraft Draft() => new()
        {
            BranchId = _branchId, SendDate = Day, PriceDate = Day, Method = InvoiceMethods.Avg, ErpIssuanceId = 18, ErpReferenceNo = "R-18",
            Lines = { new CreateInvoiceLine { PfaId = 300, Qty = 1m } }
        };
        await svc.CreateFromTransferAsync(Draft(), "a");
        Assert.Equal(409, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateFromTransferAsync(Draft(), "b"))).StatusCode);

        // ایندکس یکتای فیلترشده خودش هم جلوی دو فاکتور فعال برای یک حواله را می‌گیرد
        using var other = new AppDbContext(_options);
        other.Invoices.Add(new Invoice { Number = "X-1", BranchId = _branchId, BranchTitle = "x", Method = "avg", Status = InvoiceStatuses.Active, ErpIssuanceId = 18, Source = InvoiceSources.Transfer });
        await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
    }

    // Internal warehouse
    [Fact]
    public async Task InternalWarehouse_ListedAsInternal_NeverInvoiced()
    {
        _erp.Transfer(20, "2026-10-02", Production, "انبار تولید", RefFacility, 2, 7, (300, 5m, 4))
            .Transfer(21, "2026-10-02", 45, "انبار تولید غذای ایرانی", RefFacility, 2, 7, (300, 5m, 4));
        using var db = new AppDbContext(_options);

        var list = await List(db);
        Assert.All(list.Rows, r => Assert.Equal(TransferStates.Internal, r.State));
        Assert.Equal(2, list.Internal);
        Assert.Empty(_erp.IssuanceDetailCalls); // داخلی‌ها جزئیات‌خوانی/قیمت‌گذاری نمی‌شوند

        var r1 = await IssueAll(db);
        var r2 = await Service(db).IssueAsync(new[] { 20 }, InvoiceMethods.Avg, "anbar");
        Assert.Empty(r1.Issued); Assert.Empty(r2.Issued);
        Assert.Contains("انبار داخلی", Assert.Single(r2.Skipped).Reason);
        Assert.Empty(db.Invoices);
    }

    // Branch filter (GET api/transfers?branchId=)
    [Fact]
    public async Task BranchFilter_OnlyThatBranchsTransfersOfTheDay_NoInternal_OtherBranchNotPriced_IssuedShowsNumber()
    {
        const int Niavaran = 12;
        int niavaranId;
        using (var seed = new AppDbContext(_options))
        {
            var b = new Branch { Title = "شعبه نیاوران", ErpFacilityId = Niavaran, IsActive = true };
            seed.Branches.Add(b);
            seed.SaveChanges();
            niavaranId = b.Id;
        }
        _erp.Transfer(40, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4))
            .Transfer(41, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1))
            .Transfer(42, "2026-10-02", Niavaran, "نیاوران", RefFacility, 2, 7, (300, 1m, 4))
            .Transfer(43, "2026-10-02", Production, "انبار تولید", RefFacility, 2, 7, (300, 5m, 4))
            .Transfer(44, "2026-10-03", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4)); // روز دیگر
        using var db = new AppDbContext(_options);

        var list = await Service(db).ListAsync(Day, Day, InvoiceMethods.Avg, _branchId);
        Assert.Equal(new[] { 40, 41 }, list.Rows.Select(r => r.IssuanceId).OrderBy(i => i));
        Assert.All(list.Rows, r => Assert.Equal(TransferStates.Pending, r.State));
        Assert.Equal(2, list.Pending);
        Assert.Equal(0, list.Internal);
        Assert.Equal(1800m + 350m, list.PendingTotal);
        Assert.DoesNotContain(42, _erp.IssuanceDetailCalls); // حواله‌ی شعبه‌ی دیگر قیمت‌گذاری نمی‌شود
        Assert.DoesNotContain(43, _erp.IssuanceDetailCalls);

        // یک فاکتور به ازای هر حواله
        var issued = await Service(db).IssueAsync(list.Rows.Select(r => r.IssuanceId).ToList(), InvoiceMethods.Avg, "anbar");
        Assert.Equal(2, issued.Issued.Count);
        Assert.Empty(issued.Skipped);
        Assert.Single((await Service(db).IssueAsync(new[] { 42 }, InvoiceMethods.Avg, "anbar")).Issued);

        db.ChangeTracker.Clear();
        var after = await Service(db).ListAsync(Day, Day, InvoiceMethods.Avg, _branchId);
        Assert.Equal(2, after.Issued);
        Assert.All(after.Rows, r => Assert.Equal(TransferStates.Issued, r.State));
        Assert.Equal(issued.Issued.Select(i => i.Number).OrderBy(n => n), after.Rows.Select(r => r.InvoiceNumber).OrderBy(n => n));

        var other = await Service(db).ListAsync(Day, Day, InvoiceMethods.Avg, niavaranId);
        Assert.Equal(42, Assert.Single(other.Rows).IssuanceId);
        Assert.Equal(TransferStates.Issued, other.Rows[0].State);

        // بدون فیلتر: همه، از جمله داخلی
        Assert.Equal(4, (await Service(db).ListAsync(Day, Day, InvoiceMethods.Avg)).Rows.Count);
        Assert.Empty((await Service(db).ListAsync(Day, Day, InvoiceMethods.Avg, 9999)).Rows);
    }

    // Not approved
    [Fact]
    public async Task NotApprovedOrNotTransfer_NotListed_NotIssued()
    {
        _erp.Transfer(30, "2026-10-02", Tajrish, "تجریش", RefFacility, 1, 7, (300, 1m, 4))   // موقت
            .Transfer(31, "2026-10-02", Tajrish, "تجریش", RefFacility, 3, 7, (300, 1m, 4))   // رد شده
            .Transfer(32, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 3, (300, 1m, 4));  // هدف دیگر (مصرف)
        using var db = new AppDbContext(_options);

        Assert.Empty((await List(db)).Rows);
        var r = await Service(db).IssueAsync(new[] { 30, 31, 32 }, InvoiceMethods.Avg, "anbar");
        Assert.Empty(r.Issued);
        Assert.Equal(3, r.Skipped.Count);
        Assert.Empty(db.Invoices);
    }

    // No snapshot that day
    [Fact]
    public async Task NoSnapshotThatDay_PricedFromLatestEarlier_WithWarningOnInvoice()
    {
        _erp.Transfer(40, "2026-10-03", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Pending, row.State);
        Assert.Equal("2026-10-02", row.PriceDate);
        Assert.Equal("قیمت روز حواله ذخیره نشده؛ از 1405/07/10 استفاده شد", row.PriceWarning);

        Assert.Single((await IssueAll(db)).Issued);
        var inv = await db.Invoices.AsNoTracking().SingleAsync();
        Assert.Equal(Day, inv.PriceDate);
        Assert.Equal(new DateOnly(2026, 10, 3), inv.SendDate);
        Assert.Equal(row.PriceWarning, inv.PriceWarning);
    }

    // No snapshot at all
    [Fact]
    public async Task NoSnapshotOnOrBefore_Blocked_WithReason()
    {
        _erp.Transfer(41, "2026-09-30", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Blocked, row.State);
        Assert.Contains("هیچ قیمتی ذخیره نشده", Assert.Single(row.Reasons));
        var r = await IssueAll(db);
        Assert.Empty(r.Issued);
        Assert.Contains("هیچ قیمتی ذخیره نشده", Assert.Single(r.Skipped).Reason);
        Assert.Empty(db.Invoices);
    }

    // Unpriced line
    [Fact]
    public async Task UnpricedLine_WholeTransferBlocked_ReasonNamesItem_NightlySkipsAndItStaysPending()
    {
        _erp.Transfer(50, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4), (310, 1m, 4))
            .Transfer(51, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4), (999, 1m, 4));
        using var db = new AppDbContext(_options);

        var rows = (await List(db)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal(TransferStates.Blocked, rows[50].State);
        Assert.Contains("«چلو قیمه»", Assert.Single(rows[50].Reasons));
        Assert.Contains("میانگین متحرک", rows[50].Reasons[0]);
        Assert.Equal(TransferStates.Blocked, rows[51].State);
        Assert.Contains("#999", Assert.Single(rows[51].Reasons)); // PFA ناشناخته

        var nightly = await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg);
        Assert.Empty(nightly.Issued);
        Assert.Equal(2, nightly.Skipped.Count);
        Assert.Empty(db.Invoices);

        // بعد از اصلاح (روش آخرین قیمت خرید برای 310 قیمت دارد) صادر می‌شود
        var fixedIssue = await Service(db).IssueAsync(new[] { 50 }, InvoiceMethods.Last, "fin");
        Assert.Equal(3500m, Assert.Single(fixedIssue.Issued).Total);
    }

    // Unit conversion
    [Fact]
    public async Task UnitConversion_GramsToKg_PfaUnitTimesFactor_MissingConversionBlocks()
    {
        _erp.Transfer(60, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 2500m, 2), (330, 2m, 5))
            .Transfer(61, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 3m, 9));
        using var db = new AppDbContext(_options);

        var rows = (await List(db)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal(TransferStates.Pending, rows[60].State);
        Assert.Equal(2.5m, rows[60].Lines[0].Qty);   // ÷1000
        Assert.Equal(20m, rows[60].Lines[1].Qty);    // ۲ کیسه × ضریب ۱۰
        Assert.Equal(TransferStates.Blocked, rows[61].State);
        Assert.Contains("تبدیل واحد", Assert.Single(rows[61].Reasons));

        var r = await IssueAll(db);
        Assert.Single(r.Issued);
        var inv = await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync();
        var lines = inv.Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(new[] { 2.5m, 20m }, lines.Select(l => l.Qty));
        Assert.Equal(875m + 800m, inv.Total);
        Assert.True(lines[1].Incomplete); // علامت «ناقص» snapshot
    }

    [Fact]
    public async Task SamePfaOnTwoRows_MergedIntoOneLine()
    {
        _erp.Transfer(62, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1), (320, 500m, 2));
        using var db = new AppDbContext(_options);
        Assert.Single((await IssueAll(db)).Issued);
        var line = Assert.Single(db.InvoiceLines.AsNoTracking().ToList());
        Assert.Equal(1.5m, line.Qty);
    }

    // Preview vs invoice: پیش‌نمایش از اقلام جمع‌شده، پس جمع اقلام = جمع حواله = جمع فاکتور (حتی با گرد کردن)
    [Fact]
    public async Task Preview_BuiltFromMergedLines_LineTotalsSumToRowAndInvoiceTotal()
    {
        // 333g + 333g = 0.666kg × 350 = 233.1 → 233؛ هر سطر جدا 116.55 → 117 (جمع 234 می‌شد)
        _erp.Transfer(63, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 333m, 2), (320, 333m, 2));
        using var db = new AppDbContext(_options);

        var row = Assert.Single((await List(db)).Rows);
        var preview = Assert.Single(row.Lines);
        Assert.Equal(0.666m, preview.Qty);
        Assert.Equal(666m, preview.ErpQty);
        Assert.Equal(233m, preview.LineTotal);
        Assert.Equal(233m, row.Total);

        Assert.Single((await IssueAll(db)).Issued);
        Assert.Equal(233m, db.Invoices.AsNoTracking().Single().Total);
    }

    [Fact]
    public async Task ZeroQtyErpRow_DroppedWithWarningNamingIt_TransferStillPending()
    {
        _erp.Transfer(64, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4), (320, 0m, 1));
        using var db = new AppDbContext(_options);

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Pending, row.State);
        var warning = Assert.Single(row.Warnings);
        Assert.Contains("سطر 2", warning);
        Assert.Contains("«برنج»", warning);
        Assert.Single(row.Lines);
    }

    [Fact]
    public async Task UnitIdZero_BlockedWithConversionReason()
    {
        _erp.Transfer(65, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 3m, 0));
        using var db = new AppDbContext(_options);
        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Blocked, row.State);
        Assert.Contains("تبدیل واحد", Assert.Single(row.Reasons));
    }

    // (a) فقط تبدیل عکس در ERP تعریف شده (کیلوگرم → گرم = 1000)
    [Fact]
    public async Task ReverseOnlyConversion_GramsLine_QtyDividedBy1000_InvoiceLineQtyAndTotal()
    {
        _erp.Conversions.Remove((2, 1));
        _erp.Conversions[(1, 2)] = 1000m;
        _erp.Transfer(66, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 2500m, 2));
        using var db = new AppDbContext(_options);

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Pending, row.State);
        Assert.Equal(2.5m, Assert.Single(row.Lines).Qty);

        Assert.Single((await IssueAll(db)).Issued);
        var line = Assert.Single(db.InvoiceLines.AsNoTracking().ToList());
        Assert.Equal(2.5m, line.Qty);
        Assert.Equal(875m, line.LineTotal);
    }

    [Fact]
    public async Task UnparseableDate_ListedAsBlocked_InAnyRange()
    {
        _erp.Transfer(67, "bad-date", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Blocked, row.State);
        Assert.Null(row.Date);
        Assert.Equal("تاریخ حواله معتبر نیست", Assert.Single(row.Reasons));
        Assert.Empty((await IssueAll(db)).Issued);
    }

    // Cancelled then re-issue (تصمیم بازبینی: فقط دستی)
    [Fact]
    public async Task CancelledTransferInvoice_ShownAsCancelled_ReissuedOnlyManuallyWithNewNumber()
    {
        _erp.Transfer(70, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        var first = Assert.Single((await IssueAll(db)).Issued);
        await new InvoiceService(db, new NoStock()).CancelAsync(first.InvoiceId, "اشتباه", "fin");

        var listed = await List(db);
        var row = Assert.Single(listed.Rows);
        Assert.Equal(TransferStates.Cancelled, row.State);
        Assert.Equal("050712-001", row.CancelledInvoiceNumber);
        Assert.Equal(1, listed.Cancelled);
        Assert.Equal(0, listed.Pending);

        // شبانه و «صدور همه» دوباره صادر نمی‌کنند
        Assert.Empty((await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg)).Issued);
        Assert.Empty((await IssueAll(db)).Issued);
        Assert.Equal(0, db.Invoices.Count(i => i.Status == InvoiceStatuses.Active));

        // انتخاب صریح کاربر صادر می‌کند
        var second = Assert.Single((await Service(db).IssueAsync(new[] { 70 }, InvoiceMethods.Avg, "anbar")).Issued);
        Assert.Equal("050712-002", second.Number);
        Assert.Equal(2, db.Invoices.Count(i => i.ErpIssuanceId == 70));
        Assert.Equal(1, db.Invoices.Count(i => i.ErpIssuanceId == 70 && i.Status == InvoiceStatuses.Active));
    }

    // ERP status drift
    [Fact]
    public async Task ErpStatusDrift_InvoiceFlaggedInList_NotCancelled()
    {
        _erp.Transfer(80, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))
            .Transfer(81, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        Assert.Equal(2, (await IssueAll(db)).Issued.Count);

        _erp.IssuanceDetails[80]!.Status = 3; _erp.IssuanceDetails[80]!.StatusName = "رد شده";
        _erp.Issuances[RefFacility].RemoveAll(i => i.Id == 81); // حذف از ERP

        var rows = (await List(db)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal(TransferStates.Issued, rows[80].State);
        Assert.Equal("رد شده", rows[80].ErpStatusDrift);

        db.ChangeTracker.Clear();
        var invs = db.Invoices.AsNoTracking().ToDictionary(i => i.ErpIssuanceId!.Value);
        Assert.Equal("رد شده", invs[80].ErpStatusDrift);
        Assert.Equal("در ERP پیدا نشد", invs[81].ErpStatusDrift);
        Assert.All(invs.Values, i => Assert.Equal(InvoiceStatuses.Active, i.Status));

        // فهرست فاکتورها علامت را نشان می‌دهد
        var json = System.Text.Json.JsonSerializer.Serialize(((Microsoft.AspNetCore.Mvc.OkObjectResult)await new InvoicesController(
            new InvoiceService(db, new NoStock()), _settings, db).List(null, null, null, null, null, CancellationToken.None)).Value);
        Assert.Contains("\"ErpStatusDrift\":\"رد شده\"", System.Text.RegularExpressions.Regex.Unescape(json));

        // برگشت به تأییدشده علامت را پاک می‌کند
        _erp.IssuanceDetails[80]!.Status = 2;
        await List(db);
        Assert.Null(db.Invoices.AsNoTracking().Single(i => i.ErpIssuanceId == 80).ErpStatusDrift);
    }

    // Method choice
    [Fact]
    public async Task MethodChoice_LastPurchasePrice_LinesPricedWithLastPrice()
    {
        _erp.Transfer(90, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4), (320, 1m, 1));
        using var db = new AppDbContext(_options);

        Assert.Equal(2333m, Assert.Single((await List(db, InvoiceMethods.Last)).Rows).Total);
        var issued = Assert.Single((await Service(db).IssueAsync(new[] { 90 }, InvoiceMethods.Last, "anbar")).Issued);
        var inv = await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync(i => i.Id == issued.InvoiceId);
        Assert.Equal(InvoiceMethods.Last, inv.Method);
        Assert.Equal(new[] { 1000m, 333m }, inv.Lines.OrderBy(l => l.RowNo).Select(l => l.UnitPrice));
        Assert.Equal(2333m, inv.Total);

        await Assert.ThrowsAsync<InvoiceException>(() => Service(db).ListAsync(Day, Day, "max"));
    }

    [Fact]
    public async Task InactiveBranch_Blocked_ErpDown_502()
    {
        using (var db0 = new AppDbContext(_options)) { db0.Branches.Single().IsActive = false; db0.SaveChanges(); }
        _erp.Transfer(95, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        Assert.Contains("غیرفعال", Assert.Single(Assert.Single((await List(db)).Rows).Reasons));

        _erp.IssuancesError = new ErpException("connection refused", 0, "");
        Assert.Equal(502, (await Assert.ThrowsAsync<InvoiceException>(() => List(db))).StatusCode);
    }

    // ---------------------------------------------------------------- nightly

    private (ServiceProvider Sp, NightlyPricingService Job) Nightly(PricingSettings settings, FakeRuns? runs = null)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<ISnapshotService, SnapshotService>();
        services.AddSingleton<ISettingsService>(new StubSettings(settings));
        services.AddSingleton<IErpClientFactory>(new StubFactory(_erp));
        services.AddScoped<ICentralStockService, NoStock>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<ITransferInvoiceService, TransferInvoiceService>();
        var sp = services.BuildServiceProvider();
        return (sp, new NightlyPricingService(sp.GetRequiredService<IServiceScopeFactory>(), runs ?? new FakeRuns(), NullLogger<NightlyPricingService>.Instance));
    }

    private static PricingSettings NightlySettings(bool autoIssue = true, string method = InvoiceMethods.Avg, DateOnly? autoFrom = null,
        bool noAutoFrom = false, bool nightlyEnabled = true) => new()
    {
        ErpUsername = "erp", ErpPasswordEncrypted = "x", NightlyEnabled = nightlyEnabled, NightlyTime = "00:00",
        ReferenceFacilityId = RefFacility, ReferenceFacilityTitle = "انبار مرکزی", TransferAutoIssue = autoIssue, TransferInvoiceMethod = method,
        TransferAutoIssueFrom = noAutoFrom ? null : autoFrom ?? Day
    };

    private static string IsoOf(DateOnly d) => d.ToString("yyyy-MM-dd");

    // Nightly on: after the snapshot step, yesterday's eligible transfers are invoiced as system; blocked remain pending
    [Fact]
    public async Task Nightly_AfterSnapshotStep_IssuesYesterdaysTransfersAsSystem_BlockedStayPending()
    {
        var today = TehranTime.Today();
        var yesterday = today.AddDays(-1);
        SaveSnapshot(yesterday);
        var iso = (DateOnly d) => d.ToString("yyyy-MM-dd");
        _erp.Transfer(100, iso(yesterday), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))
            .Transfer(101, iso(yesterday), Tajrish, "تجریش", RefFacility, 2, 7, (310, 1m, 4))   // بدون میانگین → مسدود
            .Transfer(102, iso(today), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));      // امروز → شبانه صادر نمی‌کند
        var runs = new FakeRuns();
        var (sp, job) = Nightly(NightlySettings(autoFrom: yesterday), runs);

        await job.TickAsync(CancellationToken.None);

        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, runs.Calls);
        Assert.True(db.PriceSnapshots.Any(s => s.PriceDate == today)); // snapshot امروز قبل از فاکتورها
        var inv = Assert.Single(db.Invoices.ToList());
        Assert.Equal(100, inv.ErpIssuanceId);
        Assert.Equal("system", inv.CreatedBy);
        Assert.Equal(InvoiceMethods.Avg, inv.Method);

        var rows = (await scope.ServiceProvider.GetRequiredService<ITransferInvoiceService>().ListAsync(yesterday, today, InvoiceMethods.Avg)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal(TransferStates.Blocked, rows[101].State);
        Assert.NotEmpty(rows[101].Reasons);
        Assert.Equal(TransferStates.Pending, rows[102].State);
    }

    [Fact]
    public async Task Nightly_UsesTransferMethodSetting()
    {
        _erp.Transfer(110, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (310, 1m, 4));
        var (sp, job) = Nightly(NightlySettings(method: InvoiceMethods.Last));
        await job.TransferStepAsync(Day.AddDays(1), NightlySettings(method: InvoiceMethods.Last), CancellationToken.None);
        using var scope = sp.CreateScope();
        Assert.Equal(2500m, Assert.Single(scope.ServiceProvider.GetRequiredService<AppDbContext>().Invoices.ToList()).Total);
    }

    // Nightly off (کلید خاموش، یا «صدور خودکار از تاریخ» خالی)
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task NightlyAutoIssueOff_OrNoFromDate_IssuesNothing_ReviewPageStillWorks(bool autoIssue, bool noAutoFrom)
    {
        _erp.Transfer(120, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        var settings = NightlySettings(autoIssue: autoIssue, noAutoFrom: noAutoFrom);
        var (sp, job) = Nightly(settings);

        await job.TransferStepAsync(Day.AddDays(1), settings, CancellationToken.None);
        await job.TickAsync(CancellationToken.None);

        using var db = new AppDbContext(_options);
        Assert.Empty(db.Invoices);
        Assert.Empty(_erp.IssuanceListCalls);
        Assert.Equal(TransferStates.Pending, Assert.Single((await List(db)).Rows).State);
        Assert.Single((await IssueAll(db)).Issued);
    }

    [Fact]
    public async Task Nightly_OnlyTransfersOnOrAfterAutoIssueFrom()
    {
        SaveSnapshot(Day.AddDays(-1));
        _erp.Transfer(130, IsoOf(Day.AddDays(-1)), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))   // قبل از تاریخ شروع
            .Transfer(131, IsoOf(Day), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);

        var r = await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg);
        Assert.Equal(131, Assert.Single(r.Issued).IssuanceId);
        // قبل‌تر فقط دستی
        Assert.Equal(TransferStates.Pending, (await List(db)).Rows.Single(x => x.IssuanceId == 130).State);
    }

    [Fact]
    public async Task Nightly_RangeCappedToLastMaxRangeDays()
    {
        _erp.Transfer(132, IsoOf(Day), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        // امروز خیلی بعد: پنجره‌ی ۹۳ روز آخر حواله‌ی Day را نمی‌گیرد، با وجود تاریخ شروع قدیمی‌تر
        var far = Day.AddDays(TransferInvoiceService.MaxRangeDays + 1);
        Assert.Empty((await Service(db).RunNightlyAsync(far, Day.AddDays(-30), InvoiceMethods.Avg)).Issued);
        // درست در لبه‌ی پنجره صادر می‌شود
        Assert.Single((await Service(db).RunNightlyAsync(Day.AddDays(TransferInvoiceService.MaxRangeDays), Day.AddDays(-30), InvoiceMethods.Avg)).Issued);
    }

    // HUMAN DECISION: nightly-after-cancel
    [Fact]
    public async Task Nightly_AfterCancel_NeverReissues()
    {
        var today = TehranTime.Today();
        var yesterday = today.AddDays(-1);
        SaveSnapshot(yesterday);
        _erp.Transfer(140, IsoOf(yesterday), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        var settings = NightlySettings(autoFrom: yesterday);

        var (sp1, job1) = Nightly(settings);
        await job1.TickAsync(CancellationToken.None);
        int id;
        using (var db = new AppDbContext(_options)) id = db.Invoices.Single().Id;
        using (var db = new AppDbContext(_options)) await new InvoiceService(db, new NoStock()).CancelAsync(id, "اشتباه", "fin");

        var (sp2, job2) = Nightly(settings); // نوبت بعدی (job جدید = روز جدید)
        await job2.TickAsync(CancellationToken.None);

        using var check = new AppDbContext(_options);
        Assert.Equal(1, check.Invoices.Count());
        Assert.Equal(0, check.Invoices.Count(i => i.Status == InvoiceStatuses.Active));
        Assert.Equal(TransferStates.Cancelled, Assert.Single((await Service(check).ListAsync(yesterday, yesterday, InvoiceMethods.Avg)).Rows).State);
    }

    // TickAsync: صدور حواله مستقل از «ذخیره‌ی خودکار شبانه»
    [Fact]
    public async Task Tick_SnapshotNightlyDisabled_TransferStepStillRuns()
    {
        var yesterday = TehranTime.Today().AddDays(-1);
        SaveSnapshot(yesterday);
        _erp.Transfer(150, IsoOf(yesterday), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        var runs = new FakeRuns();
        var (_, job) = Nightly(NightlySettings(autoFrom: yesterday, nightlyEnabled: false), runs);

        await job.TickAsync(CancellationToken.None);

        Assert.Equal(0, runs.Calls);
        using var db = new AppDbContext(_options);
        Assert.Equal(150, db.Invoices.Single().ErpIssuanceId);
        Assert.False(db.PriceSnapshots.Any(s => s.PriceDate == TehranTime.Today()));
    }

    [Fact]
    public async Task Tick_TodaysSnapshotAlreadyExists_SnapshotSkipped_TransferStepRuns()
    {
        var today = TehranTime.Today();
        var yesterday = today.AddDays(-1);
        SaveSnapshot(yesterday);
        SaveSnapshot(today);
        _erp.Transfer(151, IsoOf(yesterday), Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        var runs = new FakeRuns();
        var (_, job) = Nightly(NightlySettings(autoFrom: yesterday), runs);

        await job.TickAsync(CancellationToken.None);
        await job.TickAsync(CancellationToken.None); // هر دو مرحله روزی یک‌بار

        Assert.Equal(0, runs.Calls);
        using var db = new AppDbContext(_options);
        Assert.Equal(151, db.Invoices.Single().ErpIssuanceId);
        // هر مرحله روزی یک‌بار: انبار مرکزی یک خواندن؛ «انبار غذای پرسنلی» (پیش‌فرض ۴۵) دو خواندن:
        // ارسال به شعب + ملزومات مصرفی (هدف ۱۰ ثابت است، پس مصرف مرکز همیشه روشن است)
        Assert.Single(_erp.IssuanceListCalls, f => f == RefFacility);
        Assert.Equal(2, _erp.IssuanceListCalls.Count(f => f == PricingSettings.DefaultStaffMealFacilityId));
    }

    // ---------------------------------------------------------------- review fixes

    [Fact]
    public async Task Drift_OnlyForInvoicesOfCurrentReferenceFacility_AndListedRange()
    {
        _erp.Transfer(160, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        Assert.Single((await IssueAll(db)).Issued);
        Assert.Equal(RefFacility, db.Invoices.AsNoTracking().Single().ErpSourceFacilityId);

        // انبار مرکزی عوض شد: حواله‌های انبار قبلی «پیدا نشد» نمی‌شوند
        var other = new TransferInvoiceService(db, new StubSettings(new PricingSettings { ReferenceFacilityId = 2, ReferenceFacilityTitle = "انبار دیگر" }),
            new StubFactory(_erp), new InvoiceService(db, new NoStock()));
        await other.ListAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg);
        Assert.Null(db.Invoices.AsNoTracking().Single().ErpStatusDrift);

        // بازه‌ی دیگر: فاکتور بیرون از بازه دست نمی‌خورد
        _erp.Issuances[RefFacility].Clear();
        await Service(db).ListAsync(Day.AddDays(10), Day.AddDays(20), InvoiceMethods.Avg);
        Assert.Null(db.Invoices.AsNoTracking().Single().ErpStatusDrift);
        await List(db);
        Assert.Equal("در ERP پیدا نشد", db.Invoices.AsNoTracking().Single().ErpStatusDrift);
    }

    private sealed class ThrowingFirst : IInvoiceService
    {
        private readonly IInvoiceService _inner;
        private int _calls;
        public ThrowingFirst(IInvoiceService inner) => _inner = inner;
        public Task<Invoice> CreateFromTransferAsync(TransferInvoiceDraft draft, string createdBy, CancellationToken ct = default)
            => _calls++ == 0 ? throw new DbUpdateException("SqlException: deadlock") : _inner.CreateFromTransferAsync(draft, createdBy, ct);
        public Task<Invoice> CreateAsync(CreateInvoiceRequest request, string createdBy, CancellationToken ct = default) => _inner.CreateAsync(request, createdBy, ct);
        public Task<Invoice> CancelAsync(int id, string? reason, string cancelledBy, CancellationToken ct = default) => _inner.CancelAsync(id, reason, cancelledBy, ct);
        public Task<Invoice?> GetAsync(int id, CancellationToken ct = default) => _inner.GetAsync(id, ct);
        public IQueryable<Invoice> Query(InvoiceFilter filter) => _inner.Query(filter);
        public Task<PickerResult> PickerAsync(DateOnly sendDate, DateOnly priceDate, string method, CancellationToken ct = default) => _inner.PickerAsync(sendDate, priceDate, method, ct);
    }

    [Fact]
    public async Task IssueRows_NonInvoiceException_SkippedWithPersianReason_BatchContinues()
    {
        _erp.Transfer(170, "2026-10-01", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))
            .Transfer(171, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        SaveSnapshot(new DateOnly(2026, 10, 1));
        using var db = new AppDbContext(_options);
        var svc = new TransferInvoiceService(db, _settings, new StubFactory(_erp),
            new ThrowingFirst(new InvoiceService(db, new NoStock()) { Today = () => IssueDate }));

        var r = await svc.IssueRangeAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, "anbar");

        var skipped = Assert.Single(r.Skipped);
        Assert.Equal(170, skipped.IssuanceId);
        Assert.Contains("ذخیره‌ی فاکتور این حواله ناموفق بود", skipped.Reason);
        Assert.Equal(171, Assert.Single(r.Issued).IssuanceId);
    }

    // (b) 409 درون SaveWithNumberAsync: فاکتور فعال رقیب با همان ErpIssuanceId بین شماره و درج
    [Fact]
    public async Task ConcurrentIssue_SameIssuance_UniqueIndex409_OneActive_ReportedSkipped()
    {
        _erp.Transfer(180, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        var invoices = new InvoiceService(db, new NoStock()) { Today = () => IssueDate };
        invoices.BeforeInsertForTest = async _ =>
        {
            using var other = new AppDbContext(_options);
            other.Invoices.Add(new Invoice
            {
                Number = "COMPETITOR-1", IssueDate = IssueDate, SendDate = Day, BranchId = _branchId, BranchTitle = "x", PriceDate = Day,
                Method = InvoiceMethods.Avg, Status = InvoiceStatuses.Active, Source = InvoiceSources.Transfer, ErpIssuanceId = 180, ErpSourceFacilityId = RefFacility
            });
            await other.SaveChangesAsync();
        };
        var svc = new TransferInvoiceService(db, _settings, new StubFactory(_erp), invoices);

        var r = await svc.IssueAsync(new[] { 180 }, InvoiceMethods.Avg, "anbar");

        Assert.Empty(r.Issued);
        Assert.Contains("هم‌زمان فاکتور فعال گرفت", Assert.Single(r.Skipped).Reason);
        using var check = new AppDbContext(_options);
        Assert.Equal("COMPETITOR-1", check.Invoices.Single(i => i.ErpIssuanceId == 180 && i.Status == InvoiceStatuses.Active).Number);
        Assert.Empty(check.InvoiceLines);
    }

    [Fact]
    public async Task IssueIds_CappedAt500_Persian400()
    {
        using var db = new AppDbContext(_options);
        var ex = await Assert.ThrowsAsync<InvoiceException>(() =>
            Service(db).IssueAsync(Enumerable.Range(1, TransferInvoiceService.MaxIssueIds + 1).ToList(), InvoiceMethods.Avg, "anbar"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("حداکثر 500", ex.Message);
        Assert.Empty(_erp.IssuanceListCalls);
    }

    // (c) جزئیات فاکتور حواله
    [Fact]
    public async Task InvoiceDetailJson_TransferInvoice_HasSourceRefAndPriceWarning()
    {
        _erp.Transfer(190, "2026-10-03", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        var issued = Assert.Single((await IssueAll(db)).Issued);
        var inv = await new InvoiceService(db, new NoStock()).GetAsync(issued.InvoiceId);

        using var doc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(InvoicesController.Detail(inv!)));
        var root = doc.RootElement;
        Assert.Equal("transfer", root.GetProperty("Source").GetString());
        Assert.Equal("حواله", root.GetProperty("sourceLabel").GetString());
        Assert.Equal("1405-REF-00190", root.GetProperty("ErpReferenceNo").GetString());
        Assert.Equal("قیمت روز حواله ذخیره نشده؛ از 1405/07/10 استفاده شد", root.GetProperty("PriceWarning").GetString());
        Assert.Equal(190, root.GetProperty("ErpIssuanceId").GetInt32());
    }

    [Fact]
    public async Task ErpReader_Issuances_BadJsonFields_Map422_NotUnhandled()
    {
        var reader = new ErpReader(new StubClient(p => p.StartsWith("issuances/")
            ? "{\"succeeded\":true,\"result\":{\"id\":18,\"purpose\":7,\"status\":2,\"items\":[{\"productFeatureApplicabilityId\":300,\"qty\":\"abc\",\"unitId\":4}]}}"
            : "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":18,\"purpose\":null,\"status\":2}]}}"));

        var ex = await Assert.ThrowsAsync<ErpException>(() => reader.GetIssuancesAsync(1));
        Assert.Equal(422, ex.StatusCode);
        Assert.Null(await reader.GetIssuanceAsync(18)); // غیرکلی → null → حواله مسدود «جزئیات خوانده نشد»

        // در سرویس: 502 با پیام فارسی (نه 500)
        var bad = new BadListReader();
        using var db = new AppDbContext(_options);
        var svc = new TransferInvoiceService(db, _settings, new StubFactory(bad), new InvoiceService(db, new NoStock()));
        Assert.Equal(502, (await Assert.ThrowsAsync<InvoiceException>(() => svc.ListAsync(Day, Day, InvoiceMethods.Avg))).StatusCode);
    }

    private sealed class BadListReader : IErpReader
    {
        private readonly ErpReader _r = new(new StubClient(_ => "{\"succeeded\":true,\"result\":{\"items\":[{\"id\":\"x\"}]}}"));
        public Task<List<ErpIssuanceHeader>> GetIssuancesAsync(int facilityId, CancellationToken ct = default) => _r.GetIssuancesAsync(facilityId, ct);
        public Task<ErpIssuance?> GetIssuanceAsync(int issuanceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpProduct>> GetProductsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpPfa>> GetPfasAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpBom>> GetBomsAsync(DateOnly date, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpFacility>> GetFacilitiesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpFinancialPeriod>> GetFinancialPeriodsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<decimal?> GetLastPurchasePriceAsync(int pfaId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpKardexItem>> GetKardexAsync(int periodId, int facilityId, int productId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpKardexSummary>?> GetKardexSummaryAsync(int periodId, int facilityId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpInventoryItem>?> GetInventoryItemsAsync(int facilityId, DateOnly date, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<decimal?> GetConversionRateAsync(int fromUnitId, int toUnitId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpIngredient>?> GetBomIngredientsAsync(int pfaId, DateOnly date, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpPurchaseInvoiceHeader>> GetPurchaseInvoicesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ErpPurchaseInvoice?> GetPurchaseInvoiceAsync(int invoiceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int?> GetInventoryItemIdAsync(int facilityId, int pfaId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<ErpInventoryTransaction>?> GetInventoryItemTransactionsAsync(int inventoryItemId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    // ---------------------------------------------------------------- roles, reader, settings

    [Theory]
    [InlineData(Roles.Viewer, 403)]
    [InlineData(Roles.Warehouse, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Admin, 200)]
    [InlineData(null, 401)]
    public async Task RoleFilter_TransferEndpoints(string? role, int expected)
    {
        var c = typeof(TransfersController);
        Assert.Equal(expected, await PlatformMatrixTests.StatusFor(c, nameof(TransfersController.List), role));
        Assert.Equal(expected, await PlatformMatrixTests.StatusFor(c, nameof(TransfersController.Issue), role));
        Assert.Equal(expected, await PlatformMatrixTests.StatusFor(c, nameof(TransfersController.IssueAll), role));
        // تنظیمات (و دو تنظیم جدید) فقط Admin
        Assert.Equal(role == null ? 401 : role == Roles.Admin ? 200 : 403,
            await PlatformMatrixTests.StatusFor(typeof(SettingsController), nameof(SettingsController.Save), role));
    }

    [Fact]
    public void Controller_RangeValidation()
    {
        Assert.Throws<InvoiceException>(() => TransfersController.Range("2026-10-05", "2026-10-01"));
        Assert.Throws<InvoiceException>(() => TransfersController.Range("2026-01-01", "2026-12-01"));
        Assert.Throws<InvoiceException>(() => TransfersController.Range("bad", "2026-10-01"));
        Assert.Equal((Day, Day), TransfersController.Range("2026-10-02", "2026-10-02"));
    }

    [Fact]
    public async Task ErpReader_Issuances_RealShape_PagedListAndDetail()
    {
        var paths = new List<string>();
        var reader = new ErpReader(new StubClient(p =>
        {
            paths.Add(p);
            if (p.StartsWith("issuances/18"))
                return "{\"succeeded\":true,\"result\":{\"id\":18,\"referenceNo\":\"1405-01-02-0000003\",\"occuredOn\":\"2026-03-22T08:00:00\",\"status\":2,\"statusName\":\"تایید شده\",\"purpose\":7,\"purposeTitle\":\"انتقال\",\"destinationFacilityId\":40,\"destinationFacilityTitle\":\"جمسنتر\"," +
                       "\"items\":[{\"productFeatureApplicabilityId\":300,\"productFeatureApplicabilityTitle\":\"چلو مرغ\",\"qty\":\"2.5\",\"unitId\":4,\"unitTitle\":\"پرس\",\"unitPrice\":\"0\",\"rowNo\":1}]}}";
            if (p.StartsWith("issuances/99")) throw new ErpException("nf", 404, "");
            return "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":18,\"referenceNo\":\"1405-01-02-0000003\",\"occuredOn\":\"2026-03-22T08:00:00\",\"status\":2,\"statusName\":\"تایید شده\",\"purpose\":7,\"purposeTitle\":\"انتقال\",\"destinationFacilityId\":40,\"destinationFacilityTitle\":\"جمسنتر\",\"description\":null}]}}";
        }));

        var h = Assert.Single(await reader.GetIssuancesAsync(1));
        Assert.Equal("issuances?FacilityId=1&PageNo=1&PageSize=500", paths[0]);
        Assert.Equal((18, 7, 2, 40), (h.Id, h.Purpose, h.Status, h.DestinationFacilityId));
        Assert.Equal("1405-01-02-0000003", h.ReferenceNo);

        var d = await reader.GetIssuanceAsync(18);
        var item = Assert.Single(d!.Items!);
        Assert.Equal(2.5m, item.Qty); // qty رشته‌ای ERP
        Assert.Equal((300, 4, 1), (item.ProductFeatureApplicabilityId, item.UnitId, item.RowNo));
        Assert.Null(await reader.GetIssuanceAsync(99));
    }

    [Fact]
    public async Task Settings_TransferDefaults_RoundTrip_NullKeepsPrevious_InvalidRejected()
    {
        using var db = new AppDbContext(_options);
        var svc = new SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        var s = await svc.GetAsync();
        Assert.True(s.TransferAutoIssue);
        Assert.Equal(InvoiceMethods.Avg, s.TransferInvoiceMethod);

        SettingsUpdateRequest Req(bool? auto, string? method) => new()
        {
            ErpBaseUrl = "", TypeRaw = "1", TypeSemi = "2", TypeFinal = "3", NightlyTime = "06:00",
            TransferAutoIssue = auto, TransferInvoiceMethod = method
        };
        Assert.Null(await svc.SaveAsync(Req(false, InvoiceMethods.Last), "admin"));
        Assert.Equal((false, InvoiceMethods.Last), ((await svc.GetAsync()).TransferAutoIssue, (await svc.GetAsync()).TransferInvoiceMethod));
        Assert.Null(await svc.SaveAsync(Req(null, null), "admin"));
        Assert.Equal((false, InvoiceMethods.Last), ((await svc.GetAsync()).TransferAutoIssue, (await svc.GetAsync()).TransferInvoiceMethod));
        Assert.NotNull(await svc.SaveAsync(Req(true, "max"), "admin"));
        var ui = await svc.GetForUiAsync();
        Assert.False(ui.TransferAutoIssue);
        Assert.Equal(InvoiceMethods.Last, ui.TransferInvoiceMethod);

        // «صدور خودکار از تاریخ»: پیش‌فرض خالی (بدون صدور خودکار)، null = حفظ، "" = پاک، نامعتبر = خطا
        Assert.Null(s.TransferAutoIssueFrom);
        Assert.False(s.TransferAutoIssueActive);
        Assert.Null(ui.TransferAutoIssueFrom);
        var withFrom = Req(true, InvoiceMethods.Avg); withFrom.TransferAutoIssueFrom = "2026-10-01";
        Assert.Null(await svc.SaveAsync(withFrom, "admin"));
        Assert.Equal(new DateOnly(2026, 10, 1), (await svc.GetAsync()).TransferAutoIssueFrom);
        Assert.True((await svc.GetAsync()).TransferAutoIssueActive);
        Assert.Equal("2026-10-01", (await svc.GetForUiAsync()).TransferAutoIssueFrom);
        Assert.Null(await svc.SaveAsync(Req(null, null), "admin"));
        Assert.Equal(new DateOnly(2026, 10, 1), (await svc.GetAsync()).TransferAutoIssueFrom);
        var bad = Req(null, null); bad.TransferAutoIssueFrom = "1405/07/09";
        Assert.NotNull(await svc.SaveAsync(bad, "admin"));
        var clear = Req(null, null); clear.TransferAutoIssueFrom = "";
        Assert.Null(await svc.SaveAsync(clear, "admin"));
        Assert.Null((await svc.GetAsync()).TransferAutoIssueFrom);
    }

    [Fact]
    public async Task ManualInvoice_SourceManual_ExcelHasSourceAndErpRefColumns()
    {
        _erp.Transfer(130, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        await IssueAll(db);
        var stock = new ManualStock();
        await new InvoiceService(db, stock) { Today = () => IssueDate }.CreateAsync(new CreateInvoiceRequest
        {
            BranchId = _branchId, SendDate = "2026-10-02", PriceDate = "2026-10-02", Method = InvoiceMethods.Last,
            Lines = new() { new CreateInvoiceLine { PfaId = 300, Qty = 1 } }
        }, "anbar");

        var all = await db.Invoices.Include(i => i.Lines).AsNoTracking().OrderBy(i => i.Number).ToListAsync();
        Assert.Equal(new[] { InvoiceSources.Transfer, InvoiceSources.Manual }, all.Select(i => i.Source));
        Assert.Null(all[1].ErpIssuanceId);

        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(ExcelExportService.BuildInvoices(all, "ریال")));
        var sum = wb.Worksheet("خلاصه فاکتورها");
        Assert.Equal("منبع", sum.Cell(1, 15).GetString());
        Assert.Equal("حواله", sum.Cell(2, 15).GetString());
        Assert.Equal("1405-REF-00130", sum.Cell(2, 16).GetString());
        Assert.Equal("دستی", sum.Cell(3, 15).GetString());
        Assert.Equal("1405-REF-00130", wb.Worksheet("اقلام").Cell(2, 19).GetString());
    }

    private sealed class ManualStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => Task.FromResult(new CentralStock());
    }

    private sealed class FakeRuns : IPricingRunService
    {
        public int Calls;
        public PricingRun Start(DateOnly date, string startedBy) => throw new NotSupportedException();
        public PricingRun? Get(Guid id) => null;
        public Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            Calls++;
            var result = new PricingRunResult
            {
                Date = date,
                Rows = { new PricedRow { PfaId = 300, ProductId = 30, Code = "F-301", Title = "چلو مرغ", Kind = ProductKinds.Final, LastPrice = 1000, AvgPrice = 900, Detail = new CostNode() } }
            };
            return Task.FromResult((result, new SnapshotMeta { Source = source, CreatedBy = createdBy }));
        }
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
