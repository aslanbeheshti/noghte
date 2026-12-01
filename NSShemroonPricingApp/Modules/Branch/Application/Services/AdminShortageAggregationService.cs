using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    public class AdminShortageAggregationService : IAdminShortageAggregationService
    {
        private readonly BranchDbContext _db;
        private readonly IFacilityErpCredentialResolver _credentialResolver;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IItemMetadataLookupService _metadataLookupService;

        public AdminShortageAggregationService(
            BranchDbContext db,
            IFacilityErpCredentialResolver credentialResolver,
            IErpClientFactory erpClientFactory,
            IItemMetadataLookupService metadataLookupService)
        {
            _db = db;
            _credentialResolver = credentialResolver;
            _erpClientFactory = erpClientFactory;
            _metadataLookupService = metadataLookupService;
        }

        public async Task<List<BranchShortageSummaryDto>> GetBranchShortagesAsync(DateOnly date)
        {
            var result = new List<BranchShortageSummaryDto>();

            foreach (var facility in Facility.All)
            {
                var reqCalc = await _db.RequirementCalculations
                    .Include(c => c.Items)
                    .Where(c => c.FacilityId == facility.Id && c.WorkingDate == date && c.Status == RequirementCalculationStatus.Draft)
                    .OrderByDescending(c => c.CreatedAt)
                    .FirstOrDefaultAsync();

                var mrpCalc = await _db.MrpCalculations
                    .Include(c => c.Items)
                    .Where(c => c.FacilityId == facility.Id && c.WorkingDate == date && c.Status == MrpCalculationStatus.Draft)
                    .OrderByDescending(c => c.CreatedAt)
                    .FirstOrDefaultAsync();

                if (reqCalc == null && mrpCalc == null) continue;

                var summary = new BranchShortageSummaryDto { FacilityId = facility.Id, FacilityName = facility.Name };

                if (reqCalc != null)
                {
                    summary.RequirementShortage = new BranchShortageCalculationDto
                    {
                        CalculationId = reqCalc.Id,
                        Items = reqCalc.Items
                            .Where(i => i.IncludedInIssuance)
                            .Select(i => new BranchShortageItemDto { ItemId = i.ItemId, ItemName = i.ItemName, UnitId = i.UnitId, ShortageQty = i.ShortageQty })
                            .ToList()
                    };
                }

                if (mrpCalc != null)
                {
                    summary.MrpShortage = new BranchShortageCalculationDto
                    {
                        CalculationId = mrpCalc.Id,
                        Items = mrpCalc.Items
                            .Select(i => new BranchShortageItemDto { ItemId = i.ItemId, ItemName = i.ItemName, UnitId = i.UnitId, ShortageQty = i.ShortageQty })
                            .ToList()
                    };
                }

                result.Add(summary);
            }

            return result;
        }

        public async Task<CombinedShortageResultDto> GetCombinedShortageAsync(List<int> facilityIds, DateOnly date)
        {
            var branchSummaries = await GetBranchShortagesAsync(date);
            var selected = branchSummaries.Where(b => facilityIds.Contains(b.FacilityId)).ToList();

            var combined = new Dictionary<int, CombinedShortageItemDto>();

            foreach (var branch in selected)
            {
                if (branch.RequirementShortage != null)
                {
                    foreach (var item in branch.RequirementShortage.Items)
                    {
                        AddToCombined(combined, item, branch.FacilityName, "نیازمندی خودکار");
                    }
                }

                if (branch.MrpShortage != null)
                {
                    foreach (var item in branch.MrpShortage.Items)
                    {
                        AddToCombined(combined, item, branch.FacilityName, "MRP");
                    }
                }
            }

            await FillUnitTitlesAsync(combined, selected.Select(s => s.FacilityId).ToList());

            return new CombinedShortageResultDto
            {
                Items = combined.Values.OrderBy(i => i.ItemName).ToList(),
                FacilityCount = selected.Count
            };
        }

        public async Task<byte[]> ExportCombinedShortageExcelAsync(List<int> facilityIds, DateOnly date)
        {
            var combined = await GetCombinedShortageAsync(facilityIds, date);

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("نیازمندی ترکیبی");

            sheet.Cell(1, 1).Value = "شناسه کالا";
            sheet.Cell(1, 2).Value = "نام کالا";
            sheet.Cell(1, 3).Value = "واحد";
            sheet.Cell(1, 4).Value = "مجموع کسری";
            sheet.Cell(1, 5).Value = "شعب مشارکت‌کننده";
            sheet.Row(1).Style.Font.Bold = true;

            var rowIndex = 2;
            foreach (var item in combined.Items)
            {
                sheet.Cell(rowIndex, 1).Value = item.ItemId;
                sheet.Cell(rowIndex, 2).Value = item.ItemName;
                sheet.Cell(rowIndex, 3).Value = item.UnitTitle ?? "";
                sheet.Cell(rowIndex, 4).Value = item.TotalShortageQty;
                sheet.Cell(rowIndex, 5).Value = string.Join("، ", item.Contributions.Select(c => c.FacilityName + " (" + c.Source + "): " + c.Qty));
                rowIndex++;
            }

            sheet.Columns().AdjustToContents();
            sheet.RightToLeft = true;

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return stream.ToArray();
        }

        private static void AddToCombined(Dictionary<int, CombinedShortageItemDto> combined, BranchShortageItemDto item, string facilityName, string source)
        {
            if (!combined.TryGetValue(item.ItemId, out var existing))
            {
                existing = new CombinedShortageItemDto { ItemId = item.ItemId, ItemName = item.ItemName };
                combined[item.ItemId] = existing;
            }

            existing.TotalShortageQty += item.ShortageQty;
            existing.Contributions.Add(new CombinedShortageContributionDto { FacilityName = facilityName, Source = source, Qty = item.ShortageQty });
        }

        /// <summary>
        /// واحد واقعی هر کالا رو از ERP هر شعبه (با اعتبارنامه‌ی سیستمی همون شعبه، نه ادمین) بهترین‌تلاش پر می‌کنه؛
        /// اگه یک شعبه خطا داد یا اعتبارنامه‌ی فعال نداشت، بدون متوقف کردن بقیه رد می‌شه.
        /// </summary>
        private async Task FillUnitTitlesAsync(Dictionary<int, CombinedShortageItemDto> combined, List<int> facilityIds)
        {
            foreach (var facilityId in facilityIds)
            {
                if (combined.Values.All(v => !string.IsNullOrEmpty(v.UnitTitle))) break;

                try
                {
                    var user = await _credentialResolver.ResolveAsync(facilityId);
                    if (user == null) continue;

                    var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
                    var metadata = await _metadataLookupService.GetForFacilityAsync(erpClient, facilityId);

                    foreach (var kvp in combined)
                    {
                        if (string.IsNullOrEmpty(kvp.Value.UnitTitle) && metadata.TryGetValue(kvp.Key, out var meta))
                        {
                            kvp.Value.UnitTitle = meta.UnitTitle;
                        }
                    }
                }
                catch
                {
                }
            }
        }
    }
}
