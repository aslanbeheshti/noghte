using System.Text.Json;
using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-erp-status-report-phase3.md: بخش‌های ۲ (فلو تراکنش‌ها)، ۴ (برنامه تولید تا انتقال به شعب)، ۵ (فلوهای هدف)،
/// ۶ (ماژول فروش)، قاعده‌ی ۱۲ (انبار رسید فلو) و تنظیم «فلوهای گزارش وضعیت ERP» — یک تست به ازای هر ردیف جدول I/O و معیار پذیرش.
/// </summary>
public partial class ErpStatusReportTests
{
    private sealed class P3
    {
        public FakeErpReader Erp = new();
        public List<ErpDocHeader> ShemroonPlans = new();
        public List<ErpDocHeader> OrgPlans = new();
        public ErpDocHeader TestPlan = null!;
    }

    private static ErpDocHeader Plan(string date, int line, string desc, string meal, params (int Pfa, decimal Qty)[] lines)
    {
        var p = L(date, 3, 0, 8, lines);
        p.ProductionLineCode = line; p.ProductionLineDescription = "برنامه تولید -" + desc; p.MealTitle = meal; p.StatusName = "آماده";
        return p;
    }

    /// <summary>برنامه با حواله‌ی مصرف از consFrom، سند تولید تأییدشده و رسید تولید تأییدشده در recInto (هم‌روز، با شناسه‌ی برنامه)</summary>
    private static ErpDocHeader Chain(FakeErpReader erp, ErpDocHeader plan, int consFrom, int recInto)
    {
        var date = plan.Date![..10];
        var lines = new ErpStatusReportAnalysisProbe(plan).Lines;
        var cons = L(date, 2, 1, consFrom, (900, 1m)); cons.ProductionPlanId = plan.Id;
        var prod = L(date, 2, 0, 8, lines); prod.RelatedToPlanId = plan.Id;
        var rec = L(date, 2, 5, recInto, lines); rec.ProductionPlanId = plan.Id;
        erp.Doc(ErpDocKind.Issuances, cons).Doc(ErpDocKind.Productions, prod).Doc(ErpDocKind.Receipts, rec);
        return rec;
    }

    /// <summary>سطرهای (PFA، مقدار) یک سند جعلی</summary>
    private sealed class ErpStatusReportAnalysisProbe
    {
        public readonly (int Pfa, decimal Qty)[] Lines;
        public ErpStatusReportAnalysisProbe(ErpDocHeader d)
            => Lines = d.Items!.Select(i => (i.GetProperty("productFeatureApplicabilityId").GetInt32(), i.GetProperty("qty").GetDecimal())).ToArray();
    }

    /// <summary>
    /// داده‌ی جعلی فاز ۳ (آبان): ۳ برنامه‌ی شمرون (خط ۳) با زنجیره‌ی کامل در انبار ۴۲ و ۲ حواله‌ی فروش تأییدشده از ۴۲؛
    /// ۲ برنامه‌ی سازمانی (خط ۹) که رسیدشان در انبار مرکزی ۱۰۴۴ است، و رسید اولی با کالاهای {200,201} که فردا {200} به شعبه‌ی ۱۱ منتقل شد؛
    /// یک برنامه‌ی خط آزمایشی ۸ با رسید در ۴۵؛ انبار ضایعات ۱۰۴۳.
    /// </summary>
    private static P3 Erp3()
    {
        var x = new P3();
        var erp = x.Erp;
        erp.Facilities.AddRange(new[]
        {
            new ErpFacility { Id = 1044, Title = "انبار مرکزی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 45, Title = "انبار تولید غذای ایرانی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 1043, Title = "انبار ضایعات مرکزی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 42, Title = "انبار شعبه شمرون بورانی", BranchTitle = "شعبه شمرون بورانی" },
            new ErpFacility { Id = 41, Title = "انبار شعبه سازمانی", BranchTitle = "شعبه سازمانی" },
            new ErpFacility { Id = 11, Title = "انبار شعبه تجریش", BranchTitle = "شعبه تجریش" }
        });
        erp.Enums[ErpStatusReportComputer.EnumTxStatus] = new() { new() { Code = 1, Title = "موقت" }, new() { Code = 2, Title = "تایید شده" }, new() { Code = 3, Title = "رد شده" }, new() { Code = 4, Title = "ابطال شده" } };
        erp.Enums[ErpStatusReportComputer.EnumBomType] = new() { new() { Code = 1, Title = "خط تولید" }, new() { Code = 2, Title = "پکیج فروش (با برنامه)" }, new() { Code = 3, Title = "پکیج فروش (هنگام تقاضا)" } };
        erp.Product(31, 3, "F1", "نهایی ۱", 1, "kg").Product(32, 3, "F2", "نهایی ۲", 1, "kg").Product(33, 3, "F3", "نهایی ۳", 1, "kg");
        erp.BomInfos.Add(new ErpBomInfo { Id = 1, ProductFeatureApplicabilityId = 310, Type = 2 });
        erp.BomInfos.Add(new ErpBomInfo { Id = 2, ProductFeatureApplicabilityId = 310, Type = 3 });
        erp.BomInfos.Add(new ErpBomInfo { Id = 3, ProductFeatureApplicabilityId = 320, Type = 1 });

        foreach (var d in new[] { "2026-10-25", "2026-10-26", "2026-10-27" })
        {
            var p = Plan(d, 3, "شمرون بورانی - اصلی", "ناهار", (100, 2m), (101, 3m));
            x.ShemroonPlans.Add(p);
            erp.Doc(ErpDocKind.Plans, p);
            Chain(erp, p, 42, 42);
        }
        var s1 = L("2026-10-28", 2, 9, 42, (310, 1m), (320, 1m));
        var s2 = L("2026-10-29", 2, 9, 42, (310, 1m));
        erp.Doc(ErpDocKind.Issuances, s1).Doc(ErpDocKind.Issuances, s2);

        foreach (var d in new[] { "2026-10-28", "2026-10-30" })
        {
            var p = Plan(d, 9, "سازمانی - اصلی", "شام", (200, 4m), (201, 1m));
            x.OrgPlans.Add(p);
            erp.Doc(ErpDocKind.Plans, p);
            Chain(erp, p, 41, 1044);
        }
        var tr = L("2026-10-29", 2, 7, 1044, (200, 4m), (999, 1m)); tr.DestinationFacilityId = 11;
        erp.Doc(ErpDocKind.Issuances, tr);

        x.TestPlan = Plan("2026-10-31", 8, "مرکزی - تست", "ناهار", (500, 1m));
        erp.Doc(ErpDocKind.Plans, x.TestPlan);
        Chain(erp, x.TestPlan, 1044, 45);
        return x;
    }

    private static ErpStatusComputeOptions Opt3(ErpStatusFlowConfig? flows = null) => new()
    {
        From = Aban.From, To = Aban.To, Today = Today, CentralFacilityId = 1044, BranchFacilityIds = new HashSet<int> { 11, 41, 42 },
        Flows = flows ?? ErpStatusFlowConfig.Defaults(), FlowsDefault = flows == null
    };

    private static ErpStatusTargetFlow Flow(ErpStatusPayload p, string key) => p.TargetFlows!.Flows.Single(f => f.Key == key);
    private static ErpStatusNote Rule12(ErpStatusPayload p) => p.ReviewNotes!.Notes.Single(n => n.No == 12);

    // ------------------------------------------------------------------ معیار پذیرش (از راه اجرای پس‌زمینه و گزارش ذخیره‌شده)

    [Fact]
    public async Task Phase3_Acceptance_Flow1Complete_Rule12TwoOfTwo_MatrixBranchCell_SampleChain()
    {
        var x = Erp3();
        var (sp, runs) = Runs(x.Erp, new PricingSettings { ReferenceFacilityId = 1044 });
        using var _ = sp;
        Assert.Equal(RunStatuses.Succeeded, (await Finish(runs.Start(Aban, "admin"))).Status);
        using var db = Db();
        var p = ErpStatusReportStore.Read(db.ErpStatusReports.Single().Payload)!;

        Assert.Equal(ErpStatusPayloadVersions.Phase3, p.Version);
        Assert.True(p.FlowsDefault);
        Assert.All(Flow(p, ErpStatusFlowConfig.Shemroon).Steps, s => Assert.Equal(ErpFlowStepStates.Done, s.State));
        var r12 = Rule12(p);
        Assert.Equal((2, 5), (r12.Value!.Value, r12.Of!.Value)); // ۳ رسید شمرون درست، ۲ رسید سازمانی مغایر
        Assert.Contains("2 از 2 رسید سازمانی در انبار مرکزی", r12.Details);
        var pf = p.PlanFlow!;
        Assert.Equal(6, pf.Rows.Count);
        var org = pf.Rows.Single(r => r.Id == x.OrgPlans[0].Id);
        var i11 = pf.Destinations.FindIndex(d => d.Id == 11);
        Assert.Equal(1, org.Dest![i11]);
        // نمونه‌ی پیش‌فرض: آخرین برنامه با زنجیره‌ی کامل؛ کلیک روی ردیف همان داده‌ی ذخیره‌شده را نشان می‌دهد
        Assert.Equal(x.TestPlan.Id, pf.SamplePlanId);
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("closest('tr[data-plan]')", js);
        Assert.Contains("selectPlan(", js);
    }

    // ------------------------------------------------------------------ ردیف‌های جدول I/O

    [Fact]
    public async Task Flow1Complete_Steps3of3_3of3_3of3_And2_AllDone()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3());
        var f = Flow(p, ErpStatusFlowConfig.Shemroon);
        Assert.Equal(1, f.No);
        Assert.Equal(new int?[] { 3, 3, 3, 2 }, f.Steps.Select(s => s.Value).ToArray());
        Assert.Equal(new int?[] { 3, 3, 3, 2 }, f.Steps.Select(s => s.Of).ToArray());
        Assert.All(f.Steps, s => Assert.Equal(ErpFlowStepStates.Done, s.State));
        Assert.Contains("انبار شعبه شمرون بورانی", f.Path);
        using var wb = new XLWorkbook(new MemoryStream(ErpStatusReportExcel.Build(p, "ریال")));
        Assert.Contains(wb.Worksheet("فلوهای هدف").CellsUsed(), c => c.GetString() == "کامل");
    }

    [Fact]
    public async Task WrongWarehouse_TwoLine9ReceiptsInto1044_Rule12AndFlow2Step3Amber()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3());
        var r12 = Rule12(p);
        Assert.Equal(2, r12.Value);
        Assert.Equal("bad", r12.Level);
        Assert.Contains("2 از 2 رسید سازمانی در انبار مرکزی", r12.Details);
        Assert.Contains("3 رسید شمرون بورانی همه در انبار شعبه شمرون بورانی", r12.Details);
        var step3 = Flow(p, ErpStatusFlowConfig.Org).Steps.Single(s => s.No == 3);
        Assert.Equal(ErpFlowStepStates.Partial, step3.State);
        Assert.Equal((0, 2), (step3.Value!.Value, step3.Of!.Value));
        Assert.Contains(step3.Metrics, m => m.Contains("رسید در انبار مرکزی"));
        Assert.Equal(2, p.PlanFlow!.Tiles.Single(t => t.Key == "flowWrong").Value);
        Assert.All(p.PlanFlow.Rows.Where(r => p.PlanFlow.Lines[r.Line].Code == 9), r => Assert.True(r.RecWrong));
        // UI: «۲ از ۲ …» با ارقام فارسی از faTxt
        Assert.Contains("renderNotes(p)", File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js")));
    }

    [Fact]
    public async Task TestLine8_InMatrix_NotInFlowKpisOrRule12()
    {
        var x = Erp3();
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var row = p.PlanFlow!.Rows.Single(r => r.Id == x.TestPlan.Id);
        var line = p.PlanFlow.Lines[row.Line];
        Assert.True(line.Test);
        Assert.Equal(8, line.Code);
        Assert.Equal(ErpStatusFlowConfig.Central, line.Flow);
        Assert.False(row.RecWrong); // رسید در ۴۵ (نه ۱۰۴۴) ولی خط آزمایشی است
        Assert.Equal(5, Rule12(p).Of);  // ۳ شمرون + ۲ سازمانی؛ خط ۸ شمرده نشد
        Assert.DoesNotContain(Rule12(p).Details, d => d.Contains("مرکزی و تکمیلی"));
    }

    [Fact]
    public async Task MatrixCell_ReceiptAB_NextDayTransferA_ToBranch11_IsOne_BranchesFirst()
    {
        var x = Erp3();
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var pf = p.PlanFlow!;
        Assert.Equal(11, pf.Destinations[0].Id);
        Assert.Equal(ErpFacilityKinds.Branch, pf.Destinations[0].Kind);
        Assert.Equal(new List<int> { 1 }, pf.Rows.Single(r => r.Id == x.OrgPlans[0].Id).Dest);
        Assert.Null(pf.Rows.Single(r => r.Id == x.OrgPlans[1].Id).Dest); // رسید ۳۰ مهر؛ انتقال ۲۹ مهر قبل از رسید است
        Assert.Null(pf.Rows.Single(r => r.Id == x.ShemroonPlans[0].Id).Dest);
        var r0 = pf.Rows.Single(r => r.Id == x.ShemroonPlans[0].Id);
        Assert.Equal((2, 2, 2), (r0.Prod, r0.Rec, r0.ProdItems));
        Assert.Equal(42, r0.ConsFacility);
        Assert.Equal(2, r0.Day); // ۲۰۲۶-۱۰-۲۵ = روز سوم آبان
        Assert.Equal("ناهار", pf.Meals[r0.Meal]);
        // خطوط: ۳، ۸، ۹ با تعداد برنامه
        Assert.Equal(new int?[] { 3, 8, 9 }, pf.Lines.Select(l => l.Code).ToArray());
        Assert.Equal(new[] { 3, 1, 2 }, pf.Lines.Select(l => l.Plans).ToArray());
        Assert.Equal(new[] { 3, 1, 2 }, pf.Lines.Select(l => l.FullChain).ToArray());
        Assert.Contains(pf.ReceiptWarehouses, x2 => x2.Label == "انبار مرکزی" && x2.Count == 2);
        Assert.Equal(6, pf.Chain[0].Count);
        Assert.Equal(11, pf.Quantity[0].Count); // همه‌ی ردیف‌ها دقیقاً به مقدار برنامه
        Assert.Equal((6, 6), (pf.Tiles.Single(t => t.Key == "exactPlans").Value!.Value, pf.Tiles.Single(t => t.Key == "exactPlans").Of!.Value));
        Assert.Equal(1, pf.Tiles.Single(t => t.Key == "prodWarehouse").Value); // خط آزمایشی به انبار تولید ۴۵
    }

    [Fact]
    public async Task SamplePlan_RowCarriesChainNumbers_ConsumptionProductionReceiptAndDestinations()
    {
        var x = Erp3();
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var r = p.PlanFlow!.Rows.Single(r => r.Id == x.OrgPlans[0].Id);
        Assert.Equal((1, 41, 1, 1), (r.Cons, r.ConsFacility, r.ConsItems, r.ConsRows));
        Assert.Equal((2, 2), (r.Prod, r.ProdItems));
        Assert.StartsWith("REF-", r.ProdRef);
        Assert.Equal((2, 1044, 2), (r.Rec, r.RecFacility, r.RecItems));
        Assert.StartsWith("REF-", r.RecRef);
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("function renderSample(p)", js);
        Assert.Contains("'حواله مصرف مواد'", js);
        Assert.Contains("id=\"es-pf-sel\"", js);
    }

    [Fact]
    public async Task WasteWarehouse1043_IsOther_NotProduction()
    {
        var x = Erp3();
        var t = L("2026-10-29", 2, 7, 1044, (200, 1m)); t.DestinationFacilityId = 1043;
        x.Erp.Doc(ErpDocKind.Issuances, t);
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        Assert.Equal(ErpFacilityKinds.Other, p.Facilities!.Single(f => f.Id == 1043).Kind);
        Assert.Equal(ErpFacilityKinds.Production, p.Facilities!.Single(f => f.Id == 45).Kind);
        Assert.Equal(0, p.TransferDestinations!.Production);
        Assert.Equal(1, p.TransferDestinations.Other);
        Assert.Equal(2, p.FlowDiagram!.Nodes.Single(n => n.Key == "stockWh").Count); // ۱۰۴۴ و ۴۵ (نه ۱۰۴۳)
        // بدون تنظیم (فهرست خالی) ۱۰۴۳ انبار تولید است
        var none = ErpStatusFlowConfig.Defaults(); none.ExcludedFacilities.Clear();
        var p2 = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3(none));
        Assert.Equal(ErpFacilityKinds.Production, p2.Facilities!.Single(f => f.Id == 1043).Kind);
    }

    [Fact]
    public async Task SettingEdited_Flow2WarehouseTo1044_Rule12NoLongerFlags_InvalidAndUnknownFacilityRejected()
    {
        var cfg = ErpStatusFlowConfig.Defaults();
        cfg.Flow(ErpStatusFlowConfig.Org)!.FacilityId = 1044;
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3(cfg));
        Assert.Equal(0, Rule12(p).Value);
        Assert.Equal("ok", Rule12(p).Level);
        Assert.False(p.FlowsDefault);
        Assert.Equal(ErpFlowStepStates.Done, Flow(p, ErpStatusFlowConfig.Org).Steps.Single(s => s.No == 3).State);

        // ذخیره از «تنظیمات و اتصال»: انبار ناشناخته (نسبت به آخرین گزارش) و تعریف نامعتبر → پیام فارسی
        var x = Erp3();
        var (sp, runs) = Runs(x.Erp);
        using var _ = sp;
        await Finish(runs.Start(Aban, "admin"));
        using var db = Db();
        var svc = new SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        var ui = await svc.GetForUiAsync();
        Assert.True(ui.ErpStatusFlowsDefault);
        Assert.Equal(42, ui.ErpStatusFlows.Flow(ErpStatusFlowConfig.Shemroon)!.FacilityId);
        Assert.Contains(ui.ErpStatusLines, l => l.Id == 9 && l.Title == "سازمانی - اصلی");
        Assert.Contains(ui.ErpStatusFacilities, f => f.Id == 1043);
        SettingsUpdateRequest Req(ErpStatusFlowConfig? c) => new() { ErpBaseUrl = "", TypeRaw = "1", TypeSemi = "2", TypeFinal = "3", NightlyTime = "06:00", ErpStatusFlows = c };
        var unknown = ErpStatusFlowConfig.Defaults(); unknown.Flows[1].FacilityId = 777;
        Assert.Contains("777", await svc.SaveAsync(Req(unknown), "admin"));
        var dup = ErpStatusFlowConfig.Defaults(); dup.Flows[1].Lines = new() { 3 };
        Assert.Contains("خط تولید 3", await svc.SaveAsync(Req(dup), "admin"));
        var missing = ErpStatusFlowConfig.Defaults(); missing.Flows.RemoveAt(3);
        Assert.NotNull(await svc.SaveAsync(Req(missing), "admin"));
        var bad = ErpStatusFlowConfig.Defaults(); bad.Flows[0].Lines = new() { -1 };
        Assert.NotNull(await svc.SaveAsync(Req(bad), "admin"));
        // معتبر: ذخیره و استفاده (۱۰۴۴ انبار فلوی مرکزی است و دو فلو یک انبار نمی‌توانند داشته باشند؛ اینجا شعبه‌ی ۱۱)
        var org11 = ErpStatusFlowConfig.Defaults(); org11.Flow(ErpStatusFlowConfig.Org)!.FacilityId = 11;
        Assert.Null(await svc.SaveAsync(Req(org11), "admin"));
        var s = await svc.GetAsync();
        Assert.Equal(11, s.ErpStatusFlows!.Flow(ErpStatusFlowConfig.Org)!.FacilityId);
        Assert.False((await svc.GetForUiAsync()).ErpStatusFlowsDefault);
        Assert.Null(await svc.SaveAsync(Req(null), "admin")); // null = قبلی
        Assert.Equal(11, (await svc.GetAsync()).ErpStatusFlows!.Flow(ErpStatusFlowConfig.Org)!.FacilityId);
        // مقدار خراب در جدول → پیش‌فرض‌ها
        db.AppSettings.Single(r => r.Key == nameof(PricingSettings.ErpStatusFlows)).Value = "{\"flows\":[{\"key\":\"x\"}]}";
        await db.SaveChangesAsync();
        Assert.Null((await svc.GetAsync()).ErpStatusFlows);
        Assert.True((await svc.GetForUiAsync()).ErpStatusFlowsDefault);
        db.AppSettings.Single(r => r.Key == nameof(PricingSettings.ErpStatusFlows)).Value = "not json";
        await db.SaveChangesAsync();
        Assert.Null((await svc.GetAsync()).ErpStatusFlows);
        // UI فرم را می‌فرستد (اجرای پس‌زمینه با تنظیم: BackgroundRun_UsesSavedFlowSetting_NotDefault)
        var app = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "app.js"));
        Assert.Contains("erpStatusFlows: esfForm()", app);
        Assert.Contains("id=\"s-esf\"", File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "index.html")));
    }

    [Fact]
    public async Task SupplierLock_NotReadableFromErp_Mrp()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3());
        var mrp = Flow(p, "mrp");
        Assert.Equal(3, mrp.No);
        var lockStep = mrp.Steps.Single(s => s.No == 3);
        Assert.Equal(ErpFlowStepStates.Unknown, lockStep.State);
        Assert.Equal("از ERP قابل خواندن نیست", lockStep.Caption);
        Assert.Equal(ErpFlowStepStates.None, mrp.Steps.Single(s => s.No == 2).State); // سفارش خرید نیست
        Assert.Contains("از ERP قابل خواندن نیست", File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js")));
    }

    [Fact]
    public async Task Sales_ChannelsUnset_HiddenWithNotSet_ThenFromSettings_BomKindsAndBranchesWithoutSales()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3());
        var s = p.Sales!;
        var ch = s.Kpis.Single(k => k.Key == "channels");
        Assert.Null(ch.Value);
        Assert.Equal("تنظیم نشده", ch.Note);
        Assert.Equal(2, s.Kpis.Single(k => k.Key == "salesIssuances").Value);
        var boms = s.Kpis.Single(k => k.Key == "salesBoms");
        Assert.Equal(2, boms.Value);
        Assert.Equal(new int?[] { 1, 1 }, boms.Parts.Select(x => x.Count).ToArray()); // با برنامه / هنگام تقاضا
        var final = s.Bars.Single(b => b.Key == "finalByBom");
        Assert.Equal(3, final.Total);
        Assert.Equal(new int?[] { 1, 1, 1 }, final.Parts.Select(x => x.Count).ToArray());
        var items = s.Bars.Single(b => b.Key == "salesItemsByBom");
        Assert.Equal((2, 1, 1), (items.Total, items.Parts[0].Count!.Value, items.Parts[1].Count!.Value));
        Assert.Equal(new[] { "انبار شعبه تجریش", "انبار شعبه سازمانی" }, s.NoSalesBranches.OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(3, s.Branches);
        var step3 = s.Steps.Single(x => x.No == 3);
        Assert.Equal((1, 3, ErpFlowStepStates.Partial), (step3.Value!.Value, step3.Of!.Value, step3.State));
        Assert.Equal(ErpFlowStepStates.None, s.Steps.Single(x => x.No == 1).State); // بدون قلم فروش

        var cfg = ErpStatusFlowConfig.Defaults(); cfg.Channels = new() { "اسنپ‌فود", "حضوری" };
        var p2 = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3(cfg));
        var ch2 = p2.Sales!.Kpis.Single(k => k.Key == "channels");
        Assert.Equal(2, ch2.Value);
        Assert.Equal(new[] { "اسنپ‌فود", "حضوری" }, ch2.Parts.Select(x => x.Label).ToArray());
    }

    [Fact]
    public async Task BigMonth_450Plans_400RowsAndNotice_220PlansUnder60KB()
    {
        var erp = Erp3().Erp;
        for (var i = 0; i < 444; i++)
        {
            var p = Plan("2026-11-0" + (1 + i % 9), 6, "مرکزی - اصلی", i % 2 == 0 ? "ناهار" : "شام", (600 + i % 20, 1m), (700, 2m));
            erp.Doc(ErpDocKind.Plans, p);
        }
        var big = await ErpStatusReportComputer.ComputeAsync(erp, Opt3());
        Assert.Equal(450, big.PlanFlow!.TotalPlans);
        Assert.Equal(ErpStatusPlanFlowSection.MaxRows, big.PlanFlow.Rows.Count);
        Assert.Equal(450, big.PlanFlow.Lines.Sum(l => l.Plans)); // جدول خطوط همه‌ی برنامه‌ها را می‌شمارد
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("F.totalPlans > F.rows.length", js);
        using (var wb = new XLWorkbook(new MemoryStream(ErpStatusReportExcel.Build(big, "ریال"))))
            Assert.Contains(wb.Worksheet("فلو برنامه تولید").CellsUsed(), c => c.GetString().Contains("400 برنامه‌ی اول از 450"));

        // اندازه: ماه ۲۲۰ برنامه‌ای با زنجیره‌ی کامل و ۸ مقصد زیر حدود ۶۰ کیلوبایت JSON
        var x = new FakeErpReader();
        x.Facilities.Add(new ErpFacility { Id = 1044, Title = "انبار مرکزی", BranchTitle = "شعبه مرکزی" });
        for (var b = 0; b < 8; b++) x.Facilities.Add(new ErpFacility { Id = 100 + b, Title = "انبار شعبه " + b, BranchTitle = "شعبه " + b });
        for (var i = 0; i < 220; i++)
        {
            var d = "2026-10-" + (23 + i % 9);
            var p = Plan(d, 6 + i % 3, "مرکزی - اصلی", i % 2 == 0 ? "ناهار" : "شام", Enumerable.Range(0, 15).Select(k => (1000 + k, 1m)).ToArray());
            x.Doc(ErpDocKind.Plans, p);
            Chain(x, p, 1044, 1044);
            for (var b = 0; b < 8; b++)
            {
                var t = L(d, 2, 7, 1044, Enumerable.Range(0, 10).Select(k => (1000 + k, 1m)).ToArray()); t.DestinationFacilityId = 100 + b;
                if (i % 20 == 0) x.Doc(ErpDocKind.Issuances, t);
            }
        }
        var month = await ErpStatusReportComputer.ComputeAsync(x, new ErpStatusComputeOptions { From = Aban.From, To = Aban.To, Today = Today, CentralFacilityId = 1044, BranchFacilityIds = Enumerable.Range(100, 8).ToHashSet() });
        Assert.Equal(220, month.PlanFlow!.Rows.Count);
        Assert.True(month.PlanFlow.Rows.All(r => r.Dest is { Count: 8 }));
        var bytes = System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(month.PlanFlow, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.True(bytes < 60_000, "planFlow JSON = " + bytes);
    }

    [Fact]
    public async Task OldSnapshot_Version2_NewSectionsAskForRecompute()
    {
        var old = new ErpStatusPayload { PeriodType = "month", From = "2026-09-23", To = "2026-10-22", Version = ErpStatusPayloadVersions.Phase2 };
        var back = ErpStatusReportStore.Read(ErpStatusReportStore.Write(old))!;
        Assert.Null(back.PlanFlow);
        Assert.Null(back.FlowDiagram);
        using var wb = new XLWorkbook(new MemoryStream(ErpStatusReportExcel.Build(back, "ریال")));
        foreach (var sheet in new[] { "فلو تراکنش‌ها", "فلو برنامه تولید", "فلوهای هدف", "ماژول فروش" })
            Assert.Contains(wb.Worksheet(sheet).CellsUsed(), c => c.GetString().Contains("دوباره محاسبه کنید"));
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("(p.version || 0) >= 3", js);
        foreach (var f in new[] { "renderDiagram", "renderPlanFlow", "renderTargets", "renderSales" })
            Assert.Contains("function " + f + "(p)", js);
        Assert.Contains("!isV3(p)", js);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Viewer_DiagramWithoutAmount()
    {
        var x = Erp3();
        var inv = L("2026-10-26", 2, 0, 0, (10, 1m)); inv.Total = 12345m; inv.Supplier = 7;
        x.Erp.Doc(ErpDocKind.PurchaseInvoices, inv);
        var (sp, runs) = Runs(x.Erp);
        using var _ = sp;
        await Finish(runs.Start(Aban, "admin"));
        JsonElement Node(JsonElement payload) => payload.GetProperty("flowDiagram").GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("key").GetString() == "invoices");
        var admin = (await ReportJson(runs, Aban, Roles.Admin)).GetProperty("payload");
        Assert.Equal(12345m, Node(admin).GetProperty("amount").GetDecimal());
        var viewer = (await ReportJson(runs, Aban, Roles.Viewer)).GetProperty("payload");
        Assert.Equal(JsonValueKind.Null, Node(viewer).GetProperty("amount").ValueKind);
        Assert.Equal(1, Node(viewer).GetProperty("count").GetInt32());
        // ماتریس فشرده: نام‌های کوتاه
        var row = viewer.GetProperty("planFlow").GetProperty("rows")[0];
        Assert.True(row.TryGetProperty("i", out var _i) && row.TryGetProperty("l", out var _l));
        Assert.False(row.TryGetProperty("id", out var _id));
        using var db = Db();
        var file = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(await Controller(db, runs, Roles.Viewer).Excel("month", "2026-10-23", "2026-11-21", default));
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        Assert.DoesNotContain(wb.Worksheet("فلو تراکنش‌ها").CellsUsed(), c => c.GetString().Contains("مبلغ"));
    }

    // ------------------------------------------------------------------ بخش ۲، ترتیب صفحه، چاپ

    [Fact]
    public async Task Diagram_ThreeBands_CountsFromPhase1And2Data_SolidAndDashedEdges()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3());
        var g = p.FlowDiagram!;
        Assert.Equal(new[] { ErpFlowBands.Buy, ErpFlowBands.Plan, ErpFlowBands.Dist }, g.Nodes.Select(n => n.Band).Distinct().ToArray());
        int? C(string k) => g.Nodes.Single(n => n.Key == k).Count;
        Assert.Equal(6, C("plans"));
        Assert.Equal(6, C("productions"));
        Assert.Equal(6, C("productionReceipts"));
        Assert.Equal(6, C("consumption"));
        Assert.Equal(1, C("transfers"));
        Assert.Equal(3, C("bom"));
        Assert.Equal(2, C("otherIssuances")); // ۲ حواله‌ی فروش
        var e = g.Edges.Single(x => x.From == "productions" && x.To == "productionReceipts");
        Assert.False(e.Logical);
        Assert.Equal(6, e.Count);
        Assert.True(g.Edges.Single(x => x.From == "bom").Logical);
        Assert.All(g.Edges, x => Assert.Contains(g.Nodes, n => n.Key == x.From));
    }

    [Fact]
    public void Ui_Phase3Sections_InTemplateOrder_SvgPrintLandscapeAndPhoneScroll()
    {
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "index.html"));
        var order = new[] { 1, 2, 3, 4, 5, 6, 7, 8 }.Select(i => html.IndexOf("id=\"es-s" + i + "\"", StringComparison.Ordinal)).ToArray();
        Assert.All(order, i => Assert.True(i > 0));
        Assert.Equal(order.OrderBy(i => i), order);
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("<svg class=\"es-dg\"", js);
        Assert.Contains("@page es-land{size:A4 landscape", js);
        Assert.Contains("p.hasAmounts && n.amount != null", js);
        var css = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "css", "app.css"));
        Assert.Contains("body.print-es #es-s4{page:es-land", css);
        Assert.Contains(".es-pm-wrap{overflow:auto", css);
        Assert.Contains(".es-dg-wrap{overflow-x:auto", css);
        Assert.Contains("تعریف فلوها پیش‌فرض است", js);
    }

    // ------------------------------------------------------------------ پیگیری بازبینی

    [Fact]
    public async Task BackgroundRun_UsesSavedFlowSetting_NotDefault()
    {
        var cfg = ErpStatusFlowConfig.Defaults();
        cfg.Flow(ErpStatusFlowConfig.Org)!.FacilityId = 1044;
        var (sp, runs) = Runs(Erp3().Erp, new PricingSettings { ReferenceFacilityId = 1044, ErpStatusFlows = cfg });
        using var _ = sp;
        Assert.Equal(RunStatuses.Succeeded, (await Finish(runs.Start(Aban, "admin"))).Status);
        using var db = Db();
        var p = ErpStatusReportStore.Read(db.ErpStatusReports.Single().Payload)!;
        Assert.False(p.FlowsDefault);
        Assert.Equal(1044, p.FlowConfig!.Flow(ErpStatusFlowConfig.Org)!.FacilityId);
        Assert.Equal(0, Rule12(p).Value);
        Assert.Equal(ErpFlowStepStates.Done, Flow(p, ErpStatusFlowConfig.Org).Steps.Single(s => s.No == 3).State);
    }

    [Fact]
    public async Task ReceiptWithoutPlanId_LinkedThroughProductionPairing_CountedAndFlagged()
    {
        var x = Erp3();
        var plan = Plan("2026-11-01", 9, "سازمانی - اصلی", "ناهار", (210, 2m));
        x.Erp.Doc(ErpDocKind.Plans, plan);
        var cons = L("2026-11-01", 2, 1, 41, (900, 1m)); cons.ProductionPlanId = plan.Id;
        var prod = L("2026-11-01", 2, 0, 8, (210, 2m)); prod.RelatedToPlanId = plan.Id;
        var rec = L("2026-11-01", 2, 5, 1044, (210, 2m)); // بدون productionPlanId
        x.Erp.Doc(ErpDocKind.Issuances, cons).Doc(ErpDocKind.Productions, prod).Doc(ErpDocKind.Receipts, rec);
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var row = p.PlanFlow!.Rows.Single(r => r.Id == plan.Id);
        Assert.Equal((2, 1044), (row.Rec, row.RecFacility));
        Assert.True(row.RecWrong);
        Assert.Equal((3, 6), (Rule12(p).Value!.Value, Rule12(p).Of!.Value));
        Assert.Contains("3 از 3 رسید سازمانی در انبار مرکزی", Rule12(p).Details);
    }

    [Fact]
    public async Task SalesStep1_SomeBranchesPartial_AllBranchesDone()
    {
        ErpDocHeader Item(string branch) { var d = L("2026-10-28", 0, 0, 0); d.Items = null; d.BranchTitle = branch; d.ProductFeatureApplicabilityId = 310; d.Qty = 1m; return d; }
        var x = Erp3();
        x.Erp.Doc(ErpDocKind.SalesItems, Item("شعبه شمرون بورانی"));
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var st = p.Sales!.Steps.Single(s => s.No == 1);
        Assert.Equal((1, 3, ErpFlowStepStates.Partial), (st.Value!.Value, st.Of!.Value, st.State));
        x.Erp.Doc(ErpDocKind.SalesItems, Item("شعبه سازمانی")).Doc(ErpDocKind.SalesItems, Item("شعبه تجریش"));
        p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        st = p.Sales!.Steps.Single(s => s.No == 1);
        Assert.Equal((3, 3, ErpFlowStepStates.Done), (st.Value!.Value, st.Of!.Value, st.State));
        // مرحله‌ی ۲ فقط حواله‌های فروش انبار شعب (۴۲ شعبه است)
        Assert.Equal((2, 2), (p.Sales.Steps.Single(s => s.No == 2).Value!.Value, p.Sales.Steps.Single(s => s.No == 2).Of!.Value));
    }

    [Fact]
    public async Task SalesStep2_NonBranchSalesIssuance_ExcludedAndMentioned()
    {
        var x = Erp3();
        x.Erp.Doc(ErpDocKind.Issuances, L("2026-10-29", 2, 9, 1044, (310, 1m)));
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var st = p.Sales!.Steps.Single(s => s.No == 2);
        Assert.Equal((2, 2), (st.Value!.Value, st.Of!.Value));
        Assert.Contains("1 حواله‌ی فروش از انبار غیرشعبه", st.Caption);
    }

    [Fact]
    public async Task DiagramEdges_CarrySection1LinkedCounts()
    {
        var x = Erp2();
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        var g = p.FlowDiagram!;
        Assert.Equal(Doc(p, "receiptInvoice").Linked, g.Edges.Single(e => e.From == "purchaseReceipts" && e.To == "invoices").Count);
        Assert.Equal(Doc(p, "transferReceipt").Linked, g.Edges.Single(e => e.From == "transfers" && e.To == "transferReceipts").Count);
        Assert.NotNull(g.Edges.Single(e => e.From == "transfers" && e.To == "transferReceipts").Count);
    }

    [Fact]
    public async Task PlansNotRead_Section5KeepsMrp_Flows1And2Unknown()
    {
        var x = Erp3();
        x.Erp.DocErrors[ErpDocKind.Plans] = new ErpException("یافت نشد", 404, "");
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        Assert.NotNull(p.TargetFlows);
        Assert.Contains(p.TargetFlows!.Flows, f => f.Key == "mrp");
        foreach (var key in new[] { ErpStatusFlowConfig.Shemroon, ErpStatusFlowConfig.Org })
            Assert.All(Flow(p, key).Steps, s => Assert.Equal(ErpFlowStepStates.Unknown, s.State));
        Assert.Null(p.PlanFlow);
    }

    [Fact]
    public async Task BomEnumMissing_SalesBomKpiNull()
    {
        var x = Erp3();
        x.Erp.Enums.Remove(ErpStatusReportComputer.EnumBomType);
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt3());
        var k = p.Sales!.Kpis.Single(k => k.Key == "salesBoms");
        Assert.Null(k.Value);
        Assert.Equal("نوع BOM از ERP خوانده نشد", k.Note);
        Assert.Null(p.Sales.Kpis.Single(k => k.Key == "finalProducts").Value);
        Assert.DoesNotContain(p.Sales.Bars, b => b.Key is "finalByBom" or "salesItemsByBom");
    }

    [Fact]
    public async Task Settings_UnchangedUnknownWarehouse_SaveOk_ExcludedOverlapRejected_SharedWarehouseAllowed()
    {
        using var db = Db();
        var svc = new SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        SettingsUpdateRequest Req(ErpStatusFlowConfig? c, decimal markup = 0) => new() { ErpBaseUrl = "", TypeRaw = "1", TypeSemi = "2", TypeFinal = "3", NightlyTime = "06:00", DefaultMarkupPct = markup, ErpStatusFlows = c };
        ErpStatusFlowConfig With777() { var c = ErpStatusFlowConfig.Defaults(); c.Flows[1].FacilityId = 777; return c; }
        Assert.Null(await svc.SaveAsync(Req(With777()), "admin")); // هنوز گزارشی نیست: هر شناسه‌ی مثبت
        var (sp, runs) = Runs(Erp3().Erp);
        using var _ = sp;
        await Finish(runs.Start(Aban, "admin"));
        // ذخیره‌ی تنظیم دیگر با همان فلوها (۷۷۷ در گزارش نیست ولی عوض نشده) → موفق
        Assert.Null(await svc.SaveAsync(Req(With777(), 5), "admin"));
        var changed = With777(); changed.Flows[1].FacilityId = 778;
        Assert.Contains("778", await svc.SaveAsync(Req(changed), "admin"));
        var overlap = ErpStatusFlowConfig.Defaults(); overlap.ExcludedFacilities = new() { 41 };
        Assert.Contains("سایر", await svc.SaveAsync(Req(overlap), "admin"));
        // دو فلو می‌توانند یک انبار داشته باشند (مثل ردیف «انبار فلو ۲ به ۱۰۴۴» در طرح)
        var shared = ErpStatusFlowConfig.Defaults(); shared.Flows[1].FacilityId = 1044;
        Assert.Null(await svc.SaveAsync(Req(shared), "admin"));
    }

    [Fact]
    public async Task UndatedPlanDay_IsNull_SampleFromEmittedRows()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp3().Erp, Opt3());
        var json = JsonSerializer.Serialize(p.PlanFlow, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"d\":0", JsonSerializer.Serialize(new ErpStatusPlanRow { Day = 0 }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.DoesNotContain("\"d\"", JsonSerializer.Serialize(new ErpStatusPlanRow { Day = null }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Contains(p.PlanFlow!.Rows, r => r.Id == p.PlanFlow.SamplePlanId);
        Assert.NotEmpty(json);
    }
}
