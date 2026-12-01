using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// سفارش‌گذاری شعبه: لیست کالای هر شعبه (پر شدن یک‌باره از انبار ERP شعبه، بعد فقط ویرایش ادمین کل)،
    /// ثبت موقت سفارش، تأیید و برگشت به پیش‌نویس (ادمین کل) و ارسال به ERP به‌صورت یک حواله‌ی انتقال پیش‌نویس.
    /// خطاهای قابل نمایش = BranchOrderException (وضعیت HTTP + کد + پیام فارسی)؛ خطای خواندن ERP همان استثناهای
    /// MrpPreconditions.IsErpReadFailure؛ تایم‌اوت حین POST = ErpWriteOutcomeUnknownException.
    /// </summary>
    public interface IBranchOrderService
    {
        Task<BranchOrderItemListDto> GetItemListAsync(CurrentUserInfo user, int facilityId);

        Task<CentralItemsDto> GetCentralItemsAsync(CurrentUserInfo user, int facilityId);

        /// <summary>«سفارش از انبار مرکزی»: کالاهای فعال انبار مرکزی که در لیست فعال شعبه نیستند (دسترسی مثل GetItemListAsync؛ بدون موجودی).</summary>
        Task<CentralItemsDto> GetCentralOrderItemsAsync(CurrentUserInfo user, int facilityId);

        Task<BranchOrderItemListDto> AdjustItemListAsync(CurrentUserInfo user, AdjustBranchOrderItemsRequest request);

        /// <summary>ستاره‌دارها و ترتیبشان برای یک شعبه (فقط کاربر همان شعبه؛ ادمین کل ۴۰۳؛ کالای خارج از لیست فعال ۴۰۰).</summary>
        Task<BranchOrderItemListDto> SavePinsAsync(CurrentUserInfo user, SaveBranchOrderItemPinsRequest request);

        Task<List<BranchOrderDto>> ListOrdersAsync(CurrentUserInfo user, int facilityId);

        Task<BranchOrderDto> GetOrderAsync(CurrentUserInfo user, int orderId);

        Task<BranchOrderActionResultDto> SaveDraftAsync(CurrentUserInfo user, SaveBranchOrderRequest request);

        Task<BranchOrderActionResultDto> ApproveAsync(CurrentUserInfo user, int orderId);

        Task<BranchOrderActionResultDto> ReturnToDraftAsync(CurrentUserInfo user, int orderId);

        Task<BranchOrderActionResultDto> SendAsync(CurrentUserInfo user, int orderId, bool dryGoods = false);
    }
}
