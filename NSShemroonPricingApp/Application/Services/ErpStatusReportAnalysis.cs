using System.Globalization;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Services
{
    /// <summary>کدهای هدف و وضعیت سندهای ERP که فاز ۲ «گزارش وضعیت ERP» به آن‌ها تکیه دارد (همان enumهای ERP واقعی، ۱۴۰۵/۰۸).</summary>
    public static class ErpStatusCodes
    {
        public const int Temp = 1;
        public const int Approved = ErpIssuanceStatuses.Approved;
        public const int Rejected = 3;
        public const int Void = 4;

        // RECEIPT-PURPOSE-TYPE
        public const int RcPurchase = 1;
        public const int RcInternal = 2;
        public const int RcCorrection = 3;
        public const int RcTransfer = 4;
        public const int RcProduction = 5;

        // ISSUANCE-PURPOSE-TYPE
        public const int IsProduction = 1;
        public const int IsWaste = 2;
        public const int IsCorrection = 5;
        public const int IsReturn = 6;
        public const int IsTransfer = ErpIssuancePurposes.Transfer;
        public const int IsSales = 9;
        public const int IsConsumables = ErpIssuancePurposes.Consumables;
    }

    /// <summary>ورودی تحلیل فاز ۲: همان داده‌هایی که محاسبه‌ی فاز ۱ از ERP خواند (null = آن فهرست خوانده نشد).</summary>
    public sealed class ErpStatusAnalysisInput
    {
        public ErpStatusComputeOptions O { get; init; } = new();
        public int LateDays { get; init; } = PricingSettings.DefaultErpStatusLateTransferDays;
        public List<ErpDocHeader>? Receipts { get; init; }
        /// <summary>رسیدهای بعد از پایان دوره تا امروز (فقط برای پیوند «حواله انتقال ← رسید»)</summary>
        public List<ErpDocHeader>? LaterReceipts { get; init; }
        public List<ErpDocHeader>? Issuances { get; init; }
        public List<ErpDocHeader>? Invoices { get; init; }
        /// <summary>صورتحساب‌های تأییدشده‌ی بعد از پایان دوره (حداکثر ۳۱ روز) — فقط برای پیوند «رسید خرید ← صورتحساب»</summary>
        public List<ErpDocHeader>? LaterInvoices { get; init; }
        public List<ErpDocHeader>? Returned { get; init; }
        public List<ErpDocHeader>? Productions { get; init; }
        public List<ErpDocHeader>? Plans { get; init; }
        public List<ErpDocHeader>? Adjustments { get; init; }
        public List<ErpDocHeader>? Requirements { get; init; }
        public List<ErpDocHeader>? Orders { get; init; }
        public List<ErpDocHeader>? Sales { get; init; }
        /// <summary>رسیدهای متصل همه‌ی صورتحساب‌های تأییدشده معلوم است (از فهرست یا جزئیات)</summary>
        public bool InvoiceLinksKnown { get; init; }
        /// <summary>سطرهای همه‌ی صورتحساب‌های تأییدشده معلوم است</summary>
        public bool InvoiceItemsKnown { get; init; }
        /// <summary>پشتیبان بالای سقف: شناسه‌ی رسیدهای خرید بدون صورتحساب (receipts?NotInvoiced=true)</summary>
        public HashSet<int>? NotInvoicedIds { get; init; }
        public List<ErpProduct>? Products { get; init; }
        public List<ErpPfa>? Pfas { get; init; }
        public List<ErpBomInfo>? Boms { get; init; }
        public List<ErpInventoryItem>? Inventory { get; init; }
        public List<ErpStatusFacility>? Facilities { get; init; }
        public ErpStatusBomSection? Bom { get; init; }
        public Dictionary<int, string> PlanStatusTitles { get; init; } = new();
        public List<ErpStatusCode> ReceiptPurposes { get; init; } = new();
        public List<ErpStatusCode> IssuancePurposes { get; init; } = new();
        /// <summary>فقط آزمون: پیش از هر بخش (links / gaps / notes)</summary>
        internal Action<string>? Hook { get; init; }

        // ---------- فاز ۳ ----------
        public ErpStatusFlowConfig Flows { get; init; } = ErpStatusFlowConfig.Defaults();
        /// <summary>برچسب وضعیت سندهای انبار (بخش ۲)</summary>
        public List<ErpStatusCode> Statuses { get; init; } = new();
        /// <summary>ردیف‌های بخش ۱۲ (وضعیت‌ها و مبلغ صورتحساب، برنامه و سند تولید)</summary>
        public List<ErpStatusOtherDoc> OtherDocs { get; init; } = new();
        public int? PartyCount { get; init; }
        /// <summary>عنوان نوع BOM (کد → عنوان؛ «فروش» در عنوان = BOM پکیج فروش)</summary>
        public Dictionary<int, string> BomTypeTitles { get; init; } = new();
        /// <summary>enum نوع BOM از ERP خوانده شد (وگرنه BOM فروش قابل تشخیص نیست)</summary>
        public bool BomTypesKnown { get; init; }
    }

    /// <summary>
    /// فاز ۲ «گزارش وضعیت ERP»: بخش ۱ (پیوند اسناد و درصد گپ)، بخش ۷ (تحلیل گپ فرایندها) و بخش ۱۴ (نکات قابل بررسی)،
    /// همه در حافظه از اسناد خوانده‌شده (هیچ فراخوانی ERP اینجا نیست). فقط سندهای تأییدشده (وضعیت ۲) پیوند داده می‌شوند؛
    /// برنامه‌ی تولید وضعیت «تأییدشده» ندارد و همه‌ی برنامه‌ها شمرده می‌شوند (مثل الگو). پیوندهای بدون شناسه‌ی ERP «تخمینی»‌اند.
    /// </summary>
    public sealed partial class ErpStatusReportAnalysis
    {
        private const int MaxDetails = 15;
        /// <summary>بخش ۷: فرایندی که تا این تعداد روز اول بازه بی‌داده بوده هنوز «از ابتدای بازه فعال» است (مثل الگو: شروع از روز دوم = فعال از ابتدا)</summary>
        public const int StartToleranceDays = 1;

        private readonly ErpStatusAnalysisInput _in;
        private readonly ErpStatusComputeOptions _o;
        private readonly Dictionary<ErpDocHeader, Dictionary<int, decimal>> _lines = new(ReferenceEqualityComparer.Instance);

        // نتیجه‌های میانی بخش ۱ که بخش ۱۴ هم از آن‌ها می‌خواند
        private List<ErpDocHeader>? _uninvoiced;
        private List<(ErpDocHeader Doc, int Days)>? _unreceived;
        private HashSet<int> _receivedIssuanceIds = new();
        private List<ErpDocHeader> _transferReceiptsAll = new();
        /// <summary>بخش ۱ کامل محاسبه شد (قاعده‌های ۱ تا ۳ به آن تکیه دارند)</summary>
        private bool _linksDone;
        /// <summary>نتیجه‌ی بخش ۱ (بخش ۲ عدد پیوندها را از آن می‌خواند)</summary>
        private ErpStatusLinksSection? _links;

        public ErpStatusReportAnalysis(ErpStatusAnalysisInput input)
        {
            _in = input;
            _o = input.O;
        }

        // ======================================================================= کمکی‌ها

        private static readonly List<ErpDocHeader> Empty = new();
        private static bool Ok(ErpDocHeader d) => d.Status == ErpStatusCodes.Approved;
        private static string K(int n) => n.ToString(CultureInfo.InvariantCulture);
        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static DateOnly? Day(ErpDocKind kind, ErpDocHeader d) => TehranTime.DayOf(kind switch
        {
            ErpDocKind.Plans or ErpDocKind.PurchaseInvoices or ErpDocKind.ReturnedPurchaseInvoices or ErpDocKind.PurchaseOrders => d.Date,
            ErpDocKind.Requirements => d.CreationDate,
            _ => d.OccuredOn
        });

        private static List<ErpDocHeader> Of(List<ErpDocHeader>? docs, int purpose, bool approved = true)
            => (docs ?? Empty).Where(d => d.Purpose == purpose && (!approved || Ok(d))).ToList();

        // شناسه‌ها (شماره‌ی سند، کد کالا) بین FSI/PDI: UI آن‌ها را لاتین و ltr نگه می‌دارد و فقط شمارش‌ها را فارسی می‌کند
        internal const char IdOpen = '\u2068', IdClose = '\u2069';
        private static string Id(string s) => IdOpen + s + IdClose;
        private static string Ref(ErpDocHeader d) => Id(Clean(d.ReferenceNo) ?? Clean(d.Number) ?? ("#" + K(d.Id)));
        private static string Code(string? code, int id) => Id(Clean(code) ?? "#" + K(id));
        private static int Round(double x) => (int)Math.Round(x, MidpointRounding.AwayFromZero);
        private static Dictionary<TK, TV> Map<T, TK, TV>(IEnumerable<T> items, Func<T, TK> key, Func<T, TV> value) where TK : notnull
        {
            var d = new Dictionary<TK, TV>();
            foreach (var x in items) d.TryAdd(key(x), value(x));
            return d;
        }
        private static string Jal(DateOnly? d) => d == null ? "" : TehranTime.ToJalali(d.Value);

        /// <summary>سطرهای یک سند: PFA → جمع مقدار (از items خام ERP؛ قلم فروش: خود سند)</summary>
        internal Dictionary<int, decimal> Lines(ErpDocHeader d)
        {
            if (_lines.TryGetValue(d, out var cached)) return cached;
            var map = new Dictionary<int, decimal>();
            if (d.Items != null)
            {
                foreach (var it in d.Items)
                {
                    if (it.ValueKind != JsonValueKind.Object) continue;
                    var pfa = ReadInt(it, "productFeatureApplicabilityId");
                    if (pfa is not > 0) continue;
                    map[pfa.Value] = (map.TryGetValue(pfa.Value, out var q) ? q : 0m) + (ReadDec(it, "qty") ?? 0m);
                }
            }
            else if (d.ProductFeatureApplicabilityId is > 0)
                map[d.ProductFeatureApplicabilityId.Value] = d.Qty ?? 0m;
            _lines[d] = map;
            return map;
        }

        private static JsonElement? Prop(JsonElement o, string name)
        {
            foreach (var p in o.EnumerateObject())
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
            return null;
        }

        private static int? ReadInt(JsonElement o, string name)
        {
            var v = Prop(o, name);
            if (v is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var i)) return i;
            if (v is { ValueKind: JsonValueKind.String } s && int.TryParse(s.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var j)) return j;
            return null;
        }

        private static decimal? ReadDec(JsonElement o, string name)
        {
            var v = Prop(o, name);
            if (v is { ValueKind: JsonValueKind.Number } n && n.TryGetDecimal(out var d)) return d;
            if (v is { ValueKind: JsonValueKind.String } s && decimal.TryParse(s.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var e)) return e;
            return null;
        }

        /// <summary>عنوان خط تولید بدون پیشوند تکراری «برنامه تولید -» که ERP در توضیح خط دارد</summary>
        private static string? LineTitle(string? d)
        {
            var t = Clean(d);
            if (t == null) return null;
            t = System.Text.RegularExpressions.Regex.Replace(t, @"^برنامه\s*تولید\s*-?\s*", "").Trim();
            return t.Length > 0 ? t : Clean(d);
        }

        /// <summary>یک نرمال‌سازی مقدار برای همه‌ی مقایسه‌ها: گرد به ۳ رقم اعشار</summary>
        private static decimal Norm(decimal q) => Math.Round(q, 3, MidpointRounding.AwayFromZero);
        private static bool Same(decimal a, decimal b) => Norm(a) == Norm(b);

        private static string Signature(Dictionary<int, decimal> lines)
            => string.Join(";", lines.OrderBy(x => x.Key).Select(x => K(x.Key) + ":" + Norm(x.Value).ToString(CultureInfo.InvariantCulture)));

        private static Dictionary<int, decimal> Sum(IEnumerable<Dictionary<int, decimal>> maps)
        {
            var r = new Dictionary<int, decimal>();
            foreach (var m in maps)
                foreach (var (k, v) in m) r[k] = (r.TryGetValue(k, out var q) ? q : 0m) + v;
            return r;
        }

        private static ErpStatusLinkRow Row(string key, string title, string caption, int? linked, int? total, bool estimated = false, string? note = null)
            => new() { Key = key, Title = title, Caption = caption, Linked = linked, Total = total, Estimated = estimated, Note = note };

        private static ErpStatusLinkRow NotComputed(string key, string title, string caption, string why, bool estimated = false)
            => Row(key, title, caption, null, null, estimated, why);

        // ======================================================================= بخش ۱

        public ErpStatusLinksSection ComputeLinks()
        {
            _in.Hook?.Invoke("links");
            var s = new ErpStatusLinksSection();
            var rc = _in.Receipts;
            var iss = _in.Issuances;
            var purchase = Of(rc, ErpStatusCodes.RcPurchase);
            var invoices = (_in.Invoices ?? Empty).Where(Ok).ToList();

            // ---------- رسید خرید ↔ صورتحساب (شناسه‌ی inventoryTransactions صورتحساب؛ شماره‌ی رسید فقط وقتی شناسه نیست) ----------
            // صورتحساب‌های تأییدشده‌ی دوره + صورتحساب‌های تأییدشده‌ی تا ۳۱ روز بعد (فقط برای پیوند)
            var linkInvoices = invoices.Concat((_in.LaterInvoices ?? Empty).Where(Ok)).GroupBy(i => i.Id).Select(g => g.First()).ToList();
            var purchaseIds = purchase.Select(r => r.Id).ToHashSet();
            var purchaseByRef = purchase.Where(r => Clean(r.ReferenceNo) != null).GroupBy(r => Clean(r.ReferenceNo)!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var invByReceiptId = new Dictionary<long, List<ErpDocHeader>>();
            // صورتحسابی که رسید بیرون از دوره (یا نامعلوم) هم دارد: در تطبیق ردیف‌ها قابل مقایسه نیست
            var partialInvoices = new HashSet<int>();
            if (_in.InvoiceLinksKnown)
                foreach (var inv in linkInvoices)
                    foreach (var tx in inv.InventoryTransactions ?? new())
                    {
                        if (tx.InventoryTransactionId > 0)
                        {
                            Add(invByReceiptId, tx.InventoryTransactionId, inv);
                            if (!purchaseIds.Contains((int)tx.InventoryTransactionId)) partialInvoices.Add(inv.Id);
                        }
                        // شماره‌ی رسید تنها: فقط اگر همه‌ی رسیدهای خرید با این شماره در یک انبارند (شماره بین انبارها یکتا نیست)
                        else if (Clean(tx.ReferenceNo) is { } rf && purchaseByRef.TryGetValue(rf, out var cand) && cand.Select(r => r.FacilityId).Distinct().Count() == 1)
                            foreach (var r in cand) Add(invByReceiptId, r.Id, inv);
                        else partialInvoices.Add(inv.Id);
                    }
            List<ErpDocHeader> InvoicesOf(ErpDocHeader r) => invByReceiptId.TryGetValue(r.Id, out var a) ? a : new();

            const string rInvTitle = "رسید خرید ← صورتحساب";
            const string rInvCap = "از رسیدهای خرید تأییدشده چند تا صورتحساب تأییدشده دارند؟ (صورتحساب‌های تا ۳۱ روز بعد از پایان دوره هم دیده می‌شوند)";
            ErpStatusLinkRow rInv;
            if (rc == null || _in.Invoices == null) rInv = NotComputed("receiptInvoice", rInvTitle, rInvCap, "رسیدها یا صورتحساب‌ها از ERP خوانده نشد.");
            else if (_in.InvoiceLinksKnown || _in.NotInvoicedIds != null)
            {
                _uninvoiced = purchase.Where(r => _in.InvoiceLinksKnown ? InvoicesOf(r).Count == 0 : _in.NotInvoicedIds!.Contains(r.Id)).ToList();
                var today = _uninvoiced.Count(r => Day(ErpDocKind.Receipts, r) == _o.Today);
                var notes = new List<string>();
                if (today > 0) notes.Add(K(today) + " مورد از رسیدهای بدون صورتحساب مربوط به امروزند");
                if (!_in.InvoiceLinksKnown)
                    notes.Add("بر اساس پرچم «بدون صورتحساب» فعلی ERP، نه صورتحساب‌های تأییدشده‌ی دوره (رسیدهای متصل صورتحساب‌ها خوانده نشد)");
                rInv = Row("receiptInvoice", rInvTitle, rInvCap, purchase.Count - _uninvoiced.Count, purchase.Count, note: notes.Count > 0 ? string.Join("؛ ", notes) : null);
                rInv.Today = today;
            }
            else rInv = NotComputed("receiptInvoice", rInvTitle, rInvCap, "رسیدهای متصل به صورتحساب‌ها و فیلتر «بدون صورتحساب» ERP خوانده نشد؛ محاسبه نشد.");
            s.Docs.Add(rInv);

            const string invRTitle = "صورتحساب ← رسید خرید";
            const string invRCap = "چند صورتحساب تأییدشده حداقل یک رسید متصل دارد؟";
            if (_in.Invoices == null || !_in.InvoiceLinksKnown) s.Docs.Add(NotComputed("invoiceReceipt", invRTitle, invRCap, "رسیدهای متصل به صورتحساب‌ها از ERP خوانده نشد؛ محاسبه نشد."));
            else
            {
                var multi = invoices.Count(i => (i.InventoryTransactions?.Count ?? 0) > 1);
                s.Docs.Add(Row("invoiceReceipt", invRTitle, invRCap, invoices.Count(i => (i.InventoryTransactions?.Count ?? 0) > 0), invoices.Count,
                    note: multi > 0 ? K(multi) + " صورتحساب به بیش از یک رسید وصل است" : null));
            }

            const string poTitle = "رسید خرید ← سفارش خرید";
            const string poCap = "چند رسید خرید تأییدشده به سفارش خرید وصل است؟";
            var rPo = rc == null ? NotComputed("receiptOrder", poTitle, poCap, "رسیدها از ERP خوانده نشد.")
                : Row("receiptOrder", poTitle, poCap, purchase.Count(r => r.PurchaseOrderId is > 0), purchase.Count);
            s.Docs.Add(rPo);

            // ---------- حواله انتقال ↔ رسید انتقال (شناسه‌ی relatedToInventoryTransactionId رسید) ----------
            var transfers = Of(iss, ErpStatusCodes.IsTransfer);
            _transferReceiptsAll = Of(rc, ErpStatusCodes.RcTransfer).Concat(Of(_in.LaterReceipts, ErpStatusCodes.RcTransfer))
                .GroupBy(r => r.Id).Select(g => g.First()).ToList();
            _receivedIssuanceIds = _transferReceiptsAll.Where(r => r.RelatedToInventoryTransactionId is > 0).Select(r => r.RelatedToInventoryTransactionId!.Value).ToHashSet();
            const string trTitle = "حواله انتقال ← رسید انتقال";
            const string trCap = "از حواله‌های انتقال تأییدشده چند تا رسید تأییدشده دارند؟ (رسیدهای تا ۳۱ روز بعد از پایان دوره هم دیده می‌شوند)";
            ErpStatusLinkRow tr;
            if (iss == null || rc == null) tr = NotComputed("transferReceipt", trTitle, trCap, "حواله‌ها یا رسیدها از ERP خوانده نشد.");
            else
            {
                _unreceived = transfers.Where(t => !_receivedIssuanceIds.Contains(t.Id))
                    .Select(t => (t, Day(ErpDocKind.Issuances, t) is { } d ? Math.Max(0, _o.Today.DayNumber - d.DayNumber) : 0)).ToList();
                var late = _unreceived.Count(x => x.Item2 > _in.LateDays);
                tr = Row("transferReceipt", trTitle, trCap, transfers.Count - _unreceived.Count, transfers.Count,
                    note: _unreceived.Count > 0 ? K(late) + " مورد از " + K(_unreceived.Count) + " حواله‌ی بدون رسید بیش از " + K(_in.LateDays) + " روز در راه‌اند («دیرکرد»؛ حداکثر " + K(_unreceived.Max(x => x.Item2)) + " روز)" : null);
                tr.Late = late;
                tr.MaxDays = _unreceived.Count > 0 ? _unreceived.Max(x => x.Item2) : 0;
            }
            s.Docs.Add(tr);
            var periodTransferReceipts = Of(rc, ErpStatusCodes.RcTransfer);
            s.Docs.Add(rc == null ? NotComputed("receiptTransfer", "رسید انتقال ← حواله انتقال", "چند رسید انتقال تأییدشده با شناسه به حواله‌اش وصل است؟", "رسیدها از ERP خوانده نشد.")
                : Row("receiptTransfer", "رسید انتقال ← حواله انتقال", "چند رسید انتقال تأییدشده با شناسه به حواله‌اش وصل است؟",
                    periodTransferReceipts.Count(r => r.RelatedToInventoryTransactionId is > 0), periodTransferReceipts.Count));

            // ---------- برنامه تولید ----------
            var plans = _in.Plans;
            var consumption = Of(iss, ErpStatusCodes.IsProduction);
            var prods = (_in.Productions ?? Empty).Where(Ok).ToList();
            var consPlans = consumption.Where(c => c.ProductionPlanId is > 0).Select(c => c.ProductionPlanId!.Value).ToHashSet();
            var prodPlans = prods.Where(p => p.RelatedToPlanId is > 0).Select(p => p.RelatedToPlanId!.Value).ToHashSet();
            s.Docs.Add(plans == null || iss == null ? NotComputed("planConsumption", "برنامه تولید ← حواله مصرف", "از برنامه‌ها چند تا حواله‌ی مصرف تأییدشده دارند؟", "برنامه‌ها یا حواله‌ها از ERP خوانده نشد.")
                : Row("planConsumption", "برنامه تولید ← حواله مصرف", "از برنامه‌ها چند تا حواله‌ی مصرف تأییدشده دارند؟", plans.Count(p => consPlans.Contains(p.Id)), plans.Count));
            s.Docs.Add(plans == null || _in.Productions == null ? NotComputed("planProduction", "برنامه تولید ← سند تولید", "از برنامه‌ها چند تا سند تولید تأییدشده دارند؟", "برنامه‌ها یا سندهای تولید از ERP خوانده نشد.")
                : Row("planProduction", "برنامه تولید ← سند تولید", "از برنامه‌ها چند تا سند تولید تأییدشده دارند؟", plans.Count(p => prodPlans.Contains(p.Id)), plans.Count));

            // ---------- سند تولید ← رسید تولید (تخمینی: همان روز، همان PFAها و مقدارها) ----------
            var prodReceipts = Of(rc, ErpStatusCodes.RcProduction);
            var pairs = new List<(ErpDocHeader Prod, ErpDocHeader Receipt)>();
            if (_in.Productions != null && rc != null)
            {
                (pairs, var comparable) = ProductionPairs();
                var skipped = prods.Count - comparable.Count;
                s.Docs.Add(Row("productionReceipt", "سند تولید ← رسید تولید", "برای چند سند تولید تأییدشده رسید تولید هم‌روز، هم‌کالا و هم‌مقدار پیدا شد؟ (پیوند با شناسه نیست)",
                    pairs.Count, comparable.Count, true, skipped > 0 ? K(skipped) + " سند تولید بدون سطر یا تاریخ شمرده نشد" : null));
            }
            else s.Docs.Add(NotComputed("productionReceipt", "سند تولید ← رسید تولید", "برای چند سند تولید تأییدشده رسید تولید هم‌روز، هم‌کالا و هم‌مقدار پیدا شد؟ (پیوند با شناسه نیست)", "سندهای تولید یا رسیدها از ERP خوانده نشد.", true));

            // ---------- رسید تولید ← انتقال بعدی (تخمینی: حواله‌ی انتقال از همان انبار، همان روز یا روز بعد، با کالای مشترک) ----------
            const string onTitle = "رسید تولید ← انتقال به انبار دیگر";
            const string onCap = "چند برنامه (با رسید تولید) حداقل یک انتقال بعدی دارد؟ (بر اساس انبار، تاریخ و کالا)";
            ErpStatusLinkRow onward;
            if (rc == null || iss == null) onward = NotComputed("receiptOnward", onTitle, onCap, "رسیدها یا حواله‌ها از ERP خوانده نشد.", true);
            else
            {
                var byFacility = transfers.GroupBy(t => t.FacilityId ?? 0).ToDictionary(g => g.Key, g => g.ToList());
                bool Moved(ErpDocHeader r)
                {
                    if (Day(ErpDocKind.Receipts, r) is not { } d || !byFacility.TryGetValue(r.FacilityId ?? 0, out var ts)) return false;
                    var pf = Lines(r).Keys.ToHashSet();
                    return ts.Any(t => Day(ErpDocKind.Issuances, t) is { } td && td >= d && td <= d.AddDays(1) && Lines(t).Keys.Any(pf.Contains));
                }
                // واحد شمارش: برنامه (رسیدهای با productionPlanId)، وگرنه خود رسید
                var units = prodReceipts.GroupBy(r => r.ProductionPlanId is > 0 ? "p" + K(r.ProductionPlanId.Value) : "r" + K(r.Id)).ToList();
                onward = Row("receiptOnward", onTitle, onCap, units.Count(g => g.Any(Moved)), units.Count, true);
            }
            s.Docs.Add(onward);

            s.Docs.Add(iss == null ? NotComputed("consumptionPlan", "حواله مصرف تولید ← برنامه", "چند حواله‌ی مصرف تأییدشده به شناسه‌ی برنامه وصل است؟", "حواله‌ها از ERP خوانده نشد.")
                : Row("consumptionPlan", "حواله مصرف تولید ← برنامه", "چند حواله‌ی مصرف تأییدشده به شناسه‌ی برنامه وصل است؟", consumption.Count(c => c.ProductionPlanId is > 0), consumption.Count));
            s.Docs.Add(_in.Productions == null ? NotComputed("productionPlan", "سند تولید ← برنامه", "چند سند تولید تأییدشده به شناسه‌ی برنامه وصل است؟", "سندهای تولید از ERP خوانده نشد.")
                : Row("productionPlan", "سند تولید ← برنامه", "چند سند تولید تأییدشده به شناسه‌ی برنامه وصل است؟", prods.Count(p => p.RelatedToPlanId is > 0), prods.Count));

            // ---------- حواله فروش ← قلم فروش (تخمینی: همان شعبه، همان روز، همان PFA) ----------
            const string slTitle = "حواله فروش ← قلم فروش";
            const string slCap = "چند حواله‌ی فروش تأییدشده قلم فروش هم‌شعبه، هم‌روز و هم‌کالا دارد؟";
            ErpStatusLinkRow sales;
            if (iss == null || _in.Sales == null) sales = NotComputed("salesItem", slTitle, slCap, "حواله‌ها یا اقلام فروش از ERP خوانده نشد.", true);
            else
            {
                var branchOf = Map(_in.Facilities ?? new(), f => f.Id, f => Clean(f.BranchTitle));
                var keys = _in.Sales.Where(x => x.ProductFeatureApplicabilityId is > 0 && Clean(x.BranchTitle) != null && Day(ErpDocKind.SalesItems, x) != null)
                    .Select(x => (Clean(x.BranchTitle)!, Day(ErpDocKind.SalesItems, x)!.Value, x.ProductFeatureApplicabilityId!.Value)).ToHashSet();
                var salesIss = Of(iss, ErpStatusCodes.IsSales);
                sales = Row("salesItem", slTitle, slCap, salesIss.Count(i =>
                        branchOf.TryGetValue(i.FacilityId ?? 0, out var b) && b != null && Day(ErpDocKind.Issuances, i) is { } d &&
                        Lines(i).Keys.Any(pf => keys.Contains((b, d, pf)))),
                    salesIss.Count, true, _in.Sales.Count == 0 ? "ماژول اقلام فروش در این دوره داده‌ای ندارد" : null);
            }
            s.Docs.Add(sales);

            // ---------- محصول نهایی / کالای واسط ← BOM ----------
            foreach (var (kind, key, title) in new[] { ("final", "finalBom", "محصول نهایی ← BOM"), ("semi", "semiBom", "کالای واسط ← BOM") })
            {
                var c = _in.Bom?.Coverage.FirstOrDefault(x => x.Kind == kind);
                s.Docs.Add(c == null ? NotComputed(key, title, "چند کالا BOM فعال دارد؟ (لحظه‌ی محاسبه)", "BOM یا کالاها از ERP خوانده نشد.")
                    : Row(key, title, "از " + c.Label + "‌ها چند تا BOM فعال دارند؟ (لحظه‌ی محاسبه)", c.WithBom, c.Total));
            }

            // ---------- کاشی‌های گپ ----------
            ErpStatusGapTile Tile(string key, string label, ErpStatusLinkRow r)
                => new() { Key = key, Label = label, Gap = r.Total - r.Linked, Total = r.Total, Estimated = r.Estimated };
            s.Tiles.Add(Tile("sales", "گپ فروش: حواله‌ی فروش بدون قلم فروش", sales));
            s.Tiles.Add(Tile("order", "گپ سفارش خرید: رسید خرید بدون سفارش", rPo));
            s.Tiles.Add(Tile("finalBom", "محصولات نهایی بدون BOM", s.Docs.Single(x => x.Key == "finalBom")));
            s.Tiles.Add(Tile("onward", "برنامه‌هایی که رسید تولیدشان به انبار دیگر منتقل نشده", onward));
            s.Tiles.Add(Tile("transfer", "حواله‌های انتقال بدون رسید تأییدشده", tr));
            s.Tiles.Add(Tile("invoice", "رسیدهای خرید بدون صورتحساب", rInv));

            // ======================================================== ب) تطبیق ردیف‌ها
            // ۱) رسید خرید ↔ صورتحساب: هر خوشه‌ی وصل (رسیدها + صورتحساب‌هایشان) مقدار هر PFA را مقایسه می‌کند
            const string liTitle = "رسید خرید ↔ صورتحساب (ردیف‌های کالا)";
            const string liCap = "از ردیف‌های رسیدهای خرید تأییدشده چند ردیف در صورتحساب وصل‌شده با همان مقدار آمده است؟";
            if (rc == null || _in.Invoices == null || !_in.InvoiceLinksKnown || !_in.InvoiceItemsKnown)
                s.Lines.Add(NotComputed("receiptInvoiceLines", liTitle, liCap, "محاسبه نشد: رسیدهای متصل یا سطرهای همه‌ی صورتحساب‌ها از ERP خوانده نشد (بیش از سقف جزئیات)."));
            else
            {
                var parent = new Dictionary<string, string>();
                string Find(string x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
                void Union(string a, string b) { parent.TryAdd(a, a); parent.TryAdd(b, b); var ra = Find(a); var rb = Find(b); if (ra != rb) parent[ra] = rb; }
                foreach (var r in purchase) foreach (var inv in InvoicesOf(r)) Union("r" + K(r.Id), "i" + K(inv.Id));
                var recByRoot = purchase.Where(r => parent.ContainsKey("r" + K(r.Id))).GroupBy(r => Find("r" + K(r.Id))).ToDictionary(g => g.Key, g => Sum(g.Select(Lines)));
                var invInCluster = linkInvoices.Where(i => parent.ContainsKey("i" + K(i.Id))).ToList();
                var invByRoot = invInCluster.GroupBy(i => Find("i" + K(i.Id))).ToDictionary(g => g.Key, g => Sum(g.Select(Lines)));
                // خوشه‌ای که صورتحسابش رسید بیرون از دوره هم دارد: قابل مقایسه نیست (وگرنه مغایرت کاذب)
                var skipRoots = invInCluster.Where(i => partialInvoices.Contains(i.Id)).Select(i => Find("i" + K(i.Id))).ToHashSet();
                var skippedInv = invInCluster.Count(i => skipRoots.Contains(Find("i" + K(i.Id))));
                int total = 0, ok = 0, skippedLines = 0;
                foreach (var r in purchase)
                {
                    var lines = Lines(r);
                    if (parent.ContainsKey("r" + K(r.Id)) && skipRoots.Contains(Find("r" + K(r.Id)))) { skippedLines += lines.Count; continue; }
                    total += lines.Count;
                    if (!parent.ContainsKey("r" + K(r.Id))) continue;
                    var root = Find("r" + K(r.Id));
                    var rq = recByRoot[root];
                    var iq = invByRoot.TryGetValue(root, out var x) ? x : new();
                    ok += lines.Keys.Count(pf => iq.TryGetValue(pf, out var q) && Same(q, rq[pf]));
                }
                var unlinkedLines = (_uninvoiced ?? new()).Sum(r => Lines(r).Count);
                var liNotes = new List<string>();
                if (total > 0) liNotes.Add(K(unlinkedLines) + " ردیف از گپ مربوط به رسیدهای بدون صورتحساب است");
                if (skippedInv > 0) liNotes.Add(K(skippedInv) + " صورتحساب (" + K(skippedLines) + " ردیف رسید) قابل مقایسه نبود: رسید بیرون از دوره هم دارد");
                s.Lines.Add(Row("receiptInvoiceLines", liTitle, liCap, ok, total, note: liNotes.Count > 0 ? string.Join("؛ ", liNotes) : null));
            }

            // ۲) حواله انتقال ↔ رسید انتقال
            const string ltTitle = "حواله انتقال ↔ رسید انتقال (ردیف‌های کالا)";
            const string ltCap = "از ردیف‌های حواله‌های انتقال تأییدشده چند ردیف با همان مقدار در رسید وصل‌شده آمده است؟";
            if (iss == null || rc == null) s.Lines.Add(NotComputed("transferLines", ltTitle, ltCap, "حواله‌ها یا رسیدها از ERP خوانده نشد."));
            else
            {
                var recOf = _transferReceiptsAll.Where(r => r.RelatedToInventoryTransactionId is > 0).GroupBy(r => r.RelatedToInventoryTransactionId!.Value)
                    .ToDictionary(g => g.Key, g => Sum(g.Select(Lines)));
                int total = 0, ok = 0, unlinked = 0;
                foreach (var t in transfers)
                {
                    var lines = Lines(t);
                    total += lines.Count;
                    if (!recOf.TryGetValue(t.Id, out var rq)) { unlinked += lines.Count; continue; }
                    ok += lines.Count(l => rq.TryGetValue(l.Key, out var q) && Same(q, l.Value));
                }
                s.Lines.Add(Row("transferLines", ltTitle, ltCap, ok, total, note: total > 0 ? K(unlinked) + " ردیف از گپ مربوط به حواله‌های بدون رسید است" : null));
            }

            // ۳) برنامه ↔ سند تولید (فقط برنامه‌های دارای سند تولید تأییدشده)
            const string lpTitle = "برنامه تولید ↔ سند تولید (ردیف‌های کالا)";
            const string lpCap = "از ردیف‌های برنامه‌های وصل‌شده چند ردیف با همان مقدار تولید شده است؟";
            if (plans == null || _in.Productions == null) s.Lines.Add(NotComputed("planLines", lpTitle, lpCap, "برنامه‌ها یا سندهای تولید از ERP خوانده نشد."));
            else
            {
                var prodOf = prods.Where(p => p.RelatedToPlanId is > 0).GroupBy(p => p.RelatedToPlanId!.Value).ToDictionary(g => g.Key, g => Sum(g.Select(Lines)));
                int total = 0, ok = 0, lower = 0, higher = 0, missing = 0, extra = 0;
                foreach (var pl in plans)
                {
                    if (!prodOf.TryGetValue(pl.Id, out var made)) continue;
                    var want = Lines(pl);
                    foreach (var (pf, q) in want)
                    {
                        total++;
                        var m = made.TryGetValue(pf, out var mq) ? mq : 0m;
                        if (m <= 0) missing++;
                        else if (Same(m, q)) ok++;
                        else if (m < q) lower++;
                        else higher++;
                    }
                    extra += made.Keys.Count(pf => !want.ContainsKey(pf));
                }
                var row = Row("planLines", lpTitle, lpCap, ok, total,
                    note: total > 0 ? K(lower) + " ردیف کمتر، " + K(higher) + " ردیف بیشتر و " + K(missing) + " ردیف اصلاً تولید نشده؛ " + K(extra) + " کالای اضافه هم تولید شده" : null);
                row.Lower = lower; row.Higher = higher; row.Missing = missing; row.Extra = extra;
                s.Lines.Add(row);
            }

            // ۴) سند تولید ↔ رسید تولید (همان جفت‌های تخمینی)
            const string lrTitle = "سند تولید ↔ رسید تولید (ردیف‌های کالا)";
            const string lrCap = "ردیف‌های سندهای تولیدِ جفت‌شده با رسید تولید چند تا هم‌مقدارند؟";
            if (_in.Productions == null || rc == null) s.Lines.Add(NotComputed("productionLines", lrTitle, lrCap, "سندهای تولید یا رسیدها از ERP خوانده نشد.", true));
            else
            {
                int total = 0, ok = 0;
                foreach (var (p, r) in pairs)
                {
                    var rl = Lines(r);
                    total += Lines(p).Count;
                    ok += Lines(p).Count(l => rl.TryGetValue(l.Key, out var q) && Same(q, l.Value));
                }
                s.Lines.Add(Row("productionLines", lrTitle, lrCap, ok, total, true));
            }
            _linksDone = true;
            _links = s;
            return s;

            static void Add<TK>(Dictionary<TK, List<ErpDocHeader>> d, TK k, ErpDocHeader v) where TK : notnull
            {
                if (!d.TryGetValue(k, out var l)) d[k] = l = new();
                if (!l.Contains(v)) l.Add(v);
            }
        }

        // ======================================================================= بخش ۷

        public ErpStatusGapsSection ComputeProcessGaps()
        {
            _in.Hook?.Invoke("gaps");
            var end = _o.To < _o.Today ? _o.To : _o.Today;
            var days = new List<DateOnly>();
            for (var d = _o.From; d <= end; d = d.AddDays(1)) days.Add(d);
            var n = days.Count;
            var index = days.Select((d, i) => (d, i)).ToDictionary(x => x.d, x => x.i);
            var g = new ErpStatusGapsSection { Days = days.Select(ErpStatusReportComputer.Iso).ToList() };

            void Add(string key, string title, string cat, bool ev, ErpDocKind kind, IEnumerable<ErpDocHeader>? docs)
            {
                if (docs == null) return;
                var counts = new int[n];
                foreach (var d in docs)
                    if (Day(kind, d) is { } day && index.TryGetValue(day, out var i)) counts[i]++;
                var row = new ErpStatusProcessRow { Key = key, Title = title, Category = cat, Event = ev, Counts = counts.ToList() };
                var first = Array.FindIndex(counts, c => c > 0);
                row.DaysWithData = counts.Count(c => c > 0);
                row.FirstDate = first >= 0 ? g.Days[first] : null;
                if (ev) row.Group = ErpProcessGroups.Event;
                else
                {
                    row.EmptyBefore = first >= 0 ? first : n;
                    row.Group = first < 0 ? ErpProcessGroups.None : first <= StartToleranceDays ? ErpProcessGroups.Start : ErpProcessGroups.Late;
                    row.CoverageFromStart = n > 0 ? Round(row.DaysWithData * 100.0 / n) : 0;
                    row.CoverageFromFirst = first >= 0 ? Round(row.DaysWithData * 100.0 / (n - first)) : 0;
                }
                g.Rows.Add(row);
            }

            var rc = _in.Receipts; var iss = _in.Issuances;
            List<ErpDocHeader>? R(int p) => rc == null ? null : Of(rc, p);
            List<ErpDocHeader>? I(int p) => iss == null ? null : Of(iss, p);
            List<ErpDocHeader>? Okd(List<ErpDocHeader>? l) => l?.Where(Ok).ToList();

            const string buy = "خرید", wh = "انبار", prod = "تولید", dist = "توزیع", sale = "فروش", sup = "تأمین";
            Add("purchaseReceipts", "رسید خرید", buy, false, ErpDocKind.Receipts, R(ErpStatusCodes.RcPurchase));
            Add("purchaseInvoices", "صورتحساب خرید", buy, false, ErpDocKind.PurchaseInvoices, Okd(_in.Invoices));
            Add("returnedInvoices", "صورتحساب مرجوعی خرید", buy, true, ErpDocKind.ReturnedPurchaseInvoices, Okd(_in.Returned));

            Add("consumables", "حواله ملزومات مصرفی", wh, false, ErpDocKind.Issuances, I(ErpStatusCodes.IsConsumables));
            Add("adjustments", "تعدیل انبار", wh, true, ErpDocKind.Adjustments, Okd(_in.Adjustments));
            Add("waste", "حواله ضایعات", wh, true, ErpDocKind.Issuances, I(ErpStatusCodes.IsWaste));
            Add("correctionIssuances", "حواله اصلاحی", wh, true, ErpDocKind.Issuances, I(ErpStatusCodes.IsCorrection));
            Add("correctionReceipts", "رسید اصلاح", wh, true, ErpDocKind.Receipts, R(ErpStatusCodes.RcCorrection));
            Add("internalReceipts", "رسید داخلی", wh, true, ErpDocKind.Receipts, R(ErpStatusCodes.RcInternal));
            Add("purchaseReturns", "حواله مرجوعی خرید", wh, true, ErpDocKind.Issuances, I(ErpStatusCodes.IsReturn));

            Add("plans", "برنامه تولید (همه خطوط)", prod, false, ErpDocKind.Plans, _in.Plans);
            if (_in.Plans != null)
                foreach (var line in _in.Plans.Where(p => p.ProductionLineCode != null || Clean(p.ProductionLineDescription) != null)
                             .GroupBy(p => p.ProductionLineCode is { } c ? "c:" + K(c) : "d:" + Clean(p.ProductionLineDescription)!)
                             .OrderBy(x => x.Key, StringComparer.Ordinal))
                    Add("plan-line-" + line.Key, "برنامه تولید: " + (line.Select(p => LineTitle(p.ProductionLineDescription)).FirstOrDefault(t => t != null) ?? "خط " + line.Key[2..]),
                        prod, false, ErpDocKind.Plans, line);
            Add("consumption", "حواله مصرف تولید", prod, false, ErpDocKind.Issuances, I(ErpStatusCodes.IsProduction));
            Add("productions", "سند تولید", prod, false, ErpDocKind.Productions, Okd(_in.Productions));
            Add("productionReceipts", "رسید تولید", prod, false, ErpDocKind.Receipts, R(ErpStatusCodes.RcProduction));

            Add("transfers", "حواله انتقال (همه)", dist, false, ErpDocKind.Issuances, I(ErpStatusCodes.IsTransfer));
            Add("transferReceipts", "رسید انتقال (همه)", dist, false, ErpDocKind.Receipts, R(ErpStatusCodes.RcTransfer));
            if (rc != null)
            {
                var branchFacs = (_in.Facilities ?? new()).Where(f => f.Kind == ErpFacilityKinds.Branch).Select(f => (f.Id, f.Title)).ToList();
                if (_in.Facilities == null) branchFacs = _o.BranchFacilityIds.OrderBy(x => x).Select(id => (id, "#" + K(id))).ToList();
                foreach (var (id, title) in branchFacs)
                    Add("transferReceipts-" + K(id), "رسید انتقال به " + title, dist, false, ErpDocKind.Receipts, R(ErpStatusCodes.RcTransfer)!.Where(r => r.FacilityId == id));
            }

            Add("salesIssuances", "حواله فروش", sale, false, ErpDocKind.Issuances, I(ErpStatusCodes.IsSales));
            Add("salesItems", "اقلام فروش (ثبت فروش شعب؛ بدون وضعیت)", sale, false, ErpDocKind.SalesItems, _in.Sales);

            Add("requirements", "نیازمندی تأمین (MRP؛ همه‌ی وضعیت‌ها)", sup, true, ErpDocKind.Requirements, _in.Requirements);
            Add("purchaseOrders", "سفارش خرید (همه‌ی وضعیت‌ها)", sup, false, ErpDocKind.PurchaseOrders, _in.Orders);
            Add("receiptOrderLinks", "اتصال رسید خرید به سفارش خرید", sup, false, ErpDocKind.Receipts, R(ErpStatusCodes.RcPurchase)?.Where(r => r.PurchaseOrderId is > 0));

            List<int> Counts(string key) => g.Rows.FirstOrDefault(r => r.Key == key)?.Counts ?? Enumerable.Repeat(0, n).ToList();
            g.TransferIssued = Counts("transfers");
            g.TransferReceived = Counts("transferReceipts");
            int DaysOf(string key) => Counts(key).Count(c => c > 0);
            g.Kpis.Add(new ErpStatusKpi { Key = "purchaseDays", Label = "روز دارای رسید خرید", Value = DaysOf("purchaseReceipts"), Of = n });
            g.Kpis.Add(new ErpStatusKpi { Key = "issuedNoReceipt", Label = "روز با حواله‌ی انتقال صادرشده ولی بدون هیچ رسید انتقال", Value = Enumerable.Range(0, n).Count(i => g.TransferIssued[i] > 0 && g.TransferReceived[i] == 0), Of = n });
            g.Kpis.Add(new ErpStatusKpi { Key = "planDays", Label = "روز دارای برنامه‌ی تولید", Value = DaysOf("plans"), Of = n });
            g.Kpis.Add(new ErpStatusKpi { Key = "salesDays", Label = "روز دارای اقلام فروش", Value = DaysOf("salesItems"), Of = n });
            g.Kpis.Add(new ErpStatusKpi { Key = "orderDays", Label = "روز دارای سفارش خرید", Value = DaysOf("purchaseOrders"), Of = n });
            return g;
        }

        // ======================================================================= بخش ۱۴ (بعد از ComputeLinks)

        public ErpStatusNotesSection ComputeReviewNotes()
        {
            _in.Hook?.Invoke("notes");
            var s = new ErpStatusNotesSection();
            ErpStatusNote Note(int no, string key, string caption, string level, int? value, int? of = null, IEnumerable<string>? details = null)
            {
                var x = new ErpStatusNote { No = no, Key = key, Caption = caption, Value = value, Of = of, Details = (details ?? Enumerable.Empty<string>()).Where(d => d.Length > 0).ToList() };
                x.Level = value == null ? "info" : value == 0 && level != "keep" ? "ok" : level == "keep" ? "warn" : level;
                s.Notes.Add(x);
                return x;
            }
            IEnumerable<string> Capped(IEnumerable<string> items, int total)
            {
                var l = items.Take(MaxDetails).ToList();
                if (total > l.Count) l.Add("… و " + K(total - l.Count) + " مورد دیگر");
                return l;
            }
            var rc = _in.Receipts; var iss = _in.Issuances;

            // ۱) رسید خرید تأییدشده بدون صورتحساب
            const string linksFailed = "بخش «پیوند اسناد» محاسبه نشد.";
            if (!_linksDone)
            {
                // قاعده‌های ۱ تا ۳ از نتیجه‌ی بخش ۱ می‌خوانند: بدون آن «محاسبه نشد» (نه صفرِ «خوب»)
                Note(1, "uninvoicedReceipts", "رسید خرید تأییدشده بدون صورتحساب", "warn", null, details: new[] { linksFailed });
                Note(2, "unreceivedTransfers", "حواله‌ی انتقال تأییدشده بدون رسید", "bad", null, details: new[] { linksFailed });
                Note(3, "voidedWithReceipt", "حواله‌ی انتقال باطل‌شده که رسید تأییدشده دارد", "bad", null, details: new[] { linksFailed });
            }
            else if (_uninvoiced == null) Note(1, "uninvoicedReceipts", "رسید خرید تأییدشده بدون صورتحساب", "warn", null, details: new[] { "رسیدهای متصل به صورتحساب‌ها از ERP خوانده نشد." });
            else
            {
                var today = _uninvoiced.Count(r => Day(ErpDocKind.Receipts, r) == _o.Today);
                Note(1, "uninvoicedReceipts", "رسید خرید تأییدشده بدون صورتحساب", "warn", _uninvoiced.Count,
                    details: new[] { today > 0 ? K(today) + " مورد مال امروز" : "" }.Concat(Capped(_uninvoiced.OrderBy(r => r.Id).Select(r => Ref(r) + " (" + Jal(Day(ErpDocKind.Receipts, r)) + ")"), _uninvoiced.Count)));
            }

            // ۲) حواله‌ی انتقال تأییدشده بدون رسید
            if (!_linksDone) { }
            else if (_unreceived == null) Note(2, "unreceivedTransfers", "حواله‌ی انتقال تأییدشده بدون رسید", "bad", null, details: new[] { "حواله‌ها یا رسیدها از ERP خوانده نشد." });
            else
            {
                var late = _unreceived.Count(x => x.Days > _in.LateDays);
                Note(2, "unreceivedTransfers", "حواله‌ی انتقال تأییدشده بدون رسید", "bad", _unreceived.Count,
                    details: new[] { _unreceived.Count > 0 ? K(late) + " مورد «دیرکرد» (بیش از " + K(_in.LateDays) + " روز در راه؛ حداکثر " + K(_unreceived.Max(x => x.Days)) + " روز)" : "" }
                        .Concat(Capped(_unreceived.OrderByDescending(x => x.Days).Select(x => Ref(x.Doc) + " — " + K(x.Days) + " روز"), _unreceived.Count)));
            }

            // ۳) حواله‌ی انتقال باطل‌شده که رسید تأییدشده دارد
            if (!_linksDone) { }
            else if (iss == null || rc == null) Note(3, "voidedWithReceipt", "حواله‌ی انتقال باطل‌شده که رسید تأییدشده دارد", "bad", null);
            else
            {
                var voided = Of(iss, ErpStatusCodes.IsTransfer, false).Where(t => t.Status == ErpStatusCodes.Void && _receivedIssuanceIds.Contains(t.Id)).ToList();
                Note(3, "voidedWithReceipt", "حواله‌ی انتقال باطل‌شده که رسید تأییدشده دارد", "bad", voided.Count, details: Capped(voided.Select(Ref), voided.Count));
            }

            // ۴) سندهای موقت‌مانده به تفکیک هدف
            if (iss == null && rc == null) Note(4, "tempDocs", "سند انبار موقت‌مانده (رسید و حواله)", "warn", null);
            else
            {
                var ip = Map(_in.IssuancePurposes, x => x.Code, x => x.Title);
                var rp = Map(_in.ReceiptPurposes, x => x.Code, x => x.Title);
                var parts = (iss ?? Empty).Where(d => d.Status == ErpStatusCodes.Temp).GroupBy(d => d.Purpose ?? 0)
                    .Select(g => (Label: "حواله " + (ip.TryGetValue(g.Key, out var t) ? t : "هدف " + K(g.Key)), Count: g.Count()))
                    .Concat((rc ?? Empty).Where(d => d.Status == ErpStatusCodes.Temp).GroupBy(d => d.Purpose ?? 0)
                        .Select(g => (Label: "رسید " + (rp.TryGetValue(g.Key, out var t) ? t : "هدف " + K(g.Key)), Count: g.Count())))
                    .OrderByDescending(x => x.Count).ToList();
                Note(4, "tempDocs", "سند انبار موقت‌مانده (رسید و حواله)", "warn", parts.Sum(x => x.Count), details: parts.Select(x => x.Label + ": " + K(x.Count)));
            }

            // ۵) برنامه‌ی تولید بدون هیچ سند تأییدشده
            if (_in.Plans == null || iss == null || _in.Productions == null) Note(5, "plansWithoutDocs", "برنامه‌ی تولید بدون هیچ سند تأییدشده", "warn", null);
            else
            {
                var withDoc = Of(iss, ErpStatusCodes.IsProduction).Where(x => x.ProductionPlanId is > 0).Select(x => x.ProductionPlanId!.Value)
                    .Concat(_in.Productions.Where(Ok).Where(x => x.RelatedToPlanId is > 0).Select(x => x.RelatedToPlanId!.Value))
                    .Concat(Of(rc, ErpStatusCodes.RcProduction).Where(x => x.ProductionPlanId is > 0).Select(x => x.ProductionPlanId!.Value)).ToHashSet();
                var bare = _in.Plans.Where(p => !withDoc.Contains(p.Id)).ToList();
                Note(5, "plansWithoutDocs", "برنامه‌ی تولید بدون هیچ سند تأییدشده (حواله‌ی مصرف، سند تولید یا رسید تولید)", "warn", bare.Count, _in.Plans.Count,
                    bare.GroupBy(p => p.Status ?? 0).OrderByDescending(g => g.Count())
                        .Select(g => (_in.PlanStatusTitles.TryGetValue(g.Key, out var t) ? t : Clean(g.First().StatusName) ?? "وضعیت " + K(g.Key)) + ": " + K(g.Count())));
            }

            // ۶) کالای بدون BOM (واسط و نهایی) با کد
            if (_in.Products == null || _in.Pfas == null || _in.Boms == null) Note(6, "noBom", "کالای بدون BOM (واسط و نهایی)", "bad", null);
            else
            {
                var pfaToProduct = _in.Pfas.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().ProductId);
                var withBom = _in.Boms.Select(b => pfaToProduct.TryGetValue(b.ProductFeatureApplicabilityId, out var pid) ? pid : 0).Where(x => x > 0).ToHashSet();
                var semi = _in.Products.Where(p => K(p.Type) == _o.TypeSemi && !withBom.Contains(p.Id)).ToList();
                var final = _in.Products.Where(p => K(p.Type) == _o.TypeFinal && !withBom.Contains(p.Id)).ToList();
                string Codes(List<ErpProduct> l) => string.Join("، ", l.OrderBy(p => p.Code, StringComparer.Ordinal).Take(MaxDetails).Select(p => Code(p.Code, p.Id))) + (l.Count > MaxDetails ? "، …" : "");
                Note(6, "noBom", "کالای بدون BOM (واسط و نهایی)", "bad", semi.Count + final.Count, details: new[]
                {
                    semi.Count > 0 ? K(semi.Count) + " کالای واسط: " + Codes(semi) : "",
                    final.Count > 0 ? K(final.Count) + " محصول نهایی: " + Codes(final) : ""
                });
            }

            // ۷) سند با تاریخ آینده
            var all = new (string Title, ErpDocKind Kind, List<ErpDocHeader>? Docs)[]
            {
                ("رسید", ErpDocKind.Receipts, rc), ("حواله", ErpDocKind.Issuances, iss), ("صورتحساب خرید", ErpDocKind.PurchaseInvoices, _in.Invoices),
                ("صورتحساب مرجوعی خرید", ErpDocKind.ReturnedPurchaseInvoices, _in.Returned), ("سند تولید", ErpDocKind.Productions, _in.Productions),
                ("برنامه تولید", ErpDocKind.Plans, _in.Plans), ("تعدیل انبار", ErpDocKind.Adjustments, _in.Adjustments),
                ("سفارش خرید", ErpDocKind.PurchaseOrders, _in.Orders), ("آیتم فروش", ErpDocKind.SalesItems, _in.Sales)
            };
            var future = all.SelectMany(a => (a.Docs ?? Empty).Select(d => (a.Title, Doc: d, Day: Day(a.Kind, d)))).Where(x => x.Day > _o.Today).ToList();
            Note(7, "futureDocs", "سند با تاریخ آینده (بعد از روز محاسبه)", "info", future.Count, all.Sum(a => a.Docs?.Count ?? 0),
                Capped(future.OrderBy(x => x.Day).Select(x => x.Title + " " + Ref(x.Doc) + " (" + Jal(x.Day) + ")"), future.Count));

            // ۸) ردیف موجودی با میانگین قیمت صفر
            if (_in.Inventory == null) Note(8, "zeroAverage", "ردیف موجودی با میانگین قیمت صفر", "bad", null);
            else if (_in.Inventory.Count > 0 && _in.Inventory.All(i => i.AveragePrice == null))
                Note(8, "zeroAverage", "ردیف موجودی با میانگین قیمت صفر", "bad", null, details: new[] { "ERP میانگین قیمت ردیف‌های موجودی را نداد." });
            else
            {
                // مخرج: فقط ردیف‌هایی که ERP میانگینشان را داد
                var known = _in.Inventory.Where(i => i.AveragePrice != null).ToList();
                var unknown = _in.Inventory.Count - known.Count;
                var zero = known.Where(i => i.AveragePrice == 0m).ToList();
                var pos = zero.Count(i => i.OnHandQty > 0);
                Note(8, "zeroAverage", "ردیف موجودی با میانگین قیمت صفر؛ ارزش ریالی آن‌ها قابل محاسبه نیست", "bad", zero.Count, known.Count, new[]
                {
                    zero.Count > 0 ? K(pos) + " ردیف از آن‌ها موجودی مثبت دارند" : "",
                    unknown > 0 ? K(unknown) + " ردیف بدون میانگین قیمت در ERP (شمرده نشد)" : ""
                });
            }

            // ۹) سفارش خرید و آیتم فروش استفاده نشده
            if (_in.Orders == null || _in.Sales == null) Note(9, "unusedModules", "سفارش خرید و آیتم فروش در دوره", "warn", null);
            else
            {
                var x = Note(9, "unusedModules", "سفارش خرید و آیتم فروش در دوره", "keep", _in.Orders.Count + _in.Sales.Count, details: new[]
                {
                    "سفارش خرید: " + K(_in.Orders.Count) + (_in.Orders.Count == 0 ? " (استفاده نشده)" : ""),
                    "آیتم فروش: " + K(_in.Sales.Count) + (_in.Sales.Count == 0 ? " (استفاده نشده)" : "")
                });
                x.Level = _in.Orders.Count == 0 || _in.Sales.Count == 0 ? "warn" : "ok";
            }

            // ۱۰) انبارهای دارای موجودی که آخرین تعدیل (انبارگردانی) را دارند
            if (_in.Inventory == null || _in.Adjustments == null) Note(10, "lastAdjustment", "انبار دارای موجودی که آخرین تعدیل انبار را دارد", "warn", null);
            else
            {
                var fac = Map(_in.Facilities ?? new(), f => f.Id, f => f.Title);
                var stocked = _in.Inventory.Where(i => i.OnHandQty > 0 && i.FacilityId is > 0).Select(i => i.FacilityId!.Value).ToHashSet();
                var adj = _in.Adjustments.Where(Ok).Select(a => (Doc: a, Day: Day(ErpDocKind.Adjustments, a))).Where(x => x.Day != null).ToList();
                if (adj.Count == 0)
                    Note(10, "lastAdjustment", "انبار دارای موجودی که آخرین تعدیل انبار را دارد", "keep", 0, stocked.Count, new[] { "تعدیل تأییدشده‌ای در دوره نیست" });
                else
                {
                    var last = adj.Max(x => x.Day)!.Value;
                    var hit = adj.Where(x => x.Day == last).Select(x => x.Doc.FacilityId ?? 0).Where(stocked.Contains).Distinct().OrderBy(x => x).ToList();
                    Note(10, "lastAdjustment", "انبار دارای موجودی که تعدیل آخرین روز تعدیل دوره (" + Jal(last) + ") را دارند", "keep", hit.Count, stocked.Count,
                        hit.Select(id => fac.TryGetValue(id, out var t) ? t : "#" + K(id)));
                    s.Notes[^1].Level = hit.Count < stocked.Count ? "warn" : "ok";
                }
            }

            // ۱۱) ایراد داده‌ی پایه
            if (_in.Products == null || _in.Pfas == null) Note(11, "masterFaults", "ایراد داده‌ی پایه (ضریب واحد صفر، محصول نهایی بدون PFA)", "info", null);
            else
            {
                var zeroFactor = _in.Pfas.Where(p => p.UnitFactor == 0m).ToList();
                var withPfa = _in.Pfas.Select(p => p.ProductId).ToHashSet();
                var noPfa = _in.Products.Where(p => K(p.Type) == _o.TypeFinal && !withPfa.Contains(p.Id)).ToList();
                Note(11, "masterFaults", "ایراد داده‌ی پایه (ضریب واحد صفر، محصول نهایی بدون PFA)", "info", zeroFactor.Count + noPfa.Count,
                    details: Capped(zeroFactor.Select(p => "ضریب واحد صفر: " + Code(p.Code, p.Id))
                        .Concat(noPfa.Select(p => "محصول نهایی بدون PFA: " + Code(p.Code, p.Id))), zeroFactor.Count + noPfa.Count));
            }

            // ۱۲) فاز ۳ (قاعده‌ی ۶ الگو): رسید تولید در انباری غیر از انبار فلوی خط برنامه
            FlowReceiptNote(s);
            return s;
        }
    }
}
