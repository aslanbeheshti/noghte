using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Assistant
{
    public class AssistantTurn
    {
        /// <summary>user / model</summary>
        public string? Role { get; set; }
        public string? Text { get; set; }
    }

    public class AssistantChatRequest
    {
        public string? Message { get; set; }
        public List<AssistantTurn>? History { get; set; }
    }

    public class AssistantChatResponse
    {
        public bool Configured { get; set; } = true;
        public string Reply { get; set; } = string.Empty;
        /// <summary>نام ابزارهایی که در این نوبت اجرا شدند</summary>
        public List<string> Tools { get; set; } = new();
        /// <summary>فقط وقتی Configured=false: راهنمای مدیر</summary>
        public string? Hint { get; set; }
    }

    /// <summary>نتیجه‌ی یک نوبت: StatusCode + پاسخ یا پیام خطای فارسی.</summary>
    public sealed record AssistantOutcome(int StatusCode, AssistantChatResponse? Response, string? Error);

    /// <summary>
    /// محدودیت درخواست هر کاربر در حافظه: ۱۰ در دقیقه (پنجره‌ی لغزان) و ۲۰۰ در روز (روز تهران). Singleton.
    /// </summary>
    public class AssistantRateLimiter
    {
        public const int PerMinute = 10;
        public const int PerDay = 200;

        private sealed class Window
        {
            public readonly Queue<DateTimeOffset> Minute = new();
            public DateOnly Day;
            public int DayCount;
        }

        private readonly ConcurrentDictionary<int, Window> _users = new();
        private readonly TimeProvider _clock;

        public AssistantRateLimiter(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

        /// <returns>null = مجاز (و شمرده شد)؛ وگرنه پیام فارسی</returns>
        public string? TryAcquire(int userId)
        {
            var now = _clock.GetUtcNow();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TehranTime.Zone).DateTime);
            var w = _users.GetOrAdd(userId, _ => new Window());
            lock (w)
            {
                while (w.Minute.Count > 0 && now - w.Minute.Peek() >= TimeSpan.FromMinutes(1)) w.Minute.Dequeue();
                if (w.Day != today) { w.Day = today; w.DayCount = 0; }
                if (w.DayCount >= PerDay)
                    return "سقف روزانه‌ی پیام به دستیار (" + PerDay + " پیام) پر شده است؛ فردا دوباره امتحان کنید.";
                if (w.Minute.Count >= PerMinute)
                    return "لطفاً کمی صبر کنید؛ حداکثر " + PerMinute + " پیام در دقیقه می‌توانید بفرستید.";
                w.Minute.Enqueue(now);
                w.DayCount++;
                return null;
            }
        }
    }

    public interface IAssistantService
    {
        Task<AssistantOutcome> ChatAsync(CurrentUserInfoLite user, AssistantChatRequest request, CancellationToken ct = default);
    }

    /// <summary>شناسه و نقش کاربر جاری (بدون وابستگی به HttpContext).</summary>
    public sealed record CurrentUserInfoLite(int UserId, string Role);

    /// <summary>
    /// گفتگوی دستیار: اعتبارسنجی، کوتاه کردن تاریخچه (۲۰ نوبت)، محدودیت درخواست، حلقه‌ی ابزار (حداکثر ۵ فراخوانی در هر نوبت)
    /// و پاسخ نهایی بدون ابزار وقتی سقف پر شد. لاگ فقط متادیتا (کاربر، نام ابزارها، مدت، وضعیت) — هرگز متن سؤال یا پاسخ.
    /// </summary>
    public class AssistantService : IAssistantService
    {
        public const int MaxMessageLength = 1000;
        public const int MaxHistoryTurns = 20;
        public const int MaxToolCalls = 5;
        /// <summary>سقف طول هر نوبت تاریخچه (کاراکتر) — پاسخ‌های قبلی مدل می‌توانند بلندتر از پیام کاربر باشند</summary>
        public const int MaxHistoryTextLength = 4000;

        public const string NotConfiguredMessage = "دستیار هوشمند هنوز راه‌اندازی نشده یا خاموش است.";
        public const string AdminHint = "مدیر سیستم: در «تنظیمات و اتصال» ← «دستیار هوشمند (Gemini)» کلید API را وارد و دستیار را روشن کنید.";
        public const string UserHint = "از مدیر سیستم بخواهید آن را در «تنظیمات و اتصال» راه‌اندازی کند.";
        public const string QuotaMessage = "سهمیه‌ی رایگان هوش مصنوعی فعلاً تمام شده است؛ چند دقیقه‌ی دیگر (یا فردا) دوباره امتحان کنید.";
        public const string TimeoutMessage = "پاسخ هوش مصنوعی بیش از حد طول کشید؛ دوباره امتحان کنید یا سؤال را کوتاه‌تر بپرسید.";
        public const string MaxTokensMessage = "پاسخ خیلی طولانی شد؛ سؤال را محدودتر بپرسید.";
        /// <summary>سقف کل یک نوبت (همه‌ی فراخوانی‌های Gemini و ابزارها)</summary>
        public static readonly TimeSpan TurnDeadline = TimeSpan.FromSeconds(90);
        public const string NetworkMessage = "ارتباط با سرویس هوش مصنوعی (Gemini) برقرار نشد؛ اتصال اینترنت یا پراکسی سرور را بررسی کنید و دوباره امتحان کنید.";
        public const string FailedMessage = "دستیار هوشمند فعلاً پاسخ نداد؛ کمی بعد دوباره امتحان کنید.";

        private readonly IAssistantSettingsService _settings;
        private readonly IGeminiClient _gemini;
        private readonly AssistantToolExecutor _tools;
        private readonly AssistantRateLimiter _limiter;
        private readonly ILogger<AssistantService> _logger;
        private readonly TimeProvider _clock;

        public AssistantService(IAssistantSettingsService settings, IGeminiClient gemini, AssistantToolExecutor tools,
            AssistantRateLimiter limiter, ILogger<AssistantService> logger, TimeProvider? clock = null)
        {
            _settings = settings;
            _gemini = gemini;
            _tools = tools;
            _limiter = limiter;
            _logger = logger;
            _clock = clock ?? TimeProvider.System;
        }

        public const string BlockedMessage = "به این سؤال نمی‌توانم پاسخ بدهم.";

        /// <summary>سقف کل یک نوبت (پیش‌فرض TurnDeadline؛ قابل تغییر برای تست)</summary>
        public TimeSpan Deadline { get; set; } = TurnDeadline;

        public static string? Validate(AssistantChatRequest? r)
        {
            var m = r?.Message?.Trim() ?? "";
            if (m.Length == 0) return "پیام خالی است؛ سؤال خود را بنویسید.";
            if (m.Length > MaxMessageLength) return "پیام حداکثر " + MaxMessageLength + " نویسه می‌تواند باشد.";
            return null;
        }

        /// <summary>وضعیت HTTP و پیام فارسی هر نوع خطای Gemini؛ پیام‌های کلید/مدل فقط برای Admin جزئیات دارند (گفتگو و «تست اتصال»).</summary>
        public static (int Status, string Message) ErrorFor(GeminiErrorKind kind, bool admin) => kind switch
        {
            GeminiErrorKind.Quota => (429, QuotaMessage),
            GeminiErrorKind.Timeout => (504, TimeoutMessage),
            GeminiErrorKind.Network => (502, NetworkMessage),
            GeminiErrorKind.Auth => (502, admin
                ? "کلید API دستیار معتبر نیست یا دسترسی ندارد؛ در «تنظیمات و اتصال» کلید جدید وارد کنید."
                : FailedMessage + " (" + UserHint + ")"),
            GeminiErrorKind.Model => (502, admin
                ? "مدل تنظیم‌شده‌ی دستیار پیدا نشد؛ در «تنظیمات و اتصال» نام مدل را بررسی کنید (پیش‌فرض " + AssistantSettings.DefaultModel + ")."
                : FailedMessage),
            _ => (502, FailedMessage)
        };

        /// <summary>تاریخچه‌ی کلاینت: فقط user/model با متن، ۲۰ نوبت آخر، شروع با user، هر نوبت حداکثر MaxHistoryTextLength.</summary>
        public static JsonArray BuildContents(IEnumerable<AssistantTurn>? history, string message)
        {
            var turns = (history ?? Enumerable.Empty<AssistantTurn>())
                .Where(t => t != null && (t.Role == "user" || t.Role == "model") && !string.IsNullOrWhiteSpace(t.Text))
                .Select(t => (Role: t.Role!, Text: t.Text!.Trim()))
                .ToList();
            if (turns.Count > MaxHistoryTurns) turns = turns.Skip(turns.Count - MaxHistoryTurns).ToList();
            while (turns.Count > 0 && turns[0].Role != "user") turns.RemoveAt(0);
            // درخواست قبلی ناموفق بود (پیام کاربر بی‌پاسخ): دو نوبت پیاپی user فرستاده نشود
            while (turns.Count > 0 && turns[^1].Role == "user") turns.RemoveAt(turns.Count - 1);

            var contents = new JsonArray();
            foreach (var (role, text) in turns)
            {
                var tx = text.Length > MaxHistoryTextLength ? text[..MaxHistoryTextLength] : text;
                contents.Add(new JsonObject { ["role"] = role, ["parts"] = new JsonArray(new JsonObject { ["text"] = tx }) });
            }
            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = message }) });
            return contents;
        }

        public async Task<AssistantOutcome> ChatAsync(CurrentUserInfoLite user, AssistantChatRequest request, CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();
            var used = new List<string>();
            var status = 200;
            // سقف کل نوبت (تا ۷ فراخوانی Gemini و ابزارها)؛ انقضا = Timeout
            using var turn = CancellationTokenSource.CreateLinkedTokenSource(ct);
            turn.CancelAfter(Deadline);
            try
            {
                var invalid = Validate(request);
                if (invalid != null) { status = 400; return new AssistantOutcome(400, null, invalid); }

                var s = await _settings.GetAsync(turn.Token);
                var key = s.IsReady ? _settings.GetApiKey(s) : null;
                if (key == null)
                {
                    return new AssistantOutcome(200, new AssistantChatResponse
                    {
                        Configured = false,
                        Reply = NotConfiguredMessage,
                        Hint = user.Role == Roles.Admin ? AdminHint : UserHint
                    }, null);
                }

                var limited = _limiter.TryAcquire(user.UserId);
                if (limited != null) { status = 429; return new AssistantOutcome(429, null, limited); }

                var declared = AssistantTools.ForRole(user.Role);
                var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), TehranTime.Zone).DateTime);
                var req = new GeminiRequest
                {
                    SystemInstruction = AssistantGuide.SystemPrompt(user.Role, today, declared.Select(t => t.Name).ToList()),
                    Contents = BuildContents(request.History, request.Message!.Trim()),
                    FunctionDeclarations = declared.Select(t => t.Declaration()).ToList()
                };

                var calls = 0;
                // هر دور: پاسخ مدل؛ اگر ابزار خواست، اجرا و ادامه؛ بعد از ۵ فراخوانی یک دور نهایی با mode=NONE
                for (var round = 0; round <= MaxToolCalls + 1; round++)
                {
                    var final = calls >= MaxToolCalls || round == MaxToolCalls + 1;
                    req.FunctionCallingMode = final ? "NONE" : "AUTO";
                    var reply = await _gemini.GenerateAsync(req, key, s.Model, s.UseSystemProxy, turn.Token);

                    if (reply.Blocked)
                        return new AssistantOutcome(200, new AssistantChatResponse { Reply = BlockedMessage, Tools = used }, null);
                    if (final || reply.FunctionCalls.Count == 0)
                    {
                        var text = !string.IsNullOrWhiteSpace(reply.Text) ? reply.Text
                            : reply.FinishReason == "MAX_TOKENS" ? MaxTokensMessage
                            : "پاسخی دریافت نشد؛ سؤال را دقیق‌تر بپرسید.";
                        return new AssistantOutcome(200, new AssistantChatResponse { Reply = text, Tools = used }, null);
                    }

                    req.Contents.Add(reply.ModelContent ?? new JsonObject
                    {
                        ["role"] = "model",
                        ["parts"] = new JsonArray(reply.FunctionCalls.Select(c => (JsonNode)new JsonObject
                        {
                            ["functionCall"] = new JsonObject { ["name"] = c.Name, ["args"] = c.Args.DeepClone() }
                        }).ToArray())
                    });
                    var responses = new JsonArray();
                    foreach (var call in reply.FunctionCalls)
                    {
                        JsonObject result;
                        if (calls >= MaxToolCalls)
                            result = new JsonObject { ["error"] = "سقف فراخوانی ابزار در این نوبت پر شد؛ با داده‌های موجود جواب بده." };
                        else
                        {
                            calls++;
                            used.Add(call.Name);
                            // نقش دوباره در اجراکننده بررسی می‌شود (ابزار اعلان‌نشده هم رد می‌شود)
                            result = await _tools.ExecuteAsync(call.Name, call.Args, user.Role, turn.Token);
                        }
                        responses.Add(new JsonObject
                        {
                            ["functionResponse"] = new JsonObject { ["name"] = call.Name, ["response"] = new JsonObject { ["result"] = result } }
                        });
                    }
                    req.Contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
                }
                return new AssistantOutcome(200, new AssistantChatResponse { Reply = FailedMessage, Tools = used }, null);
            }
            catch (GeminiException ex)
            {
                (status, var message) = ErrorFor(ex.Kind, user.Role == Roles.Admin);
                _logger.LogWarning("Assistant Gemini error user={UserId} kind={Kind} http={Http}", user.UserId, ex.Kind, ex.HttpStatus);
                return new AssistantOutcome(status, null, message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                status = 499; // کاربر درخواست را لغو کرد
                throw;
            }
            catch (OperationCanceledException) when (turn.IsCancellationRequested)
            {
                status = 504;
                _logger.LogWarning("Assistant turn deadline exceeded user={UserId}", user.UserId);
                return new AssistantOutcome(504, null, TimeoutMessage);
            }
            catch (Exception ex)
            {
                status = 500;
                // فقط نوع استثنا (بدون متن پیام، که ممکن است داده یا متن گفتگو داشته باشد)
                _logger.LogError("Assistant chat failed user={UserId} exception={ExceptionType}", user.UserId, ex.GetType().FullName);
                return new AssistantOutcome(500, null, FailedMessage);
            }
            finally
            {
                sw.Stop();
                _logger.LogInformation("Assistant chat user={UserId} role={Role} tools={Tools} durationMs={DurationMs} status={Status}",
                    user.UserId, user.Role, string.Join(",", used), sw.ElapsedMilliseconds, status);
            }
        }
    }
}
