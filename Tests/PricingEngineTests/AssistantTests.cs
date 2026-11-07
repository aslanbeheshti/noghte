using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Assistant;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>
/// «دستیار هوشمند (Gemini)»: فقط با HttpMessageHandler جعلی (هرگز Gemini واقعی). پاسخ راهنما، ابزار و پاسخ نهایی،
/// فیلتر نقش (اعلان و اجرا)، حذف ٪ افزایش برای انبار، تنظیم‌نشده، نگاشت 429/timeout/5xx، سقف ۵ فراخوانی، محدودیت درخواست،
/// اعتبارسنجی ورودی، و نبودن کلید API در خروجی تنظیمات و گفتگو.
/// </summary>
public sealed class AssistantTests : IDisposable
{
    private const string ApiKey = "AIzaTestKey-0123456789abcdef";

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 10, 14, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeGemini _gemini = new();
    private readonly ServiceProvider _sp;
    private readonly AssistantRateLimiter _limiter;
    private int _branchA, _branchB;

    public AssistantTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using (var db = new AppDbContext(_options))
        {
            db.Database.EnsureCreated();
            var a = new Branch { Title = "شعبه تجریش", ErpFacilityId = 11, IsActive = true };
            var b = new Branch { Title = "شعبه جردن", ErpFacilityId = 37, IsActive = true };
            db.Branches.AddRange(a, b);
            db.SaveChanges();
            _branchA = a.Id; _branchB = b.Id;
            db.Invoices.AddRange(
                Inv("051010-001", a, new DateOnly(2026, 10, 1), InvoiceStatuses.Active, (1000m, 10m, 2m)),
                Inv("051012-001", b, new DateOnly(2026, 10, 3), InvoiceStatuses.Active, (500m, 0m, 4m)),
                Inv("051012-002", b, new DateOnly(2026, 10, 3), InvoiceStatuses.Cancelled, (9999m, 0m, 1m)),
                Inv("050901-001", a, new DateOnly(2026, 9, 1), InvoiceStatuses.Active, (7777m, 0m, 1m)));
            db.SaveChanges();
        }

        _factory = new FakeFactory(_gemini);
        _limiter = new AssistantRateLimiter(_clock);
        var services = new ServiceCollection();
        services.AddScoped(_ => new AppDbContext(_options));
        services.AddScoped<IInvoiceService>(sp => new InvoiceService(sp.GetRequiredService<AppDbContext>(), new NoStock()));
        services.AddScoped<IDashboardService>(sp => new DashboardService(sp.GetRequiredService<AppDbContext>(), clock: _clock));
        services.AddScoped<IAssistantSettingsService>(sp => new AssistantSettingsService(sp.GetRequiredService<AppDbContext>(), _protector));
        services.AddScoped(sp => new AssistantToolExecutor(sp, _clock));
        services.AddSingleton<IManualPriceService>(_manual);
        services.AddSingleton<ITransferInvoiceService>(_transfers);
        _sp = services.BuildServiceProvider();
    }

    private readonly FakeManualPrices _manual = new();
    private readonly FakeTransfers _transfers = new();

    public void Dispose()
    {
        _sp.Dispose();
        _conn.Dispose();
    }

    private static Invoice Inv(string number, Branch b, DateOnly send, string status, (decimal Base, decimal Pct, decimal Qty) line)
    {
        var unit = InvoiceService.MarkupPriceOf(line.Base, line.Pct);
        var total = Math.Round(unit * line.Qty, 0, MidpointRounding.AwayFromZero);
        return new Invoice
        {
            Number = number, IssueDate = send, SendDate = send, BranchId = b.Id, BranchTitle = b.Title, PriceDate = send,
            Method = InvoiceMethods.Avg, Total = total, Status = status, CreatedBy = "t",
            Lines = { new InvoiceLine { RowNo = 1, PfaId = 300, Code = "F-301", Title = "چلو مرغ", Kind = "final", Unit = "پرس",
                Qty = line.Qty, BaseUnitPrice = line.Base, MarkupPct = line.Pct, UnitPrice = unit, LineTotal = total } }
        };
    }

    private static string Js(object? v) => JsonSerializer.Serialize(v, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private async Task Configure(bool enabled = true, string? key = ApiKey)
    {
        using var scope = _sp.CreateScope();
        var err = await scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>()
            .SaveAsync(new AssistantSettingsUpdate { Enabled = enabled, ApiKey = key, Model = "gemini-2.5-flash" }, "admin");
        Assert.Null(err);
    }

    private readonly FakeFactory _factory;

    private async Task<AssistantOutcome> Chat(string role, string message, List<AssistantTurn>? history = null, int userId = 1, TimeSpan? timeout = null,
        IGeminiClient? gemini = null)
    {
        using var scope = _sp.CreateScope();
        var s = scope.ServiceProvider;
        var client = new GeminiClient(_factory);
        if (timeout != null) client.Timeout = timeout.Value;
        var svc = new AssistantService(s.GetRequiredService<IAssistantSettingsService>(), gemini ?? client, s.GetRequiredService<AssistantToolExecutor>(),
            _limiter, NullLogger<AssistantService>.Instance, _clock);
        return await svc.ChatAsync(new CurrentUserInfoLite(userId, role), new AssistantChatRequest { Message = message, History = history });
    }

    private async Task<JsonObject> Tool(string name, string role, JsonObject? args = null)
    {
        using var scope = _sp.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AssistantToolExecutor>().ExecuteAsync(name, args, role);
    }

    private static List<string> DeclaredTools(JsonObject body)
        => (body["tools"]?[0]?["functionDeclarations"] as JsonArray ?? new JsonArray()).Select(d => (string)d!["name"]!).ToList();

    // ---------------------------------------------------------------- help

    [Fact]
    public async Task HelpQuestion_AnswersFromModel_GuideInSystemPrompt_KeyOnlyInHeader()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => FakeGemini.Text("برای فاکتور شعبه به «فاکتور دستی» بروید."));

        var r = await Chat(Roles.Warehouse, "چطور فاکتور شعبه بسازم؟");

        Assert.Equal(200, r.StatusCode);
        Assert.True(r.Response!.Configured);
        Assert.Contains("فاکتور دستی", r.Response.Reply);
        Assert.Empty(r.Response.Tools);
        var call = Assert.Single(_gemini.Calls);
        Assert.Equal(ApiKey, call.KeyHeader);
        Assert.DoesNotContain(ApiKey, call.Url);
        Assert.EndsWith("/v1beta/models/gemini-2.5-flash:generateContent", call.Url);
        Assert.Contains("فاکتور دستی", (string)call.Body["systemInstruction"]!["parts"]![0]!["text"]!);
        Assert.Equal("چطور فاکتور شعبه بسازم؟", (string)call.Body["contents"]!.AsArray().Last()!["parts"]![0]!["text"]!);
        Assert.Equal("AUTO", (string)call.Body["toolConfig"]!["functionCallingConfig"]!["mode"]!);
    }

    // ---------------------------------------------------------------- tool → final answer

    [Fact]
    public async Task DataQuestion_ToolCallThenFinalAnswer_FunctionResponseCarriesTheNumbers()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => FakeGemini.Call(AssistantTools.InvoiceTotals, new JsonObject { ["from"] = "1405/07/01", ["to"] = "1405/07/30", ["branch_id"] = _branchA }));
        _gemini.Script.Enqueue(_ => FakeGemini.Text("جمع فاکتورهای مهر شعبه تجریش ۲٬۲۰۰ ریال است."));

        var r = await Chat(Roles.Finance, "جمع فاکتورهای مهر شعبه تجریش");

        Assert.Equal(200, r.StatusCode);
        Assert.Equal(new[] { AssistantTools.InvoiceTotals }, r.Response!.Tools);
        Assert.Contains("۲٬۲۰۰", r.Response.Reply);
        Assert.Equal(2, _gemini.Calls.Count);
        var contents = _gemini.Calls[1].Body["contents"]!.AsArray();
        Assert.Equal("model", (string)contents[^2]!["role"]!);
        var fr = contents[^1]!["parts"]![0]!["functionResponse"]!;
        Assert.Equal(AssistantTools.InvoiceTotals, (string)fr["name"]!);
        var result = fr["response"]!["result"]!;
        Assert.Equal(2200m, (decimal)result["activeTotal"]!);   // 1100 × 2؛ شعبه‌ی دیگر و شهریور بیرون
        Assert.Equal(1, (int)result["activeCount"]!);
    }

    [Fact]
    public async Task InvoiceTotals_SumsOnlyActive_ByBranch()
    {
        var r = await Tool(AssistantTools.InvoiceTotals, Roles.Admin, new JsonObject { ["from"] = "2026-09-23", ["to"] = "۱۴۰۵/۰۷/۳۰" });
        Assert.Equal(3, (int)r["count"]!);
        Assert.Equal(1, (int)r["cancelledCount"]!);
        Assert.Equal(2200m + 2000m, (decimal)r["activeTotal"]!);
        Assert.Equal(2, r["byBranch"]!.AsArray().Count);
    }

    // ---------------------------------------------------------------- roles

    [Fact]
    public async Task Viewer_IsNotOfferedInvoiceTools_AndExecutorRejectsThem()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => FakeGemini.Text("نقش شما به فاکتورها دسترسی ندارد."));
        var r = await Chat(Roles.Viewer, "جمع فاکتورهای مهر؟");
        Assert.Equal(200, r.StatusCode);

        var declared = DeclaredTools(_gemini.Calls[0].Body);
        Assert.Equal(new[] { AssistantTools.DashboardKpis, AssistantTools.SavedPrices }, declared);
        Assert.DoesNotContain(AssistantTools.InvoiceTotals, declared);

        // حتی اگر مدل ابزار اعلان‌نشده را بخواهد، اجرا نمی‌شود
        var denied = await Tool(AssistantTools.InvoiceTotals, Roles.Viewer);
        Assert.NotNull(denied["error"]);
        Assert.Null(denied["activeTotal"]);
    }

    /// <summary>نقش‌های RoleAuthorize مؤثر یک action (متد، وگرنه کلاس؛ خالی = همه‌ی نقش‌ها) — از خود کنترلر.</summary>
    private static string[] EndpointRoles(Type controller, string action)
    {
        var m = controller.GetMethods().Single(x => x.Name == action && x.DeclaringType == controller);
        var attr = (RoleAuthorizeAttribute?)m.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).SingleOrDefault()
                   ?? (RoleAuthorizeAttribute)controller.GetCustomAttributes(typeof(RoleAuthorizeAttribute), false).Single();
        var roles = (string[])typeof(RoleAuthorizeAttribute).GetField("_roles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(attr)!;
        return roles.Length == 0 ? Roles.All : roles;
    }

    public static IEnumerable<object[]> ToolEndpoints() => new[]
    {
        new object[] { AssistantTools.DashboardKpis, typeof(DashboardController), nameof(DashboardController.Get) },
        new object[] { AssistantTools.InvoiceTotals, typeof(InvoicesController), nameof(InvoicesController.List) },
        new object[] { AssistantTools.SavedPrices, typeof(HistoryController), nameof(HistoryController.Query) },
        new object[] { AssistantTools.ManualPrices, typeof(ManualPricesController), nameof(ManualPricesController.List) },
        new object[] { AssistantTools.BlockedTransfers, typeof(TransfersController), nameof(TransfersController.List) },
        new object[] { AssistantTools.SepidzComparison, typeof(SalesComparisonController), nameof(SalesComparisonController.Get) },
        new object[] { AssistantTools.ListBranches, typeof(BranchesController), nameof(BranchesController.List) }
    };

    [Theory]
    [MemberData(nameof(ToolEndpoints))]
    public void ToolRoles_EqualTheRealEndpointRoles(string tool, Type controller, string action)
    {
        var expected = EndpointRoles(controller, action).OrderBy(x => x).ToArray();
        var actual = AssistantTools.Find(tool)!.Roles.OrderBy(x => x).ToArray();
        Assert.Equal(expected, actual);
        foreach (var role in Roles.All)
            Assert.Equal(expected.Contains(role), AssistantTools.ForRole(role).Any(t => t.Name == tool));
    }

    [Fact]
    public void EveryTool_IsMappedToAnEndpoint()
        => Assert.Equal(AssistantTools.All.Select(t => t.Name).OrderBy(x => x), ToolEndpoints().Select(r => (string)r[0]).OrderBy(x => x));

    [Fact]
    public async Task Warehouse_InvoiceTotals_HasNoMarkupFields_FinanceHasThem()
    {
        var args = new JsonObject { ["from"] = "1405/07/01", ["to"] = "1405/07/30" };
        var wh = await Tool(AssistantTools.InvoiceTotals, Roles.Warehouse, args);
        var json = wh.ToJsonString();
        Assert.DoesNotContain("beforeMarkup", json);
        Assert.DoesNotContain("afterMarkup", json);
        Assert.DoesNotContain("markupPct", json);
        Assert.DoesNotContain("markupAmount", json);
        Assert.NotNull(wh["markupNote"]);
        Assert.Equal(4200m, (decimal)wh["activeTotal"]!);

        var fin = await Tool(AssistantTools.InvoiceTotals, Roles.Finance, (JsonObject)args.DeepClone());
        Assert.Equal(2000m + 2000m, (decimal)fin["beforeMarkupTotal"]!);  // 1000×2 + 500×4
        Assert.Equal(4200m, (decimal)fin["afterMarkupTotal"]!);
        Assert.Equal(200m, (decimal)fin["markupAmount"]!);
    }

    [Fact]
    public async Task ListBranches_And_Dashboard_Work()
    {
        var b = await Tool(AssistantTools.ListBranches, Roles.Warehouse);
        Assert.Equal(2, b["branches"]!.AsArray().Count);
        var d = await Tool(AssistantTools.DashboardKpis, Roles.Viewer);
        Assert.Equal(JsonValueKind.String, d["invoices"]!.GetValueKind()); // Viewer بخش فاکتور ندارد
        var dw = await Tool(AssistantTools.DashboardKpis, Roles.Warehouse);
        Assert.Equal(JsonValueKind.Object, dw["invoices"]!.GetValueKind());
    }

    // ---------------------------------------------------------------- not configured

    [Fact]
    public async Task NoKey_Returns200ConfiguredFalse_WithAdminHint_NoGeminiCall()
    {
        var admin = await Chat(Roles.Admin, "سلام");
        Assert.Equal(200, admin.StatusCode);
        Assert.False(admin.Response!.Configured);
        Assert.Contains("تنظیمات و اتصال", admin.Response.Hint);
        var viewer = await Chat(Roles.Viewer, "سلام");
        Assert.False(viewer.Response!.Configured);
        Assert.DoesNotContain("کلید API", viewer.Response.Hint);
        Assert.Empty(_gemini.Calls);
    }

    [Fact]
    public async Task Disabled_WithKey_IsNotConfigured()
    {
        await Configure(enabled: false);
        var r = await Chat(Roles.Finance, "سلام");
        Assert.Equal(200, r.StatusCode);
        Assert.False(r.Response!.Configured);
        Assert.Empty(_gemini.Calls);
    }

    // ---------------------------------------------------------------- errors

    [Fact]
    public async Task Gemini429_MapsToQuotaMessage()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("{\"error\":{\"code\":429,\"status\":\"RESOURCE_EXHAUSTED\"}}", Encoding.UTF8, "application/json")
        });
        var r = await Chat(Roles.Finance, "سلام");
        Assert.Equal(429, r.StatusCode);
        Assert.Equal(AssistantService.QuotaMessage, r.Error);
        Assert.StartsWith("سهمیه‌ی رایگان هوش مصنوعی فعلاً تمام شده", r.Error);
    }

    [Fact]
    public async Task Gemini5xx_And_Timeout_And_Network_AreMapped()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });
        var r5 = await Chat(Roles.Finance, "سلام");
        Assert.Equal(502, r5.StatusCode);
        Assert.Equal(AssistantService.FailedMessage, r5.Error);

        _gemini.Delay = TimeSpan.FromSeconds(5);
        _gemini.Script.Enqueue(_ => FakeGemini.Text("دیر"));
        var rt = await Chat(Roles.Finance, "سلام", timeout: TimeSpan.FromMilliseconds(100));
        Assert.Equal(504, rt.StatusCode);
        Assert.Equal(AssistantService.TimeoutMessage, rt.Error);
        _gemini.Delay = null;

        _gemini.Script.Enqueue(_ => throw new HttpRequestException("no route"));
        var rn = await Chat(Roles.Finance, "سلام");
        Assert.Equal(502, rn.StatusCode);
        Assert.Equal(AssistantService.NetworkMessage, rn.Error);
    }

    // ---------------------------------------------------------------- tool loop cap

    [Fact]
    public async Task ToolLoop_StopsAfterFiveCalls_ThenFinalRequestWithModeNone()
    {
        await Configure();
        _gemini.Fallback = body => (string?)body["toolConfig"]?["functionCallingConfig"]?["mode"] == "NONE"
            ? FakeGemini.Text("پاسخ نهایی")
            : FakeGemini.Call(AssistantTools.ListBranches, new JsonObject());

        var r = await Chat(Roles.Admin, "شعب کدامند؟");

        Assert.Equal(200, r.StatusCode);
        Assert.Equal("پاسخ نهایی", r.Response!.Reply);
        Assert.Equal(AssistantService.MaxToolCalls, r.Response.Tools.Count);
        Assert.Equal(AssistantService.MaxToolCalls + 1, _gemini.Calls.Count);
        Assert.Equal("NONE", (string)_gemini.Calls[^1].Body["toolConfig"]!["functionCallingConfig"]!["mode"]!);
        Assert.All(_gemini.Calls.Take(AssistantService.MaxToolCalls), c => Assert.Equal("AUTO", (string)c.Body["toolConfig"]!["functionCallingConfig"]!["mode"]!));
    }

    // ---------------------------------------------------------------- rate limit

    [Fact]
    public async Task RateLimit_EleventhRequestInAMinute_Is429_ThenAllowedAfterAMinute()
    {
        await Configure();
        _gemini.Fallback = _ => FakeGemini.Text("باشه");
        for (var i = 0; i < AssistantRateLimiter.PerMinute; i++)
            Assert.Equal(200, (await Chat(Roles.Viewer, "سلام " + i, userId: 7)).StatusCode);

        var blocked = await Chat(Roles.Viewer, "یازدهمی", userId: 7);
        Assert.Equal(429, blocked.StatusCode);
        Assert.StartsWith("لطفاً کمی صبر کنید", blocked.Error);
        Assert.Equal(AssistantRateLimiter.PerMinute, _gemini.Calls.Count);

        // کاربر دیگر جداست
        Assert.Equal(200, (await Chat(Roles.Viewer, "سلام", userId: 8)).StatusCode);

        _clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(200, (await Chat(Roles.Viewer, "دوباره", userId: 7)).StatusCode);
    }

    [Fact]
    public void RateLimit_DailyCap()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 14, 6, 0, 0, TimeSpan.Zero));
        var limiter = new AssistantRateLimiter(clock);
        for (var i = 0; i < AssistantRateLimiter.PerDay; i++)
        {
            Assert.Null(limiter.TryAcquire(1));
            clock.Advance(TimeSpan.FromSeconds(7)); // ۱۰ در دقیقه رد نشود
        }
        Assert.Contains("روزانه", limiter.TryAcquire(1));
        clock.Advance(TimeSpan.FromDays(1));
        Assert.Null(limiter.TryAcquire(1));
    }

    // ---------------------------------------------------------------- input

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyMessage_Is400(string message)
    {
        await Configure();
        var r = await Chat(Roles.Finance, message);
        Assert.Equal(400, r.StatusCode);
        Assert.Contains("خالی", r.Error);
        Assert.Empty(_gemini.Calls);
    }

    [Fact]
    public async Task TooLongMessage_Is400_ButExactly1000IsAccepted()
    {
        await Configure();
        var r = await Chat(Roles.Finance, new string('ا', 1001));
        Assert.Equal(400, r.StatusCode);
        Assert.Contains("1000", r.Error);
        _gemini.Fallback = _ => FakeGemini.Text("ok");
        Assert.Equal(200, (await Chat(Roles.Finance, new string('ا', 1000))).StatusCode);
    }

    [Fact]
    public void History_TrimmedTo20Turns_InvalidRolesDropped_StartsWithUser()
    {
        var history = Enumerable.Range(0, 30).Select(i => new AssistantTurn { Role = i % 2 == 0 ? "user" : "model", Text = "t" + i }).ToList();
        history.Insert(5, new AssistantTurn { Role = "system", Text = "نادیده" });
        var contents = AssistantService.BuildContents(history, "سؤال");
        Assert.True(contents.Count <= AssistantService.MaxHistoryTurns + 1);
        Assert.Equal("user", (string)contents[0]!["role"]!);
        Assert.DoesNotContain(contents, c => (string)c!["role"]! == "system");
        Assert.Equal("سؤال", (string)contents[^1]!["parts"]![0]!["text"]!);
        Assert.Equal("t29", (string)contents[^2]!["parts"]![0]!["text"]!);
    }

    // ---------------------------------------------------------------- key secrecy

    [Fact]
    public async Task ApiKey_NeverInSettingsGetOrChatResponse_StoredEncrypted()
    {
        await Configure();
        using (var db = new AppDbContext(_options))
        {
            var stored = db.AppSettings.Single(s => s.Key == "Assistant.ApiKeyEncrypted").Value;
            Assert.DoesNotContain(ApiKey, stored);
            Assert.Equal(ApiKey, _protector.Decrypt(JsonSerializer.Deserialize<string>(stored)!));
        }

        using var scope = _sp.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>();
        var controller = new AssistantController(new NoAssistant(), settings)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = "admin", Role = Roles.Admin };
        var get = Assert.IsType<OkObjectResult>(await controller.GetSettings(default));
        var getJson = Js(get.Value);
        Assert.Contains("\"HasApiKey\":true", getJson);
        Assert.DoesNotContain(ApiKey, getJson);
        Assert.DoesNotContain("Encrypted", getJson);
        var status = Js(Assert.IsType<OkObjectResult>(await controller.Status(default)).Value);
        Assert.DoesNotContain(ApiKey, status);

        // ذخیره با کلید خالی کلید قبلی را نگه می‌دارد
        var put = Assert.IsType<OkObjectResult>(await controller.SaveSettings(new AssistantSettingsUpdate { Model = "gemini-2.5-flash", ApiKey = "" }, default));
        Assert.True(((AssistantSettingsDto)put.Value!).HasApiKey);
        Assert.DoesNotContain(ApiKey, Js(put.Value));

        _gemini.Script.Enqueue(_ => FakeGemini.Text("سلام"));
        var chat = await Chat(Roles.Admin, "کلید API چیست؟");
        Assert.DoesNotContain(ApiKey, Js(chat));
        Assert.DoesNotContain(ApiKey, _gemini.Calls[0].Body.ToJsonString());
    }

    [Fact]
    public async Task Settings_RejectsBadModelAndKey_ClearKeyWorks()
    {
        using var scope = _sp.CreateScope();
        var s = scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>();
        Assert.NotNull(await s.SaveAsync(new AssistantSettingsUpdate { Model = "../x?key=1" }, "admin"));
        Assert.NotNull(await s.SaveAsync(new AssistantSettingsUpdate { ApiKey = "has space" }, "admin"));
        Assert.Null(await s.SaveAsync(new AssistantSettingsUpdate { ApiKey = ApiKey }, "admin"));
        Assert.True((await s.GetForUiAsync()).Configured);
        Assert.Null(await s.SaveAsync(new AssistantSettingsUpdate { ClearApiKey = true }, "admin"));
        Assert.False((await s.GetForUiAsync()).HasApiKey);
    }

    // ---------------------------------------------------------------- helpers

    [Theory]
    [InlineData("1405/07/01", 2026, 9, 23)]
    [InlineData("۱۴۰۵/۰۷/۲۲", 2026, 10, 14)]
    [InlineData("1405-07-22", 2026, 10, 14)]
    [InlineData("2026-10-14", 2026, 10, 14)]
    public void TryParseDate_JalaliOrIso(string s, int y, int m, int d)
    {
        Assert.True(AssistantTools.TryParseDate(s, out var date));
        Assert.Equal(new DateOnly(y, m, d), date);
    }

    [Theory]
    [InlineData("1405/13/01")]
    [InlineData("فردا")]
    [InlineData("")]
    public void TryParseDate_Invalid(string s) => Assert.False(AssistantTools.TryParseDate(s, out _));

    [Fact]
    public void Cap_KeepsOutputUnder8KB_AndMarksTruncated()
    {
        var big = new JsonObject
        {
            ["total"] = 123,
            ["rows"] = new JsonArray(Enumerable.Range(0, 500).Select(i => (JsonNode)new JsonObject { ["title"] = "کالای شماره‌ی " + i, ["price"] = i * 1000 }).ToArray())
        };
        var capped = AssistantTools.Cap(big);
        Assert.True(AssistantTools.Size(capped) <= AssistantTools.MaxOutputBytes);
        Assert.True((bool)capped["truncated"]!);
        Assert.Equal(123, (int)capped["total"]!);
        Assert.NotEmpty(capped["rows"]!.AsArray());
    }

    [Fact]
    public void GeminiParse_IgnoresThoughtParts_KeepsModelContentForReplay()
    {
        var reply = GeminiClient.Parse("""
        {"candidates":[{"content":{"role":"model","parts":[{"text":"فکر","thought":true},{"functionCall":{"name":"list_branches","args":{}},"thoughtSignature":"abc"}]},"finishReason":"STOP"}]}
        """);
        Assert.Equal("", reply.Text);
        Assert.Equal("list_branches", Assert.Single(reply.FunctionCalls).Name);
        Assert.Equal("abc", (string)reply.ModelContent!["parts"]![1]!["thoughtSignature"]!);
    }

    // ---------------------------------------------------------------- saved_prices / manual_prices / blocked_transfers

    private void SeedSnapshots()
    {
        using var db = new AppDbContext(_options);
        PriceSnapshotItem Item(string code, string title, string kind, decimal last, decimal avg) => new()
        {
            PfaId = int.Parse(code[2..]), ProductId = 1, Code = code, Title = title, Kind = kind, Unit = "کیلوگرم", LastPrice = last, AvgPrice = avg
        };
        db.PriceSnapshots.AddRange(
            new PriceSnapshot { PriceDate = new DateOnly(2026, 10, 10), CreatedBy = "t", Items = { Item("R-101", "برنج", "raw", 100m, 90m) } },
            new PriceSnapshot
            {
                PriceDate = new DateOnly(2026, 10, 12), CreatedBy = "t",
                Items = { Item("R-101", "برنج", "raw", 120m, 95m), Item("R-102", "روغن كنجد", "raw", 300m, 280m), Item("F-301", "چلو مرغ", "final", 900m, 850m) }
            });
        db.SaveChanges();
    }

    [Fact]
    public async Task SavedPrices_DefaultsToLatestDay_AndFiltersByKindAndTerm()
    {
        SeedSnapshots();
        var latest = await Tool(AssistantTools.SavedPrices, Roles.Viewer);
        Assert.Equal("1405/07/20", (string)latest["from"]!);
        Assert.Equal(3, (int)latest["count"]!);
        Assert.Equal(120m, (decimal)latest["rows"]!.AsArray().Single(r => (string)r!["code"]! == "R-101")!["lastPrice"]!);

        var finals = await Tool(AssistantTools.SavedPrices, Roles.Viewer, new JsonObject { ["kind"] = "final" });
        Assert.Equal("F-301", (string)Assert.Single(finals["rows"]!.AsArray())!["code"]!);

        // ی/ک فارسی در جستجو، ي/ك عربی در داده
        var term = await Tool(AssistantTools.SavedPrices, Roles.Finance, new JsonObject { ["q"] = "کنجد" });
        Assert.Equal("R-102", (string)Assert.Single(term["rows"]!.AsArray())!["code"]!);

        var range = await Tool(AssistantTools.SavedPrices, Roles.Finance, new JsonObject { ["from"] = "1405/07/18", ["to"] = "1405/07/20", ["q"] = "برنج" });
        Assert.Equal(2, (int)range["count"]!);
    }

    [Fact]
    public async Task SavedPrices_And_Sepidz_RejectTooLongRanges()
    {
        var args = new JsonObject { ["from"] = "1404/01/01", ["to"] = "1405/07/30" };
        Assert.Contains("حداکثر", (string)(await Tool(AssistantTools.SavedPrices, Roles.Finance, args))["error"]!);
        Assert.Contains("حداکثر", (string)(await Tool(AssistantTools.SepidzComparison, Roles.Finance, (JsonObject)args.DeepClone()))["error"]!);
    }

    [Fact]
    public async Task ManualPrices_ActiveOnlyByDefault()
    {
        _manual.Rows.Add(new ManualPriceRow { Id = 1, Code = "R-101", Title = "برنج", Unit = "کیلوگرم", UnitPrice = 150m, EffectiveFrom = "2026-10-01", IsActive = true, IsCurrent = true });
        _manual.Rows.Add(new ManualPriceRow { Id = 2, Code = "R-102", Title = "روغن", Unit = "لیتر", UnitPrice = 70m, EffectiveFrom = "2026-09-01", IsActive = false });

        var active = await Tool(AssistantTools.ManualPrices, Roles.Warehouse);
        Assert.Equal(1, (int)active["count"]!);
        var row = Assert.Single(active["rows"]!.AsArray())!;
        Assert.Equal("جاری", (string)row["state"]!);
        Assert.Equal("1405/07/09", (string)row["effectiveFrom"]!);

        var all = await Tool(AssistantTools.ManualPrices, Roles.Finance, new JsonObject { ["active_only"] = false });
        Assert.Equal(2, (int)all["count"]!);
    }

    [Fact]
    public async Task BlockedTransfers_ReturnsOnlyBlockedRows_AndCapsTheRange()
    {
        _transfers.Result = new TransferListResult
        {
            Pending = 1, Blocked = 1, Issued = 1,
            Rows =
            {
                new TransferRow { ReferenceNo = "P-1", State = TransferStates.Pending, Date = "2026-10-02" },
                new TransferRow { ReferenceNo = "B-1", State = TransferStates.Blocked, Date = "2026-10-02", BranchTitle = "شعبه تجریش", Reasons = { "قلم بدون قیمت" } },
                new TransferRow { ReferenceNo = "I-1", State = TransferStates.Issued, Date = "2026-10-02" }
            }
        };
        var r = await Tool(AssistantTools.BlockedTransfers, Roles.Warehouse, new JsonObject { ["from"] = "1405/07/01", ["to"] = "1405/07/22", ["branch_id"] = _branchA });
        var b = Assert.Single(r["blocked"]!.AsArray())!;
        Assert.Equal("B-1", (string)b["referenceNo"]!);
        Assert.Equal("قلم بدون قیمت", (string)b["reasons"]![0]!);
        Assert.Equal(1, (int)r["counts"]!["blocked"]!);
        var call = Assert.Single(_transfers.Calls);
        Assert.Equal((InvoiceKinds.Goods, new DateOnly(2026, 9, 23), new DateOnly(2026, 10, 14), InvoiceMethods.Avg, (int?)_branchA), call);

        var tooLong = await Tool(AssistantTools.BlockedTransfers, Roles.Finance, new JsonObject { ["from"] = "1405/01/01", ["to"] = "1405/07/22" });
        Assert.NotNull(tooLong["error"]);
        Assert.Single(_transfers.Calls); // ERP خوانده نشد
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData("abc")]
    public async Task InvalidBranchId_IsAnError_NotAllBranches(object branch)
    {
        JsonNode value = branch is int i ? JsonValue.Create(i) : JsonValue.Create((string)branch);
        var inv = await Tool(AssistantTools.InvoiceTotals, Roles.Finance, new JsonObject { ["branch_id"] = value });
        Assert.Equal(AssistantToolExecutor.InvalidBranchMessage, (string)inv["error"]!);
        Assert.Null(inv["activeTotal"]);
        var tr = await Tool(AssistantTools.BlockedTransfers, Roles.Finance, new JsonObject { ["branch_id"] = value.DeepClone() });
        Assert.Equal(AssistantToolExecutor.InvalidBranchMessage, (string)tr["error"]!);
        Assert.Empty(_transfers.Calls);
    }

    [Fact]
    public async Task InvoiceTotals_ByBranchHasIdAndTitle_LatestOrderedBySendDate()
    {
        var r = await Tool(AssistantTools.InvoiceTotals, Roles.Admin);
        var byBranch = r["byBranch"]!.AsArray();
        Assert.Contains(byBranch, b => (int)b!["branchId"]! == _branchA && (string)b["branch"]! == "شعبه تجریش");
        var latest = r["latest"]!.AsArray().Select(x => (string)x!["number"]!).ToList();
        Assert.Equal("051012-002", latest[0]); // ۳ مهر، بزرگ‌ترین Id
        Assert.Equal("050901-001", latest[^1]);
        Assert.Null(r["truncated"]);
    }

    // ---------------------------------------------------------------- client / errors (more)

    [Theory]
    [InlineData(400, "{\"error\":{\"code\":400,\"status\":\"INVALID_ARGUMENT\",\"details\":[{\"reason\":\"API_KEY_INVALID\"}]}}", "کلید API")]
    [InlineData(403, "{\"error\":{\"code\":403,\"status\":\"PERMISSION_DENIED\"}}", "کلید API")]
    [InlineData(404, "{\"error\":{\"code\":404,\"status\":\"NOT_FOUND\"}}", "مدل")]
    public async Task AuthAndModelErrors_AdminGetsSpecificHint_OthersGetGenericMessage(int http, string body, string adminWord)
    {
        await Configure();
        HttpResponseMessage Res(JsonObject _) => new((HttpStatusCode)http) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        _gemini.Script.Enqueue(Res);
        var admin = await Chat(Roles.Admin, "سلام", userId: 1);
        Assert.Equal(502, admin.StatusCode);
        Assert.Contains(adminWord, admin.Error);
        Assert.Contains("تنظیمات و اتصال", admin.Error);

        _gemini.Script.Enqueue(Res);
        var fin = await Chat(Roles.Finance, "سلام", userId: 2);
        Assert.Equal(502, fin.StatusCode);
        Assert.StartsWith(AssistantService.FailedMessage, fin.Error);
        Assert.DoesNotContain(adminWord == "مدل" ? "مدل تنظیم" : "کلید API", fin.Error);
    }

    [Fact]
    public async Task LocationNotSupported_MapsToNetworkHint()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"error\":{\"code\":400,\"message\":\"User location is not supported for the API use.\",\"status\":\"FAILED_PRECONDITION\"}}")
        });
        var r = await Chat(Roles.Admin, "سلام");
        Assert.Equal(502, r.StatusCode);
        Assert.Equal(AssistantService.NetworkMessage, r.Error);
    }

    [Fact]
    public async Task HttpClientName_DefaultIsSystemProxy_DirectWhenDisabled()
    {
        await Configure();
        _gemini.Fallback = _ => FakeGemini.Text("ok");
        await Chat(Roles.Finance, "سلام");
        Assert.Equal(GeminiClient.SystemProxyHttpClientName, Assert.Single(_factory.Names));

        using (var scope = _sp.CreateScope())
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>().SaveAsync(new AssistantSettingsUpdate { UseSystemProxy = false }, "admin"));
        await Chat(Roles.Finance, "سلام");
        Assert.Equal(GeminiClient.HttpClientName, _factory.Names[^1]);
    }

    [Fact]
    public async Task PromptBlocked_ReturnsCannedRefusal()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => FakeGemini.Json(new JsonObject { ["promptFeedback"] = new JsonObject { ["blockReason"] = "SAFETY" } }));
        var r = await Chat(Roles.Finance, "سلام");
        Assert.Equal(200, r.StatusCode);
        Assert.Equal(AssistantService.BlockedMessage, r.Response!.Reply);
    }

    [Fact]
    public async Task EmptyTextWithMaxTokens_GivesClearMessage_And8192TokensRequested()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => FakeGemini.Json(new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject { ["content"] = new JsonObject { ["role"] = "model", ["parts"] = new JsonArray() }, ["finishReason"] = "MAX_TOKENS" })
        }));
        var r = await Chat(Roles.Finance, "سلام");
        Assert.Equal(AssistantService.MaxTokensMessage, r.Response!.Reply);
        Assert.Equal(8192, (int)_gemini.Calls[0].Body["generationConfig"]!["maxOutputTokens"]!);
    }

    [Fact]
    public async Task UnexpectedJsonTypes_MapToServerError()
    {
        await Configure();
        _gemini.Script.Enqueue(_ => FakeGemini.Json(new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject { ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = 5 }) }, ["finishReason"] = 7 })
        }));
        Assert.NotNull(GeminiClient.Parse("{\"candidates\":[{\"finishReason\":7,\"content\":{\"parts\":[{\"functionCall\":{\"name\":3}}]}}]}"));
        var r = await Chat(Roles.Finance, "سلام");
        Assert.Equal(200, r.StatusCode); // نوع‌های غیرمنتظره نادیده گرفته می‌شوند، نه استثنا
        var ex = Assert.Throws<GeminiException>(() => GeminiClient.Parse("[1,2]"));
        Assert.Equal(GeminiErrorKind.Server, ex.Kind);
        Assert.Equal(GeminiErrorKind.Server, Assert.Throws<GeminiException>(() => GeminiClient.Parse("not json")).Kind);
    }

    [Fact]
    public async Task KeyEncryptedWithAnotherServerKey_IsNotConfigured_InChatAndStatus()
    {
        using (var db = new AppDbContext(_options))
            Assert.Null(await new AssistantSettingsService(db, new ErpCredentialProtector(ErpCredentialProtector.GenerateNewKey()))
                .SaveAsync(new AssistantSettingsUpdate { ApiKey = ApiKey, Enabled = true }, "admin"));

        var chat = await Chat(Roles.Admin, "سلام");
        Assert.Equal(200, chat.StatusCode);
        Assert.False(chat.Response!.Configured);
        Assert.Empty(_gemini.Calls);

        using var scope = _sp.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>();
        var ui = await settings.GetForUiAsync();
        Assert.True(ui.HasApiKey);
        Assert.False(ui.Configured);
        var controller = new AssistantController(new NoAssistant(), settings) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        controller.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = "admin", Role = Roles.Admin };
        Assert.Contains("\"configured\":false", Js(Assert.IsType<OkObjectResult>(await controller.Status(default)).Value));
    }

    [Fact]
    public async Task NonGeminiException_Is500_WithFailedMessage()
    {
        await Configure();
        var r = await Chat(Roles.Finance, "سلام", gemini: new ThrowingGemini());
        Assert.Equal(500, r.StatusCode);
        Assert.Equal(AssistantService.FailedMessage, r.Error);
        Assert.DoesNotContain("متن داخلی", Js(r));
    }

    [Fact]
    public async Task TurnDeadline_MapsToTimeout()
    {
        await Configure();
        _gemini.Delay = TimeSpan.FromSeconds(5);
        _gemini.Script.Enqueue(_ => FakeGemini.Text("دیر"));
        using var scope = _sp.CreateScope();
        var s = scope.ServiceProvider;
        var svc = new AssistantService(s.GetRequiredService<IAssistantSettingsService>(), new GeminiClient(_factory), s.GetRequiredService<AssistantToolExecutor>(),
            _limiter, NullLogger<AssistantService>.Instance, _clock) { Deadline = TimeSpan.FromMilliseconds(100) };
        var r = await svc.ChatAsync(new CurrentUserInfoLite(1, Roles.Finance), new AssistantChatRequest { Message = "سلام" });
        Assert.Equal(504, r.StatusCode);
        Assert.Equal(AssistantService.TimeoutMessage, r.Error);
        Assert.DoesNotContain("۳۰", AssistantService.TimeoutMessage);
    }

    [Fact]
    public void RateLimit_DailyCapResetsAtTehranMidnight()
    {
        // 20:00 UTC = 23:30 تهران؛ نیمه‌شب تهران = 20:30 UTC
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 14, 20, 0, 0, TimeSpan.Zero));
        var limiter = new AssistantRateLimiter(clock);
        for (var i = 0; i < AssistantRateLimiter.PerDay; i++)
        {
            Assert.Null(limiter.TryAcquire(1));
            clock.Advance(TimeSpan.FromSeconds(7));
        }
        Assert.Contains("روزانه", limiter.TryAcquire(1)); // هنوز 20:23 UTC، همان روز تهران
        clock.Advance(TimeSpan.FromMinutes(10));        // 20:33 UTC = 00:03 روز بعد تهران (کمتر از یک روز گذشته)
        Assert.Null(limiter.TryAcquire(1));
    }

    [Fact]
    public void History_EndingWithUserTurn_NoConsecutiveUserTurns()
    {
        var history = new List<AssistantTurn>
        {
            new() { Role = "user", Text = "a" }, new() { Role = "model", Text = "b" }, new() { Role = "user", Text = "c (بی‌پاسخ)" }
        };
        var contents = AssistantService.BuildContents(history, "تازه");
        var roles = contents.Select(c => (string)c!["role"]!).ToList();
        Assert.Equal(new[] { "user", "model", "user" }, roles);
        Assert.Equal("تازه", (string)contents[^1]!["parts"]![0]!["text"]!);
    }

    [Theory]
    [InlineData("5/07/01")]
    [InlineData("1600/01/01")]
    [InlineData("2200-01-01")]
    [InlineData("1250/01/01")]
    public void TryParseDate_RejectsOutOfRangeYears(string s) => Assert.False(AssistantTools.TryParseDate(s, out _));

    // ---------------------------------------------------------------- test connection

    private async Task<IActionResult> TestConnection(AssistantSettingsUpdate request)
    {
        using var scope = _sp.CreateScope();
        var controller = new AssistantController(new NoAssistant(), scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = "admin", Role = Roles.Admin };
        return await controller.TestConnection(request, new GeminiClient(_factory), NullLogger<AssistantController>.Instance, default);
    }

    [Fact]
    public async Task TestConnection_SavedOrFormKey_ProxyChoice_SavesNothing_NeverReturnsKey()
    {
        await Configure();
        _gemini.Fallback = _ => FakeGemini.Text("OK");

        // کلید خالی = کلید ذخیره‌شده؛ پراکسی طبق تنظیم ذخیره‌شده (پیش‌فرض روشن)
        var ok = Assert.IsType<OkObjectResult>(await TestConnection(new AssistantSettingsUpdate { ApiKey = "" }));
        Assert.DoesNotContain(ApiKey, Js(ok.Value));
        Assert.Equal(ApiKey, _gemini.Calls[^1].KeyHeader);
        Assert.Contains("gemini-2.5-flash:generateContent", _gemini.Calls[^1].Url);
        Assert.Equal(GeminiClient.SystemProxyHttpClientName, _factory.Names[^1]);

        // مقادیر فرم (ذخیره‌نشده) استفاده می‌شوند و چیزی ذخیره نمی‌شود
        const string formKey = "AIza-form-key-not-saved";
        Assert.IsType<OkObjectResult>(await TestConnection(new AssistantSettingsUpdate { ApiKey = formKey, Model = "gemini-2.0-flash", UseSystemProxy = false }));
        Assert.Equal(formKey, _gemini.Calls[^1].KeyHeader);
        Assert.Contains("gemini-2.0-flash:generateContent", _gemini.Calls[^1].Url);
        Assert.Equal(GeminiClient.HttpClientName, _factory.Names[^1]);
        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IAssistantSettingsService>();
        var saved = await svc.GetAsync();
        Assert.Equal(ApiKey, svc.GetApiKey(saved));
        Assert.Equal("gemini-2.5-flash", saved.Model);
        Assert.True(saved.UseSystemProxy);
    }

    [Fact]
    public async Task TestConnection_NoKey_BadModel_AndGeminiErrors_ArePersian400()
    {
        var noKey = Assert.IsType<BadRequestObjectResult>(await TestConnection(new AssistantSettingsUpdate()));
        Assert.Contains("کلید API", Js(noKey.Value));
        Assert.Empty(_gemini.Calls);

        await Configure();
        Assert.IsType<BadRequestObjectResult>(await TestConnection(new AssistantSettingsUpdate { Model = "bad model/../x" }));
        Assert.Empty(_gemini.Calls);

        _gemini.Script.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var quota = Assert.IsType<BadRequestObjectResult>(await TestConnection(new AssistantSettingsUpdate()));
        Assert.Contains(AssistantService.QuotaMessage, Js(quota.Value));

        _gemini.Script.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"error\":{\"status\":\"FAILED_PRECONDITION\",\"message\":\"User location is not supported\"}}")
        });
        var location = Assert.IsType<BadRequestObjectResult>(await TestConnection(new AssistantSettingsUpdate()));
        Assert.Contains(AssistantService.NetworkMessage, Js(location.Value));

        _gemini.Script.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var auth = Assert.IsType<BadRequestObjectResult>(await TestConnection(new AssistantSettingsUpdate()));
        Assert.Contains("کلید API دستیار معتبر نیست", Js(auth.Value));
        Assert.DoesNotContain(ApiKey, Js(auth.Value));
    }

    // ---------------------------------------------------------------- fakes

    internal sealed record GeminiCall(string Url, string? KeyHeader, JsonObject Body);

    private sealed class FakeGemini : HttpMessageHandler
    {
        public readonly List<GeminiCall> Calls = new();
        public readonly Queue<Func<JsonObject, HttpResponseMessage>> Script = new();
        public Func<JsonObject, HttpResponseMessage>? Fallback;
        public TimeSpan? Delay;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
            Calls.Add(new GeminiCall(req.RequestUri!.ToString(), req.Headers.TryGetValues("x-goog-api-key", out var v) ? v.Single() : null, body));
            var next = Script.Count > 0 ? Script.Dequeue() : Fallback ?? throw new InvalidOperationException("پاسخ جعلی تعریف نشده");
            if (Delay != null) await Task.Delay(Delay.Value, ct);
            return next(body);
        }

        public static HttpResponseMessage Json(JsonObject o) => new(HttpStatusCode.OK) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };

        public static HttpResponseMessage Text(string text) => Json(new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject { ["role"] = "model", ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) },
                ["finishReason"] = "STOP"
            })
        });

        public static HttpResponseMessage Call(string name, JsonObject args) => Json(new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject
                {
                    ["role"] = "model",
                    ["parts"] = new JsonArray(new JsonObject { ["functionCall"] = new JsonObject { ["name"] = name, ["args"] = args } })
                },
                ["finishReason"] = "STOP"
            })
        });
    }

    private sealed class FakeFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public readonly List<string> Names = new();
        public FakeFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name)
        {
            Names.Add(name);
            return new(_handler, disposeHandler: false);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        private DateTimeOffset _now;
        public FixedClock(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class NoStock : ICentralStockService
    {
        public Task<CentralStock> GetAsync(DateOnly date, CancellationToken ct = default) => throw new InvalidOperationException("دستیار نباید موجودی بخواند");
    }

    private sealed class NoAssistant : IAssistantService
    {
        public Task<AssistantOutcome> ChatAsync(CurrentUserInfoLite user, AssistantChatRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    }

    /// <summary>Gemini که خطای غیر Gemini می‌دهد (مثل باگ یا خطای پیش‌بینی‌نشده)</summary>
    private sealed class ThrowingGemini : IGeminiClient
    {
        public Task<GeminiReply> GenerateAsync(GeminiRequest request, string apiKey, string model, bool useSystemProxy, CancellationToken ct = default)
            => throw new InvalidOperationException("متن داخلی که نباید به کاربر برسد");
    }

    private sealed class FakeManualPrices : IManualPriceService
    {
        public List<ManualPriceRow> Rows { get; } = new();
        public Task<ManualPriceListResult> ListAsync(int? pfaId = null, CancellationToken ct = default)
            => Task.FromResult(new ManualPriceListResult { Today = "2026-10-14", Rows = Rows.ToList() });
        public Task<ManualPriceRow> AddAsync(AddManualPriceRequest request, string user, CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید بنویسد");
        public Task<ManualPriceRow> DeactivateAsync(int id, string user, CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید بنویسد");
        public Task<ManualPriceItemsResult> ItemsAsync(CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید ERP بخواند");
    }

    private sealed class FakeTransfers : ITransferInvoiceService
    {
        public TransferListResult Result { get; set; } = new();
        public readonly List<(string Kind, DateOnly From, DateOnly To, string Method, int? BranchId)> Calls = new();

        public Task<TransferListResult> ListAsync(string kind, DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default)
        {
            Calls.Add((kind, from, to, method, branchId));
            return Task.FromResult(Result);
        }

        public Task<TransferListResult> ListAsync(DateOnly from, DateOnly to, string method, int? branchId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy, CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید بنویسد");
        public Task<TransferIssueResult> IssueAsync(IReadOnlyCollection<int> issuanceIds, string method, string createdBy, IReadOnlyDictionary<int, TransferMarkup>? markups, CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید بنویسد");
        public Task<TransferIssueResult> IssueRangeAsync(DateOnly from, DateOnly to, string method, string createdBy, CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید بنویسد");
        public Task<TransferIssueResult> RunNightlyAsync(DateOnly today, DateOnly autoIssueFrom, string method, CancellationToken ct = default) => throw new NotSupportedException("دستیار نباید بنویسد");
    }
}
