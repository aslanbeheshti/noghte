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
}
