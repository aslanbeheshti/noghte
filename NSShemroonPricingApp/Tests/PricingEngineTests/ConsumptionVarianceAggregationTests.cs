using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Facility = NSSemroonBranchApp.Domain.Entities.Facility;

namespace PricingEngineTests;

/// <summary>
/// «جمع‌بندی انحراف مصرف شعب» (فاز ۲): همه‌ی ردیف‌های جدول ورودی/خروجی پلن روی snapshotهای ذخیره‌شده (SQLite در حافظه).
/// سرویس فقط BranchDbContext می‌گیرد (هیچ ERP/سپیدز). نام شعب از FacilityIds سراسری → کالکشن غیرموازی.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class ConsumptionVarianceAggregationTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 21);
    private static readonly DateOnly D = new(2026, 11, 20);
    private const int A = 11, B = 44;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public ConsumptionVarianceAggregationTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        Configure();
    }

    public void Dispose()
    {
        Configure();
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static void Configure() => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = 1044,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    private ConsumptionVarianceAggregationService Svc(BranchDbContext db) => new(db, () => Today);

    private static CurrentUserInfo Admin(bool all = true, params int[] allowed) => new()
    {
        UserId = 1, Username = "boss", FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = all, AllowedFacilityIds = allowed
    };

    private static CurrentUserInfo Clerk() => new()
    {
        UserId = 7, Username = "clerk", FacilityId = A, Role = BranchRoles.Branch, CanUseConsumptionVariance = true
    };

    // ------------------------------------------------------------------ داده

    private static ConsumptionVarianceLine Line(int item, decimal opening, decimal receipts, decimal issuances, decimal sales, decimal? counted,
        decimal? price = 100m, int unit = 8, bool unconverted = false, string? name = null)
    {
        decimal? closing = unconverted ? null : opening + receipts - issuances - sales;
        decimal? variance = counted.HasValue && closing.HasValue ? counted.Value - closing.Value : null;
        return new ConsumptionVarianceLine
        {
            ItemId = item, ItemName = name ?? "کالا " + item, UnitId = unit, UnitTitle = unit == 8 ? "کیلوگرم" : "عدد",
            OpeningQty = opening, ReceiptsQty = receipts, IssuancesQty = issuances, SalesQty = sales,
            ComputedClosingQty = closing, HasUnconvertedUnits = unconverted, CountedQty = counted, VarianceQty = variance,
            UnitPrice = price, VarianceAmount = variance.HasValue && price.HasValue ? variance.Value * price.Value : null
        };
    }

    private void AddDay(int fid, DateOnly date, bool computed = true, bool closed = true, bool counted = true,
        SalesIssuanceStatus issuance = SalesIssuanceStatus.Issued, DateTime? issuanceUpdatedAt = null, params ConsumptionVarianceLine[] lines)
    {
        using var db = NewDb();
        db.ConsumptionVarianceDays.Add(new ConsumptionVarianceDay
        {
            FacilityId = fid, Date = date,
            Status = closed ? ConsumptionVarianceDayStatus.Closed : ConsumptionVarianceDayStatus.Open,
            SalesIssuanceStatus = issuance, SalesIssuanceUpdatedAt = issuanceUpdatedAt ?? DateTime.UtcNow,
            ComputedAt = computed ? DateTime.UtcNow : null, CountedExists = counted,
            Lines = lines.ToList()
        });
        db.SaveChanges();
    }

    private async Task<VarianceAggregationResultDto> Summary(DateOnly from, DateOnly to, params int[] ids)
    {
        using var db = NewDb();
        return await Svc(db).GetSummaryAsync(Admin(), ids, from, to);
    }

    // ------------------------------------------------------------------ ماتریس

    [Fact]
    public async Task OneDay_TwoBranches_ItemTotalsAreTheSumOfBothSnapshots()
    {
        AddDay(A, D, lines: new[] { Line(1, 10, 5, 1, 3, counted: 10m), Line(2, 4, 0, 0, 1, counted: 3m) });   // ۱: 11 → 10 (−1)؛ ۲: 3 → 3 (0)
        AddDay(B, D, lines: new[] { Line(1, 6, 0, 0, 2, counted: 6m) });                                         // ۱: 4 → 6 (+2)

        var r = await Summary(D, D, A, B);

        Assert.Equal(new[] { A, B }, r.Branches.Select(b => b.FacilityId));
        Assert.Equal("انبار شعبه تجریش", r.Branches[0].FacilityName);
        var a = r.Branches[0];
        Assert.Equal((1, 1, 1, 0, 0, 0), (a.DaysInRange, a.ComputedDays, a.ClosedDays, a.OpenDays, a.NoCountDays, a.MissingDays));
        Assert.Equal((0m, -100m, -100m, 1), (a.SurplusAmount, a.ShortageAmount, a.NetAmount, a.ItemsWithVariance));
        Assert.Equal((200m, 0m, 200m), (r.Branches[1].SurplusAmount, r.Branches[1].ShortageAmount, r.Branches[1].NetAmount));
        Assert.Equal((200m, -100m, 100m, 1), (r.Totals.SurplusAmount, r.Totals.ShortageAmount, r.Totals.NetAmount, r.Totals.ItemsWithVariance));
        Assert.Equal((2, 2, 2), (r.Totals.DaysInRange, r.Totals.ComputedDays, r.Totals.ClosedDays));

        var item1 = r.Items.Single(i => i.ItemId == 1);
        Assert.Equal((16m, 5m, 1m, 5m, 15m, 16m, 1m, 100m), (item1.OpeningQty, item1.ReceiptsQty, item1.IssuancesQty, item1.SalesQty,
            item1.ComputedClosingQty, item1.CountedQty, item1.VarianceQty, item1.VarianceAmount));
        Assert.Equal(2, item1.BranchesWithVariance);
        Assert.Equal(new[] { A, B }, item1.Branches.Select(b => b.FacilityId));
        Assert.Equal((-1m, -100m), (item1.Branches[0].VarianceQty, item1.Branches[0].VarianceAmount));
        Assert.Equal((2m, 200m), (item1.Branches[1].VarianceQty, item1.Branches[1].VarianceAmount));
        Assert.Equal(0, r.Items.Single(i => i.ItemId == 2).BranchesWithVariance);
        Assert.Equal(1, r.Items[0].ItemId);  // مرتب بر قدر مطلق مبلغ
        Assert.Empty(r.Notes);
    }

    [Fact]
    public async Task Range_SevenDays_FiveComputed_TwoMissing_WithDayListAndLinks()
    {
        var from = D.AddDays(-6);
        foreach (var off in new[] { 0, 1, 3, 4, 6 }) AddDay(A, from.AddDays(off), lines: Line(1, 1, 0, 0, 0, counted: 2m));
        // رکورد روز بدون ComputedAt (فقط فروش گرفته) = «محاسبه نشده»؛ ردیف‌هایش جمع نمی‌شوند
        AddDay(A, from.AddDays(2), computed: false, closed: false, issuance: SalesIssuanceStatus.None, lines: Line(1, 50, 0, 0, 0, counted: 99m));

        var r = await Summary(from, D, A);
        var a = r.Branches.Single();
        Assert.Equal(7, r.DayCount);
        Assert.Equal((7, 5, 2), (a.DaysInRange, a.ComputedDays, a.MissingDays));
        Assert.Equal(7, a.Days.Count);
        Assert.Equal(new[] { "closed", "closed", "missing", "closed", "closed", "missing", "closed" }, a.Days.Select(d => d.Status));
        Assert.Equal("/branch/variance.html?facilityId=11&date=2026-11-16", a.Days[2].Url);
        Assert.Equal(100m, a.Days[0].VarianceAmount);
        Assert.Null(a.Days[2].VarianceAmount);
        Assert.Equal(500m, a.NetAmount);
        Assert.Equal(5m, r.Items.Single().OpeningQty);
        Assert.Contains(r.Notes, x => x.Contains("محاسبه نشده"));
    }

    [Fact]
    public async Task OpenDay_IsIncluded_AndCountedAsOpen()
    {
        AddDay(A, D, closed: false, lines: Line(1, 10, 0, 0, 0, counted: 9m));
        var r = await Summary(D, D, A);
        var a = r.Branches.Single();
        Assert.Equal((1, 0, 1), (a.ComputedDays, a.ClosedDays, a.OpenDays));
        Assert.Equal("open", a.Days.Single().Status);
        Assert.Equal(-100m, a.NetAmount);
        Assert.Contains(r.Notes, x => x.Contains("باز"));
    }

    /// <summary>
    /// مبنای ERP (۲۰۲۶-۱۱-۲۳): روز «بدون شمارش» انحراف دارد (موجودی ERP − محاسبه) و در جمع‌ها می‌آید؛ شمارنده‌ی «بدون شمارش» همان معنی
    /// («شمارش ثبت نشده») را دارد. snapshot قدیمیِ بدون شمارش (انحراف ذخیره‌نشده) همچنان بدون انحراف است.
    /// </summary>
    [Fact]
    public async Task NoCount_VarianceFromErpIncluded_CounterKept()
    {
        // ERP ۶، محاسبه ۸ ⇒ انحراف −۲ × ۱۰۰
        AddDay(A, D, counted: false, lines: ErpLine(Line(1, 10, 2, 1, 3, counted: null), erp: 6m));
        var r = await Summary(D, D, A);
        var a = r.Branches.Single();
        Assert.Equal(1, a.NoCountDays);
        Assert.False(a.Days.Single().CountedExists);
        Assert.Equal(-200m, a.Days.Single().VarianceAmount);
        var i = r.Items.Single();
        Assert.Equal((10m, 2m, 1m, 3m, 8m), (i.OpeningQty, i.ReceiptsQty, i.IssuancesQty, i.SalesQty, i.ComputedClosingQty));
        Assert.Equal((-2m, -200m, 1, 1), (i.VarianceQty, i.VarianceAmount, i.BranchesWithVariance, a.ItemsWithVariance));
        Assert.Equal(-200m, a.NetAmount);
        Assert.Contains(r.Notes, x => x.Contains("بدون شمارش") && x.Contains("موجودی ERP"));
    }

    [Fact]
    public async Task NoCount_OldSnapshotWithoutVariance_QuantitiesSummed_VarianceEmpty()
    {
        AddDay(A, D, counted: false, lines: Line(1, 10, 2, 1, 3, counted: null));
        var r = await Summary(D, D, A);
        var a = r.Branches.Single();
        Assert.Equal(1, a.NoCountDays);
        Assert.Null(a.Days.Single().VarianceAmount);
        var i = r.Items.Single();
        Assert.Equal(8m, i.ComputedClosingQty);
        Assert.Equal((0m, 0m, 0, 0), (i.VarianceQty, i.VarianceAmount, i.BranchesWithVariance, a.ItemsWithVariance));
    }

    /// <summary>ردیف مبنای ERP: موجودی ERP و انحراف = ERP − محاسبه (شمارش فقط نمایشی).</summary>
    private static ConsumptionVarianceLine ErpLine(ConsumptionVarianceLine l, decimal erp)
    {
        l.ErpClosingQty = erp;
        l.VarianceQty = l.ComputedClosingQty.HasValue ? erp - l.ComputedClosingQty.Value : null;
        l.VarianceAmount = l.VarianceQty.HasValue && l.UnitPrice.HasValue ? l.VarianceQty.Value * l.UnitPrice.Value : null;
        return l;
    }

    [Fact]
    public async Task UnknownPrice_QtyVarianceSummed_AmountExcludedAndFlagged()
    {
        AddDay(A, D, lines: new[] { Line(1, 10, 0, 0, 0, counted: 7m, price: null), Line(2, 10, 0, 0, 0, counted: 12m) });
        AddDay(B, D, lines: Line(1, 10, 0, 0, 0, counted: 9m));
        var r = await Summary(D, D, A, B);
        var item1 = r.Items.Single(i => i.ItemId == 1);
        Assert.Equal(-4m, item1.VarianceQty);          // −3 (بدون فی) + −1
        Assert.Equal(-100m, item1.VarianceAmount);     // فقط شعبه‌ی B
        Assert.Equal(1, item1.UnknownPriceLines);
        Assert.Equal(1, item1.Branches.Single(b => b.FacilityId == A).UnknownPriceLines);
        Assert.Equal((200m, 0m, 200m, 1), (r.Branches[0].SurplusAmount, r.Branches[0].ShortageAmount, r.Branches[0].NetAmount, r.Branches[0].UnknownPriceLines));
        Assert.Equal(100m, r.Totals.NetAmount);
        Assert.Contains(r.Notes, x => x.Contains("فی HIFO"));
    }

    [Fact]
    public async Task Unconverted_Flagged_ClosingAndVarianceExcluded()
    {
        // حتی اگر ردیف ذخیره‌شده عدد داشته باشد، بدون تبدیل در جمع پایان روز/انحراف/مبلغ نمی‌آید
        var bad = Line(1, 10, 3, 0, 0, counted: 5m, unconverted: true);
        bad.ComputedClosingQty = 13m; bad.VarianceQty = -8m; bad.VarianceAmount = -800m;
        AddDay(A, D, lines: new[] { bad, Line(2, 4, 0, 0, 0, counted: 4m, unit: 9) });   // یکتا روی (روز، کالا)
        var r = await Summary(D, D, A);
        var kg = r.Items.Single(i => i.UnitId == 8);
        Assert.Equal((10m, 3m, 0m, 5m, 0m, 0m, 1), (kg.OpeningQty, kg.ReceiptsQty, kg.ComputedClosingQty, kg.CountedQty, kg.VarianceQty, kg.VarianceAmount, kg.UnconvertedLines));
        Assert.Equal((0m, 1), (r.Branches.Single().NetAmount, r.Branches.Single().UnconvertedLines));
        Assert.Contains(r.Notes, x => x.Contains("بدون ضریب تبدیل"));
    }

    [Fact]
    public async Task SameItem_DifferentUnits_SeparateRows()
    {
        AddDay(A, D, lines: Line(1, 10, 0, 0, 0, counted: 9m, unit: 8));
        AddDay(B, D, lines: Line(1, 10, 0, 0, 0, counted: 9m, unit: 9));
        var r = await Summary(D, D, A, B);
        Assert.Equal(2, r.Items.Count);
        Assert.All(r.Items, i => Assert.Equal(1, i.ItemId));
        Assert.Equal(new[] { 8, 9 }, r.Items.Select(i => i.UnitId).OrderBy(x => x));
        Assert.All(r.Items, i => Assert.Single(i.Branches));
        Assert.Equal(2, r.Totals.ItemsWithVariance);
    }

    [Fact]
    public async Task IssuanceStatus_UnknownPendingPosted_AreFlagged()
    {
        AddDay(A, D.AddDays(-3), issuance: SalesIssuanceStatus.Unknown, lines: Line(1, 1, 0, 0, 0, counted: 1m));
        AddDay(A, D.AddDays(-2), issuance: SalesIssuanceStatus.Posted, lines: Line(1, 1, 0, 0, 0, counted: 1m));
        // Pending کهنه = Unknown (همان قاعده‌ی فاز ۱)
        AddDay(A, D.AddDays(-1), computed: false, closed: false, issuance: SalesIssuanceStatus.Pending, issuanceUpdatedAt: DateTime.UtcNow.AddHours(-2));
        AddDay(A, D, issuance: SalesIssuanceStatus.Issued, lines: Line(1, 1, 0, 0, 0, counted: 1m));
        var r = await Summary(D.AddDays(-3), D, A);
        var a = r.Branches.Single();
        Assert.Equal((1, 2, 0, 1, 3), (a.IssuedDays, a.UnknownDays, a.PendingDays, a.PostedDays, a.FlaggedIssuanceDays));
        Assert.True(a.Days[0].IssuanceFlagged);
        Assert.Equal("unknown", a.Days[2].SalesIssuanceStatus);
        Assert.False(a.Days[3].IssuanceFlagged);
        Assert.Equal(3, r.Totals.FlaggedIssuanceDays);
        Assert.Contains(r.Notes, x => x.Contains("حواله‌ی فروش"));
    }

    [Fact]
    public async Task FreshPending_IsCountedAsPending_AndFlagged()
    {
        AddDay(A, D, computed: false, closed: false, issuance: SalesIssuanceStatus.Pending, issuanceUpdatedAt: DateTime.UtcNow);
        var r = await Summary(D, D, A);
        var a = r.Branches.Single();
        Assert.Equal((1, 0, 1), (a.PendingDays, a.UnknownDays, a.FlaggedIssuanceDays));
        Assert.True(a.Days.Single().IssuanceFlagged);
        Assert.Equal("pending", a.Days.Single().SalesIssuanceStatus);
    }

    [Fact]
    public async Task Items_AreSortedByAbsoluteVarianceAmountDescending()
    {
        // مبلغ: کالای ۱ = +۵۰، کالای ۲ = −۳۰۰، کالای ۳ = +۱۰۰ (فی ۵۰)
        AddDay(A, D, lines: new[]
        {
            Line(1, 10, 0, 0, 0, counted: 11m, price: 50m),
            Line(2, 10, 0, 0, 0, counted: 4m, price: 50m),
            Line(3, 10, 0, 0, 0, counted: 12m, price: 50m)
        });
        var r = await Summary(D, D, A);
        Assert.Equal(new[] { 50m, -300m, 100m }, new[] { 1, 2, 3 }.Select(id => r.Items.Single(i => i.ItemId == id).VarianceAmount));
        Assert.Equal(new[] { 2, 3, 1 }, r.Items.Select(i => i.ItemId));
    }

    [Fact]
    public async Task FacilityIds_OnlyRealBranches_Deduplicated_AndCapped()
    {
        using var db = NewDb();
        var svc = Svc(db);
        foreach (var bad in new[] { new[] { A, 999 }, new[] { 1044 }, new[] { 0 }, new[] { -5, A } })
        {
            var ex = await Assert.ThrowsAsync<BranchOrderException>(() => svc.GetSummaryAsync(Admin(), bad, D, D));
            Assert.Equal((400, ConsumptionVarianceAggregationService.InvalidFacilityMessage), (ex.StatusCode, ex.Message));
        }
        var many = Enumerable.Range(1, ConsumptionVarianceAggregationService.MaxFacilities + 1).ToArray();
        var tooMany = await Assert.ThrowsAsync<BranchOrderException>(() => svc.GetSummaryAsync(Admin(), many, D, D));
        Assert.Equal((400, ConsumptionVarianceAggregationService.TooManyFacilitiesMessage), (tooMany.StatusCode, tooMany.Message));
        // تکراری‌ها حذف می‌شوند
        var r = await svc.GetSummaryAsync(Admin(), new[] { A, B, A, B, A }, D, D);
        Assert.Equal(new[] { A, B }, r.Branches.Select(b => b.FacilityId));
        // کنترلر: شناسه‌ی نامعتبر = ۴۰۰
        Assert.Equal(400, Assert.IsType<ObjectResult>(await Controller(Admin()).Summary("11,999", D, D)).StatusCode);
    }

    [Fact]
    public async Task ForbiddenBranch_For_LimitedAdmin_Is403()
    {
        using var db = NewDb();
        var ex = await Assert.ThrowsAsync<BranchOrderException>(() => Svc(db).GetSummaryAsync(Admin(false, A), new[] { A, B }, D, D));
        Assert.Equal(403, ex.StatusCode);
        ex = await Assert.ThrowsAsync<BranchOrderException>(() => Svc(db).ExportExcelAsync(Admin(false, A), new[] { B }, D, D));
        Assert.Equal(403, ex.StatusCode);
        // شعب مجاز همان ادمین کار می‌کند و فهرست شعب فقط شعب مجاز است (بدون انبار مرکزی)
        var ok = await Svc(db).GetSummaryAsync(Admin(false, A), new[] { A }, D, D);
        Assert.Single(ok.Branches);
        Assert.Equal(new[] { A }, Svc(db).GetOptions(Admin(false, A)).Facilities.Select(f => f.Id));
        var all = Svc(db).GetOptions(Admin());
        Assert.Equal(new[] { A, B }, all.Facilities.Select(f => f.Id));
        Assert.Equal(("2026-11-21", "2026-11-20", 93), (all.Today, all.Yesterday, all.MaxRangeDays));

        // از کنترلر: همان ۴۰۳ با پیام فارسی
        var c = Controller(Admin(false, A));
        var res = Assert.IsType<ObjectResult>(await c.Summary("11,44", D, D));
        Assert.Equal(403, res.StatusCode);
        // و فیلتر FacilityScope روی facilityIds هم شعبه‌ی غیرمجاز را می‌بیند
        Assert.Contains(B, FacilityScopeAttribute.RequestedFacilities(new Dictionary<string, object?> { ["facilityIds"] = "11,44" }));
    }

    [Fact]
    public async Task BranchUser_Is403_AndPageIsAdminOnly()
    {
        using var db = NewDb();
        var ex = await Assert.ThrowsAsync<BranchOrderException>(() => Svc(db).GetSummaryAsync(Clerk(), new[] { A }, D, D));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal(403, Assert.Throws<BranchOrderException>(() => Svc(db).GetOptions(Clerk())).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(Controller(Clerk()).Branches()).StatusCode);
        Assert.Equal(403, Assert.IsType<ObjectResult>(await Controller(Clerk()).Export("11", D, D)).StatusCode);
        var attr = (BranchAuthorizeAttribute)typeof(AdminConsumptionVarianceController).GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Single();
        Assert.Equal(new[] { BranchRoles.SuperAdmin }, attr.AllowedRoles.ToArray());
        var shell = File.ReadAllText(Path.Combine(Root(), "wwwroot", "shared", "js", "shell.js"));
        Assert.Contains("{ href: '/branch/admin-variance.html', key: 'admin-variance', icon: 'chart-histogram', text: 'جمع‌بندی انحراف مصرف شعب', id: 'navAdminVariance', role: 'SuperAdmin' }", shell);
    }

    [Fact]
    public async Task BadRange_And_MissingDates_Are400_WithPersianMessage()
    {
        using var db = NewDb();
        var svc = Svc(db);
        var ex = await Assert.ThrowsAsync<BranchOrderException>(() => svc.GetSummaryAsync(Admin(), new[] { A }, D, D.AddDays(-1)));
        Assert.Equal((400, ConsumptionVarianceAggregationService.FromAfterToMessage), (ex.StatusCode, ex.Message));
        ex = await Assert.ThrowsAsync<BranchOrderException>(() => svc.GetSummaryAsync(Admin(), new[] { A }, D.AddDays(-93), D));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("حداکثر", ex.Message);
        ex = await Assert.ThrowsAsync<BranchOrderException>(() => svc.GetSummaryAsync(Admin(), new[] { A }, null, D));
        Assert.Equal(400, ex.StatusCode);
        // دقیقاً ۹۳ روز مجاز است
        var r = await svc.GetSummaryAsync(Admin(), new[] { A }, D.AddDays(-92), D);
        Assert.Equal((93, 93), (r.DayCount, r.Branches.Single().MissingDays));
        var res = Assert.IsType<ObjectResult>(await Controller(Admin()).Summary("11", D, D.AddDays(-1)));
        Assert.Equal(400, res.StatusCode);
    }

    [Fact]
    public async Task NothingTicked_Is400()
    {
        using var db = NewDb();
        var ex = await Assert.ThrowsAsync<BranchOrderException>(() => Svc(db).GetSummaryAsync(Admin(), Array.Empty<int>(), D, D));
        Assert.Equal(400, ex.StatusCode);
        Assert.StartsWith("حداقل یک شعبه", ex.Message);
        var res = Assert.IsType<ObjectResult>(await Controller(Admin()).Summary("", D, D));
        Assert.Equal(400, res.StatusCode);
        res = Assert.IsType<ObjectResult>(await Controller(Admin()).Export(null, D, D));
        Assert.Equal(400, res.StatusCode);
    }

    [Fact]
    public async Task Excel_HasThreeSheets_WithTheSameTotalsAsTheScreen()
    {
        AddDay(A, D, lines: new[] { Line(1, 10, 5, 1, 3, counted: 10m), Line(2, 4, 0, 0, 1, counted: 2m, price: null) });
        AddDay(B, D, closed: false, lines: Line(1, 6, 0, 0, 2, counted: 6m));
        var screen = await Summary(D, D, A, B);

        byte[] bytes;
        using (var db = NewDb()) bytes = (await Svc(db).ExportExcelAsync(Admin(), new[] { A, B }, D, D)).Content;
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(new[] { "خلاصه شعب", "جمع کالاها", "ریز شعبه-روز-کالا" }, wb.Worksheets.Select(w => w.Name));

        var s1 = wb.Worksheet("خلاصه شعب");
        Assert.Equal("جمع", s1.Cell(6, 1).GetString());                       // سرستون ردیف ۳، دو شعبه، بعد جمع
        // همه‌ی ستون‌های ردیف جمع = همان ردیف جمع صفحه
        var t = screen.Totals;
        var expected = new (int Col, decimal Value)[]
        {
            (2, t.DaysInRange), (3, t.ComputedDays), (4, t.ClosedDays), (5, t.OpenDays), (6, t.NoCountDays), (7, t.MissingDays),
            (8, t.IssuedDays), (9, t.UnknownDays), (10, t.PendingDays), (11, t.PostedDays), (12, t.SurplusAmount), (13, t.ShortageAmount),
            (14, t.NetAmount), (15, t.ItemsWithVariance), (16, t.UnknownPriceLines), (17, t.UnconvertedLines)
        };
        foreach (var (col, value) in expected) Assert.True(value == s1.Cell(6, col).GetValue<decimal>(), "ستون " + col);
        Assert.Equal((-100m, 200m, 100m, 1, 1), (t.ShortageAmount, t.SurplusAmount, t.NetAmount, t.OpenDays, t.ClosedDays));
        Assert.Equal(screen.Branches[0].NetAmount, s1.Cell(4, 14).GetValue<decimal>());

        var s2 = wb.Worksheet("جمع کالاها");
        Assert.Equal(screen.Items.Count + 2, s2.LastRowUsed()!.RowNumber());
        Assert.Equal(screen.Items.Sum(i => i.VarianceAmount), s2.Cell(screen.Items.Count + 2, 10).GetValue<decimal>());
        Assert.Equal(screen.Items[0].VarianceQty, s2.Cell(2, 9).GetValue<decimal>());

        var s3 = wb.Worksheet("ریز شعبه-روز-کالا");
        Assert.Equal(3 + 1, s3.LastRowUsed()!.RowNumber());                    // سه ردیف snapshot
        Assert.Contains(Enumerable.Range(2, 3), r => s3.Cell(r, 16).GetString() == "بدون فی");
        Assert.Equal(screen.Totals.NetAmount, Enumerable.Range(2, 3).Sum(r => s3.Cell(r, 15).IsEmpty() ? 0m : s3.Cell(r, 15).GetValue<decimal>()));
    }

    [Fact]
    public async Task Excel_DetailSheet_IsCapped_WithNote_SummarySheetsStayComplete()
    {
        AddDay(A, D, lines: new[] { Line(1, 10, 0, 0, 0, counted: 9m), Line(2, 10, 0, 0, 0, counted: 9m) });
        AddDay(B, D, lines: new[] { Line(1, 10, 0, 0, 0, counted: 12m), Line(3, 10, 0, 0, 0, counted: 9m) });
        var screen = await Summary(D, D, A, B);

        byte[] bytes;
        using (var db = NewDb())
        {
            var svc = Svc(db);
            Assert.Equal(200_000, svc.DetailRowCap);
            svc.DetailRowCap = 2;
            bytes = (await svc.ExportExcelAsync(Admin(), new[] { A, B }, D, D)).Content;
        }
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var s3 = wb.Worksheet("ریز شعبه-روز-کالا");
        Assert.Contains("ناقص", s3.Cell(1, 1).GetString());
        Assert.Contains("بازه یا شعب را کمتر کنید", s3.Cell(1, 1).GetString());
        Assert.Equal("شعبه", s3.Cell(2, 1).GetString());                      // سرستون بعد از ردیف توضیح
        Assert.Equal(2 + 2, s3.LastRowUsed()!.RowNumber());                    // فقط ۲ ردیف ریز
        // برگه‌های ۱ و ۲ کامل
        var s1 = wb.Worksheet("خلاصه شعب");
        Assert.Equal(screen.Totals.NetAmount, s1.Cell(6, 14).GetValue<decimal>());
        var s2 = wb.Worksheet("جمع کالاها");
        Assert.Equal(screen.Items.Count + 2, s2.LastRowUsed()!.RowNumber());

        // بدون رسیدن به سقف: ردیف توضیح نیست
        using (var db = NewDb()) bytes = (await Svc(db).ExportExcelAsync(Admin(), new[] { A, B }, D, D)).Content;
        using var full = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal("شعبه", full.Worksheet("ریز شعبه-روز-کالا").Cell(1, 1).GetString());
    }

    [Fact]
    public void Service_HasNoErpOrSepidzDependency()
    {
        foreach (var ctor in typeof(ConsumptionVarianceAggregationService).GetConstructors())
            Assert.All(ctor.GetParameters(), p => Assert.True(p.ParameterType == typeof(BranchDbContext) || p.ParameterType == typeof(Func<DateOnly>), p.ParameterType.Name));
        foreach (var ctor in typeof(AdminConsumptionVarianceController).GetConstructors())
            Assert.All(ctor.GetParameters(), p => Assert.Equal(typeof(IConsumptionVarianceAggregationService), p.ParameterType));
    }

    // ------------------------------------------------------------------ UI (بررسی متنی)

    [Fact]
    public void Ui_AdminVariancePage_AndVarianceQueryPrefill()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "admin-variance.html"));
        foreach (var t in new[] { "جمع‌بندی انحراف مصرف شعب", "از تاریخ", "تا تاریخ", "همه", "هیچ", "جمع‌بندی", "خلاصه‌ی شعب", "جمع کالاها",
                                  "محاسبه نشده", "بدون شمارش", "حواله‌ی نیازمند پیگیری", "خروجی اکسل", "/api/branch/AdminConsumptionVariance",
                                  "/summary/export", "initJalaliDateInput('fromDate')", "initJalaliDateInput('toDate')", "itemSearch",
                                  "localStorage.getItem('role') !== 'SuperAdmin'", "width=device-width", "@media (max-width:520px)" })
            Assert.Contains(t, page);
        // دکمه‌های همه/هیچ، پیش‌فرض دیروز، پیوند روز امن، نشان «باز»، گارد خروجی دوباره، نتیجه‌ی کهنه، جست‌وجوی یکسان‌شده، برچسب شعبه-روز
        foreach (var t in new[] { "id=\"allBtn\"", "id=\"noneBtn\"", "setDate('fromDate', data.yesterday)", "setDate('toDate', data.yesterday)",
                                  "esc(d.url)", "<span class=\"flag-warn\">باز</span>", "if (!V.query || V.exporting) return;", "V.exporting = true;",
                                  "$('exportBtn').disabled = V.exporting;", "نتیجه مربوط به انتخاب قبلی است — دوباره جمع‌بندی بزنید", "id=\"resultHead\"",
                                  "function markStale()", "$('resultBox').style.display = 'none';", "function norm(s)", "u064A", "u0643", "u200C",
                                  "شعبه‌-روز", "ستون‌های موجودی" })
            Assert.Contains(t, page);
        Assert.DoesNotContain("\r", page);
        // صفحه چیزی اجرا نمی‌کند: هیچ POST و هیچ مسیر مرحله‌های فاز ۱
        Assert.DoesNotContain("apiPost", page);
        Assert.DoesNotContain("/api/branch/ConsumptionVariance/", page);

        // پیوند روز: variance.html شعبه و روز را از query string می‌خواند
        var variance = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "variance.html"));
        Assert.Contains("p.get('date')", variance);
        Assert.Contains("p.get('facilityId')", variance);
        Assert.Contains("S.initialFacility", variance);
    }

    // ------------------------------------------------------------------ کمکی‌ها

    private AdminConsumptionVarianceController Controller(CurrentUserInfo user)
    {
        var c = new AdminConsumptionVarianceController(Svc(NewDb()));
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = user;
        c.ControllerContext = new ControllerContext { HttpContext = http };
        return c;
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
