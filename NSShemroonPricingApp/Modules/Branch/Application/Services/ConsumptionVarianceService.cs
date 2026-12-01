using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.BackgroundJobs;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSSemroonBranchApp.Application.Services
{
    public interface IConsumptionVarianceService
    {
        Task<ConsumptionVarianceStateDto> GetStateAsync(CurrentUserInfo user, int facilityId, DateOnly? date);
        Task<ConsumptionVarianceActionResultDto> FetchSalesAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<SalesExplosionDto> PreviewAsync(CurrentUserInfo user, int facilityId, DateOnly? date);
        Task<ConsumptionVarianceActionResultDto> PostSalesIssuanceAsync(CurrentUserInfo user, PostSalesIssuanceRequest request);
        Task<ConsumptionVarianceActionResultDto> CheckSalesIssuanceAsync(CurrentUserInfo user, CheckSalesIssuanceRequest request);
        Task<ConsumptionVarianceActionResultDto> FreezeRequiredSalesAsync(CurrentUserInfo user, FreezeRequiredSalesRequest request);
        Task<ConsumptionVarianceActionResultDto> CloseSalesItemAsync(CurrentUserInfo user, CloseSalesItemRequest request);
        Task<ConsumptionVarianceActionResultDto> UndoCloseSalesItemAsync(CurrentUserInfo user, UndoCloseSalesItemRequest request);
        Task<ConsumptionVarianceActionResultDto> ComputeAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<ConsumptionVarianceActionResultDto> CloseDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<ConsumptionVarianceActionResultDto> ReopenDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<(byte[] Content, string FileName)> ExportExcelAsync(CurrentUserInfo user, int facilityId, DateOnly? date);
        Task<(byte[] Content, string FileName)> ExportPreviewExcelAsync(CurrentUserInfo user, int facilityId, DateOnly? date);
    }

    /// <summary>
    /// «انحراف مصرف روزانه» فاز ۱ (پلن plan-ns-shemroon-branch-consumption-variance، ۲۰۲۶-۱۱-۲۲). مرحله‌ها برای هر شعبه و روز:
    /// ۱) دریافت فروش سپیدز همان شعبه و روز (فقط خواندن)؛ ۲) شکستن لایه‌ی ۱ BOM فروش با کانال و تبدیل واحد (ConsumptionVarianceExplosion)؛
    /// ۳) حواله‌ی فروش مرحله‌ای (purpose 9) از انبار شعبه، ثبت + تأیید نهایی، هر مرحله تا موجودی و هم‌زمان فقط یکی (Pending/Unknown/Posted/Issued؛ ۲۰۲۶-۱۱-۲۳)؛
    /// ۴) شمارش در صفحه‌ی «شمارش انبار» (اختیاری و فقط نمایشی از ۲۰۲۶-۱۱-۲۳)؛ ۵) محاسبه‌ی انحراف = موجودی زنده‌ی ERP − (ابتدا + رسید − حواله − فروش)
    /// (پلن variance-erp-stock-basis)؛ ۶) بستن روز.
    /// تنها نوشتن‌های ERP این سرویس: POST issuances (purpose 9) و PUT issuances/{id}/status/accept. بقیه GET.
    /// خواندن‌های فهرستی کامل‌اند (ErpIncompleteListException = هیچ چیز ذخیره نمی‌شود). «کاردکس روزانه» دست نمی‌خورد.
    /// </summary>
    public class ConsumptionVarianceService : IConsumptionVarianceService
    {
        public const int SalesPurpose = 9;
        public const string SalesIssuanceDescription = "حواله‌ی فروش روزانه (انحراف مصرف)";

        public const string NoAccessMessage = "به «انحراف مصرف روزانه» دسترسی ندارید؛ از مدیر سیستم بخواهید «دسترسی انحراف مصرف» را در مدیریت کاربران روشن کند.";
        public const string AlreadyIssuedMessage = "حواله‌ی فروش این روز ثبت شده";
        public const string InProgressMessage = "ثبت حواله‌ی فروش این روز در جریان است؛ چند لحظه بعد صفحه را تازه کنید.";
        public const string UnknownMessage = "نتیجه‌ی ثبت حواله‌ی فروش این روز نامشخص است؛ قبل از ثبت دوباره، «بررسی در ERP» را بزنید.";
        public const string DayClosedMessage = "این روز بسته شده و snapshot آن یخ زده است.";
        public const string StaleViewMessage = "ردیف‌های حواله از زمان پیش‌نمایش تغییر کرده‌اند؛ پیش‌نمایش را تازه کنید و دوباره بررسی کنید.";
        public const string SalesLockedMessage = "حواله‌ی فروش این روز ثبت شده یا در جریان است؛ فروش این روز دیگر دوباره دریافت نمی‌شود.";
        public const string SalesNotIssuedMessage = "ابتدا حواله‌ی فروش این روز را ثبت کنید (ترتیب: حواله‌ی فروش ← شمارش ← محاسبه‌ی انحراف).";
        public const string SalesNotFetchedMessage = "ابتدا فروش سپیدز این روز را دریافت کنید.";
        public const string NoCountLabel = "بدون شمارش";
        public const string NoLinesMessage = "ردیفی برای حواله‌ی فروش نیست.";

        /// <summary>Pending قدیمی‌تر از این «نامشخص» حساب می‌شود (همان StaffMeal).</summary>
        public static TimeSpan StalePendingAfter => StaffMealService.StalePendingAfter;

        /// <summary>آزادسازی روزِ نامشخص (با تأیید صریح) فقط وقتی این مدت از آخرین تلاش گذشته باشد (شاید ERP هنوز در حال ثبت است).</summary>
        public static readonly TimeSpan CheckGraceAfter = TimeSpan.FromMinutes(10);

        public const string ConfirmTodayMessage = "فروش امروز ممکن است هنوز کامل نباشد و بعد از ثبت، فروش این روز قفل می‌شود؛ برای ثبت امروز تأیید کنید.";
        public const string RecomputeNeededMessage = "از آخرین محاسبه، حواله‌ی فروش این روز تغییر کرده؛ قبل از بستن روز دوباره «محاسبه‌ی انحراف» را بزنید.";
        public const string ErpStockFailedMessage = "موجودی ERP انبار شعبه کامل خوانده نشد؛ انحراف محاسبه و ذخیره نشد. کمی بعد دوباره «محاسبه‌ی انحراف» را بزنید.";

        private static readonly JsonSerializerOptions StoreJson = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private static readonly IReadOnlyDictionary<int, string> PurposeTitles = new Dictionary<int, string>
        {
            [1] = "تولید", [2] = "ضایعات", [3] = "تست", [4] = "پرسنلی", [5] = "اصلاحی", [6] = "مرجوعی",
            [7] = "انتقال", [8] = "مازاد تولید", [9] = "فروش", [10] = "ملزومات مصرفی"
        };

        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpFactory;
        private readonly IFacilityErpCredentialResolver _resolver;
        private readonly IConsumptionVarianceSource _source;
        private readonly ILogger<ConsumptionVarianceService>? _logger;
        private readonly Func<DateOnly> _today;
        private readonly NSShemroonPricingApp.Application.Services.ISettingsService? _settings;

        /// <param name="settings">تنظیمات قیمت‌گذاری برای «کالاهای حذف‌شده از BOM»؛ null = پیش‌فرض تنظیم (۱۰۱۲۰۰۱ آب شرب).</param>
        public ConsumptionVarianceService(
            BranchDbContext db,
            IErpClientFactory erpFactory,
            IFacilityErpCredentialResolver resolver,
            IConsumptionVarianceSource source,
            ILogger<ConsumptionVarianceService>? logger = null,
            Func<DateOnly>? today = null,
            NSShemroonPricingApp.Application.Services.ISettingsService? settings = null)
        {
            _db = db;
            _erpFactory = erpFactory;
            _resolver = resolver;
            _source = source;
            _logger = logger;
            _today = today ?? TehranTime.Today;
            _settings = settings;
        }

        // ------------------------------------------------------------------ وضعیت (بدون ERP)

        public async Task<ConsumptionVarianceStateDto> GetStateAsync(CurrentUserInfo user, int facilityId, DateOnly? date)
        {
            EnsureAccess(user);
            var day = date ?? _today();
            var state = new ConsumptionVarianceStateDto
            {
                Date = Iso(day),
                Today = Iso(_today()),
                IsAdmin = user.Role == BranchRoles.SuperAdmin,
                Facilities = user.Role == BranchRoles.SuperAdmin
                    ? Facility.All.Where(f => user.CanAccessFacility(f.Id) && f.Id != FacilityIds.CentralWarehouse)
                        .Select(f => new ConsumptionVarianceFacilityOption { Id = f.Id, Name = f.Name }).ToList()
                    : new List<ConsumptionVarianceFacilityOption>()
            };
            var fid = facilityId > 0 ? facilityId : user.FacilityId;
            if (fid <= 0)
            {
                if (user.Role != BranchRoles.SuperAdmin) throw new BranchOrderException(403, "no_facility", MrpPreconditions.NoFacilityMessage);
                state.NeedsFacility = true;
                return state;
            }
            if (!user.CanAccessFacility(fid)) throw new BranchOrderException(403, "forbidden", Infrastructure.Auth.FacilityScopeAttribute.DeniedMessage);
            await FillStateAsync(state, fid, day);
            return state;
        }

        private async Task FillStateAsync(ConsumptionVarianceStateDto state, int fid, DateOnly date)
        {
            state.FacilityId = fid;
            state.FacilityName = Facility.All.FirstOrDefault(f => f.Id == fid)?.Name ?? ("شعبه " + fid);
            state.Date = Iso(date);
            state.CountUrl = "/branch/count.html?date=" + Iso(date);

            var sales = await _source.GetDaySalesAsync(fid, date);
            state.HasSepidzBranch = sales.SepidzBranchIds.Count > 0;
            state.HasItemSales = sales.HasItemSales;
            state.HasChannelSales = sales.HasChannelSales;
            state.SalesQuantity = sales.HasChannelSales ? sales.ChannelSalesQuantity : sales.ItemSalesQuantity;
            state.SoldItemCount = sales.Lines.Select(l => l.ItemNumber).Distinct().Count();

            var counted = await _db.InventoryCountEntries.AsNoTracking()
                .Where(c => c.FacilityId == fid && c.WorkingDate == date && c.IsConfirmed).CountAsync();
            state.CountConfirmed = counted > 0;
            state.CountedItemCount = counted;

            var day = await _db.ConsumptionVarianceDays.AsNoTracking().Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            state.SalesIssuanceStatus = StatusKey(day == null ? SalesIssuanceStatus.None : Effective(day));
            state.SalesIssuanceLabel = StatusLabel(day == null ? SalesIssuanceStatus.None : Effective(day));
            if (day == null)
            {
                state.SalesFetchedAt = sales.FetchedAt;
                return;
            }

            state.DayStatus = day.Status == ConsumptionVarianceDayStatus.Closed ? "closed" : "open";
            state.SalesFetchedAt = day.SalesFetchedAt ?? sales.FetchedAt;
            state.SalesFetchedBy = day.SalesFetchedBy;
            state.SalesIssuanceReferenceNo = day.SalesIssuanceReferenceNo;
            state.SalesIssuanceAt = day.SalesIssuanceAt;
            state.SalesLineCount = ReadLines(day.SalesLinesJson).Count;
            state.ComputedAt = day.ComputedAt;
            state.ComputedBy = day.ComputedBy;
            state.CountedExists = day.CountedExists;
            state.ErpStockReadAt = day.ErpStockReadAt;
            state.ClosedAt = day.ClosedAt;
            state.ClosedBy = day.ClosedBy;
            state.ReopenedAt = day.ReopenedAt;
            state.ReopenedBy = day.ReopenedBy;
            state.Warnings = ReadWarnings(day.WarningsJson);
            state.Skipped = ReadSkipped(day.SkippedJson);

            // حواله‌ی مرحله‌ای: مرحله‌ها، «بستن بدون حواله»ها و کالاهای «ناقص» (بدون ERP)
            await EnsureLegacyStageAsync(day);
            var stages = await StagesAsync(day.Id);
            var closures = await ClosuresAsync(day.Id);
            state.Stages = stages.Select(ToStageDto).ToList();
            state.Closures = closures.Select(c => new SalesItemClosureDto
            {
                ItemId = c.ItemId, ItemName = c.ItemName, UnitTitle = c.UnitTitle, ClosedQty = c.ClosedQty, Reason = c.Reason, ClosedBy = c.ClosedBy, ClosedAt = c.ClosedAt
            }).ToList();
            state.InFlightStageNo = stages.LastOrDefault(s => IsInFlight(Effective(s)))?.StageNo;
            state.NextStageNo = NextStageNo(stages);
            state.AnyStageIssued = stages.Any(s => Effective(s) == SalesIssuanceStatus.Issued);
            state.RequiredFrozen = IsFrozen(day, stages);
            state.SalesLinesFrozenAt = day.SalesLinesFrozenAt;
            state.SalesLinesFrozenBy = day.SalesLinesFrozenBy;
            var items = state.RequiredFrozen
                ? BuildStageItems(ReadLines(day.SalesLinesJson), stages, closures, null)
                : new List<SalesStageItemDto>();
            state.ShortItems = items.Where(i => i.RemainingQty > 0).ToList();
            var byItem = items.ToDictionary(i => i.ItemId);

            state.Lines = day.Lines.OrderBy(l => l.ItemName, StringComparer.Ordinal).Select(l =>
            {
                var dto = ToDto(l);
                if (dto.NotIssuedQty is > 0)
                    dto.NotIssuedTag = NotIssuedTagOf(dto.IssuedSalesQty ?? 0m, byItem.TryGetValue(l.ItemId, out var it) ? it : null);
                return dto;
            }).ToList();
            state.NotIssuedItemCount = state.Lines.Count(l => l.NotIssuedQty is > 0);
            var amounts = state.Lines.Where(l => l.VarianceAmount.HasValue).Select(l => l.VarianceAmount!.Value).ToList();
            state.TotalVarianceAmount = amounts.Count == 0 ? null : amounts.Sum();
        }

        // ------------------------------------------------------------------ ۱) دریافت فروش سپیدز

        public async Task<ConsumptionVarianceActionResultDto> FetchSalesAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var existing = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            if (existing?.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
            if (existing != null && (existing.SalesIssuanceStatus != SalesIssuanceStatus.None || existing.SalesLinesFrozenAt != null))
                throw new BranchOrderException(409, "sales_locked", SalesLockedMessage);

            SepidzFetchResult fetched;
            try
            {
                fetched = await _source.FetchDayAsync(fid, date, Trim(user.Username, 100));
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                // خطای شبکه‌ی سپیدز نباید «ERP در دسترس نیست» نمایش داده شود
                _logger?.LogWarning(ex, "ConsumptionVariance: Sepidz fetch failed for facility {FacilityId} {Date}", fid, date);
                throw new BranchOrderException(502, "sepidz_unavailable", "ارتباط با سرور سپیدز برقرار نشد؛ کمی بعد دوباره تلاش کنید.");
            }

            var day = await GetOrCreateDayAsync(fid, date);
            day.SalesFetchedAt = DateTime.UtcNow;
            day.SalesFetchedBy = Trim(user.Username, 100);
            // فروش دوباره دریافت شد: محاسبه‌ی قبلی دیگر معتبر نیست (بستن روز تا محاسبه‌ی دوباره بسته)
            day.ComputedAt = null;
            day.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            var result = new ConsumptionVarianceActionResultDto
            {
                Message = "فروش سپیدز " + TehranTime.ToJalali(date) + " دریافت شد (" + fetched.Rows + " ردیف کالا).",
                Warnings = fetched.Warnings.ToList()
            };
            result.State = await GetStateAsync(user, fid, date);
            return result;
        }

        // ------------------------------------------------------------------ ۲) پیش‌نمایش مرحله (شکستن BOM + موجودی زنده)

        /// <summary>
        /// پیش‌نمایش مرحله‌ی بعدی حواله‌ی فروش (پلن variance-staged-issuance، ۲۰۲۶-۱۱-۲۳). Lines = «مصرف طبق فروش» (شکستن روز؛ بعد از ثبت
        /// مرحله‌ی ۱ همان ردیف‌های یخ‌زده و دیگر BOM خوانده نمی‌شود)؛ Items = مصرف / صادرشده / بسته / باقی‌مانده / موجودی ERP / این مرحله / وضعیت؛
        /// StageLines = ردیف‌های همین مرحله = min(باقی‌مانده، max(موجودی، ۰)) و LinesHash هش آن‌ها. فقط GET.
        /// </summary>
        public async Task<SalesExplosionDto> PreviewAsync(CurrentUserInfo user, int facilityId, DateOnly? date)
        {
            EnsureAccess(user);
            var (fid, day) = Target(user, facilityId, date);
            var record = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == day);
            await EnsureLegacyStageAsync(record);
            var stages = record == null ? new List<ConsumptionVarianceIssuance>() : await StagesAsync(record.Id);
            var closures = record == null ? new List<ConsumptionVarianceItemClosure>() : await ClosuresAsync(record.Id);

            SalesExplosionDto dto;
            IErpClient? erp = null;
            if (record != null && IsFrozen(record, stages))
            {
                // مصرف طبق فروش یخ‌زده؛ موجودی باز هم زنده خوانده می‌شود. نبودن اکانت ERP = فقط هشدار (ثبت ممکن نیست).
                dto = new SalesExplosionDto
                {
                    FacilityId = fid,
                    Date = Iso(day),
                    Lines = ReadLines(record!.SalesLinesJson),
                    Skipped = ReadSkipped(record.SkippedJson),
                    Locked = true,
                    StockLabel = CurrentStockLabel
                };
                if (dto.Lines.Count > 0)
                {
                    try { erp = await ErpForAsync(user, fid); }
                    catch (BranchOrderException ex) { SetStockFailed(dto, ex.Message); }
                }
            }
            else
            {
                erp = await ErpForAsync(user, fid);
                dto = await BuildExplosionAsync(erp, fid, day);
                dto.StockLabel = ErpStockLabel;
            }
            var stock = erp != null ? await AttachStockAsync(erp, fid, dto) : null;
            ApplyStagePlan(dto, record, stages, closures, stock);
            return dto;
        }

        public const string ErpStockLabel = "موجودی ERP";
        public const string CurrentStockLabel = "موجودی فعلی";
        public const string StockReadFailedMessage = "موجودی ERP خوانده نشد";
        public const string ShortageLabel = "کسری";

        /// <summary>
        /// برنامه‌ی مرحله روی پیش‌نمایش: مرحله‌ی در جریان (ردیف‌های ثبت‌شده‌اش؛ Posted = فقط تأیید) یا مرحله‌ی بعد (ردیف‌های پیشنهادی)،
        /// Items با وضعیت هر کالا و دلیل بسته بودن دکمه.
        /// </summary>
        private static void ApplyStagePlan(SalesExplosionDto dto, ConsumptionVarianceDay? record, List<ConsumptionVarianceIssuance> stages,
                                           List<ConsumptionVarianceItemClosure> closures, Dictionary<int, decimal?>? stock)
        {
            dto.Stages = stages.Select(ToStageDto).ToList();
            dto.RequiredHash = ConsumptionVarianceExplosion.Hash(dto.Lines);
            var inFlight = stages.LastOrDefault(s => IsInFlight(Effective(s)));
            var items = BuildStageItems(dto.Lines, stages, closures, inFlight == null ? stock : null);
            if (inFlight != null && stock != null)
                foreach (var it in items) it.ErpStockQty = stock.TryGetValue(it.ItemId, out var q) ? q : 0m;
            dto.Items = items;
            dto.StageNo = inFlight?.StageNo ?? NextStageNo(stages);
            dto.StageInFlight = inFlight != null;
            if (inFlight != null)
            {
                var status = Effective(inFlight);
                if (status != SalesIssuanceStatus.Posted)
                {
                    // مرحله‌ی Pending/Unknown: ردیف‌هایش هنوز «صادرشده» حساب نمی‌شوند؛ کالاهایش «در جریان» (نه «ناقص»)
                    var inFlightItems = ReadLines(inFlight.LinesJson).Select(l => l.ItemId).ToHashSet();
                    foreach (var it in items.Where(i => i.Status == "short" && inFlightItems.Contains(i.ItemId)))
                    {
                        it.Status = "inflight";
                        it.StatusLabel = InFlightLabel;
                    }
                }
                dto.StageLines = ReadLines(inFlight.LinesJson);
                dto.LinesHash = inFlight.LinesHash ?? ConsumptionVarianceExplosion.Hash(dto.StageLines);
                dto.CanPost = status == SalesIssuanceStatus.Posted && record?.Status == ConsumptionVarianceDayStatus.Open;
                dto.BlockReason = status switch
                {
                    SalesIssuanceStatus.Posted => null,
                    SalesIssuanceStatus.Unknown => UnknownMessage,
                    _ => InProgressMessage
                };
            }
            else
            {
                dto.StageLines = StageLinesOf(items);
                dto.LinesHash = ConsumptionVarianceExplosion.Hash(dto.StageLines);
                if (dto.BlockReason == null)
                {
                    if (record?.Status == ConsumptionVarianceDayStatus.Closed) dto.BlockReason = DayClosedMessage;
                    else if (items.All(i => i.RemainingQty <= 0)) dto.BlockReason = stages.Count > 0 ? AlreadyIssuedMessage : NoLinesMessage;
                    else if (stock == null) dto.BlockReason = StockRequiredMessage;
                    else if (dto.StageLines.Count == 0) dto.BlockReason = NothingInStockMessage;
                }
                dto.CanPost = dto.BlockReason == null;
                // تصمیم کاربر ۲۰۲۶-۱۱-۲۳: مرحله‌ی ۱ بدون هیچ موجودی ⇒ «تثبیت مصرف بدون حواله» (بدون نوشتن ERP)
                dto.CanFreeze = dto.BlockReason == NothingInStockMessage && record?.Status != ConsumptionVarianceDayStatus.Closed
                                && !(record != null && IsFrozen(record, stages));
            }
            dto.ShortItemCount = items.Count(i => i.Status == "short");
        }

        /// <summary>
        /// موجودی فعلی انبار شعبه (GET inventory-items، BranchInventoryReader) به واحد هر ردیف (بدون ردیف موجودی = ۰؛ واحد بی‌تبدیل = null).
        /// خروجی null = خواندن نشد (فهرست ناقص یا خطای خواندن). سه رقم اعشار به سمت صفر (هرگز بیش از موجودی واقعی).
        /// </summary>
        private async Task<(Dictionary<int, decimal?>? Stock, string? Failure, List<string> Unconverted)> ReadStockAsync(IErpClient erp, int fid, IReadOnlyList<SalesIssuanceLineDto> lines)
        {
            var unconverted = new List<string>();
            try
            {
                var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erp, fid);
                if (!read.Complete) return (null, read.IncompleteReason ?? ErpPagedReader.IncompleteWarning, unconverted);
                var rows = new Dictionary<int, (decimal Qty, int UnitId)>();
                foreach (var el in read.Rows)
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp) || idProp.ValueKind != JsonValueKind.Number || !idProp.TryGetInt32(out var id)) continue;
                    var qty = el.TryGetProperty("onHandQty", out var q) && q.ValueKind == JsonValueKind.Number && q.TryGetDecimal(out var qd) ? qd : 0m;
                    var unit = el.TryGetProperty("unitId", out var u) && u.ValueKind == JsonValueKind.Number && u.TryGetInt32(out var ui) ? ui : 0;
                    rows.TryAdd(id, (qty, unit));
                }

                var rates = new Dictionary<(int From, int To), decimal?>();
                var stock = new Dictionary<int, decimal?>();
                foreach (var line in lines)
                {
                    if (stock.ContainsKey(line.ItemId)) continue;
                    decimal? onHand = 0m;
                    if (rows.TryGetValue(line.ItemId, out var s))
                    {
                        onHand = s.Qty;
                        if (s.UnitId > 0 && line.UnitId > 0 && s.UnitId != line.UnitId)
                        {
                            if (!rates.TryGetValue((s.UnitId, line.UnitId), out var rate))
                                rates[(s.UnitId, line.UnitId)] = rate = await ConsumptionVarianceErp.ConversionRateAsync(erp, s.UnitId, line.UnitId);
                            onHand = rate is > 0 ? s.Qty * rate.Value : null;
                            if (onHand == null) unconverted.Add(line.ItemName);
                        }
                    }
                    stock[line.ItemId] = onHand == null ? null : Math.Round(onHand.Value, ConsumptionVarianceExplosion.QtyDecimals, MidpointRounding.ToZero);
                }
                return (stock, null, unconverted);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "ConsumptionVariance: branch stock read failed for facility {FacilityId}", fid);
                return (null, null, unconverted);
            }
        }

        /// <summary>
        /// موجودی فعلی کنار هر ردیف «مصرف طبق فروش»: ErpStockQty و StockDiff = موجودی − مصرف (منفی = کسری). خطای خواندن = ستون‌ها خالی + هشدار؛
        /// پیش‌نمایش کار می‌کند ولی مرحله ساخته نمی‌شود. خروجی = موجودی هر کالا برای برنامه‌ی مرحله (null = خوانده نشد).
        /// </summary>
        private async Task<Dictionary<int, decimal?>?> AttachStockAsync(IErpClient erp, int fid, SalesExplosionDto dto)
        {
            if (dto.Lines.Count == 0) return null;
            var (stock, failure, unconverted) = await ReadStockAsync(erp, fid, dto.Lines);
            if (stock == null)
            {
                SetStockFailed(dto, failure);
                return null;
            }
            foreach (var line in dto.Lines)
            {
                line.ErpStockQty = stock.TryGetValue(line.ItemId, out var q) ? q : 0m;
                line.StockDiff = line.ErpStockQty == null ? null : line.ErpStockQty.Value - line.Qty;
            }
            dto.StockAvailable = true;
            dto.StockReadAt = DateTime.UtcNow;
            dto.ShortageCount = dto.Lines.Count(l => l.StockDiff < 0);
            if (unconverted.Count > 0)
                dto.Warnings.Add("موجودی ERP این کالاها با واحد دیگری است و ضریب تبدیل پیدا نشد (ستون موجودی خالی): " + string.Join("، ", unconverted));
            return stock;
        }

        private static void SetStockFailed(SalesExplosionDto dto, string? detail)
        {
            foreach (var l in dto.Lines) { l.ErpStockQty = null; l.StockDiff = null; }
            dto.StockAvailable = false;
            dto.StockReadAt = null;
            dto.ShortageCount = 0;
            dto.StockWarning = StockReadFailedMessage + (string.IsNullOrWhiteSpace(detail) ? "" : " (" + detail + ")");
            dto.Warnings.Add(dto.StockWarning);
        }

        /// <summary>فروش ذخیره‌شده + خواندن BOM/کاتالوگ/تبدیل از ERP + شکستن لایه‌ی ۱.</summary>
        private async Task<SalesExplosionDto> BuildExplosionAsync(IErpClient erp, int fid, DateOnly date)
        {
            var dto = new SalesExplosionDto { FacilityId = fid, Date = Iso(date) };
            var sales = await _source.GetDaySalesAsync(fid, date);
            string? block = null;
            if (sales.SepidzBranchIds.Count == 0) block = ConsumptionVarianceSource.NoSepidzBranchMessage;
            else if (!sales.HasItemSales && !sales.HasChannelSales) block = SalesNotFetchedMessage;
            else if (!sales.HasChannelSales)
                block = "فروش به تفکیک کانال این روز ذخیره نشده است؛ «دریافت فروش سپیدز» را دوباره بزنید.";
            else if (sales.HasItemSales && sales.ItemSalesQuantity != sales.ChannelSalesQuantity)
                dto.Warnings.Add("جمع فروش به تفکیک کانال (" + Num(sales.ChannelSalesQuantity) + ") با خلاصه‌ی فروش کالا (" + Num(sales.ItemSalesQuantity) +
                                 ") برابر نیست؛ مبنای حواله فروش به تفکیک کانال است.");

            var soldPfas = sales.Lines.Where(l => l.PfaId != null && l.Quantity != 0).Select(l => l.PfaId!.Value).Distinct().OrderBy(x => x).ToList();
            var catalog = new ExplosionCatalog();
            if (block == null && soldPfas.Count > 0)
            {
                catalog = await ReadCatalogForAsync(erp, fid, date, soldPfas);
                catalog.ExcludedCodes = await BomExclusion.LoadAsync(_settings);
                foreach (var pair in ConsumptionVarianceExplosion.NeededConversions(sales.Lines, catalog))
                    catalog.Conversions[pair] = await ConsumptionVarianceErp.ConversionRateAsync(erp, pair.From, pair.To);
            }

            // ردیف‌های بسته‌بندی تا آخرین لایه: زیر BOMها و تبدیل‌هایشان به‌صورت تکراری خوانده می‌شوند (پلن variance-packaging-deep)
            var exploded = block == null
                ? await ExplodeWithPackagingAsync(erp, date, sales.Lines, catalog)
                : ConsumptionVarianceExplosion.Explode(new List<BranchDaySaleLine>(), catalog);
            dto.Lines = exploded.Lines;
            dto.Warnings.AddRange(exploded.Warnings);
            dto.Skipped = block == null
                ? exploded.Skipped
                : new List<SalesExplosionSkippedDto>();
            if (dto.Skipped.Count > 0)
                dto.Warnings.Add(dto.Skipped.Count + " ردیف فروش در حواله نمی‌آید (بدون اتصال تأییدشده یا بدون BOM)؛ فهرست زیر جدول.");
            dto.LinesHash = ConsumptionVarianceExplosion.Hash(dto.Lines);
            dto.BlockReason = block ?? (dto.Lines.Count == 0 ? NoLinesMessage : null);
            dto.CanPost = dto.BlockReason == null;
            return dto;
        }

        private static async Task<ExplosionCatalog> ReadCatalogForAsync(IErpClient erp, int fid, DateOnly date, List<int> soldPfas)
        {
            // BOMهای روز: برای هر PFA فروخته‌شده BOM پکیج فروش (۳/۴) مقدم، بعد جدیدترین (تاریخ اعمال، نسخه، شناسه) مثل موتور قیمت‌گذاری
            var sold = soldPfas.ToHashSet();
            // همه‌ی BOMهای روز نگه داشته می‌شوند (DayBoms) تا زیرشاخه‌ی بسته‌بندی بعداً بدون خواندن دوباره‌ی فهرست شکسته شود
            // (فروخته‌شده: پکیج فروش مقدم؛ گره‌های زیر لایه‌ی ۱ بسته‌بندی: غیر پکیج مقدم)
            var allBoms = await ConsumptionVarianceErp.ReadBomsAsync(erp, date);
            var dayBoms = ConsumptionVarianceErp.PickDayBoms(allBoms, preferSalesPackage: false);
            var boms = ConsumptionVarianceErp.PickDayBoms(allBoms.Where(b => sold.Contains(b.ProductFeatureApplicabilityId)));

            var ingredients = await ReadIngredientsForAsync(erp, boms.Keys, date);

            var products = await ConsumptionVarianceErp.ReadCatalogAsync<ErpProduct>(erp, "products");
            var pfas = await ConsumptionVarianceErp.ReadCatalogAsync<ErpPfa>(erp, "product-feature-applicabilities");
            var stock = await DailyInventorySnapshotService.GetInventoryAsOfDateAsync(erp, fid, date);
            return new ExplosionCatalog
            {
                Boms = boms,
                DayBoms = dayBoms,
                Ingredients = ingredients,
                Products = products.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First()),
                Pfas = pfas.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First()),
                StockPfas = stock.Keys.ToHashSet()
            };
        }

        /// <summary>اجزای (لایه‌ی بعد) BOM روز چند PFA، حداکثر ۴ هم‌زمان؛ فهرست ناقص = ErpIncompleteListException.</summary>
        private static async Task<Dictionary<int, List<ErpIngredient>>> ReadIngredientsForAsync(IErpClient erp, IEnumerable<int> pfaIds, DateOnly date)
        {
            var ingredients = new System.Collections.Concurrent.ConcurrentDictionary<int, List<ErpIngredient>>();
            using (var gate = new SemaphoreSlim(4))
            {
                await Task.WhenAll(pfaIds.Distinct().Select(async pfa =>
                {
                    await gate.WaitAsync();
                    try { ingredients[pfa] = await ConsumptionVarianceErp.ReadIngredientsAsync(erp, pfa, date); }
                    finally { gate.Release(); }
                }));
            }
            return ingredients.ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        /// <summary>
        /// شکستن با خواندن تکراری زیرشاخه‌ی بسته‌بندی: Explode → اجزای PFAهای در انتظار و تبدیل‌های لازم خوانده می‌شوند → دوباره،
        /// تا چیزی در انتظار نماند. هر دور حداقل یک لایه پایین‌تر می‌رود و Explode بیش از MaxPackagingDepth لایه را خطا می‌دهد،
        /// پس تعداد دورها محدود است؛ سقف دور (پیش‌فرض ۲ × MaxPackagingDepth + ۲) هم برای اطمینان. خواندن ناقص = استثنا (هرگز نتیجه‌ی ناقص).
        /// </summary>
        internal static async Task<ExplosionResult> ExplodeWithPackagingAsync(IErpClient erp, DateOnly date, IReadOnlyList<BranchDaySaleLine> sales, ExplosionCatalog catalog,
                                                                             int? maxRounds = null)
        {
            var cap = maxRounds ?? 2 * ConsumptionVarianceExplosion.MaxPackagingDepth + 2;
            for (var round = 0; ; round++)
            {
                var exploded = ConsumptionVarianceExplosion.Explode(sales, catalog);
                if (exploded.Complete) return exploded;
                if (round >= cap)
                    throw new BranchOrderException(422, "bom_too_deep",
                        "شکستن BOM بسته‌بندی از " + ConsumptionVarianceExplosion.MaxPackagingDepth + " لایه بیشتر شد؛ حواله‌ی فروش ساخته نشد. BOM کالاهای بسته‌بندی را در ERP بررسی کنید.");

                var pending = exploded.PendingBomPfas.Where(p => !catalog.Ingredients.ContainsKey(p)).OrderBy(p => p).ToList();
                foreach (var (pfa, ings) in await ReadIngredientsForAsync(erp, pending, date))
                {
                    catalog.Boms[pfa] = catalog.DayBoms[pfa];
                    catalog.Ingredients[pfa] = ings;
                }
                foreach (var pair in exploded.PendingConversions.Where(p => !catalog.Conversions.ContainsKey(p)))
                    catalog.Conversions[pair] = await ConsumptionVarianceErp.ConversionRateAsync(erp, pair.From, pair.To);
            }
        }

        // ------------------------------------------------------------------ ۳) حواله‌ی فروش مرحله‌ای

        public const string StageInFlightMessage = "مرحله‌ی دیگری از حواله‌ی فروش این روز هنوز تمام نشده (ثبت، تأیید نهایی یا «بررسی در ERP»)؛ اول همان را تمام کنید.";
        public const string StockRequiredMessage = "موجودی ERP انبار شعبه خوانده نشد؛ بدون موجودی، مرحله‌ی حواله ساخته نمی‌شود. کمی بعد دوباره پیش‌نمایش بگیرید.";
        public const string NothingInStockMessage = "برای کالاهای باقی‌مانده («ناقص») موجودی ERP نیست؛ بعد از رسید کالا دوباره پیش‌نمایش بگیرید، یا ادمین کل کالا را «بستن بدون حواله» کند.";
        public const string ShortLabel = "ناقص";
        public const string CompleteLabel = "کامل";
        public const string ClosedLabel = "بسته بدون حواله";
        /// <summary>برچسب کالایی که هیچ حواله‌ی فروش صادرشده‌ای ندارد (صادرشده = ۰)</summary>
        public const string NoIssuanceLabel = "بدون حواله";
        /// <summary>برچسب کالای مرحله‌ی Pending/Unknown در پیش‌نمایش</summary>
        public const string InFlightLabel = "در جریان";
        public const string NoStageMessage = "اول حواله‌ی فروش مرحله‌ی ۱ این روز را ثبت کنید (یا اگر هیچ کالایی موجودی ندارد، «تثبیت مصرف بدون حواله»).";
        public const string AlreadyFrozenMessage = "مصرف طبق فروش این روز قبلاً یخ زده است (با حواله یا «تثبیت مصرف بدون حواله»).";
        public const string StockAvailableMessage = "برای بعضی کالاها موجودی ERP هست؛ به‌جای تثبیت، «صدور حواله‌ی مرحله‌ی ۱» را بزنید.";

        /// <summary>توضیحات حواله‌ی مرحله در ERP (برای «بررسی در ERP» هم همین متن جست‌وجو می‌شود).</summary>
        public static string StageDescription(int stageNo) => SalesIssuanceDescription + " — مرحله‌ی " + stageNo.ToString(CultureInfo.InvariantCulture);

        /// <summary>مصرف طبق فروش یخ زده: حداقل یک مرحله هست، یا «تثبیت مصرف بدون حواله» زده شده.</summary>
        private static bool IsFrozen(ConsumptionVarianceDay day, IReadOnlyCollection<ConsumptionVarianceIssuance> stages)
            => stages.Count > 0 || day.SalesLinesFrozenAt != null;

        /// <summary>
        /// برچسب «بدون حواله»ی ردیف انحراف: بسته = «بسته بدون حواله»؛ صادرشده ۰ = «بدون حواله»؛ بخشی صادرشده و باقی‌مانده = «ناقص».
        /// </summary>
        internal static string NotIssuedTagOf(decimal issued, SalesStageItemDto? item)
        {
            if (item != null && item.RemainingQty <= 0 && item.ClosedQty > 0) return ClosedLabel;
            return issued <= 0 ? NoIssuanceLabel : ShortLabel;
        }

        /// <summary>
        /// اثر انگشت مرحله‌ها برای محاسبه و بستن روز: هر مرحله (شماره، شناسه، وضعیت خام، شناسه‌ی ERP، شماره‌ی سند، هش ردیف‌ها) + یخ‌زدن بدون حواله.
        /// </summary>
        internal static string StagesFingerprint(ConsumptionVarianceDay day, IEnumerable<ConsumptionVarianceIssuance> stages)
        {
            var text = "frozen:" + (day.SalesLinesFrozenAt != null ? "1" : "0") + ";" + string.Join(";", stages.OrderBy(s => s.StageNo).Select(s =>
                s.StageNo.ToString(CultureInfo.InvariantCulture) + "|" + s.Id.ToString(CultureInfo.InvariantCulture) + "|" + ((int)s.Status).ToString(CultureInfo.InvariantCulture) + "|" +
                (s.ErpId?.ToString(CultureInfo.InvariantCulture) ?? "") + "|" + (s.ReferenceNo ?? "").Trim() + "|" + (s.LinesHash ?? "")));
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        /// <summary>
        /// «تثبیت مصرف بدون حواله» (تصمیم کاربر ۲۰۲۶-۱۱-۲۳): وقتی مرحله‌ی ۱ ممکن نیست چون هیچ کالایی موجودی ERP ندارد، مصرف طبق فروش
        /// (شکستن تازه، هش برابر پیش‌نمایش) بدون هیچ نوشتن ERP یخ می‌زند تا محاسبه، «بستن بدون حواله» و مرحله‌های بعد ممکن شوند.
        /// داخل تراکنش با قفل ردیف روز (هم‌مسیر با گرفتن مرحله). فقط GET از ERP.
        /// </summary>
        public async Task<ConsumptionVarianceActionResultDto> FreezeRequiredSalesAsync(CurrentUserInfo user, FreezeRequiredSalesRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var erp = await ErpForAsync(user, fid);
            var day = await GetOrCreateDayAsync(fid, date);
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
            await EnsureLegacyStageAsync(day);
            if (IsFrozen(day, await StagesAsync(day.Id))) throw new BranchOrderException(409, "already_frozen", AlreadyFrozenMessage);
            if (date == _today() && !request.ConfirmToday)
                throw new BranchOrderException(400, "confirm_today", ConfirmTodayMessage);

            var built = await BuildExplosionAsync(erp, fid, date);
            if (!built.CanPost) throw new BranchOrderException(400, "nothing_to_freeze", built.BlockReason ?? NoLinesMessage);
            var requiredHash = ConsumptionVarianceExplosion.Hash(built.Lines);
            if (!string.Equals((request.RequiredHash ?? "").Trim(), requiredHash, StringComparison.Ordinal))
                throw new BranchOrderException(409, "stale_view", StaleViewMessage);
            var (stock, failure, _) = await ReadStockAsync(erp, fid, built.Lines);
            if (stock == null)
                throw new BranchOrderException(409, "stock_unavailable", StockRequiredMessage + (string.IsNullOrWhiteSpace(failure) ? "" : " (" + failure + ")"));
            if (StageLinesOf(BuildStageItems(built.Lines, Array.Empty<ConsumptionVarianceIssuance>(), Array.Empty<ConsumptionVarianceItemClosure>(), stock)).Count > 0)
                throw new BranchOrderException(409, "stock_available", StockAvailableMessage);

            var now = DateTime.UtcNow;
            var by = Trim(user.Username, 100);
            var requiredJson = JsonSerializer.Serialize(built.Lines, StoreJson);
            var skippedJson = JsonSerializer.Serialize(built.Skipped, StoreJson);
            _db.ChangeTracker.Clear();
            await using (var tx = await _db.Database.BeginTransactionAsync())
            {
                var locked = await _db.ConsumptionVarianceDays
                    .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, now));
                if (locked != 1) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
                var freshDay = await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == day.Id);
                if (IsFrozen(freshDay, await StagesAsync(day.Id)) || freshDay.SalesIssuanceStatus != SalesIssuanceStatus.None)
                    throw new BranchOrderException(409, "already_frozen", AlreadyFrozenMessage);
                await _db.ConsumptionVarianceDays.Where(d => d.Id == day.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.SalesLinesJson, requiredJson)
                    .SetProperty(d => d.SalesLinesHash, requiredHash)
                    .SetProperty(d => d.SkippedJson, skippedJson)
                    .SetProperty(d => d.SalesLinesFrozenAt, (DateTime?)now)
                    .SetProperty(d => d.SalesLinesFrozenBy, by)
                    .SetProperty(d => d.ComputedAt, (DateTime?)null));
                await tx.CommitAsync();
            }
            _db.ChangeTracker.Clear();
            _logger?.LogWarning("ConsumptionVariance: day {DayId} consumption frozen without issuance by {User}", day.Id, by);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "مصرف طبق فروش " + TehranTime.ToJalali(date) + " (" + built.Lines.Count + " کالا) بدون حواله تثبیت شد؛ همه‌ی کالاها «" + NoIssuanceLabel +
                          "» هستند. بعد از رسید کالا «صدور حواله‌ی مرحله‌ی ۱» را بزنید، یا محاسبه‌ی انحراف را انجام دهید.",
                State = await GetStateAsync(user, fid, date)
            };
        }

        /// <summary>
        /// ثبت یک مرحله (purpose 9) یا تأیید مرحله‌ی Posted. قاعده‌ها: هم‌زمان فقط یک مرحله در جریان؛ ردیف‌ها = min(باقی‌مانده، موجودی زنده)؛
        /// هش ردیف‌های همین مرحله (نمای کهنه = ۴۰۹)؛ داخل گرفتن مرحله (تراکنش با قفل ردیف روز) دوباره بررسی می‌شود که هیچ ردیفی از باقی‌مانده
        /// بیشتر نباشد. مرحله‌ی ۱ «مصرف طبق فروش» را یخ می‌زند. تنها نوشتن‌های ERP: POST issuances و PUT accept.
        /// </summary>
        public async Task<ConsumptionVarianceActionResultDto> PostSalesIssuanceAsync(CurrentUserInfo user, PostSalesIssuanceRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var erp = await ErpForAsync(user, fid);
            var day = await GetOrCreateDayAsync(fid, date);
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
            await EnsureLegacyStageAsync(day);

            var stages = await StagesAsync(day.Id);
            var inFlight = stages.LastOrDefault(s => IsInFlight(Effective(s)));
            if (inFlight != null)
            {
                if (request.StageNo is int asked && asked != inFlight.StageNo)
                    throw new BranchOrderException(409, "stage_in_flight", StageInFlightMessage, inFlight.ReferenceNo);
                // کاربر ردیف‌های مرحله‌ی دیگری را دیده بود (هش فرستاده و با مرحله‌ی در جریان نمی‌خواند): نه تأیید بی‌صدا، نه POST
                var sentHash = (request.LinesHash ?? "").Trim();
                if (sentHash.Length > 0 && !string.Equals(sentHash, inFlight.LinesHash ?? "", StringComparison.Ordinal))
                    throw new BranchOrderException(409, "stale_view", StaleViewMessage, inFlight.ReferenceNo);
                // مرحله ساخته شده و فقط تأییدش مانده: POST دوباره نه، فقط تأیید
                if (Effective(inFlight) == SalesIssuanceStatus.Posted) return await AcceptAndFinishAsync(user, erp, day, inFlight);
                throw InFlightRefusal(inFlight);
            }

            var stageNo = NextStageNo(stages);
            if (request.StageNo is int n && n != stageNo) throw new BranchOrderException(409, "stale_view", StaleViewMessage);
            var closures = await ClosuresAsync(day.Id);

            List<SalesIssuanceLineDto> required;
            var skipped = new List<SalesExplosionSkippedDto>();
            // مصرف طبق فروش: یخ‌زده (مرحله‌ی قبلی یا «تثبیت مصرف بدون حواله») یا شکستن تازه برای مرحله‌ی ۱
            var freezeNow = !IsFrozen(day, stages);
            if (freezeNow)
            {
                // امروز فقط با تأیید صریح (فروش امروز شاید کامل نباشد؛ مرحله‌ی ۱ مصرف طبق فروش روز را یخ می‌زند). روزهای گذشته بدون آن.
                if (date == _today() && !request.ConfirmToday)
                    throw new BranchOrderException(400, "confirm_today", ConfirmTodayMessage);
                var built = await BuildExplosionAsync(erp, fid, date);
                if (!built.CanPost) throw new BranchOrderException(400, "nothing_to_post", built.BlockReason ?? NoLinesMessage);
                required = built.Lines;
                skipped = built.Skipped;
                // مصرف طبق فروش باید همان پیش‌نمایش باشد (تغییر فروش کالایی که در این مرحله موجودی ندارد در هش ردیف‌های مرحله دیده نمی‌شود)
                var sentRequired = (request.RequiredHash ?? "").Trim();
                if (sentRequired.Length > 0 && !string.Equals(sentRequired, ConsumptionVarianceExplosion.Hash(required), StringComparison.Ordinal))
                    throw new BranchOrderException(409, "stale_view", StaleViewMessage);
            }
            else required = ReadLines(day.SalesLinesJson);

            if (BuildStageItems(required, stages, closures, null).All(i => i.RemainingQty <= 0))
                throw new BranchOrderException(409, "already_issued", AlreadyIssuedMessage, day.SalesIssuanceReferenceNo);

            var (stock, failure, _) = await ReadStockAsync(erp, fid, required);
            if (stock == null)
                throw new BranchOrderException(409, "stock_unavailable", StockRequiredMessage + (string.IsNullOrWhiteSpace(failure) ? "" : " (" + failure + ")"));
            var lines = StageLinesOf(BuildStageItems(required, stages, closures, stock));
            var hash = ConsumptionVarianceExplosion.Hash(lines);
            // اول نمای کهنه (کاربر چیز دیگری دیده بود)، بعد «چیزی برای این مرحله نیست»
            if (!string.Equals((request.LinesHash ?? "").Trim(), hash, StringComparison.Ordinal))
                throw new BranchOrderException(409, "stale_view", StaleViewMessage);
            if (lines.Count == 0) throw new BranchOrderException(400, "nothing_to_post", NothingInStockMessage);

            // ۱) گرفتن مرحله در یک تراکنش: قفل ردیف روز (به‌روزرسانی شرطی؛ روی SQL Server تا پایان تراکنش)، بعد دوباره‌خوانی مرحله‌ها و
            // «بستن بدون حواله»ها و بررسی «هیچ ردیف بیش از باقی‌مانده». یکتایی (روز، مرحله) درخواست هم‌زمان دوم را ۴۰۹ می‌کند.
            var now = DateTime.UtcNow;
            var stage = new ConsumptionVarianceIssuance
            {
                ConsumptionVarianceDayId = day.Id,
                StageNo = stageNo,
                Status = SalesIssuanceStatus.Pending,
                LinesJson = JsonSerializer.Serialize(lines, StoreJson),
                LinesHash = hash,
                CreatedAt = now,
                UpdatedAt = now,
                CreatedByUserId = user.UserId,
                CreatedBy = Trim(user.Username, 100)
            };
            _db.ChangeTracker.Clear();
            try
            {
                await using var tx = await _db.Database.BeginTransactionAsync();
                var locked = await _db.ConsumptionVarianceDays
                    .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, now));
                if (locked != 1) throw new BranchOrderException(409, "day_closed", DayClosedMessage);

                var fresh = await StagesAsync(day.Id);
                var freshInFlight = fresh.LastOrDefault(s => IsInFlight(Effective(s)));
                if (freshInFlight != null) throw InFlightRefusal(freshInFlight);
                if (NextStageNo(fresh) != stageNo) throw new BranchOrderException(409, "stale_view", StaleViewMessage);
                var freshDay = await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == day.Id);
                // یخ‌زدن هم‌زمان (مرحله‌ی ۱ دیگر یا «تثبیت مصرف بدون حواله») یا مصرف یخ‌زده‌ی دیگر = نمای کهنه
                if (freezeNow != !IsFrozen(freshDay, fresh)) throw new BranchOrderException(409, "stale_view", StaleViewMessage);
                var freshRequired = freezeNow ? required : ReadLines(freshDay.SalesLinesJson);
                if (!freezeNow && ConsumptionVarianceExplosion.Hash(freshRequired) != ConsumptionVarianceExplosion.Hash(required))
                    throw new BranchOrderException(409, "stale_view", StaleViewMessage);
                var remaining = BuildStageItems(freshRequired, fresh, await ClosuresAsync(day.Id), null).ToDictionary(i => i.ItemId, i => i.RemainingQty);
                if (lines.Any(l => l.Qty <= 0 || l.Qty > (remaining.TryGetValue(l.ItemId, out var r) ? r : 0m)))
                    throw new BranchOrderException(409, "stale_view", StaleViewMessage);

                _db.ConsumptionVarianceIssuances.Add(stage);
                await _db.SaveChangesAsync();
                if (freezeNow)
                {
                    var requiredJson = JsonSerializer.Serialize(required, StoreJson);
                    var requiredHash = ConsumptionVarianceExplosion.Hash(required);
                    var skippedJson = JsonSerializer.Serialize(skipped, StoreJson);
                    await _db.ConsumptionVarianceDays.Where(d => d.Id == day.Id).ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesLinesJson, requiredJson)
                        .SetProperty(d => d.SalesLinesHash, requiredHash)
                        .SetProperty(d => d.SkippedJson, skippedJson));
                }
                await _db.ConsumptionVarianceDays.Where(d => d.Id == day.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.SalesIssuanceStatus, SalesIssuanceStatus.Pending)
                    .SetProperty(d => d.SalesIssuanceByUserId, (int?)user.UserId)
                    .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                    .SetProperty(d => d.ComputedAt, (DateTime?)null));
                await tx.CommitAsync();
            }
            catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(409, "in_progress", InProgressMessage);
            }
            _db.ChangeTracker.Clear();

            // ۲) POST حواله‌ی فروش purpose 9 از انبار شعبه با «مرحله‌ی N» در توضیحات
            string response;
            try
            {
                response = await erp.PostAsync("issuances", new Dictionary<string, object?>
                {
                    ["facilityId"] = fid,
                    ["destinationFacilityId"] = null,
                    ["purpose"] = SalesPurpose,
                    ["date"] = IssuanceWriter.DateString(date),
                    ["items"] = lines.Select(l => new { productFeatureApplicabilityId = l.ItemId, unitId = l.UnitId, qty = l.Qty }).ToList(),
                    ["description"] = StageDescription(stageNo)
                });
            }
            catch (Exception ex) when (IsDefiniteFailure(ex))
            {
                // درخواست به ERP نرسید یا صریحاً رد شد: مرحله برداشته می‌شود (مرحله‌ی ۱: مصرف طبق فروش هم آزاد)
                await ReleaseStageAsync(day.Id, stage.Id, new[] { SalesIssuanceStatus.Pending });
                if (ex is Infrastructure.ErpClient.ErpException { IsAuthFailure: false } refused)
                    throw new BranchOrderException(400, "erp_refused", "خطا در ثبت حواله‌ی فروش در ERP: " +
                        (IssuanceWriter.ExtractErpErrorMessage(refused.ResponseBody ?? string.Empty) ?? refused.Message));
                throw;
            }
            catch (Exception ex)
            {
                await SetStageStatusAsync(stage, new[] { SalesIssuanceStatus.Pending }, SalesIssuanceStatus.Unknown);
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(), ex);
            }

            var errorMsg = IssuanceWriter.ExtractErpErrorMessage(response);
            if (errorMsg != null)
            {
                await ReleaseStageAsync(day.Id, stage.Id, new[] { SalesIssuanceStatus.Pending });
                throw new BranchOrderException(400, "erp_refused", "خطا در ثبت حواله‌ی فروش در ERP: " + errorMsg);
            }
            var referenceNo = IssuanceWriter.StrictReferenceNo(response);
            if (referenceNo == null)
            {
                await SetStageStatusAsync(stage, new[] { SalesIssuanceStatus.Pending }, SalesIssuanceStatus.Unknown);
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(),
                    new InvalidOperationException("پاسخ ERP شماره‌ی سند نداشت: " + Trim(response ?? string.Empty, 300)));
            }

            // ۳) بعد از گرفتن شماره: Posted (هر خطای بعدی شماره را نگه می‌دارد)
            await SetStageStatusAsync(stage, new[] { SalesIssuanceStatus.Pending }, SalesIssuanceStatus.Posted, referenceNo: Trim(referenceNo, 500));
            var posted = await _db.ConsumptionVarianceIssuances.AsNoTracking().FirstAsync(i => i.Id == stage.Id);
            return await AcceptAndFinishAsync(user, erp, day, posted);
        }

        /// <summary>۳ب) تأیید نهایی مرحله‌ی ساخته‌شده (PUT issuances/{id}/status/accept).</summary>
        private async Task<ConsumptionVarianceActionResultDto> AcceptAndFinishAsync(CurrentUserInfo user, IErpClient erp, ConsumptionVarianceDay day, ConsumptionVarianceIssuance stage)
        {
            var refNo = stage.ReferenceNo ?? string.Empty;
            // همیشه اول وضعیت فعلی حواله در ERP خوانده می‌شود: اگر قبلاً تأیید شده، PUT دوباره زده نمی‌شود
            (int Id, int? Status)? found;
            try
            {
                found = await ConsumptionVarianceErp.FindIssuanceByReferenceAsync(erp, day.FacilityId, refNo);
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "ConsumptionVariance: lookup of sales issuance {Ref} failed", refNo);
                found = null;
            }
            if (found == null)
                throw new BranchOrderException(502, "accept_pending",
                    "حواله‌ی فروش مرحله‌ی " + stage.StageNo + " ساخته شد (شماره " + refNo + ") ولی وضعیتش برای تأیید نهایی از ERP خوانده نشد؛ کمی بعد دوباره دکمه‌ی تأیید را بزنید (فقط تأیید انجام می‌شود).", refNo);
            var erpId = found.Value.Id;
            if (stage.ErpId != erpId)
                await _db.ConsumptionVarianceIssuances.Where(i => i.Id == stage.Id && i.Status == SalesIssuanceStatus.Posted)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.ErpId, (int?)erpId));

            if (found.Value.Status != ConsumptionVarianceErp.ConfirmedStatus)
            {
                string acceptResponse;
                try
                {
                    acceptResponse = await erp.PutAsync("issuances/" + erpId.ToString(CultureInfo.InvariantCulture) + "/status/accept", new { description = (string?)null });
                }
                catch (Exception ex) when (IsDefiniteFailure(ex))
                {
                    throw new BranchOrderException(400, "accept_refused",
                        "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی تأیید نهایی انجام نشد: " + ex.Message + " دوباره دکمه‌ی تأیید را بزنید (فقط تأیید انجام می‌شود).", refNo);
                }
                catch (Exception ex)
                {
                    await SetStageStatusAsync(stage, new[] { SalesIssuanceStatus.Posted }, SalesIssuanceStatus.Unknown);
                    throw new ErpWriteOutcomeUnknownException(
                        "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی پاسخ تأیید نهایی دیر رسید؛ «بررسی در ERP» را بزنید.", ex);
                }
                var acceptError = IssuanceWriter.ExtractErpErrorMessage(acceptResponse);
                if (acceptError != null)
                    throw new BranchOrderException(400, "accept_refused",
                        "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی ERP تأیید نهایی را رد کرد: " + acceptError + " بعد از رفع مشکل دوباره دکمه‌ی تأیید را بزنید (فقط تأیید انجام می‌شود).", refNo);
            }

            await SetStageStatusAsync(stage, new[] { SalesIssuanceStatus.Posted }, SalesIssuanceStatus.Issued, referenceNo: refNo, acceptedAt: DateTime.UtcNow, user: user);
            var state = await GetStateAsync(user, day.FacilityId, day.Date);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "حواله‌ی فروش مرحله‌ی " + stage.StageNo + " ثبت و تأیید نهایی شد. شماره سند: " + refNo +
                          (state.ShortItems.Count > 0 ? " — " + state.ShortItems.Count + " کالا «" + ShortLabel + "» مانده است." : ""),
                State = state
            };
        }

        /// <summary>
        /// «بررسی در ERP» برای مرحله‌ی در جریان (Unknown / Pending کهنه / Posted): با شماره‌ی سند (اگر هست) یا حواله‌های فروش «زنده»ی همان روز
        /// با توضیحات همان مرحله (مرحله‌ی ۱: متن قدیمی هم) که به مرحله‌ی دیگری تعلق ندارند. یکی = پذیرفتن؛ چند تا = ۴۰۹ (ادمین کل یکی را می‌پذیرد
        /// یا صریحاً آزاد می‌کند)؛ هیچ = آزادسازی فقط با confirmRelease و بعد از CheckGraceAfter. هرگز آزادسازی خودکار.
        /// </summary>
        public async Task<ConsumptionVarianceActionResultDto> CheckSalesIssuanceAsync(CurrentUserInfo user, CheckSalesIssuanceRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            await EnsureLegacyStageAsync(day);
            var stages = day == null ? new List<ConsumptionVarianceIssuance>() : await StagesAsync(day.Id);
            if (day == null || stages.Count == 0)
                return new ConsumptionVarianceActionResultDto { Message = "برای این روز حواله‌ی فروشی ثبت نشده است.", State = await GetStateAsync(user, fid, date) };
            var stage = stages.LastOrDefault(s => IsInFlight(Effective(s)));
            if (stage == null)
                return new ConsumptionVarianceActionResultDto { Message = AlreadyIssuedMessage + ".", State = await GetStateAsync(user, fid, date) };
            if (Effective(stage) == SalesIssuanceStatus.Pending)
                throw new BranchOrderException(409, "in_progress", InProgressMessage);

            var erp = await ErpForAsync(user, fid);
            var isAdmin = user.Role == BranchRoles.SuperAdmin;
            var adoptRef = (request.AdoptReferenceNo ?? "").Trim();
            if (adoptRef.Length > 0 && !isAdmin)
                throw new BranchOrderException(403, "admin_only", "پذیرفتن یک شماره‌ی سند مشخص فقط برای ادمین کل است.");
            string message;
            var warnings = new List<string>();
            var label = "حواله‌ی فروش مرحله‌ی " + stage.StageNo;
            if (!string.IsNullOrWhiteSpace(stage.ReferenceNo) && adoptRef.Length == 0)
            {
                var found = await ConsumptionVarianceErp.FindIssuanceByReferenceAsync(erp, fid, stage.ReferenceNo!);
                if (found == null)
                {
                    message = "حواله‌ی شماره " + stage.ReferenceNo + " در ERP پیدا نشد؛ در ERP بررسی شود.";
                }
                else
                {
                    await AdoptStageAsync(stage, found.Value.Id, stage.ReferenceNo!, found.Value.Status, null);
                    message = found.Value.Status == ConsumptionVarianceErp.ConfirmedStatus
                        ? label + " در ERP تأیید شده است."
                        : label + " در ERP ساخته شده ولی تأیید نهایی نشده؛ دکمه‌ی تأیید را بزنید تا فقط تأیید شود.";
                }
            }
            else
            {
                // سندهایی که مرحله‌ی دیگری همین روز پذیرفته، دوباره پذیرفته نمی‌شوند
                var takenIds = stages.Where(s => s.Id != stage.Id && s.ErpId != null).Select(s => s.ErpId!.Value).ToHashSet();
                var takenRefs = stages.Where(s => s.Id != stage.Id && !string.IsNullOrWhiteSpace(s.ReferenceNo)).Select(s => s.ReferenceNo!.Trim()).ToHashSet(StringComparer.Ordinal);
                bool Free(ConsumptionVarianceErp.DayDocument d) => !takenIds.Contains(d.Id) && !takenRefs.Contains(d.ReferenceNo.Trim());
                var all = (await ConsumptionVarianceErp.FindSalesIssuancesAsync(erp, fid, date)).Where(Free).ToList();
                var ours = all.Where(d => IsStageDescription(d.Description, stage.StageNo)).ToList();
                ConsumptionVarianceErp.DayDocument? pick = null;
                if (adoptRef.Length > 0)
                {
                    pick = all.FirstOrDefault(d => string.Equals(d.ReferenceNo.Trim(), adoptRef, StringComparison.Ordinal))
                           ?? throw new BranchOrderException(404, "not_found", "حواله‌ی فروش شماره " + adoptRef + " برای این شعبه و روز (و نه مرحله‌ی دیگری) در ERP پیدا نشد.");
                }
                else if (ours.Count == 1) pick = ours[0];

                if (pick != null)
                {
                    var linesJson = MismatchedLinesJson(stage.LinesJson, pick, warnings);
                    await AdoptStageAsync(stage, pick.Id, pick.ReferenceNo, pick.Status, linesJson);
                    if (linesJson != null) await WarnOverRequiredAsync(day.Id, warnings);
                    message = label + " در ERP پیدا شد (شماره " + pick.ReferenceNo + ")" +
                              (pick.Status == ConsumptionVarianceErp.ConfirmedStatus ? " و تأیید شده است." : "؛ تأیید نهایی نشده — دکمه‌ی تأیید را بزنید تا فقط تأیید شود.");
                }
                else if (ours.Count > 1 && !(isAdmin && request.ConfirmRelease))
                {
                    throw new BranchOrderException(409, "multiple_found",
                        "برای " + label + " " + ours.Count + " حواله‌ی فروش در ERP پیدا شد (" + string.Join("، ", ours.Select(x => x.ReferenceNo)) +
                        ")؛ ادمین کل باید یکی را بپذیرد یا مرحله را صریحاً آزاد کند.");
                }
                else if (!request.ConfirmRelease)
                {
                    throw new BranchOrderException(409, "confirm_release",
                        "در ERP حواله‌ی فروشی برای " + label + " پیدا نشد. اگر مطمئنید حواله‌ای ثبت نشده، آزادسازی را تأیید کنید (حداقل " +
                        (int)CheckGraceAfter.TotalMinutes + " دقیقه بعد از آخرین تلاش).");
                }
                else if (stage.UpdatedAt > DateTime.UtcNow - CheckGraceAfter)
                {
                    throw new BranchOrderException(409, "check_later",
                        "هنوز " + (int)CheckGraceAfter.TotalMinutes + " دقیقه از آخرین تلاش نگذشته؛ کمی بعد دوباره «بررسی در ERP» را بزنید.");
                }
                else
                {
                    var released = await ReleaseStageAsync(day.Id, stage.Id, new[] { SalesIssuanceStatus.Unknown, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Posted });
                    if (released == 0) throw new BranchOrderException(409, "changed", "وضعیت حواله‌ی این روز هم‌زمان عوض شد؛ صفحه را تازه کنید.");
                    _logger?.LogWarning("ConsumptionVariance: day {DayId} sales issuance stage {Stage} released by user {UserId}", day.Id, stage.StageNo, user.UserId);
                    message = stage.StageNo == 1
                        ? "روز آزاد شد؛ می‌توانید حواله‌ی فروش را دوباره ثبت کنید."
                        : "مرحله‌ی " + stage.StageNo + " آزاد شد؛ می‌توانید دوباره پیش‌نمایش بگیرید و آن را ثبت کنید.";
                }
            }
            return new ConsumptionVarianceActionResultDto { Message = message, Warnings = warnings, State = await GetStateAsync(user, fid, date) };
        }

        private static bool IsStageDescription(string? description, int stageNo)
        {
            var d = (description ?? string.Empty).Trim();
            return string.Equals(d, StageDescription(stageNo), StringComparison.Ordinal)
                   || (stageNo == 1 && string.Equals(d, SalesIssuanceDescription, StringComparison.Ordinal));
        }

        /// <summary>
        /// ردیف‌های حواله‌ی پیداشده در ERP با ردیف‌های ثبت‌شده‌ی مرحله برابرند؟ نه = JSON ردیف‌های واقعی ERP (برای ذخیره به‌عنوان ردیف‌های مرحله) + هشدار؛ بله = null.
        /// </summary>
        private static string? MismatchedLinesJson(string? storedJson, ConsumptionVarianceErp.DayDocument doc, List<string> warnings)
        {
            var stored = ReadLines(storedJson);
            var erpLines = doc.Lines.GroupBy(l => l.ItemId).Select(g => new SalesIssuanceLineDto
            {
                ItemId = g.Key,
                ItemName = stored.FirstOrDefault(s => s.ItemId == g.Key)?.ItemName ?? (string.IsNullOrEmpty(g.First().Name) ? "#" + g.Key : g.First().Name),
                UnitId = g.First().UnitId,
                UnitTitle = stored.FirstOrDefault(s => s.ItemId == g.Key)?.UnitTitle ?? string.Empty,
                Qty = Math.Round(g.Sum(x => x.Qty), ConsumptionVarianceExplosion.QtyDecimals)
            }).OrderBy(l => l.ItemName, StringComparer.Ordinal).ToList();
            if (ConsumptionVarianceExplosion.Hash(erpLines) == ConsumptionVarianceExplosion.Hash(stored)) return null;
            warnings.Add("ردیف‌های حواله‌ی " + doc.ReferenceNo + " در ERP با ردیف‌های ثبت‌شده در برنامه برابر نیست؛ ردیف‌های واقعی ERP برای همین مرحله ذخیره شد.");
            return JsonSerializer.Serialize(erpLines, StoreJson);
        }

        /// <summary>
        /// بعد از پذیرفتن ردیف‌های واقعی ERP: کالاهایی که جمع صادرشده‌شان از مصرف طبق فروش بیشتر شد، و ردیف‌هایی که واحدشان با واحد
        /// مصرف طبق فروش فرق دارد (جمع بی‌تبدیل؛ مقدار مخلوط نمی‌شود ولی باید در ERP بررسی شود) — هشدار با نام کالا.
        /// </summary>
        private async Task WarnOverRequiredAsync(int dayId, List<string> warnings)
        {
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == dayId);
            var requiredLines = ReadLines(day.SalesLinesJson);
            var required = requiredLines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
            var stages = await StagesAsync(dayId);
            var names = new Dictionary<int, string>();
            foreach (var l in requiredLines.Concat(stages.SelectMany(s => ReadLines(s.LinesJson))))
                if (!string.IsNullOrWhiteSpace(l.ItemName)) names.TryAdd(l.ItemId, l.ItemName);
            string Name(int id) => names.TryGetValue(id, out var n) ? n : "#" + id;

            var requiredUnit = requiredLines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.First().UnitId);
            var otherUnit = stages.Where(s => Effective(s) is SalesIssuanceStatus.Posted or SalesIssuanceStatus.Issued)
                .SelectMany(s => ReadLines(s.LinesJson))
                .Where(l => l.UnitId > 0 && requiredUnit.TryGetValue(l.ItemId, out var u) && u > 0 && u != l.UnitId)
                .Select(l => l.ItemId).Distinct().ToList();
            if (otherUnit.Count > 0)
                warnings.Add("واحد ردیف حواله‌ی ERP این کالاها با واحد مصرف طبق فروش فرق دارد و «صادرشده» بی‌تبدیل جمع شده؛ در ERP بررسی شود: " +
                             string.Join("، ", otherUnit.Take(10).Select(Name)) + ".");

            var issued = IssuedByItem(stages, includePosted: true);
            var over = issued.Where(kv => kv.Value > (required.TryGetValue(kv.Key, out var r) ? r : 0m)).Select(kv => Name(kv.Key)).ToList();
            if (over.Count > 0)
                warnings.Add("جمع حواله‌ی فروش " + over.Count + " کالا از مصرف طبق فروش بیشتر است (" + string.Join("، ", over.Take(10)) + ")؛ در ERP بررسی شود.");
        }

        private async Task AdoptStageAsync(ConsumptionVarianceIssuance stage, int erpId, string referenceNo, int? erpStatus, string? linesJson)
        {
            var issued = erpStatus == ConsumptionVarianceErp.ConfirmedStatus;
            var now = DateTime.UtcNow;
            var target = issued ? SalesIssuanceStatus.Issued : SalesIssuanceStatus.Posted;
            var acceptedAt = issued ? (DateTime?)now : null;
            var from = new[] { SalesIssuanceStatus.Unknown, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Posted };
            var refNo = Trim(referenceNo, 500);
            var q = _db.ConsumptionVarianceIssuances.Where(i => i.Id == stage.Id && from.Contains(i.Status));
            int rows;
            if (linesJson != null)
            {
                var hash = ConsumptionVarianceExplosion.Hash(ReadLines(linesJson));
                rows = await q.ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.ErpId, (int?)erpId)
                    .SetProperty(i => i.ReferenceNo, refNo)
                    .SetProperty(i => i.Status, target)
                    .SetProperty(i => i.LinesJson, linesJson)
                    .SetProperty(i => i.LinesHash, hash)
                    .SetProperty(i => i.AcceptedAt, i => i.AcceptedAt ?? acceptedAt)
                    .SetProperty(i => i.UpdatedAt, now));
            }
            else
            {
                rows = await q.ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.ErpId, (int?)erpId)
                    .SetProperty(i => i.ReferenceNo, refNo)
                    .SetProperty(i => i.Status, target)
                    .SetProperty(i => i.AcceptedAt, i => i.AcceptedAt ?? acceptedAt)
                    .SetProperty(i => i.UpdatedAt, now));
            }
            if (rows == 0) throw new BranchOrderException(409, "changed", "وضعیت حواله‌ی این روز هم‌زمان عوض شد؛ صفحه را تازه کنید.");
            // پذیرفتن (حتی فقط ردیف‌ها) «صادرشده» را عوض می‌کند: محاسبه بی‌اعتبار
            await _db.ConsumptionVarianceDays.Where(d => d.Id == stage.ConsumptionVarianceDayId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ComputedAt, (DateTime?)null));
            await TrySyncDaySummaryAsync(stage.ConsumptionVarianceDayId);
        }

        // ------------------------------------------------------------------ «بستن بدون حواله» (فقط ادمین کل)

        /// <summary>
        /// بستن باقی‌مانده‌ی یک کالای «ناقص» بدون حواله (دلیل الزامی). روز باید باز باشد، حداقل یک مرحله ثبت شده باشد و هیچ مرحله‌ای در جریان نباشد.
        /// مقدار بسته = باقی‌مانده‌ی همان لحظه (داخل تراکنش با قفل ردیف روز، هم‌مسیر با گرفتن مرحله). هیچ تماس ERP.
        /// </summary>
        public async Task<ConsumptionVarianceActionResultDto> CloseSalesItemAsync(CurrentUserInfo user, CloseSalesItemRequest request)
        {
            EnsureAccess(user);
            if (user.Role != BranchRoles.SuperAdmin) throw new BranchOrderException(403, "admin_only", "«بستن بدون حواله» فقط برای ادمین کل است.");
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var reason = (request.Reason ?? string.Empty).Trim();
            if (reason.Length == 0) throw new BranchOrderException(400, "reason_required", "دلیل «بستن بدون حواله» را بنویسید.");
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            if (day == null || (day.SalesIssuanceStatus == SalesIssuanceStatus.None && day.SalesLinesFrozenAt == null))
                throw new BranchOrderException(409, "no_stage", NoStageMessage);
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
            await EnsureLegacyStageAsync(day);

            var now = DateTime.UtcNow;
            SalesStageItemDto? item;
            _db.ChangeTracker.Clear();
            await using (var tx = await _db.Database.BeginTransactionAsync())
            {
                var locked = await _db.ConsumptionVarianceDays
                    .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, now));
                if (locked != 1) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
                var stages = await StagesAsync(day.Id);
                var freshDay = await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == day.Id);
                if (!IsFrozen(freshDay, stages)) throw new BranchOrderException(409, "no_stage", NoStageMessage);
                var inFlight = stages.LastOrDefault(s => IsInFlight(Effective(s)));
                if (inFlight != null) throw new BranchOrderException(409, "stage_in_flight", StageInFlightMessage, inFlight.ReferenceNo);
                var closures = await ClosuresAsync(day.Id);
                if (closures.Any(c => c.ItemId == request.ItemId))
                    throw new BranchOrderException(409, "already_closed", "این کالا قبلاً «بستن بدون حواله» شده است.");
                item = BuildStageItems(ReadLines(freshDay.SalesLinesJson), stages, closures, null).FirstOrDefault(i => i.ItemId == request.ItemId)
                       ?? throw new BranchOrderException(404, "not_found", "این کالا در «مصرف طبق فروش» این روز نیست.");
                if (item.RemainingQty <= 0) throw new BranchOrderException(409, "nothing_remaining", "این کالا باقی‌مانده‌ای برای بستن ندارد.");
                _db.ConsumptionVarianceItemClosures.Add(new ConsumptionVarianceItemClosure
                {
                    ConsumptionVarianceDayId = day.Id,
                    ItemId = item.ItemId,
                    ItemName = Trim(item.ItemName, 300),
                    UnitId = item.UnitId,
                    UnitTitle = Trim(item.UnitTitle, 100),
                    ClosedQty = item.RemainingQty,
                    Reason = Trim(reason, 500),
                    ClosedByUserId = user.UserId,
                    ClosedBy = Trim(user.Username, 100),
                    ClosedAt = now
                });
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            _db.ChangeTracker.Clear();
            _logger?.LogWarning("ConsumptionVariance: day {DayId} item {ItemId} closed without issuance ({Qty}) by {User}", day.Id, item.ItemId, item.RemainingQty, user.Username);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "«" + item.ItemName + "» (" + Num(item.RemainingQty) + " " + item.UnitTitle + ") بدون حواله بسته شد.",
                State = await GetStateAsync(user, fid, date)
            };
        }

        /// <summary>برگرداندن «بستن بدون حواله» (فقط ادمین کل، روز باز). ردیف حذف نمی‌شود، Undone می‌گیرد.</summary>
        public async Task<ConsumptionVarianceActionResultDto> UndoCloseSalesItemAsync(CurrentUserInfo user, UndoCloseSalesItemRequest request)
        {
            EnsureAccess(user);
            if (user.Role != BranchRoles.SuperAdmin) throw new BranchOrderException(403, "admin_only", "برگرداندن «بستن بدون حواله» فقط برای ادمین کل است.");
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date)
                      ?? throw new BranchOrderException(409, "not_closed", "این کالا «بستن بدون حواله» نشده است.");
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
            var now = DateTime.UtcNow;
            var by = Trim(user.Username, 100);
            // همان قفل ردیف روز که «بستن بدون حواله» و گرفتن مرحله می‌گیرند
            _db.ChangeTracker.Clear();
            await using (var tx = await _db.Database.BeginTransactionAsync())
            {
                var locked = await _db.ConsumptionVarianceDays
                    .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, now));
                if (locked != 1) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
                var rows = await _db.ConsumptionVarianceItemClosures
                    .Where(c => c.ConsumptionVarianceDayId == day.Id && c.ItemId == request.ItemId && !c.Undone)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.Undone, true)
                        .SetProperty(c => c.UndoneAt, (DateTime?)now)
                        .SetProperty(c => c.UndoneByUserId, (int?)user.UserId)
                        .SetProperty(c => c.UndoneBy, by));
                if (rows == 0) throw new BranchOrderException(409, "not_closed", "این کالا «بستن بدون حواله» نشده است.");
                await tx.CommitAsync();
            }
            _logger?.LogWarning("ConsumptionVariance: day {DayId} item {ItemId} closure undone by {User}", day.Id, request.ItemId, by);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "«بستن بدون حواله» برگردانده شد؛ کالا دوباره باقی‌مانده دارد.",
                State = await GetStateAsync(user, fid, date)
            };
        }

        // ------------------------------------------------------------------ مرحله‌ها: کمکی‌ها

        private static bool IsInFlight(SalesIssuanceStatus s) => s is SalesIssuanceStatus.Pending or SalesIssuanceStatus.Unknown or SalesIssuanceStatus.Posted;

        /// <summary>Pending مرحله قدیمی‌تر از ۱۵ دقیقه = Unknown.</summary>
        public static SalesIssuanceStatus Effective(ConsumptionVarianceIssuance s)
            => s.Status == SalesIssuanceStatus.Pending && s.UpdatedAt < DateTime.UtcNow - StalePendingAfter ? SalesIssuanceStatus.Unknown : s.Status;

        private static int NextStageNo(IReadOnlyCollection<ConsumptionVarianceIssuance> stages) => stages.Count == 0 ? 1 : stages.Max(s => s.StageNo) + 1;

        private static BranchOrderException InFlightRefusal(ConsumptionVarianceIssuance s) => Effective(s) switch
        {
            SalesIssuanceStatus.Unknown => new BranchOrderException(409, "outcome_unknown", UnknownMessage, s.ReferenceNo),
            SalesIssuanceStatus.Pending => new BranchOrderException(409, "in_progress", InProgressMessage),
            _ => new BranchOrderException(409, "stage_in_flight", StageInFlightMessage, s.ReferenceNo)
        };

        private Task<List<ConsumptionVarianceIssuance>> StagesAsync(int dayId)
            => _db.ConsumptionVarianceIssuances.AsNoTracking().Where(i => i.ConsumptionVarianceDayId == dayId).OrderBy(i => i.StageNo).ToListAsync();

        private Task<List<ConsumptionVarianceItemClosure>> ClosuresAsync(int dayId)
            => _db.ConsumptionVarianceItemClosures.AsNoTracking().Where(c => c.ConsumptionVarianceDayId == dayId && !c.Undone).OrderBy(c => c.Id).ToListAsync();

        private static SalesIssuanceStageDto ToStageDto(ConsumptionVarianceIssuance s) => new()
        {
            StageNo = s.StageNo,
            Status = StatusKey(Effective(s)),
            StatusLabel = StatusLabel(Effective(s)),
            ReferenceNo = s.ReferenceNo,
            LineCount = ReadLines(s.LinesJson).Count,
            CreatedAt = s.CreatedAt,
            CreatedBy = s.CreatedBy,
            AcceptedAt = s.AcceptedAt
        };

        /// <summary>جمع ردیف‌های مرحله‌ها به تفکیک کالا: Issued (و با includePosted، Posted هم).</summary>
        internal static Dictionary<int, decimal> IssuedByItem(IEnumerable<ConsumptionVarianceIssuance> stages, bool includePosted)
        {
            var sum = new Dictionary<int, decimal>();
            foreach (var s in stages)
            {
                var status = Effective(s);
                if (!(status == SalesIssuanceStatus.Issued || (includePosted && status == SalesIssuanceStatus.Posted))) continue;
                foreach (var l in ReadLines(s.LinesJson)) sum[l.ItemId] = (sum.TryGetValue(l.ItemId, out var q) ? q : 0m) + l.Qty;
            }
            return sum;
        }

        /// <summary>
        /// کالاهای مرحله: صادرشده = Posted+Issued، بسته = «بستن بدون حواله»های فعال، باقی‌مانده = مصرف − صادرشده − بسته (حداقل ۰)،
        /// این مرحله = min(باقی‌مانده، max(موجودی، ۰)) (stock null = خوانده نشد ⇒ ۰؛ کالای بدون ردیف موجودی = ۰؛ واحد بی‌تبدیل = ۰).
        /// </summary>
        internal static List<SalesStageItemDto> BuildStageItems(IReadOnlyList<SalesIssuanceLineDto> required, IReadOnlyList<ConsumptionVarianceIssuance> stages,
                                                                 IReadOnlyList<ConsumptionVarianceItemClosure> closures, IReadOnlyDictionary<int, decimal?>? stock)
        {
            var issued = IssuedByItem(stages, includePosted: true);
            var closed = closures.Where(c => !c.Undone).GroupBy(c => c.ItemId).ToDictionary(g => g.Key, g => g.Sum(c => c.ClosedQty));
            var list = new List<SalesStageItemDto>();
            foreach (var g in required.GroupBy(l => l.ItemId))
            {
                var first = g.First();
                var req = Math.Round(g.Sum(x => x.Qty), ConsumptionVarianceExplosion.QtyDecimals);
                var iss = issued.TryGetValue(g.Key, out var i) ? i : 0m;
                var cl = closed.TryGetValue(g.Key, out var c) ? c : 0m;
                var remaining = Math.Max(0m, Math.Round(req - iss - cl, ConsumptionVarianceExplosion.QtyDecimals));
                decimal? onHand = stock == null ? null : stock.TryGetValue(g.Key, out var s) ? s : 0m;
                var proposed = onHand is decimal h ? Math.Min(remaining, Math.Max(0m, Math.Round(h, ConsumptionVarianceExplosion.QtyDecimals, MidpointRounding.ToZero))) : 0m;
                var item = new SalesStageItemDto
                {
                    ItemId = g.Key,
                    ItemName = first.ItemName,
                    UnitId = first.UnitId,
                    UnitTitle = first.UnitTitle,
                    RequiredQty = req,
                    IssuedQty = iss,
                    ClosedQty = cl,
                    RemainingQty = remaining,
                    ErpStockQty = onHand,
                    ProposedQty = proposed,
                    MissingQty = remaining - proposed
                };
                if (item.MissingQty > 0) { item.Status = "short"; item.StatusLabel = ShortLabel; }
                else if (cl > 0 && remaining <= 0) { item.Status = "closed"; item.StatusLabel = ClosedLabel; }
                else { item.Status = "complete"; item.StatusLabel = CompleteLabel; }
                list.Add(item);
            }
            return list;
        }

        private static List<SalesIssuanceLineDto> StageLinesOf(IEnumerable<SalesStageItemDto> items)
            => items.Where(i => i.ProposedQty > 0).Select(i => new SalesIssuanceLineDto
            {
                ItemId = i.ItemId, ItemName = i.ItemName, UnitId = i.UnitId, UnitTitle = i.UnitTitle, Qty = i.ProposedQty
            }).ToList();

        /// <summary>نگاشت روزِ قدیمی (یک حواله‌ی تک) به مرحله‌ی ۱ — همان نگاشت migration ConsumptionVarianceIssuanceStages.</summary>
        internal static ConsumptionVarianceIssuance LegacyStage(ConsumptionVarianceDay d) => new()
        {
            ConsumptionVarianceDayId = d.Id,
            StageNo = 1,
            Status = d.SalesIssuanceStatus,
            ErpId = d.SalesIssuanceErpId,
            ReferenceNo = d.SalesIssuanceReferenceNo,
            LinesJson = d.SalesLinesJson,
            LinesHash = d.SalesLinesHash,
            CreatedAt = d.SalesIssuanceUpdatedAt ?? d.CreatedAt,
            CreatedByUserId = d.SalesIssuanceByUserId,
            UpdatedAt = d.SalesIssuanceUpdatedAt ?? d.UpdatedAt,
            AcceptedAt = d.SalesIssuanceAt,
            AcceptedByUserId = d.SalesIssuanceStatus == SalesIssuanceStatus.Issued ? d.SalesIssuanceByUserId : null
        };

        /// <summary>
        /// پشتیبان migration: روزی که وضعیت حواله دارد ولی هیچ مرحله‌ای ندارد (داده‌ی پیش از مرحله‌ای) همین‌جا مرحله‌ی ۱ می‌گیرد.
        /// زیر قفل ردیف روز و با دوباره‌خوانی روز داخل همان تراکنش: آزادسازی مرحله (حذف + هم‌گام‌سازی خلاصه) هم همین قفل را می‌گیرد،
        /// پس حالت میانی «خلاصه هنوز Pending ولی مرحله حذف شده» هرگز دیده نمی‌شود (مرحله‌ی ۱ شبح ساخته نمی‌شود).
        /// درج هم‌زمان دوم با یکتایی (روز، مرحله) بی‌اثر است.
        /// </summary>
        private async Task EnsureLegacyStageAsync(ConsumptionVarianceDay? day)
        {
            if (day == null || day.Id == 0 || day.SalesIssuanceStatus == SalesIssuanceStatus.None) return;
            if (await _db.ConsumptionVarianceIssuances.AnyAsync(i => i.ConsumptionVarianceDayId == day.Id)) return;
            ConsumptionVarianceIssuance? stage = null;
            try
            {
                await using var tx = await _db.Database.BeginTransactionAsync();
                await _db.ConsumptionVarianceDays.Where(d => d.Id == day.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, d => d.UpdatedAt));
                var fresh = await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == day.Id);
                if (fresh.SalesIssuanceStatus == SalesIssuanceStatus.None
                    || await _db.ConsumptionVarianceIssuances.AnyAsync(i => i.ConsumptionVarianceDayId == day.Id)) return;
                stage = LegacyStage(fresh);
                _db.ConsumptionVarianceIssuances.Add(stage);
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex)) { }
            finally { if (stage != null) _db.Entry(stage).State = EntityState.Detached; }
        }

        /// <summary>
        /// خلاصه‌ی روز (فیلدهای SalesIssuance* برای «جمع‌بندی انحراف مصرف شعب» و کد قدیمی) از روی مرحله‌ها: وضعیت = وضعیت خامِ آخرین مرحله،
        /// شماره‌ها = همه‌ی شماره‌سندها. پس وقتی مرحله‌ی بعدی در جریان است (Pending/Unknown/Posted)، روز همان وضعیت را نشان می‌دهد و «جمع‌بندی»
        /// آن را «نیازمند پیگیری» پرچم می‌زند حتی اگر مرحله‌های قبلی تأیید شده باشند (تصمیم کاربر ۲۰۲۶-۱۱-۲۳). Issued فقط وقتی همه‌ی مرحله‌ها تمام شده‌اند.
        /// بدون مرحله ⇒ None؛ مصرف طبق فروش آزاد می‌شود مگر با «تثبیت مصرف بدون حواله» یخ زده باشد.
        /// فقط وقتی چیزی واقعاً عوض شود می‌نویسد و همان‌جا محاسبه را بی‌اعتبار می‌کند (پس صدا زدنش در ابتدای محاسبه/بستن روز بی‌خطر است).
        /// </summary>
        private async Task<bool> SyncDaySummaryAsync(int dayId)
        {
            var stages = await StagesAsync(dayId);
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.Id == dayId);
            if (day == null) return false;
            var now = DateTime.UtcNow;
            var q = _db.ConsumptionVarianceDays.Where(d => d.Id == dayId);
            if (stages.Count == 0)
            {
                var keepLines = day.SalesLinesFrozenAt != null;
                if (day.SalesIssuanceStatus == SalesIssuanceStatus.None && day.SalesIssuanceErpId == null && day.SalesIssuanceReferenceNo == null
                    && day.SalesIssuanceAt == null && (keepLines || (day.SalesLinesJson == null && day.SkippedJson == null))) return false;
                if (keepLines)
                    await q.ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesIssuanceStatus, SalesIssuanceStatus.None)
                        .SetProperty(d => d.SalesIssuanceErpId, (int?)null)
                        .SetProperty(d => d.SalesIssuanceReferenceNo, (string?)null)
                        .SetProperty(d => d.SalesIssuanceAt, (DateTime?)null)
                        .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                        .SetProperty(d => d.ComputedAt, (DateTime?)null)
                        .SetProperty(d => d.UpdatedAt, now));
                else
                    await q.ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesIssuanceStatus, SalesIssuanceStatus.None)
                        .SetProperty(d => d.SalesIssuanceErpId, (int?)null)
                        .SetProperty(d => d.SalesIssuanceReferenceNo, (string?)null)
                        .SetProperty(d => d.SalesLinesJson, (string?)null)
                        .SetProperty(d => d.SalesLinesHash, (string?)null)
                        .SetProperty(d => d.SkippedJson, (string?)null)
                        .SetProperty(d => d.SalesIssuanceAt, (DateTime?)null)
                        .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                        .SetProperty(d => d.ComputedAt, (DateTime?)null)
                        .SetProperty(d => d.UpdatedAt, now));
                return true;
            }
            var latest = stages[^1];
            var refs = string.Join("، ", stages.Where(x => !string.IsNullOrWhiteSpace(x.ReferenceNo)).Select(x => x.ReferenceNo!.Trim()));
            var refValue = refs.Length == 0 ? null : Trim(refs, 500);
            var erpId = latest.ErpId ?? stages.LastOrDefault(x => x.ErpId != null)?.ErpId;
            var acceptedAt = stages.Where(x => x.AcceptedAt != null).Select(x => x.AcceptedAt).Max();
            var status = latest.Status;
            var updatedAt = (DateTime?)latest.UpdatedAt;
            var by = latest.CreatedByUserId;
            if (day.SalesIssuanceStatus == status && day.SalesIssuanceErpId == erpId && day.SalesIssuanceReferenceNo == refValue
                && day.SalesIssuanceAt == acceptedAt && day.SalesIssuanceUpdatedAt == updatedAt && day.SalesIssuanceByUserId == by) return false;
            await q.ExecuteUpdateAsync(s => s
                .SetProperty(d => d.SalesIssuanceStatus, status)
                .SetProperty(d => d.SalesIssuanceErpId, erpId)
                .SetProperty(d => d.SalesIssuanceReferenceNo, refValue)
                .SetProperty(d => d.SalesIssuanceAt, acceptedAt)
                .SetProperty(d => d.SalesIssuanceUpdatedAt, updatedAt)
                .SetProperty(d => d.SalesIssuanceByUserId, by)
                .SetProperty(d => d.ComputedAt, (DateTime?)null)
                .SetProperty(d => d.UpdatedAt, now));
            return true;
        }

        /// <summary>هم‌گام‌سازی خلاصه‌ی روز که هرگز خطا بیرون نمی‌دهد (لاگ می‌شود؛ تغییر بعدی یا محاسبه/بستن روز دوباره هم‌گام می‌کند).</summary>
        private async Task TrySyncDaySummaryAsync(int dayId)
        {
            try { await SyncDaySummaryAsync(dayId); }
            catch (Exception ex) { _logger?.LogError(ex, "ConsumptionVariance: syncing day summary for day {DayId} failed", dayId); }
        }

        /// <summary>
        /// برداشتن مرحله‌ای که به ERP نرسید / آزاد شد (فقط از وضعیت‌های «from»): حذف + هم‌گام‌سازی خلاصه در یک تراکنش زیر قفل ردیف روز.
        /// هر خطا = هیچ تغییر (مرحله Pending می‌ماند؛ ثبت دوباره را می‌بندد و بعد از ۱۵ دقیقه «نامشخص» دیده می‌شود)، لاگ، خروجی ۰ — هرگز ۵۰۰.
        /// </summary>
        private async Task<int> ReleaseStageAsync(int dayId, int stageId, SalesIssuanceStatus[] from)
        {
            try
            {
                _db.ChangeTracker.Clear();
                await using var tx = await _db.Database.BeginTransactionAsync();
                await _db.ConsumptionVarianceDays.Where(d => d.Id == dayId).ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, DateTime.UtcNow));
                var rows = await _db.ConsumptionVarianceIssuances.Where(i => i.Id == stageId && from.Contains(i.Status)).ExecuteDeleteAsync();
                if (rows > 0) await SyncDaySummaryAsync(dayId);
                await tx.CommitAsync();
                return rows;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "ConsumptionVariance: releasing stage {StageId} of day {DayId} failed", stageId, dayId);
                return 0;
            }
        }

        /// <summary>
        /// تغییر وضعیت یک مرحله با ExecuteUpdate (مستقل از ChangeTracker) و فقط اگر وضعیت فعلی یکی از «from» باشد، بعد هم‌گام‌سازی خلاصه‌ی روز.
        /// رفتن به Posted/Issued که ذخیره نشد = ۵۰۰/۴۰۹ با شماره‌ی سند (دوباره ثبت نشود).
        /// </summary>
        private async Task<int> SetStageStatusAsync(ConsumptionVarianceIssuance stage, SalesIssuanceStatus[] from, SalesIssuanceStatus to,
                                                    string? referenceNo = null, DateTime? acceptedAt = null, CurrentUserInfo? user = null)
        {
            var now = DateTime.UtcNow;
            var acceptedBy = user?.UserId;
            var acceptedByName = user == null ? null : Trim(user.Username, 100);
            int rows;
            try
            {
                rows = await _db.ConsumptionVarianceIssuances.Where(i => i.Id == stage.Id && from.Contains(i.Status))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(i => i.Status, to)
                        .SetProperty(i => i.ReferenceNo, i => referenceNo ?? i.ReferenceNo)
                        .SetProperty(i => i.AcceptedAt, i => acceptedAt ?? i.AcceptedAt)
                        .SetProperty(i => i.AcceptedByUserId, i => acceptedBy ?? i.AcceptedByUserId)
                        .SetProperty(i => i.AcceptedBy, i => acceptedByName ?? i.AcceptedBy)
                        .SetProperty(i => i.UpdatedAt, now));
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "ConsumptionVariance: saving stage {Stage} status {Status} for day {DayId} failed (ref {Ref})", stage.StageNo, to, stage.ConsumptionVarianceDayId, referenceNo);
                if (to == SalesIssuanceStatus.Posted || to == SalesIssuanceStatus.Issued)
                    throw new BranchOrderException(500, "sent_not_saved",
                        "حواله‌ی فروش در ERP ثبت شد" + (referenceNo != null ? " (شماره سند: " + referenceNo + ")" : "") +
                        " ولی ذخیره در برنامه ناموفق بود؛ دوباره ثبت نکنید و «بررسی در ERP» را بزنید.", referenceNo);
                return 0;
            }
            if (rows == 0)
            {
                _logger?.LogWarning("ConsumptionVariance: stage {StageId} status changed concurrently; {From} → {To} skipped (ref {Ref})", stage.Id, string.Join(",", from), to, referenceNo);
                if (to == SalesIssuanceStatus.Posted || to == SalesIssuanceStatus.Issued)
                    throw new BranchOrderException(409, "changed",
                        "وضعیت حواله‌ی فروش این روز هم‌زمان عوض شد" + (referenceNo != null ? " (شماره سند ERP: " + referenceNo + ")" : "") +
                        "؛ دوباره ثبت نکنید و «بررسی در ERP» را بزنید.", referenceNo);
                return rows;
            }
            try
            {
                await SyncDaySummaryAsync(stage.ConsumptionVarianceDayId);
            }
            catch (Exception ex)
            {
                // خود مرحله ذخیره شده؛ خلاصه‌ی روز با تغییر بعدی مرحله دوباره هم‌گام می‌شود
                _logger?.LogError(ex, "ConsumptionVariance: syncing day summary for day {DayId} failed", stage.ConsumptionVarianceDayId);
            }
            return rows;
        }

        // ------------------------------------------------------------------ ۵) محاسبه‌ی انحراف

        public async Task<ConsumptionVarianceActionResultDto> ComputeAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var erp = await ErpForAsync(user, fid);
            var day = await GetOrCreateDayAsync(fid, date);
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);

            var warnings = new List<string>();
            List<SalesIssuanceLineDto> sales;
            // حواله‌ی مرحله‌ای: محاسبه از اولین مرحله‌ی تأییدشده مجاز است؛ مبنای فرمول «مصرف طبق فروش» است و «صادرشده» فقط مرحله‌های Issued.
            // پیش‌شرط (۲۰۲۶-۱۱-۲۳): حداقل یک مرحله‌ی Issued، یا مصرف با «تثبیت مصرف بدون حواله» یخ زده باشد.
            // اول خلاصه‌ی روز دوباره هم‌گام می‌شود (هم‌گام‌سازی جاافتاده‌ی قبلی) و روز تازه خوانده می‌شود.
            await EnsureLegacyStageAsync(day);
            await TrySyncDaySummaryAsync(day.Id);
            day = await ReloadAsync(day.Id);
            var stages = await StagesAsync(day.Id);
            var stagesUsed = StagesFingerprint(day, stages);
            var issuedByItem = new Dictionary<int, decimal>();
            var staged = IsFrozen(day, stages);
            if (staged)
            {
                var frozenWithoutStage = day.SalesLinesFrozenAt != null;
                if (!frozenWithoutStage && !stages.Any(s => Effective(s) == SalesIssuanceStatus.Issued))
                    throw new BranchOrderException(409, "sales_unresolved", "وضعیت حواله‌ی فروش این روز روشن نیست (" + StatusLabel(Effective(stages[^1])) +
                                                                             ")؛ ابتدا مرحله‌ی ۱ را تکمیل یا بررسی کنید.");
                sales = ReadLines(day.SalesLinesJson);
                issuedByItem = IssuedByItem(stages, includePosted: false);
                var open = stages.LastOrDefault(s => IsInFlight(Effective(s)));
                if (open != null)
                    warnings.Add("مرحله‌ی " + open.StageNo + " حواله‌ی فروش هنوز تمام نشده (" + StatusLabel(Effective(open)) + ")؛ «صادرشده» فقط مرحله‌های تأییدشده است.");
                if (frozenWithoutStage && issuedByItem.Count == 0)
                    warnings.Add("مصرف طبق فروش این روز بدون حواله تثبیت شده (هیچ کالایی موجودی نداشت)؛ همه‌ی کالاها «" + NoIssuanceLabel + "» هستند.");
            }
            else
            {
                var daySales = await _source.GetDaySalesAsync(fid, date);
                if (!daySales.HasItemSales && !daySales.HasChannelSales) throw new BranchOrderException(409, "sales_not_fetched", SalesNotFetchedMessage);
                var preview = await BuildExplosionAsync(erp, fid, date);
                if (preview.Lines.Count > 0) throw new BranchOrderException(409, "sales_not_issued", SalesNotIssuedMessage);
                if (preview.BlockReason != NoLinesMessage) throw new BranchOrderException(409, "sales_blocked", preview.BlockReason ?? SalesNotFetchedMessage);
                sales = new List<SalesIssuanceLineDto>();
                warnings.AddRange(preview.Warnings);
                warnings.Add("این روز ردیفی برای حواله‌ی فروش نداشت؛ فروش صفر در نظر گرفته شد.");
            }

            // خواندن‌های ERP (همه قبل از هر ذخیره؛ فهرست ناقص = خطا و هیچ ذخیره‌ای)
            var opening = await DailyInventorySnapshotService.GetInventoryAsOfDateAsync(erp, fid, date);
            var receipts = await ConsumptionVarianceErp.ReadConfirmedDayDocumentsAsync(erp, "receipts", fid, date);
            var issuances = (await ConsumptionVarianceErp.ReadConfirmedDayDocumentsAsync(erp, "issuances", fid, date))
                .Where(d => !IsOwnSalesIssuance(d, day, stages)).ToList();
            var pfas = (await ConsumptionVarianceErp.ReadCatalogAsync<ErpPfa>(erp, "product-feature-applicabilities"))
                .GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());

            var counts = await _db.InventoryCountEntries.AsNoTracking()
                .Where(c => c.FacilityId == fid && c.WorkingDate == date && c.IsConfirmed)
                .ToListAsync();
            var countedExists = counts.Count > 0;
            var countedByItem = counts.GroupBy(c => c.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.CountedQty));

            // ردیف رسید/حواله با واحدی غیر از واحد انبار: با ضریب تبدیل ERP به واحد انبار؛ بدون ضریب = کالا «نامعلوم» (پایان روز و انحراف خالی)
            var rates = new Dictionary<(int, int), decimal?>();
            var unconverted = new HashSet<int>();
            async Task<decimal?> ToStockAsync(int itemId, int unitId, decimal qty)
            {
                if (unitId <= 0 || !pfas.TryGetValue(itemId, out var pf) || pf.UnitId <= 0 || pf.UnitId == unitId) return qty;
                if (!rates.TryGetValue((unitId, pf.UnitId), out var rate))
                    rates[(unitId, pf.UnitId)] = rate = await ConsumptionVarianceErp.ConversionRateAsync(erp, unitId, pf.UnitId);
                if (rate is > 0) return qty * rate.Value;
                unconverted.Add(itemId);
                return null;
            }

            var receiptsByItem = new Dictionary<int, decimal>();
            var namesFromDocs = new Dictionary<int, string>();
            foreach (var doc in receipts)
                foreach (var l in doc.Lines)
                {
                    if (!string.IsNullOrEmpty(l.Name)) namesFromDocs.TryAdd(l.ItemId, l.Name);
                    var qs = await ToStockAsync(l.ItemId, l.UnitId, l.Qty);
                    receiptsByItem[l.ItemId] = (receiptsByItem.TryGetValue(l.ItemId, out var q) ? q : 0m) + (qs ?? 0m);
                }
            var issuancesByItem = new Dictionary<int, decimal>();
            var byPurpose = new Dictionary<int, Dictionary<string, decimal>>();
            foreach (var doc in issuances)
            {
                var title = !string.IsNullOrWhiteSpace(doc.PurposeTitle) ? doc.PurposeTitle
                    : doc.Purpose is int p && PurposeTitles.TryGetValue(p, out var t) ? t
                    : doc.Purpose is int p2 ? "دلیل " + p2 : "نامشخص";
                foreach (var l in doc.Lines)
                {
                    if (!string.IsNullOrEmpty(l.Name)) namesFromDocs.TryAdd(l.ItemId, l.Name);
                    var qs = await ToStockAsync(l.ItemId, l.UnitId, l.Qty) ?? 0m;
                    issuancesByItem[l.ItemId] = (issuancesByItem.TryGetValue(l.ItemId, out var q) ? q : 0m) + qs;
                    if (!byPurpose.TryGetValue(l.ItemId, out var bp)) byPurpose[l.ItemId] = bp = new Dictionary<string, decimal>();
                    bp[title] = (bp.TryGetValue(title, out var x) ? x : 0m) + qs;
                }
            }
            var salesByItem = sales.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));

            var items = new HashSet<int>();
            foreach (var (id, o) in opening) if (o.OnHandQty != 0) items.Add(id);
            items.UnionWith(receiptsByItem.Keys);
            items.UnionWith(issuancesByItem.Keys);
            items.UnionWith(salesByItem.Keys);
            items.UnionWith(issuedByItem.Keys);
            items.UnionWith(countedByItem.Keys);
            var overIssued = issuedByItem.Where(kv => kv.Value > (salesByItem.TryGetValue(kv.Key, out var rq) ? rq : 0m)).Select(kv => kv.Key).ToList();

            // مبنای انحراف (پلن variance-erp-stock-basis، ۲۰۲۶-۱۱-۲۳): موجودی زنده‌ی ERP انبار شعبه با همان خواننده‌ی سخت‌گیر ستون موجودی
            // پیش‌نمایش (BranchInventoryReader)، به واحد انبار کالا (بدون ردیف = ۰). خواندن ناموفق یا ناقص = ۵۰۲ و هیچ ذخیره‌ای.
            var stockKeys = items.OrderBy(x => x).Select(id => new SalesIssuanceLineDto
            {
                ItemId = id,
                UnitId = pfas.TryGetValue(id, out var spf) ? spf.UnitId : 0,
                ItemName = pfas.TryGetValue(id, out var npf) && !string.IsNullOrEmpty(npf.Title) ? npf.Title
                    : opening.TryGetValue(id, out var so) && !string.IsNullOrEmpty(so.Name) ? so.Name : "#" + id
            }).ToList();
            var (erpStock, stockFailure, stockUnconverted) = await ReadStockAsync(erp, fid, stockKeys);
            if (erpStock == null)
                throw new BranchOrderException(502, "stock_unavailable", ErpStockFailedMessage + (string.IsNullOrWhiteSpace(stockFailure) ? "" : " (" + stockFailure + ")"));
            var erpStockReadAt = DateTime.UtcNow;

            var prices = await _source.LatestHifoPricesAsync(date, items.ToList());

            var lines = new List<ConsumptionVarianceLine>();
            foreach (var id in items)
            {
                opening.TryGetValue(id, out var o);
                pfas.TryGetValue(id, out var pf);
                var line = new ConsumptionVarianceLine
                {
                    ItemId = id,
                    ItemName = Trim(pf?.Title ?? (o != null && !string.IsNullOrEmpty(o.Name) ? o.Name : null)
                                    ?? (namesFromDocs.TryGetValue(id, out var n) ? n : null)
                                    ?? sales.FirstOrDefault(s => s.ItemId == id)?.ItemName ?? ("#" + id), 300),
                    UnitId = pf?.UnitId ?? 0,
                    UnitTitle = Trim(pf?.UnitTitle ?? o?.UnitTitle ?? string.Empty, 100),
                    OpeningQty = o?.OnHandQty ?? 0m,
                    ReceiptsQty = receiptsByItem.TryGetValue(id, out var r) ? r : 0m,
                    IssuancesQty = issuancesByItem.TryGetValue(id, out var iq) ? iq : 0m,
                    IssuancesByPurposeJson = byPurpose.TryGetValue(id, out var bp) ? JsonSerializer.Serialize(bp, StoreJson) : null,
                    SalesQty = salesByItem.TryGetValue(id, out var sq) ? sq : 0m
                };
                if (staged)
                {
                    // «مصرف طبق فروش» (= SalesQty، مبنای فرمول)، «حواله‌ی فروش صادرشده» و «بدون حواله» = باقی‌مانده + بسته بدون حواله
                    line.RequiredSalesQty = line.SalesQty;
                    line.IssuedSalesQty = issuedByItem.TryGetValue(id, out var isq) ? isq : 0m;
                    line.NotIssuedQty = Math.Max(0m, Math.Round(line.SalesQty - line.IssuedSalesQty.Value, ConsumptionVarianceExplosion.QtyDecimals));
                }
                line.HasUnconvertedUnits = unconverted.Contains(id);
                line.ComputedClosingQty = line.HasUnconvertedUnits ? null : line.OpeningQty + line.ReceiptsQty - line.IssuancesQty - line.SalesQty;
                // انحراف = موجودی ERP − پایان روز (محاسبه)؛ شمارش تأییدشده فقط نمایشی
                line.ErpClosingQty = erpStock.TryGetValue(id, out var es) ? es : 0m;
                line.VarianceQty = line.ComputedClosingQty is decimal closing && line.ErpClosingQty is decimal erpQty ? erpQty - closing : null;
                if (countedByItem.TryGetValue(id, out var cq)) line.CountedQty = cq;
                if (prices.TryGetValue(id, out var price))
                {
                    var factor = pf?.UnitFactor is > 0 ? pf.UnitFactor : 1m;
                    line.UnitPrice = Math.Round(price * factor, 2);
                    if (line.VarianceQty is decimal v) line.VarianceAmount = Math.Round(v * line.UnitPrice.Value, 0, MidpointRounding.AwayFromZero);
                }
                lines.Add(line);
            }

            if (stockUnconverted.Count > 0)
                warnings.Add("موجودی ERP این کالاها با واحد دیگری است و ضریب تبدیل پیدا نشد؛ موجودی ERP و انحراف آن‌ها خالی است: " +
                             string.Join("، ", stockUnconverted.Take(10)) + ".");
            if (unconverted.Count > 0)
                warnings.Add(unconverted.Count + " کالا در رسید/حواله با واحدی آمده‌اند که ضریب تبدیلش به واحد انبار در ERP تعریف نشده؛ پایان روز و انحراف آن‌ها خالی است: " +
                             string.Join("، ", lines.Where(l => l.HasUnconvertedUnits).Select(l => l.ItemName).Take(10)) + ".");
            var noPrice = lines.Count(l => l.VarianceQty.HasValue && l.UnitPrice == null);
            if (noPrice > 0) warnings.Add(noPrice + " کالا فی HIFO ذخیره‌شده ندارند؛ فقط مقدار انحراف نمایش داده می‌شود.");
            var notIssuedCount = lines.Count(l => l.NotIssuedQty is > 0);
            if (notIssuedCount > 0)
                warnings.Add(notIssuedCount + " کالا حواله‌ی فروش ندارند یا حواله‌شان ناقص است («بدون حواله»)؛ فرمول با «مصرف طبق فروش» حساب شد.");
            if (overIssued.Count > 0)
                warnings.Add("جمع حواله‌ی فروش " + overIssued.Count + " کالا از مصرف طبق فروش بیشتر است: " +
                             string.Join("، ", lines.Where(l => overIssued.Contains(l.ItemId)).Select(l => l.ItemName).Take(10)) + ".");

            // ذخیره‌ی snapshot (جایگزینی کامل ردیف‌های قبلی همان روز)
            // ذخیره‌ی snapshot (جایگزینی کامل ردیف‌های قبلی همان روز). اولین دستور تراکنش یک به‌روزرسانی شرطی روی ردیف روز است:
            // روی SQL Server قفل ردیف تا پایان تراکنش (محاسبه‌ی هم‌زمان دوم صبر می‌کند و بستن روز هم‌زمان را می‌بیند)،
            // و اگر روز در این فاصله بسته شده باشد ۰ ردیف = ۴۰۹. نقض یکتایی (دو محاسبه‌ی هم‌زمان) = ۴۰۹ in_progress.
            var salesStatusUsed = Effective(day);
            var countRows = counts.Count;
            var countUpdated = counts.Count == 0 ? (DateTime?)null : counts.Max(c => c.UpdatedAt);
            var lockStamp = DateTime.UtcNow;
            _db.ChangeTracker.Clear();
            try
            {
                await using var tx = await _db.Database.BeginTransactionAsync();
                var locked = await _db.ConsumptionVarianceDays
                    .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, lockStamp));
                if (locked != 1) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
                // مرحله‌ها از لحظه‌ی خواندن تا اینجا عوض شدند (ثبت/تأیید/آزادسازی هم‌زمان)؟ snapshot با «صادرشده»ی کهنه ذخیره نمی‌شود
                var freshDay = await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == day.Id);
                if (StagesFingerprint(freshDay, await StagesAsync(day.Id)) != stagesUsed)
                    throw new BranchOrderException(409, "recompute_needed", "حواله‌ی فروش این روز هم‌زمان با محاسبه عوض شد؛ دوباره «محاسبه‌ی انحراف» را بزنید.");
                await _db.ConsumptionVarianceLines.Where(l => l.ConsumptionVarianceDayId == day.Id).ExecuteDeleteAsync();
                foreach (var l in lines) { l.ConsumptionVarianceDayId = day.Id; _db.ConsumptionVarianceLines.Add(l); }
                await _db.SaveChangesAsync();
                var warningsJson = JsonSerializer.Serialize(warnings, StoreJson);
                var computedBy = Trim(user.Username, 100);
                await _db.ConsumptionVarianceDays.Where(d => d.Id == day.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.ComputedAt, (DateTime?)DateTime.UtcNow)
                    .SetProperty(d => d.ComputedByUserId, (int?)user.UserId)
                    .SetProperty(d => d.ComputedBy, computedBy)
                    .SetProperty(d => d.CountedExists, countedExists)
                    .SetProperty(d => d.ComputedSalesStatus, (SalesIssuanceStatus?)salesStatusUsed)
                    .SetProperty(d => d.ComputedStagesHash, stagesUsed)
                    .SetProperty(d => d.ComputedCountRows, countRows)
                    .SetProperty(d => d.ComputedCountUpdatedAt, countUpdated)
                    .SetProperty(d => d.ErpStockReadAt, (DateTime?)erpStockReadAt)
                    .SetProperty(d => d.WarningsJson, warningsJson)
                    .SetProperty(d => d.UpdatedAt, DateTime.UtcNow));
                await tx.CommitAsync();
            }
            catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(409, "in_progress", "محاسبه‌ی دیگری برای همین روز هم‌زمان در جریان است؛ چند لحظه بعد صفحه را تازه کنید.");
            }

            return new ConsumptionVarianceActionResultDto
            {
                Message = "انحراف " + lines.Count + " کالا با موجودی ERP محاسبه شد" +
                          (notIssuedCount > 0 ? "؛ " + notIssuedCount + " کالا بدون حواله یا با حواله‌ی ناقص." : "."),
                Warnings = warnings,
                NotIssuedCount = notIssuedCount,
                State = await GetStateAsync(user, fid, date)
            };
        }

        /// <summary>حواله‌ی فروش همین ماژول (هر مرحله، با شناسه‌ی ERP یا شماره‌ی سند؛ و خلاصه‌ی قدیمی روز) — از «حواله‌های خروج» کنار می‌رود.</summary>
        private static bool IsOwnSalesIssuance(ConsumptionVarianceErp.DayDocument doc, ConsumptionVarianceDay day, IReadOnlyList<ConsumptionVarianceIssuance> stages)
        {
            var reference = doc.ReferenceNo.Trim();
            foreach (var s in stages)
            {
                if (s.ErpId is int sid && doc.Id == sid) return true;
                if (!string.IsNullOrWhiteSpace(s.ReferenceNo) && string.Equals(reference, s.ReferenceNo!.Trim(), StringComparison.Ordinal)) return true;
            }
            if (day.SalesIssuanceErpId is int id && doc.Id == id) return true;
            return !string.IsNullOrWhiteSpace(day.SalesIssuanceReferenceNo)
                   && string.Equals(reference, day.SalesIssuanceReferenceNo!.Trim(), StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ ۶) بستن روز

        public async Task<ConsumptionVarianceActionResultDto> CloseDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            var stagesNow = new List<ConsumptionVarianceIssuance>();
            if (day != null && day.Status != ConsumptionVarianceDayStatus.Closed)
            {
                // حواله‌ی مرحله‌ای: تا وقتی مرحله‌ای در جریان است (Pending/Unknown/Posted) روز بسته نمی‌شود؛ کالاهای «ناقص» مانع نیستند (UI تأیید می‌گیرد).
                // اول خلاصه‌ی روز هم‌گام می‌شود (اگر واقعاً عوض شده باشد محاسبه بی‌اعتبار و پایین‌تر not_computed).
                await EnsureLegacyStageAsync(day);
                await TrySyncDaySummaryAsync(day.Id);
                day = await ReloadAsync(day.Id);
                stagesNow = await StagesAsync(day.Id);
                var open = stagesNow.LastOrDefault(s => IsInFlight(Effective(s)));
                if (open != null)
                    throw new BranchOrderException(409, "stage_in_flight",
                        "مرحله‌ی " + open.StageNo + " حواله‌ی فروش هنوز تمام نشده (" + StatusLabel(Effective(open)) + ")؛ روز بسته نمی‌شود.", open.ReferenceNo);
            }
            if (day == null || day.ComputedAt == null) throw new BranchOrderException(409, "not_computed", "ابتدا «محاسبه‌ی انحراف» را بزنید.");
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);
            // اثر انگشت مرحله‌ها باید همان لحظه‌ی محاسبه باشد (snapshot پیش از این نسخه بدون اثر انگشت = محاسبه‌ی دوباره)
            if (day.ComputedStagesHash != StagesFingerprint(day, stagesNow))
                throw new BranchOrderException(409, "recompute_needed", RecomputeNeededMessage);

            // snapshot کهنه پذیرفته نمی‌شود: وضعیت حواله‌ی فروش باید همان لحظه‌ی محاسبه باشد. شمارش از ۲۰۲۶-۱۱-۲۳ اختیاری و فقط نمایشی است
            // (مبنای انحراف موجودی ERP)، پس تأیید/تغییر شمارش بعد از محاسبه دیگر مانع بستن روز نیست.
            if (day.ComputedSalesStatus != Effective(day))
                throw new BranchOrderException(409, "recompute_needed", RecomputeNeededMessage);

            var computedAt = day.ComputedAt;
            var closedBy = Trim(user.Username, 100);
            var now = DateTime.UtcNow;
            var inFlightStatuses = new[] { SalesIssuanceStatus.Pending, SalesIssuanceStatus.Unknown, SalesIssuanceStatus.Posted };
            var rows = await _db.ConsumptionVarianceDays
                .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open && d.ComputedAt == computedAt
                            && !_db.ConsumptionVarianceIssuances.Any(i => i.ConsumptionVarianceDayId == d.Id && inFlightStatuses.Contains(i.Status)))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, ConsumptionVarianceDayStatus.Closed)
                    .SetProperty(d => d.ClosedAt, (DateTime?)now)
                    .SetProperty(d => d.ClosedByUserId, (int?)user.UserId)
                    .SetProperty(d => d.ClosedBy, closedBy)
                    .SetProperty(d => d.UpdatedAt, now));
            if (rows != 1) throw new BranchOrderException(409, "recompute_needed", RecomputeNeededMessage);
            var state = await GetStateAsync(user, fid, date);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "روز " + TehranTime.ToJalali(date) + " بسته شد" + (day.CountedExists ? "." : " («" + NoCountLabel + "»؛ انحراف با موجودی ERP).") +
                          (state.ShortItems.Count > 0 ? " " + state.ShortItems.Count + " کالا «" + ShortLabel + "» و بدون حواله ماند." : ""),
                State = state
            };
        }

        /// <summary>«بازگشایی روز» فقط ادمین کل: Closed → Open با ثبت چه کسی/کی (لاگ هم می‌شود). حواله‌ی فروش و snapshot دست نمی‌خورند.</summary>
        public async Task<ConsumptionVarianceActionResultDto> ReopenDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request)
        {
            EnsureAccess(user);
            if (user.Role != BranchRoles.SuperAdmin) throw new BranchOrderException(403, "admin_only", "بازگشایی روز فقط برای ادمین کل است.");
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var now = DateTime.UtcNow;
            var by = Trim(user.Username, 100);
            var rows = await _db.ConsumptionVarianceDays
                .Where(d => d.FacilityId == fid && d.Date == date && d.Status == ConsumptionVarianceDayStatus.Closed)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, ConsumptionVarianceDayStatus.Open)
                    .SetProperty(d => d.ReopenedAt, (DateTime?)now)
                    .SetProperty(d => d.ReopenedByUserId, (int?)user.UserId)
                    .SetProperty(d => d.ReopenedBy, by)
                    .SetProperty(d => d.UpdatedAt, now));
            if (rows != 1) throw new BranchOrderException(409, "not_closed", "این روز بسته نیست.");
            _logger?.LogWarning("ConsumptionVariance: day {FacilityId} {Date} reopened by {User} ({UserId})", fid, date, by, user.UserId);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "روز " + TehranTime.ToJalali(date) + " دوباره باز شد؛ حواله‌ی فروش دست نخورد.",
                State = await GetStateAsync(user, fid, date)
            };
        }

        // ------------------------------------------------------------------ اکسل

        public async Task<(byte[] Content, string FileName)> ExportExcelAsync(CurrentUserInfo user, int facilityId, DateOnly? date)
        {
            var state = await GetStateAsync(user, facilityId, date);
            if (state.NeedsFacility) throw new BranchOrderException(400, "facility_missing", "شعبه را انتخاب کنید.");

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("انحراف مصرف");
            sheet.RightToLeft = true;
            sheet.Cell(1, 1).Value = state.FacilityName + " — " + TehranTime.ToJalali(DateOnly.Parse(state.Date, CultureInfo.InvariantCulture)) +
                                     (state.CountedExists ? "" : " — " + NoCountLabel) + (state.DayStatus == "closed" ? " — بسته‌شده" : "");
            sheet.Cell(1, 1).Style.Font.Bold = true;
            string Stamp(DateTime? at, string? by) => at == null ? "—" : at.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC" + (string.IsNullOrEmpty(by) ? "" : " (" + by + ")");
            var info = new (string Label, string Value)[]
            {
                ("حواله‌ی فروش", state.SalesIssuanceLabel + (state.SalesIssuanceReferenceNo != null ? " — شماره " + state.SalesIssuanceReferenceNo : "")),
                ("محاسبه", Stamp(state.ComputedAt, state.ComputedBy)),
                ("موجودی ERP (لحظه‌ی محاسبه)", state.ErpStockReadAt == null ? (state.ComputedAt == null ? "—" : "محاسبه‌ی قدیمی (مبنای شمارش)") : Stamp(state.ErpStockReadAt, null)),
                ("بستن روز", Stamp(state.ClosedAt, state.ClosedBy)),
                ("بازگشایی", Stamp(state.ReopenedAt, state.ReopenedBy))
            };
            for (var i = 0; i < info.Length; i++) { sheet.Cell(2 + i, 1).Value = info[i].Label; sheet.Cell(2 + i, 2).Value = info[i].Value; }
            var head = 2 + info.Length + 1;
            string[] headers = { "کالا", "واحد", "موجودی ابتدای روز", "رسیدهای دریافتی", "حواله‌های خروج", "تفکیک حواله‌های خروج", "مصرف طبق فروش (فرمول)",
                                 // مبنای ERP (۲۰۲۶-۱۱-۲۳، هم‌ترتیب صفحه): ۹ موجودی ERP، ۱۰ انحراف، ۱۲ مبلغ، ۱۳ شمارش‌شده (اختیاری)
                                 "موجودی پایان روز (محاسبه)", "موجودی ERP (لحظه‌ی محاسبه)", "انحراف از مصرف", "فی واحد", "مبلغ انحراف", "شمارش‌شده (اختیاری)",
                                 // حواله‌ی مرحله‌ای: ستون ۷ = مصرف طبق فروش (مبنای فرمول)؛ ۱۴ تا ۱۶ صادرشده / بدون حواله / برچسب
                                 "حواله‌ی فروش صادرشده", "بدون حواله", "وضعیت حواله" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(head, i + 1).Value = headers[i];
            sheet.Row(head).Style.Font.Bold = true;
            var row = head + 1;
            var byPurposeTotal = new Dictionary<string, decimal>();
            foreach (var l in state.Lines)
            {
                sheet.Cell(row, 1).Value = l.ItemName;
                sheet.Cell(row, 2).Value = l.UnitTitle;
                sheet.Cell(row, 3).Value = l.OpeningQty;
                sheet.Cell(row, 4).Value = l.ReceiptsQty;
                sheet.Cell(row, 5).Value = l.IssuancesQty;
                sheet.Cell(row, 6).Value = string.Join("، ", l.IssuancesByPurpose.Select(kv => kv.Key + ": " + kv.Value.ToString("0.###", CultureInfo.InvariantCulture)));
                foreach (var kv in l.IssuancesByPurpose) byPurposeTotal[kv.Key] = (byPurposeTotal.TryGetValue(kv.Key, out var x) ? x : 0m) + kv.Value;
                sheet.Cell(row, 7).Value = l.SalesQty;
                if (l.ComputedClosingQty.HasValue) sheet.Cell(row, 8).Value = l.ComputedClosingQty.Value;
                else if (l.HasUnconvertedUnits) sheet.Cell(row, 8).Value = "واحد بدون تبدیل";
                if (l.ErpClosingQty.HasValue) sheet.Cell(row, 9).Value = l.ErpClosingQty.Value;
                if (l.VarianceQty.HasValue) sheet.Cell(row, 10).Value = l.VarianceQty.Value;
                if (l.UnitPrice.HasValue) sheet.Cell(row, 11).Value = l.UnitPrice.Value;
                if (l.VarianceAmount.HasValue) sheet.Cell(row, 12).Value = l.VarianceAmount.Value;
                if (l.CountedQty.HasValue) sheet.Cell(row, 13).Value = l.CountedQty.Value;
                if (l.IssuedSalesQty.HasValue) sheet.Cell(row, 14).Value = l.IssuedSalesQty.Value;
                if (l.NotIssuedQty.HasValue) sheet.Cell(row, 15).Value = l.NotIssuedQty.Value;
                if (!string.IsNullOrEmpty(l.NotIssuedTag)) sheet.Cell(row, 16).Value = l.NotIssuedTag;
                row++;
            }
            if (state.TotalVarianceAmount.HasValue)
            {
                sheet.Cell(row, 1).Value = "جمع مبلغ انحراف";
                sheet.Cell(row, 12).Value = state.TotalVarianceAmount.Value;
                sheet.Row(row).Style.Font.Bold = true;
            }
            sheet.Columns().AdjustToContents();

            // تفکیک دلیل حواله‌های خروج (جمع مقدار همه‌ی کالاها به تفکیک دلیل)
            var purposes = workbook.Worksheets.Add("تفکیک حواله‌های خروج");
            purposes.RightToLeft = true;
            purposes.Cell(1, 1).Value = "دلیل"; purposes.Cell(1, 2).Value = "جمع مقدار";
            purposes.Row(1).Style.Font.Bold = true;
            var pr = 2;
            foreach (var kv in byPurposeTotal.OrderBy(k => k.Key, StringComparer.Ordinal)) { purposes.Cell(pr, 1).Value = kv.Key; purposes.Cell(pr, 2).Value = kv.Value; pr++; }
            purposes.Columns().AdjustToContents();

            // هشدارها و کالاهای فروخته‌شده‌ای که در حواله نیامدند
            var notes = workbook.Worksheets.Add("هشدارها و کالاهای حذف‌شده");
            notes.RightToLeft = true;
            notes.Cell(1, 1).Value = "هشدارها";
            notes.Cell(1, 1).Style.Font.Bold = true;
            var nr = 2;
            foreach (var w in state.Warnings) notes.Cell(nr++, 1).Value = w;
            nr++;
            notes.Cell(nr, 1).Value = "کالای سپیدز"; notes.Cell(nr, 2).Value = "روش فروش"; notes.Cell(nr, 3).Value = "تعداد"; notes.Cell(nr, 4).Value = "دلیل";
            notes.Row(nr).Style.Font.Bold = true;
            nr++;
            foreach (var s in state.Skipped)
            {
                notes.Cell(nr, 1).Value = s.ItemTitle; notes.Cell(nr, 2).Value = s.SaleMethodTitle; notes.Cell(nr, 3).Value = s.Quantity; notes.Cell(nr, 4).Value = s.Reason;
                nr++;
            }
            notes.Columns().AdjustToContents();
            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return (ms.ToArray(), "consumption-variance-" + state.FacilityId + "-" + state.Date + ".xlsx");
        }

        /// <summary>
        /// خروجی اکسل پیش‌نمایش حواله‌ی فروش (مرحله‌ی ۲) با موجودی لحظه‌ای ERP و اختلاف. همان دسترسی و همان خواندن‌های PreviewAsync (فقط GET).
        /// برگه‌ی ۱: سرصفحه (شعبه، تاریخ، زمان خواندن موجودی، تعداد کسری) + ردیف‌ها؛ برگه‌ی ۲: ردیف‌هایی که در حواله نیامدند.
        /// </summary>
        public async Task<(byte[] Content, string FileName)> ExportPreviewExcelAsync(CurrentUserInfo user, int facilityId, DateOnly? date)
        {
            var dto = await PreviewAsync(user, facilityId, date);
            var day = DateOnly.Parse(dto.Date, CultureInfo.InvariantCulture);
            var skipped = dto.Skipped;
            if (dto.Locked)
            {
                // روز قفل: ردیف‌های حذف‌شده همان ذخیره‌شده‌ی زمان ثبت
                var record = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == dto.FacilityId && d.Date == day);
                skipped = ReadSkipped(record?.SkippedJson);
            }

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("حواله‌ی فروش");
            sheet.RightToLeft = true;
            var facilityName = Facility.All.FirstOrDefault(f => f.Id == dto.FacilityId)?.Name ?? ("شعبه " + dto.FacilityId);
            sheet.Cell(1, 1).Value = "پیش‌نمایش حواله‌ی فروش — " + facilityName + " — " + TehranTime.ToJalali(day) + (dto.Locked ? " — ثبت‌شده" : "");
            sheet.Cell(1, 1).Style.Font.Bold = true;
            var stockLabel = string.IsNullOrEmpty(dto.StockLabel) ? ErpStockLabel : dto.StockLabel;
            var info = new (string Label, string Value)[]
            {
                ("شعبه", facilityName),
                ("تاریخ", TehranTime.ToJalali(day)),
                ("زمان خواندن موجودی", dto.StockReadAt is DateTime at ? TehranStamp(at) : (dto.StockWarning ?? "—")),
                ("تعداد ردیف کسری", dto.StockAvailable ? dto.ShortageCount.ToString(CultureInfo.InvariantCulture) : "—"),
                ("مرحله", dto.StageNo.ToString(CultureInfo.InvariantCulture) + (dto.StageInFlight ? " (در جریان)" : "")),
                ("تعداد کالای ناقص", dto.ShortItemCount.ToString(CultureInfo.InvariantCulture))
            };
            for (var i = 0; i < info.Length; i++) { sheet.Cell(2 + i, 1).Value = info[i].Label; sheet.Cell(2 + i, 2).Value = info[i].Value; }
            var head = 2 + info.Length + 1;
            // ستون‌های ۷ تا ۱۱ (۲۰۲۶-۱۱-۲۳، حواله‌ی مرحله‌ای): صادرشده، بسته بدون حواله، باقی‌مانده، این مرحله، وضعیت مرحله (ناقص/کامل/بسته)
            string[] headers = { "کالا", "واحد", "مصرف طبق فروش", stockLabel + " (لحظه‌ی پیش‌نمایش)", "اختلاف", "وضعیت",
                                 "صادرشده", "بسته بدون حواله", "باقی‌مانده", "این مرحله", "وضعیت مرحله" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(head, i + 1).Value = headers[i];
            sheet.Row(head).Style.Font.Bold = true;
            var row = head + 1;
            var stageItems = dto.Items.ToDictionary(i => i.ItemId);
            foreach (var l in dto.Lines)
            {
                if (stageItems.TryGetValue(l.ItemId, out var it))
                {
                    sheet.Cell(row, 7).Value = it.IssuedQty;
                    sheet.Cell(row, 8).Value = it.ClosedQty;
                    sheet.Cell(row, 9).Value = it.RemainingQty;
                    sheet.Cell(row, 10).Value = it.ProposedQty;
                    sheet.Cell(row, 11).Value = it.StatusLabel + (it.MissingQty > 0 ? " (" + Num(it.MissingQty) + ")" : "");
                    if (it.MissingQty > 0) sheet.Cell(row, 11).Style.Font.FontColor = XLColor.Red;
                }
                sheet.Cell(row, 1).Value = l.ItemName;
                sheet.Cell(row, 2).Value = l.UnitTitle;
                sheet.Cell(row, 3).Value = l.Qty;
                if (l.ErpStockQty.HasValue) sheet.Cell(row, 4).Value = l.ErpStockQty.Value;
                if (l.StockDiff.HasValue)
                {
                    sheet.Cell(row, 5).Value = l.StockDiff.Value;
                    if (l.StockDiff.Value < 0)
                    {
                        sheet.Cell(row, 5).Style.Font.FontColor = XLColor.Red;
                        sheet.Cell(row, 6).Value = ShortageLabel;
                        sheet.Cell(row, 6).Style.Font.FontColor = XLColor.Red;
                    }
                }
                row++;
            }
            sheet.Columns().AdjustToContents();

            var notes = workbook.Worksheets.Add("در حواله نیامد");
            notes.RightToLeft = true;
            notes.Cell(1, 1).Value = "کالای سپیدز"; notes.Cell(1, 2).Value = "روش فروش"; notes.Cell(1, 3).Value = "تعداد"; notes.Cell(1, 4).Value = "دلیل";
            notes.Row(1).Style.Font.Bold = true;
            var nr = 2;
            foreach (var s in skipped)
            {
                notes.Cell(nr, 1).Value = s.ItemTitle; notes.Cell(nr, 2).Value = s.SaleMethodTitle; notes.Cell(nr, 3).Value = s.Quantity; notes.Cell(nr, 4).Value = s.Reason;
                nr++;
            }
            if (dto.Warnings.Count > 0)
            {
                nr++;
                notes.Cell(nr, 1).Value = "هشدارها";
                notes.Cell(nr, 1).Style.Font.Bold = true;
                nr++;
                foreach (var w in dto.Warnings) notes.Cell(nr++, 1).Value = w;
            }
            notes.Columns().AdjustToContents();
            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return (ms.ToArray(), "sales-issuance-preview-" + dto.FacilityId + "-" + dto.Date + ".xlsx");
        }

        /// <summary>زمان UTC به وقت تهران: تاریخ جلالی + ساعت.</summary>
        private static string TehranStamp(DateTime utc)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TehranTime.Zone);
            return TehranTime.ToJalali(DateOnly.FromDateTime(local)) + " " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ کمکی‌ها

        private static void EnsureAccess(CurrentUserInfo user)
        {
            if (!BranchRoles.MayUseConsumptionVariance(user.Role, user.ImpersonatorUserId != null, user.CanUseConsumptionVariance))
                throw new BranchOrderException(403, "no_access", NoAccessMessage);
        }

        /// <summary>شعبه (ادمین کل باید انتخاب کند) و روز (الزامی، نه آینده).</summary>
        private (int Facility, DateOnly Date) Target(CurrentUserInfo user, int facilityId, DateOnly? date)
        {
            var fid = facilityId > 0 ? facilityId : user.FacilityId;
            if (fid <= 0) throw new BranchOrderException(400, "facility_missing", "شعبه را انتخاب کنید.");
            if (FacilityIds.CentralWarehouse > 0 && fid == FacilityIds.CentralWarehouse)
                throw new BranchOrderException(400, "central_warehouse", "انحراف مصرف برای انبار مرکزی محاسبه نمی‌شود؛ یک شعبه را انتخاب کنید.");
            if (!user.CanAccessFacility(fid)) throw new BranchOrderException(403, "forbidden", Infrastructure.Auth.FacilityScopeAttribute.DeniedMessage);
            if (date is not DateOnly d) throw new BranchOrderException(400, "date_missing", "تاریخ را انتخاب کنید.");
            if (d > _today()) throw new BranchOrderException(400, "future_date", "روزهای آینده قابل انتخاب نیستند.");
            return (fid, d);
        }

        /// <summary>کاربر شعبه (و ورود به‌جای کاربر): اکانت ERP خودش؛ ادمین کل: اکانت ERP یک کاربر فعال همان شعبه (FacilityErpCredentialResolver).</summary>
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

        private async Task<ConsumptionVarianceDay> GetOrCreateDayAsync(int fid, DateOnly date)
        {
            var day = await _db.ConsumptionVarianceDays.FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            if (day != null) return day;
            day = new ConsumptionVarianceDay { FacilityId = fid, Date = date };
            _db.ConsumptionVarianceDays.Add(day);
            try
            {
                await _db.SaveChangesAsync();
                return day;
            }
            catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                // درخواست هم‌زمان دیگری همین روز را ساخت
                _db.ChangeTracker.Clear();
                return await _db.ConsumptionVarianceDays.FirstAsync(d => d.FacilityId == fid && d.Date == date);
            }
        }

        private async Task<ConsumptionVarianceDay> ReloadAsync(int id)
        {
            _db.ChangeTracker.Clear();
            return await _db.ConsumptionVarianceDays.AsNoTracking().FirstAsync(d => d.Id == id);
        }

        /// <summary>خطای قطعی (درخواست به ERP نرسید یا صریحاً رد شد): ۴xx جز ۴۰۸/۴۰۹، یا خطای /auth (همان StaffMeal).</summary>
        private static bool IsDefiniteFailure(Exception ex)
            => ex is Infrastructure.ErpClient.ErpException e
               && (e.IsAuthFailure || (e.StatusCode >= 400 && e.StatusCode < 500 && e.StatusCode != 408 && e.StatusCode != 409))
               || ex is UriFormatException;

        /// <summary>Pending قدیمی‌تر از ۱۵ دقیقه = Unknown.</summary>
        public static SalesIssuanceStatus Effective(ConsumptionVarianceDay d)
            => d.SalesIssuanceStatus == SalesIssuanceStatus.Pending && (d.SalesIssuanceUpdatedAt ?? d.UpdatedAt) < DateTime.UtcNow - StalePendingAfter
                ? SalesIssuanceStatus.Unknown
                : d.SalesIssuanceStatus;

        public static string StatusKey(SalesIssuanceStatus s) => s switch
        {
            SalesIssuanceStatus.Pending => "pending",
            SalesIssuanceStatus.Unknown => "unknown",
            SalesIssuanceStatus.Posted => "posted",
            SalesIssuanceStatus.Issued => "issued",
            _ => "none"
        };

        public static string StatusLabel(SalesIssuanceStatus s) => s switch
        {
            SalesIssuanceStatus.Pending => "در حال ثبت",
            SalesIssuanceStatus.Unknown => "نامشخص — در ERP بررسی شود",
            SalesIssuanceStatus.Posted => "ثبت شده، در انتظار تأیید نهایی",
            SalesIssuanceStatus.Issued => "ثبت و تأیید شده",
            _ => "ثبت نشده"
        };

        private static ConsumptionVarianceLineDto ToDto(ConsumptionVarianceLine l) => new()
        {
            ItemId = l.ItemId,
            ItemName = l.ItemName,
            UnitId = l.UnitId,
            UnitTitle = l.UnitTitle,
            OpeningQty = l.OpeningQty,
            ReceiptsQty = l.ReceiptsQty,
            IssuancesQty = l.IssuancesQty,
            IssuancesByPurpose = ReadPurposes(l.IssuancesByPurposeJson),
            SalesQty = l.SalesQty,
            ComputedClosingQty = l.ComputedClosingQty,
            HasUnconvertedUnits = l.HasUnconvertedUnits,
            CountedQty = l.CountedQty,
            ErpClosingQty = l.ErpClosingQty,
            VarianceQty = l.VarianceQty,
            UnitPrice = l.UnitPrice,
            VarianceAmount = l.VarianceAmount,
            RequiredSalesQty = l.RequiredSalesQty,
            IssuedSalesQty = l.IssuedSalesQty,
            NotIssuedQty = l.NotIssuedQty
        };

        internal static List<SalesIssuanceLineDto> ReadLines(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<SalesIssuanceLineDto>();
            try { return JsonSerializer.Deserialize<List<SalesIssuanceLineDto>>(json) ?? new List<SalesIssuanceLineDto>(); }
            catch (JsonException) { return new List<SalesIssuanceLineDto>(); }
        }

        private static List<SalesExplosionSkippedDto> ReadSkipped(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<SalesExplosionSkippedDto>();
            try { return JsonSerializer.Deserialize<List<SalesExplosionSkippedDto>>(json) ?? new List<SalesExplosionSkippedDto>(); }
            catch (JsonException) { return new List<SalesExplosionSkippedDto>(); }
        }

        private static List<string> ReadWarnings(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<string>();
            try { return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>(); }
            catch (JsonException) { return new List<string>(); }
        }

        private static Dictionary<string, decimal> ReadPurposes(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, decimal>();
            try { return JsonSerializer.Deserialize<Dictionary<string, decimal>>(json) ?? new Dictionary<string, decimal>(); }
            catch (JsonException) { return new Dictionary<string, decimal>(); }
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string Num(decimal d) => d.ToString("0.###", CultureInfo.InvariantCulture);

        private static string Trim(string? s, int max)
        {
            s ??= string.Empty;
            return s.Length <= max ? s : s[..max];
        }
    }
}
