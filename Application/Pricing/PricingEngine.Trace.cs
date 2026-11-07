using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>
    /// ردیابی میانگین متحرک «داخل اپ» یک PFA خام (یا کالای BOM‌دارِ موجود) در انبار مبنا تا تاریخ مبنا (کاردکس قیمت کالا).
    /// گام‌ها از همان پیمایش موتور (AppMovingAverage.Walk) می‌آیند، پس میانگین آخرین گام = میانگین موتور در همان تاریخ.
    /// </summary>
    public sealed class RawTrace
    {
        public int PfaId { get; set; }
        public int ProductId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = ProductKinds.Raw;
        /// <summary>واحد پایه‌ی کالا (برچسب همان ردیف قیمت موتور)</summary>
        public string Unit { get; set; } = string.Empty;
        public decimal QtyFactor { get; set; } = 1m;

        public int? InventoryItemId { get; set; }
        public bool NoInventoryItem { get; set; }
        public bool TransactionsUnavailable { get; set; }

        /// <summary>میانگین موتور در تاریخ مبنا (همان AvgPrice ردیف ماده اولیه)</summary>
        public decimal? AvgPrice { get; set; }
        /// <summary>آخرین قیمت موتور در تاریخ مبنا (همان LastPrice ردیف ماده اولیه)</summary>
        public decimal? LastPrice { get; set; }
        /// <summary>آخرین فی خرید تأییدشده تا یک روز (به ازای واحد پایه)، برای خلاصه‌ی روزانه</summary>
        public Func<DateOnly, decimal?> LastFeeOnOrBefore { get; set; } = _ => null;

        /// <summary>خود PFA دارای BOM است (قیمت‌گذاری از BOM یا از پیمایش خود کالا در انبار مبنا)</summary>
        public bool BomWalk { get; set; }
        /// <summary>کالای BOM‌دار با گردش خودش در انبار مبنا: میانگین موتور = میانگین همین پیمایش</summary>
        public bool OwnWalk { get; set; }
        /// <summary>در «کالاهای بی‌هزینه» تنظیمات است: موتور قیمت آن را ۰ می‌گذارد (پیمایش زیر فقط برای اطلاع)</summary>
        public bool ZeroCost { get; set; }

        public List<AppWalkStep> Steps { get; } = new();
        public List<string> Warnings { get; } = new();
    }

    public partial class PricingEngine
    {
        /// <summary>
        /// کاردکس قیمت یک PFA: فقط کالاها، PFAها و فهرست BOMها خوانده می‌شوند؛ PFA دارای BOM به TraceBomAsync می‌رود (پیمایش خود کالا
        /// با بهای BOM روز). برای بقیه همان سیم‌کشی AppPriceSource
        /// (AddRaw → پیش‌خوانی قلم موجودی، گردش‌ها و تبدیل واحدها → پیمایش) برای همین یک PFA اجرا می‌شود.
        /// گزینه‌ها باید منبع App و انبار مبنا داشته باشند؛ Date = پایان بازه. خطای کلی ERP پرتاب می‌شود.
        /// </summary>
        public async Task<RawTrace> TraceRawAsync(int pfaId, CancellationToken ct = default)
        {
            if (_source is not AppPriceSource app)
                throw new PricingException("کاردکس قیمت فقط در منبع «محاسبه داخل اپ» در دسترس است.");

            var productsTask = _reader.GetProductsAsync(ct);
            var pfasTask = _reader.GetPfasAsync(ct);
            var bomsTask = ReadBomsAsync(ct);
            await Task.WhenAll(productsTask, pfasTask, bomsTask);
            Ingest(new PricingCatalog { Products = productsTask.Result, Pfas = pfasTask.Result, Boms = bomsTask.Result });

            if (!_pfas.TryGetValue(pfaId, out var pf))
                throw new KardexException("این کالا در فهرست کالاهای ERP پیدا نشد.", 404);
            _products.TryGetValue(pf.ProductId, out var pr);
            // همان تشخیص موتور: نوع ERP، وگرنه داشتن BOM (خود PFA یا واریانت دیگری از همان کالا)
            var hasBom = _boms.ContainsKey(pfaId) || BomPfaFor(pf.ProductId, new[] { pfaId }) != null;

            var trace = new RawTrace
            {
                PfaId = pfaId,
                ProductId = pf.ProductId,
                Code = pf.Code ?? pr?.Code ?? string.Empty,
                Title = pf.Title ?? pr?.Title ?? pf.ProductTitle ?? ("#" + pfaId),
                Kind = KindOf(pr, hasBom),
                // همان برچسب واحد BuildRawRow
                Unit = (pf.UnitFactor is > 0 and not 1m ? pr?.UnitTitle : null) ?? pf.UnitTitle ?? pr?.UnitTitle ?? string.Empty,
                QtyFactor = pf.UnitFactor is > 0 ? pf.UnitFactor : 1m,
                BomWalk = _boms.ContainsKey(pfaId)
            };

            if (trace.BomWalk)
            {
                await TraceBomAsync(app, pf, trace, ct);
                return trace;
            }

            app.UseStock(null);
            var needs = new Needs();
            app.AddRaw(pf.ProductId, new[] { pfaId }, needs);
            await PrefetchAsync(needs, null, ct);

            app.Trace(pfaId, trace);
            // «کالای بی‌هزینه» تنظیمات: موتور این PFA را ۰ می‌گذارد؛ گردش واقعی برای اطلاع می‌ماند
            if (!hasBom && IsZeroCost(pf.ProductId, new List<int> { pfaId }))
            {
                trace.ZeroCost = true;
                trace.Warnings.Insert(0, PricingWarnings.ZeroCostKardex);
            }
            return trace;
        }

        /// <summary>
        /// کاردکس کالای دارای BOM: فقط درخت همین کالا (اجزا، گردش مواد اولیه‌ی برگ و کالاهای BOM‌دارِ موجود، تبدیل واحدها) خوانده
        /// و همان پیمایش خود کالا (OwnWalk) با گام‌ها اجرا می‌شود. قلم موجودی‌ها از موجودی انبار مبنا؛ اگر خوانده نشد، تک‌تک از ERP.
        /// </summary>
        private async Task TraceBomAsync(AppPriceSource app, ErpPfa pf, RawTrace trace, CancellationToken ct)
        {
            var stock = _o.FacilityId is int facility ? await ReadStockAsync(facility, ct) : null;
            app.UseStock(stock);
            app.LookupBomItems = stock == null;
            await LoadTreeIngredientsAsync(pf.Id, ct);

            var needs = new Needs();
            CollectPfa(pf.Id, new List<int> { pf.ProductId }, needs, new HashSet<string>());
            foreach (var bomPfa in TreeBomPfas(pf.Id)) app.AddBom(bomPfa, needs);
            await PrefetchAsync(needs, null, ct);

            app.TraceBom(pf.Id, trace);
        }

        /// <summary>فهرست BOMها فقط برای تشخیص نوع کالاست: خطای غیرکلی = بدون BOM؛ خطای کلی پرتاب می‌شود.</summary>
        private async Task<List<ErpBom>> ReadBomsAsync(CancellationToken ct)
        {
            try
            {
                return await _reader.GetBomsAsync(_o.Date, ct);
            }
            catch (ErpException ex) when (!ex.IsFatal)
            {
                return new List<ErpBom>();
            }
        }
    }
}
