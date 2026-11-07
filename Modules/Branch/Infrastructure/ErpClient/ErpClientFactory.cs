using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.Extensions.Options;

namespace NSSemroonBranchApp.Infrastructure.ErpClient
{
    /// <summary>
    /// پیاده‌سازی IErpClientFactory. برای هر شعبه یک HttpClient و ErpClient جدا می‌سازد
    /// (با استفاده از IHttpClientFactory برای مدیریت درست connection pooling).
    /// </summary>
    public class ErpClientFactory : IErpClientFactory
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IOptions<ErpSettings> _settings;

        public ErpClientFactory(IHttpClientFactory httpClientFactory, IOptions<ErpSettings> settings)
        {
            _httpClientFactory = httpClientFactory;
            _settings = settings;
        }

        public IErpClient CreateForBranch(string username, string password)
        {
            var httpClient = _httpClientFactory.CreateClient(BranchModule.ErpHttpClient);
            return new ErpClient(httpClient, _settings, username, password);
        }
    }
}