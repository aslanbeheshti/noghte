using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>
    /// «اتصال سپیدز» (نرم‌افزار رستورانی شعب). در جدول AppSettings با کلیدهای «Sepidz.*» جدا از تنظیمات ERP ذخیره می‌شود.
    /// رمز با ErpCredentialProtector (AES) رمزنگاری می‌شود و هرگز به مرورگر برنمی‌گردد.
    /// </summary>
    public class SepidzSettings
    {
        public const string DefaultBaseUrl = "http://93.118.106.1:44800";
        public const string DefaultNightlyTime = "05:00";

        public string BaseUrl { get; set; } = DefaultBaseUrl;
        /// <summary>شعبه‌ی فرم ورود سپیدز (BranchId بدنه‌ی Login)</summary>
        public int LoginBranchId { get; set; }
        public string LoginBranchTitle { get; set; } = string.Empty;
        /// <summary>نام کاربری اختصاصی «فقط گزارش» در سپیدز</summary>
        public string Username { get; set; } = string.Empty;
        public string PasswordEncrypted { get; set; } = string.Empty;
        /// <summary>دریافت شبانه‌ی فروش دیروز</summary>
        public bool NightlyEnabled { get; set; } = true;
        /// <summary>HH:mm به وقت تهران</summary>
        public string NightlyTime { get; set; } = DefaultNightlyTime;

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(Username) &&
            !string.IsNullOrEmpty(PasswordEncrypted) && LoginBranchId > 0;

        public TimeOnly NightlyTimeOfDay =>
            TimeOnly.TryParseExact(NightlyTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : new TimeOnly(5, 0);

        internal static readonly string[] Keys =
            { nameof(BaseUrl), nameof(LoginBranchId), nameof(LoginBranchTitle), nameof(Username), nameof(PasswordEncrypted), nameof(NightlyEnabled), nameof(NightlyTime) };

        public const string KeyPrefix = "Sepidz.";
    }

    /// <summary>اتصال سپیدز با رمز رمزگشایی‌شده (فقط در حافظه‌ی سرور).</summary>
    public class SepidzConnection
    {
        public string BaseUrl { get; set; } = string.Empty;
        public int LoginBranchId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        public override string ToString() => "SepidzConnection(" + Username + ")"; // رمز هرگز در لاگ
    }

    /// <summary>تنظیمات سپیدز برای UI (بدون رمز).</summary>
    public class SepidzSettingsDto
    {
        public string BaseUrl { get; set; } = string.Empty;
        public int LoginBranchId { get; set; }
        public string LoginBranchTitle { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public bool HasPassword { get; set; }
        public bool NightlyEnabled { get; set; }
        public string NightlyTime { get; set; } = string.Empty;
        public bool Configured { get; set; }
    }

    public class SepidzSettingsUpdate
    {
        public string? BaseUrl { get; set; }
        public int? LoginBranchId { get; set; }
        public string? LoginBranchTitle { get; set; }
        public string? Username { get; set; }
        /// <summary>خالی = رمز قبلی حفظ شود</summary>
        public string? Password { get; set; }
        public bool? NightlyEnabled { get; set; }
        public string? NightlyTime { get; set; }
    }

    public interface ISepidzSettingsService
    {
        Task<SepidzSettings> GetAsync(CancellationToken ct = default);
        Task<SepidzSettingsDto> GetForUiAsync(CancellationToken ct = default);
        /// <returns>پیام خطا یا null اگر ذخیره شد</returns>
        Task<string?> SaveAsync(SepidzSettingsUpdate request, string updatedBy, CancellationToken ct = default);
        SepidzConnection? GetConnection(SepidzSettings settings);
        /// <summary>
        /// اتصال «تست اتصال»: مقادیر فرم بر ذخیره‌شده اولویت دارند؛ رمز خالی = رمز ذخیره‌شده، فقط برای همان آدرس و همان کاربر.
        /// خروجی: اتصال یا پیام خطا.
        /// </summary>
        (SepidzConnection? Connection, string? Error) ResolveForTest(SepidzSettings saved, SepidzSettingsUpdate? form);
    }

    public class SepidzSettingsService : ISepidzSettingsService
    {
        public const string PasswordRequiredMessage = "با تغییر آدرس یا نام کاربری سپیدز، رمز عبور سپیدز را دوباره وارد کنید.";

        private static readonly JsonSerializerOptions StoreJson = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private readonly AppDbContext _db;
        private readonly ErpCredentialProtector _protector;

        public SepidzSettingsService(AppDbContext db, ErpCredentialProtector protector)
        {
            _db = db;
            _protector = protector;
        }

        public async Task<SepidzSettings> GetAsync(CancellationToken ct = default)
        {
            var rows = await _db.AppSettings.AsNoTracking()
                .Where(s => s.Key.StartsWith(SepidzSettings.KeyPrefix))
                .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
            var s = new SepidzSettings();
            foreach (var prop in typeof(SepidzSettings).GetProperties().Where(p => SepidzSettings.Keys.Contains(p.Name)))
            {
                if (!rows.TryGetValue(SepidzSettings.KeyPrefix + prop.Name, out var json)) continue;
                try { prop.SetValue(s, JsonSerializer.Deserialize(json, prop.PropertyType)); }
                catch (JsonException) { /* مقدار خراب: پیش‌فرض */ }
            }
            s.BaseUrl ??= SepidzSettings.DefaultBaseUrl;
            s.Username ??= string.Empty;
            s.PasswordEncrypted ??= string.Empty;
            s.LoginBranchTitle ??= string.Empty;
            s.NightlyTime ??= SepidzSettings.DefaultNightlyTime;
            return s;
        }

        public async Task<SepidzSettingsDto> GetForUiAsync(CancellationToken ct = default)
        {
            var s = await GetAsync(ct);
            return new SepidzSettingsDto
            {
                BaseUrl = s.BaseUrl,
                LoginBranchId = s.LoginBranchId,
                LoginBranchTitle = s.LoginBranchTitle,
                Username = s.Username,
                HasPassword = !string.IsNullOrEmpty(s.PasswordEncrypted),
                NightlyEnabled = s.NightlyEnabled,
                NightlyTime = s.NightlyTime,
                Configured = s.IsConfigured
            };
        }

        public static string NormalizeUrl(string? url) => (url ?? "").Trim().TrimEnd('/');

        public static string? ValidateUrl(string url)
        {
            if (url.Length == 0) return "آدرس سپیدز را وارد کنید.";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return "آدرس سپیدز معتبر نیست (مثل http://…:44800).";
            return null;
        }

        public static bool SameTarget(string? url, string? username, string savedUrl, string savedUsername)
            => string.Equals(NormalizeUrl(url), NormalizeUrl(savedUrl), StringComparison.OrdinalIgnoreCase) &&
               string.Equals((username ?? "").Trim(), (savedUsername ?? "").Trim(), StringComparison.Ordinal);

        public async Task<string?> SaveAsync(SepidzSettingsUpdate r, string updatedBy, CancellationToken ct = default)
        {
            var s = await GetAsync(ct);
            var url = r.BaseUrl == null ? s.BaseUrl : NormalizeUrl(r.BaseUrl);
            if (url.Length == 0) url = SepidzSettings.DefaultBaseUrl;
            var urlError = ValidateUrl(url);
            if (urlError != null) return urlError;

            var username = r.Username == null ? s.Username : r.Username.Trim();
            if (username.Length > 100) return "نام کاربری سپیدز بیش از حد بلند است.";
            var loginBranch = r.LoginBranchId ?? s.LoginBranchId;
            if (loginBranch < 0) return "شعبه‌ی ورود سپیدز معتبر نیست.";

            var nightly = r.NightlyTime == null ? s.NightlyTime : r.NightlyTime.Trim();
            if (!TimeOnly.TryParseExact(nightly, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return "ساعت دریافت شبانه‌ی فروش باید به شکل HH:mm باشد (مثلاً 05:00).";

            // رمز ذخیره‌شده فقط برای همان آدرس و همان کاربر (تا رمز به میزبان یا کاربر دیگری نرود)
            if (string.IsNullOrEmpty(r.Password) && !string.IsNullOrEmpty(s.PasswordEncrypted) && !SameTarget(url, username, s.BaseUrl, s.Username))
                return PasswordRequiredMessage;

            s.BaseUrl = url;
            s.Username = username;
            s.LoginBranchId = loginBranch;
            s.LoginBranchTitle = r.LoginBranchId == null ? s.LoginBranchTitle : (r.LoginBranchTitle ?? "").Trim();
            if (s.LoginBranchTitle.Length > 200) s.LoginBranchTitle = s.LoginBranchTitle[..200];
            if (!string.IsNullOrEmpty(r.Password)) s.PasswordEncrypted = _protector.Encrypt(r.Password);
            if (r.NightlyEnabled is bool on) s.NightlyEnabled = on;
            s.NightlyTime = nightly;

            var existing = await _db.AppSettings.Where(x => x.Key.StartsWith(SepidzSettings.KeyPrefix)).ToDictionaryAsync(x => x.Key, ct);
            var now = DateTime.UtcNow;
            foreach (var prop in typeof(SepidzSettings).GetProperties().Where(p => SepidzSettings.Keys.Contains(p.Name)))
            {
                var key = SepidzSettings.KeyPrefix + prop.Name;
                var json = JsonSerializer.Serialize(prop.GetValue(s), prop.PropertyType, StoreJson);
                if (existing.TryGetValue(key, out var row))
                {
                    if (row.Value == json) continue;
                    row.Value = json; row.UpdatedAt = now; row.UpdatedBy = updatedBy;
                }
                else _db.AppSettings.Add(new AppSetting { Key = key, Value = json, UpdatedAt = now, UpdatedBy = updatedBy });
            }
            await _db.SaveChangesAsync(ct);
            return null;
        }

        public SepidzConnection? GetConnection(SepidzSettings s)
        {
            if (!s.IsConfigured) return null;
            return new SepidzConnection
            {
                BaseUrl = NormalizeUrl(s.BaseUrl),
                LoginBranchId = s.LoginBranchId,
                Username = s.Username,
                Password = _protector.Decrypt(s.PasswordEncrypted)
            };
        }

        public (SepidzConnection? Connection, string? Error) ResolveForTest(SepidzSettings saved, SepidzSettingsUpdate? form)
        {
            var url = string.IsNullOrWhiteSpace(form?.BaseUrl) ? NormalizeUrl(saved.BaseUrl) : NormalizeUrl(form!.BaseUrl);
            var urlError = ValidateUrl(url);
            if (urlError != null) return (null, urlError);
            var username = string.IsNullOrWhiteSpace(form?.Username) ? saved.Username : form!.Username!.Trim();
            var branch = form?.LoginBranchId is > 0 ? form.LoginBranchId!.Value : saved.LoginBranchId;
            string password;
            if (!string.IsNullOrEmpty(form?.Password)) password = form!.Password!;
            else if (!string.IsNullOrEmpty(saved.PasswordEncrypted))
            {
                if (!SameTarget(url, username, saved.BaseUrl, saved.Username)) return (null, PasswordRequiredMessage);
                password = _protector.Decrypt(saved.PasswordEncrypted);
            }
            else password = "";
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                return (null, "نام کاربری و رمز سپیدز را وارد کنید.");
            // شعبه‌ی ورود ۰ = هنوز انتخاب نشده: «تست اتصال» فقط فهرست شعب را می‌خواند تا Admin انتخاب کند
            return (new SepidzConnection { BaseUrl = url, Username = username, Password = password, LoginBranchId = branch }, null);
        }
    }
}
