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
    /// مدیریت موجودی شمارش‌شده‌ی پیش‌نویس (قابل ذخیره‌ی چندباره)، تایید نهایی (ارسال واقعی به ERP)، و اکسل.
    /// </summary>
    public class InventoryCountService : IInventoryCountService
    {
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

        public async Task<List<InventoryCountItemDto>> GetAsync(int facilityId, DateOnly workingDate)
        {
            return await _db.InventoryCountEntries
                .Where(c => c.FacilityId == facilityId && c.WorkingDate == workingDate)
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

        public async Task<int> SaveAsync(SaveInventoryCountRequest request, int? userId)
        {
            int savedCount = 0;

            foreach (var item in request.Items)
            {
                var existing = await _db.InventoryCountEntries.FirstOrDefaultAsync(c =>
                    c.FacilityId == request.FacilityId &&
                    c.WorkingDate == request.WorkingDate &&
                    c.ItemId == item.ItemId);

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

        public async Task<ConfirmInventoryCountResultDto> ConfirmAsync(CurrentUserInfo user, DateOnly workingDate)
        {
            var entries = await _db.InventoryCountEntries
                .Where(c => c.FacilityId == user.FacilityId && c.WorkingDate == workingDate && !c.IsConfirmed)
                .ToListAsync();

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

        public async Task<byte[]> ExportExcelAsync(CurrentUserInfo user, DateOnly workingDate)
        {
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

        public async Task<InventoryCountImportResultDto> ImportExcelAsync(int facilityId, DateOnly workingDate, int? userId, Stream excelFileStream)
        {
            var result = new InventoryCountImportResultDto();

            using var workbook = new XLWorkbook(excelFileStream);
            var sheet = workbook.Worksheets.First();

            var headerRow = sheet.Row(1);
            int colItemId = -1, colItemName = -1, colUnitId = -1, colCountedQty = -1;

            for (int c = 1; c <= headerRow.LastCellUsed().Address.ColumnNumber; c++)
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

            var lastRow = sheet.LastRowUsed().RowNumber();
            int totalRows = 0;
            int savedCount = 0;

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

                var existing = await _db.InventoryCountEntries.FirstOrDefaultAsync(c =>
                    c.FacilityId == facilityId && c.WorkingDate == workingDate && c.ItemId == itemId);

                if (existing != null)
                {
                    existing.CountedQty = countedQty;
                    if (!string.IsNullOrEmpty(itemName)) existing.ItemName = itemName;
                    if (unitId > 0) existing.UnitId = unitId;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    var newEntry = new InventoryCountEntry();
                    newEntry.FacilityId = facilityId;
                    newEntry.WorkingDate = workingDate;
                    newEntry.ItemId = itemId;
                    newEntry.ItemName = itemName;
                    newEntry.UnitId = unitId;
                    newEntry.CountedQty = countedQty;
                    newEntry.CreatedByUserId = userId;
                    _db.InventoryCountEntries.Add(newEntry);
                }

                savedCount++;
            }

            await _db.SaveChangesAsync();

            result.Success = true;
            result.TotalRowsRead = totalRows;
            result.SavedCount = savedCount;
            result.Message = savedCount.ToString() + " ردیف ذخیره شد.";

            return result;
        }
    }
}