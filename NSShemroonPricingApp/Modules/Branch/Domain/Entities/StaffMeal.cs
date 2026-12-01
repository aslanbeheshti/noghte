namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// «سفارش غذای پرسنلی» (افزوده‌ی ۲۰۲۶-۱۱-۰۷): یک غذای تعیین‌شده برای یک روز تقویم هفتگی.
    /// ادمین کل از کالاهای فعال «انبار غذای پرسنلی» (تنظیم قیمت‌گذاری StaffMealFacilityId) انتخاب می‌کند؛ همه‌ی شعب همین را می‌بینند.
    /// نام و واحد لحظه‌ی افزودن از ERP کپی می‌شوند. هر غذا در هر روز فقط یک بار (یکتای Date+ItemId).
    /// حذف این ردیف، سفارش‌های ثبت‌شده‌ی آن روز را عوض نمی‌کند (ردیف‌های سفارش کپی جدا دارند).
    /// </summary>
    public class StaffMealMenuItem
    {
        public int Id { get; set; }

        /// <summary>روز (میلادی؛ تاریخ تهران)</summary>
        public DateOnly Date { get; set; }

        /// <summary>productFeatureApplicabilityId کالا در ERP</summary>
        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public string UnitTitle { get; set; } = string.Empty;

        /// <summary>ترتیب نمایش در همان روز (ترتیب افزودن)</summary>
        public int SortOrder { get; set; }

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// سفارش غذای پرسنلی یک شعبه برای یک روز = یک حواله‌ی انتقال پیش‌نویس (purpose 7) از انبار غذای پرسنلی به همان شعبه.
    /// «سفارش تکمیلی» (۲۰۲۶-۱۱-۰۷): بعد از صدور حواله‌ی اول، شعبه می‌تواند برای همان روز سفارش‌های بعدی بدهد؛ هر کدام ردیف و حواله‌ی جدا با Seq بعدی.
    /// یکتای FacilityId+Date+Seq: ردیف قبل از POST به ERP ساخته می‌شود تا دو درخواست هم‌زمان دو حواله نسازند؛
    /// تا وقتی سفارشی از همان روزِ شعبه Pending/Unknown است، سفارش تازه پذیرفته نمی‌شود.
    /// رد صریح ERP = ردیف حذف می‌شود (تلاش دوباره مجاز)؛ نتیجه‌ی نامعلوم = Unknown و تلاش دوباره بسته؛ موفق = Issued با شماره‌ی سند.
    /// </summary>
    public class StaffMealOrder
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        /// <summary>روز سفارش؛ تاریخ حواله‌ی ERP هم همین است</summary>
        public DateOnly Date { get; set; }

        /// <summary>شماره‌ی سفارش شعبه در همان روز (۱ = سفارش اول؛ ۲ به بعد = سفارش تکمیلی). ردیف‌های قبل از این تغییر = ۱.</summary>
        public int Seq { get; set; } = 1;

        public StaffMealOrderStatus Status { get; set; } = StaffMealOrderStatus.Pending;

        /// <summary>انبار مبدأ حواله (StaffMealFacilityId لحظه‌ی ثبت)</summary>
        public int SourceFacilityId { get; set; }

        /// <summary>شماره‌ی سند حواله در ERP بعد از ثبت موفق</summary>
        public string? ErpReferenceNo { get; set; }

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? IssuedAt { get; set; }

        public List<StaffMealOrderLine> Lines { get; set; } = new();
    }

    /// <summary>یک ردیف سفارش غذای پرسنلی (نام و واحد لحظه‌ی ثبت کپی می‌شوند).</summary>
    public class StaffMealOrderLine
    {
        public int Id { get; set; }

        public int StaffMealOrderId { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public string UnitTitle { get; set; } = string.Empty;

        public decimal Qty { get; set; }
    }

    public enum StaffMealOrderStatus
    {
        /// <summary>ردیف ساخته شد و POST به ERP در جریان است</summary>
        Pending = 1,

        /// <summary>حواله‌ی پیش‌نویس در ERP ثبت شد؛ شعبه می‌تواند سفارش تکمیلی بدهد</summary>
        Issued = 2,

        /// <summary>تایم‌اوت/۵xx حین POST: معلوم نیست حواله ثبت شده یا نه؛ سفارش تازه‌ی همان روز بسته (در ERP بررسی شود)</summary>
        Unknown = 3
    }
}
