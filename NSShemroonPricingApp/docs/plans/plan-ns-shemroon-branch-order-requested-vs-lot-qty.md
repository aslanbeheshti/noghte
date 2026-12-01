---
title: 'NS Shemroon branch order page — «مقدار سفارش شعبه» (requested) and «مقدار سفارش» (lot-rounded) columns'
type: 'feature'
ticket: ''
baseline_revision: '2be27a667097d45a1fd7668d5731404186e1cf90'
created: '2026-11-10'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** On the branch «سفارش‌گذاری» page, a typed quantity is rounded up to the lot multiple in place. The branch loses what it actually asked for, and the rounding is easy to miss.

**Approach:** The order table gets two columns.
- **«مقدار سفارش شعبه»** is the editable input where the branch types any quantity it wants, for example 7.
- **«مقدار سفارش»** is read-only and shows that quantity rounded up to the item's lot size, for example 10 with lot 5. For items without a lot it equals the requested quantity.

**The final order is issued on the rounded quantity:**
- Saved order lines, approve, send and the ERP transfer all use the rounded «مقدار سفارش».
- The branch's requested quantity is stored as well, as an additive nullable `RequestedQty` on the order line. It shows again when a draft is reopened and in order history.

User request, 2026-11-10: «یک ستون اضافه شود مقدار سفارش شعبه، ستون بعدی هم مقدار سفارش گرد شده براساس لات سایز باشد، و سفارش نهایی براساس مقدار گرد شده صادر شود». The user did not answer whether to store the requested quantity, so the recommended default, storing it, was adopted.

## Boundaries & Constraints

**Always:**
- **Additive only:** a new nullable column `branch.BranchOrderLines.RequestedQty` (decimal(18,3)) through a new Branch migration; an optional `requestedQty` per line in the save request and in the line DTO. No renames.
- **Server:**
  - The saved `Qty` must stay a lot multiple; the existing `not_lot_multiple` check is unchanged.
  - When `requestedQty` is sent, the server checks that `Qty == RoundUp(requestedQty, lot)`. Otherwise it returns 400 with the expected value, so the client cannot send a mismatch.
  - When `requestedQty` is omitted (old clients), `RequestedQty = Qty`.
  - Lines whose requested quantity is 0 are not saved, as today.
- **Both order sources:** list and central orders.
- **Order history:** the order history and the order view show both quantities.
- Persian UI; works at phone width.

**Never:**
- Changing lot-size rules, staff meals or the ERP issuance body. The issuance uses the line `Qty`, exactly as today.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Lot item | Requested 7, lot 5 | «مقدار سفارش» shows 10; saved Qty 10, RequestedQty 7; the transfer gets 10 | — |
| Exact multiple | Requested 10, lot 5 | Both 10 | — |
| No lot | Requested 7 | Both 7 | — |
| Reopen draft | Saved 7→10 | The input shows 7 and the rounded column shows 10 | — |
| Old client | Qty only | RequestedQty = Qty | — |
| Mismatch via API | requested 7, qty 15, lot 5 | 400 `qty_mismatch` (expected 10) | — |
| Zero | Requested 0 | Line not saved | — |
| Lot changes after the draft | Lot becomes 6; draft has 7→10 | The page recomputes to 12 on load; saving stores 12. An untouched old draft is still refused at approve by the existing rule | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Modules/Branch/Domain/Entities/BranchOrder.cs` (`BranchOrderLine`), `BranchDbContext.cs`, `Migrations/Branch/`: the latest migration is `*_ItemLotSizes`.
- `Modules/Branch/Application/Common/BranchOrderDtos.cs`: `SaveBranchOrderLineRequest` and `BranchOrderLineDto`.
- `Modules/Branch/Application/Services/BranchOrderService.cs`: `SaveDraftAsync` (line building, the lot check through `ItemLotSizeRules`) and `ToDto`.
- `Modules/Branch/Application/Services/ItemLotSizeRules.cs`: `RoundUp` and `IsMultiple`, exact thousandths. Reuse them.
- `wwwroot/branch/order.html`:
  - qty input rendering (`renderItems`), `lotRoundUp`, `onQtyCommit`, `roundAllToLots`, the save payload, `openOrder`/history rendering;
  - «تکرار سفارش»;
  - `applyLotRejection`.
  - Replace the in-place rounding with the second read-only column.
- Tests: `Tests/PricingEngineTests/ItemLotSizeTests.cs`, `BranchOrderTests.cs`, `BranchCentralOrderTests.cs`.

## Tasks & Acceptance

**Execution:**
- [x] Entity, DbContext and migration `BranchOrderLineRequestedQty`.
- [x] DTOs and `SaveDraftAsync`: accept and store `RequestedQty`, validate it against `Qty`, return it in the line DTO.
- [x] `order.html`: two columns, live recompute, both quantities sent, history and view show both; «تکرار سفارش» copies the requested quantities.
- [x] Tests: cover every matrix row.

**Acceptance Criteria:**
- Given lot 5 on item X, when the branch types 7 and saves, then the line has Qty 10 and RequestedQty 7, the page shows 7 | 10, and send issues 10.

## Implementation Notes

- Migration `20261110100307_BranchOrderLineRequestedQty` (nullable `decimal(18,3)`), generated with `--configuration Release` because the running app locks `bin/Debug`; generated files converted to LF to match the repo. Applied to the local dev DB.
- Server: `SaveBranchOrderLineRequest.RequestedQty` (nullable), `BranchOrderLineDto.RequestedQty` (non-null; legacy NULL rows fall back to `Qty`), new `QtyMismatchDto` returned as `items` in the 400 `qty_mismatch` body. The mismatch check runs before the existing lot check, over every line that sends `requestedQty` (also Qty 0 with requested > 0). Without a lot, `Qty` must equal `requestedQty`. Negative `requestedQty` → `negative_qty`.
- UI: `S.qty` now holds the requested quantity; `finalQty(id)` computes the rounded one (locked orders show the saved `Qty` instead of re-rounding with today's lot). In-place rounding (`roundAllToLots`, `onQtyCommit`, the change listener) removed. Reopening a draft whose rounded value no longer matches the saved `Qty` (lot changed) marks it dirty with a notice. `qty_mismatch`/`not_lot_multiple` responses write the fresh lot into all lot maps and reload lots.
- Review fixes (2026-11-10):
  - Approve and send also refuse with 400 `qty_mismatch` when a line has `RequestedQty` and `Qty ≠ RoundUp(RequestedQty, current lot)`. The existing `not_lot_multiple` check runs first. This covers a lot change that still divides `Qty` (5→2 on 7→10).
  - An old cached page that sends only `qty` keeps the stored `RequestedQty` when the line's `Qty` is unchanged.
  - Qty and RequestedQty are rounded with `MidpointRounding.AwayFromZero`, matching `ItemLotSizeRules` and the page.
  - `qty`/`requestedQty` above `ItemLotSizeRules.MaxLotSize` → 400 `qty_too_large` before any arithmetic. All-zero lines skip the mismatch check.
  - Lots are loaded once per save/approve/send and reused for both checks.
  - Page:
    - `lotFor` prefers the open order's `lotSizes` for its own lines.
    - On `qty_mismatch`, the page uses the server's `expectedQty` for a line when its recomputed value still differs.
    - Per-cell `aria-live` was replaced by one polite status region, announced on change.
    - «تکرار سفارش» reports how many rows' «مقدار سفارش» differ from the source order.
    - The admin read-only draft view warns when a saved `Qty` no longer matches the current lot.
  - DEPLOY.md has an upgrade section: migration, `COL_LENGTH` check, JSON fields, and the error shapes.
- Order history list itself only shows line counts; both quantities appear when an order is opened from history. The Excel export (`BranchOrderExcel`) is unchanged and still prints only the final `Qty`.

## Plan Change Log

## Review Triage Log

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild68\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Preview as Tajrish-Branch with a test lot:
  - type 7 and see 10 in the next column;
  - save a draft, reopen it and see 7 | 10.
- Do NOT press «ارسال».
- Remove the test lot and the test draft afterwards.
