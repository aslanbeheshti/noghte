using System.Globalization;
using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Invoices
{
    /// <summary>
    /// «فهرست قبل و بعد از ٪ افزایش» حواله‌های انتخاب‌شده، پیش از صدور (داخلی — فقط Admin و Finance؛ هرگز در فاکتور شعبه، چاپ A5 یا اکسل شعبه نمی‌آید).
    /// همان قیمت‌ها و همان فرمول صدور: بهای پایه (قیمت دستی «فقط این فاکتور» ← قیمت دستی کالا ← snapshot)، درصد هر قلم با MarkupOf،
    /// بهای نهایی = MarkupPriceOf، بهای کل = LineTotalOf. هیچ سندی ساخته نمی‌شود و به ERP چیزی نوشته نمی‌شود.
    /// </summary>
    public class TransferMarkupSummary
    {
        public string Kind { get; set; } = InvoiceKinds.StaffMeal;
        public string Method { get; set; } = InvoiceMethods.Avg;
        public string Currency { get; set; } = "ریال";
        public decimal DefaultMarkupPct { get; set; }
        public decimal TotalBefore { get; set; }
        public decimal TotalAfter { get; set; }
        public List<TransferMarkupSummaryRow> Rows { get; set; } = new();
        /// <summary>حواله‌های انتخاب‌شده‌ای که قابل صدور نیستند (همان دلیل صدور)</summary>
        public List<SkippedTransfer> Skipped { get; set; } = new();
    }

    public class TransferMarkupSummaryRow
    {
        public int IssuanceId { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public string? Date { get; set; }
        public string BranchTitle { get; set; } = string.Empty;
        public string? PriceDate { get; set; }
        /// <summary>درصد یکسان همه‌ی اقلام؛ null = اقلام درصدهای متفاوت دارند</summary>
        public decimal? MarkupPct { get; set; }
        public decimal TotalBefore { get; set; }
        public decimal TotalAfter { get; set; }
        public List<TransferMarkupSummaryLine> Lines { get; set; } = new();
    }

    public class TransferMarkupSummaryLine
    {
        public int RowNo { get; set; }
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal Qty { get; set; }
        public decimal BaseUnitPrice { get; set; }
        public decimal MarkupPct { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal BaseLineTotal { get; set; }
        public decimal LineTotal { get; set; }
        /// <summary>snapshot / manual_item / manual_line</summary>
        public string? PriceSource { get; set; }
    }

    public static class TransferMarkupSummaryBuilder
    {
        public const string RowsSheet = "قبل و بعد از افزایش";
        public const string LinesSheet = "ریز اقلام";
        public const string InfoSheet = "مشخصات";
        private const string MoneyFormat = "#,##0";
        private const string QtyFormat = "#,##0.###";

        /// <summary>
        /// ردیف‌های قابل صدور (در انتظار، یا باطل‌شده‌ی انتخاب صریح — همان قاعده‌ی صدور انتخاب‌شده‌ها) با قیمت قبل و بعد؛ بقیه در Skipped.
        /// </summary>
        internal static TransferMarkupSummary Compute(string kind, string method, IReadOnlyList<TransferRow> rows, IReadOnlyCollection<int> ids,
            IReadOnlyDictionary<int, TransferMarkup>? markups, decimal defaultPct, string notFoundReason, Func<TransferRow, string> skipReason)
        {
            var center = kind == InvoiceKinds.CenterConsumption;
            var result = new TransferMarkupSummary { Kind = kind, Method = method, DefaultMarkupPct = defaultPct };
            foreach (var id in ids.Where(i => rows.All(r => r.IssuanceId != i)))
                result.Skipped.Add(new SkippedTransfer { IssuanceId = id, ReferenceNo = "#" + id, Reason = notFoundReason });

            foreach (var row in rows.OrderBy(r => r.Date, StringComparer.Ordinal).ThenBy(r => r.ReferenceNo, StringComparer.Ordinal))
            {
                var issuable = row.Draft != null && (row.State == TransferStates.Pending || row.State == TransferStates.Cancelled);
                if (!issuable)
                {
                    result.Skipped.Add(new SkippedTransfer { IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo, Reason = skipReason(row) });
                    continue;
                }
                var previews = row.Lines.GroupBy(l => l.PfaId).ToDictionary(g => g.Key, g => g.First());
                var s = new TransferMarkupSummaryRow
                {
                    IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo, Date = row.Date,
                    BranchTitle = row.BranchTitle ?? row.DestinationTitle, PriceDate = row.PriceDate
                };
                var ok = true;
                foreach (var d in row.Draft!.Lines)
                {
                    previews.TryGetValue(d.PfaId, out var p);
                    var basePrice = d.UnitPrice ?? p?.UnitPrice;
                    if (basePrice is not decimal b) { ok = false; break; }
                    var qty = Math.Round(d.Qty ?? 0, 3, MidpointRounding.AwayFromZero);
                    var pct = center ? 0m : TransferInvoiceService.MarkupOf(markups, row.IssuanceId, d.PfaId, defaultPct);
                    var final = InvoiceService.MarkupPriceOf(b, pct);
                    s.Lines.Add(new TransferMarkupSummaryLine
                    {
                        RowNo = s.Lines.Count + 1, PfaId = d.PfaId, Code = p?.Code ?? string.Empty, Title = p?.Title ?? ("#" + d.PfaId),
                        Unit = p?.Unit ?? string.Empty, Qty = qty, BaseUnitPrice = b, MarkupPct = pct, UnitPrice = final,
                        BaseLineTotal = InvoiceService.LineTotalOf(b, qty), LineTotal = InvoiceService.LineTotalOf(final, qty),
                        PriceSource = d.UnitPrice != null ? InvoicePriceSources.ManualLine : p?.PriceSource
                    });
                }
                if (!ok || s.Lines.Count == 0)
                {
                    result.Skipped.Add(new SkippedTransfer { IssuanceId = row.IssuanceId, ReferenceNo = row.ReferenceNo, Reason = "بهای همه‌ی اقلام این حواله معلوم نیست." });
                    continue;
                }
                s.TotalBefore = s.Lines.Sum(l => l.BaseLineTotal);
                s.TotalAfter = s.Lines.Sum(l => l.LineTotal);
                var pcts = s.Lines.Select(l => l.MarkupPct).Distinct().ToList();
                s.MarkupPct = pcts.Count == 1 ? pcts[0] : null;
                result.Rows.Add(s);
            }
            result.TotalBefore = result.Rows.Sum(r => r.TotalBefore);
            result.TotalAfter = result.Rows.Sum(r => r.TotalAfter);
            return result;
        }

        public static string FileName(string kind)
            => (kind == InvoiceKinds.StaffMeal ? "staff-meal" : "transfers") + "-markup-before-after-" +
               TehranTime.Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".xlsx";

        /// <summary>اکسل داخلی «قبل و بعد از ٪ افزایش» (فقط Admin و Finance)</summary>
        public static byte[] Excel(TransferMarkupSummary x)
        {
            var cur = x.Currency;
            var divisor = ExcelExportService.CurrencyDivisor(cur);
            decimal Money(decimal v) => Math.Round(v / divisor, 0, MidpointRounding.AwayFromZero);

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add(RowsSheet);
            ws.RightToLeft = true;
            var heads = new[]
            {
                "شعبه", "شماره حواله ERP", "تاریخ حواله", "تعداد اقلام", "جمع قبل از افزایش (" + cur + ")", "٪ افزایش",
                "جمع بعد از افزایش (" + cur + ")", "مبلغ افزایش (" + cur + ")"
            };
            Header(ws, heads);
            var r = 2;
            foreach (var row in x.Rows)
            {
                ws.Cell(r, 1).Value = row.BranchTitle;
                ws.Cell(r, 2).Value = row.ReferenceNo;
                ws.Cell(r, 2).Style.NumberFormat.Format = "@";
                ws.Cell(r, 3).Value = Jalali(row.Date);
                ws.Cell(r, 4).Value = row.Lines.Count;
                ws.Cell(r, 5).Value = Money(row.TotalBefore);
                if (row.MarkupPct is decimal pct) ws.Cell(r, 6).Value = pct; else ws.Cell(r, 6).Value = "متفاوت";
                ws.Cell(r, 7).Value = Money(row.TotalAfter);
                ws.Cell(r, 8).Value = Money(row.TotalAfter - row.TotalBefore);
                r++;
            }
            if (r == 2) { ws.Cell(2, 1).Value = "بدون داده"; r = 3; }
            ws.Cell(r, 1).Value = "جمع (" + x.Rows.Count.ToString(CultureInfo.InvariantCulture) + " فاکتور)";
            ws.Cell(r, 4).Value = x.Rows.Sum(q => q.Lines.Count);
            ws.Cell(r, 5).Value = Money(x.TotalBefore);
            ws.Cell(r, 7).Value = Money(x.TotalAfter);
            ws.Cell(r, 8).Value = Money(x.TotalAfter - x.TotalBefore);
            TotalStyle(ws.Range(r, 1, r, heads.Length));
            foreach (var c in new[] { 5, 7, 8 }) ws.Column(c).Style.NumberFormat.Format = MoneyFormat;
            ws.Columns(1, heads.Length).AdjustToContents(1, Math.Min(r, 500));
            ws.SheetView.FreezeRows(1);

            var wl = wb.Worksheets.Add(LinesSheet);
            wl.RightToLeft = true;
            var lh = new[]
            {
                "شعبه", "شماره حواله ERP", "تاریخ حواله", "ردیف", "کد کالا", "نام کالا", "واحد", "مقدار",
                "بهای واحد قبل (" + cur + ")", "٪ افزایش", "بهای واحد بعد (" + cur + ")", "بهای کل قبل (" + cur + ")", "بهای کل بعد (" + cur + ")", "منبع قیمت"
            };
            Header(wl, lh);
            r = 2;
            foreach (var row in x.Rows)
                foreach (var l in row.Lines)
                {
                    wl.Cell(r, 1).Value = row.BranchTitle;
                    wl.Cell(r, 2).Value = row.ReferenceNo;
                    wl.Cell(r, 2).Style.NumberFormat.Format = "@";
                    wl.Cell(r, 3).Value = Jalali(row.Date);
                    wl.Cell(r, 4).Value = l.RowNo;
                    wl.Cell(r, 5).Value = l.Code;
                    wl.Cell(r, 6).Value = l.Title;
                    wl.Cell(r, 7).Value = l.Unit;
                    wl.Cell(r, 8).Value = l.Qty;
                    wl.Cell(r, 9).Value = Money(l.BaseUnitPrice);
                    wl.Cell(r, 10).Value = l.MarkupPct;
                    wl.Cell(r, 11).Value = Money(l.UnitPrice);
                    wl.Cell(r, 12).Value = Money(l.BaseLineTotal);
                    wl.Cell(r, 13).Value = Money(l.LineTotal);
                    wl.Cell(r, 14).Value = l.PriceSource switch
                    {
                        InvoicePriceSources.ManualLine => "قیمت دستی (فقط این فاکتور)",
                        InvoicePriceSources.ManualItem => "قیمت دستی کالا",
                        _ => "قیمت روز"
                    };
                    r++;
                }
            if (r == 2) { wl.Cell(2, 1).Value = "بدون داده"; r = 3; }
            wl.Column(8).Style.NumberFormat.Format = QtyFormat;
            foreach (var c in new[] { 9, 11, 12, 13 }) wl.Column(c).Style.NumberFormat.Format = MoneyFormat;
            wl.Columns(1, lh.Length).AdjustToContents(1, Math.Min(r, 500));
            wl.SheetView.FreezeRows(1);

            var wi = wb.Worksheets.Add(InfoSheet);
            wi.RightToLeft = true;
            var info = new (string, string)[]
            {
                ("گزارش", "قبل و بعد از ٪ افزایش — پیش از صدور"),
                ("نوع", TransferExcel.Title(x.Kind)),
                ("روش قیمت", InvoiceMethods.Label(x.Method)),
                ("درصد افزایش پیش‌فرض", x.DefaultMarkupPct.ToString(CultureInfo.InvariantCulture)),
                ("تاریخ تهیه", TehranTime.ToJalali(TehranTime.Today())),
                ("واحد مبالغ", cur),
                ("توجه", "داخلی — فقط مدیریت و مالی. فاکتور شعبه، چاپ A5 و اکسل شعبه فقط بهای واحد نهایی را دارند. قیمت قطعی هنگام صدور روی سرور محاسبه می‌شود.")
            };
            for (var i = 0; i < info.Length; i++)
            {
                wi.Cell(i + 1, 1).Value = info[i].Item1;
                wi.Cell(i + 1, 1).Style.Font.Bold = true;
                wi.Cell(i + 1, 2).Value = info[i].Item2;
            }
            if (x.Skipped.Count > 0)
            {
                var sr = info.Length + 2;
                wi.Cell(sr, 1).Value = "حواله‌های بدون فهرست";
                wi.Cell(sr, 1).Style.Font.Bold = true;
                foreach (var s in x.Skipped) { sr++; wi.Cell(sr, 1).Value = s.ReferenceNo; wi.Cell(sr, 2).Value = s.Reason; }
            }
            wi.Column(1).AdjustToContents();
            wi.Column(2).Width = 80;
            wi.Column(2).Style.Alignment.WrapText = true;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        private static string Jalali(string? iso)
            => iso != null && DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? TehranTime.ToJalali(d) : "—";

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
