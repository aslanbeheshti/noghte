using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// «فی اولین انبارگردانی» (پلن plan-ns-shemroon-pricing-in-app-price-sources.md): کلید (انبار مبنا، PFA از روی کد)،
/// فقط فی؛ بدون دوره‌ی مالی. ایمپورت روی SQLite درون‌حافظه.
/// </summary>
public sealed class OpeningBalanceTests : IDisposable
{
    private const int Kg = 1, Raw = 1, Semi = 2, Final = 3, Facility = 1;

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _db;

    public OpeningBalanceTests()
    {
        _connection.Open();
        _db = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        using var db = new AppDbContext(_db);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>
    /// برنج (خام، PFA 10)، پیاز (خام، PFA 30)، نمک (کد 00104، PFA 40)، مرغ (خام، دو واریانت 50 و 51)،
    /// پلو (نیمه‌ساخته با BOM)، غذا (نهایی). همه در انبار ۱؛ اولین گردش برنج و نمک انبارگردانی است، پیاز با خرید شروع می‌شود.
    /// </summary>
    private static FakeErpReader Catalog()
    {
        var erp = new FakeErpReader()
            .Product(1, Raw, "R-101", "برنج", Kg, "کیلوگرم")
            .Product(3, Raw, "R-103", "پیاز", Kg, "کیلوگرم")
            .Product(4, Raw, "00104", "نمک", Kg, "کیلوگرم")
            .Product(5, Raw, "R-105", "مرغ", Kg, "کیلوگرم", 1, 51)
            .Product(20, Semi, "S-201", "پلو", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .Bom(200, Ing(1, 2m, Kg))
            .Bom(300, Ing(20, 1m, Kg));
        erp.Stock(1, 5m).Stock(3, 5m).Stock(4, 5m).Stock(20, 5m);
        foreach (var item in erp.Inventory!) item.Id = 20000 + item.PfaId!.Value;
        erp.Moves(10, Tx(1, "انبارگردانی", 18, "2026-09-22"), Tx(1, "خرید", 10, "2026-09-23"))
           .Moves(30, Tx(1, "خرید", 10, "2026-09-23"), Tx(1, "انبارگردانی", 2, "2026-09-24"))
           .Moves(40, Tx(1, "انبارگردانی", 1, "2026-09-22"))
           .Moves(200, Tx(1, "انبارگردانی", 1, "2026-09-22"));
        return erp;
    }

    private OpeningBalanceService Service(FakeErpReader erp, out AppDbContext db, string priceSource = PriceSources.App)
    {
        db = new AppDbContext(_db);
        var settings = new PricingSettings
        {
            ErpBaseUrl = "http://erp.test", ErpUsername = "u", ErpPasswordEncrypted = "e",
            ReferenceFacilityId = Facility, ReferenceFacilityTitle = "انبار مرکزی", PriceSource = priceSource
        };
        return new OpeningBalanceService(db, new Settings(settings), new Factory(erp));
    }

    private static MemoryStream Xlsx(params object?[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("s");
        for (var c = 0; c < 3; c++) ws.Cell(1, c + 1).Value = ExcelExportService.OpeningBalanceHeaders[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
            {
                var v = rows[r][c];
                var cell = ws.Cell(r + 2, c + 1);
                if (v is string s) cell.Value = s;
                else if (v is decimal d) cell.Value = d;
                else if (v is int i) cell.Value = i;
            }
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private async Task<OpeningBalanceImportResult> Import(FakeErpReader erp, MemoryStream file)
    {
        var svc = Service(erp, out var db);
        using (db) return await svc.ImportAsync(file, "fin");
    }

    private int StoredCount() { using var db = new AppDbContext(_db); return db.OpeningBalances.Count(); }

    [Fact]
    public async Task Import_KeysByFacilityAndPfa_FeeOnly_NoPeriod()
    {
        var result = await Import(Catalog(), Xlsx(
            new object?[] { "R-101", "برنج", "۱۰۰٬۰۰۰" },
            new object?[] { "R-103", "پیاز" },          // ردیف قالبِ پرنشده
            new object?[] { "00104", "نمک", 30_000 }));

        Assert.True(result.Ok, string.Join(" | ", result.Errors));
        Assert.Equal(2, result.Inserted);
        using var db = new AppDbContext(_db);
        var rice = db.OpeningBalances.Single(o => o.PfaId == 10);
        Assert.Equal((Facility, 1, "R-101", "برنج", 100_000m, "fin"), (rice.FacilityId, rice.ProductId, rice.ProductCode, rice.ProductTitle, rice.Fee, rice.ImportedBy));
    }

    [Fact]
    public async Task Import_UnknownCode_RejectsWholeFile_ErrorNamesRowAndCode()
    {
        var result = await Import(Catalog(), Xlsx(
            new object?[] { "R-101", "برنج", 100_000 },
            new object?[] { "X-999", "?", 1 }));

        var e = Assert.Single(result.Errors);
        Assert.Contains("ردیف 3", e);
        Assert.Contains("X-999", e);
        Assert.Equal(0, StoredCount());
    }

    [Fact]
    public async Task Import_NumericCodeLosingLeadingZeros_HintsTextFormat()
    {
        var result = await Import(Catalog(), Xlsx(new object?[] { 104, "نمک", 30_000 }));

        var e = Assert.Single(result.Errors);
        Assert.Contains("متن", e);
    }

    [Fact]
    public async Task Import_ProductWithSeveralVariants_AsksForVariantCode()
    {
        // کد PFAها با کد کالا فرق دارد: «R-105» فقط کد کالاست و کالا دو واریانت دارد
        var erp = Catalog();
        erp.Pfas.Single(p => p.Id == 50).Code = "R-105-50";
        var result = await Import(erp, Xlsx(new object?[] { "R-105", "مرغ", 1 }));
        Assert.Contains("چند واریانت", Assert.Single(result.Errors));

        // کد واریانت (PFA) مستقیم پیدا می‌شود
        var ok = await Import(erp, Xlsx(new object?[] { "R-105-51", "مرغ ۵۱", 1 }));
        Assert.True(ok.Ok, string.Join(" | ", ok.Errors));
        using var db = new AppDbContext(_db);
        Assert.Equal(51, db.OpeningBalances.Single().PfaId);
    }

    [Theory]
    [InlineData("-5", "منفی")]
    [InlineData("abc", "عدد معتبر نیست")]
    public async Task Import_InvalidFee_RejectsWholeFile(string fee, string reason)
    {
        var result = await Import(Catalog(), Xlsx(
            new object?[] { "R-101", "برنج", 10 },
            new object?[] { "00104", "نمک", decimal.TryParse(fee, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : fee }));

        var e = Assert.Single(result.Errors);
        Assert.Contains("ردیف 3", e);
        Assert.Contains("«فی انبارگردانی (ریال)»", e);
        Assert.Contains(reason, e);
        Assert.Equal(0, StoredCount());
    }

    [Fact]
    public async Task Import_DuplicateCode_RejectsWholeFile()
    {
        var result = await Import(Catalog(), Xlsx(
            new object?[] { "R-101", "برنج", 10 },
            new object?[] { "R-101", "برنج", 20 }));

        var e = Assert.Single(result.Errors);
        Assert.Contains("ردیف 2", e);
        Assert.Contains("ردیف 3", e);
    }

    [Fact]
    public async Task ReImport_UpsertsByPfa()
    {
        Assert.True((await Import(Catalog(), Xlsx(new object?[] { "R-101", "برنج", 100_000 }))).Ok);
        var second = await Import(Catalog(), Xlsx(new object?[] { "R-101", "برنج", 90_000 }));

        Assert.Equal((0, 1), (second.Inserted, second.Updated));
        using var db = new AppDbContext(_db);
        Assert.Equal(90_000m, Assert.Single(db.OpeningBalances.ToList()).Fee);
    }

    [Fact]
    public async Task Delete_RemovesRow_StoreNoLongerReturnsFee()
    {
        Assert.True((await Import(Catalog(), Xlsx(new object?[] { "R-101", "برنج", 100_000 }))).Ok);
        int id;
        using (var db = new AppDbContext(_db)) id = db.OpeningBalances.Single().Id;

        using (var db = new AppDbContext(_db))
            Assert.Equal(100_000m, (await new OpeningBalanceStore(db).LoadFeesAsync(Facility))[10]);

        var svc = Service(Catalog(), out var db2);
        using (db2) Assert.True(await svc.DeleteAsync(id));

        using var db3 = new AppDbContext(_db);
        Assert.Empty(await new OpeningBalanceStore(db3).LoadFeesAsync(Facility));
    }

    // Template: raw PFAs whose first transaction is a stocktake and which have no imported fee
    [Fact]
    public async Task Template_ListsRawPfasStartingWithStocktake_WithoutImportedFee()
    {
        var erp = Catalog();
        Assert.True((await Import(erp, Xlsx(new object?[] { "00104", "نمک", 30_000 }))).Ok);

        var svc = Service(erp, out var db);
        byte[] bytes;
        using (db) (bytes, _) = await svc.TemplateAsync();

        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheets.First();
        Assert.True(ws.RightToLeft);
        Assert.Equal(ExcelExportService.OpeningBalanceHeaders, Enumerable.Range(1, 3).Select(c => ws.Cell(1, c).GetString()));
        var codes = Enumerable.Range(2, ws.LastRowUsed()!.RowNumber() - 1).Select(r => ws.Cell(r, 1).GetString()).ToList();
        // برنج: اول انبارگردانی ✓ | پیاز: اول خرید ✗ | نمک: فی ایمپورت‌شده دارد → با همان فی
        // پلو: BOM دارد و در انبار مبنا قلم دارد ✓ (تصمیم ۲۰۲۶-۱۰-۰۷: موجودی ابتدای نیمه‌ساخته از فی انبارگردانی)
        Assert.Equal(new[] { "00104", "R-101", "S-201" }, codes);
        Assert.Equal(30_000, ws.Cell(2, 3).GetDouble());
        Assert.True(ws.Cell(3, 3).IsEmpty());

        // پر و بارگذاری (همان فایل، با ردیف پیش‌پرشده) → فهرست «استفاده می‌شود»
        ws.Cell(3, 3).Value = 100_000;
        var filled = new MemoryStream();
        wb.SaveAs(filled);
        filled.Position = 0;
        Assert.True((await Import(erp, filled)).Ok);

        var list = Service(erp, out var db2);
        using (db2)
        {
            var dto = await list.ListAsync();
            Assert.True(dto.ErpChecked);
            Assert.Equal(2, dto.Rows.Count);
            Assert.All(dto.Rows, r => Assert.Equal("استفاده می‌شود", r.StatusLabel));
        }
    }

    [Fact]
    public async Task List_BomPfa_FeeUsed_ErpSourceShowsErp()
    {
        var erp = Catalog();
        Assert.True((await Import(erp, Xlsx(new object?[] { "S-201", "پلو", 10 }))).Ok);

        // تصمیم ۲۰۲۶-۱۰-۰۷: فی انبارگردانی PFA دارای BOM دیگر «بی‌اثر» نیست (اولین انبارگردانی پیمایش خود کالا)
        var svc = Service(erp, out var db);
        using (db) Assert.Equal(OpeningBalanceStatuses.Used, Assert.Single((await svc.ListAsync()).Rows).Status);

        var erpMode = Service(erp, out var db2, PriceSources.Erp);
        using (db2)
        {
            var dto = await erpMode.ListAsync();
            Assert.Equal(OpeningBalanceStatuses.ErpSource, Assert.Single(dto.Rows).Status);
            Assert.Contains("ERP", dto.Message);
        }
    }

    // A sibling non-BOM PFA of a product that has a BOM PFA is priced by the BOM: NoEffectBom, not in the template
    [Fact]
    public async Task SiblingPfaOfBomProduct_NoEffectBom_AbsentFromTemplate()
    {
        var erp = Catalog();
        erp.Pfas.Add(new ErpPfa { Id = 201, ProductId = 20, Title = "پلو ۲", Code = "S-201-B", UnitId = Kg, UnitFactor = 1, UnitTitle = "کیلوگرم" });
        erp.Inventory!.Add(new ErpInventoryItem { Id = 20201, FacilityId = Facility, PfaId = 201, ProductId = 20, IsActive = true });
        erp.Moves(201, Tx(1, "انبارگردانی", 3, "2026-09-22"));

        var svc = Service(erp, out var db);
        byte[] bytes;
        using (db) (bytes, _) = await svc.TemplateAsync();
        using (var wb = new XLWorkbook(new MemoryStream(bytes)))
        {
            var ws = wb.Worksheets.First();
            var codes = Enumerable.Range(2, ws.LastRowUsed()!.RowNumber() - 1).Select(r => ws.Cell(r, 1).GetString()).ToList();
            Assert.DoesNotContain("S-201-B", codes);
        }

        Assert.True((await Import(erp, Xlsx(new object?[] { "S-201-B", "پلو ۲", 10 }))).Ok);
        var list = Service(erp, out var db2);
        using (db2) Assert.Equal(OpeningBalanceStatuses.NoEffectBom, Assert.Single((await list.ListAsync()).Rows).Status);
    }

    [Fact]
    public async Task CodeMatching_PfaCodes_IgnoreCaseArabicLettersAndInvisibleMarks()
    {
        var erp = Catalog().Product(6, Raw, "کد-ی6", "زعفران", Kg, "گرم");

        var result = await Import(erp, Xlsx(
            new object?[] { "r‎-101‏", "برنج", 100_000 },
            new object?[] { "‫كد‌-ي۶", "زعفران", 1 }));

        Assert.True(result.Ok, string.Join(" | ", result.Errors));
        Assert.Equal(2, result.Inserted);
        using var db = new AppDbContext(_db);
        Assert.Equal(new[] { 10, 60 }, db.OpeningBalances.Select(o => o.PfaId).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task List_ErpErrorWhileChecking_ShowsUncheckedWithMessage()
    {
        var erp = Catalog();
        Assert.True((await Import(erp, Xlsx(new object?[] { "R-101", "برنج", 100_000 }))).Ok);
        erp.BomsError = new ErpException("down", 503, "");

        var svc = Service(erp, out var db);
        using (db)
        {
            var dto = await svc.ListAsync();
            Assert.False(dto.ErpChecked);
            Assert.Equal(OpeningBalanceStatuses.Unchecked, Assert.Single(dto.Rows).Status);
            Assert.StartsWith("ERP بررسی نشد", dto.Message);
        }
    }

    [Theory]
    [InlineData(Roles.Viewer, 403)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Admin, 200)]
    public async Task RoleFilter_OnlyAdminAndFinance(string role, int expected)
    {
        foreach (var name in new[] { "List", "Template", "Import", "Delete" })
        {
            Assert.Equal(expected, await PlatformMatrixTests.StatusFor(typeof(OpeningBalancesController), name, role));
        }
    }

    [Fact]
    public void FirstIsStocktake_OrdersByOccuredOnThenCreationDate()
    {
        // ERP جدیدترین را اول می‌دهد
        Assert.True(OpeningBalanceService.FirstIsStocktake(new[]
        {
            Tx(-1, "انتقال", 2, "2026-09-25"),
            Tx(1, "خرید", 10, "2026-09-23"),
            Tx(1, "انبارگردانی", 18, "2026-09-22")
        }));
        Assert.False(OpeningBalanceService.FirstIsStocktake(new[] { Tx(1, "انبارگردانی", 1, "2026-09-24"), Tx(1, "خرید", 1, "2026-09-23") }));
        Assert.False(OpeningBalanceService.FirstIsStocktake(Array.Empty<ErpInventoryTransaction>()));
    }

    // ------------------------------------------------------------------ fakes

    internal sealed class Factory : IErpClientFactory
    {
        private readonly IErpReader _reader;
        public Factory(IErpReader reader) => _reader = reader;
        public IErpClient Create(ErpConnection connection) => throw new NotSupportedException();
        public IErpReader CreateReader(ErpConnection connection) => _reader;
    }

    internal sealed class Settings : ISettingsService
    {
        private readonly PricingSettings _s;
        public Settings(PricingSettings s) => _s = s;
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_s);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => new() { BaseUrl = settings.ErpBaseUrl, Username = settings.ErpUsername, Password = "p" };
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }
}
