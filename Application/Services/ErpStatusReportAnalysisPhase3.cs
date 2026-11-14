using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Services
{
    /// <summary>
    /// فاز ۳ «گزارش وضعیت ERP»: بخش ۲ (فلو تراکنش‌ها)، بخش ۴ (برنامه تولید تا انتقال به شعب)، بخش ۵ (فلوهای هدف)، بخش ۶ (ماژول فروش)
    /// و قاعده‌ی ۱۲ بخش ۱۴ (رسید تولید در انبار غیر از انبار فلو) — همه در حافظه از داده‌های فاز ۱ و ۲ (هیچ فراخوانی ERP).
    /// برنامه ↔ فلو فقط از «خط برنامه → فلو → انبار» (تنظیم ErpStatusFlows)، نه نگاشت کالا به خط.
    /// </summary>
    public sealed partial class ErpStatusReportAnalysis
    {
        // ======================================================================= کمکی‌های مشترک فاز ۳

        private (List<(ErpDocHeader Prod, ErpDocHeader Receipt)> Pairs, List<ErpDocHeader> Comparable)? _pairs;

        /// <summary>جفت تخمینی سند تولید تأییدشده ↔ رسید تولید تأییدشده‌ی هم‌روز، هم‌کالا و هم‌مقدار (همان قاعده‌ی بخش ۱)</summary>
        private (List<(ErpDocHeader Prod, ErpDocHeader Receipt)> Pairs, List<ErpDocHeader> Comparable) ProductionPairs()
        {
            if (_pairs is { } cached) return cached;
            var pool = Of(_in.Receipts, ErpStatusCodes.RcProduction).Where(r => Lines(r).Count > 0 && Day(ErpDocKind.Receipts, r) != null)
                .GroupBy(r => (Day(ErpDocKind.Receipts, r)!.Value, Signature(Lines(r))))
                .ToDictionary(g => g.Key, g => new Queue<ErpDocHeader>(g.OrderBy(r => r.Id)));
            // سند تولید بدون سطر یا بدون تاریخ قابل جفت‌کردن نیست: از مخرج بیرون و در توضیح
            var comparable = (_in.Productions ?? Empty).Where(Ok).Where(p => Lines(p).Count > 0 && Day(ErpDocKind.Productions, p) != null).OrderBy(p => p.Id).ToList();
            var pairs = new List<(ErpDocHeader Prod, ErpDocHeader Receipt)>();
            foreach (var p in comparable)
                if (pool.TryGetValue((Day(ErpDocKind.Productions, p)!.Value, Signature(Lines(p))), out var q) && q.Count > 0) pairs.Add((p, q.Dequeue()));
            _pairs = (pairs, comparable);
            return _pairs.Value;
        }

        private Dictionary<int, ErpStatusFacility>? _fac;
        private Dictionary<int, ErpStatusFacility> Fac => _fac ??= Map(_in.Facilities ?? new(), f => f.Id, f => f);
        private string FacTitle(int id) => Fac.TryGetValue(id, out var f) ? f.Title : Id("#" + K(id));
        /// <summary>عنوان انبار؛ null یا ۰ = «انبار نامشخص»</summary>
        private string FacOrUnknown(int? id) => id is > 0 ? FacTitle(id.Value) : "انبار نامشخص";
        private string FacKind(int id) => Fac.TryGetValue(id, out var f) ? f.Kind : ErpFacilityKinds.Other;

        private List<int> BranchFacilities() => _in.Facilities != null
            ? _in.Facilities.Where(f => f.Kind == ErpFacilityKinds.Branch).OrderBy(f => f.Title, StringComparer.Ordinal).Select(f => f.Id).ToList()
            : _o.BranchFacilityIds.OrderBy(x => x).ToList();

        private static string DocNo(ErpDocHeader d) => Clean(d.ReferenceNo) ?? Clean(d.Number) ?? "#" + K(d.Id);

        private List<ErpStatusPart> ByStatus(IEnumerable<ErpDocHeader> docs)
        {
            var st = Map(_in.Statuses, x => x.Code, x => x.Title);
            return docs.GroupBy(d => d.Status ?? 0).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                .Select(g => new ErpStatusPart { Label = st.TryGetValue(g.Key, out var t) ? t : Clean(g.First().StatusName) ?? "وضعیت " + K(g.Key), Count = g.Count() }).ToList();
        }

        /// <summary>یک برنامه با اسناد وصل‌شده‌اش (حواله‌ی مصرف و رسید تولید با productionPlanId، سند تولید با relatedToPlanId؛ رسید بدون شناسه از جفت تخمینی)</summary>
        private sealed class PlanInfo
        {
            public ErpDocHeader Plan = null!;
            public DateOnly? Day;
            public string LineKey = string.Empty;
            public int? LineCode;
            public ErpStatusFlowDef? Flow;
            public bool Test;
            public readonly List<ErpDocHeader> ConsOk = new(), ConsOther = new(), ProdOk = new(), ProdOther = new(), RecOk = new(), RecOther = new();
            public bool AnyOk => ConsOk.Count > 0 || ProdOk.Count > 0 || RecOk.Count > 0;
            /// <summary>شاخص‌های فلو (بخش ۵ و قاعده‌ی ۱۲): خط فلو، نه آزمایشی</summary>
            public bool InFlow(ErpStatusFlowDef f) => Flow == f && !Test;
        }

        private List<PlanInfo>? _planInfos;

        private List<PlanInfo> PlanInfos()
        {
            if (_planInfos != null) return _planInfos;
            var flows = _in.Flows.Flows ?? new();
            var test = (_in.Flows.TestLines ?? new()).ToHashSet();
            var infos = (_in.Plans ?? Empty).GroupBy(p => p.Id).Select(g => g.First()).Select(p => new PlanInfo
            {
                Plan = p,
                Day = Day(ErpDocKind.Plans, p),
                LineCode = p.ProductionLineCode,
                LineKey = p.ProductionLineCode is { } c ? "c:" + K(c) : Clean(p.ProductionLineDescription) is { } d ? "d:" + d : "",
                Flow = p.ProductionLineCode is { } fc ? flows.FirstOrDefault(f => f.Lines.Contains(fc)) : null,
                Test = p.ProductionLineCode is { } tc && test.Contains(tc)
            }).OrderBy(x => x.Day ?? DateOnly.MaxValue).ThenBy(x => x.Plan.Id).ToList();
            var byId = infos.ToDictionary(x => x.Plan.Id);
            foreach (var c in (_in.Issuances ?? Empty).Where(d => d.Purpose == ErpStatusCodes.IsProduction && d.ProductionPlanId is > 0))
                if (byId.TryGetValue(c.ProductionPlanId!.Value, out var x)) (Ok(c) ? x.ConsOk : x.ConsOther).Add(c);
            foreach (var p in _in.Productions ?? Empty)
                if (p.RelatedToPlanId is > 0 && byId.TryGetValue(p.RelatedToPlanId.Value, out var x)) (Ok(p) ? x.ProdOk : x.ProdOther).Add(p);
            foreach (var r in (_in.Receipts ?? Empty).Where(d => d.Purpose == ErpStatusCodes.RcProduction && d.ProductionPlanId is > 0))
                if (byId.TryGetValue(r.ProductionPlanId!.Value, out var x)) (Ok(r) ? x.RecOk : x.RecOther).Add(r);
            // رسید تولید بدون شناسه‌ی برنامه: از جفت تخمینی «سند تولید ↔ رسید» به برنامه‌ی سند تولید
            if (_in.Productions != null && _in.Receipts != null)
                foreach (var (prod, rec) in ProductionPairs().Pairs)
                    if (rec.ProductionPlanId is not > 0 && prod.RelatedToPlanId is > 0 && byId.TryGetValue(prod.RelatedToPlanId.Value, out var x) && !x.RecOk.Contains(rec))
                        x.RecOk.Add(rec);
            return _planInfos = infos;
        }

        /// <summary>رسیدهای تأییدشده‌ی برنامه‌های هر فلو (بدون خطوط آزمایشی) و انبارهای مغایر</summary>
        private List<(ErpStatusFlowDef Flow, int Total, List<(int Facility, int Count)> Wrong)> FlowReceiptCheck()
        {
            var infos = PlanInfos();
            // هر رسید فقط یک بار و برای یک برنامه: پیوند شناسه (productionPlanId) بر جفت تخمینی مقدم است
            var owner = infos.SelectMany(p => p.RecOk.Select(r => (Plan: p, Rec: r))).GroupBy(x => x.Rec.Id)
                .Select(g => g.FirstOrDefault(x => x.Rec.ProductionPlanId == x.Plan.Plan.Id) is { Rec: not null } byId ? byId : g.First()).ToList();
            return (_in.Flows.Flows ?? new()).Select(f =>
            {
                var recs = owner.Where(x => x.Plan.InFlow(f)).Select(x => x.Rec).ToList();
                var wrong = recs.Where(r => (r.FacilityId ?? 0) != f.FacilityId).GroupBy(r => r.FacilityId ?? 0)
                    .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
                return (f, recs.Count, wrong);
            }).ToList();
        }

        // ======================================================================= بخش ۱۴ — قاعده‌ی ۱۲

        private void FlowReceiptNote(ErpStatusNotesSection s)
        {
            const string caption = "رسید تولید در انباری غیر از انبار فلوی خط برنامه (خط برنامه ← فلو ← انبار)";
            var note = new ErpStatusNote { No = 12, Key = "flowReceiptWarehouse", Caption = caption };
            s.Notes.Add(note);
            if (_in.Plans == null || _in.Receipts == null)
            {
                note.Level = "info";
                note.Details.Add("برنامه‌ها یا رسیدها از ERP خوانده نشد.");
                return;
            }
            var check = FlowReceiptCheck();
            note.Value = check.Sum(c => c.Wrong.Sum(w => w.Count));
            note.Of = check.Sum(c => c.Total);
            note.Level = note.Value > 0 ? "bad" : "ok";
            foreach (var (flow, total, wrong) in check)
            {
                if (total == 0) continue;
                if (wrong.Count == 0) note.Details.Add(K(total) + " رسید " + flow.Title + " همه در " + FacTitle(flow.FacilityId));
                foreach (var (fac, n) in wrong)
                    note.Details.Add(K(n) + " از " + K(total) + " رسید " + flow.Title + " در " + FacOrUnknown(fac));
            }
        }

        // ======================================================================= بخش ۲

        public ErpStatusFlowDiagram ComputeFlowDiagram()
        {
            _in.Hook?.Invoke("diagram");
            var g = new ErpStatusFlowDiagram();
            var rc = _in.Receipts; var iss = _in.Issuances;
            ErpStatusFlowNode Node(string key, string band, int col, int row, string title, int? count, string? sub = null, List<ErpStatusPart>? parts = null)
            {
                var n = new ErpStatusFlowNode { Key = key, Band = band, Col = col, Row = row, Title = title, Count = count, Sub = sub, Parts = parts ?? new() };
                g.Nodes.Add(n);
                return n;
            }
            void Edge(string from, string to, int? count, string? label, bool logical)
                => g.Edges.Add(new ErpStatusFlowEdge { From = from, To = to, Count = count, Label = label, Logical = logical });
            ErpStatusOtherDoc? Other(string key) => _in.OtherDocs.FirstOrDefault(o => o.Key == key);
            ErpStatusLinkRow? Link(string key) => _links?.Docs.FirstOrDefault(d => d.Key == key);
            List<ErpDocHeader>? All(List<ErpDocHeader>? docs, int purpose) => docs?.Where(d => d.Purpose == purpose).ToList();
            bool Stock(int? fac) => fac is > 0 && FacKind(fac.Value) is ErpFacilityKinds.Central or ErpFacilityKinds.Production;

            // ---------- ۱) خرید و صورتحساب ----------
            var purchaseAll = All(rc, ErpStatusCodes.RcPurchase);
            var purchaseOk = Of(rc, ErpStatusCodes.RcPurchase);
            Node("suppliers", ErpFlowBands.Buy, 0, 0, "تأمین‌کننده", rc == null ? null : purchaseOk.Select(r => r.Supplier ?? r.SupplierId).Where(x => x is > 0).Distinct().Count(),
                "دارای رسید خرید تأییدشده", _in.PartyCount is { } pc ? new() { new() { Label = "طرف حساب", Count = pc } } : null);
            Node("purchaseReceipts", ErpFlowBands.Buy, 1, 0, "رسید خرید", purchaseAll?.Count, null, purchaseAll == null ? null : ByStatus(purchaseAll));
            var inv = Other("purchaseInvoices");
            var invParts = new List<ErpStatusPart>();
            if (inv?.Lines is { } il) invParts.Add(new() { Label = "ردیف", Count = il });
            invParts.AddRange(inv?.Statuses ?? new());
            Node("invoices", ErpFlowBands.Buy, 2, 0, "صورتحساب خرید", inv?.Count, null, invParts).Amount = inv?.ConfirmedAmount;
            Node("returned", ErpFlowBands.Buy, 3, 0, "صورتحساب مرجوعی خرید", Other("returnedInvoices")?.Count);
            Node("purchaseWh", ErpFlowBands.Buy, 1, 1, "انبار مرکزی / تولید", rc == null ? null : purchaseOk.Count(r => Stock(r.FacilityId)), "ورود کالای خریداری‌شده (رسید تأییدشده)");
            Edge("suppliers", "purchaseReceipts", null, null, false);
            var ri = Link("receiptInvoice"); var ir = Link("invoiceReceipt");
            Edge("purchaseReceipts", "invoices", ri?.Linked, ri?.Linked == null ? null : K(ri.Linked.Value) + " رسید ← " + (ir?.Linked is { } n ? K(n) + " صورتحساب" : "صورتحساب"), false);
            Edge("invoices", "returned", null, null, true);
            Edge("purchaseReceipts", "purchaseWh", null, null, true);

            // ---------- ۲) برنامه‌ریزی و تولید ----------
            var infos = _in.Plans == null ? null : PlanInfos();
            Node("requirements", ErpFlowBands.Plan, 0, 0, "درخواست شعب / نیازمندی", _in.Requirements?.Count, "نیازمندی تأمین ثبت‌شده");
            Node("plans", ErpFlowBands.Plan, 1, 0, "برنامه تولید", infos?.Count, null, Other("plans")?.Statuses);
            var consAll = All(iss, ErpStatusCodes.IsProduction);
            Node("consumption", ErpFlowBands.Plan, 2, 0, "حواله مصرف تولید", consAll?.Count, "خروج مواد به آشپزخانه",
                consAll == null ? null : new() { new() { Label = "تأییدشده", Count = consAll.Count(Ok) } });
            var prod = Other("productions");
            Node("productions", ErpFlowBands.Plan, 3, 0, "سند تولید (آشپزخانه)", prod?.Count, null, prod?.Statuses);
            var prAll = All(rc, ErpStatusCodes.RcProduction);
            Node("productionReceipts", ErpFlowBands.Plan, 4, 0, "رسید تولید", prAll?.Count, null, prAll == null ? null : ByStatus(prAll));
            Node("bom", ErpFlowBands.Plan, 3, 1, "BOM", _in.Bom?.Total ?? _in.Boms?.Count, "نسخه‌ی فعال");
            Node("productionWh", ErpFlowBands.Plan, 4, 1, "انبار مرکزی / تولید", prAll == null ? null : prAll.Where(Ok).Count(r => Stock(r.FacilityId)), "ورود فرآورده‌های تولیدشده (رسید تأییدشده)");
            Edge("requirements", "plans", null, null, true);
            int? Plans(Func<PlanInfo, bool> f) => infos?.Count(f);
            Edge("plans", "consumption", iss == null ? null : Plans(p => p.ConsOk.Count > 0), iss == null || infos == null ? null : K(Plans(p => p.ConsOk.Count > 0)!.Value) + " برنامه", false);
            Edge("consumption", "productions", _in.Productions == null ? null : Plans(p => p.ProdOk.Count > 0),
                _in.Productions == null || infos == null ? null : K(Plans(p => p.ProdOk.Count > 0)!.Value) + " برنامه با سند تولید", false);
            Edge("productions", "productionReceipts", rc == null ? null : Plans(p => p.ProdOk.Count > 0 && p.RecOk.Count > 0),
                rc == null || infos == null ? null : K(Plans(p => p.ProdOk.Count > 0 && p.RecOk.Count > 0)!.Value) + " برنامه با رسید", false);
            Edge("bom", "productions", null, null, true);
            Edge("productionReceipts", "productionWh", null, null, true);

            // ---------- ۳) توزیع به شعب و مصارف ----------
            var stockFacs = (_in.Facilities ?? new()).Count(f => f.Kind is ErpFacilityKinds.Central or ErpFacilityKinds.Production);
            Node("stockWh", ErpFlowBands.Dist, 0, 0, "موجودی انبار مرکزی / تولید", _in.Facilities == null ? null : stockFacs, "انبار مرکزی و انبارهای تولید");
            var trAll = All(iss, ErpStatusCodes.IsTransfer);
            var trOk = Of(iss, ErpStatusCodes.IsTransfer);
            Node("transfers", ErpFlowBands.Dist, 1, 0, "حواله انتقال", trAll?.Count, "مبدأ اصلی (تأییدشده)",
                trAll == null ? null : trOk.GroupBy(t => t.FacilityId ?? 0).OrderByDescending(x => x.Count()).Take(2)
                    .Select(x => new ErpStatusPart { Label = x.Key == 0 ? "نامشخص" : FacTitle(x.Key), Count = x.Count() }).ToList());
            var trRecAll = All(rc, ErpStatusCodes.RcTransfer);
            Node("transferReceipts", ErpFlowBands.Dist, 2, 0, "رسید انتقال", trRecAll?.Count, null, trRecAll == null ? null : ByStatus(trRecAll));
            List<ErpStatusPart>? destParts = null;
            int? destCount = null;
            if (iss != null)
            {
                var dests = trOk.Where(t => t.DestinationFacilityId is > 0).GroupBy(t => t.DestinationFacilityId!.Value).ToList();
                destCount = dests.Count;
                string KindLabel(string k) => k switch
                {
                    ErpFacilityKinds.Branch => "انبار شعبه", ErpFacilityKinds.Production => "انبار تولید",
                    ErpFacilityKinds.Central => "انبار مرکزی", _ => "سایر"
                };
                var order = new[] { ErpFacilityKinds.Branch, ErpFacilityKinds.Production, ErpFacilityKinds.Central, ErpFacilityKinds.Other };
                destParts = dests.GroupBy(d => FacKind(d.Key)).OrderBy(x => Array.IndexOf(order, x.Key))
                    .Select(x => new ErpStatusPart { Label = KindLabel(x.Key) + " (" + K(x.Sum(d => d.Count())) + " حواله)", Count = x.Count() }).ToList();
            }
            Node("destinations", ErpFlowBands.Dist, 3, 0, "انبار مقصد", destCount, "مقصد حواله‌های انتقال تأییدشده", destParts);
            var ip = Map(_in.IssuancePurposes, x => x.Code, x => x.Title);
            var others = iss?.Where(d => d.Purpose != ErpStatusCodes.IsTransfer && d.Purpose != ErpStatusCodes.IsProduction).ToList();
            Node("otherIssuances", ErpFlowBands.Dist, 1, 1, "مصارف و خروج‌های دیگر (حواله)", others?.Count, null,
                others?.GroupBy(d => d.Purpose ?? 0).OrderByDescending(x => x.Count())
                    .Select(x => new ErpStatusPart { Label = ip.TryGetValue(x.Key, out var t) ? t : "هدف " + K(x.Key), Count = x.Count() }).ToList());
            var adj = _in.Adjustments;
            List<ErpStatusPart>? adjParts = null;
            if (adj != null)
            {
                adjParts = new() { new() { Label = "ردیف", Count = adj.Sum(a => a.Items?.Count ?? 0) } };
                var days = adj.Select(a => Day(ErpDocKind.Adjustments, a)).Where(d => d != null).Select(d => d!.Value).Distinct().OrderBy(d => d).ToList();
                adjParts.AddRange(days.Take(5).Select(d => new ErpStatusPart { Label = Jal(d) }));
                if (days.Count > 5) adjParts.Add(new ErpStatusPart { Label = "… و " + K(days.Count - 5) + " روز دیگر" });
            }
            Node("adjustments", ErpFlowBands.Dist, 2, 1, "تعدیل انبار", adj?.Count, null, adjParts);
            Edge("stockWh", "transfers", null, null, true);
            var tr = Link("transferReceipt");
            Edge("transfers", "transferReceipts", tr?.Linked, tr?.Linked == null ? null : K(tr.Linked.Value) + " از " + K(tr.Total ?? 0) + " حواله‌ی تأییدشده رسید دارند", false);
            Edge("transferReceipts", "destinations", null, null, true);
            Edge("stockWh", "otherIssuances", null, null, true);
            return g;
        }

        // ======================================================================= بخش ۴

        public ErpStatusPlanFlowSection ComputePlanFlow()
        {
            _in.Hook?.Invoke("plans");
            if (_in.Plans == null) throw new InvalidOperationException("برنامه‌های تولید از ERP خوانده نشد.");
            var s = new ErpStatusPlanFlowSection();
            var infos = PlanInfos();
            s.TotalPlans = infos.Count;

            // ---------- خطوط ----------
            var lineKeys = infos.Select(p => p.LineKey).Distinct()
                .OrderBy(k => k.StartsWith("c:", StringComparison.Ordinal) ? 0 : k.Length == 0 ? 2 : 1)
                .ThenBy(k => k.StartsWith("c:", StringComparison.Ordinal) ? int.Parse(k[2..], System.Globalization.CultureInfo.InvariantCulture) : 0)
                .ThenBy(k => k, StringComparer.Ordinal).ToList();
            var lineIndex = lineKeys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
            string RecLabel(PlanInfo p) => p.RecOk.Count > 0 ? FacOrUnknown(p.RecOk[0].FacilityId) : "رسید پیدا نشد";
            List<ErpStatusPart> RecParts(IEnumerable<PlanInfo> ps) => ps.Where(p => p.ProdOk.Count > 0).GroupBy(RecLabel)
                .OrderBy(x => x.Key == "رسید پیدا نشد" ? 1 : 0).ThenByDescending(x => x.Count())
                .Select(x => new ErpStatusPart { Label = x.Key, Count = x.Count() }).ToList();
            foreach (var key in lineKeys)
            {
                var ps = infos.Where(p => p.LineKey == key).ToList();
                var first = ps[0];
                s.Lines.Add(new ErpStatusPlanLine
                {
                    Code = first.LineCode,
                    Title = ps.Select(p => LineTitle(p.Plan.ProductionLineDescription)).FirstOrDefault(t => t != null)
                            ?? (first.LineCode is { } c ? "خط " + K(c) : "بدون خط"),
                    Flow = first.Flow?.Key,
                    Test = first.Test,
                    Plans = ps.Count,
                    Products = ps.Sum(p => Lines(p.Plan).Count),
                    WithProduction = ps.Count(p => p.ProdOk.Count > 0),
                    FullChain = ps.Count(p => p.ConsOk.Count > 0 && p.ProdOk.Count > 0),
                    ReceiptWarehouses = RecParts(ps)
                });
            }

            // ---------- وعده‌ها و وضعیت‌ها ----------
            s.Meals = infos.Select(p => Clean(p.Plan.MealTitle)).Where(m => m != null).GroupBy(m => m!).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            var mealIndex = s.Meals.Select((m, i) => (m, i)).ToDictionary(x => x.m, x => x.i);
            s.PlanStatuses = infos.Select(p => p.Plan.Status ?? 0).Distinct().OrderBy(c => c).Select(c => new ErpStatusCode
            {
                Code = c,
                Title = _in.PlanStatusTitles.TryGetValue(c, out var t) ? t : Clean(infos.First(p => (p.Plan.Status ?? 0) == c).Plan.StatusName) ?? "وضعیت " + K(c)
            }).ToList();

            // ---------- مقصد انتقال‌ها (همان روز یا فردای رسید، کالای مشترک با رسید) ----------
            var transfers = Of(_in.Issuances, ErpStatusCodes.IsTransfer).Where(t => t.DestinationFacilityId is > 0 && t.FacilityId is > 0)
                .GroupBy(t => t.FacilityId!.Value).ToDictionary(g => g.Key, g => g.ToList());
            Dictionary<int, HashSet<int>> Moved(PlanInfo p)
            {
                var r = new Dictionary<int, HashSet<int>>();
                foreach (var rec in p.RecOk)
                {
                    // انبار نامعلوم (null) کلید مشترک ۰ می‌شد: کنار گذاشته می‌شود
                    if (rec.FacilityId is not > 0 || Day(ErpDocKind.Receipts, rec) is not { } d || !transfers.TryGetValue(rec.FacilityId.Value, out var ts)) continue;
                    var pf = Lines(rec).Keys.ToHashSet();
                    foreach (var t in ts)
                    {
                        if (Day(ErpDocKind.Issuances, t) is not { } td || td < d || td > d.AddDays(1)) continue;
                        var shared = Lines(t).Keys.Where(pf.Contains).ToList();
                        if (shared.Count == 0) continue;
                        if (!r.TryGetValue(t.DestinationFacilityId!.Value, out var set)) r[t.DestinationFacilityId.Value] = set = new();
                        set.UnionWith(shared);
                    }
                }
                return r;
            }
            var moved = infos.ToDictionary(p => p.Plan.Id, Moved);
            s.Destinations = moved.Values.SelectMany(m => m.Keys).Distinct()
                .Select(id => new ErpStatusPlanDest { Id = id, Title = FacTitle(id), Kind = FacKind(id) })
                .OrderBy(d => d.Kind == ErpFacilityKinds.Branch ? 0 : d.Kind == ErpFacilityKinds.Production ? 1 : d.Kind == ErpFacilityKinds.Central ? 2 : 3)
                .ThenBy(d => d.Title, StringComparer.Ordinal).ToList();

            // ---------- ماتریس (فشرده؛ حداکثر ۴۰۰ برنامه‌ی اول به ترتیب تاریخ) ----------
            foreach (var p in infos.Take(ErpStatusPlanFlowSection.MaxRows))
            {
                var consLines = Sum(p.ConsOk.Select(Lines));
                var prodLines = Sum(p.ProdOk.Select(Lines));
                var recLines = Sum(p.RecOk.Select(Lines));
                var prodDoc = p.ProdOk.FirstOrDefault() ?? p.ProdOther.FirstOrDefault();
                var recDoc = p.RecOk.FirstOrDefault() ?? p.RecOther.FirstOrDefault();
                var row = new ErpStatusPlanRow
                {
                    Id = p.Plan.Id,
                    Day = p.Day is { } d ? d.DayNumber - _o.From.DayNumber : null,
                    Meal = Clean(p.Plan.MealTitle) is { } m ? mealIndex[m] : -1,
                    Line = lineIndex[p.LineKey],
                    Products = Lines(p.Plan).Count,
                    Status = p.Plan.Status ?? 0,
                    Cons = p.ConsOk.Count,
                    ConsOther = p.ConsOther.Count,
                    ConsFacility = p.ConsOk.FirstOrDefault()?.FacilityId ?? 0,
                    ConsItems = consLines.Count,
                    ConsRows = p.ConsOk.Sum(c => c.Items?.Count ?? 0),
                    Prod = p.ProdOk.Count > 0 ? 2 : p.ProdOther.Count > 0 ? 1 : 0,
                    ProdItems = prodLines.Count,
                    ProdRef = prodDoc == null ? null : DocNo(prodDoc),
                    Rec = p.RecOk.Count > 0 ? 2 : p.RecOther.Count > 0 ? 1 : 0,
                    RecFacility = recDoc?.FacilityId ?? 0,
                    RecItems = p.RecOk.Count > 0 ? recLines.Count : 0,
                    RecRef = recDoc == null ? null : DocNo(recDoc),
                    RecWrong = p.Flow != null && !p.Test && p.RecOk.Any(r => (r.FacilityId ?? 0) != p.Flow.FacilityId)
                };
                var mv = moved[p.Plan.Id];
                if (mv.Count > 0)
                {
                    var t = s.Destinations.Select(x => mv.TryGetValue(x.Id, out var set) ? set.Count : 0).ToList();
                    while (t.Count > 0 && t[^1] == 0) t.RemoveAt(t.Count - 1);
                    row.Dest = t;
                }
                s.Rows.Add(row);
            }

            // ---------- نمودارها و کاشی‌ها (همه‌ی برنامه‌ها) ----------
            int full = 0, prodNoCons = 0, consNoProd = 0, bare = 0;
            foreach (var p in infos)
            {
                if (p.ConsOk.Count > 0 && p.ProdOk.Count > 0) full++;
                else if (p.ProdOk.Count > 0) prodNoCons++;
                else if (p.ConsOk.Count > 0) consNoProd++;
                else bare++;
            }
            s.Chain = new()
            {
                new() { Label = "زنجیره‌ی کامل (مصرف + تولید تأییدشده)", Count = full },
                new() { Label = "تولید بدون مصرف تأییدشده", Count = prodNoCons },
                new() { Label = "مصرف بدون تولید تأییدشده", Count = consNoProd },
                new() { Label = "هیچ حواله‌ی مصرف یا سند تولید تأییدشده‌ای ندارند", Count = bare }
            };
            s.ReceiptWarehouses = RecParts(infos);

            int exact = 0, lower = 0, higher = 0, missing = 0, extra = 0, exactPlans = 0;
            var withProd = infos.Where(p => p.ProdOk.Count > 0).ToList();
            foreach (var p in withProd)
            {
                var want = Lines(p.Plan);
                var made = Sum(p.ProdOk.Select(Lines));
                var allExact = true;
                foreach (var (pf, q) in want)
                {
                    var m = made.TryGetValue(pf, out var mq) ? mq : 0m;
                    if (m <= 0) { missing++; allExact = false; }
                    else if (Same(m, q)) exact++;
                    else if (m < q) { lower++; allExact = false; }
                    else { higher++; allExact = false; }
                }
                var ex = made.Keys.Count(pf => !want.ContainsKey(pf));
                extra += ex;
                if (allExact && ex == 0) exactPlans++;
            }
            s.Quantity = new()
            {
                new() { Label = "دقیقاً به مقدار برنامه", Count = exact }, new() { Label = "کمتر از برنامه", Count = lower },
                new() { Label = "بیشتر از برنامه", Count = higher }, new() { Label = "تولید نشده", Count = missing }
            };

            ErpStatusNote Tile(string key, string caption, string level, int? value, int? of = null, params string[] details)
            {
                var x = new ErpStatusNote { Key = key, Caption = caption, Value = value, Of = of, Details = details.Where(d => d.Length > 0).ToList() };
                x.Level = value is 0 && level != "info" ? "ok" : level;
                s.Tiles.Add(x);
                return x;
            }
            Tile("exactPlans", "برنامه‌ی تولیدشده‌ای که همه‌ی ردیف‌هایش دقیقاً به مقدار برنامه تولید شده است", "info", exactPlans, withProd.Count);
            Tile("extraItems", "کالای اضافه‌ای که در سند تولید هست ولی در برنامه نبود", "warn", extra);
            var pnc = infos.Where(p => p.ProdOk.Count > 0 && p.ConsOk.Count == 0).ToList();
            var linkedBad = pnc.Count(p => p.ConsOther.Count > 0);
            Tile("prodNoCons", "برنامه‌ی تولیدشده بدون حواله‌ی مصرف تأییدشده", "warn", pnc.Count, null,
                pnc.Count > 0 ? K(pnc.Count - linkedBad) + " بدون حواله‌ی وصل‌شده" : "", linkedBad > 0 ? K(linkedBad) + " با حواله‌ی ردشده، باطل یا موقت" : "");
            var toProd = infos.SelectMany(p => p.RecOk).GroupBy(r => r.Id).Select(x => x.First())
                .Where(r => r.FacilityId is > 0 && FacKind(r.FacilityId.Value) == ErpFacilityKinds.Production).ToList();
            Tile("prodWarehouse", "رسید تولید که به انبار تولید رفته (نه انبار مرکزی یا انبار فلو)", "info", toProd.Count, null,
                toProd.GroupBy(r => r.FacilityId!.Value).Select(x => FacTitle(x.Key) + ": " + K(x.Count())).ToArray());
            var check = FlowReceiptCheck();
            var wrongTotal = check.Sum(c => c.Wrong.Sum(w => w.Count));
            Tile("flowWrong", "رسید محصول فلو که در انباری غیر از انبار فلو ثبت شده", "bad", wrongTotal, check.Sum(c => c.Total),
                check.SelectMany(c => c.Wrong.Select(w => K(w.Count) + " از " + K(c.Total) + " رسید " + c.Flow.Title + " در " + FacOrUnknown(w.Facility))).ToArray());

            // نمونه فقط از ردیف‌هایی که در ماتریس آمده‌اند (حداکثر ۴۰۰ ردیف اول)
            var shown = infos.Take(ErpStatusPlanFlowSection.MaxRows).ToList();
            s.SamplePlanId = (shown.LastOrDefault(p => p.ConsOk.Count > 0 && p.ProdOk.Count > 0 && p.RecOk.Count > 0)
                              ?? shown.LastOrDefault(p => p.ProdOk.Count > 0) ?? shown.LastOrDefault())?.Plan.Id;
            return s;
        }

        // ======================================================================= بخش ۵

        public ErpStatusTargetFlowsSection ComputeTargetFlows()
        {
            _in.Hook?.Invoke("flows");
            var s = new ErpStatusTargetFlowsSection();
            // بدون برنامه، رسید یا حواله: مراحل فلو ۱ و ۲ «از ERP خوانده نشد»؛ کارت MRP جدا محاسبه می‌شود
            var read = _in.Plans != null && _in.Issuances != null && _in.Receipts != null;
            var infos = read ? PlanInfos() : new List<PlanInfo>();
            var st = Map(_in.Statuses, x => x.Code, x => x.Title);
            string StatusTitle(int code) => st.TryGetValue(code, out var t) ? t : "وضعیت " + K(code);
            static string State(int value, int of, bool started) => of > 0 && value >= of ? ErpFlowStepStates.Done : started || value > 0 ? ErpFlowStepStates.Partial : ErpFlowStepStates.None;
            ErpStatusFlowStep Step(int no, string title, string state, int? value, int? of, string caption, IEnumerable<string> metrics)
                => new() { No = no, Title = title, State = state, Value = value, Of = of, Caption = caption, Metrics = metrics.Where(m => m.Length > 0).ToList() };

            var no = 0;
            foreach (var key in new[] { ErpStatusFlowConfig.Shemroon, ErpStatusFlowConfig.Org })
            {
                no++;
                var flow = _in.Flows.Flow(key);
                if (flow == null) continue;
                var wh = FacTitle(flow.FacilityId);
                var fp = infos.Where(p => p.InFlow(flow)).ToList();
                var n = fp.Count;
                var f = new ErpStatusTargetFlow
                {
                    Key = key, No = no, Title = "فلو " + K(no) + ": تولید و فروش " + flow.Title,
                    Path = "برنامه تولید ← حواله مصرف از " + wh + " ← سند تولید و رسید محصول به " + wh + " ← حواله فروش از " + wh
                };
                if (!read)
                {
                    foreach (var (sn, st2) in new[] { (1, "برنامه تولید " + flow.Title), (2, "حواله مصرف از " + wh), (3, "سند تولید و رسید در " + wh), (4, "حواله فروش از " + wh) })
                        f.Steps.Add(Step(sn, st2, ErpFlowStepStates.Unknown, null, null, "برنامه‌ها، رسیدها یا حواله‌ها از ERP خوانده نشد", Array.Empty<string>()));
                    s.Flows.Add(f);
                    continue;
                }

                // ۱) برنامه‌ها
                var withDoc = fp.Count(p => p.AnyOk);
                var bare = fp.Where(p => !p.AnyOk).ToList();
                var days = fp.Where(p => p.Day != null).Select(p => p.Day!.Value).ToList();
                f.Steps.Add(Step(1, "برنامه تولید " + flow.Title, n == 0 ? ErpFlowStepStates.None : State(withDoc, n, true), withDoc, n, "برنامه با حداقل یک سند تأییدشده", new[]
                {
                    K(n) + " برنامه در خطوط " + string.Join("، ", flow.Lines.Select(K)),
                    string.Join("، ", fp.GroupBy(p => p.Plan.Status ?? 0).OrderByDescending(g => g.Count())
                        .Select(g => K(g.Count()) + " " + (_in.PlanStatusTitles.TryGetValue(g.Key, out var t) ? t : Clean(g.First().Plan.StatusName) ?? "وضعیت " + K(g.Key)))),
                    n > 0 ? K(fp.Sum(p => Lines(p.Plan).Count)) + " ردیف محصول در برنامه‌ها" : "",
                    days.Count > 0 ? "از " + Jal(days.Min()) + " تا " + Jal(days.Max()) : "",
                    bare.Count > 0 ? K(bare.Count) + " برنامه بدون هیچ سند تأییدشده: " + string.Join("، ", bare.Take(MaxDetails).Select(p => Id(K(p.Plan.Id)))) + (bare.Count > MaxDetails ? "، …" : "") : ""
                }));

                // ۲) حواله‌ی مصرف از انبار فلو
                var consHere = fp.Count(p => p.ConsOk.Any(c => c.FacilityId == flow.FacilityId));
                var consAll = fp.SelectMany(p => p.ConsOk.Concat(p.ConsOther)).GroupBy(c => c.Id).Select(g => g.First()).ToList();
                var consElsewhere = consAll.Count(c => Ok(c) && c.FacilityId != flow.FacilityId);
                f.Steps.Add(Step(2, "حواله مصرف از " + wh, State(consHere, n, fp.Any(p => p.ConsOk.Count > 0)), consHere, n, "برنامه با حواله‌ی مصرف تأییدشده از " + wh,
                    new[] { K(consAll.Count(Ok)) + " حواله‌ی مصرف تأییدشده" }
                        .Concat(consAll.Where(c => !Ok(c)).GroupBy(c => c.Status ?? 0).Select(g => K(g.Count()) + " حواله‌ی " + StatusTitle(g.Key)))
                        .Append(consElsewhere > 0 ? K(consElsewhere) + " حواله‌ی مصرف تأییدشده از انبار دیگر" : "")));

                // ۳) سند تولید و رسید در انبار فلو
                var prodN = fp.Count(p => p.ProdOk.Count > 0);
                var inWh = fp.Count(p => p.ProdOk.Count > 0 && p.RecOk.Any(r => r.FacilityId == flow.FacilityId));
                var elsewhere = fp.Where(p => p.ProdOk.Count > 0 && p.RecOk.Count > 0 && !p.RecOk.Any(r => r.FacilityId == flow.FacilityId))
                    .GroupBy(p => p.RecOk[0].FacilityId ?? 0).OrderByDescending(g => g.Count()).ToList();
                var noRec = fp.Count(p => p.ProdOk.Count > 0 && p.RecOk.Count == 0);
                f.Steps.Add(Step(3, "سند تولید و رسید در " + wh, prodN == 0 ? ErpFlowStepStates.None : State(inWh, n, true), inWh, n, "برنامه با سند تولید تأییدشده و رسید در " + wh, new[]
                    {
                        K(prodN) + " از " + K(n) + " برنامه با سند تولید تأییدشده",
                        K(inWh) + " از " + K(prodN) + " رسید در " + wh
                    }
                    .Concat(elsewhere.Select(g => K(g.Count()) + " از " + K(prodN) + " برنامه با رسید در " + FacOrUnknown(g.Key) + " (مغایر با فلو)"))
                    .Append(noRec > 0 ? K(noRec) + " سند تولید بدون رسید" : "")));

                // ۴) حواله‌ی فروش از انبار فلو
                var sales = _in.Issuances!.Where(d => d.Purpose == ErpStatusCodes.IsSales && d.FacilityId == flow.FacilityId).ToList();
                var okSales = sales.Count(Ok);
                f.Steps.Add(Step(4, "حواله فروش از " + wh, sales.Count == 0 ? ErpFlowStepStates.None : State(okSales, sales.Count, true), okSales, sales.Count, "حواله‌ی فروش تأییدشده",
                    sales.Where(d => !Ok(d)).GroupBy(d => d.Status ?? 0).Select(g => K(g.Count()) + " " + StatusTitle(g.Key))
                        .Append(sales.Count > 0 ? "حواله‌ی فروش به برنامه یا رسید شناسه‌ی پیوند ندارد" : "")));
                s.Flows.Add(f);
            }

            // ---------- فلو ۳: MRP تأمین ----------
            var mrp = new ErpStatusTargetFlow
            {
                Key = "mrp", No = 3, Title = "فلو 3: درخواست خرید تا رسید خرید (MRP تأمین)",
                Path = "درخواست خرید ← سفارش خرید ← قفل کردن تأمین‌کننده ← اتصال رسید خرید به سفارش خرید"
            };
            var req = _in.Requirements;
            var orders = _in.Orders;
            var purchase = Of(_in.Receipts, ErpStatusCodes.RcPurchase);
            var receiptsRead = _in.Receipts != null;
            var linked = purchase.Count(r => r.PurchaseOrderId is > 0);
            List<string> StatusParts(string key) => (_in.OtherDocs.FirstOrDefault(o => o.Key == key)?.Statuses ?? new()).Select(x => K(x.Count ?? 0) + " " + x.Label).ToList();
            mrp.Steps.Add(req == null
                ? Step(1, "درخواست خرید (MRP)", ErpFlowStepStates.Unknown, null, null, "از ERP خوانده نشد", Array.Empty<string>())
                : Step(1, "درخواست خرید (MRP)", req.Count == 0 ? ErpFlowStepStates.None : orders is { Count: > 0 } ? ErpFlowStepStates.Done : ErpFlowStepStates.Partial,
                    req.Count, null, "نیازمندی ثبت‌شده در دوره", StatusParts("requirements")));
            mrp.Steps.Add(orders == null
                ? Step(2, "سفارش خرید", ErpFlowStepStates.Unknown, null, null, "از ERP خوانده نشد", Array.Empty<string>())
                : Step(2, "سفارش خرید", orders.Count == 0 ? ErpFlowStepStates.None : linked > 0 ? ErpFlowStepStates.Done : ErpFlowStepStates.Partial,
                    orders.Count, null, "سفارش خرید ثبت‌شده", StatusParts("purchaseOrders")));
            mrp.Steps.Add(Step(3, "قفل تأمین‌کننده", ErpFlowStepStates.Unknown, null, null, "از ERP قابل خواندن نیست", Array.Empty<string>()));
            mrp.Steps.Add(!receiptsRead
                ? Step(4, "اتصال رسید به سفارش", ErpFlowStepStates.Unknown, null, null, "رسیدها از ERP خوانده نشد", Array.Empty<string>())
                : Step(4, "اتصال رسید به سفارش", linked == 0 ? ErpFlowStepStates.None : State(linked, purchase.Count, true), linked, purchase.Count, "رسید خرید تأییدشده‌ی وصل به سفارش خرید",
                new[] { purchase.Count - linked > 0 ? K(purchase.Count - linked) + " رسید خرید تأییدشده بدون سفارش خرید" : "" }));
            s.Flows.Add(mrp);
            return s;
        }

        // ======================================================================= بخش ۶

        public ErpStatusSalesSection ComputeSales()
        {
            _in.Hook?.Invoke("sales");
            if (_in.Issuances == null) throw new InvalidOperationException("حواله‌ها از ERP خوانده نشد.");
            var s = new ErpStatusSalesSection();
            var st = Map(_in.Statuses, x => x.Code, x => x.Title);
            var salesIss = _in.Issuances.Where(d => d.Purpose == ErpStatusCodes.IsSales).ToList();
            var okIss = salesIss.Where(Ok).ToList();
            var branches = BranchFacilities();
            s.Branches = branches.Count;

            // ---------- KPIها ----------
            s.Kpis.Add(new ErpStatusSalesKpi { Key = "salesItems", Label = "اقلام فروش ثبت‌شده", Value = _in.Sales?.Count, Note = "ثبت فروش گروهی شعب" });
            s.Kpis.Add(new ErpStatusSalesKpi { Key = "salesIssuances", Label = "حواله فروش", Value = salesIss.Count, Parts = ByStatus(salesIss) });
            bool IsSalesBom(ErpBomInfo b) => b.Type is { } t && _in.BomTypeTitles.TryGetValue(t, out var ti) && ti.Contains("فروش", StringComparison.Ordinal);
            bool OnDemand(ErpBomInfo b) => b.Type is { } t && _in.BomTypeTitles.TryGetValue(t, out var ti) && ti.Contains("تقاضا", StringComparison.Ordinal);
            // بدون enum نوع BOM، BOM فروش قابل تشخیص نیست: KPI و نمودارها «نامعلوم»، نه صفر
            const string bomUnknown = "نوع BOM از ERP خوانده نشد";
            var salesBoms = _in.BomTypesKnown ? _in.Boms?.Where(IsSalesBom).ToList() : null;
            s.Kpis.Add(new ErpStatusSalesKpi
            {
                Key = "salesBoms", Label = "BOM پکیج فروش", Value = salesBoms?.Count, Note = _in.Boms != null && !_in.BomTypesKnown ? bomUnknown : null,
                Parts = salesBoms == null ? new() : new() { new() { Label = "با برنامه", Count = salesBoms.Count(b => !OnDemand(b)) }, new() { Label = "هنگام تقاضا", Count = salesBoms.Count(OnDemand) } }
            });
            HashSet<int>? salesPfa = salesBoms?.Select(b => b.ProductFeatureApplicabilityId).ToHashSet();
            HashSet<int>? anyBomPfa = _in.Boms?.Select(b => b.ProductFeatureApplicabilityId).ToHashSet();
            List<ErpProduct>? finals = _in.Products?.Where(p => K(p.Type) == _o.TypeFinal).ToList();
            ErpStatusSalesBar? finalBar = null;
            if (finals != null && _in.Pfas != null && salesPfa != null && anyBomPfa != null)
            {
                var pfasOf = _in.Pfas.GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
                List<int> P(ErpProduct p) => pfasOf.TryGetValue(p.Id, out var l) ? l : new();
                var withSales = finals.Count(p => P(p).Any(salesPfa.Contains));
                var lineOnly = finals.Count(p => !P(p).Any(salesPfa.Contains) && P(p).Any(anyBomPfa.Contains));
                s.Kpis.Add(new ErpStatusSalesKpi
                {
                    Key = "finalProducts", Label = "محصول نهایی", Value = finals.Count,
                    Parts = new() { new() { Label = "با BOM فروش", Count = withSales }, new() { Label = "بدون BOM فروش", Count = finals.Count - withSales } }
                });
                finalBar = new ErpStatusSalesBar
                {
                    Key = "finalByBom", Title = "محصول نهایی به تفکیک BOM", Total = finals.Count,
                    Parts = new() { new() { Label = "BOM فروش", Count = withSales }, new() { Label = "فقط BOM خط تولید", Count = lineOnly }, new() { Label = "بدون هیچ BOM", Count = finals.Count - withSales - lineOnly } }
                };
            }
            else s.Kpis.Add(new ErpStatusSalesKpi { Key = "finalProducts", Label = "محصول نهایی", Value = null, Note = _in.Boms != null && !_in.BomTypesKnown ? bomUnknown : null });
            var channels = _in.Flows.Channels ?? new();
            s.Kpis.Add(new ErpStatusSalesKpi
            {
                Key = "channels", Label = "کانال فروش", Value = channels.Count > 0 ? channels.Count : null,
                Parts = channels.Select(c => new ErpStatusPart { Label = c }).ToList(), Note = channels.Count == 0 ? "تنظیم نشده" : "از تنظیمات"
            });

            // ---------- مراحل ----------
            static string State(int value, int of) => value == 0 ? ErpFlowStepStates.None : of > 0 && value >= of ? ErpFlowStepStates.Done : ErpFlowStepStates.Partial;
            var branchTitles = Map(_in.Facilities ?? new(), f => f.Id, f => Clean(f.BranchTitle));
            if (_in.Sales == null)
                s.Steps.Add(new ErpStatusFlowStep { No = 1, Title = "ثبت فروش گروهی (اقلام فروش)", State = ErpFlowStepStates.Unknown, Caption = "از ERP خوانده نشد" });
            else
            {
                var branchNames = branches.Select(b => branchTitles.TryGetValue(b, out var t) ? t : null).Where(t => t != null).ToHashSet();
                var withItems = _in.Sales.Select(x => Clean(x.BranchTitle)).Where(t => t != null && branchNames.Contains(t)).Distinct().Count();
                s.Steps.Add(new ErpStatusFlowStep
                {
                    No = 1, Title = "ثبت فروش گروهی (اقلام فروش)", State = _in.Sales.Count == 0 ? ErpFlowStepStates.None : branches.Count > 0 && withItems >= branches.Count ? ErpFlowStepStates.Done : ErpFlowStepStates.Partial,
                    Value = withItems, Of = branches.Count, Caption = "شعبه با قلم فروش ثبت‌شده",
                    Metrics = new() { K(_in.Sales.Count) + " قلم فروش ثبت‌شده" }
                });
            }
            // فقط حواله‌های فروش از انبار شعب (dbo.Branches/نوع شعبه)؛ بقیه شمرده نمی‌شوند و تعدادشان در عنوان می‌آید
            var branchSet = branches.ToHashSet();
            var branchIss = salesIss.Where(d => d.FacilityId is { } fid && branchSet.Contains(fid)).ToList();
            var branchOk = branchIss.Where(Ok).ToList();
            var outside = salesIss.Count - branchIss.Count;
            s.Steps.Add(new ErpStatusFlowStep
            {
                No = 2, Title = "حواله فروش از انبار شعبه", State = branchIss.Count == 0 ? ErpFlowStepStates.None : State(branchOk.Count, branchIss.Count),
                Value = branchOk.Count, Of = branchIss.Count,
                Caption = "حواله‌ی فروش تأییدشده از انبار شعب" + (outside > 0 ? " (" + K(outside) + " حواله‌ی فروش از انبار غیرشعبه شمرده نشد)" : ""),
                Metrics = branchOk.GroupBy(d => d.FacilityId!.Value).OrderByDescending(g => g.Count()).Select(g => K(g.Count()) + " از " + FacTitle(g.Key))
                    .Concat(branchIss.Where(d => !Ok(d)).GroupBy(d => d.Status ?? 0).Select(g => K(g.Count()) + " " + (st.TryGetValue(g.Key, out var t) ? t : "وضعیت " + K(g.Key)))).ToList()
            });
            var selling = branches.Where(b => okIss.Any(d => d.FacilityId == b)).ToList();
            s.Steps.Add(new ErpStatusFlowStep
            {
                No = 3, Title = "شعبه‌های دارای حواله‌ی فروش", State = State(selling.Count, branches.Count),
                Value = selling.Count, Of = branches.Count, Caption = "انبار شعبه با حواله‌ی فروش تأییدشده",
                Metrics = selling.Select(FacTitle).ToList()
            });
            s.NoSalesBranches = branches.Where(b => !selling.Contains(b)).Select(FacTitle).ToList();

            // ---------- نمودارها ----------
            if (salesPfa != null && anyBomPfa != null)
            {
                var pfas = salesIss.SelectMany(d => Lines(d).Keys).Distinct().ToList();
                var ws = pfas.Count(salesPfa.Contains);
                var lo = pfas.Count(p => !salesPfa.Contains(p) && anyBomPfa.Contains(p));
                s.Bars.Add(new ErpStatusSalesBar
                {
                    Key = "salesItemsByBom", Title = "کالاهای حواله‌های فروش: کدام BOM دارند؟", Total = pfas.Count,
                    Parts = new() { new() { Label = "BOM فروش", Count = ws }, new() { Label = "فقط BOM خط تولید", Count = lo }, new() { Label = "بدون BOM", Count = pfas.Count - ws - lo } }
                });
            }
            if (finalBar != null) s.Bars.Add(finalBar);
            return s;
        }
    }
}
