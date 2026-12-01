using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Controllers
{
    public class LoginRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        /// <summary>"pricing" یا "branch"</summary>
        public string Module { get; set; } = string.Empty;
    }

    public class SwitchModuleRequest
    {
        public string Module { get; set; } = string.Empty;
    }

    /// <summary>
    /// احراز هویت مشترک هر دو ماژول (/api/auth). توکن هر نشست به یک ماژول بسته است.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly IAuthService _authService;

        public AuthController(IAuthService authService)
        {
            _authService = authService;
        }

        /// <summary>POST /api/auth/login {username, password, module} — رمز اشتباه 401؛ بدون دسترسی به ماژول 403؛ قفل موقت (۵ تلاش ناموفق) 429.</summary>
        [AllowAnonymous]
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest(new { message = "نام کاربری و رمز عبور الزامی است." });
            }

            var ip = HttpContext?.Connection.RemoteIpAddress?.ToString();
            var result = await _authService.LoginAsync(request.Username.Trim(), request.Password, (request.Module ?? "").Trim().ToLowerInvariant(), ip);
            return ToResponse(result);
        }

        /// <summary>
        /// GET /api/auth/branch-users — برای دراپ‌داون‌های ورود شعبه (بدون توکن).
        /// فقط شعبه و یوزرنیمِ پروفایل‌های فعال شعبه؛ هیچ تماسی با ERP و هیچ رمزگشایی‌ای انجام نمی‌شود.
        /// </summary>
        [AllowAnonymous]
        [HttpGet("branch-users")]
        public async Task<IActionResult> BranchUsers([FromServices] AppDbContext db, [FromServices] BranchDbContext branchDb)
        {
            var profiles = await branchDb.BranchProfiles.AsNoTracking()
                .Where(p => p.IsActive)
                .ToListAsync();
            var ids = profiles.Select(p => p.AppUserId).ToList();
            var usernames = await db.AppUsers.AsNoTracking()
                .Where(u => u.IsActive && ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Username);

            var byFacility = profiles
                .Where(p => usernames.ContainsKey(p.AppUserId))
                .GroupBy(p => p.FacilityId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // همه‌ی شعبه‌های تنظیمات (بدون انبار مرکزی) همیشه در فهرست هستند، حتی بدون کاربر؛
            // به‌اضافه‌ی هر شعبه‌ی دیگری که پروفایل فعال دارد (مثل «ادمین کل» با شناسه‌ی ۰)
            var configured = NSSemroonBranchApp.Domain.Entities.Facility.All
                .Where(f => f.Id != NSSemroonBranchApp.Domain.Entities.FacilityIds.CentralWarehouse || byFacility.ContainsKey(f.Id))
                .Select(f => new { f.Id, f.Name })
                .ToList();
            var extra = byFacility.Keys.Where(id => configured.All(c => c.Id != id))
                .Select(id => new { Id = id, Name = AuthService.FacilityDisplayName(byFacility[id][0]) });

            var facilities = configured.Concat(extra)
                .Select(f => new
                {
                    facilityId = f.Id,
                    facilityName = f.Name,
                    usernames = byFacility.TryGetValue(f.Id, out var list)
                        ? list.Select(p => usernames[p.AppUserId]).OrderBy(n => n, StringComparer.Ordinal).ToList()
                        : new List<string>()
                })
                .OrderBy(f => f.facilityId == 0 ? 1 : 0).ThenBy(f => f.facilityName, StringComparer.Ordinal)
                .ToList();

            return Ok(facilities);
        }

        [SessionAuthorize]
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            var token = CurrentUserAccessor.ReadBearer(Request);
            if (token != null) await _authService.LogoutAsync(token);
            return Ok(new { ok = true });
        }

        /// <summary>GET /api/auth/me — وابسته به ماژول نشست (نقش همان ماژول، و برای شعبه: شعبه‌ی کاربر).</summary>
        [SessionAuthorize]
        [HttpGet("me")]
        public async Task<IActionResult> Me()
        {
            var token = CurrentUserAccessor.ReadBearer(Request)!;
            var d = await _authService.DescribeSessionAsync(token);
            if (d == null) return Unauthorized(new { message = "نشست شما منقضی شده است. دوباره وارد شوید." });
            return Ok(new
            {
                userId = d.UserId,
                username = d.Username,
                displayName = d.DisplayName,
                module = d.Module,
                modules = d.Modules,
                role = d.Role,
                facilityId = d.FacilityId,
                facilityName = d.FacilityName,
                impersonated = d.Impersonated,
                canManageUsers = d.CanManageUsers,
                canEditReceipts = d.CanEditReceipts,
                canUseConsumptionVariance = d.CanUseConsumptionVariance
            });
        }

        /// <summary>POST /api/auth/switch-module {module} — توکن تازه برای ماژول دیگر و باطل شدن توکن فعلی.</summary>
        [SessionAuthorize]
        [HttpPost("switch-module")]
        public async Task<IActionResult> SwitchModule([FromBody] SwitchModuleRequest request)
        {
            var token = CurrentUserAccessor.ReadBearer(Request)!;
            var result = await _authService.SwitchModuleAsync(token, (request?.Module ?? "").Trim().ToLowerInvariant());
            return ToResponse(result);
        }

        private IActionResult ToResponse(LoginResult result)
        {
            if (!result.Success)
            {
                var body = new { message = result.ErrorMessage };
                return result.Status switch
                {
                    400 => BadRequest(body),
                    403 => StatusCode(StatusCodes.Status403Forbidden, body),
                    429 => StatusCode(StatusCodes.Status429TooManyRequests, body),
                    _ => Unauthorized(body)
                };
            }

            return Ok(new
            {
                token = result.Token,
                module = result.Module,
                modules = result.Modules,
                username = result.Username,
                displayName = result.DisplayName,
                role = result.Role,
                facilityId = result.FacilityId,
                facilityName = result.FacilityName,
                redirect = result.Redirect
            });
        }
    }
}
