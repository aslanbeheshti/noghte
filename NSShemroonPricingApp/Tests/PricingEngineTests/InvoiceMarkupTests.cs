using System.Runtime.CompilerServices;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// پلن «٪ افزایش پنهان اقلام فاکتور شعبه»: گرد کردن، اولویت درصد قلم بر «اعمال به همه» و پیش‌فرض، پیش‌فرض در شبانه و «صدور همه»،
/// حذف درصد/بهای پایه برای نقش‌های غیر مدیر/مالی، اعتبارسنجی ۰ تا ۱۰۰۰ و نبودن درصد در چاپ A5. فقط SQLite درون‌حافظه.
/// </summary>
public sealed class InvoiceMarkupTests : IDisposable
{
    private const int RefFacility = 1;
    private const int Tajrish = 11;
    private static readonly DateOnly Day = new(2026, 10, 2);
    private static readonly DateOnly IssueDate = new(2026, 10, 4);

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly int _branchId;
    private readonly FakeErpReader _erp;
    private readonly PricingSettings _s = new() { ReferenceFacilityId = RefFacility, ReferenceFacilityTitle = "انبار مرکزی", DefaultMarkupPct = 5m };
    private readonly StubSettings _settings;

    public InvoiceMarkupTests()
    {
        _settings = new StubSettings(_s);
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

        _erp = new FakeErpReader();
        _erp.Product(30, 3, "F-301", "چلو مرغ", 4, "پرس")
            .Product(32, 1, "R-101", "برنج", 1, "کیلوگرم");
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
                Row(320, ProductKinds.Raw, "R-101", "برنج", "کیلوگرم", 333m, 350m)
            }
        }, new SnapshotMeta { CreatedBy = "fin" }).GetAwaiter().GetResult();
    }

    private static PricedRow Row(int pfa, string kind, string code, string title, string unit, decimal? last, decimal? avg) => new()
    {
        PfaId = pfa, ProductId = pfa / 10, Code = code, Title = title, Kind = kind, Unit = unit,
        LastPrice = last, AvgPrice = avg, Detail = new CostNode()
    };

    private TransferInvoiceService Service(AppDbContext db)
        => new(db, _settings, new StubFactory(_erp), new InvoiceService(db, new NoStock()) { Today = () => IssueDate });

    private async Task<List<InvoiceLine>> LinesOf(AppDbContext db, int invoiceId)
    {
        db.ChangeTracker.Clear();
        return (await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync(i => i.Id == invoiceId)).Lines.OrderBy(l => l.RowNo).ToList();
    }

    private static T WithUser<T>(T controller, string role) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = role.ToLowerInvariant(), Role = role };
        return controller;
    }

    // ---------------------------------------------------------------- rounding

    [Theory]
    [InlineData(900, 0, 900)]
    [InlineData(900, 10, 990)]
    [InlineData(333, 12.5, 375)]     // 374.625 → 375
    [InlineData(350, 7.5, 376)]      // 376.25 → 376
    [InlineData(900, 7.5, 968)]      // 967.5 → 968 (AwayFromZero، مثل قیمت‌های snapshot)
    [InlineData(1000, 1000, 11000)]
    public void Rounding_FinalUnitPrice_RoundedToRialAwayFromZero(decimal basePrice, decimal pct, decimal expected)
        => Assert.Equal(expected, InvoiceService.MarkupPriceOf(basePrice, pct));

    [Fact]
    public async Task Rounding_LineTotalIsRoundOfFinalUnitPriceTimesQty_TotalIsSumOfLines()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 3m, 4), (320, 1.5m, 1));
        using var db = new AppDbContext(_options);
        var markups = new Dictionary<int, TransferMarkup> { [18] = new() { All = 12.5m } };

        var issued = Assert.Single((await Service(db).IssueAsync(new[] { 18 }, InvoiceMethods.Avg, "admin", markups)).Issued);
        var lines = await LinesOf(db, issued.InvoiceId);

        Assert.Equal(new[] { 900m, 350m }, lines.Select(l => l.BaseUnitPrice));
        Assert.Equal(new[] { 12.5m, 12.5m }, lines.Select(l => l.MarkupPct));
        Assert.Equal(new[] { 1013m, 394m }, lines.Select(l => l.UnitPrice));      // 1012.5 → 1013، 393.75 → 394
        Assert.Equal(new[] { 3039m, 591m }, lines.Select(l => l.LineTotal));      // round(1013×3)، round(394×1.5)
        Assert.Equal(3039m + 591m, issued.Total);
    }

    // ---------------------------------------------------------------- precedence

    [Fact]
    public async Task Precedence_LinePctOverridesAll_AllOverridesDefault_MissingEntryUsesDefault()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4), (320, 1.5m, 1))
            .Transfer(19, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))
            .Transfer(20, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4), (320, 1m, 1));
        using var db = new AppDbContext(_options);
        var markups = new Dictionary<int, TransferMarkup>
        {
            [18] = new() { All = 10m, Lines = new() { [320] = 20m } },
            [20] = new() { Lines = new() { [320] = 0m } } // قلم ۳۰۰ بدون درصد و بدون «همه» → پیش‌فرض
        };

        var r = await Service(db).IssueAsync(new[] { 18, 19, 20 }, InvoiceMethods.Avg, "admin", markups);
        Assert.Equal(3, r.Issued.Count);
        var by = r.Issued.ToDictionary(i => i.IssuanceId);

        var l18 = await LinesOf(db, by[18].InvoiceId);
        Assert.Equal(new[] { 10m, 20m }, l18.Select(l => l.MarkupPct));
        Assert.Equal(new[] { 990m, 420m }, l18.Select(l => l.UnitPrice));
        Assert.Equal(1980m + 630m, by[18].Total);

        var l19 = Assert.Single(await LinesOf(db, by[19].InvoiceId));
        Assert.Equal(5m, l19.MarkupPct); // حواله‌ی بدون ورودی = پیش‌فرض تنظیمات
        Assert.Equal(945m, l19.UnitPrice);

        var l20 = await LinesOf(db, by[20].InvoiceId);
        Assert.Equal(new[] { 5m, 0m }, l20.Select(l => l.MarkupPct));
        Assert.Equal(new[] { 945m, 350m }, l20.Select(l => l.UnitPrice));
    }

    [Fact]
    public void Precedence_MarkupOf_Unit()
    {
        var m = new Dictionary<int, TransferMarkup> { [1] = new() { All = 3m, Lines = new() { [7] = 9m } }, [2] = new() };
        Assert.Equal(9m, TransferInvoiceService.MarkupOf(m, 1, 7, 5m));
        Assert.Equal(3m, TransferInvoiceService.MarkupOf(m, 1, 8, 5m));
        Assert.Equal(5m, TransferInvoiceService.MarkupOf(m, 2, 7, 5m));
        Assert.Equal(5m, TransferInvoiceService.MarkupOf(m, 3, 7, 5m));
        Assert.Equal(5m, TransferInvoiceService.MarkupOf(null, 1, 7, 5m));
    }

    [Fact]
    public async Task ListPreview_StillReturnsBasePrices()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4));
        using var db = new AppDbContext(_options);
        var row = Assert.Single((await Service(db).ListAsync(Day, Day, InvoiceMethods.Avg)).Rows);
        Assert.Equal(900m, Assert.Single(row.Lines).UnitPrice);
        Assert.Equal(1800m, row.Total);
    }

    // ---------------------------------------------------------------- default: issue-all and nightly

    [Fact]
    public async Task IssueAll_UsesDefaultPct()
    {
        _s.DefaultMarkupPct = 7.5m;
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4));
        using var db = new AppDbContext(_options);

        var issued = Assert.Single((await Service(db).IssueRangeAsync(Day, Day, InvoiceMethods.Avg, "admin")).Issued);
        var line = Assert.Single(await LinesOf(db, issued.InvoiceId));
        Assert.Equal(900m, line.BaseUnitPrice);
        Assert.Equal(7.5m, line.MarkupPct);
        Assert.Equal(968m, line.UnitPrice);
        Assert.Equal(1936m, line.LineTotal);
    }

    [Fact]
    public async Task Nightly_UsesDefaultPct()
    {
        var settings = new PricingSettings
        {
            ErpUsername = "erp", ErpPasswordEncrypted = "x", NightlyEnabled = true, NightlyTime = "00:00",
            ReferenceFacilityId = RefFacility, ReferenceFacilityTitle = "انبار مرکزی", TransferAutoIssue = true,
            TransferInvoiceMethod = InvoiceMethods.Avg, TransferAutoIssueFrom = Day, DefaultMarkupPct = 20m
        };
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4), (320, 2m, 1));
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        services.AddScoped<ISnapshotService, SnapshotService>();
        services.AddSingleton<ISettingsService>(new StubSettings(settings));
        services.AddSingleton<IErpClientFactory>(new StubFactory(_erp));
        services.AddScoped<ICentralStockService, NoStock>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<ITransferInvoiceService, TransferInvoiceService>();
        using var sp = services.BuildServiceProvider();
        var job = new NightlyPricingService(sp.GetRequiredService<IServiceScopeFactory>(), new NoRuns(), NullLogger<NightlyPricingService>.Instance);

        await job.TransferStepAsync(Day.AddDays(1), settings, CancellationToken.None);

        using var db = new AppDbContext(_options);
        var inv = await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync();
        Assert.Equal(TransferInvoiceService.SystemUser, inv.CreatedBy);
        var lines = inv.Lines.OrderBy(l => l.RowNo).ToList();
        Assert.All(lines, l => Assert.Equal(20m, l.MarkupPct));
        Assert.Equal(new[] { 1080m, 420m }, lines.Select(l => l.UnitPrice));
        Assert.Equal(1080m + 840m, inv.Total);
    }

    // ---------------------------------------------------------------- validation

    [Theory]
    [InlineData(-1)]
    [InlineData(1000.01)]
    [InlineData(5000)]
    public async Task Validation_TransferMarkupOutOfRange_400_NothingIssued(decimal bad)
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4))
            .Transfer(19, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);

        var lineBad = new Dictionary<int, TransferMarkup> { [18] = new() { All = 10m }, [19] = new() { Lines = new() { [300] = bad } } };
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => Service(db).IssueAsync(new[] { 18, 19 }, InvoiceMethods.Avg, "admin", lineBad));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(InvoiceService.MarkupRangeMessage, ex.Message);

        var allBad = new Dictionary<int, TransferMarkup> { [18] = new() { All = bad } };
        Assert.Equal(400, (await Assert.ThrowsAsync<InvoiceException>(() => Service(db).IssueAsync(new[] { 18 }, InvoiceMethods.Avg, "admin", allBad))).StatusCode);
        Assert.Empty(db.Invoices);
    }

    [Fact]
    public void Validation_BoundsInclusive()
    {
        Assert.True(InvoiceService.IsValidMarkup(0m));
        Assert.True(InvoiceService.IsValidMarkup(1000m));
        Assert.False(InvoiceService.IsValidMarkup(-0.001m));
        Assert.False(InvoiceService.IsValidMarkup(1000.001m));
    }

    [Fact]
    public async Task Validation_ManualLineMarkupOutOfRange_400()
    {
        using var db = new AppDbContext(_options);
        var svc = new InvoiceService(db, new EmptyStock()) { Today = () => IssueDate };
        var ex = await Assert.ThrowsAsync<InvoiceException>(() => svc.CreateAsync(Manual(new CreateInvoiceLine { PfaId = 300, Qty = 1, MarkupPct = 1001m }), "admin"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(InvoiceService.MarkupRangeMessage, ex.Message);
        Assert.Empty(db.Invoices);
    }

    [Fact]
    public async Task Validation_SettingsDefaultMarkup_RangeChecked_AndRoundTrips()
    {
        using var db = new AppDbContext(_options);
        var svc = new SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        SettingsUpdateRequest Req(decimal? pct) => new()
        {
            ErpBaseUrl = "https://erp.example/api", ErpUsername = "erp-user", ErpPassword = "test-only-pass",
            TypeRaw = "1", TypeSemi = "2", TypeFinal = "3", NightlyTime = "06:00", DefaultMarkupPct = pct
        };

        Assert.Equal(InvoiceService.MarkupRangeMessage, await svc.SaveAsync(Req(1001m), "admin"));
        Assert.Equal(InvoiceService.MarkupRangeMessage, await svc.SaveAsync(Req(-1m), "admin"));
        Assert.Null(await svc.SaveAsync(Req(12.5m), "admin"));
        Assert.Equal(12.5m, (await svc.GetAsync()).DefaultMarkupPct);
        Assert.Equal(12.5m, (await svc.GetForUiAsync()).DefaultMarkupPct);
        Assert.Null(await svc.SaveAsync(Req(null), "admin")); // null = مقدار قبلی
        Assert.Equal(12.5m, (await svc.GetAsync()).DefaultMarkupPct);
    }

    // ---------------------------------------------------------------- manual invoice

    private CreateInvoiceRequest Manual(params CreateInvoiceLine[] lines) => new()
    {
        BranchId = _branchId, SendDate = "2026-10-02", PriceDate = "2026-10-02", Method = InvoiceMethods.Last, Lines = lines.ToList()
    };

    [Fact]
    public async Task Manual_PerLineMarkupPct_StoredWithBase_FinalOnUnitPrice()
    {
        using var db = new AppDbContext(_options);
        var svc = new InvoiceService(db, new EmptyStock()) { Today = () => IssueDate };
        var inv = await svc.CreateAsync(Manual(new CreateInvoiceLine { PfaId = 300, Qty = 2, MarkupPct = 15m }, new CreateInvoiceLine { PfaId = 320, Qty = 1, MarkupPct = 0m }), "admin");

        var lines = await LinesOf(db, inv.Id);
        Assert.Equal(new[] { 1000m, 333m }, lines.Select(l => l.BaseUnitPrice));
        Assert.Equal(new[] { 15m, 0m }, lines.Select(l => l.MarkupPct));
        Assert.Equal(new[] { 1150m, 333m }, lines.Select(l => l.UnitPrice));
        Assert.Equal(2300m + 333m, inv.Total);
    }

    [Fact]
    public async Task Manual_Controller_NullPctUsesDefault_WarehouseCannotSetPct()
    {
        using var db = new AppDbContext(_options);
        var svc = new InvoiceService(db, new EmptyStock()) { Today = () => IssueDate };

        var admin = WithUser(new InvoicesController(svc, _settings, db), Roles.Admin);
        var okA = Assert.IsType<OkObjectResult>(await admin.Create(Manual(
            new CreateInvoiceLine { PfaId = 300, Qty = 1 }, new CreateInvoiceLine { PfaId = 320, Qty = 1, MarkupPct = 30m }), CancellationToken.None));
        var idA = JsonDocument.Parse(JsonSerializer.Serialize(okA.Value)).RootElement.GetProperty("Id").GetInt32();
        Assert.Equal(new[] { 5m, 30m }, (await LinesOf(db, idA)).Select(l => l.MarkupPct));

        var anbar = WithUser(new InvoicesController(svc, _settings, db), Roles.Warehouse);
        var okW = Assert.IsType<OkObjectResult>(await anbar.Create(Manual(new CreateInvoiceLine { PfaId = 300, Qty = 1, MarkupPct = 50m }), CancellationToken.None));
        var json = JsonSerializer.Serialize(okW.Value);
        Assert.DoesNotContain("BaseUnitPrice", json);
        Assert.DoesNotContain("MarkupPct", json);
        var idW = JsonDocument.Parse(json).RootElement.GetProperty("Id").GetInt32();
        var line = Assert.Single(await LinesOf(db, idW));
        Assert.Equal(5m, line.MarkupPct); // درصد انبار نادیده، پیش‌فرض اعمال شد
        Assert.Equal(1050m, line.UnitPrice);
    }

    // ---------------------------------------------------------------- role stripping

    private async Task<int> IssueOne(AppDbContext db, decimal pct = 10m)
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4));
        var markups = new Dictionary<int, TransferMarkup> { [18] = new() { All = pct } };
        return Assert.Single((await Service(db).IssueAsync(new[] { 18 }, InvoiceMethods.Avg, "admin", markups)).Issued).InvoiceId;
    }

    [Theory]
    [InlineData(Roles.Admin, true)]
    [InlineData(Roles.Finance, true)]
    [InlineData(Roles.Warehouse, false)]
    public async Task RoleStripping_InvoiceDetail_BaseAndPctOnlyForAdminFinance(string role, bool visible)
    {
        using var db = new AppDbContext(_options);
        var id = await IssueOne(db);
        var c = WithUser(new InvoicesController(new InvoiceService(db, new NoStock()), _settings, db), role);

        var ok = Assert.IsType<OkObjectResult>(await c.Get(id, CancellationToken.None));
        var line = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value)).RootElement.GetProperty("lines")[0];
        Assert.Equal(990m, line.GetProperty("UnitPrice").GetDecimal()); // بهای نهایی برای همه
        Assert.Equal(visible, line.TryGetProperty("BaseUnitPrice", out _));
        Assert.Equal(visible, line.TryGetProperty("MarkupPct", out _));
        if (visible)
        {
            Assert.Equal(900m, line.GetProperty("BaseUnitPrice").GetDecimal());
            Assert.Equal(10m, line.GetProperty("MarkupPct").GetDecimal());
        }
    }

    [Theory]
    [InlineData(Roles.Admin, true)]
    [InlineData(Roles.Finance, true)]
    [InlineData(Roles.Warehouse, false)]
    public async Task RoleStripping_Excel_BaseAndPctColumnsOnlyForAdminFinance(string role, bool visible)
    {
        using var db = new AppDbContext(_options);
        await IssueOne(db);
        var c = WithUser(new InvoicesController(new InvoiceService(db, new NoStock()), _settings, db), role);

        var file = Assert.IsType<FileContentResult>(await c.Excel(null, null, null, null, null, CancellationToken.None));
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        var ws = wb.Worksheet("اقلام");
        Assert.Equal(990, ws.Cell(2, 14).GetValue<decimal>()); // «بهای واحد» = نهایی
        Assert.Equal(1980, ws.Cell(2, 15).GetValue<decimal>());
        Assert.Equal("نوع فاکتور", ws.Cell(1, 20).GetString()); // ستون نوع پیش از ستون‌های داخلی ٪ افزایش
        if (visible)
        {
            Assert.StartsWith("بهای واحد پایه", ws.Cell(1, 21).GetString());
            Assert.Equal("٪ افزایش", ws.Cell(1, 22).GetString());
            Assert.Equal(900, ws.Cell(2, 21).GetValue<decimal>());
            Assert.Equal(10, ws.Cell(2, 22).GetValue<decimal>());
        }
        else
        {
            Assert.True(ws.Cell(1, 21).IsEmpty());
            Assert.True(ws.Cell(1, 22).IsEmpty());
        }
    }

    [Theory]
    [InlineData(Roles.Admin, true)]
    [InlineData(Roles.Finance, true)]
    [InlineData(Roles.Warehouse, false)]
    [InlineData(Roles.Viewer, false)]
    public async Task RoleStripping_PublicSettings_DefaultPctOnlyForAdminFinance(string role, bool visible)
    {
        var c = WithUser(new PublicSettingsController(_settings), role);
        var ok = Assert.IsType<OkObjectResult>(await c.Get(CancellationToken.None));
        var el = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value)).RootElement.GetProperty("defaultMarkupPct");
        if (visible) Assert.Equal(5m, el.GetDecimal());
        else Assert.Equal(JsonValueKind.Null, el.ValueKind);
    }

    [Fact]
    public async Task RoleStripping_TransfersIssue_WarehouseMarkupsIgnored_DefaultApplied()
    {
        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4));
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), Roles.Warehouse);
        var request = new IssueTransfersRequest
        {
            Ids = new() { 18 }, Method = InvoiceMethods.Avg,
            Markups = new() { [18] = new() { All = 40m } }
        };

        Assert.IsType<OkObjectResult>(await c.Issue(request, CancellationToken.None));
        var line = Assert.Single((await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync()).Lines);
        Assert.Equal(5m, line.MarkupPct);
        Assert.Equal(945m, line.UnitPrice);
    }

    [Fact]
    public async Task Api_IssueRequest_MarkupsJsonShape_Binds()
    {
        var json = "{\"ids\":[18],\"method\":\"avg\",\"markups\":{\"18\":{\"all\":10,\"lines\":{\"320\":20}}}}";
        var r = JsonSerializer.Deserialize<IssueTransfersRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(10m, r.Markups![18].All);
        Assert.Equal(20m, r.Markups[18].Lines![320]);

        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 1m, 4), (320, 1m, 1));
        using var db = new AppDbContext(_options);
        var c = WithUser(new TransfersController(Service(db)), Roles.Finance);
        Assert.IsType<OkObjectResult>(await c.Issue(r, CancellationToken.None));
        var lines = (await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync()).Lines.OrderBy(l => l.RowNo).ToList();
        Assert.Equal(new[] { 10m, 20m }, lines.Select(l => l.MarkupPct));

        var bad = WithUser(new TransfersController(Service(db)), Roles.Admin);
        var res = Assert.IsType<ObjectResult>(await bad.Issue(new IssueTransfersRequest
        {
            Ids = new() { 18 }, Method = "avg", Markups = new() { [18] = new() { All = 2000m } }
        }, CancellationToken.None));
        Assert.Equal(400, res.StatusCode);
        Assert.Contains("۰ تا ۱۰۰۰", JsonSerializer.Serialize(res.Value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public async Task Api_IssueRequest_PricesJsonShape_Binds()
    {
        // همان شکل JSON مرورگر (mpPayload در app.js): کلیدهای رشته‌ای حواله و PFA
        var json = "{\"ids\":[18],\"method\":\"avg\",\"prices\":{\"18\":{\"300\":7000}}}";
        var r = JsonSerializer.Deserialize<IssueTransfersRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(7000m, r.Prices![18][300]);

        _erp.Transfer(18, "2026-10-02", Tajrish, "تجریش", RefFacility, 2, 7, (300, 2m, 4));
        using var db = new AppDbContext(_options);

        // قیمت نامعتبر (۰٫۴ به ۰ گرد می‌شود) → 400 و هیچ فاکتوری
        var bad = WithUser(new TransfersController(Service(db)), Roles.Warehouse);
        var res = Assert.IsType<ObjectResult>(await bad.Issue(new IssueTransfersRequest
        {
            Ids = new() { 18 }, Method = "avg", Prices = new() { [18] = new() { [300] = 0.4m } }
        }, CancellationToken.None));
        Assert.Equal(400, res.StatusCode);
        Assert.Empty(db.Invoices);

        var c = WithUser(new TransfersController(Service(db)), Roles.Warehouse);
        Assert.IsType<OkObjectResult>(await c.Issue(r, CancellationToken.None));
        var line = Assert.Single((await db.Invoices.Include(i => i.Lines).AsNoTracking().SingleAsync()).Lines);
        Assert.Equal(InvoicePriceSources.ManualLine, line.PriceSource);
        Assert.Equal(7000m, line.BaseUnitPrice);
        Assert.Equal(5m, line.MarkupPct);      // انبار: درصد پیش‌فرض روی بهای دستی
        Assert.Equal(7350m, line.UnitPrice);
    }

    // ---------------------------------------------------------------- print / branch output

    [Fact]
    public void Print_A5Template_NeverRendersMarkupOrBasePrice()
    {
        var js = File.ReadAllText(Path.Combine(ProjectRoot(), "wwwroot", "pricing", "js", "app.js"));
        var start = js.IndexOf("function invoiceHtml(", StringComparison.Ordinal);
        var end = js.IndexOf("function printInvoice(", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var template = js[start..end];
        Assert.DoesNotContain("baseUnitPrice", template);
        Assert.DoesNotContain("markupPct", template);
        Assert.DoesNotContain("invoiceMarkupHtml", template);
        Assert.DoesNotContain("افزایش", template);

        // چاپ از همان قالب ساخته می‌شود؛ بخش داخلی درصد فقط در کشوی جزئیات، بیرون از invoiceHtml
        var print = js[end..js.IndexOf("async function fetchInvoice(", end, StringComparison.Ordinal)];
        Assert.Contains("invoiceHtml(v)", print);
        Assert.DoesNotContain("invoiceMarkupHtml", print);
    }

    [Fact]
    public async Task Print_BranchFacingDetail_DefaultHasNoMarkupFields()
    {
        using var db = new AppDbContext(_options);
        var id = await IssueOne(db, 25m);
        var inv = await new InvoiceService(db, new NoStock()).GetAsync(id);
        var json = JsonSerializer.Serialize(InvoicesController.Detail(inv!));
        Assert.DoesNotContain("BaseUnitPrice", json);
        Assert.DoesNotContain("MarkupPct", json);
        Assert.Contains("\"UnitPrice\":1125", json);
    }

    // ---------------------------------------------------------------- migration

    [Fact]
    public void Migration_BackfillsExistingRows_BaseEqualsUnitPrice_PctZero()
    {
        var m = new NSShemroonPricingApp.Migrations.InvoiceLineMarkup();
        var ops = m.UpOperations;
        Assert.Contains(ops.OfType<AddColumnOperation>(), o => o.Table == "InvoiceLines" && o.Name == "BaseUnitPrice");
        Assert.Contains(ops.OfType<AddColumnOperation>(), o => o.Table == "InvoiceLines" && o.Name == "MarkupPct" && Equals(o.DefaultValue, 0m));
        var sql = Assert.Single(ops.OfType<SqlOperation>()).Sql;
        Assert.Contains("SET [BaseUnitPrice] = [UnitPrice], [MarkupPct] = 0", sql);
    }

    // ---------------------------------------------------------------- stubs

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
