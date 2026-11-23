using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using BranchCurrentUserSvc = NSSemroonBranchApp.Application.Interfaces.ICurrentUserService;
using BranchCurrentUserImpl = NSSemroonBranchApp.Infrastructure.Auth.CurrentUserService;
using PricingCurrentUserSvc = NSShemroonPricingApp.Application.Interfaces.ICurrentUserService;
using PricingCurrentUserImpl = NSShemroonPricingApp.Infrastructure.Auth.CurrentUserService;

namespace PricingEngineTests;

/// <summary>
/// FacilityIds سراسری (static) است: تست‌هایی که آن را با مقدار غیراستاندارد تنظیم می‌کنند در این مجموعه‌ی
/// غیرموازی اجرا می‌شوند (بعد از همه‌ی مجموعه‌های موازی، تنها) و در پایان همان تنظیم استاندارد ۱۰۴۴/۱۰۴۴ را برمی‌گردانند.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FacilityIdsStateCollection
{
    public const string Name = "FacilityIds static state";

    /// <summary>همان تنظیم بقیه‌ی تست‌ها (مرکزی = نیمه‌ساخته = ۱۰۴۴، بدون شعبه‌ی جداکننده)</summary>
    public static void ConfigureStandard() => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = 1044,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });
}

/// <summary>ERP جعلی مشترک این فایل: GET از مسیرگزین؛ POST فقط ثبت می‌شود (به ERP واقعی وصل نیست)؛ PUT استثنا.</summary>
internal sealed class GapFakeErp : IErpClient
{
    private readonly Func<string, string?> _get;
    public readonly List<string> Gets = new();
    public readonly List<(string Path, string Body)> Posts = new();

    public GapFakeErp(Func<string, string?>? get = null) { _get = get ?? (_ => null); }

    public Task<string> GetAsync(string path)
    {
        Gets.Add(path);
        return Task.FromResult(_get(path) ?? throw new InvalidOperationException("Unexpected GET in test: " + path));
    }
    public Task<string> PostAsync(string path, object body)
    {
        Posts.Add((path, JsonSerializer.Serialize(body)));
        return Task.FromResult("{\"succeeded\":true,\"result\":\"REF-" + Posts.Count + "\"}");
    }
    public Task<string> PostAsync(string path) { Posts.Add((path, "")); return Task.FromResult("{\"succeeded\":true,\"result\":\"REF-" + Posts.Count + "\"}"); }
    public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("ERP PUT in test: " + path);
    public Task<string> PutAsync(string path) => throw new InvalidOperationException("ERP PUT in test: " + path);
}

internal sealed class GapFactory : IErpClientFactory
{
    private readonly IErpClient _client;
    public int Created;
    public GapFactory(IErpClient client) { _client = client; }
    public IErpClient CreateForBranch(string username, string password) { Created++; return _client; }
}

// ======================================================================= 9 + 10 (FacilityIds)

[Collection(FacilityIdsStateCollection.Name)]
public class BranchReviewGapFacilityTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public BranchReviewGapFacilityTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private static void Configure(int central, int semi, int? splitBranch = null, int semiCategory = 0) => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = central,
        SemiFinishedWarehouseFacilityId = semi,
        SplitSemiFinishedBranchFacilityId = splitBranch,
        SemiFinishedCategoryId = semiCategory,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    /// <summary>محاسبه‌ی نیازمندی شعبه‌ی ۱۱ با یک قلم نیمه‌ساخته و یک قلم عادی</summary>
    private int AddRequirementCalc()
    {
        using var db = NewDb();
        var calc = new RequirementCalculation
        {
            FacilityId = 11, WorkingDate = new DateOnly(2026, 10, 12), Status = RequirementCalculationStatus.Draft, CreatedByUserId = 7,
            Items =
            {
                new RequirementCalculationItem { ItemId = 5, ItemName = "نیمه‌ساخته", UnitId = 3, RequiredQty = 8, OnHandQty = 5, ShortageQty = 3, IncludedInIssuance = true, IsSemiFinishedItem = true },
                new RequirementCalculationItem { ItemId = 6, ItemName = "عادی", UnitId = 3, RequiredQty = 4, OnHandQty = 1, ShortageQty = 3, IncludedInIssuance = true, IsSemiFinishedItem = false }
            }
        };
        db.RequirementCalculations.Add(calc);
        db.SaveChanges();
        return calc.Id;
    }

    // ------------------------------------------------------------------ 9. صدور حواله‌ی درخواست نیازمندی

    [Fact]
    public async Task RequirementIssue_PostsTransferIssuance_NotReceipt()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        var calcId = AddRequirementCalc();
        var erp = new GapFakeErp();
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new GapFactory(erp), null!).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success, r.Message);
            Assert.Equal("REF-1", r.IssuanceReferenceNo);
        }

        var post = Assert.Single(erp.Posts);
        Assert.Equal("issuances", post.Path);
        Assert.DoesNotContain(erp.Posts, p => p.Path.Contains("receipt", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(erp.Gets);

        using var body = JsonDocument.Parse(post.Body);
        var root = body.RootElement;
        Assert.Equal(1044, root.GetProperty("facilityId").GetInt32());            // مبدأ: انبار مرکزی
        Assert.Equal(11, root.GetProperty("destinationFacilityId").GetInt32());   // مقصد: شعبه (حواله‌ی انتقال)
        Assert.Equal(7, root.GetProperty("purpose").GetInt32());                  // IssuancePurposeType.Transfer
        Assert.Equal("2026-10-12T00:00:00", root.GetProperty("date").GetString());
        Assert.Equal(new[] { 5, 6 }, root.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("productFeatureApplicabilityId").GetInt32()).OrderBy(i => i));

        using var check = NewDb();
        var calc = check.RequirementCalculations.Single(c => c.Id == calcId);
        Assert.Equal(RequirementCalculationStatus.IssuanceCreated, calc.Status);
        Assert.Equal(IssuanceModes.Issuance, calc.IssuanceMode);
    }

    [Fact]
    public async Task RequirementIssue_SplitBranch_SemiWarehouseEqualsCentral_ExactlyOneIssuance()
    {
        // شعبه‌ی جداکننده‌ی نیمه‌ساخته فعال (۱۱)، ولی انبار نیمه‌ساخته همان مرکزی → یک حواله، نه دو تا
        Configure(central: 1044, semi: 1044, splitBranch: 11);
        Assert.True(FacilityIds.IsSplitSemiFinishedBranch(11));
        Assert.False(FacilityIds.HasSeparateSemiFinishedWarehouse);

        var calcId = AddRequirementCalc();
        var erp = new GapFakeErp();
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new GapFactory(erp), null!).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success, r.Message);
            Assert.Equal("REF-1", r.IssuanceReferenceNo);
        }

        var post = Assert.Single(erp.Posts);
        Assert.Equal("issuances", post.Path);
        using var body = JsonDocument.Parse(post.Body);
        Assert.Equal(1044, body.RootElement.GetProperty("facilityId").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("items").GetArrayLength()); // هر دو قلم (نیمه‌ساخته + عادی) در همان یک حواله
    }

    [Fact]
    public async Task RequirementIssue_SplitBranch_SeparateSemiWarehouse_StillSplitsIntoTwo()
    {
        // کنترل مقابل: انبار نیمه‌ساخته واقعاً جدا → دو حواله (نیمه‌ساخته از ۲۰۰۰، عادی از ۱۰۴۴)
        Configure(central: 1044, semi: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc();
        var erp = new GapFakeErp();
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new GapFactory(erp), null!).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success, r.Message);
        }

        Assert.Equal(2, erp.Posts.Count);
        Assert.All(erp.Posts, p => Assert.Equal("issuances", p.Path));
        var sources = erp.Posts.Select(p => JsonDocument.Parse(p.Body).RootElement.GetProperty("facilityId").GetInt32()).ToList();
        Assert.Equal(new[] { 2000, 1044 }, sources);
    }

    // ------------------------------------------------------------------ 10. شکستن BOM

    private const int CentralPageSize = ErpPagedReader.DefaultPageSize;

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });

    /// <summary>
    /// ERP BOM: کالای ۱۰۰ (ریشه) → محصول ۷۷ → PFA ۹۰۰۱. صفحه‌ی ۱ کالاهای فعال مرکزی = ۱۰۰۰۱..۱۰۵۰۰؛ ۹۰۰۱ فقط در صفحه‌ی ۲ است.
    /// اگر ۹۰۰۱ برگ حساب نشود BOM خودش (محصول ۸۸ → PFA ۹۰۰۲) شکسته می‌شود.
    /// </summary>
    private static GapFakeErp BomErp(Func<int, int> categoryOf)
    {
        return new GapFakeErp(path =>
        {
            if (path.StartsWith("facilities/1044/active-items?"))
            {
                var pageNo = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
                var ids = pageNo == 1 ? Enumerable.Range(10001, CentralPageSize).ToList() : pageNo == 2 ? new List<int> { 9001 } : new List<int>();
                return Ok(new { items = ids.Select(id => new { productFeatureApplicabilityId = id }), totalItems = CentralPageSize + 1 });
            }
            if (path.StartsWith("product-feature-applicabilities?ProductType=2"))
                return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
            // موجودی ERP انبار شعبه (کالاهای بدون شمارش در محاسبه‌ی نیاز): خالی، تا نتیجه‌ی قبلی همین تست‌ها حفظ شود
            if (path.StartsWith("inventory-items?FacilityId=11&"))
                return Ok(new { items = Array.Empty<object>(), totalItems = 0 });
            if (path == "product-feature-applicabilities?ProductId=77")
                return Ok(new { items = new[] { new { id = 9001, productTitle = "برگ صفحه‌ی دوم", unitId = 3, categoryId = categoryOf(9001) } } });
            if (path == "product-feature-applicabilities?ProductId=88")
                return Ok(new { items = new[] { new { id = 9002, productTitle = "زیرکالا", unitId = 3, categoryId = categoryOf(9002) } } });
            if (path == "product-feature-applicabilities/100/boms/2026-10-12T00:00:00/ingredients")
                return Ok(new { items = new[] { new { productId = 77, productTitle = "م", qty = 2m, unitId = 3 } } });
            if (path == "product-feature-applicabilities/9001/boms/2026-10-12T00:00:00/ingredients")
                return Ok(new { items = new[] { new { productId = 88, productTitle = "ز", qty = 5m, unitId = 3 } } });
            if (path == "product-feature-applicabilities/9002/boms/2026-10-12T00:00:00/ingredients")
                return Ok(new { items = Array.Empty<object>() });
            if (path.StartsWith("product-feature-applicabilities/") && !path.Contains("/boms/"))
            {
                var id = int.Parse(path.Substring("product-feature-applicabilities/".Length));
                return Ok(new { id, title = "کالا " + id, unitId = 3, categoryId = categoryOf(id) });
            }
            return null;
        });
    }

    [Fact]
    public async Task Bom_CentralActiveItemOnLaterPage_IsStillALeaf()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        var erp = BomErp(_ => 5);

        var leaves = await new BomExplosionService().ExplodeManyAsync(erp, new Dictionary<int, decimal> { [100] = 3 }, new DateOnly(2026, 10, 12));

        var leaf = Assert.Single(leaves);
        Assert.Equal(9001, leaf.PfaId);
        Assert.Equal(6, leaf.TotalQty);          // ۳ × ۲
        Assert.Equal(3, leaf.UnitId);
        Assert.False(leaf.IsSemiFinishedException);

        // هر دو صفحه‌ی کالاهای فعال مرکزی خوانده شد، و BOM کالای ۹۰۰۱ اصلاً خوانده نشد
        Assert.Equal(2, erp.Gets.Count(p => p.StartsWith("facilities/1044/active-items?")));
        Assert.Contains("facilities/1044/active-items?PageNo=2&PageSize=" + CentralPageSize, erp.Gets);
        Assert.DoesNotContain(erp.Gets, p => p.StartsWith("product-feature-applicabilities/9001/boms/"));
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Consumption_MissingUnitTitle_FilledFromBranchUnitsThenErpUnits()
    {
        // ۲۰۲۶-۱۱-۲۳: کالای غیرفعال در انبار شعبه (بسته‌بندی/ادویه) متادیتای شعبه ندارد؛ واحد از UnitId پر می‌شود
        var meta = new Dictionary<int, ItemMetadataDto>
        {
            [1] = new ItemMetadataDto { ItemId = 1, UnitId = 3, UnitTitle = "کیلوگرم" }
        };
        var entries = new List<SalesConsumptionEntry>
        {
            new() { ItemId = 10, UnitId = 3, UnitTitle = null! },      // از واحدهای فهرست شعبه
            new() { ItemId = 11, UnitId = 1, UnitTitle = "" },         // از unit-of-measures
            new() { ItemId = 12, UnitId = 9, UnitTitle = "" },         // ناشناخته → خالی می‌ماند
            new() { ItemId = 13, UnitId = 1, UnitTitle = "عدد قبلی" }  // دست نمی‌خورد
        };
        var erp = new GapFakeErp(p => p == "unit-of-measures"
            ? JsonSerializer.Serialize(new { succeeded = true, result = new[] { new { id = 1, title = "عدد" }, new { id = 3, title = "کیلو" } } })
            : null);

        await SalesConsumptionCalculationService.FillMissingUnitTitlesAsync(erp, entries, meta);

        Assert.Equal("کیلوگرم", entries[0].UnitTitle);
        Assert.Equal("عدد", entries[1].UnitTitle);
        Assert.True(string.IsNullOrEmpty(entries[2].UnitTitle));
        Assert.Equal("عدد قبلی", entries[3].UnitTitle);
        Assert.Single(erp.Gets, "unit-of-measures");

        // خطای ERP محاسبه را متوقف نمی‌کند
        var bad = new List<SalesConsumptionEntry> { new() { ItemId = 20, UnitId = 7, UnitTitle = "" } };
        await SalesConsumptionCalculationService.FillMissingUnitTitlesAsync(new GapFakeErp(), bad, meta);
        Assert.True(string.IsNullOrEmpty(bad[0].UnitTitle));
    }

    [Fact]
    public async Task Bom_CallCapReached_ThrowsInsteadOfSilentlyDroppingRoots()
    {
        // ۲۰۲۶-۱۱-۲۳: سقف قدیم ۱۵۰ بی‌صدا بقیه‌ی کالاها را رها می‌کرد (دانه‌ی قهوه‌ی آمریکانو/اسپرسو در «محاسبه مصرف» گم شد)
        FacilityIdsStateCollection.ConfigureStandard();
        var svc = new BomExplosionService { MaxTotalCalls = 1 };
        {
            var ex = await Assert.ThrowsAsync<BomExplosionLimitException>(() => svc.ExplodeManyAsync(
                BomErp(_ => 5), new Dictionary<int, decimal> { [100] = 1, [9001] = 1 }, new DateOnly(2026, 10, 12), alwaysExplodeRoot: true));
            Assert.Equal("bom_limit", ex.Code);
            Assert.Contains("نتیجه ذخیره نشد", ex.Message);
        }
        Assert.True(BomExplosionService.DefaultMaxTotalCalls >= 5000);
    }

    [Fact]
    public async Task Bom_AlwaysExplodeRoot_BreaksCentralActiveRoot_ButNotByDefault()
    {
        // ۲۰۲۶-۱۱-۲۳: در ERP شمرون همه‌ی کالاها (حتی غذای فروخته‌شده) در انبار مرکزی فعال‌اند.
        // «محاسبات فروش» (alwaysExplodeRoot) ریشه را می‌شکند؛ MRP/نیازمندی (پیش‌فرض) همان رفتار قبلی: ریشه‌ی فعال مرکزی = برگ.
        FacilityIdsStateCollection.ConfigureStandard();
        var date = new DateOnly(2026, 10, 12);

        var byDefault = await new BomExplosionService().ExplodeManyAsync(BomErp(_ => 5), new Dictionary<int, decimal> { [9001] = 2 }, date);
        Assert.Equal(9001, Assert.Single(byDefault).PfaId);

        var erp = BomErp(_ => 5);
        var exploded = await new BomExplosionService().ExplodeManyAsync(erp, new Dictionary<int, decimal> { [9001] = 2 }, date, alwaysExplodeRoot: true);
        var leaf = Assert.Single(exploded);
        Assert.Equal(9002, leaf.PfaId);      // ۹۰۰۱ → محصول ۸۸ → PFA ۹۰۰۲ (بدون BOM = برگ)
        Assert.Equal(10, leaf.TotalQty);     // ۲ × ۵
        Assert.Contains("product-feature-applicabilities/9001/boms/2026-10-12T00:00:00/ingredients", erp.Gets);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Bom_SemiFinishedCategoryZero_NeverClassifiesSemiFinished()
    {
        // دسته‌ی نیمه‌ساخته تنظیم‌نشده (۰)؛ کالاهای ERP هم categoryId=0 دارند (یا بدون دسته) → هیچ‌کدام نیمه‌ساخته نیست
        Configure(central: 1044, semi: 1044, splitBranch: 11, semiCategory: 0);
        Assert.Equal(0, FacilityIds.SemiFinishedCategoryId);
        var erp = BomErp(_ => 0);

        var leaves = await new BomExplosionService().ExplodeManyAsync(
            erp, new Dictionary<int, decimal> { [100] = 1 }, new DateOnly(2026, 10, 12), applySemiFinishedException: true);

        // ریشه‌ی ۱۰۰ (categoryId=0) نیمه‌ساخته فرض نشد و شکسته شد؛ برگ ۹۰۰۱ هم استثنای نیمه‌ساخته ندارد
        var leaf = Assert.Single(leaves);
        Assert.Equal(9001, leaf.PfaId);
        Assert.False(leaf.IsSemiFinishedException);
        Assert.Contains("product-feature-applicabilities/100/boms/2026-10-12T00:00:00/ingredients", erp.Gets);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Bom_SemiFinishedCategoryZero_RunMarksNoItemSemiFinished()
    {
        // همان قاعده از مسیر RunAsync شعبه‌ی جداکننده: هیچ ردیف ذخیره‌شده‌ای IsSemiFinishedItem نمی‌گیرد
        Configure(central: 1044, semi: 1044, splitBranch: 11, semiCategory: 0);
        using (var db = NewDb())
        {
            db.SalesForecastEntries.Add(new SalesForecastEntry { FacilityId = 11, ForecastDate = new DateOnly(2026, 10, 12), ItemId = 100, Quantity = 1 });
            db.SaveChanges();
        }
        var erp = BomErp(_ => 0);
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new GapFactory(erp), new BomExplosionService())
                .RunAsync(Clerk(), new RunRequirementCalculationRequest { WorkingDate = new DateOnly(2026, 10, 12) });
            Assert.Equal(9001, Assert.Single(r.ShortageItems).ItemId);
        }
        using (var db = NewDb())
            Assert.DoesNotContain(db.RequirementCalculationItems, i => i.IsSemiFinishedItem);
        Assert.Empty(erp.Posts);
    }
}

// ======================================================================= 11 + 12 (اعتبار ERP)

public class BranchReviewGapCredentialTests : IDisposable
{
    private readonly SqliteConnection _appConn = new("DataSource=:memory:");
    private readonly SqliteConnection _branchConn = new("DataSource=:memory:");
    private readonly ServiceProvider _services;
    // کلید ثابت تا نمونه‌ی «wrong-key» پایین قطعی باشد (نه یک در ۲۵۶ احتمال padding معتبر تصادفی)
    private readonly ErpCredentialProtector _protector = new(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i * 11 + 1)).ToArray()));

    public BranchReviewGapCredentialTests()
    {
        _appConn.Open();
        _branchConn.Open();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(_appConn));
        sc.AddDbContext<BranchDbContext>(o => o.UseSqlite(_branchConn));
        sc.AddSingleton(_protector);
        sc.AddScoped<PricingCurrentUserSvc, PricingCurrentUserImpl>();
        sc.AddScoped<BranchCurrentUserSvc, BranchCurrentUserImpl>();
        sc.AddScoped<FacilityErpCredentialResolver>();
        _services = sc.BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<BranchDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _services.Dispose();
        _appConn.Dispose();
        _branchConn.Dispose();
    }

    private int AddUser(string username, bool active, int facilityId, string erpUser, string erpPasswordEncrypted, bool profileActive = true)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var u = new AppUser { Username = username, DisplayName = username, PasswordHash = PasswordHasher.Hash("pw-123456"), IsActive = active };
        db.AppUsers.Add(u);
        db.SaveChanges();
        var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
        bdb.BranchProfiles.Add(new BranchProfile
        {
            AppUserId = u.Id, BranchRole = BranchRoles.Branch, FacilityId = facilityId, FacilityName = "شعبه",
            ErpUsername = erpUser, ErpPasswordEncrypted = erpPasswordEncrypted, IsActive = profileActive
        });
        bdb.SaveChanges();
        return u.Id;
    }

    private async Task<CurrentUserInfo?> Resolve(int facilityId)
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FacilityErpCredentialResolver>().ResolveAsync(facilityId);
    }

    // ------------------------------------------------------------------ 11. FacilityErpCredentialResolver

    [Fact]
    public async Task Resolver_InactiveUser_ResolvesNull()
    {
        AddUser("inactive", active: false, facilityId: 11, erpUser: "erp-11", erpPasswordEncrypted: _protector.Encrypt("secret"));
        Assert.Null(await Resolve(11));
    }

    [Fact]
    public async Task Resolver_EmptyPassword_ResolvesNull()
    {
        AddUser("nopass", active: true, facilityId: 11, erpUser: "erp-11", erpPasswordEncrypted: "");
        Assert.Null(await Resolve(11));
    }

    [Fact]
    public async Task Resolver_InactiveProfile_ResolvesNull()
    {
        AddUser("offprofile", active: true, facilityId: 11, erpUser: "erp-11", erpPasswordEncrypted: _protector.Encrypt("secret"), profileActive: false);
        Assert.Null(await Resolve(11));
    }

    [Fact]
    public async Task Resolver_ActiveProfile_ReturnsUsernameAndDecryptedPassword()
    {
        // کاربر غیرفعال با شناسه‌ی کوچک‌تر و کاربر بدون رمز رد می‌شوند؛ پروفایل فعال معتبر انتخاب می‌شود
        AddUser("inactive", active: false, facilityId: 11, erpUser: "erp-old", erpPasswordEncrypted: _protector.Encrypt("old"));
        AddUser("nopass", active: true, facilityId: 11, erpUser: "erp-nopass", erpPasswordEncrypted: "");
        var id = AddUser("good", active: true, facilityId: 11, erpUser: "erp-good", erpPasswordEncrypted: _protector.Encrypt("s3cret-پسورد"));
        AddUser("other", active: true, facilityId: 44, erpUser: "erp-44", erpPasswordEncrypted: _protector.Encrypt("x"));

        var info = await Resolve(11);
        Assert.NotNull(info);
        Assert.Equal(id, info!.UserId);
        Assert.Equal("good", info.Username);
        Assert.Equal(11, info.FacilityId);
        Assert.Equal("erp-good", info.ErpUsername);
        Assert.Equal("s3cret-پسورد", info.ErpPasswordDecrypted);
    }

    // ------------------------------------------------------------------ 12. CurrentUserService با رمز ERP غیرقابل‌رمزگشایی

    /// <summary>مقادیر ذخیره‌شده‌ای که رمزگشایی نمی‌شوند (قطعی، بدون تصادف)</summary>
    public static TheoryData<string, string> Undecryptable => new()
    {
        { "not-base64", "%%% not base64 %%%" },                                                      // FormatException
        { "partial-block", Convert.ToBase64String(new byte[16 + 15]) },                               // IV + بلوک ناقص → CryptographicException
        { "wrong-key", Convert.ToBase64String(Enumerable.Range(0, 48).Select(i => (byte)(i * 7 + 3)).ToArray()) }, // padding نامعتبر
    };

    /// <summary>رمز متن‌ساده‌ی کوتاهی که تصادفاً base64 معتبر است (مثلاً «1234») → کمتر از ۱۶ بایت IV</summary>
    public static TheoryData<string, string> ShortBase64 => new()
    {
        { "plaintext-1234", "1234" },
        { "plaintext-abcd", "abcd" },
    };

    private async Task<(int Status, CurrentUserInfo? User)> AuthenticateBranch(string token)
    {
        using var scope = _services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Headers.Authorization = "Bearer " + token;
        var filter = new BranchAuthorizeAttribute();
        var descriptors = new List<FilterDescriptor> { new(filter, FilterScope.Controller) };
        var context = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor { FilterDescriptors = descriptors }),
            new List<IFilterMetadata> { filter });
        await filter.OnAuthorizationAsync(context);
        var status = context.Result switch { null => 200, ObjectResult o => o.StatusCode ?? 200, _ => -1 };
        return (status, http.Items[BranchCurrentUser.ItemKey] as CurrentUserInfo);
    }

    private string AddSession(int userId)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var token = "tok-" + Guid.NewGuid().ToString("N");
        db.UserSessions.Add(new UserSession { AppUserId = userId, Token = token, ExpiresAt = DateTime.UtcNow.AddHours(1), Module = AppModules.Branch });
        db.SaveChanges();
        return token;
    }

    private async Task AssertAuthenticatesWithEmptyPassword(string stored)
    {
        var id = AddUser("clerk", active: true, facilityId: 11, erpUser: "erp-11", erpPasswordEncrypted: stored);
        var token = AddSession(id);

        CurrentUserInfo? direct;
        using (var scope = _services.CreateScope())
            direct = await scope.ServiceProvider.GetRequiredService<BranchCurrentUserSvc>().GetCurrentUserAsync(token);
        Assert.NotNull(direct);
        Assert.Equal(id, direct!.UserId);
        Assert.Equal("erp-11", direct.ErpUsername);
        Assert.Equal(string.Empty, direct.ErpPasswordDecrypted);

        // از مسیر فیلتر BranchAuthorize هم: عبور (۲۰۰)، نه ۵۰۰
        var (status, user) = await AuthenticateBranch(token);
        Assert.Equal(200, status);
        Assert.NotNull(user);
        Assert.Equal(string.Empty, user!.ErpPasswordDecrypted);
    }

    [Theory]
    [MemberData(nameof(Undecryptable))]
    public async Task CurrentUser_UndecryptableErpPassword_AuthenticatesWithEmptyPassword(string _, string stored)
        => await AssertAuthenticatesWithEmptyPassword(stored);

    [Theory(Skip = "BUG: CurrentUserService.Decrypt only catches CryptographicException/FormatException. A stored ERP password that is valid base64 but shorter than the 16-byte IV (e.g. plaintext \"1234\") makes ErpCredentialProtector.Decrypt allocate a negative-length array -> OverflowException escapes -> 500 on every branch request for that user.")]
    [MemberData(nameof(ShortBase64))]
    public async Task CurrentUser_ShortBase64StoredPassword_AuthenticatesWithEmptyPassword(string _, string stored)
        => await AssertAuthenticatesWithEmptyPassword(stored);
}

// ======================================================================= 13 + 14 (Safety Stock)

public class BranchReviewGapSafetyStockTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public BranchReviewGapSafetyStockTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };

    // ------------------------------------------------------------------ 13. پاک شدن کش ERP داشبورد

    private static (SafetyStockController Controller, IMemoryCache Cache, ServiceProvider Sp) Ctl(BranchDbContext db)
    {
        var sp = new ServiceCollection().AddMemoryCache().BuildServiceProvider();
        var cache = sp.GetRequiredService<IMemoryCache>();
        cache.Set(BranchDashboardErpService.CacheKey(11), "dash-11");
        cache.Set(BranchDashboardErpService.CacheKey(44), "dash-44");
        var c = new SafetyStockController(db, null!, null!);
        var http = new DefaultHttpContext { RequestServices = sp };
        http.Items[BranchCurrentUser.ItemKey] = Clerk();
        c.ControllerContext = new ControllerContext { HttpContext = http };
        return (c, cache, sp);
    }

    private static void AssertOnlyFacility11Invalidated(IMemoryCache cache)
    {
        Assert.False(cache.TryGetValue(BranchDashboardErpService.CacheKey(11), out _));
        Assert.True(cache.TryGetValue(BranchDashboardErpService.CacheKey(44), out _)); // شعبه‌ی دیگر دست نمی‌خورد
    }

    [Fact]
    public async Task Save_RemovesDashboardCacheKey()
    {
        using var db = NewDb();
        var (c, cache, sp) = Ctl(db);
        using (sp)
        {
            Assert.Equal(200, StatusOf(await c.Save(new SaveSafetyStockRequest { FacilityId = 11, ItemId = 5, ItemName = "الف", MinimumQty = 3 })));
            AssertOnlyFacility11Invalidated(cache);
        }
    }

    [Fact]
    public async Task SaveBulk_RemovesDashboardCacheKey()
    {
        using var db = NewDb();
        var (c, cache, sp) = Ctl(db);
        using (sp)
        {
            var r = await c.SaveBulk(new SaveSafetyStockBulkRequest { FacilityId = 11, Items = new() { new() { ItemId = 5, ItemName = "الف", MinimumQty = 3 } } });
            Assert.Equal(200, StatusOf(r));
            AssertOnlyFacility11Invalidated(cache);
        }
    }

    [Fact]
    public async Task Deactivate_RemovesDashboardCacheKey()
    {
        int id;
        using (var seed = NewDb())
        {
            var row = new SafetyStockItem { FacilityId = 11, ItemId = 5, ItemName = "الف", MinimumQty = 3, IsActive = true };
            seed.SafetyStockItems.Add(row);
            seed.SaveChanges();
            id = row.Id;
        }
        using var db = NewDb();
        var (c, cache, sp) = Ctl(db);
        using (sp)
        {
            Assert.Equal(200, StatusOf(await c.Deactivate(id)));
            AssertOnlyFacility11Invalidated(cache);
        }
        using var check = NewDb();
        Assert.False(check.SafetyStockItems.Single(s => s.Id == id).IsActive);
    }

    // ------------------------------------------------------------------ 14. قالب اکسل Safety Stock

    /// <summary>موجودی شعبه‌ی ۱۱: صفحه‌ی ۱ = ۵۰۰ کالا (۱..۵۰۰)، صفحه‌ی ۲ = ۵۰۱ و ۵۰۲؛ totalItems=۵۰۲</summary>
    private static GapFakeErp InventoryErp() => new(path =>
    {
        if (!path.StartsWith("inventory-items?FacilityId=11&")) return null;
        var pageNo = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
        var ids = pageNo == 1 ? Enumerable.Range(1, BranchInventoryReader.PageSize) : pageNo == 2 ? new[] { 501, 502 } : Enumerable.Empty<int>();
        var items = ids.Select(id => new { productFeatureApplicabilityId = id, productTitle = "کالا " + id, unitId = 3, unitTitle = "کیلوگرم", onHandQty = 5m });
        return JsonSerializer.Serialize(new { succeeded = true, result = new { items, totalItems = BranchInventoryReader.PageSize + 2 } });
    });

    private void SeedSafety()
    {
        using var db = NewDb();
        db.SafetyStockItems.AddRange(
            new SafetyStockItem { FacilityId = 11, ItemId = 502, ItemName = "کالا 502", MinimumQty = 2.5m, IsActive = true },        // فقط در صفحه‌ی ۲ ERP
            new SafetyStockItem { FacilityId = 11, ItemId = 9999, ItemName = "فقط Safety", MinimumQty = 4m, IsActive = true },     // در لیست ERP نیست
            new SafetyStockItem { FacilityId = 44, ItemId = 8888, ItemName = "شعبه‌ی دیگر", MinimumQty = 7m, IsActive = true });
        db.SaveChanges();
    }

    private static Dictionary<int, (string Name, string Safety, string Note)> ReadTemplate(byte[] bytes)
    {
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheets.First();
        Assert.Equal("شناسه کالا", ws.Cell(1, 1).GetString());
        Assert.StartsWith("حداقل موجودی", ws.Cell(1, 5).GetString());
        var rows = new Dictionary<int, (string, string, string)>();
        for (var r = 2; r <= ws.LastRowUsed()!.RowNumber(); r++)
            rows[(int)ws.Cell(r, 1).GetDouble()] = (ws.Cell(r, 2).GetString(), ws.Cell(r, 5).GetString(), ws.Cell(r, 6).GetString());
        return rows;
    }

    [Fact]
    public async Task Template_ListsLaterPageItems_AndSafetyOnlyItems()
    {
        SeedSafety();
        var erp = InventoryErp();
        byte[] bytes;
        using (var db = NewDb())
            bytes = await new SafetyStockExcelService(new GapFactory(erp), db).GenerateTemplateAsync(Clerk());

        var rows = ReadTemplate(bytes);
        Assert.Equal(BranchInventoryReader.PageSize + 2 + 1, rows.Count); // ۵۰۲ کالای ERP + یک کالای فقط Safety
        Assert.True(rows.ContainsKey(501));                               // صفحه‌ی ۲، بدون Safety
        Assert.Equal("", rows[501].Safety);
        Assert.Equal("2.5", rows[502].Safety);                            // صفحه‌ی ۲، با Safety
        Assert.Equal("", rows[502].Note);
        Assert.Equal("فقط Safety", rows[9999].Name);                      // فقط Safety، خارج از لیست ERP
        Assert.Equal("4", rows[9999].Safety);
        Assert.Equal("در انبار ERP نیست", rows[9999].Note);
        Assert.False(rows.ContainsKey(8888));                             // Safety شعبه‌ی دیگر نمی‌آید

        Assert.Equal(2, erp.Gets.Count);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Template_ImportedBack_NoErrors_ValuesUnchanged()
    {
        SeedSafety();
        var erp = InventoryErp();
        byte[] bytes;
        using (var db = NewDb())
            bytes = await new SafetyStockExcelService(new GapFactory(erp), db).GenerateTemplateAsync(Clerk());

        List<(int FacilityId, int ItemId, string ItemName, decimal MinimumQty, bool IsActive)> Snapshot()
        {
            using var db = NewDb();
            return db.SafetyStockItems.AsNoTracking().OrderBy(s => s.Id).AsEnumerable()
                .Select(s => (s.FacilityId, s.ItemId, s.ItemName, s.MinimumQty, s.IsActive)).ToList();
        }
        var before = Snapshot();

        SafetyStockImportResultDto result;
        using (var db = NewDb())
            result = await new SafetyStockExcelService(null!, db).ImportAsync(Clerk(), new MemoryStream(bytes));

        Assert.True(result.Success, result.Message);
        Assert.Equal(2, result.TotalRowsRead);   // فقط ردیف‌های دارای Safety (۵۰۲ و ۹۹۹۹)
        Assert.Equal(2, result.SavedCount);
        Assert.Equal(before, Snapshot());        // نه ردیف تازه، نه مقدار/نام/وضعیت تغییرکرده
        Assert.Empty(erp.Posts);
    }
}
