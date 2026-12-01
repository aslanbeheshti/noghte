using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    public class TestConnectionRequest
    {
        /// <summary>اگر خالی باشد، مقدار ذخیره‌شده استفاده می‌شود.</summary>
        public string? ErpBaseUrl { get; set; }
        public string? ErpApiVersion { get; set; }
        public string? ErpUsername { get; set; }
        public string? ErpPassword { get; set; }
        public bool? ErpUseSystemProxy { get; set; }
    }

    [ApiController]
    [Route("api/[controller]")]
    [RoleAuthorize(Roles.Admin)]
    public class SettingsController : ControllerBase
    {
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _erpFactory;
        private readonly ILogger<SettingsController> _logger;

        public SettingsController(ISettingsService settings, IErpClientFactory erpFactory, ILogger<SettingsController> logger)
        {
            _settings = settings;
            _erpFactory = erpFactory;
            _logger = logger;
        }

        /// <summary>GET /api/Settings — تنظیمات کامل (بدون رمز)، فقط Admin.</summary>
        [HttpGet]
        public async Task<IActionResult> Get(CancellationToken ct)
        {
            return Ok(await _settings.GetForUiAsync(ct));
        }

        [HttpPut]
        public async Task<IActionResult> Save([FromBody] SettingsUpdateRequest request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            var error = await _settings.SaveAsync(request, user.Username, ct);
            if (error != null) return BadRequest(new { message = error });
            return Ok(await _settings.GetForUiAsync(ct));
        }

        /// <summary>
        /// GET /api/settings/zero-cost-items — «کالاهای بی‌هزینه» ذخیره‌شده با عنوان از آخرین snapshot (فقط خواندن، فقط Admin).
        /// ?codes=... (اختیاری) = عنوان کدهای فرم ذخیره‌نشده.
        /// </summary>
        [HttpGet("zero-cost-items")]
        public async Task<IActionResult> ZeroCostItems([FromQuery] string? codes, [FromServices] NSShemroonPricingApp.Infrastructure.Persistence.AppDbContext db, CancellationToken ct)
        {
            // سقف: ۲۰۰ کد × ۵۰ نویسه + جداکننده‌ها
            if (codes != null && codes.Length > ZeroCostCodeList.MaxQueryLength)
                return BadRequest(new { message = "فهرست کدها بیش از حد طولانی است." });
            var raw = codes ?? (await _settings.GetAsync(ct)).ZeroCostCodes;
            return Ok(await SettingsService.ZeroCostItemsAsync(db, raw, ct));
        }

        /// <summary>
        /// POST /api/Settings/test-connection — «تست اتصال»: ورود به ERP و خواندن انبارها و دوره‌های مالی.
        /// مقادیر واردشده در فرم (اگر هست) بر مقادیر ذخیره‌شده اولویت دارند؛ رمز خالی = رمز ذخیره‌شده.
        /// </summary>
        [HttpPost("test-connection")]
        public async Task<IActionResult> TestConnection([FromBody] TestConnectionRequest? request, CancellationToken ct)
        {
            var saved = await _settings.GetAsync(ct);
            var savedConn = _settings.GetConnection(saved);

            var conn = new ErpConnection
            {
                BaseUrl = ErpUrl.Normalize(Pick(request?.ErpBaseUrl, saved.ErpBaseUrl)),
                ApiVersion = Pick(request?.ErpApiVersion, saved.ErpApiVersion),
                Username = Pick(request?.ErpUsername, saved.ErpUsername),
                UseSystemProxy = request?.ErpUseSystemProxy ?? saved.ErpUseSystemProxy
            };
            if (!string.IsNullOrEmpty(request?.ErpPassword))
            {
                conn.Password = request!.ErpPassword!;
            }
            else if (savedConn != null)
            {
                // رمز ذخیره‌شده فقط به همان آدرس و همان کاربر ذخیره‌شده فرستاده می‌شود
                if (!SettingsService.SameErpTarget(conn.BaseUrl, conn.Username, saved.ErpBaseUrl, saved.ErpUsername))
                    return BadRequest(new { message = SettingsService.ErpPasswordRequiredMessage });
                conn.Password = savedConn.Password;
            }
            if (string.IsNullOrWhiteSpace(conn.BaseUrl) || string.IsNullOrWhiteSpace(conn.Username) || string.IsNullOrEmpty(conn.Password))
                return BadRequest(new { message = "آدرس، نام کاربری و رمز ERP را وارد کنید." });

            try
            {
                var reader = _erpFactory.CreateReader(conn);
                var facilitiesTask = reader.GetFacilitiesAsync(ct);
                var periodsTask = reader.GetFinancialPeriodsAsync(ct);
                await Task.WhenAll(facilitiesTask, periodsTask);
                // enum هدف حواله برای «هدف حواله‌ی ملزومات مصرفی» (فقط خواندن؛ خطا اتصال را رد نمی‌کند → null)
                List<ErpEnumOption>? purposes = null;
                try { purposes = await reader.GetIssuancePurposesAsync(ct); }
                catch (Exception ex) when (ex is ErpException or HttpRequestException) { purposes = null; }

                return Ok(new
                {
                    issuancePurposes = purposes?
                        .Where(p => p.Code > 0)
                        .OrderBy(p => p.Code)
                        .Select(p => new { code = p.Code, title = string.IsNullOrWhiteSpace(p.Title) ? "#" + p.Code : p.Title!.Trim(), isActive = p.IsActive }),
                    facilities = facilitiesTask.Result
                        .OrderBy(f => f.Title)
                        .Select(f => new { id = f.Id, title = f.Title ?? ("#" + f.Id), branchTitle = f.BranchTitle }),
                    periods = periodsTask.Result
                        .OrderByDescending(p => p.StartDate)
                        .Select(p => new
                        {
                            id = p.Id,
                            title = string.IsNullOrWhiteSpace(p.Title) ? "دوره " + p.Id : p.Title,
                            startDay = TehranTime.DayOf(p.StartDate)?.ToString("yyyy-MM-dd"),
                            endDay = TehranTime.DayOf(p.EndDate)?.ToString("yyyy-MM-dd"),
                            status = p.Status
                        })
                });
            }
            catch (Exception ex) when (ex is ErpException or AggregateException)
            {
                _logger.LogWarning(ex, "تست اتصال ERP ناموفق بود");
                return BadRequest(new { message = PricingRunService.DescribeError(ex) });
            }
        }

        private static string Pick(string? input, string saved) => string.IsNullOrWhiteSpace(input) ? saved : input.Trim();
    }

    /// <summary>اطلاعات عمومی تنظیمات برای همه‌ی نقش‌ها (نام شرکت، واحد پول، وضعیت اتصال).</summary>
    [ApiController]
    [Route("api/settings/public")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse, Roles.Viewer)]
    public class PublicSettingsController : ControllerBase
    {
        private readonly ISettingsService _settings;

        public PublicSettingsController(ISettingsService settings)
        {
            _settings = settings;
        }

        [HttpGet]
        public async Task<IActionResult> Get(CancellationToken ct)
        {
            var s = await _settings.GetAsync(ct);
            var role = CurrentUserAccessor.Get(HttpContext).Role;
            return Ok(new
            {
                companyName = s.CompanyName,
                currency = s.Currency,
                erpConfigured = s.IsErpConfigured,
                referenceFacilityTitle = s.ReferenceFacilityTitle,
                hasReferenceFacility = s.ReferenceFacilityId != null,
                nightlyEnabled = s.NightlyEnabled,
                nightlyTime = s.NightlyTime,
                transferAutoIssue = s.TransferAutoIssue,
                transferInvoiceMethod = s.TransferInvoiceMethod,
                // فاکتور غذای پرسنلی (حواله‌های «انبار غذای پرسنلی» به شعب) روشن است
                staffMealEnabled = s.StaffMealActive,
                staffMealFacilityTitle = s.StaffMealActive ? s.StaffMealFacilityTitle : "",
                // برآورد مصرف پرسنلی مرکز (حواله‌های «ملزومات مصرفی» همان انبار) روشن است
                centerConsumptionEnabled = s.CenterConsumptionActive,
                centerConsumptionPurposeTitle = s.CenterConsumptionActive ? s.CenterConsumptionPurposeTitle : "",
                // درصد افزایش فقط برای Admin و Finance (انبار و مشاهده‌گر هرگز نمی‌بینند)
                defaultMarkupPct = Roles.CanSeeMarkup(role) ? s.DefaultMarkupPct : (decimal?)null,
                costComponents = _settings.CostComponents(s),
                todayTehran = TehranTime.Today().ToString("yyyy-MM-dd")
            });
        }
    }
}
