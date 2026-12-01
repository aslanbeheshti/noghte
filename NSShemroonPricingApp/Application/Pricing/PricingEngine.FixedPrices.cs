namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>
    /// حالت افزودنی «قیمت ثابت مواد اولیه» (مدل دوم فودکاست HIFO؛ پیش‌فرض خاموش):
    /// BOMها از <see cref="PricingEngineOptions.BomDate"/> (روز فروش) خوانده می‌شوند و قیمت هر PFA خام فقط از
    /// <see cref="PricingEngineOptions.FixedRawPrices"/> (قیمت HIFO اجرای ذخیره‌شده‌ی روز ارزیابی) می‌آید.
    /// همان تبدیل واحد، قاعده‌ی چند واریانت، قاعده‌ی حلقه و قاعده‌ی «فقط BOM» مسیر HIFO؛ هیچ قیمت، کاردکس یا گردشی از ERP خوانده نمی‌شود.
    /// وقتی FixedRawPrices = null است هیچ‌کدام از این کدها اجرا نمی‌شود (قیمت‌گذاری روز و HIFO بدون تغییر).
    /// </summary>
    public partial class PricingEngine
    {
        /// <summary>
        /// مسیر HIFO یک کالای خام در حالت قیمت ثابت: قیمت هر واریانت از نقشهٔ اجرای ذخیره‌شده، بعد قاعده‌ی چند واریانت.
        /// هیچ قیمتی = ناقص با هشدار (مثل HIFO به والدها می‌رسد و بخش قیمت‌دار جمع می‌شود).
        /// </summary>
        private NodeCost FixedRawCost(int productId, List<int>? pfaIds)
        {
            var node = new NodeCost { Kind = ProductKinds.Raw };
            var values = new List<decimal>();
            var candidates = CandidatePfas(productId, pfaIds);
            foreach (var id in candidates)
            {
                if (_o.FixedRawPrices!.TryGetValue(id, out var p) && (p > 0 || (p == 0 && _o.IncludeZeroFixedRawPrices))) values.Add(p);
            }
            if (values.Count > 0)
            {
                node.UnitHifo = Combine(values);
                node.HifoSource = HifoSources.Fixed;
                // چند واریانت که فقط بعضی قیمت دارند: قیمت از واریانت‌های قیمت‌دار، ولی ناقص با هشدار
                if (values.Count < candidates.Count)
                {
                    node.IncompleteHifo = true;
                    node.HifoWarnings.Add(HifoWarnings.SomeVariantsNotInFixedRun);
                }
            }
            else
            {
                node.IncompleteHifo = true;
                node.HifoWarnings.Add(HifoWarnings.NotInFixedRun);
            }
            return node;
        }

        /// <summary>منبع خالی: در حالت قیمت ثابت هیچ خواندنی از ERP برای قیمت لازم نیست (فقط BOM، اجزا و تبدیل واحد).</summary>
        private sealed class FixedPriceSource : IPriceSource
        {
            public void UseStock(List<Common.ErpInventoryItem>? stock) { }

            // ردیف‌های ماده اولیه (RawTargets) از همین مجموعه ساخته می‌شوند
            public void AddRaw(int productId, IReadOnlyCollection<int> pfaIds, Needs needs)
            {
                foreach (var id in pfaIds) needs.LastPricePfas.Add(id);
            }

            public IEnumerable<Func<CancellationToken, Task>> Prefetch(Needs needs) => Array.Empty<Func<CancellationToken, Task>>();
            public (decimal? Fee, List<string> Warnings) LastPrice(int pfaId) => (null, new List<string>());
            public MovingAverageResult Average(int productId, IReadOnlyCollection<int> pfaIds) => new();
            public void AddBom(int bomPfaId, Needs needs) { }
            public OwnStockWalk? OwnWalk(int bomPfaId) => null;
            public decimal? AverageOn(int productId, IReadOnlyCollection<int> pfaIds, DateOnly day) => null;
            public (decimal? Value, int Count, List<string> Warnings) Last3(int pfaId) => (null, 0, new List<string>());
        }
    }
}
