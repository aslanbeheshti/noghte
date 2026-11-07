using System.Globalization;
using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>سبک مشترک اکسل‌های مدل دوم: Tahoma، راست‌به‌چپ، رنگ فیروزه‌ای (جدا از بنفش مدل اول).</summary>
    internal static class Model2XlStyle
    {
        public const string Font = "Tahoma";
        public const string Num = "#,##0;(#,##0);\"-\"";
        public const string Qty = "#,##0.###;(#,##0.###);\"-\"";
        public const string Pct = "0.00%;(0.00%);\"-\"";
        /// <summary>اختلاف به واحد درصد (مدل دوم − مدل اول)، نه درصدِ درصد</summary>
        public const string Delta = "+0.00\" واحد\";-0.00\" واحد\";0.00\" واحد\"";
        public static readonly XLColor Head = XLColor.FromHtml("#0F766E");
        public static readonly XLColor Soft = XLColor.FromHtml("#E6F6F4");
        public static readonly XLColor Key = XLColor.FromHtml("#FFF2CC");
        public static readonly XLColor Line = XLColor.FromHtml("#B7DED9");
        public static readonly XLColor Input = XLColor.FromHtml("#0000FF");
        public static readonly XLColor TitleInk = XLColor.FromHtml("#115E59");

        public static IXLWorksheet Sheet(XLWorkbook wb, string name)
        {
            var ws = wb.Worksheets.Add(name);
            ws.RightToLeft = true;
            ws.Style.Font.FontName = Font;
            ws.Style.Font.FontSize = 10;
            ws.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            return ws;
        }

        public static void HeadCell(IXLCell c, string text)
        {
            c.Value = text;
            c.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Head)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText(true);
        }

        public static void Box(IXLRange r)
        {
            r.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; r.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            r.Style.Border.OutsideBorderColor = Line; r.Style.Border.InsideBorderColor = Line;
        }

        public static IXLCell In(IXLCell c, decimal v, string fmt) { c.Value = v; c.Style.Font.SetFontColor(Input).NumberFormat.Format = fmt; return c; }
        /// <summary>مقدار مشتق (از محاسبه‌ی سرویس، نه ورودی کاربر): مشکی</summary>
        public static IXLCell Val(IXLCell c, decimal v, string fmt) { c.Value = v; c.Style.NumberFormat.Format = fmt; return c; }
        public static IXLCell Fx(IXLCell c, string f, string? fmt) { c.FormulaA1 = f; if (fmt != null) c.Style.NumberFormat.Format = fmt; return c; }
        public static string Jal(string iso) => TehranTime.ToJalali(DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// اکسل تب «فودکاست ٪ — مدل دوم»: «فودکاست مدل دوم» (غذاها با مقایسه‌ی مدل اول؛ فودکاست، بهای واحد، اختلاف و جمع‌ها فرمول زنده)،
    /// «برند و منو» و «مشخصات».
    /// </summary>
    public static class HifoModel2Excel
    {
        public const string DishSheet = "فودکاست مدل دوم";
        public const string BrandSheet = "برند و منو";
        public const string SpecSheet = "مشخصات";

        public static string FileName(Model2Result r) => "hifo-food-cost-model2-" + r.From + "-" + r.To + "-eval-" + r.EvalDate + ".xlsx";

        public static byte[] Build(Model2Result r, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            using var wb = new XLWorkbook();

            // ---------- غذاها ----------
            var ws = Model2XlStyle.Sheet(wb, DishSheet);
            string[] heads =
            {
                "کد", "غذا", "واحد", "مقدار", "فروش خالص (" + currency + ")", "تعداد پوشش‌دار", "فروش خالص پوشش‌دار (" + currency + ")",
                "بهای کل مدل دوم (" + currency + ")", "میانگین قیمت فروش (" + currency + ")", "بهای واحد مدل دوم (" + currency + ")",
                "فودکاست ٪ مدل دوم", "فودکاست ٪ مدل اول", "اختلاف (مدل دوم − مدل اول، واحد درصد)", "بها در جمع", "فروش در جمع", "تاریخ BOMها", "ناقص", "علت / هشدار"
            };
            for (var c = 0; c < heads.Length; c++) Model2XlStyle.HeadCell(ws.Cell(1, c + 1), heads[c]);
            ws.Row(1).Height = 42;
            var row = 2;
            foreach (var d in r.Dishes)
            {
                ws.Cell(row, 1).Value = d.Code;
                ws.Cell(row, 2).Value = d.Title;
                ws.Cell(row, 3).Value = d.Unit;
                Model2XlStyle.In(ws.Cell(row, 4), d.Quantity, Model2XlStyle.Qty);
                Model2XlStyle.In(ws.Cell(row, 5), d.NetSales / div, Model2XlStyle.Num);
                Model2XlStyle.Val(ws.Cell(row, 6), d.CoveredQuantity, Model2XlStyle.Qty);
                Model2XlStyle.Val(ws.Cell(row, 7), d.CoveredNet / div, Model2XlStyle.Num);
                Model2XlStyle.Val(ws.Cell(row, 8), d.CostTotal / div, Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(row, 9), $"IF(AND(D{row}>0,E{row}>0),E{row}/D{row},\"\")", Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(row, 10), $"IF(F{row}>0,H{row}/F{row},\"\")", Model2XlStyle.Num);
                // همان شرط‌های تب فودکاست: مقدار و فروش کل > ۰ و مقدار و فروش پوشش‌دار > ۰
                Model2XlStyle.Fx(ws.Cell(row, 11), $"IF(AND(D{row}>0,E{row}>0,F{row}>0,G{row}>0),H{row}/G{row},\"\")", Model2XlStyle.Pct);
                if (d.Model1FoodCostPct != null) Model2XlStyle.Val(ws.Cell(row, 12), d.Model1FoodCostPct.Value / 100m, Model2XlStyle.Pct);
                Model2XlStyle.Fx(ws.Cell(row, 13), $"IF(AND(K{row}<>\"\",L{row}<>\"\"),(K{row}-L{row})*100,\"\")", Model2XlStyle.Delta);
                Model2XlStyle.Fx(ws.Cell(row, 14), $"IF(K{row}<>\"\",H{row},0)", Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(row, 15), $"IF(K{row}<>\"\",G{row},0)", Model2XlStyle.Num);
                ws.Cell(row, 16).Value = string.Join("، ", d.BomDates.Select(Model2XlStyle.Jal));
                ws.Cell(row, 17).Value = d.Incomplete ? "ناقص" : "";
                ws.Cell(row, 18).Value = string.Join(" | ", new[] { d.Reason, d.Model1Reason == null ? null : "مدل اول: " + d.Model1Reason }.Concat(d.Warnings).Where(x => !string.IsNullOrEmpty(x)));
                row++;
            }
            var first = 2;
            var last = Math.Max(row - 1, 2);
            if (r.Dishes.Count == 0) { ws.Cell(2, 1).Value = "بدون داده"; row = 3; }
            var tr = row;
            ws.Cell(tr, 2).Value = "جمع کل";
            foreach (var col in new[] { "D", "E", "F", "G", "H", "N", "O" })
                Model2XlStyle.Fx(ws.Cell($"{col}{tr}"), $"SUM({col}{first}:{col}{last})", col is "D" or "F" ? Model2XlStyle.Qty : Model2XlStyle.Num);
            // فودکاست کل = Σ بهای غذاهای دارای فودکاست ÷ Σ فروش پوشش‌دار همان‌ها (همان جمع تب)
            Model2XlStyle.Fx(ws.Cell(tr, 11), $"IF(O{tr}>0,N{tr}/O{tr},\"\")", Model2XlStyle.Pct);
            if (r.Model1TotalFoodCostPct != null) Model2XlStyle.Val(ws.Cell(tr, 12), r.Model1TotalFoodCostPct.Value / 100m, Model2XlStyle.Pct);
            Model2XlStyle.Fx(ws.Cell(tr, 13), $"IF(AND(K{tr}<>\"\",L{tr}<>\"\"),(K{tr}-L{tr})*100,\"\")", Model2XlStyle.Delta);
            ws.Range(tr, 1, tr, heads.Length).Style.Font.SetBold().Fill.SetBackgroundColor(Model2XlStyle.Soft);
            Model2XlStyle.Box(ws.Range(1, 1, tr, heads.Length));
            var widths = new double[] { 12, 30, 10, 12, 18, 12, 18, 18, 16, 16, 12, 12, 14, 14, 14, 22, 8, 60 };
            for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
            ws.Column(18).Style.Alignment.WrapText = true;
            ws.SheetView.FreezeRows(1);

            // ---------- برند و منو ----------
            var bs = Model2XlStyle.Sheet(wb, BrandSheet);
            string[] bh = { "برند", "منو", "وضعیت", "فروش خالص (" + currency + ")", "فروش خالص پوشش‌دار (" + currency + ")", "بهای مدل دوم (" + currency + ")", "فودکاست ٪ مدل دوم", "غذاها", "بدون فودکاست" };
            for (var c = 0; c < bh.Length; c++) Model2XlStyle.HeadCell(bs.Cell(1, c + 1), bh[c]);
            var br = 2;
            void Group(string brand, string menu, BrandMenuGroup g, bool bold)
            {
                bs.Cell(br, 1).Value = brand;
                bs.Cell(br, 2).Value = menu;
                bs.Cell(br, 3).Value = g.IsActive ? "فعال" : "غیرفعال";
                Model2XlStyle.Val(bs.Cell(br, 4), g.NetSales / div, Model2XlStyle.Num);
                Model2XlStyle.Val(bs.Cell(br, 5), g.CoveredNet / div, Model2XlStyle.Num);
                Model2XlStyle.Val(bs.Cell(br, 6), g.HifoCostTotal / div, Model2XlStyle.Num);
                Model2XlStyle.Fx(bs.Cell(br, 7), $"IF(E{br}>0,F{br}/E{br},\"\")", Model2XlStyle.Pct);
                bs.Cell(br, 8).Value = g.DishCount;
                bs.Cell(br, 9).Value = g.DishesWithoutFc;
                if (bold) bs.Range(br, 1, br, bh.Length).Style.Font.SetBold();
                br++;
            }
            var bm = r.BrandMenu;
            if (bm != null)
            {
                // ردیف‌های سطح برند (و «تخصیص‌نشده») — جمع کل = SUM همین‌ها (منوها زیرمجموعه‌ی برندند)
                var top = new List<int>();
                foreach (var b in bm.Brands)
                {
                    top.Add(br);
                    Group(b.Title, "", b, true);
                    foreach (var m in b.Menus ?? new List<BrandMenuGroup>()) Group(b.Title, m.Title, m, false);
                }
                top.Add(br);
                Group(bm.Unassigned.Title, "", bm.Unassigned, true);
                bs.Cell(br, 1).Value = "جمع کل";
                foreach (var col in new[] { "D", "E", "F" })
                    Model2XlStyle.Fx(bs.Cell($"{col}{br}"), "SUM(" + string.Join(",", top.Select(x => col + x)) + ")", Model2XlStyle.Num);
                Model2XlStyle.Fx(bs.Cell(br, 7), $"IF(E{br}>0,F{br}/E{br},\"\")", Model2XlStyle.Pct);
                bs.Cell(br, 8).Value = bm.TotalDishCount;
                bs.Cell(br, 9).Value = bm.TotalDishesWithoutFc;
                bs.Range(br, 1, br, bh.Length).Style.Font.SetBold().Fill.SetBackgroundColor(Model2XlStyle.Soft);
                br++;
            }
            else { bs.Cell(2, 1).Value = "گزارش برند و منو در دسترس نیست"; br = 3; }
            Model2XlStyle.Box(bs.Range(1, 1, br - 1, bh.Length));
            var bw = new double[] { 26, 26, 10, 18, 20, 18, 14, 8, 12 };
            for (var i = 0; i < bw.Length; i++) bs.Column(i + 1).Width = bw[i];
            bs.SheetView.FreezeRows(1);

            // ---------- مشخصات ----------
            var spec = Model2XlStyle.Sheet(wb, SpecSheet);
            var info = new (string, string)[]
            {
                ("بازه", Model2XlStyle.Jal(r.From) + " تا " + Model2XlStyle.Jal(r.To)),
                ("تاریخ ارزیابی (قیمت‌ها)", Model2XlStyle.Jal(r.EvalDate) + " — اجرای HIFO ذخیره‌شده‌ی همان روز (#" + r.RunId + ")"),
                ("شعبه", r.BranchTitle),
                ("روش", "بهای هر روز فروش = BOM معتبر همان روز × قیمت HIFO مواد اولیه از اجرای روز ارزیابی (بدون بازگشت به اجرای قدیمی‌تر)"),
                ("فودکاست ٪", "Σ بهای روزها ÷ Σ فروش خالص همان روزها × ۱۰۰ (وزنی با فروش؛ روز بدون BOM یا بی‌قیمت بیرون)"),
                ("مدل اول", "تب «فودکاست ٪ (سپیدز)»: برای هر روز، آخرین اجرای HIFO ذخیره‌شده در همان روز یا قبل از آن"),
                ("فروش خالص", "همان تب فودکاست: TotalPrice − TotalDiscount سپیدز، همان اتصال‌ها و فیلتر شعبه"),
                ("فودکاست ٪ کل مدل دوم", r.TotalFoodCostPct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"),
                ("فودکاست ٪ کل مدل اول", r.Model1TotalFoodCostPct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"),
                ("اختلاف کل (واحد درصد)", r.DeltaPct?.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) ?? "—"),
                ("اختلاف روی غذاهای مشترک", (r.ComparableDelta?.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) ?? "—") + " واحد — مدل دوم " +
                    (r.ComparableModel2Pct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—") + "٪، مدل اول " + (r.ComparableModel1Pct?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—") +
                    "٪ روی " + r.ComparableDishCount + " غذای دارای فودکاست در هر دو مدل"),
                ("پوشش", r.Dishes.Sum(d => d.CoveredDays) + " از " + r.Dishes.Sum(d => d.SalesDays) + " غذا×روز فروش؛ " +
                    r.Dishes.Count(d => d.FoodCostPct != null) + " از " + r.Dishes.Count + " غذا دارای فودکاست مدل دوم"),
                ("فروش خالص متصل / اتصال‌نشده (" + currency + ")", (r.LinkedNetSales / div).ToString("#,0", CultureInfo.InvariantCulture) + " / " + (r.UnlinkedNetSales / div).ToString("#,0", CultureInfo.InvariantCulture)),
                ("روزهای بدون BOM در ERP", r.DaysWithoutBoms.Count == 0 ? "—" : string.Join("، ", r.DaysWithoutBoms.Select(Model2XlStyle.Jal))),
                ("محاسبه‌شده در / توسط", TehranTime.ToJalali(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(r.ComputedAt, DateTimeKind.Utc), TehranTime.Zone))) + " " +
                    TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(r.ComputedAt, DateTimeKind.Utc), TehranTime.Zone).ToString("HH:mm", CultureInfo.InvariantCulture) + " — " + r.ComputedBy),
                ("روزهای فروش / مجموعه‌های BOM", r.SaleDays + " / " + r.BomGroups),
                ("روزهای دریافت‌نشده", r.MissingDays.Count == 0 ? "—" : string.Join("، ", r.MissingDays.Select(Model2XlStyle.Jal))),
                ("هشدارها", r.Warnings.Count == 0 ? "—" : string.Join(" | ", r.Warnings)),
                ("واحد پول", currency)
            };
            for (var i = 0; i < info.Length; i++) { spec.Cell(i + 1, 1).Value = info[i].Item1; spec.Cell(i + 1, 2).Value = info[i].Item2; }
            spec.Column(1).Style.Font.Bold = true;
            spec.Column(1).Width = 30;
            spec.Column(2).Width = 110;

            wb.FullCalculationOnLoad = true;
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }

    /// <summary>
    /// اکسل «جزئیات محاسبه»ی مدل دوم یک غذا (چیدمان «محاسبات مدل دوم» کارپوشه‌ی کاربر): جدول مجموعه‌های قیمت
    /// (BOM روز فروش × HIFO روز ارزیابی)، روز به روز با جمع، محاسبه‌ی دوره با مقایسه‌ی مدل اول، و نکته‌ها.
    /// ورودی‌ها آبی‌اند؛ بهای واحد هر روز با INDEX/MATCH از جدول مجموعه‌ها و همه‌ی خانه‌های مشتق فرمول زنده‌اند.
    /// </summary>
    public static class HifoModel2DishExcel
    {
        public const string SheetName = "مدل دوم";
        public const string FoodCostLabel = "فودکاست ٪ دوره (مدل دوم) = بهای کل ÷ فروش خالص همان روزها";
        public const string DeltaLabel = "اختلاف = مدل دوم − مدل اول (واحد درصد)";

        public static string FileName(Model2Breakdown b) => "hifo-food-cost-model2-" + (string.IsNullOrWhiteSpace(b.Code) ? b.PfaId.ToString(CultureInfo.InvariantCulture) : b.Code) +
                                                            "-" + b.From + "-" + b.To + "-eval-" + b.EvalDate + ".xlsx";

        public static byte[] Build(Model2Breakdown b, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var ws = Model2XlStyle.Sheet(wb, SheetName);
            ws.Style.Alignment.WrapText = true;
            const int last = 13; // A..M
            var J = (Func<string, string>)Model2XlStyle.Jal;

            var t = ws.Range(1, 1, 1, last).Merge();
            t.Value = "فودکاست ٪ " + b.Title + " (" + b.Code + ") — " + J(b.From) + " تا " + J(b.To) + " — " + b.BranchTitle + " — مدل دوم: HIFO " + J(b.EvalDate) + " × BOM روز فروش";
            t.Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(Model2XlStyle.TitleInk).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
            ws.Row(1).Height = 26;
            var s2 = ws.Range(2, 1, 2, last).Merge();
            s2.Value = "اعداد آبی ورودی‌اند و قابل تغییر؛ بقیه‌ی خانه‌ها فرمول‌اند. مبالغ به " + currency + "؛ واحد غذا: " + (string.IsNullOrWhiteSpace(b.Unit) ? "—" : b.Unit) + ".";
            s2.Style.Font.SetFontSize(9).Font.SetFontColor(XLColor.FromHtml("#666666")).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);

            // ۱) مجموعه‌های قیمت
            ws.Cell(4, 1).Value = "بهای هر واحد: BOM روز فروش × قیمت HIFO روز ارزیابی " + J(b.EvalDate);
            ws.Range(4, 1, 4, 9).Merge().Style.Font.SetBold();
            Model2XlStyle.HeadCell(ws.Cell(5, 1), "BOM روز فروش");
            Model2XlStyle.HeadCell(ws.Cell(5, 2), "بهای هر واحد (HIFO " + J(b.EvalDate) + ")");
            Model2XlStyle.HeadCell(ws.Cell(5, 3), "روزهای فروش");
            Model2XlStyle.HeadCell(ws.Cell(5, 4), "ناقص");
            ws.Row(5).Height = 32;
            var setFirst = 6;
            var setLast = setFirst + Math.Max(b.PriceSets.Count, 1) - 1;
            var hr = setLast + 3;
            var first = hr + 1;
            var lastRow = first + Math.Max(b.Days.Count, 1) - 1;
            var keys = $"$A${setFirst}:$A${setLast}";
            var costs = $"$B${setFirst}:$B${setLast}";
            var rr = setFirst;
            if (b.PriceSets.Count == 0) { ws.Cell(rr, 1).Value = "—"; ws.Cell(rr, 2).Value = "هیچ روزی بها نگرفت"; rr++; }
            foreach (var ps in b.PriceSets)
            {
                ws.Cell(rr, 1).Value = ps.Key;
                if (ps.UnitCost != null) Model2XlStyle.In(ws.Cell(rr, 2), ps.UnitCost.Value / div, Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(rr, 3), $"COUNTIF($J${first}:$J${lastRow},A{rr})", "0");
                ws.Cell(rr, 4).Value = ps.Incomplete ? "ناقص" : "";
                rr++;
            }
            Model2XlStyle.Box(ws.Range(5, 1, setLast, 4));

            // ۲) روز به روز
            string[] heads =
            {
                "روز", "تعداد فروش", "فروش خالص", "قیمت فروش واحد\n= فروش ÷ تعداد", "بهای واحد مدل دوم\n(HIFO " + J(b.EvalDate) + ")", "پوشش‌دار؟",
                "بهای روز\n= تعداد × بها", "فروش پوشش‌دار", "فودکاست ٪ روز", "BOM روز فروش\n(کلید جدول بالا)", "تاریخ اعمال BOM", "مدل اول: بهای واحد\n(اجرای همان روز)", "علت بی‌پوششی / ناقص"
            };
            for (var j = 0; j < heads.Length; j++) Model2XlStyle.HeadCell(ws.Cell(hr, j + 1), heads[j]);
            ws.Row(hr).Height = 44;
            var r = first;
            foreach (var d in b.Days)
            {
                ws.Cell(r, 1).Value = J(d.Date);
                Model2XlStyle.In(ws.Cell(r, 2), d.Quantity, Model2XlStyle.Qty);
                Model2XlStyle.In(ws.Cell(r, 3), d.NetSales / div, Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(r, 4), $"IF(B{r}>0,C{r}/B{r},0)", Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(r, 5), $"IFERROR(INDEX({costs},MATCH(J{r},{keys},0)),\"\")", Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(r, 6), $"IF(E{r}=\"\",\"خیر\",\"بله\")", null);
                Model2XlStyle.Fx(ws.Cell(r, 7), $"IF(F{r}=\"بله\",B{r}*E{r},0)", Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(r, 8), $"IF(F{r}=\"بله\",C{r},0)", Model2XlStyle.Num);
                Model2XlStyle.Fx(ws.Cell(r, 9), $"IF(AND(F{r}=\"بله\",C{r}>0),G{r}/C{r},\"\")", Model2XlStyle.Pct);
                if (d.Covered && d.BomKey != null) { ws.Cell(r, 10).Value = d.BomKey; ws.Cell(r, 10).Style.Font.SetFontColor(Model2XlStyle.Input); }
                if (d.BomDate != null) ws.Cell(r, 11).Value = J(d.BomDate) + (d.BomVersion != null ? " (نسخه " + d.BomVersion + ")" : "");
                if (d.Model1UnitCost != null) { ws.Cell(r, 12).Value = d.Model1UnitCost.Value / div; ws.Cell(r, 12).Style.NumberFormat.Format = Model2XlStyle.Num; }
                ws.Cell(r, 13).Value = d.Reason ?? (d.Covered && d.Incomplete ? HifoModel2Service.IncompleteNote : d.SourceNote ?? "");
                r++;
            }
            if (b.Days.Count == 0) { ws.Cell(r, 1).Value = "بدون فروش"; r++; }
            var tr = r;
            ws.Cell(tr, 1).Value = "جمع";
            Model2XlStyle.Fx(ws.Cell(tr, 2), $"SUM(B{first}:B{lastRow})", Model2XlStyle.Qty);
            Model2XlStyle.Fx(ws.Cell(tr, 3), $"SUM(C{first}:C{lastRow})", Model2XlStyle.Num);
            Model2XlStyle.Fx(ws.Cell(tr, 7), $"SUM(G{first}:G{lastRow})", Model2XlStyle.Num);
            Model2XlStyle.Fx(ws.Cell(tr, 8), $"SUM(H{first}:H{lastRow})", Model2XlStyle.Num);
            ws.Range(tr, 1, tr, last).Style.Font.SetBold().Fill.SetBackgroundColor(Model2XlStyle.Soft);
            Model2XlStyle.Box(ws.Range(hr, 1, tr, last));
            ws.Range(first, 1, tr, 12).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

            // ۳) محاسبه‌ی دوره
            var s = tr + 2;
            ws.Cell(s, 1).Value = "محاسبه‌ی فودکاست ٪ دوره (مدل دوم)";
            ws.Range(s, 1, s, 9).Merge().Style.Font.SetBold();
            var rows = new (string Label, string? Formula, decimal? Value, string? Fmt, bool Key)[]
            {
                ("تعداد فروش روزهای پوشش‌دار", $"SUMIF(F{first}:F{lastRow},\"بله\",B{first}:B{lastRow})", null, Model2XlStyle.Qty, false),
                ("بهای کل = Σ (تعداد × بهای واحد BOM همان روز)", $"G{tr}", null, Model2XlStyle.Num, false),
                ("فروش خالص همان روزها", $"H{tr}", null, Model2XlStyle.Num, false),
                (FoodCostLabel, $"IF(AND(B{tr}>0,C{tr}>0,B{s + 1}>0,B{s + 3}>0),B{s + 2}/B{s + 3},\"\")", null, Model2XlStyle.Pct, true),
                ("بهای میانگین واحد = بهای کل ÷ تعداد پوشش‌دار", $"IF(B{s + 1}>0,B{s + 2}/B{s + 1},\"\")", null, Model2XlStyle.Num, false),
                ("قیمت فروش میانگین روزهای پوشش‌دار", $"IF(AND(B{tr}>0,C{tr}>0,B{s + 1}>0,B{s + 3}>0),B{s + 3}/B{s + 1},\"\")", null, Model2XlStyle.Num, false),
                ("کنترل: بهای میانگین ÷ قیمت میانگین (باید برابر فودکاست دوره باشد)", $"IF(B{s + 4}=\"\",\"\",B{s + 5}/B{s + 6})", null, Model2XlStyle.Pct, false),
                ("میانگین قیمت فروش (همه‌ی روزها)", $"IF(AND(B{tr}>0,C{tr}>0),C{tr}/B{tr},\"\")", null, Model2XlStyle.Num, false),
                ("فودکاست ٪ مدل اول (تب «فودکاست ٪ (سپیدز)»)", null, b.Period.Model1FoodCostPct is decimal m1 ? m1 / 100m : null, Model2XlStyle.Pct, false),
                (DeltaLabel, $"IF(AND(B{s + 4}<>\"\",B{s + 9}<>\"\"),(B{s + 4}-B{s + 9})*100,\"\")", null, Model2XlStyle.Delta, false),
                ("پوشش (روزهای پوشش‌دار از کل روزهای فروش)", $"COUNTIF(F{first}:F{lastRow},\"بله\")&\" از \"&COUNTA(A{first}:A{lastRow})&\" روز\"", null, null, false)
            };
            for (var i = 0; i < rows.Length; i++)
            {
                var row = s + 1 + i;
                ws.Cell(row, 1).Value = i + 1;
                ws.Cell(row, 1).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                if (rows[i].Formula != null) Model2XlStyle.Fx(ws.Cell(row, 2), rows[i].Formula!, rows[i].Fmt);
                else if (rows[i].Value != null) Model2XlStyle.Val(ws.Cell(row, 2), rows[i].Value!.Value, rows[i].Fmt!);
                ws.Cell(row, 2).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                var lab = ws.Range(row, 3, row, 9).Merge();
                lab.Value = rows[i].Label;
                lab.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                if (rows[i].Key)
                {
                    ws.Range(row, 1, row, 9).Style.Fill.SetBackgroundColor(Model2XlStyle.Key).Font.SetBold();
                    ws.Cell(row, 2).Style.Font.SetFontSize(11);
                }
            }
            Model2XlStyle.Box(ws.Range(s + 1, 1, s + rows.Length, 9));

            // ۴) نکته‌ها
            var n = s + rows.Length + 2;
            ws.Cell(n, 1).Value = "نکته‌ها";
            ws.Cell(n, 1).Style.Font.SetBold();
            var notes = b.Notes.Concat(b.Warnings.Where(w => !b.Notes.Contains(w))).ToList();
            if (b.Period.Reason != null) notes.Insert(0, "فودکاست مدل دوم این غذا «—» است: " + b.Period.Reason);
            for (var i = 0; i < notes.Count; i++)
            {
                var nr = ws.Range(n + 1 + i, 1, n + 1 + i, last).Merge();
                nr.Value = "• " + notes[i];
                nr.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                ws.Row(n + 1 + i).Height = 28;
            }

            var widths = new double[] { 16, 18, 20, 18, 20, 11, 18, 18, 14, 22, 18, 18, 34 };
            for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
            ws.SheetView.FreezeRows(hr);
            ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            ws.PageSetup.FitToPages(1, 0);
            wb.FullCalculationOnLoad = true;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
