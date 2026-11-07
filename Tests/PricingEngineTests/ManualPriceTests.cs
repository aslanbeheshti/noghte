using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// جدول I/O پلن «قیمت دستی کالا در فاکتورها»: یک تست به ازای هر ردیف + تقدم، نقش‌ها، سابقه/غیرفعال‌سازی، ٪ افزایش و اکسل.
/// </summary>
public sealed class ManualPriceTests : IDisposable
{
    private const int RefFacility = 1;
    private const int Tajrish = 11;
    private static readonly DateOnly Day = new(2026, 10, 2);        // ۱۴۰۵/۰۷/۱۰
    private static readonly DateOnly IssueDate = new(2026, 10, 4);  // ۱۴۰۵/۰۷/۱۲

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _branchId;
    private readonly FakeErpReader _erp;
    private readonly StubSettings _settings = new(new PricingSettings { ReferenceFacilityId = RefFacility, ReferenceFacilityTitle = "انبار مرکزی" });

    public ManualPriceTests()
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

        // 300: چلو مرغ (در snapshot) | 310: بدون میانگین | 340: کباب بدون BOM (در ERP، بیرون از snapshot)
        _erp = new FakeErpReader();
        _erp.Product(30, 3, "F-301", "چلو مرغ", 4, "پرس")
            .Product(31, 3, "F-302", "چلو قیمه", 4, "پرس")
            .Product(34, 3, "F-340", "کباب بدون BOM", 4, "پرس");
    }

    public void Dispose() => _connection.Dispose();

    private void SaveSnapshot(DateOnly date)
    {
        using var db = new AppDbContext(_options);
        new SnapshotService(db).SaveAsync(new PricingRunResult
        {
            Date = date,
            Rows =
            {
                Row(300, ProductKinds.Final, "F-301", "چلو مرغ", "پرس", 1000m, 900m),
                Row(310, ProductKinds.Final, "F-302", "چلو قیمه", "پرس", 2500m, null)
            }
        }, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    private static PricedRow Row(int pfa, string kind, string code, string title, string unit, decimal? last, decimal? avg) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = unit,
        LastPrice = last, AvgPrice = avg, Detail = new CostNode()
    };

    private InvoiceService Invoices(AppDbContext db, ICentralStockService? stock = null)
        => new(db, stock ?? new NoStock()) { Today = () => IssueDate };

    private TransferInvoiceService Transfers(AppDbContext db) => new(db, _settings, new StubFactory(_erp), Invoices(db));

    private ManualPriceService Prices(AppDbContext db, DateOnly? today = null)
        => new(db, _settings, new StubFactory(_erp)) { Today = () => today ?? IssueDate };

    private Task<TransferListResult> List(AppDbContext db) => Transfers(db).ListAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg);

    private static AddManualPriceRequest Add(int pfa, decimal price, DateOnly from, string? title = null, string? unit = null)
        => new() { PfaId = pfa, UnitPrice = price, EffectiveFrom = from.ToString("yyyy-MM-dd"), Title = title, Unit = unit, Code = "C-" + pfa };

    // Fill missing (item)
    [Fact]
    public async Task FillMissing_Item_BlockedTransferBecomesPending_IssuedWithManualItemLine_AndNightlyIssuesIt()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4), (340, 3m, 4));
        using var db = new AppDbContext(_options);

        var before = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Blocked, before.State);
        Assert.True(before.PriceMissingOnly);
        var missing = before.Lines.Single(l => l.PfaId == 340);
        Assert.True(missing.PriceMissing);
        Assert.Equal(3m, missing.Qty);          // مقدار با وجود نبودِ قیمت محاسبه می‌شود
        Assert.Null(missing.UnitPrice);

        // تاریخ اجرا ≤ روز حواله؛ عنوان/واحد از کاتالوگ ERP
        await Prices(db).AddAsync(Add(340, 5000m, Day.AddDays(-1), "کباب بدون BOM", "پرس"), "fin");

        var after = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Pending, after.State);
        var line = after.Lines.Single(l => l.PfaId == 340);
        Assert.Equal(InvoicePriceSources.ManualItem, line.PriceSource);
        Assert.Equal(5000m, line.UnitPrice);
        Assert.Equal(2m * 900m + 3m * 5000m, after.Total);

        // صدور خودکار شبانه همان قیمت دستی را می‌گیرد
        var nightly = await Transfers(db).RunNightlyAsync(Day.AddDays(1), Day, InvoiceMethods.Avg);
        Assert.Single(nightly.Issued);
        db.ChangeTracker.Clear();
        var inv = await db.Invoices.Include(i => i.Lines).SingleAsync();
        Assert.Equal(TransferInvoiceService.SystemUser, inv.CreatedBy);
        var manual = inv.Lines.Single(l => l.PfaId == 340);
        Assert.Equal(InvoicePriceSources.ManualItem, manual.PriceSource);
        Assert.NotNull(manual.ManualPriceId);
        Assert.Equal(5000m, manual.BaseUnitPrice);
        Assert.Equal("کباب بدون BOM", manual.Title);
        Assert.Equal("F-340", manual.Code);
        Assert.Equal("پرس", manual.Unit);
        Assert.Equal(ProductKinds.Final, manual.Kind);
        Assert.False(manual.Incomplete);
        Assert.Equal(InvoicePriceSources.Snapshot, inv.Lines.Single(l => l.PfaId == 300).PriceSource);
    }

    // Fill missing (line)
    [Fact]
    public async Task FillMissing_Line_OverrideIssuesThatInvoiceOnly_NextTransferStillBlocked_NoOverrideStaysBlocked()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 2m, 4))
            .Transfer(19, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 1m, 4));
        using var db = new AppDbContext(_options);

        // بدون قیمت دستی: مسدود می‌ماند
        var none = await Transfers(db).IssueAsync(InvoiceKinds.Goods, new[] { 18 }, InvoiceMethods.Avg, "anbar", null, null);
        Assert.Empty(none.Issued);
        Assert.Contains("قیمت", Assert.Single(none.Skipped).Reason);

        var prices = new Dictionary<int, Dictionary<int, decimal>> { [18] = new() { [340] = 7000m } };
        var r = await Transfers(db).IssueAsync(InvoiceKinds.Goods, new[] { 18 }, InvoiceMethods.Avg, "anbar", null, prices);
        Assert.Single(r.Issued);
        db.ChangeTracker.Clear();
        var line = (await db.Invoices.Include(i => i.Lines).SingleAsync()).Lines.Single();
        Assert.Equal(InvoicePriceSources.ManualLine, line.PriceSource);
        Assert.Null(line.ManualPriceId);
        Assert.Equal(7000m, line.BaseUnitPrice);
        Assert.Equal(14000m, line.LineTotal);
        Assert.Equal("پرس", line.Unit);

        // فقط همان فاکتور: ذخیره نمی‌شود و حواله‌ی بعدی همان کالا مسدود است
        Assert.Empty(db.ManualItemPrices);
        var next = (await List(db)).Rows.Single(x => x.IssuanceId == 19);
        Assert.Equal(TransferStates.Blocked, next.State);
    }

    [Fact]
    public async Task LineOverride_InvalidPrice_400BeforeAnyInvoice()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 2m, 4));
        using var db = new AppDbContext(_options);
        foreach (var bad in new[] { 0m, 0.4m, -5m, 1_000_000_000_001m }) // ۰٫۴ به ۰ گرد می‌شود
        {
            var prices = new Dictionary<int, Dictionary<int, decimal>> { [18] = new() { [340] = bad } };
            var ex = await Assert.ThrowsAsync<InvoiceException>(() => Transfers(db).IssueAsync(InvoiceKinds.Goods, new[] { 18 }, InvoiceMethods.Avg, "anbar", null, prices));
            Assert.Equal(400, ex.StatusCode);
        }
        Assert.Empty(db.Invoices);
    }

    // Override computed + Effective date
    [Fact]
    public async Task OverrideComputed_ManualWinsFromItsDate_EarlierInvoiceUsesSnapshot()
    {
        SaveSnapshot(Day.AddDays(-3));
        _erp.Transfer(17, "2026-09-29", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))   // قبل از تاریخ اجرا
            .Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        await Prices(db).AddAsync(Add(300, 1500m, Day), "fin");

        var rows = (await List(db)).Rows.ToDictionary(r => r.IssuanceId);
        Assert.Equal(900m, rows[17].Total);
        Assert.Equal(InvoicePriceSources.Snapshot, rows[17].Lines.Single().PriceSource);
        Assert.Equal(1500m, rows[18].Total);
        Assert.Equal(InvoicePriceSources.ManualItem, rows[18].Lines.Single().PriceSource);

        await Transfers(db).IssueRangeAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, "anbar");
        db.ChangeTracker.Clear();
        var byIssuance = await db.Invoices.Include(i => i.Lines).ToDictionaryAsync(i => i.ErpIssuanceId!.Value);
        Assert.Equal(900m, byIssuance[17].Lines.Single().BaseUnitPrice);
        Assert.Equal(1500m, byIssuance[18].Lines.Single().BaseUnitPrice);
    }

    [Fact]
    public async Task EffectiveDate_FutureManualPriceIgnoredByEarlierManualInvoice()
    {
        using var db = new AppDbContext(_options);
        await Prices(db).AddAsync(Add(300, 1500m, Day.AddDays(8)), "fin"); // ۱۴۰۵/۰۷/۱۸ > روز مبنا
        var inv = await Invoices(db, new FixedStock()).CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 300, Qty = 1 }), "anbar");
        Assert.Equal(900m, inv.Lines.Single().BaseUnitPrice);
        Assert.Equal(InvoicePriceSources.Snapshot, inv.Lines.Single().PriceSource);
    }

    // Not in snapshot: missing title/unit
    [Fact]
    public async Task NotInSnapshot_UnknownUnit_BlockedWithUnknownMetaReason()
    {
        _erp.Products.Add(new ErpProduct { Id = 35, Type = 3, Code = "F-350", Title = "بی‌واحد", UnitId = 4, UnitTitle = null });
        _erp.Pfas.Add(new ErpPfa { Id = 350, ProductId = 35, Title = "بی‌واحد", Code = "F-350", UnitId = 4, UnitFactor = 1, UnitTitle = null });
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (350, 1m, 4));
        using var db = new AppDbContext(_options);
        LegacyRow(db, 350, 100m, Day, title: ""); // ردیف بدون واحد (ثبت جدید آن را رد می‌کند)

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Blocked, row.State);
        Assert.False(row.PriceMissingOnly);
        Assert.Contains("واحد/عنوان نامشخص", Assert.Single(row.Reasons));
    }

    [Fact]
    public async Task ManualInvoice_NotInSnapshot_MetaFromManualRow_OrUnknownMeta400()
    {
        using var db = new AppDbContext(_options);
        var stock = new FixedStock { Stock = StockOf((340, 5m), (360, 5m)) };
        await Prices(db).AddAsync(Add(340, 5000m, Day, "کباب بدون BOM", "پرس"), "fin");
        LegacyRow(db, 360, 100m, Day, title: "بی‌واحد");
        // ثبت جدید کالای بیرون از snapshot بدون واحد یا عنوان: 400 «واحد/عنوان نامشخص»
        foreach (var (t, u) in new[] { ("بی‌واحد", (string?)null), (null, "پرس") })
        {
            var ex400 = await Assert.ThrowsAsync<InvoiceException>(() => Prices(db).AddAsync(Add(360, 100m, Day, t, u), "fin"));
            Assert.Equal(400, ex400.StatusCode);
            Assert.Contains("واحد/عنوان نامشخص", ex400.Message);
        }
        Assert.Single(db.ManualItemPrices.Where(m => m.PfaId == 360));

        var picker = await Invoices(db, stock).PickerAsync(Day, Day, InvoiceMethods.Avg);
        var kabob = picker.Items.Single(i => i.PfaId == 340);
        Assert.True(kabob.Selectable);
        Assert.Equal(5000m, kabob.Price);
        Assert.Equal(InvoicePriceSources.ManualItem, kabob.PriceSource);
        Assert.Equal("پرس", kabob.Unit);
        var noUnit = picker.Items.Single(i => i.PfaId == 360);
        Assert.False(noUnit.Selectable);
        Assert.Contains("واحد/عنوان نامشخص", noUnit.Reason);

        var inv = await Invoices(db, stock).CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 340, Qty = 2 }), "anbar");
        var line = inv.Lines.Single();
        Assert.Equal(("C-340", "کباب بدون BOM", "پرس", 10000m), (line.Code, line.Title, line.Unit, line.LineTotal));
        Assert.Equal(InvoicePriceSources.ManualItem, line.PriceSource);

        var ex = await Assert.ThrowsAsync<InvoiceException>(() => Invoices(db, stock).CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 360, Qty = 1 }), "anbar"));
        Assert.Contains("واحد/عنوان نامشخص", ex.Message);
    }

    // Change / remove + history
    [Fact]
    public async Task ChangeAndRemove_NewRowKeepsHistory_LatestActiveUsed_DeactivateFallsBack()
    {
        using var db = new AppDbContext(_options);
        var svc = Prices(db, today: Day.AddDays(5));
        var a = await svc.AddAsync(Add(300, 1100m, Day), "fin");
        var b = await svc.AddAsync(Add(300, 1200m, Day), "anbar");          // همان تاریخ: جایگزین (قبلی غیرفعال)
        var c = await svc.AddAsync(Add(300, 1300m, Day.AddDays(3)), "admin");

        var list = (await svc.ListAsync()).Rows;
        Assert.Equal(3, list.Count); // سابقه‌ی کامل، هیچ ردیفی حذف نشده
        var oldA = list.Single(r => r.Id == a.Id);
        Assert.False(oldA.IsActive);
        Assert.Equal("anbar", oldA.DeactivatedBy);
        Assert.NotNull(oldA.DeactivatedAt);
        Assert.True(list.Single(r => r.Id == c.Id).IsCurrent);

        Assert.Equal(1200m, (await ManualPriceService.ResolveAsync(db, new[] { 300 }, Day.AddDays(1)))[300].UnitPrice);
        Assert.Equal(1300m, (await ManualPriceService.ResolveAsync(db, new[] { 300 }, Day.AddDays(3)))[300].UnitPrice);

        var off = await svc.DeactivateAsync(c.Id, "fin");
        Assert.False(off.IsActive);
        Assert.Equal(1200m, (await ManualPriceService.ResolveAsync(db, new[] { 300 }, Day.AddDays(3)))[300].UnitPrice);
        Assert.Equal(409, (await Assert.ThrowsAsync<InvoiceException>(() => svc.DeactivateAsync(c.Id, "fin"))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<InvoiceException>(() => svc.DeactivateAsync(9999, "fin"))).StatusCode);

        await svc.DeactivateAsync(b.Id, "fin");
        Assert.Empty(await ManualPriceService.ResolveAsync(db, new[] { 300 }, Day.AddDays(3)));
        var inv = await Invoices(db, new FixedStock()).CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 300, Qty = 1 }), "anbar");
        Assert.Equal(900m, inv.Lines.Single().BaseUnitPrice); // بازگشت به snapshot
        Assert.Equal(3, db.ManualItemPrices.Count());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1_000_000_000_001)]
    public async Task Add_InvalidPriceOrDate_400(decimal price)
    {
        using var db = new AppDbContext(_options);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => Prices(db).AddAsync(Add(300, price, Day), "fin"))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => Prices(db).AddAsync(new AddManualPriceRequest { PfaId = 300, UnitPrice = 10m }, "fin"))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => Prices(db).AddAsync(new AddManualPriceRequest { PfaId = 0, UnitPrice = 10m, EffectiveFrom = "2026-10-02" }, "fin"))).StatusCode);
        Assert.Empty(db.ManualItemPrices);
    }

    [Fact]
    public async Task Add_InSnapshot_MetadataFromSnapshot()
    {
        using var db = new AppDbContext(_options);
        var row = await Prices(db).AddAsync(Add(300, 1234.4m, Day, "عنوان کلاینت", "کیلو"), "fin");
        Assert.Equal(("F-301", "چلو مرغ", "پرس", 1234m), (row.Code, row.Title, row.Unit, row.UnitPrice));
        Assert.Equal("fin", row.CreatedBy);
    }

    // Roles
    [Theory]
    [InlineData(Roles.Admin, 200)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Warehouse, 200)]
    [InlineData(Roles.Viewer, 403)]
    [InlineData(null, 401)]
    public async Task RoleFilter_ManualPriceEndpoints(string? role, int expected)
    {
        var c = typeof(ManualPricesController);
        foreach (var action in new[] { nameof(ManualPricesController.Add), nameof(ManualPricesController.Deactivate), nameof(ManualPricesController.List), nameof(ManualPricesController.Items) })
            Assert.Equal(expected, await PlatformMatrixTests.StatusFor(c, action, role));
    }

    // Manual invoice: greyed picker item
    [Fact]
    public async Task ManualInvoice_GreyedItem_ItemPriceMakesSelectable_LineOverrideMarked_InvalidPrice400()
    {
        using var db = new AppDbContext(_options);
        var stock = new FixedStock { Stock = StockOf((300, 10m), (310, 4m)) };
        Assert.False((await Invoices(db, stock).PickerAsync(Day, Day, InvoiceMethods.Avg)).Items.Single(i => i.PfaId == 310).Selectable);

        // فقط این فاکتور (کالا در snapshot هست ولی میانگین ندارد)
        var inv = await Invoices(db, stock).CreateAsync(Manual(InvoiceMethods.Avg,
            new CreateInvoiceLine { PfaId = 310, Qty = 2, UnitPrice = 2200m },
            new CreateInvoiceLine { PfaId = 300, Qty = 1, UnitPrice = 950m }), "anbar");
        var lines = inv.Lines.ToDictionary(l => l.PfaId);
        Assert.Equal((2200m, InvoicePriceSources.ManualLine), (lines[310].BaseUnitPrice, lines[310].PriceSource));
        Assert.Equal((950m, InvoicePriceSources.ManualLine), (lines[300].BaseUnitPrice, lines[300].PriceSource)); // جایگزین قیمت محاسبه‌شده
        Assert.Equal("F-302", lines[310].Code);

        foreach (var bad in new[] { 0m, 0.4m, 1_000_000_000_001m })
        {
            var ex = await Assert.ThrowsAsync<InvoiceException>(() => Invoices(db, stock).CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 310, Qty = 1, UnitPrice = bad }), "anbar"));
            Assert.Equal(400, ex.StatusCode);
        }

        // ذخیره برای کالا: انتخاب‌گر قابل انتخاب می‌شود
        await Prices(db).AddAsync(Add(310, 2400m, Day), "anbar");
        var item = (await Invoices(db, stock).PickerAsync(Day, Day, InvoiceMethods.Avg)).Items.Single(i => i.PfaId == 310);
        Assert.True(item.Selectable);
        Assert.Equal(2400m, item.Price);
        Assert.Equal(InvoicePriceSources.ManualItem, item.PriceSource);
    }

    // Issued invoice unchanged
    [Fact]
    public async Task IssuedInvoice_Unchanged_ByLaterManualPrice()
    {
        using var db = new AppDbContext(_options);
        var inv = await Invoices(db, new FixedStock()).CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 300, Qty = 1 }), "anbar");
        await Prices(db).AddAsync(Add(300, 5000m, Day.AddDays(-10)), "fin");
        db.ChangeTracker.Clear();
        var saved = await db.Invoices.Include(i => i.Lines).SingleAsync(i => i.Id == inv.Id);
        Assert.Equal(900m, saved.Lines.Single().BaseUnitPrice);
        Assert.Equal(900m, saved.Total);
    }

    // Precedence + markup
    [Fact]
    public void Precedence_LineOverride_ThenItemManual_ThenSnapshot()
    {
        var snap = new PriceSnapshotItem { PfaId = 1, AvgPrice = 100m, IncompleteAvg = true };
        var man = new ManualItemPrice { Id = 7, PfaId = 1, UnitPrice = 200m };
        Assert.Equal((300m, InvoicePriceSources.ManualLine, (int?)null, false), InvoiceService.ResolvePrice(snap, man, 300m, InvoiceMethods.Avg)!.Value);
        Assert.Equal((200m, InvoicePriceSources.ManualItem, (int?)7, false), InvoiceService.ResolvePrice(snap, man, null, InvoiceMethods.Avg)!.Value);
        Assert.Equal((100m, InvoicePriceSources.Snapshot, (int?)null, true), InvoiceService.ResolvePrice(snap, null, null, InvoiceMethods.Avg)!.Value);
        Assert.Null(InvoiceService.ResolvePrice(snap, null, null, InvoiceMethods.Last));
        Assert.Null(InvoiceService.ResolvePrice(null, null, null, InvoiceMethods.Avg));
    }

    [Fact]
    public async Task Markup_AppliesOnTopOfManualBase()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 2m, 4));
        using var db = new AppDbContext(_options);
        var prices = new Dictionary<int, Dictionary<int, decimal>> { [18] = new() { [340] = 1001m } };
        var markups = new Dictionary<int, TransferMarkup> { [18] = new() { All = 10m } };
        await Transfers(db).IssueAsync(InvoiceKinds.Goods, new[] { 18 }, InvoiceMethods.Avg, "fin", markups, prices);
        var line = (await db.Invoices.Include(i => i.Lines).SingleAsync()).Lines.Single();
        Assert.Equal(1001m, line.BaseUnitPrice);
        Assert.Equal(1101m, line.UnitPrice); // round(1001 × 1.1 = 1101.1)
        Assert.Equal(2202m, line.LineTotal);
    }

    // Snapshot older than the transfer: manual price dated between them still applies (transfer day decides)
    [Fact]
    public async Task OlderSnapshot_ManualPriceAfterSnapshotDay_AppliesByTransferDay()
    {
        // snapshot روز Day، حواله Day+2 (قیمت روز قبل‌تر با هشدار)، قیمت دستی از Day+1
        _erp.Transfer(20, "2026-10-04", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4));
        using var db = new AppDbContext(_options);
        var man = await Prices(db).AddAsync(Add(300, 1500m, Day.AddDays(1)), "fin");

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Pending, row.State);
        Assert.NotNull(row.PriceWarning);
        Assert.Equal(InvoicePriceSources.ManualItem, row.Lines.Single().PriceSource);
        Assert.Equal(3000m, row.Total);

        Assert.Single((await Transfers(db).IssueRangeAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, "anbar")).Issued);
        db.ChangeTracker.Clear();
        var inv = await db.Invoices.Include(i => i.Lines).SingleAsync();
        Assert.Equal(Day, inv.PriceDate);
        var line = inv.Lines.Single();
        Assert.Equal(1500m, line.BaseUnitPrice);
        Assert.Equal(InvoicePriceSources.ManualItem, line.PriceSource);
        Assert.Equal(man.Id, line.ManualPriceId);
    }

    // Manual price unit ≠ ERP base unit (item outside the snapshot)
    [Fact]
    public async Task NotInSnapshot_ManualUnitDiffersFromBaseUnit_BlockedNotPriceOnly()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 2m, 4));
        using var db = new AppDbContext(_options);
        await Prices(db).AddAsync(Add(340, 5000m, Day, "کباب بدون BOM", "کیلوگرم"), "fin"); // واحد پایه در ERP «پرس» است

        var row = Assert.Single((await List(db)).Rows);
        Assert.Equal(TransferStates.Blocked, row.State);
        Assert.False(row.PriceMissingOnly);
        Assert.False(row.Lines.Single().PriceMissing);
        Assert.Equal("واحد قیمت دستی (کیلوگرم) با واحد پایه‌ی کالا (پرس) یکی نیست", Assert.Single(row.Reasons));
        Assert.Empty((await Transfers(db).IssueRangeAsync(Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, "anbar")).Issued);
    }

    // Staff meal (SM-), BOM-less food unblocked by an item manual price
    [Fact]
    public async Task StaffMeal_BomLessFood_UnblockedByManualItemPrice_IssuedWithManualItem()
    {
        const int MealFacility = PricingSettings.DefaultStaffMealFacilityId;
        _erp.Transfer(60, "2026-10-02", Tajrish, "تجریش", MealFacility, 2, 7, (340, 2m, 4));
        using var db = new AppDbContext(_options);
        var before = Assert.Single((await Transfers(db).ListAsync(InvoiceKinds.StaffMeal, Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg)).Rows);
        Assert.Equal(TransferStates.Blocked, before.State);
        Assert.True(before.PriceMissingOnly);

        await Prices(db).AddAsync(Add(340, 6000m, Day, "کباب بدون BOM", "پرس"), "fin");
        var r = await Transfers(db).IssueRangeAsync(InvoiceKinds.StaffMeal, Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, "anbar");
        var issued = Assert.Single(r.Issued);
        Assert.StartsWith("SM-", issued.Number);
        db.ChangeTracker.Clear();
        var line = (await db.Invoices.Include(i => i.Lines).SingleAsync()).Lines.Single();
        Assert.Equal((6000m, InvoicePriceSources.ManualItem), (line.BaseUnitPrice, line.PriceSource));
        Assert.NotNull(line.ManualPriceId);
    }

    // Transfer Excel: issued manual line and pending manual-priced preview line carry the tag
    [Fact]
    public async Task TransferExcel_IssuedAndPendingManualLines_NoteHasManualTag()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 2m, 4))
            .Transfer(19, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (340, 1m, 4));
        using var db = new AppDbContext(_options);
        await Prices(db).AddAsync(Add(340, 5000m, Day, "کباب بدون BOM", "پرس"), "fin");
        Assert.Single((await Transfers(db).IssueAsync(InvoiceKinds.Goods, new[] { 18 }, InvoiceMethods.Avg, "anbar", null, null)).Issued);

        var export = await Transfers(db).ExportAsync(InvoiceKinds.Goods, Day.AddDays(-5), Day.AddDays(5), InvoiceMethods.Avg, null);
        Assert.Equal(new[] { TransferStates.Issued, TransferStates.Pending }, export.List.Rows.OrderBy(x => x.IssuanceId).Select(x => x.State));
        using var ms = new MemoryStream(TransferExcel.Build(export, false));
        using var wb = new XLWorkbook(ms);
        var notes = wb.Worksheet(TransferExcel.LinesSheet).Column(14).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Equal(2, notes.Count(n => n.Contains("قیمت دستی (کالا)")));
        Assert.Contains(notes, n => n.Contains("قیمت دستی (کالا)") && n.Contains("از سند"));
    }

    // Manual invoice: «فقط این فاکتور» for an ERP-only PFA (not in the price-day snapshot, no item manual price)
    [Fact]
    public async Task ManualInvoice_LineOverride_ErpOnlyPfa_MetaFromErpCatalog_MissingMeta400_ErpDown502()
    {
        _erp.Products.Add(new ErpProduct { Id = 35, Type = 3, Code = "F-350", Title = "بی‌واحد", UnitId = 4, UnitTitle = null });
        _erp.Pfas.Add(new ErpPfa { Id = 350, ProductId = 35, Title = "بی‌واحد", Code = "F-350", UnitId = 4, UnitFactor = 1, UnitTitle = null });
        using var db = new AppDbContext(_options);
        var stock = new FixedStock { Stock = StockOf((340, 5m), (350, 5m)) };
        InvoiceService Svc() => new(db, stock, _settings, new StubFactory(_erp)) { Today = () => IssueDate };

        var picker = await Svc().PickerAsync(Day, Day, InvoiceMethods.Avg);
        var kabob = picker.Items.Single(i => i.PfaId == 340);
        Assert.False(kabob.Selectable);
        Assert.True(kabob.LineAllowed);
        Assert.Equal("پرس", kabob.CatalogUnit);
        Assert.False(picker.Items.Single(i => i.PfaId == 350).LineAllowed);

        var inv = await Svc().CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 340, Qty = 2, UnitPrice = 4000m }), "anbar");
        var line = inv.Lines.Single();
        Assert.Equal((InvoicePriceSources.ManualLine, "F-340", "کباب بدون BOM", "پرس", ProductKinds.Final, 8000m),
            (line.PriceSource, line.Code, line.Title, line.Unit, line.Kind, line.LineTotal));
        Assert.Empty(db.ManualItemPrices); // فقط همین فاکتور

        var noMeta = await Assert.ThrowsAsync<InvoiceException>(() => Svc().CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 350, Qty = 1, UnitPrice = 100m }), "anbar"));
        Assert.Equal(400, noMeta.StatusCode);
        Assert.Contains("واحد/عنوان نامشخص", noMeta.Message);

        _erp.ProductsError = new ErpException("connection refused", 0, "");
        var down = await Assert.ThrowsAsync<InvoiceException>(() => Svc().CreateAsync(Manual(InvoiceMethods.Avg, new CreateInvoiceLine { PfaId = 340, Qty = 1, UnitPrice = 4000m }), "anbar"));
        Assert.Equal(502, down.StatusCode);
        Assert.Contains("ERP", down.Message);
        Assert.False((await Svc().PickerAsync(Day, Day, InvoiceMethods.Avg)).Items.Single(i => i.PfaId == 340).LineAllowed); // پیکر از کار نمی‌افتد
        db.ChangeTracker.Clear();
        Assert.Single(db.Invoices); // فقط فاکتور موفق
    }

    // Item picker for the manual-price page
    [Fact]
    public async Task Items_SnapshotPlusErpCatalog_InactiveExcluded_BaseUnit_ErpFailureKeepsSnapshot()
    {
        _erp.Products.Add(new ErpProduct { Id = 36, Type = 3, Code = "F-360", Title = "غیرفعال", UnitId = 4, UnitTitle = "پرس", IsActive = false });
        _erp.Pfas.Add(new ErpPfa { Id = 360, ProductId = 36, Title = "غیرفعال", Code = "F-360", UnitId = 4, UnitFactor = 1, UnitTitle = "پرس" });
        _erp.Products.Add(new ErpProduct { Id = 37, Type = 1, Code = "R-370", Title = "شکر", UnitId = 1, UnitTitle = "کیلوگرم" });
        _erp.Pfas.Add(new ErpPfa { Id = 370, ProductId = 37, Title = "شکر کیسه", Code = "R-370", UnitId = 5, UnitFactor = 10, UnitTitle = "کیسه" });
        using var db = new AppDbContext(_options);

        var r = await Prices(db).ItemsAsync();
        Assert.False(r.ErpUnavailable);
        var byPfa = r.Items.ToDictionary(i => i.PfaId);
        Assert.True(byPfa[300].InSnapshot);
        Assert.Equal("F-301", byPfa[300].Code);
        Assert.False(byPfa[340].InSnapshot);
        Assert.Equal((ProductKinds.Final, "پرس"), (byPfa[340].Kind, byPfa[340].Unit));
        Assert.Equal((ProductKinds.Raw, "کیلوگرم"), (byPfa[370].Kind, byPfa[370].Unit)); // واحد پایه‌ی کالا، نه واحد PFA
        Assert.False(byPfa.ContainsKey(360));

        _erp.ProductsError = new InvalidOperationException("catalog boom"); // خطای غیر ERP هم 500 نمی‌دهد
        var down = await Prices(db).ItemsAsync();
        Assert.True(down.ErpUnavailable);
        Assert.Equal(new[] { 300, 310 }, down.Items.Select(i => i.PfaId).OrderBy(x => x));
    }

    // Excel / print marker
    [Fact]
    public void Excel_ManualLinesMarked()
    {
        var v = new Invoice
        {
            Number = "050712-001", IssueDate = IssueDate, SendDate = Day, PriceDate = Day, BranchTitle = "شعبه تجریش", Total = 3000,
            Lines =
            {
                new InvoiceLine { RowNo = 1, Code = "F-301", Title = "چلو مرغ", Unit = "پرس", Qty = 1, UnitPrice = 1000, BaseUnitPrice = 1000, LineTotal = 1000, PriceSource = InvoicePriceSources.Snapshot },
                new InvoiceLine { RowNo = 2, Code = "F-340", Title = "کباب", Unit = "پرس", Qty = 1, UnitPrice = 2000, BaseUnitPrice = 2000, LineTotal = 2000, PriceSource = InvoicePriceSources.ManualItem }
            }
        };
        using (var ms = new MemoryStream(ExcelExportService.BuildInvoices(new[] { v }, "ریال")))
        using (var wb = new XLWorkbook(ms))
        {
            var lines = wb.Worksheet("اقلام");
            Assert.Equal("", lines.Cell(2, 16).GetString());
            Assert.Equal("قیمت دستی (کالا)", lines.Cell(3, 16).GetString());
            Assert.Equal("کباب — قیمت دستی (کالا)", wb.Worksheet("ریز فاکتورها").Cell(4, 3).GetString());
        }
        v.Lines[1].PriceSource = InvoicePriceSources.ManualLine;
        using (var ms = new MemoryStream(ExcelExportService.BuildInvoiceSheet(v, "ریال", "نگین")))
        using (var wb = new XLWorkbook(ms))
        {
            var text = string.Join("|", wb.Worksheet(1).CellsUsed().Select(c => c.GetString()));
            // اکسل فاکتور شعبه (همان چاپ A5): «قیمت دستی» مثل «ناقص» فقط داخل پنل مرکزی
            Assert.Contains("کباب", text);
            Assert.DoesNotContain("قیمت دستی", text);
            Assert.DoesNotContain("کباب —", text);
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>ردیف قیمت دستی بدون واحد (داده‌ی قدیمی/دستی) مستقیم در دیتابیس</summary>
    private static void LegacyRow(AppDbContext db, int pfa, decimal price, DateOnly from, string title)
    {
        db.ManualItemPrices.Add(new ManualItemPrice { PfaId = pfa, Code = "C-" + pfa, Title = title, Unit = "", UnitPrice = price, EffectiveFrom = from, IsActive = true, CreatedBy = "fin" });
        db.SaveChanges();
    }

    private CreateInvoiceRequest Manual(string method, params CreateInvoiceLine[] lines) => new()
    {
        BranchId = _branchId, SendDate = Day.ToString("yyyy-MM-dd"), PriceDate = Day.ToString("yyyy-MM-dd"), Method = method, Lines = lines.ToList()
    };

    private static CentralStock StockOf(params (int PfaId, decimal Qty)[] items) => new()
    {
        FacilityId = RefFacility,
        FacilityTitle = "انبار مرکزی",
        Items = items.ToDictionary(i => i.PfaId, i => new StockItem { PfaId = i.PfaId, Title = "#" + i.PfaId, ErpQty = i.Qty, Qty = i.Qty, ErpUnit = "واحد" })
    };

    private sealed class FixedStock : ICentralStockService
    {
        public CentralStock Stock { get; set; } = StockOf((300, 10m), (310, 4m));
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => Task.FromResult(Stock);
    }

    private sealed class NoStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => throw new InvalidOperationException("فاکتور حواله نباید موجودی بخواند");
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
