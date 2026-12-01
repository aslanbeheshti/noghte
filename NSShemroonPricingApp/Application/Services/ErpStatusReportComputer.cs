using System.Globalization;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;

namespace NSShemroonPricingApp.Application.Services
{
    public sealed class ErpStatusComputeOptions
    {
        public string PeriodType { get; init; } = Domain.Entities.ErpStatusPeriodTypes.Month;
        public DateOnly From { get; init; }
        public DateOnly To { get; init; }
        /// <summary>امروز تهران (لحظه‌ی محاسبه)</summary>
        public DateOnly Today { get; init; }
        public string TypeRaw { get; init; } = "1";
        public string TypeSemi { get; init; } = "2";
        public string TypeFinal { get; init; } = "3";
        /// <summary>انبار مرکزی (انبار مبنای تنظیمات)</summary>
        public int? CentralFacilityId { get; init; }
        /// <summary>انبارهای ERP که در dbo.Branches شعبه‌اند (وقتی انبار مرکزی معلوم نیست)</summary>
        public IReadOnlySet<int> BranchFacilityIds { get; init; } = new HashSet<int>();
        public string By { get; init; } = string.Empty;
        /// <summary>فاز ۲: آستانه‌ی «دیرکرد» حواله‌ی انتقال بدون رسید (روز تقویمی؛ تنظیم ErpStatusLateTransferDays)</summary>
        public int LateTransferDays { get; init; } = PricingSettings.DefaultErpStatusLateTransferDays;
        /// <summary>فاز ۳: تعریف فلوها (تنظیم ErpStatusFlows یا پیش‌فرض)</summary>
        public ErpStatusFlowConfig Flows { get; init; } = ErpStatusFlowConfig.Defaults();
        /// <summary>فاز ۳: تعریف فلوها از تنظیمات نبود و پیش‌فرض به کار رفت</summary>
        public bool FlowsDefault { get; init; } = true;
        /// <summary>فقط آزمون: پیش از هر بخش فاز ۲ و ۳ با کلید بخش (links / gaps / notes / diagram / plans / flows / sales) صدا زده می‌شود</summary>
        internal Action<string>? AnalysisHook { get; init; }
    }

    /// <summary>
    /// محاسبه‌ی «گزارش وضعیت ERP» (فاز ۱: کاشی‌ها و بخش‌های ۳ و ۸ تا ۱۳) فقط با GETهای <see cref="IErpReader"/>.
    /// سندها بر اساس تاریخ خودشان (OccuredOn/Date، روز تهران) در دوره شمرده می‌شوند؛ داده‌های پایه و موجودی «لحظه‌ی محاسبه» هستند.
    /// خطای کلی ERP (شبکه، timeout، 401/403/5xx) بالا می‌رود و کل اجرا ناموفق می‌شود؛ خطای غیرکلی یک بخش فقط هشدار همان بخش است.
    /// </summary>
    public static class ErpStatusReportComputer
    {
        public const string EnumTxStatus = "INVENTORY-TRANSACTION-STATUS-TYPE";
        public const string EnumReceiptPurpose = "RECEIPT-PURPOSE-TYPE";
        public const string EnumIssuancePurpose = "ISSUANCE-PURPOSE-TYPE";
        public const string EnumPlanStatus = "PLAN-STATUS-TYPE";
        public const string EnumProductionStatus = "PRODUCTION-STATUS-TYPE";
        public const string EnumInvoiceStatus = "INVOICE-STATUS-TYPE";
        public const string EnumPurchaseOrderStatus = "PURCHASE-ORDER-STATUS-TYPE";
        public const string EnumRequirementStatus = "REQUIREMENT-STATUS-TYPE";
        public const string EnumBomType = "BILL-OF-MATERIAL-TYPE";
        public const string EnumPartyType = "PARTY-TYPE";
        public const string EnumProductType = "PRODUCT-TYPE";

        /// <summary>«تأییدشده» در سندهای انبار و صورتحساب خرید (همان ثابت حواله‌ها و کش فاکتور خرید)</summary>
        public const int Confirmed = ErpIssuanceStatuses.Approved;

        /// <summary>رسیدهای بعد از پایان دوره (برای پیوند «حواله انتقال ← رسید») حداکثر این تعداد روز خوانده می‌شوند</summary>
        public const int MaxLaterReceiptDays = 31;

        /// <summary>سقف خواندن جزئیات صورتحساب (purchase-invoices/{id}) وقتی فهرست سطر یا رسیدهای متصل را نمی‌دهد</summary>
        public const int MaxInvoiceDetailFetches = 600;

        internal static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static string K(int code) => code.ToString(CultureInfo.InvariantCulture);
        private static int Lines(ErpDocHeader d) => d.Items?.Count ?? 0;

        public static async Task<ErpStatusPayload> ComputeAsync(IErpReader erp, ErpStatusComputeOptions o, IProgress<PricingProgress>? progress = null, CancellationToken ct = default)
        {
            var p = new ErpStatusPayload
            {
                PeriodType = o.PeriodType,
                From = Iso(o.From),
                To = Iso(o.To),
                IsCurrent = o.Today >= o.From && o.Today <= o.To,
                DataThrough = Iso(o.To < o.Today ? o.To : o.Today),
                AsOf = Iso(o.Today),
                ComputedAt = DateTime.UtcNow,
                ComputedBy = o.By
            };
            // ۱۸ گام ثابت؛ خواندن سطرهای صورتحساب از جزئیات فقط وقتی لازم است یک گام اضافه می‌کند
            var total = 18;
            var step = 0;
            void Report(string m) => progress?.Report(new PricingProgress { Message = m, Done = ++step, Total = total });

            async Task<T?> Try<T>(string section, Func<Task<T>> f) where T : class
            {
                ct.ThrowIfCancellationRequested();
                try { return await f(); }
                catch (ErpException ex) when (!ex.IsFatal)
                {
                    p.Warnings.Add("«" + section + "» از ERP خوانده نشد: " + ex.Message);
                    return null;
                }
                catch (JsonException ex)
                {
                    p.Warnings.Add("«" + section + "» از ERP قابل خواندن نبود: " + ex.Message);
                    return null;
                }
            }

            // ---------- برچسب‌ها (enums) ----------
            Report("خواندن برچسب وضعیت‌ها و هدف‌های سند از ERP");
            var txStatus = await erp.GetEnumAsync(EnumTxStatus, ct);
            var recPurpose = await erp.GetEnumAsync(EnumReceiptPurpose, ct);
            var issPurpose = await erp.GetEnumAsync(EnumIssuancePurpose, ct);

            // ---------- داده‌های پایه ----------
            Report("خواندن انبارها");
            var facilities = await Try("انبارها", () => erp.GetFacilitiesAsync(ct));
            Report("خواندن کالاها و PFAها");
            var products = await Try("کالاها", () => erp.GetProductsAsync(ct));
            var pfas = await Try("کالاهای قابل موجودی (PFA)", () => erp.GetPfasAsync(ct));
            Report("خواندن BOMهای فعال");
            var boms = await Try("BOM", () => erp.GetBomInfosAsync(o.Today, ct));
            Report("خواندن دسته‌ها، بارکدها، ویژگی‌ها و واحدها");
            var categories = await Try("دسته کالا", () => erp.GetMasterListAsync(ErpMasterKind.Categories, ct));
            var barcodes = await Try("بارکد", () => erp.GetMasterListAsync(ErpMasterKind.Barcodes, ct));
            var features = await Try("ویژگی کالا", () => erp.GetMasterListAsync(ErpMasterKind.ProductFeatures, ct));
            var units = await Try("واحد اندازه‌گیری", () => erp.GetMasterListAsync(ErpMasterKind.Units, ct));
            Report("خواندن طرف حساب‌ها و دوره‌های مالی");
            var parties = await Try("طرف حساب", () => erp.GetPartiesAsync(ct));
            var periods = await Try("دوره مالی", () => erp.GetFinancialPeriodsAsync(ct));
            Report("خواندن ردیف‌های موجودی همه‌ی انبارها");
            var inventory = await Try("موجودی انبارها", () => erp.GetAllInventoryItemsAsync(ct));

            // ---------- اسناد دوره ----------
            async Task<ErpDocList?> Docs(string title, ErpDocKind kind)
            {
                Report("خواندن " + title + " دوره");
                var list = await Try(title, () => erp.GetDocumentsAsync(kind, o.From, o.To, ct));
                if (list is { Undated: > 0 })
                    p.Warnings.Add(list.Undated.ToString(CultureInfo.InvariantCulture) + " سند در «" + title + "» تاریخ خالی یا ناخوانا داشت و شمرده نشد.");
                return list;
            }
            var receipts = await Docs("رسیدها", ErpDocKind.Receipts);
            var issuances = await Docs("حواله‌ها", ErpDocKind.Issuances);
            var invoices = await Docs("صورتحساب‌های خرید", ErpDocKind.PurchaseInvoices);
            var returned = await Docs("صورتحساب‌های مرجوعی خرید", ErpDocKind.ReturnedPurchaseInvoices);
            var productions = await Docs("سندهای تولید", ErpDocKind.Productions);
            var plans = await Docs("برنامه‌های تولید", ErpDocKind.Plans);
            var adjustments = await Docs("تعدیل‌های انبار", ErpDocKind.Adjustments);
            var requirements = await Docs("نیازمندی‌های تأمین", ErpDocKind.Requirements);
            var orders = await Docs("سفارش‌های خرید", ErpDocKind.PurchaseOrders);
            var sales = await Docs("آیتم‌های فروش", ErpDocKind.SalesItems);

            // فاز ۲: رسیدها و صورتحساب‌های خرید بعد از دوره تا امروز (حداکثر ۳۱ روز) — فقط برای پیوند (نه شمارش):
            // حواله/رسید خرید آخر دوره که بعداً رسید/صورتحساب گرفته گپ نیست
            ErpDocList? laterReceipts = null;
            ErpDocList? laterInvoices = null;
            if (o.To < o.Today && receipts != null)
            {
                var lt = o.To.AddDays(MaxLaterReceiptDays) < o.Today ? o.To.AddDays(MaxLaterReceiptDays) : o.Today;
                total++;
                Report("خواندن رسیدهای بعد از دوره (برای پیوند حواله‌های انتقال)");
                laterReceipts = await Try("رسیدهای بعد از دوره", () => erp.GetDocumentsAsync(ErpDocKind.Receipts, o.To.AddDays(1), lt, ct));
                if (invoices != null)
                {
                    total++;
                    Report("خواندن صورتحساب‌های خرید بعد از دوره (برای پیوند رسیدهای خرید)");
                    laterInvoices = await Try("صورتحساب‌های خرید بعد از دوره", () => erp.GetDocumentsAsync(ErpDocKind.PurchaseInvoices, o.To.AddDays(1), lt, ct));
                }
            }

            // سطرها و رسیدهای متصل صورتحساب خرید: اگر فهرست نداد، از جزئیات هر صورتحساب (GET purchase-invoices/{id})،
            // جداگانه تا سقف برای سطرها و برای رسیدهای متصل
            int? invoiceLines = null;
            var invoiceLinksKnown = false;
            var invoiceItemsKnown = false;
            var linkUnknownCount = 0;
            var linksOverCap = false;
            List<ErpDocHeader> laterApproved = (laterInvoices ?? new()).Where(i => i.Status == Confirmed).ToList();
            if (invoices != null)
            {
                var approvedAll = invoices.Where(i => i.Status == Confirmed).Concat(laterApproved).ToList();
                // فهرست ERP شاید inventoryTransactions را پر نکند: اگر هیچ صورتحساب تأییدشده‌ای در فهرست رسید متصل ندارد، از جزئیات خوانده می‌شود
                var listHasLinks = approvedAll.Any(i => i.InventoryTransactions is { Count: > 0 });
                var linesNeed = invoices.Concat(laterApproved).Where(i => i.Items == null).ToHashSet(ReferenceEqualityComparer.Instance);
                var linksNeed = approvedAll.Where(i => i.InventoryTransactions == null || !listHasLinks).ToHashSet(ReferenceEqualityComparer.Instance);
                var linesOver = linesNeed.Count > MaxInvoiceDetailFetches;
                linksOverCap = linksNeed.Count > MaxInvoiceDetailFetches;
                var linkFailed = linksOverCap ? linksNeed.Count : 0;
                if (linesOver)
                    p.Warnings.Add("فهرست صورتحساب‌های خرید سطرها را نداد و " + linesNeed.Count.ToString(CultureInfo.InvariantCulture) +
                                   " صورتحساب بیش از سقف " + MaxInvoiceDetailFetches.ToString(CultureInfo.InvariantCulture) + " خواندن جزئیات است؛ تعداد ردیف‌ها نامعلوم است.");
                var fetch = (linesOver ? Enumerable.Empty<object>() : linesNeed).Concat(linksOverCap ? Enumerable.Empty<object>() : linksNeed)
                    .Distinct(ReferenceEqualityComparer.Instance).Cast<ErpDocHeader>().ToList();
                if (fetch.Count > 0)
                {
                    total++;
                    Report("خواندن جزئیات صورتحساب‌های خرید (سطرها و رسیدهای متصل)");
                    var lineFailed = 0;
                    using var gate = new SemaphoreSlim(6);
                    await Task.WhenAll(fetch.Select(async inv =>
                    {
                        var forLines = !linesOver && linesNeed.Contains(inv);
                        var forLinks = !linksOverCap && linksNeed.Contains(inv);
                        ErpPurchaseInvoice? detail = null;
                        await gate.WaitAsync(ct);
                        try { detail = await erp.GetPurchaseInvoiceAsync(inv.Id, ct); }
                        // یک صورتحساب ناخوانا کل اجرا را خراب نمی‌کند: ردیف‌ها و پیوندهایش «نامعلوم» می‌شوند
                        catch (JsonException) { }
                        catch (ErpException ex) when (!ex.IsFatal) { }
                        finally { gate.Release(); }
                        if (detail == null)
                        {
                            if (forLines) Interlocked.Increment(ref lineFailed);
                            if (forLinks) Interlocked.Increment(ref linkFailed);
                            return;
                        }
                        if (forLines)
                        {
                            if (detail.Items == null) Interlocked.Increment(ref lineFailed);
                            else inv.Items = detail.Items.Select(it => JsonSerializer.SerializeToElement(it, ErpStatusReportStore.Json)).ToList();
                        }
                        // جزئیات خوانده شد: نبودِ inventoryTransactions یعنی رسید متصلی ندارد
                        if (forLinks) inv.InventoryTransactions = detail.InventoryTransactions ?? new();
                    }));
                    if (lineFailed > 0) p.Warnings.Add("سطرهای برخی صورتحساب‌های خرید از ERP خوانده نشد؛ تعداد ردیف‌ها نامعلوم است.");
                }
                if (invoices.All(i => i.Items != null)) invoiceLines = invoices.Sum(Lines);
                invoiceItemsKnown = approvedAll.All(i => i.Items != null);
                invoiceLinksKnown = linkFailed == 0 && approvedAll.All(i => i.InventoryTransactions != null);
                linkUnknownCount = linkFailed > 0 ? linkFailed : approvedAll.Count(i => i.InventoryTransactions == null);
            }

            // پشتیبان: رسیدهای خرید بدون صورتحساب از فیلتر NotInvoiced خود ERP (یک GET صفحه‌بندی‌شده)
            HashSet<int>? notInvoiced = null;
            if (invoices != null && receipts != null && !invoiceLinksKnown)
            {
                total++;
                Report("خواندن رسیدهای خرید بدون صورتحساب");
                notInvoiced = (await Try<ErpDocList>("رسیدهای خرید بدون صورتحساب", async () => (await erp.GetNotInvoicedReceiptsAsync(o.From, o.To, ct))!))?.Select(r => r.Id).ToHashSet();
                var head = "رسیدهای متصل به " + linkUnknownCount.ToString(CultureInfo.InvariantCulture) + " صورتحساب خرید از ERP خوانده نشد" +
                           (linksOverCap ? " (بیش از سقف " + MaxInvoiceDetailFetches.ToString(CultureInfo.InvariantCulture) + " جزئیات)" : "");
                p.Warnings.Add(notInvoiced != null
                    ? head + "؛ پیوند «رسید خرید ← صورتحساب» از پرچم «بدون صورتحساب» فعلی ERP شمرده شد (نه صورتحساب‌های تأییدشده‌ی دوره) و تطبیق ردیف‌های رسید و صورتحساب «محاسبه نشد»."
                    : head + " و فیلتر «بدون صورتحساب» ERP هم خوانده نشد؛ پیوند «رسید خرید ← صورتحساب» و تطبیق ردیف‌ها «محاسبه نشد».");
            }
            var planStatus = plans is { Count: > 0 } ? await erp.GetEnumAsync(EnumPlanStatus, ct) : null;

            Report("شمارش و ساخت گزارش");
            ct.ThrowIfCancellationRequested();

            // ---------- برچسب‌ها ----------
            p.Statuses = Labels(txStatus, (receipts ?? new()).Concat(issuances ?? new()).Concat(adjustments ?? new()).Select(d => (d.Status, d.StatusName)), "وضعیت ")
                .OrderBy(s => s.Code == Confirmed ? 0 : 1).ThenBy(s => s.Code).ToList();
            p.ReceiptPurposes = Labels(recPurpose, (receipts ?? new()).Select(d => (d.Purpose, d.PurposeTitle)), "هدف ");
            p.IssuancePurposes = Labels(issPurpose, (issuances ?? new()).Select(d => (d.Purpose, d.PurposeTitle)), "هدف ");

            // ---------- انبارها و شعب (بخش ۳) ----------
            if (facilities != null)
            {
                // شناسه‌ی تکراری در فهرست ERP: یک بار
                var unique = facilities.GroupBy(f => f.Id).Select(g => g.First()).ToList();
                var central = o.CentralFacilityId is { } cid ? unique.FirstOrDefault(f => f.Id == cid) : null;
                var centralBranch = Clean(central?.BranchTitle);
                // فاز ۳: انبارهای «سایر» تنظیم فلوها (مثل ضایعات ۱۰۴۳) فقط به جای «انبار تولید» (هم‌شعبه‌ی انبار مرکزی) «سایر» می‌شوند؛
                // انبار مرکزی و انبارهای شعبه‌ی dbo.Branches هرگز
                var excluded = (o.Flows.ExcludedFacilities ?? new()).ToHashSet();
                p.Facilities = unique.OrderBy(f => f.Id).Select(f => new ErpStatusFacility
                {
                    Id = f.Id,
                    Title = Clean(f.Title) ?? ("#" + K(f.Id)),
                    BranchTitle = Clean(f.BranchTitle) ?? string.Empty,
                    Kind = central != null && f.Id == central.Id ? ErpFacilityKinds.Central
                        : centralBranch != null && Clean(f.BranchTitle) == centralBranch
                            ? (excluded.Contains(f.Id) && !o.BranchFacilityIds.Contains(f.Id) ? ErpFacilityKinds.Other : ErpFacilityKinds.Production)
                        : o.BranchFacilityIds.Contains(f.Id) ? ErpFacilityKinds.Branch
                        : ErpFacilityKinds.Other
                }).ToList();
                p.Branches = p.Facilities.GroupBy(f => f.BranchTitle.Length > 0 ? f.BranchTitle : "بدون شعبه")
                    .Select(g => new ErpStatusBranch { Title = g.Key, Facilities = g.Select(f => f.Title).ToList() })
                    .OrderByDescending(b => b.Title == centralBranch).ThenBy(b => b.Title, StringComparer.Ordinal).ToList();
            }
            var facTitle = (p.Facilities ?? new()).ToDictionary(f => f.Id, f => f.Title);
            var facKind = (p.Facilities ?? new()).ToDictionary(f => f.Id, f => f.Kind);

            // ---------- رسیدها و حواله‌ها (بخش‌های ۱۰ و ۱۱) ----------
            if (receipts != null) p.Receipts = DocTable(receipts, p.ReceiptPurposes);
            if (issuances != null)
            {
                p.Issuances = DocTable(issuances, p.IssuancePurposes);
                var transfers = issuances.Where(i => i.Purpose == ErpIssuancePurposes.Transfer).ToList();
                p.TransferMatrix = transfers.GroupBy(t => (From: t.FacilityId ?? 0, To: t.DestinationFacilityId ?? 0))
                    .Select(g => new ErpStatusTransferCell { From = g.Key.From, To = g.Key.To, Total = g.Count(), Confirmed = g.Count(t => t.Status == Confirmed) })
                    .OrderBy(c => c.From).ThenBy(c => c.To).ToList();
                var dest = new ErpStatusTransferDest();
                foreach (var t in transfers.Where(t => t.Status == Confirmed))
                {
                    var kind = t.DestinationFacilityId is { } d && facKind.TryGetValue(d, out var k) ? k : ErpFacilityKinds.Other;
                    if (kind == ErpFacilityKinds.Branch) dest.Branches++;
                    else if (kind == ErpFacilityKinds.Production) dest.Production++;
                    else if (kind == ErpFacilityKinds.Central) dest.Central++;
                    else dest.Other++;
                }
                p.TransferDestinations = dest;
                p.Tiles.Transfers = transfers.Count;
                p.Tiles.TransfersConfirmed = transfers.Count(t => t.Status == Confirmed);
            }
            if (receipts != null || issuances != null)
            {
                var noFacility = (receipts ?? new()).Concat(issuances ?? new()).Count(d => d.FacilityId is null or <= 0);
                if (noFacility > 0)
                    p.Warnings.Add(noFacility.ToString(CultureInfo.InvariantCulture) + " رسید/حواله انبار نداشت و در «ورودی‌ها و خروجی‌های هر انبار» نیامد.");
                var ids = (receipts ?? new()).Select(r => r.FacilityId ?? 0).Concat((issuances ?? new()).Select(i => i.FacilityId ?? 0))
                    .Concat(facTitle.Keys).Where(id => id > 0).Distinct();
                p.WarehouseFlows = ids.Select(id =>
                {
                    var rc = (receipts ?? new()).Where(r => r.FacilityId == id && r.Status == Confirmed).ToList();
                    var ic = (issuances ?? new()).Where(i => i.FacilityId == id && i.Status == Confirmed).ToList();
                    return new ErpStatusWarehouseRow
                    {
                        FacilityId = id,
                        Title = facTitle.TryGetValue(id, out var t) ? t : FirstTitle(receipts, issuances, id),
                        Receipts = rc.GroupBy(r => K(r.Purpose ?? 0)).ToDictionary(g => g.Key, g => g.Count()),
                        ReceiptsTotal = rc.Count,
                        Issuances = ic.GroupBy(i => K(i.Purpose ?? 0)).ToDictionary(g => g.Key, g => g.Count()),
                        IssuancesTotal = ic.Count
                    };
                }).OrderByDescending(w => w.ReceiptsTotal + w.IssuancesTotal).ThenBy(w => w.FacilityId).ToList();
            }

            // ---------- کاشی‌ها ----------
            var typeLabel = TypeLabels(await erp.GetEnumAsync(EnumProductType, ct), o);
            if (products != null)
            {
                p.Tiles.Products = products.Count;
                p.Tiles.ProductsRaw = products.Count(x => K(x.Type) == o.TypeRaw);
                p.Tiles.ProductsSemi = products.Count(x => K(x.Type) == o.TypeSemi);
                p.Tiles.ProductsFinal = products.Count(x => K(x.Type) == o.TypeFinal);
            }
            if (boms != null) p.Tiles.Boms = boms.Count;
            if (receipts != null) { p.Tiles.Receipts = receipts.Count; p.Tiles.ReceiptLines = receipts.Sum(Lines); }
            if (issuances != null) { p.Tiles.Issuances = issuances.Count; p.Tiles.IssuanceLines = issuances.Sum(Lines); }
            if (invoices != null) { p.Tiles.PurchaseInvoices = invoices.Count; p.Tiles.PurchaseInvoiceLines = invoiceLines; }
            if (plans != null) { p.Tiles.Plans = plans.Count; p.Tiles.PlanLines = plans.Sum(Lines); }
            if (productions != null) { p.Tiles.Productions = productions.Count; p.Tiles.ProductionLines = productions.Sum(Lines); }

            // ---------- داده‌های پایه (بخش ۸) ----------
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "products", Title = "کالا/محصول (Product)", Count = products?.Count,
                Parts = products == null ? new() : products.GroupBy(x => K(x.Type)).OrderBy(g => TypeOrder(g.Key, o)).ThenBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new ErpStatusPart { Label = typeLabel(g.Key), Count = g.Count() }).ToList()
            });
            p.MasterData.Add(new ErpStatusMasterRow { Key = "categories", Title = "دسته کالا", Count = categories?.Count });
            var pfaProducts = pfas?.Select(x => x.ProductId).ToHashSet();
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "pfas", Title = "کالای قابل موجودی (PFA)", Count = pfas?.Count,
                Parts = pfas == null || products == null ? new() : new List<ErpStatusPart>
                {
                    new() { Label = "کالای بدون PFA", Count = products.Count(x => !pfaProducts!.Contains(x.Id)) }
                }
            });
            p.MasterData.Add(new ErpStatusMasterRow { Key = "barcodes", Title = "بارکد", Count = barcodes?.Count });
            p.MasterData.Add(new ErpStatusMasterRow { Key = "features", Title = "ویژگی کالا (Product Feature)", Count = features?.Count });
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "units", Title = "واحد اندازه‌گیری", Count = units?.Count,
                Parts = units == null ? new() : units.Select(u => new ErpStatusPart { Label = Clean(u.Title) ?? Clean(u.Code) ?? ("#" + K(u.Id)) }).ToList()
            });
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "facilities", Title = "انبار / مکان (Facility)", Count = facilities?.Count,
                Parts = p.Branches == null ? new() : new List<ErpStatusPart> { new() { Label = "شعبه", Count = p.Branches.Count } }
            });
            var partyEnum = parties != null && parties.Any(x => Clean(x.TypeName) == null) ? await erp.GetEnumAsync(EnumPartyType, ct) : null;
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "parties", Title = "طرف حساب (Party)", Count = parties?.Count,
                Parts = parties == null ? new() : Labels(partyEnum, parties.Select(x => (x.Type, x.TypeName)), "نوع ")
                    .Select(l => new ErpStatusPart { Label = l.Title, Count = parties.Count(x => (x.Type ?? 0) == l.Code) }).Where(x => x.Count > 0).ToList()
            });
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "periods", Title = "دوره مالی", Count = periods?.Count,
                Parts = periods == null ? new() : periods.Select(x => new ErpStatusPart { Label = Clean(x.Title) ?? ("#" + K(x.Id)) }).ToList()
            });
            p.MasterData.Add(new ErpStatusMasterRow
            {
                Key = "inventory", Title = "ردیف موجودی (Inventory Item)", Count = inventory?.Count,
                Parts = inventory == null ? new() : new List<ErpStatusPart>
                {
                    new() { Label = "ردیف با موجودی مثبت", Count = inventory.Count(i => i.OnHandQty > 0) },
                    new() { Label = "کالا (PFA) دارای موجودی مثبت", Count = inventory.Where(i => i.OnHandQty > 0 && i.PfaId != null).Select(i => i.PfaId!.Value).Distinct().Count() },
                    new() { Label = "ردیف با موجودی منفی", Count = inventory.Count(i => i.OnHandQty < 0) }
                }
            });

            // ---------- BOM (بخش ۹) ----------
            List<ErpEnumOption>? bomEnum = null;
            if (boms != null)
            {
                bomEnum = await erp.GetEnumAsync(EnumBomType, ct);
                p.Bom = new ErpStatusBomSection
                {
                    Total = boms.Count,
                    ByType = Labels(bomEnum, boms.Select(b => (b.Type, (string?)null)), "نوع ")
                        .Select(l => new ErpStatusPart { Label = l.Title, Count = boms.Count(b => (b.Type ?? 0) == l.Code) }).Where(x => x.Count > 0)
                        .OrderByDescending(x => x.Count).ToList()
                };
                if (products != null && pfas != null)
                {
                    var pfaToProduct = pfas.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().ProductId);
                    var withBom = boms.Select(b => pfaToProduct.TryGetValue(b.ProductFeatureApplicabilityId, out var pid) ? pid : 0).Where(x => x > 0).ToHashSet();
                    foreach (var (kind, code) in new[] { ("semi", o.TypeSemi), ("final", o.TypeFinal) })
                    {
                        var ofType = products.Where(x => K(x.Type) == code).ToList();
                        p.Bom.Coverage.Add(new ErpStatusCoverage { Kind = kind, Label = typeLabel(code), Total = ofType.Count, WithBom = ofType.Count(x => withBom.Contains(x.Id)) });
                    }
                }
            }

            // ---------- سایر اسناد (بخش ۱۲) ----------
            async Task<ErpStatusOtherDoc> Other(string key, string title, List<ErpDocHeader>? docs, string? enumName, bool lines,
                bool supplier = false, bool amount = false, bool byMeal = false)
            {
                var row = new ErpStatusOtherDoc { Key = key, Title = title, Count = docs?.Count };
                if (docs == null) return row;
                if (lines && docs.All(d => d.Items != null)) row.Lines = docs.Sum(Lines);
                var en = enumName != null && docs.Count > 0 ? await erp.GetEnumAsync(enumName, ct) : null;
                row.Statuses = Labels(en, docs.Select(d => (d.Status, Clean(d.StatusName) ?? d.StatusTitle)), "وضعیت ")
                    .Select(l => new ErpStatusPart { Label = l.Title, Count = docs.Count(d => (d.Status ?? 0) == l.Code) }).Where(x => x.Count > 0)
                    .OrderByDescending(x => x.Count).ToList();
                if (supplier) row.Suppliers = docs.Select(d => d.Supplier ?? d.SupplierId).Where(s => s is > 0).Distinct().Count();
                if (amount) row.ConfirmedAmount = docs.Where(d => d.Status == Confirmed).Sum(d => d.Total ?? 0m);
                if (byMeal)
                    row.Extra = docs.GroupBy(d => Clean(d.MealTitle) ?? "بدون وعده").Select(g => new ErpStatusPart { Label = g.Key, Count = g.Count() })
                        .OrderByDescending(x => x.Count).ToList();
                return row;
            }
            var inv = await Other("purchaseInvoices", "صورتحساب خرید", invoices, EnumInvoiceStatus, false, supplier: true, amount: true);
            inv.Lines = invoiceLines;
            p.OtherDocs.Add(inv);
            p.OtherDocs.Add(await Other("returnedInvoices", "صورتحساب مرجوعی خرید", returned, EnumInvoiceStatus, true, supplier: true, amount: true));
            p.OtherDocs.Add(await Other("productions", "سند تولید", productions, EnumProductionStatus, true));
            p.OtherDocs.Add(await Other("plans", "برنامه تولید", plans, EnumPlanStatus, true, byMeal: true));
            p.OtherDocs.Add(await Other("adjustments", "تعدیل انبار", adjustments, EnumTxStatus, true));
            p.OtherDocs.Add(await Other("requirements", "نیازمندی تأمین", requirements, EnumRequirementStatus, false));
            p.OtherDocs.Add(await Other("purchaseOrders", "سفارش خرید", orders, EnumPurchaseOrderStatus, true, supplier: true));
            p.OtherDocs.Add(await Other("salesItems", "آیتم فروش", sales, null, false));

            // ---------- موجودی انبارها (بخش ۱۳) ----------
            if (inventory != null)
            {
                p.Stock = inventory.GroupBy(i => i.FacilityId ?? 0).Select(g => new ErpStatusStockRow
                {
                    FacilityId = g.Key,
                    Title = facTitle.TryGetValue(g.Key, out var t) ? t : ("#" + K(g.Key)),
                    Rows = g.Count(),
                    PositiveItems = g.Where(i => i.OnHandQty > 0 && i.PfaId != null).Select(i => i.PfaId!.Value).Distinct().Count(),
                    NegativeRows = g.Count(i => i.OnHandQty < 0)
                }).OrderByDescending(r => r.PositiveItems).ThenBy(r => r.FacilityId).ToList();
            }

            foreach (var path in erp.TruncatedLists.Distinct())
                p.Warnings.Add("فهرست «" + path + "» ERP به سقف صفحه‌ها رسید؛ اعداد آن ممکن است ناقص باشند.");
            if (txStatus == null) p.Warnings.Add("برچسب وضعیت سندهای انبار (" + EnumTxStatus + ") از ERP خوانده نشد؛ عنوان خود سندها نشان داده شد.");

            // ---------- فاز ۲: بخش‌های ۱، ۷ و ۱۴ (در حافظه؛ هیچ فراخوانی ERP) ----------
            p.Version = ErpStatusPayloadVersions.Phase3;
            p.LateTransferDays = o.LateTransferDays;
            p.FlowsDefault = o.FlowsDefault;
            p.FlowConfig = o.Flows;
            var analysis = new ErpStatusReportAnalysis(new ErpStatusAnalysisInput
            {
                O = o, LateDays = o.LateTransferDays,
                Receipts = receipts, LaterReceipts = laterReceipts, Issuances = issuances, Invoices = invoices, LaterInvoices = laterApproved, Returned = returned,
                Productions = productions, Plans = plans, Adjustments = adjustments, Requirements = requirements, Orders = orders, Sales = sales,
                InvoiceLinksKnown = invoiceLinksKnown, InvoiceItemsKnown = invoiceItemsKnown, NotInvoicedIds = notInvoiced,
                Products = products, Pfas = pfas, Boms = boms, Inventory = inventory, Facilities = p.Facilities, Bom = p.Bom,
                PlanStatusTitles = Labels(planStatus, (plans ?? new()).Select(d => (d.Status, d.StatusName)), "وضعیت ").ToDictionary(x => x.Code, x => x.Title),
                ReceiptPurposes = p.ReceiptPurposes, IssuancePurposes = p.IssuancePurposes, Hook = o.AnalysisHook,
                // فاز ۳
                BomTypesKnown = bomEnum is { Count: > 0 },
                Flows = o.Flows, Statuses = p.Statuses, OtherDocs = p.OtherDocs, PartyCount = parties?.Count,
                BomTypeTitles = Labels(bomEnum, (boms ?? new()).Select(b => (b.Type, (string?)null)), "نوع ").ToDictionary(x => x.Code, x => x.Title)
            });
            T? Section<T>(string title, Func<T> f) where T : class
            {
                try { return f(); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    p.Warnings.Add("بخش «" + title + "» محاسبه نشد: " + ex.Message);
                    return null;
                }
            }
            p.Links = Section("پیوند اسناد و درصد گپ", analysis.ComputeLinks);
            p.ProcessGaps = Section("تحلیل گپ فرایندها", analysis.ComputeProcessGaps);
            p.ReviewNotes = Section("نکات قابل بررسی", analysis.ComputeReviewNotes);
            // ---------- فاز ۳: بخش‌های ۲، ۴، ۵ و ۶ (در حافظه؛ هیچ فراخوانی ERP) ----------
            p.FlowDiagram = Section("فلو تراکنش‌های به‌هم‌پیوسته", analysis.ComputeFlowDiagram);
            p.PlanFlow = Section("فلو برنامه تولید تا انتقال به شعب", analysis.ComputePlanFlow);
            p.TargetFlows = Section("وضعیت فلوهای هدف", analysis.ComputeTargetFlows);
            p.Sales = Section("ماژول فروش", analysis.ComputeSales);
            return p;
        }

        // ======================================================================= کمکی‌ها

        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        /// <summary>
        /// برچسب کدها: اول enum ERP، بعد عنوان خود سندها (statusName/purposeTitle)، وگرنه «پیشوند + کد». هر کدی که در داده هست حتماً می‌آید.
        /// </summary>
        internal static List<ErpStatusCode> Labels(List<ErpEnumOption>? en, IEnumerable<(int? Code, string? Title)> fromDocs, string prefix)
        {
            var map = new Dictionary<int, string>();
            foreach (var e in en ?? new())
                if (Clean(e.Title) is { } t) map.TryAdd(e.Code, t);
            var codes = new SortedSet<int>(map.Keys);
            foreach (var (code, title) in fromDocs)
            {
                var c = code ?? 0;
                codes.Add(c);
                if (Clean(title) is { } t) map.TryAdd(c, t);
            }
            return codes.Select(c => new ErpStatusCode { Code = c, Title = map.TryGetValue(c, out var t) ? t : prefix + c.ToString(CultureInfo.InvariantCulture) }).ToList();
        }

        private static ErpStatusDocTable DocTable(List<ErpDocHeader> docs, List<ErpStatusCode> purposes)
        {
            var title = purposes.ToDictionary(x => x.Code, x => x.Title);
            return new ErpStatusDocTable
            {
                Total = docs.Count,
                Lines = docs.Sum(Lines),
                Rows = docs.GroupBy(d => d.Purpose ?? 0).Select(g => new ErpStatusPurposeRow
                {
                    Code = g.Key,
                    Title = title.TryGetValue(g.Key, out var t) ? t : "هدف " + K(g.Key),
                    Total = g.Count(),
                    ByStatus = g.GroupBy(d => K(d.Status ?? 0)).ToDictionary(s => s.Key, s => s.Count())
                }).OrderByDescending(r => r.Total).ThenBy(r => r.Code).ToList()
            };
        }

        private static string FirstTitle(List<ErpDocHeader>? a, List<ErpDocHeader>? b, int id)
            => (a ?? new()).Concat(b ?? new()).Where(d => d.FacilityId == id).Select(d => Clean(d.FacilityTitle)).FirstOrDefault(t => t != null) ?? ("#" + K(id));

        private static int TypeOrder(string code, ErpStatusComputeOptions o)
            => code == o.TypeRaw ? 0 : code == o.TypeSemi ? 1 : code == o.TypeFinal ? 2 : 3;

        /// <summary>عنوان نوع کالا: enum PRODUCT-TYPE اگر ERP داد؛ وگرنه نگاشت تنظیمات قیمت‌گذاری (خام/واسط/نهایی)؛ وگرنه «نوع N».</summary>
        private static Func<string, string> TypeLabels(List<ErpEnumOption>? en, ErpStatusComputeOptions o)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in en ?? new())
                if (Clean(e.Title) is { } t) map.TryAdd(K(e.Code), t);
            map.TryAdd(o.TypeRaw, "کالای خام");
            map.TryAdd(o.TypeSemi, "کالای واسط");
            map.TryAdd(o.TypeFinal, "محصول نهایی");
            return code => map.TryGetValue(code, out var t) ? t : "نوع " + code;
        }
    }
}
