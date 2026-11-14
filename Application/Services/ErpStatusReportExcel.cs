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

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
