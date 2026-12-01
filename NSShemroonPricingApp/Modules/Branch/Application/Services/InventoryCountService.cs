using System.Text.Json;
using System.Collections.Concurrent;
using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// مدیریت موجودی شمارش‌شده‌ی پیش‌نویس (قابل ذخیره‌ی چندباره)، تایید نهایی (ارسال واقعی به ERP)، و اکسل.
    /// </summary>
    public class InventoryCountService : IInventoryCountService
    {
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> FacilityCountLocks = new();
        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IInventoryCorrectionService _correctionService;

        public InventoryCountService(
            BranchDbContext db,
            IErpClientFactory erpClientFactory,
            IInventoryCorrectionService correctionService)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _correctionService = correctionService;
        }

        private IQueryable<int> ScopedItemIds(int facilityId, int maxClass)
        {
            if (maxClass is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(maxClass));
            return _db.InventoryCountClasses.Where(c => c.FacilityId == facilityId && c.CountClass <= maxClass)
                .Select(c => c.ItemId);
        }

        private IQueryable<InventoryCountEntry> Counts(int facilityId, DateOnly workingDate, int? maxClass)
        {
            var entries = _db.InventoryCountEntries.Where(c => c.FacilityId == facilityId && c.WorkingDate == workingDate);
            if (maxClass is not int scope) return entries;

            var ids = ScopedItemIds(facilityId, scope);
            return entries.Where(c => ids.Contains(c.ItemId));
        }

        public async Task<List<InventoryCountItemDto>> GetAsync(int facilityId, DateOnly workingDate, int? maxClass = null)
        {
            return await Counts(facilityId, workingDate, maxClass)
                .Select(c => new InventoryCountItemDto
                {
                    ItemId = c.ItemId,
                    ItemName = c.ItemName,
                    UnitId = c.UnitId,
                    CountedQty = c.CountedQty,
                    IsConfirmed = c.IsConfirmed
                })
                .ToListAsync();
        }

        public Task<int> SaveAsync(SaveInventoryCountRequest request, int? userId)
            => request.MaxClass.HasValue
                ? WithFacilityCountLockAsync(request.FacilityId, () => SaveCountsAsync(request, userId))
                : SaveCountsAsync(request, userId);

        private async Task<int> SaveCountsAsync(SaveInventoryCountRequest request, int? userId)
        {
            if (request.MaxClass is int scope)
            {
                var ids = await ScopedItemIds(request.FacilityId, scope).ToHashSetAsync();
                foreach (var item in request.Items)
                    if (!ids.Contains(item.ItemId)) throw new InventoryCountScopeException(item.ItemId);
            }

            int savedCount = 0;

            foreach (var item in request.Items)
            {
                var existing = await _db.InventoryCountEntries.FirstOrDefaultAsync(c =>
                    c.FacilityId == request.FacilityId &&
                    c.WorkingDate == request.WorkingDate &&
                    c.ItemId == item.ItemId);

                if (request.MaxClass.HasValue && existing?.IsConfirmed == true) continue;

                if (existing != null)
                {
                    existing.CountedQty = item.CountedQty;
                    existing.ItemName = item.ItemName;
                    existing.UnitId = item.UnitId;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    var newEntry = new InventoryCountEntry();
                    newEntry.FacilityId = request.FacilityId;
                    newEntry.WorkingDate = request.WorkingDate;
                    newEntry.ItemId = item.ItemId;
                    newEntry.ItemName = item.ItemName;
                    newEntry.UnitId = item.UnitId;
                    newEntry.CountedQty = item.CountedQty;
                    newEntry.CreatedByUserId = userId;
                    _db.InventoryCountEntries.Add(newEntry);
                }

                savedCount++;
            }

            await _db.SaveChangesAsync();
            return savedCount;
        }

        public Task<ConfirmInventoryCountResultDto> ConfirmAsync(CurrentUserInfo user, DateOnly workingDate,
            int? maxClass = null, IReadOnlyCollection<int>? expectedClassItemIds = null)
            => WithFacilityCountLockAsync(user.FacilityId, () => ConfirmPendingAsync(user, workingDate, maxClass, expectedClassItemIds));

        private static async Task<T> WithFacilityCountLockAsync<T>(int facilityId, Func<Task<T>> action)
        {
            var countLock = FacilityCountLocks.GetOrAdd(facilityId, static _ => new SemaphoreSlim(1, 1));
            await countLock.WaitAsync();
            try
            {
                return await action();
            }
            finally
            {
                countLock.Release();
            }
        }

        private async Task<ConfirmInventoryCountResultDto> ConfirmPendingAsync(CurrentUserInfo user, DateOnly workingDate,
            int? maxClass, IReadOnlyCollection<int>? expectedClassItemIds)
        {
            IQueryable<InventoryCountEntry> counts;
            if (maxClass is int scope && expectedClassItemIds != null)
            {
                var snapshotIds = await ScopedItemIds(user.FacilityId, scope).ToHashSetAsync();
                if (!snapshotIds.SetEquals(expectedClassItemIds)) throw new InventoryCountScopeChangedException();
                counts = Counts(user.FacilityId, workingDate, null).Where(c => snapshotIds.Contains(c.ItemId));
            }
            else
            {
                counts = Counts(user.FacilityId, workingDate, maxClass);
            }

            var entries = await counts.Where(c => !c.IsConfirmed).ToListAsync();

            if (entries.Count == 0)
            {
                var emptyResult = new ConfirmInventoryCountResultDto();
                emptyResult.Success = false;
                emptyResult.Message = "هیچ موجودی ثبت‌نشده‌ای برای تایید یافت نشد.";
                return emptyResult;
            }

            var correctionRequest = new RunInventoryCorrectionRequest();
            correctionRequest.WorkingDate = workingDate;
            correctionRequest.Items = entries.Select(e => new InventoryCorrectionItemDto
            {
                ItemId = e.ItemId,
                UnitId = e.UnitId,
                CountedQty = e.CountedQty
            }).ToList();

            var correctionResult = await _correctionService.RunAsync(user, correctionRequest);

            if (!correctionResult.Success)
            {
                var failResult = new ConfirmInventoryCountResultDto();
                failResult.Success = false;
                failResult.Message = correctionResult.Message;
                return failResult;
            }

            foreach (var entry in entries)
            {
                entry.IsConfirmed = true;
                entry.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync();

            var result = new ConfirmInventoryCountResultDto();
            result.Success = true;
            result.Message = "موجودی نهایی با موفقیت به ERP ارسال و تایید شد.";
            result.ConfirmedItemsCount = entries.Count;
            return result;
        }

        public async Task<byte[]> ExportExcelAsync(CurrentUserInfo user, DateOnly workingDate, int? maxClass = null)
        {
            var ids = maxClass is int scope ? await ScopedItemIds(user.FacilityId, scope).ToHashSetAsync() : null;
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            // همه‌ی صفحه‌ها (قبلاً یک درخواست بدون PageSize = فقط صفحه‌ی پیش‌فرض ERP)
            var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erpClient, user.FacilityId);
            var rows = read.Rows;

            var existingCounts = await _db.InventoryCountEntries
                .Where(c => c.FacilityId == user.FacilityId && c.WorkingDate == workingDate)
                .ToDictionaryAsync(c => c.ItemId, c => c.CountedQty);

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("InventoryCount");

            sheet.Cell(1, 1).Value = "شناسه کالا";
            sheet.Cell(1, 2).Value = "نام کالا";
            sheet.Cell(1, 3).Value = "شناسه واحد";
            sheet.Cell(1, 4).Value = "عنوان واحد";
            sheet.Cell(1, 5).Value = "موجودی سیستمی";
            sheet.Cell(1, 6).Value = "موجودی شمارش‌شده";

            int row = 2;

            foreach (var el in rows)
            {
                int itemId = 0;
                string itemName = "";
                int unitId = 0;
                string unitTitle = "";
                decimal onHandQty = 0;

                if (el.TryGetProperty("productFeatureApplicabilityId", out var idProp)) itemId = idProp.GetInt32();
                if (ids != null && !ids.Contains(itemId)) continue;
                if (el.TryGetProperty("productTitle", out var nameProp)) itemName = nameProp.GetString() ?? "";
                if (el.TryGetProperty("unitId", out var unitProp)) unitId = unitProp.GetInt32();
                if (el.TryGetProperty("unitTitle", out var unitTitleProp)) unitTitle = unitTitleProp.GetString() ?? "";
                if (el.TryGetProperty("onHandQty", out var qtyProp)) onHandQty = qtyProp.GetDecimal();

                sheet.Cell(row, 1).Value = itemId;
                sheet.Cell(row, 2).Value = itemName;
                sheet.Cell(row, 3).Value = unitId;
                sheet.Cell(row, 4).Value = unitTitle;
                sheet.Cell(row, 5).Value = onHandQty;

                if (existingCounts.TryGetValue(itemId, out var counted))
                {
                    sheet.Cell(row, 6).Value = counted;
                }

                row++;
            }

            sheet.Columns().AdjustToContents();
            BranchInventoryReader.AddIncompleteWarningSheet(workbook, read);

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        public Task<InventoryCountImportResultDto> ImportExcelAsync(int facilityId, DateOnly workingDate, int? userId, Stream excelFileStream, int? maxClass = null)
            => maxClass.HasValue
                ? WithFacilityCountLockAsync(facilityId, () => ImportExcelCountsAsync(facilityId, workingDate, userId, excelFileStream, maxClass))
                : ImportExcelCountsAsync(facilityId, workingDate, userId, excelFileStream, maxClass);

        private async Task<InventoryCountImportResultDto> ImportExcelCountsAsync(int facilityId, DateOnly workingDate, int? userId, Stream excelFileStream, int? maxClass)
        {
            var result = new InventoryCountImportResultDto();

            using var workbook = new XLWorkbook(excelFileStream);
            var sheet = workbook.Worksheets.First();

            var headerRow = sheet.Row(1);
            int colItemId = -1, colItemName = -1, colUnitId = -1, colCountedQty = -1;

            var lastColumn = headerRow.LastCellUsed()?.Address.ColumnNumber ?? 0;
            for (int c = 1; c <= lastColumn; c++)
            {
                var headerText = headerRow.Cell(c).GetString().Trim();
                if (headerText == "شناسه کالا") colItemId = c;
                if (headerText == "نام کالا") colItemName = c;
                if (headerText == "شناسه واحد") colUnitId = c;
                if (headerText.StartsWith("موجودی شمارش‌شده")) colCountedQty = c;
            }

            if (colItemId == -1 || colCountedQty == -1)
            {
                result.Success = false;
                result.Message = "ستون‌های مورد انتظار (شناسه کالا، موجودی شمارش‌شده) پیدا نشد.";
                return result;
            }

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
            int totalRows = 0;
            var items = new List<InventoryCountItemInputDto>();

            for (int r = 2; r <= lastRow; r++)
            {
                var idCell = sheet.Cell(r, colItemId);
                var qtyCell = sheet.Cell(r, colCountedQty);

                if (idCell.IsEmpty() || qtyCell.IsEmpty()) continue;

                totalRows++;

                int itemId;
                decimal countedQty;

                try
                {
                    itemId = (int)idCell.GetDouble();
                    countedQty = (decimal)qtyCell.GetDouble();
                }
                catch
                {
                    continue;
                }

                string itemName = colItemName != -1 ? sheet.Cell(r, colItemName).GetString().Trim() : "";
                int unitId = 0;
                if (colUnitId != -1 && !sheet.Cell(r, colUnitId).IsEmpty())
                {
                    try { unitId = (int)sheet.Cell(r, colUnitId).GetDouble(); } catch { unitId = 0; }
                }

                items.Add(new InventoryCountItemInputDto { ItemId = itemId, ItemName = itemName, UnitId = unitId, CountedQty = countedQty });
            }

            result.TotalRowsRead = totalRows;
            if (maxClass is int scope)
            {
                var ids = await ScopedItemIds(facilityId, scope).ToHashSetAsync();
                var outsideScope = items.FirstOrDefault(item => !ids.Contains(item.ItemId));
                if (outsideScope != null)
                {
                    result.Message = new InventoryCountScopeException(outsideScope.ItemId).Message;
                    return result;
                }
            }

            var itemIds = items.Select(item => item.ItemId).Distinct().ToList();
            var existingEntries = await Counts(facilityId, workingDate, null).Where(c => itemIds.Contains(c.ItemId))
                .ToDictionaryAsync(c => c.ItemId);

            var savedItemIds = new HashSet<int>();
            int savedCount = 0;
            foreach (var item in items)
            {
                existingEntries.TryGetValue(item.ItemId, out var existing);
                if (maxClass.HasValue && existing?.IsConfirmed == true) continue;

                if (existing != null)
                {
                    existing.CountedQty = item.CountedQty;
                    if (!string.IsNullOrEmpty(item.ItemName)) existing.ItemName = item.ItemName;
                    if (item.UnitId > 0) existing.UnitId = item.UnitId;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    var newEntry = new InventoryCountEntry();
                    newEntry.FacilityId = facilityId;
                    newEntry.WorkingDate = workingDate;
                    newEntry.ItemId = item.ItemId;
                    newEntry.ItemName = item.ItemName;
                    newEntry.UnitId = item.UnitId;
                    newEntry.CountedQty = item.CountedQty;
                    newEntry.CreatedByUserId = userId;
                    _db.InventoryCountEntries.Add(newEntry);
                    existingEntries.Add(item.ItemId, newEntry);
                }

                savedItemIds.Add(item.ItemId);
                savedCount++;
            }

            await _db.SaveChangesAsync();

            result.Success = true;
            result.SavedCount = savedCount;
            result.SavedItemIds = savedItemIds.Order().ToList();
            result.Message = savedCount.ToString() + " ردیف ذخیره شد.";

            return result;
        }
    }
}
