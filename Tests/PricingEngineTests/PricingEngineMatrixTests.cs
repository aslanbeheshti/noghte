using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using static PricingEngineTests.FakeErpReader;

namespace PricingEngineTests;

/// <summary>
/// یک تست برای هر ردیف از جدول I/O و حالات مرزی پلن (plan-ns-shemroon-pricing-phase1.md).
/// </summary>
public class PricingEngineMatrixTests
{
    private const int Kg = 1, Gram = 2, Liter = 5;
    private const int Raw = 1, Semi = 2, Final = 3;
    private static readonly DateOnly Today = new(2026, 10, 3);

    private static PricingEngineOptions Options(DateOnly? date = null, int? facility = 1, string rule = "avg") => new()
    {
        PriceSource = PriceSources.Erp,
        Date = date ?? Today,
        Today = Today,
        FacilityId = facility,
        TypeRaw = "1",
        TypeSemi = "2",
        TypeFinal = "3",
        MultiVariantRule = rule,
        MaxConcurrency = 6
    };

    private static Task<PricingRunResult> Run(FakeErpReader erp, PricingEngineOptions? o = null)
        => new PricingEngine(erp, o ?? Options()).RunAsync(null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10)); // بن‌بست = شکست تست، نه گیر کردن

    private static FakeErpReader Rice()
        => new FakeErpReader().WithDefaultPeriod()
            .Product(1, Raw, "R-101", "برنج", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "چلو", Kg, "پرس");

    // Happy path
    [Fact]
    public async Task HappyPath_RowHasLastPriceMovingAverageAndTree()
    {
        var erp = Rice().Bom(300, Ing(1, 2m, Kg)).SimpleKardex(1, 10m, 1500m);
        erp.LastPrices[10] = 100m;

        var result = await Run(erp);

        var row = Assert.Single(result.Rows, r => r.Kind != ProductKinds.Raw);
        Assert.Equal(300, row.PfaId);
        Assert.Equal(ProductKinds.Final, row.Kind);
        Assert.Equal(200m, row.LastPrice);
        Assert.Equal(300m, row.AvgPrice);
        Assert.False(row.IncompleteLast);
        Assert.False(row.IncompleteAvg);
        Assert.Empty(row.Warnings);
        Assert.Equal(0m, row.Overhead);
        Assert.Equal(0m, row.Labor);
        Assert.Equal(0m, row.Waste);

        var line = Assert.Single(row.Detail.Children);
        Assert.Equal(1, line.ProductId);
        Assert.Equal(ProductKinds.Raw, line.Kind);
        Assert.Equal(2m, line.Qty);
        Assert.Equal(200m, line.LineLast);
        Assert.Equal(300m, line.LineAvg);
        Assert.Equal(2, result.Period!.Id);
    }

    // Multi-level BOM
    [Fact]
    public async Task MultiLevel_SemiFinishedUnitCostTimesConvertedQtyRollsUp()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(1, Raw, "R-101", "پیاز", Kg, "کیلوگرم")
            .Product(20, Semi, "S-201", "پیاز داغ", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "خورش", Kg, "پرس")
            .Bom(200, Ing(1, 2m, Kg))          // ۱ کیلو پیاز داغ = ۲ کیلو پیاز
            .Bom(300, Ing(20, 500m, Gram))     // ۱ پرس = ۵۰۰ گرم پیاز داغ
            .SimpleKardex(1, 4m, 360m);        // میانگین ۹۰
        erp.LastPrices[10] = 100m;
        erp.Conversions[(Gram, Kg)] = 0.001m;

        var result = await Run(erp);

        var semi = result.Rows.Single(r => r.PfaId == 200);
        Assert.Equal(200m, semi.LastPrice);
        Assert.Equal(180m, semi.AvgPrice);
        Assert.Equal(ProductKinds.Semi, semi.Kind);

        var final = result.Rows.Single(r => r.PfaId == 300);
        Assert.Equal(100m, final.LastPrice);  // 0.5 kg × 200
        Assert.Equal(90m, final.AvgPrice);    // 0.5 kg × 180
        var semiLine = Assert.Single(final.Detail.Children);
        Assert.Equal(ProductKinds.Semi, semiLine.Kind);
        Assert.Equal(0.5m, semiLine.Qty);
        Assert.Single(semiLine.Children); // زیرشاخه‌ی پیاز در درخت

        // ردیف‌های نیمه‌ساخته اول می‌آیند
        Assert.Equal(200, result.Rows[0].PfaId);
    }

    // Same raw item, different variant lists
    [Fact]
    public async Task VariantLists_EachLinePricedWithItsOwnPfaSet()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(2, Raw, "R-102", "ران مرغ", Kg, "کیلوگرم", 1, 21)
            .Product(30, Final, "F-301", "غذای ۱", Kg, "پرس")
            .Product(31, Final, "F-302", "غذای ۲", Kg, "پرس")
            .Bom(300, Ing(2, 1m, Kg, 20))
            .Bom(310, Ing(2, 1m, Kg, 21))
            .Bom(320, Ing(2, 1m, Kg, 21, 20)) // ترتیب متفاوت = همان مجموعه
            .SimpleKardex(2, 1m, 50m);
        erp.LastPrices[20] = 100m;
        erp.LastPrices[21] = 300m;
        erp.Products.Add(new ErpProduct { Id = 32, Type = Final, Code = "F-303", Title = "غذای ۳", UnitId = Kg, UnitTitle = "پرس" });
        erp.Pfas.Add(new ErpPfa { Id = 320, ProductId = 32, Title = "غذای ۳", Code = "F-303", UnitId = Kg, UnitFactor = 1, UnitTitle = "پرس" });

        var result = await Run(erp);

        Assert.Equal(100m, result.Rows.Single(r => r.PfaId == 300).LastPrice);
        Assert.Equal(300m, result.Rows.Single(r => r.PfaId == 310).LastPrice);
        Assert.Equal(200m, result.Rows.Single(r => r.PfaId == 320).LastPrice); // میانگین دو واریانت

        var max = await Run(erp, Options(rule: MultiVariantRules.Max));
        Assert.Equal(300m, max.Rows.Single(r => r.PfaId == 320).LastPrice);
    }

    // Zero stock at the reference warehouse
    [Fact]
    public async Task ZeroStock_AverageFallsBackToLastIncomingFeeWithWarning()
    {
        var erp = Rice().Bom(300, Ing(1, 1m, Kg));
        erp.LastPrices[10] = 100m;
        erp.Kardex[1] = new List<ErpKardexItem>
        {
            new() { Id = 1, OccuredOn = "2026-04-01T08:00:00", ProductQtyIn = 5, Fee = 120m, RunningQtyBalance = 5, RunningAmountBalance = 600 },
            new() { Id = 2, OccuredOn = "2026-05-01T08:00:00", ProductQtyOut = 5, RunningQtyBalance = 0, RunningAmountBalance = 0 }
        };

        var row = Assert.Single((await Run(erp)).Rows, r => r.Kind != ProductKinds.Raw);

        Assert.Equal(120m, row.AvgPrice);
        Assert.Contains(row.Warnings, w => w.Contains(PricingWarnings.ZeroStock));
    }

    // No kardex rows
    [Fact]
    public async Task NoKardex_AverageNullRowIncompleteRunContinues()
    {
        var erp = Rice()
            .Product(3, Raw, "R-103", "نمک", Kg, "کیلوگرم")
            .Product(31, Final, "F-302", "دیگری", Kg, "پرس")
            .Bom(300, Ing(1, 1m, Kg))
            .Bom(310, Ing(3, 1m, Kg))
            .SimpleKardex(3, 2m, 40m);
        erp.LastPrices[10] = 100m;
        erp.LastPrices[30] = 10m;
        // کاردکس برنج: فقط ردیفی بعد از تاریخ مبنا (باید فیلتر شود)
        erp.Kardex[1] = new List<ErpKardexItem>
        {
            new() { Id = 9, OccuredOn = "2026-12-01T00:00:00", ProductQtyIn = 1, Fee = 1, RunningQtyBalance = 1, RunningAmountBalance = 1 }
        };

        var result = await Run(erp);

        var rice = result.Rows.Single(r => r.PfaId == 300);
        Assert.Null(rice.AvgPrice);
        Assert.True(rice.IncompleteAvg);
        Assert.Equal(100m, rice.LastPrice);
        Assert.Contains(rice.Warnings, w => w.Contains(PricingWarnings.NoKardex));
        // فقط میانگین ناقص است (آخرین قیمت کامل): متن مخصوص همان روش، نه متن عمومی
        Assert.Contains(PricingWarnings.IncompleteAvgOnly, rice.Warnings);
        Assert.DoesNotContain(PricingWarnings.IncompleteRow, rice.Warnings);

        var other = result.Rows.Single(r => r.PfaId == 310);
        Assert.Equal(20m, other.AvgPrice);
        Assert.False(other.IncompleteAvg);
    }

    // BOM cycle
    [Fact]
    public async Task Cycle_BranchCostsZeroWithWarningAndDoesNotDeadlock()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(1, Raw, "R-101", "آب", Kg, "کیلوگرم")
            .Product(20, Semi, "S-A", "الف", Kg, "کیلوگرم")
            .Product(21, Semi, "S-B", "ب", Kg, "کیلوگرم")
            .Product(30, Final, "F-1", "نهایی", Kg, "پرس")
            .Bom(200, Ing(21, 1m, Kg), Ing(1, 1m, Kg)) // A → B, آب
            .Bom(210, Ing(20, 1m, Kg))                 // B → A
            .Bom(300, Ing(20, 1m, Kg), Ing(21, 1m, Kg))
            .SimpleKardex(1, 1m, 7m);
        erp.LastPrices[10] = 5m;

        var result = await Run(erp);

        Assert.Equal(3, result.Rows.Count(r => r.Kind != ProductKinds.Raw));
        var a = result.Rows.Single(r => r.PfaId == 200);
        Assert.Equal(5m, a.LastPrice); // B (که دوباره A است) ۰ حساب می‌شود
        Assert.Contains(a.Warnings, w => w.Contains(PricingWarnings.Cycle));
        Assert.True(a.IncompleteLast);
        Assert.True(a.IncompleteAvg);
        Assert.Contains(PricingWarnings.IncompleteRow, a.Warnings);
        var bLine = a.Detail.Children.Single(c => c.ProductId == 21);
        Assert.True(bLine.IncompleteLast); // گره نیمه‌ساخته‌ای که حلقه در آن بریده شده
        var final = result.Rows.Single(r => r.PfaId == 300);
        Assert.Contains(final.Warnings, w => w.Contains(PricingWarnings.Cycle));
        Assert.NotNull(final.LastPrice);
        Assert.True(final.IncompleteLast);
        Assert.True(final.IncompleteAvg);
    }

    // Missing unit conversion
    [Fact]
    public async Task MissingConversion_RateIsOneAndWarningShowsUnitNames()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(4, Raw, "R-104", "روغن", Kg, "کیلوگرم")
            .Product(5, Raw, "R-105", "زعفران", Kg, "کیلوگرم")
            .Product(30, Final, "F-301", "غذا", Kg, "پرس")
            .Bom(300, Ing(4, 2m, Liter), Ing(5, 3m, Gram))
            .SimpleKardex(4, 1m, 10m)
            .SimpleKardex(5, 1m, 10m);
        erp.Boms[0].Ingredients![0].UnitTitle = "لیتر";
        erp.Boms[0].Ingredients![1].UnitTitle = "گرم";
        erp.LastPrices[40] = 10m;
        erp.LastPrices[50] = 1000m;
        erp.Conversions[(Kg, Gram)] = 1000m; // فقط جهت معکوس تعریف شده

        var row = Assert.Single((await Run(erp)).Rows, r => r.Kind != ProductKinds.Raw);

        var oil = row.Detail.Children.Single(c => c.ProductId == 4);
        Assert.Equal(2m, oil.Qty); // نرخ ۱ فرض شد
        Assert.Contains(oil.Warnings, w => w.Contains("لیتر") && w.Contains("کیلوگرم"));
        Assert.Contains(row.Warnings, w => w.Contains("تبدیل واحد لیتر به کیلوگرم"));

        var saffron = row.Detail.Children.Single(c => c.ProductId == 5);
        Assert.Equal(0.003m, saffron.Qty); // از جهت معکوس: 3 × 1/1000
        Assert.Empty(saffron.Warnings);
    }

    // ERP auth fails or ERP is down
    [Fact]
    public async Task ErpDownOrAuthFails_RunFailsWithPersianMessage()
    {
        var down = Rice().Bom(300, Ing(1, 1m, Kg));
        down.ProductsError = new ErpException("ارتباط با ERP برقرار نشد (شبکه یا آدرس اشتباه).", 0, "");
        var ex1 = await Assert.ThrowsAsync<ErpException>(() => Run(down));
        Assert.StartsWith("ERP در دسترس نیست", PricingRunService.DescribeError(ex1));

        var auth = Rice().Bom(300, Ing(1, 1m, Kg));
        auth.BomsError = new ErpException("ورود ناموفق", 401, "");
        var ex2 = await Assert.ThrowsAsync<ErpException>(() => Run(auth));
        Assert.StartsWith("ورود به ERP ناموفق بود", PricingRunService.DescribeError(ex2));

        // خطای کلی در وسط اجرا (روی قیمت یک کالا) هم کل اجرا را متوقف می‌کند، نه اینکه بی‌صدا null شود
        var midway = Rice().Bom(300, Ing(1, 1m, Kg)).SimpleKardex(1, 1m, 1m);
        midway.LastPriceError = new ErpException("timeout", 0, "");
        await Assert.ThrowsAsync<ErpException>(() => Run(midway));
    }

    // Decision: last price is "as of today" — warn when the base date is in the past
    [Fact]
    public async Task PastBaseDate_AddsLastPriceIsTodayWarning()
    {
        var erp = Rice().Bom(300, Ing(1, 1m, Kg)).SimpleKardex(1, 1m, 1m);
        erp.LastPrices[10] = 100m;

        var row = Assert.Single((await Run(erp, Options(date: Today.AddDays(-3)))).Rows, r => r.Kind != ProductKinds.Raw);

        Assert.Contains(PricingWarnings.LastPriceIsToday, row.Warnings);
    }

    // Unit basis: fee per PFA unit ÷ unitFactor, and the row Σ ÷ its PFA unitFactor
    [Fact]
    public async Task UnitBasis_FeeAndBomSumAreDividedByUnitFactor()
    {
        var erp = new FakeErpReader().WithDefaultPeriod()
            .Product(1, Raw, "R-101", "روغن حلب", Kg, "کیلوگرم", unitFactor: 4) // PFA = حلب ۴ کیلویی
            .Product(30, Final, "F-301", "غذا", Kg, "پرس", unitFactor: 2)
            .Bom(300, Ing(1, 1m, Kg))
            .SimpleKardex(1, 1m, 1m);
        erp.LastPrices[10] = 400m; // قیمت هر حلب

        var row = Assert.Single((await Run(erp)).Rows, r => r.Kind != ProductKinds.Raw);

        Assert.Equal(100m / 2m, row.LastPrice); // (400/4 = 100 هر کیلو) × 1 ÷ 2
        Assert.Equal(50m, PricingEngine.UnitBasis(100m, 2m));
        Assert.Equal(100m, PricingEngine.UnitBasis(100m, 0m)); // unitFactor صفر = ۱
    }

    // Concurrency cap of 6
    [Fact]
    public async Task Prefetch_NeverExceedsSixConcurrentErpCalls()
    {
        var erp = new FakeErpReader().WithDefaultPeriod().Product(30, Final, "F", "غذا", Kg, "پرس");
        var ings = new List<ErpIngredient>();
        for (var i = 100; i < 160; i++)
        {
            erp.Product(i, Raw, "R" + i, "ماده " + i, Kg, "کیلوگرم").SimpleKardex(i, 1m, 1m);
            erp.LastPrices[i * 10] = 1m;
            ings.Add(Ing(i, 1m, Kg));
        }
        erp.Bom(300, ings.ToArray());

        var row = Assert.Single((await Run(erp)).Rows, r => r.Kind != ProductKinds.Raw);

        Assert.Equal(60m, row.LastPrice);
        Assert.InRange(erp.MaxInFlight, 1, 6);
        Assert.Equal(60, erp.LastPriceCalls); // هر PFA فقط یک‌بار
    }
}
