using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;

namespace NSSemroonBranchApp.Application.Services
{
    public interface IConsumptionVarianceAggregationService
    {
        VarianceAggregationOptionsDto GetOptions(CurrentUserInfo user);
        Task<VarianceAggregationResultDto> GetSummaryAsync(CurrentUserInfo user, IReadOnlyCollection<int> facilityIds, DateOnly? from, DateOnly? to);
        Task<(byte[] Content, string FileName)> ExportExcelAsync(CurrentUserInfo user, IReadOnlyCollection<int> facilityIds, DateOnly? from, DateOnly? to);
    }

    /// <summary>
    /// «جمع‌بندی انحراف مصرف شعب» (پلن plan-ns-shemroon-branch-consumption-variance-phase2، ۲۰۲۶-۱۱-۲۲).
    /// فقط خواندن branch.ConsumptionVarianceDays / ConsumptionVarianceLines (snapshotهای ذخیره‌شده‌ی فاز ۱)؛ هیچ تماس ERP یا سپیدز،
    /// هیچ محاسبه، ثبت حواله یا بستن روز. فقط روزهای دارای ComputedAt (بسته و باز-محاسبه‌شده) جمع می‌شوند؛ بقیه «محاسبه نشده».
    /// ردیف بدون شمارش: مقادیر جمع می‌شوند، انحراف نه. بدون فی: انحراف مقداری جمع، مبلغ نه. بدون تبدیل: پایان روز/انحراف/مبلغ نه.
    /// </summary>
    public class ConsumptionVarianceAggregationService : IConsumptionVarianceAggregationService
    {
        public const int MaxRangeDays = 93;

        public const string AdminOnlyMessage = "فقط ادمین کل به این بخش دسترسی دارد.";
        public const string NoFacilityMessage = "حداقل یک شعبه باید انتخاب شود.";
        public const string DatesMissingMessage = "تاریخ شروع و پایان را انتخاب کنید.";
        public const string FromAfterToMessage = "تاریخ شروع نباید بعد از تاریخ پایان باشد.";
        public static readonly string RangeTooLongMessage = "بازه‌ی انتخاب‌شده حداکثر " + MaxRangeDays.ToString("N0", new CultureInfo("fa-IR")) + " روز می‌تواند باشد.";

        public const int MaxFacilities = 100;
        public const string InvalidFacilityMessage = "شعبه‌ی انتخاب‌شده معتبر نیست؛ فقط شعب (نه انبار مرکزی) قابل انتخاب‌اند.";
        public static readonly string TooManyFacilitiesMessage = "حداکثر " + MaxFacilities.ToString("N0", new CultureInfo("fa-IR")) + " شعبه را می‌توان با هم جمع‌بندی کرد.";
        /// <summary>{0} = سقف ردیف</summary>
        public const string DetailTruncatedMessage = "برگه‌ی ریز ناقص است: فقط {0:N0} ردیف اول آمده؛ بازه یا شعب را کمتر کنید. برگه‌های «خلاصه شعب» و «جمع کالاها» کامل‌اند.";

        /// <summary>سقف ردیف برگه‌ی «ریز شعبه-روز-کالا» (تست می‌تواند کمش کند).</summary>
        internal int DetailRowCap { get; set; } = 200_000;

        private readonly BranchDbContext _db;
        private readonly Func<DateOnly> _today;

        public ConsumptionVarianceAggregationService(BranchDbContext db, Func<DateOnly>? today = null)
        {
            _db = db;
            _today = today ?? TehranTime.Today;
        }

        public VarianceAggregationOptionsDto GetOptions(CurrentUserInfo user)
        {
            EnsureAdmin(user);
            var today = _today();
            return new VarianceAggregationOptionsDto
            {
                Facilities = Facility.All.Where(f => user.CanAccessFacility(f.Id) && f.Id != FacilityIds.CentralWarehouse)
                    .Select(f => new ConsumptionVarianceFacilityOption { Id = f.Id, Name = f.Name }).ToList(),
                Today = Iso(today),
                Yesterday = Iso(today.AddDays(-1)),
                MaxRangeDays = MaxRangeDays
            };
        }

        public async Task<VarianceAggregationResultDto> GetSummaryAsync(CurrentUserInfo user, IReadOnlyCollection<int> facilityIds, DateOnly? from, DateOnly? to)
        {
            var (ids, start, end) = Validate(user, facilityIds, from, to);
            var days = await LoadDaysAsync(ids, start, end);
            return Build(ids, start, end, days);
        }

        /// <summary>
        /// روزها و ردیف‌های snapshot بازه، فقط ستون‌هایی که جمع‌بندی و اکسل لازم دارند (بدون JSONهای حجیم فروش/هشدار/تفکیک دلیل).
        /// خروجی entity جداشده (بدون ردیابی) است تا Effective فاز ۱ همان‌طور روی آن کار کند.
        /// </summary>
        private Task<List<ConsumptionVarianceDay>> LoadDaysAsync(List<int> ids, DateOnly start, DateOnly end)
            => _db.ConsumptionVarianceDays.AsNoTracking().AsSplitQuery()
                .Where(d => ids.Contains(d.FacilityId) && d.Date >= start && d.Date <= end)
                .Select(d => new ConsumptionVarianceDay
                {
                    Id = d.Id,
                    FacilityId = d.FacilityId,
                    Date = d.Date,
                    Status = d.Status,
                    SalesIssuanceStatus = d.SalesIssuanceStatus,
                    SalesIssuanceUpdatedAt = d.SalesIssuanceUpdatedAt,
                    UpdatedAt = d.UpdatedAt,
                    ComputedAt = d.ComputedAt,
                    CountedExists = d.CountedExists,
                    Lines = d.Lines.Select(l => new ConsumptionVarianceLine
                    {
                        Id = l.Id,
                        ConsumptionVarianceDayId = l.ConsumptionVarianceDayId,
                        ItemId = l.ItemId,
                        ItemName = l.ItemName,
                        UnitId = l.UnitId,
                        UnitTitle = l.UnitTitle,
                        OpeningQty = l.OpeningQty,
                        ReceiptsQty = l.ReceiptsQty,
                        IssuancesQty = l.IssuancesQty,
                        SalesQty = l.SalesQty,
                        ComputedClosingQty = l.ComputedClosingQty,
                        HasUnconvertedUnits = l.HasUnconvertedUnits,
                        CountedQty = l.CountedQty,
                        VarianceQty = l.VarianceQty,
                        UnitPrice = l.UnitPrice,
                        VarianceAmount = l.VarianceAmount
                    }).ToList()
                })
                .ToListAsync();

        // ------------------------------------------------------------------ جمع‌بندی (بدون I/O؛ برای تست مستقیم هم)

        /// <summary>ردیف snapshot با سهم واقعی آن در جمع‌ها (بعد از کنار گذاشتن بدون فی/بدون تبدیل).</summary>
        private sealed record LineShare(ConsumptionVarianceDay Day, ConsumptionVarianceLine Line, decimal? Closing, decimal? Variance, decimal? Amount, bool UnknownPrice, bool Unconverted);

        private static LineShare Share(ConsumptionVarianceDay day, ConsumptionVarianceLine l)
        {
            var unconverted = l.HasUnconvertedUnits;
            // مبنای ERP (۲۰۲۶-۱۱-۲۳): روز «بدون شمارش» هم انحراف دارد و جمع می‌شود. snapshotهای قدیمیِ بدون شمارش انحراف ذخیره‌شده ندارند (null).
            var variance = unconverted ? null : l.VarianceQty;
            var unknownPrice = variance.HasValue && l.UnitPrice == null;
            var amount = variance.HasValue && l.UnitPrice != null ? l.VarianceAmount : null;
            return new LineShare(day, l, unconverted ? null : l.ComputedClosingQty, variance, amount, unknownPrice, unconverted);
        }

        public static VarianceAggregationResultDto Build(IReadOnlyList<int> ids, DateOnly start, DateOnly end, IEnumerable<ConsumptionVarianceDay> loaded)
        {
            var dayCount = end.DayNumber - start.DayNumber + 1;
            var byFacility = loaded.GroupBy(d => d.FacilityId).ToDictionary(g => g.Key, g => g.ToDictionary(d => d.Date));
            var result = new VarianceAggregationResultDto { From = Iso(start), To = Iso(end), DayCount = dayCount };
            var shares = new List<LineShare>();

            foreach (var fid in ids)
            {
                var name = FacilityName(fid);
                var summary = new VarianceBranchSummaryDto { FacilityId = fid, FacilityName = name, DaysInRange = dayCount };
                byFacility.TryGetValue(fid, out var map);
                var branchShares = new List<LineShare>();
                for (var date = start; date <= end; date = date.AddDays(1))
                {
                    var dayDto = new VarianceBranchDayDto
                    {
                        Date = Iso(date),
                        Url = "/branch/variance.html?facilityId=" + fid + "&date=" + Iso(date),
                        SalesIssuanceStatus = ConsumptionVarianceService.StatusKey(SalesIssuanceStatus.None),
                        SalesIssuanceLabel = ConsumptionVarianceService.StatusLabel(SalesIssuanceStatus.None)
                    };
                    ConsumptionVarianceDay? day = null;
                    map?.TryGetValue(date, out day);
                    if (day != null)
                    {
                        var status = ConsumptionVarianceService.Effective(day);
                        dayDto.SalesIssuanceStatus = ConsumptionVarianceService.StatusKey(status);
                        dayDto.SalesIssuanceLabel = ConsumptionVarianceService.StatusLabel(status);
                        dayDto.IssuanceFlagged = status is SalesIssuanceStatus.Unknown or SalesIssuanceStatus.Pending or SalesIssuanceStatus.Posted;
                        switch (status)
                        {
                            case SalesIssuanceStatus.Issued: summary.IssuedDays++; break;
                            case SalesIssuanceStatus.Unknown: summary.UnknownDays++; break;
                            case SalesIssuanceStatus.Pending: summary.PendingDays++; break;
                            case SalesIssuanceStatus.Posted: summary.PostedDays++; break;
                        }
                        if (dayDto.IssuanceFlagged) summary.FlaggedIssuanceDays++;
                    }

                    if (day?.ComputedAt == null)
                    {
                        summary.MissingDays++;
                        summary.Days.Add(dayDto);
                        continue;
                    }

                    summary.ComputedDays++;
                    var closed = day.Status == ConsumptionVarianceDayStatus.Closed;
                    if (closed) summary.ClosedDays++; else summary.OpenDays++;
                    if (!day.CountedExists) summary.NoCountDays++;
                    dayDto.Computed = true;
                    dayDto.Status = closed ? "closed" : "open";
                    dayDto.CountedExists = day.CountedExists;
                    dayDto.ComputedAt = day.ComputedAt;
                    dayDto.LineCount = day.Lines.Count;
                    var dayShares = day.Lines.Select(l => Share(day, l)).ToList();
                    var dayAmounts = dayShares.Where(s => s.Amount.HasValue).Select(s => s.Amount!.Value).ToList();
                    dayDto.VarianceAmount = dayAmounts.Count == 0 ? null : dayAmounts.Sum();
                    branchShares.AddRange(dayShares);
                    summary.Days.Add(dayDto);
                }

                FillAmounts(summary, branchShares);
                shares.AddRange(branchShares);
                result.Branches.Add(summary);
            }

            // ردیف جمع
            var t = result.Totals;
            t.FacilityName = "جمع";
            foreach (var b in result.Branches)
            {
                t.DaysInRange += b.DaysInRange; t.ComputedDays += b.ComputedDays; t.ClosedDays += b.ClosedDays; t.OpenDays += b.OpenDays;
                t.NoCountDays += b.NoCountDays; t.MissingDays += b.MissingDays; t.IssuedDays += b.IssuedDays; t.UnknownDays += b.UnknownDays;
                t.PendingDays += b.PendingDays; t.PostedDays += b.PostedDays; t.FlaggedIssuanceDays += b.FlaggedIssuanceDays;
            }
            FillAmounts(t, shares);

            // جمع کالاها به تفکیک (کالا، واحد انبار)
            var order = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
            foreach (var g in shares.GroupBy(s => (s.Line.ItemId, s.Line.UnitId)))
            {
                var latest = g.OrderByDescending(s => s.Day.Date).ThenByDescending(s => s.Line.Id).First().Line;
                var item = new VarianceItemTotalDto { ItemId = g.Key.ItemId, UnitId = g.Key.UnitId, ItemName = latest.ItemName, UnitTitle = latest.UnitTitle };
                Accumulate(item, g);
                foreach (var fg in g.GroupBy(s => s.Day.FacilityId).OrderBy(x => order[x.Key]))
                {
                    var br = new VarianceItemBranchDto { FacilityId = fg.Key, FacilityName = FacilityName(fg.Key) };
                    Accumulate(br, fg);
                    item.Branches.Add(br);
                }
                item.BranchesWithVariance = g.Where(s => s.Variance is decimal v && v != 0).Select(s => s.Day.FacilityId).Distinct().Count();
                result.Items.Add(item);
            }
            result.Items = result.Items
                .OrderByDescending(i => Math.Abs(i.VarianceAmount))
                .ThenBy(i => i.ItemName, StringComparer.Ordinal)
                .ThenBy(i => i.UnitId)
                .ToList();

            // توضیح‌ها
            var fa = new CultureInfo("fa-IR");
            string N(int x) => x.ToString("N0", fa);
            if (t.UnknownPriceLines > 0)
                result.Notes.Add(N(t.UnknownPriceLines) + " ردیف فی HIFO ذخیره‌شده ندارد: انحراف مقداری آن‌ها جمع شد ولی مبلغشان در جمع‌ها نیامده است.");
            if (t.UnconvertedLines > 0)
                result.Notes.Add(N(t.UnconvertedLines) + " ردیف رسید/حواله با واحد بدون ضریب تبدیل دارد: پایان روز، انحراف و مبلغ آن‌ها در جمع‌ها نیامده است.");
            if (t.NoCountDays > 0)
                result.Notes.Add(N(t.NoCountDays) + " روز «بدون شمارش» است (شمارش ثبت نشده)؛ انحراف آن با موجودی ERP حساب و در جمع آمده است.");
            if (t.OpenDays > 0)
                result.Notes.Add(N(t.OpenDays) + " روز محاسبه شده ولی هنوز «باز» است؛ عدد آن تا بستن روز ممکن است تغییر کند.");
            if (t.FlaggedIssuanceDays > 0)
                result.Notes.Add(N(t.FlaggedIssuanceDays) + " روز حواله‌ی فروش نامشخص، در حال ثبت یا در انتظار تأیید نهایی دارد؛ در صفحه‌ی «انحراف مصرف روزانه» پیگیری شود.");
            if (t.MissingDays > 0)
                result.Notes.Add(N(t.MissingDays) + " شعبه-روز «محاسبه نشده» است و در جمع‌ها نیامده (از این صفحه چیزی اجرا نمی‌شود).");
            return result;
        }

        private static void FillAmounts(VarianceBranchSummaryDto target, List<LineShare> shares)
        {
            target.SurplusAmount = shares.Where(s => s.Amount > 0).Sum(s => s.Amount!.Value);
            target.ShortageAmount = shares.Where(s => s.Amount < 0).Sum(s => s.Amount!.Value);
            target.NetAmount = target.SurplusAmount + target.ShortageAmount;
            target.ItemsWithVariance = shares.Where(s => s.Variance is decimal v && v != 0).Select(s => (s.Line.ItemId, s.Line.UnitId)).Distinct().Count();
            target.UnknownPriceLines = shares.Count(s => s.UnknownPrice);
            target.UnconvertedLines = shares.Count(s => s.Unconverted);
        }

        private static void Accumulate(VarianceQtyTotals target, IEnumerable<LineShare> shares)
        {
            foreach (var s in shares)
            {
                target.LineCount++;
                target.OpeningQty += s.Line.OpeningQty;
                target.ReceiptsQty += s.Line.ReceiptsQty;
                target.IssuancesQty += s.Line.IssuancesQty;
                target.SalesQty += s.Line.SalesQty;
                target.ComputedClosingQty += s.Closing ?? 0m;
                target.CountedQty += s.Line.CountedQty ?? 0m;
                target.VarianceQty += s.Variance ?? 0m;
                target.VarianceAmount += s.Amount ?? 0m;
                if (s.UnknownPrice) target.UnknownPriceLines++;
                if (s.Unconverted) target.UnconvertedLines++;
            }
        }

        // ------------------------------------------------------------------ اکسل (همان اعداد صفحه)

        public async Task<(byte[] Content, string FileName)> ExportExcelAsync(CurrentUserInfo user, IReadOnlyCollection<int> facilityIds, DateOnly? from, DateOnly? to)
        {
            var (ids, start, end) = Validate(user, facilityIds, from, to);
            var days = await LoadDaysAsync(ids, start, end);
            var r = Build(ids, start, end, days);
            var range = TehranTime.ToJalali(start) + (start == end ? "" : " تا " + TehranTime.ToJalali(end));

            using var workbook = new XLWorkbook();

            // ۱) خلاصه‌ی شعب + ردیف جمع
            var s1 = workbook.Worksheets.Add("خلاصه شعب");
            s1.RightToLeft = true;
            s1.Cell(1, 1).Value = "جمع‌بندی انحراف مصرف شعب — " + range;
            s1.Cell(1, 1).Style.Font.Bold = true;
            string[] h1 = { "شعبه", "روزهای بازه", "محاسبه‌شده", "بسته", "باز", "بدون شمارش", "محاسبه نشده", "حواله‌ی فروش تأییدشده",
                            "حواله نامشخص", "حواله در حال ثبت", "حواله در انتظار تأیید", "مبلغ مازاد", "مبلغ کسری", "مبلغ خالص", "کالاهای دارای انحراف",
                            "ردیف بدون فی", "ردیف بدون تبدیل" };
            for (var i = 0; i < h1.Length; i++) s1.Cell(3, i + 1).Value = h1[i];
            s1.Row(3).Style.Font.Bold = true;
            var row = 4;
            foreach (var b in r.Branches.Append(r.Totals))
            {
                object[] v = { b.FacilityName, b.DaysInRange, b.ComputedDays, b.ClosedDays, b.OpenDays, b.NoCountDays, b.MissingDays, b.IssuedDays,
                               b.UnknownDays, b.PendingDays, b.PostedDays, b.SurplusAmount, b.ShortageAmount, b.NetAmount, b.ItemsWithVariance,
                               b.UnknownPriceLines, b.UnconvertedLines };
                for (var i = 0; i < v.Length; i++) SetCell(s1.Cell(row, i + 1), v[i]);
                row++;
            }
            s1.Row(row - 1).Style.Font.Bold = true;
            row++;
            foreach (var note in r.Notes) s1.Cell(row++, 1).Value = note;
            s1.Columns().AdjustToContents();

            // ۲) جمع کالاها
            var s2 = workbook.Worksheets.Add("جمع کالاها");
            s2.RightToLeft = true;
            string[] h2 = { "کالا", "واحد", "موجودی ابتدای روز", "رسیدهای دریافتی", "حواله‌های خروج", "حواله‌ی فروش", "موجودی پایان روز (محاسبه)",
                            "موجودی شمارش‌شده", "انحراف از مصرف", "مبلغ انحراف", "شعب دارای انحراف", "هشدار" };
            for (var i = 0; i < h2.Length; i++) s2.Cell(1, i + 1).Value = h2[i];
            s2.Row(1).Style.Font.Bold = true;
            row = 2;
            foreach (var it in r.Items)
            {
                object[] v = { it.ItemName, it.UnitTitle, it.OpeningQty, it.ReceiptsQty, it.IssuancesQty, it.SalesQty, it.ComputedClosingQty,
                               it.CountedQty, it.VarianceQty, it.VarianceAmount, it.BranchesWithVariance, Flags(it) };
                for (var i = 0; i < v.Length; i++) SetCell(s2.Cell(row, i + 1), v[i]);
                row++;
            }
            s2.Cell(row, 1).Value = "جمع مبلغ انحراف";
            s2.Cell(row, 10).Value = r.Items.Sum(i => i.VarianceAmount);
            s2.Row(row).Style.Font.Bold = true;
            s2.Columns().AdjustToContents();

            // ۳) ریز شعبه / روز / کالا (نام برگه «/» نمی‌پذیرد)
            var s3 = workbook.Worksheets.Add("ریز شعبه-روز-کالا");
            s3.RightToLeft = true;
            string[] h3 = { "شعبه", "روز", "وضعیت روز", "حواله‌ی فروش", "کالا", "واحد", "موجودی ابتدای روز", "رسیدهای دریافتی", "حواله‌های خروج",
                            "حواله‌ی فروش (مقدار)", "موجودی پایان روز (محاسبه)", "موجودی شمارش‌شده", "انحراف از مصرف", "فی واحد", "مبلغ انحراف", "هشدار" };
            for (var i = 0; i < h3.Length; i++) s3.Cell(1, i + 1).Value = h3[i];
            s3.Row(1).Style.Font.Bold = true;
            row = 2;
            var dayMap = days.ToDictionary(d => (d.FacilityId, d.Date));
            var detailRows = 0;
            var truncated = false;
            foreach (var b in r.Branches)
            {
                if (truncated) break;
                foreach (var dd in b.Days.Where(x => x.Computed))
                {
                    if (truncated) break;
                    var date = DateOnly.ParseExact(dd.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var day = dayMap[(b.FacilityId, date)];
                    var dayStatus = (dd.Status == "closed" ? "بسته" : "باز") + (dd.CountedExists ? "" : " — " + ConsumptionVarianceService.NoCountLabel);
                    foreach (var l in day.Lines.OrderBy(x => x.ItemName, StringComparer.Ordinal))
                    {
                        // سقف ردیف برگه‌ی ریز (برگه‌های ۱ و ۲ همیشه کامل‌اند)
                        if (detailRows >= DetailRowCap) { truncated = true; break; }
                        detailRows++;
                        var s = Share(day, l);
                        s3.Cell(row, 1).Value = b.FacilityName;
                        s3.Cell(row, 2).Value = TehranTime.ToJalali(date);
                        s3.Cell(row, 3).Value = dayStatus;
                        s3.Cell(row, 4).Value = dd.SalesIssuanceLabel;
                        s3.Cell(row, 5).Value = l.ItemName;
                        s3.Cell(row, 6).Value = l.UnitTitle;
                        s3.Cell(row, 7).Value = l.OpeningQty;
                        s3.Cell(row, 8).Value = l.ReceiptsQty;
                        s3.Cell(row, 9).Value = l.IssuancesQty;
                        s3.Cell(row, 10).Value = l.SalesQty;
                        if (s.Closing.HasValue) s3.Cell(row, 11).Value = s.Closing.Value;
                        if (l.CountedQty.HasValue) s3.Cell(row, 12).Value = l.CountedQty.Value;
                        if (s.Variance.HasValue) s3.Cell(row, 13).Value = s.Variance.Value;
                        if (l.UnitPrice.HasValue) s3.Cell(row, 14).Value = l.UnitPrice.Value;
                        if (s.Amount.HasValue) s3.Cell(row, 15).Value = s.Amount.Value;
                        s3.Cell(row, 16).Value = s.Unconverted ? "واحد بدون تبدیل" : s.UnknownPrice ? "بدون فی" : "";
                        row++;
                    }
                }
            }
            if (truncated)
            {
                s3.Row(1).InsertRowsAbove(1);
                s3.Cell(1, 1).Value = string.Format(new CultureInfo("fa-IR"), DetailTruncatedMessage, DetailRowCap);
                s3.Cell(1, 1).Style.Font.Bold = true;
                s3.Cell(1, 1).Style.Font.FontColor = XLColor.DarkRed;
            }
            s3.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return (ms.ToArray(), "consumption-variance-summary-" + Iso(start) + "_" + Iso(end) + ".xlsx");
        }

        private static string Flags(VarianceQtyTotals t)
        {
            var parts = new List<string>();
            if (t.UnknownPriceLines > 0) parts.Add(t.UnknownPriceLines + " ردیف بدون فی");
            if (t.UnconvertedLines > 0) parts.Add(t.UnconvertedLines + " ردیف واحد بدون تبدیل");
            return string.Join("، ", parts);
        }

        private static void SetCell(IXLCell cell, object v)
        {
            switch (v)
            {
                case decimal d: cell.Value = d; break;
                case int i: cell.Value = i; break;
                default: cell.Value = v?.ToString() ?? ""; break;
            }
        }

        // ------------------------------------------------------------------ کمکی‌ها

        private static void EnsureAdmin(CurrentUserInfo user)
        {
            if (user.Role != BranchRoles.SuperAdmin) throw new BranchOrderException(403, "admin_only", AdminOnlyMessage);
        }

        /// <summary>ادمین کل، حداقل یک شعبه، همه‌ی شعب مجاز (CanAccessFacility)، از ≤ تا، حداکثر ۹۳ روز.</summary>
        private static (List<int> Ids, DateOnly From, DateOnly To) Validate(CurrentUserInfo user, IReadOnlyCollection<int> facilityIds, DateOnly? from, DateOnly? to)
        {
            EnsureAdmin(user);
            var ids = (facilityIds ?? Array.Empty<int>()).Distinct().ToList();
            if (ids.Count == 0) throw new BranchOrderException(400, "facility_missing", NoFacilityMessage);
            if (ids.Count > MaxFacilities) throw new BranchOrderException(400, "too_many_facilities", TooManyFacilitiesMessage);
            // فقط شعب واقعی (Facility.All بدون انبار مرکزی)
            if (ids.Any(id => id == FacilityIds.CentralWarehouse || Facility.All.All(f => f.Id != id)))
                throw new BranchOrderException(400, "invalid_facility", InvalidFacilityMessage);
            if (ids.Any(id => !user.CanAccessFacility(id)))
                throw new BranchOrderException(403, "forbidden", Infrastructure.Auth.FacilityScopeAttribute.DeniedMessage);
            if (from is not DateOnly start || to is not DateOnly end) throw new BranchOrderException(400, "date_missing", DatesMissingMessage);
            if (start > end) throw new BranchOrderException(400, "bad_range", FromAfterToMessage);
            if (end.DayNumber - start.DayNumber + 1 > MaxRangeDays) throw new BranchOrderException(400, "range_too_long", RangeTooLongMessage);
            return (ids, start, end);
        }

        private static string FacilityName(int fid) => Facility.All.FirstOrDefault(f => f.Id == fid)?.Name ?? ("شعبه " + fid);

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
