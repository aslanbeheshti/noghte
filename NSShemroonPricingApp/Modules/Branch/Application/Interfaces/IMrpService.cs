using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد اجرای MRP (فرایند ۳، بخش دوم): مقایسه‌ی موجودی زنده با Safety Stock،
    /// ذخیره‌ی پیش‌نویس، و در یک قدم جدا، صدور حواله.
    /// </summary>
    public interface IMrpService
    {
        /// <summary>کالاهای انبار شعبه‌ی کاربر از ERP (همه‌ی صفحه‌ها) + Safety ذخیره‌شده؛ کالای Safety‌دار خارج از لیست ERP با InErp=false.</summary>
        Task<MrpItemsResultDto> GetItemsAsync(CurrentUserInfo user);

        Task<MrpRunResultDto> RunAsync(CurrentUserInfo user, DateOnly workingDate);

        Task<IssueMrpResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false);

        Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId);
    }
}