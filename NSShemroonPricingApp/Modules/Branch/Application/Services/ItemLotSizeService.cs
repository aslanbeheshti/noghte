using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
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
    /// «لات سایز کالاها» (افزوده‌ی ۲۰۲۶-۱۱-۰۹؛ فقط ادمین کل):
    /// - کاتالوگ = کالاهای تعریف‌شده در ERP از product-feature-applicabilities?ProductType=۱|۲|۳ (همان خواننده‌ی BranchItemTypeLookup)،
    ///   فقط GET، کش کوتاه (کامل ۱۰ دقیقه، ناقص ۲ دقیقه)، ادغام با لات‌های ذخیره‌شده.
    /// - لات یک کالا برای همه‌ی شعب؛ عدد مثبت به واحد سفارش کالا؛ پاک کردن = حذف ردیف (بدون محدودیت).
    /// - اکسل مثل Safety Stock: خروجی کاتالوگ + لات، و ورود فایل (ردیف معتبر ذخیره، ردیف نامعتبر جدا گزارش می‌شود؛
    ///   ستون لات خالی = بدون تغییر). ورود اکسل به ERP نیاز ندارد.
    /// اعتبار ERP خواندن: خود کاربر اگر حساب ERP دارد، وگرنه اولین پروفایل شعبه‌ی فعال (مثل غذای پرسنلی).
    /// </summary>
    public class ItemLotSizeService : IItemLotSizeService
    {
        public const string CatalogCacheKey = "branch-lot:catalog";
        public static readonly TimeSpan CatalogCacheDuration = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan IncompleteCatalogCacheDuration = TimeSpan.FromMinutes(2);
        public const int MaxImportRows = 50000;

        public const string SuperAdminOnlyMessage = "فقط ادمین کل لات سایز کالاها را تعیین می‌کند.";
        public const string NoReaderCredentialsMessage = "برای خواندن کالاهای ERP هیچ حساب ERP شعبه‌ای تعریف نشده است.";
        public const string InvalidItemMessage = "شناسه‌ی کالا نامعتبر است.";
        public const string ConcurrentSaveMessage = "لات این کالا هم‌زمان تغییر کرد؛ صفحه را تازه کنید و دوباره تلاش کنید.";
        public const string InvalidFileMessage = "فایل اکسل معتبر نیست (فقط ‎.xlsx‎ با دست‌کم یک برگه).";
        /// <summary>مقدار ستون لات در اکسل برای برداشتن لات کالا</summary>
        public const string ClearToken = "حذف";
        public const string ImportGuide = "ستون «لات سایز»: عدد مثبت به واحد سفارش کالا = تعیین لات.\nخانه‌ی خالی = بدون تغییر.\nکلمه‌ی «حذف» = برداشتن لات آن کالا.\nاگر «کد کالا» خالی باشد، ردیف با «کد ERP» تطبیق داده می‌شود.\nکالایی که در کاتالوگ ERP نیست ذخیره نمی‌شود.";

        public const string ColItemId = "کد کالا";
        public const string ColItemIdAlt = "شناسه کالا";
        public const string ColErpCode = "کد ERP";
        public const string ColName = "نام کالا";
        public const string ColUnit = "واحد";
        public const string ColType = "نوع کالا";
        public const string ColCategory = "گروه کالا";
        public const string ColLot = "لات سایز";
        public const string ColNote = "توضیح";

        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IFacilityErpCredentialResolver _credentialResolver;
        private readonly IMemoryCache? _cache;
        private readonly ILogger<ItemLotSizeService>? _logger;

        public ItemLotSizeService(BranchDbContext db, IErpClientFactory erpClientFactory, IFacilityErpCredentialResolver credentialResolver,
            IMemoryCache? cache = null, ILogger<ItemLotSizeService>? logger = null)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _credentialResolver = credentialResolver;
            _cache = cache;
            _logger = logger;
        }

        // ------------------------------------------------------------------ کاتالوگ

        private sealed class CatalogSnapshot
        {
            public List<ItemLotSizeRowDto> Items { get; init; } = new();
            public bool Complete { get; init; }
        }

        public async Task<ItemLotSizeCatalogDto> GetCatalogAsync(CurrentUserInfo user, bool refresh = false)
        {
            EnsureSuperAdmin(user);
            var snapshot = await ReadCatalogAsync(user, useCache: !refresh);
            var lots = await _db.ItemLotSizes.AsNoTracking().ToListAsync();
            var byItem = lots.ToDictionary(l => l.ItemId);

            // ردیف PFA فقط categoryId دارد (بدون عنوان): عنوان گروه از لیست‌های سفارش شعب (که از inventory-items پر شده‌اند)،
            // اول با همان categoryId، بعد با خود کالا — فقط دیتابیس، بدون تماس ERP اضافه
            var byItemCat = new Dictionary<int, (int? Id, string Title)>();
            var titleByCat = new Dictionary<int, string>();
            if (snapshot.Items.Any(i => i.CategoryTitle == null))
            {
                var known = await _db.BranchOrderItemListEntries.AsNoTracking()
                    .Where(e => e.CategoryTitle != null && e.CategoryTitle != "")
                    .Select(e => new { e.ItemId, e.CategoryId, e.CategoryTitle })
                    .Distinct() // در دیتابیس: هر کالا یک بار، نه یک ردیف برای هر شعبه
                    .ToListAsync();
                foreach (var k in known)
                {
                    byItemCat.TryAdd(k.ItemId, (k.CategoryId, k.CategoryTitle!));
                    if (k.CategoryId is int cid) titleByCat.TryAdd(cid, k.CategoryTitle!);
                }
            }

            var rows = new List<ItemLotSizeRowDto>(snapshot.Items.Count + 8);
            var seen = new HashSet<int>();
            foreach (var c in snapshot.Items)
            {
                seen.Add(c.ItemId);
                var row = Clone(c);
                if (row.CategoryTitle == null)
                {
                    if (row.CategoryId is int cid && titleByCat.TryGetValue(cid, out var t)) row.CategoryTitle = t;
                    else if (byItemCat.TryGetValue(c.ItemId, out var cat) && (row.CategoryId == null || row.CategoryId == cat.Id))
                    {
                        row.CategoryId = cat.Id;
                        row.CategoryTitle = cat.Title;
                    }
                }
                if (byItem.TryGetValue(c.ItemId, out var lot)) { row.LotSize = lot.LotSize; row.LotUpdatedAt = lot.UpdatedAt; }
                rows.Add(row);
            }
            // لات ذخیره‌شده‌ای که کالایش در کاتالوگ خوانده‌شده نیست هم نمایش داده می‌شود تا ادمین بتواند پاکش کند
            foreach (var lot in lots.Where(l => !seen.Contains(l.ItemId)))
                rows.Add(new ItemLotSizeRowDto { ItemId = lot.ItemId, ItemName = string.Empty, LotSize = lot.LotSize, LotUpdatedAt = lot.UpdatedAt, InCatalog = false });

            return new ItemLotSizeCatalogDto
            {
                Items = rows.OrderBy(r => r.InCatalog ? 0 : 1).ThenBy(r => r.ItemName, StringComparer.Ordinal).ThenBy(r => r.ItemId).ToList(),
                Partial = !snapshot.Complete,
                LotCount = lots.Count
            };
        }

        private static ItemLotSizeRowDto Clone(ItemLotSizeRowDto c) => new()
        {
            ItemId = c.ItemId, ItemName = c.ItemName, Code = c.Code, UnitTitle = c.UnitTitle,
            ProductType = c.ProductType, ProductTypeTitle = c.ProductTypeTitle, CategoryId = c.CategoryId, CategoryTitle = c.CategoryTitle,
            InCatalog = true
        };

        private async Task<CatalogSnapshot> ReadCatalogAsync(CurrentUserInfo user, bool useCache)
        {
            if (useCache && _cache != null && _cache.TryGetValue(CatalogCacheKey, out CatalogSnapshot? cached) && cached != null)
                return cached;

            var snapshot = await WithReaderAsync(user, ReadCatalogFromErpAsync);
            _cache?.Set(CatalogCacheKey, snapshot, snapshot.Complete ? CatalogCacheDuration : IncompleteCatalogCacheDuration);
            return snapshot;
        }

        /// <summary>سه نوع کالا (۱ خام، ۲ واسط، ۳ نهایی) از همان مسیر BranchItemTypeLookup؛ کالای چندنوعی بی‌نوع می‌ماند.</summary>
        private static async Task<CatalogSnapshot> ReadCatalogFromErpAsync(IErpClient erp)
        {
            var byId = new Dictionary<int, ItemLotSizeRowDto>();
            var ambiguous = new HashSet<int>();
            var complete = true;
            foreach (var code in BranchItemTypeLookup.KnownTypes)
            {
                var read = await BranchItemTypeLookup.ReadTypeRowsAsync(erp, code);
                if (!read.Complete)
                {
                    complete = false;
                    Console.WriteLine("[ItemLotSize] هشدار: کاتالوگ (ProductType=" + code.ToString(CultureInfo.InvariantCulture) + ") — "
                                      + ErpPagedReader.IncompleteWarning + " (" + read.IncompleteReason + ")");
                }
                foreach (var el in read.Rows)
                {
                    var row = ParseRow(el, code);
                    if (row == null) continue;
                    if (byId.TryGetValue(row.ItemId, out var prev))
                    {
                        if (prev.ProductType != row.ProductType) ambiguous.Add(row.ItemId);
                        continue;
                    }
                    byId[row.ItemId] = row;
                }
            }
            foreach (var id in ambiguous)
            {
                byId[id].ProductType = null;
                byId[id].ProductTypeTitle = null;
            }
            return new CatalogSnapshot { Items = byId.Values.ToList(), Complete = complete };
        }

        private static ItemLotSizeRowDto? ParseRow(JsonElement el, int queriedType)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            if (!el.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.Number || !idProp.TryGetInt32(out var id) || id <= 0) return null;
            var type = IntOrNull(el, "productType") ?? queriedType;
            var typeTitle = Str(el, "productTypeTitle");
            var name = Str(el, "title");
            if (string.IsNullOrWhiteSpace(name)) name = Str(el, "productTitle");
            string? code = null;
            if (el.TryGetProperty("code", out var c))
            {
                if (c.ValueKind == JsonValueKind.String) code = c.GetString();
                else if (c.ValueKind == JsonValueKind.Number) code = c.GetRawText();
            }
            var cat = Str(el, "categoryTitle");
            return new ItemLotSizeRowDto
            {
                ItemId = id,
                ItemName = (name ?? string.Empty).Trim(),
                Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
                UnitTitle = NullIfBlank(Str(el, "unitTitle")),
                ProductType = type,
                ProductTypeTitle = string.IsNullOrWhiteSpace(typeTitle) ? BranchItemTypeLookup.DefaultTitle(type) : typeTitle.Trim(),
                CategoryId = IntOrNull(el, "categoryId"),
                CategoryTitle = NullIfBlank(cat)
            };
        }

        private static int? IntOrNull(JsonElement el, string name)
            => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v) ? v : null;

        private static string Str(JsonElement el, string name)
            => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "") : "";

        private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        /// <summary>
        /// اعتبار خواندن ERP: خود کاربر اگر حساب ERP دارد، بعد پروفایل شعبه‌ی فعال هر شعبه (ادمین کل حساب ERP ندارد).
        /// پروفایلی که ورودش رد شد کنار گذاشته و بعدی امتحان می‌شود. فقط GET.
        /// </summary>
        private async Task<T> WithReaderAsync<T>(CurrentUserInfo user, Func<IErpClient, Task<T>> read)
        {
            Exception? lastAuthFailure = null;
            if (!string.IsNullOrWhiteSpace(user.ErpUsername) && !string.IsNullOrEmpty(user.ErpPasswordDecrypted))
            {
                try { return await read(_erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted)); }
                catch (Exception ex) when (IsLoginFailure(ex)) { lastAuthFailure = ex; }
            }

            var candidates = new List<int>();
            if (user.FacilityId > 0) candidates.Add(user.FacilityId);
            candidates.AddRange(Facility.All.Select(f => f.Id).Where(id => id > 0 && !candidates.Contains(id)).Distinct());
            foreach (var facilityId in candidates)
            {
                var creds = await _credentialResolver.ResolveAsync(facilityId);
                if (creds == null || string.IsNullOrWhiteSpace(creds.ErpUsername) || string.IsNullOrEmpty(creds.ErpPasswordDecrypted)) continue;
                try { return await read(_erpClientFactory.CreateForBranch(creds.ErpUsername, creds.ErpPasswordDecrypted)); }
                catch (Exception ex) when (IsLoginFailure(ex))
                {
                    Log(ex, "ورود ERP پروفایل شعبه‌ی " + facilityId + " برای خواندن کاتالوگ لات سایز رد شد؛ پروفایل بعدی امتحان می‌شود.");
                    lastAuthFailure = ex;
                }
            }
            if (lastAuthFailure != null) throw lastAuthFailure;
            throw new BranchOrderException(400, "no_erp_credentials", NoReaderCredentialsMessage);
        }

        private static bool IsLoginFailure(Exception ex)
            => ex is Infrastructure.ErpClient.ErpException e && (e.IsAuthFailure || e.StatusCode == 401 || e.StatusCode == 403);

        // ------------------------------------------------------------------ ویرایش تکی

        public async Task<SetItemLotSizeResultDto> SetAsync(CurrentUserInfo user, SetItemLotSizeRequest request)
        {
            EnsureSuperAdmin(user);
            if (request == null || request.ItemId <= 0)
                throw new BranchOrderException(400, "invalid_item", InvalidItemMessage);

            var existing = await _db.ItemLotSizes.FirstOrDefaultAsync(l => l.ItemId == request.ItemId);
            if (request.LotSize == null)
            {
                if (existing != null)
                {
                    _db.ItemLotSizes.Remove(existing);
                    await SaveOrConflictAsync();
                }
                return new SetItemLotSizeResultDto { ItemId = request.ItemId, LotSize = null, Message = "لات سایز کالا پاک شد." };
            }

            if (!ItemLotSizeRules.TryNormalize(request.LotSize, out var lot, out var error))
                throw new BranchOrderException(400, "invalid_lot", error!);

            var now = DateTime.UtcNow;
            if (existing == null)
                _db.ItemLotSizes.Add(new ItemLotSize { ItemId = request.ItemId, LotSize = lot, UpdatedByUserId = user.UserId, UpdatedAt = now });
            else if (existing.LotSize != lot)
            {
                existing.LotSize = lot;
                existing.UpdatedByUserId = user.UserId;
                existing.UpdatedAt = now;
            }
            await SaveOrConflictAsync();
            return new SetItemLotSizeResultDto { ItemId = request.ItemId, LotSize = lot, Message = "لات سایز ذخیره شد." };
        }

        /// <summary>
        /// SaveChanges با تبدیل برخورد هم‌زمان به ۴۰۹ concurrent_save: درج هم‌زمان (نقض کلید) یا ردیفی که هم‌زمان حذف/عوض شد
        /// (DbUpdateConcurrencyException در پاک کردن یا به‌روزرسانی).
        /// </summary>
        private async Task SaveOrConflictAsync()
        {
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(409, "concurrent_save", ConcurrentSaveMessage);
            }
            catch (DbUpdateException ex) when (SafetyStockBulkSaver.IsUniqueViolation(ex))
            {
                _db.ChangeTracker.Clear();
                throw new BranchOrderException(409, "concurrent_save", ConcurrentSaveMessage);
            }
        }

        // ------------------------------------------------------------------ اکسل

        public async Task<byte[]> ExportAsync(CurrentUserInfo user)
        {
            var catalog = await GetCatalogAsync(user);

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("LotSize");
            var headers = new[] { ColItemId, ColErpCode, ColName, ColUnit, ColType, ColCategory, ColLot, ColNote };
            for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];

            var row = 2;
            foreach (var i in catalog.Items)
            {
                sheet.Cell(row, 1).Value = i.ItemId;
                sheet.Cell(row, 2).Value = i.Code ?? "";
                sheet.Cell(row, 3).Value = i.ItemName;
                sheet.Cell(row, 4).Value = i.UnitTitle ?? "";
                sheet.Cell(row, 5).Value = i.ProductTypeTitle ?? "";
                sheet.Cell(row, 6).Value = i.CategoryTitle ?? (i.CategoryId?.ToString(CultureInfo.InvariantCulture) ?? "");
                if (i.LotSize.HasValue) sheet.Cell(row, 7).Value = i.LotSize.Value;
                if (!i.InCatalog) sheet.Cell(row, 8).Value = "در کاتالوگ خوانده‌شده‌ی ERP نیست";
                row++;
            }
            sheet.Row(1).Style.Font.Bold = true;
            sheet.Cell(1, 7).CreateComment().AddText(ImportGuide);
            sheet.RightToLeft = true;
            sheet.Columns().AdjustToContents();

            var guide = workbook.Worksheets.Add("راهنما");
            guide.RightToLeft = true;
            var g = 1;
            foreach (var line in ImportGuide.Split('\n')) guide.Cell(g++, 1).Value = line;
            guide.Column(1).AdjustToContents();

            if (catalog.Partial)
            {
                var note = workbook.Worksheets.Add("هشدار");
                note.RightToLeft = true;
                note.Cell(1, 1).Value = ErpPagedReader.IncompleteWarning;
                note.Cell(1, 1).Style.Font.Bold = true;
                note.Column(1).AdjustToContents();
            }

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>
        /// کاتالوگ برای ورود اکسل: شناسه‌ها (برای رد کالای خارج از کاتالوگ وقتی خواندن کامل بود) و کد ERP → شناسه
        /// (کد تکراری = -1). خطای ERP/اعتبار = بدون کاتالوگ (null)؛ ورود با شناسه ادامه پیدا می‌کند.
        /// </summary>
        private async Task<(HashSet<int>? Ids, Dictionary<string, int>? ByCode, bool Complete)> TryReadCatalogIndexAsync(CurrentUserInfo user)
        {
            try
            {
                var snapshot = await ReadCatalogAsync(user, useCache: true);
                var byCode = new Dictionary<string, int>(StringComparer.Ordinal);
                var ambiguous = new HashSet<string>(StringComparer.Ordinal);
                foreach (var i in snapshot.Items.Where(i => !string.IsNullOrWhiteSpace(i.Code)))
                {
                    var code = NormalizeDigits(i.Code!);
                    if (byCode.TryGetValue(code, out var prev) && prev != i.ItemId) ambiguous.Add(code);
                    else byCode[code] = i.ItemId;
                }
                foreach (var c in ambiguous) byCode[c] = -1;
                return (snapshot.Items.Select(i => i.ItemId).ToHashSet(), byCode, snapshot.Complete);
            }
            catch (Exception ex)
            {
                Log(ex, "کاتالوگ ERP برای ورود اکسل لات سایز خوانده نشد؛ کالاهای خارج از کاتالوگ بررسی نمی‌شوند.");
                return (null, null, false);
            }
        }

        public async Task<ItemLotSizeImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream)
        {
            EnsureSuperAdmin(user);
            var result = new ItemLotSizeImportResultDto();

            XLWorkbook workbook;
            try
            {
                workbook = new XLWorkbook(excelFileStream);
            }
            catch (Exception)
            {
                throw new BranchOrderException(400, "invalid_file", InvalidFileMessage);
            }

            using (workbook)
            {
                var sheet = workbook.Worksheets.FirstOrDefault();
                if (sheet == null)
                    throw new BranchOrderException(400, "invalid_file", InvalidFileMessage);
                var header = sheet.Row(1);
                int colId = -1, colCode = -1, colLot = -1, colName = -1;
                var lastCol = header.LastCellUsed()?.Address.ColumnNumber ?? 0;
                for (var c = 1; c <= lastCol; c++)
                {
                    var h = header.Cell(c).GetString().Trim();
                    if (colId == -1 && (h == ColItemId || h == ColItemIdAlt)) colId = c;
                    if (colCode == -1 && h == ColErpCode) colCode = c;
                    if (colLot == -1 && h.StartsWith("لات")) colLot = c;
                    if (colName == -1 && h == ColName) colName = c;
                }
                if ((colId == -1 && colCode == -1) || colLot == -1)
                {
                    result.Success = false;
                    result.Message = "ستون‌های مورد انتظار («" + ColItemId + "» یا «" + ColErpCode + "»، و «" + ColLot + "») پیدا نشد.";
                    return result;
                }

                var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
                if (lastRow - 1 > MaxImportRows)
                    throw new BranchOrderException(400, "too_many_rows", "تعداد ردیف‌های فایل بیش از حد مجاز است.");

                var (catalogIds, byCode, catalogComplete) = await TryReadCatalogIndexAsync(user);

                var valid = new Dictionary<int, decimal>();
                var clears = new HashSet<int>();
                var seen = new HashSet<int>();
                for (var r = 2; r <= lastRow; r++)
                {
                    var idCell = colId != -1 ? sheet.Cell(r, colId) : null;
                    var lotCell = sheet.Cell(r, colLot);
                    var idText = idCell != null ? CellText(idCell) : "";
                    var codeText = colCode != -1 ? NormalizeDigits(CellText(sheet.Cell(r, colCode))) : "";
                    var lotText = CellText(lotCell);
                    // ستون لات خالی = این کالا تغییر نمی‌کند (فایل خروجی همه‌ی کاتالوگ را دارد)
                    if (lotText.Length == 0) continue;
                    result.TotalRowsRead++;
                    var label = colName != -1 ? sheet.Cell(r, colName).GetString().Trim() : "";

                    int itemId;
                    if (idText.Length > 0)
                    {
                        if (!TryParseNumber(idCell!, idText, out var idValue) || idValue <= 0 || idValue != Math.Floor(idValue) || idValue > int.MaxValue)
                        {
                            AddError(result, r, InvalidItemMessage + " (" + idText + ")");
                            continue;
                        }
                        itemId = (int)idValue;
                    }
                    else if (codeText.Length > 0)
                    {
                        // «کد کالا» خالی: تطبیق با «کد ERP» از کاتالوگ
                        if (byCode == null) { AddError(result, r, "کاتالوگ ERP خوانده نشد؛ ردیف با «" + ColErpCode + "» «" + codeText + "» قابل تطبیق نیست."); continue; }
                        if (!byCode.TryGetValue(codeText, out itemId)) { AddError(result, r, "«" + ColErpCode + "» «" + codeText + "» در کاتالوگ ERP نیست."); continue; }
                        if (itemId <= 0) { AddError(result, r, "«" + ColErpCode + "» «" + codeText + "» به بیش از یک کالا می‌خورد؛ «" + ColItemId + "» را پر کنید."); continue; }
                    }
                    else
                    {
                        AddError(result, r, InvalidItemMessage + " (خالی)");
                        continue;
                    }

                    // تکراری قبل از هر اعتبارسنجی: فقط اولین ردیف هر کالا در نظر گرفته می‌شود (معتبر یا نامعتبر)
                    if (!seen.Add(itemId))
                    {
                        AddError(result, r, "کالای " + Label(itemId, label) + " بیش از یک بار در فایل آمده است؛ فقط اولین ردیف آن در نظر گرفته شد.");
                        continue;
                    }

                    if (lotText == ClearToken)
                    {
                        clears.Add(itemId);
                        continue;
                    }

                    if (catalogComplete && catalogIds != null && !catalogIds.Contains(itemId))
                    {
                        AddError(result, r, "کالای " + Label(itemId, label) + " در کاتالوگ ERP نیست؛ لات ذخیره نشد.");
                        continue;
                    }
                    if (!TryParseNumber(lotCell, lotText, out var lotValue))
                    {
                        AddError(result, r, ItemLotSizeRules.InvalidLotMessage + " (کالای " + Label(itemId, label) + ": «" + lotText + "»)");
                        continue;
                    }
                    if (!ItemLotSizeRules.TryNormalize(lotValue, out var lot, out var error))
                    {
                        AddError(result, r, error + " (کالای " + Label(itemId, label) + ")");
                        continue;
                    }
                    valid[itemId] = lot;
                }

                if (valid.Count > 0 || clears.Count > 0)
                {
                    var ids = valid.Keys.Concat(clears).ToList();
                    var existing = await _db.ItemLotSizes.Where(l => ids.Contains(l.ItemId)).ToDictionaryAsync(l => l.ItemId);
                    var now = DateTime.UtcNow;
                    foreach (var (itemId, lot) in valid)
                    {
                        if (existing.TryGetValue(itemId, out var row))
                        {
                            if (row.LotSize == lot) { result.UnchangedCount++; continue; }
                            row.LotSize = lot;
                            row.UpdatedByUserId = user.UserId;
                            row.UpdatedAt = now;
                        }
                        else
                        {
                            _db.ItemLotSizes.Add(new ItemLotSize { ItemId = itemId, LotSize = lot, UpdatedByUserId = user.UserId, UpdatedAt = now });
                        }
                        result.SavedCount++;
                    }
                    foreach (var itemId in clears)
                    {
                        if (existing.TryGetValue(itemId, out var row)) { _db.ItemLotSizes.Remove(row); result.ClearedCount++; }
                        else result.UnchangedCount++;
                    }
                    try
                    {
                        await SaveOrConflictAsync();
                    }
                    catch (BranchOrderException ex) when (ex.StatusCode == 409)
                    {
                        // هیچ ردیفی ذخیره نشد؛ خطاهای ردیفی جمع‌شده همراه پیام برخورد برمی‌گردند
                        result.Success = false;
                        result.SavedCount = 0;
                        result.ClearedCount = 0;
                        result.UnchangedCount = 0;
                        result.Message = ex.Message;
                        return result;
                    }
                }

                result.Success = true;
                var parts = new List<string> { result.SavedCount.ToString(CultureInfo.InvariantCulture) + " لات ذخیره شد" };
                if (result.ClearedCount > 0) parts.Add(result.ClearedCount.ToString(CultureInfo.InvariantCulture) + " لات حذف شد");
                if (result.UnchangedCount > 0) parts.Add(result.UnchangedCount.ToString(CultureInfo.InvariantCulture) + " بدون تغییر");
                if (result.Errors.Count > 0) parts.Add(result.Errors.Count.ToString(CultureInfo.InvariantCulture) + " ردیف نامعتبر");
                result.Message = string.Join("، ", parts) + ".";
                return result;
            }
        }

        private static void AddError(ItemLotSizeImportResultDto result, int row, string message)
            => result.Errors.Add(new ItemLotSizeImportErrorDto { Row = row, Message = message });

        private static string Label(int itemId, string name)
            => string.IsNullOrWhiteSpace(name) ? itemId.ToString(CultureInfo.InvariantCulture) : name + " / " + itemId.ToString(CultureInfo.InvariantCulture);

        private static string CellText(IXLCell cell)
        {
            if (cell.IsEmpty()) return "";
            try { return cell.GetFormattedString().Trim(); }
            catch { return cell.GetString().Trim(); }
        }

        /// <summary>عدد از سلول: عددی اکسل، یا متن با ارقام فارسی/عربی و «٫».</summary>
        private static bool TryParseNumber(IXLCell cell, string text, out decimal value)
        {
            value = 0;
            if (cell.DataType == XLDataType.Number)
            {
                try { value = (decimal)cell.GetDouble(); return true; }
                catch { return false; }
            }
            var s = NormalizeDigits(text);
            return s.Length > 0 && decimal.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        private static string NormalizeDigits(string s)
        {
            var chars = (s ?? "").Trim().ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                var ch = chars[i];
                if (ch >= '۰' && ch <= '۹') chars[i] = (char)('0' + (ch - '۰'));
                else if (ch >= '٠' && ch <= '٩') chars[i] = (char)('0' + (ch - '٠'));
                else if (ch == '٫') chars[i] = '.';
            }
            return new string(chars).Replace(",", "").Replace("٬", "");
        }

        // ------------------------------------------------------------------ کمکی

        private static void EnsureSuperAdmin(CurrentUserInfo user)
        {
            if (user.Role != BranchRoles.SuperAdmin)
                throw new BranchOrderException(403, "forbidden", SuperAdminOnlyMessage);
        }

        private void Log(Exception ex, string message)
        {
            if (_logger != null) _logger.LogWarning(ex, "[ItemLotSize] {Message}", message);
            else Console.WriteLine("[ItemLotSize] " + message + " " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}
