using NSSemroonBranchApp.Infrastructure.Auth;
using System.Text.Json;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// نمایش موجودی زنده‌ی شعبه‌ی کاربر لاگین‌شده (از ERP).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    public class InventoryController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IErpClientFactory _erpClientFactory;

        public InventoryController(ICurrentUserService currentUserService, IErpClientFactory erpClientFactory)
        {
            _currentUserService = currentUserService;
            _erpClientFactory = erpClientFactory;
        }

        /// <summary>
        /// GET /api/Inventory/live
        /// لیست کامل کالاهای موجودی شعبه (با شناسه، نام، واحد، مقدار فعلی).
        /// </summary>
        [HttpGet("live")]
        public async Task<IActionResult> GetLive()
        {
            var authHeader = Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer "))
            {
                return Unauthorized(new { message = "توکن ورود لازم است." });
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();
            var user = await _currentUserService.GetCurrentUserAsync(token);

            if (user == null)
            {
                return Unauthorized(new { message = "توکن نامعتبر است." });
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            // همه‌ی صفحه‌ها (قبلاً فقط صفحه‌ی اول ۲۰۰۰تایی)
            var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erpClient, user.FacilityId);
            var rows = read.Rows;
            if (!read.Complete)
            {
                // بدنه‌ی پاسخ آرایه است و شکلش عوض نمی‌شود؛ ناقص بودن فهرست در هدر اعلام می‌شود
                // (متن فارسی URL-encoded، چون مقدار هدر باید ASCII باشد)
                Response.Headers["X-Erp-List-Incomplete"] = "true";
                Response.Headers["X-Erp-Warning"] = Uri.EscapeDataString(ErpPagedReader.IncompleteWarning);
            }

            var items = new List<object>();

            foreach (var el in rows)
            {
                int itemId = 0;
                string itemName = "";
                int unitId = 0;
                string unitTitle = "";
                decimal onHandQty = 0;

                if (el.TryGetProperty("productFeatureApplicabilityId", out var idProp))
                {
                    itemId = idProp.GetInt32();
                }
                if (el.TryGetProperty("productTitle", out var nameProp))
                {
                    itemName = nameProp.GetString() ?? "";
                }
                if (el.TryGetProperty("unitId", out var unitIdProp))
                {
                    unitId = unitIdProp.GetInt32();
                }
                if (el.TryGetProperty("unitTitle", out var unitTitleProp))
                {
                    unitTitle = unitTitleProp.GetString() ?? "";
                }
                if (el.TryGetProperty("onHandQty", out var qtyProp))
                {
                    onHandQty = qtyProp.GetDecimal();
                }

                items.Add(new
                {
                    itemId = itemId,
                    itemName = itemName,
                    unitId = unitId,
                    unitTitle = unitTitle,
                    onHandQty = onHandQty
                });
            }

            return Ok(items);
        }
    }
}