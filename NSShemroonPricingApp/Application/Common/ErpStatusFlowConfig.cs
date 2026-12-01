using System.Globalization;

namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// «فلوهای گزارش وضعیت ERP» (تنظیم ErpStatusFlows، فاز ۳): هر فلو = خطوط تولید + انبار هدف؛ خطوط آزمایشی، کانال‌های فروش
    /// و انبارهایی که «سایر» شمرده می‌شوند (نه تولید). null در تنظیمات = پیش‌فرض‌ها.
    /// </summary>
    public sealed class ErpStatusFlowConfig
    {
        public List<ErpStatusFlowDef> Flows { get; set; } = new();
        /// <summary>خطوط آزمایشی: در ماتریس برنامه‌ها می‌آیند ولی در شاخص‌های فلو (بخش ۵ و قاعده‌ی ۶) شمرده نمی‌شوند</summary>
        public List<int> TestLines { get; set; } = new();
        /// <summary>نام کانال‌های فروش (بدون فراخوانی ERP)؛ خالی = «تنظیم نشده»</summary>
        public List<string> Channels { get; set; } = new();
        /// <summary>انبارهایی که حتی در شعبه‌ی مرکزی «سایر» شمرده می‌شوند (مثل ضایعات ۱۰۴۳)، نه انبار تولید</summary>
        public List<int> ExcludedFacilities { get; set; } = new();

        public const string Shemroon = "shemroon";
        public const string Org = "org";
        public const string Irani = "irani";
        public const string Central = "central";
        /// <summary>کلیدهای ثابت فلوها (ترتیب نمایش)</summary>
        public static readonly string[] Keys = { Shemroon, Org, Irani, Central };

        public const int MaxTitle = 100;
        public const int MaxLines = 50;
        public const int MaxChannels = 20;
        public const int MaxChannelLength = 50;
        public const int MaxExcluded = 50;

        public static ErpStatusFlowConfig Defaults() => new()
        {
            Flows = new()
            {
                new() { Key = Shemroon, Title = "شمرون بورانی", Lines = new() { 3, 4 }, FacilityId = 42 },
                new() { Key = Org, Title = "سازمانی", Lines = new() { 9 }, FacilityId = 41 },
                new() { Key = Irani, Title = "ایرانی", Lines = new() { 1, 2 }, FacilityId = 45 },
                new() { Key = Central, Title = "مرکزی و تکمیلی", Lines = new() { 6, 7, 8, 11, 12 }, FacilityId = 1044 }
            },
            TestLines = new() { 2, 8 },
            Channels = new(),
            ExcludedFacilities = new() { 1043 }
        };

        public ErpStatusFlowDef? Flow(string key) => Flows.FirstOrDefault(f => f.Key == key);

        /// <summary>
        /// اعتبارسنجی و یکسان‌سازی (trim، یکتا، مرتب). knownFacilities = انبارهای آخرین گزارش (null = نامعلوم: هر شناسه‌ی مثبت پذیرفته)؛
        /// unchanged = انبار ذخیره‌شده‌ی هر فلو (کلید → انبار): فلویی که انبارش عوض نشده با انبارهای آخرین گزارش سنجیده نمی‌شود.
        /// خطا = پیام فارسی؛ null = معتبر.
        /// </summary>
        public static string? Validate(ErpStatusFlowConfig? c, IReadOnlySet<int>? knownFacilities = null, IReadOnlyDictionary<string, int>? unchanged = null)
        {
            if (c == null || c.Flows == null) return "تعریف فلوهای گزارش وضعیت ERP خالی است.";
            if (c.Flows.Count != Keys.Length || Keys.Any(k => c.Flows.Count(f => f?.Key == k) != 1))
                return "تعریف فلوها باید دقیقاً چهار فلوی شمرون بورانی، سازمانی، ایرانی و مرکزی را داشته باشد.";
            var seen = new Dictionary<int, string>();
            foreach (var f in c.Flows)
            {
                f.Title = (f.Title ?? "").Trim();
                if (f.Title.Length == 0) return "عنوان هر فلو لازم است.";
                if (f.Title.Length > MaxTitle) return "عنوان فلو حداکثر " + MaxTitle.ToString(CultureInfo.InvariantCulture) + " نویسه است.";
                f.Lines = (f.Lines ?? new()).Distinct().OrderBy(x => x).ToList();
                if (f.Lines.Count == 0) return "فلوی «" + f.Title + "» هیچ خط تولیدی ندارد.";
                if (f.Lines.Count > MaxLines || f.Lines.Any(l => l <= 0)) return "کد خط تولید فلوی «" + f.Title + "» معتبر نیست.";
                foreach (var l in f.Lines)
                {
                    if (seen.TryGetValue(l, out var other)) return "خط تولید " + l.ToString(CultureInfo.InvariantCulture) + " هم در «" + other + "» و هم در «" + f.Title + "» آمده است.";
                    seen[l] = f.Title;
                }
                if (f.FacilityId <= 0) return "انبار فلوی «" + f.Title + "» انتخاب نشده است.";
                if (knownFacilities is { Count: > 0 } && !knownFacilities.Contains(f.FacilityId) &&
                    !(unchanged != null && unchanged.TryGetValue(f.Key, out var was) && was == f.FacilityId))
                    return "انبار " + f.FacilityId.ToString(CultureInfo.InvariantCulture) + " (فلوی «" + f.Title + "») در انبارهای ERP آخرین گزارش نیست.";
            }
            c.TestLines = (c.TestLines ?? new()).Distinct().OrderBy(x => x).ToList();
            if (c.TestLines.Count > MaxLines || c.TestLines.Any(l => l <= 0)) return "کد خط تولید آزمایشی معتبر نیست.";
            c.ExcludedFacilities = (c.ExcludedFacilities ?? new()).Distinct().OrderBy(x => x).ToList();
            if (c.ExcludedFacilities.Count > MaxExcluded || c.ExcludedFacilities.Any(l => l <= 0)) return "شناسه‌ی انبارهای «سایر» معتبر نیست.";
            var overlap = c.ExcludedFacilities.FirstOrDefault(x => c.Flows.Any(f => f.FacilityId == x));
            if (overlap > 0) return "انبار " + overlap.ToString(CultureInfo.InvariantCulture) + " هم انبار یک فلو است و هم در انبارهای «سایر»؛ یکی را بردارید.";
            c.Channels = (c.Channels ?? new()).Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (c.Channels.Count > MaxChannels) return "حداکثر " + MaxChannels.ToString(CultureInfo.InvariantCulture) + " کانال فروش مجاز است.";
            if (c.Channels.Any(x => x.Length > MaxChannelLength)) return "نام کانال فروش حداکثر " + MaxChannelLength.ToString(CultureInfo.InvariantCulture) + " نویسه است.";
            c.Flows = Keys.Select(k => c.Flows.First(f => f.Key == k)).ToList();
            return null;
        }
    }

    public sealed class ErpStatusFlowDef
    {
        /// <summary>shemroon / org / irani / central (ثابت)</summary>
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>کد خطوط تولید (productionLineCode برنامه)</summary>
        public List<int> Lines { get; set; } = new();
        /// <summary>انبار هدف فلو (مصرف، رسید محصول و حواله‌ی فروش)</summary>
        public int FacilityId { get; set; }
    }
}
