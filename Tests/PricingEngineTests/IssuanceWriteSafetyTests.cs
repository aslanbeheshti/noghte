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
/// تست‌هایی که وضعیت سراسری FacilityIds را موقتاً عوض می‌کنند (مثلاً انبار مرکزی = ۰) در این کالکشن‌اند:
/// DisableParallelization یعنی بعد از همه‌ی تست‌های موازی و تنها اجرا می‌شوند، پس با کلاس‌های دیگر مسابقه ندارند.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FacilityIdsGlobalStateCollection
{
    public const string Name = "FacilityIds global state";
}

/// <summary>
/// ایمنی صدور حواله (MRP و محاسبه‌ی نیاز): گارد انبار مرکزی قبل از هر تماس ERP، و جدا کردن
/// «تایم‌اوت حین POST = نتیجه نامعلوم» از «ERP در دسترس نیست» تا کاربر حواله‌ی تکراری نسازد.
/// هیچ تستی به ERP واقعی وصل نمی‌شود (کلاینت جعلی فقط POST را شبیه‌سازی می‌کند).
/// </summary>
[Collection(FacilityIdsGlobalStateCollection.Name)]
public class IssuanceWriteSafetyTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public IssuanceWriteSafetyTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        ConfigureDefaults();
    }

    public void Dispose()
    {
        // بازگرداندن مقادیر پیش‌فرض بقیه‌ی تست‌ها (مرکزی = نیمه‌ساخته = 1044)
        ConfigureDefaults();
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static void Configure(int central, int semiFinished = 1044, int? splitBranch = null) => FacilityIds.Configure(new FacilitySettings
    {
        CentralWarehouseFacilityId = central,
        SemiFinishedWarehouseFacilityId = semiFinished,
        SplitSemiFinishedBranchFacilityId = splitBranch,
        List = { new Facility { Id = 1044, Name = "انبار مرکزی" }, new Facility { Id = 11, Name = "انبار شعبه تجریش" }, new Facility { Id = 44, Name = "انبار شعبه نیاوران" } }
    });

    private static void ConfigureDefaults() => Configure(1044);

    // ------------------------------------------------------------------ ERP جعلی (فقط POST، با پاسخ/خطای از پیش تعیین‌شده)

    private sealed class ScriptedWriteErp : IErpClient
    {
        private readonly Queue<Func<string>> _posts;
        public readonly List<string> Posts = new();
        public readonly List<string> Bodies = new();
        public ScriptedWriteErp(params Func<string>[] posts) { _posts = new Queue<Func<string>>(posts); }

        public Task<string> GetAsync(string path) => throw new InvalidOperationException("GET not expected: " + path);
        public Task<string> PostAsync(string path, object body)
        {
            Posts.Add(path);
            Bodies.Add(System.Text.Json.JsonSerializer.Serialize(body));
            if (_posts.Count == 0) throw new InvalidOperationException("unexpected POST: " + path);
            return Task.FromResult(_posts.Dequeue()());
        }
        public Task<string> PostAsync(string path) => PostAsync(path, new object());
        public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("PUT not expected: " + path);
        public Task<string> PutAsync(string path) => throw new InvalidOperationException("PUT not expected: " + path);
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public int Created;
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) { Created++; return _client; }
    }

    private static Func<string> Ok(string refNo) => () => "{\"succeeded\":true,\"result\":\"" + refNo + "\"}";
    private static Func<string> Refused(string msg) => () => "{\"succeeded\":false,\"error\":{\"message\":\"" + msg + "\"}}";
    private static Func<string> Timeout() => () => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
    private static Func<string> ConnectionDropped() => () => throw new HttpRequestException("connection reset");
    // همان خطایی که ErpClient شعبه برای پاسخ غیرموفق HTTP پرتاب می‌کند
    private static Func<string> HttpStatus(int status, bool auth = false)
        => () => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("status " + status, status, "") { IsAuthFailure = auth };

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private int AddMrpCalc(int facility = 11)
    {
        using var db = NewDb();
        var calc = new MrpCalculation
        {
            FacilityId = facility, WorkingDate = new DateOnly(2026, 10, 12), Status = MrpCalculationStatus.Draft, CreatedByUserId = 7,
            Items = { new MrpCalculationItem { ItemId = 5, ItemName = "کالا", UnitId = 3, SafetyStockQty = 8, OnHandQty = 5, ShortageQty = 3 } }
        };
        db.MrpCalculations.Add(calc);
        db.SaveChanges();
        return calc.Id;
    }

    private int AddRequirementCalc(bool withSemiFinished = false)
    {
        using var db = NewDb();
        var calc = new RequirementCalculation
        {
            FacilityId = 11, WorkingDate = new DateOnly(2026, 10, 12), Status = RequirementCalculationStatus.Draft, CreatedByUserId = 7,
            Items = { new RequirementCalculationItem { ItemId = 5, ItemName = "کالا", UnitId = 3, RequiredQty = 8, OnHandQty = 5, ShortageQty = 3 } }
        };
        if (withSemiFinished)
            calc.Items.Add(new RequirementCalculationItem { ItemId = 6, ItemName = "نیمه‌ساخته", UnitId = 3, RequiredQty = 4, OnHandQty = 1, ShortageQty = 3, IsSemiFinishedItem = true });
        db.RequirementCalculations.Add(calc);
        db.SaveChanges();
        return calc.Id;
    }

    private void AssertMrpUntouched(int calcId)
    {
        using var db = NewDb();
        var calc = db.MrpCalculations.Single(c => c.Id == calcId);
        Assert.Equal(MrpCalculationStatus.Draft, calc.Status);
        Assert.Null(calc.IssuanceMode);
        Assert.Null(calc.IssuanceReferenceNo);
    }

    private void AssertRequirementUntouched(int calcId)
    {
        using var db = NewDb();
        var calc = db.RequirementCalculations.Single(c => c.Id == calcId);
        Assert.Equal(RequirementCalculationStatus.Draft, calc.Status);
        Assert.Null(calc.IssuanceMode);
        Assert.Null(calc.IssuanceReferenceNo);
    }

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };
    private static string? Prop(IActionResult r, string name)
        => (r as ObjectResult)?.Value?.GetType().GetProperty(name)?.GetValue(((ObjectResult)r).Value)?.ToString();

    // ------------------------------------------------------------------ گارد انبار مرکزی MRP

    [Fact]
    public async Task MrpIssue_CentralWarehouseNotConfigured_RefusedBeforeAnyErpCall()
    {
        Configure(central: 0, semiFinished: 0);
        var calcId = AddMrpCalc();
        var erp = new ScriptedWriteErp();
        var factory = new Factory(erp);
        using (var db = NewDb())
        {
            var r = await new MrpService(factory, db).IssueAsync(Clerk(), calcId);
            Assert.False(r.Success);
            Assert.Equal(IssuanceGuards.CentralWarehouseNotConfiguredMessage, r.Message);
        }
        Assert.Empty(erp.Posts);
        Assert.Equal(0, factory.Created);
        AssertMrpUntouched(calcId);
    }

    [Fact]
    public async Task MrpIssue_FacilityIsCentralWarehouse_RefusedBeforeAnyErpCall()
    {
        var calcId = AddMrpCalc(facility: 1044);
        var erp = new ScriptedWriteErp();
        var factory = new Factory(erp);
        using (var db = NewDb())
        {
            var r = await new MrpService(factory, db).IssueAsync(Clerk(1044), calcId);
            Assert.False(r.Success);
            Assert.Equal(IssuanceGuards.SameSourceAndDestinationMessage, r.Message);
        }
        Assert.Empty(erp.Posts);
        Assert.Equal(0, factory.Created);
        AssertMrpUntouched(calcId);
    }

    // ------------------------------------------------------------------ تایم‌اوت حین POST = نتیجه نامعلوم

    [Fact]
    public async Task MrpIssue_TimeoutOrDropDuringPost_OutcomeUnknown_StatusNotIssued()
    {
        foreach (var failure in new[] { Timeout(), ConnectionDropped() })
        {
            var calcId = AddMrpCalc();
            var erp = new ScriptedWriteErp(failure);
            using (var db = NewDb())
            {
                var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId));
                Assert.Equal(ErpWriteOutcomeUnknownException.BaseMessage, ex.Message);
                Assert.Empty(ex.CreatedReferenceNumbers);
            }
            Assert.Equal(new[] { "issuances" }, erp.Posts);
            AssertMrpUntouched(calcId);
        }
    }

    [Fact]
    public async Task MrpIssue_ErpRefusal_KeepsExplicitError_StatusUnchanged()
    {
        var calcId = AddMrpCalc();
        var erp = new ScriptedWriteErp(Refused("موجودی کافی نیست"));
        using (var db = NewDb())
        {
            var r = await new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId);
            Assert.False(r.Success);
            Assert.Equal("خطا در ثبت حواله در ERP: موجودی کافی نیست", r.Message);
        }
        AssertMrpUntouched(calcId);
    }

    /// <summary>کنترلر واقعی + سرویس واقعی: تایم‌اوت POST → ۵۰۴ erp_write_unknown با پیام «در ERP بررسی کنید».</summary>
    [Fact]
    public async Task MrpController_PostTimeout_Returns504WriteUnknown()
    {
        var calcId = AddMrpCalc();
        using var db = NewDb();
        var ctl = WithUser(new MrpController(new MrpService(new Factory(new ScriptedWriteErp(Timeout())), db)), Clerk());
        var r = await ctl.Issue(calcId);
        Assert.Equal(504, StatusOf(r));
        Assert.Equal("erp_write_unknown", Prop(r, "code"));
        Assert.Equal("پاسخ ERP دیر رسید و معلوم نیست حواله ثبت شده یا نه. قبل از صدور دوباره، در ERP بررسی کنید.", Prop(r, "message"));
        AssertMrpUntouched(calcId);
    }

    /// <summary>خطای خواندن (قبل از هر POST) همان ۵۰۲ erp_unavailable قبلی می‌ماند؛ رد صریح ERP همان ۲۰۰ با success=false.</summary>
    [Fact]
    public async Task MrpController_ReadPhaseTimeout_StillErpUnavailable_AndRefusalStillOkWithMessage()
    {
        var read = WithUser(new MrpController(new ThrowingMrp(new TaskCanceledException())), Clerk());
        var r = await read.Issue(1);
        Assert.Equal(502, StatusOf(r));
        Assert.Equal("erp_unavailable", Prop(r, "code"));
        Assert.Equal(502, StatusOf(await read.Run(new DateOnly(2026, 10, 12))));

        var calcId = AddMrpCalc();
        using var db = NewDb();
        var refused = await WithUser(new MrpController(new MrpService(new Factory(new ScriptedWriteErp(Refused("no"))), db)), Clerk()).Issue(calcId);
        Assert.Equal(200, StatusOf(refused));
        var dto = Assert.IsType<IssueMrpResultDto>(((ObjectResult)refused).Value);
        Assert.False(dto.Success);
        Assert.Equal("خطا در ثبت حواله در ERP: no", dto.Message);
    }

    // ------------------------------------------------------------------ محاسبه‌ی نیاز

    [Fact]
    public async Task RequirementIssue_TimeoutDuringPost_OutcomeUnknown_StatusNotIssued()
    {
        var calcId = AddRequirementCalc();
        var erp = new ScriptedWriteErp(Timeout());
        using (var db = NewDb())
        {
            var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId));
            Assert.Equal(ErpWriteOutcomeUnknownException.BaseMessage, ex.Message);
        }
        Assert.Single(erp.Posts);
        AssertRequirementUntouched(calcId);
    }

    /// <summary>دو حواله (نیمه‌ساخته جدا): اولی ثبت شد، دومی تایم‌اوت → پیام شماره‌ی حواله‌ی اول را می‌گوید.</summary>
    [Fact]
    public async Task RequirementIssue_SplitSecondPostTimesOut_MessageListsCreatedReference()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        var erp = new ScriptedWriteErp(Ok("SF-77"), Timeout());
        using (var db = NewDb())
        {
            var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId));
            Assert.Equal(new[] { "SF-77" }, ex.CreatedReferenceNumbers);
            Assert.StartsWith(ErpWriteOutcomeUnknownException.BaseMessage, ex.Message);
            Assert.Contains("SF-77", ex.Message);
        }
        Assert.Equal(2, erp.Posts.Count);
        AssertRequirementUntouched(calcId);
    }

    [Fact]
    public async Task RequirementIssue_ErpRefusal_KeepsExplicitError_StatusUnchanged()
    {
        var calcId = AddRequirementCalc();
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(new ScriptedWriteErp(Refused("no"))), null!).IssueAsync(Clerk(), calcId);
            Assert.False(r.Success);
            Assert.Equal("خطا در ثبت حواله در ERP: no", r.Message);
        }
        AssertRequirementUntouched(calcId);
    }

    [Fact]
    public async Task RequirementController_PostTimeout_Returns504WriteUnknown_WithCreatedRefs()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        using var db = NewDb();
        var svc = new RequirementCalculationService(db, new Factory(new ScriptedWriteErp(Ok("SF-77"), ConnectionDropped())), null!);
        var ctl = WithUser(new RequirementCalculationController(new FixedUser(Clerk()), svc), Clerk());
        ctl.HttpContext.Request.Headers.Authorization = "Bearer t";
        var r = await ctl.Issue(calcId);
        Assert.Equal(504, StatusOf(r));
        Assert.Equal("erp_write_unknown", Prop(r, "code"));
        Assert.Contains("SF-77", Prop(r, "message"));
        AssertRequirementUntouched(calcId);
    }

    // ------------------------------------------------------------------ ۵۰۲/۵۰۳/۵۰۴ حین POST = نتیجه نامعلوم

    [Fact]
    public void Guard_Gateway5xxUnknown_4xxAndAuthAndOther5xxNot()
    {
        foreach (var s in new[] { 502, 503, 504 })
            Assert.True(IssuanceGuards.IsWriteOutcomeUnknown(new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("x", s, "")));
        foreach (var s in new[] { 0, 400, 401, 404, 409, 422, 500 })
            Assert.False(IssuanceGuards.IsWriteOutcomeUnknown(new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("x", s, "")));
        // خطای /auth قبل از POST اصلی: چیزی ارسال نشده
        Assert.False(IssuanceGuards.IsWriteOutcomeUnknown(new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("x", 503, "") { IsAuthFailure = true }));
        Assert.False(IssuanceGuards.IsWriteOutcomeUnknown(new ErpRequestFailedException("no")));
    }

    [Fact]
    public async Task MrpIssue_Gateway5xxDuringPost_OutcomeUnknown_StatusNotIssued()
    {
        foreach (var status in new[] { 502, 503, 504 })
        {
            var calcId = AddMrpCalc();
            var erp = new ScriptedWriteErp(HttpStatus(status));
            using (var db = NewDb())
            {
                var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId));
                Assert.Equal(ErpWriteOutcomeUnknownException.BaseMessage, ex.Message);
            }
            Assert.Single(erp.Posts);
            AssertMrpUntouched(calcId);
        }
    }

    /// <summary>۴xx و خطای /auth همان رفتار قبلی را دارند (ErpException بالا می‌رود، نه «نتیجه نامعلوم»).</summary>
    [Fact]
    public async Task MrpIssue_4xxOrAuthFailure_NotWriteUnknown_StatusUnchanged()
    {
        foreach (var failure in new[] { HttpStatus(400), HttpStatus(422), HttpStatus(503, auth: true) })
        {
            var calcId = AddMrpCalc();
            using (var db = NewDb())
            {
                await Assert.ThrowsAsync<NSSemroonBranchApp.Infrastructure.ErpClient.ErpException>(
                    () => new MrpService(new Factory(new ScriptedWriteErp(failure)), db).IssueAsync(Clerk(), calcId));
            }
            AssertMrpUntouched(calcId);
        }
    }

    [Fact]
    public async Task MrpController_Post503_Returns504WriteUnknown()
    {
        var calcId = AddMrpCalc();
        using var db = NewDb();
        var ctl = WithUser(new MrpController(new MrpService(new Factory(new ScriptedWriteErp(HttpStatus(503))), db)), Clerk());
        var r = await ctl.Issue(calcId);
        Assert.Equal(504, StatusOf(r));
        Assert.Equal("erp_write_unknown", Prop(r, "code"));
        AssertMrpUntouched(calcId);
    }

    [Fact]
    public async Task RequirementIssue_Gateway502DuringPost_OutcomeUnknown_StatusNotIssued()
    {
        var calcId = AddRequirementCalc();
        var erp = new ScriptedWriteErp(HttpStatus(502));
        using (var db = NewDb())
        {
            var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId));
            Assert.Equal(ErpWriteOutcomeUnknownException.BaseMessage, ex.Message);
            Assert.Empty(ex.CreatedReferenceNumbers);
        }
        AssertRequirementUntouched(calcId);
        AssertNoPartial(calcId);
    }

    // ------------------------------------------------------------------ صدور دوبخشی: حواله‌ی اول ذخیره می‌شود و تکرار نمی‌شود

    private void AssertPartial(int calcId, string firstRef)
    {
        using var db = NewDb();
        var calc = db.RequirementCalculations.Single(c => c.Id == calcId);
        Assert.Equal(RequirementCalculationStatus.Draft, calc.Status);
        Assert.Equal(firstRef, calc.SemiFinishedIssuanceReferenceNo);
        Assert.Null(calc.IssuanceReferenceNo);
        Assert.Null(calc.IssuanceMode);
    }

    private void AssertNoPartial(int calcId)
    {
        using var db = NewDb();
        Assert.Null(db.RequirementCalculations.Single(c => c.Id == calcId).SemiFinishedIssuanceReferenceNo);
    }

    /// <summary>صدور دوباره: دقیقاً یک POST (فقط اقلام عادی، از انبار مرکزی) و تکمیل با هر دو شماره.</summary>
    private async Task RetryIssuesOnlySecondPart(int calcId)
    {
        var retryErp = new ScriptedWriteErp(Ok("N-88"));
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(retryErp), null!).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success);
            Assert.Equal("SF-77 ، N-88", r.IssuanceReferenceNo);
            Assert.Contains("حواله‌ی دوم", r.Message);
            Assert.Contains("SF-77", r.Message);
        }
        Assert.Single(retryErp.Posts);
        Assert.Contains("\"facilityId\":1044", retryErp.Bodies[0]);
        Assert.Contains("\"productFeatureApplicabilityId\":5", retryErp.Bodies[0]);
        Assert.DoesNotContain("\"productFeatureApplicabilityId\":6", retryErp.Bodies[0]);

        using var check = NewDb();
        var calc = check.RequirementCalculations.Single(c => c.Id == calcId);
        Assert.Equal(RequirementCalculationStatus.IssuanceCreated, calc.Status);
        Assert.Equal("SF-77 ، N-88", calc.IssuanceReferenceNo);
        Assert.Equal(IssuanceModes.Issuance, calc.IssuanceMode);
        Assert.NotNull(calc.CompletedAt);
    }

    [Fact]
    public async Task RequirementSplit_SecondRefused_FirstPersisted_RetryPostsOnlySecond()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        var erp = new ScriptedWriteErp(Ok("SF-77"), Refused("موجودی کافی نیست"));
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId);
            Assert.False(r.Success);
            Assert.Equal("حواله‌ی اول (شماره SF-77) ثبت شد؛ حواله‌ی دوم ثبت نشد: خطا در ثبت حواله در ERP: موجودی کافی نیست. با صدور دوباره فقط حواله‌ی دوم صادر می‌شود.", r.Message);
        }
        Assert.Equal(2, erp.Posts.Count);
        Assert.Contains("\"facilityId\":2000", erp.Bodies[0]);
        AssertPartial(calcId, "SF-77");

        await RetryIssuesOnlySecondPart(calcId);
    }

    [Fact]
    public async Task RequirementSplit_SecondUnknown_FirstPersisted_RetryPostsOnlySecond()
    {
        foreach (var failure in new[] { Timeout(), HttpStatus(504) })
        {
            Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
            var calcId = AddRequirementCalc(withSemiFinished: true);
            var erp = new ScriptedWriteErp(Ok("SF-77"), failure);
            using (var db = NewDb())
            {
                var ex = await Assert.ThrowsAsync<ErpWriteOutcomeUnknownException>(() => new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId));
                Assert.Equal(new[] { "SF-77" }, ex.CreatedReferenceNumbers);
                Assert.Contains("با صدور دوباره فقط حواله‌ی دوم صادر می‌شود", ex.Message);
            }
            AssertPartial(calcId, "SF-77");

            await RetryIssuesOnlySecondPart(calcId);
        }
    }

    /// <summary>بعد از صدور ناقص، حتی اگر تنظیمات جداکننده خاموش شود، اقلام نیمه‌ساخته دوباره صادر نمی‌شوند.</summary>
    [Fact]
    public async Task RequirementSplit_RetryAfterSplitConfigTurnedOff_StillOnlySecond()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        using (var db = NewDb())
            await new RequirementCalculationService(db, new Factory(new ScriptedWriteErp(Ok("SF-77"), Refused("no"))), null!).IssueAsync(Clerk(), calcId);
        AssertPartial(calcId, "SF-77");

        ConfigureDefaults();
        await RetryIssuesOnlySecondPart(calcId);
    }

    [Fact]
    public async Task RequirementSplit_BothOk_CompletesInOneGo()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        var erp = new ScriptedWriteErp(Ok("SF-77"), Ok("N-88"));
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success);
            Assert.Equal("SF-77 ، N-88", r.IssuanceReferenceNo);
            Assert.Equal("2 حواله با موفقیت صادر شد.", r.Message);
        }
        Assert.Equal(2, erp.Posts.Count);
        using var check = NewDb();
        Assert.Equal(RequirementCalculationStatus.IssuanceCreated, check.RequirementCalculations.Single(c => c.Id == calcId).Status);
    }

    /// <summary>مسیر تک‌حواله (بدون جداکننده) بدون تغییر: یک POST، بدون ستون بخش اول؛ رد صریح همان پیام قبلی.</summary>
    [Fact]
    public async Task RequirementSinglePart_Unchanged()
    {
        var calcId = AddRequirementCalc(withSemiFinished: true);
        var erp = new ScriptedWriteErp(Ok("N-1"));
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId);
            Assert.True(r.Success);
            Assert.Equal("N-1", r.IssuanceReferenceNo);
            Assert.Equal("1 حواله با موفقیت صادر شد.", r.Message);
        }
        Assert.Single(erp.Posts);
        Assert.Contains("\"productFeatureApplicabilityId\":6", erp.Bodies[0]);
        AssertNoPartial(calcId);

        var refusedId = AddRequirementCalc(withSemiFinished: true);
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(new ScriptedWriteErp(Refused("no"))), null!).IssueAsync(Clerk(), refusedId);
            Assert.Equal("خطا در ثبت حواله در ERP: no", r.Message);
        }
        AssertRequirementUntouched(refusedId);
        AssertNoPartial(refusedId);
    }

    // ------------------------------------------------------------------ تگ «سفارش‌گذاری بار خشک» (description حواله)

    private const string DryGoodsText = "سفارش گذاری بار خشک";

    /// <summary>description بدنه‌ی POST (JsonDocument، چون Serialize پیش‌فرض متن فارسی را escape می‌کند)؛ نبود کلید = null.</summary>
    private static string? DescriptionOf(string body)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : null;
    }

    [Fact]
    public void DryGoodsTag_ConstantIsExactText()
    {
        Assert.Equal(DryGoodsText, IssuanceWriter.DryGoodsDescription);
        Assert.Equal(DryGoodsText, IssuanceWriter.DescriptionFor(true));
        Assert.Null(IssuanceWriter.DescriptionFor(false));
    }

    [Fact]
    public async Task DryGoodsTag_MrpTagged_BodyHasDescription()
    {
        var calcId = AddMrpCalc();
        var erp = new ScriptedWriteErp(Ok("M-1"));
        using (var db = NewDb())
        {
            var r = await new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId, IssuanceModes.Issuance, dryGoods: true);
            Assert.True(r.Success);
        }
        Assert.Single(erp.Bodies);
        Assert.Equal(DryGoodsText, DescriptionOf(erp.Bodies[0]));
        // بقیه‌ی بدنه همان است (مبدأ، مقصد، purpose، اقلام)
        Assert.StartsWith("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-12T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":3}],\"description\":", erp.Bodies[0]);
    }

    [Fact]
    public async Task DryGoodsTag_MrpUntagged_BodyExactlyAsBefore()
    {
        var calcId = AddMrpCalc();
        var erp = new ScriptedWriteErp(Ok("M-1"));
        using (var db = NewDb())
            Assert.True((await new MrpService(new Factory(erp), db).IssueAsync(Clerk(), calcId)).Success);
        Assert.Equal("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-12T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":3}]}", erp.Bodies.Single());
    }

    [Fact]
    public async Task DryGoodsTag_RequirementSplitTagged_BothIssuancesCarryDescription()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        var erp = new ScriptedWriteErp(Ok("SF-77"), Ok("N-88"));
        using (var db = NewDb())
            Assert.True((await new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId, IssuanceModes.Issuance, dryGoods: true)).Success);
        Assert.Equal(2, erp.Bodies.Count);
        Assert.Contains("\"facilityId\":2000", erp.Bodies[0]);
        Assert.Contains("\"facilityId\":1044", erp.Bodies[1]);
        Assert.All(erp.Bodies, b => Assert.Equal(DryGoodsText, DescriptionOf(b)));
    }

    [Fact]
    public async Task DryGoodsTag_RequirementResumeTagged_OnlySecondPostedWithDescription()
    {
        Configure(central: 1044, semiFinished: 2000, splitBranch: 11);
        var calcId = AddRequirementCalc(withSemiFinished: true);
        using (var db = NewDb())
            await new RequirementCalculationService(db, new Factory(new ScriptedWriteErp(Ok("SF-77"), Refused("no"))), null!).IssueAsync(Clerk(), calcId);
        AssertPartial(calcId, "SF-77");

        var retryErp = new ScriptedWriteErp(Ok("N-88"));
        using (var db = NewDb())
        {
            var r = await new RequirementCalculationService(db, new Factory(retryErp), null!).IssueAsync(Clerk(), calcId, IssuanceModes.Issuance, dryGoods: true);
            Assert.True(r.Success);
            Assert.Equal("SF-77 ، N-88", r.IssuanceReferenceNo);
        }
        Assert.Single(retryErp.Bodies);
        Assert.Contains("\"facilityId\":1044", retryErp.Bodies[0]);
        Assert.DoesNotContain("\"productFeatureApplicabilityId\":6", retryErp.Bodies[0]);
        Assert.Equal(DryGoodsText, DescriptionOf(retryErp.Bodies[0]));
    }

    [Fact]
    public async Task DryGoodsTag_RequirementUntagged_BodyExactlyAsBefore()
    {
        var calcId = AddRequirementCalc();
        var erp = new ScriptedWriteErp(Ok("N-1"));
        using (var db = NewDb())
            Assert.True((await new RequirementCalculationService(db, new Factory(erp), null!).IssueAsync(Clerk(), calcId)).Success);
        Assert.Equal("{\"facilityId\":1044,\"destinationFacilityId\":11,\"purpose\":7,\"date\":\"2026-10-12T00:00:00\",\"items\":[{\"productFeatureApplicabilityId\":5,\"unitId\":3,\"qty\":3}]}", erp.Bodies.Single());
    }

    // ------------------------------------------------------------------ کمکی‌ها

    private static T WithUser<T>(T controller, CurrentUserInfo user) where T : ControllerBase
    {
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = user;
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private sealed class ThrowingMrp : IMrpService
    {
        private readonly Exception _ex;
        public ThrowingMrp(Exception ex) { _ex = ex; }
        public Task<MrpItemsResultDto> GetItemsAsync(CurrentUserInfo user) => throw _ex;
        public Task<MrpRunResultDto> RunAsync(CurrentUserInfo user, DateOnly workingDate) => throw _ex;
        public Task<IssueMrpResultDto> IssueAsync(CurrentUserInfo user, int calculationId, string mode = IssuanceModes.Issuance, bool dryGoods = false) => throw _ex;
        public Task<byte[]> ExportShortageExcelAsync(CurrentUserInfo user, int calculationId) => throw _ex;
    }

    private sealed class FixedUser : ICurrentUserService
    {
        private readonly CurrentUserInfo _u;
        public FixedUser(CurrentUserInfo u) { _u = u; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(_u);
    }
}
