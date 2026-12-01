using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Assistant
{
    /// <summary>
    /// «دستیار هوشمند (Gemini)». در جدول AppSettings با کلیدهای «Assistant.*» (بدون migration) ذخیره می‌شود.
    /// کلید API با ErpCredentialProtector (AES) رمزنگاری می‌شود و هرگز به مرورگر، لاگ یا پاسخ برنمی‌گردد.
    /// </summary>
    public class AssistantSettings
    {
        public const string DefaultModel = "gemini-2.5-flash";
        public const string KeyPrefix = "Assistant.";

        /// <summary>کلید روشن/خاموش دستیار</summary>
        public bool Enabled { get; set; } = true;
        /// <summary>نام مدل Gemini (مثل gemini-2.5-flash)</summary>
        public string Model { get; set; } = DefaultModel;
        public string ApiKeyEncrypted { get; set; } = string.Empty;
        /// <summary>
        /// اتصال از طریق پراکسی/VPN ویندوز (پیش‌فرض روشن: Gemini سرویس اینترنتی است و ممکن است از IP ایران در دسترس نباشد؛
        /// روی سروری که پراکسی سیستمی ندارد بی‌اثر است). خاموش = اتصال مستقیم، مثل ERP.
        /// </summary>
        public bool UseSystemProxy { get; set; } = true;

        public bool HasApiKey => !string.IsNullOrEmpty(ApiKeyEncrypted);

        /// <summary>کلید ذخیره شده و دستیار روشن است</summary>
        public bool IsReady => Enabled && HasApiKey;

        internal static readonly string[] Keys = { nameof(Enabled), nameof(Model), nameof(ApiKeyEncrypted), nameof(UseSystemProxy) };
    }

    /// <summary>تنظیمات دستیار برای UI (بدون کلید).</summary>
    public class AssistantSettingsDto
    {
        public bool Enabled { get; set; }
        public string Model { get; set; } = string.Empty;
        public bool HasApiKey { get; set; }
        public bool UseSystemProxy { get; set; }
        public bool Configured { get; set; }
    }

    public class AssistantSettingsUpdate
    {
        public bool? Enabled { get; set; }
        public string? Model { get; set; }
        /// <summary>خالی = کلید قبلی حفظ شود</summary>
        public string? ApiKey { get; set; }
        /// <summary>true = کلید ذخیره‌شده پاک شود</summary>
        public bool? ClearApiKey { get; set; }
        public bool? UseSystemProxy { get; set; }
    }

    public interface IAssistantSettingsService
    {
        Task<AssistantSettings> GetAsync(CancellationToken ct = default);
        Task<AssistantSettingsDto> GetForUiAsync(CancellationToken ct = default);
        /// <returns>پیام خطا یا null اگر ذخیره شد</returns>
        Task<string?> SaveAsync(AssistantSettingsUpdate request, string updatedBy, CancellationToken ct = default);
        /// <summary>کلید رمزگشایی‌شده (فقط در حافظه‌ی سرور)؛ null اگر کلیدی نیست یا رمزگشایی نشد.</summary>
        string? GetApiKey(AssistantSettings settings);
    }

    public class AssistantSettingsService : IAssistantSettingsService
    {
        public const int MaxApiKeyLength = 200;
        private static readonly Regex ModelPattern = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

        private static readonly JsonSerializerOptions StoreJson = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private readonly AppDbContext _db;
        private readonly ErpCredentialProtector _protector;

        public AssistantSettingsService(AppDbContext db, ErpCredentialProtector protector)
        {
            _db = db;
            _protector = protector;
        }

        public async Task<AssistantSettings> GetAsync(CancellationToken ct = default)
        {
            var rows = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key.StartsWith(AssistantSettings.KeyPrefix))
                .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
            var s = new AssistantSettings();
            foreach (var prop in typeof(AssistantSettings).GetProperties().Where(p => AssistantSettings.Keys.Contains(p.Name)))
            {
                if (!rows.TryGetValue(AssistantSettings.KeyPrefix + prop.Name, out var json)) continue;
                try { prop.SetValue(s, JsonSerializer.Deserialize(json, prop.PropertyType)); }
                catch (JsonException) { /* مقدار خراب: پیش‌فرض */ }
            }
            if (string.IsNullOrWhiteSpace(s.Model) || !ModelPattern.IsMatch(s.Model)) s.Model = AssistantSettings.DefaultModel;
            s.ApiKeyEncrypted ??= string.Empty;
            return s;
        }

        public async Task<AssistantSettingsDto> GetForUiAsync(CancellationToken ct = default)
        {
            var s = await GetAsync(ct);
            return new AssistantSettingsDto
            {
                Enabled = s.Enabled,
                Model = s.Model,
                HasApiKey = s.HasApiKey,
                UseSystemProxy = s.UseSystemProxy,
                // کلید ذخیره‌شده باید با کلید رمزنگاری همین سرور رمزگشایی شود
                Configured = s.IsReady && GetApiKey(s) != null
            };
        }

        public static string? ValidateModel(string model)
        {
            if (!ModelPattern.IsMatch(model))
                return "نام مدل معتبر نیست (فقط حروف لاتین، رقم، نقطه و خط تیره؛ مثل " + AssistantSettings.DefaultModel + ").";
            return null;
        }

        public async Task<string?> SaveAsync(AssistantSettingsUpdate r, string updatedBy, CancellationToken ct = default)
        {
            var s = await GetAsync(ct);
            var model = r.Model == null ? s.Model : r.Model.Trim();
            if (model.Length == 0) model = AssistantSettings.DefaultModel;
            var modelError = ValidateModel(model);
            if (modelError != null) return modelError;

            var key = (r.ApiKey ?? "").Trim();
            if (key.Length > MaxApiKeyLength) return "کلید API بیش از حد بلند است.";
            if (key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c > 127)) return "کلید API معتبر نیست (فاصله یا نویسه‌ی غیرلاتین دارد).";

            s.Model = model;
            if (r.Enabled is bool on) s.Enabled = on;
            if (r.UseSystemProxy is bool proxy) s.UseSystemProxy = proxy;
            if (key.Length > 0) s.ApiKeyEncrypted = _protector.Encrypt(key);
            else if (r.ClearApiKey == true) s.ApiKeyEncrypted = string.Empty;

            var existing = await _db.AppSettings.Where(x => x.Key.StartsWith(AssistantSettings.KeyPrefix)).ToDictionaryAsync(x => x.Key, ct);
            var now = DateTime.UtcNow;
            foreach (var prop in typeof(AssistantSettings).GetProperties().Where(p => AssistantSettings.Keys.Contains(p.Name)))
            {
                var k = AssistantSettings.KeyPrefix + prop.Name;
                var json = JsonSerializer.Serialize(prop.GetValue(s), prop.PropertyType, StoreJson);
                if (existing.TryGetValue(k, out var row))
                {
                    if (row.Value == json) continue;
                    row.Value = json; row.UpdatedAt = now; row.UpdatedBy = updatedBy;
                }
                else _db.AppSettings.Add(new AppSetting { Key = k, Value = json, UpdatedAt = now, UpdatedBy = updatedBy });
            }
            await _db.SaveChangesAsync(ct);
            return null;
        }

        public string? GetApiKey(AssistantSettings s)
        {
            if (!s.HasApiKey) return null;
            try { return _protector.Decrypt(s.ApiKeyEncrypted); }
            catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException or ArgumentException)
            {
                return null; // کلید با کلید رمزنگاری دیگری ذخیره شده: مثل «تنظیم نشده»
            }
        }
    }
}
