using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace NSShemroonPricingApp.Application.Assistant
{
    public enum GeminiErrorKind
    {
        /// <summary>429 / RESOURCE_EXHAUSTED: سهمیه‌ی رایگان تمام شده</summary>
        Quota,
        /// <summary>بیش از Timeout طول کشید</summary>
        Timeout,
        /// <summary>اتصال برقرار نشد (DNS، فیلتر، پراکسی، …)</summary>
        Network,
        /// <summary>کلید API نامعتبر یا بدون دسترسی (400 API_KEY_INVALID / 401 / 403)</summary>
        Auth,
        /// <summary>مدل پیدا نشد (404)</summary>
        Model,
        /// <summary>5xx یا پاسخ نامفهوم</summary>
        Server
    }

    /// <summary>خطای تایپ‌شده‌ی Gemini. پیام فقط متادیتا دارد (وضعیت HTTP)، هرگز کلید یا متن گفتگو.</summary>
    public class GeminiException : Exception
    {
        public GeminiErrorKind Kind { get; }
        public int? HttpStatus { get; }

        public GeminiException(GeminiErrorKind kind, int? httpStatus = null, Exception? inner = null)
            : base("Gemini " + kind + (httpStatus == null ? "" : " (HTTP " + httpStatus + ")"), inner)
        {
            Kind = kind;
            HttpStatus = httpStatus;
        }
    }

    /// <summary>یک درخواست generateContent.</summary>
    public class GeminiRequest
    {
        public string SystemInstruction { get; set; } = string.Empty;
        /// <summary>محتوای گفتگو به شکل خام Gemini: {role, parts:[…]}</summary>
        public JsonArray Contents { get; set; } = new();
        /// <summary>functionDeclarations؛ خالی = بدون ابزار</summary>
        public List<JsonObject> FunctionDeclarations { get; set; } = new();
        /// <summary>AUTO یا NONE (پاسخ نهایی بدون ابزار)</summary>
        public string FunctionCallingMode { get; set; } = "AUTO";
    }

    public class GeminiFunctionCall
    {
        public string Name { get; set; } = string.Empty;
        public JsonObject Args { get; set; } = new();
    }

    public class GeminiReply
    {
        public string Text { get; set; } = string.Empty;
        public List<GeminiFunctionCall> FunctionCalls { get; set; } = new();
        /// <summary>محتوای کامل مدل (برای افزودن به گفتگو؛ شامل thoughtSignature)</summary>
        public JsonObject? ModelContent { get; set; }
        public string? FinishReason { get; set; }
        public bool Blocked { get; set; }
    }

    public interface IGeminiClient
    {
        Task<GeminiReply> GenerateAsync(GeminiRequest request, string apiKey, string model, bool useSystemProxy, CancellationToken ct = default);
    }

    /// <summary>
    /// کلاینت REST مدل Gemini (generateContent). کلید فقط در هدر x-goog-api-key (نه در URL، تا در لاگ‌ها نیاید).
    /// 429 → Quota، timeout → Timeout، خطای اتصال → Network، 5xx → Server.
    /// </summary>
    public class GeminiClient : IGeminiClient
    {
        public const string HttpClientName = "Gemini";
        public const string SystemProxyHttpClientName = "GeminiSystemProxy";
        public const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/models/";
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

        private readonly IHttpClientFactory _factory;
        private readonly ILogger<GeminiClient>? _logger;

        /// <summary>سقف زمان هر فراخوانی (پیش‌فرض ۳۰ ثانیه)</summary>
        public TimeSpan Timeout { get; set; } = DefaultTimeout;

        /// <summary>
        /// سقف توکن خروجی. مدل‌های gemini-2.5 توکن «فکر» را هم از همین سهم برمی‌دارند؛ با سقف کم پاسخ خالی برمی‌گردد.
        /// </summary>
        public const int MaxOutputTokens = 8192;

        public GeminiClient(IHttpClientFactory factory, ILogger<GeminiClient>? logger = null)
        {
            _factory = factory;
            _logger = logger;
        }

        public static JsonObject BuildBody(GeminiRequest r)
        {
            var body = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = r.SystemInstruction }) },
                ["contents"] = r.Contents.DeepClone(),
                ["generationConfig"] = new JsonObject { ["temperature"] = 0.2, ["maxOutputTokens"] = MaxOutputTokens }
            };
            if (r.FunctionDeclarations.Count > 0)
            {
                body["tools"] = new JsonArray(new JsonObject
                {
                    ["functionDeclarations"] = new JsonArray(r.FunctionDeclarations.Select(d => (JsonNode)d.DeepClone()).ToArray())
                });
                body["toolConfig"] = new JsonObject { ["functionCallingConfig"] = new JsonObject { ["mode"] = r.FunctionCallingMode } };
            }
            return body;
        }

        public async Task<GeminiReply> GenerateAsync(GeminiRequest request, string apiKey, string model, bool useSystemProxy, CancellationToken ct = default)
        {
            var http = _factory.CreateClient(useSystemProxy ? SystemProxyHttpClientName : HttpClientName);
            using var msg = new HttpRequestMessage(HttpMethod.Post, BaseUrl + Uri.EscapeDataString(model) + ":generateContent")
            {
                Content = new StringContent(BuildBody(request).ToJsonString(), Encoding.UTF8, "application/json")
            };
            msg.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            HttpResponseMessage? res = null;
            string text;
            try
            {
                res = await http.SendAsync(msg, cts.Token);
                text = await res.Content.ReadAsStringAsync(cts.Token);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                res?.Dispose();
                throw new GeminiException(GeminiErrorKind.Timeout, null, ex);
            }
            catch (HttpRequestException ex)
            {
                res?.Dispose();
                throw new GeminiException(GeminiErrorKind.Network, null, ex);
            }
            catch
            {
                res?.Dispose();
                throw;
            }

            using (res)
            {
                var status = (int)res.StatusCode;
                if (!res.IsSuccessStatusCode)
                {
                    // فقط error.status (مثل RESOURCE_EXHAUSTED) لاگ می‌شود؛ هرگز متن پیام یا کلید
                    var errorStatus = ErrorStatus(text);
                    _logger?.LogWarning("Gemini HTTP {Http} status={ErrorStatus}", status, errorStatus ?? "-");
                    if (res.StatusCode == HttpStatusCode.TooManyRequests || errorStatus == "RESOURCE_EXHAUSTED")
                        throw new GeminiException(GeminiErrorKind.Quota, status);
                    if (status is 401 or 403 || text.Contains("API_KEY_INVALID", StringComparison.Ordinal) || text.Contains("API key not valid", StringComparison.Ordinal))
                        throw new GeminiException(GeminiErrorKind.Auth, status);
                    // «User location is not supported» (FAILED_PRECONDITION): از IP این سرور در دسترس نیست → راهنمای پراکسی/VPN
                    if (status == 400 && (errorStatus == "FAILED_PRECONDITION" || text.Contains("location is not supported", StringComparison.OrdinalIgnoreCase)))
                        throw new GeminiException(GeminiErrorKind.Network, status);
                    if (status == 404) throw new GeminiException(GeminiErrorKind.Model, status);
                    if (status is 408 or 504) throw new GeminiException(GeminiErrorKind.Timeout, status);
                    throw new GeminiException(GeminiErrorKind.Server, status);
                }
                return Parse(text);
            }
        }

        /// <summary>error.status بدنه‌ی خطای Google (فقط A-Z و _)؛ null اگر نبود.</summary>
        public static string? ErrorStatus(string body)
        {
            try
            {
                if (JsonNode.Parse(body) is JsonObject o && Str(o["error"]?["status"]) is string s
                    && s.Length is > 0 and <= 64 && s.All(c => c is (>= 'A' and <= 'Z') or '_'))
                    return s;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { }
            return null;
        }

        private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        /// <summary>پاسخ موفق generateContent؛ JSON نامعتبر یا با نوع غیرمنتظره → GeminiException(Server).</summary>
        public static GeminiReply Parse(string json)
        {
            try
            {
                return ParseCore(json);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or InvalidCastException or System.Text.Json.JsonException)
            {
                throw new GeminiException(GeminiErrorKind.Server, 200, ex);
            }
        }

        private static GeminiReply ParseCore(string json)
        {
            var root = JsonNode.Parse(json);
            if (root is not JsonObject obj) throw new GeminiException(GeminiErrorKind.Server, 200);

            var reply = new GeminiReply();
            if (obj["promptFeedback"]?["blockReason"] != null) { reply.Blocked = true; return reply; }

            var candidate = (obj["candidates"] as JsonArray)?.FirstOrDefault() as JsonObject;
            if (candidate == null) return reply;
            reply.FinishReason = Str(candidate["finishReason"]);
            if (reply.FinishReason is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "SPII") reply.Blocked = true;

            if (candidate["content"] is JsonObject content)
            {
                var clone = (JsonObject)content.DeepClone();
                clone["role"] = "model";
                reply.ModelContent = clone;
                var sb = new StringBuilder();
                foreach (var part in (content["parts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    if (part["functionCall"] is JsonObject fc)
                    {
                        reply.FunctionCalls.Add(new GeminiFunctionCall
                        {
                            Name = Str(fc["name"]) ?? string.Empty,
                            Args = fc["args"] is JsonObject a ? (JsonObject)a.DeepClone() : new JsonObject()
                        });
                    }
                    else if (Str(part["text"]) is string t && !(part["thought"] is JsonValue th && th.TryGetValue<bool>(out var isThought) && isThought))
                    {
                        sb.Append(t);
                    }
                }
                reply.Text = sb.ToString().Trim();
            }
            return reply;
        }
    }
}
