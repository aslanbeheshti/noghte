---
title: 'NS Shemroon pricing — per-dish food cost calculation breakdown (drawer + Excel)'
type: 'feature'
ticket: ''
created: '2026-10-26'
status: 'built'
baseline_revision: 'NO_VCS'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: ['{project-root}/_bmad-output/plan-ns-shemroon-hifo-sepidz-food-cost.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Users see a dish's period food cost % in the «فودکاست ٪ (سپیدز)» tab, but not how it was derived. The worked 10-day Excel example made the method clear, and the user wants exactly that breakdown inside the app for every dish.

**Approach:** Add a «جزئیات محاسبه» action to each dish row of the fc tab. It opens a drawer for the current range and branch filter with the same four parts as the sample workbook `_bmad-output/excel-samples/HIFO-food-cost-10-day-example.xlsx`:
1. HIFO runs used;
2. one row per sale day plus a total row;
3. the period calculation, including the control row, the all-days average price, the simple-average comparison and coverage;
4. short notes.

A per-dish Excel with the same layout and live formulas is also offered. All numbers come from `HifoFoodCostService` and must equal the dish line in the fc tab.

## Boundaries & Constraints

**Always:**
- **Additive only.** The fc tab's numbers and the existing APIs are unchanged.
- **Same source as the fc tab.** The data comes from `GetDailyAsync` (`FoodCostDayRow` per dish per day) for the same `FoodCostQuery` (from, to, branchId).
- **Days are summed across the filtered branches,** exactly as in the fc dish line.
- **Roles:**
  - viewing the breakdown: Admin, Finance and Viewer;
  - Excel: Admin and Finance (as the fc tab).
- **Excel conventions:** Tahoma, RTL, live formulas (no hardcoded results), and the same structure as the sample generator. HIFO for a day is written as a value per row, because runs can differ by day. Every derived cell is a formula.

**Never:**
- No change to the calculation rules.
- No writes to ERP or Sepidz.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Sample replica | the 10 days and 2 runs of the sample | period FC% 39.21%; cost 400,700,000; covered net 1,022,000,000; avg HIFO 3,816,190; avg covered price 9,733,333; all-days price 9,721,739; simple avg 39.15%; coverage «۹ از ۱۰ روز» | — |
| Equals fc line | any dish and range | the breakdown's FC%, cost, covered net and qty equal the fc `FoodCostLine` | — |
| Uncovered day | no run on or before the day / dish not in run / no price | row «خیر» with the same reason text as fc; excluded from cost and covered net | — |
| Branch filter | one branch selected | only that branch's sales | — |
| Dish not in range | no sales | 404 with a Persian message | — |
| Viewer Excel | — | 403 | — |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

- **`Application\Hifo\HifoFoodCostService.cs`:**
  - `FoodCostDayRow` (L108: Day, Quantity, NetSales, CoveredQuantity, CoveredNet, HifoCostTotal, Covered, Incomplete, UncoveredReason, HifoRunDate).
  - `GetDailyAsync` (L169) and the `FoodCostLine` fields.
  - The reason and stale-run constants.
- **`Controllers\HifoFoodCostController.cs`:** `api/hifo/food-cost` (L46) and `food-cost/excel` (L58) show the query parsing and role pattern.
- **Excel style:**
  - the existing `HifoFoodCostExcel.Build`;
  - the sample generator at scratchpad `fc_example.py`, which gives the layout, the Persian labels and the formulas;
  - use INDEX/MATCH, not LOOKUP (ClosedXML can't evaluate LOOKUP).
- **`wwwroot\pricing\js\hifo.js`:**
  - the fc tab's `dishRow` (L417) and the row click (L631) that expands branches;
  - the app drawer `#drawer` (`index.html`), and `openDrawer` / `treeHtml` in `app.js` as patterns.
- **Tests:** `Tests\PricingEngineTests\HifoFoodCostTests.cs` holds the fixture and helpers.

## Tasks & Acceptance

**Execution:**
- [x] `Application\Hifo\HifoFoodCostService.cs` (or a new `HifoDishBreakdownService.cs`) -- `GetDishBreakdownAsync(query, pfaId)` returns:
  - the dish meta;
  - the runs used (run date, HIFO unit cost);
  - the day rows with HIFO unit cost per day = HifoCostTotal ÷ CoveredQuantity, plus the reason;
  - the totals;
  - the period metrics (as in the matrix);
  - the notes.

  Reuse `GetDailyAsync` -- data.
- [x] `Controllers\HifoFoodCostController.cs`:
  - `GET api/hifo/food-cost/dish/{pfaId}?from&to&branchId` for Admin, Finance and Viewer;
  - `GET …/dish/{pfaId}/excel` for Admin and Finance.

  Purpose: API.
- [x] A `HifoDishBreakdownExcel` builder -- the sample layout with live formulas; the title includes the dish, code, range and branch -- Excel.
- [x] `wwwroot\pricing\js\hifo.js`, `index.html` / `css\app.css` -- a «جزئیات محاسبه» button per fc dish row (it doesn't toggle the branch expand) that opens a drawer:
  - a header with the dish, range and branch;
  - the runs table;
  - the daily table with a total row;
  - the period calculation list, with FC% highlighted and the control row;
  - coverage and notes;
  - an Excel button for Admin and Finance.

  Davur RTL; usable on mobile; keyboard-accessible close.
- [x] `Tests\PricingEngineTests\HifoDishBreakdownTests.cs` (+ `EndpointTableTests`):
  - the sample replica;
  - equality with the fc line, including a branch filter and partial coverage;
  - uncovered reasons;
  - 404 for a dish with no sales;
  - roles;
  - Excel evaluated with ClosedXML `RecalculateAllFormulas`: no errors, and the period FC% cell equals the service value.

**Acceptance Criteria:**
- Given a dish in the fc tab, when «جزئیات محاسبه» is opened, then its period FC% equals the row's FC% to 2 decimals.
- Given the per-dish Excel, when opened in Excel, then it recalculates with no errors, and editing a qty or net cell changes the results.

## Implementation Notes

Built on 2026-10-26.
- **Service:** new `Application\Hifo\HifoDishBreakdownService.cs` (`IHifoDishBreakdownService`, registered in `Program.cs`). It calls `GetDailyAsync` once and filters the day rows to the dish.
  - FC%, reason, incomplete flag, warnings and code/title/unit are copied from the dish's `FoodCostLine`, so they always equal the fc tab.
  - Totals, period metrics, the runs table and daily rows are derived from `FoodCostDayRow`. Day HIFO = HifoCostTotal ÷ CoveredQuantity.
  - Rounding: money values and percentages are rounded to 2 decimals. The averages and the control % are computed from unrounded sums.
  - Coverage text uses Persian digits («۹ از ۱۰ روز»).
  - The runs table lists only runs used by covered days. A run whose dish has no price (NoPrice) appears only as that day's reason.
  - No sales → `NotFound` flag with «این غذا در این بازه و شعبه فروشی ندارد.».
- **API:** `GET api/hifo/food-cost/dish/{pfaId:int}` (Admin/Finance/Viewer) and `…/excel` (Admin/Finance, the class default). The `HifoFoodCostController` constructor gets an optional `IHifoDishBreakdownService` parameter (default: built from the same db + fc service). Existing callers and tests are unchanged.
- **Excel (`HifoDishBreakdownExcel`):** one sheet «جزئیات محاسبه», Tahoma, RTL, the sample layout.
  - Columns A–I are as in the sample, plus J «اجرای HIFO» and K «علت بی‌پوششی».
  - Qty, net and day HIFO are blue input values. A blank HIFO means the day is uncovered.
  - Every derived cell is a formula: daily columns, total row, the 10 period rows, and coverage via COUNTIF/COUNTA. No LOOKUP/INDEX is needed, since HIFO is per row.
  - Money is divided by the currency divisor without rounding, so ratios are exact in تومان too.
  - `FullCalculationOnLoad` is set.
- **UI:** a «جزئیات محاسبه» button sits in a new last column of each dish row (branch sub-rows get an empty cell). It uses the parameters of the last loaded report (`F.lastQs`), like the fc Excel.
  - The drawer has: a header (dish, code, range, branch, unit, Sepidz items), the runs table, the daily table (uncovered rows tinted, with reason) plus a total row, the 10-row period list with FC% highlighted and the control row, notes plus warnings, and an Excel button only for Admin/Finance.
  - Close: the button or Escape (handled by app.js); focus returns to the row's button.
- **Tests:** 13 new in `HifoDishBreakdownTests` covering:
  - the sample replica;
  - equality with the fc line for all branches and each branch with partial coverage;
  - the 3 uncovered reasons;
  - 404/400;
  - controller Excel title;
  - roles;
  - Excel recalculated by ClosedXML in ریال and تومان: no error cells, FC% cell = service, editing qty/net changes the result;
  - Excel with no covered day;
  - front-end source checks.

  `EndpointTableTests.HifoFoodCost_Routes…` now expects the 2 new routes (inventory only).
- **Verification:** full `dotnet test` 898 passed, 1 known skip; `node --check hifo.js` clean.
- **Live preview check (Admin):** for 1405/08/03 «استیک سینه مرغ» (pfa 5002005):
  - the breakdown FC% is 38.65%, equal to the fc row;
  - control 38.65%; cost 52,458,982; covered net 135,720,000; «۱ از ۱ روز»;
  - Escape closes the drawer and refocuses the button;
  - the Excel endpoint returns a 9.7 KB xlsx.
  - The file was not opened in desktop Excel.
- **Review fixes (2026-10-26):**
  - **Service guards:**
    - `ControlPct` is null whenever the fc line's FC% is null.
    - `AvgCoveredPrice` needs total qty/net > 0 and covered qty/net > 0, the same guards as `Acc.ToLine`.
    - A covered day with no unit HIFO takes its run's price.
  - **Excel period rows** mirror the ToLine guards: FC%, avg covered price and all-days price give "" when a guard fails, control is "" when FC% is "", and the simple average falls back to "".
  - **Live run prices in Excel:**
    - Day HIFO (E) = `IFERROR(INDEX(runCosts,MATCH(J,runDates,0)),"")`; J holds the day's run date as the same Jalali key the runs table uses (blue input).
    - The runs table gains C «روزهای فروش» = COUNTIF over J.
    - Editing a run price flows to its days and to the period FC%.
  - **Incomplete days:** a «ناقص» tag in the drawer's HIFO cell, and «ناقص — …» in Excel column K.
  - **Notes:**
    - The uncovered-days note lists the dates and says they are excluded from total cost and from covered net sales; they stay in the total row.
    - Count and reason are left to the fc warning when it exists.
    - The incomplete note is added only when the fc warning doesn't already say it.
  - **JS:**
    - `openBreakdown` has a seq guard and a busy state (`aria-busy`) on the clicked button.
    - The drawer opens through the shared `App.openDrawerShell(trigger)`, newly exported from app.js together with `App.closeDrawer`. Every close path (button, backdrop, Escape) restores focus, and the custom keydown handler is gone.
    - The row button is icon-only with `aria-label` and `title` «جزئیات محاسبه».
    - The fc skeleton now has 10 columns.
    - The download name matches the server pattern `hifo-food-cost-{code}-{from}-{to}.xlsx`.
  - **Tests:** 3 new, 16 in total in `HifoDishBreakdownTests`. They cover:
    - a return / full-discount day: FC null, control null, Excel FC empty;
    - an incomplete day;
    - a run-price edit in Excel;
    - the camelCase JSON keys the drawer reads.

    The touched suites pass.

## Plan Change Log

## Review Triage Log

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild90\` -- expected: all pass (1 known skip).
- `node --check wwwroot\pricing\js\hifo.js` -- expected: no errors.

**Manual checks:**
- In the preview, as Admin, for 1405/08/03, open «جزئیات محاسبه» for «استیک سینه مرغ»:
  - the FC% is 38.65%;
  - download the Excel and check it.

### Review pass 1 (2026-10-26) — 4 lenses; verdicts: high 0 · medium 3 · low 17 · false 0 · maybe-false 0

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Net ≤ 0 with covered net > 0: FC «—» but ControlPct/Excel FC show a number | medium | patch | null control when line FC null; Excel guards mirror ToLine |
| 2 | Excel per-day HIFO is a fixed value; sample derives it from the runs table | medium | patch | per-day run date + INDEX/MATCH into runs table |
| 3 | Drawer↔JSON contract untested | medium | patch | serialize controller result, assert camelCase keys |
| 4 | Excel avg price formulas lack the service's >0 guards | low | patch | |
| 5 | Uncovered note says excluded from net sales (only from covered net) | low | patch | wording |
| 6 | Coverage message duplicated (warning + note) | low | patch | drop own note when warning present |
| 7 | Per-day incomplete flag never shown | low | patch | «ناقص» tag in drawer + Excel |
| 8 | Excel runs section lacks days column | low | patch | |
| 9 | Covered day with null unit HIFO written as 0 in Excel | low | patch | use run price |
| 10 | Client filename lacks dates | low | patch | |
| 11 | openBreakdown out-of-order responses / no loading | low | patch | seq + busy |
| 12 | Focus not restored on backdrop close | low | patch | hook shared close |
| 13 | Text button widens table | low | patch | icon button with aria-label |
| 14 | Skeleton still 9 columns | low | patch | 10 |
| 15 | Stale run / checked run not shown per day | low | defer | enhancement |
| 16 | Full report recomputed per click | low | defer | perf |
| 17 | Coverage digits differ Excel vs app | low | reject | cosmetic |
| 18 | No cached values in Excel for previewers | low | reject | ClosedXML limitation; Excel recalcs on open |
| 19 | Optional controller dependency | low | reject | keeps existing constructors/tests compiling |
| 20 | Labels duplicated across C#/JS/tests | low | reject | no harm today |
| 21 | Branch sub-rows have no breakdown; unreachable empty branch | low | reject | top-level rows are the dish; NotFound guards empty |
