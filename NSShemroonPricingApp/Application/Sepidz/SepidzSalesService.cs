using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    public class SepidzFetchProgress
    {
        public int Done { get; set; }
        public int Total { get; set; }
        public DateOnly? Current { get; set; }
        public int Rows { get; set; }
    }

    public class SepidzFetchResult
    {
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public int Days { get; set; }
        public int Rows { get; set; }
        /// <summary>شعب سپیدزی که فروش داشتند ولی نگاشت نشده‌اند (نه «نادیده»)</summary>
        public List<string> Unmapped { get; set; } = new();
        /// <summary>روزهای ناموفق (فقط دریافت فروش کالا؛ بقیه‌ی روزها ذخیره شدند)</summary>
        public List<DateOnly> FailedDays { get; set; } = new();
        /// <summary>هشدارهای فارسی دریافت (روزهای ناموفق، ردیف‌های بی‌کد)</summary>
        public List<string> Warnings { get; set; } = new();
    }

    public class SepidzMapRow
    {
        public int SepidzBranchId { get; set; }
        public string SepidzTitle { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public bool Ignored { get; set; }
        public string Source { get; set; } = string.Empty;
        public string SourceLabel { get; set; } = string.Empty;
        /// <summary>پیشنهاد خودکار فعلی (برای دکمه‌ی «پیشنهاد»)</summary>
        public int? SuggestedBranchId { get; set; }
    }

    public class SepidzMapUpdate
    {
        public int SepidzBranchId { get; set; }
        public int? BranchId { get; set; }
        public bool Ignored { get; set; }
    }

    public class SepidzTestResult
    {
        public List<SepidzBranch> Branches { get; set; } = new();
        /// <summary>ورود انجام شد (شعبه‌ی ورود انتخاب شده بود)</summary>
        public bool LoggedIn { get; set; }
        public List<SepidzMapRow> Mappings { get; set; } = new();
    }

    public interface ISepidzSalesService
    {
        /// <summary>دریافت فروش بازه (حداکثر ۹۳ روز، هر روز یک درخواست) و upsert. فقط خواندن از سپیدز.</summary>
        Task<SepidzFetchResult> FetchRangeAsync(DateOnly from, DateOnly to, string by, IProgress<SepidzFetchProgress>? progress, CancellationToken ct);
        /// <summary>upsert ردیف‌های یک روز (همان روز = حقیقت؛ ردیف شعبه‌ای که دیگر برنگشت حذف می‌شود)</summary>
        Task<int> UpsertDayAsync(DateOnly day, IReadOnlyList<SepidzBranchSale> rows, string by, CancellationToken ct = default);
        Task<List<SepidzMapRow>> GetMappingsAsync(CancellationToken ct = default);
        /// <returns>پیام خطا یا null</returns>
        Task<string?> SaveMappingsAsync(IReadOnlyList<SepidzMapUpdate> updates, string by, CancellationToken ct = default);
        /// <summary>شعب جدید سپیدز را با پیشنهاد خودکار به جدول نگاشت اضافه می‌کند (نگاشت‌های موجود دست نمی‌خورند)</summary>
        Task EnsureMappingsAsync(IEnumerable<SepidzBranch> branches, string by, CancellationToken ct = default);
        /// <summary>«تست اتصال»: فهرست شعب، و اگر شعبه‌ی ورود هست ورود و خروج</summary>
        Task<SepidzTestResult> TestAsync(SepidzConnection connection, string by, CancellationToken ct = default);
    }

    public class SepidzSalesService : ISepidzSalesService
    {
        public const int MaxRangeDays = 93;
        public const string NotConfiguredMessage = "اتصال سپیدز تنظیم نشده است.";

        private readonly AppDbContext _db;
        private readonly ISepidzSettingsService _settings;
        private readonly ISepidzClientFactory _factory;
        private readonly Func<DateOnly> _today;

        public SepidzSalesService(AppDbContext db, ISepidzSettingsService settings, ISepidzClientFactory factory, Func<DateOnly>? today = null)
        {
            _db = db;
            _settings = settings;
            _factory = factory;
            _today = today ?? TehranTime.Today;
        }

        public static string? ValidateRange(DateOnly from, DateOnly to, DateOnly today)
        {
            if (from > to) return "«از تاریخ» بعد از «تا تاریخ» است.";
            if (to > today) return "فروش روزهای آینده قابل دریافت نیست.";
            if (to.DayNumber - from.DayNumber + 1 > MaxRangeDays) return "حداکثر " + MaxRangeDays + " روز در هر دریافت.";
            return null;
        }

        public async Task<SepidzFetchResult> FetchRangeAsync(DateOnly from, DateOnly to, string by, IProgress<SepidzFetchProgress>? progress, CancellationToken ct)
        {
            var err = ValidateRange(from, to, _today());
            if (err != null) throw new SepidzException(err);
            var conn = _settings.GetConnection(await _settings.GetAsync(ct)) ?? throw new SepidzException(NotConfiguredMessage);

            var result = new SepidzFetchResult { From = from, To = to };
            var total = to.DayNumber - from.DayNumber + 1;
            await using var client = _factory.Create(conn);
            try
            {
                await client.LoginAsync(ct);
                for (var d = from; d <= to; d = d.AddDays(1))
                {
                    progress?.Report(new SepidzFetchProgress { Done = result.Days, Total = total, Current = d, Rows = result.Rows });
                    var rows = await client.GetBranchSalesAsync(d, ct);
                    result.Rows += await UpsertDayAsync(d, rows, by, ct);
                    result.Days++;
                }
                progress?.Report(new SepidzFetchProgress { Done = result.Days, Total = total, Rows = result.Rows });
            }
            finally
            {
                await client.LogoutAsync(CancellationToken.None);
            }

            result.Unmapped = await _db.SepidzDailySales.AsNoTracking()
                .Where(s => s.SaleDate >= from && s.SaleDate <= to && s.BranchId == null && s.PayableTotal != 0)
                .Join(_db.SepidzBranchMaps.Where(m => !m.Ignored), s => s.SepidzBranchId, m => m.SepidzBranchId, (s, m) => m.SepidzTitle)
                .Distinct().ToListAsync(ct);
            return result;
        }

        public async Task<int> UpsertDayAsync(DateOnly day, IReadOnlyList<SepidzBranchSale> rows, string by, CancellationToken ct = default)
        {
            await EnsureMappingsAsync(rows.Select(r => new SepidzBranch { Id = r.BranchId, Title = r.BranchTitle }), by, ct);
            var maps = await _db.SepidzBranchMaps.AsNoTracking().ToDictionaryAsync(m => m.SepidzBranchId, ct);
            var existing = await _db.SepidzDailySales.Where(s => s.SaleDate == day).ToListAsync(ct);
            var now = DateTime.UtcNow;
            var seen = new HashSet<int>();
            foreach (var r in rows)
            {
                if (!seen.Add(r.BranchId)) continue;
                maps.TryGetValue(r.BranchId, out var map);
                var row = existing.FirstOrDefault(x => x.SepidzBranchId == r.BranchId);
                if (row == null)
                {
                    row = new SepidzDailySale { SaleDate = day, SepidzBranchId = r.BranchId };
                    _db.SepidzDailySales.Add(row);
                }
                row.SepidzBranchTitle = Trim(r.BranchTitle, 200);
                row.BranchId = map == null || map.Ignored ? null : map.BranchId;
                row.PayableTotal = r.PayableTotal;
                row.TotalTax = r.TotalTax;
                row.TotalShippingCost = r.TotalShippingCost;
                row.TotalDiscount = r.TotalDiscount;
                row.TotalDebit = r.TotalDebit;
                row.InvoiceCount = r.InvoiceCount;
                row.FetchedAt = now;
                row.FetchedBy = Trim(by, 100);
            }
            // شعبه‌ای که در دریافت جدید همان روز نیست (مثلاً فاکتورهایش باطل شد) حذف می‌شود تا روز دقیقاً همان سپیدز باشد
            foreach (var stale in existing.Where(x => !seen.Contains(x.SepidzBranchId))) _db.SepidzDailySales.Remove(stale);
            await _db.SaveChangesAsync(ct);
            return seen.Count;
        }

        private static string Trim(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }

        public async Task EnsureMappingsAsync(IEnumerable<SepidzBranch> branches, string by, CancellationToken ct = default)
        {
            var list = branches.Where(b => b.Id > 0).GroupBy(b => b.Id).Select(g => g.First()).ToList();
            if (list.Count == 0) return;
            var ids = list.Select(b => b.Id).ToList();
            var maps = await _db.SepidzBranchMaps.Where(m => ids.Contains(m.SepidzBranchId)).ToDictionaryAsync(m => m.SepidzBranchId, ct);
            List<Branch>? appBranches = null;
            var now = DateTime.UtcNow;
            foreach (var b in list)
            {
                if (maps.TryGetValue(b.Id, out var m))
                {
                    // عنوان سپیدز به‌روز شود؛ نگاشت دست نمی‌خورد
                    if (!string.IsNullOrWhiteSpace(b.Title) && m.SepidzTitle != Trim(b.Title, 200)) m.SepidzTitle = Trim(b.Title, 200);
                    continue;
                }
                appBranches ??= await _db.Branches.AsNoTracking().ToListAsync(ct);
                var (branchId, source) = SepidzBranchMatcher.Suggest(b.Title, appBranches);
                _db.SepidzBranchMaps.Add(new SepidzBranchMap
                {
                    SepidzBranchId = b.Id, SepidzTitle = Trim(b.Title, 200), BranchId = branchId, Source = source,
                    UpdatedAt = now, UpdatedBy = Trim(by, 100)
                });
            }
            await _db.SaveChangesAsync(ct);
        }

        public async Task<List<SepidzMapRow>> GetMappingsAsync(CancellationToken ct = default)
        {
            var maps = await _db.SepidzBranchMaps.AsNoTracking().OrderBy(m => m.SepidzBranchId).ToListAsync(ct);
            var branches = await _db.Branches.AsNoTracking().ToListAsync(ct);
            return maps.Select(m => new SepidzMapRow
            {
                SepidzBranchId = m.SepidzBranchId,
                SepidzTitle = m.SepidzTitle,
                BranchId = m.BranchId,
                Ignored = m.Ignored,
                Source = m.Source,
                SourceLabel = m.Ignored ? "نادیده" : SepidzMapSources.Label(m.Source),
                SuggestedBranchId = SepidzBranchMatcher.Suggest(m.SepidzTitle, branches).BranchId
            }).ToList();
        }

        public async Task<string?> SaveMappingsAsync(IReadOnlyList<SepidzMapUpdate> updates, string by, CancellationToken ct = default)
        {
            if (updates == null || updates.Count == 0) return "نگاشتی فرستاده نشد.";
            var branchIds = (await _db.Branches.AsNoTracking().Select(b => b.Id).ToListAsync(ct)).ToHashSet();
            var maps = await _db.SepidzBranchMaps.ToDictionaryAsync(m => m.SepidzBranchId, ct);
            foreach (var u in updates)
            {
                if (!maps.ContainsKey(u.SepidzBranchId)) return "شعبه‌ی سپیدز #" + u.SepidzBranchId + " در جدول نگاشت نیست؛ ابتدا «تست اتصال» یا «دریافت فروش» را بزنید.";
                if (u.BranchId != null && !branchIds.Contains(u.BranchId.Value)) return "شعبه‌ی انتخاب‌شده برای «" + maps[u.SepidzBranchId].SepidzTitle + "» معتبر نیست.";
            }
            var now = DateTime.UtcNow;
            foreach (var u in updates)
            {
                var m = maps[u.SepidzBranchId];
                var branchId = u.Ignored ? null : u.BranchId;
                if (m.Ignored == u.Ignored && m.BranchId == branchId) continue;
                m.Ignored = u.Ignored;
                m.BranchId = branchId;
                m.Source = SepidzMapSources.Manual;
                m.UpdatedAt = now;
                m.UpdatedBy = Trim(by, 100);
            }
            await _db.SaveChangesAsync(ct);
            // فروش‌های ذخیره‌شده‌ی قبلی هم با نگاشت جدید هم‌سو شوند
            foreach (var u in updates)
            {
                var target = u.Ignored ? null : u.BranchId;
                await _db.SepidzDailySales.Where(s => s.SepidzBranchId == u.SepidzBranchId && s.BranchId != target)
                    .ExecuteUpdateAsync(x => x.SetProperty(s => s.BranchId, target), ct);
            }
            return null;
        }

        public async Task<SepidzTestResult> TestAsync(SepidzConnection connection, string by, CancellationToken ct = default)
        {
            var result = new SepidzTestResult();
            await using var client = _factory.Create(connection);
            try
            {
                if (connection.LoginBranchId > 0)
                {
                    await client.LoginAsync(ct);
                    result.LoggedIn = true;
                }
                result.Branches = await client.GetBranchesAsync(ct);
            }
            finally
            {
                await client.LogoutAsync(CancellationToken.None);
            }
            await EnsureMappingsAsync(result.Branches, by, ct);
            result.Mappings = await GetMappingsAsync(ct);
            return result;
        }
    }
}
