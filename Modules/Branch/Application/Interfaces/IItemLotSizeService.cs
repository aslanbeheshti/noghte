using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>«لات سایز کالاها» (ادمین کل): کاتالوگ فقط‌خواندنی ERP + لات هر کالا، ویرایش تکی، خروجی و ورود اکسل.</summary>
    public interface IItemLotSizeService
    {
        Task<ItemLotSizeCatalogDto> GetCatalogAsync(CurrentUserInfo user, bool refresh = false);
        Task<SetItemLotSizeResultDto> SetAsync(CurrentUserInfo user, SetItemLotSizeRequest request);
        Task<byte[]> ExportAsync(CurrentUserInfo user);
        Task<ItemLotSizeImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream);
    }
}
