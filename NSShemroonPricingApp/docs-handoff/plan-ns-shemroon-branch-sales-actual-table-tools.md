---
title: 'NS Shemroon branch — «فروش واقعی روز» table: item search, ERP code, Sepidz code columns, Excel export'
type: 'feature'
ticket: ''
baseline_revision: '29bcc71ebd63dff2a4b4a9504cf97400e3300224'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['self-check-live']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-sales-actual-sepidz.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** The «فروش واقعی روز» table on `saleschanges.html` shows only the item name, unit, quantity, unit price and total. On 2026-11-23 the user asked for four additions:
- an item search;
- an ERP code column;
- a Sepidz code column;
- an Excel export.

**Approach.** Additive only.

1. **API.** `GET /api/branch/SalesActual` (and `/period`) returns two extra fields per row:
   - `erpCode`: the PFA code. Take it from the confirmed `SepidzItemMap.PfaCode` for that PFA. If there is no map, fall back to the ERP code already known for the PFA, or otherwise the PFA id as a string.
   - `sepidzCodes`: the Sepidz item numbers (`SepidzItemMap.ItemNumber`) of every **confirmed, not ignored** map pointing to that PFA, joined with «، ». The field is empty when there is none, for example an Excel-only item.

   Both fields are read from the local DB only. The existing fields are unchanged.
2. **Table.** The columns become: کالا, کد ERP, کد سپیدز, واحد, تعداد فروش, قیمت واحد, قیمت کل.
   - A search box above the table filters by name, ERP code or Sepidz code.
   - The search is client-side. It normalizes ي→ی and ك→ک and strips ZWNJ.
   - A count «N از M کالا» is shown next to the box.
3. **Excel.** A button «خروجی اکسل» calls a new endpoint, `GET /api/branch/SalesActual/export?facilityId=&date=`. The file has the same columns plus date and totals, and is in RTL Persian.
   - The export contains all rows of the day, not only the filtered ones.
   - Access is the same as the existing `GET` (`[BranchAuthorize]` + `[FacilityScope]`).

## Boundaries & Constraints

**Always**
- No schema change, no ERP or Sepidz calls.
- Existing JSON fields and ids are kept.
- The new endpoint is added to `EndpointTableTests`.
- Persian UI that works at phone width.

**Never**
- Changing the sales data or the fetch/import logic.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Sepidz row | PFA 5007003 mapped from Sepidz 5021003 | کد ERP 5007003, کد سپیدز 5021003 | — |
| Two Sepidz items | 2 confirmed maps → same PFA | Both codes joined | — |
| Excel-only | No map | ERP code shown, Sepidz code empty | — |
| Ignored map | Map ignored | Not listed | — |
| Search | «آمریکانو» / «5007003» / «5021003» / «ي» variant | Matching rows only, count updates | — |
| Excel | Day with rows | .xlsx with all rows + codes + total | Empty day → 404/Persian message |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **API:** `Modules/Branch/Controllers/SalesActualController.cs` (`Get`, `GetPeriod`, `SalesActualItemDto` in `Application/Common`).
- **Item maps:** `SepidzItemMap` is in the pricing `AppDbContext` (dbo). Read it through a small pricing-side bridge, as `IConsumptionVarianceSource` does, or through a new method on that interface.
- **Page:** `wwwroot/branch/saleschanges.html`: the table around line 152 and `loadSalesDay` around line 488.
- **Excel styling:** follow the existing branch Excel exports (ClosedXML), for example `ConsumptionVarianceService.ExportExcelAsync`.
- **Tests:** a new `SalesActualTableToolsTests.cs` and `EndpointTableTests`.

## Tasks & Acceptance

- [x] DTO fields + code lookup.
- [x] Table columns, search, count.
- [x] Excel endpoint + button.
- [x] Tests.

**Acceptance criteria.** Each row shows its ERP and Sepidz codes. The search filters by name or by either code. The Excel file has the same rows and codes.

## Implementation Notes

Implemented 2026-11-23 on baseline `29bcc71`. Not committed.

- **Bridge (new, pricing side): `Application/Sepidz/SalesActualCodeSource.cs`.**
  - It holds `ISalesActualCodeSource.CodesForPfasAsync(pfaIds)`, which returns `SalesActualItemCodes { ErpCode, SepidzCodes }`. It reads `AppDbContext` only, with no ERP or Sepidz calls.
  - It is a new interface rather than a new method on `IConsumptionVarianceSource`. That keeps the three existing test fakes untouched; the plan allowed either.
  - It is registered scoped in `Program.cs`, next to `IConsumptionVarianceSource`.
  - **`erpCode`** is resolved in this order:
    1. the newest non-empty `PfaCode` among confirmed, non-ignored maps to the PFA;
    2. otherwise the newest non-empty `HifoRunItems.Code` for the PFA;
    3. otherwise the newest `PriceSnapshotItems.Code`;
    4. otherwise the PFA id as a string.
  - Steps 2 and 3 are the plan's "ERP code already known for the PFA".
  - **`sepidzCodes`** lists the distinct `ItemNumber`s of confirmed, non-ignored maps, in ascending order, joined with «، ». Ignored and unconfirmed maps are never listed, and their `PfaCode` is not used.
- **DTO:** `SalesActualItemDto` gains `ErpCode` and `SepidzCodes`, both strings defaulting to empty. Existing fields are unchanged. `POST /api/branch/SalesActual` (Save) ignores the new fields.
- **Controller: `Modules/Branch/Controllers/SalesActualController.cs`.**
  - `Get`, `GetPeriod` and the new `Export` fill the codes through `FillCodesAsync`.
  - The constructor takes an optional `ISalesActualCodeSource? codeSource = null`, which DI always supplies. When it is null, `ErpCode` falls back to the PFA id.
  - `Get` keeps its previous row order, which is unordered.
  - **`GET /api/branch/SalesActual/export?facilityId=&date=`:**
    - Access is the class-level `[BranchAuthorize]` + `[FacilityScope]`, the same as GET.
    - It exports all rows of the day, sorted by name (ordinal).
    - An empty day returns 404 `{ message: EmptyDayExportMessage, code: "no_sales" }`.
    - The file name is `sales-actual-yyyy-MM-dd.xlsx`.
- **Excel (new): `Modules/Branch/Application/Services/SalesActualExcel.cs` (ClosedXML).**
  - Sheet «فروش واقعی», RTL.
  - Title row: «فروش واقعی روز» + the Jalali date.
  - Headers on row 3: کالا, کد ERP, کد سپیدز, واحد, تعداد فروش, قیمت واحد, قیمت کل.
  - Codes are written as text. Price columns use the `#,##0` format.
  - The last row is «جمع (N کالا)» with the sum of قیمت کل.
- **Page: `wwwroot/branch/saleschanges.html`.**
  - The table has the 7 columns from the spec. The ERP and Sepidz codes are shown LTR-isolated.
  - A new toolbar `#salesTools` (shown only when the day has rows) holds:
    - the search box `#salesSearch`, filtered client-side by `applySalesFilter`;
    - the count `#salesCount`, «N از M کالا» in Persian digits;
    - the button `#salesExportBtn` «خروجی اکسل», which calls `exportSalesDay()` for the day shown in the table, falling back to the date input.
  - **Normalisation (`normSalesSearch`):** ي→ی, ك→ک, ZWNJ stripped, Persian and Arabic digits mapped to Latin, lowercase. It runs over name + ERP code + Sepidz codes, pre-computed per row in `data-search`.
  - A «کالایی با این جستجو پیدا نشد.» row is shown when nothing matches. The search text survives reloads and is re-applied.
  - Cell text (name, unit, codes) is now HTML-escaped with `escHtml`; it was previously raw.
  - Kept: all existing ids, `#scKpis` (hidden), the Sepidz fetch panel `#sepidzResult` and the Excel import under `details.sc-alt`.
- **Tests.**
  - New `Tests/PricingEngineTests/SalesActualTableToolsTests.cs` has 12 tests covering every matrix row: Sepidz row, two Sepidz items, Excel-only with the HIFO-code and PFA-id fallbacks, ignored/unconfirmed maps, period endpoint, no code source, empty input/other facility, Excel content, empty-day 404, and three UI text checks (columns and ids, search and normalisation and count, export button).
  - `EndpointTableTests.SalesActual_Routes_…` now lists `GET /api/branch/salesactual/export` and asserts its FacilityScope, its role-less BranchAuthorize and its `int facilityId` parameter.
- **Deviations:** none from the spec.
  - The bridge is a new interface rather than an extension of `IConsumptionVarianceSource`, which the plan permitted.
  - The «ERP code already known» fallback uses the HIFO and price-snapshot codes.
- **Not done:** no live check in the browser preview. The running dev server was not restarted, per instructions, so it still serves the old build.

## Plan Change Log

## Review Triage Log

## Verification

- `node --check` on both inline `<script>` blocks of `saleschanges.html` passed. A Node simulation of `normSalesSearch` matched «آمریکانو», «آمريكانو», «آمری‌کانو» (with ZWNJ), «5007003», «5021003» and «۵۰۲۱۰۰۹», and did not match «لاته».
- Targeted run (`SalesActualTableToolsTests`, `EndpointTableTests`, `SalesActualSepidzTests`): 71/71 passed.
- Full suite `dotnet test NSShemroonPricingApp.slnx -p:OutDir=…\nsbuild124\`:
  - The first run had 1 failure, `ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing` (31 s, timing). It is unrelated to this change.
  - The rerun passed: 1641 passed, 1 skipped (known), 0 failed, 1642 total.
