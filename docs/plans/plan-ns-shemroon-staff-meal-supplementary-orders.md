---
title: 'NS Shemroon staff meal calendar — supplementary orders (several draft issuances per branch per day)'
type: 'feature'
ticket: ''
baseline_revision: 'NO_VCS'
created: '2026-11-07'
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

**Problem:** In «سفارش غذای پرسنلی», once a branch has ordered for a day, that day is locked, so the branch cannot order more for the same day.

**Approach:** Allow **supplementary orders** («سفارش تکمیلی»). After a branch's first order for a day has been issued, the branch can place further orders for the same day, as long as the day is still orderable (today or future, within the order horizon, with a menu).
- Each supplementary order creates **its own new draft transfer issuance**: same source warehouse (`StaffMealFacilityId`), same branch destination, purpose 7, and the day's date.
- The day shows **all** of that branch's orders, each with its issuance number, status and quantities.
- The admin's per-day view lists every order and issuance per branch.
- **Ordered-branch count:** distinct branches with at least one issued order. Total issuances are shown too.

User decision 2026-11-07: option الف (supplementary orders). Editing an existing order in ERP (option ب) is deferred until the ERP team confirms an edit or cancel API.

## Boundaries & Constraints

**Always:**
- **Additive schema:** add `StaffMealOrder.Seq` (int, not null, default 1) in a new Branch migration. Replace the unique index (FacilityId, Date) with a unique index (FacilityId, Date, Seq). Existing rows become Seq 1. No renames.
- **Duplicate-issuance safety is kept per order:**
  - Under the existing per-(facility, date) lock, refuse a new order while any order of that branch-day is Pending or Unknown (stale Pending after 15 minutes counts as Unknown). The message tells the user to wait, or to ask the admin to resolve it.
  - Then insert Pending with Seq = max+1. The unique index catches races.
  - The POST, release-on-refusal, Unknown on timeout/5xx/408/409, and sent_not_saved behaviour are unchanged.
- **Unchanged:**
  - admin resolve (issued/release) works per order id;
  - all existing validations (past day, no menu, qty and date bounds, not_in_menu, roles).
- Reply in Persian.

**Never:**
- Editing or cancelling an existing ERP issuance.
- Merging quantities into an earlier order.
- Changing the source warehouse logic.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| First order | No order for the branch-day | As today: Seq 1, one POST | — |
| Supplementary | One Issued order exists | New order Seq 2, a second POST with its own ref; the day lists both | — |
| Blocked by unresolved | An order of that day is Pending/Unknown | 409, «سفارش قبلی این روز هنوز نامشخص است…»; no POST | Toast |
| ERP refuses supplementary | ERP error | The Seq 2 row is released; Seq 1 untouched; retry allowed | Toast |
| Past day | Branch already has orders on a past day | View only; no supplementary order | — |
| Admin view | Branches A (2 orders) and B (1 order) | Ordered branches = 2, issuances = 3; each listed with its ref | — |
| Resolve | Admin releases an Unknown Seq 2 | Only that row is deleted; the branch can order again | — |
| Existing data | Rows from before the migration | Seq = 1; behaviour identical | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Modules/Branch/Domain/Entities/StaffMeal.cs` (StaffMealOrder): add `Seq`.
- `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs`: change the unique index to (FacilityId, Date, Seq).
- `Migrations/Branch/`: new migration `StaffMealOrderSeq`. The latest are `*_StaffMealCalendar` and anything the repeat-week build added (that build adds no migration).
- `Modules/Branch/Application/Services/StaffMealService.cs`:
  - `OrderAsync`: existing-order check → "any unresolved?" check; Seq assignment; the keyed lock.
  - `ExistingOrderError`, `GetWeekAsync` (myOrder → myOrders list; admin counts), `ResolveOrderAsync` (per id, unchanged).
- `Modules/Branch/Application/Common/StaffMealDtos.cs`: day DTO gets `MyOrders` (list) plus `CanOrderMore`. Keep `MyOrder` (latest) for compatibility with the existing page. Admin `IssuedOrderCount`.
- `wwwroot/branch/staffmeal.html`:
  - Branch day card: list the orders (ref, status, quantities) and a «سفارش تکمیلی» button when `canOrderMore`.
  - Admin: list per branch with all refs.
- Tests: `Tests/PricingEngineTests/StaffMealTests.cs`. Update the tests that asserted "locked after first order" (`AlreadyOrdered_Locked_400WithRef_NoSecondPost`) to the new behaviour, and keep their duplicate-safety intent: no POST while unresolved.

## Tasks & Acceptance

**Execution:**
- [ ] Entity, DbContext and migration `StaffMealOrderSeq` -- Add the Seq column (default 1) and swap the unique index.
- [ ] `StaffMealService.cs` -- Implement supplementary ordering per the matrix. Expose the list of orders and the counts.
- [ ] DTOs -- Add the fields above.
- [ ] `staffmeal.html` -- Branch order list and «سفارش تکمیلی»; admin per-branch list.
- [ ] Tests -- Cover each matrix row. Adapt the old locked-day test to its new meaning (an unresolved order blocks; an issued one allows a supplementary order).

**Acceptance Criteria:**
- Given a branch with an issued order for tomorrow, when it places a supplementary order, then exactly one more ERP POST is made (same source, destination and date, purpose 7) and the day shows two issuance numbers.

## Implementation Notes

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-07)

**Verdict counts:** high 1, medium 2, low 9, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Retry after lost response, second tab or stale view becomes a real second issuance (old per-day guard removed) | high | patch | `OrderAsync` accepts any request once an earlier order is Issued; add KnownOrderCount → 409 stale_view |
| 2 | Unique-violation re-read with no unresolved row returns in_progress | medium | patch | stale_view |
| 3 | Single message for first-order unresolved vs supplementary | medium | patch | Restore the original messages when no Issued order exists |
| 4 | Dead already_ordered code | low | patch | Remove |
| 5 | Resolve-issued message claims a supplementary order is possible | low | patch | Neutral wording |
| 6 | UI ignores CanOrder/CanOrderMore and recomputes status | low | patch | Use server flags |
| 7 | Dialog lacks issued totals per dish | low | patch | Show totals |
| 8 | Migration Down fails with Seq>1 rows | low | patch | Fail early with a clear SQL error |
| 9 | ExistingRows test passes Seq explicitly; missing priority and boundary tests | low | patch | Tests |
| 10 | DEPLOY.md lacks the migration | low | patch | Docs |
| 11 | Migration not run in tests | low | defer | Snapshot verified by hand (Seq + index (FacilityId, Date, Seq) present); check at the handoff schema.sql run |
| 12 | Stale cached staffmeal.html | low | reject | Server returns new fields compatibly (`MyOrder` kept); the next load picks up the page |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild52\'` -- expected: all pass, 1 known skip (rerun once if the known-flaky `HifoModel2Tests.Start_SameKeyReusesRunningJob...` fails)

**Manual checks:**
- Preview as Tajrish-Branch and admin: the day UI lists the orders and the «سفارش تکمیلی» button appears.
- Do NOT submit to the real ERP; the POST is covered by fake-ERP tests.
