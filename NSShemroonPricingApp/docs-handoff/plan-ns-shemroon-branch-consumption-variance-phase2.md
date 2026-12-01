---
title: 'NS Shemroon branch — «انحراف مصرف روزانه» phase 2: admin aggregation of saved variances across ticked branches for a day or range'
type: 'feature'
ticket: ''
baseline_revision: 'd9ec34c57ca6f00852f1ce9bf611d534c53a2395'
created: '2026-11-22'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-consumption-variance.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** Phase 1 stores a variance snapshot per branch and day. Management needs to see every branch's variance in one place, tick any number of branches, and get one combined summary for a day or a range of days. Requirement item 13.

**Approach.** A new admin page «جمع‌بندی انحراف مصرف شعب», SuperAdmin only, in the branch module next to «جمع‌بندی کسری شعب».

**User decisions, 2026-11-22:**
- «اجرای یکجا» means **aggregating saved results only**. No step is run from this page: no Sepidz fetch, no sales issuance, no compute, no ERP call. Missing branch-days are shown as missing.
- The period is **one day or a multi-day range** (from / to, Jalali pickers).

**Page**
1. **Filters:** from date, to date (default: yesterday → yesterday); a branch list with a tick per branch, plus «همه» and «هیچ». Only branches the admin may access (`CanAccessFacility`) are listed. Button «جمع‌بندی».
2. **Branch summary table:** one row per ticked branch. Columns:
   - number of days in range;
   - computed days;
   - closed days;
   - «بدون شمارش» days;
   - days with no snapshot («محاسبه نشده»);
   - sales-issuance status counts: Issued, and Unknown/Pending/Posted flagged;
   - total positive variance amount (surplus), total negative variance amount (shortage), net amount;
   - number of items with variance.
   - The table has a totals row.
3. **Item totals across ticked branches:** one row per item and stock unit. Columns:
   - sums of opening, receipts, issuances, sales, computed closing, counted and variance quantity;
   - variance amount;
   - the number of branches with a variance.
   - Sorted by absolute variance amount, descending, with a search box.
   - Rows with unknown price or unconverted units are flagged and their amount is excluded from totals, with a note.
4. **Drill-down:**
   - clicking a branch row shows its per-day list (date, status, sales issuance, variance amount) with a link to `variance.html?facilityId=&date=` for that day;
   - clicking an item row shows its per-branch breakdown.
5. **Excel export** of the whole result: sheets «خلاصه شعب», «جمع کالاها» and «ریز شعبه/روز/کالا».

**Which snapshots count**
- Only saved snapshots, meaning days with `ComputedAt` set.
- **Closed** and **open-but-computed** days are both included. Open days are marked «باز» so the admin knows the number can still change.
- Lines with no count (`VarianceQty` null) add to the quantity columns but not to the variance.

## Boundaries & Constraints

**Always**
- **Read-only:** local DB reads of `branch.ConsumptionVarianceDays` / `ConsumptionVarianceLines` only. No ERP or Sepidz calls.
- **Access:** SuperAdmin only; every requested facility is checked with `CanAccessFacility`, and a forbidden one returns 403.
- **Range limit:** at most 93 days (from ≤ to) → otherwise 400 with a Persian message.
- **New endpoints** are added to `EndpointTableTests`.
- Persian UI; works at phone width; the page is styled like `admin-shortage.html`.

**Never**
- Any DB schema change, ERP write or ERP read.
- Changing phase-1 endpoints, pages or the snapshot math.
- Running fetch, issuance, compute or close for any branch from this page.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| One day, 2 branches | Both computed and closed | Two summary rows, item totals = sum of the two snapshots | — |
| Range | 7 days, branch A computed on 5 | A: days 7, computed 5, missing 2 | — |
| Open day | Computed, not closed | Included, counted as «باز» | — |
| No count | Day computed without a count | Counted as «بدون شمارش»; quantities summed, variance excluded | — |
| Unknown price | Line with `UnitPrice` null | Qty variance summed; amount excluded and flagged | — |
| Unconverted | `HasUnconvertedUnits` | Flagged; closing/variance excluded | — |
| Same item, different units | Same ItemId, different UnitId across branches | Separate rows per (item, unit) | — |
| Issuance status | Day with Unknown issuance | Flagged in the summary row | — |
| Forbidden branch | Admin with limited facilities asks for another branch | — | 403 |
| Branch user | Role Branch | Page hidden, API 403 | 403 |
| Bad range | from > to, or > 93 days | — | 400 Persian message |
| Nothing ticked | Empty list | — | 400 «حداقل یک شعبه…» |
| Excel | Same filters | File with the 3 sheets, same totals as the screen | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Data:** `Modules/Branch/Domain/Entities/ConsumptionVariance*.cs` (`ConsumptionVarianceDay`, `ConsumptionVarianceLine`, statuses), `BranchDbContext`.
- **Admin pattern:** `Modules/Branch/Controllers/AdminShortageController.cs` (SuperAdmin, `ParseFacilityIds`, `CanAccessFacility`), `IAdminShortageAggregationService`, page `wwwroot/branch/admin-shortage.html` (branch ticks, combined view, Excel download).
- **Phase-1 service and Excel:** `Modules/Branch/Application/Services/ConsumptionVarianceService.cs` (`ExportExcelAsync` styling, branch name lookup). Do not change its behavior.
- **Nav:** `wwwroot/shared/js/shell.js` (add an item with `role: 'SuperAdmin'`, next to `admin-shortage`).
- **Planned new files:** `Modules/Branch/Application/Services/ConsumptionVarianceAggregationService.cs` (+ interface, DI in `BranchModule.cs`), `Modules/Branch/Controllers/AdminConsumptionVarianceController.cs` (`/api/branch/AdminConsumptionVariance`: `GET branches`, `GET summary?facilityIds=&from=&to=`, `GET summary/export`), `wwwroot/branch/admin-variance.html`.
- **variance.html:** read `facilityId` and `date` from the query string for the drill-down link. Additive; the default behavior stays the same.
- **Tests:** a new `Tests/PricingEngineTests/ConsumptionVarianceAggregationTests.cs` (in-memory or SQLite branch context as the phase-1 tests do), plus `EndpointTableTests` and a UI text check.

## Tasks & Acceptance

**Execution**
- [x] Aggregation service: load days and lines for (facilities, range); build the branch summary, item totals (per item + unit), per-branch day list and per-item branch breakdown; flags for open, no count, unknown price, unconverted, and non-Issued issuance.
- [x] Controller with SuperAdmin + `CanAccessFacility` checks, range and empty validation, Excel export (3 sheets).
- [x] `admin-variance.html`: filters, branch ticks, summary + totals row, item table with search, drill-downs, Excel button; nav item; `variance.html` query-string prefill.
- [x] Tests for every matrix row; README/plan copy.

**Acceptance Criteria**
- Given saved snapshots for several branches over a range, when the admin ticks some branches and presses «جمع‌بندی», then the summary and item totals equal the sums of the underlying saved lines (amounts excluding flagged lines), missing days are counted, no ERP or Sepidz call is made, and the Excel file shows the same numbers.

## Implementation Notes

- **New files:**
  - `Modules/Branch/Application/Common/ConsumptionVarianceAggregationDtos.cs`
  - `Modules/Branch/Application/Services/ConsumptionVarianceAggregationService.cs`: the interface plus the service. The constructor takes only `BranchDbContext` and `Func<DateOnly> today`, so it has no ERP or Sepidz dependency.
  - `Modules/Branch/Controllers/AdminConsumptionVarianceController.cs`
  - `wwwroot/branch/admin-variance.html`
  - `Tests/PricingEngineTests/ConsumptionVarianceAggregationTests.cs`
- **Edited files:**
  - `BranchModule.cs`: DI registration.
  - `shell.js`: nav item `admin-variance` with `role: 'SuperAdmin'`, after `admin-shortage`.
  - `EndpointTableTests.cs`: roles check and a routes test.
- **Endpoints** (`/api/branch/AdminConsumptionVariance`): `GET branches`, `GET summary?facilityIds=&from=&to=` and `GET summary/export`.
  - The controller has `[BranchAuthorize(SuperAdmin)]` and `[FacilityScope]`.
  - The service checks again: role is SuperAdmin (403), `CanAccessFacility` for every id (403), at least one branch (400), both dates (400), from ≤ to (400), at most 93 days inclusive (400). All messages are in Persian.
- **Aggregation rules:**
  - Only days with `ComputedAt` count. A day row with no `ComputedAt` counts as «محاسبه نشده», and its lines are ignored.
  - Closed and open days are counted separately.
  - Variance quantity is excluded when the day has no count (`!CountedExists`) or the line has unconverted units.
  - The amount is excluded on unconverted lines and on lines with a null `UnitPrice`; unknown-price quantity variance is still summed. Both cases are counted per item, per branch and in the totals, and explained in `Notes`.
  - Item rows are keyed by (ItemId, UnitId); the latest line gives the name. They are sorted by |amount| descending.
  - Sales-issuance counts use phase-1 `ConsumptionVarianceService.Effective`, so a stale Pending counts as Unknown. They cover **every day row in the range, computed or not**, so that an unresolved issuance on an uncomputed day is still flagged.
- **`variance.html`:** no change was needed. Phase 1 already reads `?facilityId=&date=` (`S.initialFacility`, `p.get('date')`). The UI test pins this.
- **Deviation:** the third Excel sheet is named «ریز شعبه-روز-کالا». Excel does not allow «/» in sheet names.
- **Tests:** 19 aggregation tests and 1 new EndpointTable test, after review round 1. The full suite has 1541 passed and 1 known skip.

## Plan Change Log

## Review Triage Log

Review round 1, 2026-11-22:

1. **Duplicated day/line query → patched.**
   - One private `LoadDaysAsync` with `AsNoTracking` + `AsSplitQuery`.
   - It projects only the fields `Build` and the Excel export need into detached `ConsumptionVarianceDay`/`Line` instances, so phase-1 `Effective` still works.
   - `SalesLinesJson`, `SkippedJson`, `WarningsJson` and `IssuancesByPurposeJson` are not loaded.
2. **Excel detail sheet row cap → patched.**
   - `internal int DetailRowCap = 200_000` (tests can lower it).
   - When the cap is hit the sheet stops, and a red Persian note row is inserted at the top saying the detail is truncated and to narrow the range or branches. Sheets 1 and 2 stay complete.
   - Test added.
3. **Facility id validation → patched.**
   - Duplicate ids are removed.
   - More than 100 ids → 400 `too_many_facilities`.
   - Ids not in `Facility.All`, the central warehouse, and 0 or negative ids → 400 `invalid_facility`. Both messages are in Persian.
   - These checks run before the 403 access check. Tests added.
4. **Export double-click → patched.** A `V.exporting` guard; `renderItems` sets `exportBtn.disabled = V.exporting`.
5. **Stale results → patched.**
   - Changing the dates, the ticks, or «همه»/«هیچ» shows the «نتیجه مربوط به انتخاب قبلی است — دوباره جمع‌بندی بزنید» banner. It hides again if the selection matches the result.
   - The result header shows the range and the branch names.
   - A failed re-run hides the old result.
6. **Item search normalization → patched.** `norm()` maps ي→ی and ك→ک, removes U+200C and lowercases both sides.
7. **Totals-row days label → patched.** The cell shows «… شعبه‌-روز», with a tooltip explaining it (days × branches).
8. **Sort test → patched.** Amounts +50, −300 and +100 give the order [2, 3, 1].
9. **Fresh Pending test → patched.** `PendingDays == 1` and the day is flagged.
10. **UI text assertions → patched.** `allBtn`/`noneBtn`, default-yesterday `setDate`, `esc(d.url)`, the «باز» flag span, the exporting guard, plus asserts for the stale banner, `norm` and the branch-days label.
11. **Excel totals test → patched.** All 16 numeric totals-row columns of sheet 1 are compared with `screen.Totals`.
12. **Unknown-price flag when variance = 0 → kept as is**, per the reviewer, to stay consistent with phase 1.
13. **Basis of the summed stock quantities → kept as is.** The spec says quantities are summed. A sentence was added to the item-table note: stock columns are summed across branch-days, and unconverted lines are excluded only from closing and variance.

Re-verification: `node --check` passed on the main inline script and the head script of `admin-variance.html`. The full suite (OutDir `nsbuild112`) gave 1541 passed and 1 known skip.

## Verification
