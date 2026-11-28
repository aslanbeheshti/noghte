using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Infrastructure.ErpClient;

namespace PricingEngineTests;

/// <summary>ErpReader روی یک IErpClient ساختگی: تفکیک خطای کلی از «داده نیست» و صفحه‌بندی.</summary>
public class ErpReaderTests
{
    private sealed class StubClient : IErpClient
    {
        private readonly Func<string, string> _handler;
        public List<string> Paths { get; } = new();
        public StubClient(Func<string, string> handler) => _handler = handler;

        public Task<string> GetAsync(string path, CancellationToken ct = default)
        {
            Paths.Add(path);
            try { return Task.FromResult(_handler(path)); }
            catch (Exception ex) { return Task.FromException<string>(ex); }
        }
    }

    private static ErpReader Reader(Func<string, string> handler) => new(new StubClient(handler));

    private static string Throw(int status) => throw new ErpException("err " + status, status, "");

    [Theory]
    [InlineData(0)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    public async Task FatalStatus_PropagatesFromSingleItemMethods(int status)
    {
        var reader = Reader(_ => Throw(status));

        Assert.Equal(status, (await Assert.ThrowsAsync<ErpException>(() => reader.GetLastPurchasePriceAsync(10))).StatusCode);
        Assert.Equal(status, (await Assert.ThrowsAsync<ErpException>(() => reader.GetKardexAsync(2, 1, 1))).StatusCode);
        Assert.Equal(status, (await Assert.ThrowsAsync<ErpException>(() => reader.GetConversionRateAsync(1, 2))).StatusCode);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(422)]
    [InlineData(400)]
    public async Task NotFoundStatus_GivesNullOrEmpty(int status)
    {
        var reader = Reader(_ => Throw(status));

        Assert.Null(await reader.GetLastPurchasePriceAsync(10));
        Assert.Empty(await reader.GetKardexAsync(2, 1, 1));
        Assert.Null(await reader.GetConversionRateAsync(1, 2));
    }

    [Fact]
    public async Task SucceededFalse_GivesNullOrEmpty()
    {
        var reader = Reader(_ => "{\"succeeded\":false,\"result\":null,\"error\":{\"code\":1,\"message\":\"یافت نشد\"}}");

        Assert.Null(await reader.GetLastPurchasePriceAsync(10));
        Assert.Empty(await reader.GetKardexAsync(2, 1, 1));
        Assert.Null(await reader.GetConversionRateAsync(1, 2));
    }

    [Fact]
    public async Task Success_UnwrapsResult()
    {
        var reader = Reader(p =>
            p.StartsWith("purchase-invoices") ? "{\"succeeded\":true,\"result\":{\"fee\":1650000,\"productFeatureApplicabilityId\":10}}" :
            p.StartsWith("unit-of-measures") ? "{\"succeeded\":true,\"result\":{\"rate\":0.001}}" :
            "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":5,\"occuredOn\":\"2026-04-01T00:00:00\",\"runningQtyBalance\":2,\"runningAmountBalance\":10}]}}");

        Assert.Equal(1650000m, await reader.GetLastPurchasePriceAsync(10));
        Assert.Equal(0.001m, await reader.GetConversionRateAsync(2, 1));
        var k = Assert.Single(await reader.GetKardexAsync(2, 1, 1));
        Assert.Equal(2m, k.RunningQtyBalance);
    }

    [Fact]
    public async Task PurchaseInvoiceDetail_ReadsWholeLineDiscountSeparatelyFromTax()
    {
        var reader = Reader(_ => """
            {"succeeded":true,"result":{"id":1,"items":[{"productFeatureApplicabilityId":10,"qty":2,"unitId":1,"fee":100,"discountAmount":20,"taxAmount":18}]}}
            """);

        var invoice = await reader.GetPurchaseInvoiceAsync(1);
        var item = Assert.Single(invoice!.Items!);
        Assert.Equal(100m, item.Fee);
        Assert.Equal(20m, item.DiscountAmount);
    }

    [Fact]
    public async Task KardexSummary_PagedWithFacilityFilter_NonFatalIsNull_FatalPropagates()
    {
        var client = new StubClient(p => "{\"succeeded\":true,\"result\":{\"totalItems\":2,\"items\":[" +
            "{\"productId\":1,\"facilityId\":11,\"initialQty\":80.5,\"initialFee\":90000}," +
            "{\"productId\":2,\"facilityId\":11,\"initialQty\":0,\"initialFee\":0}]}}");
        var rows = await new ErpReader(client).GetKardexSummaryAsync(2, 11);

        Assert.Equal("financial-periods/2/financial-kardices?FacilityId=11&PageNo=1&PageSize=500", Assert.Single(client.Paths));
        Assert.Equal(2, rows!.Count);
        Assert.Equal(80.5m, rows[0].InitialQty);

        Assert.Null(await Reader(_ => Throw(422)).GetKardexSummaryAsync(2, 11));
        Assert.Equal(401, (await Assert.ThrowsAsync<ErpException>(() => Reader(_ => Throw(401)).GetKardexSummaryAsync(2, 11))).StatusCode);
    }

    private static string Page(int pageNo, int count, int? total)
    {
        var start = (pageNo - 1) * 500;
        var items = string.Join(",", Enumerable.Range(start + 1, count).Select(i => "{\"id\":" + i + ",\"title\":\"p" + i + "\",\"unitId\":1}"));
        var totalPart = total.HasValue ? "\"totalItems\":" + total + "," : "";
        return "{\"succeeded\":true,\"result\":{" + totalPart + "\"items\":[" + items + "]}}";
    }

    private static int PageNo(string path) => int.Parse(path.Split("PageNo=")[1].Split('&')[0]);

    [Fact]
    public async Task Paging_WithTotalItems_StopsAtTotal()
    {
        // ۱۲۰۰ قلم: ۵۰۰ + ۵۰۰ + ۲۰۰
        var client = new StubClient(p => { var n = PageNo(p); return Page(n, n < 3 ? 500 : 200, 1200); });
        var all = await new ErpReader(client).GetProductsAsync();

        Assert.Equal(1200, all.Count);
        Assert.Equal(3, client.Paths.Count);
        Assert.Equal("products?PageNo=1&PageSize=500", client.Paths[0]);
    }

    [Fact]
    public async Task Paging_WithoutTotalItems_ContinuesWhilePagesAreFull()
    {
        var client = new StubClient(p => { var n = PageNo(p); return Page(n, n < 3 ? 500 : 30, null); });
        var all = await new ErpReader(client).GetPfasAsync();

        Assert.Equal(1030, all.Count);
        Assert.Equal(3, client.Paths.Count);
    }

    [Fact]
    public async Task Paging_WithoutTotalItems_ExactMultipleStopsOnEmptyPage()
    {
        var client = new StubClient(p => Page(PageNo(p), PageNo(p) <= 2 ? 500 : 0, null));
        var all = await new ErpReader(client).GetProductsAsync();

        Assert.Equal(1000, all.Count);
        Assert.Equal(3, client.Paths.Count);
    }

    [Fact]
    public async Task Paging_RawArray_StopsAfterFirstPage()
    {
        // پاسخ آرایه‌ی خام (بدون پوسته‌ی صفحه): صفحه‌ی ۲ همان داده را تکرار می‌کرد
        var items = string.Join(",", Enumerable.Range(1, 500).Select(i => "{\"id\":" + i + ",\"title\":\"p" + i + "\",\"unitId\":1}"));
        var client = new StubClient(_ => "{\"succeeded\":true,\"result\":[" + items + "]}");
        var all = await new ErpReader(client).GetProductsAsync();

        Assert.Equal(500, all.Count);
        Assert.Single(client.Paths);
    }
}
