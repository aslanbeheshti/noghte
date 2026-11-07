namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// اتصال کالای سپیدز (کد Number) → کالای ERP (PFA) برای «فودکاست ٪». اپ با کد یا نام نرمال‌شده پیشنهاد می‌دهد
    /// (PfaId با Confirmed=false)؛ فقط Admin تأیید یا ویرایش می‌کند و فقط اتصال تأییدشده در محاسبه می‌آید.
    /// «نادیده» = این کالا در فودکاست نمی‌آید (مثلاً کاتلری).
    /// </summary>
    public class SepidzItemMap
    {
        /// <summary>کد کالای سپیدز (کلید)</summary>
        public long ItemNumber { get; set; }

        public string ItemTitle { get; set; } = string.Empty;

        public string GoodsCode { get; set; } = string.Empty;

        /// <summary>PFA ERP؛ با Confirmed=false فقط پیشنهاد است</summary>
        public int? PfaId { get; set; }

        /// <summary>کد و نام PFA در لحظه‌ی پیشنهاد/تأیید (فقط برای نمایش)</summary>
        public string PfaCode { get; set; } = string.Empty;
        public string PfaTitle { get; set; } = string.Empty;

        /// <summary>اتصال تأییدشده (Admin)</summary>
        public bool Confirmed { get; set; }

        public bool Ignored { get; set; }

        /// <summary>code / name / manual / none</summary>
        public string Source { get; set; } = SepidzItemMapSources.None;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public string UpdatedBy { get; set; } = string.Empty;
    }

    public static class SepidzItemMapSources
    {
        /// <summary>کد کالای انبار سپیدز (یا کد سپیدز) = کد کالای ERP</summary>
        public const string Code = "code";
        /// <summary>نام نرمال‌شده‌ی یکتا</summary>
        public const string Name = "name";
        /// <summary>ویرایش Admin</summary>
        public const string Manual = "manual";
        public const string None = "none";

        public static string Label(string? s) => s switch
        {
            Code => "هم‌کد",
            Name => "هم‌نام",
            Manual => "دستی",
            _ => "بدون پیشنهاد"
        };
    }
}
