using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-consolidated-invoices.md: «فاکتور تجمیعی» روزانه/هفتگی از فاکتورهای فعال یک شعبه و یک نوع.
/// یک تست به ازای هر ردیف جدول I/O (به‌اضافه‌ی نقش‌ها، اکسل، UI و برابری گزارش‌ها).
/// </summary>
public class ConsolidatedInvoiceTests : IDisposable
{
    /// <summary>سه‌شنبه ۱۴۰۵/۰۸/۱۹</summary>
    private static readonly DateOnly Day = new(2026, 11, 10);

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());
    private readonly int _t, _v;
    private int _seq;

    public ConsolidatedInvoiceTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        var t = new Branch { Title = "شعبه تجریش", ErpFacilityId = 11, IsActive = true };
        var v = new Branch { Title = "شعبه ونک", ErpFacilityId = 12, IsActive = true };
        db.Branches.AddRange(t, v);
        db.SaveChanges();
        _t = t.Id; _v = v.Id;
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    private ConsolidatedInvoiceService Svc(AppDbContext db) => new(db) { Today = () => Day };

    private static (int Pfa, string Unit, decimal Qty, decimal Price) L(int pfa, decimal qty, decimal price, string unit = "کیلوگرم") => (pfa, unit, qty, price);

    private Invoice Inv(int branch, DateOnly send, string kind = InvoiceKinds.Goods, string status = InvoiceStatuses.Active,
        params (int Pfa, string Unit, decimal Qty, decimal Price)[] lines)
    {
        using var db = Db();
        if (lines.Length == 0) lines = new[] { L(300, 1, 1000) };
        var n = ++_seq;
        var inv = new Invoice
        {
            Number = (kind == InvoiceKinds.StaffMeal ? "SM-" : "") + "0508" + (10 + n).ToString(CultureInfo.InvariantCulture) + "-" + n.ToString("000", CultureInfo.InvariantCulture),
            IssueDate = send, SendDate = send, BranchId = branch, BranchTitle = branch == _t ? "شعبه تجریش" : "شعبه ونک",
            PriceSnapshotId = 1, PriceDate = send, Method = InvoiceMethods.Avg, Status = status, Kind = kind, CreatedBy = "wh",
            Source = InvoiceSources.Transfer, ErpReferenceNo = "1405-08-" + n,
            Lines = lines.Select((l, i) => new InvoiceLine
            {
                RowNo = i + 1, PfaId = l.Pfa, Code = "C" + l.Pfa, Title = "کالا " + l.Pfa, Kind = "raw", Unit = l.Unit, Qty = l.Qty,
                BaseUnitPrice = l.Price, MarkupPct = 0, UnitPrice = l.Price, LineTotal = Math.Round(l.Qty * l.Price, 0, MidpointRounding.AwayFromZero)
            }).ToList()
        };
        inv.Total = inv.Lines.Sum(x => x.LineTotal);
        db.Invoices.Add(inv);
        db.SaveChanges();
        return inv;
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private CreateConsolidatedInvoiceRequest Req(DateOnly date, string period = ConsolidatedPeriodTypes.Day, string kind = InvoiceKinds.Goods, int? branch = null, List<int>? ids = null)
        => new() { BranchId = branch ?? _t, Kind = kind, PeriodType = period, Date = Iso(date), InvoiceIds = ids };

    private static T WithUser<T>(T controller, string role) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = role.ToLowerInvariant(), Role = role };
        return controller;
    }

    private static JsonElement Json(IActionResult result)
        => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    // Daily
    [Fact]
    public async Task Daily_ThreeActive_PreviewAndIssue_MergedLines_TotalIsSum_OriginalsUnchangedAndLabelled()
    {
        var a = Inv(_t, Day, lines: new[] { L(300, 2, 100), L(310, 1, 50) });
        var b = Inv(_t, Day, lines: new[] { L(300, 3, 100) });
        var c = Inv(_t, Day, lines: new[] { L(320, 1.5m, 40) });
        Inv(_t, Day, status: InvoiceStatuses.Cancelled);          // باطل: هرگز
        Inv(_t, Day, kind: InvoiceKinds.StaffMeal);                // نوع دیگر
        Inv(_v, Day);                                              // شعبه‌ی دیگر
        Inv(_t, Day.AddDays(1));                                   // روز دیگر

        using var db = Db();
        var svc = Svc(db);
        var p = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day));
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, p.Invoices.Select(i => i.Id));
        Assert.All(p.Invoices, i => Assert.True(i.Selectable));
        Assert.Equal(Day, p.From); Assert.Equal(Day, p.To);

        var cj = await svc.CreateAsync(Req(Day), "fin");
        Assert.Equal("TJ-050819-001", cj.Number);
        Assert.Equal(a.Total + b.Total + c.Total, cj.Total);
        Assert.Equal(3, cj.InvoiceCount);
        Assert.Equal(3, cj.Lines.Count); // 300 (۲+۳)، 310، 320
        var l300 = cj.Lines.Single(l => l.PfaId == 300);
        Assert.Equal(5m, l300.Qty); Assert.Equal(500m, l300.LineTotal); Assert.Equal(1, l300.RowNo);
        Assert.Equal(new[] { a.Number, b.Number, c.Number }, cj.Members.Select(m => m.InvoiceNumber));

        // فاکتورهای مبدأ: فعال و بدون تغییر
        db.ChangeTracker.Clear();
        var originals = await db.Invoices.AsNoTracking().Where(i => i.Id == a.Id || i.Id == b.Id || i.Id == c.Id).ToListAsync();
        Assert.All(originals, i => Assert.Equal(InvoiceStatuses.Active, i.Status));
        Assert.Equal(a.Total, originals.Single(i => i.Id == a.Id).Total);
        Assert.Equal(a.Number, originals.Single(i => i.Id == a.Id).Number);

        // فهرست فاکتورها: «تجمیع‌شده در TJ-…» (فیلد افزودنی consolidatedNumber)
        var settings = new SettingsService(db, _protector);
        var list = Json(await WithUser(new InvoicesController(new InvoiceService(db, null!), settings, db), Roles.Finance)
            .List(Iso(Day), Iso(Day), null, null, null, default));
        var rows = list.GetProperty("rows").EnumerateArray().ToList();
        foreach (var id in new[] { a.Id, b.Id, c.Id })
            Assert.Equal("TJ-050819-001", rows.Single(r => r.GetProperty("id").GetInt32() == id).GetProperty("consolidatedNumber").GetString());
        Assert.All(rows.Where(r => r.GetProperty("id").GetInt32() is var id && id != a.Id && id != b.Id && id != c.Id),
            r => Assert.Equal(JsonValueKind.Null, r.GetProperty("consolidatedNumber").ValueKind));
    }

    // Weekly
    [Fact]
    public async Task Weekly_SaturdayToFridayJalaliWeek()
    {
        // ۱۴۰۵/۰۸/۱۶ شنبه (2026-11-07) تا ۱۴۰۵/۰۸/۲۲ جمعه (2026-11-13)
        var sat = new DateOnly(2026, 11, 7);
        var fri = new DateOnly(2026, 11, 13);
        Assert.Equal(DayOfWeek.Saturday, sat.DayOfWeek);
        var inSat = Inv(_t, sat);
        var inFri = Inv(_t, fri);
        Inv(_t, sat.AddDays(-1)); // جمعه‌ی هفته‌ی قبل
        Inv(_t, fri.AddDays(1));  // شنبه‌ی هفته‌ی بعد

        using var db = Db();
        var svc = Svc(db);
        foreach (var d in new[] { sat, new DateOnly(2026, 11, 8), Day, fri })
        {
            var p = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Week, Iso(d));
            Assert.Equal(sat, p.From); Assert.Equal(fri, p.To);
            Assert.Equal(new[] { inSat.Id, inFri.Id }, p.Invoices.Select(i => i.Id));
        }
        var cj = await svc.CreateAsync(Req(new DateOnly(2026, 11, 8), ConsolidatedPeriodTypes.Week), "fin");
        Assert.Equal(ConsolidatedPeriodTypes.Week, cj.PeriodType);
        Assert.Equal("1405/08/16", NSShemroonPricingApp.Application.Common.TehranTime.ToJalali(cj.PeriodFrom));
        Assert.Equal("1405/08/22", NSShemroonPricingApp.Application.Common.TehranTime.ToJalali(cj.PeriodTo));
        Assert.Equal(inSat.Total + inFri.Total, cj.Total);
    }

    [Theory]
    [InlineData("2026-11-14", "1405/08/01", "1405/08/30")] // آبان ۱۴۰۵ (۳۰ روزه)
    [InlineData("2026-09-22", "1405/06/01", "1405/06/31")] // آخرین روز شهریور (۳۱ روزه)
    [InlineData("2025-03-20", "1403/12/01", "1403/12/30")] // اسفند کبیسه‌ی ۱۴۰۳
    public void Monthly_PeriodIsWholeJalaliMonth(string iso, string fromJ, string toJ)
    {
        var (from, to) = ConsolidatedInvoiceService.PeriodOf(ConsolidatedPeriodTypes.Month, DateOnly.Parse(iso));
        Assert.Equal(fromJ, NSShemroonPricingApp.Application.Common.TehranTime.ToJalali(from));
        Assert.Equal(toJ, NSShemroonPricingApp.Application.Common.TehranTime.ToJalali(to));
    }

    [Fact]
    public async Task Monthly_GathersWholeJalaliMonth_AndIssues()
    {
        var first = new DateOnly(2026, 10, 23); // ۱۴۰۵/۰۸/۰۱
        var last = new DateOnly(2026, 11, 21);  // ۱۴۰۵/۰۸/۳۰
        var a = Inv(_t, first);
        var b = Inv(_t, last);
        Inv(_t, first.AddDays(-1)); // ۳۱ مهر
        Inv(_t, last.AddDays(1));   // ۱ آذر

        using var db = Db();
        var svc = Svc(db);
        var p = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Month, Iso(new DateOnly(2026, 11, 5)));
        Assert.Equal(first, p.From); Assert.Equal(last, p.To);
        Assert.Equal(new[] { a.Id, b.Id }, p.Invoices.Select(i => i.Id));
        var cj = await svc.CreateAsync(Req(new DateOnly(2026, 11, 5), ConsolidatedPeriodTypes.Month), "fin");
        Assert.Equal(ConsolidatedPeriodTypes.Month, cj.PeriodType);
        Assert.Equal("ماهانه", ConsolidatedPeriodTypes.Label(cj.PeriodType));
        Assert.Equal(a.Total + b.Total, cj.Total);
    }

    // Same item twice / Different price / different unit
    [Fact]
    public void MergeLines_SameItemSamePriceOneRow_DifferentPriceOrUnitSeparateRows_MarkupKeptOnlyWhenUniform()
    {
        var x1 = new Invoice { Lines = { new InvoiceLine { RowNo = 1, PfaId = 1, Unit = "kg", Qty = 2, UnitPrice = 100, LineTotal = 200, BaseUnitPrice = 100, MarkupPct = 0 } } };
        var x2 = new Invoice { Lines = { new InvoiceLine { RowNo = 1, PfaId = 1, Unit = "kg", Qty = 3, UnitPrice = 100, LineTotal = 300, BaseUnitPrice = 100, MarkupPct = 0 } } };
        var one = ConsolidatedInvoiceService.MergeLines(new[] { x1, x2 });
        var row = Assert.Single(one);
        Assert.Equal(5m, row.Qty); Assert.Equal(500m, row.LineTotal); Assert.Equal(100m, row.UnitPrice);
        Assert.Equal(100m, row.BaseUnitPrice); Assert.Equal(0m, row.MarkupPct);

        var x3 = new Invoice { Lines = { new InvoiceLine { RowNo = 1, PfaId = 1, Unit = "kg", Qty = 1, UnitPrice = 110, LineTotal = 110 } } };
        var x4 = new Invoice { Lines = { new InvoiceLine { RowNo = 1, PfaId = 1, Unit = "g", Qty = 1, UnitPrice = 100, LineTotal = 100 } } };
        var many = ConsolidatedInvoiceService.MergeLines(new[] { x1, x3, x4 });
        Assert.Equal(3, many.Count);
        Assert.Equal(new[] { 1, 2, 3 }, many.Select(l => l.RowNo));
        Assert.Equal(new[] { 100m, 110m, 100m }, many.Select(l => l.UnitPrice));

        // همان بهای نهایی ولی بهای پایه/٪ افزایش متفاوت: یک ردیف، مقادیر داخلی null («متفاوت»)
        var y = new Invoice { Lines = { new InvoiceLine { RowNo = 1, PfaId = 1, Unit = "kg", Qty = 1, UnitPrice = 100, LineTotal = 100, BaseUnitPrice = 80, MarkupPct = 25 } } };
        var mixed = Assert.Single(ConsolidatedInvoiceService.MergeLines(new[] { x1, y }));
        Assert.Null(mixed.BaseUnitPrice); Assert.Null(mixed.MarkupPct);
        Assert.Equal(300m, mixed.LineTotal);
    }

    [Fact]
    public async Task DifferentPrice_TwoRowsInIssuedInvoice()
    {
        Inv(_t, Day, lines: new[] { L(300, 1, 100) });
        Inv(_t, Day, lines: new[] { L(300, 1, 110) });
        using var db = Db();
        var cj = await Svc(db).CreateAsync(Req(Day), "fin");
        Assert.Equal(new[] { 100m, 110m }, cj.Lines.OrderBy(l => l.RowNo).Select(l => l.UnitPrice));
        Assert.Equal(210m, cj.Total);
    }

    // Untick
    [Fact]
    public async Task Untick_BuiltFromSelected_UntickedStaysFree()
    {
        var a = Inv(_t, Day); var b = Inv(_t, Day); var c = Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        var cj = await svc.CreateAsync(Req(Day, ids: new List<int> { a.Id, c.Id }), "fin");
        Assert.Equal(2, cj.InvoiceCount);
        Assert.Equal(a.Total + c.Total, cj.Total);

        var p = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day));
        Assert.True(p.Invoices.Single(i => i.Id == b.Id).Selectable);
        Assert.False(p.Invoices.Single(i => i.Id == a.Id).Selectable);

        var second = await svc.CreateAsync(Req(Day), "fin"); // بدون فهرست: فقط آزادها
        Assert.Equal("TJ-050819-002", second.Number);
        Assert.Equal(new[] { b.Id }, second.Members.Select(m => m.InvoiceId));
    }

    // Already consolidated
    [Fact]
    public async Task AlreadyConsolidated_PreviewGreyedWithNumber_CreateIs409()
    {
        var a = Inv(_t, Day); var b = Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        var first = await svc.CreateAsync(Req(Day, ids: new List<int> { a.Id }), "fin");

        var p = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day));
        var taken = p.Invoices.Single(i => i.Id == a.Id);
        Assert.False(taken.Selectable);
        Assert.Equal(first.Number, taken.ConsolidatedNumber);

        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ids: new List<int> { a.Id, b.Id }), "fin"));
        Assert.Equal(409, ex.StatusCode);
        Assert.Contains(first.Number, ex.Message);
        Assert.Single(db.ConsolidatedInvoices.AsNoTracking().ToList());
    }

    // Concurrency: two users consolidating the same invoice → the second gets 409
    [Fact]
    public async Task Concurrent_SameInvoice_SecondGets409_ByActiveMemberIndex()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        var raced = false;
        svc.BeforeInsertForTest = async _ =>
        {
            if (raced) return;
            raced = true;
            using var other = Db();
            await Svc(other).CreateAsync(Req(Day), "other"); // هم‌زمان، همان فاکتور (شماره ۰۰۱)
        };
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day), "fin"));
        Assert.Equal(409, ex.StatusCode);
        using var check = Db();
        var only = Assert.Single(check.ConsolidatedInvoices.Include(c => c.Members).ToList());
        Assert.Equal("other", only.CreatedBy);
        Assert.Equal(a.Id, Assert.Single(only.Members).InvoiceId);
    }

    [Fact]
    public async Task ActiveMemberIndex_RejectsSecondActiveRowAtDatabaseLevel()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        await Svc(db).CreateAsync(Req(Day), "fin");
        db.ConsolidatedInvoices.Add(new ConsolidatedInvoice
        {
            Number = "TJ-X", BranchId = _t, Kind = InvoiceKinds.Goods, PeriodType = ConsolidatedPeriodTypes.Day, Status = InvoiceStatuses.Active,
            Members = { new ConsolidatedInvoiceMember { InvoiceId = a.Id, InvoiceNumber = a.Number, IsActive = true } }
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // Nothing to merge
    [Fact]
    public async Task NothingToMerge_Is400()
    {
        Inv(_t, Day, status: InvoiceStatuses.Cancelled);
        using var db = Db();
        var svc = Svc(db);
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day), "fin"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(ConsolidatedInvoiceService.NothingToMergeMessage, ex.Message);

        // همه قبلاً تجمیع شده‌اند → همان 400
        Inv(_t, Day);
        await svc.CreateAsync(Req(Day), "fin");
        ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day), "fin"));
        Assert.Equal(400, ex.StatusCode);
        // تیک همه برداشته شد
        ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ids: new List<int>()), "fin"));
        Assert.Equal(400, ex.StatusCode);

        // از کنترلر: 400 با همان پیام
        var c = WithUser(new ConsolidatedInvoicesController(svc, new SettingsService(db, _protector)), Roles.Finance);
        var r = Assert.IsType<ObjectResult>(await c.Create(Req(Day.AddDays(3)), default));
        Assert.Equal(400, r.StatusCode);
    }

    // Never mix branches or kinds; never include cancelled; center_consumption is not a consolidated kind
    [Fact]
    public async Task OtherBranchKindOrCancelledInvoice_Is400_AndInvalidInputs400()
    {
        var mine = Inv(_t, Day);
        var otherBranch = Inv(_v, Day);
        var staff = Inv(_t, Day, kind: InvoiceKinds.StaffMeal);
        var cancelled = Inv(_t, Day, status: InvoiceStatuses.Cancelled);
        using var db = Db();
        var svc = Svc(db);
        foreach (var bad in new[] { otherBranch.Id, staff.Id, cancelled.Id, 0, 99999 })
        {
            var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ids: new List<int> { mine.Id, bad }), "fin"));
            Assert.Equal(400, ex.StatusCode);
        }
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, kind: InvoiceKinds.CenterConsumption), "fin"))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, period: "year"), "fin"))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(new CreateConsolidatedInvoiceRequest { BranchId = _t, Kind = "goods", PeriodType = "day", Date = "1405/08/19" }, "fin"))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, branch: 999), "fin"))).StatusCode);
        Assert.Empty(db.ConsolidatedInvoices.AsNoTracking().ToList());

        // غذای پرسنلی: سند جدا با عنوان خودش
        var sm = await svc.CreateAsync(Req(Day, kind: InvoiceKinds.StaffMeal), "fin");
        Assert.Equal(new[] { staff.Id }, sm.Members.Select(m => m.InvoiceId));
        Assert.Equal("فاکتور تجمیعی غذای پرسنلی", ExcelExportService.ConsolidatedTitle(sm.Kind));
    }

    // Cancel consolidated
    [Fact]
    public async Task Cancel_StatusCancelled_InvoicesFreeAgain_SecondCancel409()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        var cj = await svc.CreateAsync(Req(Day), "fin");

        var cancelled = await svc.CancelAsync(cj.Id, "اشتباه", "admin");
        Assert.Equal(InvoiceStatuses.Cancelled, cancelled.Status);
        Assert.Equal("admin", cancelled.CancelledBy);
        Assert.Equal("اشتباه", cancelled.CancelReason);
        Assert.All(cancelled.Members, m => Assert.False(m.IsActive));

        // فهرست فاکتورها: فاکتور آزادشده بدون نشان
        async Task<JsonElement> Row()
        {
            var list = Json(await WithUser(new InvoicesController(new InvoiceService(db, null!), new SettingsService(db, _protector), db, svc), Roles.Finance)
                .List(Iso(Day), Iso(Day), null, null, null, default));
            return list.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("id").GetInt32() == a.Id);
        }
        var freed = await Row();
        Assert.Equal(JsonValueKind.Null, freed.GetProperty("consolidatedNumber").ValueKind);
        Assert.Equal(JsonValueKind.Null, freed.GetProperty("consolidatedId").ValueKind);

        var p = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day));
        Assert.True(Assert.Single(p.Invoices).Selectable);
        var again = await svc.CreateAsync(Req(Day), "fin");
        Assert.Equal("TJ-050819-002", again.Number); // شماره‌ی باطل‌شده تکرار نمی‌شود
        Assert.Equal(a.Id, Assert.Single(again.Members).InvoiceId);

        var reissued = await Row();
        Assert.Equal("TJ-050819-002", reissued.GetProperty("consolidatedNumber").GetString());
        Assert.Equal(again.Id, reissued.GetProperty("consolidatedId").GetInt32());

        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CancelAsync(cj.Id, null, "admin"));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CancelAsync(99999, null, "admin"))).StatusCode);

        // فهرست با وضعیت
        Assert.Single(svc.Query(new ConsolidatedInvoiceFilter { Status = InvoiceStatuses.Cancelled }).ToList());
        Assert.Single(svc.Query(new ConsolidatedInvoiceFilter { Status = InvoiceStatuses.Active }).ToList());
    }

    // Source invoice cancelled between preview read and insert → 409, nothing issued
    [Fact]
    public async Task MemberCancelledBeforeInsert_Is409_NothingIssued()
    {
        var a = Inv(_t, Day); Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        svc.BeforeInsertForTest = async _ =>
        {
            using var other = Db();
            await new InvoiceService(other, null!).CancelAsync(a.Id, "هم‌زمان", "fin");
        };
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day), "fin"));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(ConsolidatedInvoiceService.StaleSelectionMessage, ex.Message);
        using var check = Db();
        Assert.Empty(check.ConsolidatedInvoices.ToList());
        Assert.Empty(check.ConsolidatedInvoiceMembers.ToList());
    }

    [Theory]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    [InlineData("1999-12-31")]
    [InlineData("2101-01-01")]
    public async Task OutOfRangeDate_Is400NotCrash(string date)
    {
        using var db = Db();
        var svc = Svc(db);
        foreach (var period in new[] { ConsolidatedPeriodTypes.Day, ConsolidatedPeriodTypes.Week })
        {
            Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.PreviewAsync(_t, InvoiceKinds.Goods, period, date))).StatusCode);
            Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(new CreateConsolidatedInvoiceRequest { BranchId = _t, Kind = InvoiceKinds.Goods, PeriodType = period, Date = date }, "fin"))).StatusCode);
        }
    }

    // Number clash: another TJ (other branch) takes -001 in between → retried as -002
    [Fact]
    public async Task NumberClash_OtherBranchTakesSameNumber_OuterRetriesAsNext()
    {
        var mine = Inv(_t, Day);
        Inv(_v, Day);
        using var db = Db();
        var svc = Svc(db);
        var raced = false;
        svc.BeforeInsertForTest = async n =>
        {
            if (raced) return;
            raced = true;
            Assert.Equal("TJ-050819-001", n);
            using var other = Db();
            var o = await Svc(other).CreateAsync(Req(Day, branch: _v), "other");
            Assert.Equal("TJ-050819-001", o.Number);
        };
        var cj = await svc.CreateAsync(Req(Day), "fin");
        Assert.Equal("TJ-050819-002", cj.Number);
        Assert.Equal(mine.Id, Assert.Single(cj.Members).InvoiceId);
        using var check = Db();
        Assert.Equal(2, check.ConsolidatedInvoices.Count());
    }

    // List: period overlap and filters
    [Fact]
    public async Task List_PeriodOverlap_BranchAndKindFilters_BadKind400()
    {
        var sat = new DateOnly(2026, 11, 7);
        var fri = new DateOnly(2026, 11, 13);
        Inv(_t, sat);
        Inv(_v, Day, kind: InvoiceKinds.StaffMeal);
        using var db = Db();
        var svc = Svc(db);
        var weekly = await svc.CreateAsync(Req(sat, ConsolidatedPeriodTypes.Week), "fin");
        var daily = await svc.CreateAsync(Req(Day, kind: InvoiceKinds.StaffMeal, branch: _v), "fin");
        var c = WithUser(new ConsolidatedInvoicesController(svc, new SettingsService(db, _protector)), Roles.Warehouse);

        async Task<int[]> Ids(string? from, string? to, int? branch = null, string? kind = null, string? status = null)
        {
            var j = Json(await c.List(from, to, branch, status, kind, default));
            return j.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).OrderBy(x => x).ToArray();
        }

        Assert.Equal(new[] { weekly.Id }, await Ids(Iso(fri), Iso(fri)));                 // فقط جمعه
        Assert.Equal(new[] { weekly.Id, daily.Id }, await Ids(Iso(Day), Iso(Day)));      // سه‌شنبه: هر دو
        Assert.Empty(await Ids(Iso(fri.AddDays(1)), null));                               // بعد از هفته
        Assert.Equal(new[] { weekly.Id, daily.Id }, await Ids(null, null));
        Assert.Equal(new[] { daily.Id }, await Ids(null, null, branch: _v));
        Assert.Equal(new[] { weekly.Id }, await Ids(null, null, branch: _t));
        Assert.Equal(new[] { daily.Id }, await Ids(null, null, kind: InvoiceKinds.StaffMeal));
        Assert.Equal(new[] { weekly.Id }, await Ids(null, null, kind: InvoiceKinds.Goods));
        Assert.Empty(await Ids(null, null, status: InvoiceStatuses.Cancelled));

        var row = Json(await c.List(Iso(fri), Iso(fri), null, null, null, default)).GetProperty("rows")[0];
        Assert.Equal(Iso(sat), row.GetProperty("periodFrom").GetString());
        Assert.Equal(Iso(fri), row.GetProperty("periodTo").GetString());

        foreach (var bad in new[] { InvoiceKinds.CenterConsumption, "xx" })
            Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(await c.List(null, null, null, null, bad, default)).StatusCode);
        Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(await c.List("1405/08/19", null, null, null, null, default)).StatusCode);
        Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(await c.List(null, null, null, "Open", null, default)).StatusCode);
    }

    // Excel amounts in the settings currency
    [Fact]
    public async Task Excel_TotalRowAndMembersSum_InSettingsCurrency()
    {
        Inv(_t, Day, lines: new[] { L(300, 3, 1235) });   // 3705
        Inv(_t, Day, lines: new[] { L(310, 1, 1001) });   // 1001 → جمع 4706
        using var db = Db();
        var svc = Svc(db);
        var cj = await svc.CreateAsync(Req(Day), "fin");
        Assert.Equal(4706m, cj.Total);
        var settingsService = new SettingsService(db, _protector);
        var currency = (await settingsService.GetAsync()).Currency;

        static decimal Money(decimal v, string cur) => Math.Round(v / ExcelExportService.CurrencyDivisor(cur), 0, MidpointRounding.AwayFromZero);

        void AssertAmounts(byte[] bytes, string cur)
        {
            using var wb = new XLWorkbook(new MemoryStream(bytes));
            var main = wb.Worksheet(1);
            var totalRow = main.RowsUsed().Single(r => r.Cell(1).GetString() == "جمع کل (" + cur + ")");
            Assert.Equal(Money(4706m, cur), totalRow.Cell(7).GetValue<decimal>());
            var src = wb.Worksheet(2);
            var sumRow = src.RowsUsed().Single(r => r.Cell(1).GetString() == "جمع");
            Assert.Equal(Money(4706m, cur), sumRow.Cell(5).GetValue<decimal>());
            Assert.Equal(new[] { Money(3705m, cur), Money(1001m, cur) }, new[] { src.Cell(2, 5).GetValue<decimal>(), src.Cell(3, 5).GetValue<decimal>() });
        }

        var file = Assert.IsType<FileContentResult>(await WithUser(new ConsolidatedInvoicesController(svc, settingsService), Roles.Finance).Excel(cj.Id, default));
        AssertAmounts(file.FileContents, currency);

        // تومان: ریال ÷ ۱۰ با گرد کردن (4706 → 471)
        var full = await svc.GetAsync(cj.Id);
        AssertAmounts(ExcelExportService.BuildConsolidatedInvoiceSheet(full!, new List<string>(), "تومان", "co"), "تومان");
        Assert.Equal(471m, Money(4706m, "تومان"));
    }

    // Member cancelled later
    [Fact]
    public async Task MemberCancelledLater_WarningShown_TotalsUnchanged()
    {
        var a = Inv(_t, Day, lines: new[] { L(300, 2, 100) });
        var b = Inv(_t, Day, lines: new[] { L(300, 3, 100) });
        using var db = Db();
        var svc = Svc(db);
        var cj = await svc.CreateAsync(Req(Day), "fin");

        await new InvoiceService(db, null!).CancelAsync(a.Id, "مرجوعی", "fin"); // ابطال فاکتور مبدأ مجاز است

        var c = WithUser(new ConsolidatedInvoicesController(svc, new SettingsService(db, _protector)), Roles.Warehouse);
        var json = Json(await c.Get(cj.Id, default));
        Assert.Equal(500m, json.GetProperty("total").GetDecimal());
        Assert.Equal(5m, json.GetProperty("lines")[0].GetProperty("qty").GetDecimal());
        Assert.Equal(new[] { "فاکتور " + a.Number + " لغو شده است" }, json.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        Assert.True(json.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("invoiceId").GetInt32() == a.Id).GetProperty("cancelled").GetBoolean());
        Assert.Equal(InvoiceStatuses.Active, json.GetProperty("status").GetString());
        // انبار ٪ افزایش نمی‌بیند؛ مالی می‌بیند
        Assert.False(json.GetProperty("lines")[0].TryGetProperty("baseUnitPrice", out _));
        var fin = Json(await WithUser(new ConsolidatedInvoicesController(svc, new SettingsService(db, _protector)), Roles.Finance).Get(cj.Id, default));
        Assert.Equal(100m, fin.GetProperty("lines")[0].GetProperty("baseUnitPrice").GetDecimal());

        // اکسل: عنوان، شماره‌ی فاکتورهای مبدأ و هشدار
        var file = Assert.IsType<FileContentResult>(await c.Excel(cj.Id, default));
        Assert.Equal("consolidated-invoice-" + cj.Number + ".xlsx", file.FileDownloadName);
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        var text = string.Join("\n", wb.Worksheets.SelectMany(ws => ws.CellsUsed()).Select(x => x.GetString()));
        Assert.Contains("فاکتور تجمیعی", text);
        Assert.Contains(a.Number, text);
        Assert.Contains(b.Number, text);
        Assert.Contains("فاکتور " + a.Number + " لغو شده است", text);
        Assert.Equal(2, wb.Worksheets.Count);
    }

    // Reports: dashboard and sales comparison see the same numbers after consolidation
    [Fact]
    public async Task ReportParity_DashboardAndSalesComparisonUnchanged()
    {
        Inv(_t, Day, lines: new[] { L(300, 2, 100) });
        Inv(_t, Day, lines: new[] { L(300, 3, 100) });
        Inv(_t, Day, kind: InvoiceKinds.StaffMeal, lines: new[] { L(310, 1, 70) });
        Inv(_v, Day.AddDays(-1));

        async Task<string> Snapshot()
        {
            using var db = Db();
            var dash = await new DashboardService(db, clock: new FixedClock(Day)).GetAsync(Roles.Admin);
            var cmp = new SalesComparisonService(db, new SepidzSettingsService(db, _protector));
            var (sales, err) = await cmp.GetAsync(new SalesComparisonQuery { From = Day.AddDays(-30), To = Day, Granularity = SalesGranularity.Daily, IncludeStaffMeal = true });
            Assert.Null(err);
            return JsonSerializer.Serialize(dash) + "\n" + JsonSerializer.Serialize(sales);
        }

        var before = await Snapshot();
        using (var db = Db())
        {
            var svc = Svc(db);
            await svc.CreateAsync(Req(Day), "fin");
            await svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week, InvoiceKinds.StaffMeal), "fin");
        }
        var after = await Snapshot();
        Assert.Equal(before, after);
        Assert.Contains("500", before); // فاکتورها واقعاً شمرده شده‌اند
    }

    // Wrong role
    [Theory]
    [InlineData(Roles.Viewer, 403, 403)]
    [InlineData(Roles.Warehouse, 200, 403)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(null, 401, 401)]
    public async Task RoleFilter_ConsolidatedEndpoints(string? role, int use, int cancel)
    {
        var c = typeof(ConsolidatedInvoicesController);
        foreach (var a in new[] { nameof(ConsolidatedInvoicesController.Preview), nameof(ConsolidatedInvoicesController.Create), nameof(ConsolidatedInvoicesController.List),
                     nameof(ConsolidatedInvoicesController.Get), nameof(ConsolidatedInvoicesController.Excel) })
            Assert.Equal(use, await PlatformMatrixTests.StatusFor(c, a, role));
        Assert.Equal(cancel, await PlatformMatrixTests.StatusFor(c, nameof(ConsolidatedInvoicesController.Cancel), role));
    }

    [Fact]
    public void Routes_UnderApiConsolidatedInvoices()
    {
        var t = typeof(ConsolidatedInvoicesController);
        Assert.Equal("api/consolidated-invoices", ((RouteAttribute)t.GetCustomAttributes(typeof(RouteAttribute), false).Single()).Template);
        var verbs = t.GetMethods().Where(m => m.DeclaringType == t && m.IsPublic)
            .ToDictionary(m => m.Name, m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), false).Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Single());
        Assert.Equal(("GET", "preview"), (verbs["Preview"].HttpMethods.Single(), verbs["Preview"].Template));
        Assert.Equal(("POST", (string?)null), (verbs["Create"].HttpMethods.Single(), verbs["Create"].Template));
        Assert.Equal(("GET", (string?)null), (verbs["List"].HttpMethods.Single(), verbs["List"].Template));
        Assert.Equal(("GET", "{id:int}"), (verbs["Get"].HttpMethods.Single(), verbs["Get"].Template));
        Assert.Equal(("GET", "{id:int}/excel"), (verbs["Excel"].HttpMethods.Single(), verbs["Excel"].Template));
        Assert.Equal(("POST", "{id:int}/cancel"), (verbs["Cancel"].HttpMethods.Single(), verbs["Cancel"].Template));
        foreach (var m in verbs.Keys) Assert.NotEmpty(t.GetMethod(m)!.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false));
    }

    [Fact]
    public void Ui_ButtonDialogListBadgeAndPrintWired()
    {
        var html = Read("wwwroot", "pricing", "index.html");
        var js = Read("wwwroot", "pricing", "js", "app.js");
        Assert.Contains("id=\"l-cj\"", html);
        Assert.Contains(">فاکتور تجمیعی</button>", html);
        Assert.Contains("فاکتورهای تجمیعی", html);
        Assert.Contains("id=\"cj-body\"", html);
        Assert.Contains("'/api/consolidated-invoices/preview?", js);
        Assert.Contains("App.post('/api/consolidated-invoices'", js);
        Assert.Contains("'/api/consolidated-invoices/' + id + '/cancel'", js);
        Assert.Contains("تجمیع‌شده در ", js);
        Assert.Contains("صدور فاکتور تجمیعی", js);
        Assert.Contains("<option value=\"week\">هفتگی", js);
        Assert.Contains("printDoc(consolidatedHtml(v))", js);
        Assert.Contains("paperSelectHtml()", js);
        Assert.Contains("فاکتوری برای تجمیع نیست", js);
        // ابطال فقط مدیر و مالی (سرور هم ۴۰۳ می‌دهد)
        Assert.Contains("function cjCanCancel() { return ME.role === 'Admin' || ME.role === 'Finance'; }", js);
    }

    // ===== پلن plan-ns-shemroon-consolidated-invoices-multi-level.md: یک تجمیعی فعال در هر نوع دوره =====

    private async Task<JsonElement> ListRow(AppDbContext db, ConsolidatedInvoiceService svc, int invoiceId)
    {
        var list = Json(await WithUser(new InvoicesController(new InvoiceService(db, null!), new SettingsService(db, _protector), db, svc), Roles.Finance)
            .List(Iso(new DateOnly(2026, 10, 23)), Iso(new DateOnly(2026, 11, 21)), null, null, null, default));
        return list.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("id").GetInt32() == invoiceId);
    }

    // Acceptance + Daily then weekly + Weekly then monthly + Same type twice + Labels
    [Fact]
    public async Task MultiLevel_DailyThenWeeklyThenMonthly_AllSucceed_ThreeBadges_SecondDaily409()
    {
        var a = Inv(_t, Day);
        var b = Inv(_t, Day.AddDays(1)); // همان هفته و ماه، روز دیگر
        using var db = Db();
        var svc = Svc(db);
        var daily = await svc.CreateAsync(Req(Day), "fin");

        // Daily then weekly: A در پیش‌نمایش هفتگی قابل انتخاب است؛ تجمیعی روزانه فقط برای اطلاع
        var pw = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Week, Iso(Day));
        var aw = pw.Invoices.Single(i => i.Id == a.Id);
        Assert.True(aw.Selectable);
        Assert.Null(aw.ConsolidatedNumber);
        Assert.Equal(new[] { (daily.Number, ConsolidatedPeriodTypes.Day) }, aw.Consolidations.Select(m => (m.Number, m.PeriodType)));
        var weekly = await svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week, ids: new List<int> { a.Id, b.Id }), "fin");
        Assert.Equal(new[] { a.Id, b.Id }, weekly.Members.Select(m => m.InvoiceId));
        Assert.Equal(a.Total + b.Total, weekly.Total); // مستقیم از فاکتورهای مبدأ
        Assert.All(weekly.Members, m => Assert.Equal(ConsolidatedPeriodTypes.Week, m.PeriodType));

        // Weekly then monthly
        var pm = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Month, Iso(Day));
        Assert.All(pm.Invoices, i => Assert.True(i.Selectable));
        var monthly = await svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Month), "fin");
        Assert.Equal(new[] { a.Id, b.Id }, monthly.Members.Select(m => m.InvoiceId));

        // Same type twice: روزانه‌ی دوم → خاکستری با شماره‌ی روزانه و 409؛ هفتگی و ماهانه‌ی دوم هم 409
        var pd = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day));
        var ad = pd.Invoices.Single(i => i.Id == a.Id);
        Assert.False(ad.Selectable);
        Assert.Equal(daily.Number, ad.ConsolidatedNumber);
        Assert.Equal(3, ad.Consolidations.Count);
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ids: new List<int> { a.Id }), "fin"));
        Assert.Equal(409, ex.StatusCode);
        Assert.Contains(daily.Number, ex.Message);
        ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week, ids: new List<int> { b.Id }), "fin"));
        Assert.Equal(409, ex.StatusCode);
        Assert.Contains(weekly.Number, ex.Message);
        ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Month, ids: new List<int> { a.Id }), "fin"));
        Assert.Equal(409, ex.StatusCode);
        Assert.Contains(monthly.Number, ex.Message);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Month), "fin"))).StatusCode);

        // Labels: سه نشان با نوع؛ consolidatedId/Number (کلاینت قدیمی) = اولین (روزانه)
        var row = await ListRow(db, svc, a.Id);
        var cons = row.GetProperty("consolidations").EnumerateArray().ToList();
        Assert.Equal(new[] { daily.Number, weekly.Number, monthly.Number }, cons.Select(c => c.GetProperty("number").GetString()));
        Assert.Equal(new[] { daily.Id, weekly.Id, monthly.Id }, cons.Select(c => c.GetProperty("id").GetInt32()));
        Assert.Equal(new[] { "day", "week", "month" }, cons.Select(c => c.GetProperty("periodType").GetString()));
        Assert.Equal(new[] { "روزانه", "هفتگی", "ماهانه" }, cons.Select(c => c.GetProperty("periodLabel").GetString()));
        Assert.Equal(daily.Number, row.GetProperty("consolidatedNumber").GetString());
        Assert.Equal(daily.Id, row.GetProperty("consolidatedId").GetInt32());
        var rowB = await ListRow(db, svc, b.Id);
        Assert.Equal(new[] { weekly.Number, monthly.Number }, rowB.GetProperty("consolidations").EnumerateArray().Select(c => c.GetProperty("number").GetString()));
        Assert.Equal(weekly.Number, rowB.GetProperty("consolidatedNumber").GetString());

        // پیش‌نمایش از کنترلر: فیلد افزودنی consolidations
        var c = WithUser(new ConsolidatedInvoicesController(svc, new SettingsService(db, _protector)), Roles.Finance);
        var pj = Json(await c.Preview(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day), default));
        var pa = pj.GetProperty("invoices").EnumerateArray().Single(i => i.GetProperty("id").GetInt32() == a.Id);
        Assert.Equal(3, pa.GetProperty("consolidations").GetArrayLength());
        Assert.False(pa.GetProperty("selectable").GetBoolean());
    }

    // Cancel daily
    [Fact]
    public async Task MultiLevel_CancelDaily_FreeForNewDaily_StillInWeekly()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        var daily = await svc.CreateAsync(Req(Day), "fin");
        var weekly = await svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week), "fin");
        await svc.CancelAsync(daily.Id, null, "admin");

        var pd = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Day, Iso(Day));
        var ad = Assert.Single(pd.Invoices);
        Assert.True(ad.Selectable);
        Assert.Equal(new[] { weekly.Number }, ad.Consolidations.Select(m => m.Number));
        var pw = await svc.PreviewAsync(_t, InvoiceKinds.Goods, ConsolidatedPeriodTypes.Week, Iso(Day));
        Assert.False(Assert.Single(pw.Invoices).Selectable);

        var row = await ListRow(db, svc, a.Id);
        Assert.Equal(weekly.Number, row.GetProperty("consolidatedNumber").GetString());
        Assert.Single(row.GetProperty("consolidations").EnumerateArray());

        var again = await svc.CreateAsync(Req(Day), "fin");
        Assert.Equal(a.Id, Assert.Single(again.Members).InvoiceId);
        row = await ListRow(db, svc, a.Id);
        Assert.Equal(new[] { again.Number, weekly.Number }, row.GetProperty("consolidations").EnumerateArray().Select(x => x.GetProperty("number").GetString()));
    }

    // Race: two weekly creates with A at once (A already in a daily) → one succeeds, the other 409
    [Fact]
    public async Task MultiLevel_ConcurrentWeekly_SecondGets409_DailyUnaffected()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        var svc = Svc(db);
        var daily = await svc.CreateAsync(Req(Day), "fin");
        var raced = false;
        svc.BeforeInsertForTest = async _ =>
        {
            if (raced) return;
            raced = true;
            using var other = Db();
            await Svc(other).CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week), "other");
        };
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week), "fin"));
        Assert.Equal(409, ex.StatusCode);
        using var check = Db();
        var all = check.ConsolidatedInvoices.Include(c => c.Members).OrderBy(c => c.Id).ToList();
        Assert.Equal(2, all.Count);
        Assert.Equal(daily.Id, all[0].Id);
        Assert.Equal(("other", ConsolidatedPeriodTypes.Week), (all[1].CreatedBy, all[1].PeriodType));
        Assert.Equal(a.Id, Assert.Single(all[1].Members).InvoiceId);
    }

    [Fact]
    public async Task MultiLevel_DatabaseIndex_PerPeriodType()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        await Svc(db).CreateAsync(Req(Day), "fin");
        ConsolidatedInvoice Extra(string number, string period) => new()
        {
            Number = number, BranchId = _t, Kind = InvoiceKinds.Goods, PeriodType = period, Status = InvoiceStatuses.Active,
            Members = { new ConsolidatedInvoiceMember { InvoiceId = a.Id, InvoiceNumber = a.Number, IsActive = true, PeriodType = period } }
        };
        db.ConsolidatedInvoices.Add(Extra("TJ-W", ConsolidatedPeriodTypes.Week));
        await db.SaveChangesAsync(); // نوع دیگر: مجاز
        db.ConsolidatedInvoices.Add(Extra("TJ-W2", ConsolidatedPeriodTypes.Week));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync()); // همان نوع: ایندکس یکتا
    }

    // Existing data: migration backfills members from the parent row and swaps the index
    [Fact]
    public void MultiLevel_Migration_BackfillsPeriodTypeAndSwapsIndex()
    {
        var src = Read("Migrations", "20261114092940_ConsolidatedMemberPeriodType.cs");
        Assert.Contains("DropIndex(\n                name: \"IX_ConsolidatedInvoiceMembers_InvoiceId_Active\"", src.Replace("\r\n", "\n"));
        Assert.Contains("UPDATE m SET m.PeriodType = c.PeriodType FROM [ConsolidatedInvoiceMembers] AS m", src);
        Assert.Contains("INNER JOIN [ConsolidatedInvoices] AS c ON c.[Id] = m.[ConsolidatedInvoiceId]", src);
        Assert.Contains("IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active", src);
        // backfill پیش از ساخت ایندکس جدید
        Assert.True(src.IndexOf("UPDATE m SET", StringComparison.Ordinal) < src.IndexOf("CreateIndex(", StringComparison.Ordinal));
    }

    [Fact]
    public void MultiLevel_Ui_SeveralBadges_PreviewInfo_CancelWarningNamesAll()
    {
        var js = Read("wwwroot", "pricing", "js", "app.js");
        Assert.Contains("return cjList(x).map(function (m) {", js);
        Assert.Contains("data-cjview=\"' + m.id + '\"", js);
        Assert.Contains("x.consolidations && x.consolidations.length", js);
        Assert.Contains("' data-icj=\"' + esc(cjNumbersText(x)) + '\"'", js);
        // پیش‌نمایش: نشان مانع (هم‌نوع) اول و متمایز؛ span بدون data-cjview تا کلیک تیک‌ها/پیش‌نمایش را عوض نکند
        Assert.Contains("(cjList(x).length ? '<div dir=\"rtl\">' + cjPrevBadges(x) + '</div>' : '')", js);
        var prev = js[js.IndexOf("function cjPrevBadges(x)", StringComparison.Ordinal)..js.IndexOf("function cjList(x)", StringComparison.Ordinal)];
        Assert.Contains("(b.id === x.consolidatedId) - (a.id === x.consolidatedId)", prev);
        Assert.Contains("' cj-block'", prev);
        Assert.Contains("(مانع)", prev);
        Assert.DoesNotContain("data-cjview", prev);
        Assert.DoesNotContain("<button", prev);
    }

    // Number clash while the selected invoice is in an active TJ of another type → retried as next number, no 409
    [Fact]
    public async Task MultiLevel_WeeklyNumberClash_InvoiceInActiveDaily_RetriesAndSucceeds()
    {
        var a = Inv(_t, Day);
        Inv(_v, Day);
        using var db = Db();
        var svc = Svc(db);
        var daily = await svc.CreateAsync(Req(Day), "fin");
        Assert.Equal("TJ-050819-001", daily.Number);
        var raced = false;
        svc.BeforeInsertForTest = async n =>
        {
            if (raced) return;
            raced = true;
            Assert.Equal("TJ-050819-002", n);
            using var other = Db();
            var o = await Svc(other).CreateAsync(Req(Day, branch: _v), "other");
            Assert.Equal("TJ-050819-002", o.Number);
        };
        var weekly = await svc.CreateAsync(Req(Day, ConsolidatedPeriodTypes.Week), "fin");
        Assert.Equal("TJ-050819-003", weekly.Number);
        Assert.Equal(a.Id, Assert.Single(weekly.Members).InvoiceId);
        Assert.Equal(ConsolidatedPeriodTypes.Week, Assert.Single(weekly.Members).PeriodType);
        using var check = Db();
        Assert.Equal(3, check.ConsolidatedInvoices.Count());
        Assert.Equal(2, check.ConsolidatedInvoiceMembers.Count(m => m.InvoiceId == a.Id && m.IsActive));
    }

    // Member PeriodType: only day/week/month (check constraint); migration drops the temporary default; Down guards first
    [Fact]
    public async Task MultiLevel_MemberPeriodType_CheckConstraint_AndMigrationGuards()
    {
        var a = Inv(_t, Day);
        using var db = Db();
        db.ConsolidatedInvoices.Add(new ConsolidatedInvoice
        {
            Number = "TJ-BAD", BranchId = _t, Kind = InvoiceKinds.Goods, PeriodType = ConsolidatedPeriodTypes.Day, Status = InvoiceStatuses.Active,
            Members = { new ConsolidatedInvoiceMember { InvoiceId = a.Id, InvoiceNumber = a.Number, IsActive = true, PeriodType = "" } }
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        var src = Read("Migrations", "20261114092940_ConsolidatedMemberPeriodType.cs");
        Assert.Contains("ADD CONSTRAINT [CK_ConsolidatedInvoiceMembers_PeriodType]", src);
        Assert.Contains("sys.default_constraints", src);
        Assert.Contains("DropCheckConstraint(", src);
        var down = src[src.IndexOf("void Down(", StringComparison.Ordinal)..];
        Assert.True(down.IndexOf("THROW 50000", StringComparison.Ordinal) < down.IndexOf("DropIndex(", StringComparison.Ordinal));
        Assert.Contains("HAVING COUNT(*) > 1", down);
    }

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedClock(DateOnly day) => _now = new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromMinutes(210));
        public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();
    }
}
