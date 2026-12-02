using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// «فودکاست ٪ — مدل دوم»: بهای هر روز فروش = BOM همان روز × قیمت HIFO مواد اولیه‌ی اجرای ذخیره‌شده‌ی روز ارزیابی.
/// همه‌ی ردیف‌های ماتریس طرح، حالت افزودنی موتور (خاموش = بدون تغییر)، یک بار خواندن اجزای هر BOM، نقش‌ها و اکسل.
/// </summary>
public class HifoModel2Tests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 30);
    private static readonly DateOnly Eval = new(2026, 10, 20);
    // ERP جعلی: غذا 500 (PFA 5000)، غذای دوم 600 (PFA 6000)، ماده اولیه 100 و 101 (PFA 1000 و 1010)، نیمه‌ساخته 300 (PFA 3000)
    private const int Steak = 5000, Pasta = 6000, Chicken = 1000, Sauce = 1010, Semi = 3000;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _tajrish, _jordan;

    public HifoModel2Tests()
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

    // ======================= داده‌ی آزمون =======================

    private void SeedRun(DateOnly date, params (int Pfa, string Kind, decimal? Hifo)[] items)
    {
        using var db = Db();
        db.HifoRuns.Add(new HifoRun
        {
            RunDate = date, SavedBy = "admin",
            Items = items.Select(i => new HifoRunItem
            {
                PfaId = i.Pfa, ProductId = i.Pfa / 10, Code = "c" + i.Pfa, Title = i.Pfa == Steak ? "استیک سینه مرغ" : i.Pfa == Pasta ? "پاستا" : "کالا " + i.Pfa,
                Kind = i.Kind, Unit = i.Kind == ProductKinds.Final ? "عدد" : "کیلوگرم", HifoPrice = i.Hifo,
                HifoSource = i.Kind == ProductKinds.Raw ? HifoSources.Last : HifoSources.Bom, Incomplete = false
            }).ToList()
        });
        db.SaveChanges();
    }

    private void Link(long item, int pfa)
    {
        using var db = Db();
        db.SepidzItemMaps.Add(new SepidzItemMap { ItemNumber = item, ItemTitle = "کالا " + item, PfaId = pfa, Confirmed = true, Source = SepidzItemMapSources.Manual });
        db.SaveChanges();
    }

    private void Sale(DateOnly day, int sepidzBranch, long item, decimal qty, decimal net)
    {
        using var db = Db();
        db.SepidzItemSales.Add(new SepidzItemSale
        {
            SaleDate = day, SepidzBranchId = sepidzBranch, ItemNumber = item, ItemTitle = "کالا " + item, Quantity = qty,
            GrossTotal = net, TotalDiscount = 0, NetSales = net, FetchedBy = "t"
        });
        db.SaveChanges();
    }

    private static FakeErpReader Erp() => new FakeErpReader()
        .Product(500, 3, "5002005", "استیک سینه مرغ", 1, "عدد")
        .Product(600, 3, "5003003", "پاستا", 1, "عدد")
        .Product(300, 2, "3001", "سس آماده", 2, "کیلوگرم")
        .Product(100, 1, "1001", "سینه مرغ", 2, "کیلوگرم")
        .Product(101, 1, "1002", "خامه", 2, "کیلوگرم");

    /// <summary>همان ۱۰ روز کارپوشه‌ی کاربر (۱۱۵ عدد، ۱٬۱۱۸٬۰۰۰٬۰۰۰ فروش خالص)</summary>
    private static readonly (int D, decimal Q, decimal N)[] SampleDays =
    {
        (1, 10, 96_000_000), (2, 12, 116_400_000), (3, 8, 77_600_000), (4, 15, 144_000_000), (5, 9, 87_300_000),
        (6, 14, 137_200_000), (7, 11, 106_700_000), (8, 16, 156_800_000), (9, 7, 68_600_000), (10, 13, 127_400_000)
    };

    private void SeedSampleSales(long item = 1, int pfa = Steak, int branch = 2)
    {
        Link(item, pfa);
        foreach (var (d, q, n) in SampleDays) Sale(Oct(d), branch, item, q, n);
    }

    /// <summary>اجرای مدل اول (۱ مهر… = Oct 1) و اجرای روز ارزیابی (Oct 20): ماده اولیه‌ی 1000 = ۸٬۲۰۰٬۰۰۰ → ۰٫۵ کیلو = ۴٬۱۰۰٬۰۰۰</summary>
    private void SeedRuns(decimal evalChicken = 8_200_000m)
    {
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 3_700_000m), (Pasta, ProductKinds.Final, 2_000_000m), (Chicken, ProductKinds.Raw, 7_400_000m));
        SeedRun(Eval, (Steak, ProductKinds.Final, 9_999_999m), (Chicken, ProductKinds.Raw, evalChicken), (Sauce, ProductKinds.Raw, 1_000_000m));
    }

    private async Task<Model2Result> Compute(IErpReader erp, DateOnly from, DateOnly to, DateOnly? eval = null, int? branch = null)
    {
        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        return await svc.ComputeAsync(new Model2Query { From = from, To = to, EvalDate = eval ?? Eval, BranchId = branch }, erp, new Model2EngineSettings(), "fin");
    }

    private async Task<FoodCostResult> FoodCost(DateOnly from, DateOnly to, int? branch = null)
    {
        using var db = Db();
        var (r, err) = await new HifoFoodCostService(db, () => Today).GetAsync(new FoodCostQuery { From = from, To = to, BranchId = branch });
        Assert.Null(err);
        return r!;
    }

    // ======================= ماتریس طرح =======================

    [Fact]
    public async Task WorkbookReplica_PeriodFcIs4217()
    {
        SeedRuns();
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2));

        var r = await Compute(erp, Oct(1), Oct(10));
        var d = Assert.Single(r.Dishes);
        Assert.Equal(471_500_000m, d.CostTotal);
        Assert.Equal(1_118_000_000m, d.NetSales);
        Assert.Equal(115m, d.Quantity);
        Assert.Equal(4_100_000m, d.UnitCost);
        Assert.Equal(42.17m, d.FoodCostPct);
        Assert.Equal(10, d.CoveredDays);
        Assert.Equal(10, d.SalesDays);
        Assert.False(d.Incomplete);
        Assert.Null(d.Reason);
        Assert.All(d.Days, x => Assert.Equal(4_100_000m, x.UnitCost));
        Assert.Equal(new[] { "2026-09-01" }, d.BomDates);
        Assert.Equal(42.17m, r.TotalFoodCostPct);
        Assert.Equal(471_500_000m, r.TotalCost);
        Assert.Equal("2026-10-20", r.EvalDate);
        Assert.Equal(1, r.BomGroups);
        Assert.Equal(10, r.SaleDays);
        // مدل اول (اجرای Oct 1 = ۳٬۷۰۰٬۰۰۰): ۴۲۵٬۵۰۰٬۰۰۰ ÷ ۱٬۱۱۸٬۰۰۰٬۰۰۰ = ۳۸٫۰۶٪
        Assert.Equal(38.06m, d.Model1FoodCostPct);
        Assert.Equal(4.11m, d.DeltaPct);
        Assert.Equal(38.06m, r.Model1TotalFoodCostPct);
        Assert.Equal(4.11m, r.DeltaPct);
        // هیچ قیمت، کاردکس یا موجودی از ERP خوانده نشد (فقط BOM و اجزا)
        Assert.Equal(0, erp.LastPriceCalls);
        Assert.Empty(erp.InventoryCalls);
        Assert.Empty(erp.KardexCalls);
        Assert.Empty(erp.TransactionCalls);
    }

    [Fact]
    public async Task BomChangesInsideRange_EachDayUsesItsBom_IngredientsFetchedOncePerVersion()
    {
        SeedRuns(evalChicken: 10_000_000m);
        SeedSampleSales();
        var erp = Erp()
            .DatedBom(Oct(1), Oct(5), 71, Steak, "2026-09-01", 1, Ing(100, 0.2m, 2))
            .DatedBom(Oct(6), Oct(10), 72, Steak, "2026-10-06", 2, Ing(100, 0.25m, 2));

        var r = await Compute(erp, Oct(1), Oct(10));
        var d = Assert.Single(r.Dishes);
        Assert.All(d.Days.Take(5), x => { Assert.Equal(2_000_000m, x.UnitCost); Assert.Equal(1, x.BomVersion); Assert.Equal("2026-09-01", x.BomDate); });
        Assert.All(d.Days.Skip(5), x => { Assert.Equal(2_500_000m, x.UnitCost); Assert.Equal(2, x.BomVersion); Assert.Equal("2026-10-06", x.BomDate); });
        // روزهای ۱ تا ۵: ۵۴ عدد × ۲٬۰۰۰٬۰۰۰ ؛ ۶ تا ۱۰: ۶۱ × ۲٬۵۰۰٬۰۰۰
        Assert.Equal(54m * 2_000_000m + 61m * 2_500_000m, d.CostTotal);
        Assert.Equal(new[] { "2026-09-01", "2026-10-06" }, d.BomDates);
        Assert.Equal(2, r.BomGroups);
        // یک boms/{date} برای هر روز فروش؛ اجزا یک بار برای هر نسخه
        Assert.Equal(10, erp.BomsCalls.Count);
        Assert.Equal(10, erp.BomsCalls.Distinct().Count());
        Assert.Equal(2, erp.BomIngredientDateCalls.Count(c => c.PfaId == Steak));
        Assert.Equal(new[] { Oct(1), Oct(6) }, erp.BomIngredientDateCalls.Where(c => c.PfaId == Steak).Select(c => c.Date).OrderBy(x => x));

        // جزئیات: دو مجموعه‌ی قیمت با کلید تاریخ و نسخه‌ی BOM
        var (b, err) = HifoModel2Service.Breakdown(r, Steak);
        Assert.Null(err);
        Assert.Equal(2, b!.PriceSets.Count);
        Assert.Equal(new[] { 5, 5 }, b.PriceSets.Select(p => p.Days));
        Assert.Equal(new[] { 2_000_000m, 2_500_000m }, b.PriceSets.Select(p => p.UnitCost!.Value));
        Assert.Contains("v1", b.PriceSets[0].Key);
        Assert.Contains("v2", b.PriceSets[1].Key);
    }

    [Fact]
    public async Task NoRunOnEvalDate_PersianMessage_409_NoFallback()
    {
        SeedRun(Eval.AddDays(-1), (Chicken, ProductKinds.Raw, 8_200_000m));
        SeedSampleSales();
        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        var c = await svc.CheckAsync(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval });
        Assert.False(c.Ok);
        Assert.Equal(409, c.Status);
        Assert.True(c.NoRun);
        Assert.Equal("برای تاریخ " + TehranTime.ToJalali(Eval) + " اجرای HIFO ذخیره نشده؛ اول در تب «قیمت مواد اولیه» محاسبه و ذخیره کنید.", c.Error);
        var ex = await Assert.ThrowsAsync<PricingException>(() => svc.ComputeAsync(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval }, Erp(), new Model2EngineSettings(), "x"));
        Assert.Equal(c.Error, ex.Message);

        // کنترلر: 409 با noRun (برای میان‌بُر تب «قیمت مواد اولیه»)
        var ctl = Controller(db, new StubRuns());
        var res = Assert.IsType<ConflictObjectResult>(await ctl.Start(new Model2RunRequest { From = "2026-10-01", To = "2026-10-10", EvalDate = "2026-10-20" }, default));
        var json = JsonSerializer.Serialize(res.Value);
        Assert.Contains("\"noRun\":true", json);
    }

    [Theory]
    [InlineData("2026-10-01", "2026-10-21", "2026-10-20")] // پایان بازه بعد از تاریخ ارزیابی
    [InlineData("2026-10-10", "2026-10-01", "2026-10-20")] // از > تا
    [InlineData("2026-06-01", "2026-09-30", "2026-10-20")] // بیش از ۹۳ روز
    public async Task InvalidRange_400(string from, string to, string eval)
    {
        SeedRuns();
        using var db = Db();
        var ctl = Controller(db, new StubRuns());
        var res = Assert.IsType<BadRequestObjectResult>(await ctl.Start(new Model2RunRequest { From = from, To = to, EvalDate = eval }, default));
        Assert.Contains("message", JsonSerializer.Serialize(res.Value));
    }

    [Fact]
    public async Task RangeEndAfterEvalDate_PersianMessage()
    {
        SeedRuns();
        using var db = Db();
        var c = await new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today)
            .CheckAsync(new Model2Query { From = Oct(1), To = Oct(21), EvalDate = Eval });
        Assert.Equal(400, c.Status);
        Assert.Contains("باید در تاریخ ارزیابی", c.Error);
        // تاریخ ارزیابی آینده هم رد می‌شود
        var f = await new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today)
            .CheckAsync(new Model2Query { From = Oct(1), To = Oct(2), EvalDate = Today.AddDays(1) });
        Assert.Equal(400, f.Status);
    }

    [Fact]
    public async Task RawWithoutPriceInRun_PricedPartsCount_FlaggedIncomplete()
    {
        // 1010 در اجرای روز ارزیابی قیمت ندارد (null)
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 3_700_000m));
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m), (Sauce, ProductKinds.Raw, null));
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2), Ing(101, 0.1m, 2));

        var r = await Compute(erp, Oct(1), Oct(10));
        var d = Assert.Single(r.Dishes);
        Assert.Equal(4_100_000m, d.UnitCost); // فقط بخش قیمت‌دار
        Assert.True(d.Incomplete);
        Assert.Equal(42.17m, d.FoodCostPct);
        Assert.Contains(HifoModel2Service.IncompleteNote, d.Warnings);
        Assert.All(d.Days, x => Assert.True(x.Incomplete));
    }

    [Fact]
    public async Task NoPricedPartAtAll_DayUncovered_NoPriceReason()
    {
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 3_700_000m));
        SeedRun(Eval, (Sauce, ProductKinds.Raw, 1_000_000m));
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2));
        var d = Assert.Single((await Compute(erp, Oct(1), Oct(10))).Dishes);
        Assert.Null(d.FoodCostPct);
        Assert.Equal(HifoModel2Service.ReasonNoPrice, d.Reason);
        Assert.Equal(0, d.CoveredDays);
    }

    [Fact]
    public async Task BomMissingOnADay_DayUncoveredWithReason_Excluded()
    {
        SeedRuns();
        SeedSampleSales();
        // روز ۳: BOM غذا نیست (BOM کالای دیگری هست)؛ روز ۴: ERP هیچ BOMی نمی‌دهد
        var erp = Erp()
            .DatedBom(Oct(1), Oct(2), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(5), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(3), Oct(3), 90, Pasta, "2026-09-01", 1, Ing(101, 1m, 2))
            .NoBomsOn(Oct(4));

        var r = await Compute(erp, Oct(1), Oct(10));
        var d = Assert.Single(r.Dishes);
        Assert.Equal(8, d.CoveredDays);
        var d3 = d.Days.Single(x => x.Date == "2026-10-03");
        var d4 = d.Days.Single(x => x.Date == "2026-10-04");
        Assert.False(d3.Covered);
        Assert.Equal(HifoModel2Service.ReasonNoBom, d3.Reason);
        Assert.Equal("BOM این روز در ERP نیست", d4.Reason);
        Assert.Equal(0m, d3.DayCost);
        // روزهای ۳ و ۴ (۸ و ۱۵ عدد؛ ۷۷٬۶ و ۱۴۴ میلیون) بیرون
        Assert.Equal((115m - 23m) * 4_100_000m, d.CostTotal);
        Assert.Equal(1_118_000_000m - 221_600_000m, d.CoveredNet);
        Assert.Equal(Math.Round((115m - 23m) * 4_100_000m / (1_118_000_000m - 221_600_000m) * 100m, 2, MidpointRounding.AwayFromZero), d.FoodCostPct);
        Assert.Contains(d.Warnings, w => w.Contains("2 روز از 10") && w.Contains(HifoModel2Service.ReasonNoBom));
        Assert.Equal(new[] { "2026-10-04" }, r.DaysWithoutBoms);
        // قیمت ناقص نیست (BOM دارها قیمت کامل)
        Assert.False(d.Incomplete);
    }

    [Fact]
    public async Task Comparison_QtyNetAndModel1EqualTheFcTab_PerBranch()
    {
        SeedRuns();
        SeedSampleSales(item: 1, branch: 2);
        Link(2, Pasta);
        Sale(Oct(2), 2, 2, 5, 20_000_000m);
        Sale(Oct(3), 11, 2, 4, 18_000_000m);
        Sale(Oct(3), 11, 1, 3, 30_000_000m); // استیک در جردن
        var erp = Erp()
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(1), Oct(10), 81, Pasta, "2026-09-01", 1, Ing(101, 1.5m, 2));

        foreach (var branch in new int?[] { null, _tajrish, _jordan })
        {
            var r = await Compute(erp, Oct(1), Oct(10), branch: branch);
            var fc = await FoodCost(Oct(1), Oct(10), branch);
            Assert.Equal(fc.Dishes.Count, r.Dishes.Count);
            foreach (var m1 in fc.Dishes)
            {
                var m2 = r.Dishes.Single(x => x.PfaId == m1.PfaId);
                Assert.Equal(m1.Quantity, m2.Quantity);
                Assert.Equal(m1.NetSales, m2.NetSales);
                Assert.Equal(m1.AvgPrice, m2.AvgPrice);
                Assert.Equal(m1.FoodCostPct, m2.Model1FoodCostPct);
                Assert.Equal(m2.FoodCostPct - m1.FoodCostPct, m2.DeltaPct);
            }
            Assert.Equal(fc.TotalFoodCostPct, r.Model1TotalFoodCostPct);
            Assert.Equal(fc.LinkedNetSales, r.LinkedNetSales);
        }
        // پاستا: ۱٫۵ × ۱٬۰۰۰٬۰۰۰
        var all = await Compute(erp, Oct(1), Oct(10));
        Assert.Equal(1_500_000m, all.Dishes.Single(x => x.PfaId == Pasta).UnitCost);
    }

    [Fact]
    public async Task BrandMenu_SalesWeighted_EffectiveDated_GrandTotalEqualsDishTotal()
    {
        SeedRuns();
        SeedSampleSales();
        Link(2, Pasta);
        foreach (var (d, q, n) in SampleDays) Sale(Oct(d), 2, 2, q, n / 2);
        using (var db = Db())
        {
            var hb = new HifoBrand { Title = "شیکاگو گریل", FoodCostRedlinePct = 32.5m };
            db.HifoBrands.Add(hb);
            db.SaveChanges();
            var m1 = new HifoMenu { BrandId = hb.Id, Title = "منوی اصلی" };
            var m2 = new HifoMenu { BrandId = hb.Id, Title = "منوی شب" };
            db.HifoMenus.AddRange(m1, m2);
            db.SaveChanges();
            // استیک تا روز ۵ در منوی اصلی، از روز ۶ در منوی شب؛ پاستا تخصیص‌نشده
            db.HifoMenuAssignments.AddRange(
                new HifoMenuAssignment { PfaId = Steak, MenuId = m1.Id, EffectiveFrom = Oct(1) },
                new HifoMenuAssignment { PfaId = Steak, MenuId = m2.Id, EffectiveFrom = Oct(6) });
            db.SaveChanges();
        }
        var erp = Erp()
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(1), Oct(10), 81, Pasta, "2026-09-01", 1, Ing(101, 1m, 2));

        var r = await Compute(erp, Oct(1), Oct(10));
        var bm = r.BrandMenu!;
        Assert.NotNull(bm);
        Assert.Equal(r.TotalFoodCostPct, bm.TotalFoodCostPct);
        Assert.Equal(r.Dishes.Sum(d => d.NetSales), bm.TotalNetSales);
        var brand = Assert.Single(bm.Brands);
        var main = brand.Menus!.Single(m => m.Title == "منوی اصلی");
        var night = brand.Menus!.Single(m => m.Title == "منوی شب");
        // روزهای ۱ تا ۵: ۵۴ عدد، ۵۲۱٬۳ میلیون؛ ۶ تا ۱۰: ۶۱ عدد، ۵۹۶٬۷ میلیون
        Assert.Equal(521_300_000m, main.NetSales);
        Assert.Equal(54m * 4_100_000m, main.HifoCostTotal);
        Assert.Equal(Math.Round(54m * 4_100_000m / 521_300_000m * 100m, 2, MidpointRounding.AwayFromZero), main.FoodCostPct);
        Assert.Equal(596_700_000m, night.NetSales);
        Assert.Equal(Math.Round((54m * 4_100_000m + 61m * 4_100_000m) / 1_118_000_000m * 100m, 2, MidpointRounding.AwayFromZero), brand.FoodCostPct);
        // ردلاین برند در گروه برند و منوهایش (نمودار و رنگ جدول مدل دوم)؛ «تخصیص‌نشده» ردلاین ندارد
        Assert.Equal(32.5m, brand.FoodCostRedlinePct);
        Assert.All(brand.Menus!, m => Assert.Equal(32.5m, m.FoodCostRedlinePct));
        Assert.Null(bm.Unassigned.FoodCostRedlinePct);
        var un = Assert.Single(bm.Unassigned.Dishes!);
        Assert.Equal(Pasta, un.PfaId);
        Assert.Equal(1_000_000m, un.HifoCost);
        Assert.Equal(new[] { "2026-10-20" }, bm.HifoRuns);
    }

    [Fact]
    public async Task BrandMenu_UncoveredReasonsUseModel2Texts()
    {
        SeedRuns();
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(9), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2)).NoBomsOn(Oct(10));
        var r = await Compute(erp, Oct(1), Oct(10));
        var l = Assert.Single(r.BrandMenu!.Unassigned.Dishes!);
        Assert.Contains(l.Warnings, w => w.Contains(HifoModel2Service.ReasonNoBom));
        Assert.DoesNotContain(l.Warnings, w => w.Contains(HifoFoodCostService.ReasonNoRun));
        Assert.Equal(r.TotalFoodCostPct, r.BrandMenu.TotalFoodCostPct);
    }

    // ======================= موتور: حالت افزودنی =======================

    private static FakeErpReader EngineErp()
    {
        var erp = Erp();
        erp.Bom(Steak, Ing(300, 0.5m, 2), Ing(101, 0.1m, 2));
        erp.Bom(Semi, Ing(100, 200m, 3)); // گرم
        erp.Conversions[(3, 2)] = 0.001m;
        erp.LastPrices[Chicken] = 7_000_000m;
        erp.LastPrices[Sauce] = 900_000m;
        return erp;
    }

    private static PricingEngineOptions Opts(bool hifo) => new() { Date = Oct(20), Today = Oct(30), ComputeHifo = hifo, PriceSource = PriceSources.Erp, MultiVariantRule = MultiVariantRules.Average };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Engine_NewOptionsOff_OutputByteIdentical(bool hifo)
    {
        var a = await new PricingEngine(EngineErp(), Opts(hifo)).RunAsync();
        var o = Opts(hifo);
        o.BomDate = o.Date; // همان روز = بدون تغییر
        var erp = EngineErp();
        var b = await new PricingEngine(erp, o).RunAsync();
        var off = Opts(hifo);
        off.BomDate = null;
        off.FixedRawPrices = null;
        var c = await new PricingEngine(EngineErp(), off).RunAsync();
        var ja = JsonSerializer.Serialize(a);
        Assert.Equal(ja, JsonSerializer.Serialize(b));
        Assert.Equal(ja, JsonSerializer.Serialize(c));
        Assert.All(erp.BomsCalls, d => Assert.Equal(Oct(20), d));
        Assert.True(erp.LastPriceCalls > 0); // مسیر عادی قیمت‌ها را می‌خواند
    }

    [Fact]
    public async Task Engine_FixedPrices_SaleDayBom_SameUnitConversionVariantAndPureBomRules()
    {
        var erp = EngineErp();
        var o = Opts(true);
        o.BomDate = Oct(3);
        o.FixedRawPrices = new Dictionary<int, decimal> { [Chicken] = 8_000_000m, [Sauce] = 1_000_000m };
        var r = await new PricingEngine(erp, o).RunAsync();
        // نیمه‌ساخته: ۲۰۰ گرم = ۰٫۲ کیلو × ۸٬۰۰۰٬۰۰۰ = ۱٬۶۰۰٬۰۰۰ ؛ غذا: ۰٫۵ × ۱٬۶۰۰٬۰۰۰ + ۰٫۱ × ۱٬۰۰۰٬۰۰۰ = ۹۰۰٬۰۰۰
        Assert.Equal(1_600_000m, r.Rows.Single(x => x.PfaId == Semi).HifoPrice);
        var steak = r.Rows.Single(x => x.PfaId == Steak);
        Assert.Equal(900_000m, steak.HifoPrice);
        Assert.False(steak.IncompleteHifo);
        Assert.Equal(HifoSources.Fixed, r.Rows.Single(x => x.PfaId == Chicken).HifoSource);
        // BOM و اجزا از روز فروش؛ هیچ قیمت خریدی خوانده نشد
        Assert.All(erp.BomsCalls, d => Assert.Equal(Oct(3), d));
        Assert.Equal(0, erp.LastPriceCalls);

        // ماده‌ی بی‌قیمت → ناقص با بخش قیمت‌دار
        var o2 = Opts(true);
        o2.BomDate = Oct(3);
        o2.FixedRawPrices = new Dictionary<int, decimal> { [Chicken] = 8_000_000m };
        var r2 = await new PricingEngine(EngineErp(), o2).RunAsync();
        var s2 = r2.Rows.Single(x => x.PfaId == Steak);
        Assert.Equal(800_000m, s2.HifoPrice);
        Assert.True(s2.IncompleteHifo);
        Assert.Contains(r2.Rows.Single(x => x.PfaId == Sauce).HifoWarnings!, w => w == HifoWarnings.NotInFixedRun);
    }

    [Fact]
    public void Engine_FixedPricesRequireHifo()
        => Assert.Throws<ArgumentException>(() => new PricingEngine(Erp(), new PricingEngineOptions { Date = Oct(1), FixedRawPrices = new Dictionary<int, decimal>() }));

    // ======================= اکسل =======================

    private static IXLCell LabelCell(IXLWorksheet ws, string label)
    {
        var row = ws.RangeUsed()!.RowsUsed().First(r => r.Cell(3).GetString() == label).RowNumber();
        return ws.Cell(row, 2);
    }

    [Theory]
    [InlineData("ریال")]
    [InlineData("تومان")]
    public async Task DishExcel_Recalculates_NoErrors_FcEqualsService_InputsDrive(string currency)
    {
        SeedRuns(evalChicken: 10_000_000m);
        SeedSampleSales();
        var erp = Erp()
            .DatedBom(Oct(1), Oct(5), 71, Steak, "2026-09-01", 1, Ing(100, 0.2m, 2))
            .DatedBom(Oct(6), Oct(9), 72, Steak, "2026-10-06", 2, Ing(100, 0.25m, 2))
            .NoBomsOn(Oct(10));
        var r = await Compute(erp, Oct(1), Oct(10));
        var (b, _) = HifoModel2Service.Breakdown(r, Steak);
        using var wb = new XLWorkbook(new MemoryStream(HifoModel2DishExcel.Build(b!, currency)));
        var ws = wb.Worksheet(HifoModel2DishExcel.SheetName);
        Assert.True(ws.RightToLeft);
        Assert.Equal("Tahoma", ws.Cell(1, 1).Style.Font.FontName);
        wb.RecalculateAllFormulas();
        var formulas = ws.CellsUsed(c => c.HasFormula).ToList();
        Assert.True(formulas.Count > 50);
        Assert.All(formulas, c => Assert.False(c.Value.IsError, c.Address + " " + c.FormulaA1));
        var fc = LabelCell(ws, HifoModel2DishExcel.FoodCostLabel);
        Assert.True(fc.HasFormula);
        Assert.Equal(b!.Period.FoodCostPct, Math.Round((decimal)fc.GetDouble() * 100m, 2, MidpointRounding.AwayFromZero));
        Assert.InRange(Math.Abs((double)b.Period.DeltaPct!.Value - LabelCell(ws, HifoModel2DishExcel.DeltaLabel).GetDouble()), 0d, 0.01); // واحد درصد
        Assert.Equal("9 از 10 روز", LabelCell(ws, "پوشش (روزهای پوشش‌دار از کل روزهای فروش)").GetString());
        // مجموعه‌ی قیمت دوم: روزهای فروش با COUNTIF
        Assert.Equal(5d, ws.Cell(6, 3).GetDouble());
        Assert.Equal(4d, ws.Cell(7, 3).GetDouble());
        // تغییر بهای یک مجموعه به فودکاست دوره می‌رسد
        var before = fc.GetDouble();
        ws.Cell(7, 2).Value = 9_000_000d;
        wb.RecalculateAllFormulas();
        Assert.True(fc.GetDouble() > before);
    }

    [Fact]
    public async Task TabExcel_Recalculates_NoErrors_TotalFcEqualsService()
    {
        SeedRuns();
        SeedSampleSales();
        Link(2, Pasta);
        Sale(Oct(2), 2, 2, 5, 20_000_000m);
        var erp = Erp()
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(1), Oct(10), 81, Pasta, "2026-09-01", 1, Ing(101, 1.5m, 2));
        var r = await Compute(erp, Oct(1), Oct(10));
        using var wb = new XLWorkbook(new MemoryStream(HifoModel2Excel.Build(r, "ریال")));
        wb.RecalculateAllFormulas();
        foreach (var ws in wb.Worksheets)
            Assert.All(ws.CellsUsed(c => c.HasFormula), c => Assert.False(c.Value.IsError, ws.Name + "!" + c.Address + " " + c.FormulaA1));
        var dish = wb.Worksheet(HifoModel2Excel.DishSheet);
        var total = dish.RangeUsed()!.RowsUsed().First(x => x.Cell(2).GetString() == "جمع کل").RowNumber();
        Assert.Equal(r.TotalFoodCostPct, Math.Round((decimal)dish.Cell(total, 11).GetDouble() * 100m, 2, MidpointRounding.AwayFromZero));
        var steakRow = dish.RangeUsed()!.RowsUsed().First(x => x.Cell(2).GetString() == "استیک سینه مرغ").RowNumber();
        Assert.Equal(42.17m, Math.Round((decimal)dish.Cell(steakRow, 11).GetDouble() * 100m, 2, MidpointRounding.AwayFromZero));
        Assert.Equal(4.11, Math.Round(dish.Cell(steakRow, 13).GetDouble(), 2)); // واحد درصد
        var brand = wb.Worksheet(HifoModel2Excel.BrandSheet);
        var bt = brand.RangeUsed()!.RowsUsed().First(x => x.Cell(1).GetString() == "جمع کل").RowNumber();
        Assert.Equal(r.TotalFoodCostPct, Math.Round((decimal)brand.Cell(bt, 7).GetDouble() * 100m, 2, MidpointRounding.AwayFromZero));
    }

    // ======================= کنترلر، کش و نقش‌ها =======================

    internal sealed class StubRuns : IHifoModel2RunService
    {
        public Model2Result? Result;
        public Exception? StartError;
        public Func<Model2Query, Model2Result?>? Lookup;
        public Model2Job Start(Model2Query q, int runId, string stamp, string startedBy) => throw (StartError ?? new InvalidOperationException("نباید شروع شود"));
        public Model2Job? Get(Guid id) => null;
        public Model2Result? Cached(Model2Query q, int runId, string stamp) => Lookup == null ? Result : Lookup(q);
    }

    private static HifoModel2Controller Controller(AppDbContext db, IHifoModel2RunService runs)
        => new(runs, new HifoFoodCostService(db, () => Today), new Model2Settings(), db);

    [Fact]
    public async Task CachedResult_And_Breakdown_ForViewers_NotComputedIs404()
    {
        SeedRuns();
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2));
        var r = await Compute(erp, Oct(1), Oct(10));
        using var db = Db();
        var stub = new StubRuns();
        var ctl = Controller(db, stub);
        var nf = Assert.IsType<NotFoundObjectResult>(await ctl.Result("2026-10-01", "2026-10-10", "2026-10-20", null, default));
        Assert.Contains("notComputed", JsonSerializer.Serialize(nf.Value));
        stub.Result = r;
        var ok = Assert.IsType<OkObjectResult>(await ctl.Result("2026-10-01", "2026-10-10", "2026-10-20", null, default));
        Assert.Same(r, ok.Value);
        var dish = Assert.IsType<OkObjectResult>(await ctl.Dish(Steak, "2026-10-01", "2026-10-10", "2026-10-20", null, default));
        var b = Assert.IsType<Model2Breakdown>(dish.Value);
        Assert.Equal(42.17m, b.Period.FoodCostPct);
        Assert.Equal(42.17m, b.Period.ControlPct);
        Assert.Equal("۱۰ از ۱۰ روز", b.Period.CoverageText);
        Assert.IsType<NotFoundObjectResult>(await ctl.Dish(Pasta, "2026-10-01", "2026-10-10", "2026-10-20", null, default));
        // JSON: روزها در گزارش نیستند، در جزئیات هستند (camelCase)
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.DoesNotContain("\"days\":", JsonSerializer.Serialize(r.Dishes[0], opts));
        var bj = JsonSerializer.Serialize(b, opts);
        foreach (var k in new[] { "\"priceSets\"", "\"days\"", "\"bomDate\"", "\"unitCost\"", "\"model1FoodCostPct\"", "\"deltaPct\"", "\"coverageText\"" }) Assert.Contains(k, bj);
    }

    [Fact]
    public async Task RunService_ComputesInBackground_CachesByRangeEvalAndRunId()
    {
        SeedRuns();
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2));
        var services = new ServiceCollection();
        services.AddScoped(_ => new AppDbContext(_options));
        services.AddScoped<IHifoFoodCostService>(sp => new HifoFoodCostService(sp.GetRequiredService<AppDbContext>(), () => Today));
        services.AddSingleton<ISettingsService>(new Model2Settings());
        services.AddSingleton<IErpClientFactory>(new Model2Factory(erp));
        using var sp = services.BuildServiceProvider();
        var runs = new HifoModel2RunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<HifoModel2RunService>.Instance);
        int runId;
        using (var db = Db()) runId = db.HifoRuns.Single(x => x.RunDate == Eval).Id;
        var q = new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval };
        var job = runs.Start(q, runId, "s1", "fin");
        for (var i = 0; i < 400 && job.Status == RunStatuses.Running; i++) await Task.Delay(25);
        Assert.Equal(RunStatuses.Succeeded, job.Status);
        Assert.Equal(42.17m, job.Result!.TotalFoodCostPct);
        Assert.Same(job.Result, runs.Cached(q, runId, "s1"));
        Assert.Null(runs.Cached(q, runId, "s2")); // داده عوض شد = کلید دیگر
        Assert.Null(runs.Cached(q, runId + 1, "s1")); // اجرای دیگری (جایگزین‌شده) = کش دیگر
        Assert.Null(runs.Cached(new Model2Query { From = Oct(1), To = Oct(9), EvalDate = Eval }, runId, "s1"));
    }

    private sealed class Model2Factory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public Model2Factory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => _reader;
    }

    internal sealed class Model2Settings : ISettingsService
    {
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new PricingSettings());
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "http://erp", Username = "u", Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    [Theory]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(Roles.Warehouse, 403, 403)]
    public async Task RoleGates_ViewAllThree_ComputeAndExcelAdminFinance(string role, int view, int write)
    {
        foreach (var a in new[] { nameof(HifoModel2Controller.Result), nameof(HifoModel2Controller.Dish), nameof(HifoModel2Controller.Options) })
            Assert.Equal(view, await PlatformMatrixTests.StatusFor(typeof(HifoModel2Controller), a, role));
        foreach (var a in new[] { nameof(HifoModel2Controller.Start), nameof(HifoModel2Controller.Status), nameof(HifoModel2Controller.RunResult), nameof(HifoModel2Controller.Excel), nameof(HifoModel2Controller.DishExcel) })
            Assert.Equal(write, await PlatformMatrixTests.StatusFor(typeof(HifoModel2Controller), a, role));
    }

    [Fact]
    public void FrontEnd_SixthTab_TealAccent_WriteControlsGated()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var html = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "index.html"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "hifo.js"));
        var css = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "css", "app.css"));
        Assert.Contains("data-hftab=\"m2\"", html);
        Assert.Contains("فودکاست ٪ — مدل دوم", html);
        Assert.Contains("id=\"hf-p-m2\"", html);
        foreach (var id in new[] { "m2-run", "m2-xls" }) Assert.Matches("id=\"" + id + "\" data-m2w hidden", html);
        Assert.Contains("[data-m2w]').forEach(function (el) { el.hidden = !canWrite(); }", js);
        Assert.Contains("'/api/hifo/model2/runs'", js);
        Assert.Contains("'/api/hifo/model2/result?'", js);
        Assert.Contains("--m2", css);
    }

    // ======================= اصلاحات بازبینی =======================

    private void SeedItem(DateOnly date, int pfa, string kind, decimal? price, string source)
    {
        using var db = Db();
        var run = db.HifoRuns.Include(r => r.Items).FirstOrDefault(r => r.RunDate == date);
        if (run == null) { run = new HifoRun { RunDate = date, SavedBy = "admin" }; db.HifoRuns.Add(run); }
        run.Items.Add(new HifoRunItem
        {
            PfaId = pfa, ProductId = pfa / 10, Code = "c" + pfa, Title = pfa == Pasta ? "پاستا" : "کالا " + pfa, Kind = kind, Unit = "عدد",
            HifoPrice = price, HifoSource = source
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task BrandMenu_NoPriceAndIncompleteDishes_UseModel2Wording()
    {
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 3_700_000m), (Pasta, ProductKinds.Final, 2_000_000m));
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m), (Sauce, ProductKinds.Raw, null));
        SeedSampleSales();
        Link(2, Pasta);
        foreach (var (d, q, n) in SampleDays) Sale(Oct(d), 2, 2, q, n / 2);
        var erp = Erp()
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2), Ing(101, 0.1m, 2)) // ناقص
            .DatedBom(Oct(1), Oct(10), 81, Pasta, "2026-09-01", 1, Ing(101, 1m, 2));                     // بی‌قیمت
        var r = await Compute(erp, Oct(1), Oct(10));
        var lines = r.BrandMenu!.Unassigned.Dishes!;
        var pasta = lines.Single(l => l.PfaId == Pasta);
        var steak = lines.Single(l => l.PfaId == Steak);
        Assert.Equal(HifoModel2Service.ReasonNoPrice, pasta.Reason);
        Assert.True(steak.Incomplete);
        Assert.Contains(HifoModel2Service.IncompleteNote, steak.Warnings);
        var all = lines.SelectMany(l => l.Warnings.Append(l.Reason ?? "")).ToList();
        foreach (var m1Text in new[] { HifoFoodCostService.ReasonNoPrice, HifoFoodCostService.ReasonNoRun, HifoFoodCostService.ReasonNotInRun, "HIFO ناقص" })
            Assert.DoesNotContain(all, w => w.Contains(m1Text));
    }

    private sealed class BlockingSettings : ISettingsService
    {
        private readonly Task<PricingSettings> _gate;
        public BlockingSettings(Task<PricingSettings> gate) => _gate = gate;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => _gate.WaitAsync(ct);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "http://erp", Username = "u", Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    [Fact]
    public async Task Start_SameKeyReusesRunningJob_ThirdDistinctBeyondLimitIs409()
    {
        var gate = new TaskCompletionSource<PricingSettings>(TaskCreationOptions.RunContinuationsAsynchronously);
        var services = new ServiceCollection();
        services.AddScoped(_ => new AppDbContext(_options));
        services.AddScoped<IHifoFoodCostService>(sp => new HifoFoodCostService(sp.GetRequiredService<AppDbContext>(), () => Today));
        services.AddSingleton<ISettingsService>(new BlockingSettings(gate.Task));
        services.AddSingleton<IErpClientFactory>(new Model2Factory(Erp()));
        using var sp = services.BuildServiceProvider();
        var runs = new HifoModel2RunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<HifoModel2RunService>.Instance);
        var q1 = new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval };
        var q2 = new Model2Query { From = Oct(1), To = Oct(9), EvalDate = Eval };
        var q3 = new Model2Query { From = Oct(1), To = Oct(8), EvalDate = Eval };
        var a = runs.Start(q1, 1, "s", "fin");
        var b = runs.Start(q1, 1, "s", "admin");
        Assert.Equal(a.Id, b.Id);
        var c = runs.Start(q2, 1, "s", "fin");
        Assert.NotEqual(a.Id, c.Id);
        var ex = Assert.Throws<PricingException>(() => runs.Start(q3, 1, "s", "fin"));
        Assert.Equal(HifoModel2RunService.BusyMessage, ex.Message);
        // همان بازه با مهر داده‌ی دیگر = کار دیگر (این هم بیش از سقف است)
        Assert.Throws<PricingException>(() => runs.Start(q1, 1, "s2", "fin"));

        // کنترلر: خطای سقف → 409
        SeedRuns();
        using (var db = Db())
        {
            var ctl = Controller(db, new StubRuns { StartError = new PricingException(HifoModel2RunService.BusyMessage) });
            ctl.ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
            ctl.HttpContext.Items[NSShemroonPricingApp.Infrastructure.Auth.CurrentUserAccessor.ItemKey] = new CurrentUserInfo { Username = "fin", Role = Roles.Finance };
            var res = Assert.IsType<ConflictObjectResult>(await ctl.Start(new Model2RunRequest { From = "2026-10-01", To = "2026-10-10", EvalDate = "2026-10-20" }, default));
            Assert.Contains(HifoModel2RunService.BusyMessage, JsonSerializer.Serialize(res.Value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }

        gate.SetResult(new PricingSettings());
        for (var i = 0; i < 400 && (a.Status == RunStatuses.Running || c.Status == RunStatuses.Running); i++) await Task.Delay(25);
        Assert.NotEqual(RunStatuses.Running, a.Status);
        Assert.NotNull(a.FinishedAt);
    }

    [Fact]
    public async Task EngineFailure_IsEngineWarning_NotNoBom()
    {
        SeedRuns();
        SeedSampleSales();
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2));
        erp.ProductsError = new InvalidOperationException("boom");
        var r = await Compute(erp, Oct(1), Oct(10));
        var d = Assert.Single(r.Dishes);
        Assert.Equal(HifoModel2Service.ReasonEngineError, d.Reason);
        Assert.All(d.Days, x => Assert.Equal(HifoModel2Service.ReasonEngineError, x.Reason));
        Assert.Empty(r.DaysWithoutBoms);
        Assert.Contains(r.Warnings, w => w.Contains("با خطا") && w.Contains(TehranTime.ToJalali(Oct(1))));
        Assert.Contains(HifoModel2Service.ReasonEngineError, r.BrandMenu!.Unassigned.Dishes!.Single().Reason);
    }

    [Fact]
    public async Task BoughtInFinalWithoutBom_PricedDirectlyFromTheRun()
    {
        SeedRuns();
        SeedItem(Eval, Pasta, ProductKinds.Final, 500_000m, HifoSources.Last);
        SeedSampleSales();
        Link(2, Pasta);
        Sale(Oct(2), 2, 2, 4, 4_000_000m);
        var erp = Erp().DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2));
        var r = await Compute(erp, Oct(1), Oct(10));
        var p = r.Dishes.Single(x => x.PfaId == Pasta);
        Assert.Equal(500_000m, p.UnitCost);
        Assert.Equal(50.00m, p.FoodCostPct);
        var day = Assert.Single(p.Days);
        Assert.True(day.Covered);
        Assert.Equal(HifoModel2Service.DirectPriceNote, day.SourceNote);
        Assert.Null(day.Reason);
        var (b, _) = HifoModel2Service.Breakdown(r, Pasta);
        Assert.Equal(HifoModel2Service.DirectPriceNote, Assert.Single(b!.PriceSets).Key);
        Assert.Equal(HifoModel2Service.DirectPriceNote, b.Days[0].SourceNote);
    }

    [Fact]
    public async Task LikeForLike_OnlyDishesWithFcInBothModels()
    {
        // مدل اول: پاستا در اجرای Oct 1 نیست → فودکاست مدل اول ندارد؛ مدل دوم دارد
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 3_700_000m));
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m), (Sauce, ProductKinds.Raw, 1_000_000m));
        SeedSampleSales();
        Link(2, Pasta);
        Sale(Oct(2), 2, 2, 5, 20_000_000m);
        var erp = Erp()
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(1), Oct(10), 81, Pasta, "2026-09-01", 1, Ing(101, 1.5m, 2));
        var r = await Compute(erp, Oct(1), Oct(10));
        Assert.Null(r.Dishes.Single(x => x.PfaId == Pasta).Model1FoodCostPct);
        Assert.NotNull(r.Dishes.Single(x => x.PfaId == Pasta).FoodCostPct);
        Assert.Equal(1, r.ComparableDishCount);
        Assert.Equal(42.17m, r.ComparableModel2Pct);
        Assert.Equal(38.06m, r.ComparableModel1Pct);
        Assert.Equal(4.11m, r.ComparableDelta);
        Assert.NotEqual(r.ComparableModel2Pct, r.TotalFoodCostPct);
        Assert.Contains(r.Warnings, w => w.Contains("فقط در یکی از دو مدل"));
        // برگه‌ی مشخصات اکسل
        using var wb = new XLWorkbook(new MemoryStream(HifoModel2Excel.Build(r, "ریال")));
        var spec = wb.Worksheet(HifoModel2Excel.SpecSheet);
        Assert.Contains(spec.CellsUsed(), c => c.GetString() == "اختلاف روی غذاهای مشترک");
        Assert.Contains(spec.CellsUsed(), c => c.GetString() == "محاسبه‌شده در / توسط");
        Assert.Contains(spec.CellsUsed(), c => c.GetString().EndsWith("fin"));
    }

    [Fact]
    public async Task MixedReasons_BothCountsInWarningAndReason()
    {
        SeedRun(Oct(1), (Steak, ProductKinds.Final, 3_700_000m), (Pasta, ProductKinds.Final, 2_000_000m));
        SeedRun(Eval, (Chicken, ProductKinds.Raw, 8_200_000m), (Sauce, ProductKinds.Raw, null));
        SeedSampleSales();
        Link(2, Pasta);
        foreach (var (d, q, n) in SampleDays) Sale(Oct(d), 2, 2, q, n / 2);
        var erp = Erp()
            .NoBomsOn(Oct(1), Oct(2))
            .DatedBom(Oct(3), Oct(4), 71, Steak, "2026-09-01", 1, Ing(101, 1m, 2))   // بی‌قیمت
            .DatedBom(Oct(5), Oct(10), 72, Steak, "2026-10-05", 2, Ing(100, 0.5m, 2))
            .DatedBom(Oct(3), Oct(10), 81, Pasta, "2026-09-01", 1, Ing(101, 1m, 2)); // همیشه بی‌قیمت
        var r = await Compute(erp, Oct(1), Oct(10));
        var steak = r.Dishes.Single(x => x.PfaId == Steak);
        Assert.Contains(steak.Warnings, w => w.Contains(HifoModel2Service.ReasonNoBom + " (2 روز)") && w.Contains(HifoModel2Service.ReasonNoPrice + " (2 روز)"));
        var pasta = r.Dishes.Single(x => x.PfaId == Pasta);
        Assert.Null(pasta.FoodCostPct);
        Assert.Equal(HifoModel2Service.ReasonNoBom + " (2 روز)؛ " + HifoModel2Service.ReasonNoPrice + " (8 روز)", pasta.Reason);
    }

    [Fact]
    public async Task FailedIngredientFetch_NotCached_NextGroupRetries()
    {
        SeedRuns();
        SeedSampleSales();
        var erp = Erp()
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2))
            .DatedBom(Oct(1), Oct(5), 90, Pasta, "2026-09-01", 1, Ing(101, 1m, 2))
            .DatedBom(Oct(6), Oct(10), 91, Pasta, "2026-10-06", 2, Ing(101, 2m, 2));
        erp.BomIngredientsByDate[(Steak, Oct(1))] = null; // خطای غیرکلی ERP در گروه اول
        var r = await Compute(erp, Oct(1), Oct(10));
        Assert.Equal(2, r.BomGroups);
        Assert.Equal(new[] { Oct(1), Oct(6) }, erp.BomIngredientDateCalls.Where(c => c.PfaId == Steak).Select(c => c.Date).OrderBy(x => x));
        var d = Assert.Single(r.Dishes);
        Assert.All(d.Days.Take(5), x => Assert.False(x.Covered));
        Assert.All(d.Days.Skip(5), x => Assert.Equal(4_100_000m, x.UnitCost));
    }

    [Fact]
    public void Cleanup_KeepsJustFinishedLongJobAndRunningJob_DropsOldFinished()
    {
        using var sp = new ServiceCollection().BuildServiceProvider();
        var runs = new HifoModel2RunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<HifoModel2RunService>.Instance);
        var now = DateTime.UtcNow;
        var longJob = new Model2Job { StartedAt = now.AddHours(-5), FinishedAt = now, Status = RunStatuses.Succeeded };
        var oldJob = new Model2Job { StartedAt = now.AddHours(-5), FinishedAt = now.AddHours(-4), Status = RunStatuses.Failed };
        var running = new Model2Job { StartedAt = now.AddMinutes(-20) };
        foreach (var j in new[] { longJob, oldJob, running }) runs.Adopt(j);
        Assert.NotNull(runs.Get(longJob.Id));
        Assert.NotNull(runs.Get(running.Id));
        Assert.Null(runs.Get(oldJob.Id));
    }

    [Fact]
    public async Task CacheStamp_ChangesAfterSalesAssignmentOrSettingsChange()
    {
        SeedRuns();
        SeedSampleSales();
        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        var s1 = await svc.StampAsync(new Model2EngineSettings());
        Assert.Equal(s1, await svc.StampAsync(new Model2EngineSettings()));
        Sale(Oct(11), 2, 1, 1, 9_000_000m);
        var s2 = await svc.StampAsync(new Model2EngineSettings());
        Assert.NotEqual(s1, s2);
        using (var w = Db())
        {
            var hb = new HifoBrand { Title = "ب" };
            w.HifoBrands.Add(hb); w.SaveChanges();
            var m = new HifoMenu { BrandId = hb.Id, Title = "م" };
            w.HifoMenus.Add(m); w.SaveChanges();
            w.HifoMenuAssignments.Add(new HifoMenuAssignment { PfaId = Steak, MenuId = m.Id, EffectiveFrom = Oct(1) });
            w.SaveChanges();
        }
        var s3 = await svc.StampAsync(new Model2EngineSettings());
        Assert.NotEqual(s2, s3);
        Assert.NotEqual(s3, await svc.StampAsync(new Model2EngineSettings { MultiVariantRule = MultiVariantRules.Max }));
    }

    [Fact]
    public async Task RunReplacedMidCompute_FailsWithPersianMessage()
    {
        SeedRuns();
        SeedSampleSales();
        int runId;
        using (var db0 = Db()) runId = db0.HifoRuns.Single(x => x.RunDate == Eval).Id;
        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        var ex = await Assert.ThrowsAsync<PricingException>(() => svc.ComputeAsync(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval }, Erp(),
            new Model2EngineSettings(), "fin", null, default, expectedRunId: runId + 1));
        Assert.Equal(HifoModel2Service.RunReplacedMessage, ex.Message);
    }

    [Fact]
    public async Task Engine_FixedPrices_SomeVariantsUnpriced_FlaggedIncomplete()
    {
        var erp = new FakeErpReader()
            .Product(500, 3, "5002005", "استیک سینه مرغ", 1, "عدد")
            .Product(102, 1, "1003", "روغن", 2, "کیلوگرم", 1, 1021)
            .Bom(Steak, Ing(102, 1m, 2, 1020, 1021));
        var o = Opts(true);
        o.FixedRawPrices = new Dictionary<int, decimal> { [1020] = 100m };
        var r = await new PricingEngine(erp, o).RunAsync();
        var steak = r.Rows.Single(x => x.PfaId == Steak);
        Assert.Equal(100m, steak.HifoPrice);
        Assert.True(steak.IncompleteHifo);
        Assert.Contains(steak.HifoWarnings!, w => w.EndsWith(HifoWarnings.SomeVariantsNotInFixedRun));
    }

    // ======================= «کالاهای بی‌هزینه» =======================

    [Fact]
    public async Task CacheStamp_ZeroCostCodes_EmptyVsSetDiffer_ReorderedSame()
    {
        SeedRuns();
        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        var empty = await svc.StampAsync(new Model2EngineSettings());
        var set = await svc.StampAsync(new Model2EngineSettings { ZeroCostCodes = "1009,w-2" });
        Assert.NotEqual(empty, set);
        Assert.Equal(set, await svc.StampAsync(new Model2EngineSettings { ZeroCostCodes = "W-2, ۱۰۰۹" }));
        // از تنظیمات: همان مهر
        // BomExcludedCodes = "" تا فقط اثر «کالاهای بی‌هزینه» سنجیده شود (پیش‌فرض تنظیم ۱۰۱۲۰۰۱ مهر جدا می‌دهد)
        var fromSettings = HifoModel2Service.EngineSettings(new PricingSettings { ZeroCostCodes = "w-2\n1009", BomExcludedCodes = "" });
        Assert.Equal("1009,W-2", fromSettings.ZeroCostCodes);
        Assert.Equal(set, await svc.StampAsync(fromSettings));
    }

    [Fact]
    public async Task CacheStamp_BomExcludedCodes_DefaultFromSettings_EmptyKeepsOldStamp_ReorderedSame()
    {
        SeedRuns();
        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        var empty = await svc.StampAsync(new Model2EngineSettings());
        // پیش‌فرض تنظیمات (ذخیره‌نشده) = ۱۰۱۲۰۰۱ → مهر تازه (کش قبلی با آب برنمی‌گردد)
        var fromDefault = HifoModel2Service.EngineSettings(new PricingSettings());
        Assert.Equal("1012001", fromDefault.BomExcludedCodes);
        var withWater = await svc.StampAsync(fromDefault);
        Assert.NotEqual(empty, withWater);
        Assert.EndsWith("/bomx:1012001", withWater);
        // فهرست خالی = همان مهر قبل از این قابلیت
        Assert.Equal(empty, await svc.StampAsync(HifoModel2Service.EngineSettings(new PricingSettings { BomExcludedCodes = "" })));
        // ترتیب و ارقام فارسی مهم نیست
        Assert.Equal(await svc.StampAsync(new Model2EngineSettings { BomExcludedCodes = "1012001,W-1" }),
            await svc.StampAsync(HifoModel2Service.EngineSettings(new PricingSettings { BomExcludedCodes = "w-1 ۱۰۱۲۰۰۱" })));
    }

    [Fact]
    public async Task Compute_ZeroCostCodes_WaterNotInEvalRun_DishComplete()
    {
        SeedRuns();
        SeedSampleSales();
        FakeErpReader Water() => Erp().Product(109, 1, "1009", "آب شرب", 2, "کیلوگرم")
            .DatedBom(Oct(1), Oct(10), 71, Steak, "2026-09-01", 1, Ing(100, 0.5m, 2), Ing(109, 1m, 2));

        var off = Assert.Single((await Compute(Water(), Oct(1), Oct(10))).Dishes);
        Assert.True(off.Incomplete);

        using var db = Db();
        var svc = new HifoModel2Service(db, new HifoFoodCostService(db, () => Today), () => Today);
        var r = await svc.ComputeAsync(new Model2Query { From = Oct(1), To = Oct(10), EvalDate = Eval }, Water(),
            new Model2EngineSettings { ZeroCostCodes = "1009" }, "fin");
        var d = Assert.Single(r.Dishes);
        Assert.False(d.Incomplete);
        Assert.Equal(4_100_000m, d.UnitCost); // آب ۰، فقط ۰٫۵ کیلو سینه مرغ
        Assert.Equal(42.17m, d.FoodCostPct);
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
