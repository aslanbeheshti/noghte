using System.Globalization;
using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Services
{
    /// <summary>
    /// اکسل «گزارش وضعیت ERP» از همان Payload نمایش‌داده‌شده (مبالغ برای Viewer پیش‌تر حذف شده‌اند).
    /// هر بخش یک شیت: خلاصه، انبارها و شعب، داده‌های پایه، BOM، رسیدها، حواله‌ها، سایر اسناد، موجودی انبارها.
    /// </summary>
    public static class ErpStatusReportExcel
    {
        private const string Font = "Tahoma";
        private const string Num = "#,##0;(#,##0);\"-\"";
        private static readonly XLColor Head = XLColor.FromHtml("#1E3A8A");
        private static readonly XLColor Line = XLColor.FromHtml("#C7D2FE");

        public static string FileName(ErpStatusPayload p) => "erp-status-" + p.PeriodType + "-" + p.From + "-" + p.To + ".xlsx";

        private static string Jal(string iso)
            => DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? TehranTime.ToJalali(d) : iso;

        public static string PeriodLabel(ErpStatusPayload p)
        {
            if (p.PeriodType == Domain.Entities.ErpStatusPeriodTypes.Month &&
                DateOnly.TryParseExact(p.From, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                return TehranTime.JalaliMonthLabel(f);
            return Jal(p.From) + " تا " + Jal(p.To);
        }

        private static IXLWorksheet Sheet(XLWorkbook wb, string name)
        {
            var ws = wb.Worksheets.Add(name);
            ws.RightToLeft = true;
            ws.Style.Font.FontName = Font;
            ws.Style.Font.FontSize = 10;
            return ws;
        }

        private static void Title(IXLWorksheet ws, ref int row, string text)
        {
            ws.Cell(row, 1).Value = text;
            ws.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(12);
            row++;
        }

        /// <summary>یک جدول ساده: سرستون‌ها و ردیف‌ها (عدد int?/decimal? با قالب عددی؛ null = «—»)</summary>
        private static void Table(IXLWorksheet ws, ref int row, string[] heads, IEnumerable<object?[]> rows)
        {
            var top = row;
            for (var c = 0; c < heads.Length; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = heads[c];
                cell.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Head)
                    .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText(true);
            }
            row++;
            foreach (var r in rows)
            {
                for (var c = 0; c < r.Length; c++)
                {
                    var cell = ws.Cell(row, c + 1);
                    switch (r[c])
                    {
                        case null: cell.Value = "—"; break;
                        case int i: cell.Value = i; cell.Style.NumberFormat.Format = Num; break;
                        case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = Num; break;
                        default: cell.Value = r[c]!.ToString(); break;
                    }
                }
                row++;
            }
            var range = ws.Range(top, 1, Math.Max(top, row - 1), heads.Length);
            range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            range.Style.Border.OutsideBorderColor = Line;
            range.Style.Border.InsideBorderColor = Line;
            row++;
        }

        private static string Parts(IEnumerable<ErpStatusPart> parts)
            => string.Join(" · ", parts.Select(x => x.Count == null ? x.Label : x.Count.Value.ToString("#,##0", CultureInfo.InvariantCulture) + " " + x.Label));

        public static byte[] Build(ErpStatusPayload p, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var facTitle = (p.Facilities ?? new()).ToDictionary(f => f.Id, f => f.Title);
            string Fac(int id) => id == 0 ? "نامشخص" : facTitle.TryGetValue(id, out var t) ? t : "#" + id.ToString(CultureInfo.InvariantCulture);

            // ---------- خلاصه ----------
            var ws = Sheet(wb, "خلاصه");
            var row = 1;
            Title(ws, ref row, "گزارش وضعیت ERP — " + PeriodLabel(p) + (p.IsCurrent ? " (ناقص — دوره‌ی جاری تا " + Jal(p.DataThrough) + ")" : ""));
            ws.Cell(row++, 1).Value = "بازه: " + Jal(p.From) + " تا " + Jal(p.To) + " · داده‌های پایه و موجودی: لحظه‌ی محاسبه (" + Jal(p.AsOf) + ") · محاسبه: " + p.ComputedBy;
            row++;
            var t = p.Tiles;
            // جزئیات فقط وقتی عدد هست (null = از ERP خوانده نشد → خالی، نه « ردیف»)
            static string N(int? v, string unit) => v == null ? "" : v.Value.ToString("#,##0", CultureInfo.InvariantCulture) + " " + unit;
            var types = t.ProductsRaw == null ? "" : string.Join(" · ", new[] { N(t.ProductsRaw, "خام"), N(t.ProductsSemi, "واسط"), N(t.ProductsFinal, "نهایی") }.Where(x => x.Length > 0));
            Table(ws, ref row, new[] { "شاخص", "تعداد", "جزئیات" }, new List<object?[]>
            {
                new object?[] { "محصول/کالا", t.Products, types },
                new object?[] { "BOM (فعال)", t.Boms, "" },
                new object?[] { "رسید", t.Receipts, N(t.ReceiptLines, "ردیف") },
                new object?[] { "حواله", t.Issuances, N(t.IssuanceLines, "ردیف") },
                new object?[] { "حواله انتقال", t.Transfers, N(t.TransfersConfirmed, "تأییدشده") },
                new object?[] { "صورتحساب خرید", t.PurchaseInvoices, N(t.PurchaseInvoiceLines, "ردیف") },
                new object?[] { "برنامه تولید", t.Plans, N(t.PlanLines, "ردیف") },
                new object?[] { "سند تولید", t.Productions, N(t.ProductionLines, "ردیف") }
            });
            if (p.Warnings.Count > 0) Table(ws, ref row, new[] { "هشدار" }, p.Warnings.Select(w => new object?[] { w }));
            ws.Columns().AdjustToContents(8, 80);

            // ---------- انبارها و شعب ----------
            ws = Sheet(wb, "انبارها و شعب");
            row = 1;
            Title(ws, ref row, "شعب و انبارها");
            Table(ws, ref row, new[] { "شعبه", "تعداد مکان/انبار", "مکان‌ها" },
                (p.Branches ?? new()).Select(b => new object?[] { b.Title, b.Facilities.Count, string.Join(" · ", b.Facilities) }));
            Title(ws, ref row, "حواله‌های انتقال (تأییدشده از کل)");
            Table(ws, ref row, new[] { "مبدأ", "مقصد", "کل", "تأییدشده" },
                (p.TransferMatrix ?? new()).Select(c => new object?[] { Fac(c.From), Fac(c.To), c.Total, c.Confirmed }));
            Title(ws, ref row, "ورودی‌ها (رسید تأییدشده) و خروجی‌ها (حواله تأییدشده) هر انبار");
            var rp = p.ReceiptPurposes; var ip = p.IssuancePurposes;
            Table(ws, ref row,
                new[] { "انبار" }.Concat(rp.Select(x => "رسید " + x.Title)).Append("جمع رسید").Concat(ip.Select(x => "حواله " + x.Title)).Append("جمع حواله").ToArray(),
                (p.WarehouseFlows ?? new()).Select(w => new object?[] { w.Title }
                    .Concat(rp.Select(x => (object?)(w.Receipts.TryGetValue(x.Code.ToString(CultureInfo.InvariantCulture), out var n) ? n : 0))).Append(w.ReceiptsTotal)
                    .Concat(ip.Select(x => (object?)(w.Issuances.TryGetValue(x.Code.ToString(CultureInfo.InvariantCulture), out var n) ? n : 0))).Append(w.IssuancesTotal)
                    .ToArray()));
            ws.Columns().AdjustToContents(8, 60);

            // ---------- داده‌های پایه ----------
            ws = Sheet(wb, "داده‌های پایه");
            row = 1;
            Title(ws, ref row, "داده‌های پایه (لحظه‌ی محاسبه، " + Jal(p.AsOf) + ")");
            Table(ws, ref row, new[] { "مورد", "تعداد", "تفکیک" }, p.MasterData.Select(m => new object?[] { m.Title, m.Count, Parts(m.Parts) }));
            ws.Columns().AdjustToContents(8, 80);

            // ---------- BOM ----------
            ws = Sheet(wb, "BOM");
            row = 1;
            Title(ws, ref row, "BOM فعال (" + (p.Bom?.Total ?? 0).ToString("#,##0", CultureInfo.InvariantCulture) + ")");
            Table(ws, ref row, new[] { "نوع BOM", "تعداد" }, (p.Bom?.ByType ?? new()).Select(x => new object?[] { x.Label, x.Count }));
            Table(ws, ref row, new[] { "نوع کالا", "دارای BOM", "کل کالا", "پوشش ٪" },
                (p.Bom?.Coverage ?? new()).Select(c => new object?[] { c.Label, c.WithBom, c.Total, c.Total > 0 ? Math.Round(c.WithBom * 100m / c.Total, 1) + "٪" : "—" }));
            ws.Columns().AdjustToContents(8, 60);

            // ---------- رسیدها و حواله‌ها ----------
            void DocSheet(string name, string title, ErpStatusDocTable? d)
            {
                var s = Sheet(wb, name);
                var r = 1;
                Title(s, ref r, title + " (" + (d?.Total ?? 0).ToString("#,##0", CultureInfo.InvariantCulture) + " سند)");
                Table(s, ref r, new[] { "هدف", "کل" }.Concat(p.Statuses.Select(x => x.Title)).ToArray(),
                    (d?.Rows ?? new()).Select(x => new object?[] { x.Title, x.Total }
                        .Concat(p.Statuses.Select(st => (object?)(x.ByStatus.TryGetValue(st.Code.ToString(CultureInfo.InvariantCulture), out var n) ? n : 0))).ToArray()));
                if (name == "حواله‌ها" && p.TransferDestinations is { } td)
                    Table(s, ref r, new[] { "مقصد حواله‌ی انتقال تأییدشده", "تعداد" }, new List<object?[]>
                    {
                        new object?[] { "انبار شعب", td.Branches }, new object?[] { "انبارهای تولید", td.Production },
                        new object?[] { "انبار مرکزی", td.Central }, new object?[] { "سایر/نامشخص", td.Other }
                    });
                s.Columns().AdjustToContents(8, 60);
            }
            DocSheet("رسیدها", "رسیدها", p.Receipts);
            DocSheet("حواله‌ها", "حواله‌ها", p.Issuances);

            // ---------- سایر اسناد ----------
            ws = Sheet(wb, "سایر اسناد");
            row = 1;
            Title(ws, ref row, "صورتحساب، تولید، برنامه و سایر اسناد");
            var heads = p.HasAmounts
                ? new[] { "نوع سند", "تعداد", "ردیف‌ها", "وضعیت‌ها", "تفکیک", "تأمین‌کننده", "جمع مبلغ تأییدشده‌ها (" + currency + ")" }
                : new[] { "نوع سند", "تعداد", "ردیف‌ها", "وضعیت‌ها", "تفکیک", "تأمین‌کننده" };
            Table(ws, ref row, heads, p.OtherDocs.Select(d =>
            {
                var cells = new List<object?> { d.Title, d.Count, d.Lines, Parts(d.Statuses), Parts(d.Extra), d.Suppliers };
                if (p.HasAmounts) cells.Add(d.ConfirmedAmount is { } a ? Math.Round(a / div, 0) : null);
                return cells.ToArray();
            }));
            ws.Columns().AdjustToContents(8, 60);

            // ---------- موجودی ----------
            ws = Sheet(wb, "موجودی انبارها");
            row = 1;
            Title(ws, ref row, "موجودی انبارها (لحظه‌ی محاسبه، " + Jal(p.AsOf) + ")");
            Table(ws, ref row, new[] { "انبار", "کالا (PFA) دارای موجودی", "ردیف موجودی", "ردیف با موجودی منفی" },
                (p.Stock ?? new()).Select(s => new object?[] { s.Title, s.PositiveItems, s.Rows, s.NegativeRows }));
            ws.Columns().AdjustToContents(8, 60);

            // ---------- فاز ۲: بخش‌های ۱، ۷ و ۱۴ (هر کدام یک شیت) ----------
            var old = p.Version < ErpStatusPayloadVersions.Phase2;
            const string Recompute = "این گزارش پیش از فاز ۲ محاسبه شده است؛ برای این بخش‌ها دوباره محاسبه کنید.";
            const string NotRead = "این بخش محاسبه نشد (داده از ERP خوانده نشد؛ هشدارهای «خلاصه» را ببینید).";
            // همان گرد کردن UI (Math.round: نیمه به بالا)؛ ۰ < x < ۱ مثل UI «کمتر از ۱٪»
            static string Pct(int? part, int? total)
            {
                if (part == null || total == null || total == 0) return "—";
                var x = part.Value * 100m / total.Value;
                return x > 0 && x < 1 ? "کمتر از ۱٪" : Math.Round(x, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) + "٪";
            }

            ws = Sheet(wb, "پیوند اسناد");
            row = 1;
            Title(ws, ref row, "۱. پیوند اسناد و درصد گپ (فقط اسناد تأییدشده)");
            if (p.Links is not { } links) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
            {
                Table(ws, ref row, new[] { "کاشی گپ", "گپ", "از", "گپ ٪", "تخمینی" },
                    links.Tiles.Select(x => new object?[] { x.Label, x.Gap, x.Total, Pct(x.Gap, x.Total), x.Estimated ? "تخمینی" : "" }));
                object?[] LinkRow(ErpStatusLinkRow r) => new object?[]
                {
                    r.Title, r.Caption, r.Linked, r.Total, Pct(r.Linked, r.Total), r.Linked == null ? null : r.Total - r.Linked,
                    r.Estimated ? "تخمینی" : "", r.Linked == null ? "محاسبه نشد" + (r.Note != null ? ": " + r.Note : "") : r.Note ?? ""
                };
                var lh = new[] { "پیوند", "پرسش", "وصل", "از", "پیوند ٪", "گپ", "تخمینی", "توضیح" };
                Title(ws, ref row, "الف) پیوند تعداد اسناد");
                Table(ws, ref row, lh, links.Docs.Select(LinkRow));
                Title(ws, ref row, "ب) تطبیق مقدار و ردیف کالا بین اسناد وصل‌شده");
                Table(ws, ref row, lh, links.Lines.Select(LinkRow));
                ws.Cell(row, 1).Value = "«تخمینی» = پیوند بدون شناسه‌ی ERP، با قاعده‌ی هم‌روز/هم‌انبار/هم‌کالا. آستانه‌ی دیرکرد حواله‌ی انتقال: " +
                                        (p.LateTransferDays ?? 0).ToString(CultureInfo.InvariantCulture) + " روز.";
            }
            ws.Columns().AdjustToContents(8, 70);

            ws = Sheet(wb, "گپ فرایندها");
            row = 1;
            Title(ws, ref row, "۷. تحلیل گپ فرایندها");
            if (p.ProcessGaps is not { } gaps) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
            {
                var n = gaps.Days.Count;
                static string GroupLabel(string g) => g switch
                {
                    ErpProcessGroups.Start => "از ابتدای بازه فعال",
                    ErpProcessGroups.Late => "دیرتر شروع شد",
                    ErpProcessGroups.None => "هنوز داده‌ای ندارد",
                    _ => "رویدادی"
                };
                var order = new[] { ErpProcessGroups.Start, ErpProcessGroups.Late, ErpProcessGroups.None, ErpProcessGroups.Event };
                Table(ws, ref row, new[] { "گروه", "دسته", "فرایند", "اولین داده", "روز بدون داده قبل از شروع", "روز دارای داده", "پوشش از ابتدای بازه (از " + n.ToString(CultureInfo.InvariantCulture) + " روز)", "پوشش از اولین داده" },
                    gaps.Rows.OrderBy(r => Array.IndexOf(order, r.Group)).ThenBy(r => r.EmptyBefore ?? 0).Select(r => new object?[]
                    {
                        GroupLabel(r.Group), r.Category, r.Title, r.FirstDate == null ? "—" : Jal(r.FirstDate),
                        r.Event ? (object?)"—" : r.EmptyBefore, r.DaysWithData,
                        r.Event || r.CoverageFromStart == null ? "—" : r.CoverageFromStart.Value.ToString(CultureInfo.InvariantCulture) + "٪",
                        r.Event || r.CoverageFromFirst == null ? "—" : r.CoverageFromFirst.Value.ToString(CultureInfo.InvariantCulture) + "٪"
                    }));
                Table(ws, ref row, new[] { "شاخص", "روز", "از" }, gaps.Kpis.Select(k => new object?[] { k.Label, k.Value, k.Of }));
                Title(ws, ref row, "تعداد سند تأییدشده‌ی هر روز (برنامه تولید: همه) — ستون‌های جمعه با «*»");
                var dayHeads = gaps.Days.Select(d => DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x)
                    ? TehranTime.ToJalali(x)[5..] + (x.DayOfWeek == DayOfWeek.Friday ? "*" : "") : d);
                Table(ws, ref row, new[] { "دسته", "فرایند" }.Concat(dayHeads).ToArray(),
                    gaps.Rows.Select(r => new object?[] { r.Category, r.Title + (r.Event ? " (رویدادی)" : "") }.Concat(r.Counts.Select(c => (object?)c)).ToArray()));
                Table(ws, ref row, new[] { "روز", "حواله انتقال صادرشده", "رسید انتقال ثبت‌شده", "" },
                    gaps.Days.Select((d, i) =>
                    {
                        var a = i < gaps.TransferIssued.Count ? gaps.TransferIssued[i] : 0;
                        var b = i < gaps.TransferReceived.Count ? gaps.TransferReceived[i] : 0;
                        return new object?[] { Jal(d), a, b, a > 0 && b == 0 ? "! حواله صادر شده ولی هیچ رسیدی ثبت نشده" : "" };
                    }));
            }
            ws.Columns().AdjustToContents(4, 60);

            ws = Sheet(wb, "نکات قابل بررسی");
            row = 1;
            Title(ws, ref row, "۱۴. نکات قابل بررسی");
            if (p.ReviewNotes is not { } notes) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
                Table(ws, ref row, new[] { "#", "عدد", "از", "نکته", "جزئیات" }, notes.Notes.Select(x => new object?[]
                {
                    x.No, x.Value == null ? (object?)"محاسبه نشد" : x.Value, x.Of, x.Caption, string.Join(" · ", x.Details)
                }));
            ws.Columns().AdjustToContents(4, 90);

            BuildPhase3(wb, p, div, currency, Fac);

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>شناسه‌های بین FSI/PDI (سرور برای UI می‌گذارد) در اکسل لازم نیست</summary>
        private static string Plain(string? s) => (s ?? "").Replace(ErpStatusReportAnalysis.IdOpen.ToString(), "").Replace(ErpStatusReportAnalysis.IdClose.ToString(), "");

        private static string StateLabel(string s) => s switch
        {
            ErpFlowStepStates.Done => "کامل",
            ErpFlowStepStates.Partial => "نیمه‌کاره",
            ErpFlowStepStates.Unknown => "از ERP قابل خواندن نیست",
            _ => "شروع نشده"
        };

        /// <summary>فاز ۳: بخش‌های ۲، ۴، ۵ و ۶ — هر کدام یک شیت. گزارش‌های قبلی (Version &lt; 3) پیام «دوباره محاسبه کنید» می‌گیرند.</summary>
        private static void BuildPhase3(XLWorkbook wb, ErpStatusPayload p, decimal div, string currency, Func<int, string> fac)
        {
            var old = p.Version < ErpStatusPayloadVersions.Phase3;
            const string Recompute = "این گزارش پیش از فاز ۳ محاسبه شده است؛ برای این بخش‌ها دوباره محاسبه کنید.";
            const string NotRead = "این بخش محاسبه نشد (داده از ERP خوانده نشد؛ هشدارهای «خلاصه» را ببینید).";
            var flowNote = p.FlowsDefault ? "تعریف فلوها پیش‌فرض است (در «تنظیمات و اتصال» تنظیم نشده)." : "";
            string PartsText(IEnumerable<ErpStatusPart> parts) => Plain(Parts(parts));

            // ---------- ۲ ----------
            var ws = Sheet(wb, "فلو تراکنش‌ها");
            var row = 1;
            Title(ws, ref row, "۲. فلو تراکنش‌های به‌هم‌پیوسته");
            if (p.FlowDiagram is not { } dg) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
            {
                static string Band(string b) => b switch { ErpFlowBands.Buy => "۱) خرید و صورتحساب", ErpFlowBands.Plan => "۲) برنامه‌ریزی و تولید", _ => "۳) توزیع به شعب و مصارف" };
                var heads = p.HasAmounts ? new[] { "نوار", "گره", "تعداد", "توضیح", "تفکیک", "مبلغ صورتحساب‌های تأییدشده (" + currency + ")" } : new[] { "نوار", "گره", "تعداد", "توضیح", "تفکیک" };
                Table(ws, ref row, heads, dg.Nodes.Select(n =>
                {
                    var cells = new List<object?> { Band(n.Band), n.Title, n.Count, n.Sub ?? "", PartsText(n.Parts) };
                    if (p.HasAmounts) cells.Add(n.Amount is { } a ? Math.Round(a / div, 0) : null);
                    return cells.ToArray();
                }));
                var title = dg.Nodes.GroupBy(n => n.Key).ToDictionary(g => g.Key, g => g.First().Title);
                Table(ws, ref row, new[] { "از", "به", "تعداد", "توضیح", "نوع پیوند" }, dg.Edges.Select(e => new object?[]
                {
                    title.GetValueOrDefault(e.From, e.From), title.GetValueOrDefault(e.To, e.To), e.Count, e.Label ?? "", e.Logical ? "منطقی (خط‌چین)" : "شناسه‌ی ERP (خط ممتد)"
                }));
            }
            ws.Columns().AdjustToContents(8, 70);

            // ---------- ۴ ----------
            ws = Sheet(wb, "فلو برنامه تولید");
            row = 1;
            Title(ws, ref row, "۴. فلو برنامه تولید تا انتقال به شعب");
            if (p.PlanFlow is not { } pf) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
            {
                if (flowNote.Length > 0) ws.Cell(row++, 1).Value = flowNote;
                var flowTitle = (p.FlowConfig?.Flows ?? new()).GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Title);
                Table(ws, ref row, new[] { "خط تولید", "کد", "فلو", "برنامه", "محصول برنامه", "برنامه با سند تولید تأییدشده", "زنجیره کامل (مصرف + تولید)", "انبار رسید محصول" },
                    pf.Lines.Select(l => new object?[]
                    {
                        l.Title + (l.Test ? " (آزمایشی)" : ""), l.Code, l.Flow != null && flowTitle.TryGetValue(l.Flow, out var ft) ? ft : "", l.Plans, l.Products, l.WithProduction, l.FullChain, PartsText(l.ReceiptWarehouses)
                    }).Append(new object?[] { "جمع", null, "", pf.Lines.Sum(l => l.Plans), pf.Lines.Sum(l => l.Products), pf.Lines.Sum(l => l.WithProduction), pf.Lines.Sum(l => l.FullChain), "" }));
                if (pf.TotalPlans > pf.Rows.Count)
                    ws.Cell(row++, 1).Value = "ماتریس فقط " + pf.Rows.Count.ToString(CultureInfo.InvariantCulture) + " برنامه‌ی اول از " + pf.TotalPlans.ToString(CultureInfo.InvariantCulture) + " برنامه را دارد.";
                Title(ws, ref row, "ماتریس برنامه‌ها (وضعیت سند: تأییدشده / تأییدنشده / ثبت نشده؛ انتقال = تعداد کالای رسید که همان روز یا فردا منتقل شد)");
                DateOnly? from = DateOnly.TryParseExact(p.From, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f0) ? f0 : null;
                var st = pf.PlanStatuses.GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.First().Title);
                static string Doc(int state) => state == 2 ? "تأییدشده" : state == 1 ? "تأییدنشده" : "ثبت نشده";
                Table(ws, ref row,
                    new[] { "شناسه", "تاریخ", "وعده", "خط تولید", "محصول برنامه", "وضعیت", "حواله مصرف تأییدشده", "حواله مصرف تأییدنشده", "انبار مبدأ مصرف", "سند تولید", "کالای تولیدشده", "شماره سند تولید", "رسید تولید", "انبار رسید", "شماره رسید", "انبار مغایر فلو" }
                        .Concat(pf.Destinations.Select(d => "انتقال به " + Plain(d.Title))).ToArray(),
                    pf.Rows.Select(r => new object?[]
                    {
                        r.Id, from is { } f && r.Day is { } dd ? TehranTime.ToJalali(f.AddDays(dd)) : "—", r.Meal >= 0 && r.Meal < pf.Meals.Count ? pf.Meals[r.Meal] : "",
                        r.Line >= 0 && r.Line < pf.Lines.Count ? pf.Lines[r.Line].Title : "", r.Products, st.TryGetValue(r.Status, out var t) ? t : r.Status.ToString(CultureInfo.InvariantCulture),
                        r.Cons, r.ConsOther, r.ConsFacility > 0 ? fac(r.ConsFacility) : "", Doc(r.Prod), r.ProdItems, r.ProdRef ?? "", Doc(r.Rec),
                        r.RecFacility > 0 ? fac(r.RecFacility) : "", r.RecRef ?? "", r.RecWrong ? "بله" : ""
                    }.Concat(pf.Destinations.Select((d, i) => (object?)(r.Dest != null && i < r.Dest.Count ? r.Dest[i] : 0))).ToArray()));
                Title(ws, ref row, "نتیجه‌ی برنامه‌ها، انبار رسید و مقدار تولید");
                Table(ws, ref row, new[] { "نمودار", "مورد", "تعداد" },
                    pf.Chain.Select(x => new object?[] { "نتیجه‌ی زنجیره", x.Label, x.Count })
                        .Concat(pf.ReceiptWarehouses.Select(x => new object?[] { "انبار رسید محصول", Plain(x.Label), x.Count }))
                        .Concat(pf.Quantity.Select(x => new object?[] { "مقدار تولید در برابر برنامه (ردیف کالا)", x.Label, x.Count })));
                Table(ws, ref row, new[] { "شاخص", "عدد", "از", "جزئیات" },
                    pf.Tiles.Select(x => new object?[] { x.Caption, x.Value, x.Of, Plain(string.Join(" · ", x.Details)) }));
            }
            ws.Columns().AdjustToContents(4, 50);

            // ---------- ۵ ----------
            ws = Sheet(wb, "فلوهای هدف");
            row = 1;
            Title(ws, ref row, "۵. وضعیت فلوهای هدف");
            if (p.TargetFlows is not { } tf) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
            {
                if (flowNote.Length > 0) ws.Cell(row++, 1).Value = flowNote;
                foreach (var f in tf.Flows)
                {
                    Title(ws, ref row, Plain(f.Title) + " — " + Plain(f.Path));
                    Table(ws, ref row, new[] { "مرحله", "عنوان", "وضعیت", "عدد", "از", "شاخص", "جزئیات" }, f.Steps.Select(x => new object?[]
                    {
                        x.No, Plain(x.Title), StateLabel(x.State), x.Value, x.Of, Plain(x.Caption), Plain(string.Join(" · ", x.Metrics))
                    }));
                }
            }
            ws.Columns().AdjustToContents(4, 80);

            // ---------- ۶ ----------
            ws = Sheet(wb, "ماژول فروش");
            row = 1;
            Title(ws, ref row, "۶. ماژول فروش");
            if (p.Sales is not { } sl) ws.Cell(row, 1).Value = old ? Recompute : NotRead;
            else
            {
                Table(ws, ref row, new[] { "شاخص", "عدد", "تفکیک", "توضیح" }, sl.Kpis.Select(k => new object?[]
                {
                    k.Label, k.Value == null ? (object?)(k.Note ?? "—") : k.Value, PartsText(k.Parts), k.Value == null ? "" : k.Note ?? ""
                }));
                Table(ws, ref row, new[] { "مرحله", "عنوان", "وضعیت", "عدد", "از", "شاخص", "جزئیات" }, sl.Steps.Select(x => new object?[]
                {
                    x.No, x.Title, StateLabel(x.State), x.Value, x.Of, Plain(x.Caption), Plain(string.Join(" · ", x.Metrics))
                }));
                foreach (var b in sl.Bars)
                    Table(ws, ref row, new[] { b.Title + " (" + b.Total.ToString("#,##0", CultureInfo.InvariantCulture) + ")", "تعداد" }, b.Parts.Select(x => new object?[] { x.Label, x.Count }));
                Table(ws, ref row, new[] { "انبار شعبه بدون حواله‌ی فروش تأییدشده (" + sl.NoSalesBranches.Count.ToString(CultureInfo.InvariantCulture) + " از " + sl.Branches.ToString(CultureInfo.InvariantCulture) + ")" },
                    sl.NoSalesBranches.Select(x => new object?[] { Plain(x) }));
            }
            ws.Columns().AdjustToContents(4, 80);
        }
    }
}
