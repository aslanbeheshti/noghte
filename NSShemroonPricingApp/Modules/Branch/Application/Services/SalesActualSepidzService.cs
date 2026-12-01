using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSSemroonBranchApp.Application.Services
{
    public interface ISalesActualSepidzService
    {
        Task<SalesActualSepidzResultDto> FetchAsync(CurrentUserInfo user, SalesActualSepidzRequest request);
    }

    /// <summary>
    /// «محاسبات فروش ← فروش واقعی ← دریافت از سپیدز» (پلن plan-ns-shemroon-branch-sales-actual-sepidz، ۲۰۲۶-۱۱-۲۲).
    /// فروش یک شعبه در یک روز از سپیدز (پل IConsumptionVarianceSource، فقط خواندن) → یک SalesActualEntry برای هر PFA:
    /// فقط اتصال تأییدشده؛ چند کالای سپیدز با یک PFA جمع می‌شوند؛ «نادیده» بی‌صدا رد می‌شود؛ بدون اتصال/تأییدنشده ذخیره نمی‌شود و در نتیجه فهرست می‌شود.
    /// فی = جمع ناخالص ÷ جمع مقدار همان روز (SepidzItemSales). واحد/دسته/محصول = همان متادیتای ERP ایمپورت اکسل (فقط GET).
    /// جایگزینی کامل روز در یک تراکنش، فقط بعد از موفقیت دریافت و نگاشت؛ روزی که ردیف دارد بدون confirmReplace + confirmedCount برابر تعداد فعلی = ۴۰۹ confirm_replace (Serializable، خطای هم‌زمانی = ۴۰۹ save_failed).
    /// هیچ نوشتنی در ERP یا سپیدز نیست.
    /// </summary>
    public class SalesActualSepidzService : ISalesActualSepidzService
    {
        public const string EmptyMessage = "فروشی در سپیدز یافت نشد؛ فروش این روز تغییری نکرد.";
        public const string NothingMappedMessage = "هیچ کالای فروخته‌شده‌ای اتصال تأییدشده به کالای ERP ندارد؛ فروش این روز تغییری نکرد. «نگاشت کالاهای سپیدز» را در پنل مرکزی کامل کنید.";
        public const string SepidzUnavailableMessage = "ارتباط با سرور سپیدز برقرار نشد؛ فروش این روز تغییری نکرد. کمی بعد دوباره تلاش کنید.";
        public const string SepidzDayFailedMessage = "دریافت فروش این روز از سپیدز ناموفق بود؛ فروش این روز تغییری نکرد. کمی بعد دوباره تلاش کنید.";
        public const string DayClosedMessage = "این روز بسته شده — برای دریافت دوباره‌ی فروش، ابتدا باید توسط ادمین کل باز شود.";
        public const string ErpMetadataFailedMessage = "خواندن مشخصات کالاها از ERP ناموفق بود؛ فروش این روز تغییری نکرد. کمی بعد دوباره تلاش کنید.";
        public const string NothingToSaveMessage = "در فروش سپیدز این روز کالای قابل ثبتی نبود (فقط کالاهای «نادیده» یا با جمع مقدار صفر/مرجوعی)؛ فروش این روز تغییری نکرد.";
        public const string SaveFailedMessage = "هم‌زمان در حال ثبت فروش این روز است؛ دوباره تلاش کنید.";
        public const string RecomputeHint = "مصرف مواد این روز را دوباره محاسبه کنید.";

        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpFactory;
        private readonly IFacilityErpCredentialResolver _resolver;
        private readonly IItemMetadataLookupService _metadata;
        private readonly IConsumptionVarianceSource _source;
        private readonly ILogger<SalesActualSepidzService>? _logger;
        private readonly Func<DateOnly> _today;

        public SalesActualSepidzService(
            BranchDbContext db,
            IErpClientFactory erpFactory,
            IFacilityErpCredentialResolver resolver,
            IItemMetadataLookupService metadata,
            IConsumptionVarianceSource source,
            ILogger<SalesActualSepidzService>? logger = null,
            Func<DateOnly>? today = null)
        {
            _db = db;
            _erpFactory = erpFactory;
            _resolver = resolver;
            _metadata = metadata;
            _source = source;
            _logger = logger;
            _today = today ?? TehranTime.Today;
        }

        public async Task<SalesActualSepidzResultDto> FetchAsync(CurrentUserInfo user, SalesActualSepidzRequest request)
        {
            request ??= new SalesActualSepidzRequest();
            var fid = request.FacilityId > 0 ? request.FacilityId : user.FacilityId;
            if (fid <= 0) throw new BranchOrderException(400, "facility_missing", "شعبه را انتخاب کنید.");
            if (!user.CanAccessFacility(fid)) throw new BranchOrderException(403, "forbidden", Infrastructure.Auth.FacilityScopeAttribute.DeniedMessage);
            if (request.Date is not DateOnly date) throw new BranchOrderException(400, "date_missing", "تاریخ را انتخاب کنید.");
            if (date > _today()) throw new BranchOrderException(400, "future_date", "روزهای آینده قابل انتخاب نیستند.");

            // روز بسته‌ی کاردکس (همان قاعده‌ی محاسبه‌ی مصرف): فروش آن دوباره جایگزین نمی‌شود
            if (await _db.DayClosureRecords.AnyAsync(r => r.FacilityId == fid && r.LedgerDate == date && r.IsClosed))
                throw new BranchOrderException(409, "day_closed", DayClosedMessage);

            // پیش‌بررسی جایگزینی (قبل از تماس با سپیدز): تأیید باید دقیقاً همان تعدادی باشد که کاربر دید؛ داخل تراکنش دوباره شمرده می‌شود
            var confirmed = request.ConfirmReplace ? (request.ConfirmedCount ?? -1) : 0;
            var existingCount = await _db.SalesActualEntries.CountAsync(e => e.FacilityId == fid && e.SaleDate == date);
            if (existingCount > 0 && existingCount != confirmed) throw ConfirmReplace(existingCount);

            var sepidzBranches = await _source.SepidzBranchesOfFacilityAsync(fid);
            if (sepidzBranches.Count == 0)
                throw new BranchOrderException(400, "no_sepidz_branch", ConsumptionVarianceSource.NoSepidzBranchMessage);

            SepidzFetchResult fetched;
            try
            {
                fetched = await _source.FetchDayAsync(fid, date, Trim(user.Username, 100));
            }
            catch (SepidzException ex)
            {
                throw new BranchOrderException(400, "sepidz_error", ex.Message);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                _logger?.LogWarning(ex, "SalesActual: Sepidz fetch failed for facility {FacilityId} {Date}", fid, date);
                throw new BranchOrderException(502, "sepidz_unavailable", SepidzUnavailableMessage);
            }
            if (fetched.FailedDays.Contains(date))
                throw new BranchOrderException(502, "sepidz_unavailable", SepidzDayFailedMessage);

            var sales = await _source.GetDaySalesAsync(fid, date);
            var result = new SalesActualSepidzResultDto
            {
                FacilityId = fid,
                Date = date.ToString("yyyy-MM-dd"),
                FetchedAt = sales.FetchedAt ?? DateTime.UtcNow,
                ExistingCount = existingCount,
                Warnings = fetched.Warnings?.Where(w => !string.IsNullOrWhiteSpace(w)).ToList() ?? new List<string>()
            };

            // نگاشت و جمع: فقط اتصال تأییدشده
            var byPfa = new Dictionary<int, (decimal Qty, decimal Gross, string Title)>();
            foreach (var line in sales.ItemLines)
            {
                if (line.MapState == BranchDaySaleMapStates.Ignored) continue;
                if (line.MapState != BranchDaySaleMapStates.Confirmed || line.PfaId is not int pfa)
                {
                    if (line.Quantity > 0)
                        result.Unmapped.Add(new SalesActualSepidzUnmappedDto
                        {
                            ItemNumber = line.ItemNumber,
                            ItemTitle = line.ItemTitle,
                            Quantity = line.Quantity,
                            MapState = line.MapState
                        });
                    continue;
                }
                var title = !string.IsNullOrWhiteSpace(line.PfaTitle) ? line.PfaTitle : line.ItemTitle;
                byPfa[pfa] = byPfa.TryGetValue(pfa, out var cur)
                    ? (cur.Qty + line.Quantity, cur.Gross + line.GrossTotal, cur.Title)
                    : (line.Quantity, line.GrossTotal, title);
            }
            result.UnmappedQuantity = result.Unmapped.Sum(u => u.Quantity);

            var rows = byPfa.Where(kv => kv.Value.Qty > 0).OrderBy(kv => kv.Value.Title, StringComparer.Ordinal).ToList();
            result.SkippedZeroQtyCount = byPfa.Count - rows.Count;

            if (sales.ItemLines.Count == 0 || sales.ItemLines.All(l => l.Quantity == 0))
            {
                result.Empty = true;
                result.Message = EmptyMessage;
                return result;
            }
            if (rows.Count == 0)
            {
                // فقط وقتی کالای بدون نگاشت هست، کاربر به نگاشت ارجاع داده می‌شود؛ همه «نادیده»/صفر = پیام خنثی
                result.Message = result.Unmapped.Count > 0 ? NothingMappedMessage : NothingToSaveMessage;
                return result;
            }

            // متادیتای ERP (فقط GET) — همان مسیر ایمپورت اکسل
            Dictionary<int, ItemMetadataDto> primary;
            var fallbackCache = new Dictionary<int, ItemMetadataDto?>();
            var entries = new List<SalesActualEntry>();
            IErpClient erp;
            try
            {
                erp = await ErpForAsync(user, fid);
                primary = await _metadata.GetForFacilityAsync(erp, fid);
                foreach (var (pfa, v) in rows)
                {
                    var entry = new SalesActualEntry
                    {
                        FacilityId = fid,
                        ItemId = pfa,
                        ItemName = Trim(v.Title, 300),
                        SaleDate = date,
                        QtySold = v.Qty,
                        Price = Math.Round(v.Gross / v.Qty, 2, MidpointRounding.AwayFromZero),
                        CreatedByUserId = user.UserId > 0 ? user.UserId : null
                    };
                    SalesActualImportService.ApplyMetadata(entry, await SalesActualImportService.GetMetadataAsync(erp, pfa, primary, fallbackCache));
                    entries.Add(entry);
                }
            }
            catch (BranchOrderException)
            {
                throw;
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "SalesActual: ERP metadata read failed for facility {FacilityId}", fid);
                throw new BranchOrderException(502, "erp_unavailable", ErpMetadataFailedMessage);
            }

            // جایگزینی اتمیک کل روز (Serializable: دو دریافت/آپلود هم‌زمان همان روز را با هم قاطی نمی‌کنند)
            try
            {
                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                if (await _db.DayClosureRecords.AnyAsync(r => r.FacilityId == fid && r.LedgerDate == date && r.IsClosed))
                {
                    await tx.RollbackAsync();
                    throw new BranchOrderException(409, "day_closed", DayClosedMessage);
                }
                var old = await _db.SalesActualEntries.Where(e => e.FacilityId == fid && e.SaleDate == date).ToListAsync();
                if (old.Count > 0 && old.Count != confirmed)
                {
                    await tx.RollbackAsync();
                    throw ConfirmReplace(old.Count);
                }
                if (old.Count > 0)
                {
                    _db.SalesActualEntries.RemoveRange(old);
                    await _db.SaveChangesAsync(); // حذف قبل از درج (ایندکس یکتای شعبه/کالا/روز)
                }
                _db.SalesActualEntries.AddRange(entries);
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
                result.ReplacedCount = old.Count;
            }
            catch (Exception ex) when (ex is DbUpdateException || ex is DbException)
            {
                // DbUpdateConcurrencyException هم DbUpdateException است؛ تراکنش با dispose برگردانده شده
                _logger?.LogWarning(ex, "SalesActual: Sepidz replace failed for facility {FacilityId} {Date}", fid, date);
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(409, "save_failed", SaveFailedMessage);
            }

            result.Success = true;
            result.RecomputeNeeded = true;
            result.SavedCount = entries.Count;
            result.TotalQuantity = entries.Sum(e => e.QtySold);
            var parts = new List<string> { entries.Count + " کالا از سپیدز ذخیره شد." };
            if (result.ReplacedCount > 0) parts.Add(result.ReplacedCount + " ردیف قبلی جایگزین شد.");
            if (result.Unmapped.Count > 0) parts.Add(result.Unmapped.Count + " کالا بدون نگاشت تأییدشده ذخیره نشد.");
            if (result.SkippedZeroQtyCount > 0) parts.Add(result.SkippedZeroQtyCount + " کالا با جمع مقدار صفر/منفی (مرجوعی) ذخیره نشد.");
            parts.Add(RecomputeHint);
            result.Message = string.Join(" ", parts);
            return result;
        }

        private static BranchOrderException ConfirmReplace(int count)
            => new(409, "confirm_replace", count + " ردیف فروش این روز جایگزین می‌شود؛ برای ادامه تأیید کنید.")
            {
                Details = count
            };

        /// <summary>کاربر شعبه: اکانت ERP خودش (همان ایمپورت اکسل)؛ ادمین کل: اکانت ERP یک کاربر فعال همان شعبه.</summary>
        private async Task<IErpClient> ErpForAsync(CurrentUserInfo user, int fid)
        {
            if (user.Role != BranchRoles.SuperAdmin)
            {
                if (string.IsNullOrWhiteSpace(user.ErpUsername) || string.IsNullOrEmpty(user.ErpPasswordDecrypted))
                    throw new BranchOrderException(400, "no_erp_credentials", MrpPreconditions.NoErpCredentialsMessage);
                return _erpFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            }
            var cred = await _resolver.ResolveAsync(fid);
            if (cred == null || string.IsNullOrWhiteSpace(cred.ErpUsername) || string.IsNullOrEmpty(cred.ErpPasswordDecrypted))
                throw new BranchOrderException(400, "no_facility_erp", "برای این شعبه کاربر شعبه‌ی فعالی با اکانت ERP پیدا نشد؛ ابتدا اکانت ERP یک کاربر این شعبه را ثبت کنید.");
            return _erpFactory.CreateForBranch(cred.ErpUsername, cred.ErpPasswordDecrypted);
        }

        private static string Trim(string? s, int max)
        {
            s ??= string.Empty;
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
