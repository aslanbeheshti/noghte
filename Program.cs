using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.BackgroundJobs;
using NSShemroonPricingApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp;
using NSSemroonBranchApp.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// هر endpoint باید RoleAuthorize (قیمت‌گذاری)، BranchAuthorize (شعبه)، SessionAuthorize (/api/auth) یا صراحتاً AllowAnonymous داشته باشد
builder.Services.AddControllers(options => options.Filters.Add(new RequireExplicitAuthFilter()));
builder.Services.AddOpenApi(options =>
{
    // نام کلاس‌های هم‌نام دو ماژول (مثلاً CreateUserRequest) در سند OpenAPI تداخل نکنند
    options.CreateSchemaReferenceId = type =>
    {
        var id = Microsoft.AspNetCore.OpenApi.OpenApiOptions.CreateDefaultSchemaReferenceId(type);
        return id != null && type.Type.Namespace?.StartsWith("NSSemroonBranchApp", StringComparison.Ordinal) == true ? "Branch" + id : id;
    };
});

builder.Services.Configure<ErpSettings>(builder.Configuration.GetSection("ErpSettings"));
// ERP سرور داخلی است: پیش‌فرض اتصال مستقیم، بی‌اعتنا به پراکسی/VPN ویندوز (مثلاً xray روی 127.0.0.1:10809)
builder.Services.AddHttpClient(ErpClientFactory.DirectClient)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false });
// فقط اگر در تنظیمات «اتصال از طریق پراکسی ویندوز» روشن شود
builder.Services.AddHttpClient(ErpClientFactory.SystemProxyClient);
builder.Services.AddSingleton<IErpClientFactory, ErpClientFactory>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

var encryptionKey = builder.Configuration["Security:ErpCredentialEncryptionKey"];
if (string.IsNullOrWhiteSpace(encryptionKey))
    throw new InvalidOperationException("کلید رمزنگاری Security:ErpCredentialEncryptionKey در تنظیمات سرور تنظیم نشده.");
builder.Services.AddSingleton(new ErpCredentialProtector(encryptionKey));

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
// صفحه‌ی مشترک کاربران (/api/admin/users)
builder.Services.AddScoped<NSShemroonPricingApp.Application.Users.UserAdminService>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<ISnapshotService, SnapshotService>();
builder.Services.AddScoped<IOpeningBalanceStore, OpeningBalanceStore>();
builder.Services.AddScoped<IOpeningBalanceService, OpeningBalanceService>();
builder.Services.AddScoped<IPurchaseInvoiceCacheService, PurchaseInvoiceCacheService>();
builder.Services.AddScoped<ICentralStockService, CentralStockService>();
builder.Services.AddScoped<IInvoiceService, InvoiceService>();
builder.Services.AddScoped<IConsolidatedInvoiceService, ConsolidatedInvoiceService>();
builder.Services.AddScoped<ITransferInvoiceService, TransferInvoiceService>();
builder.Services.AddScoped<IManualPriceService, ManualPriceService>();
builder.Services.AddScoped<IItemKardexService, ItemKardexService>();
builder.Services.AddScoped<PurchaseCostVarianceService>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IErpStatusService>(sp =>
{
    var scopes = sp.GetRequiredService<IServiceScopeFactory>();
    return new ErpStatusService(sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<IErpClientFactory>(),
        sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(), sp.GetRequiredService<TimeProvider>(),
        async work =>
        {
            // گرم کردن در scope جدا (درخواست اصلی تمام شده است)؛ فقط وقتی منبع قیمت «داخل اپ» است کش فاکتور خرید لازم است
            using var scope = scopes.CreateScope();
            var s = scope.ServiceProvider;
            var settings = s.GetRequiredService<ISettingsService>();
            var ps = await settings.GetAsync();
            var conn = settings.GetConnection(ps);
            if (conn == null || ps.PriceSource != PriceSources.App) return;
            await work(s.GetRequiredService<IPurchaseInvoiceCacheService>(), s.GetRequiredService<IErpClientFactory>().CreateReader(conn));
        });
});
builder.Services.AddSingleton<IPricingRunService, PricingRunService>();
builder.Services.AddSingleton<IPricingRangeRunner, PricingRangeRunner>();
builder.Services.AddHostedService<NightlyPricingService>();
// ماژول «بهای تمام‌شده HIFO» (صفحه و جدول‌های خودش؛ بدون کار شبانه)
// یک نمونه‌ی HifoRunService: هم اجرای تک‌روزه (IHifoRunService) و هم جایگاه‌های سقف هم‌زمانی برای HIFO بازه‌ای (IHifoRunSlots)
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Hifo.HifoRunService>();
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Hifo.IHifoRunService>(sp => sp.GetRequiredService<NSShemroonPricingApp.Application.Hifo.HifoRunService>());
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Hifo.IHifoRunSlots>(sp => sp.GetRequiredService<NSShemroonPricingApp.Application.Hifo.HifoRunService>());
builder.Services.AddScoped<NSShemroonPricingApp.Application.Hifo.IHifoStore, NSShemroonPricingApp.Application.Hifo.HifoStore>();
// HIFO بازه‌ای: هر روز جدا محاسبه و ذخیره
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Hifo.IHifoRangeRunner, NSShemroonPricingApp.Application.Hifo.HifoRangeRunner>();

// سپیدز (نرم‌افزار رستورانی شعب): فقط خواندن گزارش فروش. اتصال مستقیم (بی‌اعتنا به پراکسی/VPN ویندوز)
builder.Services.AddHttpClient(NSShemroonPricingApp.Infrastructure.Sepidz.SepidzClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(60))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(15) });
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Sepidz.ISepidzClientFactory, NSShemroonPricingApp.Infrastructure.Sepidz.SepidzClientFactory>();
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.ISepidzSettingsService, NSShemroonPricingApp.Application.Sepidz.SepidzSettingsService>();
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.ISepidzSalesService>(sp => new NSShemroonPricingApp.Application.Sepidz.SepidzSalesService(
    sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.ISepidzSettingsService>(),
    sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.ISepidzClientFactory>()));
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.ISalesComparisonService, NSShemroonPricingApp.Application.Sepidz.SalesComparisonService>();
// «تأیید نهایی فاکتورها» (شعبه × ماه شمسی) — داشبورد شعبه فقط ماه‌های تأییدشده را نشان می‌دهد
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.IInvoicePeriodApprovalService, NSShemroonPricingApp.Application.Sepidz.InvoicePeriodApprovalService>();
// یک نمونه‌ی SepidzFetchRunner (یک قفل سراسری) برای فروش شعب و فروش کالا (فودکاست HIFO)
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Sepidz.SepidzFetchRunner>();
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Sepidz.ISepidzFetchRunner>(sp => sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.SepidzFetchRunner>());
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Sepidz.ISepidzItemFetchRunner>(sp => sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.SepidzFetchRunner>());
// «فودکاست ٪ (سپیدز)» ماژول HIFO: فروش کالا، اتصال کالا و محاسبه
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.ISepidzItemSalesService>(sp => new NSShemroonPricingApp.Application.Sepidz.SepidzItemSalesService(
    sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.ISepidzSettingsService>(),
    sp.GetRequiredService<NSShemroonPricingApp.Application.Sepidz.ISepidzClientFactory>()));
// «فروش کالا به تفکیک کانال» و نگاشت روش فروش سپیدز → کانال ERP (فاز A هزینه‌ی کانال)
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.ISepidzChannelSalesService, NSShemroonPricingApp.Application.Sepidz.SepidzChannelSalesService>();
// «انحراف مصرف روزانه» ماژول شعبه: فروش سپیدز یک شعبه-روز و آخرین HIFO (فقط خواندن از سپیدز)
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.IConsumptionVarianceSource, NSShemroonPricingApp.Application.Sepidz.ConsumptionVarianceSource>();
// «فروش واقعی روز» ماژول شعبه (۲۰۲۶-۱۱-۲۳): کد ERP و کد سپیدز هر PFA از دیتابیس اپ (فقط خواندن)
builder.Services.AddScoped<NSShemroonPricingApp.Application.Sepidz.ISalesActualCodeSource, NSShemroonPricingApp.Application.Sepidz.SalesActualCodeSource>();
builder.Services.AddScoped<NSShemroonPricingApp.Application.Hifo.IHifoFoodCostService>(sp => new NSShemroonPricingApp.Application.Hifo.HifoFoodCostService(sp.GetRequiredService<AppDbContext>()));
builder.Services.AddScoped<NSShemroonPricingApp.Application.Hifo.HifoStandardSalePriceService>();
// «جزئیات محاسبه»ی یک غذا در تب فودکاست: همان GetDailyAsync
builder.Services.AddScoped<NSShemroonPricingApp.Application.Hifo.IHifoDishBreakdownService>(sp => new NSShemroonPricingApp.Application.Hifo.HifoDishBreakdownService(
    sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<NSShemroonPricingApp.Application.Hifo.IHifoFoodCostService>()));
// «برند و منو» ماژول HIFO: برند → منو → تخصیص غذا و فودکاست ٪ هر منو/برند از همان ردیف‌های فودکاست
builder.Services.AddScoped<NSShemroonPricingApp.Application.Hifo.IHifoBrandMenuService>(sp => new NSShemroonPricingApp.Application.Hifo.HifoBrandMenuService(
    sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<NSShemroonPricingApp.Application.Hifo.IHifoFoodCostService>()));
// «فودکاست ٪ — مدل دوم»: BOM روز فروش × قیمت HIFO روز ارزیابی؛ محاسبه‌ی پس‌زمینه و کش حافظه (چیزی ذخیره نمی‌شود)
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Hifo.IHifoModel2RunService, NSShemroonPricingApp.Application.Hifo.HifoModel2RunService>();
// «گزارش وضعیت ERP» (پنل مرکزی ← گزارش‌ها): محاسبه‌ی پس‌زمینه (فقط GET از ERP) و ذخیره در dbo.ErpStatusReports
builder.Services.AddSingleton<IErpStatusReportRunService>(sp => new ErpStatusReportRunService(
    sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ILogger<ErpStatusReportRunService>>()));
builder.Services.AddHostedService<SepidzNightlyService>();

// دستیار هوشمند (Gemini): فقط ابزارهای فقط‌خواندنی؛ کلید API رمزنگاری‌شده در AppSettings («Assistant.*»).
// پیش‌فرض از پراکسی/VPN ویندوز (Gemini اینترنتی است)؛ با خاموش کردن «اتصال از طریق پراکسی» اتصال مستقیم، مثل ERP.
// timeout هر فراخوانی ۳۰ ثانیه در GeminiClient است؛ timeout کلاینت کمی بیشتر تا خطا «Timeout» تایپ‌شده باشد.
builder.Services.AddHttpClient(NSShemroonPricingApp.Application.Assistant.GeminiClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(35))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(15) });
builder.Services.AddHttpClient(NSShemroonPricingApp.Application.Assistant.GeminiClient.SystemProxyHttpClientName, c => c.Timeout = TimeSpan.FromSeconds(35));
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Assistant.IGeminiClient, NSShemroonPricingApp.Application.Assistant.GeminiClient>();
builder.Services.AddSingleton<NSShemroonPricingApp.Application.Assistant.AssistantRateLimiter>();
builder.Services.AddScoped<NSShemroonPricingApp.Application.Assistant.IAssistantSettingsService, NSShemroonPricingApp.Application.Assistant.AssistantSettingsService>();
builder.Services.AddScoped(sp => new NSShemroonPricingApp.Application.Assistant.AssistantToolExecutor(sp, sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<NSShemroonPricingApp.Application.Assistant.IAssistantService>(sp => new NSShemroonPricingApp.Application.Assistant.AssistantService(
    sp.GetRequiredService<NSShemroonPricingApp.Application.Assistant.IAssistantSettingsService>(),
    sp.GetRequiredService<NSShemroonPricingApp.Application.Assistant.IGeminiClient>(),
    sp.GetRequiredService<NSShemroonPricingApp.Application.Assistant.AssistantToolExecutor>(),
    sp.GetRequiredService<NSShemroonPricingApp.Application.Assistant.AssistantRateLimiter>(),
    sp.GetRequiredService<ILogger<NSShemroonPricingApp.Application.Assistant.AssistantService>>(),
    sp.GetRequiredService<TimeProvider>()));

// ماژول شعبه (اپ سابق NSSemroonBranchApp): DI، BranchDbContext (schema branch)، ERP شعبه، snapshot شبانه، مسیرهای api/branch
builder.Services.AddBranchModule(builder.Configuration);

var app = builder.Build();

// ساخت اولین Admin (قیمت‌گذاری Admin + پروفایل شعبه‌ی SuperAdmin) از Bootstrap؛ روی دیتابیس موجود فقط پروفایل شعبه‌ی جاافتاده‌ی ادمین Bootstrap.
// بعد از اولین اجرا، مقادیر Bootstrap را از تنظیمات سرور پاک کنید.
{
    using var scope = app.Services.CreateScope();
    try
    {
        foreach (var msg in IdentityBootstrap.Run(
                     scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                     scope.ServiceProvider.GetRequiredService<BranchDbContext>(),
                     app.Configuration["Bootstrap:AdminUsername"], app.Configuration["Bootstrap:AdminPassword"]))
            app.Logger.LogWarning("{Message}", msg);
    }
    catch (Microsoft.Data.SqlClient.SqlException ex)
    {
        app.Logger.LogError(ex, "دیتابیس آماده نیست؛ ابتدا «dotnet ef database update» را برای AppDbContext و سپس BranchDbContext اجرا کنید.");
        throw;
    }
}

// خودترمیمی همیشگی (مستقل از Bootstrap): هر Admin فعال پنل مرکزی بدون پروفایل شعبه، پروفایل «ادمین کل» شعبه می‌گیرد.
// پروفایل موجود (حتی غیرفعال/نقش Branch) دست نمی‌خورد. خطا (مثلاً schema branch هنوز ساخته نشده) فقط لاگ می‌شود.
{
    using var scope = app.Services.CreateScope();
    try
    {
        var (messages, failed) = IdentityBootstrap.EnsureAdminBranchProfiles(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            scope.ServiceProvider.GetRequiredService<BranchDbContext>());
        foreach (var msg in messages)
        {
            if (failed) app.Logger.LogError("{Message}", msg);
            else app.Logger.LogWarning("{Message}", msg);
        }
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "ساخت خودکار پروفایل «ادمین کل» شعبه برای Admin‌های پنل مرکزی انجام نشد.");
    }
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    // ابزارهای توسعه روی سرور تولید نباید در دسترس باشند.
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api/dev"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next();
    });
}

// نشانی‌ها: / ورود مشترک، /pricing/ اپ قیمت‌گذاری، /branch/ صفحه‌های شعبه
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    if (path.Equals("/pricing", StringComparison.OrdinalIgnoreCase))
    {
        // بدون اسلش آخر، مسیرهای نسبی css/js/img اپ قیمت‌گذاری از ریشه خوانده می‌شوند
        context.Response.Redirect("/pricing/");
        return;
    }
    if (path.Equals("/login.html", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/"); // صفحه‌ی ورود قدیمی قیمت‌گذاری
        return;
    }
    await next();
});
app.UseBranchModule();

app.UseDefaultFiles();
// html/js/css: مرورگر همیشه با سرور چک کند (ETag) تا بعد از هر به‌روزرسانی نسخه‌ی قدیمی از کش اجرا نشود
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var ext = Path.GetExtension(ctx.File.Name).ToLowerInvariant();
        if (ext is ".html" or ".js" or ".css")
            ctx.Context.Response.Headers.CacheControl = "no-cache";
    }
});

app.MapControllers();

app.Run();
