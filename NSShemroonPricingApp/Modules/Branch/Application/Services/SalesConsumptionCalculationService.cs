using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Sepidz;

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
        private readonly IConsumptionVarianceSource? _channelSource;

        public SalesConsumptionCalculationService(
            BranchDbContext db,
            IErpClientFactory erpClientFactory,
            IBomExplosionService bomExplosionService,
            IDayClosureService dayClosureService,
            IItemMetadataLookupService metadataLookupService,
            IConsumptionVarianceSource? channelSource = null)
        {
            _db = db;
            _erpClientFactory = erpClientFactory;
            _bomExplosionService = bomExplosionService;
            _dayClosureService = dayClosureService;
            _metadataLookupService = metadataLookupService;
            _channelSource = channelSource;
        }

        /// <summary>
        /// تفکیک کانال هر PFA فروخته‌شده از فروش ذخیره‌شده‌ی سپیدز همین شعبه و روز (فقط دیتابیس اپ، بدون فراخوانی سپیدز؛ ۲۰۲۶-۱۱-۲۳).
        /// فقط اتصال‌های تأییدشده. خطا یا نبودِ منبع = Failed، شعبه‌ی بدون نگاشت سپیدز = NoSepidzBranch؛ هر دو بدون تفکیک (همه‌ی ردیف‌ها، مثل قبل).
        /// </summary>
        private async Task<(ChannelReadStatus Status, Dictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>> Splits)> LoadChannelSplitsAsync(int facilityId, DateOnly date)
        {
            var result = new Dictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>();
            if (_channelSource == null) return (ChannelReadStatus.Failed, result);
            BranchDaySales sales;
            try
            {
                sales = await _channelSource.GetDaySalesAsync(facilityId, date);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[محاسبه مصرف] خواندن کانال‌های فروش سپیدز ناموفق بود؛ همه‌ی ردیف‌ها حساب می‌شوند: " + ex.Message);
                return (ChannelReadStatus.Failed, result);
            }
            if (sales.SepidzBranchIds == null || sales.SepidzBranchIds.Count == 0) return (ChannelReadStatus.NoSepidzBranch, result);
            foreach (var line in sales.Lines)
            {
                if (line.MapState != BranchDaySaleMapStates.Confirmed || line.PfaId is not int pfa || line.Quantity == 0) continue;
                if (!result.TryGetValue(pfa, out var list)) result[pfa] = list = new List<(IReadOnlyCollection<int> Channels, decimal Qty)>();
                list.Add((line.Channels ?? new List<int>(), line.Quantity));
            }
            return (ChannelReadStatus.Ok, result);
        }

        private enum ChannelReadStatus { Ok, Failed, NoSepidzBranch }

        public const string ChannelReadFailedNote = "خواندن کانال‌های فروش ناموفق بود؛ همه‌ی ردیف‌های BOM حساب شد";
        public const string NoSepidzBranchNote = "این شعبه به شعبه‌ی سپیدز نگاشت نشده؛ همه‌ی ردیف‌ها حساب شد";

        private static string ChannelNoteOf(ChannelReadStatus status, int applied, int fallback) => status switch
        {
            ChannelReadStatus.Failed => ChannelReadFailedNote,
            ChannelReadStatus.NoSepidzBranch => NoSepidzBranchNote,
            _ => "برای " + applied.ToString() + " کالای فروخته‌شده داده‌ی کانال بود و کانال‌ها اعمال شد؛ "
                 + fallback.ToString() + " کالا داده‌ی کانال نداشت و با همه‌ی ردیف‌های BOM حساب شد."
        };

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

            // کانال فروش (۲۰۲۶-۱۱-۲۳): فقط سهم‌ها از QtySold؛ بدون داده یا جمع ≤ ۰ = همه‌ی ردیف‌ها
            var (channelStatus, allSplits) = await LoadChannelSplitsAsync(user.FacilityId, date);
            var rootSplits = new Dictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>();
            foreach (var id in rootItems.Keys)
            {
                if (allSplits.TryGetValue(id, out var split) && split.Sum(x => x.Qty) > 0) rootSplits[id] = split;
            }
            var channelApplied = rootSplits.Count;
            var channelFallback = rootItems.Count - channelApplied;

            var leaves = await _bomExplosionService.ExplodeManyAsync(erpClient, rootItems, date, isIranianBranch, alwaysExplodeRoot: true,
                rootChannelSplits: rootSplits.Count > 0 ? rootSplits : null);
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

            await FillMissingUnitTitlesAsync(erpClient, newEntries, metadataByItemId);

            await RebuildDayAsync(user.FacilityId, date, newEntries);

            return new SalesConsumptionRunResultDto
            {
                Success = true,
                Message = "مصرف مواد برای " + leaves.Count.ToString() + " قلم کالا محاسبه شد.",
                ItemCount = leaves.Count,
                ChannelAppliedCount = channelApplied,
                ChannelFallbackCount = channelFallback,
                ChannelNote = ChannelNoteOf(channelStatus, channelApplied, channelFallback)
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

        /// <summary>
        /// ۲۰۲۶-۱۱-۲۳: کالایی که در انبار این شعبه در ERP فعال نیست (مثلاً بسته‌بندی) متادیتای شعبه ندارد و واحدش خالی می‌ماند.
        /// نام واحد از روی UnitId پر می‌شود: اول از واحدهای همان فهرست شعبه، بعد (فقط اگر لازم شد) یک GET از unit-of-measures.
        /// خطای خواندن واحدها محاسبه را متوقف نمی‌کند (واحد خالی می‌ماند، مثل قبل).
        /// </summary>
        internal static async Task FillMissingUnitTitlesAsync(IErpClient erpClient, List<SalesConsumptionEntry> entries, Dictionary<int, ItemMetadataDto> metadataByItemId)
        {
            var missing = entries.Where(e => string.IsNullOrWhiteSpace(e.UnitTitle) && e.UnitId > 0).ToList();
            if (missing.Count == 0) return;

            var titles = new Dictionary<int, string>();
            foreach (var m in metadataByItemId.Values)
            {
                if (m.UnitId > 0 && !string.IsNullOrWhiteSpace(m.UnitTitle)) titles.TryAdd(m.UnitId, m.UnitTitle);
            }

            if (missing.Any(e => !titles.ContainsKey(e.UnitId)))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(await erpClient.GetAsync("unit-of-measures"));
                    var root = doc.RootElement;
                    if (root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty("result", out var res)) root = res;
                    if (root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty("items", out var items)) root = items;
                    if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var el in root.EnumerateArray())
                        {
                            if (el.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                            if (!el.TryGetProperty("id", out var idP) || !idP.TryGetInt32(out var id)) continue;
                            if (el.TryGetProperty("title", out var tP) && tP.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                var t = tP.GetString();
                                if (!string.IsNullOrWhiteSpace(t)) titles.TryAdd(id, t!.Trim());
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[BOM] هشدار: خواندن واحدهای ERP ناموفق بود؛ واحد بعضی ردیف‌ها خالی می‌ماند: " + ex.Message);
                }
            }

            foreach (var e in missing)
            {
                if (titles.TryGetValue(e.UnitId, out var title)) e.UnitTitle = title;
            }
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
