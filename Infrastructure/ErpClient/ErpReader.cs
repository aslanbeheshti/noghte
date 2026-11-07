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
        private const int MaxPages = 200;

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

        private async Task<List<T>> GetPagedAsync<T>(string path, CancellationToken ct)
        {
            var all = new List<T>();
            var sep = path.Contains('?') ? "&" : "?";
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
                if (items.Count == 0) break;
                // پاسخ بدون پوسته‌ی صفحه (آرایه‌ی خام) صفحه‌بندی نشده؛ صفحه‌ی بعد همان داده را تکرار می‌کند
                if (result.ValueKind == JsonValueKind.Array) break;
                // بدون totalItems: تا وقتی صفحه پر است ادامه بده
                if (total > 0 ? all.Count >= total : items.Count < PageSize) break;
            }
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
