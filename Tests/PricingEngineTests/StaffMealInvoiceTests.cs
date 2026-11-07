using System.Runtime.CompilerServices;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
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

/// <summary>
/// پلن «فاکتور غذای پرسنلی»: دسته‌بندی (کالا / غذای پرسنلی / داخلی / مصرف مرکز)، قیمت BOM روز حواله با fallback، مسدودی غذای بدون قیمت،
/// نوع و شماره‌ی سند، idempotency، شبانه، خاموش بودن، migration، چاپ و اکسل. SQLite + ERP جعلی؛ هیچ فاکتور واقعی صادر نمی‌شود.
/// </summary>
public sealed class StaffMealInvoiceTests : IDisposable
{
    private const int RefFacility = 1044;
    private const int MealFacility = 45;        // انبار تولید غذای ایرانی
    private const int Tajrish = 11;             // انبار شعبه تجریش
    private const int Production = 5;           // انبار تولید (داخلی)
    private const int ConsumablesPurpose = ErpIssuancePurposes.Consumables;  // «ملزومات مصرفی» = ۱۰، ثابت در کد
    private static readonly DateOnly Day = new(2026, 10, 2);        // ۱۴۰۵/۰۷/۱۰
    private static readonly DateOnly IssueDate = new(2026, 10, 4);  // ۱۴۰۵/۰۷/۱۲

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _branchId;
    private readonly FakeErpReader _erp;
    private readonly PricingSettings _s = new()
    {
        ErpUsername = "erp", ErpPasswordEncrypted = "x",
        ReferenceFacilityId = RefFacility, ReferenceFacilityTitle = "انبار مرکزی",
        StaffMealFacilityId = MealFacility, StaffMealFacilityTitle = "انبار تولید غذای ایرانی",
        DefaultMarkupPct = 10
    };

    public StaffMealInvoiceTests()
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

        // 300: چلو مرغ (نهایی با BOM، پرس) | 320: برنج (ماده اولیه) | 340: قورمه‌سبزی (نهایی بدون BOM → در snapshot نیست)
        _erp = new FakeErpReader();
        _erp.Product(30, 3, "F-301", "چلو مرغ", 4, "پرس")
            .Product(32, 1, "R-101", "برنج", 1, "کیلوگرم")
            .Product(34, 3, "F-304", "قورمه‌سبزی", 4, "پرس");
    }

    public void Dispose() => _connection.Dispose();

    private void SaveSnapshot(DateOnly date, decimal avg300 = 900m)
    {
        using var db = new AppDbContext(_options);
        new SnapshotService(db).SaveAsync(new PricingRunResult
        {
            Date = date,
            Rows =
            {
                Row(300, ProductKinds.Final, "F-301", "چلو مرغ", "پرس", 1000m, avg300),
                Row(320, ProductKinds.Raw, "R-101", "برنج", "کیلوگرم", 333m, 350m)
            }
        }, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    private static PricedRow Row(int pfa, string kind, string code, string title, string unit, decimal? last, decimal? avg) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = unit, LastPrice = last, AvgPrice = avg, Detail = new CostNode()
    };

    private TransferInvoiceService Service(AppDbContext db)
        => new(db, new StubSettings(_s), new StubFactory(_erp), new InvoiceService(db, new NoStock()) { Today = () => IssueDate });

    private Task<TransferListResult> List(AppDbContext db, string kind)
        => Service(db).ListAsync(kind, Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg);

    private Task<TransferIssueResult> IssueAll(AppDbContext db, string kind)
        => Service(db).IssueRangeAsync(kind, Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, "anbar");

    // ---------------------------------------------------------------- classification

    [Fact]
    public async Task Classification_45ToBranch_StaffMeal_1044_Goods_45ToNonBranch_Internal_GoodsPageExcludesStaffMeals()
    {
        _erp.Transfer(10, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1))          // کالا
            .Transfer(20, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 2m, 4))      // غذای پرسنلی
            .Transfer(21, "2026-10-02", Production, "انبار تولید", MealFacility, 2, 7, (300, 1m, 4)) // ۴۵ به غیرشعبه → داخلی
            .Transfer(22, "2026-10-02", RefFacility, "انبار مرکزی", MealFacility, 2, 7, (300, 1m, 4)); // ۴۵ به ۱۰۴۴ → داخلی
        using var db = new AppDbContext(_options);

        var goods = await List(db, InvoiceKinds.Goods);
        var g = Assert.Single(goods.Rows);
        Assert.Equal((10, InvoiceKinds.Goods, TransferStates.Pending), (g.IssuanceId, g.Type, g.State));
        // صفحه‌ی «حواله انتقال و صدور فاکتور» (بدون kind) فقط کالا
        var legacy = await Service(db).ListAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg);
        Assert.Equal(new[] { 10 }, legacy.Rows.Select(r => r.IssuanceId));

        var meals = (await List(db, InvoiceKinds.StaffMeal)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal(new[] { 20, 21, 22 }, meals.Keys.OrderBy(x => x));
        Assert.All(meals.Values, r => Assert.Equal(InvoiceKinds.StaffMeal, r.Type));
        Assert.Equal(TransferStates.Pending, meals[20].State);
        Assert.Equal("شعبه تجریش", meals[20].BranchTitle);
        Assert.Equal(1800m, meals[20].Total);
        Assert.Equal(TransferStates.Internal, meals[21].State);
        Assert.Equal(TransferStates.Internal, meals[22].State);
        Assert.Contains(MealFacility, _erp.IssuanceListCalls);
    }

    [Fact]
    public async Task CenterConsumption_OnlyConsumablesPurposeFrom45_NoBranch_ValuedAtBom()
    {
        _erp.Transfer(30, "2026-10-02", 0, "", MealFacility, 2, ConsumablesPurpose, (300, 3m, 4))   // مصرف مرکز
            .Transfer(31, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4))          // انتقال → غذای پرسنلی، نه مصرف مرکز
            .Transfer(32, "2026-10-02", 0, "", RefFacility, 2, ConsumablesPurpose, (320, 1m, 1))     // همان هدف از ۱۰۴۴ → نیست
            .Transfer(33, "2026-10-02", 0, "", MealFacility, 1, ConsumablesPurpose, (300, 1m, 4));   // موقت → فهرست نمی‌شود
        using var db = new AppDbContext(_options);

        var list = await List(db, InvoiceKinds.CenterConsumption);
        var row = Assert.Single(list.Rows);
        Assert.Equal((30, InvoiceKinds.CenterConsumption, TransferStates.Pending), (row.IssuanceId, row.Type, row.State));
        Assert.Null(row.BranchId);
        Assert.Equal(InvoiceKinds.CenterTitle, row.BranchTitle);
        Assert.Equal(2700m, row.Total); // ۳ × ۹۰۰ (BOM، میانگین)
        Assert.Equal("ملزومات مصرفی", list.PurposeTitle);
        Assert.DoesNotContain((await List(db, InvoiceKinds.StaffMeal)).Rows, r => r.IssuanceId == 30);
        // فیلتر شعبه برای مصرف مرکز چیزی برنمی‌گرداند
        Assert.Empty((await Service(db).ListAsync(InvoiceKinds.CenterConsumption, Day, Day, InvoiceMethods.Avg, _branchId)).Rows);
    }

    // ---------------------------------------------------------------- pricing

    [Fact]
    public async Task StaffMeal_PricedFromTransferDaySnapshot_FallbackToLatestEarlier_WithWarning()
    {
        SaveSnapshot(Day.AddDays(1), avg300: 950m);
        _erp.Transfer(40, "2026-10-03", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4))   // روز خودش
            .Transfer(41, "2026-10-05", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4));  // snapshot نیست → ۲۰۲۶-۱۰-۰۳
        using var db = new AppDbContext(_options);

        var rows = (await List(db, InvoiceKinds.StaffMeal)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal((950m, "2026-10-03"), (rows[40].Total!.Value, rows[40].PriceDate!));
        Assert.Null(rows[40].PriceWarning);
        Assert.Equal((950m, "2026-10-03"), (rows[41].Total!.Value, rows[41].PriceDate!));
        Assert.Contains("قیمت روز حواله ذخیره نشده", rows[41].PriceWarning);

        // هیچ snapshotی تا آن روز → مسدود
        _erp.Transfer(42, "2026-09-28", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4));
        var early = (await List(db, InvoiceKinds.StaffMeal)).Rows.Single(r => r.IssuanceId == 42);
        Assert.Equal(TransferStates.Blocked, early.State);
    }

    [Fact]
    public async Task FoodWithoutPrice_NoBom_TransferBlocked_ReasonNamesFood_NightlySkips()
    {
        _erp.Transfer(50, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4), (340, 2m, 4));
        _erp.Transfer(51, "2026-10-02", 0, "", MealFacility, 2, ConsumablesPurpose, (340, 1m, 4));
        using var db = new AppDbContext(_options);

        var row = Assert.Single((await List(db, InvoiceKinds.StaffMeal)).Rows);
        Assert.Equal(TransferStates.Blocked, row.State);
        var reason = Assert.Single(row.Reasons);
        Assert.Contains("قیمت «قورمه‌سبزی» در قیمت‌های ذخیره‌شده‌ی روز 1405/07/10 نیست", reason);
        Assert.Contains("BOM در ERP تعریف نشده یا قیمت روز ذخیره نشده", reason);
        Assert.Equal(TransferStates.Blocked, Assert.Single((await List(db, InvoiceKinds.CenterConsumption)).Rows).State);

        var r = await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg);
        Assert.Empty(r.Issued);
        Assert.Contains(r.Skipped, s => s.IssuanceId == 50 && s.Reason.Contains("قورمه‌سبزی"));
        Assert.Empty(db.Invoices);
    }

    // ---------------------------------------------------------------- issue

    [Fact]
    public async Task IssueStaffMeal_KindSet_OwnNumberSequence_TitleAndMarkupDefault()
    {
        _erp.Transfer(10, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1))
            .Transfer(20, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 2m, 4));
        using var db = new AppDbContext(_options);

        Assert.Single((await IssueAll(db, InvoiceKinds.Goods)).Issued);
        var meal = Assert.Single((await IssueAll(db, InvoiceKinds.StaffMeal)).Issued);

        db.ChangeTracker.Clear();
        var inv = await db.Invoices.Include(i => i.Lines).SingleAsync(i => i.Id == meal.InvoiceId);
        Assert.Equal(InvoiceKinds.StaffMeal, inv.Kind);
        Assert.Equal("SM-050712-001", inv.Number);       // شمارنده‌ی جدا
        Assert.Equal("050712-001", db.Invoices.Single(i => i.Kind == InvoiceKinds.Goods).Number);
        Assert.Equal(MealFacility, inv.ErpSourceFacilityId);
        Assert.Equal(20, inv.ErpIssuanceId);
        Assert.Equal(_branchId, inv.BranchId);
        Assert.Equal(990m, Assert.Single(inv.Lines).UnitPrice); // ۹۰۰ + ۱۰٪ پیش‌فرض
        Assert.Equal("فاکتور غذای پرسنلی ارسالی به شعبه", InvoiceKinds.Title(inv.Kind));
        Assert.Equal(TransferStates.Issued, Assert.Single((await List(db, InvoiceKinds.StaffMeal)).Rows).State);
    }

    [Fact]
    public async Task IssueCenterConsumption_NoBranch_CenterTitle_CcNumber_NoMarkup_EvenIfRequested()
    {
        _erp.Transfer(30, "2026-10-02", 0, "", MealFacility, 2, ConsumablesPurpose, (300, 3m, 4));
        using var db = new AppDbContext(_options);

        var markups = new Dictionary<int, TransferMarkup> { [30] = new() { All = 50 } };
        var issued = Assert.Single((await Service(db).IssueAsync(InvoiceKinds.CenterConsumption, new[] { 30 }, InvoiceMethods.Avg, "fin", markups)).Issued);

        db.ChangeTracker.Clear();
        var inv = await db.Invoices.Include(i => i.Lines).SingleAsync();
        Assert.Equal(issued.InvoiceId, inv.Id);
        Assert.Equal(InvoiceKinds.CenterConsumption, inv.Kind);
        Assert.Null(inv.BranchId);
        Assert.Equal("مرکز", inv.BranchTitle);
        Assert.Equal("CC-050712-001", inv.Number);
        Assert.Equal(2700m, inv.Total);
        Assert.All(inv.Lines, l => Assert.Equal(0m, l.MarkupPct));
        Assert.Equal("برآورد ریالی مصرف پرسنلی مرکز", InvoiceKinds.Title(inv.Kind));
    }

    [Fact]
    public async Task Idempotency_StaffMealAndCenter_OneDocumentPerIssuance_CancelThenManualReissue()
    {
        _erp.Transfer(20, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4))
            .Transfer(30, "2026-10-02", 0, "", MealFacility, 2, ConsumablesPurpose, (300, 1m, 4));
        using var db = new AppDbContext(_options);

        Assert.Single((await IssueAll(db, InvoiceKinds.StaffMeal)).Issued);
        Assert.Single((await IssueAll(db, InvoiceKinds.CenterConsumption)).Issued);
        Assert.Empty((await IssueAll(db, InvoiceKinds.StaffMeal)).Issued);
        Assert.Empty((await IssueAll(db, InvoiceKinds.CenterConsumption)).Issued);
        var again = await Service(db).IssueAsync(InvoiceKinds.CenterConsumption, new[] { 30 }, InvoiceMethods.Avg, "fin", null);
        Assert.Contains("CC-050712-001", Assert.Single(again.Skipped).Reason);
        Assert.Empty((await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg)).Issued);
        Assert.Equal(2, db.Invoices.Count());

        // باطل → شبانه دوباره صادر نمی‌کند؛ انتخاب دستی شماره‌ی جدید
        var cc = db.Invoices.Single(i => i.Kind == InvoiceKinds.CenterConsumption);
        await new InvoiceService(db, new NoStock()).CancelAsync(cc.Id, "اشتباه", "fin");
        Assert.Equal(TransferStates.Cancelled, Assert.Single((await List(db, InvoiceKinds.CenterConsumption)).Rows).State);
        Assert.Empty((await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg)).Issued);
        var re = Assert.Single((await Service(db).IssueAsync(InvoiceKinds.CenterConsumption, new[] { 30 }, InvoiceMethods.Avg, "fin", null)).Issued);
        Assert.Equal("CC-050712-002", re.Number);
        // سند غذای پرسنلی یک حواله در فهرست مصرف مرکز دیده نمی‌شود (هدف دیگر)
        Assert.DoesNotContain((await List(db, InvoiceKinds.CenterConsumption)).Rows, r => r.IssuanceId == 20);
    }

    // ---------------------------------------------------------------- nightly

    [Fact]
    public async Task Nightly_CoversGoodsStaffMealAndCenterConsumption_AsSystem()
    {
        var today = TehranTime.Today();
        var yesterday = today.AddDays(-1);
        SaveSnapshot(yesterday);
        var iso = yesterday.ToString("yyyy-MM-dd");
        _erp.Transfer(10, iso, Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1))
            .Transfer(20, iso, Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4))
            .Transfer(30, iso, 0, "", MealFacility, 2, ConsumablesPurpose, (300, 1m, 4));
        _s.NightlyEnabled = false; _s.NightlyTime = "00:00"; _s.TransferAutoIssue = true; _s.TransferAutoIssueFrom = yesterday;
        var (_, job) = Nightly();

        await job.TickAsync(CancellationToken.None);

        using var db = new AppDbContext(_options);
        var kinds = db.Invoices.OrderBy(i => i.ErpIssuanceId).Select(i => new { i.ErpIssuanceId, i.Kind, i.CreatedBy }).ToList();
        Assert.Equal(new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption }, kinds.Select(k => k.Kind));
        Assert.All(kinds, k => Assert.Equal("system", k.CreatedBy));
    }

    // ---------------------------------------------------------------- feature off

    [Fact]
    public async Task SettingZero_StaffMealOff_NoErpReadOf45_ListDisabled_IssueRejected_NightlyGoodsOnly()
    {
        _s.StaffMealFacilityId = 0;
        Assert.False(_s.StaffMealActive);
        Assert.False(_s.CenterConsumptionActive);
        _erp.Transfer(10, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1))
            .Transfer(20, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);

        var list = await List(db, InvoiceKinds.StaffMeal);
        Assert.Empty(list.Rows);
        Assert.Contains("خاموش", list.Disabled);
        Assert.NotNull((await List(db, InvoiceKinds.CenterConsumption)).Disabled);
        await Assert.ThrowsAsync<InvoiceException>(() => Service(db).IssueAsync(InvoiceKinds.StaffMeal, new[] { 20 }, InvoiceMethods.Avg, "a", null));
        await Assert.ThrowsAsync<InvoiceException>(() => IssueAll(db, InvoiceKinds.StaffMeal));

        var r = await Service(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg);
        Assert.Equal(10, Assert.Single(r.Issued).IssuanceId);
        Assert.DoesNotContain(MealFacility, _erp.IssuanceListCalls);

        // هدف ملزومات مصرفی ثابت (۱۰) است؛ با انبار غذای پرسنلی روشن، مصرف مرکز هم روشن است
        _s.StaffMealFacilityId = MealFacility;
        Assert.True(_s.StaffMealActive);
        Assert.True(_s.CenterConsumptionActive);
        // همان انبار مرکزی = خاموش (حواله‌های آن فاکتور کالا هستند)
        _s.StaffMealFacilityId = RefFacility;
        Assert.False(_s.StaffMealActive);
    }

    [Fact]
    public async Task Settings_StaffMealDefault45_ZeroOff_SameAsRefRejected_ConsumablesPurpose_TransferRejected()
    {
        using var db = new AppDbContext(_options);
        var svc = new SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        var s = await svc.GetAsync();
        Assert.Equal(45, s.StaffMealFacilityId);
        Assert.Equal("انبار تولید غذای ایرانی", s.StaffMealFacilityTitle);
        Assert.Equal(10, s.CenterConsumptionPurpose); // ثابت در کد
        Assert.True(s.CenterConsumptionActive);

        SettingsUpdateRequest Req() => new() { ErpBaseUrl = "", TypeRaw = "1", TypeSemi = "2", TypeFinal = "3", NightlyTime = "06:00", ReferenceFacilityId = 1044 };
        var r = Req(); r.StaffMealFacilityId = 0;
        Assert.Null(await svc.SaveAsync(r, "admin"));
        Assert.Equal(0, (await svc.GetAsync()).StaffMealFacilityId);
        Assert.Null(await svc.SaveAsync(Req(), "admin")); // null = حفظ
        Assert.Equal(0, (await svc.GetAsync()).StaffMealFacilityId);
        r = Req(); r.StaffMealFacilityId = 1044;
        Assert.NotNull(await svc.SaveAsync(r, "admin"));
        r = Req(); r.StaffMealFacilityId = 45; r.StaffMealFacilityTitle = "انبار تولید غذای ایرانی";
        Assert.Null(await svc.SaveAsync(r, "admin"));
        var ui = await svc.GetForUiAsync();
        Assert.Equal((45, 10, "ملزومات مصرفی"), (ui.StaffMealFacilityId, ui.CenterConsumptionPurpose, ui.CenterConsumptionPurposeTitle));
        Assert.True((await svc.GetAsync()).CenterConsumptionActive);
        // هدف ثابت در جدول تنظیمات ذخیره نمی‌شود
        Assert.DoesNotContain(db.AppSettings.ToList(), x => x.Key == nameof(PricingSettings.CenterConsumptionPurpose));
    }

    // ---------------------------------------------------------------- manual / list / migration / print / excel

    [Fact]
    public async Task ManualInvoice_OptionalKind_DefaultGoods_StaffMealAllowed_CenterRejected()
    {
        using var db = new AppDbContext(_options);
        var svc = new InvoiceService(db, new EmptyStock()) { Today = () => IssueDate };
        CreateInvoiceRequest Req(string? kind) => new()
        {
            BranchId = _branchId, SendDate = "2026-10-02", PriceDate = "2026-10-02", Method = InvoiceMethods.Avg, Kind = kind,
            Lines = new() { new CreateInvoiceLine { PfaId = 300, Qty = 1 } }
        };
        Assert.Equal((InvoiceKinds.Goods, "050712-001"), ((await svc.CreateAsync(Req(null), "a")) is var g ? (g.Kind, g.Number) : default));
        Assert.Equal((InvoiceKinds.StaffMeal, "SM-050712-001"), ((await svc.CreateAsync(Req(InvoiceKinds.StaffMeal), "a")) is var m ? (m.Kind, m.Number) : default));
        await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req(InvoiceKinds.CenterConsumption), "a"));
        await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Req("x"), "a"));

        // فهرست «فاکتورهای صادرشده»: فیلتر نوع
        Assert.Equal(1, await svc.Query(new InvoiceFilter { Kind = InvoiceKinds.StaffMeal }).CountAsync());
        Assert.Equal(2, await svc.Query(new InvoiceFilter()).CountAsync());
    }

    [Fact]
    public void Migration_AddsKindWithGoodsDefault_BackfillsExisting_BranchIdNullable()
    {
        var ops = new NSShemroonPricingApp.Migrations.InvoiceKind().UpOperations;
        Assert.Contains(ops.OfType<AddColumnOperation>(), o => o.Table == "Invoices" && o.Name == "Kind" && Equals(o.DefaultValue, "goods") && !o.IsNullable);
        Assert.Contains(ops.OfType<AlterColumnOperation>(), o => o.Table == "Invoices" && o.Name == "BranchId" && o.IsNullable);
        Assert.Contains("SET [Kind] = N''goods''", Assert.Single(ops.OfType<SqlOperation>()).Sql);
    }

    [Fact]
    public async Task Migration_ExistingRowsReadAsGoods_SqliteModelDefault()
    {
        // ردیفی که بدون Kind درج شود (مثل فاکتورهای قبل از migration) «کالا» است
        using var db = new AppDbContext(_options);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Invoices (Number, IssueDate, SendDate, BranchId, BranchTitle, PriceSnapshotId, PriceDate, Method, Note, Total, Status, CreatedBy, CreatedAt) " +
            "VALUES ('050701-001', '2026-09-23', '2026-09-23', {0}, 'شعبه تجریش', 1, '2026-09-23', 'avg', '', 0, 'Active', 'a', '2026-09-23')", _branchId);
        Assert.Equal(InvoiceKinds.Goods, (await db.Invoices.AsNoTracking().SingleAsync()).Kind);
    }

    [Fact]
    public void PrintTemplate_TitlePerKind_BranchFacingRulesKept()
    {
        var js = File.ReadAllText(Path.Combine(ProjectRoot(), "wwwroot", "pricing", "js", "app.js"));
        Assert.Contains("فاکتور غذای پرسنلی ارسالی به شعبه", js);
        Assert.Contains("برآورد ریالی مصرف پرسنلی مرکز", js);
        Assert.Contains("فاکتور ارسال کالا به شعبه", js);
        // invoiceHtml عنوان را از نوع سند می‌گیرد و درصد/پایه/روش را چاپ نمی‌کند
        var start = js.IndexOf("function invoiceHtml(", StringComparison.Ordinal);
        var end = js.IndexOf("function invoiceNote(", start, StringComparison.Ordinal);
        var body = js[start..end];
        Assert.Contains("kindTitle(v.kind)", body);
        Assert.DoesNotContain("markupPct", body);
        Assert.DoesNotContain("baseUnitPrice", body);
        Assert.DoesNotContain("methodLabel", body);

        foreach (var (kind, title) in new[] { (InvoiceKinds.Goods, "فاکتور ارسال کالا به شعبه"), (InvoiceKinds.StaffMeal, "فاکتور غذای پرسنلی ارسالی به شعبه"), (InvoiceKinds.CenterConsumption, "برآورد ریالی مصرف پرسنلی مرکز") })
        {
            var inv = new Invoice { Number = "N", Kind = kind, BranchTitle = "x", IssueDate = IssueDate, SendDate = Day, PriceDate = Day, Lines = { new InvoiceLine { RowNo = 1, Title = "چلو مرغ", Qty = 1, UnitPrice = 990, BaseUnitPrice = 900, MarkupPct = 10, LineTotal = 990 } } };
            using var wb = new XLWorkbook(new MemoryStream(ExcelExportService.BuildInvoiceSheet(inv, "ریال", "شرکت")));
            var ws = wb.Worksheet(1);
            Assert.Equal(title, ws.Cell(1, 4).GetString());
            var text = string.Join("|", ws.CellsUsed().Select(c => c.GetString()));
            Assert.DoesNotContain("٪ افزایش", text);
            Assert.DoesNotContain("900", text);
        }
    }

    [Fact]
    public async Task Excel_ListAndDetailSheets_IncludeKind()
    {
        _erp.Transfer(10, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (320, 1m, 1))
            .Transfer(20, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4))
            .Transfer(30, "2026-10-02", 0, "", MealFacility, 2, ConsumablesPurpose, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        foreach (var k in new[] { InvoiceKinds.Goods, InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption }) await IssueAll(db, k);
        var all = await db.Invoices.Include(i => i.Lines).AsNoTracking().OrderBy(i => i.Id).ToListAsync();

        using var wb = new XLWorkbook(new MemoryStream(ExcelExportService.BuildInvoices(all, "ریال")));
        var sum = wb.Worksheet("خلاصه فاکتورها");
        Assert.Equal("نوع فاکتور", sum.Cell(1, 19).GetString());
        Assert.Equal(new[] { "کالا", "غذای پرسنلی", "مصرف مرکز" }, new[] { 2, 3, 4 }.Select(r => sum.Cell(r, 19).GetString()));
        var lines = wb.Worksheet("اقلام");
        Assert.Equal("نوع فاکتور", lines.Cell(1, 20).GetString());
        Assert.Equal("غذای پرسنلی", lines.Cell(3, 20).GetString());
        var detail = wb.Worksheet("ریز فاکتورها");
        Assert.Contains(detail.Column(1).CellsUsed(), c => c.GetString().StartsWith("غذای پرسنلی SM-050712-001"));
        Assert.Contains(detail.Column(1).CellsUsed(), c => c.GetString().StartsWith("مصرف مرکز CC-050712-001 — مرکز"));

        // فیلتر نوع در API فهرست
        var c = new InvoicesController(new InvoiceService(db, new NoStock()), new StubSettings(_s), db);
        c.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.List(null, null, null, null, InvoiceKinds.CenterConsumption, CancellationToken.None));
        Assert.Equal(1, (int)ok.Value!.GetType().GetProperty("total")!.GetValue(ok.Value)!);
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await c.List(null, null, null, null, "bad", CancellationToken.None));
    }

    [Fact]
    public async Task Dashboard_BranchTotalsExcludeCenterConsumption_ByKindSplit()
    {
        var today = TehranTime.Today();
        SaveSnapshot(today);
        var iso = today.ToString("yyyy-MM-dd");
        _erp.Transfer(20, iso, Tajrish, "تجریش", MealFacility, 2, 7, (300, 1m, 4))
            .Transfer(30, iso, 0, "", MealFacility, 2, ConsumablesPurpose, (300, 2m, 4));
        using var db = new AppDbContext(_options);
        await Service(db).ListAsync(InvoiceKinds.StaffMeal, today, today, InvoiceMethods.Avg);
        await Service(db).IssueRangeAsync(InvoiceKinds.StaffMeal, today, today, InvoiceMethods.Avg, "a");
        await Service(db).IssueRangeAsync(InvoiceKinds.CenterConsumption, today, today, InvoiceMethods.Avg, "a");

        var data = await new DashboardService(db).GetAsync(Roles.Admin);
        Assert.Equal(1, data.Invoices!.MonthCount);
        Assert.Equal(990m, data.Invoices.MonthTotal);
        var byKind = data.Invoices.ByKind.ToDictionary(k => k.Kind);
        Assert.Equal((1, 990m), (byKind[InvoiceKinds.StaffMeal].Count, byKind[InvoiceKinds.StaffMeal].Total));
        Assert.Equal((1, 1800m), (byKind[InvoiceKinds.CenterConsumption].Count, byKind[InvoiceKinds.CenterConsumption].Total));
        Assert.DoesNotContain(data.Invoices.ByBranch, b => b.Title == "مرکز");
    }

    [Fact]
    public async Task ErpReader_IssuancePurposeEnum_ReadOnlyPath_ParsedOrNull()
    {
        var paths = new List<string>();
        var reader = new ErpReader(new StubClient(p =>
        {
            paths.Add(p);
            return "{\"succeeded\":true,\"result\":[{\"code\":7,\"title\":\"انتقال\",\"isActive\":true},{\"code\":12,\"title\":\"ملزومات مصرفی\",\"isActive\":true}]}";
        }));
        var list = await reader.GetIssuancePurposesAsync();
        Assert.Equal("enums/ISSUANCE-PURPOSE-TYPE", Assert.Single(paths));
        Assert.Equal(new[] { (7, "انتقال"), (12, "ملزومات مصرفی") }, list!.Select(x => (x.Code, x.Title!)));

        var broken = new ErpReader(new StubClient(_ => throw new ErpException("nf", 404, "")));
        Assert.Null(await broken.GetIssuancePurposesAsync());
    }

    [Fact]
    public async Task TransfersController_KindParam_Validated()
    {
        using var db = new AppDbContext(_options);
        var c = new TransfersController(Service(db));
        c.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        var bad = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await c.List("2026-10-01", "2026-10-02", "avg", null, "x", CancellationToken.None));
        Assert.Equal(400, bad.StatusCode);
        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.List("2026-10-01", "2026-10-02", "avg", null, InvoiceKinds.StaffMeal, CancellationToken.None));
        Assert.Equal(InvoiceKinds.StaffMeal, Assert.IsType<TransferListResult>(ok.Value).Kind);
    }

    // ---------------------------------------------------------------- «٪ افزایش» یک‌جا روی حواله‌های انتخاب‌شده (SM-)

    private static TransfersController WithUser(TransfersController c, string role)
    {
        c.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = role.ToLowerInvariant(), Role = role };
        return c;
    }

    /// <summary>دو حواله‌ی غذای پرسنلی به تجریش: ۲۰ (چلو مرغ ۲ پرس + برنج ۱ کیلو) و ۲۱ (چلو مرغ ۳ پرس)</summary>
    private void TwoMeals()
        => _erp.Transfer(20, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 2m, 4), (320, 1m, 1))
               .Transfer(21, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (300, 3m, 4));

    private static Dictionary<int, TransferMarkup> AllOf(decimal pct, params int[] ids)
        => ids.ToDictionary(id => id, _ => new TransferMarkup { All = pct });

    [Fact]
    public async Task BulkMarkup_StaffMeal_SeveralSelected_EveryLineGetsPct_RoundedPrice_TotalsCorrect()
    {
        TwoMeals();
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), Roles.Finance);

        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.Issue(new IssueTransfersRequest
        {
            Ids = new() { 20, 21 }, Method = InvoiceMethods.Avg, Kind = InvoiceKinds.StaffMeal, Markups = AllOf(12.5m, 20, 21)
        }, CancellationToken.None));
        Assert.Equal(2, Assert.IsType<TransferIssueResult>(ok.Value).Issued.Count);

        db.ChangeTracker.Clear();
        var invs = await db.Invoices.Include(i => i.Lines).AsNoTracking().OrderBy(i => i.ErpIssuanceId).ToListAsync();
        Assert.All(invs, i => Assert.StartsWith("SM-", i.Number));
        foreach (var line in invs.SelectMany(i => i.Lines))
        {
            Assert.Equal(12.5m, line.MarkupPct);
            Assert.Equal(Math.Round(line.BaseUnitPrice * 1.125m, 0, MidpointRounding.AwayFromZero), line.UnitPrice);
            Assert.Equal(Math.Round(line.UnitPrice * line.Qty, 0, MidpointRounding.AwayFromZero), line.LineTotal);
        }
        var l20 = invs[0].Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(new[] { 900m, 350m }, l20.Select(l => l.BaseUnitPrice));
        Assert.Equal(new[] { 1013m, 394m }, l20.Select(l => l.UnitPrice));   // ۱۰۱۲٫۵ → ۱۰۱۳، ۳۹۳٫۷۵ → ۳۹۴
        Assert.Equal(1013m * 2 + 394m, invs[0].Total);
        Assert.Equal(1013m * 3, invs[1].Total);
        Assert.All(invs, i => Assert.Equal(i.Lines.Sum(l => l.LineTotal), i.Total));
    }

    [Fact]
    public async Task BulkMarkup_CenterConsumption_StaysZero_EvenWhenAdminSendsMarkup_SummaryRejected()
    {
        _erp.Transfer(30, "2026-10-02", 0, "", MealFacility, 2, ConsumablesPurpose, (300, 3m, 4));
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), Roles.Admin);

        var bad = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await c.MarkupSummaryExcel(new IssueTransfersRequest
        {
            Ids = new() { 30 }, Method = InvoiceMethods.Avg, Kind = InvoiceKinds.CenterConsumption, Markups = AllOf(40m, 30)
        }, CancellationToken.None));
        Assert.Equal(400, bad.StatusCode);

        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.Issue(new IssueTransfersRequest
        {
            Ids = new() { 30 }, Method = InvoiceMethods.Avg, Kind = InvoiceKinds.CenterConsumption, Markups = AllOf(40m, 30)
        }, CancellationToken.None));
        var inv = await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync();
        Assert.StartsWith("CC-", inv.Number);
        Assert.All(inv.Lines, l => { Assert.Equal(0m, l.MarkupPct); Assert.Equal(900m, l.UnitPrice); });
        Assert.Equal(2700m, inv.Total);
    }

    [Fact]
    public async Task BulkMarkup_Warehouse_MarkupStripped_NoMarkupApplied_SummaryForbidden()
    {
        _s.DefaultMarkupPct = 0; // «بدون افزایش»: انبار هرگز درصد درخواستی را نمی‌گیرد (فقط پیش‌فرض تنظیمات)
        TwoMeals();
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), Roles.Warehouse);
        var request = new IssueTransfersRequest
        {
            Ids = new() { 20, 21 }, Method = InvoiceMethods.Avg, Kind = InvoiceKinds.StaffMeal, Markups = AllOf(40m, 20, 21)
        };

        var forbidden = Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await c.MarkupSummaryExcel(request, CancellationToken.None));
        Assert.Equal(403, forbidden.StatusCode);
        Assert.Empty(db.Invoices);

        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.Issue(request, CancellationToken.None));
        var lines = (await db.Invoices.Include(i => i.Lines).AsNoTracking().ToListAsync()).SelectMany(i => i.Lines).ToList();
        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => { Assert.Equal(0m, l.MarkupPct); Assert.Equal(l.BaseUnitPrice, l.UnitPrice); });
    }

    [Fact]
    public async Task BulkMarkup_ManualLinePrice_MarkupOnTopOfManualBase()
    {
        TwoMeals();
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), Roles.Admin);

        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await c.Issue(new IssueTransfersRequest
        {
            Ids = new() { 20 }, Method = InvoiceMethods.Avg, Kind = InvoiceKinds.StaffMeal, Markups = AllOf(10m, 20),
            Prices = new() { [20] = new() { [300] = 1200m } }
        }, CancellationToken.None));
        var lines = (await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync()).Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(InvoicePriceSources.ManualLine, lines[0].PriceSource);
        Assert.Equal((1200m, 10m, 1320m), (lines[0].BaseUnitPrice, lines[0].MarkupPct, lines[0].UnitPrice));
        Assert.Equal((350m, 10m, 385m), (lines[1].BaseUnitPrice, lines[1].MarkupPct, lines[1].UnitPrice));
    }

    [Fact]
    public async Task MarkupSummary_BeforeAfter_MatchesIssuedInvoices_NoDocumentCreated()
    {
        TwoMeals();
        using var db = new AppDbContext(_options);
        var markups = AllOf(12.5m, 20);
        markups[21] = new TransferMarkup { All = 5m, Lines = new() { [300] = 20m } };
        var prices = new Dictionary<int, Dictionary<int, decimal>> { [20] = new() { [320] = 400m } };

        var sum = await Service(db).MarkupSummaryAsync(InvoiceKinds.StaffMeal, new[] { 20, 21, 99 }, InvoiceMethods.Avg, markups, prices);
        Assert.Empty(db.Invoices);
        Assert.Equal(new[] { 20, 21 }, sum.Rows.Select(r => r.IssuanceId));
        Assert.Equal(99, Assert.Single(sum.Skipped).IssuanceId);
        var r20 = sum.Rows[0];
        Assert.Equal("شعبه تجریش", r20.BranchTitle);
        Assert.Equal(12.5m, r20.MarkupPct);
        Assert.Equal(900m * 2 + 400m, r20.TotalBefore);
        Assert.Equal(1013m * 2 + 450m, r20.TotalAfter); // ۴۰۰ دستی + ۱۲٫۵٪ = ۴۵۰
        Assert.Equal(InvoicePriceSources.ManualLine, r20.Lines[1].PriceSource);
        Assert.Equal(20m, sum.Rows[1].MarkupPct);        // درصد قلم بر «همه» مقدم
        Assert.Equal(1080m * 3, sum.Rows[1].TotalAfter);
        Assert.Equal(sum.Rows.Sum(r => r.TotalAfter), sum.TotalAfter);

        // همان درخواست صادر شود → جمع هر فاکتور = «بعد از افزایش» فهرست
        await Service(db).IssueAsync(InvoiceKinds.StaffMeal, new[] { 20, 21 }, InvoiceMethods.Avg, "fin", markups, prices);
        db.ChangeTracker.Clear();
        var totals = await db.Invoices.AsNoTracking().OrderBy(i => i.ErpIssuanceId).Select(i => i.Total).ToListAsync();
        Assert.Equal(sum.Rows.Select(r => r.TotalAfter), totals);

        // صادرشده دیگر در فهرست نیست (دلیل صدور)
        var after = await Service(db).MarkupSummaryAsync(InvoiceKinds.StaffMeal, new[] { 20 }, InvoiceMethods.Avg, markups, null);
        Assert.Empty(after.Rows);
        Assert.Contains("قبلاً سند", Assert.Single(after.Skipped).Reason);
    }

    [Theory]
    [InlineData(Roles.Admin, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Warehouse, 403)]
    [InlineData(Roles.Viewer, 403)]
    public async Task MarkupSummaryExcel_RoleGated_AttributeAndAction(string role, int expected)
    {
        Assert.Equal(expected, await PlatformMatrixTests.StatusFor(typeof(TransfersController), nameof(TransfersController.MarkupSummaryExcel), role));
        // issue همچنان برای انبار باز است
        Assert.Equal(role == Roles.Viewer ? 403 : 200, await PlatformMatrixTests.StatusFor(typeof(TransfersController), nameof(TransfersController.Issue), role));

        TwoMeals();
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), role);
        var res = await c.MarkupSummaryExcel(new IssueTransfersRequest
        {
            Ids = new() { 20, 21 }, Method = InvoiceMethods.Avg, Kind = InvoiceKinds.StaffMeal, Markups = AllOf(12.5m, 20, 21)
        }, CancellationToken.None);
        if (expected == 403)
        {
            Assert.Equal(403, Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(res).StatusCode);
            return;
        }
        var file = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(res);
        Assert.StartsWith("staff-meal-markup-before-after-", file.FileDownloadName);
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        var ws = wb.Worksheet(TransferMarkupSummaryBuilder.RowsSheet);
        Assert.Equal("شعبه تجریش", ws.Cell(2, 1).GetString());
        Assert.Equal(2150m, ws.Cell(2, 5).GetValue<decimal>());   // ۹۰۰×۲ + ۳۵۰
        Assert.Equal(12.5m, ws.Cell(2, 6).GetValue<decimal>());
        Assert.Equal(2420m, ws.Cell(2, 7).GetValue<decimal>());   // ۱۰۱۳×۲ + ۳۹۴
        Assert.Equal(2700m, ws.Cell(3, 5).GetValue<decimal>());
        Assert.Equal(3039m, ws.Cell(3, 7).GetValue<decimal>());
        Assert.Equal(5459m, ws.Cell(4, 7).GetValue<decimal>());   // جمع
        var wl = wb.Worksheet(TransferMarkupSummaryBuilder.LinesSheet);
        Assert.Equal(1013m, wl.Cell(2, 11).GetValue<decimal>());
        Assert.Empty(db.Invoices);
    }

    // ---------------------------------------------------------------- stubs

    private (ServiceProvider Sp, NightlyPricingService Job) Nightly()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<ISnapshotService, SnapshotService>();
        services.AddSingleton<ISettingsService>(new StubSettings(_s));
        services.AddSingleton<IErpClientFactory>(new StubFactory(_erp));
        services.AddScoped<ICentralStockService, NoStock>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<ITransferInvoiceService, TransferInvoiceService>();
        var sp = services.BuildServiceProvider();
        return (sp, new NightlyPricingService(sp.GetRequiredService<IServiceScopeFactory>(), new NoRuns(), NullLogger<NightlyPricingService>.Instance));
    }

    private static string ProjectRoot([CallerFilePath] string path = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    private sealed class NoStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => throw new InvalidOperationException("فاکتور حواله نباید موجودی بخواند");
    }

    private sealed class EmptyStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => Task.FromResult(new CentralStock());
    }

    private sealed class NoRuns : IPricingRunService
    {
        public PricingRun Start(DateOnly date, string startedBy) => throw new NotSupportedException();
        public PricingRun? Get(Guid id) => null;
        public Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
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
