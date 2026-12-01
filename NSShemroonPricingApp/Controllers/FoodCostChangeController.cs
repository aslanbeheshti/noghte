using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// کارت داشبورد «تحلیل تغییر فودکست»: دو دوره از گزارش فودکاست ٪ را می‌گیرد و تغییر را
    /// به اثر حجم، نرخ، ترکیب منو و اثر متقابل می‌شکند. فقط خواندن؛ هیچ نوشتنی روی ERP یا سپیدز نیست.
    /// </summary>
    [ApiController]
    [Route("api/hifo/food-cost-change")]
    [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
    public class FoodCostChangeController : ControllerBase
    {
        private readonly FoodCostChangeService _svc;

        public FoodCostChangeController(IHifoFoodCostService foodCost)
            => _svc = new FoodCostChangeService(foodCost);

        public const string BadRangeMessage = "بازهٔ تاریخ معتبر نیست.";
        public const string BadIdsMessage = "فهرست شعب یا غذاها معتبر نیست.";

        /// <summary>GET ?from=&amp;to=&amp;compareFrom=&amp;compareTo=[&amp;branchIds=1,2][&amp;pfaIds=10,11]</summary>
        [HttpGet]
        public async Task<IActionResult> Get(
            [FromQuery] string? from, [FromQuery] string? to,
            [FromQuery] string? compareFrom, [FromQuery] string? compareTo,
            [FromQuery] string? branchIds, [FromQuery] string? pfaIds,
            CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return BadRequest(new { message = BadRangeMessage });
            if (!SepidzController.TryDay(compareFrom, out var cf) || !SepidzController.TryDay(compareTo, out var cto))
                return BadRequest(new { message = BadRangeMessage });
            if (f > t || cf > cto)
                return BadRequest(new { message = BadRangeMessage });
            if (!TryIds(branchIds, out var b) || !TryIds(pfaIds, out var p))
                return BadRequest(new { message = BadIdsMessage });

            var (r, err) = await _svc.GetAsync(new FoodCostChangeQuery
            {
                From = f, To = t, CompareFrom = cf, CompareTo = cto,
                BranchIds = b, PfaIds = p
            }, ct);

            return r == null ? BadRequest(new { message = err }) : Ok(r);
        }

        /// <summary>«1,2,3» → فهرست شناسه؛ خالی = null؛ نامعتبر = false</summary>
        internal static bool TryIds(string? csv, out List<int>? ids)
        {
            ids = null;
            if (string.IsNullOrWhiteSpace(csv)) return true;
            var list = new List<int>();
            foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
                    return false;
                list.Add(id);
            }
            ids = list.Count > 0 ? list : null;
            return true;
        }
    }
}
