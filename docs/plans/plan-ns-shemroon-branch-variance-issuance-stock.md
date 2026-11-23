---
title: 'NS Shemroon branch — «انحراف مصرف روزانه» step 2: live ERP stock and difference columns + Excel export of the sales-issuance preview'
type: 'feature'
ticket: ''
baseline_revision: 'ccb82a2ceb879999fe3672a22bcde12a027b9de2'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['self-check-live']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-consumption-variance.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** In step ۲ «حواله‌ی فروش (لایه‌ی ۱ BOM)», the preview table shows only کالا / واحد / مقدار. Before posting the sales issuance, the user wants to see:
- the branch's ERP stock at that moment;
- the difference between that stock and the issuance;
- an Excel export of the table.

Requested on 2026-11-23.

**Approach.** Additive changes only.

1. **Preview response.** Every line of `GET preview` gets:
   - `erpStockQty`: the branch warehouse's **current** ERP stock (on-hand now). It comes from the same branch inventory read the app already uses, is a GET only, and is expressed in the item's stock unit. If the item has no stock row, the value is 0.
   - `stockDiff`: `erpStockQty − qty`.
     - A negative value means the issuance is larger than the stock, i.e. a shortage. It is shown in red with «کسری».
     - Zero or a positive value is shown normally.
   - If the stock read fails, the preview still works. The two columns are empty and a warning says «موجودی ERP خوانده نشد».
2. **Locked days.** For a day that is already Posted or Issued, the preview shows the locked lines. The stock is still read live and labelled «موجودی فعلی». The stock is informational only and never changes the issuance.
3. **Table.** The columns become کالا, واحد, مقدار حواله, موجودی ERP (لحظه‌ی پیش‌نمایش), اختلاف. A small summary above the table shows the number of shortage rows. The read time is shown next to the column header.
4. **Excel.** A «خروجی اکسل» button calls a new endpoint, `GET /api/branch/ConsumptionVariance/preview/excel?facilityId=&date=`. The file contains the same columns plus the branch, the date, the read time and a shortage count. It also lists the skipped rows («در حواله نیامد») on a second sheet.
   - Access is the same as the preview: `[BranchAuthorize]`, `[FacilityScope]`, and the service access check.

## Boundaries & Constraints

**Always**
- Only ERP GETs. Do not change the posted issuance, its lines, or `linesHash`. The stock is not part of the hash.
- No schema change.
- The new endpoint goes in `EndpointTableTests`.
- Persian UI that works at phone width.

**Never**
- Blocking the post because of a shortage. Only show it.
- Any extra ERP write.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Enough stock | qty 0.5 kg, stock 2 kg | stock 2, diff +1.5 | — |
| Shortage | qty 6, stock 4 | diff −2 in red «کسری»; summary counts 1 | — |
| Not stocked | No stock row | stock 0, diff −qty | — |
| Stock read fails | ERP inventory error | Preview lines shown; stock/diff empty; warning | — |
| Hash | Same lines, stock changed | `linesHash` unchanged | — |
| Locked day | Issued | Locked lines + live stock labelled «موجودی فعلی» | — |
| Excel | Preview day | .xlsx with columns + skipped sheet | Access as preview |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Preview:** `Modules/Branch/Application/Services/ConsumptionVarianceService.cs` (`PreviewAsync`; the existing branch-stock read used to pick PFA variants can be reused), `ConsumptionVarianceExplosion.cs`, `ConsumptionVarianceController.cs`, and the DTOs.
- **Branch stock reader:** `BranchInventoryReader` (current stock). Find the existing current-stock reader that MRP and order screens use.
- **Excel styling:** `ConsumptionVarianceService.ExportExcelAsync` (the existing variance Excel).
- **Page:** `wwwroot/branch/variance.html` step 2 render.
- **Tests:** `ConsumptionVarianceTests.cs` and `EndpointTableTests`.

## Tasks & Acceptance

- [x] Stock and diff in the preview response, with the failure fallback; hash untouched.
- [x] Table columns, shortage styling, summary, read time.
- [x] Excel endpoint and button.
- [x] Tests for each matrix row.

**Acceptance criteria.** The preview shows each line's live ERP stock and the difference, with shortages highlighted. The Excel export matches the table. Posting behaviour is unchanged.

## Implementation Notes

Implemented 2026-11-23 (uncommitted, on top of `ccb82a2`). All files kept LF as in HEAD.

- **DTOs** (`Modules/Branch/Application/Common/ConsumptionVarianceDtos.cs`)
  - `SalesIssuanceLineDto` gains `ErpStockQty` and `StockDiff` (`decimal?`, `[JsonIgnore(WhenWritingNull)]`).
    - Post builds its lines through `BuildExplosionAsync`, which never fills them. So the stored `SalesLinesJson` and the ERP POST body stay byte-identical, and `Hash` (ItemId|UnitId|Qty) is untouched.
  - `SalesExplosionDto` gains `StockReadAt` (UTC), `StockAvailable`, `StockLabel`, `StockWarning` and `ShortageCount`.
- **Service** (`ConsumptionVarianceService.cs`)
  - `AttachStockAsync` runs only from `PreviewAsync`, after the lines are built, and is skipped when there are no lines.
  - It reads current stock through `BranchInventoryReader.ReadAllRowsWithStatusAsync` (GET `inventory-items?FacilityId=`).
  - A missing row gives 0. A unit different from the line's unit is converted with `ConsumptionVarianceErp.ConversionRateAsync`. With no rate, that line's cells stay empty and a warning is added.
  - An incomplete list or an ERP read failure (`MrpPreconditions.IsErpReadFailure`) empties both columns. It also sets `StockWarning`, which starts with «موجودی ERP خوانده نشد» and is added to `Warnings`. The preview still works.
  - Locked days: the stored lines are returned as before, plus live stock labelled «موجودی فعلی». On a locked day a missing ERP account is now only a stock warning, so the locked preview still opens without credentials as it did before.
- **Excel**
  - `ExportPreviewExcelAsync` reuses `PreviewAsync`, so it has the same access checks and only GETs.
  - Sheet «حواله‌ی فروش» is RTL. Its header holds branch, date, read time (Tehran, Jalali) and shortage count. Columns: کالا, واحد, مقدار حواله, «{label} (لحظه‌ی پیش‌نمایش)», اختلاف, وضعیت. A negative difference is red and tagged «کسری».
  - Sheet «در حواله نیامد» holds the skipped rows, then the warnings. On locked days the skipped rows come from the stored `SkippedJson`.
- **Controller:** `GET preview/excel` → `PreviewExcel`, under the class-level `[BranchAuthorize]` and `[FacilityScope]`. ERP failures return 502 and Sepidz failures 400, like `Run`.
- **Page** (`wwwroot/branch/variance.html`)
  - Step 2 table columns: کالا, واحد, مقدار حواله, «موجودی ERP / موجودی فعلی (لحظه‌ی پیش‌نمایش)» with the read time under the header, and اختلاف. A shortage is shown in red with a `flag-short` «کسری» tag.
  - Summary chip: «N ردیف کسری» or «بدون کسری», plus the read time.
  - «خروجی اکسل» button (`previewExcelBtn`) appears once a preview has lines.
- **Deviation from the code map:** the stock read is **not** shared with the PFA-variant stock read in `ReadCatalogForAsync`. That read is dated (`inventory-items/qty/...&Date=<day>T00:00:00`, i.e. start of the day), not the current on-hand stock. Switching it would change which PFAs are chosen, and with them the lines and the hash. Current stock is therefore one extra paginated GET.

## Plan Change Log

## Review Triage Log

## Verification

- **New tests in `ConsumptionVarianceTests`** (fake ERP), one or more per matrix row:
  - enough / shortage / not stocked, with the shortage count;
  - single shortage, so the summary counts 1;
  - unit conversion;
  - read failure, both a refused list and a network error;
  - hash unchanged when the stock changes, and post stores no stock and makes no stock GET;
  - locked Issued day with live stock labelled «موجودی فعلی», plus the no-credentials fallback;
  - Excel content (columns, header info, red «کسری», skipped sheet);
  - locked-day Excel;
  - Excel access (403 / 400 like preview);
  - UI text check.
- **Endpoint table:** `EndpointTableTests` now lists `GET /api/branch/consumptionvariance/preview/excel` with no extra roles and `FacilityScope`.
- **JS:** `node --check` passes on the main inline script of `variance.html`.
- **Full suite:** 1651 passed, 1 skipped, 1 failed. The failure was the known timing-flaky `ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing`, which passed on rerun.
- **Not yet done:** a live check against the real ERP: the stock column on a real branch, and opening the Excel file.
