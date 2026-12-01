using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>اجرای HIFO به‌کاررفته برای روزهای پوشش‌دار یک غذا</summary>
    public sealed class DishBreakdownRun
    {
        /// <summary>yyyy-MM-dd</summary>
        public string RunDate { get; set; } = string.Empty;
        /// <summary>بهای HIFO هر واحد غذا در آن اجرا</summary>
        public decimal? HifoUnitCost { get; set; }
        /// <summary>تعداد روزهای فروش که این اجرا برایشان به کار رفت</summary>
        public int Days { get; set; }
    }

    /// <summary>یک روز فروش غذا (جمع شعب فیلترشده)؛ همان ردیف <see cref="FoodCostDayRow"/> با ستون‌های محاسبه‌شده.</summary>
    public sealed class DishBreakdownDay
    {
        /// <summary>yyyy-MM-dd</summary>
        public string Date { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        /// <summary>قیمت فروش واحد = فروش خالص ÷ تعداد</summary>
        public decimal? UnitPrice { get; set; }
        /// <summary>بهای HIFO هر واحد = بهای روز ÷ تعداد پوشش‌دار</summary>
        public decimal? HifoUnitCost { get; set; }
        public bool Covered { get; set; }
        public bool Incomplete { get; set; }
        /// <summary>yyyy-MM-dd اجرای HIFO به‌کاررفته</summary>
        public string? HifoRunDate { get; set; }
        /// <summary>بهای روز = Σ تعداد × HIFO (فقط پوشش‌دار)</summary>
        public decimal DayCost { get; set; }
        /// <summary>فروش خالص پوشش‌دار</summary>
        public decimal CoveredNet { get; set; }
        public decimal CoveredQuantity { get; set; }
        /// <summary>فودکاست ٪ روز (۲ رقم اعشار)</summary>
        public decimal? FoodCostPct { get; set; }
        /// <summary>علت بی‌پوششی، همان متن تب فودکاست</summary>
        public string? Reason { get; set; }
    }

    /// <summary>محاسبه‌ی دوره (همان چهار بخش نمونه‌ی اکسل ۱۰ روزه)</summary>
    public sealed class DishBreakdownPeriod
    {
        public decimal Quantity { get; set; }
        public decimal NetSales { get; set; }
        public decimal CoveredQuantity { get; set; }
        /// <summary>بهای کل = Σ (تعداد × HIFO همان روز)</summary>
        public decimal HifoCostTotal { get; set; }
        /// <summary>فروش خالص همان روزهای پوشش‌دار</summary>
        public decimal CoveredNet { get; set; }
        /// <summary>فودکاست ٪ دوره = همان فودکاست ردیف غذا در تب فودکاست</summary>
        public decimal? FoodCostPct { get; set; }
        /// <summary>بهای HIFO میانگین واحد = بهای کل ÷ تعداد پوشش‌دار (= ستون HIFO تب فودکاست)</summary>
        public decimal? AvgHifoCost { get; set; }
        /// <summary>قیمت فروش میانگین روزهای پوشش‌دار</summary>
        public decimal? AvgCoveredPrice { get; set; }
        /// <summary>کنترل: بهای میانگین ÷ قیمت میانگین × ۱۰۰ (برابر فودکاست دوره)</summary>
        public decimal? ControlPct { get; set; }
        /// <summary>«میانگین قیمت فروش» تب فودکاست (همه‌ی روزها)</summary>
        public decimal? AvgPriceAllDays { get; set; }
        /// <summary>برای مقایسه: میانگین ساده‌ی درصدهای روزانه (در برنامه استفاده نمی‌شود)</summary>
        public decimal? SimpleAvgPct { get; set; }
        public int CoveredDays { get; set; }
        public int SalesDays { get; set; }
        /// <summary>«۹ از ۱۰ روز»</summary>
        public string CoverageText { get; set; } = string.Empty;
        public bool Incomplete { get; set; }
        /// <summary>علت «—» همان ردیف تب فودکاست</summary>
        public string? Reason { get; set; }
    }

    public sealed class DishBreakdown
    {
        public int PfaId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public int? BranchId { get; set; }
        /// <summary>عنوان شعبه؛ «همه‌ی شعب» برای بدون فیلتر</summary>
        public string BranchTitle { get; set; } = string.Empty;
        public List<string> SepidzItems { get; set; } = new();
        public List<DishBreakdownRun> Runs { get; set; } = new();
        public List<DishBreakdownDay> Days { get; set; } = new();
        public DishBreakdownPeriod Period { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public List<string> Notes { get; set; } = new();
    }

    public interface IHifoDishBreakdownService
    {
        /// <summary>جزئیات محاسبه‌ی فودکاست یک غذا؛ NotFound = غذا در این بازه/شعبه فروشی ندارد.</summary>
        Task<(DishBreakdown? Result, string? Error, bool NotFound)> GetDishBreakdownAsync(FoodCostQuery q, int pfaId, CancellationToken ct = default);
    }

    /// <summary>
    /// «جزئیات محاسبه»ی یک غذا در تب «فودکاست ٪ (سپیدز)»: همان داده‌ی <see cref="IHifoFoodCostService.GetDailyAsync"/>
    /// (یک منبع محاسبه)؛ فقط بازچینی ردیف‌های روزانه و جمع آن‌ها. فودکاست ٪، علت و هشدارها مستقیم از ردیف غذای همان گزارش.
    /// </summary>
    public sealed class HifoDishBreakdownService : IHifoDishBreakdownService
    {
        public const string NotFoundMessage = "این غذا در این بازه و شعبه فروشی ندارد.";
        public const string AllBranches = "همه‌ی شعب";
        /// <summary>همان متن هشدار «ناقص» تب فودکاست</summary>
        public const string IncompleteNote = "HIFO ناقص: برخی اجزای BOM قیمت ندارند.";

        private readonly AppDbContext _db;
        private readonly IHifoFoodCostService _fc;

        public HifoDishBreakdownService(AppDbContext db, IHifoFoodCostService fc)
        {
            _db = db;
            _fc = fc;
        }

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        private static string Jal(string iso) => TehranTime.ToJalali(DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture));

        internal static string FaDigits(string s)
        {
            var c = s.ToCharArray();
            for (var i = 0; i < c.Length; i++) if (c[i] >= '0' && c[i] <= '9') c[i] = (char)('۰' + (c[i] - '0'));
            return new string(c);
        }

        public async Task<(DishBreakdown? Result, string? Error, bool NotFound)> GetDishBreakdownAsync(FoodCostQuery q, int pfaId, CancellationToken ct = default)
        {
            var (r, days, err) = await _fc.GetDailyAsync(q, ct);
            if (r == null || days == null) return (null, err, false);
            var line = r.Dishes.FirstOrDefault(d => d.PfaId == pfaId);
            if (line == null) return (null, NotFoundMessage, true);

            var branchTitle = q.BranchId == null ? AllBranches
                : r.BranchOptions.FirstOrDefault(o => o.Id == q.BranchId)?.Title
                  ?? await _db.Branches.AsNoTracking().Where(b => b.Id == q.BranchId).Select(b => b.Title).FirstOrDefaultAsync(ct)
                  ?? "#" + q.BranchId;

            var b = new DishBreakdown
            {
                PfaId = pfaId, Code = line.Code, Title = line.Title, Unit = line.Unit,
                From = r.From, To = r.To, BranchId = q.BranchId, BranchTitle = branchTitle,
                SepidzItems = line.SepidzItems.ToList(), Warnings = line.Warnings.ToList()
            };

            var mine = days.Where(d => d.PfaId == pfaId).OrderBy(d => d.Day).ToList();
            var p = b.Period;
            var dailyPcts = new List<decimal>();
            foreach (var d in mine)
            {
                var day = new DishBreakdownDay
                {
                    Date = Iso(d.Day),
                    Quantity = d.Quantity,
                    NetSales = d.NetSales,
                    UnitPrice = d.Quantity > 0 ? R2(d.NetSales / d.Quantity) : null,
                    Covered = d.Covered,
                    Incomplete = d.Incomplete,
                    HifoRunDate = d.HifoRunDate == null ? null : Iso(d.HifoRunDate.Value),
                    DayCost = d.HifoCostTotal,
                    CoveredNet = d.CoveredNet,
                    CoveredQuantity = d.CoveredQuantity,
                    Reason = d.Covered ? null : d.UncoveredReason
                };
                if (d.Covered)
                {
                    // HIFO یک روز برای همه‌ی ردیف‌های آن روز یکی است → بهای روز ÷ تعداد پوشش‌دار همان HIFO است
                    day.HifoUnitCost = d.CoveredQuantity != 0 ? d.HifoCostTotal / d.CoveredQuantity : null;
                    if (d.CoveredNet > 0)
                    {
                        var pct = d.HifoCostTotal / d.CoveredNet * 100m;
                        dailyPcts.Add(pct);
                        day.FoodCostPct = R2(pct);
                    }
                }
                b.Days.Add(day);

                p.Quantity += d.Quantity;
                p.NetSales += d.NetSales;
                p.CoveredQuantity += d.CoveredQuantity;
                p.HifoCostTotal += d.HifoCostTotal;
                p.CoveredNet += d.CoveredNet;
                if (d.Covered) p.CoveredDays++;
            }
            p.SalesDays = mine.Count;

            // HIFO میانگین و قیمت میانگین بدون گرد کردن میانی؛ کنترل باید برابر فودکاست دوره شود
            // همان شرط‌های Acc.ToLine: مقدار و فروش خالص کل > ۰، و مقدار و فروش خالص پوشش‌دار > ۰
            var totalsOk = p.Quantity > 0 && p.NetSales > 0;
            decimal? avgHifo = p.CoveredQuantity > 0 ? p.HifoCostTotal / p.CoveredQuantity : null;
            decimal? avgCovPrice = totalsOk && p.CoveredQuantity > 0 && p.CoveredNet > 0 ? p.CoveredNet / p.CoveredQuantity : null;
            p.AvgHifoCost = avgHifo == null ? null : R2(avgHifo.Value);
            p.AvgCoveredPrice = avgCovPrice == null ? null : R2(avgCovPrice.Value);
            // کنترل فقط وقتی ردیف فودکاست عدد دارد
            p.ControlPct = line.FoodCostPct != null && avgHifo != null && avgCovPrice is > 0 ? R2(avgHifo.Value / avgCovPrice.Value * 100m) : null;
            p.AvgPriceAllDays = p.Quantity > 0 && p.NetSales > 0 ? R2(p.NetSales / p.Quantity) : null;
            p.SimpleAvgPct = dailyPcts.Count > 0 ? R2(dailyPcts.Average()) : null;
            p.HifoCostTotal = R2(p.HifoCostTotal);
            p.NetSales = R2(p.NetSales);
            p.CoveredNet = R2(p.CoveredNet);
            p.CoverageText = FaDigits(p.CoveredDays.ToString(CultureInfo.InvariantCulture) + " از " + p.SalesDays.ToString(CultureInfo.InvariantCulture) + " روز");
            // فودکاست ٪ و علت، عیناً همان ردیف غذا در تب فودکاست
            p.FoodCostPct = line.FoodCostPct;
            p.Reason = line.Reason;
            p.Incomplete = line.Incomplete;

            foreach (var g in b.Days.Where(d => d.Covered && d.HifoRunDate != null).GroupBy(d => d.HifoRunDate!).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var run = new DishBreakdownRun { RunDate = g.Key, HifoUnitCost = g.Select(d => d.HifoUnitCost).FirstOrDefault(x => x != null), Days = g.Count() };
                b.Runs.Add(run);
                // روز پوشش‌دار با تعداد صفر: HIFO همان اجرا، نه صفر
                foreach (var d in g) d.HifoUnitCost ??= run.HifoUnitCost;
            }

            b.Notes = Notes(b);
            return (b, null, false);
        }

        private static List<string> Notes(DishBreakdown b)
        {
            var notes = new List<string>();
            var unc = b.Days.Where(d => !d.Covered).ToList();
            if (unc.Count > 0)
            {
                var list = string.Join("، ", unc.Take(10).Select(d => Jal(d.Date))) + (unc.Count > 10 ? " و …" : "");
                // شمار روزها و علت را هشدار پوشش ناقص تب فودکاست (Warnings) می‌گوید؛ تکرار نشود
                var fcWarns = b.Warnings.Any(w => w.Contains("بدون HIFO", StringComparison.Ordinal));
                var why = fcWarns ? "" : string.Join("؛ ", unc.Select(d => d.Reason).Where(x => !string.IsNullOrEmpty(x)).Distinct());
                notes.Add("روزهای بدون پوشش HIFO: " + list + (why.Length > 0 ? " (" + why + ")" : "") +
                          "؛ این روزها از بهای کل و از فروش خالص پوشش‌دار بیرون‌اند (در ردیف جمعِ تعداد و فروش خالص هستند).");
            }
            notes.Add("روش وزنی است: روزی که فروش بیشتری دارد وزن بیشتری می‌گیرد، پس نتیجه برابر فودکاست واقعی ریالی است؛ میانگین ساده‌ی درصدهای روزانه فقط برای مقایسه است.");
            notes.Add("فروش خالص = مبلغ کل (قیمت × تعداد) − تخفیف، از گزارش «خلاصه فروش به تفکیک کالا»ی سپیدز؛ مالیات، سرویس و هزینه‌ی ارسال در آن نیست. فاکتورهای ابطالی حذف‌اند.");
            notes.Add("HIFO هر روز از آخرین اجرای HIFO ذخیره‌شده در همان روز یا قبل از آن است.");
            notes.Add(b.BranchId == null ? "فروش هر روز جمع همه‌ی شعب نگاشت‌شده است." : "فقط فروش شعبه‌ی «" + b.BranchTitle + "».");
            if (b.Days.Any(d => d.Covered && d.Incomplete) && !b.Warnings.Contains(IncompleteNote)) notes.Add(IncompleteNote);
            return notes;
        }
    }

    /// <summary>
    /// اکسل «جزئیات محاسبه»ی یک غذا با همان چیدمان نمونه‌ی ۱۰ روزه (HIFO-food-cost-10-day-example.xlsx): اجراها، جدول روزانه با جمع،
    /// محاسبه‌ی دوره و نکته‌ها. ورودی‌ها (آبی) مقدارند و همه‌ی خانه‌های مشتق فرمول زنده‌اند. اجرای هر روز (ستون J) ورودی است و HIFO روز با INDEX/MATCH از جدول اجراها خوانده می‌شود؛ تغییر بهای یک اجرا به همه‌ی روزهایش می‌رسد.
    /// </summary>
    public static class HifoDishBreakdownExcel
    {
        public const string SheetName = "جزئیات محاسبه";
        public const string FoodCostLabel = "فودکاست ٪ دوره = بهای کل ÷ فروش خالص همان روزها";

        private const string Font = "Tahoma";
        private const string Num = "#,##0;(#,##0);\"-\"";
        private const string Qty = "#,##0.###;(#,##0.###);\"-\"";
        private const string Pct = "0.00%;(0.00%);\"-\"";
        private static readonly XLColor Head = XLColor.FromHtml("#3632B8");
        private static readonly XLColor Soft = XLColor.FromHtml("#EEF0FF");
        private static readonly XLColor Key = XLColor.FromHtml("#FFF2CC");
        private static readonly XLColor Line = XLColor.FromHtml("#C9CCE8");
        private static readonly XLColor Input = XLColor.FromHtml("#0000FF");
        private static readonly XLColor TitleInk = XLColor.FromHtml("#23257E");

        private static string Jal(string iso) => TehranTime.ToJalali(DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture));

        public static string FileName(DishBreakdown b) => "hifo-food-cost-" + (string.IsNullOrWhiteSpace(b.Code) ? b.PfaId.ToString(CultureInfo.InvariantCulture) : b.Code) + "-" + b.From + "-" + b.To + ".xlsx";

        public static byte[] Build(DishBreakdown b, string currency)
        {
            var div = ExcelExportService.CurrencyDivisor(currency);
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add(SheetName);
            ws.RightToLeft = true;
            ws.Style.Font.FontName = Font;
            ws.Style.Font.FontSize = 10;
            ws.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Style.Alignment.WrapText = true;
            const int last = 11; // A..K

            void Box(IXLRange r)
            {
                r.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; r.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                r.Style.Border.OutsideBorderColor = Line; r.Style.Border.InsideBorderColor = Line;
            }
            void HeadCell(IXLCell c, string text)
            {
                c.Value = text;
                c.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Head).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            }
            IXLCell In(IXLCell c, decimal v, string fmt) { c.Value = v; c.Style.Font.SetFontColor(Input).NumberFormat.Format = fmt; return c; }
            IXLCell Fx(IXLCell c, string f, string? fmt) { c.FormulaA1 = f; if (fmt != null) c.Style.NumberFormat.Format = fmt; return c; }

            // عنوان
            var t = ws.Range(1, 1, 1, last).Merge();
            t.Value = "فودکاست ٪ " + b.Title + " (" + b.Code + ") — " + Jal(b.From) + " تا " + Jal(b.To) + " — " + b.BranchTitle + " — مدل HIFO";
            t.Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(TitleInk).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
            ws.Row(1).Height = 26;
            var s2 = ws.Range(2, 1, 2, last).Merge();
            s2.Value = "اعداد آبی ورودی‌اند و قابل تغییر؛ بقیه‌ی خانه‌ها فرمول‌اند و خودکار حساب می‌شوند. مبالغ به " + currency + "؛ واحد غذا: " + (string.IsNullOrWhiteSpace(b.Unit) ? "—" : b.Unit) + ".";
            s2.Style.Font.SetFontSize(9).Font.SetFontColor(XLColor.FromHtml("#666666")).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);

            // ۱) اجراهای HIFO
            ws.Cell(4, 1).Value = "اجراهای HIFO به‌کاررفته";
            ws.Cell(4, 1).Style.Font.SetBold();
            HeadCell(ws.Cell(5, 1), "روز اجرا");
            HeadCell(ws.Cell(5, 2), "بهای HIFO هر واحد");
            HeadCell(ws.Cell(5, 3), "روزهای فروش");
            HeadCell(ws.Cell(5, 4), "قاعده");
            var rule = ws.Range(5, 5, 5, 9).Merge();
            rule.Value = "برای هر روز، آخرین اجرای HIFO ذخیره‌شده در همان روز یا قبل از آن؛ روزی که اجرای معتبر ندارد «بدون پوشش» است.";
            rule.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
            Box(ws.Range(5, 4, 5, 9));
            // چیدمان از پیش: جدول روزانه به جدول اجراها و برعکس ارجاع می‌دهد
            var runFirst = 6;
            var runLast = runFirst + Math.Max(b.Runs.Count, 1) - 1;
            var hr = runLast + 3;
            var first = hr + 1;
            var lastRow = first + Math.Max(b.Days.Count, 1) - 1;
            var runDates = $"$A${runFirst}:$A${runLast}";
            var runCosts = $"$B${runFirst}:$B${runLast}";

            var rr = runFirst;
            if (b.Runs.Count == 0) { ws.Cell(rr, 1).Value = "—"; ws.Cell(rr, 2).Value = "اجرای معتبری به کار نرفت"; rr++; }
            foreach (var run in b.Runs)
            {
                // کلید = تاریخ جلالی؛ همان متنی که در ستون «اجرای HIFO» هر روز نوشته می‌شود
                ws.Cell(rr, 1).Value = Jal(run.RunDate);
                if (run.HifoUnitCost != null) In(ws.Cell(rr, 2), run.HifoUnitCost.Value / div, Num);
                Fx(ws.Cell(rr, 3), $"COUNTIF($J${first}:$J${lastRow},A{rr})", "0");
                rr++;
            }
            Box(ws.Range(5, 1, runLast, 3));
            ws.Range(runFirst, 1, runLast, 3).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

            // ۲) جدول روزانه
            string[] heads =
            {
                "روز", "تعداد فروش", "فروش خالص\n(مبلغ − تخفیف)", "قیمت فروش واحد\n= فروش ÷ تعداد", "بهای HIFO\n(اجرای معتبر)", "پوشش‌دار؟",
                "بهای روز\n= تعداد × HIFO", "فروش پوشش‌دار", "فودکاست ٪ روز", "اجرای HIFO\n(کلید جدول اجراها)", "علت بی‌پوششی / ناقص"
            };
            for (var j = 0; j < heads.Length; j++) HeadCell(ws.Cell(hr, j + 1), heads[j]);
            ws.Row(hr).Height = 42;
            var r = first;
            foreach (var d in b.Days)
            {
                ws.Cell(r, 1).Value = Jal(d.Date);
                In(ws.Cell(r, 2), d.Quantity, Qty);
                In(ws.Cell(r, 3), d.NetSales / div, Num);
                Fx(ws.Cell(r, 4), $"IF(B{r}>0,C{r}/B{r},0)", Num);
                // HIFO روز زنده از جدول اجراها (مثل نمونه)؛ ستون J اجرای همان روز است؛ خالی = بدون پوشش
                Fx(ws.Cell(r, 5), $"IFERROR(INDEX({runCosts},MATCH(J{r},{runDates},0)),\"\")", Num);
                Fx(ws.Cell(r, 6), $"IF(E{r}=\"\",\"خیر\",\"بله\")", null);
                Fx(ws.Cell(r, 7), $"IF(F{r}=\"بله\",B{r}*E{r},0)", Num);
                Fx(ws.Cell(r, 8), $"IF(F{r}=\"بله\",C{r},0)", Num);
                Fx(ws.Cell(r, 9), $"IF(AND(F{r}=\"بله\",C{r}>0),G{r}/C{r},\"\")", Pct);
                if (d.Covered && d.HifoRunDate != null) { ws.Cell(r, 10).Value = Jal(d.HifoRunDate); ws.Cell(r, 10).Style.Font.SetFontColor(Input); }
                ws.Cell(r, 11).Value = d.Reason ?? (d.Covered && d.Incomplete ? "ناقص — " + HifoDishBreakdownService.IncompleteNote : "");
                r++;
            }
            if (b.Days.Count == 0) { ws.Cell(r, 1).Value = "بدون فروش"; r++; }
            var tr = r;
            ws.Cell(tr, 1).Value = "جمع";
            Fx(ws.Cell(tr, 2), $"SUM(B{first}:B{lastRow})", Qty);
            Fx(ws.Cell(tr, 3), $"SUM(C{first}:C{lastRow})", Num);
            Fx(ws.Cell(tr, 7), $"SUM(G{first}:G{lastRow})", Num);
            Fx(ws.Cell(tr, 8), $"SUM(H{first}:H{lastRow})", Num);
            ws.Range(tr, 1, tr, last).Style.Font.SetBold().Fill.SetBackgroundColor(Soft);
            Box(ws.Range(hr, 1, tr, last));
            ws.Range(first, 1, tr, 10).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

            // ۳) محاسبه‌ی دوره
            var s = tr + 2;
            ws.Cell(s, 1).Value = "محاسبه‌ی فودکاست ٪ دوره";
            ws.Cell(s, 1).Style.Font.SetBold();
            var rows = new (string Label, string Formula, string? Fmt, bool Key)[]
            {
                ("تعداد فروش روزهای پوشش‌دار", $"SUMIF(F{first}:F{lastRow},\"بله\",B{first}:B{lastRow})", Qty, false),
                ("بهای کل = Σ (تعداد × بهای HIFO همان روز)", $"G{tr}", Num, false),
                ("فروش خالص همان روزها", $"H{tr}", Num, false),
                // همان شرط‌های تب فودکاست (Acc.ToLine): تعداد و فروش خالص کل > ۰، تعداد و فروش خالص پوشش‌دار > ۰؛ وگرنه خالی («—»)
                (FoodCostLabel, $"IF(AND(B{tr}>0,C{tr}>0,B{s + 1}>0,B{s + 3}>0),B{s + 2}/B{s + 3},\"\")", Pct, true),
                ("بهای HIFO میانگین واحد = بهای کل ÷ تعداد پوشش‌دار", $"IF(B{s + 1}>0,B{s + 2}/B{s + 1},\"\")", Num, false),
                ("قیمت فروش میانگین روزهای پوشش‌دار", $"IF(AND(B{tr}>0,C{tr}>0,B{s + 1}>0,B{s + 3}>0),B{s + 3}/B{s + 1},\"\")", Num, false),
                ("کنترل: بهای میانگین ÷ قیمت میانگین (باید برابر فودکاست دوره باشد)", $"IF(B{s + 4}=\"\",\"\",B{s + 5}/B{s + 6})", Pct, false),
                ("ستون «میانگین قیمت فروش» در جدول برنامه (همه‌ی روزها)", $"IF(AND(B{tr}>0,C{tr}>0),C{tr}/B{tr},\"\")", Num, false),
                ("برای مقایسه — میانگین ساده‌ی درصدهای روزانه (در برنامه استفاده نمی‌شود)", $"IFERROR(AVERAGE(I{first}:I{lastRow}),\"\")", Pct, false),
                ("پوشش (روزهای پوشش‌دار از کل روزهای فروش)", $"COUNTIF(F{first}:F{lastRow},\"بله\")&\" از \"&COUNTA(A{first}:A{lastRow})&\" روز\"", null, false)
            };
            for (var i = 0; i < rows.Length; i++)
            {
                var row = s + 1 + i;
                ws.Cell(row, 1).Value = i + 1;
                ws.Cell(row, 1).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                Fx(ws.Cell(row, 2), rows[i].Formula, rows[i].Fmt);
                ws.Cell(row, 2).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                var lab = ws.Range(row, 3, row, 9).Merge();
                lab.Value = rows[i].Label;
                lab.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                if (rows[i].Key)
                {
                    ws.Range(row, 1, row, 9).Style.Fill.SetBackgroundColor(Key).Font.SetBold();
                    ws.Cell(row, 2).Style.Font.SetFontSize(11);
                }
            }
            Box(ws.Range(s + 1, 1, s + rows.Length, 9));

            // ۴) نکته‌ها
            var n = s + rows.Length + 2;
            ws.Cell(n, 1).Value = "نکته‌ها";
            ws.Cell(n, 1).Style.Font.SetBold();
            var notes = b.Notes.Concat(b.Warnings.Where(w => !b.Notes.Contains(w))).ToList();
            if (b.Period.Reason != null) notes.Insert(0, "فودکاست این غذا در تب فودکاست «—» است: " + b.Period.Reason);
            for (var i = 0; i < notes.Count; i++)
            {
                var nr = ws.Range(n + 1 + i, 1, n + 1 + i, last).Merge();
                nr.Value = "• " + notes[i];
                nr.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                ws.Row(n + 1 + i).Height = 28;
            }

            var widths = new double[] { 12, 18, 22, 20, 18, 11, 20, 18, 16, 12, 34 };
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
