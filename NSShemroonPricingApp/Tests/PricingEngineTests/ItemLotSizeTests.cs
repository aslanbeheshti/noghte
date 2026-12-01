using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «لات سایز کالاها» (۲۰۲۶-۱۱-۰۹): کل جدول ورودی/خروجی پلن — تعیین/پاک کردن لات، لات نامعتبر، مضرب/نامضرب در سفارش لیست و مرکزی،
/// لات اعشاری، پیش‌نویس قدیمی (تأیید/ارسال رد می‌شود)، کالای بدون لات، ورود اکسل با ردیف‌های بد، ۴۰۳ کاربر شعبه،
/// کاتالوگ فقط‌خواندنی ERP، و متن صفحه‌ها. ERP جعلی؛ هیچ تماس واقعی و هیچ POST به ERP.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class ItemLotSizeTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public ItemLotSizeTests()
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

    // ------------------------------------------------------------------ ERP جعلی

    private sealed class FakeErp : IErpClient
    {
        public Func<string, string> Get = Erp;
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

    /// <summary>
    /// انبار شعبه ۱۱: ۵ برنج، ۶ روغن. انبار مرکزی فعال: ۵، ۶، ۷ عدس. کاتالوگ PFA: نوع ۱ = {۵، ۷، ۹}، نوع ۲ = {۶، ۹} (۹ چندنوعی).
    /// </summary>
    private static string Erp(string path)
    {
        if (path.StartsWith("product-feature-applicabilities?ProductType="))
        {
            var code = int.Parse(path.Split("ProductType=")[1].Split('&')[0]);
            var page = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
            object[] rows = page > 1 ? Array.Empty<object>() : code switch
            {
                1 => new object[]
                {
                    new { id = 5, title = "برنج", code = "R-005", unitTitle = "کیلوگرم", categoryId = 10, categoryTitle = "غلات" },
                    new { id = 7, title = "عدس", code = "R-007", unitTitle = "کیلوگرم", categoryId = 20 },
                    new { id = 9, title = "چندنوعی", productType = 1 }
                },
                2 => new object[]
                {
                    new { id = 6, title = "روغن", code = "S-006", unitTitle = "لیتر", productTypeTitle = "واسط" },
                    new { id = 9, title = "چندنوعی", productType = 2 }
                },
                _ => Array.Empty<object>()
            };
            return Ok(new { items = rows, totalItems = rows.Length });
        }
        if (path.StartsWith("facilities/1044/active-items?"))
            return Ok(new
            {
                items = new object[]
                {
                    new { productFeatureApplicabilityId = 5, productTitle = "برنج", unitId = 3, unitTitle = "کیلوگرم", categoryId = 10 },
                    new { productFeatureApplicabilityId = 6, productTitle = "روغن", unitId = 4, unitTitle = "لیتر", categoryId = 20 },
                    new { productFeatureApplicabilityId = 7, productTitle = "عدس", unitId = 3, unitTitle = "کیلوگرم", categoryId = 30 }
                },
                totalItems = 3
            });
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

    private BranchOrderService Orders(BranchDbContext db, FakeErp erp) => new(db, new Factory(erp), new Resolver());
    private ItemLotSizeService Lots(BranchDbContext db, FakeErp? erp = null, Resolver? resolver = null)
        => new(db, new Factory(erp ?? new FakeErp()), resolver ?? new Resolver());

    private static async Task<BranchOrderException> Refuses(Func<Task> act, int status, string code)
    {
        var ex = await Assert.ThrowsAsync<BranchOrderException>(act);
        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(code, ex.Code);
        return ex;
    }

    private async Task SetLot(int itemId, decimal? lot)
    {
        using var db = NewDb();
        await Lots(db).SetAsync(Admin(), new SetItemLotSizeRequest { ItemId = itemId, LotSize = lot });
    }

    private static SaveBranchOrderRequest Req(params (int Item, decimal Qty)[] lines)
    {
        var r = new SaveBranchOrderRequest { FacilityId = 11, RequiredDate = new DateOnly(2026, 11, 10) };
        foreach (var (item, qty) in lines) r.Lines.Add(new SaveBranchOrderLineRequest { ItemId = item, Qty = qty });
        return r;
    }

    /// <summary>درخواست با «مقدار سفارش شعبه» (requestedQty) و «مقدار سفارش» (qty، گردشده)</summary>
    private static SaveBranchOrderRequest ReqR(params (int Item, decimal Requested, decimal Qty)[] lines)
    {
        var r = new SaveBranchOrderRequest { FacilityId = 11, RequiredDate = new DateOnly(2026, 11, 10) };
        foreach (var (item, requested, qty) in lines) r.Lines.Add(new SaveBranchOrderLineRequest { ItemId = item, Qty = qty, RequestedQty = requested });
        return r;
    }

    private async Task SeedList()
    {
        using var db = NewDb();
        await Orders(db, new FakeErp()).GetItemListAsync(Clerk(), 11);
    }

    // ------------------------------------------------------------------ قاعده

    [Theory]
    [InlineData("10", "5", true)]
    [InlineData("7", "5", false)]
    [InlineData("7.5", "2.5", true)]
    [InlineData("7", "2.5", false)]
    [InlineData("0.999", "0.333", true)]
    [InlineData("1", "0.333", false)]
    [InlineData("5002", "5000", false)]
    [InlineData("10000", "5000", true)]
    [InlineData("10.004", "10", false)]
    [InlineData("0.002", "0.001", true)]
    public void Rule_IsMultiple_WithTolerance(string qty, string lot, bool expected)
        => Assert.Equal(expected, ItemLotSizeRules.IsMultiple(decimal.Parse(qty, CultureInfo.InvariantCulture), decimal.Parse(lot, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("7", "5", "10")]
    [InlineData("10", "5", "10")]
    [InlineData("0.1", "5", "5")]
    [InlineData("7", "2.5", "7.5")]
    [InlineData("1", "0.333", "1.332")]
    [InlineData("5002", "5000", "10000")]
    [InlineData("10.004", "10", "20")]
    public void Rule_RoundUp_NextMultiple(string qty, string lot, string expected)
        => Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), ItemLotSizeRules.RoundUp(decimal.Parse(qty, CultureInfo.InvariantCulture), decimal.Parse(lot, CultureInfo.InvariantCulture)));

    // ------------------------------------------------------------------ تعیین / پاک کردن / نامعتبر

    [Fact]
    public async Task AdminSetsLot_ShowsOnEveryBranchOrderList()
    {
        await SeedList();
        await SetLot(5, 5m);
        using var db = NewDb();
        Assert.Equal(5m, db.ItemLotSizes.Single(l => l.ItemId == 5).LotSize);
        Assert.Equal(1, db.ItemLotSizes.Single().UpdatedByUserId);
        var list = await Orders(db, new FakeErp()).GetItemListAsync(Clerk(), 11);
        Assert.Equal(new Dictionary<int, decimal> { [5] = 5m }, list.LotSizes); // فقط کالاهای دارای لات
    }

    [Fact]
    public async Task AdminClearsLot_AnyQtyAllowedAgain()
    {
        await SeedList();
        await SetLot(5, 5m);
        await SetLot(5, null);
        using var db = NewDb();
        Assert.Empty(db.ItemLotSizes);
        var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 7m)));
        Assert.Equal(7m, r.Order.Lines.Single().Qty);
        // پاک کردن کالای بی‌لات هم خطا نیست
        await Lots(NewDb()).SetAsync(Admin(), new SetItemLotSizeRequest { ItemId = 123, LotSize = null });
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("0.0001")]
    public async Task InvalidLot_400_NothingSaved(string lot)
    {
        using var db = NewDb();
        var ex = await Refuses(() => Lots(db).SetAsync(Admin(), new SetItemLotSizeRequest { ItemId = 5, LotSize = decimal.Parse(lot, CultureInfo.InvariantCulture) }), 400, "invalid_lot");
        Assert.Equal(ItemLotSizeRules.InvalidLotMessage, ex.Message);
        Assert.Empty(NewDb().ItemLotSizes);
    }

    [Fact]
    public async Task InvalidLot_ThroughController_400WithPersianMessage()
    {
        using var db = NewDb();
        var ctl = WithUser(new ItemLotSizeController(Lots(db)), Admin());
        var r = await ctl.Set(new SetItemLotSizeRequest { ItemId = 5, LotSize = 0m });
        Assert.Equal(400, StatusOf(r));
        Assert.Equal(ItemLotSizeRules.InvalidLotMessage, Prop(r, "message"));
        Assert.Equal(400, StatusOf(await ctl.Set(new SetItemLotSizeRequest { ItemId = 0, LotSize = 5m })));
    }

    [Fact]
    public async Task UpdatingLot_ChangesValue()
    {
        await SetLot(5, 5m);
        await SetLot(5, 6m);
        Assert.Equal(6m, NewDb().ItemLotSizes.Single().LotSize);
    }

    // ------------------------------------------------------------------ سفارش از لیست شعبه

    [Fact]
    public async Task BranchOrder_Multiple_Accepted()
    {
        await SeedList();
        await SetLot(5, 5m);
        using var db = NewDb();
        var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 10m)));
        Assert.Equal(10m, r.Order.Lines.Single().Qty);
    }

    [Fact]
    public async Task BranchOrder_NonMultipleViaApi_400ListingItemAndLot_NothingSaved()
    {
        await SeedList();
        await SetLot(5, 5m);
        using var db = NewDb();
        var ex = await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 7m), (6, 3m))), 400, ItemLotSizeRules.NotMultipleCode);
        Assert.Contains("برنج", ex.Message);
        Assert.Contains("لات 5", ex.Message);
        Assert.DoesNotContain("روغن", ex.Message); // کالای بدون لات در خطا نمی‌آید
        var v = Assert.Single(Assert.IsType<List<LotViolationDto>>(ex.Details));
        Assert.Equal(5, v.ItemId);
        Assert.Equal(10m, v.SuggestedQty);
        Assert.Empty(NewDb().BranchOrders);
    }

    [Fact]
    public async Task BranchOrder_NonMultiple_ThroughController_400WithItems()
    {
        await SeedList();
        await SetLot(5, 5m);
        using var db = NewDb();
        var r = await WithUser(new BranchOrderController(Orders(db, new FakeErp())), Clerk()).SaveDraft(Req((5, 7m)));
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("not_lot_multiple", Prop(r, "code"));
        var items = (r as ObjectResult)!.Value!.GetType().GetProperty("items")!.GetValue((r as ObjectResult)!.Value);
        Assert.Single(Assert.IsType<List<LotViolationDto>>(items));
        // بقیه‌ی خطاها همان شکل قبلی (بدون items)
        var neg = await WithUser(new BranchOrderController(Orders(NewDb(), new FakeErp())), Clerk()).SaveDraft(Req((5, -1m)));
        Assert.Null((neg as ObjectResult)!.Value!.GetType().GetProperty("items"));
    }

    [Fact]
    public async Task BranchOrder_EditingDraftToNonMultiple_400_DraftUnchanged()
    {
        await SeedList();
        await SetLot(5, 5m);
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 10m)))).Order.Id;
        var req = Req((5, 12m));
        req.OrderId = id;
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), req), 400, "not_lot_multiple");
        Assert.Equal(10m, NewDb().BranchOrderLines.Single().Qty);
    }

    [Fact]
    public async Task DecimalLot_ThreeTimesTwoAndAHalf_Accepted()
    {
        await SeedList();
        await SetLot(6, 2.5m);
        using var db = NewDb();
        var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((6, 7.5m)));
        Assert.Equal(7.5m, r.Order.Lines.Single().Qty);
        await Refuses(() => Orders(NewDb(), new FakeErp()).SaveDraftAsync(Clerk(), Req((6, 7m))), 400, "not_lot_multiple");
    }

    [Fact]
    public async Task NoLot_UnchangedBehaviour()
    {
        await SeedList();
        await SetLot(5, 5m);
        using var db = NewDb();
        var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((6, 3.217m)));
        Assert.Equal(3.217m, r.Order.Lines.Single().Qty);
    }

    [Fact]
    public async Task OldDraft_ApproveRefusedUntilEdited()
    {
        await SeedList();
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 7m)))).Order.Id;
        await SetLot(5, 5m);

        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).ApproveAsync(Clerk(), id), 400, "not_lot_multiple");
        Assert.Equal(BranchOrderStatus.Draft, NewDb().BranchOrders.Single().Status);

        // ذخیره‌ی بعدی همان ردیف قدیمی را هم بررسی می‌کند
        var same = Req((5, 7m)); same.OrderId = id;
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), same), 400, "not_lot_multiple");

        var fixedReq = Req((5, 10m)); fixedReq.OrderId = id;
        using (var db = NewDb()) await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), fixedReq);
        using (var db = NewDb()) Assert.Equal("Approved", (await Orders(db, new FakeErp()).ApproveAsync(Clerk(), id)).Order.Status);
    }

    [Fact]
    public async Task OldApprovedOrder_SendRefusedBeforeAnyErpCall()
    {
        await SeedList();
        int id;
        using (var db = NewDb())
        {
            var svc = Orders(db, new FakeErp());
            id = (await svc.SaveDraftAsync(Clerk(), Req((5, 7m)))).Order.Id;
            await svc.ApproveAsync(Clerk(), id);
        }
        await SetLot(5, 5m);
        var erp = new FakeErp();
        using (var db = NewDb()) await Refuses(() => Orders(db, erp).SendAsync(Clerk(), id), 400, "not_lot_multiple");
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Gets);
        var o = NewDb().BranchOrders.Single();
        Assert.Equal(BranchOrderStatus.Approved, o.Status);
        Assert.Null(o.ErpReferenceNo);
    }

    [Fact]
    public async Task MultipleOrder_SendsNormally()
    {
        await SeedList();
        await SetLot(5, 5m);
        int id;
        using (var db = NewDb())
        {
            var svc = Orders(db, new FakeErp());
            id = (await svc.SaveDraftAsync(Clerk(), Req((5, 15m)))).Order.Id;
            await svc.ApproveAsync(Clerk(), id);
        }
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("REF-1"));
        using (var db = NewDb()) Assert.Equal("Sent", (await Orders(db, erp).SendAsync(Clerk(), id)).Order.Status);
        Assert.Single(erp.Posts);
    }

    // ------------------------------------------------------------------ سفارش از انبار مرکزی

    [Fact]
    public async Task CentralOrder_LotSix_SixAccepted_FourRefused_AndListShowsLot()
    {
        await SeedList();
        await SetLot(7, 6m);
        using (var db = NewDb())
        {
            var items = await Orders(db, new FakeErp()).GetCentralOrderItemsAsync(Clerk(), 11);
            Assert.Contains(items.Items, i => i.ItemId == 7);
            Assert.Equal(new Dictionary<int, decimal> { [7] = 6m }, items.LotSizes);
        }

        var four = Req((7, 4m)); four.Source = BranchOrderSources.Central;
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), four), 400, "not_lot_multiple");
            Assert.Contains("عدس", ex.Message);
            Assert.Contains("لات 6", ex.Message);
        }
        Assert.Empty(NewDb().BranchOrders);

        var six = Req((7, 6m)); six.Source = BranchOrderSources.Central;
        using (var db = NewDb())
        {
            var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), six);
            Assert.Equal("central", r.Order.Source);
            Assert.Equal(6m, r.Order.Lines.Single().Qty);
        }
    }

    // ------------------------------------------------------------------ «مقدار سفارش شعبه» و «مقدار سفارش» (۲۰۲۶-۱۱-۱۰)

    [Fact]
    public async Task Requested7Lot5_SavesQty10Requested7_ReopenShowsBoth_SendIssues10()
    {
        await SeedList();
        await SetLot(5, 5m);
        int id;
        using (var db = NewDb())
        {
            var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, 10m)));
            id = r.Order.Id;
            var l = r.Order.Lines.Single();
            Assert.Equal(10m, l.Qty);
            Assert.Equal(7m, l.RequestedQty);
        }
        var row = NewDb().BranchOrderLines.Single();
        Assert.Equal(10m, row.Qty);
        Assert.Equal(7m, row.RequestedQty);

        // باز کردن دوباره‌ی پیش‌نویس و سابقه: هر دو مقدار
        using (var db = NewDb())
        {
            var o = await Orders(db, new FakeErp()).GetOrderAsync(Clerk(), id);
            Assert.Equal((7m, 10m), (o.Lines.Single().RequestedQty, o.Lines.Single().Qty));
            var hist = (await Orders(db, new FakeErp()).ListOrdersAsync(Clerk(), 11)).Single();
            Assert.Equal((7m, 10m), (hist.Lines.Single().RequestedQty, hist.Lines.Single().Qty));
        }

        // تأیید و ارسال با مقدار گردشده؛ بدنه‌ی حواله دقیقاً همان شکل قبلی با qty = 10
        using (var db = NewDb()) await Orders(db, new FakeErp()).ApproveAsync(Clerk(), id);
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("REF-7"));
        using (var db = NewDb()) Assert.Equal("Sent", (await Orders(db, erp).SendAsync(Clerk(), id)).Order.Status);
        var body = Assert.Single(erp.Bodies);
        Assert.Contains("\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":10}]", body);
        Assert.DoesNotContain("requested", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Requested_ExactMultiple_And_NoLot_BothEqual()
    {
        await SeedList();
        await SetLot(5, 5m);
        using var db = NewDb();
        var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 10m, 10m), (6, 7m, 7m)));
        var five = r.Order.Lines.Single(l => l.ItemId == 5);
        var six = r.Order.Lines.Single(l => l.ItemId == 6);
        Assert.Equal((10m, 10m), (five.RequestedQty, five.Qty));
        Assert.Equal((7m, 7m), (six.RequestedQty, six.Qty));
    }

    [Fact]
    public async Task OldClient_QtyOnly_RequestedEqualsQty()
    {
        await SeedList();
        await SetLot(5, 5m);
        using (var db = NewDb()) await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 15m)));
        var row = NewDb().BranchOrderLines.Single();
        Assert.Equal(15m, row.Qty);
        Assert.Equal(15m, row.RequestedQty);
    }

    [Fact]
    public async Task LegacyRowWithoutRequested_DtoFallsBackToQty()
    {
        await SeedList();
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((6, 4m)))).Order.Id;
        using (var db = NewDb())
        {
            db.BranchOrderLines.Single().RequestedQty = null; // ردیف ثبت‌شده پیش از این افزوده
            await db.SaveChangesAsync();
        }
        using (var db = NewDb())
        {
            var o = await Orders(db, new FakeErp()).GetOrderAsync(Clerk(), id);
            Assert.Equal(4m, o.Lines.Single().RequestedQty);
        }
    }

    [Fact]
    public async Task Mismatch_Requested7Qty15Lot5_400WithExpected10_NothingSaved()
    {
        await SeedList();
        await SetLot(5, 5m);
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, 15m))), 400, BranchOrderService.QtyMismatchCode);
            Assert.Contains("برنج", ex.Message);
            Assert.Contains("باید 10", ex.Message);
            var m = Assert.Single(Assert.IsType<List<QtyMismatchDto>>(ex.Details));
            Assert.Equal((5, 7m, 15m, 10m, (decimal?)5m), (m.ItemId, m.RequestedQty, m.Qty, m.ExpectedQty, m.LotSize));
        }
        Assert.Empty(NewDb().BranchOrders);

        // بدون لات: Qty باید خود RequestedQty باشد؛ Qty صفر با RequestedQty مثبت هم ناهمخوان است
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((6, 7m, 8m))), 400, "qty_mismatch");
            Assert.Null(Assert.Single(Assert.IsType<List<QtyMismatchDto>>(ex.Details)).LotSize);
        }
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, 0m))), 400, "qty_mismatch");
        Assert.Empty(NewDb().BranchOrders);

        // از مسیر کنترلر: ۴۰۰ با items
        var r = await WithUser(new BranchOrderController(Orders(NewDb(), new FakeErp())), Clerk()).SaveDraft(ReqR((5, 7m, 15m)));
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("qty_mismatch", Prop(r, "code"));
        var items = (r as ObjectResult)!.Value!.GetType().GetProperty("items")!.GetValue((r as ObjectResult)!.Value);
        Assert.Single(Assert.IsType<List<QtyMismatchDto>>(items));
    }

    [Fact]
    public async Task Requested_ZeroNotSaved_NegativeRefused()
    {
        await SeedList();
        await SetLot(5, 5m);
        using (var db = NewDb())
        {
            var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 0m, 0m), (6, 2m, 2m)));
            Assert.Equal(6, r.Order.Lines.Single().ItemId);
        }
        Assert.Single(NewDb().BranchOrderLines);
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, -1m, 0m))), 400, "negative_qty");
    }

    [Fact]
    public async Task LotChangesAfterDraft_ApproveRefused_ResaveStores12()
    {
        await SeedList();
        await SetLot(5, 5m);
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, 10m)))).Order.Id;
        await SetLot(5, 6m);

        // پیش‌نویس دست‌نخورده با قاعده‌ی موجود در تأیید رد می‌شود
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).ApproveAsync(Clerk(), id), 400, "not_lot_multiple");
        // صفحه با لات قدیمی (۱۰) بفرستد = ناهمخوان با لات فعلی
        var stale = ReqR((5, 7m, 10m)); stale.OrderId = id;
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), stale), 400, "qty_mismatch");
            Assert.Equal(12m, Assert.Single(Assert.IsType<List<QtyMismatchDto>>(ex.Details)).ExpectedQty);
        }
        // صفحه دوباره محاسبه می‌کند: ۷ → ۱۲
        var fresh = ReqR((5, 7m, 12m)); fresh.OrderId = id;
        using (var db = NewDb()) await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), fresh);
        var row = NewDb().BranchOrderLines.Single();
        Assert.Equal((12m, (decimal?)7m), (row.Qty, row.RequestedQty));
        using (var db = NewDb()) Assert.Equal("Approved", (await Orders(db, new FakeErp()).ApproveAsync(Clerk(), id)).Order.Status);
    }

    [Fact]
    public async Task LotChangeStillDividingQty_ApproveAndSendRefusedWithQtyMismatch()
    {
        await SeedList();
        await SetLot(5, 5m);
        int draftId, approvedId;
        using (var db = NewDb()) draftId = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, 10m)))).Order.Id;
        using (var db = NewDb())
        {
            var svc = Orders(db, new FakeErp());
            approvedId = (await svc.SaveDraftAsync(Clerk(), ReqR((5, 7m, 10m)))).Order.Id;
            await svc.ApproveAsync(Clerk(), approvedId);
        }
        await SetLot(5, 2m); // ۱۰ هنوز مضرب ۲ است ولی ۷ → ۸

        using (var db = NewDb())
        {
            var ex = await Refuses(() => Orders(db, new FakeErp()).ApproveAsync(Clerk(), draftId), 400, "qty_mismatch");
            Assert.Equal(8m, Assert.Single(Assert.IsType<List<QtyMismatchDto>>(ex.Details)).ExpectedQty);
        }
        Assert.Equal(BranchOrderStatus.Draft, NewDb().BranchOrders.Single(o => o.Id == draftId).Status);

        var erp = new FakeErp();
        using (var db = NewDb()) await Refuses(() => Orders(db, erp).SendAsync(Clerk(), approvedId), 400, "qty_mismatch");
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Gets);
        Assert.Equal(BranchOrderStatus.Approved, NewDb().BranchOrders.Single(o => o.Id == approvedId).Status);
    }

    [Fact]
    public async Task OldCachedPage_QtyOnly_SameQty_KeepsStoredRequested()
    {
        await SeedList();
        await SetLot(5, 5m);
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, 10m)))).Order.Id;
        var same = Req((5, 10m)); same.OrderId = id;
        using (var db = NewDb()) await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), same);
        var row = NewDb().BranchOrderLines.Single();
        Assert.Equal((10m, (decimal?)7m), (row.Qty, row.RequestedQty));
        // Qty عوض شود = مقدار تازه‌ی شعبه همان Qty
        var changed = Req((5, 15m)); changed.OrderId = id;
        using (var db = NewDb()) await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), changed);
        Assert.Equal(15m, NewDb().BranchOrderLines.Single().RequestedQty);
    }

    [Fact]
    public async Task Rounding_AwayFromZero_FourDecimals_And_FractionalLot()
    {
        await SeedList();
        using (var db = NewDb())
        {
            // ۱٫۰۰۰۵ → ۱٫۰۰۱ (گرد بانکی ۱٫۰۰۰ می‌داد)؛ ۲٫۰۰۰۴ → ۲
            var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((6, 1.0005m, 1.0005m), (5, 2.0004m, 2m)));
            var six = r.Order.Lines.Single(l => l.ItemId == 6);
            Assert.Equal((1.001m, 1.001m), (six.RequestedQty, six.Qty));
            var five = r.Order.Lines.Single(l => l.ItemId == 5);
            Assert.Equal((2m, 2m), (five.RequestedQty, five.Qty));
        }
        await SetLot(6, 0.25m);
        using (var db = NewDb())
        {
            var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((6, 1.1m, 1.25m)));
            Assert.Equal((1.1m, 1.25m), (r.Order.Lines.Single().RequestedQty, r.Order.Lines.Single().Qty));
        }
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((6, 1.1m, 1.5m))), 400, "qty_mismatch");
    }

    [Fact]
    public async Task HugeQty_400QtyTooLarge_NotServerError()
    {
        await SeedList();
        await SetLot(5, 5m);
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, decimal.MaxValue, 10m))), 400, "qty_too_large");
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), ReqR((5, 7m, decimal.MaxValue))), 400, "qty_too_large");
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((6, 1_000_000_000_000_000m))), 400, "qty_too_large");
        Assert.Empty(NewDb().BranchOrders);
    }

    [Fact]
    public async Task CentralOrder_Requested4Lot6_SavesQty6Requested4()
    {
        await SeedList();
        await SetLot(7, 6m);
        var req = ReqR((7, 4m, 6m)); req.Source = BranchOrderSources.Central;
        using (var db = NewDb())
        {
            var r = await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), req);
            Assert.Equal("central", r.Order.Source);
            Assert.Equal((4m, 6m), (r.Order.Lines.Single().RequestedQty, r.Order.Lines.Single().Qty));
        }
        var bad = ReqR((7, 4m, 4m)); bad.Source = BranchOrderSources.Central;
        using (var db = NewDb()) await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), bad), 400, "qty_mismatch");
    }

    [Fact]
    public void StaffMeal_NotAffected_NoLotCheckInStaffMealService()
    {
        // غذای پرسنلی قاعده‌ی لات ندارد (فقط سفارش لیست و مرکزی)
        var src = File.ReadAllText(Path.Combine(SourceRoot(), "Modules", "Branch", "Application", "Services", "StaffMealService.cs"));
        Assert.DoesNotContain("ItemLotSize", src);
    }

    // ------------------------------------------------------------------ کاتالوگ ERP

    [Fact]
    public async Task Catalog_ReadsPfaTypes_MergesLots_ReadOnly_ViaBranchProfileCredentials()
    {
        await SeedList(); // لیست شعبه ۱۱ گروه کالای ۶ را دارد (ردیف PFA ندارد)
        await SetLot(5, 5m);
        await SetLot(888, 2m); // لات کالایی که در کاتالوگ نیست
        var erp = new FakeErp();
        var resolver = new Resolver();
        var factory = new Factory(erp);
        using var db = NewDb();
        var cat = await new ItemLotSizeService(db, factory, resolver).GetCatalogAsync(Admin());

        Assert.False(cat.Partial);
        Assert.Equal(2, cat.LotCount);
        var rice = cat.Items.Single(i => i.ItemId == 5);
        Assert.Equal("برنج", rice.ItemName);
        Assert.Equal("R-005", rice.Code);
        Assert.Equal("کیلوگرم", rice.UnitTitle);
        Assert.Equal(1, rice.ProductType);
        Assert.Equal("کالای خام", rice.ProductTypeTitle);
        Assert.Equal("غلات", rice.CategoryTitle);
        Assert.Equal(5m, rice.LotSize);
        Assert.Equal("واسط", cat.Items.Single(i => i.ItemId == 6).ProductTypeTitle);
        Assert.Equal("روغن‌ها", cat.Items.Single(i => i.ItemId == 6).CategoryTitle); // از لیست سفارش شعبه
        Assert.Equal("روغن‌ها", cat.Items.Single(i => i.ItemId == 7).CategoryTitle); // همان categoryId در لیست شعبه
        Assert.Null(cat.Items.Single(i => i.ItemId == 9).CategoryTitle);
        Assert.Null(cat.Items.Single(i => i.ItemId == 9).ProductType); // چندنوعی = بی‌نوع
        var orphan = cat.Items.Single(i => i.ItemId == 888);
        Assert.False(orphan.InCatalog);
        Assert.Equal(2m, orphan.LotSize);
        Assert.Equal(new[] { 5, 6, 7, 9, 888 }, cat.Items.Select(i => i.ItemId).OrderBy(x => x));

        // ادمین کل حساب ERP ندارد → پروفایل شعبه؛ فقط GET
        Assert.NotEmpty(resolver.Asked);
        Assert.All(factory.Usernames, u => Assert.StartsWith("branch-erp-", u));
        Assert.Empty(erp.Posts);
        Assert.All(erp.Gets, g => Assert.StartsWith("product-feature-applicabilities?ProductType=", g));
    }

    [Fact]
    public async Task Catalog_ErpDown_ControllerReturns502()
    {
        var erp = new FakeErp { Get = _ => throw new HttpRequestException("down") };
        using var db = NewDb();
        var r = await WithUser(new ItemLotSizeController(Lots(db, erp)), Admin()).Catalog();
        Assert.Equal(502, StatusOf(r));
        Assert.Equal("erp_unavailable", Prop(r, "code"));
    }

    // ------------------------------------------------------------------ دسترسی

    [Fact]
    public async Task BranchUser_CallsAdminApi_403()
    {
        using var db = NewDb();
        var svc = Lots(db);
        await Refuses(() => svc.SetAsync(Clerk(), new SetItemLotSizeRequest { ItemId = 5, LotSize = 5m }), 403, "forbidden");
        await Refuses(() => svc.GetCatalogAsync(Clerk()), 403, "forbidden");
        await Refuses(() => svc.ExportAsync(Clerk()), 403, "forbidden");
        await Refuses(() => svc.ImportAsync(Clerk(), new MemoryStream(Workbook(("5", "5")))), 403, "forbidden");
        Assert.Empty(NewDb().ItemLotSizes);

        var r = await WithUser(new ItemLotSizeController(svc), Clerk()).Set(new SetItemLotSizeRequest { ItemId = 5, LotSize = 5m });
        Assert.Equal(403, StatusOf(r));

        // و برچسب کنترلر: فقط ادمین کل
        var attr = (BranchAuthorizeAttribute)typeof(ItemLotSizeController).GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Single();
        Assert.Equal(new[] { BranchRoles.SuperAdmin }, attr.AllowedRoles);
        Assert.All(typeof(ItemLotSizeController).GetMethods().Where(m => m.DeclaringType == typeof(ItemLotSizeController)),
            m => Assert.Empty(m.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false)));
    }

    // ------------------------------------------------------------------ اکسل

    private static byte[] Workbook(params (string Id, string Lot)[] rows)
    {
        using var wb = new XLWorkbook();
        var s = wb.Worksheets.Add("LotSize");
        s.Cell(1, 1).Value = "کد کالا";
        s.Cell(1, 2).Value = "نام کالا";
        s.Cell(1, 3).Value = "لات سایز";
        var r = 2;
        foreach (var (id, lot) in rows)
        {
            if (decimal.TryParse(id, NumberStyles.Number, CultureInfo.InvariantCulture, out var idNum)) s.Cell(r, 1).Value = idNum; else s.Cell(r, 1).Value = id;
            if (decimal.TryParse(lot, NumberStyles.Number, CultureInfo.InvariantCulture, out var lotNum)) s.Cell(r, 3).Value = lotNum; else s.Cell(r, 3).Value = lot;
            r++;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task ExcelImport_ValidRowsSaved_BadRowsReportedPerRow()
    {
        await SetLot(6, 4m);
        var bytes = Workbook(
            ("5", "5"),        // ردیف ۲: معتبر
            ("6", "4"),        // ردیف ۳: بدون تغییر
            ("9", "0"),        // ردیف ۴: لات صفر
            ("abc", "3"),      // ردیف ۵: کد نامعتبر
            ("8", "x"),        // ردیف ۶: خارج از کاتالوگ
            ("9", ""),         // ردیف ۷: لات خالی = بدون تغییر، شمرده نمی‌شود
            ("5", "10"),       // ردیف ۸: تکراری
            ("7", "۲٫۵"),      // ردیف ۹: ارقام فارسی
            ("6", "-1"));      // ردیف ۱۰: تکراری (۶ در ردیف ۳ آمده)
        using var db = NewDb();
        var res = await Lots(db).ImportAsync(Admin(), new MemoryStream(bytes));

        Assert.True(res.Success);
        Assert.Equal(8, res.TotalRowsRead);
        Assert.Equal(2, res.SavedCount);
        Assert.Equal(1, res.UnchangedCount);
        Assert.Equal(new[] { 4, 5, 6, 8, 10 }, res.Errors.Select(e => e.Row));
        Assert.Contains(ItemLotSizeRules.InvalidLotMessage, res.Errors.Single(e => e.Row == 4).Message);

        var saved = NewDb().ItemLotSizes.ToDictionary(l => l.ItemId, l => l.LotSize);
        Assert.Equal(new Dictionary<int, decimal> { [5] = 5m, [6] = 4m, [7] = 2.5m }, saved);
        Assert.Contains("کاتالوگ", res.Errors.Single(e => e.Row == 6).Message);
        Assert.Contains("بیش از یک بار", res.Errors.Single(e => e.Row == 10).Message);
    }

    [Fact]
    public async Task ExcelImport_MissingColumns_NotSuccess_NotAnExcelFile_400()
    {
        using var wb = new XLWorkbook();
        wb.Worksheets.Add("x").Cell(1, 1).Value = "چیز دیگر";
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        using var db = NewDb();
        var res = await Lots(db).ImportAsync(Admin(), new MemoryStream(ms.ToArray()));
        Assert.False(res.Success);
        await Refuses(() => Lots(NewDb()).ImportAsync(Admin(), new MemoryStream(new byte[] { 1, 2, 3 })), 400, "invalid_file");
    }

    [Fact]
    public async Task ExcelExport_RoundTripsThroughImport()
    {
        await SetLot(5, 5m);
        byte[] bytes;
        using (var db = NewDb()) bytes = await Lots(db).ExportAsync(Admin());
        using (var wb = new XLWorkbook(new MemoryStream(bytes)))
        {
            var s = wb.Worksheets.First();
            Assert.Equal("کد کالا", s.Cell(1, 1).GetString());
            Assert.Equal("لات سایز", s.Cell(1, 7).GetString());
            var riceRow = s.RowsUsed().Skip(1).Single(r => r.Cell(1).GetDouble() == 5);
            Assert.Equal(5d, riceRow.Cell(7).GetDouble());
            // ادمین لات عدس را در فایل پر می‌کند
            var lentil = s.RowsUsed().Skip(1).Single(r => r.Cell(1).GetDouble() == 7);
            lentil.Cell(7).Value = 6;
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            bytes = ms.ToArray();
        }
        using (var db = NewDb())
        {
            var res = await Lots(db).ImportAsync(Admin(), new MemoryStream(bytes));
            Assert.Empty(res.Errors);
            Assert.Equal(1, res.SavedCount);
            Assert.Equal(1, res.UnchangedCount);
        }
        Assert.Equal(6m, NewDb().ItemLotSizes.Single(l => l.ItemId == 7).LotSize);
    }

    // ------------------------------------------------------------------ بازبینی: کش، ERP ناقص، اعتبار، هم‌زمانی، اکسل، DTO سفارش

    /// <summary>کلاینت جدا برای هر یوزرنیم ERP (پیش‌فرض: کلاینت مشترک).</summary>
    private sealed class MapFactory : IErpClientFactory
    {
        private readonly IErpClient _default;
        public readonly Dictionary<string, IErpClient> ByUser = new();
        public readonly List<string> Usernames = new();
        public MapFactory(IErpClient d) { _default = d; }
        public IErpClient CreateForBranch(string username, string password)
        {
            Usernames.Add(username);
            return ByUser.TryGetValue(username, out var c) ? c : _default;
        }
    }

    private sealed class NoProfiles : IFacilityErpCredentialResolver
    {
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId) => Task.FromResult<CurrentUserInfo?>(null);
    }

    /// <summary>پیش از SaveChanges یک کار هم‌زمان (مثلاً حذف همان ردیف از کانتکست دیگر) را یک بار اجرا می‌کند.</summary>
    private sealed class BeforeSave : SaveChangesInterceptor
    {
        private readonly Func<Task> _act;
        private bool _done;
        public BeforeSave(Func<Task> act) { _act = act; }
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done) { _done = true; await _act(); }
            return result;
        }
    }

    private BranchDbContext NewDb(IInterceptor interceptor)
        => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).AddInterceptors(interceptor).Options);

    [Fact]
    public async Task Catalog_CachedInMemoryCache_RefreshReadsAgain()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var erp = new FakeErp();
        ItemLotSizeService Svc() => new(NewDb(), new Factory(erp), new Resolver(), cache);

        await Svc().GetCatalogAsync(Admin());
        var oneRead = erp.Gets.Count;
        Assert.True(oneRead > 0);
        await Svc().GetCatalogAsync(Admin());
        Assert.Equal(oneRead, erp.Gets.Count); // از کش
        await Svc().GetCatalogAsync(Admin(), refresh: true);
        Assert.Equal(2 * oneRead, erp.Gets.Count); // refresh = خواندن تازه
    }

    [Fact]
    public async Task Catalog_IncompleteRead_PartialAndExcelHasWarningSheet()
    {
        var erp = new FakeErp
        {
            Get = p => p.StartsWith("product-feature-applicabilities?ProductType=2")
                ? "{\"succeeded\":false,\"error\":{\"message\":\"x\"}}"
                : Erp(p)
        };
        var cat = await Lots(NewDb(), erp).GetCatalogAsync(Admin());
        Assert.True(cat.Partial);
        Assert.DoesNotContain(cat.Items, i => i.ItemId == 6);

        var bytes = await Lots(NewDb(), erp).ExportAsync(Admin());
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        Assert.Contains(wb.Worksheets, w => w.Name == "هشدار");
        Assert.Contains(wb.Worksheets, w => w.Name == "راهنما");
    }

    [Fact]
    public async Task Catalog_FirstProfileLoginRefused_NextProfileUsed()
    {
        var good = new FakeErp();
        var refused = new FakeErp { Get = _ => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("auth", 401, "") { IsAuthFailure = true } };
        var factory = new MapFactory(good);
        factory.ByUser["branch-erp-1044"] = refused;
        var cat = await new ItemLotSizeService(NewDb(), factory, new Resolver()).GetCatalogAsync(Admin());
        Assert.Contains(cat.Items, i => i.ItemId == 5);
        Assert.Equal(new[] { "branch-erp-1044", "branch-erp-11" }, factory.Usernames.Distinct().ToArray());
        Assert.NotEmpty(refused.Gets);
    }

    [Fact]
    public async Task Catalog_NoBranchProfiles_400NoErpCredentials()
    {
        var svc = new ItemLotSizeService(NewDb(), new Factory(new FakeErp()), new NoProfiles());
        await Refuses(() => svc.GetCatalogAsync(Admin()), 400, "no_erp_credentials");
    }

    [Fact]
    public async Task ConcurrentClearOrUpdate_DeletedMeanwhile_409()
    {
        async Task DeleteElsewhere()
        {
            using var other = NewDb();
            await other.ItemLotSizes.Where(l => l.ItemId == 5).ExecuteDeleteAsync();
        }

        await SetLot(5, 5m);
        using (var db = NewDb(new BeforeSave(DeleteElsewhere)))
        {
            var ex = await Refuses(() => Lots(db).SetAsync(Admin(), new SetItemLotSizeRequest { ItemId = 5, LotSize = null }), 409, "concurrent_save");
            Assert.Equal(ItemLotSizeService.ConcurrentSaveMessage, ex.Message);
        }

        await SetLot(5, 5m);
        using (var db = NewDb(new BeforeSave(DeleteElsewhere)))
            await Refuses(() => Lots(db).SetAsync(Admin(), new SetItemLotSizeRequest { ItemId = 5, LotSize = 6m }), 409, "concurrent_save");
        Assert.Empty(NewDb().ItemLotSizes);
    }

    [Fact]
    public async Task ExcelImport_IdNotInCatalog_PerRowError_NothingSaved()
    {
        var res = await Lots(NewDb()).ImportAsync(Admin(), new MemoryStream(Workbook(("888", "5"), ("5", "5"))));
        Assert.True(res.Success);
        var err = Assert.Single(res.Errors);
        Assert.Equal(2, err.Row);
        Assert.Contains("کاتالوگ", err.Message);
        Assert.Equal(new[] { 5 }, NewDb().ItemLotSizes.Select(l => l.ItemId).ToArray());
    }

    [Fact]
    public async Task ExcelImport_ClearWord_RemovesLot()
    {
        await SetLot(5, 5m);
        await SetLot(888, 2m); // لات خارج از کاتالوگ هم با «حذف» پاک می‌شود
        var res = await Lots(NewDb()).ImportAsync(Admin(), new MemoryStream(Workbook((("5", ItemLotSizeService.ClearToken)), ("888", "حذف"), ("6", "حذف"))));
        Assert.Empty(res.Errors);
        Assert.Equal(2, res.ClearedCount);
        Assert.Equal(1, res.UnchangedCount); // ۶ لات نداشت
        Assert.Empty(NewDb().ItemLotSizes);
    }

    [Fact]
    public async Task ExcelImport_MatchesByErpCode_WhenIdEmpty()
    {
        using var wb = new XLWorkbook();
        var s = wb.Worksheets.Add("LotSize");
        s.Cell(1, 1).Value = "کد کالا";
        s.Cell(1, 2).Value = "کد ERP";
        s.Cell(1, 3).Value = "لات سایز";
        s.Cell(2, 2).Value = "R-007"; s.Cell(2, 3).Value = 3;
        s.Cell(3, 2).Value = "X-404"; s.Cell(3, 3).Value = 3;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);

        var res = await Lots(NewDb()).ImportAsync(Admin(), new MemoryStream(ms.ToArray()));
        Assert.Equal(1, res.SavedCount);
        Assert.Equal(3, Assert.Single(res.Errors).Row);
        Assert.Equal(3m, NewDb().ItemLotSizes.Single(l => l.ItemId == 7).LotSize);
    }

    [Fact]
    public async Task ImportController_FileOverFiveMegabytes_400BeforeReading()
    {
        var file = new FormFile(new MemoryStream(new byte[1]), 0, ItemLotSizeController.MaxImportBytes + 1, "file", "big.xlsx");
        var r = await WithUser(new ItemLotSizeController(Lots(NewDb())), Admin()).ImportExcel(file);
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("file_too_large", Prop(r, "code"));
    }

    [Fact]
    public async Task OrderDto_CarriesLotOfLineNoLongerInBranchList()
    {
        await SeedList();
        await SetLot(5, 5m);
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 10m)))).Order.Id;
        using (var db = NewDb())
        {
            var list = await Orders(db, new FakeErp()).AdjustItemListAsync(Admin(), new AdjustBranchOrderItemsRequest { FacilityId = 11, RemoveItemIds = new List<int> { 5 } });
            Assert.Empty(list.LotSizes); // کالا دیگر در لیست نیست
        }
        using (var db = NewDb())
        {
            var svc = Orders(db, new FakeErp());
            Assert.Equal(new Dictionary<int, decimal> { [5] = 5m }, (await svc.GetOrderAsync(Clerk(), id)).LotSizes);
            Assert.Equal(new Dictionary<int, decimal> { [5] = 5m }, (await svc.ListOrdersAsync(Clerk(), 11)).Single().LotSizes);
        }
    }

    [Fact]
    public async Task SaveDraft_UntouchedPreLotLineResent_Rejected()
    {
        await SeedList();
        int id;
        using (var db = NewDb()) id = (await Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), Req((5, 7m), (6, 3m)))).Order.Id;
        await SetLot(5, 5m);
        var req = Req((5, 7m), (6, 4m)); // فقط ردیف ۶ عوض شده؛ ردیف قدیمی ۵ همان ۷ است
        req.OrderId = id;
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Orders(db, new FakeErp()).SaveDraftAsync(Clerk(), req), 400, "not_lot_multiple");
            Assert.Equal(5, Assert.Single(Assert.IsType<List<LotViolationDto>>(ex.Details)).ItemId);
        }
        Assert.Equal(3m, NewDb().BranchOrderLines.Single(l => l.ItemId == 6).Qty);
    }

    [Fact]
    public async Task ControllerErrorBody_NoItemsWhenDetailsNull()
    {
        await SeedList();
        var r = await WithUser(new BranchOrderController(Orders(NewDb(), new FakeErp())), Clerk()).Approve(12345);
        Assert.Equal(404, StatusOf(r));
        Assert.Null((r as ObjectResult)!.Value!.GetType().GetProperty("items"));
    }

    // ------------------------------------------------------------------ صفحه‌ها (بررسی متنی wwwroot)

    [Fact]
    public void Ui_OrderPageShowsLotAndRoundsUp_AdminPageAndNavLinkSuperAdminOnly()
    {
        var order = File.ReadAllText(Path.Combine(SourceRoot(), "wwwroot", "branch", "order.html"));
        Assert.Contains("function lotRoundUp(", order);
        Assert.Contains("لات ' + faPlain(lot)", order);
        Assert.Contains("res.lotSizes", order);
        Assert.Contains("'not_lot_multiple'", order);
        // ۲۰۲۶-۱۱-۱۰: دو ستون؛ ورودی شعبه دست نمی‌خورد و «مقدار سفارش» فقط‌خواندنی و گردشده است؛ هر دو فرستاده می‌شوند
        Assert.Contains("<th scope=\"col\">مقدار سفارش شعبه</th>", order);
        Assert.Contains("data-fin=\"", order);
        Assert.Contains("return lotRoundUp(q, lotFor(id));", order);
        Assert.Contains("qty: finalQty(Number(id)), requestedQty: S.qty[id]", order);
        Assert.Contains("l.requestedQty", order);
        Assert.Contains("'qty_mismatch'", order);
        Assert.DoesNotContain("roundAllToLots", order);
        Assert.DoesNotContain("onQtyCommit", order);
        // یک ناحیه‌ی وضعیت برای اعلام گرد شدن (نه aria-live روی هر خانه)؛ expectedQty سرور؛ هشدار ادمین؛ پیام تکرار سفارش
        Assert.Contains("id=\"finLive\"", order);
        Assert.DoesNotContain("data-fin=\"' + r.itemId + '\" aria-live", order);
        Assert.Contains("it.expectedQty", order);
        Assert.Contains("function staleSaved(", order);
        Assert.Contains("differ ? ", order);

        var page = File.ReadAllText(Path.Combine(SourceRoot(), "wwwroot", "branch", "lotsize.html"));
        Assert.Contains("/api/branch/ItemLotSize", page);
        Assert.Contains("فقط کالاهای دارای لات", page);
        Assert.Contains("import-excel", page);
        Assert.Contains("role') !== 'SuperAdmin'", page);

        var shell = File.ReadAllText(Path.Combine(SourceRoot(), "wwwroot", "shared", "js", "shell.js"));
        var line = shell.Split('\n').Single(l => l.Contains("/branch/lotsize.html"));
        Assert.Contains("role: 'SuperAdmin'", line);
        Assert.Contains("لات سایز کالاها", line);
    }

    // ------------------------------------------------------------------ کمکی‌ها

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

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
