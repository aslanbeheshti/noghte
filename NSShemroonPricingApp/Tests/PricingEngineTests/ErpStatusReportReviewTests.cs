using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.ErpClient;

namespace PricingEngineTests;

/// <summary>«گزارش وضعیت ERP»: تست‌های پیگیری بازبینی (سطرهای صورتحساب، طبقه‌بندی انبار، صفحه‌بندی، تاریخ سند، مقایسه).</summary>
public partial class ErpStatusReportTests
{
    private static ErpStatusComputeOptions Opt(int? central = 1044, params int[] branchFacilities)
        => new() { From = Aban.From, To = Aban.To, Today = Today, CentralFacilityId = central, BranchFacilityIds = branchFacilities.ToHashSet() };

    private sealed class SyncProgress : IProgress<PricingProgress>
    {
        private readonly Action<PricingProgress> _a;
        public SyncProgress(Action<PricingProgress> a) => _a = a;
        public void Report(PricingProgress value) => _a(value);
    }

    [Fact]
    public async Task PurchaseInvoiceLines_FetchedFromDetailsWhenListHasNoItems()
    {
        var erp = Erp();
        foreach (var inv in erp.Docs[ErpDocKind.PurchaseInvoices])
        {
            inv.Items = null;
            erp.InvoiceDetails[inv.Id] = new ErpPurchaseInvoice { Id = inv.Id, Items = Enumerable.Range(0, 3).Select(i => new ErpPurchaseInvoiceItem { Id = i }).ToList() };
        }
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12));
        Assert.Equal(6, p.Tiles.PurchaseInvoiceLines);
        Assert.Equal(6, p.OtherDocs.Single(d => d.Key == "purchaseInvoices").Lines);
        Assert.Equal(2, erp.InvoiceDetailCalls.Count);
        Assert.Empty(p.Warnings);
    }

    [Theory]
    [InlineData(true)]   // پاسخ جزئیات ناخوانا (JsonException)
    [InlineData(false)]  // جزئیات نیست (null)
    public async Task PurchaseInvoiceLines_OneBadDetail_LinesUnknownWithWarning_RunSucceeds(bool malformed)
    {
        var erp = Erp();
        var invs = erp.Docs[ErpDocKind.PurchaseInvoices];
        foreach (var inv in invs)
        {
            inv.Items = null;
            erp.InvoiceDetails[inv.Id] = new ErpPurchaseInvoice { Id = inv.Id, Items = new() { new ErpPurchaseInvoiceItem() } };
        }
        if (malformed) erp.InvoiceDetailErrors[invs[0].Id] = new JsonException("bad");
        else erp.InvoiceDetails[invs[0].Id] = null;
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12));
        Assert.Null(p.Tiles.PurchaseInvoiceLines);
        Assert.Contains(p.Warnings, w => w.Contains("سطرهای برخی صورتحساب‌های خرید"));
        Assert.Equal(2, p.Tiles.PurchaseInvoices);

        var (sp, runs) = Runs(erp);
        using var _ = sp;
        Assert.Equal(RunStatuses.Succeeded, (await Finish(runs.Start(Aban, "admin"))).Status);
    }

    [Fact]
    public async Task PurchaseInvoiceLines_TooManyWithoutItems_NoDetailFetch_Warning()
    {
        var erp = Erp();
        erp.Docs[ErpDocKind.PurchaseInvoices].Clear();
        for (var i = 0; i < ErpStatusReportComputer.MaxInvoiceDetailFetches + 1; i++)
        {
            var d = D("2026-10-25", 2, total: 1m, supplier: 7);
            d.Items = null;
            erp.Doc(ErpDocKind.PurchaseInvoices, d);
        }
        var steps = new List<PricingProgress>();
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12), new SyncProgress(steps.Add));
        Assert.Empty(erp.InvoiceDetailCalls);
        Assert.Null(p.Tiles.PurchaseInvoiceLines);
        Assert.Contains(p.Warnings, w => w.Contains("سقف"));
        Assert.All(steps, x => Assert.True(x.Done <= x.Total));
    }

    [Fact]
    public async Task Progress_NeverExceedsTotal_WhenDetailStepRuns()
    {
        var erp = Erp();
        foreach (var inv in erp.Docs[ErpDocKind.PurchaseInvoices]) { inv.Items = null; erp.InvoiceDetails[inv.Id] = new ErpPurchaseInvoice { Id = inv.Id, Items = new() }; }
        var steps = new List<PricingProgress>();
        await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12), new SyncProgress(steps.Add));
        Assert.All(steps, x => Assert.True(x.Done <= x.Total, x.Done + "/" + x.Total));
        Assert.Equal(19, steps[^1].Total);
        Assert.Equal(steps[^1].Total, steps[^1].Done);
    }

    [Fact]
    public async Task NoCentralFacility_BranchesFromDboBranches()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp(), Opt(null, 11));
        var kinds = p.Facilities!.ToDictionary(f => f.Id, f => f.Kind);
        Assert.Equal(ErpFacilityKinds.Branch, kinds[11]);
        Assert.Equal(ErpFacilityKinds.Other, kinds[12]);
        Assert.Equal(ErpFacilityKinds.Other, kinds[1044]);
        Assert.Equal(ErpFacilityKinds.Other, kinds[45]);
        Assert.Equal(2, p.TransferDestinations!.Branches);
        Assert.Equal(2, p.TransferDestinations.Other);
    }

    [Fact]
    public async Task CentralSet_UnmappedFacilityIsOther_DuplicateFacilityIdsTolerated()
    {
        var erp = Erp();
        erp.Facilities.Add(new ErpFacility { Id = 11, Title = "انبار شعبه تجریش", BranchTitle = "شعبه تجریش" }); // تکراری
        erp.Facilities.Add(new ErpFacility { Id = 99, Title = "سایت بی‌شعبه", BranchTitle = "" });
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11));
        var kinds = p.Facilities!.ToDictionary(f => f.Id, f => f.Kind);
        Assert.Equal(ErpFacilityKinds.Central, kinds[1044]);
        Assert.Equal(ErpFacilityKinds.Production, kinds[45]);
        Assert.Equal(ErpFacilityKinds.Branch, kinds[11]);
        Assert.Equal(ErpFacilityKinds.Other, kinds[12]); // در dbo.Branches نیست
        Assert.Equal(ErpFacilityKinds.Other, kinds[99]);
        Assert.Equal(5, p.Facilities.Count);
        Assert.Equal(2, p.TransferDestinations!.Branches);
    }

    [Fact]
    public async Task DocsWithoutFacility_OrUndated_AreCountedInWarnings()
    {
        var erp = Erp();
        var nf = D("2026-10-25", 2, 1); nf.FacilityId = null;
        erp.Doc(ErpDocKind.Receipts, nf);
        var nd = D("2026-10-25", 2, 1); nd.OccuredOn = null;
        erp.Doc(ErpDocKind.Receipts, nd);
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12));
        Assert.Contains(p.Warnings, w => w.StartsWith("1 رسید/حواله انبار نداشت"));
        Assert.Contains(p.Warnings, w => w.StartsWith("1 سند در «رسیدها» تاریخ خالی"));
        Assert.Equal(11, p.Tiles.Receipts);
    }

    [Fact]
    public async Task PositiveStock_KeyedByPfa_InBothSections_NullPfaSkipped()
    {
        var erp = Erp();
        erp.AllInventory.Add(new ErpInventoryItem { Id = 4, FacilityId = 1044, PfaId = 11, ProductId = 1, OnHandQty = 2 }); // همان کالا، PFA دیگر
        erp.AllInventory.Add(new ErpInventoryItem { Id = 5, FacilityId = 1044, PfaId = null, ProductId = 3, OnHandQty = 2 });
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12));
        var inv = p.MasterData.Single(m => m.Key == "inventory");
        Assert.Equal(2, inv.Parts.Single(x => x.Label == "کالا (PFA) دارای موجودی مثبت").Count);
        Assert.Equal(2, p.Stock!.Single(s => s.FacilityId == 1044).PositiveItems);
    }

    [Fact]
    public async Task TruncatedList_GivesPersianWarning()
    {
        var erp = Erp();
        erp.Truncated.Add("issuances");
        var p = await ErpStatusReportComputer.ComputeAsync(erp, Opt(1044, 11, 12));
        Assert.Contains(p.Warnings, w => w.Contains("«issuances»") && w.Contains("سقف صفحه"));

        // خواننده‌ی واقعی: صفحه‌ی پر در سقف صفحه = ناقص
        var page = "{\"succeeded\":true,\"result\":{\"totalItems\":5000,\"items\":[" + string.Join(",", Enumerable.Range(1, 500).Select(i => "{\"id\":" + i + "}")) + "]}}";
        var reader = new ErpReader(new StubClient(_ => page)) { MaxPages = 2 };
        await reader.GetMasterListAsync(ErpMasterKind.Barcodes);
        Assert.Equal(new[] { "barcodes" }, reader.TruncatedLists);
        var small = new ErpReader(new StubClient(_ => "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":1}]}}")) { MaxPages = 2 };
        await small.GetMasterListAsync(ErpMasterKind.Barcodes);
        Assert.Empty(small.TruncatedLists);
    }

    [Fact]
    public async Task Reader_DocDatePerKind_PlansInvoicesRequirements()
    {
        // occuredOn خالی یا روز دیگر؛ تاریخ شمارش date (برنامه/صورتحساب) یا creationDate (نیازمندی)
        string Body(string dateField) => "{\"succeeded\":true,\"result\":{\"totalItems\":2,\"items\":[" +
            "{\"id\":1,\"occuredOn\":\"2026-09-01T10:00:00\"," + dateField + ":\"2026-10-25T00:00:00\"}," +
            "{\"id\":2," + dateField + ":\"2026-09-01T00:00:00\",\"occuredOn\":\"2026-10-25T10:00:00\"}]}}";
        var plans = await new ErpReader(new StubClient(_ => Body("\"date\""))).GetDocumentsAsync(ErpDocKind.Plans, Aban.From, Aban.To);
        Assert.Equal(new[] { 1 }, plans.Select(d => d.Id));
        var invoices = await new ErpReader(new StubClient(_ => Body("\"date\""))).GetDocumentsAsync(ErpDocKind.PurchaseInvoices, Aban.From, Aban.To);
        Assert.Equal(new[] { 1 }, invoices.Select(d => d.Id));
        var reqs = await new ErpReader(new StubClient(_ => Body("\"creationDate\""))).GetDocumentsAsync(ErpDocKind.Requirements, Aban.From, Aban.To);
        Assert.Equal(new[] { 1 }, reqs.Select(d => d.Id));
        var plansNoOcc = await new ErpReader(new StubClient(_ => "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":3,\"date\":\"2026-10-25T00:00:00\"}]}}"))
            .GetDocumentsAsync(ErpDocKind.Plans, Aban.From, Aban.To);
        Assert.Equal(new[] { 3 }, plansNoOcc.Select(d => d.Id));
        var receipts = await new ErpReader(new StubClient(_ => Body("\"date\""))).GetDocumentsAsync(ErpDocKind.Receipts, Aban.From, Aban.To);
        Assert.Equal(new[] { 2 }, receipts.Select(d => d.Id));

        // بدون تاریخ: شمرده و گزارش می‌شود؛ id صفر تکراری حساب نمی‌شود
        var undated = await new ErpReader(new StubClient(_ => "{\"succeeded\":true,\"result\":{\"totalItems\":3,\"items\":[" +
            "{\"id\":0,\"date\":\"2026-10-25\"},{\"id\":0,\"date\":\"2026-10-26\"},{\"id\":5,\"date\":null}]}}")).GetDocumentsAsync(ErpDocKind.Plans, Aban.From, Aban.To);
        Assert.Equal(2, undated.Count);
        Assert.Equal(1, undated.Undated);
    }

    [Fact]
    public async Task Reader_MasterLists_PathsAndDedupe()
    {
        var client = new StubClient(path => path.Split('?')[0] switch
        {
            "productcategries" => "{\"succeeded\":true,\"result\":{\"totalItems\":2,\"items\":[{\"id\":1,\"title\":\"الف\"},{\"id\":2,\"title\":\"ب\"}]}}",
            "unit-of-measures" => "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":1,\"title\":\"کیلوگرم\"}]}}",
            "barcodes" or "product-features" or "parties" => "{\"succeeded\":true,\"result\":{\"totalItems\":3,\"items\":[{\"id\":1},{\"id\":1},{\"id\":2}]}}",
            "inventory-items" => "{\"succeeded\":true,\"result\":{\"totalItems\":4,\"items\":[{\"id\":null,\"facilityId\":1},{\"facilityId\":2},{\"id\":7},{\"id\":7}]}}",
            _ => throw new InvalidOperationException(path)
        });
        var reader = new ErpReader(client);
        Assert.Equal(2, (await reader.GetMasterListAsync(ErpMasterKind.Categories)).Count);
        Assert.Single(await reader.GetMasterListAsync(ErpMasterKind.Units));
        Assert.Equal(2, (await reader.GetMasterListAsync(ErpMasterKind.Barcodes)).Count);
        Assert.Equal(2, (await reader.GetMasterListAsync(ErpMasterKind.ProductFeatures)).Count);
        Assert.Equal(2, (await reader.GetPartiesAsync()).Count);
        Assert.Equal(3, (await reader.GetAllInventoryItemsAsync()).Count); // دو ردیف بی‌شناسه می‌مانند
        Assert.Contains("productcategries", client.Paths);
        Assert.Contains("unit-of-measures", client.Paths);
        Assert.Contains(client.Paths, x => x.StartsWith("barcodes?SortDirection=2&SortPropertyName=Id&PageNo=1&PageSize=500"));
        Assert.Contains(client.Paths, x => x.StartsWith("product-features?PageNo=1&PageSize=500")); // بدون مرتب‌سازی (ERP رد می‌کند)
        Assert.Contains(client.Paths, x => x.StartsWith("parties?SortDirection=2&SortPropertyName=Id&PageNo=1"));
        Assert.Contains(client.Paths, x => x.StartsWith("inventory-items?SortDirection=2&SortPropertyName=Id&PageNo=1"));

        // JSON بدشکل → خطای غیرکلی (هشدار همان بخش، نه شکست اجرا)
        var bad = new ErpReader(new StubClient(_ => "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[{\"id\":\"x\"}]}}"));
        Assert.False((await Assert.ThrowsAsync<ErpException>(() => bad.GetMasterListAsync(ErpMasterKind.Barcodes))).IsFatal);
        Assert.False((await Assert.ThrowsAsync<ErpException>(() => bad.GetPartiesAsync())).IsFatal);
        Assert.False((await Assert.ThrowsAsync<ErpException>(() => bad.GetAllInventoryItemsAsync())).IsFatal);
    }

    [Fact]
    public async Task Compare_CarriesCompletenessOfBothSides_AndOutOfRangeDatesAre400()
    {
        var (sp, runs) = Runs(Erp());
        using var _ = sp;
        await Finish(runs.Start(Mehr, "admin"));
        await Finish(runs.Start(Aban, "admin"));
        var cmp = (await ReportJson(runs, Aban)).GetProperty("compare");
        Assert.True(cmp.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("2026-11-14", cmp.GetProperty("dataThrough").GetString());
        Assert.False(cmp.GetProperty("baseIsCurrent").GetBoolean());
        Assert.Equal("2026-10-22", cmp.GetProperty("baseDataThrough").GetString());

        using var db = Db();
        var ctl = Controller(db, runs, Roles.Admin);
        Assert.IsType<BadRequestObjectResult>(ctl.Compute(new ErpStatusComputeRequest { Type = "month", From = "0622-03-22", To = "0622-04-21" }));
        Assert.IsType<BadRequestObjectResult>(await ctl.Report("range", "1999-12-31", "2000-01-05", default));
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("مقایسه‌ی دوره‌ی ناقص", js);
        Assert.Contains("هنگام محاسبه ناقص بوده", js);
        Assert.Contains("'erp-status-' + p.periodType + '-'", js);
        Assert.Contains("sel.type !== p.type || sel.from !== p.from || sel.to !== p.to", js);
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "index.html"));
        Assert.Contains("در حال محاسبه…", html);
    }

    [Fact]
    public async Task ViewerSeesRunningStatus_WhileComputing()
    {
        var erp = Erp();
        var (sp, runs) = Runs(erp);
        using var _ = sp;
        await Finish(runs.Start(Mehr, "admin"));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        erp.DocsGate = gate.Task;
        var job = runs.Start(Mehr, "admin");
        for (var i = 0; i < 1500; i++)
        {
            using var db = Db();
            if (db.ErpStatusReports.Single().Status == ErpStatusReportStatuses.Running) break;
            await Task.Delay(10);
        }
        var json = await ReportJson(runs, Mehr, Roles.Viewer);
        Assert.Equal("running", json.GetProperty("status").GetString());
        gate.SetResult();
        await Finish(job);
    }
}
