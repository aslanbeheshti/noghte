using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Infrastructure.BackgroundJobs;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// ممیزی صفحه‌بندی ERP در ماژول شعبه: هر فهرست ERP که می‌تواند از یک صفحه بیشتر باشد همه‌ی صفحه‌ها را می‌خواند
/// (کالایی که فقط در صفحه‌های بعد است جا نمی‌ماند؛ ERP که PageNo را نادیده بگیرد حلقه‌ی بی‌پایان نمی‌سازد).
/// ERP جعلی فقط GET دارد؛ هر POST/PUT استثنا می‌دهد، پس هیچ تستی مسیر نوشتن ERP را صدا نمی‌زند.
/// </summary>
public class ErpPagingAuditTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public ErpPagingAuditTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    [Fact]
    public async Task InventoryCountClasses_PartialErpRowsKeepSavedClassesEditable_AndScopeExcel()
    {
        await using var db = NewDb();
        db.InventoryCountClasses.AddRange(
            new() { FacilityId = 11, ItemId = 1, CountClass = 1 },
            new() { FacilityId = 11, ItemId = 3, CountClass = 2, ItemName = "Saved item" },
            new() { FacilityId = 44, ItemId = 2, CountClass = 1 });
        await db.SaveChangesAsync();

        var erp = new FakeErp((path, page) =>
        {
            Assert.Equal("inventory-items?FacilityId=11", path);
            return page == 1 ? Envelope(new[] { Inv(1), Inv(2) }, 3) : "{\"succeeded\":false}";
        });
        var factory = new Factory(erp);
        var editor = new InventoryCountClassesController(db, new Resolver(), factory);
        var catalog = Assert.IsType<InventoryCountClassEditorDto>(Assert.IsType<OkObjectResult>(await editor.GetItems(11)).Value);
        Assert.Equal(ErpPagedReader.IncompleteWarning, catalog.Warning);
        Assert.Contains(catalog.Items, row => row is { ItemId: 1, CountClass: 1, InLiveInventory: true });
        Assert.Contains(catalog.Items, row => row is { ItemId: 2, CountClass: null, InLiveInventory: true });
        Assert.Contains(catalog.Items, row => row is { ItemId: 3, CountClass: 2, InLiveInventory: false, ItemName: "Saved item" });

        var count = new InventoryCountService(db, factory, null!);
        using var file = new MemoryStream(await count.ExportExcelAsync(Clerk(), LedgerDay, 1));
        using var workbook = new XLWorkbook(file);
        Assert.Equal(2, workbook.Worksheet(1).RowsUsed().Count());
        Assert.Equal(1, workbook.Worksheet(1).Cell(2, 1).GetValue<int>());
        Assert.Equal("هشدار", workbook.Worksheet(2).Name);
        Assert.Equal(0, erp.Writes);
    }

    // ------------------------------------------------------------------ ERP جعلی (فقط GET)

    /// <summary>پاسخ بر اساس (مسیر بدون PageNo/PageSize، شماره‌ی صفحه)؛ هر نوشتن = استثنا.</summary>
    private sealed class FakeErp : IErpClient
    {
        private readonly Func<string, int, string> _respond;
        public readonly List<string> Paths = new();
        public int Writes;
        public FakeErp(Func<string, int, string> respond) { _respond = respond; }

        public Task<string> GetAsync(string path)
        {
            Paths.Add(path);
            var pageNo = path.Contains("PageNo=") ? int.Parse(path.Split("PageNo=")[1].Split('&')[0]) : 1;
            var basePath = StripPaging(path);
            return Task.FromResult(_respond(basePath, pageNo));
        }

        private Task<string> Write(string path) { Writes++; throw new InvalidOperationException("ERP write in test: " + path); }
        public Task<string> PostAsync(string path, object body) => Write(path);
        public Task<string> PutAsync(string path, object body) => Write(path);
        public Task<string> PutAsync(string path) => Write(path);
        public Task<string> PostAsync(string path) => Write(path);
    }

    private static string StripPaging(string path)
    {
        var q = path.IndexOf('?');
        if (q < 0) return path;
        var kept = path[(q + 1)..].Split('&').Where(p => !p.StartsWith("PageNo=") && !p.StartsWith("PageSize=")).ToList();
        return kept.Count == 0 ? path[..q] : path[..q] + "?" + string.Join("&", kept);
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public readonly List<(string User, string Pass)> Logins = new();
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) { Logins.Add((username, password)); return _client; }
    }

    private static string Envelope(IEnumerable<object> items, int? total)
    {
        var result = new Dictionary<string, object> { ["items"] = items.ToList() };
        if (total.HasValue) result["totalItems"] = total.Value;
        return JsonSerializer.Serialize(new { succeeded = true, result });
    }

    /// <summary>ردیف موجودی انبار با PFA = id.</summary>
    private static object Inv(int id, decimal onHand = 5) => new Dictionary<string, object>
    {
        ["productFeatureApplicabilityId"] = id,
        ["productTitle"] = "کالا " + id,
        ["unitId"] = 3,
        ["unitTitle"] = "کیلوگرم",
        ["categoryId"] = 70,
        ["categoryTitle"] = "دسته",
        ["productId"] = 9000 + id,
        ["onHandQty"] = onHand
    };

    /// <summary>صفحه‌ی n از N کالای پشت‌سرهم با اندازه‌ی صفحه‌ی ۵۰۰ و totalItems (یا بدون آن).</summary>
    private static string InvPage(int n, int totalCount, bool withTotal = true)
    {
        const int size = ErpPagedReader.DefaultPageSize;
        var start = (n - 1) * size + 1;
        var count = Math.Max(0, Math.Min(size, totalCount - start + 1));
        return Envelope(Enumerable.Range(start, count).Select(id => Inv(id)), withTotal ? totalCount : null);
    }

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, Username = "clerk", FacilityId = facility, FacilityName = "شعبه", Role = "Branch",
        ErpUsername = "erp-user", ErpPasswordDecrypted = "pw"
    };

    // ------------------------------------------------------------------ خواننده‌ی عمومی

    [Fact]
    public async Task Reader_ReadsUntilTotal_AndBuildsPathWithPaging()
    {
        var erp = new FakeErp((_, n) => InvPage(n, 1100));
        var r = await ErpPagedReader.ReadAllAsync(erp, "inventory-items?FacilityId=11", ErpPagedReader.KeyOf("productFeatureApplicabilityId"));
        Assert.Equal(1100, r.Rows.Count);
        Assert.Equal(3, r.Pages);
        Assert.Equal("inventory-items?FacilityId=11&PageNo=1&PageSize=500", erp.Paths[0]);
        Assert.Equal("inventory-items?FacilityId=11&PageNo=3&PageSize=500", erp.Paths[2]);

        // مسیر بدون query string
        var plain = new FakeErp((_, n) => InvPage(n, 3));
        await ErpPagedReader.ReadAllAsync(plain, "facilities", ErpPagedReader.KeyOf("id"));
        Assert.Equal("facilities?PageNo=1&PageSize=500", Assert.Single(plain.Paths));
    }

    [Fact]
    public async Task Reader_RepeatedPage_Stops_AndDropsOverlapButKeepsInPageDuplicates()
    {
        // ERP که PageNo را نادیده می‌گیرد
        var same = new FakeErp((_, _) => InvPage(1, 500, withTotal: false));
        var r = await ErpPagedReader.ReadAllAsync(same, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"));
        Assert.Equal(500, r.Rows.Count);
        Assert.Equal(2, same.Paths.Count);

        // هم‌پوشانی: صفحه‌ی ۲ دو ردیف از صفحه‌ی ۱ را تکرار می‌کند؛ تکرار درون صفحه‌ی ۱ می‌ماند (رفتار قبلی)
        var overlap = new FakeErp((_, n) => n == 1
            ? Envelope(new[] { Inv(1), Inv(2), Inv(2) }, 6)
            : Envelope(new[] { Inv(2), Inv(3), Inv(4) }, 6));
        var o = await ErpPagedReader.ReadAllAsync(overlap, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
            new ErpPagedReader.Options { PageSize = 3 });
        Assert.Equal(new[] { 1, 2, 2, 3, 4 }, o.Rows.Select(e => e.GetProperty("productFeatureApplicabilityId").GetInt32()));
        Assert.Equal(2, overlap.Paths.Count);
    }

    [Fact]
    public async Task Reader_ShortPage_RawArray_Failure_StopWhen_MaxPages()
    {
        var noTotal = new FakeErp((_, n) => n < 3 ? InvPage(n, 5000, withTotal: false) : Envelope(new[] { Inv(1001) }, null));
        Assert.Equal(1001, (await ErpPagedReader.ReadAllAsync(noTotal, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"))).Rows.Count);
        Assert.Equal(3, noTotal.Paths.Count);

        var raw = new FakeErp((_, _) => "{\"succeeded\":true,\"result\":[{\"id\":1},{\"id\":2}]}");
        Assert.Equal(2, (await ErpPagedReader.ReadAllAsync(raw, "x", ErpPagedReader.KeyOf("id"))).Rows.Count);
        Assert.Single(raw.Paths);

        var refused = new FakeErp((_, _) => "{\"succeeded\":false,\"error\":{\"message\":\"no access\"}}");
        var ex = await Assert.ThrowsAsync<ErpRequestFailedException>(() => ErpPagedReader.ReadAllAsync(refused, "x", ErpPagedReader.KeyOf("id")));
        Assert.Equal("no access", ex.Message);
        var quiet = await ErpPagedReader.ReadAllAsync(refused, "x", ErpPagedReader.KeyOf("id"), new ErpPagedReader.Options { ThrowOnFailure = false });
        Assert.Empty(quiet.Rows);
        Assert.False(quiet.Complete);

        var stop = new FakeErp((_, n) => InvPage(n, 2000));
        var s = await ErpPagedReader.ReadAllAsync(stop, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
            new ErpPagedReader.Options { StopWhen = e => e.GetProperty("productFeatureApplicabilityId").GetInt32() == 700 });
        Assert.Equal(2, stop.Paths.Count);
        Assert.Equal(1000, s.Rows.Count);

        var capped = new FakeErp((_, n) => InvPage(n, 100000));
        var c = await ErpPagedReader.ReadAllAsync(capped, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
            new ErpPagedReader.Options { MaxPages = 4 });
        Assert.Equal(4, capped.Paths.Count);
        Assert.Equal(2000, c.Rows.Count);
        Assert.False(c.Complete); // سقف صفحه = بریدن بی‌صدا نیست
        Assert.Contains("سقف", c.IncompleteReason);
        Assert.True(s.Complete); // StopWhen توقف عادی است
    }

    [Fact]
    public async Task FakeErp_ThrowsOnEveryWrite()
    {
        var erp = new FakeErp((_, _) => "{}");
        await Assert.ThrowsAsync<InvalidOperationException>(() => erp.PostAsync("issuances", new { }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => erp.PostAsync("receipts/transfer-from/1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => erp.PutAsync("issuances/1/status/accept", new { }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => erp.PutAsync("receipts/1/status/accept"));
        Assert.Equal(4, erp.Writes);
    }

    // ------------------------------------------------------------------ موجودی انبار شعبه

    private sealed class FakeUsers : ICurrentUserService
    {
        private readonly CurrentUserInfo _user;
        public FakeUsers(CurrentUserInfo user) { _user = user; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(token == "t" ? _user : null);
    }

    [Fact]
    public async Task InventoryLive_ReturnsItemsFromLaterPages_SameShape_UserCredentials()
    {
        var erp = new FakeErp((_, n) => InvPage(n, 1200));
        var factory = new Factory(erp);
        var controller = new InventoryController(new FakeUsers(Clerk()), factory);
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer t";
        controller.ControllerContext = new ControllerContext { HttpContext = http };

        var ok = Assert.IsType<OkObjectResult>(await controller.GetLive());
        var json = JsonSerializer.Serialize(ok.Value);
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.EnumerateArray().ToList();
        Assert.Equal(1200, items.Count);
        var last = items.Single(i => i.GetProperty("itemId").GetInt32() == 1150); // فقط در صفحه‌ی ۳
        Assert.Equal(new[] { "itemId", "itemName", "unitId", "unitTitle", "onHandQty" }, last.EnumerateObject().Select(p => p.Name));
        Assert.Equal("کیلوگرم", last.GetProperty("unitTitle").GetString());
        Assert.Equal(("erp-user", "pw"), Assert.Single(factory.Logins));
        Assert.All(erp.Paths, p => Assert.StartsWith("inventory-items?FacilityId=11&", p));
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public async Task ItemMetadata_IncludesLaterPage_AndSurvivesRepeatedPage()
    {
        var erp = new FakeErp((_, n) => InvPage(n, 900));
        var meta = await new ItemMetadataLookupService().GetForFacilityAsync(erp, 11);
        Assert.Equal(900, meta.Count);
        Assert.Equal(70, meta[880].CategoryId);
        Assert.Equal(9880, meta[880].ProductId);

        var same = new FakeErp((_, _) => InvPage(1, 600, withTotal: false));
        Assert.Equal(500, (await new ItemMetadataLookupService().GetForFacilityAsync(same, 11)).Count);
        Assert.Equal(2, same.Paths.Count);
    }

    [Fact]
    public async Task MonthlyAndCountExcel_ListItemsFromLaterPages()
    {
        var erp = new FakeErp((_, n) => InvPage(n, 1001));
        using var db = NewDb();

        var monthly = await new MonthlyInventoryService(db, new Factory(erp)).ExportExcelAsync(Clerk(), new DateOnly(2026, 10, 12));
        using (var wb = new XLWorkbook(new MemoryStream(monthly)))
        {
            var sheet = wb.Worksheet(1);
            Assert.Equal(1002, sheet.LastRowUsed()!.RowNumber()); // سرستون + ۱۰۰۱ کالا
            Assert.Equal(1001, sheet.Cell(1002, 1).GetValue<int>());
        }

        var count = await new InventoryCountService(db, new Factory(erp), null!).ExportExcelAsync(Clerk(), new DateOnly(2026, 10, 12));
        using (var wb = new XLWorkbook(new MemoryStream(count)))
        {
            var sheet = wb.Worksheet(1);
            Assert.Equal(1002, sheet.LastRowUsed()!.RowNumber());
            Assert.Equal(5, sheet.Cell(1002, 5).GetValue<decimal>());
        }
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public async Task NightlySnapshot_LiveAndDatedInventory_ReadAllPages()
    {
        var live = new FakeErp((_, n) => InvPage(n, 1300));
        var items = await DailyInventorySnapshotService.GetLiveInventoryAsync(live, 11);
        Assert.Equal(1300, items.Count);
        Assert.Equal(70, items[1290].CategoryId);

        var dated = new FakeErp((path, n) =>
        {
            Assert.StartsWith("inventory-items/qty/product-feature-applicabily?FacilityId=11&Date=2026-10-11T00:00:00", path);
            return n == 1 ? InvPage(1, 700) : n == 2 ? InvPage(1, 700) : throw new InvalidOperationException("page " + n);
        });
        // ERP تاریخ‌دار که PageNo را نادیده بگیرد: صفحه‌ی ۲ = صفحه‌ی ۱ → توقف بدون تکرار
        var asOf = await DailyInventorySnapshotService.GetInventoryAsOfDateAsync(dated, 11, new DateOnly(2026, 10, 11));
        Assert.Equal(500, asOf.Count);
        Assert.Equal(2, dated.Paths.Count);
    }

    // ------------------------------------------------------------------ رسید/حواله‌ی روز، انتقال‌ها، فهرست‌های دیگر

    private static object DocWithLine(int docId, int pfa, decimal qty) => new Dictionary<string, object>
    {
        ["id"] = docId,
        ["items"] = new[] { new Dictionary<string, object> { ["productFeatureApplicabilityId"] = pfa, ["qty"] = qty, ["productFeatureApplicabilityTitle"] = "کالا " + pfa } }
    };

    [Fact]
    public async Task DailyLedger_ReceiptsAndIssuances_SumAllPages_NoDoubleCountOnRepeat()
    {
        // ۵۰۱ رسید: صفحه‌ی ۲ فقط یک سند دارد که کالای ۷۷ را می‌آورد
        var erp = new FakeErp((path, n) =>
        {
            Assert.Contains("SortDirection=2&SortPropertyName=Id", path);
            return n == 1
                ? Envelope(Enumerable.Range(1, 500).Select(i => DocWithLine(i, 5, 1)), 501)
                : Envelope(new[] { DocWithLine(501, 77, 2.5m) }, 501);
        });
        var receipts = await DailyLedgerService.GetReceiptsSumByItemAsync(erp, 11, new DateOnly(2026, 10, 12));
        Assert.Equal(500, receipts[5].Qty);
        Assert.Equal(2.5m, receipts[77].Qty);
        Assert.StartsWith("receipts?FacilityId=11&IncludeItems=true&OccuredOnFrom=2026-10-12T00:00:00", erp.Paths[0]);

        // ERP که PageNo را نادیده بگیرد: سندها دو بار شمرده نمی‌شوند
        var same = new FakeErp((_, _) => Envelope(Enumerable.Range(1, 500).Select(i => DocWithLine(i, 5, 1)), null));
        var issuances = await DailyLedgerService.GetIssuancesSumByItemAsync(same, 11, new DateOnly(2026, 10, 12));
        Assert.Equal(500, issuances[5].Qty);
        Assert.Equal(2, same.Paths.Count);
        Assert.StartsWith("issuances?FacilityId=11&", same.Paths[0]);
    }

    [Fact]
    public async Task IncomingTransfers_IncludeLaterPages_DetailIsGetOnly()
    {
        var erp = new FakeErp((path, n) =>
        {
            if (path.StartsWith("issuances?"))
            {
                Assert.Contains("incompleteTransfer=true", path);
                return n == 1
                    ? Envelope(Enumerable.Range(1, 500).Select(i => (object)new { id = i, referenceNo = "R" + i, destinationFacilityId = 11 }), 502)
                    : Envelope(new object[] { new { id = 501, referenceNo = "R501", destinationFacilityId = 11 }, new { id = 502, referenceNo = "R502", destinationFacilityId = 11 } }, 502);
            }
            // جزئیات حواله (GET issuances/{id}?IncludeItems=true)
            var id = int.Parse(path.Split('/')[1].Split('?')[0]);
            return JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R" + id, destinationFacilityId = 11 } });
        });
        var result = await new TransferService(new Factory(erp), NullLogger<TransferService>.Instance).GetIncomingPendingTransfersAsync(Clerk());
        Assert.Equal(502, result.Count);
        Assert.Contains(result, t => t.IssuanceId == 502 && t.ReferenceNo == "R502");
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public async Task IncomingTransfers_Count_AllPages_AndRefusedOrIncomplete_Throws_NotZero()
    {
        // مسیر عادی: شمارش همه‌ی صفحه‌ها، بدون GET جزئیات
        var ok = new FakeErp((path, n) =>
        {
            Assert.StartsWith("issuances?", path);
            return n == 1
                ? Envelope(Enumerable.Range(1, 500).Select(i => (object)new { id = i, destinationFacilityId = 11 }), 502)
                : Envelope(new object[] { new { id = 501, destinationFacilityId = 11 }, new { id = 502, destinationFacilityId = 11 } }, 502);
        });
        var svc = new TransferService(new Factory(ok), NullLogger<TransferService>.Instance);
        Assert.Equal(502, await svc.CountIncomingPendingTransfersAsync(Clerk()));
        Assert.DoesNotContain(ok.Paths, p => p.StartsWith("issuances/"));

        // ERP همان صفحه‌ی اول را رد کند (succeeded=false): استثنا با پیام ERP، نه ۰
        var refused = new TransferService(new Factory(new FakeErp((_, _) => Refused)), NullLogger<TransferService>.Instance);
        var ex = await Assert.ThrowsAsync<ErpIncompleteListException>(() => refused.CountIncomingPendingTransfersAsync(Clerk()));
        Assert.Contains("timeout", ex.Message);
        // صفحه‌ی فهرست هم فهرست خالی نمی‌دهد؛ خطا به کنترلر می‌رسد
        await Assert.ThrowsAsync<ErpIncompleteListException>(() => refused.GetIncomingPendingTransfersAsync(Clerk()));

        // صفحه‌ی دوم رد شود: ۵۰۰ ردیف خوانده‌شده کامل فرض نمی‌شود
        var partialErp = new FakeErp((_, n) => n == 1
            ? Envelope(Enumerable.Range(1, 500).Select(i => (object)new { id = i }), 900)
            : Refused);
        var partial = new TransferService(new Factory(partialErp), NullLogger<TransferService>.Instance);
        await Assert.ThrowsAsync<ErpIncompleteListException>(() => partial.CountIncomingPendingTransfersAsync(Clerk()));
        await Assert.ThrowsAsync<ErpIncompleteListException>(() => partial.GetIncomingPendingTransfersAsync(Clerk()));
        Assert.Equal(0, partialErp.Writes);

        Assert.StartsWith("حواله‌ها از ERP خوانده نشد: ", TransferService.IncomingFailureMessage(ex));
        Assert.DoesNotContain("10.0.0.5", TransferService.IncomingFailureMessage(new HttpRequestException("No connection could be made 10.0.0.5:443")));
    }

    // ------------------------------------------------------------------ فیلتر مقصد حواله‌های ناتمام

    /// <summary>
    /// حساب ERP چند انبار را می‌بیند: حواله‌ها با مقصدهای مختلف.
    /// ۱ → ۱۱، ۲ → ۲۲ (در خلاصه)؛ ۳ و ۴ بدون مقصد در خلاصه (جزئیات: ۱۱ و ۲۲)؛ ۵ بدون مقصد حتی در جزئیات؛
    /// ۶ بدون مقصد در خلاصه و جزئیاتش خراب.
    /// </summary>
    private static FakeErp MixedDestinationsErp() => new((path, _) =>
    {
        if (path.StartsWith("issuances?"))
        {
            Assert.Contains("incompleteTransfer=true", path);
            return Envelope(new object[]
            {
                new { id = 1, referenceNo = "R1", destinationFacilityId = 11, destinationFacilityTitle = "شعبه یازده" },
                new { id = 2, referenceNo = "R2", destinationFacilityId = 22, destinationFacilityTitle = "شعبه بیست‌ودو" },
                new { id = 3, referenceNo = "R3" },
                new { id = 4, referenceNo = "R4" },
                new { id = 5, referenceNo = "R5" },
                new { id = 6, referenceNo = "R6" }
            }, 6);
        }
        var id = int.Parse(path.Split('/')[1].Split('?')[0]);
        return id switch
        {
            1 => JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R1", destinationFacilityId = 11, destinationFacilityTitle = "شعبه یازده" } }),
            2 => JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R2", destinationFacilityId = 22, destinationFacilityTitle = "شعبه بیست‌ودو" } }),
            3 => JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R3", destinationFacilityId = 11, destinationFacilityTitle = "شعبه یازده" } }),
            4 => JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R4", destinationFacilityId = 22, destinationFacilityTitle = "شعبه بیست‌ودو" } }),
            5 => JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R5" } }),
            _ => "not json"
        };
    });

    private static CurrentUserInfo SuperAdmin(bool all, params int[] allowed) => new()
    {
        UserId = 2, Username = "admin", FacilityId = 0, Role = "SuperAdmin", HasAllFacilityAccess = all,
        AllowedFacilityIds = allowed, ErpUsername = "erp-admin", ErpPasswordDecrypted = "pw"
    };

    [Fact]
    public async Task ConfirmedReceipts_ShowDestination_AndBranchUserSeesOnlyOwnFacility()
    {
        var erp = new FakeErp((path, _) =>
        {
            Assert.StartsWith("receipts?FacilityId=11", path);
            return JsonSerializer.Serialize(new
            {
                succeeded = true,
                result = new
                {
                    items = new object[]
                    {
                        new { id = 1, referenceNo = "C1", facilityId = 11, facilityTitle = "شعبه یازده" },
                        new { id = 2, referenceNo = "C2", facilityId = 22, facilityTitle = "شعبه بیست‌ودو" },
                        new { id = 3, referenceNo = "C3", facilityId = 11 }
                    }
                }
            });
        });
        var list = await new TransferService(new Factory(erp), NullLogger<TransferService>.Instance).GetConfirmedReceiptsAsync(Clerk(11));

        // رسید انبار دیگر (۲) کنار گذاشته می‌شود؛ عنوان خالی از تنظیمات شعب یا شعبه‌ی کاربر پر می‌شود
        Assert.Equal(new[] { 1, 3 }, list.Select(r => r.ReceiptId));
        Assert.Equal("شعبه یازده", list[0].DestinationFacilityTitle);
        Assert.False(string.IsNullOrWhiteSpace(list[1].DestinationFacilityTitle));
        Assert.All(list, r => Assert.Equal(11, r.DestinationFacilityId));
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public async Task IncomingTransfers_BranchUser_SeesAndCountsOnlyOwnDestination()
    {
        var erp = MixedDestinationsErp();
        var svc = new TransferService(new Factory(erp), NullLogger<TransferService>.Instance);

        var list = await svc.GetIncomingPendingTransfersAsync(Clerk(11));
        // ۱ (مقصد خلاصه) و ۳ (مقصد از جزئیات)؛ ۲ و ۴ شعبه‌ی دیگر، ۵ و ۶ مقصد نامعلوم
        Assert.Equal(new[] { 1, 3 }, list.Select(t => t.IssuanceId).OrderBy(i => i));
        Assert.All(list, t => Assert.Equal(11, t.DestinationFacilityId));
        Assert.All(list, t => Assert.Equal("شعبه یازده", t.DestinationFacilityTitle));
        // حواله‌ی ۲ با مقصد معلومِ غیرمجاز در خلاصه: جزئیاتش اصلاً خوانده نمی‌شود
        Assert.DoesNotContain(erp.Paths, p => p.StartsWith("issuances/2"));
        Assert.Contains(erp.Paths, p => p.StartsWith("issuances/3"));
        Assert.Equal(0, erp.Writes);

        // شمارش بدون GET جزئیات: فقط ۱ (مقصد ۱۱ در خلاصه)؛ بدون مقصدها حساب نمی‌شوند
        var countErp = MixedDestinationsErp();
        var countSvc = new TransferService(new Factory(countErp), NullLogger<TransferService>.Instance);
        Assert.Equal(1, await countSvc.CountIncomingPendingTransfersAsync(Clerk(11)));
        Assert.DoesNotContain(countErp.Paths, p => p.StartsWith("issuances/"));

        // شعبه‌ی ۲۲ فقط حواله‌های خودش را می‌بیند
        var other = await new TransferService(new Factory(MixedDestinationsErp()), NullLogger<TransferService>.Instance)
            .GetIncomingPendingTransfersAsync(Clerk(22));
        Assert.Equal(new[] { 2, 4 }, other.Select(t => t.IssuanceId).OrderBy(i => i));
    }

    [Fact]
    public async Task IncomingTransfers_SuperAdminAllAccess_SeesAll_LimitedAdmin_OnlyAllowed()
    {
        var all = new TransferService(new Factory(MixedDestinationsErp()), NullLogger<TransferService>.Instance);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, (await all.GetIncomingPendingTransfersAsync(SuperAdmin(true))).Select(t => t.IssuanceId).OrderBy(i => i));
        Assert.Equal(6, await all.CountIncomingPendingTransfersAsync(SuperAdmin(true)));

        var limited = new TransferService(new Factory(MixedDestinationsErp()), NullLogger<TransferService>.Instance);
        Assert.Equal(new[] { 2, 4 }, (await limited.GetIncomingPendingTransfersAsync(SuperAdmin(false, 22))).Select(t => t.IssuanceId).OrderBy(i => i));
        Assert.Equal(1, await limited.CountIncomingPendingTransfersAsync(SuperAdmin(false, 22)));
    }

    [Fact]
    public async Task IncomingTransfers_UnknownDestination_ExcludedForBranchUser_ListAndCount()
    {
        var erp = new FakeErp((path, _) =>
        {
            if (path.StartsWith("issuances?"))
                return Envelope(new object[] { new { id = 5, referenceNo = "R5" }, new { id = 6, referenceNo = "R6" } }, 2);
            var id = int.Parse(path.Split('/')[1].Split('?')[0]);
            // ۵: جزئیات هم مقصد ندارد؛ ۶: جزئیات خراب (فقط خلاصه‌ی بدون مقصد می‌ماند)
            return id == 5 ? JsonSerializer.Serialize(new { succeeded = true, result = new { id, referenceNo = "R5" } }) : "not json";
        });
        var svc = new TransferService(new Factory(erp), NullLogger<TransferService>.Instance);
        Assert.Empty(await svc.GetIncomingPendingTransfersAsync(Clerk(11)));
        Assert.Equal(0, await svc.CountIncomingPendingTransfersAsync(Clerk(11)));
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public void IncomingTransferDto_SerializesDestinationTitle_CamelCase()
    {
        // صفحه‌ی transfer.html فیلد destinationFacilityTitle را می‌خواند (سریال‌سازی پیش‌فرض ASP.NET = camelCase)
        var json = JsonSerializer.Serialize(
            new NSSemroonBranchApp.Application.Common.IncomingTransferDto { DestinationFacilityId = 11, DestinationFacilityTitle = "شعبه یازده" },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"destinationFacilityTitle\":", json);
        Assert.Contains("\"destinationFacilityId\":11", json);
    }

    [Fact]
    public async Task Facilities_ArrayResponse_OneCall_ExcludesOwnFacility()
    {
        var erp = new FakeErp((_, _) => "{\"succeeded\":true,\"result\":[{\"id\":11,\"title\":\"خودم\"},{\"id\":43,\"title\":\"مرکزی\"}]}");
        var list = await new IssuanceService(new Factory(erp)).GetFacilitiesAsync(Clerk());
        Assert.Equal(43, Assert.Single(list).Id);
        Assert.Single(erp.Paths);

        var paged = new FakeErp((_, n) => n == 1
            ? Envelope(Enumerable.Range(1, 500).Select(i => (object)new { id = i + 100, title = "F" + i }), 501)
            : Envelope(new object[] { new { id = 9999, title = "آخر" } }, 501));
        var all = await new IssuanceService(new Factory(paged)).GetFacilitiesAsync(Clerk());
        Assert.Contains(all, f => f.Id == 9999);
    }

    [Fact]
    public async Task PfaTitle_ExactMatchOnLaterPage_Found_AndStopsThere()
    {
        var erp = new FakeErp((path, n) =>
        {
            Assert.StartsWith("product-feature-applicabilities?Title=", path);
            if (n == 1) return Envelope(Enumerable.Range(1, 500).Select(i => (object)new { id = i, title = "نان " + i }), 2000);
            if (n == 2) return Envelope(new object[] { new { id = 777, title = " نان " } }.Concat(Enumerable.Range(1, 499).Select(i => (object)new { id = 1000 + i, title = "نان x" + i })), 2000);
            throw new InvalidOperationException("should have stopped at the match");
        });
        Assert.Equal(777, await PfaTitleResolver.ResolveByExactTitleAsync(erp, "نان"));
        Assert.Equal(2, erp.Paths.Count);

        var none = new FakeErp((_, _) => Envelope(new object[] { new { id = 1, title = "نان سفید" } }, 1));
        Assert.Null(await PfaTitleResolver.ResolveByExactTitleAsync(none, "نان"));
    }

    // ------------------------------------------------------------------ فهرست ناقص: علامت Complete و امتناع نویسنده‌ها

    private const string Refused = "{\"succeeded\":false,\"error\":{\"message\":\"timeout\"}}";
    private const string WrongShape = "{\"succeeded\":true,\"result\":{\"foo\":1}}";

    [Fact]
    public async Task Reader_FailureOrMalformedOnPage2_IsIncomplete_KeepsRowsReadSoFar()
    {
        var failing = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : Refused);
        var r = await ErpPagedReader.ReadAllAsync(failing, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
            new ErpPagedReader.Options { ThrowOnFailure = false });
        Assert.False(r.Complete);
        Assert.Equal(500, r.Rows.Count);
        Assert.Contains("2", r.IncompleteReason);
        Assert.Contains("timeout", r.IncompleteReason);

        var malformed = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : WrongShape);
        var m = await ErpPagedReader.ReadAllAsync(malformed, "x", ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
            new ErpPagedReader.Options { ThrowOnFailure = false });
        Assert.False(m.Complete);
        Assert.Equal(500, m.Rows.Count);

        // پاسخ غیر JSON در صفحه‌ی ۲ مثل قبل خطا می‌دهد (نه فهرست خالی/ناقص بی‌صدا)
        var notJson = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : "<html>bad gateway</html>");
        await Assert.ThrowsAnyAsync<JsonException>(() => ErpPagedReader.ReadAllAsync(notJson, "x",
            ErpPagedReader.KeyOf("productFeatureApplicabilityId"), new ErpPagedReader.Options { ThrowOnFailure = false }));
    }

    [Fact]
    public async Task Reader_NormalStops_StayComplete()
    {
        var key = ErpPagedReader.KeyOf("productFeatureApplicabilityId");
        var opts = new ErpPagedReader.Options { ThrowOnFailure = false };

        Assert.True((await ErpPagedReader.ReadAllAsync(new FakeErp((_, n) => InvPage(n, 1100)), "x", key, opts)).Complete); // totalItems
        Assert.True((await ErpPagedReader.ReadAllAsync(new FakeErp((_, n) => InvPage(n, 1000, withTotal: false)), "x", key, opts)).Complete); // صفحه‌ی خالی
        Assert.True((await ErpPagedReader.ReadAllAsync(new FakeErp((_, n) => InvPage(n, 700, withTotal: false)), "x", key, opts)).Complete); // صفحه‌ی ناقص
        Assert.True((await ErpPagedReader.ReadAllAsync(new FakeErp((_, _) => InvPage(1, 600, withTotal: false)), "x", key, opts)).Complete); // صفحه‌ی تکراری
        Assert.True((await ErpPagedReader.ReadAllAsync(new FakeErp((_, _) => "{\"succeeded\":true,\"result\":[{\"id\":1}]}"), "x", ErpPagedReader.KeyOf("id"), opts)).Complete); // آرایه‌ی خام
        var stopped = await ErpPagedReader.ReadAllAsync(new FakeErp((_, n) => InvPage(n, 2000)), "x", key,
            new ErpPagedReader.Options { ThrowOnFailure = false, StopWhen = e => e.GetProperty("productFeatureApplicabilityId").GetInt32() == 3 });
        Assert.True(stopped.Complete);
        Assert.Null(stopped.IncompleteReason);
    }

    // --- ردیف بدون فیلد کلید (ERP شکل پاسخ را عوض کرده)

    /// <summary>ردیف بدون productFeatureApplicabilityId؛ keyOf برایش null می‌دهد.</summary>
    private static object Keyless(int n) => new Dictionary<string, object> { ["pfa"] = n, ["productTitle"] = "کالا " + n };

    /// <summary>صفحه‌ی n از N ردیف بی‌کلید با اندازه‌ی صفحه‌ی size.</summary>
    private static string KeylessPage(int n, int totalCount, int size, bool withTotal)
    {
        var start = (n - 1) * size + 1;
        var count = Math.Max(0, Math.Min(size, totalCount - start + 1));
        return Envelope(Enumerable.Range(start, count).Select(Keyless), withTotal ? totalCount : null);
    }

    [Fact]
    public async Task Reader_KeylessRows_ReadUntilNormalStop_NotCutAfterPage1()
    {
        var key = ErpPagedReader.KeyOf("productFeatureApplicabilityId");

        // رسیدن به totalItems
        var withTotal = new FakeErp((_, n) => KeylessPage(n, 1100, 500, withTotal: true));
        var t = await ErpPagedReader.ReadAllAsync(withTotal, "x", key);
        Assert.Equal(1100, t.Rows.Count);
        Assert.Equal(3, withTotal.Paths.Count);
        Assert.True(t.Complete);

        // بدون totalItems: صفحه‌ی ناقص
        var shortPage = new FakeErp((_, n) => KeylessPage(n, 1200, 500, withTotal: false));
        var s = await ErpPagedReader.ReadAllAsync(shortPage, "x", key);
        Assert.Equal(1200, s.Rows.Count);
        Assert.Equal(3, shortPage.Paths.Count);
        Assert.True(s.Complete);

        // بدون totalItems: صفحه‌ی خالی
        var empty = new FakeErp((_, n) => KeylessPage(n, 1000, 500, withTotal: false));
        var e = await ErpPagedReader.ReadAllAsync(empty, "x", key);
        Assert.Equal(1000, e.Rows.Count);
        Assert.Equal(3, empty.Paths.Count);
        Assert.True(e.Complete);

        // ردیف‌های بی‌کلید یکسان در صفحه‌های مختلف حذف تکراری نمی‌شوند (کلیدی برای مقایسه نیست)
        var sameKeyless = new FakeErp((_, n) => n <= 2 ? Envelope(new[] { Keyless(1), Keyless(2) }, null) : Envelope(Array.Empty<object>(), null));
        var d = await ErpPagedReader.ReadAllAsync(sameKeyless, "x", key, new ErpPagedReader.Options { PageSize = 2 });
        Assert.Equal(4, d.Rows.Count);
        Assert.Equal(3, sameKeyless.Paths.Count);
        Assert.Equal(0, withTotal.Writes + shortPage.Writes + empty.Writes + sameKeyless.Writes);
    }

    [Fact]
    public async Task Reader_KeylessRows_ReportWarningOnce_KeyedReadHasNone()
    {
        var key = ErpPagedReader.KeyOf("productFeatureApplicabilityId");

        // صفحه‌ی ۱ کلیددار، صفحه‌ی ۲ و ۳ بی‌کلید: هشدار از اولین صفحه‌ی بی‌کلید (۲) و فقط یک بار
        var mixed = new FakeErp((_, n) => n == 1
            ? Envelope(new[] { Inv(1), Inv(2) }, 5)
            : n == 2 ? Envelope(new[] { Keyless(3), Keyless(4) }, 5) : Envelope(new[] { Keyless(5) }, 5));
        var m = await ErpPagedReader.ReadAllAsync(mixed, "x", key, new ErpPagedReader.Options { PageSize = 2 });
        Assert.Equal(5, m.Rows.Count);
        Assert.Equal(3, m.KeylessRows);
        Assert.NotNull(m.KeylessWarning);
        Assert.Contains("صفحه‌ی 2", m.KeylessWarning);
        Assert.True(m.Complete);

        // همه کلیددار: بدون هشدار
        var keyed = await ErpPagedReader.ReadAllAsync(new FakeErp((_, n) => InvPage(n, 900)), "x", key);
        Assert.Equal(0, keyed.KeylessRows);
        Assert.Null(keyed.KeylessWarning);
    }

    [Fact]
    public async Task Reader_RepeatedPage_WithKeys_StillStops_KeylessRowKeepsPaging()
    {
        var key = ErpPagedReader.KeyOf("productFeatureApplicabilityId");

        // ERP که PageNo را نادیده می‌گیرد (همه کلیددار): صفحه‌ی ۲ تکراری → توقف، کامل
        var same = new FakeErp((_, _) => InvPage(1, 500, withTotal: false));
        var r = await ErpPagedReader.ReadAllAsync(same, "x", key);
        Assert.Equal(500, r.Rows.Count);
        Assert.Equal(2, same.Paths.Count);
        Assert.True(r.Complete);
        Assert.Null(r.KeylessWarning);

        // صفحه‌ی ۲: کلیددارها همه دیده‌شده ولی یک ردیف بی‌کلید دارد → صفحه‌ی تکراری نیست، خواندن ادامه می‌یابد
        var partial = new FakeErp((_, n) => n == 1
            ? Envelope(new[] { Inv(1), Inv(2) }, null)
            : n == 2 ? Envelope(new[] { Inv(1), Keyless(9) }, null) : Envelope(new[] { Inv(3) }, null));
        var p = await ErpPagedReader.ReadAllAsync(partial, "x", key, new ErpPagedReader.Options { PageSize = 2 });
        Assert.Equal(3, partial.Paths.Count);
        Assert.Equal(new[] { "1", "2", "-", "3" },
            p.Rows.Select(e => e.TryGetProperty("productFeatureApplicabilityId", out var v) ? v.GetRawText() : "-"));
        Assert.Equal(1, p.KeylessRows);
        Assert.True(p.Complete);
        Assert.Equal(0, same.Writes + partial.Writes);
    }

    // --- کاردکس روزانه

    private sealed class FakeConsumption : ISalesConsumptionCalculationService
    {
        public Task<NSSemroonBranchApp.Application.Common.SalesConsumptionRunResultDto> RunAsync(CurrentUserInfo user, DateOnly date)
            => Task.FromResult(new NSSemroonBranchApp.Application.Common.SalesConsumptionRunResultDto { Success = true });
        public Task<List<NSSemroonBranchApp.Application.Common.SalesConsumptionItemDto>> GetDayAsync(int facilityId, DateOnly date) => throw new NotImplementedException();
        public Task<byte[]> ExportExcelAsync(int facilityId, DateOnly from, DateOnly to) => throw new NotImplementedException();
    }

    private sealed class OpenDays : IDayClosureService
    {
        public Task<bool> IsClosedAsync(int facilityId, DateOnly date) => Task.FromResult(false);
        public Task<NSSemroonBranchApp.Application.Common.DayClosureStatusDto> GetStatusAsync(int facilityId, DateOnly date) => throw new NotImplementedException();
        public Task<List<NSSemroonBranchApp.Application.Common.DayClosureStatusDto>> GetStatusRangeAsync(int facilityId, DateOnly from, DateOnly to) => throw new NotImplementedException();
        public Task<NSSemroonBranchApp.Application.Common.DayClosureResultDto> CloseDayAsync(int facilityId, DateOnly date, int adminUserId) => throw new NotImplementedException();
        public Task<NSSemroonBranchApp.Application.Common.DayClosureResultDto> ReopenDayAsync(int facilityId, DateOnly date, int adminUserId) => throw new NotImplementedException();
        public Task<NSSemroonBranchApp.Application.Common.PeriodClosureResultDto> ClosePeriodAsync(int facilityId, DateOnly from, DateOnly to, int adminUserId) => throw new NotImplementedException();
    }

    private static readonly DateOnly LedgerDay = new(2026, 10, 12);

    /// <summary>یک ردیف کاردکس موجود (دریافتی=۳) تا ببینیم اجرای ناموفق آن را دست نمی‌زند.</summary>
    private void SeedLedgerRow()
    {
        using var db = NewDb();
        db.DailyInventoryLedgerEntries.Add(new NSSemroonBranchApp.Domain.Entities.DailyInventoryLedgerEntry
        {
            FacilityId = 11, ItemId = 5, ItemName = "کالا ۵", LedgerDate = LedgerDay,
            OpeningQty = 10, ReceiptsQty = 3, ClosingQty = 13, CalculatedAt = SeededAt
        });
        db.SaveChanges();
    }

    private async Task<NSSemroonBranchApp.Application.Common.DailyLedgerRunResultDto> RunLedger(FakeErp erp)
    {
        using var db = NewDb();
        var service = new DailyLedgerService(db, new Factory(erp), new FakeConsumption(), new OpenDays(), new ItemMetadataLookupService());
        return await service.RunAsync(Clerk(), LedgerDay);
    }

    private static readonly DateTime SeededAt = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private (decimal Receipts, decimal Closing, DateTime CalculatedAt, int Rows) LedgerState()
    {
        using var db = NewDb();
        var row = db.DailyInventoryLedgerEntries.Single(l => l.ItemId == 5);
        return (row.ReceiptsQty, row.ClosingQty, row.CalculatedAt, db.DailyInventoryLedgerEntries.Count());
    }

    /// <summary>رسیدها: صفحه‌ی ۱ پانصد سند کالای ۵؛ صفحه‌ی ۲ با پاسخ داده‌شده. حواله‌ها و موجودی کامل.</summary>
    private static FakeErp LedgerErp(string receiptsPage2) => new((path, n) =>
    {
        if (path.StartsWith("receipts?"))
            return n == 1 ? Envelope(Enumerable.Range(1, 500).Select(i => DocWithLine(i, 5, 1)), 600) : receiptsPage2;
        if (path.StartsWith("issuances?")) return Envelope(Array.Empty<object>(), 0);
        if (path.StartsWith("inventory-items?")) return InvPage(n, 10);
        throw new InvalidOperationException("unexpected " + path);
    });

    [Fact]
    public async Task DailyLedger_ReceiptsFailOnPage2_WritesNothing_AndFailsTheDay()
    {
        SeedLedgerRow();
        var erp = LedgerErp(Refused);
        var result = await RunLedger(erp);

        Assert.False(result.Success);
        Assert.Contains("ذخیره نشد", result.Message);
        var state = LedgerState();
        Assert.Equal(3, state.Receipts);   // نه ۵۰۰ (ناقص) و نه صفر
        Assert.Equal(13, state.Closing);
        Assert.Equal(SeededAt, state.CalculatedAt);
        Assert.Equal(1, state.Rows);
        Assert.Equal(0, erp.Writes);

        // مستقیم: جمع رسیدها روی فهرست ناقص خطا می‌دهد، نه جمع ناقص
        await Assert.ThrowsAsync<ErpIncompleteListException>(() => DailyLedgerService.GetReceiptsSumByItemAsync(LedgerErp(Refused), 11, LedgerDay));
    }

    [Theory]
    [InlineData("{\"succeeded\":true,\"result\":{\"foo\":1}}")] // ساختار بدشکل
    [InlineData("<html>bad gateway</html>")]                      // JSON نیست (قبلاً = فهرست خالی = دریافتی صفر ذخیره می‌شد)
    public async Task DailyLedger_MalformedLaterPage_IsNotSavedAsEmpty(string page2)
    {
        SeedLedgerRow();
        var erp = LedgerErp(page2);
        var result = await RunLedger(erp);

        Assert.False(result.Success);
        var state = LedgerState();
        Assert.Equal(3, state.Receipts);
        Assert.Equal(SeededAt, state.CalculatedAt);
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public async Task DailyLedger_CompleteRead_StillSaves()
    {
        SeedLedgerRow();
        var erp = LedgerErp(Envelope(Enumerable.Range(501, 100).Select(i => DocWithLine(i, 5, 1)), 600));
        var result = await RunLedger(erp);

        Assert.True(result.Success);
        Assert.DoesNotContain(result.Warnings, w => w.Contains(ErpPagedReader.IncompleteWarning));
        var state = LedgerState();
        Assert.Equal(600, state.Receipts);
        Assert.Equal(610, state.Closing);
        Assert.NotEqual(SeededAt, state.CalculatedAt);
        Assert.Equal(0, erp.Writes);
    }

    // --- snapshot شبانه و reconcile تاریخ‌دار

    private sealed class ListLogger<T> : ILogger<T>
    {
        public readonly List<(LogLevel Level, string Message)> Entries = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class Resolver : IFacilityErpCredentialResolver
    {
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId) => Task.FromResult<CurrentUserInfo?>(Clerk(facilityId));
    }

    /// <summary>کاردکس جعلی: فقط اجرا را می‌شمارد (چیزی نمی‌نویسد).</summary>
    private sealed class NoopLedger : IDailyLedgerService
    {
        public Task<NSSemroonBranchApp.Application.Common.DailyLedgerRunResultDto> RunAsync(CurrentUserInfo user, DateOnly date)
            => Task.FromResult(new NSSemroonBranchApp.Application.Common.DailyLedgerRunResultDto { Success = true });
        public Task<List<NSSemroonBranchApp.Application.Common.DailyLedgerRowDto>> GetDayAsync(int facilityId, DateOnly date) => throw new NotImplementedException();
        public Task<NSSemroonBranchApp.Application.Common.DailyLedgerPeriodResultDto> GetPeriodAsync(int facilityId, string facilityName, DateOnly from, DateOnly to) => throw new NotImplementedException();
        public Task<byte[]> ExportExcelAsync(int facilityId, DateOnly from, DateOnly to) => throw new NotImplementedException();
    }

    private (DailyInventorySnapshotService Service, ListLogger<DailyInventorySnapshotService> Log) Snapshot(FakeErp erp)
    {
        var services = new ServiceCollection();
        services.AddDbContext<BranchDbContext>(o => o.UseSqlite(_conn));
        services.AddSingleton<IErpClientFactory>(new Factory(erp));
        services.AddSingleton<IFacilityErpCredentialResolver>(new Resolver());
        services.AddSingleton<IDailyLedgerService>(new NoopLedger());
        services.AddSingleton<IDayClosureService>(new OpenDays());
        var provider = services.BuildServiceProvider();
        var log = new ListLogger<DailyInventorySnapshotService>();
        return (new DailyInventorySnapshotService(provider.GetRequiredService<IServiceScopeFactory>(), log), log);
    }

    private static readonly NSSemroonBranchApp.Domain.Entities.Facility[] Branch11 =
        { new() { Id = 11, Name = "شعبه‌ی تست" } };

    private int LedgerRowCount() { using var db = NewDb(); return db.DailyInventoryLedgerEntries.Count(); }

    [Fact]
    public async Task NightlySnapshot_IncompleteLiveRead_WritesNothing_LogsFacilityAndReason()
    {
        var erp = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : Refused);
        var (service, log) = Snapshot(erp);
        await service.RunSnapshotForFacilitiesAsync(Branch11);

        Assert.Equal(0, LedgerRowCount());
        var error = Assert.Single(log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("شعبه‌ی تست", error.Message);
        Assert.Contains("timeout", error.Message);
        Assert.DoesNotContain(log.Entries, e => e.Level == LogLevel.Information);
        Assert.Equal(0, erp.Writes);

        // کنترل: فهرست کامل ذخیره می‌شود
        var ok = new FakeErp((_, n) => InvPage(n, 900));
        await Snapshot(ok).Service.RunSnapshotForFacilitiesAsync(Branch11);
        Assert.Equal(900, LedgerRowCount());
    }

    [Fact]
    public async Task DatedReconcile_IncompleteRead_WritesNothing()
    {
        var erp = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : WrongShape);
        var (service, log) = Snapshot(erp);
        var messages = await service.ReconcileDateForFacilitiesAsync(Branch11, new DateOnly(2026, 10, 11));

        Assert.Equal(0, LedgerRowCount());
        Assert.Contains("ذخیره نشد", Assert.Single(messages));
        Assert.Contains(log.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("شعبه‌ی تست"));
        Assert.Equal(0, erp.Writes);
    }

    // --- نمایش/خروجی: هشدار فارسی، شکل قبلی دست‌نخورده

    [Fact]
    public async Task InventoryLive_Incomplete_SameBody_PlusWarningHeader()
    {
        var erp = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : Refused);
        var controller = new InventoryController(new FakeUsers(Clerk()), new Factory(erp));
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer t";
        controller.ControllerContext = new ControllerContext { HttpContext = http };

        var ok = Assert.IsType<OkObjectResult>(await controller.GetLive());
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value));
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(500, doc.RootElement.GetArrayLength());
        Assert.Equal("true", http.Response.Headers["X-Erp-List-Incomplete"].ToString());
        Assert.Equal(ErpPagedReader.IncompleteWarning, Uri.UnescapeDataString(http.Response.Headers["X-Erp-Warning"].ToString()));

        // کامل: بدون هدر
        var full = new InventoryController(new FakeUsers(Clerk()), new Factory(new FakeErp((_, n) => InvPage(n, 900))));
        var http2 = new DefaultHttpContext();
        http2.Request.Headers.Authorization = "Bearer t";
        full.ControllerContext = new ControllerContext { HttpContext = http2 };
        await full.GetLive();
        Assert.False(http2.Response.Headers.ContainsKey("X-Erp-List-Incomplete"));
    }

    [Fact]
    public async Task MonthlyAndCountExcel_Incomplete_AddWarningSheet_FirstSheetUnchanged()
    {
        var erp = new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : Refused);
        using var db = NewDb();

        var monthly = await new MonthlyInventoryService(db, new Factory(erp)).ExportExcelAsync(Clerk(), LedgerDay);
        var count = await new InventoryCountService(db, new Factory(erp), null!).ExportExcelAsync(Clerk(), LedgerDay);
        foreach (var bytes in new[] { monthly, count })
        {
            using var wb = new XLWorkbook(new MemoryStream(bytes));
            Assert.Equal(2, wb.Worksheets.Count);
            Assert.Equal(501, wb.Worksheet(1).LastRowUsed()!.RowNumber());
            Assert.Equal("شناسه کالا", wb.Worksheet(1).Cell(1, 1).GetString());
            Assert.Equal(ErpPagedReader.IncompleteWarning, wb.Worksheet(2).Cell(1, 1).GetString());
        }

        // کامل: فقط یک برگه، مثل قبل
        var fullBytes = await new MonthlyInventoryService(db, new Factory(new FakeErp((_, n) => InvPage(n, 900)))).ExportExcelAsync(Clerk(), LedgerDay);
        using (var wb = new XLWorkbook(new MemoryStream(fullBytes))) Assert.Single(wb.Worksheets);
        Assert.Equal(0, erp.Writes);
    }

    [Fact]
    public async Task ItemMetadata_Incomplete_ReportsStatus()
    {
        var (items, complete) = await new ItemMetadataLookupService()
            .GetForFacilityWithStatusAsync(new FakeErp((_, n) => n == 1 ? InvPage(1, 900) : Refused), 11);
        Assert.False(complete);
        Assert.Equal(500, items.Count);

        var (all, full) = await new ItemMetadataLookupService().GetForFacilityWithStatusAsync(new FakeErp((_, n) => InvPage(n, 900)), 11);
        Assert.True(full);
        Assert.Equal(900, all.Count);
    }
}
