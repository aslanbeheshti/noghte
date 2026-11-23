using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.BackgroundJobs;
using NSSemroonBranchApp.Infrastructure.ErpClient;
using NSSemroonBranchApp.Infrastructure.Persistence;
using BranchCurrentUserService = NSSemroonBranchApp.Infrastructure.Auth.CurrentUserService;

namespace NSSemroonBranchApp
{
    /// <summary>
    /// ثبت ماژول «شعبه» (اپ سابق NSSemroonBranchApp) داخل اپ واحد.
    /// APIها زیر /api/branch/...، صفحه‌ها زیر /branch/، جدول‌ها در schema "branch" همان دیتابیس.
    /// ورود/نشست مشترک است (/api/auth)؛ کنترلرهای شعبه با BranchAuthorize محافظت می‌شوند.
    /// </summary>
    public static class BranchModule
    {
        /// <summary>HttpClient نام‌دار ERP شعبه (جدا از کلاینت فقط‌خواندنی قیمت‌گذاری)</summary>
        public const string ErpHttpClient = "BranchErp";

        public const string DefaultErpBaseUrl = "https://nsshemroon-api.snappkitchen.ir";

        /// <summary>فضای نام کنترلرهای ماژول شعبه (برای پیشوند مسیر api/branch)</summary>
        public const string ControllersNamespace = "NSSemroonBranchApp.Controllers";

        private static List<string> _configWarnings = new();

        /// <summary>صفحه‌های اپ شعبه که قبلاً در ریشه بودند (index.html عمداً نیست: حالا صفحه‌ی ورود مشترک است)</summary>
        private static readonly HashSet<string> LegacyPages = new(StringComparer.OrdinalIgnoreCase)
        {
            "dashboard.html", "admin-shortage.html", "issuance.html", "monthly.html", "mrp.html",
            "requirement.html", "saleschanges.html", "transfer.html"
        };

        public static IServiceCollection AddBranchModule(this IServiceCollection services, IConfiguration configuration)
        {
            // شعب از Branch:Facilities؛ تنظیمات ناقص برنامه را متوقف نمی‌کند (فقط هشدار هنگام شروع)
            var facilitySettings = configuration.GetSection("Branch:Facilities").Get<FacilitySettings>() ?? new FacilitySettings();
            _configWarnings = FacilityIds.Configure(facilitySettings);

            // نسخه/زبان API از بخش مشترک ErpSettings؛ آدرس از Branch:ErpBaseUrl (پیش‌فرض nsshemroon-api)
            services.Configure<ErpSettings>(configuration.GetSection("ErpSettings"));
            services.PostConfigure<ErpSettings>(s =>
            {
                var url = configuration["Branch:ErpBaseUrl"];
                s.BaseUrl = (string.IsNullOrWhiteSpace(url) ? DefaultErpBaseUrl : url).Trim().TrimEnd('/');
                if (string.IsNullOrWhiteSpace(s.ApiVersion)) s.ApiVersion = "v1.0";
                if (string.IsNullOrWhiteSpace(s.AcceptLanguage)) s.AcceptLanguage = "fa";
            });
            // ERP سرور داخلی است: اتصال مستقیم، بی‌اعتنا به پراکسی/VPN ویندوز (مثل کلاینت قیمت‌گذاری)
            services.AddHttpClient(ErpHttpClient)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false });
            services.AddScoped<IErpClientFactory, ErpClientFactory>();

            services.AddDbContext<BranchDbContext>(options =>
                options.UseSqlServer(configuration.GetConnectionString("DefaultConnection"),
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", BranchDbContext.Schema)));

            services.AddScoped<ICurrentUserService, BranchCurrentUserService>();
            services.AddScoped<IMrpService, MrpService>();
            services.AddScoped<IInventoryCorrectionService, InventoryCorrectionService>();
            // «کالاهای حذف‌شده از BOM» (۲۰۲۶-۱۱-۲۳): از تنظیم قیمت‌گذاری BomExcludedCodes (ISettingsService)
            services.AddScoped<IBomExplosionService>(sp => new BomExplosionService(
                sp.GetService<NSShemroonPricingApp.Application.Services.ISettingsService>()));
            services.AddScoped<IRequirementCalculationService, RequirementCalculationService>();
            services.AddScoped<ISalesForecastImportService, SalesForecastImportService>();
            services.AddScoped<ISafetyStockExcelService, SafetyStockExcelService>();
            services.AddScoped<IInventoryCountService, InventoryCountService>();
            services.AddScoped<IMonthlyInventoryService, MonthlyInventoryService>();
            services.AddScoped<ITransferService, TransferService>();
            services.AddScoped<IIssuanceService, IssuanceService>();
            services.AddScoped<ISalesActualImportService, SalesActualImportService>();
            services.AddScoped<ISalesConsumptionCalculationService, SalesConsumptionCalculationService>();
            services.AddScoped<IDailyLedgerService, DailyLedgerService>();
            services.AddScoped<IFacilityErpCredentialResolver, FacilityErpCredentialResolver>();
            services.AddScoped<IMultiFacilityLedgerService, MultiFacilityLedgerService>();
            services.AddScoped<IDayClosureService, DayClosureService>();
            services.AddScoped<IItemMetadataLookupService, ItemMetadataLookupService>();
            services.AddScoped<IAdminShortageAggregationService, AdminShortageAggregationService>();
            services.AddScoped<IBranchOrderService, BranchOrderService>();
            // «سفارش غذای پرسنلی» (۲۰۲۶-۱۱-۰۷): انبار مبدأ از تنظیم قیمت‌گذاری StaffMealFacilityId (ISettingsService)
            services.AddScoped<IStaffMealService, StaffMealService>();
            // «لات سایز کالاها» (۲۰۲۶-۱۱-۰۹): کاتالوگ فقط‌خواندنی ERP + لات هر کالا (فقط ادمین کل)
            services.AddScoped<IItemLotSizeService, ItemLotSizeService>();
            // «انحراف مصرف روزانه» (۲۰۲۶-۱۱-۲۲): فروش سپیدز از پل پنل مرکزی (IConsumptionVarianceSource)، تنها نوشتن ERP = حواله‌ی فروش purpose 9
            services.AddScoped<IConsumptionVarianceService>(sp => new ConsumptionVarianceService(
                sp.GetRequiredService<BranchDbContext>(), sp.GetRequiredService<IErpClientFactory>(), sp.GetRequiredService<IFacilityErpCredentialResolver>(),
                sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.IConsumptionVarianceSource>(),
                sp.GetService<ILogger<ConsumptionVarianceService>>(),
                settings: sp.GetService<NSShemroonPricingApp.Application.Services.ISettingsService>()));
            // «فروش واقعی ← دریافت از سپیدز» (۲۰۲۶-۱۱-۲۲): همان پل سپیدز (فقط خواندن) + متادیتای ERP ایمپورت اکسل (فقط GET)
            services.AddScoped<ISalesActualSepidzService>(sp => new SalesActualSepidzService(
                sp.GetRequiredService<BranchDbContext>(), sp.GetRequiredService<IErpClientFactory>(), sp.GetRequiredService<IFacilityErpCredentialResolver>(),
                sp.GetRequiredService<IItemMetadataLookupService>(),
                sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.IConsumptionVarianceSource>(),
                sp.GetService<ILogger<SalesActualSepidzService>>()));
            // «جمع‌بندی انحراف مصرف شعب» (فاز ۲، ۲۰۲۶-۱۱-۲۲): فقط خواندن snapshotهای ذخیره‌شده؛ بدون ERP و سپیدز
            services.AddScoped<IConsumptionVarianceAggregationService>(sp => new ConsumptionVarianceAggregationService(sp.GetRequiredService<BranchDbContext>()));
            // داشبورد شعبه «فروش در برابر مواد ارسالی از مرکز» (۲۰۲۶-۱۱-۰۹): SalesComparisonService پنل مرکزی، فقط ماه‌های تأیید نهایی
            services.AddScoped<BranchSalesShippedService>();
            // داشبورد شعبه: بخش دیتابیس (فوری) و بخش ERP (کش ۵ دقیقه‌ای هر شعبه در IMemoryCache)
            services.AddMemoryCache();
            services.AddScoped(sp => new BranchDashboardService(sp.GetRequiredService<BranchDbContext>()));
            services.AddScoped(sp => new BranchDashboardErpService(
                sp.GetRequiredService<BranchDbContext>(), sp.GetRequiredService<IErpClientFactory>(), sp.GetRequiredService<ITransferService>(),
                sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(), sp.GetRequiredService<ILogger<BranchDashboardErpService>>()));

            // snapshot شبانه‌ی موجودی شعب در همین میزبان (به وقت تهران)
            services.AddSingleton<DailyInventorySnapshotService>();
            services.AddHostedService(sp => sp.GetRequiredService<DailyInventorySnapshotService>());

            services.Configure<MvcOptions>(o => o.Conventions.Add(new BranchRouteConvention()));
            return services;
        }

        /// <summary>هشدارهای تنظیمات + مسیرهای کوتاه صفحه‌های شعبه.</summary>
        public static WebApplication UseBranchModule(this WebApplication app)
        {
            foreach (var w in _configWarnings) app.Logger.LogWarning("ماژول شعبه: {Warning}", w);

            // /branch و /branch/ → داشبورد شعبه؛ نشانی‌های قدیمی صفحه‌های اپ شعبه (ریشه) → زیر /branch/
            // (باید قبل از UseDefaultFiles/UseStaticFiles صدا زده شود)
            app.Use(async (context, next) =>
            {
                var path = context.Request.Path.Value ?? "";
                if (path.Equals("/branch", StringComparison.OrdinalIgnoreCase) || path.Equals("/branch/", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Redirect("/branch/dashboard.html");
                    return;
                }
                // مدیریت کاربران شعبه → صفحه‌ی مشترک کاربران هر دو ماژول
                if (path.Equals("/usermanagement.html", StringComparison.OrdinalIgnoreCase) || path.Equals("/branch/usermanagement.html", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Redirect("/users.html");
                    return;
                }
                if (path.Length > 1 && LegacyPages.Contains(path.Substring(1)))
                {
                    context.Response.Redirect("/branch" + path + context.Request.QueryString);
                    return;
                }
                await next();
            });
            return app;
        }
    }

    /// <summary>
    /// مسیر کنترلرهای شعبه را از api/... به api/branch/... می‌برد تا با APIهای قیمت‌گذاری تداخل نداشته باشد.
    /// </summary>
    public sealed class BranchRouteConvention : IControllerModelConvention
    {
        public void Apply(ControllerModel controller)
        {
            if (controller.ControllerType.Namespace != BranchModule.ControllersNamespace) return;
            foreach (var selector in controller.Selectors)
            {
                var route = selector.AttributeRouteModel;
                if (route?.Template == null) continue;
                var t = route.Template.TrimStart('/');
                if (t.StartsWith("api/branch/", StringComparison.OrdinalIgnoreCase)) continue;
                route.Template = t.StartsWith("api/", StringComparison.OrdinalIgnoreCase)
                    ? "api/branch/" + t.Substring(4)
                    : "api/branch/" + t;
            }
        }
    }
}
