using System.Globalization;
using System.Reflection;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Application.Services
{
    /// <summary>درخواست ذخیره‌ی تنظیمات از صفحه‌ی «تنظیمات و اتصال».</summary>
    public class SettingsUpdateRequest
    {
        /// <summary>خالی = آدرس ذخیره‌شده حفظ شود (آدرس هرگز به مرورگر فرستاده نمی‌شود)</summary>
        public string? ErpBaseUrl { get; set; }
        public string? ErpApiVersion { get; set; }
        public string? ErpUsername { get; set; }
        /// <summary>خالی = رمز قبلی حفظ شود</summary>
        public string? ErpPassword { get; set; }
        public bool? ErpUseSystemProxy { get; set; }
        public int? ReferenceFacilityId { get; set; }
        public string? ReferenceFacilityTitle { get; set; }
        public int? PeriodId { get; set; }
        public string? TypeRaw { get; set; }
        public string? TypeSemi { get; set; }
        public string? TypeFinal { get; set; }
        public string? MultiVariantRule { get; set; }
        /// <summary>app / erp؛ null = مقدار قبلی حفظ شود</summary>
        public string? PriceSource { get; set; }
        public string? CompanyName { get; set; }
        public string? Currency { get; set; }
        public bool NightlyEnabled { get; set; } = true;
        public string? NightlyTime { get; set; }
        /// <summary>null = مقدار قبلی حفظ شود</summary>
        public bool? TransferAutoIssue { get; set; }
        /// <summary>avg / last؛ null = مقدار قبلی حفظ شود</summary>
        public string? TransferInvoiceMethod { get; set; }
        /// <summary>yyyy-MM-dd؛ "" = خالی (بدون صدور خودکار)؛ null = مقدار قبلی حفظ شود</summary>
        public string? TransferAutoIssueFrom { get; set; }
        /// <summary>«درصد افزایش پیش‌فرض» (۰ تا ۱۰۰۰)؛ null = مقدار قبلی حفظ شود</summary>
        public decimal? DefaultMarkupPct { get; set; }
        /// <summary>«انبار غذای پرسنلی» (شناسه‌ی انبار ERP)؛ ۰ = خاموش؛ null = مقدار قبلی حفظ شود</summary>
        public int? StaffMealFacilityId { get; set; }
        public string? StaffMealFacilityTitle { get; set; }
        /// <summary>«کالاهای بی‌هزینه»: کدها جدا با ویرگول یا خط جدید؛ "" = خالی؛ null = مقدار قبلی حفظ شود</summary>
        public string? ZeroCostCodes { get; set; }
        /// <summary>«کالاهای حذف‌شده از BOM»: کدها جدا با ویرگول یا خط جدید؛ "" = خالی (هیچ حذفی)؛ null = مقدار قبلی حفظ شود</summary>
        public string? BomExcludedCodes { get; set; }
        /// <summary>«گزارش وضعیت ERP»: آستانه‌ی دیرکرد حواله‌ی انتقال (روز، ۰ تا ۶۰)؛ null = مقدار قبلی حفظ شود</summary>
        public int? ErpStatusLateTransferDays { get; set; }
        /// <summary>«فلوهای گزارش وضعیت ERP» (فاز ۳)؛ null = مقدار قبلی حفظ شود</summary>
        public ErpStatusFlowConfig? ErpStatusFlows { get; set; }
    }

    /// <summary>یک گزینه‌ی خط تولید یا انبار برای تنظیم فلوها (از آخرین گزارش وضعیت ERP ذخیره‌شده؛ بدون فراخوانی ERP).</summary>
    public class ErpStatusOptionDto
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    /// <summary>یک کد «کالای بی‌هزینه» با عنوان از آخرین snapshot ذخیره‌شده (Found=false = «پیدا نشد»).</summary>
    public class ZeroCostItemDto
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public bool Found { get; set; }
        /// <summary>کالای BOM‌دار (نیمه‌ساخته/نهایی): تنظیم روی آن اثری ندارد (فقط کالای بدون BOM ۰ می‌شود)</summary>
        public bool HasBom { get; set; }
    }

    /// <summary>تنظیمات برای UI (بدون رمز).</summary>
    public class SettingsDto
    {
        /// <summary>آدرس ERP ذخیره شده است؛ خود آدرس به مرورگر فرستاده نمی‌شود (مثل رمز)</summary>
        public bool HasErpBaseUrl { get; set; }
        public string ErpApiVersion { get; set; } = string.Empty;
        public string ErpUsername { get; set; } = string.Empty;
        public bool HasErpPassword { get; set; }
        public bool ErpUseSystemProxy { get; set; }
        public int? ReferenceFacilityId { get; set; }
        public string ReferenceFacilityTitle { get; set; } = string.Empty;
        public int? PeriodId { get; set; }
        public string TypeRaw { get; set; } = string.Empty;
        public string TypeSemi { get; set; } = string.Empty;
        public string TypeFinal { get; set; } = string.Empty;
        public string MultiVariantRule { get; set; } = string.Empty;
        public string PriceSource { get; set; } = string.Empty;
        public string CompanyName { get; set; } = string.Empty;
        public string Currency { get; set; } = string.Empty;
        public bool NightlyEnabled { get; set; }
        public string NightlyTime { get; set; } = string.Empty;
        public bool TransferAutoIssue { get; set; }
        public string TransferInvoiceMethod { get; set; } = string.Empty;
        /// <summary>yyyy-MM-dd یا null</summary>
        public string? TransferAutoIssueFrom { get; set; }
        public decimal DefaultMarkupPct { get; set; }
        /// <summary>۰ = خاموش</summary>
        public int StaffMealFacilityId { get; set; }
        public string StaffMealFacilityTitle { get; set; } = string.Empty;
        /// <summary>ثابت در کد (۱۰ = ملزومات مصرفی)؛ فقط برای نمایش</summary>
        public int CenterConsumptionPurpose { get; set; }
        public string CenterConsumptionPurposeTitle { get; set; } = string.Empty;
        /// <summary>«کالاهای بی‌هزینه» (کدهای یکسان‌شده)</summary>
        public List<string> ZeroCostCodes { get; set; } = new();
        /// <summary>«کالاهای حذف‌شده از BOM» (کدهای یکسان‌شده؛ ذخیره‌نشده = پیش‌فرض ۱۰۱۲۰۰۱)</summary>
        public List<string> BomExcludedCodes { get; set; } = new();
        /// <summary>«گزارش وضعیت ERP»: آستانه‌ی دیرکرد حواله‌ی انتقال (روز)</summary>
        public int ErpStatusLateTransferDays { get; set; }
        /// <summary>«فلوهای گزارش وضعیت ERP» مؤثر (تنظیم یا پیش‌فرض)</summary>
        public ErpStatusFlowConfig ErpStatusFlows { get; set; } = ErpStatusFlowConfig.Defaults();
        /// <summary>true = تعریف فلوها پیش‌فرض است (تنظیم نشده یا خراب)</summary>
        public bool ErpStatusFlowsDefault { get; set; }
        /// <summary>کد خطوط تولید دیده‌شده در آخرین گزارش وضعیت ERP (برای انتخاب؛ ورود آزاد هم مجاز است)</summary>
        public List<ErpStatusOptionDto> ErpStatusLines { get; set; } = new();
        /// <summary>انبارهای آخرین گزارش وضعیت ERP (برای فهرست انبار فلوها)</summary>
        public List<ErpStatusOptionDto> ErpStatusFacilities { get; set; } = new();
        public List<CostComponentDto> CostComponents { get; set; } = new();
    }

    public class CostComponentDto
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public bool Enabled { get; set; }
        public decimal Value { get; set; }
        public string Unit { get; set; } = string.Empty;
    }

    public interface ISettingsService
    {
        Task<PricingSettings> GetAsync(CancellationToken ct = default);
        Task<SettingsDto> GetForUiAsync(CancellationToken ct = default);
        /// <returns>پیام خطا یا null اگر ذخیره شد</returns>
        Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default);
        /// <summary>اتصال ERP با رمز رمزگشایی‌شده (فقط در حافظه‌ی سرور)؛ null اگر اتصال کامل تنظیم نشده.</summary>
        ErpConnection? GetConnection(PricingSettings settings);
        string EncryptPassword(string plain);
        List<CostComponentDto> CostComponents(PricingSettings settings);
    }

    /// <summary>
    /// تنظیمات به‌صورت کلید/مقدار در جدول AppSettings: هر property از PricingSettings یک ردیف (مقدار JSON).
    /// </summary>
    public class SettingsService : ISettingsService
    {
        private static readonly PropertyInfo[] StoredProperties = typeof(PricingSettings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite)
            .ToArray();

        private static readonly JsonSerializerOptions StoreJson = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private readonly AppDbContext _db;
        private readonly ErpCredentialProtector _protector;

        public SettingsService(AppDbContext db, ErpCredentialProtector protector)
        {
            _db = db;
            _protector = protector;
        }

        public async Task<PricingSettings> GetAsync(CancellationToken ct = default)
        {
            var rows = await _db.AppSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
            var settings = new PricingSettings();
            foreach (var prop in StoredProperties)
            {
                if (!rows.TryGetValue(prop.Name, out var json)) continue;
                try
                {
                    prop.SetValue(settings, JsonSerializer.Deserialize(json, prop.PropertyType));
                }
                catch (JsonException)
                {
                    // مقدار خراب: پیش‌فرض می‌ماند
                }
            }

            // فاز ۱: اجزای هزینه همیشه غیرفعال و صفر
            settings.WasteEnabled = settings.OverheadEnabled = settings.LaborEnabled = false;
            settings.WastePercent = settings.OverheadAmount = settings.LaborAmount = 0;
            if (!PriceSources.IsValid(settings.PriceSource)) settings.PriceSource = PriceSources.App;
            if (!InvoiceMethods.IsValid(settings.TransferInvoiceMethod)) settings.TransferInvoiceMethod = InvoiceMethods.Avg;
            if (!Invoices.InvoiceService.IsValidMarkup(settings.DefaultMarkupPct)) settings.DefaultMarkupPct = 0;
            if (settings.StaffMealFacilityId < 0) settings.StaffMealFacilityId = 0;
            settings.StaffMealFacilityTitle ??= string.Empty;
            if (settings.ErpStatusLateTransferDays < 0 || settings.ErpStatusLateTransferDays > PricingSettings.MaxErpStatusLateTransferDays)
                settings.ErpStatusLateTransferDays = PricingSettings.DefaultErpStatusLateTransferDays;
            // تعریف خراب فلوها (JSON ناقص یا نامعتبر) = پیش‌فرض‌ها؛ گزارش «تعریف فلوها پیش‌فرض است» نشان می‌دهد
            if (settings.ErpStatusFlows != null && ErpStatusFlowConfig.Validate(settings.ErpStatusFlows) != null) settings.ErpStatusFlows = null;
            return settings;
        }

        public async Task<SettingsDto> GetForUiAsync(CancellationToken ct = default)
        {
            var s = await GetAsync(ct);
            var (lines, facilities) = await ErpStatusOptionsAsync(ct);
            return new SettingsDto
            {
                ErpStatusFlows = s.ErpStatusFlowsOrDefault,
                ErpStatusFlowsDefault = s.ErpStatusFlows == null,
                ErpStatusLines = lines,
                ErpStatusFacilities = facilities,
                HasErpBaseUrl = !string.IsNullOrWhiteSpace(s.ErpBaseUrl),
                ErpApiVersion = s.ErpApiVersion,
                ErpUsername = s.ErpUsername,
                HasErpPassword = !string.IsNullOrEmpty(s.ErpPasswordEncrypted),
                ErpUseSystemProxy = s.ErpUseSystemProxy,
                ReferenceFacilityId = s.ReferenceFacilityId,
                ReferenceFacilityTitle = s.ReferenceFacilityTitle,
                PeriodId = s.PeriodId,
                TypeRaw = s.TypeRaw,
                TypeSemi = s.TypeSemi,
                TypeFinal = s.TypeFinal,
                MultiVariantRule = s.MultiVariantRule,
                PriceSource = s.PriceSource,
                CompanyName = s.CompanyName,
                Currency = s.Currency,
                NightlyEnabled = s.NightlyEnabled,
                NightlyTime = s.NightlyTime,
                TransferAutoIssue = s.TransferAutoIssue,
                TransferInvoiceMethod = s.TransferInvoiceMethod,
                TransferAutoIssueFrom = s.TransferAutoIssueFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DefaultMarkupPct = s.DefaultMarkupPct,
                StaffMealFacilityId = s.StaffMealFacilityId,
                StaffMealFacilityTitle = s.StaffMealFacilityTitle,
                CenterConsumptionPurpose = s.CenterConsumptionPurpose,
                CenterConsumptionPurposeTitle = s.CenterConsumptionPurposeTitle,
                ZeroCostCodes = ZeroCostCodeList.Parse(s.ZeroCostCodes),
                BomExcludedCodes = ZeroCostCodeList.Parse(s.BomExcludedCodes),
                ErpStatusLateTransferDays = s.ErpStatusLateTransferDays,
                CostComponents = CostComponents(s)
            };
        }

        public List<CostComponentDto> CostComponents(PricingSettings s) => new()
        {
            new CostComponentDto { Key = "waste", Title = "ضایعات", Enabled = s.WasteEnabled, Value = s.WastePercent, Unit = "٪" },
            new CostComponentDto { Key = "overhead", Title = "سربار", Enabled = s.OverheadEnabled, Value = s.OverheadAmount, Unit = s.Currency },
            new CostComponentDto { Key = "labor", Title = "دستمزد", Enabled = s.LaborEnabled, Value = s.LaborAmount, Unit = s.Currency }
        };

        public async Task<string?> SaveAsync(SettingsUpdateRequest r, string updatedBy, CancellationToken ct = default)
        {
            var s = await GetAsync(ct);

            // آدرس فقط‌نوشتنی است: خالی = همان آدرس ذخیره‌شده
            var baseUrl = string.IsNullOrWhiteSpace(r.ErpBaseUrl) ? ErpUrl.Normalize(s.ErpBaseUrl) : ErpUrl.Normalize(r.ErpBaseUrl);
            if (baseUrl.Length > 0 &&
                (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
                return "آدرس پایه‌ی API معتبر نیست.";

            foreach (var code in new[] { r.TypeRaw, r.TypeSemi, r.TypeFinal })
            {
                if (!int.TryParse((code ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    return "کدهای نوع محصول باید عدد باشند.";
            }

            var rule = (r.MultiVariantRule ?? MultiVariantRules.Average).Trim();
            if (!MultiVariantRules.IsValid(rule)) return "قاعده‌ی چند واریانت معتبر نیست.";

            var priceSource = r.PriceSource == null ? s.PriceSource : r.PriceSource.Trim();
            if (!PriceSources.IsValid(priceSource)) return "منبع قیمت معتبر نیست.";

            var currency = (r.Currency ?? "ریال").Trim();
            if (currency != "ریال" && currency != "تومان") return "واحد پول باید ریال یا تومان باشد.";

            var nightly = (r.NightlyTime ?? "06:00").Trim();
            if (!TimeOnly.TryParseExact(nightly, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return "ساعت snapshot شبانه باید به شکل HH:mm باشد (مثلاً 06:00).";

            var transferMethod = r.TransferInvoiceMethod == null ? s.TransferInvoiceMethod : r.TransferInvoiceMethod.Trim();
            if (!InvoiceMethods.IsValid(transferMethod)) return "روش قیمت فاکتور حواله باید «میانگین متحرک» یا «آخرین قیمت خرید» باشد.";

            var autoFrom = s.TransferAutoIssueFrom;
            if (r.TransferAutoIssueFrom != null)
            {
                var raw = r.TransferAutoIssueFrom.Trim();
                if (raw.Length == 0) autoFrom = null;
                else if (DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var af)) autoFrom = af;
                else return "«صدور خودکار از تاریخ» معتبر نیست.";
            }

            var markup = r.DefaultMarkupPct ?? s.DefaultMarkupPct;
            if (!Invoices.InvoiceService.IsValidMarkup(markup)) return Invoices.InvoiceService.MarkupRangeMessage;

            // «انبار غذای پرسنلی»: null = قبلی؛ ۰ = خاموش؛ نباید همان انبار مرکزی باشد (حواله‌های آن فاکتور کالا می‌شوند)
            var mealFacility = r.StaffMealFacilityId ?? s.StaffMealFacilityId;
            if (mealFacility < 0) return "انبار غذای پرسنلی معتبر نیست.";
            var refAfter = r.ReferenceFacilityId is > 0 ? r.ReferenceFacilityId : null;
            if (mealFacility > 0 && mealFacility == refAfter) return "انبار غذای پرسنلی نباید همان انبار مرکزی باشد.";
            var mealTitle = r.StaffMealFacilityId == null ? s.StaffMealFacilityTitle : (r.StaffMealFacilityTitle ?? "").Trim();
            if (mealFacility == 0) mealTitle = "";
            else if (mealTitle.Length == 0) mealTitle = mealFacility == PricingSettings.DefaultStaffMealFacilityId ? PricingSettings.DefaultStaffMealFacilityTitle : "انبار #" + mealFacility.ToString(CultureInfo.InvariantCulture);
            if (mealTitle.Length > 200) mealTitle = mealTitle[..200];

            // «کالاهای بی‌هزینه»: null = قبلی؛ کدها یکسان‌سازی و یکتا ذخیره می‌شوند (کد ناشناخته هم ذخیره می‌شود)
            var zeroCodes = ZeroCostCodeList.Parse(r.ZeroCostCodes ?? s.ZeroCostCodes);
            if (zeroCodes.Count > ZeroCostCodeList.MaxCodes)
                return "حداکثر " + ZeroCostCodeList.MaxCodes.ToString(CultureInfo.InvariantCulture) + " کالای بی‌هزینه مجاز است.";
            if (zeroCodes.Any(c => c.Length > ZeroCostCodeList.MaxCodeLength))
                return "کد کالای بی‌هزینه حداکثر " + ZeroCostCodeList.MaxCodeLength.ToString(CultureInfo.InvariantCulture) + " نویسه است.";

            // «کالاهای حذف‌شده از BOM»: همان قالب و سقف‌های «کالاهای بی‌هزینه»؛ null = قبلی؛ "" = خالی
            var bomExcluded = ZeroCostCodeList.Parse(r.BomExcludedCodes ?? s.BomExcludedCodes);
            if (bomExcluded.Count > ZeroCostCodeList.MaxCodes)
                return "حداکثر " + ZeroCostCodeList.MaxCodes.ToString(CultureInfo.InvariantCulture) + " کالای حذف‌شده از BOM مجاز است.";
            if (bomExcluded.Any(c => c.Length > ZeroCostCodeList.MaxCodeLength))
                return "کد کالای حذف‌شده از BOM حداکثر " + ZeroCostCodeList.MaxCodeLength.ToString(CultureInfo.InvariantCulture) + " نویسه است.";

            var lateDays = r.ErpStatusLateTransferDays ?? s.ErpStatusLateTransferDays;
            if (lateDays < 0 || lateDays > PricingSettings.MaxErpStatusLateTransferDays)
                return LateTransferDaysMessage;

            // «فلوهای گزارش وضعیت ERP»: null = قبلی؛ انبار تازه‌انتخاب‌شده باید در انبارهای آخرین گزارش ذخیره‌شده باشد (اگر گزارشی هست).
            // فلویی که انبارش نسبت به مقدار ذخیره‌شده (یا پیش‌فرض) عوض نشده سنجیده نمی‌شود تا ذخیره‌ی تنظیمات دیگر شکست نخورد.
            var flows = s.ErpStatusFlows;
            if (r.ErpStatusFlows != null)
            {
                var (_, known) = await ErpStatusOptionsAsync(ct);
                var saved = s.ErpStatusFlowsOrDefault.Flows.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().FacilityId);
                var err = ErpStatusFlowConfig.Validate(r.ErpStatusFlows, known.Select(f => f.Id).ToHashSet(), saved);
                if (err != null) return err;
                flows = r.ErpStatusFlows;
            }

            var username = (r.ErpUsername ?? "").Trim();
            if (string.IsNullOrEmpty(r.ErpPassword) && !string.IsNullOrEmpty(s.ErpPasswordEncrypted) &&
                !SameErpTarget(baseUrl, username, s.ErpBaseUrl, s.ErpUsername))
                return ErpPasswordRequiredMessage;

            s.ErpBaseUrl = baseUrl;
            if (r.ErpUseSystemProxy is bool useProxy) s.ErpUseSystemProxy = useProxy;
            s.ErpApiVersion = string.IsNullOrWhiteSpace(r.ErpApiVersion) ? "v1.0" : r.ErpApiVersion.Trim();
            s.ErpUsername = username;
            if (!string.IsNullOrEmpty(r.ErpPassword))
            {
                s.ErpPasswordEncrypted = EncryptPassword(r.ErpPassword);
            }
            s.ReferenceFacilityId = r.ReferenceFacilityId is > 0 ? r.ReferenceFacilityId : null;
            s.ReferenceFacilityTitle = s.ReferenceFacilityId == null ? "" : (r.ReferenceFacilityTitle ?? "").Trim();
            s.PeriodId = r.PeriodId is > 0 ? r.PeriodId : null;
            s.TypeRaw = r.TypeRaw!.Trim();
            s.TypeSemi = r.TypeSemi!.Trim();
            s.TypeFinal = r.TypeFinal!.Trim();
            s.MultiVariantRule = rule;
            s.PriceSource = priceSource;
            s.CompanyName = string.IsNullOrWhiteSpace(r.CompanyName) ? PricingSettings.DefaultCompany : r.CompanyName.Trim();
            s.Currency = currency;
            s.NightlyEnabled = r.NightlyEnabled;
            s.NightlyTime = nightly;
            if (r.TransferAutoIssue != null) s.TransferAutoIssue = r.TransferAutoIssue.Value;
            s.TransferInvoiceMethod = transferMethod;
            s.TransferAutoIssueFrom = autoFrom;
            s.DefaultMarkupPct = markup;
            s.StaffMealFacilityId = mealFacility;
            s.StaffMealFacilityTitle = mealTitle;
            s.ZeroCostCodes = ZeroCostCodeList.Join(zeroCodes);
            s.BomExcludedCodes = ZeroCostCodeList.Join(bomExcluded);
            s.ErpStatusLateTransferDays = lateDays;
            s.ErpStatusFlows = flows;
            // اجزای هزینه در فاز ۱ قابل فعال‌سازی نیستند — همان مقادیر غیرفعال GetAsync ذخیره می‌شود.

            var existing = await _db.AppSettings.ToDictionaryAsync(x => x.Key, ct);
            var now = DateTime.UtcNow;
            foreach (var prop in StoredProperties)
            {
                var json = JsonSerializer.Serialize(prop.GetValue(s), prop.PropertyType, StoreJson);
                if (existing.TryGetValue(prop.Name, out var row))
                {
                    if (row.Value == json) continue;
                    row.Value = json;
                    row.UpdatedAt = now;
                    row.UpdatedBy = updatedBy;
                }
                else
                {
                    _db.AppSettings.Add(new AppSetting { Key = prop.Name, Value = json, UpdatedAt = now, UpdatedBy = updatedBy });
                }
            }
            await _db.SaveChangesAsync(ct);
            return null;
        }

        /// <summary>
        /// «کالاهای بی‌هزینه» با عنوان از آخرین snapshot ذخیره‌شده (فقط خواندن): اول کد ردیف‌ها (کد PFA)، بعد کد خطوط درخت هزینه
        /// (کد کالا). کدی که در هیچ‌کدام نیست = Found=false («پیدا نشد»)؛ کد همچنان در تنظیمات می‌ماند.
        /// </summary>
        public static async Task<List<ZeroCostItemDto>> ZeroCostItemsAsync(AppDbContext db, string? rawCodes, CancellationToken ct = default)
        {
            var codes = ZeroCostCodeList.Parse(rawCodes).Take(ZeroCostCodeList.MaxCodes).ToList();
            var result = codes.Select(c => new ZeroCostItemDto { Code = c }).ToList();
            if (codes.Count == 0) return result;

            var snapshotId = await db.PriceSnapshots.AsNoTracking()
                .OrderByDescending(x => x.PriceDate).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
            if (snapshotId == null) return result;

            // یک بار: ردیف‌های آخرین snapshot؛ مقایسه با کد یکسان‌شده (ارقام فارسی، فاصله، حروف) در حافظه
            var rows = await db.PriceSnapshotItems.AsNoTracking()
                .Where(i => i.PriceSnapshotId == snapshotId)
                .Select(i => new { i.Code, i.Title, i.Kind, i.DetailJson })
                .ToListAsync(ct);
            var wanted = result.ToDictionary(x => x.Code, StringComparer.Ordinal);

            void Hit(string? code, string title, bool hasBom)
            {
                if (wanted.TryGetValue(ZeroCostCodeList.Normalize(code), out var item) && !item.Found)
                {
                    item.Title = title;
                    item.Found = true;
                    item.HasBom = hasBom;
                }
            }

            // اول کد ردیف‌ها (کد PFA)
            foreach (var r in rows) Hit(r.Code, r.Title, r.Kind != Pricing.ProductKinds.Raw);

            // بعد کد خطوط درخت هزینه (کد کالا)
            if (result.Any(x => !x.Found))
            {
                foreach (var r in rows)
                {
                    if (string.IsNullOrWhiteSpace(r.DetailJson)) continue;
                    Pricing.CostNode? root;
                    try { root = JsonSerializer.Deserialize<Pricing.CostNode>(r.DetailJson, Pricing.SnapshotService.DetailJsonOptions); }
                    catch (JsonException) { continue; } // درخت خراب: نادیده
                    Walk(root?.Children);
                    if (result.All(x => x.Found)) break;
                }
            }
            return result;

            void Walk(List<Pricing.CostNode>? nodes)
            {
                foreach (var n in nodes ?? new List<Pricing.CostNode>())
                {
                    Hit(n.Code, n.Title, n.Kind != Pricing.ProductKinds.Raw || n.Children is { Count: > 0 });
                    Walk(n.Children);
                }
            }
        }

        /// <summary>
        /// خطوط تولید و انبارهای آخرین «گزارش وضعیت ERP» ذخیره‌شده (فقط DB؛ هیچ فراخوانی ERP): خطوط از ماتریس فاز ۳،
        /// وگرنه از ردیف‌های «برنامه تولید: …» بخش ۷ فاز ۲.
        /// </summary>
        private async Task<(List<ErpStatusOptionDto> Lines, List<ErpStatusOptionDto> Facilities)> ErpStatusOptionsAsync(CancellationToken ct)
        {
            var json = await _db.ErpStatusReports.AsNoTracking().Where(r => r.Payload != null)
                .OrderByDescending(r => r.ComputedAt).Select(r => r.Payload).FirstOrDefaultAsync(ct);
            var facilities = new List<ErpStatusOptionDto>();
            var lines = new Dictionary<int, string>();
            if (string.IsNullOrWhiteSpace(json)) return (new(), facilities);
            // فقط انبارها و کد خطوط (نه کل Payload با ماتریس برنامه‌ها) — پیمایش JsonDocument، بدون ساختن مدل
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                static int? Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
                if (root.TryGetProperty("facilities", out var facs) && facs.ValueKind == JsonValueKind.Array)
                    foreach (var f in facs.EnumerateArray())
                        if (Int(f, "id") is { } id) facilities.Add(new ErpStatusOptionDto { Id = id, Title = Str(f, "title") ?? "#" + id.ToString(CultureInfo.InvariantCulture) });
                if (root.TryGetProperty("planFlow", out var pf) && pf.ValueKind == JsonValueKind.Object && pf.TryGetProperty("lines", out var pl) && pl.ValueKind == JsonValueKind.Array)
                    foreach (var l in pl.EnumerateArray())
                        if (Int(l, "code") is int code && code > 0) lines.TryAdd(code, Str(l, "title") ?? "");
                const string prefix = "plan-line-c:";
                if (root.TryGetProperty("processGaps", out var pg) && pg.ValueKind == JsonValueKind.Object && pg.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
                    foreach (var r in rows.EnumerateArray())
                        if (Str(r, "key") is { } key && key.StartsWith(prefix, StringComparison.Ordinal) &&
                            int.TryParse(key[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c))
                            lines.TryAdd(c, (Str(r, "title") ?? "").Replace("برنامه تولید: ", ""));
            }
            catch (JsonException) { return (new(), new()); }
            return (lines.OrderBy(x => x.Key).Select(x => new ErpStatusOptionDto { Id = x.Key, Title = x.Value }).ToList(), facilities);
        }

        public const string LateTransferDaysMessage = "آستانه‌ی دیرکرد حواله‌ی انتقال باید عددی بین ۰ و ۶۰ روز باشد.";

        public const string ErpPasswordRequiredMessage = "با تغییر آدرس یا نام کاربری ERP، رمز عبور ERP را دوباره وارد کنید.";

        /// <summary>
        /// رمز ذخیره‌شده فقط برای همان آدرس و همان نام کاربری ERP قابل استفاده است
        /// (تا رمز ذخیره‌شده به میزبان دیگری فرستاده نشود).
        /// </summary>
        public static bool SameErpTarget(string? url, string? username, string savedUrl, string savedUsername)
            => string.Equals(ErpUrl.Normalize(url), ErpUrl.Normalize(savedUrl), StringComparison.OrdinalIgnoreCase) &&
               string.Equals((username ?? "").Trim(), (savedUsername ?? "").Trim(), StringComparison.Ordinal);

        public ErpConnection? GetConnection(PricingSettings settings)
        {
            if (!settings.IsErpConfigured) return null;
            return new ErpConnection
            {
                BaseUrl = ErpUrl.Normalize(settings.ErpBaseUrl),
                ApiVersion = settings.ErpApiVersion,
                Username = settings.ErpUsername,
                Password = _protector.Decrypt(settings.ErpPasswordEncrypted),
                UseSystemProxy = settings.ErpUseSystemProxy
            };
        }

        public string EncryptPassword(string plain) => _protector.Encrypt(plain);
    }
}
