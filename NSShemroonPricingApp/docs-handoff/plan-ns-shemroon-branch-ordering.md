---
title: 'سفارش‌گذاری شعبه (branch ordering → draft transfer issuance)'
type: 'feature'
ticket: ''
created: '2026-10-21'
status: 'built'
baseline_revision: 'NO_VCS'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Branches have no simple way to order goods from the central warehouse. Today orders happen outside the app, and ERP transfer issuances are made by hand.

**Approach:** Add a new branch-module page «سفارش‌گذاری».
- Each branch has its own item list. It is seeded once from the branch's ERP warehouse items. After that, only a SuperAdmin adjusts it, from the central warehouse's (1044) active items.
- The branch user enters quantities (10 items per page) and one required date, then saves the order as ثبت موقت.
- The **branch user** then approves it (تأیید) and sends it (ارسال به ERP) themselves, with their own ERP account (as in MRP). Sending creates one draft transfer issuance (purpose 7) from 1044 to that branch, reusing the MRP issuance write path. The SuperAdmin does not approve or send; they only view orders and adjust item lists. (Human change, 2026-10-21.)
- Once sent, the order is locked and shows the ERP reference.

## Boundaries & Constraints

**Always:**
- Additive only: new tables in schema `branch`, new files, new routes, and one new nav item.
- Every ERP write goes through the existing guards:
  - refuse when the central warehouse is unset or equals the destination;
  - map timeout/5xx to `ErpWriteOutcomeUnknownException` (504 `erp_write_unknown`, order not marked sent);
  - surface an ERP refusal as a Persian error.
- Only lines with qty > 0 are sent.
- Sending is idempotent per order: once it has a reference, a second send is refused.
- The branch user sees and edits only their own facility (`FacilityScope`). The SuperAdmin picks the facility.
- Persian RTL Davur UI, ریال is not needed (quantities only), Jalali date input.

**Never:**
- Rename or remove existing columns, tables, files, URLs or JSON fields.
- Change MRP behaviour.
- Write to the real ERP in tests or development.
- Let a SuperAdmin approve, return or send an order; only a branch user of that facility does.
- Allow edits after approval, except the branch user's own «برگشت به پیش‌نویس» before sending.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| First open | Branch with no saved list | List seeded from `inventory-items?FacilityId=<branch>` and saved | ERP read fails → 502 `erp_unavailable`, nothing saved |
| Save draft | Qtys plus a date | Order in Draft (ثبت موقت), editable by the branch | Negative qty or missing date → 400 |
| Approve | Branch user on own Draft order | Status Approved; lines are locked | Not Draft → 400; SuperAdmin → 403 |
| Send | Branch user on own Approved order | One POST `issuances` (1044 → branch, purpose 7, the order date) with the user's own ERP account; status Sent plus the ref | All qty 0 → 400, no POST; no ERP account → 400 `no_erp_credentials`; SuperAdmin → 403 |
| Send timeout/5xx | The ERP POST times out | 504 `erp_write_unknown`; status stays Approved | Message: check ERP before retrying |
| Send refused | ERP `succeeded=false` | 400 with the ERP message; status stays Approved | — |
| Resend | Order already Sent | Refused, ref shown | No POST |
| Adjust list | SuperAdmin adds or removes items | The branch list is updated; existing orders are untouched | Item not in central active items → 400 |

</frozen-after-approval>

## Code Map

- `Modules/Branch/Application/Services/MrpService.cs:279` -- `CreateDraftIssuanceAsync` (private static; reads ItemId, UnitId and qty; purpose 7; `ExtractErpErrorMessage` L318, `ExtractReferenceNo` L342). Extract it into a shared internal helper that takes `(ItemId, UnitId, Qty)` tuples; MRP maps its items into it with no behaviour change.
- `Modules/Branch/Application/Services/RequirementCalculationService.cs:402-446` -- `ErpRequestFailedException`, `ErpWriteOutcomeUnknownException`, `IssuanceGuards` (reuse as is).
- `Modules/Branch/Controllers/MrpController.cs:93-146` -- the 504/502 mapping helpers `ErpWriteUnknown`, `ErpFailure` and `Precondition` (internal static; reuse).
- `Modules/Branch/Application/Services/BranchInventoryReader.cs:21` -- `ReadAllAsync(erp, facilityId)` gives the seed (ItemId, ItemName, UnitId, UnitTitle, OnHandQty). `MrpPreconditions.IsErpReadFailure` L101.
- `Modules/Branch/Application/Services/BomExplosionService.cs:175` -- the central active-items read (`facilities/{1044}/active-items`, ids only). Add a new reader in BranchInventoryReader that also returns title and unit. Verify the active-items fields against the existing ERP samples or DTOs; if unit is missing, use `inventory-items?FacilityId=1044` for title and unit.
- `Modules/Branch/Application/Services/FacilityErpCredentialResolver.cs:27` -- the ERP credentials for a SuperAdmin acting on a branch (the send uses the destination branch's profile credentials).
- `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs:18-35,123-142` -- the DbSet and fluent pattern; `Migrations/Branch/` -- new migration.
- `Modules/Branch/Infrastructure/Auth/*` -- `[BranchAuthorize]`, `[BranchAuthorize(BranchRoles.SuperAdmin)]` at method level, `[FacilityScope]` (arg `facilityId`), `BranchCurrentUser.Get`.
- `Modules/Branch/BranchModule.cs:63-81` -- service registration.
- `wwwroot/shared/js/shell.js:13-31` -- `BRANCH_NAV`; `wwwroot/branch/mrp.html` -- the page model; `branch/admin-shortage.html:279-381` -- the 10-per-page pager pattern; `JalaliDate.initJalaliDateInput`.
- Tests: `IssuanceWriteSafetyTests.cs` (`ScriptedWriteErp`, `FacilityIdsGlobalStateCollection`), `MrpReworkTests.cs` (`PagedErp`, `RecordingWriteErp`), `EndpointTableTests.cs:166` (requires BranchAuthorize, and FacilityScope on facility inputs).

## Tasks & Acceptance

**Execution:**
- [ ] `Modules/Branch/Domain/Entities/BranchOrder.cs` -- new entities:
  - `BranchOrderItemListEntry` (FacilityId, ItemId, ItemName, UnitId, UnitTitle, AddedAt/By; unique on FacilityId+ItemId);
  - `BranchOrder` (Id, FacilityId, RequiredDate, Status Draft/Approved/Sent, ErpReferenceNo, CreatedBy/At, ApprovedBy/At, SentBy/At);
  - `BranchOrderLine` (ItemId, ItemName, UnitId, UnitTitle, Qty decimal(18,3)).
- [ ] `BranchDbContext.cs` plus a migration `BranchOrdering` (`dotnet ef migrations add BranchOrdering -c BranchDbContext -o Migrations/Branch --configuration Release`), additive only.
- [ ] `Modules/Branch/Application/Services/IssuanceWriter.cs` (new) -- move the MRP draft-issuance POST and parsers here as internal static; MrpService calls it. MRP tests must stay green.
- [ ] `Modules/Branch/Application/Services/BranchOrderService.cs` (+ interface, registered in BranchModule) -- get/seed the item list; adjust the list; list orders; create/update a draft; approve; return to draft; send. The send uses the guards, the resolver credentials and IssuanceWriter.
- [ ] `Modules/Branch/Controllers/BranchOrderController.cs` -- `[BranchAuthorize]` at class level. Approve, return, send and list-adjust are SuperAdmin. `[FacilityScope]` on facilityId. Map 502/504 the same way as MRP.
- [ ] `wwwroot/branch/order.html` plus a `BRANCH_NAV` entry «سفارش‌گذاری»:
  - item table paged 10 per page, with search and qty inputs;
  - Jalali required date;
  - buttons ثبت موقت / تأیید / ارسال به ERP / برگشت به پیش‌نویس, shown by role and status;
  - the order history with its status and ERP ref;
  - a SuperAdmin facility picker and an item-list editor (add from central items, remove).
- [ ] `Tests/PricingEngineTests/BranchOrderTests.cs` -- the whole I/O matrix with a fake ERP (zero real calls), endpoint-table compliance, and MRP issuance unchanged.

**Acceptance Criteria:**
- Given a branch user, when they open the page, then they see only their facility's list, and no approve or send buttons appear.
- Given a Sent order, when anyone opens it, then all inputs are read-only and the ERP reference is shown.
- Given the full suite, when it runs, then it is green apart from the existing skip.

## Implementation Notes

## Plan Change Log

- **2026-10-21: human renegotiation, after the build.**
  - **What the user changed:** «ادمین نباید تایید کنه، خود کاربر شعبه هم تایید کنه هم حواله انتقال بزنه».
  - **What was amended:** the frozen intent, the Never rules and the Approve/Send matrix rows.
    - Approve, return-to-draft and send now belong to the branch user of that facility, not the SuperAdmin.
    - Send uses the branch user's own ERP credentials, the same as MRP, instead of `FacilityErpCredentialResolver`.
    - A SuperAdmin can only view orders and adjust item lists.
  - **KEEP:**
    - IssuanceWriter, the guards and the 504/502 mapping;
    - the seed and list rules;
    - all review patches from pass 1: the sent_not_saved ref, the InvariantCulture date, the UnitId>0 seed, the unique-violation-only catch, rounding before filter, and the UI local date and re-render on failure;
    - the send lock and the snapshot lines.

- **2026-10-21: addition (human request), item filters «نوع کالا» and «گروه کالا».**
  - **What the user asked:** «تو قسمت جستجوی کالا، فیلتر نوع (کالای خام، واسط و...) و فیلتر گروه کالا بزار، از لیست ERP ببین».
  - **What was added (additive only):**
    - Nullable columns on `BranchOrderItemListEntry`: `CategoryId`, `CategoryTitle` (200), `ProductType`, `ProductTypeTitle` (100), plus `MetaFetchedAt` (the "filled once" marker). Migration `BranchOrderItemMeta`, applied to the local DB.
    - Category comes from `inventory-items` rows (`categoryId`/`categoryTitle`). Type comes from the row's own `productType`/`productTypeTitle` if ERP sends them; otherwise from `product-feature-applicabilities?ProductType=1|2|3` (new `BranchItemTypeLookup`, cached 30 min in IMemoryCache, 5 min if incomplete; an id seen under two codes stays untyped). Default labels: 1 «کالای خام», 2 «واسط / نیمه‌آماده», 3 «محصول نهایی», other «سایر (کد n)».
    - Filled on seed, on admin add (central items carry the meta too) and by a one-time backfill in `GetItemListAsync` for active entries with no `MetaFetchedAt` (branch inventory, then central inventory only for items missing there). Any meta failure is logged and the list is still returned.
    - `BranchOrderItemDto` gained the four fields (additive JSON). `order.html`: «همه‌ی نوع‌ها» / «همه‌ی گروه‌ها» selects on the item table and on the central «افزودن کالا» list, built from the loaded items, combined with the text search, page reset on change, type/category chips, and the mobile card layout kept.
  - **KEEP:** unchanged (the seed's UnitId>0 and 502-on-read-failure, the unique-violation-only catch, the approve/send rule for branch users only).
  - **Unverified against the real ERP:** whether `inventory-items`/`active-items` rows include `productType`; whether the `ProductType` filter on `product-feature-applicabilities` works for codes 1 and 3 (only 2 is used elsewhere); the type code mapping (pricing defaults 1/2/3).

- **2026-10-21: addition (human request), ordering-page usability. No ERP calls.**
  - **Pins («ستاره‌دار / اولویت نمایش»):**
    - New columns on `BranchOrderItemListEntry`: `IsPinned` (bit, default 0) and `PinOrder` (int?). Migration `BranchOrderItemPins`, applied to the local DB.
    - New endpoint `POST items/pins` with `{ facilityId, pinnedItemIds }`. It takes the full ordered list, pins exactly those items and unpins the rest of the facility.
    - Pins are per facility. Only a branch user of that facility can change them: a SuperAdmin gets 403, and another facility gets 403 (service check plus FacilityScope on the body). An item id outside the active list returns 400 `not_in_list`.
    - `BranchOrderItemDto` gains `isPinned` and `pinOrder`. The list DTO puts pinned items first, in the user's order, then the existing name order.
    - Admin remove also unpins the item.
    - UI: ☆/★ per row, plus ▲/▼ on pinned rows. Saves are debounced by 500ms, and the page reverts if the save fails.
  - **«تکرار سفارش قبلی»:** client-side, using `GET orders`. It works on a new unsaved order and fills from the facility's most recent order (any status). Only items still in the active list are filled, and a notice gives the filled and skipped counts.
  - **Toggles:** «فقط ستاره‌دارها» and «فقط کالاهای انتخاب‌شده». The second one drives the existing `flt` select, which is now hidden but kept. Both combine with search and the type/category filters, and both reset paging.
  - **Keyboard:** Enter goes to the next qty input. On the last row of a page it moves to the next page. Shift+Enter goes back, including to the previous page. Enter never saves.
  - **Label change:** the default label for type code 2 is now «کالای واسط» (the ERP's own wording). This changes display text only.
  - **KEEP:** unchanged.

## Review Triage Log

**Pass 1 (2026-10-21)**

- **Lenses:** blind-hunter, edge-case-hunter, verification-gap, intent-alignment.
- **Verdicts:** high 0 · medium 4 · low 12 · false 3 · maybe-false 3.
- **Routes:** patch 7 · defer 4 · rejected the rest.

| # | Lens | Finding | Verdict | Route | Evidence / action |
|---|---|---|---|---|---|
| 1 | blind | The migration has no Designer partial and no snapshot update | false | reject | The review diff excluded generated files on purpose. `20261021125134_BranchOrdering.Designer.cs` exists and the snapshot is updated (diff stat); `has-pending-model-changes` reports no changes. |
| 2 | blind/edge | Resend after `erp_write_unknown` can duplicate the issuance | medium | reject | The frozen matrix says status stays Approved with "check ERP before retrying"; this is intended and matches MRP. |
| 3 | blind/edge/vgap | The ERP POST succeeds, then the local `SaveChangesAsync` fails: the ref is lost and a resend duplicates | medium | patch | `BranchOrderService.SendAsync`. Catch the save failure, keep the ref and return it in a clear error so the admin doesn't resend blindly. |
| 4 | blind/edge | No rowversion: a branch save or ReturnToDraft can interleave with approve or send | low | reject | The window is milliseconds, or the length of the POST plus a deliberate admin action. A fix needs a rowversion and a migration. Unlikely in everyday use. |
| 5 | blind | The send lock has no timeout | false | reject | The ERP HttpClient times out (60s), so the lock is always released in `finally`. |
| 6 | blind | `IssuanceWriter.DateString` depends on the server culture (fa-IR would give a Jalali year) | low | patch | New helper. Add `CultureInfo.InvariantCulture`. |
| 7 | blind/edge | The seed stores inventory rows with `UnitId == 0`; the ERP then refuses at send | medium | patch | `GetItemListAsync`. Seed only `UnitId > 0`, the same as `ReadActiveItemsAsync`. |
| 8 | blind | `Trim(null)` NRE on an ERP null name | false | reject | `BranchInventoryReader.Str` returns `""` for missing or null (L157-158). |
| 9 | blind/edge/vgap | The seed `catch (DbUpdateException)` swallows every DB error | medium | patch | Filter with `SafetyStockBulkSaver.IsUniqueViolation(ex)` and rethrow otherwise. Add a test for the race path (vgap). |
| 10 | blind/edge | An empty branch inventory is re-read on every open; adjusting before the first open skips the seed | low | reject | The plan documents this as acceptable. The page always loads the items first. |
| 11 | blind/edge | The UI default date uses the UTC date (yesterday between 00:00 and 03:30 Tehran) | low | patch | `order.html`: build the date from local date parts. |
| 12 | blind | Past dates are accepted; an empty order can be approved | low | reject | The intent doesn't constrain this; send refuses an empty order. |
| 13 | blind | Ghost qty after the list changes with an unsaved order open | low | reject | Needs a concurrent admin list edit plus an unsaved order on the same screen; the fix isn't a direct correction. |
| 14 | blind/edge | A failed adjust leaves the button disabled | low | patch | `order.html`: re-render on failure. |
| 15 | blind | Order history isn't paged on the server | low | reject | Volume is small (one branch's orders); revisit if it grows. |
| 16 | blind/intent | Reading central 1044 items and posting with the branch's ERP account may be refused by ERP permissions | maybe-false (high if true) | defer | Settled by one real-ERP read of `facilities/1044/active-items` and one approved test send with a branch account. Same open question as the multi-facility memory. |
| 17 | blind | No audit of who removed a list item | low | reject | Not required by the intent. |
| 18 | vgap | No test for saving a draft that holds an item since removed from the list | gap | patch | Add a test (remove item 5, save the draft again, keep the snapshot name and unit). |
| 19 | vgap | No test for the concurrent send lock | gap | defer | As filed: needs a held-open fake POST and two contexts; single-instance only. |
| 20 | edge | ERP 500/501 during the POST maps to 502 `erp_unavailable` | low | reject | Same rule as MRP (only 502/503/504 count as unknown), decided earlier in this project. |
| 21 | edge | `succeeded=false` without `error.message` is treated as success (raw JSON stored as the ref) | maybe-false (medium) | defer | The parser was moved verbatim from MRP. Settled by checking the real ERP's refusal shape. |
| 22 | edge | A non-Int32 numeric id or unit throws FormatException | maybe-false (low) | reject | ERP ids are ints in every captured sample. |
| 23 | edge | A qty between 0 and 0.0005 rounds to 0 but is stored | low | patch | `SaveDraftAsync`: round before the `> 0` filter (direct correction). |
| 24 | edge | Qty overflow of decimal(18,3); a null line element | low | reject | Unreachable from the UI. |
| 25 | edge | Facility switch race in the UI; a branch user's facility missing from Facility.All; concurrent adjust 500 | low | reject | Unlikely in everyday use; each fix adds guards. |
| 26 | intent | Tests sit at the service seam; the page and the real ERP are unexercised | — | note | Covered by the manual browser check and finding 16. ReturnToDraft is allowed by the frozen Never clause. |

## Design Notes

**Send credentials:** the SuperAdmin profile has no ERP credentials, so the send resolves the destination branch's ERP credentials via `FacilityErpCredentialResolver`, the same way other admin-on-branch flows do. If the branch has none, the send fails with 400 `no_erp_credentials` and the message «برای این شعبه حساب ERP تعریف نشده است».

**Order lines:** they snapshot ItemName and Unit, so later list edits don't change past orders.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild32\` -- expected: all pass (550 before plus the new ones), 1 existing skip.
- `dotnet ef migrations has-pending-model-changes -c BranchDbContext --configuration Release` -- expected: no pending changes.

**Manual checks:**
- Open the new page in the browser as a branch user and as admin. Check the paging, the role-based buttons and the status flow, with the ERP send verified only against the fake in tests.
