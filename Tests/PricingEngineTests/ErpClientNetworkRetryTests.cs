using System.Net;
using System.Net.Http;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Infrastructure.ErpClient;

namespace PricingEngineTests;

/// <summary>قطعی لحظه‌ای شبکه: هر درخواست GET و ورود (/auth) یک بار دیگر بعد از مکث کوتاه تلاش می‌شود؛ خطای پاسخ ERP تکرار نمی‌شود.</summary>
[Collection("ErpClientNetworkRetry")]
public class ErpClientNetworkRetryTests
{
    private sealed class FlakyHandler : HttpMessageHandler
    {
        public int AuthFailures, GetFailures, AuthCalls, GetCalls;
        public HttpStatusCode GetStatus = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/auth"))
            {
                AuthCalls++;
                if (AuthFailures-- > 0) throw new HttpRequestException("blip");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"succeeded\":true,\"result\":{\"token\":\"t\"}}") });
            }
            GetCalls++;
            if (GetFailures-- > 0) throw new HttpRequestException("blip");
            return Task.FromResult(new HttpResponseMessage(GetStatus) { Content = new StringContent("{\"succeeded\":true,\"result\":[]}") });
        }
    }

    private static ErpClient Client(FlakyHandler h) =>
        new(new HttpClient(h), new ErpSettings(), new ErpConnection { BaseUrl = "https://erp.test", Username = "u", Password = "p" });

    public ErpClientNetworkRetryTests() => ErpClient.NetworkRetryDelay = TimeSpan.Zero;

    [Fact]
    public async Task Get_OneNetworkBlip_RetriedAndSucceeds()
    {
        var h = new FlakyHandler { GetFailures = 1 };
        var json = await Client(h).GetAsync("receipts");
        Assert.Contains("succeeded", json);
        Assert.Equal(2, h.GetCalls);
    }

    [Fact]
    public async Task Auth_OneNetworkBlip_RetriedAndSucceeds()
    {
        var h = new FlakyHandler { AuthFailures = 1 };
        await Client(h).GetAsync("receipts");
        Assert.Equal(2, h.AuthCalls);
        Assert.Equal(1, h.GetCalls);
    }

    [Fact]
    public async Task TwoBlips_FailWithPersianNetworkError()
    {
        var h = new FlakyHandler { GetFailures = 2 };
        var ex = await Assert.ThrowsAsync<NSShemroonPricingApp.Application.Common.ErpException>(() => Client(h).GetAsync("receipts"));
        Assert.Equal(0, ex.StatusCode);
        Assert.Contains("ارتباط با ERP برقرار نشد", ex.Message);
        Assert.Equal(2, h.GetCalls);
    }

    [Fact]
    public async Task ErpErrorResponse_IsNotRetried()
    {
        var h = new FlakyHandler { GetStatus = HttpStatusCode.InternalServerError };
        await Assert.ThrowsAsync<NSShemroonPricingApp.Application.Common.ErpException>(() => Client(h).GetAsync("receipts"));
        Assert.Equal(1, h.GetCalls);
    }
}
