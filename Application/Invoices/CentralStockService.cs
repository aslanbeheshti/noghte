using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;

namespace NSShemroonPricingApp.Application.Invoices
{
    /// <summary>موجودی یک PFA در انبار مرکزی (جمع ردیف‌های inventory-items همان PFA).</summary>
    public class StockItem
    {
        public int PfaId { get; set; }
        public int ProductId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string CategoryTitle { get; set; } = string.Empty;

        /// <summary>onHandQty خام ERP و واحد همان ردیف</summary>
        public decimal ErpQty { get; set; }
        public string ErpUnit { get; set; } = string.Empty;

        /// <summary>موجودی به واحد قیمت snapshot (CentralStockService.ToPriceUnit)</summary>
        public decimal Qty { get; set; }
    }

    public class CentralStock
    {
        public int FacilityId { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;
        public Dictionary<int, StockItem> Items { get; set; } = new();
    }

    public interface ICentralStockService
    {
        /// <summary>
        /// موجودی فعال انبار مرکزی (= انبار مبنای تنظیمات) در یک تاریخ.
        /// اگر انبار/اتصال تنظیم نشده یا ERP پاسخ نداد، InvoiceException با پیام فارسی پرتاب می‌شود (صدور فاکتور متوقف می‌شود).
        /// </summary>
        Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default);
    }

    public class CentralStockService : ICentralStockService
    {
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _factory;

        public CentralStockService(ISettingsService settings, IErpClientFactory factory)
        {
            _settings = settings;
            _factory = factory;
        }

        public async Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default)
        {
            var s = await _settings.GetAsync(ct);
            if (s.ReferenceFacilityId is not int facilityId)
                throw new InvoiceException("انبار مرکزی (انبار مبنا) در «تنظیمات و اتصال» انتخاب نشده است.", 400);
            var connection = _settings.GetConnection(s)
                ?? throw new InvoiceException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).", 400);

            List<ErpInventoryItem>? items;
            try
            {
                items = await _factory.CreateReader(connection).GetInventoryItemsAsync(facilityId, date, ct);
            }
            catch (Exception ex) when (ex is ErpException or AggregateException or HttpRequestException)
            {
                throw new InvoiceException("موجودی انبار مرکزی خوانده نشد. " + PricingRunService.DescribeError(ex), 502);
            }
            if (items == null)
                throw new InvoiceException("موجودی انبار مرکزی از ERP خوانده نشد؛ کمی بعد دوباره تلاش کنید.", 502);

            return Build(facilityId, s.ReferenceFacilityTitle, items);
        }

        internal static CentralStock Build(int facilityId, string facilityTitle, IEnumerable<ErpInventoryItem> items)
        {
            var stock = new CentralStock { FacilityId = facilityId, FacilityTitle = facilityTitle };
            foreach (var g in items.Where(i => i.IsActive && i.PfaId is > 0).GroupBy(i => i.PfaId!.Value))
            {
                var first = g.First();
                var units = g.Select(i => i.UnitTitle ?? string.Empty).Distinct().ToList();
                stock.Items[g.Key] = new StockItem
                {
                    PfaId = g.Key,
                    ProductId = g.Select(i => i.ProductId).FirstOrDefault(p => p is > 0) ?? 0,
                    Title = first.PfaTitle ?? first.ProductTitle ?? ("#" + g.Key),
                    CategoryTitle = first.CategoryTitle ?? string.Empty,
                    ErpQty = g.Sum(i => i.OnHandQty ?? 0),
                    // ردیف‌های یک PFA ممکن است واحد/ضریب متفاوت داشته باشند: هر ردیف با ضریب خودش تبدیل و بعد جمع می‌شود
                    ErpUnit = units.Count == 1 ? units[0] : string.Join("/", units.Where(u => u.Length > 0)),
                    Qty = g.Sum(i => ToPriceUnit(i.OnHandQty ?? 0, i.UnitFactor))
                };
            }
            return stock;
        }

        /// <summary>
        /// موجودی به واحد قیمت snapshot. قیمت snapshot به ازای واحد پایه‌ی کالاست (PricingEngine.UnitBasis: به ازای ۱ واحد PFA ÷ unitFactor)،
        /// پس ۱ واحد PFA = unitFactor واحد پایه و onHandQty (به واحد PFA فرض شده) × unitFactor می‌شود.
        /// تنها جایی که واحد موجودی تبدیل می‌شود؛ اگر با داده‌ی واقعی ERP مبنا عوض شد، فقط همین متد اصلاح شود.
        /// </summary>
        internal static decimal ToPriceUnit(decimal onHandQty, decimal? unitFactor)
            => unitFactor is > 0 ? onHandQty * unitFactor.Value : onHandQty; // null/۰ = ضریب ۱
    }
}
