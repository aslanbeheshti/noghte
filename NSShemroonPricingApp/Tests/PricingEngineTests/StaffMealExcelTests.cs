using System.Runtime.CompilerServices;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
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
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «غذای پرسنلی» ← خروجی اکسل هر تب: GET /api/transfers/excel (ارسال به شعب، مصرف پرسنلی مرکز) و اکسل «اسناد صادرشده».
/// برگه‌ها و ستون‌ها، فیلترها، ستون‌های ٪ افزایش فقط برای Admin/Finance، سطر جمع، گیرنده‌ی «مرکز»، و اینکه خروجی هیچ سندی نمی‌سازد.
/// SQLite + ERP جعلی (فقط خواندنی؛ ساختن کلاینت نوشتنی پرتاب می‌کند).
/// </summary>
public sealed class StaffMealExcelTests : IDisposable
{
    private const int MealFacility = 45;
    private const int Tajrish = 11;
    private const int Vanak = 12;
    private const int Production = 5;
    private const int Consumables = ErpIssuancePurposes.Consumables;
    private const string From = "2026-09-27";
    private const string To = "2026-10-07";
    private static readonly DateOnly Day = new(2026, 10, 2);
    private static readonly DateOnly IssueDate = new(2026, 10, 4);

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _tajrishId, _vanakId;
    private readonly FakeErpReader _erp;
    private readonly PricingSettings _s = new()
    {
        ErpUsername = "erp", ErpPasswordEncrypted = "x",
        ReferenceFacilityId = 1044, ReferenceFacilityTitle = "انبار مرکزی",
        StaffMealFacilityId = MealFacility, StaffMealFacilityTitle = "انبار تولید غذای ایرانی",
        DefaultMarkupPct = 10
    };

    public StaffMealExcelTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
        var t = new Branch { Title = "شعبه تجریش", ErpFacilityId = Tajrish, IsActive = true };
        var v = new Branch { Title = "شعبه ونک", ErpFacilityId = Vanak, IsActive = true };
        db.Branches.AddRange(t, v);
        db.SaveChanges();
        _tajrishId = t.Id; _vanakId = v.Id;
        new SnapshotService(db).SaveAsync(new PricingRunResult
        {
            Date = Day,
            Rows =
            {
                Row(300, ProductKinds.Final, "F-301", "چلو مرغ", "پرس", 1000m, 900m),
                Row(320, ProductKinds.Raw, "R-101", "برنج", "کیلوگرم", 333m, 350m)
            }
        }, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();

        _erp = new FakeErpReader();
        _erp.Product(30, 3, "F-301", "چلو مرغ", 4, "پرس")
            .Product(32, 1, "R-101", "برنج", 1, "کیلوگرم")
            .Product(34, 3, "F-304", "قورمه‌سبزی", 4, "پرس");
        _erp.Transfer(20, "2026-10-02", Tajrish, "انبار تجریش", MealFacility, 2, 7, (300, 2m, 4), (320, 1.5m, 1))  // در انتظار: ۱۸۰۰ + ۵۲۵
            .Transfer(21, "2026-10-02", Production, "انبار تولید", MealFacility, 2, 7, (300, 1m, 4))              // داخلی
            .Transfer(22, "2026-10-02", Vanak, "انبار ونک", MealFacility, 2, 7, (300, 1m, 4), (340, 1m, 4))       // مسدود (غذای بدون BOM)
            .Transfer(23, "2026-10-03", Vanak, "انبار ونک", MealFacility, 2, 7, (300, 3m, 4))                     // صادر می‌شود
            .Transfer(30, "2026-10-02", 0, "", MealFacility, 2, Consumables, (300, 3m, 4))                         // مصرف مرکز
            .Transfer(31, "2026-10-03", 0, "", MealFacility, 2, Consumables, (320, 2m, 1));                        // مصرف مرکز، ثبت می‌شود
    }

    public void Dispose() => _connection.Dispose();

    private static PricedRow Row(int pfa, string kind, string code, string title, string unit, decimal? last, decimal? avg) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = unit, LastPrice = last, AvgPrice = avg, Detail = new CostNode()
    };

    private TransferInvoiceService Service(AppDbContext db)
        => new(db, new StubSettings(_s), new StubFactory(_erp), new InvoiceService(db, new NoStock()) { Today = () => IssueDate });

    private TransfersController Transfers(AppDbContext db, string role)
    {
        var c = new TransfersController(Service(db)) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = role.ToLowerInvariant(), Role = role };
        return c;
    }

    private InvoicesController Invoices(AppDbContext db, string role)
    {
        var c = new InvoicesController(new InvoiceService(db, new NoStock()), new StubSettings(_s), db) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = role.ToLowerInvariant(), Role = role };
        return c;
    }

    /// <summary>حواله‌ی ۲۳ (غذای پرسنلی، ونک) و ۳۱ (مصرف مرکز) صادر/ثبت می‌شوند؛ بقیه می‌مانند.</summary>
    private async Task IssueSome(AppDbContext db)
    {
        Assert.Single((await Service(db).IssueAsync(InvoiceKinds.StaffMeal, new[] { 23 }, InvoiceMethods.Avg, "anbar", null)).Issued);
        Assert.Single((await Service(db).IssueAsync(InvoiceKinds.CenterConsumption, new[] { 31 }, InvoiceMethods.Avg, "anbar", null)).Issued);
        db.ChangeTracker.Clear();
    }

    private static async Task<(XLWorkbook Wb, string FileName)> Export(TransfersController c, string kind,
        int? branchId = null, string? dest = null, string? state = null, string? q = null)
    {
        var result = await c.Excel(From, To, InvoiceMethods.Avg, kind, branchId, dest, state, q, CancellationToken.None);
        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal(ExcelExportService.ContentType, file.ContentType);
        return (new XLWorkbook(new MemoryStream(file.FileContents)), file.FileDownloadName);
    }

    private static List<string> Headers(IXLWorksheet ws)
        => ws.Row(1).CellsUsed().Select(c => c.GetString()).ToList();

    /// <summary>ردیف‌های داده (بین سرستون و سطر جمع)</summary>
    private static List<IXLRow> DataRows(IXLWorksheet ws)
        => ws.RowsUsed().Where(r => r.RowNumber() > 1 && !r.Cell(1).GetString().StartsWith("جمع", StringComparison.Ordinal)).ToList();

    private static IXLRow TotalRow(IXLWorksheet ws) => ws.RowsUsed().Last();

    // ---------------------------------------------------------------- sheets / columns / totals

    [Fact]
    public async Task StaffMealExport_Warehouse_SheetsColumns_RowsPerIssuance_LinesPerItem_Totals_NoMarkup()
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);

        var (wb, name) = await Export(Transfers(db, Roles.Warehouse), InvoiceKinds.StaffMeal);
        Assert.Equal("staff-meal-transfers-2026-09-27-2026-10-07.xlsx", name);
        Assert.Equal(new[] { "حواله‌ها", "ریز اقلام", "مشخصات" }, wb.Worksheets.Select(w => w.Name));

        var ws = wb.Worksheet("حواله‌ها");
        Assert.True(ws.RightToLeft);
        Assert.Equal(new[]
        {
            "شماره حواله ERP", "تاریخ حواله", "گیرنده", "وضعیت", "تعداد اقلام", "جمع برآورد (ریال)",
            "مبنای قیمت (روز snapshot)", "روش", "شماره سند صادرشده", "دلیل مسدودی / توضیح", "شرح حواله در ERP"
        }, Headers(ws));
        var rows = DataRows(ws).ToDictionary(r => r.Cell(1).GetString());
        Assert.Equal(4, rows.Count);
        var pending = rows["1405-REF-00020"];
        Assert.Equal(("1405/07/10", "شعبه تجریش", "در انتظار", 2, 2325m, "1405/07/10", "میانگین متحرک"),
            (pending.Cell(2).GetString(), pending.Cell(3).GetString(), pending.Cell(4).GetString(), pending.Cell(5).GetValue<int>(),
             pending.Cell(6).GetValue<decimal>(), pending.Cell(7).GetString(), pending.Cell(8).GetString()));
        Assert.Equal(("انبار تولید", "داخلی"), (rows["1405-REF-00021"].Cell(3).GetString(), rows["1405-REF-00021"].Cell(4).GetString()));
        Assert.Equal("مسدود", rows["1405-REF-00022"].Cell(4).GetString());
        Assert.Contains("قورمه‌سبزی", rows["1405-REF-00022"].Cell(10).GetString());
        var issued = rows["1405-REF-00023"];
        Assert.Equal(("صادرشده", "SM-050712-001", 2970m), (issued.Cell(4).GetString(), issued.Cell(9).GetString(), issued.Cell(6).GetValue<decimal>())); // ۳ × ۹۹۰ (۱۰٪ پیش‌فرض)
        var total = TotalRow(ws);
        Assert.StartsWith("جمع (4 حواله)", total.Cell(1).GetString());
        Assert.Equal(2325m + 2970m, total.Cell(6).GetValue<decimal>());
        Assert.Equal(5, total.Cell(5).GetValue<int>()); // ۲ + ۲ + ۱

        var wl = wb.Worksheet("ریز اقلام");
        Assert.True(wl.RightToLeft);
        Assert.Equal(new[]
        {
            "شماره حواله ERP", "تاریخ حواله", "گیرنده", "وضعیت", "ردیف", "کد کالا", "نام کالا", "مقدار ERP", "واحد ERP",
            "مقدار (واحد قیمت)", "واحد", "بهای واحد (ریال)", "بهای کل (ریال)", "ناقص / دلیل"
        }, Headers(wl));
        var lines = DataRows(wl);
        Assert.Equal(5, lines.Count);
        var rice = lines.Single(r => r.Cell(6).GetString() == "R-101");
        Assert.Equal(("1405-REF-00020", "1405/07/10", "شعبه تجریش", 2, "برنج", 1.5m, "u1", 1.5m, "کیلوگرم", 350m, 525m),
            (rice.Cell(1).GetString(), rice.Cell(2).GetString(), rice.Cell(3).GetString(), rice.Cell(5).GetValue<int>(), rice.Cell(7).GetString(),
             rice.Cell(8).GetValue<decimal>(), rice.Cell(9).GetString(), rice.Cell(10).GetValue<decimal>(), rice.Cell(11).GetString(),
             rice.Cell(12).GetValue<decimal>(), rice.Cell(13).GetValue<decimal>()));
        var blockedFood = lines.Single(r => r.Cell(7).GetString() == "قورمه‌سبزی");
        Assert.Equal("F-304", blockedFood.Cell(6).GetString());
        Assert.True(blockedFood.Cell(12).IsEmpty());
        Assert.Contains("BOM", blockedFood.Cell(14).GetString());
        // صادرشده: اقلام خود سند، بهای سند (انبار بهای پایه را نمی‌بیند)
        var issuedLine = lines.Single(r => r.Cell(1).GetString() == "1405-REF-00023");
        Assert.Equal((3m, 990m, 2970m), (issuedLine.Cell(10).GetValue<decimal>(), issuedLine.Cell(12).GetValue<decimal>(), issuedLine.Cell(13).GetValue<decimal>()));
        Assert.Contains("SM-050712-001", issuedLine.Cell(14).GetString());
        Assert.StartsWith("جمع (5 قلم)", TotalRow(wl).Cell(1).GetString());
        Assert.Equal(1800m + 525m + 900m + 2970m, TotalRow(wl).Cell(13).GetValue<decimal>());

        // ستون‌های ٪ افزایش و بهای پایه برای انبار نیست
        var text = string.Join("|", wb.Worksheets.SelectMany(w => w.CellsUsed()).Select(c => c.GetString()));
        Assert.DoesNotContain("٪ افزایش", text);
        Assert.DoesNotContain("بهای واحد نهایی", text);
        Assert.DoesNotContain(Headers(wl), h => h.Contains("BOM"));

        var info = wb.Worksheet("مشخصات");
        Assert.Contains(info.CellsUsed(), c => c.GetString() == "1405/07/05 تا 1405/07/15");
        Assert.Contains(info.CellsUsed(), c => c.GetString() == "انبار تولید غذای ایرانی");
    }

    [Theory]
    [InlineData(Roles.Admin)]
    [InlineData(Roles.Finance)]
    public async Task StaffMealExport_AdminFinance_MarkupColumns_DefaultForPending_ActualForIssued(string role)
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);

        var (wb, _) = await Export(Transfers(db, role), InvoiceKinds.StaffMeal);
        var ws = wb.Worksheet("حواله‌ها");
        Assert.Equal("جمع نهایی با ٪ افزایش (ریال)", Headers(ws).Last());
        var rows = DataRows(ws).ToDictionary(r => r.Cell(1).GetString());
        Assert.Equal(1980m + 578m, rows["1405-REF-00020"].Cell(12).GetValue<decimal>()); // round(900×1.1)=990 ×2 ؛ round(350×1.1)=385 ×1.5 = 577.5 → 578
        Assert.True(rows["1405-REF-00022"].Cell(12).IsEmpty());                            // مسدود: جمع نهایی ندارد
        Assert.Equal(2970m, rows["1405-REF-00023"].Cell(12).GetValue<decimal>());
        Assert.Equal(1980m + 578m + 2970m, TotalRow(ws).Cell(12).GetValue<decimal>());

        var wl = wb.Worksheet("ریز اقلام");
        Assert.Equal(new[] { "بهای واحد (BOM) (ریال)", "بهای کل (BOM) (ریال)", "ناقص / دلیل", "٪ افزایش", "بهای واحد نهایی (ریال)", "بهای کل نهایی (ریال)" },
            Headers(wl).Skip(11));
        var chicken = DataRows(wl).First(r => r.Cell(1).GetString() == "1405-REF-00020" && r.Cell(6).GetString() == "F-301");
        Assert.Equal((900m, 1800m, 10m, 990m, 1980m),
            (chicken.Cell(12).GetValue<decimal>(), chicken.Cell(13).GetValue<decimal>(), chicken.Cell(15).GetValue<decimal>(), chicken.Cell(16).GetValue<decimal>(), chicken.Cell(17).GetValue<decimal>()));
        // صادرشده: بهای پایه و درصد خود سند
        var issued = DataRows(wl).Single(r => r.Cell(1).GetString() == "1405-REF-00023");
        Assert.Equal((900m, 2700m, 10m, 990m, 2970m),
            (issued.Cell(12).GetValue<decimal>(), issued.Cell(13).GetValue<decimal>(), issued.Cell(15).GetValue<decimal>(), issued.Cell(16).GetValue<decimal>(), issued.Cell(17).GetValue<decimal>()));
        Assert.Equal(1980m + 578m + 990m + 2970m, TotalRow(wl).Cell(17).GetValue<decimal>()); // مسدود: فقط قلم قیمت‌دار
        Assert.Contains(wb.Worksheet("مشخصات").CellsUsed(), c => c.GetString() == "٪ افزایش پیش‌فرض");
    }

    [Fact]
    public async Task CenterConsumptionExport_RecipientMarkaz_NoMarkupEvenForAdmin_IssuedLabel_FileName()
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);

        var (wb, name) = await Export(Transfers(db, Roles.Admin), InvoiceKinds.CenterConsumption);
        Assert.Equal("center-consumption-2026-09-27-2026-10-07.xlsx", name);
        var ws = wb.Worksheet("حواله‌ها");
        Assert.Equal("برآورد ریالی (ریال)", Headers(ws)[5]);
        Assert.DoesNotContain(Headers(ws), h => h.Contains("٪ افزایش"));
        var rows = DataRows(ws).ToDictionary(r => r.Cell(1).GetString());
        Assert.Equal(new[] { "1405-REF-00030", "1405-REF-00031" }, rows.Keys.OrderBy(k => k));
        Assert.All(rows.Values, r => Assert.Equal("مرکز", r.Cell(3).GetString()));
        Assert.Equal(("در انتظار", 2700m), (rows["1405-REF-00030"].Cell(4).GetString(), rows["1405-REF-00030"].Cell(6).GetValue<decimal>()));
        Assert.Equal(("ثبت‌شده", "CC-050712-001", 700m), (rows["1405-REF-00031"].Cell(4).GetString(), rows["1405-REF-00031"].Cell(9).GetString(), rows["1405-REF-00031"].Cell(6).GetValue<decimal>()));
        Assert.Equal(3400m, TotalRow(ws).Cell(6).GetValue<decimal>());

        var wl = wb.Worksheet("ریز اقلام");
        Assert.Equal("بهای واحد (BOM) (ریال)", Headers(wl)[11]);
        Assert.Equal(14, Headers(wl).Count);
        Assert.All(DataRows(wl), r => Assert.Equal("مرکز", r.Cell(3).GetString()));
        Assert.Equal(3400m, TotalRow(wl).Cell(13).GetValue<decimal>());
        Assert.Contains(wb.Worksheet("مشخصات").CellsUsed(), c => c.GetString() == "ملزومات مصرفی");
    }

    [Fact]
    public async Task Export_AmountsInCurrencySetting_UnitInHeaders()
    {
        _s.Currency = "تومان";
        using var db = new AppDbContext(_options);
        var (wb, _) = await Export(Transfers(db, Roles.Warehouse), InvoiceKinds.StaffMeal, state: TransferStates.Pending);
        var ws = wb.Worksheet("حواله‌ها");
        Assert.Equal("جمع برآورد (تومان)", Headers(ws)[5]);
        Assert.Equal(233m, DataRows(ws).Single(r => r.Cell(1).GetString() == "1405-REF-00020").Cell(6).GetValue<decimal>()); // ۲۳۲۵ ریال → ۲۳۲.۵ → ۲۳۳ تومان
        Assert.Equal("بهای کل (تومان)", Headers(wb.Worksheet("ریز اقلام"))[12]);
    }

    // ---------------------------------------------------------------- filters

    [Fact]
    public async Task Export_RespectsBranchDestStateAndSearchFilters()
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);
        var c = Transfers(db, Roles.Warehouse);

        static List<string> Refs(XLWorkbook wb) => DataRows(wb.Worksheet("حواله‌ها")).Select(r => r.Cell(1).GetString()).Where(s => s != "بدون داده").OrderBy(x => x).ToList();

        Assert.Equal(new[] { "1405-REF-00022", "1405-REF-00023" }, Refs((await Export(c, InvoiceKinds.StaffMeal, branchId: _vanakId)).Wb));
        Assert.Equal(new[] { "1405-REF-00020" }, Refs((await Export(c, InvoiceKinds.StaffMeal, branchId: _tajrishId)).Wb));
        // مقصد غیرشعبه (کلید «d5» فیلتر شعبه / مقصد)
        Assert.Equal(new[] { "1405-REF-00021" }, Refs((await Export(c, InvoiceKinds.StaffMeal, dest: Production.ToString())).Wb));
        Assert.Equal(new[] { "1405-REF-00023" }, Refs((await Export(c, InvoiceKinds.StaffMeal, state: TransferStates.Issued)).Wb));
        Assert.Equal(new[] { "1405-REF-00022" }, Refs((await Export(c, InvoiceKinds.StaffMeal, branchId: _vanakId, state: TransferStates.Blocked)).Wb));
        // جستجو با ارقام فارسی، مثل جستجوی صفحه
        var (wb, _) = await Export(c, InvoiceKinds.StaffMeal, q: "۰۰۰۲۱");
        Assert.Equal(new[] { "1405-REF-00021" }, Refs(wb));
        Assert.Equal("بدون داده", wb.Worksheet("ریز اقلام").Cell(2, 1).GetString()); // داخلی: قلمی ندارد
        Assert.Equal(new[] { "1405-REF-00030" }, Refs((await Export(c, InvoiceKinds.CenterConsumption, state: TransferStates.Pending)).Wb));

        // فیلتر بی‌نتیجه: «بدون داده» و سطر جمع صفر
        var empty = (await Export(c, InvoiceKinds.StaffMeal, q: "99999")).Wb.Worksheet("حواله‌ها");
        Assert.Equal("بدون داده", empty.Cell(2, 1).GetString());
        Assert.Equal(0m, TotalRow(empty).Cell(6).GetValue<decimal>());

        // اعتبارسنجی
        var bad = Assert.IsType<ObjectResult>(await c.Excel(From, To, InvoiceMethods.Avg, InvoiceKinds.StaffMeal, null, null, "x", null, CancellationToken.None));
        Assert.Equal(400, bad.StatusCode);
        Assert.Equal(400, Assert.IsType<ObjectResult>(await c.Excel(From, To, InvoiceMethods.Avg, "nope", null, null, null, null, CancellationToken.None)).StatusCode);
        Assert.Equal(400, Assert.IsType<ObjectResult>(await c.Excel(To, From, InvoiceMethods.Avg, InvoiceKinds.StaffMeal, null, null, null, null, CancellationToken.None)).StatusCode);
    }

    [Fact]
    public async Task Export_KindOff_400WithReason_NoErpRead()
    {
        _s.StaffMealFacilityId = 0;
        using var db = new AppDbContext(_options);
        var r = Assert.IsType<ObjectResult>(await Transfers(db, Roles.Admin).Excel(From, To, InvoiceMethods.Avg, InvoiceKinds.StaffMeal, null, null, null, null, CancellationToken.None));
        Assert.Equal(400, r.StatusCode);
        Assert.Contains("خاموش", r.Value!.GetType().GetProperty("message")!.GetValue(r.Value) as string);
        Assert.Empty(_erp.IssuanceListCalls);
    }

    // ---------------------------------------------------------------- read-only

    [Fact]
    public async Task Export_CreatesNoDocuments_AndOnlyReadsErp()
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);
        var before = db.Invoices.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Id + "|" + i.Number + "|" + i.Status + "|" + i.Total).ToList();
        var linesBefore = db.InvoiceLines.Count();

        foreach (var role in new[] { Roles.Admin, Roles.Finance, Roles.Warehouse })
            foreach (var kind in new[] { InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption })
                await Export(Transfers(db, role), kind);

        db.ChangeTracker.Clear();
        Assert.Equal(before, db.Invoices.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Id + "|" + i.Number + "|" + i.Status + "|" + i.Total).ToList());
        Assert.Equal(linesBefore, db.InvoiceLines.Count());
        // حواله‌های در انتظار همچنان در انتظارند
        Assert.Equal(TransferStates.Pending, (await Service(db).ListAsync(InvoiceKinds.StaffMeal, Day, Day, InvoiceMethods.Avg)).Rows.Single(r => r.IssuanceId == 20).State);
        Assert.All(_erp.IssuanceListCalls, f => Assert.Equal(MealFacility, f));
    }

    // ---------------------------------------------------------------- tab 3 «اسناد صادرشده» + single document

    [Fact]
    public async Task DocumentsTabExcel_DetailSheetFirst_PerLine_FiltersByKindStatusBranchDate_ReadableName()
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);
        // یک فاکتور کالا (نباید در اکسل تب ۳ بیاید)
        _erp.Transfer(10, "2026-10-02", Tajrish, "انبار تجریش", 1044, 2, 7, (320, 1m, 1));
        Assert.Single((await Service(db).IssueRangeAsync(InvoiceKinds.Goods, Day, Day, InvoiceMethods.Avg, "anbar")).Issued);
        db.ChangeTracker.Clear();

        var c = Invoices(db, Roles.Warehouse);
        var file = Assert.IsType<FileContentResult>(await c.Excel(From, To, null, null, "staff_meal,center_consumption", CancellationToken.None));
        Assert.Equal("staff-meal-documents-2026-09-27-2026-10-07.xlsx", file.FileDownloadName);
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        var detail = wb.Worksheet(1);
        Assert.Equal("ریز فاکتورها", detail.Name);
        Assert.Equal(new[] { "ردیف", "کد", "شرح کالا", "واحد", "مقدار", "بهای واحد (ریال)", "بهای کل (ریال)" }, Headers(detail));
        var heads = detail.Column(1).CellsUsed().Select(x => x.GetString()).Where(s => s.Contains(" — ")).ToList();
        Assert.Equal(2, heads.Count);
        Assert.Contains(heads, h => h.StartsWith("غذای پرسنلی SM-050712-001 — شعبه ونک — ارسال 1405/07/11 — حواله 1405-REF-00023", StringComparison.Ordinal));
        Assert.Contains(heads, h => h.StartsWith("مصرف مرکز CC-050712-001 — مرکز — ارسال 1405/07/11", StringComparison.Ordinal));
        Assert.DoesNotContain(heads, h => h.StartsWith("کالا", StringComparison.Ordinal));
        var mealLine = detail.RowsUsed().Single(r => r.Cell(2).GetString() == "F-301");
        Assert.Equal(("چلو مرغ", "پرس", 3m, 990m, 2970m), (mealLine.Cell(3).GetString(), mealLine.Cell(4).GetString(), mealLine.Cell(5).GetValue<decimal>(), mealLine.Cell(6).GetValue<decimal>(), mealLine.Cell(7).GetValue<decimal>()));
        // «اقلام»: هر قلم با تاریخ، شماره، گیرنده
        var items = wb.Worksheet("اقلام");
        Assert.Equal(2, items.RowsUsed().Count() - 1);
        Assert.Contains(items.RowsUsed(), r => r.Cell(1).GetString() == "CC-050712-001" && r.Cell(5).GetString() == "مرکز" && r.Cell(3).GetString() == "1405/07/11");

        // فیلترهای شعبه، وضعیت، نوع و تاریخ
        static async Task<List<string>> Numbers(InvoicesController ctl, string? from, string? to, int? branch, string? status, string kind)
        {
            var f = Assert.IsType<FileContentResult>(await ctl.Excel(from, to, branch, status, kind, CancellationToken.None));
            using var w = new XLWorkbook(new MemoryStream(f.FileContents));
            return w.Worksheet("خلاصه فاکتورها").Column(1).CellsUsed().Skip(1).Select(x => x.GetString()).Where(s => s != "بدون داده").ToList();
        }
        Assert.Equal(new[] { "SM-050712-001" }, await Numbers(c, From, To, _vanakId, null, "staff_meal,center_consumption"));
        Assert.Equal(new[] { "CC-050712-001" }, await Numbers(c, From, To, null, null, "center_consumption"));
        Assert.Empty(await Numbers(c, From, To, null, InvoiceStatuses.Cancelled, "staff_meal,center_consumption"));
        Assert.Empty(await Numbers(c, "2026-10-04", To, null, null, "staff_meal,center_consumption"));
        Assert.Equal("center-consumption-documents.xlsx", Assert.IsType<FileContentResult>(await c.Excel(null, null, null, null, "center_consumption", CancellationToken.None)).FileDownloadName);
        Assert.Equal("branch-invoices.xlsx", Assert.IsType<FileContentResult>(await c.Excel(null, null, null, null, null, CancellationToken.None)).FileDownloadName);
    }

    [Fact]
    public async Task SingleDocumentExcel_BothStaffMealKinds_TitlePerKind_ReadableName()
    {
        using var db = new AppDbContext(_options);
        await IssueSome(db);
        var c = Invoices(db, Roles.Warehouse);
        foreach (var (kind, title, prefix, recipientLabel, recipient) in new[]
        {
            (InvoiceKinds.StaffMeal, "فاکتور غذای پرسنلی ارسالی به شعبه", "staff-meal-invoice-SM-", "شعبه گیرنده:", "شعبه ونک"),
            (InvoiceKinds.CenterConsumption, "برآورد ریالی مصرف پرسنلی مرکز", "center-consumption-CC-", "گیرنده:", "مرکز")
        })
        {
            var id = db.Invoices.Single(i => i.Kind == kind).Id;
            var file = Assert.IsType<FileContentResult>(await c.InvoiceExcel(id, CancellationToken.None));
            Assert.StartsWith(prefix, file.FileDownloadName);
            using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
            var ws = wb.Worksheet(1);
            Assert.Equal(title, ws.Cell(1, 4).GetString());
            Assert.Contains(ws.CellsUsed(), x => x.GetString() == recipientLabel);
            Assert.Contains(ws.CellsUsed(), x => x.GetString() == recipient);
            Assert.DoesNotContain(ws.CellsUsed(), x => x.GetString().Contains("٪ افزایش"));
        }
    }

    // ---------------------------------------------------------------- UI wiring

    [Fact]
    public void Ui_ExcelButtonsInEachTabToolbar_WiredToEndpoints_DisabledWhileRunning()
    {
        var root = ProjectRoot();
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "app.js"));
        foreach (var p in new[] { "sm", "cc", "sd" })
        {
            var pane = html.IndexOf("id=\"m-pane-" + p + "\"", StringComparison.Ordinal);
            var row = html.IndexOf("class=\"btn-row\"", pane, StringComparison.Ordinal);
            var btn = html.IndexOf("id=\"" + p + "-xls\"", StringComparison.Ordinal);
            Assert.True(pane > 0 && row > pane && btn > row && btn < html.IndexOf("</div>", row, StringComparison.Ordinal), p);
        }
        Assert.Contains("'/api/transfers/excel?'", js);
        Assert.Contains("P.el('xls').disabled = !P.data || !!P.data.disabled || !!P.xbusy", js);
        Assert.Contains("busyDownload($('#sd-xls')", js);
        Assert.Contains("busyDownload(e.target.closest('[data-dxls]')", js);
    }

    // ---------------------------------------------------------------- stubs

    private static string ProjectRoot([CallerFilePath] string path = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    private sealed class NoStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => throw new InvalidOperationException("خروجی نباید موجودی بخواند");
    }

    /// <summary>فقط خواننده؛ کلاینت خام ERP (مسیر نوشتن احتمالی) پرتاب می‌کند.</summary>
    private sealed class StubFactory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public StubFactory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new InvalidOperationException("ERP write path must not be used");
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
