using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Users;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace NSShemroonPricingApp.Controllers
{
    /// <summary>
    /// صفحه‌ی مشترک کاربران هر دو ماژول (/users.html) — جایگزین /api/users قیمت‌گذاری و /api/branch/UserManagement.
    /// دسترسی: UserAdminAuthorize (مدیر قیمت‌گذاری یا ادمین کل با دسترسی همه‌ی شعب، از نشست هر ماژول، نه «به‌جای کاربر»).
    /// هر بخش endpoint جدا دارد تا اجازه‌ی همان ماژول بررسی شود: حساب، قیمت‌گذاری، شعبه، ورود به‌جای کاربر.
    /// رمز ERP فقط نوشتنی است و هرگز برگردانده نمی‌شود.
    /// </summary>
    [ApiController]
    [Route("api/admin/users")]
    [UserAdminAuthorize]
    public class AdminUsersController : ControllerBase
    {
        private readonly UserAdminService _service;

        public AdminUsersController(UserAdminService service)
        {
            _service = service;
        }

        private UserAdminCaller Caller()
        {
            var me = CurrentUserAccessor.Get(HttpContext);
            return new UserAdminCaller(me.UserId, me.Module, CurrentUserAccessor.ReadBearer(Request), UserAdminAuthorizeAttribute.Rights(HttpContext));
        }

        private IActionResult ToResponse(UserAdminResult r)
            => r.Ok ? Ok(new { message = r.Message, user = r.Data }) : StatusCode(r.Status, new { message = r.Message });

        /// <summary>GET /api/admin/users — کاربران، اجازه‌های فراخوان، شعب و نقش‌ها</summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var c = Caller();
            return Ok(new
            {
                me = new
                {
                    userId = c.UserId,
                    module = c.Module,
                    canManagePricing = c.Rights.CanManagePricing,
                    canManageBranch = c.Rights.CanManageBranch,
                    canImpersonate = c.Module == AppModules.Branch
                },
                pricingRoles = Roles.All,
                facilities = UserAdminService.FacilityOptions(),
                users = await _service.ListAsync()
            });
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateAdminUserRequest request)
            => ToResponse(await _service.CreateAsync(Caller(), request));

        [HttpPut("{id:int}/account")]
        public async Task<IActionResult> UpdateAccount(int id, [FromBody] UpdateAccountRequest request)
            => ToResponse(await _service.UpdateAccountAsync(Caller(), id, request));

        [HttpPut("{id:int}/pricing")]
        public async Task<IActionResult> SetPricing(int id, [FromBody] PricingAccessRequest request)
            => ToResponse(await _service.SetPricingAsync(Caller(), id, request));

        [HttpPut("{id:int}/branch")]
        public async Task<IActionResult> SetBranch(int id, [FromBody] BranchAccessRequest request)
            => ToResponse(await _service.SetBranchAsync(Caller(), id, request));

        /// <summary>POST /api/admin/users/{id}/impersonate — فقط از نشست شعبه؛ پاسخ مثل قبل برای Session.startImpersonation</summary>
        [HttpPost("{id:int}/impersonate")]
        public async Task<IActionResult> Impersonate(int id)
        {
            var r = await _service.ImpersonateAsync(Caller(), id);
            return r.Ok ? Ok(r.Data) : StatusCode(r.Status, new { message = r.Message });
        }
    }
}
