---
title: 'NS Shemroon dashboard — «بهای تمام‌شده و فودکاست» chart (price, HIFO cost, FC% model 1/2)'
type: 'feature'
ticket: ''
baseline_revision: 'NO_VCS'
created: '2026-11-03'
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

**Problem:** The dashboard has no view of dish selling price against HIFO cost and food cost % over time. Today the user has to open the HIFO tabs, which show one period aggregate per dish, and compare by hand.

**Approach:** Add a dashboard card «بهای تمام‌شده و فودکاست».

**Filters:**
- **Period:** a Jalali month, or from–to.
- **Dishes:** type-to-search multi-select. Empty means all linked dishes, sales-weighted.
- **Branches:** multi-select checkboxes. Empty means all branches.

**Charts, per sale day of the range:**
- **Column chart:** selling price and HIFO cost per unit as columns, with FC% model 1 and model 2 as lines.
- **Trend chart:** the same four series as lines.
- **Month selected:** the x-axis always runs from day 1 to the month's last day, and days with no sales are gaps.

**Formulas (reused, not re-implemented):**
- **Price** = Σnet ÷ Σqty.
- **HIFO cost/unit** = Σqty×HIFO ÷ Σcovered qty.
- **FC% model 1** = Σqty×HIFO ÷ Σcovered net × 100, using the latest saved HIFO run on or before each day (as in the «فودکاست ٪ (سپیدز)» tab).
- **FC% model 2** = model 2's day cost ÷ covered net × 100, using the saved HIFO run of the range end date × the BOM valid on each sale day (as in the «مدل دوم» tab).
- If no run is saved exactly on the end date, the model 2 series is empty, with a note pointing to «قیمت مواد اولیه» (single day or «بازه»).

User decisions, 2026-11-03:
- No dish selected = all dishes.
- Model 2 uses the run of the range end date.
- Branch filter is a multi-select.
- Model 2 on the dashboard: model 1 draws immediately. If a cached model 2 result exists for the same filters, it is drawn too; otherwise a «محاسبه‌ی مدل دوم» button starts the job with a progress bar and the series is added when it finishes. (2026-11-03, option الف)

## Boundaries & Constraints

**Always:**
- **Additive only (memory feedback-no-breaking-renames):**
  - new optional query fields;
  - new endpoint(s);
  - new JS and HTML;
  - existing endpoints, JSON and Excel stay identical when the new fields are absent.
- **Single source for formulas:** day values come from `HifoFoodCostService.GetDailyAsync` rows (model 1) and `HifoModel2Service`'s per-day rows (model 2), summed across dishes and branches. No second formula path.
- **Roles:** same visibility as the food cost tabs. Admin, Finance and Viewer see the card. Warehouse does not: the card is hidden and the endpoint returns 403.
- ERP and Sepidz are read-only. Reply in Persian.

**Never:**
- Changing FC% semantics, coverage rules or run selection.
- Writing to ERP.
- Starting model 2 jobs automatically on every dashboard load. Model 2 is heavy: ERP BOM reads per day and engine runs.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| All dishes, month | Mehr 1405, no dish or branch filter | 30 x-points; the 4 series are sales-weighted over all linked dishes | — |
| Dish + branch filter | 2 dishes, 2 branches | Only those dishes' sales in those branches | — |
| Day with no sales | a day inside the month | A gap in every series (null, not 0) | — |
| Day not covered | sales exist, no HIFO run on or before that day | Price is shown; cost and FC% are null that day | — |
| No run on end date | model 2 | Model 2 series is empty, with the Persian note | — |
| Range too long | > 93 days | Model 1 works; model 2 note says the range is too long for model 2 | — |
| Invalid range | from > to, or to > today | 400 with a Persian message | Toast |
| Warehouse role | GET endpoint | 403; card hidden | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Application/Hifo/HifoFoodCostService.cs`:
  - `FoodCostQuery` (:14) has a single `int? BranchId`.
  - `GetDailyAsync` (:169) returns `FoodCostDayRow` (:108: PfaId, Day, Quantity, NetSales, CoveredQuantity, CoveredNet, HifoCostTotal, Covered) through `BuildAsync` (:175).
  - Branch map (:181) and branch filter (:191); run per day (:198-206); weighting (:418-426); 366-day cap (:140).
- `Application/Hifo/HifoModel2Service.cs`:
  - `Model2Query` (:16) has a single BranchId. `CheckAsync` (:294) returns 409 with NoRunMessage (:290). There is a 93-day cap (:224).
  - `ComputeAsync` (:310) returns `Model2Line.Days` → `Model2DayRow` (:42: Date, DayCost, CoveredNet, CoveredQuantity, FoodCostPct), which is [JsonIgnore].
  - `HifoModel2RunService` (:836) runs jobs. Its cache key (:857) is from|to|branch|eval|runId|stamp.
- `Controllers/HifoFoodCostController.cs` (Viewer GET pattern :48-50) and `Controllers/HifoModel2Controller.cs` (POST runs :77, GET runs/{id} :95, GET result :112).
- `Controllers/DashboardController.cs`: roles include Warehouse, so the new endpoint must not inherit the class roles.
- `wwwroot/pricing/index.html`: `#v-dashboard` (:97); `#d-sales` card (:111-150) is the template; `.hf-ms` multi-select markup (:353-358).
- `wwwroot/pricing/js/app.js`:
  - `dashMonths` / `dashMonthOf` / `dashRangeBar` (:269-300);
  - DS state and `dsPeriodRange` (:3238-3251);
  - `dsChart` uses `UI.comboChart` (:3365);
  - `lineChart` wraps `UI.areaChart` (:2820).
- `wwwroot/shared/js/ui.js`:
  - `UI.areaChart` (:348) is multi-series;
  - `UI.comboChart` (:433) is bars plus ONE line; extend it additively to accept `lines[]`;
  - `UI.palette`.
- `wwwroot/pricing/js/hifo.js`: `winChecked` / `winSummary` (:110-117) are hard-wired to #hf-rwin. Don't change them; write a small generic multi-select helper.
- `wwwroot/pricing/js/jalali.js`: `J.jMonthLen`, `J.jToIso`, `J.isoToJ`, `J.JM`.
- Tests: `HifoFoodCostTests.cs`, `HifoModel2Tests.cs`, `DashboardTests.cs`, `EndpointTableTests.cs` (route and role list).

## Tasks & Acceptance

**Execution:**
- [ ] `Application/Hifo/HifoFoodCostService.cs` -- Add optional `BranchIds` (list) and `PfaIds` (list) to `FoodCostQuery`.
  - Apply them where BranchId and the item→PFA filter are applied.
  - Null or empty means today's behaviour exactly.
  - Add a static helper that sums `FoodCostDayRow`s per Day into a `CostTrendPoint` (date, qty, net, price, hifoUnit, fc1). It uses the existing weighting formulas, extracted for reuse rather than copied.
- [ ] `Application/Hifo/HifoModel2Service.cs` -- Pass the same optional BranchIds/PfaIds through `Model2Query.ToFoodCost()` and include them in the cache key. Expose per-day sums: day cost ÷ covered net for model 2 across lines.
- [ ] `Application/Hifo/CostTrendService.cs` (new) -- `GetAsync(from, to, branchIds, pfaIds)`:
  - Build points for every calendar day from..to, with nulls for days without data.
  - Attach model 2 values from the cached result when it is available, per the model 2 decision (cache, or button-started job).
  - Return `model2Status`: ok, noRun, tooLong, notComputed, or running, with a Persian note.
- [ ] `Controllers/HifoCostTrendController.cs` (new, `api/hifo/cost-trend`) -- `GET ?from&to&branchIds&pfaIds` for Admin, Finance and Viewer. A model 2 start endpoint, for the «محاسبه‌ی مدل دوم» button, reuses `HifoModel2RunService`.
- [ ] `wwwroot/shared/js/ui.js` -- `UI.comboChart` accepts an optional `lines[]` (two % lines). The single-`line` callers are unchanged.
- [ ] `wwwroot/pricing/index.html` + `wwwroot/pricing/js/app.js` -- Add the `#d-cost` card after `#d-sales`, hidden for Warehouse.
  - Month select / from–to, reusing `dashRangeBar`.
  - Dish type-ahead multi-select: input plus a checkbox list from linked dishes, with chips.
  - Branch `.hf-ms` multi-select.
  - Column chart (comboChart: price and cost bars, FC1/FC2 lines) and trend chart (areaChart with 4 series; money and % series get separate axes, or %-only lines with money shown in tooltips).
  - Legend, the model 2 note, and a small summary row with period values.
- [ ] Tests -- `CostTrendServiceTests.cs`: matrix rows, BranchIds/PfaIds filtering equals the sum of single-branch runs, gaps as nulls, and the existing single-BranchId results unchanged. Update `EndpointTableTests` for the new routes.

**Acceptance Criteria:**
- Given one dish and one branch for a month, when compared with the «فودکاست ٪ (سپیدز)» tab for the same filters, then the period FC% model 1 matches to 0.01.
- Given a month whose end date has a saved HIFO run, when model 2 is computed, then each day's FC% matches that dish's day in the «مدل دوم» breakdown.

## Implementation Notes

- 2026-11-03: implemented. Endpoints: `GET api/hifo/cost-trend?from&to&branchIds=1,2&pfaIds=…` (Admin/Finance/Viewer), `POST api/hifo/cost-trend/model2` (Admin/Finance, same roles as the model 2 tab's «محاسبه»). Progress is polled through the existing `GET api/hifo/model2/runs/{id}`.
- Model 2 query is normalized: one branch becomes `BranchId`, so it shares the model 2 tab's cache key. With no new filters, the cache key is byte-identical to before. `IHifoModel2RunService.Running(...)` was added as a default interface method.
- Trend chart: uses `UI.comboChart` with `bars: []` and `lines[]`. Money lines (`money: true`) go on the right axis and % lines on the left, not `areaChart`.
- Current month: the request's `to` is clamped to today, and the client pads the axis to the month's last day with gaps.
- With `PfaIds`, unlinked items still appear in `Unlinked` (metadata only); only linked dishes are filtered.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-04)

**Verdict counts:** high 0, medium 4, low 17, false 1, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Period FC1/FC2 re-summed from days can differ from the tab totals (zero or negative net dishes) | medium | patch | Tab totals exclude lines with null FC; derive Period from the result totals, plus a test |
| 2 | Model 2 button posts live, not displayed, filters | medium | patch | `dcStartModel2` uses `DC.selB`/`DC.selD` with `DC.r0`; post the displayed filters |
| 3 | Viewer stuck on «running» | medium | patch | Polling is gated by `dcCanRun`; re-fetch cost-trend on a timer |
| 4 | Current month: model 2 eval date = today, so usually noRun | medium | patch | Note names the eval date and how to save it; eval-date semantics follow the frozen decision («run of the range end date») |
| 5 | Custom range end after today → 400; no from>to check on the client | low | patch | Clamp as month mode does |
| 6 | loadDashCost stale render / poll timer not cleared on error | low | patch | Trivial |
| 7 | POST model2 ids ≤ 0 silently dropped | low | patch | Match the GET validation |
| 8 | StartModel2 non-PricingException → raw 500 | low | patch | Catch, log, Persian message |
| 9 | Multi-branch note uses singular «شعبه» | low | patch | Wording |
| 10 | Tooltip reason for missing HIFO often wrong | low | patch | Neutral wording |
| 11 | UnlinkedNetSales ignores the dish filter | low | patch | Skip when PfaIds is set |
| 12 | Real `HifoModel2RunService.Running` untested | low | patch | Verification-gap lens, pre-verified |
| 13 | FilterKey branch vs dish separation untested; hard-coded 93 in a test | low | patch | Add tests |
| 14 | Model 2 multi-BranchIds compute and BranchTitle untested | low | patch | Lens said defer; cheap, so added |
| 15 | comboChart refactor checked only by source text | low | defer | No JS test harness; manual browser check of the sales chart done at verification |
| 16 | Card loads on every dashboard visit (no lazy load or cache) | low | defer | Performance; not a defect today |
| 17 | Dish-only filters recompute model 2 instead of filtering cached Dishes; cache eviction | low | defer | Optimisation |
| 18 | Model2Result doesn't record BranchIds/PfaIds | low | defer | Only matters for future exports of cached results |
| 19 | No limit on id counts / unknown ids return an empty card | low | reject | Unknown ids give an honest empty result; ids come from the server's own lists |
| 20 | Client/server clock skew around midnight | low | reject | Both use Tehran today; rare, and the user retries |
| 21 | CheckAsync status other than 400/409 mapped to 400 | low | reject | CheckAsync only returns 0/400/409 |
| 22 | `ToLine` FoodCostPctOf may now return null | false | reject | Lines 493-500 already return early when covered qty/net ≤ 0; equivalent |
| 23 | dashRangeBar not reused; trend uses comboChart, not areaChart | low | reject | The plan allowed separate axes; behaviour meets the intent |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild45\'` -- expected: all pass, 1 known skip
- `node --check` on app.js, ui.js, hifo.js -- expected: clean

**Manual checks:**
- Preview `ns-shemroon-pricing` dashboard: Mehr/Aban 1405, all dishes, then one dish and two branches. Day 1..N axis, gaps, and the model 2 note or series. Check as admin; Warehouse has no card.
