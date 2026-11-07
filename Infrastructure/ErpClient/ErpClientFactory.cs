using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using Microsoft.Extensions.Options;

namespace NSShemroonPricingApp.Infrastructure.ErpClient
{
    /// <summary>
    /// برای هر اتصال یک HttpClient (از IHttpClientFactory) و ErpClient جدا می‌سازد.
    /// </summary>
    public class ErpClientFactory : IErpClientFactory
    {
        public const string DirectClient = "ErpClient";
        public const string SystemProxyClient = "ErpClientSystemProxy";

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ErpSettings _settings;

        public ErpClientFactory(IHttpClientFactory httpClientFactory, IOptions<ErpSettings> settings)
        {
            _httpClientFactory = httpClientFactory;
            _settings = settings.Value;
        }

        public IErpClient Create(ErpConnection connection)
        {
            var httpClient = _httpClientFactory.CreateClient(connection.UseSystemProxy ? SystemProxyClient : DirectClient);
            return new ErpClient(httpClient, _settings, connection);
        }

        public IErpReader CreateReader(ErpConnection connection)
        {
            return new ErpReader(Create(connection));
        }
    }
}
