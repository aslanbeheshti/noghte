using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// خطای قابل نمایش سفارش‌گذاری: وضعیت HTTP + کد ماشینی + پیام فارسی (کنترلر همین را برمی‌گرداند).
    /// </summary>
    public class BranchOrderException : Exception
    {
        public int StatusCode { get; }
        public string Code { get; }
        public string? ErpReferenceNo { get; }
        /// <summary>جزئیات اختیاری برای پاسخ (مثلاً کالاهای ردشده‌ی لات سایز)؛ null = بدون جزئیات</summary>
        public object? Details { get; init; }

        public BranchOrderException(int statusCode, string code, string message, string? erpReferenceNo = null) : base(message)
        {
            StatusCode = statusCode;
            Code = code;
            ErpReferenceNo = erpReferenceNo;
        }
    }

    /// <summary>
    /// سفارش‌گذاری شعبه (سفارش از انبار مرکزی):
    /// - لیست کالای هر شعبه یک‌بار از inventory-items همان شعبه پر و ذخیره می‌شود؛ بعد فقط ادمین کل از کالاهای فعال انبار مرکزی کم/زیاد می‌کند.
    /// - کاربر شعبه مقدارها و تاریخ نیاز را ثبت موقت (Draft) می‌کند و خودش تأیید (Approved)، برگشت به پیش‌نویس و ارسال (Sent) می‌کند
    ///   (تغییر کاربر ۲۰۲۶-۱۰-۲۱)؛ ادمین کل فقط سفارش‌ها را می‌بیند و لیست کالا را ویرایش می‌کند.
    /// - ارسال = یک حواله‌ی انتقال پیش‌نویس (purpose=7) از انبار مرکزی به همان شعبه با تاریخ سفارش، از مسیر مشترک IssuanceWriter،
    ///   با اعتبار ERP خود کاربر شعبه (مثل MRP).
    /// - فقط ردیف‌های مقدار &gt; ۰ ارسال می‌شوند؛ سفارشی که شماره‌ی ERP دارد دوباره ارسال نمی‌شود.
    /// - تایم‌اوت/۵xx حین POST = ErpWriteOutcomeUnknownException و وضعیت Approved می‌ماند؛ رد ERP = ۴۰۰ با پیام ERP.
    /// </summary>
    public class BranchOrderService : IBranchOrderService
    {
        public const string NoBranchErpCredentialsMessage = "برای این شعبه حساب ERP تعریف نشده است";
        public const string RequiredDateMissingMessage = "تاریخ نیاز را وارد کنید.";
        public const string NegativeQtyMessage = "مقدار سفارش نمی‌تواند منفی باشد.";
        public const string NothingToSendMessage = "هیچ ردیفی با مقدار بیشتر از صفر برای ارسال وجود ندارد.";
        public const string NotDraftMessage = "فقط سفارش «ثبت موقت» قابل ویرایش یا تأیید است.";
        public const string NotApprovedForSendMessage = "فقط سفارش تأییدشده به ERP ارسال می‌شود.";
        public const string NotApprovedForReturnMessage = "فقط سفارش تأییدشده و ارسال‌نشده به پیش‌نویس برمی‌گردد.";
        public const string AlreadySentMessage = "این سفارش قبلاً به ERP ارسال شده است.";
        public const string NotInCentralMessage = "این کالا در کالاهای فعال انبار مرکزی نیست: ";
        public const string NotInListMessage = "این کالا در لیست سفارش این شعبه نیست: ";
        public const string InvalidSourceMessage = "نوع سفارش نامعتبر است (فقط سفارش از لیست شعبه یا از انبار مرکزی).";
        public const string CentralReadIncompleteMessage = "کالاهای انبار مرکزی از ERP کامل خوانده نشد؛ کمی بعد دوباره تلاش کنید.";
        public const string OrderNotFoundMessage = "سفارش مورد نظر پیدا نشد.";
        public const string SuperAdminOnlyMessage = "فقط ادمین کل به این بخش دسترسی دارد.";
        public const string BranchUserOnlyMessage = "ثبت، تأیید و ارسال سفارش فقط با کاربر همان شعبه است؛ ادمین کل فقط مشاهده و ویرایش لیست کالا را دارد.";

        /// <summary>
        /// ارسال‌ها پشت سر هم (یک نمونه‌ی اپ): دو کلیک/دو تب هم‌زمان روی «ارسال» نباید دو حواله بسازند.
        /// وضعیت سفارش داخل قفل دوباره خوانده می‌شود.
        /// </summary>
        private static readonly SemaphoreSlim SendLock = new(1, 1);

        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IFacilityErpCredentialResolver _credentialResolver;
        private readonly IMemoryCache? _cache;
        private readonly ILogger<BranchOrderService>? _logger;

        public BranchOrderService(BranchDbContext db, IErpClientFactory erpClientFactory, IFacilityErpCredentialResolver credentialResolver,
            IMemoryCache? cache = null, ILogger<BranchOrderService>? logger = null)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _credentialResolver = credentialResolver;
            _cache = cache;
            _logger = logger;
        }

        // ------------------------------------------------------------------ لیست کالا

        public async Task<BranchOrderItemListDto> GetItemListAsync(CurrentUserInfo user, int facilityId)
        {
            EnsureFacility(user, facilityId);

            var seededNow = await SeedListIfNeededAsync(user, facilityId);

            if (!seededNow)
                await BackfillMetaAsync(user, facilityId);

            return await BuildListDtoAsync(facilityId, seededNow);
        }

        /// <summary>
        /// پر شدن یک‌باره‌ی لیست کالای شعبه از inventory-items همان شعبه (بدون تغییر، فقط از GetItemListAsync جدا شده).
        /// سفارش از انبار مرکزی هم قبل از محاسبه/ثبت/ارسال همین را صدا می‌زند تا افزودن کالای مرکزی، پر شدن اولیه را برای همیشه رد نکند.
        /// توجه: در تداخل هم‌زمان ChangeTracker پاک می‌شود؛ فراخواننده‌ای که موجودیت بارشده دارد باید بعدش دوباره بخواند.
        /// </summary>
        private async Task<bool> SeedListIfNeededAsync(CurrentUserInfo user, int facilityId)
        {
            var seededNow = false;
            // «یک‌بار»: هر ردیفی (حتی حذف‌شده) یعنی لیست قبلاً پر شده
            if (!await _db.BranchOrderItemListEntries.AnyAsync(e => e.FacilityId == facilityId))
            {
                var erp = await ErpClientForFacilityAsync(user, facilityId);
                // خطای خواندن ERP همین‌جا بالا می‌رود (۵۰۲) و چیزی ذخیره نمی‌شود
                // بدون واحد حواله ممکن نیست (همان قاعده‌ی ReadActiveItemsAsync)
                var erpItems = (await BranchInventoryReader.ReadAllAsync(erp, facilityId)).Where(i => i.UnitId > 0).ToList();
                // نوع کالا: بهترین تلاش؛ ناموفق = لیست بدون نوع ذخیره می‌شود و بار بعد یک‌بار پر می‌شود (MetaFetchedAt خالی)
                var typesComplete = await ApplyProductTypesAsync(erp, erpItems);
                var now = DateTime.UtcNow;
                foreach (var i in erpItems)
                {
                    var entry = new BranchOrderItemListEntry
                    {
                        FacilityId = facilityId,
                        ItemId = i.ItemId,
                        ItemName = Trim(i.ItemName, 300),
                        UnitId = i.UnitId,
                        UnitTitle = Trim(i.UnitTitle, 100),
                        AddedAt = now,
                        AddedByUserId = user.UserId,
                        IsActive = true
                    };
                    ApplyMeta(entry, i, typesComplete ? now : null);
                    _db.BranchOrderItemListEntries.Add(entry);
                }
                if (erpItems.Count > 0)
                {
                    try
                    {
                        await _db.SaveChangesAsync();
                        seededNow = true;
                    }
                    catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
                    {
                        // دو درخواست هم‌زمان اولین باز شدن: دیگری زودتر ذخیره کرد (یکتای FacilityId+ItemId) → همان را بخوان
                        _db.ChangeTracker.Clear();
                    }
                }
            }
            return seededNow;
        }

        /// <summary>ردیف‌های لیست Added/Modified را از ChangeTracker جدا می‌کند (بقیه‌ی تغییرات، مثل وضعیت سفارش، می‌مانند).</summary>
        private void DetachPendingListEntries()
        {
            foreach (var e in _db.ChangeTracker.Entries<BranchOrderItemListEntry>()
                         .Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
                e.State = EntityState.Detached;
        }

        /// <summary>
        /// یک‌بار پر کردن گروه/نوع کالا برای ردیف‌های فعالی که MetaFetchedAt ندارند (ردیف‌های قبل از این افزوده، یا پر شدن اولیه‌ای
        /// که نوع کالا را نگرفت): یک بار inventory-items شعبه (و فقط برای کالاهایی که آن‌جا نبودند inventory-items انبار مرکزی)،
        /// به‌علاوه‌ی جست‌وجوی نوع (کش‌شده). هر خطایی فقط در لاگ می‌رود و لیست مثل قبل برمی‌گردد.
        /// </summary>
        private async Task BackfillMetaAsync(CurrentUserInfo user, int facilityId)
        {
            var pending = await _db.BranchOrderItemListEntries
                .Where(e => e.FacilityId == facilityId && e.IsActive && e.MetaFetchedAt == null)
                .ToListAsync();
            if (pending.Count == 0) return;

            try
            {
                var erp = await ErpClientForFacilityAsync(user, facilityId);
                var found = new Dictionary<int, ErpInventoryItemDto>();
                foreach (var i in await BranchInventoryReader.ReadAllAsync(erp, facilityId)) found.TryAdd(i.ItemId, i);

                var central = FacilityIds.CentralWarehouse;
                if (central > 0 && central != facilityId && pending.Any(e => !found.ContainsKey(e.ItemId)))
                {
                    // کالاهایی که ادمین کل از انبار مرکزی اضافه کرده و در انبار شعبه نیستند
                    foreach (var i in await BranchInventoryReader.ReadAllAsync(erp, central)) found.TryAdd(i.ItemId, i);
                }

                var metas = pending.Select(e => found.TryGetValue(e.ItemId, out var f) ? f : new ErpInventoryItemDto { ItemId = e.ItemId }).ToList();
                var typesComplete = await ApplyProductTypesAsync(erp, metas);
                var now = DateTime.UtcNow;
                for (var k = 0; k < pending.Count; k++)
                    ApplyMeta(pending[k], metas[k], typesComplete ? now : null, keepExisting: true);
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // خطای ERP/اعتبار/دیتابیس نباید لیست سفارش را از کار بیندازد
                _db.ChangeTracker.Clear();
                Log(ex, "پر کردن گروه/نوع کالای لیست سفارش شعبه " + facilityId + " ناموفق بود؛ لیست بدون آن نمایش داده شد.");
            }
        }

        /// <summary>
        /// نوع کالا برای اقلامی که ردیف ERP خودشان productType نداشت، از BranchItemTypeLookup (کش‌شده)؛ بعد عنوان پیش‌فرض.
        /// true = نوع همه‌ی اقلام قطعی شد (یا لازم نبود)؛ false = جست‌وجو ناموفق/ناقص بود (در لاگ ثبت می‌شود).
        /// </summary>
        private async Task<bool> ApplyProductTypesAsync(IErpClient erp, List<ErpInventoryItemDto> items)
        {
            var complete = true;
            if (items.Any(i => i.ProductType == null))
            {
                try
                {
                    var lookup = await BranchItemTypeLookup.ReadAsync(erp, _cache);
                    complete = lookup.Complete;
                    foreach (var i in items.Where(i => i.ProductType == null))
                    {
                        if (lookup.Types.TryGetValue(i.ItemId, out var code)) i.ProductType = code;
                        if (i.ProductTypeTitle == null && lookup.Titles.TryGetValue(i.ItemId, out var title)) i.ProductTypeTitle = title;
                    }
                }
                catch (Exception ex)
                {
                    complete = false;
                    Log(ex, "خواندن نوع کالا (ProductType) از ERP ناموفق بود؛ اقلام بدون نوع ذخیره/نمایش می‌شوند.");
                }
            }

            foreach (var i in items)
            {
                if (i.ProductType is int c && string.IsNullOrWhiteSpace(i.ProductTypeTitle))
                    i.ProductTypeTitle = BranchItemTypeLookup.DefaultTitle(c);
            }
            return complete;
        }

        private static void ApplyMeta(BranchOrderItemListEntry entry, ErpInventoryItemDto meta, DateTime? fetchedAt, bool keepExisting = false)
        {
            if (!keepExisting || meta.CategoryId != null || meta.CategoryTitle != null)
            {
                entry.CategoryId = meta.CategoryId;
                entry.CategoryTitle = meta.CategoryTitle == null ? null : Trim(meta.CategoryTitle, 200);
            }
            if (!keepExisting || meta.ProductType != null)
            {
                entry.ProductType = meta.ProductType;
                entry.ProductTypeTitle = meta.ProductTypeTitle == null ? null : Trim(meta.ProductTypeTitle, 100);
            }
            entry.MetaFetchedAt = fetchedAt;
        }

        private void Log(Exception ex, string message)
        {
            if (_logger != null) _logger.LogWarning(ex, "[BranchOrder] {Message}", message);
            else Console.WriteLine("[BranchOrder] " + message + " " + ex.GetType().Name + ": " + ex.Message);
        }

        public async Task<CentralItemsDto> GetCentralItemsAsync(CurrentUserInfo user, int facilityId)
        {
            EnsureSuperAdmin(user);
            EnsureFacility(user, facilityId);
            EnsureCentralConfigured();
            var (items, _) = await ReadCentralItemsAsync(user, facilityId);
            var dto = new CentralItemsDto
            {
                CentralFacilityId = FacilityIds.CentralWarehouse,
                Items = items.Select(i => new BranchOrderItemDto
                    {
                        ItemId = i.ItemId, ItemName = i.ItemName, UnitId = i.UnitId, UnitTitle = i.UnitTitle,
                        CategoryId = i.CategoryId, CategoryTitle = i.CategoryTitle, ProductType = i.ProductType, ProductTypeTitle = i.ProductTypeTitle
                    })
                    .OrderBy(i => i.ItemName, StringComparer.Ordinal).ThenBy(i => i.ItemId).ToList()
            };
            dto.LotSizes = await LotSizesForAsync(dto.Items);
            return dto;
        }

        /// <summary>
        /// «سفارش از انبار مرکزی» (افزوده‌ی ۲۰۲۶-۱۱-۰۴): کالاهای فعال انبار مرکزی که در لیست فعال همین شعبه نیستند،
        /// با گروه/نوع کالا و بدون موجودی. دسترسی مثل GET items (کاربر همان شعبه یا ادمین کل برای شعبه‌ی انتخابی). فقط GET از ERP.
        /// </summary>
        public async Task<CentralItemsDto> GetCentralOrderItemsAsync(CurrentUserInfo user, int facilityId)
        {
            EnsureFacility(user, facilityId);
            EnsureCentralConfigured();
            // لیست شعبه‌ای که هنوز پر نشده اول از انبار خود شعبه پر می‌شود (وگرنه همه‌ی کالاهای مرکزی «تازه» به نظر می‌رسند)
            await SeedListIfNeededAsync(user, facilityId);
            var (items, complete) = await ReadCentralItemsAsync(user, facilityId);
            var inList = (await _db.BranchOrderItemListEntries.AsNoTracking()
                    .Where(e => e.FacilityId == facilityId && e.IsActive)
                    .Select(e => e.ItemId)
                    .ToListAsync())
                .ToHashSet();
            var dto = new CentralItemsDto
            {
                CentralFacilityId = FacilityIds.CentralWarehouse,
                Partial = !complete,
                Items = items.Where(i => !inList.Contains(i.ItemId))
                    .Select(i => new BranchOrderItemDto
                    {
                        ItemId = i.ItemId, ItemName = i.ItemName, UnitId = i.UnitId, UnitTitle = i.UnitTitle,
                        CategoryId = i.CategoryId, CategoryTitle = i.CategoryTitle, ProductType = i.ProductType, ProductTypeTitle = i.ProductTypeTitle
                    })
                    .OrderBy(i => i.ItemName, StringComparer.Ordinal).ThenBy(i => i.ItemId).ToList()
            };
            dto.LotSizes = await LotSizesForAsync(dto.Items);
            return dto;
        }

        public async Task<BranchOrderItemListDto> AdjustItemListAsync(CurrentUserInfo user, AdjustBranchOrderItemsRequest request)
        {
            EnsureSuperAdmin(user);
            EnsureFacility(user, request.FacilityId);
            var facilityId = request.FacilityId;
            var add = (request.AddItemIds ?? new List<int>()).Distinct().ToList();
            var remove = (request.RemoveItemIds ?? new List<int>()).Distinct().Except(add).ToList();

            var entries = await _db.BranchOrderItemListEntries.Where(e => e.FacilityId == facilityId).ToListAsync();
            var byItem = entries.ToDictionary(e => e.ItemId);

            if (add.Count > 0)
            {
                EnsureCentralConfigured();
                var (centralItems, metaComplete) = await ReadCentralItemsAsync(user, facilityId);
                var central = centralItems.ToDictionary(i => i.ItemId);
                var missing = add.Where(id => !central.ContainsKey(id)).ToList();
                if (missing.Count > 0)
                    throw new BranchOrderException(400, "not_in_central", NotInCentralMessage + string.Join("، ", missing));

                var now = DateTime.UtcNow;
                // گروه/نوع کالا از همان خواندن انبار مرکزی؛ اگر ناقص بود MetaFetchedAt خالی می‌ماند تا GetItemListAsync پرش کند
                DateTime? fetchedAt = metaComplete ? now : null;
                foreach (var id in add)
                {
                    var c = central[id];
                    if (byItem.TryGetValue(id, out var existing))
                    {
                        existing.IsActive = true;
                        existing.ItemName = Trim(c.ItemName, 300);
                        existing.UnitId = c.UnitId;
                        existing.UnitTitle = Trim(c.UnitTitle, 100);
                        existing.AddedAt = now;
                        existing.AddedByUserId = user.UserId;
                        ApplyMeta(existing, c, existing.MetaFetchedAt ?? fetchedAt, keepExisting: true);
                    }
                    else
                    {
                        var entry = new BranchOrderItemListEntry
                        {
                            FacilityId = facilityId, ItemId = id, ItemName = Trim(c.ItemName, 300), UnitId = c.UnitId,
                            UnitTitle = Trim(c.UnitTitle, 100), AddedAt = now, AddedByUserId = user.UserId, IsActive = true
                        };
                        ApplyMeta(entry, c, fetchedAt);
                        _db.BranchOrderItemListEntries.Add(entry);
                        byItem[id] = entry;
                    }
                }
            }

            foreach (var id in remove)
            {
                if (byItem.TryGetValue(id, out var existing))
                {
                    existing.IsActive = false;
                    // حذف از لیست ستاره را هم برمی‌دارد تا افزودن دوباره با جایگاه کهنه برنگردد
                    existing.IsPinned = false;
                    existing.PinOrder = null;
                }
            }

            await _db.SaveChangesAsync();
            return await BuildListDtoAsync(facilityId, false);
        }

        // ------------------------------------------------------------------ ستاره‌دار / اولویت نمایش

        /// <summary>
        /// فهرست کامل و مرتب ستاره‌دارهای یک شعبه را ذخیره می‌کند: همین کالاها IsPinned با PinOrder = جایگاهشان (۰، ۱، ...)،
        /// بقیه‌ی ردیف‌های شعبه (حتی حذف‌شده) ستاره‌نخورده. per facility؛ فقط کاربر همان شعبه. تکراری‌ها = اولین جایگاه.
        /// کالایی که در لیست فعال شعبه نیست = ۴۰۰ و چیزی عوض نمی‌شود. بدون تماس ERP.
        /// </summary>
        public async Task<BranchOrderItemListDto> SavePinsAsync(CurrentUserInfo user, SaveBranchOrderItemPinsRequest request)
        {
            EnsureFacility(user, request.FacilityId);
            EnsureBranchUserOf(user, request.FacilityId);
            var facilityId = request.FacilityId;
            var ordered = (request.PinnedItemIds ?? new List<int>()).Distinct().ToList();

            var entries = await _db.BranchOrderItemListEntries.Where(e => e.FacilityId == facilityId).ToListAsync();
            var active = entries.Where(e => e.IsActive).ToDictionary(e => e.ItemId);
            var unknown = ordered.Where(id => !active.ContainsKey(id)).ToList();
            if (unknown.Count > 0)
                throw new BranchOrderException(400, "not_in_list", NotInListMessage + string.Join("، ", unknown));

            var position = new Dictionary<int, int>();
            for (var k = 0; k < ordered.Count; k++) position[ordered[k]] = k;
            foreach (var e in entries)
            {
                if (position.TryGetValue(e.ItemId, out var p)) { e.IsPinned = true; e.PinOrder = p; }
                else { e.IsPinned = false; e.PinOrder = null; }
            }

            await _db.SaveChangesAsync();
            return await BuildListDtoAsync(facilityId, false);
        }

        // ------------------------------------------------------------------ سفارش‌ها

        public async Task<List<BranchOrderDto>> ListOrdersAsync(CurrentUserInfo user, int facilityId)
        {
            EnsureFacility(user, facilityId);
            var orders = await _db.BranchOrders.AsNoTracking()
                .Include(o => o.Lines)
                .Where(o => o.FacilityId == facilityId)
                .ToListAsync();
            var lots = await LotSizesForAsync(orders.SelectMany(o => o.Lines).Select(l => l.ItemId));
            return orders.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Select(o =>
            {
                var dto = ToDto(o);
                dto.LotSizes = o.Lines.Where(l => lots.ContainsKey(l.ItemId)).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => lots[g.Key]);
                return dto;
            }).ToList();
        }

        public async Task<BranchOrderDto> GetOrderAsync(CurrentUserInfo user, int orderId)
            => await ToDtoWithLotsAsync(await LoadOrderAsync(user, orderId));

        public async Task<BranchOrderActionResultDto> SaveDraftAsync(CurrentUserInfo user, SaveBranchOrderRequest request)
        {
            EnsureFacility(user, request.FacilityId);
            EnsureBranchUserOf(user, request.FacilityId);
            if (request.RequiredDate == null)
                throw new BranchOrderException(400, "required_date_missing", RequiredDateMissingMessage);
            var lines = request.Lines ?? new List<SaveBranchOrderLineRequest>();
            if (lines.Any(l => l.Qty < 0 || l.RequestedQty < 0))
                throw new BranchOrderException(400, "negative_qty", NegativeQtyMessage);
            if (lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1))
                throw new BranchOrderException(400, "duplicate_item", "هر کالا فقط یک بار در سفارش می‌آید.");
            // نوع سفارش: خالی/list/central؛ هر مقدار دیگر خطاست (بی‌صدا سفارش عادی نمی‌شود)
            var requestSource = string.IsNullOrWhiteSpace(request.Source) ? null : request.Source.Trim();
            if (requestSource != null && !BranchOrderSources.IsCentral(requestSource)
                && !string.Equals(requestSource, BranchOrderSources.List, StringComparison.OrdinalIgnoreCase))
                throw new BranchOrderException(400, "invalid_source", InvalidSourceMessage);

            BranchOrder order;
            if (request.OrderId is int id)
            {
                order = await LoadOrderAsync(user, id);
                if (order.FacilityId != request.FacilityId)
                    throw new BranchOrderException(404, "not_found", OrderNotFoundMessage);
                if (order.Status != BranchOrderStatus.Draft)
                    throw new BranchOrderException(400, "not_draft", NotDraftMessage);
            }
            else
            {
                order = new BranchOrder
                {
                    FacilityId = request.FacilityId, Status = BranchOrderStatus.Draft, CreatedByUserId = user.UserId, CreatedAt = DateTime.UtcNow,
                    // نوع سفارش فقط هنگام ساختن تعیین می‌شود؛ ویرایش بعدی همان نوع را نگه می‌دارد (عادی و مرکزی قاطی نمی‌شوند)
                    Source = BranchOrderSources.IsCentral(requestSource) ? BranchOrderSources.Central : BranchOrderSources.List
                };
            }

            if (BranchOrderSources.IsCentral(order.Source))
            {
                EnsureCentralConfigured();
                // سفارش مرکزی برای خود انبار مرکزی هیچ‌وقت ارسال‌شدنی نیست
                if (request.FacilityId == FacilityIds.CentralWarehouse)
                    throw new BranchOrderException(400, "same_source_destination", IssuanceGuards.SameSourceAndDestinationMessage);
                // لیست شعبه‌ی پرنشده اول پر می‌شود؛ تداخل هم‌زمان ChangeTracker را پاک می‌کند → سفارش بارشده دوباره خوانده می‌شود
                await SeedListIfNeededAsync(user, request.FacilityId);
                if (request.OrderId is int again) order = await LoadOrderAsync(user, again);
            }
            if (request.OrderId == null) _db.BranchOrders.Add(order);

            // ردیف‌های مقدار ۰ ذخیره نمی‌شوند؛ نام و واحد از لیست فعلی شعبه کپی می‌شوند (snapshot)
            // گرد کردن قبل از فیلتر: مقدار کمتر از ۰٫۰۰۰۵ صفر حساب می‌شود و ذخیره نمی‌شود
            // «مقدار سفارش شعبه» (۲۰۲۶-۱۱-۱۰): RequestedQty نیامده (کلاینت قدیمی) = همان Qty
            // سقف decimal(18,3) پیش از هر محاسبه (وگرنه ×۱۰۰۰ سرریز و ۵۰۰)
            var tooLarge = lines.Where(l => l.Qty > ItemLotSizeRules.MaxLotSize || l.RequestedQty > ItemLotSizeRules.MaxLotSize)
                .Select(l => l.ItemId).ToList();
            if (tooLarge.Count > 0)
                throw new BranchOrderException(400, QtyTooLargeCode, QtyTooLargeMessage + string.Join("، ", tooLarge));
            // گرد ۳ رقمی مثل ItemLotSizeRules و صفحه (AwayFromZero، نه گرد بانکی)
            var normalized = lines.Select(l => new SaveBranchOrderLineRequest
            {
                ItemId = l.ItemId,
                Qty = Math.Round(l.Qty, 3, MidpointRounding.AwayFromZero),
                RequestedQty = l.RequestedQty is decimal r ? Math.Round(r, 3, MidpointRounding.AwayFromZero) : null
            }).ToList();
            var positive = normalized.Where(l => l.Qty > 0).ToList();
            var existingLines = order.Lines.ToDictionary(l => l.ItemId);
            // نام/واحد ردیف‌های تازه: سفارش عادی از لیست فعال شعبه، سفارش مرکزی از کالاهای فعال انبار مرکزی (همین لحظه)
            var source = new Dictionary<int, (string Name, int UnitId, string UnitTitle)>();
            if (BranchOrderSources.IsCentral(order.Source))
            {
                var fresh = positive.Where(l => !existingLines.ContainsKey(l.ItemId)).ToList();
                var readComplete = true;
                if (fresh.Count > 0)
                {
                    var (centralItems, complete) = await ReadCentralItemsAsync(user, request.FacilityId);
                    readComplete = complete;
                    foreach (var c in centralItems) source.TryAdd(c.ItemId, (c.ItemName, c.UnitId, c.UnitTitle));
                }
                var notCentral = fresh.Where(l => !source.ContainsKey(l.ItemId)).Select(l => l.ItemId).ToList();
                if (notCentral.Count > 0 && !readComplete)
                    // خواندن ERP کامل نبود: «نیست» قطعی نیست → همان خطای در دسترس نبودن ERP، نه not_in_central
                    throw new BranchOrderException(502, "erp_unavailable", CentralReadIncompleteMessage);
                if (notCentral.Count > 0)
                    throw new BranchOrderException(400, "not_in_central", NotInCentralMessage + string.Join("، ", notCentral));
            }
            else
            {
                var list = await _db.BranchOrderItemListEntries.AsNoTracking()
                    .Where(e => e.FacilityId == request.FacilityId && e.IsActive)
                    .ToDictionaryAsync(e => e.ItemId);
                // ردیفی که از قبل در همین پیش‌نویس بوده می‌ماند حتی اگر کالا بعداً از لیست حذف شده باشد
                var unknown = positive.Where(l => !list.ContainsKey(l.ItemId) && !existingLines.ContainsKey(l.ItemId)).Select(l => l.ItemId).ToList();
                if (unknown.Count > 0)
                    throw new BranchOrderException(400, "not_in_list", NotInListMessage + string.Join("، ", unknown));
                foreach (var e in list.Values) source[e.ItemId] = (e.ItemName, e.UnitId, e.UnitTitle);
            }

            string LineName(int itemId)
                => existingLines.TryGetValue(itemId, out var p) ? p.ItemName : source.TryGetValue(itemId, out var e) ? e.Name : string.Empty;

            // «مقدار سفارش شعبه» (۲۰۲۶-۱۱-۱۰): Qty باید دقیقاً RoundUp(RequestedQty, لات) باشد (بدون لات = خود RequestedQty)؛
            // همه‌ی ردیف‌هایی که RequestedQty دارند سنجیده می‌شوند (حتی Qty صفر با درخواست مثبت)، تا کلاینت نتواند مقدار ناهمخوان بفرستد؛
            // ردیف تمام‌صفر سنجیده نمی‌شود. لات‌ها یک بار خوانده می‌شوند و برای هر دو بررسی به کار می‌روند.
            var lots = await ItemLotSizeRules.LoadAsync(_db, normalized.Select(l => l.ItemId));
            EnsureRequestedMatches(normalized.Where(l => l.RequestedQty != null && !(l.Qty == 0 && l.RequestedQty == 0))
                .Select(l => (l.ItemId, LineName(l.ItemId), l.RequestedQty!.Value, l.Qty)), lots);

            // لات سایز (۲۰۲۶-۱۱-۰۹): همه‌ی ردیف‌های این ذخیره (تازه و قبلی) مضرب لات کالا؛ وگرنه ۴۰۰ و هیچ چیز ذخیره نمی‌شود
            EnsureLotMultiples(positive.Select(l => (l.ItemId, LineName(l.ItemId), l.Qty)), lots);

            order.Lines.RemoveAll(l => true);
            foreach (var l in positive)
            {
                string name, unitTitle; int unitId;
                if (existingLines.TryGetValue(l.ItemId, out var prev)) { name = prev.ItemName; unitId = prev.UnitId; unitTitle = prev.UnitTitle; }
                else { var e = source[l.ItemId]; name = Trim(e.Name, 300); unitId = e.UnitId; unitTitle = Trim(e.UnitTitle, 100); }
                order.Lines.Add(new BranchOrderLine
                {
                    ItemId = l.ItemId, ItemName = name, UnitId = unitId, UnitTitle = unitTitle, Qty = l.Qty,
                    // کلاینت قدیمی (بدون requestedQty) با همان Qty قبلی: «مقدار سفارش شعبه»ی ذخیره‌شده نگه داشته می‌شود
                    RequestedQty = l.RequestedQty
                        ?? (prev != null && prev.Qty == l.Qty && prev.RequestedQty != null ? prev.RequestedQty : l.Qty)
                });
            }
            order.RequiredDate = request.RequiredDate.Value;
            if (request.OrderId != null)
            {
                order.UpdatedByUserId = user.UserId;
                order.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync();
            return new BranchOrderActionResultDto { Message = "سفارش ثبت موقت شد.", Order = await ToDtoWithLotsAsync(order) };
        }

        public async Task<BranchOrderActionResultDto> ApproveAsync(CurrentUserInfo user, int orderId)
        {
            EnsureNotSuperAdmin(user);
            var order = await LoadOrderAsync(user, orderId);
            EnsureBranchUserOf(user, order.FacilityId);
            if (order.Status != BranchOrderStatus.Draft)
                throw new BranchOrderException(400, "not_draft", NotDraftMessage, order.ErpReferenceNo);
            // پیش‌نویس قدیمی (ذخیره‌شده قبل از تعیین لات) با تأیید از قاعده رد نمی‌شود؛ «مقدار سفارش» هم باید با لات فعلی بخواند
            await EnsureStoredLinesValidAsync(order.Lines);
            order.Status = BranchOrderStatus.Approved;
            order.ApprovedByUserId = user.UserId;
            order.ApprovedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return new BranchOrderActionResultDto { Message = "سفارش تأیید شد.", Order = await ToDtoWithLotsAsync(order) };
        }

        public async Task<BranchOrderActionResultDto> ReturnToDraftAsync(CurrentUserInfo user, int orderId)
        {
            EnsureNotSuperAdmin(user);
            var order = await LoadOrderAsync(user, orderId);
            EnsureBranchUserOf(user, order.FacilityId);
            if (order.Status != BranchOrderStatus.Approved || !string.IsNullOrEmpty(order.ErpReferenceNo))
                throw new BranchOrderException(400, "not_approved", NotApprovedForReturnMessage, order.ErpReferenceNo);
            order.Status = BranchOrderStatus.Draft;
            order.ApprovedByUserId = null;
            order.ApprovedAt = null;
            await _db.SaveChangesAsync();
            return new BranchOrderActionResultDto { Message = "سفارش به پیش‌نویس برگشت.", Order = await ToDtoWithLotsAsync(order) };
        }

        public async Task<BranchOrderActionResultDto> SendAsync(CurrentUserInfo user, int orderId, bool dryGoods = false)
        {
            EnsureNotSuperAdmin(user);
            await SendLock.WaitAsync();
            try
            {
                var order = await LoadOrderAsync(user, orderId);
                EnsureBranchUserOf(user, order.FacilityId);

                if (order.Status == BranchOrderStatus.Sent || !string.IsNullOrEmpty(order.ErpReferenceNo))
                    throw new BranchOrderException(400, "already_sent", AlreadySentMessage + " شماره سند: " + order.ErpReferenceNo, order.ErpReferenceNo);
                if (order.Status != BranchOrderStatus.Approved)
                    throw new BranchOrderException(400, "not_approved", NotApprovedForSendMessage);

                var lines = order.Lines.Where(l => l.Qty > 0).ToList();
                if (lines.Count == 0)
                    throw new BranchOrderException(400, "nothing_to_send", NothingToSendMessage);
                // لات سایز: سفارش تأییدشده‌ی قدیمی هم قبل از هر تماس ERP دوباره بررسی می‌شود
                await EnsureStoredLinesValidAsync(lines);

                // همان گاردهای MRP، قبل از ساختن کلاینت ERP و هر تماس ERP
                if (FacilityIds.CentralWarehouse <= 0)
                    throw new BranchOrderException(400, "central_not_configured", IssuanceGuards.CentralWarehouseNotConfiguredMessage);
                if (order.FacilityId == FacilityIds.CentralWarehouse)
                    throw new BranchOrderException(400, "same_source_destination", IssuanceGuards.SameSourceAndDestinationMessage);

                // اعتبار ERP خود کاربر شعبه (مثل MRP)
                if (string.IsNullOrWhiteSpace(user.ErpUsername) || string.IsNullOrEmpty(user.ErpPasswordDecrypted))
                    throw new BranchOrderException(400, "no_erp_credentials", MrpPreconditions.NoErpCredentialsMessage);

                var erp = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

                // سفارش از انبار مرکزی: همه‌ی خواندن‌ها (پر شدن اولیه‌ی لیست، ردیف‌های لیست، گروه/نوع) قبل از POST؛
                // بعد از گرفتن شماره‌ی سند فقط تغییر در حافظه و یک ذخیره (هر خطا = sent_not_saved با شماره)
                var isCentral = BranchOrderSources.IsCentral(order.Source);
                Dictionary<int, BranchOrderItemListEntry>? listEntries = null;
                Dictionary<int, ErpInventoryItemDto>? centralMeta = null;
                var centralMetaComplete = false;
                if (isCentral)
                {
                    // تداخل هم‌زمان در پر شدن اولیه ChangeTracker را پاک می‌کند → سفارش و ردیف‌هایش دوباره خوانده می‌شوند
                    if (await SeedListIfNeededAsync(user, order.FacilityId) || _db.Entry(order).State == EntityState.Detached)
                    {
                        order = await LoadOrderAsync(user, orderId);
                        lines = order.Lines.Where(l => l.Qty > 0).ToList();
                    }
                    listEntries = await LoadListEntriesAsync(order.FacilityId, lines);
                    // گروه/نوع فقط وقتی لازم است که ردیف تازه یا فعال‌شدنی هست؛ «بهترین تلاش» (ناموفق = بدون گروه/نوع، GET items بعداً پرش می‌کند)
                    if (lines.Any(l => !listEntries.TryGetValue(l.ItemId, out var e) || !e.IsActive))
                    {
                        try
                        {
                            var (centralItems, complete) = await ReadCentralItemsAsync(user, order.FacilityId);
                            centralMeta = new Dictionary<int, ErpInventoryItemDto>();
                            foreach (var c in centralItems) centralMeta.TryAdd(c.ItemId, c);
                            centralMetaComplete = complete;
                        }
                        catch (Exception ex)
                        {
                            Log(ex, "خواندن گروه/نوع کالاهای سفارش مرکزی " + order.Id + " ناموفق بود؛ بدون آن به لیست اضافه می‌شوند.");
                        }
                    }
                }

                string? referenceNo;
                try
                {
                    referenceNo = await IssuanceWriter.CreateDraftIssuanceAsync(
                        erp, order.FacilityId, IssuanceWriter.DateString(order.RequiredDate),
                        lines.Select(l => (l.ItemId, l.UnitId, l.Qty)),
                        IssuanceWriter.DescriptionFor(dryGoods));
                }
                catch (ErpRequestFailedException ex)
                {
                    // رد صریح ERP = چیزی ثبت نشده؛ وضعیت Approved می‌ماند
                    throw new BranchOrderException(400, "erp_refused", "خطا در ثبت حواله در ERP: " + ex.Message);
                }
                catch (Exception ex) when (IssuanceGuards.IsWriteOutcomeUnknown(ex))
                {
                    // شاید حواله ثبت شده باشد: وضعیت عمداً Sent نمی‌شود؛ پیام «در ERP بررسی کنید»
                    throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(), ex);
                }

                order.Status = BranchOrderStatus.Sent;
                order.ErpReferenceNo = Trim(referenceNo ?? string.Empty, 500);
                order.SentByUserId = user.UserId;
                order.SentAt = DateTime.UtcNow;
                var addedToList = 0;
                try
                {
                    // سفارش مرکزی: کالاهایش در همان ذخیره به لیست اصلی شعبه اضافه/فعال می‌شوند (بدون خواندن تازه)
                    if (isCentral) addedToList = ApplyCentralLinesToList(order.FacilityId, lines, user.UserId, listEntries!, centralMeta, centralMetaComplete);
                    try
                    {
                        await _db.SaveChangesAsync();
                    }
                    catch (DbUpdateException ex) when (isCentral && SafetyStockBulkSaver.IsUniqueViolation(ex))
                    {
                        // هم‌زمان ردیف لیست همین کالا ساخته شد (مثلاً ادمین کل یا ارسال دیگر): فقط ردیف‌های لیست جدا می‌شوند،
                        // تغییرات Sent سفارش می‌ماند؛ ردیف‌ها دوباره خوانده و یک بار دیگر ذخیره می‌شود
                        DetachPendingListEntries();
                        var fresh = await LoadListEntriesAsync(order.FacilityId, lines);
                        addedToList = ApplyCentralLinesToList(order.FacilityId, lines, user.UserId, fresh, centralMeta, centralMetaComplete);
                        await _db.SaveChangesAsync();
                    }
                }
                catch (Exception)
                {
                    // حواله در ERP ثبت شده: شماره باید به کاربر برسد تا دوباره ارسال نکند (حواله‌ی تکراری)
                    throw new BranchOrderException(500, "sent_not_saved",
                        "حواله در ERP ثبت شد (شماره سند: " + order.ErpReferenceNo + ") ولی ذخیره در برنامه ناموفق بود؛ دوباره ارسال نکنید و موضوع را بررسی کنید.",
                        order.ErpReferenceNo);
                }

                return new BranchOrderActionResultDto { Message = "حواله در ERP ثبت شد. شماره سند: " + order.ErpReferenceNo, Order = await ToDtoWithLotsAsync(order), AddedToListCount = addedToList };
            }
            finally
            {
                SendLock.Release();
            }
        }

        /// <summary>ردیف‌های لیست شعبه (فعال یا حذف‌شده، tracked) برای کالاهای این سفارش؛ قبل از POST خوانده می‌شود.</summary>
        private async Task<Dictionary<int, BranchOrderItemListEntry>> LoadListEntriesAsync(int facilityId, List<BranchOrderLine> lines)
        {
            var ids = lines.Select(l => l.ItemId).Distinct().ToList();
            return await _db.BranchOrderItemListEntries
                .Where(e => e.FacilityId == facilityId && ids.Contains(e.ItemId))
                .ToDictionaryAsync(e => e.ItemId);
        }

        /// <summary>
        /// بعد از ارسال موفق سفارش مرکزی، فقط در حافظه (بدون خواندن و بدون SaveChanges؛ ذخیره با علامت Sent یکجا انجام می‌شود):
        /// هر کالای سفارش به لیست اصلی شعبه. ردیف فعال = بدون تغییر؛ ردیف حذف‌شده = دوباره فعال، بدون ستاره (بدون ردیف تکراری)؛
        /// نبود = ردیف تازه با نام/واحد ردیف سفارش و گروه/نوع از انبار مرکزی (اگر خوانده شد؛ وگرنه MetaFetchedAt خالی تا GET items پرش کند).
        /// خروجی = تعداد کالاهای اضافه/فعال‌شده.
        /// </summary>
        private int ApplyCentralLinesToList(int facilityId, List<BranchOrderLine> lines, int userId,
            Dictionary<int, BranchOrderItemListEntry> byItem, Dictionary<int, ErpInventoryItemDto>? meta, bool metaComplete)
        {
            var count = 0;
            var now = DateTime.UtcNow;
            DateTime? fetchedAt = meta != null && metaComplete ? now : null;
            foreach (var l in lines.GroupBy(l => l.ItemId).Select(g => g.First()))
            {
                ErpInventoryItemDto? m = null;
                meta?.TryGetValue(l.ItemId, out m);
                if (byItem.TryGetValue(l.ItemId, out var existing))
                {
                    if (existing.IsActive) continue;
                    count++;
                    existing.IsActive = true;
                    // ستاره‌ی قدیمی برنمی‌گردد (مثل حذف از لیست)
                    existing.IsPinned = false;
                    existing.PinOrder = null;
                    existing.ItemName = l.ItemName;
                    existing.UnitId = l.UnitId;
                    existing.UnitTitle = l.UnitTitle;
                    existing.AddedAt = now;
                    existing.AddedByUserId = userId;
                    if (m != null) ApplyMeta(existing, m, existing.MetaFetchedAt ?? fetchedAt, keepExisting: true);
                    continue;
                }

                var entry = new BranchOrderItemListEntry
                {
                    FacilityId = facilityId, ItemId = l.ItemId, ItemName = l.ItemName, UnitId = l.UnitId,
                    UnitTitle = l.UnitTitle, AddedAt = now, AddedByUserId = userId, IsActive = true
                };
                if (m != null) ApplyMeta(entry, m, fetchedAt);
                _db.BranchOrderItemListEntries.Add(entry);
                byItem[l.ItemId] = entry;
                count++;
            }
            return count;
        }

        // ------------------------------------------------------------------ کمکی‌ها

        private static void EnsureFacility(CurrentUserInfo user, int facilityId)
        {
            if (facilityId <= 0)
                throw new BranchOrderException(400, "no_facility", "شعبه را انتخاب کنید.");
            if (!user.CanAccessFacility(facilityId))
                throw new BranchOrderException(403, "forbidden", Infrastructure.Auth.FacilityScopeAttribute.DeniedMessage);
        }

        private static void EnsureSuperAdmin(CurrentUserInfo user)
        {
            if (user.Role != BranchRoles.SuperAdmin)
                throw new BranchOrderException(403, "forbidden", SuperAdminOnlyMessage);
        }

        /// <summary>ادمین کل سفارش را ثبت، تأیید، برگشت یا ارسال نمی‌کند (فقط مشاهده و ویرایش لیست).</summary>
        private static void EnsureNotSuperAdmin(CurrentUserInfo user)
        {
            if (user.Role == BranchRoles.SuperAdmin)
                throw new BranchOrderException(403, "forbidden", BranchUserOnlyMessage);
        }

        /// <summary>فقط کاربر شعبه‌ی همان سفارش.</summary>
        private static void EnsureBranchUserOf(CurrentUserInfo user, int facilityId)
        {
            EnsureNotSuperAdmin(user);
            if (user.Role != BranchRoles.Branch || user.FacilityId != facilityId)
                throw new BranchOrderException(403, "forbidden", BranchUserOnlyMessage);
        }

        private static void EnsureCentralConfigured()
        {
            if (FacilityIds.CentralWarehouse <= 0)
                throw new BranchOrderException(400, "central_not_configured", IssuanceGuards.CentralWarehouseNotConfiguredMessage);
        }

        private async Task<BranchOrder> LoadOrderAsync(CurrentUserInfo user, int orderId)
        {
            var order = await _db.BranchOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId);
            // سفارش شعبه‌ی دیگر برای کاربر بی‌دسترسی = «پیدا نشد» (وجودش لو نمی‌رود)
            if (order == null || !user.CanAccessFacility(order.FacilityId))
                throw new BranchOrderException(404, "not_found", OrderNotFoundMessage);
            return order;
        }

        /// <summary>
        /// کلاینت ERP برای خواندن داده‌ی یک شعبه: کاربر همان شعبه با اعتبار خودش؛ ادمین کل (که اعتبار ERP ندارد) یا شعبه‌ی دیگر
        /// با اعتبار پروفایل همان شعبه (FacilityErpCredentialResolver).
        /// </summary>
        private async Task<IErpClient> ErpClientForFacilityAsync(CurrentUserInfo user, int facilityId)
        {
            if (user.FacilityId == facilityId && !string.IsNullOrWhiteSpace(user.ErpUsername) && !string.IsNullOrEmpty(user.ErpPasswordDecrypted))
                return _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            if (user.FacilityId == facilityId && user.Role != BranchRoles.SuperAdmin)
                throw new BranchOrderException(400, "no_erp_credentials", MrpPreconditions.NoErpCredentialsMessage);

            var creds = await _credentialResolver.ResolveAsync(facilityId);
            if (creds == null || string.IsNullOrWhiteSpace(creds.ErpUsername) || string.IsNullOrEmpty(creds.ErpPasswordDecrypted))
                throw new BranchOrderException(400, "no_erp_credentials", NoBranchErpCredentialsMessage);
            return _erpClientFactory.CreateForBranch(creds.ErpUsername, creds.ErpPasswordDecrypted);
        }

        /// <summary>کالاهای فعال انبار مرکزی با گروه/نوع؛ MetaComplete=false یعنی گروه یا نوع کامل خوانده نشد (فهرست همچنان معتبر است).</summary>
        private async Task<(List<ErpInventoryItemDto> Items, bool MetaComplete)> ReadCentralItemsAsync(CurrentUserInfo user, int facilityId)
        {
            var erp = await ErpClientForFacilityAsync(user, facilityId);
            var (items, categoriesComplete) = await BranchInventoryReader.ReadActiveItemsWithMetaAsync(erp, FacilityIds.CentralWarehouse);
            var typesComplete = await ApplyProductTypesAsync(erp, items);
            return (items, categoriesComplete && typesComplete);
        }

        private async Task<BranchOrderItemListDto> BuildListDtoAsync(int facilityId, bool seededNow)
        {
            var entries = await _db.BranchOrderItemListEntries.AsNoTracking()
                .Where(e => e.FacilityId == facilityId && e.IsActive)
                .ToListAsync();
            return new BranchOrderItemListDto
            {
                FacilityId = facilityId,
                FacilityName = FacilityName(facilityId),
                SeededNow = seededNow,
                // ستاره‌دارها اول به ترتیب کاربر، بعد بقیه با همان مرتب‌سازی قبلی (بدون ستاره = ترتیب قبلی بدون تغییر)
                Items = entries
                    .OrderBy(e => e.IsPinned ? 0 : 1).ThenBy(e => e.IsPinned ? e.PinOrder ?? int.MaxValue : 0)
                    .ThenBy(e => e.ItemName, StringComparer.Ordinal).ThenBy(e => e.ItemId)
                    .Select(e => new BranchOrderItemDto
                    {
                        ItemId = e.ItemId, ItemName = e.ItemName, UnitId = e.UnitId, UnitTitle = e.UnitTitle,
                        CategoryId = e.CategoryId, CategoryTitle = e.CategoryTitle, ProductType = e.ProductType, ProductTypeTitle = e.ProductTypeTitle,
                        IsPinned = e.IsPinned, PinOrder = e.IsPinned ? e.PinOrder : null
                    })
                    .ToList(),
                LotSizes = await LotSizesForAsync(entries.Select(e => e.ItemId))
            };
        }

        private Task<Dictionary<int, decimal>> LotSizesForAsync(IEnumerable<BranchOrderItemDto> items)
            => LotSizesForAsync(items.Select(i => i.ItemId));

        /// <summary>لات کالاهای یک فهرست (فقط آن‌هایی که لات دارند)؛ فقط همین شناسه‌ها از دیتابیس خوانده می‌شوند، بدون ERP.</summary>
        private Task<Dictionary<int, decimal>> LotSizesForAsync(IEnumerable<int> itemIds)
            => ItemLotSizeRules.LoadAsync(_db, itemIds);

        /// <summary>
        /// DTO سفارش + لات کالاهای ردیف‌هایش (افزوده‌ی ۲۰۲۶-۱۱-۰۹): ردیف پیش‌نویسی که کالایش دیگر در لیست شعبه/فهرست مرکزی
        /// نیست هم لاتش به صفحه می‌رسد.
        /// </summary>
        private async Task<BranchOrderDto> ToDtoWithLotsAsync(BranchOrder order)
        {
            var dto = ToDto(order);
            dto.LotSizes = await LotSizesForAsync(order.Lines.Select(l => l.ItemId));
            return dto;
        }

        /// <summary>
        /// «لات سایز»: هر ردیف مقدار &gt; ۰ باید مضرب لات کالایش باشد (کالای بدون لات آزاد است).
        /// ردشده‌ها = ۴۰۰ not_lot_multiple با نام کالا و لات (و فهرست در Details). فقط دیتابیس، بدون ERP.
        /// </summary>
        private static void EnsureLotMultiples(IEnumerable<(int ItemId, string ItemName, decimal Qty)> lines, IReadOnlyDictionary<int, decimal> lots)
        {
            var list = lines.Where(l => l.Qty > 0).ToList();
            if (list.Count == 0 || lots.Count == 0) return;
            var violations = ItemLotSizeRules.FindViolations(list, lots);
            if (violations.Count > 0)
                throw new BranchOrderException(400, ItemLotSizeRules.NotMultipleCode, ItemLotSizeRules.ViolationMessage(violations)) { Details = violations };
        }

        /// <summary>
        /// تأیید و ارسال (۲۰۲۶-۱۱-۱۰): ردیف‌های ذخیره‌شده با لات فعلی — اول مضرب لات (not_lot_multiple، مثل قبل)، بعد
        /// «مقدار سفارش» = RoundUp(RequestedQty, لات فعلی) (qty_mismatch؛ مثلاً لات ۵→۲ روی ۷→۱۰ که ۱۰ هنوز مضرب است ولی باید ۸ باشد).
        /// ردیف‌های قدیمی بدون RequestedQty فقط بررسی اول را دارند. لات‌ها یک بار خوانده می‌شوند.
        /// </summary>
        private async Task EnsureStoredLinesValidAsync(IEnumerable<BranchOrderLine> lines)
        {
            var list = lines.Where(l => l.Qty > 0).ToList();
            if (list.Count == 0) return;
            var lots = await ItemLotSizeRules.LoadAsync(_db, list.Select(l => l.ItemId));
            EnsureLotMultiples(list.Select(l => (l.ItemId, l.ItemName, l.Qty)), lots);
            EnsureRequestedMatches(list.Where(l => l.RequestedQty != null)
                .Select(l => (l.ItemId, l.ItemName, l.RequestedQty!.Value, l.Qty)), lots);
        }

        /// <summary>
        /// «مقدار سفارش شعبه» (۲۰۲۶-۱۱-۱۰): Qty هر ردیف باید RoundUp(RequestedQty, لات) باشد (کالای بدون لات: Qty == RequestedQty).
        /// ناهمخوان = ۴۰۰ qty_mismatch با مقدار مورد انتظار (و فهرست در Details). فقط دیتابیس، بدون ERP.
        /// </summary>
        private static void EnsureRequestedMatches(IEnumerable<(int ItemId, string ItemName, decimal RequestedQty, decimal Qty)> lines, IReadOnlyDictionary<int, decimal> lots)
        {
            var list = lines.ToList();
            if (list.Count == 0) return;
            var mismatches = new List<QtyMismatchDto>();
            foreach (var (itemId, name, requested, qty) in list)
            {
                decimal? lot = lots.TryGetValue(itemId, out var v) && v > 0 ? v : null;
                var expected = lot is decimal l ? ItemLotSizeRules.RoundUp(requested, l) : requested;
                if (qty == expected) continue;
                mismatches.Add(new QtyMismatchDto { ItemId = itemId, ItemName = name, RequestedQty = requested, Qty = qty, ExpectedQty = expected, LotSize = lot });
            }
            if (mismatches.Count > 0)
                throw new BranchOrderException(400, QtyMismatchCode, QtyMismatchMessagePrefix + string.Join("، ", mismatches.Select(m =>
                    (string.IsNullOrWhiteSpace(m.ItemName) ? m.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture) : m.ItemName)
                    + " (مقدار شعبه " + ItemLotSizeRules.Num(m.RequestedQty) + "، مقدار سفارش " + ItemLotSizeRules.Num(m.Qty)
                    + "، باید " + ItemLotSizeRules.Num(m.ExpectedQty) + ")")) + ".") { Details = mismatches };
        }

        public const string QtyMismatchCode = "qty_mismatch";
        public const string QtyTooLargeCode = "qty_too_large";
        public const string QtyTooLargeMessage = "مقدار سفارش بیش از حد بزرگ است. کالا: ";
        public const string QtyMismatchMessagePrefix = "«مقدار سفارش» با گرد شدن «مقدار سفارش شعبه» به لات سایز نمی‌خواند: ";

        private static string FacilityName(int facilityId)
            => Facility.All.FirstOrDefault(f => f.Id == facilityId)?.Name ?? facilityId.ToString();

        public static string StatusTitle(BranchOrderStatus status) => status switch
        {
            BranchOrderStatus.Draft => "ثبت موقت",
            BranchOrderStatus.Approved => "تأییدشده",
            BranchOrderStatus.Sent => "ارسال‌شده به ERP",
            _ => status.ToString()
        };

        private static BranchOrderDto ToDto(BranchOrder o) => new()
        {
            Id = o.Id,
            FacilityId = o.FacilityId,
            FacilityName = FacilityName(o.FacilityId),
            RequiredDate = o.RequiredDate,
            Status = o.Status.ToString(),
            StatusTitle = StatusTitle(o.Status),
            ErpReferenceNo = o.ErpReferenceNo,
            CreatedAt = o.CreatedAt,
            ApprovedAt = o.ApprovedAt,
            SentAt = o.SentAt,
            Source = BranchOrderSources.IsCentral(o.Source) ? BranchOrderSources.Central : BranchOrderSources.List,
            LineCount = o.Lines.Count,
            TotalQty = o.Lines.Sum(l => l.Qty),
            Lines = o.Lines.OrderBy(l => l.ItemName, StringComparer.Ordinal).ThenBy(l => l.ItemId)
                .Select(l => new BranchOrderLineDto
                {
                    ItemId = l.ItemId, ItemName = l.ItemName, UnitId = l.UnitId, UnitTitle = l.UnitTitle, Qty = l.Qty,
                    RequestedQty = l.RequestedQty ?? l.Qty
                })
                .ToList()
        };

        private static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max);
    }
}
