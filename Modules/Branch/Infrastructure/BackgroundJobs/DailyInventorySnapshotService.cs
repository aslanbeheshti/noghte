using System.Text.Json;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Infrastructure.BackgroundJobs
{
    /// <summary>
    /// هر شب (۰۰:۱۰ به وقت تهران، مستقل از منطقه‌ی زمانی سرور) برای همه‌ی شعب: موجودی واقعی لحظه‌ای ERP را می‌گیرد و
    /// آن را هم به‌عنوان «موجودی واقعی پایان دیروز» (برای انحراف) و هم «موجودی ابتدای امروز» ثبت می‌کند.
    /// این تنها جایی است که OpeningQty/ActualClosingQty نوشته می‌شود — DailyLedgerService هرگز
    /// این ستون‌ها را دست نمی‌زند، تا خطای محاسبه روز به روز روی هم انباشته نشود.
    /// </summary>
    public class DailyInventorySnapshotService : Microsoft.Extensions.Hosting.BackgroundService
    {
        private static readonly TimeSpan RunAtLocalTime = new(0, 10, 0);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<DailyInventorySnapshotService> _logger;

        public DailyInventorySnapshotService(IServiceScopeFactory scopeFactory, ILogger<DailyInventorySnapshotService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var delay = GetDelayUntilNextRun();

                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (TaskCanceledException)
                {
                    break;
                }

                if (stoppingToken.IsCancellationRequested) break;

                await RunSnapshotForAllFacilitiesAsync(stoppingToken);
            }
        }

        private static TimeSpan GetDelayUntilNextRun()
        {
            // وقت تهران (TehranTime ماژول قیمت‌گذاری)، نه ساعت سرور
            var now = TehranTime.Now();
            var todayRun = now.Date + RunAtLocalTime;
            var nextRun = now < todayRun ? todayRun : todayRun.AddDays(1);
            return nextRun - now;
        }

        /// <summary>
        /// اجرای snapshot برای همه‌ی شعب. هم توسط تایمر شبانه و هم به‌صورت دستی (اکشن fallback در پنل ادمین) صدا زده می‌شود.
        /// </summary>
        public Task RunSnapshotForAllFacilitiesAsync(CancellationToken ct = default)
            => RunSnapshotForFacilitiesAsync(Facility.All, ct);

        /// <summary>همان snapshot برای فهرست مشخصی از شعب (برای تست، بدون دست زدن به Facility.All).</summary>
        internal async Task RunSnapshotForFacilitiesAsync(IEnumerable<Facility> facilities, CancellationToken ct = default)
        {
            var yesterday = TehranTime.Today().AddDays(-1);
            var today = TehranTime.Today();

            foreach (var facility in facilities)
            {
                using var scope = _scopeFactory.CreateScope();

                try
                {
                    var credentialResolver = scope.ServiceProvider.GetRequiredService<IFacilityErpCredentialResolver>();
                    var db = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
                    var erpClientFactory = scope.ServiceProvider.GetRequiredService<IErpClientFactory>();
                    var ledgerService = scope.ServiceProvider.GetRequiredService<IDailyLedgerService>();
                    var dayClosureService = scope.ServiceProvider.GetRequiredService<IDayClosureService>();

                    var user = await credentialResolver.ResolveAsync(facility.Id);
                    if (user == null)
                    {
                        _logger.LogWarning("Snapshot شبانه: شعبه {FacilityName} کاربر ERP فعالی ندارد.", facility.Name);
                        continue;
                    }

                    var yesterdayIsClosed = await dayClosureService.IsClosedAsync(facility.Id, yesterday);

                    // مطمئن می‌شویم دیروز محاسبه شده تا ClosingQty برای مقایسه با موجودی واقعی آماده باشد
                    // اگر دیروز قبلاً بسته شده، دیگر دست‌نمی‌زنیم (قفل نهایی است)
                    if (!yesterdayIsClosed)
                    {
                        var ledgerResult = await ledgerService.RunAsync(user, yesterday);
                        if (ledgerResult != null && !ledgerResult.Success)
                        {
                            // کاردکس دیروز ذخیره نشد (مثلاً رسید/حواله‌ی ناقص)؛ snapshot خودش از موجودی کامل ساخته می‌شود و ادامه دارد
                            _logger.LogWarning("Snapshot شبانه: کاردکس دیروز شعبه {FacilityName} محاسبه نشد: {Message}", facility.Name, ledgerResult.Message);
                        }
                    }

                    var erpClient = erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
                    var liveInventory = await GetLiveInventoryAsync(erpClient, facility.Id);

                    await ApplySnapshotAsync(db, facility.Id, today, yesterday, yesterdayIsClosed, liveInventory, ct);

                    await db.SaveChangesAsync(ct);
                    _logger.LogInformation("Snapshot شبانه‌ی شعبه {FacilityName} انجام شد ({Count} کالا).", facility.Name, liveInventory.Count);
                }
                catch (ErpIncompleteListException ex)
                {
                    // موجودی ناقص = ابتدای روزِ کالاهای جامانده ثبت نمی‌شود؛ هیچ چیزی برای این شعبه ذخیره نمی‌شود
                    _logger.LogError(ex, "Snapshot شبانه‌ی شعبه {FacilityName} ({FacilityId}) ذخیره نشد: فهرست موجودی ERP کامل خوانده نشد ({Reason})",
                        facility.Name, facility.Id, ex.Message);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "خطا در snapshot شبانه‌ی شعبه {FacilityName}", facility.Name);
                }
            }
        }

        /// <summary>
        /// نسخه‌ی دستیِ تاریخ‌دار: برخلاف snapshot شبانه (که همیشه روی «امروز واقعی سیستم» قفل است)،
        /// این متد می‌تواند موجودی هر روز گذشته را از endpoint تاریخ‌دار ERP
        /// (inventory-items/qty/product-feature-applicabily?Date=...) بگیرد و «ابتدای asOfDate» /
        /// «پایان واقعیِ روز قبل از آن» را reconcile کند — برای جبران روزهایی که snapshot شبانه جا افتاده.
        /// </summary>
        public Task<List<string>> ReconcileDateForAllFacilitiesAsync(DateOnly asOfDate, CancellationToken ct = default)
            => ReconcileDateForFacilitiesAsync(Facility.All, asOfDate, ct);

        /// <summary>همان reconcile برای فهرست مشخصی از شعب (برای تست، بدون دست زدن به Facility.All).</summary>
        internal async Task<List<string>> ReconcileDateForFacilitiesAsync(IEnumerable<Facility> facilities, DateOnly asOfDate, CancellationToken ct = default)
        {
            var yesterday = asOfDate.AddDays(-1);
            var today = asOfDate;
            var messages = new List<string>();

            foreach (var facility in facilities)
            {
                using var scope = _scopeFactory.CreateScope();

                try
                {
                    var credentialResolver = scope.ServiceProvider.GetRequiredService<IFacilityErpCredentialResolver>();
                    var db = scope.ServiceProvider.GetRequiredService<BranchDbContext>();
                    var erpClientFactory = scope.ServiceProvider.GetRequiredService<IErpClientFactory>();
                    var ledgerService = scope.ServiceProvider.GetRequiredService<IDailyLedgerService>();
                    var dayClosureService = scope.ServiceProvider.GetRequiredService<IDayClosureService>();

                    var user = await credentialResolver.ResolveAsync(facility.Id);
                    if (user == null)
                    {
                        messages.Add(facility.Name + ": کاربر ERP فعالی ندارد.");
                        continue;
                    }

                    var yesterdayIsClosed = await dayClosureService.IsClosedAsync(facility.Id, yesterday);
                    if (!yesterdayIsClosed)
                    {
                        var ledgerResult = await ledgerService.RunAsync(user, yesterday);
                        if (ledgerResult != null && !ledgerResult.Success)
                        {
                            messages.Add(facility.Name + ": کاردکس روز قبل محاسبه نشد — " + ledgerResult.Message);
                        }
                    }

                    var erpClient = erpClientFactory.CreateForBranch(user.ErpUsername, user.ErpPasswordDecrypted);
                    var liveInventory = await GetInventoryAsOfDateAsync(erpClient, facility.Id, today);

                    await ApplySnapshotAsync(db, facility.Id, today, yesterday, yesterdayIsClosed, liveInventory, ct);

                    await db.SaveChangesAsync(ct);
                    messages.Add(facility.Name + ": " + liveInventory.Count.ToString() + " کالا reconcile شد.");
                }
                catch (ErpIncompleteListException ex)
                {
                    // موجودی تاریخ‌دار ناقص: reconcile این شعبه ذخیره نمی‌شود
                    _logger.LogError(ex, "Reconcile شعبه {FacilityName} ({FacilityId}) برای {Date} ذخیره نشد: فهرست موجودی ERP کامل خوانده نشد ({Reason})",
                        facility.Name, facility.Id, asOfDate.ToString("yyyy-MM-dd"), ex.Message);
                    messages.Add(facility.Name + ": ذخیره نشد — " + ErpPagedReader.IncompleteWarning + " (" + ex.Message + ")");
                }
                catch (Exception ex)
                {
                    messages.Add(facility.Name + ": خطا - " + ex.Message);
                }
            }

            return messages;
        }

        private static async Task ApplySnapshotAsync(
            BranchDbContext db,
            int facilityId,
            DateOnly today,
            DateOnly yesterday,
            bool yesterdayIsClosed,
            Dictionary<int, LiveInventoryItem> liveInventory,
            CancellationToken ct)
        {
            var yesterdayRows = await db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate == yesterday)
                .ToListAsync(ct);
            var yesterdayByItem = yesterdayRows.ToDictionary(r => r.ItemId);

            var todayRows = await db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate == today)
                .ToListAsync(ct);
            var todayByItem = todayRows.ToDictionary(r => r.ItemId);

            foreach (var kvp in liveInventory)
            {
                var itemId = kvp.Key;
                var meta = kvp.Value;

                if (!yesterdayIsClosed && yesterdayByItem.TryGetValue(itemId, out var yRow))
                {
                    yRow.ActualClosingQty = meta.OnHandQty;
                    yRow.VarianceQty = meta.OnHandQty - yRow.ClosingQty;
                    yRow.ReconciledAt = DateTime.UtcNow;
                    if (string.IsNullOrEmpty(yRow.ItemName)) yRow.ItemName = meta.Name;
                }

                if (todayByItem.TryGetValue(itemId, out var tRow))
                {
                    tRow.OpeningQty = meta.OnHandQty;
                    tRow.OpeningSourcedFromSnapshotAt = DateTime.UtcNow;
                    if (string.IsNullOrEmpty(tRow.ItemName)) tRow.ItemName = meta.Name;
                    if (tRow.UnitId == 0) tRow.UnitId = meta.UnitId;
                    if (string.IsNullOrEmpty(tRow.UnitTitle)) tRow.UnitTitle = meta.UnitTitle;
                    if (tRow.CategoryId == null) { tRow.CategoryId = meta.CategoryId; tRow.CategoryTitle = meta.CategoryTitle; }
                    if (tRow.ProductId == null) { tRow.ProductId = meta.ProductId; tRow.ProductTitle = meta.ProductTitle; }
                }
                else
                {
                    db.DailyInventoryLedgerEntries.Add(new DailyInventoryLedgerEntry
                    {
                        FacilityId = facilityId,
                        ItemId = itemId,
                        ItemName = meta.Name,
                        UnitId = meta.UnitId,
                        UnitTitle = meta.UnitTitle,
                        CategoryId = meta.CategoryId,
                        CategoryTitle = meta.CategoryTitle,
                        ProductId = meta.ProductId,
                        ProductTitle = meta.ProductTitle,
                        LedgerDate = today,
                        OpeningQty = meta.OnHandQty,
                        OpeningSourcedFromSnapshotAt = DateTime.UtcNow
                    });
                }
            }
        }

        internal static async Task<Dictionary<int, LiveInventoryItem>> GetLiveInventoryAsync(IErpClient erpClient, int facilityId)
        {
            var result = new Dictionary<int, LiveInventoryItem>();
            // همه‌ی صفحه‌ها (قبلاً فقط صفحه‌ی اول ۲۰۰۰تایی)؛ فهرست ناقص هرگز به‌عنوان snapshot ذخیره نمی‌شود
            var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erpClient, facilityId);
            if (!read.Complete)
                throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            var rows = read.Rows;

            foreach (var el in rows)
            {
                if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp)) continue;
                var itemId = idProp.GetInt32();

                var item = new LiveInventoryItem();
                if (el.TryGetProperty("productTitle", out var nameProp)) item.Name = nameProp.GetString() ?? "";
                if (el.TryGetProperty("unitId", out var unitIdProp)) item.UnitId = unitIdProp.GetInt32();
                if (el.TryGetProperty("unitTitle", out var unitTitleProp)) item.UnitTitle = unitTitleProp.GetString() ?? "";
                if (el.TryGetProperty("categoryId", out var catIdProp)) item.CategoryId = catIdProp.GetInt32();
                if (el.TryGetProperty("categoryTitle", out var catTitleProp)) item.CategoryTitle = catTitleProp.GetString();
                if (el.TryGetProperty("productId", out var prodIdProp)) item.ProductId = prodIdProp.GetInt32();
                if (el.TryGetProperty("productTitle", out var prodTitleProp)) item.ProductTitle = prodTitleProp.GetString();
                if (el.TryGetProperty("onHandQty", out var qtyProp)) item.OnHandQty = qtyProp.GetDecimal();

                result[itemId] = item;
            }

            return result;
        }

        /// <summary>
        /// نسخه‌ی تاریخ‌دار: از endpoint inventory-items/qty/product-feature-applicabily?Date=...
        /// می‌خواند که برخلاف inventory-items معمولی (فقط «الان»)، می‌تواند موجودی هر روز گذشته را برگرداند.
        /// این endpoint فیلد unitId ندارد (فقط unitTitle) — UnitId برای ردیف‌های جدید صفر می‌ماند تا بعداً
        /// از مسیر مصرف/BOM پر شود.
        /// </summary>
        internal static async Task<Dictionary<int, LiveInventoryItem>> GetInventoryAsOfDateAsync(IErpClient erpClient, int facilityId, DateOnly date)
        {
            var result = new Dictionary<int, LiveInventoryItem>();
            var path = "inventory-items/qty/product-feature-applicabily?FacilityId=" + facilityId.ToString() +
                       "&Date=" + date.ToString("yyyy-MM-dd") + "T00:00:00";
            // همه‌ی صفحه‌ها (قبلاً فقط صفحه‌ی اول ۲۰۰۰تایی)؛ فهرست ناقص هرگز reconcile نمی‌شود
            var read = await ErpPagedReader.ReadAllAsync(
                erpClient, path, ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
                new ErpPagedReader.Options { ThrowOnFailure = false });
            if (!read.Complete)
                throw new ErpIncompleteListException(read.IncompleteReason ?? ErpPagedReader.IncompleteWarning);
            var rows = read.Rows;

            foreach (var el in rows)
            {
                if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp)) continue;
                var itemId = idProp.GetInt32();

                var item = new LiveInventoryItem();
                if (el.TryGetProperty("productTitle", out var nameProp)) item.Name = nameProp.GetString() ?? "";
                if (el.TryGetProperty("unitTitle", out var unitTitleProp)) item.UnitTitle = unitTitleProp.GetString() ?? "";
                if (el.TryGetProperty("categoryId", out var catIdProp)) item.CategoryId = catIdProp.GetInt32();
                if (el.TryGetProperty("categoryTitle", out var catTitleProp)) item.CategoryTitle = catTitleProp.GetString();
                if (el.TryGetProperty("productId", out var prodIdProp)) item.ProductId = prodIdProp.GetInt32();
                if (el.TryGetProperty("productTitle", out var prodTitleProp)) item.ProductTitle = prodTitleProp.GetString();
                if (el.TryGetProperty("onHandQty", out var qtyProp)) item.OnHandQty = qtyProp.GetDecimal();

                result[itemId] = item;
            }

            return result;
        }

        internal class LiveInventoryItem
        {
            public string Name { get; set; } = string.Empty;
            public int UnitId { get; set; }
            public string UnitTitle { get; set; } = string.Empty;
            public int? CategoryId { get; set; }
            public string? CategoryTitle { get; set; }
            public int? ProductId { get; set; }
            public string? ProductTitle { get; set; }
            public decimal OnHandQty { get; set; }
        }
    }
}
