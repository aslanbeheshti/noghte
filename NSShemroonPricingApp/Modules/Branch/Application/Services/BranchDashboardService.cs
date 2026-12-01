using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// داشبورد شعبه، فقط از دیتابیس (فروش واقعی، پیش‌بینی، مصرف مواد اولیه، بستن روز، Safety ذخیره‌شده).
    /// شعبه همیشه از نشست است (نه از درخواست). ادمین کل بدون شعبه (FacilityId=0) نمای «مقایسه‌ی شعب» را می‌گیرد،
    /// فقط برای شعبی که CanAccessFacility اجازه می‌دهد.
    /// جمع‌ها سمت برنامه حساب می‌شوند (ستون‌های decimal؛ فقط ستون‌های لازم خوانده می‌شوند).
    /// </summary>
    public class BranchDashboardService
    {
        public const int TrendDays = 30;
        public const int TopConsumptionCount = 10;
        /// <summary>نمای مقایسه: snapshot شبانه‌ی قدیمی‌تر از این تعداد روز برای «زیر Safety» استفاده نمی‌شود.</summary>
        public const int SnapshotLookbackDays = 7;

        private readonly BranchDbContext _db;
        private readonly Func<IReadOnlyList<Facility>> _facilities;

        public BranchDashboardService(BranchDbContext db, Func<IReadOnlyList<Facility>>? facilities = null)
        {
            _db = db;
            _facilities = facilities ?? (() => Facility.All);
        }

        public async Task<BranchDashboardDto> GetAsync(CurrentUserInfo user, DateOnly today)
        {
            var yesterday = today.AddDays(-1);
            var from = yesterday.AddDays(-(TrendDays - 1));
            var dto = new BranchDashboardDto
            {
                Today = today,
                Yesterday = yesterday,
                FacilityId = user.FacilityId,
                FacilityName = user.FacilityName
            };

            if (user.FacilityId <= 0)
            {
                dto.Mode = BranchDashboardDto.ModeCompare;
                await FillComparisonAsync(dto, user, from, yesterday, today);
                return dto;
            }

            var fid = user.FacilityId;

            // فروش واقعی ۳۰ روز + همان روزِ هفته‌ی قبلِ دیروز (داخل بازه است چون ۳۰ ≥ ۸)
            var sales = await _db.SalesActualEntries.AsNoTracking()
                .Where(s => s.FacilityId == fid && s.SaleDate >= from && s.SaleDate <= yesterday)
                .Select(s => new { s.SaleDate, s.QtySold })
                .ToListAsync();
            var salesByDay = sales.GroupBy(s => s.SaleDate).ToDictionary(g => g.Key, g => g.Sum(x => x.QtySold));

            var forecast = await _db.SalesForecastEntries.AsNoTracking()
                .Where(f => f.FacilityId == fid && f.ForecastDate >= from && f.ForecastDate <= yesterday)
                .Select(f => new { f.ForecastDate, f.Quantity })
                .ToListAsync();
            var forecastByDay = forecast.GroupBy(f => f.ForecastDate).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
            dto.HasForecast = forecastByDay.Count > 0;

            for (var d = from; d <= yesterday; d = d.AddDays(1))
            {
                dto.Trend.Add(new DashboardTrendPointDto
                {
                    Date = d,
                    Actual = salesByDay.TryGetValue(d, out var a) ? a : null,
                    Forecast = forecastByDay.TryGetValue(d, out var f) ? f : null
                });
            }

            dto.Sales = Summary(salesByDay, yesterday);
            var last = await _db.SalesActualEntries.AsNoTracking()
                .Where(s => s.FacilityId == fid)
                .OrderByDescending(s => s.SaleDate)
                .Select(s => (DateOnly?)s.SaleDate)
                .FirstOrDefaultAsync();
            dto.Sales.LastSaleDate = last;
            dto.Sales.HasAnySales = last != null;

            // مصرف مواد اولیه (SalesConsumptionEntries = شکست BOM فروش واقعی هر روز)
            var consumption = await _db.SalesConsumptionEntries.AsNoTracking()
                .Where(c => c.FacilityId == fid && c.ConsumptionDate >= yesterday.AddDays(-29) && c.ConsumptionDate <= yesterday)
                .Select(c => new ConsumptionRow(c.ItemId, c.ItemName, c.UnitTitle, c.ConsumptionDate, c.ConsumedQty))
                .ToListAsync();
            dto.TopConsumption30 = TopConsumption(consumption, yesterday.AddDays(-29), yesterday);
            dto.TopConsumption7 = TopConsumption(consumption, yesterday.AddDays(-6), yesterday);

            var closures = await ClosuresAsync(new[] { fid }, yesterday, today);
            dto.Closure = new DashboardClosureDto
            {
                Yesterday = ClosureDay(closures, fid, yesterday),
                Today = ClosureDay(closures, fid, today)
            };

            dto.SafetyCount = await _db.SafetyStockItems.AsNoTracking()
                .CountAsync(s => s.FacilityId == fid && s.IsActive);
            return dto;
        }

        /// <summary>شعبی که این کاربر می‌تواند در نمای مقایسه ببیند (از Branch:Facilities، بدون 0).</summary>
        public List<Facility> AccessibleFacilities(CurrentUserInfo user)
            => _facilities()
                .Where(f => f.Id > 0 && user.CanAccessFacility(f.Id))
                .GroupBy(f => f.Id).Select(g => g.First())
                .ToList();

        private async Task FillComparisonAsync(BranchDashboardDto dto, CurrentUserInfo user, DateOnly from, DateOnly yesterday, DateOnly today)
        {
            var facilities = AccessibleFacilities(user);
            if (facilities.Count == 0) return;
            var ids = facilities.Select(f => f.Id).ToList();

            var sales = await _db.SalesActualEntries.AsNoTracking()
                .Where(s => ids.Contains(s.FacilityId) && s.SaleDate >= from && s.SaleDate <= yesterday)
                .Select(s => new { s.FacilityId, s.SaleDate, s.QtySold })
                .ToListAsync();
            var forecast = await _db.SalesForecastEntries.AsNoTracking()
                .Where(f => ids.Contains(f.FacilityId) && f.ForecastDate >= from && f.ForecastDate <= yesterday)
                .Select(f => new { f.ForecastDate, f.Quantity })
                .ToListAsync();

            // روند جمع همه‌ی شعب مجاز (برای نمودار کلی)
            var allByDay = sales.GroupBy(s => s.SaleDate).ToDictionary(g => g.Key, g => g.Sum(x => x.QtySold));
            var fcByDay = forecast.GroupBy(f => f.ForecastDate).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
            dto.HasForecast = fcByDay.Count > 0;
            for (var d = from; d <= yesterday; d = d.AddDays(1))
            {
                dto.Trend.Add(new DashboardTrendPointDto
                {
                    Date = d,
                    Actual = allByDay.TryGetValue(d, out var a) ? a : null,
                    Forecast = fcByDay.TryGetValue(d, out var f) ? f : null
                });
            }
            dto.Sales = Summary(allByDay, yesterday);
            dto.Sales.HasAnySales = sales.Count > 0 || await _db.SalesActualEntries.AsNoTracking().AnyAsync(s => ids.Contains(s.FacilityId));

            var closures = await ClosuresAsync(ids, yesterday, today);
            var safety = await _db.SafetyStockItems.AsNoTracking()
                .Where(s => ids.Contains(s.FacilityId) && s.IsActive)
                .Select(s => new { s.FacilityId, s.ItemId, s.MinimumQty })
                .ToListAsync();
            var under = await UnderSafetyFromSnapshotAsync(ids, safety.Select(s => (s.FacilityId, s.ItemId, s.MinimumQty)).ToList(), today);

            var salesByFacility = sales.GroupBy(s => s.FacilityId)
                .ToDictionary(g => g.Key, g => g.GroupBy(x => x.SaleDate).ToDictionary(x => x.Key, x => x.Sum(y => y.QtySold)));

            foreach (var f in facilities)
            {
                var byDay = salesByFacility.TryGetValue(f.Id, out var m) ? m : new Dictionary<DateOnly, decimal>();
                var s = Summary(byDay, yesterday);
                var row = new DashboardFacilityComparisonDto
                {
                    FacilityId = f.Id,
                    FacilityName = f.Name,
                    YesterdayQty = s.YesterdayQty,
                    LastWeekQty = s.LastWeekQty,
                    ChangePct = s.ChangePct,
                    Total30 = byDay.Values.Sum(),
                    YesterdayClosed = ClosureDay(closures, f.Id, yesterday).IsClosed,
                    TodayClosed = ClosureDay(closures, f.Id, today).IsClosed,
                    SafetyCount = safety.Count(x => x.FacilityId == f.Id)
                };
                for (var d = from; d <= yesterday; d = d.AddDays(1))
                    row.Trend.Add(byDay.TryGetValue(d, out var q) ? q : null);
                if (under.TryGetValue(f.Id, out var u))
                {
                    row.UnderSafety = u.Count;
                    row.UnderSafetyAsOf = u.AsOf;
                }
                dto.Facilities.Add(row);
            }
        }

        /// <summary>
        /// «زیر Safety» بدون ERP: آخرین روزی از ۷ روز اخیر که snapshot شبانه موجودی واقعی پایان روز (ActualClosingQty) را ثبت کرده.
        /// کالای Safety‌داری که در آن snapshot نیست شمرده نمی‌شود (موجودی‌اش معلوم نیست).
        /// </summary>
        private async Task<Dictionary<int, (int Count, DateOnly AsOf)>> UnderSafetyFromSnapshotAsync(
            List<int> ids, List<(int FacilityId, int ItemId, decimal MinimumQty)> safety, DateOnly today)
        {
            var result = new Dictionary<int, (int, DateOnly)>();
            var since = today.AddDays(-SnapshotLookbackDays);
            foreach (var fid in ids)
            {
                var items = safety.Where(s => s.FacilityId == fid).ToList();
                if (items.Count == 0) continue;
                var asOf = await _db.DailyInventoryLedgerEntries.AsNoTracking()
                    .Where(l => l.FacilityId == fid && l.ActualClosingQty != null && l.LedgerDate >= since && l.LedgerDate <= today)
                    .OrderByDescending(l => l.LedgerDate)
                    .Select(l => (DateOnly?)l.LedgerDate)
                    .FirstOrDefaultAsync();
                if (asOf == null) continue;
                var closing = await _db.DailyInventoryLedgerEntries.AsNoTracking()
                    .Where(l => l.FacilityId == fid && l.LedgerDate == asOf.Value && l.ActualClosingQty != null)
                    .Select(l => new { l.ItemId, l.ActualClosingQty })
                    .ToListAsync();
                var byItem = closing.GroupBy(c => c.ItemId).ToDictionary(g => g.Key, g => g.First().ActualClosingQty!.Value);
                var count = items.Count(s => byItem.TryGetValue(s.ItemId, out var onHand) && s.MinimumQty - onHand > 0);
                result[fid] = (count, asOf.Value);
            }
            return result;
        }

        private static DashboardSalesSummaryDto Summary(Dictionary<DateOnly, decimal> byDay, DateOnly yesterday)
        {
            decimal? y = byDay.TryGetValue(yesterday, out var a) ? a : null;
            decimal? w = byDay.TryGetValue(yesterday.AddDays(-7), out var b) ? b : null;
            return new DashboardSalesSummaryDto
            {
                YesterdayQty = y,
                LastWeekQty = w,
                ChangePct = y != null && w is > 0 ? Math.Round((y.Value - w.Value) / w.Value * 100m, 1) : null
            };
        }

        private sealed record ConsumptionRow(int ItemId, string ItemName, string UnitTitle, DateOnly Date, decimal Qty);

        private static List<DashboardConsumptionItemDto> TopConsumption(List<ConsumptionRow> rows, DateOnly from, DateOnly to)
            => rows.Where(r => r.Date >= from && r.Date <= to)
                .GroupBy(r => r.ItemId)
                .Select(g => new DashboardConsumptionItemDto
                {
                    ItemId = g.Key,
                    ItemName = g.Select(x => x.ItemName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? ("کالای " + g.Key),
                    UnitTitle = g.Select(x => x.UnitTitle).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "",
                    Qty = g.Sum(x => x.Qty)
                })
                .Where(x => x.Qty > 0)
                .OrderByDescending(x => x.Qty).ThenBy(x => x.ItemId)
                .Take(TopConsumptionCount)
                .ToList();

        private async Task<List<DayClosureRecord>> ClosuresAsync(IEnumerable<int> ids, DateOnly yesterday, DateOnly today)
        {
            var list = ids.ToList();
            return await _db.DayClosureRecords.AsNoTracking()
                .Where(r => list.Contains(r.FacilityId) && (r.LedgerDate == yesterday || r.LedgerDate == today))
                .ToListAsync();
        }

        private static DashboardClosureDayDto ClosureDay(List<DayClosureRecord> rows, int fid, DateOnly date)
        {
            var r = rows.Where(x => x.FacilityId == fid && x.LedgerDate == date)
                .OrderByDescending(x => x.UpdatedAt).FirstOrDefault();
            return new DashboardClosureDayDto { Date = date, IsClosed = r?.IsClosed == true, ClosedAt = r?.IsClosed == true ? r.ClosedAt : null };
        }
    }

    /// <summary>
    /// بخش ERP داشبورد شعبه (با اعتبار ERP خود کاربر، فقط GET): کالاهای زیر Safety و ۵ کالای نزدیک به اتمام
    /// (موجودی همه‌ی صفحه‌های inventory-items + Safety ذخیره‌شده؛ همان قاعده‌ی MRP: کمبود = Safety − موجودی &gt; 0،
    /// کالای Safety‌دار که در ERP نیست = موجودی صفر)، و تعداد حواله‌های دریافتی در انتظار (فهرست TransferService).
    /// نتیجه برای هر شعبه ۵ دقیقه در IMemoryCache می‌ماند (خطای ERP: ۱ دقیقه). خطای خواندن ERP به دلیل روی کاشی
    /// تبدیل می‌شود؛ خطای غیر ERP و لغو درخواست بالا می‌رود (برای لاگ هندلر سراسری) و چیزی کش نمی‌شود.
    /// </summary>
    public class BranchDashboardErpService
    {
        public const int NearStockoutCount = 5;
        public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan FailureCacheTtl = TimeSpan.FromMinutes(1);

        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly ITransferService _transferService;
        private readonly IMemoryCache _cache;
        private readonly ILogger<BranchDashboardErpService>? _logger;

        public BranchDashboardErpService(BranchDbContext db, IErpClientFactory erpClientFactory, ITransferService transferService,
            IMemoryCache cache, ILogger<BranchDashboardErpService>? logger = null)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _transferService = transferService;
            _cache = cache;
            _logger = logger;
        }

        public static string CacheKey(int facilityId) => "branch-dashboard-erp:" + facilityId;

        public async Task<BranchDashboardErpDto> GetAsync(CurrentUserInfo user)
        {
            var problem = MrpPreconditions.Check(user);
            if (problem != null)
            {
                // بدون تماس با ERP (و بدون کش)
                return new BranchDashboardErpDto
                {
                    Code = problem.Value.Code,
                    Reason = problem.Value.Code == "no_facility" ? "داشبورد ادمین کل شعبه‌ی خاصی ندارد." : problem.Value.Message,
                    AsOfUtc = DateTime.UtcNow
                };
            }

            var key = CacheKey(user.FacilityId);
            if (_cache.TryGetValue(key, out BranchDashboardErpDto? hit) && hit != null)
                return hit.CloneAsCached();

            var dto = new BranchDashboardErpDto { AsOfUtc = DateTime.UtcNow };

            var saved = await _db.SafetyStockItems.AsNoTracking()
                .Where(s => s.FacilityId == user.FacilityId && s.IsActive)
                .Select(s => new { s.ItemId, s.ItemName, s.MinimumQty })
                .ToListAsync();
            var safety = saved.GroupBy(s => s.ItemId).Select(g => g.First()).ToList();
            dto.SafetyCount = safety.Count;

            var failed = 0;
            if (safety.Count == 0)
            {
                // Safety تعریف نشده: موجودی ERP لازم نیست
                dto.UnderSafetyCount = 0;
            }
            else
            {
                try
                {
                    var erp = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
                    var stock = await BranchInventoryReader.ReadAllAsync(erp, user.FacilityId);
                    var byId = stock.GroupBy(i => i.ItemId).ToDictionary(g => g.Key, g => g.First());

                    var rows = safety.Select(s =>
                    {
                        byId.TryGetValue(s.ItemId, out var inv);
                        return new
                        {
                            s.ItemId,
                            Name = string.IsNullOrWhiteSpace(s.ItemName) ? (inv?.ItemName ?? "") : s.ItemName,
                            Unit = inv?.UnitTitle ?? "",
                            OnHand = inv?.OnHandQty ?? 0m,
                            Safety = s.MinimumQty,
                            InErp = inv != null
                        };
                    }).ToList();

                    dto.UnderSafetyCount = rows.Count(r => r.Safety - r.OnHand > 0);
                    dto.NearStockout = rows
                        .Where(r => r.Safety > 0)
                        .Select(r => new DashboardNearStockoutDto
                        {
                            ItemId = r.ItemId,
                            ItemName = r.Name,
                            UnitTitle = r.Unit,
                            OnHandQty = r.OnHand,
                            SafetyStockQty = r.Safety,
                            Ratio = Math.Round(Math.Max(0m, r.OnHand) / r.Safety, 4),
                            InErp = r.InErp
                        })
                        .OrderBy(r => r.Ratio)
                        .ThenByDescending(r => r.SafetyStockQty - r.OnHandQty)
                        .ThenBy(r => r.ItemId)
                        .Take(NearStockoutCount)
                        .ToList();
                }
                // فقط خطای خواندن ERP «ERP در دسترس نیست» می‌شود؛ خطای دیگر (دیتابیس، باگ) بالا می‌رود و کش نمی‌شود
                catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
                {
                    failed++;
                    _logger?.LogWarning(ex, "داشبورد شعبه: خواندن موجودی ERP شعبه {FacilityId} ناموفق بود", user.FacilityId);
                    dto.StockReason = MrpPreconditions.ErpFailureMessage(ex);
                }
            }

            try
            {
                dto.PendingTransfers = await _transferService.CountIncomingPendingTransfersAsync(user);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                failed++;
                _logger?.LogWarning(ex, "داشبورد شعبه: خواندن حواله‌های ناتمام شعبه {FacilityId} ناموفق بود", user.FacilityId);
                // کاشی «—» با دلیل، نه ۰ (رد ERP و فهرست ناقص هم به این‌جا می‌رسد)؛ با کش خطا (۱ دقیقه)
                dto.PendingTransfers = null;
                dto.TransfersReason = TransferService.IncomingFailureMessage(ex);
            }

            _cache.Set(key, dto, failed > 0 ? FailureCacheTtl : CacheTtl);
            return dto;
        }
    }
}
