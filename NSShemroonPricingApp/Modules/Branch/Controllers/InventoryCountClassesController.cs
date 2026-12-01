using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Application.Services;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Auth;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Controllers;

[ApiController]
[Route("api/[controller]")]
[BranchAuthorize(BranchRoles.SuperAdmin)]
[FacilityScope]
public sealed class InventoryCountClassesController(
    BranchDbContext db,
    IFacilityErpCredentialResolver credentialResolver,
    IErpClientFactory erpClientFactory) : ControllerBase
{
    [HttpGet]
    [BranchAuthorize(BranchRoles.Branch, BranchRoles.SuperAdmin)]
    public async Task<IActionResult> Get([FromQuery] int facilityId)
    {
        if (facilityId <= 0) return BadRequest(new { message = "شعبه را انتخاب کنید." });

        var classes = await Assignments(facilityId).AsNoTracking()
            .Select(c => new { c.ItemId, c.CountClass })
            .ToListAsync();
        return Ok(classes);
    }

    [HttpGet("items")]
    public async Task<IActionResult> GetItems([FromQuery] int facilityId)
    {
        if (facilityId <= 0) return BadRequest(new { message = "شعبه را انتخاب کنید." });

        var saved = await Assignments(facilityId).AsNoTracking().ToDictionaryAsync(c => c.ItemId);
        var items = new Dictionary<int, InventoryCountClassEditorItemDto>();
        string? warning = null;
        try
        {
            var credentials = await credentialResolver.ResolveAsync(facilityId);
            if (credentials == null || string.IsNullOrWhiteSpace(credentials.ErpUsername) || string.IsNullOrEmpty(credentials.ErpPasswordDecrypted))
            {
                warning = BranchOrderService.NoBranchErpCredentialsMessage;
            }
            else
            {
                var erp = erpClientFactory.CreateForBranch(credentials.ErpUsername, credentials.ErpPasswordDecrypted);
                var read = await BranchInventoryReader.ReadAllRowsWithStatusAsync(erp, facilityId);
                foreach (var row in read.Rows)
                {
                    var item = BranchInventoryReader.ParseItem(row);
                    if (item is not { ItemId: > 0 }) continue;
                    saved.TryGetValue(item.ItemId, out var assignment);
                    var name = string.IsNullOrWhiteSpace(item.ItemName) ? assignment?.ItemName ?? "" : item.ItemName;
                    items.TryAdd(item.ItemId, new(item.ItemId, name, assignment?.CountClass, true));
                }
                if (!read.Complete) warning = ErpPagedReader.IncompleteWarning;
            }
        }
        catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
        {
            warning = MrpPreconditions.ErpFailureMessage(ex);
        }

        foreach (var assignment in saved.Values)
            items.TryAdd(assignment.ItemId, new(assignment.ItemId, assignment.ItemName, assignment.CountClass, false));

        return Ok(new InventoryCountClassEditorDto(items.Values.ToList(), warning));
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save([FromBody] SaveInventoryCountClassesRequest request)
    {
        if (request.FacilityId <= 0) return BadRequest(new { message = "شعبه را انتخاب کنید." });

        var changes = new Dictionary<int, InventoryCountClassChangeDto>();
        foreach (var change in request.Changes)
        {
            if (change == null || change.ItemId <= 0 || change.CountClass is < 1 or > 3 || !changes.TryAdd(change.ItemId, change))
                return BadRequest(new { message = "شناسهٔ کالا باید مثبت و یکتا باشد و طبقهٔ کالا باید A، B، C یا بدون طبقه باشد." });
        }

        var saved = await Assignments(request.FacilityId)
            .Where(c => changes.Keys.Contains(c.ItemId)).ToDictionaryAsync(c => c.ItemId);
        foreach (var change in changes.Values)
        {
            saved.TryGetValue(change.ItemId, out var current);
            if (change.CountClass == current?.CountClass) continue;
            if (change.CountClass is int countClass)
            {
                if (current == null)
                {
                    current = new InventoryCountClass { FacilityId = request.FacilityId, ItemId = change.ItemId };
                    db.InventoryCountClasses.Add(current);
                }
                current.CountClass = countClass;
                if (!string.IsNullOrWhiteSpace(change.ItemName)) current.ItemName = change.ItemName.Trim();
            }
            else if (current != null)
            {
                db.InventoryCountClasses.Remove(current);
            }
        }

        try
        {
            return Ok(new { count = await db.SaveChangesAsync() });
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || SafetyStockBulkSaver.IsUniqueViolation(ex))
        {
            return Conflict(new { message = "طبقه‌بندی این شعبه هم‌زمان تغییر کرده است. دوباره ذخیره کنید." });
        }
    }

    private IQueryable<InventoryCountClass> Assignments(int facilityId)
        => db.InventoryCountClasses.Where(c => c.FacilityId == facilityId);
}
