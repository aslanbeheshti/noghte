using NSShemroonPricingApp.Application.Common;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>ورودی‌های قیمتی پیمایش میانگین متحرک یک PFA (همه‌ی فی‌ها به ازای واحد پایه‌ی کالا).</summary>
    public sealed class AppWalkPrices
    {
        /// <summary>فی ایمپورت‌شده‌ی اولین انبارگردانی این PFA در انبار مبنا (null = ایمپورت نشده)</summary>
        public decimal? OpeningFee { get; init; }

        /// <summary>فی سطر فاکتور تأییدشده‌ی متصل به این رسید (referenceNo)، یا null</summary>
        public Func<string?, decimal?> LinkedFee { get; init; } = _ => null;

        /// <summary>آخرین فی تأییدشده تا این روز (شامل)، یا null</summary>
        public Func<DateOnly, decimal?> LastFeeOnOrBefore { get; init; } = _ => null;

        /// <summary>اولین فی تأییدشده از این روز به بعد (شامل)، یا null</summary>
        public Func<DateOnly, decimal?> FirstFeeOnOrAfter { get; init; } = _ => null;

        /// <summary>ضریب مقدار گردش به واحد پایه‌ی کالا (unitFactor قلم/PFA؛ ۱ = همان واحد)</summary>
        public decimal QtyFactor { get; init; } = 1m;

        /// <summary>
        /// فقط کالای BOM‌دارِ موجود در انبار مبنا: بهای BOM همان روز به ازای واحد پایه (Σ مقدار × میانگین اجزا در پایان آن روز ÷ unitFactor)، یا null.
        /// null (پیش‌فرض) = ماده اولیه، رفتار بدون تغییر. اگر تنظیم شود: ورود «تولید»/«انتقال»/هر ورود غیرخرید و غیرانبارگردانی با همین بها،
        /// پایه‌گذاری دوباره در انبارگردانی بعدی با همین بها (نه آخرین فی خرید)، و اولین انبارگردانی بدون فی ایمپورت‌شده با همین بها (هشدار).
        /// </summary>
        public Func<DateOnly, decimal?>? InflowCost { get; init; }
    }

    /// <summary>نتیجه‌ی پیمایش: میانگین به ازای واحد پایه، یا null؛ با هشدارها.</summary>
    public sealed class AppWalkResult
    {
        public decimal? Value { get; set; }
        public decimal Qty { get; set; }
        public decimal Amount { get; set; }
        public int Steps { get; set; }
        public List<string> Warnings { get; } = new();
    }

    /// <summary>منبع نرخ یک گام پیمایش (برای کاردکس قیمت کالا).</summary>
    public enum AppCostSource
    {
        /// <summary>فی سطر فاکتور تأییدشده‌ی متصل به رسید</summary>
        LinkedInvoice,
        /// <summary>آخرین فی خرید تأییدشده تا همان روز</summary>
        LastPurchase,
        /// <summary>فی ایمپورت‌شده‌ی اولین انبارگردانی</summary>
        OpeningFee,
        /// <summary>فی اولین خرید تأییدشده بعد از انبارگردانی</summary>
        FirstPurchase,
        /// <summary>میانگین جاری (یا آخرین میانگین معلوم وقتی موجودی ≤ ۰)</summary>
        CurrentAverage,
        /// <summary>بهای BOM همان روز (کالای BOM‌دار: Σ مقدار × میانگین اجزا در پایان آن روز)</summary>
        BomCost,
        /// <summary>هیچ نرخی معلوم نبود (ورود بی‌ارزش؛ خروج با نرخ اولین ورود بعدی)</summary>
        None
    }

    /// <summary>
    /// یک گام پیمایش میانگین متحرک (فقط خروجی ردیابی؛ نتیجه‌ی Walk را عوض نمی‌کند). مقدارها به واحد پایه‌ی کالا (× QtyFactor).
    /// ValueIn/ValueOut تغییر ارزش این گام‌اند، طوری که AmountAfter = مانده‌ی قبل + ValueIn − ValueOut:
    /// در پایه‌گذاری دوباره ValueIn خالص تغییر ارزش است؛ ارزش‌گذاری خروجی‌های بی‌نرخ قبلی در ValueOut همان ورود می‌آید.
    /// </summary>
    public sealed class AppWalkStep
    {
        public ErpInventoryTransaction Tx { get; init; } = new();
        public DateOnly Day { get; init; }
        public string Purpose { get; init; } = string.Empty;
        public string? ReferenceNo { get; init; }
        public decimal InQty { get; set; }
        public decimal OutQty { get; set; }
        /// <summary>نرخ به‌کاررفته به ازای واحد پایه؛ null = نرخی معلوم نبود</summary>
        public decimal? UnitCost { get; set; }
        public AppCostSource CostSource { get; set; }
        public decimal ValueIn { get; set; }
        public decimal ValueOut { get; set; }
        public decimal QtyAfter { get; set; }
        public decimal AmountAfter { get; set; }
        /// <summary>میانگین بعد از این گام، با همان قاعده‌ی نتیجه‌ی Walk (A/Q، وگرنه آخرین میانگین/نرخ معلوم؛ null اگر مقدار بی‌نرخ در ترکیب است)</summary>
        public decimal? AvgAfter { get; set; }
        public bool Rebase { get; set; }
        public List<string> Warnings { get; } = new();
    }

    /// <summary>
    /// میانگین پایان هر روز از گام‌های یک پیمایش (بدون پیمایش دوباره): مقدار روز d = میانگین بعد از آخرین گام بلندترین پیشوندی از
    /// گام‌ها (به ترتیب پیمایش) که روز همه‌شان ≤ d است. اگر ترتیب ثبت با ترتیب روز یکی باشد (معمول)، این دقیقاً همان پیمایش تا پایان
    /// روز d است؛ وگرنه گردش دیرثبت‌شده‌ی روزهای قبل تا وقتی گردش روز بعدی جلویش است حساب نمی‌شود (هیچ گردش آینده‌ای وارد نمی‌شود).
    /// پیش از اولین گردش: null. روز مبنا (همه‌ی گام‌ها) = نتیجه‌ی Walk.
    /// </summary>
    public sealed class AppDayAverages
    {
        private readonly DateOnly[] _maxDay;
        private readonly decimal?[] _avg;
        private readonly bool[] _flagged;

        /// <param name="flag">اختیاری: گام «ناقص» (مثلاً بهای BOM ناقص)؛ At از اولین گام نشان‌دار به بعد Flagged = true می‌دهد.</param>
        public AppDayAverages(IReadOnlyList<AppWalkStep> steps, Func<AppWalkStep, bool>? flag = null)
        {
            _maxDay = new DateOnly[steps.Count];
            _avg = new decimal?[steps.Count];
            _flagged = new bool[steps.Count];
            var max = DateOnly.MinValue;
            var flagged = false;
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i].Day > max) max = steps[i].Day;
                if (flag != null && flag(steps[i])) flagged = true;
                _maxDay[i] = max;
                _avg[i] = steps[i].AvgAfter;
                _flagged[i] = flagged;
            }
        }

        /// <summary>میانگین پایان روز (null = پیش از اولین گردش یا میانگین نامعلوم) و اینکه گام ناقصی در آن پیشوند هست.</summary>
        public (decimal? Avg, bool Flagged) At(DateOnly day)
        {
            // آخرین i با maxDay[i] ≤ day (maxDay نزولی نیست)
            int lo = 0, hi = _maxDay.Length - 1, found = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (_maxDay[mid] <= day) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found < 0 ? (null, false) : (_avg[found], _flagged[found]);
        }
    }

    /// <summary>
    /// میانگین متحرک «داخل اپ» یک PFA در انبار مبنا از روی گردش‌های قلم موجودی ERP (تابع خالص).
    ///
    /// گردش‌ها به ترتیب occuredOn و بعد creationDate تا تاریخ مبنا پیموده می‌شوند، از Q = ۰ و A = ۰.
    /// ماه گزارش ماه جلالیِ تاریخ مبناست؛ چون هر ماه از مانده‌ی پایانی ماه قبل (Q و A) شروع می‌شود، پیمایش از اولین گردش
    /// پیوسته است و نتیجه همان پیمایش پیوسته است.
    /// - اولین ورود «انبارگردانی»: فی ایمپورت‌شده؛ نبود → فی اولین خرید تأییدشده بعد از آن (هشدار).
    ///   انبارگردانی‌های بعدی مثل ورود دیگر به میانگین جاری وارد می‌شوند.
    /// - ورود «خرید»: فی سطر فاکتور تأییدشده‌ی متصل به referenceNo؛ نبود → آخرین فی تأییدشده تا همان روز (هشدار)؛
    ///   نبود → میانگین جاری (هشدار).
    /// - ورود «تولید» / «انتقال» / هر ورود دیگر: میانگین جاری (Q زیاد می‌شود، میانگین ثابت می‌ماند).
    /// - خروج (هر هدفی): همیشه با میانگین جاری (آخرین میانگین معلوم وقتی Q ≤ ۰)، حتی اگر Q منفی شود؛ میانگین هرگز
    ///   خودبه‌خود از نو شروع نمی‌شود (تصمیم ۲۰۲۶-۱۰-۰۵). انبار واقعی منفی نمی‌شود، پس Q منفی = هشدار «گردش ناقص».
    ///   خروجِ پیش از هر میانگین معلوم با نرخ اولین ورود بعدی ارزش می‌گیرد.
    /// - پایه‌گذاری دوباره فقط در سند انبارگردانی و فقط اگر قبلش Q ≤ ۰: Q = Q + مقدار شمارش، A = Q × آخرین فی خرید
    ///   (اولین انبارگردانی: فی ایمپورت‌شده). اگر Q > ۰، انبارگردانی با میانگین جاری اعمال می‌شود.
    /// - نتیجه: A/Q اگر Q > ۰؛ وگرنه آخرین میانگین معلوم با هشدار موجودی صفر.
    /// اگر ورودی هیچ نرخی نداشت (انبارگردانی بدون فی ایمپورت و بدون خرید بعدی، یا ورود دیگر پیش از هر نرخ)، تا وقتی آن مقدار
    /// در ترکیب موجودی است (Q از آن به بعد ≤ ۰ نشده) نتیجه null است با هشدار — نه میانگین صفر یا رقیق‌شده.
    ///
    /// کالای BOM‌دار (AppWalkPrices.InflowCost تنظیم شده، تصمیم ۲۰۲۶-۱۰-۰۷): همان قواعد، با این تفاوت‌ها —
    /// ورود «تولید»/«انتقال»/هر ورود دیگر با بهای BOM همان روز (نبود → میانگین جاری با هشدار)؛ اولین انبارگردانی بدون فی ایمپورت‌شده
    /// با بهای BOM همان روز (هشدار)، نه اولین خرید؛ پایه‌گذاری دوباره با بهای BOM همان روز، نه آخرین فی خرید. خرید و خروج مثل ماده اولیه.
    /// </summary>
    public static class AppMovingAverage
    {
        public const string PurposePurchase = "خرید";
        public const string PurposeTransfer = "انتقال";
        public const string PurposeProduction = "تولید";
        public const string PurposeStocktake = "انبارگردانی";

        /// <param name="steps">اختیاری: هر گام پیموده‌شده (برای کاردکس قیمت کالا) اینجا اضافه می‌شود؛ نتیجه عوض نمی‌شود.</param>
        public static AppWalkResult Walk(IEnumerable<ErpInventoryTransaction> transactions, DateOnly baseDate, AppWalkPrices prices,
            IList<AppWalkStep>? steps = null)
        {
            var result = new AppWalkResult();
            var ordered = Order(transactions, out var undated);
            var items = ordered.Where(x => x.Day <= baseDate).ToList();
            if (undated > 0) result.Warnings.Add(PricingWarnings.MovementsWithoutDate(undated));

            if (items.Count == 0)
            {
                result.Warnings.Add(PricingWarnings.NoMovements);
                return result;
            }

            decimal q = 0, a = 0;
            decimal? lastInCost = null;
            decimal? lastAvg = null;      // آخرین میانگین معلوم (برای خروج وقتی Q ≤ ۰)
            decimal unvaluedOut = 0;      // خروجی‌هایی که پیش از هر میانگین معلومی ثبت شدند؛ با نرخ اولین ورود بعدی ارزش می‌گیرند
            var unvaluedInMix = false;
            var stocktakeSeen = false;
            var warnings = new List<string>();

            foreach (var x in items)
            {
                var t = x.T;
                var day = x.Day;
                var qty = t.Qty * (prices.QtyFactor > 0 ? prices.QtyFactor : 1m);
                if (qty <= 0 || t.InventoryItemTransactionType == 0) continue;
                result.Steps++;

                AppWalkStep? step = steps == null ? null : new AppWalkStep
                {
                    Tx = t,
                    Day = day,
                    Purpose = (t.Purpose ?? string.Empty).Trim(),
                    ReferenceNo = t.ReferenceNo
                };

                if (t.InventoryItemTransactionType < 0)
                {
                    // خروج همیشه با میانگین جاری (حتی اگر Q منفی شود)؛ میانگین هرگز خودبه‌خود از نو شروع نمی‌شود
                    decimal? avg = q > 0 ? a / q : lastAvg;
                    if (avg is decimal v) a -= qty * v;
                    else unvaluedOut += qty;
                    q -= qty;
                    if (q < 0) warnings.Add(PricingWarnings.ComputedStockNegative); // انبار واقعی منفی نمی‌شود: داده ناقص است
                    if (step != null)
                    {
                        step.OutQty = qty;
                        step.UnitCost = avg;
                        step.CostSource = avg == null ? AppCostSource.None : AppCostSource.CurrentAverage;
                        step.ValueOut = avg is decimal ov ? qty * ov : 0;
                        if (avg == null) step.Warnings.Add(TraceUnvaluedOut);
                        if (q < 0) step.Warnings.Add(PricingWarnings.ComputedStockNegative);
                        Close(step, q, a, lastAvg, lastInCost, unvaluedInMix);
                        steps!.Add(step);
                    }
                    continue;
                }

                decimal? currentAvg = q > 0 ? a / q : (lastAvg ?? lastInCost);
                decimal? cost;
                var rebase = false;
                var source = AppCostSource.CurrentAverage;
                var stepWarnings = step?.Warnings;
                switch (NormalizePurpose(t.Purpose))
                {
                    case PurposeStocktake when stocktakeSeen:
                        // انبارگردانی‌های بعدی: اگر موجودی صفر/منفی بود، پایه‌گذاری دوباره با آخرین فی خرید؛ وگرنه به میانگین جاری
                        if (q <= 0)
                        {
                            rebase = true;
                            // کالای BOM‌دار فی خرید ندارد: پایه‌گذاری با بهای BOM همان روز
                            if (prices.InflowCost != null) { cost = prices.InflowCost(day); source = AppCostSource.BomCost; }
                            else { cost = prices.LastFeeOnOrBefore(day); source = AppCostSource.LastPurchase; }
                            if (cost == null) { cost = currentAvg; source = AppCostSource.CurrentAverage; }
                            if (q < 0) { warnings.Add(PricingWarnings.StocktakeRebased); stepWarnings?.Add(PricingWarnings.StocktakeRebased); }
                            else stepWarnings?.Add(TraceRebasedAtZero);
                        }
                        else
                        {
                            cost = currentAvg;
                        }
                        break;

                    case PurposeStocktake:
                        // فقط اولین انبارگردانی (موجودی ابتدای کار) فی ایمپورت‌شده می‌گیرد؛ اگر قبلش موجودی صفر/منفی بود پایه‌گذاری است
                        stocktakeSeen = true;
                        rebase = q <= 0;
                        cost = prices.OpeningFee is > 0 ? prices.OpeningFee : null;
                        source = AppCostSource.OpeningFee;
                        if (cost == null && prices.InflowCost != null)
                        {
                            // کالای BOM‌دار: فی ایمپورت نشده → بهای BOM همان روز (نه اولین خرید)
                            cost = prices.InflowCost(day);
                            source = AppCostSource.BomCost;
                            if (cost != null) { warnings.Add(PricingWarnings.StocktakeFromBomCost); stepWarnings?.Add(PricingWarnings.StocktakeFromBomCost); }
                        }
                        else if (cost == null)
                        {
                            cost = prices.FirstFeeOnOrAfter(day);
                            source = AppCostSource.FirstPurchase;
                            if (cost != null) { warnings.Add(PricingWarnings.StocktakeFromFirstPurchase); stepWarnings?.Add(PricingWarnings.StocktakeFromFirstPurchase); }
                        }
                        if (cost == null)
                        {
                            cost = currentAvg;
                            source = AppCostSource.CurrentAverage;
                            warnings.Add(PricingWarnings.StocktakeWithoutFee);
                            stepWarnings?.Add(PricingWarnings.StocktakeWithoutFee);
                        }
                        break;

                    case PurposePurchase:
                        cost = prices.LinkedFee(t.ReferenceNo);
                        source = AppCostSource.LinkedInvoice;
                        if (cost == null)
                        {
                            cost = prices.LastFeeOnOrBefore(day);
                            source = AppCostSource.LastPurchase;
                            warnings.Add(PricingWarnings.ReceiptWithoutInvoice);
                            stepWarnings?.Add(PricingWarnings.ReceiptWithoutInvoice);
                        }
                        if (cost == null)
                        {
                            cost = currentAvg;
                            source = AppCostSource.CurrentAverage;
                            warnings.Add(PricingWarnings.ReceiptWithoutFee);
                            stepWarnings?.Add(PricingWarnings.ReceiptWithoutFee);
                        }
                        break;

                    default: // تولید، انتقال، و هر ورود دیگر: ماده اولیه به میانگین جاری؛ کالای BOM‌دار به بهای BOM همان روز
                        if (prices.InflowCost != null)
                        {
                            cost = prices.InflowCost(day);
                            source = AppCostSource.BomCost;
                            if (cost == null)
                            {
                                cost = currentAvg;
                                source = AppCostSource.CurrentAverage;
                                warnings.Add(PricingWarnings.InflowWithoutBomCost);
                                stepWarnings?.Add(PricingWarnings.InflowWithoutBomCost);
                            }
                        }
                        else cost = currentAvg;
                        break;
                }

                // موجودی صفر/منفی: مقدار بی‌نرخ قبلی دیگر در ترکیب نیست
                if (q <= 0) unvaluedInMix = false;

                decimal deferredOut = 0;
                var unvalued = cost == null;
                if (cost == null)
                {
                    // هیچ نرخی تا اینجا معلوم نیست: مقدار وارد می‌شود ولی بی‌ارزش؛ تا وقتی این مقدار در ترکیب موجودی است،
                    // میانگین قابل اعتماد نیست (به‌جای میانگین صفر یا رقیق‌شده، null + هشدار)
                    cost = 0;
                    unvaluedInMix = true;
                    warnings.Add(PricingWarnings.InflowWithoutCost);
                    stepWarnings?.Add(PricingWarnings.InflowWithoutCost);
                }
                else if (unvaluedOut > 0)
                {
                    // خروجی‌های پیش از هر نرخ معلوم، با نرخ همین اولین ورود ارزش می‌گیرند
                    deferredOut = unvaluedOut * cost.Value;
                    a -= deferredOut;
                    unvaluedOut = 0;
                }

                var amountBeforeIn = a;
                q += qty;
                // پایه‌گذاری دوباره فقط در سند انبارگردانی (موجودی صفر/منفی بود): ارزش منفی انباشته کنار می‌رود
                a = rebase ? q * cost.Value : a + qty * cost.Value;
                if (cost.Value > 0 || (cost.Value == 0 && source is AppCostSource.LinkedInvoice or AppCostSource.LastPurchase or AppCostSource.FirstPurchase))
                    lastInCost = cost.Value;
                if (q > 0 && !unvaluedInMix) lastAvg = a / q;

                if (step != null)
                {
                    step.InQty = qty;
                    step.UnitCost = unvalued ? null : cost;
                    step.CostSource = unvalued ? AppCostSource.None : source;
                    step.Rebase = rebase;
                    if (deferredOut != 0)
                    {
                        step.ValueOut = deferredOut;
                        step.Warnings.Add(TraceDeferredOutValued);
                    }
                    // در پایه‌گذاری دوباره، ValueIn خالص تغییر ارزش است تا مانده‌ی ارزش جمع‌پذیر بماند
                    step.ValueIn = rebase ? a - amountBeforeIn : qty * cost.Value;
                    Close(step, q, a, lastAvg, lastInCost, unvaluedInMix);
                    steps!.Add(step);
                }
            }

            result.Qty = q;
            result.Amount = a;
            if (q > 0 && unvaluedInMix)
            {
                result.Value = null;
            }
            else if (q > 0)
            {
                result.Value = a / q;
            }
            else
            {
                result.Value = lastAvg ?? lastInCost;
                warnings.Add(PricingWarnings.ZeroStock);
            }
            result.Warnings.AddRange(warnings.Distinct());
            return result;
        }

        /// <summary>هشدار گام (فقط ردیابی): خروج پیش از هر میانگین معلوم</summary>
        public const string TraceUnvaluedOut = "خروج پیش از هر نرخ معلوم؛ با نرخ اولین ورود بعدی ارزش می‌گیرد";
        /// <summary>هشدار گام (فقط ردیابی): ارزش‌گذاری خروجی‌های بی‌نرخ قبلی با نرخ همین ورود</summary>
        public const string TraceDeferredOutValued = "خروجی‌های بی‌نرخ قبلی با نرخ همین ورود ارزش گرفتند";
        /// <summary>هشدار گام (فقط ردیابی): پایه‌گذاری دوباره در انبارگردانی وقتی موجودی صفر بود</summary>
        public const string TraceRebasedAtZero = "پایه‌گذاری دوباره در انبارگردانی (موجودی صفر بود)";

        /// <summary>مانده و میانگین بعد از گام، با همان قاعده‌ی نتیجه‌ی نهایی Walk.</summary>
        private static void Close(AppWalkStep step, decimal q, decimal a, decimal? lastAvg, decimal? lastInCost, bool unvaluedInMix)
        {
            step.QtyAfter = q;
            step.AmountAfter = a;
            step.AvgAfter = q > 0 ? (unvaluedInMix ? null : a / q) : (lastAvg ?? lastInCost);
        }

        /// <summary>
        /// ترتیب پیمایش گردش‌ها (مشترک با قالب فی انبارگردانی): به ترتیب ثبت قطعی در ERP (applyingDate → creationDate → occuredOn)؛ روز = روز occuredOn، وگرنه روز creationDate (برای فیلتر تاریخ مبنا)؛
        /// گردش بدون هیچ تاریخی کنار می‌رود و شمرده می‌شود.
        /// </summary>
        internal static List<(ErpInventoryTransaction T, DateOnly Day)> Order(IEnumerable<ErpInventoryTransaction> transactions, out int undated)
        {
            var withDay = transactions
                .Select(t => (T: t, Day: TehranTime.DayOf(t.OccuredOn) ?? TehranTime.DayOf(t.CreationDate)))
                .ToList();
            undated = withDay.Count(x => x.Day == null);
            return withDay
                .Where(x => x.Day != null)
                .Select(x => (x.T, Day: x.Day!.Value))
                // ترتیب ثبت قطعی در ERP (applyingDate) همان ترتیبی است که ERP مانده را با آن حساب می‌کند و منفی نمی‌شود؛
                // ترتیب بر اساس تاریخ سند ممکن است خروجی دیرثبت‌شده را قبل از ورودی بگذارد. نبود applyingDate → creationDate → occuredOn.
                .OrderBy(x => x.T.ApplyingDate ?? x.T.CreationDate ?? x.T.OccuredOn ?? "", StringComparer.Ordinal)
                .ThenBy(x => x.Day)
                .ToList();
        }

        /// <summary>هدف گردش بدون فاصله‌ی اضافه و با ی/ک فارسی.</summary>
        internal static string NormalizePurpose(string? purpose)
            => (purpose ?? string.Empty).Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("‌", "");
    }
}
