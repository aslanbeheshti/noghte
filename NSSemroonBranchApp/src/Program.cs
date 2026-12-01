using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.BackgroundJobs;
using NSSemroonBranchApp.Infrastructure.ErpClient;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.Configure<ErpSettings>(
    builder.Configuration.GetSection("ErpSettings"));

if (string.IsNullOrWhiteSpace(builder.Configuration["ErpSettings:BaseUrl"]))
    throw new InvalidOperationException("آدرس ERP (ErpSettings:BaseUrl) تنظیم نشده.");

var facilitySettings = builder.Configuration.GetSection("Facilities").Get<FacilitySettings>() ?? new FacilitySettings();
FacilityIds.Configure(facilitySettings);

builder.Services.AddHttpClient("ErpClient");

builder.Services.AddScoped<IErpClientFactory, ErpClientFactory>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

var encryptionKey = builder.Configuration["Security:ErpCredentialEncryptionKey"]
    ?? throw new InvalidOperationException("کلید رمزنگاری Security:ErpCredentialEncryptionKey در appsettings.json تنظیم نشده.");
builder.Services.AddSingleton(new ErpCredentialProtector(encryptionKey));

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IMrpService, MrpService>();
builder.Services.AddScoped<IInventoryCorrectionService, InventoryCorrectionService>();
builder.Services.AddScoped<IBomExplosionService, BomExplosionService>();
builder.Services.AddScoped<IRequirementCalculationService, RequirementCalculationService>();
builder.Services.AddScoped<ISalesForecastImportService, SalesForecastImportService>();
builder.Services.AddScoped<ISafetyStockExcelService, SafetyStockExcelService>();
builder.Services.AddScoped<IInventoryCountService, InventoryCountService>();
builder.Services.AddScoped<IMonthlyInventoryService, MonthlyInventoryService>();
builder.Services.AddScoped<IUserManagementService, UserManagementService>();
builder.Services.AddScoped<ITransferService, TransferService>();
builder.Services.AddScoped<IIssuanceService, IssuanceService>();
builder.Services.AddScoped<ISalesActualImportService, SalesActualImportService>();
builder.Services.AddScoped<ISalesConsumptionCalculationService, SalesConsumptionCalculationService>();
builder.Services.AddScoped<IDailyLedgerService, DailyLedgerService>();
builder.Services.AddScoped<IFacilityErpCredentialResolver, FacilityErpCredentialResolver>();
builder.Services.AddScoped<IMultiFacilityLedgerService, MultiFacilityLedgerService>();
builder.Services.AddScoped<IDayClosureService, DayClosureService>();
builder.Services.AddScoped<IItemMetadataLookupService, ItemMetadataLookupService>();
builder.Services.AddScoped<IAdminShortageAggregationService, AdminShortageAggregationService>();

builder.Services.AddSingleton<DailyInventorySnapshotService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DailyInventorySnapshotService>());

var app = builder.Build();

// ساخت اولین ادمین کل روی سرور تازه (فقط اگر هیچ SuperAdmin‌ای وجود نداشته باشد و Bootstrap تنظیم شده باشد).
// بعد از اولین اجرا، تیم فنی باید مقادیر Bootstrap را از تنظیمات سرور پاک کند.
var bootstrapUsername = app.Configuration["Bootstrap:SuperAdminUsername"];
var bootstrapPassword = app.Configuration["Bootstrap:SuperAdminPassword"];
if (!string.IsNullOrWhiteSpace(bootstrapUsername) && !string.IsNullOrWhiteSpace(bootstrapPassword))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (!db.BranchUsers.Any(u => u.Role == "SuperAdmin"))
    {
        db.BranchUsers.Add(new BranchUser
        {
            Username = bootstrapUsername,
            PasswordHash = PasswordHasher.Hash(bootstrapPassword),
            FacilityId = 0,
            FacilityName = "ادمین کل",
            Role = "SuperAdmin",
            HasAllFacilityAccess = true,
            IsActive = true
        });
        db.SaveChanges();
        app.Logger.LogWarning("اولین ادمین کل ساخته شد: {Username}. مقادیر Bootstrap را از تنظیمات پاک کنید.", bootstrapUsername);
    }
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    // ابزارهای تست (DevSeedController) روی سرور تولید نباید در دسترس باشند.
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

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthorization();

app.MapControllers();

app.Run();