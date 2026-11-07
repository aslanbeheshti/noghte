using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «جزئیات محاسبه»ی یک غذا در تب «فودکاست ٪ (سپیدز)»: همان داده‌ی GetDailyAsync، برابر ردیف غذا، و اکسل با فرمول‌های زنده
/// (نمونه‌ی HIFO-food-cost-10-day-example.xlsx).
/// </summary>
public class HifoDishBreakdownTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 30);
    private const int Kabab = 900, Pasta = 901;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());
    private readonly int _tajrish, _jordan;

    public HifoDishBreakdownTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        var t = new Branch { Title = "انبار شعبه تجریش", ErpFacilityId = 11 };
        var j = new Branch { Title = "انبار شعبه جردن", ErpFacilityId = 37 };
        db.Branches.AddRange(t, j);
        db.SaveChanges();
        _tajrish = t.Id; _jordan = j.Id;
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, SepidzTitle = "شیکاگو گریل قائم", BranchId = t.Id, Source = SepidzMapSources.Alias },
            new SepidzBranchMap { SepidzBranchId = 11, SepidzTitle = "فرش باکس جردن", BranchId = j.Id, Source = SepidzMapSources.Auto });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    private static DateOnly Oct(int d) => new(2026, 10, d);

    private void SeedRun(DateOnly date, params (int Pfa, decimal? Hifo)[] items)
    {
        using var db = Db();
        db.HifoRuns.Add(new HifoRun
        {
            RunDate = date, SavedBy = "admin",
            Items = items.Select(i => new HifoRunItem
            {
                PfaId = i.Pfa, ProductId = i.Pfa, Code = i.Pfa == Kabab ? "5001001" : "5003003", Title = i.Pfa == Kabab ? "استیک سینه مرغ" : "پاستا",
                Kind = ProductKinds.Final, Unit = "عدد", HifoPrice = i.Hifo, HifoSource = HifoSources.Bom
            }).ToList()
        });
        db.SaveChanges();
    }

    private void Sale(DateOnly day, int sepidzBranch, long item, decimal qty, decimal net)
    {
        using var db = Db();
        db.SepidzItemSales.Add(new SepidzItemSale
        {
            SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = "کالا " + item, Quantity = qty,
            GrossTotal = net, NetSales = net, FetchedBy = "t"
        });
        db.SaveChanges();
    }

    private void Link(long item, int pfa)
    {
        using var db = Db();
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = item, ItemTitle = "کالا " + item, PfaId = pfa, Confirmed = true, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    private async Task<DishBreakdown> Breakdown(DateOnly from, DateOnly to, int pfa, int? branch = null)
    {
        using var db = Db();
        var (b, err, nf) = await new HifoDishBreakdownService(db, new HifoFoodCostService(db, () => Today)).GetDishBreakdownAsync(new FoodCostQuery { From = from, To = to, BranchId = branch }, pfa);
        Assert.Null(err);
        Assert.False(nf);
        return b!;
    }

    private async Task<FoodCostLine> FcLine(DateOnly from, DateOnly to, int pfa, int? branch = null)
    {
        using var db = Db();
        var (r, err) = await new HifoFoodCostService(db, () => Today).GetAsync(new FoodCostQuery { From = from, To = to, BranchId = branch });
        Assert.Null(err);
        return r!.Dishes.Single(d => d.PfaId == pfa);
    }

    /// <summary>همان ۱۰ روز و ۲ اجرای نمونه‌ی اکسل: روز ۱ بدون اجرا، اجراها روز ۲ (۳٬۷۰۰٬۰۰۰) و روز ۶ (۳٬۹۰۰٬۰۰۰)</summary>
    private void SeedSample()
    {
        SeedRun(Oct(2), (Kabab, 3_700_000m));
        SeedRun(Oct(6), (Kabab, 3_900_000m));
        Link(1, Kabab);
        var days = new (int D, decimal Q, decimal N)[]
        {
            (1, 10, 96_000_000), (2, 12, 116_400_000), (3, 8, 77_600_000), (4, 15, 144_000_000), (5, 9, 87_300_000),
            (6, 14, 137_200_000), (7, 11, 106_700_000), (8, 16, 156_800_000), (9, 7, 68_600_000), (10, 13, 127_400_000)
        };
        foreach (var (d, q, n) in days) Sale(Oct(d), 2, 1, q, n);
    }

    // ======================= ماتریس طرح =======================

    [Fact]
    public async Task SampleReplica_MatchesTheTenDayWorkbook()
    {
        SeedSample();
        var b = await Breakdown(Oct(1), Oct(10), Kabab);
        var p = b.Period;
        Assert.Equal(39.21m, p.FoodCostPct);
        Assert.Equal(400_700_000m, p.HifoCostTotal);
        Assert.Equal(1_022_000_000m, p.CoveredNet);
        Assert.Equal(105m, p.CoveredQuantity);
        Assert.Equal(3_816_190m, Math.Round(p.AvgHifoCost!.Value, 0));
        Assert.Equal(9_733_333m, Math.Round(p.AvgCoveredPrice!.Value, 0));
        Assert.Equal(9_721_739m, Math.Round(p.AvgPriceAllDays!.Value, 0));
        Assert.Equal(39.15m, p.SimpleAvgPct);
        Assert.Equal(39.21m, p.ControlPct);
        Assert.Equal("۹ از ۱۰ روز", p.CoverageText);
        Assert.Equal(9, p.CoveredDays);
        Assert.Equal(10, p.SalesDays);

        Assert.Equal(new[] { ("2026-10-02", 3_700_000m, 4), ("2026-10-06", 3_900_000m, 5) },
            b.Runs.Select(r => (r.RunDate, r.HifoUnitCost!.Value, r.Days)));
        Assert.Equal(10, b.Days.Count);
        var d1 = b.Days[0];
        Assert.False(d1.Covered);
        Assert.Equal(HifoFoodCostService.ReasonNoRun, d1.Reason);
        Assert.Equal(0m, d1.DayCost);
        Assert.Equal(0m, d1.CoveredNet);
        Assert.Null(d1.HifoUnitCost);
        var d6 = b.Days.Single(d => d.Date == "2026-10-06");
        Assert.Equal(3_900_000m, d6.HifoUnitCost);
        Assert.Equal(9_800_000m, d6.UnitPrice);
        Assert.Equal(54_600_000m, d6.DayCost);
        Assert.Equal(39.80m, d6.FoodCostPct);
        Assert.Equal("2026-10-06", d6.HifoRunDate);
        Assert.Equal("استیک سینه مرغ", b.Title);
        Assert.Equal("5001001", b.Code);
        Assert.Equal(HifoDishBreakdownService.AllBranches, b.BranchTitle);
        // روز بی‌پوشش: نکته فقط تاریخ و اثرش (بیرون از بهای کل و فروش خالص پوشش‌دار)؛ شمار و علت را هشدار تب فودکاست می‌گوید
        Assert.Contains(b.Notes, n => n.Contains("1405/07/09") && n.Contains("فروش خالص پوشش‌دار"));
        Assert.Contains(b.Warnings, w => w.Contains("بدون HIFO") && w.Contains(HifoFoodCostService.ReasonNoRun));
        Assert.DoesNotContain(b.Notes, n => n.Contains(HifoFoodCostService.ReasonNoRun));

        // برابر ردیف تب فودکاست
        var line = await FcLine(Oct(1), Oct(10), Kabab);
        Assert.Equal(line.FoodCostPct, p.FoodCostPct);
        Assert.Equal(line.HifoCost, p.AvgHifoCost);
        Assert.Equal(line.AvgPrice, p.AvgPriceAllDays);
        Assert.Equal(line.Quantity, p.Quantity);
        Assert.Equal(line.NetSales, p.NetSales);
    }

    [Fact]
    public async Task EqualsFcLine_AllBranchesAndBranchFilter_WithPartialCoverage()
    {
        SeedRun(Oct(3), (Kabab, 400_000m), (Pasta, 250_000m));
        SeedRun(Oct(5), (Kabab, 470_000m), (Pasta, 260_000m));
        Link(1, Kabab); Link(2, Pasta); Link(3, Kabab); // دو کالای سپیدز به یک غذا
        Sale(Oct(2), 2, 1, 4, 2_500_000m);   // بدون اجرا
        Sale(Oct(3), 2, 1, 10, 6_000_000m);
        Sale(Oct(3), 11, 1, 7, 4_480_000m);
        Sale(Oct(4), 11, 3, 3, 1_710_000m);
        Sale(Oct(5), 2, 1, 6, 3_660_000m);
        Sale(Oct(5), 11, 1, 9, 5_400_000m);
        Sale(Oct(5), 2, 2, 5, 1_000_000m);

        foreach (var branch in new int?[] { null, _tajrish, _jordan })
        {
            var b = await Breakdown(Oct(1), Oct(6), Kabab, branch);
            var line = await FcLine(Oct(1), Oct(6), Kabab, branch);
            Assert.Equal(line.FoodCostPct, b.Period.FoodCostPct);
            Assert.Equal(line.FoodCostPct, b.Period.ControlPct);
            Assert.Equal(line.Quantity, b.Period.Quantity);
            Assert.Equal(line.NetSales, b.Period.NetSales);
            Assert.Equal(line.HifoCost, b.Period.AvgHifoCost);
            Assert.Equal(line.AvgPrice, b.Period.AvgPriceAllDays);
            Assert.Equal(line.CoveredDays, b.Period.CoveredDays);
            Assert.Equal(line.SalesDays, b.Period.SalesDays);
            Assert.Equal(line.Warnings, b.Warnings);
            // FC% = بهای کل ÷ فروش خالص پوشش‌دار
            Assert.Equal(Math.Round(b.Period.HifoCostTotal / b.Period.CoveredNet * 100m, 2, MidpointRounding.AwayFromZero), b.Period.FoodCostPct);
        }

        var all = await Breakdown(Oct(1), Oct(6), Kabab);
        Assert.Equal(39m, all.Period.Quantity);
        Assert.Equal("۳ از ۴ روز", all.Period.CoverageText);
        Assert.Equal(10m * 400_000 + 7 * 400_000 + 3 * 400_000 + 15 * 470_000, all.Period.HifoCostTotal);
        var t = await Breakdown(Oct(1), Oct(6), Kabab, _tajrish);
        Assert.Equal(20m, t.Period.Quantity);
        Assert.Equal("انبار شعبه تجریش", t.BranchTitle);
        Assert.Equal(new[] { "2026-10-02", "2026-10-03", "2026-10-05" }, t.Days.Select(d => d.Date));
        Assert.Contains(t.Notes, n => n.Contains("انبار شعبه تجریش"));
    }

    [Fact]
    public async Task UncoveredDays_CarryTheFcReason_AndAreExcluded()
    {
        SeedRun(Oct(3), (Pasta, 250_000m));        // کباب در این اجرا نیست
        SeedRun(Oct(5), (Kabab, null));            // کباب قیمت ندارد
        SeedRun(Oct(7), (Kabab, 400_000m));
        Link(1, Kabab);
        Sale(Oct(2), 2, 1, 1, 900_000m);  // بدون اجرا
        Sale(Oct(4), 2, 1, 2, 1_800_000m); // در اجرا نیست
        Sale(Oct(6), 2, 1, 3, 2_700_000m); // بدون قیمت
        Sale(Oct(7), 2, 1, 4, 3_200_000m); // پوشش‌دار

        var b = await Breakdown(Oct(1), Oct(7), Kabab);
        Assert.Equal(new[] { HifoFoodCostService.ReasonNoRun, HifoFoodCostService.ReasonNotInRun, HifoFoodCostService.ReasonNoPrice, null },
            b.Days.Select(d => d.Reason));
        Assert.All(b.Days.Take(3), d => { Assert.False(d.Covered); Assert.Equal(0m, d.DayCost); Assert.Equal(0m, d.CoveredNet); Assert.Null(d.FoodCostPct); });
        Assert.Equal(1_600_000m, b.Period.HifoCostTotal);
        Assert.Equal(3_200_000m, b.Period.CoveredNet);
        Assert.Equal(50m, b.Period.FoodCostPct);
        Assert.Equal((await FcLine(Oct(1), Oct(7), Kabab)).FoodCostPct, b.Period.FoodCostPct);
        Assert.Single(b.Runs);

        // هیچ روز پوشش‌داری → «—» با همان علت ردیف فودکاست
        var none = await Breakdown(Oct(1), Oct(6), Kabab);
        Assert.Null(none.Period.FoodCostPct);
        Assert.Equal((await FcLine(Oct(1), Oct(6), Kabab)).Reason, none.Period.Reason);
        Assert.Empty(none.Runs);
        Assert.Null(none.Period.SimpleAvgPct);
    }

    [Fact]
    public async Task DishWithNoSales_IsNotFound_WithPersianMessage()
    {
        SeedSample();
        using var db = Db();
        var svc = new HifoDishBreakdownService(db, new HifoFoodCostService(db, () => Today));
        var (b, err, nf) = await svc.GetDishBreakdownAsync(new FoodCostQuery { From = Oct(1), To = Oct(10) }, Pasta);
        Assert.Null(b);
        Assert.True(nf);
        Assert.Equal(HifoDishBreakdownService.NotFoundMessage, err);
        // شعبه‌ای که فروش ندارد
        Assert.True((await svc.GetDishBreakdownAsync(new FoodCostQuery { From = Oct(1), To = Oct(10), BranchId = _jordan }, Kabab)).NotFound);
        // بازه‌ی نامعتبر خطای معمولی است، نه ۴۰۴
        var bad = await svc.GetDishBreakdownAsync(new FoodCostQuery { From = Oct(10), To = Oct(1) }, Kabab);
        Assert.False(bad.NotFound);
        Assert.NotNull(bad.Error);
    }

    // ---------- کنترلر ----------

    private HifoFoodCostController Controller(AppDbContext db)
    {
        var fc = new HifoFoodCostService(db, () => Today);
        var c = new HifoFoodCostController(fc, null!, null!, null!, new NSShemroonPricingApp.Application.Services.SettingsService(db, _protector), db,
            new HifoDishBreakdownService(db, fc))
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() }
        };
        return c;
    }

    [Fact]
    public async Task Controller_Ok_404_400_AndExcelFile()
    {
        SeedSample();
        using var db = Db();
        var c = Controller(db);
        var ok = Assert.IsType<OkObjectResult>(await c.DishBreakdown(Kabab, "2026-10-01", "2026-10-10", 0, default));
        var b = Assert.IsType<DishBreakdown>(ok.Value);
        Assert.Null(b.BranchId);
        Assert.Equal(39.21m, b.Period.FoodCostPct);
        // کلیدهای camelCase که کشو می‌خواند (تنظیم پیش‌فرض JSON کنترلرها = Web)
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(ok.Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!;
        Assert.Equal(39.21m, (decimal)json["period"]!["foodCostPct"]!);
        Assert.Equal("۹ از ۱۰ روز", (string)json["period"]!["coverageText"]!);
        Assert.False((bool)json["days"]![0]!["covered"]!);
        Assert.True(json["days"]![0]!.AsObject().ContainsKey("hifoUnitCost"));
        Assert.Equal(3_900_000m, (decimal)json["days"]![5]!["hifoUnitCost"]!);
        Assert.Equal(3_700_000m, (decimal)json["runs"]![0]!["hifoUnitCost"]!);
        var nf = Assert.IsType<NotFoundObjectResult>(await c.DishBreakdown(Pasta, "2026-10-01", "2026-10-10", null, default));
        Assert.Contains(HifoDishBreakdownService.NotFoundMessage, System.Text.Json.JsonSerializer.Serialize(nf.Value, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.IsType<BadRequestObjectResult>(await c.DishBreakdown(Kabab, "bad", "2026-10-10", null, default));
        Assert.IsType<NotFoundObjectResult>(await c.DishBreakdownExcel(Pasta, "2026-10-01", "2026-10-10", null, default));

        var file = Assert.IsType<FileContentResult>(await c.DishBreakdownExcel(Kabab, "2026-10-01", "2026-10-10", _tajrish, default));
        Assert.Equal("hifo-food-cost-5001001-2026-10-01-2026-10-10.xlsx", file.FileDownloadName);
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        var title = wb.Worksheet(HifoDishBreakdownExcel.SheetName).Cell(1, 1).GetString();
        Assert.Contains("استیک سینه مرغ", title);
        Assert.Contains("5001001", title);
        Assert.Contains("1405/07/09", title);
        Assert.Contains("1405/07/18", title);
        Assert.Contains("انبار شعبه تجریش", title);
    }

    [Theory]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(Roles.Warehouse, 403, 403)]
    public async Task RoleGates_ViewAllThree_ExcelAdminFinance(string role, int view, int excel)
    {
        Assert.Equal(view, await PlatformMatrixTests.StatusFor(typeof(HifoFoodCostController), nameof(HifoFoodCostController.DishBreakdown), role));
        Assert.Equal(excel, await PlatformMatrixTests.StatusFor(typeof(HifoFoodCostController), nameof(HifoFoodCostController.DishBreakdownExcel), role));
    }

    // ---------- اکسل ----------

    private static IXLCell PeriodCell(IXLWorksheet ws, string label)
    {
        var row = ws.RangeUsed()!.RowsUsed().First(r => r.Cell(3).GetString() == label).RowNumber();
        return ws.Cell(row, 2);
    }

    [Theory]
    [InlineData("ریال")]
    [InlineData("تومان")]
    public async Task Excel_Recalculates_NoErrors_FcEqualsService_AndInputsDriveResults(string currency)
    {
        SeedSample();
        var b = await Breakdown(Oct(1), Oct(10), Kabab);
        using var wb = new XLWorkbook(new MemoryStream(HifoDishBreakdownExcel.Build(b, currency)));
        var ws = wb.Worksheet(HifoDishBreakdownExcel.SheetName);
        Assert.True(ws.RightToLeft);
        Assert.Equal("Tahoma", ws.Cell(1, 1).Style.Font.FontName);
        wb.RecalculateAllFormulas();

        var formulas = ws.CellsUsed(c => c.HasFormula).ToList();
        Assert.True(formulas.Count > 50);
        Assert.All(formulas, c => Assert.False(c.Value.IsError, c.Address + " " + c.FormulaA1));

        var fc = PeriodCell(ws, HifoDishBreakdownExcel.FoodCostLabel);
        Assert.True(fc.HasFormula);
        Assert.Equal(b.Period.FoodCostPct, Math.Round((decimal)fc.GetDouble() * 100m, 2, MidpointRounding.AwayFromZero));
        Assert.Equal(0.3915, Math.Round(PeriodCell(ws, "برای مقایسه — میانگین ساده‌ی درصدهای روزانه (در برنامه استفاده نمی‌شود)").GetDouble(), 4));
        Assert.Equal(fc.GetDouble(), PeriodCell(ws, "کنترل: بهای میانگین ÷ قیمت میانگین (باید برابر فودکاست دوره باشد)").GetDouble(), 9);
        Assert.Equal("9 از 10 روز", PeriodCell(ws, "پوشش (روزهای پوشش‌دار از کل روزهای فروش)").GetString());
        var div = currency == "تومان" ? 10d : 1d;
        Assert.Equal(400_700_000d / div, PeriodCell(ws, "بهای کل = Σ (تعداد × بهای HIFO همان روز)").GetDouble(), 3);

        // روز ۱ بدون پوشش: «خیر»؛ روزهای دیگر «بله»
        var first = ws.RangeUsed()!.RowsUsed().First(r => r.Cell(1).GetString() == "1405/07/09").RowNumber();
        Assert.Equal("خیر", ws.Cell(first, 6).GetString());
        Assert.Equal("بله", ws.Cell(first + 1, 6).GetString());
        Assert.Equal(HifoFoodCostService.ReasonNoRun, ws.Cell(first, 11).GetString());

        // جدول اجراها: کلید جلالی، بها، روزهای فروش (فرمول)؛ HIFO روز از همین جدول (INDEX/MATCH) خوانده می‌شود
        Assert.Equal("1405/07/10", ws.Cell(6, 1).GetString());
        Assert.Equal("1405/07/14", ws.Cell(7, 1).GetString());
        Assert.Equal(4d, ws.Cell(6, 3).GetDouble());
        Assert.Equal(5d, ws.Cell(7, 3).GetDouble());
        Assert.True(ws.Cell(first + 1, 5).HasFormula);
        Assert.Contains("INDEX(", ws.Cell(first + 1, 5).FormulaA1);
        Assert.Equal(3_700_000d / div, ws.Cell(first + 1, 5).GetDouble(), 3);
        Assert.Equal("1405/07/10", ws.Cell(first + 1, 10).GetString());
        Assert.Equal("", ws.Cell(first, 5).GetString());

        // تغییر بهای یک اجرا به همه‌ی روزهایش و فودکاست دوره می‌رسد
        var baseFc = fc.GetDouble();
        ws.Cell(7, 2).Value = 5_000_000d / div;
        wb.RecalculateAllFormulas();
        Assert.True(fc.GetDouble() > baseFc);
        Assert.Equal(5_000_000d / div, ws.Cell(first + 9, 5).GetDouble(), 3);
        ws.Cell(7, 2).Value = 3_900_000d / div;
        wb.RecalculateAllFormulas();
        Assert.Equal(baseFc, fc.GetDouble(), 12);

        // ورودی‌ها زنده‌اند: تغییر تعداد یا فروش خالص یک روز پوشش‌دار نتیجه را عوض می‌کند
        var before = fc.GetDouble();
        ws.Cell(first + 1, 2).Value = 40; // روز ۲: ۱۲ → ۴۰
        wb.RecalculateAllFormulas();
        var afterQty = fc.GetDouble();
        Assert.NotEqual(before, afterQty);
        Assert.True(afterQty > before);
        ws.Cell(first + 1, 3).Value = 500_000_000d / div;
        wb.RecalculateAllFormulas();
        Assert.NotEqual(afterQty, fc.GetDouble());
    }

    [Fact]
    public async Task Excel_NoCoveredDay_StillRecalculatesWithoutErrors()
    {
        SeedRun(Oct(9), (Kabab, 400_000m));
        Link(1, Kabab);
        Sale(Oct(2), 2, 1, 3, 2_700_000m);
        var b = await Breakdown(Oct(1), Oct(3), Kabab);
        using var wb = new XLWorkbook(new MemoryStream(HifoDishBreakdownExcel.Build(b, "ریال")));
        wb.RecalculateAllFormulas();
        var ws = wb.Worksheet(HifoDishBreakdownExcel.SheetName);
        Assert.All(ws.CellsUsed(c => c.HasFormula), c => Assert.False(c.Value.IsError, c.Address + " " + c.FormulaA1));
        Assert.Equal("", PeriodCell(ws, HifoDishBreakdownExcel.FoodCostLabel).GetString());
    }

    /// <summary>برگشت از فروش (فروش خالص کل ≤ ۰ با فروش پوشش‌دار > ۰) و تخفیف کامل (فروش خالص ۰): فودکاست «—» مثل Acc.ToLine</summary>
    [Theory]
    [InlineData(-2_000_000, 1_000_000)] // روز ۱ برگشت (بی‌پوشش)، روز ۲ پوشش‌دار
    [InlineData(0, 0)]                  // روز ۱ بی‌فروش خالص، روز ۲ تخفیف کامل
    public async Task NonPositiveNet_FcNull_ControlNull_ExcelFcEmpty(int day1Net, int day2Net)
    {
        SeedRun(Oct(2), (Kabab, 400_000m));
        Link(1, Kabab);
        Sale(Oct(1), 2, 1, 1, day1Net);
        Sale(Oct(2), 2, 1, 2, day2Net);
        var b = await Breakdown(Oct(1), Oct(2), Kabab);
        var line = await FcLine(Oct(1), Oct(2), Kabab);
        Assert.Null(line.FoodCostPct);
        Assert.Null(b.Period.FoodCostPct);
        Assert.Null(b.Period.ControlPct);
        Assert.Null(b.Period.AvgCoveredPrice);
        Assert.Null(b.Period.AvgPriceAllDays);
        Assert.Equal(HifoFoodCostService.ReasonZeroSales, b.Period.Reason);

        using var wb = new XLWorkbook(new MemoryStream(HifoDishBreakdownExcel.Build(b, "ریال")));
        wb.RecalculateAllFormulas();
        var ws = wb.Worksheet(HifoDishBreakdownExcel.SheetName);
        Assert.All(ws.CellsUsed(c => c.HasFormula), c => Assert.False(c.Value.IsError, c.Address + " " + c.FormulaA1));
        Assert.Equal("", PeriodCell(ws, HifoDishBreakdownExcel.FoodCostLabel).GetString());
        Assert.Equal("", PeriodCell(ws, "کنترل: بهای میانگین ÷ قیمت میانگین (باید برابر فودکاست دوره باشد)").GetString());
        Assert.Equal("", PeriodCell(ws, "قیمت فروش میانگین روزهای پوشش‌دار").GetString());
        Assert.Equal("", PeriodCell(ws, "ستون «میانگین قیمت فروش» در جدول برنامه (همه‌ی روزها)").GetString());
    }

    [Fact]
    public async Task IncompleteDay_IsFlaggedInDayRow_AndExcelReason_NotDuplicatedInNotes()
    {
        using (var db = Db())
        {
            db.HifoRuns.Add(new HifoRun
            {
                RunDate = Oct(2), SavedBy = "admin",
                Items = { new HifoRunItem { PfaId = Kabab, ProductId = Kabab, Code = "5001001", Title = "استیک سینه مرغ", Kind = ProductKinds.Final, Unit = "عدد", HifoPrice = 400_000m, HifoSource = HifoSources.Bom, Incomplete = true } }
            });
            db.SaveChanges();
        }
        Link(1, Kabab);
        Sale(Oct(2), 2, 1, 2, 1_000_000m);
        var b = await Breakdown(Oct(2), Oct(2), Kabab);
        Assert.True(Assert.Single(b.Days).Incomplete);
        Assert.Single(b.Notes.Concat(b.Warnings), x => x == HifoDishBreakdownService.IncompleteNote);
        using var wb = new XLWorkbook(new MemoryStream(HifoDishBreakdownExcel.Build(b, "ریال")));
        var ws = wb.Worksheet(HifoDishBreakdownExcel.SheetName);
        Assert.Contains(ws.Column(11).CellsUsed(), c => c.GetString() == "ناقص — " + HifoDishBreakdownService.IncompleteNote);
    }

    [Fact]
    public void FrontEnd_DetailButtonOpensDrawer_ExcelOnlyForWriters()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "hifo.js"));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        Assert.Contains("data-fcdet=", js);
        Assert.Contains("'/api/hifo/food-cost/dish/' + pfaId + '?' + q", js);
        Assert.Contains("'/api/hifo/food-cost/dish/' + pfaId + '/excel?' + q", js);
        Assert.Contains("(canWrite() ? '<button type=\"button\" class=\"btn ghost\" id=\"fc-dxls\">", js);
        // دکمه پیش از باز/بسته کردن ردیف بررسی می‌شود
        Assert.True(js.IndexOf("closest('[data-fcdet]')", StringComparison.Ordinal) < js.IndexOf("closest('tr[data-fcrow]')", StringComparison.Ordinal));
        Assert.Contains("<span class=\"sr-only\">جزئیات محاسبه</span>", html);
        // دکمه‌ی فقط‌آیکن با title، کشو از مسیر مشترک app.js (بستن با دکمه/پس‌زمینه/Escape فوکوس را برمی‌گرداند)، پاسخ کهنه نادیده
        Assert.Contains("title=\"جزئیات محاسبه\">' + UI.icon('list-details') + '</button>'", js);
        Assert.Contains("App.openDrawerShell(btn)", js);
        Assert.Contains("if (seq !== F.detSeq) return;", js);
        Assert.DoesNotContain("onkeydown", js);
        Assert.Contains("UI.skeleton($('#fc-body'), 10, 6)", js);
        var app = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "app.js"));
        Assert.Contains("App.openDrawerShell = openDrawerShell;", app);
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
