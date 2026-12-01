---
title: 'NS Shemroon branch — «محاسبات فروش ← فروش واقعی»: fetch the branch day sales from Sepidz instead of Excel'
type: 'feature'
ticket: ''
baseline_revision: '8c03b800f2c755298bd055ae600e573e1a451cd1'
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

**Problem.** In the branch page «محاسبات فروش» (`saleschanges.html`), the tab «فروش واقعی» gets the day's actual sales only from an uploaded Excel file. The user wants the branch's sales to come from Sepidz.

**Approach.** Add a primary button «دریافت از سپیدز» to the «فروش واقعی» card. It fetches the selected branch and date from Sepidz and writes that day's `SalesActualEntries`, the same rows the Excel import writes. The downstream tabs «مصرف مواد (BOM)» and «کاردکس روزانه» keep reading `SalesActualEntries` unchanged.

1. **Fetch.** Reuse the phase-1 Sepidz bridge `IConsumptionVarianceSource` (`FetchDayAsync` + `GetDaySalesAsync`): read-only, only that branch's mapped Sepidz branches, only that day.
2. **Map.**
   - Sepidz item → PFA only through **confirmed** `SepidzItemMap`.
   - Several Sepidz items mapped to the same PFA are summed.
   - Items marked ignored are skipped silently.
   - Unconfirmed or unmapped items are **not saved**. They are listed in the result as «کالای بدون نگاشت» with their Sepidz title and quantity, and point to «نگاشت کالاهای سپیدز» in the central panel.
3. **Rows.** One `SalesActualEntry` per PFA:
   - qty = summed Sepidz quantity;
   - price = gross total ÷ qty, from the Sepidz item sales of that day; 0 if unknown;
   - unit, category and product from ERP metadata, the same lookup the Excel import uses (GET only).
4. **Replace.** If the day already has rows, from Excel or an earlier fetch, the day is **fully replaced**, after a confirm dialog that shows how many rows will be replaced. If there are no rows, no dialog.
5. **Result panel:** saved items count, total qty, unmapped items list, Sepidz fetch time. Then the table refreshes.
6. **Excel stays as a fallback.** Upload and template move under a small collapsible «روش جایگزین: آپلود اکسل». Nothing is deleted.

**User decisions, 2026-11-22:**
- fetch the day from Sepidz;
- full replace of that day;
- one day at a time (the date on the page);
- Excel: no preference, so it is kept as a fallback (additive rule).

## Boundaries & Constraints

**Always**
- **Read-only:** Sepidz is read-only, and ERP is GET only (metadata).
- **No DB schema change.** It reuses `SalesActualEntries` and the existing Sepidz tables.
- **Access:** same as the existing import, `[BranchAuthorize]` + `[FacilityScope]`. A branch user acts on their own facility. SuperAdmin acts on the facility chosen on the page, if the page allows it today.
- **Atomic replace:** delete and insert happen in one transaction, and only after the Sepidz fetch and mapping succeeded. On any failure the old rows stay.
- **Errors:** a Sepidz error or a branch with no Sepidz mapping shows a Persian message and changes nothing.
- **Endpoints:** new endpoints are added to `EndpointTableTests`.
- **UI:** Persian, works at phone width.

**Never**
- Saving rows for unconfirmed or unmapped items.
- Changing the BOM / کاردکس calculations or the Excel import behavior.
- Any ERP write.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Normal | Branch has Sepidz sales; all items confirmed | One row per PFA; table shows them | — |
| Merge | 2 Sepidz items → same PFA (3 + 2) | One row, qty 5 | — |
| Unmapped | 1 item without confirmed map | Not saved; listed in result | — |
| Ignored | Item map ignored | Skipped, not listed as an error | — |
| Replace | Day has 40 Excel rows | Confirm «۴۰ ردیف جایگزین می‌شود»; after yes, only Sepidz rows remain | Cancel = no change |
| Empty | Sepidz returns no sales | Nothing replaced; message «فروشی در سپیدز یافت نشد» | — |
| No branch map | Facility has no Sepidz branch | — | 400 Persian message, no change |
| Sepidz down | Fetch fails | — | Persian error, old rows kept |
| Price | gross 1,000,000 for qty 4 | Price 250,000 | qty 0 → skipped |
| Downstream | After fetch | «مصرف مواد (BOM)» and «کاردکس روزانه» use the new rows | — |
| Fallback | Excel upload | Still works as before | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Page:** `wwwroot/branch/saleschanges.html` (tab «فروش واقعی», l.~320-360: template, upload, load).
- **Controller and service:** `Modules/Branch/Controllers/SalesActualController.cs` and `Modules/Branch/Application/Services/SalesActualImportService.cs` (metadata lookup `_metadataLookupService.GetForFacilityAsync`, upsert logic). Add a new action `POST api/branch/SalesActual/fetch-sepidz {facilityId, date, confirmReplace}`; the replace check returns 409 `confirm_replace` with the existing count.
- **Sepidz bridge:** `Application/Sepidz/ConsumptionVarianceSource.cs` (`IConsumptionVarianceSource`, `BranchDaySales` / `BranchDaySaleLine` with `PfaId`, `MapState`). Gross totals come from `SepidzItemSale` (`GrossTotal`); extend the bridge additively if line amounts are needed.
- **Entity:** `SalesActualEntry` (FacilityId, ItemId=PFA, SaleDate, QtySold, Price, unit/category/product).
- **Tests:** a new `Tests/PricingEngineTests/SalesActualSepidzTests.cs` with fake Sepidz and ERP, plus `EndpointTableTests`.

## Tasks & Acceptance

**Execution**
- [x] Service method: fetch, map, aggregate, metadata, atomic replace, result DTO.
- [x] Controller action + roles + endpoint table.
- [x] UI: primary button, confirm on replace, result panel with unmapped list, Excel moved under the «روش جایگزین» collapsible.
- [x] Tests for every matrix row.

**Acceptance Criteria**
- Given a branch with Sepidz sales for a date, when the user presses «دریافت از سپیدز» and confirms the replace, then that day's `SalesActualEntries` equal the confirmed-mapped Sepidz quantities per PFA, unmapped items are listed and not saved, and the BOM and کاردکس tabs use the new rows.

## Implementation Notes

- **Bridge, additive change.** `BranchDaySales.ItemLines` and the new `BranchDayItemLine` class are filled in `GetDaySalesAsync` from `SepidzItemSales`. Each line has the per-item qty, the `GrossTotal` and the map state (and PfaId/PfaTitle). The existing channel `Lines` and their behaviour are unchanged.
- **Quantity source.** Qty and price both come from the item summary (`ItemLines`), not the channel lines, so price = Σgross ÷ Σqty is consistent with the quantity. When several Sepidz items map to one PFA, the price is weighted. It is rounded to 2 decimals. A PFA with net qty ≤ 0 (returns) is skipped and counted in `skippedZeroQtyCount`.
- **Service:** `Modules/Branch/Application/Services/SalesActualSepidzService.cs` (`ISalesActualSepidzService`), with DTOs in `Application/Common/SalesActualSepidzDtos.cs`. The service is registered in `BranchModule`.
  - **Order of checks:**
    1. facility, access, date and future-date checks;
    2. closed day → 409 `day_closed`;
    3. existing rows and no exact confirmation (`confirmReplace` + `confirmedCount` == current count) → 409 `confirm_replace` with `existingCount`. This check runs **before** the Sepidz call;
    4. no Sepidz branch → 400 `no_sepidz_branch`;
    5. `FetchDayAsync`:
       - `SepidzException` → 400 `sepidz_error`. For a single day, this is also what a **failed day** produces: the real bridge throws «دریافت فروش کالا برای هیچ روزی انجام نشد…» when every requested day failed.
       - A network error → 502 `sepidz_unavailable`.
       - The `FailedDays.Contains(date)` → 502 guard is kept as a defensive fallback only;
    6. `GetDaySalesAsync` and mapping. Only confirmed maps are used. The unmapped/unconfirmed list contains only lines with qty > 0. Ignored items are silent. `fetched.Warnings` goes into `warnings`;
    7. if there are no sales at all → 200 with `empty=true` and «فروشی در سپیدز یافت نشد…», nothing changed;
    8. if no row can be saved → 200 with `success=false` and nothing changed. The message is `NothingMappedMessage` (pointer to the mapping) when there are unmapped items. Otherwise it is the neutral `NothingToSaveMessage` (everything ignored or net qty ≤ 0);
    9. ERP metadata (GET only), reusing `SalesActualImportService.GetMetadataAsync/ApplyMetadata`, which changed from `private` to `internal` only. A metadata failure → 502 `erp_unavailable`;
    10. one `Serializable` transaction:
        - re-check the closed day (→ 409 `day_closed`);
        - re-count the rows; if the count ≠ `confirmedCount` → 409 `confirm_replace` with the new count;
        - delete (save), insert (save), commit.
        - `DbUpdateException` (including `DbUpdateConcurrencyException`) or `DbException` → 409 `save_failed` «هم‌زمان در حال ثبت فروش این روز است؛ دوباره تلاش کنید.», with the old rows kept;
    11. on success, `recomputeNeeded=true` and the message ends with «مصرف مواد این روز را دوباره محاسبه کنید.».
  - **ERP account:** a branch user uses their own ERP account, as the Excel import does. A SuperAdmin uses `IFacilityErpCredentialResolver`, as consumption variance does.
  - **Facility (documented, not changed):** a SuperAdmin fetch writes to the page's selected facility (`facilityId` in the body), while the BOM run (`SalesConsumptionCalculationService.RunAsync`) and the Excel import use `user.FacilityId`.
- **BOM run rebuilds the day** (user decision, see Plan Change Log). `SalesConsumptionCalculationService.RunAsync` deletes every `SalesConsumptionEntries` row of that facility and day and inserts the new leaves in one transaction. When the day has no sales left, it clears that day's rows. Closed days are still refused.
- **Controller:** `POST api/branch/SalesActual/fetch-sepidz` on `SalesActualController`. It inherits the class-level `[BranchAuthorize]` + `[FacilityScope]` (the body has `FacilityId`). `BranchOrderException` is mapped to `{message, code}`, plus `existingCount` for `confirm_replace`.
- **UI (`saleschanges.html`):**
  - Primary button `#sepidzFetchBtn` «دریافت از سپیدز».
  - On a 409 `confirm_replace`, a `UI.confirm` dialog shows «N ردیف جایگزین می‌شود». Cancel returns before anything else is sent. On yes, the request is retried with `confirmReplace: true, confirmedCount: N`. If the count changed meanwhile, the server asks again with the new count (up to 3 rounds).
  - `#salesDate` and the button are disabled while fetching. On success, the table reloads for `body.date`.
  - `#sepidzResult` and `#salesMsg` are cleared on date change and at the start of a Sepidz fetch or Excel upload.
  - Result panel `#sepidzResult` shows:
    - saved count, total qty, replaced count, Sepidz fetch time and the count skipped as returns;
    - the bold «مصرف مواد این روز را دوباره محاسبه کنید» line;
    - Sepidz warnings;
    - the unmapped list, with a text pointer to «نگاشت کالاهای سپیدز» in the central panel.
  - The Excel file input, upload and template buttons moved under `<details class="sc-alt">` «روش جایگزین: آپلود اکسل». Ids and onclick handlers are unchanged.
  - The empty-state text was updated. `#scKpis` stays hidden.
- **Deviations / additions beyond the matrix:**
  - Closed-day guard (409 `day_closed`, same rule as the consumption run, re-checked inside the transaction).
  - The «nothing mappable → no change» case.
  - `confirmedCount` exact-count confirmation.
  - `save_failed` on concurrency.
  - BOM run full rebuild (user decision).
  - No DB schema change.
- **Tests:**
  - `Tests/PricingEngineTests/SalesActualSepidzTests.cs`: 34 test cases covering every matrix row, plus:
    - rollback;
    - concurrency, `DbException` and in-transaction count/closed changes;
    - exact count;
    - warnings and returns;
    - all-ignored;
    - failed day via `SepidzException`;
    - access and the controller 409 body;
    - a real downstream fetch → `RunAsync` with a fake `IBomExplosionService` (root/leaf set);
    - the BOM rebuild (Excel A+C → run → Sepidz replace without C → run: C's leaves are gone and A's leaves are correct; a closed day is still refused);
    - the no-sales clear;
    - the real bridge on SQLite;
    - two UI text checks, one asserting that cancel returns before `confirmReplace = true`.
  - `EndpointTableTests.SalesActual_Routes_IncludeFetchSepidz_FacilityScoped_AnyBranchUser`.
  - `node --check` passes on the main inline script.
  - **Full suite (OutDir `nsbuild116`):**
    - run 1: 1575 passed, 1 skipped, 1 failed: `ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing`, timing («running» vs «failed», 25 s). It passes on its own (all 76 ErpStatusReport tests passed).
    - rerun 1: 1 failure, test name not captured because the output was quiet.
    - rerun 2: 1576 passed, 1 known skip, 0 failed.

## Plan Change Log

- **2026-11-22 — user decision «محاسبهٔ مصرف، روز را کامل از نو بسازد».**
  - The frozen «Never: changing the BOM / کاردکس calculations» is relaxed for this one point only, by the user.
  - `SalesConsumptionCalculationService.RunAsync` no longer upserts leaves. It deletes all of that facility/day's consumption rows and inserts the new leaves in one transaction.
  - Why: after a Sepidz replace that drops a dish, the old upsert left that dish's leaves in the BOM tab and the kardex.
  - Side effect: running the BOM calculation on a day with no sales now clears that day's consumption rows instead of leaving them.
  - The BOM explosion itself, metadata and closed-day refusal are unchanged.

## Review Triage Log

| # | Finding | Severity | Decision |
|---|---------|----------|----------|
| 1 | BOM run upserted leaves, so after a Sepidz replace the leaves of removed dishes stayed in «مصرف مواد» / کاردکس | High | **Patched**: `RunAsync` rebuilds the day (delete + insert, one transaction), per the user decision. Tests: Excel A+C → Sepidz without C rebuild; real fetch → `RunAsync` downstream; no-sales clear |
| 2 | User was not told to recompute consumption after a replace | Medium | **Patched**: «مصرف مواد این روز را دوباره محاسبه کنید» in the result message (`recomputeNeeded`) and the panel |
| 3 | Concurrency: two fetches/uploads at once, or day closed between check and save | Medium | **Patched**: `Serializable` transaction; closed day re-checked inside it; `DbUpdateException`/`DbUpdateConcurrencyException`/`DbException` → 409 `save_failed` (Persian). Tests added |
| 4 | Confirm was a bare boolean; rows could change between dialog and save | Medium | **Patched**: client sends `confirmedCount`; any mismatch (pre-check or in the transaction) → 409 `confirm_replace` with the new count; UI asks again. Tests added |
| 5 | Sepidz warnings and returns-skipped PFAs were invisible | Low/Medium | **Patched**: `warnings` + `skippedZeroQtyCount` in the result, rendered in `renderSepidzResult` |
| 6 | Unmapped list included qty ≤ 0 lines; all-ignored day showed the "complete the mapping" message | Low | **Patched**: only qty > 0 listed; neutral `NothingToSaveMessage` when nothing unmapped |
| 7 | Failed-day path: the real bridge throws `SepidzException` for a single failed day, so the plan note «failed day → 502» was misleading | Low | **Patched**: `FailedDays` guard kept as a fallback; test with the real bridge's exception (400 `sepidz_error`, old rows kept); plan note corrected |
| 8 | UI state: date could change mid-fetch; stale messages across dates/actions | Low | **Patched**: `#salesDate` disabled while fetching; reload for `body.date`; messages cleared on date change and at each action start; UI test (cancel returns before `confirmReplace = true`) |
| 9 | SuperAdmin fetch writes to the page's facility while BOM run / Excel use `user.FacilityId` | Low | **Documented, not changed** (Implementation Notes) |
| 10 | Fallback mixing: an Excel upload on top of Sepidz rows upserts (does not replace) | Low | **Accepted**: Excel import behaviour unchanged by design (frozen «Never: changing the Excel import behavior») |
| 11 | Pointer to «نگاشت کالاهای سپیدز» is text, not a link | Low | **Accepted**: the central panel is a different module/session; a text pointer is enough |

## Verification
