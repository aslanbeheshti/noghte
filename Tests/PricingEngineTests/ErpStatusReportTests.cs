using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-erp-status-report-phase1.md: «گزارش وضعیت ERP» فاز ۱ — یک تست به ازای هر ردیف جدول I/O،
/// به‌اضافه‌ی معیار پذیرش، خواننده‌ی ERP (فقط GET با فیلتر تاریخ)، نقش‌ها، اکسل و UI.
/// </summary>
public partial class ErpStatusReportTests : IDisposable
{
    /// <summary>۱۴۰۵/۰۸/۲۳</summary>
    private static readonly DateOnly Today = new(2026, 11, 14);
    /// <summary>آبان ۱۴۰۵: ۲۰۲۶-۱۰-۲۳ تا ۲۰۲۶-۱۱-۲۱</summary>
    private static readonly ErpStatusPeriod Aban = new(ErpStatusPeriodTypes.Month, new DateOnly(2026, 10, 23), new DateOnly(2026, 11, 21));
    /// <summary>مهر ۱۴۰۵: ۲۰۲۶-۰۹-۲۳ تا ۲۰۲۶-۱۰-۲۲</summary>
    private static readonly ErpStatusPeriod Mehr = new(ErpStatusPeriodTypes.Month, new DateOnly(2026, 9, 23), new DateOnly(2026, 10, 22));

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;

    public ErpStatusReportTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = Db();
        db.Database.EnsureCreated();
        db.Branches.Add(new Branch { Title = "شعبه تجریش", ErpFacilityId = 11, IsActive = true });
        db.Branches.Add(new Branch { Title = "شعبه جردن", ErpFacilityId = 12, IsActive = true });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    private static int _id;

    private static ErpDocHeader D(string date, int status, int purpose = 0, int facility = 1044, int? dest = null, int lines = 2,
        decimal? total = null, int? supplier = null, string? meal = null)
    {
        var id = Interlocked.Increment(ref _id);
        return new ErpDocHeader
        {
            Id = id, OccuredOn = date + "T10:00:00", Date = date + "T00:00:00", CreationDate = date + "T09:00:00", Status = status, Purpose = purpose,
            FacilityId = facility, DestinationFacilityId = dest, Total = total, Supplier = supplier, MealTitle = meal,
            Items = Enumerable.Range(0, lines).Select(_ => JsonDocument.Parse("{}").RootElement.Clone()).ToList()
        };
    }

    /// <summary>داده‌ی جعلی آبان: ۱۰ رسید (۸ تأییدشده)، ۵ حواله‌ی انتقال به ۲ شعبه، ۲ صورتحساب خرید.</summary>
    private static FakeErpReader Erp()
    {
        var erp = new FakeErpReader();
        erp.Facilities.AddRange(new[]
        {
            new ErpFacility { Id = 1044, Title = "انبار مرکزی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 45, Title = "انبار تولید غذای ایرانی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 11, Title = "انبار شعبه تجریش", BranchTitle = "شعبه تجریش" },
            new ErpFacility { Id = 12, Title = "انبار شعبه جردن", BranchTitle = "شعبه جردن" }
        });
        erp.Product(1, 1, "R1", "خام ۱", 1, "kg").Product(2, 2, "S1", "واسط ۱", 1, "kg").Product(3, 3, "F1", "نهایی ۱", 1, "kg").Product(4, 3, "F2", "نهایی ۲", 1, "kg");
        erp.BomInfos.Add(new ErpBomInfo { Id = 1, ProductFeatureApplicabilityId = 20, Type = 1 });
        erp.BomInfos.Add(new ErpBomInfo { Id = 2, ProductFeatureApplicabilityId = 30, Type = 2 });
        erp.Enums[ErpStatusReportComputer.EnumTxStatus] = new() { new() { Code = 1, Title = "موقت" }, new() { Code = 2, Title = "تایید شده" }, new() { Code = 3, Title = "رد شده" }, new() { Code = 4, Title = "ابطال شده" } };
        erp.Enums[ErpStatusReportComputer.EnumReceiptPurpose] = new() { new() { Code = 1, Title = "خرید" }, new() { Code = 4, Title = "انتقال" } };
        erp.Enums[ErpStatusReportComputer.EnumIssuancePurpose] = new() { new() { Code = 1, Title = "تولید" }, new() { Code = 7, Title = "انتقال" } };
        erp.Enums[ErpStatusReportComputer.EnumBomType] = new() { new() { Code = 1, Title = "خط تولید" }, new() { Code = 2, Title = "پکیج فروش" } };
        erp.Parties.AddRange(new[] { new ErpParty { Id = 1, Type = 1, TypeName = "حقوقی" }, new ErpParty { Id = 2, Type = 2, TypeName = "حقیقی" }, new ErpParty { Id = 3, Type = 1, TypeName = "حقوقی" } });
        erp.MasterLists[ErpMasterKind.Units] = new() { new() { Id = 1, Title = "کیلوگرم" }, new() { Id = 2, Title = "عدد" } };
        erp.AllInventory.AddRange(new[]
        {
            new ErpInventoryItem { Id = 1, FacilityId = 1044, PfaId = 10, ProductId = 1, OnHandQty = 5 },
            new ErpInventoryItem { Id = 2, FacilityId = 1044, PfaId = 20, ProductId = 2, OnHandQty = 0 },
            new ErpInventoryItem { Id = 3, FacilityId = 11, PfaId = 10, ProductId = 1, OnHandQty = -1 }
        });

        // ۱۰ رسید آبان در انبار مرکزی: ۶ خرید + ۴ انتقال؛ ۸ تأییدشده، ۱ موقت، ۱ رد شده
        for (var i = 0; i < 5; i++) erp.Doc(ErpDocKind.Receipts, D("2026-10-25", 2, 1));
        erp.Doc(ErpDocKind.Receipts, D("2026-10-26", 1, 1));
        for (var i = 0; i < 3; i++) erp.Doc(ErpDocKind.Receipts, D("2026-11-01", 2, 4));
        erp.Doc(ErpDocKind.Receipts, D("2026-11-02", 3, 4));
        erp.Doc(ErpDocKind.Receipts, D("2026-10-10", 2, 1)); // مهر: بیرون از آبان

        // ۵ حواله‌ی انتقال از مرکزی: ۳ به تجریش (۲ تأییدشده)، ۲ به جردن (هر دو تأییدشده) + ۱ حواله‌ی تولید
        erp.Doc(ErpDocKind.Issuances, D("2026-10-24", 2, 7, dest: 11)).Doc(ErpDocKind.Issuances, D("2026-10-25", 2, 7, dest: 11))
           .Doc(ErpDocKind.Issuances, D("2026-10-26", 1, 7, dest: 11))
           .Doc(ErpDocKind.Issuances, D("2026-10-27", 2, 7, dest: 12)).Doc(ErpDocKind.Issuances, D("2026-10-28", 2, 7, dest: 12))
           .Doc(ErpDocKind.Issuances, D("2026-10-28", 2, 1, facility: 45, lines: 3));

        erp.Doc(ErpDocKind.PurchaseInvoices, D("2026-10-25", 2, total: 1000m, supplier: 7))
           .Doc(ErpDocKind.PurchaseInvoices, D("2026-10-26", 2, total: 500m, supplier: 8));
        erp.Doc(ErpDocKind.Plans, D("2026-10-25", 3, meal: "ناهار")).Doc(ErpDocKind.Plans, D("2026-10-25", 3, meal: "شام"));
        erp.Doc(ErpDocKind.Productions, D("2026-10-25", 2, lines: 4));
        return erp;
    }

    private sealed class Settings : ISettingsService
    {
        private readonly PricingSettings? _s;
        public Settings(PricingSettings? s = null) => _s = s;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_s ?? new PricingSettings { ReferenceFacilityId = 1044 });
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = "http://erp", Username = "u", Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public Factory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => _reader;
    }

    private (ServiceProvider Sp, ErpStatusReportRunService Runs) Runs(FakeErpReader erp, PricingSettings? settings = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new AppDbContext(_options));
        services.AddSingleton<ISettingsService>(new Settings(settings));
        services.AddSingleton<IErpClientFactory>(new Factory(erp));
        var sp = services.BuildServiceProvider();
        return (sp, new ErpStatusReportRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<ErpStatusReportRunService>.Instance, () => Today));
    }

    private static async Task<ErpStatusJob> Finish(ErpStatusJob job)
    {
        for (var i = 0; i < 400 && job.Status == RunStatuses.Running; i++) await Task.Delay(25);
        Assert.NotEqual(RunStatuses.Running, job.Status);
        return job;
    }

    private ErpStatusReportController Controller(AppDbContext db, IErpStatusReportRunService runs, string role)
    {
        var c = new ErpStatusReportController(db, runs, new Settings()) { Today = () => Today };
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { Username = role.ToLowerInvariant(), Role = role };
        return c;
    }

    private static JsonElement Json(IActionResult r)
    {
        var v = Assert.IsAssignableFrom<ObjectResult>(r).Value;
        return JsonSerializer.SerializeToElement(v, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private async Task<JsonElement> ReportJson(IErpStatusReportRunService runs, ErpStatusPeriod p, string role = Roles.Admin)
    {
        using var db = Db();
        var r = await Controller(db, runs, role).Report(p.Type, ErpStatusReportComputer.Iso(p.From), ErpStatusReportComputer.Iso(p.To), default);
        Assert.IsType<OkObjectResult>(r);
        return Json(r);
    }

    // ------------------------------------------------------------------ معیار پذیرش + «Compute month»

    [Fact]
    public async Task ComputeAban_ReceiptsByPurpose_TransferMatrixTwoBranchCells_ReopenReadsSnapshotWithoutErp()
    {
        var erp = Erp();
        var (sp, runs) = Runs(erp);
        using var _ = sp;
        var job = await Finish(runs.Start(Aban, "admin"));
        Assert.Equal(RunStatuses.Succeeded, job.Status);
        Assert.True(job.Total > 0 && job.Done > 0);

        var callsAfterCompute = erp.StatusReportCalls;
        var json = await ReportJson(runs, Aban);
        Assert.Equal(callsAfterCompute, erp.StatusReportCalls); // باز کردن دوباره فقط از snapshot

        var p = json.GetProperty("payload");
        var rc = p.GetProperty("receipts");
        Assert.Equal(10, rc.GetProperty("total").GetInt32());
        Assert.Equal(8, rc.GetProperty("rows").EnumerateArray().Sum(r => r.GetProperty("byStatus").TryGetProperty("2", out var n) ? n.GetInt32() : 0));
        var purchase = rc.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("code").GetInt32() == 1);
        Assert.Equal("خرید", purchase.GetProperty("title").GetString());
        Assert.Equal(6, purchase.GetProperty("total").GetInt32());
        Assert.Equal(5, purchase.GetProperty("byStatus").GetProperty("2").GetInt32());
        var transfer = rc.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("code").GetInt32() == 4);
        Assert.Equal(4, transfer.GetProperty("total").GetInt32());
        Assert.Equal(3, transfer.GetProperty("byStatus").GetProperty("2").GetInt32());
        // ستون وضعیت‌ها از enum ERP؛ «تایید شده» اول
        Assert.Equal("تایید شده", p.GetProperty("statuses")[0].GetProperty("title").GetString());

        var cells = p.GetProperty("transferMatrix").EnumerateArray().ToList();
        Assert.Equal(2, cells.Count);
        Assert.Contains(cells, c => c.GetProperty("from").GetInt32() == 1044 && c.GetProperty("to").GetInt32() == 11 && c.GetProperty("total").GetInt32() == 3 && c.GetProperty("confirmed").GetInt32() == 2);
        Assert.Contains(cells, c => c.GetProperty("from").GetInt32() == 1044 && c.GetProperty("to").GetInt32() == 12 && c.GetProperty("total").GetInt32() == 2 && c.GetProperty("confirmed").GetInt32() == 2);
        Assert.Equal(4, p.GetProperty("transferDestinations").GetProperty("branches").GetInt32());

        var t = p.GetProperty("tiles");
        Assert.Equal(10, t.GetProperty("receipts").GetInt32());
        Assert.Equal(20, t.GetProperty("receiptLines").GetInt32());
        Assert.Equal(6, t.GetProperty("issuances").GetInt32());
        Assert.Equal(13, t.GetProperty("issuanceLines").GetInt32());
        Assert.Equal(5, t.GetProperty("transfers").GetInt32());
        Assert.Equal(4, t.GetProperty("transfersConfirmed").GetInt32());
        Assert.Equal(4, t.GetProperty("products").GetInt32());
        Assert.Equal(2, t.GetProperty("productsFinal").GetInt32());
        Assert.Equal(2, t.GetProperty("purchaseInvoices").GetInt32());
        Assert.Equal(4, t.GetProperty("purchaseInvoiceLines").GetInt32());
        Assert.Equal(2, t.GetProperty("plans").GetInt32());
        Assert.Equal(1, t.GetProperty("productions").GetInt32());
        Assert.Equal(4, t.GetProperty("productionLines").GetInt32());

        // بخش ۳: شعبه‌ها و انبارها (مرکزی، تولید، شعبه)
        Assert.Equal("شعبه مرکزی", p.GetProperty("branches")[0].GetProperty("title").GetString());
        Assert.Equal(2, p.GetProperty("branches")[0].GetProperty("facilities").GetArrayLength());
        var kinds = p.GetProperty("facilities").EnumerateArray().ToDictionary(f => f.GetProperty("id").GetInt32(), f => f.GetProperty("kind").GetString());
        Assert.Equal("central", kinds[1044]); Assert.Equal("production", kinds[45]); Assert.Equal("branch", kinds[11]);
        var central = p.GetProperty("warehouseFlows").EnumerateArray().Single(w => w.GetProperty("facilityId").GetInt32() == 1044);
        Assert.Equal(8, central.GetProperty("receiptsTotal").GetInt32());
        Assert.Equal(4, central.GetProperty("issuancesTotal").GetInt32());

        // بخش‌های ۸، ۹، ۱۲، ۱۳
        var master = p.GetProperty("masterData").EnumerateArray().ToDictionary(m => m.GetProperty("key").GetString()!, m => m);
        Assert.Equal(3, master["parties"].GetProperty("count").GetInt32());
        Assert.Contains(master["parties"].GetProperty("parts").EnumerateArray(), x => x.GetProperty("label").GetString() == "حقوقی" && x.GetProperty("count").GetInt32() == 2);
        Assert.Equal(3, master["inventory"].GetProperty("count").GetInt32());
        var bom = p.GetProperty("bom");
        Assert.Equal(2, bom.GetProperty("total").GetInt32());
        Assert.Contains(bom.GetProperty("byType").EnumerateArray(), x => x.GetProperty("label").GetString() == "خط تولید");
        var final = bom.GetProperty("coverage").EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "final");
        Assert.Equal(1, final.GetProperty("withBom").GetInt32()); Assert.Equal(2, final.GetProperty("total").GetInt32());
        var other = p.GetProperty("otherDocs").EnumerateArray().ToDictionary(m => m.GetProperty("key").GetString()!, m => m);
        Assert.Equal(1500m, other["purchaseInvoices"].GetProperty("confirmedAmount").GetDecimal());
        Assert.Equal(2, other["purchaseInvoices"].GetProperty("suppliers").GetInt32());
        Assert.Equal(2, other["plans"].GetProperty("extra").GetArrayLength());
        var stock = p.GetProperty("stock").EnumerateArray().ToDictionary(s => s.GetProperty("facilityId").GetInt32(), s => s);
        Assert.Equal(1, stock[1044].GetProperty("positiveItems").GetInt32());
        Assert.Equal(1, stock[11].GetProperty("negativeRows").GetInt32());

        using var db = Db();
        var row = Assert.Single(db.ErpStatusReports.ToList());
        Assert.Equal(ErpStatusReportStatuses.Done, row.Status);
        Assert.Equal("admin", row.ComputedBy);
    }

    // ------------------------------------------------------------------ «Open saved» (Viewer بدون مبالغ)

    [Fact]
    public async Task ViewerOpensSaved_SameReport_NoAmounts_ExcelWithoutAmountColumn()
    {
        var (sp, runs) = Runs(Erp());
        using var _ = sp;
        await Finish(runs.Start(Aban, "fin"));

        var admin = (await ReportJson(runs, Aban, Roles.Admin)).GetProperty("payload");
        var viewer = (await ReportJson(runs, Aban, Roles.Viewer)).GetProperty("payload");
        Assert.True(admin.GetProperty("hasAmounts").GetBoolean());
        Assert.False(viewer.GetProperty("hasAmounts").GetBoolean());
        Assert.All(viewer.GetProperty("otherDocs").EnumerateArray(), d => Assert.Equal(JsonValueKind.Null, d.GetProperty("confirmedAmount").ValueKind));
        Assert.Equal(admin.GetProperty("tiles").ToString(), viewer.GetProperty("tiles").ToString());
        Assert.DoesNotContain("1500", viewer.ToString());

        using var db = Db();
        var file = Assert.IsType<FileContentResult>(await Controller(db, runs, Roles.Viewer).Excel("month", "2026-10-23", "2026-11-21", default));
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        Assert.DoesNotContain(wb.Worksheet("سایر اسناد").CellsUsed(), c => c.GetString().Contains("مبلغ"));
        var adminFile = Assert.IsType<FileContentResult>(await Controller(db, runs, Roles.Admin).Excel("month", "2026-10-23", "2026-11-21", default));
        using var wb2 = new XLWorkbook(new MemoryStream(adminFile.FileContents));
        Assert.Contains(wb2.Worksheet("سایر اسناد").CellsUsed(), c => c.GetString().Contains("مبلغ"));
        Assert.Contains(wb2.Worksheet("رسیدها").CellsUsed(), c => c.GetString() == "خرید");
    }

    // ------------------------------------------------------------------ «Current month»

    [Fact]
    public async Task CurrentMonth_IsCurrentThroughToday_PastMonthIsNot()
    {
        var (sp, runs) = Runs(Erp());
        using var _ = sp;
        await Finish(runs.Start(Aban, "admin"));
        await Finish(runs.Start(Mehr, "admin"));
        var aban = (await ReportJson(runs, Aban)).GetProperty("payload");
        Assert.True(aban.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("2026-11-14", aban.GetProperty("dataThrough").GetString());
        Assert.Equal("2026-11-14", aban.GetProperty("asOf").GetString());
        var mehr = (await ReportJson(runs, Mehr)).GetProperty("payload");
        Assert.False(mehr.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("2026-10-22", mehr.GetProperty("dataThrough").GetString());
        // UI: برچسب «ناقص — ماه جاری تا …»
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("'ناقص — ' + (p.periodType === 'month' ? 'ماه جاری'", js);
    }

    // ------------------------------------------------------------------ «Recompute»

    [Fact]
    public async Task Recompute_OverwritesKeepsPreviousRun_DeltaStillComparesWithPreviousMonth()
    {
        var erp = Erp();
        var (sp, runs) = Runs(erp);
        using var _ = sp;
        await Finish(runs.Start(Mehr, "admin"));       // مهر: ۱ رسید
        await Finish(runs.Start(Aban, "admin"));
        erp.Doc(ErpDocKind.Receipts, D("2026-10-11", 2, 1));
        await Finish(runs.Start(Mehr, "fin"));         // محاسبه‌ی مجدد مهر: ۲ رسید

        using (var db = Db())
        {
            var row = db.ErpStatusReports.Single(r => r.PeriodFrom == Mehr.From);
            Assert.Equal(2, ErpStatusReportStore.Read(row.Payload)!.Tiles.Receipts);
            Assert.Equal(1, ErpStatusReportStore.Read(row.PreviousPayload)!.Tiles.Receipts);
            Assert.Equal("fin", row.ComputedBy);
            Assert.Equal(2, db.ErpStatusReports.Count());
        }
        var mehr = await ReportJson(runs, Mehr);
        Assert.Equal(1, mehr.GetProperty("previousRun").GetProperty("tiles").GetProperty("receipts").GetInt32());
        var aban = await ReportJson(runs, Aban);
        var cmp = aban.GetProperty("compare");
        Assert.Equal("2026-09-23", cmp.GetProperty("from").GetString());
        Assert.Equal(2, cmp.GetProperty("tiles").GetProperty("receipts").GetInt32()); // Δ با آخرین محاسبه‌ی مهر
        Assert.Equal(JsonValueKind.Null, aban.GetProperty("previousRun").ValueKind);
    }

    // ------------------------------------------------------------------ «Custom range»

    [Fact]
    public async Task CustomRange_SavedAsRange_CountsOnlyThoseDays()
    {
        var (sp, runs) = Runs(Erp());
        using var _ = sp;
        using var db = Db();
        var ctl = Controller(db, runs, Roles.Finance);
        var res = Assert.IsType<AcceptedResult>(ctl.Compute(new ErpStatusComputeRequest { Type = "range", From = "2026-09-22", To = "2026-11-01" }));
        var job = runs.Get(Json(res).GetProperty("id").GetGuid())!;
        Assert.Equal(RunStatuses.Succeeded, (await Finish(job)).Status);

        var row = Assert.Single(Db().ErpStatusReports.ToList());
        Assert.Equal(ErpStatusPeriodTypes.Range, row.PeriodType);
        Assert.Equal(new DateOnly(2026, 9, 22), row.PeriodFrom);
        Assert.Equal(new DateOnly(2026, 11, 1), row.PeriodTo);
        var p = (await ReportJson(runs, new ErpStatusPeriod("range", row.PeriodFrom, row.PeriodTo))).GetProperty("payload");
        Assert.Equal(10, p.GetProperty("tiles").GetProperty("receipts").GetInt32()); // ۹ آبانی تا ۱۰ آبان + ۱ مهری
        Assert.Equal("range", p.GetProperty("periodType").GetString());

        // ماهانه باید دقیقاً یک ماه شمسی باشد؛ بازه‌ی برعکس و آینده رد می‌شوند
        Assert.IsType<BadRequestObjectResult>(ctl.Compute(new ErpStatusComputeRequest { Type = "month", From = "2026-09-22", To = "2026-11-01" }));
        Assert.IsType<BadRequestObjectResult>(ctl.Compute(new ErpStatusComputeRequest { Type = "range", From = "2026-11-01", To = "2026-10-01" }));
        Assert.IsType<BadRequestObjectResult>(ctl.Compute(new ErpStatusComputeRequest { Type = "range", From = "2026-12-01", To = "2026-12-05" }));
        Assert.Equal((new DateOnly(2026, 10, 23), new DateOnly(2026, 11, 21)), ErpStatusReportStore.JalaliMonthOf(Today));
    }

    // ------------------------------------------------------------------ «Concurrent»

    [Fact]
    public async Task Concurrent_SamePeriodJoinsRunningJob()
    {
        var erp = Erp();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        erp.DocsGate = gate.Task;
        var (sp, runs) = Runs(erp);
        using var _ = sp;
        var a = runs.Start(Aban, "admin");
        var b = runs.Start(Aban, "fin");
        Assert.Same(a, b);
        Assert.Same(a, runs.Running(Aban));
        var c = runs.Start(Mehr, "fin");
        Assert.NotSame(a, c);
        var ex = Assert.Throws<PricingException>(() => runs.Start(new ErpStatusPeriod("range", Mehr.From, Aban.To), "fin"));
        Assert.Equal(ErpStatusReportRunService.BusyMessage, ex.Message);

        // صبر تا هر دو کار ردیف «در جریان» خود را نوشته باشند. آزمون یک اتصال SQLite حافظه‌ای مشترک دارد و نوشتن هم‌زمان دو کار
        // «database is locked» می‌دهد (مصنوعی؛ SQL Server واقعی این‌طور نیست)
        for (var i = 0; i < 300; i++)
        {
            try { using var w = Db(); if (w.ErpStatusReports.Count(r => r.Status == ErpStatusReportStatuses.Running) == 2) break; }
            catch (Microsoft.Data.Sqlite.SqliteException) { }
            await Task.Delay(10);
        }

        // در حین اجرا: گزارش هنوز نیست، کار در جریان برمی‌گردد
        using (var db = Db())
        {
            var nf = Assert.IsType<NotFoundObjectResult>(await Controller(db, runs, Roles.Admin).Report("month", "2026-10-23", "2026-11-21", default));
            Assert.Equal(a.Id, Json(nf).GetProperty("job").GetProperty("id").GetGuid());
        }
        gate.SetResult();
        await Finish(a); await Finish(c);
        // نتیجه‌ی موفق هر اجرا در تست‌های دیگر پوشش دارد؛ اینجا فقط پیوستن و پایان دو کار جدا (ذخیره‌ی هم‌زمان روی SQLite مشترک ممکن است قفل شود)
        Assert.NotNull(a.FinishedAt);
        Assert.NotNull(c.FinishedAt);
        Assert.Equal(2, Db().ErpStatusReports.Count());
    }

    // ------------------------------------------------------------------ «ERP down»

    [Fact]
    public async Task ErpDown_FailedWithPersianError_PreviousSnapshotStaysVisible()
    {
        var erp = Erp();
        var (sp, runs) = Runs(erp);
        using var _ = sp;
        await Finish(runs.Start(Mehr, "admin"));
        erp.StatusReportError = new ErpException("ERP در زمان مجاز پاسخ نداد.", 0, "");
        var job = await Finish(runs.Start(Mehr, "admin"));
        Assert.Equal(RunStatuses.Failed, job.Status);
        Assert.Contains("ERP در دسترس نیست", job.Message);

        var json = await ReportJson(runs, Mehr);
        Assert.Equal("failed", json.GetProperty("status").GetString());
        Assert.Contains("ERP در دسترس نیست", json.GetProperty("error").GetString());
        Assert.Equal(1, json.GetProperty("payload").GetProperty("tiles").GetProperty("receipts").GetInt32());

        // دوره‌ای که هرگز موفق نبوده: 404 با پیام خطا
        var never = await Finish(runs.Start(Aban, "admin"));
        Assert.Equal(RunStatuses.Failed, never.Status);
        using var db = Db();
        var nf = Json(Assert.IsType<NotFoundObjectResult>(await Controller(db, runs, Roles.Viewer).Report("month", "2026-10-23", "2026-11-21", default)));
        Assert.True(nf.GetProperty("notComputed").GetBoolean());
        Assert.Contains("ERP", nf.GetProperty("error").GetString());
        Assert.Null(db.ErpStatusReports.Single(r => r.PeriodFrom == Aban.From).Payload);
    }

    [Fact]
    public async Task NonFatalSectionError_IsWarning_RunSucceeds()
    {
        var erp = Erp();
        erp.DocErrors[ErpDocKind.PurchaseOrders] = new ErpException("یافت نشد", 404, "");
        var p = await ErpStatusReportComputer.ComputeAsync(erp, new ErpStatusComputeOptions { From = Aban.From, To = Aban.To, Today = Today, CentralFacilityId = 1044 });
        Assert.Contains(p.Warnings, w => w.Contains("سفارش‌های خرید"));
        Assert.Null(p.OtherDocs.Single(d => d.Key == "purchaseOrders").Count);
        Assert.Equal(10, p.Tiles.Receipts);
    }

    [Fact]
    public async Task InterruptedRun_RunningRowWithoutLiveJob_ShowsAsFailed()
    {
        var (sp, runs) = Runs(Erp());
        using var _ = sp;
        using (var db = Db()) await ErpStatusReportStore.MarkRunningAsync(db, Mehr, "admin");
        using var db2 = Db();
        var nf = Json(Assert.IsType<NotFoundObjectResult>(await Controller(db2, runs, Roles.Admin).Report("month", "2026-09-23", "2026-10-22", default)));
        Assert.Equal("failed", nf.GetProperty("status").GetString());
        Assert.Equal(ErpStatusReportController.InterruptedMessage, nf.GetProperty("error").GetString());
    }

    // ------------------------------------------------------------------ «Wrong role»

    [Theory]
    [InlineData(Roles.Viewer, 200, 403)]
    [InlineData(Roles.Finance, 200, 200)]
    [InlineData(Roles.Admin, 200, 200)]
    [InlineData(Roles.Warehouse, 403, 403)]
    public async Task Roles_ViewerViewsOnly_ComputeIs403(string role, int view, int compute)
    {
        foreach (var a in new[] { nameof(ErpStatusReportController.List), nameof(ErpStatusReportController.Report), nameof(ErpStatusReportController.Excel) })
            Assert.Equal(view, await PlatformMatrixTests.StatusFor(typeof(ErpStatusReportController), a, role));
        foreach (var a in new[] { nameof(ErpStatusReportController.Compute), nameof(ErpStatusReportController.Job) })
            Assert.Equal(compute, await PlatformMatrixTests.StatusFor(typeof(ErpStatusReportController), a, role));
    }

    // ------------------------------------------------------------------ «No data»

    [Fact]
    public async Task NoDocuments_ZeroTiles_EmptyTables()
    {
        var erp = Erp();
        var shahrivar = new ErpStatusPeriod("month", new DateOnly(2026, 8, 23), new DateOnly(2026, 9, 22));
        var p = await ErpStatusReportComputer.ComputeAsync(erp, new ErpStatusComputeOptions { From = shahrivar.From, To = shahrivar.To, Today = Today, CentralFacilityId = 1044 });
        Assert.Equal(0, p.Tiles.Receipts);
        Assert.Equal(0, p.Tiles.ReceiptLines);
        Assert.Equal(0, p.Tiles.Issuances);
        Assert.Equal(0, p.Tiles.Transfers);
        Assert.Equal(0, p.Tiles.PurchaseInvoices);
        Assert.Empty(p.Receipts!.Rows);
        Assert.Empty(p.Issuances!.Rows);
        Assert.Empty(p.TransferMatrix!);
        Assert.All(p.OtherDocs, d => Assert.Equal(0, d.Count));
        Assert.Empty(p.Warnings);
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("سندی نیست", js);
    }

    // ------------------------------------------------------------------ خواننده‌ی ERP: فقط GET، فیلتر تاریخ، فیلتر دوباره در اپ

    private sealed class StubClient : IErpClient
    {
        private readonly Func<string, string> _h;
        public List<string> Paths { get; } = new();
        public StubClient(Func<string, string> h) => _h = h;
        public Task<string> GetAsync(string path, CancellationToken ct = default)
        {
            Paths.Add(path);
            try { return Task.FromResult(_h(path)); } catch (Exception ex) { return Task.FromException<string>(ex); }
        }
    }

    [Fact]
    public async Task Reader_DateFiltersInPath_DedupesAndRefiltersByTehranDay()
    {
        var body = "{\"succeeded\":true,\"result\":{\"totalItems\":3,\"items\":[" +
                   "{\"id\":1,\"occuredOn\":\"2026-10-23T08:00:00\",\"status\":2,\"purpose\":1,\"items\":[{},{}]}," +
                   "{\"id\":1,\"occuredOn\":\"2026-10-23T08:00:00\",\"status\":2,\"purpose\":1}," +
                   "{\"id\":2,\"occuredOn\":\"2026-10-22T21:00:00Z\",\"status\":null,\"purpose\":null,\"supplier\":null}]}}";
        var client = new StubClient(_ => body);
        var reader = new ErpReader(client);
        var docs = await reader.GetDocumentsAsync(ErpDocKind.Receipts, Aban.From, Aban.To);
        // id ۲: ۲۱:۰۰ UTC روز ۲۲ = ۰۰:۳۰ تهران روز ۲۳ → داخل آبان
        Assert.Equal(new[] { 1, 2 }, docs.Select(d => d.Id).OrderBy(x => x));
        Assert.Equal(2, docs.Single(d => d.Id == 1).Items!.Count);
        // فیلتر ERP یک روز پهن‌تر از هر طرف (UTC در برابر تهران)، با مرتب‌سازی پایدار
        Assert.StartsWith("receipts?IncludeItems=true&OccuredOnFrom=2026-10-22T00:00:00&OccuredOnThru=2026-11-22T23:59:59&SortDirection=2&SortPropertyName=Id", client.Paths[0]);

        Assert.Equal("plans?IncludeItems=true&DateFrom=2026-10-22T00:00:00&DateThru=2026-11-22T23:59:59", ErpReader.DocPath(ErpDocKind.Plans, Aban.From, Aban.To));
        // مرتب‌سازی فقط روی مسیرهایی که ERP واقعی SortPropertyName=Id را می‌پذیرد (بقیه 4001 «خطایی رخ داده است»)
        var sorted = new[] { ErpDocKind.Receipts, ErpDocKind.Issuances, ErpDocKind.Adjustments, ErpDocKind.PurchaseInvoices, ErpDocKind.ReturnedPurchaseInvoices };
        foreach (var k in Enum.GetValues<ErpDocKind>())
        {
            if (sorted.Contains(k)) Assert.EndsWith("&SortDirection=2&SortPropertyName=Id", ErpReader.DocPath(k, Aban.From, Aban.To));
            else Assert.DoesNotContain("SortPropertyName", ErpReader.DocPath(k, Aban.From, Aban.To));
        }
        Assert.Equal("requirements", ErpReader.DocPath(ErpDocKind.Requirements, Aban.From, Aban.To));
        Assert.Equal("purchase-orders?DateFrom=2026-10-22T00:00:00&DateThru=2026-11-22T23:59:59", ErpReader.DocPath(ErpDocKind.PurchaseOrders, Aban.From, Aban.To));
        Assert.Equal("sales-items?OccuredOnFrom=2026-10-22T00:00:00&OccuredOnThru=2026-11-22T23:59:59", ErpReader.DocPath(ErpDocKind.SalesItems, Aban.From, Aban.To));
        Assert.Equal("productions?IncludeItems=true&OccuredOnFrom=2026-10-22T00:00:00&OccuredOnThru=2026-11-22T23:59:59", ErpReader.DocPath(ErpDocKind.Productions, Aban.From, Aban.To));
        Assert.StartsWith("purchase-invoices?DateFrom=", ErpReader.DocPath(ErpDocKind.PurchaseInvoices, Aban.From, Aban.To));
        Assert.StartsWith("issuances?IncludeItems=true&OccuredOnFrom=", ErpReader.DocPath(ErpDocKind.Issuances, Aban.From, Aban.To));
        Assert.DoesNotContain("FacilityId", ErpReader.DocPath(ErpDocKind.Issuances, Aban.From, Aban.To));
        Assert.StartsWith("sales-items?OccuredOnFrom=", ErpReader.DocPath(ErpDocKind.SalesItems, Aban.From, Aban.To));

        // enum: خطای غیرکلی = null؛ خطای کلی بالا می‌رود
        var e404 = new ErpReader(new StubClient(_ => throw new ErpException("nf", 404, "")));
        Assert.Null(await e404.GetEnumAsync("PLAN-STATUS-TYPE"));
        var e0 = new ErpReader(new StubClient(_ => throw new ErpException("down", 0, "")));
        await Assert.ThrowsAsync<ErpException>(() => e0.GetEnumAsync("PLAN-STATUS-TYPE"));
        await Assert.ThrowsAsync<ErpException>(() => e0.GetDocumentsAsync(ErpDocKind.Plans, Aban.From, Aban.To));
        var en = new ErpReader(new StubClient(p => p == "enums/INVENTORY-TRANSACTION-STATUS-TYPE"
            ? "{\"succeeded\":true,\"result\":[{\"code\":2,\"title\":\"تایید شده\",\"isActive\":true}]}" : throw new InvalidOperationException(p)));
        Assert.Equal("تایید شده", Assert.Single((await en.GetEnumAsync("INVENTORY-TRANSACTION-STATUS-TYPE"))!).Title);
    }

    // ------------------------------------------------------------------ مسیرها و UI

    [Fact]
    public void Ui_NavItemInReportsGroup_ViewAndScriptPresent()
    {
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "index.html"));
        Assert.Contains("<button data-v=\"erpstatus\" data-roles=\"Admin,Finance,Viewer\" hidden>", html);
        Assert.Contains("<section class=\"view\" id=\"v-erpstatus\">", html);
        Assert.Contains("<script src=\"js/erpstatus.js\"></script>", html);
        Assert.Contains("id=\"es-print\"", html);
        Assert.Contains("id=\"es-xls\"", html);
        var app = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "app.js"));
        Assert.Contains("window.ErpStatusView.open(", app);
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("'/api/erp-status-report'", js);
        Assert.Contains("p.hasAmounts", js);
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

}
