using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// تب «فودکاست به تفکیک کانال» ماژول HIFO (هزینه‌ی کانال، فاز B): گزارش (Admin، Finance و Viewer، مثل تب فودکاست) و اکسل
    /// (Admin و Finance). مدل ۱ از اجراهای HIFO ذخیره‌شده، مدل ۲ از نتیجه‌ی کش‌شده‌ی تب مدل دوم (محاسبه همان‌جا یا با api/hifo/model2/runs).
    /// گزارش و اکسل فقط دیتابیس اپ را می‌خوانند. فی هر غذا از گزارش فقط‌خواندنی سپیدز خوانده می‌شود.
    /// </summary>
    [ApiController]
    [Route("api/hifo/channel-food-cost")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class HifoChannelFoodCostController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly ISepidzChannelSalesService _channels;
        private readonly IHifoModel2RunService _model2;
        private readonly IHifoFoodCostService _fc;
        private readonly ISettingsService _settings;

        public HifoChannelFoodCostController(AppDbContext db, ISepidzChannelSalesService channels, IHifoModel2RunService model2,
            IHifoFoodCostService fc, ISettingsService settings)
        {
            _db = db;
            _channels = channels;
            _model2 = model2;
            _fc = fc;
            _settings = settings;
        }

        private async Task<(ChannelFoodCostResult? Result, IActionResult? Error)> BuildAsync(string? from, string? to, int? branchId, string? channel, int? brandId, int? menuId,
            int? model, string? evalDate, CancellationToken ct)
        {
            if (!SepidzController.TryDay(from, out var f) || !SepidzController.TryDay(to, out var t))
                return (null, BadRequest(new { message = "بازه‌ی تاریخ معتبر نیست." }));
            var m = model ?? 1;
            if (m is not (1 or 2)) return (null, BadRequest(new { message = "مدل باید ۱ یا ۲ باشد." }));
            // ورودی پیش از هر جست‌وجوی کش مدل ۲
            if (f > t) return (null, BadRequest(new { message = "«از تاریخ» بعد از «تا تاریخ» است." }));
            if (t.DayNumber - f.DayNumber + 1 > ChannelFoodCostService.MaxRangeDays)
                return (null, BadRequest(new { message = "حداکثر " + ChannelFoodCostService.MaxRangeDays + " روز در هر گزارش." }));
            if (!ChannelFoodCostService.TryFilter(channel, out _)) return (null, BadRequest(new { message = ChannelFoodCostService.InvalidChannelMessage }));
            var bmError = await new ChannelFoodCostService(_db, _channels).CheckBrandMenuAsync(brandId, menuId, ct);
            if (bmError != null) return (null, BadRequest(new { message = bmError }));
            var branch = branchId is > 0 ? branchId : null;
            Model2Result? m2 = null;
            DateOnly? eval = null;
            if (m == 2)
            {
                DateOnly e;
                if (string.IsNullOrWhiteSpace(evalDate)) e = TehranTime.Today();
                else if (!SepidzController.TryDay(evalDate, out e)) return (null, BadRequest(new { message = "تاریخ ارزیابی معتبر نیست." }));
                eval = e;
                var q2 = new Model2Query { From = f, To = t, EvalDate = e, BranchId = branch };
                var svc = new HifoModel2Service(_db, _fc);
                var check = await svc.CheckAsync(q2, ct);
                if (!check.Ok)
                    return (null, check.Status == 409 ? Conflict(new { message = check.Error, noRun = check.NoRun }) : BadRequest(new { message = check.Error, noRun = check.NoRun }));
                var stamp = await svc.StampAsync(HifoModel2Service.EngineSettings(await _settings.GetAsync(ct)), ct);
                m2 = _model2.Cached(q2, check.RunId, stamp);
                if (m2 == null)
                    return (null, NotFound(new { message = "مدل دوم برای این بازه، شعبه و تاریخ ارزیابی هنوز محاسبه نشده (یا نتیجه منقضی شده)؛ «محاسبه‌ی مدل ۲» را بزنید.", notComputed = true }));
            }
            var (r, err) = await new ChannelFoodCostService(_db, _channels).BuildAsync(new ChannelFoodCostQuery
            {
                From = f, To = t, BranchId = branch, Channel = channel, Model = m, EvalDate = eval, BrandId = brandId, MenuId = menuId
            }, m2, ct);
            return r == null ? (null, BadRequest(new { message = err })) : (r, null);
        }

        [HttpGet]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> Report([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, [FromQuery] string? channel, [FromQuery] int? brandId, [FromQuery] int? menuId,
            [FromQuery] int? model, [FromQuery] string? evalDate, CancellationToken ct)
        {
            var (r, error) = await BuildAsync(from, to, branchId, channel, brandId, menuId, model, evalDate, ct);
            return error ?? Ok(r);
        }

        [HttpGet("excel")]
        public async Task<IActionResult> Excel([FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? branchId, [FromQuery] string? channel, [FromQuery] int? brandId, [FromQuery] int? menuId,
            [FromQuery] int? model, [FromQuery] string? evalDate, [FromQuery] bool? packaging, CancellationToken ct)
        {
            var (r, error) = await BuildAsync(from, to, branchId, channel, brandId, menuId, model, evalDate, ct);
            if (error != null) return error;
            var settings = await _settings.GetAsync(ct);
            var branchTitle = r!.BranchId == null ? null
                : r.BranchOptions.FirstOrDefault(o => o.Id == r.BranchId)?.Title
                  ?? await _db.Branches.AsNoTracking().Where(b => b.Id == r.BranchId).Select(b => b.Title).FirstOrDefaultAsync(ct)
                  ?? "#" + r.BranchId;
            return File(ChannelFoodCostExcel.Build(r, branchTitle, packaging == true, settings.Currency), ExcelExportService.ContentType, ChannelFoodCostExcel.FileName(r));
        }

        [HttpGet("standard-sale-price")]
        [RoleAuthorize(Roles.Admin, Roles.Finance, Roles.Viewer)]
        public async Task<IActionResult> StandardSalePrice([FromQuery] int pfaId, [FromQuery] int? branchId,
            [FromQuery] string? to, [FromServices] HifoStandardSalePriceService prices, CancellationToken ct)
        {
            if (pfaId <= 0 || branchId is <= 0 || !SepidzController.TryDay(to, out var through))
                return BadRequest(new { message = "غذا، شعبه یا تاریخ معتبر نیست." });

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            try { return Ok(await prices.GetAsync(pfaId, branchId, through, timeout.Token)); }
            catch (SepidzException) { return StatusCode(503, new { message = "دریافت قیمت استاندارد از سپیدز ناموفق بود." }); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return StatusCode(503, new { message = "سپیدز در مهلت مقرر پاسخ نداد." });
            }
        }
    }
}
