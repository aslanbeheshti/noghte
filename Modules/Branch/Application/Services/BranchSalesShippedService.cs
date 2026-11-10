using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Application.Services
{
    public class BranchSalesFacilityOption
    {
        public int FacilityId { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    public class BranchSalesShippedResponse
    {
        /// <summary>شعبه‌ی ERP نمایش‌داده‌شده (۰ = ادمین کل هنوز شعبه انتخاب نکرده)</summary>
        public int FacilityId { get; set; }
        /// <summary>ادمین کل بدون شعبه: باید از Facilities یکی را انتخاب کند</summary>
        public bool NeedsFacility { get; set; }
        /// <summary>این شعبه‌ی ERP در «شعب» پنل مرکزی تعریف شده است</summary>
        public bool HasBranch { get; set; }
        /// <summary>فقط ادمین کل: شعب مجاز برای انتخاب</summary>
        public List<BranchSalesFacilityOption> Facilities { get; set; } = new();
        /// <summary>واحد پول تنظیمات پنل مرکزی (ریال یا تومان)؛ مبالغ Data به ریال است و بر CurrencyDivisor تقسیم می‌شود</summary>
        public string Currency { get; set; } = string.Empty;
        public decimal CurrencyDivisor { get; set; } = 1m;
        public BranchSalesShippedResult? Data { get; set; }
    }

    /// <summary>
    /// داشبورد شعبه «فروش در برابر مواد ارسالی از مرکز»: شعبه‌ی ERP کاربر (یا شعبه‌ی انتخابی ادمین کل) به ردیف dbo.Branches
    /// با همان نگاشت فاکتورهای انتقال (ErpFacilityId) وصل می‌شود و عددها از SalesComparisonService.GetBranchViewAsync می‌آیند
    /// (فقط ماه‌های «تأیید نهایی»شده). فقط خواندن از دیتابیس اپ.
    /// </summary>
    public class BranchSalesShippedService
    {
        private readonly AppDbContext _db;
        private readonly ISalesComparisonService _comparison;
        private readonly ISettingsService _pricing;

        public BranchSalesShippedService(AppDbContext db, ISalesComparisonService comparison, ISettingsService pricing)
        {
            _db = db;
            _comparison = comparison;
            _pricing = pricing;
        }

        /// <returns>نتیجه، یا خطا با کد HTTP</returns>
        public async Task<(BranchSalesShippedResponse? Result, string? Error, int Status)> GetAsync(
            CurrentUserInfo user, int? facilityId, string? period, bool credit, bool meal, DateOnly today, CancellationToken ct = default)
        {
            var p = string.IsNullOrWhiteSpace(period) ? BranchSalesPeriods.Month : period.Trim().ToLowerInvariant();
            if (!BranchSalesPeriods.IsValid(p)) return (null, "بازه باید هفته جاری، ماه جاری، سال جاری یا سالانه باشد.", 400);

            var fid = facilityId is > 0 ? facilityId.Value : user.FacilityId;
            // فقط ادمین کل بدون شعبه انتخاب می‌کند؛ کاربر شعبه‌ی بی‌شعبه هیچ داده‌ای نمی‌بیند
            if (fid <= 0 && user.Role != BranchRoles.SuperAdmin) return (null, "حساب شما به هیچ شعبه‌ای وصل نیست؛ با مدیر سیستم تماس بگیرید.", 403);
            if (fid > 0 && !user.CanAccessFacility(fid)) return (null, "به داده‌ی این شعبه دسترسی ندارید.", 403);

            var settings = await _pricing.GetAsync(ct);
            var res = new BranchSalesShippedResponse
            {
                FacilityId = fid > 0 ? fid : 0,
                Currency = settings.Currency,
                CurrencyDivisor = ExcelExportService.CurrencyDivisor(settings.Currency)
            };

            // نگاشت شعبه‌ی ERP → dbo.Branches: همان BranchFacilityMap فاکتورهای انتقال (ردیف فعال مقدم، سپس کوچک‌ترین Id)
            var branches = await _db.Branches.AsNoTracking().Where(b => b.ErpFacilityId != null).ToListAsync(ct);
            var byFacility = BranchFacilityMap.Build(branches);

            if (user.Role == BranchRoles.SuperAdmin)
            {
                res.Facilities = byFacility.Values
                    .Where(b => user.CanAccessFacility(b.ErpFacilityId!.Value) && (b.IsActive || b.ErpFacilityId == fid))
                    .OrderBy(b => b.Title)
                    .Select(b => new BranchSalesFacilityOption { FacilityId = b.ErpFacilityId!.Value, Title = b.Title })
                    .ToList();
            }

            if (fid <= 0)
            {
                res.NeedsFacility = true;
                return (res, null, 200);
            }
            if (!byFacility.TryGetValue(fid, out var branch)) return (res, null, 200);
            res.HasBranch = true;

            var (data, err) = await _comparison.GetBranchViewAsync(new BranchSalesShippedQuery
            {
                BranchId = branch.Id, Period = p, IncludeCredit = credit, IncludeStaffMeal = meal, Today = today
            }, ct);
            if (data == null) return (null, err, 400);
            res.Data = data;
            return (res, null, 200);
        }
    }
}
