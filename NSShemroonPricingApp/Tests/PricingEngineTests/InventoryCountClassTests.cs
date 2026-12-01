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
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace PricingEngineTests;

public class InventoryCountClassTests
{
    private static readonly DateOnly WorkingDate = new(2026, 11, 28);

    [Fact]
    public async Task Confirm_AOnlySendsPendingAForTheCurrentFacility()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDb(connection);
        var editor = new InventoryCountClassesController(db, null!, null!);
        Assert.IsType<OkObjectResult>(await editor.Save(new() { FacilityId = 11, Changes = { Change(1, 1), Change(2, 2), Change(3, 3) } }));
        Assert.IsType<OkObjectResult>(await editor.Save(new() { FacilityId = 44, Changes = { Change(1, 2), Change(2, 1) } }));

        var correction = new FakeCorrection();
        var service = new InventoryCountService(db, null!, correction);
        await service.SaveAsync(new() { FacilityId = 11, WorkingDate = WorkingDate, Items = { Count(2), Count(3), Count(4) } }, 1);
        await service.SaveAsync(new() { FacilityId = 11, WorkingDate = WorkingDate, MaxClass = 1, Items = { Count(1) } }, 1);
        await service.SaveAsync(new() { FacilityId = 44, WorkingDate = WorkingDate, Items = { Count(1), Count(2) } }, 2);

        var otherFacility = await service.GetAsync(44, WorkingDate, 1);
        Assert.Equal(2, Assert.Single(otherFacility).ItemId);
        Assert.Equal(new[] { 1, 2 }, (await service.GetAsync(11, WorkingDate, 2)).Select(c => c.ItemId).Order());
        Assert.Equal(new[] { 1, 2, 3 }, (await service.GetAsync(11, WorkingDate, 3)).Select(c => c.ItemId).Order());

        var user = new CurrentUserInfo { UserId = 1, FacilityId = 11 };
        var first = await service.ConfirmAsync(user, WorkingDate, 1);
        Assert.True(first.Success);
        Assert.Equal(1, first.ConfirmedItemsCount);
        Assert.Equal(1, Assert.Single(Assert.Single(correction.Requests).Items).ItemId);
        var entries = await db.InventoryCountEntries.AsNoTracking().ToListAsync();
        Assert.All(entries, c => Assert.Equal(c.FacilityId == 11 && c.ItemId == 1, c.IsConfirmed));

        Assert.False((await service.ConfirmAsync(user, WorkingDate, 1)).Success);
        Assert.Single(correction.Requests);
        Assert.True((await service.ConfirmAsync(user, WorkingDate)).Success);
        Assert.Equal(new[] { 2, 3, 4 }, correction.Requests[1].Items.Select(i => i.ItemId).Order());
    }

    [Fact]
    public async Task Confirm_RejectsStaleClassSnapshotBeforeCallingCorrection()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDb(connection);
        var editor = new InventoryCountClassesController(db, null!, null!);
        var user = new CurrentUserInfo { UserId = 1, FacilityId = 11 };
        var correction = new FakeCorrection();
        var service = new InventoryCountService(db, null!, correction);
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer test-token";
        var controller = new InventoryCountController(new FakeCurrentUser(user), service)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };

        await editor.Save(new() { FacilityId = 11, Changes = { Change(1, 1), Change(2, 2) } });
        await service.SaveAsync(new() { FacilityId = 11, WorkingDate = WorkingDate, Items = { Count(1), Count(2) } }, user.UserId);
        var request = new ConfirmInventoryCountRequest { ExpectedClassItemIds = [1] };
        await editor.Save(new() { FacilityId = 11, Changes = { Change(2, 1) } });

        var conflict = Assert.IsType<ConflictObjectResult>(await controller.Confirm(WorkingDate, 1, request));
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Equal("count_scope_changed", System.Text.Json.JsonSerializer.SerializeToElement(conflict.Value).GetProperty("code").GetString());
        Assert.Empty(correction.Requests);
        Assert.All(await service.GetAsync(11, WorkingDate), item => Assert.False(item.IsConfirmed));

        request.ExpectedClassItemIds = [2, 1];
        var result = Assert.IsType<ConfirmInventoryCountResultDto>(Assert.IsType<OkObjectResult>(await controller.Confirm(WorkingDate, 1, request)).Value);
        Assert.True(result.Success);
        Assert.Equal(new[] { 1, 2 }, Assert.Single(correction.Requests).Items.Select(i => i.ItemId).Order());
    }

    [Fact]
    public async Task Confirm_OverlappingScopesSendEachPendingItemOnce()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDb(connection);
        await using var otherDb = await CreateDb(connection);
        await using var saveDb = await CreateDb(connection);
        var editor = new InventoryCountClassesController(db, null!, null!);
        await editor.Save(new() { FacilityId = 11, Changes = { Change(1, 1), Change(2, 2) } });

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var correction = new FakeCorrection(() =>
        {
            entered.SetResult();
            return release.Task;
        });
        var service = new InventoryCountService(db, null!, correction);
        var otherService = new InventoryCountService(otherDb, null!, correction);
        var saveService = new InventoryCountService(saveDb, null!, correction);
        var user = new CurrentUserInfo { UserId = 1, FacilityId = 11 };
        await service.SaveAsync(new() { FacilityId = 11, WorkingDate = WorkingDate, Items = { Count(1), Count(2) } }, user.UserId);

        var first = service.ConfirmAsync(user, WorkingDate, 1, [1]);
        Task<ConfirmInventoryCountResultDto> second;
        Task<int> scopedSave;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second = otherService.ConfirmAsync(user, WorkingDate, 2, [1, 2]);
            scopedSave = saveService.SaveAsync(new()
            {
                FacilityId = 11, WorkingDate = WorkingDate, MaxClass = 2, Items = { Count(1, 7) }
            }, user.UserId);
            Assert.False(second.IsCompleted);
            Assert.False(scopedSave.IsCompleted);
        }
        finally
        {
            release.SetResult();
        }

        Assert.All(await Task.WhenAll(first, second), result => Assert.True(result.Success));
        Assert.Equal(0, await scopedSave);
        Assert.Equal(new[] { 1, 2 }, correction.Requests.Select(request => Assert.Single(request.Items).ItemId));
    }

    [Fact]
    public async Task SaveClasses_ValidatesTheWholeBatch_AndClearsOnlySpecifiedAssignments()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDb(connection);
        var editor = new InventoryCountClassesController(db, new NoCredentials(), null!);
        await editor.Save(new() { FacilityId = 11, Changes = { Change(1, 1), Change(2, 3) } });
        await editor.Save(new() { FacilityId = 44, Changes = { Change(1, 2) } });
        foreach (var invalid in new[] { Change(1, 3), Change(0, 1), Change(3, 4), null })
        {
            Assert.IsType<BadRequestObjectResult>(await editor.Save(new()
            {
                FacilityId = 11,
                Changes = { Change(1, 2), invalid }
            }));
        }
        Assert.DoesNotContain(db.ChangeTracker.Entries<InventoryCountClass>(), e => e.State != EntityState.Unchanged);

        var editorView = Assert.IsType<InventoryCountClassEditorDto>(Assert.IsType<OkObjectResult>(await editor.GetItems(11)).Value);
        Assert.NotNull(editorView.Warning);
        Assert.All(editorView.Items, row => Assert.False(row.InLiveInventory));
        Assert.Contains(editorView.Items, row => row is { ItemId: 1, CountClass: 1, ItemName: "Item 1" });

        Assert.IsType<OkObjectResult>(await editor.Save(new() { FacilityId = 11, Changes = { Change(1, null) } }));
        Assert.Equal(3, (await db.InventoryCountClasses.SingleAsync(c => c.FacilityId == 11)).CountClass);
        Assert.Equal(2, (await db.InventoryCountClasses.SingleAsync(c => c.FacilityId == 44)).CountClass);
    }

    [Fact]
    public async Task ScopedSaveAndExcelImport_RejectTheWholeBatchWithAnOutOfScopeItem()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDb(connection);
        var editor = new InventoryCountClassesController(db, null!, null!);
        await editor.Save(new() { FacilityId = 11, Changes = { Change(1, 1), Change(2, 2) } });
        var service = new InventoryCountService(db, null!, new FakeCorrection());
        await service.SaveAsync(new() { FacilityId = 11, WorkingDate = WorkingDate, Items = { Count(1) } }, 1);

        await Assert.ThrowsAsync<InventoryCountScopeException>(() => service.SaveAsync(new()
        {
            FacilityId = 11, WorkingDate = WorkingDate, MaxClass = 1, Items = { Count(1, 9), Count(2) }
        }, 1));

        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Count");
        sheet.Cell(1, 1).Value = "شناسه کالا";
        sheet.Cell(1, 2).Value = "موجودی شمارش‌شده";
        sheet.Cell(2, 1).Value = 1;
        sheet.Cell(2, 2).Value = 9;
        sheet.Cell(3, 1).Value = 2;
        sheet.Cell(3, 2).Value = 0;
        sheet.Cell(4, 1).Value = 2;
        sheet.Cell(4, 2).Value = 0;
        sheet.Cell(5, 1).Value = 5;
        using var file = new MemoryStream();
        workbook.SaveAs(file);
        file.Position = 0;

        var rejected = await service.ImportExcelAsync(11, WorkingDate, 1, file, 1);
        Assert.False(rejected.Success);
        Assert.Equal(0, rejected.SavedCount);
        Assert.Empty(rejected.SavedItemIds);
        Assert.Contains("2", rejected.Message);
        Assert.Equal(5, Assert.Single(await service.GetAsync(11, WorkingDate)).CountedQty);
        Assert.DoesNotContain(db.ChangeTracker.Entries<InventoryCountEntry>(), e => e.State != EntityState.Unchanged);

        file.Position = 0;
        var accepted = await service.ImportExcelAsync(11, WorkingDate, 1, file, 2);
        Assert.True(accepted.Success);
        Assert.Equal(3, accepted.SavedCount);
        Assert.Equal(new[] { 1, 2 }, accepted.SavedItemIds);
        Assert.Equal(new[] { 9m, 0m }, (await service.GetAsync(11, WorkingDate)).OrderBy(c => c.ItemId).Select(c => c.CountedQty));

        await service.SaveAsync(new() { FacilityId = 11, WorkingDate = WorkingDate, Items = { Count(1, 12) } }, 1);
        Assert.True((await service.ConfirmAsync(new CurrentUserInfo { FacilityId = 11 }, WorkingDate, 1)).Success);
        Assert.Equal(1, await service.SaveAsync(new()
        {
            FacilityId = 11, WorkingDate = WorkingDate, MaxClass = 2, Items = { Count(1, 7), Count(2, 8) }
        }, 1));
        Assert.Equal(new[] { 12m, 8m }, (await service.GetAsync(11, WorkingDate)).OrderBy(c => c.ItemId).Select(c => c.CountedQty));

        file.Position = 0;
        var afterConfirmation = await service.ImportExcelAsync(11, WorkingDate, 1, file, 2);
        Assert.True(afterConfirmation.Success);
        Assert.Equal(2, afterConfirmation.SavedCount);
        Assert.Equal(2, Assert.Single(afterConfirmation.SavedItemIds));
        Assert.Equal(new[] { 12m, 0m }, (await service.GetAsync(11, WorkingDate)).OrderBy(c => c.ItemId).Select(c => c.CountedQty));

        file.Position = 0;
        var legacy = await service.ImportExcelAsync(11, WorkingDate, 1, file);
        Assert.Equal(new[] { 1, 2 }, legacy.SavedItemIds);
        Assert.Equal(9, (await service.GetAsync(11, WorkingDate)).Single(item => item.ItemId == 1).CountedQty);
    }

    private static async Task<BranchDbContext> CreateDb(SqliteConnection connection)
    {
        var db = new BranchDbContext(new DbContextOptionsBuilder<BranchDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private static InventoryCountClassChangeDto Change(int itemId, int? countClass)
        => new() { ItemId = itemId, CountClass = countClass, ItemName = $"Item {itemId}" };

    private static InventoryCountItemInputDto Count(int itemId, decimal qty = 5)
        => new() { ItemId = itemId, UnitId = 7, CountedQty = qty };

    private sealed class FakeCorrection(Func<Task>? waitForFirst = null) : IInventoryCorrectionService
    {
        public List<RunInventoryCorrectionRequest> Requests { get; } = new();

        public async Task<InventoryCorrectionResultDto> RunAsync(CurrentUserInfo user, RunInventoryCorrectionRequest request)
        {
            Requests.Add(request);
            if (Requests.Count == 1 && waitForFirst != null) await waitForFirst();
            return new InventoryCorrectionResultDto { Success = true };
        }
    }

    private sealed class NoCredentials : IFacilityErpCredentialResolver
    {
        public Task<CurrentUserInfo?> ResolveAsync(int facilityId) => Task.FromResult<CurrentUserInfo?>(null);
    }

    private sealed class FakeCurrentUser(CurrentUserInfo user) : ICurrentUserService
    {
        public Task<CurrentUserInfo?> GetCurrentUserAsync(string token) => Task.FromResult<CurrentUserInfo?>(user);
    }
}
