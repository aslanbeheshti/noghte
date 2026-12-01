using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;

namespace NSShemroonPricingApp.Application.Services
{
    /// <summary>یک ردیف قیمت برای خروجی اکسل (از نتیجه‌ی اجرا یا از سابقه).</summary>
    public class PriceExportRow
    {
        public DateOnly Date { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal? LastPrice { get; set; }
        public decimal? AvgPrice { get; set; }
        public bool Incomplete { get; set; }
        public string Warnings { get; set; } = string.Empty;
    }

    /// <summary>
    /// خروجی اکسل قیمت‌ها با تاریخ شمسی (ClosedXML، راست‌به‌چپ).
    /// اجزای هزینه (ضایعات، سربار، دستمزد) در فاز ۱ «غیرفعال» نوشته می‌شوند.
    /// </summary>
    public static class ExcelExportService
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        /// <summary>مبالغ همیشه به ریال ذخیره می‌شوند؛ برای نمایش به تومان بر ۱۰ تقسیم می‌شوند.</summary>
        public static decimal CurrencyDivisor(string? currency) => currency == "تومان" ? 10m : 1m;

        public static byte[] BuildPrices(string sheetName, IEnumerable<PriceExportRow> rows, string currency)
        {
            var divisor = CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add(sheetName);
            ws.RightToLeft = true;

            var headers = new[]
            {
                "تاریخ", "ماه", "کد", "محصول", "نوع", "واحد",
                "آخرین قیمت خرید (" + currency + ")", "میانگین متحرک (" + currency + ")",
                "ضایعات", "سربار", "دستمزد", "ناقص", "هشدارها"
            };
            for (var c = 0; c < headers.Length; c++)
            {
                ws.Cell(1, c + 1).Value = headers[c];
            }
            var header = ws.Range(1, 1, 1, headers.Length);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");

            var r = 2;
            foreach (var row in rows)
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(row.Date);
                ws.Cell(r, 2).Value = TehranTime.JalaliMonthLabel(row.Date);
                ws.Cell(r, 3).Value = row.Code;
                ws.Cell(r, 4).Value = row.Title;
                ws.Cell(r, 5).Value = ProductKinds.Label(row.Kind);
                ws.Cell(r, 6).Value = row.Unit;
                if (row.LastPrice.HasValue) ws.Cell(r, 7).Value = Math.Round(row.LastPrice.Value / divisor, 0, MidpointRounding.AwayFromZero);
                if (row.AvgPrice.HasValue) ws.Cell(r, 8).Value = Math.Round(row.AvgPrice.Value / divisor, 0, MidpointRounding.AwayFromZero);
                ws.Cell(r, 9).Value = "غیرفعال";
                ws.Cell(r, 10).Value = "غیرفعال";
                ws.Cell(r, 11).Value = "غیرفعال";
                ws.Cell(r, 12).Value = row.Incomplete ? "بله" : "";
                ws.Cell(r, 13).Value = row.Warnings;
                r++;
            }

            if (r == 2) ws.Cell(2, 1).Value = "بدون داده";

            ws.Column(7).Style.NumberFormat.Format = "#,##0";
            ws.Column(8).Style.NumberFormat.Format = "#,##0";
            ws.Columns(1, 12).AdjustToContents(1, Math.Min(r, 500));
            ws.Column(13).Width = 60;
            ws.SheetView.FreezeRows(1);

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>سرستون‌های قالب فی اولین انبارگردانی (ترتیب ستون‌ها در ایمپورت همین است).</summary>
        public static readonly string[] OpeningBalanceHeaders = { "کد کالا", "نام کالا", "فی انبارگردانی (ریال)" };

        /// <summary>
        /// قالب اکسل فی اولین انبارگردانی: کد کالا | نام کالا | فی انبارگردانی (ریال). مقدار را ERP می‌دهد.
        /// ستون کد متنی است تا صفرهای ابتدای کد حفظ شود.
        /// </summary>
        public static byte[] BuildOpeningBalanceTemplate(string title, IEnumerable<OpeningBalanceTemplateRow> rows)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("فی انبارگردانی");
            ws.RightToLeft = true;

            for (var c = 0; c < OpeningBalanceHeaders.Length; c++)
            {
                ws.Cell(1, c + 1).Value = OpeningBalanceHeaders[c];
            }
            var header = ws.Range(1, 1, 1, OpeningBalanceHeaders.Length);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");

            ws.Column(1).Style.NumberFormat.Format = "@";
            var r = 2;
            foreach (var row in rows)
            {
                ws.Cell(r, 1).Value = row.Code;
                ws.Cell(r, 2).Value = row.Title;
                if (row.Fee.HasValue) ws.Cell(r, 3).Value = row.Fee.Value;
                r++;
            }

            ws.Column(3).Style.NumberFormat.Format = "#,##0";
            ws.Columns(1, 3).AdjustToContents(1, Math.Min(Math.Max(r, 2), 500));
            ws.Column(3).Width = Math.Max(ws.Column(3).Width, 20);
            ws.SheetView.FreezeRows(1);

            var note = ws.Cell(1, 5);
            note.Value = title + " — فی به ریال و به ازای واحد پایه‌ی کالا؛ مقدار را ERP می‌دهد. ردیف‌هایی که فی‌شان خالی است ایمپورت نمی‌شوند.";
            note.Style.Font.FontColor = XLColor.FromHtml("#56695F");

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>علامت قلمی که بهایش «قیمت دستی» است (چاپ، اکسل و پیش‌نمایش)</summary>
        public const string ManualPriceTag = "قیمت دستی";

        /// <summary>عنوان قلم با «(قیمت دستی)» برای اقلامی که بهای پایه‌شان دستی است</summary>
        internal static string TitleWithTag(Domain.Entities.InvoiceLine l)
            => Domain.Entities.InvoicePriceSources.IsManual(l.PriceSource) ? l.Title + " — " + Domain.Entities.InvoicePriceSources.Label(l.PriceSource) : l.Title;

        public static string InvoiceStatusLabel(string status) => status == Domain.Entities.InvoiceStatuses.Cancelled ? "باطل شده" : "فعال";

        private static readonly System.Text.RegularExpressions.Regex SepidarRef =
            new(@"\s*[—–-]?\s*سند\s*سپیدار\s*:?\s*[0-9۰-۹٠-٩]+", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>توضیح فاکتور برای شعبه: بدون «سند سپیدار N» (هم‌سو با invoiceNote در app.js).</summary>
        public static string BranchNote(string? note) => SepidarRef.Replace(note ?? string.Empty, string.Empty).Trim().TrimEnd('—', '-', '–').Trim();

        /// <summary>
        /// اکسل یک فاکتور برای شعبه — همان محتوای چاپ A5: سربرگ، شعبه، تاریخ‌ها، منبع و شماره حواله، اقلام، جمع و توضیح.
        /// روش قیمت‌گذاری، مبنای قیمت، «ناقص»، «قیمت دستی»، ٪ افزایش و بهای پایه عمداً نمی‌آیند.
        /// </summary>
        public static byte[] BuildInvoiceSheet(Domain.Entities.Invoice v, string currency, string companyName)
        {
            var divisor = CurrencyDivisor(currency);
            decimal Money(decimal x) => Math.Round(x / divisor, 0, MidpointRounding.AwayFromZero);

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("فاکتور");
            ws.RightToLeft = true;

            ws.Cell(1, 1).Value = companyName;
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 14;
            ws.Cell(1, 4).Value = Domain.Entities.InvoiceKinds.Title(v.Kind);
            ws.Cell(1, 4).Style.Font.Bold = true;
            ws.Cell(1, 4).Style.Font.FontSize = 14;
            if (v.Status == Domain.Entities.InvoiceStatuses.Cancelled)
            {
                ws.Cell(1, 7).Value = "باطل شده" + (string.IsNullOrWhiteSpace(v.CancelReason) ? "" : " — " + v.CancelReason);
                ws.Cell(1, 7).Style.Font.FontColor = XLColor.FromHtml("#D92D3A");
                ws.Cell(1, 7).Style.Font.Bold = true;
            }

            var info = new (string Label, string Value)[]
            {
                ("شماره", v.Number),
                ("تاریخ صدور", TehranTime.ToJalali(v.IssueDate)),
                (v.Kind == Domain.Entities.InvoiceKinds.CenterConsumption ? "گیرنده" : "شعبه گیرنده", v.BranchTitle),
                ("تاریخ ارسال", TehranTime.ToJalali(v.SendDate)),
                ("منبع", Domain.Entities.InvoiceSources.Label(v.Source)),
                ("شماره حواله ERP", v.ErpReferenceNo ?? "—"),
                ("نوع", Domain.Entities.InvoiceKinds.Label(v.Kind))
            };
            var r = 3;
            for (var i = 0; i < info.Length; i += 2, r++)
            {
                for (var j = 0; j < 2 && i + j < info.Length; j++)
                {
                    var col = 1 + j * 4;
                    ws.Cell(r, col).Value = info[i + j].Label + ":";
                    ws.Cell(r, col).Style.Font.FontColor = XLColor.FromHtml("#55536B");
                    ws.Cell(r, col + 1).Value = info[i + j].Value;
                    ws.Cell(r, col + 1).Style.Font.Bold = true;
                    ws.Cell(r, col + 1).Style.NumberFormat.Format = "@";
                }
            }

            r++;
            var headers = new[] { "ردیف", "کد", "شرح کالا", "واحد", "مقدار", "بهای واحد (" + currency + ")", "بهای کل (" + currency + ")" };
            for (var c = 0; c < headers.Length; c++) ws.Cell(r, c + 1).Value = headers[c];
            var head = ws.Range(r, 1, r, headers.Length);
            head.Style.Font.Bold = true;
            head.Style.Font.FontColor = XLColor.White;
            head.Style.Fill.BackgroundColor = XLColor.FromHtml("#5B4CF0");
            var first = ++r;
            foreach (var l in v.Lines.OrderBy(x => x.RowNo))
            {
                ws.Cell(r, 1).Value = l.RowNo;
                ws.Cell(r, 2).Value = l.Code;
                ws.Cell(r, 2).Style.NumberFormat.Format = "@";
                // فاکتور شعبه: «قیمت دستی» مثل «ناقص» و ٪ افزایش نمی‌آید (فقط داخل پنل مرکزی)
                ws.Cell(r, 3).Value = l.Title;
                ws.Cell(r, 4).Value = l.Unit;
                ws.Cell(r, 5).Value = l.Qty;
                ws.Cell(r, 6).Value = Money(l.UnitPrice);
                ws.Cell(r, 7).Value = Money(l.LineTotal);
                r++;
            }
            ws.Cell(r, 1).Value = "جمع کل (" + currency + ")";
            ws.Range(r, 1, r, 6).Merge();
            ws.Cell(r, 7).Value = Money(v.Total);
            ws.Range(r, 1, r, 7).Style.Font.Bold = true;
            ws.Range(r, 1, r, 7).Style.Fill.BackgroundColor = XLColor.FromHtml("#EEEBFF");
            var table = ws.Range(first - 1, 1, r, 7);
            table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            ws.Range(first, 5, r, 5).Style.NumberFormat.Format = "#,##0.###";
            ws.Range(first, 6, r, 7).Style.NumberFormat.Format = "#,##0";

            var note = BranchNote(v.Note);
            if (note.Length > 0)
            {
                r += 2;
                ws.Cell(r, 1).Value = "توضیحات: " + note;
                ws.Range(r, 1, r, 7).Merge();
            }

            ws.Columns(1, 7).AdjustToContents();
            ws.Column(3).Width = Math.Max(ws.Column(3).Width, 32);
            ws.PageSetup.PaperSize = XLPaperSize.A5Paper;
            ws.PageSetup.FitToPages(1, 0);
            return Save(wb);
        }

        /// <summary>عنوان سند «فاکتور تجمیعی» (چاپ و اکسل)؛ هم‌سو با consolidatedTitle در app.js</summary>
        public static string ConsolidatedTitle(string? kind)
            => kind == Domain.Entities.InvoiceKinds.StaffMeal ? "فاکتور تجمیعی غذای پرسنلی" : "فاکتور تجمیعی";

        /// <summary>
        /// اکسل یک «فاکتور تجمیعی» — همان محتوای چاپ: سربرگ، شعبه، دوره، اقلام ادغام‌شده، جمع و فهرست فاکتورهای مبدأ
        /// (برگه‌ی دوم با تاریخ ارسال و جمع هر فاکتور). مثل اکسل فاکتور شعبه، بهای پایه و ٪ افزایش نمی‌آیند.
        /// cancelledMembers: فاکتورهای مبدأیی که بعد از صدور باطل شده‌اند (هشدار؛ مبالغ تغییر نمی‌کنند).
        /// </summary>
        public static byte[] BuildConsolidatedInvoiceSheet(Domain.Entities.ConsolidatedInvoice v, IReadOnlyCollection<string> cancelledMembers, string currency, string companyName)
        {
            var divisor = CurrencyDivisor(currency);
            decimal Money(decimal x) => Math.Round(x / divisor, 0, MidpointRounding.AwayFromZero);
            var cancelledSet = new HashSet<string>(cancelledMembers ?? Array.Empty<string>());

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("فاکتور تجمیعی");
            ws.RightToLeft = true;

            ws.Cell(1, 1).Value = companyName;
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 14;
            ws.Cell(1, 4).Value = ConsolidatedTitle(v.Kind);
            ws.Cell(1, 4).Style.Font.Bold = true;
            ws.Cell(1, 4).Style.Font.FontSize = 14;
            if (v.Status == Domain.Entities.InvoiceStatuses.Cancelled)
            {
                ws.Cell(1, 7).Value = "باطل شده" + (string.IsNullOrWhiteSpace(v.CancelReason) ? "" : " — " + v.CancelReason);
                ws.Cell(1, 7).Style.Font.FontColor = XLColor.FromHtml("#D92D3A");
                ws.Cell(1, 7).Style.Font.Bold = true;
            }

            var period = v.PeriodFrom == v.PeriodTo
                ? TehranTime.ToJalali(v.PeriodFrom)
                : TehranTime.ToJalali(v.PeriodFrom) + " تا " + TehranTime.ToJalali(v.PeriodTo);
            var info = new (string Label, string Value)[]
            {
                ("شماره", v.Number),
                ("تاریخ صدور", TehranTime.ToJalali(v.IssueDate)),
                ("شعبه گیرنده", v.BranchTitle),
                ("دوره (" + Domain.Entities.ConsolidatedPeriodTypes.Label(v.PeriodType) + ")", period),
                ("نوع", Domain.Entities.InvoiceKinds.Label(v.Kind)),
                ("تعداد فاکتورها", v.InvoiceCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
            };
            var r = 3;
            for (var i = 0; i < info.Length; i += 2, r++)
            {
                for (var j = 0; j < 2 && i + j < info.Length; j++)
                {
                    var col = 1 + j * 4;
                    ws.Cell(r, col).Value = info[i + j].Label + ":";
                    ws.Cell(r, col).Style.Font.FontColor = XLColor.FromHtml("#55536B");
                    ws.Cell(r, col + 1).Value = info[i + j].Value;
                    ws.Cell(r, col + 1).Style.Font.Bold = true;
                    ws.Cell(r, col + 1).Style.NumberFormat.Format = "@";
                }
            }

            r++;
            var headers = new[] { "ردیف", "کد", "شرح کالا", "واحد", "مقدار", "بهای واحد (" + currency + ")", "بهای کل (" + currency + ")" };
            for (var c = 0; c < headers.Length; c++) ws.Cell(r, c + 1).Value = headers[c];
            var head = ws.Range(r, 1, r, headers.Length);
            head.Style.Font.Bold = true;
            head.Style.Font.FontColor = XLColor.White;
            head.Style.Fill.BackgroundColor = XLColor.FromHtml("#5B4CF0");
            var first = ++r;
            foreach (var l in v.Lines.OrderBy(x => x.RowNo))
            {
                ws.Cell(r, 1).Value = l.RowNo;
                ws.Cell(r, 2).Value = l.Code;
                ws.Cell(r, 2).Style.NumberFormat.Format = "@";
                ws.Cell(r, 3).Value = l.Title;
                ws.Cell(r, 4).Value = l.Unit;
                ws.Cell(r, 5).Value = l.Qty;
                ws.Cell(r, 6).Value = Money(l.UnitPrice);
                ws.Cell(r, 7).Value = Money(l.LineTotal);
                r++;
            }
            ws.Cell(r, 1).Value = "جمع کل (" + currency + ")";
            ws.Range(r, 1, r, 6).Merge();
            ws.Cell(r, 7).Value = Money(v.Total);
            ws.Range(r, 1, r, 7).Style.Font.Bold = true;
            ws.Range(r, 1, r, 7).Style.Fill.BackgroundColor = XLColor.FromHtml("#EEEBFF");
            var table = ws.Range(first - 1, 1, r, 7);
            table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            ws.Range(first, 5, r, 5).Style.NumberFormat.Format = "#,##0.###";
            ws.Range(first, 6, r, 7).Style.NumberFormat.Format = "#,##0";

            var members = v.Members.OrderBy(m => m.SendDate).ThenBy(m => m.InvoiceNumber, StringComparer.Ordinal).ToList();
            r += 2;
            ws.Cell(r, 1).Value = "فاکتورهای مبدأ: " + string.Join("، ", members.Select(m => m.InvoiceNumber));
            ws.Range(r, 1, r, 7).Merge();
            ws.Cell(r, 1).Style.Alignment.WrapText = true;
            foreach (var n in members.Where(m => cancelledSet.Contains(m.InvoiceNumber)).Select(m => m.InvoiceNumber))
            {
                r++;
                ws.Cell(r, 1).Value = Invoices.ConsolidatedInvoiceService.CancelledMemberWarning(n);
                ws.Cell(r, 1).Style.Font.FontColor = XLColor.FromHtml("#D92D3A");
                ws.Range(r, 1, r, 7).Merge();
            }

            ws.Columns(1, 7).AdjustToContents();
            ws.Column(1).Width = Math.Min(Math.Max(ws.Column(1).Width, 6), 10);
            ws.Column(3).Width = Math.Max(ws.Column(3).Width, 32);
            ws.PageSetup.PaperSize = XLPaperSize.A5Paper;
            ws.PageSetup.FitToPages(1, 0);

            // برگه‌ی دوم: فاکتورهای مبدأ (همان مبالغ لحظه‌ی صدور)
            var src = wb.Worksheets.Add("فاکتورهای مبدأ");
            src.RightToLeft = true;
            WriteHeader(src, new[] { "ردیف", "شماره فاکتور", "تاریخ ارسال", "شماره حواله ERP", "مبلغ (" + currency + ")", "هشدار" });
            r = 2;
            foreach (var m in members)
            {
                src.Cell(r, 1).Value = r - 1;
                src.Cell(r, 2).Value = m.InvoiceNumber;
                src.Cell(r, 2).Style.NumberFormat.Format = "@";
                src.Cell(r, 3).Value = TehranTime.ToJalali(m.SendDate);
                src.Cell(r, 4).Value = m.ErpReferenceNo ?? "";
                src.Cell(r, 5).Value = Money(m.InvoiceTotal);
                if (cancelledSet.Contains(m.InvoiceNumber)) src.Cell(r, 6).Value = Invoices.ConsolidatedInvoiceService.CancelledMemberWarning(m.InvoiceNumber);
                r++;
            }
            src.Cell(r, 1).Value = "جمع";
            src.Cell(r, 5).Value = Money(members.Sum(m => m.InvoiceTotal));
            src.Range(r, 1, r, 6).Style.Font.Bold = true;
            src.Column(5).Style.NumberFormat.Format = "#,##0";
            src.Columns(1, 6).AdjustToContents();
            src.SheetView.FreezeRows(1);
            return Save(wb);
        }

        /// <summary>
        /// خروجی اکسل فاکتورهای شعب: برگه‌ی «خلاصه فاکتورها» (یک ردیف به ازای هر فاکتور) و برگه‌ی «اقلام» (یک ردیف به ازای هر قلم)،
        /// با تاریخ شمسی و مبالغ به واحد پول تنظیمات (تومان = ریال ÷ ۱۰). فاکتورها باید اقلامشان را Include کرده باشند.
        /// showMarkup (فقط Admin و Finance): برگه‌ی اقلام دو ستون داخلی «بهای واحد پایه» و «٪ افزایش» هم دارد؛ «بهای واحد» همان بهای نهایی است.
        /// </summary>
        public static byte[] BuildInvoices(IReadOnlyList<Domain.Entities.Invoice> invoices, string currency, bool showMarkup = false)
        {
            var divisor = CurrencyDivisor(currency);
            decimal Money(decimal v) => Math.Round(v / divisor, 0, MidpointRounding.AwayFromZero);

            using var wb = new XLWorkbook();

            // برگه‌ی اول: هر فاکتور با ریز اقلامش زیرش (سطرهای اقلام گروه‌بندی شده و قابل جمع‌شدن)
            DetailSheet(wb, invoices, currency, showMarkup, Money);

            var sum = wb.Worksheets.Add("خلاصه فاکتورها");
            sum.RightToLeft = true;
            var sumHeaders = new[]
            {
                "شماره", "تاریخ صدور", "تاریخ ارسال", "ماه ارسال", "شعبه", "روش", "مبنای قیمت",
                "تعداد اقلام", "مبلغ کل (" + currency + ")", "وضعیت", "صادرکننده", "باطل‌کننده", "دلیل ابطال", "توضیحات",
                "منبع", "شماره حواله ERP", "هشدار قیمت", "تغییر حواله در ERP", "نوع فاکتور"
            };
            WriteHeader(sum, sumHeaders);
            var r = 2;
            foreach (var v in invoices)
            {
                sum.Cell(r, 1).Value = v.Number;
                sum.Cell(r, 2).Value = TehranTime.ToJalali(v.IssueDate);
                sum.Cell(r, 3).Value = TehranTime.ToJalali(v.SendDate);
                sum.Cell(r, 4).Value = TehranTime.JalaliMonthLabel(v.SendDate);
                sum.Cell(r, 5).Value = v.BranchTitle;
                sum.Cell(r, 6).Value = Domain.Entities.InvoiceMethods.Label(v.Method);
                sum.Cell(r, 7).Value = TehranTime.ToJalali(v.PriceDate);
                sum.Cell(r, 8).Value = v.Lines.Count;
                sum.Cell(r, 9).Value = Money(v.Total);
                sum.Cell(r, 10).Value = InvoiceStatusLabel(v.Status);
                sum.Cell(r, 11).Value = v.CreatedBy;
                sum.Cell(r, 12).Value = v.CancelledBy ?? "";
                sum.Cell(r, 13).Value = v.CancelReason ?? "";
                sum.Cell(r, 14).Value = v.Note;
                sum.Cell(r, 15).Value = Domain.Entities.InvoiceSources.Label(v.Source);
                sum.Cell(r, 16).Value = v.ErpReferenceNo ?? "";
                sum.Cell(r, 17).Value = v.PriceWarning ?? "";
                sum.Cell(r, 18).Value = v.ErpStatusDrift == null ? "" : "حواله در ERP تغییر کرده (" + v.ErpStatusDrift + ")";
                sum.Cell(r, 19).Value = Domain.Entities.InvoiceKinds.Label(v.Kind);
                r++;
            }
            if (r == 2) sum.Cell(2, 1).Value = "بدون داده";
            sum.Column(9).Style.NumberFormat.Format = "#,##0";
            sum.Columns(1, 13).AdjustToContents(1, Math.Min(r, 500));
            sum.Column(14).Width = 40;
            sum.Columns(15, 19).AdjustToContents(1, Math.Min(r, 500));
            sum.SheetView.FreezeRows(1);

            var lines = wb.Worksheets.Add("اقلام");
            lines.RightToLeft = true;
            var lineHeaders = new[]
            {
                "شماره فاکتور", "تاریخ صدور", "تاریخ ارسال", "ماه ارسال", "شعبه", "روش", "وضعیت فاکتور",
                "ردیف", "کد", "کالا", "نوع", "واحد", "مقدار", "بهای واحد (" + currency + ")", "بهای کل (" + currency + ")", "ناقص", "موجودی انبار مرکزی",
                "منبع", "شماره حواله ERP", "نوع فاکتور"
            };
            if (showMarkup) lineHeaders = lineHeaders.Concat(new[] { "بهای واحد پایه (" + currency + ")", "٪ افزایش" }).ToArray();
            WriteHeader(lines, lineHeaders);
            r = 2;
            foreach (var v in invoices)
            {
                foreach (var l in v.Lines.OrderBy(x => x.RowNo))
                {
                    lines.Cell(r, 1).Value = v.Number;
                    lines.Cell(r, 2).Value = TehranTime.ToJalali(v.IssueDate);
                    lines.Cell(r, 3).Value = TehranTime.ToJalali(v.SendDate);
                    lines.Cell(r, 4).Value = TehranTime.JalaliMonthLabel(v.SendDate);
                    lines.Cell(r, 5).Value = v.BranchTitle;
                    lines.Cell(r, 6).Value = Domain.Entities.InvoiceMethods.Label(v.Method);
                    lines.Cell(r, 7).Value = InvoiceStatusLabel(v.Status);
                    lines.Cell(r, 8).Value = l.RowNo;
                    lines.Cell(r, 9).Value = l.Code;
                    lines.Cell(r, 10).Value = l.Title;
                    lines.Cell(r, 11).Value = ProductKinds.Label(l.Kind);
                    lines.Cell(r, 12).Value = l.Unit;
                    lines.Cell(r, 13).Value = l.Qty;
                    lines.Cell(r, 14).Value = Money(l.UnitPrice);
                    lines.Cell(r, 15).Value = Money(l.LineTotal);
                    // «قیمت دستی» (بهای پایه از قیمت دستی کالا یا همین فاکتور) در همین ستون علامت‌ها
                    lines.Cell(r, 16).Value = string.Join("، ", new[] { l.Incomplete ? "ناقص" : null, Domain.Entities.InvoicePriceSources.IsManual(l.PriceSource) ? Domain.Entities.InvoicePriceSources.Label(l.PriceSource) : null }.Where(s => s != null));
                    if (l.StockAtIssue.HasValue) lines.Cell(r, 17).Value = l.StockAtIssue.Value;
                    lines.Cell(r, 18).Value = Domain.Entities.InvoiceSources.Label(v.Source);
                    lines.Cell(r, 19).Value = v.ErpReferenceNo ?? "";
                    lines.Cell(r, 20).Value = Domain.Entities.InvoiceKinds.Label(v.Kind);
                    if (showMarkup)
                    {
                        lines.Cell(r, 21).Value = Money(l.BaseUnitPrice);
                        lines.Cell(r, 22).Value = l.MarkupPct;
                    }
                    r++;
                }
            }
            if (r == 2) lines.Cell(2, 1).Value = "بدون داده";
            lines.Column(13).Style.NumberFormat.Format = "#,##0.###";
            lines.Column(14).Style.NumberFormat.Format = "#,##0";
            lines.Column(15).Style.NumberFormat.Format = "#,##0";
            lines.Column(17).Style.NumberFormat.Format = "#,##0.###";
            if (showMarkup)
            {
                lines.Column(21).Style.NumberFormat.Format = "#,##0";
                lines.Column(22).Style.NumberFormat.Format = "#,##0.###";
            }
            lines.Columns(1, lineHeaders.Length).AdjustToContents(1, Math.Min(r, 500));
            lines.SheetView.FreezeRows(1);

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>
        /// برگه‌ی «ریز فاکتورها»: برای هر فاکتور یک سطر سربرگ (شماره، تاریخ ارسال، شعبه، حواله، وضعیت، جمع)،
        /// بعد اقلامش (ردیف، کد، کالا، واحد، مقدار، بهای واحد، بهای کل؛ با ٪ افزایش فقط برای Admin/Finance) و یک سطر جمع.
        /// </summary>
        private static void DetailSheet(XLWorkbook wb, IReadOnlyList<Domain.Entities.Invoice> invoices, string currency, bool showMarkup, Func<decimal, decimal> money)
        {
            var ws = wb.Worksheets.Add("ریز فاکتورها");
            ws.RightToLeft = true;
            var headers = new List<string> { "ردیف", "کد", "شرح کالا", "واحد", "مقدار", "بهای واحد (" + currency + ")", "بهای کل (" + currency + ")" };
            if (showMarkup) headers.AddRange(new[] { "بهای واحد پایه (" + currency + ")", "٪ افزایش" });
            var cols = headers.Count;
            WriteHeader(ws, headers.ToArray());

            var r = 2;
            foreach (var v in invoices)
            {
                var head = ws.Range(r, 1, r, cols);
                ws.Cell(r, 1).Value = Domain.Entities.InvoiceKinds.Label(v.Kind) + " " + v.Number + " — " + v.BranchTitle + " — ارسال " + TehranTime.ToJalali(v.SendDate) +
                    (string.IsNullOrEmpty(v.ErpReferenceNo) ? " — دستی" : " — حواله " + v.ErpReferenceNo) +
                    (v.Status == Domain.Entities.InvoiceStatuses.Cancelled ? " — باطل شده" : "");
                ws.Range(r, 1, r, 6).Merge();
                ws.Cell(r, 7).Value = money(v.Total);
                head.Style.Font.Bold = true;
                head.Style.Fill.BackgroundColor = XLColor.FromHtml(v.Status == Domain.Entities.InvoiceStatuses.Cancelled ? "#FDECEE" : "#EEEBFF");
                r++;

                var first = r;
                foreach (var l in v.Lines.OrderBy(x => x.RowNo))
                {
                    ws.Cell(r, 1).Value = l.RowNo;
                    ws.Cell(r, 2).Value = l.Code;
                    ws.Cell(r, 2).Style.NumberFormat.Format = "@";
                    ws.Cell(r, 3).Value = TitleWithTag(l);
                    ws.Cell(r, 4).Value = l.Unit;
                    ws.Cell(r, 5).Value = l.Qty;
                    ws.Cell(r, 6).Value = money(l.UnitPrice);
                    ws.Cell(r, 7).Value = money(l.LineTotal);
                    if (showMarkup)
                    {
                        ws.Cell(r, 8).Value = money(l.BaseUnitPrice);
                        ws.Cell(r, 9).Value = l.MarkupPct;
                    }
                    r++;
                }
                if (r > first) ws.Rows(first, r - 1).Group(); // اقلام هر فاکتور قابل جمع‌شدن
                r++; // یک سطر خالی بین فاکتورها
            }
            if (r == 2) ws.Cell(2, 1).Value = "بدون داده";

            ws.Column(5).Style.NumberFormat.Format = "#,##0.###";
            ws.Columns(6, 8).Style.NumberFormat.Format = "#,##0";
            if (showMarkup) ws.Column(9).Style.NumberFormat.Format = "#,##0.###";
            ws.Columns(1, cols).AdjustToContents(1, Math.Min(r, 500));
            ws.Column(1).Width = Math.Min(Math.Max(ws.Column(1).Width, 6), 8); // سطر سربرگ ادغام‌شده عرض ستون ردیف را بزرگ نکند
            ws.Column(3).Width = Math.Max(ws.Column(3).Width, 32);
            ws.Outline.SummaryVLocation = XLOutlineSummaryVLocation.Top;
            ws.SheetView.FreezeRows(1);
        }

        // ------------------------------------------------------------------ کاردکس قیمت کالا

        private const string MoneyFormat = "#,##0";
        private const string FeeFormat = "#,##0.##";
        private const string QtyFormat = "#,##0.###";

        /// <summary>عنوان در ردیف ۱، سرستون‌ها در ردیف ۲ (دو ردیف ثابت).</summary>
        private static IXLWorksheet KardexSheet(XLWorkbook wb, string sheetName, string title, string[] headers)
        {
            var ws = wb.Worksheets.Add(sheetName);
            ws.RightToLeft = true;
            ws.Cell(1, 1).Value = title;
            ws.Cell(1, 1).Style.Font.Bold = true;
            for (var c = 0; c < headers.Length; c++) ws.Cell(2, c + 1).Value = headers[c];
            var header = ws.Range(2, 1, 2, headers.Length);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
            ws.SheetView.FreezeRows(2);
            return ws;
        }

        private static void SetNumber(IXLWorksheet ws, int r, int c, decimal? v, decimal divisor, int decimals, string format)
        {
            if (!v.HasValue) return;
            ws.Cell(r, c).Value = Math.Round(v.Value / divisor, decimals, MidpointRounding.AwayFromZero);
            ws.Cell(r, c).Style.NumberFormat.Format = format;
        }

        /// <summary>برگه‌ی «یادداشت‌ها»: اعلان، انبار مبنا، هشدارهای کل گزارش و دلیل خالی بودن (اگر چیزی باشد).</summary>
        private static void Notes(XLWorkbook wb, IEnumerable<string?> notes)
        {
            var list = notes.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
            if (list.Count == 0) return;
            var ws = wb.Worksheets.Add("یادداشت‌ها");
            ws.RightToLeft = true;
            ws.Cell(1, 1).Value = "یادداشت‌ها";
            ws.Cell(1, 1).Style.Font.Bold = true;
            for (var i = 0; i < list.Count; i++) ws.Cell(i + 2, 1).Value = list[i];
            ws.Column(1).Width = 120;
        }

        private static IEnumerable<string?> RawNotes(RawKardex k)
            => new[] { k.Notice, k.FacilityTitle.Length > 0 ? "انبار مبنا: " + k.FacilityTitle : null, k.EmptyReason }.Concat(k.Warnings);

        private static byte[] Save(XLWorkbook wb)
        {
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>«ریز اسناد»: ردیف مانده‌ی ابتدای بازه و بعد یک ردیف به ازای هر گردش (همان ستون‌های صفحه).</summary>
        public static byte[] BuildKardexDetails(string title, RawKardex k, string currency)
        {
            var d = CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var ws = KardexSheet(wb, "ریز اسناد", title + " — " + k.Unit + " — مبالغ به " + currency, new[]
            {
                "تاریخ", "شرح", "شماره سند ERP", "ورود (مقدار)", "خروج (مقدار)", "فی (" + currency + ")", "منبع فی",
                "ارزش ورود", "ارزش خروج", "مانده (مقدار)", "مانده (ارزش)", "میانگین متحرک", "هشدار"
            });
            var r = 3;
            if (k.Opening != null)
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(k.Opening.Date);
                ws.Cell(r, 2).Value = "مانده ابتدای بازه";
                SetNumber(ws, r, 10, k.Opening.Qty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 11, k.Opening.Value, d, 0, MoneyFormat);
                SetNumber(ws, r, 12, k.Opening.Avg, d, 2, FeeFormat);
                ws.Row(r).Style.Font.Bold = true;
                r++;
            }
            foreach (var x in k.Rows)
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(x.Date);
                ws.Cell(r, 2).Value = x.Purpose;
                ws.Cell(r, 3).Value = x.ReferenceNo ?? "";
                if (x.InQty != 0) SetNumber(ws, r, 4, x.InQty, 1m, 3, QtyFormat);
                if (x.OutQty != 0) SetNumber(ws, r, 5, x.OutQty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 6, x.UnitCost, d, 2, FeeFormat);
                ws.Cell(r, 7).Value = x.CostSourceLabel;
                if (x.ValueIn != 0) SetNumber(ws, r, 8, x.ValueIn, d, 0, MoneyFormat);
                if (x.ValueOut != 0) SetNumber(ws, r, 9, x.ValueOut, d, 0, MoneyFormat);
                SetNumber(ws, r, 10, x.Qty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 11, x.Value, d, 0, MoneyFormat);
                SetNumber(ws, r, 12, x.Avg, d, 2, FeeFormat);
                ws.Cell(r, 13).Value = string.Join(" | ", x.Warnings);
                r++;
            }
            if (r == 3) ws.Cell(3, 1).Value = k.EmptyReason ?? "بدون داده";
            ws.Columns(1, 12).AdjustToContents(2, Math.Min(r, 500));
            ws.Column(13).Width = 60;
            Notes(wb, RawNotes(k));
            return Save(wb);
        }

        /// <summary>«خلاصه‌ی روزانه»: ردیف مانده‌ی ابتدای بازه و بعد یک ردیف به ازای هر روز دارای گردش.</summary>
        public static byte[] BuildKardexDaily(string title, RawKardex k, string currency)
        {
            var d = CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var ws = KardexSheet(wb, "خلاصه روزانه", title + " — " + k.Unit + " — مبالغ به " + currency, new[]
            {
                "تاریخ", "مانده اول روز (مقدار)", "مانده اول روز (ارزش)", "ورود (مقدار)", "ورود (ارزش)", "خروج (مقدار)", "خروج (ارزش)",
                "مانده پایان روز (مقدار)", "مانده پایان روز (ارزش)", "میانگین پایان روز", "آخرین قیمت خرید", "تعداد گردش", "هشدار"
            });
            var r = 3;
            if (k.Opening != null)
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(k.Opening.Date) + " (مانده ابتدای بازه)";
                SetNumber(ws, r, 8, k.Opening.Qty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 9, k.Opening.Value, d, 0, MoneyFormat);
                SetNumber(ws, r, 10, k.Opening.Avg, d, 2, FeeFormat);
                ws.Row(r).Style.Font.Bold = true;
                r++;
            }
            foreach (var x in k.Daily)
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(x.Date);
                SetNumber(ws, r, 2, x.OpeningQty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 3, x.OpeningValue, d, 0, MoneyFormat);
                SetNumber(ws, r, 4, x.InQty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 5, x.InValue, d, 0, MoneyFormat);
                SetNumber(ws, r, 6, x.OutQty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 7, x.OutValue, d, 0, MoneyFormat);
                SetNumber(ws, r, 8, x.ClosingQty, 1m, 3, QtyFormat);
                SetNumber(ws, r, 9, x.ClosingValue, d, 0, MoneyFormat);
                SetNumber(ws, r, 10, x.Avg, d, 2, FeeFormat);
                SetNumber(ws, r, 11, x.LastPrice, d, 2, FeeFormat);
                ws.Cell(r, 12).Value = x.Movements;
                ws.Cell(r, 13).Value = string.Join(" | ", x.Warnings);
                r++;
            }
            if (r == 3) ws.Cell(3, 1).Value = k.EmptyReason ?? "بدون داده";
            ws.Columns(1, 12).AdjustToContents(2, Math.Min(r, 500));
            ws.Column(13).Width = 60;
            Notes(wb, RawNotes(k));
            return Save(wb);
        }

        /// <summary>قیمت‌های ذخیره‌شده‌ی روزانه‌ی یک کالا (BOM‌دار، یا ماده‌ی خام در منبع ERP) با ٪ تغییر از روز ذخیره‌شده‌ی قبلی.</summary>
        public static byte[] BuildKardexSaved(string title, IEnumerable<BomKardexDay> days, string currency, IEnumerable<string?>? notes = null)
        {
            var d = CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var ws = KardexSheet(wb, "قیمت روزانه", title + " — مبالغ به " + currency, new[]
            {
                "تاریخ", "ماه", "منبع", "آخرین قیمت خرید (" + currency + ")", "٪ تغییر", "میانگین متحرک (" + currency + ")", "٪ تغییر", "ناقص", "هشدارها"
            });
            var r = 3;
            foreach (var x in days)
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(x.Date);
                ws.Cell(r, 2).Value = TehranTime.JalaliMonthLabel(x.Date);
                ws.Cell(r, 3).Value = x.Source == Domain.Entities.SnapshotSources.Nightly ? "شبانه" : "دستی";
                SetNumber(ws, r, 4, x.LastPrice, d, 0, MoneyFormat);
                SetNumber(ws, r, 5, x.ChangeLast, 1m, 2, "0.##");
                SetNumber(ws, r, 6, x.AvgPrice, d, 0, MoneyFormat);
                SetNumber(ws, r, 7, x.ChangeAvg, 1m, 2, "0.##");
                ws.Cell(r, 8).Value = x.IncompleteLast || x.IncompleteAvg ? "بله" : "";
                ws.Cell(r, 9).Value = string.Join(" | ", x.Warnings);
                r++;
            }
            if (r == 3) ws.Cell(3, 1).Value = "بدون داده";
            ws.Columns(1, 8).AdjustToContents(2, Math.Min(r, 500));
            ws.Column(9).Width = 60;
            Notes(wb, notes ?? Array.Empty<string?>());
            return Save(wb);
        }

        private static void WriteHeader(IXLWorksheet ws, string[] headers)
        {
            for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
            var header = ws.Range(1, 1, 1, headers.Length);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");
        }
    }

    public class OpeningBalanceTemplateRow
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public decimal? Fee { get; set; }
    }
}
