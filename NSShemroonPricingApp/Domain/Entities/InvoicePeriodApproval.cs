namespace NSShemroonPricingApp.Domain.Entities
{
    /// <summary>
    /// «تأیید نهایی فاکتورها»: فاکتورهای یک شعبه (dbo.Branches) در یک ماه شمسی به‌طور نهایی تأیید شده‌اند.
    /// فقط Admin و Finance (پنل مرکزی) تأیید یا لغو می‌کنند. داشبورد شعبه («فروش در برابر مواد ارسالی از مرکز»)
    /// فقط عدد ماه‌های تأییدشده را نشان می‌دهد (عددها زنده‌اند). لغو تأیید = حذف همین ردیف (سابقه در InvoicePeriodApprovalLogs).
    /// جمع‌های لحظه‌ی تأیید ذخیره می‌شوند تا جدول تأیید بعداً «تغییر بعد از تأیید» را نشان دهد.
    /// </summary>
    public class InvoicePeriodApproval
    {
        public int Id { get; set; }

        /// <summary>dbo.Branches.Id</summary>
        public int BranchId { get; set; }

        /// <summary>سال شمسی (مثلاً ۱۴۰۵)</summary>
        public int JalaliYear { get; set; }

        /// <summary>ماه شمسی ۱ تا ۱۲</summary>
        public int JalaliMonth { get; set; }

        public string ApprovedBy { get; set; } = string.Empty;

        /// <summary>UTC</summary>
        public DateTime ApprovedAt { get; set; } = DateTime.UtcNow;

        /// <summary>فروش خالص سپیدز ماه (شامل اعتباری) در لحظه‌ی تأیید، ریال</summary>
        public decimal ApprovedNetSales { get; set; }

        /// <summary>جمع فاکتورهای فعال «کالا» ماه در لحظه‌ی تأیید، ریال</summary>
        public decimal ApprovedShippedGoods { get; set; }

        /// <summary>جمع فاکتورهای فعال «غذای پرسنلی» ماه در لحظه‌ی تأیید، ریال</summary>
        public decimal ApprovedShippedStaffMeal { get; set; }
    }

    public static class InvoicePeriodApprovalActions
    {
        public const string Approve = "approve";
        public const string Withdraw = "withdraw";
    }

    /// <summary>سابقه‌ی «تأیید نهایی فاکتورها»: هر تأیید و هر لغو یک ردیف (هرگز حذف نمی‌شود).</summary>
    public class InvoicePeriodApprovalLog
    {
        public int Id { get; set; }
        public int BranchId { get; set; }
        public int JalaliYear { get; set; }
        public int JalaliMonth { get; set; }

        /// <summary>approve یا withdraw</summary>
        public string Action { get; set; } = InvoicePeriodApprovalActions.Approve;

        public string By { get; set; } = string.Empty;

        /// <summary>UTC</summary>
        public DateTime At { get; set; } = DateTime.UtcNow;

        /// <summary>جمع‌های زنده‌ی همان لحظه (ریال)</summary>
        public decimal NetSales { get; set; }
        public decimal ShippedGoods { get; set; }
        public decimal ShippedStaffMeal { get; set; }
    }
}
