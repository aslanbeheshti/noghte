using System.Text;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Sepidz
{
    /// <summary>
    /// پیشنهاد خودکار نگاشت شعبه‌ی سپیدز → شعبه‌ی اپ (شعبه‌ی ERP):
    /// ۱) نام مستعار شناخته‌شده (تأیید انسان)، ۲) برابری نام هسته‌ی نرمال‌شده، ۳) شمول یکتا.
    /// نرمال‌سازی: ي/ك عربی، نیم‌فاصله و فاصله، کشیده، ارقام فارسی، و حذف «انبار»، «شعبه» و نام برندها (فرش باکس، شیکاگو گریل)؛
    /// پس «شیکاگو گریل جم سنتر» ≈ «انبار شعبه جمسنتر».
    /// </summary>
    public static class SepidzBranchMatcher
    {
        /// <summary>
        /// نام‌های مستعار: کلمه‌ی هسته‌ی نام سپیدز → ErpFacilityId شعبه. نام‌ها با تطبیق پیدا نمی‌شوند.
        /// «شیکاگو گریل قائم» (سپیدز ۲) = «انبار شعبه تجریش» (ERP 11) — تأیید انسان ۲۰۲۶-۱۰-۱۴. در تنظیمات قابل ویرایش است.
        /// </summary>
        public static readonly IReadOnlyList<(string Keyword, int ErpFacilityId)> KnownAliases = new[]
        {
            ("قائم", 11)
        };

        private static readonly string[] Noise = { "انبار", "شعبه", "فرشباکس", "freshbox", "شیکاگوگریل", "chicagogrill" };

        public static string Normalize(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s.Trim())
            {
                var c = ch switch
                {
                    'ي' or 'ى' => 'ی',
                    'ك' => 'ک',
                    'ة' => 'ه',
                    'أ' or 'إ' or 'ٱ' => 'ا',
                    _ => ch
                };
                if (c is >= '۰' and <= '۹') c = (char)('0' + (c - '۰'));
                else if (c is >= '٠' and <= '٩') c = (char)('0' + (c - '٠'));
                if (char.IsWhiteSpace(c) || c is '‌' or '‍' or 'ـ' or '-' or '_' or '.' or '(' or ')' or '«' or '»' or '/') continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>نام هسته: نرمال‌شده بدون «انبار»، «شعبه» و نام برند</summary>
        public static string Core(string? s)
        {
            var n = Normalize(s);
            foreach (var w in Noise) n = n.Replace(w, "", StringComparison.Ordinal);
            return n;
        }

        /// <summary>پیشنهاد: (شناسه‌ی شعبه‌ی اپ، منبع) یا (null، none).</summary>
        public static (int? BranchId, string Source) Suggest(string sepidzTitle, IEnumerable<Branch> branches)
        {
            var list = branches.Where(b => b.IsActive).ToList();
            var core = Core(sepidzTitle);
            foreach (var (keyword, facility) in KnownAliases)
            {
                if (core.Contains(Core(keyword), StringComparison.Ordinal))
                {
                    var b = list.FirstOrDefault(x => x.ErpFacilityId == facility);
                    if (b != null) return (b.Id, SepidzMapSources.Alias);
                }
            }
            if (core.Length == 0) return (null, SepidzMapSources.None);

            var exact = list.Where(b => Core(b.Title) == core).ToList();
            if (exact.Count == 1) return (exact[0].Id, SepidzMapSources.Auto);
            if (exact.Count > 1) return (null, SepidzMapSources.None);

            var partial = list.Where(b =>
            {
                var bc = Core(b.Title);
                return bc.Length >= 3 && core.Length >= 3 && (bc.Contains(core, StringComparison.Ordinal) || core.Contains(bc, StringComparison.Ordinal));
            }).ToList();
            return partial.Count == 1 ? (partial[0].Id, SepidzMapSources.Auto) : (null, SepidzMapSources.None);
        }
    }
}
