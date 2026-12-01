using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>کانال‌های فروش ERP (salesChannels ردیف‌های BOM پکیج فروش).</summary>
    public static class ErpSalesChannels
    {
        public static readonly IReadOnlyDictionary<int, string> Titles = new Dictionary<int, string>
        {
            [1] = "اسنپ‌فود",
            [2] = "سالن",
            [3] = "سایت آنلاین",
            [4] = "مشترکین",
            [5] = "سازمانی"
        };

        public const string NoChannelLabel = "بدون کانال";

        public static string Label(IEnumerable<int> channels)
        {
            var list = channels.Distinct().OrderBy(c => c).ToList();
            return list.Count == 0 ? NoChannelLabel : string.Join(" + ", list.Select(c => Titles.TryGetValue(c, out var t) ? t : "#" + c));
        }
    }

    /// <summary>یک روش فروش سپیدز → مجموعه‌ی کانال‌های ERP (خالی = «بدون کانال»).</summary>
    public class SepidzChannelMapEntry
    {
        public string Title { get; set; } = string.Empty;
        public List<int> Channels { get; set; } = new();
    }

    /// <summary>
    /// تنظیم «SepidzChannelMap» (یک ردیف AppSettings با JSON). روش فروشی که در فهرست نیست یا کانال ندارد = «بدون کانال»
    /// (ذخیره می‌شود ولی در هزینه‌ی کانال فاز B نمی‌آید). تطبیق عنوان با نرمال‌سازی SepidzBranchMatcher.Normalize.
    /// </summary>
    public class SepidzChannelMapConfig
    {
        public const string SettingKey = "SepidzChannelMap";
        public const int MaxEntries = 1000;

        public List<SepidzChannelMapEntry> Methods { get; set; } = new();

        /// <summary>پیش‌فرض‌های تصمیم کاربر ۲۰۲۶-۱۱-۱۷</summary>
        public static SepidzChannelMapConfig Defaults() => new()
        {
            Methods = new()
            {
                new() { Title = "اسنپ فود", Channels = new() { 1 } },
                new() { Title = "سالن", Channels = new() { 2 } },
                new() { Title = "دلینو", Channels = new() { 3 } },
                new() { Title = "مشترکین", Channels = new() { 4, 5 } },
                new() { Title = "سالنی رستورانی", Channels = new() },
                new() { Title = "بیرون بر", Channels = new() },
                new() { Title = "ناهار تایم", Channels = new() }
            }
        };

        /// <returns>پیام خطا یا null</returns>
        public static string? Validate(SepidzChannelMapConfig? c)
        {
            if (c?.Methods == null) return "نگاشت کانال‌ها فرستاده نشد.";
            if (c.Methods.Count > MaxEntries) return "تعداد روش‌های فروش بیش از حد است.";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in c.Methods)
            {
                if (m == null) return "ردیف خالی در نگاشت کانال‌ها.";
                var t = (m.Title ?? "").Trim();
                if (t.Length == 0) return "عنوان روش فروش خالی است.";
                if (t.Length > 100) return "عنوان روش فروش «" + t[..30] + "…» بیش از حد بلند است.";
                if (!seen.Add(SepidzBranchMatcher.Normalize(t))) return "روش فروش «" + t + "» تکراری است.";
                var ch = m.Channels ?? new List<int>();
                if (ch.Any(x => !ErpSalesChannels.Titles.ContainsKey(x))) return "کانال نامعتبر برای «" + t + "» (فقط ۱ تا ۵).";
                if (ch.Count != ch.Distinct().Count()) return "کانال تکراری برای «" + t + "».";
                if (ch.Count > 0 && SepidzBranchMatcher.Normalize(t) == SepidzBranchMatcher.Normalize(SepidzItemChannelSale.UnknownMethod))
                    return "«" + SepidzItemChannelSale.UnknownMethod + "» (ردیف بدون فاکتور) به کانالی نگاشت نمی‌شود.";
            }
            return null;
        }

        /// <summary>کانال‌های ERP یک روش فروش؛ نگاشت‌نشده = خالی</summary>
        public List<int> ChannelsOf(string? title)
        {
            var n = SepidzBranchMatcher.Normalize(title);
            var e = (Methods ?? new()).FirstOrDefault(m => m != null && SepidzBranchMatcher.Normalize(m.Title) == n);
            return e?.Channels?.Distinct().OrderBy(x => x).ToList() ?? new List<int>();
        }

        public bool Contains(string? title)
        {
            var n = SepidzBranchMatcher.Normalize(title);
            return (Methods ?? new()).Any(m => m != null && SepidzBranchMatcher.Normalize(m.Title) == n);
        }
    }

    /// <summary>جوین ردیف‌های کالای فاکتور با فاکتورها و جمع به کالا × روش فروش (بدون دیتابیس؛ برای تست).</summary>
    public static class SepidzChannelAggregation
    {
        public sealed class Result
        {
            public List<SepidzItemChannelSale> Rows { get; } = new();
            /// <summary>ردیف‌هایی که فاکتورشان در همان روز و شعبه نبود (زیر «نامشخص» ذخیره شدند)</summary>
            public int OrphanLines { get; set; }
            public decimal OrphanNet { get; set; }
            /// <summary>ردیف‌های بدون ItemNumber معتبر (ذخیره نمی‌شوند)</summary>
            public int InvalidLines { get; set; }
            public decimal InvalidNet { get; set; }
            /// <summary>کد فاکتور تکراری در همان روز و شعبه با روش فروش دیگر (اولی برنده است)</summary>
            public int CodeConflicts { get; set; }
        }

        /// <summary>روش فروشی که در خود سپیدز «نامشخص» نام دارد، تا با ردیف‌های بی‌فاکتور یکی نشود</summary>
        public const string SepidzUnknownTitle = "نامشخص (سپیدز)";

        /// <summary>کلید یکسان‌سازی روش فروش (همان نرمال‌سازی نگاشت)</summary>
        public static string MethodKey(string? title) => SepidzBranchMatcher.Normalize(title);

        /// <summary>عنوان قابل ذخیره‌ی روش فروش سپیدز (خالی → «نامشخص»؛ «نامشخص» خود سپیدز → «نامشخص (سپیدز)»)</summary>
        public static string StoredTitle(string? raw)
        {
            var m = (raw ?? "").Trim();
            if (m.Length == 0) return SepidzItemChannelSale.UnknownMethod;
            if (MethodKey(m) == MethodKey(SepidzItemChannelSale.UnknownMethod)) return SepidzUnknownTitle;
            return Trim(m, 100);
        }

        public static Result Aggregate(IReadOnlyList<SepidzInvoiceRow> invoices, IReadOnlyList<SepidzInvoiceLineRow> lines,
            IReadOnlyDictionary<long, SepidzItemSaleRow>? itemInfo = null)
        {
            var r = new Result();
            var methodByCode = new Dictionary<string, string>(StringComparer.Ordinal);
            // اولین املای هر روش فروش (کلید نرمال‌شده) در این شعبه‌-روز؛ کلید یکتای دیتابیس با collation حساس‌نبودن به حروف هم برخورد نکند
            var spelling = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var inv in invoices)
            {
                var code = (inv.Code ?? "").Trim();
                if (code.Length == 0) continue;
                var title = StoredTitle(inv.SaleMethodTitle);
                var key = MethodKey(title);
                if (!spelling.TryGetValue(key, out var first)) spelling[key] = first = title;
                if (methodByCode.TryGetValue(code, out var existing))
                {
                    if (MethodKey(existing) != key) r.CodeConflicts++;
                    continue;
                }
                methodByCode[code] = first;
            }
            var index = new Dictionary<(long, string), SepidzItemChannelSale>();
            foreach (var l in lines)
            {
                if (l.ItemNumber <= 0) { r.InvalidLines++; r.InvalidNet += l.Net; continue; }
                if (!methodByCode.TryGetValue((l.InvoiceCode ?? "").Trim(), out var method))
                {
                    method = SepidzItemChannelSale.UnknownMethod;
                    r.OrphanLines++;
                    r.OrphanNet += l.Net;
                }
                var key = (l.ItemNumber, MethodKey(method));
                if (!index.TryGetValue(key, out var row))
                {
                    SepidzItemSaleRow? info = null;
                    itemInfo?.TryGetValue(l.ItemNumber, out info);
                    row = new SepidzItemChannelSale
                    {
                        ItemNumber = l.ItemNumber,
                        SaleMethodTitle = method,
                        ItemTitle = Trim(string.IsNullOrWhiteSpace(l.ItemTitle) ? info?.ItemTitle : l.ItemTitle, 200),
                        GoodsCode = Trim(string.IsNullOrWhiteSpace(l.GoodsCode) ? info?.GoodsCode : l.GoodsCode, 50)
                    };
                    index[key] = row;
                    r.Rows.Add(row);
                }
                row.Quantity += l.Quantity;
                row.GrossTotal += l.GrossTotal;
                row.TotalDiscount += l.TotalDiscount;
                row.TotalTax += l.TotalTax;
                row.TotalService += l.TotalService;
                row.NetSales = SepidzItemSale.Net(row.GrossTotal, row.TotalDiscount);
            }
            return r;
        }

        public const decimal QuantityTolerance = 0.001m;
        public const decimal NetTolerance = 1m;

        /// <summary>
        /// تطبیق یک شعبه‌-روز: Σ مقدار و Σ فروش خالص ردیف‌های کانال (کد معتبر) = همان جمع‌ها در «خلاصه فروش به تفکیک کالا» (کد معتبر).
        /// </summary>
        /// <returns>null = برابر (در حد گرد کردن)؛ در غیر این صورت شرح فارسی اختلاف</returns>
        public static string? Parity(IEnumerable<SepidzItemSaleRow> items, IEnumerable<SepidzItemChannelSale> channelRows)
        {
            var valid = items.Where(i => i.Number > 0).ToList();
            var rows = channelRows.ToList();
            decimal iq = valid.Sum(i => i.Quantity), inet = valid.Sum(i => i.Net);
            decimal cq = rows.Sum(c => c.Quantity), cnet = rows.Sum(c => c.NetSales);
            if (Math.Abs(iq - cq) <= QuantityTolerance && Math.Abs(inet - cnet) <= NetTolerance) return null;
            return "مقدار " + N(cq) + " در برابر " + N(iq) + "، فروش خالص " + N(cnet) + " در برابر " + N(inet);
        }

        private static string N(decimal d) => d.ToString("#,##0.###", CultureInfo.InvariantCulture);

        private static string Trim(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }
    }

    // ---------------- گزارش و تنظیم ----------------

    public class SepidzChannelMapRow
    {
        public string Title { get; set; } = string.Empty;
        public List<int> Channels { get; set; } = new();
        public string ChannelLabel { get; set; } = string.Empty;
        /// <summary>در تنظیم ذخیره‌شده (یا پیش‌فرض) هست</summary>
        public bool Configured { get; set; }
        /// <summary>در داده‌ی دریافت‌شده دیده شده است</summary>
        public bool Seen { get; set; }
        public string? LastSeen { get; set; }
    }

    public class SepidzChannelMapDto
    {
        public List<SepidzChannelMapRow> Methods { get; set; } = new();
        public List<SepidzChannelOption> Channels { get; set; } = new();
        /// <summary>پیش‌فرض‌ها به کار می‌روند (ذخیره نشده یا ذخیره‌شده نامعتبر)</summary>
        public bool IsDefault { get; set; }
        /// <summary>ردیف ذخیره‌شده هست ولی خراب یا نامعتبر است</summary>
        public bool StoredInvalid { get; set; }
        public string? Notice { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string UpdatedBy { get; set; } = string.Empty;
    }

    public class SepidzChannelOption
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public class ChannelSalesQuery
    {
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        /// <summary>شعبه‌ی اپ؛ null = همه‌ی شعب نگاشت‌شده</summary>
        public int? BranchId { get; set; }
    }

    public class ChannelSalesItem
    {
        public long ItemNumber { get; set; }
        public string GoodsCode { get; set; } = string.Empty;
        public string ItemTitle { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal GrossTotal { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal NetSales { get; set; }
    }

    public class ChannelSalesMethod
    {
        public string Title { get; set; } = string.Empty;
        public List<int> Channels { get; set; } = new();
        public string ChannelLabel { get; set; } = string.Empty;
        public bool Unknown { get; set; }
        public decimal Quantity { get; set; }
        public decimal GrossTotal { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTax { get; set; }
        public decimal TotalService { get; set; }
        public decimal NetSales { get; set; }
        public List<ChannelSalesItem> Items { get; set; } = new();
    }

    /// <summary>جمع روش‌های فروشی که مجموعه‌ی کانال ERP یکسان دارند (مثلاً «مشترکین + سازمانی»)؛ بدون شمارش دوباره.</summary>
    public class ChannelSalesGroup
    {
        public List<int> Channels { get; set; } = new();
        public string Label { get; set; } = string.Empty;
        public List<string> Methods { get; set; } = new();
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
    }

    public class ChannelSalesReport
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public List<ChannelSalesGroup> Groups { get; set; } = new();
        public List<ChannelSalesMethod> Methods { get; set; } = new();
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>همان دامنه از «خلاصه فروش به تفکیک کالا» (SepidzItemSales) برای تطبیق</summary>
        public decimal ItemSalesQuantity { get; set; }
        public decimal ItemSalesNet { get; set; }
        /// <summary>روزهایی که فروش کالا دارند ولی فروش کانال ندارند (yyyy-MM-dd)</summary>
        public List<string> MissingChannelDays { get; set; } = new();
        public List<FoodCostBranchOptionDto> BranchOptions { get; set; } = new();
    }

    public class FoodCostBranchOptionDto
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public interface ISepidzChannelSalesService
    {
        Task<SepidzChannelMapConfig> GetMapAsync(CancellationToken ct = default);
        Task<SepidzChannelMapDto> GetMapForUiAsync(CancellationToken ct = default);
        /// <returns>پیام خطا یا null</returns>
        Task<string?> SaveMapAsync(SepidzChannelMapConfig config, string by, CancellationToken ct = default);
        Task<(ChannelSalesReport? Report, string? Error)> ReportAsync(ChannelSalesQuery q, CancellationToken ct = default);
    }

    /// <summary>«فروش کالا به تفکیک کانال» (فقط دیتابیس اپ) و تنظیم نگاشت روش فروش سپیدز → کانال ERP.</summary>
    public class SepidzChannelSalesService : ISepidzChannelSalesService
    {
        public const int MaxReportDays = 366;
        public const string InvalidStoredMessage = "نگاشت ذخیره‌شده نامعتبر بود؛ پیش‌فرض‌ها نمایش داده می‌شوند";

        private static readonly JsonSerializerOptions StoreJson = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private static readonly JsonSerializerOptions ReadJson = new() { PropertyNameCaseInsensitive = true };

        private readonly AppDbContext _db;
        private readonly ILogger<SepidzChannelSalesService>? _logger;

        public SepidzChannelSalesService(AppDbContext db, ILogger<SepidzChannelSalesService>? logger = null)
        {
            _db = db;
            _logger = logger;
        }

        public async Task<SepidzChannelMapConfig> GetMapAsync(CancellationToken ct = default)
        {
            var row = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SepidzChannelMapConfig.SettingKey, ct);
            return Load(row) ?? SepidzChannelMapConfig.Defaults();
        }

        /// <summary>ردیف ذخیره‌شده → نگاشت؛ نبود = null، خراب یا نامعتبر = null با لاگ هشدار</summary>
        private SepidzChannelMapConfig? Load(AppSetting? row)
        {
            if (row == null) return null;
            var c = Parse(row.Value);
            if (c == null) _logger?.LogWarning("تنظیم {Key} نامعتبر است؛ پیش‌فرض‌های نگاشت کانال به کار می‌روند.", SepidzChannelMapConfig.SettingKey);
            return c;
        }

        /// <summary>JSON ذخیره‌شده (نام فیلدها بدون حساسیت به حروف؛ Channels تهی = خالی)؛ خراب یا نامعتبر = null</summary>
        internal static SepidzChannelMapConfig? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var c = JsonSerializer.Deserialize<SepidzChannelMapConfig>(json, ReadJson);
                if (c?.Methods != null)
                    foreach (var m in c.Methods) if (m != null) m.Channels ??= new List<int>();
                return SepidzChannelMapConfig.Validate(c) == null ? c : null;
            }
            catch (JsonException) { return null; }
        }

        public async Task<SepidzChannelMapDto> GetMapForUiAsync(CancellationToken ct = default)
        {
            var row = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SepidzChannelMapConfig.SettingKey, ct);
            var parsed = Load(row);
            var config = parsed ?? SepidzChannelMapConfig.Defaults();
            var seen = await _db.SepidzItemChannelSales.AsNoTracking()
                .GroupBy(s => s.SaleMethodTitle)
                .Select(g => new { Title = g.Key, Last = g.Max(x => x.SaleDate) })
                .ToListAsync(ct);
            var list = config.Methods.Select(m => new SepidzChannelMapRow
            {
                Title = m.Title.Trim(),
                Channels = (m.Channels ?? new List<int>()).Distinct().OrderBy(x => x).ToList(),
                ChannelLabel = ErpSalesChannels.Label(m.Channels ?? new List<int>()),
                Configured = true
            }).ToList();
            foreach (var s in seen)
            {
                if (s.Title == SepidzItemChannelSale.UnknownMethod) continue;
                var n = SepidzChannelAggregation.MethodKey(s.Title);
                var r = list.FirstOrDefault(x => SepidzChannelAggregation.MethodKey(x.Title) == n);
                if (r == null)
                {
                    // روش فروش جدید: تا نگاشت نشود «بدون کانال»
                    r = new SepidzChannelMapRow { Title = s.Title, ChannelLabel = ErpSalesChannels.NoChannelLabel };
                    list.Add(r);
                }
                r.Seen = true;
                var last = s.Last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (r.LastSeen == null || string.CompareOrdinal(last, r.LastSeen) > 0) r.LastSeen = last;
            }
            var invalid = row != null && parsed == null;
            return new SepidzChannelMapDto
            {
                Methods = list,
                Channels = ErpSalesChannels.Titles.Select(kv => new SepidzChannelOption { Id = kv.Key, Title = kv.Value }).ToList(),
                IsDefault = parsed == null,
                StoredInvalid = invalid,
                Notice = invalid ? InvalidStoredMessage : null,
                UpdatedAt = row?.UpdatedAt,
                UpdatedBy = row?.UpdatedBy ?? ""
            };
        }

        public async Task<string?> SaveMapAsync(SepidzChannelMapConfig config, string by, CancellationToken ct = default)
        {
            if (config?.Methods != null)
                foreach (var m in config.Methods) if (m != null) m.Channels ??= new List<int>();
            var err = SepidzChannelMapConfig.Validate(config);
            if (err != null) return err;
            var clean = new SepidzChannelMapConfig
            {
                Methods = config!.Methods.Select(m => new SepidzChannelMapEntry
                {
                    Title = m.Title.Trim(),
                    Channels = m.Channels.Distinct().OrderBy(x => x).ToList()
                }).ToList()
            };
            var json = JsonSerializer.Serialize(clean, StoreJson);
            for (var attempt = 0; ; attempt++)
            {
                var row = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == SepidzChannelMapConfig.SettingKey, ct);
                var now = DateTime.UtcNow;
                if (row == null) _db.AppSettings.Add(new AppSetting { Key = SepidzChannelMapConfig.SettingKey, Value = json, UpdatedAt = now, UpdatedBy = by });
                else if (row.Value != json) { row.Value = json; row.UpdatedAt = now; row.UpdatedBy = by; }
                try
                {
                    await _db.SaveChangesAsync(ct);
                    return null;
                }
                catch (DbUpdateException) when (attempt == 0)
                {
                    // اولین ذخیره‌ی هم‌زمان: ردیف را دیگری ساخت؛ دوباره بخوان و به‌روز کن
                    _db.ChangeTracker.Clear();
                }
            }
        }

        public async Task<(ChannelSalesReport? Report, string? Error)> ReportAsync(ChannelSalesQuery q, CancellationToken ct = default)
        {
            if (q.From > q.To) return (null, "«از تاریخ» بعد از «تا تاریخ» است.");
            if (q.To.DayNumber - q.From.DayNumber + 1 > MaxReportDays) return (null, "حداکثر " + MaxReportDays + " روز در هر گزارش.");

            var branchMap = await _db.SepidzBranchMaps.AsNoTracking()
                .Where(m => !m.Ignored && m.BranchId != null)
                .ToDictionaryAsync(m => m.SepidzBranchId, m => m.BranchId!.Value, ct);
            var appBranches = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
            var sepidzIds = branchMap.Where(kv => q.BranchId == null || kv.Value == q.BranchId).Select(kv => kv.Key).ToList();

            var channel = _db.SepidzItemChannelSales.AsNoTracking()
                .Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To && sepidzIds.Contains(s.SepidzBranchId));
            var itemSales = _db.SepidzItemSales.AsNoTracking()
                .Where(s => s.SaleDate >= q.From && s.SaleDate <= q.To && sepidzIds.Contains(s.SepidzBranchId));

            // جمع‌ها در SQL: کالا × روش فروش (چند هزار ردیف در بدترین حالت)، نه همه‌ی ردیف‌های روزانه
            var perItem = await channel
                .GroupBy(s => new { s.SaleMethodTitle, s.ItemNumber })
                .Select(g => new
                {
                    g.Key.SaleMethodTitle, g.Key.ItemNumber,
                    ItemTitle = g.Max(x => x.ItemTitle), GoodsCode = g.Max(x => x.GoodsCode),
                    Quantity = g.Sum(x => x.Quantity), GrossTotal = g.Sum(x => x.GrossTotal), TotalDiscount = g.Sum(x => x.TotalDiscount),
                    TotalTax = g.Sum(x => x.TotalTax), TotalService = g.Sum(x => x.TotalService), NetSales = g.Sum(x => x.NetSales)
                })
                .ToListAsync(ct);
            var itemTotals = await itemSales.GroupBy(s => 1)
                .Select(g => new { Quantity = g.Sum(x => x.Quantity), NetSales = g.Sum(x => x.NetSales) })
                .FirstOrDefaultAsync(ct);
            // روزهای ناقص به تفکیک (روز، شعبه)
            var itemDays = await itemSales.Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct);
            var channelDays = (await channel.Select(s => new { s.SaleDate, s.SepidzBranchId }).Distinct().ToListAsync(ct))
                .Select(x => (x.SaleDate, x.SepidzBranchId)).ToHashSet();
            var config = await GetMapAsync(ct);

            var report = new ChannelSalesReport
            {
                From = Iso(q.From), To = Iso(q.To), BranchId = q.BranchId,
                Quantity = perItem.Sum(r => r.Quantity), NetSales = perItem.Sum(r => r.NetSales),
                ItemSalesQuantity = itemTotals?.Quantity ?? 0, ItemSalesNet = itemTotals?.NetSales ?? 0,
                MissingChannelDays = itemDays.Where(x => !channelDays.Contains((x.SaleDate, x.SepidzBranchId)))
                    .Select(x => x.SaleDate).Distinct().OrderBy(d => d).Select(Iso).ToList(),
                BranchOptions = branchMap.Values.Distinct()
                    .Select(id => new FoodCostBranchOptionDto { Id = id, Title = appBranches.TryGetValue(id, out var t) ? t : "#" + id })
                    .OrderBy(o => o.Title, StringComparer.Ordinal).ToList()
            };

            // یک روش فروش با املاهای مختلف در روزهای مختلف = یک ردیف (کلید نرمال‌شده، عنوانِ املای پرفروش‌تر)
            foreach (var g in perItem.GroupBy(r => SepidzChannelAggregation.MethodKey(r.SaleMethodTitle)))
            {
                var title = g.GroupBy(x => x.SaleMethodTitle).OrderByDescending(x => x.Sum(y => y.Quantity)).First().Key;
                var unknown = title == SepidzItemChannelSale.UnknownMethod;
                var ch = unknown ? new List<int>() : config.ChannelsOf(title);
                report.Methods.Add(new ChannelSalesMethod
                {
                    Title = title, Channels = ch, ChannelLabel = ErpSalesChannels.Label(ch), Unknown = unknown,
                    Quantity = g.Sum(x => x.Quantity), GrossTotal = g.Sum(x => x.GrossTotal), TotalDiscount = g.Sum(x => x.TotalDiscount),
                    TotalTax = g.Sum(x => x.TotalTax), TotalService = g.Sum(x => x.TotalService), NetSales = g.Sum(x => x.NetSales),
                    Items = g.GroupBy(x => x.ItemNumber).Select(ig => new ChannelSalesItem
                    {
                        ItemNumber = ig.Key, GoodsCode = ig.First().GoodsCode, ItemTitle = ig.First().ItemTitle,
                        Quantity = ig.Sum(x => x.Quantity), GrossTotal = ig.Sum(x => x.GrossTotal),
                        TotalDiscount = ig.Sum(x => x.TotalDiscount), NetSales = ig.Sum(x => x.NetSales)
                    }).OrderByDescending(i => i.NetSales).ThenBy(i => i.ItemNumber).ToList()
                });
            }
            report.Methods = report.Methods.OrderBy(m => m.Channels.Count == 0 ? 1 : 0).ThenBy(m => m.Channels.FirstOrDefault())
                .ThenByDescending(m => m.NetSales).ToList();
            report.Groups = report.Methods.GroupBy(m => string.Join(",", m.Channels))
                .Select(g => new ChannelSalesGroup
                {
                    Channels = g.First().Channels, Label = g.First().ChannelLabel, Methods = g.Select(m => m.Title).ToList(),
                    Quantity = g.Sum(m => m.Quantity), NetSales = g.Sum(m => m.NetSales)
                })
                .OrderBy(g => g.Channels.Count == 0 ? 1 : 0).ThenBy(g => g.Channels.FirstOrDefault()).ToList();
            return (report, null);
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
