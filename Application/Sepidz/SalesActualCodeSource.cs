using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>کد ERP و کدهای سپیدز یک PFA برای جدول «فروش واقعی روز» (افزوده‌ی ۲۰۲۶-۱۱-۲۳).</summary>
    public class SalesActualItemCodes
    {
        /// <summary>کد PFA: از اتصال تأییدشده‌ی سپیدز، وگرنه آخرین کد شناخته‌شده در HIFO/قیمت‌گذاری، وگرنه شناسه‌ی PFA</summary>
        public string ErpCode { get; set; } = string.Empty;

        /// <summary>کد کالاهای سپیدز با اتصال تأییدشده و غیر «نادیده» به این PFA، جداشده با «، »؛ خالی = بدون اتصال</summary>
        public string SepidzCodes { get; set; } = string.Empty;
    }

    /// <summary>
    /// پل پنل مرکزی برای ستون‌های «کد ERP» و «کد سپیدز» فروش واقعی ماژول شعبه (پلن plan-ns-shemroon-branch-sales-actual-table-tools).
    /// فقط خواندن از دیتابیس اپ (SepidzItemMaps، HifoRunItems، PriceSnapshotItems)؛ بدون تماس ERP یا سپیدز.
    /// </summary>
    public interface ISalesActualCodeSource
    {
        /// <summary>برای هر PFA درخواستی یک ردیف (همیشه پر: کمترین حالت کد ERP = شناسه‌ی PFA).</summary>
        Task<Dictionary<int, SalesActualItemCodes>> CodesForPfasAsync(IReadOnlyCollection<int> pfaIds, CancellationToken ct = default);
    }

    public class SalesActualCodeSource : ISalesActualCodeSource
    {
        public const string Separator = "، ";

        private readonly AppDbContext _db;

        public SalesActualCodeSource(AppDbContext db) => _db = db;

        public async Task<Dictionary<int, SalesActualItemCodes>> CodesForPfasAsync(IReadOnlyCollection<int> pfaIds, CancellationToken ct = default)
        {
            var result = new Dictionary<int, SalesActualItemCodes>();
            var ids = (pfaIds ?? Array.Empty<int>()).Distinct().ToList();
            if (ids.Count == 0) return result;

            var maps = await _db.SepidzItemMaps.AsNoTracking()
                .Where(m => m.PfaId != null && ids.Contains(m.PfaId.Value) && m.Confirmed && !m.Ignored)
                .Select(m => new { PfaId = m.PfaId!.Value, m.ItemNumber, m.PfaCode, m.UpdatedAt })
                .ToListAsync(ct);
            var byPfa = maps.GroupBy(m => m.PfaId).ToDictionary(g => g.Key, g => g.ToList());

            // PFAهای بدون کد در اتصال: آخرین کد ذخیره‌شده در HIFO و سپس در snapshot قیمت‌گذاری
            var missing = ids.Where(id => !byPfa.TryGetValue(id, out var l) || l.All(m => string.IsNullOrWhiteSpace(m.PfaCode))).ToList();
            var known = new Dictionary<int, string>();
            if (missing.Count > 0)
            {
                var hifo = await _db.HifoRunItems.AsNoTracking()
                    .Where(i => missing.Contains(i.PfaId) && i.Code != "")
                    .OrderByDescending(i => i.Id)
                    .Select(i => new { i.PfaId, i.Code }).ToListAsync(ct);
                foreach (var h in hifo) if (!string.IsNullOrWhiteSpace(h.Code)) known.TryAdd(h.PfaId, h.Code.Trim());
                var still = missing.Where(id => !known.ContainsKey(id)).ToList();
                if (still.Count > 0)
                {
                    var snaps = await _db.PriceSnapshotItems.AsNoTracking()
                        .Where(i => still.Contains(i.PfaId) && i.Code != "")
                        .OrderByDescending(i => i.Id)
                        .Select(i => new { i.PfaId, i.Code }).ToListAsync(ct);
                    foreach (var s in snaps) if (!string.IsNullOrWhiteSpace(s.Code)) known.TryAdd(s.PfaId, s.Code.Trim());
                }
            }

            foreach (var id in ids)
            {
                byPfa.TryGetValue(id, out var list);
                var mapCode = list?.Where(m => !string.IsNullOrWhiteSpace(m.PfaCode))
                    .OrderByDescending(m => m.UpdatedAt).Select(m => m.PfaCode.Trim()).FirstOrDefault();
                result[id] = new SalesActualItemCodes
                {
                    ErpCode = mapCode ?? (known.TryGetValue(id, out var k) ? k : id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    SepidzCodes = list == null ? string.Empty
                        : string.Join(Separator, list.Select(m => m.ItemNumber).Distinct().OrderBy(n => n)
                            .Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                };
            }
            return result;
        }
    }
}
