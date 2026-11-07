using System.Globalization;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// «کاردکس قیمت کالا»: ردیابی قیمت یک کالا (ریز اسناد / خلاصه‌ی روزانه برای مواد خام، سری قیمت ذخیره‌شده و درخت BOM
    /// برای نیمه‌ساخته/نهایی) و خروجی اکسل. Admin، Finance و Viewer؛ Warehouse نه. ERP فقط خوانده می‌شود.
    /// </summary>
    [ApiController]
    [Route("api/kardex")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
    public class KardexController : ControllerBase
    {
        private readonly IItemKardexService _kardex;
        private readonly ISettingsService _settings;

        public KardexController(IItemKardexService kardex, ISettingsService settings)
        {
            _kardex = kardex;
            _settings = settings;
        }

        /// <summary>GET /api/kardex/items?q= — کالاهای آخرین قیمت ذخیره‌شده + مواد اولیه‌ی فعال انبار مبنا.</summary>
        [HttpGet("items")]
        public async Task<IActionResult> Items([FromQuery] string? q, CancellationToken ct)
        {
            try
            {
                return Ok(await _kardex.ItemsAsync(q, ct));
            }
            catch (KardexException ex)
            {
                return Error(ex);
            }
            catch (Exception ex) when (ItemKardexService.IsErpFailure(ex, ct))
            {
                return StatusCode(502, new { message = ItemKardexService.ErpMessage(ex) });
            }
        }

        /// <summary>GET /api/kardex/raw/{pfaId}?from=&amp;to= — ریز اسناد، خلاصه‌ی روزانه و مانده‌ی ابتدای بازه.</summary>
        [HttpGet("raw/{pfaId:int}")]
        public async Task<IActionResult> Raw(int pfaId, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            if (!TryRange(from, to, out var f, out var t, out var error)) return BadRequest(new { message = error });
            try
            {
                return Ok(await _kardex.RawAsync(pfaId, f, t, ct));
            }
            catch (KardexException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET /api/kardex/bom/{pfaId}?from=&amp;to= — قیمت‌های ذخیره‌شده‌ی روزانه با درخت BOM هر روز.</summary>
        [HttpGet("bom/{pfaId:int}")]
        public async Task<IActionResult> Bom(int pfaId, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            if (!TryRange(from, to, out var f, out var t, out var error)) return BadRequest(new { message = error });
            try
            {
                return Ok(await _kardex.BomAsync(pfaId, f, t, true, ct));
            }
            catch (KardexException ex)
            {
                return Error(ex);
            }
        }

        /// <summary>GET /api/kardex/excel?pfaId=&amp;kind=raw|bom&amp;view=details|daily&amp;from=&amp;to= — همان جدول روی صفحه.</summary>
        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] int pfaId, [FromQuery] string? kind, [FromQuery] string? view,
            [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
        {
            if (pfaId <= 0) return BadRequest(new { message = "کالا انتخاب نشده است." });
            if (!TryRange(from, to, out var f, out var t, out var error)) return BadRequest(new { message = error });
            var settings = await _settings.GetAsync(ct);
            try
            {
                byte[] bytes;
                if (kind == "bom")
                {
                    var bom = await _kardex.BomAsync(pfaId, f, t, false, ct);
                    bytes = ExcelExportService.BuildKardexSaved(Title(bom.Code, bom.Title, f, t), bom.Days, settings.Currency, new[] { bom.EmptyReason });
                }
                else
                {
                    var raw = await _kardex.RawAsync(pfaId, f, t, ct);
                    var title = Title(raw.Code, raw.Title, f, t);
                    bytes = raw.Mode == PriceSources.Erp
                        ? ExcelExportService.BuildKardexSaved(title, raw.Saved ?? new List<BomKardexDay>(), settings.Currency,
                            new[] { raw.Notice, raw.FacilityTitle.Length > 0 ? "انبار مبنا: " + raw.FacilityTitle : null, raw.EmptyReason }.Concat(raw.Warnings))
                        : view == "daily"
                            ? ExcelExportService.BuildKardexDaily(title, raw, settings.Currency)
                            : ExcelExportService.BuildKardexDetails(title, raw, settings.Currency);
                }
                var fileName = "kardex-" + pfaId + "-" + TehranTime.ToJalali(f).Replace('/', '-') + "-" + TehranTime.ToJalali(t).Replace('/', '-') + ".xlsx";
                return File(bytes, ExcelExportService.ContentType, fileName);
            }
            catch (KardexException ex)
            {
                return Error(ex);
            }
        }

        private static string Title(string code, string title, DateOnly from, DateOnly to)
            => "کاردکس قیمت کالا — " + (code.Length > 0 ? code + " " : "") + title + " — " + TehranTime.ToJalali(from) + " تا " + TehranTime.ToJalali(to);

        private ObjectResult Error(KardexException ex) => StatusCode(ex.StatusCode, new { message = ex.Message });

        /// <summary>بازه‌ی yyyy-MM-dd؛ هر کدام خالی = ماه جلالی جاری.</summary>
        private static bool TryRange(string? from, string? to, out DateOnly f, out DateOnly t, out string? error)
        {
            var month = ItemKardexService.JalaliMonth(TehranTime.Today());
            f = month.From; t = month.To; error = null;
            if (!string.IsNullOrWhiteSpace(from))
            {
                if (!DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out f)) { error = "تاریخ «از» معتبر نیست."; return false; }
            }
            if (!string.IsNullOrWhiteSpace(to))
            {
                if (!DateOnly.TryParseExact(to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) { error = "تاریخ «تا» معتبر نیست."; return false; }
            }
            return true;
        }
    }
}
