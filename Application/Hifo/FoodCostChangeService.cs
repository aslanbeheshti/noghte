using System.Globalization;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>
    /// ورودی تب «تحلیل تغییر فودکست»: دو بازه (دوره و مبنای مقایسه) با همان فیلترهای تب کانال.
    /// هر دو دوره از <see cref="ChannelFoodCostService.BuildAsync"/> خوانده می‌شوند، پس عدد پایه با تب کانال یکی است.
    /// </summary>
    public sealed class FoodCostChangeQuery
    {
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        public DateOnly CompareFrom { get; init; }
        public DateOnly CompareTo { get; init; }
        /// <summary>شعبه‌ی اپ؛ null = همه‌ی شعب نگاشت‌شده</summary>
        public int? BranchId { get; init; }
        /// <summary>کلید مجموعه‌ی کانال («1»، «4,5»، «none»)؛ null = همه</summary>
        public string? Channel { get; init; }
        public int? BrandId { get; init; }
        public int? MenuId { get; init; }
        /// <summary>۱ = اجراهای HIFO ذخیره‌شده؛ ۲ = نتیجه‌ی کش‌شده‌ی مدل دوم</summary>
        public int Model { get; init; } = 1;
        public DateOnly? EvalDate { get; init; }
    }

    /// <summary>یک ردیف غذا × مجموعه‌ی کانال در دو دوره. فقط ردیف‌هایی می‌آیند که در هر دو دوره بهای معتبر دارند.</summary>
    public sealed class FoodCostChangeRow
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string ChannelKey { get; set; } = string.Empty;
        public string ChannelLabel { get; set; } = string.Empty;
        public bool NoChannel { get; set; }

        public decimal QuantityBase { get; set; }
        public decimal QuantityCurrent { get; set; }
        public decimal NetSalesBase { get; set; }
        public decimal NetSalesCurrent { get; set; }

        /// <summary>بهای غذای واحد (بدون بسته‌بندی)</summary>
        public decimal UnitCostBase { get; set; }
        public decimal UnitCostCurrent { get; set; }
        /// <summary>بهای بسته‌بندی واحد</summary>
        public decimal PackUnitBase { get; set; }
        public decimal PackUnitCurrent { get; set; }

        public decimal CostBase { get; set; }
        public decimal CostCurrent { get; set; }
        public decimal Delta { get; set; }

        /// <summary>اثر مقدار فروش: (مقدار تازه − مقدار مبنا) × بهای واحد مبنا</summary>
        public decimal VolumeEffect { get; set; }
        /// <summary>اثر بهای واحد: مقدار مبنا × (بهای واحد تازه − بهای واحد مبنا). نُرم رسپی و نرخ مواد هر دو اینجا هستند.</summary>
        public decimal RateEffect { get; set; }
        /// <summary>اثر متقابل؛ جمع سه اثر برابر تغییر همان ردیف است.</summary>
        public decimal Interaction { get; set; }

        /// <summary>سهم این ردیف در تغییر کل (درصد از قدرمطلق تغییر)</summary>
        public decimal? Share { get; set; }
        public decimal? FoodCostPctBase { get; set; }
        public decimal? FoodCostPctCurrent { get; set; }
        public decimal? FoodCostPctDelta { get; set; }
    }

    /// <summary>پل تغییر مبلغ فودکست. جمع پنج جزء دقیقاً برابر <see cref="Change"/> است.</summary>
    public sealed class FoodCostChangeBridge
    {
        /// <summary>اثر مقدار فروش</summary>
        public decimal Volume { get; set; }
        /// <summary>اثر بهای واحد روی سبد ثابت</summary>
        public decimal Rate { get; set; }
        /// <summary>اثر جابه‌جایی سبد غذا/کانال (ترکیب)</summary>
        public decimal Mix { get; set; }
        /// <summary>اثر ترکیب × تغییر بهای واحد</summary>
        public decimal MixRate { get; set; }
        /// <summary>اثر متقابل حجم و بهای واحد</summary>
        public decimal Interaction { get; set; }
    }

    /// <summary>پل تغییر فودکاست ٪. جمع سه جزء برابر تغییر است (واحد: واحد درصد).</summary>
    public sealed class FoodCostChangePctBridge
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
        public decimal AvgCostBase { get; set; }
        public decimal AvgCostCurrent { get; set; }
        public decimal? FoodCostPctBase { get; set; }
        public decimal? FoodCostPctCurrent { get; set; }
        public decimal? FoodCostPctChange { get; set; }
        public decimal PackagingBase { get; set; }
        public decimal PackagingCurrent { get; set; }
        public FoodCostChangeBridge AmountBridge { get; set; } = new();
        public FoodCostChangePctBridge PctBridge { get; set; } = new();
    }

    public sealed class FoodCostChangeResult
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string CompareFrom { get; set; } = string.Empty;
        public string CompareTo { get; set; } = string.Empty;
        public int Model { get; set; } = 1;
        public FoodCostChangeTotals Totals { get; set; } = new();
        public List<FoodCostChangeRow> Rows { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        /// <summary>ردیف‌هایی که در یک دوره بودند و در دوره‌ی دیگر نه</summary>
        public int NewRows { get; set; }
        public int RemovedRows { get; set; }
        /// <summary>ردیف‌هایی که در هر دو دوره بودند ولی بهای معتبر نداشتند و از پل کنار رفتند</summary>
        public int ExcludedRows { get; set; }
        public List<FoodCostChangeOption> ChannelOptions { get; set; } = new();
        public List<FoodCostChangeOption> BranchOptions { get; set; } = new();
        public List<FoodCostChangeBrandOption> BrandOptions { get; set; } = new();
        public List<FoodCostChangeMenuOption> MenuOptions { get; set; } = new();
    }

    /// <summary>گزینه‌ی فیلتر برند (از تب «برند و منو»)</summary>
    public sealed class FoodCostChangeBrandOption
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    /// <summary>گزینه‌ی فیلتر منو؛ <see cref="BrandId"/> تعیین می‌کند با کدام برند نمایش داده شود</summary>
    public sealed class FoodCostChangeMenuOption
    {
        public int Id { get; set; }
        public int BrandId { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public sealed class FoodCostChangeOption
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
    }

    /// <summary>
    /// تحلیل تغییر فودکست بین دو دوره: چرا هزینه‌ی مواد عوض شده و چرا فودکاست ٪ جابه‌جا شده.
    /// هر دو دوره از گزارش «فودکاست به تفکیک کانال» می‌آیند؛ فقط ردیف‌هایی که در هر دو دوره
    /// مقدار، فروش پوشش‌دار و بهای واحد معتبر دارند وارد پل می‌شوند، تا جمع جزءها با تغییر واقعی آشتی کند.
    /// </summary>
    public sealed class FoodCostChangeService
    {
        private readonly ChannelFoodCostService _channel;

        public FoodCostChangeService(ChannelFoodCostService channel) => _channel = channel;

        public async Task<(FoodCostChangeResult? Result, string? Error)> GetAsync(FoodCostChangeQuery q, CancellationToken ct = default)
        {
            if (q.From > q.To || q.CompareFrom > q.CompareTo)
                return (null, "بازه‌ی تاریخ معتبر نیست.");

            var (baseRes, baseErr) = await _channel.BuildAsync(new ChannelFoodCostQuery
            {
                From = q.CompareFrom,
                To = q.CompareTo,
                BranchId = q.BranchId,
                Channel = q.Channel,
                BrandId = q.BrandId,
                MenuId = q.MenuId,
                Model = q.Model,
                EvalDate = q.EvalDate
            }, null, ct);
            if (baseRes == null) return (null, baseErr ?? "گزارش دورهٔ مبنا خوانده نشد.");

            var (curRes, curErr) = await _channel.BuildAsync(new ChannelFoodCostQuery
            {
                From = q.From,
                To = q.To,
                BranchId = q.BranchId,
                Channel = q.Channel,
                BrandId = q.BrandId,
                MenuId = q.MenuId,
                Model = q.Model,
                EvalDate = q.EvalDate
            }, null, ct);
            if (curRes == null) return (null, curErr ?? "گزارش دورهٔ مقایسه خوانده نشد.");

            var result = Build(baseRes, curRes, q.Model);
            result.From = Iso(q.From);
            result.To = Iso(q.To);
            result.CompareFrom = Iso(q.CompareFrom);
            result.CompareTo = Iso(q.CompareTo);
            result.BranchOptions = (curRes.BranchOptions ?? baseRes.BranchOptions ?? new())
                .Select(b => new FoodCostChangeOption { Key = b.Id.ToString(CultureInfo.InvariantCulture), Title = b.Title })
                .ToList();
            result.ChannelOptions = (curRes.ChannelOptions ?? baseRes.ChannelOptions ?? new())
                .Select(c => new FoodCostChangeOption { Key = c.ChannelKey, Title = c.ChannelLabel })
                .ToList();
            result.BrandOptions = (curRes.BrandOptions ?? baseRes.BrandOptions ?? new())
                .Select(b => new FoodCostChangeBrandOption { Id = b.Id, Title = b.Title })
                .OrderBy(b => b.Title)
                .ToList();
            result.MenuOptions = (curRes.MenuOptions ?? baseRes.MenuOptions ?? new())
                .Select(m => new FoodCostChangeMenuOption { Id = m.Id, BrandId = m.BrandId, Title = m.Title })
                .OrderBy(m => m.Title)
                .ToList();
            return (result, null);
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string RowKey(ChannelFoodCostLine r) => r.PfaId + "|" + r.ChannelKey;

        private static FoodCostChangeResult Build(ChannelFoodCostResult baseR, ChannelFoodCostResult curR, int model)
        {
            var res = new FoodCostChangeResult { Model = model };

            var baseRows = AllRows(baseR).GroupBy(RowKey).ToDictionary(g => g.Key, g => g.First());
            var curRows = AllRows(curR).GroupBy(RowKey).ToDictionary(g => g.Key, g => g.First());
            var keys = baseRows.Keys.Union(curRows.Keys).ToList();

            var comparable = new List<FoodCostChangeRow>();
            var excluded = 0;

            foreach (var key in keys)
            {
                baseRows.TryGetValue(key, out var b);
                curRows.TryGetValue(key, out var c);
                var src = c ?? b!;

                if (b == null) res.NewRows++;
                if (c == null) res.RemovedRows++;

                // شرط قابل‌مقایسه بودن: در هر دو دوره مقدار، فروش پوشش‌دار و بهای واحد معتبر
                var usable = b != null && c != null
                    && b.Quantity > 0 && c.Quantity > 0
                    && b.CoveredNet > 0 && c.CoveredNet > 0
                    && b.UnitFoodCost.HasValue && c.UnitFoodCost.HasValue;

                if (!usable)
                {
                    if (b != null && c != null) excluded++;
                    continue;
                }

                var row = new FoodCostChangeRow
                {
                    PfaId = src.PfaId,
                    Code = src.Code,
                    Title = src.Title,
                    Unit = src.Unit,
                    ChannelKey = src.ChannelKey,
                    ChannelLabel = src.ChannelLabel,
                    NoChannel = src.NoChannel,
                    QuantityBase = b!.Quantity,
                    QuantityCurrent = c!.Quantity,
                    NetSalesBase = b.CoveredNet,
                    NetSalesCurrent = c.CoveredNet,
                    UnitCostBase = b.UnitFoodCost!.Value,
                    UnitCostCurrent = c.UnitFoodCost!.Value,
                    PackUnitBase = b.UnitPackagingCost ?? 0m,
                    PackUnitCurrent = c.UnitPackagingCost ?? 0m
                };

                row.CostBase = row.QuantityBase * row.UnitCostBase;
                row.CostCurrent = row.QuantityCurrent * row.UnitCostCurrent;
                row.Delta = row.CostCurrent - row.CostBase;
                row.VolumeEffect = (row.QuantityCurrent - row.QuantityBase) * row.UnitCostBase;
                row.RateEffect = (row.UnitCostCurrent - row.UnitCostBase) * row.QuantityBase;
                row.Interaction = row.Delta - row.VolumeEffect - row.RateEffect;

                row.FoodCostPctBase = b.CoveredNet > 0 ? b.FoodCost * 100m / b.CoveredNet : null;
                row.FoodCostPctCurrent = c.CoveredNet > 0 ? c.FoodCost * 100m / c.CoveredNet : null;
                row.FoodCostPctDelta = row.FoodCostPctBase.HasValue && row.FoodCostPctCurrent.HasValue
                    ? row.FoodCostPctCurrent.Value - row.FoodCostPctBase.Value
                    : null;

                comparable.Add(row);
            }

            if (excluded > 0)
                res.Warnings.Add($"{excluded} ترکیب غذا و کانال در یکی از دو دوره بهای معتبر نداشت و در پل نیامده است.");
            if (res.NewRows > 0)
                res.Warnings.Add($"{res.NewRows} ترکیب غذا و کانال فقط در دورهٔ جاری فروش داشته.");
            if (res.RemovedRows > 0)
                res.Warnings.Add($"{res.RemovedRows} ترکیب غذا و کانال فقط در دورهٔ مبنا فروش داشته.");

            var t = res.Totals;
            t.QuantityBase = comparable.Sum(r => r.QuantityBase);
            t.QuantityCurrent = comparable.Sum(r => r.QuantityCurrent);
            t.CoveredNetBase = comparable.Sum(r => r.NetSalesBase);
            t.CoveredNetCurrent = comparable.Sum(r => r.NetSalesCurrent);
            t.CostBase = comparable.Sum(r => r.CostBase);
            t.CostCurrent = comparable.Sum(r => r.CostCurrent);
            t.PackagingBase = comparable.Sum(r => r.QuantityBase * r.PackUnitBase);
            t.PackagingCurrent = comparable.Sum(r => r.QuantityCurrent * r.PackUnitCurrent);
            t.Change = t.CostCurrent - t.CostBase;
            t.ChangePct = t.CostBase != 0m ? t.Change * 100m / t.CostBase : null;
            t.AvgCostBase = t.QuantityBase != 0m ? t.CostBase / t.QuantityBase : 0m;
            t.AvgCostCurrent = t.QuantityCurrent != 0m ? t.CostCurrent / t.QuantityCurrent : 0m;
            t.FoodCostPctBase = t.CoveredNetBase != 0m ? t.CostBase * 100m / t.CoveredNetBase : null;
            t.FoodCostPctCurrent = t.CoveredNetCurrent != 0m ? t.CostCurrent * 100m / t.CoveredNetCurrent : null;
            t.FoodCostPctChange = t.FoodCostPctBase.HasValue && t.FoodCostPctCurrent.HasValue
                ? t.FoodCostPctCurrent.Value - t.FoodCostPctBase.Value
                : null;

            // ---- پل مبلغ: مقدار کل × بهای میانگین، بعد بهای میانگین به نرخ و ترکیب شکسته می‌شود ----
            var q0 = t.QuantityBase;
            var q1 = t.QuantityCurrent;
            var c0 = t.AvgCostBase;
            var c1 = t.AvgCostCurrent;
            var rate = 0m;
            var mix = 0m;
            var mixRate = 0m;
            if (q0 != 0m)
            {
                foreach (var r in comparable)
                {
                    var s0 = r.QuantityBase / q0;
                    var s1 = q1 != 0m ? r.QuantityCurrent / q1 : 0m;
                    var dC = r.UnitCostCurrent - r.UnitCostBase;
                    rate += q0 * s0 * dC;
                    mix += q0 * (s1 - s0) * r.UnitCostBase;
                    mixRate += q0 * (s1 - s0) * dC;
                }
            }

            t.AmountBridge = new FoodCostChangeBridge
            {
                Volume = (q1 - q0) * c0,
                Rate = rate,
                Mix = mix,
                MixRate = mixRate,
                Interaction = (q1 - q0) * (c1 - c0)
            };

            // ---- پل فودکاست ٪: اثر بها، اثر قیمت فروش، اثر متقابل ----
            if (t.CoveredNetBase != 0m && t.CoveredNetCurrent != 0m)
            {
                var n0 = t.CoveredNetBase;
                var n1 = t.CoveredNetCurrent;
                var dCost = t.Change;
                t.PctBridge = new FoodCostChangePctBridge
                {
                    CostEffect = dCost * 100m / n0,
                    PriceEffect = t.CostBase * (1m / n1 - 1m / n0) * 100m,
                    Interaction = dCost * (1m / n1 - 1m / n0) * 100m
                };
            }

            var absChange = Math.Abs(t.Change);
            foreach (var r in comparable)
                r.Share = absChange != 0m ? r.Delta * 100m / absChange : null;

            res.ExcludedRows = excluded;
            res.Rows = comparable
                .OrderByDescending(r => Math.Abs(r.Delta))
                .ToList();
            return res;
        }

        private static IEnumerable<ChannelFoodCostLine> AllRows(ChannelFoodCostResult r)
        {
            foreach (var x in r.Rows ?? new()) yield return x;
            foreach (var x in r.NoChannelRows ?? new()) yield return x;
        }
    }
}
