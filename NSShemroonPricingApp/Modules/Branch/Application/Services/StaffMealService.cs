using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Services;
using TehranTime = NSShemroonPricingApp.Application.Common.TehranTime;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// «سفارش غذای پرسنلی» (افزوده‌ی ۲۰۲۶-۱۱-۰۷):
    /// - تقویم هفتگی شنبه تا جمعه؛ ادمین کل برای هر روز از کالاهای فعال «انبار غذای پرسنلی» (تنظیم قیمت‌گذاری StaffMealFacilityId،
    ///   پیش‌فرض ۴۵) یک یا چند غذا تعیین/حذف می‌کند و تعداد شعب سفارش‌دهنده‌ی هر روز را می‌بیند.
    /// - کاربر شعبه برای امروز یا بعد مقدار هر غذا را می‌دهد → یک حواله‌ی انتقال پیش‌نویس (purpose 7) از انبار غذای پرسنلی
    ///   به همان شعبه با تاریخ همان روز، با اعتبار ERP خود کاربر شعبه؛ شماره‌ی حواله نمایش داده می‌شود.
    /// - «سفارش تکمیلی» (۲۰۲۶-۱۱-۰۷): بعد از صدور حواله، شعبه می‌تواند برای همان روز (اگر هنوز قابل سفارش است) سفارش‌های بعدی بدهد؛
    ///   هر کدام ردیف جدا (Seq بعدی) و حواله‌ی پیش‌نویس جدا دارد؛ حواله‌ی قبلی ویرایش یا ادغام نمی‌شود.
    /// - ایمنی حواله‌ی تکراری: تا وقتی سفارشی از همان روزِ شعبه Pending/Unknown است سفارش تازه پذیرفته نمی‌شود؛
    ///   ردیف سفارش (یکتای FacilityId+Date+Seq) قبل از POST ساخته می‌شود؛ رد صریح ERP = همان ردیف آزاد می‌شود؛
    ///   تایم‌اوت/۵xx/۴۰۸/۴۰۹/پاسخ بدون شماره = Unknown و تلاش دوباره بسته (در ERP بررسی شود)؛ بعد از گرفتن شماره هر خطا شماره را نگه می‌دارد.
    ///   ردیف Pending قدیمی‌تر از ۱۵ دقیقه «نامشخص» حساب می‌شود. ادمین کل سفارش Pending/Unknown را بعد از بررسی ERP روشن می‌کند
    ///   (ثبت شماره‌ی حواله یا آزادسازی).
    /// - تنها نوشتن ERP همان یک POST issuances است؛ حواله تأیید/ویرایش/حذف نمی‌شود.
    /// </summary>
    public class StaffMealService : IStaffMealService
    {
        public const string StaffMealNotConfiguredMessage = "«انبار غذای پرسنلی» در تنظیمات قیمت‌گذاری تعیین نشده است؛ ابتدا آن را در «تنظیمات و اتصال» تنظیم کنید.";
        public const string SameSourceMessage = "انبار غذای پرسنلی نمی‌تواند هم مبدأ و هم مقصد حواله باشد.";
        public const string NothingToOrderMessage = "حداقل یک غذا با مقدار بیشتر از صفر وارد کنید.";
        public const string NegativeQtyMessage = "مقدار نمی‌تواند منفی باشد.";
        public const string QtyTooLargeMessage = "مقدار بیش از حد مجاز است.";
        public const string DuplicateItemMessage = "هر غذا فقط یک بار در سفارش می‌آید.";
        public const string DateMissingMessage = "روز را انتخاب کنید.";
        public const string PastDateMessage = "روزهای گذشته فقط قابل مشاهده‌اند.";
        public const string DateTooFarMessage = "تاریخ بیش از ۶۰ روز بعد مجاز نیست.";
        public const string InvalidDateMessage = "تاریخ نامعتبر است.";
        public const string NoMenuMessage = "برای این روز غذایی تعیین نشده است.";
        public const string NotInMenuMessage = "این غذا در غذاهای این روز نیست: ";
        public const string StaleViewMessage = "سفارش‌های این روز تغییر کرده است (مثلاً سفارش قبلی همین الان ثبت شد)؛ فهرست سفارش‌های روز را بررسی کنید و اگر هنوز لازم است دوباره سفارش دهید.";
        public const string UnknownOutcomeMessage = "نتیجه‌ی ثبت حواله‌ی این روز نامشخص است — در ERP بررسی شود. تا روشن شدن وضعیت (توسط ادمین کل)، سفارش دوباره ممکن نیست.";
        public const string PreviousUnresolvedMessage = "سفارش قبلی این روز هنوز نامشخص است (در حال ثبت یا نامشخص)؛ کمی صبر کنید و صفحه را دوباره باز کنید، یا از ادمین کل بخواهید بعد از بررسی در ERP وضعیت آن را روشن کند. تا آن موقع سفارش تازه برای این روز ممکن نیست.";
        public const string InProgressMessage ="سفارش این روز در حال ثبت است؛ کمی بعد صفحه را دوباره باز کنید. اگر وضعیت تغییر نکرد، در ERP بررسی شود.";
        public const string NotInWarehouseMessage = "این کالا در کالاهای فعال انبار غذای پرسنلی نیست: ";
        public const string AlreadyAssignedMessage = "این غذا قبلاً برای این روز تعیین شده است.";
        public const string MenuItemNotFoundMessage = "غذای مورد نظر پیدا نشد.";
        public const string OrderNotFoundMessage = "سفارش مورد نظر پیدا نشد.";
        public const string NotUnresolvedMessage = "فقط سفارش «در حال ثبت» یا «نامشخص» قابل روشن کردن است.";
        public const string RefMissingMessage = "شماره‌ی حواله‌ی ERP را وارد کنید.";
        public const string InvalidActionMessage = "عملیات نامعتبر است (فقط ثبت شماره‌ی حواله یا آزادسازی).";
        public const string SuperAdminOnlyMessage = "فقط ادمین کل غذای روزها را تعیین می‌کند.";
        public const string BranchUserOnlyMessage = "سفارش غذای پرسنلی فقط با کاربر همان شعبه ثبت می‌شود؛ ادمین کل نمی‌تواند به‌جای شعبه سفارش دهد.";
        public const string MenuDateTooFarMessage = "تعیین غذا بعد از پایان سال شمسی آینده مجاز نیست.";
        public const string RepeatEmptySourceMessage = "این هفته غذایی ندارد.";
        public const string RepeatUntilBeforeNextMessage = "هفته‌ی پایان باید بعد از همین هفته باشد.";
        public const string RepeatUntilTooFarMessage = "هفته‌ی پایان نمی‌تواند بعد از پایان سال شمسی آینده باشد.";
        public const string RepeatSourceTooFarMessage = "این هفته بعد از پایان سال شمسی آینده است و قابل تکرار نیست.";
        public const string RepeatConflictMessage ="هم‌زمان غذای روزها تغییر کرد؛ دوباره تلاش کنید.";
        public const string NoReaderCredentialsMessage = "برای خواندن کالاهای انبار غذای پرسنلی حساب ERP لازم است؛ هیچ پروفایل شعبه‌ی فعالی با حساب ERP پیدا نشد.";

        /// <summary>حداکثر ردیف نتیجه‌ی جست‌وجو</summary>
        public const int MaxResults = 50;

        /// <summary>حداکثر مقدار هر ردیف سفارش</summary>
        public const decimal MaxQty = 10000m;

        /// <summary>حداکثر فاصله‌ی روز سفارش شعبه از امروز (تعیین غذای ادمین تا پایان سال شمسی آینده: MenuHorizon)</summary>
        public const int MaxDaysAhead = 60;

        /// <summary>ردیف Pending قدیمی‌تر از این «نامشخص» حساب می‌شود (POST یا ذخیره‌ی بعدش نیمه‌کاره ماند).</summary>
        public static readonly TimeSpan StalePendingAfter = TimeSpan.FromMinutes(15);

        private static readonly string[] Weekdays = { "شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه" };
        private static readonly PersianCalendar Persian = new();

        /// <summary>
        /// بررسی سفارش‌های روشن‌نشده‌ی روز + تعیین Seq + درج ردیف Pending پشت سر هم (یک نمونه‌ی اپ)؛ فقط تا درج نگه داشته می‌شود، نه حین POST.
        /// یکتای FacilityId+Date+Seq پشتوانه‌ی دیتابیسی همین است.
        /// </summary>
        private static readonly SemaphoreSlim InsertLock = new(1, 1);

        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IFacilityErpCredentialResolver _credentialResolver;
        private readonly ISettingsService _settings;
        private readonly IMemoryCache? _cache;
        private readonly ILogger<StaffMealService>? _logger;
        private readonly Func<DateOnly> _today;

        public StaffMealService(BranchDbContext db, IErpClientFactory erpClientFactory, IFacilityErpCredentialResolver credentialResolver,
            ISettingsService settings, IMemoryCache? cache = null, ILogger<StaffMealService>? logger = null, Func<DateOnly>? today = null)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _credentialResolver = credentialResolver;
            _settings = settings;
            _cache = cache;
            _logger = logger;
            _today = today ?? TehranTime.Today;
        }

        // ------------------------------------------------------------------ تقویم

        public async Task<StaffMealWeekDto> GetWeekAsync(CurrentUserInfo user, DateOnly? start)
        {
            if (start is DateOnly s && (s.Year < 2000 || s.Year > 2100))
                throw new BranchOrderException(400, "invalid_date", InvalidDateMessage);
            var today = _today();
            var weekStart = WeekStartOf(start ?? today);
            var weekEnd = weekStart.AddDays(6);
            var isAdmin = user.Role == BranchRoles.SuperAdmin;
            var settings = await _settings.GetAsync();
            var sourceId = Math.Max(0, settings.StaffMealFacilityId);

            var menu = await _db.StaffMealMenuItems.AsNoTracking()
                .Where(m => m.Date >= weekStart && m.Date <= weekEnd)
                .ToListAsync();

            var ordersQuery = _db.StaffMealOrders.AsNoTracking().Include(o => o.Lines)
                .Where(o => o.Date >= weekStart && o.Date <= weekEnd);
            if (!isAdmin) ordersQuery = ordersQuery.Where(o => o.FacilityId == user.FacilityId);
            var orders = (await ordersQuery.ToListAsync())
                .Where(o => isAdmin ? user.CanAccessFacility(o.FacilityId) : o.FacilityId == user.FacilityId)
                .ToList();

            var dto = new StaffMealWeekDto
            {
                WeekStart = weekStart,
                WeekEnd = weekEnd,
                PrevWeekStart = weekStart.AddDays(-7),
                NextWeekStart = weekStart.AddDays(7),
                Today = today,
                CurrentWeekStart = WeekStartOf(today),
                YearEndWeekStart = DefaultUntilWeekStart(weekStart),
                MenuHorizon = MenuHorizon(today),
                OrderHorizon = today.AddDays(MaxDaysAhead),
                JalaliRange = Jalali(weekStart) + " تا " + Jalali(weekEnd),
                IsAdmin = isAdmin,
                FacilityId = isAdmin ? 0 : user.FacilityId,
                FacilityName = isAdmin ? string.Empty : FacilityName(user.FacilityId),
                StaffMealFacilityId = sourceId,
                StaffMealFacilityTitle = settings.StaffMealFacilityTitle ?? string.Empty,
                StaffMealConfigured = sourceId > 0
            };

            for (var k = 0; k < 7; k++)
            {
                var date = weekStart.AddDays(k);
                var dishes = menu.Where(m => m.Date == date)
                    .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
                    .Select(m => new StaffMealDishDto { Id = m.Id, ItemId = m.ItemId, ItemName = m.ItemName, UnitId = m.UnitId, UnitTitle = m.UnitTitle })
                    .ToList();
                var dayOrders = orders.Where(o => o.Date == date).ToList();
                var day = new StaffMealDayDto
                {
                    Date = date,
                    Weekday = WeekdayName(date),
                    JalaliDate = Jalali(date),
                    IsPast = date < today,
                    IsToday = date == today,
                    Dishes = dishes
                };
                if (isAdmin)
                {
                    var issued = dayOrders.Where(o => EffectiveStatus(o) == StaffMealOrderStatus.Issued).ToList();
                    day.OrderedBranchCount = issued.Select(o => o.FacilityId).Distinct().Count();
                    day.IssuedOrderCount = issued.Count;
                    day.UnresolvedOrderCount = dayOrders.Count(o => EffectiveStatus(o) != StaffMealOrderStatus.Issued);
                    day.Orders = dayOrders.OrderBy(o => FacilityName(o.FacilityId), StringComparer.Ordinal).ThenBy(o => o.FacilityId)
                        .ThenBy(o => o.Seq).ThenBy(o => o.Id).Select(ToDto).ToList();
                }
                else
                {
                    var mine = dayOrders.OrderBy(o => o.Seq).ThenBy(o => o.Id).ToList();
                    day.MyOrders = mine.Select(ToDto).ToList();
                    // سازگاری با صفحه‌ی قبلی: آخرین سفارش
                    day.MyOrder = day.MyOrders.LastOrDefault();
                    var anyUnresolved = mine.Any(o => EffectiveStatus(o) != StaffMealOrderStatus.Issued);
                    var orderable = user.Role == BranchRoles.Branch && date >= today && date <= today.AddDays(MaxDaysAhead) && dishes.Count > 0;
                    day.CanOrder = orderable && !anyUnresolved;
                    day.CanOrderMore = day.CanOrder && mine.Count > 0;
                    day.BlockedByUnresolved = orderable && anyUnresolved;
                }
                dto.Days.Add(day);
            }
            return dto;
        }

        // ------------------------------------------------------------------ تعیین غذا (ادمین کل)

        public async Task<StaffMealItemSearchDto> SearchItemsAsync(CurrentUserInfo user, string? q)
        {
            EnsureSuperAdmin(user);
            var settings = await _settings.GetAsync();
            var sourceId = RequireSource(settings.StaffMealFacilityId);
            var all = await ReadWarehouseItemsAsync(user, sourceId, useCache: true);

            var term = Normalize(q);
            var matches = all
                .Where(i => term.Length == 0
                            || Normalize(i.ItemName).Contains(term, StringComparison.Ordinal)
                            || i.ItemId.ToString(CultureInfo.InvariantCulture) == term)
                .OrderBy(i => i.ItemName, StringComparer.Ordinal).ThenBy(i => i.ItemId)
                .ToList();
            return new StaffMealItemSearchDto
            {
                StaffMealFacilityId = sourceId,
                StaffMealFacilityTitle = settings.StaffMealFacilityTitle ?? string.Empty,
                Total = matches.Count,
                Items = matches.Take(MaxResults).ToList()
            };
        }

        public async Task<StaffMealDishDto> AddMenuItemAsync(CurrentUserInfo user, AddStaffMealMenuItemRequest request)
        {
            EnsureSuperAdmin(user);
            if (request.Date is not DateOnly date)
                throw new BranchOrderException(400, "date_missing", DateMissingMessage);
            EnsureMenuDateInRange(date);
            if (await _db.StaffMealMenuItems.AnyAsync(m => m.Date == date && m.ItemId == request.ItemId))
                throw new BranchOrderException(400, "already_assigned", AlreadyAssignedMessage);

            var settings = await _settings.GetAsync();
            var sourceId = RequireSource(settings.StaffMealFacilityId);
            // اعتبارسنجی افزودن همیشه از ERP تازه (کش فقط برای جست‌وجو)
            var item = (await ReadWarehouseItemsAsync(user, sourceId, useCache: false)).FirstOrDefault(i => i.ItemId == request.ItemId)
                       ?? throw new BranchOrderException(400, "not_in_warehouse", NotInWarehouseMessage + request.ItemId);

            var maxSort = await _db.StaffMealMenuItems.Where(m => m.Date == date).Select(m => (int?)m.SortOrder).MaxAsync() ?? -1;
            var entry = new StaffMealMenuItem
            {
                Date = date,
                ItemId = item.ItemId,
                ItemName = Trim(item.ItemName, 300),
                UnitId = item.UnitId,
                UnitTitle = Trim(item.UnitTitle, 100),
                SortOrder = maxSort + 1,
                CreatedByUserId = user.UserId,
                CreatedAt = DateTime.UtcNow
            };
            _db.StaffMealMenuItems.Add(entry);
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(400, "already_assigned", AlreadyAssignedMessage);
            }
            return ToDish(entry);
        }

        public async Task<StaffMealDishDto> RemoveMenuItemAsync(CurrentUserInfo user, int menuItemId)
        {
            EnsureSuperAdmin(user);
            var entry = await _db.StaffMealMenuItems.FirstOrDefaultAsync(m => m.Id == menuItemId)
                        ?? throw new BranchOrderException(404, "not_found", MenuItemNotFoundMessage);
            if (entry.Date < _today())
                throw new BranchOrderException(400, "past_date", PastDateMessage);
            // ردیف‌های سفارش کپی جدا دارند؛ سفارش‌های ثبت‌شده‌ی این روز دست نمی‌خورند
            _db.StaffMealMenuItems.Remove(entry);
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // حذف هم‌زمان دیگری زودتر انجام شد
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(404, "not_found", MenuItemNotFoundMessage);
            }
            return ToDish(entry);
        }

        /// <summary>
        /// تکرار غذای هفته‌ی WeekStart برای هفته‌های بعد تا UntilWeekStart (پیش‌فرض: DefaultUntilWeekStart = هفته‌ی آخرین روز اسفند).
        /// هر روز هفته غذاهای همان روزِ هفته‌ی مبدأ را می‌گیرد (نام/واحد از ردیف‌های مبدأ؛ بدون تماس ERP).
        /// فقط روزهای خالی پر می‌شوند؛ روز غذادار دست نمی‌خورد (SkippedDays)؛ روز گذشته و بعد از MenuHorizon لمس نمی‌شود (OutOfRangeDays).
        /// خواندن اشغال روزهای مقصد و درج در یک تراکنش Serializable؛ سفارش‌ها دست نمی‌خورند.
        /// </summary>
        public async Task<RepeatWeekResult> RepeatWeekAsync(CurrentUserInfo user, RepeatWeekRequest request)
        {
            EnsureSuperAdmin(user);
            if (request?.WeekStart is not DateOnly start)
                throw new BranchOrderException(400, "date_missing", DateMissingMessage);
            if (start.Year < 2000 || start.Year > 2100 || (request.UntilWeekStart is DateOnly u0 && (u0.Year < 2000 || u0.Year > 2100)))
                throw new BranchOrderException(400, "invalid_date", InvalidDateMessage);

            var today = _today();
            var horizon = MenuHorizon(today);
            var source = WeekStartOf(start);
            if (source > horizon)
                throw new BranchOrderException(400, "source_too_far", RepeatSourceTooFarMessage);
            var until = WeekStartOf(request.UntilWeekStart ?? DefaultUntilWeekStart(source));
            if (until <= source)
                throw new BranchOrderException(400, "until_before_next", RepeatUntilBeforeNextMessage);
            if (until > horizon)
                throw new BranchOrderException(400, "date_too_far", RepeatUntilTooFarMessage);

            var sourceEnd = source.AddDays(6);
            var sourceRows = await _db.StaffMealMenuItems.AsNoTracking()
                .Where(m => m.Date >= source && m.Date <= sourceEnd)
                .ToListAsync();
            if (sourceRows.Count == 0)
                throw new BranchOrderException(400, "empty_source", RepeatEmptySourceMessage);

            // ردیف‌های مبدأ به ازای روز هفته (۰ = شنبه) به ترتیب نمایش.
            // عمداً بدون اعتبارسنجی دوباره در ERP (یک تماس برای ده‌ها روز لازم نیست): کالایی که در این فاصله در انبار غذای پرسنلی
            // غیرفعال شده باشد هم کپی می‌شود و مشکلش هنگام سفارش (رد ERP) دیده می‌شود؛ ادمین می‌تواند آن روزها را دستی اصلاح کند.
            var byOffset = sourceRows
                .GroupBy(m => m.Date.DayNumber - source.DayNumber)
                .OrderBy(g => g.Key)
                .Select(g => (Offset: g.Key, Rows: g.OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToList()))
                .ToList();

            var firstTarget = source.AddDays(7);
            var lastTarget = until.AddDays(6);
            int filled = 0, skipped = 0, outOfRange = 0, weeks = 0;
            // Serializable: بین خواندن «روز خالی است» و درج، افزودن هم‌زمان به همین روزها ممکن نیست (قفل بازه روی Date)
            await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            try
            {
                var occupied = (await _db.StaffMealMenuItems.AsNoTracking()
                        .Where(m => m.Date >= firstTarget && m.Date <= lastTarget)
                        .Select(m => m.Date)
                        .Distinct()
                        .ToListAsync())
                    .ToHashSet();

                var now = DateTime.UtcNow;
                for (var w = firstTarget; w <= until; w = w.AddDays(7))
                {
                    var anyInRange = false;
                    foreach (var (offset, rows) in byOffset)
                    {
                        var date = w.AddDays(offset);
                        if (date < today || date > horizon) { outOfRange++; continue; }
                        anyInRange = true;
                        if (occupied.Contains(date)) { skipped++; continue; }
                        var sort = 0;
                        foreach (var r in rows)
                        {
                            _db.StaffMealMenuItems.Add(new StaffMealMenuItem
                            {
                                Date = date,
                                ItemId = r.ItemId,
                                ItemName = r.ItemName,
                                UnitId = r.UnitId,
                                UnitTitle = r.UnitTitle,
                                SortOrder = sort++,
                                CreatedByUserId = user.UserId,
                                CreatedAt = now
                            });
                        }
                        filled++;
                    }
                    if (anyInRange) weeks++;
                }

                if (filled > 0)
                {
                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
            }
            catch (Exception ex) when ((ex is DbUpdateException du && SafetyStockBulkSaver.IsUniqueViolation(du)) || IsDeadlock(ex))
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(409, "conflict", RepeatConflictMessage);
            }
            catch
            {
                _db.ChangeTracker.Clear();
                throw;
            }

            _logger?.LogInformation("[StaffMeal] RepeatWeek by user {UserId}: source {Source} until {Until} → filled {Filled}, skipped {Skipped}, outOfRange {OutOfRange}, weeks {Weeks}",
                user.UserId, source, until, filled, skipped, outOfRange, weeks);

            return new RepeatWeekResult
            {
                FilledDays = filled,
                SkippedDays = skipped,
                OutOfRangeDays = outOfRange,
                Weeks = weeks,
                UntilWeekStart = until,
                Message = RepeatMessage(filled, skipped, outOfRange, weeks, until)
            };
        }

        public static string RepeatMessage(int filled, int skipped, int outOfRange, int weeks, DateOnly until)
            => filled + " روز پر شد؛ " + skipped + " روز چون غذا داشت دست نخورد؛ " + outOfRange + " روز گذشته یا بیرون از بازه‌ی مجاز لمس نشد ("
               + weeks + " هفته، تا هفته‌ی " + Jalali(until) + " تا " + Jalali(until.AddDays(6)) + ").";

        /// <summary>بن‌بست SQL Server (۱۲۰۵) بین دو تکرار هم‌زمان Serializable.</summary>
        private static bool IsDeadlock(Exception ex)
        {
            for (Exception? e = ex; e != null; e = e.InnerException)
                if (e is Microsoft.Data.SqlClient.SqlException sql && sql.Number == 1205) return true;
            return false;
        }

        // ------------------------------------------------------------------ سفارش (کاربر شعبه)

        public async Task<StaffMealOrderResultDto> OrderAsync(CurrentUserInfo user, StaffMealOrderRequest request)
        {
            var facilityId = request.FacilityId;
            EnsureBranchUserOf(user, facilityId);

            if (request.Date is not DateOnly date)
                throw new BranchOrderException(400, "date_missing", DateMissingMessage);
            EnsureDateInRange(date);

            var lines = request.Lines ?? new List<StaffMealOrderLineRequest>();
            if (lines.Any(l => l.Qty < 0))
                throw new BranchOrderException(400, "negative_qty", NegativeQtyMessage);
            if (lines.Any(l => l.Qty > MaxQty))
                throw new BranchOrderException(400, "qty_too_large", QtyTooLargeMessage);
            if (lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1))
                throw new BranchOrderException(400, "duplicate_item", DuplicateItemMessage);
            // گرد کردن قبل از فیلتر (مثل سفارش‌گذاری): کمتر از ۰٫۰۰۰۵ صفر حساب می‌شود
            var positive = lines.Select(l => (l.ItemId, Qty: Math.Round(l.Qty, 3))).Where(l => l.Qty > 0).ToList();
            if (positive.Count == 0)
                throw new BranchOrderException(400, "nothing_to_order", NothingToOrderMessage);

            var menu = await _db.StaffMealMenuItems.AsNoTracking().Where(m => m.Date == date).ToListAsync();
            if (menu.Count == 0)
                throw new BranchOrderException(400, "no_menu", NoMenuMessage);
            var byItem = new Dictionary<int, StaffMealMenuItem>();
            foreach (var m in menu) byItem.TryAdd(m.ItemId, m);
            var notInMenu = positive.Where(l => !byItem.ContainsKey(l.ItemId)).Select(l => l.ItemId).ToList();
            if (notInMenu.Count > 0)
                throw new BranchOrderException(400, "not_in_menu", NotInMenuMessage + string.Join("، ", notInMenu));

            var settings = await _settings.GetAsync();
            var sourceId = RequireSource(settings.StaffMealFacilityId);
            if (sourceId == facilityId)
                throw new BranchOrderException(400, "same_source_destination", SameSourceMessage);

            // اعتبار ERP خود کاربر شعبه (مثل MRP و سفارش‌گذاری)؛ کلاینت قبل از درج ردیف ساخته می‌شود (خطایش ردیف یتیم نمی‌گذارد)
            if (string.IsNullOrWhiteSpace(user.ErpUsername) || string.IsNullOrEmpty(user.ErpPasswordDecrypted))
                throw new BranchOrderException(400, "no_erp_credentials", MrpPreconditions.NoErpCredentialsMessage);
            var erp = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            // ۱) ردیف Pending قبل از POST (یکتای FacilityId+Date+Seq جلوی دو حواله برای یک درخواست هم‌زمان را می‌گیرد)
            var order = new StaffMealOrder
            {
                FacilityId = facilityId,
                Date = date,
                Status = StaffMealOrderStatus.Pending,
                SourceFacilityId = sourceId,
                CreatedByUserId = user.UserId,
                CreatedAt = DateTime.UtcNow
            };
            foreach (var l in positive)
            {
                var m = byItem[l.ItemId];
                order.Lines.Add(new StaffMealOrderLine { ItemId = m.ItemId, ItemName = m.ItemName, UnitId = m.UnitId, UnitTitle = m.UnitTitle, Qty = l.Qty });
            }

            await InsertLock.WaitAsync();
            try
            {
                // سفارش تکمیلی فقط وقتی همه‌ی سفارش‌های قبلی این روزِ شعبه Issued باشند (Pending/Unknown = شاید حواله‌ی دیگری در راه است)
                var dayOrders = await _db.StaffMealOrders.AsNoTracking().Where(o => o.FacilityId == facilityId && o.Date == date).ToListAsync();
                var unresolved = UnresolvedOf(dayOrders);
                if (unresolved != null) throw UnresolvedOrderError(unresolved, dayOrders);
                // ایمنی تکرار: صفحه تعداد سفارش‌هایی را که دیده بود می‌فرستد؛ اگر روز در این فاصله عوض شده (تلاش دوباره بعد از پاسخ گم‌شده،
                // تب دوم، نمای کهنه) سفارش تازه = حواله‌ی دوم ناخواسته → رد بدون POST
                if (dayOrders.Count != request.KnownOrderCount) throw StaleViewError();
                order.Seq = dayOrders.Count == 0 ? 1 : dayOrders.Max(o => o.Seq) + 1;
                _db.StaffMealOrders.Add(order);
                try
                {
                    await _db.SaveChangesAsync();
                }
                catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
                {
                    // درخواست هم‌زمان دیگری (مثلاً نمونه‌ی دیگر اپ) همین Seq را گرفت
                    _db.ChangeTracker.Clear();
                    var others = await _db.StaffMealOrders.AsNoTracking().Where(o => o.FacilityId == facilityId && o.Date == date).ToListAsync();
                    var other = UnresolvedOf(others);
                    throw other != null ? UnresolvedOrderError(other, others) : StaleViewError();
                }
            }
            finally
            {
                InsertLock.Release();
            }

            // ۲) تنها نوشتن ERP: یک حواله‌ی انتقال پیش‌نویس از انبار غذای پرسنلی به همین شعبه
            string response;
            try
            {
                response = await IssuanceWriter.PostDraftIssuanceRawAsync(
                    erp, sourceId, facilityId, IssuanceWriter.DateString(date),
                    order.Lines.Select(l => (l.ItemId, l.UnitId, l.Qty)));
            }
            catch (Exception ex) when (IsDefiniteFailure(ex))
            {
                // ۴xx (جز ۴۰۸/۴۰۹) یا خطای /auth: درخواست اصلی ثبت نشده → ردیف آزاد؛ کنترلر = ۵۰۲ erp_unavailable
                if (!await ReleaseAsync(order)) throw ReleaseFailedError(ex.Message);
                throw;
            }
            catch (Exception ex)
            {
                // تایم‌اوت/۵xx/۴۰۸/۴۰۹/قطع اتصال (یا هر خطای پیش‌بینی‌نشده): شاید حواله ثبت شده باشد → Unknown و تلاش دوباره بسته
                await MarkUnknownAsync(order);
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(), ex);
            }

            var errorMsg = IssuanceWriter.ExtractErpErrorMessage(response);
            if (errorMsg != null)
            {
                // رد صریح ERP = چیزی ثبت نشده → ردیف آزاد می‌شود تا کاربر دوباره تلاش کند
                if (!await ReleaseAsync(order)) throw ReleaseFailedError(errorMsg);
                throw new BranchOrderException(400, "erp_refused", "خطا در ثبت حواله در ERP: " + errorMsg);
            }

            var referenceNo = IssuanceWriter.StrictReferenceNo(response);
            if (referenceNo == null)
            {
                // succeeded=false بدون پیام یا پاسخ بدون شماره‌ی سند: هرگز Issued نمی‌شود
                await MarkUnknownAsync(order);
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(),
                    new InvalidOperationException("پاسخ ERP شماره‌ی سند نداشت: " + Trim(response ?? string.Empty, 300)));
            }

            // ۳) بعد از گرفتن شماره هر خطا شماره را نگه می‌دارد
            order.Status = StaffMealOrderStatus.Issued;
            order.ErpReferenceNo = Trim(referenceNo, 500);
            order.IssuedAt = DateTime.UtcNow;
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                Log(ex, "حواله‌ی غذای پرسنلی " + order.ErpReferenceNo + " ثبت شد ولی ذخیره‌ی وضعیت سفارش " + order.Id + " ناموفق بود؛ ذخیره‌ی مستقیم امتحان می‌شود.");
                await PersistIssuedDirectAsync(order.Id, order.ErpReferenceNo, order.IssuedAt.Value);
                throw new BranchOrderException(500, "sent_not_saved",
                    "حواله در ERP ثبت شد (شماره سند: " + order.ErpReferenceNo + ") ولی ذخیره در برنامه ناموفق بود؛ دوباره سفارش ندهید و موضوع را بررسی کنید.",
                    order.ErpReferenceNo);
            }

            return new StaffMealOrderResultDto
            {
                Message = (order.Seq > 1 ? "سفارش تکمیلی ثبت شد؛ " : string.Empty) + "حواله‌ی موقت در ERP ثبت شد. شماره سند: " + order.ErpReferenceNo,
                Order = ToDto(order)
            };
        }

        // ------------------------------------------------------------------ روشن کردن سفارش نامشخص (ادمین کل)

        public async Task<StaffMealOrderResultDto> ResolveOrderAsync(CurrentUserInfo user, int orderId, ResolveStaffMealOrderRequest request)
        {
            EnsureSuperAdmin(user);
            var order = await _db.StaffMealOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId);
            if (order == null || !user.CanAccessFacility(order.FacilityId))
                throw new BranchOrderException(404, "not_found", OrderNotFoundMessage);
            if (order.Status == StaffMealOrderStatus.Issued)
                throw new BranchOrderException(400, "not_unresolved", NotUnresolvedMessage, order.ErpReferenceNo);

            var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
            if (action == "issued")
            {
                var refNo = (request.ErpReferenceNo ?? string.Empty).Trim();
                if (refNo.Length == 0)
                    throw new BranchOrderException(400, "ref_missing", RefMissingMessage);
                order.Status = StaffMealOrderStatus.Issued;
                order.ErpReferenceNo = Trim(refNo, 500);
                order.IssuedAt = DateTime.UtcNow;
                await SaveResolveAsync();
                return new StaffMealOrderResultDto { Message = "شماره‌ی حواله ثبت شد.", Order = ToDto(order) };
            }
            if (action == "release")
            {
                var dto = ToDto(order);
                _db.StaffMealOrders.Remove(order);
                await SaveResolveAsync();
                return new StaffMealOrderResultDto { Message = "سفارش آزاد شد؛ شعبه می‌تواند دوباره سفارش دهد.", Order = dto };
            }
            throw new BranchOrderException(400, "invalid_action", InvalidActionMessage);
        }

        private async Task SaveResolveAsync()
        {
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(404, "not_found", OrderNotFoundMessage);
            }
        }

        // ------------------------------------------------------------------ کمکی‌های سفارش

        /// <summary>خطای قطعی (درخواست اصلی به ERP نرسیده یا صریحاً رد شده): ۴xx جز ۴۰۸/۴۰۹، یا خطای /auth.</summary>
        private static bool IsDefiniteFailure(Exception ex)
            => ex is Infrastructure.ErpClient.ErpException e
               && (e.IsAuthFailure || (e.StatusCode >= 400 && e.StatusCode < 500 && e.StatusCode != 408 && e.StatusCode != 409))
               || ex is UriFormatException;

        private static BranchOrderException ReleaseFailedError(string erpMessage)
            => new(409, "in_progress", "ERP حواله را ثبت نکرد (" + erpMessage + ") ولی آزاد کردن این روز در برنامه ناموفق بود؛ ادمین کل باید سفارش را «آزادسازی» کند.");

        /// <returns>true = ردیف حذف شد</returns>
        private async Task<bool> ReleaseAsync(StaffMealOrder order)
        {
            try
            {
                _db.StaffMealOrders.Remove(order);
                await _db.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                Log(ex, "آزاد کردن ردیف سفارش غذای پرسنلی " + order.Id + " بعد از رد ERP ناموفق بود؛ ردیف Pending ماند.");
                _db.ChangeTracker.Clear();
                return false;
            }
        }

        private async Task MarkUnknownAsync(StaffMealOrder order)
        {
            try
            {
                order.Status = StaffMealOrderStatus.Unknown;
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // ردیف Pending می‌ماند؛ آن هم تلاش دوباره را می‌بندد و بعد از ۱۵ دقیقه «نامشخص» دیده می‌شود
                Log(ex, "علامت «نامشخص» برای سفارش غذای پرسنلی " + order.Id + " ذخیره نشد.");
                _db.ChangeTracker.Clear();
            }
        }

        /// <summary>ذخیره‌ی مستقیم Issued + شماره (بدون ChangeTracker) وقتی SaveChanges بعد از POST شکست خورد.</summary>
        private async Task PersistIssuedDirectAsync(int orderId, string referenceNo, DateTime issuedAt)
        {
            try
            {
                _db.ChangeTracker.Clear();
                await _db.StaffMealOrders.Where(o => o.Id == orderId).ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, StaffMealOrderStatus.Issued)
                    .SetProperty(o => o.ErpReferenceNo, referenceNo)
                    .SetProperty(o => o.IssuedAt, issuedAt));
            }
            catch (Exception ex)
            {
                Log(ex, "ذخیره‌ی مستقیم شماره‌ی حواله " + referenceNo + " برای سفارش غذای پرسنلی " + orderId + " هم ناموفق بود.");
            }
        }

        /// <summary>وضعیت نمایشی/بررسی: Pending قدیمی‌تر از ۱۵ دقیقه = Unknown.</summary>
        public static StaffMealOrderStatus EffectiveStatus(StaffMealOrder o)
            => o.Status == StaffMealOrderStatus.Pending && o.CreatedAt < DateTime.UtcNow - StalePendingAfter
                ? StaffMealOrderStatus.Unknown
                : o.Status;

        /// <summary>اولین سفارش Pending/Unknown روز (Unknown مقدم؛ Pending قدیمی‌تر از ۱۵ دقیقه = Unknown)؛ null = همه Issued.</summary>
        private static StaffMealOrder? UnresolvedOf(IEnumerable<StaffMealOrder> orders)
            => orders.Where(o => EffectiveStatus(o) != StaffMealOrderStatus.Issued)
                .OrderBy(o => EffectiveStatus(o) == StaffMealOrderStatus.Unknown ? 0 : 1)
                .ThenBy(o => o.Seq)
                .FirstOrDefault();

        /// <summary>
        /// سفارش تازه رد می‌شود چون سفارشی از همین روز روشن نیست: Unknown = outcome_unknown، Pending تازه = in_progress (هر دو ۴۰۹).
        /// پیام «سفارش قبلی…» فقط وقتی حواله‌ی صادرشده‌ای هم هست (سفارش تکمیلی)؛ وگرنه پیام‌های اصلی سفارش اول.
        /// </summary>
        private static BranchOrderException UnresolvedOrderError(StaffMealOrder o, IEnumerable<StaffMealOrder> dayOrders)
        {
            var unknown = EffectiveStatus(o) == StaffMealOrderStatus.Unknown;
            var anyIssued = dayOrders.Any(x => EffectiveStatus(x) == StaffMealOrderStatus.Issued);
            return unknown
                ? new BranchOrderException(409, "outcome_unknown", anyIssued ? PreviousUnresolvedMessage : UnknownOutcomeMessage)
                : new BranchOrderException(409, "in_progress", anyIssued ? PreviousUnresolvedMessage : InProgressMessage);
        }

        private static BranchOrderException StaleViewError() => new(409, "stale_view", StaleViewMessage);

        // ------------------------------------------------------------------ کمکی‌ها

        /// <summary>شنبه‌ی هفته‌ای که date در آن است.</summary>
        public static DateOnly WeekStartOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 1) % 7));

        public static string WeekdayName(DateOnly date) => Weekdays[((int)date.DayOfWeek + 1) % 7];

        public static string Jalali(DateOnly date)
        {
            var dt = date.ToDateTime(TimeOnly.MinValue);
            return Persian.GetYear(dt).ToString("0000", CultureInfo.InvariantCulture) + "/"
                   + Persian.GetMonth(dt).ToString("00", CultureInfo.InvariantCulture) + "/"
                   + Persian.GetDayOfMonth(dt).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>شنبه‌ی هفته‌ای که آخرین روز اسفندِ سال شمسیِ date در آن است (پیش‌فرض پایان تکرار هفته).</summary>
        public static DateOnly YearEndWeekStart(DateOnly date) => WeekStartOf(JalaliYearEnd(date));

        /// <summary>
        /// پیش‌فرض هفته‌ی پایان تکرار برای هفته‌ی source: هفته‌ی آخر همان سال شمسی؛ اگر خود source هفته‌ی آخر سال است
        /// (آخرین روز اسفند در آن است)، هفته‌ی آخر سال شمسی بعد.
        /// </summary>
        public static DateOnly DefaultUntilWeekStart(DateOnly source)
        {
            var ws = WeekStartOf(source);
            var end = YearEndWeekStart(ws);
            return end > ws ? end : YearEndWeekStart(JalaliYearEnd(ws).AddDays(1));
        }

        /// <summary>آخرین روز سال شمسی‌ای که date در آن است (۲۹ یا ۳۰ اسفند).</summary>
        public static DateOnly JalaliYearEnd(DateOnly date)
        {
            var year = Persian.GetYear(date.ToDateTime(TimeOnly.MinValue));
            return DateOnly.FromDateTime(Persian.ToDateTime(year + 1, 1, 1, 0, 0, 0, 0)).AddDays(-1);
        }

        /// <summary>افق تعیین غذای ادمین (افزودن و تکرار هفته): پایان سال شمسیِ بعد از سال امروز.</summary>
        public static DateOnly MenuHorizon(DateOnly today) => JalaliYearEnd(JalaliYearEnd(today).AddDays(1));

        /// <summary>تعیین غذا: امروز تا پایان سال شمسی آینده.</summary>
        private void EnsureMenuDateInRange(DateOnly date)
        {
            var today = _today();
            if (date < today)
                throw new BranchOrderException(400, "past_date", PastDateMessage);
            if (date > MenuHorizon(today))
                throw new BranchOrderException(400, "date_too_far", MenuDateTooFarMessage);
        }

        /// <summary>سفارش شعبه: امروز تا ۶۰ روز بعد.</summary>
        private void EnsureDateInRange(DateOnly date)
        {
            var today = _today();
            if (date < today)
                throw new BranchOrderException(400, "past_date", PastDateMessage);
            if (date > today.AddDays(MaxDaysAhead))
                throw new BranchOrderException(400, "date_too_far", DateTooFarMessage);
        }

        private static int RequireSource(int staffMealFacilityId)
        {
            if (staffMealFacilityId <= 0)
                throw new BranchOrderException(400, "staff_meal_not_configured", StaffMealNotConfiguredMessage);
            return staffMealFacilityId;
        }

        /// <summary>
        /// کالاهای فعال انبار غذای پرسنلی (با نام و واحد؛ بدون موجودی). useCache = کش ۵ دقیقه‌ای برای جست‌وجوی پی‌درپی؛
        /// خواندن تازه هم کش را به‌روز می‌کند.
        /// </summary>
        private async Task<List<StaffMealItemDto>> ReadWarehouseItemsAsync(CurrentUserInfo user, int sourceId, bool useCache)
        {
            var key = "staffmeal-items:" + sourceId.ToString(CultureInfo.InvariantCulture);
            if (useCache && _cache != null && _cache.TryGetValue(key, out List<StaffMealItemDto>? cached) && cached != null) return cached;

            var items = (await ReadActiveItemsWithFallbackAsync(user, sourceId))
                .Select(i => new StaffMealItemDto { ItemId = i.ItemId, ItemName = i.ItemName, UnitId = i.UnitId, UnitTitle = i.UnitTitle })
                .ToList();
            _cache?.Set(key, items, TimeSpan.FromMinutes(5));
            return items;
        }

        /// <summary>
        /// اعتبار خواندن: خود کاربر اگر حساب ERP دارد، بعد پروفایل شعبه‌ی همان انبار، بعد بقیه‌ی شعب تعریف‌شده.
        /// پروفایلی که ورودش به ERP رد شد (رمز اشتباه) رد می‌شود و نفر بعدی امتحان می‌شود.
        /// </summary>
        private async Task<List<ErpInventoryItemDto>> ReadActiveItemsWithFallbackAsync(CurrentUserInfo user, int sourceId)
        {
            Exception? lastAuthFailure = null;
            if (!string.IsNullOrWhiteSpace(user.ErpUsername) && !string.IsNullOrEmpty(user.ErpPasswordDecrypted))
            {
                try
                {
                    return await BranchInventoryReader.ReadActiveItemsAsync(_erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted), sourceId);
                }
                catch (Exception ex) when (IsLoginFailure(ex))
                {
                    lastAuthFailure = ex;
                }
            }

            var candidates = new List<int> { sourceId };
            candidates.AddRange(Facility.All.Select(f => f.Id).Where(id => id > 0 && id != sourceId).Distinct());
            foreach (var facilityId in candidates)
            {
                var creds = await _credentialResolver.ResolveAsync(facilityId);
                if (creds == null || string.IsNullOrWhiteSpace(creds.ErpUsername) || string.IsNullOrEmpty(creds.ErpPasswordDecrypted)) continue;
                try
                {
                    return await BranchInventoryReader.ReadActiveItemsAsync(_erpClientFactory.CreateForBranch(creds.ErpUsername, creds.ErpPasswordDecrypted), sourceId);
                }
                catch (Exception ex) when (IsLoginFailure(ex))
                {
                    Log(ex, "ورود ERP پروفایل شعبه‌ی " + facilityId + " برای خواندن کالاهای غذای پرسنلی رد شد؛ پروفایل بعدی امتحان می‌شود.");
                    lastAuthFailure = ex;
                }
            }
            if (lastAuthFailure != null) throw lastAuthFailure;
            throw new BranchOrderException(400, "no_erp_credentials", NoReaderCredentialsMessage);
        }

        private static bool IsLoginFailure(Exception ex)
            => ex is Infrastructure.ErpClient.ErpException e && (e.IsAuthFailure || e.StatusCode == 401 || e.StatusCode == 403);

        private static void EnsureSuperAdmin(CurrentUserInfo user)
        {
            if (user.Role != BranchRoles.SuperAdmin)
                throw new BranchOrderException(403, "forbidden", SuperAdminOnlyMessage);
        }

        /// <summary>فقط کاربر شعبه‌ی همان شعبه؛ ادمین کل هم ۴۰۳.</summary>
        private static void EnsureBranchUserOf(CurrentUserInfo user, int facilityId)
        {
            if (user.Role != BranchRoles.Branch || facilityId <= 0 || user.FacilityId != facilityId)
                throw new BranchOrderException(403, "forbidden", BranchUserOnlyMessage);
        }

        /// <summary>یکسان‌سازی برای جست‌وجو: ی/ک عربی، فاصله‌ی مجازی، حروف کوچک.</summary>
        private static string Normalize(string? s)
            => (s ?? string.Empty).Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("‌", " ").ToLowerInvariant();

        private static string FacilityName(int facilityId)
            => Facility.All.FirstOrDefault(f => f.Id == facilityId)?.Name ?? facilityId.ToString(CultureInfo.InvariantCulture);

        public static string StatusTitle(StaffMealOrderStatus status) => status switch
        {
            StaffMealOrderStatus.Pending => "در حال ثبت",
            StaffMealOrderStatus.Issued => "حواله‌ی موقت صادر شد",
            StaffMealOrderStatus.Unknown => "نامشخص — در ERP بررسی شود",
            _ => status.ToString()
        };

        private static StaffMealDishDto ToDish(StaffMealMenuItem m)
            => new() { Id = m.Id, ItemId = m.ItemId, ItemName = m.ItemName, UnitId = m.UnitId, UnitTitle = m.UnitTitle };

        private static StaffMealOrderDto ToDto(StaffMealOrder o)
        {
            var status = EffectiveStatus(o);
            return new StaffMealOrderDto
            {
                Id = o.Id,
                FacilityId = o.FacilityId,
                FacilityName = FacilityName(o.FacilityId),
                Date = o.Date,
                Seq = o.Seq,
                Status = status.ToString(),
                StatusTitle = StatusTitle(status),
                ErpReferenceNo = o.ErpReferenceNo,
                CreatedAt = o.CreatedAt,
                IssuedAt = o.IssuedAt,
                Lines = o.Lines.OrderBy(l => l.ItemName, StringComparer.Ordinal).ThenBy(l => l.ItemId)
                    .Select(l => new StaffMealOrderLineDto { ItemId = l.ItemId, ItemName = l.ItemName, UnitId = l.UnitId, UnitTitle = l.UnitTitle, Qty = l.Qty })
                    .ToList()
            };
        }

        private void Log(Exception ex, string message)
        {
            if (_logger != null) _logger.LogWarning(ex, "[StaffMeal] {Message}", message);
            else Console.WriteLine("[StaffMeal] " + message + " " + ex.GetType().Name + ": " + ex.Message);
        }

        private static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max);
    }
}
