using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.ErpClient;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-erp-status-report-phase2.md: بخش‌های ۱ (پیوند اسناد و درصد گپ)، ۷ (تحلیل گپ فرایندها) و ۱۴ (نکات قابل بررسی)
/// — یک تست به ازای هر ردیف جدول I/O، به‌اضافه‌ی معیار پذیرش، تنظیم آستانه‌ی دیرکرد، خواننده، اکسل و UI.
/// </summary>
public partial class ErpStatusReportTests
{
    private static int _p2;

    /// <summary>سند با سطرهای (PFA، مقدار)</summary>
    private static ErpDocHeader L(string date, int status, int purpose, int facility, params (int Pfa, decimal Qty)[] lines)
    {
        var id = 50000 + Interlocked.Increment(ref _p2);
        return new ErpDocHeader
        {
            Id = id, ReferenceNo = "REF-" + id, OccuredOn = date + "T10:00:00", Date = date + "T00:00:00", CreationDate = date + "T09:00:00",
            Status = status, Purpose = purpose, FacilityId = facility,
            Items = lines.Select(l => JsonSerializer.SerializeToElement(new { productFeatureApplicabilityId = l.Pfa, qty = l.Qty })).ToList()
        };
    }

    private sealed class P2
    {
        public FakeErpReader Erp = new();
        public List<ErpDocHeader> Purchase = new();
        public List<ErpDocHeader> Transfers = new();
        public ErpDocHeader Plan1 = null!, Plan2 = null!, Plan3 = null!;
    }

    /// <summary>
    /// داده‌ی جعلی فاز ۲ (آبان؛ امروز ۲۰۲۶-۱۱-۱۴، پنجره‌ی ۲۳ روزه از ۲۰۲۶-۱۰-۲۳):
    /// ۱۰ رسید خرید تأییدشده، ۸ تا در inventoryTransactions صورتحساب‌ها، ۱ از ۲ گپ مال امروز؛
    /// ۵ حواله‌ی انتقال تأییدشده، ۳ رسید با relatedToInventoryTransactionId، یکی از بی‌رسیدها ۴ روز پیش؛
    /// سند تولید {A:10,B:5} و رسید تولید هم‌روز با همان سطرها؛ برنامه A:10 و تولید A:8؛ رسید انتقال شعبه ۱۱ از روز چهارم؛ تعدیل در ۲ روز.
    /// </summary>
    private static P2 Erp2()
    {
        var x = new P2();
        var erp = x.Erp;
        erp.Facilities.AddRange(new[]
        {
            new ErpFacility { Id = 1044, Title = "انبار مرکزی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 45, Title = "انبار تولید غذای ایرانی", BranchTitle = "شعبه مرکزی" },
            new ErpFacility { Id = 11, Title = "انبار شعبه تجریش", BranchTitle = "شعبه تجریش" },
            new ErpFacility { Id = 12, Title = "انبار شعبه جردن", BranchTitle = "شعبه جردن" }
        });
        erp.Product(1, 1, "R1", "خام ۱", 1, "kg").Product(2, 2, "S1", "واسط ۱", 1, "kg").Product(3, 3, "F1", "نهایی ۱", 1, "kg").Product(4, 3, "F2", "نهایی ۲", 1, "kg");
        erp.BomInfos.Add(new ErpBomInfo { Id = 1, ProductFeatureApplicabilityId = 20, Type = 1 });
        erp.BomInfos.Add(new ErpBomInfo { Id = 2, ProductFeatureApplicabilityId = 30, Type = 1 });
        erp.Enums[ErpStatusReportComputer.EnumTxStatus] = new() { new() { Code = 1, Title = "موقت" }, new() { Code = 2, Title = "تایید شده" }, new() { Code = 4, Title = "ابطال شده" } };

        // ---------- رسید خرید ↔ صورتحساب ----------
        for (var i = 0; i < 8; i++) x.Purchase.Add(L("2026-10-25", 2, 1, 1044, (10, 5m)));
        x.Purchase.Add(L("2026-10-30", 2, 1, 1044, (10, 5m)));
        x.Purchase.Add(L("2026-11-14", 2, 1, 1044, (10, 5m))); // امروز
        foreach (var r in x.Purchase) erp.Doc(ErpDocKind.Receipts, r);
        for (var i = 0; i < 4; i++)
        {
            var inv = L("2026-10-26", 2, 0, 0, (10, 10m));
            inv.Total = 100m; inv.Supplier = 7;
            inv.InventoryTransactions = new() { new() { InventoryTransactionId = x.Purchase[2 * i].Id }, new() { InventoryTransactionId = x.Purchase[2 * i + 1].Id, ReferenceNo = x.Purchase[2 * i + 1].ReferenceNo } };
            erp.Doc(ErpDocKind.PurchaseInvoices, inv);
        }

        // ---------- حواله انتقال ↔ رسید انتقال ----------
        foreach (var d in new[] { "2026-10-24", "2026-10-25", "2026-10-26", "2026-11-10", "2026-11-14" })
        {
            var t = L(d, 2, 7, 1044, (30, 3m));
            t.DestinationFacilityId = 11;
            x.Transfers.Add(t);
            erp.Doc(ErpDocKind.Issuances, t);
        }
        foreach (var (t, d) in new[] { (x.Transfers[0], "2026-10-26"), (x.Transfers[1], "2026-10-27"), (x.Transfers[2], "2026-10-28") })
        {
            var r = L(d, 2, 4, 11, (30, 3m));
            r.RelatedToInventoryTransactionId = t.Id;
            erp.Doc(ErpDocKind.Receipts, r);
        }
        // حواله‌ی باطل‌شده که رسید تأییدشده دارد (قاعده‌ی ۳)
        var voided = L("2026-10-27", 4, 7, 1044, (30, 1m));
        erp.Doc(ErpDocKind.Issuances, voided);
        var vr = L("2026-10-28", 2, 4, 12, (30, 1m));
        vr.RelatedToInventoryTransactionId = voided.Id;
        erp.Doc(ErpDocKind.Receipts, vr);

        // ---------- برنامه، تولید، رسید تولید ----------
        x.Plan1 = L("2026-10-25", 3, 0, 8, (30, 10m), (20, 5m));
        x.Plan1.ProductionLineCode = 1; x.Plan1.ProductionLineDescription = "برنامه تولید -مرکزی - اصلی"; x.Plan1.StatusName = "آماده";
        x.Plan2 = L("2026-10-26", 3, 0, 8, (40, 10m));
        x.Plan2.ProductionLineCode = 1; x.Plan2.ProductionLineDescription = "مرکزی - اصلی"; x.Plan2.StatusName = "آماده";
        x.Plan3 = L("2026-10-27", 1, 0, 8, (40, 1m));
        x.Plan3.StatusName = "ثبت شده";
        erp.Doc(ErpDocKind.Plans, x.Plan1).Doc(ErpDocKind.Plans, x.Plan2).Doc(ErpDocKind.Plans, x.Plan3);
        var prod1 = L("2026-10-25", 2, 0, 8, (30, 10m), (20, 5m)); prod1.RelatedToPlanId = x.Plan1.Id;
        var prod2 = L("2026-10-26", 2, 0, 8, (40, 8m)); prod2.RelatedToPlanId = x.Plan2.Id;
        erp.Doc(ErpDocKind.Productions, prod1).Doc(ErpDocKind.Productions, prod2);
        var pr = L("2026-10-25", 2, 5, 1044, (20, 5m), (30, 10m)); pr.ProductionPlanId = x.Plan1.Id;
        erp.Doc(ErpDocKind.Receipts, pr);
        var cons = L("2026-10-25", 2, 1, 5, (10, 2m)); cons.ProductionPlanId = x.Plan1.Id;
        erp.Doc(ErpDocKind.Issuances, cons);
        // حواله‌ی موقت (قاعده‌ی ۴)
        erp.Doc(ErpDocKind.Issuances, L("2026-10-30", 1, 1, 5, (10, 1m)));

        // ---------- تعدیل در ۲ روز (رویدادی)، موجودی ----------
        erp.Doc(ErpDocKind.Adjustments, L("2026-10-24", 2, 1, 1044, (10, 1m))).Doc(ErpDocKind.Adjustments, L("2026-11-01", 2, 1, 1044, (10, 1m)));
        erp.AllInventory.AddRange(new[]
        {
            new ErpInventoryItem { Id = 1, FacilityId = 1044, PfaId = 10, ProductId = 1, OnHandQty = 5, AveragePrice = 0m },
            new ErpInventoryItem { Id = 2, FacilityId = 11, PfaId = 30, ProductId = 3, OnHandQty = 2, AveragePrice = 1000m }
        });
        return x;
    }

    private static ErpStatusComputeOptions Opt2(int late = 2) => new()
    {
        From = Aban.From, To = Aban.To, Today = Today, CentralFacilityId = 1044, BranchFacilityIds = new HashSet<int> { 11, 12 }, LateTransferDays = late
    };

    private static ErpStatusLinkRow Doc(ErpStatusPayload p, string key) => p.Links!.Docs.Single(d => d.Key == key);
    private static ErpStatusNote Note(ErpStatusPayload p, int no) => p.ReviewNotes!.Notes.Single(n => n.No == no);

    // ------------------------------------------------------------------ معیار پذیرش (از راه اجرای پس‌زمینه و گزارش ذخیره‌شده)

    [Fact]
    public async Task Phase2_Acceptance_AdminRecompute_LinksHeuristicLateBranchAndRules1And2()
    {
        var x = Erp2();
        var (sp, runs) = Runs(x.Erp);
        using var _ = sp;
        Assert.Equal(RunStatuses.Succeeded, (await Finish(runs.Start(Aban, "admin"))).Status);
        using var db = Db();
        var p = ErpStatusReportStore.Read(db.ErpStatusReports.Single().Payload)!;

        Assert.True(p.Version >= ErpStatusPayloadVersions.Phase2); // فاز ۳ نسخه را ۳ کرد
        Assert.Equal(2, p.LateTransferDays);
        var ri = Doc(p, "receiptInvoice");
        Assert.Equal((8, 10, 1), (ri.Linked!.Value, ri.Total!.Value, ri.Today!.Value));
        var tr = Doc(p, "transferReceipt");
        Assert.Equal((3, 5, 1, 4), (tr.Linked!.Value, tr.Total!.Value, tr.Late!.Value, tr.MaxDays!.Value));
        var heur = Doc(p, "productionReceipt");
        Assert.True(heur.Estimated);
        Assert.Equal(1, heur.Linked);
        var branch = p.ProcessGaps!.Rows.Single(r => r.Key == "transferReceipts-11");
        Assert.Equal(ErpProcessGroups.Late, branch.Group);
        Assert.Equal("2026-10-26", branch.FirstDate);
        Assert.Equal(2, Note(p, 1).Value);
        Assert.Equal(2, Note(p, 2).Value);
        Assert.Contains(Note(p, 2).Details, d => d.Contains("1 مورد «دیرکرد»"));
        // پیوند در حافظه: هیچ جزئیات صورتحسابی خوانده نشد (فهرست رسیدهای متصل را داد) و فیلتر NotInvoiced لازم نشد
        Assert.Empty(x.Erp.InvoiceDetailCalls);
        Assert.Equal(0, x.Erp.NotInvoicedCalls);
    }

    // ------------------------------------------------------------------ ردیف‌های جدول I/O

    [Fact]
    public async Task ReceiptToInvoice_EightOfTen_OneOfGapIsToday_Rule1IsTwo()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2());
        var ri = Doc(p, "receiptInvoice");
        Assert.Equal(8, ri.Linked); Assert.Equal(10, ri.Total); Assert.Equal(1, ri.Today);
        Assert.Contains("1 مورد", ri.Note);
        Assert.False(ri.Estimated);
        Assert.Equal(4, Doc(p, "invoiceReceipt").Linked);
        Assert.Equal(0, Doc(p, "receiptOrder").Linked);
        var n1 = Note(p, 1);
        Assert.Equal(2, n1.Value);
        Assert.Contains(n1.Details, d => d.Contains("مال امروز"));
        // ردیف‌ها: ۸ ردیف رسید وصل با همان مقدار (۲ رسید × ۵ = ۱۰ در هر صورتحساب)
        var lines = p.Links!.Lines.Single(l => l.Key == "receiptInvoiceLines");
        Assert.Equal((8, 10), (lines.Linked!.Value, lines.Total!.Value));
        var tile = p.Links.Tiles.Single(t => t.Key == "invoice");
        Assert.Equal((2, 10), (tile.Gap!.Value, tile.Total!.Value));
    }

    [Fact]
    public async Task TransferToReceipt_ThreeOfFive_OneLate_MaxFourDays_VoidedWithReceipt()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2());
        var tr = Doc(p, "transferReceipt");
        Assert.Equal(3, tr.Linked); Assert.Equal(5, tr.Total); Assert.Equal(1, tr.Late); Assert.Equal(4, tr.MaxDays);
        Assert.Equal(2, Note(p, 2).Value);
        Assert.Equal(1, Note(p, 3).Value);
        Assert.Equal("bad", Note(p, 3).Level);
        var lines = p.Links!.Lines.Single(l => l.Key == "transferLines");
        Assert.Equal((3, 5), (lines.Linked!.Value, lines.Total!.Value));
        // رسید انتقال ← حواله: همه با شناسه
        var back = Doc(p, "receiptTransfer");
        Assert.Equal(back.Total, back.Linked);
    }

    [Fact]
    public async Task ThresholdChange_SameIssuanceNotLateAfterRecompute()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2(late: 5));
        Assert.Equal(0, Doc(p, "transferReceipt").Late);
        Assert.Equal(5, p.LateTransferDays);
        Assert.Contains(Note(p, 2).Details, d => d.StartsWith("0 مورد «دیرکرد»"));
    }

    [Fact]
    public async Task Heuristic_ProductionAndSameDayReceipt_SameLines_LinkedAndEstimated()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2());
        var row = Doc(p, "productionReceipt");
        Assert.True(row.Estimated);
        Assert.Equal((1, 2), (row.Linked!.Value, row.Total!.Value));
        var pl = p.Links!.Lines.Single(l => l.Key == "productionLines");
        Assert.True(pl.Estimated);
        Assert.Equal((2, 2), (pl.Linked!.Value, pl.Total!.Value));
        Assert.True(Doc(p, "receiptOnward").Estimated);
        Assert.Equal((1, 1), (Doc(p, "receiptOnward").Linked!.Value, Doc(p, "receiptOnward").Total!.Value));
        Assert.True(Doc(p, "salesItem").Estimated);
        Assert.False(Doc(p, "planProduction").Estimated);
        // UI و اکسل نشان «تخمینی» را نشان می‌دهند
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("r.estimated ? ' ' + EST", js);
        using var wb = new XLWorkbook(new MemoryStream(ErpStatusReportExcel.Build(p, "ریال")));
        Assert.Contains(wb.Worksheet("پیوند اسناد").CellsUsed(), c => c.GetString() == "تخمینی");
    }

    [Fact]
    public async Task PlanLines_PlannedTenProducedEight_IsLower()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2());
        var pl = p.Links!.Lines.Single(l => l.Key == "planLines");
        Assert.Equal(1, pl.Lower);
        Assert.Equal(0, pl.Higher);
        Assert.Equal(0, pl.Missing);
        Assert.Equal(0, pl.Extra);
        Assert.Equal((2, 3), (pl.Linked!.Value, pl.Total!.Value));
        Assert.Equal((2, 3), (Doc(p, "planProduction").Linked!.Value, Doc(p, "planProduction").Total!.Value));
        Assert.Equal((1, 3), (Doc(p, "planConsumption").Linked!.Value, Doc(p, "planConsumption").Total!.Value));
        // قاعده‌ی ۵: برنامه‌ی سوم هیچ سند تأییدشده‌ای ندارد
        var n5 = Note(p, 5);
        Assert.Equal(1, n5.Value);
        Assert.Contains(n5.Details, d => d.Contains("ثبت شده"));
    }

    [Fact]
    public async Task Section7_BranchStartsOnDayFour_ThreeEmptyDays_StartedLate_PlusProductionLineRow()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2());
        var g = p.ProcessGaps!;
        Assert.Equal(23, g.Days.Count); // ۲۰۲۶-۱۰-۲۳ تا امروز
        Assert.Equal("2026-10-23", g.Days[0]);
        var row = g.Rows.Single(r => r.Key == "transferReceipts-11");
        Assert.Equal("رسید انتقال به انبار شعبه تجریش", row.Title);
        Assert.Equal("2026-10-26", row.FirstDate);
        Assert.Equal(3, row.EmptyBefore);
        Assert.Equal(ErpProcessGroups.Late, row.Group);
        Assert.Equal(3, row.DaysWithData);
        Assert.Equal(13, row.CoverageFromStart); // ۳ از ۲۳
        Assert.Equal(15, row.CoverageFromFirst); // ۳ از ۲۰
        Assert.Contains(g.Rows, r => r.Title == "برنامه تولید: مرکزی - اصلی" && r.Category == "تولید");
        Assert.Equal(ErpProcessGroups.None, g.Rows.Single(r => r.Key == "salesItems").Group);
        Assert.Equal(ErpProcessGroups.Late, g.Rows.Single(r => r.Key == "purchaseReceipts").Group);
        // شروع از روز دوم هنوز «از ابتدای بازه فعال» است (مثل الگو)
        Assert.Equal(ErpProcessGroups.Start, g.Rows.Single(r => r.Key == "transfers").Group);
        Assert.Equal(1, g.Rows.Single(r => r.Key == "transfers").EmptyBefore);
        // نمودار روزانه و KPI: روزهای حواله‌ی بدون رسید (۲۴ و ۲۵ مهر، ۱۰ و ۱۴ آبان)
        Assert.Equal(1, g.TransferIssued[1]);
        Assert.Equal(0, g.TransferReceived[1]);
        Assert.Equal(4, g.Kpis.Single(k => k.Key == "issuedNoReceipt").Value);
        Assert.Equal(3, g.Kpis.Single(k => k.Key == "purchaseDays").Value);
        Assert.Equal(23, g.Kpis.Single(k => k.Key == "purchaseDays").Of);
    }

    [Fact]
    public async Task EventRow_AdjustmentsOnTwoDays_NoGap()
    {
        var p = await ErpStatusReportComputer.ComputeAsync(Erp2().Erp, Opt2());
        var adj = p.ProcessGaps!.Rows.Single(r => r.Key == "adjustments");
        Assert.True(adj.Event);
        Assert.Equal(ErpProcessGroups.Event, adj.Group);
        Assert.Null(adj.EmptyBefore);
        Assert.Null(adj.CoverageFromStart);
        Assert.Equal(2, adj.DaysWithData);
        using var wb = new XLWorkbook(new MemoryStream(ErpStatusReportExcel.Build(p, "ریال")));
        var ws = wb.Worksheet("گپ فرایندها");
        var cell = ws.CellsUsed().First(c => c.GetString() == "تعدیل انبار");
        Assert.Equal("—", ws.Cell(cell.Address.RowNumber, cell.Address.ColumnNumber + 2).GetString());
        // قاعده‌ی ۱۰: آخرین تعدیل (۱۱ آبان) در ۱ از ۲ انبار دارای موجودی
        var n10 = Note(p, 10);
        Assert.Equal((1, 2), (n10.Value!.Value, n10.Of!.Value));
    }

    [Fact]
    public async Task OverCap_ReceiptToInvoiceViaNotInvoiced_LineMatchingNotComputed_Warning()
    {
        var x = Erp2();
        x.Erp.Docs[ErpDocKind.PurchaseInvoices].Clear();
        for (var i = 0; i < ErpStatusReportComputer.MaxInvoiceDetailFetches + 100; i++)
        {
            var inv = L("2026-10-26", 2, 0, 0);
            inv.Items = null;
            x.Erp.Doc(ErpDocKind.PurchaseInvoices, inv);
        }
        // ERP: ۸ رسید در صورتحساب‌ها (فیلتر NotInvoiced همین را می‌بیند)
        x.Erp.InvoiceDetails[1] = new ErpPurchaseInvoice { Id = 1, InventoryTransactions = x.Purchase.Take(8).Select(r => new ErpInvoiceInventoryTransaction { InventoryTransactionId = r.Id }).ToList() };
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        Assert.Empty(x.Erp.InvoiceDetailCalls);
        Assert.Equal(1, x.Erp.NotInvoicedCalls);
        var ri = Doc(p, "receiptInvoice");
        Assert.Equal((8, 10, 1), (ri.Linked!.Value, ri.Total!.Value, ri.Today!.Value));
        Assert.Contains("بدون صورتحساب", ri.Note);
        var lines = p.Links!.Lines.Single(l => l.Key == "receiptInvoiceLines");
        Assert.Null(lines.Linked);
        Assert.Contains("محاسبه نشد", lines.Note);
        Assert.Null(Doc(p, "invoiceReceipt").Linked);
        Assert.Contains(p.Warnings, w => w.Contains("سقف") && w.Contains("محاسبه نشد"));
        Assert.Equal(2, Note(p, 1).Value);
    }

    [Fact]
    public async Task InvoiceLinks_FromDetailsWhenListOmitsThem()
    {
        var x = Erp2();
        foreach (var inv in x.Erp.Docs[ErpDocKind.PurchaseInvoices])
        {
            x.Erp.InvoiceDetails[inv.Id] = new ErpPurchaseInvoice { Id = inv.Id, InventoryTransactions = inv.InventoryTransactions };
            inv.InventoryTransactions = null;
        }
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        Assert.Equal(4, x.Erp.InvoiceDetailCalls.Count);
        Assert.Equal(0, x.Erp.NotInvoicedCalls);
        Assert.Equal(8, Doc(p, "receiptInvoice").Linked);
        Assert.Equal(8, p.Links!.Lines.Single(l => l.Key == "receiptInvoiceLines").Linked);
    }

    [Fact]
    public async Task OldSnapshot_Phase1Payload_NewSectionsAskForRecompute()
    {
        var old = new ErpStatusPayload { PeriodType = "month", From = "2026-09-23", To = "2026-10-22" };
        var json = ErpStatusReportStore.Write(old);
        var back = ErpStatusReportStore.Read(json.Replace("\"version\":0,", ""))!;
        Assert.Equal(0, back.Version);
        Assert.Null(back.Links);
        using var wb = new XLWorkbook(new MemoryStream(ErpStatusReportExcel.Build(back, "ریال")));
        foreach (var sheet in new[] { "پیوند اسناد", "گپ فرایندها", "نکات قابل بررسی" })
            Assert.Contains(wb.Worksheet(sheet).CellsUsed(), c => c.GetString().Contains("دوباره محاسبه کنید"));
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("(p.version || 0) >= 2", js);
        Assert.Contains("برای این بخش‌ها دوباره محاسبه کنید", js);
    }

    [Fact]
    public async Task Viewer_SeesAllThreeSections_NoAmounts()
    {
        var x = Erp2();
        var (sp, runs) = Runs(x.Erp);
        using var _ = sp;
        await Finish(runs.Start(Aban, "admin"));
        var v = (await ReportJson(runs, Aban, Roles.Viewer)).GetProperty("payload");
        Assert.False(v.GetProperty("hasAmounts").GetBoolean());
        Assert.Equal(6, v.GetProperty("links").GetProperty("tiles").GetArrayLength());
        Assert.True(v.GetProperty("processGaps").GetProperty("rows").GetArrayLength() > 10);
        Assert.Equal(12, v.GetProperty("reviewNotes").GetProperty("notes").GetArrayLength());
        Assert.DoesNotContain("400", v.GetProperty("otherDocs").ToString()); // جمع مبلغ ۴ صورتحساب × ۱۰۰ حذف شده
        using var db = Db();
        var file = Assert.IsType<FileContentResult>(await Controller(db, runs, Roles.Viewer).Excel("month", "2026-10-23", "2026-11-21", default));
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        Assert.True(wb.Worksheets.Contains("پیوند اسناد") && wb.Worksheets.Contains("گپ فرایندها") && wb.Worksheets.Contains("نکات قابل بررسی"));
    }

    [Fact]
    public async Task ReviewNotes_ElevenRules_MasterDataAndStockAndFuture()
    {
        var x = Erp2();
        x.Erp.Pfas[0].UnitFactor = 0m;                 // ضریب واحد صفر (PFA ۱۰)
        x.Erp.Products.Add(new ErpProduct { Id = 9, Type = 3, Code = "F9", Title = "بدون PFA" });
        x.Erp.Doc(ErpDocKind.Issuances, L("2026-11-20", 2, 2, 1044, (10, 1m))); // تاریخ آینده (داخل آبان)
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        var notes = p.ReviewNotes!.Notes;
        Assert.Equal(Enumerable.Range(1, 12), notes.Select(n => n.No)); // ۱۲ = قاعده‌ی انبار رسید فلو (فاز ۳)
        Assert.Equal(1, Note(p, 4).Value);                // حواله‌ی موقت تولید
        Assert.Contains(Note(p, 4).Details, d => d.StartsWith("حواله "));
        Assert.Equal(2, Note(p, 6).Value);                // محصول نهایی F2 و F9 بدون BOM (واسط BOM دارد)
        Assert.Contains(Note(p, 6).Details, d => d.Contains("F2"));
        Assert.Equal(1, Note(p, 7).Value);
        Assert.Equal((1, 2), (Note(p, 8).Value!.Value, Note(p, 8).Of!.Value));
        Assert.Equal(0, Note(p, 9).Value);
        Assert.Equal("warn", Note(p, 9).Level);
        Assert.Equal(2, Note(p, 11).Value);
        Assert.Contains(Note(p, 11).Details, d => d.Contains("F9"));
    }

    // ------------------------------------------------------------------ تنظیم، خواننده، UI

    [Fact]
    public async Task Setting_LateTransferDays_Default2_Validated_SavedAndUsed()
    {
        using var db = Db();
        var svc = new SettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()));
        Assert.Equal(2, (await svc.GetAsync()).ErpStatusLateTransferDays);
        SettingsUpdateRequest Req(int? late) => new() { ErpBaseUrl = "", TypeRaw = "1", TypeSemi = "2", TypeFinal = "3", NightlyTime = "06:00", ErpStatusLateTransferDays = late };
        Assert.Equal(SettingsService.LateTransferDaysMessage, await svc.SaveAsync(Req(61), "admin"));
        Assert.Equal(SettingsService.LateTransferDaysMessage, await svc.SaveAsync(Req(-1), "admin"));
        Assert.Null(await svc.SaveAsync(Req(5), "admin"));
        Assert.Equal(5, (await svc.GetForUiAsync()).ErpStatusLateTransferDays);
        Assert.Null(await svc.SaveAsync(Req(null), "admin")); // null = قبلی
        Assert.Equal(5, (await svc.GetAsync()).ErpStatusLateTransferDays);

        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "index.html"));
        Assert.Contains("id=\"s-es-late\"", html);
        var app = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "app.js"));
        Assert.Contains("erpStatusLateTransferDays: lateDaysField(", app);
        var svcSrc = File.ReadAllText(Path.Combine(Root(), "Application", "Services", "ErpStatusReportService.cs"));
        Assert.Contains("LateTransferDays = settings.ErpStatusLateTransferDays", svcSrc);
    }

    [Fact]
    public async Task Reader_NewLinkFields_NotInvoicedPath_GetOnly()
    {
        var body = "{\"succeeded\":true,\"result\":{\"totalItems\":1,\"items\":[" +
                   "{\"id\":7,\"occuredOn\":\"2026-10-25T08:00:00\",\"status\":2,\"purpose\":4,\"relatedToInventoryTransactionId\":\"12\",\"purchaseOrderId\":null," +
                   "\"productionPlanId\":3,\"items\":[{\"productFeatureApplicabilityId\":30,\"qty\":2.5}]}]}}";
        var client = new StubClient(_ => body);
        var reader = new ErpReader(client);
        var d = Assert.Single(await reader.GetDocumentsAsync(ErpDocKind.Receipts, Aban.From, Aban.To));
        Assert.Equal(12, d.RelatedToInventoryTransactionId);
        Assert.Null(d.PurchaseOrderId);
        Assert.Equal(3, d.ProductionPlanId);
        var ni = await reader.GetNotInvoicedReceiptsAsync(Aban.From, Aban.To);
        Assert.Single(ni!);
        Assert.StartsWith("receipts?NotInvoiced=true&Purpose=1&OccuredOnFrom=2026-10-22T00:00:00&OccuredOnThru=2026-11-22T23:59:59&SortDirection=2&SortPropertyName=Id", client.Paths[1]);
        var plan = JsonSerializer.Deserialize<ErpDocHeader>("{\"id\":1,\"productionLineCode\":2,\"productionLineDescription\":\"مرکزی - واسط\",\"mealTitle\":\"ناهار\"}", ErpStatusReportStore.Json)!;
        Assert.Equal(2, plan.ProductionLineCode);
        var inv = JsonSerializer.Deserialize<ErpInventoryItem>("{\"id\":1,\"averagePrice\":0}", ErpStatusReportStore.Json)!;
        Assert.Equal(0m, inv.AveragePrice);
    }

    [Fact]
    public void Ui_Phase2Sections_InPageOrder_WithChartAndPrint()
    {
        var html = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "index.html"));
        var i1 = html.IndexOf("id=\"es-s1\"", StringComparison.Ordinal);
        var i3 = html.IndexOf("id=\"es-s3\"", StringComparison.Ordinal);
        var i7 = html.IndexOf("id=\"es-s7\"", StringComparison.Ordinal);
        var i8 = html.IndexOf("id=\"es-s8\"", StringComparison.Ordinal);
        var i13 = html.IndexOf("id=\"es-s13\"", StringComparison.Ordinal);
        var i14 = html.IndexOf("id=\"es-s14\"", StringComparison.Ordinal);
        Assert.True(i1 > 0 && i1 < i3 && i3 < i7 && i7 < i8 && i13 < i14);
        var js = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "erpstatus.js"));
        Assert.Contains("UI.comboChart(host", js);
        Assert.Contains("isFriday(", js);
        Assert.Contains("'دیرتر شروع شده‌اند'", js.Replace("ب) ", ""));
        var css = File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "css", "app.css"));
        Assert.Contains("body.print-es .es-heat", css);
        Assert.Contains(".es-lr{grid-template-columns:minmax(0,1fr)}", css);
        // شناسه‌ها لاتین و ltr، فقط شمارش‌ها فارسی
        Assert.Contains("'<bdi dir=\"ltr\">' + esc(part) + '</bdi>'", js);
        Assert.Contains("el.validity && el.validity.badInput", File.ReadAllText(Path.Combine(Root(), "wwwroot", "pricing", "js", "app.js")));
    }

    // ------------------------------------------------------------------ پیگیری بازبینی

    [Fact]
    public async Task Threshold_ThroughServicePath_SettingFiveIsUsed()
    {
        var x = Erp2();
        var (sp, runs) = Runs(x.Erp, new PricingSettings { ReferenceFacilityId = 1044, ErpStatusLateTransferDays = 5 });
        using var _ = sp;
        Assert.Equal(RunStatuses.Succeeded, (await Finish(runs.Start(Aban, "admin"))).Status);
        using var db = Db();
        var p = ErpStatusReportStore.Read(db.ErpStatusReports.Single().Payload)!;
        Assert.Equal(5, p.LateTransferDays);
        Assert.Equal(0, Doc(p, "transferReceipt").Late);
        Assert.Equal(2, Note(p, 2).Value);
    }

    [Fact]
    public async Task PastPeriod_LastDayTransferReceivedLater_AndLastDayReceiptInvoicedLater_AreLinked()
    {
        var erp = new FakeErpReader();
        erp.Facilities.AddRange(new[] { new ErpFacility { Id = 1044, Title = "انبار مرکزی", BranchTitle = "شعبه مرکزی" }, new ErpFacility { Id = 11, Title = "انبار شعبه تجریش", BranchTitle = "شعبه تجریش" } });
        var t = L("2026-10-22", 2, 7, 1044, (30, 3m)); t.DestinationFacilityId = 11;
        erp.Doc(ErpDocKind.Issuances, t);
        var tr = L("2026-10-24", 2, 4, 11, (30, 3m)); tr.RelatedToInventoryTransactionId = t.Id;   // آخر دوره + ۲
        erp.Doc(ErpDocKind.Receipts, tr);
        var r = L("2026-10-22", 2, 1, 1044, (10, 5m));
        erp.Doc(ErpDocKind.Receipts, r);
        var inv = L("2026-10-25", 2, 0, 0, (10, 5m));                                               // آخر دوره + ۳
        inv.InventoryTransactions = new() { new() { InventoryTransactionId = r.Id } };
        erp.Doc(ErpDocKind.PurchaseInvoices, inv);

        var p = await ErpStatusReportComputer.ComputeAsync(erp, new ErpStatusComputeOptions { From = Mehr.From, To = Mehr.To, Today = Today, CentralFacilityId = 1044, BranchFacilityIds = new HashSet<int> { 11 } });
        var trow = Doc(p, "transferReceipt");
        Assert.Equal((1, 1, 0), (trow.Linked!.Value, trow.Total!.Value, trow.Late!.Value));
        Assert.Contains("۳۱ روز", trow.Caption);
        var ri = Doc(p, "receiptInvoice");
        Assert.Equal((1, 1), (ri.Linked!.Value, ri.Total!.Value));
        Assert.Contains("۳۱ روز", ri.Caption);
        Assert.Equal((1, 1), (p.Links!.Lines.Single(l => l.Key == "receiptInvoiceLines").Linked!.Value, p.Links.Lines.Single(l => l.Key == "receiptInvoiceLines").Total!.Value));
        // صورتحساب بعد از دوره فقط برای پیوند است، نه شمارش
        Assert.Equal(0, p.Tiles.PurchaseInvoices);
        Assert.Equal(0, Doc(p, "invoiceReceipt").Total);
        Assert.Equal(0, Note(p, 1).Value);
        Assert.Equal(0, Note(p, 2).Value);
    }

    [Fact]
    public async Task WithinCap_ListWithoutLinks_OneDetailFails_FallbackWithNote_LineRowsNotComputed()
    {
        var x = Erp2();
        var invs = x.Erp.Docs[ErpDocKind.PurchaseInvoices];
        foreach (var inv in invs)
        {
            x.Erp.InvoiceDetails[inv.Id] = new ErpPurchaseInvoice { Id = inv.Id, InventoryTransactions = inv.InventoryTransactions };
            inv.InventoryTransactions = null;
        }
        x.Erp.InvoiceDetailErrors[invs[0].Id] = new JsonException("bad");
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        Assert.Equal(4, x.Erp.InvoiceDetailCalls.Count);
        Assert.Equal(1, x.Erp.NotInvoicedCalls);
        var ri = Doc(p, "receiptInvoice");
        Assert.Equal((8, 10), (ri.Linked!.Value, ri.Total!.Value));
        Assert.Contains("پرچم «بدون صورتحساب» فعلی ERP", ri.Note);
        Assert.Null(p.Links!.Lines.Single(l => l.Key == "receiptInvoiceLines").Linked);
        Assert.Null(Doc(p, "invoiceReceipt").Linked);
        Assert.Contains(p.Warnings, w => w.StartsWith("رسیدهای متصل به 1 صورتحساب خرید") && w.Contains("پرچم «بدون صورتحساب» فعلی"));
    }

    [Fact]
    public async Task ListHasLinks_OnlyItemsFetchFails_LinksStayKnown()
    {
        var x = Erp2();
        var inv0 = x.Erp.Docs[ErpDocKind.PurchaseInvoices][0];
        inv0.Items = null;
        x.Erp.InvoiceDetailErrors[inv0.Id] = new JsonException("bad");
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        Assert.Equal(new[] { inv0.Id }, x.Erp.InvoiceDetailCalls.ToArray());
        Assert.Equal(0, x.Erp.NotInvoicedCalls);
        Assert.Equal(8, Doc(p, "receiptInvoice").Linked);
        Assert.DoesNotContain("پرچم", Doc(p, "receiptInvoice").Note);
        Assert.Equal(4, Doc(p, "invoiceReceipt").Linked);
        Assert.Null(p.Links!.Lines.Single(l => l.Key == "receiptInvoiceLines").Linked); // سطرهای یک صورتحساب نامعلوم
        Assert.Contains(p.Warnings, w => w.Contains("سطرهای برخی صورتحساب‌های خرید"));
        Assert.DoesNotContain(p.Warnings, w => w.StartsWith("رسیدهای متصل"));
    }

    [Fact]
    public async Task ComputeLinksFails_RunSucceeds_LinksNull_Rules1To3NotComputed_OtherSectionsPresent()
    {
        var x = Erp2();
        var o = new ErpStatusComputeOptions
        {
            From = Aban.From, To = Aban.To, Today = Today, CentralFacilityId = 1044, BranchFacilityIds = new HashSet<int> { 11, 12 },
            AnalysisHook = k => { if (k == "links") throw new InvalidOperationException("boom"); }
        };
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, o);
        Assert.Null(p.Links);
        Assert.Contains(p.Warnings, w => w.Contains("پیوند اسناد و درصد گپ") && w.Contains("boom"));
        Assert.NotNull(p.ProcessGaps);
        Assert.NotNull(p.ReviewNotes);
        foreach (var no in new[] { 1, 2, 3 })
        {
            var n = Note(p, no);
            Assert.Null(n.Value);
            Assert.NotEqual("ok", n.Level);
            Assert.Contains(n.Details, d => d.Contains("محاسبه نشد"));
        }
        Assert.Equal(1, Note(p, 4).Value);
    }

    [Fact]
    public async Task ReferenceOnlyLink_RequiresMissingIdAndOneFacility()
    {
        var x = Erp2();
        var invs = x.Erp.Docs[ErpDocKind.PurchaseInvoices];
        // صورتحساب ۱: شناسه‌ی دوم را ندارد، فقط شماره → وصل (رسید یکتا در یک انبار)
        invs[0].InventoryTransactions![1] = new ErpInvoiceInventoryTransaction { InventoryTransactionId = 0, ReferenceNo = x.Purchase[1].ReferenceNo };
        // صورتحساب ۲: شماره‌ی رسید ۳ با شناسه‌ی رسید ۴ → فقط با شناسه (رسید ۴) وصل؛ شماره نادیده
        invs[1].InventoryTransactions = new() { new() { InventoryTransactionId = x.Purchase[3].Id, ReferenceNo = x.Purchase[2].ReferenceNo } };
        var p = await ErpStatusReportComputer.ComputeAsync(x.Erp, Opt2());
        Assert.Equal(7, Doc(p, "receiptInvoice").Linked); // رسید ۳ (x.Purchase[2]) دیگر با شماره وصل نمی‌شود
        Assert.Contains(Note(p, 1).Details, d => d.Contains(x.Purchase[2].ReferenceNo!));
    }
}
