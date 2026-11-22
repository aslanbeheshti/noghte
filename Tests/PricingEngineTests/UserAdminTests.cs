using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Users;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;
using BranchCurrentUserSvc = NSSemroonBranchApp.Application.Interfaces.ICurrentUserService;
using BranchCurrentUserImpl = NSSemroonBranchApp.Infrastructure.Auth.CurrentUserService;

namespace PricingEngineTests;

/// <summary>
/// صفحه‌ی مشترک کاربران (/api/admin/users): قاعده‌ی اجازه (بدون ارتقای دسترسی)، نگهبان آخرین ادمین،
/// افزودن دسترسی ماژول دیگر به کاربر موجود، باطل شدن نشست‌های همان ماژول، و رمز ERP فقط نوشتنی.
/// </summary>
public class UserAdminTests : IDisposable
{
    private const string Pass = "correct-horse-1";
    private readonly SqliteConnection _appConn = new("DataSource=:memory:");
    private readonly SqliteConnection _branchConn = new("DataSource=:memory:");
    private readonly ServiceProvider _services;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());

    public UserAdminTests()
    {
        _appConn.Open();
        _branchConn.Open();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(_appConn));
        sc.AddDbContext<BranchDbContext>(o => o.UseSqlite(_branchConn));
        sc.AddSingleton(_protector);
        sc.AddScoped<IAuthService, AuthService>();
        sc.AddScoped<ICurrentUserService, NSShemroonPricingApp.Infrastructure.Auth.CurrentUserService>();
        sc.AddScoped<BranchCurrentUserSvc, BranchCurrentUserImpl>();
        sc.AddScoped<UserAdminService>();
        _services = sc.BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<BranchDbContext>().Database.EnsureCreated();
        FacilityIds.Configure(new FacilitySettings
        {
            CentralWarehouseFacilityId = 1044,
            SemiFinishedWarehouseFacilityId = 1044,
            List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
        });
    }

    public void Dispose()
    {
        _services.Dispose();
        _appConn.Dispose();
        _branchConn.Dispose();
    }

    // ------------------------------------------------------------------ helpers

    private int AddUser(string username, string? pricingRole, BranchProfile? profile = null, bool active = true, int[]? allowed = null)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var u = new AppUser { Username = username, DisplayName = username, PasswordHash = PasswordHasher.Hash(Pass), PricingRole = pricingRole, IsActive = active };
        db.AppUsers.Add(u);
        db.SaveChanges();
        if (profile != null)
        {
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            profile.AppUserId = u.Id;
            bdb.BranchProfiles.Add(profile);
            foreach (var f in allowed ?? Array.Empty<int>()) bdb.AdminFacilityAccesses.Add(new AdminFacilityAccess { AppUserId = u.Id, FacilityId = f });
            bdb.SaveChanges();
        }
        return u.Id;
    }

    private BranchProfile Clerk(int facilityId, string erpPass = "erp-secret-pass") => new()
    {
        BranchRole = BranchRoles.Branch, FacilityId = facilityId, FacilityName = "", ErpUsername = "erp-" + facilityId,
        ErpPasswordEncrypted = _protector.Encrypt(erpPass), IsActive = true
    };

    private static BranchProfile SuperAdmin(bool all = true, bool active = true) => new()
    {
        BranchRole = BranchRoles.SuperAdmin, FacilityId = 0, FacilityName = "", ErpPasswordEncrypted = "", HasAllFacilityAccess = all, IsActive = active
    };

    private async Task<string> Token(string username, string module)
    {
        using var scope = _services.CreateScope();
        var r = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(username, Pass, module);
        Assert.True(r.Success, username + "/" + module + ": " + r.ErrorMessage);
        return r.Token!;
    }

    private async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = _services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    private Task<UserAdminResult> Svc(Func<UserAdminService, Task<UserAdminResult>> work)
        => InScope(sp => work(sp.GetRequiredService<UserAdminService>()));

    /// <summary>فراخوان واقعی: اجازه‌ها از دیتابیس (همان LoadRightsAsync فیلتر)</summary>
    private async Task<UserAdminCaller> Caller(int userId, string module = AppModules.Pricing, string? token = null)
        => new(userId, module, token, await InScope(sp => UserAdminAuthorizeAttribute.LoadRightsAsync(sp, userId)));

    private async Task<int> RunFilter(IAsyncAuthorizationFilter filter, string? token)
    {
        using var scope = _services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (token != null) http.Request.Headers.Authorization = "Bearer " + token;
        var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata> { filter });
        await filter.OnAuthorizationAsync(context);
        return context.Result switch { null => 200, ObjectResult o => o.StatusCode ?? 200, _ => -1 };
    }

    private async Task<bool> IsRevoked(string token)
        => await InScope(async sp => await sp.GetRequiredService<AppDbContext>().UserSessions.Where(s => s.Token == token).Select(s => s.IsRevoked).SingleAsync());

    // ------------------------------------------------------------------ قاعده‌ی اجازه

    [Fact]
    public void Rights_PricingAdminManagesPricing_AllAccessSuperAdminManagesBranch_NobodyElse()
    {
        AppUser U(string? role, bool active = true) => new() { PricingRole = role, IsActive = active };
        var pa = UserAdminRights.Of(U(Roles.Admin), null);
        Assert.True(pa.CanManagePricing); Assert.False(pa.CanManageBranch);
        var sa = UserAdminRights.Of(U(null), SuperAdmin());
        Assert.False(sa.CanManagePricing); Assert.True(sa.CanManageBranch);
        Assert.False(UserAdminRights.Of(U(null), SuperAdmin(all: false)).CanOpenPage);      // ادمین کل محدود
        Assert.False(UserAdminRights.Of(U(Roles.Finance), Clerk(11)).CanOpenPage);
        Assert.False(UserAdminRights.Of(U(Roles.Admin, active: false), SuperAdmin()).CanOpenPage);
        Assert.False(UserAdminRights.Of(U(null), SuperAdmin(active: false)).CanOpenPage);
        // حساب کاربر با هر دو ماژول فقط با هر دو اجازه
        Assert.False(pa.CoversAccount(true, true));
        Assert.True(pa.CoversAccount(true, false));
        Assert.True(sa.CoversAccount(false, true));
        Assert.True(sa.CoversAccount(false, false));
    }

    [Fact]
    public async Task Authorize_AcceptsBothModules_RejectsOthersAndImpersonation()
    {
        AddUser("pa", Roles.Admin);
        AddUser("sa", null, SuperAdmin());
        AddUser("limited", null, SuperAdmin(all: false), allowed: new[] { 11 });
        AddUser("fin", Roles.Finance, Clerk(11));
        var filter = new UserAdminAuthorizeAttribute();

        Assert.Equal(200, await RunFilter(filter, await Token("pa", AppModules.Pricing)));
        Assert.Equal(200, await RunFilter(filter, await Token("sa", AppModules.Branch)));
        Assert.Equal(403, await RunFilter(filter, await Token("limited", AppModules.Branch)));
        Assert.Equal(403, await RunFilter(filter, await Token("fin", AppModules.Pricing)));
        Assert.Equal(403, await RunFilter(filter, await Token("fin", AppModules.Branch)));
        Assert.Equal(401, await RunFilter(filter, null));

        // نشست «به‌جای کاربر» (حتی اگر کاربر مقصد ادمین باشد) هرگز
        var saId = await InScope(sp => sp.GetRequiredService<AppDbContext>().AppUsers.Where(u => u.Username == "sa").Select(u => u.Id).SingleAsync());
        var imp = await InScope(sp => AuthService.CreateSessionAsync(sp.GetRequiredService<AppDbContext>(), saId, AppModules.Branch, impersonatorUserId: 999));
        Assert.Equal(403, await RunFilter(filter, imp));
    }

    [Fact]
    public async Task Me_ReportsCanManageUsers()
    {
        AddUser("pa", Roles.Admin);
        AddUser("fin", Roles.Finance);
        var me = await InScope(sp => sp.GetRequiredService<IAuthService>().DescribeSessionAsync(Token("pa", AppModules.Pricing).Result));
        Assert.True(me!.CanManageUsers);
        var fin = await InScope(sp => sp.GetRequiredService<IAuthService>().DescribeSessionAsync(Token("fin", AppModules.Pricing).Result));
        Assert.False(fin!.CanManageUsers);
    }

    [Fact]
    public async Task EachAdmin_ChangesOnlyItsOwnModule_NoSelfEscalation()
    {
        var pa = AddUser("pa", Roles.Admin);
        var sa = AddUser("sa", null, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11));
        var viewer = AddUser("viewer", Roles.Viewer);

        // ادمین کل شعبه به کسی (از جمله خودش) نقش قیمت‌گذاری نمی‌دهد
        Assert.Equal(403, (await Svc(async s => await s.SetPricingAsync(await Caller(sa, AppModules.Branch), sa, new PricingAccessRequest { Role = Roles.Admin }))).Status);
        Assert.Equal(403, (await Svc(async s => await s.SetPricingAsync(await Caller(sa, AppModules.Branch), clerk, new PricingAccessRequest { Role = Roles.Viewer }))).Status);
        // مدیر قیمت‌گذاری پروفایل شعبه (و ادمین کل) نمی‌سازد
        Assert.Equal(403, (await Svc(async s => await s.SetBranchAsync(await Caller(pa), pa, new BranchAccessRequest { Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true }))).Status);
        // ساخت کاربر با ماژولی که در اختیار فراخوان نیست
        Assert.Equal(403, (await Svc(async s => await s.CreateAsync(await Caller(pa), new CreateAdminUserRequest { Username = "newx1", Password = Pass, Branch = new BranchAccessRequest { FacilityId = 11 } }))).Status);
        Assert.Equal(403, (await Svc(async s => await s.CreateAsync(await Caller(sa, AppModules.Branch), new CreateAdminUserRequest { Username = "newx2", Password = Pass, PricingRole = Roles.Viewer }))).Status);

        // رمز کاربری که ماژول دیگری دارد: تصاحب حساب → 403
        Assert.Equal(403, (await Svc(async s => await s.UpdateAccountAsync(await Caller(pa), clerk, new UpdateAccountRequest { IsActive = true, NewPassword = "new-pass-123" }))).Status);
        Assert.Equal(403, (await Svc(async s => await s.UpdateAccountAsync(await Caller(sa, AppModules.Branch), viewer, new UpdateAccountRequest { IsActive = true, NewPassword = "new-pass-123" }))).Status);
        // ... ولی کاربر همان ماژول مجاز است
        Assert.True((await Svc(async s => await s.UpdateAccountAsync(await Caller(pa), viewer, new UpdateAccountRequest { DisplayName = "V", IsActive = true, NewPassword = "new-pass-123" }))).Ok);
        Assert.True((await Svc(async s => await s.UpdateAccountAsync(await Caller(sa, AppModules.Branch), clerk, new UpdateAccountRequest { DisplayName = "C", IsActive = true }))).Ok);
    }

    [Fact]
    public async Task AddBranchToPricingUser_AndPricingToBranchUser()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var viewer = AddUser("viewer", Roles.Viewer);
        var clerk = AddUser("clerk", null, Clerk(44));
        var caller = await Caller(boss);

        var r1 = await Svc(s => s.SetBranchAsync(caller, viewer, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-v", ErpPassword = "erp-v-pass" }));
        Assert.True(r1.Ok, r1.Message);
        var r2 = await Svc(s => s.SetPricingAsync(caller, clerk, new PricingAccessRequest { Role = Roles.Warehouse }));
        Assert.True(r2.Ok, r2.Message);

        await Token("viewer", AppModules.Branch);
        await Token("clerk", AppModules.Pricing);
        var v = (AdminUserDto)r1.Data!;
        Assert.Equal("انبار شعبه تجریش", v.Branch!.FacilityName);
        Assert.Equal(Roles.Viewer, v.PricingRole);
    }

    [Fact]
    public async Task Guards_SelfAndLastAdmins()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var caller = await Caller(boss);

        // خودش: غیرفعال کردن، برداشتن مدیر قیمت‌گذاری یا ادمین کل همه‌ی شعب
        Assert.Equal(400, (await Svc(s => s.UpdateAccountAsync(caller, boss, new UpdateAccountRequest { IsActive = false }))).Status);
        Assert.Equal(400, (await Svc(s => s.SetPricingAsync(caller, boss, new PricingAccessRequest { Role = Roles.Viewer }))).Status);
        Assert.Equal(400, (await Svc(s => s.SetBranchAsync(caller, boss, new BranchAccessRequest { Enabled = false }))).Status);
        Assert.Equal(400, (await Svc(s => s.SetBranchAsync(caller, boss, new BranchAccessRequest { Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = false }))).Status);

        // آخرین ادمین‌ها (فراخوانی با اجازه که خودش جزو آن‌ها حساب نمی‌شود)
        var outsider = new UserAdminCaller(9999, AppModules.Branch, null, new UserAdminRights { CanManagePricing = true, CanManageBranch = true });
        Assert.Contains("حداقل یک مدیر", (await Svc(s => s.SetPricingAsync(outsider, boss, new PricingAccessRequest { Role = null }))).Message);
        Assert.Contains("حداقل یک ادمین کل", (await Svc(s => s.SetBranchAsync(outsider, boss, new BranchAccessRequest { Enabled = false }))).Message);
        Assert.Contains("حداقل یک ادمین کل", (await Svc(s => s.SetBranchAsync(outsider, boss, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11 }))).Message);
        Assert.Equal(400, (await Svc(s => s.UpdateAccountAsync(outsider, boss, new UpdateAccountRequest { IsActive = false }))).Status);

        // با ادمین دوم مجاز است؛ بعد از آن boss دیگر اجازه‌ای ندارد
        var other = AddUser("other", Roles.Admin, SuperAdmin());
        var caller2 = await Caller(other);
        Assert.True((await Svc(s => s.SetPricingAsync(caller2, boss, new PricingAccessRequest { Role = Roles.Finance }))).Ok);
        Assert.True((await Svc(s => s.SetBranchAsync(caller2, boss, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11 }))).Ok);
        Assert.False((await Caller(boss)).Rights.CanOpenPage);
        Assert.Equal(400, (await Svc(s => s.SetBranchAsync(caller2, other, new BranchAccessRequest { Enabled = false }))).Status);
    }

    [Fact]
    public async Task AccessChange_RevokesOnlyThatModulesSessions_AndImpersonationsByTheUser()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        AddUser("both", Roles.Finance, Clerk(11));
        var both = await InScope(sp => sp.GetRequiredService<AppDbContext>().AppUsers.Where(u => u.Username == "both").Select(u => u.Id).SingleAsync());
        var caller = await Caller(boss);

        var p = await Token("both", AppModules.Pricing);
        var b = await Token("both", AppModules.Branch);
        Assert.True((await Svc(s => s.SetPricingAsync(caller, both, new PricingAccessRequest { Role = Roles.Viewer }))).Ok);
        Assert.True(await IsRevoked(p));
        Assert.False(await IsRevoked(b));

        var p2 = await Token("both", AppModules.Pricing);
        Assert.True((await Svc(s => s.SetBranchAsync(caller, both, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 44 }))).Ok);
        Assert.True(await IsRevoked(b));
        Assert.False(await IsRevoked(p2));

        // رمز جدید → همه‌ی نشست‌ها
        var b2 = await Token("both", AppModules.Branch);
        Assert.True((await Svc(s => s.UpdateAccountAsync(caller, both, new UpdateAccountRequest { IsActive = true, NewPassword = "another-pass-9" }))).Ok);
        Assert.True(await IsRevoked(p2));
        Assert.True(await IsRevoked(b2));
    }

    [Fact]
    public async Task OwnPasswordChange_KeepsCurrentSession_AndRevokesImpersonationsStarted()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11));
        var mine = await Token("boss", AppModules.Branch);
        var other = await Token("boss", AppModules.Pricing);
        var imp = await Svc(async s => await s.ImpersonateAsync(await Caller(boss, AppModules.Branch, mine), clerk));
        Assert.True(imp.Ok, imp.Message);
        var impToken = ((ImpersonationDto)imp.Data!).Token;

        Assert.True((await Svc(async s => await s.UpdateAccountAsync(await Caller(boss, AppModules.Branch, mine), boss, new UpdateAccountRequest { IsActive = true, NewPassword = "new-pass-123" }))).Ok);
        Assert.False(await IsRevoked(mine));
        Assert.True(await IsRevoked(other));
        Assert.True(await IsRevoked(impToken));
    }

    [Fact]
    public async Task ErpPassword_IsWriteOnly_EmptyKeeps_NewReplaces()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11, erpPass: "TOP-SECRET-ERP"));
        string Enc() => InScope(sp => sp.GetRequiredService<BranchDbContext>().BranchProfiles.Where(p => p.AppUserId == clerk).Select(p => p.ErpPasswordEncrypted).SingleAsync()).Result;
        var before = Enc();

        var list = await InScope(sp => sp.GetRequiredService<UserAdminService>().ListAsync());
        var json = JsonSerializer.Serialize(list);
        Assert.DoesNotContain("TOP-SECRET-ERP", json);
        Assert.DoesNotContain(before, json);
        Assert.True(list.Single(u => u.Id == clerk).Branch!.HasErpPassword);

        var caller = await Caller(boss);
        Assert.True((await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11", ErpPassword = "" }))).Ok);
        Assert.Equal(before, Enc());
        Assert.True((await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11", ErpPassword = "new-erp" }))).Ok);
        Assert.Equal("new-erp", _protector.Decrypt(Enc()));
    }

    // ------------------------------------------------------------------ اجازه‌ی «ثبت اصلاحات رسید»

    private bool ProfileCanEditReceipts(int userId)
        => InScope(sp => sp.GetRequiredService<BranchDbContext>().BranchProfiles.Where(p => p.AppUserId == userId).Select(p => p.CanEditReceipts).SingleAsync()).Result;

    private async Task<bool> MeCanEditReceipts(string token)
        => (await InScope(sp => sp.GetRequiredService<IAuthService>().DescribeSessionAsync(token)))!.CanEditReceipts;

    private async Task<bool> BranchUserCanEditReceipts(string token)
        => (await InScope(sp => sp.GetRequiredService<BranchCurrentUserSvc>().GetCurrentUserAsync(token)))!.CanEditReceipts;

    [Fact]
    public async Task CanEditReceipts_DefaultOn_ForExistingAndNewBranchUsers()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11));
        Assert.True(ProfileCanEditReceipts(clerk));
        Assert.True((await InScope(sp => sp.GetRequiredService<UserAdminService>().GetAsync(clerk)))!.Branch!.CanEditReceipts);
        Assert.True(await MeCanEditReceipts(await Token("clerk", AppModules.Branch)));

        // کاربر تازه بدون فیلد → روشن
        var created = await Svc(s => s.CreateAsync(Caller(boss).Result, new CreateAdminUserRequest
        {
            Username = "newbranch", Password = Pass, Branch = new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 44, ErpUsername = "erp-44", ErpPassword = "p" }
        }));
        Assert.True(created.Ok, created.Message);
        var newId = await InScope(sp => sp.GetRequiredService<AppDbContext>().AppUsers.Where(u => u.Username == "newbranch").Select(u => u.Id).SingleAsync());
        Assert.True(ProfileCanEditReceipts(newId));
    }

    [Fact]
    public async Task CanEditReceipts_TurnOff_RevokesSessions_MeFalse_ImpersonationTrue_AdminTrue_TurnBackOn()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11));
        var caller = await Caller(boss);
        var before = await Token("clerk", AppModules.Branch);

        var off = await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11", CanEditReceipts = false }));
        Assert.True(off.Ok, off.Message);
        Assert.False(ProfileCanEditReceipts(clerk));
        Assert.False(((AdminUserDto)off.Data!).Branch!.CanEditReceipts);
        Assert.True(await IsRevoked(before)); // تنظیم فوراً اعمال می‌شود (ورود دوباره)

        var clerkToken = await Token("clerk", AppModules.Branch);
        Assert.False(await MeCanEditReceipts(clerkToken));
        Assert.False(await BranchUserCanEditReceipts(clerkToken));

        // ادمین کل همیشه
        Assert.True(await MeCanEditReceipts(await Token("boss", AppModules.Branch)));

        // ادمین به‌جای همین شعبه → مجاز، هر تنظیمی که شعبه دارد
        var bossBranch = await Token("boss", AppModules.Branch);
        var imp = await Svc(async s => await s.ImpersonateAsync(await Caller(boss, AppModules.Branch, bossBranch), clerk));
        Assert.True(imp.Ok, imp.Message);
        var impToken = ((ImpersonationDto)imp.Data!).Token;
        Assert.True(await MeCanEditReceipts(impToken));
        var impUser = await InScope(sp => sp.GetRequiredService<BranchCurrentUserSvc>().GetCurrentUserAsync(impToken));
        Assert.True(BranchRoles.MayEditReceipts(impUser!.Role, impUser.ImpersonatorUserId != null, impUser.CanEditReceipts));

        // کلاینت قدیمی (بدون فیلد) → بدون تغییر
        Assert.True((await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11" }))).Ok);
        Assert.False(ProfileCanEditReceipts(clerk));

        // روشن کردن دوباره → بعد از ورود دوباره مجاز
        Assert.True((await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11", CanEditReceipts = true }))).Ok);
        Assert.True(ProfileCanEditReceipts(clerk));
        Assert.True(await IsRevoked(clerkToken));
        Assert.True(await MeCanEditReceipts(await Token("clerk", AppModules.Branch)));
    }

    [Fact]
    public async Task CanEditReceipts_Me_FalseForPricingSession()
    {
        AddUser("both", Roles.Finance, Clerk(11));
        Assert.False(await MeCanEditReceipts(await Token("both", AppModules.Pricing)));
        Assert.True(await MeCanEditReceipts(await Token("both", AppModules.Branch)));
    }

    [Fact]
    public async Task CanEditReceipts_SuperAdminSaveWithNull_KeepsStoredValue()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var sa = SuperAdmin();
        sa.CanEditReceipts = false;
        var other = AddUser("other", null, sa);
        var r = await Svc(async s => await s.SetBranchAsync(await Caller(boss), other, new BranchAccessRequest { Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true, CanEditReceipts = null }));
        Assert.True(r.Ok, r.Message);
        Assert.False(ProfileCanEditReceipts(other));
    }

    [Fact]
    public void Deploy_DocumentsSchemaCheckForCanEditReceipts()
    {
        var deploy = File.ReadAllText(Path.Combine(SourceRoot(), "DEPLOY.md"));
        Assert.Contains("SELECT COL_LENGTH('branch.BranchProfiles','CanEditReceipts');", deploy);
    }

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    // ------------------------------------------------------------------ «دسترسی انحراف مصرف»

    private bool ProfileCanUseVariance(int userId)
        => InScope(sp => sp.GetRequiredService<BranchDbContext>().BranchProfiles.Where(p => p.AppUserId == userId).Select(p => p.CanUseConsumptionVariance).SingleAsync()).Result;

    private async Task<bool> MeCanUseVariance(string token)
        => (await InScope(sp => sp.GetRequiredService<IAuthService>().DescribeSessionAsync(token)))!.CanUseConsumptionVariance;

    [Fact]
    public async Task CanUseConsumptionVariance_DefaultOff_TurnOn_MeAndBranchUser_AdminAlways_NullKeeps()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11));
        var caller = await Caller(boss);
        Assert.False(ProfileCanUseVariance(clerk));
        Assert.False(await MeCanUseVariance(await Token("clerk", AppModules.Branch)));
        Assert.True(await MeCanUseVariance(await Token("boss", AppModules.Branch)));   // ادمین کل همیشه
        Assert.False(await MeCanUseVariance(await Token("boss", AppModules.Pricing))); // نشست قیمت‌گذاری نه

        var on = await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11", CanUseConsumptionVariance = true }));
        Assert.True(on.Ok, on.Message);
        Assert.True(((AdminUserDto)on.Data!).Branch!.CanUseConsumptionVariance);
        Assert.True(ProfileCanUseVariance(clerk));
        var token = await Token("clerk", AppModules.Branch);
        Assert.True(await MeCanUseVariance(token));
        Assert.True((await InScope(sp => sp.GetRequiredService<BranchCurrentUserSvc>().GetCurrentUserAsync(token)))!.CanUseConsumptionVariance);

        // کلاینت قدیمی (بدون فیلد) → بدون تغییر
        Assert.True((await Svc(s => s.SetBranchAsync(caller, clerk, new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "erp-11" }))).Ok);
        Assert.True(ProfileCanUseVariance(clerk));
    }

    [Fact]
    public async Task CanEditReceipts_FalseOnInsert_IsStored()
    {
        // Sentinel: مقدار false در درج مستقیم هم ذخیره می‌شود (پیش‌فرض دیتابیس جایش را نمی‌گیرد)
        var p = Clerk(11);
        p.CanEditReceipts = false;
        var clerk = AddUser("clerk", null, p);
        Assert.False(ProfileCanEditReceipts(clerk));
    }

    [Fact]
    public async Task Validation_FacilityRoleAndModules()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var caller = await Caller(boss);
        Assert.Equal(400, (await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "nomod", Password = Pass }))).Status);
        Assert.Equal(400, (await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "badrole", Password = Pass, PricingRole = "Root" }))).Status);
        Assert.Equal(400, (await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "short", Password = "1234567", PricingRole = Roles.Viewer }))).Status);
        Assert.Equal(400, (await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "clerk0", Password = Pass, Branch = new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 0 } }))).Status);
        Assert.Equal(400, (await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "clerk9", Password = Pass, Branch = new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 999 } }))).Status);
        Assert.Equal(400, (await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "sa9", Password = Pass, Branch = new BranchAccessRequest { Role = BranchRoles.SuperAdmin, AllowedFacilityIds = { 999 } } }))).Status);

        var limited = await Svc(s => s.CreateAsync(caller, new CreateAdminUserRequest { Username = "limited", Password = Pass, Branch = new BranchAccessRequest { Role = BranchRoles.SuperAdmin, AllowedFacilityIds = { 11, 44 } } }));
        Assert.True(limited.Ok, limited.Message);
        var id = ((AdminUserDto)limited.Data!).Id;
        Assert.Equal(new[] { 11, 44 }, ((AdminUserDto)limited.Data!).Branch!.AllowedFacilityIds);
        // دسترسی همه‌ی شعب: فهرست شعب مجاز پاک می‌شود
        Assert.True((await Svc(s => s.SetBranchAsync(caller, id, new BranchAccessRequest { Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true, AllowedFacilityIds = { 11 } }))).Ok);
        Assert.Equal(0, await InScope(sp => sp.GetRequiredService<BranchDbContext>().AdminFacilityAccesses.CountAsync(a => a.AppUserId == id)));
    }

    [Fact]
    public async Task Impersonate_OnlyFromBranchSession()
    {
        var boss = AddUser("boss", Roles.Admin, SuperAdmin());
        var clerk = AddUser("clerk", null, Clerk(11));
        Assert.Equal(403, (await Svc(async s => await s.ImpersonateAsync(await Caller(boss, AppModules.Pricing), clerk))).Status);
        Assert.Equal(400, (await Svc(async s => await s.ImpersonateAsync(await Caller(boss, AppModules.Branch), boss))).Status);
        var ok = await Svc(async s => await s.ImpersonateAsync(await Caller(boss, AppModules.Branch), clerk));
        Assert.True(ok.Ok);
        Assert.Equal(11, ((ImpersonationDto)ok.Data!).FacilityId);
    }
}
