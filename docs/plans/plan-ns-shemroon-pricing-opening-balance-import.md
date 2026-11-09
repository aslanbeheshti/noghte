---
title: 'NS Shemroon Pricing App — import opening balance when ERP has none'
type: 'feature'
ticket: ''
created: '2026-10-04'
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

**Problem:** For some products, the ERP financial kardex has no opening balance (موجودی ابتدای دوره) at the reference warehouse for the current period. Their moving average is then wrong or missing, and that error flows into BOM costs and, later, into branch invoices.

**Approach:**
- Admin and Finance can import opening balances (product code, quantity, unit fee) for a financial period and the reference warehouse from an Excel file, using a downloadable template.
- When pricing a product whose ERP kardex has no opening balance, the engine recomputes that product's moving average from the kardex lines, starting from the imported balance.

## Boundaries & Constraints

**Always:**
- An import is used only for a product with no ERP opening balance in that period at that warehouse: ERP `initialQty` is null or 0 in the period's kardex summary. If ERP has one, the import is ignored. The row shows «نادیده گرفته شد: ERP موجودی اول دوره دارد» on the import page, and the price row gets a warning.
- Recompute rule, starting from Q = imported qty and A = qty × fee, then for each kardex line up to the base date in order:
  - incoming line: Q += qtyIn and A += amountIn (qtyIn × fee when amountIn is missing);
  - outgoing line: A −= qtyOut × (A/Q, or 0 when Q ≤ 0) and Q −= qtyOut.
  - The average is A/Q when Q > 0. Otherwise it falls back to the last incoming fee, then to the imported fee, with the phase-1 zero-stock warning.
- A product priced from an import gets the warning «موجودی ابتدای دوره از فایل ایمپورت».
- Quantities are in the product's base unit. Fee is in rial.
- An import is all-or-nothing. Any invalid row rejects the whole file, and a Persian error list is returned.
- Re-importing upserts by product for the same period and warehouse.
- Admin and Finance only, role-tagged.

**Never:**
- No ERP writes.
- No change to how products that have an ERP opening balance are priced.
- No change to the last-purchase-price method.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| ERP has no opening, import exists | Import 10 @ 100,000; kardex: in 10 @ 120,000, out 5 | The average is recomputed: after the inflow Q=20, A=2,200,000; the outflow costs 5 × 110,000; so Q=15, A=1,650,000 → 110,000 | Warning «از فایل ایمپورت» |
| ERP has an opening | initialQty > 0 and an import exists | Phase-1 average (ERP running balance) is used and the import is ignored | Warnings on the price row and on the import page |
| No kardex lines | Import only | The average equals the imported fee | — |
| Stock goes to 0 | Outflows consume everything | Last incoming fee, then the imported fee | Zero-stock warning |
| Unknown product code | A code not in ERP products | The file is rejected | The error names the row and the code |
| Duplicate code in the file | — | The file is rejected | The error names both rows |
| Qty < 0, fee < 0, or not a number | — | The file is rejected | The error names the row and the column |
| Re-import | The same product imported again | The row is replaced (upsert) | — |
| Delete | Admin or Finance deletes one row | Removed; the next run falls back to ERP behaviour | — |
| Unauthorized | A Viewer or Warehouse user imports | 403 | — |

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `Application/Pricing/PricingEngine.cs`:
  - `ComputeMovingAverage` (around line 550): add the recompute branch here, keyed on a per-product opening dictionary passed through `PricingEngineOptions`.
  - Also around line 550, `PrefetchAsync`: the ERP summary call is one per run, not per product.
  - Keep `UnitBasis` and the semi-finished and finished logic untouched.
- `Application/Interfaces/IErpClientReader.cs`, `Infrastructure/ErpClient/ErpReader.cs`: add `GetKardexSummaryAsync(periodId, facilityId)`, a paged call to `financial-periods/{id}/financial-kardices?FacilityId=` returning `productId` and `initialQty`/`initialFee`. Follow the `GetPagedAsync` pattern and the fatal rules.
- `Application/Pricing/PricingRunService.cs` `ComputeAsync`: load the imports for (period, facility) from the DB and pass them in the options. The period has to be resolved first, so the engine exposes the resolved period, or the run resolves it through the reader.
- `Infrastructure/Persistence/AppDbContext.cs`: use the `PriceSnapshot` configuration as the pattern. Add a new migration.
- `Application/Services/ExcelExportService.cs`: ClosedXML RTL pattern for the template.
- `Controllers/PricingController.cs`: the `[RoleAuthorize(Roles.Admin, Roles.Finance)]` pattern.
- `wwwroot/index.html`, `js/app.js`: nav with `data-roles`, views `v-<name>`, and `apiGet`/`apiPost` in `common.js`. Uploading needs `FormData`.
- `Tests/PricingEngineTests/FakeErpReader.cs`: extend it with a kardex summary.

## Tasks & Acceptance

**Execution:**
- [x] `Domain/Entities/OpeningBalance.cs`, `AppDbContext.cs`, `Migrations/*_OpeningBalances.cs` -- the entity has PeriodId, FacilityId, ProductId, ProductCode, ProductTitle, Qty (18,3), Fee (18,2), ImportedBy and ImportedAt. Unique on (PeriodId, FacilityId, ProductId).
- [x] `ErpReader` and `IErpReader` -- add `GetKardexSummaryAsync`.
- [x] `PricingEngine.cs` and `PricingModels.cs` -- add `Openings` to the options, the ERP-opening detection, the recompute branch and the new warnings.
- [x] `PricingRunService.cs` -- load the imports and pass them in.
- [x] `Application/Pricing/OpeningBalanceService.cs` and `Controllers/OpeningBalancesController.cs`:
  - `GET ?periodId=`: rows with their status: used, ignored, or ERP not checked yet.
  - `GET template?periodId=`: Excel with columns «کد کالا | نام کالا | مقدار | فی (ریال)», prefilled with the raw products in BOMs that have no ERP opening.
  - `POST import` (multipart): validate everything, then upsert.
  - `DELETE {id}`.
- [x] `wwwroot/index.html`, `js/app.js`, `css/app.css` -- a new view «موجودی ابتدای دوره» for Admin and Finance. It has a period select (default: the current period), template download, upload with an error list, and a table with status and delete.
- [x] `Tests/PricingEngineTests/OpeningBalanceTests.cs` -- one test per matrix row. Engine rows use `FakeErpReader`; import validation uses SQLite in memory.

**Acceptance Criteria:**
- Given an imported opening balance for a raw product that lacks one in ERP, when pricing runs, then that product's average, and every semi-finished or finished product that uses it, reflect the recompute, and the cost tree shows the import warning.
- Given a downloaded template that was filled in and uploaded, when the import page reloads, then every row is listed with the status «استفاده می‌شود».

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all tests pass
- `dotnet ef database update` -- expected: the migration is applied

**Manual checks:**
- Preview with the mock ERP (mock gives one product no opening row): download the template, fill it in, upload it, run pricing, and confirm the changed average and the warning.

## Review Triage Log

### Pass 1 (2026-10-04). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Counts: high 0, medium 3, low 9, false 0, maybe-false 3, gaps 3. No bad_plan.

The recompute rule in the frozen block does not define what happens when Q ≤ 0 before an inflow. Finding 1 extends it narrowly. This is flagged to the human for confirmation, not treated as a full intent_gap revert.

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | Recompute after stock goes negative mixes a stale A with a near-zero Q. Opening 0, out 5, in 10@100 gives 200 instead of 100 | medium | patch (flag to human) | `RecomputeFromOpening` values an outflow at 0 when Q≤0, so A stays and Q goes negative. Fix: when Q ≤ 0 before an inflow, after the inflow set A = Q_new × inflow unit cost |
| 2 | An inflow line with no AmountIn and no Fee is added at zero cost silently | medium | patch | `a += i.AmountIn ?? qtyIn * (i.Fee ?? 0)`. Add a warning |
| 3 | List shows «استفاده می‌شود» for imported products that are priced from a BOM (so the import has no effect) | medium | patch | `ListAsync` status checks only `erpHasOpening` |
| 4 | Negative ERP `initialQty` is treated as "no opening" | low | patch | The plan says null or 0. The code uses `> 0`. Direct correction |
| 5 | Two concurrent imports cause a unique-index 500 | low | patch | `ImportAsync` reads, then inserts. Catch `DbUpdateException` and return a Persian error. Direct |
| 6 | Code matching misses ي/ك, ZWNJ and case; a numeric cell loses leading zeros with an unhelpful error | low | patch | `NormalizeCode` only maps digits and trims. Direct normalisation plus a hint in the error message |
| 7 | Gap: exact paged-path separator not asserted | gap | patch | Pre-verified |
| 8 | Gap: the `ErpOpeningProducts` exclusion (InitialQty 0, other facility) is never exercised | gap | patch | Pre-verified |
| 9 | Gap: the fixed `PeriodId` branch of the openings lookup is untested | gap | patch | Pre-verified |
| 10 | `FacilityId == 0` counts as a match if ERP ignores the filter | maybe-false | reject | Swagger documents the `FacilityId` filter and the `facilityId` field. Settle with a real ERP response |
| 11 | MaxPages truncation of the summary | maybe-false | reject | More than 100k rows is unrealistic for one warehouse and period |
| 12 | Period checks are weak (empty ERP list, closed periods) | low | reject | Admin/Finance choice. A guard adds a branch |
| 13 | Unbounded workbook size in memory (zip bomb) | low | reject | Limited to Finance and Admin. File size cap is 5 MB |
| 14 | No audit history for deletes or re-imports; snapshot does not store the opening values | low | reject | Not in the intent |
| 15 | UI: importedAt not shown, qty decimals, overlapping requests, message precedence | low | reject | Cosmetic or rare |
| 16 | MaxFee/decimal/formula-cell/numeric-code overflow cases return 500 | low | reject | Pathological input, and it fails loudly |
| 17 | Fixed period missing from the UI period select | maybe-false | reject | Only when the setting points to a period ERP no longer returns |
| 18 | Intent alignment: branch invoices not touched; ERP contract only stubbed | — | reject | Invoices are the next plan (phase 2). The real ERP check is a pending manual step |

- Pass 1 outcome: all 9 patches applied. Orchestrator re-verification: build has 0 warnings, 90 of 90 tests pass, no pending model changes, migration applied. Browser check: the «موجودی ابتدای دوره» view loads with the period select and an empty table. Finding 1 changes the frozen recompute rule only for an inflow while Q ≤ 0, and was reported to the human.
