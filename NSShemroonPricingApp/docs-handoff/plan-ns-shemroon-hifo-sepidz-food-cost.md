---
title: 'NS Shemroon pricing — HIFO food cost % per dish vs Sepidz selling price'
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
context: ['{project-root}/_bmad-output/plan-ns-shemroon-hifo-chosenprice-cogs.md', '{project-root}/_bmad-output/plan-ns-shemroon-sepidz-sales.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** The HIFO module gives a conservative cost for every final product, but management cannot yet see what share of each dish's selling price that cost is.

**Approach:** Add a new tab to the «بهای تمام‌شده HIFO» page.
- Each dish (final product) is linked to its selling item in Sepidz.
- Its selling price is taken from Sepidz sales.
- Food cost % = HIFO cost ÷ selling price × 100, shown per dish.

Brand/menu assignment and per-menu/brand food cost % come in a later phase.

**Decisions (2026-10-25):**
1. **Selling price source:** Sepidz's per-item sales report («خلاصه فروش به تفکیک کالا», `POST api/SaleReview/ItemSalesSummaryList`), fetched automatically and read-only.
2. **Daily comparison:** each day is compared with that day's Sepidz selling price. For any period, the selling price is the average actual selling price = net dish sales ÷ quantity sold, without VAT, service or delivery.
3. **Branches:** one selling price per dish across all branches, quantity-weighted, plus a per-branch breakdown.
4. **Linking dishes:** the app suggests a Sepidz item → final product (PFA) link by normalised name or code; Admin confirms or edits it once, and it is remembered.
5. **Units:** each dish is computed in its own unit (عدد or کیلوگرم), with no portion conversion.
6. **HIFO cost per day:** use the latest saved HIFO run on or before that day; the table shows which run date was used.

## Boundaries & Constraints

**Always:**
- **Additive only:** new tables, tab, APIs and files. No change to existing Sepidz branch sales, the sales comparison, HIFO runs, or daily pricing.
- **Sepidz is read-only.** Only new report/lookup endpoints are added to `AllowedEndpoints`, using the existing login and single-session discipline.
- **ERP is untouched.**
- **Live discovery first.** The first implementation step is one live, read-only Sepidz call (column metadata + one day for one branch) to confirm the field names, the gross/net meaning and cancelled-invoice handling. The parser and the net-sales formula follow what that call shows. If the report is not permitted for the report user, stop and report to the user.
- Cancelled invoices are excluded.
- Food cost % is shown only when the dish has a confirmed link, a HIFO price on or before the day, and qty > 0 with net sales > 0. Otherwise the row shows the reason.
- **Access:**
  - Admin, Finance and Viewer view.
  - Admin and Finance fetch Sepidz item sales.
  - Only Admin confirms or edits links.

**Never:**
- No writes to Sepidz or ERP.
- No brand or menu.
- No change to HIFO computation.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Day food cost | HIFO 400,000; day: qty 10, net 6,000,000 | price 600,000; FC% 66.7 | — |
| Period, two branches | A: 10 / 6,000,000, B: 30 / 15,000,000; HIFO 400,000 | weighted price 525,000; FC% 76.2; per-branch rows 66.7 and 80.0 | — |
| HIFO run fallback | day 08/05, saved runs 08/03 and 08/06 | uses 08/03 and shows «HIFO از ۱۴۰۵/۰۸/۰۳» | — |
| No HIFO run on/before day | earliest run after the day | FC% «—», reason «اجرای HIFO پیش از این روز نیست» | — |
| Unlinked Sepidz item | sold but no confirmed link | listed under «اتصال‌نشده» with a suggestion | — |
| Linked dish, HIFO null/incomplete | — | FC% shown with an «ناقص» tag if a price exists; «—» if null | — |
| Zero quantity / net ≤ 0 | — | FC% «—» | — |
| Sepidz unavailable / no permission | — | Persian error; nothing stored for that day | existing Sepidz error mapping |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

**Sepidz**
- `Infrastructure\Sepidz\SepidzClient.cs`:
  - `AllowedEndpoints` (L46-55); add `POST SaleReview/ItemSalesSummaryList` and `GET SaleReview/GetItemSaleSummaryModelInfo`.
  - The `BranchSaleComparison` call (L236-309) shows the `FillFilters` Kendo body, paging and the `{Data, TotalPage}` parse.
  - `SendAsync` (L398) enforces the allow-list.
- `Application\Sepidz\SepidzContracts.cs` holds `ISepidzClient` and the DTOs.
- `Application\Sepidz\SepidzSalesService.cs`:
  - `FetchRangeAsync` (L94): at most 93 days; the pattern for the item-sales fetch.
  - `UpsertDayAsync` (L127): idempotent per day.
  - `SepidzBranchMaps` maps Sepidz branches to app branches. The unmapped and ignored branches («دفتر مرکزی», «سهیل», «حکیمیه») are skipped.
- `Application\Sepidz\SepidzBranchMatcher.cs` `Normalize` (L25) is reused for dish names.
- `Infrastructure\BackgroundJobs\SepidzNightlyService.cs` and `SepidzFetchRunner` (a global lock): the item fetch runs inside the same lock.
- **Live bundle reference:**
  - File: scratchpad `sepidz-js\main.575.js`, ~L114944 (template), L116129 (`FillFilters`), L116250 (consts).
  - Shared filters: `BranchIds` as `{Operator:"contains", Value:[id]}`, plus `IncludeCancelled`.
  - Rows carry `Number`, `ItemTitle`, `ItemQuantity`, `UnitPrice`, `TotalPrice`, `TotalDiscount`, `TotalTax`, `TotalService`, `TotalPriceInclServiceInclTax`.

**HIFO**
- `Application\Hifo\HifoService.cs` and `HifoStore` (`ListAsync`/`GetAsync`); `HifoRunItem` final rows (Kind=final, HifoPrice, Unit, Incomplete).
- `Controllers\HifoController.cs`, `api/hifo`.
- `wwwroot\pricing\js\hifo.js`: tabs `#hf-tabs` / `data-hftab` / `setTab` (L60), panels `#hf-p-*`, the `[data-hfw]` write-gating.

## Tasks & Acceptance

**Execution:**
- [x] **Live read-only discovery.** Write a small dev-only probe (a test-excluded console or temporary code path, removed afterwards) that logs in with the stored report user, calls `GetItemSaleSummaryModelInfo` and one day / one branch of `ItemSalesSummaryList`, and logs out. Record the field names, the net formula and the cancelled flag in Implementation Notes. Store no secrets and log no credentials.
- [x] `SepidzClient.cs`, `SepidzContracts.cs` -- the two allowed endpoints and `GetItemSalesAsync(fiscalYear, date, branchId)` with paging -- data source.
- [x] `Domain\Entities\SepidzItemSale.cs`, `SepidzItemMap.cs`, `AppDbContext.cs`, migration `…_SepidzItemSales` -- new tables:
  - Item sales: day × Sepidz branch × item number, with title, qty, gross, discount, tax, service, net, fetched at/by. Unique on (date, branch, item).
  - Item map: Sepidz item number/title → PfaId, plus confirmed/ignored flags and source, updated at/by.

  Purpose: storage.
- [x] `Application\Sepidz\SepidzItemSalesService.cs` -- fetch a range (≤ 93 days, idempotent per day, skipping unmapped branches, within the existing fetch lock); an optional nightly step after branch sales; suggestions for unlinked items via `Normalize` against HIFO final titles and codes -- import.
- [x] `Application\Hifo\HifoFoodCostService.cs` -- for a date range:
  - per dish: qty-weighted price, the HIFO from the latest saved run on or before each day (cost weighted by qty for a period), FC%, the HIFO run date(s), and reasons;
  - a per-branch breakdown;
  - the unlinked list;
  - Excel.

  Purpose: calculation.
- [x] `Controllers\HifoController.cs` (or a new `HifoFoodCostController`) -- `GET api/hifo/food-cost?from&to&branchId`, `POST api/hifo/food-cost/fetch` (Admin, Finance), `GET`/`PUT api/hifo/item-maps` (PUT Admin only), and Excel -- API.
- [x] `wwwroot\pricing\index.html`, `js\hifo.js`, `css\app.css` -- a 4th tab «فودکاست ٪ (سپیدز)» with:
  - a Jalali range picker and «دریافت فروش کالا از سپیدز»;
  - a dish table (qty, net sales, avg price, HIFO, FC%, HIFO run date, warnings) with per-branch expansion;
  - an «اتصال کالاهای سپیدز» panel (suggestion, confirm, edit, ignore; Admin);
  - Excel; paging and search; Davur RTL.
- [x] `Tests\PricingEngineTests\HifoFoodCostTests.cs` (+ `EndpointTableTests`) -- every matrix row, the fake Sepidz handler for the new endpoints, idempotent re-fetch, unmapped-branch skip, the allow-list rejecting other paths, and the role gates -- proof.

**Acceptance Criteria:**
- Given confirmed links and a fetched day, when the tab is opened for that day, then FC% equals HIFO ÷ (net ÷ qty) × 100 for each linked dish.
- Given the existing suite, when it runs, then the Sepidz branch sales, sales comparison and HIFO tests pass unchanged.
- Given a Viewer, then they can view the tab but see no fetch or link-edit controls, and those APIs return 403.

## Implementation Notes

Built on 2026-10-25.
- **Live discovery (1405/08/02 = 2026-10-24, Sepidz branch 2 «قائم», read-only, dev-only probe since deleted):**
  - `GetItemSaleSummaryModelInfo` and `ItemSalesSummaryList` are both permitted for the report user.
  - Row fields: `Number` (Sepidz item code), `ItemTitle`, `GoodsCode` (warehouse code; often differs from `Number`, e.g. لیموناد 5008002 / 5009002), `ItemQuantity`, `UnitPrice`, `TotalPrice`, `TotalDiscount`, `TotalTax`, `TotalService`, `TotalShippingCost`, `PayableTotal`, `TotalPriceInclServiceInclTax`, plus `Kpi*` day totals. Response `{Data, TotalPage (= row count), AggregatesInfo}`.
  - `TotalPrice` = UnitPrice × qty (gross, before discount); `TotalPriceInclServiceInclTax` = TotalPrice − TotalDiscount + TotalService + TotalTax; `PayableTotal` also carries the allocated shipping.
  - **Net = TotalPrice − TotalDiscount** (as expected). Check: Σ item net for the day = 1,685,775,750 = the stored branch NetSales (Payable − Tax − Shipping) exactly.
  - `IncludeCancelled=false` excludes cancelled invoices (`true` added 1 invoice / 1 item / 1,010,000). `BranchIds` `contains` `[id]` filters to one branch. The client always sends `IncludeCancelled=false`.
- **Storage:** `SepidzItemSales` (unique date × Sepidz branch × item number; NetSales stored, = gross − discount) and `SepidzItemMaps` (key = Sepidz item number; PfaId + Confirmed/Ignored/Source code|name|manual|none). The app branch is **not** stored on item sales; it is read from the current `SepidzBranchMaps` at report time, so a mapping edit applies retroactively without touching the existing Sepidz service. Migration `20261025114500_SepidzItemSales` (2 new tables only), applied to the local dev DB. Handoff SQL not regenerated.
- **Fetch:** per day, all mapped branches are read first and then upserted together, so a Sepidz error leaves that day unstored. Duplicate rows of one item are summed. Runs inside the same `SepidzFetchRunner` instance and lock (`ISepidzItemFetchRunner`; jobs carry `Kind=items` and a separate `LatestItems`). Nightly: after a successful branch fetch of yesterday, the item fetch runs (only when the item service is registered).
- **Suggestions:** among final products of the latest saved HIFO run: GoodsCode = ERP code, then Number = ERP code, then unique normalized title. Confirm keeps the code/name source; any other edit is «دستی». A link can point to any PFA present in a saved HIFO run.
- **Calculation:** price = Σnet ÷ Σqty; per day the HIFO run is the latest saved on/before the day; FC% = Σ(qty×HIFO) ÷ Σnet over the days that have a HIFO price (identical to period HIFO ÷ price of those days). If only some days have HIFO, FC% covers those days and the row carries a warning; «میانگین قیمت فروش» shows all days. FC% rounded to 2 decimals (UI shows 1). Reasons: no run / not in run / no price / zero-or-negative sales.
- **API (new `HifoFoodCostController`, route prefix `api/hifo`):** `GET food-cost` (Admin/Finance/Viewer); `GET food-cost/excel`, `POST food-cost/fetch`, `GET food-cost/fetch/{id}`, `GET food-cost/fetch/latest` (Admin/Finance); `GET item-maps` (all three); `PUT item-maps` and `GET item-maps/candidates` (Admin). Excel follows the HIFO precedent (Admin/Finance only).
- **Existing tests touched (inventory assertions only):** `SepidzTests.OnlyAllowedEndpoints_AreCalled_AndNoWrites` now expects 9 endpoints, the item-sales POST and `GetItemSalesAsync`; `EndpointTableTests.Hifo_Routes_…` now filters to `HifoController` (the new PUT lives on the new controller). No behaviour assertion changed.
- **Verification:** `dotnet test` 830 passed, 1 known skip (34 new in `HifoFoodCostTests`, 1 new route test); `node --check hifo.js` clean.
- **Live check (2026-10-25):** fetched 1405/07/30–08/03 (1,557 rows, 213 items, 204 auto-suggested: 201 by code, 3 by name). Item net matched the stored branch net for 21 of 22 day×branch pairs (±5 rial); 1405/08/02 «فرش باکس جردن» item net is 58,550,000 below the branch row fetched the night before (likely an invoice cancelled since). Confirmed 3 links; استیک سینه مرغ on 1405/08/03: 14 × 135,720,000 → 9,694,286; HIFO 3,747,070 → 38.7 %, as shown.
- **Review fixes (2026-10-26):**
  - **Links:** link candidates are final products only. `SaveMapsAsync` rejects a non-final PFA with a Persian error; Ignore is still allowed.
  - **Nightly:** the item step backfills every day in the last 7 days (up to yesterday) that has no item rows for mapped branches. Days are grouped into contiguous ranges, each run under the shared lock. It runs even when that night's branch fetch failed.
  - **Report and Excel:**
    - fetched/missing days are computed after the branch filter;
    - a row warns when the HIFO run used is more than `StaleRunDays` = 30 days older than the sale day;
    - per-day rows are `[JsonIgnore]` and used by Excel only;
    - Excel «مشخصات» shows the real branch title, or `#id`.
  - **Runner:** `Get(id)` returns branch-kind jobs only. A cancelled run (item or branch) ends as failed with «لغو شد» and then rethrows.
  - **Per-day errors:** a failed day no longer stops the range. Failed days and a Persian warning go into the job (`FailedDays`, `Warnings`), and the job fails only if every day failed.
  - **Rows without a valid `Number`:** the client returns them as `Number=0`. The service counts them, adds a warning with their summed `TotalPrice`, and does not store them.
  - **UI:**
    - Excel uses the last successfully loaded report's parameters and is disabled after a failed load;
    - a failed status poll shows an error;
    - datalist labels carry `[#pfaId]`;
    - a colour-band hint is shown (≤30 green, ≤40 amber, >40 red).
  - **Tests:** 15 new tests were added and 2 of my earlier tests changed. The all-days-fail case still throws, and the nightly test now expects the backfill even after a branch-fetch failure. The touched suites (HifoFoodCost, Sepidz, EndpointTable) pass: 100 of 100.

## Plan Change Log

## Review Triage Log

## Design Notes

**Period formulas:**
- Price = Σnet ÷ Σqty.
- Period HIFO = Σ(qty_day × HIFO_day) ÷ Σqty.
- FC% = period HIFO ÷ price × 100.

This keeps day and period consistent when HIFO changes inside the period.

**Net (pending discovery):** expected net = `TotalPrice − TotalDiscount`, excluding tax, service and delivery. Confirm it against the live columns. If `TotalPrice` turns out to be net already, use it directly. Record the result in Implementation Notes.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild70\` -- expected: all pass (1 known skip).
- `node --check wwwroot\pricing\js\hifo.js` -- expected: no errors.

**Manual checks:**
- In the preview, as Admin, against live Sepidz (read-only):
  - fetch item sales for 2–3 days;
  - confirm a few links;
  - check FC% for one dish by hand.

### Review pass 1 (2026-10-25) — 4 lenses; verdicts: high 0 · medium 5 · low 20 · false 2 · maybe-false 1

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Links can point to raw/semi PFAs (candidates + SaveMaps accept any kind) | medium | patch | intent: dish = final product |
| 2 | Nightly item step never catches up missed days | medium | patch | backfill missing days in last 7 |
| 3 | MissingDays computed before branch filter | medium | patch | HifoFoodCostService fetchedDays |
| 4 | Total FC% KPI untested for partial coverage | medium | patch | verification-gap |
| 5 | Controller bodies (branchId=0, not configured 400, kind 404, Excel title) untested | medium | patch | verification-gap |
| 6 | Branch status endpoint Get(id) returns item jobs | low | patch | filter by kind |
| 7 | Cancelled item job stays "running" | low | patch | catch OperationCanceledException |
| 8 | FetchRangeAsync doc says per-day failure isolated; code stops | low | patch | continue past failed day, report failed days |
| 9 | Very old HIFO run used silently | low | patch | warn when run > 30 days older than the day |
| 10 | Rows without Number dropped silently | low | patch | count + warning on job |
| 11 | Days array sent to UI but unused | low | patch | exclude from JSON |
| 12 | Excel uses live inputs; stays enabled after failed load | low | patch | export last loaded params |
| 13 | Excel spec sheet says «همه‌ی شعب» for a single branch | low | patch | use branch title |
| 14 | FC% colour bands undocumented | low | patch | hint text |
| 15 | Status poll failure freezes status line | low | patch | show error |
| 16 | Duplicate candidate labels pick wrong PFA | low | patch | include pfaId in label key |
| 17 | Newest-run metadata (title/code) untested | low | patch | verification-gap |
| 18 | Fetched-but-empty day indistinguishable from never fetched | low | defer | needs a fetch-log table |
| 19 | Empty Sepidz reply deletes stored day | low | defer | same semantics as branch sales upsert; guard needs product decision |
| 20 | Migration not covered by a test | low | defer | generated, additive |
| 21 | JS behaviour only source-string tested | low | defer | no JS test runner |
| 22 | Excel spec sheet lacks covered/linked totals and coverage columns | low | defer | enhancement |
| 23 | Unit mismatch Sepidz vs ERP not checked | low | reject | decision 5: each dish in its own unit; Sepidz report has no unit column |
| 24 | Daily rows not shown in UI (only period + Excel per-day sheet) | low | reject | a one-day range shows the daily comparison; noted to user |
| 25 | AvgPrice over all days vs FC% over covered days | low | reject | warning already attached; intended |
| 26 | Paging duplicates if Skip ignored | maybe-false | reject | live probe paged correctly; would be low |
| 27 | NewJob throw leaks lock | low | reject | NewJob cannot realistically throw |
| 28 | Auto match recorded as manual | low | reject | cosmetic |
| 29 | Shared 20-job history cap | low | reject | cosmetic |
| 30 | Existing tests edited | false | reject | plan required adding endpoints/routes; only additive assertions |
| 31 | Item and branch net mismatch one day | false | reject | data timing, not code |
