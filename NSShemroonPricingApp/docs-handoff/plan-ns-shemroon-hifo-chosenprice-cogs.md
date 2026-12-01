---
title: 'NS Shemroon pricing — HIFO-ChosenPrice COGS module'
type: 'feature'
ticket: ''
created: '2026-10-25'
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

**Problem:** Daily pricing offers only two costs per item: last purchase price and moving weighted average. Management wants a conservative COGS for every final product («HIFO - ChosenPrice»): for every purchased raw item, take the highest of three prices, and roll that up through the BOM.

**Approach:** A new, self-contained HIFO module with one page and several tabs, where everything about this model happens.

- **Raw prices:** for each raw item on a chosen date, compute and show three prices:
  1. last purchase price;
  2. moving weighted average;
  3. quantity-weighted average of the last three purchases.

  The MAX of the three is the item's «قیمت انتخابی HIFO».
- **Rollup:** roll those chosen prices through the multi-level BOM, down to raw materials, to get the HIFO cost of every semi-finished and final product.
- **Results:** results are shown, explained, exported and saved inside this module. The existing daily pricing page and snapshot are not changed.

**Decisions (2026-10-25):**
1. «میانگین ۳ خرید آخر» = quantity-weighted average over the last 3 purchases, so a bigger purchase weighs more.
2. Fewer than 3 purchases → average the 1–2 that exist, with a warning.
3. Semi-finished items with their own warehouse stock: HIFO always comes from the BOM down to raw materials. Their own stock average does not enter the MAX.
4. A completely separate module and page dedicated to this model; all steps happen on that one page, in tabs.
5. **Location:** a new sidebar entry «بهای تمام‌شده HIFO» in «پنل مرکزی», with its own page. Login, roles and the ERP/Sepidz connections are shared.
6. **Tabs in this phase:**
   - «قیمت مواد اولیه»: the three prices, the chosen price and a tag showing which price won.
   - «بهای تمام‌شده محصولات»: semi-finished and final items, with a BOM tree drawer.
   - «اجراهای ذخیره‌شده»: history and Excel.

   The Sepidz food cost and brand/menu tabs come in later plans.
7. **Run and save:**
   - pick a date;
   - «محاسبه» runs in the background with progress;
   - «ذخیره» stores that date's result in the module's own tables, and re-saving the same date replaces it.

   No nightly job in this phase.
8. **Access:** Admin and Finance compute and save; Viewer only views saved results. Warehouse has no access.

## Boundaries & Constraints

**Always:**
- **Additive only:** new tables, page, APIs and files. The existing daily pricing, snapshot, invoices, Last/Avg values and their tests stay exactly as they are.
- **ERP is read-only:** GET only, through `IErpReader`.
- **Purchase data for Last and Last-3:** approved (status 2) purchase invoices from `PurchaseInvoiceIndex`, on or before the date, converted to the base unit like «Last».
- **MAX** is taken over the prices that exist. If none exists, the item is incomplete with a Persian warning, and incompleteness propagates to the parents.

**Never:**
- HIFO is not used in invoices.
- No waste, overhead or labor.
- No Sepidz food cost %, brand or menu: those are later tabs and later plans (deferred).

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Last highest | Last=120, Avg=100, last 3 purchases (qty×fee): 10×120, 30×110, 10×90 → Last3=108 | Chosen = 120 (Last) | — |
| Avg highest | Last=90, Avg=105, Last3=95 | Chosen = 105 (Avg) | — |
| Fewer than 3 purchases | 2 purchases: 10×100, 30×80 → Last3=85; Avg=88 | Chosen = 100; warning «کمتر از ۳ خرید» | warning only |
| No purchases, opening-balance Avg | Last=null, Last3=null, Avg=70 | Chosen = 70 | — |
| No price | all null | HIFO empty; item and its parents incomplete | Persian warning |
| Multi-level BOM | final → semi → raws | final HIFO = Σ qty × child HIFO (unit-converted, as in today's rollup) | — |
| Stocked semi-finished | semi with own-stock Avg=500, BOM HIFO=420 | HIFO = 420 (BOM) | — |
| Cycle | BOM cycle | node 0 and incomplete, as today | existing cycle warning |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

**Engine (reuse; additive internal lane only)**
- `Application\Pricing\PricingEngine.cs`:
  - `RunAsync` (55): collect, then prefetch, then compute.
  - `NodeCost` (427) and `BomSum` (440).
  - `SumBom` (605) and `ProductCost` (656): recursive rollup, memoised by `Key` (289), cycle handling (658–718).
  - `RawCost` (722) and `Combine` (757), which applies `MultiVariantRule`.
  - `BuildRow` (460) and `BuildRawRow` (529).
  - `UnitBasis` (275): the only place `unitFactor` is applied.
- `Application\Pricing\PricingEngine.PriceSources.cs`:
  - `IPriceSource` (12).
  - `AppPriceSource.LastPrice` (238) and `FeePerBase` (223).
  - `ErpPriceSource` (48): its last price is unreliable, so Last3 is null in ERP mode.
- `Application\Pricing\PricingEngine.BomWalk.cs`: own-stock Avg for stocked BOM items. HIFO ignores it (decision 3).
- `Application\Pricing\PurchaseInvoiceIndex.cs`:
  - `PurchasePriceLine` (11) currently drops Qty.
  - `Aggregate` (81) merges the lines of one invoice into a quantity-weighted fee.
  - Keep the aggregated Qty and add `LastNOnOrBefore(pfa, date, n)` beside `LastOnOrBefore` (100). These changes are additive; existing callers stay the same.
- `Application\Pricing\PricingModels.cs`: `PricedRow` (66) and `CostNode` (91). Add nullable HIFO fields; the existing fields are unchanged.
- `Application\Pricing\PricingRunService.cs` (`ComputeAsync`, 108) builds the engine options. It is the pattern for the module's run service, including background run, progress and polling.

**Pattern references**
- Range runner: `PricingRangeRunner.cs`.
- Snapshot save: `SnapshotService.SaveAsync` (46).
- Kardex trace: `PricingEngine.Trace.cs` (`TraceRawAsync`, 48).
- Controller roles: `PricingController` (38, Admin and Finance) and History/Kardex (Admin, Finance, Viewer).

**Front end**
- `wwwroot\pricing\index.html`: sidebar `#nav` groups. Views are `<section class="view" id="v-…">`.
- `wwwroot\pricing\js\app.js`: `show()` view routing, `allowedViews()` from `data-roles`, the pricing table, drawer tree (`treeHtml` 766), and run polling (`poll` 605).

**Tests**
- `Tests\PricingEngineTests`: fluent `FakeErpReader` (`.Product().Bom().Invoice(id, date, pfa, fee, unit, qty, status)`), `AppPriceSourceTests.cs`, `PricingEngineMatrixTests.cs` and `BomOwnAverageTests.cs`. `EndpointTableTests` audits the new routes.

## Tasks & Acceptance

**Execution:**
- [x] `Application\Pricing\PurchaseInvoiceIndex.cs` -- keep the aggregated Qty and add `LastNOnOrBefore`, without changing existing callers -- Last3 data.
- [x] `Application\Pricing\PricingEngine.PriceSources.cs`, `PricingEngine.cs`, `PricingModels.cs` -- an opt-in HIFO lane (an engine option, off by default):
  - Last3 is quantity-weighted, with a warning when there are fewer than 3 purchases.
  - The max of the three, plus `HifoSource`.
  - A pure-BOM rollup for semi and final items that ignores own-stock Avg.
  - `IncompleteHifo` and its propagation.
  - Same variant/unit/cycle rules as today.

  Purpose: one BOM walker.
- [x] `Domain\Entities\HifoRun.cs`, `HifoRunItem.cs`, `AppDbContext.cs`, new migration `Migrations\…_HifoCosting` -- new tables only:
  - The run: a unique date, saved by, saved at, facility, period.
  - The items: PfaId, Code, Title, Kind, Unit, Last, Avg, Last3, Hifo, HifoSource, Incomplete, Warnings, DetailJson.

  Purpose: the module's own storage.
- [x] `Application\Hifo\HifoService.cs` (+ a run registry like `PricingRunService`) -- background compute with progress, a get-run, save (replacing the same date), list/get saved runs and Excel -- module logic.
- [x] `Controllers\HifoController.cs` -- `api/hifo/...`: run, poll, save and Excel for Admin and Finance; saved list/get for Admin, Finance and Viewer -- API.
- [x] `wwwroot\pricing\index.html`, `js\app.js` (or a new `js\hifo.js`), `css` -- the sidebar entry «بهای تمام‌شده HIFO» (`data-roles` Admin, Finance, Viewer) and a `#v-hifo` page with 3 tabs:
  - Date and «محاسبه» / «ذخیره» for Admin and Finance.
  - The raw table: Last, Avg, Last3, Chosen, a winner tag, warnings.
  - The product table with a BOM drawer.
  - A saved-runs list with open and Excel.
  - Paging, search and Persian RTL in the Davur style.

  Purpose: UI.
- [x] `Tests\PricingEngineTests\HifoTests.cs`, plus a route check in `EndpointTableTests.cs` -- every matrix row, multi-variant, unit conversion, the ERP source (Last3 null), save/replace/load, the role gates, and a proof that existing Last/Avg rows are unchanged with the lane off -- proof.

**Acceptance Criteria:**
- Given a computed date, when it is saved and reopened from «اجراهای ذخیره‌شده», then every price and winner matches the run exactly.
- Given the existing suite, when it runs after the change, then all existing pricing tests pass unchanged and the daily pricing output is identical.
- Given a Viewer, when they open the HIFO page, then they see the saved runs but no «محاسبه» / «ذخیره», and the run API returns 403. Given a Warehouse user, the entry is hidden and the APIs return 403.

## Implementation Notes

Built on 2026-10-25.
- **Engine:** `PricingEngineOptions.ComputeHifo` (default false). The HIFO fields on `CostNode` are `JsonIgnore(WhenWritingNull)`, so with the lane off the snapshot `DetailJson` and the `/api/pricing` responses are byte-identical. HIFO warnings live in their own list (`HifoWarnings`), not in `Warnings`.
- **Last3:** each line's fee goes through `FeePerBase`, and base qty = qty × line fee ÷ base fee, so the unit conversion matches «Last». Lines with no qty get no weight; if no line has a qty, the plain average is used. With several variants, each price is combined with `MultiVariantRule` first, then the max is taken. Ties go to last → avg → last3.
- **Run options:** `PricingRunService.ComputeAsync` now delegates to `ComputeInScopeAsync(..., computeHifo)`, so both modules build the engine options the same way.
- **Rounding:** module rows are rounded to 2 decimals once, at run end. Save, reopen and both Excel exports use the same rows, so they match exactly.
- **Saved-run Excel** is Admin/Finance only, per the literal API task. Viewer gets list, open and tree only.
- **Migration:** `20261025101214_HifoCosting` creates the 2 new tables only. It has been applied to the local dev DB. Handoff SQL has not been regenerated.
- **Review fixes (2026-10-25):**
  - Only prices > 0 compete for HIFO.
  - A BOM with no priced ingredients (including an empty BOM) is incomplete, at row and sub-node level.
  - Sub-node HIFO warnings are structural only (failed or empty BOM), the same as the top-level row.
  - Last3 warnings are always kept.
  - Last3Count counts only the lines actually weighted; if all quantities are 0, it counts every line.
  - Run start is atomic under a lock, and `Get` also expires old runs.
  - Save checks replace inside its transaction. A concurrent same-date save returns 409 needsConfirm.
  - Run Excel requires Succeeded.
  - UI: Save is disabled after saving, raw rows no longer fetch the tree, and toman amounts are rounded like the Excel.
- **Real-ERP check (1405/08/03):** 569 raw and 471 BOM rows. Every raw row has chosen = max of the available prices. The run was saved and reopened with identical rows and tree, and both Excel exports returned 200. A daily-pricing run on the same date gave identical Last/Avg for all 1040 rows, with no HIFO keys.

## Plan Change Log

## Review Triage Log

## Design Notes

**One BOM walker.** The module reuses `PricingEngine` with an extra internal HIFO lane, computed only when the HIFO module asks for it. It does not get a second BOM implementation, which would drift from the existing unit conversion, variants and cycle rules. The daily pricing page never reads that lane.

**Raw item rule:**
- `last3 = Σ(qty×fee) / Σqty` over the last ≤3 approved invoices on or before the date, in base units.
- `hifo = max(nonNull(last, avg, last3))`.
- `HifoSource` ∈ {last, avg, last3} records the winner.

**Semi-finished and final items:** `hifo = Σ child qty × child hifo`, down to raw materials.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild60\` -- expected: all pass (1 known skip); existing Last/Avg tests unchanged.
- `node --check` on the new and edited JS -- expected: no errors.

**Manual checks:**
- In the preview, as Admin, against the real ERP (read-only):
  - run HIFO for a date and check the three prices and the winner on raw items;
  - check the final-product HIFO tree;
  - save the run, reopen it from the saved-runs tab, and export Excel;
  - confirm the daily pricing page is unchanged.

### Review pass 1 (2026-10-25) — 4 lenses; verdicts: high 0 · medium 7 · low 17 · false 2 · maybe-false 1

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Zero/negative Last or Avg can be chosen as HIFO; row not incomplete | medium | patch | RawHifo options loop accepts any value; Last3 requires >0 — unify on >0 |
| 2 | BOM item with empty BOM: HifoPrice null but IncompleteHifo false | medium | patch | PricingEngine.cs:541/796 lack `!AnyHifo` |
| 3 | Last3 Count includes zero-qty lines skipped from weighting; FewerThan3 suppressed | medium | patch | AppSource.Last3 returns perBase.Count |
| 4 | Last3 warnings dropped when value is null | low | patch | RawHifo adds `w` only when value>0 |
| 5 | Sub-BOM node copies all daily warnings into HifoWarnings; top-level doesn't | low | patch | PricingEngine.cs:797 vs 711 filter |
| 6 | Start concurrency check not atomic | low | patch | trivial lock |
| 7 | Finished runs only evicted on Start | low | patch | call Cleanup from Get |
| 8 | Same-date save race → unhandled 500 / overwrite without confirm | low | patch | catch DbUpdateException, re-check replace inside transaction |
| 9 | Save button stays active after save → self-conflict prompt | low | patch | hifo.js save() |
| 10 | Run Excel allowed before Status=Succeeded | low | patch | check status like Save |
| 11 | hifo.js detail() fetches raw detail then ignores it | low | patch | drop request |
| 12 | Toman shown on screen not rounded like Excel | low | patch | round in inCur |
| 13 | HifoRunService.Start / computeHifo:true never exercised end to end | medium | patch | verification-gap |
| 14 | Daily path computeHifo:false not pinned | medium | patch | verification-gap |
| 15 | HifoExcel.Build untested | medium | patch | verification-gap |
| 16 | Controller 409 needsConfirm / future-date 400 untested | medium | patch | verification-gap |
| 17 | Last3 zero-qty and mixed-unit-in-one-invoice untested; tie order and `first` rule untested | low | patch | verification-gap + blind |
| 18 | No overall timeout / cancellation for a HIFO run | low | defer | same pattern as existing PricingRunService |
| 19 | Purchases behind Last3 not recorded (auditability) | low | defer | enhancement |
| 20 | Excel lacks run metadata (warehouse, rule, source, saved by) | low | defer | enhancement |
| 21 | Replace hard-deletes old run, no audit/delete endpoint | low | defer | product decision |
| 22 | `first` rule picks first variant with purchases | maybe-false | reject | mirrors how Combine treats Last today; low impact |
| 23 | Warning filter by Persian prefix | low | reject | brittle but no current harm; fix adds surface |
| 24 | Warnings newline join/split | false | reject | warnings are fixed strings without newlines |
| 25 | Daily pricing not compared to baseline engine | false | reject | implementer ran daily pricing on real ERP: 1040 rows identical; lane-off test + #14 pin it |
| 26 | Intent: multi-variant combined by rule before MAX; Viewer has no Excel | low | reject | consistent with existing variant rule; Viewer Excel raised to user as an open choice |
