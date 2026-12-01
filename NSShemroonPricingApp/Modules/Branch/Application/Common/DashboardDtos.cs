namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// داشبورد شعبه، فقط از دیتابیس (بدون ERP) تا صفحه فوری باز شود: فروش واقعی، پیش‌بینی، مصرف مواد اولیه،
    /// بستن روز و Safety ذخیره‌شده. Mode="facility" برای یک شعبه؛ Mode="compare" برای ادمین کل بدون شعبه (FacilityId=0).
    /// همه‌ی مقدارها «تعداد/مقدار» هستند، نه مبلغ (جمع QtySold واحدهای مختلف).
    /// </summary>
    public class BranchDashboardDto
    {
        public const string ModeFacility = "facility";
        public const string ModeCompare = "compare";

        public string Mode { get; set; } = ModeFacility;
        public DateOnly Today { get; set; }
        public DateOnly Yesterday { get; set; }
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;

        public DashboardSalesSummaryDto Sales { get; set; } = new();

        /// <summary>۳۰ روز تا دیروز (قدیمی → جدید). Actual/Forecast null = برای آن روز ردیفی ثبت نشده.</summary>
        public List<DashboardTrendPointDto> Trend { get; set; } = new();
        public bool HasForecast { get; set; }

        /// <summary>۱۰ ماده‌ی اولیه‌ی پرمصرف (شکست BOM فروش واقعی) در ۷ و ۳۰ روز تا دیروز.</summary>
        public List<DashboardConsumptionItemDto> TopConsumption7 { get; set; } = new();
        public List<DashboardConsumptionItemDto> TopConsumption30 { get; set; } = new();

        public DashboardClosureDto Closure { get; set; } = new();

        /// <summary>تعداد Safety Stock فعالِ ذخیره‌شده‌ی شعبه.</summary>
        public int SafetyCount { get; set; }

        /// <summary>فقط Mode=compare: شعبی که ادمین به آن‌ها دسترسی دارد.</summary>
        public List<DashboardFacilityComparisonDto> Facilities { get; set; } = new();
    }

    public class DashboardSalesSummaryDto
    {
        /// <summary>جمع فروش واقعی دیروز؛ null = برای دیروز فروشی ثبت نشده.</summary>
        public decimal? YesterdayQty { get; set; }

        /// <summary>جمع فروش همان روز هفته‌ی قبل (دیروز − ۷)؛ null = ثبت نشده.</summary>
        public decimal? LastWeekQty { get; set; }

        /// <summary>درصد تغییر دیروز نسبت به هفته‌ی قبل؛ null اگر یکی ثبت نشده یا هفته‌ی قبل صفر است.</summary>
        public decimal? ChangePct { get; set; }

        /// <summary>آخرین تاریخی که فروش واقعی برای شعبه ثبت شده (برای راهنمای کاشی خالی).</summary>
        public DateOnly? LastSaleDate { get; set; }

        public bool HasAnySales { get; set; }
    }

    public class DashboardTrendPointDto
    {
        public DateOnly Date { get; set; }
        public decimal? Actual { get; set; }
        public decimal? Forecast { get; set; }
    }

    public class DashboardConsumptionItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public string UnitTitle { get; set; } = string.Empty;
        public decimal Qty { get; set; }
    }

    public class DashboardClosureDayDto
    {
        public DateOnly Date { get; set; }
        public bool IsClosed { get; set; }
        public DateTime? ClosedAt { get; set; }
    }

    public class DashboardClosureDto
    {
        public DashboardClosureDayDto Yesterday { get; set; } = new();
        public DashboardClosureDayDto Today { get; set; } = new();
    }

    public class DashboardFacilityComparisonDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public decimal? YesterdayQty { get; set; }
        public decimal? LastWeekQty { get; set; }
        public decimal? ChangePct { get; set; }

        /// <summary>فروش روزانه‌ی ۳۰ روز تا دیروز (هم‌ترتیب BranchDashboardDto.Trend)؛ null = ثبت نشده.</summary>
        public List<decimal?> Trend { get; set; } = new();
        public decimal Total30 { get; set; }

        public bool YesterdayClosed { get; set; }
        public bool TodayClosed { get; set; }
        public int SafetyCount { get; set; }

        /// <summary>
        /// کالاهای زیر Safety بر اساس آخرین موجودی واقعی snapshot شبانه (کاردکس روزانه، بدون ERP)؛
        /// null = snapshot اخیری (۷ روز گذشته) نیست یا Safety تعریف نشده.
        /// </summary>
        public int? UnderSafety { get; set; }
        public DateOnly? UnderSafetyAsOf { get; set; }
    }

    /// <summary>
    /// بخش ERP داشبورد (بعد از رندر صفحه): کالاهای زیر Safety، ۵ کالای نزدیک به اتمام و حواله‌های دریافتی در انتظار.
    /// هیچ‌وقت خطا نمی‌دهد: نبود اعتبار ERP / در دسترس نبودن ERP با Reason برمی‌گردد.
    /// </summary>
    public class BranchDashboardErpDto
    {
        /// <summary>null = مشکلی نیست؛ وگرنه no_facility / no_erp_credentials (هیچ تماسی با ERP زده نشد).</summary>
        public string? Code { get; set; }
        public string? Reason { get; set; }

        public int? UnderSafetyCount { get; set; }
        public int SafetyCount { get; set; }
        public List<DashboardNearStockoutDto> NearStockout { get; set; } = new();
        /// <summary>دلیل نبود بخش موجودی (خطای ERP)؛ null = خوانده شد.</summary>
        public string? StockReason { get; set; }

        public int? PendingTransfers { get; set; }
        public string? TransfersReason { get; set; }

        public DateTime AsOfUtc { get; set; }
        public bool Cached { get; set; }

        public BranchDashboardErpDto CloneAsCached()
        {
            var c = (BranchDashboardErpDto)MemberwiseClone();
            c.Cached = true;
            return c;
        }
    }

    public class DashboardNearStockoutDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public string UnitTitle { get; set; } = string.Empty;
        public decimal OnHandQty { get; set; }
        public decimal SafetyStockQty { get; set; }

        /// <summary>موجودی ÷ Safety (۰ = تمام شده، کمتر از ۱ = زیر Safety).</summary>
        public decimal Ratio { get; set; }
        public bool InErp { get; set; }
    }
}
