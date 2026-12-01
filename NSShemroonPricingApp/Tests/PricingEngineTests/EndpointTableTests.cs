using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSSemroonBranchApp;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace PricingEngineTests;

/// <summary>
/// جدول endpointهای اپ واحد (همان کشف کنترلر و قرارداد مسیر MVC، بدون سرور):
/// مسیر+فعل تکراری نداریم، هر action برچسب احراز هویت صریح دارد، و APIهای شعبه زیر /api/branch/ هستند.
/// </summary>
public class EndpointTableTests
{
    private sealed record Endpoint(string Controller, string Action, string Verb, string Route, ControllerActionDescriptor Descriptor);

    private static readonly Lazy<List<Endpoint>> Table = new(Build);

    private static List<Endpoint> Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new DiagnosticListener("tests"));
        services.AddSingleton<DiagnosticSource>(sp => sp.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(new TestEnv());
        services.AddControllers(o => o.Filters.Add(new RequireExplicitAuthFilter()))
            .AddApplicationPart(typeof(AuthController).Assembly);
        services.Configure<MvcOptions>(o => o.Conventions.Add(new BranchRouteConvention()));
        using var sp = services.BuildServiceProvider();

        var list = new List<Endpoint>();
        foreach (var d in sp.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<ControllerActionDescriptor>())
        {
            var verbs = d.ActionConstraints?.OfType<HttpMethodActionConstraint>().SelectMany(c => c.HttpMethods).ToList() ?? new List<string>();
            if (verbs.Count == 0) verbs.Add("ANY");
            var route = "/" + (d.AttributeRouteInfo?.Template ?? "").TrimStart('/');
            foreach (var v in verbs) list.Add(new Endpoint(d.ControllerTypeInfo.FullName!, d.ActionName, v, route, d));
        }
        return list;
    }

    private sealed class TestEnv : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "NSShemroonPricingApp";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Production";
    }

    private static bool IsBranch(Endpoint e) => e.Descriptor.ControllerTypeInfo.Namespace == BranchModule.ControllersNamespace;

    private static string Normalize(string route)
        => System.Text.RegularExpressions.Regex.Replace(route.ToLowerInvariant(), @"\{[^}]+\}", "{}");

    [Fact]
    public void Table_HasBothModules()
    {
        Assert.Contains(Table.Value, e => IsBranch(e));
        Assert.Contains(Table.Value, e => !IsBranch(e));
        Assert.Contains(Table.Value, e => e.Route.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase) && e.Verb == "POST");
        Assert.Contains(Table.Value, e => e.Route.Equals("/api/auth/switch-module", StringComparison.OrdinalIgnoreCase) && e.Verb == "POST");
        Assert.Contains(Table.Value, e => e.Route.Equals("/api/auth/branch-users", StringComparison.OrdinalIgnoreCase) && e.Verb == "GET");
    }

    [Fact]
    public void NoDuplicateRouteAndVerb()
    {
        var dups = Table.Value
            .GroupBy(e => e.Verb + " " + Normalize(e.Route))
            .Where(g => g.Count() > 1)
            .Select(g => g.Key + " ← " + string.Join(", ", g.Select(e => e.Controller + "." + e.Action)))
            .ToList();
        Assert.True(dups.Count == 0, string.Join("\n", dups));
    }

    [Fact]
    public void EveryAction_HasExplicitAuth()
    {
        var missing = new List<string>();
        foreach (var e in Table.Value)
        {
            var meta = e.Descriptor.EndpointMetadata;
            var ok = meta.Any(m => m is RoleAuthorizeAttribute || m is BranchAuthorizeAttribute || m is IAllowAnonymous)
                     // SessionAuthorize (هر ماژول) فقط برای /api/auth مشترک
                     || (meta.Any(m => m is SessionAuthorizeAttribute) && e.Descriptor.ControllerTypeInfo.AsType() == typeof(AuthController))
                     // UserAdminAuthorize (نشست هر ماژول + اجازه‌ی مدیریت کاربران) فقط برای صفحه‌ی مشترک کاربران
                     || (meta.Any(m => m is UserAdminAuthorizeAttribute) && e.Descriptor.ControllerTypeInfo.AsType() == typeof(AdminUsersController));
            if (!ok) missing.Add(e.Verb + " " + e.Route + " (" + e.Controller + "." + e.Action + ")");
        }
        Assert.True(missing.Count == 0, "بدون برچسب احراز هویت:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void GlobalRequireExplicitAuthFilter_PassesEveryDiscoveredAction()
    {
        // همان فیلتر سراسری Program.cs روی descriptor واقعی هر action؛ اگر برچسبی IExplicitAuthMetadata را از دست بدهد
        // (مثلاً BranchAuthorize)، فیلتر 401 می‌دهد و این تست قرمز می‌شود
        var filter = new RequireExplicitAuthFilter();
        var blocked = new List<string>();
        var descriptors = Table.Value.Select(e => e.Descriptor).Distinct().ToList();
        Assert.True(descriptors.Count >= 50, "actions=" + descriptors.Count);
        foreach (var d in descriptors)
        {
            var context = new AuthorizationFilterContext(new ActionContext(new DefaultHttpContext(), new RouteData(), d), d.FilterDescriptors.Select(f => f.Filter).ToList());
            filter.OnAuthorization(context);
            if (context.Result != null) blocked.Add(d.ControllerTypeInfo.FullName + "." + d.ActionName + " → " + context.Result.GetType().Name);
        }
        Assert.True(blocked.Count == 0, "فیلتر سراسری این actionها را می‌بندد:\n" + string.Join("\n", blocked));

        // و فیلتر واقعاً می‌بندد: action بدون برچسب احراز هویت
        var bare = new AuthorizationFilterContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), new ControllerActionDescriptor { EndpointMetadata = new List<object>() }),
            new List<IFilterMetadata>());
        filter.OnAuthorization(bare);
        Assert.IsType<UnauthorizedObjectResult>(bare.Result);
    }

    [Fact]
    public void AnonymousEndpoints_AreExactlyTheKnownOnes()
    {
        var anon = Table.Value
            .Where(e => e.Descriptor.EndpointMetadata.Any(m => m is IAllowAnonymous))
            .Select(e => e.Verb + " " + e.Route.ToLowerInvariant())
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(new[] { "GET /api/auth/branch-users", "GET /api/branch/healthcheck", "POST /api/auth/login" }, anon);
    }

    [Fact]
    public void BranchModule_PricingAndBranchAttributesDoNotMix()
    {
        foreach (var e in Table.Value)
        {
            var meta = e.Descriptor.EndpointMetadata;
            if (IsBranch(e)) Assert.DoesNotContain(meta, m => m is RoleAuthorizeAttribute);
            else Assert.DoesNotContain(meta, m => m is BranchAuthorizeAttribute);
        }
    }

    [Fact]
    public void BranchRoutes_AreUnderApiBranch_AndPricingRoutesAreNot()
    {
        foreach (var e in Table.Value)
        {
            if (IsBranch(e)) Assert.StartsWith("/api/branch/", e.Route, StringComparison.OrdinalIgnoreCase);
            else Assert.False(e.Route.StartsWith("/api/branch/", StringComparison.OrdinalIgnoreCase), e.Route);
        }
        // ابزار dev شعبه حذف شده؛ تنها /api/dev باقی‌مانده مال قیمت‌گذاری است که در تولید 404 می‌شود
        Assert.DoesNotContain(Table.Value, e => IsBranch(e) && e.Route.Contains("/dev", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BranchControllers_HaveClassLevelBranchAuthorize_AndAdminActionsRequireSuperAdmin()
    {
        var types = typeof(BranchModule).Assembly.GetTypes()
            .Where(t => t.Namespace == BranchModule.ControllersNamespace && typeof(ControllerBase).IsAssignableFrom(t)).ToList();
        Assert.NotEmpty(types);
        foreach (var t in types.Where(t => t.Name != "HealthCheckController"))
            Assert.True(t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Length == 1, t.Name);

        string[] RolesOf(Type t, string action)
        {
            var m = t.GetMethods().Single(x => x.Name == action);
            var attr = (BranchAuthorizeAttribute?)m.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).SingleOrDefault()
                       ?? (BranchAuthorizeAttribute)t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Single();
            return attr.AllowedRoles.ToArray();
        }
        var sales = types.Single(t => t.Name == "SalesCalculationController");
        foreach (var a in new[] { "CloseDay", "ReopenDay", "ClosePeriod" })
            if (sales.GetMethods().Any(x => x.Name == a)) Assert.Equal(new[] { "SuperAdmin" }, RolesOf(sales, a));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(types.Single(t => t.Name == "AdminShortageController"), "GetCombined"));
        var transfer = types.Single(t => t.Name == "TransferController");
        Assert.Equal(new[] { "Branch" }, RolesOf(transfer, "SaveDraft"));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(transfer, "Drafts"));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(transfer, "ApproveDraft"));
        var issuance = types.Single(t => t.Name == "IssuanceController");
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(issuance, "GetWasteReasonSettings"));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(issuance, "SetWasteReasonSettings"));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(issuance, "GetFacilityCostCenterSettings"));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(issuance, "SetFacilityCostCenterSettings"));
        // «سفارش غذای پرسنلی»: تعیین غذا و جست‌وجوی کالا فقط ادمین کل؛ تقویم و سفارش هر کاربر شعبه (سفارش ادمین کل در سرویس ۴۰۳)
        var staffMeal = types.Single(t => t.Name == "StaffMealController");
        foreach (var a in new[] { "Items", "AddMenuItem", "RemoveMenuItem", "RepeatWeek", "ResolveOrder" })
            Assert.Equal(new[] { "SuperAdmin" }, RolesOf(staffMeal, a));
        foreach (var a in new[] { "Week", "Order" })
            Assert.Empty(RolesOf(staffMeal, a));
        // «لات سایز کالاها»: همه‌ی actionها فقط ادمین کل (کاربر شعبه ۴۰۳)
        var lot = types.Single(t => t.Name == "ItemLotSizeController");
        foreach (var a in new[] { "Catalog", "Set", "Excel", "ImportExcel" })
            Assert.Equal(new[] { "SuperAdmin" }, RolesOf(lot, a));
        // «انحراف مصرف روزانه»: هر کاربر شعبه (گارد «دسترسی انحراف مصرف» در سرویس، ۴۰۳) و ادمین کل
        var cv = types.Single(t => t.Name == "ConsumptionVarianceController");
        foreach (var a in new[] { "Get", "FetchSales", "Preview", "PostSalesIssuance", "CheckSalesIssuance", "FreezeRequiredSales", "Compute", "Close", "Excel", "PreviewExcel" })
            Assert.Empty(RolesOf(cv, a));
        Assert.Equal(new[] { "SuperAdmin" }, RolesOf(cv, "Reopen"));
        // حواله‌ی مرحله‌ای (۲۰۲۶-۱۱-۲۳): «بستن بدون حواله» و برگرداندنش فقط ادمین کل
        foreach (var a in new[] { "CloseSalesItem", "UndoCloseSalesItem" })
            Assert.Equal(new[] { "SuperAdmin" }, RolesOf(cv, a));
        // «جمع‌بندی انحراف مصرف شعب» (فاز ۲): همه‌ی actionها فقط ادمین کل
        var acv = types.Single(t => t.Name == "AdminConsumptionVarianceController");
        foreach (var a in new[] { "Branches", "Summary", "Export" })
            Assert.Equal(new[] { "SuperAdmin" }, RolesOf(acv, a));
    }

    [Fact]
    public void InventoryCountClasses_Routes_RequireFacilityScopeAndExplicitRoles()
    {
        const string route = "/api/branch/inventorycountclasses";
        var endpoints = Table.Value.Where(e => Normalize(e.Route).StartsWith(route, StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "GET " + route, "GET " + route + "/items", "POST " + route + "/save" },
            endpoints.Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(value => value).ToArray());

        foreach (var endpoint in endpoints)
        {
            Assert.Contains(endpoint.Descriptor.FilterDescriptors, f => f.Filter is FacilityScopeAttribute);
            var authorization = Assert.IsType<BranchAuthorizeAttribute>(endpoint.Descriptor.FilterDescriptors
                .Where(f => f.Filter is BranchAuthorizeAttribute).OrderByDescending(f => f.Scope).First().Filter);
            Assert.Equal(Normalize(endpoint.Route) == route ? new[] { "Branch", "SuperAdmin" } : new[] { "SuperAdmin" },
                authorization.AllowedRoles);
        }
    }

    [Fact]
    public void AdminConsumptionVariance_Routes_AreReadOnlyAndFacilityScoped()
    {
        var eps = Table.Value.Where(e => e.Route.StartsWith("/api/branch/adminconsumptionvariance", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(new[]
        {
            "GET /api/branch/adminconsumptionvariance/branches",
            "GET /api/branch/adminconsumptionvariance/summary",
            "GET /api/branch/adminconsumptionvariance/summary/export"
        }, eps.Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.All(eps, e => Assert.Contains(e.Descriptor.FilterDescriptors, f => f.Filter is FacilityScopeAttribute));
    }

    [Fact]
    public void ConsumptionVariance_Routes_AreFacilityScoped()
    {
        var eps = Table.Value.Where(e => e.Route.StartsWith("/api/branch/consumptionvariance", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(new[]
        {
            "GET /api/branch/consumptionvariance",
            "GET /api/branch/consumptionvariance/excel",
            "GET /api/branch/consumptionvariance/preview",
            "GET /api/branch/consumptionvariance/preview/excel",
            "POST /api/branch/consumptionvariance/close",
            "POST /api/branch/consumptionvariance/compute",
            "POST /api/branch/consumptionvariance/fetch-sales",
            "POST /api/branch/consumptionvariance/reopen",
            "POST /api/branch/consumptionvariance/sales-issuance",
            "POST /api/branch/consumptionvariance/sales-issuance/check",
            "POST /api/branch/consumptionvariance/sales-issuance/close-item",
            "POST /api/branch/consumptionvariance/sales-issuance/freeze",
            "POST /api/branch/consumptionvariance/sales-issuance/undo-close-item"
        }, eps.Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.All(eps, e => Assert.Contains(e.Descriptor.FilterDescriptors, f => f.Filter is FacilityScopeAttribute));
    }

    [Fact]
    public void SalesActual_Routes_IncludeFetchSepidz_FacilityScoped_AnyBranchUser()
    {
        // «فروش واقعی ← دریافت از سپیدز» (۲۰۲۶-۱۱-۲۲): همان دسترسی ایمپورت اکسل (BranchAuthorize کلاس بدون نقش خاص + FacilityScope)
        var eps = Table.Value.Where(e => e.Route.StartsWith("/api/branch/salesactual", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(new[]
        {
            "GET /api/branch/salesactual",
            "GET /api/branch/salesactual/export",
            "GET /api/branch/salesactual/period",
            "GET /api/branch/salesactual/template",
            "POST /api/branch/salesactual",
            "POST /api/branch/salesactual/fetch-sepidz",
            "POST /api/branch/salesactual/import-excel"
        }, eps.Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        var fetch = eps.Single(e => e.Route.EndsWith("/fetch-sepidz", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("FetchSepidz", fetch.Action);
        Assert.Contains(fetch.Descriptor.FilterDescriptors, f => f.Filter is FacilityScopeAttribute);
        Assert.Contains(fetch.Descriptor.EndpointMetadata, m => m is BranchAuthorizeAttribute);
        Assert.DoesNotContain(fetch.Descriptor.EndpointMetadata, m => m is BranchAuthorizeAttribute a && a.AllowedRoles.Count > 0);

        // «خروجی اکسل» فروش واقعی روز (۲۰۲۶-۱۱-۲۳): همان دسترسی GET روز (BranchAuthorize بدون نقش + FacilityScope)
        var export = eps.Single(e => e.Route.EndsWith("/export", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Export", export.Action);
        Assert.Contains(export.Descriptor.FilterDescriptors, f => f.Filter is FacilityScopeAttribute);
        Assert.Contains(export.Descriptor.EndpointMetadata, m => m is BranchAuthorizeAttribute);
        Assert.DoesNotContain(export.Descriptor.EndpointMetadata, m => m is BranchAuthorizeAttribute a && a.AllowedRoles.Count > 0);
        Assert.Contains(export.Descriptor.Parameters, p => p.Name == "facilityId" && p.ParameterType == typeof(int));
    }

    [Fact]
    public void ItemLotSize_Routes()
    {
        var routes = Table.Value.Where(e => e.Route.StartsWith("/api/branch/itemlotsize", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/branch/itemlotsize",
            "GET /api/branch/itemlotsize/excel",
            "POST /api/branch/itemlotsize",
            "POST /api/branch/itemlotsize/import-excel"
        }, routes);
    }

    [Fact]
    public void SalesShipped_And_InvoicePeriodApprovals_Routes()
    {
        // داشبورد شعبه «فروش در برابر مواد ارسالی از مرکز»: هر کاربر شعبه (فقط شعبه‌ی خودش، FacilityScope)
        var branch = Table.Value.Where(e => e.Route.StartsWith("/api/branch/salesshipped", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Verb + " " + Normalize(e.Route)).ToList();
        Assert.Equal(new[] { "GET /api/branch/salesshipped" }, branch);
        var ep = Table.Value.Single(x => x.Route.Equals("/api/branch/SalesShipped", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ep.Descriptor.FilterDescriptors, f => f.Filter is FacilityScopeAttribute);
        Assert.Empty(((BranchAuthorizeAttribute)ep.Descriptor.EndpointMetadata.Single(m => m is BranchAuthorizeAttribute)).AllowedRoles);

        // «تأیید نهایی فاکتورها»: فقط Admin و Finance
        var routes = Table.Value.Where(x => x.Controller == typeof(InvoicePeriodApprovalsController).FullName)
            .Select(x => x.Verb + " " + Normalize(x.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/invoice-period-approvals",
            "POST /api/invoice-period-approvals/approve",
            "POST /api/invoice-period-approvals/withdraw"
        }, routes);
        var attr = (RoleAuthorizeAttribute)typeof(InvoicePeriodApprovalsController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
        var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.Equal(new[] { "Admin", "Finance" }, (string[])field.GetValue(attr)!);
        foreach (var a in new[] { "Grid", "Approve", "Withdraw" })
            Assert.Empty(typeof(InvoicePeriodApprovalsController).GetMethod(a)!.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false));
    }

    [Fact]
    public void StaffMeal_Routes()
    {
        var routes = Table.Value.Where(e => e.Route.StartsWith("/api/branch/staffmeal", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "DELETE /api/branch/staffmeal/menu/{}",
            "GET /api/branch/staffmeal/items",
            "GET /api/branch/staffmeal/week",
            "POST /api/branch/staffmeal/menu",
            "POST /api/branch/staffmeal/menu/repeat-week",
            "POST /api/branch/staffmeal/orders",
            "POST /api/branch/staffmeal/orders/{}/resolve"
        }, routes);
    }

    [Fact]
    public void UserManagement_IsOneSharedApi_OldEndpointsRemoved()
    {
        // صفحه‌ی مشترک کاربران جایگزین /api/users (قیمت‌گذاری) و /api/branch/UserManagement (شعبه) شد
        Assert.DoesNotContain(Table.Value, e => e.Route.Equals("/api/users", StringComparison.OrdinalIgnoreCase) || e.Route.StartsWith("/api/users/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Table.Value, e => e.Route.StartsWith("/api/branch/usermanagement", StringComparison.OrdinalIgnoreCase));
        var admin = Table.Value.Where(e => e.Route.StartsWith("/api/admin/users", StringComparison.OrdinalIgnoreCase)).Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/admin/users", "POST /api/admin/users", "POST /api/admin/users/{}/impersonate",
            "PUT /api/admin/users/{}/account", "PUT /api/admin/users/{}/branch", "PUT /api/admin/users/{}/pricing"
        }, admin);
        Assert.All(Table.Value.Where(e => e.Route.StartsWith("/api/admin/users", StringComparison.OrdinalIgnoreCase)),
            e => Assert.Contains(e.Descriptor.EndpointMetadata, m => m is UserAdminAuthorizeAttribute));
    }

    [Fact]
    public void Assistant_Routes_AllPricingRolesChat_AdminOnlySettings()
    {
        var routes = Table.Value.Where(e => e.Route.StartsWith("/api/assistant", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Verb + " " + e.Route.ToLowerInvariant()).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "GET /api/assistant/settings", "GET /api/assistant/status", "POST /api/assistant/chat", "POST /api/assistant/test-connection", "PUT /api/assistant/settings" }, routes);

        string[] RolesOf(string action)
        {
            var m = typeof(AssistantController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(AssistantController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        Assert.Equal(new[] { "Admin", "Finance", "Warehouse", "Viewer" }, RolesOf(nameof(AssistantController.Chat)));
        Assert.Equal(new[] { "Admin", "Finance", "Warehouse", "Viewer" }, RolesOf(nameof(AssistantController.Status)));
        Assert.Equal(new[] { "Admin" }, RolesOf(nameof(AssistantController.GetSettings)));
        Assert.Equal(new[] { "Admin" }, RolesOf(nameof(AssistantController.SaveSettings)));
        Assert.Equal(new[] { "Admin" }, RolesOf(nameof(AssistantController.TestConnection)));
    }

    [Fact]
    public void Hifo_Routes_RunAndSaveAdminFinance_SavedViewableByViewer()
    {
        // فقط HifoController (تب فودکاست کنترلر جدای خودش را دارد؛ آزمون جدا در HifoFoodCost_Routes)
        var routes = Table.Value.Where(e => e.Route.StartsWith("/api/hifo", StringComparison.OrdinalIgnoreCase) && e.Controller == typeof(HifoController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/hifo/range/latest", "GET /api/hifo/range/{}",
            "GET /api/hifo/runs/{}", "GET /api/hifo/runs/{}/excel", "GET /api/hifo/runs/{}/rows/{}",
            "GET /api/hifo/saved", "GET /api/hifo/saved/{}", "GET /api/hifo/saved/{}/excel", "GET /api/hifo/saved/{}/rows/{}",
            "POST /api/hifo/range", "POST /api/hifo/range/{}/cancel",
            "POST /api/hifo/runs", "POST /api/hifo/runs/{}/save"
        }, routes);

        string[] RolesOf(string action)
        {
            var m = typeof(HifoController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        foreach (var a in new[] { "Start", "Get", "GetDetail", "Save", "Excel", "SavedExcel", "StartRange", "LatestRange", "GetRange", "CancelRange" })
            Assert.Equal(new[] { "Admin", "Finance" }, RolesOf(a));
        foreach (var a in new[] { "Saved", "GetSaved", "GetSavedDetail" })
            Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(a));
        // فقط خواندن ERP: هیچ PUT/DELETE
        Assert.DoesNotContain(routes, r => r.StartsWith("PUT ") || r.StartsWith("DELETE "));
    }

    [Fact]
    public void HifoFoodCost_Routes_ViewAllThree_FetchAdminFinance_LinkEditAdmin()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(HifoFoodCostController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/hifo/food-cost", "GET /api/hifo/food-cost/dish/{}", "GET /api/hifo/food-cost/dish/{}/excel", "GET /api/hifo/food-cost/excel", "GET /api/hifo/food-cost/fetch/latest", "GET /api/hifo/food-cost/fetch/{}",
            "GET /api/hifo/item-maps", "GET /api/hifo/item-maps/candidates",
            "POST /api/hifo/food-cost/fetch", "PUT /api/hifo/item-maps"
        }, routes);
        // هیچ مسیر تکراری با HifoController
        var all = Table.Value.Where(e => e.Route.StartsWith("/api/hifo", StringComparison.OrdinalIgnoreCase)).Select(e => e.Verb + " " + Normalize(e.Route)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());

        string[] RolesOf(string action)
        {
            var m = typeof(HifoFoodCostController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoFoodCostController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        foreach (var a in new[] { "FoodCost", "GetItemMaps", "DishBreakdown" })
            Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(a));
        foreach (var a in new[] { "Excel", "Fetch", "FetchStatus", "FetchLatest", "DishBreakdownExcel" })
            Assert.Equal(new[] { "Admin", "Finance" }, RolesOf(a));
        foreach (var a in new[] { "SaveItemMaps", "Candidates" })
            Assert.Equal(new[] { "Admin" }, RolesOf(a));
    }

    [Fact]
    public void SepidzChannelSales_Routes_ViewAllThree_MapEditAdminFinance()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(SepidzChannelSalesController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "GET /api/sepidz-channel-sales", "GET /api/sepidz-channel-sales/map", "PUT /api/sepidz-channel-sales/map" }, routes);

        string[] RolesOf(string action)
        {
            var m = typeof(SepidzChannelSalesController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(SepidzChannelSalesController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        foreach (var a in new[] { "Report", "GetMap" })
            Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(a));
        // Viewer نگاشت را ویرایش نمی‌کند (۴۰۳)
        Assert.Equal(new[] { "Admin", "Finance" }, RolesOf("SaveMap"));
    }

    [Fact]
    public void HifoBrandMenu_Routes_ViewAllThree_EditAdminFinance()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(HifoBrandMenuController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "DELETE /api/hifo/brands/{}", "DELETE /api/hifo/menus/{}",
            "GET /api/hifo/assignments/dishes", "GET /api/hifo/assignments/{}",
            "GET /api/hifo/brand-menu-report", "GET /api/hifo/brand-menu-report/excel", "GET /api/hifo/brands",
            "POST /api/hifo/assignments", "POST /api/hifo/brands", "POST /api/hifo/brands/seed", "POST /api/hifo/menus",
            "PUT /api/hifo/brands/{}", "PUT /api/hifo/menus/{}"
        }, routes);
        // هیچ مسیر تکراری در api/hifo
        var all = Table.Value.Where(e => e.Route.StartsWith("/api/hifo", StringComparison.OrdinalIgnoreCase)).Select(e => e.Verb + " " + Normalize(e.Route)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());

        string[] RolesOf(string action)
        {
            var m = typeof(HifoBrandMenuController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoBrandMenuController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        foreach (var a in new[] { "GetBrands", "GetDishes", "GetHistory", "Report" })
            Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(a));
        foreach (var a in new[] { "CreateBrand", "UpdateBrand", "DeleteBrand", "Seed", "CreateMenu", "UpdateMenu", "DeleteMenu", "Assign", "Excel" })
            Assert.Equal(new[] { "Admin", "Finance" }, RolesOf(a));
    }

    [Fact]
    public async Task PurchaseCostVariance_RoutesAreReadOnlyAndAdminFinanceOnly()
    {
        var controller = typeof(PurchaseCostVarianceController);
        var endpoints = Table.Value.Where(e => e.Controller == controller.FullName).OrderBy(e => e.Route).ToArray();
        Assert.Equal(new[] { "GET /api/purchase-cost-variance/items", "GET /api/purchase-cost-variance/report" },
            endpoints.Select(e => e.Verb + " " + Normalize(e.Route)));
        foreach (var e in endpoints)
        {
            Assert.Equal(200, await PlatformMatrixTests.StatusFor(controller, e.Action, "Admin"));
            Assert.Equal(200, await PlatformMatrixTests.StatusFor(controller, e.Action, "Finance"));
            Assert.Equal(403, await PlatformMatrixTests.StatusFor(controller, e.Action, "Warehouse"));
            Assert.Equal(403, await PlatformMatrixTests.StatusFor(controller, e.Action, "Viewer"));
            Assert.Equal(401, await PlatformMatrixTests.StatusFor(controller, e.Action, null));
        }
    }

    [Fact]
    public void ErpStatusReport_Routes_ViewAllThree_ComputeAdminFinance_NoPutDelete()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(ErpStatusReportController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/erp-status-report", "GET /api/erp-status-report/excel", "GET /api/erp-status-report/jobs/{}",
            "GET /api/erp-status-report/report", "POST /api/erp-status-report/compute"
        }, routes);

        string[] RolesOf(string action)
        {
            var m = typeof(ErpStatusReportController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(ErpStatusReportController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        foreach (var a in new[] { "List", "Report", "Excel" })
            Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(a));
        foreach (var a in new[] { "Compute", "Job" })
            Assert.Equal(new[] { "Admin", "Finance" }, RolesOf(a));
    }

    [Fact]
    public void HifoModel2_Routes_ViewAllThree_ComputeAndExcelAdminFinance_ReadOnly()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(HifoModel2Controller).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            "GET /api/hifo/model2/dish/{}", "GET /api/hifo/model2/dish/{}/excel", "GET /api/hifo/model2/excel", "GET /api/hifo/model2/options",
            "GET /api/hifo/model2/result", "GET /api/hifo/model2/runs/{}", "GET /api/hifo/model2/runs/{}/result",
            "POST /api/hifo/model2/runs"
        }, routes);
        // هیچ مسیر تکراری در api/hifo؛ هیچ PUT/DELETE (چیزی ذخیره نمی‌شود)
        var all = Table.Value.Where(e => e.Route.StartsWith("/api/hifo", StringComparison.OrdinalIgnoreCase)).Select(e => e.Verb + " " + Normalize(e.Route)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.DoesNotContain(routes, r => r.StartsWith("PUT ") || r.StartsWith("DELETE "));

        string[] RolesOf(string action)
        {
            var m = typeof(HifoModel2Controller).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoModel2Controller).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        foreach (var a in new[] { "Result", "Dish", "Options" })
            Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(a));
        foreach (var a in new[] { "Start", "Status", "RunResult", "Excel", "DishExcel" })
            Assert.Equal(new[] { "Admin", "Finance" }, RolesOf(a));
    }

    [Fact]
    public void HifoChannelFoodCost_Routes_ReportAllThree_ExcelAdminFinance_ReadOnly()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(HifoChannelFoodCostController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "GET /api/hifo/channel-food-cost", "GET /api/hifo/channel-food-cost/excel", "GET /api/hifo/channel-food-cost/standard-sale-price" }, routes);
        var all = Table.Value.Where(e => e.Route.StartsWith("/api/hifo", StringComparison.OrdinalIgnoreCase)).Select(e => e.Verb + " " + Normalize(e.Route)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());

        string[] RolesOf(string action)
        {
            var m = typeof(HifoChannelFoodCostController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoChannelFoodCostController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf("Report"));
        Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf("StandardSalePrice"));
        Assert.Equal(new[] { "Admin", "Finance" }, RolesOf("Excel"));
    }

    [Fact]
    public void HifoCostTrend_Routes_ViewAllThree_StartModel2AdminFinance_NoWarehouse()
    {
        var routes = Table.Value.Where(e => e.Controller == typeof(HifoCostTrendController).FullName)
            .Select(e => e.Verb + " " + Normalize(e.Route)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "GET /api/hifo/cost-trend", "POST /api/hifo/cost-trend/model2" }, routes);
        var all = Table.Value.Where(e => e.Route.StartsWith("/api/hifo", StringComparison.OrdinalIgnoreCase)).Select(e => e.Verb + " " + Normalize(e.Route)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());

        string[] RolesOf(string action)
        {
            var m = typeof(HifoCostTrendController).GetMethod(action)!;
            var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                       ?? (RoleAuthorizeAttribute)typeof(HifoCostTrendController).GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
            var field = typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (string[])field.GetValue(attr)!;
        }
        Assert.Equal(new[] { "Admin", "Finance", "Viewer" }, RolesOf(nameof(HifoCostTrendController.Get)));
        Assert.Equal(new[] { "Admin", "Finance" }, RolesOf(nameof(HifoCostTrendController.StartModel2)));
    }

    [Fact]
    public void BranchActions_TakingAFacilityFromTheRequest_AreFacilityScoped()
    {
        // هر action شعبه که شعبه را از ورودی می‌گیرد (facilityId، facilityIds یا بدنه با FacilityId) باید FacilityScope داشته باشد
        var missing = new List<string>();
        var scoped = new List<string>();
        foreach (var e in Table.Value.Where(IsBranch))
        {
            var takesFacility = e.Descriptor.Parameters.Any(p =>
                (p.Name.Equals("facilityId", StringComparison.OrdinalIgnoreCase) && (p.ParameterType == typeof(int) || p.ParameterType == typeof(int?)))
                || (p.Name.Equals("facilityIds", StringComparison.OrdinalIgnoreCase) && p.ParameterType == typeof(string))
                || FacilityScopeAttribute.BodyFacilityProperty(p.ParameterType) != null);
            if (!takesFacility) continue;
            var has = e.Descriptor.EndpointMetadata.Any(m => m is FacilityScopeAttribute)
                      || e.Descriptor.FilterDescriptors.Any(f => f.Filter is FacilityScopeAttribute);
            (has ? scoped : missing).Add(e.Verb + " " + e.Route);
        }
        Assert.True(missing.Count == 0, "بدون FacilityScope:\n" + string.Join("\n", missing));
        // همان شکاف فاز ۳: SafetyStock، InventoryCount، MonthlyInventory، SalesForecast و SalesActual
        foreach (var r in new[] { "/api/branch/safetystock", "/api/branch/inventorycount", "/api/branch/monthlyinventory", "/api/branch/salesforecast", "/api/branch/salesactual" })
            Assert.Contains(scoped, x => x.EndsWith(r, StringComparison.OrdinalIgnoreCase));
        Assert.True(scoped.Count >= 20, "scoped=" + scoped.Count);
    }
}
