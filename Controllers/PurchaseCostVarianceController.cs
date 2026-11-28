using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers;

[ApiController]
[Route("api/purchase-cost-variance")]
[RoleAuthorize(Roles.Admin, Roles.Finance)]
public sealed class PurchaseCostVarianceController(PurchaseCostVarianceService service) : ControllerBase
{
    [HttpGet("items")]
    public async Task<IActionResult> Items([FromQuery] string? q, CancellationToken ct)
    {
        var term = q?.Trim();
        if (string.IsNullOrEmpty(term) || term.Length > 80)
            return BadRequest(new { message = "۱ تا ۸۰ نویسه از نام یا کد کالا را وارد کنید." });

        try
        {
            var result = await service.SearchAsync(term, ct);
            return result == null ? MissingConnection() : Ok(result);
        }
        catch (Exception ex) when (ex is ErpException or JsonException)
        {
            return ErpReadError();
        }
    }

    [HttpGet("report")]
    public async Task<IActionResult> Report([FromQuery] int? year, [FromQuery] int? month, [FromQuery] int[] pfaIds, CancellationToken ct)
    {
        if (pfaIds.Length is < 1 or > PurchaseCostVarianceService.MaxSelection || pfaIds.Any(id => id <= 0) ||
            pfaIds.Distinct().Count() != pfaIds.Length)
            return BadRequest(new { message = "یک تا ۲۰ کالای متفاوت از کاتالوگ انتخاب کنید." });
        if (!service.TryGetPeriods(year, month, out var previous, out var current))
            return BadRequest(new { message = "ماه و سال شمسی را با هم و در بازهٔ ماه جاری تا ۲۴ ماه پیش وارد کنید." });

        try
        {
            var result = await service.GetReportAsync(previous, current, pfaIds, ct);
            return result == null ? MissingConnection() : Ok(result);
        }
        catch (ArgumentException ex) when (ex.ParamName == nameof(pfaIds))
        {
            return BadRequest(new { message = "یک یا چند شناسهٔ کالا در کاتالوگ ERP یافت نشد." });
        }
        catch (OverflowException)
        {
            return UnprocessableEntity(new { message = "مبلغ یا مقدار یکی از اسناد خرید خارج از محدودهٔ قابل محاسبه است." });
        }
        catch (Exception ex) when (ex is ErpException or JsonException)
        {
            return ErpReadError();
        }
    }

    private ObjectResult MissingConnection()
        => StatusCode(503, new { message = "اتصال ذخیره‌شدهٔ ERP در تنظیمات پنل کامل نیست." });

    private ObjectResult ErpReadError()
        => StatusCode(502, new { message = "خواندن داده‌های ERP کامل نشد. وضعیت اتصال را بررسی کنید و دوباره تلاش کنید." });
}
