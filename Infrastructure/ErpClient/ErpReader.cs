using System.Globalization;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;

namespace NSShemroonPricingApp.Infrastructure.ErpClient
{
    /// <summary>
    /// خواننده‌ی تایپ‌شده‌ی ERP روی IErpClient (فقط GET).
    /// پاسخ‌های ERP به شکل {succeeded, result, error} هستند؛ اینجا باز می‌شوند.
    /// </summary>
    public class ErpReader : IErpReader
    {
        private const int PageSize = 500;
        private const int DefaultMaxPages = 200;

        /// <summary>سقف صفحه‌ها (فقط آزمون کمترش می‌کند)</summary>
        internal int MaxPages { get; init; } = DefaultMaxPages;

        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _truncated = new();

        /// <summary>مسیرهایی که به سقف صفحه رسیدند و ممکن است ناقص خوانده شده باشند</summary>
        public IReadOnlyCollection<string> TruncatedLists => _truncated.ToArray();

        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        private readonly IErpClient _client;

        public ErpReader(IErpClient client)
        {
            _client = client;
        }

        public Task<List<ErpProduct>> GetProductsAsync(CancellationToken ct = default)
            => GetPagedAsync<ErpProduct>("products", ct);

        public Task<List<ErpPfa>> GetPfasAsync(CancellationToken ct = default)
            => GetPagedAsync<ErpPfa>("product-feature-applicabilities", ct);

        public async Task<List<ErpBom>> GetBomsAsync(DateOnly date, CancellationToken ct = default)
        {
            var json = await _client.GetAsync("boms/" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ct);
            return ReadItems<ErpBom>(Unwrap(json));
        }

        public async Task<List<ErpFacility>> GetFacilitiesAsync(CancellationToken ct = default)
        {
            var json = await _client.GetAsync("facilities", ct);
            return ReadItems<ErpFacility>(Unwrap(json));
        }

        public async Task<List<ErpFinancialPeriod>> GetFinancialPeriodsAsync(CancellationToken ct = default)
        {
            var json = await _client.GetAsync("financial-periods", ct);
            return ReadItems<ErpFinancialPeriod>(Unwrap(json));
        }

        public async Task<decimal?> GetLastPurchasePriceAsync(int pfaId, CancellationToken ct = default)
        {
            try
            {
                var json = await _client.GetAsync("purchase-invoices/last-purchase-price?ProductFeatureApplicabilityId=" + pfaId.ToString(CultureInfo.InvariantCulture), ct);
                var result = Unwrap(json);
                if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("fee", out var fee)) return null;
                return ReadDecimal(fee);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<List<ErpKardexItem>> GetKardexAsync(int periodId, int facilityId, int productId, CancellationToken ct = default)
        {
            try
            {
                var path = string.Format(CultureInfo.InvariantCulture,
                    "financial-kardices/period/{0}/facility/{1}/product/{2}", periodId, facilityId, productId);
                var json = await _client.GetAsync(path, ct);
                return ReadItems<ErpKardexItem>(Unwrap(json));
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return new List<ErpKardexItem>();
            }
        }

        public async Task<List<ErpKardexSummary>?> GetKardexSummaryAsync(int periodId, int facilityId, CancellationToken ct = default)
        {
            try
            {
                var path = string.Format(CultureInfo.InvariantCulture,
                    "financial-periods/{0}/financial-kardices?FacilityId={1}", periodId, facilityId);
                return await GetPagedAsync<ErpKardexSummary>(path, ct);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<List<ErpInventoryItem>?> GetInventoryItemsAsync(int facilityId, DateOnly date, CancellationToken ct = default)
        {
            try
            {
                var path = string.Format(CultureInfo.InvariantCulture,
                    "inventory-items?FacilityId={0}&IsActive=true&Date={1:yyyy-MM-dd}", facilityId, date);
                return await GetPagedAsync<ErpInventoryItem>(path, ct);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<decimal?> GetConversionRateAsync(int fromUnitId, int toUnitId, CancellationToken ct = default)
        {
            try
            {
                var path = string.Format(CultureInfo.InvariantCulture, "unit-of-measures/{0}/conversions/{1}", fromUnitId, toUnitId);
                var json = await _client.GetAsync(path, ct);
                var result = Unwrap(json);
                if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("rate", out var rate)) return null;
                var value = ReadDecimal(rate);
                return value is > 0 ? value : null;
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<List<ErpIngredient>?> GetBomIngredientsAsync(int pfaId, DateOnly date, CancellationToken ct = default)
        {
            try
            {
                var path = string.Format(CultureInfo.InvariantCulture,
                    "product-feature-applicabilities/{0}/boms/{1:yyyy-MM-dd}/ingredients", pfaId, date);
                var json = await _client.GetAsync(path, ct);
                var result = Unwrap(json);
                // شکل واقعی: {totalItems, items:[...]}؛ آرایه یا {ingredients:[...]} هم پذیرفته می‌شود
                if (result.ValueKind == JsonValueKind.Object && !result.TryGetProperty("items", out _) &&
                    result.TryGetProperty("ingredients", out var ing) && ing.ValueKind == JsonValueKind.Array)
                    return ing.Deserialize<List<ErpIngredient>>(JsonOptions) ?? new List<ErpIngredient>();
                return ReadItems<ErpIngredient>(result);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public Task<List<ErpPurchaseInvoiceHeader>> GetPurchaseInvoicesAsync(CancellationToken ct = default)
            => GetPagedAsync<ErpPurchaseInvoiceHeader>("purchase-invoices", ct);

        public async Task<ErpPurchaseInvoice?> GetPurchaseInvoiceAsync(int invoiceId, CancellationToken ct = default)
        {
            try
            {
                var json = await _client.GetAsync("purchase-invoices/" + invoiceId.ToString(CultureInfo.InvariantCulture), ct);
                var result = Unwrap(json);
                if (result.ValueKind != JsonValueKind.Object) return null;
                return result.Deserialize<ErpPurchaseInvoice>(JsonOptions);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<int?> GetInventoryItemIdAsync(int facilityId, int pfaId, CancellationToken ct = default)
        {
            try
            {
                var path = string.Format(CultureInfo.InvariantCulture,
                    "inventory-items?FacilityId={0}&ProductFeatureApplicabilityId={1}", facilityId, pfaId);
                var items = await GetPagedAsync<ErpInventoryItem>(path, ct);
                // فیلتر سمت ERP را باور نمی‌کنیم: همان انبار و همان PFA
                var match = items
                    .Where(i => i.Id is > 0 && i.PfaId == pfaId && (i.FacilityId == null || i.FacilityId == facilityId))
                    .OrderByDescending(i => i.IsActive)
                    .FirstOrDefault();
                return match?.Id;
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<List<ErpInventoryTransaction>?> GetInventoryItemTransactionsAsync(int inventoryItemId, CancellationToken ct = default)
        {
            try
            {
                return await GetPagedAsync<ErpInventoryTransaction>(
                    "inventory-items/" + inventoryItemId.ToString(CultureInfo.InvariantCulture) + "/transactions", ct);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<List<ErpIssuanceHeader>> GetIssuancesAsync(int facilityId, CancellationToken ct = default)
        {
            try
            {
                return await GetPagedAsync<ErpIssuanceHeader>("issuances?FacilityId=" + facilityId.ToString(CultureInfo.InvariantCulture), ct);
            }
            catch (JsonException ex)
            {
                // فیلد null/غیرعددی در پاسخ: خطای غیرکلی ERP (نه 500 اپ)
                throw new ErpException("فهرست حواله‌های ERP قابل خواندن نبود: " + ex.Message, 422, string.Empty, ex);
            }
        }

        public async Task<ErpIssuance?> GetIssuanceAsync(int issuanceId, CancellationToken ct = default)
        {
            try
            {
                var json = await _client.GetAsync("issuances/" + issuanceId.ToString(CultureInfo.InvariantCulture), ct);
                var result = Unwrap(json);
                if (result.ValueKind != JsonValueKind.Object) return null;
                try
                {
                    return result.Deserialize<ErpIssuance>(JsonOptions);
                }
                catch (JsonException ex)
                {
                    throw new ErpException("جزئیات حواله‌ی ERP قابل خواندن نبود: " + ex.Message, 422, json, ex);
                }
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        /// <summary>enum هدف حواله (همان مسیر خواندنی ماژول شعبه)؛ خطای غیرکلی یا پاسخ ناخوانا = null.</summary>
        public async Task<List<ErpEnumOption>?> GetIssuancePurposesAsync(CancellationToken ct = default)
        {
            try
            {
                var json = await _client.GetAsync("enums/ISSUANCE-PURPOSE-TYPE", ct);
                return ReadItems<ErpEnumOption>(Unwrap(json));
            }
            catch (JsonException)
            {
                return null;
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ «گزارش وضعیت ERP» (فقط GET)

        internal const string Sort = "SortDirection=2&SortPropertyName=Id";

        internal static string DocPath(ErpDocKind kind, DateOnly from, DateOnly to)
        {
            // یک روز پهن‌تر از هر طرف: ERP ممکن است From/Thru بدون منطقه را با زمان UTC مقایسه کند (سند ۰۰:۰۰ تا ۰۳:۳۰ تهران روز اول)؛
            // بازه‌ی دقیق با فیلتر دوباره‌ی روز تهران در اپ اعمال می‌شود
            var f = from.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00";
            var t = to.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:59:59";
            var occ = "OccuredOnFrom=" + f + "&OccuredOnThru=" + t;
            var dt = "DateFrom=" + f + "&DateThru=" + t;
            // مرتب‌سازی پایدار تا ردیف بین صفحه‌ها جابه‌جا نشود؛ فقط جایی که ERP واقعی SortPropertyName=Id را می‌پذیرد
            // (۱۴۰۵/۰۸/۲۳: productions، plans، requirements، purchase-orders و sales-items با آن «خطایی رخ داده است» 4001 می‌دهند،
            // با وجود پارامتر در swagger؛ آن‌ها بدون مرتب‌سازی، و تکراری‌ها با حذف id یکسان)
            const string sort = "&" + Sort;
            return kind switch
            {
                ErpDocKind.Receipts => "receipts?IncludeItems=true&" + occ + sort,
                ErpDocKind.Issuances => "issuances?IncludeItems=true&" + occ + sort,
                ErpDocKind.Adjustments => "adjustments?IncludeItems=true&" + occ + sort,
                ErpDocKind.Productions => "productions?IncludeItems=true&" + occ,
                ErpDocKind.Plans => "plans?IncludeItems=true&" + dt,
                ErpDocKind.PurchaseInvoices => "purchase-invoices?" + dt + sort,
                ErpDocKind.ReturnedPurchaseInvoices => "returned-purchase-invoices?" + dt + sort,
                ErpDocKind.PurchaseOrders => "purchase-orders?" + dt,
                ErpDocKind.SalesItems => "sales-items?" + occ,
                ErpDocKind.Requirements => "requirements",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
        }

        /// <summary>فاز ۲: رسیدهای خرید بدون صورتحساب (فیلتر NotInvoiced خود ERP؛ همان پهنای بازه و مرتب‌سازی رسیدها، بدون سطرها).</summary>
        internal static string NotInvoicedPath(DateOnly from, DateOnly to)
        {
            var f = from.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00";
            var t = to.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:59:59";
            return "receipts?NotInvoiced=true&Purpose=1&OccuredOnFrom=" + f + "&OccuredOnThru=" + t + "&" + Sort;
        }

        public Task<ErpDocList?> GetNotInvoicedReceiptsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
            => ReadDocsAsync(ErpDocKind.Receipts, NotInvoicedPath(from, to), from, to, ct)!;

        public Task<ErpDocList> GetDocumentsAsync(ErpDocKind kind, DateOnly from, DateOnly to, CancellationToken ct = default)
            => ReadDocsAsync(kind, DocPath(kind, from, to), from, to, ct);

        private async Task<ErpDocList> ReadDocsAsync(ErpDocKind kind, string path, DateOnly from, DateOnly to, CancellationToken ct)
        {
            List<ErpDocHeader> all;
            try
            {
                all = await GetPagedAsync<ErpDocHeader>(path, ct);
            }
            catch (JsonException ex)
            {
                throw new ErpException("فهرست «" + kind + "» ERP قابل خواندن نبود: " + ex.Message, 422, string.Empty, ex);
            }
            // سند تکراری (همان id مثبت در صفحه‌ی بعد) یک بار؛ id صفر/منفی تکراری حساب نمی‌شود؛ فیلتر بازه دوباره در اپ (روز تهران)
            var valid = all.Where(d => d != null).ToArray();
            var unique = valid.Where(d => d.Id <= 0).Concat(valid.Where(d => d.Id > 0).GroupBy(d => d.Id).Select(g => g.First()));
            var result = new ErpDocList { InvalidRecords = all.Count - valid.Length };
            foreach (var d in unique)
            {
                var day = TehranTime.DayOf(DocDate(kind, d));
                if (day == null) result.Undated++;
                else if (day >= from && day <= to) result.Add(d);
            }
            return result;
        }

        /// <summary>تاریخ شمارش هر نوع سند: OccuredOn برای سندهای انبار و قلم فروش، Date برای برنامه/صورتحساب/سفارش، CreationDate برای نیازمندی.</summary>
        public static string? DocDate(ErpDocKind kind, ErpDocHeader d) => kind switch
        {
            ErpDocKind.Plans or ErpDocKind.PurchaseInvoices or ErpDocKind.ReturnedPurchaseInvoices or ErpDocKind.PurchaseOrders => d.Date,
            ErpDocKind.Requirements => d.CreationDate,
            _ => d.OccuredOn
        };

        public async Task<List<ErpEnumOption>?> GetEnumAsync(string enumType, CancellationToken ct = default)
        {
            try
            {
                var json = await _client.GetAsync("enums/" + Uri.EscapeDataString(enumType), ct);
                return ReadItems<ErpEnumOption>(Unwrap(json));
            }
            catch (JsonException)
            {
                return null;
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return null;
            }
        }

        public async Task<List<ErpBomInfo>> GetBomInfosAsync(DateOnly date, CancellationToken ct = default)
        {
            var json = await _client.GetAsync("boms/" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ct);
            try { return ReadItems<ErpBomInfo>(Unwrap(json)); }
            catch (JsonException ex) { throw new ErpException("فهرست BOM ERP قابل خواندن نبود: " + ex.Message, 422, string.Empty, ex); }
        }

        public async Task<List<ErpParty>> GetPartiesAsync(CancellationToken ct = default)
        {
            try { return (await GetPagedAsync<ErpParty>("parties?" + Sort, ct)).GroupBy(p => p.Id).Select(g => g.First()).ToList(); }
            catch (JsonException ex) { throw new ErpException("فهرست طرف حساب‌های ERP قابل خواندن نبود: " + ex.Message, 422, string.Empty, ex); }
        }

        public async Task<List<ErpNamedItem>> GetMasterListAsync(ErpMasterKind kind, CancellationToken ct = default)
        {
            try
            {
                switch (kind)
                {
                    case ErpMasterKind.Categories:
                        return ReadItems<ErpNamedItem>(Unwrap(await _client.GetAsync("productcategries", ct)));
                    case ErpMasterKind.Units:
                        return ReadItems<ErpNamedItem>(Unwrap(await _client.GetAsync("unit-of-measures", ct)));
                    case ErpMasterKind.Barcodes:
                        return (await GetPagedAsync<ErpNamedItem>("barcodes?" + Sort, ct)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
                    case ErpMasterKind.ProductFeatures:
                        // بدون مرتب‌سازی: ERP واقعی SortPropertyName=Id را روی product-features رد می‌کند (4001)
                        return (await GetPagedAsync<ErpNamedItem>("product-features", ct)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind));
                }
            }
            catch (JsonException ex)
            {
                throw new ErpException("فهرست داده‌ی پایه‌ی ERP قابل خواندن نبود: " + ex.Message, 422, string.Empty, ex);
            }
        }

        public async Task<List<ErpInventoryItem>> GetAllInventoryItemsAsync(CancellationToken ct = default)
        {
            try
            {
                var all = await GetPagedAsync<ErpInventoryItem>("inventory-items?" + Sort, ct);
                return all.Where(i => i.Id == null).Concat(all.Where(i => i.Id != null).GroupBy(i => i.Id).Select(g => g.First())).ToList();
            }
            catch (JsonException ex)
            {
                throw new ErpException("فهرست موجودی ERP قابل خواندن نبود: " + ex.Message, 422, string.Empty, ex);
            }
        }

        private async Task<List<T>> GetPagedAsync<T>(string path, CancellationToken ct)
        {
            var all = new List<T>();
            var sep = path.Contains('?') ? "&" : "?";
            var complete = false;
            for (var page = 1; page <= MaxPages; page++)
            {
                var json = await _client.GetAsync(
                    path + sep + "PageNo=" + page.ToString(CultureInfo.InvariantCulture) + "&PageSize=" + PageSize.ToString(CultureInfo.InvariantCulture), ct);
                var result = Unwrap(json);
                var items = ReadItems<T>(result);
                all.AddRange(items);

                var total = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("totalItems", out var t) && t.ValueKind == JsonValueKind.Number
                    ? t.GetInt32()
                    : 0;
                // پاسخ بدون پوسته‌ی صفحه (آرایه‌ی خام) صفحه‌بندی نشده؛ صفحه‌ی بعد همان داده را تکرار می‌کند
                // بدون totalItems: تا وقتی صفحه پر است ادامه بده
                if (items.Count == 0 || result.ValueKind == JsonValueKind.Array || (total > 0 ? all.Count >= total : items.Count < PageSize))
                {
                    complete = true;
                    break;
                }
            }
            // سقف صفحه با صفحه‌ی پر: فهرست شاید ناقص است (افزودنی: فراخواننده‌ها TruncatedLists را می‌بینند)
            if (!complete) _truncated.Enqueue(path.Split('?')[0]);
            return all;
        }

        /// <summary>پوسته‌ی {succeeded, result, error} را باز می‌کند؛ succeeded=false خطای غیرکلی (422) است.</summary>
        internal static JsonElement Unwrap(string json)
        {
            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(json);
                root = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                throw new ErpException("پاسخ ERP قابل خواندن نبود.", 422, json);
            }

            if (root.ValueKind != JsonValueKind.Object) return root;

            if (root.TryGetProperty("succeeded", out var succeeded) && succeeded.ValueKind == JsonValueKind.False)
            {
                throw new ErpException(ExtractErrorMessage(root), 422, json);
            }

            return root.TryGetProperty("result", out var result) ? result : root;
        }

        internal static string ExtractErrorMessage(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                if (error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(m.GetString()))
                    return m.GetString()!;
                if (error.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(d.GetString()))
                    return d.GetString()!;
            }
            return "خطای نامشخص از ERP.";
        }

        private static List<T> ReadItems<T>(JsonElement result)
        {
            JsonElement items;
            if (result.ValueKind == JsonValueKind.Array) items = result;
            else if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("items", out var i) && i.ValueKind == JsonValueKind.Array) items = i;
            else return new List<T>();

            return items.Deserialize<List<T>>(JsonOptions) ?? new List<T>();
        }

        private static decimal? ReadDecimal(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d)) return d;
            if (el.ValueKind == JsonValueKind.String && decimal.TryParse(el.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var s)) return s;
            return null;
        }
    }
}
