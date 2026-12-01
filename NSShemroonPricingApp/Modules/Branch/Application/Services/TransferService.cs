using System.Text.Json;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// فرایند ۲: لیست حواله‌های انتقال ناتمام (دریافتنی) و تأیید دریافت آن‌ها.
    /// ✅ دریافت کامل (بدون ویرایش مقدار): POST /receipts/transfer-from/{id} → نتیجه شناسه‌ی عددی رسید است.
    /// ✅ دریافت با مقدار ویرایش‌شده (جزئی): POST /receipts با purpose=4 («انتقال») → نتیجه، برخلاف
    ///    مسیر بالا، شماره‌ی سند (رشته) است نه شناسه‌ی عددی؛ برای پیدا کردن شناسه (لازم برای مرحله‌ی
    ///    تأیید)، از GET /receipts?RelatedToInventoryTransactionId={issuanceId} استفاده می‌شود.
    /// در هر دو حالت، بعد از ساخت رسید، باید PUT /receipts/{id}/status/accept صدا زده شود، وگرنه
    /// رسید در وضعیت «موقت» می‌ماند و حواله همچنان «ناتمام» باقی می‌ماند.
    /// </summary>
    public partial class TransferService : ITransferService
    {
        private const int ReceiptPurposeTransfer = 4; // ✅ تایید‌شده روی ERP واقعی (/enums/RECEIPT-PURPOSE-TYPE)

        private readonly IErpClientFactory _erpClientFactory;
        private readonly ILogger<TransferService> _logger;
        private readonly BranchDbContext? _db;
        private readonly IFacilityErpCredentialResolver? _credentialResolver;

        public TransferService(IErpClientFactory erpClientFactory, ILogger<TransferService> logger,
            BranchDbContext? db = null, IFacilityErpCredentialResolver? credentialResolver = null)
        {
            _erpClientFactory = erpClientFactory;
            _logger = logger;
            _db = db;
            _credentialResolver = credentialResolver;
        }

        public async Task<List<IncomingTransferDto>> GetIncomingPendingTransfersAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            List<IncomingTransferDto> summaries;
            try
            {
                summaries = await ReadIncomingPendingSummariesAsync(erpClient);
            }
            catch (Exception ex)
            {
                // قبلاً فهرست خالی برمی‌گشت و صفحه «حواله‌ی ناتمامی نیست» نشان می‌داد؛ حالا خطا به کنترلر می‌رسد
                // تا پیام خطا نمایش داده شود (فهرست خالی/ناقصِ بی‌دلیل، حواله‌ی جامانده را پنهان می‌کرد).
                _logger.LogError(ex, "خطا در گرفتن لیست حواله‌های ناتمام (کاربر {Username}، شعبه {FacilityId})", user.Username, user.FacilityId);
                throw;
            }

            var result = new List<IncomingTransferDto>();
            var allAccess = HasAllDestinationAccess(user);

            foreach (var summary in summaries)
            {
                // فیلتر مقصد پیش از GET جزئیات: حساب ERP کاربر ممکن است چند انبار را ببیند؛ حواله‌ای که خلاصه‌اش
                // مقصدِ معلوم و غیرمجاز دارد (شعبه‌ی دیگر) کنار گذاشته می‌شود و جزئیاتش هم خوانده نمی‌شود.
                if (!allAccess && summary.DestinationFacilityId.HasValue && !CanSeeDestination(user, summary.DestinationFacilityId))
                    continue;

                // اگر گرفتن جزئیات یک حواله‌ی خاص خطا بده (مثلاً پاسخ غیرمنتظره‌ی ERP)، فقط همون یکی رو
                // با اطلاعات خلاصه (که از قبل داریم) نشون بده، به‌جای اینکه کل لیست با خطای ۵۰۰ از بین بره.
                IncomingTransferDto row;
                try
                {
                    var detailJson = await erpClient.GetAsync("issuances/" + summary.IssuanceId.ToString() + "?IncludeItems=true");
                    var detail = ParseIssuanceDetail(detailJson);
                    row = detail ?? summary;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "خطا در گرفتن جزئیات حواله‌ی شماره {IssuanceId} — فقط اطلاعات خلاصه نشان داده می‌شود.", summary.IssuanceId);
                    row = summary;
                }

                // مقصد نهایی: از جزئیات، وگرنه از خلاصه (عنوان مقصد هم همین‌طور).
                if (!row.DestinationFacilityId.HasValue && summary.DestinationFacilityId.HasValue)
                    row.DestinationFacilityId = summary.DestinationFacilityId;
                if (string.IsNullOrWhiteSpace(row.DestinationFacilityTitle) && !string.IsNullOrWhiteSpace(summary.DestinationFacilityTitle))
                    row.DestinationFacilityTitle = summary.DestinationFacilityTitle;

                // تصمیم نهایی با مقصد جزئیات (برای ردیف‌هایی که خلاصه‌شان مقصد نداشت)؛ مقصد نامعلوم = نمایش داده نمی‌شود.
                if (!allAccess && !CanSeeDestination(user, row.DestinationFacilityId))
                {
                    if (!row.DestinationFacilityId.HasValue)
                        _logger.LogWarning("مقصد حواله‌ی ناتمام {IssuanceId} از ERP معلوم نشد؛ برای کاربر {Username} (شعبه {FacilityId}) نمایش داده نمی‌شود.",
                            summary.IssuanceId, user.Username, user.FacilityId);
                    continue;
                }

                result.Add(row);
            }

            await AttachIncomingDraftsAsync(user, result);
            return result;
        }

        /// <summary>
        /// تعداد حواله‌های ناتمام دریافتنی: همان فهرست GetIncomingPendingTransfersAsync، بدون GET جزئیات هر حواله
        /// (برای کاشی داشبورد). فقط GET. خطای ERP، رد درخواست (succeeded=false) یا فهرست ناقص استثنا می‌دهد
        /// (ErpIncompleteListException)، نه ۰ — وگرنه داشبورد «۰ حواله» را موفق نشان می‌داد و ۵ دقیقه کش می‌کرد.
        /// </summary>
        public async Task<int> CountIncomingPendingTransfersAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var summaries = await ReadIncomingPendingSummariesAsync(erpClient);
            if (HasAllDestinationAccess(user)) return summaries.Count;

            // شمارش بدون GET جزئیات: فقط حواله‌هایی که مقصدشان برای کاربر مجاز است. مقصد نامعلوم شمرده نمی‌شود (با هشدار).
            var unknown = summaries.Count(s => !s.DestinationFacilityId.HasValue);
            if (unknown > 0)
                _logger.LogWarning("{Count} حواله‌ی ناتمام در خلاصه‌ی ERP مقصد نداشت و در شمارش کاربر {Username} (شعبه {FacilityId}) حساب نشد.",
                    unknown, user.Username, user.FacilityId);
            return summaries.Count(s => CanSeeDestination(user, s.DestinationFacilityId));
        }

        /// <summary>ادمین کل با دسترسی همه‌ی شعب: همه‌ی حواله‌ها را مثل قبل می‌بیند (حتی بدون مقصد معلوم).</summary>
        private static bool HasAllDestinationAccess(CurrentUserInfo user)
            => user.Role == Domain.Entities.BranchRoles.SuperAdmin && user.HasAllFacilityAccess;

        /// <summary>
        /// آیا کاربر حواله‌ای با این مقصد را می‌بیند؟ کاربر شعبه فقط مقصد = انبار خودش؛ ادمین محدود فقط شعب مجازش
        /// (CanAccessFacility)؛ ادمین کل همه. مقصد نامعلوم برای غیر ادمین کل = دیده نمی‌شود.
        /// </summary>
        internal static bool CanSeeDestination(CurrentUserInfo user, int? destinationFacilityId)
            => HasAllDestinationAccess(user)
               || (destinationFacilityId.HasValue && destinationFacilityId.Value > 0 && user.CanAccessFacility(destinationFacilityId.Value));

        internal const string IncomingPendingPath = "issuances?SortDirection=2&SortPropertyName=Id&incompleteTransfer=true";

        /// <summary>
        /// خلاصه‌ی حواله‌های ناتمام، همه‌ی صفحه‌ها (قبلاً فقط ۵۰ حواله‌ی اول؛ حواله‌ی ناتمام بعدی دیده نمی‌شد و دریافت نمی‌شد).
        /// </summary>
        private async Task<List<IncomingTransferDto>> ReadIncomingPendingSummariesAsync(IErpClient erpClient)
        {
            var read = await ErpPagedReader.ReadAllAsync(
                erpClient,
                IncomingPendingPath,
                ErpPagedReader.KeyOf("id"),
                new ErpPagedReader.Options { ThrowOnFailure = false });
            if (!read.Complete)
            {
                // فهرست ناقص (رد ERP / پاسخ بدشکل / سقف صفحه) کامل فرض نمی‌شود: نه شمارش داشبورد و نه صفحه‌ی
                // حواله‌ها نباید بخشی از فهرست را به‌جای کل آن نشان دهند (حواله‌ی جامانده پنهان می‌ماند).
                _logger.LogWarning("فهرست حواله‌های ناتمام ERP کامل خوانده نشد ({Reason})؛ {Count} حواله تا این‌جا خوانده شده بود.",
                    read.IncompleteReason, read.Rows.Count);
                throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            }
            return read.Rows.Select(MapIssuanceElement).ToList();
        }

        /// <summary>
        /// پیام فارسی خطای خواندن حواله‌های ناتمام (کاشی داشبورد و صفحه‌ی حواله‌ها). متن خطاهای شبکه (که ممکن است
        /// آدرس سرور ERP را داشته باشد) نشان داده نمی‌شود؛ فقط پیام خود ERP یا دلیل ناقص بودن فهرست.
        /// </summary>
        public static string IncomingFailureMessage(Exception ex)
        {
            string detail;
            if (ex is ErpIncompleteListException || ex is ErpRequestFailedException || ex is Infrastructure.ErpClient.ErpException)
                detail = ex.Message;
            else if (ex is JsonException)
                detail = "پاسخ ERP قابل خواندن نبود.";
            else
                detail = "ERP در دسترس نیست. کمی بعد دوباره تلاش کنید.";
            return "حواله‌ها از ERP خوانده نشد: " + detail;
        }

        public Task<ReceiveTransferResultDto> ReceiveTransferAsync(CurrentUserInfo user, int issuanceId, ReceiveTransferRequest request)
        {
            var isFullReceive = request.Items == null || request.Items.Count == 0;

            // «ثبت اصلاحات رسید» برای این شعبه خاموش است → دریافت با اقلام ویرایش‌شده رد می‌شود، قبل از هر تماس ERP.
            // ادمین کل و نشست «ورود به‌جای کاربر» همیشه مجازند. دریافت کامل (items خالی/null) دست‌نخورده است.
            if (!isFullReceive && !Domain.Entities.BranchRoles.MayEditReceipts(user.Role, user.ImpersonatorUserId != null, user.CanEditReceipts))
            {
                _logger.LogWarning("کاربر {Username} (شعبه {FacilityId}) دریافت با اصلاحات حواله‌ی {IssuanceId} را فرستاد ولی ثبت اصلاحات رسید برایش غیرفعال است — رد شد.",
                    user.Username, user.FacilityId, issuanceId);
                throw new ReceiptCorrectionsDisabledException();
            }

            if (!isFullReceive && user.Role != BranchRoles.SuperAdmin)
                throw new ReceiptDraftException(409, "receipt_draft_required", "مقادیر اصلاح‌شده را به‌صورت پیش‌نویس برای ادمین ذخیره کنید.");

            return WithReceiptLockAsync(issuanceId, async () =>
            {
                if (_db != null)
                {
                    var draft = await _db.TransferReceiptDrafts.AsNoTracking().Where(row => row.IssuanceId == issuanceId)
                        .Select(row => new { row.DestinationFacilityId, row.ApprovedAtUtc, row.ReceiptReferenceNo }).SingleOrDefaultAsync();
                    if (draft != null)
                    {
                        if (!CanSeeDestination(user, draft.DestinationFacilityId)) throw new TransferAccessDeniedException();
                        if (draft.ApprovedAtUtc.HasValue) return ReceiptSuccess(draft.ReceiptReferenceNo);
                        throw ReceiptDraftPending();
                    }
                }
                return await ReceiveDirectAsync(user, issuanceId, request, isFullReceive);
            });
        }

        private async Task<ReceiveTransferResultDto> ReceiveDirectAsync(CurrentUserInfo user, int issuanceId,
            ReceiveTransferRequest request, bool isFullReceive)
        {

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            // گارد امنیتی: کاربر شعبه فقط حواله‌ای را دریافت می‌کند که مقصدش انبار خود اوست (حدس زدن شناسه‌ی
            // حواله‌ی شعبه‌ی دیگر نباید رسید بسازد). قبل از هر POST/PUT؛ خطای خواندن به کنترلر می‌رسد (۵۰۲).
            IncomingTransferDto? issuanceDetail = null;
            if (user.Role != Domain.Entities.BranchRoles.SuperAdmin)
            {
                var guardJson = await erpClient.GetAsync("issuances/" + issuanceId.ToString());
                issuanceDetail = ParseIssuanceDetail(guardJson);
                if (issuanceDetail == null || issuanceDetail.DestinationFacilityId == null || issuanceDetail.DestinationFacilityId.Value != user.FacilityId)
                {
                    _logger.LogWarning("کاربر {Username} (شعبه {FacilityId}) تلاش کرد حواله‌ی {IssuanceId} با مقصد {Destination} را دریافت کند — رد شد.",
                        user.Username, user.FacilityId, issuanceId, issuanceDetail?.DestinationFacilityId);
                    throw new TransferAccessDeniedException();
                }
            }

            return await ReceiveCoreAsync(erpClient, user, issuanceId, request, isFullReceive, issuanceDetail);
        }

        /// <summary>
        /// یک نوشتن ERP (POST/PUT رسید). تایم‌اوت/قطع شبکه/۵۰۲-۵۰۴ = نتیجه نامعلوم → ErpWriteOutcomeUnknownException
        /// (کنترلر: ۵۰۴ erp_write_unknown). تکرار امن است چون قبل از ساخت، رسید موجودِ همین حواله پیدا و فقط تأیید می‌شود.
        /// </summary>
        private async Task<string> WriteAsync(Func<Task<string>> write, int issuanceId)
        {
            try
            {
                return await write();
            }
            catch (Exception ex) when (IssuanceGuards.IsWriteOutcomeUnknown(ex))
            {
                _logger.LogWarning(ex, "نتیجه‌ی ثبت/تأیید رسید حواله‌ی {IssuanceId} در ERP نامعلوم است.", issuanceId);
                throw new ErpWriteOutcomeUnknownException(ReceiveWriteUnknownMessage, ex);
            }
        }

        public const string ReceiveWriteUnknownMessage =
            "پاسخ ERP دیر رسید و معلوم نیست رسید ثبت/تأیید شده یا نه. لطفاً در ERP بررسی کنید و در صورت نیاز دوباره «ثبت دریافت» را بزنید؛ تکرار امن است و رسید تکراری ساخته نمی‌شود (رسید موجود همین حواله فقط تأیید می‌شود).";

        private async Task<ReceiveTransferResultDto> ReceiveCoreAsync(IErpClient erpClient, CurrentUserInfo user, int issuanceId,
            ReceiveTransferRequest request, bool isFullReceive, IncomingTransferDto? prefetchedIssuance)
        {
            // اگر رسیدی از قبل برای همین حواله ساخته شده (مثلاً چون تلاش قبلی در مرحله‌ی تأیید نهایی
            // شکست خورده و رسید در وضعیت «موقت» باقی مانده)، دوباره تلاش برای ساخت رسید جدید نمی‌کنیم
            // (ERP آن را با خطای «این حواله قبلاً رسید شده است» رد می‌کند) — همان رسید موجود را تأیید می‌کنیم.
            int? receiptId = await FindReceiptIdByTransactionAsync(erpClient, issuanceId);

            if (receiptId != null)
            {
                // نیازی به ساخت رسید نیست؛ مستقیم به مرحله‌ی تأیید نهایی می‌رویم.
            }
            else if (isFullReceive)
            {
                var createResponse = await WriteAsync(() => erpClient.PostAsync("receipts/transfer-from/" + issuanceId.ToString()), issuanceId);

                receiptId = ExtractIntResult(createResponse);

                if (receiptId == null)
                {
                    var erpError = ExtractErpErrorMessage(createResponse);
                    return new ReceiveTransferResultDto { Success = false, Message = erpError ?? "خطای ناشناخته در ساخت رسید." };
                }
            }
            else
            {
                // اگر گارد کاربر شعبه جزئیات حواله را خوانده، دوباره GET نمی‌شود
                var issuanceDetail = prefetchedIssuance
                    ?? ParseIssuanceDetail(await erpClient.GetAsync("issuances/" + issuanceId.ToString()));

                if (issuanceDetail == null)
                {
                    return new ReceiveTransferResultDto { Success = false, Message = "حواله‌ی مبدا پیدا نشد." };
                }

                var destinationFacilityId = issuanceDetail.DestinationFacilityId ?? user.FacilityId;

                var createResponse = await CreateEditedReceiptAsync(erpClient, issuanceId,
                    issuanceDetail.SourceFacilityId, destinationFacilityId, request.Items!);

                // این مسیر برخلاف بالا، به‌جای شناسه‌ی عددی، شماره‌ی سند (رشته) برمی‌گرداند.
                var errorMsg = ExtractErpErrorMessage(createResponse);
                if (errorMsg != null)
                {
                    return new ReceiveTransferResultDto { Success = false, Message = errorMsg };
                }

                receiptId = await FindReceiptIdByTransactionAsync(erpClient, issuanceId);

                if (receiptId == null)
                {
                    return new ReceiveTransferResultDto
                    {
                        Success = false,
                        Message = "رسید ساخته شد ولی پیدا کردن شناسه‌ی آن برای تأیید نهایی ناموفق بود؛ لطفاً دستی در ERP بررسی کنید."
                    };
                }
            }

            // قدم تأیید نهایی (برای هر دو مسیر لازم است — بدون این قدم، حواله همچنان «ناتمام» می‌ماند)
            var acceptPath = "receipts/" + receiptId.Value.ToString() + "/status/accept";
            var acceptResponse = await WriteAsync(() => erpClient.PutAsync(acceptPath, new { description = (string?)null }), issuanceId);
            var referenceNo = await TryGetReceiptReferenceNoAsync(erpClient, receiptId.Value);

            var acceptErrorMsg = ExtractErpErrorMessage(acceptResponse);
            if (acceptErrorMsg != null)
            {
                return new ReceiveTransferResultDto
                {
                    Success = false,
                    Message = "رسید ثبت شد ولی تأیید نهایی آن ناموفق بود و همچنان «موقت» باقی مانده: " + acceptErrorMsg,
                    ReceiptReferenceNo = referenceNo ?? receiptId.Value.ToString()
                };
            }

            return new ReceiveTransferResultDto
            {
                Success = true,
                Message = "رسید با موفقیت ثبت و تأیید شد.",
                ReceiptReferenceNo = referenceNo ?? receiptId.Value.ToString()
            };
        }

        private Task<string> CreateEditedReceiptAsync(IErpClient erpClient, int issuanceId, int sourceFacilityId,
            int destinationFacilityId, IEnumerable<ReceiveTransferItemInput> items)
        {
            var body = new
            {
                description = "",
                facilityId = destinationFacilityId,
                date = NSShemroonPricingApp.Application.Common.TehranTime.Now().ToString("yyyy-MM-ddTHH:mm:ss"),
                items = items.Select(item => new
                {
                    productFeatureApplicabilityId = item.ItemId,
                    qty = item.Qty,
                    unitId = item.UnitId
                }).ToList(),
                purpose = ReceiptPurposeTransfer,
                supplier = 0,
                sourceFacilityId,
                relatedToInventoryTransactionId = issuanceId
            };
            return WriteAsync(() => erpClient.PostAsync("receipts", body), issuanceId);
        }

        public async Task<List<ConfirmedReceiptDto>> GetConfirmedReceiptsAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            var result = new List<ConfirmedReceiptDto>();

            string json;
            try
            {
                json = await erpClient.GetAsync(
                    "receipts?FacilityId=" + user.FacilityId.ToString() +
                    "&Purpose=" + ReceiptPurposeTransfer.ToString() +
                    "&Status=2&IncludeItems=true&PageSize=50&PageNo=1&SortDirection=2&SortPropertyName=Id");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "خطا در گرفتن لیست رسیدهای تأییدشده (کاربر {Username}، شعبه {FacilityId})", user.Username, user.FacilityId);
                return result;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "پاسخ ERP برای رسیدهای تأییدشده قابل‌پارس نبود (کاربر {Username})", user.Username);
                return result;
            }

            using (doc)
            {
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object) return result;
                if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return result;
                if (!resultEl.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array) return result;

                foreach (var el in itemsEl.EnumerateArray())
                {
                    try
                    {
                        var receipt = ParseConfirmedReceiptElement(el);
                        // مثل حواله‌های دریافتنی: اگر ERP رسید انبار دیگری را هم برگرداند، کاربر شعبه نمی‌بیندش
                        if (receipt.DestinationFacilityId != null && !HasAllDestinationAccess(user) &&
                            !CanSeeDestination(user, receipt.DestinationFacilityId))
                            continue;
                        // ERP عنوان انبار نداد: از تنظیمات شعب، وگرنه شعبه‌ی خود کاربر (فیلتر FacilityId همین درخواست)
                        if (string.IsNullOrWhiteSpace(receipt.DestinationFacilityTitle))
                            receipt.DestinationFacilityTitle =
                                Domain.Entities.Facility.All.FirstOrDefault(f => f.Id == (receipt.DestinationFacilityId ?? user.FacilityId))?.Name
                                ?? user.FacilityName ?? "";
                        result.Add(receipt);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "خطا در پارس یک رسید تأییدشده — همون یکی رد شد، بقیه‌ی لیست ادامه دارد.");
                    }
                }
            }

            await AttachConfirmedDraftsAsync(user, result);
            return result;
        }

        private static ConfirmedReceiptDto ParseConfirmedReceiptElement(JsonElement el)
        {
            var dto = new ConfirmedReceiptDto();

            if (el.TryGetProperty("id", out var idProp)) dto.ReceiptId = idProp.GetInt32();
            if (el.TryGetProperty("referenceNo", out var refProp)) dto.ReferenceNo = refProp.GetString() ?? "";
            if (el.TryGetProperty("occuredOn", out var dateProp)) dto.OccuredOn = dateProp.GetDateTime();
            if (el.TryGetProperty("statusName", out var statusProp)) dto.StatusName = statusProp.GetString() ?? "";

            // مقصد = انبار خود رسید
            if (el.TryGetProperty("facilityId", out var facProp) && facProp.ValueKind == JsonValueKind.Number) dto.DestinationFacilityId = facProp.GetInt32();
            if (el.TryGetProperty("facilityTitle", out var facTitleProp) && facTitleProp.ValueKind == JsonValueKind.String) dto.DestinationFacilityTitle = facTitleProp.GetString() ?? "";

            if (el.TryGetProperty("relatedToInventoryTransaction", out var relEl) &&
                relEl.ValueKind == JsonValueKind.Object &&
                relEl.TryGetProperty("facilityTitle", out var srcTitleProp))
            {
                dto.SourceFacilityTitle = srcTitleProp.GetString() ?? "";
            }

            if (el.TryGetProperty("items", out var lineItemsEl) && lineItemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var lineEl in lineItemsEl.EnumerateArray())
                {
                    var lineDto = new IncomingTransferItemDto();

                    if (lineEl.TryGetProperty("productFeatureApplicabilityId", out var pfaProp)) lineDto.ItemId = pfaProp.GetInt32();
                    if (lineEl.TryGetProperty("productFeatureApplicabilityTitle", out var titleProp)) lineDto.ItemName = titleProp.GetString() ?? "";
                    if (lineEl.TryGetProperty("qty", out var qtyProp) && qtyProp.ValueKind == JsonValueKind.Number) lineDto.Qty = qtyProp.GetDecimal();
                    if (lineEl.TryGetProperty("unitId", out var unitProp)) lineDto.UnitId = unitProp.GetInt32();
                    if (lineEl.TryGetProperty("unitTitle", out var unitTitleProp)) lineDto.UnitTitle = unitTitleProp.GetString() ?? "";

                    dto.Items.Add(lineDto);
                }
            }

            return dto;
        }

        private static async Task<int?> FindReceiptIdByTransactionAsync(Application.Interfaces.IErpClient erpClient, int issuanceId)
        {
            try
            {
                var json = await erpClient.GetAsync(
                    "receipts?RelatedToInventoryTransactionId=" + issuanceId.ToString() +
                    "&PageSize=5&PageNo=1&SortDirection=2&SortPropertyName=Id");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object) return null;
                if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return null;
                if (!resultEl.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array) return null;
                if (itemsEl.GetArrayLength() == 0) return null;

                var firstItem = itemsEl[0];
                if (firstItem.TryGetProperty("id", out var idProp))
                {
                    return idProp.GetInt32();
                }
            }
            catch
            {
            }

            return null;
        }

        private static async Task<string?> TryGetReceiptReferenceNoAsync(Application.Interfaces.IErpClient erpClient, int receiptId)
        {
            try
            {
                var json = await erpClient.GetAsync("receipts/" + receiptId.ToString());
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == JsonValueKind.Object &&
                    resultEl.TryGetProperty("referenceNo", out var refProp))
                {
                    return refProp.GetString();
                }
            }
            catch
            {
            }

            return null;
        }

        private static int? ExtractIntResult(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == JsonValueKind.Number)
                {
                    return resultEl.GetInt32();
                }
            }
            catch
            {
            }

            return null;
        }

        private static string? ExtractErpErrorMessage(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("succeeded", out var succeededProp) &&
                    succeededProp.ValueKind == JsonValueKind.False &&
                    root.TryGetProperty("error", out var errorEl) &&
                    errorEl.ValueKind == JsonValueKind.Object &&
                    errorEl.TryGetProperty("message", out var msgProp))
                {
                    return msgProp.GetString();
                }
            }
            catch
            {
            }

            return null;
        }

        private static IncomingTransferDto? ParseIssuanceDetail(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return null;

            return MapIssuanceElement(resultEl);
        }

        private static IncomingTransferDto MapIssuanceElement(JsonElement el)
        {
            var dto = new IncomingTransferDto();

            if (el.TryGetProperty("id", out var idProp)) dto.IssuanceId = idProp.GetInt32();
            if (el.TryGetProperty("referenceNo", out var refProp)) dto.ReferenceNo = refProp.GetString() ?? "";
            if (el.TryGetProperty("occuredOn", out var dateProp)) dto.OccuredOn = dateProp.GetDateTime();
            if (el.TryGetProperty("facilityId", out var facProp)) dto.SourceFacilityId = facProp.GetInt32();
            if (el.TryGetProperty("facilityTitle", out var facTitleProp)) dto.SourceFacilityTitle = facTitleProp.GetString() ?? "";

            if (el.TryGetProperty("destinationFacilityId", out var destProp) && destProp.ValueKind == JsonValueKind.Number)
            {
                dto.DestinationFacilityId = destProp.GetInt32();
            }
            if (el.TryGetProperty("destinationFacilityTitle", out var destTitleProp))
            {
                dto.DestinationFacilityTitle = destTitleProp.GetString() ?? "";
            }

            if (el.TryGetProperty("items", out var lineItemsEl) && lineItemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var lineEl in lineItemsEl.EnumerateArray())
                {
                    var lineDto = new IncomingTransferItemDto();

                    if (lineEl.TryGetProperty("productFeatureApplicabilityId", out var pfaProp)) lineDto.ItemId = pfaProp.GetInt32();
                    if (lineEl.TryGetProperty("productFeatureApplicabilityTitle", out var titleProp)) lineDto.ItemName = titleProp.GetString() ?? "";
                    if (lineEl.TryGetProperty("qty", out var qtyProp) && qtyProp.ValueKind == JsonValueKind.Number) lineDto.Qty = qtyProp.GetDecimal();
                    if (lineEl.TryGetProperty("unitId", out var unitProp)) lineDto.UnitId = unitProp.GetInt32();
                    if (lineEl.TryGetProperty("unitTitle", out var unitTitleProp)) lineDto.UnitTitle = unitTitleProp.GetString() ?? "";

                    dto.Items.Add(lineDto);
                }
            }

            return dto;
        }
    }

    /// <summary>کاربر شعبه حواله‌ای را دریافت می‌کند که مقصدش انبار خودش نیست (یا مقصدش معلوم نیست) → ۴۰۳.</summary>
    public class TransferAccessDeniedException : Exception
    {
        public const string DefaultMessage = "این حواله مقصدش انبار شعبه‌ی شما نیست؛ فقط حواله‌های ارسالی به شعبه‌ی خودتان را می‌توانید دریافت کنید.";

        public TransferAccessDeniedException() : base(DefaultMessage) { }
    }

    /// <summary>«ثبت اصلاحات رسید» برای شعبه‌ی کاربر خاموش است و درخواست دریافت اقلام ویرایش‌شده دارد → ۴۰۳.</summary>
    public class ReceiptCorrectionsDisabledException : Exception
    {
        public const string DefaultMessage = "ثبت اصلاحات رسید برای این شعبه غیرفعال است";

        public ReceiptCorrectionsDisabledException() : base(DefaultMessage) { }
    }
}
