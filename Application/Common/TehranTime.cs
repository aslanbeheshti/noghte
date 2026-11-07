using System.Globalization;

namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// تاریخ‌های کاری اپ «تاریخ تهران» هستند (نه ساعت سرور). نمایش در UI شمسی است.
    /// </summary>
    public static class TehranTime
    {
        public static readonly TimeZoneInfo Zone = FindZone();

        private static TimeZoneInfo FindZone()
        {
            foreach (var id in new[] { "Asia/Tehran", "Iran Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            // تهران از ۱۴۰۱ ساعت تابستانی ندارد
            return TimeZoneInfo.CreateCustomTimeZone("Tehran", TimeSpan.FromMinutes(210), "Tehran", "Tehran");
        }

        public static DateTime Now() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

        public static DateOnly Today() => DateOnly.FromDateTime(Now());

        /// <summary>
        /// روز تقویمی تهرانِ یک تاریخ-زمان ERP. اگر رشته منطقه‌ی زمانی ندارد (بدون Z/offset)، خودش تاریخ محلی تهران فرض می‌شود
        /// (همان منطق tehranDay در نمونه‌ی اولیه).
        /// </summary>
        public static DateOnly? DayOf(string? erpDateTime)
        {
            if (string.IsNullOrWhiteSpace(erpDateTime)) return null;
            var s = erpDateTime.Trim();

            var hasZone = s.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
                          (s.Length > 10 && System.Text.RegularExpressions.Regex.IsMatch(s, @"[+-]\d{2}:?\d{2}$"));

            if (!hasZone)
            {
                if (s.Length >= 10 && DateOnly.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                    return local;
                return null;
            }

            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(dto, Zone).DateTime);
            return null;
        }

        private static readonly PersianCalendar Persian = new();

        /// <summary>۱۴۰۵/۰۷/۱۱ با ارقام لاتین (برای اکسل).</summary>
        public static string ToJalali(DateOnly date)
        {
            var dt = date.ToDateTime(TimeOnly.MinValue);
            return string.Format(CultureInfo.InvariantCulture, "{0:0000}/{1:00}/{2:00}",
                Persian.GetYear(dt), Persian.GetMonth(dt), Persian.GetDayOfMonth(dt));
        }

        private static readonly string[] JalaliMonths =
            { "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور", "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند" };

        /// <summary>«مهر ۱۴۰۵» با ارقام لاتین.</summary>
        public static string JalaliMonthLabel(DateOnly date)
        {
            var dt = date.ToDateTime(TimeOnly.MinValue);
            return JalaliMonths[Persian.GetMonth(dt) - 1] + " " + Persian.GetYear(dt).ToString(CultureInfo.InvariantCulture);
        }
    }
}
