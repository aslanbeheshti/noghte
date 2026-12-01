using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// محدوده‌ی شعبه در APIهای شعبه: کاربر شعبه فقط شعبه‌ی خودش؛ ادمین کل طبق HasAllFacilityAccess / AdminFacilityAccesses؛ بقیه 403.
/// </summary>
public class FacilityScopeTests : IDisposable
{
    private readonly SqliteConnection _appConn = new("DataSource=:memory:");
    private readonly SqliteConnection _branchConn = new("DataSource=:memory:");
    private readonly ServiceProvider _services;

    public FacilityScopeTests()
    {
        _appConn.Open();
        _branchConn.Open();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(_appConn));
        sc.AddDbContext<BranchDbContext>(o => o.UseSqlite(_branchConn));
        sc.AddSingleton(new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        sc.AddScoped<ICurrentUserService, NSSemroonBranchApp.Infrastructure.Auth.CurrentUserService>();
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

    private static CurrentUserInfo Clerk(int facility) => new() { UserId = 1, FacilityId = facility, Role = BranchRoles.Branch };
    private static CurrentUserInfo Admin(bool all, params int[] allowed) => new() { UserId = 2, FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = all, AllowedFacilityIds = allowed };

    private static async Task<int> RunScope(CurrentUserInfo? user, Dictionary<string, object?> args)
    {
        var http = new DefaultHttpContext();
        if (user != null) http.Items[BranchCurrentUser.ItemKey] = user;
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var ctx = new ActionExecutingContext(actionContext, new List<IFilterMetadata>(), args!, controller: new object());
        var ran = false;
        await new FacilityScopeAttribute().OnActionExecutionAsync(ctx, () =>
        {
            ran = true;
            return Task.FromResult(new ActionExecutedContext(actionContext, new List<IFilterMetadata>(), new object()));
        });
        if (ctx.Result is ObjectResult o) return o.StatusCode ?? 200;
        return ran ? 200 : -1;
    }

    [Fact]
    public void CanAccessFacility_Rule()
    {
        Assert.True(Clerk(11).CanAccessFacility(11));
        Assert.False(Clerk(11).CanAccessFacility(44));
        Assert.False(Clerk(11).CanAccessFacility(0));
        Assert.True(Admin(true).CanAccessFacility(44));
        Assert.True(Admin(false, 11).CanAccessFacility(11));
        Assert.False(Admin(false, 11).CanAccessFacility(44));
        Assert.True(Admin(false).CanAccessFacility(0)); // شعبه‌ی خودش (ادمین کل = 0)
        // کاربر شعبه با فیلد دسترسی‌کامل (نباید پیش بیاید) هم فقط شعبه‌ی خودش
        Assert.False(new CurrentUserInfo { FacilityId = 11, Role = BranchRoles.Branch, HasAllFacilityAccess = true }.CanAccessFacility(44));
    }

    [Fact]
    public async Task Filter_QueryBodyAndCsv_ForBranchUser()
    {
        Assert.Equal(200, await RunScope(Clerk(11), new() { ["facilityId"] = 11, ["date"] = new DateOnly(2026, 10, 1) }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["facilityId"] = 44 }));
        Assert.Equal(200, await RunScope(Clerk(11), new() { ["request"] = new SaveSafetyStockRequest { FacilityId = 11, ItemId = 5 } }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["request"] = new SaveSafetyStockRequest { FacilityId = 44, ItemId = 5 } }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["request"] = new SaveSalesForecastRequest { FacilityId = 44 } }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["request"] = new SaveInventoryCountRequest { FacilityId = 44 } }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["request"] = new SaveMonthlyCountRequest { FacilityId = 44 } }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["facilityIds"] = "11,44" }));
        Assert.Equal(200, await RunScope(Clerk(11), new() { ["id"] = 77 })); // شناسه‌ی ردیف، نه شعبه
        Assert.Equal(403, await RunScope(null, new() { ["facilityId"] = 11 }));
    }

    [Fact]
    public async Task InventoryCountClasses_RejectsOtherFacilitiesFromQueryAndBody()
    {
        Assert.Equal(200, await RunScope(Clerk(11), new() { ["facilityId"] = 11 }));
        Assert.Equal(403, await RunScope(Clerk(11), new() { ["facilityId"] = 44 }));
        Assert.Equal(403, await RunScope(Admin(false, 11), new() { ["facilityId"] = 44 }));
        Assert.Equal(403, await RunScope(Admin(false, 11), new() { ["request"] = new SaveInventoryCountClassesRequest { FacilityId = 44 } }));
    }

    [Fact]
    public async Task Filter_SuperAdmin_PerFacilityAccess()
    {
        Assert.Equal(200, await RunScope(Admin(true), new() { ["facilityId"] = 44 }));
        Assert.Equal(200, await RunScope(Admin(true), new() { ["facilityIds"] = "11,44,1044" }));
        Assert.Equal(200, await RunScope(Admin(false, 11), new() { ["facilityId"] = 11 }));
        Assert.Equal(403, await RunScope(Admin(false, 11), new() { ["facilityId"] = 44 }));
        Assert.Equal(403, await RunScope(Admin(false, 11), new() { ["facilityIds"] = "11,44" }));
        Assert.Equal(200, await RunScope(Admin(false, 11, 44), new() { ["facilityIds"] = "11, 44" }));
    }

    [Fact]
    public async Task CurrentUser_LoadsFacilityAccess_FromProfile()
    {
        int limitedId, allId;
        string limitedToken, allToken;
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            var a = new AppUser { Username = "limited", PasswordHash = "x", IsActive = true };
            var b = new AppUser { Username = "all", PasswordHash = "x", IsActive = true };
            db.AppUsers.AddRange(a, b);
            db.SaveChanges();
            limitedId = a.Id; allId = b.Id;
            bdb.BranchProfiles.Add(new BranchProfile { AppUserId = a.Id, BranchRole = BranchRoles.SuperAdmin, FacilityId = 0, ErpPasswordEncrypted = "", HasAllFacilityAccess = false, IsActive = true });
            bdb.BranchProfiles.Add(new BranchProfile { AppUserId = b.Id, BranchRole = BranchRoles.SuperAdmin, FacilityId = 0, ErpPasswordEncrypted = "", HasAllFacilityAccess = true, IsActive = true });
            bdb.AdminFacilityAccesses.Add(new AdminFacilityAccess { AppUserId = a.Id, FacilityId = 11 });
            bdb.SaveChanges();
            limitedToken = await AuthService.CreateSessionAsync(db, a.Id, AppModules.Branch, null);
            allToken = await AuthService.CreateSessionAsync(db, b.Id, AppModules.Branch, null);
        }
        using (var scope = _services.CreateScope())
        {
            var limited = await scope.ServiceProvider.GetRequiredService<ICurrentUserService>().GetCurrentUserAsync(limitedToken);
            Assert.False(limited!.HasAllFacilityAccess);
            Assert.Equal(new[] { 11 }, limited.AllowedFacilityIds);
            Assert.True(limited.CanAccessFacility(11));
            Assert.False(limited.CanAccessFacility(44));
        }
        using (var scope = _services.CreateScope())
        {
            var all = await scope.ServiceProvider.GetRequiredService<ICurrentUserService>().GetCurrentUserAsync(allToken);
            Assert.True(all!.HasAllFacilityAccess);
            Assert.True(all.CanAccessFacility(44));
        }
    }

    // ------------------------------------------------------------------ کنترلرها

    private static T WithUser<T>(T controller, CurrentUserInfo user) where T : ControllerBase
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer test-token";
        http.Items[BranchCurrentUser.ItemKey] = user;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };

    [Fact]
    public async Task SafetyStock_Delete_ChecksTheRowsFacility()
    {
        int id44, id11;
        using (var scope = _services.CreateScope())
        {
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            var a = new SafetyStockItem { FacilityId = 44, ItemId = 1, ItemName = "a", MinimumQty = 1, IsActive = true };
            var b = new SafetyStockItem { FacilityId = 11, ItemId = 1, ItemName = "b", MinimumQty = 1, IsActive = true };
            bdb.SafetyStockItems.AddRange(a, b);
            bdb.SaveChanges();
            id44 = a.Id; id11 = b.Id;
        }
        using (var scope = _services.CreateScope())
        {
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            var c = WithUser(new SafetyStockController(bdb, null!, null!), Clerk(11));
            Assert.Equal(403, StatusOf(await c.Deactivate(id44)));
            Assert.Equal(200, StatusOf(await c.Deactivate(id11)));
        }
        using (var scope = _services.CreateScope())
        {
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            Assert.True(bdb.SafetyStockItems.Single(x => x.Id == id44).IsActive);
            Assert.False(bdb.SafetyStockItems.Single(x => x.Id == id11).IsActive);
        }
    }

    private sealed class FakeUser : ICurrentUserService
    {
        private readonly CurrentUserInfo _u;
        public FakeUser(CurrentUserInfo u) { _u = u; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(_u);
    }

    private sealed class FakeMulti : IMultiFacilityLedgerService
    {
        public bool Ran;
        private static MultiFacilityLedgerResultDto Three() => new()
        {
            FacilityGroups = { new FacilityLedgerGroupDto { FacilityId = 11 }, new FacilityLedgerGroupDto { FacilityId = 44 }, new FacilityLedgerGroupDto { FacilityId = 1044 } }
        };
        public Task<MultiFacilityLedgerResultDto> GetAllFacilitiesDayAsync(DateOnly date) => Task.FromResult(Three());
        public Task<MultiFacilityLedgerResultDto> GetAllFacilitiesPeriodAsync(DateOnly from, DateOnly to) => Task.FromResult(Three());
        public Task<MultiFacilityLedgerResultDto> RunAllFacilitiesAsync(DateOnly date) { Ran = true; return Task.FromResult(Three()); }
    }

    private sealed class FakeShortage : IAdminShortageAggregationService
    {
        public Task<List<BranchShortageSummaryDto>> GetBranchShortagesAsync(DateOnly date)
            => Task.FromResult(new List<BranchShortageSummaryDto> { new() { FacilityId = 11 }, new() { FacilityId = 44 } });
        public Task<CombinedShortageResultDto> GetCombinedShortageAsync(List<int> facilityIds, DateOnly date) => Task.FromResult(new CombinedShortageResultDto());
        public Task<byte[]> ExportCombinedShortageExcelAsync(List<int> facilityIds, DateOnly date) => Task.FromResult(Array.Empty<byte>());
    }

    [Fact]
    public async Task AllFacilitiesViews_FilteredForLimitedAdmin_RunsNeedAllAccess()
    {
        var day = new DateOnly(2026, 10, 1);
        SalesCalculationController Sales(CurrentUserInfo u, FakeMulti m) => WithUser(new SalesCalculationController(new FakeUser(u), null!, null!, m, null!, null!), u);

        var limited = Admin(false, 11);
        var m1 = new FakeMulti();
        var r = Assert.IsType<OkObjectResult>(await Sales(limited, m1).GetAllFacilitiesDay(day));
        Assert.Equal(new[] { 11 }, ((MultiFacilityLedgerResultDto)r.Value!).FacilityGroups.Select(g => g.FacilityId));
        r = Assert.IsType<OkObjectResult>(await Sales(limited, m1).GetAllFacilitiesPeriod(day, day));
        Assert.Equal(new[] { 11 }, ((MultiFacilityLedgerResultDto)r.Value!).FacilityGroups.Select(g => g.FacilityId));
        Assert.Equal(403, StatusOf(await Sales(limited, m1).RunAllFacilities(day)));
        Assert.False(m1.Ran);
        Assert.Equal(403, StatusOf(await Sales(limited, m1).RunSnapshotManual()));
        Assert.Equal(403, StatusOf(await Sales(limited, m1).ReconcileSnapshotForDate(day)));

        var m2 = new FakeMulti();
        r = Assert.IsType<OkObjectResult>(await Sales(Admin(true), m2).GetAllFacilitiesDay(day));
        Assert.Equal(3, ((MultiFacilityLedgerResultDto)r.Value!).FacilityGroups.Count);
        Assert.Equal(200, StatusOf(await Sales(Admin(true), m2).RunAllFacilities(day)));
        Assert.True(m2.Ran);

        var shortage = WithUser(new AdminShortageController(new FakeUser(limited), new FakeShortage()), limited);
        var br = Assert.IsType<OkObjectResult>(await shortage.GetBranchShortages(day));
        Assert.Equal(new[] { 11 }, ((List<BranchShortageSummaryDto>)br.Value!).Select(b => b.FacilityId));
    }
}
