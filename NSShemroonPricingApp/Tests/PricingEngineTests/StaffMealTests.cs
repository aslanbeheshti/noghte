using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Services;

namespace PricingEngineTests;

/// <summary>
/// «سفارش غذای پرسنلی»: کل جدول ورودی/خروجی پلن (تعیین غذا، سفارش شعبه، مقدار صفر، روز گذشته، سفارش تکراری، روز بدون غذا،
/// رد ERP، تایم‌اوت/۵xx، حذف غذا بعد از سفارش، انبار تنظیم‌نشده، نقش نادرست) با بدنه‌ی دقیق POST حواله.
/// ERP جعلی؛ هیچ تماس واقعی. نام شعب از FacilityIds سراسری → کالکشن غیرموازی.
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class StaffMealTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 9);      // دوشنبه ۱۴۰۵/۰۸/۱۸
    private static readonly DateOnly Future = new(2026, 11, 11);    // چهارشنبه ۱۴۰۵/۰۸/۲۰
    private const int StaffMealWh = 45;

    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public StaffMealTests()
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

    private BranchDbContext NewDb(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor interceptor)
        => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).AddInterceptors(interceptor).Options);

    /// <summary>SaveChanges شماره‌ی failOn را می‌شکند (DbUpdateException) یا پیش از آن کار دلخواه (before) انجام می‌دهد.</summary>
    private sealed class SaveHook : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        private readonly int _on;
        private readonly Action? _before;
        private int _n;
        public SaveHook(int on, Action? before = null) { _on = on; _before = before; }
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (++_n == _on)
            {
                if (_before == null) throw new DbUpdateException("save failed (test)");
                _before();
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>کلاینت ERP به ازای نام کاربری (برای امتحان پروفایل‌های پشت سر هم).</summary>
    private sealed class MapFactory : IErpClientFactory
    {
        private readonly Func<string, IErpClient> _map;
        public readonly List<string> Usernames = new();
        public MapFactory(Func<string, IErpClient> map) { _map = map; }
        public IErpClient CreateForBranch(string username, string password) { Usernames.Add(username); return _map(username); }
    }

    private sealed class ThrowingFactory : IErpClientFactory
    {
        public IErpClient CreateForBranch(string username, string password) => throw new InvalidOperationException("factory failed (test)");
    }

    private static void Configure() => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = 1044,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    // ------------------------------------------------------------------ ERP جعلی

    private sealed class FakeErp : IErpClient
    {
        public Func<string, string> Get = WarehouseErp;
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
        private readonly int? _onlyFacility;
        public readonly List<int> Asked = new();
        /// <param name="onlyFacility">فقط این شعبه پروفایل ERP دارد (null = همه)</param>
        public Resolver(int? onlyFacility = null) { _onlyFacility = onlyFacility; }
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId)
        {
            Asked.Add(facilityId);
            return Task.FromResult(_onlyFacility == null || _onlyFacility == facilityId
                ? new CurrentUserInfo { UserId = 99, FacilityId = facilityId, Role = BranchRoles.Branch, ErpUsername = "branch-erp-" + facilityId, ErpPasswordDecrypted = "p" }
                : null);
        }
    }

    private sealed class StubSettings : ISettingsService
    {
        private readonly PricingSettings _s;
        public StubSettings(int staffMealFacilityId) => _s = new PricingSettings { StaffMealFacilityId = staffMealFacilityId, StaffMealFacilityTitle = "انبار تولید غذای ایرانی" };
        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_s);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => throw new NotSupportedException();
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });
    private static Func<string> PostOk(string refNo) => () => "{\"succeeded\":true,\"result\":\"" + refNo + "\"}";
    private static Func<string> Refused(string msg) => () => "{\"succeeded\":false,\"error\":{\"message\":\"" + msg + "\"}}";
    private static Func<string> Timeout() => () => throw new TaskCanceledException("timeout");
    private static Func<string> Status(int status) => () => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("status " + status, status, "");

    /// <summary>کالاهای فعال انبار غذای پرسنلی (۴۵): ۱۰۱ چلو مرغ، ۱۰۲ قورمه سبزی، ۱۰۳ «كباب كوبيده» با ی/ک عربی.</summary>
    private static string WarehouseErp(string path)
    {
        if (!path.StartsWith("facilities/45/active-items?")) throw new InvalidOperationException("GET not expected: " + path);
        return Ok(new
        {
            items = new object[]
            {
                new { productFeatureApplicabilityId = 101, productTitle = "چلو مرغ", unitId = 9, unitTitle = "پرس", categoryId = 1, categoryTitle = "غذا" },
                new { productFeatureApplicabilityId = 102, productTitle = "قورمه سبزی", unitId = 9, unitTitle = "پرس", categoryId = 1, categoryTitle = "غذا" },
                new { productFeatureApplicabilityId = 103, productTitle = "كباب كوبيده", unitId = 9, unitTitle = "پرس", categoryId = 1, categoryTitle = "غذا" }
            },
            totalItems = 3
        });
    }

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7 + facility, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch, ErpUsername = "erp-user-" + facility, ErpPasswordDecrypted = "x"
    };

    private static CurrentUserInfo Admin() => new()
    {
        UserId = 1, FacilityId = 0, FacilityName = "ادمین کل", Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true
    };

    private StaffMealService Svc(BranchDbContext db, FakeErp erp, int staffMealWh = StaffMealWh, Resolver? resolver = null, IErpClientFactory? factory = null)
        => new(db, factory ?? new Factory(erp), resolver ?? new Resolver(), new StubSettings(staffMealWh), null, null, () => Today);

    private static async Task<BranchOrderException> Refuses(Func<Task> act, int status, string code)
    {
        var ex = await Assert.ThrowsAsync<BranchOrderException>(act);
        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(code, ex.Code);
        return ex;
    }

    /// <summary>ادمین کل دو غذا (۱۰۱، ۱۰۲) به روز Future اضافه می‌کند.</summary>
    private async Task AssignTwo(DateOnly? date = null)
    {
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = date ?? Future, ItemId = 101 });
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = date ?? Future, ItemId = 102 });
    }

    private static StaffMealOrderRequest Req(int facility, DateOnly date, params (int Item, decimal Qty)[] lines)
    {
        var r = new StaffMealOrderRequest { FacilityId = facility, Date = date };
        foreach (var (item, qty) in lines) r.Lines.Add(new StaffMealOrderLineRequest { ItemId = item, Qty = qty });
        return r;
    }

    /// <summary>سفارش با KnownOrderCount = تعداد سفارش‌هایی که صفحه از این روز دیده بود (سفارش تکمیلی).</summary>
    private static StaffMealOrderRequest ReqK(int known, int facility, DateOnly date, params (int Item, decimal Qty)[] lines)
    {
        var r = Req(facility, date, lines);
        r.KnownOrderCount = known;
        return r;
    }

    private static void AssertBody(string body, int destination, DateOnly date, params (int Item, decimal Qty)[] items)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal(StaffMealWh, root.GetProperty("facilityId").GetInt32());
        Assert.Equal(destination, root.GetProperty("destinationFacilityId").GetInt32());
        Assert.Equal(7, root.GetProperty("purpose").GetInt32());
        Assert.Equal(date.ToString("yyyy-MM-dd") + "T00:00:00", root.GetProperty("date").GetString());
        var got = root.GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("productFeatureApplicabilityId").GetInt32(), i.GetProperty("unitId").GetInt32(), i.GetProperty("qty").GetDecimal()))
            .OrderBy(x => x.Item1).ToList();
        Assert.Equal(items.Select(i => (i.Item, 9, i.Qty)).OrderBy(x => x.Item).ToList(), got);
        Assert.Equal(new[] { "date", "destinationFacilityId", "facilityId", "items", "purpose" }, root.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        // تگ «سفارش‌گذاری بار خشک» هرگز روی حواله‌ی غذای پرسنلی نمی‌نشیند
        Assert.False(root.TryGetProperty("description", out _));
    }

    // ------------------------------------------------------------------ تقویم

    [Fact]
    public async Task Week_SaturdayToFriday_JalaliLabels_PastAndToday()
    {
        using var db = NewDb();
        var w = await Svc(db, new FakeErp()).GetWeekAsync(Clerk(), null);
        Assert.Equal(new DateOnly(2026, 11, 7), w.WeekStart);
        Assert.Equal(new DateOnly(2026, 11, 13), w.WeekEnd);
        Assert.Equal(new DateOnly(2026, 10, 31), w.PrevWeekStart);
        Assert.Equal(new DateOnly(2026, 11, 14), w.NextWeekStart);
        Assert.Equal(w.WeekStart, w.CurrentWeekStart);
        Assert.Equal(new[] { "شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه" }, w.Days.Select(d => d.Weekday));
        Assert.Equal("1405/08/16", w.Days[0].JalaliDate);
        Assert.Equal("1405/08/20", w.Days[4].JalaliDate);
        Assert.Equal("1405/08/16 تا 1405/08/22", w.JalaliRange);
        Assert.Equal(new[] { true, true, false, false, false, false, false }, w.Days.Select(d => d.IsPast));
        Assert.True(w.Days[2].IsToday);
        Assert.True(w.StaffMealConfigured);
        Assert.Equal(StaffMealWh, w.StaffMealFacilityId);
        Assert.Equal(11, w.FacilityId);

        // هر روز هفته‌ی بعد → شنبه‌ی همان هفته
        var next = await Svc(db, new FakeErp()).GetWeekAsync(Clerk(), new DateOnly(2026, 11, 19));
        Assert.Equal(new DateOnly(2026, 11, 14), next.WeekStart);
        Assert.Equal(DayOfWeek.Saturday, StaffMealService.WeekStartOf(new DateOnly(2026, 11, 13)).DayOfWeek);
        Assert.Equal(new DateOnly(2026, 11, 7), StaffMealService.WeekStartOf(new DateOnly(2026, 11, 13)));
    }

    // ------------------------------------------------------------------ ادمین کل: تعیین غذا

    [Fact]
    public async Task AdminAssigns_EveryBranchSeesSameDishes_OnlyGetsNoPost()
    {
        var erp = new FakeErp();
        var resolver = new Resolver();
        using (var db = NewDb())
        {
            var svc = Svc(db, erp, resolver: resolver);
            var d1 = await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 101 });
            Assert.Equal("چلو مرغ", d1.ItemName);
            Assert.Equal(9, d1.UnitId);
            await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 102 });
        }
        Assert.Empty(erp.Posts);
        Assert.All(erp.Gets, g => Assert.StartsWith("facilities/45/active-items?", g));
        // ادمین کل حساب ERP ندارد → اعتبار پروفایل خود انبار غذای پرسنلی اول پرسیده می‌شود
        Assert.Equal(StaffMealWh, resolver.Asked[0]);

        foreach (var user in new[] { Clerk(11), Clerk(44), Admin() })
        {
            using var db = NewDb();
            var w = await Svc(db, new FakeErp()).GetWeekAsync(user, Future);
            var day = w.Days.Single(d => d.Date == Future);
            Assert.Equal(new[] { "چلو مرغ", "قورمه سبزی" }, day.Dishes.Select(x => x.ItemName));
            if (user.Role == BranchRoles.Branch) { Assert.True(day.CanOrder); Assert.Null(day.OrderedBranchCount); }
            else { Assert.False(day.CanOrder); Assert.Equal(0, day.OrderedBranchCount); }
        }
    }

    [Fact]
    public async Task AdminSearch_FiltersByNameOrCode_NormalizesArabicLetters()
    {
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        var all = await svc.SearchItemsAsync(Admin(), null);
        Assert.Equal(3, all.Total);
        Assert.Equal(StaffMealWh, all.StaffMealFacilityId);
        Assert.Equal(new[] { 102 }, (await svc.SearchItemsAsync(Admin(), "قورمه")).Items.Select(i => i.ItemId));
        Assert.Equal(new[] { 103 }, (await svc.SearchItemsAsync(Admin(), "کباب کوبیده")).Items.Select(i => i.ItemId));
        Assert.Equal(new[] { 101 }, (await svc.SearchItemsAsync(Admin(), "101")).Items.Select(i => i.ItemId));
        Assert.Empty((await svc.SearchItemsAsync(Admin(), "پیتزا")).Items);
    }

    [Fact]
    public async Task AdminSearch_FallsBackToAnyBranchProfile_ElseClearError()
    {
        using (var db = NewDb())
        {
            var resolver = new Resolver(onlyFacility: 44);
            var factory = new Factory(new FakeErp());
            await Svc(db, new FakeErp(), resolver: resolver, factory: factory).SearchItemsAsync(Admin(), "");
            Assert.Equal(new[] { "branch-erp-44" }, factory.Usernames);
        }
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, new FakeErp(), resolver: new Resolver(onlyFacility: -1)).SearchItemsAsync(Admin(), ""), 400, "no_erp_credentials");
            Assert.Equal(StaffMealService.NoReaderCredentialsMessage, ex.Message);
        }
    }

    [Fact]
    public async Task AdminAdd_Duplicate_NotInWarehouse_PastDay_Refused()
    {
        await AssignTwo();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 101 }), 400, "already_assigned");
        await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 999 }), 400, "not_in_warehouse");
        await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Today.AddDays(-1), ItemId = 103 }), 400, "past_date");
        await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { ItemId = 103 }), 400, "date_missing");
        // امروز مجاز است
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Today, ItemId = 103 });
        Assert.Equal(3, NewDb().StaffMealMenuItems.Count());
    }

    [Fact]
    public async Task AdminRemove_RemovesDish_UnknownIs404()
    {
        await AssignTwo();
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        var id = db.StaffMealMenuItems.Single(m => m.ItemId == 101).Id;
        await svc.RemoveMenuItemAsync(Admin(), id);
        Assert.Equal(new[] { 102 }, NewDb().StaffMealMenuItems.Select(m => m.ItemId).ToArray());
        await Refuses(() => svc.RemoveMenuItemAsync(Admin(), id), 404, "not_found");
    }

    // ------------------------------------------------------------------ سفارش شعبه

    [Fact]
    public async Task Acceptance_TwoBranchesOrder_TwoPosts_ExactBodies_EachSeesOwnRef()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-11"));
        erp.PostResults.Enqueue(PostOk("ISS-44"));
        Factory factory;
        using (var db = NewDb())
        {
            factory = new Factory(erp);
            var svc = Svc(db, erp, factory: factory);
            var r11 = await svc.OrderAsync(Clerk(11), Req(11, Future, (101, 5m), (102, 3.5m)));
            Assert.Equal("ISS-11", r11.Order.ErpReferenceNo);
            Assert.Equal("Issued", r11.Order.Status);
            Assert.Contains("ISS-11", r11.Message);
        }
        using (var db = NewDb())
        {
            var r44 = await Svc(db, erp, factory: factory).OrderAsync(Clerk(44), Req(44, Future, (101, 2m), (102, 0m)));
            Assert.Equal("ISS-44", r44.Order.ErpReferenceNo);
            Assert.Single(r44.Order.Lines);
        }

        Assert.Equal(new[] { "issuances", "issuances" }, erp.Posts);
        AssertBody(erp.Bodies[0], 11, Future, (101, 5m), (102, 3.5m));
        AssertBody(erp.Bodies[1], 44, Future, (101, 2m));
        // اعتبار ERP خود کاربر شعبه
        Assert.Equal(new[] { "erp-user-11", "erp-user-44" }, factory.Usernames);

        foreach (var (fac, refNo) in new[] { (11, "ISS-11"), (44, "ISS-44") })
        {
            using var db = NewDb();
            var day = (await Svc(db, new FakeErp()).GetWeekAsync(Clerk(fac), Future)).Days.Single(d => d.Date == Future);
            Assert.Equal(refNo, day.MyOrder!.ErpReferenceNo);
            Assert.Equal(new[] { refNo }, day.MyOrders!.Select(o => o.ErpReferenceNo));
            Assert.Equal(1, day.MyOrder.Seq);
            // حواله صادر شد → سفارش تکمیلی باز است
            Assert.True(day.CanOrder);
            Assert.True(day.CanOrderMore);
        }
        using (var db = NewDb())
        {
            var day = (await Svc(db, new FakeErp()).GetWeekAsync(Admin(), Future)).Days.Single(d => d.Date == Future);
            Assert.Equal(2, day.OrderedBranchCount);
            Assert.Equal(2, day.IssuedOrderCount);
            Assert.Equal(new[] { "ISS-11", "ISS-44" }, day.Orders!.Select(o => o.ErpReferenceNo).OrderBy(x => x));
        }
        var saved = NewDb().StaffMealOrders.Include(o => o.Lines).Single(o => o.FacilityId == 11);
        Assert.Equal(StaffMealOrderStatus.Issued, saved.Status);
        Assert.Equal(StaffMealWh, saved.SourceFacilityId);
        Assert.NotNull(saved.IssuedAt);
        Assert.Equal(2, saved.Lines.Count);
    }

    [Fact]
    public async Task Today_IsOrderable()
    {
        await AssignTwo(Today);
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-T"));
        using var db = NewDb();
        var r = await Svc(db, erp).OrderAsync(Clerk(), Req(11, Today, (101, 1m)));
        Assert.Equal("ISS-T", r.Order.ErpReferenceNo);
        AssertBody(erp.Bodies.Single(), 11, Today, (101, 1m));
    }

    [Fact]
    public async Task ZeroQuantities_400_NothingPosted()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp);
        var ex = await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 0m), (102, 0.0001m))), 400, "nothing_to_order");
        Assert.Equal(StaffMealService.NothingToOrderMessage, ex.Message);
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future)), 400, "nothing_to_order");
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, -1m))), 400, "negative_qty");
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 1m), (101, 2m))), 400, "duplicate_item");
        Assert.Empty(erp.Posts);
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
    }

    [Fact]
    public async Task PastDay_ViewOnly_Order400()
    {
        var past = Today.AddDays(-1);
        using (var db = NewDb())
        {
            db.StaffMealMenuItems.Add(new StaffMealMenuItem { Date = past, ItemId = 101, ItemName = "چلو مرغ", UnitId = 9, UnitTitle = "پرس" });
            db.SaveChanges();
        }
        var erp = new FakeErp();
        using var db2 = NewDb();
        var svc = Svc(db2, erp);
        var day = (await svc.GetWeekAsync(Clerk(), past)).Days.Single(d => d.Date == past);
        Assert.True(day.IsPast);
        Assert.False(day.CanOrder);
        Assert.Single(day.Dishes);
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, past, (101, 1m))), 400, "past_date");
        await Refuses(() => svc.OrderAsync(Clerk(), new StaffMealOrderRequest { FacilityId = 11, Lines = { new StaffMealOrderLineRequest { ItemId = 101, Qty = 1 } } }), 400, "date_missing");
        Assert.Empty(erp.Posts);
        // ادمین هم روز گذشته را ویرایش نمی‌کند
        await Refuses(() => svc.RemoveMenuItemAsync(Admin(), NewDb().StaffMealMenuItems.Single().Id), 400, "past_date");
    }

    // ------------------------------------------------------------------ سفارش تکمیلی (۲۰۲۶-۱۱-۰۷)

    /// <summary>
    /// (جایگزین AlreadyOrdered_Locked_400WithRef_NoSecondPost) معیار پذیرش: بعد از حواله‌ی صادرشده، سفارش تکمیلی دقیقاً یک POST دیگر
    /// با همان مبدأ/مقصد/تاریخ/purpose 7 و ردیف جدا با Seq 2؛ روز هر دو شماره را نشان می‌دهد؛ ردیف اول دست نمی‌خورد.
    /// </summary>
    [Fact]
    public async Task Supplementary_AfterIssued_ExactlyOneMorePost_DayListsBoth()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-1"));
        erp.PostResults.Enqueue(PostOk("ISS-2"));
        using (var db = NewDb()) await Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m)));
        using (var db = NewDb())
        {
            var r = await Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (102, 4m)));
            Assert.Equal("ISS-2", r.Order.ErpReferenceNo);
            Assert.Equal(2, r.Order.Seq);
            Assert.Contains("سفارش تکمیلی", r.Message);
        }
        Assert.Equal(new[] { "issuances", "issuances" }, erp.Posts);
        AssertBody(erp.Bodies[0], 11, Future, (101, 1m));
        AssertBody(erp.Bodies[1], 11, Future, (102, 4m));

        var rows = NewDb().StaffMealOrders.Include(o => o.Lines).OrderBy(o => o.Seq).ToList();
        Assert.Equal(new[] { 1, 2 }, rows.Select(o => o.Seq));
        Assert.Equal(new[] { "ISS-1", "ISS-2" }, rows.Select(o => o.ErpReferenceNo));
        Assert.All(rows, o => { Assert.Equal(StaffMealOrderStatus.Issued, o.Status); Assert.Equal(StaffMealWh, o.SourceFacilityId); });
        Assert.Equal((101, 1m), (rows[0].Lines.Single().ItemId, rows[0].Lines.Single().Qty));
        Assert.Equal((102, 4m), (rows[1].Lines.Single().ItemId, rows[1].Lines.Single().Qty));

        using (var db = NewDb())
        {
            var day = (await Svc(db, new FakeErp()).GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
            Assert.Equal(new[] { "ISS-1", "ISS-2" }, day.MyOrders!.Select(o => o.ErpReferenceNo));
            Assert.Equal(new[] { 1, 2 }, day.MyOrders!.Select(o => o.Seq));
            Assert.Equal("ISS-2", day.MyOrder!.ErpReferenceNo);   // سازگاری: آخرین سفارش
            Assert.True(day.CanOrderMore);
        }
    }

    /// <summary>سفارش Pending/Unknown روز (حتی بعد از یک حواله‌ی صادرشده) سفارش تازه را با ۴۰۹ می‌بندد؛ هیچ POST.</summary>
    [Theory]
    [InlineData(StaffMealOrderStatus.Pending, false, "in_progress")]
    [InlineData(StaffMealOrderStatus.Pending, true, "outcome_unknown")]   // Pending قدیمی‌تر از ۱۵ دقیقه
    [InlineData(StaffMealOrderStatus.Unknown, false, "outcome_unknown")]
    public async Task Supplementary_BlockedByUnresolved_409_NoPost(StaffMealOrderStatus status, bool stale, string code)
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1");
        SeedOrder(11, Future, status, seq: 2, createdAt: stale ? DateTime.UtcNow.AddMinutes(-20) : null);
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp);
        var ex = await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 409, code);
        Assert.Equal(StaffMealService.PreviousUnresolvedMessage, ex.Message);
        Assert.StartsWith("سفارش قبلی این روز هنوز نامشخص است", ex.Message);
        Assert.Empty(erp.Posts);
        Assert.Equal(2, NewDb().StaffMealOrders.Count());
        var day = (await svc.GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
        Assert.False(day.CanOrder);
        Assert.False(day.CanOrderMore);
        Assert.True(day.BlockedByUnresolved);
        Assert.Equal(2, day.MyOrders!.Count);
        // سفارش نامشخص شعبه‌ی ۱۱ مانع شعبه‌ی ۴۴ نیست
        erp.PostResults.Enqueue(PostOk("ISS-44"));
        using var db2 = NewDb();
        var r44 = await Svc(db2, erp).OrderAsync(Clerk(44), Req(44, Future, (101, 1m)));
        Assert.Equal(("ISS-44", 1), (r44.Order.ErpReferenceNo, r44.Order.Seq));
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task Supplementary_ErpRefuses_Seq2Released_Seq1Untouched_RetryAllowed()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1");
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Refused("کالا موجود نیست"));
        erp.PostResults.Enqueue(PostOk("ISS-2"));
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (102, 2m))), 400, "erp_refused");
            Assert.Contains("کالا موجود نیست", ex.Message);
        }
        var left = NewDb().StaffMealOrders.Include(o => o.Lines).Single();
        Assert.Equal((1, "ISS-1", StaffMealOrderStatus.Issued), (left.Seq, left.ErpReferenceNo, left.Status));
        Assert.Single(left.Lines);
        Assert.Equal(1, NewDb().StaffMealOrderLines.Count());
        using (var db = NewDb())
        {
            var r = await Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (102, 2m)));
            Assert.Equal(("ISS-2", 2), (r.Order.ErpReferenceNo, r.Order.Seq));
        }
        Assert.Equal(2, erp.Posts.Count);
    }

    [Fact]
    public async Task Supplementary_Timeout_Seq2Unknown_BlocksThird_Seq1Untouched()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1");
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Timeout());
        using (var db = NewDb())
            await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (101, 1m))));
        var rows = NewDb().StaffMealOrders.OrderBy(o => o.Seq).ToList();
        Assert.Equal(new[] { (1, StaffMealOrderStatus.Issued), (2, StaffMealOrderStatus.Unknown) }, rows.Select(o => (o.Seq, o.Status)));
        using (var db = NewDb())
            await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 409, "outcome_unknown");
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task Supplementary_ConcurrentSameSeq_UniqueIndex_409_NoPost()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1");
        var erp = new FakeErp();
        // درست پیش از درج، «نمونه‌ی دیگر اپ» Seq 2 همین روز را Pending می‌سازد → یکتای FacilityId+Date+Seq
        using var db = NewDb(new SaveHook(1, () => SeedOrder(11, Future, StaffMealOrderStatus.Pending, seq: 2)));
        var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (101, 1m))), 409, "in_progress");
        Assert.Equal(StaffMealService.PreviousUnresolvedMessage, ex.Message);
        Assert.Empty(erp.Posts);
        Assert.Equal(2, NewDb().StaffMealOrders.Count());
    }

    [Fact]
    public async Task Supplementary_ConcurrentWinnerAlreadyIssued_UniqueIndex_409StaleView_NoPost()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1");
        var erp = new FakeErp();
        // رقیب Seq 2 را گرفت و حواله‌اش هم صادر شد → سفارش‌های روز عوض شده
        using var db = NewDb(new SaveHook(1, () => SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-2", seq: 2)));
        var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (101, 1m))), 409, "stale_view");
        Assert.Equal(StaffMealService.StaleViewMessage, ex.Message);
        Assert.Empty(erp.Posts);
        Assert.Equal(2, NewDb().StaffMealOrders.Count());
    }

    /// <summary>ایمنی تکرار: تلاش دوباره بعد از پاسخ گم‌شده / تب دوم / نمای کهنه با KnownOrderCount قدیمی = ۴۰۹ stale_view بدون POST.</summary>
    [Fact]
    public async Task KnownOrderCount_Stale_409_NoPost_Correct_Allowed()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-1"));
        erp.PostResults.Enqueue(PostOk("ISS-2"));
        using (var db = NewDb())
        {
            var svc = Svc(db, erp);
            // سفارش اول با ۰
            Assert.Equal(1, (await svc.OrderAsync(Clerk(), ReqK(0, 11, Future, (101, 1m)))).Order.Seq);
            // همان فرم دوباره ارسال شد (پاسخ اول گم شده بود): هنوز ۰ → رد
            var ex = await Refuses(() => svc.OrderAsync(Clerk(), ReqK(0, 11, Future, (101, 1m))), 409, "stale_view");
            Assert.Equal(StaffMealService.StaleViewMessage, ex.Message);
            // تعداد بیشتر از واقعی هم رد
            await Refuses(() => svc.OrderAsync(Clerk(), ReqK(2, 11, Future, (101, 1m))), 409, "stale_view");
            Assert.Single(erp.Posts);
            // تعداد درست → سفارش تکمیلی
            var r2 = await svc.OrderAsync(Clerk(), ReqK(1, 11, Future, (102, 1m)));
            Assert.Equal(("ISS-2", 2), (r2.Order.ErpReferenceNo, r2.Order.Seq));
        }
        Assert.Equal(2, erp.Posts.Count);
        Assert.Equal(2, NewDb().StaffMealOrders.Count());
        // سفارش اول با تعداد غیرصفر (نمای کهنه‌ای که حذف/آزادسازی را ندیده) هم رد
        using (var db = NewDb())
            await Refuses(() => Svc(db, erp).OrderAsync(Clerk(44), ReqK(1, 44, Future, (101, 1m))), 409, "stale_view");
        Assert.Equal(2, erp.Posts.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnresolvedOf_UnknownTakesPriorityOverPending(bool withIssued)
    {
        await AssignTwo();
        var seq = 1;
        if (withIssued) SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1", seq: seq++);
        SeedOrder(11, Future, StaffMealOrderStatus.Pending, seq: seq++);   // Pending تازه، Seq کمتر
        SeedOrder(11, Future, StaffMealOrderStatus.Unknown, seq: seq++);
        var erp = new FakeErp();
        using var db = NewDb();
        var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), ReqK(seq - 1, 11, Future, (101, 1m))), 409, "outcome_unknown");
        Assert.Equal(withIssued ? StaffMealService.PreviousUnresolvedMessage : StaffMealService.UnknownOutcomeMessage, ex.Message);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Supplementary_AtTodayAndAtOrderHorizon_Allowed()
    {
        var horizon = Today.AddDays(StaffMealService.MaxDaysAhead);
        await AssignTwo(Today);
        await AssignTwo(horizon);
        SeedOrder(11, Today, StaffMealOrderStatus.Issued, "T-1");
        SeedOrder(11, horizon, StaffMealOrderStatus.Issued, "H-1");
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("T-2"));
        erp.PostResults.Enqueue(PostOk("H-2"));
        using var db = NewDb();
        var svc = Svc(db, erp);
        foreach (var date in new[] { Today, horizon })
        {
            var day = (await svc.GetWeekAsync(Clerk(), date)).Days.Single(d => d.Date == date);
            Assert.True(day.CanOrderMore);
            Assert.False(day.BlockedByUnresolved);
        }
        var t = await svc.OrderAsync(Clerk(), ReqK(1, 11, Today, (101, 1m)));
        Assert.Equal(("T-2", 2), (t.Order.ErpReferenceNo, t.Order.Seq));
        var h = await svc.OrderAsync(Clerk(), ReqK(1, 11, horizon, (102, 1m)));
        Assert.Equal(("H-2", 2), (h.Order.ErpReferenceNo, h.Order.Seq));
        AssertBody(erp.Bodies[0], 11, Today, (101, 1m));
        AssertBody(erp.Bodies[1], 11, horizon, (102, 1m));
    }

    [Fact]
    public async Task PastDay_WithOrders_ViewOnly_NoSupplementary()
    {
        var past = Today.AddDays(-1);
        using (var db = NewDb())
        {
            db.StaffMealMenuItems.Add(new StaffMealMenuItem { Date = past, ItemId = 101, ItemName = "چلو مرغ", UnitId = 9, UnitTitle = "پرس" });
            db.SaveChanges();
        }
        SeedOrder(11, past, StaffMealOrderStatus.Issued, "ISS-P1");
        SeedOrder(11, past, StaffMealOrderStatus.Issued, "ISS-P2", seq: 2);
        var erp = new FakeErp();
        using var db2 = NewDb();
        var svc = Svc(db2, erp);
        var day = (await svc.GetWeekAsync(Clerk(), past)).Days.Single(d => d.Date == past);
        Assert.True(day.IsPast);
        Assert.False(day.CanOrder);
        Assert.False(day.CanOrderMore);
        Assert.False(day.BlockedByUnresolved);
        Assert.Equal(new[] { "ISS-P1", "ISS-P2" }, day.MyOrders!.Select(o => o.ErpReferenceNo));
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, past, (101, 1m))), 400, "past_date");
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task Admin_TwoBranches_ThreeIssuances_CountsAndRefs()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "A-1");
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "A-2", seq: 2);
        SeedOrder(44, Future, StaffMealOrderStatus.Issued, "B-1");
        using var db = NewDb();
        var day = (await Svc(db, new FakeErp()).GetWeekAsync(Admin(), Future)).Days.Single(d => d.Date == Future);
        Assert.Equal(2, day.OrderedBranchCount);
        Assert.Equal(3, day.IssuedOrderCount);
        Assert.Equal(0, day.UnresolvedOrderCount);
        // به ترتیب نام شعبه («انبار شعبه تجریش» < «انبار شعبه نیاوران») و Seq
        Assert.Equal(new[] { (11, 1, "A-1"), (11, 2, "A-2"), (44, 1, "B-1") }, day.Orders!.Select(o => (o.FacilityId, o.Seq, o.ErpReferenceNo!)));
        Assert.Null(day.MyOrders);
    }

    [Fact]
    public async Task Resolve_ReleaseUnknownSeq2_OnlyThatRowDeleted_BranchCanOrderAgain()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-1");
        SeedOrder(11, Future, StaffMealOrderStatus.Unknown, seq: 2);
        var id2 = NewDb().StaffMealOrders.Single(o => o.Seq == 2).Id;
        using (var db = NewDb())
        {
            var r = await Svc(db, new FakeErp()).ResolveOrderAsync(Admin(), id2, new ResolveStaffMealOrderRequest { Action = "release" });
            Assert.Equal(2, r.Order.Seq);
        }
        var left = NewDb().StaffMealOrders.Single();
        Assert.Equal((1, "ISS-1"), (left.Seq, left.ErpReferenceNo));
        Assert.Equal(1, NewDb().StaffMealOrderLines.Count());

        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-2b"));
        using (var db = NewDb())
        {
            var day = (await Svc(db, erp).GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
            Assert.True(day.CanOrderMore);
            var r = await Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (101, 1m)));
            Assert.Equal(("ISS-2b", 2), (r.Order.ErpReferenceNo, r.Order.Seq));
        }
    }

    [Fact]
    public async Task ExistingRows_DefaultSeq1_BehaveAsBefore()
    {
        // ردیف قبل از migration (Seq پیش‌فرض ۱)
        await AssignTwo();
        using (var db = NewDb())
        {
            // بدون ستون Seq: پیش‌فرض دیتابیس (۱) اعمال می‌شود
            db.Database.ExecuteSqlRaw("INSERT INTO StaffMealOrders (FacilityId, Date, Status, SourceFacilityId, ErpReferenceNo, CreatedAt) VALUES (11, {0}, 2, 45, 'OLD-1', {1})",
                Future.ToString("yyyy-MM-dd"), DateTime.UtcNow);
        }
        Assert.Equal(1, NewDb().StaffMealOrders.Single().Seq);
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("NEW-2"));
        using (var db = NewDb())
        {
            var day = (await Svc(db, erp).GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
            Assert.Equal(("OLD-1", 1), (day.MyOrder!.ErpReferenceNo, day.MyOrder.Seq));
            Assert.Equal(2, (await Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (101, 1m)))).Order.Seq);
        }
        // یکتای (FacilityId, Date, Seq): Seq تکراری رد می‌شود
        using (var db = NewDb())
        {
            db.StaffMealOrders.Add(new StaffMealOrder { FacilityId = 11, Date = Future, Seq = 1, Status = StaffMealOrderStatus.Issued, SourceFacilityId = StaffMealWh });
            Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        }
    }

    [Fact]
    public async Task DayWithoutMenu_CannotOrder()
    {
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp);
        var day = (await svc.GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
        Assert.Empty(day.Dishes);
        Assert.False(day.CanOrder);
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 400, "no_menu");
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task ItemNotInDayMenu_400()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m), (103, 2m))), 400, "not_in_menu");
        Assert.Empty(erp.Posts);
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
    }

    [Fact]
    public async Task ErpRefuses_NothingLocked_MessageShown_RetryAllowed()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Refused("کالا موجود نیست"));
        erp.PostResults.Enqueue(PostOk("ISS-2"));
        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 400, "erp_refused");
            Assert.Contains("کالا موجود نیست", ex.Message);
        }
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
        Assert.Equal(0, NewDb().StaffMealOrderLines.Count());
        using (var db = NewDb())
        {
            var r = await Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m)));
            Assert.Equal("ISS-2", r.Order.ErpReferenceNo);
        }
        Assert.Equal(2, erp.Posts.Count);
    }

    [Fact]
    public async Task ErpClientError4xx_DefiniteFailure_RowReleased()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Status(400));
        using (var db = NewDb())
            await Assert.ThrowsAsync<NSSemroonBranchApp.Infrastructure.ErpClient.ErpException>(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))));
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("500")]
    [InlineData("504")]
    [InlineData("408")]
    [InlineData("409")]
    public async Task ErpTimeoutOr5xx_MarkedUnknown_RetryBlocked(string kind)
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(kind == "timeout" ? Timeout() : Status(int.Parse(kind)));
        using (var db = NewDb())
            await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))));
        var saved = NewDb().StaffMealOrders.Single();
        Assert.Equal(StaffMealOrderStatus.Unknown, saved.Status);
        Assert.Null(saved.ErpReferenceNo);

        using (var db = NewDb())
        {
            var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 409, "outcome_unknown");
            Assert.Equal(StaffMealService.UnknownOutcomeMessage, ex.Message);
            var day = (await Svc(db, erp).GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
            Assert.Equal("Unknown", day.MyOrder!.Status);
            Assert.Equal("نامشخص — در ERP بررسی شود", day.MyOrder.StatusTitle);
            Assert.False(day.CanOrder);
        }
        Assert.Single(erp.Posts);
    }

    [Fact]
    public async Task Controller_Timeout_504_ErpWriteUnknown()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(Timeout());
        using var db = NewDb();
        var r = await WithUser(new StaffMealController(Svc(db, erp)), Clerk()).Order(Req(11, Future, (101, 1m)));
        Assert.Equal(504, StatusOf(r));
        Assert.Equal(ErpWriteOutcomeUnknownException.Code, Prop(r, "code"));
    }

    [Fact]
    public async Task DishRemovedAfterOrder_IssuedOrderUnchanged()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-3"));
        using (var db = NewDb()) await Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 2m), (102, 3m)));
        using (var db = NewDb())
        {
            var svc = Svc(db, erp);
            foreach (var id in db.StaffMealMenuItems.Select(m => m.Id).ToList()) await svc.RemoveMenuItemAsync(Admin(), id);
        }
        var order = NewDb().StaffMealOrders.Include(o => o.Lines).Single();
        Assert.Equal("ISS-3", order.ErpReferenceNo);
        Assert.Equal(StaffMealOrderStatus.Issued, order.Status);
        Assert.Equal(new[] { ("چلو مرغ", 2m), ("قورمه سبزی", 3m) }, order.Lines.OrderBy(l => l.ItemId).Select(l => (l.ItemName, l.Qty)));
        using (var db = NewDb())
        {
            var day = (await Svc(db, erp).GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
            Assert.Empty(day.Dishes);
            Assert.Equal("ISS-3", day.MyOrder!.ErpReferenceNo);
            Assert.Equal(2, day.MyOrder.Lines.Count);
        }
    }

    [Fact]
    public async Task StaffMealWarehouseNotSet_ClearPersianError()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp, staffMealWh: 0);
        var w = await svc.GetWeekAsync(Clerk(), Future);
        Assert.False(w.StaffMealConfigured);
        var e1 = await Refuses(() => svc.SearchItemsAsync(Admin(), "مرغ"), 400, "staff_meal_not_configured");
        Assert.Equal(StaffMealService.StaffMealNotConfiguredMessage, e1.Message);
        await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 103 }), 400, "staff_meal_not_configured");
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 400, "staff_meal_not_configured");
        Assert.Empty(erp.Gets);
        Assert.Empty(erp.Posts);
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
    }

    [Fact]
    public async Task StaffMealWarehouseIsTheBranch_SameSourceRefused()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        await Refuses(() => Svc(db, erp, staffMealWh: 11).OrderAsync(Clerk(11), Req(11, Future, (101, 1m))), 400, "same_source_destination");
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task BranchWithoutErpCredentials_400_NoPost()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        var clerk = Clerk();
        clerk.ErpPasswordDecrypted = "";
        await Refuses(() => Svc(db, erp).OrderAsync(clerk, Req(11, Future, (101, 1m))), 400, "no_erp_credentials");
        Assert.Empty(erp.Posts);
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
    }

    // ------------------------------------------------------------------ نقش و دسترسی

    [Fact]
    public async Task WrongRole_403()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp);
        // کاربر شعبه → endpointهای ادمین (سرویس هم رد می‌کند؛ برچسب کنترلر جدا بررسی می‌شود)
        await Refuses(() => svc.AddMenuItemAsync(Clerk(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 103 }), 403, "forbidden");
        await Refuses(() => svc.RemoveMenuItemAsync(Clerk(), db.StaffMealMenuItems.First().Id), 403, "forbidden");
        await Refuses(() => svc.SearchItemsAsync(Clerk(), ""), 403, "forbidden");
        // ادمین کل → سفارش (حتی برای یک شعبه‌ی مشخص)
        var ex = await Refuses(() => svc.OrderAsync(Admin(), Req(11, Future, (101, 1m))), 403, "forbidden");
        Assert.Equal(StaffMealService.BranchUserOnlyMessage, ex.Message);
        await Refuses(() => svc.OrderAsync(Admin(), Req(0, Future, (101, 1m))), 403, "forbidden");
        // شعبه‌ی دیگر
        await Refuses(() => svc.OrderAsync(Clerk(44), Req(11, Future, (101, 1m))), 403, "forbidden");
        Assert.Empty(erp.Posts);

        var r = await WithUser(new StaffMealController(svc), Admin()).Order(Req(11, Future, (101, 1m)));
        Assert.Equal(403, StatusOf(r));
    }

    [Fact]
    public void Controller_Attributes_AdminOnlyMenuAndItems_OrderInService()
    {
        var t = typeof(StaffMealController);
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
        foreach (var a in new[] { "Items", "AddMenuItem", "RemoveMenuItem", "RepeatWeek", "ResolveOrder" })
            Assert.Equal(new[] { BranchRoles.SuperAdmin }, Roles(a));
        foreach (var a in new[] { "Week", "Order" })
            Assert.Empty(Roles(a));

        // FacilityScope روی FacilityId بدنه‌ی سفارش
        Assert.Equal(new[] { 44 }, FacilityScopeAttribute.RequestedFacilities(new Dictionary<string, object?> { ["request"] = new StaffMealOrderRequest { FacilityId = 44 } }));
        Assert.False(Clerk(11).CanAccessFacility(44));
    }

    [Fact]
    public async Task SearchUsesCache_SecondCallNoErpRead()
    {
        var erp = new FakeErp();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var svc = new StaffMealService(db, new Factory(erp), new Resolver(), new StubSettings(StaffMealWh), cache, null, () => Today);
        await svc.SearchItemsAsync(Admin(), "مرغ");
        var reads = erp.Gets.Count;
        await svc.SearchItemsAsync(Admin(), "قورمه");
        Assert.Equal(reads, erp.Gets.Count);
    }

    // ------------------------------------------------------------------ ایمنی بازبینی (۲۰۲۶-۱۱-۰۷)

    private void SeedOrder(int facility, DateOnly date, StaffMealOrderStatus status, string? refNo = null, DateTime? createdAt = null, int seq = 1)
    {
        using var db = NewDb();
        db.StaffMealOrders.Add(new StaffMealOrder
        {
            FacilityId = facility, Date = date, Seq = seq, Status = status, SourceFacilityId = StaffMealWh, ErpReferenceNo = refNo,
            CreatedAt = createdAt ?? DateTime.UtcNow,
            Lines = { new StaffMealOrderLine { ItemId = 101, ItemName = "چلو مرغ", UnitId = 9, UnitTitle = "پرس", Qty = 1 } }
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task LimitedScopeAdmin_SeesOnlyAllowedBranchOrdersAndCount()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Issued, "ISS-11");
        SeedOrder(44, Future, StaffMealOrderStatus.Issued, "ISS-44");
        var limited = new CurrentUserInfo { UserId = 2, FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = false, AllowedFacilityIds = new[] { 11 } };
        using var db = NewDb();
        var day = (await Svc(db, new FakeErp()).GetWeekAsync(limited, Future)).Days.Single(d => d.Date == Future);
        Assert.Equal(1, day.OrderedBranchCount);
        Assert.Equal(new[] { 11 }, day.Orders!.Select(o => o.FacilityId));
    }

    [Fact]
    public async Task SentNotSaved_500WithRef_RowEndsIssuedWithRef()
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-9"));
        using (var db = NewDb(new SaveHook(2)))
        {
            var ex = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 500, "sent_not_saved");
            Assert.Equal("ISS-9", ex.ErpReferenceNo);
            Assert.Contains("ISS-9", ex.Message);
        }
        var saved = NewDb().StaffMealOrders.Single();
        Assert.Equal(StaffMealOrderStatus.Issued, saved.Status);
        Assert.Equal("ISS-9", saved.ErpReferenceNo);
        Assert.NotNull(saved.IssuedAt);
    }

    [Fact]
    public async Task SeededFreshPending_409InProgress_NoPost()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Pending);
        var erp = new FakeErp();
        using var db = NewDb();
        var fresh = await Refuses(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 409, "in_progress");
        Assert.Equal(StaffMealService.InProgressMessage, fresh.Message);   // سفارش اول خود کاربر: پیام اصلی، نه «سفارش قبلی»
        Assert.Empty(erp.Posts);
        var day = (await Svc(db, erp).GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future);
        Assert.Equal("Pending", day.MyOrder!.Status);
    }

    [Fact]
    public async Task StalePending_TreatedAsUnknown()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Pending, createdAt: DateTime.UtcNow.AddMinutes(-20));
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp);
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 1m))), 409, "outcome_unknown");
        Assert.Equal("Unknown", (await svc.GetWeekAsync(Clerk(), Future)).Days.Single(d => d.Date == Future).MyOrder!.Status);
        var adminDay = (await svc.GetWeekAsync(Admin(), Future)).Days.Single(d => d.Date == Future);
        Assert.Equal(0, adminDay.OrderedBranchCount);
        Assert.Equal(1, adminDay.UnresolvedOrderCount);
        Assert.Empty(erp.Posts);
    }

    [Theory]
    [InlineData("{\"succeeded\":false}")]
    [InlineData("{\"succeeded\":false,\"error\":{}}")]
    [InlineData("{\"succeeded\":true,\"result\":\"\"}")]
    [InlineData("{\"succeeded\":true,\"result\":null}")]
    [InlineData("{\"succeeded\":true}")]
    [InlineData("not json")]
    public async Task ResponseWithoutReference_Unknown_NeverIssued(string response)
    {
        await AssignTwo();
        var erp = new FakeErp();
        erp.PostResults.Enqueue(() => response);
        using (var db = NewDb())
            await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m))));
        var saved = NewDb().StaffMealOrders.Single();
        Assert.Equal(StaffMealOrderStatus.Unknown, saved.Status);
        Assert.Null(saved.ErpReferenceNo);
    }

    [Fact]
    public async Task ErpClientCreationThrows_NoOrphanPendingRow()
    {
        await AssignTwo();
        using var db = NewDb();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Svc(db, new FakeErp(), factory: new ThrowingFactory()).OrderAsync(Clerk(), Req(11, Future, (101, 1m))));
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
    }

    [Fact]
    public async Task Resolve_IssuedSetsRef_AdminOnly_OnlyUnresolved()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Unknown);
        var id = NewDb().StaffMealOrders.Single().Id;
        using (var db = NewDb())
        {
            var svc = Svc(db, new FakeErp());
            await Refuses(() => svc.ResolveOrderAsync(Clerk(), id, new ResolveStaffMealOrderRequest { Action = "issued", ErpReferenceNo = "X" }), 403, "forbidden");
            await Refuses(() => svc.ResolveOrderAsync(Admin(), id, new ResolveStaffMealOrderRequest { Action = "issued", ErpReferenceNo = "  " }), 400, "ref_missing");
            await Refuses(() => svc.ResolveOrderAsync(Admin(), id, new ResolveStaffMealOrderRequest { Action = "approve" }), 400, "invalid_action");
            await Refuses(() => svc.ResolveOrderAsync(Admin(), 999, new ResolveStaffMealOrderRequest { Action = "release" }), 404, "not_found");
            var r = await svc.ResolveOrderAsync(Admin(), id, new ResolveStaffMealOrderRequest { Action = "issued", ErpReferenceNo = " ISS-M " });
            Assert.Equal("Issued", r.Order.Status);
            Assert.Equal("ISS-M", r.Order.ErpReferenceNo);
        }
        var saved = NewDb().StaffMealOrders.Single();
        Assert.Equal(StaffMealOrderStatus.Issued, saved.Status);
        Assert.Equal("ISS-M", saved.ErpReferenceNo);
        using (var db = NewDb())
        {
            // Issued دیگر روشن‌کردنی نیست
            await Refuses(() => Svc(db, new FakeErp()).ResolveOrderAsync(Admin(), id, new ResolveStaffMealOrderRequest { Action = "release" }), 400, "not_unresolved");
            // روشن شد (Issued) → سفارش تکمیلی باز: حواله‌ی جدا با Seq 2؛ ردیف روشن‌شده دست نمی‌خورد
            var erp = new FakeErp();
            erp.PostResults.Enqueue(PostOk("ISS-N"));
            var r = await Svc(db, erp).OrderAsync(Clerk(), ReqK(1, 11, Future, (101, 1m)));
            Assert.Equal(("ISS-N", 2), (r.Order.ErpReferenceNo, r.Order.Seq));
            Assert.Single(erp.Posts);
        }
        Assert.Equal("ISS-M", NewDb().StaffMealOrders.Single(o => o.Seq == 1).ErpReferenceNo);
    }

    [Fact]
    public async Task Resolve_Release_DeletesRowAndLines_BranchCanOrderAgain()
    {
        await AssignTwo();
        SeedOrder(11, Future, StaffMealOrderStatus.Pending, createdAt: DateTime.UtcNow.AddMinutes(-30));
        var id = NewDb().StaffMealOrders.Single().Id;
        using (var db = NewDb())
            await Svc(db, new FakeErp()).ResolveOrderAsync(Admin(), id, new ResolveStaffMealOrderRequest { Action = "release" });
        Assert.Equal(0, NewDb().StaffMealOrders.Count());
        Assert.Equal(0, NewDb().StaffMealOrderLines.Count());

        var erp = new FakeErp();
        erp.PostResults.Enqueue(PostOk("ISS-R"));
        using (var db = NewDb())
            Assert.Equal("ISS-R", (await Svc(db, erp).OrderAsync(Clerk(), Req(11, Future, (101, 1m)))).Order.ErpReferenceNo);

        // ادمین با دسترسی محدود به شعبه‌ی دیگر = پیدا نشد
        SeedOrder(44, Future, StaffMealOrderStatus.Unknown);
        var id44 = NewDb().StaffMealOrders.Single(o => o.FacilityId == 44).Id;
        var limited = new CurrentUserInfo { UserId = 2, Role = BranchRoles.SuperAdmin, AllowedFacilityIds = new[] { 11 } };
        using (var db = NewDb())
            await Refuses(() => Svc(db, new FakeErp()).ResolveOrderAsync(limited, id44, new ResolveStaffMealOrderRequest { Action = "release" }), 404, "not_found");
    }

    [Fact]
    public async Task Bounds_Qty_DateAhead_WeekStart()
    {
        await AssignTwo();
        var erp = new FakeErp();
        using var db = NewDb();
        var svc = Svc(db, erp);
        var ex = await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Future, (101, 10000.5m))), 400, "qty_too_large");
        Assert.Equal(StaffMealService.QtyTooLargeMessage, ex.Message);
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Today.AddDays(61), (101, 1m))), 400, "date_too_far");
        // تعیین غذای ادمین: افق تا پایان سال شمسی آینده (۱۴۰۶/۱۲/۲۹ = 2028-03-19)؛ سفارش شعبه همچنان ۶۰ روز
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Today.AddDays(60), ItemId = 103 });
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Today.AddDays(61), ItemId = 103 });
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = new DateOnly(2028, 3, 19), ItemId = 103 });
        var far = await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = new DateOnly(2028, 3, 20), ItemId = 103 }), 400, "date_too_far");
        Assert.Equal(StaffMealService.MenuDateTooFarMessage, far.Message);
        // روز ۶۱ غذا دارد ولی سفارش‌پذیر نیست
        await Refuses(() => svc.OrderAsync(Clerk(), Req(11, Today.AddDays(61), (103, 1m))), 400, "date_too_far");
        var w61 = await svc.GetWeekAsync(Clerk(), Today.AddDays(61));
        var d61 = w61.Days.Single(d => d.Date == Today.AddDays(61));
        Assert.Single(d61.Dishes);
        Assert.False(d61.CanOrder);
        var w60 = await svc.GetWeekAsync(Clerk(), Today.AddDays(60));
        Assert.True(w60.Days.Single(d => d.Date == Today.AddDays(60)).CanOrder);
        await Refuses(() => svc.GetWeekAsync(Clerk(), new DateOnly(1900, 1, 1)), 400, "invalid_date");
        await Refuses(() => svc.GetWeekAsync(Clerk(), new DateOnly(9999, 12, 31)), 400, "invalid_date");
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task ConcurrentDelete_404()
    {
        await AssignTwo();
        var id = NewDb().StaffMealMenuItems.First().Id;
        // درست پیش از ذخیره، «درخواست دیگر» همان ردیف را حذف می‌کند
        using var db = NewDb(new SaveHook(1, () => { using var other = NewDb(); other.StaffMealMenuItems.Where(m => m.Id == id).ExecuteDelete(); }));
        await Refuses(() => Svc(db, new FakeErp()).RemoveMenuItemAsync(Admin(), id), 404, "not_found");
    }

    [Fact]
    public async Task AdminSearch_BadPasswordProfile_FallsThroughToNext()
    {
        var good = new FakeErp();
        var bad = new FakeErp { Get = _ => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("login failed", 401, "") { IsAuthFailure = true } };
        var factory = new MapFactory(u => u == "branch-erp-45" ? bad : good);
        using var db = NewDb();
        var r = await Svc(db, good, factory: factory).SearchItemsAsync(Admin(), "");
        Assert.Equal(3, r.Total);
        Assert.Equal(new[] { "branch-erp-45", "branch-erp-1044" }, factory.Usernames);
    }

    [Fact]
    public async Task AddMenuItem_BypassesSearchCache()
    {
        var erp = new FakeErp();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var db = NewDb();
        var svc = new StaffMealService(db, new Factory(erp), new Resolver(), new StubSettings(StaffMealWh), cache, null, () => Today);
        await svc.SearchItemsAsync(Admin(), "");
        var reads = erp.Gets.Count;
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = Future, ItemId = 101 });
        Assert.True(erp.Gets.Count > reads);
    }

    // ------------------------------------------------------------------ تکرار منوی هفته

    private static readonly string[] Names = { "", "چلو مرغ", "قورمه سبزی", "كباب كوبيده" };

    /// <summary>درج مستقیم ردیف‌های تقویم (بدون ERP و بدون بررسی گذشته/افق) — مثلاً برای هفته‌ی گذشته.</summary>
    private void Seed(DateOnly date, params int[] items)
    {
        using var db = NewDb();
        var sort = db.StaffMealMenuItems.Where(m => m.Date == date).Select(m => (int?)m.SortOrder).Max() ?? -1;
        foreach (var i in items)
            db.StaffMealMenuItems.Add(new StaffMealMenuItem { Date = date, ItemId = 100 + i, ItemName = Names[i], UnitId = 9, UnitTitle = "پرس", SortOrder = ++sort });
        db.SaveChanges();
    }

    private List<int> ItemsOn(DateOnly date)
    {
        using var db = NewDb();
        return db.StaffMealMenuItems.Where(m => m.Date == date).OrderBy(m => m.SortOrder).ThenBy(m => m.Id).Select(m => m.ItemId).ToList();
    }

    private async Task<RepeatWeekResult> Repeat(DateOnly? weekStart, DateOnly? until, FakeErp? erp = null, CurrentUserInfo? user = null, BranchDbContext? db = null)
    {
        var req = new RepeatWeekRequest { WeekStart = weekStart, UntilWeekStart = until };
        if (db != null) return await Svc(db, erp ?? new FakeErp()).RepeatWeekAsync(user ?? Admin(), req);
        using var ctx = NewDb();
        return await Svc(ctx, erp ?? new FakeErp()).RepeatWeekAsync(user ?? Admin(), req);
    }

    [Fact]
    public async Task Repeat_Acceptance_TwoMondayDishes_FourWeeks_OneSkipped_BranchesSeeThem()
    {
        // مبدأ: دوشنبه‌ی امروز (۲۰۲۶-۱۱-۰۹) دو غذا؛ دوشنبه‌ی ۲۰۲۶-۱۱-۲۳ از قبل غذای دیگری دارد
        await AssignTwo(Today);
        Seed(new DateOnly(2026, 11, 23), 3);
        var erp = new FakeErp();

        // هفته‌ی پایان با هر روزی از آن هفته (۲۰۲۶-۱۲-۰۷ دوشنبه → شنبه‌ی ۲۰۲۶-۱۲-۰۵)؛ مبدأ با چهارشنبه‌ی همان هفته
        var r = await Repeat(Future, new DateOnly(2026, 12, 7), erp);
        Assert.Equal(3, r.FilledDays);
        Assert.Equal(1, r.SkippedDays);
        Assert.Equal(4, r.Weeks);
        Assert.Equal(new DateOnly(2026, 12, 5), r.UntilWeekStart);
        Assert.Equal(0, r.OutOfRangeDays);
        Assert.Equal("3 روز پر شد؛ 1 روز چون غذا داشت دست نخورد؛ 0 روز گذشته یا بیرون از بازه‌ی مجاز لمس نشد (4 هفته، تا هفته‌ی 1405/09/14 تا 1405/09/20).", r.Message);
        Assert.Empty(erp.Gets);
        Assert.Empty(erp.Posts);

        foreach (var monday in new[] { new DateOnly(2026, 11, 16), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 7) })
            Assert.Equal(new[] { 101, 102 }, ItemsOn(monday));
        Assert.Equal(new[] { 103 }, ItemsOn(new DateOnly(2026, 11, 23)));
        // فقط دوشنبه‌ها؛ هفته‌ی مبدأ و بعد از هفته‌ی پایان دست نخورده
        using (var db = NewDb())
        {
            Assert.Equal(2 + 1 + 6, db.StaffMealMenuItems.Count());
            Assert.All(db.StaffMealMenuItems.ToList(), m => Assert.Equal(DayOfWeek.Monday, m.Date.DayOfWeek));
        }

        // شعبه همان غذا را با نام/واحد می‌بیند و می‌تواند سفارش دهد
        using (var db = NewDb())
        {
            var w = await Svc(db, new FakeErp()).GetWeekAsync(Clerk(), new DateOnly(2026, 11, 16));
            var day = w.Days.Single(d => d.Date == new DateOnly(2026, 11, 16));
            Assert.Equal(new[] { "چلو مرغ", "قورمه سبزی" }, day.Dishes.Select(d => d.ItemName));
            Assert.All(day.Dishes, d => { Assert.Equal(9, d.UnitId); Assert.Equal("پرس", d.UnitTitle); });
            Assert.True(day.CanOrder);
        }
    }

    [Fact]
    public async Task Repeat_HappyPath_DefaultUntilYearEnd_SaturdayToThursday()
    {
        // مبدأ: هفته‌ی بعد (۲۰۲۶-۱۱-۱۴) شنبه تا پنجشنبه یک غذا؛ جمعه خالی
        var source = new DateOnly(2026, 11, 14);
        for (var k = 0; k < 6; k++) Seed(source.AddDays(k), 1);
        var r = await Repeat(source, null);
        // پیش‌فرض: هفته‌ی ۱۴۰۵/۱۲/۲۹ (2027-03-20، خودش شنبه)
        Assert.Equal(new DateOnly(2027, 3, 20), r.UntilWeekStart);
        Assert.Equal(18, r.Weeks);
        Assert.Equal(18 * 6, r.FilledDays);
        Assert.Equal(0, r.SkippedDays);
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2027, 3, 20)));
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2027, 3, 25)));   // پنجشنبه‌ی هفته‌ی آخر
        Assert.Empty(ItemsOn(new DateOnly(2027, 3, 26)));                  // جمعه
        Assert.Empty(ItemsOn(new DateOnly(2027, 3, 27)));                  // بعد از هفته‌ی پایان
        using var db = NewDb();
        Assert.Equal(6 + 18 * 6, db.StaffMealMenuItems.Count());
        Assert.DoesNotContain(db.StaffMealMenuItems.ToList(), m => m.Date.DayOfWeek == DayOfWeek.Friday);
    }

    [Fact]
    public async Task Repeat_CopiesNameUnitAndOrder_FromSourceRows()
    {
        // ترتیب مبدأ: ۱۰۲ بعد ۱۰۱ (ترتیب افزودن) — مقصد همان ترتیب؛ نام/واحد از ردیف مبدأ (نه ERP)
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 2, 1);
        using (var db = NewDb())
        {
            var row = db.StaffMealMenuItems.Single(m => m.ItemId == 101);
            row.ItemName = "نام قدیمی";
            row.UnitTitle = "عدد";
            db.SaveChanges();
        }
        var erp = new FakeErp();
        await Repeat(source, source.AddDays(7), erp);
        Assert.Empty(erp.Gets);
        using var check = NewDb();
        var target = check.StaffMealMenuItems.Where(m => m.Date == source.AddDays(7)).OrderBy(m => m.SortOrder).ToList();
        Assert.Equal(new[] { 102, 101 }, target.Select(m => m.ItemId));
        Assert.Equal(new[] { 0, 1 }, target.Select(m => m.SortOrder));
        Assert.Equal("نام قدیمی", target[1].ItemName);
        Assert.Equal("عدد", target[1].UnitTitle);
        Assert.All(target, m => Assert.Equal(1, m.CreatedByUserId));
    }

    [Fact]
    public async Task Repeat_PartlyFilledTargets_Untouched_CountedSkipped()
    {
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1, 2);                 // شنبه
        Seed(source.AddDays(1), 1);         // یکشنبه
        Seed(source.AddDays(7), 3);         // شنبه‌ی هفته‌ی بعد غذای دیگری دارد
        Seed(source.AddDays(14), 1);        // شنبه‌ی دو هفته بعد یکی از همان غذاها را دارد
        var r = await Repeat(source, source.AddDays(14));
        Assert.Equal(2, r.FilledDays);      // دو یکشنبه
        Assert.Equal(2, r.SkippedDays);     // دو شنبه
        Assert.Equal(new[] { 103 }, ItemsOn(source.AddDays(7)));
        Assert.Equal(new[] { 101 }, ItemsOn(source.AddDays(14)));
        Assert.Equal(new[] { 101 }, ItemsOn(source.AddDays(8)));
        Assert.Equal(new[] { 101 }, ItemsOn(source.AddDays(15)));
    }

    [Fact]
    public async Task Repeat_EmptySource_400()
    {
        Seed(new DateOnly(2026, 11, 21), 1);   // هفته‌ی دیگر غذا دارد؛ هفته‌ی مبدأ نه
        var ex = await Refuses(() => Repeat(new DateOnly(2026, 11, 14), null), 400, "empty_source");
        Assert.Equal(StaffMealService.RepeatEmptySourceMessage, ex.Message);
        Assert.Equal("این هفته غذایی ندارد.", ex.Message);
    }

    [Fact]
    public async Task Repeat_UntilNotAfterSource_400_MissingWeek_400()
    {
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1);
        await Refuses(() => Repeat(source, source), 400, "until_before_next");
        await Refuses(() => Repeat(source, source.AddDays(6)), 400, "until_before_next");   // جمعه‌ی همان هفته
        await Refuses(() => Repeat(source, source.AddDays(-7)), 400, "until_before_next");
        await Refuses(() => Repeat(null, source.AddDays(7)), 400, "date_missing");
        await Refuses(() => Repeat(new DateOnly(1900, 1, 1), null), 400, "invalid_date");
        await Refuses(() => Repeat(source, new DateOnly(9999, 1, 1)), 400, "invalid_date");
        Assert.Single(ItemsOn(source));
        using var db = NewDb();
        Assert.Equal(1, db.StaffMealMenuItems.Count());
    }

    [Fact]
    public async Task Repeat_UntilBeyondNextYearEnd_400_HorizonWeekClipped()
    {
        // افق: ۱۴۰۶/۱۲/۲۹ = 2028-03-19 (یکشنبه)؛ هفته‌ی آن = شنبه 2028-03-18
        Assert.Equal(new DateOnly(2028, 3, 19), StaffMealService.MenuHorizon(Today));
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1);
        Seed(source.AddDays(1), 1);
        Seed(source.AddDays(2), 1);
        var ex = await Refuses(() => Repeat(source, new DateOnly(2028, 3, 25)), 400, "date_too_far");
        Assert.Equal(StaffMealService.RepeatUntilTooFarMessage, ex.Message);
        using (var db = NewDb()) Assert.Equal(3, db.StaffMealMenuItems.Count());

        // هفته‌ی افق مجاز است ولی روزهای بعد از افق پر نمی‌شوند
        var r = await Repeat(source, new DateOnly(2028, 3, 18));
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2028, 3, 18)));
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2028, 3, 19)));
        Assert.Empty(ItemsOn(new DateOnly(2028, 3, 20)));
        Assert.Equal(r.Weeks * 3 - 1, r.FilledDays);
        Assert.Equal(1, r.OutOfRangeDays);   // دوشنبه 2028-03-20
        using (var db = NewDb()) Assert.DoesNotContain(db.StaffMealMenuItems.ToList(), m => m.Date > new DateOnly(2028, 3, 19));
    }

    [Fact]
    public async Task Repeat_PastSourceWeek_PastTargetDaysNeverTouched()
    {
        // مبدأ: هفته‌ی گذشته (۲۰۲۶-۱۰-۳۱) هر هفت روز؛ مقصد: هفته‌ی جاری که شنبه/یکشنبه‌اش گذشته
        var source = new DateOnly(2026, 10, 31);
        for (var k = 0; k < 7; k++) Seed(source.AddDays(k), 1);
        var r = await Repeat(source, new DateOnly(2026, 11, 7));
        Assert.Equal(5, r.FilledDays);
        Assert.Equal(0, r.SkippedDays);
        Assert.Equal(2, r.OutOfRangeDays);
        Assert.Equal(1, r.Weeks);
        Assert.Empty(ItemsOn(new DateOnly(2026, 11, 7)));
        Assert.Empty(ItemsOn(new DateOnly(2026, 11, 8)));
        Assert.Equal(new[] { 101 }, ItemsOn(Today));
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2026, 11, 13)));
    }

    [Fact]
    public async Task Repeat_PastSourceWeek_DefaultUntil_OutOfRangeCounted_NothingWrittenForPastDays()
    {
        // مبدأ: هفته‌ی گذشته (۲۰۲۶-۱۰-۳۱) هر هفت روز؛ پیش‌فرض پایان = هفته‌ی 2027-03-20 (۲۰ هفته‌ی مقصد)
        var source = new DateOnly(2026, 10, 31);
        for (var k = 0; k < 7; k++) Seed(source.AddDays(k), 1);
        var r = await Repeat(source, null);
        Assert.Equal(new DateOnly(2027, 3, 20), r.UntilWeekStart);
        Assert.Equal(20, r.Weeks);
        Assert.Equal(2, r.OutOfRangeDays);          // شنبه/یکشنبه‌ی هفته‌ی جاری
        Assert.Equal(20 * 7 - 2, r.FilledDays);
        Assert.Equal(0, r.SkippedDays);
        Assert.Equal(StaffMealService.RepeatMessage(138, 0, 2, 20, new DateOnly(2027, 3, 20)), r.Message);
        using var db = NewDb();
        // هیچ ردیف تازه‌ای برای روزهای گذشته نوشته نشد (فقط ۷ ردیف مبدأ پیش از امروز)
        Assert.Equal(7, db.StaffMealMenuItems.Count(m => m.Date < Today));
        Assert.Equal(7 + 138, db.StaffMealMenuItems.Count());
    }

    [Fact]
    public async Task Repeat_WeeksCountOnlyWeeksWithInRangeDays()
    {
        // مبدأ دو هفته پیش فقط شنبه؛ مقصد: هفته‌ی قبل و هفته‌ی جاری که شنبه‌شان گذشته → هیچ هفته‌ای در بازه نیست
        var source = new DateOnly(2026, 10, 24);
        Seed(source, 1);
        var r = await Repeat(source, new DateOnly(2026, 11, 7));
        Assert.Equal(0, r.Weeks);
        Assert.Equal(0, r.FilledDays);
        Assert.Equal(2, r.OutOfRangeDays);
        using var db = NewDb();
        Assert.Equal(1, db.StaffMealMenuItems.Count());
    }

    [Fact]
    public async Task Repeat_SourceWeekCrossingEsfandToFarvardin_DefaultUntilIsNextYearEnd()
    {
        // هفته‌ی 2027-03-20: شنبه ۱۴۰۵/۱۲/۲۹، یکشنبه ۱۴۰۶/۰۱/۰۱، دوشنبه ۱۴۰۶/۰۱/۰۲
        var source = new DateOnly(2027, 3, 20);
        Assert.Equal("1405/12/29", StaffMealService.Jalali(source));
        Assert.Equal("1406/01/01", StaffMealService.Jalali(source.AddDays(1)));
        Assert.Equal(new DateOnly(2028, 3, 18), StaffMealService.DefaultUntilWeekStart(source));
        Assert.Equal(new DateOnly(2028, 3, 18), StaffMealService.DefaultUntilWeekStart(source.AddDays(3)));
        using (var db = NewDb())
        {
            var w = await Svc(db, new FakeErp()).GetWeekAsync(Admin(), source);
            Assert.Equal(new DateOnly(2028, 3, 18), w.YearEndWeekStart);
        }

        Seed(source, 1);
        Seed(source.AddDays(1), 2);
        Seed(source.AddDays(2), 3);
        var r = await Repeat(source, null);
        // پیش‌فرض: هفته‌ی ۱۴۰۶/۱۲/۲۹ (2028-03-19، یکشنبه) = شنبه 2028-03-18؛ دوشنبه 2028-03-20 بعد از افق
        Assert.Equal(new DateOnly(2028, 3, 18), r.UntilWeekStart);
        Assert.Equal(52, r.Weeks);
        Assert.Equal(52 * 3 - 1, r.FilledDays);
        Assert.Equal(1, r.OutOfRangeDays);
        Assert.Equal(0, r.SkippedDays);
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2027, 3, 27)));
        Assert.Equal(new[] { 102 }, ItemsOn(new DateOnly(2027, 3, 28)));
        Assert.Equal(new[] { 101 }, ItemsOn(new DateOnly(2028, 3, 18)));
        Assert.Equal(new[] { 102 }, ItemsOn(new DateOnly(2028, 3, 19)));
        Assert.Empty(ItemsOn(new DateOnly(2028, 3, 20)));
    }

    [Fact]
    public async Task Repeat_SourceWeekBeyondHorizon_OwnMessage()
    {
        var ex = await Refuses(() => Repeat(new DateOnly(2028, 3, 25), null), 400, "source_too_far");
        Assert.Equal(StaffMealService.RepeatSourceTooFarMessage, ex.Message);
        ex = await Refuses(() => Repeat(new DateOnly(2028, 3, 25), new DateOnly(2028, 4, 1)), 400, "source_too_far");
        Assert.Equal(StaffMealService.RepeatSourceTooFarMessage, ex.Message);
    }

    [Fact]
    public async Task Repeat_Controller_NullBody_400DateMissing()
    {
        using var db = NewDb();
        var res = await WithUser(new StaffMealController(Svc(db, new FakeErp())), Admin()).RepeatWeek(null);
        Assert.Equal(400, StatusOf(res));
        Assert.Equal("date_missing", Prop(res, "code"));
    }

    [Fact]
    public async Task Week_ExposesMenuAndOrderHorizon()
    {
        using var db = NewDb();
        var w = await Svc(db, new FakeErp()).GetWeekAsync(Admin(), null);
        Assert.Equal(new DateOnly(2028, 3, 19), w.MenuHorizon);
        Assert.Equal(Today.AddDays(60), w.OrderHorizon);
    }

    /// <summary>سطح جداسازی تراکنش‌هایی که باز می‌شوند.</summary>
    private sealed class TxSpy : Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
    {
        public readonly List<System.Data.IsolationLevel> Levels = new();
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(
            System.Data.Common.DbConnection connection, Microsoft.EntityFrameworkCore.Diagnostics.TransactionStartingEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbTransaction> result, CancellationToken cancellationToken = default)
        {
            Levels.Add(eventData.IsolationLevel);
            return base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Repeat_OccupancyReadAndInsert_InOneSerializableTransaction()
    {
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1);
        var spy = new TxSpy();
        using var db = NewDb(spy);
        var r = await Repeat(source, source.AddDays(7), db: db);
        Assert.Equal(1, r.FilledDays);
        Assert.Equal(new[] { System.Data.IsolationLevel.Serializable }, spy.Levels);
    }

    [Fact]
    public async Task Repeat_EditAfterCopy_WorksLikeAnyDay()
    {
        var source = new DateOnly(2026, 11, 14);
        await AssignTwo(source);
        await Repeat(source, source.AddDays(7));
        var copied = source.AddDays(7);
        using var db = NewDb();
        var svc = Svc(db, new FakeErp());
        var id101 = db.StaffMealMenuItems.Single(m => m.Date == copied && m.ItemId == 101).Id;
        await svc.RemoveMenuItemAsync(Admin(), id101);
        await svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = copied, ItemId = 103 });
        await Refuses(() => svc.AddMenuItemAsync(Admin(), new AddStaffMealMenuItemRequest { Date = copied, ItemId = 102 }), 400, "already_assigned");
        Assert.Equal(new[] { 102, 103 }, ItemsOn(copied));
        Assert.Equal(new[] { 101, 102 }, ItemsOn(source));   // مبدأ دست نخورد
    }

    [Fact]
    public async Task Repeat_NonAdmin_403()
    {
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1);
        var ex = await Refuses(() => Repeat(source, null, user: Clerk()), 403, "forbidden");
        Assert.Equal(StaffMealService.SuperAdminOnlyMessage, ex.Message);
        using (var db = NewDb()) Assert.Equal(1, db.StaffMealMenuItems.Count());

        using var ctx = NewDb();
        var res = await WithUser(new StaffMealController(Svc(ctx, new FakeErp())), Clerk())
            .RepeatWeek(new RepeatWeekRequest { WeekStart = source });
        Assert.Equal(403, StatusOf(res));
        var empty = await WithUser(new StaffMealController(Svc(ctx, new FakeErp())), Admin())
            .RepeatWeek(new RepeatWeekRequest { WeekStart = new DateOnly(2026, 11, 21) });
        Assert.Equal(400, StatusOf(empty));
        Assert.Equal("empty_source", Prop(empty, "code"));
    }

    [Fact]
    public async Task Repeat_ExistingOrders_Unchanged_DayWithDishesSkipped()
    {
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1, 2);
        Seed(source.AddDays(1), 1);
        var withDish = source.AddDays(7);       // شنبه‌ی بعد: غذا + سفارش
        var noDish = source.AddDays(8);         // یکشنبه‌ی بعد: سفارش هست ولی غذایش بعداً حذف شد
        Seed(withDish, 3);
        using (var db = NewDb())
        {
            foreach (var d in new[] { withDish, noDish })
            {
                var o = new StaffMealOrder { FacilityId = 11, Date = d, Status = StaffMealOrderStatus.Issued, SourceFacilityId = StaffMealWh, ErpReferenceNo = "R-" + d.Day, CreatedAt = DateTime.UtcNow, IssuedAt = DateTime.UtcNow };
                o.Lines.Add(new StaffMealOrderLine { ItemId = 103, ItemName = Names[3], UnitId = 9, UnitTitle = "پرس", Qty = 4m });
                db.StaffMealOrders.Add(o);
            }
            db.SaveChanges();
        }
        var erp = new FakeErp();
        var r = await Repeat(source, source.AddDays(7), erp);
        Assert.Equal(1, r.FilledDays);
        Assert.Equal(1, r.SkippedDays);
        Assert.Equal(new[] { 103 }, ItemsOn(withDish));
        Assert.Equal(new[] { 101 }, ItemsOn(noDish));
        Assert.Empty(erp.Posts);
        using var check = NewDb();
        var orders = check.StaffMealOrders.Include(o => o.Lines).OrderBy(o => o.Date).ToList();
        Assert.Equal(2, orders.Count);
        Assert.All(orders, o =>
        {
            Assert.Equal(StaffMealOrderStatus.Issued, o.Status);
            Assert.Equal("R-" + o.Date.Day, o.ErpReferenceNo);
            Assert.Equal((103, 4m), (o.Lines.Single().ItemId, o.Lines.Single().Qty));
        });
    }

    [Fact]
    public async Task Repeat_Atomic_ConcurrentConflict_409_NothingWritten()
    {
        var source = new DateOnly(2026, 11, 14);
        Seed(source, 1);
        Seed(source.AddDays(1), 1);
        // درست پیش از ذخیره، ردیفی با همان غذا در شنبه‌ی دو هفته بعد (داخل همان تراکنش؛ SQLite حافظه‌ای یک اتصال دارد) → یکتای Date+ItemId.
        // در SQL Server همین وضعیت را تراکنش Serializable جلو می‌گیرد؛ این‌جا مسیر 409 و برگشت کامل آزموده می‌شود.
        var clash = source.AddDays(14);
        BranchDbContext? ctx = null;
        using var db = NewDb(new SaveHook(1, () =>
        {
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = (SqliteTransaction)Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(ctx!.Database.CurrentTransaction!);
            cmd.CommandText = "INSERT INTO StaffMealMenuItems (Date, ItemId, ItemName, UnitId, UnitTitle, SortOrder, CreatedAt) VALUES ($d, 101, 'x', 9, 'پرس', 0, $c)";
            cmd.Parameters.AddWithValue("$d", clash.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$c", DateTime.UtcNow);
            cmd.ExecuteNonQuery();
        }));
        ctx = db;
        var ex = await Refuses(() => Repeat(source, source.AddDays(21), db: db), 409, "conflict");
        Assert.Equal(StaffMealService.RepeatConflictMessage, ex.Message);
        using var check = NewDb();
        // تراکنش برگشت خورد: فقط ۲ ردیف مبدأ؛ هیچ ردیف تکرار نوشته نشد
        Assert.Equal(2, check.StaffMealMenuItems.Count());

        // خطای غیر یکتا هم همه یا هیچ
        using var failing = NewDb(new SaveHook(1));
        await Assert.ThrowsAsync<DbUpdateException>(() => Repeat(source, source.AddDays(7), db: failing));
        using var check2 = NewDb();
        Assert.Equal(2, check2.StaffMealMenuItems.Count());
    }

    [Fact]
    public async Task YearEndWeek_Default_ContainsLastDayOfEsfand_IncludingLeapYear()
    {
        // ۱۴۰۵: ۲۹ اسفند = 2027-03-20 (شنبه) → هفته‌ی خودش
        Assert.Equal(new DateOnly(2027, 3, 20), StaffMealService.JalaliYearEnd(Today));
        Assert.Equal(new DateOnly(2027, 3, 20), StaffMealService.YearEndWeekStart(Today));
        // ۱۴۰۳ کبیسه: ۳۰ اسفند = 2025-03-20 (پنجشنبه) → شنبه 2025-03-15
        Assert.Equal(new DateOnly(2025, 3, 20), StaffMealService.JalaliYearEnd(new DateOnly(2024, 6, 1)));
        Assert.Equal(new DateOnly(2025, 3, 15), StaffMealService.YearEndWeekStart(new DateOnly(2024, 6, 1)));
        Assert.Equal(new DateOnly(2025, 3, 20), StaffMealService.JalaliYearEnd(new DateOnly(2025, 3, 20)));
        Assert.Equal("1403/12/30", StaffMealService.Jalali(new DateOnly(2025, 3, 20)));
        // ۱ فروردین ۱۴۰۴ → سال ۱۴۰۴: ۲۹ اسفند = 2026-03-20 (جمعه) → شنبه 2026-03-14
        Assert.Equal(new DateOnly(2026, 3, 14), StaffMealService.YearEndWeekStart(new DateOnly(2025, 3, 21)));
        // ۱۴۰۶: ۲۹ اسفند = 2028-03-19 (یکشنبه) → شنبه 2028-03-18
        Assert.Equal(new DateOnly(2028, 3, 18), StaffMealService.YearEndWeekStart(new DateOnly(2027, 3, 21)));
        foreach (var d in new[] { Today, new DateOnly(2024, 6, 1), new DateOnly(2025, 3, 21), new DateOnly(2027, 3, 21) })
        {
            var ws = StaffMealService.YearEndWeekStart(d);
            var end = StaffMealService.JalaliYearEnd(d);
            Assert.Equal(DayOfWeek.Saturday, ws.DayOfWeek);
            Assert.InRange(end, ws, ws.AddDays(6));
            Assert.EndsWith("/01/01", StaffMealService.Jalali(end.AddDays(1)));
        }

        // تقویم: yearEndWeekStart همان هفته‌ی آخر سال شمسی هفته‌ی نمایش‌داده‌شده
        using var db = NewDb();
        var w = await Svc(db, new FakeErp()).GetWeekAsync(Admin(), null);
        Assert.Equal(new DateOnly(2027, 3, 20), w.YearEndWeekStart);
        var w2 = await Svc(db, new FakeErp()).GetWeekAsync(Admin(), new DateOnly(2027, 4, 1));
        Assert.Equal(new DateOnly(2028, 3, 18), w2.YearEndWeekStart);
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
