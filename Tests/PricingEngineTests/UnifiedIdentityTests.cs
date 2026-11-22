using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Users;
using BranchCurrentUserSvc = NSSemroonBranchApp.Application.Interfaces.ICurrentUserService;
using BranchCurrentUserImpl = NSSemroonBranchApp.Infrastructure.Auth.CurrentUserService;

namespace PricingEngineTests;

/// <summary>
/// هویت واحد دو ماژول: ورود به‌ازای ماژول، توکن بسته به ماژول، ورود به‌جای کاربر، خروج، فهرست بی‌نام ورود شعبه.
/// (دو دیتابیس SQLite درون‌حافظه‌ای جدا برای AppDbContext و BranchDbContext؛ کلید خارجی بین schemaها در SQL Server است.)
/// </summary>
public class UnifiedIdentityTests : IDisposable
{
    private const string Pass = "correct-horse-1";
    private readonly SqliteConnection _appConn = new("DataSource=:memory:");
    private readonly SqliteConnection _branchConn = new("DataSource=:memory:");
    private readonly ServiceProvider _services;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());
    private readonly ManualClock _clock = new();
    private readonly LogCapture _logs = new();

    public UnifiedIdentityTests()
    {
        _appConn.Open();
        _branchConn.Open();
        var sc = new ServiceCollection();
        sc.AddLogging(b => b.AddProvider(_logs));
        // قفل ورود: کش مشترک بین درخواست‌ها + ساعت قابل کنترل
        sc.AddMemoryCache();
        sc.AddSingleton<TimeProvider>(_clock);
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

    private int AddUser(string username, string? pricingRole, BranchProfile? profile = null, bool active = true)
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
            bdb.SaveChanges();
        }
        return u.Id;
    }

    private BranchProfile Profile(int facilityId, string role = BranchRoles.Branch, bool active = true, string erpPass = "erp-secret-pass") => new()
    {
        BranchRole = role,
        FacilityId = facilityId,
        FacilityName = "نام ذخیره‌شده",
        ErpUsername = "erp-user-" + facilityId,
        ErpPasswordEncrypted = _protector.Encrypt(erpPass),
        HasAllFacilityAccess = role == BranchRoles.SuperAdmin,
        IsActive = active
    };

    private async Task<LoginResult> Login(string username, string module, string password = Pass, string? ip = "10.0.0.1")
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(username, password, module, ip);
    }

    private (int Count, DateTime? LockedUntil) LockState(string username)
    {
        using var scope = _services.CreateScope();
        var u = scope.ServiceProvider.GetRequiredService<AppDbContext>().AppUsers.AsNoTracking().Single(x => x.Username == username);
        return (u.FailedLoginCount, u.LockedUntil);
    }

    /// <summary>ساعت دستی برای قفل ورود (TimeProvider)</summary>
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 10, 17, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan by) => Now += by;
    }

    /// <summary>لاگ‌های AuthService برای بررسی ثبت ورودهای ناموفق</summary>
    private sealed class LogCapture : ILoggerProvider
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> Entries = new();
        public ILogger CreateLogger(string categoryName) => categoryName == typeof(AuthService).FullName ? new Sink(this) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public void Dispose() { }
        private sealed class Sink(LogCapture owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => owner.Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    private async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = _services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    /// <summary>اجرای فیلتر احراز هویت مثل MVC (یک «درخواست» = یک scope تازه). خروجی: کد وضعیت (200 = عبور).</summary>
    private async Task<int> RunFilter(IAsyncAuthorizationFilter filter, string? token)
    {
        using var scope = _services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (token != null) http.Request.Headers.Authorization = "Bearer " + token;
        var descriptors = new List<FilterDescriptor> { new(filter, FilterScope.Controller) };
        var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor { FilterDescriptors = descriptors }), new List<IFilterMetadata> { filter });
        await filter.OnAuthorizationAsync(context);
        return context.Result switch { null => 200, ObjectResult o => o.StatusCode ?? 200, _ => -1 };
    }

    /// <summary>فراخوان صفحه‌ی کاربران با هر دو اجازه (مدیر قیمت‌گذاری + ادمین کل همه‌ی شعب)</summary>
    private static UserAdminCaller Admin(int userId = 0, string module = AppModules.Branch)
        => new(userId, module, null, new UserAdminRights { CanManagePricing = true, CanManageBranch = true });

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };

    // ------------------------------------------------------------------ login per module

    [Fact]
    public async Task Login_PerModule_ReturnsModuleBoundTokenAndShape()
    {
        AddUser("both", Roles.Finance, Profile(11));

        var p = await Login("both", AppModules.Pricing);
        Assert.True(p.Success);
        Assert.Equal(AppModules.Pricing, p.Module);
        Assert.Equal(Roles.Finance, p.Role);
        Assert.Equal("/pricing/", p.Redirect);
        Assert.Null(p.FacilityId);
        Assert.Equal(new[] { AppModules.Pricing, AppModules.Branch }, p.Modules);

        var b = await Login("both", AppModules.Branch);
        Assert.True(b.Success);
        Assert.Equal(AppModules.Branch, b.Module);
        Assert.Equal(BranchRoles.Branch, b.Role);
        Assert.Equal(11, b.FacilityId);
        Assert.Equal("انبار شعبه تجریش", b.FacilityName); // نام از تنظیمات، نه نام ذخیره‌شده
        Assert.Equal("/branch/dashboard.html", b.Redirect);
        Assert.NotEqual(p.Token, b.Token);
    }

    [Fact]
    public async Task Login_BadCredentials_401_Generic_AndWrongModule_403()
    {
        AddUser("pricingOnly", Roles.Viewer);
        AddUser("branchOnly", null, Profile(44));

        var bad = await Login("pricingOnly", AppModules.Pricing, "wrong-password");
        Assert.Equal(401, bad.Status);
        var unknown = await Login("nobody", AppModules.Branch);
        Assert.Equal(401, unknown.Status);
        Assert.Equal(bad.ErrorMessage, unknown.ErrorMessage); // پیام عمومی؛ وجود کاربر لو نمی‌رود

        var noBranch = await Login("pricingOnly", AppModules.Branch);
        Assert.Equal(403, noBranch.Status);
        Assert.Equal("به ماژول «شعبه» دسترسی ندارید.", noBranch.ErrorMessage);

        var noPricing = await Login("branchOnly", AppModules.Pricing);
        Assert.Equal(403, noPricing.Status);
        Assert.Equal("به ماژول «پنل مرکزی» دسترسی ندارید.", noPricing.ErrorMessage);

        var noModule = await Login("pricingOnly", "");
        Assert.Equal(400, noModule.Status);
    }

    [Fact]
    public async Task Login_InactiveBranchProfile_403_ButPricingStillWorks()
    {
        AddUser("ex-branch", Roles.Warehouse, Profile(11, active: false));
        Assert.Equal(403, (await Login("ex-branch", AppModules.Branch)).Status);
        Assert.True((await Login("ex-branch", AppModules.Pricing)).Success);
    }

    [Fact]
    public async Task AuthController_MapsStatusCodes()
    {
        AddUser("pricingOnly", Roles.Viewer);
        var r = await InScope(async sp =>
        {
            var c = new AuthController(sp.GetRequiredService<IAuthService>());
            return new[]
            {
                StatusOf(await c.Login(new LoginRequest { Username = "pricingOnly", Password = Pass, Module = "PRICING" })),
                StatusOf(await c.Login(new LoginRequest { Username = "pricingOnly", Password = Pass, Module = "branch" })),
                StatusOf(await c.Login(new LoginRequest { Username = "pricingOnly", Password = "x", Module = "pricing" })),
                StatusOf(await c.Login(new LoginRequest { Username = "", Password = "", Module = "pricing" }))
            };
        });
        Assert.Equal(new[] { 200, 403, 401, 400 }, r);
    }

    // ------------------------------------------------------------------ auth response bodies (front-end contract)

    private static AuthController Controller(IServiceProvider sp, string? token = null)
    {
        var http = new DefaultHttpContext { RequestServices = sp };
        if (token != null) http.Request.Headers.Authorization = "Bearer " + token;
        return new AuthController(sp.GetRequiredService<IAuthService>()) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static JsonElement Body(IActionResult r)
        => JsonDocument.Parse(JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(r).Value)).RootElement.Clone();

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task AuthController_LoginMeSwitch_ResponseBodies_MatchFrontEndContract()
    {
        AddUser("both", Roles.Finance, Profile(11));
        AddUser("padmin", Roles.Admin);
        var loginKeys = new[] { "displayName", "facilityId", "facilityName", "module", "modules", "redirect", "role", "token", "username" };

        // login (پنل مرکزی)
        var login = Body(await InScope(sp => Controller(sp).Login(new LoginRequest { Username = " both ", Password = Pass, Module = "Pricing" })));
        Assert.Equal(loginKeys, Names(login));
        var pricingToken = login.GetProperty("token").GetString()!;
        Assert.False(string.IsNullOrEmpty(pricingToken));
        Assert.Equal("pricing", login.GetProperty("module").GetString());
        Assert.Equal(new[] { "pricing", "branch" }, login.GetProperty("modules").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal("both", login.GetProperty("username").GetString());
        Assert.Equal("both", login.GetProperty("displayName").GetString());
        Assert.Equal(Roles.Finance, login.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, login.GetProperty("facilityId").ValueKind);
        Assert.Equal(JsonValueKind.Null, login.GetProperty("facilityName").ValueKind);
        Assert.Equal("/pricing/", login.GetProperty("redirect").GetString());

        // switch-module → شعبه (همان شکل login)
        var sw = Body(await InScope(sp => Controller(sp, pricingToken).SwitchModule(new SwitchModuleRequest { Module = "branch" })));
        Assert.Equal(loginKeys, Names(sw));
        var branchToken = sw.GetProperty("token").GetString()!;
        Assert.NotEqual(pricingToken, branchToken);
        Assert.Equal("branch", sw.GetProperty("module").GetString());
        Assert.Equal(new[] { "pricing", "branch" }, sw.GetProperty("modules").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal(BranchRoles.Branch, sw.GetProperty("role").GetString());
        Assert.Equal(11, sw.GetProperty("facilityId").GetInt32());
        Assert.Equal("انبار شعبه تجریش", sw.GetProperty("facilityName").GetString());
        Assert.Equal("/branch/dashboard.html", sw.GetProperty("redirect").GetString());

        // me (نشست شعبه): بدون token/redirect، با impersonated، canManageUsers و canEditReceipts (پیش‌فرض روشن)
        var me = Body(await InScope(sp => Controller(sp, branchToken).Me()));
        Assert.Equal(new[] { "canEditReceipts", "canManageUsers", "canUseConsumptionVariance", "displayName", "facilityId", "facilityName", "impersonated", "module", "modules", "role", "userId", "username" }, Names(me));
        Assert.True(me.GetProperty("canEditReceipts").GetBoolean());
        // «دسترسی انحراف مصرف»: پیش‌فرض خاموش برای کاربر شعبه
        Assert.False(me.GetProperty("canUseConsumptionVariance").GetBoolean());
        Assert.Equal("both", me.GetProperty("username").GetString());
        Assert.Equal("both", me.GetProperty("displayName").GetString());
        Assert.Equal("branch", me.GetProperty("module").GetString());
        Assert.Equal(new[] { "pricing", "branch" }, me.GetProperty("modules").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal(BranchRoles.Branch, me.GetProperty("role").GetString());
        Assert.Equal(11, me.GetProperty("facilityId").GetInt32());
        Assert.Equal("انبار شعبه تجریش", me.GetProperty("facilityName").GetString());
        Assert.False(me.GetProperty("impersonated").GetBoolean());
        Assert.False(me.GetProperty("canManageUsers").GetBoolean());

        // me برای مدیر قیمت‌گذاری: canManageUsers = true
        var adminToken = (await Login("padmin", AppModules.Pricing)).Token!;
        var adminMe = Body(await InScope(sp => Controller(sp, adminToken).Me()));
        Assert.True(adminMe.GetProperty("canManageUsers").GetBoolean());
        Assert.Equal(Roles.Admin, adminMe.GetProperty("role").GetString());
        Assert.Equal(new[] { "pricing" }, adminMe.GetProperty("modules").EnumerateArray().Select(x => x.GetString()).ToArray());
    }

    // ------------------------------------------------------------------ login lockout

    [Fact]
    public async Task Lockout_FiveFailures_LocksUsernameForFiveMinutes_InBothModules_ThenUnlocks()
    {
        AddUser("both", Roles.Finance, Profile(11));
        for (var i = 1; i <= 4; i++)
        {
            var r = await Login("both", AppModules.Branch, "wrong-" + i);
            Assert.Equal(401, r.Status);
            Assert.Equal(i, LockState("both").Count);
        }
        var fifth = await Login("both", AppModules.Pricing, "wrong-5");
        Assert.Equal(429, fifth.Status);
        Assert.Equal(AuthService.LockedMessage, fifth.ErrorMessage);
        var state = LockState("both");
        Assert.Equal(0, state.Count);
        Assert.Equal(_clock.Now.UtcDateTime.AddMinutes(5), state.LockedUntil);

        // در زمان قفل حتی رمز درست هم رد می‌شود، در هر دو ماژول (و از کنترلر 429)
        Assert.Equal(429, (await Login("both", AppModules.Pricing)).Status);
        Assert.Equal(429, (await Login("both", AppModules.Branch)).Status);
        Assert.Equal(429, await InScope(async sp => StatusOf(await Controller(sp).Login(new LoginRequest { Username = "both", Password = Pass, Module = "branch" }))));

        _clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.Equal(429, (await Login("both", AppModules.Branch)).Status);

        _clock.Advance(TimeSpan.FromSeconds(2));
        var ok = await Login("both", AppModules.Branch);
        Assert.True(ok.Success);
        Assert.Equal((0, (DateTime?)null), LockState("both"));
    }

    [Fact]
    public async Task Lockout_SuccessfulLogin_ResetsCounter()
    {
        AddUser("clerk", null, Profile(11));
        for (var i = 0; i < 4; i++) Assert.Equal(401, (await Login("clerk", AppModules.Branch, "nope")).Status);
        Assert.Equal(4, LockState("clerk").Count);

        // رمز درست (حتی با 403 ماژول) شمارنده را صفر می‌کند
        Assert.Equal(403, (await Login("clerk", AppModules.Pricing)).Status);
        Assert.Equal(0, LockState("clerk").Count);

        for (var i = 0; i < 4; i++) Assert.Equal(401, (await Login("clerk", AppModules.Branch, "nope")).Status);
        Assert.True((await Login("clerk", AppModules.Branch)).Success);
        Assert.Equal((0, (DateTime?)null), LockState("clerk"));
        for (var i = 0; i < 4; i++) Assert.Equal(401, (await Login("clerk", AppModules.Branch, "nope")).Status);
        Assert.Equal(429, (await Login("clerk", AppModules.Branch, "nope")).Status);
    }

    [Fact]
    public async Task Lockout_UnknownUsername_ThrottledInMemory_WithoutDbRows()
    {
        AddUser("real", Roles.Viewer);
        int UserRows() { using var s = _services.CreateScope(); return s.ServiceProvider.GetRequiredService<AppDbContext>().AppUsers.Count(); }
        var before = UserRows();

        // یوزرنیم ناموجود همان رفتار یوزرنیم واقعی را دارد: ۴ بار 401، بار پنجم قفل
        for (var i = 0; i < 4; i++) Assert.Equal(401, (await Login("ghost", AppModules.Branch, "x")).Status);
        var locked = await Login("GHOST", AppModules.Pricing, "x"); // بی‌توجه به حروف بزرگ/کوچک
        Assert.Equal(429, locked.Status);
        Assert.Equal(AuthService.LockedMessage, locked.ErrorMessage);
        Assert.Equal(429, (await Login("ghost", AppModules.Branch, "x", ip: "10.9.9.9")).Status);
        Assert.Equal(before, UserRows());
        using (var s = _services.CreateScope())
            Assert.False(s.ServiceProvider.GetRequiredService<AppDbContext>().AppUsers.Any(u => u.Username == "ghost"));

        _clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        Assert.Equal(401, (await Login("ghost", AppModules.Branch, "x")).Status);

        // پاشیدن یوزرنیم‌های تصادفی از یک IP: بعد از سقف، یوزرنیم تازه هم 429 (بدون کلید تازه در حافظه)
        _clock.Advance(TimeSpan.FromMinutes(6));
        for (var i = 0; i < AuthService.MaxUnknownUserFailuresPerIp; i++)
            Assert.Equal(401, (await Login("rnd-" + i, AppModules.Branch, "x", ip: "10.6.6.6")).Status);
        Assert.Equal(429, (await Login("rnd-new", AppModules.Branch, "x", ip: "10.6.6.6")).Status);
        Assert.Equal(401, (await Login("rnd-new", AppModules.Branch, "x", ip: "10.7.7.7")).Status); // IP دیگر آزاد است
        // کاربر واقعی پشت همان IP قفل نمی‌شود
        Assert.True((await Login("real", AppModules.Pricing, ip: "10.6.6.6")).Success);
        Assert.Equal(before, UserRows());
    }

    [Fact]
    public async Task Lockout_EveryFailedLogin_IsLogged_WithUsernameModuleIp_AndNeverThePassword()
    {
        AddUser("clerk", null, Profile(11));
        await Login("clerk", AppModules.Branch, "Sup3r-Secret-Guess", ip: "192.168.5.7");
        await Login("nobody-here", AppModules.Pricing, "Another-Secret-Guess", ip: "192.168.5.8");
        Assert.True((await Login("clerk", AppModules.Branch)).Success); // ورود موفق لاگ هشدار ندارد

        var warnings = _logs.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains("clerk", warnings[0]);
        Assert.Contains("branch", warnings[0]);
        Assert.Contains("192.168.5.7", warnings[0]);
        Assert.Contains("nobody-here", warnings[1]);
        Assert.Contains("pricing", warnings[1]);
        Assert.Contains("192.168.5.8", warnings[1]);
        Assert.DoesNotContain(_logs.Entries, e => e.Message.Contains("Secret-Guess") || e.Message.Contains(Pass));
    }

    // ------------------------------------------------------------------ token bound to module

    [Fact]
    public async Task BranchToken_RejectedOnPricingApi_AndPricingToken_RejectedOnBranchApi()
    {
        AddUser("both", Roles.Admin, Profile(11, BranchRoles.SuperAdmin));
        var pricing = (await Login("both", AppModules.Pricing)).Token!;
        var branch = (await Login("both", AppModules.Branch)).Token!;

        Assert.Equal(200, await RunFilter(new RoleAuthorizeAttribute(Roles.Admin), pricing));
        Assert.Equal(403, await RunFilter(new RoleAuthorizeAttribute(Roles.Admin), branch));
        Assert.Equal(403, await RunFilter(new RoleAuthorizeAttribute(), branch));

        Assert.Equal(200, await RunFilter(new BranchAuthorizeAttribute(BranchRoles.SuperAdmin), branch));
        Assert.Equal(403, await RunFilter(new BranchAuthorizeAttribute(), pricing));

        Assert.Equal(401, await RunFilter(new BranchAuthorizeAttribute(), null));
        Assert.Equal(401, await RunFilter(new RoleAuthorizeAttribute(), "not-a-token"));
    }

    [Fact]
    public async Task BranchAuthorize_RoleRestriction_And_ProfileDeactivatedMidSession()
    {
        var id = AddUser("clerk", null, Profile(11));
        var token = (await Login("clerk", AppModules.Branch)).Token!;
        Assert.Equal(200, await RunFilter(new BranchAuthorizeAttribute(), token));
        Assert.Equal(403, await RunFilter(new BranchAuthorizeAttribute(BranchRoles.SuperAdmin), token));

        // ادمین دسترسی شعبه را می‌بندد → نشست‌های شعبه باطل (401) و ورود دوباره 403
        await InScope(sp => sp.GetRequiredService<UserAdminService>().SetBranchAsync(Admin(), id, new BranchAccessRequest { Enabled = false }));
        Assert.Equal(401, await RunFilter(new BranchAuthorizeAttribute(), token));
        Assert.Equal(403, (await Login("clerk", AppModules.Branch)).Status);
    }

    [Fact]
    public async Task BranchCurrentUser_KeepsShape_WithDecryptedErpCredentials()
    {
        AddUser("clerk", null, Profile(44, erpPass: "erp-pass-44"));
        var token = (await Login("clerk", AppModules.Branch)).Token!;
        var user = await InScope(sp => sp.GetRequiredService<BranchCurrentUserSvc>().GetCurrentUserAsync(token));
        Assert.NotNull(user);
        Assert.Equal(44, user!.FacilityId);
        Assert.Equal("انبار شعبه نیاوران", user.FacilityName);
        Assert.Equal("erp-user-44", user.ErpUsername);
        Assert.Equal("erp-pass-44", user.ErpPasswordDecrypted);
        Assert.Equal(BranchRoles.Branch, user.Role);
        Assert.Null(user.ImpersonatorUserId);
    }

    // ------------------------------------------------------------------ switch-module

    [Fact]
    public async Task SwitchModule_IssuesNewToken_RevokesOld_AndRespectsAccess()
    {
        AddUser("both", Roles.Finance, Profile(11));
        AddUser("pricingOnly", Roles.Viewer);
        var pricing = (await Login("both", AppModules.Pricing)).Token!;

        var switched = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(pricing, AppModules.Branch));
        Assert.True(switched.Success);
        Assert.Equal(AppModules.Branch, switched.Module);
        Assert.Equal(401, await RunFilter(new RoleAuthorizeAttribute(), pricing)); // توکن قبلی باطل
        Assert.Equal(200, await RunFilter(new BranchAuthorizeAttribute(), switched.Token));

        var other = (await Login("pricingOnly", AppModules.Pricing)).Token!;
        var denied = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(other, AppModules.Branch));
        Assert.Equal(403, denied.Status);
        Assert.Equal(200, await RunFilter(new RoleAuthorizeAttribute(), other)); // رد شدن، توکن فعلی را باطل نمی‌کند
    }

    private DateTime ExpiresAtOf(string token)
    {
        using var scope = _services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions.AsNoTracking().Single(s => s.Token == token).ExpiresAt;
    }

    [Fact]
    public async Task SwitchModule_KeepsOriginalExpiresAt_EvenAfterSeveralSwitches()
    {
        AddUser("both", Roles.Finance, Profile(11));
        var pricing = (await Login("both", AppModules.Pricing)).Token!;
        // انقضای نزدیک: تغییر ماژول نباید آن را به ۱۲ ساعت بعد تمدید کند
        var original = DateTime.UtcNow.AddMinutes(30);
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.UserSessions.Single(s => s.Token == pricing).ExpiresAt = original;
            db.SaveChanges();
        }

        var toBranch = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(pricing, AppModules.Branch));
        Assert.True(toBranch.Success);
        Assert.Equal(original, ExpiresAtOf(toBranch.Token!));
        var back = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(toBranch.Token!, AppModules.Pricing));
        Assert.True(back.Success);
        Assert.Equal(original, ExpiresAtOf(back.Token!));
    }

    [Fact]
    public async Task SwitchModule_Twice_WithSameToken_SecondFails()
    {
        AddUser("both", Roles.Finance, Profile(11));
        var pricing = (await Login("both", AppModules.Pricing)).Token!;
        var first = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(pricing, AppModules.Branch));
        Assert.True(first.Success);
        var second = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(pricing, AppModules.Branch));
        Assert.Equal(401, second.Status);
        Assert.Null(second.Token);
    }

    /// <summary>
    /// شبیه‌سازی مسابقه: تغییر ماژول دیگری درست بعد از خواندن نشست (و قبل از باطل کردن) همان توکن را باطل می‌کند.
    /// باطل کردن شرطی (WHERE IsRevoked = 0) باید صفر ردیف بگیرد → 401 و هیچ نشست تازه‌ای ساخته نشود.
    /// </summary>
    [Fact]
    public async Task SwitchModule_ConcurrentSwitchWins_ConditionalRevokeRejectsTheLoser()
    {
        AddUser("both", Roles.Finance, Profile(11));
        var pricing = (await Login("both", AppModules.Pricing)).Token!;
        int Sessions() { using var s = _services.CreateScope(); return s.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions.Count(); }
        var before = Sessions();

        var racer = new RevokeBeforeUpdateInterceptor(pricing);
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(_appConn).AddInterceptors(racer));
        sc.AddDbContext<BranchDbContext>(o => o.UseSqlite(_branchConn));
        sc.AddScoped<IAuthService, AuthService>();
        using var sp = sc.BuildServiceProvider();
        using var scope = sp.CreateScope();

        var loser = await scope.ServiceProvider.GetRequiredService<IAuthService>().SwitchModuleAsync(pricing, AppModules.Branch);
        Assert.True(racer.Fired);
        Assert.Equal(401, loser.Status);
        Assert.Null(loser.Token);
        Assert.Equal(before, Sessions()); // تراکنش برگشت خورد؛ توکن دومی ساخته نشد
    }

    /// <summary>قبل از اولین UPDATE روی UserSessions، همان نشست را مستقیم باطل می‌کند (برنده‌ی هم‌زمان).</summary>
    private sealed class RevokeBeforeUpdateInterceptor(string token) : DbCommandInterceptor
    {
        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(System.Data.Common.DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Fired && command.CommandText.Contains("UPDATE \"UserSessions\"", StringComparison.Ordinal))
            {
                Fired = true;
                using var other = command.Connection!.CreateCommand();
                other.Transaction = command.Transaction;
                other.CommandText = "UPDATE \"UserSessions\" SET \"IsRevoked\" = 1 WHERE \"Token\" = $t";
                var p = other.CreateParameter();
                p.ParameterName = "$t";
                p.Value = token;
                other.Parameters.Add(p);
                await other.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    // ------------------------------------------------------------------ impersonation

    [Fact]
    public async Task ImpersonatedToken_CannotSwitchModule_NorCallPricing_AndRecordsImpersonator()
    {
        var adminId = AddUser("admin", Roles.Admin, Profile(0, BranchRoles.SuperAdmin));
        var targetId = AddUser("both-target", Roles.Finance, Profile(11)); // هدف به قیمت‌گذاری هم دسترسی دارد

        var res = await InScope(sp => sp.GetRequiredService<UserAdminService>().ImpersonateAsync(Admin(adminId), targetId));
        Assert.True(res.Ok);
        var imp = Assert.IsType<ImpersonationDto>(res.Data);

        Assert.Equal(200, await RunFilter(new BranchAuthorizeAttribute(), imp.Token));
        Assert.Equal(403, await RunFilter(new RoleAuthorizeAttribute(), imp.Token));
        var sw = await InScope(sp => sp.GetRequiredService<IAuthService>().SwitchModuleAsync(imp.Token!, AppModules.Pricing));
        Assert.Equal(403, sw.Status);

        var user = await InScope(sp => sp.GetRequiredService<BranchCurrentUserSvc>().GetCurrentUserAsync(imp.Token!));
        Assert.Equal(targetId, user!.UserId);
        Assert.Equal(adminId, user.ImpersonatorUserId);

        var me = await InScope(sp => sp.GetRequiredService<IAuthService>().DescribeSessionAsync(imp.Token!));
        Assert.True(me!.Impersonated);
        Assert.Equal(new[] { AppModules.Branch }, me.Modules);
    }

    [Fact]
    public async Task Impersonation_KeepsFacilityAccessRules()
    {
        var limitedAdmin = AddUser("limited", null, new BranchProfile { BranchRole = BranchRoles.SuperAdmin, FacilityId = 0, ErpPasswordEncrypted = "", HasAllFacilityAccess = false });
        var t11 = AddUser("t11", null, Profile(11));
        var t44 = AddUser("t44", null, Profile(44));
        using (var scope = _services.CreateScope())
        {
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            bdb.AdminFacilityAccesses.Add(new AdminFacilityAccess { AppUserId = limitedAdmin, FacilityId = 11 });
            bdb.SaveChanges();
        }
        Assert.True((await InScope(sp => sp.GetRequiredService<UserAdminService>().ImpersonateAsync(Admin(limitedAdmin), t11))).Ok);
        Assert.Equal(403, (await InScope(sp => sp.GetRequiredService<UserAdminService>().ImpersonateAsync(Admin(limitedAdmin), t44))).Status);
    }

    // ------------------------------------------------------------------ logout

    [Fact]
    public async Task Logout_RevokesToken()
    {
        AddUser("both", Roles.Finance, Profile(11));
        var p = (await Login("both", AppModules.Pricing)).Token!;
        var b = (await Login("both", AppModules.Branch)).Token!;
        await InScope(async sp => { await sp.GetRequiredService<IAuthService>().LogoutAsync(b); return 0; });
        Assert.Equal(401, await RunFilter(new BranchAuthorizeAttribute(), b));
        Assert.Equal(401, await RunFilter(new SessionAuthorizeAttribute(), b));
        Assert.Equal(200, await RunFilter(new RoleAuthorizeAttribute(), p)); // نشست دیگر دست نمی‌خورد
    }

    // ------------------------------------------------------------------ branch-users (anonymous)

    [Fact]
    public async Task BranchUsers_ListsOnlyActiveProfiles_AndNeverErpData()
    {
        AddUser("a11", null, Profile(11, erpPass: "TOP-SECRET-ERP"));
        AddUser("b11", Roles.Viewer, Profile(11));
        AddUser("off11", null, Profile(11, active: false));
        AddUser("disabledAccount", null, Profile(44), active: false);
        AddUser("pricingOnly", Roles.Admin);
        AddUser("boss", Roles.Admin, new BranchProfile { BranchRole = BranchRoles.SuperAdmin, FacilityId = 0, FacilityName = "", ErpPasswordEncrypted = "", HasAllFacilityAccess = true });

        var json = await InScope(async sp =>
        {
            var c = new AuthController(sp.GetRequiredService<IAuthService>());
            var r = Assert.IsType<OkObjectResult>(await c.BranchUsers(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<BranchDbContext>()));
            return JsonSerializer.Serialize(r.Value);
        });

        using var doc = JsonDocument.Parse(json);
        var facilities = doc.RootElement.EnumerateArray().ToList();
        // فهرست کامل و مرتب: شعبه‌های تنظیمات به ترتیب نام (۱۱ تجریش، ۴۴ نیاوران — ۴۴ بدون کاربر فعال هم می‌آید)،
        // انبار مرکزی (۱۰۴۴) نیست، و «ادمین کل» (۰) همیشه آخر
        Assert.Equal(new[] { 11, 44, 0 }, facilities.Select(f => f.GetProperty("facilityId").GetInt32()).ToArray());
        Assert.DoesNotContain(facilities, f => f.GetProperty("facilityId").GetInt32() == FacilityIds.CentralWarehouse);
        Assert.DoesNotContain("انبار مرکزی", json);
        Assert.Equal(0, facilities[^1].GetProperty("facilityId").GetInt32());
        var f44 = facilities.Single(f => f.GetProperty("facilityId").GetInt32() == 44);
        Assert.Equal("انبار شعبه نیاوران", f44.GetProperty("facilityName").GetString());
        Assert.Equal(0, f44.GetProperty("usernames").GetArrayLength()); // تنها کاربرش غیرفعال است
        // فقط ۱۱ و «ادمین کل» کاربر دارند
        Assert.Equal(new[] { 11, 0 }, facilities.Where(f => f.GetProperty("usernames").GetArrayLength() > 0)
            .Select(f => f.GetProperty("facilityId").GetInt32()).ToArray());
        var f11 = facilities.Single(f => f.GetProperty("facilityId").GetInt32() == 11);
        Assert.Equal("انبار شعبه تجریش", f11.GetProperty("facilityName").GetString());
        Assert.Equal(new[] { "a11", "b11" }, f11.GetProperty("usernames").EnumerateArray().Select(x => x.GetString()).ToArray());
        var admins = facilities.Single(f => f.GetProperty("facilityId").GetInt32() == 0);
        Assert.Equal("ادمین کل", admins.GetProperty("facilityName").GetString());
        Assert.Equal(new[] { "boss" }, admins.GetProperty("usernames").EnumerateArray().Select(x => x.GetString()).ToArray());

        Assert.DoesNotContain("off11", json);
        Assert.DoesNotContain("disabledAccount", json);
        Assert.DoesNotContain("pricingOnly", json);
        Assert.DoesNotContain("erp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TOP-SECRET-ERP", json);
        foreach (var f in facilities)
            Assert.Equal(new[] { "facilityId", "facilityName", "usernames" }, f.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void BranchUsers_IsAnonymous_AndHasNoErpDependency()
    {
        var m = typeof(AuthController).GetMethod(nameof(AuthController.BranchUsers))!;
        Assert.NotNull(m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false).SingleOrDefault());
        var deps = typeof(AuthController).GetConstructors().Single().GetParameters().Select(p => p.ParameterType)
            .Concat(m.GetParameters().Select(p => p.ParameterType)).ToList();
        Assert.DoesNotContain(deps, t => t.Name.Contains("Erp") || t == typeof(ErpCredentialProtector));
    }

    // ------------------------------------------------------------------ bootstrap

    [Fact]
    public void Bootstrap_FreshDb_CreatesPricingAdminWithSuperAdminProfile_AndExistingAdminGetsMissingProfile()
    {
        using (var scope = _services.CreateScope())
        {
            var log = IdentityBootstrap.Run(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<BranchDbContext>(), "root", "bootstrap-pass-1");
            Assert.Equal(2, log.Count);
        }
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var bdb = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
            var u = db.AppUsers.Single();
            Assert.Equal(Roles.Admin, u.PricingRole);
            var p = bdb.BranchProfiles.Single();
            Assert.Equal(u.Id, p.AppUserId);
            Assert.Equal(BranchRoles.SuperAdmin, p.BranchRole);
            Assert.True(p.HasAllFacilityAccess);

            // دیتابیس موجود: پروفایل حذف‌شده دوباره ساخته می‌شود، رمز عوض نمی‌شود
            var hash = u.PasswordHash;
            bdb.BranchProfiles.Remove(p);
            bdb.SaveChanges();
            var log = IdentityBootstrap.Run(db, bdb, "root", "another-pass-2");
            Assert.Single(log);
            Assert.Equal(hash, db.AppUsers.AsNoTracking().Single().PasswordHash);
            Assert.Single(bdb.BranchProfiles.AsNoTracking());
        }
    }

    // ------------------------------------------------------------------ خودترمیمی شروع برنامه: Admin پنل مرکزی ⇒ «ادمین کل» شعبه

    private (List<string> Messages, bool Failed) EnsureAdmins()
    {
        using var scope = _services.CreateScope();
        return IdentityBootstrap.EnsureAdminBranchProfiles(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<BranchDbContext>());
    }

    private List<BranchProfile> ProfilesOf(int userId)
    {
        using var scope = _services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<BranchDbContext>().BranchProfiles.AsNoTracking().Where(p => p.AppUserId == userId).ToList();
    }

    private static void AssertAdminProfile(BranchProfile p)
    {
        Assert.Equal(BranchRoles.SuperAdmin, p.BranchRole);
        Assert.Equal(0, p.FacilityId);
        Assert.Equal("ادمین کل", p.FacilityName);
        Assert.Equal("", p.ErpUsername);
        Assert.Equal("", p.ErpPasswordEncrypted);
        Assert.True(p.HasAllFacilityAccess);
        Assert.True(p.IsActive);
    }

    [Fact]
    public async Task EnsureAdminBranchProfiles_CreatesOnlyMissing_RespectsExisting_AndIsIdempotent()
    {
        var admin = AddUser("admin", Roles.Admin);
        var adminAsClerk = AddUser("adminClerk", Roles.Admin, Profile(11));
        var adminClosed = AddUser("adminClosed", Roles.Admin, Profile(44, active: false));
        var inactiveAdmin = AddUser("oldAdmin", Roles.Admin, active: false);
        var viewer = AddUser("viewer", Roles.Viewer);
        var noPricing = AddUser("nobody", null);

        var first = EnsureAdmins();
        Assert.False(first.Failed);
        var msg = Assert.Single(first.Messages);
        Assert.Contains("admin", msg);
        Assert.DoesNotContain(Pass, msg);

        AssertAdminProfile(Assert.Single(ProfilesOf(admin)));
        // پروفایل موجود (Branch یا غیرفعال) تصمیم عمدی است و دست نمی‌خورد
        var clerk = Assert.Single(ProfilesOf(adminAsClerk));
        Assert.Equal(BranchRoles.Branch, clerk.BranchRole);
        Assert.Equal(11, clerk.FacilityId);
        Assert.False(clerk.HasAllFacilityAccess);
        var closed = Assert.Single(ProfilesOf(adminClosed));
        Assert.False(closed.IsActive);
        Assert.Equal(BranchRoles.Branch, closed.BranchRole);
        Assert.Empty(ProfilesOf(inactiveAdmin));
        Assert.Empty(ProfilesOf(viewer));
        Assert.Empty(ProfilesOf(noPricing));

        // اجرای دوباره: چیزی اضافه نمی‌شود
        var second = EnsureAdmins();
        Assert.False(second.Failed);
        Assert.Empty(second.Messages);
        Assert.Single(ProfilesOf(admin));
        using (var scope = _services.CreateScope())
            Assert.Equal(3, scope.ServiceProvider.GetRequiredService<BranchDbContext>().BranchProfiles.Count());

        // ادمین ساخته‌شده در فهرست ورود شعبه زیر «ادمین کل» (شناسه ۰، آخر)
        var json = await InScope(async sp =>
        {
            var c = new AuthController(sp.GetRequiredService<IAuthService>());
            var r = Assert.IsType<OkObjectResult>(await c.BranchUsers(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<BranchDbContext>()));
            return JsonSerializer.Serialize(r.Value);
        });
        using var doc = JsonDocument.Parse(json);
        var last = doc.RootElement.EnumerateArray().Last();
        Assert.Equal(0, last.GetProperty("facilityId").GetInt32());
        Assert.Equal("ادمین کل", last.GetProperty("facilityName").GetString());
        Assert.Equal(new[] { "admin" }, last.GetProperty("usernames").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.True((await Login("admin", AppModules.Branch)).Success);
    }

    [Fact]
    public void EnsureAdminBranchProfiles_BranchSchemaMissing_DoesNotThrow()
    {
        AddUser("admin", Roles.Admin);
        using var emptyConn = new SqliteConnection("DataSource=:memory:");
        emptyConn.Open();
        using var bdb = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(emptyConn).Options);
        using var scope = _services.CreateScope();
        var r = IdentityBootstrap.EnsureAdminBranchProfiles(scope.ServiceProvider.GetRequiredService<AppDbContext>(), bdb);
        Assert.True(r.Failed);
        Assert.Single(r.Messages);
    }

    [Fact]
    public async Task UserAdmin_PricingAdmin_AutoGetsAdminBranchProfile_UnlessRequestSetsBranch()
    {
        // فراخوان فقط مدیر پنل مرکزی (بدون اجازه‌ی شعبه): قاعده‌ی سرور همچنان پروفایل «ادمین کل» می‌سازد
        var pricingOnly = new UserAdminCaller(0, AppModules.Pricing, null, new UserAdminRights { CanManagePricing = true });

        var created = await InScope(sp => sp.GetRequiredService<UserAdminService>().CreateAsync(pricingOnly, new CreateAdminUserRequest
        {
            Username = "newadmin", Password = "admin-pass-1", PricingRole = Roles.Admin
        }));
        Assert.True(created.Ok, created.Message);
        var dto = Assert.IsType<AdminUserDto>(created.Data);
        Assert.Equal(BranchRoles.SuperAdmin, dto.Branch!.Role);
        AssertAdminProfile(Assert.Single(ProfilesOf(dto.Id)));

        // Viewer → Admin
        var v = AddUser("viewer", Roles.Viewer);
        var promoted = await InScope(sp => sp.GetRequiredService<UserAdminService>().SetPricingAsync(pricingOnly, v, new PricingAccessRequest { Role = Roles.Admin }));
        Assert.True(promoted.Ok, promoted.Message);
        AssertAdminProfile(Assert.Single(ProfilesOf(v)));

        // Viewer → Admin با پروفایل موجود (غیرفعال): دست نمی‌خورد
        var vc = AddUser("viewerClosed", Roles.Viewer, Profile(11, active: false));
        Assert.True((await InScope(sp => sp.GetRequiredService<UserAdminService>().SetPricingAsync(pricingOnly, vc, new PricingAccessRequest { Role = Roles.Admin }))).Ok);
        var kept = Assert.Single(ProfilesOf(vc));
        Assert.False(kept.IsActive);
        Assert.Equal(BranchRoles.Branch, kept.BranchRole);

        // Finance → نه Admin: چیزی ساخته نمی‌شود
        var f = AddUser("fin", Roles.Viewer);
        Assert.True((await InScope(sp => sp.GetRequiredService<UserAdminService>().SetPricingAsync(pricingOnly, f, new PricingAccessRequest { Role = Roles.Finance }))).Ok);
        Assert.Empty(ProfilesOf(f));

        // درخواست صریح شعبه رعایت می‌شود
        var explicitBranch = await InScope(sp => sp.GetRequiredService<UserAdminService>().CreateAsync(Admin(), new CreateAdminUserRequest
        {
            Username = "adminclerk", Password = "admin-pass-1", PricingRole = Roles.Admin,
            Branch = new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "e11" }
        }));
        Assert.True(explicitBranch.Ok, explicitBranch.Message);
        var ep = Assert.Single(ProfilesOf(((AdminUserDto)explicitBranch.Data!).Id));
        Assert.Equal(BranchRoles.Branch, ep.BranchRole);
        Assert.Equal(11, ep.FacilityId);

        var explicitOff = await InScope(sp => sp.GetRequiredService<UserAdminService>().CreateAsync(Admin(), new CreateAdminUserRequest
        {
            Username = "adminnobranch", Password = "admin-pass-1", PricingRole = Roles.Admin, Branch = new BranchAccessRequest { Enabled = false }
        }));
        Assert.True(explicitOff.Ok, explicitOff.Message);
        Assert.Empty(ProfilesOf(((AdminUserDto)explicitOff.Data!).Id));

        // غیر Admin بدون شعبه: پروفایلی ساخته نمی‌شود
        var plain = await InScope(sp => sp.GetRequiredService<UserAdminService>().CreateAsync(pricingOnly, new CreateAdminUserRequest
        {
            Username = "newviewer", Password = "admin-pass-1", PricingRole = Roles.Viewer
        }));
        Assert.True(plain.Ok, plain.Message);
        Assert.Empty(ProfilesOf(((AdminUserDto)plain.Data!).Id));
    }

    // ------------------------------------------------------------------ user management (صفحه‌ی مشترک) on unified tables

    [Fact]
    public async Task SharedUserPage_CreatesBranchOnlyAppUser_AndRejectsDuplicateUsername()
    {
        AddUser("existing", Roles.Viewer);
        var created = await InScope(sp => sp.GetRequiredService<UserAdminService>().CreateAsync(Admin(), new CreateAdminUserRequest
        {
            Username = "newclerk", Password = "clerk-pass-1", Branch = new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11, ErpUsername = "e11", ErpPassword = "ep" }
        }));
        Assert.True(created.Ok, created.Message);
        var dup = await InScope(sp => sp.GetRequiredService<UserAdminService>().CreateAsync(Admin(), new CreateAdminUserRequest
        {
            Username = "existing", Password = "clerk-pass-1", Branch = new BranchAccessRequest { Role = BranchRoles.Branch, FacilityId = 11 }
        }));
        Assert.Equal(409, dup.Status);

        Assert.Equal(403, (await Login("newclerk", AppModules.Pricing, "clerk-pass-1")).Status);
        var b = await Login("newclerk", AppModules.Branch, "clerk-pass-1");
        Assert.True(b.Success);
        var list = await InScope(sp => sp.GetRequiredService<UserAdminService>().ListAsync());
        Assert.Contains(list, u => u.Username == "newclerk" && u.PricingRole == null && u.Branch!.FacilityId == 11 && u.Branch.Role == BranchRoles.Branch && u.Branch.HasErpPassword);
        Assert.Contains(list, u => u.Username == "existing" && u.PricingRole == Roles.Viewer && u.Branch == null);
    }
}
