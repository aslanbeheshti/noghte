using System.Text.Json;
using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// ایمپورت اکسل فروش واقعی (فرمت سپیدز — نام ستون‌ها موقت است تا تمپلیت واقعی سپیدز برسد).
    /// ستون‌های اصلی مورد انتظار: "تاریخ", "نام کالا", "تعداد فروش", "قیمت".
    /// ستون اختیاری: "شناسه کالا (PFA)" — دقیقاً هم‌الگو با SalesForecastImportService.
    /// </summary>
    public class SalesActualImportService : ISalesActualImportService
    {
        private const string ColHeaderPfaId = "شناسه کالا (PFA)";
        private const string ColHeaderItemName = "نام کالا";
        private const string ColHeaderDate = "تاریخ";
        private const string ColHeaderQty = "تعداد فروش";
        private const string ColHeaderPrice = "قیمت";

        private readonly IErpClientFactory _erpClientFactory;
        private readonly BranchDbContext _db;
        private readonly IItemMetadataLookupService _metadataLookupService;

        public SalesActualImportService(
            IErpClientFactory erpClientFactory,
            BranchDbContext db,
            IItemMetadataLookupService metadataLookupService)
        {
            _erpClientFactory = erpClientFactory;
            _db = db;
            _metadataLookupService = metadataLookupService;
        }

        public async Task<byte[]> GenerateTemplateAsync(CurrentUserInfo user)
        {
            // کاتالوگ کالا از هر دو منبع می‌آید: هم فروش واقعی قبلی (اگر باشد)، هم — مهم‌تر —
            // همان کاتالوگ کالای «پیش‌بینی فروش» این شعبه، چون معمولاً قبل از فروش واقعی
            // پیش‌بینی برای همین کالاها ثبت شده و نیازی نیست کاربر از صفر اسم کالاها را تایپ کند.
            var actualEntries = await _db.SalesActualEntries
                .Where(f => f.FacilityId == user.FacilityId)
                .Select(f => new { f.ItemId, f.ItemName, f.UpdatedAt })
                .ToListAsync();

            var forecastEntries = await _db.SalesForecastEntries
                .Where(f => f.FacilityId == user.FacilityId)
                .Select(f => new { f.ItemId, f.ItemName, f.UpdatedAt })
                .ToListAsync();

            var knownItems = actualEntries.Concat(forecastEntries)
                .GroupBy(f => f.ItemId)
                .Select(g => g.OrderByDescending(x => x.UpdatedAt).First())
                .OrderBy(x => x.ItemName)
                .ToList();

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("SalesActual");

            sheet.Cell(1, 1).Value = ColHeaderPfaId;
            sheet.Cell(1, 2).Value = ColHeaderItemName;
            sheet.Cell(1, 3).Value = ColHeaderDate;
            sheet.Cell(1, 4).Value = ColHeaderQty;
            sheet.Cell(1, 5).Value = ColHeaderPrice;

            int row = 2;

            if (knownItems.Count == 0)
            {
                sheet.Cell(row, 2).Value = "نام کالای نمونه";
                sheet.Cell(row, 3).Value = DateTime.Today;
                sheet.Cell(row, 4).Value = 0;
                sheet.Cell(row, 5).Value = 0;
            }
            else
            {
                foreach (var item in knownItems)
                {
                    sheet.Cell(row, 1).Value = item.ItemId;
                    sheet.Cell(row, 2).Value = item.ItemName;
                    row++;
                }
            }

            sheet.Column(3).Style.DateFormat.Format = "yyyy-mm-dd";
            sheet.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        public async Task<SalesActualImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream)
        {
            var result = new SalesActualImportResultDto();

            using var workbook = new XLWorkbook(excelFileStream);

            IXLWorksheet sheet = workbook.Worksheets.Contains("Sheet1")
                ? workbook.Worksheet("Sheet1")
                : workbook.Worksheets.First();

            var headerRow = sheet.Row(1);
            int colDate = -1, colName = -1, colQty = -1, colPrice = -1, colPfaId = -1;

            for (int c = 1; c <= headerRow.LastCellUsed().Address.ColumnNumber; c++)
            {
                var headerText = headerRow.Cell(c).GetString().Trim();
                if (headerText == ColHeaderDate) colDate = c;
                if (headerText == ColHeaderItemName) colName = c;
                if (headerText == ColHeaderQty) colQty = c;
                if (headerText == ColHeaderPrice) colPrice = c;
                if (headerText == ColHeaderPfaId) colPfaId = c;
            }

            if (colDate == -1 || colName == -1 || colQty == -1)
            {
                result.Success = false;
                result.Message = "ستون‌های مورد انتظار (تاریخ، نام کالا، تعداد فروش) پیدا نشد.";
                return result;
            }

            var rowsByDateWithCode = new Dictionary<DateOnly, Dictionary<int, (decimal Qty, decimal Price)>>();
            var displayNameByPfaId = new Dictionary<int, string>();
            var rowsByDateByName = new Dictionary<DateOnly, Dictionary<string, (decimal Qty, decimal Price)>>();

            int totalRows = 0;
            int skippedInvalidDate = 0;
            int skippedZeroOrEmptyQty = 0;
            int duplicateCollapsed = 0;

            var lastRow = sheet.LastRowUsed().RowNumber();

            for (int r = 2; r <= lastRow; r++)
            {
                var dateCell = sheet.Cell(r, colDate);
                var nameCell = sheet.Cell(r, colName);
                var qtyCell = sheet.Cell(r, colQty);

                if (nameCell.IsEmpty()) continue;

                totalRows++;

                DateOnly saleDate;
                try
                {
                    var dt = dateCell.GetDateTime();
                    saleDate = DateOnly.FromDateTime(dt);
                }
                catch
                {
                    skippedInvalidDate++;
                    continue;
                }

                var itemName = nameCell.GetString().Trim();

                decimal qty = 0;
                if (!qtyCell.IsEmpty())
                {
                    try { qty = (decimal)qtyCell.GetDouble(); } catch { qty = 0; }
                }

                if (qty <= 0)
                {
                    skippedZeroOrEmptyQty++;
                    continue;
                }

                decimal price = 0;
                if (colPrice != -1)
                {
                    var priceCell = sheet.Cell(r, colPrice);
                    if (!priceCell.IsEmpty())
                    {
                        try { price = (decimal)priceCell.GetDouble(); } catch { price = 0; }
                    }
                }

                int? pfaIdFromExcel = null;
                if (colPfaId != -1)
                {
                    var pfaCell = sheet.Cell(r, colPfaId);
                    if (!pfaCell.IsEmpty())
                    {
                        try { pfaIdFromExcel = (int)pfaCell.GetDouble(); }
                        catch { pfaIdFromExcel = null; }
                    }
                }

                if (pfaIdFromExcel != null)
                {
                    if (!rowsByDateWithCode.TryGetValue(saleDate, out var codeMap))
                    {
                        codeMap = new Dictionary<int, (decimal, decimal)>();
                        rowsByDateWithCode[saleDate] = codeMap;
                    }

                    if (codeMap.TryGetValue(pfaIdFromExcel.Value, out var existingVal))
                    {
                        codeMap[pfaIdFromExcel.Value] = (existingVal.Item1 + qty, price);
                        duplicateCollapsed++;
                    }
                    else
                    {
                        codeMap[pfaIdFromExcel.Value] = (qty, price);
                    }

                    displayNameByPfaId[pfaIdFromExcel.Value] = itemName;
                }
                else
                {
                    if (!rowsByDateByName.TryGetValue(saleDate, out var nameMap))
                    {
                        nameMap = new Dictionary<string, (decimal, decimal)>();
                        rowsByDateByName[saleDate] = nameMap;
                    }

                    if (nameMap.TryGetValue(itemName, out var existingVal))
                    {
                        nameMap[itemName] = (existingVal.Item1 + qty, price);
                        duplicateCollapsed++;
                    }
                    else
                    {
                        nameMap[itemName] = (qty, price);
                    }
                }
            }

            result.TotalRowsRead = totalRows;
            result.SkippedInvalidDateCount = skippedInvalidDate;
            result.SkippedZeroOrEmptyQtyCount = skippedZeroOrEmptyQty;
            result.DuplicateRowsCollapsedCount = duplicateCollapsed;

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var titleCache = new Dictionary<string, int?>();
            var unmatched = new HashSet<string>();
            int matchedCount = 0;
            int savedCount = 0;

            var metadataByItemId = await _metadataLookupService.GetForFacilityAsync(erpClient, user.FacilityId);
            var fallbackMetadataCache = new Dictionary<int, ItemMetadataDto?>();

            foreach (var dateEntry in rowsByDateWithCode)
            {
                var saleDate = dateEntry.Key;

                foreach (var itemEntry in dateEntry.Value)
                {
                    var pfaId = itemEntry.Key;
                    var (qty, price) = itemEntry.Value;
                    var itemName = displayNameByPfaId.TryGetValue(pfaId, out var nm) ? nm : "";

                    matchedCount++;

                    var metadata = await GetMetadataAsync(erpClient, pfaId, metadataByItemId, fallbackMetadataCache);

                    var existing = await _db.SalesActualEntries.FirstOrDefaultAsync(f =>
                        f.FacilityId == user.FacilityId &&
                        f.ItemId == pfaId &&
                        f.SaleDate == saleDate);

                    if (existing != null)
                    {
                        existing.QtySold = qty;
                        existing.Price = price;
                        existing.ItemName = itemName;
                        ApplyMetadata(existing, metadata);
                        existing.UpdatedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        var newEntry = new SalesActualEntry
                        {
                            FacilityId = user.FacilityId,
                            ItemId = pfaId,
                            ItemName = itemName,
                            SaleDate = saleDate,
                            QtySold = qty,
                            Price = price
                        };
                        ApplyMetadata(newEntry, metadata);
                        _db.SalesActualEntries.Add(newEntry);
                    }

                    savedCount++;
                }
            }

            foreach (var dateEntry in rowsByDateByName)
            {
                var saleDate = dateEntry.Key;

                foreach (var itemEntry in dateEntry.Value)
                {
                    var itemName = itemEntry.Key;
                    var (qty, price) = itemEntry.Value;

                    if (!titleCache.TryGetValue(itemName, out var pfaId))
                    {
                        pfaId = await ResolvePfaByTitleAsync(erpClient, itemName);
                        titleCache[itemName] = pfaId;
                    }

                    if (pfaId == null)
                    {
                        unmatched.Add(itemName);
                        continue;
                    }

                    matchedCount++;

                    var metadata = await GetMetadataAsync(erpClient, pfaId.Value, metadataByItemId, fallbackMetadataCache);

                    var existing = await _db.SalesActualEntries.FirstOrDefaultAsync(f =>
                        f.FacilityId == user.FacilityId &&
                        f.ItemId == pfaId.Value &&
                        f.SaleDate == saleDate);

                    if (existing != null)
                    {
                        existing.QtySold = qty;
                        existing.Price = price;
                        existing.ItemName = itemName;
                        ApplyMetadata(existing, metadata);
                        existing.UpdatedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        var newEntry = new SalesActualEntry
                        {
                            FacilityId = user.FacilityId,
                            ItemId = pfaId.Value,
                            ItemName = itemName,
                            SaleDate = saleDate,
                            QtySold = qty,
                            Price = price
                        };
                        ApplyMetadata(newEntry, metadata);
                        _db.SalesActualEntries.Add(newEntry);
                    }

                    savedCount++;
                }
            }

            await _db.SaveChangesAsync();

            var allDates = rowsByDateWithCode.Keys.Union(rowsByDateByName.Keys).Distinct();

            result.Success = true;
            result.MatchedItemsCount = matchedCount;
            result.SavedEntriesCount = savedCount;
            result.UnmatchedItemNames = unmatched.ToList();
            result.ImportedDates = allDates.Select(d => d.ToString("yyyy-MM-dd")).OrderBy(x => x).ToList();

            var msgParts = new List<string>();
            msgParts.Add(savedCount.ToString() + " ردیف با موفقیت ذخیره شد.");
            if (skippedInvalidDate > 0) msgParts.Add(skippedInvalidDate.ToString() + " ردیف تاریخ نامعتبر داشت و رد شد.");
            if (skippedZeroOrEmptyQty > 0) msgParts.Add(skippedZeroOrEmptyQty.ToString() + " ردیف مقدار صفر/خالی داشت و رد شد.");
            if (duplicateCollapsed > 0) msgParts.Add(duplicateCollapsed.ToString() + " ردیف تکراری (همان کالا/تاریخ) با هم جمع شد.");
            if (unmatched.Count > 0) msgParts.Add(unmatched.Count.ToString() + " کالا در ERP پیدا نشد.");

            result.Message = string.Join(" ", msgParts);

            return result;
        }

        internal static void ApplyMetadata(SalesActualEntry entry, ItemMetadataDto? metadata)
        {
            if (metadata == null) return;

            entry.UnitId = metadata.UnitId;
            entry.UnitTitle = metadata.UnitTitle;
            entry.CategoryId = metadata.CategoryId;
            entry.CategoryTitle = metadata.CategoryTitle;
            entry.ProductId = metadata.ProductId;
            entry.ProductTitle = metadata.ProductTitle;
        }

        /// <summary>
        /// اول از دیکشنری inventory-items (که categoryTitle هم دارد) نگاه می‌کند؛ اگر کالا آنجا نبود
        /// (چون محصول نهایی فروخته‌شده معمولاً کالای انباری نیست)، یک‌بار fallback به
        /// product-feature-applicabilities/{id} می‌زند که فقط unit/product می‌دهد، نه categoryTitle.
        /// </summary>
        internal static async Task<ItemMetadataDto?> GetMetadataAsync(
            IErpClient erpClient, int pfaId,
            Dictionary<int, ItemMetadataDto> primaryMetadata,
            Dictionary<int, ItemMetadataDto?> fallbackCache)
        {
            if (primaryMetadata.TryGetValue(pfaId, out var found))
            {
                return found;
            }

            if (fallbackCache.TryGetValue(pfaId, out var cached))
            {
                return cached;
            }

            ItemMetadataDto? result = null;

            try
            {
                var json = await erpClient.GetAsync("product-feature-applicabilities/" + pfaId.ToString());

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == JsonValueKind.Object)
                {
                    var dto = new ItemMetadataDto { ItemId = pfaId };
                    if (resultEl.TryGetProperty("unitId", out var unitIdProp)) dto.UnitId = unitIdProp.GetInt32();
                    if (resultEl.TryGetProperty("unitTitle", out var unitTitleProp)) dto.UnitTitle = unitTitleProp.GetString() ?? "";
                    if (resultEl.TryGetProperty("categoryId", out var catIdProp)) dto.CategoryId = catIdProp.GetInt32();
                    if (resultEl.TryGetProperty("productId", out var prodIdProp)) dto.ProductId = prodIdProp.GetInt32();
                    if (resultEl.TryGetProperty("productTitle", out var prodTitleProp)) dto.ProductTitle = prodTitleProp.GetString();
                    result = dto;
                }
            }
            catch
            {
                result = null;
            }

            fallbackCache[pfaId] = result;
            return result;
        }

        private static Task<int?> ResolvePfaByTitleAsync(IErpClient erpClient, string title)
            => PfaTitleResolver.ResolveByExactTitleAsync(erpClient, title);
    }
}
