namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// یک قلم در «لیست کالای سفارش» یک شعبه. لیست یک‌بار از کالاهای انبار ERP همان شعبه پر می‌شود؛
    /// بعد از آن فقط ادمین کل آن را (از کالاهای فعال انبار مرکزی) کم و زیاد می‌کند.
    /// </summary>
    public class BranchOrderItemListEntry
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public string UnitTitle { get; set; } = string.Empty;

        public DateTime AddedAt { get; set; } = DateTime.UtcNow;

        /// <summary>کاربری که قلم را اضافه کرد (پر شدن اولیه = کاربری که اولین بار صفحه را باز کرد)</summary>
        public int? AddedByUserId { get; set; }

        /// <summary>
        /// false = ادمین کل حذفش کرده. ردیف نگه داشته می‌شود (مثل SafetyStockItem) تا «پر شدن اولیه» فقط یک بار
        /// اتفاق بیفتد، حتی اگر همه‌ی اقلام حذف شوند؛ افزودن دوباره همان ردیف را فعال می‌کند.
        /// </summary>
        public bool IsActive { get; set; } = true;

        // ---- مشخصات کالا از ERP برای فیلتر «نوع کالا» و «گروه کالا» (افزوده‌ی ۲۰۲۶-۱۰-۲۱، همه nullable) ----

        /// <summary>گروه کالا: categoryId ردیف inventory-items</summary>
        public int? CategoryId { get; set; }

        /// <summary>عنوان گروه کالا: categoryTitle ردیف inventory-items</summary>
        public string? CategoryTitle { get; set; }

        /// <summary>کد نوع کالا (ProductType در ERP: ۱ خام، ۲ واسط/نیمه‌آماده، ۳ نهایی، ...)</summary>
        public int? ProductType { get; set; }

        /// <summary>عنوان نوع کالا (از ERP اگر بود، وگرنه برچسب پیش‌فرض)</summary>
        public string? ProductTypeTitle { get; set; }

        /// <summary>
        /// زمان پر شدن کامل مشخصات از ERP؛ null = هنوز پر نشده (ردیف‌های قبل از این افزوده یا خواندن ناموفق)
        /// و GetItemListAsync یک‌بار پرش می‌کند. کالایی که در ERP گروه/نوع ندارد با همین علامت دوباره خوانده نمی‌شود.
        /// </summary>
        public DateTime? MetaFetchedAt { get; set; }

        // ---- «ستاره‌دار / اولویت نمایش» (افزوده‌ی ۲۰۲۶-۱۰-۲۱؛ per facility، فقط کاربر همان شعبه تغییر می‌دهد) ----

        /// <summary>true = کالا ستاره‌دار است و بالای جدول سفارش، به ترتیب PinOrder، نمایش داده می‌شود</summary>
        public bool IsPinned { get; set; }

        /// <summary>ترتیب نمایش ستاره‌دارها (۰ = اول)؛ null برای ستاره‌نخورده‌ها</summary>
        public int? PinOrder { get; set; }
    }

    /// <summary>
    /// سفارش یک شعبه از انبار مرکزی: پیش‌نویس (ثبت موقت) → تأیید ادمین کل → ارسال به ERP
    /// (یک حواله‌ی انتقال پیش‌نویس، purpose=7، از انبار مرکزی به همین شعبه).
    /// </summary>
    public class BranchOrder
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        /// <summary>تاریخ نیاز؛ تاریخ حواله‌ی ERP هم همین است</summary>
        public DateOnly RequiredDate { get; set; }

        public BranchOrderStatus Status { get; set; } = BranchOrderStatus.Draft;

        /// <summary>شماره‌ی سند حواله در ERP بعد از ارسال موفق؛ تا وقتی پر است ارسال دوباره رد می‌شود</summary>
        public string? ErpReferenceNo { get; set; }

        public int? CreatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public int? UpdatedByUserId { get; set; }

        public DateTime? UpdatedAt { get; set; }

        public int? ApprovedByUserId { get; set; }

        public DateTime? ApprovedAt { get; set; }

        public int? SentByUserId { get; set; }

        public DateTime? SentAt { get; set; }

        /// <summary>
        /// نوع سفارش (افزوده‌ی ۲۰۲۶-۱۱-۰۴): «list» = سفارش عادی از لیست کالای شعبه؛ «central» = «سفارش از انبار مرکزی»
        /// (کالاهای فعال انبار مرکزی که در لیست شعبه نیستند). هنگام ساختن سفارش ثابت می‌شود و بعد عوض نمی‌شود؛
        /// بعد از ارسال موفق سفارش central، کالاهایش به لیست اصلی شعبه اضافه می‌شوند. ردیف‌های قدیمی = list.
        /// </summary>
        public string Source { get; set; } = BranchOrderSources.List;

        public List<BranchOrderLine> Lines { get; set; } = new();
    }

    /// <summary>مقدارهای BranchOrder.Source</summary>
    public static class BranchOrderSources
    {
        /// <summary>سفارش عادی از لیست کالای شعبه</summary>
        public const string List = "list";

        /// <summary>سفارش از انبار مرکزی (اولین سفارش کالایی که در لیست شعبه نیست)</summary>
        public const string Central = "central";

        public static bool IsCentral(string? source) => string.Equals(source?.Trim(), Central, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>یک ردیف سفارش؛ نام و واحد کالا لحظه‌ی ثبت کپی می‌شوند تا ویرایش بعدی لیست، سفارش‌های قبلی را عوض نکند.</summary>
    public class BranchOrderLine
    {
        public int Id { get; set; }

        public int BranchOrderId { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        public string UnitTitle { get; set; } = string.Empty;

        /// <summary>«مقدار سفارش»: مقدار نهایی (گردشده به لات سایز)؛ تأیید، ارسال و حواله‌ی ERP همین را به کار می‌برند.</summary>
        public decimal Qty { get; set; }

        /// <summary>
        /// «مقدار سفارش شعبه» (افزوده‌ی ۲۰۲۶-۱۱-۱۰): مقداری که شعبه وارد کرد، پیش از گرد شدن به لات (۷ با لات ۵ → Qty ۱۰).
        /// فقط برای نمایش؛ null = ردیف‌های پیش از این افزوده (برابر Qty حساب می‌شود).
        /// </summary>
        public decimal? RequestedQty { get; set; }
    }

    public enum BranchOrderStatus
    {
        /// <summary>ثبت موقت؛ شعبه هنوز می‌تواند ویرایش کند</summary>
        Draft = 1,

        /// <summary>تأیید ادمین کل؛ فقط ادمین کل می‌تواند ارسال کند یا به پیش‌نویس برگرداند</summary>
        Approved = 2,

        /// <summary>حواله در ERP ثبت شد؛ قفل</summary>
        Sent = 3
    }
}
