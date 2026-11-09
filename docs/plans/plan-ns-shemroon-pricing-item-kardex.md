---
title: 'NS Shemroon Pricing App — item price kardex (per-item pricing trace)'
type: 'feature'
ticket: ''
created: '2026-10-05'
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

**Problem:** Users can see an item's final price, but not how it was reached. They want one page where they pick an item and see the full pricing table: every inflow and outflow, day by day, and how the price was derived.

**Approach:** Add a new view «کاردکس قیمت کالا». The user selects an item (search by name or code) and a Jalali date range; the default is the current Jalali month.
- **Raw items** (priced by the in-app walk at the reference warehouse) get two switchable views, computed on demand from the ERP movements and the purchase-invoice cache. Nothing new is stored.
  - **(a) «ریز اسناد»:** one row per movement, with these columns:
    - date
    - purpose (خرید / انتقال / تولید / انبارگردانی …)
    - ERP reference no
    - in qty and out qty
    - unit cost used and its source (linked invoice / latest purchase / imported fee / first purchase / current average)
    - value in and value out
    - running qty, running value and running moving average
    - any warning, such as a re-base or computed negative stock
  - **(b) «خلاصه‌ی روزانه»:** one row per day, with opening qty and value, total in, total out, closing qty and value, the moving average at day end, and the last purchase price on that day.
  - An opening row shows the balance carried into the range.
- **BOM items** (semi-finished and finished): a day-by-day table from the saved snapshots, with the last-price and average prices and the % change from the previous saved day. Clicking a day opens that day's saved BOM cost tree: ingredients, qty, unit price, line cost and share % of the total.
- Excel export of whatever is shown, with Jalali dates.

## Boundaries & Constraints

**Always:**
- The trace comes from the exact same walk the engine uses (`AppMovingAverage.Walk`), extended to emit steps, so the last row's average always equals the engine's average for the range end date.
- The walk runs from the item's first movement up to the range end. Rows before the range start are folded into the opening row.
- ERP access is read-only and goes through the existing reader and invoice cache. One item per request.
- **Roles:** Admin, Finance and Viewer can view and export. Warehouse cannot.
- **UI:** uses the white, pink and black design system (`css/app.css`, `js/ui.js`): KPI tiles (closing qty, closing average, last price, number of movements), a search picker, chips for switching views, and a sticky table.
- Amounts are in rial in storage. Display and export follow the currency setting (toman = ÷10).
- If the price source setting is `erp`, raw items show a notice that the trace is only available in App mode, and still show their saved daily prices.

**Never:**
- No change to the pricing results or the engine rules; adding the trace output only.
- No ERP writes. No new tables.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Raw item, details | Spinach, current month | One row per movement with source-of-fee and running avg; last row avg = engine avg | — |
| Raw item, daily | Same | One row per day with movement; closing of day N = opening of day N+1 | — |
| Opening row | Range starts mid-history | The first row is the carried balance | — |
| Re-base / negative | Stocktake re-base, or computed Q < 0 | The row is flagged with the warning text | — |
| No movements | Item has no inventory item at the reference warehouse | Empty state with the reason | — |
| BOM item | Semi-finished, range with 3 saved days | 3 rows with both prices and % change; clicking a row shows the tree with shares summing to 100% | Day without a snapshot: not listed |
| ERP down | Fatal ERP error | Persian error toast; the page stays usable | 502 |
| Excel | Either view | Same columns and rows as on screen, Jalali dates | — |
| Role | Warehouse | 403 / nav hidden | — |

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `Application/Pricing/AppMovingAverage.cs`: `Walk` is a pure function. Add an optional step sink or a `WalkTrace` that records, per step: tx, day, in/out qty, cost, cost source, Q and A after the step, avg after the step, and warnings. Keep `Walk`'s result identical (the existing tests must pass unchanged).
- `Application/Pricing/PricingEngine.PriceSources.cs`: `AppPriceSource` builds `AppWalkPrices` (fees from `PurchaseInvoiceIndex`, opening fee, QtyFactor) and finds the inventory item (`UseStock` / `GetInventoryItemIdAsync`). Reuse that wiring for one PFA instead of duplicating it.
- `Application/Pricing/PurchaseInvoiceIndex.cs` and `PricingRunService.cs`: invoice-cache refresh and opening-fee loading for App mode. Reuse them.
- `Controllers/HistoryController.cs` (snapshot item tree `items/{id}`) and `PriceSnapshotItem.DetailJson`: the BOM tree per day.
- `Application/Services/ExcelExportService.cs`: the ClosedXML RTL and Jalali pattern.
- `wwwroot/index.html`, `js/app.js`, `js/ui.js`, `css/app.css`: add a nav item with `data-roles="Admin,Finance,Viewer"` and a view `v-kardex`. Reuse `UI.kpis`, `UI.chipify`, `UI.skeleton`, `UI.emptyRow` and the drawer pattern.
- Item list for the picker: products and PFAs come from `IErpReader` (cached per request) or the latest snapshot's items. Prefer the snapshot items plus central-stock raw PFAs, so the picker works without a full ERP catalogue read.

## Tasks & Acceptance

**Execution:**
- [x] `AppMovingAverage.cs` -- step trace output (cost source enum, running values, per-step warnings) without changing results.
- [x] `Application/Pricing/ItemKardexService.cs` -- the raw-item trace (details, daily summary and opening row) and the BOM-item daily series with trees. Reuses the AppPriceSource wiring.
- [x] `Controllers/KardexController.cs` -- `GET items?q=`, `GET raw/{pfaId}?from&to`, `GET bom/{pfaId}?from&to`, and `GET excel?...`. Roles Admin, Finance and Viewer.
- [x] `ExcelExportService.cs` -- kardex sheets.
- [x] UI -- the «کاردکس قیمت کالا» view: picker, range, view chips, KPIs, tables, the BOM-day drawer with share %, and the Excel button.
- [x] Tests -- one per matrix row, plus "trace final avg == Walk avg == engine avg".

**Acceptance Criteria:**
- Given spinach on the real ERP, when the details view is shown for this month, then each movement row's running avg can be followed by hand, and the final avg equals the pricing page's average for the same date.
- Given a semi-finished item with saved snapshots, when a day is clicked, then the BOM tree lines sum to that day's saved price.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all pass

**Manual checks:**
- Preview on 5274 against the real ERP, read-only: spinach details and daily views, plus one BOM item (only once real snapshots exist; until then, check against the dev snapshots).

## Review Triage Log

### Pass 1 (2026-10-05). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Counts: high 0, medium 5, low 12, maybe-false 1, plus 5 gaps (4 patch, 1 defer). No intent_gap or bad_plan.

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | The BOM tree infers the unit factor from sum/root, so a rial rounding gap is treated as a factor | medium | patch | `BuildTree`. Use a tolerance: snap to 1 unless the ratio is clearly ≠ 1 |
| 2 | Invoice-refresh throttle: an unsynchronised static, and warnings dropped inside the window | medium | patch | `InvoiceIndexAsync` |
| 3 | Excel reads the live date inputs and view, not the loaded data | medium | patch | `#k-xls` handler |
| 4 | Stock-only picker items have no code, so search by code fails | medium | patch | `ItemsAsync` |
| 5 | Nested BOM lines show a sibling share, not a share of the total | medium | patch | Intent says "share % of the total". Compute nested shares against the root total |
| 6 | Report-level warnings and notices are missing from Excel | low | patch | Add a notes block |
| 7 | A partial picker list is cached for the session when stock was unavailable | low | patch | Retry or refresh |
| 8 | ERP timeouts become 500; `Items` action has no try/catch | low | patch | Map to the Persian 502 |
| 9 | LastFeeOnOrBefore conversion warnings are discarded into a growing list | low | patch | Route them to trace warnings |
| 10 | Combobox does not close on blur; silent 60-row cap; Excel button stays enabled when the selection is cleared | low | patch | Direct |
| 11 | Finance role description does not mention the kardex | low | patch | Direct |
| 12 | Kind detection ignores the BOM when the ERP type is neither semi nor final | low | patch | Use hasBom |
| 13 | LastPrice ≤ 0 shown in the KPI | low | patch | Null |
| 14 | View change during load; drawer stays stale after a reload | low | patch | Direct |
| 15 | PricingException in ERP mode mapped to 404 | low | patch | 400 |
| 16 | Grandchild divisor for a child unit factor ≠ 1 | low | reject | All real factors are 1 today |
| 17 | AvgAfter is null while the next exit is costed at a/q (unvalued mix) | maybe-false | reject | Documented walk semantics. The row warning explains it |
| 18 | Gaps: trace branches (None / FirstPurchase / OpeningFee / deferred-out / rebase at zero); ItemsAsync; Excel dispatch; unknown PFA → 404 | gap | patch | Pre-verified |
| 19 | Gap: throttle test | gap | defer | Static clock. Revisit after the #2 refactor |

- Pass 1 outcome: all patches applied; 218 tests pass. A real-ERP check of spinach found a computed-negative row on 1405/07/04. The cause was the walk ordering: it used occuredOn/creationDate, but the ERP posts and balances in `applyingDate` order. The orchestrator added `ErpInventoryTransaction.ApplyingDate` and now orders the walk by applyingDate → creationDate → occuredOn, with `ApplyingOrderTests` (2 tests). 220 of 220 pass. Spinach now has no negative rows: closing 36.8 @ 3,060,000. Hand check of the first rows: (45.9M+30.6M)/28 = 2,732,142.86 ✓, (27.32M+91.8M)/40 = 2,978,035.71 ✓.
