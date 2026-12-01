using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>داده‌ی ERP لازم برای شکستن لایه‌ی ۱ (همه از قبل خوانده شده؛ بدون تماس شبکه).</summary>
    public sealed class ExplosionCatalog
    {
        public Dictionary<int, ErpProduct> Products { get; init; } = new();
        public Dictionary<int, ErpPfa> Pfas { get; init; } = new();
        /// <summary>BOM انتخاب‌شده‌ی هر PFA فروخته‌شده</summary>
        public Dictionary<int, ErpBom> Boms { get; init; } = new();
        /// <summary>اجزای (لایه‌ی ۱) BOM هر PFA فروخته‌شده</summary>
        public Dictionary<int, List<ErpIngredient>> Ingredients { get; init; } = new();
        /// <summary>ضریب تبدیل (از → به)؛ null = تعریف نشده</summary>
        public Dictionary<(int From, int To), decimal?> Conversions { get; init; } = new();
        /// <summary>PFAهای موجود در انبار شعبه (برای انتخاب بین چند واریانت یک کالا)</summary>
        public HashSet<int> StockPfas { get; init; } = new();
        /// <summary>«کالاهای حذف‌شده از BOM» (یکسان‌شده)؛ null = خاموش. ردیف با کد کالا یا کد PFA مقصد در این فهرست حساب نمی‌شود.</summary>
        public HashSet<string>? ExcludedCodes { get; set; }
        /// <summary>
        /// BOM انتخاب‌شده‌ی روز برای هر PFA که در ERP BOM دارد (نه فقط فروخته‌شده‌ها)، با ترجیح گره‌های زیر لایه‌ی ۱
        /// (غیر پکیج فروش مقدم؛ PickDayBoms(..., false)). برای شکستن ردیف‌های بسته‌بندی تا آخرین لایه:
        /// PFAی زیرشاخه‌ی بسته‌بندی که اینجا هست ولی اجزایش در <see cref="Ingredients"/> نیست «در انتظار خواندن» است
        /// (<see cref="ExplosionResult.PendingBomPfas"/>). خالی = فقط همان Boms/Ingredients.
        /// </summary>
        public Dictionary<int, ErpBom> DayBoms { get; init; } = new();

        private Dictionary<int, List<ErpPfa>>? _byProduct;

        public Dictionary<int, List<ErpPfa>> PfasByProduct
            => _byProduct ??= Pfas.Values.GroupBy(p => p.ProductId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Id).ToList());
    }

    public sealed class ExplosionResult
    {
        public List<SalesIssuanceLineDto> Lines { get; } = new();
        public List<SalesExplosionSkippedDto> Skipped { get; } = new();
        public List<string> Warnings { get; } = new();
        /// <summary>PFAهای زیرشاخه‌ی بسته‌بندی که BOM روز دارند ولی اجزایشان هنوز خوانده نشده (تا خالی نشود نتیجه نهایی نیست).</summary>
        public HashSet<int> PendingBomPfas { get; } = new();
        /// <summary>جفت‌های تبدیل واحدی که در کاتالوگ نبودند (نه حتی null)؛ تا خالی نشود نتیجه نهایی نیست.</summary>
        public HashSet<(int From, int To)> PendingConversions { get; } = new();
        /// <summary>نتیجه با داده‌ی کامل ساخته شد (چیزی در انتظار خواندن نیست).</summary>
        public bool Complete => PendingBomPfas.Count == 0 && PendingConversions.Count == 0;
    }

    /// <summary>
    /// «انحراف مصرف روزانه» مرحله‌ی ۲: شکستن هر محصول فروخته‌شده فقط تا لایه‌ی ۱ BOM فروشش (ردیف‌های سطح اول؛ پایین‌تر فقط زیرشاخه‌ی بسته‌بندی، پایین را ببینید).
    /// - کانال: در BOM پکیج فروش (نوع ۳/۴، PricingEngine.IsSalesPackageBom) ردیفی برای یک فروش حساب می‌شود که کانال‌هایش با کانال‌های
    ///   روش فروش اشتراک داشته باشد؛ کانال خالی ردیف = همه‌ی کانال‌ها؛ فروش «بدون کانال» (روش نگاشت‌نشده یا «نامشخص») = همه‌ی ردیف‌ها.
    ///   BOM غیر پکیج: همه‌ی ردیف‌ها. ردیف‌های بسته‌بندی هم می‌آیند (کالای فیزیکی انبار شعبه).
    /// - واحد (همان ریاضی موتور قیمت‌گذاری، SumBom): مقدار ردیف × تبدیل (واحد ردیف → واحد پایه‌ی کالا) ÷ unitFactor PFA مقصد
    ///   (UnitBasis) ÷ unitFactor PFA فروخته‌شده؛ نبود تبدیل = هشدار و کنار گذاشتن ردیف.
    /// - بدون اتصال تأییدشده یا بدون BOM = فهرست «ثبت نمی‌شود».
    /// - بسته‌بندی (پلن variance-packaging-deep، ۲۰۲۶-۱۱-۲۳): ردیف لایه‌ی ۱ با ingredientType ۵، بعد از کانال و «حذف‌شده از BOM»،
    ///   از راه BOM روز PFA انتخاب‌شده‌اش تا آخرین لایه شکسته می‌شود (مقدار در هر لایه ضرب، با همان ریاضی واحد؛ زیر لایه‌ی ۱ بدون
    ///   کانال ولی با قاعده‌ی حذف). بسته‌بندی بدون BOM = خودش. حلقه در مسیر یا بیش از <see cref="MaxPackagingDepth"/> لایه =
    ///   BranchOrderException فارسی (هرگز حواله‌ی ناقص). ردیف‌های غیر بسته‌بندی همان لایه‌ی ۱.
    /// </summary>
    public static class ConsumptionVarianceExplosion
    {
        public const int QtyDecimals = 3;
        /// <summary>حداکثر لایه‌ی شکستن بسته‌بندی (لایه‌ی ۱ = ردیف BOM فروش).</summary>
        public const int MaxPackagingDepth = 10;

        public static ExplosionResult Explode(IReadOnlyList<BranchDaySaleLine> sales, ExplosionCatalog c)
        {
            var result = new ExplosionResult();
            var acc = new Dictionary<int, decimal>();
            var warned = new HashSet<string>(StringComparer.Ordinal);
            void Warn(string w) { if (warned.Add(w)) result.Warnings.Add(w); }

            foreach (var sale in sales)
            {
                if (sale.Quantity == 0) continue;
                if (sale.Quantity < 0)
                    Warn("فروش منفی (مرجوعی) «" + sale.ItemTitle + "» (" + sale.SaleMethodTitle + "، " + sale.Quantity.ToString("0.###", CultureInfo.InvariantCulture) +
                         ") از فروش همان کالا کم شد.");
                if (sale.PfaId is not int soldPfa)
                {
                    result.Skipped.Add(Skip(sale, sale.MapState == BranchDaySaleMapStates.Ignored
                        ? "در اتصال کالاهای سپیدز «نادیده» است"
                        : "اتصال تأییدشده به کالای ERP ندارد"));
                    continue;
                }
                if (!c.Boms.TryGetValue(soldPfa, out var bom) || !c.Ingredients.TryGetValue(soldPfa, out var ings) || ings.Count == 0)
                {
                    result.Skipped.Add(Skip(sale, "BOM فروش در ERP ندارد"));
                    continue;
                }

                var package = PricingEngine.IsSalesPackageBom(bom, ings);
                var soldFactor = c.Pfas.TryGetValue(soldPfa, out var sp) && sp.UnitFactor > 0 ? sp.UnitFactor : 1m;
                var path = new List<int> { soldPfa };
                foreach (var ing in ings)
                {
                    // کانال فقط در لایه‌ی ۱؛ زیرشاخه‌ی بسته‌بندی همان تصمیم این ردیف را دنبال می‌کند
                    if (package && !LineApplies(ing.SalesChannels, sale.Channels)) continue;
                    // ردیف بسته‌بندی (ingredientType ۵) تا آخرین لایه شکسته می‌شود؛ بقیه فقط لایه‌ی ۱ (مثل قبل)
                    AddLine(ing, sale.Quantity, soldFactor, 1, path, ing.IngredientType == ErpBomTypes.PackagingIngredient);
                }
            }

            // یک ردیف BOM (لایه‌ی layer) با مقدار والد (به واحد PFA والد) → برگ‌ها در acc. expand = شکستن تا آخرین لایه (فقط زیرشاخه‌ی بسته‌بندی).
            void AddLine(ErpIngredient ing, decimal parentQty, decimal parentFactor, int layer, List<int> path, bool expand)
            {
                // «کالاهای حذف‌شده از BOM» (پیش‌فرض آب شرب): در همه‌ی لایه‌ها؛ نه در پیش‌نمایش، نه در حواله‌ی فروش، نه در هش
                if (LineExcluded(ing, c)) return;
                var title = ing.ProductTitle ?? (c.Products.TryGetValue(ing.ProductId, out var pp) ? pp.Title : null) ?? ("#" + ing.ProductId);

                var target = PickPfa(ing, c, out var pickWarning);
                if (pickWarning != null) Warn(pickWarning.Replace("{0}", title));
                if (target == null) return;

                var productUnit = c.Products.TryGetValue(ing.ProductId, out var prod) && prod.UnitId > 0 ? prod.UnitId : ing.UnitId;
                var rate = 1m;
                if (ing.UnitId > 0 && productUnit > 0 && ing.UnitId != productUnit)
                {
                    if (c.Conversions.TryGetValue((ing.UnitId, productUnit), out var r) && r is > 0) rate = r.Value;
                    else
                    {
                        if (!c.Conversions.ContainsKey((ing.UnitId, productUnit)))
                        {
                            result.PendingConversions.Add((ing.UnitId, productUnit));
                            // اجزای کیت هم در همین دور خوانده شوند (نه یک دور بعد از تبدیل؛ وگرنه سقف دور زودتر می‌رسد)
                            if (expand && !c.Ingredients.ContainsKey(target.Id) && c.DayBoms.ContainsKey(target.Id)) result.PendingBomPfas.Add(target.Id);
                        }
                        Warn("تبدیل واحد ردیف «" + title + "» (واحد " + ing.UnitId + " به " + productUnit + ") در ERP تعریف نشده؛ این ردیف در حواله نیامد.");
                        return;
                    }
                }
                // همان ریاضی موتور قیمت‌گذاری (SumBom/BomCostOn): BOM هر PFA به ازای ۱ واحد PFA است و هر BOM یک بار بر unitFactor
                // صاحبش تقسیم می‌شود. qb = مقدار پایه‌ی کالا به ازای ۱ واحد PFA والد؛ ÷ unitFactor مقصد = واحد PFA مقصد.
                // لایه‌ی ۱: parentQty = فروش (واحد پایه‌ی فروخته‌شده) و parentFactor = unitFactor فروخته‌شده؛
                // زیر لایه‌ی ۱: parentQty از قبل به واحد PFA کیت است، پس parentFactor = ۱ (تقسیم دوباره بر ضریب کیت نه).
                var qb = ing.Qty * rate;
                var perPfaUnit = PricingEngine.UnitBasis(qb, target.UnitFactor);  // به واحد PFA مقصد (واحد انبار)
                var qty = parentQty * perPfaUnit / parentFactor;

                if (expand)
                {
                    if (c.Boms.ContainsKey(target.Id) && c.Ingredients.TryGetValue(target.Id, out var subs) && subs.Count > 0)
                    {
                        var targetTitle = target.Title ?? target.ProductTitle ?? title;
                        if (path.Contains(target.Id))
                            throw new BranchOrderException(422, "bom_cycle",
                                "BOM بسته‌بندی «" + targetTitle + "» دوباره به خودش می‌رسد (حلقه در BOM ERP)؛ حواله‌ی فروش ساخته نشد. BOM این کالا را در ERP اصلاح کنید.");
                        if (layer >= MaxPackagingDepth)
                            throw new BranchOrderException(422, "bom_too_deep",
                                "شکستن BOM بسته‌بندی «" + targetTitle + "» از " + MaxPackagingDepth + " لایه بیشتر شد؛ حواله‌ی فروش ساخته نشد. BOM این کالا را در ERP بررسی کنید.");
                        // زیر لایه‌ی ۱ کانال نیست؛ اگر BOM روز این گره فقط پکیج فروش (۳/۴) است، ردیف‌های همه‌ی کانال‌ها جمع می‌شوند → هشدار
                        var subBom = c.DayBoms.TryGetValue(target.Id, out var db) ? db : c.Boms[target.Id];
                        if (ErpBomTypes.IsSalesPackage(subBom.Type))
                            Warn("BOM «" + targetTitle + "» (زیر ردیف بسته‌بندی) فقط از نوع پکیج فروش است؛ زیر لایه‌ی ۱ کانال اعمال نمی‌شود و ردیف‌های همه‌ی کانال‌ها جمع شد.");
                        path.Add(target.Id);
                        foreach (var sub in subs) AddLine(sub, qty, 1m, layer + 1, path, true); // qty از قبل به واحد PFA کیت
                        path.RemoveAt(path.Count - 1);
                        return;
                    }
                    // BOM روز دارد ولی اجزایش هنوز خوانده نشده: فعلاً برگ (نتیجه‌ی ناقص؛ فراخوان می‌خواند و دوباره می‌شکند)
                    if (!c.Ingredients.ContainsKey(target.Id) && c.DayBoms.ContainsKey(target.Id)) result.PendingBomPfas.Add(target.Id);
                }
                acc[target.Id] = (acc.TryGetValue(target.Id, out var cur) ? cur : 0m) + qty;
            }

            foreach (var (pfaId, total) in acc.OrderBy(kv => kv.Key))
            {
                var qty = Math.Round(total, QtyDecimals, MidpointRounding.AwayFromZero);
                var pf = c.Pfas[pfaId];
                if (qty <= 0)
                {
                    // خالص صفر یا منفی (مرجوعی بیشتر از فروش): ردیف حواله ساخته نمی‌شود ولی بی‌صدا هم حذف نمی‌شود
                    Warn("مقدار خالص «" + (pf.Title ?? pf.ProductTitle ?? ("#" + pfaId)) + "» صفر یا منفی (" +
                         qty.ToString("0.###", CultureInfo.InvariantCulture) + ") شد؛ این ردیف در حواله نیامد.");
                    continue;
                }
                result.Lines.Add(new SalesIssuanceLineDto
                {
                    ItemId = pfaId,
                    ItemName = pf.Title ?? pf.ProductTitle ?? ("#" + pfaId),
                    UnitId = pf.UnitId,
                    UnitTitle = pf.UnitTitle ?? string.Empty,
                    Qty = qty
                });
            }
            result.Lines.Sort((a, b) => string.CompareOrdinal(a.ItemName, b.ItemName));
            return result;
        }

        /// <summary>
        /// ردیف «حذف‌شده از BOM» است؟ قاعده‌ی واحد <see cref="BomExclusion.LineExcluded"/>: کد کالا (شناسه، کد کاتالوگ یا پیشوند عنوان)،
        /// یا کد همه‌ی واریانت‌های ردیف — productFeatureApplicabilities ردیف، وگرنه واریانت‌های کالا در کاتالوگ؛ مقدار شناخته‌شده در کاتالوگ
        /// با کد PFA خودش، ناشناخته با همان مقدار (در ERP شمرون این فهرست کد است). Explode و NeededConversions همین را به کار می‌برند.
        /// </summary>
        internal static bool LineExcluded(ErpIngredient ing, ExplosionCatalog c)
        {
            var set = c.ExcludedCodes;
            if (set == null || set.Count == 0) return false;
            var productCode = c.Products.TryGetValue(ing.ProductId, out var p) ? p.Code : null;
            var ids = ing.ProductFeatureApplicabilities is { Count: > 0 } list
                ? list.Distinct().ToList()
                : (c.PfasByProduct.TryGetValue(ing.ProductId, out var byProduct) ? byProduct.Select(x => x.Id).ToList() : new List<int>());
            var codes = ids.Select(id => c.Pfas.TryGetValue(id, out var pf) ? pf.Code : id.ToString(CultureInfo.InvariantCulture)).ToList();
            return BomExclusion.LineExcluded(set, ing.ProductId, productCode, ing.ProductTitle, codes);
        }

        /// <summary>ردیف BOM برای فروشی با این کانال‌ها حساب می‌شود؟</summary>
        public static bool LineApplies(List<int>? lineChannels, IReadOnlyCollection<int> saleChannels)
        {
            if (saleChannels.Count == 0) return true;                 // فروش «بدون کانال»: همه‌ی ردیف‌ها
            if (lineChannels == null || lineChannels.Count == 0) return true; // ردیف بدون کانال: همه‌ی کانال‌ها
            return lineChannels.Any(saleChannels.Contains);
        }

        /// <summary>PFA انبارِ یک ردیف BOM: واریانت‌های خود ردیف، وگرنه واریانت‌های کالا؛ چندتایی → موجود در انبار شعبه، وگرنه کوچک‌ترین شناسه.</summary>
        internal static ErpPfa? PickPfa(ErpIngredient ing, ExplosionCatalog c, out string? warning)
        {
            warning = null;
            var ids = ing.ProductFeatureApplicabilities is { Count: > 0 } list
                ? list.Distinct().ToList()
                : (c.PfasByProduct.TryGetValue(ing.ProductId, out var byProduct) ? byProduct.Select(p => p.Id).ToList() : new List<int>());
            var known = ids.Where(c.Pfas.ContainsKey).OrderBy(x => x).ToList();
            if (known.Count == 0)
            {
                warning = "کالای ERP ردیف «{0}» پیدا نشد؛ این ردیف در حواله نیامد.";
                return null;
            }
            if (known.Count == 1) return c.Pfas[known[0]];
            var inStock = known.Where(c.StockPfas.Contains).ToList();
            if (inStock.Count == 1) return c.Pfas[inStock[0]];
            var pick = c.Pfas[(inStock.Count > 0 ? inStock : known)[0]];
            warning = "ردیف «{0}» چند واریانت دارد؛ «" + (pick.Title ?? ("#" + pick.Id)) + "» انتخاب شد.";
            return pick;
        }

        /// <summary>جفت‌های تبدیل واحد لازم برای این فروش‌ها (برای خواندن پیش از Explode).</summary>
        public static HashSet<(int From, int To)> NeededConversions(IEnumerable<BranchDaySaleLine> sales, ExplosionCatalog c)
        {
            var need = new HashSet<(int, int)>();
            foreach (var pfa in sales.Where(s => s.PfaId != null).Select(s => s.PfaId!.Value).Distinct())
            {
                if (!c.Ingredients.TryGetValue(pfa, out var ings)) continue;
                foreach (var ing in ings)
                {
                    if (LineExcluded(ing, c)) continue; // همان قاعده‌ی Explode؛ ردیف حذف‌شده از BOM تبدیل واحد لازم ندارد
                    var productUnit = c.Products.TryGetValue(ing.ProductId, out var prod) && prod.UnitId > 0 ? prod.UnitId : ing.UnitId;
                    if (ing.UnitId > 0 && productUnit > 0 && ing.UnitId != productUnit) need.Add((ing.UnitId, productUnit));
                }
            }
            return need;
        }

        /// <summary>هش پایدار ردیف‌ها (کالا|واحد|مقدار، مرتب).</summary>
        public static string Hash(IEnumerable<SalesIssuanceLineDto> lines)
        {
            var text = string.Join("\n", lines.OrderBy(l => l.ItemId).ThenBy(l => l.UnitId)
                .Select(l => l.ItemId.ToString(CultureInfo.InvariantCulture) + "|" + l.UnitId.ToString(CultureInfo.InvariantCulture) + "|" +
                             Math.Round(l.Qty, QtyDecimals).ToString("0.###", CultureInfo.InvariantCulture)));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        private static SalesExplosionSkippedDto Skip(BranchDaySaleLine s, string reason) => new()
        {
            ItemNumber = s.ItemNumber,
            ItemTitle = s.ItemTitle,
            SaleMethodTitle = s.SaleMethodTitle,
            Quantity = s.Quantity,
            Reason = reason
        };
    }

    /// <summary>
    /// خواندن‌های ERP «انحراف مصرف روزانه» (فقط GET، با اعتبار ERP شعبه). فهرست‌ها کامل خوانده می‌شوند (ErpPagedReader)؛
    /// فهرست ناقص = ErpIncompleteListException و هیچ چیز ذخیره نمی‌شود.
    /// </summary>
    internal static class ConsumptionVarianceErp
    {
        /// <summary>وضعیت «تأیید شده» رسید/حواله در ERP</summary>
        public const int ConfirmedStatus = 2;

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>پاسخ {succeeded,result} → result؛ succeeded=false = ErpRequestFailedException.</summary>
        private static JsonElement Unwrap(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("succeeded", out var ok) && ok.ValueKind == JsonValueKind.False)
                throw new ErpRequestFailedException(IssuanceWriter.ExtractErpErrorMessage(json) ?? "ERP درخواست را رد کرد.");
            var result = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out var r) ? r : root;
            return result.Clone();
        }

        // ---- خواندن امن فیلدهای JSON (عدد/رشته‌ی غیرمنتظره هرگز استثنا نمی‌دهد) ----

        internal static int? Int(JsonElement el, string prop)
            => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v) ? v : null;

        internal static string Str(JsonElement el, string prop)
            => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

        internal static decimal Dec(JsonElement el, string prop)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p)) return 0m;
            if (p.ValueKind == JsonValueKind.Number && p.TryGetDecimal(out var d)) return d;
            if (p.ValueKind == JsonValueKind.String && decimal.TryParse(p.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var s)) return s;
            return 0m;
        }

        /// <summary>تاریخ خود سند (occuredOn) در همان روز تهران است؟ بدون تاریخ = فیلتر سرور معتبر فرض می‌شود.</summary>
        internal static bool OnDay(JsonElement el, DateOnly date)
        {
            var day = TehranTime.DayOf(Str(el, "occuredOn"));
            return day == null || day == date;
        }

        /// <summary>بازه‌ی روز برای فیلتر ERP: از ۰۰:۰۰ همان روز تا ۰۰:۰۰ روز بعد (کسر ثانیه‌ی ۲۳:۵۹:۵۹ جا نمی‌ماند).</summary>
        internal static string DayWindow(DateOnly date)
            => "&OccuredOnFrom=" + Day(date) + "T00:00:00&OccuredOnThru=" + Day(date.AddDays(1)) + "T00:00:00";

        /// <summary>همه‌ی صفحه‌های یک فهرست؛ ناقص = ErpIncompleteListException (هرگز بخشی از فهرست کامل فرض نمی‌شود).</summary>
        private static async Task<List<T>> ReadPagedAsync<T>(IErpClient erp, string path)
        {
            var read = await ErpPagedReader.ReadAllAsync(erp, path, ErpPagedReader.KeyOf("id"));
            if (!read.Complete) throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            return read.Rows.Select(r => r.Deserialize<T>(Json)).Where(x => x != null).Select(x => x!).ToList();
        }

        public static Task<List<ErpBom>> ReadBomsAsync(IErpClient erp, DateOnly date)
            => ReadPagedAsync<ErpBom>(erp, "boms/" + Day(date));

        /// <summary>
        /// BOM روز هر PFA، بعد جدیدترین (تاریخ اعمال، نسخه، شناسه) مثل موتور قیمت‌گذاری.
        /// preferSalesPackage = true (PFA فروخته‌شده، لایه‌ی ۱): پکیج فروش (۳/۴) مقدم. false (گره‌های زیر لایه‌ی ۱ بسته‌بندی، بدون کانال):
        /// BOM غیر پکیج (۱/۲) مقدم؛ اگر فقط پکیج فروش بود همان (Explode هشدار می‌دهد).
        /// </summary>
        public static Dictionary<int, ErpBom> PickDayBoms(IEnumerable<ErpBom> boms, bool preferSalesPackage = true)
            => boms
                .GroupBy(b => b.ProductFeatureApplicabilityId)
                .ToDictionary(g => g.Key, g => g
                    .OrderByDescending(b => ErpBomTypes.IsSalesPackage(b.Type) == preferSalesPackage ? 1 : 0)
                    .ThenByDescending(b => b.ApplyingDate ?? "", StringComparer.Ordinal)
                    .ThenByDescending(b => b.Version)
                    .ThenByDescending(b => b.Id)
                    .First());

        public static Task<List<ErpIngredient>> ReadIngredientsAsync(IErpClient erp, int pfaId, DateOnly date)
            => ReadPagedAsync<ErpIngredient>(erp,
                "product-feature-applicabilities/" + pfaId.ToString(CultureInfo.InvariantCulture) + "/boms/" + Day(date) + "/ingredients");

        public static Task<List<T>> ReadCatalogAsync<T>(IErpClient erp, string path) => ReadPagedAsync<T>(erp, path);

        /// <summary>ضریب تبدیل from→to (یا عکسِ to→from)؛ null = تعریف نشده. خطای غیر احراز هویت = تعریف نشده (مثل خواننده‌ی قیمت‌گذاری).</summary>
        public static async Task<decimal?> ConversionRateAsync(IErpClient erp, int from, int to)
        {
            var direct = await RateAsync(erp, from, to);
            if (direct is > 0) return direct;
            var reverse = await RateAsync(erp, to, from);
            return reverse is > 0 ? 1m / reverse.Value : null;
        }

        private static async Task<decimal?> RateAsync(IErpClient erp, int from, int to)
        {
            try
            {
                var result = Unwrap(await erp.GetAsync("unit-of-measures/" + from.ToString(CultureInfo.InvariantCulture) + "/conversions/" + to.ToString(CultureInfo.InvariantCulture)));
                if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("rate", out var rate)) return null;
                if (rate.ValueKind == JsonValueKind.Number && rate.TryGetDecimal(out var d)) return d;
                if (rate.ValueKind == JsonValueKind.String && decimal.TryParse(rate.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var s)) return s;
                return null;
            }
            catch (Exception ex) when (ex is ErpRequestFailedException || ex is Infrastructure.ErpClient.ErpException { IsAuthFailure: false, StatusCode: >= 400 and < 500 })
            {
                return null;
            }
        }

        /// <summary>سند (رسید/حواله) تأییدشده‌ی یک روز با ردیف‌هایش.</summary>
        public sealed class DayDocument
        {
            public int Id { get; init; }
            public string ReferenceNo { get; init; } = string.Empty;
            public int? Purpose { get; init; }
            public string PurposeTitle { get; init; } = string.Empty;
            public int? Status { get; init; }
            public string Description { get; init; } = string.Empty;
            public List<(int ItemId, string Name, int UnitId, decimal Qty)> Lines { get; } = new();
        }

        /// <summary>وضعیت‌های «زنده»ی حواله (موقت ۱، تأیید ۲)؛ بقیه (رد/باطل) کنار گذاشته می‌شوند. بدون وضعیت = زنده.</summary>
        internal static bool IsLiveStatus(int? status) => status is null or 1 or ConfirmedStatus;

        private static DayDocument ParseDocument(JsonElement el)
        {
            var doc = new DayDocument
            {
                Id = Int(el, "id") ?? 0,
                ReferenceNo = Str(el, "referenceNo"),
                Purpose = Int(el, "purpose"),
                PurposeTitle = Str(el, "purposeTitle"),
                Status = Int(el, "status"),
                Description = Str(el, "description")
            };
            if (el.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var line in items.EnumerateArray())
                {
                    if (Int(line, "productFeatureApplicabilityId") is not int pfa) continue;
                    doc.Lines.Add((pfa, Str(line, "productFeatureApplicabilityTitle"), Int(line, "unitId") ?? 0, Dec(line, "qty")));
                }
            }
            return doc;
        }

        /// <summary>رسیدها یا حواله‌های تأییدشده (Status=2) یک شعبه در یک روز، همه‌ی صفحه‌ها (فهرست ناقص = خطا).</summary>
        public static async Task<List<DayDocument>> ReadConfirmedDayDocumentsAsync(IErpClient erp, string kind, int facilityId, DateOnly date)
        {
            var path = kind + "?FacilityId=" + facilityId.ToString(CultureInfo.InvariantCulture) +
                       "&Status=" + ConfirmedStatus.ToString(CultureInfo.InvariantCulture) +
                       "&IncludeItems=true" + DayWindow(date) +
                       "&SortDirection=2&SortPropertyName=Id";
            var read = await ErpPagedReader.ReadAllAsync(erp, path, ErpPagedReader.KeyOf("id"), new ErpPagedReader.Options { ThrowOnFailure = false });
            if (!read.Complete) throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);

            var docs = new List<DayDocument>();
            foreach (var el in read.Rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                // ایمنی: اگر ERP پارامتر Status را نادیده بگیرد، فقط تأییدشده‌ها؛ و فقط سندهای خود همان روز تهران
                if (Int(el, "status") is int s && s != ConfirmedStatus) continue;
                if (!OnDay(el, date)) continue;
                docs.Add(ParseDocument(el));
            }
            return docs;
        }

        /// <summary>شناسه و وضعیت حواله با شماره‌ی سند (برای تأیید بعد از POST)؛ null = پیدا نشد.</summary>
        public static async Task<(int Id, int? Status)?> FindIssuanceByReferenceAsync(IErpClient erp, int facilityId, string referenceNo)
        {
            var path = "issuances?FacilityId=" + facilityId.ToString(CultureInfo.InvariantCulture) + "&ReferenceNo=" + Uri.EscapeDataString(referenceNo) +
                       "&SortDirection=2&SortPropertyName=Id";
            // فهرست ناقص = خطای خواندن (نه «پیدا نشد»)
            var read = await ErpPagedReader.ReadAllAsync(erp, path, ErpPagedReader.KeyOf("id"), new ErpPagedReader.Options { PageSize = 50, ThrowOnFailure = false });
            if (!read.Complete) throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            foreach (var el in read.Rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                if (!string.Equals(Str(el, "referenceNo").Trim(), referenceNo.Trim(), StringComparison.Ordinal)) continue;
                if (Int(el, "id") is not int i) continue;
                return (i, Int(el, "status"));
            }
            return null;
        }

        /// <summary>
        /// حواله‌های فروش (purpose 9) «زنده» (موقت/تأیید، نه رد/باطل) یک شعبه در یک روز با ردیف‌ها و توضیحات
        /// (برای «بررسی» بعد از نتیجه‌ی نامعلوم). فهرست ناقص = خطا.
        /// </summary>
        public static async Task<List<DayDocument>> FindSalesIssuancesAsync(IErpClient erp, int facilityId, DateOnly date)
        {
            var path = "issuances?FacilityId=" + facilityId.ToString(CultureInfo.InvariantCulture) +
                       "&Purpose=" + ConsumptionVarianceService.SalesPurpose.ToString(CultureInfo.InvariantCulture) +
                       "&IncludeItems=true" + DayWindow(date) + "&SortDirection=2&SortPropertyName=Id";
            var read = await ErpPagedReader.ReadAllAsync(erp, path, ErpPagedReader.KeyOf("id"), new ErpPagedReader.Options { ThrowOnFailure = false });
            if (!read.Complete) throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            var list = new List<DayDocument>();
            foreach (var el in read.Rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                if (Int(el, "purpose") is int p && p != ConsumptionVarianceService.SalesPurpose) continue;
                if (Int(el, "id") is not int) continue;
                if (!OnDay(el, date)) continue;
                var doc = ParseDocument(el);
                if (!IsLiveStatus(doc.Status)) continue;
                list.Add(doc);
            }
            return list;
        }
    }
}
