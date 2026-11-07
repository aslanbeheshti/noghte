using System.Globalization;
using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Invoices
{
    /// <summary>
    /// «خروجی اکسل» تب‌های حواله (غذای پرسنلی ← «ارسال به شعب» و «مصرف پرسنلی مرکز»؛ همین برای کالا هم کار می‌کند):
    /// - «حواله‌ها»: یک ردیف به ازای هر حواله‌ی ERP (شماره، تاریخ، گیرنده، وضعیت، اقلام، جمع، مبنای قیمت، روش، سند، توضیح) + سطر جمع.
    /// - «ریز اقلام»: یک ردیف به ازای هر قلم، با شماره/تاریخ/گیرنده‌ی حواله تکرارشده + سطر جمع.
    /// - «مشخصات»: نوع، انبار، بازه، روش و فیلترهای صفحه.
    /// راست‌به‌چپ، تاریخ شمسی، مبالغ به واحد پول تنظیمات (تومان = ریال ÷ ۱۰) با واحد در سرستون.
    /// showMarkup (فقط Admin و Finance؛ نه برای برآورد مصرف مرکز): «٪ افزایش» و «بهای واحد نهایی» —
    /// برای حواله‌ی صادرنشده درصد پیش‌فرض تنظیمات (همان که «صدور همه» اعمال می‌کند)، برای صادرشده درصد خود سند.
    /// </summary>
    public static class TransferExcel
    {
        public const string RowsSheet = "حواله‌ها";
        public const string LinesSheet = "ریز اقلام";
        public const string InfoSheet = "مشخصات";

        private const string MoneyFormat = "#,##0";
        private const string QtyFormat = "#,##0.###";

        /// <summary>نام فایل خوانا: staff-meal-transfers-…، center-consumption-…، transfers-… (کالا)</summary>
        public static string FileName(string kind, DateOnly from, DateOnly to)
        {
            var prefix = kind switch
            {
                InvoiceKinds.StaffMeal => "staff-meal-transfers",
                InvoiceKinds.CenterConsumption => "center-consumption",
                _ => "transfers"
            };
            return prefix + "-" + Iso(from) + "-" + Iso(to) + ".xlsx";
        }

        public static string Title(string kind) => kind switch
        {
            InvoiceKinds.StaffMeal => "غذای پرسنلی — ارسال به شعب",
            InvoiceKinds.CenterConsumption => "مصرف پرسنلی مرکز (برآورد ریالی)",
            _ => "حواله‌های انتقال کالا به شعب"
        };

        public static byte[] Build(TransferExport x, bool showMarkup)
        {
            var list = x.List;
            var kind = list.Kind;
            var center = kind == InvoiceKinds.CenterConsumption;
            var mk = showMarkup && !center;
            var cur = x.Currency;
            var divisor = ExcelExportService.CurrencyDivisor(cur);
            decimal Money(decimal v) => Math.Round(v / divisor, 0, MidpointRounding.AwayFromZero);

            // ---- پیش‌محاسبه‌ی اقلام هر حواله (پیش‌نمایش یا سند صادرشده)
            var lines = list.Rows.Select(r => (Row: r, Lines: LinesOf(r, x, mk))).ToList();

            using var wb = new XLWorkbook();

            // ================================================================ «حواله‌ها»
            var ws = wb.Worksheets.Add(RowsSheet);
            ws.RightToLeft = true;
            var heads = new List<string>
            {
                "شماره حواله ERP", "تاریخ حواله", "گیرنده", "وضعیت", "تعداد اقلام",
                (center ? "برآورد ریالی" : "جمع برآورد") + " (" + cur + ")",
                "مبنای قیمت (روز snapshot)", "روش", "شماره سند صادرشده", "دلیل مسدودی / توضیح", "شرح حواله در ERP"
            };
            if (mk) heads.Add("جمع نهایی با ٪ افزایش (" + cur + ")");
            Header(ws, heads);

            var r = 2;
            decimal sumTotal = 0, sumFinal = 0;
            var sumLines = 0;
            foreach (var (row, ls) in lines)
            {
                ws.Cell(r, 1).Value = row.ReferenceNo;
                ws.Cell(r, 1).Style.NumberFormat.Format = "@";
                ws.Cell(r, 2).Value = Jalali(row.Date);
                ws.Cell(r, 3).Value = Recipient(row);
                ws.Cell(r, 4).Value = TransferStates.Label(row.State, kind);
                if (row.LineCount > 0) { ws.Cell(r, 5).Value = row.LineCount; sumLines += row.LineCount; }
                if (row.Total is decimal t) { ws.Cell(r, 6).Value = Money(t); sumTotal += t; }
                ws.Cell(r, 7).Value = Jalali(row.PriceDate);
                ws.Cell(r, 8).Value = row.State == TransferStates.Internal ? "" : InvoiceMethods.Label(MethodOf(row, x));
                ws.Cell(r, 9).Value = DocNumber(row);
                ws.Cell(r, 10).Value = Note(row);
                ws.Cell(r, 11).Value = row.Description;
                if (mk)
                {
                    var final = FinalTotal(row, ls, x);
                    if (final is decimal f) { ws.Cell(r, 12).Value = Money(f); sumFinal += f; }
                }
                r++;
            }
            if (r == 2) { ws.Cell(2, 1).Value = "بدون داده"; r = 3; }
            var totalRow = r;
            ws.Cell(r, 1).Value = "جمع (" + list.Rows.Count.ToString(CultureInfo.InvariantCulture) + " حواله)";
            ws.Cell(r, 5).Value = sumLines;
            ws.Cell(r, 6).Value = Money(sumTotal);
            if (mk) ws.Cell(r, 12).Value = Money(sumFinal);
            TotalStyle(ws.Range(r, 1, r, heads.Count));

            ws.Column(6).Style.NumberFormat.Format = MoneyFormat;
            if (mk) ws.Column(12).Style.NumberFormat.Format = MoneyFormat;
            ws.Columns(1, 9).AdjustToContents(1, Math.Min(totalRow, 500));
            ws.Column(10).Width = 60;
            ws.Column(10).Style.Alignment.WrapText = true;
            ws.Column(11).Width = 40;
            if (mk) ws.Column(12).AdjustToContents(1, Math.Min(totalRow, 500));
            ws.SheetView.FreezeRows(1);

            // ================================================================ «ریز اقلام»
            var wl = wb.Worksheets.Add(LinesSheet);
            wl.RightToLeft = true;
            var lh = new List<string>
            {
                "شماره حواله ERP", "تاریخ حواله", "گیرنده", "وضعیت", "ردیف", "کد کالا", "نام کالا",
                "مقدار ERP", "واحد ERP", "مقدار (واحد قیمت)", "واحد",
                (mk ? "بهای واحد (BOM)" : center ? "بهای واحد (BOM)" : "بهای واحد") + " (" + cur + ")",
                (mk ? "بهای کل (BOM)" : "بهای کل") + " (" + cur + ")",
                "ناقص / دلیل"
            };
            if (mk) lh.AddRange(new[] { "٪ افزایش", "بهای واحد نهایی (" + cur + ")", "بهای کل نهایی (" + cur + ")" });
            Header(wl, lh);

            r = 2;
            decimal lineSum = 0, lineFinalSum = 0;
            var lineCount = 0;
            foreach (var (row, ls) in lines)
            {
                foreach (var l in ls)
                {
                    wl.Cell(r, 1).Value = row.ReferenceNo;
                    wl.Cell(r, 1).Style.NumberFormat.Format = "@";
                    wl.Cell(r, 2).Value = Jalali(row.Date);
                    wl.Cell(r, 3).Value = Recipient(row);
                    wl.Cell(r, 4).Value = TransferStates.Label(row.State, kind);
                    wl.Cell(r, 5).Value = l.RowNo;
                    wl.Cell(r, 6).Value = l.Code;
                    wl.Cell(r, 6).Style.NumberFormat.Format = "@";
                    wl.Cell(r, 7).Value = l.Title;
                    if (l.ErpQty is decimal eq) wl.Cell(r, 8).Value = eq;
                    wl.Cell(r, 9).Value = l.ErpUnit;
                    if (l.Qty is decimal q) wl.Cell(r, 10).Value = q;
                    wl.Cell(r, 11).Value = l.Unit;
                    if (l.UnitPrice is decimal up) wl.Cell(r, 12).Value = Money(up);
                    if (l.LineTotal is decimal lt) { wl.Cell(r, 13).Value = Money(lt); lineSum += lt; }
                    wl.Cell(r, 14).Value = l.Note;
                    if (mk)
                    {
                        if (l.MarkupPct is decimal pct) wl.Cell(r, 15).Value = pct;
                        if (l.FinalUnitPrice is decimal fp) wl.Cell(r, 16).Value = Money(fp);
                        if (l.FinalLineTotal is decimal ft) { wl.Cell(r, 17).Value = Money(ft); lineFinalSum += ft; }
                    }
                    lineCount++;
                    r++;
                }
            }
            if (r == 2) { wl.Cell(2, 1).Value = "بدون داده"; r = 3; }
            var lineTotalRow = r;
            wl.Cell(r, 1).Value = "جمع (" + lineCount.ToString(CultureInfo.InvariantCulture) + " قلم)";
            wl.Cell(r, 13).Value = Money(lineSum);
            if (mk) wl.Cell(r, 17).Value = Money(lineFinalSum);
            TotalStyle(wl.Range(r, 1, r, lh.Count));

            wl.Column(8).Style.NumberFormat.Format = QtyFormat;
            wl.Column(10).Style.NumberFormat.Format = QtyFormat;
            wl.Columns(12, 13).Style.NumberFormat.Format = MoneyFormat;
            if (mk)
            {
                wl.Column(15).Style.NumberFormat.Format = "0.##";
                wl.Columns(16, 17).Style.NumberFormat.Format = MoneyFormat;
            }
            wl.Columns(1, 13).AdjustToContents(1, Math.Min(lineTotalRow, 500));
            wl.Column(7).Width = Math.Max(wl.Column(7).Width, 28);
            wl.Column(14).Width = 50;
            wl.Column(14).Style.Alignment.WrapText = true;
            if (mk) wl.Columns(15, 17).AdjustToContents(1, Math.Min(lineTotalRow, 500));
            wl.SheetView.FreezeRows(1);

            // ================================================================ «مشخصات»
            var wi = wb.Worksheets.Add(InfoSheet);
            wi.RightToLeft = true;
            var info = new List<(string, string)>
            {
                ("گزارش", Title(kind)),
                ("انبار مبدأ", list.FacilityTitle),
                ("هدف حواله در ERP", list.PurposeTitle),
                ("بازه‌ی تاریخ حواله", Jalali(list.From) + " تا " + Jalali(list.To)),
                ("روش قیمت", InvoiceMethods.Label(list.Method)),
                ("شعبه / مقصد", FilterDestLabel(x)),
                ("وضعیت", string.IsNullOrEmpty(x.Filter.State) ? "همه" : TransferStates.Label(x.Filter.State, kind)),
                ("جستجوی شماره حواله", string.IsNullOrEmpty(x.Filter.Q) ? "—" : x.Filter.Q!),
                ("تعداد حواله", list.Rows.Count.ToString(CultureInfo.InvariantCulture)),
                ("در انتظار / مسدود / " + TransferStates.Label(TransferStates.Issued, kind) + " / داخلی / باطل‌شده",
                    string.Join(" / ", new[] { list.Pending, list.Blocked, list.Issued, list.Internal, list.Cancelled }.Select(n => n.ToString(CultureInfo.InvariantCulture)))),
                ("واحد مبالغ", cur),
                ("یادداشت", "قیمت هر قلم: بهای BOM در قیمت ذخیره‌شده‌ی روز حواله (یا آخرین روز قبل از آن، با هشدار). " +
                    "ارقام حواله‌های " + TransferStates.Label(TransferStates.Issued, kind) + " از سند ثبت‌شده است. فقط خواندن؛ با این خروجی هیچ سندی صادر نمی‌شود.")
            };
            if (mk) info.Add(("٪ افزایش پیش‌فرض", x.DefaultMarkupPct.ToString("0.##", CultureInfo.InvariantCulture) + "٪ (برای حواله‌های صادرنشده)"));
            for (var i = 0; i < info.Count; i++)
            {
                wi.Cell(i + 1, 1).Value = info[i].Item1;
                wi.Cell(i + 1, 1).Style.Font.Bold = true;
                wi.Cell(i + 1, 2).Value = info[i].Item2;
            }
            wi.Column(1).AdjustToContents();
            wi.Column(2).Width = 90;
            wi.Column(2).Style.Alignment.WrapText = true;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>یک قلم در خروجی؛ مبالغ به ریال.</summary>
        private sealed class XLine
        {
            public int RowNo;
            public string Code = string.Empty, Title = string.Empty, ErpUnit = string.Empty, Unit = string.Empty, Note = string.Empty;
            public decimal? ErpQty, Qty, UnitPrice, LineTotal, MarkupPct, FinalUnitPrice, FinalLineTotal;
        }

        private static List<XLine> LinesOf(TransferRow row, TransferExport x, bool mk)
        {
            // صادرشده: اقلام خود سند (تغییرناپذیر)
            if (row.InvoiceId is int id && x.Invoices.TryGetValue(id, out var inv))
            {
                return inv.Lines.OrderBy(l => l.RowNo).Select(l => new XLine
                {
                    RowNo = l.RowNo, Code = l.Code, Title = l.Title, Unit = l.Unit, Qty = l.Qty,
                    // بهای پایه داخلی است: فقط با ستون‌های ٪ افزایش؛ برای بقیه بهای سند (همان مبلغ فاکتور)
                    UnitPrice = mk ? l.BaseUnitPrice : l.UnitPrice,
                    LineTotal = mk ? InvoiceService.LineTotalOf(l.BaseUnitPrice, l.Qty) : l.LineTotal,
                    MarkupPct = mk ? l.MarkupPct : null,
                    FinalUnitPrice = mk ? l.UnitPrice : null,
                    FinalLineTotal = mk ? l.LineTotal : null,
                    Note = (l.Incomplete ? "ناقص — " : "") + (InvoicePriceSources.IsManual(l.PriceSource) ? InvoicePriceSources.Label(l.PriceSource) + " — " : "") + "از سند " + inv.Number
                }).ToList();
            }

            // پیش‌نمایش (در انتظار / مسدود / باطل‌شده): درصد پیش‌فرض تنظیمات، مثل «صدور همه»
            return row.Lines.Select(l =>
            {
                var xl = new XLine
                {
                    RowNo = l.RowNo, Code = l.Code, Title = l.Title, ErpQty = l.ErpQty, ErpUnit = l.ErpUnit, Qty = l.Qty, Unit = l.Unit,
                    UnitPrice = l.UnitPrice, LineTotal = l.LineTotal,
                    Note = string.Join(" — ", new[] { l.Incomplete ? "ناقص" : null, InvoicePriceSources.IsManual(l.PriceSource) ? InvoicePriceSources.Label(l.PriceSource) : null, l.Reason }.Where(s => !string.IsNullOrWhiteSpace(s)))
                };
                if (mk)
                {
                    xl.MarkupPct = x.DefaultMarkupPct;
                    if (l.UnitPrice is decimal p)
                    {
                        xl.FinalUnitPrice = InvoiceService.MarkupPriceOf(p, x.DefaultMarkupPct);
                        if (l.Qty is decimal q) xl.FinalLineTotal = InvoiceService.LineTotalOf(xl.FinalUnitPrice.Value, q);
                    }
                }
                return xl;
            }).ToList();
        }

        /// <summary>جمع نهایی با ٪ افزایش: صادرشده = جمع سند؛ پیش‌نمایش = جمع اقلام با درصد پیش‌فرض (فقط اگر همه‌ی اقلام قیمت دارند).</summary>
        private static decimal? FinalTotal(TransferRow row, List<XLine> ls, TransferExport x)
        {
            if (row.InvoiceId is int id && x.Invoices.TryGetValue(id, out var inv)) return inv.Total;
            if (row.State == TransferStates.Internal || ls.Count == 0 || ls.Any(l => l.FinalLineTotal == null)) return null;
            return ls.Sum(l => l.FinalLineTotal!.Value);
        }

        private static string MethodOf(TransferRow row, TransferExport x)
            => row.InvoiceId is int id && x.Invoices.TryGetValue(id, out var inv) ? inv.Method : x.List.Method;

        private static string Recipient(TransferRow row)
            => !string.IsNullOrWhiteSpace(row.BranchTitle) ? row.BranchTitle! : row.DestinationTitle;

        private static string DocNumber(TransferRow row)
        {
            if (!string.IsNullOrEmpty(row.InvoiceNumber)) return row.InvoiceNumber!;
            return string.IsNullOrEmpty(row.CancelledInvoiceNumber) ? "" : row.CancelledInvoiceNumber + " (باطل‌شده)";
        }

        private static string Note(TransferRow row)
        {
            var parts = new List<string>();
            parts.AddRange(row.Reasons);
            if (row.State == TransferStates.Internal) parts.Add("انتقال داخلی؛ فاکتور صادر نمی‌شود.");
            if (row.ErpStatusDrift != null) parts.Add("حواله در ERP تغییر کرده (" + row.ErpStatusDrift + ")");
            if (!string.IsNullOrWhiteSpace(row.PriceWarning) && row.State != TransferStates.Internal) parts.Add(row.PriceWarning!);
            parts.AddRange(row.Warnings);
            if (row.Incomplete) parts.Add("ناقص");
            return string.Join(" | ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct());
        }

        private static string FilterDestLabel(TransferExport x)
        {
            var f = x.Filter;
            if (f.BranchId is int b)
                return x.List.Rows.FirstOrDefault(r => r.BranchId == b)?.BranchTitle ?? ("شعبه #" + b.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(f.Dest))
                return (x.List.Rows.FirstOrDefault()?.DestinationTitle ?? f.Dest!) + " (داخلی)";
            return x.List.Kind == InvoiceKinds.CenterConsumption ? InvoiceKinds.CenterTitle : "همه شعب";
        }

        private static string Jalali(string? iso)
            => iso != null && DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? TehranTime.ToJalali(d) : "—";

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static void Header(IXLWorksheet ws, IReadOnlyList<string> headers)
        {
            for (var c = 0; c < headers.Count; c++) ws.Cell(1, c + 1).Value = headers[c];
            var h = ws.Range(1, 1, 1, headers.Count);
            h.Style.Font.Bold = true;
            h.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
        }

        private static void TotalStyle(IXLRange range)
        {
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEEBFF");
            range.Style.Border.TopBorder = XLBorderStyleValues.Thin;
        }
    }
}
