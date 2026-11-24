---
title: 'NS Shemroon branch — «انحراف مصرف روزانه»: variance against live ERP stock instead of the counted stock; count becomes optional and display-only'
type: 'feature'
ticket: ''
baseline_revision: '8761afc6d0e2f5a72681a778a1dcfa6d747d8c59'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['tests-only']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-variance-staged-issuance.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** Today the variance is calculated as counted stock − computed closing. Without a confirmed count there is no variance. The user wants the variance to use the ERP stock instead of the counted stock. Request: «به جای موجودی شمارش شده، موجودی ERP رو در نظر بگیر» (2026-11-23).

**User decisions (2026-11-23)**
- **Which ERP stock:** the **live (current) ERP stock** of the branch warehouse at compute time. The same reader as the step-2 stock column is used, in the item's stock unit, with 0 when the item has no row. For past days this includes later movements; the user accepted that.
- **Count:** **optional, display only.** The variance no longer needs a count. A confirmed count, if there is one, is shown in its own column. The count step stays on the page as information but no longer blocks anything.

**Approach (additive)**
1. **Compute**
   - Read the live ERP stock with a GET, using strict reads. If the read fails or is incomplete, return 502 and save nothing.
   - Per line:
     - `ErpClosingQty` (new nullable column): the live stock.
     - **variance** = `ErpClosingQty` − computed closing.
     - amount = variance × unit price, as today.
     - Lines with unconverted units keep the variance empty, as today.
   - The existing `CountedQty` is still filled when a confirmed count exists, for display only.
   - Store `ErpStockReadAt` (new nullable column on the day) and show it.
2. **Gates removed**
   - The "no count → no variance" rule goes.
   - The count-staleness gate on close day goes: recompute is still required after stage changes, but a later count confirmation no longer forces it.
   - The `CountedExists` warning is replaced by an info line.
3. **UI and exports**
   - Columns: ... موجودی پایان روز (محاسبه), **موجودی ERP (لحظه‌ی محاسبه)** with the read time, انحراف, مبلغ, then **شمارش‌شده (اختیاری)**.
   - The step «شمارش انبار» is labelled «اختیاری».
   - The variance Excel uses the same column order.
   - In the hub page (`sales-variance.html`), node ۶ gets «(اختیاری)».
4. **Aggregation:** the «بدون شمارش» days counter keeps its meaning («شمارش ثبت نشده»), but is no longer an exclusion for variance. Variance totals now include those days.
5. **Old snapshots:** snapshots computed before this change keep their stored values. Only a recompute uses the new basis.

## Boundaries & Constraints

**Always**
- GET only; no new ERP writes.
- Additive branch migration `ConsumptionVarianceErpStockBasis`: `ConsumptionVarianceLines.ErpClosingQty decimal(18,3) NULL` and `ConsumptionVarianceDays.ErpStockReadAt datetime2 NULL`. No renames.
- Persian UI; tests with the fake ERP; `EndpointTableTests` unchanged unless endpoints change.

**Never**
- Posting count corrections.
- Changing the staged issuance logic.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Basic | Opening 10, receipts 5, other issuances 2, consumption 8, ERP live 4 | Computed 5, variance −1 | — |
| No count | No confirmed count | Variance computed from ERP; counted column empty | — |
| With count | Count 4.5 confirmed | Variance still ERP-based; counted shows 4.5 | — |
| No stock row | Item absent in ERP inventory | ERP stock 0 | — |
| Stock read fails | ERP error / incomplete list | — | 502, nothing saved |
| Unconverted units | Line flagged | Variance empty (as today) | — |
| Close day | Count confirmed after compute | Close allowed (no count gate) | Stage-change gate unchanged |
| Old snapshot | Computed before change | Shown as stored until recompute | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Service:** `Modules/Branch/Application/Services/ConsumptionVarianceService.cs`: `ComputeAsync`, `CloseDayAsync` (count gate), `GetStateAsync`, Excel, and the stock reader already used by preview (`BranchInventoryReader`).
- **Entities and migration:** `Modules/Branch/Domain/Entities/ConsumptionVariance.cs`, `BranchDbContext`, `Migrations/Branch/`. Use `--configuration Release` and LF line endings, then apply the migration to the local DB with `dotnet ef database update -c BranchDbContext --configuration Release`.
- **DTOs:** `ConsumptionVarianceDtos.cs`.
- **UI:** `wwwroot/branch/variance.html` and `wwwroot/branch/sales-variance.html` (the node ۶ label).
- **Aggregation:** `ConsumptionVarianceAggregationService.cs`, for the no-count handling.
- **Tests:** `ConsumptionVarianceTests.cs` and `ConsumptionVarianceAggregationTests.cs`.

## Tasks & Acceptance

- [x] Migration with the two nullable columns.
- [x] Compute on live ERP stock; count kept for display only; gates removed.
- [x] UI, Excel and aggregation updates; node ۶ «(اختیاری)».
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria**
- Given any day with a staged issuance, when the variance is computed, then each line's variance is live ERP stock − computed closing, whether or not a count exists. A confirmed count only shows in its own column.

## Implementation Notes

- **Migration:** `20261124102206_ConsumptionVarianceErpStockBasis` (branch, `--configuration Release`, LF). Adds `ConsumptionVarianceLines.ErpClosingQty decimal(18,3) NULL` and `ConsumptionVarianceDays.ErpStockReadAt datetime2 NULL`. Nothing else changes. Applied to the local DB with `dotnet ef database update -c BranchDbContext --configuration Release`.
- **Compute (`ConsumptionVarianceService.ComputeAsync`):**
  - After the opening, receipts, issuances and PFA reads, the service calls the existing `ReadStockAsync`. That is the same strict `BranchInventoryReader.ReadAllRowsWithStatusAsync` plus unit conversion the preview uses.
  - It reads one key per snapshot item, in the PFA stock unit, so an item with no row counts as 0.
  - If the read returns null (incomplete list or read failure), the service throws 502 `stock_unavailable` with `ErpStockFailedMessage` before the transaction, so nothing is saved.
  - Per line: `ErpClosingQty` = stock; `VarianceQty` = ERP − computed closing. If either side is null (unconverted receipt/issuance units, or ERP stock in another unit with no conversion), the variance stays null and a new warning names the items.
  - `CountedQty` is still filled from confirmed counts. The «بدون شمارش» and «N کالا در شمارش نبود» warnings are removed.
  - `ErpStockReadAt` is set in the same `ExecuteUpdate` as `ComputedAt`.
  - `ComputedCountRows`/`ComputedCountUpdatedAt` are still written; they are now unused.
- **Close day:** the count-rows / count-UpdatedAt staleness check is removed. The stage-fingerprint gate and the `ComputedSalesStatus` check stay. `RecomputeNeededMessage` no longer mentions the count.
- **State/DTO:** `ConsumptionVarianceLineDto.ErpClosingQty` and `ConsumptionVarianceStateDto.ErpStockReadAt` are new. `CountedExists` is kept.
- **UI (`variance.html`):**
  - Column order: … پایان روز (محاسبه), موجودی ERP (لحظه‌ی محاسبه) with the read time, انحراف, مبلغ, شمارش‌شده (اختیاری).
  - The step-3 title gets «(اختیاری)» and the step-3 note is rewritten.
  - The «شمارش ندارد» and «بدون شمارش» flags become neutral info (`flag-idle`).
  - The formula note shows the ERP basis, or an "old snapshot — recompute" note when `erpStockReadAt` is null.
  - The close-day note and the confirm text are updated.
- **Hub (`sales-variance.html`):** node ۶ is now «شمارش انبار (اختیاری)». The node ۷/۸ descriptions and the subtitle mention ERP/optional.
- **Excel:**
  - Column order: col 8 پایان روز, 9 موجودی ERP (لحظه‌ی محاسبه), 10 انحراف, 11 فی واحد, 12 مبلغ, 13 شمارش‌شده (اختیاری), 14–16 the staged-issuance columns, which shift by one.
  - A new info row «موجودی ERP (لحظه‌ی محاسبه)» holds the read time.
- **Aggregation:** `Share()` no longer drops the variance of no-count days; it uses the stored `VarianceQty` unless the units are unconverted. Old no-count snapshots have a null variance, so they still add nothing. The `NoCountDays` counter is unchanged; its note text now says the variance is included, on the ERP basis.
- **Deviations / notes:**
  - The unit price (فی واحد) stays between انحراف and مبلغ in the Excel; the UI has no unit-price column.
  - The SalesVarianceHub test's node-6 title expectation is updated to «شمارش انبار (اختیاری)».
- **Tests:** one test per matrix row:
  - Basic: `Compute_Variance_MatchesFormula_SavesSnapshot`
  - No count: `Compute_NoCount_VarianceFromErp_ThenCloseAllowed`
  - With count: `Compute_WithCount_VarianceStillErpBased_CountDisplayed`
  - No stock row: `Compute_ItemAbsentFromErpInventory_ErpStockZero`
  - Stock read fails: `Compute_StockReadFailsOrIncomplete_502_SavesNothing`
  - Unconverted units: `Compute_NonStockUnitLine_ConvertedOrLeftNull` and `Compute_ErpStockInOtherUnit_ConvertedOrLeftEmpty`
  - Close day: `Close_CountConfirmedAfterCompute_Allowed` and `Close_AfterCountEdit_NoRecomputeNeeded_AdminReopen`
  - Old snapshot: `OldSnapshot_ShownAsStored_UntilRecompute`
  - Plus `VarianceExcel_ErpColumnsInPageOrder`, and aggregation tests `NoCount_VarianceFromErpIncluded_CounterKept` and `NoCount_OldSnapshotWithoutVariance_QuantitiesSummed_VarianceEmpty`.
  - The stage-change gate is still covered by `Compute_StageChangedDuringCompute_RecomputeNeeded_AndCloseDayComparesFingerprint`.

## Plan Change Log

## Review Triage Log

## Verification

- Full suite (2026-11-24): 1699 passed, 1 known skip, 1 failure in the known-flaky `ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing`; that test passed on its single rerun. Total 1701.
- `node --check` passes on the main inline `<script>` blocks of `variance.html` and `sales-variance.html`.
- All changed and new files are LF, as in HEAD. The migration is applied to the local DB.
- Not done (outside this task's scope): the live preview check and a real-ERP compute check.
