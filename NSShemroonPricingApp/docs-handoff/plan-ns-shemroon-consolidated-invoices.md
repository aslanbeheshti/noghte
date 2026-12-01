---
title: 'NS Shemroon pricing — consolidated invoice («فاکتور تجمیعی») from issued invoices, daily or weekly'
type: 'feature'
ticket: ''
baseline_revision: '32a88df5302bdf6db2edba4b4d5915ca5ce61345'
created: '2026-11-10'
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

**Problem:** A branch receives many invoices per day or week (one per ERP transfer). Finance and the branch want one merged invoice for a day or a week.

**Approach:**
- On «فاکتورهای صادرشده», a new «فاکتور تجمیعی» action builds a consolidated invoice. Inputs:
  - branch;
  - kind: goods or staff meal;
  - period: one Jalali day («روزانه») or one Saturday–Friday Jalali week («هفتگی»).
- The system gathers every **active** invoice of that branch and kind whose SendDate falls in the period. The user sees a preview and can untick invoices, then issues it.
- The consolidated invoice is a **separate document**, stored in new tables. It is **not** a row in `Invoices`.
- **Original invoices stay active and unchanged.** They show the label «تجمیع‌شده در {number}». An invoice can belong to only one active consolidated invoice.
- Reports, dashboards, sales comparison and approvals keep reading `Invoices` only, so nothing is counted twice.
- Lines are merged per item: same PfaId + unit + unit price → one row with summed Qty and LineTotal. A different unit price stays a separate row.
- The print and Excel list the source invoice numbers. The print uses the same layout and the same A5/A4 option as invoices, titled «فاکتور تجمیعی».
- Cancelling a consolidated invoice frees its invoices for a new one.
- **Roles:**
  - Admin, Finance and Warehouse can create, view and print;
  - Admin and Finance can cancel;
  - markup columns follow the existing `CanSeeMarkup` rule.

User request, 2026-11-10: «امکان تجمیع چند فاکتور و تبدیل به یک فاکتور، فاکتورهای صادر شده رو بتونیم ادغام کنیم و تبدیل به فاکتور تجمیعی کنیم، به صورت روزانه و هفتگی». The user had no preference on the follow-up questions, so the recommended defaults above were adopted:
- originals stay;
- automatic gathering per branch, kind and period, with untick;
- merged lines per item and price;
- the roles above.

## Boundaries & Constraints

**Always:**
- **Additive only:** new tables `dbo.ConsolidatedInvoices` and `dbo.ConsolidatedInvoiceMembers` (InvoiceId → ConsolidatedInvoiceId), plus lines. Use a new AppDbContext migration `ConsolidatedInvoices`, new endpoints under `api/consolidated-invoices`, and new UI. No renames, and no changes to `Invoices` columns.
- **Numbering:** `TJ-` + Jalali yyMMdd of creation + `-NNN`, unique, with the same retry approach as `InvoiceService.SaveWithNumberAsync`.
- **Snapshot:** the header and lines are frozen at issue time. If a member invoice is cancelled later, the consolidated invoice shows a warning «فاکتور {n} لغو شده است». It does not change silently.
- **Concurrency:** two users consolidating the same invoice → the second gets 409. Use a filtered unique index on the member InvoiceId for active consolidated invoices only, or an equivalent check.
- **Dates:** Tehran time; weeks are Saturday-start Jalali.
- Persian UI; works at phone width.

**Never:**
- ERP writes.
- Changing, cancelling or renumbering the original invoices.
- Changing what any report or dashboard counts.
- Mixing branches or kinds in one consolidated invoice.
- Including cancelled invoices.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Daily | Tajrish, goods, 1405/08/19; 3 active invoices | Preview: 3 invoices; issue → TJ-050819-001 with merged lines and total = sum of the 3 | — |
| Weekly | Tajrish, goods, week of 1405/08/17 | All active invoices from Sat 08/17 to Fri 08/23 | — |
| Same item twice | Item X 2 kg @100 + 3 kg @100 | One row: 5 kg, 500 | — |
| Different price | X @100 and @110 | Two rows | — |
| Untick | One of 3 unticked | Built from 2; the unticked one stays free | — |
| Already consolidated | An invoice in an active consolidated invoice | Shown greyed «تجمیع‌شده در …», not selectable | API: 409 |
| Nothing to merge | No free active invoices | Message «فاکتوری برای تجمیع نیست» | 400 |
| Cancel consolidated | Admin cancels | Status Cancelled; invoices free again | Second cancel 409 |
| Member cancelled later | An original is cancelled after consolidation | The consolidated view shows the warning; totals unchanged | — |
| Reports | Any dashboard or comparison | Same numbers as before | — |
| Wrong role | Viewer creates; Warehouse cancels | — | 403 |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Invoices:**
  - `Domain/Entities/Invoice.cs` and `InvoiceLine.cs` are the source data. Reuse `InvoiceKinds` (`Title()`, `IsBranchInvoice`) and `InvoiceStatuses`.
  - `Infrastructure/Persistence/AppDbContext.cs` ~127-172 holds the invoice config pattern, including the filtered unique index `IX_Invoices_ErpIssuanceId_Active`, which serves as the model for the member index.
  - `Migrations/`: the latest is `20261110111659_HifoBrandFoodCostRedline`. Generate with `--configuration Release` and convert to LF.
- **Service:** `Application/Invoices/InvoiceService.cs` has `SaveWithNumberAsync` ~463, `NextNumberAsync` ~502, the `CancelAsync` conditional update ~517 and `Query` ~545. Copy their patterns into a new `ConsolidatedInvoiceService`, and do not change them.
- **Controller:** `Controllers/InvoicesController.cs` shows the role patterns and the `Roles.CanSeeMarkup` use. Put the new `ConsolidatedInvoicesController` at `api/consolidated-invoices` with:
  - `preview` (GET);
  - create (POST);
  - list (GET);
  - get by id (GET);
  - Excel (GET);
  - cancel (POST).
- **Excel:** `Application/.../ExcelExportService.BuildInvoices` ~247 has the A5 page setup at ~237.
- **UI:** in `wwwroot/pricing/index.html`, the invoices view is the `data-v="invoices"` nav at line 45. In `js/app.js`:
  - `invoiceHtml` 2302, `paperSize` 2329, `printInvoice` 2336, `viewInvoice` 2357, `listInvoices` 2426;
  - wiring ~4524.

  Changes:
  - Add a «فاکتور تجمیعی» button that opens a dialog (branch, kind, روزانه/هفتگی, date) → preview with tick boxes → «صدور فاکتور تجمیعی».
  - Add a «فاکتورهای تجمیعی» sub-list (view, print, Excel, cancel).
  - Show the «تجمیع‌شده در …» badge on rows of the existing list. The list API gets an additive `consolidatedNumber` field.
- **Do not touch:** the readers in `SalesComparisonService`, `DashboardService`, `InvoicePeriodApprovalService`, `AssistantTools` and `TransferInvoiceService`.
- **Tests:** `Tests/PricingEngineTests/InvoiceTests.cs` has the fixtures. Put the new tests in `ConsolidatedInvoiceTests.cs`. `EndpointTableTests` needs only `RoleAuthorize` on each action.

## Tasks & Acceptance

**Execution:**
- [x] Entities, DbContext config and migration `ConsolidatedInvoices`. Header: Number, BranchId, BranchTitle, Kind, PeriodType day/week, PeriodFrom, PeriodTo, Total, Status, created and cancelled audit fields. Lines and members.
- [x] `ConsolidatedInvoiceService`: preview, create (merge lines, numbering, concurrency 409), list, get (with the cancelled-member warning), cancel, Excel.
- [x] Controller with roles; the additive `consolidatedNumber` on the invoice list DTO.
- [x] UI: dialog, preview, list, print (A5/A4) and badge.
- [x] Tests for every matrix row, including the report-parity check (the dashboard and sales comparison are unchanged after consolidation).

**Acceptance Criteria:**
- Given 3 active goods invoices for Tajrish on 1405/08/19, when Finance issues a daily consolidated invoice, then a TJ- invoice with the merged lines and the summed total exists, the 3 invoices show «تجمیع‌شده در TJ-…», and the dashboard totals are unchanged.

## Implementation Notes

- **Files (NSShemroonPricingApp):**
  - new `Domain/Entities/ConsolidatedInvoice.cs` (`ConsolidatedInvoice`, `ConsolidatedInvoiceLine`, `ConsolidatedInvoiceMember`, `ConsolidatedPeriodTypes`);
  - new `Application/Invoices/ConsolidatedInvoiceService.cs`, `Controllers/ConsolidatedInvoicesController.cs`, migration `20261110141803_ConsolidatedInvoices`;
  - additive edits: `AppDbContext` (3 tables), `Program.cs` (DI), `ExcelExportService` (`BuildConsolidatedInvoiceSheet`, `ConsolidatedTitle`), `InvoicesController.List` (`consolidatedId`, `consolidatedNumber`), `wwwroot/pricing/index.html`, `js/app.js`, `css/app.css`;
  - tests: `Tests/PricingEngineTests/ConsolidatedInvoiceTests.cs` (20).
- **Concurrency:** members carry `IsActive` (set false when the consolidated invoice is cancelled, in the same transaction as the conditional status update). Filtered unique index `IX_ConsolidatedInvoiceMembers_InvoiceId_Active` on `InvoiceId WHERE [IsActive] = 1`. A pre-check gives 409 with the other TJ number; a race caught by the index also gives 409.
- **Merge:** key = PfaId + Unit + final UnitPrice; rows in first-appearance order (invoices by SendDate, Number; lines by RowNo). Internal `BaseUnitPrice`/`MarkupPct` are kept only when every merged source line has the same value, else null (UI shows «متفاوت»). Total = Σ merged LineTotal = Σ source invoice totals.
- **Snapshot:** members also store number, send date, total and ERP reference at issue time. The get/Excel warnings come from a live join to `Invoices.Status`; amounts never change.
- **Kinds:** only goods and staff_meal (center_consumption → 400). Staff-meal title is «فاکتور تجمیعی غذای پرسنلی».
- **Excel:** branch-facing, like the single-invoice Excel: no base price or markup (markup is only in the Admin/Finance detail API/drawer). Sheet 2 lists the source invoices.
- **UI:** «فاکتور تجمیعی» button on «فاکتورهای صادرشده» opens a form in the side drawer (works at phone width). A «فاکتورهای تجمیعی» card under the list uses the same date/branch/status/kind filters (period overlap). The status cell of each invoice row shows the «تجمیع‌شده در …» badge, which opens that consolidated invoice. `printInvoice` now calls a shared `printDoc(html)` (same A5/A4 behaviour).

## Plan Change Log

- 2026-11-10 (implementation): the matrix row «Weekly … week of 1405/08/17 → Sat 08/17 to Fri 08/23» has the wrong weekday. 1405/08/17 is a Sunday (2026-11-08); the Saturday–Friday week containing it is 1405/08/16 – 1405/08/22. The rule «weeks are Saturday-start Jalali» was implemented, and the test asserts 08/16–08/22. Frozen intent unchanged.

## Review Triage Log

### Pass 1 (2026-11-10)

**Verdict counts:** high 0, medium 4, low 14, false 1, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | No DEPLOY note; InvoicesController.List now joins the new table, so the invoices page 500s until schema runs | medium | patch | Upgrade section; schema.sql is built at handoff |
| 2 | Race: member cancelled between read and insert ends up in a TJ | medium | patch | Re-check status in a transaction; 409 |
| 3 | 409 re-preview re-ticks invoices the user unticked; a stale 400 does not refresh | medium | patch | Keep previous ticks and query |
| 4 | Cancelling a member invoice gives no warning | medium | patch | Confirm text names the TJ |
| 5 | Out-of-range date → AddDays throws → 500 | low | patch | Persian 400 |
| 6 | Controller duplicates ActiveMembershipAsync; badge after cancel untested | low | patch | Reuse the service; extend the test |
| 7 | List overlap and filters, number-clash retry, Excel amounts untested | low | patch | Tests |
| 8 | Other DbUpdateExceptions rethrown → 500 | low | reject | Unexpected DB errors should surface; same as InvoiceService |
| 9 | API accepts inactive branches, UI lists only active | low | reject | Harmless; past invoices of a closed branch may need consolidating |
| 10 | Merged rows: Qty × UnitPrice can differ by rounding from the summed LineTotal | low | reject | Summing the original line totals keeps the total equal to the originals |
| 11 | Excel rounds the toman unit price / total not the sum of displayed cells | low | reject | Same rounding as the existing single-invoice Excel |
| 12 | Cancelled members matched by number, not id | low | reject | Numbers are unique (DB index) |
| 13 | No audit log of unticked invoices | low | reject | Members are stored; unticked ones remain free |
| 14 | /api/invoices/excel lacks a «تجمیع‌شده در» column | low | defer | Follow-up |
| 15 | Report parity test omits approvals | low | reject | No reader changed; approvals read Invoices only |
| 16 | List accepts from > to and a negative branchId silently | low | reject | Returns empty / unfiltered, no harm |
| 17 | UI flow verified only by source-string checks | low | defer | No JS runner (already deferred for the redline) |
| 18 | Cancel-and-reissue lets the same goods appear in two active TJs | false | reject | By design: snapshot plus the «فاکتور n لغو شده است» warning (frozen Always rule) |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild71\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Preview, only if the user logs in: build a daily consolidated invoice from the local test data, print it in A5 and A4, then cancel it.
