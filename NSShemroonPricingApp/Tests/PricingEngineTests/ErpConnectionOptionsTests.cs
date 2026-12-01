using NSShemroonPricingApp.Application.Common;

namespace PricingEngineTests;

/// <summary>آدرس پایه‌ی ERP: آدرس صفحه‌ی Swagger به ریشه برمی‌گردد؛ پراکسی ویندوز پیش‌فرض خاموش.</summary>
public class ErpConnectionOptionsTests
{
    [Theory]
    [InlineData("https://nsshemroon-api.snappkitchen.ir/index.html", "https://nsshemroon-api.snappkitchen.ir")]
    [InlineData(" https://nsshemroon-api.snappkitchen.ir/ ", "https://nsshemroon-api.snappkitchen.ir")]
    [InlineData("https://x.ir/swagger/index.html", "https://x.ir")]
    [InlineData("https://x.ir/swagger", "https://x.ir")]
    [InlineData("https://x.ir/api", "https://x.ir/api")]
    [InlineData(null, "")]
    public void Normalize_StripsSwaggerPageAndTrailingSlash(string? input, string expected)
        => Assert.Equal(expected, ErpUrl.Normalize(input));

    [Fact]
    public void SystemProxy_IsOffByDefault()
    {
        Assert.False(new PricingSettings().ErpUseSystemProxy);
        Assert.False(new ErpConnection().UseSystemProxy);
    }
}
