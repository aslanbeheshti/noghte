using System.Collections.Concurrent;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>
    /// موتور قیمت‌گذاری BOM چندسطحی (پورت makeEngine از نمونه‌ی ns-shemroon-pricing.html) با دو روش:
    /// «آخرین قیمت خرید» و «میانگین متحرک». قیمت مواد اولیه از یک IPriceSource می‌آید (PricingEngine.PriceSources.cs):
    /// App (پیش‌فرض) = محاسبه داخل اپ از فاکتورهای خرید تأییدشده و گردش قلم موجودی انبار مبنا؛
    /// Erp = last-purchase-price و کاردکس مالی ERP (روش فاز ۱، بدون تغییر).
    /// اجزای BOM از product-feature-applicabilities/{id}/boms/{date}/ingredients خوانده می‌شوند، چون boms/{date} آن‌ها را null می‌دهد.
    ///
    /// اصلاحات نسبت به نمونه:
    /// - کلید کش هر کالا = productId + فهرست مرتب PFAها (هر خط BOM با واریانت‌های خودش قیمت می‌خورد).
    /// - اجرا سه مرحله دارد: (۱) پیمایش همگام ساختار و جمع‌کردن داده‌های لازم، (۲) خواندن هم‌زمان از ERP
    ///   با سقف ۶ درخواست، (۳) محاسبه‌ی همگام. پس حلقه‌ی BOM هیچ‌وقت باعث بن‌بست await نمی‌شود.
    /// - «ناقص بودن» از زیرشاخه‌ها به بالا منتقل می‌شود و هر ردیف همه‌ی هشدارهای درختش را نگه می‌دارد.
    /// - خطای کلی ERP (شبکه/احراز هویت) کل اجرا را متوقف می‌کند؛ نبودِ داده‌ی یک کالا فقط هشدار است.
    /// </summary>
    public partial class PricingEngine
    {
        private readonly IErpReader _reader;
        private readonly PricingEngineOptions _o;
        private readonly HashSet<string>? _zeroCodes;
        private readonly HashSet<string>? _bomExcluded;

        // کاتالوگ
        private Dictionary<int, ErpProduct> _products = new();
        private Dictionary<int, ErpPfa> _pfas = new();
        private Dictionary<int, List<ErpPfa>> _pfasByProduct = new();
        private Dictionary<int, ErpBom> _boms = new();
        private readonly Dictionary<int, string> _unitTitles = new();
        private PeriodInfo? _period;

        // BOMهایی که اجزایشان از ERP خوانده نشد (ردیف ناقص با هشدار)
        private readonly HashSet<int> _ingredientsFailed = new();

        // BOMهایی که همه‌ی اجزای همراه boms/{date} «حذف‌شده از BOM» بود: خالی‌اند ولی دوباره از ERP خوانده نمی‌شوند
        private readonly HashSet<int> _ingredientsFinal = new();

        // BOMهایی که اجزا داشتند ولی همه «حذف‌شده از BOM» بودند (مثلاً یخ = فقط آب): بها ۰ و کامل، بدون هشدار «BOM خالی»
        private readonly HashSet<int> _emptiedByExclusion = new();

        // منبع قیمت مواد اولیه (ERP یا داخل اپ)
        private readonly IPriceSource _source;

        // داده‌های پیش‌خوانده از ERP
        private readonly ConcurrentDictionary<(int From, int To), decimal?> _conversions = new();

        // کش محاسبه
        private readonly Dictionary<string, NodeCost> _memo = new();

        public PricingEngine(IErpReader reader, PricingEngineOptions options)
        {
            _reader = reader;
            _o = options;
            // «کالاهای بی‌هزینه»: یکسان‌سازی (ارقام، trim، حروف بزرگ)؛ خالی = null (خاموش)
            var zero = options.ZeroCostCodes?.Select(ZeroCostCodeList.Normalize).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);
            _zeroCodes = zero is { Count: > 0 } ? zero : null;
            // «کالاهای حذف‌شده از BOM»: همان یکسان‌سازی؛ خالی = null (خاموش)
            var excluded = options.BomExcludedCodes?.Select(ZeroCostCodeList.Normalize).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);
            _bomExcluded = excluded is { Count: > 0 } ? excluded : null;
            if (options.FixedRawPrices != null && !options.ComputeHifo)
                throw new ArgumentException("FixedRawPrices فقط با ComputeHifo روشن معنا دارد.", nameof(options));
            // FixedRawPrices (مدل دوم فودکاست): قیمت مواد اولیه فقط از نقشه‌ی داده‌شده؛ هیچ قیمت/گردشی از ERP خوانده نمی‌شود
            _source = options.FixedRawPrices != null ? new FixedPriceSource()
                : options.PriceSource == PriceSources.Erp ? new ErpPriceSource(this) : new AppPriceSource(this);
        }

        /// <summary>تاریخ خواندن BOMها و اجزایشان: BomDate (مدل دوم) وگرنه همان تاریخ مبنا.</summary>
        private DateOnly BomDay => _o.BomDate ?? _o.Date;

        /// <summary>پیام «هیچ BOMی برای این تاریخ» (مدل دوم فقط همین خطا را «بدون BOM» حساب می‌کند)</summary>
        internal const string NoBomsMessage = "هیچ BOMی برای این تاریخ در ERP پیدا نشد.";

        private bool IsErp => _source is ErpPriceSource;

        public async Task<PricingRunResult> RunAsync(IProgress<PricingProgress>? progress = null, CancellationToken ct = default)
        {
            progress?.Report(new PricingProgress { Message = "در حال دریافت کالاها و BOMها از ERP…" });

            var productsTask = _reader.GetProductsAsync(ct);
            var pfasTask = _reader.GetPfasAsync(ct);
            var bomsTask = _reader.GetBomsAsync(BomDay, ct);
            // دوره‌ی مالی فقط برای کاردکس ERP لازم است
            var periodsTask = IsErp ? _reader.GetFinancialPeriodsAsync(ct) : Task.FromResult(new List<ErpFinancialPeriod>());
            // موجودی انبار مبنا (= انبار مرکزی) در تاریخ مبنا: مواد اولیه‌ی موجود در انبار هم ردیف قیمت می‌گیرند (فاکتور شعب)
            var stockTask = _o.FacilityId is int stockFacility
                ? ReadStockAsync(stockFacility, ct)
                : Task.FromResult<List<ErpInventoryItem>?>(null);
            await Task.WhenAll(productsTask, pfasTask, bomsTask, periodsTask, stockTask);

            Ingest(new PricingCatalog
            {
                Products = productsTask.Result,
                Pfas = pfasTask.Result,
                Boms = bomsTask.Result,
                Periods = periodsTask.Result
            });

            var result = new PricingRunResult { Date = _o.Date, Period = _period };
            if (IsErp && _period == null) result.RunWarnings.Add(PricingWarnings.NoPeriod);
            if (_o.FacilityId == null) result.RunWarnings.Add(PricingWarnings.NoFacility);
            var stock = stockTask.Result;
            if (_o.FacilityId != null && stock == null) result.RunWarnings.Add(PricingWarnings.StockUnavailable);
            _source.UseStock(stock);

            var targets = _boms.Keys.Where(id => _pfas.ContainsKey(id)).OrderBy(id => id).ToList();
            if (targets.Count == 0)
            {
                throw new PricingException(NoBomsMessage);
            }

            // مرحله‌ی ۰: اجزای BOMها (به ازای هر PFA)
            await LoadIngredientsAsync(progress, ct);

            // مرحله‌ی ۱: داده‌های لازم
            var needs = new Needs();
            foreach (var pfaId in targets)
            {
                var pf = _pfas[pfaId];
                CollectPfa(pfaId, new List<int> { pf.ProductId }, needs, new HashSet<string>());
            }

            // ردیف‌های ماده اولیه: اجتماع PFAهای برگ BOMها و PFAهای خام موجود در انبار مبنا
            var rawTargets = RawTargets(needs, stock);

            // کالاهای BOM‌دارِ موجود در انبار مبنا: گردش خودشان هم خوانده می‌شود (فقط App؛ میانگین متحرک خود کالا)
            foreach (var pfaId in targets) _source.AddBom(pfaId, needs);
            if (!IsErp && _o.FacilityId != null && stock == null) result.RunWarnings.Add(PricingWarnings.StockUnavailableBomWalk);

            // مرحله‌ی ۲: خواندن هم‌زمان
            await PrefetchAsync(needs, progress, ct);

            // مرحله‌ی ۳: محاسبه
            progress?.Report(new PricingProgress { Message = "در حال محاسبه‌ی بهای تمام‌شده…", Done = 0, Total = targets.Count + rawTargets.Count });
            foreach (var pfaId in targets)
            {
                ct.ThrowIfCancellationRequested();
                result.Rows.Add(BuildRow(pfaId));
            }
            foreach (var pfaId in rawTargets)
            {
                ct.ThrowIfCancellationRequested();
                result.Rows.Add(BuildRawRow(pfaId));
            }

            // ترتیب: نیمه‌ساخته ← نهایی ← ماده اولیه
            result.Rows = result.Rows
                .OrderBy(r => r.Kind == ProductKinds.Semi ? 0 : r.Kind == ProductKinds.Raw ? 2 : 1)
                .ThenBy(r => r.Code, StringComparer.Ordinal)
                .ThenBy(r => r.PfaId)
                .ToList();
            return result;
        }

        /// <summary>
        /// PFAهای ماده اولیه برای ردیف‌های Kind=raw: هر PFA برگ که در BOMها قیمت خورده، به‌علاوه‌ی هر PFA فعالِ
        /// انبار مبنا که کالایش BOM ندارد. موارد انبار به نیازهای پیش‌خوانی (آخرین قیمت، کاردکس) اضافه می‌شوند.
        /// </summary>
        private List<int> RawTargets(Needs needs, List<ErpInventoryItem>? stock)
        {
            var raw = new HashSet<int>(needs.LastPricePfas.Where(id => _pfas.ContainsKey(id)));
            if (stock != null)
            {
                foreach (var item in stock)
                {
                    if (!item.IsActive || item.PfaId is not int pfaId || !_pfas.TryGetValue(pfaId, out var pf)) continue;
                    if (_boms.ContainsKey(pfaId) || BomPfaFor(pf.ProductId, new[] { pfaId }) != null) continue;
                    raw.Add(pfaId);
                    _source.AddRaw(pf.ProductId, new[] { pfaId }, needs);
                }
            }
            return raw.OrderBy(id => id).ToList();
        }

        /// <summary>
        /// موجودی انبار مبنا فقط ردیف‌های ماده اولیه‌ی اضافه می‌سازد؛ هر خطای ERP (حتی کلی) اجرا را متوقف نمی‌کند
        /// و null برمی‌گرداند (هشدار StockUnavailable). لغو درخواست بالا می‌رود.
        /// </summary>
        private async Task<List<ErpInventoryItem>?> ReadStockAsync(int facilityId, CancellationToken ct)
        {
            try
            {
                return await _reader.GetInventoryItemsAsync(facilityId, _o.Date, ct);
            }
            catch (ErpException)
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ catalog

        internal void Ingest(PricingCatalog c)
        {
            _products = c.Products.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            _pfas = c.Pfas.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            _pfasByProduct = c.Pfas.GroupBy(p => p.ProductId).ToDictionary(g => g.Key, g => g.ToList());

            // اگر برای یک PFA چند BOM برگشت، جدیدترین (تاریخ اعمال، بعد نسخه) مبناست
            _boms = c.Boms
                .GroupBy(b => b.ProductFeatureApplicabilityId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(b => b.ApplyingDate ?? "", StringComparer.Ordinal)
                          .ThenByDescending(b => b.Version)
                          .ThenByDescending(b => b.Id)
                          .First());

            foreach (var p in c.Products) AddUnit(p.UnitId, p.UnitTitle);
            foreach (var p in c.Pfas) AddUnit(p.UnitId, p.UnitTitle);
            foreach (var b in c.Boms)
                foreach (var i in b.Ingredients ?? new List<ErpIngredient>()) AddUnit(i.UnitId, i.UnitTitle);

            // «کالاهای حذف‌شده از BOM»: اجزای همراه boms/{date} (اگر ERP داد) همین‌جا پالایش می‌شوند
            if (_bomExcluded != null)
            {
                foreach (var (pfaId, b) in _boms)
                {
                    if (b.Ingredients is not { Count: > 0 } list) continue;
                    var kept = DropExcluded(list);
                    if (kept.Count == list.Count) continue;
                    b.Ingredients = kept;
                    if (kept.Count == 0)
                    {
                        _ingredientsFinal.Add(pfaId);
                        _emptiedByExclusion.Add(pfaId);
                    }
                }
            }

            _period = IsErp ? ResolvePeriod(c.Periods, _o.Date, _o.FixedPeriodId) : null;
        }

        /// <summary>اجزای BOM یک PFA (بعد از LoadIngredientsAsync هیچ‌وقت null نیست).</summary>
        private List<ErpIngredient> Ingredients(int bomPfaId) => _boms[bomPfaId].Ingredients ?? new List<ErpIngredient>();

        /// <summary>
        /// مرحله‌ی ۰: ERP واقعی در boms/{date} اجزا را null می‌دهد؛ برای هر BOM بدون جزء، اجزا به ازای PFA خوانده می‌شوند
        /// (حداکثر ۶ هم‌زمان). خطای غیرکلی برای یک PFA = BOM خالی + ردیف ناقص با هشدار؛ خطای کلی اجرا را متوقف می‌کند.
        /// </summary>
        private async Task LoadIngredientsAsync(IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            var need = _boms.Where(kv => kv.Value.Ingredients is null or { Count: 0 }).Select(kv => kv.Key).OrderBy(x => x).ToList();
            await ReadIngredientsAsync(need, progress, ct);
        }

        /// <summary>اجزای این PFAها از ERP (حداکثر ۶ هم‌زمان)؛ خطای غیرکلی = BOM خالی + ردیف ناقص با هشدار.</summary>
        private async Task ReadIngredientsAsync(List<int> need, IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            need = need.Where(id => !_ingredientsFinal.Contains(id)).ToList();
            if (need.Count == 0) return;

            var read = new ConcurrentDictionary<int, List<ErpIngredient>?>();
            await RunGatedAsync(
                need.Select(pfaId => (Func<CancellationToken, Task>)(async token =>
                    read[pfaId] = await _reader.GetBomIngredientsAsync(pfaId, BomDay, token))).ToList(),
                "دریافت اجزای BOMها از ERP", progress, ct);

            foreach (var pfaId in need)
            {
                var list = read.TryGetValue(pfaId, out var l) ? l : null;
                if (list == null) _ingredientsFailed.Add(pfaId);
                foreach (var i in list ?? new List<ErpIngredient>()) AddUnit(i.UnitId, i.UnitTitle);
                var kept = DropExcluded(list ?? new List<ErpIngredient>());
                _boms[pfaId].Ingredients = kept;
                if (list is { Count: > 0 } && kept.Count == 0)
                {
                    _ingredientsFinal.Add(pfaId);
                    _emptiedByExclusion.Add(pfaId);
                }
            }
        }

        /// <summary>BOM خالی واقعی (نه خالی‌شده با «کالاهای حذف‌شده از BOM») — برای هشدار EmptyBom.</summary>
        private bool IsEmptyBom(int bomPfaId) => Ingredients(bomPfaId).Count == 0 && !_emptiedByExclusion.Contains(bomPfaId);

        /// <summary>
        /// «کالاهای حذف‌شده از BOM» (تنظیمات): ردیفی که کد کالایش، یا کد همه‌ی واریانت‌های شناخته‌شده‌ی نامزدش، در فهرست است کنار
        /// گذاشته می‌شود؛ هر BOM جدا پالایش می‌شود پس در هر لایه. فهرست خاموش یا بدون حذف = همان فهرست.
        /// </summary>
        private List<ErpIngredient> DropExcluded(List<ErpIngredient> list)
        {
            if (_bomExcluded == null || list.Count == 0) return list;
            var kept = list.Where(i => !IsBomExcluded(i.ProductId, i.ProductFeatureApplicabilities)).ToList();
            return kept.Count == list.Count ? list : kept;
        }

        private bool IsBomExcluded(int productId, List<int>? pfaIds)
        {
            var set = _bomExcluded;
            if (set == null) return false;
            if (_products.TryGetValue(productId, out var p) && ZeroCostCodeList.Contains(set, p.Code)) return true;
            var known = CandidatePfas(productId, pfaIds).Where(_pfas.ContainsKey).ToList();
            return known.Count > 0 && known.All(id => ZeroCostCodeList.Contains(set, _pfas[id].Code));
        }

        private void AddUnit(int id, string? title)
        {
            if (id > 0 && !string.IsNullOrWhiteSpace(title) && !_unitTitles.ContainsKey(id)) _unitTitles[id] = title!;
        }

        private string UnitName(int id) => _unitTitles.TryGetValue(id, out var t) ? t : "#" + id;

        /// <summary>
        /// دوره‌ی مالی اجرا: دوره‌ی ثابت تنظیمات (اگر هست) وگرنه دوره‌ای که تاریخ مبنا در آن است.
        /// (صفحه‌ی موجودی ابتدای دوره و PricingRunService هم از همین استفاده می‌کنند.)
        /// </summary>
        internal static PeriodInfo? ResolvePeriod(List<ErpFinancialPeriod> periods, DateOnly date, int? fixedPeriodId)
        {
            PeriodInfo ToInfo(ErpFinancialPeriod p) => new()
            {
                Id = p.Id,
                Title = string.IsNullOrWhiteSpace(p.Title) ? "دوره " + p.Id : p.Title!,
                StartDay = TehranTime.DayOf(p.StartDate),
                EndDay = TehranTime.DayOf(p.EndDate)
            };

            if (fixedPeriodId is int fixedId)
            {
                var p = periods.FirstOrDefault(x => x.Id == fixedId);
                return p != null ? ToInfo(p) : new PeriodInfo { Id = fixedId, Title = "دوره " + fixedId };
            }

            var match = periods
                .Select(ToInfo)
                .FirstOrDefault(p => p.StartDay != null && p.EndDay != null && p.StartDay <= date && date <= p.EndDay);
            return match;
        }

        internal string KindOf(ErpProduct? product, bool hasBom)
        {
            var t = product?.Type.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (t != null && t == _o.TypeFinal) return ProductKinds.Final;
            if (t != null && t == _o.TypeSemi) return ProductKinds.Semi;
            return hasBom ? ProductKinds.Semi : ProductKinds.Raw;
        }

        /// <summary>
        /// مبنای واحد — تنها جایی که unitFactor اعمال می‌شود (تصمیم ۲۰۲۶-۱۰-۰۳):
        /// مقدارِ «به ازای ۱ واحد PFA» (fee آخرین خرید، یا جمع BOM که به ازای ۱ واحد PFA است) ÷ unitFactor.
        /// اگر بعد از مقایسه با داده‌ی واقعی ERP مبنا عوض شد، فقط همین متد اصلاح شود.
        /// </summary>
        internal static decimal UnitBasis(decimal perPfaUnit, decimal unitFactor)
        {
            return unitFactor > 0 ? perPfaUnit / unitFactor : perPfaUnit;
        }

        private decimal FactorOf(int pfaId) => _pfas.TryGetValue(pfaId, out var p) ? p.UnitFactor : 1m;

        /// <summary>واحد پایه‌ی کالای یک PFA (واحد محصول، وگرنه واحد PFA).</summary>
        private int ProductUnitOfPfa(int pfaId)
        {
            if (!_pfas.TryGetValue(pfaId, out var pf)) return 0;
            return _products.TryGetValue(pf.ProductId, out var p) && p.UnitId > 0 ? p.UnitId : pf.UnitId;
        }

        private static string Key(int productId, IReadOnlyCollection<int>? pfaIds)
        {
            if (pfaIds == null || pfaIds.Count == 0) return productId + "|*";
            return productId + "|" + string.Join(",", pfaIds.Distinct().OrderBy(x => x));
        }

        private List<int> CandidatePfas(int productId, IReadOnlyCollection<int>? pfaIds)
        {
            if (pfaIds != null && pfaIds.Count > 0) return pfaIds.Distinct().ToList();
            return _pfasByProduct.TryGetValue(productId, out var list) ? list.Select(p => p.Id).ToList() : new List<int>();
        }

        /// <summary>PFA دارای BOM برای این کالا: اول از واریانت‌های خط BOM، بعد از همه‌ی واریانت‌های کالا.</summary>
        private int? BomPfaFor(int productId, IReadOnlyCollection<int>? pfaIds)
        {
            var all = CandidatePfas(productId, pfaIds);
            if (_pfasByProduct.TryGetValue(productId, out var list)) all.AddRange(list.Select(p => p.Id));
            foreach (var id in all)
            {
                if (_boms.ContainsKey(id)) return id;
            }
            return null;
        }

        private int ProductUnit(int productId, ErpIngredient ing)
            => _products.TryGetValue(productId, out var p) && p.UnitId > 0 ? p.UnitId : ing.UnitId;

        // ------------------------------------------------------------------ phase 1: collect

        private sealed class Needs
        {
            public readonly HashSet<int> LastPricePfas = new();
            public readonly HashSet<int> KardexProducts = new();
            public readonly HashSet<(int, int)> Conversions = new();
            /// <summary>فقط App: PFAهای دارای BOM که گردش خودشان در انبار مبنا خوانده می‌شود</summary>
            public readonly HashSet<int> BomPfas = new();
        }

        private void CollectPfa(int pfaId, List<int> stack, Needs needs, HashSet<string> visited)
        {
            foreach (var ing in Ingredients(pfaId))
            {
                var childUnit = ProductUnit(ing.ProductId, ing);
                if (ing.UnitId > 0 && childUnit > 0 && ing.UnitId != childUnit) needs.Conversions.Add((ing.UnitId, childUnit));
                CollectProduct(ing.ProductId, ing.ProductFeatureApplicabilities, stack, needs, visited);
            }
        }

        private void CollectProduct(int productId, List<int>? pfaIds, List<int> stack, Needs needs, HashSet<string> visited)
        {
            if (stack.Contains(productId)) return;
            if (!visited.Add(Key(productId, pfaIds))) return;

            var bomPfa = BomPfaFor(productId, pfaIds);
            if (bomPfa is int bp)
            {
                stack.Add(productId);
                CollectPfa(bp, stack, needs, visited);
                stack.RemoveAt(stack.Count - 1);
                return;
            }

            _source.AddRaw(productId, CandidatePfas(productId, pfaIds), needs);
        }

        // ------------------------------------------------------------------ phase 2: prefetch

        private Task PrefetchAsync(Needs needs, IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            var work = new List<Func<CancellationToken, Task>>();
            work.AddRange(_source.Prefetch(needs));

            foreach (var (from, to) in needs.Conversions)
                work.Add(async token =>
                {
                    var rate = await _reader.GetConversionRateAsync(from, to, token);
                    if (rate is not > 0)
                    {
                        var reverse = await _reader.GetConversionRateAsync(to, from, token);
                        rate = reverse is > 0 ? 1m / reverse.Value : null;
                    }
                    _conversions[(from, to)] = rate;
                });

            return RunGatedAsync(work, IsErp ? "دریافت قیمت‌ها و کاردکس‌ها از ERP" : "دریافت گردش انبار مبنا از ERP", progress, ct);
        }

        /// <summary>
        /// کارها را با سقف MaxConcurrency (۶) هم‌زمان اجرا می‌کند و پیشرفت را گزارش می‌دهد.
        /// اولین خطای واقعی بقیه را لغو می‌کند و همان خطا (نه OperationCanceled) پرتاب می‌شود.
        /// </summary>
        private async Task RunGatedAsync(IReadOnlyCollection<Func<CancellationToken, Task>> work, string message,
            IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            var total = work.Count;
            var done = 0;
            using var gate = new SemaphoreSlim(Math.Max(1, _o.MaxConcurrency));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token = cts.Token;

            async Task Run(Func<CancellationToken, Task> item)
            {
                await gate.WaitAsync(token);
                try
                {
                    await item(token);
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    cts.Cancel(); // اولین خطای کلی بقیه را متوقف می‌کند
                    throw;
                }
                finally
                {
                    gate.Release();
                }
                var d = Interlocked.Increment(ref done);
                progress?.Report(new PricingProgress { Message = message, Done = d, Total = total });
            }

            progress?.Report(new PricingProgress { Message = message, Done = 0, Total = total });
            var tasks = work.Select(Run).ToList();

            try
            {
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // یکی از کارها با خطای واقعی شکست خورد و بقیه لغو شدند؛ خطای واقعی را پرتاب کن
                var real = tasks.Where(t => t.IsFaulted).Select(t => t.Exception!.GetBaseException()).FirstOrDefault();
                if (real != null) throw real;
                throw;
            }
        }

        // ------------------------------------------------------------------ phase 3: compute

        private sealed class NodeCost
        {
            public string Kind = ProductKinds.Raw;
            public int? BomPfaId;
            public decimal? UnitLast;
            public decimal? UnitAvg;
            public bool IncompleteLast;
            public bool IncompleteAvg;
            public bool HasCycle;
            /// <summary>میانگین از گردش خود کالا (CostNode.AvgFromOwnWalk؛ فقط نمایشی)</summary>
            public bool AvgFromOwnWalk;
            public List<string> Warnings = new();
            public List<CostNode> Lines = new();

            // مسیر HIFO (فقط ComputeHifo)
            public decimal? UnitLast3;
            public int Last3Count;
            public decimal? UnitHifo;
            public string? HifoSource;
            public bool IncompleteHifo;
            public List<string> HifoWarnings = new();
        }

        private sealed class BomSum
        {
            public decimal SumLast;
            public decimal SumAvg;
            public bool AnyLast;
            public bool AnyAvg;
            public bool IncompleteLast;
            public bool IncompleteAvg;
            public bool HasCycle;
            public List<CostNode> Lines = new();

            // مسیر HIFO (فقط ComputeHifo)
            public decimal SumHifo;
            public bool AnyHifo;
            public bool IncompleteHifo;
        }

        private sealed class MovingAverageResult
        {
            public decimal? Value;
            /// <summary>فقط App: مانده‌ی پایانی پیمایش (واحد پایه)</summary>
            public decimal Qty;
            public List<string> Warnings = new();
        }

        private PricedRow BuildRow(int pfaId)
        {
            var pf = _pfas[pfaId];
            _products.TryGetValue(pf.ProductId, out var pr);

            var sum = SumBom(pfaId, new List<int> { pf.ProductId });
            var factor = pf.UnitFactor;
            var ingredientsFailed = _ingredientsFailed.Contains(pfaId);
            // کالای BOM‌دارِ موجود در انبار مبنا: میانگین = پیمایش گردش خودش؛ درخت (Children) همان BOM روز مبنا برای مقایسه
            var own = _source.OwnWalk(pfaId);
            var useOwn = own is { Usable: true };

            var row = new PricedRow
            {
                PfaId = pfaId,
                ProductId = pf.ProductId,
                Code = pf.Code ?? pr?.Code ?? string.Empty,
                Title = pf.Title ?? pr?.Title ?? pf.ProductTitle ?? ("#" + pfaId),
                Kind = KindOf(pr, true),
                // UnitBasis قیمت را به ازای واحد پایه‌ی کالا برمی‌گرداند؛ برچسب واحد هم همان باشد
                Unit = (pf.UnitFactor is > 0 and not 1m ? pr?.UnitTitle : null) ?? pf.UnitTitle ?? pr?.UnitTitle ?? string.Empty,
                LastPrice = sum.AnyLast ? UnitBasis(sum.SumLast, factor) : null,
                AvgPrice = useOwn ? own!.Value : sum.AnyAvg ? UnitBasis(sum.SumAvg, factor) : null,
                IncompleteLast = sum.IncompleteLast || ingredientsFailed,
                IncompleteAvg = useOwn ? own!.Incomplete : sum.IncompleteAvg || ingredientsFailed,
                Waste = 0,
                Overhead = 0,
                Labor = 0
            };

            row.Detail = new CostNode
            {
                ProductId = pf.ProductId,
                PfaId = pfaId,
                Code = row.Code,
                Title = row.Title,
                Kind = row.Kind,
                Qty = 1,
                UnitTitle = row.Unit,
                UnitLast = row.LastPrice,
                UnitAvg = row.AvgPrice,
                LineLast = row.LastPrice,
                LineAvg = row.AvgPrice,
                IncompleteLast = row.IncompleteLast,
                IncompleteAvg = row.IncompleteAvg,
                // میانگین از گردش خود کالاست؛ میانگین اجزا (BOM روز مبنا) نمایش داده نمی‌شود تا دو عدد متفاوت دیده نشود
                Children = useOwn ? WithoutAverages(sum.Lines) : sum.Lines,
                AvgFromOwnWalk = useOwn
            };

            var warnings = new List<string>();
            if (ingredientsFailed) warnings.Add(PricingWarnings.BomIngredientsUnavailable);
            else if (IsEmptyBom(pfaId)) warnings.Add(PricingWarnings.EmptyBom);
            if (own != null)
            {
                warnings.Add(useOwn ? PricingWarnings.OwnStockAverage(own.Qty, own.Value, row.Unit) : PricingWarnings.OwnWalkUnavailable);
                warnings.AddRange(own.Warnings);
            }
            // هشدار ناقص بر اساس روش ناقص (فقط آخرین قیمت / فقط میانگین / هر دو)؛ پرچم‌ها دست نمی‌خورند
            if (PricingWarnings.IncompleteFor(row.IncompleteLast, row.IncompleteAvg, ingredientsFailed, useOwn) is string incompleteText) warnings.Add(incompleteText);
            if (IsErp && _o.Date < _o.Today) warnings.Add(PricingWarnings.LastPriceIsToday);
            // میانگین از گردش خود کالاست: هشدارهای پیمایش میانگین اجزا به ردیف منتقل نمی‌شوند (آخرین قیمت و ساختاری می‌مانند)
            CollectWarnings(sum.Lines, warnings, skipAverageWalk: useOwn);
            row.Warnings = warnings.Distinct().ToList();
            row.Detail.Warnings = row.Warnings;

            if (_o.ComputeHifo)
            {
                // HIFO کالای BOM‌دار همیشه از BOM تا مواد اولیه؛ میانگین گردش خود کالا وارد نمی‌شود (تصمیم ۳)
                row.HifoPrice = sum.AnyHifo ? UnitBasis(sum.SumHifo, factor) : null;
                row.HifoSource = HifoSources.Bom;
                row.IncompleteHifo = sum.IncompleteHifo || ingredientsFailed || !sum.AnyHifo;
                var hw = new List<string>();
                if (ingredientsFailed) hw.Add(PricingWarnings.BomIngredientsUnavailable);
                else if (IsEmptyBom(pfaId)) hw.Add(PricingWarnings.EmptyBom);
                if (row.IncompleteHifo) hw.Add(HifoWarnings.Incomplete);
                if (IsErp) hw.Add(HifoWarnings.ErpLast3);
                CollectHifoWarnings(sum.Lines, hw);
                row.HifoWarnings = hw.Distinct().ToList();
                row.Detail.UnitHifo = row.HifoPrice;
                row.Detail.LineHifo = row.HifoPrice;
                row.Detail.HifoSource = row.HifoSource;
                row.Detail.IncompleteHifo = row.IncompleteHifo;
                row.Detail.HifoWarnings = row.HifoWarnings;
                List<ChannelIngredient>? ingredients = row.IncompleteHifo || !HasKnownQuantities(sum.Lines) ? null : new();
                var (groups, channelWarnings) = ChannelGroupsOf(pfaId, sum.Lines, factor, ingredients);
                row.ChannelGroups = groups;
                if (groups != null) row.Detail.ChannelIngredients = ingredients;
                foreach (var w in channelWarnings) if (!row.HifoWarnings!.Contains(w)) row.HifoWarnings.Add(w);
            }
            return row;
        }

        public const string ChannelLinesMismatch = "هزینه‌ی کانال: ردیف‌های BOM با خطوط هزینه جفت نشدند؛ این غذا داده‌ی کانال ندارد.";

        /// <summary>
        /// هزینه‌ی کانال (فاز B): ردیف‌های سطح اول BOM انتخاب‌شده‌ی همین PFA، جفت با خطوط هزینه‌ی SumBom (همان ترتیب، و بررسی
        /// تعداد و شناسه‌ی کالای هر جفت؛ ناهمخوانی = null، یعنی بدون داده‌ی کانال، با هشدار). گروه‌بندی به (بسته‌بندی = ingredientType ۵،
        /// مجموعه‌ی کانال؛ [] یا null = همه، شناسه‌های همه نامعتبر = هیچ کانال با هشدار). هر گروه = UnitBasis(Σ LineHifo, unitFactor)،
        /// همان ریاضی HifoPrice. BOM غیر پکیج فروش = یک گروه «غذا، همه‌ی کانال‌ها». بازگشت، memo و HifoPrice دست نمی‌خورند.
        /// </summary>
        private (List<ChannelCostGroup>? Groups, List<string> Warnings) ChannelGroupsOf(int pfaId, List<CostNode> lines, decimal factor,
            List<ChannelIngredient>? ingredients)
            => GroupLines(_boms[pfaId], Ingredients(pfaId), lines, factor,
                ingredients == null ? null : (line, packaging, mask) =>
                    CollectChannelIngredients(line, UnitBasis(line.Qty, factor), packaging, mask, ingredients));

        private void CollectChannelIngredients(CostNode line, decimal quantity, bool packaging, int mask, List<ChannelIngredient> target)
        {
            if (line.HifoSource == HifoSources.Bom && line.PfaId is int bomPfa)
            {
                var multiplier = UnitBasis(quantity, FactorOf(bomPfa));
                foreach (var child in line.Children)
                    CollectChannelIngredients(child, multiplier * child.Qty, packaging, mask, target);
                return;
            }
            if (line.ProductId > 0 && line.UnitHifo is decimal rate)
                target.Add(new ChannelIngredient(line.ProductId, line.Code, line.Title, line.UnitTitle, mask, packaging, quantity, rate));
        }

        private static bool HasKnownQuantities(IEnumerable<CostNode> lines)
            => lines.All(line => line.HasKnownQuantity && HasKnownQuantities(line.Children));

        /// <summary>هسته‌ی <see cref="ChannelGroupsOf"/> (بدون حالت موتور؛ برای آزمون).</summary>
        internal static (List<ChannelCostGroup>? Groups, List<string> Warnings) GroupLines(ErpBom bom, List<ErpIngredient> ings, List<CostNode> lines, decimal factor,
            Action<CostNode, bool, int>? capture = null)
        {
            var warnings = new List<string>();
            if (ings.Count != lines.Count || ings.Where((ing, i) => ing.ProductId != lines[i].ProductId).Any())
            {
                warnings.Add(ChannelLinesMismatch);
                return (null, warnings);
            }
            var package = IsSalesPackageBom(bom, ings);
            var sums = new Dictionary<(bool Packaging, int Mask), decimal>();
            var order = new List<(bool, int)>();
            for (var i = 0; i < lines.Count; i++)
            {
                var ing = ings[i];
                var key = (false, 0);
                if (package)
                {
                    key = (ing.IngredientType == ErpBomTypes.PackagingIngredient, ChannelCostGroup.MaskOf(ing.SalesChannels));
                    var bad = ChannelCostGroup.InvalidIds(ing.SalesChannels);
                    if (bad.Count > 0)
                        warnings.Add("هزینه‌ی کانال: کانال نامعتبر در ردیف BOM «" + lines[i].Title + "» (" + string.Join("، ", bad) + ")" +
                                     (key.Item2 == ChannelCostGroup.NoChannelMask ? "؛ این ردیف در هیچ کانالی حساب نمی‌شود." : "؛ نادیده گرفته شد."));
                }
                if (!sums.ContainsKey(key)) { sums[key] = 0; order.Add(key); }
                capture?.Invoke(lines[i], key.Item1, key.Item2);
                sums[key] += lines[i].LineHifo ?? 0m;
            }
            if (order.Count == 0) return (new List<ChannelCostGroup> { new() { Packaging = false, Mask = 0, Cost = 0 } }, warnings);
            return (order.Select(k => new ChannelCostGroup { Packaging = k.Item1, Mask = k.Item2, Cost = UnitBasis(sums[k], factor) }).ToList(), warnings);
        }

        /// <summary>
        /// BOM پکیج فروش: نوع ۳ یا ۴. اگر ERP نوع را نداد (۰)، ردیفی با کانال یا نوع «بسته‌بندی» نشانه‌ی پکیج است
        /// (BOM خط تولید این فیلدها را خالی دارد).
        /// </summary>
        internal static bool IsSalesPackageBom(ErpBom bom, List<ErpIngredient> ings)
        {
            if (ErpBomTypes.IsSalesPackage(bom.Type)) return true;
            if (bom.Type != 0) return false;
            return ings.Any(i => i.SalesChannels is { Count: > 0 } || i.IngredientType == ErpBomTypes.PackagingIngredient);
        }

        private static void CollectHifoWarnings(List<CostNode> nodes, List<string> into)
        {
            foreach (var n in nodes)
            {
                foreach (var w in n.HifoWarnings ?? new List<string>())
                    if (w != PricingWarnings.ZeroCostItem) into.Add(n.Title + ": " + w);
                CollectHifoWarnings(n.Children, into);
            }
        }

        /// <summary>
        /// ردیف ماده اولیه (یک PFA بدون BOM): همان منطق RawCost برای همین یک PFA —
        /// آخرین قیمت = fee همان PFA ÷ unitFactor (UnitBasis)، میانگین = میانگین متحرک کالا در انبار مبنا.
        /// </summary>
        private PricedRow BuildRawRow(int pfaId)
        {
            var pf = _pfas[pfaId];
            _products.TryGetValue(pf.ProductId, out var pr);
            var cost = RawCost(pf.ProductId, new List<int> { pfaId });

            var row = new PricedRow
            {
                PfaId = pfaId,
                ProductId = pf.ProductId,
                Code = pf.Code ?? pr?.Code ?? string.Empty,
                Title = pf.Title ?? pr?.Title ?? pf.ProductTitle ?? ("#" + pfaId),
                Kind = KindOf(pr, false), // معمولاً raw؛ اگر نوع کالا در ERP نیمه‌ساخته/نهایی است همان
                Unit = (pf.UnitFactor is > 0 and not 1m ? pr?.UnitTitle : null) ?? pf.UnitTitle ?? pr?.UnitTitle ?? string.Empty,
                LastPrice = cost.UnitLast,
                AvgPrice = cost.UnitAvg,
                Waste = 0,
                Overhead = 0,
                Labor = 0
            };

            var warnings = new List<string>(cost.Warnings);
            if (pr == null) warnings.Add(PricingWarnings.UnknownProduct);
            if (IsErp && _o.Date < _o.Today) warnings.Add(PricingWarnings.LastPriceIsToday);
            row.Warnings = warnings.Distinct().ToList();
            row.Detail = new CostNode
            {
                ProductId = pf.ProductId,
                PfaId = pfaId,
                Code = row.Code,
                Title = row.Title,
                Kind = row.Kind,
                Qty = 1,
                UnitTitle = row.Unit,
                UnitLast = row.LastPrice,
                UnitAvg = row.AvgPrice,
                LineLast = row.LastPrice,
                LineAvg = row.AvgPrice,
                Warnings = row.Warnings
            };

            if (_o.ComputeHifo)
            {
                row.Last3Price = cost.UnitLast3;
                row.Last3Count = cost.Last3Count;
                row.HifoPrice = cost.UnitHifo;
                row.HifoSource = cost.HifoSource;
                row.IncompleteHifo = cost.IncompleteHifo;
                var hw = new List<string>(cost.HifoWarnings);
                if (pr == null) hw.Add(PricingWarnings.UnknownProduct);
                if (IsErp && _o.Date < _o.Today) hw.Add(PricingWarnings.LastPriceIsToday);
                row.HifoWarnings = hw.Distinct().ToList();
                row.Detail.UnitLast3 = row.Last3Price;
                row.Detail.UnitHifo = row.HifoPrice;
                row.Detail.LineHifo = row.HifoPrice;
                row.Detail.HifoSource = row.HifoSource;
                row.Detail.IncompleteHifo = row.IncompleteHifo;
                row.Detail.HifoWarnings = row.HifoWarnings;
            }
            return row;
        }

        /// <summary>
        /// کپی زیرشاخه‌ها بدون ستون میانگین (کالای BOM‌دار با گردش خودش): ستون «آخرین قیمت خرید» می‌ماند.
        /// کپی است، چون گره‌های زیرشاخه بین درخت‌ها مشترک (کش) هستند.
        /// </summary>
        private static List<CostNode> WithoutAverages(List<CostNode> nodes) => nodes.Select(n => new CostNode
        {
            ProductId = n.ProductId,
            PfaId = n.PfaId,
            Code = n.Code,
            Title = n.Title,
            Kind = n.Kind,
            Qty = n.Qty,
            UnitTitle = n.UnitTitle,
            UnitLast = n.UnitLast,
            UnitAvg = null,
            LineLast = n.LineLast,
            LineAvg = null,
            IncompleteLast = n.IncompleteLast,
            IncompleteAvg = false,
            Warnings = n.Warnings,
            Children = WithoutAverages(n.Children),
            HasKnownQuantity = n.HasKnownQuantity,
            // مسیر HIFO به میانگین گردش خود کالا ربطی ندارد؛ دست‌نخورده کپی می‌شود (خاموش = null)
            UnitLast3 = n.UnitLast3,
            UnitHifo = n.UnitHifo,
            LineHifo = n.LineHifo,
            HifoSource = n.HifoSource,
            IncompleteHifo = n.IncompleteHifo,
            HifoWarnings = n.HifoWarnings,
            AvgFromOwnWalk = n.AvgFromOwnWalk
        }).ToList();

        /// <param name="skipAverageWalk">
        /// true = زیرشاخه‌ی کالایی که میانگینش از گردش خودش است (قاعده‌ی ۷): هشدارهای پیمایش میانگین اجزا
        /// (PricingWarnings.IsAverageWalkWarning) کنار گذاشته می‌شوند، چون میانگین اجزا به کار نرفته.
        /// جزء BOM‌دارِ تودرتو با گردش خودش (یادداشت OwnStockAverageLine) هم برای زیرشاخه‌ی خودش همین رفتار را دارد؛
        /// هشدارهای خود آن جزء (پیمایش خودش) می‌مانند، چون میانگین والد از آن است.
        /// </param>
        private static void CollectWarnings(List<CostNode> nodes, List<string> into, bool skipAverageWalk = false)
        {
            foreach (var n in nodes)
            {
                // یادداشت «میانگین از گردش خود کالا» فقط روی خط درخت می‌ماند، نه در هشدارهای ردیف والد
                foreach (var w in n.Warnings)
                {
                    if (w == PricingWarnings.OwnStockAverageLine) continue;
                    // یادداشت «کالای بی‌هزینه» هم فقط روی خط درخت است (ردیف والد به خاطر آن هشدار نمی‌گیرد)
                    if (w == PricingWarnings.ZeroCostItem) continue;
                    if (skipAverageWalk && PricingWarnings.IsAverageWalkWarning(w)) continue;
                    into.Add(n.Title + ": " + w);
                }
                var ownWalkNode = n.Warnings.Contains(PricingWarnings.OwnStockAverageLine);
                CollectWarnings(n.Children, into, skipAverageWalk || ownWalkNode);
            }
        }

        private BomSum SumBom(int pfaId, List<int> stack)
        {
            var sum = new BomSum();
            // همه‌ی اجزا «حذف‌شده از BOM» بودند: بهای ۰ و کامل در همه‌ی روش‌ها (نه «ناقص»، نه «BOM خالی»)
            if (_emptiedByExclusion.Contains(pfaId))
            {
                sum.AnyLast = sum.AnyAvg = true;
                sum.AnyHifo = _o.ComputeHifo;
                return sum;
            }
            foreach (var ing in Ingredients(pfaId))
            {
                _products.TryGetValue(ing.ProductId, out var cp);
                var child = ProductCost(ing.ProductId, ing.ProductFeatureApplicabilities, stack);

                var lineWarnings = new List<string>(child.Warnings);
                if (cp == null) lineWarnings.Add(PricingWarnings.UnknownProduct);

                var childUnit = ProductUnit(ing.ProductId, ing);
                var rate = 1m;
                var hasKnownQuantity = cp != null && ing.UnitId > 0 && childUnit > 0;
                if (ing.UnitId > 0 && childUnit > 0 && ing.UnitId != childUnit)
                {
                    if (_conversions.TryGetValue((ing.UnitId, childUnit), out var r) && r is > 0) rate = r.Value;
                    else
                    {
                        hasKnownQuantity = false;
                        lineWarnings.Add(PricingWarnings.MissingConversion(UnitName(ing.UnitId), UnitName(childUnit)));
                    }
                }

                var qb = ing.Qty * rate;
                decimal? lineLast = child.UnitLast.HasValue ? qb * child.UnitLast.Value : null;
                decimal? lineAvg = child.UnitAvg.HasValue ? qb * child.UnitAvg.Value : null;

                if (lineLast.HasValue) { sum.SumLast += lineLast.Value; sum.AnyLast = true; } else sum.IncompleteLast = true;
                if (lineAvg.HasValue) { sum.SumAvg += lineAvg.Value; sum.AnyAvg = true; } else sum.IncompleteAvg = true;
                if (child.IncompleteLast) sum.IncompleteLast = true;
                if (child.IncompleteAvg) sum.IncompleteAvg = true;
                if (child.HasCycle) sum.HasCycle = true;

                // مسیر HIFO: همان مقدار و تبدیل واحد خط، × HIFO جزء
                decimal? lineHifo = null;
                List<string>? lineHifoWarnings = null;
                if (_o.ComputeHifo)
                {
                    lineHifo = child.UnitHifo.HasValue ? qb * child.UnitHifo.Value : null;
                    if (lineHifo.HasValue) { sum.SumHifo += lineHifo.Value; sum.AnyHifo = true; } else sum.IncompleteHifo = true;
                    if (child.IncompleteHifo) sum.IncompleteHifo = true;
                    lineHifoWarnings = new List<string>(child.HifoWarnings);
                    lineHifoWarnings.AddRange(lineWarnings.Where(w => w == PricingWarnings.UnknownProduct || w.StartsWith("تبدیل واحد", StringComparison.Ordinal)));
                    lineHifoWarnings = lineHifoWarnings.Distinct().ToList();
                }

                sum.Lines.Add(new CostNode
                {
                    ProductId = ing.ProductId,
                    PfaId = child.BomPfaId,
                    Code = cp?.Code ?? string.Empty,
                    Title = cp?.Title ?? ing.ProductTitle ?? ("#" + ing.ProductId),
                    Kind = child.Kind,
                    Qty = qb,
                    HasKnownQuantity = hasKnownQuantity,
                    UnitTitle = cp?.UnitTitle ?? ing.UnitTitle ?? string.Empty,
                    UnitLast = child.UnitLast,
                    UnitAvg = child.UnitAvg,
                    LineLast = lineLast,
                    LineAvg = lineAvg,
                    IncompleteLast = child.IncompleteLast || !lineLast.HasValue,
                    IncompleteAvg = child.IncompleteAvg || !lineAvg.HasValue,
                    Warnings = lineWarnings.Distinct().ToList(),
                    Children = child.Lines,
                    UnitLast3 = _o.ComputeHifo ? child.UnitLast3 : null,
                    UnitHifo = _o.ComputeHifo ? child.UnitHifo : null,
                    LineHifo = lineHifo,
                    HifoSource = _o.ComputeHifo ? child.HifoSource : null,
                    IncompleteHifo = _o.ComputeHifo ? child.IncompleteHifo || !lineHifo.HasValue : null,
                    HifoWarnings = lineHifoWarnings,
                    AvgFromOwnWalk = child.AvgFromOwnWalk
                });
            }
            return sum;
        }

        private NodeCost ProductCost(int productId, List<int>? pfaIds, List<int> stack)
        {
            if (stack.Contains(productId))
            {
                return new NodeCost
                {
                    Kind = ProductKinds.Cycle,
                    UnitLast = 0,
                    UnitAvg = 0,
                    HasCycle = true,
                    // شاخه‌ی بریده‌شده ۰ حساب می‌شود، پس جمع گره و ردیف ناقص است (از طریق SumBom به بالا می‌رود)
                    IncompleteLast = true,
                    IncompleteAvg = true,
                    Warnings = { PricingWarnings.Cycle },
                    // مسیر HIFO: همان قاعده‌ی حلقه (۰ و ناقص)
                    UnitHifo = _o.ComputeHifo ? 0 : null,
                    IncompleteHifo = _o.ComputeHifo,
                    HifoWarnings = _o.ComputeHifo ? new List<string> { PricingWarnings.Cycle } : new List<string>()
                };
            }

            var key = Key(productId, pfaIds);
            if (_memo.TryGetValue(key, out var cached)) return cached;

            NodeCost result;
            var bomPfa = BomPfaFor(productId, pfaIds);
            if (bomPfa is int bp)
            {
                stack.Add(productId);
                var sub = SumBom(bp, stack);
                stack.RemoveAt(stack.Count - 1);

                var f = FactorOf(bp);
                var failed = _ingredientsFailed.Contains(bp);
                result = new NodeCost
                {
                    Kind = ProductKinds.Semi,
                    BomPfaId = bp,
                    UnitLast = sub.AnyLast ? UnitBasis(sub.SumLast, f) : null,
                    UnitAvg = sub.AnyAvg ? UnitBasis(sub.SumAvg, f) : null,
                    IncompleteLast = sub.IncompleteLast || failed,
                    IncompleteAvg = sub.IncompleteAvg || failed,
                    HasCycle = sub.HasCycle,
                    Lines = sub.Lines
                };
                if (failed) result.Warnings.Add(PricingWarnings.BomIngredientsUnavailable);
                else if (IsEmptyBom(bp)) result.Warnings.Add(PricingWarnings.EmptyBom);

                if (_o.ComputeHifo)
                {
                    // HIFO جزء BOM‌دار همیشه از BOM تا مواد اولیه، حتی اگر در انبار مبنا گردش خودش را دارد (تصمیم ۳)
                    result.UnitHifo = sub.AnyHifo ? UnitBasis(sub.SumHifo, f) : null;
                    result.HifoSource = HifoSources.Bom;
                    result.IncompleteHifo = sub.IncompleteHifo || failed || !sub.AnyHifo;
                    // فقط هشدارهای ساختاری BOM (همان که ردیف بالایی در BuildRow می‌گذارد)، نه هشدارهای میانگین گردش خود کالا
                    if (failed) result.HifoWarnings.Add(PricingWarnings.BomIngredientsUnavailable);
                    else if (IsEmptyBom(bp)) result.HifoWarnings.Add(PricingWarnings.EmptyBom);
                }

                // جزء BOM‌دارِ موجود در انبار مبنا: والد میانگین پیمایش خود جزء را می‌گیرد، نه جمع BOM آن (قاعده‌ی ۷)
                var own = _source.OwnWalk(bp);
                if (own is { Usable: true })
                {
                    result.UnitAvg = own.Value;
                    result.IncompleteAvg = own.Incomplete;
                    result.AvgFromOwnWalk = true;
                    result.Lines = WithoutAverages(sub.Lines);
                    result.Warnings.Add(PricingWarnings.OwnStockAverageLine);
                }
                else if (own != null) result.Warnings.Add(PricingWarnings.OwnWalkUnavailable);
                if (own != null) result.Warnings.AddRange(own.Warnings.Where(w => !result.Warnings.Contains(w)));
                // همان هشدار ناقصِ مخصوص روش که ردیف BOM‌دار می‌گیرد (BuildRow)
                if (PricingWarnings.IncompleteFor(result.IncompleteLast, result.IncompleteAvg, failed, own is { Usable: true }) is string incompleteText
                    && !result.Warnings.Contains(incompleteText))
                    result.Warnings.Add(incompleteText);
            }
            else
            {
                result = RawCost(productId, pfaIds);
            }

            // نتیجه‌ای که حلقه در آن بریده شده به مسیر بستگی دارد؛ کش نمی‌شود
            if (!result.HasCycle) _memo[key] = result;
            return result;
        }

        private enum ZeroMatch { None, All, Partial }

        /// <summary>
        /// کالای بدون BOM در فهرست «کالاهای بی‌هزینه» تنظیمات: کد کالا = همه‌ی واریانت‌ها؛ کد PFA = فقط همان PFA.
        /// خط BOM با چند واریانت نامزد فقط وقتی ۰ است که همه‌ی نامزدها در فهرست باشند؛ فقط بعضی = Partial (قیمت عادی + یادداشت).
        /// </summary>
        private ZeroMatch ZeroCostMatch(int productId, List<int>? pfaIds)
        {
            var set = _zeroCodes;
            if (set == null) return ZeroMatch.None;
            if (_products.TryGetValue(productId, out var p) && set.Contains(ZeroCostCodeList.Normalize(p.Code))) return ZeroMatch.All;
            var candidates = CandidatePfas(productId, pfaIds);
            var listed = candidates.Count(id => _pfas.TryGetValue(id, out var pf) && set.Contains(ZeroCostCodeList.Normalize(pf.Code)));
            return listed == 0 ? ZeroMatch.None : listed == candidates.Count ? ZeroMatch.All : ZeroMatch.Partial;
        }

        private bool IsZeroCost(int productId, List<int>? pfaIds) => ZeroCostMatch(productId, pfaIds) == ZeroMatch.All;

        /// <summary>
        /// «کالای بی‌هزینه» طبق تنظیمات: ۰ و کامل در همه‌ی روش‌ها (آخرین قیمت، میانگین، HIFO، قیمت ثابت مدل دوم)،
        /// حتی اگر قیمت واقعی دارد (تنظیمات مقدم است). یادداشت ZeroCostItem فقط روی خط می‌ماند.
        /// </summary>
        private NodeCost ZeroCostNode()
        {
            var node = new NodeCost
            {
                Kind = ProductKinds.Raw,
                UnitLast = 0,
                UnitAvg = 0,
                Warnings = { PricingWarnings.ZeroCostItem }
            };
            if (_o.ComputeHifo)
            {
                node.UnitHifo = 0;
                node.HifoSource = HifoSources.Zero;
                node.IncompleteHifo = false;
                node.HifoWarnings.Add(PricingWarnings.ZeroCostItem);
            }
            return node;
        }

        private NodeCost RawCost(int productId, List<int>? pfaIds)
        {
            // تنظیمات «کالاهای بی‌هزینه» قبل از هر منبع قیمت (فاکتور، کاردکس، قیمت ثابت مدل دوم و HIFO)
            var zero = ZeroCostMatch(productId, pfaIds);
            if (zero == ZeroMatch.All) return ZeroCostNode();
            var node = _o.FixedRawPrices != null ? FixedRawCost(productId, pfaIds) : PricedRawCost(productId, pfaIds);
            if (zero == ZeroMatch.Partial)
            {
                // فقط بعضی واریانت‌های نامزد در فهرست‌اند: قیمت عادی، با یادداشت
                node.Warnings.Add(PricingWarnings.ZeroCostPartial);
                if (_o.ComputeHifo) node.HifoWarnings.Add(PricingWarnings.ZeroCostPartial);
            }
            return node;
        }

        private NodeCost PricedRawCost(int productId, List<int>? pfaIds)
        {
            var node = new NodeCost { Kind = ProductKinds.Raw };
            var candidates = CandidatePfas(productId, pfaIds);

            var values = new List<decimal>();
            var lastWarnings = new List<string>();
            foreach (var id in candidates)
            {
                var (fee, warnings) = _source.LastPrice(id);
                if (fee is >= 0)
                {
                    values.Add(fee.Value);
                    lastWarnings.AddRange(warnings);
                }
            }

            if (values.Count > 0)
            {
                node.UnitLast = Combine(values);
                node.Warnings.AddRange(lastWarnings.Distinct());
            }
            else
            {
                node.Warnings.Add(PricingWarnings.NoLastPrice);
            }

            var ma = _source.Average(productId, candidates);
            node.UnitAvg = ma.Value;
            node.Warnings.AddRange(ma.Warnings.Where(w => !node.Warnings.Contains(w)));

            if (_o.ComputeHifo) RawHifo(node, candidates);
            return node;
        }

        /// <summary>
        /// مسیر HIFO ماده اولیه: میانگین ۳ خرید آخر (هر واریانت، بعد قاعده‌ی چند واریانت مثل آخرین قیمت) و
        /// «قیمت انتخابی» = بیشترینِ قیمت‌های موجود از (آخرین خرید، میانگین متحرک، میانگین ۳ خرید آخر). تساوی: به همین ترتیب.
        /// هیچ قیمتی = ناقص با هشدار (به والدها منتقل می‌شود).
        /// </summary>
        private void RawHifo(NodeCost node, List<int> candidates)
        {
            var values = new List<decimal>();
            var count = 0;
            var warnings = new List<string>();
            foreach (var id in candidates)
            {
                var (value, n, w) = _source.Last3(id);
                warnings.AddRange(w); // هشدار تبدیل واحد حتی وقتی Last3 قیمت نگرفت، تا «—» بی‌دلیل نماند
                if (value is >= 0)
                {
                    values.Add(value.Value);
                    count = Math.Max(count, n);
                }
            }
            node.UnitLast3 = values.Count > 0 ? Combine(values) : null;
            node.Last3Count = count;

            node.HifoWarnings.AddRange(node.Warnings);
            node.HifoWarnings.AddRange(warnings.Distinct().Where(x => !node.HifoWarnings.Contains(x)));
            if (count is > 0 and < 3) node.HifoWarnings.Add(HifoWarnings.FewerThan3);
            if (IsErp) node.HifoWarnings.Add(HifoWarnings.ErpLast3);

            (decimal? Value, string Source)[] options =
            {
                (node.UnitLast, HifoSources.Last),
                (node.UnitAvg, HifoSources.Avg),
                (node.UnitLast3, HifoSources.Last3)
            };
            foreach (var (value, source) in options)
            {
                // فقط قیمت مثبت رقابت می‌کند (میانگین صفر/منفی هرگز «قیمت انتخابی» نمی‌شود)
                if (value is decimal v && v > 0 && (node.UnitHifo == null || v > node.UnitHifo.Value))
                {
                    node.UnitHifo = v;
                    node.HifoSource = source;
                }
            }
            if (node.UnitHifo == null)
            {
                if (node.UnitLast == 0 || node.UnitLast3 == 0)
                {
                    node.UnitHifo = 0;
                    node.HifoSource = node.UnitLast == 0 ? HifoSources.Last : HifoSources.Last3;
                }
                else
                {
                    node.IncompleteHifo = true;
                    node.HifoWarnings.Add(HifoWarnings.NoPrice);
                }
            }
        }

        /// <summary>چند واریانت با قیمت: قاعده‌ی تنظیمات (میانگین / بیشترین / اولی).</summary>
        private decimal Combine(List<decimal> values) => _o.MultiVariantRule switch
        {
            MultiVariantRules.Max => values.Max(),
            MultiVariantRules.First => values[0],
            _ => values.Average()
        };

        /// <summary>تبدیل واحد پیش‌خوانده (from→to)؛ null = تعریف نشده.</summary>
        private decimal? ConversionRate(int from, int to)
            => _conversions.TryGetValue((from, to), out var r) && r is > 0 ? r : null;
    }

    /// <summary>خطای کسب‌وکاری اجرای قیمت‌گذاری (پیام فارسی برای کاربر).</summary>
    public class PricingException : Exception
    {
        public PricingException(string message) : base(message) { }
    }
}
