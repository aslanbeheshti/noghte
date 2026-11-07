using Microsoft.AspNetCore.Authorization;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Controllers
{
    /// <summary>
    /// کنترلر آزمایشی برای تست اتصال به دیتابیس.
    /// بعداً می‌توان حذف کرد یا برای مانیتورینگ نگه داشت.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [AllowAnonymous]
    public class HealthCheckController : ControllerBase
    {
        private readonly BranchDbContext _db;

        public HealthCheckController(BranchDbContext db)
        {
            _db = db;
        }

        /// <summary>
        /// GET /api/HealthCheck
        /// چک می‌کند که آیا اتصال به دیتابیس برقرار است یا نه.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Get()
        {
            // بدون توکن: هیچ داده‌ای جز وضعیت اتصال برنمی‌گردد (تعداد کاربران عمداً حذف شد)
            var canConnect = await _db.Database.CanConnectAsync();

            return Ok(new
            {
                status = "ok",
                databaseConnected = canConnect,
                serverTime = NSShemroonPricingApp.Application.Common.TehranTime.Now()
            });
        }
    }
}