using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>داشبورد — فیلتر بازه‌ی کارت‌های «روند فاکتورهای شعب» و «سهم شعب» (invoices.range، from/to اختیاری).</summary>
public partial class DashboardTests
{
    [Fact]
    public async Task Range_Default_IsCurrentMonth_MatchesMonthFields()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var inv = (await Service(db).GetAsync(Roles.Admin)).Invoices!;
        var g = Assert.IsType<DashboardRange>(inv.Range);

        Assert.True(g.IsMonth);
        Assert.Equal("مهر 1405", g.Label);
        Assert.Equal("2026-09-23", g.From);
        Assert.Equal("2026-10-22", g.To);
        Assert.Equal(30, g.Days);
        Assert.Equal(inv.MonthCount, g.Count);
        Assert.Equal(inv.MonthTotal, g.Total);
        Assert.Equal(inv.Month.Select(p => (p.Date, p.Total, p.Count)), g.Daily.Select(p => (p.Date, p.Total, p.Count)));
        Assert.Equal(inv.ByBranch.Select(b => (b.BranchId, b.Total)), g.ByBranch.Select(b => (b.BranchId, b.Total)));
        // هفته: ۷ روز منتهی به امروز، داخل بازه
        Assert.Equal(7, g.Week.Count);
        Assert.Equal("2026-10-05", g.Week[^1].Date);
        Assert.Equal(7000m, g.Week.Sum(p => p.Total));
    }

    [Fact]
    public async Task Range_Custom_FiltersTrendAndBranchShare_MonthKpisUnchanged()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Admin, new DateOnly(2026, 9, 20), new DateOnly(2026, 10, 4));
        var inv = d.Invoices!;
        var g = inv.Range!;

        Assert.False(g.IsMonth);
        Assert.Null(g.Label);
        // 22 شهریور (7000) + 1 مهر (1000) + 4000 + 2500؛ باطل‌شده و بیرون از بازه شمرده نمی‌شوند
        Assert.Equal(4, g.Count);
        Assert.Equal(14500m, g.Total);
        // بازه‌ی گذشته: سری روزانه تا «تا»
        Assert.Equal(15, g.Daily.Count);
        Assert.Equal("2026-09-20", g.Daily[0].Date);
        Assert.Equal("2026-10-04", g.Daily[^1].Date);
        Assert.Equal(g.Total, g.Daily.Sum(p => p.Total));
        // هفتگی: ۷ روز منتهی به «تا»
        Assert.Equal(7, g.Week.Count);
        Assert.Equal("2026-09-28", g.Week[0].Date);
        Assert.Equal(6500m, g.Week.Sum(p => p.Total));
        // سهم شعب روی بازه
        Assert.Equal(2, g.ByBranch.Count);
        Assert.Equal("شعبه ونک", g.ByBranch[0].Title);
        Assert.Equal(9500m, g.ByBranch[0].Total);
        Assert.Equal(5000m, g.ByBranch[1].Total);

        // بقیه‌ی داشبورد همان ماه جاری می‌ماند
        Assert.Equal(4, inv.MonthCount);
        Assert.Equal(8000m, inv.MonthTotal);
        Assert.Equal(13, inv.Month.Count);
        Assert.Equal("2026-09-23", d.MonthStart);
    }

    [Fact]
    public async Task Range_PreviousJalaliMonth_IsMonthWithLabel_FullDailySeries()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var g = (await Service(db).GetAsync(Roles.Finance, new DateOnly(2026, 8, 23), new DateOnly(2026, 9, 22))).Invoices!.Range!;

        Assert.True(g.IsMonth);
        Assert.Equal("شهریور 1405", g.Label);
        Assert.Equal(31, g.Daily.Count);
        Assert.Equal(7300m, g.Total);
        Assert.Equal(2, g.Count);
        // هفته‌ی آخر شهریور: 16..22 سپتامبر
        Assert.Equal("2026-09-16", g.Week[0].Date);
        Assert.Equal("2026-09-22", g.Week[^1].Date);
    }

    [Fact]
    public async Task Range_ShortRange_WeekClampedToRange_AndCenterConsumptionExcluded()
    {
        SeedAll();
        using (var db0 = new AppDbContext(_options))
        {
            db0.Invoices.Add(new Invoice
            {
                Number = "CC-1", IssueDate = new DateOnly(2026, 10, 4), SendDate = new DateOnly(2026, 10, 4), BranchId = null, BranchTitle = "مرکز",
                PriceSnapshotId = 1, PriceDate = new DateOnly(2026, 10, 4), Total = 123456m, Status = InvoiceStatuses.Active, CreatedBy = "wh",
                Kind = InvoiceKinds.CenterConsumption
            });
            db0.SaveChanges();
        }
        using var db = new AppDbContext(_options);
        var g = (await Service(db).GetAsync(Roles.Warehouse, new DateOnly(2026, 10, 3), new DateOnly(2026, 10, 4))).Invoices!.Range!;

        Assert.Equal(2, g.Daily.Count);
        Assert.Equal(2, g.Week.Count);
        Assert.Equal("2026-10-03", g.Week[0].Date);
        Assert.Equal(6500m, g.Total);
        Assert.Equal(2, g.Count);
        Assert.DoesNotContain(g.ByBranch, b => b.Total == 123456m);
    }

    [Fact]
    public async Task Range_Viewer_HasNoInvoiceRange()
    {
        SeedAll();
        using var db = new AppDbContext(_options);
        var d = await Service(db).GetAsync(Roles.Viewer, new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1));
        Assert.Null(d.Invoices);
    }

    [Theory]
    [InlineData(null, null, true, null)]
    [InlineData("", "  ", true, null)]
    [InlineData("2026-09-23", "2026-10-22", true, null)]
    [InlineData("2026-10-01", "2026-10-01", true, null)]
    [InlineData("2026-10-01", null, false, "هر دو")]
    [InlineData(null, "2026-10-01", false, "هر دو")]
    [InlineData("1405/07/01", "2026-10-01", false, "«از» نامعتبر")]
    [InlineData("2026-10-01", "2026-13-01", false, "«تا» نامعتبر")]
    [InlineData("2026-10-05", "2026-10-01", false, "نباید بعد")]
    [InlineData("2025-08-01", "2026-10-05", false, "400")]
    public void ParseRange_Validates(string? from, string? to, bool ok, string? errorPart)
    {
        var (f, t, error) = DashboardService.ParseRange(from, to);
        if (ok)
        {
            Assert.Null(error);
            Assert.Equal(string.IsNullOrWhiteSpace(from), f == null);
            Assert.Equal(string.IsNullOrWhiteSpace(to), t == null);
        }
        else
        {
            Assert.NotNull(error);
            Assert.Contains(errorPart!, error);
            Assert.Null(f);
            Assert.Null(t);
        }
    }

    [Fact]
    public void ParseRange_MaxDays_IsInclusive()
    {
        var from = new DateOnly(2025, 9, 1);
        Assert.Null(DashboardService.ParseRange(Iso(from), Iso(from.AddDays(DashboardService.MaxRangeDays - 1))).Error);
        Assert.NotNull(DashboardService.ParseRange(Iso(from), Iso(from.AddDays(DashboardService.MaxRangeDays))).Error);
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Controller_InvalidRange_Returns400WithPersianMessage()
    {
        using var db = new AppDbContext(_options);
        var c = new DashboardController(Service(db));
        var r = await c.Get("2026-10-05", "2026-10-01", CancellationToken.None);
        var bad = Assert.IsType<BadRequestObjectResult>(r);
        var msg = bad.Value!.GetType().GetProperty("message")!.GetValue(bad.Value) as string;
        Assert.Contains("نباید بعد", msg);
    }
}
