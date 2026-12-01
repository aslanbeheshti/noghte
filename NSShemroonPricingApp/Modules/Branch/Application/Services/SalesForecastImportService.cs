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
    /// ایمپورت اکسل پیش‌بینی فروش (فرمت سپیدز).
    /// ستون‌های اصلی مورد انتظار: "تاریخ", "نام کالا", "پیش بینی فروش".
    /// ستون اختیاری جدید: "شناسه کالا (PFA)" — اگر برای یک ردیف پر شده باشد، مستقیم همان
    /// شناسه (بدون هیچ جست‌وجویی در ERP) استفاده می‌شود که ۱۰۰٪ مطمئن و سریع‌تر است.
    /// اگر این ستون برای ردیفی خالی بود (چون فایل خام سپیدز این ستون را ندارد)، مثل قبل
    /// از طریق جست‌وجوی نام در ERP تطبیق داده می‌شود (با تطبیق دقیق نام، نه نزدیک‌ترین گزینه).
    /// همه‌ی دلایل «رد شدن» هر ردیف (تاریخ نامعتبر، مقدار صفر، تکراری‌بودن، عدم تطبیق) به‌طور
    /// شفاف در نتیجه گزارش می‌شوند تا هیچ ردیفی بی‌دلیل «گم» نشود.
    /// </summary>
    public class SalesForecastImportService : ISalesForecastImportService
    {
        private readonly IErpClientFactory _erpClientFactory;
        private readonly BranchDbContext _db;

        public SalesForecastImportService(IErpClientFactory erpClientFactory, BranchDbContext db)
        {
            _erpClientFactory = erpClientFactory;
            _db = db;
        }

        /// <summary>
        /// تولید اکسل نمونه برای پیش‌بینی فروش. ستون‌ها دقیقاً همان‌هایی هستند که
        /// ImportAsync انتظار دارد (شناسه کالا (PFA)، نام کالا، تاریخ، پیش بینی فروش).
        /// ردیف‌ها از کالاهایی پر می‌شود که این شعبه قبلاً (در هر تاریخی) برایشان
        /// پیش‌بینی ثبت کرده — بدون نیاز به فراخوانی ERP.
        /// </summary>
        public async Task<byte[]> GenerateTemplateAsync(CurrentUserInfo user)
        {
            var entries = await _db.SalesForecastEntries
                .Where(f => f.FacilityId == user.FacilityId)
                .Select(f => new { f.ItemId, f.ItemName, f.UpdatedAt })
                .ToListAsync();

            var knownItems = entries
                .GroupBy(f => f.ItemId)
                .Select(g => g.OrderByDescending(x => x.UpdatedAt).First())
                .OrderBy(x => x.ItemName)
                .ToList();

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("SalesForecast");

            sheet.Cell(1, 1).Value = "شناسه کالا (PFA)";
            sheet.Cell(1, 2).Value = "نام کالا";
            sheet.Cell(1, 3).Value = "تاریخ";
            sheet.Cell(1, 4).Value = "پیش بینی فروش";

            int row = 2;

            if (knownItems.Count == 0)
            {
                sheet.Cell(row, 2).Value = "نام کالای نمونه";
                sheet.Cell(row, 3).Value = DateTime.Today;
                sheet.Cell(row, 4).Value = 0;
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

        public async Task<SalesForecastImportResultDto> ImportAsync(CurrentUserInfo user, Stream excelFileStream)
        {
            var result = new SalesForecastImportResultDto();

            using var workbook = new XLWorkbook(excelFileStream);

            IXLWorksheet? sheet = null;
            if (workbook.Worksheets.Contains("Sheet1"))
            {
                sheet = workbook.Worksheet("Sheet1");
            }
            else
            {
                sheet = workbook.Worksheets.First();
            }

            var headerRow = sheet.Row(1);
            int colDate = -1, colName = -1, colQty = -1, colPfaId = -1;

            for (int c = 1; c <= headerRow.LastCellUsed().Address.ColumnNumber; c++)
            {
                var headerText = headerRow.Cell(c).GetString().Trim();
                if (headerText == "تاریخ") colDate = c;
                if (headerText == "نام کالا") colName = c;
                if (headerText == "پیش بینی فروش") colQty = c;
                if (headerText == "شناسه کالا (PFA)") colPfaId = c;
            }

            if (colDate == -1 || colName == -1 || colQty == -1)
            {
                result.Success = false;
                result.Message = "ستون‌های مورد انتظار (تاریخ، نام کالا، پیش بینی فروش) پیدا نشد.";
                return result;
            }

            var rowsByDateWithCode = new Dictionary<DateOnly, Dictionary<int, decimal>>();
            var displayNameByPfaId = new Dictionary<int, string>();
            var rowsByDateByName = new Dictionary<DateOnly, Dictionary<string, decimal>>();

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

                DateOnly forecastDate;
                try
                {
                    var dt = dateCell.GetDateTime();
                    forecastDate = DateOnly.FromDateTime(dt);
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
                    if (!rowsByDateWithCode.TryGetValue(forecastDate, out var codeMap))
                    {
                        codeMap = new Dictionary<int, decimal>();
                        rowsByDateWithCode[forecastDate] = codeMap;
                    }

                    if (codeMap.ContainsKey(pfaIdFromExcel.Value))
                    {
                        codeMap[pfaIdFromExcel.Value] += qty;
                        duplicateCollapsed++;
                    }
                    else
                    {
                        codeMap[pfaIdFromExcel.Value] = qty;
                    }

                    displayNameByPfaId[pfaIdFromExcel.Value] = itemName;
                }
                else
                {
                    if (!rowsByDateByName.TryGetValue(forecastDate, out var nameMap))
                    {
                        nameMap = new Dictionary<string, decimal>();
                        rowsByDateByName[forecastDate] = nameMap;
                    }

                    if (nameMap.ContainsKey(itemName))
                    {
                        nameMap[itemName] += qty;
                        duplicateCollapsed++;
                    }
                    else
                    {
                        nameMap[itemName] = qty;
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

            foreach (var dateEntry in rowsByDateWithCode)
            {
                var forecastDate = dateEntry.Key;

                foreach (var itemEntry in dateEntry.Value)
                {
                    var pfaId = itemEntry.Key;
                    var qty = itemEntry.Value;
                    var itemName = displayNameByPfaId.TryGetValue(pfaId, out var nm) ? nm : "";

                    matchedCount++;

                    var existing = await _db.SalesForecastEntries.FirstOrDefaultAsync(f =>
                        f.FacilityId == user.FacilityId &&
                        f.ItemId == pfaId &&
                        f.ForecastDate == forecastDate);

                    if (existing != null)
                    {
                        existing.Quantity = qty;
                        existing.ItemName = itemName;
                        existing.UpdatedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        var newEntry = new SalesForecastEntry();
                        newEntry.FacilityId = user.FacilityId;
                        newEntry.ItemId = pfaId;
                        newEntry.ItemName = itemName;
                        newEntry.ForecastDate = forecastDate;
                        newEntry.Quantity = qty;
                        _db.SalesForecastEntries.Add(newEntry);
                    }

                    savedCount++;
                }
            }

            foreach (var dateEntry in rowsByDateByName)
            {
                var forecastDate = dateEntry.Key;

                foreach (var itemEntry in dateEntry.Value)
                {
                    var itemName = itemEntry.Key;
                    var qty = itemEntry.Value;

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

                    var existing = await _db.SalesForecastEntries.FirstOrDefaultAsync(f =>
                        f.FacilityId == user.FacilityId &&
                        f.ItemId == pfaId.Value &&
                        f.ForecastDate == forecastDate);

                    if (existing != null)
                    {
                        existing.Quantity = qty;
                        existing.ItemName = itemName;
                        existing.UpdatedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        var newEntry = new SalesForecastEntry();
                        newEntry.FacilityId = user.FacilityId;
                        newEntry.ItemId = pfaId.Value;
                        newEntry.ItemName = itemName;
                        newEntry.ForecastDate = forecastDate;
                        newEntry.Quantity = qty;
                        _db.SalesForecastEntries.Add(newEntry);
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

        private static Task<int?> ResolvePfaByTitleAsync(IErpClient erpClient, string title)
            => PfaTitleResolver.ResolveByExactTitleAsync(erpClient, title);
    }
}