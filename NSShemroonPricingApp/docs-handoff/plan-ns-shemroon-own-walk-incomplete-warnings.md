---
title: 'NS Shemroon pricing — incomplete flags/warnings for own-stock-walk BOM items'
type: 'bugfix'
ticket: ''
created: '2026-10-31'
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

**Problem:** A semi-finished item with its own stock in the reference warehouse (rule 7, OwnStockWalk; e.g. «ادویه برگر ساختنی» 2011002) takes its moving average from its own walk. However:
- its row shows «برخی اجزا قیمت ندارند؛ جمع ناقص است»;
- the dashboard counts it as incomplete only because some ingredients lack a **last purchase price**, while the average (the price invoices use with method avg) is complete;
- it also inherits ingredient **average-walk** warnings (e.g. «موجودی صفر در انبار مبنا…», «رسید بدون فاکتور تأییدشده») although ingredient averages are not used for it.

**Approach:**
- Keep both flags exactly as they are. `IncompleteLast` still feeds invoices with method «last».
- Fix what is shown and counted.
- No price changes.

**Decisions (2026-10-31, user: «همه پیشنهادی»):**
1. **All BOM items** get a method-specific row warning instead of the generic one:
   - both incomplete → the existing «برخی اجزا قیمت ندارند؛ جمع ناقص است»;
   - only Last → «آخرین قیمت خرید ناقص است (برخی اجزا آخرین قیمت خرید ندارند)؛ میانگین متحرک کامل است»;
   - only Avg → «میانگین متحرک ناقص است (برخی اجزا میانگین ندارند)؛ آخرین قیمت خرید کامل است».
2. **Dashboard** «اقلام با قیمت ناقص» (the count and the warnings list) counts by the invoice method in settings (`TransferInvoiceMethod`): avg → `IncompleteAvg`, last → `IncompleteLast`. The label or hint names the method.
3. **Saved snapshots** stay as they are (history). The dashboard rule reads the stored flags, so it applies to old snapshots too. New warning texts appear on new or re-saved days.
4. **Own-walk items** (`useOwn`) no longer inherit ingredient **average-walk** warnings. Last-price and structural ingredient warnings are kept.

## Boundaries & Constraints

**Always:**
- Prices, `IncompleteLast` / `IncompleteAvg` values, invoice behaviour, the HIFO lane / HifoWarnings and the model-2 output stay identical.
- Only additive constants. The existing `PricingWarnings.IncompleteRow` text is unchanged and still used when both are incomplete.
- Non-own-walk rows keep receiving all ingredient warnings, as today.

**Never:**
- No change to stored snapshot rows.
- No ERP writes.
- No renames.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Own-walk, only Last incomplete | 2011002-like: own avg complete; 3 ingredients without last price | flags Last=true, Avg=false (unchanged); row warning = the only-Last text; no ingredient ZeroStock/ReceiptWithoutInvoice warnings; NoLastPrice warnings kept | — |
| Non-own BOM, only Avg incomplete | an ingredient without an average | the only-Avg text; all ingredient warnings kept | — |
| Both incomplete | — | the generic `IncompleteRow` | — |
| Dashboard, method avg | snapshot with one Last-only row and one Avg-incomplete row | count 1 (the Avg one); the list shows only it | — |
| Dashboard, method last | same snapshot | count 1 (the Last one) | — |
| Prices identical | any fixture | Last/Avg prices and flags byte-identical to before | — |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

- **`Application\Pricing\PricingEngine.cs` (L488–545):**
  - `useOwn` is at L493.
  - The flags at L506–507 stay unchanged.
  - L540: replace the single `IncompleteRow` with the method-specific choice.
  - L542: for `useOwn`, collect ingredient warnings without the average-walk set.
  - `CollectWarnings` (L673–680): add an optional filter parameter. The existing calls are unchanged.
- **`Application\Pricing\PricingModels.cs` `PricingWarnings` (L210–265):**
  - Add `IncompleteLastOnly` and `IncompleteAvgOnly`.
  - Add a static `AverageWalkWarnings` set: ZeroStock, NoKardex, NoPeriod, NoFacility, NoMovements, NoInventoryItem, TransactionsUnavailable, StocktakeFromFirstPurchase, StocktakeWithoutFee, ReceiptWithoutInvoice, ReceiptWithoutFee, InflowWithoutCost, ComputedStockNegative, StocktakeRebased, StocktakeFromBomCost, InflowWithoutBomCost, BomCostIncomplete, OwnStockAverageLine.
  - Add a predicate that also matches the `MovementsWithoutDate(n)` prefix.
- **Sub-BOM nodes** (`ProductCost`, ~L780–820, where `own` is used at L817): apply the same warning choice where a sub-node uses its own walk, so nested own-walk items behave the same.
- **`Application\Services\DashboardService.cs` L179 and L187:** read `PricingSettings.TransferInvoiceMethod` through the existing settings service, filter by method, and expose the method label for the UI hint.
- **`wwwroot\pricing\js\app.js`:** the dashboard KPI «اقلام با قیمت ناقص». Add the method to the hint text, e.g. «بر اساس روش فاکتور: میانگین متحرک».
- **Tests:** `Tests\PricingEngineTests`. `BomOwnAverageTests.cs` holds the own-walk fixtures, and the dashboard tests are where `DashboardService` is tested; grep `IncompleteCount`.

## Tasks & Acceptance

**Execution:**
- [x] `PricingModels.cs` -- new constants, the average-walk set and the predicate -- warning taxonomy.
- [x] `PricingEngine.cs` -- the method-specific row warning for all BOM rows (top-level and sub-nodes), and the filtered `CollectWarnings` for own-walk rows -- fix.
- [x] `DashboardService.cs` and `app.js` -- count and list by the invoice method, and show the method in the hint -- fix.
- [x] `Tests\PricingEngineTests` -- every matrix row:
  - an own-walk fixture like 2011002;
  - a price/flag invariance test (prices and flags identical before and after);
  - dashboard tests for both methods;
  - update existing assertions on the generic `IncompleteRow` text only where the case is now Last-only or Avg-only.

**Acceptance Criteria:**
- Given today's data for 2011002, when daily pricing runs, then its row shows the Last-only text and no ingredient average-walk warnings, and its prices are unchanged.
- Given the invoice method is avg, when the dashboard loads, then 2011002 is not counted as incomplete.

## Implementation Notes

- Source edited: `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp` (2026-10-31).
- `PricingWarnings.IncompleteFor(last, avg)` picks the row text; `IsAverageWalkWarning` matches the set plus `MovementsWithoutDate(n)` by its text after the number (the number is the prefix).
- Sub-BOM nodes never carried `IncompleteRow`, so "same choice for sub-nodes" = `CollectWarnings` stops passing average-walk warnings from below any node marked `OwnStockAverageLine` (nested own-walk), for every parent row. That node's own walk warnings are still passed up.
- Dashboard: no `ISettingsService` (tests only) → old "either flag" count, `IncompleteMethod = null`; invalid method → avg. New additive fields `IncompleteMethod` / `IncompleteMethodLabel`.
- `app.js` `rowWarn` head also names the incomplete method (Last-only / Avg-only); generic text when both.
- Updated one existing assertion: `PricingEngineMatrixTests.NoKardex_AverageNullRowIncompleteRunContinues` (now Avg-only).
- Manual preview check not done: central-panel login needs real ERP credentials and the run reads the live ERP.
- **Review fixes (2026-10-31):**
  - `IncompleteFor(last, avg, ingredientsFailed, ownWalk)`: failed ingredients use generic `IncompleteRow`; for own-walk items with an incomplete average, the new texts are `OwnWalkAvgIncomplete` / `OwnWalkAvgAndLastIncomplete`. Used for top-level BOM rows and for sub-BOM nodes in `ProductCost`. Raw rows never had an incomplete text and still don't.
  - The average-walk set now includes `OwnWalkUnavailable`, plus `IncompleteAvgOnly` / `OwnWalkAvgIncomplete`, so sub-node average-only notes don't leak under own-walk rows. It applies only to child nodes, so a row's own note stays.
  - `MovementsWithoutDateTail` is a shared constant.
  - Dashboard: the settings read is wrapped in try/catch and falls back to the OR rule with a null method. `InvoiceMethods.UsesLastFlag` / `IncompleteFlag` are shared with `InvoiceService.IncompleteOf`.
  - `app.js` KPI: under method last, the hint names missing last purchase prices and links to the history page; the method is named only once.
  - `HistoryController` adds `incompleteLast` / `incompleteAvg`. The assistant dashboard tool adds `incompleteMethod`.
  - The matrix test (`NoKardex…`, row 300) is kept on `IncompleteAvgOnly`: row 300 has a BOM, so it is not a raw row. One existing own-walk test was moved to `OwnWalkAvgAndLastIncomplete`.

## Plan Change Log

## Review Triage Log

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild99\` -- expected: all pass (1 known skip).
- `node --check wwwroot\pricing\js\app.js` -- expected: no errors.

**Manual checks:**
- In the preview, run daily pricing (run only, no save) for 1405/07/30:
  - check 2011002's warnings;
  - check the dashboard count text.

### Review pass 1 (2026-10-31) — 4 lenses; verdicts: high 0 · medium 4 · low 12 · false 1 · maybe-false 1

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Dashboard hint/link still point to stocktake fees under method «last» | medium | patch | app.js incHint/go by method |
| 2 | History list sends only OR flag → head stays generic on the page dashboard links to | medium | patch | add incompleteLast/Avg to history row projection (additive) |
| 3 | Sub-node (ProductCost) tree warnings don't get method-specific text (plan task said sub-nodes too) | medium | patch | |
| 4 | Nested own-walk node's own walk warnings on parent + 3-level skip propagation untested | medium | patch | verification-gap |
| 5 | Raw rows now say «برخی اجزا…» though they have no components | low | patch | raw rows keep generic IncompleteRow |
| 6 | ingredientsFailed + useOwn gets Last-only text blaming ingredients | low | patch | generic when ingredients failed |
| 7 | Own-walk avg incompleteness text blames ingredients | low | patch | own-walk-specific avg text |
| 8 | Settings read failure breaks dashboard prices | low | patch | try/catch fallback |
| 9 | Dashboard re-implements invoice method rule | low | patch | shared helper |
| 10 | Method named twice in hint; `title` may be unused | low | patch | |
| 11 | OwnWalkUnavailable from nested nodes leaks onto own-walk rows | low | patch | add to set |
| 12 | Assistant incompleteCount lacks method | low | patch | add field |
| 13 | MovementsWithoutDate matched by fragile substring | low | patch | shared tail constant |
| 14 | JS duplicates server texts | low | reject | short labels only; no drift risk to data |
| 15 | AverageWalkWarnings list completeness check | low | reject | adds reflection machinery |
| 16 | MissingConversion from avg walk leaks | maybe-false | reject | conversion warnings also affect Last; can't tell source |
| 17 | Excel/assistant OR flags elsewhere | false | reject | outside intent scope (row warning + dashboard) |
