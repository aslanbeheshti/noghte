using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;

namespace PricingEngineTests;

/// <summary>ترتیب پیمایش = ترتیب ثبت قطعی در ERP (applyingDate)، همان ترتیبی که ERP مانده را با آن حساب می‌کند.</summary>
public class ApplyingOrderTests
{
    private static ErpInventoryTransaction T(int sign, string purpose, decimal qty, string occured, string created, string? applied, string? refNo = null) => new()
    {
        InventoryItemTransactionType = sign, Purpose = purpose, Qty = qty,
        OccuredOn = occured, CreationDate = created, ApplyingDate = applied, ReferenceNo = refNo
    };

    // نمونه‌ی واقعی اسفناج ۱۴۰۵/۰۷/۰۴: خروجی ۲۰ زودتر ساخته ولی دیرتر ثبت شد
    [Fact]
    public void SameDay_OutCreatedEarlierButAppliedLater_NoNegativeStock()
    {
        var txs = new[]
        {
            T(1, "انبارگردانی", 18, "2026-09-26T00:00:00", "2026-09-26T08:00:00", "2026-09-26T08:00:01"),
            T(-1, "انتقال", 20, "2026-09-26T00:00:00", "2026-09-26T12:54:58", "2026-09-26T13:45:42"),
            T(1, "انتقال", 2, "2026-09-26T00:00:00", "2026-09-26T13:43:44", "2026-09-26T13:43:48")
        };

        var walk = AppMovingAverage.Walk(txs, new DateOnly(2026, 10, 4), new AppWalkPrices { OpeningFee = 100m });

        Assert.DoesNotContain(PricingWarnings.ComputedStockNegative, walk.Warnings);
        Assert.Equal(0m, walk.Qty);
    }

    [Fact]
    public void MissingApplyingDate_FallsBackToCreationDate()
    {
        var txs = new[]
        {
            T(-1, "انتقال", 5, "2026-09-26T00:00:00", "2026-09-26T12:00:00", null),
            T(1, "انبارگردانی", 10, "2026-09-26T00:00:00", "2026-09-26T08:00:00", null)
        };

        var walk = AppMovingAverage.Walk(txs, new DateOnly(2026, 10, 4), new AppWalkPrices { OpeningFee = 100m });

        Assert.DoesNotContain(PricingWarnings.ComputedStockNegative, walk.Warnings);
        Assert.Equal(5m, walk.Qty);
        Assert.Equal(100m, walk.Value);
    }
}
