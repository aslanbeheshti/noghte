using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// مرحله‌ی ۱ فرایند ۱: تصحیح موجودی.
    /// نیاز به Token معتبر دارد (هدر Authorization: Bearer {token}).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [BranchAuthorize]
    public class InventoryCorrectionController : ControllerBase
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly IInventoryCorrectionService _correctionService;

        public InventoryCorrectionController(
            ICurrentUserService currentUserService,
            IInventoryCorrectionService correctionService)
        {
            _currentUserService = currentUserService;
            _correctionService = correctionService;
        }

        /// <summary>
        /// POST /api/InventoryCorrection/run
        /// هدر لازم: Authorization: Bearer {token}
        /// </summary>
        [HttpPost("run")]
        public async Task<IActionResult> Run([FromBody] RunInventoryCorrectionRequest request)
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
                return Unauthorized(new { message = "توکن نامعتبر یا منقضی‌شده است." });
            }

            var result = await _correctionService.RunAsync(user, request);

            return Ok(result);
        }
    }
}