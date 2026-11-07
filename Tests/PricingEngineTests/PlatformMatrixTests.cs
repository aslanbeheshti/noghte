using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.BackgroundJobs;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Controllers;
using System.Reflection;

namespace PricingEngineTests;

/// <summary>ردیف‌های غیر-موتوری جدول پلن: ذخیره‌ی دوباره، snapshot شبانه، نقش نامجاز.</summary>
public class PlatformMatrixTests
{
    private static PricingRunResult ResultFor(DateOnly date, params (int PfaId, decimal Last)[] rows) => new()
    {
        Date = date,
        Period = new PeriodInfo { Id = 2, Title = "۱۴۰۵" },
        Rows = rows.Select(r => new PricedRow
        {
            PfaId = r.PfaId,
            ProductId = r.PfaId / 10,
            Code = "C" + r.PfaId,
            Title = "T" + r.PfaId,
            Kind = ProductKinds.Final,
            Unit = "پرس",
            LastPrice = r.Last,
            AvgPrice = r.Last + 0.4m,
            Warnings = { "هشدار ۱", "هشدار ۲" },
            Detail = new CostNode { Title = "T" + r.PfaId }
        }).ToList()
    };

    // Re-save the same date
    [Fact]
    public async Task ResaveSameDate_ReplacesPreviousSnapshotInOneTransaction()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using (var setup = new AppDbContext(options)) setup.Database.EnsureCreated();

        var date = new DateOnly(2026, 10, 3);
        using (var db = new AppDbContext(options))
        {
            var svc = new SnapshotService(db);
            Assert.False(await svc.ExistsAsync(date));
            await svc.SaveAsync(ResultFor(date, (300, 100m), (310, 200m)), new SnapshotMeta { CreatedBy = "a" });
            Assert.True(await svc.ExistsAsync(date));
        }

        using (var db = new AppDbContext(options))
        {
            var svc = new SnapshotService(db);
            await svc.SaveAsync(ResultFor(date, (300, 150.6m)), new SnapshotMeta { CreatedBy = "b", Source = SnapshotSources.Manual });
        }

        using (var db = new AppDbContext(options))
        {
            var snap = Assert.Single(db.PriceSnapshots.Include(s => s.Items).ToList());
            Assert.Equal("b", snap.CreatedBy);
            var item = Assert.Single(snap.Items);
            Assert.Equal(151m, item.LastPrice); // گرد به ریال
            Assert.Equal("هشدار ۱\nهشدار ۲", item.Warnings);
            Assert.Contains("\"title\":\"T300\"", item.DetailJson);
            Assert.Equal(1, db.PriceSnapshotItems.Count());
        }
    }

    // Nightly job
    [Theory]
    [InlineData("2026-10-03T05:59:00", true, null, false)]          // هنوز وقتش نشده
    [InlineData("2026-10-03T06:00:00", true, null, true)]           // سر وقت
    [InlineData("2026-10-03T14:00:00", true, null, true)]           // اپ دیر بالا آمده و امروز snapshot ندارد
    [InlineData("2026-10-03T07:00:00", true, "2026-10-03", false)]  // امروز یک‌بار تلاش شده (حتی اگر شکست خورده)
    [InlineData("2026-10-04T06:01:00", true, "2026-10-03", true)]   // شب بعد دوباره
    [InlineData("2026-10-03T07:00:00", false, null, false)]         // غیرفعال
    public void Nightly_AttemptsOncePerTehranDayAfterConfiguredTime(string nowTehran, bool enabled, string? lastAttempt, bool expected)
    {
        var now = DateTime.Parse(nowTehran, System.Globalization.CultureInfo.InvariantCulture);
        DateOnly? last = lastAttempt == null ? null : DateOnly.Parse(lastAttempt, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, NightlyPricingService.ShouldAttempt(now, enabled, new TimeOnly(6, 0), last));
    }

    // Unauthorized role
    [Theory]
    [InlineData(Roles.Viewer, 403)]
    [InlineData(Roles.Finance, 200)]
    [InlineData(Roles.Admin, 200)]
    [InlineData(null, 401)]
    public async Task RoleFilter_ViewerGets403OnRunAndSave(string? role, int expected)
    {
        // برچسب واقعی هر action کنترلر (روی متد، وگرنه روی کلاس) با reflection خوانده می‌شود
        foreach (var name in new[] { "Start", "Save", "Get", "Excel", "StartRange", "LatestRange", "GetRange", "CancelRange" })
        {
            Assert.Equal(expected, await StatusFor(typeof(PricingController), name, role));
        }
    }

    [Theory]
    [InlineData(Roles.Viewer, 403)]
    [InlineData(Roles.Finance, 403)]
    [InlineData(Roles.Admin, 200)]
    public async Task RoleFilter_SettingsIsAdminOnly(string role, int expected)
    {
        foreach (var name in new[] { "Get", "Save", "TestConnection", "ZeroCostItems" })
        {
            Assert.Equal(expected, await StatusFor(typeof(SettingsController), name, role));
        }
    }

    /// <summary>
    /// مثل MVC: برچسب کلاس (Controller scope) و برچسب متد (Action scope) هر دو در FilterDescriptors هستند و به ترتیب اجرا می‌شوند؛
    /// RoleAuthorize خودش تشخیص می‌دهد که فقط نزدیک‌ترین برچسب تصمیم بگیرد.
    /// </summary>
    internal static async Task<int> StatusFor(Type controller, string action, string? role)
    {
        var method = controller.GetMethod(action) ?? throw new InvalidOperationException(controller.Name + "." + action);
        var descriptors = new List<FilterDescriptor>();
        if (controller.GetCustomAttribute<RoleAuthorizeAttribute>() is { } classAttr) descriptors.Add(new FilterDescriptor(classAttr, FilterScope.Controller));
        if (method.GetCustomAttribute<RoleAuthorizeAttribute>() is { } methodAttr) descriptors.Add(new FilterDescriptor(methodAttr, FilterScope.Action));
        Assert.NotEmpty(descriptors);

        var context = FilterContext(role, descriptors);
        foreach (var d in descriptors.OrderBy(d => d.Scope))
        {
            await ((RoleAuthorizeAttribute)d.Filter).OnAuthorizationAsync(context);
            if (context.Result != null) break;
        }
        return context.Result switch
        {
            null => 200,
            ObjectResult o => o.StatusCode ?? 200,
            _ => -1
        };
    }

    // Re-save the same date without confirmation
    [Fact]
    public async Task Save_WithoutReplace_Returns409NeedsConfirmAndKeepsExistingSnapshot()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var date = new DateOnly(2026, 10, 3);
        var snapshots = new SnapshotService(db);
        await snapshots.SaveAsync(ResultFor(date, (300, 100m)), new SnapshotMeta { CreatedBy = "first" });

        var run = new PricingRun { Date = date, StartedBy = "fin" };
        run.Result = ResultFor(date, (300, 999m), (310, 5m));
        run.Meta = new SnapshotMeta { CreatedBy = "fin" };
        run.Status = RunStatuses.Succeeded;

        var controller = new PricingController(new OneRun(run), snapshots, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 2, Username = "fin", Role = Roles.Finance };

        var response = await controller.Save(run.Id, new SaveRunRequest { Replace = false }, CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(response);
        Assert.Equal(409, conflict.StatusCode);
        Assert.Contains("needsConfirm = True", conflict.Value!.ToString());
        Assert.False(run.Saved);

        db.ChangeTracker.Clear();
        var snap = Assert.Single(db.PriceSnapshots.Include(s => s.Items).ToList());
        Assert.Equal("first", snap.CreatedBy);
        Assert.Equal(100m, Assert.Single(snap.Items).LastPrice);
    }

    private sealed class OneRun : IPricingRunService
    {
        private readonly PricingRun _run;
        public OneRun(PricingRun run) => _run = run;
        public PricingRun Start(DateOnly date, string startedBy) => throw new NotSupportedException();
        public PricingRun? Get(Guid id) => id == _run.Id ? _run : null;
        public Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    }

    private static AuthorizationFilterContext FilterContext(string? role, IList<FilterDescriptor> descriptors)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUserService>(new FakeCurrentUser(role));
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        http.Request.Headers.Authorization = "Bearer tok";
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor { FilterDescriptors = descriptors });
        return new AuthorizationFilterContext(action, descriptors.Select(d => d.Filter).ToList());
    }

    private sealed class FakeCurrentUser : ICurrentUserService
    {
        private readonly string? _role;
        public FakeCurrentUser(string? role) => _role = role;

        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token)
            => Task.FromResult(_role == null ? null : new CurrentUserInfo { UserId = 1, Username = "u", Role = _role, Module = AppModules.Pricing });
    }
}
