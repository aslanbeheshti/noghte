using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>خطای سرویس برند و منو با کد HTTP (400، 404 یا 409) و پیام فارسی</summary>
    public sealed record BrandMenuError(int Status, string Message);

    // ---------- درخت برند → منو ----------

    public sealed class BrandTreeMenu
    {
        public int Id { get; set; }
        public int BrandId { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public int SortOrder { get; set; }
        /// <summary>سابقه‌ی تخصیص دارد → حذف نمی‌شود، فقط غیرفعال</summary>
        public bool HasHistory { get; set; }
        /// <summary>تعداد غذاهایی که امروز در این منو هستند</summary>
        public int CurrentDishes { get; set; }
    }

    public sealed class BrandTreeBrand
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public int SortOrder { get; set; }
        public bool HasHistory { get; set; }
        /// <summary>ردلاین فودکاست ٪ برند؛ null = ندارد</summary>
        public decimal? FoodCostRedlinePct { get; set; }
        public List<BrandTreeMenu> Menus { get; set; } = new();
    }

    public sealed class BrandSaveRequest
    {
        public string? Title { get; set; }
        public bool? IsActive { get; set; }
        public int? SortOrder { get; set; }
        /// <summary>ردلاین فودکاست ٪ (بیشتر از ۰ تا ۱۰۰، حداکثر ۲ رقم اعشار)؛ null = بدون تغییر (برای پاک کردن <see cref="ClearRedline"/>)</summary>
        [System.Text.Json.Serialization.JsonConverter(typeof(LenientRedlineConverter))]
        public decimal? FoodCostRedlinePct { get; set; }
        /// <summary>true = ردلاین پاک شود (برند بدون ردلاین)</summary>
        public bool? ClearRedline { get; set; }
    }

    /// <summary>
    /// عدد یا رشته‌ی عددی (ارقام فارسی هم) برای ردلاین؛ رشته‌ی خالی = null؛ مقدار نامعتبر (مثل «abc») → مقداری بیرون از بازه
    /// تا سرویس به جای خطای انگلیسی model binding پیام فارسی ۴۰۰ بدهد.
    /// </summary>
    public sealed class LenientRedlineConverter : System.Text.Json.Serialization.JsonConverter<decimal?>
    {
        public const decimal Invalid = -1m;

        public override decimal? Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case System.Text.Json.JsonTokenType.Null:
                    return null;
                case System.Text.Json.JsonTokenType.Number:
                    return reader.TryGetDecimal(out var n) ? n : Invalid;
                case System.Text.Json.JsonTokenType.String:
                    var s = (reader.GetString() ?? string.Empty).Trim();
                    if (s.Length == 0) return null;
                    var norm = new string(s.Select(c => c is >= '۰' and <= '۹' ? (char)('0' + (c - '۰')) : c is >= '٠' and <= '٩' ? (char)('0' + (c - '٠')) : c == '٫' ? '.' : c).ToArray());
                    // بدون جداکننده‌ی هزارگان: «3,2» یا «۳٬۲» نامعتبر است (نه ۳۲)
                    return decimal.TryParse(norm, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out var v) ? v : Invalid;
                default:
                    reader.Skip();
                    return Invalid;
            }
        }

        public override void Write(System.Text.Json.Utf8JsonWriter writer, decimal? value, System.Text.Json.JsonSerializerOptions options)
        {
            if (value == null) writer.WriteNullValue(); else writer.WriteNumberValue(value.Value);
        }
    }

    public sealed class MenuSaveRequest
    {
        /// <summary>فقط هنگام ساخت؛ منو بین برندها جابه‌جا نمی‌شود</summary>
        public int BrandId { get; set; }
        public string? Title { get; set; }
        public bool? IsActive { get; set; }
        public int? SortOrder { get; set; }
    }

    public sealed class MenuAssignRequest
    {
        public List<int>? PfaIds { get; set; }
        public int MenuId { get; set; }
        /// <summary>yyyy-MM-dd (تهران)؛ خالی = امروز</summary>
        public string? EffectiveFrom { get; set; }
    }

    public sealed class MenuAssignResult
    {
        /// <summary>غذاهایی که ردیف تخصیص گرفتند (تازه یا جایگزین هم‌تاریخ)</summary>
        public int Saved { get; set; }
        /// <summary>غذاهایی که در آن تاریخ همین منو را داشتند (بدون تغییر، بدون ردیف سابقه)</summary>
        public int Skipped { get; set; }
        /// <summary>غذاهایی که تخصیص بعدتری دارند؛ این تخصیص فقط تا روز قبل از آن اعمال می‌شود</summary>
        public List<string> Notes { get; set; } = new();
    }

    // ---------- غذاها و سابقه ----------

    public sealed class BrandMenuDish
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        /// <summary>به کالای سپیدز متصل (تأییدشده)</summary>
        public bool Linked { get; set; }
        public int? MenuId { get; set; }
        public string MenuTitle { get; set; } = string.Empty;
        public int? BrandId { get; set; }
        public string BrandTitle { get; set; } = string.Empty;
        /// <summary>تاریخ اعتبار تخصیص فعلی (yyyy-MM-dd)</summary>
        public string? EffectiveFrom { get; set; }
        public int HistoryCount { get; set; }
        /// <summary>منوی فعلی و برندش فعال‌اند (false = «منوی غیرفعال»)</summary>
        public bool MenuActive { get; set; } = true;
        /// <summary>سرور تخصیص را می‌پذیرد: محصول نهایی و در یک اجرای HIFO ذخیره‌شده</summary>
        public bool Assignable { get; set; }
        public string? NotAssignableReason { get; set; }
    }

    public sealed class MenuAssignmentHistoryRow
    {
        public int Id { get; set; }
        public int MenuId { get; set; }
        public string MenuTitle { get; set; } = string.Empty;
        public bool MenuActive { get; set; }
        public int BrandId { get; set; }
        public string BrandTitle { get; set; } = string.Empty;
        public string EffectiveFrom { get; set; } = string.Empty;
        /// <summary>آخرین روز اعتبار (روز قبل از تخصیص بعدی)؛ null = تا امروز</summary>
        public string? EffectiveTo { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    // ---------- گزارش ----------

    /// <summary>یک غذا در یک منو (یا «تخصیص‌نشده») در روزهایی از بازه که در آن منو بود</summary>
    public sealed class BrandMenuDishLine
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>HIFO واحد وزنی با مقدار (روزهای دارای HIFO)</summary>
        public decimal? HifoCost { get; set; }
        /// <summary>Σ مقدار × HIFO</summary>
        public decimal HifoCostTotal { get; set; }
        public decimal CoveredNet { get; set; }
        public decimal? FoodCostPct { get; set; }
        public bool Incomplete { get; set; }
        public string? Reason { get; set; }
        public int SalesDays { get; set; }
        public int CoveredDays { get; set; }
        /// <summary>اولین و آخرین روز فروش این غذا در همین منو (yyyy-MM-dd)</summary>
        public string FirstDay { get; set; } = string.Empty;
        public string LastDay { get; set; } = string.Empty;
        public List<string> Warnings { get; set; } = new();
    }

    /// <summary>گروه گزارش: برند، منو یا «تخصیص‌نشده». فودکاست ٪ = Σ بهای HIFO ÷ Σ فروش خالص پوشش‌دار × ۱۰۰ (وزنی با فروش).</summary>
    public sealed class BrandMenuGroup
    {
        /// <summary>brand / menu / unassigned</summary>
        public string Kind { get; set; } = string.Empty;
        public int? Id { get; set; }
        public int? BrandId { get; set; }
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public decimal NetSales { get; set; }
        /// <summary>فروش خالص روزهای دارای HIFO از غذاهای دارای فودکاست (مخرج فودکاست)</summary>
        public decimal CoveredNet { get; set; }
        public decimal HifoCostTotal { get; set; }
        public decimal? FoodCostPct { get; set; }
        /// <summary>ردلاین فودکاست ٪ برند (برای گروه برند و منوهایش)؛ null = ندارد</summary>
        public decimal? FoodCostRedlinePct { get; set; }
        /// <summary>غذاهای یکتا (یک غذای جابه‌جاشده بین دو منوی یک برند یک‌بار)</summary>
        public int DishCount { get; set; }
        /// <summary>غذاهای یکتایی که دست‌کم در یک بخش این گروه فودکاست ندارند</summary>
        public int DishesWithoutFc { get; set; }
        /// <summary>فروش خالصی که در فودکاست نیامده (پوشش)</summary>
        public decimal UncoveredNet { get; set; }
        public List<BrandMenuGroup>? Menus { get; set; }
        public List<BrandMenuDishLine>? Dishes { get; set; }
    }

    public sealed class BrandMenuReport
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        public List<BrandMenuGroup> Brands { get; set; } = new();
        public BrandMenuGroup Unassigned { get; set; } = new() { Kind = "unassigned", Title = HifoBrandMenuService.UnassignedTitle, Dishes = new() };
        /// <summary>جمع کل = برندها + «تخصیص‌نشده» = فروش خالص غذاهای متصل تب فودکاست</summary>
        public decimal TotalNetSales { get; set; }
        public decimal TotalCoveredNet { get; set; }
        public decimal TotalHifoCost { get; set; }
        public decimal? TotalFoodCostPct { get; set; }
        /// <summary>غذاهای یکتا در کل گزارش و غذاهای یکتای بدون فودکاست (در دست‌کم یک بخش)</summary>
        public int TotalDishCount { get; set; }
        public int TotalDishesWithoutFc { get; set; }
        /// <summary>جمع‌های تب «فودکاست ٪ (سپیدز)» برای همان بازه و شعبه (تطبیق)</summary>
        public decimal FcLinkedNetSales { get; set; }
        public decimal? FcTotalFoodCostPct { get; set; }
        public decimal UnlinkedNetSales { get; set; }
        public List<string> MissingDays { get; set; } = new();
        public List<string> HifoRuns { get; set; } = new();
        public List<FoodCostBranchOption> BranchOptions { get; set; } = new();
    }

    public interface IHifoBrandMenuService
    {
        Task<List<BrandTreeBrand>> GetTreeAsync(CancellationToken ct = default);
        Task<(HifoBrand? Brand, BrandMenuError? Error)> CreateBrandAsync(BrandSaveRequest r, string by, CancellationToken ct = default);
        Task<(HifoBrand? Brand, BrandMenuError? Error)> UpdateBrandAsync(int id, BrandSaveRequest r, string by, CancellationToken ct = default);
        Task<BrandMenuError?> DeleteBrandAsync(int id, CancellationToken ct = default);
        Task<(HifoMenu? Menu, BrandMenuError? Error)> CreateMenuAsync(MenuSaveRequest r, string by, CancellationToken ct = default);
        Task<(HifoMenu? Menu, BrandMenuError? Error)> UpdateMenuAsync(int id, MenuSaveRequest r, string by, CancellationToken ct = default);
        Task<BrandMenuError?> DeleteMenuAsync(int id, CancellationToken ct = default);
        Task<(int Created, string Message)> SeedFromSepidzAsync(string by, CancellationToken ct = default);
        Task<List<BrandMenuDish>> GetDishesAsync(CancellationToken ct = default);
        Task<List<MenuAssignmentHistoryRow>> GetHistoryAsync(int pfaId, CancellationToken ct = default);
        Task<(MenuAssignResult? Result, BrandMenuError? Error)> AssignAsync(MenuAssignRequest r, string by, CancellationToken ct = default);
        Task<(BrandMenuReport? Report, string? Error)> ReportAsync(FoodCostQuery q, CancellationToken ct = default);
    }

    /// <summary>
    /// تب «برند و منو» ماژول HIFO: تعریف برند و منو، تخصیص/جابه‌جایی غذا با تاریخ اعتبار، و فودکاست ٪ هر منو و برند
    /// از همان ردیف‌های غذا × روز <see cref="IHifoFoodCostService.GetDailyAsync"/> (یک منبع محاسبه). فقط دیتابیس اپ؛ ERP و سپیدز دست نمی‌خورند.
    /// </summary>
    public sealed class HifoBrandMenuService : IHifoBrandMenuService
    {
        public const string UnassignedTitle = "تخصیص‌نشده";
        public const string DefaultMenuTitle = "منوی اصلی";
        public const int MaxTitle = 200;
        public const int MaxAssignBatch = 1000;
        public const string MenuHasHistoryMessage = "این منو سابقه‌ی تخصیص غذا دارد و حذف نمی‌شود تا گزارش‌های گذشته تغییر نکنند؛ به جای حذف آن را غیرفعال کنید.";
        public const string BrandHasHistoryMessage = "منوهای این برند سابقه‌ی تخصیص غذا دارند و برند حذف نمی‌شود تا گزارش‌های گذشته تغییر نکنند؛ به جای حذف آن را غیرفعال کنید.";
        public const string ConcurrentMessage = "همزمان تغییر کرد؛ دوباره امتحان کنید.";
        public const string NotInRunReason = "در هیچ اجرای HIFO ذخیره‌شده‌ای نیست";
        public const string NotFinalReason = "محصول نهایی (غذا) نیست";

        private readonly AppDbContext _db;
        private readonly IHifoFoodCostService _fc;
        private readonly Func<DateOnly> _today;

        public HifoBrandMenuService(AppDbContext db, IHifoFoodCostService fc, Func<DateOnly>? today = null)
        {
            _db = db;
            _fc = fc;
            _today = today ?? TehranTime.Today;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        private static string CleanTitle(string? s) => string.Join(' ', (s ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        private static string Key(string s) => SepidzBranchMatcher.Normalize(s).ToLowerInvariant();

        private static BrandMenuError? CheckTitle(string title, string what)
        {
            if (title.Length == 0) return new BrandMenuError(400, "عنوان " + what + " را وارد کنید.");
            if (title.Length > MaxTitle) return new BrandMenuError(400, "عنوان " + what + " حداکثر " + MaxTitle + " نویسه است.");
            return null;
        }

        public const string RedlineRangeMessage = "ردلاین باید بین ۰ و ۱۰۰ باشد (بیشتر از ۰ و حداکثر ۱۰۰).";
        public const string RedlineDecimalsMessage = "ردلاین حداکثر ۲ رقم اعشار دارد.";

        /// <summary>ردلاین: بیشتر از ۰، حداکثر ۱۰۰، حداکثر ۲ رقم اعشار</summary>
        private static BrandMenuError? CheckRedline(decimal v)
        {
            if (v <= 0m || v > 100m) return new BrandMenuError(400, RedlineRangeMessage);
            if (decimal.Round(v, 2) != v) return new BrandMenuError(400, RedlineDecimalsMessage);
            return null;
        }

        /// <summary>
        /// ذخیره؛ نقض یکتایی یا کلید خارجی از تغییر همزمان (بین بررسی و نوشتن) → 409 با پیام فارسی به جای 500.
        /// </summary>
        private async Task<BrandMenuError?> SaveAsync(CancellationToken ct, string? message = null)
        {
            try
            {
                await _db.SaveChangesAsync(ct);
                return null;
            }
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
                return new BrandMenuError(409, message ?? ConcurrentMessage);
            }
        }

        // ======================= برند و منو =======================

        public async Task<List<BrandTreeBrand>> GetTreeAsync(CancellationToken ct = default)
        {
            var brands = await _db.HifoBrands.AsNoTracking().ToListAsync(ct);
            var menus = await _db.HifoMenus.AsNoTracking().ToListAsync(ct);
            var assignments = await _db.HifoMenuAssignments.AsNoTracking().Select(a => new { a.PfaId, a.MenuId, a.EffectiveFrom }).ToListAsync(ct);
            var history = assignments.Select(a => a.MenuId).ToHashSet();
            var today = _today();
            var current = assignments.Where(a => a.EffectiveFrom <= today).GroupBy(a => a.PfaId)
                .Select(g => g.OrderByDescending(a => a.EffectiveFrom).First().MenuId)
                .GroupBy(m => m).ToDictionary(g => g.Key, g => g.Count());
            return brands.OrderBy(b => b.SortOrder).ThenBy(b => b.Title, StringComparer.Ordinal).Select(b =>
            {
                var ms = menus.Where(m => m.BrandId == b.Id).OrderBy(m => m.SortOrder).ThenBy(m => m.Title, StringComparer.Ordinal)
                    .Select(m => new BrandTreeMenu
                    {
                        Id = m.Id, BrandId = m.BrandId, Title = m.Title, IsActive = m.IsActive, SortOrder = m.SortOrder,
                        HasHistory = history.Contains(m.Id), CurrentDishes = current.TryGetValue(m.Id, out var n) ? n : 0
                    }).ToList();
                return new BrandTreeBrand { Id = b.Id, Title = b.Title, IsActive = b.IsActive, SortOrder = b.SortOrder, HasHistory = ms.Any(m => m.HasHistory), FoodCostRedlinePct = b.FoodCostRedlinePct, Menus = ms };
            }).ToList();
        }

        public async Task<(HifoBrand? Brand, BrandMenuError? Error)> CreateBrandAsync(BrandSaveRequest r, string by, CancellationToken ct = default)
        {
            var title = CleanTitle(r?.Title);
            if (CheckTitle(title, "برند") is { } e) return (null, e);
            // هر مقدار غیر null اعتبارسنجی می‌شود، حتی با ClearRedline
            if (r!.FoodCostRedlinePct is { } rv && CheckRedline(rv) is { } re) return (null, re);
            var redline = r.ClearRedline == true ? null : r.FoodCostRedlinePct;
            if (await BrandTitleTaken(title, null, ct)) return (null, new BrandMenuError(409, "برندی با عنوان «" + title + "» هست."));
            var now = DateTime.UtcNow;
            var sort = r.SortOrder ?? ((await _db.HifoBrands.MaxAsync(b => (int?)b.SortOrder, ct) ?? 0) + 1);
            var b = new HifoBrand { Title = title, IsActive = r.IsActive ?? true, SortOrder = sort, FoodCostRedlinePct = redline, CreatedAt = now, CreatedBy = by, UpdatedAt = now, UpdatedBy = by };
            _db.HifoBrands.Add(b);
            if (await SaveAsync(ct, "برندی با عنوان «" + title + "» همزمان ساخته شد؛ فهرست را تازه کنید.") is { } se) return (null, se);
            return (b, null);
        }

        public async Task<(HifoBrand? Brand, BrandMenuError? Error)> UpdateBrandAsync(int id, BrandSaveRequest r, string by, CancellationToken ct = default)
        {
            var b = await _db.HifoBrands.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (b == null) return (null, new BrandMenuError(404, "برند پیدا نشد."));
            // ردلاین: ClearRedline = پاک؛ مقدار = تنظیم؛ هیچ‌کدام (کلاینت قدیمی) = بدون تغییر
            if (r?.FoodCostRedlinePct is { } rv && CheckRedline(rv) is { } re) return (null, re);
            if (r?.Title != null)
            {
                var title = CleanTitle(r.Title);
                if (CheckTitle(title, "برند") is { } e) return (null, e);
                if (await BrandTitleTaken(title, id, ct)) return (null, new BrandMenuError(409, "برندی با عنوان «" + title + "» هست."));
                b.Title = title;
            }
            if (r?.IsActive != null) b.IsActive = r.IsActive.Value;
            if (r?.SortOrder != null) b.SortOrder = r.SortOrder.Value;
            if (r?.ClearRedline == true) b.FoodCostRedlinePct = null;
            else if (r?.FoodCostRedlinePct != null) b.FoodCostRedlinePct = r.FoodCostRedlinePct;
            b.UpdatedAt = DateTime.UtcNow; b.UpdatedBy = by;
            if (await SaveAsync(ct) is { } se) return (null, se);
            return (b, null);
        }

        public async Task<BrandMenuError?> DeleteBrandAsync(int id, CancellationToken ct = default)
        {
            var b = await _db.HifoBrands.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (b == null) return new BrandMenuError(404, "برند پیدا نشد.");
            var menus = await _db.HifoMenus.Where(m => m.BrandId == id).ToListAsync(ct);
            var menuIds = menus.Select(m => m.Id).ToList();
            if (await _db.HifoMenuAssignments.AnyAsync(a => menuIds.Contains(a.MenuId), ct)) return new BrandMenuError(409, BrandHasHistoryMessage);
            _db.HifoMenus.RemoveRange(menus);
            _db.HifoBrands.Remove(b);
            // تخصیص یا منوی همزمان → نقض کلید خارجی → 409
            return await SaveAsync(ct, BrandHasHistoryMessage);
        }

        public async Task<(HifoMenu? Menu, BrandMenuError? Error)> CreateMenuAsync(MenuSaveRequest r, string by, CancellationToken ct = default)
        {
            var title = CleanTitle(r?.Title);
            if (CheckTitle(title, "منو") is { } e) return (null, e);
            var brand = await _db.HifoBrands.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r!.BrandId, ct);
            if (brand == null) return (null, new BrandMenuError(404, "برند پیدا نشد."));
            if (await MenuTitleTaken(brand.Id, title, null, ct)) return (null, new BrandMenuError(409, "منویی با عنوان «" + title + "» در برند «" + brand.Title + "» هست."));
            var now = DateTime.UtcNow;
            var sort = r!.SortOrder ?? ((await _db.HifoMenus.Where(m => m.BrandId == brand.Id).MaxAsync(m => (int?)m.SortOrder, ct) ?? 0) + 1);
            var m = new HifoMenu { BrandId = brand.Id, Title = title, IsActive = r.IsActive ?? true, SortOrder = sort, CreatedAt = now, CreatedBy = by, UpdatedAt = now, UpdatedBy = by };
            _db.HifoMenus.Add(m);
            if (await SaveAsync(ct) is { } se) return (null, se);
            return (m, null);
        }

        public async Task<(HifoMenu? Menu, BrandMenuError? Error)> UpdateMenuAsync(int id, MenuSaveRequest r, string by, CancellationToken ct = default)
        {
            var m = await _db.HifoMenus.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m == null) return (null, new BrandMenuError(404, "منو پیدا نشد."));
            if (r != null && r.BrandId != 0 && r.BrandId != m.BrandId)
                return (null, new BrandMenuError(400, "منو به برند دیگری منتقل نمی‌شود؛ در برند مقصد منوی تازه بسازید و غذاها را جابه‌جا کنید."));
            if (r?.Title != null)
            {
                var title = CleanTitle(r.Title);
                if (CheckTitle(title, "منو") is { } e) return (null, e);
                if (await MenuTitleTaken(m.BrandId, title, id, ct)) return (null, new BrandMenuError(409, "منویی با عنوان «" + title + "» در همین برند هست."));
                m.Title = title;
            }
            if (r?.IsActive != null) m.IsActive = r.IsActive.Value;
            if (r?.SortOrder != null) m.SortOrder = r.SortOrder.Value;
            m.UpdatedAt = DateTime.UtcNow; m.UpdatedBy = by;
            if (await SaveAsync(ct) is { } se) return (null, se);
            return (m, null);
        }

        public async Task<BrandMenuError?> DeleteMenuAsync(int id, CancellationToken ct = default)
        {
            var m = await _db.HifoMenus.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m == null) return new BrandMenuError(404, "منو پیدا نشد.");
            if (await _db.HifoMenuAssignments.AnyAsync(a => a.MenuId == id, ct)) return new BrandMenuError(409, MenuHasHistoryMessage);
            _db.HifoMenus.Remove(m);
            return await SaveAsync(ct, MenuHasHistoryMessage);
        }

        private async Task<bool> BrandTitleTaken(string title, int? exceptId, CancellationToken ct)
        {
            var k = Key(title);
            var all = await _db.HifoBrands.AsNoTracking().Where(b => exceptId == null || b.Id != exceptId).Select(b => b.Title).ToListAsync(ct);
            return all.Any(t => Key(t) == k);
        }

        private async Task<bool> MenuTitleTaken(int brandId, string title, int? exceptId, CancellationToken ct)
        {
            var k = Key(title);
            var all = await _db.HifoMenus.AsNoTracking().Where(m => m.BrandId == brandId && (exceptId == null || m.Id != exceptId)).Select(m => m.Title).ToListAsync(ct);
            return all.Any(t => Key(t) == k);
        }

        /// <summary>
        /// ساخت برندها از عنوان شعب سپیدز (فقط نگاشت‌شده و نه «نادیده») و فقط وقتی هنوز هیچ برندی نیست؛
        /// هر برند یک «منوی اصلی». هیچ غذایی خودکار تخصیص نمی‌یابد.
        /// </summary>
        public async Task<(int Created, string Message)> SeedFromSepidzAsync(string by, CancellationToken ct = default)
        {
            if (await _db.HifoBrands.AnyAsync(ct)) return (0, "برندها از قبل تعریف شده‌اند؛ چیزی ساخته نشد.");
            var titles = (await _db.SepidzBranchMaps.AsNoTracking().Where(m => !m.Ignored && m.BranchId != null)
                    .OrderBy(m => m.SepidzBranchId).Select(m => m.SepidzTitle).ToListAsync(ct))
                .Select(CleanTitle).Where(t => t.Length > 0)
                .Select(t => t.Length > MaxTitle ? t[..MaxTitle] : t)
                .GroupBy(Key).Select(g => g.First()).ToList();
            if (titles.Count == 0) return (0, "هیچ شعبه‌ی نگاشت‌شده‌ای در سپیدز نیست؛ برندها را دستی تعریف کنید.");
            var now = DateTime.UtcNow;
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var brands = titles.Select((t, i) => new HifoBrand { Title = t, IsActive = true, SortOrder = i + 1, CreatedAt = now, CreatedBy = by, UpdatedAt = now, UpdatedBy = by }).ToList();
            _db.HifoBrands.AddRange(brands);
            // ساخت همزمان (دو کلیک) → نقض یکتایی عنوان → بدون تغییر، پیام فارسی
            if (await SaveAsync(ct) is { } e1) return (0, e1.Message);
            _db.HifoMenus.AddRange(brands.Select(b => new HifoMenu { BrandId = b.Id, Title = DefaultMenuTitle, IsActive = true, SortOrder = 1, CreatedAt = now, CreatedBy = by, UpdatedAt = now, UpdatedBy = by }));
            if (await SaveAsync(ct) is { } e2) return (0, e2.Message);
            await tx.CommitAsync(ct);
            return (brands.Count, brands.Count + " برند، هر یک با «" + DefaultMenuTitle + "»، از شعب سپیدز ساخته شد.");
        }

        // ======================= غذاها و تخصیص =======================

        /// <summary>
        /// غذاها: محصولات نهایی آخرین اجرای HIFO ذخیره‌شده + غذاهای متصل به سپیدز + غذاهای دارای تخصیص؛ با منوی فعلی (امروز)
        /// و اینکه سرور تخصیص آن را می‌پذیرد یا نه.
        /// </summary>
        public async Task<List<BrandMenuDish>> GetDishesAsync(CancellationToken ct = default)
        {
            var latest = await _db.HifoRuns.AsNoTracking().OrderByDescending(r => r.RunDate).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
            var pfas = latest == null ? new List<int>() : await _db.HifoRunItems.AsNoTracking()
                .Where(i => i.HifoRunId == latest && i.Kind == ProductKinds.Final).Select(i => i.PfaId).ToListAsync(ct);
            var maps = (await _db.SepidzItemMaps.AsNoTracking().Where(m => m.Confirmed && !m.Ignored && m.PfaId != null)
                    .Select(m => new { PfaId = m.PfaId!.Value, m.PfaCode, m.PfaTitle }).ToListAsync(ct))
                .GroupBy(m => m.PfaId).ToDictionary(g => g.Key, g => g.First());
            var assignments = (await _db.HifoMenuAssignments.AsNoTracking().ToListAsync(ct))
                .GroupBy(a => a.PfaId).ToDictionary(g => g.Key, g => g.ToList());
            var all = pfas.Concat(maps.Keys).Concat(assignments.Keys).Distinct().ToList();
            var meta = await LatestMetaAsync(all, ct);
            var menus = await _db.HifoMenus.AsNoTracking().ToDictionaryAsync(m => m.Id, ct);
            var brands = await _db.HifoBrands.AsNoTracking().ToDictionaryAsync(b => b.Id, ct);
            var today = _today();
            return all.Select(p =>
            {
                var hist = assignments.TryGetValue(p, out var h) ? h : new List<HifoMenuAssignment>();
                var cur = hist.Where(a => a.EffectiveFrom <= today).OrderByDescending(a => a.EffectiveFrom).FirstOrDefault();
                meta.TryGetValue(p, out var mt);
                maps.TryGetValue(p, out var map);
                var d = new BrandMenuDish
                {
                    PfaId = p,
                    Code = mt?.Code ?? map?.PfaCode ?? string.Empty,
                    Title = mt?.Title ?? map?.PfaTitle ?? ("#" + p),
                    Unit = mt?.Unit ?? string.Empty,
                    Linked = map != null,
                    HistoryCount = hist.Count,
                    Assignable = mt != null && mt.Kind == ProductKinds.Final,
                    NotAssignableReason = mt == null ? NotInRunReason : mt.Kind != ProductKinds.Final ? NotFinalReason : null
                };
                if (cur != null && menus.TryGetValue(cur.MenuId, out var menu))
                {
                    brands.TryGetValue(menu.BrandId, out var b);
                    d.MenuId = menu.Id; d.MenuTitle = menu.Title; d.BrandId = menu.BrandId;
                    d.BrandTitle = b?.Title ?? string.Empty;
                    d.MenuActive = menu.IsActive && b is { IsActive: true };
                    d.EffectiveFrom = Iso(cur.EffectiveFrom);
                }
                return d;
            }).OrderBy(d => d.Code, StringComparer.Ordinal).ThenBy(d => d.PfaId).ToList();
        }

        private sealed class Meta
        {
            public string Code = string.Empty, Title = string.Empty, Unit = string.Empty, Kind = string.Empty;
        }

        /// <summary>
        /// کد، نام، واحد و نوع هر PFA از تازه‌ترین اجرای HIFO ذخیره‌شده‌ای که آن را دارد. ابتدا فقط (شناسه‌ی ردیف، PFA، تاریخ اجرا)
        /// خوانده می‌شود و سپس فقط ردیف تازه‌ترین اجرا برای هر PFA.
        /// </summary>
        private async Task<Dictionary<int, Meta>> LatestMetaAsync(List<int> pfas, CancellationToken ct)
        {
            if (pfas.Count == 0) return new Dictionary<int, Meta>();
            var latestIds = (await _db.HifoRunItems.AsNoTracking().Where(i => pfas.Contains(i.PfaId))
                    .Join(_db.HifoRuns.AsNoTracking(), i => i.HifoRunId, r => r.Id, (i, r) => new { i.Id, i.PfaId, r.RunDate })
                    .ToListAsync(ct))
                .GroupBy(x => x.PfaId).Select(g => g.OrderByDescending(y => y.RunDate).First().Id).ToList();
            return await _db.HifoRunItems.AsNoTracking().Where(i => latestIds.Contains(i.Id))
                .ToDictionaryAsync(i => i.PfaId, i => new Meta { Code = i.Code, Title = i.Title, Unit = i.Unit, Kind = i.Kind }, ct);
        }

        public async Task<List<MenuAssignmentHistoryRow>> GetHistoryAsync(int pfaId, CancellationToken ct = default)
        {
            var rows = await _db.HifoMenuAssignments.AsNoTracking().Where(a => a.PfaId == pfaId).OrderBy(a => a.EffectiveFrom).ToListAsync(ct);
            var menus = await _db.HifoMenus.AsNoTracking().ToDictionaryAsync(m => m.Id, ct);
            var brands = await _db.HifoBrands.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Title, ct);
            var list = new List<MenuAssignmentHistoryRow>();
            for (var i = 0; i < rows.Count; i++)
            {
                var a = rows[i];
                menus.TryGetValue(a.MenuId, out var m);
                list.Add(new MenuAssignmentHistoryRow
                {
                    Id = a.Id, MenuId = a.MenuId, MenuTitle = m?.Title ?? ("#" + a.MenuId), MenuActive = m?.IsActive ?? false,
                    BrandId = m?.BrandId ?? 0, BrandTitle = m != null && brands.TryGetValue(m.BrandId, out var bt) ? bt : string.Empty,
                    EffectiveFrom = Iso(a.EffectiveFrom),
                    EffectiveTo = i + 1 < rows.Count ? Iso(rows[i + 1].EffectiveFrom.AddDays(-1)) : null,
                    CreatedBy = a.CreatedBy, CreatedAt = a.CreatedAt
                });
            }
            list.Reverse(); // تازه‌ترین بالا
            return list;
        }

        /// <summary>
        /// تخصیص یا جابه‌جایی غذاها به یک منوی فعال از تاریخ اعتبار (تا امروز، نه آینده). جابه‌جایی در همان تاریخ جایگزین می‌شود؛
        /// روزهای قبل از تاریخ اعتبار در منوی قبلی می‌مانند. غذایی که در آن تاریخ همین منو را دارد بدون تغییر می‌ماند؛
        /// برای غذای دارای تخصیص بعدتر یادداشت برمی‌گردد.
        /// </summary>
        public async Task<(MenuAssignResult? Result, BrandMenuError? Error)> AssignAsync(MenuAssignRequest r, string by, CancellationToken ct = default)
        {
            var pfaIds = (r?.PfaIds ?? new List<int>()).Where(p => p > 0).Distinct().ToList();
            if (pfaIds.Count == 0) return (null, new BrandMenuError(400, "غذایی انتخاب نشده است."));
            if (pfaIds.Count > MaxAssignBatch) return (null, new BrandMenuError(400, "حداکثر " + MaxAssignBatch + " غذا در هر بار."));
            var today = _today();
            DateOnly from;
            if (string.IsNullOrWhiteSpace(r!.EffectiveFrom)) from = today;
            else if (!DateOnly.TryParseExact(r.EffectiveFrom.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out from))
                return (null, new BrandMenuError(400, "تاریخ اعتبار معتبر نیست."));
            if (from > today) return (null, new BrandMenuError(400, "تاریخ اعتبار نمی‌تواند بعد از امروز (" + TehranTime.ToJalali(today) + ") باشد."));

            var menu = await _db.HifoMenus.AsNoTracking().FirstOrDefaultAsync(m => m.Id == r.MenuId, ct);
            if (menu == null) return (null, new BrandMenuError(404, "منو پیدا نشد."));
            var brand = await _db.HifoBrands.AsNoTracking().FirstOrDefaultAsync(b => b.Id == menu.BrandId, ct);
            if (!menu.IsActive || brand is not { IsActive: true })
                return (null, new BrandMenuError(400, "منوی «" + menu.Title + "» یا برند آن غیرفعال است؛ فقط به منوی فعال می‌توان تخصیص داد."));

            var meta = await LatestMetaAsync(pfaIds, ct);
            foreach (var p in pfaIds)
            {
                if (!meta.TryGetValue(p, out var mt)) return (null, new BrandMenuError(400, "غذای #" + p + " " + NotInRunReason + "."));
                if (mt.Kind != ProductKinds.Final) return (null, new BrandMenuError(400, "فقط محصول نهایی (غذا) به منو تخصیص می‌یابد؛ «" + mt.Title + "» محصول نهایی نیست."));
            }

            var rows = (await _db.HifoMenuAssignments.Where(a => pfaIds.Contains(a.PfaId)).ToListAsync(ct))
                .GroupBy(a => a.PfaId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.EffectiveFrom).ToList());
            var menuTitles = await _db.HifoMenus.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.Title, ct);
            var result = new MenuAssignResult();
            var now = DateTime.UtcNow;
            foreach (var p in pfaIds)
            {
                var hist = rows.TryGetValue(p, out var h) ? h : new List<HifoMenuAssignment>();
                var same = hist.FirstOrDefault(a => a.EffectiveFrom == from);
                var before = hist.LastOrDefault(a => a.EffectiveFrom < from);
                var effective = same ?? before;
                if (effective?.MenuId == menu.Id) { result.Skipped++; continue; }
                if (same != null && before?.MenuId == menu.Id) _db.HifoMenuAssignments.Remove(same); // برگشت به منوی قبلی در همان تاریخ: ردیف زائد نماند
                else if (same != null) { same.MenuId = menu.Id; same.CreatedAt = now; same.CreatedBy = by; }
                else _db.HifoMenuAssignments.Add(new HifoMenuAssignment { PfaId = p, MenuId = menu.Id, EffectiveFrom = from, CreatedAt = now, CreatedBy = by });
                result.Saved++;
                var later = hist.FirstOrDefault(a => a.EffectiveFrom > from);
                if (later != null)
                    result.Notes.Add("«" + meta[p].Title + "» از تاریخ " + TehranTime.ToJalali(later.EffectiveFrom) + " در منوی «" +
                                     (menuTitles.TryGetValue(later.MenuId, out var lt) ? lt : "#" + later.MenuId) + "» است؛ این تخصیص فقط تا روز قبل از آن اعمال می‌شود.");
            }
            if (result.Saved > 0 && await SaveAsync(ct) is { } se) return (null, se);
            return (result, null);
        }

        // ======================= گزارش =======================

        /// <summary>جمع‌کننده‌ی یک غذا در یک منو (یا «تخصیص‌نشده»)؛ وضعیت روزها مثل Acc تب فودکاست</summary>
        private sealed class Seg
        {
            public decimal Qty, Net, QtyCov, NetCov, Cost;
            public bool Incomplete;
            public int Days, CovDays, NoRun, NotInRun, NoPrice, StaleDays, MaxRunAge;
            public DateOnly First = DateOnly.MaxValue, Last = DateOnly.MinValue;
        }

        /// <summary>
        /// فودکاست ٪ هر منو و برند برای بازه و فیلتر شعبه‌ی تب «فودکاست ٪ (سپیدز)». هر روز فروش هر غذا در منویی شمرده می‌شود که آن روز
        /// معتبر بود. سهم هر غذا در فودکاست گروه با همان قاعده‌ی پوشش ردیف غذا (غذای بدون فودکاست بیرون، فقط روزهای دارای HIFO)،
        /// پس جمع برندها + «تخصیص‌نشده» دقیقاً همان جمع تب فودکاست است.
        /// </summary>
        public async Task<(BrandMenuReport? Report, string? Error)> ReportAsync(FoodCostQuery q, CancellationToken ct = default)
        {
            var (fc, days, err) = await _fc.GetDailyAsync(q, ct);
            if (fc == null || days == null) return (null, err);

            var dishLine = fc.Dishes.ToDictionary(d => d.PfaId);
            var pfas = dishLine.Keys.ToList();
            var assignments = (await _db.HifoMenuAssignments.AsNoTracking().Where(a => pfas.Contains(a.PfaId)).Select(a => new { a.PfaId, a.MenuId, a.EffectiveFrom }).ToListAsync(ct))
                .GroupBy(a => a.PfaId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.EffectiveFrom).Select(a => (a.EffectiveFrom, a.MenuId)).ToList());
            var menus = await _db.HifoMenus.AsNoTracking().ToListAsync(ct);
            var brands = await _db.HifoBrands.AsNoTracking().ToListAsync(ct);

            int? MenuOn(int pfa, DateOnly day)
            {
                if (!assignments.TryGetValue(pfa, out var list)) return null;
                int? m = null;
                foreach (var (eff, menu) in list) { if (eff <= day) m = menu; else break; }
                return m;
            }

            var segs = new Dictionary<(int Pfa, int? Menu), Seg>();
            foreach (var d in days)
            {
                var key = (d.PfaId, MenuOn(d.PfaId, d.Day));
                if (!segs.TryGetValue(key, out var s)) segs[key] = s = new Seg();
                s.Qty += d.Quantity; s.Net += d.NetSales; s.Days++;
                if (d.Day < s.First) s.First = d.Day;
                if (d.Day > s.Last) s.Last = d.Day;
                if (d.Covered)
                {
                    s.QtyCov += d.CoveredQuantity; s.NetCov += d.CoveredNet; s.Cost += d.HifoCostTotal; s.CovDays++;
                    if (d.Incomplete) s.Incomplete = true;
                    if (d.HifoRunDate != null)
                    {
                        var age = d.Day.DayNumber - d.HifoRunDate.Value.DayNumber;
                        if (age > HifoFoodCostService.StaleRunDays) { s.StaleDays++; if (age > s.MaxRunAge) s.MaxRunAge = age; }
                    }
                }
                else if (d.UncoveredReason == HifoFoodCostService.ReasonNoPrice) s.NoPrice++;
                else if (d.UncoveredReason == HifoFoodCostService.ReasonNotInRun) s.NotInRun++;
                else s.NoRun++;
            }

            BrandMenuDishLine LineOf(int pfa, Seg s)
            {
                var dl = dishLine[pfa];
                var l = new BrandMenuDishLine
                {
                    PfaId = pfa, Code = dl.Code, Title = dl.Title, Unit = dl.Unit,
                    Quantity = s.Qty, NetSales = R2(s.Net), HifoCostTotal = R2(s.Cost), CoveredNet = R2(s.NetCov),
                    HifoCost = s.QtyCov > 0 ? R2(s.Cost / s.QtyCov) : null,
                    SalesDays = s.Days, CoveredDays = s.CovDays, FirstDay = Iso(s.First), LastDay = Iso(s.Last)
                };
                // همان قاعده‌ی Acc.ToLine تب فودکاست: علت NoPrice > NotInRun > NoRun؛ هشدار پوشش NoRun > NotInRun > NoPrice
                if (s.Qty <= 0 || s.Net <= 0) l.Reason = HifoFoodCostService.ReasonZeroSales;
                else if (s.CovDays == 0)
                    l.Reason = s.NoPrice > 0 ? HifoFoodCostService.ReasonNoPrice : s.NotInRun > 0 ? HifoFoodCostService.ReasonNotInRun : HifoFoodCostService.ReasonNoRun;
                else if (s.QtyCov <= 0 || s.NetCov <= 0) l.Reason = HifoFoodCostService.ReasonZeroSales;
                else if (dl.FoodCostPct == null) l.Reason = dl.Reason ?? HifoFoodCostService.ReasonZeroSales;
                else { l.FoodCostPct = R2(s.Cost / s.NetCov * 100m); l.Incomplete = s.Incomplete; }
                var uncovered = s.Days - s.CovDays;
                if (s.CovDays > 0 && uncovered > 0)
                {
                    var why = s.NoRun > 0 ? HifoFoodCostService.ReasonNoRun : s.NotInRun > 0 ? HifoFoodCostService.ReasonNotInRun : HifoFoodCostService.ReasonNoPrice;
                    l.Warnings.Add(uncovered.ToString(CultureInfo.InvariantCulture) + " روز از " + s.Days.ToString(CultureInfo.InvariantCulture) +
                                   " روز فروش بدون HIFO (" + why + ")؛ فودکاست فقط روی روزهای دارای HIFO است.");
                }
                if (l.FoodCostPct != null && s.Incomplete) l.Warnings.Add("HIFO ناقص: برخی اجزای BOM قیمت ندارند.");
                if (s.StaleDays > 0)
                    l.Warnings.Add("اجرای HIFO قدیمی: برای " + s.StaleDays.ToString(CultureInfo.InvariantCulture) + " روز، اجرای HIFO به‌کاررفته بیش از " +
                                   HifoFoodCostService.StaleRunDays.ToString(CultureInfo.InvariantCulture) + " روز قدیمی‌تر است (تا " + s.MaxRunAge.ToString(CultureInfo.InvariantCulture) + " روز)؛ HIFO تازه ذخیره کنید.");
                return l;
            }

            var report = new BrandMenuReport
            {
                From = fc.From, To = fc.To, BranchId = fc.BranchId, FcLinkedNetSales = fc.LinkedNetSales, FcTotalFoodCostPct = fc.TotalFoodCostPct,
                UnlinkedNetSales = fc.UnlinkedNetSales, MissingDays = fc.MissingDays, HifoRuns = fc.HifoRuns, BranchOptions = fc.BranchOptions
            };

            // سهم هر بخش در گروه: فقط اگر خود غذا در تب فودکاست فودکاست دارد (جمع‌ها با تب فودکاست تطبیق می‌کنند)
            void AddTo(Accum a, int pfa, Seg s, BrandMenuDishLine l)
            {
                a.Net += s.Net;
                if (dishLine[pfa].FoodCostPct != null) { a.Cost += s.Cost; a.NetCov += s.NetCov; }
                a.Dishes.Add(pfa);
                if (l.FoodCostPct == null) a.NoFc.Add(pfa);
            }

            var menuGroups = new Dictionary<int, (BrandMenuGroup G, Accum A)>();
            var unAcc = new Accum();
            foreach (var ((pfa, menuId), s) in segs)
            {
                var l = LineOf(pfa, s);
                if (menuId == null)
                {
                    report.Unassigned.Dishes!.Add(l);
                    AddTo(unAcc, pfa, s, l);
                    continue;
                }
                if (!menuGroups.TryGetValue(menuId.Value, out var mg))
                {
                    var m = menus.First(x => x.Id == menuId.Value);
                    menuGroups[menuId.Value] = mg = (new BrandMenuGroup { Kind = "menu", Id = m.Id, BrandId = m.BrandId, Title = m.Title, IsActive = m.IsActive, Dishes = new() }, new Accum());
                }
                mg.G.Dishes!.Add(l);
                AddTo(mg.A, pfa, s, l);
            }

            // مقادیر گروه از جمع خام، یک‌بار گرد؛ تعداد غذا یکتا
            void Close(BrandMenuGroup g, Accum a)
            {
                g.NetSales = R2(a.Net);
                g.HifoCostTotal = R2(a.Cost);
                g.CoveredNet = R2(a.NetCov);
                g.UncoveredNet = R2(a.Net - a.NetCov);
                g.FoodCostPct = a.NetCov > 0 ? R2(a.Cost / a.NetCov * 100m) : null;
                g.DishCount = a.Dishes.Count;
                g.DishesWithoutFc = a.NoFc.Count;
                if (g.Dishes != null) g.Dishes = g.Dishes.OrderByDescending(x => x.NetSales).ThenBy(x => x.Code, StringComparer.Ordinal).ToList();
            }

            var grand = new Accum();
            // برندها: فعال‌ها همیشه؛ غیرفعال‌ها فقط اگر در بازه فروش دارند. منوها همین‌طور.
            foreach (var b in brands.OrderBy(x => x.SortOrder).ThenBy(x => x.Title, StringComparer.Ordinal))
            {
                var bg = new BrandMenuGroup { Kind = "brand", Id = b.Id, BrandId = b.Id, Title = b.Title, IsActive = b.IsActive, FoodCostRedlinePct = b.FoodCostRedlinePct, Menus = new() };
                var ba = new Accum();
                foreach (var m in menus.Where(x => x.BrandId == b.Id).OrderBy(x => x.SortOrder).ThenBy(x => x.Title, StringComparer.Ordinal))
                {
                    if (!menuGroups.TryGetValue(m.Id, out var mg))
                    {
                        if (!m.IsActive || !b.IsActive) continue;
                        mg = (new BrandMenuGroup { Kind = "menu", Id = m.Id, BrandId = b.Id, Title = m.Title, IsActive = m.IsActive, Dishes = new() }, new Accum());
                    }
                    Close(mg.G, mg.A);
                    mg.G.FoodCostRedlinePct = b.FoodCostRedlinePct;
                    bg.Menus.Add(mg.G);
                    ba.Merge(mg.A);
                }
                if (!b.IsActive && bg.Menus.All(x => x.Dishes!.Count == 0)) continue;
                Close(bg, ba);
                report.Brands.Add(bg);
                grand.Merge(ba);
            }
            Close(report.Unassigned, unAcc);
            grand.Merge(unAcc);

            report.TotalNetSales = R2(grand.Net);
            report.TotalDishCount = grand.Dishes.Count;
            report.TotalDishesWithoutFc = grand.NoFc.Count;
            // همان گرد کردن تب فودکاست: بهای کل به ۲ رقم، سپس ٪
            report.TotalHifoCost = R2(grand.Cost);
            report.TotalCoveredNet = grand.NetCov;
            report.TotalFoodCostPct = grand.NetCov > 0 ? R2(report.TotalHifoCost / grand.NetCov * 100m) : null;
            return (report, null);
        }

        private sealed class Accum
        {
            public decimal Net, Cost, NetCov;
            public readonly HashSet<int> Dishes = new(), NoFc = new();

            public void Merge(Accum o)
            {
                Net += o.Net; Cost += o.Cost; NetCov += o.NetCov;
                Dishes.UnionWith(o.Dishes); NoFc.UnionWith(o.NoFc);
            }
        }
    }

    /// <summary>خروجی اکسل «برند و منو»: «برندها»، «منوها»، «غذاها» و «مشخصات».</summary>
    public static class HifoBrandMenuExcel
    {
        public static byte[] Build(BrandMenuReport r, string? branchTitle, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            decimal M(decimal v) => Math.Round(v / div, 0, MidpointRounding.AwayFromZero);
            string J(string iso) => TehranTime.ToJalali(DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var wb = new XLWorkbook();

            IXLWorksheet Sheet(string name, string[] headers)
            {
                var ws = wb.Worksheets.Add(name);
                ws.RightToLeft = true;
                for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
                var h = ws.Range(1, 1, 1, headers.Length);
                h.Style.Font.Bold = true;
                h.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
                ws.SheetView.FreezeRows(1);
                return ws;
            }
            void GroupCells(IXLWorksheet ws, int row, int col, BrandMenuGroup g)
            {
                ws.Cell(row, col).Value = M(g.NetSales);
                ws.Cell(row, col + 1).Value = M(g.CoveredNet);
                ws.Cell(row, col + 2).Value = M(g.HifoCostTotal);
                if (g.FoodCostPct != null) ws.Cell(row, col + 3).Value = g.FoodCostPct.Value; else ws.Cell(row, col + 3).Value = "—";
                ws.Cell(row, col + 4).Value = g.DishCount;
                ws.Cell(row, col + 5).Value = g.DishesWithoutFc;
            }
            void Fmt(IXLWorksheet ws, int col, int rows)
            {
                foreach (var c in new[] { col, col + 1, col + 2 }) ws.Column(c).Style.NumberFormat.Format = "#,##0";
                ws.Column(col + 3).Style.NumberFormat.Format = "0.0";
                ws.Columns().AdjustToContents(1, Math.Min(rows, 500));
            }
            var gh = new[] { "فروش خالص (" + currency + ")", "فروش خالص پوشش‌دار (" + currency + ")", "بهای HIFO (" + currency + ")", "فودکاست ٪", "غذاها", "بدون فودکاست" };

            var bs = Sheet("برندها", new[] { "برند", "وضعیت" }.Concat(gh).ToArray());
            var row = 2;
            foreach (var b in r.Brands) { bs.Cell(row, 1).Value = b.Title; bs.Cell(row, 2).Value = b.IsActive ? "فعال" : "غیرفعال"; GroupCells(bs, row, 3, b); row++; }
            bs.Cell(row, 1).Value = r.Unassigned.Title; GroupCells(bs, row, 3, r.Unassigned); row++;
            bs.Cell(row, 1).Value = "جمع کل";
            bs.Cell(row, 3).Value = M(r.TotalNetSales);
            bs.Cell(row, 4).Value = M(r.TotalCoveredNet);
            bs.Cell(row, 5).Value = M(r.TotalHifoCost);
            if (r.TotalFoodCostPct != null) bs.Cell(row, 6).Value = r.TotalFoodCostPct.Value; else bs.Cell(row, 6).Value = "—";
            bs.Cell(row, 7).Value = r.TotalDishCount;
            bs.Cell(row, 8).Value = r.TotalDishesWithoutFc;
            bs.Row(row).Style.Font.Bold = true;
            Fmt(bs, 3, row);

            var ms = Sheet("منوها", new[] { "برند", "منو", "وضعیت" }.Concat(gh).ToArray());
            row = 2;
            foreach (var b in r.Brands)
                foreach (var m in b.Menus ?? new List<BrandMenuGroup>())
                {
                    ms.Cell(row, 1).Value = b.Title; ms.Cell(row, 2).Value = m.Title; ms.Cell(row, 3).Value = m.IsActive ? "فعال" : "غیرفعال";
                    GroupCells(ms, row, 4, m); row++;
                }
            if (row == 2) ms.Cell(2, 1).Value = "بدون منو";
            Fmt(ms, 4, row);

            var ds = Sheet("غذاها", new[]
            {
                "برند", "منو", "کد", "غذا", "واحد", "مقدار", "فروش خالص (" + currency + ")", "HIFO (" + currency + ")", "بهای HIFO (" + currency + ")",
                "فودکاست ٪", "از روز", "تا روز", "ناقص", "علت / هشدار"
            });
            row = 2;
            void Dish(string brand, string menu, BrandMenuDishLine l)
            {
                ds.Cell(row, 1).Value = brand; ds.Cell(row, 2).Value = menu;
                ds.Cell(row, 3).Value = l.Code; ds.Cell(row, 4).Value = l.Title; ds.Cell(row, 5).Value = l.Unit;
                ds.Cell(row, 6).Value = l.Quantity;
                ds.Cell(row, 7).Value = M(l.NetSales);
                if (l.HifoCost != null) ds.Cell(row, 8).Value = M(l.HifoCost.Value);
                ds.Cell(row, 9).Value = M(l.HifoCostTotal);
                if (l.FoodCostPct != null) ds.Cell(row, 10).Value = l.FoodCostPct.Value; else ds.Cell(row, 10).Value = "—";
                ds.Cell(row, 11).Value = J(l.FirstDay); ds.Cell(row, 12).Value = J(l.LastDay);
                ds.Cell(row, 13).Value = l.Incomplete ? "ناقص" : "";
                ds.Cell(row, 14).Value = string.Join(" | ", new[] { l.Reason }.Concat(l.Warnings).Where(x => !string.IsNullOrEmpty(x)));
                row++;
            }
            foreach (var b in r.Brands)
                foreach (var m in b.Menus ?? new List<BrandMenuGroup>())
                    foreach (var l in m.Dishes ?? new List<BrandMenuDishLine>()) Dish(b.Title, m.Title, l);
            foreach (var l in r.Unassigned.Dishes ?? new List<BrandMenuDishLine>()) Dish(r.Unassigned.Title, "", l);
            if (row == 2) ds.Cell(2, 1).Value = "بدون داده";
            foreach (var c in new[] { 7, 8, 9 }) ds.Column(c).Style.NumberFormat.Format = "#,##0";
            ds.Column(6).Style.NumberFormat.Format = "#,##0.###";
            ds.Column(10).Style.NumberFormat.Format = "0.0";
            ds.Columns(1, 13).AdjustToContents(1, Math.Min(row, 500));
            ds.Column(14).Width = 60;

            var spec = wb.Worksheets.Add("مشخصات");
            spec.RightToLeft = true;
            var info = new (string, string)[]
            {
                ("بازه", J(r.From) + " تا " + J(r.To)),
                ("شعبه", branchTitle ?? "همه‌ی شعب"),
                ("منبع", "همان ردیف‌های غذا × روز تب «فودکاست ٪ (سپیدز)»؛ هر روز فروش در منویی که آن روز معتبر بود"),
                ("فودکاست ٪ منو / برند", "Σ بهای HIFO ÷ Σ فروش خالص پوشش‌دار غذاها × ۱۰۰ (وزنی با فروش؛ غذای بدون فودکاست بیرون)"),
                ("فودکاست ٪ کل", r.TotalFoodCostPct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"),
                ("فودکاست ٪ کل (تب فودکاست)", r.FcTotalFoodCostPct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"),
                ("فروش خالص کالاهای اتصال‌نشده", M(r.UnlinkedNetSales).ToString("#,##0", CultureInfo.InvariantCulture)),
                ("روزهای دریافت‌نشده", r.MissingDays.Count == 0 ? "—" : string.Join("، ", r.MissingDays.Select(J))),
                ("واحد پول", currency)
            };
            for (var i = 0; i < info.Length; i++) { spec.Cell(i + 1, 1).Value = info[i].Item1; spec.Cell(i + 1, 2).Value = info[i].Item2; }
            spec.Column(1).Style.Font.Bold = true;
            spec.Column(1).Width = 26;
            spec.Column(2).Width = 100;

            using var stream = new MemoryStream();
            wb.SaveAs(stream);
            return stream.ToArray();
        }
    }
}
