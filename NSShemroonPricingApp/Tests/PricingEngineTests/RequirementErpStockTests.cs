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
/// درخواست نیازمندی خودکار: «اگر برای آن تاریخ هیچ شمارشی ذخیره نشده باشد … آخرین موجودی را از سیستم ERP برای انبار شعبه در نظر بگیرد».
/// به ازای هر کالا: شمارش ذخیره‌شده (حتی ۰) برنده است؛ کالای بدون شمارش = موجودی ERP انبار شعبه (inventory-items).
/// ERP جعلی فقط GET جواب می‌دهد؛ هیچ تماس واقعی با ERP نیست.
/// </summary>
[Collection(FacilityIdsStateCollection.Name)]
public class RequirementErpStockTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 10, 12);
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public RequirementErpStockTests()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        FacilityIdsStateCollection.ConfigureStandard();
        _conn.Dispose();
    }

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static CurrentUserInfo Clerk() => new()
    {
        UserId = 7, FacilityId = 11, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private static string Ok(object result) => JsonSerializer.Serialize(new { succeeded = true, result });

    /// <summary>
    /// مواد پایه (فعال در انبار مرکزی) = ۱، ۲، ۳. کالای ۵۰۰ نیمه‌ساخته است: BOM آن = ۲ واحد از محصول ۷۷ (= PFA ۱).
    /// inventory == null → خواندن موجودی شعبه با خطای شبکه شکست می‌خورد.
    /// </summary>
    private static GapFakeErp Erp(Dictionary<int, decimal>? inventory)
    {
        return new GapFakeErp(path =>
        {
            if (path.StartsWith("facilities/1044/active-items?"))
            {
                var pageNo = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
                var ids = pageNo == 1 ? new[] { 1, 2, 3 } : Array.Empty<int>();
                return Ok(new { items = ids.Select(id => new { productFeatureApplicabilityId = id }), totalItems = 3 });
            }
            if (path.StartsWith("inventory-items?FacilityId=11&"))
            {
                if (inventory == null) throw new HttpRequestException("ERP down (test)");
                var pageNo = int.Parse(path.Split("PageNo=")[1].Split('&')[0]);
                var rows = pageNo == 1 ? inventory.ToList() : new List<KeyValuePair<int, decimal>>();
                return Ok(new
                {
                    items = rows.Select(kv => new { productFeatureApplicabilityId = kv.Key, productTitle = "کالا " + kv.Key, unitId = 3, unitTitle = "کیلوگرم", onHandQty = kv.Value }),
                    totalItems = inventory.Count
                });
            }
            if (path == "product-feature-applicabilities/500/boms/2026-10-12T00:00:00/ingredients")
                return Ok(new { items = new[] { new { productId = 77, productTitle = "م", qty = 2m, unitId = 3 } } });
            if (path == "product-feature-applicabilities?ProductId=77")
                return Ok(new { items = new[] { new { id = 1, productTitle = "ماده‌ی ۱", unitId = 3, categoryId = 5 } } });
            if (path.StartsWith("product-feature-applicabilities/") && !path.Contains("/boms/"))
            {
                var id = int.Parse(path.Substring("product-feature-applicabilities/".Length));
                return Ok(new { id, title = "کالا " + id, unitId = 3, categoryId = 5 });
            }
            return null;
        });
    }

    private void SeedForecast(params (int ItemId, decimal Qty)[] rows)
    {
        using var db = NewDb();
        foreach (var r in rows)
            db.SalesForecastEntries.Add(new SalesForecastEntry { FacilityId = 11, ForecastDate = Day, ItemId = r.ItemId, Quantity = r.Qty });
        db.SaveChanges();
    }

    private async Task<RequirementCalculationRunResultDto> Run(GapFakeErp erp, params (int ItemId, decimal Qty)[] counted)
    {
        using var db = NewDb();
        return await new RequirementCalculationService(db, new GapFactory(erp), new BomExplosionService())
            .RunAsync(Clerk(), new RunRequirementCalculationRequest
            {
                WorkingDate = Day,
                CountedItems = counted.Select(c => new CountedItemInputDto { ItemId = c.ItemId, UnitId = 3, CountedQty = c.Qty }).ToList()
            });
    }

    private static Dictionary<int, RequirementCalculationItemResultDto> ByItem(RequirementCalculationRunResultDto r)
        => r.ShortageItems.ToDictionary(i => i.ItemId);

    [Fact]
    public async Task NoCounts_OnHandFromErp_ShortageIsRequiredMinusErpStock()
    {
        SeedForecast((1, 10), (2, 4), (3, 6));
        var erp = Erp(new Dictionary<int, decimal> { [1] = 3, [2] = 1, [3] = 10 });

        var r = await Run(erp);

        var s = ByItem(r);
        Assert.Equal(2, s.Count);
        Assert.Equal(3, s[1].OnHandQty);
        Assert.Equal(7, s[1].ShortageQty);       // ۱۰ − ۳
        Assert.Equal(1, s[2].OnHandQty);
        Assert.Equal(3, s[2].ShortageQty);       // ۴ − ۱
        Assert.False(s.ContainsKey(3));          // موجودی ERP ۱۰ ≥ نیاز ۶ → کسری ندارد
        Assert.Equal(0, r.CountedItemsUsed);
        Assert.Equal(3, r.ErpItemsUsed);
        Assert.Equal("2 قلم کسری یافت شد. موجودی: 0 کالا از شمارش، 3 کالا از موجودی ERP.", r.Message);
        Assert.Contains("inventory-items?FacilityId=11&PageNo=1&PageSize=" + BranchInventoryReader.PageSize, erp.Gets);
        Assert.Empty(erp.Posts);
    }

    [Fact]
    public async Task CountedItems_OverrideErp_IncludingCountedZero_UncountedUseErp()
    {
        SeedForecast((1, 10), (2, 4), (3, 6));
        var erp = Erp(new Dictionary<int, decimal> { [1] = 3, [2] = 1, [3] = 1 });

        // کالای ۱: اول ۵ و بعد ۰ ثبت شده → آخرین ردیف (۰) برنده است و موجودی ERP (۳) نادیده گرفته می‌شود
        // کالای ۲: شمارش ۴ جای ERP (۱) را می‌گیرد؛ کالای ۳: بدون شمارش → ERP (۱)
        var r = await Run(erp, (1, 5), (2, 4), (1, 0));

        var s = ByItem(r);
        Assert.Equal(0, s[1].OnHandQty);
        Assert.Equal(10, s[1].ShortageQty);
        Assert.False(s.ContainsKey(2));
        Assert.Equal(1, s[3].OnHandQty);
        Assert.Equal(5, s[3].ShortageQty);
        Assert.Equal(2, r.CountedItemsUsed);
        Assert.Equal(1, r.ErpItemsUsed);
        Assert.Contains("2 کالا از شمارش، 1 کالا از موجودی ERP", r.Message);

        using var db = NewDb();
        var saved = db.RequirementCalculationItems.ToDictionary(i => i.ItemId);
        Assert.Equal(new[] { 1, 3 }, saved.Keys.OrderBy(k => k));
        Assert.Equal(0, saved[1].OnHandQty);
        Assert.Equal(1, saved[3].OnHandQty);
    }

    [Fact]
    public async Task UncountedItemMissingFromErp_IsZero()
    {
        SeedForecast((2, 4));
        var erp = Erp(new Dictionary<int, decimal> { [1] = 3 });

        var r = await Run(erp);

        var only = Assert.Single(r.ShortageItems);
        Assert.Equal(2, only.ItemId);
        Assert.Equal(0, only.OnHandQty);
        Assert.Equal(4, only.ShortageQty);
    }

    [Fact]
    public async Task ErpStockOfSemiFinishedItem_IsBomExploded_LikeACountedOne()
    {
        SeedForecast((1, 10));

        // موجودی ERP کالای نیمه‌ساخته ۵۰۰ = ۳ → ۳ × ۲ = ۶ واحد از ماده‌ی ۱؛ به‌علاوه‌ی ۱ واحد خود ماده‌ی ۱ در ERP
        var fromErp = await Run(Erp(new Dictionary<int, decimal> { [500] = 3, [1] = 1 }));
        var e = Assert.Single(fromErp.ShortageItems);
        Assert.Equal(7, e.OnHandQty);
        Assert.Equal(3, e.ShortageQty);

        // همان موجودی اگر شمارش شده بود: نتیجه یکسان
        var fromCount = await Run(Erp(new Dictionary<int, decimal>()), (500, 3), (1, 1));
        var c = Assert.Single(fromCount.ShortageItems);
        Assert.Equal(e.OnHandQty, c.OnHandQty);
        Assert.Equal(e.ShortageQty, c.ShortageQty);
    }

    [Fact]
    public async Task ErpInventoryReadFailure_Returns502_AndSavesNoCalculation()
    {
        SeedForecast((1, 10));
        var erp = Erp(inventory: null);
        using var db = NewDb();
        var svc = new RequirementCalculationService(db, new GapFactory(erp), new BomExplosionService());
        var ctl = new RequirementCalculationController(new FixedUser(Clerk()), svc);
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer t";
        ctl.ControllerContext = new ControllerContext { HttpContext = http };

        var r = await ctl.Run(new RunRequirementCalculationRequest
        {
            WorkingDate = Day,
            CountedItems = new() { new CountedItemInputDto { ItemId = 2, UnitId = 3, CountedQty = 0 } }
        });

        var obj = Assert.IsAssignableFrom<ObjectResult>(r);
        Assert.Equal(502, obj.StatusCode);
        Assert.Equal("erp_unavailable", obj.Value!.GetType().GetProperty("code")!.GetValue(obj.Value));
        Assert.StartsWith(MrpPreconditions.ErpUnavailablePrefix, (string)obj.Value.GetType().GetProperty("message")!.GetValue(obj.Value)!);

        using var check = NewDb();
        Assert.Empty(check.RequirementCalculations);
        Assert.Empty(check.RequirementCalculationItems);
        Assert.Empty(erp.Posts);
    }

    private sealed class FixedUser : ICurrentUserService
    {
        private readonly CurrentUserInfo _u;
        public FixedUser(CurrentUserInfo u) { _u = u; }
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(_u);
    }
}
