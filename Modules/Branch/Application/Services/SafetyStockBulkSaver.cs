using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// ذخیره‌ی گروهی Safety Stock یک شعبه در یک تراکنش (یک SaveChanges):
    /// عدد ≥ ۰ = ثبت/به‌روزرسانی (ردیف غیرفعال دوباره فعال می‌شود)؛ null = پاک‌کردن (غیرفعال‌سازی، ردیف حذف نمی‌شود).
    /// هر ردیف نامعتبر (منفی، شناسه‌ی نامعتبر، تکراری) کل درخواست را رد می‌کند و چیزی ذخیره نمی‌شود.
    /// ردیف‌های تکراری قدیمی (یک کالا چند بار در یک شعبه) ۵۰۰ نمی‌دهند: یکی نگه داشته و بقیه غیرفعال می‌شوند؛
    /// درج هم‌زمان (نقض ایندکس یکتا) هم ConcurrentSaveException می‌شود.
    /// بررسی دسترسی به شعبه بر عهده‌ی فراخواننده است (FacilityScope + بررسی صریح در کنترلر).
    /// </summary>
    public static class SafetyStockBulkSaver
    {
        public const int MaxItems = 20000;
        public const decimal MaxQty = 999_999_999_999_999m; // decimal(18,3)

        /// <summary>پیام خطای ذخیره‌ی هم‌زمان (برخورد با ایندکس یکتای شعبه+کالا)</summary>
        public const string ConcurrentSaveMessage = "این کالا هم‌زمان ذخیره شد؛ دوباره تلاش کنید.";

        public sealed class ValidationException : Exception
        {
            public ValidationException(string message) : base(message) { }
        }

        /// <summary>دو درخواست هم‌زمان یک کالا را درج کردند و ایندکس یکتا یکی را رد کرد → 409 به‌جای 500.</summary>
        public sealed class ConcurrentSaveException : Exception
        {
            public ConcurrentSaveException(Exception inner) : base(ConcurrentSaveMessage, inner) { }
        }

        /// <summary>
        /// از چند ردیف یک (شعبه، کالا) فقط یکی را نگه می‌دارد: فعال مقدم، بعد آخرین UpdatedAt، بعد بزرگ‌ترین Id.
        /// بقیه‌ی ردیف‌های فعال در همین ذخیره غیرفعال می‌شوند تا خواندن‌ها (ToDictionary/Single) دیگر ۵۰۰ ندهند.
        /// برگشتی: ردیف منتخب، یا null اگر ردیفی نبود.
        /// </summary>
        public static SafetyStockItem? PickCanonical(IEnumerable<SafetyStockItem> rows, DateTime now)
        {
            var ordered = rows
                .OrderByDescending(r => r.IsActive)
                .ThenByDescending(r => r.UpdatedAt)
                .ThenByDescending(r => r.Id)
                .ToList();
            if (ordered.Count == 0) return null;
            foreach (var extra in ordered.Skip(1).Where(r => r.IsActive))
            {
                extra.IsActive = false;
                extra.UpdatedAt = now;
            }
            return ordered[0];
        }

        /// <summary>آیا خطای SaveChanges از نقض ایندکس یکتاست؟ (SQL Server 2601/2627، یا SQLite در تست‌ها)</summary>
        public static bool IsUniqueViolation(DbUpdateException ex)
        {
            for (Exception? e = ex.InnerException; e != null; e = e.InnerException)
            {
                if (e is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
                    return true;
                if (e.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>SaveChanges با تبدیل نقض ایندکس یکتا (درج هم‌زمان) به ConcurrentSaveException به‌جای ۵۰۰.</summary>
        public static async Task SaveOrConflictAsync(BranchDbContext db)
        {
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                throw new ConcurrentSaveException(ex);
            }
        }

        public static void Validate(SaveSafetyStockBulkRequest? request)
        {
            if (request == null || request.Items == null)
                throw new ValidationException("درخواست نامعتبر است.");
            if (request.FacilityId <= 0)
                throw new ValidationException(MrpPreconditions.NoFacilityMessage);
            if (request.Items.Count > MaxItems)
                throw new ValidationException("تعداد ردیف‌ها بیش از حد مجاز است.");

            var ids = new HashSet<int>();
            foreach (var it in request.Items)
            {
                if (it == null || it.ItemId <= 0)
                    throw new ValidationException("شناسه‌ی کالا نامعتبر است.");
                if (!ids.Add(it.ItemId))
                    throw new ValidationException("کالای " + it.ItemId + " بیش از یک بار در درخواست آمده است.");
                if (it.MinimumQty.HasValue && it.MinimumQty.Value < 0)
                    throw new ValidationException("مقدار Safety Stock نمی‌تواند منفی باشد (کالای " + Label(it) + ").");
                if (it.MinimumQty.HasValue && it.MinimumQty.Value > MaxQty)
                    throw new ValidationException("مقدار Safety Stock بیش از حد بزرگ است (کالای " + Label(it) + ").");
            }
        }

        public static async Task<SafetyStockBulkResultDto> SaveAsync(BranchDbContext db, SaveSafetyStockBulkRequest request, int? userId)
        {
            Validate(request);
            var items = request.Items!;
            var ids = items.Select(i => i.ItemId).ToList();

            // ToDictionary روی ردیف‌های تکراری قدیمی ۵۰۰ می‌داد؛ حالا گروه‌بندی و یک ردیف منتخب برای هر کالا
            var existing = (await db.SafetyStockItems
                .Where(s => s.FacilityId == request.FacilityId && ids.Contains(s.ItemId))
                .ToListAsync())
                .ToLookup(s => s.ItemId);

            int saved = 0, cleared = 0, unchanged = 0;
            var now = DateTime.UtcNow;

            foreach (var it in items)
            {
                var name = (it.ItemName ?? "").Trim();
                if (name.Length > 300) name = name.Substring(0, 300);
                var row = PickCanonical(existing[it.ItemId], now);

                if (!it.MinimumQty.HasValue)
                {
                    if (row != null && row.IsActive)
                    {
                        row.IsActive = false;
                        row.UpdatedAt = now;
                        cleared++;
                    }
                    else unchanged++;
                    continue;
                }

                var qty = decimal.Round(it.MinimumQty.Value, 3);
                if (row == null)
                {
                    db.SafetyStockItems.Add(new SafetyStockItem
                    {
                        FacilityId = request.FacilityId,
                        ItemId = it.ItemId,
                        ItemName = name,
                        MinimumQty = qty,
                        IsActive = true,
                        CreatedByUserId = userId,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    saved++;
                }
                else if (row.IsActive && row.MinimumQty == qty && (name.Length == 0 || row.ItemName == name))
                {
                    unchanged++;
                }
                else
                {
                    row.MinimumQty = qty;
                    if (name.Length > 0) row.ItemName = name;
                    row.IsActive = true;
                    row.UpdatedAt = now;
                    saved++;
                }
            }

            await SaveOrConflictAsync(db);

            var parts = new List<string>();
            if (saved > 0) parts.Add(saved + " قلم ذخیره شد");
            if (cleared > 0) parts.Add(cleared + " قلم پاک شد");
            return new SafetyStockBulkResultDto
            {
                SavedCount = saved,
                ClearedCount = cleared,
                UnchangedCount = unchanged,
                Message = parts.Count > 0 ? "Safety Stock: " + string.Join("، ", parts) + "." : "تغییری برای ذخیره نبود."
            };
        }

        private static string Label(SafetyStockBulkItem it)
            => string.IsNullOrWhiteSpace(it.ItemName) ? it.ItemId.ToString() : it.ItemName!.Trim();
    }
}
