using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// قرارداد فرایند ۲: لیست حواله‌های انتقال ناتمام (دریافتنی) و تأیید دریافت آن‌ها.
    /// </summary>
    public interface ITransferService
    {
        Task<List<IncomingTransferDto>> GetIncomingPendingTransfersAsync(CurrentUserInfo user);

        /// <summary>تعداد حواله‌های ناتمام دریافتنی (فقط فهرست، بدون جزئیات هر حواله)؛ خطای ERP پرتاب می‌شود.</summary>
        Task<int> CountIncomingPendingTransfersAsync(CurrentUserInfo user);

        Task<ReceiveTransferResultDto> ReceiveTransferAsync(CurrentUserInfo user, int issuanceId, ReceiveTransferRequest request);

        Task<List<ConfirmedReceiptDto>> GetConfirmedReceiptsAsync(CurrentUserInfo user);

        Task<TransferReceiptDraftDto> SaveReceiptDraftAsync(CurrentUserInfo user, int issuanceId, ReceiveTransferRequest request)
            => throw new NotSupportedException();
        Task<List<TransferReceiptDraftDto>> GetPendingReceiptDraftsAsync(CurrentUserInfo user)
            => throw new NotSupportedException();
        Task<ReceiveTransferResultDto> ApproveReceiptDraftAsync(CurrentUserInfo user, int issuanceId)
            => throw new NotSupportedException();
    }
}
