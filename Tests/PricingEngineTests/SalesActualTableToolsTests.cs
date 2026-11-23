using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «فروش واقعی روز»: جستجو، ستون‌های کد ERP و کد سپیدز، خروجی اکسل (پلن plan-ns-shemroon-branch-sales-actual-table-tools، ۲۰۲۶-۱۱-۲۳).
/// همه‌ی ردیف‌های جدول ورودی/خروجی: ردیف سپیدز، دو کالای سپیدز، فقط اکسل، اتصال نادیده، جستجو (متنی UI)، اکسل و روز خالی.
/// فقط دیتابیس اپ (SQLite در حافظه)؛ هیچ ERP یا سپیدز.
/// </summary>
public class SalesActualTableToolsTests : IDisposable
{
    private static readonly DateOnly D = new(2026, 11, 21);
    private const int Fid = 11;

    private readonly SqliteConnection _appConn = new("DataSource=:memory:");
    private readonly SqliteConnection _branchConn = new("DataSource=:memory:");

    public SalesActualTableToolsTests()
    {
        _appConn.Open();
        using (var db = NewAppDb()) db.Database.EnsureCreated();
        _branchConn.Open();
        using (var db = NewBranchDb()) db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _appConn.Dispose();
        _branchConn.Dispose();
    }

    private AppDbContext NewAppDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_appConn).Options);
    private BranchDbContext NewBranchDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_branchConn).Options);

    private void Map(long number, int? pfa, string pfaCode, bool confirmed = true, bool ignored = false)
    {
        using var db = NewAppDb();
        db.SepidzItemMaps.Add(new SepidzItemMap
        {
            ItemNumber = number, ItemTitle = "سپیدز " + number, PfaId = pfa, PfaCode = pfaCode, PfaTitle = "PFA " + pfa,
            Confirmed = confirmed, Ignored = ignored, Source = SepidzItemMapSources.Manual, UpdatedBy = "t"
        });
        db.SaveChanges();
    }

    private void Sale(int item, string name, decimal qty, decimal price, DateOnly? date = null, int facility = Fid, string unit = "عدد")
    {
        using var db = NewBranchDb();
        db.SalesActualEntries.Add(new SalesActualEntry
        {
            FacilityId = facility, ItemId = item, ItemName = name, SaleDate = date ?? D, QtySold = qty, Price = price, UnitTitle = unit,
            CategoryTitle = "دسته", ProductTitle = "محصول"
        });
        db.SaveChanges();
    }

    private (SalesActualController Controller, BranchDbContext Db, AppDbContext App) Controller(bool withCodes = true)
    {
        var db = NewBranchDb();
        var app = NewAppDb();
        var c = new SalesActualController(db, null!, null!, null!, withCodes ? new SalesActualCodeSource(app) : null)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        return (c, db, app);
    }

    private async Task<List<SalesActualItemDto>> Day(DateOnly? date = null, bool withCodes = true)
    {
        var (c, db, app) = Controller(withCodes);
        using (db) using (app)
        {
            var ok = Assert.IsType<OkObjectResult>(await c.Get(Fid, date ?? D));
            return Assert.IsAssignableFrom<List<SalesActualItemDto>>(ok.Value);
        }
    }

    // ------------------------------------------------------------------ ستون‌های کد

    [Fact]
    public async Task SepidzRow_ErpCodeFromConfirmedMap_SepidzCodeListed()
    {
        Map(5021003, 500, "5007003");
        Sale(500, "آمریکانو", 3, 1000);

        var r = Assert.Single(await Day());
        Assert.Equal("5007003", r.ErpCode);
        Assert.Equal("5021003", r.SepidzCodes);
        // فیلدهای قبلی بدون تغییر
        Assert.Equal(500, r.ItemId);
        Assert.Equal("آمریکانو", r.ItemName);
        Assert.Equal(3m, r.QtySold);
        Assert.Equal(1000m, r.Price);
        Assert.Equal("عدد", r.UnitTitle);
        Assert.Equal("دسته", r.CategoryTitle);
        Assert.Equal("محصول", r.ProductTitle);
        Assert.Equal(D, r.SaleDate);
    }

    [Fact]
    public async Task TwoSepidzItems_SamePfa_BothCodesJoinedInOrder()
    {
        Map(5021009, 500, "5007003");
        Map(5021003, 500, "5007003");
        Sale(500, "آمریکانو", 3, 1000);

        var r = Assert.Single(await Day());
        Assert.Equal("5007003", r.ErpCode);
        Assert.Equal("5021003، 5021009", r.SepidzCodes);
    }

    [Fact]
    public async Task ExcelOnly_NoMap_ErpCodeFromKnownCode_ThenPfaId_SepidzEmpty()
    {
        using (var app = NewAppDb())
        {
            var run = new HifoRun { RunDate = D, SavedBy = "t" };
            run.Items.Add(new HifoRunItem { PfaId = 600, ProductId = 1, Code = "5009001", Title = "سالاد", Kind = "final" });
            app.HifoRuns.Add(run);
            app.SaveChanges();
        }
        Sale(600, "سالاد", 2, 500);
        Sale(700, "کالای بی‌کد", 1, 100);

        var rows = await Day();
        var known = rows.Single(x => x.ItemId == 600);
        Assert.Equal("5009001", known.ErpCode);
        Assert.Equal("", known.SepidzCodes);
        var bare = rows.Single(x => x.ItemId == 700);
        Assert.Equal("700", bare.ErpCode);
        Assert.Equal("", bare.SepidzCodes);
    }

    [Fact]
    public async Task IgnoredAndUnconfirmedMaps_NotListed()
    {
        Map(5021003, 500, "5007003");
        Map(5021004, 500, "9999999", ignored: true);
        Map(5021005, 500, "8888888", confirmed: false);
        Map(5021006, 501, "5007004", ignored: true);
        Sale(500, "آمریکانو", 3, 1000);
        Sale(501, "لاته", 1, 2000);

        var rows = await Day();
        var a = rows.Single(x => x.ItemId == 500);
        Assert.Equal("5007003", a.ErpCode);
        Assert.Equal("5021003", a.SepidzCodes);
        var l = rows.Single(x => x.ItemId == 501);
        Assert.Equal("501", l.ErpCode);   // فقط اتصال نادیده: نه کد سپیدز، نه کد PfaCode آن
        Assert.Equal("", l.SepidzCodes);
    }

    [Fact]
    public async Task Period_AlsoCarriesCodes()
    {
        Map(5021003, 500, "5007003");
        Sale(500, "آمریکانو", 3, 1000);
        Sale(500, "آمریکانو", 4, 1000, D.AddDays(1));

        var (c, db, app) = Controller();
        using (db) using (app)
        {
            var ok = Assert.IsType<OkObjectResult>(await c.GetPeriod(Fid, D, D.AddDays(1)));
            var rows = Assert.IsAssignableFrom<List<SalesActualItemDto>>(ok.Value);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => { Assert.Equal("5007003", r.ErpCode); Assert.Equal("5021003", r.SepidzCodes); });
        }
    }

    [Fact]
    public async Task WithoutCodeSource_ErpCodeFallsBackToPfaId()
    {
        Sale(500, "آمریکانو", 3, 1000);
        var r = Assert.Single(await Day(withCodes: false));
        Assert.Equal("500", r.ErpCode);
        Assert.Equal("", r.SepidzCodes);
    }

    [Fact]
    public async Task CodeSource_EmptyInput_And_OtherFacilityRowsNotReturned()
    {
        using (var app = NewAppDb())
            Assert.Empty(await new SalesActualCodeSource(app).CodesForPfasAsync(Array.Empty<int>()));
        Sale(500, "آمریکانو", 3, 1000, facility: 44);
        Assert.Empty(await Day());
    }

    // ------------------------------------------------------------------ اکسل

    [Fact]
    public async Task Excel_DayWithRows_AllRowsWithCodesAndTotal_Rtl()
    {
        Map(5021003, 500, "5007003");
        Map(5021009, 500, "5007003");
        Sale(500, "آمریکانو", 3, 1000);
        Sale(700, "اسپرسو", 2, 1500);
        Sale(800, "زیتون", 1, 250, D.AddDays(1));   // روز دیگر: نمی‌آید

        var (c, db, app) = Controller();
        using (db) using (app)
        {
            var file = Assert.IsType<FileContentResult>(await c.Export(Fid, D));
            Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.ContentType);
            Assert.Equal("sales-actual-2026-11-21.xlsx", file.FileDownloadName);

            using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
            var ws = wb.Worksheet(SalesActualExcel.SheetName);
            Assert.True(ws.RightToLeft);
            Assert.Contains("فروش واقعی روز", ws.Cell(1, 1).GetString());
            Assert.Equal(SalesActualExcel.Headers, Enumerable.Range(1, 7).Select(i => ws.Cell(3, i).GetString()).ToArray());

            // ردیف‌ها به ترتیب نام (همه‌ی ردیف‌های روز)
            Assert.Equal("آمریکانو", ws.Cell(4, 1).GetString());
            Assert.Equal("5007003", ws.Cell(4, 2).GetString());
            Assert.Equal(XLDataType.Text, ws.Cell(4, 2).DataType);
            Assert.Equal("5021003، 5021009", ws.Cell(4, 3).GetString());
            Assert.Equal("عدد", ws.Cell(4, 4).GetString());
            Assert.Equal(3m, (decimal)ws.Cell(4, 5).GetDouble());
            Assert.Equal(1000m, (decimal)ws.Cell(4, 6).GetDouble());
            Assert.Equal(3000m, (decimal)ws.Cell(4, 7).GetDouble());

            Assert.Equal("اسپرسو", ws.Cell(5, 1).GetString());
            Assert.Equal("700", ws.Cell(5, 2).GetString());
            Assert.Equal("", ws.Cell(5, 3).GetString());
            Assert.Equal(3000m, (decimal)ws.Cell(5, 7).GetDouble());

            Assert.StartsWith(SalesActualExcel.TotalLabel, ws.Cell(6, 1).GetString());
            Assert.Contains("2", ws.Cell(6, 1).GetString());
            Assert.Equal(6000m, (decimal)ws.Cell(6, 7).GetDouble());
            Assert.True(ws.Cell(7, 1).IsEmpty());
        }
    }

    [Fact]
    public async Task Excel_EmptyDay_Persian404()
    {
        Sale(500, "آمریکانو", 3, 1000, D.AddDays(1));
        var (c, db, app) = Controller();
        using (db) using (app)
        {
            var nf = Assert.IsType<NotFoundObjectResult>(await c.Export(Fid, D));
            var message = nf.Value!.GetType().GetProperty("message")!.GetValue(nf.Value) as string;
            Assert.Equal(SalesActualController.EmptyDayExportMessage, message);
            Assert.Contains("فروشی برای این روز ثبت نشده", message);
        }
    }

    // ------------------------------------------------------------------ UI (بررسی متنی)

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Html() => File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "saleschanges.html"));

    [Fact]
    public void Ui_TableHasCodeColumns_IdsKept()
    {
        var html = Html();
        Assert.Contains("<thead><tr><th>کالا</th><th>کد ERP</th><th>کد سپیدز</th><th>واحد</th><th>تعداد فروش</th><th>قیمت واحد</th><th>قیمت کل</th></tr></thead>", html);
        Assert.Contains("<table id=\"salesTable\"", html);
        Assert.Contains("<tbody id=\"salesTableBody\"></tbody>", html);
        Assert.Contains("id=\"salesEmpty\"", html);
        Assert.Contains("id=\"sepidzResult\"", html);
        Assert.Contains("id=\"scKpis\" hidden style=\"display:none\"", html);
        var fn = Fn(html, "async function loadSalesDay(", "// ---------- تب ۲");
        Assert.Contains("r.erpCode", fn);
        Assert.Contains("r.sepidzCodes", fn);
        Assert.Contains("escHtml(r.itemName)", fn);
        Assert.Contains("'/api/branch/SalesActual?facilityId=' + facilityId + '&date=' + date", fn);
    }

    [Fact]
    public void Ui_Search_NameOrEitherCode_Normalized_WithCount()
    {
        var html = Html();
        Assert.Contains("id=\"salesSearch\"", html);
        Assert.Contains("oninput=\"applySalesFilter()\"", html);
        Assert.Contains("id=\"salesCount\"", html);
        var norm = Fn(html, "function normSalesSearch(", "function salesSearchText(");
        Assert.Contains(".replace(/\\u064A/g, '\\u06CC')", norm);   // ي → ی
        Assert.Contains(".replace(/\\u0643/g, '\\u06A9')", norm);   // ك → ک
        Assert.Contains(".replace(/\\u200C/g, '')", norm);           // نیم‌فاصله
        var text = Fn(html, "function salesSearchText(", "function applySalesFilter(");
        Assert.Contains("[r.itemName, r.erpCode, r.sepidzCodes]", text);
        var apply = Fn(html, "function applySalesFilter(", "async function exportSalesDay(");
        Assert.Contains("' از ' + faNum(total) + ' کالا'", apply);
        Assert.Contains("tr.hidden = !ok;", apply);
        Assert.Contains("کالایی با این جستجو پیدا نشد", apply);
        // جستجو بعد از هر بارگذاری دوباره اعمال می‌شود
        Assert.Contains("applySalesFilter();", Fn(html, "async function loadSalesDay(", "// ۲۰۲۶-۱۱-۲۳: جستجوی سمت کاربر"));
    }

    [Fact]
    public void Ui_ExportButton_CallsExportEndpoint_ForShownDay()
    {
        var html = Html();
        Assert.Contains("id=\"salesExportBtn\" onclick=\"exportSalesDay()\"", html);
        Assert.Contains(">خروجی اکسل</button>", html.Substring(html.IndexOf("id=\"salesExportBtn\"", StringComparison.Ordinal)));
        var fn = Fn(html, "async function exportSalesDay(", "// ---------- تب ۲");
        Assert.Contains("'/api/branch/SalesActual/export?facilityId=' + facilityId + '&date=' + date", fn);
        Assert.Contains("salesShownDate", fn);
    }

    private static string Fn(string html, string start, string end)
    {
        var s = html.IndexOf(start, StringComparison.Ordinal);
        Assert.True(s >= 0, "missing " + start);
        var e = html.IndexOf(end, s + start.Length, StringComparison.Ordinal);
        Assert.True(e > s, "missing " + end);
        return html.Substring(s, e - s);
    }
}
