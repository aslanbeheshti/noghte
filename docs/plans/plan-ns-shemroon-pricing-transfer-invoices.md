---
title: 'NS Shemroon Pricing App — invoices from ERP transfer issuances'
type: 'feature'
ticket: ''
created: '2026-10-05'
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

**Problem:** Branch invoices are entered by hand today. The goods actually leave the central warehouse on ERP transfer issuances (حواله‌ی انتقال). In the real ERP these have purpose 7 «انتقال», are approved with status 2, and go to branch warehouses. Each line has a PFA, qty and unit, and `unitPrice` is "0". The user wants every central-warehouse transfer to a branch priced from that day's saved prices and invoiced to that branch.

**Approach:**
- Read the central (reference) warehouse's approved transfer issuances from the ERP.
- Turn each one into exactly one branch invoice, priced from the saved daily snapshot of the transfer date, with a price method the user picks.
- Invoices are issued two ways: automatically in the nightly job, and from a new review page where the user issues selected transfers or all of them.
- The existing manual invoice stays, labelled «دستی».

## Boundaries & Constraints

**Always:**
- **ERP access:** read-only. Use `issuances?FacilityId={ref}` (paged) and `issuances/{id}` for the items.
- **Eligible transfers:** `purpose == 7`, `status == 2`, and `destinationFacilityId` equal to the `ErpFacilityId` of an active `Branch`. Transfers to non-branch warehouses (for example انبار تولید 5 and انبار تولید غذای ایرانی 45) are listed as «انبار داخلی — بدون فاکتور» and never invoiced.
- **One transfer gives at most one active invoice:** the invoice stores `ErpIssuanceId` and `ErpReferenceNo`, with a unique filtered index on active invoices with an `ErpIssuanceId`. Re-running never duplicates. A cancelled transfer invoice can be re-issued.
- **Price date and method:**
  - The price date is the snapshot of the transfer's `occuredOn` Tehran day. If there is none, use the latest snapshot before it, with the warning «قیمت روز حواله ذخیره نشده؛ از {date} استفاده شد». If no earlier snapshot exists, the transfer is blocked.
  - The method is chosen by the user on the review page. Nightly uses the new setting «روش قیمت فاکتور حواله» (default میانگین متحرک).
- **Line quantity:** the issuance qty is in the line's `unitId`, converted to the snapshot item's unit (the product base unit):
  - same unit as the PFA unit → qty × unitFactor;
  - otherwise the ERP unit conversion;
  - a missing conversion blocks the line.
- **Pricing and totals:** unit prices and totals are computed on the server and stored on the lines. This uses the existing invoice rules: rounding, an «ناقص» flag for incomplete prices, and StockAtIssue = null for transfer invoices.
- **Blocked transfers:** a transfer is blocked (not issued) if any line has no price under the chosen method, has an unknown PFA, or has no conversion. The review page shows the reasons. Nightly skips it and logs it, and it stays pending for the next run or a manual issue after the prices are fixed.
- **Nightly:** after the daily price snapshot step, issue all eligible, unblocked, not-yet-invoiced transfers dated before today (Tehran). This is controlled by the setting «صدور خودکار فاکتور حواله» (default on). Invoices are created as `system`.
- **ERP status drift:** if an invoiced transfer later has ERP status other than 2 (rejected or cancelled), the invoice is flagged «حواله در ERP تغییر کرده» in the list. It is not auto-cancelled.
- **The invoice** shows the ERP reference number on screen, in print and in Excel, and has Source = «حواله» or «دستی».
- **Roles:** the review page and issuing are for Admin, Finance and Warehouse. Settings are Admin only.
- **UI:** follows the new white, pink and black design system (`wwwroot/css/app.css`, `js/ui.js`).

**Never:**
- No ERP writes, including writing prices back to issuances.
- No change to snapshot pricing, the manual invoice flow or the numbering scheme.
- No invoicing of non-approved transfers or of transfers to non-branch warehouses.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Happy path | Approved transfer to branch تجریش on 07/10, snapshot for 07/10 exists, avg method | One invoice with the ERP ref, lines priced from the 07/10 snapshot, Source = حواله | — |
| Idempotent | Same transfer, run again (nightly or manual) | No new invoice | — |
| Internal warehouse | Transfer to انبار تولید (5) | Listed as internal and not invoiced | — |
| Not approved | Status temp or rejected | Not listed as pending | — |
| No snapshot that day | No 07/10 snapshot; 07/09 exists | Priced from 07/09 | Warning on the invoice |
| No snapshot at all | No snapshot on or before the date | Blocked | Reason shown |
| Unpriced line | One line has no price under the method | Whole transfer blocked; nightly skips it | Reason names the item |
| Unit conversion | Line in grams, product in kg | Qty converted ÷1000 | Missing conversion → blocked |
| Cancelled then re-issue | Transfer invoice cancelled | Shows as pending again and can be re-issued with a new number | — |
| ERP status drift | Invoiced transfer later rejected in ERP | Invoice flagged in the list | — |
| Method choice | User picks آخرین قیمت خرید on the review page | Lines priced with LastPrice | — |
| Nightly off | Setting off | Nightly issues nothing; the review page still works | — |

## Decisions added during review (2026-10-05, human)

- **Cancelled transfer invoices:** a transfer whose invoice was cancelled is never auto-issued again by the nightly job. It shows on the review page as «باطل‌شده» and only a user can re-issue it manually.
- **Auto-issue start date:** nightly auto-issue only covers transfers dated on or after a new setting «صدور خودکار از تاریخ». It is empty by default, and empty means no auto-issue. Earlier transfers are issued manually from the review page.

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `Infrastructure/ErpClient/ErpReader.cs`, `IErpClientReader.cs`, `ErpDtos.cs`:
  - Add `GetIssuancesAsync(facilityId)` (paged). Real fields: id, referenceNo, occuredOn, status, statusName, purpose, purposeTitle, destinationFacilityId, destinationFacilityTitle, description.
  - Add `GetIssuanceAsync(id)`. Its items have productFeatureApplicabilityId, productFeatureApplicabilityTitle, qty, unitId, unitTitle, rowNo.
  - Real sample: issuance 18 (ref 1405-01-02-0000003) to facility 40 (جمسنتر).
- `Application/Invoices/InvoiceService.cs`: reuse the snapshot pricing, rounding, numbering-with-retry and incomplete flag. Add a `CreateFromTransferAsync` path that bypasses the stock read.
- `Domain/Entities/Invoice.cs`: add `ErpIssuanceId` (int?), `ErpReferenceNo`, `Source` (manual / transfer) and `PriceWarning`. Add a migration with the unique filtered index.
- `Domain/Entities/Branch.cs`: `ErpFacilityId` already maps branches to ERP warehouses (the reference warehouse is rejected as a branch).
- `Infrastructure/BackgroundJobs/NightlyPricingService.cs`: add the transfer-invoice step after the snapshot step, controlled by the new settings.
- `Application/Common/PricingSettings.cs`, `SettingsService.cs` and the settings UI: «صدور خودکار فاکتور حواله» (bool, default true) and «روش قیمت فاکتور حواله» (`avg` | `last`, default `avg`).
- `wwwroot/index.html`, `js/app.js`, `js/ui.js`, `css/app.css`:
  - New view «حواله‌های انتقال»: date range, method select, status chips (در انتظار / مسدود / صادرشده / داخلی), a table with ref, date, branch, line count, previewed total and reasons, and buttons «صدور انتخاب‌شده‌ها» and «صدور همه».
  - The invoice list and print show the ERP ref and a Source badge.

## Tasks & Acceptance

**Execution:**
- [x] ERP reader and DTOs -- issuances list and detail.
- [x] Invoice entity and migration -- the transfer fields and index.
- [x] `Application/Invoices/TransferInvoiceService.cs` -- list and classify transfers (pending / blocked with reasons / issued / internal / not approved), preview pricing, issue one or many through the InvoiceService path, and detect ERP status drift.
- [x] `Controllers/TransfersController.cs` -- the endpoints: `GET ?from&to&method`, `POST issue {ids, method}`, and `POST issue-all {from, to, method}`.
- [x] Nightly job and settings -- the auto-issue step and the two settings.
- [x] UI -- the transfers view plus the source badge and ERP ref on invoices.
- [x] Tests -- one per matrix row, using FakeErpReader issuances and SQLite.

**Acceptance Criteria:**
- Given the real ERP and a saved snapshot for a past day with approved branch transfers, when «صدور همه» is pressed for that day, then each transfer becomes one invoice to the right branch with the ERP ref and correct totals, and pressing it again creates nothing.
- Given nightly auto-issue is on, when the nightly job runs, then yesterday's eligible transfers are invoiced after the snapshot step, and blocked ones remain pending with reasons.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all pass
- `dotnet ef database update` -- expected: applied

**Manual checks:**
- The review page against the real ERP is read-only (preview only). Do not issue against real data until the human approves, because the dev DB holds a real ERP connection and nightly is currently disabled in the dev DB.

## Review Triage Log

### Pass 1 (2026-10-05). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment (re-run after rate-limit failures)

Counts: high 0, medium 6, low 10, false 1, plus 4 gaps (patch). The two human decisions above came out of findings 1 and 2.

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | Nightly re-issues a deliberately cancelled transfer invoice | medium | patch (human decision) | `BuildCoreAsync` checks active invoices only |
| 2 | The first nightly run back-issues the whole history without review; the nightly range is uncapped | medium | patch (human decision) | `RunNightlyAsync` runs from the first snapshot to yesterday |
| 3 | Drift is checked against the current reference facility, so changing it flags every old invoice; GET writes drift for all invoices | medium | patch | `UpdateDriftAsync`. Store the source facility on the invoice and limit the update to the listed range |
| 4 | A non-InvoiceException in `IssueRowsAsync` aborts the batch (500) | medium | patch | Catch, add to Skipped, continue |
| 5 | TransferAutoIssue is gated behind NightlyEnabled | medium | patch | `TickAsync`. Nightly is currently disabled in the dev DB, so auto-issue would never run |
| 6 | Unbounded `ids` on POST issue | medium | patch | Cap it |
| 7 | Transfers with an unparseable date are silently excluded | low | patch | Include them as blocked with a reason |
| 8 | JsonException from issuance parsing becomes a 500 | low | patch | Map it to ErpException(422) |
| 9 | UnitId 0 is treated as the PFA unit | low | patch | Block it |
| 10 | Preview line totals vs merged invoice rounding | low | patch | Build the preview from merged lines |
| 11 | Zero or negative qty ERP rows are dropped silently | low | patch | Add a warning |
| 12 | UI: hidden-by-search rows are still issued; search not reapplied after re-render | low | patch | Direct |
| 13 | Gaps: reverse conversion, 409 path inside `SaveWithNumberAsync`, `TickAsync` with an existing snapshot, Detail JSON fields | gap | patch | Pre-verified |
| 14 | Two branches share one ErpFacilityId | false | reject | The phase-2 Branch has a unique filtered index on ErpFacilityId |
| 15 | Finance may issue transfers while manual issue is Admin/Warehouse only | low | reject | The plan grants Admin/Finance/Warehouse for transfers |
| 16 | Excel lines sheet lacks price warning and drift; drift shown for cancelled invoices | low | reject | Cosmetic |

- Pass 1 outcome: all patches and both human decisions applied (new migration TransferSourceFacility). Orchestrator re-verification: build has 0 warnings, 188 of 188 tests pass, database up to date. Real-ERP read-only check for 1405/07/01–07/12: 162 transfers, 62 internal (production warehouses), 100 to branches, all blocked because no real price snapshot exists yet (only old mock snapshots). Nothing issued. All 9 branches are mapped.
