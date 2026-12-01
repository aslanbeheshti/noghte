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
    /// تولید قالب اکسل Safety Stock (با لیست کامل موجودی زنده‌ی شعبه)
    /// و خواندن فایل پرشده برای ثبت گروهی.
    /// چون قالب شامل شناسه‌ی دقیق PFA است، ایمپورت نیازی به جست‌وجوی نام در ERP ندارد.
    /// </summary>
    public class SafetyStockExcelService : ISafetyStockExcelService
    {
        private readonly IErpClientFactory _erpClientFactory;
        private readonly BranchDbContext _db;

        public SafetyStockExcelService(IErpClientFactory erpClientFactory, BranchDbContext db)
        {
            _erpClientFactory = erpClientFactory;
            _db = db;
        }

        public async Task<byte[]> GenerateTemplateAsync(CurrentUserInfo user)
        {
            // همان لیست جدول صفحه‌ی MRP: همه‌ی صفحه‌های موجودی ERP + کالاهای Safety‌دار خارج از لیست ERP
            var items = (await new MrpService(_erpClientFactory, _db).GetItemsAsync(user)).Items;

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("SafetyStock");

            sheet.Cell(1, 1).Value = "شناسه کالا";
            sheet.Cell(1, 2).Value = "نام کالا";
            sheet.Cell(1, 3).Value = "واحد";
            sheet.Cell(1, 4).Value = "موجودی فعلی";
            sheet.Cell(1, 5).Value = "حداقل موجودی (Safety Stock)";

            int row = 2;

            sheet.Cell(1, 6).Value = "توضیح";

            foreach (var item in items)
            {
                sheet.Cell(row, 1).Value = item.ItemId;
                sheet.Cell(row, 2).Value = item.ItemName;
                sheet.Cell(row, 3).Value = item.UnitTitle;
                sheet.Cell(row, 4).Value = item.OnHandQty;
                if (item.SafetyStockQty.HasValue)
                {
                    sheet.Cell(row, 5).Value = item.SafetyStockQty.Value;
                }
                if (!item.InErp)
                {
                    sheet.Cell(row, 6).Value = "در انبار ERP نیست";
                }
                row++;
            }

            sheet.Row(1).Style.Font.Bold = true;
            sheet.RightToLeft = true;
            sheet.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        public async Task<SafetyStockImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream)
        {
            var result = new SafetyStockImportResultDto();

            using var workbook = new XLWorkbook(excelFileStream);
            var sheet = workbook.Worksheets.First();

            var headerRow = sheet.Row(1);
            int colItemId = -1, colItemName = -1, colMinQty = -1;

            for (int c = 1; c <= headerRow.LastCellUsed().Address.ColumnNumber; c++)
            {
                var headerText = headerRow.Cell(c).GetString().Trim();
                if (headerText == "شناسه کالا") colItemId = c;
                if (headerText == "نام کالا") colItemName = c;
                if (headerText.StartsWith("حداقل موجودی")) colMinQty = c;
            }

            if (colItemId == -1 || colMinQty == -1)
            {
                result.Success = false;
                result.Message = "ستون‌های مورد انتظار (شناسه کالا، حداقل موجودی) پیدا نشد.";
                return result;
            }

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
            int totalRows = 0;
            int savedCount = 0;
            var now = DateTime.UtcNow;

            // ردیف‌های فعلی شعبه یک‌جا خوانده می‌شوند (به‌جای FirstOrDefault برای هر سطر):
            // ردیف تکراری قدیمی → یکی منتخب و بقیه غیرفعال؛ کالای تکراری در خود فایل → همان یک ردیف به‌روز می‌شود، دو بار درج نمی‌شود
            var existingLookup = (await _db.SafetyStockItems
                .Where(s => s.FacilityId == user.FacilityId)
                .ToListAsync())
                .ToLookup(s => s.ItemId);
            var rowsByItem = new Dictionary<int, SafetyStockItem>();

            for (int r = 2; r <= lastRow; r++)
            {
                var idCell = sheet.Cell(r, colItemId);
                var qtyCell = sheet.Cell(r, colMinQty);

                if (idCell.IsEmpty() || qtyCell.IsEmpty()) continue;

                totalRows++;

                int itemId;
                decimal minQty;

                try
                {
                    itemId = (int)idCell.GetDouble();
                    minQty = (decimal)qtyCell.GetDouble();
                }
                catch
                {
                    continue;
                }

                if (minQty <= 0) continue;

                string itemName = colItemName != -1 ? sheet.Cell(r, colItemName).GetString().Trim() : "";

                if (!rowsByItem.TryGetValue(itemId, out var existing))
                {
                    existing = SafetyStockBulkSaver.PickCanonical(existingLookup[itemId], now);
                    if (existing != null) rowsByItem[itemId] = existing;
                }

                if (existing != null)
                {
                    existing.MinimumQty = minQty;
                    if (!string.IsNullOrEmpty(itemName)) existing.ItemName = itemName;
                    existing.IsActive = true;
                    existing.UpdatedAt = now;
                }
                else
                {
                    var newItem = new SafetyStockItem();
                    newItem.FacilityId = user.FacilityId;
                    newItem.ItemId = itemId;
                    newItem.ItemName = itemName;
                    newItem.MinimumQty = minQty;
                    newItem.IsActive = true;
                    _db.SafetyStockItems.Add(newItem);
                    rowsByItem[itemId] = newItem;
                }

                savedCount++;
            }

            try
            {
                await SafetyStockBulkSaver.SaveOrConflictAsync(_db);
            }
            catch (SafetyStockBulkSaver.ConcurrentSaveException ex)
            {
                result.Success = false;
                result.TotalRowsRead = totalRows;
                result.Message = ex.Message;
                return result;
            }

            result.Success = true;
            result.TotalRowsRead = totalRows;
            result.SavedCount = savedCount;
            result.Message = savedCount.ToString() + " قلم Safety Stock ذخیره شد.";

            return result;
        }
    }
}