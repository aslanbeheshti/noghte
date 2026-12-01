using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.ErpClient;

namespace NSSemroonBranchApp.Application.Services;

public partial class TransferService
{
    private static readonly SemaphoreSlim[] ReceiptLocks = Enumerable.Range(0, 64)
        .Select(_ => new SemaphoreSlim(1)).ToArray();

    private static async Task<T> WithReceiptLockAsync<T>(int issuanceId, Func<Task<T>> operation)
    {
        var receiptLock = ReceiptLocks[(int)(unchecked((uint)issuanceId) % (uint)ReceiptLocks.Length)];
        await receiptLock.WaitAsync();
        try
        {
            return await operation();
        }
        finally
        {
            receiptLock.Release();
        }
    }

    public Task<TransferReceiptDraftDto> SaveReceiptDraftAsync(CurrentUserInfo user, int issuanceId, ReceiveTransferRequest request)
    {
        if (user.Role != BranchRoles.Branch || user.FacilityId <= 0)
            throw new TransferAccessDeniedException();
        if (!BranchRoles.MayEditReceipts(user.Role, user.ImpersonatorUserId.HasValue, user.CanEditReceipts))
            throw new ReceiptCorrectionsDisabledException();
        if (request.Items is not { Count: > 0 } items || items.Any(item => item == null || item.ItemId <= 0 || item.UnitId <= 0 || item.Qty < 0))
            throw InvalidDraftItems();

        return WithReceiptLockAsync(issuanceId, async () =>
        {
            var db = _db ?? throw new InvalidOperationException("A branch database is required.");
            var existing = await db.TransferReceiptDrafts.AsNoTracking().SingleOrDefaultAsync(draft => draft.IssuanceId == issuanceId);
            if (existing != null)
            {
                if (existing.DestinationFacilityId != user.FacilityId)
                    throw new TransferAccessDeniedException();
                if (!SameQuantities(GroupQuantities(items.Select(item => (item.ItemId, item.UnitId, item.Qty))),
                    GroupQuantities(ReadDraftItems(existing.ProposedItemsJson))))
                    throw ReceiptDraftPending();
                return ToDraftDto(existing);
            }

            var erp = await DraftErpClientAsync(user, user.FacilityId);
            var issuance = await ReadDraftIssuanceAsync(erp, issuanceId);
            if (issuance.IssuanceId != issuanceId || issuance.DestinationFacilityId != user.FacilityId)
                throw new TransferAccessDeniedException();

            var original = GroupQuantities(issuance.Items);
            var proposed = GroupQuantities(items.Select(item => (item.ItemId, item.UnitId, item.Qty)));
            var metadata = issuance.Items.ToLookup(item => (item.ItemId, item.UnitId));
            if (items.Count != issuance.Items.Count || proposed.Count != original.Count ||
                items.GroupBy(item => (item.ItemId, item.UnitId)).Any(group => group.Count() != metadata[group.Key].Count()) ||
                SameQuantities(original, proposed))
                throw InvalidDraftItems();

            // A direct receive may have finished while the clerk was editing a stale page.
            if (await FindDraftReceiptIdAsync(erp, issuanceId) != null)
                throw new ReceiptDraftException(409, "transfer_already_received", "برای این حواله در ERP رسید ثبت شده است.");

            var proposedItems = items.Select(item =>
            {
                var originalItem = metadata[(item.ItemId, item.UnitId)].First();
                return new IncomingTransferItemDto
                {
                    ItemId = item.ItemId, ItemName = originalItem.ItemName, UnitId = item.UnitId,
                    UnitTitle = originalItem.UnitTitle, Qty = item.Qty
                };
            }).ToList();
            var draft = new TransferReceiptDraft
            {
                IssuanceId = issuanceId,
                SourceFacilityId = issuance.SourceFacilityId,
                SourceFacilityTitle = Limit(issuance.SourceFacilityTitle, 200),
                DestinationFacilityId = user.FacilityId,
                DestinationFacilityTitle = Limit(string.IsNullOrWhiteSpace(issuance.DestinationFacilityTitle) ? user.FacilityName : issuance.DestinationFacilityTitle, 200),
                ReferenceNo = Limit(issuance.ReferenceNo, 100),
                OccuredOn = issuance.OccuredOn,
                OriginalItemsJson = JsonSerializer.Serialize(issuance.Items),
                ProposedItemsJson = JsonSerializer.Serialize(proposedItems),
                SubmittedByUserId = user.UserId,
                SubmittedBy = Limit(user.Username, 200),
                SubmittedAtUtc = DateTime.UtcNow,
                SubmittedByImpersonatorUserId = user.ImpersonatorUserId
            };
            db.TransferReceiptDrafts.Add(draft);
            await db.SaveChangesAsync();
            return ToDraftDto(draft);
        });
    }

    public async Task<List<TransferReceiptDraftDto>> GetPendingReceiptDraftsAsync(CurrentUserInfo user)
    {
        EnsureDraftAdmin(user);
        var pending = await ScopedDrafts(user).Where(draft => draft.ApprovedAtUtc == null)
            .OrderBy(draft => draft.SubmittedAtUtc).ThenBy(draft => draft.IssuanceId).ToListAsync();
        return pending.Select(ToDraftDto).ToList();
    }

    public Task<ReceiveTransferResultDto> ApproveReceiptDraftAsync(CurrentUserInfo user, int issuanceId)
    {
        EnsureDraftAdmin(user);
        return WithReceiptLockAsync(issuanceId, async () =>
        {
            var db = _db ?? throw new InvalidOperationException("A branch database is required.");
            var draft = await db.TransferReceiptDrafts.SingleOrDefaultAsync(row => row.IssuanceId == issuanceId);
            if (draft == null || !CanSeeDestination(user, draft.DestinationFacilityId))
                throw new TransferAccessDeniedException();
            if (draft.ApprovedAtUtc.HasValue)
                return ReceiptSuccess(draft.ReceiptReferenceNo);

            var erp = await DraftErpClientAsync(user, draft.DestinationFacilityId);
            var proposed = ReadDraftItems(draft.ProposedItemsJson);
            var receiptId = await FindDraftReceiptIdAsync(erp, issuanceId);
            if (!receiptId.HasValue)
            {
                // The prior POST may still become visible in ERP. Never repeat an ambiguous creation.
                if (draft.CreationAttempted)
                    throw new ReceiptDraftException(409, "receipt_creation_unresolved",
                        "نتیجهٔ ساخت رسید قبلی هنوز در ERP مشخص نیست. وضعیت رسید را در ERP بررسی کنید و دوباره تأیید را بزنید.");

                var current = await ReadDraftIssuanceAsync(erp, issuanceId);
                if (current.IssuanceId != issuanceId || current.DestinationFacilityId != draft.DestinationFacilityId ||
                    current.SourceFacilityId != draft.SourceFacilityId ||
                    !SameQuantities(GroupQuantities(ReadDraftItems(draft.OriginalItemsJson)), GroupQuantities(current.Items)))
                    throw new ReceiptDraftException(409, "receipt_issuance_changed", "مقادیر یا مقصد حواله در ERP پس از ثبت پیش‌نویس تغییر کرده است.");

                var reserved = await db.TransferReceiptDrafts.Where(row => row.IssuanceId == issuanceId && !row.CreationAttempted && row.ApprovedAtUtc == null)
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.CreationAttempted, true));
                if (reserved != 1)
                    throw new ReceiptDraftException(409, "receipt_creation_unresolved", "این رسید در حال بررسی است. فهرست را به‌روزرسانی کنید.");
                await db.Entry(draft).ReloadAsync();

                string response;
                try
                {
                    response = await CreateEditedReceiptAsync(erp, issuanceId, draft.SourceFacilityId, draft.DestinationFacilityId,
                        proposed.Select(item => new ReceiveTransferItemInput { ItemId = item.ItemId, UnitId = item.UnitId, Qty = item.Qty }));
                }
                catch (ErpException ex) when (ex.IsAuthFailure || ex.StatusCode is 400 or 401 or 403 or 404 or 422)
                {
                    draft.CreationAttempted = false;
                    await db.SaveChangesAsync();
                    throw;
                }
                var error = ReadDraftWriteResponse(response, issuanceId);
                if (error != null)
                {
                    draft.CreationAttempted = false;
                    await db.SaveChangesAsync();
                    return new ReceiveTransferResultDto { Message = error };
                }

                receiptId = await FindDraftReceiptIdAsync(erp, issuanceId);
                if (!receiptId.HasValue)
                    throw new ReceiptDraftException(409, "receipt_creation_unresolved",
                        "رسید در ERP ساخته شد. پس از نمایش رسید در ERP دوباره تأیید را بزنید.");
            }

            using var receiptDocument = JsonDocument.Parse(await erp.GetAsync($"receipts/{receiptId}?IncludeItems=true"));
            var receipt = ReadSuccessfulResult(receiptDocument.RootElement);
            var actual = ReadErpReceiptQuantities(receipt);
            var linkedIssuanceId = ReadPositiveInt(receipt, "relatedToInventoryTransactionId");
            if (linkedIssuanceId == null && receipt.TryGetProperty("relatedToInventoryTransaction", out var related))
                linkedIssuanceId = ReadPositiveInt(related, "id");
            if (ReadPositiveInt(receipt, "id") != receiptId || ReadPositiveInt(receipt, "facilityId") != draft.DestinationFacilityId ||
                linkedIssuanceId != issuanceId ||
                (ReadPositiveInt(receipt, "sourceFacilityId") is int source && source != draft.SourceFacilityId) ||
                (ReadPositiveInt(receipt, "purpose") is int purpose && purpose != ReceiptPurposeTransfer) ||
                actual == null || !SameQuantities(GroupQuantities(proposed), actual))
                throw new ReceiptDraftException(409, "receipt_draft_mismatch", "مقصد یا مقادیر رسید ERP با پیش‌نویس ذخیره‌شده هم‌خوانی ندارد.");

            if (!IsAcceptedReceipt(receipt))
            {
                if (ReadPositiveInt(receipt, "status") is int status && status != 1)
                    throw new ReceiptDraftException(409, "erp_receipt_not_pending", "وضعیت رسید در ERP قابل تأیید نیست.");
                var response = await WriteAsync(() => erp.PutAsync($"receipts/{receiptId}/status/accept", new { description = (string?)null }), issuanceId);
                var error = ReadDraftWriteResponse(response, issuanceId);
                if (error != null)
                    return new ReceiveTransferResultDto { Message = "رسید در ERP ثبت شد و تأیید نهایی ناموفق بود. " + error };
            }

            var referenceNo = receipt.TryGetProperty("referenceNo", out var reference) && reference.ValueKind == JsonValueKind.String
                ? reference.GetString() : null;
            draft.ReceiptId = receiptId;
            draft.ReceiptReferenceNo = Limit(referenceNo ?? receiptId.Value.ToString(), 100);
            draft.ApprovedByUserId = user.UserId;
            draft.ApprovedBy = Limit(user.Username, 200);
            draft.ApprovedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return ReceiptSuccess(draft.ReceiptReferenceNo);
        });
    }

    private async Task<IErpClient> DraftErpClientAsync(CurrentUserInfo user, int facilityId)
    {
        var credentials = user.FacilityId == facilityId && HasErpCredentials(user) ? user : null;
        if (credentials == null && user.Role == BranchRoles.SuperAdmin && _credentialResolver != null)
            credentials = await _credentialResolver.ResolveAsync(facilityId);
        if (credentials == null || !HasErpCredentials(credentials))
            throw new ReceiptDraftException(400, "no_erp_credentials", MrpPreconditions.NoErpCredentialsMessage);
        return _erpClientFactory.CreateForBranch(credentials.ErpUsername, credentials.ErpPasswordDecrypted);
    }

    private static async Task<IncomingTransferDto> ReadDraftIssuanceAsync(IErpClient erp, int issuanceId)
    {
        using var document = JsonDocument.Parse(await erp.GetAsync($"issuances/{issuanceId}?IncludeItems=true"));
        var result = ReadSuccessfulResult(document.RootElement);
        if ((ReadPositiveInt(result, "purpose") is int purpose && purpose != NSShemroonPricingApp.Application.Common.ErpIssuancePurposes.Transfer) ||
            (ReadPositiveInt(result, "status") is int status && status != NSShemroonPricingApp.Application.Common.ErpIssuanceStatuses.Approved))
            throw new ReceiptDraftException(409, "transfer_not_receivable", "این حواله در ERP برای دریافت قابل استفاده نیست.");
        if (ReadPositiveInt(result, "facilityId") == null || ReadErpReceiptQuantities(result) == null)
            throw new ErpIncompleteListException("اقلام حواله به‌طور کامل از ERP خوانده نشد.");
        return MapIssuanceElement(result);
    }

    private static async Task<int?> FindDraftReceiptIdAsync(IErpClient erp, int issuanceId)
    {
        using var document = JsonDocument.Parse(await erp.GetAsync(
            $"receipts?RelatedToInventoryTransactionId={issuanceId}&PageSize=5&PageNo=1&SortDirection=2&SortPropertyName=Id"));
        var result = ReadSuccessfulResult(document.RootElement);
        if (!result.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            throw new ErpIncompleteListException("فهرست رسیدهای مرتبط با حواله از ERP خوانده نشد.");
        if (result.TryGetProperty("totalItems", out var total) &&
            (total.ValueKind != JsonValueKind.Number || !total.TryGetInt32(out var count) || count != items.GetArrayLength()))
            throw new ErpIncompleteListException("فهرست رسیدهای مرتبط با حواله کامل نیست.");
        if (items.GetArrayLength() == 0) return null;
        if (items.GetArrayLength() != 1)
            throw new ReceiptDraftException(409, "multiple_erp_receipts", "برای این حواله بیش از یک رسید در ERP پیدا شد.");
        return ReadPositiveInt(items[0], "id") ?? throw new ErpIncompleteListException("شناسهٔ رسید موجود در ERP قابل خواندن نبود.");
    }

    private static bool HasErpCredentials(CurrentUserInfo user)
        => !string.IsNullOrWhiteSpace(user.ErpUsername) && !string.IsNullOrEmpty(user.ErpPasswordDecrypted);

    private IQueryable<TransferReceiptDraft> ScopedDrafts(CurrentUserInfo user)
    {
        var query = (_db ?? throw new InvalidOperationException("A branch database is required.")).TransferReceiptDrafts.AsNoTracking();
        if (HasAllDestinationAccess(user)) return query;
        if (user.Role == BranchRoles.Branch) return query.Where(draft => draft.DestinationFacilityId == user.FacilityId);
        var facilities = user.AllowedFacilityIds.Append(user.FacilityId).ToArray();
        return query.Where(draft => facilities.Contains(draft.DestinationFacilityId));
    }

    private async Task AttachIncomingDraftsAsync(CurrentUserInfo user, List<IncomingTransferDto> transfers)
    {
        if (_db == null) return;
        var pending = await ScopedDrafts(user).Where(draft => draft.ApprovedAtUtc == null).ToListAsync();
        var byIssuance = transfers.ToDictionary(transfer => transfer.IssuanceId);
        foreach (var draft in pending)
        {
            var dto = ToDraftDto(draft);
            if (!byIssuance.TryGetValue(draft.IssuanceId, out var row))
            {
                row = new IncomingTransferDto
                {
                    IssuanceId = draft.IssuanceId, ReferenceNo = draft.ReferenceNo, OccuredOn = draft.OccuredOn,
                    SourceFacilityId = draft.SourceFacilityId, SourceFacilityTitle = draft.SourceFacilityTitle,
                    DestinationFacilityId = draft.DestinationFacilityId, DestinationFacilityTitle = draft.DestinationFacilityTitle,
                    Items = dto.OriginalItems
                };
                transfers.Add(row);
            }
            row.ReceiptDraft = dto;
        }
    }

    private async Task AttachConfirmedDraftsAsync(CurrentUserInfo user, List<ConfirmedReceiptDto> receipts)
    {
        if (_db == null || receipts.Count == 0) return;
        var receiptIds = receipts.Select(receipt => (int?)receipt.ReceiptId).ToArray();
        var drafts = await ScopedDrafts(user).Where(draft => draft.ReceiptId.HasValue && receiptIds.Contains(draft.ReceiptId))
            .ToListAsync();
        var byReceipt = drafts.ToDictionary(draft => draft.ReceiptId!.Value);
        foreach (var receipt in receipts)
            if (byReceipt.TryGetValue(receipt.ReceiptId, out var draft))
                receipt.ReceiptDraft = ToDraftDto(draft);
    }

    private static void EnsureDraftAdmin(CurrentUserInfo user)
    {
        if (user.Role != BranchRoles.SuperAdmin || user.ImpersonatorUserId.HasValue)
            throw new ReceiptDraftException(403, "draft_approval_forbidden", "برای بررسی پیش‌نویس به حساب ادمین کل وارد شوید.");
    }

    private static TransferReceiptDraftDto ToDraftDto(TransferReceiptDraft draft) => new()
    {
        IssuanceId = draft.IssuanceId,
        ReferenceNo = draft.ReferenceNo,
        DestinationFacilityId = draft.DestinationFacilityId,
        DestinationFacilityTitle = draft.DestinationFacilityTitle,
        SubmittedBy = draft.SubmittedBy,
        SubmittedAtUtc = DateTime.SpecifyKind(draft.SubmittedAtUtc, DateTimeKind.Utc),
        ApprovedBy = draft.ApprovedBy,
        Status = draft.ApprovedAtUtc.HasValue ? "approved" : "pending",
        OriginalItems = ReadDraftItems(draft.OriginalItemsJson),
        ProposedItems = ReadDraftItems(draft.ProposedItemsJson),
        ReceiptReferenceNo = draft.ReceiptReferenceNo
    };

    private static List<IncomingTransferItemDto> ReadDraftItems(string json)
        => JsonSerializer.Deserialize<List<IncomingTransferItemDto>>(json)!;

    private static Dictionary<(int ItemId, int UnitId), decimal> GroupQuantities(IEnumerable<IncomingTransferItemDto> items)
        => GroupQuantities(items.Select(item => (item.ItemId, item.UnitId, item.Qty)));

    private static Dictionary<(int ItemId, int UnitId), decimal> GroupQuantities(IEnumerable<(int ItemId, int UnitId, decimal Qty)> items)
    {
        try
        {
            return items.GroupBy(item => (item.ItemId, item.UnitId))
                .ToDictionary(group => group.Key, group => group.Sum(item => item.Qty));
        }
        catch (OverflowException)
        {
            throw InvalidDraftItems();
        }
    }

    private static bool SameQuantities(Dictionary<(int, int), decimal> left, Dictionary<(int, int), decimal> right)
        => left.Count == right.Count && left.All(line => right.TryGetValue(line.Key, out var qty) && qty == line.Value);

    private static Dictionary<(int, int), decimal>? ReadErpReceiptQuantities(JsonElement result)
    {
        if (!result.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0)
            return null;
        var quantities = new List<(int, int, decimal)>();
        foreach (var line in items.EnumerateArray())
        {
            var itemId = ReadPositiveInt(line, "productFeatureApplicabilityId");
            var unitId = ReadPositiveInt(line, "unitId");
            if (!itemId.HasValue || !unitId.HasValue || !line.TryGetProperty("qty", out var quantity) ||
                quantity.ValueKind != JsonValueKind.Number || !quantity.TryGetDecimal(out var qty) || qty < 0)
                return null;
            quantities.Add((itemId.Value, unitId.Value, qty));
        }
        return GroupQuantities(quantities);
    }

    private static int? ReadPositiveInt(JsonElement row, string property)
        => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var number) && number > 0 ? number : null;

    private static JsonElement ReadSuccessfulResult(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("succeeded", out var succeeded) || succeeded.ValueKind != JsonValueKind.True ||
            !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
            throw new ErpRequestFailedException("ERP اطلاعات رسید یا حواله را به‌صورت کامل برنگرداند.");
        return result;
    }

    private static bool IsAcceptedReceipt(JsonElement receipt)
        => ReadPositiveInt(receipt, "status") == 2 ||
           (receipt.TryGetProperty("statusName", out var status) && status.ValueKind == JsonValueKind.String &&
            status.GetString() is "تأیید شده" or "تایید شده");

    private static string? ReadDraftWriteResponse(string response, int issuanceId)
    {
        try
        {
            using var document = JsonDocument.Parse(response);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("succeeded", out var succeeded))
            {
                if (succeeded.ValueKind == JsonValueKind.True) return null;
                if (succeeded.ValueKind == JsonValueKind.False)
                    return ExtractErpErrorMessage(response) ?? "ERP درخواست رسید را رد کرد.";
            }
        }
        catch (JsonException ex)
        {
            throw new ErpWriteOutcomeUnknownException(ReceiveWriteUnknownMessage, ex);
        }
        throw new ErpWriteOutcomeUnknownException(ReceiveWriteUnknownMessage,
            new JsonException($"ERP write response was incomplete for transfer {issuanceId}."));
    }

    private static ReceiveTransferResultDto ReceiptSuccess(string? referenceNo) => new()
    {
        Success = true,
        Message = "رسید با موفقیت ثبت و تأیید شد.",
        ReceiptReferenceNo = referenceNo
    };

    private static string Limit(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];

    private static ReceiptDraftException InvalidDraftItems() => new(400, "invalid_draft_items",
        "اقلام و واحدها باید با حواله یکسان باشند، مقدارها منفی نباشند و دست‌کم یک مقدار تغییر کند.");

    private static ReceiptDraftException ReceiptDraftPending() => new(409, "receipt_draft_pending",
        "این حواله پیش‌نویس دارد. تأیید آن از بخش پیش‌نویس‌های رسید انجام می‌شود.");
}

public sealed class ReceiptDraftException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
