using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace PricingEngineTests;

/// <summary>
/// «رسیدهای دریافتنی»: کاربر شعبه هم می‌تواند رسید حواله‌ی مقصد شعبه‌ی خودش را ثبت/تأیید کند (کامل یا ویرایش‌شده)؛
/// حواله‌ی شعبه‌ی دیگر → ۴۰۳ بدون هیچ POST/PUT. ERP کاملاً جعلی است (هیچ تماس واقعی).
/// </summary>
public class TransferReceiveTests
{
    private const int IssuanceId = 5;
    private const int ReceiptId = 77;

    /// <summary>ERP جعلی: GET از مسیرگزین؛ POST/PUT ثبت می‌شوند و پاسخ (یا خطای) از پیش تعیین‌شده می‌دهند.</summary>
    private sealed class ReceiveFakeErp : IErpClient
    {
        public readonly List<string> Gets = new();
        public readonly List<(string Path, string Body)> Posts = new();
        public readonly List<string> Puts = new();
        public int? DestinationFacilityId = 11;
        public bool ReceiptExists;
        public Func<string, string>? OnPost;
        public Func<string, string>? OnPut;

        public Task<string> GetAsync(string path)
        {
            Gets.Add(path);
            if (path == "issuances/" + IssuanceId)
            {
                var result = new Dictionary<string, object?>
                {
                    ["id"] = IssuanceId, ["referenceNo"] = "IS-5", ["facilityId"] = 1044, ["facilityTitle"] = "انبار مرکزی",
                    ["destinationFacilityId"] = DestinationFacilityId,
                    ["items"] = new[] { new { productFeatureApplicabilityId = 900, productFeatureApplicabilityTitle = "کالا", qty = 3m, unitId = 2, unitTitle = "کیلوگرم" } }
                };
                return Task.FromResult(JsonSerializer.Serialize(new { succeeded = true, result }));
            }
            if (path.StartsWith("receipts?RelatedToInventoryTransactionId=" + IssuanceId, StringComparison.Ordinal))
            {
                var items = ReceiptExists ? new object[] { new { id = ReceiptId } } : Array.Empty<object>();
                return Task.FromResult(JsonSerializer.Serialize(new { succeeded = true, result = new { items } }));
            }
            if (path == "receipts/" + ReceiptId)
                return Task.FromResult("{\"succeeded\":true,\"result\":{\"referenceNo\":\"RC-77\"}}");
            throw new InvalidOperationException("Unexpected GET in test: " + path);
        }

        public Task<string> PostAsync(string path, object body)
        {
            Posts.Add((path, JsonSerializer.Serialize(body)));
            if (OnPost != null) return Task.FromResult(OnPost(path));
            ReceiptExists = true;
            return Task.FromResult(path == "receipts"
                ? "{\"succeeded\":true,\"result\":\"DOC-1\"}"
                : "{\"succeeded\":true,\"result\":" + ReceiptId + "}");
        }
        public Task<string> PostAsync(string path) => PostAsync(path, new object());

        public Task<string> PutAsync(string path, object body)
        {
            Puts.Add(path);
            if (OnPut != null) return Task.FromResult(OnPut(path));
            return Task.FromResult("{\"succeeded\":true,\"result\":true}");
        }
        public Task<string> PutAsync(string path) => PutAsync(path, new object());
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public int Created;
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) { Created++; return _client; }
    }

    private sealed class FixedUser : ICurrentUserService
    {
        private readonly CurrentUserInfo _u;
        public FixedUser(CurrentUserInfo u) { _u = u; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(_u);
    }

    private static CurrentUserInfo Clerk(int facility = 11, bool erp = true) => new()
    {
        UserId = 7, Username = "clerk", FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = erp ? "erp-user" : "", ErpPasswordDecrypted = erp ? "x" : ""
    };

    private static CurrentUserInfo Admin() => new()
    {
        UserId = 1, Username = "admin", FacilityId = 1044, FacilityName = "مرکزی", Role = BranchRoles.SuperAdmin,
        ErpUsername = "erp-admin", ErpPasswordDecrypted = "y"
    };

    private static TransferController Ctl(CurrentUserInfo user, IErpClient erp, out Factory factory)
    {
        factory = new Factory(erp);
        var c = new TransferController(new FixedUser(user), new TransferService(factory, NullLogger<TransferService>.Instance));
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = user;
        http.Request.Headers.Authorization = "Bearer t";
        c.ControllerContext = new ControllerContext { HttpContext = http };
        return c;
    }

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };
    private static object? Prop(IActionResult r, string name)
        => (r as ObjectResult)?.Value?.GetType().GetProperty(name)?.GetValue(((ObjectResult)r).Value);

    private static ReceiveTransferRequest Edited(decimal qty) => new()
    {
        Items = new List<ReceiveTransferItemInput> { new() { ItemId = 900, UnitId = 2, Qty = qty } }
    };

    [Fact]
    public async Task Branch_FullReceive_OwnFacility_CreatesAndAccepts()
    {
        var erp = new ReceiveFakeErp();
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, new ReceiveTransferRequest());

        Assert.Equal(200, StatusOf(r));
        var dto = Assert.IsType<ReceiveTransferResultDto>(((ObjectResult)r).Value);
        Assert.True(dto.Success);
        Assert.Equal("RC-77", dto.ReceiptReferenceNo);
        Assert.Equal("issuances/" + IssuanceId, erp.Gets[0]); // گارد مقصد قبل از هر چیز
        Assert.Equal(new[] { "receipts/transfer-from/" + IssuanceId }, erp.Posts.Select(p => p.Path));
        Assert.Equal(new[] { "receipts/" + ReceiptId + "/status/accept" }, erp.Puts);
    }

    [Fact]
    public async Task Branch_EditedReceive_OwnFacility_PostsEditedItems_ToOwnFacility()
    {
        var erp = new ReceiveFakeErp();
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, Edited(2.5m));

        Assert.Equal(200, StatusOf(r));
        Assert.True(((ReceiveTransferResultDto)((ObjectResult)r).Value!).Success);
        var post = Assert.Single(erp.Posts);
        Assert.Equal("receipts", post.Path);
        using var body = JsonDocument.Parse(post.Body);
        Assert.Equal(11, body.RootElement.GetProperty("facilityId").GetInt32());
        Assert.Equal(1044, body.RootElement.GetProperty("sourceFacilityId").GetInt32());
        Assert.Equal(IssuanceId, body.RootElement.GetProperty("relatedToInventoryTransactionId").GetInt32());
        Assert.Equal(2.5m, body.RootElement.GetProperty("items")[0].GetProperty("qty").GetDecimal());
        Assert.Equal(new[] { "receipts/" + ReceiptId + "/status/accept" }, erp.Puts);
        // جزئیات حواله یک بار (در گارد) خوانده می‌شود، نه دو بار
        Assert.Single(erp.Gets, g => g == "issuances/" + IssuanceId);
    }

    [Theory]
    [InlineData(44)]   // حواله‌ی شعبه‌ی دیگر
    [InlineData(null)] // مقصد نامعلوم
    public async Task Branch_OtherFacilityTransfer_Forbidden_NoWrites(int? destination)
    {
        foreach (var request in new[] { new ReceiveTransferRequest(), Edited(1m) })
        {
            var erp = new ReceiveFakeErp { DestinationFacilityId = destination, ReceiptExists = true };
            var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, request);

            Assert.Equal(403, StatusOf(r));
            Assert.Equal(TransferAccessDeniedException.DefaultMessage, Prop(r, "message"));
            Assert.Empty(erp.Posts);
            Assert.Empty(erp.Puts); // حتی رسید موجود هم تأیید نمی‌شود
        }
    }

    [Fact]
    public async Task Branch_IssuanceNotReadable_Forbidden_NoWrites()
    {
        var erp = new RefusingIssuanceErp();
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, new ReceiveTransferRequest());
        Assert.Equal(403, StatusOf(r));
        Assert.Equal(0, erp.Writes);
    }

    /// <summary>ERP حواله را با succeeded=false رد می‌کند (مثلاً بدون دسترسی) → مقصد نامعلوم.</summary>
    private sealed class RefusingIssuanceErp : IErpClient
    {
        public int Writes;
        public Task<string> GetAsync(string path) => Task.FromResult("{\"succeeded\":false,\"error\":{\"message\":\"no access\"}}");
        public Task<string> PostAsync(string path, object body) { Writes++; return Task.FromResult("{}"); }
        public Task<string> PostAsync(string path) { Writes++; return Task.FromResult("{}"); }
        public Task<string> PutAsync(string path, object body) { Writes++; return Task.FromResult("{}"); }
        public Task<string> PutAsync(string path) { Writes++; return Task.FromResult("{}"); }
    }

    [Fact]
    public async Task Branch_GuardReadFails_Returns502_NoWrites()
    {
        var erp = new ThrowingGetErp();
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, new ReceiveTransferRequest());
        Assert.Equal(502, StatusOf(r));
        Assert.Equal("erp_unavailable", Prop(r, "code"));
        Assert.Equal(0, erp.Writes);
    }

    private sealed class ThrowingGetErp : IErpClient
    {
        public int Writes;
        public Task<string> GetAsync(string path) => throw new HttpRequestException("connection refused");
        public Task<string> PostAsync(string path, object body) { Writes++; return Task.FromResult("{}"); }
        public Task<string> PostAsync(string path) { Writes++; return Task.FromResult("{}"); }
        public Task<string> PutAsync(string path, object body) { Writes++; return Task.FromResult("{}"); }
        public Task<string> PutAsync(string path) { Writes++; return Task.FromResult("{}"); }
    }

    [Fact]
    public async Task Branch_WithoutErpCredentials_Returns400_NoErpClient()
    {
        var erp = new ReceiveFakeErp();
        var r = await Ctl(Clerk(erp: false), erp, out var factory).Receive(IssuanceId, new ReceiveTransferRequest());

        Assert.Equal(400, StatusOf(r));
        Assert.Equal(MrpPreconditions.NoErpCredentialsMessage, Prop(r, "message"));
        Assert.Equal(0, factory.Created);
        Assert.Empty(erp.Gets);
    }

    [Fact]
    public async Task SuperAdmin_StillReceives_AnyFacility_WithoutGuard()
    {
        var erp = new ReceiveFakeErp { DestinationFacilityId = 44 };
        var r = await Ctl(Admin(), erp, out _).Receive(IssuanceId, new ReceiveTransferRequest());

        Assert.Equal(200, StatusOf(r));
        Assert.True(((ReceiveTransferResultDto)((ObjectResult)r).Value!).Success);
        Assert.DoesNotContain("issuances/" + IssuanceId, erp.Gets);
        Assert.Single(erp.Posts);
        Assert.Single(erp.Puts);

        // مسیر ویرایش‌شده هم برای ادمین مثل قبل (مقصد از خود حواله)
        var erp2 = new ReceiveFakeErp { DestinationFacilityId = 44 };
        var r2 = await Ctl(Admin(), erp2, out _).Receive(IssuanceId, Edited(1m));
        Assert.Equal(200, StatusOf(r2));
        using var body = JsonDocument.Parse(Assert.Single(erp2.Posts).Body);
        Assert.Equal(44, body.RootElement.GetProperty("facilityId").GetInt32());
    }

    [Fact]
    public async Task PostTimeout_Returns504_ErpWriteUnknown()
    {
        foreach (var request in new[] { new ReceiveTransferRequest(), Edited(1m) })
        {
            var erp = new ReceiveFakeErp { OnPost = _ => throw new TaskCanceledException("timeout") };
            var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, request);

            Assert.Equal(504, StatusOf(r));
            Assert.Equal(ErpWriteOutcomeUnknownException.Code, Prop(r, "code"));
            Assert.Equal(TransferService.ReceiveWriteUnknownMessage, Prop(r, "message"));
            Assert.Single(erp.Posts);
            Assert.Empty(erp.Puts);
        }
    }

    [Fact]
    public async Task AcceptGateway504_Returns504_ErpWriteUnknown()
    {
        var erp = new ReceiveFakeErp
        {
            OnPut = _ => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("status 504", 504, "")
        };
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, new ReceiveTransferRequest());
        Assert.Equal(504, StatusOf(r));
        Assert.Equal("erp_write_unknown", Prop(r, "code"));
    }

    [Fact]
    public async Task Retry_AfterUnknown_ReusesExistingReceipt_NoSecondCreate()
    {
        // رسید از تلاش قبلی موجود است → فقط تأیید، بدون POST دوباره
        var erp = new ReceiveFakeErp { ReceiptExists = true };
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, new ReceiveTransferRequest());
        Assert.Equal(200, StatusOf(r));
        Assert.Empty(erp.Posts);
        Assert.Single(erp.Puts);
    }

    [Fact]
    public void Receive_AllowsBranchAndSuperAdmin()
    {
        var m = typeof(TransferController).GetMethod(nameof(TransferController.Receive))!;
        var attr = (BranchAuthorizeAttribute)Assert.Single(m.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false));
        Assert.Equal(new[] { BranchRoles.Branch, BranchRoles.SuperAdmin }, attr.AllowedRoles.ToArray());
    }

    // ------------------------------------------------------------------ اجازه‌ی «ثبت اصلاحات رسید» برای هر شعبه

    private static CurrentUserInfo ClerkNoCorrections(int? impersonator = null)
    {
        var u = Clerk();
        u.CanEditReceipts = false;
        u.ImpersonatorUserId = impersonator;
        return u;
    }

    [Fact]
    public async Task CorrectionsOff_EditedReceive_Forbidden_NoErpCall()
    {
        var erp = new ReceiveFakeErp();
        var r = await Ctl(ClerkNoCorrections(), erp, out var factory).Receive(IssuanceId, Edited(2m));

        Assert.Equal(403, StatusOf(r));
        Assert.Equal("ثبت اصلاحات رسید برای این شعبه غیرفعال است", Prop(r, "message"));
        Assert.Equal("receipt_corrections_disabled", Prop(r, "code"));
        Assert.Equal(0, factory.Created);
        Assert.Empty(erp.Gets);
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
    }

    [Fact]
    public async Task CorrectionsOff_FullReceive_StillWorks()
    {
        foreach (var request in new[] { new ReceiveTransferRequest { Items = null }, new ReceiveTransferRequest { Items = new() } })
        {
            var erp = new ReceiveFakeErp();
            var r = await Ctl(ClerkNoCorrections(), erp, out _).Receive(IssuanceId, request);

            Assert.Equal(200, StatusOf(r));
            Assert.True(((ReceiveTransferResultDto)((ObjectResult)r).Value!).Success);
            Assert.Equal(new[] { "receipts/transfer-from/" + IssuanceId }, erp.Posts.Select(p => p.Path));
        }
    }

    [Fact]
    public async Task CorrectionsOff_AdminImpersonating_EditedReceive_Allowed()
    {
        var erp = new ReceiveFakeErp();
        var r = await Ctl(ClerkNoCorrections(impersonator: 1), erp, out _).Receive(IssuanceId, Edited(2m));

        Assert.Equal(200, StatusOf(r));
        Assert.Equal("receipts", Assert.Single(erp.Posts).Path);
    }

    [Fact]
    public async Task CorrectionsOff_SuperAdmin_EditedReceive_Allowed()
    {
        var admin = Admin();
        admin.CanEditReceipts = false; // ادمین کل همیشه مجاز است، هر مقداری که پروفایلش داشته باشد
        var erp = new ReceiveFakeErp();
        var r = await Ctl(admin, erp, out _).Receive(IssuanceId, Edited(2m));

        Assert.Equal(200, StatusOf(r));
        Assert.Equal("receipts", Assert.Single(erp.Posts).Path);
    }

    [Fact]
    public async Task CorrectionsOn_Default_EditedReceive_Allowed()
    {
        Assert.True(Clerk().CanEditReceipts);
        var erp = new ReceiveFakeErp();
        var r = await Ctl(Clerk(), erp, out _).Receive(IssuanceId, Edited(2m));
        Assert.Equal(200, StatusOf(r));
    }

    [Theory]
    [InlineData(BranchRoles.Branch, false, true, true)]
    [InlineData(BranchRoles.Branch, false, false, false)]
    [InlineData(BranchRoles.Branch, true, false, true)]
    [InlineData(BranchRoles.SuperAdmin, false, false, true)]
    public void MayEditReceipts_Rule(string role, bool impersonated, bool profileFlag, bool expected)
        => Assert.Equal(expected, BranchRoles.MayEditReceipts(role, impersonated, profileFlag));
}
