using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Pricing
{
    public partial class PricingEngine
    {
        /// <summary>
        /// پیمایش میانگین متحرک خود یک کالای BOM‌دار در انبار مبنا (تصمیم ۲۰۲۶-۱۰-۰۷). مقدارها به ازای واحد پایه‌ی کالا.
        /// Days = میانگین پایان هر روز از گام‌های همین پیمایش (برای والدهایی که این کالا جزءشان است).
        /// </summary>
        private sealed class OwnStockWalk
        {
            public int? ItemId;
            /// <summary>گردش قلم موجودی از ERP خوانده نشد (روش جمع BOM با هشدار)</summary>
            public bool TransactionsUnavailable;
            public decimal? Value;
            public decimal Qty;
            /// <summary>دست‌کم یک ورود با بهای BOM ناقص ارزش گرفت</summary>
            public bool Incomplete;
            public List<AppWalkStep> Steps = new();
            public AppDayAverages Days = new(Array.Empty<AppWalkStep>());
            public List<string> Warnings = new();

            /// <summary>میانگین پیمایش قابل استفاده است؛ وگرنه روش قبلی (جمع BOM روز مبنا) با هشدار</summary>
            public bool Usable => !TransactionsUnavailable && Steps.Count > 0 && Value.HasValue;
        }

        // بهای BOM روز: کش به ازای (PFA، روز) و محافظت از حلقه
        private readonly Dictionary<(int Pfa, DateOnly Day), (decimal? Value, bool Incomplete)> _dayCostMemo = new();
        private readonly HashSet<int> _dayCosting = new();
        private int _dayCostCycles;

        /// <summary>
        /// بهای BOM یک PFA در پایان یک روز به ازای واحد پایه: Σ (مقدار × تبدیل واحد × میانگین جزء در پایان همان روز) ÷ unitFactor.
        /// BOM همیشه همان BOM معتبر در تاریخ مبناست (قاعده‌ی ۳)؛ فقط قیمت اجزا روزانه است.
        /// جزء خام: میانگین پایان روز از گام‌های پیمایش خودش. جزء BOM‌دارِ موجود در انبار مبنا: میانگین پایان روز پیمایش خودش
        /// (پیش از اولین گردشش: بهای BOM همان روز)؛ جزء BOM‌دارِ بدون گردش: بهای BOM همان روز (بازگشتی).
        /// جزء بی‌میانگین فقط جمع را ناقص می‌کند (همان رفتار SumBom)؛ هیچ جزء قیمت‌دار = null. حلقه = جزء بی‌قیمت.
        /// </summary>
        private (decimal? Value, bool Incomplete) BomCostOn(int bomPfaId, DateOnly day)
        {
            if (_dayCostMemo.TryGetValue((bomPfaId, day), out var cached)) return cached;
            // همه‌ی اجزا «حذف‌شده از BOM» بودند: ۰ و کامل (همان SumBom)
            if (_emptiedByExclusion.Contains(bomPfaId)) return (0m, false);
            if (!_dayCosting.Add(bomPfaId))
            {
                _dayCostCycles++;
                return (null, true);
            }

            var cyclesBefore = _dayCostCycles;
            try
            {
                decimal sum = 0;
                var any = false;
                var incomplete = _ingredientsFailed.Contains(bomPfaId);
                foreach (var ing in Ingredients(bomPfaId))
                {
                    // همان تبدیل واحد SumBom (نبود تبدیل = ۱؛ هشدارش در درخت روز مبنا هست)
                    var childUnit = ProductUnit(ing.ProductId, ing);
                    var rate = ing.UnitId > 0 && childUnit > 0 && ing.UnitId != childUnit ? ConversionRate(ing.UnitId, childUnit) ?? 1m : 1m;
                    var (unit, childIncomplete) = ChildAverageOn(ing.ProductId, ing.ProductFeatureApplicabilities, day);
                    if (unit is decimal u) { sum += ing.Qty * rate * u; any = true; }
                    else incomplete = true;
                    if (childIncomplete) incomplete = true;
                }

                (decimal? Value, bool Incomplete) result = (any ? UnitBasis(sum, FactorOf(bomPfaId)) : null, incomplete);
                // نتیجه‌ای که حلقه در آن بریده شده به مسیر بستگی دارد؛ کش نمی‌شود
                if (_dayCostCycles == cyclesBefore) _dayCostMemo[(bomPfaId, day)] = result;
                return result;
            }
            finally
            {
                _dayCosting.Remove(bomPfaId);
            }
        }

        /// <summary>میانگین یک جزء BOM در پایان یک روز (به ازای واحد پایه‌ی جزء) و اینکه ناقص است.</summary>
        private (decimal? Avg, bool Incomplete) ChildAverageOn(int productId, List<int>? pfaIds, DateOnly day)
        {
            if (BomPfaFor(productId, pfaIds) is int bp)
            {
                var own = _source.OwnWalk(bp);
                if (own is { TransactionsUnavailable: false } && own.Steps.Count > 0)
                {
                    var (avg, flagged) = own.Days.At(day);
                    if (avg != null) return (avg, flagged);
                }
                return BomCostOn(bp, day);
            }
            // «کالای بی‌هزینه» تنظیمات: بهای روز ۰ و کامل (مثل RawCost)
            if (IsZeroCost(productId, pfaIds)) return (0m, false);
            return (_source.AverageOn(productId, CandidatePfas(productId, pfaIds), day), false);
        }

        // ------------------------------------------------------------------ کاردکس کالای BOM‌دار

        /// <summary>
        /// اجزای BOM فقط برای درخت یک کالا (سطح به سطح، هر سطح حداکثر ۶ هم‌زمان)؛ نه همه‌ی BOMهای ERP.
        /// </summary>
        private async Task LoadTreeIngredientsAsync(int rootPfaId, CancellationToken ct)
        {
            var seen = new HashSet<int>();
            var level = new List<int> { rootPfaId };
            while (level.Count > 0)
            {
                level = level.Where(seen.Add).ToList();
                await ReadIngredientsAsync(level.Where(id => _boms[id].Ingredients is null or { Count: 0 }).ToList(), null, ct);
                level = level
                    .SelectMany(Ingredients)
                    .Select(ing => BomPfaFor(ing.ProductId, ing.ProductFeatureApplicabilities))
                    .Where(b => b is int id && !seen.Contains(id))
                    .Select(b => b!.Value)
                    .Distinct()
                    .ToList();
            }
        }

        /// <summary>همه‌ی PFAهای دارای BOM در درخت یک کالا (خودش و زیرشاخه‌های BOM‌دار).</summary>
        private HashSet<int> TreeBomPfas(int rootPfaId)
        {
            var all = new HashSet<int>();
            var stack = new Stack<int>();
            stack.Push(rootPfaId);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!all.Add(id)) continue;
                foreach (var ing in Ingredients(id))
                    if (BomPfaFor(ing.ProductId, ing.ProductFeatureApplicabilities) is int b && !all.Contains(b)) stack.Push(b);
            }
            return all;
        }
    }
}
