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
    /// مرحله۲ ماژول «محاسبات فروش»: کاردکس روزانه.
    /// «موجودی ابتدا» هرگز اینجا محاسبه نمی‌شود — فقط سرویس snapshot شبانه آن را پر می‌کند.
    /// </summary>
    public class DailyLedgerService : IDailyLedgerService
    {
        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly ISalesConsumptionCalculationService _consumptionService;
        private readonly IDayClosureService _dayClosureService;
        private readonly IItemMetadataLookupService _metadataLookupService;
        private readonly ILogger<DailyLedgerService>? _logger;

        public DailyLedgerService(
            BranchDbContext db,
            IErpClientFactory erpClientFactory,
            ISalesConsumptionCalculationService consumptionService,
            IDayClosureService dayClosureService,
            IItemMetadataLookupService metadataLookupService,
            ILogger<DailyLedgerService>? logger = null)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _consumptionService = consumptionService;
            _dayClosureService = dayClosureService;
            _metadataLookupService = metadataLookupService;
            _logger = logger;
        }

        public async Task<DailyLedgerRunResultDto> RunAsync(CurrentUserInfo user, DateOnly date)
        {
            if (await _dayClosureService.IsClosedAsync(user.FacilityId, date))
            {
                return new DailyLedgerRunResultDto
                {
                    Success = false,
                    Message = "این روز بسته شده — برای محاسبه‌ی دوباره، ابتدا باید توسط ادمین کل باز شود."
                };
            }

            await _consumptionService.RunAsync(user, date);

            var warnings = new List<string>();
            var facilityId = user.FacilityId;

            var consumptionRows = await _db.SalesConsumptionEntries
                .Where(c => c.FacilityId == facilityId && c.ConsumptionDate == date)
                .ToListAsync();

            var priorDayRows = await _db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate == date.AddDays(-1))
                .ToListAsync();

            var todayRows = await _db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate == date)
                .ToListAsync();
            var todayRowsByItem = todayRows.ToDictionary(r => r.ItemId);

            var itemIds = new HashSet<int>();
            foreach (var c in consumptionRows) itemIds.Add(c.ItemId);
            foreach (var p in priorDayRows) itemIds.Add(p.ItemId);
            foreach (var t in todayRows) itemIds.Add(t.ItemId);

            if (itemIds.Count == 0)
            {
                return new DailyLedgerRunResultDto
                {
                    Success = true,
                    Message = "هیچ کالایی برای محاسبه‌ی کاردکس این روز پیدا نشد.",
                    ItemCount = 0
                };
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            Dictionary<int, (decimal Qty, string Name)> receiptsByItem;
            Dictionary<int, (decimal Qty, string Name)> issuancesByItem;
            try
            {
                receiptsByItem = await GetReceiptsSumByItemAsync(erpClient, facilityId, date);
                issuancesByItem = await GetIssuancesSumByItemAsync(erpClient, facilityId, date);
            }
            catch (Exception ex) when (ex is ErpIncompleteListException || ex is JsonException)
            {
                // رسید/حواله‌ی ناقص = دریافتی/حواله‌ی کمتر از واقعی؛ کاردکس این روز/شعبه ذخیره نمی‌شود
                var reason = ex is JsonException ? "پاسخ ERP برای رسید/حواله قابل خواندن نبود." : ex.Message;
                _logger?.LogError(ex,
                    "کاردکس روزانه‌ی شعبه {FacilityId} برای {Date} ذخیره نشد: فهرست رسید/حواله‌ی ERP کامل خوانده نشد ({Reason})",
                    facilityId, date.ToString("yyyy-MM-dd"), reason);
                return new DailyLedgerRunResultDto
                {
                    Success = false,
                    Message = "کاردکس این روز ذخیره نشد: فهرست رسید/حواله‌ها از ERP کامل خوانده نشد (" + reason + "). کمی بعد دوباره تلاش کنید."
                };
            }
            var consumptionByItem = consumptionRows.ToDictionary(c => c.ItemId, c => c);
            var (metadataByItemId, metadataComplete) = await _metadataLookupService.GetForFacilityWithStatusAsync(erpClient, facilityId);
            if (!metadataComplete)
            {
                // متادیتا فقط عنوان/دسته را پر می‌کند (نه مقدارها)؛ ذخیره ادامه دارد ولی هشدار داده می‌شود
                warnings.Add("متادیتای کالاها: " + ErpPagedReader.IncompleteWarning);
            }

            foreach (var itemId in itemIds)
            {
                todayRowsByItem.TryGetValue(itemId, out var row);

                if (row == null)
                {
                    row = new DailyInventoryLedgerEntry
                    {
                        FacilityId = facilityId,
                        ItemId = itemId,
                        LedgerDate = date,
                        OpeningQty = 0
                    };
                    _db.DailyInventoryLedgerEntries.Add(row);
                    warnings.Add("موجودی ابتدای روز برای کالای " + itemId.ToString() + " هنوز از snapshot شبانه ثبت نشده؛ موقتاً صفر در نظر گرفته شد.");
                }

                metadataByItemId.TryGetValue(itemId, out var metadata);
                if (metadata != null)
                {
                    row.UnitTitle = metadata.UnitTitle;
                    row.CategoryId = metadata.CategoryId;
                    row.CategoryTitle = metadata.CategoryTitle;
                    row.ProductId = metadata.ProductId;
                    row.ProductTitle = metadata.ProductTitle;
                }

                if (consumptionByItem.TryGetValue(itemId, out var consumptionEntry))
                {
                    row.ItemName = consumptionEntry.ItemName;
                    row.UnitId = consumptionEntry.UnitId;
                    row.ConsumptionQty = consumptionEntry.ConsumedQty;
                    if (string.IsNullOrEmpty(row.UnitTitle)) row.UnitTitle = consumptionEntry.UnitTitle;
                    if (row.CategoryId == null) { row.CategoryId = consumptionEntry.CategoryId; row.CategoryTitle = consumptionEntry.CategoryTitle; }
                    if (row.ProductId == null) { row.ProductId = consumptionEntry.ProductId; row.ProductTitle = consumptionEntry.ProductTitle; }
                }
                else
                {
                    row.ConsumptionQty = 0;
                }

                row.ReceiptsQty = receiptsByItem.TryGetValue(itemId, out var receiptQty) ? receiptQty.Qty : 0;
                if (string.IsNullOrEmpty(row.ItemName) && receiptsByItem.TryGetValue(itemId, out var recv)) row.ItemName = recv.Name;

                row.IssuancesQty = issuancesByItem.TryGetValue(itemId, out var issuanceQty) ? issuanceQty.Qty : 0;
                if (string.IsNullOrEmpty(row.ItemName) && issuancesByItem.TryGetValue(itemId, out var iss)) row.ItemName = iss.Name;

                // اقلام کم‌تحرک که آن روز نه مصرف، نه رسید، نه حواله‌ای داشتن: تنها منبع باقی‌مانده برای اسم، متادیتای ERP است
                if (string.IsNullOrEmpty(row.ItemName) && metadata != null && !string.IsNullOrEmpty(metadata.ProductTitle))
                {
                    row.ItemName = metadata.ProductTitle;
                }

                row.ClosingQty = row.OpeningQty + row.ReceiptsQty - row.ConsumptionQty - row.IssuancesQty;
                row.CalculatedAt = DateTime.UtcNow;
                row.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync();

            return new DailyLedgerRunResultDto
            {
                Success = true,
                Message = "کاردکس " + itemIds.Count.ToString() + " قلم کالا محاسبه شد.",
                ItemCount = itemIds.Count,
                Warnings = warnings
            };
        }

        public async Task<List<DailyLedgerRowDto>> GetDayAsync(int facilityId, DateOnly date)
        {
            return await _db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate == date)
                .OrderBy(l => l.ItemName)
                .Select(l => new DailyLedgerRowDto
                {
                    ItemId = l.ItemId,
                    ItemName = l.ItemName,
                    UnitId = l.UnitId,
                    UnitTitle = l.UnitTitle,
                    CategoryTitle = l.CategoryTitle,
                    ProductTitle = l.ProductTitle,
                    OpeningQty = l.OpeningQty,
                    ReceiptsQty = l.ReceiptsQty,
                    ConsumptionQty = l.ConsumptionQty,
                    IssuancesQty = l.IssuancesQty,
                    ClosingQty = l.ClosingQty,
                    ActualClosingQty = l.ActualClosingQty,
                    // انحراف همیشه لحظه‌ای از پایان‌واقعی و پایان‌محاسبه‌شده‌ی فعلی مشتق می‌شود، نه از ستون ذخیره‌شده —
                    // چون بعد از یک reconcile، اجرای دوباره‌ی «محاسبه» فقط ClosingQty را عوض می‌کند و اگر VarianceQty
                    // ذخیره‌شده دست‌نخورده بماند، با هم ناسازگار و گمراه‌کننده می‌شوند
                    VarianceQty = l.ActualClosingQty.HasValue ? l.ActualClosingQty.Value - l.ClosingQty : (decimal?)null
                })
                .ToListAsync();
        }

        public async Task<DailyLedgerPeriodResultDto> GetPeriodAsync(int facilityId, string facilityName, DateOnly from, DateOnly to)
        {
            var rows = await _db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate >= from && l.LedgerDate <= to)
                .ToListAsync();

            var result = new DailyLedgerPeriodResultDto { FacilityId = facilityId, FacilityName = facilityName, From = from, To = to };

            var byItem = rows.GroupBy(r => r.ItemId);
            var dayCount = to.DayNumber - from.DayNumber + 1;

            foreach (var group in byItem.OrderBy(g => g.First().ItemName))
            {
                var itemRows = group.OrderBy(r => r.LedgerDate).ToList();
                var openingRow = itemRows.FirstOrDefault(r => r.LedgerDate == from);
                var closingRow = itemRows.FirstOrDefault(r => r.LedgerDate == to);

                if (itemRows.Count < dayCount)
                {
                    var presentDates = itemRows.Select(r => r.LedgerDate).ToHashSet();
                    for (var d = from; d <= to; d = d.AddDays(1))
                    {
                        if (!presentDates.Contains(d))
                        {
                            result.MissingDates.Add(group.Key.ToString() + " در " + d.ToString("yyyy-MM-dd"));
                        }
                    }
                }

                var periodClosingQty = closingRow?.ClosingQty ?? itemRows.Last().ClosingQty;
                var periodActualClosingQty = closingRow?.ActualClosingQty;

                result.Rows.Add(new DailyLedgerRowDto
                {
                    ItemId = group.Key,
                    ItemName = itemRows.Last().ItemName,
                    UnitId = itemRows.Last().UnitId,
                    UnitTitle = itemRows.Last().UnitTitle,
                    CategoryTitle = itemRows.Last().CategoryTitle,
                    ProductTitle = itemRows.Last().ProductTitle,
                    OpeningQty = openingRow?.OpeningQty ?? itemRows.First().OpeningQty,
                    ReceiptsQty = itemRows.Sum(r => r.ReceiptsQty),
                    ConsumptionQty = itemRows.Sum(r => r.ConsumptionQty),
                    IssuancesQty = itemRows.Sum(r => r.IssuancesQty),
                    ClosingQty = periodClosingQty,
                    ActualClosingQty = periodActualClosingQty,
                    // مثل GetDayAsync: همیشه لحظه‌ای از پایان‌واقعی/پایان‌محاسبه‌شده‌ی همین بازه مشتق می‌شود
                    VarianceQty = periodActualClosingQty.HasValue ? periodActualClosingQty.Value - periodClosingQty : (decimal?)null
                });
            }

            return result;
        }

        public async Task<byte[]> ExportExcelAsync(int facilityId, DateOnly from, DateOnly to)
        {
            var facilityName = Facility.All.FirstOrDefault(f => f.Id == facilityId)?.Name ?? facilityId.ToString();
            var period = await GetPeriodAsync(facilityId, facilityName, from, to);

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("کاردکس روزانه");

            sheet.Cell(1, 1).Value = "کالا";
            sheet.Cell(1, 2).Value = "موجودی ابتدا";
            sheet.Cell(1, 3).Value = "دریافتی";
            sheet.Cell(1, 4).Value = "مصرف";
            sheet.Cell(1, 5).Value = "حواله خروجی";
            sheet.Cell(1, 6).Value = "موجودی پایان";
            sheet.Cell(1, 7).Value = "موجودی واقعی";
            sheet.Cell(1, 8).Value = "انحراف";
            sheet.Row(1).Style.Font.Bold = true;

            int rowIndex = 2;
            foreach (var row in period.Rows)
            {
                sheet.Cell(rowIndex, 1).Value = row.ItemName;
                sheet.Cell(rowIndex, 2).Value = row.OpeningQty;
                sheet.Cell(rowIndex, 3).Value = row.ReceiptsQty;
                sheet.Cell(rowIndex, 4).Value = row.ConsumptionQty;
                sheet.Cell(rowIndex, 5).Value = row.IssuancesQty;
                sheet.Cell(rowIndex, 6).Value = row.ClosingQty;
                if (row.ActualClosingQty.HasValue) sheet.Cell(rowIndex, 7).Value = row.ActualClosingQty.Value;
                if (row.VarianceQty.HasValue) sheet.Cell(rowIndex, 8).Value = row.VarianceQty.Value;
                rowIndex++;
            }

            sheet.Columns().AdjustToContents();
            sheet.RightToLeft = true;

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>جمع رسیدهای این شعبه در این روز، به تفکیک کالا (همه‌ی انواع رسید، بدون فیلتر Purpose/Status)</summary>
        internal static async Task<Dictionary<int, (decimal Qty, string Name)>> GetReceiptsSumByItemAsync(IErpClient erpClient, int facilityId, DateOnly date)
        {
            var result = new Dictionary<int, (decimal, string)>();

            var path = "receipts?FacilityId=" + facilityId.ToString() +
                       "&IncludeItems=true&OccuredOnFrom=" + date.ToString("yyyy-MM-dd") + "T00:00:00" +
                       "&OccuredOnThru=" + date.ToString("yyyy-MM-dd") + "T23:59:59" +
                       "&SortDirection=2&SortPropertyName=Id";

            AccumulateLineItems(await ReadAllDocumentsAsync(erpClient, path), result);

            return result;
        }

        /// <summary>جمع حواله‌های خروجی این شعبه در این روز، به تفکیک کالا</summary>
        internal static async Task<Dictionary<int, (decimal Qty, string Name)>> GetIssuancesSumByItemAsync(IErpClient erpClient, int facilityId, DateOnly date)
        {
            var result = new Dictionary<int, (decimal, string)>();

            var path = "issuances?FacilityId=" + facilityId.ToString() +
                       "&IncludeItems=true&OccuredOnFrom=" + date.ToString("yyyy-MM-dd") + "T00:00:00" +
                       "&OccuredOnThru=" + date.ToString("yyyy-MM-dd") + "T23:59:59" +
                       "&SortDirection=2&SortPropertyName=Id";

            AccumulateLineItems(await ReadAllDocumentsAsync(erpClient, path), result);

            return result;
        }

        /// <summary>
        /// همه‌ی صفحه‌های سندهای روز (قبلاً فقط صفحه‌ی اول ۵۰۰تایی). سند تکراری (همان id در صفحه‌ی بعد) یک بار شمرده می‌شود.
        /// فهرست ناقص (صفحه‌ی رد‌شده/بدشکل/سقف صفحه) ErpIncompleteListException می‌دهد و پاسخ غیر JSON
        /// JsonException — دیگر «فهرست خالی = صفر» برنمی‌گردد که کاردکس غلط ذخیره شود. خطای ارتباط با ERP مثل قبل بالا می‌رود.
        /// </summary>
        private static async Task<List<JsonElement>> ReadAllDocumentsAsync(IErpClient erpClient, string path)
        {
            var read = await ErpPagedReader.ReadAllAsync(
                erpClient, path, ErpPagedReader.KeyOf("id"),
                new ErpPagedReader.Options { ThrowOnFailure = false });
            if (!read.Complete)
                throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            return read.Rows;
        }

        private static void AccumulateLineItems(List<JsonElement> docs, Dictionary<int, (decimal Qty, string Name)> into)
        {
            try
            {
                foreach (var docEl in docs)
                {
                    if (!docEl.TryGetProperty("items", out var lineItemsEl) || lineItemsEl.ValueKind != JsonValueKind.Array) continue;

                    foreach (var lineEl in lineItemsEl.EnumerateArray())
                    {
                        if (!lineEl.TryGetProperty("productFeatureApplicabilityId", out var pfaProp)) continue;
                        var pfaId = pfaProp.GetInt32();

                        decimal qty = 0;
                        if (lineEl.TryGetProperty("qty", out var qtyProp) && qtyProp.ValueKind == JsonValueKind.Number)
                        {
                            qty = qtyProp.GetDecimal();
                        }

                        var name = "";
                        if (lineEl.TryGetProperty("productFeatureApplicabilityTitle", out var titleProp))
                        {
                            name = titleProp.GetString() ?? "";
                        }

                        if (into.TryGetValue(pfaId, out var existing))
                        {
                            into[pfaId] = (existing.Qty + qty, string.IsNullOrEmpty(existing.Name) ? name : existing.Name);
                        }
                        else
                        {
                            into[pfaId] = (qty, name);
                        }
                    }
                }
            }
            catch
            {
                // اگر پاسخ ERP قابل‌پارس نبود، مقدار صفر برای این بازه در نظر گرفته می‌شود (نه throw، تا محاسبه‌ی بقیه‌ی کالاها متوقف نشود)
            }
        }
    }
}
