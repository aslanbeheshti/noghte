using System.Text.Json.Serialization;

namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>بدنه‌ی مشترک مرحله‌های «انحراف مصرف روزانه» (FacilityScope روی FacilityId).</summary>
    public class ConsumptionVarianceDayRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
    }

    /// <summary>«ثبت حواله‌ی فروش»: هش ردیف‌هایی که کاربر در پیش‌نمایش دید (نمای کهنه = ۴۰۹ stale_view).</summary>
    public class PostSalesIssuanceRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        public string? LinesHash { get; set; }
        /// <summary>ثبت برای «امروز» فقط با تأیید صریح (فروش امروز شاید کامل نباشد و روز بعد از ثبت قفل می‌شود)</summary>
        public bool ConfirmToday { get; set; }
    }

    /// <summary>«بررسی در ERP»: آزادسازی فقط با تأیید صریح؛ ادمین کل می‌تواند یک شماره‌ی سند مشخص را بپذیرد.</summary>
    public class CheckSalesIssuanceRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        /// <summary>فقط ادمین کل: پذیرفتن این شماره‌ی سند (مثلاً وقتی چند حواله‌ی فروش پیدا شد)</summary>
        public string? AdoptReferenceNo { get; set; }
        /// <summary>آزادسازی روز (حواله‌ای پیدا نشد؛ یا ادمین کل وقتی چند حواله پیدا شد) فقط با true</summary>
        public bool ConfirmRelease { get; set; }
    }

    /// <summary>یک ردیف حواله‌ی فروش (لایه‌ی ۱ BOM فروش، به واحد انبار کالا).</summary>
    public class SalesIssuanceLineDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal Qty { get; set; }

        /// <summary>
        /// فقط پیش‌نمایش (افزوده‌ی ۲۰۲۶-۱۱-۲۳): موجودی فعلی انبار شعبه در ERP به واحد همین ردیف (بدون ردیف موجودی = ۰).
        /// null = خوانده نشد. در هش و در JSON ذخیره‌شده‌ی حواله نمی‌آید (null نوشته نمی‌شود و ثبت آن را پر نمی‌کند).
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? ErpStockQty { get; set; }

        /// <summary>فقط پیش‌نمایش: ErpStockQty − Qty (منفی = کسری). null = موجودی خوانده نشد.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? StockDiff { get; set; }
    }

    /// <summary>کالای فروخته‌شده‌ای که در حواله نمی‌آید (بدون اتصال تأییدشده، بدون BOM، …).</summary>
    public class SalesExplosionSkippedDto
    {
        public long ItemNumber { get; set; }
        public string ItemTitle { get; set; } = string.Empty;
        public string SaleMethodTitle { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public string Reason { get; set; } = string.Empty;
    }

    public class SalesExplosionDto
    {
        public int FacilityId { get; set; }
        public string Date { get; set; } = string.Empty;
        public List<SalesIssuanceLineDto> Lines { get; set; } = new();
        public List<SalesExplosionSkippedDto> Skipped { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        /// <summary>هش ردیف‌ها؛ برای «ثبت حواله‌ی فروش» برگردانده می‌شود</summary>
        public string LinesHash { get; set; } = string.Empty;
        /// <summary>true = حواله ثبت شده و ردیف‌ها همان ثبت‌شده‌ها هستند (قفل)</summary>
        public bool Locked { get; set; }
        /// <summary>دکمه‌ی ثبت فعال باشد</summary>
        public bool CanPost { get; set; }
        /// <summary>دلیل غیرفعال بودن ثبت (فارسی)</summary>
        public string? BlockReason { get; set; }

        // افزوده‌ی ۲۰۲۶-۱۱-۲۳: موجودی لحظه‌ای ERP کنار ردیف‌ها (فقط نمایش؛ ثبت و هش را تغییر نمی‌دهد)
        /// <summary>زمان خواندن موجودی ERP (UTC)؛ null = خوانده نشد یا ردیفی نبود</summary>
        public DateTime? StockReadAt { get; set; }
        /// <summary>true = ستون‌های موجودی/اختلاف پر هستند</summary>
        public bool StockAvailable { get; set; }
        /// <summary>عنوان ستون موجودی: «موجودی ERP» یا برای روز قفل «موجودی فعلی»</summary>
        public string StockLabel { get; set; } = string.Empty;
        /// <summary>هشدار خواندن نشدن موجودی (همان متن در Warnings)</summary>
        public string? StockWarning { get; set; }
        /// <summary>تعداد ردیف‌های کسری (اختلاف منفی)</summary>
        public int ShortageCount { get; set; }
    }

    public class ConsumptionVarianceLineDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal OpeningQty { get; set; }
        public decimal ReceiptsQty { get; set; }
        public decimal IssuancesQty { get; set; }
        /// <summary>تفکیک حواله‌های خروج: عنوان دلیل → مقدار</summary>
        public Dictionary<string, decimal> IssuancesByPurpose { get; set; } = new();
        public decimal SalesQty { get; set; }
        /// <summary>null = رسید/حواله با واحد بدون تبدیل (عدد غلط نشان داده نمی‌شود)</summary>
        public decimal? ComputedClosingQty { get; set; }
        public bool HasUnconvertedUnits { get; set; }
        public decimal? CountedQty { get; set; }
        public decimal? VarianceQty { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? VarianceAmount { get; set; }
    }

    public class ConsumptionVarianceFacilityOption
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>وضعیت کامل یک روزِ یک شعبه برای صفحه‌ی «انحراف مصرف روزانه».</summary>
    public class ConsumptionVarianceStateDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public string Date { get; set; } = string.Empty;
        /// <summary>امروزِ تهران از سرور (پیش‌فرض و سقف تاریخ صفحه)</summary>
        public string Today { get; set; } = string.Empty;
        /// <summary>ادمین کل هنوز شعبه انتخاب نکرده</summary>
        public bool NeedsFacility { get; set; }
        public bool IsAdmin { get; set; }
        public List<ConsumptionVarianceFacilityOption> Facilities { get; set; } = new();

        /// <summary>none / open / closed</summary>
        public string DayStatus { get; set; } = "none";

        // مرحله ۱
        public bool HasSepidzBranch { get; set; }
        public bool HasItemSales { get; set; }
        public bool HasChannelSales { get; set; }
        public decimal SalesQuantity { get; set; }
        public int SoldItemCount { get; set; }
        public DateTime? SalesFetchedAt { get; set; }
        public string? SalesFetchedBy { get; set; }

        // مرحله ۳
        /// <summary>none / pending / unknown / posted / issued</summary>
        public string SalesIssuanceStatus { get; set; } = "none";
        public string SalesIssuanceLabel { get; set; } = string.Empty;
        public string? SalesIssuanceReferenceNo { get; set; }
        public DateTime? SalesIssuanceAt { get; set; }
        public int SalesLineCount { get; set; }

        // مرحله ۴
        public bool CountConfirmed { get; set; }
        public int CountedItemCount { get; set; }
        public string CountUrl { get; set; } = string.Empty;

        // مرحله ۵ و ۶
        public DateTime? ComputedAt { get; set; }
        public string? ComputedBy { get; set; }
        public bool CountedExists { get; set; }
        public DateTime? ClosedAt { get; set; }
        public string? ClosedBy { get; set; }
        public DateTime? ReopenedAt { get; set; }
        public string? ReopenedBy { get; set; }
        public List<string> Warnings { get; set; } = new();
        /// <summary>کالاهای فروخته‌شده‌ای که در حواله‌ی ثبت‌شده نیامدند</summary>
        public List<SalesExplosionSkippedDto> Skipped { get; set; } = new();
        public List<ConsumptionVarianceLineDto> Lines { get; set; } = new();
        public decimal? TotalVarianceAmount { get; set; }
    }

    public class ConsumptionVarianceActionResultDto
    {
        public string Message { get; set; } = string.Empty;
        public List<string> Warnings { get; set; } = new();
        public ConsumptionVarianceStateDto? State { get; set; }
    }
}
