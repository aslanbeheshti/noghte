---
title: 'NS Shemroon pricing — HIFO food cost model 2 (evaluation-date HIFO prices × sale-day BOM)'
type: 'feature'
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
context: ['{project-root}/_bmad-output/plan-ns-shemroon-hifo-sepidz-food-cost.md', '{project-root}/_bmad-output/plan-ns-shemroon-hifo-dish-calc-breakdown.md', '{project-root}/_bmad-output/plan-ns-shemroon-hifo-brand-menu.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Model 1 costs each sale day with the HIFO run valid on that day. Management also wants to re-estimate any past period with **today's** raw-material prices, to see what the food cost would be at current prices.

**Approach:** Add a new, teal/green-accented tab «فودکاست ٪ — مدل دوم» on the HIFO page. For a chosen range and an evaluation date ("today"):
- each sale day's dish cost = the BOM valid on **that sale day** × the raw-material HIFO prices of the **evaluation date**;
- day cost = qty × that cost;
- period FC% = Σ day cost ÷ Σ net sales.

This follows the user's workbook section «محاسبات مدل دوم»:
- «HIFO 31 Oct × BOM 1 Oct»;
- «روز 1، bomش چی بوده × قیمت HIFO امروز»;
- «اگر امروز 20ام است و بازه 1–10 را گرفتم، قیمت 20ام را برای BOMها حساب کند».

Worked example: all days at 4,100,000 gives 471,500,000 ÷ 1,118,000,000 = 42.17%.

**Decisions (2026-10-31):**
1. **Evaluation date:** selectable, defaulting to today. The range end must be on or before it.
2. **Price source:** the raw prices come **only** from the saved HIFO run whose date is exactly the evaluation date. If none exists, show a Persian message telling the user to compute and save HIFO for that date first. No fallback.
3. **What the tab shows:**
   - a dish table: qty, net sales, avg price, model-2 unit cost (qty-weighted over days), model-2 FC%, **model-1 FC% for comparison**, and the difference in percentage points;
   - a per-dish «جزئیات محاسبه» drawer and a per-dish Excel, like model 1, with the sale-day BOM date shown per day;
   - brand → menu totals for model 2, using the same effective-dated assignments and the same sales-weighted rule as the brand/menu tab;
   - a tab-level Excel.
4. **Colour:** a teal/green accent for the tab and its KPIs, distinct from model 1's purple.

## Boundaries & Constraints

**Always:**
- **Additive only.** Model 1, HIFO runs, daily pricing and the existing tabs are unchanged.
- **Read-only.** ERP is read-only (GET): one `boms/{date}` call per sale day, and ingredients fetched **once per distinct BOM id/version** and reused across days. Sepidz is read-only.
- **Prices come only from the evaluation-date run.**
  - Raw unit prices are the saved run's raw `HifoPrice` (the MAX of the three), in base units.
  - The rollup uses the sale day's BOM with the same unit conversion, variant rule and cycle handling as the engine, and HIFO's pure-BOM rule (own-stock average ignored).
  - A raw item with no price in that run → the dish/day is incomplete (shown with «ناقص»), the same as HIFO.
- **Coverage:** every sale day with a resolvable BOM and a priced rollup counts. A day whose BOM is missing for that date shows the reason «BOM این روز در ERP نیست» and is excluded, the same as model 1's coverage rule.
- **Same sales basis as model 1:** the same Sepidz item sales, links, branch filter and net definition. Net and qty must equal the fc tab for the same range and branch.
- **Background run:** the computation runs in the background with progress. Range ≤ 93 days. The result is cached in memory for that (range, evaluation date, run id) and not stored in the DB.
- **Roles:** Admin, Finance and Viewer view; Excel and «محاسبه» are for Admin and Finance.

**Never:**
- No writes to ERP or Sepidz.
- No change to model 1 numbers.
- No fallback to an older HIFO run.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Workbook replica | 10 days of the sample; evaluation-date run unit cost 4,100,000; same BOM all days | cost 471,500,000; net 1,118,000,000; FC 42.17%; all 10 days covered | — |
| BOM changes inside the range | days 1–5 BOM v1 (qty 0.2 kg), days 6–10 BOM v2 (0.25 kg); raw price P | days 1–5 cost 0.2P, days 6–10 cost 0.25P; ingredients fetched once per version | — |
| No run on evaluation date | latest run is the day before | Persian message «برای تاریخ … اجرای HIFO ذخیره نشده؛ اول در تب «قیمت مواد اولیه» محاسبه و ذخیره کنید» | 409/400 |
| Range end after evaluation date | to > eval date | 400 Persian | — |
| Raw without price in the run | one ingredient has a null HifoPrice | dish cost counts the priced parts, flagged «ناقص» (same as HIFO) | — |
| BOM missing on a day | no BOM for the dish on day d | day uncovered with a reason; excluded | — |
| Comparison | the same dish in the fc tab | model-1 FC% shown equals the fc tab; difference = model2 − model1 | — |
| Brand/menu totals | assignments as in the brand/menu tab | sales-weighted model-2 FC per menu and brand; the grand total equals the dish total | — |
| Viewer | — | sees the tab; no «محاسبه» / Excel; those APIs return 403 | — |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

**Engine**
- `Application\Pricing\PricingEngine.cs`:
  - `RunAsync` (55): `GetBomsAsync(_o.Date)` at L61, `LoadIngredientsAsync` / `ReadIngredientsAsync` at L203–227 (`GetBomIngredientsAsync(pfaId, _o.Date)`).
  - `SumBom` / `ProductCost` (rollup), `UnitBasis`, `Combine`, cycle handling, and the HIFO lane (the `ComputeHifo` option).
  - Add an **additive** mode in which raw prices come from a supplied map (PfaId → unit price, from the run) and BOMs come from a supplied BOM date. Alternatively, a small rollup helper reusing the same unit and variant rules. Daily pricing and HIFO must stay byte-identical; prove it with tests.
- `Application\Common\ErpDtos.cs` `ErpBom` (L28): Id, Version, ApplyingDate, ProductFeatureApplicabilityId. Cache ingredients by BOM Id.

**Data sources**
- `Application\Hifo\HifoService.cs` `HifoStore`: the saved run by date (`RunDate` is unique) and its raw rows (`HifoPrice`, Unit, Kind).
- `Application\Hifo\HifoFoodCostService.cs` `GetDailyAsync`: per dish/day qty and net, the branch filter, links, and model-1 FC per dish.
- `Application\Hifo\HifoBrandMenuService.cs`: assignments (`MenuOn(pfa, day)`) and the aggregation pattern.
- `Application\Hifo\HifoDishBreakdownService.cs` (+ Excel): the drawer and Excel pattern.

**Run pattern:** `HifoRunService` (background, progress, lock, cleanup) and `PricingRunService`.

**UI:** `wwwroot\pricing\js\hifo.js` tabs (`data-hftab`, `setTab`), the fc and bm tabs as layout references; `index.html` `#hf-tabs`; `css\app.css` (add a teal accent class scoped to the new tab).

**Tests:** `Tests\PricingEngineTests` fixtures: `FakeErpReader` (`.Bom(...)` per date if supported; extend additively), HifoFoodCostTests, HifoBrandMenuTests, HifoDishBreakdownTests.

## Tasks & Acceptance

**Execution:**
- [x] **Engine** (`PricingEngine.cs`, `PricingModels.cs`) -- an additive option for a separate BOM date plus a fixed raw-price map (off by default) -- sale-day BOM × evaluation-date prices with the same rollup rules.
- [x] `Application\Hifo\HifoModel2Service.cs`:
  - validate the range and the evaluation date, and load that exact run (or return the Persian error);
  - read the BOM list per sale day and group days by an identical BOM-version set;
  - roll up the costs per group (ingredients cached per BOM id);
  - join with the per-dish/day sales;
  - return dish lines (incl. the model-1 FC and the delta), per-day rows, brand/menu totals, warnings and progress;
  - an in-memory cache keyed by (range, branch, eval date, run id).
- [x] **API:** `Controllers\HifoModel2Controller.cs` under `api/hifo/model2`:
  - POST run, GET poll and GET result, for Admin and Finance (computing);
  - GET the cached result and the per-dish breakdown, for Admin, Finance and Viewer;
  - Excel (tab and per dish), for Admin and Finance.
- [x] **Excel builders** -- tab Excel (dishes, brand/menu, spec sheet) and per-dish Excel in the model-2 layout of the user's workbook: day, qty, net, HIFO unit (eval date) × BOM date, day cost, day FC, totals, period FC. Tahoma, RTL, live formulas.
- [x] **UI** (`hifo.js`, `index.html`, `css\app.css`) -- a 6th tab «فودکاست ٪ — مدل دوم» with a teal accent:
  - range, evaluation-date (default today) and branch pickers, and «محاسبه» with progress;
  - KPIs: model-2 total FC, model-1 total FC, delta;
  - a dish table with the comparison columns and colour bands;
  - the «جزئیات محاسبه» drawer (per-day BOM date, unit cost, day cost, FC);
  - a brand → menu section;
  - Excel buttons;
  - the missing-run message with a shortcut to the raw-price tab.
- [x] **Tests** (`Tests\PricingEngineTests\HifoModel2Tests.cs`, + `EndpointTableTests`):
  - every matrix row;
  - daily pricing / HIFO output byte-identical with the new option off;
  - one BOM fetch per distinct version;
  - roles;
  - Excel recalculated by ClosedXML with no errors and the FC equal to the service.

**Acceptance Criteria:**
- Given the user's workbook numbers, when reproduced in a test, then the model-2 period FC is 42.17%.
- Given a dish in both tabs for the same range and branch, then qty and net are equal, and model-1 FC% shown in model 2 equals the fc tab.
- Given the existing suite, then everything passes unchanged.

## Implementation Notes

Built on 2026-10-31.
- **Engine (additive, off by default):**
  - New options `PricingEngineOptions.BomDate` (BOM list and ingredients read for this date; null = `Date`) and `FixedRawPrices` (PfaId → unit price; requires `ComputeHifo`, else `ArgumentException`).
  - New partial `PricingEngine.FixedPrices.cs`. With a fixed map, a `FixedPriceSource` reads nothing: no last price, kardex, stock, invoices or own-walk.
  - `RawCost` → `FixedRawCost`: candidate PFAs priced from the map (positive values only), then the same `Combine` multi-variant rule. No price → `IncompleteHifo` + `HifoWarnings.NotInFixedRun`.
  - The BOM rollup, unit conversion, cycle rule and pure-BOM HIFO lane are the existing code. New `HifoSources.Fixed = "run"`.
  - Only 3 lines of `PricingEngine.cs` changed (the source pick, `BomDay` at the 2 BOM reads, the `RawCost` guard). With the options null, output is identical: a test compares JSON, and the existing suite passes unchanged.
- **Service (`Application\Hifo\HifoModel2Service.cs`):**
  - `CheckAsync` errors:
    - 400: from > to, > 93 days, eval date after today, range end after eval date.
    - 409 + `NoRun`: no run saved exactly on the eval date, with the plan's Persian text. No fallback.
  - `ComputeAsync`:
    - raw prices = the eval run's rows with `HifoSource != bom` and `HifoPrice > 0`;
    - sales = `HifoFoodCostService.GetDailyAsync`, the same query, so qty, net and model-1 FC% are the fc tab's;
    - one `boms/{date}` per sale day, at most 4 in parallel;
    - days grouped by identical picked-BOM set (pfa:id:version, same pick rule as `Ingest`), one engine run per group with `BomDate` = the group's first day;
    - a caching `Model2ErpReader` reads ingredients once per BOM id and products, PFAs and conversions once.
  - **Day coverage:** no BOM row for the dish that day → «BOM این روز در ERP نیست». Price null/≤0 → «اجزای BOM این روز در اجرای HIFO روز ارزیابی قیمت ندارند». An incomplete rollup counts the priced part, tagged «ناقص».
  - **Line rules** mirror `Acc.ToLine`:
    - unit cost = Σcost ÷ Σcovered qty;
    - FC% = R2(Σcost ÷ Σcovered net × 100);
    - totals round cost to 2 decimals before the %, as the fc tab;
    - delta = m2 − m1 in percentage points.
  - **Brand → menu:** `HifoBrandMenuService.ReportAsync` runs on a fixed `IHifoFoodCostService` adapter that feeds model-2 day rows, so the assignments and weighting rules are the same code. Model-1 reason/warning texts are rewritten to model-2 texts. The grand total equals the dish total (test).
  - **Breakdown:** «price sets» = distinct (dish BOM id, unit cost) over covered days, labelled «BOM {Jalali applying date} v{version}».
- **Run/cache:**
  - `HifoModel2RunService` (singleton): background job with progress, at most 2 concurrent, the same query deduplicated.
  - Result cached in memory for 3 h (max 30) keyed by (from, to, branch, eval date, run id). Nothing goes to the DB.
  - «محاسبه» always recomputes. GET result/dish serve only the cache (404 `notComputed` otherwise).
  - A replaced run gets a new id, so the old cache no longer matches.
- **API (`HifoModel2Controller`, `api/hifo/model2`):**
  - Admin/Finance: `POST runs`, `GET runs/{id}`, `GET runs/{id}/result`, `GET excel`, `GET dish/{pfaId}/excel`.
  - Admin/Finance/Viewer: `GET result`, `GET dish/{pfaId}`, `GET options` (branches + saved run dates).
- **Excel (`HifoModel2Excel.cs`):**
  - Tab Excel: «فودکاست مدل دوم» (inputs blue; avg price, unit cost, FC%, delta and totals are live formulas), «برند و منو» (FC% formula), «مشخصات».
  - Per-dish Excel «مدل دوم»:
    - price-set table (unit cost input, days via COUNTIF);
    - daily table where the unit cost = INDEX/MATCH on the BOM key, plus BOM date and model-1 unit cost;
    - period rows incl. control, model-1 FC and delta;
    - notes.
  - Tahoma, RTL, teal header, `FullCalculationOnLoad`.
- **UI:**
  - A 6th tab «فودکاست ٪ — مدل دوم» with a teal accent (`--m2` tokens, `.m2` scope).
  - Controls: range, eval date (default today) and branch; «محاسبه» (`data-m2w`, hidden for Viewer) with a progress poll; «نمایش نتیجه‌ی محاسبه‌شده» for every role; Excel.
  - The missing-run box has a «رفتن به قیمت مواد اولیه» shortcut that pre-fills `#hf-date`.
  - KPIs: m2 total, m1 total, delta, dishes.
  - Dish table: m2/m1 FC%, delta and colour bands. Brand → menu expandable table with a match hint. A «جزئیات محاسبه» drawer with an Excel button.
- **Tests:**
  - `HifoModel2Tests`: 22 methods / 29 cases, covering every matrix row, engine off = identical JSON, fixed-price engine rules (conversion, semi, incomplete), one ingredient fetch per version, one BOM list per sale day, no price reads, Excel recalculation (no errors, FC = service, inputs drive results), cache and background job, roles, and front-end source checks.
  - Also a new `EndpointTableTests.HifoModel2_Routes…`.
  - `FakeErpReader` extended additively (`BomsByDate`, `DatedBom`, `NoBomsOn`, call logs).
- **Verification:** full `dotnet test` 929 passed, 1 known skip; `node --check hifo.js` clean. The manual live check against the real ERP (preview as Admin) was **not** run: no Admin credential or live session was available to the agent.
- **Review fixes (2026-10-31):**
  - **Engine errors:**
    - Only `PricingEngine.NoBomsMessage` (a new constant, same text) counts as «no BOM».
    - Other engine errors are logged as a type-only warning. The affected days get «محاسبه‌ی بهای این روز با خطا روبه‌رو شد», and a result warning names the days.
    - Fatal ERP errors and cancellation still fail the job.
  - **Bought-in finals:** a final item with no BOM that day but a positive non-BOM price in the eval run is costed at that price. The day carries «قیمت مستقیم از اجرای HIFO» (drawer, breakdown price set, Excel).
  - **Like-for-like:**
    - `ComparableModel2Pct`, `ComparableModel1Pct` and `ComparableDelta` (+ `ComparableDishCount`) cover dishes with an FC in both models.
    - When the two covered sets differ, a warning is added.
    - Shown in the KPIs («اختلاف روی غذاهای مشترک») and the Excel spec sheet.
  - **Cache key** now adds a data stamp (`StampAsync`):
    - max `FetchedAt` and row count of Sepidz item sales;
    - max `UpdatedAt` and count of item maps;
    - max `CreatedAt` and count of menu assignments;
    - type codes and `MultiVariantRule`.

    `ComputedAt`/`ComputedBy` are shown in the UI and the spec sheet.
  - **Timeout and cancellation:**
    - 30-minute CTS per job, passed to `ComputeAsync` and to every `Model2ErpReader` call. Shared fetches use the job token; callers wait with their own.
    - A timeout fails the job with a Persian message.
    - If the eval-date run id changed since Start → `RunReplacedMessage`.
  - **Jobs:**
    - `FinishedAt` is set before `Status`.
    - Cleanup measures age from `FinishedAt ?? StartedAt` and never evicts Running jobs, unless they are older than timeout + retention.
    - The busy error is `BusyMessage` (409).
  - **Reader:** null or faulted ingredient fetches are removed from the cache, so the next group retries.
  - **Mixed reasons:** the reason and the warning list each cause with its day count when there is more than one.
  - **Options:** return all saved run dates.
  - **Engine:** a multi-variant raw item with only some candidate PFAs priced is incomplete, with `HifoWarnings.SomeVariantsNotInFixedRun`.
  - **Excel:**
    - derived values are black (only qty, net and price-set unit cost are blue);
    - the brand grand total is `SUM` over the brand and «تخصیص‌نشده» rows;
    - delta is in percentage points (`+0.00" واحد"`);
    - the spec sheet adds the like-for-like delta, coverage, linked/unlinked net, days without BOM and computed at/by.
  - **JS:**
    - unassigned dishes are null-guarded;
    - FC% shows 2 decimals;
    - Excel names match the server (range + eval date) and use the last result's own parameters;
    - computed at/by and the like-for-like KPI are shown.
  - **Tests:** 11 new in `HifoModel2Tests` (brand/menu wording, Start reuse and limit → 409, engine-failure warning, bought-in item, like-for-like, mixed reasons, ingredient retry, cleanup, cache stamp, run replaced, partial variants); 3 existing ones adjusted (stamp in the run-service test, delta in points).
  - **Result:** model-2/endpoint suites 53/53; the `Hifo|PricingEngine` filter (the whole test assembly) 940 passed, 1 known skip; `node --check` clean.

## Plan Change Log

## Review Triage Log

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild95\` -- expected: all pass (1 known skip).
- `node --check wwwroot\pricing\js\hifo.js` -- expected: no errors.

**Manual checks:**
- In the preview, as Admin, against the real ERP (read-only):
  - compute and save HIFO for today if missing;
  - run model 2 for 1405/08/01–1405/08/05 with eval date today;
  - check «استیک سینه مرغ» against the drawer, and compare with model 1;
  - export Excel.

### Review pass 1 (2026-10-31) — 4 lenses; verdicts: high 0 · medium 8 · low 13 · false 2 · maybe-false 0

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | catch(PricingException) hides real engine failures as «no BOM» | medium | patch | catch only the no-BOM case; log + warn otherwise |
| 2 | Final items without a BOM (bought-in) never covered though run has their price | medium | patch | cost them from the run's own price, reason distinct |
| 3 | Total delta compares different covered sets | medium | patch | like-for-like total over dishes covered in both + warning |
| 4 | Cache key ignores sales/maps/assignments/settings changes | medium | patch | data stamp in key; show ComputedAt/By |
| 5 | No timeout/cancellation; hung ERP holds a slot forever | medium | patch | 30-min CTS through reader |
| 6 | Cleanup by StartedAt purges long jobs at finish; Succeeded before FinishedAt | medium | patch | |
| 7 | Ingredient cache keeps null/faulted results | medium | patch | don't cache failures |
| 8 | Run reuse / concurrency limit / brand-menu reason rewrite untested | medium | patch | verification-gap |
| 9 | Mixed no-BOM/no-price days reported as one reason | low | patch | |
| 10 | Multi-variant raw partially priced not flagged incomplete | low | patch | |
| 11 | unassigned.dishes null → JS TypeError | low | patch | |
| 12 | Excel: derived cells styled as inputs; brand grand total hardcoded; delta format % vs points | low | patch | |
| 13 | Client Excel names drop range/eval date | low | patch | |
| 14 | Run replaced mid-compute | low | patch | assert runId |
| 15 | Options only latest 60 runs | low | patch | return all run dates |
| 16 | Table shows 1 decimal (42.2) while model is stated as 42.17 | low | patch | 2 decimals in model-2 tab |
| 17 | Group key spans every BOM in ERP → many groups | low | defer | perf; dependency-closure key |
| 18 | Tab Excel lacks coverage/linked sales/computed-at | low | patch | add to spec sheet |
| 19 | JS behaviour source-string tested only | low | defer | no JS runner |
| 20 | Unordered run lookup | false | reject | unique index on RunDate |
| 21 | branchId not facility-scoped | false | reject | pricing panel is central; same as fc tab |
