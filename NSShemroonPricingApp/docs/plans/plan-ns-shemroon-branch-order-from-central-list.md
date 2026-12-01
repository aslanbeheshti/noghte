---
title: 'NS Shemroon branch app — first-time orders from the central warehouse list (separate order)'
type: 'feature'
ticket: ''
baseline_revision: 'NO_VCS'
created: '2026-11-04'
status: 'built'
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

**Problem:** In the branch app's «سفارش‌گذاری», a branch can only order items in its own stored order list. That list is seeded once from the branch warehouse, and only the super-admin can extend it. A new item that has never been in the branch warehouse is invisible, so the branch cannot order it for the first time.

**Approach:** Add a separate section «سفارش از انبار مرکزی» to the branch order page.
- **What it lists:** all active items of the central warehouse (the same source the super-admin «افزودن از انبار مرکزی» uses), excluding items already in the branch's active list, with search and the type/category filters.
- **The order:** the branch user enters quantities and saves a **separate order**, marked as a central-list order. It goes through the same draft → approve → send flow and becomes its own ERP transfer issuance (central → branch, purpose 7).
- **After send:** when that order is sent successfully, its items are **added automatically to the branch's main order list**. From then on they are ordered normally.
- **Admin:** no admin action is needed.

User decisions, 2026-11-04:
- Separate order (not mixed into the normal order).
- After the first order, the item joins the main list.
- Show all active central items, without a stock filter.
- Admin does not add the items; the branch does.

## Boundaries & Constraints

**Always:**
- **Additive only (memory feedback-no-breaking-renames):**
  - new nullable/defaulted column(s) via a new Branch migration (in schema.sql);
  - new endpoints and new UI;
  - existing endpoints, DTO fields and order behaviour stay unchanged for normal orders.
- **Who can use it:** branch users of that facility (`EnsureBranchUserOf`), plus the super-admin acting for a facility, like the existing order endpoints. The ERP read uses the same credentials path as `ReadCentralItemsAsync`.
- **Line validation:** lines must be active central items at save time. Name and unit are a snapshot from the central item, like normal lines.
- **Sending:**
  - Same `SendAsync` and `IssuanceWriter` as today.
  - ERP errors surface as today («erp_refused»/504).
  - The list add happens only after a successful send, and is idempotent: an existing entry is reactivated or skipped, never duplicated.
- Reply in Persian.

**Never:**
- Changing the super-admin list editor, normal-order validation, or the seeding logic.
- Showing central stock quantities.
- Writing to ERP anywhere except the existing send path.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Happy path | Item X active in central, not in the branch list | X appears in «سفارش از انبار مرکزی»; a separate order is saved, approved and sent; one issuance; X is added to the main list | — |
| Item already in list | Item Y in the branch active list | Y is not shown in the central section | — |
| Previously removed entry | X has an inactive list entry | X is shown in the central section; after send the entry is reactivated (not duplicated) | — |
| Not central-active at save | Item became inactive in central | 400 «not_in_central» with the item ids; nothing saved | Toast |
| ERP refuses send | ERP rejects the issuance | Order stays approved/unsent; X is NOT added to the list; ERP message shown | As today |
| Normal order unchanged | Normal order with a central-only item id | 400 «not_in_list», as today | — |
| Other branch | User of branch A acts on branch B | 403/404, as today | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Modules/Branch/Application/Services/BranchOrderService.cs`:
  - `GetItemListAsync` (:78), `GetCentralItemsAsync` (:225, super-admin only via `EnsureSuperAdmin` :524), `AdjustItemListAsync` (:243, adds from central with a «not_in_central» check :254-261, meta handling), `SaveDraftAsync` (:355-412, validates against the active list → «not_in_list»).
  - `ApproveAsync` (:414), `SendAsync` (:442-512), `ReadCentralItemsAsync` (:579-585, central active-items via `BranchInventoryReader.ReadActiveItemsWithMetaAsync`), `ErpClientForFacilityAsync` (:564-576), `BuildListDtoAsync` (:587-609), `ToDto`.
- `Modules/Branch/Application/Services/BranchInventoryReader.cs:79-168`: central active items with name, unit and meta.
- `Modules/Branch/Application/Services/IssuanceWriter.cs:20-57`: the send POST. Unchanged.
- `Modules/Branch/Domain/Entities/BranchOrder.cs`: `BranchOrder` (:65) and `BranchOrderLine` (:99). Add `Source` (string, default "list"; "central" for the new order type). `BranchOrderItemListEntry` gets reactivated or added on send.
- `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs:195-220`: entity config.
- `Migrations/Branch/` (latest: `20261021153950_BranchOrderItemPins`): add a new migration `BranchOrderSource`, additive with a default value. Regenerate or append the handoff `schema.sql` only at handoff time.
- `Modules/Branch/Controllers/BranchOrderController.cs`: `items` (:48-50), `central-items` (:53-56, super-admin). Add a branch-user endpoint for the central list.
- `wwwroot/branch/order.html`:
  - Order table: `loadItems` :372, `buildRows` :409, `applyView` :456, `renderItems` :476, search `#q` :145/:854.
  - Admin editor: `renderCentral` :827, `#cq`. Reuse its rendering ideas.
  - Order list and status UI.
- Tests: `Tests/PricingEngineTests/BranchOrderTests.cs`, which has the patterns for central items, adjust, send and the fake ERP (:203-297, :458, :569, :842-871).

## Tasks & Acceptance

**Execution:**
- [x] `Modules/Branch/Domain/Entities/BranchOrder.cs` + `BranchDbContext.cs` + new migration `Migrations/Branch/*_BranchOrderSource.cs` -- Add `BranchOrder.Source` (nvarchar(16), not null, default 'list'), with constants `BranchOrderSources.List` / `Central`. Existing rows become 'list'.
- [x] `Modules/Branch/Application/Services/BranchOrderService.cs`:
  - `GetCentralOrderItemsAsync(user, facilityId)` for branch users and the super-admin. It returns central active items not in the facility's active list, with category/type meta, and no stock quantities.
  - `SaveDraftAsync`: when `request.Source == "central"` (a new optional request field; default list), validate lines against central active items instead of the list («not_in_central»), and snapshot name/unit from the central item. Existing lines of the same draft stay, as today. Mixing is impossible because the order's Source is fixed at creation.
  - `SendAsync`: after a successful issuance of a central order, upsert a `BranchOrderItemListEntry` for each line. Reactivate an inactive entry, skip an active one, insert a missing one with meta. Do this in the same unit of work as marking the order sent.
  - `ToDto`: expose `source`.
- [x] `Modules/Branch/Controllers/BranchOrderController.cs` -- Add `GET api/BranchOrder/central-order-items?facilityId=`, with the same auth as `items`. Accept the optional `source` in the save request DTO.
- [x] `wwwroot/branch/order.html` -- Add a tab or section «سفارش از انبار مرکزی».
  - Searchable, filterable item table with qty inputs and a required date.
  - Save, approve and send as a separate order.
  - In the orders list, label these orders «از انبار مرکزی».
  - When opening an existing central order, show the central section with its lines.
  - Hint: «کالاهایی که در فهرست شعبه نیستند؛ بعد از ارسال اولین سفارش، به فهرست اصلی اضافه می‌شوند.»
- [x] `Tests/PricingEngineTests/BranchOrderTests.cs` (or a new `BranchCentralOrderTests.cs`) -- Cover each I/O matrix row, and check that the endpoint table/roles include the new route.

**Acceptance Criteria:**
- Given a branch user and a new central item, when they save, approve and send a central order, then exactly one ERP issuance is posted (central → branch, purpose 7) and the item then appears in `GET items` for that branch.
- Given an existing normal order flow, when the feature ships, then all existing BranchOrderTests pass unchanged.

## Implementation Notes

- 2026-11-04: Migration `20261104145507_BranchOrderSource` generated with dotnet-ef (only adds `branch.BranchOrders.Source nvarchar(16) NOT NULL DEFAULT 'list'`) and applied to the local dev DB. Handoff `schema.sql` NOT regenerated (handoff only on request).
- Send: central meta (category/type) is read best-effort BEFORE the issuance POST; on failure the list entry is inserted without meta (`MetaFetchedAt` null) and `GET items` backfills it. List upsert is saved in the same `SaveChanges` as the Sent status; a unique-index race retries once after reload.
- Editing a draft keeps the order's own Source (request `source` ignored when `OrderId` is set). Central drafts only call ERP when new lines are added.
- UI: mode switch «سفارش از لیست شعبه» / «سفارش از انبار مرکزی» reuses the order table, qty, date, save/approve/send; pins and repeat-order are hidden in central mode.
- Tests: new `Tests/PricingEngineTests/BranchCentralOrderTests.cs` (11 tests).
- Manual: local dev draft order #4 (central, 1 line) left in the dev DB; not sent.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-04)

**Verdict counts:** high 1, medium 3, low 16, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Exception after ERP POST (list/meta read) leaves the order Approved with no ref, so a resend duplicates the issuance | high | patch | `AddCentralLinesToListAsync` reads the DB/ERP after `referenceNo`, and only DbUpdate/InvalidOperation are mapped; do the reads before the POST and route any later failure to sent_not_saved with the ref |
| 2 | Unique-violation retry clears the whole ChangeTracker, overwrites status unchecked, and is untested | medium | patch | Detach only list entries; add a race test |
| 3 | Unseeded facility: central list offers everything, and the first central send blocks the one-time seed forever | medium | patch | `GetItemListAsync` seeds only when there are no rows; ensure the seed runs first |
| 4 | Meta read at send is never verified directly (backfill hides it) | medium | patch | Verification-gap lens, pre-verified; direct DB assertion |
| 5 | ERP meta read on every central send | low | patch | Read only when an entry is needed |
| 6 | Central order for the central-warehouse facility can never be sent | low | patch | Reject at save |
| 7 | Unknown Source silently becomes a list order | low | patch | 400 |
| 8 | `complete` flag ignored (false not_in_central on a partial read) | low | patch | erp_unavailable plus a partial flag |
| 9 | Reactivated entry keeps its old star | low | patch | Clear the pin on reactivation |
| 10 | Super-admin without facilityId falls back to facility 0 | low | patch | Require facilityId |
| 11 | UI: stale load race, aria-busy, star-edit plus open order, qty filter on mode switch, save enabled after a load failure, send text, repeat copying central lines | low | patch | Trivial UI guards |
| 12 | Weak test assertions; missing ERP-down, two-orders and post-POST tests | low | patch | Tests |
| 13 | DEPLOY.md lacks the migration, source field, error and side effect | low | patch | Docs |
| 14 | Migration not run against existing rows | low | defer | Verified at handoff by running schema.sql on the restored backup |
| 15 | Excel export lacks the order type; no filter on Source | low | defer | Nice to have |
| 16 | Central order may include an item already active in the list (exclusion only in GET) | low | reject | Harmless: the list add skips it; the order stays separate |
| 17 | Admin-removed items reappear in the central section and get reactivated | low | reject | Matches the frozen intent ("excluding items already in the branch's active list") |
| 18 | Source mismatch on edit is ignored silently | low | reject | The order's own Source wins by design; the page always opens in the order's mode |
| 19 | "Separate section" built as a mode switch, not a second panel | low | reject | Defensible reading; the same table and filters satisfy the intent |
| 20 | UI surface untested (no JS harness) | low | defer | Manual browser check at verification |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild47\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Preview `ns-shemroon-pricing`, branch module, «سفارش‌گذاری» as a dev branch user. The central section lists items not in the branch list, and a central draft saves with «از انبار مرکزی». Do NOT press «ارسال» against the real ERP (it writes an issuance). Send is verified by tests with the fake ERP.
