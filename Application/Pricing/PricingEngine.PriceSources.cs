using System.Collections.Concurrent;
using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Pricing
{
    public partial class PricingEngine
    {
        /// <summary>
        /// منبع قیمت مواد اولیه (PFA بدون BOM). موتور ساختار BOM را می‌پیماید؛ منبع می‌گوید چه چیزی از ERP لازم است،
        /// آن را پیش‌خوانی می‌کند و «آخرین قیمت» و «میانگین متحرک» را به ازای واحد پایه‌ی کالا می‌دهد.
        /// </summary>
        private interface IPriceSource
        {
            /// <summary>موجودی انبار مبنا (برای پیدا کردن قلم موجودی بدون فراخوانی اضافه)؛ null = خوانده نشد.</summary>
            void UseStock(List<ErpInventoryItem>? stock);

            /// <summary>مرحله‌ی ۱: یک کالای خام با این PFAها قیمت می‌خورد.</summary>
            void AddRaw(int productId, IReadOnlyCollection<int> pfaIds, Needs needs);

            /// <summary>مرحله‌ی ۲: خواندن‌های ERP (موتور با سقف هم‌زمانی اجرا می‌کند).</summary>
            IEnumerable<Func<CancellationToken, Task>> Prefetch(Needs needs);

            /// <summary>آخرین قیمت یک PFA به ازای واحد پایه‌ی کالا، یا null؛ با هشدارهای همان PFA.</summary>
            (decimal? Fee, List<string> Warnings) LastPrice(int pfaId);

            /// <summary>میانگین متحرک کالا (روی PFAهای داده‌شده) به ازای واحد پایه.</summary>
            MovingAverageResult Average(int productId, IReadOnlyCollection<int> pfaIds);

            /// <summary>مرحله‌ی ۱: یک PFA دارای BOM؛ اگر در انبار مبنا قلم موجودی دارد، گردشش هم خوانده می‌شود (فقط App).</summary>
            void AddBom(int bomPfaId, Needs needs);

            /// <summary>
            /// میانگین متحرک خود کالای BOM‌دار از گردش خودش در انبار مبنا (فقط App)؛ null = قلم موجودی یا گردشی تا تاریخ مبنا ندارد
            /// (روش قبلی: جمع BOM روز مبنا).
            /// </summary>
            OwnStockWalk? OwnWalk(int bomPfaId);

            /// <summary>میانگین کالای خام (روی PFAهای داده‌شده) در پایان یک روز، از گام‌های همان پیمایش تاریخ مبنا (فقط App).</summary>
            decimal? AverageOn(int productId, IReadOnlyCollection<int> pfaIds, DateOnly day);

            /// <summary>
            /// فقط مسیر HIFO: میانگین وزنی (با مقدار) حداکثر ۳ خرید تأییدشده‌ی آخر PFA تا تاریخ مبنا، به ازای واحد پایه‌ی کالا
            /// (همان تبدیل واحد «آخرین قیمت»)؛ Count = تعداد خریدهای به‌کاررفته. ERP = همیشه null.
            /// </summary>
            (decimal? Value, int Count, List<string> Warnings) Last3(int pfaId);
        }

        // ================================================================== ERP (فاز ۱)

        /// <summary>
        /// آخرین قیمت از سطر خالص صورتحساب و میانگین از ماندهٔ کاردکس مالی کالا در دوره و انبار مبنا.
        /// </summary>
        private sealed class ErpPriceSource : IPriceSource
        {
            private readonly PricingEngine _e;
            private readonly AppPriceSource? _purchasePrices;
            private readonly ConcurrentDictionary<int, decimal?> _lastPrices = new();
            private readonly ConcurrentDictionary<int, List<ErpKardexItem>> _kardex = new();
            private readonly Dictionary<int, MovingAverageResult> _avgMemo = new();

            public ErpPriceSource(PricingEngine engine)
            {
                _e = engine;
                if (engine._o.Invoices != null) _purchasePrices = new AppPriceSource(engine);
            }

            public void UseStock(List<ErpInventoryItem>? stock) { }

            public void AddRaw(int productId, IReadOnlyCollection<int> pfaIds, Needs needs)
            {
                if (_purchasePrices != null) _purchasePrices.AddRaw(productId, pfaIds, needs);
                else foreach (var id in pfaIds) needs.LastPricePfas.Add(id);
                if (_e._period != null && _e._o.FacilityId != null) needs.KardexProducts.Add(productId);
            }

            public IEnumerable<Func<CancellationToken, Task>> Prefetch(Needs needs)
            {
                if (_purchasePrices == null)
                    foreach (var pfaId in needs.LastPricePfas)
                        yield return async token => _lastPrices[pfaId] = await _e._reader.GetLastPurchasePriceAsync(pfaId, token);

                foreach (var productId in needs.KardexProducts)
                    yield return async token => _kardex[productId] =
                        await _e._reader.GetKardexAsync(_e._period!.Id, _e._o.FacilityId!.Value, productId, token);
            }

            public (decimal? Fee, List<string> Warnings) LastPrice(int pfaId)
                => _purchasePrices?.LastInvoicePrice(pfaId) ??
                    (_lastPrices.TryGetValue(pfaId, out var fee) && fee is > 0 ? UnitBasis(fee.Value, _e.FactorOf(pfaId)) : null,
                        new List<string>());

            public MovingAverageResult Average(int productId, IReadOnlyCollection<int> pfaIds)
            {
                if (_avgMemo.TryGetValue(productId, out var cached)) return cached;

                MovingAverageResult result;
                if (_e._period == null) result = new MovingAverageResult { Warnings = { PricingWarnings.NoPeriod } };
                else if (_e._o.FacilityId == null) result = new MovingAverageResult { Warnings = { PricingWarnings.NoFacility } };
                else result = Compute(_kardex.TryGetValue(productId, out var k) ? k : new List<ErpKardexItem>());

                _avgMemo[productId] = result;
                return result;
            }

            private MovingAverageResult Compute(List<ErpKardexItem> rows)
            {
                var pStart = _e._period?.StartDay;
                var items = rows
                    .Select(i => new { Item = i, Day = TehranTime.DayOf(i.OccuredOn) })
                    .Where(x => x.Day == null || ((pStart == null || x.Day >= pStart) && x.Day <= _e._o.Date))
                    .OrderBy(x => x.Item.OccuredOn ?? "", StringComparer.Ordinal)
                    .ThenBy(x => x.Item.Id)
                    .Select(x => x.Item)
                    .ToList();

                if (items.Count == 0) return new MovingAverageResult { Warnings = { PricingWarnings.NoKardex } };

                var last = items[^1];
                var q = last.RunningQtyBalance ?? 0;
                var a = last.RunningAmountBalance ?? 0;
                if (q > 0 && a >= 0) return new MovingAverageResult { Value = a / q };

                var lastIn = items.LastOrDefault(i => i.ProductQtyIn is > 0 && i.Fee is > 0);
                decimal? fallback = lastIn?.Fee ?? (last.AverageFee is > 0 ? last.AverageFee : null);
                return new MovingAverageResult { Value = fallback, Warnings = { PricingWarnings.ZeroStock } };
            }

            // روش فاز ۱ بدون تغییر: کالای BOM‌دار همیشه از جمع BOM روز مبنا قیمت می‌خورد
            public void AddBom(int bomPfaId, Needs needs) { }
            public OwnStockWalk? OwnWalk(int bomPfaId) => null;
            public decimal? AverageOn(int productId, IReadOnlyCollection<int> pfaIds, DateOnly day) => null;

            // حالت کاردکس مالی همچنان میانگین سه خرید آخر ندارد.
            public (decimal? Value, int Count, List<string> Warnings) Last3(int pfaId) => (null, 0, new List<string>());
        }

        // ================================================================== App (محاسبه داخل اپ)

        /// <summary>
        /// محاسبه داخل اپ برای PFAهای خام در انبار مبنا:
        /// آخرین قیمت = فی آخرین سطر فاکتور خرید تأییدشده تا تاریخ مبنا (تساوی تاریخ: شناسه‌ی بزرگ‌تر)،
        /// به واحد کالا تبدیل و بعد UnitBasis. میانگین = پیمایش گردش قلم موجودی (AppMovingAverage).
        /// کالای BOM‌دارِ موجود در انبار مبنا (قلم موجودی + گردش تا تاریخ مبنا) پیمایش خودش را دارد (OwnWalk): ورود تولید/انتقال با بهای
        /// BOM همان روز (میانگین پایان روز اجزا از گام‌های همین پیمایش‌ها، بدون پیمایش دوباره).
        /// </summary>
        private sealed class AppPriceSource : IPriceSource
        {
            private readonly PricingEngine _e;
            private readonly PurchaseInvoiceIndex _index;
            private readonly IReadOnlyDictionary<int, decimal> _openingFees;
            private readonly Dictionary<int, int> _stockItemIds = new();
            private readonly ConcurrentDictionary<int, int?> _itemIds = new();
            private readonly ConcurrentDictionary<int, List<ErpInventoryTransaction>?> _transactions = new();
            private readonly Dictionary<int, MovingAverageResult> _pfaAvgMemo = new();
            // میانگین پایان هر روز هر PFA خام (از گام‌های همان پیمایش PfaAverage)؛ null = قلم/گردش ندارد
            private readonly Dictionary<int, AppDayAverages?> _rawDays = new();
            // پیمایش خود کالاهای BOM‌دار؛ null = قلم موجودی یا گردش ندارد (روش جمع BOM)
            private readonly Dictionary<int, OwnStockWalk?> _ownWalks = new();
            private readonly HashSet<int> _walking = new();

            /// <summary>
            /// قلم موجودی کالای BOM‌دار اگر در موجودی انبار مبنا نیست، جداگانه از ERP پرسیده شود (فقط کاردکس یک کالا؛
            /// اجرای قیمت‌گذاری فقط از موجودی انبار مبنا پیدا می‌کند تا خواندن اضافه فقط گردش کالاهای موجود باشد).
            /// </summary>
            public bool LookupBomItems { get; set; }

            public AppPriceSource(PricingEngine engine)
            {
                _e = engine;
                _index = engine._o.Invoices ?? PurchaseInvoiceIndex.Empty;
                _openingFees = engine._o.OpeningFees ?? new Dictionary<int, decimal>();
            }

            public void UseStock(List<ErpInventoryItem>? stock)
            {
                if (stock == null || _e._o.FacilityId is not int facility) return;
                // برای هر PFA قلم فعال مقدم است (حتی اگر قلم غیرفعال زودتر در فهرست آمده باشد)
                foreach (var item in stock.OrderByDescending(i => i.IsActive))
                {
                    if (item.Id is int id && id > 0 && item.PfaId is int pfa && (item.FacilityId == null || item.FacilityId == facility))
                        _stockItemIds.TryAdd(pfa, id);
                }
            }

            public void AddRaw(int productId, IReadOnlyCollection<int> pfaIds, Needs needs)
            {
                foreach (var pfaId in pfaIds)
                {
                    needs.LastPricePfas.Add(pfaId);
                    AddInvoiceConversions(pfaId, needs);
                }
            }

            /// <summary>تبدیل واحد سطرهای فاکتوری که نه به واحد PFA و نه به واحد کالا هستند.</summary>
            private void AddInvoiceConversions(int pfaId, Needs needs)
            {
                var unit = _e.ProductUnitOfPfa(pfaId);
                var pfaUnit = _e._pfas.TryGetValue(pfaId, out var pf) ? pf.UnitId : 0;
                foreach (var line in _index.LinesOf(pfaId))
                {
                    if (line.UnitId > 0 && line.UnitId != pfaUnit && unit > 0 && line.UnitId != unit) needs.Conversions.Add((line.UnitId, unit));
                }
            }

            /// <summary>
            /// کالای BOM‌دار فقط وقتی پیمایش خودش را دارد که در موجودی انبار مبنا قلم دارد (بدون فراخوانی اضافه)؛
            /// در کاردکس (LookupBomItems) قلم از ERP پرسیده می‌شود. خرید کالای BOM‌دار (نادر) با فی فاکتور: تبدیل واحدها هم لازم است.
            /// </summary>
            public void AddBom(int bomPfaId, Needs needs)
            {
                if (_e._o.FacilityId == null || needs.LastPricePfas.Contains(bomPfaId)) return;
                if (!_stockItemIds.ContainsKey(bomPfaId) && !LookupBomItems) return;
                needs.BomPfas.Add(bomPfaId);
                AddInvoiceConversions(bomPfaId, needs);
            }

            public IEnumerable<Func<CancellationToken, Task>> Prefetch(Needs needs)
            {
                if (_e._o.FacilityId is not int facility) yield break;
                foreach (var pfaId in needs.LastPricePfas.Concat(needs.BomPfas.Where(id => !needs.LastPricePfas.Contains(id))))
                {
                    yield return async token =>
                    {
                        int? itemId = _stockItemIds.TryGetValue(pfaId, out var known)
                            ? known
                            : await _e._reader.GetInventoryItemIdAsync(facility, pfaId, token);
                        _itemIds[pfaId] = itemId;
                        if (itemId is int id)
                            _transactions[pfaId] = await _e._reader.GetInventoryItemTransactionsAsync(id, token);
                    };
                }
            }

            /// <summary>
            /// فی سطر فاکتور (به ازای واحد سطر) ← فی به ازای واحد پایه‌ی کالا:
            /// سطر به واحد PFA (یا بی‌واحد) → UnitBasis(fee, unitFactor)؛ سطر به واحد دیگر → فقط ÷ نرخ تبدیل سطر→کالا
            /// (بدون تقسیم دوباره بر unitFactor). مقدار گردش‌ها هم × unitFactor می‌شود (QtyFactor)، پس هر دو به واحد پایه‌اند.
            /// </summary>
            private decimal FeePerBase(int pfaId, PurchasePriceLine line, List<string> warnings)
                => line.Fee / InvoiceQuantityFactor(pfaId, line, warnings);

            private decimal InvoiceQuantityFactor(int pfaId, PurchasePriceLine line, List<string> warnings)
            {
                var pfaUnit = _e._pfas.TryGetValue(pfaId, out var pf) ? pf.UnitId : 0;
                if (line.UnitId <= 0 || line.UnitId == pfaUnit)
                {
                    var factor = _e.FactorOf(pfaId);
                    return factor > 0 ? factor : 1m;
                }

                var unit = _e.ProductUnitOfPfa(pfaId);
                var rate = 1m;
                if (unit > 0 && line.UnitId != unit)
                {
                    if (_e.ConversionRate(line.UnitId, unit) is decimal r) rate = r;
                    else warnings.Add(PricingWarnings.MissingConversion(_e.UnitName(line.UnitId), _e.UnitName(unit)));
                }
                return rate;
            }

            public (decimal? Fee, List<string> Warnings) LastInvoicePrice(int pfaId)
            {
                var warnings = new List<string>();
                var line = _index.LastOnOrBefore(pfaId, _e._o.Date);
                return (line == null ? null : FeePerBase(pfaId, line, warnings), warnings);
            }

            public (decimal? Fee, List<string> Warnings) LastPrice(int pfaId)
            {
                var (fee, warnings) = LastInvoicePrice(pfaId);
                if (fee.HasValue) return (fee, warnings);
                // هیچ خرید تأییدشده‌ای تا تاریخ مبنا نیست: فی ایمپورت‌شده‌ی ابتدای دوره (همان فی به ازای واحد پایه که پیمایش میانگین می‌خورد)
                if (_openingFees.TryGetValue(pfaId, out var opening) && opening > 0)
                {
                    warnings.Add(PricingWarnings.LastFromOpeningFee);
                    return (opening, warnings);
                }
                return (null, warnings);
            }

            /// <summary>
            /// جمع مبلغ خالص تقسیم بر مقدار به واحد پایه روی حداکثر ۳ خرید آخر.
            /// سطرهای بدون مقدار وزن ندارند و اگر هیچ‌کدام مقدار ندارد، میانگین ساده محاسبه می‌شود.
            /// </summary>
            public (decimal? Value, int Count, List<string> Warnings) Last3(int pfaId)
            {
                var warnings = new List<string>();
                var lines = _index.LastNOnOrBefore(pfaId, _e._o.Date, 3);
                if (lines.Count == 0) return (null, 0, warnings);

                var perBase = lines.Select(l => (Line: l, Factor: InvoiceQuantityFactor(pfaId, l, warnings))).ToList();

                decimal amount = 0, qty = 0;
                var used = 0;
                foreach (var (line, factor) in perBase)
                {
                    if (line.Qty <= 0) continue;
                    amount += line.Qty * line.Fee;
                    qty += line.Qty * factor;
                    used++;
                }
                // تعداد = خریدهایی که واقعاً در میانگین آمدند؛ اگر هیچ‌کدام مقدار ندارد، میانگین ساده‌ی همه
                return qty > 0
                    ? (amount / qty, used, warnings.Distinct().ToList())
                    : (perBase.Average(x => x.Line.Fee / x.Factor), perBase.Count, warnings.Distinct().ToList());
            }

            public MovingAverageResult Average(int productId, IReadOnlyCollection<int> pfaIds)
            {
                var results = pfaIds.Select(PfaAverage).ToList();
                var priced = results.Where(r => r.Value.HasValue).ToList();
                if (priced.Count == 0)
                {
                    return new MovingAverageResult { Warnings = results.SelectMany(r => r.Warnings).Distinct().ToList() };
                }
                return new MovingAverageResult
                {
                    Value = _e.Combine(priced.Select(r => r.Value!.Value).ToList()),
                    Warnings = priced.SelectMany(r => r.Warnings).Distinct().ToList()
                };
            }

            private MovingAverageResult PfaAverage(int pfaId)
            {
                if (_pfaAvgMemo.TryGetValue(pfaId, out var cached)) return cached;

                MovingAverageResult result;
                if (_e._o.FacilityId == null) result = new MovingAverageResult { Warnings = { PricingWarnings.NoFacility } };
                else if (!_itemIds.TryGetValue(pfaId, out var itemId) || itemId == null)
                    result = new MovingAverageResult { Warnings = { PricingWarnings.NoInventoryItem } };
                else if (!_transactions.TryGetValue(pfaId, out var txs) || txs == null)
                    result = new MovingAverageResult { Warnings = { PricingWarnings.TransactionsUnavailable } };
                else
                {
                    // گام‌ها نگه داشته می‌شوند تا میانگین پایان هر روز (بهای BOM روز کالاهای BOM‌دار) بدون پیمایش دوباره خوانده شود
                    var steps = new List<AppWalkStep>();
                    result = WalkPfa(pfaId, txs, steps);
                    _rawDays[pfaId] = new AppDayAverages(steps);
                }

                _pfaAvgMemo[pfaId] = result;
                return result;
            }

            /// <summary>میانگین پایان روز یک PFA خام از گام‌های همان پیمایش PfaAverage (null = قلم/گردش ندارد یا پیش از اولین گردش).</summary>
            private decimal? PfaAverageOn(int pfaId, DateOnly day)
            {
                if (!_pfaAvgMemo.ContainsKey(pfaId)) PfaAverage(pfaId);
                return _rawDays.TryGetValue(pfaId, out var days) && days != null ? days.At(day).Avg : null;
            }

            public decimal? AverageOn(int productId, IReadOnlyCollection<int> pfaIds, DateOnly day)
            {
                // همان قاعده‌ی Average: فقط واریانت‌های قیمت‌دار با قاعده‌ی چند واریانت ترکیب می‌شوند
                var values = pfaIds.Select(id => PfaAverageOn(id, day)).Where(v => v.HasValue).Select(v => v!.Value).ToList();
                return values.Count == 0 ? null : _e.Combine(values);
            }

            /// <summary>
            /// همان پیمایش میانگین (مشترک بین محاسبه‌ی قیمت و کاردکس قیمت کالا): فی‌ها از نمایه‌ی فاکتورها به ازای واحد پایه،
            /// فی ایمپورت‌شده‌ی انبارگردانی، QtyFactor. steps اختیاری فقط ردیابی است و نتیجه را عوض نمی‌کند.
            /// inflowCost فقط برای کالای BOM‌دار (بهای BOM روز)؛ null = ماده اولیه.
            /// </summary>
            private MovingAverageResult WalkPfa(int pfaId, List<ErpInventoryTransaction> txs, IList<AppWalkStep>? steps,
                Func<DateOnly, decimal?>? inflowCost = null)
            {
                var warnings = new List<string>();
                decimal? Fee(PurchasePriceLine? line) => line == null ? null : FeePerBase(pfaId, line, warnings);
                var walk = AppMovingAverage.Walk(txs, _e._o.Date, new AppWalkPrices
                {
                    OpeningFee = _openingFees.TryGetValue(pfaId, out var f) ? f : null,
                    LinkedFee = refNo => Fee(_index.ByReference(refNo, pfaId)),
                    LastFeeOnOrBefore = day => Fee(_index.LastOnOrBefore(pfaId, day)),
                    FirstFeeOnOrAfter = day => Fee(_index.FirstOnOrAfter(pfaId, day)),
                    QtyFactor = _e.FactorOf(pfaId) is > 0 and var factor ? factor : 1m,
                    InflowCost = inflowCost
                }, steps);
                var result = new MovingAverageResult { Value = walk.Value, Qty = walk.Qty };
                result.Warnings.AddRange(walk.Warnings);
                result.Warnings.AddRange(warnings.Distinct().Where(w => !result.Warnings.Contains(w)));
                return result;
            }

            /// <summary>
            /// پیمایش خود کالای BOM‌دار در انبار مبنا (یک‌بار، کش): همان قواعد ماده اولیه، ورود غیرخرید/غیرانبارگردانی با بهای BOM همان روز
            /// (PricingEngine.BomCostOn: میانگین پایان روز اجزا؛ جزء BOM‌دارِ موجود با پیمایش خودش، بازگشتی). حلقه: پیمایشِ در جریان
            /// null می‌دهد و صدازننده به بهای BOM همان روز برمی‌گردد. null = قلم موجودی یا گردش تا تاریخ مبنا ندارد (روش جمع BOM).
            /// </summary>
            public OwnStockWalk? OwnWalk(int bomPfaId)
            {
                if (_ownWalks.TryGetValue(bomPfaId, out var done)) return done;
                if (_e._o.FacilityId == null || !_itemIds.TryGetValue(bomPfaId, out var itemId) || itemId == null) return null;
                if (!_walking.Add(bomPfaId)) return null;
                try
                {
                    var own = new OwnStockWalk { ItemId = itemId };
                    if (!_transactions.TryGetValue(bomPfaId, out var txs) || txs == null)
                    {
                        own.TransactionsUnavailable = true;
                        own.Warnings.Add(PricingWarnings.TransactionsUnavailable);
                    }
                    else
                    {
                        var incompleteDays = new HashSet<DateOnly>();
                        var walk = WalkPfa(bomPfaId, txs, own.Steps, day =>
                        {
                            var cost = _e.BomCostOn(bomPfaId, day);
                            if (cost.Incomplete) incompleteDays.Add(day);
                            return cost.Value;
                        });
                        // ورودی که با بهای BOM ناقص ارزش گرفت: هشدار گام و میانگین ناقص
                        foreach (var step in own.Steps.Where(s => s.CostSource == AppCostSource.BomCost && incompleteDays.Contains(s.Day)))
                        {
                            step.Warnings.Add(PricingWarnings.BomCostIncomplete);
                            own.Incomplete = true;
                        }
                        own.Value = walk.Value;
                        own.Qty = walk.Qty;
                        own.Warnings.AddRange(walk.Warnings);
                        if (own.Incomplete) own.Warnings.Add(PricingWarnings.BomCostIncomplete);
                        own.Days = new AppDayAverages(own.Steps, s => s.Warnings.Contains(PricingWarnings.BomCostIncomplete));
                    }
                    // بدون هیچ گردشی تا تاریخ مبنا: همان روش قبلی (جمع BOM روز مبنا)، بی‌هشدار
                    var result = own.TransactionsUnavailable || own.Steps.Count > 0 ? own : null;
                    _ownWalks[bomPfaId] = result;
                    return result;
                }
                finally
                {
                    _walking.Remove(bomPfaId);
                }
            }

            /// <summary>
            /// کاردکس قیمت کالای BOM‌دار: گام‌های همان OwnWalk؛ آخرین قیمت و میانگین همان ردیف موتور (BuildRow: BOM × آخرین قیمت خرید
            /// اجزا، و میانگین پیمایش خود کالا یا اگر نبود جمع BOM). نبود قلم موجودی / گردش فقط هشدار است.
            /// </summary>
            public void TraceBom(int pfaId, RawTrace trace)
            {
                var row = _e.BuildRow(pfaId);
                trace.LastPrice = row.LastPrice;
                trace.AvgPrice = row.AvgPrice;

                if (_e._o.FacilityId == null) trace.Warnings.Add(PricingWarnings.NoFacility);
                else if (!_itemIds.TryGetValue(pfaId, out var itemId) || itemId == null)
                {
                    trace.NoInventoryItem = true;
                    trace.Warnings.Add(PricingWarnings.NoInventoryItem);
                }
                else if (!_transactions.TryGetValue(pfaId, out var txs) || txs == null)
                {
                    trace.InventoryItemId = itemId;
                    trace.TransactionsUnavailable = true;
                    trace.Warnings.Add(PricingWarnings.TransactionsUnavailable);
                }
                else
                {
                    trace.InventoryItemId = itemId;
                    var own = OwnWalk(pfaId);
                    if (own != null) trace.Steps.AddRange(own.Steps);
                    trace.OwnWalk = own is { Usable: true };
                }
                trace.Warnings.AddRange(row.Warnings.Where(w => !trace.Warnings.Contains(w)));
            }

            /// <summary>
            /// کاردکس قیمت یک PFA: همان پیمایش PfaAverage (همان فی‌ها، همان تاریخ مبنا) با ثبت گام‌ها؛
            /// آخرین قیمت همان LastPrice موتور. نبود قلم موجودی / گردش مثل PfaAverage فقط هشدار است.
            /// </summary>
            public void Trace(int pfaId, RawTrace trace)
            {
                var (fee, lastWarnings) = LastPrice(pfaId);
                trace.LastPrice = fee;
                trace.LastFeeOnOrBefore = day =>
                {
                    var line = _index.LastOnOrBefore(pfaId, day);
                    if (line == null) return null;
                    // هشدار تبدیل واحد (هر کدام یک‌بار) به هشدارهای کاردکس می‌رود
                    var warnings = new List<string>();
                    var perBase = FeePerBase(pfaId, line, warnings);
                    foreach (var w in warnings) if (!trace.Warnings.Contains(w)) trace.Warnings.Add(w);
                    return perBase;
                };

                if (_e._o.FacilityId == null) trace.Warnings.Add(PricingWarnings.NoFacility);
                else if (!_itemIds.TryGetValue(pfaId, out var itemId) || itemId == null)
                {
                    trace.NoInventoryItem = true;
                    trace.Warnings.Add(PricingWarnings.NoInventoryItem);
                }
                else if (!_transactions.TryGetValue(pfaId, out var txs) || txs == null)
                {
                    trace.InventoryItemId = itemId;
                    trace.TransactionsUnavailable = true;
                    trace.Warnings.Add(PricingWarnings.TransactionsUnavailable);
                }
                else
                {
                    trace.InventoryItemId = itemId;
                    var result = WalkPfa(pfaId, txs, trace.Steps);
                    trace.AvgPrice = result.Value;
                    trace.Warnings.AddRange(result.Warnings);
                }
                trace.Warnings.AddRange(lastWarnings.Where(w => !trace.Warnings.Contains(w)));
            }
        }
    }
}
