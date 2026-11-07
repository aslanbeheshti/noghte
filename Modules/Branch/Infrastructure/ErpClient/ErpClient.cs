using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.Extensions.Options;

namespace NSSemroonBranchApp.Infrastructure.ErpClient
{
    /// <summary>
    /// پیاده‌سازی ارتباط با ERP اصلی (Snapp.Kitchen).
    /// معادل erp_client.py در نسخه‌ی پایتون: کش توکن ۲۰ دقیقه‌ای + retry خودکار روی ۴۰۱.
    /// </summary>
    public class ErpClient : IErpClient
    {
        private readonly HttpClient _httpClient;
        private readonly ErpSettings _settings;

        private string? _cachedToken;
        private DateTime _tokenExpiresAt = DateTime.MinValue;
        private readonly string _username;
        private readonly string _password;

        public ErpClient(HttpClient httpClient, IOptions<ErpSettings> settings, string username, string password)
        {
            _httpClient = httpClient;
            _settings = settings.Value;
            _username = username;
            _password = password;

            _httpClient.BaseAddress = new Uri(_settings.BaseUrl);
            _httpClient.DefaultRequestHeaders.Add("api-version", _settings.ApiVersion);
            _httpClient.DefaultRequestHeaders.Add("accept-language", _settings.AcceptLanguage);
        }

        public async Task<string> GetAsync(string path)
        {
            return await SendWithRetryAsync(HttpMethod.Get, path, null);
        }

        public async Task<string> PostAsync(string path, object body)
        {
            return await SendWithRetryAsync(HttpMethod.Post, path, body);
        }

        public async Task<string> PostAsync(string path)
        {
            return await SendWithRetryAsync(HttpMethod.Post, path, null);
        }

        public async Task<string> PutAsync(string path, object body)
        {
            return await SendWithRetryAsync(HttpMethod.Put, path, body);
        }

        public async Task<string> PutAsync(string path)
        {
            return await SendWithRetryAsync(HttpMethod.Put, path, null);
        }

        private async Task<string> SendWithRetryAsync(HttpMethod method, string path, object? body)
        {
            var token = await GetTokenAsync();
            var response = await SendRequestAsync(method, path, body, token);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                _cachedToken = null;
                _tokenExpiresAt = DateTime.MinValue;

                var freshToken = await GetTokenAsync();
                response = await SendRequestAsync(method, path, body, freshToken);
            }

            var content = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new ErpException(
                    $"درخواست {method} به مسیر '{path}' با خطا مواجه شد. کد وضعیت: {(int)response.StatusCode}",
                    (int)response.StatusCode,
                    content);
            }

            return content;
        }

        private async Task<HttpResponseMessage> SendRequestAsync(HttpMethod method, string path, object? body, string token)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            if (body != null)
            {
                var json = JsonSerializer.Serialize(body);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            return await _httpClient.SendAsync(request);
        }

        private async Task<string> GetTokenAsync()
        {
            if (_cachedToken != null && DateTime.UtcNow < _tokenExpiresAt)
            {
                return _cachedToken;
            }

            var authBody = new { username = _username, password = _password };
            var json = JsonSerializer.Serialize(authBody);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync("auth", content);
            var responseText = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new ErpException(
                    $"احراز هویت ناموفق بود برای کاربر '{_username}'. کد وضعیت: {(int)response.StatusCode}",
                    (int)response.StatusCode,
                    responseText)
                { IsAuthFailure = true };
            }

            using var doc = JsonDocument.Parse(responseText);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("succeeded", out var succeededProp) &&
                succeededProp.ValueKind == JsonValueKind.False)
            {
                var erpMessage = "خطای نامشخص از ERP.";
                if (root.TryGetProperty("error", out var errorEl) &&
                    errorEl.ValueKind == JsonValueKind.Object &&
                    errorEl.TryGetProperty("message", out var msgProp) &&
                    msgProp.ValueKind == JsonValueKind.String)
                {
                    erpMessage = msgProp.GetString() ?? erpMessage;
                }

                throw new ErpException(
                    $"احراز هویت ناموفق بود برای کاربر '{_username}': {erpMessage}",
                    (int)response.StatusCode,
                    responseText)
                { IsAuthFailure = true };
            }

            var token = ExtractToken(root);

            _cachedToken = token;
            _tokenExpiresAt = DateTime.UtcNow.AddMinutes(_settings.TokenCacheMinutes);

            return token;
        }

        /// <summary>
        /// توکن را از پاسخ /auth استخراج می‌کند.
        /// ✅ تایید‌شده روی ERP واقعی: ساختار پاسخ { "succeeded": true, "result": { "token": "..." } } است.
        /// چند فرمت دیگر هم به‌صورت fallback پشتیبانی می‌شود، برای اطمینان بیشتر.
        /// </summary>
        private static string ExtractToken(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.String)
            {
                return root.GetString() ?? throw new ErpException("پاسخ /auth رشته‌ی خالی بود.", 0, "");
            }

            // فرمت واقعی ERP: { "succeeded": true, "result": { "token": "..." } }
            if (root.TryGetProperty("result", out var resultProp) && resultProp.ValueKind == JsonValueKind.Object)
            {
                if (resultProp.TryGetProperty("token", out var nestedToken))
                {
                    return nestedToken.GetString() ?? throw new ErpException("فیلد result.token در پاسخ /auth خالی بود.", 0, "");
                }
                if (resultProp.TryGetProperty("accessToken", out var nestedAccessToken))
                {
                    return nestedAccessToken.GetString() ?? throw new ErpException("فیلد result.accessToken در پاسخ /auth خالی بود.", 0, "");
                }
            }

            if (root.TryGetProperty("token", out var tokenProp))
            {
                return tokenProp.GetString() ?? throw new ErpException("فیلد token در پاسخ /auth خالی بود.", 0, "");
            }

            if (root.TryGetProperty("accessToken", out var accessTokenProp))
            {
                return accessTokenProp.GetString() ?? throw new ErpException("فیلد accessToken در پاسخ /auth خالی بود.", 0, "");
            }

            throw new ErpException("فرمت پاسخ /auth ناشناخته بود. نیاز به بررسی دستی.", 0, root.ToString());
        }
    }

    /// <summary>
    /// خطای مربوط به ارتباط با ERP، شامل کد وضعیت HTTP و متن خام پاسخ برای دیباگ.
    /// </summary>
    public class ErpException : Exception
    {
        public int StatusCode { get; }
        public string ResponseBody { get; }

        /// <summary>
        /// خطا از /auth آمده (قبل از ارسال درخواست اصلی)؛ یعنی POST اصلی اصلاً به ERP نرسیده
        /// و حتی با کد ۵xx هم «نتیجه‌ی نامعلوم» حساب نمی‌شود.
        /// </summary>
        public bool IsAuthFailure { get; init; }

        public ErpException(string message, int statusCode, string responseBody) : base(message)
        {
            StatusCode = statusCode;
            ResponseBody = responseBody;
        }
    }
}