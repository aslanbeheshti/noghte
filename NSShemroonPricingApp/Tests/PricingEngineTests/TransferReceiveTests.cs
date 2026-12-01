using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «رسیدهای دریافتنی»: دریافت کامل و گردش تأیید پیش‌نویس اصلاح‌شده با ERP جعلی.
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
        public bool ReceiptAccepted;
        public bool ReceiptLookupFailed;
        public decimal ReceiptQty = 3m;
        public Func<string, string>? OnPost;
        public Func<string, string>? OnPut;

        public Task<string> GetAsync(string path)
        {
            Gets.Add(path);
            if (path == "issuances/" + IssuanceId || path == $"issuances/{IssuanceId}?IncludeItems=true")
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
                if (ReceiptLookupFailed) return Task.FromResult("{\"succeeded\":false}");
                var items = ReceiptExists ? new object[] { new { id = ReceiptId } } : Array.Empty<object>();
                return Task.FromResult(JsonSerializer.Serialize(new { succeeded = true, result = new { items } }));
            }
            if (path == "receipts/" + ReceiptId)
                return Task.FromResult("{\"succeeded\":true,\"result\":{\"referenceNo\":\"RC-77\"}}");
            if (path == $"receipts/{ReceiptId}?IncludeItems=true")
                return Task.FromResult(JsonSerializer.Serialize(new { succeeded = true, result = new
                {
                    id = ReceiptId, referenceNo = "RC-77", facilityId = DestinationFacilityId,
                    relatedToInventoryTransactionId = IssuanceId, status = ReceiptAccepted ? 2 : 1,
                    items = new[] { new { productFeatureApplicabilityId = 900, qty = ReceiptQty, unitId = 2 } }
                } }));
            throw new InvalidOperationException("Unexpected GET in test: " + path);
        }

        public Task<string> PostAsync(string path, object body)
        {
            Posts.Add((path, JsonSerializer.Serialize(body)));
            if (OnPost != null) return Task.FromResult(OnPost(path));
            ReceiptExists = true;
            if (path == "receipts")
            {
                using var json = JsonDocument.Parse(Posts[^1].Body);
                ReceiptQty = json.RootElement.GetProperty("items")[0].GetProperty("qty").GetDecimal();
            }
            return Task.FromResult(path == "receipts"
                ? "{\"succeeded\":true,\"result\":\"DOC-1\"}"
                : "{\"succeeded\":true,\"result\":" + ReceiptId + "}");
        }
        public Task<string> PostAsync(string path) => PostAsync(path, new object());

        public Task<string> PutAsync(string path, object body)
        {
            Puts.Add(path);
            if (OnPut != null) return Task.FromResult(OnPut(path));
            ReceiptAccepted = true;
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

    private sealed class FacilityCredentials : IFacilityErpCredentialResolver
    {
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId) => Task.FromResult<CurrentUserInfo?>(Clerk(facilityId));
    }

    private static TransferController Ctl(CurrentUserInfo user, IErpClient erp, out Factory factory, BranchDbContext? db = null)
    {
        factory = new Factory(erp);
        var c = new TransferController(new FixedUser(user), new TransferService(factory, NullLogger<TransferService>.Instance, db, new FacilityCredentials()));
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

    private static SaveTransferReceiptDraftRequest DraftEdited(decimal qty)
        => new(new() { new(900, 2, qty) });

    [Fact]
    public async Task DraftMissingQuantity_IsRejectedInsteadOfSavingZero()
    {
        var erp = new ReceiveFakeErp();
        var input = new SaveTransferReceiptDraftRequest(new() { new(900, 2, null) });
        var result = await Ctl(Clerk(), erp, out var factory).SaveDraft(IssuanceId, input);
        Assert.Equal(400, StatusOf(result));
        Assert.Equal(0, factory.Created);
    }

    [Fact]
    public async Task ApprovalAfterExplicitRejection_CanRetry()
    {
        using var db = NewDraftDb();
        var erp = new ReceiveFakeErp();
        Assert.Equal(200, StatusOf(await Ctl(Clerk(), erp, out _, db).SaveDraft(IssuanceId, DraftEdited(2m))));
        var admin = Admin();
        admin.HasAllFacilityAccess = true;
        var ctl = Ctl(admin, erp, out _, db);
        erp.OnPost = _ => throw new NSSemroonBranchApp.Infrastructure.ErpClient.ErpException("request rejected", 422, "");
        Assert.Equal(502, StatusOf(await ctl.ApproveDraft(IssuanceId)));
        Assert.False((await db.TransferReceiptDrafts.SingleAsync()).CreationAttempted);
        erp.OnPost = null;
        Assert.True(Assert.IsType<ReceiveTransferResultDto>(Assert.IsType<OkObjectResult>(await ctl.ApproveDraft(IssuanceId)).Value).Success);
        Assert.Equal(2, erp.Posts.Count);
        Assert.Single(erp.Puts);
    }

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
    public async Task EditedReceipt_StaysLocalUntilAuthorizedApproval_AndRetriesAreIdempotent()
    {
        using var db = NewDraftDb();
        var erp = new ReceiveFakeErp();
        var clerk = Ctl(Clerk(), erp, out _, db);
        var bypass = await clerk.Receive(IssuanceId, Edited(2.5m));
        Assert.Equal(409, StatusOf(bypass));
        Assert.Equal("receipt_draft_required", Prop(bypass, "code"));
        Assert.Empty(erp.Gets);
        var saved = Assert.IsType<TransferReceiptDraftDto>(Assert.IsType<OkObjectResult>(await clerk.SaveDraft(IssuanceId, DraftEdited(2.5m))).Value);
        Assert.Equal(3m, Assert.Single(saved.OriginalItems).Qty);
        Assert.Equal(2.5m, Assert.Single(saved.ProposedItems).Qty);
        Assert.Equal(200, StatusOf(await clerk.SaveDraft(IssuanceId, DraftEdited(2.5m))));
        Assert.Equal(409, StatusOf(await clerk.Receive(IssuanceId, new())));
        Assert.Equal(403, StatusOf(await clerk.ApproveDraft(IssuanceId)));
        Assert.Equal(403, StatusOf(await Ctl(Admin(), erp, out _, db).ApproveDraft(IssuanceId)));
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);

        var admin = Admin();
        admin.AllowedFacilityIds = new[] { 11 };
        var approver = Ctl(admin, erp, out _, db);
        var pending = Assert.IsType<List<TransferReceiptDraftDto>>(Assert.IsType<OkObjectResult>(await approver.Drafts()).Value);
        Assert.Equal(IssuanceId, Assert.Single(pending).IssuanceId);
        var r = await approver.ApproveDraft(IssuanceId);
        Assert.Equal(200, StatusOf(r));
        Assert.True(((ReceiveTransferResultDto)((ObjectResult)r).Value!).Success);
        Assert.Equal(200, StatusOf(await approver.ApproveDraft(IssuanceId)));
        Assert.Equal(200, StatusOf(await clerk.Receive(IssuanceId, new ReceiveTransferRequest())));
        var stored = await db.TransferReceiptDrafts.SingleAsync();
        Assert.Equal(admin.UserId, stored.ApprovedByUserId);
        Assert.Equal(7, stored.SubmittedByUserId);
        var post = Assert.Single(erp.Posts);
        Assert.Equal("receipts", post.Path);
        using var body = JsonDocument.Parse(post.Body);
        Assert.Equal(11, body.RootElement.GetProperty("facilityId").GetInt32());
        Assert.Equal(1044, body.RootElement.GetProperty("sourceFacilityId").GetInt32());
        Assert.Equal(IssuanceId, body.RootElement.GetProperty("relatedToInventoryTransactionId").GetInt32());
        Assert.Equal(2.5m, body.RootElement.GetProperty("items")[0].GetProperty("qty").GetDecimal());
        Assert.Equal(new[] { "receipts/" + ReceiptId + "/status/accept" }, erp.Puts);
    }

    private static BranchDbContext NewDraftDb()
    {
        var db = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite("Data Source=:memory:").Options);
        db.Database.OpenConnection();
        db.Database.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task ApproveDraft_FailsClosedOnLookupErrorOrExistingDifferentQuantities()
    {
        using var db = NewDraftDb();
        var erp = new ReceiveFakeErp();
        Assert.Equal(200, StatusOf(await Ctl(Clerk(), erp, out _, db).SaveDraft(IssuanceId, DraftEdited(2m))));
        var admin = Admin();
        admin.HasAllFacilityAccess = true;
        var ctl = Ctl(admin, erp, out _, db);
        erp.ReceiptLookupFailed = true;
        Assert.Equal(502, StatusOf(await ctl.ApproveDraft(IssuanceId)));
        erp.ReceiptLookupFailed = false;
        erp.ReceiptExists = true;
        erp.ReceiptQty = 999m;
        var conflict = await ctl.ApproveDraft(IssuanceId);
        Assert.Equal(409, StatusOf(conflict));
        Assert.Equal("receipt_draft_mismatch", Prop(conflict, "code"));
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
        Assert.Null((await db.TransferReceiptDrafts.SingleAsync()).ApprovedAtUtc);
    }

    [Fact]
    public async Task ApproveDraft_AmbiguousCreationDoesNotPostAgain_AndResumesExistingReceipt()
    {
        using var db = NewDraftDb();
        var erp = new ReceiveFakeErp();
        Assert.Equal(200, StatusOf(await Ctl(Clerk(), erp, out _, db).SaveDraft(IssuanceId, DraftEdited(2m))));
        var admin = Admin();
        admin.HasAllFacilityAccess = true;
        var ctl = Ctl(admin, erp, out _, db);
        erp.OnPost = _ => throw new TaskCanceledException("timeout");
        Assert.Equal(504, StatusOf(await ctl.ApproveDraft(IssuanceId)));
        var unresolved = await ctl.ApproveDraft(IssuanceId);
        Assert.Equal(409, StatusOf(unresolved));
        Assert.Equal("receipt_creation_unresolved", Prop(unresolved, "code"));
        Assert.Single(erp.Posts);
        Assert.Empty(erp.Puts);
        erp.ReceiptExists = true;
        erp.ReceiptQty = 2m;
        Assert.True(Assert.IsType<ReceiveTransferResultDto>(Assert.IsType<OkObjectResult>(await ctl.ApproveDraft(IssuanceId)).Value).Success);
        Assert.Single(erp.Posts);
        Assert.Single(erp.Puts);
    }

    [Theory]
    [InlineData(44)]   // حواله‌ی شعبه‌ی دیگر
    [InlineData(null)] // مقصد نامعلوم
    public async Task Branch_OtherFacilityTransfer_Forbidden_NoWrites(int? destination)
    {
        using var db = NewDraftDb();
        var erp = new ReceiveFakeErp { DestinationFacilityId = destination, ReceiptExists = true };
        var ctl = Ctl(Clerk(), erp, out _, db);
        var r = await ctl.Receive(IssuanceId, new ReceiveTransferRequest());
        Assert.Equal(403, StatusOf(r));
        Assert.Equal(TransferAccessDeniedException.DefaultMessage, Prop(r, "message"));
        Assert.Equal(403, StatusOf(await ctl.SaveDraft(IssuanceId, DraftEdited(1m))));
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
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
            var r = await Ctl(request.Items == null ? Clerk() : Admin(), erp, out _).Receive(IssuanceId, request);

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
    public async Task CorrectionsOff_AdminImpersonating_CanDraftOnly()
    {
        using var db = NewDraftDb();
        var erp = new ReceiveFakeErp();
        var ctl = Ctl(ClerkNoCorrections(impersonator: 1), erp, out _, db);
        Assert.Equal(409, StatusOf(await ctl.Receive(IssuanceId, Edited(2m))));
        Assert.Equal(200, StatusOf(await ctl.SaveDraft(IssuanceId, DraftEdited(2m))));
        Assert.Equal(1, (await db.TransferReceiptDrafts.SingleAsync()).SubmittedByImpersonatorUserId);
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Puts);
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
    public async Task CorrectionsOff_DraftIsRejectedBeforeErp()
    {
        var erp = new ReceiveFakeErp();
        var r = await Ctl(ClerkNoCorrections(), erp, out var factory).SaveDraft(IssuanceId, DraftEdited(2m));
        Assert.Equal(403, StatusOf(r));
        Assert.Equal(0, factory.Created);
    }

    [Theory]
    [InlineData(BranchRoles.Branch, false, true, true)]
    [InlineData(BranchRoles.Branch, false, false, false)]
    [InlineData(BranchRoles.Branch, true, false, true)]
    [InlineData(BranchRoles.SuperAdmin, false, false, true)]
    public void MayEditReceipts_Rule(string role, bool impersonated, bool profileFlag, bool expected)
        => Assert.Equal(expected, BranchRoles.MayEditReceipts(role, impersonated, profileFlag));
}
