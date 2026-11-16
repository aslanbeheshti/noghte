using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// مرحله۴ و ۵ فرایند۱: مقایسه‌ی کسری و صدور حواله.
    /// شامل استثنای اختیاری «شعبه‌ی جداکننده‌ی نیمه‌ساخته» (Branch:Facilities:SplitSemiFinishedBranchFacilityId؛ در شمرون خاموش):
    /// - کالاهای نیمه‌ساخته شکسته نمی‌شوند.
    /// - اگر انبار نیمه‌ساخته جدا از انبار مرکزی باشد، حواله‌ی آن‌ها جدا از انبار نیمه‌ساخته صادر می‌شود.
    /// </summary>
    public class RequirementCalculationService : IRequirementCalculationService
    {
        private readonly BranchDbContext _db;
        private readonly IErpClientFactory _erpClientFactory;
        private readonly IBomExplosionService _bomExplosionService;

        public RequirementCalculationService(
            BranchDbContext db,
            IErpClientFactory erpClientFactory,
            IBomExplosionService bomExplosionService)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _bomExplosionService = bomExplosionService;
        }

        public async Task<RequirementCalculationRunResultDto> RunAsync(CurrentUserInfo user, RunRequirementCalculationRequest request)
        {
            var isIranianBranch = FacilityIds.IsSplitSemiFinishedBranch(user.FacilityId);

            var forecastEntries = await _db.SalesForecastEntries
                .Where(f => f.FacilityId == user.FacilityId && f.ForecastDate == request.WorkingDate)
                .ToListAsync();

            var forecastRootItems = new Dictionary<int, decimal>();
            foreach (var entry in forecastEntries)
            {
                if (entry.Quantity > 0)
                {
                    forecastRootItems[entry.ItemId] = entry.Quantity;
                }
            }

            // شمارش ذخیره‌شده‌ی همان تاریخ، به ازای هر کالا (شمارش ۰ هم یک عدد واقعی است و جای موجودی ERP را می‌گیرد).
            // اگر یک کالا چند بار آمده باشد، آخرین ردیف معتبر است.
            var countedMap = new Dictionary<int, decimal>();
            foreach (var counted in request.CountedItems ?? new List<CountedItemInputDto>())
            {
                countedMap[counted.ItemId] = counted.CountedQty;
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);

            // قاعده‌ی کاربر: هر کالایی که برای این تاریخ شمارش ذخیره‌شده ندارد، آخرین موجودی انبار شعبه در ERP را می‌گیرد.
            // فقط GET؛ خطای خواندن (یا فهرست ناقص) بالا می‌رود تا کنترلر ۵۰۲ erp_unavailable بدهد (هرگز صفر فرض نمی‌شود)
            // و چون قبل از ذخیره است، محاسبه‌ای ثبت نمی‌شود.
            var erpInventory = await BranchInventoryReader.ReadAllAsync(erpClient, user.FacilityId);

            var onHandRootItems = new Dictionary<int, decimal>();
            var countedItemsUsed = 0;
            foreach (var kvp in countedMap)
            {
                countedItemsUsed++;
                if (kvp.Value > 0) onHandRootItems[kvp.Key] = kvp.Value;
            }

            var erpItemsUsed = 0;
            foreach (var inv in erpInventory)
            {
                if (countedMap.ContainsKey(inv.ItemId)) continue;
                erpItemsUsed++;
                if (inv.OnHandQty > 0) onHandRootItems[inv.ItemId] = inv.OnHandQty;
            }

            var requiredBase = forecastRootItems.Count > 0
                ? await _bomExplosionService.ExplodeManyAsync(erpClient, forecastRootItems, request.WorkingDate, isIranianBranch)
                : new List<BomLeafIngredientDto>();

            // موجودی (شمارش + ERP) مثل قبل شکسته می‌شود تا موجودی نیمه‌ساخته‌ها هم به مواد پایه تبدیل شود
            var onHandBase = onHandRootItems.Count > 0
                ? await _bomExplosionService.ExplodeManyAsync(erpClient, onHandRootItems, request.WorkingDate, isIranianBranch)
                : new List<BomLeafIngredientDto>();

            var onHandLookup = new Dictionary<int, decimal>();
            foreach (var item in onHandBase)
            {
                onHandLookup[item.PfaId] = item.TotalQty;
            }

            var resultItems = new List<RequirementCalculationItemResultDto>();
            var entityItems = new List<RequirementCalculationItem>();

            foreach (var required in requiredBase)
            {
                decimal onHandQty = 0;
                onHandLookup.TryGetValue(required.PfaId, out onHandQty);

                var shortage = required.TotalQty - onHandQty;

                if (shortage > 0)
                {
                    var dto = new RequirementCalculationItemResultDto();
                    dto.ItemId = required.PfaId;
                    dto.ItemName = required.Title;
                    dto.RequiredQty = required.TotalQty;
                    dto.OnHandQty = onHandQty;
                    dto.ShortageQty = shortage;
                    dto.UnitId = required.UnitId;
                    resultItems.Add(dto);

                    var entity = new RequirementCalculationItem();
                    entity.ItemId = required.PfaId;
                    entity.ItemName = required.Title;
                    entity.UnitId = required.UnitId;
                    entity.RequiredQty = required.TotalQty;
                    entity.OnHandQty = onHandQty;
                    entity.ShortageQty = shortage;
                    entity.IncludedInIssuance = true;
                    entity.IsSemiFinishedItem = required.IsSemiFinishedException;
                    entityItems.Add(entity);
                }
            }

            var calculation = new RequirementCalculation();
            calculation.FacilityId = user.FacilityId;
            calculation.WorkingDate = request.WorkingDate;
            calculation.Status = RequirementCalculationStatus.Draft;
            calculation.CreatedByUserId = user.UserId;
            calculation.Items = entityItems;

            _db.RequirementCalculations.Add(calculation);
            await _db.SaveChangesAsync();

            var result = new RequirementCalculationRunResultDto();
            result.CalculationId = calculation.Id;
            result.ShortageItems = resultItems;
            result.CountedItemsUsed = countedItemsUsed;
            result.ErpItemsUsed = erpItemsUsed;
            result.Message = resultItems.Count.ToString() + " قلم کسری یافت شد. موجودی: "
                + countedItemsUsed.ToString() + " کالا از شمارش، "
                + erpItemsUsed.ToString() + " کالا از موجودی ERP.";

            return result;
        }

        public async Task<IssueRequirementResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false)
        {
            // رسید داخلی از اپ حذف شد (تصمیم ۲۰۲۶-۱۰-۱۲): mode غیر از Issuance قبل از هر تماس ERP رد می‌شود
            // (قبلاً بی‌صدا به حواله‌ی انتقال تبدیل می‌شد). وضعیت محاسبه دست نمی‌خورد.
            if (!IssuanceModes.IsSupportedForNewIssue(mode))
            {
                return new IssueRequirementResultDto { Success = false, Message = IssuanceModes.UnsupportedModeMessage(mode) };
            }

            var calculation = await _db.RequirementCalculations
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.Id == calculationId && c.FacilityId == user.FacilityId);

            if (calculation == null)
            {
                var notFoundResult = new IssueRequirementResultDto();
                notFoundResult.Success = false;
                notFoundResult.Message = "محاسبه‌ی مورد نظر پیدا نشد.";
                return notFoundResult;
            }

            if (calculation.Status == RequirementCalculationStatus.IssuanceCreated)
            {
                var alreadyDoneResult = new IssueRequirementResultDto();
                alreadyDoneResult.Success = false;
                alreadyDoneResult.Message = calculation.IssuanceMode == IssuanceModes.InternalReceipt
                    ? "برای این محاسبه قبلاً رسید داخلی ثبت شده است."
                    : "برای این محاسبه قبلاً حواله صادر شده است.";
                alreadyDoneResult.IssuanceReferenceNo = calculation.IssuanceReferenceNo;
                return alreadyDoneResult;
            }

            var itemsToIssue = calculation.Items.Where(i => i.IncludedInIssuance).ToList();

            if (itemsToIssue.Count == 0)
            {
                var emptyResult = new IssueRequirementResultDto();
                emptyResult.Success = false;
                emptyResult.Message = "هیچ قلمی برای صدور حواله انتخاب نشده است.";
                return emptyResult;
            }

            var erpClient = _erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
            var dateString = calculation.WorkingDate.ToString("yyyy-MM-dd") + "T00:00:00";

            // حواله‌ی جدا فقط وقتی انبار نیمه‌ساخته واقعاً جدا از انبار مرکزی است (وگرنه یک حواله، بدون تکرار)
            var isIranianBranch = FacilityIds.IsSplitSemiFinishedBranch(calculation.FacilityId) && FacilityIds.HasSeparateSemiFinishedWarehouse;
            if (FacilityIds.CentralWarehouse <= 0)
            {
                return new IssueRequirementResultDto { Success = false, Message = IssuanceGuards.CentralWarehouseNotConfiguredMessage };
            }
            if (calculation.FacilityId == FacilityIds.CentralWarehouse)
            {
                return new IssueRequirementResultDto { Success = false, Message = IssuanceGuards.SameSourceAndDestinationMessage };
            }

            var referenceNumbers = new List<string>();
            // تگ «سفارش‌گذاری بار خشک»: روی هر حواله‌ای که همین صدور می‌فرستد (هر دو حواله‌ی تفکیک، یا فقط باقی‌مانده در ادامه)
            var description = IssuanceWriter.DescriptionFor(dryGoods);

            // حواله‌ی اول (نیمه‌ساخته) که در صدور قبلی ثبت و ذخیره شده: در صدور دوباره تکرار نمی‌شود
            var alreadyIssuedFirstPart = calculation.SemiFinishedIssuanceReferenceNo;
            var isResume = !string.IsNullOrEmpty(alreadyIssuedFirstPart);

            try
            {
                // اگر بخش اول قبلاً صادر شده، حتی اگر تنظیمات جداکننده عوض شده باشد، اقلام نیمه‌ساخته دوباره صادر نمی‌شوند
                if (isIranianBranch || isResume)
                {
                    var semiFinishedItems = itemsToIssue.Where(i => i.IsSemiFinishedItem).ToList();
                    var normalItems = itemsToIssue.Where(i => !i.IsSemiFinishedItem).ToList();

                    if (isResume)
                    {
                        referenceNumbers.Add(alreadyIssuedFirstPart!);
                    }
                    else if (semiFinishedItems.Count > 0)
                    {
                        var refNo = await CreateIssuanceAsync(erpClient, FacilityIds.SemiFinished, calculation.FacilityId, dateString, semiFinishedItems, description);
                        if (refNo != null)
                        {
                            referenceNumbers.Add(refNo);
                            // فوراً ذخیره می‌شود، مستقل از نتیجه‌ی حواله‌ی دوم، تا صدور دوباره فقط بخش باقی‌مانده را بفرستد
                            calculation.SemiFinishedIssuanceReferenceNo = refNo;
                            await _db.SaveChangesAsync();
                        }
                    }

                    if (normalItems.Count > 0)
                    {
                        var refNo = await CreateIssuanceAsync(erpClient, FacilityIds.CentralWarehouse, calculation.FacilityId, dateString, normalItems, description);
                        if (refNo != null) referenceNumbers.Add(refNo);
                    }
                }
                else
                {
                    var refNo = await CreateIssuanceAsync(erpClient, FacilityIds.CentralWarehouse, calculation.FacilityId, dateString, itemsToIssue, description);
                    if (refNo != null) referenceNumbers.Add(refNo);
                }
            }
            catch (ErpRequestFailedException ex)
            {
                // رد صریح ERP (succeeded=false) = این حواله ثبت نشده؛ اگر حواله‌ی اول (نیمه‌ساخته) ثبت و ذخیره شده،
                // پیام می‌گوید که صدور دوباره فقط حواله‌ی دوم را می‌فرستد
                var failedResult = new IssueRequirementResultDto();
                failedResult.Success = false;
                failedResult.Message = referenceNumbers.Count > 0
                    ? IssuanceGuards.PartialIssuanceMessage(referenceNumbers[0], "خطا در ثبت حواله در ERP: " + ex.Message)
                    : "خطا در ثبت حواله در ERP: " + ex.Message;
                failedResult.IssuanceReferenceNo = referenceNumbers.Count > 0 ? referenceNumbers[0] : null;
                return failedResult;
            }
            catch (Exception ex) when (IssuanceGuards.IsWriteOutcomeUnknown(ex))
            {
                // تایم‌اوت/قطع شبکه حین POST: معلوم نیست حواله ثبت شده یا نه → وضعیت محاسبه عمداً تغییر نمی‌کند؛
                // شماره‌ی حواله‌هایی که در همین صدور قبلاً قطعاً ثبت شده‌اند در پیام می‌آید
                throw new ErpWriteOutcomeUnknownException(referenceNumbers, ex);
            }

            var combinedReferenceNo = string.Join(" ، ", referenceNumbers);

            calculation.Status = RequirementCalculationStatus.IssuanceCreated;
            calculation.IssuanceReferenceNo = combinedReferenceNo;
            calculation.IssuanceMode = IssuanceModes.Issuance;
            calculation.CompletedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            var result = new IssueRequirementResultDto();
            result.Success = true;
            result.IssuanceReferenceNo = combinedReferenceNo;
            result.Message = isResume
                ? "حواله‌ی دوم با موفقیت صادر شد (حواله‌ی اول، شماره " + alreadyIssuedFirstPart + "، قبلاً ثبت شده بود)."
                : referenceNumbers.Count.ToString() + " حواله با موفقیت صادر شد.";
            return result;
        }

        /// <summary>
        /// خروجی اکسل لیست کسری‌های یک محاسبه‌ی قبلاً انجام‌شده (بدون نیاز به تماس مجدد با ERP،
        /// چون این اطلاعات از قبل در دیتابیس ذخیره شده‌اند).
        /// </summary>
        public async Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId)
        {
            var calculation = await _db.RequirementCalculations
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.Id == calculationId && c.FacilityId == user.FacilityId);

            if (calculation == null)
            {
                throw new InvalidOperationException("محاسبه‌ی مورد نظر پیدا نشد.");
            }

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("کسری");

            sheet.Cell(1, 1).Value = "ردیف";
            sheet.Cell(1, 2).Value = "شناسه کالا (PFA)";
            sheet.Cell(1, 3).Value = "نام کالا";
            sheet.Cell(1, 4).Value = "نیاز";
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
                sheet.Cell(rowIndex, 4).Value = item.RequiredQty;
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

        private static async Task<string?> CreateIssuanceAsync(
            IErpClient erpClient,
            int sourceFacilityId,
            int destinationFacilityId,
            string dateString,
            List<RequirementCalculationItem> items,
            string? description = null)
        {
            var itemsList = new List<object>();
            foreach (var item in items)
            {
                var itemObj = new
                {
                    productFeatureApplicabilityId = item.ItemId,
                    unitId = item.UnitId,
                    qty = item.ShortageQty
                };
                itemsList.Add(itemObj);
            }

            string response;
            // بدون description: دقیقاً همان بدنه‌ی قبلی (بدون کلید description)
            if (description == null)
            {
                var body = new
                {
                    facilityId = sourceFacilityId,
                    destinationFacilityId = destinationFacilityId,
                    purpose = 7,
                    date = dateString,
                    items = itemsList
                };

                response = await erpClient.PostAsync("issuances", body);
            }
            else
            {
                // تگ «سفارش‌گذاری بار خشک» (۲۰۲۶-۱۱-۱۶): همان بدنه + description در انتها
                var bodyWithDescription = new
                {
                    facilityId = sourceFacilityId,
                    destinationFacilityId = destinationFacilityId,
                    purpose = 7,
                    date = dateString,
                    items = itemsList,
                    description = description
                };

                response = await erpClient.PostAsync("issuances", bodyWithDescription);
            }

            var errorMsg = ExtractErpErrorMessage(response);
            if (errorMsg != null)
            {
                throw new ErpRequestFailedException(errorMsg);
            }

            return ExtractReferenceNo(response);
        }

        private static string? ExtractErpErrorMessage(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    root.TryGetProperty("succeeded", out var succeededProp) &&
                    succeededProp.ValueKind == System.Text.Json.JsonValueKind.False &&
                    root.TryGetProperty("error", out var errorEl) &&
                    errorEl.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    errorEl.TryGetProperty("message", out var msgProp))
                {
                    return msgProp.GetString();
                }
            }
            catch
            {
            }

            return null;
        }

        private static string ExtractReferenceNo(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    return resultEl.GetString() ?? json;
                }

                return json.Trim('"');
            }
            catch
            {
                return json.Trim('"');
            }
        }
    }

    /// <summary>
    /// وقتی ERP یک عملیات را رد می‌کند (succeeded=false)؛ پیام واقعی ERP را حمل می‌کند تا
    /// به‌جای crash روی محدودیت طول ستون دیتابیس (چون قبلاً کل JSON خطا در آن ذخیره می‌شد)،
    /// یک پیام تمیز به کاربر نشان داده شود.
    /// </summary>
    public class ErpRequestFailedException : Exception
    {
        public ErpRequestFailedException(string message) : base(message) { }
    }

    /// <summary>
    /// تایم‌اوت یا خطای شبکه حین POST حواله به ERP: درخواست شاید در ERP ثبت شده باشد و شاید نه.
    /// با «ERP در دسترس نیست» (خطای خواندن) فرق دارد، چون تکرار کورکورانه می‌تواند حواله‌ی تکراری بسازد.
    /// CreatedReferenceNumbers = حواله‌هایی که در همین صدور، قبل از درخواست نامعلوم، قطعاً ثبت شده‌اند.
    /// </summary>
    public class ErpWriteOutcomeUnknownException : Exception
    {
        public const string Code = "erp_write_unknown";
        public const string BaseMessage = "پاسخ ERP دیر رسید و معلوم نیست حواله ثبت شده یا نه. قبل از صدور دوباره، در ERP بررسی کنید.";

        public IReadOnlyList<string> CreatedReferenceNumbers { get; }

        public ErpWriteOutcomeUnknownException(IEnumerable<string> createdReferenceNumbers, Exception inner)
            : this(createdReferenceNumbers.ToList(), inner) { }

        /// <summary>پیام اختصاصی (مثلاً ثبت رسید دریافتی)، بدون حواله‌ی قطعاً ثبت‌شده.</summary>
        public ErpWriteOutcomeUnknownException(string message, Exception inner)
            : base(message, inner)
        {
            CreatedReferenceNumbers = Array.Empty<string>();
        }

        private ErpWriteOutcomeUnknownException(List<string> created, Exception inner)
            : base(BuildMessage(created), inner)
        {
            CreatedReferenceNumbers = created;
        }

        private static string BuildMessage(List<string> created)
            => created.Count == 0
                ? BaseMessage
                : BaseMessage + " حواله‌ی اول (شماره " + string.Join(" ، ", created) + ") ثبت و ذخیره شد؛ با صدور دوباره فقط حواله‌ی دوم صادر می‌شود.";
    }

    /// <summary>گاردها و پیام‌های مشترک صدور حواله (MRP و محاسبه‌ی نیاز).</summary>
    public static class IssuanceGuards
    {
        public const string CentralWarehouseNotConfiguredMessage = "انبار مرکزی (Branch:Facilities:CentralWarehouseFacilityId) در تنظیمات سرور تنظیم نشده است.";
        public const string SameSourceAndDestinationMessage = "انبار مرکزی نمی‌تواند هم مبدأ و هم مقصد حواله باشد.";

        /// <summary>
        /// خطای حین POST که نتیجه‌اش نامعلوم است: TaskCanceledException (تایم‌اوت HttpClient؛ این سرویس‌ها توکن لغو کاربر ندارند)
        /// یا HttpRequestException (قطع اتصال)، یا ErpException با کد ۵۰۲/۵۰۳/۵۰۴ (gateway/پراکسی جلوی ERP جواب داده و
        /// ممکن است خود ERP درخواست را ثبت کرده باشد). رد صریح ERP (ErpRequestFailedException)، ۴xx و بقیه‌ی کدها این‌جا نیستند؛
        /// خطای /auth (IsAuthFailure) هم نیست چون درخواست اصلی هنوز ارسال نشده بود.
        /// </summary>
        public static bool IsWriteOutcomeUnknown(Exception ex)
            => ex is TaskCanceledException
               || ex is HttpRequestException
               || ex is Infrastructure.ErpClient.ErpException { IsAuthFailure: false, StatusCode: 502 or 503 or 504 };

        /// <summary>پیام صدور ناقص محاسبه‌ی نیاز: حواله‌ی اول ثبت و ذخیره شد، حواله‌ی دوم نه.</summary>
        public static string PartialIssuanceMessage(string firstReferenceNo, string secondFailure)
            => "حواله‌ی اول (شماره " + firstReferenceNo + ") ثبت شد؛ حواله‌ی دوم ثبت نشد: " + secondFailure.TrimEnd('.', ' ')
               + ". با صدور دوباره فقط حواله‌ی دوم صادر می‌شود.";
    }
}