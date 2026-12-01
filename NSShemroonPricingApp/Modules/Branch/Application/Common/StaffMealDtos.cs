namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>«سفارش غذای پرسنلی»: یک هفته‌ی تقویم (شنبه تا جمعه).</summary>
    public class StaffMealWeekDto
    {
        public DateOnly WeekStart { get; set; }
        public DateOnly WeekEnd { get; set; }
        public DateOnly PrevWeekStart { get; set; }
        public DateOnly NextWeekStart { get; set; }
        /// <summary>امروز به وقت تهران</summary>
        public DateOnly Today { get; set; }
        /// <summary>شروع هفته‌ی جاری (شنبه‌ی همین هفته)</summary>
        public DateOnly CurrentWeekStart { get; set; }
        /// <summary>
        /// پیش‌فرض «تکرار منوی این هفته»: شنبه‌ی هفته‌ی آخرین روز اسفندِ سال شمسیِ همین هفته؛
        /// اگر همین هفته هفته‌ی آخر سال است، هفته‌ی آخر سال بعد.
        /// </summary>
        public DateOnly YearEndWeekStart { get; set; }
        /// <summary>آخرین روزی که ادمین کل می‌تواند غذا تعیین/تکرار کند (پایان سال شمسی آینده)</summary>
        public DateOnly MenuHorizon { get; set; }
        /// <summary>آخرین روزی که شعبه می‌تواند سفارش دهد (امروز + ۶۰)</summary>
        public DateOnly OrderHorizon { get; set; }
        /// <summary>برچسب شمسی هفته، مثل «۱۴۰۵/۰۸/۱۷ تا ۱۴۰۵/۰۸/۲۳»</summary>
        public string JalaliRange { get; set; } = string.Empty;
        public bool IsAdmin { get; set; }
        /// <summary>شعبه‌ی کاربر شعبه (ادمین کل = ۰)</summary>
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        /// <summary>انبار غذای پرسنلی از تنظیمات قیمت‌گذاری؛ ۰ = تنظیم نشده</summary>
        public int StaffMealFacilityId { get; set; }
        public string StaffMealFacilityTitle { get; set; } = string.Empty;
        public bool StaffMealConfigured { get; set; }
        public List<StaffMealDayDto> Days { get; set; } = new();
    }

    public class StaffMealDayDto
    {
        public DateOnly Date { get; set; }
        /// <summary>شنبه … جمعه</summary>
        public string Weekday { get; set; } = string.Empty;
        /// <summary>yyyy/MM/dd شمسی</summary>
        public string JalaliDate { get; set; } = string.Empty;
        public bool IsPast { get; set; }
        public bool IsToday { get; set; }
        /// <summary>
        /// کاربر شعبه همین الان می‌تواند برای این روز سفارش بدهد (اول یا تکمیلی): امروز یا بعد تا افق سفارش، غذا دارد،
        /// و هیچ سفارش «در حال ثبت»/«نامشخص»ی از همین روز ندارد.
        /// </summary>
        public bool CanOrder { get; set; }
        /// <summary>فقط کاربر شعبه: CanOrder و دست‌کم یک سفارش قبلی (دکمه‌ی «سفارش تکمیلی»)</summary>
        public bool CanOrderMore { get; set; }
        /// <summary>فقط کاربر شعبه: روز سفارش‌پذیر است ولی سفارشی «در حال ثبت»/«نامشخص» (وضعیت مؤثر) سفارش تازه را بسته است</summary>
        public bool BlockedByUnresolved { get; set; }
        public List<StaffMealDishDto> Dishes { get; set; } = new();
        /// <summary>فقط کاربر شعبه: آخرین سفارش همین شعبه در این روز (سازگاری؛ فهرست کامل در MyOrders)</summary>
        public StaffMealOrderDto? MyOrder { get; set; }
        /// <summary>فقط کاربر شعبه: همه‌ی سفارش‌های همین شعبه در این روز به ترتیب Seq (هر کدام یک حواله)</summary>
        public List<StaffMealOrderDto>? MyOrders { get; set; }
        /// <summary>فقط ادمین کل: تعداد شعب متمایزی که دست‌کم یک حواله‌ی این روزشان صادر شده (Issued)</summary>
        public int? OrderedBranchCount { get; set; }
        /// <summary>فقط ادمین کل: تعداد کل حواله‌های صادرشده‌ی این روز (Issued؛ با سفارش‌های تکمیلی)</summary>
        public int? IssuedOrderCount { get; set; }
        /// <summary>فقط ادمین کل: تعداد سفارش‌های «در حال ثبت» یا «نامشخص» این روز (نیاز به بررسی در ERP)</summary>
        public int? UnresolvedOrderCount { get; set; }
        /// <summary>فقط ادمین کل: همه‌ی سفارش‌ها (حواله‌ها) به ترتیب شعبه و Seq با وضعیت</summary>
        public List<StaffMealOrderDto>? Orders { get; set; }
    }

    public class StaffMealDishDto
    {
        /// <summary>شناسه‌ی ردیف تقویم (برای حذف)</summary>
        public int Id { get; set; }
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
    }

    public class StaffMealOrderDto
    {
        public int Id { get; set; }
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public DateOnly Date { get; set; }
        /// <summary>شماره‌ی سفارش شعبه در همان روز (۱ = اول؛ ۲ به بعد = تکمیلی)</summary>
        public int Seq { get; set; }
        /// <summary>Pending / Issued / Unknown</summary>
        public string Status { get; set; } = string.Empty;
        public string StatusTitle { get; set; } = string.Empty;
        public string? ErpReferenceNo { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? IssuedAt { get; set; }
        public List<StaffMealOrderLineDto> Lines { get; set; } = new();
    }

    public class StaffMealOrderLineDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        public decimal Qty { get; set; }
    }

    /// <summary>یک کالای فعال انبار غذای پرسنلی در جست‌وجوی ادمین کل (بدون موجودی).</summary>
    public class StaffMealItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
    }

    public class StaffMealItemSearchDto
    {
        public int StaffMealFacilityId { get; set; }
        public string StaffMealFacilityTitle { get; set; } = string.Empty;
        /// <summary>تعداد کل نتیجه‌ها (فهرست حداکثر MaxResults ردیف دارد)</summary>
        public int Total { get; set; }
        public List<StaffMealItemDto> Items { get; set; } = new();
    }

    public class AddStaffMealMenuItemRequest
    {
        public DateOnly? Date { get; set; }
        public int ItemId { get; set; }
    }

    /// <summary>سفارش کاربر شعبه برای یک روز. FacilityId = شعبه‌ی خود کاربر (FacilityScope روی همین بررسی می‌شود).</summary>
    public class StaffMealOrderRequest
    {
        public int FacilityId { get; set; }
        public DateOnly? Date { get; set; }
        /// <summary>
        /// تعداد سفارش‌های همین شعبه در این روز که صفحه هنگام باز کردن فرم نشان می‌داد (۰ = سفارش اول).
        /// اگر با تعداد فعلی نخواند، ۴۰۹ stale_view و بدون POST (تلاش دوباره/تب دوم حواله‌ی دوم ناخواسته نمی‌سازد).
        /// </summary>
        public int KnownOrderCount { get; set; }
        public List<StaffMealOrderLineRequest> Lines { get; set; } = new();
    }

    public class StaffMealOrderLineRequest
    {
        public int ItemId { get; set; }
        public decimal Qty { get; set; }
    }

    /// <summary>
    /// ادمین کل، بعد از بررسی در ERP، سفارش «در حال ثبت»/«نامشخص» را روشن می‌کند:
    /// Action = "issued" با ErpReferenceNo (حواله در ERP هست) یا "release" (حواله‌ای نیست؛ ردیف حذف و شعبه دوباره سفارش می‌دهد).
    /// </summary>
    public class ResolveStaffMealOrderRequest
    {
        public string? Action { get; set; }
        public string? ErpReferenceNo { get; set; }
    }

    /// <summary>
    /// ادمین کل: تکرار غذای هفته‌ی WeekStart (هر تاریخی از هفته؛ به شنبه نرمال می‌شود) برای هفته‌های بعد تا UntilWeekStart
    /// (null = هفته‌ی آخرین روز اسفند). فقط روزهای خالی پر می‌شوند.
    /// </summary>
    public class RepeatWeekRequest
    {
        public DateOnly? WeekStart { get; set; }
        public DateOnly? UntilWeekStart { get; set; }
    }

    public class RepeatWeekResult
    {
        /// <summary>تعداد روزهایی که پر شدند</summary>
        public int FilledDays { get; set; }
        /// <summary>تعداد روزهایی که چون غذا داشتند دست نخوردند</summary>
        public int SkippedDays { get; set; }
        /// <summary>تعداد روزهای مقصد (روزهای غذادار مبدأ) که گذشته یا بعد از افق تعیین غذا بودند و لمس نشدند</summary>
        public int OutOfRangeDays { get; set; }
        /// <summary>تعداد هفته‌های مقصد که دست‌کم یک روز در بازه‌ی مجاز داشتند</summary>
        public int Weeks { get; set; }
        /// <summary>شنبه‌ی هفته‌ی پایان (بعد از نرمال‌سازی/پیش‌فرض)</summary>
        public DateOnly UntilWeekStart { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class StaffMealOrderResultDto
    {
        public string Message { get; set; } = string.Empty;
        public StaffMealOrderDto Order { get; set; } = new();
    }
}
