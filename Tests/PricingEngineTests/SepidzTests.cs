using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;
using NSShemroonPricingApp.Infrastructure.BackgroundJobs;
using NSShemroonPricingApp.Infrastructure.Persistence;
using NSShemroonPricingApp.Infrastructure.Sepidz;

namespace PricingEngineTests;

/// <summary>
/// سپیدز: کلاینت فقط‌خواندنی (با HttpMessageHandler جعلی؛ هرگز سرور واقعی)، ذخیره‌ی upsert، نگاشت شعب،
/// و «مقایسه فروش و بهای ارسالی».
/// </summary>
public class SepidzTests : IDisposable
{
    private const string BaseUrl = "http://93.118.106.1:44800";
    private const string Password = "pw-secret-۱۲۳";
    private static readonly DateOnly Today = new(2026, 10, 14);

    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ErpCredentialProtector _protector = new(ErpCredentialProtector.GenerateNewKey());

    public SepidzTests()
    {
        _conn.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options;
        using var db = new AppDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext Db() => new(_options);

    /// <summary>JSON بدون escape نویسه‌های فارسی (تا بررسی «رمز در خروجی نیست» واقعاً معنا داشته باشد)</summary>
    private static string Js(object? v) => JsonSerializer.Serialize(v, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    // ======================= Sepidz جعلی =======================

    internal sealed record Call(string Method, string Path, string Query, string? Auth, string? Body);

    internal sealed class FakeSepidz : HttpMessageHandler
    {
        public readonly List<Call> Calls = new();
        public string ValidToken = "";
        private int _seq;
        public bool AlreadyExistFirst;
        public string LoginFormat = "string"; // string / object / raw
        public int MaxRowsPerPage = 1000;
        public int InvalidateAfterSalesCall = -1;
        private int _salesCalls;
        public Exception? Throw;
        public Dictionary<string, List<object>> SalesByDayStart = new();

        public IEnumerable<Call> To(string path) => Calls.Where(c => c.Path == path);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (Throw != null) throw Throw;
            var path = req.RequestUri!.AbsolutePath.TrimStart('/');
            var query = req.RequestUri.Query.TrimStart('?');
            var auth = req.Headers.Authorization?.ToString();
            var body = req.Content == null ? null : await req.Content.ReadAsStringAsync(ct);
            Calls.Add(new Call(req.Method.Method, path, Uri.UnescapeDataString(query), auth, body));
            var authed = ValidToken.Length > 0 && auth == "Bearer " + ValidToken;

            switch (path)
            {
                case "api/Authorization/GetUserList":
                    return Json(200, new object[]
                    {
                        new { Id = 3, UserName = "cashier", DisplayName = "صندوق", IsEnabled = true, Branches = new[] { new { BranchId = 2, IsActive = true } } },
                        new { Id = 7, UserName = "Report", DisplayName = "گزارش", IsEnabled = true, Branches = new[] { new { BranchId = 1, IsActive = true } } }
                    });
                case "api/Authorization/Login":
                {
                    var b = JsonNode.Parse(body!)!;
                    if ((string?)b["Password"] != Password) return Json(400, "نام کاربری یا رمز عبور اشتباه است.");
                    if (AlreadyExistFirst && !(bool)b["AlReadyExistChecked"]!) return Json(200, new { Status = 0 });
                    ValidToken = "eyJ.tok" + (++_seq) + ".sig";
                    return LoginFormat switch
                    {
                        "object" => Json(200, new { token = ValidToken }),
                        "raw" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ValidToken) },
                        _ => Json(200, ValidToken)
                    };
                }
                case "api/Authorization/Logout":
                    ValidToken = "";
                    return Json(200, true);
                case "api/Branch/ReadBranchLookUp":
                    return Json(200, new object[] { new { Id = 2, Title = "شیکاگو گریل قائم" }, new { Id = 11, Title = "فرش باکس جردن" } });
                case "api/FiscalYear/CurrentFiscalYear/":
                    return authed ? Json(200, new { Id = 2, Year = 1405, Title = "1405" }) : Json(401, "");
                case "api/FiscalYear/FiscalYear":
                    return authed ? Json(200, new object[] { new { Id = 1, Year = 1404 }, new { Id = 2, Year = 1405 } }) : Json(401, "");
                case "api/SaleReview/BranchSaleComparison":
                {
                    if (!authed) return Json(401, "");
                    _salesCalls++;
                    if (_salesCalls == InvalidateAfterSalesCall) ValidToken = "expired-elsewhere";
                    var filters = JsonNode.Parse(body!)!.AsArray();
                    var start = (string)filters.First(f => (string?)f!["Filed"] == "VoucherDate")!["Value"]!;
                    var skip = (int)filters[0]!["Skip"]!;
                    var take = Math.Min((int)filters[0]!["Take"]!, MaxRowsPerPage);
                    var rows = SalesByDayStart.TryGetValue(start, out var l) ? l : new List<object>();
                    return Json(200, new { Data = rows.Skip(skip).Take(take).ToList(), TotalPage = rows.Count });
                }
                default:
                    return Json(404, "");
            }
        }

        private static HttpResponseMessage Json(int status, object? value) => new((HttpStatusCode)status)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
        };
    }

    private sealed class FakeFactory : ISepidzClientFactory
    {
        public readonly FakeSepidz Handler;
        public FakeFactory(FakeSepidz h) => Handler = h;
        public ISepidzClient Create(SepidzConnection c) => new SepidzClient(new HttpClient(Handler, false), c);
    }

    private static SepidzConnection Conn(int branch = 1) => new() { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = branch };

    private static object Sale(int id, string title, decimal payable, decimal tax = 0, decimal ship = 0, decimal debit = 0, decimal count = 10) => new
    {
        BranchId = id, BranchTitle = title, PayableTotal = payable, TotalTax = tax, TotalShippingCost = ship,
        TotalDiscount = 5.0m, TotalDebit = debit, TotalCredit = 0.0m, InvoiceCount = count, Total = payable, TotalTip = 0.0m
    };

    private async Task<SepidzSettingsService> ConfiguredSettings(AppDbContext db)
    {
        var s = new SepidzSettingsService(db, _protector);
        Assert.Null(await s.SaveAsync(new SepidzSettingsUpdate { BaseUrl = BaseUrl, Username = "report", Password = Password, LoginBranchId = 1, LoginBranchTitle = "دفتر مرکزی" }, "admin"));
        return s;
    }

    private (int T, int J, int S) SeedBranches()
    {
        using var db = Db();
        var t = new Branch { Title = "انبار شعبه تجریش", ErpFacilityId = 11 };
        var j = new Branch { Title = "انبار شعبه جردن", ErpFacilityId = 37 };
        var s = new Branch { Title = "انبار شعبه سازمانی", ErpFacilityId = 41 };
        db.Branches.AddRange(t, j, s);
        db.SaveChanges();
        return (t.Id, j.Id, s.Id);
    }

    // ======================= ورود و توکن =======================

    [Theory]
    [InlineData("string")]
    [InlineData("object")]
    [InlineData("raw")]
    public async Task Login_SendsFormBody_ReusesTokenAcrossDays_AndLogsOutOnce(string format)
    {
        SeedBranches();
        var fake = new FakeSepidz { LoginFormat = format };
        fake.SalesByDayStart[SepidzClient.TehranDayStartUtc(new DateOnly(2026, 10, 1))] = new() { Sale(2, "شیکاگو گریل قائم", 1000) };
        using var db = Db();
        var svc = new SepidzSalesService(db, await ConfiguredSettings(db), new FakeFactory(fake), () => Today);

        var r = await svc.FetchRangeAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 3), "admin", null, CancellationToken.None);

        Assert.Equal(3, r.Days);
        var login = Assert.Single(fake.To(SepidzClient.PathLogin));
        Assert.Single(fake.To(SepidzClient.PathUserList));
        Assert.Equal("POST", login.Method);
        Assert.Equal("ComputerName=" + SepidzClient.ClientKey, login.Query);
        Assert.Null(login.Auth);
        var body = JsonNode.Parse(login.Body!)!;
        Assert.Equal(7, (int)body["Id"]!);
        Assert.Equal("Report", (string?)body["UserName"]);
        Assert.Equal(1, (int)body["BranchId"]!);
        Assert.Equal(Password, (string?)body["Password"]);
        Assert.False((bool)body["AlReadyExistChecked"]!);
        Assert.False((bool)body["RememberMe"]!);
        var sales = fake.To(SepidzClient.PathBranchSales).ToList();
        Assert.Equal(3, sales.Count);
        Assert.All(sales, c => Assert.Equal("Bearer eyJ.tok1.sig", c.Auth));
        var logout = Assert.Single(fake.To(SepidzClient.PathLogout));
        Assert.Equal("Bearer eyJ.tok1.sig", logout.Auth);
        Assert.Equal("", fake.ValidToken);
    }

    [Fact]
    public async Task Login_AlreadyLoggedInElsewhere_RetriesOnceWithAlreadyExistChecked()
    {
        var fake = new FakeSepidz { AlreadyExistFirst = true };
        await using var client = new SepidzClient(new HttpClient(fake, false), Conn());
        await client.LoginAsync();
        var logins = fake.To(SepidzClient.PathLogin).ToList();
        Assert.Equal(2, logins.Count);
        Assert.False((bool)JsonNode.Parse(logins[0].Body!)!["AlReadyExistChecked"]!);
        Assert.True((bool)JsonNode.Parse(logins[1].Body!)!["AlReadyExistChecked"]!);
        Assert.True(client.IsLoggedIn);
    }

    [Fact]
    public async Task On401_ReloginsOnceAndRetries()
    {
        var fake = new FakeSepidz { InvalidateAfterSalesCall = 1 };
        fake.SalesByDayStart[SepidzClient.TehranDayStartUtc(new DateOnly(2026, 10, 2))] = new() { Sale(2, "قائم", 500) };
        await using var client = new SepidzClient(new HttpClient(fake, false), Conn());
        await client.GetBranchSalesAsync(new DateOnly(2026, 10, 1));
        var rows = await client.GetBranchSalesAsync(new DateOnly(2026, 10, 2)); // توکن از جای دیگر باطل شد → ۴۰۱ → ورود دوباره

        Assert.Single(rows);
        Assert.Equal(2, fake.To(SepidzClient.PathLogin).Count());
        var sales = fake.To(SepidzClient.PathBranchSales).ToList();
        Assert.Equal(3, sales.Count); // ۱ موفق + ۱ رد (۴۰۱) + ۱ تکرار
        Assert.Equal("Bearer eyJ.tok2.sig", sales[2].Auth);
    }

    [Fact]
    public async Task WrongPassword_PersianMessage_NoAddressNoPassword()
    {
        var fake = new FakeSepidz();
        var conn = Conn(); conn.Password = "wrong-pass";
        await using var client = new SepidzClient(new HttpClient(fake, false), conn);
        var ex = await Assert.ThrowsAsync<SepidzException>(() => client.LoginAsync());
        Assert.Contains("ورود به سپیدز ناموفق بود", ex.Message);
        Assert.DoesNotContain("93.118", ex.Message);
        Assert.DoesNotContain("wrong-pass", ex.Message);
    }

    [Fact]
    public async Task UnknownOrNoBranchUser_RejectedBeforeLogin()
    {
        var fake = new FakeSepidz();
        var c1 = Conn(); c1.Username = "nobody";
        await using (var client = new SepidzClient(new HttpClient(fake, false), c1))
            Assert.Contains("پیدا نشد", (await Assert.ThrowsAsync<SepidzException>(() => client.LoginAsync())).Message);
        await using (var client = new SepidzClient(new HttpClient(fake, false), Conn(branch: 5)))
            Assert.Contains("دسترسی ندارد", (await Assert.ThrowsAsync<SepidzException>(() => client.LoginAsync())).Message);
        Assert.Empty(fake.To(SepidzClient.PathLogin));
    }

    [Fact]
    public async Task NetworkError_HidesServerAddress()
    {
        var fake = new FakeSepidz { Throw = new HttpRequestException("No connection could be made (93.118.106.1:44800)") };
        await using var client = new SepidzClient(new HttpClient(fake, false), Conn());
        var ex = await Assert.ThrowsAsync<SepidzException>(() => client.LoginAsync());
        Assert.Equal("ارتباط با سرور سپیدز برقرار نشد.", ex.Message);
        Assert.DoesNotContain("93.118", ex.Message);
        Assert.DoesNotContain("44800", ex.Message);
    }

    [Fact]
    public void ServerMessage_DropsMessagesWithAddresses()
    {
        Assert.Equal("کاربر غیرفعال است.", SepidzClient.ServerMessage("\"کاربر غیرفعال است.\""));
        Assert.Null(SepidzClient.ServerMessage("{\"Message\":\"error at http://93.118.106.1:44800/api\"}"));
        Assert.Null(SepidzClient.ServerMessage("{\"Message\":\"db 10.0.0.12 down\"}"));
    }

    // ======================= بدنه‌ی درخواست: مرز روز و سال مالی =======================

    [Theory]
    [InlineData("2026-10-14", "2026-10-13T20:30:00.000Z")]
    [InlineData("2026-03-21", "2026-03-20T20:30:00.000Z")] // ۱ فروردین ۱۴۰۵
    [InlineData("2026-06-01", "2026-05-31T20:30:00.000Z")]
    public void TehranDayStart_IsPreviousDay2030Utc(string day, string expected)
        => Assert.Equal(expected, SepidzClient.TehranDayStartUtc(DateOnly.Parse(day)));

    [Fact]
    public async Task SalesRequest_HasDayBoundaries_FiscalYear_AndGridPaging()
    {
        var fake = new FakeSepidz();
        await using var client = new SepidzClient(new HttpClient(fake, false), Conn());
        await client.GetBranchSalesAsync(new DateOnly(2026, 10, 14));

        var call = Assert.Single(fake.To(SepidzClient.PathBranchSales));
        Assert.Equal("POST", call.Method);
        var f = JsonNode.Parse(call.Body!)!.AsArray();
        Assert.Equal(4, f.Count);
        Assert.All(f, x => { Assert.Equal("F", (string?)x!["Type"]); Assert.Equal(0, (int)x["Skip"]!); Assert.Equal(SepidzClient.PageSize, (int)x["Take"]!); });
        Assert.Equal("FiscalYearId", (string?)f[0]!["Filed"]); Assert.Equal(2, (int)f[0]!["Value"]!); Assert.Equal("eq", (string?)f[0]!["Operator"]);
        Assert.Equal("VoucherDate", (string?)f[1]!["Filed"]); Assert.Equal("gte", (string?)f[1]!["Operator"]); Assert.Equal("2026-10-13T20:30:00.000Z", (string?)f[1]!["Value"]);
        Assert.Equal("VoucherDate", (string?)f[2]!["Filed"]); Assert.Equal("lte", (string?)f[2]!["Operator"]); Assert.Equal("2026-10-13T20:30:00.000Z", (string?)f[2]!["Value"]);
        Assert.Equal("IncludeTime", (string?)f[3]!["Filed"]); Assert.False((bool)f[3]!["Value"]!);
        // سال مالی جاری کافی بود: فهرست سال‌ها خوانده نشد
        Assert.Single(fake.To(SepidzClient.PathCurrentFiscalYear));
        Assert.Empty(fake.To(SepidzClient.PathFiscalYears));
    }

    [Fact]
    public async Task DayInPreviousJalaliYear_UsesFiscalYearList()
    {
        var fake = new FakeSepidz();
        await using var client = new SepidzClient(new HttpClient(fake, false), Conn());
        await client.GetBranchSalesAsync(new DateOnly(2026, 3, 20)); // ۲۹ اسفند ۱۴۰۴
        await client.GetBranchSalesAsync(new DateOnly(2026, 3, 21)); // ۱ فروردین ۱۴۰۵
        var calls = fake.To(SepidzClient.PathBranchSales).ToList();
        Assert.Equal(1, (int)JsonNode.Parse(calls[0].Body!)!.AsArray()[0]!["Value"]!);
        Assert.Equal(2, (int)JsonNode.Parse(calls[1].Body!)!.AsArray()[0]!["Value"]!);
        Assert.Single(fake.To(SepidzClient.PathFiscalYears)); // کش
        Assert.Single(fake.To(SepidzClient.PathCurrentFiscalYear));
    }

    [Fact]
    public async Task Paging_PullsEveryPageUntilTotal()
    {
        var fake = new FakeSepidz { MaxRowsPerPage = 3 };
        fake.SalesByDayStart[SepidzClient.TehranDayStartUtc(new DateOnly(2026, 10, 13))] =
            Enumerable.Range(1, 7).Select(i => Sale(i, "شعبه " + i, i * 100)).ToList();
        await using var client = new SepidzClient(new HttpClient(fake, false), Conn());
        var rows = await client.GetBranchSalesAsync(new DateOnly(2026, 10, 13));

        Assert.Equal(Enumerable.Range(1, 7), rows.Select(r => r.BranchId));
        var skips = fake.To(SepidzClient.PathBranchSales).Select(c => (int)JsonNode.Parse(c.Body!)!.AsArray()[0]!["Skip"]!).ToList();
        Assert.Equal(new[] { 0, 3, 6 }, skips);
        Assert.Equal(700m, rows[6].PayableTotal);
        Assert.Equal(10, rows[0].InvoiceCount);
    }

    // ======================= فقط فراخوانی‌های مجاز =======================

    [Fact]
    public async Task OnlyAllowedEndpoints_AreCalled_AndNoWrites()
    {
        SeedBranches();
        var fake = new FakeSepidz { MaxRowsPerPage = 1 };
        fake.SalesByDayStart[SepidzClient.TehranDayStartUtc(new DateOnly(2026, 3, 20))] = new() { Sale(2, "قائم", 1), Sale(11, "جردن", 2) };
        using var db = Db();
        var settings = await ConfiguredSettings(db);
        var svc = new SepidzSalesService(db, settings, new FakeFactory(fake), () => Today);
        await svc.FetchRangeAsync(new DateOnly(2026, 3, 19), new DateOnly(2026, 3, 22), "admin", null, CancellationToken.None);
        await svc.TestAsync(Conn(), "admin");

        Assert.NotEmpty(fake.Calls);
        Assert.All(fake.Calls, c =>
        {
            Assert.True(SepidzClient.AllowedEndpoints.TryGetValue(c.Path, out var m), "مسیر غیرمجاز: " + c.Path);
            Assert.Equal(m!.Method, c.Method);
        });
        // تنها POSTها: ورود، خروج و دو گزارش (خواندنی؛ «خلاصه فروش به تفکیک کالا» از ۲۰۲۶-۱۰-۲۵ برای فودکاست HIFO)
        // + دو گزارش «مرور فروش» (فاکتور و ردیف کالا) از ۲۰۲۶-۱۱-۱۷ برای فروش به تفکیک کانال — همه خواندنی
        Assert.Equal(new[] { SepidzClient.PathLogin, SepidzClient.PathLogout, SepidzClient.PathBranchSales,
                SepidzClient.PathInvoiceItemSales, SepidzClient.PathInvoiceSales, SepidzClient.PathItemSales },
            SepidzClient.AllowedEndpoints.Where(e => e.Value == HttpMethod.Post).Select(e => e.Key).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(11, SepidzClient.AllowedEndpoints.Count);
        // سرویس‌ها فقط از ISepidzClient استفاده می‌کنند و آن هیچ متد نوشتنی ندارد
        Assert.Equal(new[] { "GetBranchSalesAsync", "GetBranchesAsync", "GetInvoiceItemSalesAsync", "GetInvoiceSalesAsync", "GetItemSalesAsync", "LoginAsync", "LogoutAsync" },
            typeof(ISepidzClient).GetMethods().Select(m => m.Name).Where(n => n != "DisposeAsync").OrderBy(x => x, StringComparer.Ordinal));
    }

    // ======================= ذخیره: فرمول و upsert =======================

    [Fact]
    public async Task NetSales_IsPayableMinusTaxMinusShipping_ComputedByDatabase()
    {
        var (t, _, _) = SeedBranches();
        using var db = Db();
        var svc = new SepidzSalesService(db, new SepidzSettingsService(db, _protector), new FakeFactory(new FakeSepidz()), () => Today);
        await svc.UpsertDayAsync(new DateOnly(2026, 10, 13), new[]
        {
            new SepidzBranchSale { BranchId = 2, BranchTitle = "شیکاگو گریل قائم", PayableTotal = 1167979750m, TotalTax = 102263250m, TotalShippingCost = 17400000m, TotalDebit = 0m, InvoiceCount = 85 }
        }, "admin");

        using var check = Db();
        var row = Assert.Single(check.SepidzDailySales);
        Assert.Equal(1048316500m, row.NetSales);
        Assert.Equal(SepidzDailySale.Net(1167979750m, 102263250m, 17400000m), row.NetSales);
        Assert.Equal(t, row.BranchId); // نام مستعار «قائم» → تجریش
        Assert.Equal(85, row.InvoiceCount);
    }

    [Fact]
    public async Task Upsert_IsIdempotent_UpdatesInPlace_AndDropsStaleBranch()
    {
        SeedBranches();
        var day = new DateOnly(2026, 10, 12);
        using (var db = Db())
        {
            var svc = new SepidzSalesService(db, new SepidzSettingsService(db, _protector), new FakeFactory(new FakeSepidz()), () => Today);
            var rows = new[]
            {
                new SepidzBranchSale { BranchId = 2, BranchTitle = "قائم", PayableTotal = 100m },
                new SepidzBranchSale { BranchId = 11, BranchTitle = "فرش باکس جردن", PayableTotal = 200m }
            };
            await svc.UpsertDayAsync(day, rows, "a");
            await svc.UpsertDayAsync(day, rows, "a");
            await svc.UpsertDayAsync(day.AddDays(1), rows, "a");
        }
        using (var db = Db())
        {
            Assert.Equal(4, db.SepidzDailySales.Count());
            var id = db.SepidzDailySales.Single(s => s.SaleDate == day && s.SepidzBranchId == 2).Id;
            var svc = new SepidzSalesService(db, new SepidzSettingsService(db, _protector), new FakeFactory(new FakeSepidz()), () => Today);
            await svc.UpsertDayAsync(day, new[] { new SepidzBranchSale { BranchId = 2, BranchTitle = "قائم", PayableTotal = 150m, TotalTax = 10m } }, "b");
            Assert.Equal(id, db.SepidzDailySales.Single(s => s.SaleDate == day && s.SepidzBranchId == 2).Id);
        }
        using (var db = Db())
        {
            var dayRows = db.SepidzDailySales.Where(s => s.SaleDate == day).ToList();
            var r = Assert.Single(dayRows); // جردن در دریافت دوباره نبود → حذف
            Assert.Equal(140m, r.NetSales);
            Assert.Equal("b", r.FetchedBy);
            Assert.Equal(3, db.SepidzDailySales.Count());
            Assert.Equal(2, db.SepidzBranchMaps.Count());
        }
    }

    [Fact]
    public async Task FetchRange_RejectsMoreThan93Days_AndFutureDays_AndUnconfigured()
    {
        using var db = Db();
        var fake = new FakeSepidz();
        var svc = new SepidzSalesService(db, new SepidzSettingsService(db, _protector), new FakeFactory(fake), () => Today);
        Assert.Contains("تنظیم نشده", (await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(Today.AddDays(-1), Today.AddDays(-1), "a", null, default))).Message);
        await ConfiguredSettings(db);
        Assert.Contains("93", (await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(Today.AddDays(-93), Today, "a", null, default))).Message);
        Assert.Contains("آینده", (await Assert.ThrowsAsync<SepidzException>(() => svc.FetchRangeAsync(Today, Today.AddDays(1), "a", null, default))).Message);
        Assert.Null(SepidzSalesService.ValidateRange(Today.AddDays(-92), Today, Today));
        Assert.Empty(fake.Calls);
    }

    // ======================= نگاشت شعب =======================

    [Fact]
    public void AutoMapping_NormalizedNames_AliasAndUnmatched()
    {
        var branches = new[]
        {
            new Branch { Id = 1, Title = "انبار شعبه تجریش", ErpFacilityId = 11 },
            new Branch { Id = 3, Title = "انبار شعبه باغ فردوس", ErpFacilityId = 1047 },
            new Branch { Id = 4, Title = "انبار شعبه جردن", ErpFacilityId = 37 },
            new Branch { Id = 5, Title = "انبار شعبه جمسنتر", ErpFacilityId = 40 },
            new Branch { Id = 6, Title = "انبار شعبه سازمانی", ErpFacilityId = 41 },
            new Branch { Id = 7, Title = "انبار شعبه سعادت آباد", ErpFacilityId = 1046 },
            new Branch { Id = 8, Title = "انبار شعبه شمرون بورانی", ErpFacilityId = 42 },
            new Branch { Id = 9, Title = "انبار شعبه نیاوران", ErpFacilityId = 44 }
        };
        Assert.Equal((1, SepidzMapSources.Alias), SepidzBranchMatcher.Suggest("شیکاگو گريل قائم", branches)); // تأیید انسان: قائم = تجریش
        Assert.Equal((7, SepidzMapSources.Auto), SepidzBranchMatcher.Suggest("فرش باکس سعادت‌آباد", branches));
        Assert.Equal((4, SepidzMapSources.Auto), SepidzBranchMatcher.Suggest("فرش باکس جردن", branches));
        Assert.Equal((5, SepidzMapSources.Auto), SepidzBranchMatcher.Suggest("شیکاگو گریل جم سنتر", branches));
        Assert.Equal((9, SepidzMapSources.Auto), SepidzBranchMatcher.Suggest("فرش باکس نياوران", branches));
        Assert.Equal((8, SepidzMapSources.Auto), SepidzBranchMatcher.Suggest("شمرون بورانی", branches));
        Assert.Equal((3, SepidzMapSources.Auto), SepidzBranchMatcher.Suggest("فرش باکس باغ فردوس", branches));
        Assert.Equal((null, SepidzMapSources.None), SepidzBranchMatcher.Suggest("فرش باکس ونک", branches));
        Assert.Equal(SepidzBranchMatcher.Normalize("جم سنتر"), SepidzBranchMatcher.Normalize("جم‌سنتر"));
        Assert.Equal("جمسنتر", SepidzBranchMatcher.Core("انبار شعبه جمسنتر"));
        // تجریش غیرفعال → نام مستعار هم پیشنهاد نمی‌دهد
        branches[0].IsActive = false;
        Assert.Equal((null, SepidzMapSources.None), SepidzBranchMatcher.Suggest("شیکاگو گریل قائم", branches));
    }

    [Fact]
    public async Task Mappings_AreEditable_AndSavingRemapsStoredSales()
    {
        var (t, j, _) = SeedBranches();
        using var db = Db();
        var svc = new SepidzSalesService(db, new SepidzSettingsService(db, _protector), new FakeFactory(new FakeSepidz()), () => Today);
        await svc.UpsertDayAsync(new DateOnly(2026, 10, 1), new[]
        {
            new SepidzBranchSale { BranchId = 2, BranchTitle = "شیکاگو گریل قائم", PayableTotal = 100m },
            new SepidzBranchSale { BranchId = 99, BranchTitle = "فرش باکس ونک", PayableTotal = 50m }
        }, "a");

        var maps = await svc.GetMappingsAsync();
        Assert.Equal(t, maps.Single(m => m.SepidzBranchId == 2).BranchId);
        Assert.Equal(SepidzMapSources.Alias, maps.Single(m => m.SepidzBranchId == 2).Source);
        Assert.Null(maps.Single(m => m.SepidzBranchId == 99).BranchId);

        // Admin: قائم → جردن (نادرست ولی قابل ویرایش)، ونک → نادیده
        Assert.Null(await svc.SaveMappingsAsync(new[] { new SepidzMapUpdate { SepidzBranchId = 2, BranchId = j }, new SepidzMapUpdate { SepidzBranchId = 99, Ignored = true, BranchId = t } }, "admin"));
        db.ChangeTracker.Clear();
        Assert.Equal(j, db.SepidzDailySales.Single(s => s.SepidzBranchId == 2).BranchId);
        Assert.Null(db.SepidzDailySales.Single(s => s.SepidzBranchId == 99).BranchId);
        var m2 = db.SepidzBranchMaps.Single(m => m.SepidzBranchId == 2);
        Assert.Equal(SepidzMapSources.Manual, m2.Source);
        Assert.True(db.SepidzBranchMaps.Single(m => m.SepidzBranchId == 99).Ignored);

        // دریافت دوباره نگاشت دستی را عوض نمی‌کند
        await svc.UpsertDayAsync(new DateOnly(2026, 10, 2), new[] { new SepidzBranchSale { BranchId = 2, BranchTitle = "شیکاگو گریل قائم", PayableTotal = 1m } }, "a");
        db.ChangeTracker.Clear();
        Assert.Equal(j, db.SepidzDailySales.Single(s => s.SepidzBranchId == 2 && s.SaleDate == new DateOnly(2026, 10, 2)).BranchId);

        Assert.NotNull(await svc.SaveMappingsAsync(new[] { new SepidzMapUpdate { SepidzBranchId = 2, BranchId = 9999 } }, "admin"));
        Assert.NotNull(await svc.SaveMappingsAsync(new[] { new SepidzMapUpdate { SepidzBranchId = 555, BranchId = t } }, "admin"));
    }

    // ======================= مقایسه =======================

    private (int T, int J, int S) SeedComparison()
    {
        var ids = SeedBranches();
        using var db = Db();
        db.SepidzBranchMaps.AddRange(
            new SepidzBranchMap { SepidzBranchId = 2, SepidzTitle = "شیکاگو گریل قائم", BranchId = ids.T, Source = SepidzMapSources.Alias },
            new SepidzBranchMap { SepidzBranchId = 11, SepidzTitle = "فرش باکس جردن", BranchId = ids.J, Source = SepidzMapSources.Auto },
            new SepidzBranchMap { SepidzBranchId = 99, SepidzTitle = "فرش باکس ونک", Source = SepidzMapSources.None },
            new SepidzBranchMap { SepidzBranchId = 50, SepidzTitle = "تست", Ignored = true, Source = SepidzMapSources.Manual });
        void S(int sep, int? branch, string day, decimal payable, decimal tax = 0, decimal ship = 0, decimal debit = 0)
            => db.SepidzDailySales.Add(new SepidzDailySale { SepidzBranchId = sep, BranchId = branch, SaleDate = DateOnly.Parse(day), SepidzBranchTitle = "#" + sep, PayableTotal = payable, TotalTax = tax, TotalShippingCost = ship, TotalDebit = debit, InvoiceCount = 1 });
        S(2, ids.T, "2026-10-09", 1000, 90, 10);          // جمعه: خالص ۹۰۰
        S(2, ids.T, "2026-10-10", 2000, debit: 500);      // شنبه: خالص ۲۰۰۰ (۵۰۰ اعتباری)
        S(11, ids.J, "2026-10-10", 500, 50, 50);          // خالص ۴۰۰
        S(99, null, "2026-10-10", 300);                   // نگاشت‌نشده → هشدار
        S(50, null, "2026-10-10", 700);                   // نادیده → نه هشدار
        S(2, ids.T, "2026-11-01", 5000);                  // بیرون از بازه
        var n = 0;
        void I(int? branch, string day, decimal total, string kind = InvoiceKinds.Goods, string status = InvoiceStatuses.Active)
            => db.Invoices.Add(new Invoice { Number = "T-" + (++n), BranchId = branch, BranchTitle = "x", IssueDate = DateOnly.Parse(day), SendDate = DateOnly.Parse(day), PriceDate = DateOnly.Parse(day), Total = total, Kind = kind, Status = status, CreatedBy = "t" });
        I(ids.T, "2026-10-09", 270);
        I(ids.T, "2026-10-10", 600);
        I(ids.T, "2026-10-10", 100, InvoiceKinds.StaffMeal);
        I(ids.T, "2026-10-10", 999, status: InvoiceStatuses.Cancelled);     // باطل: نه
        I(null, "2026-10-10", 777, InvoiceKinds.CenterConsumption);         // مصرف مرکز: هرگز
        I(ids.S, "2026-10-10", 50);                                         // سازمانی: ارسال بدون فروش
        db.SaveChanges();
        return ids;
    }

    private async Task<SalesComparisonResult> Compare(string from, string to, string g = SalesGranularity.Daily, int? branch = null, bool meal = false, bool credit = true)
    {
        using var db = Db();
        var (r, err) = await new SalesComparisonService(db, new SepidzSettingsService(db, _protector)).GetAsync(new SalesComparisonQuery
        {
            From = DateOnly.Parse(from), To = DateOnly.Parse(to), Granularity = g, BranchId = branch, IncludeStaffMeal = meal, IncludeCredit = credit
        });
        Assert.Null(err);
        return r!;
    }

    [Fact]
    public async Task Comparison_DailyTotals_FoodCostPct_ExcludesCancelledAndCenterConsumption()
    {
        var (t, j, s) = SeedComparison();
        var r = await Compare("2026-10-09", "2026-10-10");

        Assert.True(r.HasAnySales); Assert.True(r.HasSalesInRange); Assert.False(r.Configured);
        Assert.Equal(3300m, r.Totals.NetSales);
        Assert.Equal(920m, r.Totals.Shipped);           // ۲۷۰ + ۶۰۰ + ۵۰ (بدون غذای پرسنلی، باطل و مصرف مرکز)
        Assert.Equal(100m, r.Totals.ShippedStaffMeal);
        Assert.Equal(27.88m, r.Totals.FoodCostPct);
        Assert.Equal(500m, r.Totals.Credit);

        var bt = r.Branches.Single(b => b.BranchId == t);
        Assert.Equal(2900m, bt.Total.NetSales); Assert.Equal(870m, bt.Total.Shipped); Assert.Equal(30m, bt.Total.FoodCostPct);
        Assert.Equal(new[] { "2026-10-09", "2026-10-10" }, bt.Series.Select(x => x.Key));
        Assert.Equal(new decimal?[] { 30m, 30m }, bt.Series.Select(x => x.FoodCostPct));
        Assert.Equal(2, bt.SalesDays);
        Assert.True(bt.HasMapping);

        var bj = r.Branches.Single(b => b.BranchId == j);
        Assert.Equal(400m, bj.Total.NetSales); Assert.Equal(0m, bj.Total.FoodCostPct);

        var bs = r.Branches.Single(b => b.BranchId == s);
        Assert.False(bs.HasMapping); Assert.Equal(0m, bs.Total.NetSales); Assert.Equal(50m, bs.Total.Shipped); Assert.Null(bs.Total.FoodCostPct);

        var u = Assert.Single(r.Unmapped);
        Assert.Equal(99, u.SepidzBranchId); Assert.Equal(300m, u.NetSales);

        // ردیف‌های روز × شعبه (اکسل)
        Assert.Equal(4, r.Days.Count);
        Assert.Equal(2, r.Overall.Count);
        Assert.Equal(new[] { 270m, 650m }, r.Overall.Select(x => x.Shipped));
        Assert.Equal(new[] { 900m, 2400m }, r.Overall.Select(x => x.NetSales));
    }

    [Fact]
    public async Task Comparison_StaffMealToggle_AddsMealsToShipped()
    {
        var (t, _, _) = SeedComparison();
        var r = await Compare("2026-10-09", "2026-10-10", meal: true);
        var bt = r.Branches.Single(b => b.BranchId == t);
        Assert.Equal(970m, bt.Total.Shipped);
        Assert.Equal(33.45m, bt.Total.FoodCostPct);
        Assert.Equal(1020m, r.Totals.Shipped);
    }

    [Fact]
    public async Task Comparison_NetSales_AddsDiscountBack()
    {
        var (t, _, _) = SeedComparison();
        using (var db = Db())
        {
            // ۱۰۰۰ − ۹۰ − ۱۰ + ۱۵۰ = ۱۰۵۰ (ستون NetSales دیتابیس همان ۹۰۰ می‌ماند)
            db.SepidzDailySales.Add(new SepidzDailySale { SepidzBranchId = 2, BranchId = t, SaleDate = DateOnly.Parse("2026-10-12"), SepidzBranchTitle = "#2", PayableTotal = 1000, TotalTax = 90, TotalShippingCost = 10, TotalDiscount = 150, TotalDebit = 200, InvoiceCount = 1 });
            db.SepidzDailySales.Add(new SepidzDailySale { SepidzBranchId = 99, SaleDate = DateOnly.Parse("2026-10-12"), SepidzBranchTitle = "#99", PayableTotal = 300, TotalDiscount = 40, InvoiceCount = 1 });
            db.SaveChanges();
        }
        var on = await Compare("2026-10-12", "2026-10-12");
        var bt = on.Branches.Single(b => b.BranchId == t).Total;
        Assert.Equal(150m, bt.Discount);
        Assert.Equal(1050m, bt.NetSalesAll);
        Assert.Equal(1050m, bt.NetSales);
        Assert.Equal(340m, on.Unmapped.Single().NetSales);
        var off = await Compare("2026-10-12", "2026-10-12", credit: false);
        Assert.Equal(850m, off.Branches.Single(b => b.BranchId == t).Total.NetSales);
    }

    [Fact]
    public async Task Comparison_CreditToggle_RemovesDebitFromSales()
    {
        var (t, _, _) = SeedComparison();
        var on = await Compare("2026-10-09", "2026-10-10", credit: true);
        var off = await Compare("2026-10-09", "2026-10-10", credit: false);
        Assert.Equal(2900m, on.Branches.Single(b => b.BranchId == t).Total.NetSales);
        var bt = off.Branches.Single(b => b.BranchId == t);
        Assert.Equal(2400m, bt.Total.NetSales);
        Assert.Equal(500m, bt.Total.Credit);          // بخش اعتباری همیشه جدا گزارش می‌شود
        Assert.Equal(2900m, bt.Total.NetSalesAll);
        Assert.Equal(36.25m, bt.Total.FoodCostPct);
        Assert.Equal(0m, SalesComparisonService.BaseSales(1900m, 1900m, false)); // شمرون بورانی: همه اعتباری
        Assert.Equal(0m, SalesComparisonService.BaseSales(100m, 300m, false));   // کف صفر
    }

    [Fact]
    public async Task Comparison_WeeklyAndMonthlyBuckets()
    {
        var (t, _, _) = SeedComparison();
        var w = await Compare("2026-10-03", "2026-10-16", SalesGranularity.Weekly, branch: t);
        Assert.Equal(new[] { "2026-10-03", "2026-10-10" }, w.Overall.Select(x => x.Key)); // هفته از شنبه
        Assert.Equal(new[] { "2026-10-09", "2026-10-16" }, w.Overall.Select(x => x.End));
        Assert.Equal(new[] { 900m, 2000m }, w.Overall.Select(x => x.NetSales));
        Assert.Equal("1405/07/11 تا 1405/07/17", w.Overall[0].Label);
        var bt = Assert.Single(w.Branches); // فیلتر شعبه
        Assert.Equal(t, bt.BranchId);

        var clipped = await Compare("2026-10-09", "2026-10-10", SalesGranularity.Weekly);
        Assert.Equal(new[] { "2026-10-09", "2026-10-10" }, clipped.Overall.Select(x => x.Key));

        var m = await Compare("2026-10-01", "2026-11-05", SalesGranularity.Monthly);
        Assert.Equal(new[] { "مهر 1405", "آبان 1405" }, m.Overall.Select(x => x.Label));
        Assert.Equal(new[] { "2026-10-01", "2026-10-23" }, m.Overall.Select(x => x.Key));
        Assert.Equal(new[] { 3300m, 5000m }, m.Overall.Select(x => x.NetSales));
        Assert.Equal(new DateOnly(2026, 9, 23), SalesGranularity.Start(new DateOnly(2026, 10, 1), SalesGranularity.Monthly));
    }

    [Fact]
    public async Task Comparison_EmptyStates_AndValidation()
    {
        using (var db = Db())
        {
            var svc = new SalesComparisonService(db, new SepidzSettingsService(db, _protector));
            var (r, _) = await svc.GetAsync(new SalesComparisonQuery { From = Today.AddDays(-7), To = Today });
            Assert.False(r!.Configured); Assert.False(r.HasAnySales); Assert.Empty(r.Branches);
            Assert.NotNull((await svc.GetAsync(new SalesComparisonQuery { From = Today, To = Today.AddDays(-1) })).Error);
            Assert.NotNull((await svc.GetAsync(new SalesComparisonQuery { From = Today.AddDays(-500), To = Today })).Error);
            Assert.NotNull((await svc.GetAsync(new SalesComparisonQuery { From = Today, To = Today, Granularity = "yearly" })).Error);
            Assert.NotNull((await svc.GetAsync(new SalesComparisonQuery { From = Today, To = Today, BranchId = 12345 })).Error);
            await ConfiguredSettings(db);
            Assert.True((await svc.GetAsync(new SalesComparisonQuery { From = Today, To = Today })).Result!.Configured);
        }
        Assert.Null(SalesComparisonController.Query("2026-10-01", "x", null, null, false, true).Query);
        Assert.Equal(SalesGranularity.Daily, SalesComparisonController.Query("2026-10-01", "2026-10-02", 0, null, false, true).Query!.Granularity);
        Assert.Null(SalesComparisonController.Query("2026-10-01", "2026-10-02", null, "hourly", false, true).Query);
    }

    [Fact]
    public async Task Excel_PerDayPerBranchRows_SummaryAndNotes()
    {
        SeedComparison();
        var r = await Compare("2026-10-09", "2026-10-10", meal: true);
        var bytes = SalesComparisonService.BuildExcel(r, null, "تومان");
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(new[] { "روز به روز", "خلاصه شعب", "ریز فاکتورهای ارسالی", "مشخصات" }, wb.Worksheets.Select(w => w.Name));
        var ws = wb.Worksheet("روز به روز");
        Assert.Equal("تاریخ", ws.Cell(1, 1).GetString());
        Assert.Equal("فروش خالص (تومان)", ws.Cell(1, 8).GetString());
        Assert.Equal("بهای ارسالی به فروش ٪", ws.Cell(1, 15).GetString());
        Assert.Equal("1405/07/17", ws.Cell(2, 1).GetString());
        Assert.Equal(90m, ws.Cell(2, 8).GetValue<decimal>()); // ۹۰۰ ریال ÷ ۱۰
        Assert.StartsWith("جمع (4", ws.Cell(6, 1).GetString());
        Assert.Contains("جمع قابل پرداخت − مالیات − کرایه", wb.Worksheet("مشخصات").Cell(4, 2).GetString());
        Assert.Contains("فرش باکس ونک", string.Join(" ", wb.Worksheet("مشخصات").Column(2).CellsUsed().Select(c => c.GetString())));
    }

    [Fact]
    public async Task Excel_InvoiceDetailSheet_ActiveBranchInvoicesOnly_WithStaffMealFlag()
    {
        var (t, _, s) = SeedComparison();
        var r = await Compare("2026-10-09", "2026-10-10");
        // باطل‌شده و مصرف مرکز نیستند؛ غذای پرسنلی هست ولی (کلید خاموش) در مبنا نیست
        Assert.Equal(new[] { "T-1", "T-2", "T-3", "T-6" }, r.Invoices.Select(i => i.Number).OrderBy(x => x));
        Assert.False(r.Invoices.Single(i => i.Number == "T-3").InBase);
        Assert.Equal(r.Totals.Shipped, r.Invoices.Where(i => i.InBase).Sum(i => i.Total));
        Assert.Equal(s, r.Invoices.Single(i => i.Number == "T-6").BranchId);

        var bytes = SalesComparisonService.BuildExcel(r, null, "ریال");
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheet("ریز فاکتورهای ارسالی");
        Assert.Equal("شماره فاکتور", ws.Cell(1, 1).GetString());
        Assert.Equal("مبلغ فاکتور (ریال)", ws.Cell(1, 8).GetString());
        Assert.Equal("T-1", ws.Cell(2, 1).GetString());
        Assert.Equal("1405/07/17", ws.Cell(2, 2).GetString());
        Assert.Equal(270m, ws.Cell(2, 8).GetValue<decimal>());
        Assert.StartsWith("جمع (4", ws.Cell(6, 1).GetString());
        Assert.Equal(1020m, ws.Cell(6, 8).GetValue<decimal>());
        Assert.Equal(920m, ws.Cell(7, 8).GetValue<decimal>()); // جمع در مبنا = بهای ارسالی مبنا
        Assert.Contains("خیر", ws.Column(7).CellsUsed().Select(c => c.GetString()));
        // برگه‌های قبلی دست‌نخورده
        Assert.Equal("تاریخ", wb.Worksheet("روز به روز").Cell(1, 1).GetString());

        // فیلتر شعبه روی ریز فاکتورها هم اعمال می‌شود
        var only = await Compare("2026-10-09", "2026-10-10", branch: t, meal: true);
        Assert.All(only.Invoices, i => Assert.Equal(t, i.BranchId));
        Assert.All(only.Invoices, i => Assert.True(i.InBase));
        Assert.Equal(3, only.Invoices.Count);
    }

    [Fact]
    public async Task Comparison_PersianYearRange_WithinLimit_MonthlyBuckets()
    {
        SeedComparison();
        // سال ۱۴۰۵ کامل (۳۶۵ روز) و سال کبیسه‌ی ۱۴۰۳ (۳۶۶ روز) زیر سقف ۴۰۰ روزند
        var y = await Compare("2026-03-21", "2027-03-20", SalesGranularity.Monthly);
        Assert.Equal(12, y.Overall.Count);
        Assert.Equal("فروردین 1405", y.Overall[0].Label);
        Assert.Equal("اسفند 1405", y.Overall[^1].Label);
        Assert.Equal(8300m, y.Totals.NetSales);
        var leap = await Compare("2024-03-20", "2025-03-20", SalesGranularity.Monthly);
        Assert.Equal(12, leap.Overall.Count);

        using var db = Db();
        var svc = new SalesComparisonService(db, new SepidzSettingsService(db, _protector));
        var over = await svc.GetAsync(new SalesComparisonQuery { From = new DateOnly(2026, 3, 21), To = new DateOnly(2026, 3, 21).AddDays(SalesComparisonService.MaxRangeDays) });
        Assert.Null(over.Result);
        Assert.Contains("400", over.Error);
    }

    // ======================= تنظیمات و رمز =======================

    [Fact]
    public async Task Password_IsEncrypted_WriteOnly_AndNeverInDtos()
    {
        using var db = Db();
        var s = await ConfiguredSettings(db);
        var stored = db.AppSettings.Single(x => x.Key == "Sepidz.PasswordEncrypted").Value;
        Assert.DoesNotContain(Password, stored);

        var dto = await s.GetForUiAsync();
        var json = Js(dto);
        Assert.DoesNotContain(Password, json);
        Assert.DoesNotContain(JsonSerializer.Deserialize<string>(stored)!, json);
        Assert.DoesNotContain("\"Password\"", json);
        Assert.DoesNotContain("PasswordEncrypted", json);
        Assert.True(dto.HasPassword); Assert.True(dto.Configured);
        Assert.DoesNotContain(typeof(SepidzSettingsDto).GetProperties(), p => p.Name.Contains("Password") && p.PropertyType == typeof(string));
        Assert.DoesNotContain(Password, new SepidzConnection { Password = Password, Username = "u" }.ToString());

        // خالی = رمز قبلی؛ تغییر کاربر بدون رمز = خطا
        Assert.Null(await s.SaveAsync(new SepidzSettingsUpdate { NightlyEnabled = false }, "admin"));
        Assert.Equal(Password, s.GetConnection(await s.GetAsync())!.Password);
        Assert.Equal(SepidzSettingsService.PasswordRequiredMessage, await s.SaveAsync(new SepidzSettingsUpdate { Username = "other" }, "admin"));
        Assert.Equal(SepidzSettingsService.PasswordRequiredMessage, s.ResolveForTest(await s.GetAsync(), new SepidzSettingsUpdate { BaseUrl = "http://evil.example:80" }).Error);
        Assert.NotNull(await s.SaveAsync(new SepidzSettingsUpdate { BaseUrl = "ftp://x" }, "admin"));
        Assert.NotNull(await s.SaveAsync(new SepidzSettingsUpdate { NightlyTime = "25:99" }, "admin"));
        Assert.False((await s.GetAsync()).NightlyEnabled);
        // تنظیمات ERP دست نخورده (کلیدهای جدا)
        Assert.All(db.AppSettings, x => Assert.StartsWith("Sepidz.", x.Key));
    }

    [Fact]
    public async Task Controller_SettingsAndTestConnection_NeverReturnPassword()
    {
        SeedBranches();
        using var db = Db();
        var settings = await ConfiguredSettings(db);
        var fake = new FakeSepidz();
        var sales = new SepidzSalesService(db, settings, new FakeFactory(fake), () => Today);
        var c = new SepidzController(settings, sales, new NoRunner(), db, NullLogger<SepidzController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        c.HttpContext.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 1, Username = "admin", Role = Roles.Admin };

        var all = new List<object?>();
        all.Add(((OkObjectResult)await c.GetSettings(default)).Value);
        var test = Assert.IsType<OkObjectResult>(await c.TestConnection(new SepidzSettingsUpdate(), default));
        all.Add(test.Value);
        all.Add(((OkObjectResult)await c.GetMappings(default)).Value);
        all.Add(((OkObjectResult)await c.SaveSettings(new SepidzSettingsUpdate { NightlyTime = "04:30" }, default)).Value);
        foreach (var v in all)
        {
            var json = Js(v);
            Assert.DoesNotContain(Password, json);
            Assert.DoesNotContain("PasswordEncrypted", json);
        }
        var tj = Js(test.Value);
        Assert.Contains("شیکاگو گریل قائم", tj);
        Assert.Contains("\"loggedIn\":true", tj);
        // تست اتصال، نگاشت پیشنهادی را ساخت (قائم → تجریش)
        Assert.Equal(SepidzMapSources.Alias, db.SepidzBranchMaps.AsNoTracking().Single(m => m.SepidzBranchId == 2).Source);
        Assert.Single(fake.To(SepidzClient.PathLogout));

        // خطای سپیدز → ۴۰۰ با پیام فارسی بدون آدرس
        fake.Throw = new HttpRequestException("connect to 93.118.106.1:44800 failed");
        var bad = Assert.IsType<BadRequestObjectResult>(await c.TestConnection(new SepidzSettingsUpdate(), default));
        Assert.DoesNotContain("93.118", Js(bad.Value));
    }

    private sealed class NoRunner : ISepidzFetchRunner
    {
        public SepidzFetchJob? Latest => null;
        public SepidzFetchJob? Get(Guid id) => null;
        public (SepidzFetchJob? Job, string? Error) Start(DateOnly from, DateOnly to, string by) => throw new NotSupportedException();
        public Task<SepidzFetchJob> RunAsync(DateOnly from, DateOnly to, string by, CancellationToken ct) => throw new NotSupportedException();
    }

    // ======================= نقش‌ها =======================

    [Theory]
    [InlineData(Roles.Admin, 200, 200, 200)]
    [InlineData(Roles.Finance, 403, 200, 200)]
    [InlineData(Roles.Warehouse, 403, 403, 403)]
    [InlineData(Roles.Viewer, 403, 403, 403)]
    public async Task RoleAccess(string role, int settingsStatus, int fetchStatus, int comparisonStatus)
    {
        foreach (var a in new[] { "GetSettings", "SaveSettings", "TestConnection", "GetMappings", "SaveMappings" })
            Assert.Equal(settingsStatus, await PlatformMatrixTests.StatusFor(typeof(SepidzController), a, role));
        foreach (var a in new[] { "Fetch", "FetchStatus", "FetchLatest" })
            Assert.Equal(fetchStatus, await PlatformMatrixTests.StatusFor(typeof(SepidzController), a, role));
        foreach (var a in new[] { "Get", "Excel" })
            Assert.Equal(comparisonStatus, await PlatformMatrixTests.StatusFor(typeof(SalesComparisonController), a, role));
    }

    [Fact]
    public async Task RoleAccess_NoTokenIs401()
        => Assert.Equal(401, await PlatformMatrixTests.StatusFor(typeof(SalesComparisonController), "Get", null));

    // ======================= شبانه و دریافت دستی =======================

    private ServiceProvider Services(FakeSepidz fake)
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(_conn));
        sc.AddSingleton(_protector);
        sc.AddScoped<ISepidzSettingsService, SepidzSettingsService>();
        sc.AddSingleton<ISepidzClientFactory>(new FakeFactory(fake));
        sc.AddScoped<ISepidzSalesService>(sp => new SepidzSalesService(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<ISepidzSettingsService>(), sp.GetRequiredService<ISepidzClientFactory>(), () => Today));
        sc.AddSingleton<ISepidzFetchRunner, SepidzFetchRunner>();
        return sc.BuildServiceProvider();
    }

    [Fact]
    public async Task Nightly_FetchesYesterdayOncePerDay_OnlyWhenConfiguredAndEnabled()
    {
        SeedBranches();
        var fake = new FakeSepidz();
        fake.SalesByDayStart[SepidzClient.TehranDayStartUtc(new DateOnly(2026, 10, 13))] = new() { Sale(2, "شیکاگو گریل قائم", 1000, 90) };
        using var sp = Services(fake);
        var nightly = new SepidzNightlyService(sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ISepidzFetchRunner>(), NullLogger<SepidzNightlyService>.Instance);

        Assert.Null(await nightly.TickAsync(new DateTime(2026, 10, 14, 6, 0, 0), default)); // تنظیم نشده
        Assert.Empty(fake.Calls);
        using (var scope = sp.CreateScope())
            await ConfiguredSettings(scope.ServiceProvider.GetRequiredService<AppDbContext>());

        Assert.Null(await nightly.TickAsync(new DateTime(2026, 10, 14, 4, 59, 0), default));    // قبل از ۰۵:۰۰
        Assert.Equal(new DateOnly(2026, 10, 13), await nightly.TickAsync(new DateTime(2026, 10, 14, 5, 0, 0), default));
        Assert.Null(await nightly.TickAsync(new DateTime(2026, 10, 14, 9, 0, 0), default));     // یک‌بار در روز
        using (var db = Db())
        {
            var row = Assert.Single(db.SepidzDailySales);
            Assert.Equal(910m, row.NetSales);
            Assert.Equal("system", row.FetchedBy);
        }
        Assert.Equal("succeeded", sp.GetRequiredService<ISepidzFetchRunner>().Latest!.State);
        Assert.Single(fake.To(SepidzClient.PathLogout));
    }

    [Fact]
    public async Task ManualFetch_RunsInBackground_WithProgress_AndOneAtATime()
    {
        SeedBranches();
        var fake = new FakeSepidz();
        using var sp = Services(fake);
        using (var scope = sp.CreateScope())
            await ConfiguredSettings(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        var runner = sp.GetRequiredService<ISepidzFetchRunner>();

        Assert.NotNull(runner.Start(new DateOnly(2026, 6, 1), new DateOnly(2026, 9, 30), "fin").Error); // > ۹۳ روز
        var (job, err) = runner.Start(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 5), "fin");
        Assert.Null(err);
        for (var i = 0; i < 200 && job!.State == "running"; i++) await Task.Delay(25);
        Assert.Equal("succeeded", job!.State);
        Assert.Equal(5, job.Done); Assert.Equal(5, job.Total);
        Assert.Same(job, runner.Get(job.Id));
        Assert.Equal(5, fake.To(SepidzClient.PathBranchSales).Count());
        var dto = Js(SepidzController.JobDto(job));
        Assert.Contains("\"state\":\"succeeded\"", dto);
        Assert.DoesNotContain(Password, dto);
    }

    /// <summary>دریافت بازه‌ی بلند در front-end به بخش‌های SEPIDZ_MAX_FETCH_DAYS روزه شکسته می‌شود؛ باید با سقف سرور یکی بماند.</summary>
    [Fact]
    public void FrontEnd_FetchChunkSize_MatchesServerCap()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", ".."));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot", "pricing", "js", "app.js"));
        var m = System.Text.RegularExpressions.Regex.Match(js, @"var SEPIDZ_MAX_FETCH_DAYS = (\d+);");
        Assert.True(m.Success);
        Assert.Equal(SepidzSalesService.MaxRangeDays, int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(SepidzSalesService.ValidateRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1).AddDays(SepidzSalesService.MaxRangeDays - 1), new DateOnly(2026, 12, 1)));
        Assert.NotNull(SepidzSalesService.ValidateRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1).AddDays(SepidzSalesService.MaxRangeDays), new DateOnly(2026, 12, 1)));
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
