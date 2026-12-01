namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>یک کالای لیست سفارش شعبه (یا یک کالای فعال انبار مرکزی در ویرایشگر لیست).</summary>
    public class BranchOrderItemDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        /// <summary>گروه کالا (categoryId/categoryTitle از ERP)؛ null = نامشخص</summary>
        public int? CategoryId { get; set; }
        public string? CategoryTitle { get; set; }
        /// <summary>نوع کالا (ProductType در ERP) و عنوانش؛ null = نامشخص</summary>
        public int? ProductType { get; set; }
        public string? ProductTypeTitle { get; set; }
        /// <summary>ستاره‌دار (اولویت نمایش) برای همین شعبه؛ PinOrder = ترتیب بین ستاره‌دارها (۰ = اول)، null برای بقیه</summary>
        public bool IsPinned { get; set; }
        public int? PinOrder { get; set; }
    }

    /// <summary>
    /// کاربر شعبه: فهرست کامل و مرتب کالاهای ستاره‌دار. همین کالاها به همین ترتیب ستاره‌دار می‌شوند و بقیه‌ی لیست شعبه ستاره‌نخورده.
    /// هم برای زدن/برداشتن ستاره و هم برای جابه‌جایی (▲/▼) همین یک درخواست فرستاده می‌شود.
    /// </summary>
    public class SaveBranchOrderItemPinsRequest
    {
        public int FacilityId { get; set; }
        public List<int> PinnedItemIds { get; set; } = new();
    }

    public class BranchOrderItemListDto
    {
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        /// <summary>true = همین درخواست لیست را برای اولین بار از انبار ERP شعبه پر کرد</summary>
        public bool SeededNow { get; set; }
        public List<BranchOrderItemDto> Items { get; set; } = new();
        /// <summary>
        /// «لات سایز» (افزوده‌ی ۲۰۲۶-۱۱-۰۹): itemId → لات، فقط برای کالاهای این لیست که لات دارند؛ مقدار سفارش فقط مضرب آن.
        /// نبودن کالا = بدون محدودیت. (جدا از BranchOrderItemDto تا شکل ردیف‌ها عوض نشود.)
        /// </summary>
        public Dictionary<int, decimal> LotSizes { get; set; } = new();
    }

    public class CentralItemsDto
    {
        public int CentralFacilityId { get; set; }
        /// <summary>
        /// افزوده‌ی ۲۰۲۶-۱۱-۰۴ (فقط central-order-items پرش می‌کند): true = خواندن ERP کامل نبود (گروه/نوع بعضی کالاها خوانده نشد)؛
        /// صفحه هشدار نشان می‌دهد.
        /// </summary>
        public bool Partial { get; set; }
        public List<BranchOrderItemDto> Items { get; set; } = new();
        /// <summary>«لات سایز» (افزوده‌ی ۲۰۲۶-۱۱-۰۹): itemId → لات برای کالاهای همین فهرست که لات دارند (مثل BranchOrderItemListDto.LotSizes).</summary>
        public Dictionary<int, decimal> LotSizes { get; set; } = new();
    }

    /// <summary>ادمین کل: افزودن کالا (از کالاهای فعال انبار مرکزی) به لیست یک شعبه یا حذف از آن.</summary>
    public class AdjustBranchOrderItemsRequest
    {
        public int FacilityId { get; set; }
        public List<int> AddItemIds { get; set; } = new();
        public List<int> RemoveItemIds { get; set; } = new();
    }

    public class SaveBranchOrderLineRequest
    {
        public int ItemId { get; set; }
        /// <summary>«مقدار سفارش»: مقدار نهایی، گردشده به لات سایز کالا</summary>
        public decimal Qty { get; set; }
        /// <summary>
        /// اختیاری (افزوده‌ی ۲۰۲۶-۱۱-۱۰): «مقدار سفارش شعبه»، مقدار واردشده پیش از گرد شدن. اگر فرستاده شود Qty باید دقیقاً
        /// RoundUp(RequestedQty, لات) باشد (وگرنه ۴۰۰ qty_mismatch)؛ نبودنش (کلاینت قدیمی) = برابر Qty.
        /// </summary>
        public decimal? RequestedQty { get; set; }
    }

    /// <summary>ثبت موقت: OrderId خالی = سفارش تازه؛ وگرنه ویرایش همان پیش‌نویس. RequiredDate الزامی.</summary>
    public class SaveBranchOrderRequest
    {
        public int FacilityId { get; set; }
        public int? OrderId { get; set; }
        public DateOnly? RequiredDate { get; set; }
        public List<SaveBranchOrderLineRequest> Lines { get; set; } = new();
        /// <summary>
        /// اختیاری (افزوده‌ی ۲۰۲۶-۱۱-۰۴): «central» = «سفارش از انبار مرکزی» (ردیف‌ها با کالاهای فعال انبار مرکزی سنجیده می‌شوند)؛
        /// خالی/هر مقدار دیگر = سفارش عادی. فقط هنگام ساختن سفارش (OrderId خالی) اثر دارد؛ ویرایش، نوع خود سفارش را نگه می‌دارد.
        /// </summary>
        public string? Source { get; set; }
    }

    public class BranchOrderLineDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public int UnitId { get; set; }
        public string UnitTitle { get; set; } = string.Empty;
        /// <summary>«مقدار سفارش»: مقدار نهایی (گردشده به لات)؛ حواله همین است</summary>
        public decimal Qty { get; set; }
        /// <summary>«مقدار سفارش شعبه» (افزوده‌ی ۲۰۲۶-۱۱-۱۰): مقدار واردشده‌ی شعبه؛ ردیف‌های قدیمی = Qty</summary>
        public decimal RequestedQty { get; set; }
    }

    /// <summary>جزئیات خطای qty_mismatch (افزوده‌ی ۲۰۲۶-۱۱-۱۰): ردیفی که Qty آن با گرد شدن RequestedQty به لات نمی‌خواند.</summary>
    public class QtyMismatchDto
    {
        public int ItemId { get; set; }
        public string ItemName { get; set; } = string.Empty;
        public decimal RequestedQty { get; set; }
        public decimal Qty { get; set; }
        public decimal ExpectedQty { get; set; }
        /// <summary>null = کالا لات ندارد</summary>
        public decimal? LotSize { get; set; }
    }

    public class BranchOrderDto
    {
        public int Id { get; set; }
        public int FacilityId { get; set; }
        public string FacilityName { get; set; } = string.Empty;
        public DateOnly RequiredDate { get; set; }
        /// <summary>Draft / Approved / Sent</summary>
        public string Status { get; set; } = string.Empty;
        public string StatusTitle { get; set; } = string.Empty;
        public string? ErpReferenceNo { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? SentAt { get; set; }
        /// <summary>«list» = سفارش عادی؛ «central» = سفارش از انبار مرکزی (افزوده‌ی ۲۰۲۶-۱۱-۰۴)</summary>
        public string Source { get; set; } = "list";
        public int LineCount { get; set; }
        public decimal TotalQty { get; set; }
        public List<BranchOrderLineDto> Lines { get; set; } = new();
        /// <summary>«لات سایز» (افزوده‌ی ۲۰۲۶-۱۱-۰۹): itemId → لات برای کالاهای ردیف‌های همین سفارش که لات دارند.</summary>
        public Dictionary<int, decimal> LotSizes { get; set; } = new();
    }

    public class BranchOrderActionResultDto
    {
        public string Message { get; set; } = string.Empty;
        public BranchOrderDto Order { get; set; } = new();
        /// <summary>
        /// افزوده‌ی ۲۰۲۶-۱۱-۰۴: فقط بعد از ارسال سفارش از انبار مرکزی = تعداد کالاهایی که به لیست اصلی شعبه اضافه یا دوباره فعال شدند؛
        /// بقیه‌ی پاسخ‌ها 0.
        /// </summary>
        public int AddedToListCount { get; set; }
    }
}
