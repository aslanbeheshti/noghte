using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// «سفارش غذای پرسنلی»: تقویم هفتگی غذا (ادمین کل تعیین می‌کند) و سفارش هر شعبه برای هر روز
    /// = یک حواله‌ی انتقال پیش‌نویس از انبار غذای پرسنلی (تنظیم قیمت‌گذاری StaffMealFacilityId) به همان شعبه.
    /// خطاهای قابل نمایش = BranchOrderException؛ خطای خواندن ERP همان MrpPreconditions.IsErpReadFailure؛
    /// نتیجه‌ی نامعلوم POST = ErpWriteOutcomeUnknownException.
    /// </summary>
    public interface IStaffMealService
    {
        /// <summary>هفته‌ای که start در آن است (شنبه تا جمعه)؛ null = هفته‌ی جاری (وقت تهران).</summary>
        Task<StaffMealWeekDto> GetWeekAsync(CurrentUserInfo user, DateOnly? start);

        /// <summary>کالاهای فعال انبار غذای پرسنلی (فقط ادمین کل).</summary>
        Task<StaffMealItemSearchDto> SearchItemsAsync(CurrentUserInfo user, string? q);

        /// <summary>افزودن یک غذا به یک روز (فقط ادمین کل؛ امروز یا بعد).</summary>
        Task<StaffMealDishDto> AddMenuItemAsync(CurrentUserInfo user, AddStaffMealMenuItemRequest request);

        /// <summary>حذف یک غذا از یک روز (فقط ادمین کل؛ سفارش‌های ثبت‌شده عوض نمی‌شوند).</summary>
        Task<StaffMealDishDto> RemoveMenuItemAsync(CurrentUserInfo user, int menuItemId);

        /// <summary>تکرار غذای یک هفته برای هفته‌های بعد تا هفته‌ی پایان (فقط ادمین کل؛ فقط روزهای خالی؛ بدون ERP).</summary>
        Task<RepeatWeekResult> RepeatWeekAsync(CurrentUserInfo user, RepeatWeekRequest request);

        /// <summary>سفارش کاربر شعبه برای یک روز (امروز یا بعد) = یک حواله‌ی پیش‌نویس در ERP؛ بعد از صدور، سفارش تکمیلی همان روز = حواله‌ی جدا (تا وقتی سفارش قبلی روشن نیست بسته).</summary>
        Task<StaffMealOrderResultDto> OrderAsync(CurrentUserInfo user, StaffMealOrderRequest request);

        /// <summary>ادمین کل: روشن کردن سفارش «در حال ثبت»/«نامشخص» بعد از بررسی ERP (issued با شماره، یا release).</summary>
        Task<StaffMealOrderResultDto> ResolveOrderAsync(CurrentUserInfo user, int orderId, ResolveStaffMealOrderRequest request);
    }
}
