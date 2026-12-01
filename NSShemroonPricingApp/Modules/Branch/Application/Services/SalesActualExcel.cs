using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// خروجی اکسل «فروش واقعی روز» (پلن plan-ns-shemroon-branch-sales-actual-table-tools، ۲۰۲۶-۱۱-۲۳): همه‌ی ردیف‌های روز
    /// (نه فقط فیلترشده‌ها) با کد ERP و کد سپیدز و جمع قیمت کل. RTL فارسی؛ فقط از داده‌ی ذخیره‌شده، بدون تماس ERP/سپیدز.
    /// </summary>
    public static class SalesActualExcel
    {
        public const string SheetName = "فروش واقعی";
        public const string TotalLabel = "جمع";

        public static readonly string[] Headers = { "کالا", "کد ERP", "کد سپیدز", "واحد", "تعداد فروش", "قیمت واحد", "قیمت کل" };

        public static string FileName(DateOnly date) => "sales-actual-" + date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".xlsx";

        public static byte[] Build(IReadOnlyList<SalesActualItemDto> rows, DateOnly date)
        {
            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add(SheetName);
            sheet.RightToLeft = true;
            sheet.Cell(1, 1).Value = "فروش واقعی روز " + BranchOrderExcel.Jalali(date);
            sheet.Cell(1, 1).Style.Font.Bold = true;

            const int head = 3;
            for (var i = 0; i < Headers.Length; i++) sheet.Cell(head, i + 1).Value = Headers[i];
            sheet.Row(head).Style.Font.Bold = true;

            var row = head + 1;
            decimal total = 0m;
            foreach (var r in rows)
            {
                var lineTotal = r.QtySold * r.Price;
                total += lineTotal;
                sheet.Cell(row, 1).Value = r.ItemName;
                // کدها متن‌اند (صفر ابتدایی یا چند کد با «، » نباید عدد شوند)
                sheet.Cell(row, 2).Value = r.ErpCode ?? string.Empty;
                sheet.Cell(row, 3).Value = r.SepidzCodes ?? string.Empty;
                sheet.Cell(row, 4).Value = r.UnitTitle ?? string.Empty;
                sheet.Cell(row, 5).Value = r.QtySold;
                sheet.Cell(row, 6).Value = r.Price;
                sheet.Cell(row, 7).Value = lineTotal;
                row++;
            }
            sheet.Cell(row, 1).Value = TotalLabel + " (" + rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " کالا)";
            sheet.Cell(row, 7).Value = total;
            sheet.Row(row).Style.Font.Bold = true;
            sheet.Range(head + 1, 6, row, 7).Style.NumberFormat.Format = "#,##0";   // ریال
            sheet.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
