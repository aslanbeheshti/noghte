using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;

namespace NSShemroonPricingApp.Infrastructure.ErpClient
{
    /// <summary>
    /// ارتباط با ERP اسنپ‌کیچن (کپی الگوی FlylandBranchApp): کش توکن + retry خودکار روی ۴۰۱.
    /// فقط-خواندنی: بیرون از این کلاس تنها GET در دسترس است؛ تنها POST، درخواست /auth داخل GetTokenAsync است.
    /// چون موتور قیمت‌گذاری هم‌زمان چند درخواست می‌فرستد، گرفتن توکن با قفل انجام می‌شود.
    /// </summary>
    public class ErpClient : IErpClient
    {
        private readonly HttpClient _httpClient;
        private readonly ErpSettings _settings;
        private readonly string _username;
        private readonly string _password;
        private readonly SemaphoreSlim _tokenLock = new(1, 1);

        private string? _cachedToken;
        private DateTime _tokenExpiresAt = DateTime.MinValue;

        public ErpClient(HttpClient httpClient, ErpSettings settings, ErpConnection connection)
        {
            if (string.IsNullOrWhiteSpace(connection.BaseUrl))
                throw new ErpException("آدرس ERP در تنظیمات وارد نشده است.", 0, "");
            if (!Uri.TryCreate(connection.BaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp))
                throw new ErpException("آدرس ERP معتبر نیست.", 0, "");

            _httpClient = httpClient;
            _settings = settings;
            _username = connection.Username;
            _password = connection.Password;

            _httpClient.BaseAddress = baseUri;
            _httpClient.Timeout = TimeSpan.FromSeconds(Math.Max(5, settings.RequestTimeoutSeconds));
            var apiVersion = string.IsNullOrWhiteSpace(connection.ApiVersion) ? settings.ApiVersion : connection.ApiVersion.Trim();
            _httpClient.DefaultRequestHeaders.Add("api-version", apiVersion);
            _httpClient.DefaultRequestHeaders.Add("accept-language", settings.AcceptLanguage);
        }

        public Task<string> GetAsync(string path, CancellationToken ct = default)
        {
            return SendWithRetryAsync(path.TrimStart('/'), ct);
        }

        private async Task<string> SendWithRetryAsync(string path, CancellationToken ct)
        {
            var token = await GetTokenAsync(null, ct);
            var response = await SendRequestAsync(path, token, ct);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                response.Dispose();
                var freshToken = await GetTokenAsync(token, ct);
                response = await SendRequestAsync(path, freshToken, ct);
            }

            using (response)
            {
                var content = await response.Content.ReadAsStringAsync(ct);

                if (!response.IsSuccessStatusCode)
                {
                    throw new ErpException(
                        $"درخواست GET به مسیر '{path}' با خطا مواجه شد. کد وضعیت: {(int)response.StatusCode}",
                        (int)response.StatusCode,
                        content);
                }

                return content;
            }
        }

        /// <summary>مکث پیش از تلاش دوباره‌ی یک درخواست بعد از قطعی لحظه‌ای شبکه (فقط خطای اتصال، نه پاسخ خطای ERP یا timeout)</summary>
        internal static TimeSpan NetworkRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>تعداد تلاش برای هر درخواست وقتی اتصال برقرار نمی‌شود (۱ = بدون تکرار)</summary>
        internal const int NetworkAttempts = 2;

        private async Task<HttpResponseMessage> SendRequestAsync(string path, string token, CancellationToken ct)
        {
            for (var attempt = 1; ; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                try
                {
                    return await _httpClient.SendAsync(request, ct);
                }
                catch (HttpRequestException) when (attempt < NetworkAttempts && !ct.IsCancellationRequested)
                {
                    // قطعی لحظه‌ای شبکه/پراکسی: یک بار دیگر بعد از مکث کوتاه (فقط GET؛ خواندن بی‌خطر است)
                    await Task.Delay(NetworkRetryDelay, ct);
                    continue;
                }
                catch (HttpRequestException ex)
                {
                    throw new ErpException("ارتباط با ERP برقرار نشد (شبکه یا آدرس اشتباه).", 0, ex.Message, ex);
                }
                catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    throw new ErpException("ERP در زمان مجاز پاسخ نداد.", 0, ex.Message, ex);
                }
            }
        }

        /// <param name="rejectedToken">اگر توکن قبلی با ۴۰۱ رد شده، همین را می‌دهیم تا فقط یک‌بار (نه به‌ازای هر درخواست هم‌زمان) توکن تازه گرفته شود.</param>
        private async Task<string> GetTokenAsync(string? rejectedToken, CancellationToken ct)
        {
            await _tokenLock.WaitAsync(ct);
            try
            {
                if (rejectedToken != null && _cachedToken == rejectedToken)
                {
                    _cachedToken = null;
                    _tokenExpiresAt = DateTime.MinValue;
                }

                if (_cachedToken != null && DateTime.UtcNow < _tokenExpiresAt)
                {
                    return _cachedToken;
                }

                var authBody = JsonSerializer.Serialize(new { username = _username, password = _password });

                HttpResponseMessage response;
                for (var attempt = 1; ; attempt++)
                {
                    using var content = new StringContent(authBody, Encoding.UTF8, "application/json");
                    try
                    {
                        response = await _httpClient.PostAsync("auth", content, ct);
                        break;
                    }
                    catch (HttpRequestException) when (attempt < NetworkAttempts && !ct.IsCancellationRequested)
                    {
                        // ورود فقط توکن می‌گیرد و چیزی در ERP نمی‌نویسد؛ بعد از قطعی لحظه‌ای یک بار دیگر
                        await Task.Delay(NetworkRetryDelay, ct);
                    }
                    catch (HttpRequestException ex)
                    {
                        throw new ErpException("ارتباط با ERP برقرار نشد (شبکه یا آدرس اشتباه).", 0, ex.Message, ex);
                    }
                    catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
                    {
                        throw new ErpException("ERP در زمان مجاز پاسخ نداد.", 0, ex.Message, ex);
                    }
                }

                using (response)
                {
                    var responseText = await response.Content.ReadAsStringAsync(ct);

                    if (!response.IsSuccessStatusCode)
                    {
                        var status = (int)response.StatusCode;
                        // هر خطای /auth (حتی 400 برای رمز اشتباه) کل اجرا را متوقف می‌کند
                        throw new ErpException(
                            $"ورود به ERP با کاربر '{_username}' ناموفق بود. کد وضعیت: {status}",
                            status is 400 or 404 or 422 ? 401 : status,
                            responseText);
                    }

                    JsonElement root;
                    try
                    {
                        using var doc = JsonDocument.Parse(responseText);
                        root = doc.RootElement.Clone();
                    }
                    catch (JsonException)
                    {
                        throw new ErpException("پاسخ /auth از ERP قابل خواندن نبود.", 401, responseText);
                    }

                    if (root.ValueKind == JsonValueKind.Object &&
                        root.TryGetProperty("succeeded", out var succeededProp) &&
                        succeededProp.ValueKind == JsonValueKind.False)
                    {
                        throw new ErpException(
                            $"ورود به ERP با کاربر '{_username}' ناموفق بود: {ErpReader.ExtractErrorMessage(root)}",
                            401,
                            responseText);
                    }

                    var token = ExtractToken(root);
                    _cachedToken = token;
                    _tokenExpiresAt = DateTime.UtcNow.AddMinutes(_settings.TokenCacheMinutes);
                    return token;
                }
            }
            finally
            {
                _tokenLock.Release();
            }
        }

        /// <summary>
        /// توکن را از پاسخ /auth استخراج می‌کند. فرمت ERP: { "succeeded": true, "result": { "token": "..." } }
        /// </summary>
        private static string ExtractToken(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("result", out var resultProp) && resultProp.ValueKind == JsonValueKind.Object)
            {
                if (resultProp.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(t.GetString()))
                    return t.GetString()!;
                if (resultProp.TryGetProperty("accessToken", out var at) && at.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(at.GetString()))
                    return at.GetString()!;
            }

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("token", out var tokenProp) && tokenProp.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(tokenProp.GetString()))
                return tokenProp.GetString()!;

            throw new ErpException("توکن از پاسخ /auth دریافت نشد.", 401, root.ToString());
        }
    }
}
