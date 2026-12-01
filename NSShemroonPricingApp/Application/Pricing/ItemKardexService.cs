using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>خطای کاردکس قیمت کالا با پیام فارسی و کد HTTP.</summary>
    public class KardexException : Exception
    {
        public int StatusCode { get; }
        public KardexException(string message, int statusCode = 400) : base(message) => StatusCode = statusCode;
    }

    /// <summary>یک گزینه‌ی انتخاب‌گر کالا.</summary>
    public sealed class KardexItem
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>raw / semi / final</summary>
        public string Kind { get; set; } = ProductKinds.Raw;
        public string Unit { get; set; } = string.Empty;
    }

    public sealed class KardexItemsResult
    {
        public List<KardexItem> Items { get; set; } = new();
        public DateOnly? SnapshotDate { get; set; }
        /// <summary>موجودی انبار مبنا خوانده نشد؛ فقط کالاهای آخرین قیمت ذخیره‌شده آمدند</summary>
        public bool StockUnavailable { get; set; }
    }

    /// <summary>ردیف «ریز اسناد»: یک گردش.</summary>
    public sealed class KardexDetailRow
    {
        public DateOnly Date { get; set; }
        public string Purpose { get; set; } = string.Empty;
        public string? ReferenceNo { get; set; }
        public decimal InQty { get; set; }
        public decimal OutQty { get; set; }
        public decimal? UnitCost { get; set; }
        /// <summary>کد منبع نرخ (AppCostSource)</summary>
        public string CostSource { get; set; } = string.Empty;
        public string CostSourceLabel { get; set; } = string.Empty;
        public decimal ValueIn { get; set; }
        public decimal ValueOut { get; set; }
        public decimal Qty { get; set; }
        public decimal Value { get; set; }
        public decimal? Avg { get; set; }
        public bool Rebase { get; set; }
        public List<string> Warnings { get; set; } = new();
    }

    /// <summary>مانده‌ی منتقل‌شده به ابتدای بازه (همه‌ی گردش‌های پیش از «از تاریخ»).</summary>
    public sealed class KardexOpening
    {
        public DateOnly Date { get; set; }
        public decimal Qty { get; set; }
        public decimal Value { get; set; }
        public decimal? Avg { get; set; }
        /// <summary>تعداد گردش‌های پیش از بازه که در این ردیف جمع شدند</summary>
        public int Movements { get; set; }
    }

    /// <summary>ردیف «خلاصه‌ی روزانه»: یک روز دارای گردش.</summary>
    public sealed class KardexDailyRow
    {
        public DateOnly Date { get; set; }
        public decimal OpeningQty { get; set; }
        public decimal OpeningValue { get; set; }
        public decimal InQty { get; set; }
        public decimal InValue { get; set; }
        public decimal OutQty { get; set; }
        public decimal OutValue { get; set; }
        public decimal ClosingQty { get; set; }
        public decimal ClosingValue { get; set; }
        /// <summary>میانگین متحرک پایان روز</summary>
        public decimal? Avg { get; set; }
        /// <summary>آخرین فی خرید تأییدشده تا همان روز</summary>
        public decimal? LastPrice { get; set; }
        public int Movements { get; set; }
        public List<string> Warnings { get; set; } = new();
    }

    /// <summary>کاردکس قیمت یک کالای خام (یا قیمت‌های ذخیره‌شده‌اش وقتی منبع قیمت ERP است).</summary>
    public sealed class RawKardex
    {
        /// <summary>app = ردیابی از گردش‌ها؛ erp = فقط قیمت‌های ذخیره‌شده</summary>
        public string Mode { get; set; } = PriceSources.App;
        public string? Notice { get; set; }
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = ProductKinds.Raw;
        public string Unit { get; set; } = string.Empty;
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;
        /// <summary>کالای BOM‌دار با گردش خودش در انبار مبنا: ردیف‌ها همان پیمایش میانگین خود کالاست (آخرین قیمت = BOM × آخرین قیمت اجزا)</summary>
        public bool OwnWalk { get; set; }

        public KardexOpening? Opening { get; set; }
        public List<KardexDetailRow> Rows { get; set; } = new();
        public List<KardexDailyRow> Daily { get; set; } = new();

        public decimal? ClosingQty { get; set; }
        /// <summary>میانگین موتور در پایان بازه (= میانگین آخرین ردیف)</summary>
        public decimal? ClosingAvg { get; set; }
        public decimal? LastPrice { get; set; }
        public int Movements { get; set; }
        public List<string> Warnings { get; set; } = new();
        /// <summary>دلیل خالی بودن (قلم موجودی نیست، گردش خوانده نشد، گردشی نیست)</summary>
        public string? EmptyReason { get; set; }

        /// <summary>فقط حالت erp: قیمت‌های ذخیره‌شده‌ی روزانه</summary>
        public List<BomKardexDay>? Saved { get; set; }
    }

    /// <summary>یک خط درخت BOM یک روز با سهم از جمع هم‌سطح‌ها.</summary>
    public sealed class BomTreeLine
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public decimal Qty { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal? UnitLast { get; set; }
        public decimal? LineLast { get; set; }
        public decimal? ShareLast { get; set; }
        public decimal? UnitAvg { get; set; }
        public decimal? LineAvg { get; set; }
        public decimal? ShareAvg { get; set; }
        public bool IncompleteLast { get; set; }
        public bool IncompleteAvg { get; set; }
        public List<string> Warnings { get; set; } = new();
        public List<BomTreeLine> Children { get; set; } = new();
        /// <summary>میانگین این خط از گردش خود کالاست (CostNode.AvgFromOwnWalk)؛ false در JSON نوشته نمی‌شود</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool AvgFromOwnWalk { get; set; }
    }

    public sealed class BomTree
    {
        public List<BomTreeLine> Lines { get; set; } = new();
        /// <summary>جمع خطوط سطح اول (به ازای واحد پایه‌ی کالا، گرد نشده)</summary>
        public decimal? TotalLast { get; set; }
        public decimal? TotalAvg { get; set; }
        /// <summary>اگر ≠ ۱: خطوط سطح اول بر ضریب واحد PFA تقسیم شدند تا به ازای واحد پایه باشند (همان UnitBasis)</summary>
        public decimal UnitFactor { get; set; } = 1m;
        /// <summary>قیمت ذخیره‌شده − جمع خطوط (گرد کردن ریال یا اجزای ناقص)؛ null = بدون اختلاف</summary>
        public decimal? GapLast { get; set; }
        public decimal? GapAvg { get; set; }
        /// <summary>میانگین ریشه از گردش خود کالاست (CostNode.AvgFromOwnWalk ریشه)؛ false در JSON نوشته نمی‌شود</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public bool AvgFromOwnWalk { get; set; }
    }

    /// <summary>یک روز ذخیره‌شده‌ی قیمت.</summary>
    public sealed class BomKardexDay
    {
        public int ItemId { get; set; }
        public DateOnly Date { get; set; }
        public string Source { get; set; } = string.Empty;
        public decimal? LastPrice { get; set; }
        public decimal? AvgPrice { get; set; }
        /// <summary>٪ تغییر نسبت به روز ذخیره‌شده‌ی قبلی</summary>
        public decimal? ChangeLast { get; set; }
        public decimal? ChangeAvg { get; set; }
        public bool IncompleteLast { get; set; }
        public bool IncompleteAvg { get; set; }
        public List<string> Warnings { get; set; } = new();
        public BomTree? Tree { get; set; }
    }

    public sealed class BomKardex
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public List<BomKardexDay> Days { get; set; } = new();
        public string? EmptyReason { get; set; }
    }

    public interface IItemKardexService
    {
        Task<KardexItemsResult> ItemsAsync(string? q, CancellationToken ct = default);
        Task<RawKardex> RawAsync(int pfaId, DateOnly from, DateOnly to, CancellationToken ct = default);
        Task<BomKardex> BomAsync(int pfaId, DateOnly from, DateOnly to, bool withTrees = true, CancellationToken ct = default);
    }

    /// <summary>
    /// «کاردکس قیمت کالا»: ردیابی میانگین متحرک یک ماده‌ی خام (یا کالای BOM‌دارِ موجود در انبار مبنا، با «بهای BOM روز») از گردش‌های ERP
    /// و کش فاکتورها (همان پیمایش موتور، چیزی ذخیره نمی‌شود) و سری روزانه‌ی قیمت‌های ذخیره‌شده‌ی کالاهای BOM‌دار با درخت هزینه‌ی هر روز. ERP فقط خوانده می‌شود؛ هر درخواست یک کالا.
    /// </summary>
    public class ItemKardexService : IItemKardexService
    {
        /// <summary>کش فاکتورها در این فاصله دوباره از ERP تازه نمی‌شود (ریز اسناد + اکسل پشت هم).</summary>
        internal static readonly TimeSpan InvoiceRefreshInterval = TimeSpan.FromMinutes(3);
        private static DateTime _lastInvoiceRefreshUtc = DateTime.MinValue;

        public const int MaxRangeDays = 366;
        public const string BomItemNotice = "این کالا در ERP نیمه‌ساخته/نهایی است؛ قیمت‌گذاری روز قیمتش را از BOM می‌سازد، نه از این گردش‌ها. قیمت‌های ذخیره‌شده و درخت BOM را ببینید.";
        public const string OwnWalkNotice = "این کالا BOM دارد و در انبار مبنا گردش دارد؛ میانگین متحرکش از گردش خودش ساخته می‌شود: اولین انبارگردانی با فی ایمپورت‌شده، تولید/انتقال با «بهای BOM روز» (میانگین اجزا در پایان همان روز). قیمت‌های ذخیره‌شده و درخت BOM در نمای «روزهای ذخیره‌شده (BOM)».";
        public const string ErpModeNotice ="منبع قیمت در تنظیمات «ERP» است؛ ریز گردش و میانگین متحرک فقط در منبع «محاسبه داخل اپ» ساخته می‌شود. قیمت‌های ذخیره‌شده‌ی روزانه نمایش داده می‌شوند.";

        private readonly AppDbContext _db;
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _factory;
        private readonly IPurchaseInvoiceCacheService _invoices;
        private readonly IOpeningBalanceStore _openings;

        public ItemKardexService(AppDbContext db, ISettingsService settings, IErpClientFactory factory,
            IPurchaseInvoiceCacheService invoices, IOpeningBalanceStore openings)
        {
            _db = db;
            _settings = settings;
            _factory = factory;
            _invoices = invoices;
            _openings = openings;
        }

        // ------------------------------------------------------------------ picker

        public async Task<KardexItemsResult> ItemsAsync(string? q, CancellationToken ct = default)
        {
            var result = new KardexItemsResult();
            var latest = await _db.PriceSnapshots.AsNoTracking()
                .OrderByDescending(s => s.PriceDate)
                .Select(s => new { s.Id, s.PriceDate })
                .FirstOrDefaultAsync(ct);
            var items = new Dictionary<int, KardexItem>();
            if (latest != null)
            {
                result.SnapshotDate = latest.PriceDate;
                var rows = await _db.PriceSnapshotItems.AsNoTracking()
                    .Where(i => i.PriceSnapshotId == latest.Id)
                    .Select(i => new { i.PfaId, i.Code, i.Title, i.Kind, i.Unit })
                    .ToListAsync(ct);
                foreach (var r in rows)
                    items.TryAdd(r.PfaId, new KardexItem { PfaId = r.PfaId, Code = r.Code, Title = r.Title, Kind = r.Kind, Unit = r.Unit });
            }

            // مواد اولیه‌ی فعال انبار مبنا که در آخرین قیمت ذخیره‌شده نیستند (کاتالوگ فقط برای کد این اقلام خوانده می‌شود)
            var s = await _settings.GetAsync(ct);
            var connection = _settings.GetConnection(s);
            if (s.ReferenceFacilityId is not int facilityId || connection == null)
            {
                result.StockUnavailable = true;
            }
            else
            {
                try
                {
                    var reader = _factory.CreateReader(connection);
                    var stock = await reader.GetInventoryItemsAsync(facilityId, TehranTime.Today(), ct);
                    if (stock == null) result.StockUnavailable = true;
                    else
                    {
                        var fresh = stock.Where(i => i.IsActive && i.PfaId is > 0 && (i.FacilityId == null || i.FacilityId == facilityId) && !items.ContainsKey(i.PfaId!.Value)).ToList();
                        // قلم موجودی کد ندارد: کد از کاتالوگ PFA/کالا (همان قاعده‌ی موتور: کد PFA، وگرنه کد کالا)؛ خطا فقط کد را خالی می‌گذارد
                        var codes = fresh.Count > 0 ? await CodesAsync(reader, ct) : new Dictionary<int, string>();
                        foreach (var it in fresh)
                        {
                            items.TryAdd(it.PfaId!.Value, new KardexItem
                            {
                                PfaId = it.PfaId!.Value,
                                Code = codes.TryGetValue(it.PfaId!.Value, out var code) ? code : string.Empty,
                                Title = it.PfaTitle ?? it.ProductTitle ?? ("#" + it.PfaId),
                                Kind = ProductKinds.Raw,
                                Unit = it.UnitTitle ?? string.Empty
                            });
                        }
                    }
                }
                catch (Exception ex) when (IsErpFailure(ex, ct))
                {
                    result.StockUnavailable = true;
                }
            }

            var term = Normalize(q);
            result.Items = items.Values
                .Where(i => term.Length == 0 || Normalize(i.Title).Contains(term) || Normalize(i.Code).Contains(term))
                .OrderBy(i => i.Kind == ProductKinds.Semi ? 0 : i.Kind == ProductKinds.Raw ? 2 : 1)
                .ThenBy(i => i.Code, StringComparer.Ordinal)
                .ThenBy(i => i.Title, StringComparer.Ordinal)
                .ToList();
            return result;
        }

        private static async Task<Dictionary<int, string>> CodesAsync(IErpReader reader, CancellationToken ct)
        {
            try
            {
                var productsTask = reader.GetProductsAsync(ct);
                var pfasTask = reader.GetPfasAsync(ct);
                await Task.WhenAll(productsTask, pfasTask);
                var productCodes = productsTask.Result.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Code);
                return pfasTask.Result.GroupBy(p => p.Id).ToDictionary(g => g.Key,
                    g => g.First().Code ?? (productCodes.TryGetValue(g.First().ProductId, out var c) ? c : null) ?? string.Empty);
            }
            catch (Exception ex) when (IsErpFailure(ex, ct))
            {
                return new Dictionary<int, string>();
            }
        }

        private static string Normalize(string? s) => (s ?? string.Empty).Trim().Replace('ي', 'ی').Replace('ك', 'ک').ToLowerInvariant();

        // ------------------------------------------------------------------ raw

        public async Task<RawKardex> RawAsync(int pfaId, DateOnly from, DateOnly to, CancellationToken ct = default)
        {
            ValidateRange(from, to);
            var s = await _settings.GetAsync(ct);
            var source = PriceSources.IsValid(s.PriceSource) ? s.PriceSource : PriceSources.App;

            if (source == PriceSources.Erp)
            {
                var saved = await BomAsync(pfaId, from, to, false, ct);
                return new RawKardex
                {
                    Mode = PriceSources.Erp,
                    Notice = ErpModeNotice,
                    PfaId = pfaId,
                    Code = saved.Code,
                    Title = saved.Title,
                    Kind = string.IsNullOrEmpty(saved.Kind) ? ProductKinds.Raw : saved.Kind,
                    Unit = saved.Unit,
                    From = from,
                    To = to,
                    FacilityTitle = s.ReferenceFacilityTitle,
                    Saved = saved.Days,
                    EmptyReason = saved.EmptyReason
                };
            }

            if (s.ReferenceFacilityId == null)
                throw new KardexException("انبار مبنا در «تنظیمات و اتصال» انتخاب نشده است.");
            var connection = _settings.GetConnection(s)
                ?? throw new KardexException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).");

            try
            {
                var reader = _factory.CreateReader(connection);
                var (index, invoiceWarnings) = await InvoiceIndexAsync(reader, ct);
                var fees = await _openings.LoadFeesAsync(s.ReferenceFacilityId.Value, ct);
                var kardex = await TraceAsync(reader, s, index, fees, pfaId, from, to, ct);
                kardex.Warnings.AddRange(invoiceWarnings.Where(w => !kardex.Warnings.Contains(w)));
                return kardex;
            }
            catch (PricingException ex)
            {
                // «کالا پیدا نشد» خودش KardexException 404 است؛ بقیه‌ی خطاهای کسب‌وکاری 400
                throw new KardexException(ex.Message, 400);
            }
            catch (Exception ex) when (IsErpFailure(ex, ct))
            {
                throw new KardexException(ErpMessage(ex), 502);
            }
        }

        /// <summary>خطای ERP (پاسخ خطا، شبکه، یا timeout که از لغو درخواست کاربر نیست).</summary>
        internal static bool IsErpFailure(Exception ex, CancellationToken ct)
            => ex is ErpException or HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested);

        internal static string ErpMessage(Exception ex)
            => ex is OperationCanceledException ? "ERP در زمان مقرر پاسخ نداد؛ کمی بعد دوباره تلاش کنید." : PricingRunService.DescribeError(ex);

        private static readonly SemaphoreSlim InvoiceRefreshGate = new(1, 1);
        private static List<string> _lastInvoiceWarnings = new();

        /// <summary>
        /// کش فاکتورهای خرید: مثل محاسبه‌ی قیمت تازه می‌شود، ولی حداکثر هر InvoiceRefreshInterval یک‌بار (هم‌زمانی با قفل؛
        /// هشدارهای آخرین تازه‌سازی در مسیر بدون تازه‌سازی هم برمی‌گردند).
        /// </summary>
        private async Task<(PurchaseInvoiceIndex Index, List<string> Warnings)> InvoiceIndexAsync(IErpReader reader, CancellationToken ct)
        {
            await InvoiceRefreshGate.WaitAsync(ct);
            try
            {
                if (DateTime.UtcNow - _lastInvoiceRefreshUtc < InvoiceRefreshInterval)
                    return (await _invoices.LoadIndexAsync(ct), _lastInvoiceWarnings.ToList());

                var warnings = new List<string>();
                PurchaseInvoiceIndex index;
                try
                {
                    var refreshed = await _invoices.RefreshAsync(reader, null, ct);
                    index = refreshed.Index;
                    if (refreshed.ListUnavailable) warnings.Add(PricingWarnings.InvoiceListUnavailable);
                    if (refreshed.Failed > 0) warnings.Add(PricingWarnings.InvoicesUnreadable(refreshed.Failed));
                    if (!refreshed.ListUnavailable)
                    {
                        _lastInvoiceRefreshUtc = DateTime.UtcNow;
                        _lastInvoiceWarnings = warnings.ToList();
                    }
                }
                catch (DbUpdateException)
                {
                    // تازه‌سازی هم‌زمان (مثلاً محاسبه‌ی قیمت) همان فاکتورها را نوشت: کش فعلی معتبر است
                    index = await _invoices.LoadIndexAsync(ct);
                }
                return (index, warnings);
            }
            finally
            {
                InvoiceRefreshGate.Release();
            }
        }

        /// <summary>ردیابی با همان گزینه‌های موتور در PricingRunService (منبع App، تاریخ مبنا = پایان بازه).</summary>
        internal static async Task<RawKardex> TraceAsync(IErpReader reader, PricingSettings s, PurchaseInvoiceIndex index,
            IReadOnlyDictionary<int, decimal>? openingFees, int pfaId, DateOnly from, DateOnly to, CancellationToken ct)
        {
            var engine = new PricingEngine(reader, new PricingEngineOptions
            {
                PriceSource = PriceSources.App,
                Invoices = index,
                OpeningFees = openingFees,
                Date = to,
                Today = TehranTime.Today(),
                FacilityId = s.ReferenceFacilityId,
                TypeRaw = s.TypeRaw,
                TypeSemi = s.TypeSemi,
                TypeFinal = s.TypeFinal,
                MultiVariantRule = s.MultiVariantRule,
                MaxConcurrency = 6,
                ZeroCostCodes = ZeroCostCodeList.ToSet(s.ZeroCostCodes),
                BomExcludedCodes = ZeroCostCodeList.ToSet(s.BomExcludedCodes)
            });
            var trace = await engine.TraceRawAsync(pfaId, ct);
            var kardex = BuildRaw(trace, from, to);
            kardex.FacilityTitle = s.ReferenceFacilityTitle;
            return kardex;
        }

        public static string CostSourceLabel(AppCostSource source) => source switch
        {
            AppCostSource.LinkedInvoice => "فاکتور متصل",
            AppCostSource.LastPurchase => "آخرین خرید",
            AppCostSource.OpeningFee => "فی ایمپورت‌شده",
            AppCostSource.FirstPurchase => "اولین خرید",
            AppCostSource.CurrentAverage => "میانگین جاری",
            AppCostSource.BomCost => "بهای BOM روز",
            _ => "بدون نرخ"
        };

        /// <summary>
        /// ریز اسناد، خلاصه‌ی روزانه و ردیف مانده‌ی ابتدای بازه از گام‌های پیمایش (پیمایش از اولین گردش تا پایان بازه؛
        /// گام‌های پیش از «از تاریخ» در ردیف مانده جمع می‌شوند).
        /// </summary>
        internal static RawKardex BuildRaw(RawTrace trace, DateOnly from, DateOnly to)
        {
            var k = new RawKardex
            {
                Mode = PriceSources.App,
                PfaId = trace.PfaId,
                Code = trace.Code,
                Title = trace.Title,
                Kind = trace.Kind,
                Unit = trace.Unit,
                From = from,
                To = to,
                LastPrice = trace.LastPrice,
                ClosingAvg = trace.AvgPrice,
                OwnWalk = trace.OwnWalk
            };
            if (trace.Kind != ProductKinds.Raw || trace.BomWalk) k.Warnings.Add(trace.OwnWalk ? OwnWalkNotice : BomItemNotice);
            k.Warnings.AddRange(trace.Warnings.Distinct());
            BuildRows(k, trace, from, to);
            // هشدارهای تبدیل واحد آخرین قیمتِ روزهای خلاصه‌ی روزانه هم به trace.Warnings اضافه می‌شوند
            k.Warnings.AddRange(trace.Warnings.Distinct().Where(w => !k.Warnings.Contains(w)).ToList());
            return k;
        }

        private static void BuildRows(RawKardex k, RawTrace trace, DateOnly from, DateOnly to)
        {
            if (trace.NoInventoryItem) { k.EmptyReason = PricingWarnings.NoInventoryItem; return; }
            if (trace.TransactionsUnavailable) { k.EmptyReason = PricingWarnings.TransactionsUnavailable; return; }
            if (trace.InventoryItemId == null) { k.EmptyReason = trace.Warnings.FirstOrDefault() ?? PricingWarnings.NoMovements; return; }
            if (trace.Steps.Count == 0) { k.EmptyReason = PricingWarnings.NoMovements; return; }

            var before = trace.Steps.Where(x => x.Day < from).ToList();
            var last = before.LastOrDefault();
            k.Opening = new KardexOpening
            {
                Date = from,
                Qty = last?.QtyAfter ?? 0,
                Value = last?.AmountAfter ?? 0,
                Avg = last?.AvgAfter,
                Movements = before.Count
            };

            var inRange = trace.Steps.Where(x => x.Day >= from && x.Day <= to).ToList();
            k.Rows = inRange.Select(x => new KardexDetailRow
            {
                Date = x.Day,
                Purpose = x.Purpose.Length > 0 ? x.Purpose : (x.InQty > 0 ? "ورود" : "خروج"),
                ReferenceNo = x.ReferenceNo,
                InQty = x.InQty,
                OutQty = x.OutQty,
                UnitCost = x.UnitCost,
                CostSource = x.CostSource.ToString(),
                CostSourceLabel = CostSourceLabel(x.CostSource),
                ValueIn = x.ValueIn,
                ValueOut = x.ValueOut,
                Qty = x.QtyAfter,
                Value = x.AmountAfter,
                Avg = x.AvgAfter,
                Rebase = x.Rebase,
                Warnings = x.Warnings.Distinct().ToList()
            }).ToList();
            k.Movements = k.Rows.Count;

            decimal openQty = k.Opening.Qty, openValue = k.Opening.Value;
            foreach (var day in inRange.GroupBy(x => x.Day).OrderBy(g => g.Key))
            {
                var steps = day.ToList();
                var end = steps[^1];
                k.Daily.Add(new KardexDailyRow
                {
                    Date = day.Key,
                    OpeningQty = openQty,
                    OpeningValue = openValue,
                    InQty = steps.Sum(x => x.InQty),
                    InValue = steps.Sum(x => x.ValueIn),
                    OutQty = steps.Sum(x => x.OutQty),
                    OutValue = steps.Sum(x => x.ValueOut),
                    ClosingQty = end.QtyAfter,
                    ClosingValue = end.AmountAfter,
                    Avg = end.AvgAfter,
                    LastPrice = trace.LastFeeOnOrBefore(day.Key),
                    Movements = steps.Count,
                    Warnings = steps.SelectMany(x => x.Warnings).Distinct().ToList()
                });
                openQty = end.QtyAfter;
                openValue = end.AmountAfter;
            }

            k.ClosingQty = trace.Steps[^1].QtyAfter;
        }

        // ------------------------------------------------------------------ BOM (saved snapshots)

        public async Task<BomKardex> BomAsync(int pfaId, DateOnly from, DateOnly to, bool withTrees = true, CancellationToken ct = default)
        {
            ValidateRange(from, to);
            DateOnly start = from, end = to; // «from» داخل query syntax کلیدواژه است
            var rows = await (
                from i in _db.PriceSnapshotItems.AsNoTracking()
                join s in _db.PriceSnapshots.AsNoTracking() on i.PriceSnapshotId equals s.Id
                where i.PfaId == pfaId && s.PriceDate >= start && s.PriceDate <= end
                orderby s.PriceDate
                select new
                {
                    i.Id, s.PriceDate, s.Source, i.Code, i.Title, i.Kind, i.Unit, i.LastPrice, i.AvgPrice,
                    i.IncompleteLast, i.IncompleteAvg, i.Warnings, DetailJson = withTrees ? i.DetailJson : ""
                }).ToListAsync(ct);

            // روز ذخیره‌شده‌ی پیش از بازه (برای ٪ تغییر اولین ردیف) و مشخصات کالا اگر در بازه چیزی نیست
            var prev = await (
                from i in _db.PriceSnapshotItems.AsNoTracking()
                join s in _db.PriceSnapshots.AsNoTracking() on i.PriceSnapshotId equals s.Id
                where i.PfaId == pfaId && s.PriceDate < start
                orderby s.PriceDate descending
                select new { i.Code, i.Title, i.Kind, i.Unit, i.LastPrice, i.AvgPrice }).FirstOrDefaultAsync(ct);

            var head = rows.LastOrDefault();
            var k = new BomKardex
            {
                PfaId = pfaId,
                From = from,
                To = to,
                Code = head?.Code ?? prev?.Code ?? string.Empty,
                Title = head?.Title ?? prev?.Title ?? string.Empty,
                Kind = head?.Kind ?? prev?.Kind ?? string.Empty,
                Unit = head?.Unit ?? prev?.Unit ?? string.Empty
            };
            if (rows.Count == 0)
            {
                k.EmptyReason = "در این بازه برای این کالا قیمتی ذخیره نشده است.";
                return k;
            }

            decimal? prevLast = prev?.LastPrice, prevAvg = prev?.AvgPrice;
            foreach (var r in rows)
            {
                k.Days.Add(new BomKardexDay
                {
                    ItemId = r.Id,
                    Date = r.PriceDate,
                    Source = r.Source,
                    LastPrice = r.LastPrice,
                    AvgPrice = r.AvgPrice,
                    ChangeLast = Change(prevLast, r.LastPrice),
                    ChangeAvg = Change(prevAvg, r.AvgPrice),
                    IncompleteLast = r.IncompleteLast,
                    IncompleteAvg = r.IncompleteAvg,
                    Warnings = string.IsNullOrEmpty(r.Warnings) ? new List<string>() : r.Warnings.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList(),
                    Tree = withTrees ? BuildTree(r.DetailJson, r.LastPrice, r.AvgPrice) : null
                });
                prevLast = r.LastPrice;
                prevAvg = r.AvgPrice;
            }
            return k;
        }

        internal static decimal? Change(decimal? previous, decimal? current)
            => previous is > 0 && current.HasValue ? Math.Round((current.Value - previous.Value) / previous.Value * 100m, 2) : null;

        /// <summary>
        /// درخت هزینه‌ی ذخیره‌شده‌ی یک روز با سهم هر خط (حتی زیرشاخه‌ها) از بهای کل.
        /// خطوط BOM به ازای ۱ واحد PFA ذخیره شده‌اند و قیمت ریشه به ازای واحد پایه (÷ unitFactor). فقط اگر نسبت جمع خطوط به ریشه
        /// آشکارا ≠ ۱ است (انحراف نسبی &gt; ۱٪) ضریب واحد فرض و به عدد معقول نزدیک گرد می‌شود و خطوط سطح اول بر آن تقسیم می‌شوند؛
        /// وگرنه ضریب ۱ است و اختلاف واقعی (گرد کردن ریال، اجزای ناقص) جدا گزارش می‌شود.
        /// </summary>
        internal static BomTree? BuildTree(string? detailJson, decimal? savedLast = null, decimal? savedAvg = null)
        {
            if (string.IsNullOrWhiteSpace(detailJson)) return null;
            CostNode? root;
            try { root = JsonSerializer.Deserialize<CostNode>(detailJson, SnapshotService.DetailJsonOptions); }
            catch (JsonException) { return null; }
            if (root == null) return null;

            var children = root.Children ?? new List<CostNode>();
            var sumLast = children.Sum(c => c.LineLast ?? 0);
            var sumAvg = children.Sum(c => c.LineAvg ?? 0);
            decimal? ratio = null;
            if (sumLast > 0 && (root.LineLast ?? savedLast) is > 0 and var rl) ratio = sumLast / rl;
            else if (sumAvg > 0 && (root.LineAvg ?? savedAvg) is > 0 and var ra) ratio = sumAvg / ra;
            var factor = ratio is decimal r ? SnapFactor(r) : 1m;

            var lines = Lines(children, factor);
            var tree = new BomTree
            {
                Lines = lines,
                TotalLast = lines.Any(l => l.LineLast.HasValue) ? lines.Sum(l => l.LineLast ?? 0) : null,
                TotalAvg = lines.Any(l => l.LineAvg.HasValue) ? lines.Sum(l => l.LineAvg ?? 0) : null,
                UnitFactor = factor,
                AvgFromOwnWalk = root.AvgFromOwnWalk
            };
            Shares(lines, tree.TotalLast, tree.TotalAvg, tree.TotalLast, tree.TotalAvg);
            tree.GapLast = Gap(savedLast, tree.TotalLast);
            tree.GapAvg = Gap(savedAvg, tree.TotalAvg);
            return tree;
        }

        /// <summary>ضریب واحد از نسبت جمع خطوط به ریشه: انحراف ≤ ۱٪ = ۱؛ وگرنه نزدیک‌ترین عدد صحیح (یا ۱/عدد صحیح)، وگرنه نسبت گردشده.</summary>
        internal static decimal SnapFactor(decimal ratio)
        {
            if (ratio <= 0 || Math.Abs(ratio - 1m) <= 0.01m) return 1m;
            static bool Near(decimal x) => x >= 1 && Math.Abs(x - Math.Round(x)) <= 0.01m * x;
            if (Near(ratio)) return Math.Round(ratio);
            if (ratio < 1 && Near(1m / ratio)) return 1m / Math.Round(1m / ratio);
            return Math.Round(ratio, 4);
        }

        private static decimal? Gap(decimal? saved, decimal? total)
            => saved.HasValue && total.HasValue && Math.Abs(saved.Value - total.Value) >= 0.005m ? saved.Value - total.Value : null;

        /// <summary>سهم از بهای کل: سهم هر خط = (مبلغ خط ÷ جمع هم‌سطح‌ها) × سهم مبلغی والد در کل ÷ کل.</summary>
        private static void Shares(List<BomTreeLine> lines, decimal? parentLast, decimal? parentAvg, decimal? totalLast, decimal? totalAvg)
        {
            var sumLast = lines.Sum(l => l.LineLast ?? 0);
            var sumAvg = lines.Sum(l => l.LineAvg ?? 0);
            foreach (var l in lines)
            {
                decimal? cLast = sumLast > 0 && l.LineLast.HasValue && parentLast.HasValue ? l.LineLast.Value / sumLast * parentLast.Value : null;
                decimal? cAvg = sumAvg > 0 && l.LineAvg.HasValue && parentAvg.HasValue ? l.LineAvg.Value / sumAvg * parentAvg.Value : null;
                l.ShareLast = cLast.HasValue && totalLast is > 0 ? cLast.Value / totalLast.Value * 100m : null;
                l.ShareAvg = cAvg.HasValue && totalAvg is > 0 ? cAvg.Value / totalAvg.Value * 100m : null;
                Shares(l.Children, cLast, cAvg, totalLast, totalAvg);
            }
        }

        private static List<BomTreeLine> Lines(List<CostNode> nodes, decimal divisor)
        {
            var lines = nodes.Select(n => new BomTreeLine
            {
                Code = n.Code,
                Title = n.Title,
                Kind = n.Kind,
                Qty = n.Qty / divisor,
                UnitTitle = n.UnitTitle,
                UnitLast = n.UnitLast,
                LineLast = n.LineLast / divisor,
                UnitAvg = n.UnitAvg,
                LineAvg = n.LineAvg / divisor,
                IncompleteLast = n.IncompleteLast,
                IncompleteAvg = n.IncompleteAvg,
                Warnings = n.Warnings ?? new List<string>(),
                // زیرشاخه‌ها به ازای یک واحد همان نیمه‌ساخته‌اند (بدون تقسیم)
                Children = Lines(n.Children ?? new List<CostNode>(), 1m),
                AvgFromOwnWalk = n.AvgFromOwnWalk
            }).ToList();
            return lines;
        }

        // ------------------------------------------------------------------ range

        internal static void ValidateRange(DateOnly from, DateOnly to)
        {
            if (from > to) throw new KardexException("«از تاریخ» نباید بعد از «تا تاریخ» باشد.");
            if (to.DayNumber - from.DayNumber + 1 > MaxRangeDays)
                throw new KardexException("بازه‌ی کاردکس حداکثر یک سال است؛ بازه را کوچک‌تر کنید.");
        }

        private static readonly PersianCalendar Persian = new();

        /// <summary>اول و آخر ماه جلالیِ یک روز (پیش‌فرض بازه = ماه جاری).</summary>
        public static (DateOnly From, DateOnly To) JalaliMonth(DateOnly day)
        {
            var dt = day.ToDateTime(TimeOnly.MinValue);
            int y = Persian.GetYear(dt), m = Persian.GetMonth(dt);
            var first = DateOnly.FromDateTime(Persian.ToDateTime(y, m, 1, 0, 0, 0, 0));
            var last = first.AddDays(Persian.GetDaysInMonth(y, m) - 1);
            return (first, last);
        }
    }
}
