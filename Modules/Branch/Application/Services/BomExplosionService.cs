using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSShemroonPricingApp.Application.Services;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// مرحله۲ فرایند۱: شکستن BOM.
    /// شامل استثنای شعبه‌ی ایرانی: کالاهای نیمه‌ساخته شکسته نمی‌شوند.
    /// تشخیص «نیمه‌ساخته» با دو روش موازی انجام می‌شود (اگر هرکدام درست بود، کافی است):
    ///   ۱) دسته‌کالا برابر Facilities:SemiFinishedCategoryId در appsettings باشد (روش قدیمی، ثابت‌شده روی ERP واقعی)
    ///   ۲) نوع کالا (ProductType در ERP) برابر ۲ («غذای نیمه آماده») باشد (روش جدید، مقاوم‌تر در برابر
    ///      جابه‌جایی/اضافه‌شدن دسته‌های جدید در آینده)
    /// نگه‌داشتن هر دو شرط باعث می‌شود رفتار فعلی (تست‌شده روی ERP واقعی) تغییر نکند و فقط پوشش گسترده‌تر شود.
    /// </summary>
    public class BomExplosionService : IBomExplosionService
    {
        private const int SemiFinishedProductType = 2; // ProductType در ERP: ۲ = «غذای نیمه آماده»
        private const int MaxDepth = 15;
        // سقف ایمنی درخواست‌های ERP در یک اجرا (۲۰۲۶-۱۱-۲۳: از ۱۵۰ بالا رفت؛ یک روز شعبه با ~۵۰ کالای فروخته‌شده به سقف قدیم می‌رسید
        // و بقیه‌ی کالاها بی‌صدا شکسته نمی‌شدند). رسیدن به سقف حالا خطا می‌دهد تا نتیجه‌ی ناقص ذخیره نشود.
        internal const int DefaultMaxTotalCalls = 5000;
        internal int MaxTotalCalls { get; set; } = DefaultMaxTotalCalls;
        private const int SemiFinishedTypePageSize = 200;
        private const int MaxSemiFinishedTypePages = 20; // سقف ایمنی، برای جلوگیری از حلقه‌ی بی‌پایان

        private int _callCount;

        private readonly ISettingsService? _settings;
        // «کالاهای حذف‌شده از BOM» همین اجرا (یکسان‌شده)؛ null = خاموش
        private HashSet<string>? _excluded;

        /// <param name="settings">
        /// تنظیمات قیمت‌گذاری (برای «کالاهای حذف‌شده از BOM»)؛ null (مثلاً تست‌ها) = پیش‌فرض تنظیم (۱۰۱۲۰۰۱ آب شرب).
        /// </param>
        public BomExplosionService(ISettingsService? settings = null)
        {
            _settings = settings;
        }

        public async Task<List<BomLeafIngredientDto>> ExplodeManyAsync(
            IErpClient erpClient,
            Dictionary<int, decimal> rootItemsWithQty,
            DateOnly date,
            bool applySemiFinishedException = false,
            bool alwaysExplodeRoot = false,
            IReadOnlyDictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>? rootChannelSplits = null)
        {
            _callCount = 0;
            _excluded = await BomExclusion.LoadAsync(_settings);

            Console.WriteLine("[BOM] شروع شکستن BOM برای " + rootItemsWithQty.Count.ToString() + " کالای اصلی. استثنای نیمه‌ساخته: " + applySemiFinishedException.ToString());

            var centralActiveIds = await GetCentralActiveItemIdsAsync(erpClient);

            var semiFinishedTypeInfo = new Dictionary<int, PfaLookupResultDto>();
            if (applySemiFinishedException)
            {
                semiFinishedTypeInfo = await GetSemiFinishedTypePfaInfoAsync(erpClient);
            }

            var ingredientsCache = new Dictionary<int, List<BomIngredientRawDto>>();
            var pfaLookupCache = new Dictionary<int, PfaLookupResultDto?>();
            var pfaInfoCache = new Dictionary<int, PfaLookupResultDto?>();
            var resultAccumulator = new Dictionary<int, BomLeafIngredientDto>();

            foreach (var kvp in rootItemsWithQty)
            {
                var visited = new HashSet<int>();
                List<(IReadOnlyCollection<int> Channels, decimal Qty)>? split = null;
                if (rootChannelSplits != null && rootChannelSplits.TryGetValue(kvp.Key, out var s) && s != null && s.Count > 0 && s.Sum(x => x.Qty) > 0)
                    split = s; // بدون داده یا جمع ≤ ۰ = همه‌ی ردیف‌ها (مثل قبل)
                await ExplodeSingleAsync(
                    erpClient, kvp.Key, kvp.Value, date,
                    centralActiveIds, semiFinishedTypeInfo, ingredientsCache, pfaLookupCache, pfaInfoCache,
                    resultAccumulator, visited, 0, applySemiFinishedException, alwaysExplodeRoot, split);
            }

            Console.WriteLine("[BOM] تمام شد. تعداد مواد پایه پیدا‌شده: " + resultAccumulator.Count.ToString());

            return resultAccumulator.Values.ToList();
        }

        private async Task ExplodeSingleAsync(
            IErpClient erpClient, int pfaId, decimal qty, DateOnly date,
            HashSet<int> centralActiveIds,
            Dictionary<int, PfaLookupResultDto> semiFinishedTypeInfo,
            Dictionary<int, List<BomIngredientRawDto>> ingredientsCache,
            Dictionary<int, PfaLookupResultDto?> pfaLookupCache,
            Dictionary<int, PfaLookupResultDto?> pfaInfoCache,
            Dictionary<int, BomLeafIngredientDto> result,
            HashSet<int> visited,
            int depth,
            bool applySemiFinishedException,
            bool alwaysExplodeRoot = false,
            List<(IReadOnlyCollection<int> Channels, decimal Qty)>? rootChannelSplit = null)
        {
            Console.WriteLine("[BOM] عمق " + depth.ToString() + " -> pfaId=" + pfaId.ToString() + " qty=" + qty.ToString());

            if (_callCount > MaxTotalCalls)
            {
                Console.WriteLine("[BOM] خطا: به سقف تعداد درخواست‌ها رسیدیم؛ نتیجه‌ی ناقص ذخیره نمی‌شود.");
                throw new BomExplosionLimitException(
                    "شکستن BOM به سقف ایمنی " + MaxTotalCalls.ToString() + " درخواست ERP رسید و نیمه‌کاره ماند؛ نتیجه ذخیره نشد. با پشتیبانی تماس بگیرید.");
            }

            if (depth > MaxDepth)
            {
                Console.WriteLine("[BOM] هشدار: به حداکثر عمق رسیدیم در pfaId=" + pfaId.ToString());
                return;
            }

            if (visited.Contains(pfaId))
            {
                Console.WriteLine("[BOM] هشدار: حلقه پیدا شد و رد شد در pfaId=" + pfaId.ToString());
                return;
            }

            visited.Add(pfaId);

            // --- استثنای شعبه‌ی ایرانی: کالای نیمه‌ساخته شکسته نمی‌شود ---
            if (applySemiFinishedException)
            {
                // روش ۱ (جدید، سریع‌تر چون از قبل کش شده): آیا این کالا در لیست ProductType=2 است؟
                if (semiFinishedTypeInfo.TryGetValue(pfaId, out var semiInfo))
                {
                    AddToResult(result, pfaId, qty, semiInfo.Title, semiInfo.UnitId, true);
                    Console.WriteLine("[BOM] برگ (استثنای نیمه‌ساخته - براساس نوع=غذای نیمه‌آماده): " + pfaId.ToString());
                    return;
                }

                // روش ۲ (قدیمی، fallback): آیا دسته‌کالای این کالا برابر SemiFinishedCategoryId است؟ (0 = تنظیم‌نشده → این روش خاموش)
                var infoForCheck = await GetPfaInfoAsync(erpClient, pfaId, pfaInfoCache);
                if (FacilityIds.SemiFinishedCategoryId > 0 && infoForCheck != null && infoForCheck.CategoryId == FacilityIds.SemiFinishedCategoryId)
                {
                    AddToResult(result, pfaId, qty, infoForCheck.Title, infoForCheck.UnitId, true);
                    Console.WriteLine("[BOM] برگ (استثنای نیمه‌ساخته - براساس دسته‌کالا): " + pfaId.ToString());
                    return;
                }
            }

            // ریشه با alwaysExplodeRoot («محاسبات فروش»): کالای فروخته‌شده همیشه شکسته می‌شود، حتی اگر در انبار مرکزی فعال باشد
            // (در ERP همه‌ی کالاها در انبار مرکزی فعال‌اند و قبلاً خود غذا برگ می‌شد). بدون BOM → پایین‌تر همان برگ «بدون BOM».
            var skipCentralLeaf = alwaysExplodeRoot && depth == 0;
            if (!skipCentralLeaf && centralActiveIds.Contains(pfaId))
            {
                var info = await GetPfaInfoAsync(erpClient, pfaId, pfaInfoCache);
                AddToResult(result, pfaId, qty, info?.Title ?? "", info?.UnitId ?? 0, false);
                Console.WriteLine("[BOM] برگ (انبار مرکزی): " + pfaId.ToString());
                return;
            }

            var ingredients = await GetIngredientsAsync(erpClient, pfaId, date, ingredientsCache);

            if (ingredients.Count == 0)
            {
                var info = await GetPfaInfoAsync(erpClient, pfaId, pfaInfoCache);
                AddToResult(result, pfaId, qty, info?.Title ?? "", info?.UnitId ?? 0, false);
                Console.WriteLine("[BOM] برگ (بدون BOM یا پاسخ خالی): " + pfaId.ToString());
                return;
            }

            // کانال فروش (۲۰۲۶-۱۱-۲۳): فقط لایه‌ی ۱ کالای فروخته‌شده؛ ضریب هر ردیف = سهم تفکیک‌هایی که ردیف برایشان حساب می‌شود
            var channelSplitTotal = depth == 0 && rootChannelSplit != null ? rootChannelSplit.Sum(x => x.Qty) : 0m;

            foreach (var ing in ingredients)
            {
                var lineFactor = 1m;
                if (channelSplitTotal > 0)
                {
                    var appliedQty = rootChannelSplit!
                        .Where(x => ConsumptionVarianceExplosion.LineApplies(ing.SalesChannels, x.Channels))
                        .Sum(x => x.Qty);
                    lineFactor = Math.Max(0m, appliedQty / channelSplitTotal);
                    if (lineFactor == 0m)
                    {
                        Console.WriteLine("[BOM] ردیف " + ing.ProductId.ToString() + " برای کانال‌های فروش pfaId=" + pfaId.ToString() + " حساب نشد");
                        continue;
                    }
                }

                // «کالاهای حذف‌شده از BOM» (تنظیمات؛ پیش‌فرض آب شرب): ردیف در هیچ لایه‌ای حساب و شکسته نمی‌شود.
                // قاعده‌ی واحد روی خود ردیف (کد کالا / عنوان / کد همه‌ی واریانت‌ها)، پیش از جست‌وجوی PFA
                if (BomExclusion.LineExcluded(_excluded, ing.ProductId, null, ing.ProductTitle, ing.PfaCodes))
                {
                    Console.WriteLine("[BOM] ردیف " + ing.ProductId.ToString() + " در «کالاهای حذف‌شده از BOM» است و حساب نشد");
                    continue;
                }

                var pfaLookup = await ResolvePfaAsync(erpClient, ing.ProductId, pfaLookupCache);

                if (pfaLookup == null)
                {
                    Console.WriteLine("[BOM] هشدار: نتوانستیم PFA پیدا کنیم برای دسته‌کالای " + ing.ProductId.ToString());
                    continue;
                }

                // پشتیبان: کد PFA جست‌وجو (code)، اگر ERP داد
                if (BomExclusion.Matches(_excluded, pfaLookup.Code))
                {
                    Console.WriteLine("[BOM] ردیف " + ing.ProductId.ToString() + " (PFA " + pfaLookup.PfaId.ToString() + ") در «کالاهای حذف‌شده از BOM» است و حساب نشد");
                    continue;
                }

                var childQty = ing.Qty * qty * lineFactor;
                var childVisited = new HashSet<int>(visited);

                await ExplodeSingleAsync(
                    erpClient, pfaLookup.PfaId, childQty, date,
                    centralActiveIds, semiFinishedTypeInfo, ingredientsCache, pfaLookupCache, pfaInfoCache,
                    result, childVisited, depth + 1, applySemiFinishedException);
            }
        }

        private static void AddToResult(Dictionary<int, BomLeafIngredientDto> result, int pfaId, decimal qty, string title, int unitId, bool isSemiFinishedException)
        {
            if (result.TryGetValue(pfaId, out var existing))
            {
                existing.TotalQty += qty;
            }
            else
            {
                var leaf = new BomLeafIngredientDto();
                leaf.PfaId = pfaId;
                leaf.Title = title;
                leaf.UnitId = unitId;
                leaf.TotalQty = qty;
                leaf.IsSemiFinishedException = isSemiFinishedException;
                result[pfaId] = leaf;
            }
        }

        private async Task<HashSet<int>> GetCentralActiveItemIdsAsync(IErpClient erpClient)
        {
            // همه‌ی صفحه‌ها (قبلاً یک درخواست بدون PageSize = فقط صفحه‌ی پیش‌فرض ERP).
            // در سقف درخواست‌های BOM مثل قبل یک درخواست حساب می‌شود تا بودجه‌ی شکستن BOM کم نشود.
            _callCount++;
            var read = await ErpPagedReader.ReadAllAsync(
                erpClient,
                "facilities/" + FacilityIds.CentralWarehouse.ToString() + "/active-items",
                ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
                new ErpPagedReader.Options { ThrowOnFailure = false });
            if (!read.Complete)
                Console.WriteLine("[BOM] هشدار: کالاهای فعال انبار مرکزی — " + ErpPagedReader.IncompleteWarning + " (" + read.IncompleteReason + ")");
            var rows = read.Rows;
            var ids = new HashSet<int>();

            foreach (var el in rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                if (el.TryGetProperty("productFeatureApplicabilityId", out var idProp))
                {
                    ids.Add(idProp.GetInt32());
                }
            }

            return ids;
        }

        /// <summary>
        /// لیست کامل کالاهایی که ProductType=2 («غذای نیمه آماده») دارند را از ERP می‌گیرد.
        /// چون endpoint صفحه‌بندی‌شده است، همه‌ی صفحات را پشت‌سرهم می‌خواند تا هیچ کالایی جا نماند.
        /// نتیجه یک‌بار در ابتدای هر اجرای فرایند گرفته می‌شود و در طول همان اجرا کش می‌ماند.
        /// </summary>
        private async Task<Dictionary<int, PfaLookupResultDto>> GetSemiFinishedTypePfaInfoAsync(IErpClient erpClient)
        {
            var result = new Dictionary<int, PfaLookupResultDto>();

            // خواننده‌ی صفحه‌بندی مشترک (همان قاعده‌ی توقف MRP/موجودی؛ صفحه‌ی تکراری هم متوقف می‌کند)
            var read = await ErpPagedReader.ReadAllAsync(
                erpClient,
                "product-feature-applicabilities?ProductType=" + SemiFinishedProductType.ToString(),
                ErpPagedReader.KeyOf("id"),
                new ErpPagedReader.Options { PageSize = SemiFinishedTypePageSize, MaxPages = MaxSemiFinishedTypePages, ThrowOnFailure = false });
            _callCount += read.Pages;
            if (!read.Complete)
                Console.WriteLine("[BOM] هشدار: کالاهای «نیمه‌آماده» — " + ErpPagedReader.IncompleteWarning + " (" + read.IncompleteReason + ")");

            foreach (var el in read.Rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;

                var dto = new PfaLookupResultDto();
                if (el.TryGetProperty("id", out var idProp)) dto.PfaId = idProp.GetInt32();
                if (el.TryGetProperty("title", out var titleProp)) dto.Title = titleProp.GetString() ?? "";
                if (el.TryGetProperty("unitId", out var unitProp)) dto.UnitId = unitProp.GetInt32();
                if (el.TryGetProperty("categoryId", out var catProp)) dto.CategoryId = catProp.GetInt32();

                result[dto.PfaId] = dto;
            }

            Console.WriteLine("[BOM] تعداد کالاهای «نیمه‌آماده» براساس ProductType=2 پیدا‌شده: " + result.Count.ToString());

            return result;
        }

        private async Task<List<BomIngredientRawDto>> GetIngredientsAsync(
            IErpClient erpClient, int pfaId, DateOnly date,
            Dictionary<int, List<BomIngredientRawDto>> cache)
        {
            if (cache.TryGetValue(pfaId, out var cached))
            {
                return cached;
            }

            _callCount++;

            var dateString = date.ToString("yyyy-MM-dd") + "T00:00:00";
            var path = "product-feature-applicabilities/" + pfaId.ToString() + "/boms/" + dateString + "/ingredients";

            var json = await erpClient.GetAsync(path);
            var list = new List<BomIngredientRawDto>();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("result", out var resultEl) &&
                resultEl.ValueKind == JsonValueKind.Object &&
                resultEl.TryGetProperty("items", out var itemsEl) &&
                itemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in itemsEl.EnumerateArray())
                {
                    var dto = new BomIngredientRawDto();

                    if (el.TryGetProperty("productId", out var pIdProp)) dto.ProductId = pIdProp.GetInt32();
                    if (el.TryGetProperty("productTitle", out var titleProp)) dto.ProductTitle = titleProp.GetString() ?? "";
                    if (el.TryGetProperty("qty", out var qtyProp)) dto.Qty = qtyProp.GetDecimal();
                    if (el.TryGetProperty("unitId", out var unitProp)) dto.UnitId = unitProp.GetInt32();
                    if (el.TryGetProperty("salesChannels", out var chProp) && chProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var ch in chProp.EnumerateArray())
                            if (ch.ValueKind == JsonValueKind.Number && ch.TryGetInt32(out var chId)) dto.SalesChannels.Add(chId);
                    }
                    // کد واریانت‌های ردیف (ERP واقعی: ["1012001"]؛ عدد هم پذیرفته می‌شود)
                    if (el.TryGetProperty("productFeatureApplicabilities", out var pfaProp) && pfaProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var p in pfaProp.EnumerateArray())
                        {
                            var code = p.ValueKind switch
                            {
                                JsonValueKind.String => p.GetString() ?? "",
                                JsonValueKind.Number => p.GetRawText(),
                                _ => ""
                            };
                            dto.PfaCodes.Add(code);
                        }
                    }

                    list.Add(dto);
                }
            }

            cache[pfaId] = list;
            return list;
        }

        private async Task<PfaLookupResultDto?> ResolvePfaAsync(
            IErpClient erpClient, int categoryProductId,
            Dictionary<int, PfaLookupResultDto?> cache)
        {
            if (cache.TryGetValue(categoryProductId, out var cached))
            {
                return cached;
            }

            _callCount++;

            var path = "product-feature-applicabilities?ProductId=" + categoryProductId.ToString();
            var json = await erpClient.GetAsync(path);

            PfaLookupResultDto? found = null;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("result", out var resultEl) &&
                resultEl.ValueKind == JsonValueKind.Object &&
                resultEl.TryGetProperty("items", out var itemsEl) &&
                itemsEl.ValueKind == JsonValueKind.Array &&
                itemsEl.GetArrayLength() > 0)
            {
                var firstItem = itemsEl[0];
                var dto = new PfaLookupResultDto();

                if (firstItem.TryGetProperty("id", out var idProp)) dto.PfaId = idProp.GetInt32();
                if (firstItem.TryGetProperty("productTitle", out var titleProp)) dto.Title = titleProp.GetString() ?? "";
                if (firstItem.TryGetProperty("unitId", out var unitProp)) dto.UnitId = unitProp.GetInt32();
                if (firstItem.TryGetProperty("categoryId", out var catProp)) dto.CategoryId = catProp.GetInt32();
                dto.Code = BomExclusion.CodeOf(firstItem, "code");

                found = dto;
            }

            cache[categoryProductId] = found;
            return found;
        }

        private async Task<PfaLookupResultDto?> GetPfaInfoAsync(
            IErpClient erpClient, int pfaId,
            Dictionary<int, PfaLookupResultDto?> cache)
        {
            if (cache.TryGetValue(pfaId, out var cached))
            {
                return cached;
            }

            _callCount++;

            var path = "product-feature-applicabilities/" + pfaId.ToString();
            PfaLookupResultDto? found = null;

            try
            {
                var json = await erpClient.GetAsync(path);

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == JsonValueKind.Object)
                {
                    var dto = new PfaLookupResultDto();

                    if (resultEl.TryGetProperty("id", out var idProp)) dto.PfaId = idProp.GetInt32();
                    if (resultEl.TryGetProperty("title", out var titleProp)) dto.Title = titleProp.GetString() ?? "";
                    if (resultEl.TryGetProperty("unitId", out var unitProp)) dto.UnitId = unitProp.GetInt32();
                    if (resultEl.TryGetProperty("categoryId", out var catProp)) dto.CategoryId = catProp.GetInt32();

                    found = dto;
                }
            }
            catch
            {
                found = null;
            }

            cache[pfaId] = found;
            return found;
        }
    }
}
namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// شکستن BOM به سقف ایمنی درخواست‌های ERP رسید (۲۰۲۶-۱۱-۲۳). به‌جای ذخیره‌ی بی‌صدای نتیجه‌ی ناقص، اجرا با پیام فارسی متوقف می‌شود.
    /// </summary>
    public class BomExplosionLimitException : BranchOrderException
    {
        public BomExplosionLimitException(string message) : base(502, "bom_limit", message) { }
    }
}
