namespace NSSemroonBranchApp.Application.Common
{
    // «جمع‌بندی انحراف مصرف شعب» (فاز ۲، ۲۰۲۶-۱۱-۲۲): فقط جمع snapshotهای ذخیره‌شده‌ی فاز ۱؛ بدون ERP و سپیدز.

    /// <summary>GET branches: شعب مجاز ادمین (بدون انبار مرکزی) + امروز/دیروز تهران برای پیش‌فرض بازه.</summary>
    public class VarianceAggregationOptionsDto
    {
        public List<ConsumptionVarianceFacilityOption> Facilities { get; set; } = new();
        public string Today { get; set; } = string.Empty;
        public string Yesterday { get; set; } = string.Empty;
        public int MaxRangeDays { get; set; }
    }

    public class VarianceAggregationResultDto
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int DayCount { get; set; }
        public List<VarianceBranchSummaryDto> Branches { get; set; } = new();
        /// <summary>ردیف جمع جدول شعب (Days خالی)</summary>
        public VarianceBranchSummaryDto Totals { get; set; } = new();
        /// <summary>جمع کالاها به تفکیک (کالا، واحد انبار)؛ مرتب بر قدر مطلق مبلغ انحراف (نزولی)</summary>
        public List<VarianceItemTotalDto> Items { get; set; } = new();
        /// <summary>توضیح‌ها (ردیف‌های بدون فی/بدون تبدیل که مبلغشان در جمع‌ها نیامد، روزهای باز، حواله‌های نامشخص، روزهای محاسبه‌نشده)</summary>
        public List<string> Notes { get; set; } = new();
    }

    public class VarianceBranchSummaryDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public int DaysInRange { get; set; }
        /// <summary>روزهای دارای snapshot (ComputedAt پر)</summary>
        public int ComputedDays { get; set; }
        public int ClosedDays { get; set; }
        /// <summary>محاسبه‌شده ولی هنوز باز («باز»: عدد ممکن است تغییر کند)</summary>
        public int OpenDays { get; set; }
        /// <summary>محاسبه‌شده بدون شمارش تأییدشده («بدون شمارش»)</summary>
        public int NoCountDays { get; set; }
        /// <summary>روزهای بدون snapshot («محاسبه نشده»)</summary>
        public int MissingDays { get; set; }
        // وضعیت حواله‌ی فروش (همه‌ی روزهای ثبت‌شده در بازه، محاسبه‌شده یا نه؛ Pending کهنه = Unknown)
        public int IssuedDays { get; set; }
        public int UnknownDays { get; set; }
        public int PendingDays { get; set; }
        public int PostedDays { get; set; }
        /// <summary>Unknown + Pending + Posted (نیاز به پیگیری)</summary>
        public int FlaggedIssuanceDays { get; set; }
        /// <summary>جمع مبلغ انحراف‌های مثبت (مازاد)</summary>
        public decimal SurplusAmount { get; set; }
        /// <summary>جمع مبلغ انحراف‌های منفی (کسری؛ عدد منفی)</summary>
        public decimal ShortageAmount { get; set; }
        public decimal NetAmount { get; set; }
        /// <summary>تعداد (کالا، واحد) متمایز با انحراف غیر صفر</summary>
        public int ItemsWithVariance { get; set; }
        public int UnknownPriceLines { get; set; }
        public int UnconvertedLines { get; set; }
        public List<VarianceBranchDayDto> Days { get; set; } = new();
    }

    public class VarianceBranchDayDto
    {
        public string Date { get; set; } = string.Empty;
        /// <summary>closed | open | missing</summary>
        public string Status { get; set; } = "missing";
        public bool Computed { get; set; }
        public bool CountedExists { get; set; }
        public string SalesIssuanceStatus { get; set; } = "none";
        public string SalesIssuanceLabel { get; set; } = string.Empty;
        public bool IssuanceFlagged { get; set; }
        /// <summary>جمع مبلغ انحراف آن روز (بدون ردیف‌های بدون فی/بدون تبدیل)؛ null = هیچ مبلغی</summary>
        public decimal? VarianceAmount { get; set; }
        public int LineCount { get; set; }
        public DateTime? ComputedAt { get; set; }
        /// <summary>پیوند صفحه‌ی «انحراف مصرف روزانه» همان شعبه و روز</summary>
        public string Url { get; set; } = string.Empty;
    }

    public class VarianceQtyTotals
    {
        public decimal OpeningQty { get; set; }
        public decimal ReceiptsQty { get; set; }
        public decimal IssuancesQty { get; set; }
        public decimal SalesQty { get; set; }
        /// <summary>جمع پایان روز محاسبه‌شده (ردیف‌های بدون تبدیل نمی‌آیند)</summary>
        public decimal ComputedClosingQty { get; set; }
        public decimal CountedQty { get; set; }
        /// <summary>جمع انحراف مقداری (بدون شمارش و بدون تبدیل نمی‌آیند؛ بدون فی می‌آید)</summary>
        public decimal VarianceQty { get; set; }
        /// <summary>جمع مبلغ انحراف (ریال؛ بدون فی و بدون تبدیل نمی‌آیند)</summary>
        public decimal VarianceAmount { get; set; }
        public int UnknownPriceLines { get; set; }
        public int UnconvertedLines { get; set; }
        /// <summary>تعداد ردیف‌های snapshot (شعبه-روز) این کالا</summary>
        public int LineCount { get; set; }
    }

    public class VarianceItemTotalDto : VarianceQtyTotals
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public int BranchesWithVariance { get; set; }
        public List<VarianceItemBranchDto> Branches { get; set; } = new();
    }

    public class VarianceItemBranchDto : VarianceQtyTotals
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
    }
}
