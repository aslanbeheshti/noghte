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
        /// <summary>
        /// حواله‌ی مرحله‌ای (۲۰۲۶-۱۱-۲۳): شماره‌ی مرحله‌ای که کاربر در پیش‌نمایش دید. null = رفتار قدیمی (مرحله‌ی بعدی، یا تأیید مرحله‌ی Posted).
        /// مرحله‌ی تازه با شماره‌ای غیر از «مرحله‌ی بعد» = ۴۰۹ stale_view؛ با مرحله‌ی دیگری در جریان = ۴۰۹ stage_in_flight.
        /// </summary>
        public int? StageNo { get; set; }
        /// <summary>
        /// هش «مصرف طبق فروش» که کاربر در پیش‌نمایش دید (RequiredHash). وقتی مصرف هنوز یخ نزده (مرحله‌ی ۱) و فرستاده شود، باید با شکستن تازه برابر باشد؛
        /// وگرنه ۴۰۹ stale_view (تغییر فروش کالایی که در این مرحله موجودی ندارد هم دیده می‌شود). UI همیشه می‌فرستد.
        /// </summary>
        public string? RequiredHash { get; set; }
    }

    /// <summary>
    /// «تثبیت مصرف بدون حواله» (۲۰۲۶-۱۱-۲۳): وقتی در مرحله‌ی ۱ هیچ کالایی موجودی ندارد، مصرف طبق فروش بدون هیچ نوشتن ERP یخ می‌زند.
    /// RequiredHash الزامی (همان پیش‌نمایش)؛ برای «امروز» تأیید صریح.
    /// </summary>
    public class FreezeRequiredSalesRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        public string? RequiredHash { get; set; }
        public bool ConfirmToday { get; set; }
    }

    /// <summary>«بستن بدون حواله» یک کالای «ناقص» (فقط ادمین کل؛ دلیل الزامی).</summary>
    public class CloseSalesItemRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        public int ItemId { get; set; }
        public string? Reason { get; set; }
    }

    /// <summary>برگرداندن «بستن بدون حواله» (فقط ادمین کل، روز باز).</summary>
    public class UndoCloseSalesItemRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        public int ItemId { get; set; }
    }

    /// <summary>یک مرحله‌ی حواله‌ی فروش روز (برای فهرست مرحله‌ها).</summary>
    public class SalesIssuanceStageDto
    {
        public int StageNo { get; set; }
        /// <summary>pending / unknown / posted / issued</summary>
        public string Status { get; set; } = "none";
        public string StatusLabel { get; set; } = string.Empty;
        public string? ReferenceNo { get; set; }
        public int LineCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? AcceptedAt { get; set; }
    }

    /// <summary>یک «بستن بدون حواله»ی فعال.</summary>
    public class SalesItemClosureDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public string UnitTitle { get; set; } = string.Empty;
        public decimal ClosedQty { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? ClosedBy { get; set; }
        public DateTime ClosedAt { get; set; }
    }

    /// <summary>
    /// یک کالای «مصرف طبق فروش» در پیش‌نمایش مرحله: مصرف، صادرشده (مرحله‌های Posted/Issued)، بسته بدون حواله، باقی‌مانده،
    /// موجودی زنده‌ی ERP و «این مرحله» = min(باقی‌مانده، max(موجودی، ۰)). Status: short («ناقص») / complete («کامل») / closed («بسته بدون حواله»).
    /// </summary>
    public class SalesStageItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal RequiredQty { get; set; }
        public decimal IssuedQty { get; set; }
        public decimal ClosedQty { get; set; }
        public decimal RemainingQty { get; set; }
        /// <summary>null = موجودی خوانده نشد یا واحدش تبدیل نشد</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? ErpStockQty { get; set; }
        public decimal ProposedQty { get; set; }
        /// <summary>باقی‌مانده بعد از این مرحله (مقدار «ناقص»)</summary>
        public decimal MissingQty { get; set; }
        public string Status { get; set; } = "complete";
        public string StatusLabel { get; set; } = string.Empty;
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

        // افزوده‌ی ۲۰۲۶-۱۱-۲۳ (حواله‌ی مرحله‌ای). Lines = «مصرف طبق فروش» (کل روز)؛ LinesHash = هش StageLines.
        /// <summary>شماره‌ی مرحله‌ای که این پیش‌نمایش برای آن است (مرحله‌ی در جریان، یا مرحله‌ی بعد)</summary>
        public int StageNo { get; set; }
        /// <summary>true = مرحله‌ی StageNo هم‌اکنون در جریان است (Posted = فقط تأیید؛ Pending/Unknown = بررسی)</summary>
        public bool StageInFlight { get; set; }
        /// <summary>ردیف‌های همین مرحله (فقط «این مرحله» &gt; ۰)؛ همان که ثبت می‌شود</summary>
        public List<SalesIssuanceLineDto> StageLines { get; set; } = new();
        /// <summary>هر کالا با مصرف/صادرشده/بسته/باقی‌مانده/موجودی/این مرحله/وضعیت</summary>
        public List<SalesStageItemDto> Items { get; set; } = new();
        /// <summary>تعداد کالاهای «ناقص» بعد از این مرحله (کالاهای مرحله‌ی Pending/Unknown = «در جریان»، شمرده نمی‌شوند)</summary>
        public int ShortItemCount { get; set; }
        /// <summary>هش «مصرف طبق فروش» (Lines)؛ با ثبت مرحله‌ی ۱ و «تثبیت مصرف بدون حواله» برگردانده می‌شود</summary>
        public string RequiredHash { get; set; } = string.Empty;
        /// <summary>دکمه‌ی «تثبیت مصرف بدون حواله» فعال باشد (مصرف یخ نزده، روز باز، هیچ کالایی موجودی ندارد)</summary>
        public bool CanFreeze { get; set; }
        public List<SalesIssuanceStageDto> Stages { get; set; } = new();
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
        /// <summary>موجودی زنده‌ی ERP لحظه‌ی محاسبه (مبنای انحراف از ۲۰۲۶-۱۱-۲۳)؛ null = snapshot قدیمی</summary>
        public decimal? ErpClosingQty { get; set; }
        public decimal? VarianceQty { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? VarianceAmount { get; set; }
        // افزوده‌ی ۲۰۲۶-۱۱-۲۳: SalesQty = «مصرف طبق فروش» (مبنای فرمول)
        public decimal? RequiredSalesQty { get; set; }
        public decimal? IssuedSalesQty { get; set; }
        public decimal? NotIssuedQty { get; set; }
        /// <summary>null / «ناقص» / «بسته بدون حواله» (بر اساس «بستن بدون حواله»های فعال همین حالا)</summary>
        public string? NotIssuedTag { get; set; }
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

        // حواله‌ی مرحله‌ای (۲۰۲۶-۱۱-۲۳)
        public List<SalesIssuanceStageDto> Stages { get; set; } = new();
        public List<SalesItemClosureDto> Closures { get; set; } = new();
        /// <summary>کالاهای «ناقص» (باقی‌مانده &gt; ۰؛ بدون خواندن ERP) — برای تأیید «بستن روز»</summary>
        public List<SalesStageItemDto> ShortItems { get; set; } = new();
        /// <summary>شماره‌ی مرحله‌ی در جریان (Pending/Unknown/Posted)؛ null = هیچ</summary>
        public int? InFlightStageNo { get; set; }
        /// <summary>شماره‌ی مرحله‌ی بعدی برای ثبت</summary>
        public int NextStageNo { get; set; } = 1;
        /// <summary>حداقل یک مرحله تأیید نهایی شده (محاسبه مجاز)</summary>
        public bool AnyStageIssued { get; set; }
        /// <summary>مصرف طبق فروش یخ زده (با مرحله‌ی ۱ یا «تثبیت مصرف بدون حواله»)</summary>
        public bool RequiredFrozen { get; set; }
        /// <summary>«تثبیت مصرف بدون حواله»: زمان و کاربر (null = با مرحله یخ زده یا هنوز نه)</summary>
        public DateTime? SalesLinesFrozenAt { get; set; }
        public string? SalesLinesFrozenBy { get; set; }
        /// <summary>تعداد کالاهای snapshot با «بدون حواله» &gt; ۰</summary>
        public int NotIssuedItemCount { get; set; }

        // مرحله ۴
        public bool CountConfirmed { get; set; }
        public int CountedItemCount { get; set; }
        public string CountUrl { get; set; } = string.Empty;

        // مرحله ۵ و ۶
        public DateTime? ComputedAt { get; set; }
        public string? ComputedBy { get; set; }
        public bool CountedExists { get; set; }
        /// <summary>زمان خواندن موجودی ERP در آخرین محاسبه؛ null = snapshot قدیمی (مبنای شمارش)</summary>
        public DateTime? ErpStockReadAt { get; set; }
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
        /// <summary>محاسبه‌ی انحراف: تعداد کالاهای بدون حواله یا با حواله‌ی ناقص (۲۰۲۶-۱۱-۲۳)</summary>
        public int NotIssuedCount { get; set; }
    }
}
