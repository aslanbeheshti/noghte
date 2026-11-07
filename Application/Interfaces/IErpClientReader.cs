using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Interfaces
{
    /// <summary>
    /// خواننده‌ی تایپ‌شده‌ی ERP: پوسته‌ی {succeeded, result, error} را باز می‌کند و صفحه‌ها را پشت هم می‌خواند.
    /// متدهای «تک‌کالایی» (آخرین قیمت، کاردکس، تبدیل واحد) وقتی داده نیست null یا لیست خالی برمی‌گردانند؛
    /// خطاهای کلی (شبکه، احراز هویت، gateway) به‌صورت ErpException با IsFatal=true پرتاب می‌شوند.
    /// </summary>
    public interface IErpReader
    {
        Task<List<ErpProduct>> GetProductsAsync(CancellationToken ct = default);
        Task<List<ErpPfa>> GetPfasAsync(CancellationToken ct = default);
        Task<List<ErpBom>> GetBomsAsync(DateOnly date, CancellationToken ct = default);
        Task<List<ErpFacility>> GetFacilitiesAsync(CancellationToken ct = default);
        Task<List<ErpFinancialPeriod>> GetFinancialPeriodsAsync(CancellationToken ct = default);

        /// <summary>fee آخرین خرید (به ازای واحد PFA)، یا null اگر خریدی ثبت نشده.</summary>
        Task<decimal?> GetLastPurchasePriceAsync(int pfaId, CancellationToken ct = default);

        Task<List<ErpKardexItem>> GetKardexAsync(int periodId, int facilityId, int productId, CancellationToken ct = default);

        /// <summary>
        /// خلاصه‌ی کاردکس مالی دوره در یک انبار (یک فراخوانی صفحه‌بندی‌شده برای همه‌ی کالاها): initialQty/initialFee هر کالا.
        /// null یعنی «معلوم نیست» (ERP خطای غیرکلی داد)؛ خطاهای کلی پرتاب می‌شوند.
        /// </summary>
        Task<List<ErpKardexSummary>?> GetKardexSummaryAsync(int periodId, int facilityId, CancellationToken ct = default);

        /// <summary>
        /// موجودی فعال یک انبار در یک تاریخ (inventory-items، صفحه‌بندی‌شده).
        /// null یعنی «معلوم نیست» (ERP خطای غیرکلی داد)؛ خطاهای کلی پرتاب می‌شوند.
        /// </summary>
        Task<List<ErpInventoryItem>?> GetInventoryItemsAsync(int facilityId, DateOnly date, CancellationToken ct = default);

        /// <summary>ضریب تبدیل from→to، یا null اگر تبدیلی تعریف نشده.</summary>
        Task<decimal?> GetConversionRateAsync(int fromUnitId, int toUnitId, CancellationToken ct = default);

        /// <summary>
        /// اجزای BOM یک PFA در یک تاریخ (product-feature-applicabilities/{id}/boms/{date}/ingredients).
        /// null یعنی خوانده نشد (خطای غیرکلی)؛ خطاهای کلی پرتاب می‌شوند.
        /// </summary>
        Task<List<ErpIngredient>?> GetBomIngredientsAsync(int pfaId, DateOnly date, CancellationToken ct = default);

        /// <summary>سرفاکتورهای خرید (همه‌ی وضعیت‌ها، صفحه‌بندی‌شده). خطاها (کلی و غیرکلی) پرتاب می‌شوند.</summary>
        Task<List<ErpPurchaseInvoiceHeader>> GetPurchaseInvoicesAsync(CancellationToken ct = default);

        /// <summary>جزئیات یک فاکتور خرید (سطرها و رسیدهای متصل). null یعنی خوانده نشد (خطای غیرکلی).</summary>
        Task<ErpPurchaseInvoice?> GetPurchaseInvoiceAsync(int invoiceId, CancellationToken ct = default);

        /// <summary>
        /// شناسه‌ی قلم موجودی یک PFA در یک انبار (inventory-items?FacilityId=&amp;ProductFeatureApplicabilityId=).
        /// null یعنی قلمی نیست یا خوانده نشد (خطای غیرکلی).
        /// </summary>
        Task<int?> GetInventoryItemIdAsync(int facilityId, int pfaId, CancellationToken ct = default);

        /// <summary>گردش‌های یک قلم موجودی (inventory-items/{id}/transactions). null یعنی خوانده نشد (خطای غیرکلی).</summary>
        Task<List<ErpInventoryTransaction>?> GetInventoryItemTransactionsAsync(int inventoryItemId, CancellationToken ct = default);

        /// <summary>سرحواله‌های یک انبار (issuances?FacilityId=، همه‌ی وضعیت‌ها و هدف‌ها، صفحه‌بندی‌شده). خطاها (کلی و غیرکلی) پرتاب می‌شوند.</summary>
        Task<List<ErpIssuanceHeader>> GetIssuancesAsync(int facilityId, CancellationToken ct = default);

        /// <summary>جزئیات یک حواله با سطرها (issuances/{id}). null یعنی خوانده نشد (خطای غیرکلی).</summary>
        Task<ErpIssuance?> GetIssuanceAsync(int issuanceId, CancellationToken ct = default);

        /// <summary>
        /// گزینه‌های enum هدف حواله (enums/ISSUANCE-PURPOSE-TYPE، فقط خواندن). null = خوانده نشد.
        /// پیاده‌سازی پیش‌فرض null است (خواننده‌های آزمایشی قدیمی لازم نیست تغییر کنند).
        /// </summary>
        Task<List<ErpEnumOption>?> GetIssuancePurposesAsync(CancellationToken ct = default) => Task.FromResult<List<ErpEnumOption>?>(null);
    }
}
