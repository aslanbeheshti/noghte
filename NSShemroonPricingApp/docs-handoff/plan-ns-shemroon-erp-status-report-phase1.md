---
title: 'NS Shemroon «پنل مرکزی» — «گزارش وضعیت ERP» phase 1: document counts per Jalali month (saved snapshots)'
type: 'feature'
ticket: ''
baseline_revision: '32bfdc98a7b5ee777f55ba94bf71aad1e5e7941f'
created: '2026-11-14'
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

**Problem:** The manager gets a hand-made static HTML report, «گزارش وضعیت ERP شمرون» (template: `C:\Users\Snapp Kitchen\Desktop\Yeganeh\K365\NS.Shemroon\فلو فرایندها\NS_Shemroon_گزارش_وضعیت_ERP_14.html`, 14 sections). It shows how the ERP is used each month: documents by type and status, warehouses, master data and stock. Building it by hand is slow and it cannot be repeated per month.

**Approach (phase 1 of 3):** add a new page «گزارش وضعیت ERP» in «پنل مرکزی», under the «گزارش» group.
- **Period:**
  - default: one Jalali month;
  - option: a custom date range;
  - the current month is labelled «ناقص — ماه جاری».
- **«محاسبه»:** reads the ERP (GET only) and saves the result as a snapshot, one row per period. Opening a saved report is instant. «محاسبه‌ی مجدد» overwrites it, and the previous run is kept for comparison.
- **Phase 1 content.** The layout and wording follow the template, in the app's own theme.
  - Header KPI tiles, as in the template:
    - products by type (raw/semi/final);
    - BOM count;
    - receipts with lines;
    - issuances;
    - transfer issuances (confirmed of total);
    - purchase invoices;
    - production plans;
    - production docs.

    Each tile has a Δ against the previous saved month.
  - **Section 3, warehouses and branches:**
    - the branch → facilities table;
    - the origin × destination transfer matrix (confirmed of total);
    - per warehouse: receipts and issuances by purpose.
  - **Section 8, master data:** counts of products, categories, PFAs, barcodes, product features, units, facilities, parties (legal/natural), financial periods and inventory rows.
  - **Section 9, BOM:** counts by type, plus the BOM coverage of semi-finished and final products.
  - **Section 10, receipts:** by purpose × status (total, confirmed, temp, rejected, void).
  - **Section 11, issuances:** by purpose × status, and where confirmed transfers went: branches, production or central.
  - **Section 12, other documents:**
    - purchase invoices (count, lines, status, suppliers, total amount);
    - returned purchase invoices;
    - production docs;
    - plans by meal;
    - adjustments;
    - requirements;
    - purchase orders;
    - sales items.
  - **Section 13, warehouse stock:** per warehouse, items with positive stock, total inventory rows, negative-stock rows.
- **Roles:**
  - Admin and Finance can compute and view.
  - Viewer can view saved reports only. Money amounts (the purchase invoice total) are hidden from Viewer.
- **Print and Excel:** «چاپ» (A4) and «خروجی اکسل» of the shown report.

User decisions, 2026-11-14:
- phase 1 first;
- Jalali month plus a custom range;
- compute and save per period;
- Admin and Finance compute; Viewer views without amounts.

Later phases, recorded in deferred-work:
- **Phase 2:** document links and gaps (sections 1, 7 and 14 as automatic rules).
- **Phase 3:** production and sales flows (sections 2, 4, 5 and 6).

## Boundaries & Constraints

**Always:**
- **ERP is read-only:** GET endpoints only, through new read methods in the ERP reader. Paging follows the existing reader; use date filters (`OccuredOnFrom`/`OccuredOnThru`, `DateFrom`/`DateThru`) where the endpoint has them. Enum labels come from `enums/{type}`, never hard-coded guesses.
- **Additive only:** a new table `dbo.ErpStatusReports`, through a new AppDbContext migration `ErpStatusReports`. It stores Id, PeriodType (month/range), PeriodFrom, PeriodTo, Payload JSON, ComputedAt, ComputedBy, Status (running/done/failed), Error and the previous payload. Add new endpoints `api/erp-status-report/*`, a new page and a new nav item. No renames.
- **Running a report:**
  - It runs as a background job with progress; follow the HIFO run pattern.
  - One run per period at a time; a second request joins the running job.
  - Timeouts and ERP errors are saved as failed, with a Persian message.
- **Counting:**
  - Documents are counted by date (OccuredOn/Date) in Tehran time inside the period.
  - Master data and stock are as of the computation time; the page says so.
  - Status labels: 1 temp, 2 confirmed, 3 rejected, 4 void, read from the enum endpoint.
- Persian UI; works at phone width; light and dark modes.

**Never:**
- ERP writes.
- Building phase 2 or 3 content: heuristic document linking, gap %, the daily grid, flow diagrams, the plan matrix, the sales flow.
- Hand-written narrative text.
- Showing money amounts to Viewer.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Compute month | Admin, آبان ۱۴۰۵, «محاسبه» | Progress shown; then all phase 1 sections with numbers | — |
| Open saved | Viewer opens آبان | Same report, no amounts | — |
| Current month | آبان while today is ۱۴۰۵/۰۸/۲۳ | Banner «ناقص — ماه جاری تا ۲۳ آبان» | — |
| Recompute | Finance recomputes مهر | Overwrites; Δ tiles still compare with the previous month | — |
| Custom range | ۳۱ شهریور – ۱۰ آبان | A report for that range, saved as range | — |
| Concurrent | Two «محاسبه» for the same period | One job; the second joins it | — |
| ERP down | ERP timeout | Status failed with a Persian error; the previous snapshot stays visible | — |
| Wrong role | Viewer presses محاسبه | — | 403 |
| No data | A month with no documents | Zero tiles, empty tables with «سندی نیست» | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **ERP reader:** `Application/Interfaces/IErpClientReader.cs` and `Infrastructure/ErpClient/ErpReader.cs`. Paging is PageNo/PageSize 500, max 200 pages, unwrapping `{succeeded,result,error}`.
  - Add GET wrappers (additive) for `receipts`, `issuances` (with date/status/purpose filters, all facilities), `plans`, `productions`, `requirements`, `purchase-orders`, `sales-items`, `purchase-invoices` (DateFrom/Thru; supplier, items count), `returned-purchase-invoices`, `adjustments`, `parties`, `productcategries`, `barcodes`, `product-features`, `units`, `boms` (with `type`) and `enums/{type}`.
  - The Branch module already calls `receipts` in `Modules/Branch/Application/Services/DailyLedgerService.cs` and `ErpPagedReader.cs`; reuse their query shapes.
  - Swagger reference (read-only file): `C:\Users\Snapp Kitchen\Downloads\swagger (7).json`.
- **Existing patterns:**
  - Background job and progress: the HIFO run services (`Application/Hifo/HifoModel2Service.cs`, the start / job key / status pattern).
  - Snapshot JSON storage: HIFO runs.
  - Facilities and branch mapping: `GetFacilities` (Id, Title, BranchTitle).
- **Migration:** `Migrations/`. The latest is `20261114092940_ConsolidatedMemberPeriodType`. Use `--configuration Release` and LF line endings.
- **UI:** `wwwroot/pricing/index.html` (nav «گزارش» group and a new view), a new JS file `wwwroot/pricing/js/erpstatus.js` (or inside `app.js` if that is the pattern), and `css/app.css`.
  - Reuse `UI` helpers in `wwwroot/shared/js/ui.js`: tiles, tables, `comboChart`.
  - Template visual patterns to re-create in the app theme: `.tile` with a coloured border, progress bars, stacked bars and heat-cell matrix cells.
- **Excel:** follow `Application/Services/ExcelExportService.cs`.
- **Roles:** `Infrastructure/Auth` `RoleAuthorize`, `Roles.CanSeeMarkup`-style helper for amounts.
- **Tests:** `Tests/PricingEngineTests/`:
  - fake the ERP reader as in existing HIFO and transfer tests;
  - `EndpointTableTests` requires `RoleAuthorize` on every action.

## Tasks & Acceptance

**Execution:**
- [x] ERP reader: new GET wrappers and DTOs (+ fake reader support in tests).
- [x] Entity, DbContext and migration `ErpStatusReports`.
- [x] `ErpStatusReportService`: period resolve, background compute (sections 3, 8–13 + header KPIs), snapshot save, previous-period Δ, failure handling.
- [x] Controller `api/erp-status-report`: list, get, compute (start), status, Excel. Roles as above; amounts stripped for Viewer.
- [x] UI page, nav item, print and Excel.
- [x] Tests for every matrix row; a DEPLOY.md note for the next package.

**Acceptance Criteria:**
- Given fake ERP data for آبان with 10 receipts (8 confirmed) and 5 transfer issuances to 2 branches, when Admin computes آبان, then the receipts table shows 10/8 by purpose, the transfer matrix shows the 2 branch cells, and reopening the report reads the snapshot without calling the ERP.

## Implementation Notes

- Reader (`IErpReader`, additive default-interface methods; `ErpReader`): `GetDocumentsAsync(ErpDocKind, from, to)` is one wrapper for receipts, issuances (all facilities), plans, productions, adjustments, purchase-invoices, returned-purchase-invoices, purchase-orders, sales-items and requirements. It uses OccuredOnFrom/Thru or DateFrom/Thru (T00:00:00/T23:59:59), dedupes by id and re-filters by Tehran day in the app; requirements have no range filter, so they are filtered by creationDate. Also `GetEnumAsync`, `GetBomInfosAsync` (boms/{today}), `GetPartiesAsync`, `GetMasterListAsync` (productcategries, barcodes, product-features, unit-of-measures), `GetAllInventoryItemsAsync`. DTOs in `Application/Common/ErpStatusDtos.cs`; numeric fields nullable, lines counted as `List<JsonElement>`.
- Compute: `Application/Services/ErpStatusReportComputer.cs` (pure, takes `IErpReader`). Fatal ERP errors fail the run; a non-fatal error in one section becomes a Persian warning and that section is null. Purchase-invoice lines come from the list if it has items, else from `purchase-invoices/{id}` (6 parallel).
- Labels: `enums/{type}` first, then the documents' own statusName/purposeTitle/typeName, then «وضعیت N»/«نوع N». Product type labels use the pricing settings TypeRaw/Semi/Final mapping unless a PRODUCT-TYPE enum exists. «Confirmed» = 2 (existing `ErpIssuanceStatuses.Approved`).
- Facility kinds: central = settings `ReferenceFacilityId`; production = same BranchTitle as central; branch = other facilities (or dbo.Branches facilities when central is unknown).
- Storage/runs: `Application/Services/ErpStatusReportService.cs` (`ErpStatusReportStore`; `ErpStatusReportRunService` singleton: one job per period key, max 2 concurrent, 20-minute timeout). A `running` DB row with no live job (app restart) is shown as failed. Δ base = saved report whose PeriodTo = From−1 (month → previous month; range → month preferred); the UI can switch the Δ base to the previous run of the same period.
- Migration `20261114102116_ErpStatusReports` (LF). UI: `wwwroot/pricing/js/erpstatus.js`, view `#v-erpstatus`, nav `data-v="erpstatus"` (Admin, Finance, Viewer), CSS appended to `pricing/css/app.css`; print injects `@page A4` only while printing (same pattern as invoice print).
- Tests: `Tests/PricingEngineTests/ErpStatusReportTests.cs` (16), FakeErpReader extended, EndpointTableTests and PricingUiDeclutterTests updated.
- Not done: real-ERP preview compute (manual check), dark mode (app has no dark theme — see deferred-work).

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-14)

**Verdict counts:** high 0, medium 8, low 14, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Per-invoice detail fetch not wrapped; one malformed invoice fails the run | medium | patch | Catch per invoice → warning |
| 2 | Per-invoice fallback uncapped (thousands of calls) | medium | patch | Cap at 300 + warning |
| 3 | Paging cap (200×500) truncates silently | medium | patch | Truncation warning |
| 4 | Facility classification: everything non-central is "branch" | medium | patch | Central / production / dbo.Branches mapping / other |
| 5 | Section 8 vs 13 positive-item keys differ; null keys collapse | medium | patch | One PFA key |
| 6 | Δ compares an incomplete month with a full one without saying so | medium | patch | Completeness in compare + note |
| 7 | Invoice-line fallback, DocDate per kind, master-list reader paths untested | medium | patch | Tests |
| 8 | No stable sort on most paged lists | medium | patch | Sort by Id where the swagger allows |
| 9 | Progress 19 of 18 | low | patch | Computed total |
| 10 | Duplicate facility Id → ToDictionary throws | low | patch | Dedupe |
| 11 | Documents with no FacilityId silently dropped from flows | low | patch | Warning |
| 12 | ERP unzoned date filter may drop early-morning docs on day 1 | low | patch | Widen by a day; app re-filters |
| 13 | Undated docs dropped; Id 0 rows collapse | low | patch | Warning; dedupe Id>0 only |
| 14 | JalaliMonthOf out-of-range → 500 | low | patch | Persian 400 |
| 15 | Excel dangling labels for null values | low | patch | Omit |
| 16 | Poller loads the job's period after the user switched | low | patch | Load only if still selected |
| 17 | Viewer gets no «در حال محاسبه» | low | patch | Show from saved status |
| 18 | Client download name ignores period type | low | patch | Include it |
| 19 | No-central-facility branch path untested | low | patch | Test |
| 20 | Range Δ base selection untested | low | defer | Secondary display logic |
| 21 | Timeout path untested (timeout not injectable) | low | defer | InterruptedMessage fallback limits harm |
| 22 | Master data/BOM/stock are as-of-compute, not period end; Excel lacks Δ | low | reject | As-of-compute is labelled on the page and in Excel; Δ is a screen aid |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild77\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local preview: compute one month against the real ERP. GET only; it is read-only. Compare a few headline numbers with the template for ۳۱ شهریور – ۱۰ آبان.
