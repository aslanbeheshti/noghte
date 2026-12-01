using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo;

public sealed record HifoStandardSalePrice(DateOnly? Date, decimal? UnitPrice, bool Conflict = false);

/// <summary>فی واقعی گزارش خلاصهٔ کالای سپیدز برای روز مرجع جزئیات فودکاست.</summary>
public sealed class HifoStandardSalePriceService(
    AppDbContext db, ISepidzSettingsService settings, ISepidzClientFactory factory, IMemoryCache cache)
{
    private static readonly SemaphoreSlim ReadGate = new(1);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(2);

    public Task<HifoStandardSalePrice> GetAsync(int pfaId, int? branchId, DateOnly through, CancellationToken ct)
        => FindAsync(db, pfaId, branchId, through, ReadDayAsync, ct);

    internal static async Task<HifoStandardSalePrice> FindAsync(AppDbContext db, int pfaId, int? branchId, DateOnly through,
        Func<DateOnly, IReadOnlyList<int>, CancellationToken, Task<IReadOnlyDictionary<int, List<SepidzItemSaleRow>>>> readDay, CancellationToken ct)
    {
        var history = from sale in db.SepidzItemSales.AsNoTracking()
                      join item in db.SepidzItemMaps on sale.ItemNumber equals item.ItemNumber
                      join branch in db.SepidzBranchMaps on sale.SepidzBranchId equals branch.SepidzBranchId
                      where item.PfaId == pfaId && item.Confirmed && !item.Ignored && !branch.Ignored &&
                            branch.BranchId != null && (branchId == null || branch.BranchId == branchId) &&
                            sale.SaleDate <= through && sale.Quantity > 0 && sale.GrossTotal > 0
                      select new { sale.SaleDate, sale.ItemNumber, sale.SepidzBranchId };

        DateOnly? before = null;
        while (true)
        {
            var date = await history.Where(x => before == null || x.SaleDate < before)
                .OrderByDescending(x => x.SaleDate).Select(x => (DateOnly?)x.SaleDate).FirstOrDefaultAsync(ct);
            if (date == null) return new(null, null);
            before = date;

            var candidates = await history.Where(x => x.SaleDate == date).ToListAsync(ct);
            if (candidates.Count == 0) continue;
            var branches = candidates.Select(x => x.SepidzBranchId).Distinct().ToList();
            var raw = await readDay(date.Value, branches, ct);
            var prices = (from candidate in candidates
                          from row in raw[candidate.SepidzBranchId]
                          where row.Number == candidate.ItemNumber && row.Quantity > 0 && row.UnitPrice > 0
                          select row.UnitPrice).Distinct().Take(2).ToList();
            // ابطال یا اصلاح فروش در سپیدز ممکن است تاریخچهٔ محلی را موقتاً کهنه کرده باشد.
            if (prices.Count > 0) return new(date, prices.Count == 1 ? prices[0] : null, prices.Count > 1);
        }
    }

    private async Task<IReadOnlyDictionary<int, List<SepidzItemSaleRow>>> ReadDayAsync(
        DateOnly day, IReadOnlyList<int> branches, CancellationToken ct)
    {
        var connection = settings.GetConnection(await settings.GetAsync(ct))
            ?? throw new SepidzException(SepidzSalesService.NotConfiguredMessage);

        await ReadGate.WaitAsync(ct);
        try
        {
            var result = new Dictionary<int, List<SepidzItemSaleRow>>();
            var missing = new List<int>();
            foreach (var branch in branches)
            {
                if (cache.TryGetValue(Key(branch), out List<SepidzItemSaleRow>? rows) && rows != null) result[branch] = rows;
                else missing.Add(branch);
            }
            if (missing.Count == 0) return result;

            await using var client = factory.Create(connection);
            foreach (var branch in missing)
            {
                var rows = await client.GetItemSalesAsync(day, branch, ct);
                result[branch] = cache.Set(Key(branch), rows, CacheDuration);
            }
            return result;
        }
        finally { ReadGate.Release(); }

        object Key(int branch) => (typeof(HifoStandardSalePriceService), connection.BaseUrl, connection.Username, connection.LoginBranchId, day, branch);
    }
}
