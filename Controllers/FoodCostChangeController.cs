using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// تب «تحلیل تغییر فودکست» (Admin، Finance و Viewer، مثل تب فودکاست): دو بازه را از گزارش
    /// «فودکاست به تفکیک کانال» می‌گیرد و تغییر را به اثر مقدار، اثر بهای واحد، ترکیب و اثر متقابل می‌شکند.
    /// نسخه‌ی اول فقط مدل ۱ (اجراهای HIFO ذخیره‌شده). فقط دیتابیس اپ خوانده می‌شود.
    /// </summary>
    [ApiController]
    [Route("api/hifo/food-cost-change")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class FoodCostChangeController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly ISepidzChannelSalesService _channels;

        public FoodCostChangeController(AppDbContext db, ISepidzChannelSalesService channels)
        {
            _db = db;
            _channels = channels;
        }

        public const string BadRangeMessage = "بازه‌ی تاریخ معتبر نیست.";

        /// <summary>GET ?from=&amp;to=&amp;compareFrom=&amp;compareTo=[&amp;branchId][&amp;channel][&amp;brandId][&amp;menuId]</summary>
        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Report(
            [FromQuery] string? from, [FromQuery] string? to,
            [FromQuery] string? compareFrom, [FromQuery] string? compareTo,
            [FromQuery] int? branchId, [FromQuery] string? channel,
            [FromQuery] int? brandId, [FromQuery] int? menuId,
            CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = BadRangeMessage });
            if (!SepidzController.TryDay(compareFrom, out var cf) || !SepidzController.TryDay(compareTo, out var cto))
                return BadRequest(new { message = BadRangeMessage });
            if (f > t || cf > cto) return BadRequest(new { message = BadRangeMessage });

            if (t.DayNumber - f.DayNumber + 1 > ChannelFoodCostService.MaxRangeDays
                || cto.DayNumber - cf.DayNumber + 1 > ChannelFoodCostService.MaxRangeDays)
                return BadRequest(new { message = "حداکثر " + ChannelFoodCostService.MaxRangeDays + " روز در هر دوره." });

            if (!ChannelFoodCostService.TryFilter(channel, out _))
                return BadRequest(new { message = ChannelFoodCostService.InvalidChannelMessage });

            var channelSvc = new ChannelFoodCostService(_db, _channels);
            var bmError = await channelSvc.CheckBrandMenuAsync(brandId, menuId, ct);
            if (bmError != null) return BadRequest(new { message = bmError });

            var svc = new FoodCostChangeService(channelSvc);
            var (r, err) = await svc.GetAsync(new FoodCostChangeQuery
            {
                From = f, To = t,
                CompareFrom = cf, CompareTo = cto,
                BranchId = branchId is > 0 ? branchId : null,
                Channel = channel,
                BrandId = brandId,
                MenuId = menuId,
                Model = 1
            }, ct);

            return r == null ? BadRequest(new { message = err }) : Ok(r);
        }
    }
}
