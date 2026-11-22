using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// مرحله۱ ماژول «محاسبات فروش»: شکست BOM فروش واقعی یک روز به مصرف مواد اولیه.
    /// دقیقاً هم‌الگو با نحوه‌ی فراخوانی BomExplosionService در RequirementCalculationService،
    /// با این تفاوت که ورودی از SalesActualEntry (فروش واقعیِ همان روز) خوانده می‌شود، نه پیش‌بینی،
    /// و محاسبه روزانه است نه تجمیعی.
    /// </summary>
    public class SalesConsumptionCalculationService : ISalesConsumptionCalculationService
    {
        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IBomExplosionService _bomExplosionService;
        private readonly IDayClosureService _dayClosureService;
        private readonly IItemMetadataLookupService _metadataLookupService;

        public SalesConsumptionCalculationService(
            BranchDbContext db,
            IErpClientFactory erpClientFactory,
            IBomExplosionService bomExplosionService,
            IDayClosureService dayClosureService,
            IItemMetadataLookupService metadataLookupService)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _bomExplosionService = bomExplosionService;
            _dayClosureService = dayClosureService;
            _metadataLookupService = metadataLookupService;
        }

        public async Task<SalesConsumptionRunResultDto> RunAsync(CurrentUserInfo user, DateOnly date)
        {
            if (await _dayClosureService.IsClosedAsync(user.FacilityId, date))
            {
                return new SalesConsumptionRunResultDto
                {
                    Success = false,
                    Message = "این روز بسته شده — برای محاسبه‌ی دوباره، ابتدا باید توسط ادمین کل باز شود."
                };
            }

            var actualEntries = await _db.SalesActualEntries
                .Where(f => f.FacilityId == user.FacilityId && f.SaleDate == date)
                .ToListAsync();

            var rootItems = new Dictionary<int, decimal>();
            foreach (var entry in actualEntries)
            {
                if (entry.QtySold > 0)
                {
                    rootItems[entry.ItemId] = entry.QtySold;
                }
            }

            if (rootItems.Count == 0)
            {
                // تصمیم کاربر ۲۰۲۶-۱۱-۲۲ «محاسبهٔ مصرف، روز را کامل از نو بسازد»: بدون فروش = بدون مصرف (ردیف‌های کهنه‌ی روز حذف)
                await RebuildDayAsync(user.FacilityId, date, new List<SalesConsumptionEntry>());
                return new SalesConsumptionRunResultDto
                {
                    Success = true,
                    Message = "برای این روز فروش واقعی ثبت نشده — مصرفی محاسبه نشد.",
                    ItemCount = 0
                };
            }

            var isIranianBranch = FacilityIds.IsSplitSemiFinishedBranch(user.FacilityId);
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            var leaves = await _bomExplosionService.ExplodeManyAsync(erpClient, rootItems, date, isIranianBranch);
            var metadataByItemId = await _metadataLookupService.GetForFacilityAsync(erpClient, user.FacilityId);

            // تصمیم کاربر ۲۰۲۶-۱۱-۲۲ «محاسبهٔ مصرف، روز را کامل از نو بسازد»: همه‌ی ردیف‌های مصرف این شعبه و روز حذف و برگ‌های تازه
            // در یک تراکنش درج می‌شوند (کالایی که دیگر در فروش نیست، برگ کهنه‌ای در مصرف باقی نمی‌گذارد)
            var newEntries = new List<SalesConsumptionEntry>();
            foreach (var leaf in leaves)
            {
                metadataByItemId.TryGetValue(leaf.PfaId, out var metadata);
                var newEntry = new SalesConsumptionEntry
                {
                    FacilityId = user.FacilityId,
                    ItemId = leaf.PfaId,
                    ItemName = leaf.Title,
                    UnitId = leaf.UnitId,
                    ConsumptionDate = date,
                    ConsumedQty = leaf.TotalQty,
                    IsSemiFinishedException = leaf.IsSemiFinishedException,
                    CalculatedAt = DateTime.UtcNow
                };
                ApplyMetadata(newEntry, metadata);
                newEntries.Add(newEntry);
            }

            await RebuildDayAsync(user.FacilityId, date, newEntries);

            return new SalesConsumptionRunResultDto
            {
                Success = true,
                Message = "مصرف مواد برای " + leaves.Count.ToString() + " قلم کالا محاسبه شد.",
                ItemCount = leaves.Count
            };
        }

        /// <summary>حذف همه‌ی ردیف‌های مصرف یک شعبه و روز و درج ردیف‌های تازه در یک تراکنش (حذف قبل از درج، به‌خاطر ایندکس یکتا).</summary>
        private async Task RebuildDayAsync(int facilityId, DateOnly date, List<SalesConsumptionEntry> newEntries)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            var old = await _db.SalesConsumptionEntries
                .Where(c => c.FacilityId == facilityId && c.ConsumptionDate == date)
                .ToListAsync();
            if (old.Count > 0)
            {
                _db.SalesConsumptionEntries.RemoveRange(old);
                await _db.SaveChangesAsync();
            }
            if (newEntries.Count > 0)
            {
                _db.SalesConsumptionEntries.AddRange(newEntries);
                await _db.SaveChangesAsync();
            }
            await tx.CommitAsync();
        }

        public async Task<List<SalesConsumptionItemDto>> GetDayAsync(int facilityId, DateOnly date)
        {
            return await _db.SalesConsumptionEntries
                .Where(c => c.FacilityId == facilityId && c.ConsumptionDate == date)
                .OrderBy(c => c.ItemName)
                .Select(c => new SalesConsumptionItemDto
                {
                    ItemId = c.ItemId,
                    ItemName = c.ItemName,
                    UnitId = c.UnitId,
                    UnitTitle = c.UnitTitle,
                    CategoryTitle = c.CategoryTitle,
                    ProductTitle = c.ProductTitle,
                    ConsumedQty = c.ConsumedQty,
                    IsSemiFinishedException = c.IsSemiFinishedException
                })
                .ToListAsync();
        }

        private static void ApplyMetadata(SalesConsumptionEntry entry, ItemMetadataDto? metadata)
        {
            if (metadata == null) return;

            entry.UnitTitle = metadata.UnitTitle;
            entry.CategoryId = metadata.CategoryId;
            entry.CategoryTitle = metadata.CategoryTitle;
            entry.ProductId = metadata.ProductId;
            entry.ProductTitle = metadata.ProductTitle;
        }

        public async Task<byte[]> ExportExcelAsync(int facilityId, DateOnly from, DateOnly to)
        {
            var rows = await _db.SalesConsumptionEntries
                .Where(c => c.FacilityId == facilityId && c.ConsumptionDate >= from && c.ConsumptionDate <= to)
                .OrderBy(c => c.ConsumptionDate).ThenBy(c => c.ItemName)
                .ToListAsync();

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("مصرف مواد");

            sheet.Cell(1, 1).Value = "تاریخ";
            sheet.Cell(1, 2).Value = "شناسه کالا (PFA)";
            sheet.Cell(1, 3).Value = "نام کالا";
            sheet.Cell(1, 4).Value = "مقدار مصرف";
            sheet.Row(1).Style.Font.Bold = true;

            int rowIndex = 2;
            foreach (var row in rows)
            {
                sheet.Cell(rowIndex, 1).Value = row.ConsumptionDate.ToString("yyyy-MM-dd");
                sheet.Cell(rowIndex, 2).Value = row.ItemId;
                sheet.Cell(rowIndex, 3).Value = row.ItemName;
                sheet.Cell(rowIndex, 4).Value = row.ConsumedQty;
                rowIndex++;
            }

            sheet.Columns().AdjustToContents();
            sheet.RightToLeft = true;

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
