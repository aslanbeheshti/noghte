using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// «تأیید نهایی فاکتورها» (Admin و Finance): جدول شعبه × ماه شمسی، تأیید و لغو تأیید.
    /// داشبورد شعبه («فروش در برابر مواد ارسالی از مرکز») فقط ماه‌های تأییدشده را نشان می‌دهد.
    /// </summary>
    [ApiController]
    [Route("api/invoice-period-approvals")]
    [RoleAuthorize(Roles.Admin, Roles.Finance)]
    public class InvoicePeriodApprovalsController : ControllerBase
    {
        private readonly IInvoicePeriodApprovalService _svc;

        public InvoicePeriodApprovalsController(IInvoicePeriodApprovalService svc)
        {
            _svc = svc;
        }

        /// <summary>GET /api/invoice-period-approvals?year=1405 — همه‌ی شعب × ۱۲ ماه سال شمسی.</summary>
        [HttpGet]
        public async Task<IActionResult> Grid([FromQuery] int? year, CancellationToken ct)
            => Ok(await _svc.GridAsync(year, TehranTime.Today(), ct));

        /// <summary>POST /api/invoice-period-approvals/approve {branchId, year, month}</summary>
        [HttpPost("approve")]
        public async Task<IActionResult> Approve([FromBody] InvoicePeriodApprovalRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            var err = await _svc.ApproveAsync(request ?? new InvoicePeriodApprovalRequest(), user.Username, TehranTime.Today(), ct);
            return err is { } e ? StatusCode(e.Status, new { message = e.Message }) : Ok(new { approved = true });
        }

        /// <summary>POST /api/invoice-period-approvals/withdraw {branchId, year, month} — لغو تأیید.</summary>
        [HttpPost("withdraw")]
        public async Task<IActionResult> Withdraw([FromBody] InvoicePeriodApprovalRequest? request, CancellationToken ct)
        {
            var user = CurrentUserAccessor.Get(HttpContext);
            var err = await _svc.WithdrawAsync(request ?? new InvoicePeriodApprovalRequest(), user.Username, TehranTime.Today(), ct);
            return err is { } e ? StatusCode(e.Status, new { message = e.Message }) : Ok(new { approved = false });
        }
    }
}
