using System.Globalization;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>
    /// تحلیل تغییر فودکست: چرا هزینهٔ مواد بین دو دوره عوض شده و چرا فودکاست ٪ جابه‌جا شده.
    /// ورودی هر دو دوره از همان گزارش «فودکاست ٪ (سپیدز)» گرفته می‌شود، پس عدد پایه با تب موجود یکی است.
    /// </summary>
    public sealed class FoodCostChangeQuery
    {
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        public DateOnly CompareFrom { get; init; }
        public DateOnly CompareTo { get; init; }
        public IReadOnlyList<int>? BranchIds { get; init; }
        public IReadOnlyList<int>? PfaIds { get; init; }
    }

    /// <summary>یک غذا در دو دوره. نرخ واحد = HIFO وزنی؛ خالی یعنی آن دوره پوشش HIFO نداشت.</summary>
    public sealed class FoodCostChangeDish
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal QuantityBase { get; set; }
        public decimal QuantityCurrent { get; set; }
        public decimal NetSalesBase { get; set; }
        public decimal NetSalesCurrent { get; set; }
        public decimal? UnitCostBase { get; set; }
        public decimal? UnitCostCurrent { get; set; }
        public decimal? CostBase { get; set; }
        public decimal? CostCurrent { get; set; }
        public decimal? Delta { get; set; }
        /// <summary>سهم این غذا در تغییر کل (درصد از قدرمطلق تغییر)</summary>
        public decimal? Share { get; set; }
        public decimal? FoodCostPctBase { get; set; }
        public decimal? FoodCostPctCurrent { get; set; }
        public decimal? FoodCostPctDelta { get; set; }
        /// <summary>اثر نرخ روی همین غذا: (نرخ تازه − نرخ قبلی) × مقدار قبلی</summary>
        public decimal? RateEffect { get; set; }
        /// <summary>اثر مقدار روی همین غذا: نرخ قبلی × (مقدار تازه − مقدار قبلی)</summary>
        public decimal? QuantityEffect { get; set; }
        /// <summary>اثر متقابل نرخ و مقدار؛ جمع سه اثر برابر تغییر همان غذا است.</summary>
        public decimal? Interaction { get; set; }
        public string? Reason { get; set; }
    }

    /// <summary>پل تغییر مبلغ فودکست. جمع پنج جزء دقیقاً برابر <see cref="Change"/> است.</summary>
    public sealed class FoodCostAmountBridge
    {
        public decimal Volume { get; set; }
        public decimal Rate { get; set; }
        public decimal Mix { get; set; }
        public decimal MixRate { get; set; }
        public decimal Interaction { get; set; }
    }

    /// <summary>پل تغییر فودکاست ٪. جمع سه جزء دقیقاً برابر <see cref="Change"/> است (واحد: واحد درصد).</summary>
    public sealed class FoodCostPctBridge
    {
        public decimal CostEffect { get; set; }
        public decimal PriceEffect { get; set; }
        public decimal Interaction { get; set; }
    }

    public sealed class FoodCostChangeTotals
    {
        public decimal QuantityBase { get; set; }
        public decimal QuantityCurrent { get; set; }
        public decimal CoveredNetBase { get; set; }
        public decimal CoveredNetCurrent { get; set; }
        public decimal CostBase { get; set; }
        public decimal CostCurrent { get; set; }
        public decimal Change { get; set; }
        public decimal? ChangePct { get; set; }
        public decimal AverageCostBase { get; set; }
        public decimal AverageCostCurrent { get; set; }
        public decimal? FoodCostPctBase { get; set; }
        public decimal? FoodCostPctCurrent { get; set; }
        public decimal? FoodCostPctChange { get; set; }
        public FoodCostAmountBridge AmountBridge { get; set; } = new();
        public FoodCostPctBridge PctBridge { get; set; } = new();
    }

    public sealed class FoodCostChangeResult
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string CompareFrom { get; set; } = string.Empty;
        public string CompareTo { get; set; } = string.Empty;
        public FoodCostChangeTotals Totals { get; set; } = new();
        public List<FoodCostChangeDish> Dishes { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        /// <summary>غذاهایی که در یک دوره بودند و در دورهٔ دیگر نه</summary>
        public int NewDishes { get; set; }
        public int RemovedDishes { get; set; }
    }

    public sealed class FoodCostChangeService
    {
        private readonly IHifoFoodCostService _foodCost;

        public FoodCostChangeService(IHifoFoodCostService foodCost) => _foodCost = foodCost;

        public async Task<(FoodCostChangeResult? Result, string? Error)> GetAsync(FoodCostChangeQuery q, CancellationToken ct = default)
        {
            var (baseResult, baseErr) = await _foodCost.GetAsync(new FoodCostQuery
            {
                From = q.CompareFrom,
                To = q.CompareTo,
                BranchIds = q.BranchIds,
                PfaIds = q.PfaIds
            }, ct);
            if (baseResult == null) return (null, baseErr ?? "گزارش دورهٔ مبنا خوانده نشد.");

            var (curResult, curErr) = await _foodCost.GetAsync(new FoodCostQuery
            {
                From = q.From,
                To = q.To,
                BranchIds = q.BranchIds,
                PfaIds = q.PfaIds
            }, ct);
            if (curResult == null) return (null, curErr ?? "گزارش دورهٔ مقایسه خوانده نشد.");

            var result = Build(baseResult, curResult);
            result.From = Iso(q.From);
            result.To = Iso(q.To);
            result.CompareFrom = Iso(q.CompareFrom);
            result.CompareTo = Iso(q.CompareTo);
            return (result, null);
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static FoodCostChangeResult Build(FoodCostResult baseR, FoodCostResult curR)
        {
            var res = new FoodCostChangeResult();
            var baseBy = baseR.Dishes.Where(d => d.PfaId > 0).GroupBy(d => d.PfaId).ToDictionary(g => g.Key, g => g.First());
            var curBy = curR.Dishes.Where(d => d.PfaId > 0).GroupBy(d => d.PfaId).ToDictionary(g => g.Key, g => g.First());

            var ids = baseBy.Keys.Union(curBy.Keys).OrderBy(x => x).ToList();
            var rows = new List<FoodCostChangeDish>(ids.Count);

            foreach (var id in ids)
            {
                baseBy.TryGetValue(id, out var b);
                curBy.TryGetValue(id, out var c);
                var src = c ?? b!;

                var row = new FoodCostChangeDish
                {
                    PfaId = id,
                    Code = src.Code,
                    Title = src.Title,
                    Unit = src.Unit,
                    QuantityBase = b?.Quantity ?? 0m,
                    QuantityCurrent = c?.Quantity ?? 0m,
                    NetSalesBase = b?.NetSales ?? 0m,
                    NetSalesCurrent = c?.NetSales ?? 0m,
                    UnitCostBase = b?.HifoCost,
                    UnitCostCurrent = c?.HifoCost,
                    FoodCostPctBase = b?.FoodCostPct,
                    FoodCostPctCurrent = c?.FoodCostPct,
                    Reason = c?.Reason ?? b?.Reason
                };

                if (b == null) res.NewDishes++;
                if (c == null) res.RemovedDishes++;

                if (row.UnitCostBase.HasValue && row.UnitCostCurrent.HasValue)
                {
                    row.CostBase = row.QuantityBase * row.UnitCostBase.Value;
                    row.CostCurrent = row.QuantityCurrent * row.UnitCostCurrent.Value;
                    row.Delta = row.CostCurrent.Value - row.CostBase.Value;
                    row.RateEffect = (row.UnitCostCurrent.Value - row.UnitCostBase.Value) * row.QuantityBase;
                    row.QuantityEffect = row.UnitCostBase.Value * (row.QuantityCurrent - row.QuantityBase);
                    row.Interaction = row.Delta.Value - row.RateEffect.Value - row.QuantityEffect.Value;
                }
                else if (row.UnitCostBase.HasValue && row.QuantityCurrent == 0m)
                {
                    // غذا در دورهٔ مقایسه فروش نداشته: کل کاهش، اثر مقدار است.
                    row.CostBase = row.QuantityBase * row.UnitCostBase.Value;
                    row.CostCurrent = 0m;
                    row.Delta = -row.CostBase.Value;
                    row.RateEffect = 0m;
                    row.QuantityEffect = row.Delta;
                    row.Interaction = 0m;
                }
                else if (row.UnitCostCurrent.HasValue && row.QuantityBase == 0m)
                {
                    row.CostBase = 0m;
                    row.CostCurrent = row.QuantityCurrent * row.UnitCostCurrent.Value;
                    row.Delta = row.CostCurrent.Value;
                    row.RateEffect = 0m;
                    row.QuantityEffect = 0m;
                    row.Interaction = row.Delta;
                }

                if (row.FoodCostPctBase.HasValue && row.FoodCostPctCurrent.HasValue)
                    row.FoodCostPctDelta = row.FoodCostPctCurrent.Value - row.FoodCostPctBase.Value;

                rows.Add(row);
            }

            // جمع‌ها فقط روی غذاهایی که هر دو دوره نرخ HIFO دارند، تا پل با تغییر واقعی آشتی کند.
            var covered = rows.Where(r => r.UnitCostBase.HasValue && r.UnitCostCurrent.HasValue).ToList();
            var uncovered = rows.Count - covered.Count;
            if (uncovered > 0)
                res.Warnings.Add($"{uncovered} غذا در یکی از دو دوره نرخ HIFO نداشت و در پل تغییر نیامده است.");

            var t = res.Totals;
            t.QuantityBase = covered.Sum(r => r.QuantityBase);
            t.QuantityCurrent = covered.Sum(r => r.QuantityCurrent);
            t.CoveredNetBase = covered.Sum(r => r.NetSalesBase);
            t.CoveredNetCurrent = covered.Sum(r => r.NetSalesCurrent);
            t.CostBase = covered.Sum(r => r.CostBase ?? 0m);
            t.CostCurrent = covered.Sum(r => r.CostCurrent ?? 0m);
            t.Change = t.CostCurrent - t.CostBase;
            t.ChangePct = t.CostBase != 0m ? t.Change / t.CostBase * 100m : null;
            t.AverageCostBase = t.QuantityBase != 0m ? t.CostBase / t.QuantityBase : 0m;
            t.AverageCostCurrent = t.QuantityCurrent != 0m ? t.CostCurrent / t.QuantityCurrent : 0m;
            t.FoodCostPctBase = t.CoveredNetBase != 0m ? t.CostBase / t.CoveredNetBase * 100m : null;
            t.FoodCostPctCurrent = t.CoveredNetCurrent != 0m ? t.CostCurrent / t.CoveredNetCurrent * 100m : null;
            t.FoodCostPctChange = t.FoodCostPctBase.HasValue && t.FoodCostPctCurrent.HasValue
                ? t.FoodCostPctCurrent.Value - t.FoodCostPctBase.Value
                : null;

            // پل مبلغ: مقدار کل × بهای میانگین، سپس بهای میانگین به نرخ و ترکیب منو شکسته می‌شود.
            var q0 = t.QuantityBase;
            var q1 = t.QuantityCurrent;
            var c0 = t.AverageCostBase;
            var c1 = t.AverageCostCurrent;

            var rate = 0m;
            var mix = 0m;
            var mixRate = 0m;
            if (q0 != 0m)
            {
                foreach (var r in covered)
                {
                    var s0 = r.QuantityBase / q0;
                    var s1 = q1 != 0m ? r.QuantityCurrent / q1 : 0m;
                    var dC = r.UnitCostCurrent!.Value - r.UnitCostBase!.Value;
                    rate += q0 * s0 * dC;
                    mix += q0 * (s1 - s0) * r.UnitCostBase!.Value;
                    mixRate += q0 * (s1 - s0) * dC;
                }
            }

            t.AmountBridge = new FoodCostAmountBridge
            {
                Volume = (q1 - q0) * c0,
                Rate = rate,
                Mix = mix,
                MixRate = mixRate,
                Interaction = (q1 - q0) * (c1 - c0)
            };

            // پل فودکاست ٪: بهای هر واحد، قیمت فروش، و اثر متقابل.
            if (t.CoveredNetBase != 0m && t.CoveredNetCurrent != 0m)
            {
                var n0 = t.CoveredNetBase;
                var n1 = t.CoveredNetCurrent;
                var dCost = t.CostCurrent - t.CostBase;
                t.PctBridge = new FoodCostPctBridge
                {
                    CostEffect = dCost / n0 * 100m,
                    PriceEffect = t.CostBase * (1m / n1 - 1m / n0) * 100m,
                    Interaction = dCost * (1m / n1 - 1m / n0) * 100m
                };
            }

            var absChange = Math.Abs(t.Change);
            foreach (var r in rows)
                r.Share = absChange != 0m && r.Delta.HasValue ? r.Delta.Value / absChange * 100m : null;

            res.Dishes = rows
                .OrderByDescending(r => Math.Abs(r.Delta ?? 0m))
                .ToList();

            return res;
        }
    }
}
