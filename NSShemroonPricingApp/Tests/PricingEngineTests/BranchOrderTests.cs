using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// سفارش‌گذاری شعبه: کل جدول ورودی/خروجی پلن (پر شدن لیست، ثبت موقت، تأیید، ارسال، تایم‌اوت، رد ERP، ارسال دوباره، ویرایش لیست)،
/// برچسب‌های احراز هویت/محدوده‌ی شعبه، و این‌که بدنه‌ی حواله‌ی MRP بعد از جدا شدن IssuanceWriter عوض نشده.
/// ERP جعلی؛ هیچ تماس واقعی. FacilityIds سراسری عوض می‌شود → همان کالکشن غیرموازی IssuanceWriteSafetyTests.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class BranchOrderTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public BranchOrderTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        Configure(1044);
    }

    public void Dispose()
    {
        Configure(1044);
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static void Configure(int central) => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = central,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    // ------------------------------------------------------------------ ERP جعلی

    private sealed class FakeErp : IErpClient
    {
        public Func<string, string> Get = p => throw new InvalidOperationException("GET not expected: " + p);
        public readonly Queue<Func<string>> PostResults = new();
        public readonly List<string> Gets = new();
        public readonly List<string> Posts = new();
        public readonly List<string> Bodies = new();

        public Task<string> GetAsync(string path) { Gets.Add(path); return Task.FromResult(Get(path)); }
        public Task<string> PostAsync(string path, object body)
        {
            Posts.Add(path);
            Bodies.Add(JsonSerializer.Serialize(body));
            if (PostResults.Count == 0) throw new InvalidOperationException("unexpected POST: " + path);
            return Task.FromResult(PostResults.Dequeue()());
        }
        public Task<string> PostAsync(string path) => PostAsync(path, new object());
        public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("PUT not expected: " + path);
        public Task<string> PutAsync(string path) => throw new InvalidOperationException("PUT not expected: " + path);
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public readonly List<string> Usernames = new();
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) { Usernames.Add(username); return _client; }
    }

    private sealed class Resolver : IFacilityErpCredentialResolver
    {
        private readonly bool _has;
        public readonly List<int> Asked = new();
        public Resolver(bool has = true) { _has = has; }
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId)
        {
            Asked.Add(facilityId);
            return Task.FromResult(_has
                ? new CurrentUserInfo { UserId = 99, FacilityId = facilityId, Role = BranchRoles.Branch, ErpUsername = "branch-erp-" + facilityId, ErpPasswordDecrypted = "p" }
                : null);
        }
    }

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });
    private static Func<string> PostOk(string refNo) => () => "{\"succeeded\":true,\"result\":\"" + refNo + "\"}";
    private static Func<string> Refused(string msg) => () => "{\"succeeded\":false,\"error\":{\"message\":\"" + msg + "\"}}";
    private static Func<string> Timeout() => () => throw new TaskCanceledException("timeout");
    private static Func<string> Gateway(int status) => () => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("status " + status, status, "");

    private static string BranchInventory(string path)
    {
        Assert.StartsWith("inventory-items?FacilityId=11", path);
        var page = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
        if (page > 1) return Ok(new { items = Array.Empty<object>(), totalItems = 2 });
        return Ok(new
        {
            items = new object[]
            {
                new { productFeatureApplicabilityId = 5, productTitle = "برنج", unitId = 3, unitTitle = "کیلوگرم", onHandQty = 2m, productType = 1, categoryId = 10, categoryTitle = "غلات" },
                new { productFeatureApplicabilityId = 6, productTitle = "روغن", unitId = 4, unitTitle = "لیتر", onHandQty = 1m, productType = 2, categoryId = 20, categoryTitle = "روغن‌ها" }
            },
            totalItems = 2
        });
    }

    /// <summary>
    /// جست‌وجوی نوع کالا (product-feature-applicabilities?ProductType=n): ۱ = {۵، ۷}، ۲ = {۶}، ۳ = خالی. صفحه‌ی دوم خالی.
    /// null = این مسیر مال جست‌وجوی نوع نیست.
    /// </summary>
    private static string? TypeLookup(string path)
    {
        if (!path.StartsWith("product-feature-applicabilities?ProductType=")) return null;
        var code = int.Parse(path.Split("ProductType=")[1].Split('&')[0]);
        var page = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
        var ids = page > 1 ? Array.Empty<int>() : code switch { 1 => new[] { 5, 7 }, 2 => new[] { 6 }, _ => Array.Empty<int>() };
        return Ok(new { items = ids.Select(id => new { id, title = "کالا " + id }).ToArray(), totalItems = ids.Length });
    }

    /// <summary>کالاهای فعال انبار مرکزی: ۵، ۶، ۷ (۷ بدون نام/واحد در active-items → از inventory-items انبار ۱۰۴۴)، ۸ بدون واحد در هیچ‌جا.</summary>
    private static string CentralErp(string path)
    {
        if (TypeLookup(path) is string types) return types;
        if (path.StartsWith("facilities/1044/active-items?"))
            return Ok(new
            {
                items = new object[]
                {
                    new { productFeatureApplicabilityId = 5, productTitle = "برنج", unitId = 3, unitTitle = "کیلوگرم" },
                    new { productFeatureApplicabilityId = 6, productTitle = "روغن", unitId = 4, unitTitle = "لیتر" },
                    new { productFeatureApplicabilityId = 7 },
                    new { productFeatureApplicabilityId = 8 }
                },
                totalItems = 4
            });
        if (path.StartsWith("inventory-items?FacilityId=1044"))
            return Ok(new { items = new object[] { new { productFeatureApplicabilityId = 7, productTitle = "عدس", unitId = 3, unitTitle = "کیلوگرم", onHandQty = 50m, categoryId = 30, categoryTitle = "حبوبات" } }, totalItems = 1 });
        if (path.StartsWith("inventory-items?FacilityId=11")) return BranchInventory(path);
        throw new InvalidOperationException("GET not expected: " + path);
    }

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch, ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private static CurrentUserInfo Admin() => new()
    {
        UserId = 1, FacilityId = 0, FacilityName = "ادمین کل", Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true
    };

    private BranchOrderService Svc(BranchDbContext db, FakeErp erp, Resolver? resolver = null)
        => new(db, new Factory(erp), resolver ?? new Resolver());

    private static async Task<BranchOrderException> Refuses(Func<Task> act, int status, string code)
    {
        var ex = await Assert.ThrowsAsync<BranchOrderException>(act);
        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(code, ex.Code);
        return ex;
    }

    /// <summary>لیست شعبه‌ی ۱۱ را پر می‌کند و یک سفارش با وضعیت دلخواه می‌سازد.</summary>
    private async Task<int> NewOrder(BranchOrderStatus status = BranchOrderStatus.Draft, decimal qty5 = 10m, decimal qty6 = 0m)
    {
        using var db = NewDb();
        var erp = new FakeErp { Get = BranchInventory };
        var svc = Svc(db, erp);
        await svc.GetItemListAsync(Clerk(), 11);
        var r = await svc.SaveDraftAsync(Clerk(), new SaveBranchOrderRequest
        {
            FacilityId = 11, RequiredDate = new DateOnly(2026, 10, 25),
            Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = qty5 }, new SaveBranchOrderLineRequest { ItemId = 6, Qty = qty6 } }
        });
        if (status != BranchOrderStatus.Draft)
        {
            var o = db.BranchOrders.Single(x => x.Id == r.Order.Id);
            o.Status = status;
            if (status == BranchOrderStatus.Sent) o.ErpReferenceNo = "REF-OLD";
            db.SaveChanges();
        }
        return r.Order.Id;
    }

    private BranchOrder Reload(int id)
    {
        using var db = NewDb();
        return db.BranchOrders.Include(o => o.Lines).AsNoTracking().Single(o => o.Id == id);
    }

    // ------------------------------------------------------------------ لیست کالا

    [Fact]
    public async Task FirstOpen_SeedsListFromBranchInventory_OnceAndSaved()
    {
        using var db = NewDb();
        var erp = new FakeErp { Get = BranchInventory };
        var svc = Svc(db, erp);

        var first = await svc.GetItemListAsync(Clerk(), 11);
        Assert.True(first.SeededNow);
        Assert.Equal(new[] { 5, 6 }, first.Items.Select(i => i.ItemId).OrderBy(x => x));
        Assert.Equal("کیلوگرم", first.Items.Single(i => i.ItemId == 5).UnitTitle);
        Assert.Empty(erp.Posts);

        var gets = erp.Gets.Count;
        var second = await svc.GetItemListAsync(Clerk(), 11);
        Assert.False(second.SeededNow);
        Assert.Equal(2, second.Items.Count);
        Assert.Equal(gets, erp.Gets.Count); // بار دوم ERP خوانده نمی‌شود
        Assert.Equal(2, NewDb().BranchOrderItemListEntries.Count(e => e.FacilityId == 11));
    }

    [Fact]
    public async Task FirstOpen_ErpReadFails_502_NothingSaved()
    {
        using (var db = NewDb())
        {
            var erp = new FakeErp { Get = _ => throw new HttpRequestException("down") };
            var ctl = WithUser(new BranchOrderController(Svc(db, erp)), Clerk());
            var r = await ctl.Items(11);
            Assert.Equal(502, StatusOf(r));
            Assert.Equal("erp_unavailable", Prop(r, "code"));
        }
        Assert.Equal(0, NewDb().BranchOrderItemListEntries.Count());
    }

    [Fact]
    public async Task SeedForAdmin_UsesBranchProfileCredentials()
    {
        using var db = NewDb();
        var erp = new FakeErp { Get = BranchInventory };
        var factory = new Factory(erp);
        var resolver = new Resolver();
        var list = await new BranchOrderService(db, factory, resolver).GetItemListAsync(Admin(), 11);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(new[] { 11 }, resolver.Asked);
        Assert.Equal(new[] { "branch-erp-11" }, factory.Usernames);
    }

    [Fact]
    public async Task AdjustList_AddFromCentral_Remove_ExistingOrdersUntouched()
    {
        var orderId = await NewOrder(qty5: 4m);
        using var db = NewDb();
        var erp = new FakeErp { Get = CentralErp };
        var svc = Svc(db, erp);

        var central = await svc.GetCentralItemsAsync(Admin(), 11);
        // ۷: نام و واحد از inventory-items انبار مرکزی؛ ۸ بدون واحد کنار گذاشته می‌شود
        Assert.Equal(new[] { 5, 6, 7 }, central.Items.Select(i => i.ItemId).OrderBy(x => x));
        Assert.Equal("عدس", central.Items.Single(i => i.ItemId == 7).ItemName);
        Assert.Equal(3, central.Items.Single(i => i.ItemId == 7).UnitId);

        var after = await svc.AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, AddItemIds = { 7 }, RemoveItemIds = { 5 } });
        Assert.Equal(new[] { 6, 7 }, after.Items.Select(i => i.ItemId).OrderBy(x => x));

        // سفارش قبلی همان snapshot خودش را دارد
        var order = Reload(orderId);
        Assert.Equal("برنج", order.Lines.Single().ItemName);
        Assert.Equal(4m, order.Lines.Single().Qty);

        // حذف همه‌ی اقلام دوباره از ERP پر نمی‌کند («یک‌بار»)
        await svc.AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, RemoveItemIds = { 6, 7 } });
        var gets = erp.Gets.Count;
        var empty = await svc.GetItemListAsync(Admin(), 11);
        Assert.Empty(empty.Items);
        Assert.Equal(gets, erp.Gets.Count);

        // افزودن دوباره همان ردیف را فعال می‌کند
        var readd = await svc.AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, AddItemIds = { 5 } });
        Assert.Equal(new[] { 5 }, readd.Items.Select(i => i.ItemId));
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task AdjustList_ItemNotInCentralActive_400_NothingChanged()
    {
        await NewOrder();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp { Get = CentralErp });
        var ex = await Refuses(() => svc.AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, AddItemIds = { 999 } }), 400, "not_in_central");
        Assert.Contains("999", ex.Message);
        Assert.Equal(new[] { 5, 6 }, NewDb().BranchOrderItemListEntries.Where(e => e.FacilityId == 11 && e.IsActive).Select(e => e.ItemId).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task AdjustList_And_CentralItems_BranchUserRefused()
    {
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await Refuses(() => svc.AdjustItemListAsync(Clerk(), new AdjustBranchOrderItemsRequest { FacilityId = 11, AddItemIds = { 5 } }), 403, "forbidden");
        await Refuses(() => svc.GetCentralItemsAsync(Clerk(), 11), 403, "forbidden");
    }

    // ------------------------------------------------------------------ ثبت موقت

    [Fact]
    public async Task SaveDraft_StoresPositiveLinesWithSnapshot_AndBranchCanEditDraft()
    {
        var id = await NewOrder(qty5: 2.5m, qty6: 0m);
        var o = Reload(id);
        Assert.Equal(BranchOrderStatus.Draft, o.Status);
        Assert.Equal(new DateOnly(2026, 10, 25), o.RequiredDate);
        var line = Assert.Single(o.Lines); // مقدار ۰ ذخیره نمی‌شود
        Assert.Equal((5, "برنج", 3, "کیلوگرم", 2.5m), (line.ItemId, line.ItemName, line.UnitId, line.UnitTitle, line.Qty));

        using var db = NewDb();
        var r = await Svc(db, new FakeErp()).SaveDraftAsync(Clerk(), new SaveBranchOrderRequest
        {
            FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 10, 26),
            Lines = { new SaveBranchOrderLineRequest { ItemId = 6, Qty = 3m } }
        });
        Assert.Equal("Draft", r.Order.Status);
        var edited = Reload(id);
        Assert.Equal(new DateOnly(2026, 10, 26), edited.RequiredDate);
        Assert.Equal(6, Assert.Single(edited.Lines).ItemId);
    }

    [Theory]
    [InlineData(BranchOrderStatus.Draft)]
    [InlineData(BranchOrderStatus.Approved)]
    [InlineData(BranchOrderStatus.Sent)]
    public async Task OrderExcel_AnyStatus_OwnFacilityFile_OtherFacility404(BranchOrderStatus status)
    {
        var id = await NewOrder(status, qty5: 4m);
        using var db = NewDb();
        var erp = new FakeErp();

        var file = Assert.IsType<FileContentResult>(await WithUser(new BranchOrderController(Svc(db, erp)), Clerk()).OrderExcel(id));
        Assert.Equal("order-" + id + ".xlsx", file.FileDownloadName);
        using (var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(file.FileContents)))
        {
            var ws = wb.Worksheet(1);
            Assert.True(ws.RightToLeft);
            Assert.Equal("Tahoma", ws.Style.Font.FontName);
            Assert.Equal("درخواست کالا از انبار مرکزی", ws.Cell(1, 1).GetString());
            Assert.Equal(id, ws.Cell(4, 3).GetValue<int>()); // شماره سفارش عدد است، نه متن
            Assert.Equal("#,##0", ws.Cell(10, 5).Style.NumberFormat.Format); // مقدار صحیح بدون «.» انتهایی
            var used = ws.RangeUsed()!.CellsUsed().Select(c => c.GetString()).ToList();
            Assert.Contains("برنج", used);
            Assert.Contains("مقدار", used);
        }

        // شعبه‌ی دیگر: همان ۴۰۴ «پیدا نشد»؛ ادمین کل: مجاز (مشاهده)
        var other = await WithUser(new BranchOrderController(Svc(db, erp)), Clerk(44)).OrderExcel(id);
        Assert.Equal(404, StatusOf(other));
        Assert.IsType<FileContentResult>(await WithUser(new BranchOrderController(Svc(db, erp)), Admin()).OrderExcel(id));
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Gets);
    }

    [Fact]
    public async Task SaveDraft_NegativeQtyOrMissingDate_400()
    {
        await NewOrder();
        using var db = NewDb();
        var ctl = WithUser(new BranchOrderController(Svc(db, new FakeErp())), Clerk());
        var neg = await ctl.SaveDraft(new SaveBranchOrderRequest { FacilityId = 11, RequiredDate = new DateOnly(2026, 10, 25), Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = -1m } } });
        Assert.Equal(400, StatusOf(neg));
        Assert.Equal("negative_qty", Prop(neg, "code"));
        var noDate = await ctl.SaveDraft(new SaveBranchOrderRequest { FacilityId = 11, Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = 1m } } });
        Assert.Equal(400, StatusOf(noDate));
        Assert.Equal("required_date_missing", Prop(noDate, "code"));
        var unknown = await ctl.SaveDraft(new SaveBranchOrderRequest { FacilityId = 11, RequiredDate = new DateOnly(2026, 10, 25), Lines = { new SaveBranchOrderLineRequest { ItemId = 12345, Qty = 1m } } });
        Assert.Equal(400, StatusOf(unknown));
        Assert.Equal(1, NewDb().BranchOrders.Count()); // فقط سفارش NewOrder
    }

    [Fact]
    public async Task BranchUser_OtherFacility_Refused_AndCannotSeeOthersOrders()
    {
        var id = await NewOrder();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await Refuses(() => svc.GetItemListAsync(Clerk(44), 11), 403, "forbidden");
        await Refuses(() => svc.ListOrdersAsync(Clerk(44), 11), 403, "forbidden");
        await Refuses(() => svc.GetOrderAsync(Clerk(44), id), 404, "not_found");
        Assert.Empty(await svc.ListOrdersAsync(Clerk(44), 44));
        Assert.Single(await svc.ListOrdersAsync(Clerk(11), 11));
    }

    // ------------------------------------------------------------------ تأیید / برگشت (کاربر همان شعبه؛ تغییر کاربر ۲۰۲۶-۱۰-۲۱)

    private static CurrentUserInfo ClerkWithoutErp() => new()
    {
        UserId = 8, FacilityId = 11, FacilityName = "شعبه", Role = BranchRoles.Branch, ErpUsername = "", ErpPasswordDecrypted = ""
    };

    [Fact]
    public async Task Approve_BranchUserOnOwnDraft_ThenLocked_AdminForbidden()
    {
        var id = await NewOrder();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());

        var adminEx = await Refuses(() => svc.ApproveAsync(Admin(), id), 403, "forbidden");
        Assert.Equal(BranchOrderService.BranchUserOnlyMessage, adminEx.Message);
        await Refuses(() => svc.ApproveAsync(Clerk(44), id), 404, "not_found"); // شعبه‌ی دیگر
        Assert.Equal(BranchOrderStatus.Draft, Reload(id).Status);

        var r = await svc.ApproveAsync(Clerk(), id);
        Assert.Equal("Approved", r.Order.Status);
        var saved = Reload(id);
        Assert.Equal(BranchOrderStatus.Approved, saved.Status);
        Assert.Equal(7, saved.ApprovedByUserId);

        await Refuses(() => svc.ApproveAsync(Clerk(), id), 400, "not_draft");
        await Refuses(() => svc.SaveDraftAsync(Clerk(), new SaveBranchOrderRequest { FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 10, 25) }), 400, "not_draft");
        Assert.Single(Reload(id).Lines);
    }

    [Fact]
    public async Task SaveDraft_SuperAdmin_Forbidden_NothingSaved_ButCanView()
    {
        var id = await NewOrder();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await Refuses(() => svc.SaveDraftAsync(Admin(), new SaveBranchOrderRequest { FacilityId = 11, RequiredDate = new DateOnly(2026, 10, 25), Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = 1m } } }), 403, "forbidden");
        await Refuses(() => svc.SaveDraftAsync(Admin(), new SaveBranchOrderRequest { FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 10, 30) }), 403, "forbidden");
        Assert.Equal(1, NewDb().BranchOrders.Count());
        Assert.Equal(new DateOnly(2026, 10, 25), Reload(id).RequiredDate);
        // ادمین کل همچنان می‌بیند
        Assert.Single(await svc.ListOrdersAsync(Admin(), 11));
        Assert.Equal(id, (await svc.GetOrderAsync(Admin(), id)).Id);
    }

    [Fact]
    public async Task ReturnToDraft_BranchUserOnApprovedOnly_ThenEditableAgain_AdminForbidden()
    {
        var id = await NewOrder(BranchOrderStatus.Approved);
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await Refuses(() => svc.ReturnToDraftAsync(Admin(), id), 403, "forbidden");
        Assert.Equal(BranchOrderStatus.Approved, Reload(id).Status);
        var r = await svc.ReturnToDraftAsync(Clerk(), id);
        Assert.Equal("Draft", r.Order.Status);
        await Refuses(() => svc.ReturnToDraftAsync(Clerk(), id), 400, "not_approved");
        await svc.SaveDraftAsync(Clerk(), new SaveBranchOrderRequest { FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 10, 27), Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = 1m } } });
        Assert.Equal(new DateOnly(2026, 10, 27), Reload(id).RequiredDate);

        var sent = await NewOrder(BranchOrderStatus.Sent);
        await Refuses(() => svc.ReturnToDraftAsync(Clerk(), sent), 400, "not_approved");
    }

    // ------------------------------------------------------------------ ارسال

    [Fact]
    public async Task Send_Approved_OnePostFromCentralToBranch_Purpose7_OrderDate_OnlyPositiveLines_OwnErpAccount()
    {
        var id = await NewOrder(BranchOrderStatus.Approved, qty5: 10m);
        // ردیف صفر را مستقیم اضافه می‌کنیم تا «فقط مقدار > ۰ ارسال شود» در خود ارسال هم سنجیده شود
        using (var d = NewDb())
        {
            d.BranchOrderLines.Add(new BranchOrderLine { BranchOrderId = id, ItemId = 6, ItemName = "روغن", UnitId = 4, UnitTitle = "لیتر", Qty = 0m });
            d.SaveChanges();
        }

        using var db = NewDb();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("HV-1001"));
        var factory = new Factory(erp);
        var resolver = new Resolver();
        var r = await new BranchOrderService(db, factory, resolver).SendAsync(Clerk(), id);

        Assert.Equal("Sent", r.Order.Status);
        Assert.Equal("HV-1001", r.Order.ErpReferenceNo);
        Assert.Equal(new[] { "issuances" }, erp.Posts);
        Assert.Empty(erp.Gets);
        Assert.Equal("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-25T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":10}]}", erp.Bodies.Single());
        // اعتبار ERP خود کاربر شعبه (مثل MRP)، نه پروفایل شعبه از resolver
        Assert.Empty(resolver.Asked);
        Assert.Equal(new[] { "erp-user" }, factory.Usernames);

        var saved = Reload(id);
        Assert.Equal(BranchOrderStatus.Sent, saved.Status);
        Assert.Equal("HV-1001", saved.ErpReferenceNo);
        Assert.NotNull(saved.SentAt);
        Assert.Equal(7, saved.SentByUserId);
    }

    // ------------------------------------------------------------------ تگ «سفارش‌گذاری بار خشک» (description حواله)

    private static string? DescriptionOf(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : null;
    }

    [Fact]
    public async Task Send_DryGoodsTagged_ViaController_OneIssuanceWithDescription()
    {
        var id = await NewOrder(BranchOrderStatus.Approved, qty5: 10m);
        using var db = NewDb();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("HV-DG1"));
        var r = await WithUser(new BranchOrderController(Svc(db, erp)), Clerk()).Send(id, new DryGoodsTagRequest { DryGoods = true });

        Assert.Equal(200, (r as ObjectResult)?.StatusCode ?? 200);
        var body = erp.Bodies.Single();
        Assert.Equal("سفارش گذاری بار خشک", DescriptionOf(body));
        Assert.StartsWith("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-25T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":10}],\"description\":", body);
        Assert.Equal("HV-DG1", Reload(id).ErpReferenceNo);
    }

    [Fact]
    public async Task Send_DryGoodsUntaggedOrOldClient_ViaController_BodyExactlyAsBefore()
    {
        foreach (var request in new DryGoodsTagRequest?[] { null, new DryGoodsTagRequest(), new DryGoodsTagRequest { DryGoods = false } })
        {
            var id = await NewOrder(BranchOrderStatus.Approved, qty5: 10m);
            using var db = NewDb();
            var erp = new FakeErp();
            erp.PostResults.Enqueue(PostOk("HV-N"));
            await WithUser(new BranchOrderController(Svc(db, erp)), Clerk()).Send(id, request);
            Assert.Equal("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-25T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":10}]}", erp.Bodies.Single());
        }
    }

    [Fact]
    public async Task Send_AllQtyZero_400_NoPost()
    {
        var id = await NewOrder(BranchOrderStatus.Approved, qty5: 0m, qty6: 0m);
        using var db = NewDb();
        var erp = new FakeErp();
        await Refuses(() => Svc(db, erp).SendAsync(Clerk(), id), 400, "nothing_to_send");
        Assert.Empty(erp.Posts);
        Assert.Equal(BranchOrderStatus.Approved, Reload(id).Status);
    }

    [Fact]
    public async Task Send_NotApproved_400_NoPost()
    {
        var id = await NewOrder(BranchOrderStatus.Draft);
        using var db = NewDb();
        var erp = new FakeErp();
        await Refuses(() => Svc(db, erp).SendAsync(Clerk(), id), 400, "not_approved");
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Send_TimeoutOr5xx_504WriteUnknown_StatusStaysApproved()
    {
        foreach (var failure in new[] { Timeout(), Gateway(502), Gateway(504) })
        {
            var id = await NewOrder(BranchOrderStatus.Approved);
            using var db = NewDb();
            var erp = new FakeErp();
            erp.PostResults.Enqueue(failure);
            var ctl = WithUser(new BranchOrderController(Svc(db, erp)), Clerk());
            var r = await ctl.Send(id);
            Assert.Equal(504, StatusOf(r));
            Assert.Equal("erp_write_unknown", Prop(r, "code"));
            Assert.Equal(ErpWriteOutcomeUnknownException.BaseMessage, Prop(r, "message"));
            Assert.Single(erp.Posts);
            var o = Reload(id);
            Assert.Equal(BranchOrderStatus.Approved, o.Status);
            Assert.Null(o.ErpReferenceNo);
        }
    }

    [Fact]
    public async Task Send_ErpRefused_400WithErpMessage_StatusStaysApproved()
    {
        var id = await NewOrder(BranchOrderStatus.Approved);
        using var db = NewDb();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Refused("موجودی انبار مرکزی کافی نیست"));
        var r = await WithUser(new BranchOrderController(Svc(db, erp)), Clerk()).Send(id);
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("erp_refused", Prop(r, "code"));
        Assert.Equal("خطا در ثبت حواله در ERP: موجودی انبار مرکزی کافی نیست", Prop(r, "message"));
        Assert.Equal(BranchOrderStatus.Approved, Reload(id).Status);
        Assert.Null(Reload(id).ErpReferenceNo);
    }

    [Fact]
    public async Task Resend_AlreadySent_Refused_RefShown_NoPost()
    {
        var id = await NewOrder(BranchOrderStatus.Approved);
        using var db = NewDb();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("HV-7"));
        var svc = Svc(db, erp);
        await svc.SendAsync(Clerk(), id);

        var ex = await Refuses(() => svc.SendAsync(Clerk(), id), 400, "already_sent");
        Assert.Equal("HV-7", ex.ErpReferenceNo);
        Assert.Contains("HV-7", ex.Message);
        Assert.Single(erp.Posts);
        // قفل: نه ویرایش، نه تأیید، نه برگشت
        await Refuses(() => svc.SaveDraftAsync(Clerk(), new SaveBranchOrderRequest { FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 10, 25) }), 400, "not_draft");
        await Refuses(() => svc.ApproveAsync(Clerk(), id), 400, "not_draft");
        await Refuses(() => svc.ReturnToDraftAsync(Clerk(), id), 400, "not_approved");
    }

    [Fact]
    public async Task Send_Guards_CentralUnset_SameAsDestination_NoCredentials_NoPost()
    {
        var id = await NewOrder(BranchOrderStatus.Approved);
        var erp = new FakeErp();

        Configure(0);
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, erp).SendAsync(Clerk(), id), 400, "central_not_configured");
            Assert.Equal(IssuanceGuards.CentralWarehouseNotConfiguredMessage, ex.Message);
        }

        Configure(11); // مقصد = انبار مرکزی
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, erp).SendAsync(Clerk(), id), 400, "same_source_destination");
            Assert.Equal(IssuanceGuards.SameSourceAndDestinationMessage, ex.Message);
        }

        Configure(1044);
        using (var db = NewDb())
        {
            var factory = new Factory(erp);
            var resolver = new Resolver(); // پروفایل شعبه اعتبار دارد، ولی ارسال از resolver استفاده نمی‌کند
            var ex = await Refuses(() => new BranchOrderService(db, factory, resolver).SendAsync(ClerkWithoutErp(), id), 400, "no_erp_credentials");
            Assert.Equal(MrpPreconditions.NoErpCredentialsMessage, ex.Message);
            Assert.Empty(resolver.Asked);
            Assert.Empty(factory.Usernames);
        }

        Assert.Empty(erp.Posts);
        Assert.Equal(BranchOrderStatus.Approved, Reload(id).Status);
    }

    [Fact]
    public async Task Send_Approve_Return_SuperAdmin_403_NoErpCall()
    {
        var id = await NewOrder(BranchOrderStatus.Approved);
        using var db = NewDb();
        var erp = new FakeErp();
        var factory = new Factory(erp);
        var resolver = new Resolver();
        var ctl = WithUser(new BranchOrderController(new BranchOrderService(db, factory, resolver)), Admin());
        foreach (var r in new[] { await ctl.Send(id), await ctl.Approve(id), await ctl.ReturnToDraft(id) })
        {
            Assert.Equal(403, StatusOf(r));
            Assert.Equal("forbidden", Prop(r, "code"));
        }
        Assert.Empty(erp.Posts);
        Assert.Empty(factory.Usernames);
        Assert.Empty(resolver.Asked);
        Assert.Equal(BranchOrderStatus.Approved, Reload(id).Status);
    }

    // ------------------------------------------------------------------ احراز هویت و محدوده

    [Fact]
    public void Controller_ClassBranchAuthorize_FacilityScope_ListEditingAdminOnly()
    {
        var t = typeof(BranchOrderController);
        Assert.Single(t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false));
        Assert.Empty(((BranchAuthorizeAttribute)t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false)[0]).AllowedRoles);
        Assert.Single(t.GetCustomAttributes(typeof(FacilityScopeAttribute), false));

        string[] Roles(string action)
        {
            var m = t.GetMethods().Single(x => x.Name == action);
            var attr = (BranchAuthorizeAttribute?)m.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).SingleOrDefault()
                       ?? (BranchAuthorizeAttribute)t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Single();
            return attr.AllowedRoles.ToArray();
        }
        foreach (var a in new[] { "AdjustItems", "CentralItems" })
            Assert.Equal(new[] { BranchRoles.SuperAdmin }, Roles(a));
        // تأیید/برگشت/ارسال دیگر برچسب SuperAdmin ندارند؛ «کاربر همان شعبه» در سرویس بررسی می‌شود (ادمین کل ۴۰۳)
        foreach (var a in new[] { "Items", "Orders", "Order", "SaveDraft", "Facilities", "Approve", "ReturnToDraft", "Send", "SavePins" })
            Assert.Empty(Roles(a));
    }

    [Fact]
    public void FacilityScope_CoversQueryAndBody()
    {
        var args = new Dictionary<string, object?> { ["facilityId"] = (int?)11 };
        Assert.Equal(new[] { 11 }, FacilityScopeAttribute.RequestedFacilities(args));
        var body = new Dictionary<string, object?> { ["request"] = new SaveBranchOrderRequest { FacilityId = 44 } };
        Assert.Equal(new[] { 44 }, FacilityScopeAttribute.RequestedFacilities(body));
        var adjust = new Dictionary<string, object?> { ["request"] = new AdjustBranchOrderItemsRequest { FacilityId = 44 } };
        Assert.Equal(new[] { 44 }, FacilityScopeAttribute.RequestedFacilities(adjust));
        Assert.False(Clerk(11).CanAccessFacility(44));
    }

    [Fact]
    public void Facilities_BranchUserOnlyOwn_AdminAllExceptCentral()
    {
        var branch = WithUser(new BranchOrderController(new BranchOrderService(NewDb(), new Factory(new FakeErp()), new Resolver())), Clerk());
        var b = JsonSerializer.Serialize(((ObjectResult)branch.Facilities()).Value);
        Assert.Contains("11", b);
        Assert.DoesNotContain("44", b);
        Assert.DoesNotContain("1044", b);

        var admin = WithUser(new BranchOrderController(new BranchOrderService(NewDb(), new Factory(new FakeErp()), new Resolver())), Admin());
        var a = JsonSerializer.Serialize(((ObjectResult)admin.Facilities()).Value);
        Assert.Contains("11", a);
        Assert.Contains("44", a);
        Assert.DoesNotContain("1044", a);
    }

    // ------------------------------------------------------------------ MRP بدون تغییر

    [Fact]
    public async Task MrpIssue_BodyUnchangedAfterIssuanceWriterExtraction()
    {
        int calcId;
        using (var db = NewDb())
        {
            var calc = new MrpCalculation
            {
                FacilityId = 11, WorkingDate = new DateOnly(2026, 10, 12), Status = MrpCalculationStatus.Draft, CreatedByUserId = 7,
                Items =
                {
                    new MrpCalculationItem { ItemId = 5, ItemName = "کالا", UnitId = 3, SafetyStockQty = 8, OnHandQty = 5, ShortageQty = 3 },
                    new MrpCalculationItem { ItemId = 9, ItemName = "کالا ۲", UnitId = 2, SafetyStockQty = 4, OnHandQty = 3.5m, ShortageQty = 0.5m }
                }
            };
            db.MrpCalculations.Add(calc);
            db.SaveChanges();
            calcId = calc.Id;
        }
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("MRP-1"));
        using (var db = NewDb())
        {
            var r = await new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success);
            Assert.Equal("MRP-1", r.IssuanceReferenceNo);
        }
        Assert.Equal(new[] { "issuances" }, erp.Posts);
        Assert.Equal("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-12T00:00:00\",\"items\":[" +
                     "{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":3},{\"productFeatureApplicabilityId\":9,\"unitId\":2,\"qty\":0.5}]}", erp.Bodies.Single());
        using var check = NewDb();
        var saved = check.MrpCalculations.Single(c => c.Id == calcId);
        Assert.Equal(MrpCalculationStatus.IssuanceCreated, saved.Status);
        Assert.Equal("MRP-1", saved.IssuanceReferenceNo);
    }

    [Fact]
    public void IssuanceWriter_Parsers_SameAsBefore()
    {
        Assert.Equal("no", IssuanceWriter.ExtractErpErrorMessage("{\"succeeded\":false,\"error\":{\"message\":\"no\"}}"));
        Assert.Null(IssuanceWriter.ExtractErpErrorMessage("{\"succeeded\":true,\"result\":\"R\"}"));
        Assert.Null(IssuanceWriter.ExtractErpErrorMessage("not json"));
        Assert.Equal("R", IssuanceWriter.ExtractReferenceNo("{\"succeeded\":true,\"result\":\"R\"}"));
        Assert.Equal("R2", IssuanceWriter.ExtractReferenceNo("\"R2\""));
        Assert.Equal("x", IssuanceWriter.ExtractReferenceNo("x"));
    }

    // ------------------------------------------------------------------ بازبینی

    private sealed class FailingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new DbUpdateException("db down");
    }

    [Fact]
    public async Task Send_PostOkButSaveFails_500SentNotSaved_RefReachesUser()
    {
        var id = await NewOrder(BranchOrderStatus.Approved);
        using var db = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).AddInterceptors(new FailingSave()).Options);
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("HV-55"));
        var ex = await Refuses(() => Svc(db, erp).SendAsync(Clerk(), id), 500, "sent_not_saved");
        Assert.Equal("HV-55", ex.ErpReferenceNo);
        Assert.Equal("حواله در ERP ثبت شد (شماره سند: HV-55) ولی ذخیره در برنامه ناموفق بود؛ دوباره ارسال نکنید و موضوع را بررسی کنید.", ex.Message);
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task Seed_ConcurrentInsertHitsUniqueIndex_ReturnsStoredList_NotSeededNow()
    {
        using var db = NewDb();
        var erp = new FakeErp
        {
            Get = path =>
            {
                // درخواست هم‌زمان دیگری لیست را زودتر ذخیره می‌کند
                using (var other = NewDb())
                {
                    if (!other.BranchOrderItemListEntries.Any())
                    {
                        other.BranchOrderItemListEntries.Add(new BranchOrderItemListEntry { FacilityId = 11, ItemId = 5, ItemName = "برنج", UnitId = 3, UnitTitle = "کیلوگرم" });
                        other.SaveChanges();
                    }
                }
                return BranchInventory(path);
            }
        };
        var list = await Svc(db, erp).GetItemListAsync(Clerk(), 11);
        Assert.False(list.SeededNow);
        Assert.Equal(new[] { 5 }, list.Items.Select(i => i.ItemId));
        Assert.Equal(1, NewDb().BranchOrderItemListEntries.Count());
    }

    [Fact]
    public async Task SaveDraft_ItemRemovedFromListAfterwards_StillSavable_KeepsSnapshot()
    {
        var id = await NewOrder(qty5: 2m);
        using (var db = NewDb())
        {
            // ادمین کل کالای ۵ را از لیست شعبه حذف می‌کند (حذف تنها ERP نمی‌خواند)
            await Svc(db, new FakeErp { Get = CentralErp }).AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, RemoveItemIds = { 5 } });
        }
        using (var db = NewDb())
        {
            var r = await Svc(db, new FakeErp()).SaveDraftAsync(Clerk(), new SaveBranchOrderRequest
            {
                FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 10, 25),
                Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = 6m } }
            });
            Assert.Equal("Draft", r.Order.Status);
        }
        var line = Assert.Single(Reload(id).Lines);
        Assert.Equal((5, "برنج", 3, "کیلوگرم", 6m), (line.ItemId, line.ItemName, line.UnitId, line.UnitTitle, line.Qty));
    }

    // ------------------------------------------------------------------ نوع کالا / گروه کالا (فیلترهای جستجوی کالا)

    private void AddEntries(params int[] ids)
    {
        using var db = NewDb();
        foreach (var id in ids)
            db.BranchOrderItemListEntries.Add(new BranchOrderItemListEntry { FacilityId = 11, ItemId = id, ItemName = "کالا " + id, UnitId = 3, UnitTitle = "کیلوگرم" });
        db.SaveChanges();
    }

    [Fact]
    public async Task Seed_StoresCategoryAndProductType_FromInventoryRows_WithDefaultOrErpTitles()
    {
        using var db = NewDb();
        var erp = new FakeErp
        {
            Get = path =>
            {
                Assert.StartsWith("inventory-items?FacilityId=11", path); // ردیف‌ها خودشان productType دارند → جست‌وجوی نوع لازم نیست
                return Ok(new
                {
                    items = new object[]
                    {
                        new { productFeatureApplicabilityId = 5, productTitle = "برنج", unitId = 3, unitTitle = "کیلوگرم", productType = 1, categoryId = 10, categoryTitle = "غلات" },
                        new { productFeatureApplicabilityId = 6, productTitle = "سس", unitId = 4, unitTitle = "لیتر", productType = 2, productTypeTitle = "غذای نیمه آماده", categoryId = 20, categoryTitle = "سس‌ها" },
                        new { productFeatureApplicabilityId = 9, productTitle = "بسته‌بندی", unitId = 2, unitTitle = "عدد", productType = 9 }
                    },
                    totalItems = 3
                });
            }
        };
        var list = await Svc(db, erp).GetItemListAsync(Clerk(), 11);
        Assert.True(list.SeededNow);

        var i5 = list.Items.Single(i => i.ItemId == 5);
        Assert.Equal((10, "غلات", 1, "کالای خام"), (i5.CategoryId, i5.CategoryTitle, i5.ProductType, i5.ProductTypeTitle));
        Assert.Equal("غذای نیمه آماده", list.Items.Single(i => i.ItemId == 6).ProductTypeTitle); // عنوان ERP بر پیش‌فرض مقدم است
        var i9 = list.Items.Single(i => i.ItemId == 9);
        Assert.Equal((null, null, 9, "سایر (کد 9)"), (i9.CategoryId, i9.CategoryTitle, i9.ProductType, i9.ProductTypeTitle));

        var saved = NewDb().BranchOrderItemListEntries.Single(e => e.ItemId == 5);
        Assert.Equal((10, "غلات", 1, "کالای خام"), (saved.CategoryId, saved.CategoryTitle, saved.ProductType, saved.ProductTypeTitle));
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => e.MetaFetchedAt != null));
        Assert.All(erp.Gets, g => Assert.StartsWith("inventory-items?FacilityId=11", g));
    }

    [Fact]
    public async Task Backfill_ExistingEntriesWithoutMeta_FilledOnce_IncludingCentralAddedItem()
    {
        AddEntries(5, 6, 7); // مثل ۲۳۸ ردیف موجود شعبه ۱۱ قبل از این افزوده (۷ = افزوده‌ی ادمین از انبار مرکزی)
        using var db = NewDb();
        var erp = new FakeErp { Get = CentralErp };
        var svc = Svc(db, erp);

        var list = await svc.GetItemListAsync(Clerk(), 11);
        Assert.False(list.SeededNow);
        var byId = list.Items.ToDictionary(i => i.ItemId);
        Assert.Equal((10, "غلات", 1, "کالای خام"), (byId[5].CategoryId, byId[5].CategoryTitle, byId[5].ProductType, byId[5].ProductTypeTitle));
        Assert.Equal((20, "روغن‌ها", 2, "کالای واسط"), (byId[6].CategoryId, byId[6].CategoryTitle, byId[6].ProductType, byId[6].ProductTypeTitle));
        // ۷ در انبار شعبه نیست: گروه از inventory-items انبار مرکزی، نوع از جست‌وجوی ProductType
        Assert.Equal((30, "حبوبات", 1, "کالای خام"), (byId[7].CategoryId, byId[7].CategoryTitle, byId[7].ProductType, byId[7].ProductTypeTitle));
        Assert.Contains(erp.Gets, g => g.StartsWith("inventory-items?FacilityId=11"));
        Assert.Contains(erp.Gets, g => g.StartsWith("inventory-items?FacilityId=1044"));
        Assert.Contains(erp.Gets, g => g.StartsWith("product-feature-applicabilities?ProductType=1"));
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => e.MetaFetchedAt != null));
        Assert.Equal("کالا 5", NewDb().BranchOrderItemListEntries.Single(e => e.ItemId == 5).ItemName); // نام/واحد دست نمی‌خورد

        // یک‌بار: بار دوم ERP خوانده نمی‌شود
        var gets = erp.Gets.Count;
        var again = await svc.GetItemListAsync(Clerk(), 11);
        Assert.Equal(gets, erp.Gets.Count);
        Assert.Equal("حبوبات", again.Items.Single(i => i.ItemId == 7).CategoryTitle);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task AdminAdd_StoresMeta_AndCentralItemsCarryMeta()
    {
        await NewOrder();
        using var db = NewDb();
        var erp = new FakeErp { Get = CentralErp };
        var svc = Svc(db, erp);

        var central = await svc.GetCentralItemsAsync(Admin(), 11);
        var c7 = central.Items.Single(i => i.ItemId == 7);
        Assert.Equal((30, "حبوبات", 1, "کالای خام"), (c7.CategoryId, c7.CategoryTitle, c7.ProductType, c7.ProductTypeTitle));
        Assert.Equal(2, central.Items.Single(i => i.ItemId == 6).ProductType); // active-items نوع نداشت → جست‌وجوی ProductType=2

        var after = await svc.AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, AddItemIds = { 7 } });
        var a7 = after.Items.Single(i => i.ItemId == 7);
        Assert.Equal((30, "حبوبات", 1, "کالای خام"), (a7.CategoryId, a7.CategoryTitle, a7.ProductType, a7.ProductTypeTitle));
        var saved = NewDb().BranchOrderItemListEntries.Single(e => e.FacilityId == 11 && e.ItemId == 7);
        Assert.Equal((30, "حبوبات", 1, "کالای خام"), (saved.CategoryId, saved.CategoryTitle, saved.ProductType, saved.ProductTypeTitle));
        Assert.NotNull(saved.MetaFetchedAt);
        // ردیف‌های پر شدن اولیه (۵، ۶) دست نخوردند
        Assert.Equal("غلات", NewDb().BranchOrderItemListEntries.Single(e => e.ItemId == 5).CategoryTitle);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task MetaLookupFails_ListStillReturned_RetriedLater()
    {
        // ۱) پر کردن بعدی ناموفق (ERP در دسترس نیست): لیست برمی‌گردد، مشخصات خالی می‌ماند
        AddEntries(5, 6);
        using (var db = NewDb())
        {
            var erp = new FakeErp { Get = _ => throw new HttpRequestException("down") };
            var ctl = WithUser(new BranchOrderController(Svc(db, erp)), Clerk());
            var r = await ctl.Items(11);
            Assert.Equal(200, StatusOf(r));
            var dto = Assert.IsType<BranchOrderItemListDto>(((ObjectResult)r).Value);
            Assert.Equal(new[] { 5, 6 }, dto.Items.Select(i => i.ItemId).OrderBy(x => x));
            Assert.All(dto.Items, i => Assert.Null(i.ProductType));
        }
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => e.MetaFetchedAt == null && e.CategoryId == null));

        // ۲) پر شدن اولیه با ردیف‌های بی‌نوع و جست‌وجوی نوع ناموفق: لیست با گروه ذخیره می‌شود، نوع بعداً یک‌بار پر می‌شود
        using (var db = NewDb()) { db.BranchOrderItemListEntries.RemoveRange(db.BranchOrderItemListEntries); db.SaveChanges(); }
        var typesUp = false;
        string Inventory(string path)
        {
            if (path.StartsWith("product-feature-applicabilities?ProductType="))
                return typesUp ? TypeLookup(path)! : throw new HttpRequestException("types down");
            Assert.StartsWith("inventory-items?FacilityId=11", path);
            return Ok(new { items = new object[] { new { productFeatureApplicabilityId = 5, productTitle = "برنج", unitId = 3, unitTitle = "کیلوگرم", categoryId = 10, categoryTitle = "غلات" } }, totalItems = 1 });
        }
        using (var db = NewDb())
        {
            var list = await Svc(db, new FakeErp { Get = Inventory }).GetItemListAsync(Clerk(), 11);
            Assert.True(list.SeededNow);
            var i5 = Assert.Single(list.Items);
            Assert.Equal((10, "غلات", (int?)null), (i5.CategoryId, i5.CategoryTitle, i5.ProductType));
        }
        Assert.Null(NewDb().BranchOrderItemListEntries.Single().MetaFetchedAt);

        typesUp = true;
        using (var db = NewDb())
        {
            var list = await Svc(db, new FakeErp { Get = Inventory }).GetItemListAsync(Clerk(), 11);
            Assert.Equal((1, "کالای خام"), (list.Items.Single().ProductType, list.Items.Single().ProductTypeTitle));
        }
        Assert.NotNull(NewDb().BranchOrderItemListEntries.Single().MetaFetchedAt);
    }

    [Fact]
    public async Task TypeLookup_CachedInMemoryCache_AndAmbiguousIdsLeftUntyped()
    {
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        await NewOrder();
        using var db = NewDb();
        var erp = new FakeErp { Get = CentralErp };
        var svc = new BranchOrderService(db, new Factory(erp), new Resolver(), cache);
        await svc.GetCentralItemsAsync(Admin(), 11);
        var lookups = erp.Gets.Count(g => g.StartsWith("product-feature-applicabilities?"));
        Assert.True(lookups >= 3);
        await svc.GetCentralItemsAsync(Admin(), 11);
        Assert.Equal(lookups, erp.Gets.Count(g => g.StartsWith("product-feature-applicabilities?")));

        // ERP که فیلتر ProductType را نادیده بگیرد: همان کالا زیر چند کد → بی‌نوع (برچسب غلط نمی‌خورد)
        var ignoring = new FakeErp { Get = p => Ok(new { items = new[] { new { id = 5 } }, totalItems = 1 }) };
        var r = await BranchItemTypeLookup.ReadAsync(ignoring, null);
        Assert.Empty(r.Types);
        Assert.Equal("کالای واسط", BranchItemTypeLookup.DefaultTitle(2));
        Assert.Equal("محصول نهایی", BranchItemTypeLookup.DefaultTitle(3));
    }

    // ------------------------------------------------------------------ ستاره‌دار / اولویت نمایش (per facility، کاربر همان شعبه)

    [Fact]
    public async Task Pins_SavedInOrder_OthersUnpinned_ReturnedFirstInListDto()
    {
        AddEntries(5, 6, 7, 8);
        using (var d = NewDb())
        {
            foreach (var e in d.BranchOrderItemListEntries) e.MetaFetchedAt = DateTime.UtcNow; // بدون پر کردن مشخصات (بدون ERP)
            d.SaveChanges();
        }
        using var db = NewDb();
        var erp = new FakeErp();
        var svc = Svc(db, erp);

        var first = await svc.SavePinsAsync(Clerk(), new SaveBranchOrderItemPinsRequest { FacilityId = 11, PinnedItemIds = { 7, 5 } });
        Assert.Equal(new[] { 7, 5, 6, 8 }, first.Items.Select(i => i.ItemId));
        Assert.Equal(new[] { (true, (int?)0), (true, 1), (false, null), (false, null) }, first.Items.Select(i => (i.IsPinned, i.PinOrder)));

        // جابه‌جایی + ستاره‌ی تازه + برداشتن ستاره‌ی ۷، همه با یک فهرست کامل
        await svc.SavePinsAsync(Clerk(), new SaveBranchOrderItemPinsRequest { FacilityId = 11, PinnedItemIds = { 8, 5 } });
        var saved = NewDb().BranchOrderItemListEntries.Where(e => e.FacilityId == 11).ToDictionary(e => e.ItemId);
        Assert.Equal((true, (int?)0), (saved[8].IsPinned, saved[8].PinOrder));
        Assert.Equal((true, (int?)1), (saved[5].IsPinned, saved[5].PinOrder));
        Assert.Equal((false, (int?)null), (saved[7].IsPinned, saved[7].PinOrder));
        Assert.Equal((false, (int?)null), (saved[6].IsPinned, saved[6].PinOrder));

        using var db2 = NewDb();
        var list = await Svc(db2, erp).GetItemListAsync(Clerk(), 11);
        Assert.Equal(new[] { 8, 5, 6, 7 }, list.Items.Select(i => i.ItemId));
        // ادمین کل ستاره‌ها را می‌بیند
        var asAdmin = await Svc(NewDb(), erp).GetItemListAsync(Admin(), 11);
        Assert.Equal(new[] { 8, 5 }, asAdmin.Items.Where(i => i.IsPinned).Select(i => i.ItemId));

        // فهرست خالی = همه ستاره‌نخورده
        await Svc(NewDb(), erp).SavePinsAsync(Clerk(), new SaveBranchOrderItemPinsRequest { FacilityId = 11 });
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => !e.IsPinned && e.PinOrder == null));
        Assert.Empty(erp.Gets);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Pins_SuperAdmin_403_NothingChanged()
    {
        AddEntries(5, 6);
        using var db = NewDb();
        var ctl = WithUser(new BranchOrderController(Svc(db, new FakeErp())), Admin());
        var r = await ctl.SavePins(new SaveBranchOrderItemPinsRequest { FacilityId = 11, PinnedItemIds = { 5 } });
        Assert.Equal(403, StatusOf(r));
        Assert.Equal("forbidden", Prop(r, "code"));
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => !e.IsPinned));
    }

    [Fact]
    public async Task Pins_BranchUserOfOtherFacility_Refused()
    {
        AddEntries(5, 6);
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await Refuses(() => svc.SavePinsAsync(Clerk(44), new SaveBranchOrderItemPinsRequest { FacilityId = 11, PinnedItemIds = { 5 } }), 403, "forbidden");
        // FacilityScope روی FacilityId بدنه
        Assert.Equal(new[] { 11 }, FacilityScopeAttribute.RequestedFacilities(new Dictionary<string, object?> { ["request"] = new SaveBranchOrderItemPinsRequest { FacilityId = 11 } }));
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => !e.IsPinned));
    }

    [Fact]
    public async Task Pins_UnknownOrRemovedItem_400_NothingChanged()
    {
        AddEntries(5, 6);
        using (var d = NewDb()) { d.BranchOrderItemListEntries.Single(e => e.ItemId == 6).IsActive = false; d.SaveChanges(); }
        using var db = NewDb();
        var ctl = WithUser(new BranchOrderController(Svc(db, new FakeErp())), Clerk());
        foreach (var ids in new[] { new List<int> { 5, 999 }, new List<int> { 6 } })
        {
            var r = await ctl.SavePins(new SaveBranchOrderItemPinsRequest { FacilityId = 11, PinnedItemIds = ids });
            Assert.Equal(400, StatusOf(r));
            Assert.Equal("not_in_list", Prop(r, "code"));
        }
        Assert.True(NewDb().BranchOrderItemListEntries.All(e => !e.IsPinned));
    }

    // ------------------------------------------------------------------ کمکی‌ها

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };
    private static string? Prop(IActionResult r, string name)
        => (r as ObjectResult)?.Value?.GetType().GetProperty(name)?.GetValue(((ObjectResult)r).Value)?.ToString();

    private static T WithUser<T>(T controller, CurrentUserInfo user) where T : ControllerBase
    {
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = user;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }
}
