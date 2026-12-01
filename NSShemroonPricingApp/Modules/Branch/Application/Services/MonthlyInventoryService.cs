using System.Text.Json;
using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    public class MonthlyInventoryService : IMonthlyInventoryService
    {
        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;

        private const int AdjustmentStatusRejected = 3;

        public MonthlyInventoryService(BranchDbContext db, IErpClientFactory erpClientFactory)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
        }

        public async Task<List<MonthlyCountItemDto>> GetAsync(int facilityId, DateOnly workingDate)
        {
            return await _db.MonthlyCountEntries
                .Where(c => c.FacilityId == facilityId && c.WorkingDate == workingDate)
                .Select(c => new MonthlyCountItemDto
                {
                    ItemId = c.ItemId,
                    ItemName = c.ItemName,
                    UnitId = c.UnitId,
                    CountedQty = c.CountedQty,
                    IsConfirmed = c.IsConfirmed
                })
                .ToListAsync();
        }

        public async Task<int> SaveAsync(SaveMonthlyCountRequest request, int? userId)
        {
            int savedCount = 0;

            foreach (var item in request.Items)
            {
                var existing = await _db.MonthlyCountEntries.FirstOrDefaultAsync(c =>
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
                    var newEntry = new MonthlyCountEntry();
                    newEntry.FacilityId = request.FacilityId;
                    newEntry.WorkingDate = request.WorkingDate;
                    newEntry.ItemId = item.ItemId;
                    newEntry.ItemName = item.ItemName;
                    newEntry.UnitId = item.UnitId;
                    newEntry.CountedQty = item.CountedQty;
                    newEntry.CreatedByUserId = userId;
                    _db.MonthlyCountEntries.Add(newEntry);
                }

                savedCount++;
            }

            await _db.SaveChangesAsync();
            return savedCount;
        }

        public async Task<List<MonthlyConfirmationLogDto>> GetConfirmationHistoryAsync(int facilityId, DateOnly workingDate)
        {
            return await _db.MonthlyConfirmationLogs
                .Where(l => l.FacilityId == facilityId && l.WorkingDate == workingDate)
                .OrderByDescending(l => l.ConfirmedAt)
                .Select(l => new MonthlyConfirmationLogDto
                {
                    ReferenceNo = l.ReferenceNo,
                    ItemCount = l.ItemCount,
                    ConfirmedAt = l.ConfirmedAt
                })
                .ToListAsync();
        }

        public async Task<ConfirmMonthlyCountResultDto> ConfirmAsync(CurrentUserInfo user, DateOnly workingDate)
        {
            var entries = await _db.MonthlyCountEntries
                .Where(c => c.FacilityId == user.FacilityId && c.WorkingDate == workingDate)
                .ToListAsync();

            if (entries.Count == 0)
            {
                var emptyResult = new ConfirmMonthlyCountResultDto();
                emptyResult.Success = false;
                emptyResult.Message = "هیچ شمارشی برای این تاریخ ثبت نشده است.";
                return emptyResult;
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            var lastLog = await _db.MonthlyConfirmationLogs
                .Where(l => l.FacilityId == user.FacilityId && l.WorkingDate == workingDate)
                .OrderByDescending(l => l.ConfirmedAt)
                .FirstOrDefaultAsync();

            if (lastLog != null && !string.IsNullOrEmpty(lastLog.ReferenceNo))
            {
                var currentStatus = await GetAdjustmentStatusAsync(erpClient, lastLog.ReferenceNo);

                if (currentStatus.found && currentStatus.status != AdjustmentStatusRejected)
                {
                    var blockedResult = new ConfirmMonthlyCountResultDto();
                    blockedResult.Success = false;
                    blockedResult.Message = "سند قبلی (" + lastLog.ReferenceNo + ") هنوز در وضعیت «" +
                        (currentStatus.statusName ?? "نامشخص") +
                        "» است. برای ارسال دوباره، ابتدا باید آن سند را در خود ERP «رد» (باطل) کنید.";
                    blockedResult.ReferenceNo = lastLog.ReferenceNo;
                    return blockedResult;
                }
            }

            var itemsList = new List<object>();
            foreach (var entry in entries)
            {
                var itemObj = new
                {
                    productFeatureApplicabilityId = entry.ItemId,
                    unitId = entry.UnitId,
                    qty = entry.CountedQty
                };
                itemsList.Add(itemObj);
            }

            var dateString = workingDate.ToString("yyyy-MM-dd") + "T00:00:00";

            var body = new
            {
                facilityId = user.FacilityId,
                date = dateString,
                autoAccept = false,
                description = "انبارگردانی ماهانه",
                items = itemsList
            };

            string responseJson;
            try
            {
                responseJson = await erpClient.PostAsync("adjustments", body);
            }
            catch (Infrastructure.ErpClient.ErpException ex)
            {
                var failResult = new ConfirmMonthlyCountResultDto();
                failResult.Success = false;
                failResult.Message = "ارسال به ERP ناموفق بود: " + ex.Message;
                return failResult;
            }

            var (succeeded, referenceNo, errorMessage) = ParseAdjustmentResponse(responseJson);

            if (!succeeded)
            {
                var failResult = new ConfirmMonthlyCountResultDto();
                failResult.Success = false;
                failResult.Message = "ERP این سند را رد کرد: " + (errorMessage ?? "دلیل نامشخص.");
                return failResult;
            }

            foreach (var entry in entries)
            {
                entry.IsConfirmed = true;
                entry.UpdatedAt = DateTime.UtcNow;
            }

            var logEntry = new MonthlyConfirmationLog();
            logEntry.FacilityId = user.FacilityId;
            logEntry.WorkingDate = workingDate;
            logEntry.ReferenceNo = referenceNo ?? "";
            logEntry.ItemCount = entries.Count;
            logEntry.ConfirmedByUserId = user.UserId;
            _db.MonthlyConfirmationLogs.Add(logEntry);

            await _db.SaveChangesAsync();

            var result = new ConfirmMonthlyCountResultDto();
            result.Success = true;
            result.Message = "سند انبارگردانی (موقت) با موفقیت ثبت شد. نیاز به تایید نهایی دستی در ERP دارد.";
            result.ReferenceNo = referenceNo;
            result.ConfirmedItemsCount = entries.Count;
            return result;
        }

        private static async Task<(bool found, int status, string? statusName)> GetAdjustmentStatusAsync(IErpClient erpClient, string referenceNo)
        {
            try
            {
                var encoded = Uri.EscapeDataString(referenceNo);
                var json = await erpClient.GetAsync("adjustments?ReferenceNo=" + encoded);

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object) return (false, 0, null);
                if (!root.TryGetProperty("result", out var resultEl) || resultEl.ValueKind != JsonValueKind.Object) return (false, 0, null);
                if (!resultEl.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array || itemsEl.GetArrayLength() == 0)
                {
                    return (false, 0, null);
                }

                var firstItem = itemsEl[0];
                int status = 0;
                string? statusName = null;

                if (firstItem.TryGetProperty("status", out var statusProp) && statusProp.ValueKind == JsonValueKind.Number)
                {
                    status = statusProp.GetInt32();
                }
                if (firstItem.TryGetProperty("statusName", out var statusNameProp) && statusNameProp.ValueKind == JsonValueKind.String)
                {
                    statusName = statusNameProp.GetString();
                }

                return (true, status, statusName);
            }
            catch
            {
                return (false, 0, null);
            }
        }

        public async Task<byte[]> ExportExcelAsync(CurrentUserInfo user, DateOnly workingDate)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            // همه‌ی صفحه‌ها (قبلاً فقط صفحه‌ی اول ۲۰۰۰تایی)
            var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erpClient, user.FacilityId);
            var rows = read.Rows;

            var existingCounts = await _db.MonthlyCountEntries
                .Where(c => c.FacilityId == user.FacilityId && c.WorkingDate == workingDate)
                .ToDictionaryAsync(c => c.ItemId, c => c.CountedQty);

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("MonthlyCount");

            sheet.Cell(1, 1).Value = "شناسه کالا";
            sheet.Cell(1, 2).Value = "نام کالا";
            sheet.Cell(1, 3).Value = "شناسه واحد";
            sheet.Cell(1, 4).Value = "عنوان واحد";
            sheet.Cell(1, 5).Value = "موجودی شمارش‌شده";

            int row = 2;

            foreach (var el in rows)
            {
                int itemId = 0;
                string itemName = "";
                int unitId = 0;
                string unitTitle = "";

                if (el.TryGetProperty("productFeatureApplicabilityId", out var idProp)) itemId = idProp.GetInt32();
                if (el.TryGetProperty("productTitle", out var nameProp)) itemName = nameProp.GetString() ?? "";
                if (el.TryGetProperty("unitId", out var unitProp)) unitId = unitProp.GetInt32();
                if (el.TryGetProperty("unitTitle", out var unitTitleProp)) unitTitle = unitTitleProp.GetString() ?? "";

                sheet.Cell(row, 1).Value = itemId;
                sheet.Cell(row, 2).Value = itemName;
                sheet.Cell(row, 3).Value = unitId;
                sheet.Cell(row, 4).Value = unitTitle;

                if (existingCounts.TryGetValue(itemId, out var counted))
                {
                    sheet.Cell(row, 5).Value = counted;
                }

                row++;
            }

            sheet.Columns().AdjustToContents();
            BranchInventoryReader.AddIncompleteWarningSheet(workbook, read);

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        public async Task<MonthlyCountImportResultDto> ImportExcelAsync(int facilityId, DateOnly workingDate, int? userId, Stream excelFileStream)
        {
            var result = new MonthlyCountImportResultDto();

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

                var existing = await _db.MonthlyCountEntries.FirstOrDefaultAsync(c =>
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
                    var newEntry = new MonthlyCountEntry();
                    newEntry.FacilityId = facilityId;
                    newEntry.WorkingDate = workingDate;
                    newEntry.ItemId = itemId;
                    newEntry.ItemName = itemName;
                    newEntry.UnitId = unitId;
                    newEntry.CountedQty = countedQty;
                    newEntry.CreatedByUserId = userId;
                    _db.MonthlyCountEntries.Add(newEntry);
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

        private static (bool succeeded, string? referenceNo, string? errorMessage) ParseAdjustmentResponse(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    return (false, null, "پاسخ ERP قابل تشخیص نبود.");
                }

                bool succeeded = false;
                if (root.TryGetProperty("succeeded", out var succeededProp) && succeededProp.ValueKind == JsonValueKind.True)
                {
                    succeeded = true;
                }

                string? referenceNo = null;
                if (root.TryGetProperty("result", out var resultEl) && resultEl.ValueKind == JsonValueKind.String)
                {
                    referenceNo = resultEl.GetString();
                }

                string? errorMessage = null;
                if (root.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.Object)
                {
                    if (errorEl.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String)
                    {
                        errorMessage = msgProp.GetString();
                    }
                }

                return (succeeded, referenceNo, errorMessage);
            }
            catch
            {
                return (false, null, "پاسخ ERP قابل تجزیه نبود.");
            }
        }
    }
}