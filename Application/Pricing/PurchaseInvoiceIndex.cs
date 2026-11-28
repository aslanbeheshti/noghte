using System.Globalization;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>یک سطر قیمت خرید (تجمیع سطرهای یک PFA در یک فاکتور)، فی به ازای واحد سطر.</summary>
    public sealed class PurchasePriceLine
    {
        public int InvoiceId { get; init; }
        public DateOnly Date { get; init; }
        public int PfaId { get; init; }
        public int UnitId { get; init; }
        public decimal Fee { get; init; }
        /// <summary>
        /// مقدار تجمیع‌شده‌ی همین سطر به واحد سطر (UnitId): جمع مقدارها وقتی همه یک واحدند، وگرنه مقدار سطر انتخاب‌شده.
        /// فقط برای «میانگین ۳ خرید آخر» ماژول HIFO؛ مسیرهای قبلی از آن استفاده نمی‌کنند.
        /// </summary>
        public decimal Qty { get; init; }
    }

    /// <summary>یک فاکتور خرید کش‌شده، ورودی ساخت PurchaseInvoiceIndex.</summary>
    public sealed class CachedPurchaseInvoice
    {
        public int Id { get; init; }
        public DateOnly? Date { get; init; }
        public int Status { get; init; }
        public IReadOnlyList<string> ReferenceNos { get; init; } = Array.Empty<string>();
        public IReadOnlyList<(int PfaId, decimal Qty, int UnitId, decimal Fee)> Lines { get; init; } = Array.Empty<(int, decimal, int, decimal)>();
    }

    /// <summary>
    /// نمایه‌ی فاکتورهای خرید تأییدشده (status == 2) برای روش‌های «داخل اپ»:
    /// آخرین فی هر PFA تا یک تاریخ (بر اساس تاریخ فاکتور، تساوی با شناسه‌ی بزرگ‌تر)، اولین خرید از یک تاریخ به بعد،
    /// و نگاشت (referenceNo رسید، PFA) → فی سطر فاکتور متصل. خالص و بدون ERP/دیتابیس.
    /// </summary>
    public sealed class PurchaseInvoiceIndex
    {
        public const int ApprovedStatus = 2;

        public static readonly PurchaseInvoiceIndex Empty = new(Array.Empty<CachedPurchaseInvoice>());

        // به ازای هر PFA، مرتب بر اساس (تاریخ، شناسه‌ی فاکتور)
        private readonly Dictionary<int, List<PurchasePriceLine>> _byPfa = new();
        private readonly Dictionary<(string RefNo, int PfaId), PurchasePriceLine> _byReference = new();

        public int ApprovedInvoiceCount { get; }

        public PurchaseInvoiceIndex(IEnumerable<CachedPurchaseInvoice> invoices)
        {
            foreach (var inv in invoices)
            {
                if (inv.Status != ApprovedStatus || inv.Date is not DateOnly date) continue;
                ApprovedInvoiceCount++;

                foreach (var g in inv.Lines.Where(l => l.PfaId > 0).GroupBy(l => l.PfaId))
                {
                    var line = Aggregate(inv.Id, date, g.Key, g.ToList());
                    if (line == null) continue;
                    if (!_byPfa.TryGetValue(g.Key, out var list)) _byPfa[g.Key] = list = new List<PurchasePriceLine>();
                    list.Add(line);

                    foreach (var refNo in inv.ReferenceNos)
                    {
                        var key = (NormalizeRef(refNo), g.Key);
                        if (key.Item1.Length == 0) continue;
                        // یک رسید با دو فاکتور تأییدشده: جدیدترین (تاریخ، بعد شناسه) مبناست
                        if (!_byReference.TryGetValue(key, out var existing) || Later(line, existing)) _byReference[key] = line;
                    }
                }
            }

            foreach (var list in _byPfa.Values) list.Sort((a, b) => a.Date != b.Date ? a.Date.CompareTo(b.Date) : a.InvoiceId.CompareTo(b.InvoiceId));
        }

        private static bool Later(PurchasePriceLine a, PurchasePriceLine b)
            => a.Date != b.Date ? a.Date > b.Date : a.InvoiceId > b.InvoiceId;

        /// <summary>
        /// چند سطر یک PFA در یک فاکتور: اگر همه یک واحد دارند، میانگین وزنی فی با مقدار؛ وگرنه سطر با بیشترین مقدار.
        /// فی صفر حاصل از تخفیف کامل هم معتبر است.
        /// </summary>
        private static PurchasePriceLine? Aggregate(int invoiceId, DateOnly date, int pfaId, List<(int PfaId, decimal Qty, int UnitId, decimal Fee)> lines)
        {
            var valid = lines.Where(l => l.Fee >= 0).ToList();
            if (valid.Count == 0) return null;

            if (valid.Select(l => l.UnitId).Distinct().Count() == 1)
            {
                var qty = valid.Sum(l => l.Qty > 0 ? l.Qty : 0);
                var fee = qty > 0 ? valid.Sum(l => (l.Qty > 0 ? l.Qty : 0) * l.Fee) / qty : valid.Average(l => l.Fee);
                return new PurchasePriceLine { InvoiceId = invoiceId, Date = date, PfaId = pfaId, UnitId = valid[0].UnitId, Fee = fee, Qty = qty };
            }

            var top = valid.OrderByDescending(l => l.Qty).First();
            return new PurchasePriceLine { InvoiceId = invoiceId, Date = date, PfaId = pfaId, UnitId = top.UnitId, Fee = top.Fee, Qty = top.Qty > 0 ? top.Qty : 0 };
        }

        public static string NormalizeRef(string? refNo) => (refNo ?? string.Empty).Trim();

        /// <summary>آخرین خرید تأییدشده‌ی PFA تا این روز (شامل همان روز)؛ تساوی تاریخ با شناسه‌ی بزرگ‌تر.</summary>
        public PurchasePriceLine? LastOnOrBefore(int pfaId, DateOnly day)
        {
            if (!_byPfa.TryGetValue(pfaId, out var list)) return null;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Date <= day) return list[i];
            }
            return null;
        }

        /// <summary>
        /// حداکثر n خرید تأییدشده‌ی آخر PFA تا این روز (شامل همان روز)، جدیدترین اول؛ همان ترتیب LastOnOrBefore
        /// (تاریخ، بعد شناسه‌ی بزرگ‌تر). برای «میانگین ۳ خرید آخر» ماژول HIFO.
        /// </summary>
        public IReadOnlyList<PurchasePriceLine> LastNOnOrBefore(int pfaId, DateOnly day, int n)
        {
            var result = new List<PurchasePriceLine>();
            if (n <= 0 || !_byPfa.TryGetValue(pfaId, out var list)) return result;
            for (var i = list.Count - 1; i >= 0 && result.Count < n; i--)
            {
                if (list[i].Date <= day) result.Add(list[i]);
            }
            return result;
        }

        /// <summary>اولین خرید تأییدشده‌ی PFA از این روز به بعد (شامل همان روز)؛ تساوی تاریخ با شناسه‌ی کوچک‌تر.</summary>
        public PurchasePriceLine? FirstOnOrAfter(int pfaId, DateOnly day)
        {
            if (!_byPfa.TryGetValue(pfaId, out var list)) return null;
            return list.FirstOrDefault(l => l.Date >= day);
        }

        /// <summary>سطر PFA در فاکتور تأییدشده‌ای که این رسید (referenceNo) را در inventoryTransactions دارد.</summary>
        public PurchasePriceLine? ByReference(string? referenceNo, int pfaId)
            => _byReference.TryGetValue((NormalizeRef(referenceNo), pfaId), out var line) ? line : null;

        /// <summary>همه‌ی سطرهای یک PFA (برای جمع کردن تبدیل واحدهای لازم).</summary>
        public IReadOnlyList<PurchasePriceLine> LinesOf(int pfaId)
            => _byPfa.TryGetValue(pfaId, out var list) ? list : Array.Empty<PurchasePriceLine>();
    }

    /// <summary>نتیجه‌ی به‌روزرسانی کش فاکتورها.</summary>
    public sealed class PurchaseInvoiceRefreshResult
    {
        public PurchaseInvoiceIndex Index { get; init; } = PurchaseInvoiceIndex.Empty;
        /// <summary>تعداد فاکتورهایی که جزئیاتشان در این اجرا از ERP خوانده شد</summary>
        public int Fetched { get; init; }
        /// <summary>فاکتورهایی که جزئیاتشان خوانده نشد (خطای غیرکلی) و در این اجرا اثر ندارند</summary>
        public int Failed { get; init; }
        /// <summary>فهرست فاکتورها خوانده نشد (خطای غیرکلی)؛ نمایه از کش قبلی ساخته شد</summary>
        public bool ListUnavailable { get; init; }
    }

    public interface IPurchaseInvoiceCacheService
    {
        /// <summary>
        /// سرفاکتورها را از ERP می‌خواند، جزئیات فاکتورهای جدید یا تغییرکرده را (حداکثر ۶ هم‌زمان) می‌خواند و در SQL ذخیره می‌کند،
        /// و نمایه‌ی فاکتورهای تأییدشده را برمی‌گرداند. خطای کلی ERP پرتاب می‌شود؛ خطای غیرکلی روی فهرست = کش قبلی + ListUnavailable.
        /// </summary>
        Task<PurchaseInvoiceRefreshResult> RefreshAsync(IErpReader reader, IProgress<PricingProgress>? progress, CancellationToken ct = default);

        /// <summary>نمایه از کش SQL فعلی، بدون خواندن از ERP.</summary>
        Task<PurchaseInvoiceIndex> LoadIndexAsync(CancellationToken ct = default);
    }

    public class PurchaseInvoiceCacheService : IPurchaseInvoiceCacheService
    {
        private const string NetPriceSignaturePrefix = "net-unit-v1|";

        // دو اجرای هم‌زمان (دستی + شبانه) یک فاکتور را دوبار درج نکنند
        private static readonly SemaphoreSlim RefreshLock = new(1, 1);

        private readonly AppDbContext _db;
        private readonly int _maxConcurrency;

        public PurchaseInvoiceCacheService(AppDbContext db) : this(db, 6) { }

        internal PurchaseInvoiceCacheService(AppDbContext db, int maxConcurrency)
        {
            _db = db;
            _maxConcurrency = Math.Max(1, maxConcurrency);
        }

        /// <summary>امضای سرفاکتور: اگر هر کدام عوض شود، جزئیات دوباره خوانده می‌شود.</summary>
        /// <summary>
        /// ERP واقعی lastModified ندارد و ویرایش سطر/رسید متصل امضا را عوض نمی‌کند؛ جزئیات فاکتور تأییدشده‌ای که از این
        /// قدیمی‌تر خوانده شده دوباره خوانده می‌شود.
        /// </summary>
        public static readonly TimeSpan MaxDetailAge = TimeSpan.FromHours(24);

        internal static string Signature(ErpPurchaseInvoiceHeader h)
            => NetPriceSignaturePrefix + string.Join("|",
                h.Status.ToString(CultureInfo.InvariantCulture),
                h.Date ?? "",
                h.Total?.ToString(CultureInfo.InvariantCulture) ?? "",
                h.CreationDate ?? "",
                h.LastModifiedOn ?? "");

        public async Task<PurchaseInvoiceRefreshResult> RefreshAsync(IErpReader reader, IProgress<PricingProgress>? progress, CancellationToken ct = default)
        {
            await RefreshLock.WaitAsync(ct);
            try
            {
                progress?.Report(new PricingProgress { Message = "دریافت فهرست فاکتورهای خرید از ERP…" });
                List<ErpPurchaseInvoiceHeader> headers;
                try
                {
                    headers = (await reader.GetPurchaseInvoicesAsync(ct))
                        .Where(h => h.Id > 0)
                        .GroupBy(h => h.Id).Select(g => g.First())
                        .ToList();
                }
                catch (ErpException ex) when (!ex.IsFatal)
                {
                    // فهرست خوانده نشد: کش قبلی دست نمی‌خورد و محاسبه با آن ادامه می‌یابد
                    return new PurchaseInvoiceRefreshResult { Index = await LoadIndexAsync(ct), ListUnavailable = true };
                }

                var cached = await _db.PurchaseInvoiceCaches.AsNoTracking()
                    .Select(c => new { c.Id, c.Signature, c.Status, c.FetchedAt })
                    .ToDictionaryAsync(c => c.Id, ct);

                // جدید یا تغییرکرده؛ جزئیات فقط برای فاکتور تأییدشده خوانده می‌شود (بقیه فقط سرفاکتور برای تشخیص تغییر بعدی).
                // فاکتور تأییدشده‌ی بدون تغییر امضا هم اگر جزئیاتش قدیمی‌تر از MaxDetailAge است دوباره خوانده می‌شود.
                var staleBefore = DateTime.UtcNow - MaxDetailAge;
                var changed = headers.Where(h => !cached.TryGetValue(h.Id, out var c) || c.Signature != Signature(h)).ToList();
                var staleOnly = headers
                    .Where(h => h.Status == PurchaseInvoiceIndex.ApprovedStatus && cached.TryGetValue(h.Id, out var c) &&
                                c.Signature == Signature(h) && c.FetchedAt < staleBefore)
                    .Select(h => h.Id).ToHashSet();
                changed.AddRange(headers.Where(h => staleOnly.Contains(h.Id)));
                var toFetch = changed.Where(h => h.Status == PurchaseInvoiceIndex.ApprovedStatus).ToList();
                var liveIds = headers.Select(h => h.Id).ToHashSet();
                // فهرست خالی (بدون خطا) در حالی که کش پر است: احتمالاً پاسخ ناقص ERP؛ کش پاک نمی‌شود
                var removed = headers.Count == 0 ? new List<int>() : cached.Keys.Where(id => !liveIds.Contains(id)).ToList();

                var fetched = new System.Collections.Concurrent.ConcurrentDictionary<int, ErpPurchaseInvoice?>();
                if (toFetch.Count > 0)
                {
                    var done = 0;
                    progress?.Report(new PricingProgress { Message = "دریافت جزئیات فاکتورهای خرید جدید/تغییرکرده", Done = 0, Total = toFetch.Count });
                    using var gate = new SemaphoreSlim(_maxConcurrency);
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var tasks = toFetch.Select(async h =>
                    {
                        await gate.WaitAsync(cts.Token);
                        try
                        {
                            fetched[h.Id] = await reader.GetPurchaseInvoiceAsync(h.Id, cts.Token);
                        }
                        catch (Exception) when (!cts.IsCancellationRequested)
                        {
                            cts.Cancel();
                            throw;
                        }
                        finally
                        {
                            gate.Release();
                        }
                        var d = Interlocked.Increment(ref done);
                        progress?.Report(new PricingProgress { Message = "دریافت جزئیات فاکتورهای خرید جدید/تغییرکرده", Done = d, Total = toFetch.Count });
                    }).ToList();
                    try
                    {
                        await Task.WhenAll(tasks);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        var real = tasks.Where(t => t.IsFaulted).Select(t => t.Exception!.GetBaseException()).FirstOrDefault();
                        if (real != null) throw real;
                        throw;
                    }
                }

                var failed = 0;
                if (changed.Count > 0 || removed.Count > 0)
                {
                    var changeIds = changed.Select(h => h.Id).Concat(removed).ToList();
                    var existing = await _db.PurchaseInvoiceCaches.Include(c => c.Lines)
                        .Where(c => changeIds.Contains(c.Id))
                        .ToDictionaryAsync(c => c.Id, ct);

                    foreach (var id in removed)
                    {
                        if (existing.TryGetValue(id, out var gone)) _db.PurchaseInvoiceCaches.Remove(gone);
                    }

                    var now = DateTime.UtcNow;
                    foreach (var h in changed)
                    {
                        existing.TryGetValue(h.Id, out var entity);
                        ErpPurchaseInvoice? detail;
                        if (h.Status != PurchaseInvoiceIndex.ApprovedStatus)
                        {
                            detail = new ErpPurchaseInvoice { Id = h.Id, Date = h.Date, Status = h.Status };
                        }
                        else if (!fetched.TryGetValue(h.Id, out detail) || detail == null)
                        {
                            // فقط به‌خاطر قدمت دوباره خوانده می‌شد و امضا عوض نشده: نسخه‌ی کش‌شده معتبر می‌ماند
                            if (staleOnly.Contains(h.Id)) continue;
                            // خوانده نشد: نسخه‌ی کهنه اثر نگذارد؛ اجرای بعد دوباره امتحان می‌شود
                            failed++;
                            if (entity != null) _db.PurchaseInvoiceCaches.Remove(entity);
                            continue;
                        }

                        if (entity == null)
                        {
                            entity = new PurchaseInvoiceCache { Id = h.Id };
                            _db.PurchaseInvoiceCaches.Add(entity);
                        }
                        else
                        {
                            _db.PurchaseInvoiceCacheLines.RemoveRange(entity.Lines);
                            entity.Lines = new List<PurchaseInvoiceCacheLine>();
                        }

                        // وضعیت از سرفاکتور فهرست (همان که امضا شد)
                        entity.Status = h.Status;
                        entity.InvoiceDate = TehranTime.DayOf(detail.Date ?? h.Date);
                        entity.Signature = Signature(h);
                        entity.ReferenceNos = string.Join(",", (detail.InventoryTransactions ?? new())
                            .Select(t => PurchaseInvoiceIndex.NormalizeRef(t.ReferenceNo).Replace(",", ""))
                            .Where(r => r.Length > 0).Distinct());
                        entity.FetchedAt = now;
                        foreach (var item in detail.Items ?? new())
                        {
                            var discount = item.DiscountAmount.GetValueOrDefault();
                            if (item.ProductFeatureApplicabilityId <= 0 || item.Fee <= 0 ||
                                (discount != 0 && item.Qty <= 0)) continue;
                            var netFee = discount == 0 ? item.Fee : item.Fee - discount / item.Qty;
                            if (netFee < 0) continue;
                            entity.Lines.Add(new PurchaseInvoiceCacheLine
                            {
                                PfaId = item.ProductFeatureApplicabilityId,
                                Qty = item.Qty,
                                UnitId = item.UnitId,
                                Fee = netFee
                            });
                        }
                    }
                    await _db.SaveChangesAsync(ct);
                    _db.ChangeTracker.Clear();
                }

                var index = await LoadIndexAsync(ct);
                return new PurchaseInvoiceRefreshResult { Index = index, Fetched = toFetch.Count - failed, Failed = failed };
            }
            finally
            {
                RefreshLock.Release();
            }
        }

        public async Task<PurchaseInvoiceIndex> LoadIndexAsync(CancellationToken ct = default)
        {
            var rows = await _db.PurchaseInvoiceCaches.AsNoTracking()
                .Where(c => c.Status == PurchaseInvoiceIndex.ApprovedStatus && c.Signature.StartsWith(NetPriceSignaturePrefix))
                .Include(c => c.Lines)
                .ToListAsync(ct);
            return new PurchaseInvoiceIndex(rows.Select(c => new CachedPurchaseInvoice
            {
                Id = c.Id,
                Date = c.InvoiceDate,
                Status = c.Status,
                ReferenceNos = c.ReferenceNos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Lines = c.Lines.Select(l => (l.PfaId, l.Qty, l.UnitId, l.Fee)).ToList()
            }));
        }
    }
}
