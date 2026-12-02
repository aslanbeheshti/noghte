using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers;

[ApiController]
[Route("api/dashboard/channel-food-cost-analysis")]
[RoleAuthorize(Roles.Admin, Roles.Finance)]
public sealed class ChannelFoodCostAnalysisController(AppDbContext db, ISepidzChannelSalesService channels,
    IHifoModel2RunService runs, IHifoFoodCostService foodCost, ISettingsService settings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] string? baseFrom, [FromQuery] string? baseTo, [FromQuery] int? branchId,
        [FromQuery] string? channel, [FromQuery] int? brandId, [FromQuery] int? menuId, CancellationToken ct,
        [FromQuery] int[]? branchIds = null, [FromQuery(Name = "channels")] string[]? channelKeys = null,
        [FromQuery] int[]? brandIds = null, [FromQuery] int[]? menuIds = null,
        [FromQuery] int model = 1, [FromQuery] string? evalDate = null)
    {
        if (!SepidzController.TryDay(from, out var start) || !SepidzController.TryDay(to, out var end) ||
            !SepidzController.TryDay(baseFrom, out var baseStart) || !SepidzController.TryDay(baseTo, out var baseEnd))
            return BadRequest(new { message = "بازهٔ تاریخ مبنا یا جاری معتبر نیست." });
        if (branchId is <= 0 || (branchIds != null && branchIds.Any(id => id <= 0)))
            return BadRequest(new { message = "شناسهٔ شعبه معتبر نیست." });
        if (model is not (1 or 2))
            return BadRequest(new { message = "مدل باید ۱ یا ۲ باشد." });

        DateOnly? evaluation = null;
        Model2Result? baseCosts = null, currentCosts = null;
        if (model == 2)
        {
            var day = TehranTime.Today();
            if (!string.IsNullOrWhiteSpace(evalDate) && !SepidzController.TryDay(evalDate, out day))
                return BadRequest(new { message = "تاریخ ارزیابی معتبر نیست." });
            evaluation = day;
            var selected = new HashSet<int>(branchIds ?? []);
            if (branchId is int single) selected.Add(single);
            Model2Query Model2For(DateOnly first, DateOnly last) => new()
            {
                From = first, To = last, EvalDate = day,
                BranchId = selected.Count == 1 ? selected.Single() : null,
                BranchIds = selected.Count > 1 ? selected.Order().ToArray() : null
            };
            var baseline = Model2For(baseStart, baseEnd);
            var current = Model2For(start, end);
            var service = new HifoModel2Service(db, foodCost);
            var baseCheck = await service.CheckAsync(baseline, ct);
            var currentCheck = await service.CheckAsync(current, ct);
            var failure = new[] { baseCheck, currentCheck }.FirstOrDefault(c => !c.Ok);
            if (failure != null)
                return StatusCode(failure.Status, new { message = failure.Error, noRun = failure.NoRun });

            var stamp = await service.StampAsync(HifoModel2Service.EngineSettings(await settings.GetAsync(ct)), ct);
            baseCosts = runs.Cached(baseline, baseCheck.RunId, stamp);
            currentCosts = runs.Cached(current, currentCheck.RunId, stamp);
            var missingPeriods = new List<string>();
            if (baseCosts == null) missingPeriods.Add("base");
            if (currentCosts == null) missingPeriods.Add("current");
            if (missingPeriods.Count != 0)
                return NotFound(new
                {
                    message = "نتیجهٔ مدل ۲ برای یک یا هر دو بازه آماده نیست. «محاسبه مدل ۲» را بزنید.",
                    missingPeriods
                });
        }

        ChannelFoodCostQuery QueryFor(DateOnly first, DateOnly last) => new()
        {
            From = first, To = last, BranchId = branchId, Channel = channel, BrandId = brandId, MenuId = menuId,
            BranchIds = branchIds ?? [], ChannelKeys = channelKeys ?? [], BrandIds = brandIds ?? [], MenuIds = menuIds ?? [],
            Model = model, EvalDate = evaluation
        };
        var (result, error) = await new ChannelFoodCostAnalysisService(db, channels)
            .BuildAsync(QueryFor(baseStart, baseEnd), QueryFor(start, end), ct, baseCosts, currentCosts);
        return result is null ? BadRequest(new { message = error }) : Ok(result);
    }
}
