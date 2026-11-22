using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>فروش یک کالای سپیدز با یک روش فروش در یک روز و یک شعبه‌ی ERP (جمع شعب سپیدز نگاشت‌شده).</summary>
    public class BranchDaySaleLine
    {
        public long ItemNumber { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        public string GoodsCode { get; set; } = string.Empty;
        /// <summary>روش فروش سپیدز (یا «نامشخص» برای ردیف بی‌فاکتور)</summary>
        public string SaleMethodTitle { get; set; } = string.Empty;
        /// <summary>کانال‌های ERP روش فروش (نگاشت SepidzChannelMap)؛ خالی = «بدون کانال» (همه‌ی ردیف‌های BOM)</summary>
        public List<int> Channels { get; set; } = new();
        public decimal Quantity { get; set; }
        /// <summary>PFA اتصال تأییدشده؛ null = بدون اتصال تأییدشده یا «نادیده»</summary>
        public int? PfaId { get; set; }
        /// <summary>confirmed / unconfirmed / ignored / none</summary>
        public string MapState { get; set; } = BranchDaySaleMapStates.None;
    }

    public static class BranchDaySaleMapStates
    {
        public const string Confirmed = "confirmed";
        public const string Unconfirmed = "unconfirmed";
        public const string Ignored = "ignored";
        public const string None = "none";
    }

    /// <summary>فروش ذخیره‌شده‌ی سپیدز یک شعبه‌ی ERP در یک روز (فقط دیتابیس اپ).</summary>
    public class BranchDaySales
    {
        public int FacilityId { get; set; }
        public DateOnly Date { get; set; }
        /// <summary>شعب سپیدز نگاشت‌شده به این شعبه‌ی ERP (از راه dbo.Branches.ErpFacilityId)</summary>
        public List<int> SepidzBranchIds { get; set; } = new();
        /// <summary>فروش کالا (خلاصه‌ی کالا) برای این روز ذخیره شده است</summary>
        public bool HasItemSales { get; set; }
        /// <summary>فروش به تفکیک روش فروش برای این روز ذخیره شده است</summary>
        public bool HasChannelSales { get; set; }
        public decimal ItemSalesQuantity { get; set; }
        public decimal ChannelSalesQuantity { get; set; }
        public DateTime? FetchedAt { get; set; }
        public List<BranchDaySaleLine> Lines { get; set; } = new();
        /// <summary>فروش به تفکیک کالا (بدون روش فروش، از SepidzItemSales) با جمع ناخالص و وضعیت اتصال (افزوده‌ی ۲۰۲۶-۱۱-۲۲)</summary>
        public List<BranchDayItemLine> ItemLines { get; set; } = new();
    }

    /// <summary>
    /// فروش یک کالای سپیدز در یک روز و یک شعبه‌ی ERP از «خلاصه فروش به تفکیک کالا» (SepidzItemSales، جمع شعب سپیدز نگاشت‌شده).
    /// افزوده‌ی ۲۰۲۶-۱۱-۲۲ برای «فروش واقعی ← دریافت از سپیدز» (جمع ناخالص برای فی).
    /// </summary>
    public class BranchDayItemLine
    {
        public long ItemNumber { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        public string GoodsCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        /// <summary>جمع ناخالص (فی × مقدار) به ریال</summary>
        public decimal GrossTotal { get; set; }
        /// <summary>PFA اتصال تأییدشده؛ null = بدون اتصال تأییدشده یا «نادیده»</summary>
        public int? PfaId { get; set; }
        /// <summary>نام PFA در اتصال (فقط نمایش)</summary>
        public string PfaTitle { get; set; } = string.Empty;
        /// <summary>confirmed / unconfirmed / ignored / none</summary>
        public string MapState { get; set; } = BranchDaySaleMapStates.None;
    }

    /// <summary>
    /// پل پنل مرکزی برای «انحراف مصرف روزانه» ماژول شعبه (۲۰۲۶-۱۱-۲۲): دریافت فروش سپیدز یک شعبه در یک روز (فقط خواندن از سپیدز)،
    /// فروش ذخیره‌شده به تفکیک کالا × روش فروش با اتصال تأییدشده و کانال‌های ERP، و آخرین فی HIFO ذخیره‌شده.
    /// شعبه‌ی ERP → شعب سپیدز: dbo.Branches.ErpFacilityId → SepidzBranchMaps (غیر «نادیده»).
    /// </summary>
    public interface IConsumptionVarianceSource
    {
        Task<List<int>> SepidzBranchesOfFacilityAsync(int facilityId, CancellationToken ct = default);

        /// <summary>دریافت فروش کالا و کانال سپیدز فقط برای همین روز و شعب سپیدز همین شعبه. SepidzException = خطای قابل نمایش.</summary>
        Task<SepidzFetchResult> FetchDayAsync(int facilityId, DateOnly day, string by, CancellationToken ct = default);

        Task<BranchDaySales> GetDaySalesAsync(int facilityId, DateOnly day, CancellationToken ct = default);

        /// <summary>HIFO ذخیره‌شده‌ی هر PFA از آخرین اجرای HIFO تا asOf (نبودِ اجرا تا آن روز = آخرین اجرا). به ازای واحد پایه‌ی کالا.</summary>
        Task<Dictionary<int, decimal>> LatestHifoPricesAsync(DateOnly asOf, IReadOnlyCollection<int> pfaIds, CancellationToken ct = default);
    }

    public class ConsumptionVarianceSource : IConsumptionVarianceSource
    {
        public const string NoSepidzBranchMessage = "هیچ شعبه‌ی سپیدزی به این شعبه نگاشت نشده است؛ «شعب» و «نگاشت شعب سپیدز» در پنل مرکزی را بررسی کنید.";

        private readonly AppDbContext _db;
        private readonly ISepidzItemSalesService _items;
        private readonly ISepidzChannelSalesService _channels;

        public ConsumptionVarianceSource(AppDbContext db, ISepidzItemSalesService items, ISepidzChannelSalesService channels)
        {
            _db = db;
            _items = items;
            _channels = channels;
        }

        public async Task<List<int>> SepidzBranchesOfFacilityAsync(int facilityId, CancellationToken ct = default)
        {
            var branchIds = await _db.Branches.AsNoTracking()
                .Where(b => b.ErpFacilityId == facilityId)
                .Select(b => b.Id).ToListAsync(ct);
            if (branchIds.Count == 0) return new List<int>();
            return await _db.SepidzBranchMaps.AsNoTracking()
                .Where(m => !m.Ignored && m.BranchId != null && branchIds.Contains(m.BranchId.Value))
                .OrderBy(m => m.SepidzBranchId)
                .Select(m => m.SepidzBranchId).ToListAsync(ct);
        }

        public async Task<SepidzFetchResult> FetchDayAsync(int facilityId, DateOnly day, string by, CancellationToken ct = default)
        {
            var branches = await SepidzBranchesOfFacilityAsync(facilityId, ct);
            if (branches.Count == 0) throw new SepidzException(NoSepidzBranchMessage);
            return await _items.FetchBranchesDayAsync(day, branches, by, ct);
        }

        public async Task<BranchDaySales> GetDaySalesAsync(int facilityId, DateOnly day, CancellationToken ct = default)
        {
            var result = new BranchDaySales { FacilityId = facilityId, Date = day };
            result.SepidzBranchIds = await SepidzBranchesOfFacilityAsync(facilityId, ct);
            if (result.SepidzBranchIds.Count == 0) return result;
            var ids = result.SepidzBranchIds;

            var itemRows = await _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate == day && ids.Contains(s.SepidzBranchId))
                .Select(s => new { s.ItemNumber, s.ItemTitle, s.GoodsCode, s.Quantity, s.GrossTotal, s.FetchedAt }).ToListAsync(ct);
            result.HasItemSales = itemRows.Count > 0;
            result.ItemSalesQuantity = itemRows.Sum(r => r.Quantity);
            if (itemRows.Count > 0)
            {
                var itemNumbers = itemRows.Select(r => r.ItemNumber).Distinct().ToList();
                var itemMaps = await _db.SepidzItemMaps.AsNoTracking()
                    .Where(m => itemNumbers.Contains(m.ItemNumber))
                    .ToDictionaryAsync(m => m.ItemNumber, ct);
                foreach (var g in itemRows.GroupBy(r => r.ItemNumber))
                {
                    itemMaps.TryGetValue(g.Key, out var map);
                    var state = MapStateOf(map);
                    result.ItemLines.Add(new BranchDayItemLine
                    {
                        ItemNumber = g.Key,
                        ItemTitle = map != null && !string.IsNullOrWhiteSpace(map.ItemTitle) ? map.ItemTitle : g.First().ItemTitle,
                        GoodsCode = g.First().GoodsCode,
                        Quantity = g.Sum(x => x.Quantity),
                        GrossTotal = g.Sum(x => x.GrossTotal),
                        PfaId = state == BranchDaySaleMapStates.Confirmed ? map!.PfaId : null,
                        PfaTitle = map?.PfaTitle ?? string.Empty,
                        MapState = state
                    });
                }
                result.ItemLines = result.ItemLines.OrderBy(l => l.ItemTitle, StringComparer.Ordinal).ThenBy(l => l.ItemNumber).ToList();
            }

            var channelRows = await _db.SepidzItemChannelSales.AsNoTracking()
                .Where(s => s.SaleDate == day && ids.Contains(s.SepidzBranchId))
                .ToListAsync(ct);
            result.HasChannelSales = channelRows.Count > 0;
            result.ChannelSalesQuantity = channelRows.Sum(r => r.Quantity);
            var fetched = itemRows.Select(r => (DateTime?)r.FetchedAt).Concat(channelRows.Select(r => (DateTime?)r.FetchedAt)).ToList();
            result.FetchedAt = fetched.Count == 0 ? null : fetched.Max();
            if (channelRows.Count == 0) return result;

            var config = await _channels.GetMapAsync(ct);
            var numbers = channelRows.Select(r => r.ItemNumber).Distinct().ToList();
            var maps = await _db.SepidzItemMaps.AsNoTracking()
                .Where(m => numbers.Contains(m.ItemNumber))
                .ToDictionaryAsync(m => m.ItemNumber, ct);

            // یک روش فروش با املاهای مختلف = یک گروه (کلید نرمال‌شده)، جمع شعب سپیدز همان شعبه
            foreach (var g in channelRows.GroupBy(r => (r.ItemNumber, Key: SepidzChannelAggregation.MethodKey(r.SaleMethodTitle))))
            {
                var first = g.First();
                var title = g.GroupBy(x => x.SaleMethodTitle).OrderByDescending(x => x.Sum(y => y.Quantity)).First().Key;
                var unknown = title == SepidzItemChannelSale.UnknownMethod;
                maps.TryGetValue(g.Key.ItemNumber, out var map);
                var state = map == null ? BranchDaySaleMapStates.None
                    : map.Ignored ? BranchDaySaleMapStates.Ignored
                    : map.Confirmed && map.PfaId != null ? BranchDaySaleMapStates.Confirmed
                    : BranchDaySaleMapStates.Unconfirmed;
                result.Lines.Add(new BranchDaySaleLine
                {
                    ItemNumber = g.Key.ItemNumber,
                    ItemTitle = map != null && !string.IsNullOrWhiteSpace(map.ItemTitle) ? map.ItemTitle : first.ItemTitle,
                    GoodsCode = first.GoodsCode,
                    SaleMethodTitle = title,
                    Channels = unknown ? new List<int>() : config.ChannelsOf(title),
                    Quantity = g.Sum(x => x.Quantity),
                    PfaId = state == BranchDaySaleMapStates.Confirmed ? map!.PfaId : null,
                    MapState = state
                });
            }
            result.Lines = result.Lines.OrderBy(l => l.ItemTitle, StringComparer.Ordinal).ThenBy(l => l.SaleMethodTitle, StringComparer.Ordinal).ToList();
            return result;
        }

        private static string MapStateOf(SepidzItemMap? map)
            => map == null ? BranchDaySaleMapStates.None
                : map.Ignored ? BranchDaySaleMapStates.Ignored
                : map.Confirmed && map.PfaId != null ? BranchDaySaleMapStates.Confirmed
                : BranchDaySaleMapStates.Unconfirmed;

        public async Task<Dictionary<int, decimal>> LatestHifoPricesAsync(DateOnly asOf, IReadOnlyCollection<int> pfaIds, CancellationToken ct = default)
        {
            var result = new Dictionary<int, decimal>();
            var ids = (pfaIds ?? Array.Empty<int>()).Distinct().ToList();
            if (ids.Count == 0) return result;
            var runId = await _db.HifoRuns.AsNoTracking().Where(r => r.RunDate <= asOf)
                            .OrderByDescending(r => r.RunDate).ThenByDescending(r => r.SavedAt).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct)
                        ?? await _db.HifoRuns.AsNoTracking()
                            .OrderByDescending(r => r.RunDate).ThenByDescending(r => r.SavedAt).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
            if (runId == null) return result;
            var rows = await _db.HifoRunItems.AsNoTracking()
                .Where(i => i.HifoRunId == runId && ids.Contains(i.PfaId) && i.HifoPrice != null)
                .OrderByDescending(i => i.Id)
                .Select(i => new { i.PfaId, i.HifoPrice }).ToListAsync(ct);
            foreach (var r in rows)
                if (r.HifoPrice is decimal p && p > 0) result.TryAdd(r.PfaId, p);
            return result;
        }
    }
}
