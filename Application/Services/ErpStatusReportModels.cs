using System.Text.Json.Serialization;
using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Services
{
    // ======================================================================= «گزارش وضعیت ERP» — شکل JSON ذخیره‌شده (Payload)
    // افزودنی: فیلدها تغییر نام نمی‌دهند (گزارش‌های ذخیره‌شده‌ی قبلی باید خوانده شوند). null = آن بخش از ERP خوانده نشد.

    public sealed class ErpStatusPayload
    {
        public string PeriodType { get; set; } = string.Empty;
        /// <summary>yyyy-MM-dd (روز تهران)</summary>
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        /// <summary>دوره شامل امروز است (ماه/بازه‌ی جاری = ناقص)</summary>
        public bool IsCurrent { get; set; }
        /// <summary>آخرین روز داده: min(To، امروز هنگام محاسبه)</summary>
        public string DataThrough { get; set; } = string.Empty;
        /// <summary>روز تهرانِ خواندن داده‌های پایه و موجودی (لحظه‌ی محاسبه)</summary>
        public string AsOf { get; set; } = string.Empty;
        public DateTime ComputedAt { get; set; }
        public string ComputedBy { get; set; } = string.Empty;
        /// <summary>false = مبالغ برای این نقش حذف شده‌اند (Viewer)</summary>
        public bool HasAmounts { get; set; } = true;

        public ErpStatusTiles Tiles { get; set; } = new();

        /// <summary>بخش ۳</summary>
        public List<ErpStatusFacility>? Facilities { get; set; }
        public List<ErpStatusBranch>? Branches { get; set; }
        public List<ErpStatusTransferCell>? TransferMatrix { get; set; }
        public List<ErpStatusWarehouseRow>? WarehouseFlows { get; set; }

        /// <summary>برچسب‌ها از enums/… ERP (پشتیبان: عنوان خود سندها)</summary>
        public List<ErpStatusCode> Statuses { get; set; } = new();
        public List<ErpStatusCode> ReceiptPurposes { get; set; } = new();
        public List<ErpStatusCode> IssuancePurposes { get; set; } = new();

        /// <summary>بخش ۸</summary>
        public List<ErpStatusMasterRow> MasterData { get; set; } = new();
        /// <summary>بخش ۹</summary>
        public ErpStatusBomSection? Bom { get; set; }
        /// <summary>بخش ۱۰</summary>
        public ErpStatusDocTable? Receipts { get; set; }
        /// <summary>بخش ۱۱</summary>
        public ErpStatusDocTable? Issuances { get; set; }
        public ErpStatusTransferDest? TransferDestinations { get; set; }
        /// <summary>بخش ۱۲</summary>
        public List<ErpStatusOtherDoc> OtherDocs { get; set; } = new();
        /// <summary>بخش ۱۳</summary>
        public List<ErpStatusStockRow>? Stock { get; set; }

        /// <summary>بخش‌هایی که از ERP خوانده نشدند (پیام فارسی)</summary>
        public List<string> Warnings { get; set; } = new();

        // ---------- فاز ۲ (افزودنی؛ گزارش‌های فاز ۱ این‌ها را ندارند → «برای این بخش‌ها دوباره محاسبه کنید») ----------

        /// <summary>نسخه‌ی محتوای گزارش: ۰ = فاز ۱ (بدون بخش‌های ۱، ۷ و ۱۴)، ۲ = فاز ۲</summary>
        public int Version { get; set; }
        /// <summary>آستانه‌ی «دیرکرد» حواله‌ی انتقال در لحظه‌ی محاسبه (روز تقویمی)</summary>
        public int? LateTransferDays { get; set; }
        /// <summary>بخش ۱ «پیوند اسناد و درصد گپ»؛ null = محاسبه نشد / گزارش قدیمی</summary>
        public ErpStatusLinksSection? Links { get; set; }
        /// <summary>بخش ۷ «تحلیل گپ فرایندها»</summary>
        public ErpStatusGapsSection? ProcessGaps { get; set; }
        /// <summary>بخش ۱۴ «نکات قابل بررسی»</summary>
        public ErpStatusNotesSection? ReviewNotes { get; set; }

        // ---------- فاز ۳ (افزودنی؛ گزارش‌های قبلی این‌ها را ندارند → «برای این بخش‌ها دوباره محاسبه کنید») ----------

        /// <summary>true = تعریف فلوها از تنظیمات نبود (یا خراب بود) و پیش‌فرض‌ها به کار رفت</summary>
        public bool FlowsDefault { get; set; }
        /// <summary>تعریف فلوهای به‌کاررفته در لحظه‌ی محاسبه (خطوط، انبار، کانال‌های فروش)</summary>
        public ErpStatusFlowConfig? FlowConfig { get; set; }
        /// <summary>بخش ۲ «فلو تراکنش‌های به‌هم‌پیوسته»</summary>
        public ErpStatusFlowDiagram? FlowDiagram { get; set; }
        /// <summary>بخش ۴ «فلو برنامه تولید تا انتقال به شعب»</summary>
        public ErpStatusPlanFlowSection? PlanFlow { get; set; }
        /// <summary>بخش ۵ «وضعیت فلوهای هدف»</summary>
        public ErpStatusTargetFlowsSection? TargetFlows { get; set; }
        /// <summary>بخش ۶ «ماژول فروش»</summary>
        public ErpStatusSalesSection? Sales { get; set; }
    }

    public static class ErpStatusPayloadVersions
    {
        /// <summary>فاز ۲: بخش‌های ۱، ۷ و ۱۴</summary>
        public const int Phase2 = 2;
        /// <summary>فاز ۳: بخش‌های ۲، ۴، ۵، ۶ و قاعده‌ی فلو در بخش ۱۴</summary>
        public const int Phase3 = 3;
    }

    /// <summary>کاشی‌های سرِ گزارش (مثل الگو)</summary>
    public sealed class ErpStatusTiles
    {
        public int? Products { get; set; }
        public int? ProductsRaw { get; set; }
        public int? ProductsSemi { get; set; }
        public int? ProductsFinal { get; set; }
        public int? Boms { get; set; }
        public int? Receipts { get; set; }
        public int? ReceiptLines { get; set; }
        public int? Issuances { get; set; }
        public int? IssuanceLines { get; set; }
        public int? Transfers { get; set; }
        public int? TransfersConfirmed { get; set; }
        public int? PurchaseInvoices { get; set; }
        public int? PurchaseInvoiceLines { get; set; }
        public int? Plans { get; set; }
        public int? PlanLines { get; set; }
        public int? Productions { get; set; }
        public int? ProductionLines { get; set; }
    }

    public sealed class ErpStatusCode
    {
        public int Code { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public sealed class ErpStatusPart
    {
        public string Label { get; set; } = string.Empty;
        /// <summary>null = فقط عنوان (مثل نام واحدها)</summary>
        public int? Count { get; set; }
    }

    public static class ErpFacilityKinds
    {
        public const string Central = "central";
        public const string Production = "production";
        public const string Branch = "branch";
        public const string Other = "other";
    }

    public sealed class ErpStatusFacility
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string BranchTitle { get; set; } = string.Empty;
        /// <summary>central / production / branch / other (ErpFacilityKinds)</summary>
        public string Kind { get; set; } = ErpFacilityKinds.Other;
    }

    public sealed class ErpStatusBranch
    {
        public string Title { get; set; } = string.Empty;
        public List<string> Facilities { get; set; } = new();
    }

    /// <summary>یک خانه‌ی ماتریس حواله‌ی انتقال: مبدأ × مقصد</summary>
    public sealed class ErpStatusTransferCell
    {
        public int From { get; set; }
        /// <summary>0 = مقصد نامشخص</summary>
        public int To { get; set; }
        public int Total { get; set; }
        public int Confirmed { get; set; }
    }

    /// <summary>ورودی (رسید) و خروجی (حواله)ِ تأییدشده‌ی یک انبار به تفکیک هدف (کلید = کد هدف)</summary>
    public sealed class ErpStatusWarehouseRow
    {
        public int FacilityId { get; set; }
        public string Title { get; set; } = string.Empty;
        public Dictionary<string, int> Receipts { get; set; } = new();
        public int ReceiptsTotal { get; set; }
        public Dictionary<string, int> Issuances { get; set; } = new();
        public int IssuancesTotal { get; set; }
    }

    public sealed class ErpStatusMasterRow
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>null = از ERP خوانده نشد</summary>
        public int? Count { get; set; }
        public List<ErpStatusPart> Parts { get; set; } = new();
    }

    public sealed class ErpStatusBomSection
    {
        public int Total { get; set; }
        public List<ErpStatusPart> ByType { get; set; } = new();
        public List<ErpStatusCoverage> Coverage { get; set; } = new();
    }

    public sealed class ErpStatusCoverage
    {
        /// <summary>semi / final</summary>
        public string Kind { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public int WithBom { get; set; }
        public int Total { get; set; }
    }

    /// <summary>سند به تفکیک هدف × وضعیت (کلید ByStatus = کد وضعیت)</summary>
    public sealed class ErpStatusDocTable
    {
        public int Total { get; set; }
        public int Lines { get; set; }
        public List<ErpStatusPurposeRow> Rows { get; set; } = new();
    }

    public sealed class ErpStatusPurposeRow
    {
        public int Code { get; set; }
        public string Title { get; set; } = string.Empty;
        public int Total { get; set; }
        public Dictionary<string, int> ByStatus { get; set; } = new();
    }

    /// <summary>مقصد حواله‌های انتقالِ تأییدشده</summary>
    public sealed class ErpStatusTransferDest
    {
        public int Branches { get; set; }
        public int Production { get; set; }
        public int Central { get; set; }
        public int Other { get; set; }
    }

    public sealed class ErpStatusOtherDoc
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>null = از ERP خوانده نشد</summary>
        public int? Count { get; set; }
        /// <summary>null = ERP سطرها را نمی‌دهد</summary>
        public int? Lines { get; set; }
        public List<ErpStatusPart> Statuses { get; set; } = new();
        /// <summary>تفکیک دیگر (مثلاً برنامه به تفکیک وعده)</summary>
        public List<ErpStatusPart> Extra { get; set; } = new();
        public int? Suppliers { get; set; }
        /// <summary>جمع مبلغ سندهای تأییدشده (ریال)؛ برای Viewer حذف می‌شود</summary>
        public decimal? ConfirmedAmount { get; set; }
    }

    public sealed class ErpStatusStockRow
    {
        public int FacilityId { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>تعداد کالای (PFA) دارای موجودی مثبت</summary>
        public int PositiveItems { get; set; }
        public int Rows { get; set; }
        public int NegativeRows { get; set; }
    }

    // ======================================================================= فاز ۲ — بخش ۱ «پیوند اسناد و درصد گپ»

    public sealed class ErpStatusLinksSection
    {
        /// <summary>کاشی‌های گپ (۶ تا، مثل الگو)</summary>
        public List<ErpStatusGapTile> Tiles { get; set; } = new();
        /// <summary>الف) پیوند تعداد اسناد (فقط تأییدشده‌ها)</summary>
        public List<ErpStatusLinkRow> Docs { get; set; } = new();
        /// <summary>ب) تطبیق مقدار و ردیف کالا بین اسناد وصل‌شده</summary>
        public List<ErpStatusLinkRow> Lines { get; set; } = new();
    }

    public sealed class ErpStatusGapTile
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        /// <summary>تعداد گپ؛ null = محاسبه نشد</summary>
        public int? Gap { get; set; }
        public int? Total { get; set; }
        /// <summary>پیوند تخمینی (بدون شناسه‌ی ERP)</summary>
        public bool Estimated { get; set; }
    }

    /// <summary>یک ردیف «X از Y (n٪ پیوند) · گپ n». Linked/Total = null یعنی «محاسبه نشد» (Note دلیلش را می‌گوید).</summary>
    public sealed class ErpStatusLinkRow
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>پرسش ثابت ردیف (مثل الگو)</summary>
        public string Caption { get; set; } = string.Empty;
        public int? Linked { get; set; }
        public int? Total { get; set; }
        /// <summary>پیوند با قاعده‌ی الگو (نه شناسه‌ی ERP) — نشان «تخمینی»</summary>
        public bool Estimated { get; set; }
        /// <summary>توضیح خودکار از اعداد (مثلاً «۱ مورد امروز»)</summary>
        public string? Note { get; set; }
        /// <summary>رسید خرید ← صورتحساب: گپ‌های امروز</summary>
        public int? Today { get; set; }
        /// <summary>حواله انتقال ← رسید: گپ‌های بیش از آستانه‌ی دیرکرد، و بیشترین روز در راه</summary>
        public int? Late { get; set; }
        public int? MaxDays { get; set; }
        /// <summary>برنامه ↔ تولید (ردیف‌ها): کمتر / بیشتر / تولید نشده / کالای اضافه</summary>
        public int? Lower { get; set; }
        public int? Higher { get; set; }
        public int? Missing { get; set; }
        public int? Extra { get; set; }
    }

    // ======================================================================= فاز ۲ — بخش ۷ «تحلیل گپ فرایندها»

    public static class ErpProcessGroups
    {
        /// <summary>از ابتدای بازه فعال</summary>
        public const string Start = "start";
        /// <summary>دیرتر شروع شد</summary>
        public const string Late = "late";
        /// <summary>هنوز داده‌ای ندارد</summary>
        public const string None = "none";
        /// <summary>رویدادی (گپ ندارد)</summary>
        public const string Event = "event";
    }

    public sealed class ErpStatusGapsSection
    {
        /// <summary>روزهای پنجره (yyyy-MM-dd): از اول دوره تا min(آخر دوره، امروز)</summary>
        public List<string> Days { get; set; } = new();
        public List<ErpStatusProcessRow> Rows { get; set; } = new();
        /// <summary>نمودار روزانه: حواله‌ی انتقال صادرشده / رسید انتقال ثبت‌شده (تأییدشده)</summary>
        public List<int> TransferIssued { get; set; } = new();
        public List<int> TransferReceived { get; set; } = new();
        public List<ErpStatusKpi> Kpis { get; set; } = new();
    }

    public sealed class ErpStatusProcessRow
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        /// <summary>خرید / انبار / تولید / توزیع / فروش / تأمین</summary>
        public string Category { get; set; } = string.Empty;
        /// <summary>رویدادی: گپ ندارد («—»)</summary>
        public bool Event { get; set; }
        /// <summary>start / late / none / event (ErpProcessGroups)</summary>
        public string Group { get; set; } = ErpProcessGroups.None;
        /// <summary>تعداد سند هر روز پنجره (هم‌ترتیب Days)</summary>
        public List<int> Counts { get; set; } = new();
        /// <summary>اولین روز دارای داده (yyyy-MM-dd) یا null</summary>
        public string? FirstDate { get; set; }
        /// <summary>روز بدون داده قبل از شروع؛ null برای رویدادی</summary>
        public int? EmptyBefore { get; set; }
        public int DaysWithData { get; set; }
        /// <summary>پوشش از ابتدای بازه / از اولین داده (درصد گرد)؛ null برای رویدادی یا بدون داده</summary>
        public int? CoverageFromStart { get; set; }
        public int? CoverageFromFirst { get; set; }
    }

    public sealed class ErpStatusKpi
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public int Value { get; set; }
        public int? Of { get; set; }
    }

    // ======================================================================= فاز ۲ — بخش ۱۴ «نکات قابل بررسی»

    public sealed class ErpStatusNotesSection
    {
        public List<ErpStatusNote> Notes { get; set; } = new();
    }

    /// <summary>یک قاعده‌ی خودکار: عدد، عنوان ثابت و فهرست کوتاه جزئیات (بدون مبلغ).</summary>
    public sealed class ErpStatusNote
    {
        public string Key { get; set; } = string.Empty;
        /// <summary>شماره‌ی قاعده در پلن (۱ تا ۱۱)</summary>
        public int No { get; set; }
        /// <summary>null = محاسبه نشد</summary>
        public int? Value { get; set; }
        /// <summary>«n از m»</summary>
        public int? Of { get; set; }
        public string Caption { get; set; } = string.Empty;
        /// <summary>bad / warn / info / ok</summary>
        public string Level { get; set; } = "info";
        public List<string> Details { get; set; } = new();
    }

    // ======================================================================= فاز ۳ — بخش ۲ «فلو تراکنش‌های به‌هم‌پیوسته»

    public static class ErpFlowBands
    {
        /// <summary>۱) خرید و صورتحساب</summary>
        public const string Buy = "buy";
        /// <summary>۲) برنامه‌ریزی و تولید</summary>
        public const string Plan = "plan";
        /// <summary>۳) توزیع به شعب و مصارف</summary>
        public const string Dist = "dist";
    }

    public sealed class ErpStatusFlowDiagram
    {
        public List<ErpStatusFlowNode> Nodes { get; set; } = new();
        public List<ErpStatusFlowEdge> Edges { get; set; } = new();
    }

    /// <summary>یک گره‌ی نمودار: جای آن در نوار (Band)، ستون از راست (Col) و ردیف داخل نوار (Row).</summary>
    public sealed class ErpStatusFlowNode
    {
        public string Key { get; set; } = string.Empty;
        public string Band { get; set; } = ErpFlowBands.Buy;
        public int Col { get; set; }
        public int Row { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>null = از ERP خوانده نشد (یا گره‌ی بدون عدد)</summary>
        public int? Count { get; set; }
        /// <summary>زیرنویس ثابت (مثلاً «نسخه‌ی فعال»)</summary>
        public string? Sub { get; set; }
        public List<ErpStatusPart> Parts { get; set; } = new();
        /// <summary>جمع مبلغ صورتحساب‌های تأییدشده (ریال)؛ برای Viewer حذف می‌شود</summary>
        public decimal? Amount { get; set; }
    }

    /// <summary>پیوند دو گره: Logical=false خط ممتد (شناسه‌ی ERP)، true خط‌چین (ارتباط منطقی).</summary>
    public sealed class ErpStatusFlowEdge
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int? Count { get; set; }
        public string? Label { get; set; }
        public bool Logical { get; set; }
    }

    // ======================================================================= فاز ۳ — بخش ۴ «فلو برنامه تولید تا انتقال به شعب»

    public sealed class ErpStatusPlanFlowSection
    {
        /// <summary>جدول خطوط تولید (همه‌ی برنامه‌ها، با خطوط آزمایشی)</summary>
        public List<ErpStatusPlanLine> Lines { get; set; } = new();
        /// <summary>عنوان وعده‌ها (اندیس ستون m ماتریس)</summary>
        public List<string> Meals { get; set; } = new();
        /// <summary>عنوان وضعیت برنامه‌ها (کد → عنوان)</summary>
        public List<ErpStatusCode> PlanStatuses { get; set; } = new();
        /// <summary>ستون‌های مقصد ماتریس (اول انبار شعب)</summary>
        public List<ErpStatusPlanDest> Destinations { get; set; } = new();
        /// <summary>ماتریس برنامه‌ها به ترتیب تاریخ (حداکثر MaxRows)</summary>
        public List<ErpStatusPlanRow> Rows { get; set; } = new();
        /// <summary>تعداد کل برنامه‌ها (بیشتر از Rows = ماتریس بریده شد)</summary>
        public int TotalPlans { get; set; }
        /// <summary>نتیجه‌ی زنجیره: کامل / تولید بدون مصرف / مصرف بدون تولید / بدون سند</summary>
        public List<ErpStatusPart> Chain { get; set; } = new();
        /// <summary>انبار رسید محصولِ برنامه‌های دارای سند تولید تأییدشده</summary>
        public List<ErpStatusPart> ReceiptWarehouses { get; set; } = new();
        /// <summary>مقدار تولید در برابر برنامه (ردیف کالا): دقیق / کمتر / بیشتر / تولید نشده</summary>
        public List<ErpStatusPart> Quantity { get; set; } = new();
        public List<ErpStatusNote> Tiles { get; set; } = new();
        /// <summary>نمونه‌ی پیش‌فرض: آخرین برنامه با زنجیره‌ی کامل (مصرف، تولید و رسید)</summary>
        public int? SamplePlanId { get; set; }
        public const int MaxRows = 400;
    }

    public sealed class ErpStatusPlanLine
    {
        /// <summary>productionLineCode (null = فقط توضیح خط)</summary>
        public int? Code { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>کلید فلو (shemroon/org/…) یا null</summary>
        public string? Flow { get; set; }
        /// <summary>خط آزمایشی (در شاخص‌های فلو شمرده نمی‌شود)</summary>
        public bool Test { get; set; }
        public int Plans { get; set; }
        /// <summary>جمع ردیف‌های محصول برنامه‌ها</summary>
        public int Products { get; set; }
        /// <summary>برنامه با سند تولید تأییدشده</summary>
        public int WithProduction { get; set; }
        /// <summary>زنجیره‌ی کامل: حواله‌ی مصرف و سند تولید تأییدشده</summary>
        public int FullChain { get; set; }
        public List<ErpStatusPart> ReceiptWarehouses { get; set; } = new();
    }

    public sealed class ErpStatusPlanDest
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = ErpFacilityKinds.Other;
    }

    /// <summary>
    /// یک برنامه در ماتریس (کدگذاری فشرده: نام‌های کوتاه، صفر/null نوشته نمی‌شود). وضعیت‌ها: ۰ = ثبت نشده، ۱ = هست ولی تأییدنشده، ۲ = تأییدشده.
    /// </summary>
    public sealed class ErpStatusPlanRow
    {
        [JsonPropertyName("i")] public int Id { get; set; }
        /// <summary>روز از اول دوره (۰ = روز اول)؛ null = برنامه‌ی بدون تاریخ</summary>
        [JsonPropertyName("d")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Day { get; set; }
        /// <summary>اندیس وعده در Meals؛ -1 = بدون وعده</summary>
        [JsonPropertyName("m")] public int Meal { get; set; }
        /// <summary>اندیس خط در Lines</summary>
        [JsonPropertyName("l")] public int Line { get; set; }
        /// <summary>تعداد محصول برنامه</summary>
        [JsonPropertyName("n")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Products { get; set; }
        /// <summary>کد وضعیت برنامه</summary>
        [JsonPropertyName("s")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Status { get; set; }
        /// <summary>حواله‌ی مصرف تأییدشده (تعداد)</summary>
        [JsonPropertyName("c")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Cons { get; set; }
        /// <summary>حواله‌ی مصرفِ تأییدنشده (موقت/رد/باطل)</summary>
        [JsonPropertyName("cx")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ConsOther { get; set; }
        /// <summary>انبار مبدأ حواله‌ی مصرف تأییدشده</summary>
        [JsonPropertyName("cf")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ConsFacility { get; set; }
        /// <summary>تعداد ماده (PFA) و ردیف حواله‌های مصرف تأییدشده</summary>
        [JsonPropertyName("cm")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ConsItems { get; set; }
        [JsonPropertyName("cl")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ConsRows { get; set; }
        /// <summary>سند تولید: ۰/۱/۲</summary>
        [JsonPropertyName("p")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Prod { get; set; }
        /// <summary>تعداد کالای تولیدشده (سندهای تأییدشده)</summary>
        [JsonPropertyName("pn")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ProdItems { get; set; }
        [JsonPropertyName("pr")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ProdRef { get; set; }
        /// <summary>رسید تولید: ۰/۱/۲</summary>
        [JsonPropertyName("rs")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Rec { get; set; }
        [JsonPropertyName("r")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int RecFacility { get; set; }
        [JsonPropertyName("rn")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int RecItems { get; set; }
        [JsonPropertyName("rr")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RecRef { get; set; }
        /// <summary>رسید در انباری غیر از انبار فلوی خط (قاعده‌ی فلو)</summary>
        [JsonPropertyName("rw")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RecWrong { get; set; }
        /// <summary>تعداد کالای رسید که همان روز یا فردا به هر مقصد منتقل شد (هم‌ترتیب Destinations؛ صفرهای انتهایی حذف)</summary>
        [JsonPropertyName("t")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<int>? Dest { get; set; }
    }

    // ======================================================================= فاز ۳ — بخش ۵ «وضعیت فلوهای هدف» و بخش ۶ «ماژول فروش»

    public static class ErpFlowStepStates
    {
        /// <summary>کامل</summary>
        public const string Done = "done";
        /// <summary>نیمه‌کاره</summary>
        public const string Partial = "partial";
        /// <summary>شروع نشده</summary>
        public const string None = "none";
        /// <summary>از ERP قابل خواندن نیست</summary>
        public const string Unknown = "unknown";
    }

    public sealed class ErpStatusTargetFlowsSection
    {
        public List<ErpStatusTargetFlow> Flows { get; set; } = new();
    }

    public sealed class ErpStatusTargetFlow
    {
        public string Key { get; set; } = string.Empty;
        public int No { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>مسیر هدف (مراحل با «←»)</summary>
        public string Path { get; set; } = string.Empty;
        public List<ErpStatusFlowStep> Steps { get; set; } = new();
    }

    public sealed class ErpStatusFlowStep
    {
        public int No { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>done / partial / none / unknown (ErpFlowStepStates)</summary>
        public string State { get; set; } = ErpFlowStepStates.None;
        public int? Value { get; set; }
        public int? Of { get; set; }
        /// <summary>عنوان عدد اصلی (مثلاً «برنامه با حواله‌ی مصرف تأییدشده»)</summary>
        public string Caption { get; set; } = string.Empty;
        public List<string> Metrics { get; set; } = new();
    }

    public sealed class ErpStatusSalesSection
    {
        public List<ErpStatusSalesKpi> Kpis { get; set; } = new();
        public List<ErpStatusFlowStep> Steps { get; set; } = new();
        public List<ErpStatusSalesBar> Bars { get; set; } = new();
        /// <summary>انبار شعب بدون هیچ حواله‌ی فروش تأییدشده</summary>
        public List<string> NoSalesBranches { get; set; } = new();
        public int Branches { get; set; }
    }

    public sealed class ErpStatusSalesKpi
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        /// <summary>null = از ERP خوانده نشد / تنظیم نشده</summary>
        public int? Value { get; set; }
        public List<ErpStatusPart> Parts { get; set; } = new();
        public string? Note { get; set; }
    }

    public sealed class ErpStatusSalesBar
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int Total { get; set; }
        public List<ErpStatusPart> Parts { get; set; } = new();
    }
}
