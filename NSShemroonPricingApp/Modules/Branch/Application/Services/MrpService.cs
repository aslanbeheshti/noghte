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
    /// فرایند ۳ (بخش دوم): اجرای MRP.
    /// محاسبه (مقایسه‌ی موجودی با Safety Stock) و صدور حواله در دو مرحله‌ی جدا انجام می‌شوند:
    /// ۱) RunAsync: فقط محاسبه می‌کند و به‌عنوان پیش‌نویس ذخیره می‌کند (بدون تماس با ERP برای صدور حواله)
    /// ۲) IssueAsync: حواله‌ی واقعی را در ERP (از انبار مرکزی به شعبه) ثبت می‌کند
    /// </summary>
    public class MrpService : IMrpService
    {
        private readonly IErpClientFactory _erpClientFactory;
        private readonly BranchDbContext _db;

        public MrpService(IErpClientFactory erpClientFactory, BranchDbContext db)
        {
            _erpClientFactory = erpClientFactory;
            _db = db;
        }

        public async Task<MrpItemsResultDto> GetItemsAsync(CurrentUserInfo user)
        {
            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var erpItems = await BranchInventoryReader.ReadAllAsync(erpClient, user.FacilityId);

            var saved = await _db.SafetyStockItems
                .Where(s => s.FacilityId == user.FacilityId && s.IsActive)
                .ToListAsync();
            var savedById = saved.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.First());

            var rows = erpItems.Select(i => new MrpItemRowDto
            {
                ItemId = i.ItemId,
                ItemName = string.IsNullOrWhiteSpace(i.ItemName) && savedById.TryGetValue(i.ItemId, out var sv) ? sv.ItemName : i.ItemName,
                UnitId = i.UnitId,
                UnitTitle = i.UnitTitle,
                OnHandQty = i.OnHandQty,
                SafetyStockQty = savedById.TryGetValue(i.ItemId, out var s) ? s.MinimumQty : null,
                InErp = true
            }).ToList();

            var inErp = new HashSet<int>(erpItems.Select(i => i.ItemId));
            rows.AddRange(saved.Where(s => !inErp.Contains(s.ItemId)).Select(s => new MrpItemRowDto
            {
                ItemId = s.ItemId,
                ItemName = s.ItemName,
                OnHandQty = 0,
                SafetyStockQty = s.MinimumQty,
                InErp = false
            }));

            return new MrpItemsResultDto
            {
                FacilityId = user.FacilityId,
                FacilityName = user.FacilityName,
                ErpItemCount = erpItems.Count,
                Items = rows.OrderBy(r => r.ItemName, StringComparer.Ordinal).ThenBy(r => r.ItemId).ToList()
            };
        }

        public async Task<MrpRunResultDto> RunAsync(CurrentUserInfo user, DateOnly workingDate)
        {
            var safetyStockItems = await _db.SafetyStockItems
                .Where(s => s.FacilityId == user.FacilityId && s.IsActive)
                .ToListAsync();

            if (safetyStockItems.Count == 0)
            {
                return new MrpRunResultDto
                {
                    Message = "هیچ Safety Stock فعالی برای این شعبه تعریف نشده است."
                };
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            // همه‌ی صفحه‌ها (قبلاً بدون صفحه‌بندی بود و لیست ممکن بود ناقص برگردد → کسری کاذب)
            var liveInventory = await BranchInventoryReader.ReadAllAsync(erpClient, user.FacilityId);

            var shortageItems = new List<MrpResultItemDto>();
            var entityItems = new List<MrpCalculationItem>();

            foreach (var stock in safetyStockItems)
            {
                var inventoryMatch = liveInventory.FirstOrDefault(i => i.ItemId == stock.ItemId);
                decimal onHand = 0;
                int unitId = 0;

                if (inventoryMatch != null)
                {
                    onHand = inventoryMatch.OnHandQty;
                    unitId = inventoryMatch.UnitId;
                }

                decimal shortage = decimal.Subtract(stock.MinimumQty, onHand);

                if (shortage > 0)
                {
                    var dto = new MrpResultItemDto();
                    dto.ItemId = stock.ItemId;
                    dto.ItemName = stock.ItemName;
                    dto.SafetyStockQty = stock.MinimumQty;
                    dto.OnHandQty = onHand;
                    dto.ShortageQty = shortage;
                    dto.UnitId = unitId;
                    shortageItems.Add(dto);

                    var entity = new MrpCalculationItem();
                    entity.ItemId = stock.ItemId;
                    entity.ItemName = stock.ItemName;
                    entity.UnitId = unitId;
                    entity.SafetyStockQty = stock.MinimumQty;
                    entity.OnHandQty = onHand;
                    entity.ShortageQty = shortage;
                    entityItems.Add(entity);
                }
            }

            if (shortageItems.Count == 0)
            {
                return new MrpRunResultDto
                {
                    Message = "کسری‌ای یافت نشد؛ موجودی همه‌ی کالاها بالاتر از حد Safety Stock است."
                };
            }

            var calculation = new MrpCalculation();
            calculation.FacilityId = user.FacilityId;
            calculation.WorkingDate = workingDate;
            calculation.Status = MrpCalculationStatus.Draft;
            calculation.CreatedByUserId = user.UserId;
            calculation.Items = entityItems;

            _db.MrpCalculations.Add(calculation);
            await _db.SaveChangesAsync();

            var result = new MrpRunResultDto();
            result.CalculationId = calculation.Id;
            result.ShortageItems = shortageItems;
            result.Message = shortageItems.Count.ToString() + " قلم کسری یافت شد.";

            return result;
        }

        public async Task<IssueMrpResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false)
        {
            // رسید داخلی از اپ حذف شد (تصمیم ۲۰۲۶-۱۰-۱۲): mode غیر از Issuance قبل از هر تماس ERP رد می‌شود
            // (قبلاً بی‌صدا به حواله‌ی انتقال تبدیل می‌شد). وضعیت محاسبه دست نمی‌خورد.
            if (!IssuanceModes.IsSupportedForNewIssue(mode))
            {
                return new IssueMrpResultDto { Success = false, Message = IssuanceModes.UnsupportedModeMessage(mode) };
            }

            var calculation = await _db.MrpCalculations
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.Id == calculationId && c.FacilityId == user.FacilityId);

            if (calculation == null)
            {
                return new IssueMrpResultDto { Success = false, Message = "محاسبه‌ی مورد نظر پیدا نشد." };
            }

            if (calculation.Status == MrpCalculationStatus.IssuanceCreated)
            {
                return new IssueMrpResultDto
                {
                    Success = false,
                    Message = calculation.IssuanceMode == IssuanceModes.InternalReceipt
                        ? "برای این محاسبه قبلاً رسید داخلی ثبت شده است."
                        : "برای این محاسبه قبلاً حواله صادر شده است.",
                    IssuanceReferenceNo = calculation.IssuanceReferenceNo
                };
            }

            if (calculation.Items.Count == 0)
            {
                return new IssueMrpResultDto { Success = false, Message = "هیچ قلمی برای صدور حواله وجود ندارد." };
            }

            // مبدأ حواله همیشه انبار مرکزی است (CreateDraftIssuanceAsync)؛ همان گاردهای محاسبه‌ی نیاز،
            // قبل از ساختن کلاینت ERP و هر تماس ERP. وضعیت محاسبه دست نمی‌خورد.
            if (FacilityIds.CentralWarehouse <= 0)
            {
                return new IssueMrpResultDto { Success = false, Message = IssuanceGuards.CentralWarehouseNotConfiguredMessage };
            }
            if (calculation.FacilityId == FacilityIds.CentralWarehouse)
            {
                return new IssueMrpResultDto { Success = false, Message = IssuanceGuards.SameSourceAndDestinationMessage };
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var dateString = calculation.WorkingDate.ToString("yyyy-MM-dd") + "T00:00:00";

            string? issuanceReferenceNo;
            try
            {
                issuanceReferenceNo = await CreateDraftIssuanceAsync(
                    erpClient, calculation.FacilityId, dateString, calculation.Items, IssuanceWriter.DescriptionFor(dryGoods));
            }
            catch (ErpRequestFailedException ex)
            {
                // رد صریح ERP (succeeded=false) = چیزی ثبت نشده
                return new IssueMrpResultDto { Success = false, Message = "خطا در ثبت حواله در ERP: " + ex.Message };
            }
            catch (Exception ex) when (IssuanceGuards.IsWriteOutcomeUnknown(ex))
            {
                // تایم‌اوت/قطع شبکه حین POST: شاید حواله در ERP ثبت شده باشد → وضعیت محاسبه عمداً IssuanceCreated
                // نمی‌شود و کنترلر پیام «در ERP بررسی کنید» می‌دهد (نه «ERP در دسترس نیست» که کاربر را به تکرار می‌کشاند)
                throw new ErpWriteOutcomeUnknownException(Array.Empty<string>(), ex);
            }

            calculation.Status = MrpCalculationStatus.IssuanceCreated;
            calculation.IssuanceReferenceNo = issuanceReferenceNo;
            calculation.IssuanceMode = IssuanceModes.Issuance;
            calculation.CompletedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            return new IssueMrpResultDto
            {
                Success = true,
                IssuanceReferenceNo = issuanceReferenceNo,
                Message = "حواله با موفقیت صادر شد."
            };
        }

        public async Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId)
        {
            var calculation = await _db.MrpCalculations
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.Id == calculationId && c.FacilityId == user.FacilityId);

            if (calculation == null)
            {
                throw new InvalidOperationException("محاسبه‌ی مورد نظر پیدا نشد.");
            }

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("کسری MRP");

            sheet.Cell(1, 1).Value = "ردیف";
            sheet.Cell(1, 2).Value = "شناسه کالا (PFA)";
            sheet.Cell(1, 3).Value = "نام کالا";
            sheet.Cell(1, 4).Value = "Safety Stock";
            sheet.Cell(1, 5).Value = "موجود";
            sheet.Cell(1, 6).Value = "کسری";

            sheet.Row(1).Style.Font.Bold = true;

            int rowIndex = 2;
            int rowNumber = 1;

            foreach (var item in calculation.Items.OrderBy(i => i.ItemName))
            {
                sheet.Cell(rowIndex, 1).Value = rowNumber;
                sheet.Cell(rowIndex, 2).Value = item.ItemId;
                sheet.Cell(rowIndex, 3).Value = item.ItemName;
                sheet.Cell(rowIndex, 4).Value = item.SafetyStockQty;
                sheet.Cell(rowIndex, 5).Value = item.OnHandQty;
                sheet.Cell(rowIndex, 6).Value = item.ShortageQty;

                rowIndex++;
                rowNumber++;
            }

            sheet.Columns().AdjustToContents();
            sheet.RightToLeft = true;

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return stream.ToArray();
        }

        /// <summary>
        /// حواله‌ی پیش‌نویس انتقال از انبار مرکزی؛ بدنه و پارس پاسخ در IssuanceWriter (مشترک با سفارش‌گذاری شعبه).
        /// </summary>
        private static Task<string?> CreateDraftIssuanceAsync(
            Application.Interfaces.IErpClient erpClient,
            int destinationFacilityId,
            string dateString,
            List<MrpCalculationItem> shortageItems,
            string? description = null)
            => IssuanceWriter.CreateDraftIssuanceAsync(
                erpClient, destinationFacilityId, dateString,
                shortageItems.Select(i => (i.ItemId, i.UnitId, i.ShortageQty)),
                description);
    }
}