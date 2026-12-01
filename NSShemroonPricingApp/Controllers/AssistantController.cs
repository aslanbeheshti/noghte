using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Assistant;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// «دستیار هوشمند» پنل مرکزی (Gemini). گفتگو و وضعیت برای همه‌ی نقش‌های پنل مرکزی؛ تنظیمات فقط Admin.
    /// کلید API هرگز برگردانده نمی‌شود (فقط hasApiKey). دستیار فقط‌خواندنی است.
    /// </summary>
    [ApiController]
    [Route("api/assistant")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Warehouse, Roles.Viewer)]
    public class AssistantController : ControllerBase
    {
        private readonly IAssistantService _assistant;
        private readonly IAssistantSettingsService _settings;

        public AssistantController(IAssistantService assistant, IAssistantSettingsService settings)
        {
            _assistant = assistant;
            _settings = settings;
        }

        /// <summary>POST /api/assistant/chat {message, history:[{role:user|model, text}]}</summary>
        [HttpPost("chat")]
        public async Task<IActionResult> Chat([FromBody] AssistantChatRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            var r = await _assistant.ChatAsync(new CurrentUserInfoLite(user.UserId, user.Role), request ?? new AssistantChatRequest(), ct);
            if (r.Response != null) return StatusCode(r.StatusCode, r.Response);
            return StatusCode(r.StatusCode, new { message = r.Error });
        }

        /// <summary>GET /api/assistant/status — {configured, enabled} برای ویجت.</summary>
        [HttpGet("status")]
        public async Task<IActionResult> Status(CancellationToken ct)
        {
            var s = await _settings.GetAsync(ct);
            var admin = CurrentUserAccessor.Get(HttpContext).Role == Roles.Admin;
            var ready = s.IsReady && _settings.GetApiKey(s) != null;
            return Ok(new
            {
                configured = ready,
                enabled = s.Enabled,
                message = ready ? null : AssistantService.NotConfiguredMessage,
                hint = ready ? null : admin ? AssistantService.AdminHint : AssistantService.UserHint
            });
        }

        [HttpGet("settings")]
        [RoleAuthorize(Roles.Admin)]
        public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(await _settings.GetForUiAsync(ct));

        /// <summary>PUT /api/assistant/settings {enabled, model, apiKey?, clearApiKey?, useSystemProxy} — کلید خالی = کلید قبلی حفظ شود.</summary>
        [HttpPut("settings")]
        [RoleAuthorize(Roles.Admin)]
        public async Task<IActionResult> SaveSettings([FromBody] AssistantSettingsUpdate? request, CancellationToken ct)
        {
            var error = await _settings.SaveAsync(request ?? new AssistantSettingsUpdate(), CurrentUserAccessor.Get(HttpContext).Username, ct);
            if (error != null) return BadRequest(new { message = error });
            return Ok(await _settings.GetForUiAsync(ct));
        }

        /// <summary>
        /// POST /api/assistant/test-connection {model?, apiKey?, useSystemProxy?} — یک درخواست کوچک به Gemini با مقادیر فرم
        /// (کلید خالی = کلید ذخیره‌شده). چیزی ذخیره نمی‌شود؛ کلید و متن پاسخ هرگز برنمی‌گردد.
        /// </summary>
        [HttpPost("test-connection")]
        [RoleAuthorize(Roles.Admin)]
        public async Task<IActionResult> TestConnection([FromBody] AssistantSettingsUpdate? request, [FromServices] IGeminiClient gemini,
            [FromServices] ILogger<AssistantController> logger, CancellationToken ct)
        {
            request ??= new AssistantSettingsUpdate();
            var saved = await _settings.GetAsync(ct);
            var model = string.IsNullOrWhiteSpace(request.Model) ? saved.Model : request.Model.Trim();
            var modelError = AssistantSettingsService.ValidateModel(model);
            if (modelError != null) return BadRequest(new { message = modelError });
            var key = string.IsNullOrWhiteSpace(request.ApiKey) ? _settings.GetApiKey(saved) : request.ApiKey.Trim();
            if (key == null) return BadRequest(new { message = "ابتدا کلید API را وارد کنید (یا کلید ذخیره‌شده قابل خواندن نیست؛ دوباره واردش کنید)." });

            var ping = new GeminiRequest
            {
                SystemInstruction = "Reply with exactly: OK",
                Contents = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = "ping" }) })
            };
            try
            {
                await gemini.GenerateAsync(ping, key, model, request.UseSystemProxy ?? saved.UseSystemProxy, ct);
                return Ok(new { ok = true, message = "اتصال به Gemini برقرار است و مدل «" + model + "» پاسخ داد." });
            }
            catch (GeminiException ex)
            {
                // فقط متادیتا؛ هرگز کلید یا متن پاسخ
                logger.LogWarning("Assistant test-connection failed kind={Kind} http={Http}", ex.Kind, ex.HttpStatus);
                return BadRequest(new { message = AssistantService.ErrorFor(ex.Kind, admin: true).Message });
            }
        }
    }
}
