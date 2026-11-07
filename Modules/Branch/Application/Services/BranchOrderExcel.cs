using System.Globalization;
using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// خروجی اکسل یک سفارش شعبه (در هر وضعیتی: ثبت موقت، تأییدشده، ارسال‌شده): سربرگ سفارش + ریز اقلام.
    /// فقط از داده‌ی ذخیره‌شده‌ی سفارش؛ بدون تماس ERP.
    /// </summary>
    public static class BranchOrderExcel
    {
        private static readonly PersianCalendar Persian = new();

        public static string Jalali(DateOnly d)
        {
            var dt = d.ToDateTime(TimeOnly.MinValue);
            return Persian.GetYear(dt).ToString("0000", CultureInfo.InvariantCulture) + "/" +
                   Persian.GetMonth(dt).ToString("00", CultureInfo.InvariantCulture) + "/" +
                   Persian.GetDayOfMonth(dt).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>زمان UTC ذخیره‌شده به تاریخ و ساعت تهران (شمسی)</summary>
        public static string JalaliTime(DateTime? utc)
        {
            if (utc == null) return "";
            var t = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), NSShemroonPricingApp.Application.Common.TehranTime.Zone);
            return Jalali(DateOnly.FromDateTime(t)) + " " + t.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        public static string FileName(BranchOrderDto o) => "order-" + o.Id.ToString(CultureInfo.InvariantCulture) + ".xlsx";

        private const string FontName = "Tahoma";
        private static readonly XLColor Primary = XLColor.FromHtml("#5B4FE9");
        private static readonly XLColor Soft = XLColor.FromHtml("#EEF0FF");
        private static readonly XLColor Zebra = XLColor.FromHtml("#F7F7FB");
        private static readonly XLColor Line = XLColor.FromHtml("#D9DAE6");
        private static readonly XLColor Muted = XLColor.FromHtml("#6B6E85");

        /// <summary>عدد صحیح بدون «.» انتهایی؛ اعشاری تا سه رقم</summary>
        private static string QtyFormat(decimal q) => q == decimal.Truncate(q) ? "#,##0" : "#,##0.###";

        private static XLColor StatusColor(string status) => status switch
        {
            "Sent" => XLColor.FromHtml("#1E8E5A"),
            "Approved" => XLColor.FromHtml("#3D5AFE"),
            _ => XLColor.FromHtml("#B26A00")
        };

        private static void Box(IXLRange r)
        {
            r.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            r.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            r.Style.Border.OutsideBorderColor = Line;
            r.Style.Border.InsideBorderColor = Line;
        }

        private static XLCellValue Dash(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

        /// <summary>قالب «رسمی» (انتخاب کاربر ۲۰۲۶-۱۰-۲۴، فونت Tahoma): نوار عنوان، جدول مشخصات، اقلام راه‌راه با جمع، جای امضا؛ آماده‌ی چاپ A4.</summary>
        public static byte[] Build(BranchOrderDto o)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("سفارش " + o.Id.ToString(CultureInfo.InvariantCulture));
            ws.RightToLeft = true;
            ws.ShowGridLines = false;
            ws.Style.Font.FontName = FontName;
            ws.Style.Font.FontSize = 10;
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
            ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
            ws.PageSetup.FitToPages(1, 0);
            ws.PageSetup.Margins.SetLeft(0.4).SetRight(0.4).SetTop(0.5).SetBottom(0.5);
            ws.Column(1).Width = 7; ws.Column(2).Width = 13; ws.Column(3).Width = 40;
            ws.Column(4).Width = 10; ws.Column(5).Width = 11; ws.Column(6).Width = 24;

            var title = ws.Range("A1:F1").Merge();
            title.Value = "درخواست کالا از انبار مرکزی";
            title.Style.Font.SetBold().Font.SetFontSize(15).Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Primary)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            ws.Row(1).Height = 32;
            var sub = ws.Range("A2:F2").Merge();
            sub.Value = "نگین سلامت شمرون — سفارش شعبه";
            sub.Style.Font.SetFontColor(Muted).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

            void Info(int row, string l1, XLCellValue v1, string l2, XLCellValue v2)
            {
                ws.Range(row, 1, row, 2).Merge().Value = l1;
                ws.Cell(row, 3).Value = v1;
                ws.Range(row, 4, row, 5).Merge().Value = l2;
                ws.Cell(row, 6).Value = v2;
                ws.Cell(row, 1).Style.Fill.SetBackgroundColor(Soft).Font.SetBold();
                ws.Cell(row, 4).Style.Fill.SetBackgroundColor(Soft).Font.SetBold();
                ws.Range(row, 1, row, 6).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                ws.Row(row).Height = 20;
            }
            Info(4, "شماره سفارش", o.Id, "شعبه", o.FacilityName);
            Info(5, "تاریخ نیاز", Jalali(o.RequiredDate), "وضعیت", o.StatusTitle);
            Info(6, "شماره سند ERP", Dash(o.ErpReferenceNo ?? ""), "تاریخ ثبت", Dash(JalaliTime(o.CreatedAt)));
            Info(7, "تاریخ تأیید", Dash(JalaliTime(o.ApprovedAt)), "ارسال به ERP", Dash(JalaliTime(o.SentAt)));
            Box(ws.Range("A4:F7"));
            ws.Cell(5, 6).Style.Font.SetBold().Font.SetFontColor(StatusColor(o.Status));

            const int h = 9;
            string[] cols = { "ردیف", "کد کالا", "نام کالا", "واحد", "مقدار", "توضیحات" };
            for (var i = 0; i < cols.Length; i++) ws.Cell(h, i + 1).Value = cols[i];
            ws.Range(h, 1, h, 6).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Primary)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            ws.Row(h).Height = 22;

            var r = h + 1;
            var n = 1;
            foreach (var l in o.Lines)
            {
                ws.Cell(r, 1).Value = n;
                ws.Cell(r, 2).Value = l.ItemId;
                ws.Cell(r, 3).Value = l.ItemName.Trim();
                ws.Cell(r, 4).Value = l.UnitTitle;
                ws.Cell(r, 5).Value = l.Qty;
                ws.Cell(r, 5).Style.NumberFormat.Format = QtyFormat(l.Qty);
                if (n % 2 == 0) ws.Range(r, 1, r, 6).Style.Fill.SetBackgroundColor(Zebra);
                ws.Range(r, 1, r, 2).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                ws.Range(r, 4, r, 5).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                ws.Row(r).Height = 19;
                r++; n++;
            }
            ws.Range(r, 1, r, 4).Merge().Value = "جمع (" + o.Lines.Count.ToString(CultureInfo.InvariantCulture) + " قلم)";
            ws.Cell(r, 5).Value = o.TotalQty;
            ws.Cell(r, 5).Style.NumberFormat.Format = QtyFormat(o.TotalQty);
            ws.Range(r, 1, r, 6).Style.Font.SetBold().Fill.SetBackgroundColor(Soft).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            Box(ws.Range(h, 1, r, 6));

            var sig = r + 3;
            ws.Range(sig, 1, sig, 3).Merge().Value = "تحویل‌دهنده (انبار مرکزی): ............................";
            ws.Range(sig, 4, sig, 6).Merge().Value = "تحویل‌گیرنده (شعبه): ............................";
            ws.Range(sig, 1, sig, 6).Style.Font.SetFontColor(Muted);
            ws.PageSetup.PrintAreas.Add(1, 1, sig, 6);

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
