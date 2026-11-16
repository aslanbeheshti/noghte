using System.Reflection;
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
/// «سفارش از انبار مرکزی» (۲۰۲۶-۱۱-۰۴): فهرست کالاهای فعال مرکزی خارج از لیست شعبه، سفارش جدا با Source=central،
/// سنجش با کالاهای فعال مرکزی، ارسال با همان مسیر حواله، و افزوده شدن کالاها به لیست اصلی فقط بعد از ارسال موفق.
/// ERP جعلی؛ هیچ تماس واقعی. FacilityIds سراسری → همان کالکشن غیرموازی.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class BranchCentralOrderTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public BranchCentralOrderTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        Configure();
    }

    public void Dispose()
    {
        Configure();
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static void Configure() => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = 1044,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    // ------------------------------------------------------------------ ERP جعلی (مثل BranchOrderTests)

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
        public readonly List<int> Asked = new();
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId)
        {
            Asked.Add(facilityId);
            return Task.FromResult<CurrentUserInfo?>(new CurrentUserInfo { UserId = 99, FacilityId = facilityId, Role = BranchRoles.Branch, ErpUsername = "branch-erp-" + facilityId, ErpPasswordDecrypted = "p" });
        }
    }

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });
    private static Func<string> PostOk(string refNo) => () => "{\"succeeded\":true,\"result\":\"" + refNo + "\"}";
    private static Func<string> Refused(string msg) => () => "{\"succeeded\":false,\"error\":{\"message\":\"" + msg + "\"}}";

    /// <summary>
    /// انبار شعبه ۱۱: ۵، ۶. انبار مرکزی فعال: ۵، ۶، ۷ (۷ نام/واحد/گروه از inventory-items ۱۰۴۴)، ۸ بدون واحد (کنار گذاشته می‌شود).
    /// نوع کالا: ۱ = {۵، ۷}، ۲ = {۶}.
    /// </summary>
    private static string Erp(string path)
    {
        if (path.StartsWith("product-feature-applicabilities?ProductType="))
        {
            var code = int.Parse(path.Split("ProductType=")[1].Split('&')[0]);
            var page = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
            var ids = page > 1 ? Array.Empty<int>() : code switch { 1 => new[] { 5, 7 }, 2 => new[] { 6 }, _ => Array.Empty<int>() };
            return Ok(new { items = ids.Select(id => new { id, title = "کالا " + id }).ToArray(), totalItems = ids.Length });
        }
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
        if (path.StartsWith("inventory-items?FacilityId=11"))
        {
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

    /// <summary>لیست شعبه‌ی ۱۱ را (۵، ۶) پر می‌کند.</summary>
    private async Task SeedList()
    {
        using var db = NewDb();
        await Svc(db, new FakeErp { Get = Erp }).GetItemListAsync(Clerk(), 11);
    }

    private static SaveBranchOrderRequest CentralRequest(params (int Item, decimal Qty)[] lines)
    {
        var r = new SaveBranchOrderRequest { FacilityId = 11, RequiredDate = new DateOnly(2026, 11, 10), Source = "central" };
        foreach (var (item, qty) in lines) r.Lines.Add(new SaveBranchOrderLineRequest { ItemId = item, Qty = qty });
        return r;
    }

    /// <summary>سفارش مرکزی ثبت موقت + تأیید با کاربر شعبه.</summary>
    private async Task<int> ApprovedCentralOrder(params (int Item, decimal Qty)[] lines)
    {
        using var db = NewDb();
        var svc = Svc(db, new FakeErp { Get = Erp });
        var r = await svc.SaveDraftAsync(Clerk(), CentralRequest(lines));
        await svc.ApproveAsync(Clerk(), r.Order.Id);
        return r.Order.Id;
    }

    private int[] ActiveList() => NewDb().BranchOrderItemListEntries.Where(e => e.FacilityId == 11 && e.IsActive)
        .Select(e => e.ItemId).OrderBy(x => x).ToArray();

    // ------------------------------------------------------------------ مسیر اصلی

    [Fact]
    public async Task HappyPath_CentralItemListedWithoutListItems_SeparateOrder_OneIssuance_ThenJoinsMainList()
    {
        await SeedList();

        using var db = NewDb();
        var erp = new FakeErp { Get = Erp };
        var factory = new Factory(erp);
        var svc = new BranchOrderService(db, factory, new Resolver());

        // فقط ۷: ۵ و ۶ در لیست شعبه‌اند، ۸ واحد ندارد
        var central = await svc.GetCentralOrderItemsAsync(Clerk(), 11);
        Assert.Equal(new[] { 7 }, central.Items.Select(i => i.ItemId));
        var i7 = central.Items.Single();
        Assert.Equal(("عدس", 3, "کیلوگرم", 30, "حبوبات", 1), (i7.ItemName, i7.UnitId, i7.UnitTitle, i7.CategoryId, i7.CategoryTitle, i7.ProductType));
        Assert.False(central.Partial);
        // موجودی مرکزی نمایش داده نمی‌شود: DTO هیچ فیلد مقدار/موجودی ندارد
        Assert.Equal(new[] { "CategoryId", "CategoryTitle", "IsPinned", "ItemId", "ItemName", "PinOrder", "ProductType", "ProductTypeTitle", "UnitId", "UnitTitle" },
            typeof(BranchOrderItemDto).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        var saved = await svc.SaveDraftAsync(Clerk(), CentralRequest((7, 3m)));
        Assert.Equal("central", saved.Order.Source);
        var line = Assert.Single(saved.Order.Lines);
        Assert.Equal((7, "عدس", 3, "کیلوگرم", 3m), (line.ItemId, line.ItemName, line.UnitId, line.UnitTitle, line.Qty));
        Assert.Equal(new[] { 5, 6 }, ActiveList()); // هنوز به لیست اضافه نشده

        await svc.ApproveAsync(Clerk(), saved.Order.Id);
        Assert.Equal(new[] { 5, 6 }, ActiveList());

        erp.PostResults.Enqueue(PostOk("HV-C1"));
        var sent = await svc.SendAsync(Clerk(), saved.Order.Id);
        Assert.Equal("Sent", sent.Order.Status);
        Assert.Equal("central", sent.Order.Source);
        Assert.Equal(new[] { "issuances" }, erp.Posts);
        Assert.Equal("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-11-10T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":7,\"unitId\":3,\"qty\":3}]}", erp.Bodies.Single());
        Assert.All(factory.Usernames, u => Assert.Equal("erp-user", u));
        Assert.Equal(1, sent.AddedToListCount);

        // ردیف لیست همان لحظه‌ی ارسال با گروه/نوع انبار مرکزی ساخته شده (قبل از هر GET items)
        var row7 = NewDb().BranchOrderItemListEntries.Single(e => e.FacilityId == 11 && e.ItemId == 7);
        Assert.Equal((true, "عدس", "حبوبات", (int?)1), (row7.IsActive, row7.ItemName, row7.CategoryTitle, row7.ProductType));
        Assert.NotNull(row7.MetaFetchedAt);

        // حالا در لیست اصلی شعبه، با گروه/نوع از انبار مرکزی
        using var db2 = NewDb();
        var list = await Svc(db2, new FakeErp { Get = Erp }).GetItemListAsync(Clerk(), 11);
        var e7 = list.Items.Single(i => i.ItemId == 7);
        Assert.Equal(("عدس", 3, "حبوبات", 1), (e7.ItemName, e7.UnitId, e7.CategoryTitle, e7.ProductType));
        Assert.Equal(new[] { 5, 6, 7 }, ActiveList());

        // و دیگر در بخش انبار مرکزی نیست
        var after = await Svc(db2, new FakeErp { Get = Erp }).GetCentralOrderItemsAsync(Clerk(), 11);
        Assert.Empty(after.Items);

        var orders = await Svc(db2, new FakeErp()).ListOrdersAsync(Clerk(), 11);
        Assert.Equal("central", orders.Single().Source);
    }

    [Fact]
    public async Task PreviouslyRemovedEntry_ShownInCentralSection_ReactivatedOnSend_NotDuplicated()
    {
        await SeedList();
        using (var db = NewDb())
            await Svc(db, new FakeErp()).AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, RemoveItemIds = { 5 } });
        using (var db = NewDb())
        {
            // ستاره‌ی کهنه روی ردیف حذف‌شده (داده‌ی قدیمی) نباید با فعال شدن برگردد
            var e5 = db.BranchOrderItemListEntries.Single(e => e.ItemId == 5);
            e5.IsPinned = true; e5.PinOrder = 0;
            db.SaveChanges();
        }

        using (var db = NewDb())
        {
            var central = await Svc(db, new FakeErp { Get = Erp }).GetCentralOrderItemsAsync(Clerk(), 11);
            Assert.Equal(new[] { 5, 7 }, central.Items.Select(i => i.ItemId).OrderBy(x => x));
        }

        var id = await ApprovedCentralOrder((5, 2m), (7, 1m));
        using (var db = NewDb())
        {
            var erp = new FakeErp { Get = Erp };
            erp.PostResults.Enqueue(PostOk("HV-C2"));
            await Svc(db, erp).SendAsync(Clerk(), id);
        }

        Assert.Equal(new[] { 5, 6, 7 }, ActiveList());
        Assert.Equal(1, NewDb().BranchOrderItemListEntries.Count(e => e.FacilityId == 11 && e.ItemId == 5));
        Assert.Equal(1, NewDb().BranchOrderItemListEntries.Count(e => e.FacilityId == 11 && e.ItemId == 7));
        // ردیف فعال‌شده گروه قبلی خودش را نگه می‌دارد و ستاره ندارد
        var r5 = NewDb().BranchOrderItemListEntries.Single(e => e.ItemId == 5);
        Assert.Equal(("غلات", false, (int?)null), (r5.CategoryTitle, r5.IsPinned, r5.PinOrder));
    }

    /// <summary>تگ «سفارش‌گذاری بار خشک» روی سفارش مرکزی: یک حواله با description؛ بقیه‌ی بدنه همان.</summary>
    [Fact]
    public async Task CentralOrder_DryGoodsTagged_OneIssuanceWithDescription()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((7, 3m));
        var erp = new FakeErp { Get = Erp };
        erp.PostResults.Enqueue(PostOk("HV-CDG"));
        using (var db = NewDb())
            await Svc(db, erp).SendAsync(Clerk(), id, dryGoods: true);

        var body = erp.Bodies.Single();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("سفارش گذاری بار خشک", doc.RootElement.GetProperty("description").GetString());
        Assert.StartsWith("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-11-10T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":7,\"unitId\":3,\"qty\":3}],\"description\":", body);
        Assert.Equal(new[] { 5, 6, 7 }, ActiveList());
    }

    [Fact]
    public async Task ItemAlreadyActiveInList_CentralOrderStillAllowed_ListEntrySkipped()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((6, 1m), (7, 1m));
        using (var db = NewDb())
        {
            var erp = new FakeErp { Get = Erp };
            erp.PostResults.Enqueue(PostOk("HV-C3"));
            await Svc(db, erp).SendAsync(Clerk(), id);
        }
        Assert.Equal(new[] { 5, 6, 7 }, ActiveList());
        Assert.Equal(3, NewDb().BranchOrderItemListEntries.Count(e => e.FacilityId == 11));
    }

    [Fact]
    public async Task CentralMetaReadFailsAtSend_StillSent_ItemAddedWithoutMeta_BackfilledLater()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((7, 1m));
        using (var db = NewDb())
        {
            var erp = new FakeErp { Get = _ => throw new HttpRequestException("down") };
            erp.PostResults.Enqueue(PostOk("HV-C4"));
            var r = await Svc(db, erp).SendAsync(Clerk(), id);
            Assert.Equal("Sent", r.Order.Status);
            Assert.Single(erp.Posts);
        }
        var e7 = NewDb().BranchOrderItemListEntries.Single(e => e.ItemId == 7);
        Assert.True(e7.IsActive);
        Assert.Equal("عدس", e7.ItemName);
        Assert.Null(e7.MetaFetchedAt);

        using var db2 = NewDb();
        var list = await Svc(db2, new FakeErp { Get = Erp }).GetItemListAsync(Clerk(), 11);
        Assert.Equal("حبوبات", list.Items.Single(i => i.ItemId == 7).CategoryTitle);
    }

    // ------------------------------------------------------------------ خطاها

    [Fact]
    public async Task SaveCentral_ItemNotCentralActive_400NotInCentral_NothingSaved()
    {
        await SeedList();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp { Get = Erp });
        var ex = await Refuses(() => svc.SaveDraftAsync(Clerk(), CentralRequest((7, 1m), (999, 2m), (8, 1m))), 400, "not_in_central");
        Assert.Equal(BranchOrderService.NotInCentralMessage + "999، 8", ex.Message);
        Assert.Equal(0, NewDb().BranchOrders.Count());

        // از مسیر کنترلر: ۴۰۰ با کد
        using var db2 = NewDb();
        var r = await WithUser(new BranchOrderController(Svc(db2, new FakeErp { Get = Erp })), Clerk()).SaveDraft(CentralRequest((999, 1m)));
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("not_in_central", Prop(r, "code"));
        Assert.Equal(0, NewDb().BranchOrders.Count());
    }

    [Fact]
    public async Task Send_ErpRefused_StaysApproved_ItemNotAddedToList()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((7, 1m));
        using var db = NewDb();
        var erp = new FakeErp { Get = Erp };
        erp.PostResults.Enqueue(Refused("موجودی انبار مرکزی کافی نیست"));
        var r = await WithUser(new BranchOrderController(Svc(db, erp)), Clerk()).Send(id);
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("erp_refused", Prop(r, "code"));
        Assert.Equal("خطا در ثبت حواله در ERP: موجودی انبار مرکزی کافی نیست", Prop(r, "message"));

        var o = NewDb().BranchOrders.Single(x => x.Id == id);
        Assert.Equal(BranchOrderStatus.Approved, o.Status);
        Assert.Null(o.ErpReferenceNo);
        Assert.Equal(new[] { 5, 6 }, ActiveList());
        Assert.False(NewDb().BranchOrderItemListEntries.Any(e => e.ItemId == 7));
    }

    [Fact]
    public async Task NormalOrder_Unchanged_CentralOnlyItem_400NotInList_SourceList()
    {
        await SeedList();
        // هر درخواست DbContext خودش را دارد (مثل اپ): سفارش رد‌شده‌ی در حافظه نباید به ذخیره‌ی بعدی برسد
        using (var db0 = NewDb())
            await Refuses(() => Svc(db0, new FakeErp()).SaveDraftAsync(Clerk(), new SaveBranchOrderRequest
            {
                FacilityId = 11, RequiredDate = new DateOnly(2026, 11, 10), Lines = { new SaveBranchOrderLineRequest { ItemId = 7, Qty = 1m } }
            }), 400, "not_in_list");
        Assert.Equal(0, NewDb().BranchOrders.Count());

        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        var normal = await svc.SaveDraftAsync(Clerk(), new SaveBranchOrderRequest
        {
            FacilityId = 11, RequiredDate = new DateOnly(2026, 11, 10), Lines = { new SaveBranchOrderLineRequest { ItemId = 5, Qty = 1m } }
        });
        Assert.Equal("list", normal.Order.Source);
        Assert.Equal(BranchOrderSources.List, NewDb().BranchOrders.Single().Source);

        // نوع سفارش هنگام ساختن ثابت است: Source=central در ویرایش سفارش عادی اثری ندارد (قاطی نمی‌شوند)
        var edit = CentralRequest((7, 1m));
        edit.OrderId = normal.Order.Id;
        await Refuses(() => svc.SaveDraftAsync(Clerk(), edit), 400, "not_in_list");
        Assert.Equal(BranchOrderSources.List, NewDb().BranchOrders.Single().Source);
    }

    [Fact]
    public async Task EditCentralDraft_KeepsSource_ExistingLinesStayWithoutErp_NewLinesCheckedAgainstCentral()
    {
        await SeedList();
        int id;
        using (var db = NewDb())
            id = (await Svc(db, new FakeErp { Get = Erp }).SaveDraftAsync(Clerk(), CentralRequest((7, 1m)))).Order.Id;

        // ویرایش بدون Source و بدون ردیف تازه: ERP خوانده نمی‌شود، ردیف قبلی با snapshot خودش می‌ماند
        using (var db = NewDb())
        {
            var erp = new FakeErp();
            var r = await Svc(db, erp).SaveDraftAsync(Clerk(), new SaveBranchOrderRequest
            {
                FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 11, 11), Lines = { new SaveBranchOrderLineRequest { ItemId = 7, Qty = 4m } }
            });
            Assert.Equal("central", r.Order.Source);
            Assert.Equal((7, "عدس", 4m), (r.Order.Lines.Single().ItemId, r.Order.Lines.Single().ItemName, r.Order.Lines.Single().Qty));
            Assert.Empty(erp.Gets);
        }

        // ردیف تازه با کالاهای مرکزی سنجیده می‌شود
        using (var db = NewDb())
        {
            var svc = Svc(db, new FakeErp { Get = Erp });
            var bad = new SaveBranchOrderRequest { FacilityId = 11, OrderId = id, RequiredDate = new DateOnly(2026, 11, 11), Lines = { new SaveBranchOrderLineRequest { ItemId = 7, Qty = 4m }, new SaveBranchOrderLineRequest { ItemId = 999, Qty = 1m } } };
            await Refuses(() => svc.SaveDraftAsync(Clerk(), bad), 400, "not_in_central");
        }
        Assert.Equal(4m, NewDb().BranchOrderLines.Single(l => l.BranchOrderId == id).Qty);
    }

    [Fact]
    public async Task OtherBranch_Refused_AdminCanViewCentralSection_ButNotOrder()
    {
        await SeedList();
        using var db = NewDb();
        var resolver = new Resolver();
        var svc = Svc(db, new FakeErp { Get = Erp }, resolver);

        await Refuses(() => svc.GetCentralOrderItemsAsync(Clerk(44), 11), 403, "forbidden");
        await Refuses(() => svc.SaveDraftAsync(Clerk(44), CentralRequest((7, 1m))), 403, "forbidden");

        // ادمین کل برای شعبه‌ی انتخابی می‌بیند (اعتبار پروفایل شعبه) ولی ثبت سفارش نمی‌کند
        var central = await svc.GetCentralOrderItemsAsync(Admin(), 11);
        Assert.Equal(new[] { 7 }, central.Items.Select(i => i.ItemId));
        Assert.Contains(11, resolver.Asked);
        await Refuses(() => svc.SaveDraftAsync(Admin(), CentralRequest((7, 1m))), 403, "forbidden");

        var id = await ApprovedCentralOrder((7, 1m));
        await Refuses(() => Svc(NewDb(), new FakeErp()).SendAsync(Clerk(44), id), 404, "not_found");
        Assert.Equal(0, NewDb().BranchOrders.Count(o => o.Status == BranchOrderStatus.Sent));
    }

    [Fact]
    public void Controller_CentralOrderItemsRoute_SameAuthAsItems()
    {
        var t = typeof(BranchOrderController);
        var m = t.GetMethod(nameof(BranchOrderController.CentralOrderItems))!;
        Assert.Equal("central-order-items", m.GetCustomAttribute<HttpGetAttribute>()!.Template);
        Assert.Null(m.GetCustomAttribute<BranchAuthorizeAttribute>()); // فقط برچسب کلاس (همه‌ی نقش‌ها) مثل items
        Assert.Null(t.GetMethod(nameof(BranchOrderController.Items))!.GetCustomAttribute<BranchAuthorizeAttribute>());
        Assert.Single(t.GetCustomAttributes(typeof(FacilityScopeAttribute), false));
        var args = new Dictionary<string, object?> { ["facilityId"] = (int?)11 };
        Assert.Equal(new[] { 11 }, FacilityScopeAttribute.RequestedFacilities(args));
    }

    [Fact]
    public async Task Controller_CentralOrderItems_ErpDown_502()
    {
        using var db = NewDb();
        var r = await WithUser(new BranchOrderController(Svc(db, new FakeErp { Get = _ => throw new HttpRequestException("down") })), Clerk()).CentralOrderItems(null);
        Assert.Equal(502, StatusOf(r));
        Assert.Equal("erp_unavailable", Prop(r, "code"));
    }

    // ------------------------------------------------------------------ بازبینی ۲۰۲۶-۱۱-۰۴

    [Fact]
    public async Task SaveCentral_ErpDown_502_NothingSaved()
    {
        await SeedList();
        using var db = NewDb();
        var r = await WithUser(new BranchOrderController(Svc(db, new FakeErp { Get = _ => throw new HttpRequestException("down") })), Clerk())
            .SaveDraft(CentralRequest((7, 1m)));
        Assert.Equal(502, StatusOf(r));
        Assert.Equal("erp_unavailable", Prop(r, "code"));
        Assert.Equal(0, NewDb().BranchOrders.Count());
    }

    [Fact]
    public async Task UnseededFacility_SeedRunsFirst_ForCentralListAndCentralSave()
    {
        using (var db = NewDb())
        {
            var central = await Svc(db, new FakeErp { Get = Erp }).GetCentralOrderItemsAsync(Clerk(), 11);
            Assert.Equal(new[] { 7 }, central.Items.Select(i => i.ItemId)); // ۵ و ۶ از انبار شعبه به لیست رفتند
        }
        Assert.Equal(new[] { 5, 6 }, ActiveList());

        // دیتابیس تازه‌ی دیگر: اولین کار ثبت پیش‌نویس مرکزی است
        using var conn2 = new SqliteConnection("DataSource=:memory:");
        conn2.Open();
        using var db2 = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(conn2).Options);
        db2.Database.EnsureCreated();
        var saved = await Svc(db2, new FakeErp { Get = Erp }).SaveDraftAsync(Clerk(), CentralRequest((7, 1m)));
        Assert.Equal("central", saved.Order.Source);
        Assert.Equal(new[] { 5, 6 }, db2.BranchOrderItemListEntries.AsNoTracking().Select(e => e.ItemId).OrderBy(x => x).ToArray());
        Assert.Equal(1, db2.BranchOrders.AsNoTracking().Count());
    }

    [Fact]
    public async Task TwoCentralOrders_SameNewItem_BothSent_OneEntry()
    {
        await SeedList();
        var a = await ApprovedCentralOrder((7, 1m));
        var b = await ApprovedCentralOrder((7, 2m));
        foreach (var (id, refNo, added) in new[] { (a, "HV-A", 1), (b, "HV-B", 0) })
        {
            using var db = NewDb();
            var erp = new FakeErp { Get = Erp };
            erp.PostResults.Enqueue(PostOk(refNo));
            var r = await Svc(db, erp).SendAsync(Clerk(), id);
            Assert.Equal(added, r.AddedToListCount);
        }
        Assert.Equal(1, NewDb().BranchOrderItemListEntries.Count(e => e.FacilityId == 11 && e.ItemId == 7));
        Assert.Equal(2, NewDb().BranchOrders.Count(o => o.Status == BranchOrderStatus.Sent));
    }

    [Fact]
    public async Task Send_AllLinesAlreadyActive_NoCentralMetaRead()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((6, 1m));
        using var db = NewDb();
        var erp = new FakeErp(); // هر GET = خطا در تست
        erp.PostResults.Enqueue(PostOk("HV-N"));
        var r = await Svc(db, erp).SendAsync(Clerk(), id);
        Assert.Equal("Sent", r.Order.Status);
        Assert.Equal(0, r.AddedToListCount);
        Assert.Empty(erp.Gets);
    }

    private sealed class ThrowingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new TimeoutException("db timeout");
    }

    [Fact]
    public async Task Send_ExceptionAfterPost_500SentNotSaved_WithRef()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((7, 1m));
        using var db = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).AddInterceptors(new ThrowingSave()).Options);
        var erp = new FakeErp { Get = Erp };
        erp.PostResults.Enqueue(PostOk("HV-X"));
        var ex = await Refuses(() => Svc(db, erp).SendAsync(Clerk(), id), 500, "sent_not_saved");
        Assert.Equal("HV-X", ex.ErpReferenceNo);
        Assert.Contains("HV-X", ex.Message);
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task Send_ConcurrentListEntryInsertedDuringPost_RetryKeepsSent_OneActiveEntry()
    {
        await SeedList();
        var id = await ApprovedCentralOrder((7, 1m));
        using var db = NewDb();
        var erp = new FakeErp { Get = Erp };
        erp.PostResults.Enqueue(() =>
        {
            // بین POST و ذخیره، درخواست دیگری ردیف لیست همین کالا را می‌سازد
            using var other = NewDb();
            other.BranchOrderItemListEntries.Add(new BranchOrderItemListEntry { FacilityId = 11, ItemId = 7, ItemName = "عدس", UnitId = 3, UnitTitle = "کیلوگرم" });
            other.SaveChanges();
            return "{\"succeeded\":true,\"result\":\"HV-R\"}";
        });
        var r = await Svc(db, erp).SendAsync(Clerk(), id);
        Assert.Equal("Sent", r.Order.Status);
        var o = NewDb().BranchOrders.Single(x => x.Id == id);
        Assert.Equal((BranchOrderStatus.Sent, "HV-R"), (o.Status, o.ErpReferenceNo));
        Assert.Equal(1, NewDb().BranchOrderItemListEntries.Count(e => e.FacilityId == 11 && e.ItemId == 7 && e.IsActive));
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task SaveDraft_InvalidSource_400_CentralWarehouseFacility_400_NothingSaved()
    {
        await SeedList();
        using (var db = NewDb())
        {
            var bad = CentralRequest((5, 1m)); bad.Source = "other";
            var ex = await Refuses(() => Svc(db, new FakeErp()).SaveDraftAsync(Clerk(), bad), 400, "invalid_source");
            Assert.Equal(BranchOrderService.InvalidSourceMessage, ex.Message);
        }
        using (var db = NewDb())
        {
            var req = CentralRequest((7, 1m)); req.FacilityId = 1044;
            var ex = await Refuses(() => Svc(db, new FakeErp { Get = Erp }).SaveDraftAsync(Clerk(1044), req), 400, "same_source_destination");
            Assert.Equal(IssuanceGuards.SameSourceAndDestinationMessage, ex.Message);
        }
        Assert.Equal(0, NewDb().BranchOrders.Count());
    }

    [Fact]
    public async Task IncompleteCentralRead_PartialFlag_And_SaveUnknownItem502()
    {
        await SeedList();
        // جست‌وجوی نوع کالا ناموفق → خواندن ناقص
        string Partial(string p) => p.StartsWith("product-feature-applicabilities") ? throw new HttpRequestException("down") : Erp(p);
        using (var db = NewDb())
        {
            var central = await Svc(db, new FakeErp { Get = Partial }).GetCentralOrderItemsAsync(Clerk(), 11);
            Assert.True(central.Partial);
            Assert.Equal(new[] { 7 }, central.Items.Select(i => i.ItemId));
        }
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, new FakeErp { Get = Partial }).SaveDraftAsync(Clerk(), CentralRequest((999, 1m))), 502, "erp_unavailable");
            Assert.Equal(BranchOrderService.CentralReadIncompleteMessage, ex.Message);
        }
        Assert.Equal(0, NewDb().BranchOrders.Count());
    }

    [Fact]
    public async Task Controller_CentralOrderItems_SuperAdminWithoutFacility_400()
    {
        using var db = NewDb();
        var r = await WithUser(new BranchOrderController(Svc(db, new FakeErp { Get = Erp })), Admin()).CentralOrderItems(null);
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("no_facility", Prop(r, "code"));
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
