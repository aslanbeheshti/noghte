using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// فرایند ۲: لیست حواله‌های انتقال ناتمام (دریافتنی) و تأیید دریافت آن‌ها.
    /// مشاهده‌ی لیست برای همه‌ی کاربران لاگین‌شده آزاد است؛ ثبت/اصلاح دریافت برای SuperAdmin و کاربر شعبه
    /// (کاربر شعبه فقط حواله‌های مقصد انبار خودش).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    public class TransferController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly ITransferService _transferService;

        public TransferController(ICurrentUserService currentUserService, ITransferService transferService)
        {
            _currentUserService = currentUserService;
            _transferService = transferService;
        }

        [HttpGet("incoming")]
        public async Task<IActionResult> GetIncoming()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            }

            // پاسخ موفق همان آرایه‌ی حواله‌هاست؛ خطای ERP یا فهرست ناقص → ۵۰۲ با پیام (صفحه آن را نمایش می‌دهد)،
            // به‌جای فهرست خالی/ناقص که «حواله‌ی ناتمامی نیست» به نظر می‌رسید.
            try
            {
                var result = await _transferService.GetIncomingPendingTransfersAsync(user);
                return Ok(result);
            }
            // فقط خطای خواندن ERP → ۵۰۲؛ خطاهای دیگر (دیتابیس، باگ، لغو درخواست) به هندلر سراسری می‌رسند
            catch (Exception ex) when (NSSemroonBranchApp.Application.Services.MrpPreconditions.IsErpReadFailure(ex))
            {
                return StatusCode(StatusCodes.Status502BadGateway,
                    new { message = NSSemroonBranchApp.Application.Services.TransferService.IncomingFailureMessage(ex), code = "erp_unavailable" });
            }
        }

        /// <summary>
        /// GET /api/Transfer/confirmed
        /// لیست رسیدهای دریافتی تأییدشده (نهایی‌شده در ERP) — فقط مشاهده، برای همه‌ی کاربران.
        /// </summary>
        [HttpGet("confirmed")]
        public async Task<IActionResult> GetConfirmed()
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            }

            var result = await _transferService.GetConfirmedReceiptsAsync(user);
            return Ok(result);
        }

        /// <summary>
        /// POST /api/Transfer/{issuanceId}/receive — ثبت و تأیید رسید دریافتی (کامل یا با مقدار ویرایش‌شده).
        /// کاربر شعبه: فقط حواله‌هایی که مقصدشان انبار خود اوست (سرویس قبل از هر نوشتن ERP بررسی می‌کند)؛
        /// ادمین کل: مثل قبل. هر دو با اعتبار ERP خودشان.
        /// </summary>
        [BranchAuthorize(BranchRoles.Branch, BranchRoles.SuperAdmin)]
        [HttpPost("{issuanceId}/receive")]
        public async Task<IActionResult> Receive(int issuanceId, [FromBody] ReceiveTransferRequest request)
        {
            var user = await GetUserFromTokenAsync();
            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر یا موجود نیست." });
            }

            if (user.Role != BranchRoles.SuperAdmin && user.Role != BranchRoles.Branch)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "به ثبت دریافتی دسترسی ندارید." });
            }

            // بدون اعتبار ERP هیچ تماسی گرفته نمی‌شود (همان پیام MRP)
            if (string.IsNullOrWhiteSpace(user.ErpUsername) || string.IsNullOrEmpty(user.ErpPasswordDecrypted))
            {
                return BadRequest(new { message = NSSemroonBranchApp.Application.Services.MrpPreconditions.NoErpCredentialsMessage, code = "no_erp_credentials" });
            }

            try
            {
                var result = await _transferService.ReceiveTransferAsync(user, issuanceId, request ?? new ReceiveTransferRequest());
                return Ok(result);
            }
            catch (NSSemroonBranchApp.Application.Services.TransferAccessDeniedException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message, code = "forbidden_facility" });
            }
            catch (NSSemroonBranchApp.Application.Services.ReceiptCorrectionsDisabledException ex)
            {
                // «ثبت اصلاحات رسید» برای این شعبه خاموش است (بدون هیچ تماس ERP)
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message, code = "receipt_corrections_disabled" });
            }
            catch (NSSemroonBranchApp.Application.Services.ErpWriteOutcomeUnknownException ex)
            {
                // تایم‌اوت/۵xx حین POST یا PUT: نتیجه نامعلوم → ۵۰۴ erp_write_unknown (همان پاسخ MRP)
                return MrpController.ErpWriteUnknown(ex, null);
            }
            // خطای خواندن ERP (مثلاً در بررسی مقصد حواله) → ۵۰۲، همان نگاشت GetIncoming
            catch (Exception ex) when (NSSemroonBranchApp.Application.Services.MrpPreconditions.IsErpReadFailure(ex))
            {
                return StatusCode(StatusCodes.Status502BadGateway,
                    new { message = NSSemroonBranchApp.Application.Services.TransferService.IncomingFailureMessage(ex), code = "erp_unavailable" });
            }
        }

        private async Task<CurrentUserInfo?> GetUserFromTokenAsync()
        {
            var authHeader = Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer "))
            {
                return null;
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();
            return await _currentUserService.GetCurrentUserAsync(token);
        }
    }
}