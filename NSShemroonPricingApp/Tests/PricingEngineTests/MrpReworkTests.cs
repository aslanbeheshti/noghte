using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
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
/// بازطراحی MRP: خواندن همه‌ی صفحه‌های موجودی ERP، جدول کالاهای انبار شعبه، ذخیره‌ی گروهی Safety Stock،
/// و پیام روشن برای ادمین بدون شعبه / کاربر بدون اعتبار ERP. هیچ تستی مسیر نوشتن ERP را صدا نمی‌زند
/// (کلاینت جعلی روی POST/PUT استثنا می‌دهد).
/// </summary>
public class MrpReworkTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public MrpReworkTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    // ------------------------------------------------------------------ ERP جعلی (فقط GET)

    private sealed class PagedErp : IErpClient
    {
        private readonly Func<int, string> _page;
        public readonly List<string> Paths = new();
        public PagedErp(Func<int, string> page) { _page = page; }

        public Task<string> GetAsync(string path)
        {
            Paths.Add(path);
            var pageNo = path.Contains("PageNo=") ? int.Parse(path.Split("PageNo=")[1].Split('&')[0]) : 1;
            return Task.FromResult(_page(pageNo));
        }
        public Task<string> PostAsync(string path, object body) => throw new InvalidOperationException("ERP write in test: " + path);
        public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("ERP write in test: " + path);
        public Task<string> PutAsync(string path) => throw new InvalidOperationException("ERP write in test: " + path);
        public Task<string> PostAsync(string path) => throw new InvalidOperationException("ERP write in test: " + path);
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public int Created;
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) { Created++; return _client; }
    }

    /// <summary>صفحه‌ی n با count ردیف؛ شناسه‌ها پشت‌سرهم (۱..). total=null یعنی بدون totalItems.</summary>
    private static string Page(int n, int count, int? total, decimal onHand = 5)
    {
        var start = (n - 1) * BranchInventoryReader.PageSize + 1;
        var items = Enumerable.Range(start, count).Select(id => new Dictionary<string, object>
        {
            ["productFeatureApplicabilityId"] = id,
            ["productTitle"] = "کالا " + id,
            ["unitId"] = 3,
            ["unitTitle"] = "کیلوگرم",
            ["onHandQty"] = onHand
        }).ToList();
        var result = new Dictionary<string, object> { ["items"] = items };
        if (total.HasValue) result["totalItems"] = total.Value;
        return JsonSerializer.Serialize(new { succeeded = true, result });
    }

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private static T WithUser<T>(T controller, CurrentUserInfo user) where T : ControllerBase
    {
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = user;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };
    private static string? Prop(IActionResult r, string name)
        => (r as ObjectResult)?.Value?.GetType().GetProperty(name)?.GetValue(((ObjectResult)r).Value)?.ToString();

    // ------------------------------------------------------------------ صفحه‌بندی ERP

    [Fact]
    public async Task Reader_ReadsAllPages_UntilTotalItems()
    {
        var erp = new PagedErp(n => Page(n, n < 3 ? 500 : 200, 1200));
        var items = await BranchInventoryReader.ReadAllAsync(erp, 11);
        Assert.Equal(1200, items.Count);
        Assert.Equal(3, erp.Paths.Count);
        Assert.Equal("inventory-items?FacilityId=11&PageNo=1&PageSize=500", erp.Paths[0]);
        Assert.Equal("کیلوگرم", items[0].UnitTitle);
        Assert.Equal(1200, items.Select(i => i.ItemId).Distinct().Count());
    }

    [Fact]
    public async Task Reader_WithoutTotal_StopsOnShortPage_AndOnRepeatedPage()
    {
        var erp = new PagedErp(n => Page(n, n < 3 ? 500 : 30, null));
        Assert.Equal(1030, (await BranchInventoryReader.ReadAllAsync(erp, 11)).Count);
        Assert.Equal(3, erp.Paths.Count);

        // ERP که PageNo را نادیده می‌گیرد: همان صفحه‌ی اول دوباره → بدون حلقه‌ی بی‌پایان
        var same = new PagedErp(_ => Page(1, 500, null));
        Assert.Equal(500, (await BranchInventoryReader.ReadAllAsync(same, 11)).Count);
        Assert.Equal(2, same.Paths.Count);

        // succeeded=false → خطای روشن
        var refused = new PagedErp(_ => "{\"succeeded\":false,\"error\":{\"message\":\"no access\"}}");
        var ex = await Assert.ThrowsAsync<ErpRequestFailedException>(() => BranchInventoryReader.ReadAllAsync(refused, 11));
        Assert.Equal("no access", ex.Message);
    }

    [Fact]
    public async Task Run_SeesItemsOnLaterPages_NoFalseShortage()
    {
        using (var db = NewDb())
        {
            db.SafetyStockItems.AddRange(
                new SafetyStockItem { FacilityId = 11, ItemId = 1100, ItemName = "صفحه ۳", MinimumQty = 3, IsActive = true },   // موجود ۵ → کسری ندارد
                new SafetyStockItem { FacilityId = 11, ItemId = 1150, ItemName = "صفحه ۳ ب", MinimumQty = 8, IsActive = true }, // موجود ۵ → کسری ۳
                new SafetyStockItem { FacilityId = 44, ItemId = 1, ItemName = "شعبه‌ی دیگر", MinimumQty = 99, IsActive = true });
            db.SaveChanges();
        }
        var erp = new PagedErp(n => Page(n, n < 3 ? 500 : 200, 1200));
        using (var db = NewDb())
        {
            var result = await new MrpService(new Factory(erp), db).RunAsync(Clerk(), new DateOnly(2026, 10, 12));
            var only = Assert.Single(result.ShortageItems);
            Assert.Equal(1150, only.ItemId);
            Assert.Equal(3, only.ShortageQty);
            Assert.Equal(3, only.UnitId);
            Assert.True(result.CalculationId > 0);
        }
        Assert.All(erp.Paths, p => Assert.StartsWith("inventory-items?FacilityId=11&", p));
    }

    /// <summary>فقط برای تست حذف رسید داخلی: مسیر POST را ثبت می‌کند و پاسخ موفق جعلی می‌دهد (به ERP واقعی وصل نیست).</summary>
    private sealed class RecordingWriteErp : IErpClient
    {
        public readonly List<string> Posts = new();
        public Task<string> GetAsync(string path) => throw new InvalidOperationException("GET not expected: " + path);
        public Task<string> PostAsync(string path, object body) { Posts.Add(path); return Task.FromResult("{\"succeeded\":true,\"result\":\"REF-1\"}"); }
        public Task<string> PostAsync(string path) { Posts.Add(path); return Task.FromResult("{\"succeeded\":true,\"result\":\"REF-1\"}"); }
        public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("PUT not expected: " + path);
        public Task<string> PutAsync(string path) => throw new InvalidOperationException("PUT not expected: " + path);
    }

    private int AddMrpCalc()
    {
        using var db = NewDb();
        var calc = new MrpCalculation
        {
            FacilityId = 11, WorkingDate = new DateOnly(2026, 10, 12), Status = MrpCalculationStatus.Draft, CreatedByUserId = 7,
            Items = { new MrpCalculationItem { ItemId = 5, ItemName = "کالا", UnitId = 3, SafetyStockQty = 8, OnHandQty = 5, ShortageQty = 3 } }
        };
        db.MrpCalculations.Add(calc);
        db.SaveChanges();
        return calc.Id;
    }

    private int AddRequirementCalc()
    {
        using var db = NewDb();
        var calc = new RequirementCalculation
        {
            FacilityId = 11, WorkingDate = new DateOnly(2026, 10, 12), Status = RequirementCalculationStatus.Draft, CreatedByUserId = 7,
            Items = { new RequirementCalculationItem { ItemId = 5, ItemName = "کالا", UnitId = 3, RequiredQty = 8, OnHandQty = 5, ShortageQty = 3 } }
        };
        db.RequirementCalculations.Add(calc);
        db.SaveChanges();
        return calc.Id;
    }

    /// <summary>همان مقادیر بقیه‌ی تست‌ها (مرکزی = نیمه‌ساخته = 1044) تا وضعیت سراسری FacilityIds تغییری نکند.</summary>
    private static void ConfigureFacilities() => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = 1044,
        SemiFinishedWarehouseFacilityId = 1044,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    private const string ReceiptRemovedMessage = "رسید داخلی دیگر پشتیبانی نمی‌شود؛ صفحه را تازه کنید.";

    [Theory]
    [InlineData(IssuanceModes.InternalReceipt)]
    [InlineData("internalreceipt")]
    [InlineData("Bogus")]
    public async Task MrpIssue_UnsupportedMode_FailsWithoutErpWrite_StatusUnchanged(string mode)
    {
        var calcId = AddMrpCalc();
        var erp = new RecordingWriteErp();
        var factory = new Factory(erp);
        using (var db = NewDb())
        {
            var r = await new MrpService(factory, db).IssueAsync(Clerk(), calcId, mode);
            Assert.False(r.Success);
            Assert.Equal(IssuanceModes.UnsupportedModeMessage(mode), r.Message);
        }
        Assert.Empty(erp.Posts);
        Assert.Equal(0, factory.Created);
        using (var db = NewDb())
        {
            var calc = db.MrpCalculations.Single(c => c.Id == calcId);
            Assert.Equal(MrpCalculationStatus.Draft, calc.Status);
            Assert.Null(calc.IssuanceMode);
            Assert.Null(calc.IssuanceReferenceNo);
        }
        Assert.Equal(ReceiptRemovedMessage, IssuanceModes.UnsupportedModeMessage(IssuanceModes.InternalReceipt));
    }

    [Theory]
    [InlineData(IssuanceModes.Issuance)]
    [InlineData("")]
    public async Task MrpIssue_IssuanceOrNoMode_StillCreatesTransferIssuance(string mode)
    {
        ConfigureFacilities(); // گارد انبار مرکزی MRP: بدون مقداردهی، صدور رد می‌شود
        var calcId = AddMrpCalc();
        var erp = new RecordingWriteErp();
        using (var db = NewDb())
        {
            var r = await new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId, mode);
            Assert.True(r.Success);
            Assert.Equal("REF-1", r.IssuanceReferenceNo);
        }
        Assert.Equal(new[] { "issuances" }, erp.Posts);
        using (var db = NewDb())
        {
            var calc = db.MrpCalculations.Single(c => c.Id == calcId);
            Assert.Equal(MrpCalculationStatus.IssuanceCreated, calc.Status);
            Assert.Equal(IssuanceModes.Issuance, calc.IssuanceMode);
        }
    }

    [Fact]
    public async Task MrpIssue_HistoricalInternalReceiptRow_KeepsAlreadyDoneMessage()
    {
        var calcId = AddMrpCalc();
        using (var db = NewDb())
        {
            var calc = db.MrpCalculations.Single(c => c.Id == calcId);
            calc.Status = MrpCalculationStatus.IssuanceCreated;
            calc.IssuanceMode = IssuanceModes.InternalReceipt;
            db.SaveChanges();
        }
        var erp = new RecordingWriteErp();
        using (var db = NewDb())
        {
            var r = await new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId);
            Assert.False(r.Success);
            Assert.Equal("برای این محاسبه قبلاً رسید داخلی ثبت شده است.", r.Message);
        }
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task MrpController_InternalReceiptMode_Returns400_NoServiceCall()
    {
        var spy = new SpyMrp();
        var r = await WithUser(new MrpController(spy), Clerk()).Issue(1, IssuanceModes.InternalReceipt);
        Assert.Equal(400, StatusOf(r));
        Assert.Equal(ReceiptRemovedMessage, Prop(r, "message"));
        Assert.Equal(0, spy.Calls);

        // بدون mode یا Issuance همچنان به سرویس می‌رسد
        Assert.Equal(200, StatusOf(await WithUser(new MrpController(spy), Clerk()).Issue(1)));
        Assert.Equal(200, StatusOf(await WithUser(new MrpController(spy), Clerk()).Issue(1, "issuance")));
        Assert.Equal(2, spy.Calls);
    }

    [Fact]
    public async Task RequirementIssue_InternalReceiptMode_FailsWithoutErpWrite_StatusUnchanged()
    {
        ConfigureFacilities();
        var calcId = AddRequirementCalc();
        var erp = new RecordingWriteErp();
        var factory = new Factory(erp);
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, factory, null!).IssueAsync(Clerk(), calcId, IssuanceModes.InternalReceipt);
            Assert.False(r.Success);
            Assert.Equal(ReceiptRemovedMessage, r.Message);
        }
        Assert.Empty(erp.Posts);
        Assert.Equal(0, factory.Created);
        using (var db = NewDb())
        {
            var calc = db.RequirementCalculations.Single(c => c.Id == calcId);
            Assert.Equal(RequirementCalculationStatus.Draft, calc.Status);
            Assert.Null(calc.IssuanceMode);
            Assert.Null(calc.IssuanceReferenceNo);
        }
    }

    [Theory]
    [InlineData(IssuanceModes.Issuance)]
    [InlineData("")]
    public async Task RequirementIssue_IssuanceOrNoMode_StillCreatesTransferIssuance(string mode)
    {
        ConfigureFacilities();
        var calcId = AddRequirementCalc();
        var erp = new RecordingWriteErp();
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId, mode);
            Assert.True(r.Success);
            Assert.Equal("REF-1", r.IssuanceReferenceNo);
        }
        Assert.Equal(new[] { "issuances" }, erp.Posts);
        using (var db = NewDb())
        {
            var calc = db.RequirementCalculations.Single(c => c.Id == calcId);
            Assert.Equal(RequirementCalculationStatus.IssuanceCreated, calc.Status);
            Assert.Equal(IssuanceModes.Issuance, calc.IssuanceMode);
        }
    }

    private sealed class SpyRequirement : IRequirementCalculationService
    {
        public int Calls;
        public Task<RequirementCalculationRunResultDto> RunAsync(CurrentUserInfo user, RunRequirementCalculationRequest request) => throw new NotSupportedException();
        public bool? LastDryGoods;
        public Task<IssueRequirementResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false) { Calls++; LastDryGoods = dryGoods; return Task.FromResult(new IssueRequirementResultDto { Success = true }); }
        public Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId) => Task.FromResult(Array.Empty<byte>());
    }

    [Fact]
    public async Task RequirementController_InternalReceiptMode_Returns400_NoServiceCall()
    {
        var spy = new SpyRequirement();
        RequirementCalculationController Ctl()
        {
            var c = WithUser(new RequirementCalculationController(new FixedUser(Clerk()), spy), Clerk());
            c.HttpContext.Request.Headers.Authorization = "Bearer t";
            return c;
        }
        var r = await Ctl().Issue(1, IssuanceModes.InternalReceipt);
        Assert.Equal(400, StatusOf(r));
        Assert.Equal(ReceiptRemovedMessage, Prop(r, "message"));
        Assert.Equal(0, spy.Calls);

        Assert.Equal(200, StatusOf(await Ctl().Issue(1)));
        Assert.Equal(1, spy.Calls);
    }

    // ------------------------------------------------------------------ تگ «سفارش‌گذاری بار خشک»: بدنه‌ی اختیاری {dryGoods} در کنترلرها

    [Fact]
    public async Task DryGoodsTag_MrpAndRequirementControllers_PassFlag_MissingBodyMeansNoTag()
    {
        var mrp = new SpyMrp();
        await WithUser(new MrpController(mrp), Clerk()).Issue(1, IssuanceModes.Issuance, new DryGoodsTagRequest { DryGoods = true });
        Assert.True(mrp.LastDryGoods);
        await WithUser(new MrpController(mrp), Clerk()).Issue(1, IssuanceModes.Issuance, new DryGoodsTagRequest());
        Assert.False(mrp.LastDryGoods);
        await WithUser(new MrpController(mrp), Clerk()).Issue(1);
        Assert.False(mrp.LastDryGoods);

        var req = new SpyRequirement();
        RequirementCalculationController Ctl()
        {
            var c = WithUser(new RequirementCalculationController(new FixedUser(Clerk()), req), Clerk());
            c.HttpContext.Request.Headers.Authorization = "Bearer t";
            return c;
        }
        await Ctl().Issue(1, IssuanceModes.Issuance, new DryGoodsTagRequest { DryGoods = true });
        Assert.True(req.LastDryGoods);
        await Ctl().Issue(1);
        Assert.False(req.LastDryGoods);
        // {} ، false و null همه = بدون تگ
        foreach (var body in new[] { new DryGoodsTagRequest(), new DryGoodsTagRequest { DryGoods = false }, new DryGoodsTagRequest { DryGoods = null } })
        {
            req.LastDryGoods = null;
            Assert.Equal(200, StatusOf(await Ctl().Issue(1, IssuanceModes.Issuance, body)));
            Assert.False(req.LastDryGoods);
        }
        await WithUser(new MrpController(mrp), Clerk()).Issue(1, IssuanceModes.Issuance, new DryGoodsTagRequest { DryGoods = null });
        Assert.False(mrp.LastDryGoods);
    }

    /// <summary>هر سه صفحه چک‌باکس «سفارش‌گذاری بار خشک» (پیش‌فرض خاموش) دارند و وضعیتش را با عمل نهایی می‌فرستند و بعد از موفقیت پاک می‌کنند.</summary>
    [Fact]
    public void DryGoodsTag_ThreePages_HaveCheckbox_SentWithFinalAction_ResetAfterSuccess()
    {
        static string Page(string name, [System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
            => File.ReadAllText(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "wwwroot", "branch", name));

        // نشانه‌های پایدار: شناسه‌ی چک‌باکس و برچسب، کلید dryGoods در بدنه، خط راهنمای توضیحات
        var mrp = Page("mrp.html");
        Assert.Contains("id=\"mrpDryGoods\"", mrp);
        Assert.Contains("سفارش‌گذاری بار خشک", mrp);
        Assert.Contains("dryGoods:", mrp);
        Assert.Contains("id=\"mrpDryGoodsHint\"", mrp);
        Assert.Contains("توضیحات حواله در ERP: سفارش گذاری بار خشک", mrp);

        var req = Page("requirement.html");
        Assert.Contains("id=\"requirementDryGoods\"", req);
        Assert.Contains("dryGoods:", req);
        Assert.Contains("id=\"requirementDryGoodsHint\"", req);
        Assert.Contains("id=\"requirementIssueBtn\"", req);
        Assert.Contains("توضیحات حواله در ERP: سفارش گذاری بار خشک", req);

        var order = Page("order.html");
        Assert.Contains("id=\"dryGoods\"", order);
        Assert.Contains("id=\"dryGoodsWrap\"", order);
        Assert.Contains("dryGoods:", order);
        // باز شدن سفارش دیگر تگ را پاک می‌کند (تگ سفارش A با سفارش B نرود)
        var openOrder = order.Substring(order.IndexOf("function openOrder(", StringComparison.Ordinal));
        openOrder = openOrder.Substring(0, openOrder.IndexOf("\n    }", StringComparison.Ordinal));
        Assert.Contains("$('dryGoods').checked = false", openOrder);
        // پیش‌فرض خاموش
        Assert.DoesNotContain("DryGoods\" checked", mrp + req + order);
        Assert.DoesNotContain("id=\"dryGoods\" checked", order);
    }

    /// <summary>کلاینت قدیمی: بدنه‌ی {} یا خالی → بدون تگ؛ پارامتر بدنه روی هر سه endpoint با EmptyBodyBehavior.Allow.</summary>
    [Fact]
    public void DryGoodsTag_OldClientBody_NoTag_AndEmptyBodyAllowedOnAllThreeEndpoints()
    {
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<DryGoodsTagRequest>("{}", web)!.DryGoods);
        // null صریح خطای اعتبارسنجی نمی‌دهد (bool?) و یعنی بدون تگ
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<DryGoodsTagRequest>("{\"dryGoods\":null}", web)!.DryGoods);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<DryGoodsTagRequest>("{\"dryGoods\":false}", web)!.DryGoods);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<DryGoodsTagRequest>("{\"dryGoods\":true}", web)!.DryGoods);

        foreach (var method in new[]
        {
            typeof(MrpController).GetMethod(nameof(MrpController.Issue))!,
            typeof(RequirementCalculationController).GetMethod(nameof(RequirementCalculationController.Issue))!,
            typeof(BranchOrderController).GetMethod(nameof(BranchOrderController.Send))!
        })
        {
            var p = method.GetParameters().Single(x => x.ParameterType == typeof(DryGoodsTagRequest));
            Assert.True(p.HasDefaultValue);
            var fromBody = (Microsoft.AspNetCore.Mvc.FromBodyAttribute)Attribute.GetCustomAttribute(p, typeof(Microsoft.AspNetCore.Mvc.FromBodyAttribute))!;
            Assert.Equal(Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow, fromBody.EmptyBodyBehavior);
        }
    }

    // ------------------------------------------------------------------ TransferController: فقط خطای ERP → ۵۰۲

    private sealed class ThrowingIncoming : ITransferService
    {
        private readonly Exception _ex;
        public ThrowingIncoming(Exception ex) { _ex = ex; }
        public Task<List<IncomingTransferDto>> GetIncomingPendingTransfersAsync(CurrentUserInfo user) => throw _ex;
        public Task<int> CountIncomingPendingTransfersAsync(CurrentUserInfo user) => throw _ex;
        public Task<ReceiveTransferResultDto> ReceiveTransferAsync(CurrentUserInfo user, int issuanceId, ReceiveTransferRequest request) => throw new NotSupportedException();
        public Task<List<ConfirmedReceiptDto>> GetConfirmedReceiptsAsync(CurrentUserInfo user) => throw new NotSupportedException();
    }

    private static TransferController TransferCtl(Exception ex)
    {
        var c = WithUser(new TransferController(new FixedUser(Clerk()), new ThrowingIncoming(ex)), Clerk());
        c.HttpContext.Request.Headers.Authorization = "Bearer t";
        return c;
    }

    [Fact]
    public async Task TransferIncoming_ErpFailure_Returns502()
    {
        var r = await TransferCtl(new HttpRequestException("connection refused")).GetIncoming();
        Assert.Equal(502, StatusOf(r));
        Assert.Equal("erp_unavailable", Prop(r, "code"));
        Assert.Equal(TransferService.IncomingFailureMessage(new HttpRequestException("x")), Prop(r, "message"));

        // تایم‌اوت HttpClient هم خطای ERP است
        Assert.Equal(502, StatusOf(await TransferCtl(new TaskCanceledException()).GetIncoming()));
    }

    [Fact]
    public async Task TransferIncoming_NonErpException_Propagates()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => TransferCtl(new InvalidOperationException("db down")).GetIncoming());
        await Assert.ThrowsAsync<NullReferenceException>(() => TransferCtl(new NullReferenceException()).GetIncoming());
        await Assert.ThrowsAsync<OperationCanceledException>(() => TransferCtl(new OperationCanceledException()).GetIncoming());
    }

    [Fact]
    public async Task Items_MergesErpStockWithSavedSafety_AndKeepsSavedItemsMissingFromErp()
    {
        using (var db = NewDb())
        {
            db.SafetyStockItems.AddRange(
                new SafetyStockItem { FacilityId = 11, ItemId = 2, ItemName = "کالا 2", MinimumQty = 9, IsActive = true },
                new SafetyStockItem { FacilityId = 11, ItemId = 9999, ItemName = "حذف‌شده از ERP", MinimumQty = 4, IsActive = true },
                new SafetyStockItem { FacilityId = 11, ItemId = 3, ItemName = "پاک‌شده", MinimumQty = 1, IsActive = false });
            db.SaveChanges();
        }
        using (var db = NewDb())
        {
            var res = await new MrpService(new Factory(new PagedErp(n => Page(n, 3, 3))), db).GetItemsAsync(Clerk());
            Assert.Equal(3, res.ErpItemCount);
            Assert.Equal(4, res.Items.Count);
            Assert.Equal(9, res.Items.Single(i => i.ItemId == 2).SafetyStockQty);
            Assert.Null(res.Items.Single(i => i.ItemId == 3).SafetyStockQty); // غیرفعال = تنظیم نشده
            var gone = res.Items.Single(i => i.ItemId == 9999);
            Assert.False(gone.InErp);
            Assert.Equal(0, gone.OnHandQty);
            Assert.Equal(4, gone.SafetyStockQty);
        }
    }

    // ------------------------------------------------------------------ اعتبار ERP و شعبه‌ی ۰

    private sealed class SpyMrp : IMrpService
    {
        public int Calls;
        public Exception? Throw;
        public Task<MrpItemsResultDto> GetItemsAsync(CurrentUserInfo user) { Calls++; if (Throw != null) throw Throw; return Task.FromResult(new MrpItemsResultDto { FacilityId = user.FacilityId }); }
        public Task<MrpRunResultDto> RunAsync(CurrentUserInfo user, DateOnly workingDate) { Calls++; if (Throw != null) throw Throw; return Task.FromResult(new MrpRunResultDto()); }
        public bool? LastDryGoods;
        public Task<IssueMrpResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false) { Calls++; LastDryGoods = dryGoods; return Task.FromResult(new IssueMrpResultDto()); }
        public Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId) => Task.FromResult(Array.Empty<byte>());
    }

    [Fact]
    public async Task MissingErpCredentials_ClearPersianMessage_NoErpCall()
    {
        var spy = new SpyMrp();
        var noPass = Clerk(); noPass.ErpPasswordDecrypted = "";
        var noUser = Clerk(); noUser.ErpUsername = " ";

        foreach (var u in new[] { noPass, noUser })
        {
            var c = WithUser(new MrpController(spy), u);
            var r = await c.Items();
            Assert.Equal(400, StatusOf(r));
            Assert.Equal("no_erp_credentials", Prop(r, "code"));
            Assert.Equal(MrpPreconditions.NoErpCredentialsMessage, Prop(r, "message"));
            Assert.Equal(400, StatusOf(await c.Run(new DateOnly(2026, 10, 12))));
            Assert.Equal(400, StatusOf(await c.Issue(1)));
        }
        Assert.Equal(0, spy.Calls);

        // قالب اکسل هم بدون ساختن کلاینت ERP رد می‌شود
        using var db = NewDb();
        var factory = new Factory(new PagedErp(_ => throw new InvalidOperationException()));
        var ss = WithUser(new SafetyStockController(db, new FixedUser(noPass), new SafetyStockExcelService(factory, db)), noPass);
        ss.HttpContext.Request.Headers.Authorization = "Bearer t";
        var tr = await ss.DownloadTemplate();
        Assert.Equal(400, StatusOf(tr));
        Assert.Equal(0, factory.Created);
    }

    [Fact]
    public async Task AdminWithFacilityZero_GetsNoFacilityMessage()
    {
        var spy = new SpyMrp();
        var admin = new CurrentUserInfo { UserId = 1, FacilityId = 0, Role = BranchRoles.SuperAdmin, HasAllFacilityAccess = true, ErpUsername = "a", ErpPasswordDecrypted = "b" };
        var c = WithUser(new MrpController(spy), admin);
        var r = await c.Items();
        Assert.Equal(400, StatusOf(r));
        Assert.Equal("no_facility", Prop(r, "code"));
        Assert.Equal(MrpPreconditions.NoFacilityMessage, Prop(r, "message"));
        Assert.Equal(400, StatusOf(await c.Run(new DateOnly(2026, 10, 12))));
        Assert.Equal(0, spy.Calls);

        // ذخیره‌ی گروهی و تکی برای شعبه‌ی ۰ هم رد می‌شود
        using var db = NewDb();
        var ss = WithUser(new SafetyStockController(db, null!, null!), admin);
        Assert.Equal(400, StatusOf(await ss.SaveBulk(new SaveSafetyStockBulkRequest { FacilityId = 0, Items = new() { new() { ItemId = 1, MinimumQty = 2 } } })));
        Assert.Equal(400, StatusOf(await ss.Save(new SaveSafetyStockRequest { FacilityId = 0, ItemId = 1, MinimumQty = 2 })));
        Assert.Empty(db.SafetyStockItems);
    }

    [Fact]
    public async Task ErpDown_Returns502WithPersianMessage()
    {
        var spy = new SpyMrp { Throw = new HttpRequestException("connection refused 127.0.0.1:9") };
        var r = await WithUser(new MrpController(spy), Clerk()).Items();
        Assert.Equal(502, StatusOf(r));
        Assert.StartsWith(MrpPreconditions.ErpUnavailablePrefix, Prop(r, "message"));
        Assert.DoesNotContain("127.0.0.1", Prop(r, "message"));
    }

    private sealed class FixedUser : ICurrentUserService
    {
        private readonly CurrentUserInfo _u;
        public FixedUser(CurrentUserInfo u) { _u = u; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(_u);
    }

    // ------------------------------------------------------------------ ذخیره‌ی گروهی

    [Fact]
    public async Task Bulk_UpsertsReactivatesAndClears()
    {
        using (var db = NewDb())
        {
            db.SafetyStockItems.AddRange(
                new SafetyStockItem { FacilityId = 11, ItemId = 1, ItemName = "قدیم", MinimumQty = 2, IsActive = true },
                new SafetyStockItem { FacilityId = 11, ItemId = 2, ItemName = "غیرفعال", MinimumQty = 5, IsActive = false },
                new SafetyStockItem { FacilityId = 11, ItemId = 3, ItemName = "پاک‌شونده", MinimumQty = 7, IsActive = true },
                new SafetyStockItem { FacilityId = 11, ItemId = 4, ItemName = "بی‌تغییر", MinimumQty = 1, IsActive = true },
                new SafetyStockItem { FacilityId = 44, ItemId = 1, ItemName = "شعبه‌ی دیگر", MinimumQty = 50, IsActive = true });
            db.SaveChanges();
        }

        using (var db = NewDb())
        {
            var c = WithUser(new SafetyStockController(db, null!, null!), Clerk());
            var r = await c.SaveBulk(new SaveSafetyStockBulkRequest
            {
                FacilityId = 11,
                Items = new()
                {
                    new() { ItemId = 1, ItemName = "جدید", MinimumQty = 10.5m }, // به‌روزرسانی
                    new() { ItemId = 2, ItemName = "غیرفعال", MinimumQty = 0 },   // فعال‌سازی دوباره با ۰
                    new() { ItemId = 3, MinimumQty = null },                      // پاک
                    new() { ItemId = 4, ItemName = "بی‌تغییر", MinimumQty = 1 },  // بی‌تغییر
                    new() { ItemId = 8, ItemName = "تازه", MinimumQty = 3 },      // درج
                    new() { ItemId = 9, MinimumQty = null }                       // پاک‌کردن چیزی که نیست
                }
            });
            Assert.Equal(200, StatusOf(r));
            var dto = (SafetyStockBulkResultDto)((ObjectResult)r).Value!;
            Assert.Equal(3, dto.SavedCount);
            Assert.Equal(1, dto.ClearedCount);
            Assert.Equal(2, dto.UnchangedCount);
        }

        using (var db = NewDb())
        {
            var rows = db.SafetyStockItems.Where(s => s.FacilityId == 11).ToDictionary(s => s.ItemId);
            Assert.Equal(10.5m, rows[1].MinimumQty);
            Assert.Equal("جدید", rows[1].ItemName);
            Assert.True(rows[2].IsActive);
            Assert.Equal(0, rows[2].MinimumQty);
            Assert.False(rows[3].IsActive);
            Assert.Equal(7, rows[3].MinimumQty); // پاک = غیرفعال؛ ردیف حذف نمی‌شود
            Assert.True(rows[8].IsActive);
            Assert.Equal(7, rows[8].CreatedByUserId);
            Assert.False(rows.ContainsKey(9));
            Assert.Equal(50, db.SafetyStockItems.Single(s => s.FacilityId == 44).MinimumQty);
        }

        // ماندگاری: بازدید بعدی همان مقدارها را پیش‌پر می‌کند
        using (var db = NewDb())
        {
            var res = await new MrpService(new Factory(new PagedErp(n => Page(n, 9, 9))), db).GetItemsAsync(Clerk());
            Assert.Equal(10.5m, res.Items.Single(i => i.ItemId == 1).SafetyStockQty);
            Assert.Null(res.Items.Single(i => i.ItemId == 3).SafetyStockQty);
            Assert.Equal(3, res.Items.Single(i => i.ItemId == 8).SafetyStockQty);
        }
    }

    [Fact]
    public async Task Bulk_RejectsNegativeAndBadRows_SavesNothing()
    {
        using var db = NewDb();
        var c = WithUser(new SafetyStockController(db, null!, null!), Clerk());

        var neg = await c.SaveBulk(new SaveSafetyStockBulkRequest
        {
            FacilityId = 11,
            Items = new() { new() { ItemId = 1, MinimumQty = 5 }, new() { ItemId = 2, ItemName = "منفی", MinimumQty = -1 } }
        });
        Assert.Equal(400, StatusOf(neg));
        Assert.Contains("منفی", Prop(neg, "message"));

        Assert.Equal(400, StatusOf(await c.SaveBulk(new SaveSafetyStockBulkRequest { FacilityId = 11, Items = new() { new() { ItemId = 1, MinimumQty = 1 }, new() { ItemId = 1, MinimumQty = 2 } } })));
        Assert.Equal(400, StatusOf(await c.SaveBulk(new SaveSafetyStockBulkRequest { FacilityId = 11, Items = new() { new() { ItemId = 0, MinimumQty = 1 } } })));
        Assert.Equal(400, StatusOf(await c.SaveBulk(new SaveSafetyStockBulkRequest { FacilityId = 11, Items = null })));
        Assert.Empty(db.SafetyStockItems);
    }

    [Fact]
    public async Task Bulk_FacilityScope_FilterAndExplicitCheck()
    {
        // فیلتر FacilityScope روی بدنه‌ی گروهی
        var body = new SaveSafetyStockBulkRequest { FacilityId = 44, Items = new() { new() { ItemId = 1, MinimumQty = 1 } } };
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = Clerk(11);
        var ac = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var ctx = new ActionExecutingContext(ac, new List<IFilterMetadata>(), new Dictionary<string, object?> { ["request"] = body }, new object());
        var ran = false;
        await new FacilityScopeAttribute().OnActionExecutionAsync(ctx, () => { ran = true; return Task.FromResult(new ActionExecutedContext(ac, new List<IFilterMetadata>(), new object())); });
        Assert.False(ran);
        Assert.Equal(403, ((ObjectResult)ctx.Result!).StatusCode);

        // بررسی صریح کنترلر (دفاع دوم) + ادمین محدود
        using var db = NewDb();
        Assert.Equal(403, StatusOf(await WithUser(new SafetyStockController(db, null!, null!), Clerk(11)).SaveBulk(body)));
        var limited = new CurrentUserInfo { UserId = 2, FacilityId = 0, Role = BranchRoles.SuperAdmin, AllowedFacilityIds = new[] { 11 } };
        Assert.Equal(403, StatusOf(await WithUser(new SafetyStockController(db, null!, null!), limited).SaveBulk(body)));
        Assert.Empty(db.SafetyStockItems);
        body.FacilityId = 11;
        Assert.Equal(200, StatusOf(await WithUser(new SafetyStockController(db, null!, null!), limited).SaveBulk(body)));
        Assert.Single(db.SafetyStockItems);
    }

    [Fact]
    public void MrpAndSafetyStock_KeepBranchAuthorizeAndFacilityScope()
    {
        foreach (var t in new[] { typeof(MrpController), typeof(SafetyStockController) })
        {
            Assert.NotNull(t.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).SingleOrDefault());
            Assert.NotNull(t.GetCustomAttributes(typeof(FacilityScopeAttribute), false).SingleOrDefault());
        }
    }
}
