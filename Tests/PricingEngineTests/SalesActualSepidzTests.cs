using System.Text.Json;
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
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «محاسبات فروش ← فروش واقعی ← دریافت از سپیدز» (پلن plan-ns-shemroon-branch-sales-actual-sepidz): همه‌ی ردیف‌های جدول ورودی/خروجی
/// (عادی، جمع، بدون نگاشت، نادیده، جایگزینی، خالی، بدون شعبه‌ی سپیدز، قطعی سپیدز، فی، پایین‌دست، اکسل جایگزین) + پل سپیدز و UI.
/// سپیدز و ERP جعلی؛ هیچ تماس واقعی و هیچ نوشتن ERP.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class SalesActualSepidzTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 22);
    private static readonly DateOnly D = new(2026, 11, 21);
    private const int Fid = 11;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public SalesActualSepidzTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static CurrentUserInfo Clerk() => new()
    {
        UserId = 7, Username = "clerk", FacilityId = Fid, Role = BranchRoles.Branch, ErpUsername = "erp-11", ErpPasswordDecrypted = "p"
    };

    private static CurrentUserInfo Admin() => new()
    {
        UserId = 1, Username = "boss", FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true
    };

    // ------------------------------------------------------------------ جعلی‌ها

    /// <summary>ERP جعلی: فقط GET؛ هر POST/PUT خطای تست است.</summary>
    private sealed class FakeErp : IErpClient
    {
        public readonly List<string> Gets = new();
        public int Writes;
        public Task<string> GetAsync(string path)
        {
            Gets.Add(path);
            // fallback متادیتا برای PFA نبودِ در inventory-items
            if (path.StartsWith("product-feature-applicabilities/", StringComparison.Ordinal))
                return Task.FromResult(JsonSerializer.Serialize(new { succeeded = true, result = new { unitId = 3, unitTitle = "عدد", productId = 77, productTitle = "محصول fallback" } }));
            throw new InvalidOperationException("unexpected GET: " + path);
        }
        public Task<string> PostAsync(string path, object body) { Writes++; throw new InvalidOperationException("ERP write: " + path); }
        public Task<string> PostAsync(string path) { Writes++; throw new InvalidOperationException("ERP write: " + path); }
        public Task<string> PutAsync(string path, object body) { Writes++; throw new InvalidOperationException("ERP write: " + path); }
        public Task<string> PutAsync(string path) { Writes++; throw new InvalidOperationException("ERP write: " + path); }
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _c;
        public readonly List<string> Usernames = new();
        public Factory(IErpClient c) { _c = c; }
        public IErpClient CreateForBranch(string username, string password) { Usernames.Add(username); return _c; }
    }

    private sealed class Resolver : IFacilityErpCredentialResolver
    {
        public readonly List<int> Asked = new();
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId)
        {
            Asked.Add(facilityId);
            return Task.FromResult<CurrentUserInfo?>(new CurrentUserInfo { UserId = 99, FacilityId = facilityId, ErpUsername = "branch-erp-" + facilityId, ErpPasswordDecrypted = "p" });
        }
    }

    private sealed class FakeMetadata : IItemMetadataLookupService
    {
        public Dictionary<int, ItemMetadataDto> Items = new()
        {
            [500] = new ItemMetadataDto { ItemId = 500, UnitId = 9, UnitTitle = "پرس", CategoryId = 4, CategoryTitle = "غذای اصلی", ProductId = 50, ProductTitle = "پاستا" },
            [501] = new ItemMetadataDto { ItemId = 501, UnitId = 9, UnitTitle = "پرس", CategoryId = 5, CategoryTitle = "سالاد", ProductId = 51, ProductTitle = "سالاد" }
        };
        public bool Fail;
        public int Calls;
        public Task<Dictionary<int, ItemMetadataDto>> GetForFacilityAsync(IErpClient erpClient, int facilityId)
        {
            Calls++;
            if (Fail) throw new HttpRequestException("ERP down");
            return Task.FromResult(new Dictionary<int, ItemMetadataDto>(Items));
        }
    }

    private sealed class FakeSource : IConsumptionVarianceSource
    {
        public BranchDaySales Sales = new() { FacilityId = Fid, Date = D, SepidzBranchIds = { 2 }, FetchedAt = new DateTime(2026, 11, 22, 6, 30, 0, DateTimeKind.Utc) };
        public List<int> Branches = new() { 2 };
        public Exception? FetchError;
        public List<DateOnly> FailedDays = new();
        public List<string> Warnings = new();
        /// <summary>کار هم‌زمان بین پیش‌بررسی و تراکنش (مثلاً آپلود اکسل یا بستن روز در همان لحظه)</summary>
        public Action? OnFetch;
        public readonly List<(int, DateOnly, string)> Fetched = new();

        public Task<List<int>> SepidzBranchesOfFacilityAsync(int facilityId, CancellationToken ct = default) => Task.FromResult(Branches);
        public Task<SepidzFetchResult> FetchDayAsync(int facilityId, DateOnly day, string by, CancellationToken ct = default)
        {
            Fetched.Add((facilityId, day, by));
            if (FetchError != null) throw FetchError;
            OnFetch?.Invoke();
            return Task.FromResult(new SepidzFetchResult { From = day, To = day, Days = 1, FailedDays = FailedDays, Warnings = Warnings });
        }
        public Task<BranchDaySales> GetDaySalesAsync(int facilityId, DateOnly day, CancellationToken ct = default) => Task.FromResult(Sales);
        public Task<Dictionary<int, decimal>> LatestHifoPricesAsync(DateOnly asOf, IReadOnlyCollection<int> pfaIds, CancellationToken ct = default)
            => Task.FromResult(new Dictionary<int, decimal>());

        public FakeSource Line(long number, string title, decimal qty, decimal gross, string state, int? pfa = null, string pfaTitle = "")
        {
            Sales.HasItemSales = true;
            Sales.ItemSalesQuantity += qty;
            Sales.ItemLines.Add(new BranchDayItemLine
            {
                ItemNumber = number, ItemTitle = title, Quantity = qty, GrossTotal = gross, MapState = state,
                PfaId = state == BranchDaySaleMapStates.Confirmed ? pfa : null, PfaTitle = pfaTitle
            });
            return this;
        }
    }

    private sealed class Ctx
    {
        public FakeErp Erp = new();
        public FakeSource Source = new();
        public FakeMetadata Metadata = new();
        public Resolver Resolver = new();
        public Factory Factory = null!;
    }

    private static SalesActualSepidzService Svc(BranchDbContext db, Ctx c)
    {
        c.Factory = new Factory(c.Erp);
        return new SalesActualSepidzService(db, c.Factory, c.Resolver, c.Metadata, c.Source, null, () => Today);
    }

    /// <summary>confirm=true: کاربر همان تعداد ردیف فعلی روز را در دیالوگ دید و تأیید کرد (confirmedCount).</summary>
    private SalesActualSepidzRequest Req(bool confirm = false, int fid = Fid, int? count = null)
        => new() { FacilityId = fid, Date = D, ConfirmReplace = confirm, ConfirmedCount = confirm ? (count ?? Rows(fid).Count) : null };

    private void SeedExcelRows(int count)
    {
        using var db = NewDb();
        for (var i = 0; i < count; i++)
            db.SalesActualEntries.Add(new SalesActualEntry { FacilityId = Fid, ItemId = 9000 + i, ItemName = "اکسل " + i, SaleDate = D, QtySold = 1, Price = 10 });
        // روز دیگر و شعبه‌ی دیگر نباید دست بخورند
        db.SalesActualEntries.Add(new SalesActualEntry { FacilityId = Fid, ItemId = 500, ItemName = "دیروز", SaleDate = D.AddDays(-1), QtySold = 3, Price = 1 });
        db.SalesActualEntries.Add(new SalesActualEntry { FacilityId = 44, ItemId = 500, ItemName = "نیاوران", SaleDate = D, QtySold = 8, Price = 1 });
        db.SaveChanges();
    }

    private List<SalesActualEntry> Rows(int fid = Fid, DateOnly? date = null)
    {
        using var db = NewDb();
        var d = date ?? D;
        return db.SalesActualEntries.AsNoTracking().Where(e => e.FacilityId == fid && e.SaleDate == d).OrderBy(e => e.ItemId).ToList();
    }

    private static async Task<BranchOrderException> Refused(Func<Task> act) => await Assert.ThrowsAsync<BranchOrderException>(act);

    // ------------------------------------------------------------------ عادی، جمع، فی

    [Fact]
    public async Task Normal_OneRowPerPfa_WithMetadata_AndNoErpWrite()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا آلفردو", 4, 1_000_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9002, "سالاد سزار", 2, 300_000m, BranchDaySaleMapStates.Confirmed, 501, "سالاد");
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req());

        Assert.True(r.Success);
        Assert.Equal(2, r.SavedCount);
        Assert.Equal(6m, r.TotalQuantity);
        Assert.Equal(0, r.ReplacedCount);
        Assert.Empty(r.Unmapped);
        Assert.Equal(c.Source.Sales.FetchedAt, r.FetchedAt);
        var rows = Rows();
        Assert.Equal(new[] { 500, 501 }, rows.Select(x => x.ItemId).ToArray());
        var pasta = rows[0];
        Assert.Equal(4m, pasta.QtySold);
        Assert.Equal(250_000m, pasta.Price);          // ۱٬۰۰۰٬۰۰۰ ÷ ۴
        Assert.Equal("پاستا", pasta.ItemName);
        Assert.Equal("پرس", pasta.UnitTitle);
        Assert.Equal(9, pasta.UnitId);
        Assert.Equal("غذای اصلی", pasta.CategoryTitle);
        Assert.Equal("پاستا", pasta.ProductTitle);
        Assert.Equal(7, pasta.CreatedByUserId);
        Assert.Equal(150_000m, rows[1].Price);
        Assert.Equal(new[] { (Fid, D, "clerk") }, c.Source.Fetched);
        Assert.Equal(new[] { "erp-11" }, c.Factory.Usernames);   // کاربر شعبه = اکانت ERP خودش (همان ایمپورت اکسل)
        Assert.Equal(0, c.Erp.Writes);
        // بعد از جایگزینی موفق: یادآوری محاسبه‌ی دوباره‌ی مصرف مواد
        Assert.True(r.RecomputeNeeded);
        Assert.Contains("مصرف مواد این روز را دوباره محاسبه کنید", r.Message);
    }

    [Fact]
    public async Task Warnings_AndSkippedReturns_AreInTheResult()
    {
        var c = new Ctx();
        c.Source.Warnings = new List<string> { "فروش به تفکیک کانال ۱ روز دریافت نشد." };
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9002, "سالاد", 2, 200_000m, BranchDaySaleMapStates.Confirmed, 501, "سالاد")
                .Line(9003, "سالاد مرجوعی", -3, -300_000m, BranchDaySaleMapStates.Confirmed, 501, "سالاد");   // جمع ۵۰۱ = −۱ (مرجوعی)
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req());

        Assert.Equal(new[] { "فروش به تفکیک کانال ۱ روز دریافت نشد." }, r.Warnings);
        Assert.Equal(1, r.SkippedZeroQtyCount);
        Assert.Contains("مرجوعی", r.Message);
        Assert.Equal(new[] { 500 }, Rows().Select(x => x.ItemId).ToArray());
    }

    [Fact]
    public async Task Merge_TwoSepidzItemsToSamePfa_AreSummed_PriceIsWeighted()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا کوچک", 3, 600_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9005, "پاستا بزرگ", 2, 650_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req());

        Assert.Equal(1, r.SavedCount);
        var row = Assert.Single(Rows());
        Assert.Equal(500, row.ItemId);
        Assert.Equal(5m, row.QtySold);
        Assert.Equal(250_000m, row.Price);   // (۶۰۰٬۰۰۰ + ۶۵۰٬۰۰۰) ÷ ۵
    }

    [Fact]
    public async Task Price_GrossDividedByQty_Rounded_ZeroQtySkipped_UnknownGrossIsZero()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 3, 1_000_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9002, "سالاد", 0, 0m, BranchDaySaleMapStates.Confirmed, 501, "سالاد")           // مقدار صفر → ذخیره نمی‌شود
                .Line(9003, "نوشابه", 2, 0m, BranchDaySaleMapStates.Confirmed, 502, "نوشابه");         // ناخالص نامعلوم → فی ۰
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req());

        var rows = Rows();
        Assert.Equal(new[] { 500, 502 }, rows.Select(x => x.ItemId).ToArray());
        Assert.Equal(333_333.33m, rows[0].Price);
        Assert.Equal(0m, rows[1].Price);
        Assert.Equal(1, r.SkippedZeroQtyCount);
        // ۵۰۲ در inventory-items نیست → همان fallback ایمپورت اکسل (GET product-feature-applicabilities/502)
        Assert.Equal("عدد", rows[1].UnitTitle);
        Assert.Contains("product-feature-applicabilities/502", c.Erp.Gets);
    }

    // ------------------------------------------------------------------ بدون نگاشت و نادیده

    [Fact]
    public async Task Unmapped_AndUnconfirmed_NotSaved_ButListed_IgnoredIsSilent()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9100, "کیک روز", 3, 90_000m, BranchDaySaleMapStates.None)
                .Line(9101, "سوپ", 1, 50_000m, BranchDaySaleMapStates.Unconfirmed)
                .Line(9102, "کاتلری", 7, 0m, BranchDaySaleMapStates.Ignored)
                .Line(9103, "مرجوعی بی‌نگاشت", -2, -20_000m, BranchDaySaleMapStates.None);   // مقدار ≤ ۰ فهرست نمی‌شود
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req());

        Assert.True(r.Success);
        Assert.DoesNotContain(r.Unmapped, u => u.ItemNumber == 9103);
        Assert.Equal(new[] { 500 }, Rows().Select(x => x.ItemId).ToArray());
        Assert.Equal(new long[] { 9100, 9101 }, r.Unmapped.Select(u => u.ItemNumber).ToArray());
        Assert.Equal("کیک روز", r.Unmapped[0].ItemTitle);
        Assert.Equal(3m, r.Unmapped[0].Quantity);
        Assert.Equal(BranchDaySaleMapStates.Unconfirmed, r.Unmapped[1].MapState);
        Assert.Equal(4m, r.UnmappedQuantity);
        Assert.DoesNotContain(r.Unmapped, u => u.ItemNumber == 9102);   // نادیده = بی‌صدا
        Assert.Equal(4m, r.TotalQuantity);
        Assert.Contains("بدون نگاشت", r.Message);
    }

    [Fact]
    public async Task NothingMapped_ChangesNothing_AndListsUnmapped()
    {
        SeedExcelRows(3);
        var c = new Ctx();
        c.Source.Line(9100, "کیک روز", 3, 90_000m, BranchDaySaleMapStates.None)
                .Line(9102, "کاتلری", 7, 0m, BranchDaySaleMapStates.Ignored);
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req(confirm: true));

        Assert.False(r.Success);
        Assert.False(r.Empty);
        Assert.Equal(SalesActualSepidzService.NothingMappedMessage, r.Message);
        Assert.Single(r.Unmapped);
        Assert.Equal(3, Rows().Count);   // ردیف‌های اکسل سر جایشان
        Assert.Equal(0, c.Metadata.Calls);
    }

    [Fact]
    public async Task AllIgnored_NeutralMessage_NoMappingPointer_NoChange()
    {
        SeedExcelRows(2);
        var c = new Ctx();
        c.Source.Line(9102, "کاتلری", 7, 0m, BranchDaySaleMapStates.Ignored)
                .Line(9104, "کیسه", 3, 0m, BranchDaySaleMapStates.Ignored);
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req(confirm: true));

        Assert.False(r.Success);
        Assert.False(r.Empty);
        Assert.Empty(r.Unmapped);
        Assert.Equal(SalesActualSepidzService.NothingToSaveMessage, r.Message);
        Assert.DoesNotContain("نگاشت کالاهای سپیدز", r.Message);
        Assert.Equal(2, Rows().Count);
    }

    // ------------------------------------------------------------------ جایگزینی

    [Fact]
    public async Task Replace_DayWithRows_WithoutConfirm_Is409_WithCount_AndNoSepidzCall()
    {
        SeedExcelRows(40);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: false)));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("confirm_replace", ex.Code);
        Assert.Equal(40, ex.Details);
        Assert.Contains("40 ردیف", ex.Message);
        Assert.Empty(c.Source.Fetched);   // انصراف = هیچ تغییری، حتی دریافت
        Assert.Equal(40, Rows().Count);
    }

    [Fact]
    public async Task Replace_Confirmed_OnlySepidzRowsRemain_OtherDaysAndBranchesUntouched()
    {
        SeedExcelRows(40);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9002, "سالاد", 1, 100_000m, BranchDaySaleMapStates.Confirmed, 501, "سالاد");
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req(confirm: true));

        Assert.True(r.Success);
        Assert.Equal(40, r.ExistingCount);
        Assert.Equal(40, r.ReplacedCount);
        Assert.Equal(new[] { 500, 501 }, Rows().Select(x => x.ItemId).ToArray());
        Assert.Single(Rows(Fid, D.AddDays(-1)));
        Assert.Single(Rows(44, D));

        // دریافت دوباره (روی ردیف‌های سپیدز قبلی) هم کامل جایگزین می‌کند؛ ایندکس یکتای شعبه/کالا/روز مشکلی نمی‌سازد
        using var db2 = NewDb();
        var again = await Svc(db2, c).FetchAsync(Clerk(), Req(confirm: true));
        Assert.Equal(2, again.ReplacedCount);
        Assert.Equal(2, Rows().Count);
    }

    [Fact]
    public async Task Replace_IsAtomic_MetadataFailureKeepsOldRows()
    {
        SeedExcelRows(5);
        var c = new Ctx();
        c.Metadata.Fail = true;
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal(502, ex.StatusCode);
        Assert.Equal("erp_unavailable", ex.Code);
        Assert.Equal(5, Rows().Count);
        Assert.All(Rows(), x => Assert.StartsWith("اکسل", x.ItemName));
    }

    [Fact]
    public async Task Replace_FailureInsideTransaction_RollsBack()
    {
        SeedExcelRows(5);
        var c = new Ctx();
        // حذف ردیف‌های قبلی ذخیره می‌شود و درج بعدی (داخل همان تراکنش) می‌شکند → حذف هم برگردانده می‌شود
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        var req = Req(confirm: true);
        var throwing = new ThrowOnSaveDb(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options, () => new DbUpdateException("boom"));
        var ex = await Refused(() => Svc(throwing, c).FetchAsync(Clerk(), req));
        throwing.Dispose();

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("save_failed", ex.Code);
        Assert.Equal(SalesActualSepidzService.SaveFailedMessage, ex.Message);
        Assert.Equal(5, Rows().Count);
        Assert.All(Rows(), x => Assert.StartsWith("اکسل", x.ItemName));
    }

    public static IEnumerable<object[]> ConcurrencyErrors() => new[]
    {
        new object[] { "concurrency" },
        new object[] { "db" }
    };

    [Theory]
    [MemberData(nameof(ConcurrencyErrors))]
    public async Task Replace_ConcurrencyOrDbError_Is409SaveFailed_OldRowsKept(string kind)
    {
        SeedExcelRows(3);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        var req = Req(confirm: true);
        Func<Exception> error = kind == "db"
            ? () => new SqliteException("database is locked", 5)
            : () => new DbUpdateConcurrencyException("row changed");
        var throwing = new ThrowOnSaveDb(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options, error, failOn: 1);
        var ex = await Refused(() => Svc(throwing, c).FetchAsync(Clerk(), req));
        throwing.Dispose();

        Assert.Equal((409, "save_failed"), (ex.StatusCode, ex.Code));
        Assert.Equal(3, Rows().Count);
    }

    [Fact]
    public async Task Replace_ConfirmedCountMismatch_BeforeFetch_Is409WithCurrentCount_NoFetch()
    {
        SeedExcelRows(40);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true, count: 39)));
        Assert.Equal((409, "confirm_replace", (object)40), (ex.StatusCode, ex.Code, ex.Details!));
        Assert.Empty(c.Source.Fetched);
        // confirmReplace بدون confirmedCount هم کافی نیست
        var noCount = new SalesActualSepidzRequest { FacilityId = Fid, Date = D, ConfirmReplace = true };
        Assert.Equal("confirm_replace", (await Refused(() => Svc(db, c).FetchAsync(Clerk(), noCount))).Code);
        Assert.Equal(40, Rows().Count);
    }

    [Fact]
    public async Task Replace_RowsChangedBetweenConfirmAndSave_Is409WithNewCount_OldRowsKept()
    {
        SeedExcelRows(40);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        // هم‌زمان (بعد از پیش‌بررسی، قبل از تراکنش) یک آپلود اکسل دو ردیف دیگر اضافه می‌کند
        c.Source.OnFetch = () =>
        {
            using var other = NewDb();
            other.SalesActualEntries.AddRange(
                new SalesActualEntry { FacilityId = Fid, ItemId = 7001, ItemName = "اکسل هم‌زمان ۱", SaleDate = D, QtySold = 1 },
                new SalesActualEntry { FacilityId = Fid, ItemId = 7002, ItemName = "اکسل هم‌زمان ۲", SaleDate = D, QtySold = 1 });
            other.SaveChanges();
        };
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal((409, "confirm_replace", (object)42), (ex.StatusCode, ex.Code, ex.Details!));
        Assert.Equal(42, Rows().Count);
        Assert.DoesNotContain(Rows(), x => x.ItemId == 500);
    }

    [Fact]
    public async Task Replace_DayClosedBetweenCheckAndSave_Is409DayClosed_OldRowsKept()
    {
        SeedExcelRows(3);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        c.Source.OnFetch = () =>
        {
            using var other = NewDb();
            other.DayClosureRecords.Add(new DayClosureRecord { FacilityId = Fid, LedgerDate = D, IsClosed = true });
            other.SaveChanges();
        };
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal((409, "day_closed"), (ex.StatusCode, ex.Code));
        Assert.Equal(3, Rows().Count);
        Assert.All(Rows(), x => Assert.StartsWith("اکسل", x.ItemName));
    }

    /// <summary>SaveChanges شماره‌ی failOn را می‌شکند (پیش‌فرض ۲ = حذف ذخیره شد، درج داخل همان تراکنش شکست).</summary>
    private sealed class ThrowOnSaveDb : BranchDbContext
    {
        private readonly Func<Exception> _error;
        private readonly int _failOn;
        private int _saves;
        public ThrowOnSaveDb(DbContextOptions<BranchDbContext> o, Func<Exception> error, int failOn = 2) : base(o) { _error = error; _failOn = failOn; }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (++_saves >= _failOn) throw _error();
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    // ------------------------------------------------------------------ خالی، بدون شعبه، قطعی

    [Fact]
    public async Task Empty_SepidzReturnsNoSales_NothingReplaced_PersianMessage()
    {
        SeedExcelRows(4);
        var c = new Ctx();
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Clerk(), Req(confirm: true));

        Assert.False(r.Success);
        Assert.True(r.Empty);
        Assert.Contains("فروشی در سپیدز یافت نشد", r.Message);
        Assert.Equal(4, Rows().Count);
        Assert.Single(c.Source.Fetched);
    }

    [Fact]
    public async Task NoSepidzBranchMap_Is400_PersianMessage_NoFetch_NoChange()
    {
        SeedExcelRows(2);
        var c = new Ctx();
        c.Source.Branches = new List<int>();
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("no_sepidz_branch", ex.Code);
        Assert.Equal(ConsumptionVarianceSource.NoSepidzBranchMessage, ex.Message);
        Assert.Empty(c.Source.Fetched);
        Assert.Equal(2, Rows().Count);
    }

    [Fact]
    public async Task SepidzDown_NetworkError_Is502_OldRowsKept()
    {
        SeedExcelRows(3);
        var c = new Ctx();
        c.Source.FetchError = new HttpRequestException("down");
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal(502, ex.StatusCode);
        Assert.Equal("sepidz_unavailable", ex.Code);
        Assert.Contains("سپیدز", ex.Message);
        Assert.Equal(3, Rows().Count);
    }

    [Fact]
    public async Task SepidzError_SepidzException_Is400_WithItsMessage_OldRowsKept()
    {
        SeedExcelRows(3);
        var c = new Ctx();
        c.Source.FetchError = new SepidzException("اتصال سپیدز تنظیم نشده است.");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("sepidz_error", ex.Code);
        Assert.Equal("اتصال سپیدز تنظیم نشده است.", ex.Message);
        Assert.Equal(3, Rows().Count);
    }

    [Fact]
    public async Task SepidzDayFailed_InFetchResult_Is502_OldRowsKept()
    {
        SeedExcelRows(3);
        var c = new Ctx();
        c.Source.FailedDays = new List<DateOnly> { D };
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal(502, ex.StatusCode);
        Assert.Equal(3, Rows().Count);
    }

    [Fact]
    public async Task SepidzDayFailed_RealBridgeThrowsSepidzException_Is400_OldRowsKept()
    {
        // پل واقعی (SepidzItemSalesService.FetchBranchesDayAsync) برای یک روز ناموفق = همه‌ی روزها ناموفق → همین SepidzException
        SeedExcelRows(3);
        var c = new Ctx();
        const string msg = "دریافت فروش کالا برای هیچ روزی انجام نشد (۱۴۰۵/۰۸/۳۰): timeout";
        c.Source.FetchError = new SepidzException(msg);
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(Clerk(), Req(confirm: true)));

        Assert.Equal((400, "sepidz_error", msg), (ex.StatusCode, ex.Code, ex.Message));
        Assert.Equal(3, Rows().Count);
        Assert.All(Rows(), x => Assert.StartsWith("اکسل", x.ItemName));
    }

    // ------------------------------------------------------------------ دسترسی و ورودی

    [Fact]
    public async Task Access_BranchUserOtherFacility_403_FutureDate_ClosedDay()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var svc = Svc(db, c);

        Assert.Equal(403, (await Refused(() => svc.FetchAsync(Clerk(), Req(fid: 44)))).StatusCode);
        Assert.Equal("future_date", (await Refused(() => svc.FetchAsync(Clerk(), new SalesActualSepidzRequest { FacilityId = Fid, Date = Today.AddDays(1) }))).Code);
        Assert.Equal("date_missing", (await Refused(() => svc.FetchAsync(Clerk(), new SalesActualSepidzRequest { FacilityId = Fid }))).Code);
        Assert.Equal("facility_missing", (await Refused(() => svc.FetchAsync(Admin(), new SalesActualSepidzRequest { Date = D }))).Code);

        db.DayClosureRecords.Add(new DayClosureRecord { FacilityId = Fid, LedgerDate = D, IsClosed = true });
        db.SaveChanges();
        var closed = await Refused(() => svc.FetchAsync(Clerk(), Req(confirm: true)));
        Assert.Equal(409, closed.StatusCode);
        Assert.Equal("day_closed", closed.Code);
        Assert.Empty(c.Source.Fetched);
        Assert.Empty(Rows());
    }

    [Fact]
    public async Task Admin_ChosenFacility_UsesBranchErpAccount()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using var db = NewDb();
        var r = await Svc(db, c).FetchAsync(Admin(), Req());

        Assert.True(r.Success);
        Assert.Equal(new[] { Fid }, c.Resolver.Asked);
        Assert.Equal(new[] { "branch-erp-11" }, c.Factory.Usernames);
        Assert.Single(Rows());
    }

    [Fact]
    public async Task BranchUserWithoutErpAccount_Is400_NoChange()
    {
        SeedExcelRows(1);
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        var u = Clerk();
        u.ErpPasswordDecrypted = "";
        using var db = NewDb();
        var ex = await Refused(() => Svc(db, c).FetchAsync(u, Req(confirm: true)));
        Assert.Equal("no_erp_credentials", ex.Code);
        Assert.Single(Rows());
    }

    // ------------------------------------------------------------------ کنترلر

    [Fact]
    public async Task Controller_ConfirmReplace_Returns409_WithExistingCount()
    {
        SeedExcelRows(40);
        var c = new Ctx();
        using var db = NewDb();
        var controller = new SalesActualController(db, null!, null!, Svc(db, c))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Items[BranchCurrentUser.ItemKey] = Clerk();

        var res = Assert.IsType<ObjectResult>(await controller.FetchSepidz(Req()));
        Assert.Equal(409, res.StatusCode);
        var json = JsonSerializer.Serialize(res.Value);
        Assert.Contains("\"code\":\"confirm_replace\"", json);
        Assert.Contains("\"existingCount\":40", json);

        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        var ok = Assert.IsType<OkObjectResult>(await controller.FetchSepidz(Req(confirm: true)));
        Assert.Equal(1, Assert.IsType<SalesActualSepidzResultDto>(ok.Value).SavedCount);
    }

    // ------------------------------------------------------------------ پایین‌دست و اکسل جایگزین

    [Fact]
    public async Task Downstream_ConsumptionReadsTheSameRows_ByFacilityAndDate()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using (var db = NewDb()) await Svc(db, c).FetchAsync(Clerk(), Req());

        // «مصرف مواد (BOM)» همین جدول را با شعبه و روز می‌خواند (بدون تغییر)؛ همان شکل ردیف ایمپورت اکسل
        var src = File.ReadAllText(Path.Combine(Root(), "Modules", "Branch", "Application", "Services", "SalesConsumptionCalculationService.cs"));
        Assert.Contains("_db.SalesActualEntries", src);
        Assert.Contains("f.FacilityId == user.FacilityId && f.SaleDate == date", src);
        var row = Assert.Single(Rows());
        Assert.Equal((Fid, 500, D, 4m), (row.FacilityId, row.ItemId, row.SaleDate, row.QtySold));
    }

    /// <summary>BOM جعلی: هر ریشه = برگ‌های ثابت × مقدار. ریشه‌های هر اجرا ثبت می‌شوند.</summary>
    private sealed class FakeBom : IBomExplosionService
    {
        public readonly Dictionary<int, (int Leaf, decimal PerUnit)[]> Recipes = new()
        {
            [500] = new[] { (1101, 0.1m), (1102, 0.05m) },   // A = پاستا
            [501] = new[] { (1101, 0.2m) },                  // B = سالاد
            [600] = new[] { (1201, 1m), (1202, 0.5m) }        // C = کالایی که فقط در اکسل بود
        };
        public readonly List<Dictionary<int, decimal>> Roots = new();
        public readonly List<bool> ExplodeRootFlags = new();
        public readonly List<IReadOnlyDictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>?> ChannelSplits = new();
        public Task<List<BomLeafIngredientDto>> ExplodeManyAsync(IErpClient erpClient, Dictionary<int, decimal> rootItemsWithQty, DateOnly date, bool applySemiFinishedException = false, bool alwaysExplodeRoot = false,
            IReadOnlyDictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>? rootChannelSplits = null)
        {
            ChannelSplits.Add(rootChannelSplits);
            Roots.Add(new Dictionary<int, decimal>(rootItemsWithQty));
            ExplodeRootFlags.Add(alwaysExplodeRoot);
            var leaves = rootItemsWithQty
                .SelectMany(r => Recipes[r.Key].Select(x => (x.Leaf, Qty: x.PerUnit * r.Value)))
                .GroupBy(x => x.Leaf)
                .Select(g => new BomLeafIngredientDto { PfaId = g.Key, Title = "ماده " + g.Key, UnitId = 8, TotalQty = g.Sum(x => x.Qty) })
                .ToList();
            return Task.FromResult(leaves);
        }
    }

    private static SalesConsumptionCalculationService Consumption(BranchDbContext db, FakeBom bom)
        => new(db, new Factory(new FakeErp()), bom, new DayClosureService(db), new FakeMetadata());

    private List<SalesConsumptionEntry> Leaves()
    {
        using var db = NewDb();
        return db.SalesConsumptionEntries.AsNoTracking().Where(e => e.FacilityId == Fid && e.ConsumptionDate == D).OrderBy(e => e.ItemId).ToList();
    }

    [Fact]
    public async Task Downstream_FetchThenBomRun_UsesTheSepidzRoots()
    {
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا")
                .Line(9002, "سالاد", 2, 200_000m, BranchDaySaleMapStates.Confirmed, 501, "سالاد");
        using (var db = NewDb()) await Svc(db, c).FetchAsync(Clerk(), Req());

        var bom = new FakeBom();
        using (var db = NewDb())
        {
            var run = await Consumption(db, bom).RunAsync(Clerk(), D);
            Assert.True(run.Success);
        }
        Assert.Equal(new Dictionary<int, decimal> { [500] = 4m, [501] = 2m }, Assert.Single(bom.Roots));
        Assert.True(Assert.Single(bom.ExplodeRootFlags)); // «محاسبات فروش» ریشه را همیشه می‌شکند
        Assert.Equal(new[] { (1101, 0.8m), (1102, 0.2m) }, Leaves().Select(l => (l.ItemId, l.ConsumedQty)).ToArray());
    }

    [Fact]
    public async Task BomRun_RebuildsTheDay_ExcelThenSepidzReplace_StaleLeavesGone()
    {
        // تصمیم کاربر ۲۰۲۶-۱۱-۲۲: «محاسبهٔ مصرف، روز را کامل از نو بسازد»
        using (var db = NewDb())
        {
            db.SalesActualEntries.AddRange(
                new SalesActualEntry { FacilityId = Fid, ItemId = 500, ItemName = "پاستا (اکسل)", SaleDate = D, QtySold = 10, Price = 1 },
                new SalesActualEntry { FacilityId = Fid, ItemId = 600, ItemName = "C (اکسل)", SaleDate = D, QtySold = 3, Price = 1 });
            db.SaveChanges();
        }
        var bom = new FakeBom();
        using (var db = NewDb()) await Consumption(db, bom).RunAsync(Clerk(), D);
        Assert.Equal(new[] { 1101, 1102, 1201, 1202 }, Leaves().Select(l => l.ItemId).ToArray());

        // جایگزینی با سپیدز بدون C
        var c = new Ctx();
        c.Source.Line(9001, "پاستا", 4, 400_000m, BranchDaySaleMapStates.Confirmed, 500, "پاستا");
        using (var db = NewDb()) Assert.True((await Svc(db, c).FetchAsync(Clerk(), Req(confirm: true))).Success);

        using (var db = NewDb()) await Consumption(db, bom).RunAsync(Clerk(), D);
        var leaves = Leaves();
        Assert.Equal(new[] { (1101, 0.4m), (1102, 0.2m) }, leaves.Select(l => (l.ItemId, l.ConsumedQty)).ToArray());   // برگ‌های C رفتند
        Assert.DoesNotContain(leaves, l => l.ItemId == 1201 || l.ItemId == 1202);

        // روز بسته همچنان رد می‌شود و مصرفش دست نمی‌خورد
        using (var db = NewDb())
        {
            db.DayClosureRecords.Add(new DayClosureRecord { FacilityId = Fid, LedgerDate = D, IsClosed = true });
            db.SaveChanges();
            var refused = await Consumption(db, bom).RunAsync(Clerk(), D);
            Assert.False(refused.Success);
        }
        Assert.Equal(2, Leaves().Count);
    }

    [Fact]
    public async Task BomRun_NoSalesLeft_ClearsTheDaysConsumption()
    {
        using (var db = NewDb())
        {
            db.SalesConsumptionEntries.Add(new SalesConsumptionEntry { FacilityId = Fid, ItemId = 1101, ItemName = "کهنه", ConsumptionDate = D, ConsumedQty = 5 });
            db.SalesConsumptionEntries.Add(new SalesConsumptionEntry { FacilityId = Fid, ItemId = 1101, ItemName = "روز دیگر", ConsumptionDate = D.AddDays(-1), ConsumedQty = 5 });
            db.SaveChanges();
        }
        var bom = new FakeBom();
        using (var db = NewDb()) Assert.True((await Consumption(db, bom).RunAsync(Clerk(), D)).Success);
        Assert.Empty(Leaves());
        Assert.Empty(bom.Roots);
        using (var db = NewDb()) Assert.Equal(1, db.SalesConsumptionEntries.Count());
    }

    [Fact]
    public async Task Fallback_ExcelImport_StillWorksAsBefore()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");
        ws.Cell(1, 1).Value = "شناسه کالا (PFA)";
        ws.Cell(1, 2).Value = "نام کالا";
        ws.Cell(1, 3).Value = "تاریخ";
        ws.Cell(1, 4).Value = "تعداد فروش";
        ws.Cell(1, 5).Value = "قیمت";
        ws.Cell(2, 1).Value = 500; ws.Cell(2, 2).Value = "پاستا"; ws.Cell(2, 3).Value = D.ToDateTime(TimeOnly.MinValue); ws.Cell(2, 4).Value = 6; ws.Cell(2, 5).Value = 120000;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        using var db = NewDb();
        var r = await new SalesActualImportService(new Factory(new FakeErp()), db, new FakeMetadata()).ImportAsync(Clerk(), ms);
        Assert.True(r.Success);
        Assert.Equal(1, r.SavedEntriesCount);
        var row = Assert.Single(Rows());
        Assert.Equal((500, 6m, 120000m, "پرس"), (row.ItemId, row.QtySold, row.Price, row.UnitTitle));
    }

    // ------------------------------------------------------------------ پل سپیدز (دیتابیس واقعی پنل مرکزی، SQLite)

    [Fact]
    public async Task Bridge_ItemLines_SumGrossAndQtyAcrossMappedBranches_WithMapStates()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var tajrish = new Branch { Title = "تجریش", ErpFacilityId = Fid };
        var other = new Branch { Title = "نیاوران", ErpFacilityId = 44 };
        db.Branches.AddRange(tajrish, other);
        db.SaveChanges();
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, BranchId = tajrish.Id },
            new SepidzBranchMap { SepidzBranchId = 5, BranchId = tajrish.Id },
            new SepidzBranchMap { SepidzBranchId = 3, BranchId = tajrish.Id, Ignored = true },
            new SepidzBranchMap { SepidzBranchId = 4, BranchId = other.Id });
        db.SepidzItemMaps.AddRange(
            new SepidzItemMap { ItemNumber = 9001, ItemTitle = "پاستا", PfaId = 500, PfaTitle = "پاستا ERP", Confirmed = true },
            new SepidzItemMap { ItemNumber = 9002, ItemTitle = "سالاد", PfaId = 501, Confirmed = false },
            new SepidzItemMap { ItemNumber = 9003, ItemTitle = "کاتلری", Ignored = true });
        db.SepidzItemSales.AddRange(
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9001, ItemTitle = "پاستا", Quantity = 3, GrossTotal = 600_000m },
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 5, ItemNumber = 9001, ItemTitle = "پاستا", Quantity = 1, GrossTotal = 400_000m },
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9002, ItemTitle = "سالاد", Quantity = 2, GrossTotal = 1m },
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9003, ItemTitle = "کاتلری", Quantity = 5 },
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 2, ItemNumber = 9004, ItemTitle = "کیک", Quantity = 1 },
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 3, ItemNumber = 9001, ItemTitle = "پاستا", Quantity = 50, GrossTotal = 9m },   // شعبه‌ی سپیدز نادیده
            new SepidzItemSale { SaleDate = D, SepidzBranchId = 4, ItemNumber = 9001, ItemTitle = "پاستا", Quantity = 70, GrossTotal = 9m },   // شعبه‌ی دیگر
            new SepidzItemSale { SaleDate = D.AddDays(-1), SepidzBranchId = 2, ItemNumber = 9001, ItemTitle = "پاستا", Quantity = 9, GrossTotal = 9m });
        db.SaveChanges();

        var src = new ConsumptionVarianceSource(db, null!, new SepidzChannelSalesService(db));
        var sales = await src.GetDaySalesAsync(Fid, D);

        Assert.Equal(4, sales.ItemLines.Count);
        var pasta = sales.ItemLines.Single(l => l.ItemNumber == 9001);
        Assert.Equal(4m, pasta.Quantity);
        Assert.Equal(1_000_000m, pasta.GrossTotal);
        Assert.Equal(500, pasta.PfaId);
        Assert.Equal("پاستا ERP", pasta.PfaTitle);
        Assert.Equal(BranchDaySaleMapStates.Confirmed, pasta.MapState);
        var salad = sales.ItemLines.Single(l => l.ItemNumber == 9002);
        Assert.Null(salad.PfaId);
        Assert.Equal(BranchDaySaleMapStates.Unconfirmed, salad.MapState);
        Assert.Equal(BranchDaySaleMapStates.Ignored, sales.ItemLines.Single(l => l.ItemNumber == 9003).MapState);
        Assert.Equal(BranchDaySaleMapStates.None, sales.ItemLines.Single(l => l.ItemNumber == 9004).MapState);
        Assert.Empty(sales.Lines);   // بدون فروش کانال، ردیف‌های کانال (انحراف مصرف) مثل قبل خالی‌اند
        Assert.Equal(12m, sales.ItemSalesQuantity);
    }

    // ------------------------------------------------------------------ UI (بررسی متنی)

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void Ui_SepidzButtonPrimary_ExcelUnderCollapsible_IdsKept_KpisStayHidden()
    {
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "saleschanges.html"));
        Assert.Contains("id=\"sepidzFetchBtn\"", html);
        Assert.Contains("class=\"btn primary\" id=\"sepidzFetchBtn\"", html);
        Assert.Contains("دریافت از سپیدز", html);
        Assert.Contains("/api/branch/SalesActual/fetch-sepidz", html);
        Assert.Contains("confirm_replace", html);
        Assert.Contains("confirmReplace = true", html);
        Assert.Contains("ردیف جایگزین می‌شود", html);
        Assert.Contains("نگاشت کالاهای سپیدز", html);
        Assert.Contains("id=\"sepidzResult\"", html);

        // اکسل: زیر «روش جایگزین: آپلود اکسل» با همان id و رفتار
        var alt = html.IndexOf("<details class=\"sc-alt\"", StringComparison.Ordinal);
        var altEnd = html.IndexOf("</details>", alt, StringComparison.Ordinal);
        Assert.True(alt > 0 && altEnd > alt);
        var block = html.Substring(alt, altEnd - alt);
        Assert.Contains("روش جایگزین: آپلود اکسل", block);
        Assert.Contains("id=\"salesExcelFile\"", block);
        Assert.Contains("onclick=\"uploadSalesExcel()\"", block);
        Assert.Contains("onclick=\"downloadSalesTemplate()\"", block);
        Assert.Contains("/api/branch/SalesActual/import-excel", html);
        Assert.Contains("/api/branch/SalesActual/template", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "id=\"salesExcelFile\""));

        // کارت‌های KPI عمداً پنهان می‌مانند
        Assert.Contains("id=\"scKpis\" hidden style=\"display:none\"", html);
    }

    [Fact]
    public void Ui_CancelReturnsBeforeConfirm_ExactCountSent_DateLocked_MessagesCleared_RecomputeHint()
    {
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "branch", "saleschanges.html"));
        var start = html.IndexOf("async function fetchSalesFromSepidz()", StringComparison.Ordinal);
        var end = html.IndexOf("async function loadSalesDay(", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var fn = html.Substring(start, end - start);

        // انصراف از دیالوگ قبل از گذاشتن confirmReplace برمی‌گردد (هیچ درخواست جایگزینی فرستاده نمی‌شود)
        var cancel = fn.IndexOf("if (!yes) return;", StringComparison.Ordinal);
        var confirm = fn.IndexOf("body.confirmReplace = true;", StringComparison.Ordinal);
        Assert.True(cancel > 0 && confirm > cancel, "cancel must return before confirmReplace is set");
        Assert.True(fn.IndexOf("UI.confirm(", StringComparison.Ordinal) < cancel);
        // تأیید همان تعدادی که کاربر دید
        Assert.Contains("body.confirmedCount = n;", fn);
        // تاریخ هنگام دریافت قفل؛ بعد از موفقیت جدول همان روزِ درخواست بارگذاری می‌شود
        Assert.Contains("dateInput.disabled = true;", fn);
        Assert.Contains("dateInput.disabled = false;", fn);
        Assert.Contains("loadSalesDay(body.date)", fn);
        Assert.Contains("clearSalesMessages();", fn);
        // پاک شدن پیام‌ها با عوض شدن تاریخ و در شروع آپلود اکسل
        Assert.Contains("document.getElementById('salesDate').addEventListener('change', clearSalesMessages);", html);
        var upload = html.Substring(html.IndexOf("async function uploadSalesExcel()", StringComparison.Ordinal), 400);
        Assert.Contains("clearSalesMessages();", upload);
        // پنل نتیجه: یادآوری محاسبه‌ی دوباره، هشدارهای سپیدز و ردشده‌های مرجوعی
        Assert.Contains("مصرف مواد این روز را دوباره محاسبه کنید", html);
        Assert.Contains("r.warnings", html);
        Assert.Contains("r.skippedZeroQtyCount", html);
    }
}
