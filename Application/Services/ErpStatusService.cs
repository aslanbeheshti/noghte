using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using Microsoft.Extensions.Caching.Memory;

namespace NSShemroonPricingApp.Application.Services
{
    public class ErpStatus
    {
        /// <summary>اتصال ERP در تنظیمات کامل است (آدرس، کاربر، رمز)</summary>
        public bool Configured { get; set; }
        public bool Connected { get; set; }
        public DateTime CheckedAt { get; set; }
        public string Message { get; set; } = string.Empty;
        public string ReferenceFacilityTitle { get; set; } = string.Empty;
    }

    public interface IErpStatusService
    {
        /// <summary>بررسی سبک اتصال ERP با اتصال ذخیره‌شده (احراز هویت + دوره‌های مالی)؛ نتیجه ~۶۰ ثانیه کش می‌شود.</summary>
        Task<ErpStatus> GetAsync(CancellationToken ct = default);

        /// <summary>
        /// گرم کردن کش فاکتورهای خرید در پس‌زمینه؛ اگر در ۳۰ دقیقه‌ی اخیر انجام شده (یا در حال انجام است) کاری نمی‌کند.
        /// true = شروع شد.
        /// </summary>
        bool TryStartPurchaseWarmup();
    }

    /// <summary>
    /// وضعیت اتصال ERP برای چیپ نوار بالا (بعد از ورود و هر چند دقیقه). فقط خواندن از ERP.
    /// نتیجه (موفق یا ناموفق) کوتاه کش می‌شود تا ورودهای پشت سر هم به ERP فشار نیاورند.
    /// </summary>
    public class ErpStatusService : IErpStatusService
    {
        public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
        public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(8);
        public static readonly TimeSpan WarmupEvery = TimeSpan.FromMinutes(30);
        public const string NotConfiguredMessage = "اتصال ERP تنظیم نشده است.";
        public const string ConnectedMessage = "متصل به ERP";
        private const string CacheKey = "erp:status";

        // بین همه‌ی درخواست‌ها مشترک (سرویس scoped است)
        private static readonly object WarmLock = new();
        // بررسی‌های هم‌زمان (چند ورود پشت سر هم) یکی می‌شوند: دومی منتظر اولی می‌ماند و نتیجه‌ی کش را می‌گیرد
        private static readonly SemaphoreSlim CheckLock = new(1, 1);
        private static DateTimeOffset _lastWarm = DateTimeOffset.MinValue;
        private static bool _warming;

        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _factory;
        private readonly IMemoryCache _cache;
        private readonly TimeProvider _clock;
        private readonly Func<Func<IPurchaseInvoiceCacheService, IErpReader, Task>, Task>? _runWarmup;

        /// <param name="runWarmup">اجرای گرم‌کردن در یک scope جدا (Program آن را با IServiceScopeFactory می‌سازد)؛ null = غیرفعال.</param>
        public ErpStatusService(ISettingsService settings, IErpClientFactory factory, IMemoryCache cache, TimeProvider? clock = null,
            Func<Func<IPurchaseInvoiceCacheService, IErpReader, Task>, Task>? runWarmup = null)
        {
            _settings = settings;
            _factory = factory;
            _cache = cache;
            _clock = clock ?? TimeProvider.System;
            _runWarmup = runWarmup;
        }

        public async Task<ErpStatus> GetAsync(CancellationToken ct = default)
        {
            if (_cache.TryGetValue(CacheKey, out ErpStatus? hit) && hit != null) return hit;
            await CheckLock.WaitAsync(ct);
            try
            {
                if (_cache.TryGetValue(CacheKey, out hit) && hit != null) return hit;
                return await CheckAsync(ct);
            }
            finally
            {
                CheckLock.Release();
            }
        }

        private async Task<ErpStatus> CheckAsync(CancellationToken ct)
        {
            var settings = await _settings.GetAsync(ct);
            var status = new ErpStatus { CheckedAt = _clock.GetUtcNow().UtcDateTime, ReferenceFacilityTitle = settings.ReferenceFacilityTitle ?? string.Empty };
            var conn = _settings.GetConnection(settings);
            if (conn == null)
            {
                status.Message = NotConfiguredMessage;
            }
            else
            {
                status.Configured = true;
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(CheckTimeout);
                try
                {
                    var reader = _factory.CreateReader(conn);
                    await reader.GetFinancialPeriodsAsync(cts.Token);
                    status.Connected = true;
                    status.Message = ConnectedMessage;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    status.Message = "ERP در " + (int)CheckTimeout.TotalSeconds + " ثانیه پاسخ نداد.";
                }
                catch (Exception ex) when (ex is ErpException or AggregateException or HttpRequestException)
                {
                    status.Message = PricingRunService.DescribeError(ex);
                }
            }
            _cache.Set(CacheKey, status, CacheFor);
            return status;
        }

        public bool TryStartPurchaseWarmup()
        {
            if (_runWarmup == null) return false;
            lock (WarmLock)
            {
                var now = _clock.GetUtcNow();
                if (_warming || now - _lastWarm < WarmupEvery) return false;
                _warming = true;
                _lastWarm = now;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await _runWarmup(async (cache, reader) => await cache.RefreshAsync(reader, null, CancellationToken.None));
                }
                catch (Exception)
                {
                    // گرم کردن اختیاری است؛ محاسبه‌ی بعدی خودش کش را تازه می‌کند
                }
                finally
                {
                    lock (WarmLock) _warming = false;
                }
            });
            return true;
        }

        /// <summary>فقط برای تست: ریست زمان آخرین گرم‌کردن.</summary>
        internal static void ResetWarmupForTests()
        {
            lock (WarmLock) { _lastWarm = DateTimeOffset.MinValue; _warming = false; }
        }
    }
}
