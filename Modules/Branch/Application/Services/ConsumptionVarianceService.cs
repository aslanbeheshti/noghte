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
        Task<ConsumptionVarianceActionResultDto> ComputeAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<ConsumptionVarianceActionResultDto> CloseDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<ConsumptionVarianceActionResultDto> ReopenDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request);
        Task<(byte[] Content, string FileName)> ExportExcelAsync(CurrentUserInfo user, int facilityId, DateOnly? date);
        Task<(byte[] Content, string FileName)> ExportPreviewExcelAsync(CurrentUserInfo user, int facilityId, DateOnly? date);
    }

    /// <summary>
    /// «انحراف مصرف روزانه» فاز ۱ (پلن plan-ns-shemroon-branch-consumption-variance، ۲۰۲۶-۱۱-۲۲). مرحله‌ها برای هر شعبه و روز:
    /// ۱) دریافت فروش سپیدز همان شعبه و روز (فقط خواندن)؛ ۲) شکستن لایه‌ی ۱ BOM فروش با کانال و تبدیل واحد (ConsumptionVarianceExplosion)؛
    /// ۳) یک حواله‌ی فروش (purpose 9) از انبار شعبه، ثبت + تأیید نهایی، فقط یکی در روز (Pending/Unknown/Posted/Issued)؛
    /// ۴) شمارش در صفحه‌ی «شمارش انبار» (همان تصحیح موجودی موجود)؛ ۵) محاسبه‌ی انحراف = شمارش − (ابتدا + رسید − حواله − فروش)؛ ۶) بستن روز.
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
        public const string RecomputeNeededMessage = "از آخرین محاسبه، حواله‌ی فروش یا شمارش این روز تغییر کرده؛ قبل از بستن روز دوباره «محاسبه‌ی انحراف» را بزنید.";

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
            state.ClosedAt = day.ClosedAt;
            state.ClosedBy = day.ClosedBy;
            state.ReopenedAt = day.ReopenedAt;
            state.ReopenedBy = day.ReopenedBy;
            state.Warnings = ReadWarnings(day.WarningsJson);
            state.Skipped = ReadSkipped(day.SkippedJson);
            state.Lines = day.Lines.OrderBy(l => l.ItemName, StringComparer.Ordinal).Select(ToDto).ToList();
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
            if (existing != null && existing.SalesIssuanceStatus != SalesIssuanceStatus.None)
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

        // ------------------------------------------------------------------ ۲) پیش‌نمایش شکستن لایه‌ی ۱

        public async Task<SalesExplosionDto> PreviewAsync(CurrentUserInfo user, int facilityId, DateOnly? date)
        {
            EnsureAccess(user);
            var (fid, day) = Target(user, facilityId, date);
            var record = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == day);
            if (record != null && record.SalesIssuanceStatus != SalesIssuanceStatus.None)
            {
                var locked = ReadLines(record.SalesLinesJson);
                var status = Effective(record);
                var lockedDto = new SalesExplosionDto
                {
                    FacilityId = fid,
                    Date = Iso(day),
                    Lines = locked,
                    LinesHash = record.SalesLinesHash ?? ConsumptionVarianceExplosion.Hash(locked),
                    Locked = true,
                    CanPost = status == SalesIssuanceStatus.Posted && record.Status == ConsumptionVarianceDayStatus.Open,
                    BlockReason = status switch
                    {
                        SalesIssuanceStatus.Issued => AlreadyIssuedMessage,
                        SalesIssuanceStatus.Posted => null,
                        SalesIssuanceStatus.Unknown => UnknownMessage,
                        _ => InProgressMessage
                    },
                    StockLabel = CurrentStockLabel
                };
                // روز قفل: ردیف‌ها همان ثبت‌شده‌ها؛ موجودی باز هم زنده خوانده می‌شود (فقط اطلاع). نبودن اکانت ERP = فقط هشدار.
                IErpClient? lockedErp = null;
                if (locked.Count > 0)
                {
                    try { lockedErp = await ErpForAsync(user, fid); }
                    catch (BranchOrderException ex) { SetStockFailed(lockedDto, ex.Message); }
                }
                if (lockedErp != null) await AttachStockAsync(lockedErp, fid, lockedDto);
                return lockedDto;
            }

            var erp = await ErpForAsync(user, fid);
            var dto = await BuildExplosionAsync(erp, fid, day);
            if (record?.Status == ConsumptionVarianceDayStatus.Closed)
            {
                dto.CanPost = false;
                dto.BlockReason = DayClosedMessage;
            }
            dto.StockLabel = ErpStockLabel;
            await AttachStockAsync(erp, fid, dto);
            return dto;
        }

        public const string ErpStockLabel = "موجودی ERP";
        public const string CurrentStockLabel = "موجودی فعلی";
        public const string StockReadFailedMessage = "موجودی ERP خوانده نشد";
        public const string ShortageLabel = "کسری";

        /// <summary>
        /// موجودی فعلی انبار شعبه (GET inventory-items، BranchInventoryReader) کنار هر ردیف پیش‌نمایش: ErpStockQty به واحد ردیف
        /// (بدون ردیف موجودی = ۰) و StockDiff = موجودی − مقدار. فقط نمایش: ردیف‌ها، هش و ثبت دست نمی‌خورند.
        /// این خواندن جدا از موجودی «تا ابتدای روز» انتخاب نسخه‌ی PFA است (آن یکی تاریخ‌دار است و باید همان بماند تا ردیف‌ها و هش عوض نشوند).
        /// خطای خواندن یا فهرست ناقص = ستون‌ها خالی + هشدار؛ پیش‌نمایش کار می‌کند.
        /// </summary>
        private async Task AttachStockAsync(IErpClient erp, int fid, SalesExplosionDto dto)
        {
            if (dto.Lines.Count == 0) return;
            try
            {
                var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erp, fid);
                if (!read.Complete)
                {
                    SetStockFailed(dto, read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
                    return;
                }
                var stock = new Dictionary<int, (decimal Qty, int UnitId)>();
                foreach (var el in read.Rows)
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp) || idProp.ValueKind != JsonValueKind.Number || !idProp.TryGetInt32(out var id)) continue;
                    var qty = el.TryGetProperty("onHandQty", out var q) && q.ValueKind == JsonValueKind.Number && q.TryGetDecimal(out var qd) ? qd : 0m;
                    var unit = el.TryGetProperty("unitId", out var u) && u.ValueKind == JsonValueKind.Number && u.TryGetInt32(out var ui) ? ui : 0;
                    stock.TryAdd(id, (qty, unit));
                }

                var rates = new Dictionary<(int From, int To), decimal?>();
                var unconverted = new List<string>();
                foreach (var line in dto.Lines)
                {
                    decimal? onHand = 0m;
                    if (stock.TryGetValue(line.ItemId, out var s))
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
                    line.ErpStockQty = onHand == null ? null : Math.Round(onHand.Value, ConsumptionVarianceExplosion.QtyDecimals, MidpointRounding.AwayFromZero);
                    line.StockDiff = line.ErpStockQty == null ? null : line.ErpStockQty.Value - line.Qty;
                }
                dto.StockAvailable = true;
                dto.StockReadAt = DateTime.UtcNow;
                dto.ShortageCount = dto.Lines.Count(l => l.StockDiff < 0);
                if (unconverted.Count > 0)
                    dto.Warnings.Add("موجودی ERP این کالاها با واحد دیگری است و ضریب تبدیل پیدا نشد (ستون موجودی خالی): " + string.Join("، ", unconverted));
            }
            catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
            {
                _logger?.LogWarning(ex, "ConsumptionVariance preview: branch stock read failed for facility {FacilityId}", fid);
                SetStockFailed(dto, null);
            }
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

        // ------------------------------------------------------------------ ۳) حواله‌ی فروش

        public async Task<ConsumptionVarianceActionResultDto> PostSalesIssuanceAsync(CurrentUserInfo user, PostSalesIssuanceRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var erp = await ErpForAsync(user, fid);
            var day = await GetOrCreateDayAsync(fid, date);
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);

            switch (Effective(day))
            {
                case SalesIssuanceStatus.Issued:
                    throw new BranchOrderException(409, "already_issued", AlreadyIssuedMessage, day.SalesIssuanceReferenceNo);
                case SalesIssuanceStatus.Posted:
                    // حواله ساخته شده و فقط تأییدش مانده: POST دوباره نه، فقط تأیید
                    return await AcceptAndFinishAsync(user, erp, day);
                case SalesIssuanceStatus.Unknown:
                    throw new BranchOrderException(409, "outcome_unknown", UnknownMessage, day.SalesIssuanceReferenceNo);
                case SalesIssuanceStatus.Pending:
                    throw new BranchOrderException(409, "in_progress", InProgressMessage);
            }

            // امروز فقط با تأیید صریح (فروش امروز شاید کامل نباشد؛ بعد از ثبت، فروش روز قفل است). روزهای گذشته بدون آن.
            if (date == _today() && !request.ConfirmToday)
                throw new BranchOrderException(400, "confirm_today", ConfirmTodayMessage);

            var preview = await BuildExplosionAsync(erp, fid, date);
            if (!preview.CanPost) throw new BranchOrderException(400, "nothing_to_post", preview.BlockReason ?? NoLinesMessage);
            if (!string.Equals((request.LinesHash ?? "").Trim(), preview.LinesHash, StringComparison.Ordinal))
                throw new BranchOrderException(409, "stale_view", StaleViewMessage);

            // ۱) گرفتن قفل روز: فقط اگر هنوز None است (یک حواله در روز؛ درخواست هم‌زمان دوم ۰ ردیف به‌روز می‌کند).
            // محاسبه‌ی قبلی هم بی‌اعتبار می‌شود (فروش روز عوض شد).
            var now = DateTime.UtcNow;
            var linesJson = JsonSerializer.Serialize(preview.Lines, StoreJson);
            var skippedJson = JsonSerializer.Serialize(preview.Skipped, StoreJson);
            var claimed = await _db.ConsumptionVarianceDays
                .Where(d => d.Id == day.Id && d.SalesIssuanceStatus == SalesIssuanceStatus.None && d.Status == ConsumptionVarianceDayStatus.Open)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.SalesIssuanceStatus, SalesIssuanceStatus.Pending)
                    .SetProperty(d => d.SalesLinesHash, preview.LinesHash)
                    .SetProperty(d => d.SalesLinesJson, linesJson)
                    .SetProperty(d => d.SkippedJson, skippedJson)
                    .SetProperty(d => d.ComputedAt, (DateTime?)null)
                    .SetProperty(d => d.SalesIssuanceByUserId, (int?)user.UserId)
                    .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                    .SetProperty(d => d.UpdatedAt, now));
            if (claimed != 1)
            {
                var current = await ReloadAsync(day.Id);
                throw Effective(current) switch
                {
                    SalesIssuanceStatus.Issued or SalesIssuanceStatus.Posted => new BranchOrderException(409, "already_issued", AlreadyIssuedMessage, current.SalesIssuanceReferenceNo),
                    SalesIssuanceStatus.Unknown => new BranchOrderException(409, "outcome_unknown", UnknownMessage),
                    _ => current.Status == ConsumptionVarianceDayStatus.Closed
                        ? new BranchOrderException(409, "day_closed", DayClosedMessage)
                        : new BranchOrderException(409, "in_progress", InProgressMessage)
                };
            }

            // ۲) تنها POST این ماژول: حواله‌ی فروش purpose 9 از انبار شعبه
            string response;
            try
            {
                response = await erp.PostAsync("issuances", new Dictionary<string, object?>
                {
                    ["facilityId"] = fid,
                    ["destinationFacilityId"] = null,
                    ["purpose"] = SalesPurpose,
                    ["date"] = IssuanceWriter.DateString(date),
                    ["items"] = preview.Lines.Select(l => new { productFeatureApplicabilityId = l.ItemId, unitId = l.UnitId, qty = l.Qty }).ToList(),
                    ["description"] = SalesIssuanceDescription
                });
            }
            catch (Exception ex) when (IsDefiniteFailure(ex))
            {
                // درخواست به ERP نرسید یا صریحاً رد شد: روز آزاد. رد ۴xx ERP = ۴۰۰ erp_refused با پیام خود ERP؛ خطای /auth = ۵۰۲ مثل قبل
                await SetStatusAsync(day.Id, SalesIssuanceStatus.Pending, SalesIssuanceStatus.None, clearLines: true);
                if (ex is Infrastructure.ErpClient.ErpException { IsAuthFailure: false } refused)
                    throw new BranchOrderException(400, "erp_refused", "خطا در ثبت حواله‌ی فروش در ERP: " +
                        (IssuanceWriter.ExtractErpErrorMessage(refused.ResponseBody ?? string.Empty) ?? refused.Message));
                throw;
            }
            catch (Exception ex)
            {
                await SetStatusAsync(day.Id, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Unknown);
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(), ex);
            }

            var errorMsg = IssuanceWriter.ExtractErpErrorMessage(response);
            if (errorMsg != null)
            {
                await SetStatusAsync(day.Id, SalesIssuanceStatus.Pending, SalesIssuanceStatus.None, clearLines: true);
                throw new BranchOrderException(400, "erp_refused", "خطا در ثبت حواله‌ی فروش در ERP: " + errorMsg);
            }
            var referenceNo = IssuanceWriter.StrictReferenceNo(response);
            if (referenceNo == null)
            {
                await SetStatusAsync(day.Id, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Unknown);
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(),
                    new InvalidOperationException("پاسخ ERP شماره‌ی سند نداشت: " + Trim(response ?? string.Empty, 300)));
            }

            // ۳) بعد از گرفتن شماره: Posted (هر خطای بعدی شماره را نگه می‌دارد)
            await SetStatusAsync(day.Id, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Posted, referenceNo: Trim(referenceNo, 500));
            var posted = await ReloadAsync(day.Id);
            return await AcceptAndFinishAsync(user, erp, posted);
        }

        /// <summary>۳ب) تأیید نهایی حواله‌ی ساخته‌شده (PUT issuances/{id}/status/accept).</summary>
        private async Task<ConsumptionVarianceActionResultDto> AcceptAndFinishAsync(CurrentUserInfo user, IErpClient erp, ConsumptionVarianceDay day)
        {
            var refNo = day.SalesIssuanceReferenceNo ?? string.Empty;
            // همیشه اول وضعیت فعلی حواله در ERP خوانده می‌شود (حتی با شناسه‌ی معلوم): اگر قبلاً تأیید شده، PUT دوباره زده نمی‌شود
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
                    "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی وضعیتش برای تأیید نهایی از ERP خوانده نشد؛ کمی بعد دوباره «ثبت حواله‌ی فروش» را بزنید (فقط تأیید انجام می‌شود).", refNo);
            var erpId = found.Value.Id;
            if (day.SalesIssuanceErpId != erpId)
                await _db.ConsumptionVarianceDays.Where(d => d.Id == day.Id && d.SalesIssuanceStatus == SalesIssuanceStatus.Posted)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.SalesIssuanceErpId, (int?)erpId));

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
                        "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی تأیید نهایی انجام نشد: " + ex.Message + " دوباره «ثبت حواله‌ی فروش» را بزنید (فقط تأیید انجام می‌شود).", refNo);
                }
                catch (Exception ex)
                {
                    await SetStatusAsync(day.Id, SalesIssuanceStatus.Posted, SalesIssuanceStatus.Unknown);
                    throw new ErpWriteOutcomeUnknownException(
                        "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی پاسخ تأیید نهایی دیر رسید؛ «بررسی در ERP» را بزنید.", ex);
                }
                var acceptError = IssuanceWriter.ExtractErpErrorMessage(acceptResponse);
                if (acceptError != null)
                    throw new BranchOrderException(400, "accept_refused",
                        "حواله‌ی فروش ساخته شد (شماره " + refNo + ") ولی ERP تأیید نهایی را رد کرد: " + acceptError + " بعد از رفع مشکل دوباره «ثبت حواله‌ی فروش» را بزنید (فقط تأیید انجام می‌شود).", refNo);
            }

            await SetStatusAsync(day.Id, SalesIssuanceStatus.Posted, SalesIssuanceStatus.Issued, issuedAt: DateTime.UtcNow, referenceNo: refNo);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "حواله‌ی فروش ثبت و تأیید نهایی شد. شماره سند: " + refNo,
                State = await GetStateAsync(user, day.FacilityId, day.Date)
            };
        }

        /// <summary>
        /// «بررسی در ERP» برای Unknown / Pending کهنه / Posted: با شماره‌ی سند (اگر هست) یا حواله‌های فروش «زنده»ی همان روز با توضیحات همین ماژول.
        /// یکی = پذیرفتن (ردیف‌ها با ردیف‌های ثبت‌شده مقایسه؛ اختلاف = ردیف‌های واقعی ERP + هشدار)؛ چند تا = ۴۰۹ (ادمین کل شماره‌ی مشخص را می‌پذیرد
        /// یا با تأیید صریح آزاد می‌کند)؛ هیچ = آزادسازی فقط با confirmRelease و بعد از CheckGraceAfter. هرگز آزادسازی خودکار.
        /// </summary>
        public async Task<ConsumptionVarianceActionResultDto> CheckSalesIssuanceAsync(CurrentUserInfo user, CheckSalesIssuanceRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var day = await _db.ConsumptionVarianceDays.AsNoTracking().FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            if (day == null || day.SalesIssuanceStatus == SalesIssuanceStatus.None)
                return new ConsumptionVarianceActionResultDto { Message = "برای این روز حواله‌ی فروشی ثبت نشده است.", State = await GetStateAsync(user, fid, date) };
            var status = Effective(day);
            if (status == SalesIssuanceStatus.Issued)
                return new ConsumptionVarianceActionResultDto { Message = AlreadyIssuedMessage + ".", State = await GetStateAsync(user, fid, date) };
            if (status == SalesIssuanceStatus.Pending)
                throw new BranchOrderException(409, "in_progress", InProgressMessage);

            var erp = await ErpForAsync(user, fid);
            var isAdmin = user.Role == BranchRoles.SuperAdmin;
            var adoptRef = (request.AdoptReferenceNo ?? "").Trim();
            if (adoptRef.Length > 0 && !isAdmin)
                throw new BranchOrderException(403, "admin_only", "پذیرفتن یک شماره‌ی سند مشخص فقط برای ادمین کل است.");
            string message;
            var warnings = new List<string>();
            if (!string.IsNullOrWhiteSpace(day.SalesIssuanceReferenceNo) && adoptRef.Length == 0)
            {
                var found = await ConsumptionVarianceErp.FindIssuanceByReferenceAsync(erp, fid, day.SalesIssuanceReferenceNo!);
                if (found == null)
                {
                    message = "حواله‌ی شماره " + day.SalesIssuanceReferenceNo + " در ERP پیدا نشد؛ در ERP بررسی شود.";
                }
                else
                {
                    await AdoptAsync(day.Id, found.Value.Id, day.SalesIssuanceReferenceNo!, found.Value.Status, null);
                    message = found.Value.Status == ConsumptionVarianceErp.ConfirmedStatus
                        ? "حواله‌ی فروش در ERP تأیید شده است."
                        : "حواله‌ی فروش در ERP ساخته شده ولی تأیید نهایی نشده؛ «ثبت حواله‌ی فروش» را بزنید تا فقط تأیید شود.";
                }
            }
            else
            {
                var all = await ConsumptionVarianceErp.FindSalesIssuancesAsync(erp, fid, date);
                var ours = all.Where(d => string.Equals(d.Description.Trim(), SalesIssuanceDescription, StringComparison.Ordinal)).ToList();
                ConsumptionVarianceErp.DayDocument? pick = null;
                if (adoptRef.Length > 0)
                {
                    pick = all.FirstOrDefault(d => string.Equals(d.ReferenceNo.Trim(), adoptRef, StringComparison.Ordinal))
                           ?? throw new BranchOrderException(404, "not_found", "حواله‌ی فروش شماره " + adoptRef + " برای این شعبه و روز در ERP پیدا نشد.");
                }
                else if (ours.Count == 1) pick = ours[0];

                if (pick != null)
                {
                    var linesJson = MismatchedLinesJson(day.SalesLinesJson, pick, warnings);
                    await AdoptAsync(day.Id, pick.Id, pick.ReferenceNo, pick.Status, linesJson);
                    message = "حواله‌ی فروش این روز در ERP پیدا شد (شماره " + pick.ReferenceNo + ")" +
                              (pick.Status == ConsumptionVarianceErp.ConfirmedStatus ? " و تأیید شده است." : "؛ تأیید نهایی نشده — «ثبت حواله‌ی فروش» را بزنید تا فقط تأیید شود.");
                }
                else if (ours.Count > 1 && !(isAdmin && request.ConfirmRelease))
                {
                    throw new BranchOrderException(409, "multiple_found",
                        "برای این روز " + ours.Count + " حواله‌ی فروش در ERP پیدا شد (" + string.Join("، ", ours.Select(x => x.ReferenceNo)) +
                        ")؛ ادمین کل باید یکی را بپذیرد یا روز را صریحاً آزاد کند.");
                }
                else if (!request.ConfirmRelease)
                {
                    throw new BranchOrderException(409, "confirm_release",
                        "در ERP حواله‌ی فروشی برای این روز پیدا نشد. اگر مطمئنید حواله‌ای ثبت نشده، آزادسازی روز را تأیید کنید (حداقل " +
                        (int)CheckGraceAfter.TotalMinutes + " دقیقه بعد از آخرین تلاش).");
                }
                else if ((day.SalesIssuanceUpdatedAt ?? day.UpdatedAt) > DateTime.UtcNow - CheckGraceAfter)
                {
                    throw new BranchOrderException(409, "check_later",
                        "هنوز " + (int)CheckGraceAfter.TotalMinutes + " دقیقه از آخرین تلاش نگذشته؛ کمی بعد دوباره «بررسی در ERP» را بزنید.");
                }
                else
                {
                    var released = await SetStatusAsync(day.Id, new[] { SalesIssuanceStatus.Unknown, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Posted },
                        SalesIssuanceStatus.None, clearLines: true);
                    if (released == 0) throw new BranchOrderException(409, "changed", "وضعیت حواله‌ی این روز هم‌زمان عوض شد؛ صفحه را تازه کنید.");
                    _logger?.LogWarning("ConsumptionVariance: day {DayId} sales issuance released by user {UserId}", day.Id, user.UserId);
                    message = "روز آزاد شد؛ می‌توانید حواله‌ی فروش را دوباره ثبت کنید.";
                }
            }
            return new ConsumptionVarianceActionResultDto { Message = message, Warnings = warnings, State = await GetStateAsync(user, fid, date) };
        }

        /// <summary>
        /// ردیف‌های حواله‌ی پیداشده در ERP با ردیف‌های ثبت‌شده‌ی روز برابرند؟ نه = JSON ردیف‌های واقعی ERP (برای ذخیره به‌عنوان فروش روز) + هشدار؛ بله = null.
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
            warnings.Add("ردیف‌های حواله‌ی " + doc.ReferenceNo + " در ERP با ردیف‌های ثبت‌شده در برنامه برابر نیست؛ ردیف‌های واقعی ERP به‌عنوان فروش این روز ذخیره شد.");
            return JsonSerializer.Serialize(erpLines, StoreJson);
        }

        private async Task AdoptAsync(int dayId, int erpId, string referenceNo, int? erpStatus, string? linesJson)
        {
            var issued = erpStatus == ConsumptionVarianceErp.ConfirmedStatus;
            var now = DateTime.UtcNow;
            var target = issued ? SalesIssuanceStatus.Issued : SalesIssuanceStatus.Posted;
            var from = new[] { SalesIssuanceStatus.Unknown, SalesIssuanceStatus.Pending, SalesIssuanceStatus.Posted };
            var q = _db.ConsumptionVarianceDays.Where(d => d.Id == dayId && from.Contains(d.SalesIssuanceStatus));
            int rows;
            if (linesJson != null)
            {
                var hash = ConsumptionVarianceExplosion.Hash(ReadLines(linesJson));
                rows = await q.ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.SalesIssuanceErpId, (int?)erpId)
                    .SetProperty(d => d.SalesIssuanceReferenceNo, Trim(referenceNo, 500))
                    .SetProperty(d => d.SalesIssuanceStatus, target)
                    .SetProperty(d => d.SalesLinesJson, linesJson)
                    .SetProperty(d => d.SalesLinesHash, hash)
                    .SetProperty(d => d.ComputedAt, (DateTime?)null)
                    .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                    .SetProperty(d => d.UpdatedAt, now));
            }
            else
            {
                rows = await q.ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.SalesIssuanceErpId, (int?)erpId)
                    .SetProperty(d => d.SalesIssuanceReferenceNo, Trim(referenceNo, 500))
                    .SetProperty(d => d.SalesIssuanceStatus, target)
                    .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                    .SetProperty(d => d.UpdatedAt, now));
            }
            if (rows == 0) throw new BranchOrderException(409, "changed", "وضعیت حواله‌ی این روز هم‌زمان عوض شد؛ صفحه را تازه کنید.");
            if (issued)
                await _db.ConsumptionVarianceDays.Where(d => d.Id == dayId && d.SalesIssuanceAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.SalesIssuanceAt, (DateTime?)now));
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
            switch (Effective(day))
            {
                case SalesIssuanceStatus.Issued:
                    sales = ReadLines(day.SalesLinesJson);
                    break;
                case SalesIssuanceStatus.None:
                    var daySales = await _source.GetDaySalesAsync(fid, date);
                    if (!daySales.HasItemSales && !daySales.HasChannelSales) throw new BranchOrderException(409, "sales_not_fetched", SalesNotFetchedMessage);
                    var preview = await BuildExplosionAsync(erp, fid, date);
                    if (preview.Lines.Count > 0) throw new BranchOrderException(409, "sales_not_issued", SalesNotIssuedMessage);
                    if (preview.BlockReason != NoLinesMessage) throw new BranchOrderException(409, "sales_blocked", preview.BlockReason ?? SalesNotFetchedMessage);
                    sales = new List<SalesIssuanceLineDto>();
                    warnings.AddRange(preview.Warnings);
                    warnings.Add("این روز ردیفی برای حواله‌ی فروش نداشت؛ فروش صفر در نظر گرفته شد.");
                    break;
                default:
                    throw new BranchOrderException(409, "sales_unresolved", "وضعیت حواله‌ی فروش این روز روشن نیست (" + StatusLabel(Effective(day)) + ")؛ ابتدا آن را تکمیل یا بررسی کنید.");
            }

            // خواندن‌های ERP (همه قبل از هر ذخیره؛ فهرست ناقص = خطا و هیچ ذخیره‌ای)
            var opening = await DailyInventorySnapshotService.GetInventoryAsOfDateAsync(erp, fid, date);
            var receipts = await ConsumptionVarianceErp.ReadConfirmedDayDocumentsAsync(erp, "receipts", fid, date);
            var issuances = (await ConsumptionVarianceErp.ReadConfirmedDayDocumentsAsync(erp, "issuances", fid, date))
                .Where(d => !IsOwnSalesIssuance(d, day)).ToList();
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
            items.UnionWith(countedByItem.Keys);

            var prices = await _source.LatestHifoPricesAsync(date, items.ToList());

            var lines = new List<ConsumptionVarianceLine>();
            var notCounted = 0;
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
                line.HasUnconvertedUnits = unconverted.Contains(id);
                line.ComputedClosingQty = line.HasUnconvertedUnits ? null : line.OpeningQty + line.ReceiptsQty - line.IssuancesQty - line.SalesQty;
                if (countedExists)
                {
                    if (countedByItem.TryGetValue(id, out var cq))
                    {
                        line.CountedQty = cq;
                        line.VarianceQty = line.ComputedClosingQty is decimal closing ? cq - closing : null;
                    }
                    else notCounted++;
                }
                if (prices.TryGetValue(id, out var price))
                {
                    var factor = pf?.UnitFactor is > 0 ? pf.UnitFactor : 1m;
                    line.UnitPrice = Math.Round(price * factor, 2);
                    if (line.VarianceQty is decimal v) line.VarianceAmount = Math.Round(v * line.UnitPrice.Value, 0, MidpointRounding.AwayFromZero);
                }
                lines.Add(line);
            }

            if (!countedExists) warnings.Add(NoCountLabel + ": برای این روز شمارش تأییدشده‌ای نیست؛ انحراف محاسبه نشد و موجودی روز بعد همان موجودی ERP است.");
            else if (notCounted > 0) warnings.Add(notCounted + " کالا در شمارش تأییدشده‌ی این روز نبود؛ انحراف آن‌ها خالی است.");
            if (unconverted.Count > 0)
                warnings.Add(unconverted.Count + " کالا در رسید/حواله با واحدی آمده‌اند که ضریب تبدیلش به واحد انبار در ERP تعریف نشده؛ پایان روز و انحراف آن‌ها خالی است: " +
                             string.Join("، ", lines.Where(l => l.HasUnconvertedUnits).Select(l => l.ItemName).Take(10)) + ".");
            var noPrice = lines.Count(l => l.VarianceQty.HasValue && l.UnitPrice == null);
            if (noPrice > 0) warnings.Add(noPrice + " کالا فی HIFO ذخیره‌شده ندارند؛ فقط مقدار انحراف نمایش داده می‌شود.");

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
                    .SetProperty(d => d.ComputedCountRows, countRows)
                    .SetProperty(d => d.ComputedCountUpdatedAt, countUpdated)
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
                Message = "انحراف " + lines.Count + " کالا محاسبه شد" + (countedExists ? "." : " («" + NoCountLabel + "»)."),
                Warnings = warnings,
                State = await GetStateAsync(user, fid, date)
            };
        }

        private static bool IsOwnSalesIssuance(ConsumptionVarianceErp.DayDocument doc, ConsumptionVarianceDay day)
        {
            if (day.SalesIssuanceErpId is int id && doc.Id == id) return true;
            return !string.IsNullOrWhiteSpace(day.SalesIssuanceReferenceNo)
                   && string.Equals(doc.ReferenceNo.Trim(), day.SalesIssuanceReferenceNo!.Trim(), StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ ۶) بستن روز

        public async Task<ConsumptionVarianceActionResultDto> CloseDayAsync(CurrentUserInfo user, ConsumptionVarianceDayRequest request)
        {
            EnsureAccess(user);
            var (fid, date) = Target(user, request.FacilityId, request.Date);
            var day = await _db.ConsumptionVarianceDays.FirstOrDefaultAsync(d => d.FacilityId == fid && d.Date == date);
            if (day == null || day.ComputedAt == null) throw new BranchOrderException(409, "not_computed", "ابتدا «محاسبه‌ی انحراف» را بزنید.");
            if (day.Status == ConsumptionVarianceDayStatus.Closed) throw new BranchOrderException(409, "day_closed", DayClosedMessage);

            // snapshot کهنه پذیرفته نمی‌شود: وضعیت حواله‌ی فروش، تعداد ردیف‌های شمارش تأییدشده و آخرین زمان تغییرشان باید همان لحظه‌ی محاسبه باشد
            var counts = await _db.InventoryCountEntries.AsNoTracking()
                .Where(c => c.FacilityId == fid && c.WorkingDate == date && c.IsConfirmed)
                .Select(c => c.UpdatedAt).ToListAsync();
            var countUpdated = counts.Count == 0 ? (DateTime?)null : counts.Max();
            if (day.ComputedSalesStatus != Effective(day) || day.ComputedCountRows != counts.Count || day.ComputedCountUpdatedAt != countUpdated)
                throw new BranchOrderException(409, "recompute_needed", RecomputeNeededMessage);

            var computedAt = day.ComputedAt;
            var closedBy = Trim(user.Username, 100);
            var now = DateTime.UtcNow;
            var rows = await _db.ConsumptionVarianceDays
                .Where(d => d.Id == day.Id && d.Status == ConsumptionVarianceDayStatus.Open && d.ComputedAt == computedAt)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, ConsumptionVarianceDayStatus.Closed)
                    .SetProperty(d => d.ClosedAt, (DateTime?)now)
                    .SetProperty(d => d.ClosedByUserId, (int?)user.UserId)
                    .SetProperty(d => d.ClosedBy, closedBy)
                    .SetProperty(d => d.UpdatedAt, now));
            if (rows != 1) throw new BranchOrderException(409, "recompute_needed", RecomputeNeededMessage);
            return new ConsumptionVarianceActionResultDto
            {
                Message = "روز " + TehranTime.ToJalali(date) + " بسته شد" + (day.CountedExists ? "." : " («" + NoCountLabel + "»؛ موجودی روز بعد = موجودی ERP)."),
                State = await GetStateAsync(user, fid, date)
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
                ("بستن روز", Stamp(state.ClosedAt, state.ClosedBy)),
                ("بازگشایی", Stamp(state.ReopenedAt, state.ReopenedBy))
            };
            for (var i = 0; i < info.Length; i++) { sheet.Cell(2 + i, 1).Value = info[i].Label; sheet.Cell(2 + i, 2).Value = info[i].Value; }
            var head = 2 + info.Length + 1;
            string[] headers = { "کالا", "واحد", "موجودی ابتدای روز", "رسیدهای دریافتی", "حواله‌های خروج", "تفکیک حواله‌های خروج", "حواله‌ی فروش",
                                 "موجودی پایان روز (محاسبه)", "موجودی شمارش‌شده", "انحراف از مصرف", "فی واحد", "مبلغ انحراف" };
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
                if (l.CountedQty.HasValue) sheet.Cell(row, 9).Value = l.CountedQty.Value;
                if (l.VarianceQty.HasValue) sheet.Cell(row, 10).Value = l.VarianceQty.Value;
                if (l.UnitPrice.HasValue) sheet.Cell(row, 11).Value = l.UnitPrice.Value;
                if (l.VarianceAmount.HasValue) sheet.Cell(row, 12).Value = l.VarianceAmount.Value;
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
                ("تعداد ردیف کسری", dto.StockAvailable ? dto.ShortageCount.ToString(CultureInfo.InvariantCulture) : "—")
            };
            for (var i = 0; i < info.Length; i++) { sheet.Cell(2 + i, 1).Value = info[i].Label; sheet.Cell(2 + i, 2).Value = info[i].Value; }
            var head = 2 + info.Length + 1;
            string[] headers = { "کالا", "واحد", "مقدار حواله", stockLabel + " (لحظه‌ی پیش‌نمایش)", "اختلاف", "وضعیت" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(head, i + 1).Value = headers[i];
            sheet.Row(head).Style.Font.Bold = true;
            var row = head + 1;
            foreach (var l in dto.Lines)
            {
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

        private Task<int> SetStatusAsync(int dayId, SalesIssuanceStatus from, SalesIssuanceStatus to, bool clearLines = false, string? referenceNo = null, DateTime? issuedAt = null)
            => SetStatusAsync(dayId, new[] { from }, to, clearLines, referenceNo, issuedAt);

        /// <summary>
        /// تغییر وضعیت حواله با ExecuteUpdate (مستقل از ChangeTracker) و فقط اگر وضعیت فعلی یکی از «from» باشد، تا نویسنده‌ی دیررس
        /// تلاش تازه‌تر را بازنویسی نکند. خروجی = تعداد ردیف به‌روزشده (۰ = وضعیت هم‌زمان عوض شده بود؛ لاگ می‌شود).
        /// رفتن به Posted/Issued که ذخیره نشد = ۵۰۰/۴۰۹ با شماره‌ی سند (دوباره ثبت نشود).
        /// </summary>
        private async Task<int> SetStatusAsync(int dayId, SalesIssuanceStatus[] from, SalesIssuanceStatus to, bool clearLines = false, string? referenceNo = null, DateTime? issuedAt = null)
        {
            var now = DateTime.UtcNow;
            var q = _db.ConsumptionVarianceDays.Where(d => d.Id == dayId && from.Contains(d.SalesIssuanceStatus));
            int rows;
            try
            {
                if (clearLines)
                    rows = await q.ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesIssuanceStatus, to)
                        .SetProperty(d => d.SalesLinesHash, (string?)null)
                        .SetProperty(d => d.SalesLinesJson, (string?)null)
                        .SetProperty(d => d.SkippedJson, (string?)null)
                        .SetProperty(d => d.SalesIssuanceReferenceNo, (string?)null)
                        .SetProperty(d => d.SalesIssuanceErpId, (int?)null)
                        .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                        .SetProperty(d => d.UpdatedAt, now));
                else if (issuedAt != null)
                    rows = await q.ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesIssuanceStatus, to)
                        .SetProperty(d => d.SalesIssuanceAt, issuedAt)
                        .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                        .SetProperty(d => d.UpdatedAt, now));
                else if (referenceNo != null)
                    rows = await q.ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesIssuanceStatus, to)
                        .SetProperty(d => d.SalesIssuanceReferenceNo, referenceNo)
                        .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                        .SetProperty(d => d.UpdatedAt, now));
                else
                    rows = await q.ExecuteUpdateAsync(s => s
                        .SetProperty(d => d.SalesIssuanceStatus, to)
                        .SetProperty(d => d.SalesIssuanceUpdatedAt, (DateTime?)now)
                        .SetProperty(d => d.UpdatedAt, now));
            }
            catch (Exception ex)
            {
                // Pending می‌ماند؛ آن هم ثبت دوباره را می‌بندد و بعد از ۱۵ دقیقه «نامشخص» دیده می‌شود
                _logger?.LogError(ex, "ConsumptionVariance: saving sales issuance status {Status} for day {DayId} failed (ref {Ref})", to, dayId, referenceNo);
                if (to == SalesIssuanceStatus.Posted || to == SalesIssuanceStatus.Issued)
                    throw new BranchOrderException(500, "sent_not_saved",
                        "حواله‌ی فروش در ERP ثبت شد" + (referenceNo != null ? " (شماره سند: " + referenceNo + ")" : "") +
                        " ولی ذخیره در برنامه ناموفق بود؛ دوباره ثبت نکنید و «بررسی در ERP» را بزنید.", referenceNo);
                return 0;
            }
            if (rows == 0)
            {
                _logger?.LogWarning("ConsumptionVariance: day {DayId} status changed concurrently; {From} → {To} skipped (ref {Ref})", dayId, string.Join(",", from), to, referenceNo);
                if (to == SalesIssuanceStatus.Posted || to == SalesIssuanceStatus.Issued)
                    throw new BranchOrderException(409, "changed",
                        "وضعیت حواله‌ی فروش این روز هم‌زمان عوض شد" + (referenceNo != null ? " (شماره سند ERP: " + referenceNo + ")" : "") +
                        "؛ دوباره ثبت نکنید و «بررسی در ERP» را بزنید.", referenceNo);
            }
            return rows;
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
            VarianceQty = l.VarianceQty,
            UnitPrice = l.UnitPrice,
            VarianceAmount = l.VarianceAmount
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
