namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>«فروش واقعی ← دریافت از سپیدز»: شعبه و روز؛ confirmReplace = تأیید جایگزینی ردیف‌های موجود روز.</summary>
    public class SalesActualSepidzRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        public bool ConfirmReplace { get; set; }
        /// <summary>همان existingCount که کاربر در دیالوگ تأیید دید؛ اگر تعداد ردیف‌های روز عوض شده باشد دوباره ۴۰۹ confirm_replace</summary>
        public int? ConfirmedCount { get; set; }
    }

    public class SalesActualSepidzUnmappedDto
    {
        public long ItemNumber { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        /// <summary>unconfirmed / none</summary>
        public string MapState { get; set; } = string.Empty;
    }

    public class SalesActualSepidzResultDto
    {
        /// <summary>true = ردیف‌های روز جایگزین شدند؛ false = هیچ تغییری (خالی یا هیچ کالای نگاشت‌شده)</summary>
        public bool Success { get; set; }
        /// <summary>سپیدز برای این روز فروشی نداشت (هیچ تغییری نکرد)</summary>
        public bool Empty { get; set; }
        public string Message { get; set; } = string.Empty;
        public int FacilityId { get; set; }
        public string Date { get; set; } = string.Empty;
        public int SavedCount { get; set; }
        public decimal TotalQuantity { get; set; }
        public int ExistingCount { get; set; }
        public int ReplacedCount { get; set; }
        /// <summary>PFAهایی که جمع مقدارشان صفر یا منفی شد و ذخیره نشدند</summary>
        public int SkippedZeroQtyCount { get; set; }
        public List<SalesActualSepidzUnmappedDto> Unmapped { get; set; } = new();
        public decimal UnmappedQuantity { get; set; }
        /// <summary>هشدارهای دریافت سپیدز (مثلاً فروش کانال دریافت نشد)</summary>
        public List<string> Warnings { get; set; } = new();
        /// <summary>بعد از جایگزینی موفق: مصرف مواد (BOM) این روز باید دوباره محاسبه شود</summary>
        public bool RecomputeNeeded { get; set; }
        /// <summary>زمان دریافت از سپیدز (UTC)</summary>
        public DateTime? FetchedAt { get; set; }
    }
}
