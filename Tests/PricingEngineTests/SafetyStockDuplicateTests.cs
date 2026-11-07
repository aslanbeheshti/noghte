using ClosedXML.Excel;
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
/// ردیف‌های تکراری Safety Stock (یک کالا چند بار در یک شعبه) نباید ۵۰۰ بدهند:
/// ذخیره‌ی گروهی/تکی/ایمپورت یکی را نگه می‌دارند و بقیه را غیرفعال می‌کنند؛ درج هم‌زمان → ۴۰۹ با پیام فارسی.
/// برای ساختن داده‌ی تکراری قدیمی، ایندکس یکتا در SQLite همین تست موقتاً حذف می‌شود.
/// </summary>
public class SafetyStockDuplicateTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public SafetyStockDuplicateTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private BranchDbContext NewDb() => new(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(_conn).Options);

    private static CurrentUserInfo Clerk(int facility = 11) => new()
    {
        UserId = 7, FacilityId = facility, FacilityName = "شعبه", Role = BranchRoles.Branch,
        ErpUsername = "erp-user", ErpPasswordDecrypted = "x"
    };

    private static SafetyStockController Ctl(BranchDbContext db, SafetyStockExcelService? excel = null)
    {
        var c = new SafetyStockController(db, null!, excel!);
        var http = new DefaultHttpContext();
        http.Items[BranchCurrentUser.ItemKey] = Clerk();
        c.ControllerContext = new ControllerContext { HttpContext = http };
        return c;
    }

    private static int StatusOf(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => -1 };

    /// <summary>شبیه‌سازی دیتابیس قدیمی بدون ایندکس یکتا + سه ردیف فعال برای کالای ۱ و دو ردیف برای کالای ۲</summary>
    private void SeedLegacyDuplicates()
    {
        using var db = NewDb();
        db.Database.ExecuteSqlRaw("DROP INDEX IF EXISTS \"IX_SafetyStockItems_FacilityId_ItemId\";");
        var t = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        db.SafetyStockItems.AddRange(
            new SafetyStockItem { FacilityId = 11, ItemId = 1, ItemName = "الف", MinimumQty = 1, IsActive = true, UpdatedAt = t },
            new SafetyStockItem { FacilityId = 11, ItemId = 1, ItemName = "الف", MinimumQty = 2, IsActive = true, UpdatedAt = t.AddDays(2) },
            new SafetyStockItem { FacilityId = 11, ItemId = 1, ItemName = "الف", MinimumQty = 3, IsActive = true, UpdatedAt = t.AddDays(1) },
            new SafetyStockItem { FacilityId = 11, ItemId = 2, ItemName = "ب", MinimumQty = 4, IsActive = true, UpdatedAt = t },
            new SafetyStockItem { FacilityId = 11, ItemId = 2, ItemName = "ب", MinimumQty = 5, IsActive = true, UpdatedAt = t });
        db.SaveChanges();
    }

    [Fact]
    public async Task Bulk_WithLegacyDuplicates_Succeeds_OneActiveRowWithNewValue()
    {
        SeedLegacyDuplicates();

        using (var db = NewDb())
        {
            var r = await Ctl(db).SaveBulk(new SaveSafetyStockBulkRequest
            {
                FacilityId = 11,
                Items = new() { new() { ItemId = 1, ItemName = "الف", MinimumQty = 9 }, new() { ItemId = 2, MinimumQty = null } }
            });
            Assert.Equal(200, StatusOf(r));
        }

        using (var db = NewDb())
        {
            var one = db.SafetyStockItems.Where(s => s.FacilityId == 11 && s.ItemId == 1).ToList();
            Assert.Equal(3, one.Count); // ردیفی حذف نمی‌شود
            var active = Assert.Single(one, s => s.IsActive);
            Assert.Equal(9, active.MinimumQty);
            // ردیف منتخب همان «آخرین به‌روزرسانی» بود (ردیف دوم با مقدار قبلی ۲)
            Assert.Equal(one.OrderBy(s => s.Id).ElementAt(1).Id, active.Id);

            // پاک‌کردن کالای ۲ همه‌ی ردیف‌های فعالش را غیرفعال می‌کند
            Assert.DoesNotContain(db.SafetyStockItems.Where(s => s.FacilityId == 11 && s.ItemId == 2), s => s.IsActive);
        }
    }

    [Fact]
    public async Task SingleSave_WithLegacyDuplicates_KeepsOneActive()
    {
        SeedLegacyDuplicates();
        using (var db = NewDb())
            Assert.Equal(200, StatusOf(await Ctl(db).Save(new SaveSafetyStockRequest { FacilityId = 11, ItemId = 2, ItemName = "ب", MinimumQty = 6 })));

        using (var db = NewDb())
        {
            var two = db.SafetyStockItems.Where(s => s.FacilityId == 11 && s.ItemId == 2).ToList();
            var active = Assert.Single(two, s => s.IsActive);
            Assert.Equal(6, active.MinimumQty);
            Assert.Equal(two.Max(s => s.Id), active.Id); // تساوی UpdatedAt → بزرگ‌ترین Id
        }
    }

    [Fact]
    public async Task Bulk_ResaveUpdatesInsteadOfInserting()
    {
        for (var qty = 1; qty <= 3; qty++)
        {
            using var db = NewDb();
            var r = await Ctl(db).SaveBulk(new SaveSafetyStockBulkRequest { FacilityId = 11, Items = new() { new() { ItemId = 5, ItemName = "ج", MinimumQty = qty } } });
            Assert.Equal(200, StatusOf(r));
        }
        using (var db = NewDb())
            Assert.Equal(200, StatusOf(await Ctl(db).Save(new SaveSafetyStockRequest { FacilityId = 11, ItemId = 5, ItemName = "ج", MinimumQty = 4 })));

        using var check = NewDb();
        var row = Assert.Single(check.SafetyStockItems.Where(s => s.ItemId == 5));
        Assert.Equal(4, row.MinimumQty);
        Assert.True(row.IsActive);
    }

    [Fact]
    public async Task Import_DuplicateItemInFile_UpdatesOneRow_No500()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("SafetyStock");
        ws.Cell(1, 1).Value = "شناسه کالا";
        ws.Cell(1, 2).Value = "نام کالا";
        ws.Cell(1, 3).Value = "حداقل موجودی";
        ws.Cell(2, 1).Value = 7; ws.Cell(2, 2).Value = "د"; ws.Cell(2, 3).Value = 2;
        ws.Cell(3, 1).Value = 7; ws.Cell(3, 2).Value = "د"; ws.Cell(3, 3).Value = 5;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        using (var db = NewDb())
        {
            var res = await new SafetyStockExcelService(null!, db).ImportAsync(Clerk(), ms);
            Assert.True(res.Success);
        }
        using var check = NewDb();
        var row = Assert.Single(check.SafetyStockItems.Where(s => s.ItemId == 7));
        Assert.Equal(5, row.MinimumQty);
    }

    [Fact]
    public async Task ConcurrentInsert_UniqueViolation_ReturnsPersianConflict()
    {
        using var a = NewDb();
        a.SafetyStockItems.Add(new SafetyStockItem { FacilityId = 11, ItemId = 3, ItemName = "ه", MinimumQty = 1 });

        // درخواست دوم زودتر همان کالا را درج کرده است
        using (var b = NewDb())
        {
            b.SafetyStockItems.Add(new SafetyStockItem { FacilityId = 11, ItemId = 3, ItemName = "ه", MinimumQty = 2 });
            b.SaveChanges();
        }

        var ex = await Assert.ThrowsAsync<SafetyStockBulkSaver.ConcurrentSaveException>(() => SafetyStockBulkSaver.SaveOrConflictAsync(a));
        Assert.Equal("این کالا هم‌زمان ذخیره شد؛ دوباره تلاش کنید.", ex.Message);
    }

    [Fact]
    public void Model_HasUniqueIndexOnFacilityAndItem()
    {
        using var db = NewDb();
        var entity = db.Model.FindEntityType(typeof(SafetyStockItem))!;
        var ix = Assert.Single(entity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(SafetyStockItem.FacilityId), nameof(SafetyStockItem.ItemId) }));
        Assert.True(ix.IsUnique);
        Assert.Null(ix.GetFilter()); // یکتای کامل؛ ردیف غیرفعال همان ردیف است و دوباره فعال می‌شود
    }
}
