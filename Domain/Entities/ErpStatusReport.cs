namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// یک «گزارش وضعیت ERP» ذخیره‌شده برای یک دوره (ماه شمسی یا بازه‌ی دلخواه): نتیجه‌ی شمارش اسناد و داده‌های پایه به‌صورت JSON.
    /// هر دوره (نوع + از + تا) یک ردیف؛ «محاسبه‌ی مجدد» Payload را جایگزین می‌کند و نتیجه‌ی قبلی در PreviousPayload می‌ماند.
    /// محاسبه‌ی ناموفق Payload قبلی را دست نمی‌زند (فقط Status و Error).
    /// </summary>
    public class ErpStatusReport
    {
        public int Id { get; set; }

        /// <summary>month / range (ErpStatusPeriodTypes)</summary>
        public string PeriodType { get; set; } = ErpStatusPeriodTypes.Month;

        /// <summary>اول دوره (روز تهران)</summary>
        public DateOnly PeriodFrom { get; set; }

        /// <summary>آخر دوره (روز تهران)</summary>
        public DateOnly PeriodTo { get; set; }

        /// <summary>نتیجه‌ی آخرین محاسبه‌ی موفق (JSON)؛ null = هنوز محاسبه‌ی موفقی نیست</summary>
        public string? Payload { get; set; }

        /// <summary>زمان آخرین محاسبه‌ی موفق (UTC)</summary>
        public DateTime? ComputedAt { get; set; }

        public string? ComputedBy { get; set; }

        /// <summary>running / done / failed (ErpStatusReportStatuses) — وضعیت آخرین اجرا</summary>
        public string Status { get; set; } = ErpStatusReportStatuses.Running;

        /// <summary>پیام فارسی خطای آخرین اجرای ناموفق</summary>
        public string? Error { get; set; }

        /// <summary>نتیجه‌ی محاسبه‌ی موفق قبل از آخرین محاسبه (برای مقایسه)</summary>
        public string? PreviousPayload { get; set; }

        public DateTime? PreviousComputedAt { get; set; }

        /// <summary>شروع آخرین اجرا (UTC) و کاربرش</summary>
        public DateTime? StartedAt { get; set; }

        public string? StartedBy { get; set; }
    }

    public static class ErpStatusPeriodTypes
    {
        public const string Month = "month";
        public const string Range = "range";
    }

    public static class ErpStatusReportStatuses
    {
        public const string Running = "running";
        public const string Done = "done";
        public const string Failed = "failed";
    }
}
