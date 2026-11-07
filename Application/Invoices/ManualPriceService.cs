using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Invoices
{
    public class AddManualPriceRequest
    {
        public int PfaId { get; set; }
        /// <summary>بهای واحد پایه (ریال به ازای واحد پایه‌ی کالا)</summary>
        public decimal? UnitPrice { get; set; }
        /// <summary>تاریخ اجرا، yyyy-MM-dd</summary>
        public string? EffectiveFrom { get; set; }
        public string? Note { get; set; }
        /// <summary>کد، عنوان و واحد از انتخاب‌گر (فقط وقتی کالا در آخرین snapshot نیست استفاده می‌شوند)</summary>
        public string? Code { get; set; }
        public string? Title { get; set; }
        public string? Unit { get; set; }
    }

    public class ManualPriceRow
    {
        public int Id { get; set; }
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal UnitPrice { get; set; }
        /// <summary>yyyy-MM-dd</summary>
        public string EffectiveFrom { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        /// <summary>همین ردیف امروز برای این کالا اعمال می‌شود</summary>
        public bool IsCurrent { get; set; }
        /// <summary>فعال، ولی تاریخ اجرایش هنوز نرسیده</summary>
        public bool IsFuture { get; set; }
        public string? Note { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public string? DeactivatedBy { get; set; }
        public DateTime? DeactivatedAt { get; set; }
    }

    public class ManualPriceListResult
    {
        public string Today { get; set; } = string.Empty;
        public List<ManualPriceRow> Rows { get; set; } = new();
    }

    public class ManualPriceItem
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>raw / semi / final؛ خالی = نامشخص</summary>
        public string Kind { get; set; } = string.Empty;
        /// <summary>واحد پایه‌ی کالا (واحد قیمت)</summary>
        public string Unit { get; set; } = string.Empty;
        /// <summary>در آخرین قیمت ذخیره‌شده هست</summary>
        public bool InSnapshot { get; set; }
    }

    public class ManualPriceItemsResult
    {
        public List<ManualPriceItem> Items { get; set; } = new();
        public string? SnapshotDate { get; set; }
        /// <summary>کاتالوگ کالاهای ERP خوانده نشد؛ فقط کالاهای آخرین قیمت ذخیره‌شده آمدند</summary>
        public bool ErpUnavailable { get; set; }
    }

    public interface IManualPriceService
    {
        Task<ManualPriceListResult> ListAsync(int? pfaId = null, CancellationToken ct = default);
        Task<ManualPriceRow> AddAsync(AddManualPriceRequest request, string user, CancellationToken ct = default);
        Task<ManualPriceRow> DeactivateAsync(int id, string user, CancellationToken ct = default);
        Task<ManualPriceItemsResult> ItemsAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// «قیمت دستی» کالاها: ثبت (ردیف جدید)، سابقه، غیرفعال‌سازی و تعیین قیمت مؤثر در یک روز.
    /// تقدم در فاکتور: قیمت دستی همان قلم ← قیمت دستی فعالِ کالا با آخرین EffectiveFrom ≤ روز ← snapshot.
    /// به ERP چیزی نوشته نمی‌شود و وارد قیمت‌گذاری/snapshot/کاردکس/BOM نمی‌شود.
    /// </summary>
    public class ManualPriceService : IManualPriceService
    {
        /// <summary>سقف بهای واحد دستی (ریال)</summary>
        public const decimal MaxPrice = 1_000_000_000_000m;
        public const int MaxNoteLength = 500;
        public const string PriceRangeMessage = "قیمت دستی باید عددی بیشتر از صفر و حداکثر ۱۰۰۰ میلیارد ریال باشد.";

        private readonly AppDbContext _db;
        private readonly ISettingsService? _settings;
        private readonly IErpClientFactory? _factory;

        public ManualPriceService(AppDbContext db, ISettingsService settings, IErpClientFactory factory)
        {
            _db = db;
            _settings = settings;
            _factory = factory;
        }

        /// <summary>فقط تست/استفاده‌ی داخلی بدون کاتالوگ ERP</summary>
        internal ManualPriceService(AppDbContext db)
        {
            _db = db;
        }

        internal Func<DateOnly> Today { get; set; } = TehranTime.Today;

        public static bool IsValidPrice(decimal p) => p > 0 && p <= MaxPrice;

        internal static void ValidatePrice(decimal? p)
        {
            // مقدار گردشده هم بررسی می‌شود: ۰٫۴ به ۰ گرد می‌شود و نباید قلم صفر ریالی بسازد
            if (p is not decimal v || !IsValidPrice(v) || !IsValidPrice(Normalize(v))) throw new InvoiceException(PriceRangeMessage);
        }

        /// <summary>بهای دستی به ریال صحیح گرد می‌شود (مثل قیمت‌های snapshot)</summary>
        internal static decimal Normalize(decimal p) => Math.Round(p, 0, MidpointRounding.AwayFromZero);

        // ------------------------------------------------------------------ resolve

        /// <summary>قیمت دستی مؤثر یک کالا در یک روز: ردیف فعال با آخرین EffectiveFrom ≤ روز (هم‌تاریخ: جدیدتر).</summary>
        internal static ManualItemPrice? Pick(IEnumerable<ManualItemPrice> rows, int pfaId, DateOnly date)
            => rows.Where(r => r.IsActive && r.PfaId == pfaId && r.EffectiveFrom <= date)
                .OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.Id)
                .FirstOrDefault();

        /// <summary>ردیف‌های فعال این کالاها (برای Pick در روزهای مختلف)</summary>
        internal static async Task<List<ManualItemPrice>> ActiveRowsAsync(AppDbContext db, IEnumerable<int> pfaIds, CancellationToken ct)
        {
            var ids = pfaIds.Distinct().ToList();
            if (ids.Count == 0) return new List<ManualItemPrice>();
            return await db.ManualItemPrices.AsNoTracking().Where(m => m.IsActive && ids.Contains(m.PfaId)).ToListAsync(ct);
        }

        /// <summary>نقشه‌ی PFA → قیمت دستی مؤثر در روز date (فقط کالاهایی که دارند).</summary>
        public static async Task<Dictionary<int, ManualItemPrice>> ResolveAsync(AppDbContext db, IEnumerable<int> pfaIds, DateOnly date, CancellationToken ct = default)
        {
            var rows = await ActiveRowsAsync(db, pfaIds, ct);
            var map = new Dictionary<int, ManualItemPrice>();
            foreach (var pfa in rows.Select(r => r.PfaId).Distinct())
            {
                var p = Pick(rows, pfa, date);
                if (p != null) map[pfa] = p;
            }
            return map;
        }

        // ------------------------------------------------------------------ CRUD

        public async Task<ManualPriceListResult> ListAsync(int? pfaId = null, CancellationToken ct = default)
        {
            var q = _db.ManualItemPrices.AsNoTracking();
            if (pfaId != null) q = q.Where(m => m.PfaId == pfaId);
            var all = await q.ToListAsync(ct);
            var today = Today();
            var current = new HashSet<int>();
            foreach (var pfa in all.Select(r => r.PfaId).Distinct())
            {
                var p = Pick(all, pfa, today);
                if (p != null) current.Add(p.Id);
            }
            return new ManualPriceListResult
            {
                Today = Iso(today),
                Rows = all
                    .OrderBy(r => r.Title, StringComparer.Ordinal).ThenBy(r => r.PfaId)
                    .ThenByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.Id)
                    .Select(r => ToRow(r, current.Contains(r.Id), r.IsActive && r.EffectiveFrom > today))
                    .ToList()
            };
        }

        public async Task<ManualPriceRow> AddAsync(AddManualPriceRequest r, string user, CancellationToken ct = default)
        {
            if (r == null || r.PfaId <= 0) throw new InvoiceException("کالا را انتخاب کنید.");
            ValidatePrice(r.UnitPrice);
            var price = Normalize(r.UnitPrice!.Value);
            if (!IsValidPrice(price)) throw new InvoiceException(PriceRangeMessage);
            var from = InvoiceService.ParseDate(r.EffectiveFrom, "تاریخ اجرای قیمت");
            var note = (r.Note ?? string.Empty).Trim();
            if (note.Length > MaxNoteLength) throw new InvoiceException($"توضیح حداکثر {MaxNoteLength} کاراکتر باشد.");

            // مشخصات کالا: آخرین snapshotی که کالا را دارد (واحد قیمت)، وگرنه همان که انتخاب‌گر فرستاد (کاتالوگ ERP)
            var snap = await _db.PriceSnapshotItems.AsNoTracking()
                .Where(i => i.PfaId == r.PfaId)
                .Join(_db.PriceSnapshots.AsNoTracking(), i => i.PriceSnapshotId, s => s.Id, (i, s) => new { i.Code, i.Title, i.Unit, s.PriceDate })
                .OrderByDescending(x => x.PriceDate)
                .FirstOrDefaultAsync(ct);
            var code = Trunc(snap?.Code ?? r.Code, 100);
            var title = Trunc(snap?.Title ?? r.Title, 300);
            var unit = Trunc(snap?.Unit ?? r.Unit, 100);
            // بیرون از هر snapshot: بدون عنوان یا واحد، قیمت قابل استفاده نیست (فاکتور دستی «واحد/عنوان نامشخص» می‌دهد)
            if (snap == null && (title == null || unit == null))
                throw new InvoiceException(InvoiceService.UnknownMetaReason(r.PfaId, title));

            var now = DateTime.UtcNow;
            // ردیف فعال هم‌تاریخ همین کالا جایگزین می‌شود (غیرفعال با نام و زمان؛ سابقه می‌ماند)
            var sameDay = await _db.ManualItemPrices.Where(m => m.PfaId == r.PfaId && m.EffectiveFrom == from && m.IsActive).ToListAsync(ct);
            foreach (var old in sameDay)
            {
                old.IsActive = false;
                old.DeactivatedBy = Trunc(user, 100);
                old.DeactivatedAt = now;
            }

            var row = new ManualItemPrice
            {
                PfaId = r.PfaId,
                Code = code ?? string.Empty,
                Title = title ?? string.Empty,
                Unit = unit ?? string.Empty,
                UnitPrice = price,
                EffectiveFrom = from,
                IsActive = true,
                Note = note.Length == 0 ? null : note,
                CreatedBy = Trunc(user, 100) ?? string.Empty,
                CreatedAt = now
            };
            _db.ManualItemPrices.Add(row);
            await _db.SaveChangesAsync(ct);

            var today = Today();
            var all = await ActiveRowsAsync(_db, new[] { row.PfaId }, ct);
            return ToRow(row, Pick(all, row.PfaId, today)?.Id == row.Id, row.EffectiveFrom > today);
        }

        public async Task<ManualPriceRow> DeactivateAsync(int id, string user, CancellationToken ct = default)
        {
            var row = await _db.ManualItemPrices.FirstOrDefaultAsync(m => m.Id == id, ct)
                ?? throw new InvoiceException("قیمت دستی پیدا نشد.", 404);
            if (!row.IsActive) throw new InvoiceException("این قیمت دستی قبلاً حذف (غیرفعال) شده است.", 409);
            row.IsActive = false;
            row.DeactivatedBy = Trunc(user, 100);
            row.DeactivatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ToRow(row, false, false);
        }

        /// <summary>
        /// انتخاب‌گر کالا: کالاهای آخرین قیمت ذخیره‌شده (واحد قیمت) + کاتالوگ PFA کالاهای ERP (واحد پایه‌ی کالا؛ مثلاً غذای بدون BOM).
        /// ERP فقط خوانده می‌شود؛ خطای ERP فقط کاتالوگ را حذف می‌کند.
        /// </summary>
        public async Task<ManualPriceItemsResult> ItemsAsync(CancellationToken ct = default)
        {
            var result = new ManualPriceItemsResult();
            var items = new Dictionary<int, ManualPriceItem>();
            var latest = await _db.PriceSnapshots.AsNoTracking().OrderByDescending(s => s.PriceDate).Select(s => new { s.Id, s.PriceDate }).FirstOrDefaultAsync(ct);
            if (latest != null)
            {
                result.SnapshotDate = Iso(latest.PriceDate);
                var rows = await _db.PriceSnapshotItems.AsNoTracking().Where(i => i.PriceSnapshotId == latest.Id)
                    .Select(i => new { i.PfaId, i.Code, i.Title, i.Kind, i.Unit }).ToListAsync(ct);
                foreach (var r in rows)
                    items.TryAdd(r.PfaId, new ManualPriceItem { PfaId = r.PfaId, Code = r.Code, Title = r.Title, Kind = r.Kind, Unit = r.Unit, InSnapshot = true });
            }

            if (_settings == null || _factory == null) result.ErpUnavailable = true;
            else
            {
                try
                {
                    var s = await _settings.GetAsync(ct);
                    var connection = _settings.GetConnection(s);
                    if (connection == null) result.ErpUnavailable = true;
                    else
                    {
                        foreach (var it in (await ErpCatalogAsync(_factory.CreateReader(connection), ct)).Values)
                        {
                            if (items.ContainsKey(it.PfaId)) continue;
                            if (it.Title.Length == 0) it.Title = "#" + it.PfaId.ToString(CultureInfo.InvariantCulture);
                            items[it.PfaId] = it;
                        }
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
                {
                    // هر خطای کاتالوگ ERP (نه لغو درخواست): فقط کالاهای snapshot
                    result.ErpUnavailable = true;
                }
            }

            result.Items = items.Values
                .OrderBy(i => i.Kind == ProductKinds.Semi ? 0 : i.Kind == ProductKinds.Final ? 1 : i.Kind == ProductKinds.Raw ? 2 : 3)
                .ThenBy(i => i.Code, StringComparer.Ordinal).ThenBy(i => i.Title, StringComparer.Ordinal)
                .ToList();
            return result;
        }

        /// <summary>
        /// کاتالوگ PFA کالاهای فعال ERP: کد (PFA، وگرنه کالا)، عنوان (خالی اگر ERP ندهد)، نوع از ProductType و
        /// واحد پایه‌ی کالا (وگرنه واحد PFA). فقط خواندن؛ خطای ERP به فراخوان می‌رسد.
        /// </summary>
        internal static async Task<Dictionary<int, ManualPriceItem>> ErpCatalogAsync(IErpReader reader, CancellationToken ct)
        {
            var products = (await reader.GetProductsAsync(ct)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            var items = new Dictionary<int, ManualPriceItem>();
            foreach (var pfa in await reader.GetPfasAsync(ct))
            {
                if (pfa == null || pfa.Id <= 0 || items.ContainsKey(pfa.Id)) continue;
                products.TryGetValue(pfa.ProductId, out var product);
                if (product != null && !product.IsActive) continue;
                items[pfa.Id] = new ManualPriceItem
                {
                    PfaId = pfa.Id,
                    Code = FirstNonEmpty(pfa.Code, product?.Code) ?? string.Empty,
                    Title = FirstNonEmpty(pfa.Title, pfa.ProductTitle, product?.Title) ?? string.Empty,
                    Kind = KindOfType(product?.Type),
                    Unit = FirstNonEmpty(product?.UnitTitle, pfa.UnitTitle) ?? string.Empty
                };
            }
            return items;
        }

        /// <summary>نوع کالای ERP: ۱ خام، ۲ واسط (نیمه‌ساخته)، ۳ نهایی</summary>
        internal static string KindOfType(int? type) => type switch
        {
            1 => ProductKinds.Raw,
            2 => ProductKinds.Semi,
            3 => ProductKinds.Final,
            _ => string.Empty
        };

        private static string? FirstNonEmpty(params string?[] values) => values.Select(v => v?.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v));

        private static ManualPriceRow ToRow(ManualItemPrice r, bool current, bool future) => new()
        {
            Id = r.Id, PfaId = r.PfaId, Code = r.Code, Title = r.Title, Unit = r.Unit, UnitPrice = r.UnitPrice,
            EffectiveFrom = Iso(r.EffectiveFrom), IsActive = r.IsActive, IsCurrent = current, IsFuture = future, Note = r.Note,
            CreatedBy = r.CreatedBy, CreatedAt = r.CreatedAt, DeactivatedBy = r.DeactivatedBy, DeactivatedAt = r.DeactivatedAt
        };

        private static string? Trunc(string? s, int max)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            return s.Length > max ? s[..max] : s;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
