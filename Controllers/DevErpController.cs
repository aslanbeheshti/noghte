using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// ابزار عیب‌یابی توسعه: پاسخ خام یک GET از ERP (با اتصال ذخیره‌شده). فقط Admin.
    /// زیر /api/dev است، پس بیرون از محیط Development (Program.cs) 404 برمی‌گرداند.
    /// IErpClient فقط GET دارد؛ هیچ نوشتنی روی ERP ممکن نیست.
    /// </summary>
    [ApiController]
    [Route("api/dev/erp")]
    [RoleAuthorize(Roles.Admin)]
    public class DevErpController : ControllerBase
    {
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _factory;

        public DevErpController(ISettingsService settings, IErpClientFactory factory)
        {
            _settings = settings;
            _factory = factory;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string path, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Contains("://")) return BadRequest(new { message = "path نسبی لازم است." });
            var s = await _settings.GetAsync(ct);
            var connection = _settings.GetConnection(s);
            if (connection == null) return BadRequest(new { message = "اتصال ERP تنظیم نشده است." });
            var json = await _factory.Create(connection).GetAsync(path.TrimStart('/'), ct);
            return Content(json, "application/json");
        }
    }
}
