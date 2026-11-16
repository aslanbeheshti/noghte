using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Controllers;
using NSSemroonBranchApp.Infrastructure.Auth;

namespace PricingEngineTests;

/// <summary>
/// «مرکز هزینه»ی الزامی در «ثبت حواله»ی شعبه برای پرسنلی (۴) و ملزومات مصرفی (۱۰).
/// ERP جعلی: GETها از روی جدول پاسخ می‌دهند و POST فقط بدنه را ضبط می‌کند (هیچ تماسی با ERP واقعی نیست).
/// </summary>
public class BranchIssuanceCostCenterTests
{
    // همان شکل پاسخ واقعی enums/COST-CENTER (۲۰۲۶-۱۱-۱۶)؛ ۱۳ عمداً غیرفعال، order عمداً با ترتیب آرایه فرق دارد،
    // و ۹۸ عنوان خالی دارد (نباید در نگاشت عنوان بیاید).
    private static readonly string CostCenterEnum = JsonSerializer.Serialize(new
    {
        succeeded = true,
        result = new object[]
        {
            new { code = 2, title = "تولید", isActive = true, order = 2 },
            new { code = 1, title = "مشاعات", isActive = true, order = 1 },
            new { code = 3, title = "انبار", isActive = true, order = 3 },
            new { code = 6, title = "جردن", isActive = true, order = 6 },
            new { code = 13, title = "سازمانی", isActive = false, order = 13 },
            new { code = 98, title = "", isActive = false, order = 98 },
        }
    });

    private const string PostOk = "{\"succeeded\":true,\"result\":\"ISS-1\"}";

    private sealed class RecordingErp : IErpClient
    {
        private readonly Func<string, string> _get;
        private readonly string _postResponse;
        public readonly List<string> Gets = new();
        public readonly List<string> Posts = new();
        public readonly List<string> Bodies = new();
        public RecordingErp(Func<string, string> get, string postResponse = PostOk) { _get = get; _postResponse = postResponse; }

        public Task<string> GetAsync(string path) { Gets.Add(path); return Task.FromResult(_get(path)); }
        public Task<string> PostAsync(string path, object body)
        {
            Posts.Add(path);
            Bodies.Add(JsonSerializer.Serialize(body));
            return Task.FromResult(_postResponse);
        }
        public Task<string> PostAsync(string path) => PostAsync(path, new object());
        public Task<string> PutAsync(string path, object body) => throw new InvalidOperationException("PUT not expected: " + path);
        public Task<string> PutAsync(string path) => throw new InvalidOperationException("PUT not expected: " + path);
    }

    private sealed class Factory : IErpClientFactory
    {
        private readonly IErpClient _client;
        public Factory(IErpClient client) { _client = client; }
        public IErpClient CreateForBranch(string username, string password) => _client;
    }

    private sealed class FakeUsers : ICurrentUserService
    {
        private readonly CurrentUserInfo _user;
        public FakeUsers(CurrentUserInfo user) { _user = user; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(token == "t" ? _user : null);
    }

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, Username = "clerk", FacilityId = facility, FacilityName = "شعبه", Role = "Branch",
        ErpUsername = "erp-user", ErpPasswordDecrypted = "pw"
    };

    private static RecordingErp Erp(bool enumDown = false, string? enumBody = null, string postResponse = PostOk) => new(path =>
    {
        if (path == "enums/COST-CENTER")
        {
            if (enumDown) throw new HttpRequestException("ERP down");
            return enumBody ?? CostCenterEnum;
        }
        throw new InvalidOperationException("GET not expected: " + path);
    }, postResponse);

    private static IssuanceController Controller(RecordingErp erp)
    {
        var controller = new IssuanceController(new FakeUsers(Clerk()), new IssuanceService(new Factory(erp)));
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer t";
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private static RegisterIssuanceRequest Request(int purpose, int? costCenter, int? destination = null, int? wasteReason = null) => new()
    {
        Purpose = purpose,
        Date = new DateOnly(2026, 11, 16),
        DestinationFacilityId = destination,
        WasteReason = wasteReason,
        CostCenter = costCenter,
        Items = { new RegisterIssuanceItemInput { ItemId = 5, UnitId = 3, Qty = 2 } }
    };

    private static async Task<RegisterIssuanceResultDto> Register(RecordingErp erp, RegisterIssuanceRequest request)
    {
        var ok = Assert.IsType<OkObjectResult>(await Controller(erp).Register(request));
        return Assert.IsType<RegisterIssuanceResultDto>(ok.Value);
    }

    private static readonly string[] OldBodyKeys = { "facilityId", "destinationFacilityId", "purpose", "date", "items", "wasteReason" };

    // ------------------------------------------------------------------ ثبت

    [Theory]
    [InlineData(10, 2)] // ملزومات مصرفی ← تولید
    [InlineData(4, 6)]  // پرسنلی ← جردن
    public async Task Register_StaffOrConsumables_SendsCostCenterInErpBody(int purpose, int costCenter)
    {
        var erp = Erp();
        Assert.True((await Register(erp, Request(purpose, costCenter))).Success);

        Assert.Equal("issuances", Assert.Single(erp.Posts));
        using var body = JsonDocument.Parse(Assert.Single(erp.Bodies));
        Assert.Equal(costCenter, body.RootElement.GetProperty("costCenter").GetInt32());
        Assert.Equal(purpose, body.RootElement.GetProperty("purpose").GetInt32());
        Assert.Equal(11, body.RootElement.GetProperty("facilityId").GetInt32());
        Assert.Equal(OldBodyKeys.Append("costCenter"), body.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(4)]
    public async Task Register_MissingCostCenter_Fails_NoErpCall(int purpose)
    {
        var erp = Erp();
        var dto = await Register(erp, Request(purpose, null));
        Assert.False(dto.Success);
        Assert.Equal("مرکز هزینه را انتخاب کنید", dto.Message);
        Assert.Empty(erp.Posts);
        Assert.Empty(erp.Gets);
    }

    [Theory]
    [InlineData(4, 99)] // در enum نیست
    [InlineData(4, 13)] // غیرفعال
    [InlineData(10, 0)]
    public async Task Register_InvalidOrInactiveCostCenter_Fails_NotPosted(int purpose, int costCenter)
    {
        var erp = Erp();
        var dto = await Register(erp, Request(purpose, costCenter));
        Assert.False(dto.Success);
        Assert.Equal("مرکز هزینه معتبر نیست", dto.Message);
        Assert.Empty(erp.Posts);
        Assert.Equal(new[] { "enums/COST-CENTER" }, erp.Gets);
    }

    [Fact]
    public async Task Register_OtherPurpose_IgnoresCostCenter_BodyUnchanged()
    {
        var erp = Erp();
        Assert.True((await Register(erp, Request(7, 2, destination: 43))).Success);

        using var body = JsonDocument.Parse(Assert.Single(erp.Bodies));
        Assert.False(body.RootElement.TryGetProperty("costCenter", out _));
        Assert.Equal(43, body.RootElement.GetProperty("destinationFacilityId").GetInt32());
        // بدنه‌ی دلیل‌های دیگر دقیقاً همان کلیدهای قبلی را دارد
        Assert.Equal(OldBodyKeys, body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Empty(erp.Gets); // enum فقط برای ۴ و ۱۰ خوانده می‌شود
    }

    [Fact]
    public async Task Register_Waste_WithCostCenter_SendsWasteReason_NoCostCenterKey()
    {
        var erp = Erp();
        Assert.True((await Register(erp, Request(2, 2, wasteReason: 5))).Success);

        using var body = JsonDocument.Parse(Assert.Single(erp.Bodies));
        Assert.Equal(5, body.RootElement.GetProperty("wasteReason").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("costCenter", out _));
        Assert.Equal(OldBodyKeys, body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Empty(erp.Gets);
    }

    [Fact]
    public async Task Register_ErpRefusesCostCenterPayload_PersianErrorPassedThrough()
    {
        var erp = Erp(postResponse: "{\"succeeded\":false,\"error\":{\"message\":\"مرکز هزینه برای این انبار مجاز نیست\"}}");
        var dto = await Register(erp, Request(10, 2));
        Assert.False(dto.Success);
        Assert.Equal("مرکز هزینه برای این انبار مجاز نیست", dto.Message);
        using var body = JsonDocument.Parse(Assert.Single(erp.Bodies));
        Assert.Equal(2, body.RootElement.GetProperty("costCenter").GetInt32());
    }

    [Fact]
    public async Task Register_EnumDown_StaffNotPosted_OtherPurposeStillWorks()
    {
        var erp = Erp(enumDown: true);
        var dto = await Register(erp, Request(10, 2));
        Assert.False(dto.Success);
        Assert.Contains("مراکز هزینه", dto.Message);
        Assert.Empty(erp.Posts);

        Assert.True((await Register(erp, Request(7, null, destination: 43))).Success);
        Assert.Single(erp.Posts);
    }

    // ------------------------------------------------------------------ فهرست مراکز هزینه

    [Fact]
    public async Task CostCenters_ActiveOnly_InErpOrder()
    {
        var erp = Erp();
        var ok = Assert.IsType<OkObjectResult>(await Controller(erp).GetCostCenters());
        var list = Assert.IsType<List<PurposeOptionDto>>(ok.Value);
        Assert.Equal(new[] { 1, 2, 3, 6 }, list.Select(c => c.Code));
        Assert.Equal("مشاعات", list[0].Title);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task CostCentersEndpoint_ErpDown_502WithPersianMessage()
    {
        var result = Assert.IsType<ObjectResult>(await Controller(Erp(enumDown: true)).GetCostCenters());
        Assert.Equal(StatusCodes.Status502BadGateway, result.StatusCode);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        Assert.Equal("دریافت مراکز هزینه از ERP ناموفق بود؛ دوباره تلاش کنید.", doc.RootElement.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("{\"succeeded\":false,\"error\":{\"message\":\"x\"}}")]
    [InlineData("{\"succeeded\":true,\"result\":{\"items\":[]}}")]
    [InlineData("not json")]
    public async Task CostCenters_BadEnumResponse_502_AndRegisterRefuses(string enumBody)
    {
        var result = Assert.IsType<ObjectResult>(await Controller(Erp(enumBody: enumBody)).GetCostCenters());
        Assert.Equal(StatusCodes.Status502BadGateway, result.StatusCode);

        var erp = Erp(enumBody: enumBody);
        var dto = await Register(erp, Request(4, 2));
        Assert.False(dto.Success);
        Assert.Contains("مراکز هزینه", dto.Message);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public void CostCentersEndpoint_SameAuthAsPurposes()
    {
        var type = typeof(IssuanceController);
        Assert.Single(type.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false));
        var action = type.GetMethod(nameof(IssuanceController.GetCostCenters))!;
        var purposes = type.GetMethod(nameof(IssuanceController.GetPurposes))!;
        Assert.Equal("cost-centers", action.GetCustomAttribute<HttpGetAttribute>()!.Template);
        Assert.Equal(purposes.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Length,
            action.GetCustomAttributes(typeof(BranchAuthorizeAttribute), false).Length);
    }

    // ------------------------------------------------------------------ حواله‌های من و جزئیات

    // شکل واقعی ردیف لیست ERP (۲۰۲۶-۱۱-۱۶): costCenter دارد، costCenterTitle ندارد.
    private static object Row(int id, int? costCenter, string? costCenterTitle = null)
    {
        var row = new Dictionary<string, object?>
        {
            ["purpose"] = 4, ["purposeTitle"] = "پرسنلی", ["destinationFacilityId"] = null, ["productionPlanId"] = null,
            ["productionPlan"] = null, ["destinationFacilityTitle"] = null, ["wasteReason"] = null,
            ["id"] = id, ["referenceNo"] = "R" + id, ["occuredOn"] = "2026-11-16T00:00:00", ["statusName"] = "موقت"
        };
        if (costCenter.HasValue) row["costCenter"] = costCenter.Value;
        if (costCenterTitle != null) row["costCenterTitle"] = costCenterTitle;
        return row;
    }

    private static RecordingErp ListErp(object[] rows, bool enumDown = false) => new(path =>
    {
        if (path == "enums/COST-CENTER")
        {
            if (enumDown) throw new HttpRequestException("down");
            return CostCenterEnum;
        }
        if (path.StartsWith("issuances/"))
            return JsonSerializer.Serialize(new { succeeded = true, result = rows[0] });
        Assert.StartsWith("issuances?FacilityId=11", path);
        return JsonSerializer.Serialize(new { succeeded = true, result = new { items = rows } });
    });

    [Fact]
    public async Task MyIssuances_ShowsCostCenterTitle_FromEnum()
    {
        var erp = ListErp(new[] { Row(4668, 3), Row(4669, 0), Row(4670, null), Row(4671, 98), Row(4672, 2, "تولید (ERP)") });

        var list = await new IssuanceService(new Factory(erp)).GetMyIssuancesAsync(Clerk(), new IssuanceFilterRequest());
        Assert.Equal(3, list[0].CostCenter);
        Assert.Equal("انبار", list[0].CostCenterTitle);
        Assert.Null(list[1].CostCenter);
        Assert.Null(list[1].CostCenterTitle);
        Assert.Null(list[2].CostCenter);
        Assert.Equal(98, list[3].CostCenter);
        Assert.Null(list[3].CostCenterTitle);                 // عنوان خالی enum نگاشت نمی‌شود
        Assert.Equal("تولید (ERP)", list[4].CostCenterTitle); // costCenterTitle خود ERP، اگر باشد
        Assert.Equal(1, erp.Gets.Count(g => g == "enums/COST-CENTER"));

        var json = JsonSerializer.Serialize(list[0], new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"costCenterTitle\":", json);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task MyIssuances_EnumDown_ListStillReturned()
    {
        var erp = ListErp(new[] { Row(1, 3) }, enumDown: true);
        var row = Assert.Single(await new IssuanceService(new Factory(erp)).GetMyIssuancesAsync(Clerk(), new IssuanceFilterRequest()));
        Assert.Equal(3, row.CostCenter);
        Assert.Null(row.CostCenterTitle);
    }

    [Fact]
    public async Task Detail_ShowsCostCenter()
    {
        var erp = ListErp(new[] { Row(4668, 3) });
        var detail = await new IssuanceService(new Factory(erp)).GetDetailAsync(Clerk(), 4668);
        Assert.NotNull(detail);
        Assert.Equal(3, detail!.CostCenter);
        Assert.Equal("انبار", detail.CostCenterTitle);

        var none = await new IssuanceService(new Factory(ListErp(new[] { Row(5, null) }))).GetDetailAsync(Clerk(), 5);
        Assert.Null(none!.CostCenter);
        Assert.Null(none.CostCenterTitle);
    }

    // ------------------------------------------------------------------ صفحه

    [Fact]
    public void Page_HasCostCenterField_ListColumn_AndDetail()
    {
        var html = File.ReadAllText(Path.Combine(SourceRoot(), "wwwroot", "branch", "issuance.html"));
        Assert.Contains("costCenterCell", html);
        Assert.Contains("/api/branch/Issuance/cost-centers", html);
        Assert.Contains("loadCostCenters", html);
        Assert.Contains("تلاش دوباره", html);
        Assert.Contains("مرکز هزینه", html);
        Assert.Contains("costCenterTitle", html);
    }

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
