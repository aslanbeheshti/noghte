using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>یک ردیف جدول «اتصال کالاهای سپیدز» برای UI.</summary>
    public class SepidzItemMapRow
    {
        public long ItemNumber { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        public string GoodsCode { get; set; } = string.Empty;
        public int? PfaId { get; set; }
        public string PfaCode { get; set; } = string.Empty;
        public string PfaTitle { get; set; } = string.Empty;
        public bool Confirmed { get; set; }
        public bool Ignored { get; set; }
        public string Source { get; set; } = string.Empty;
        public string SourceLabel { get; set; } = string.Empty;
        /// <summary>پیشنهاد فعلی (از آخرین اجرای HIFO ذخیره‌شده)</summary>
        public int? SuggestedPfaId { get; set; }
        public string SuggestedCode { get; set; } = string.Empty;
        public string SuggestedTitle { get; set; } = string.Empty;
        public string SuggestedSource { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
        public string UpdatedBy { get; set; } = string.Empty;
    }

    public class SepidzItemMapUpdate
    {
        public long ItemNumber { get; set; }
        /// <summary>PFA تأییدشده؛ null = بدون اتصال</summary>
        public int? PfaId { get; set; }
        public bool Ignored { get; set; }
    }

    /// <summary>کالای قابل اتصال (از آخرین اجرای HIFO ذخیره‌شده).</summary>
    public class HifoLinkCandidate
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal? HifoPrice { get; set; }
    }

    public interface ISepidzItemSalesService
    {
        /// <summary>
        /// دریافت «خلاصه فروش به تفکیک کالا» برای بازه (حداکثر ۹۳ روز) و همه‌ی شعب نگاشت‌شده‌ی سپیدز (نه «نادیده» و نه نگاشت‌نشده).
        /// هر روز اول از همه‌ی شعب خوانده و بعد یک‌جا upsert می‌شود؛ خطای سپیدز در یک روز = فقط آن روز ذخیره نمی‌شود و دریافت
        /// روزهای بعد ادامه می‌یابد (روزهای ناموفق در FailedDays و Warnings). اگر همه‌ی روزها ناموفق باشند SepidzException. فقط خواندن از سپیدز.
        /// </summary>
        Task<SepidzFetchResult> FetchRangeAsync(DateOnly from, DateOnly to, string by, IProgress<SepidzFetchProgress>? progress, CancellationToken ct);
        /// <summary>همان دریافت برای یک روز و فقط شعب سپیدز داده‌شده (که نگاشت‌شده و غیر «نادیده» باشند). فقط خواندن از سپیدز.</summary>
        Task<SepidzFetchResult> FetchBranchesDayAsync(DateOnly day, IReadOnlyCollection<int> sepidzBranchIds, string by, CancellationToken ct);
        /// <summary>upsert یک روز برای شعب داده‌شده (همان روز و شعبه = حقیقت؛ کالایی که دیگر برنگشت حذف می‌شود)</summary>
        Task<int> UpsertDayAsync(DateOnly day, IReadOnlyDictionary<int, List<SepidzItemSaleRow>> byBranch, string by, CancellationToken ct = default);
        /// <summary>فروش به تفکیک روش فروش یک روز: حذف و درج دوباره‌ی ردیف‌های همان روز و شعب داده‌شده (تراکنش)</summary>
        Task<int> UpsertChannelDayAsync(DateOnly day, IReadOnlyDictionary<int, SepidzChannelAggregation.Result> byBranch, string by, CancellationToken ct = default);
        Task<List<SepidzItemMapRow>> GetMapsAsync(CancellationToken ct = default);
        /// <returns>پیام خطا یا null</returns>
        Task<string?> SaveMapsAsync(IReadOnlyList<SepidzItemMapUpdate> updates, string by, CancellationToken ct = default);
        /// <summary>کالاهای آخرین اجرای HIFO ذخیره‌شده (برای انتخاب اتصال)</summary>
        Task<List<HifoLinkCandidate>> CandidatesAsync(CancellationToken ct = default);
        /// <summary>روزهای بازه که هیچ ردیف فروش کالایی برای شعب نگاشت‌شده ندارند (برای جبران شبانه)</summary>
        Task<List<DateOnly>> MissingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
        /// <summary>روزهای بازه که برای یک شعبه‌ی نگاشت‌شده فروش کالا دارند ولی فروش به تفکیک کانال ندارند (برای جبران شبانه‌ی بخش کانال)</summary>
        Task<List<DateOnly>> ChannelMissingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    }

    public class SepidzItemSalesService : ISepidzItemSalesService
    {
        public const string NonFinalMessage = "فقط محصول نهایی (غذا) قابل اتصال است؛ «{0}» محصول نهایی نیست.";
        public const string NoMappedBranchMessage = "هیچ شعبه‌ی سپیدزی به شعبه‌ی اپ نگاشت نشده است؛ ابتدا «نگاشت شعب سپیدز» را در تنظیمات کامل کنید.";

        private readonly AppDbContext _db;
        private readonly ISepidzSettingsService _settings;
        private readonly ISepidzClientFactory _factory;
        private readonly Func<DateOnly> _today;

        public SepidzItemSalesService(AppDbContext db, ISepidzSettingsService settings, ISepidzClientFactory factory, Func<DateOnly>? today = null)
        {
            _db = db;
            _settings = settings;
            _factory = factory;
            _today = today ?? TehranTime.Today;
        }

        public async Task<SepidzFetchResult> FetchRangeAsync(DateOnly from, DateOnly to, string by, IProgress<SepidzFetchProgress>? progress, CancellationToken ct)
        {
            var err = SepidzSalesService.ValidateRange(from, to, _today());
            if (err != null) throw new SepidzException(err);
            var conn = _settings.GetConnection(await _settings.GetAsync(ct)) ?? throw new SepidzException(SepidzSalesService.NotConfiguredMessage);
            // فقط شعب نگاشت‌شده (نگاشت‌نشده و «نادیده» مثل دفتر مرکزی، سهیل و حکیمیه رد می‌شوند)
            var branches = await _db.SepidzBranchMaps.AsNoTracking()
                .Where(m => !m.Ignored && m.BranchId != null)
                .OrderBy(m => m.SepidzBranchId).Select(m => m.SepidzBranchId).ToListAsync(ct);
            if (branches.Count == 0) throw new SepidzException(NoMappedBranchMessage);
            return await FetchCoreAsync(conn, from, to, branches, by, progress, ct);
        }

        /// <summary>
        /// «انحراف مصرف روزانه» (۲۰۲۶-۱۱-۲۲): همان دریافت (فروش کالا + فروش به تفکیک کانال) فقط برای یک روز و شعب سپیدز داده‌شده
        /// (شعب نگاشت‌شده‌ی یک شعبه‌ی اپ). شعبه‌ی نگاشت‌نشده یا «نادیده» کنار گذاشته می‌شود. فقط خواندن از سپیدز.
        /// </summary>
        public async Task<SepidzFetchResult> FetchBranchesDayAsync(DateOnly day, IReadOnlyCollection<int> sepidzBranchIds, string by, CancellationToken ct)
        {
            var err = SepidzSalesService.ValidateRange(day, day, _today());
            if (err != null) throw new SepidzException(err);
            var conn = _settings.GetConnection(await _settings.GetAsync(ct)) ?? throw new SepidzException(SepidzSalesService.NotConfiguredMessage);
            var wanted = (sepidzBranchIds ?? Array.Empty<int>()).Distinct().ToList();
            var branches = await _db.SepidzBranchMaps.AsNoTracking()
                .Where(m => !m.Ignored && m.BranchId != null && wanted.Contains(m.SepidzBranchId))
                .OrderBy(m => m.SepidzBranchId).Select(m => m.SepidzBranchId).ToListAsync(ct);
            if (branches.Count == 0) throw new SepidzException(NoMappedBranchMessage);
            return await FetchCoreAsync(conn, day, day, branches, by, null, ct);
        }

        private async Task<SepidzFetchResult> FetchCoreAsync(SepidzConnection conn, DateOnly from, DateOnly to, List<int> branches, string by,
            IProgress<SepidzFetchProgress>? progress, CancellationToken ct)
        {
            var result = new SepidzFetchResult { From = from, To = to };
            var total = to.DayNumber - from.DayNumber + 1;
            var processed = 0;
            string? firstError = null;
            int invalidRows = 0;
            decimal invalidGross = 0;
            var channelFailedDays = new List<DateOnly>();
            string? channelError = null;
            int orphanLines = 0;
            decimal orphanNet = 0;
            int invalidLines = 0, codeConflicts = 0;
            decimal invalidLinesNet = 0;
            var parityIssues = new List<string>();
            await using var client = _factory.Create(conn);
            try
            {
                await client.LoginAsync(ct);
                for (var d = from; d <= to; d = d.AddDays(1), processed++)
                {
                    progress?.Report(new SepidzFetchProgress { Done = processed, Total = total, Current = d, Rows = result.Rows });
                    var day = new Dictionary<int, List<SepidzItemSaleRow>>();
                    try
                    {
                        foreach (var b in branches) day[b] = await client.GetItemSalesAsync(d, b, ct);
                    }
                    catch (SepidzException ex)
                    {
                        // فقط همین روز ذخیره نمی‌شود؛ روزهای بعد ادامه
                        result.FailedDays.Add(d);
                        firstError ??= ex.Message;
                        continue;
                    }
                    var bad = day.Values.SelectMany(x => x).Where(r => r.Number <= 0).ToList();
                    invalidRows += bad.Count;
                    invalidGross += bad.Sum(r => r.GrossTotal);
                    result.Rows += await UpsertDayAsync(d, day, by, ct);
                    result.Days++;

                    // فروش به تفکیک کانال (همان ورود، همان روز و شعب). خطا فقط هشدار است؛ فروش کالای همین روز ذخیره شده می‌ماند.
                    var channel = new Dictionary<int, SepidzChannelAggregation.Result>();
                    try
                    {
                        foreach (var b in branches)
                        {
                            var invoices = await client.GetInvoiceSalesAsync(d, b, ct);
                            var lines = await client.GetInvoiceItemSalesAsync(d, b, ct);
                            var info = day[b].Where(r => r.Number > 0).GroupBy(r => r.Number).ToDictionary(g => g.Key, g => g.First());
                            channel[b] = SepidzChannelAggregation.Aggregate(invoices, lines, info);
                        }
                    }
                    catch (Exception ex) when (ex is SepidzException or HttpRequestException ||
                                               (ex is TaskCanceledException && !ct.IsCancellationRequested))
                    {
                        channelFailedDays.Add(d);
                        channelError ??= ex is SepidzException ? ex.Message : "ارتباط با سرور سپیدز برقرار نشد.";
                        continue;
                    }
                    try
                    {
                        await UpsertChannelDayAsync(d, channel, by, ct);
                    }
                    catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException ||
                                               (ex is OperationCanceledException && !ct.IsCancellationRequested) ||
                                               ex is System.Data.Common.DbException)
                    {
                        // خطای دیتابیس (مثلاً هم‌زمانی دو دریافت یا timeout): فقط کانال همین روز؛ فروش کالا ذخیره شده می‌ماند
                        _db.ChangeTracker.Clear();
                        channelFailedDays.Add(d);
                        channelError ??= "ذخیره‌ی فروش کانال در دیتابیس ناموفق بود.";
                        continue;
                    }
                    foreach (var (b, agg) in channel)
                    {
                        orphanLines += agg.OrphanLines;
                        orphanNet += agg.OrphanNet;
                        invalidLines += agg.InvalidLines;
                        invalidLinesNet += agg.InvalidNet;
                        codeConflicts += agg.CodeConflicts;
                        var diff = SepidzChannelAggregation.Parity(day[b], agg.Rows);
                        if (diff != null) parityIssues.Add(TehranTime.ToJalali(d) + " شعبه‌ی سپیدز #" + b + ": " + diff);
                    }
                }
                progress?.Report(new SepidzFetchProgress { Done = processed, Total = total, Rows = result.Rows });
            }
            finally
            {
                await client.LogoutAsync(CancellationToken.None);
            }

            if (result.FailedDays.Count > 0)
            {
                var days = string.Join("، ", result.FailedDays.Select(TehranTime.ToJalali));
                if (result.FailedDays.Count == total)
                    throw new SepidzException("دریافت فروش کالا برای هیچ روزی انجام نشد (" + days + "): " + firstError);
                result.Warnings.Add("فروش کالای " + result.FailedDays.Count + " روز دریافت نشد (" + days + "): " + firstError + " این روزها را دوباره دریافت کنید.");
            }
            if (invalidRows > 0)
                result.Warnings.Add(invalidRows + " ردیف فروش کالا بدون کد کالای معتبر (Number) از سپیدز آمد و ذخیره نشد؛ جمع ناخالص آن‌ها " +
                                    invalidGross.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) + " ریال.");
            if (channelFailedDays.Count > 0)
                result.Warnings.Add("فروش به تفکیک کانال " + channelFailedDays.Count + " روز دریافت نشد (" +
                                    string.Join("، ", channelFailedDays.Select(TehranTime.ToJalali)) + "): " + channelError +
                                    " فروش کالای این روزها ذخیره شد؛ برای کانال‌ها دوباره دریافت کنید.");
            if (orphanLines > 0)
                result.Warnings.Add(orphanLines + " ردیف کالای فاکتور بدون فاکتور متناظر در همان روز و شعبه بود و زیر «" + SepidzItemChannelSale.UnknownMethod +
                                    "» ذخیره شد؛ فروش خالص آن‌ها " + orphanNet.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) + " ریال.");
            if (invalidLines > 0)
                result.Warnings.Add(invalidLines + " ردیف کالای فاکتور («مرور فروش») بدون کد کالای معتبر (ItemNumber) آمد و در فروش به تفکیک کانال ذخیره نشد؛ فروش خالص آن‌ها " +
                                    invalidLinesNet.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture) + " ریال.");
            if (codeConflicts > 0)
                result.Warnings.Add(codeConflicts + " کد فاکتور در یک روز و شعبه با روش‌های فروش متفاوت تکرار شد؛ ردیف‌های آن‌ها زیر روش فروش اولین فاکتور ذخیره شدند.");
            if (parityIssues.Count > 0)
                result.Warnings.Add("جمع فروش به تفکیک کانال با «خلاصه فروش به تفکیک کالا» در " + parityIssues.Count + " شعبه‌-روز برابر نیست: " +
                                    string.Join("؛ ", parityIssues.Take(5)) + (parityIssues.Count > 5 ? "؛ …" : "") + ".");

            // کالاهای فروخته‌شده‌ی بازه بدون اتصال تأییدشده (نه «نادیده»)
            var sold = await _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate >= from && s.SaleDate <= to)
                .Select(s => s.ItemNumber).Distinct().ToListAsync(ct);
            result.Unmapped = await _db.SepidzItemMaps.AsNoTracking()
                .Where(m => sold.Contains(m.ItemNumber) && !m.Ignored && !m.Confirmed)
                .OrderBy(m => m.ItemTitle).Select(m => m.ItemTitle).ToListAsync(ct);
            return result;
        }

        public async Task<int> UpsertDayAsync(DateOnly day, IReadOnlyDictionary<int, List<SepidzItemSaleRow>> byBranch, string by, CancellationToken ct = default)
        {
            var all = byBranch.Values.SelectMany(x => x).ToList();
            await EnsureMapsAsync(all, by, ct);

            var branchIds = byBranch.Keys.ToList();
            var existing = await _db.SepidzItemSales.Where(s => s.SaleDate == day && branchIds.Contains(s.SepidzBranchId)).ToListAsync(ct);
            var index = existing.ToDictionary(x => (x.SepidzBranchId, x.ItemNumber));
            var now = DateTime.UtcNow;
            var seen = new HashSet<(int, long)>();
            foreach (var (branch, rows) in byBranch)
            {
                // ردیف‌های تکراری یک کالا (نوع قیمت متفاوت) جمع می‌شوند
                foreach (var g in rows.Where(r => r.Number > 0).GroupBy(r => r.Number))
                {
                    var key = (branch, g.Key);
                    seen.Add(key);
                    if (!index.TryGetValue(key, out var row))
                    {
                        row = new SepidzItemSale { SaleDate = day, SepidzBranchId = branch, ItemNumber = g.Key };
                        _db.SepidzItemSales.Add(row);
                        index[key] = row;
                    }
                    var first = g.First();
                    row.ItemTitle = Trim(first.ItemTitle, 200);
                    row.GoodsCode = Trim(first.GoodsCode, 50);
                    row.Quantity = g.Sum(r => r.Quantity);
                    row.GrossTotal = g.Sum(r => r.GrossTotal);
                    row.TotalDiscount = g.Sum(r => r.TotalDiscount);
                    row.TotalTax = g.Sum(r => r.TotalTax);
                    row.TotalService = g.Sum(r => r.TotalService);
                    row.NetSales = SepidzItemSale.Net(row.GrossTotal, row.TotalDiscount);
                    row.FetchedAt = now;
                    row.FetchedBy = Trim(by, 100);
                }
            }
            // کالایی که در دریافت جدید همان روز و شعبه نیست (مثلاً فاکتورش باطل شد) حذف می‌شود
            foreach (var stale in existing.Where(x => !seen.Contains((x.SepidzBranchId, x.ItemNumber)))) _db.SepidzItemSales.Remove(stale);
            await _db.SaveChangesAsync(ct);
            return seen.Count;
        }

        /// <summary>
        /// فروش کانال یک روز برای شعب داده‌شده: ردیف‌های قبلی همان روز و شعبه حذف و ردیف‌های جدید درج می‌شوند (در یک تراکنش).
        /// </summary>
        public async Task<int> UpsertChannelDayAsync(DateOnly day, IReadOnlyDictionary<int, SepidzChannelAggregation.Result> byBranch, string by, CancellationToken ct = default)
        {
            var branchIds = byBranch.Keys.ToList();
            var now = DateTime.UtcNow;
            var who = Trim(by, 100);
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var old = await _db.SepidzItemChannelSales.Where(s => s.SaleDate == day && branchIds.Contains(s.SepidzBranchId)).ToListAsync(ct);
            _db.SepidzItemChannelSales.RemoveRange(old);
            await _db.SaveChangesAsync(ct);
            var count = 0;
            foreach (var (branch, agg) in byBranch)
                foreach (var r in agg.Rows)
                {
                    _db.SepidzItemChannelSales.Add(new SepidzItemChannelSale
                    {
                        SaleDate = day, SepidzBranchId = branch, ItemNumber = r.ItemNumber, GoodsCode = r.GoodsCode, ItemTitle = r.ItemTitle,
                        SaleMethodTitle = r.SaleMethodTitle, Quantity = r.Quantity, GrossTotal = r.GrossTotal, TotalDiscount = r.TotalDiscount,
                        TotalTax = r.TotalTax, TotalService = r.TotalService, NetSales = r.NetSales, FetchedAt = now, FetchedBy = who
                    });
                    count++;
                }
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return count;
        }

        /// <summary>کالاهای جدید سپیدز با پیشنهاد اتصال به جدول اتصال اضافه می‌شوند؛ اتصال‌های موجود دست نمی‌خورند (فقط عنوان به‌روز می‌شود).</summary>
        private async Task EnsureMapsAsync(IReadOnlyList<SepidzItemSaleRow> rows, string by, CancellationToken ct)
        {
            var items = rows.Where(r => r.Number > 0).GroupBy(r => r.Number).Select(g => g.First()).ToList();
            if (items.Count == 0) return;
            var numbers = items.Select(i => i.Number).ToList();
            var maps = await _db.SepidzItemMaps.Where(m => numbers.Contains(m.ItemNumber)).ToDictionaryAsync(m => m.ItemNumber, ct);
            List<HifoLinkCandidate>? candidates = null;
            var now = DateTime.UtcNow;
            foreach (var i in items)
            {
                if (maps.TryGetValue(i.Number, out var m))
                {
                    if (!string.IsNullOrWhiteSpace(i.ItemTitle) && m.ItemTitle != Trim(i.ItemTitle, 200)) m.ItemTitle = Trim(i.ItemTitle, 200);
                    if (!string.IsNullOrWhiteSpace(i.GoodsCode) && m.GoodsCode != Trim(i.GoodsCode, 50)) m.GoodsCode = Trim(i.GoodsCode, 50);
                    continue;
                }
                candidates ??= await CandidatesAsync(ct);
                var (pfa, source) = SepidzItemMatcher.Suggest(i.Number, i.GoodsCode, i.ItemTitle, candidates);
                _db.SepidzItemMaps.Add(new SepidzItemMap
                {
                    ItemNumber = i.Number, ItemTitle = Trim(i.ItemTitle, 200), GoodsCode = Trim(i.GoodsCode, 50),
                    PfaId = pfa?.PfaId, PfaCode = Trim(pfa?.Code, 100), PfaTitle = Trim(pfa?.Title, 300),
                    Confirmed = false, Source = source, UpdatedAt = now, UpdatedBy = Trim(by, 100)
                });
            }
            await _db.SaveChangesAsync(ct);
        }

        public async Task<List<DateOnly>> MissingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        {
            var mapped = await _db.SepidzBranchMaps.AsNoTracking().Where(m => !m.Ignored && m.BranchId != null).Select(m => m.SepidzBranchId).ToListAsync(ct);
            // به تفکیک شعبه (۲۰۲۶-۱۱-۲۲): روزی «ناقص» است اگر هر شعبه‌ی نگاشت‌شده‌ی غیر «نادیده» ردیف فروش کالا نداشته باشد
            // (دریافت تک‌شعبه‌ی صفحه‌ی «انحراف مصرف روزانه» دیگر جبران شبانه‌ی شعب دیگر را نمی‌بندد؛ دریافت شبانه همه‌ی شعب آن روز را می‌گیرد)
            var have = (await _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate >= from && s.SaleDate <= to && mapped.Contains(s.SepidzBranchId))
                .Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct))
                .Select(x => (x.SaleDate, x.SepidzBranchId)).ToHashSet();
            var list = new List<DateOnly>();
            for (var d = from; d <= to; d = d.AddDays(1))
                if (mapped.Count == 0 || mapped.Any(b => !have.Contains((d, b)))) list.Add(d);
            return list;
        }

        public async Task<List<DateOnly>> ChannelMissingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        {
            var mapped = await _db.SepidzBranchMaps.AsNoTracking().Where(m => !m.Ignored && m.BranchId != null).Select(m => m.SepidzBranchId).ToListAsync(ct);
            var items = await _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate >= from && s.SaleDate <= to && mapped.Contains(s.SepidzBranchId))
                .Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct);
            var have = (await _db.SepidzItemChannelSales.AsNoTracking()
                    .Where(s => s.SaleDate >= from && s.SaleDate <= to)
                    .Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct))
                .Select(x => (x.SaleDate, x.SepidzBranchId)).ToHashSet();
            return items.Where(x => !have.Contains((x.SaleDate, x.SepidzBranchId))).Select(x => x.SaleDate).Distinct().OrderBy(d => d).ToList();
        }

        /// <summary>فقط محصولات نهایی (غذا) آخرین اجرای HIFO ذخیره‌شده</summary>
        public async Task<List<HifoLinkCandidate>> CandidatesAsync(CancellationToken ct = default)
        {
            var runId = await _db.HifoRuns.AsNoTracking().OrderByDescending(r => r.RunDate).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
            if (runId == null) return new List<HifoLinkCandidate>();
            return await _db.HifoRunItems.AsNoTracking().Where(i => i.HifoRunId == runId && i.Kind == ProductKinds.Final)
                .OrderBy(i => i.Code)
                .Select(i => new HifoLinkCandidate { PfaId = i.PfaId, Code = i.Code, Title = i.Title, Kind = i.Kind, Unit = i.Unit, HifoPrice = i.HifoPrice })
                .ToListAsync(ct);
        }

        public async Task<List<SepidzItemMapRow>> GetMapsAsync(CancellationToken ct = default)
        {
            var maps = await _db.SepidzItemMaps.AsNoTracking().OrderBy(m => m.ItemTitle).ThenBy(m => m.ItemNumber).ToListAsync(ct);
            var candidates = await CandidatesAsync(ct);
            return maps.Select(m =>
            {
                var (s, src) = SepidzItemMatcher.Suggest(m.ItemNumber, m.GoodsCode, m.ItemTitle, candidates);
                return new SepidzItemMapRow
                {
                    ItemNumber = m.ItemNumber, ItemTitle = m.ItemTitle, GoodsCode = m.GoodsCode,
                    PfaId = m.PfaId, PfaCode = m.PfaCode, PfaTitle = m.PfaTitle,
                    Confirmed = m.Confirmed, Ignored = m.Ignored, Source = m.Source,
                    SourceLabel = m.Ignored ? "نادیده" : SepidzItemMapSources.Label(m.Source),
                    SuggestedPfaId = s?.PfaId, SuggestedCode = s?.Code ?? "", SuggestedTitle = s?.Title ?? "", SuggestedSource = src,
                    UpdatedAt = m.UpdatedAt, UpdatedBy = m.UpdatedBy
                };
            }).ToList();
        }

        public async Task<string?> SaveMapsAsync(IReadOnlyList<SepidzItemMapUpdate> updates, string by, CancellationToken ct = default)
        {
            if (updates == null || updates.Count == 0) return "اتصالی فرستاده نشد.";
            if (updates.Count > 5000) return "تعداد اتصال‌ها بیش از حد است.";
            var numbers = updates.Select(u => u.ItemNumber).Distinct().ToList();
            var maps = await _db.SepidzItemMaps.Where(m => numbers.Contains(m.ItemNumber)).ToDictionaryAsync(m => m.ItemNumber, ct);
            var pfaIds = updates.Where(u => u.PfaId != null && !u.Ignored).Select(u => u.PfaId!.Value).Distinct().ToList();
            // PFA باید در یکی از اجراهای HIFO ذخیره‌شده باشد (کد و نام از آخرین اجرایی که آن را دارد)
            var known = (await _db.HifoRunItems.AsNoTracking()
                    .Where(i => pfaIds.Contains(i.PfaId))
                    .Join(_db.HifoRuns.AsNoTracking(), i => i.HifoRunId, r => r.Id, (i, r) => new { i.PfaId, i.Code, i.Title, i.Kind, r.RunDate })
                    .ToListAsync(ct))
                .GroupBy(x => x.PfaId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.RunDate).First());
            foreach (var u in updates)
            {
                if (!maps.ContainsKey(u.ItemNumber)) return "کالای سپیدز #" + u.ItemNumber + " در جدول اتصال نیست؛ ابتدا فروش کالا را از سپیدز دریافت کنید.";
                if (u.PfaId != null && !u.Ignored && !known.ContainsKey(u.PfaId.Value))
                    return "کالای انتخاب‌شده برای «" + maps[u.ItemNumber].ItemTitle + "» در هیچ اجرای HIFO ذخیره‌شده‌ای نیست.";
                if (u.PfaId != null && !u.Ignored && known[u.PfaId.Value].Kind != ProductKinds.Final)
                    return string.Format(NonFinalMessage, known[u.PfaId.Value].Title);
            }
            var now = DateTime.UtcNow;
            foreach (var u in updates)
            {
                var m = maps[u.ItemNumber];
                var pfa = u.Ignored ? null : u.PfaId;
                var confirmed = pfa != null;
                if (m.Ignored == u.Ignored && m.PfaId == pfa && m.Confirmed == confirmed) continue;
                // تأیید همان پیشنهاد، منبع پیشنهاد (هم‌کد/هم‌نام) را نگه می‌دارد؛ هر تغییر دیگر «دستی» است
                var keepSource = confirmed && m.PfaId == pfa && !m.Ignored && !u.Ignored &&
                                 (m.Source == SepidzItemMapSources.Code || m.Source == SepidzItemMapSources.Name);
                m.Ignored = u.Ignored;
                m.PfaId = pfa;
                m.Confirmed = confirmed;
                if (pfa != null) { m.PfaCode = Trim(known[pfa.Value].Code, 100); m.PfaTitle = Trim(known[pfa.Value].Title, 300); }
                else { m.PfaCode = ""; m.PfaTitle = ""; }
                if (!keepSource) m.Source = SepidzItemMapSources.Manual;
                m.UpdatedAt = now;
                m.UpdatedBy = Trim(by, 100);
            }
            await _db.SaveChangesAsync(ct);
            return null;
        }

        private static string Trim(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }
    }

    /// <summary>
    /// پیشنهاد اتصال کالای سپیدز → PFA از میان محصولات نهایی آخرین اجرای HIFO:
    /// ۱) کد کالای انبار سپیدز (GoodsCode) = کد ERP، ۲) کد سپیدز (Number) = کد ERP، ۳) نام نرمال‌شده‌ی یکتا
    /// (همان نرمال‌سازی SepidzBranchMatcher.Normalize: ي/ك، نیم‌فاصله و فاصله، ارقام فارسی).
    /// </summary>
    public static class SepidzItemMatcher
    {
        public static (HifoLinkCandidate? Pfa, string Source) Suggest(long number, string? goodsCode, string? title, IReadOnlyList<HifoLinkCandidate> candidates)
        {
            var finals = candidates.Where(c => c.Kind == ProductKinds.Final).ToList();
            if (finals.Count == 0) return (null, SepidzItemMapSources.None);
            var gc = (goodsCode ?? "").Trim();
            if (gc.Length > 0)
            {
                var byGoods = finals.Where(c => c.Code.Trim() == gc).ToList();
                if (byGoods.Count == 1) return (byGoods[0], SepidzItemMapSources.Code);
            }
            var num = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var byNumber = finals.Where(c => c.Code.Trim() == num).ToList();
            if (byNumber.Count == 1) return (byNumber[0], SepidzItemMapSources.Code);
            var n = SepidzBranchMatcher.Normalize(title);
            if (n.Length > 0)
            {
                var byName = finals.Where(c => SepidzBranchMatcher.Normalize(c.Title) == n).ToList();
                if (byName.Count == 1) return (byName[0], SepidzItemMapSources.Name);
            }
            return (null, SepidzItemMapSources.None);
        }
    }
}
