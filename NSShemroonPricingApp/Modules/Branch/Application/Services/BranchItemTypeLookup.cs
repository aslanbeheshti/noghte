using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// نوع کالا (ProductType در ERP) برای فیلتر «نوع کالا» در سفارش‌گذاری شعبه. فقط GET.
    /// - منبع: product-feature-applicabilities?ProductType={کد} (همان endpoint و فیلتری که BomExplosionService برای ۲ = «غذای نیمه آماده»
    ///   می‌خواند)، برای کدهای ۱ خام، ۲ واسط/نیمه‌آماده و ۳ نهایی (همان پیش‌فرض‌های PricingSettings.TypeRaw/TypeSemi/TypeFinal).
    /// - اگر ردیف خودش productType داشت همان ملاک است (در برابر ERP که فیلتر را نادیده بگیرد)؛ کالایی که در بیش از یک کد آمد
    ///   (یعنی فیلتر کار نکرده) بی‌نوع می‌ماند تا برچسب غلط نخورد.
    /// - نتیجه‌ی کامل ۳۰ دقیقه و نتیجه‌ی ناقص ۵ دقیقه در IMemoryCache می‌ماند (اگر در DI بود).
    /// </summary>
    public static class BranchItemTypeLookup
    {
        public static readonly int[] KnownTypes = { 1, 2, 3 };
        public const int PageSize = 500;
        public const int MaxPagesPerType = 40;
        public const string CacheKey = "branch-order:pfa-product-types";
        public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);
        /// <summary>نتیجه‌ی ناقص کوتاه‌تر کش می‌شود تا هر باز شدن صفحه ERP را دوباره نکوبد، ولی زود دوباره امتحان شود.</summary>
        public static readonly TimeSpan IncompleteCacheDuration = TimeSpan.FromMinutes(5);

        public sealed class Result
        {
            /// <summary>pfaId → کد نوع</summary>
            public Dictionary<int, int> Types { get; } = new();
            /// <summary>pfaId → عنوان نوع، فقط اگر ERP در ردیف فرستاد</summary>
            public Dictionary<int, string> Titles { get; } = new();
            public bool Complete { get; set; } = true;
        }

        /// <summary>برچسب فارسی پیش‌فرض نوع کالا وقتی ERP عنوان نفرستاده.</summary>
        public static string DefaultTitle(int code) => code switch
        {
            1 => "کالای خام",
            2 => "کالای واسط",
            3 => "محصول نهایی",
            _ => "سایر (کد " + code.ToString(CultureInfo.InvariantCulture) + ")"
        };

        /// <summary>
        /// همه‌ی صفحه‌های product-feature-applicabilities?ProductType={code} (فقط GET؛ succeeded=false = فهرست ناقص، نه خطا).
        /// مشترک بین ReadAsync و کاتالوگ «لات سایز کالاها» (ItemLotSizeService).
        /// </summary>
        public static Task<ErpPagedReader.Result> ReadTypeRowsAsync(IErpClient erp, int code)
            => ErpPagedReader.ReadAllAsync(
                erp,
                "product-feature-applicabilities?ProductType=" + code.ToString(CultureInfo.InvariantCulture),
                ErpPagedReader.KeyOf("id"),
                new ErpPagedReader.Options { PageSize = PageSize, MaxPages = MaxPagesPerType, ThrowOnFailure = false });

        /// <summary>خطای ERP همین‌جا بالا می‌رود؛ فراخواننده تصمیم می‌گیرد (ثبت در لاگ و ادامه بدون نوع).</summary>
        public static async Task<Result> ReadAsync(IErpClient erp, IMemoryCache? cache)
        {
            if (cache != null && cache.TryGetValue(CacheKey, out Result? cached) && cached != null)
                return cached;

            var result = new Result();
            var ambiguous = new HashSet<int>();
            foreach (var code in KnownTypes)
            {
                var read = await ReadTypeRowsAsync(erp, code);
                if (!read.Complete)
                {
                    result.Complete = false;
                    Console.WriteLine("[BranchOrder] هشدار: نوع کالا (ProductType=" + code.ToString(CultureInfo.InvariantCulture) + ") — "
                                      + ErpPagedReader.IncompleteWarning + " (" + read.IncompleteReason + ")");
                }

                foreach (var el in read.Rows)
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    if (!el.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.Number || !idProp.TryGetInt32(out var id)) continue;
                    var rowCode = el.TryGetProperty("productType", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var tv) ? tv : code;
                    if (el.TryGetProperty("productTypeTitle", out var tt) && tt.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tt.GetString()))
                        result.Titles[id] = tt.GetString()!.Trim();
                    if (result.Types.TryGetValue(id, out var prev) && prev != rowCode) ambiguous.Add(id);
                    else result.Types[id] = rowCode;
                }
            }

            foreach (var id in ambiguous)
            {
                result.Types.Remove(id);
                result.Titles.Remove(id);
            }
            if (ambiguous.Count > 0)
                Console.WriteLine("[BranchOrder] هشدار: " + ambiguous.Count.ToString(CultureInfo.InvariantCulture) + " کالا در بیش از یک ProductType آمد؛ نوعشان خالی ماند.");

            if (cache != null)
                cache.Set(CacheKey, result, result.Complete ? CacheDuration : IncompleteCacheDuration);
            return result;
        }
    }
}
