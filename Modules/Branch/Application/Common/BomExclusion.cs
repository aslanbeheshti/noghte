using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;

namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// «کالاهای حذف‌شده از BOM» (تنظیم قیمت‌گذاری BomExcludedCodes، ۲۰۲۶-۱۱-۲۳) در ماژول شعبه: یک ردیف BOM وقتی کنار گذاشته می‌شود که
    /// کد کالا یا کد PFA آن (یکسان‌شده مثل <see cref="ZeroCostCodeList"/>) در فهرست باشد. فقط از تنظیمات خوانده می‌شود؛ هیچ تماس ERP/سپیدز.
    /// </summary>
    public static class BomExclusion
    {
        /// <summary>مجموعه‌ی کدهای این اجرا؛ بدون سرویس تنظیمات (تست‌ها) = پیش‌فرض تنظیم (۱۰۱۲۰۰۱). فهرست خالی = null (خاموش).</summary>
        public static async Task<HashSet<string>?> LoadAsync(ISettingsService? settings)
        {
            var raw = settings == null ? PricingSettings.DefaultBomExcludedCodes : (await settings.GetAsync()).BomExcludedCodes;
            return ZeroCostCodeList.ToSet(raw);
        }

        /// <summary>هر یک از کدها (کالا یا PFA) در فهرست است؟</summary>
        public static bool Matches(IReadOnlySet<string>? set, params string?[] codes)
        {
            if (set == null || set.Count == 0) return false;
            foreach (var code in codes)
                if (ZeroCostCodeList.Contains(set, code)) return true;
            return false;
        }

        /// <summary>
        /// قاعده‌ی واحد (همان موتور قیمت‌گذاری): ردیف BOM حذف می‌شود اگر کد کالایش در فهرست باشد — شناسه‌ی کالا به‌صورت متن (در ERP شمرون
        /// شناسه‌ی کالا = کدش)، کد کالای کاتالوگ، یا پیشوند کد عنوان ردیف پیش از « - » (مثلاً «1012001 - آب شرب») — یا اگر همه‌ی کدهای
        /// واریانت‌های ردیف (productFeatureApplicabilities؛ فهرست ناتهی) در فهرست باشند.
        /// </summary>
        public static bool LineExcluded(IReadOnlySet<string>? set, int productId, string? productCode, string? productTitle, IReadOnlyCollection<string?>? pfaCodes)
        {
            if (set == null || set.Count == 0) return false;
            if (Matches(set, productId.ToString(System.Globalization.CultureInfo.InvariantCulture), productCode, TitleCode(productTitle))) return true;
            return pfaCodes is { Count: > 0 } && pfaCodes.All(c => Matches(set, c));
        }

        /// <summary>کد پیشوند عنوان ردیف ERP («1012001 - آب شرب» → «1012001»)؛ بدون « - » = "".</summary>
        public static string TitleCode(string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return string.Empty;
            var i = title.IndexOf(" - ", StringComparison.Ordinal);
            return i > 0 ? title[..i].Trim() : string.Empty;
        }

        /// <summary>کد از JSON ERP (رشته یا عدد)؛ نبود یا شکل دیگر = "".</summary>
        public static string CodeOf(JsonElement el, string prop)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p)) return string.Empty;
            return p.ValueKind switch
            {
                JsonValueKind.String => p.GetString() ?? string.Empty,
                JsonValueKind.Number => p.GetRawText(),
                _ => string.Empty
            };
        }
    }
}
