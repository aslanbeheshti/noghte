---
title: 'NS Shemroon Pricing App — branch invoice page based on that day''s transfers'
type: 'feature'
ticket: ''
created: '2026-10-06'
status: 'built'
route: 'full'
route_source: 'auto'
review: ''
review_source: ''
lenses_ran: []
review_loop_iteration: 0
context: []
baseline_revision: 'NO_VCS'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** The «صدور فاکتور شعبه» page builds an invoice by hand-picking items from central-warehouse stock. The human wants a branch invoice to be based on the ERP transfer issuances (حواله‌ی انتقال) issued to that branch on that day.

**Approach:** The default mode of the page becomes «از حواله‌های روز».
- The user picks a branch and a send date (default today).
- The page lists that branch's approved transfer issuances from the central warehouse for that day, using the existing `TransferInvoiceService` classification and pricing:
  - one row per transfer: ERP ref, line count, preview total, state (pending / blocked with reasons / issued with its invoice number / cancelled);
  - expandable line preview;
  - a price-method select, defaulting to the setting.
- **One invoice per transfer** (human decision): a «صدور فاکتور» button per pending transfer and «صدور همه» for the day. Issued rows show their number with view and print buttons.
- Prices come from the saved snapshot of the transfer's own day, otherwise the latest earlier one with a warning. The existing transfer rules apply.
- The current manual item picker stays as a second tab, «فاکتور دستی (موارد استثنا)», unchanged in behaviour.

## Boundaries & Constraints

**Always:**
- Reuse `TransferInvoiceService` (ListAsync / IssueAsync), the same rules, the same idempotency and the same roles (Admin, Finance, Warehouse can issue). Add an optional branch filter (`branchId`) to `GET api/transfers` rather than a new pricing path.
- Davur design system and existing components (KPI tiles: transfers that day, pending, blocked, issued total). Confirm dialog before issuing; toasts with results.
- Internal (non-branch) transfers are not shown here.
- Manual tab: existing ids and behaviour unchanged, labelled as for exceptions.

**Never:**
- No change to pricing rules, numbering, ERP writes (none), or the «حواله‌های انتقال» page behaviour.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Day with transfers | Branch تجریش, 07/14, 2 approved transfers | 2 rows. «صدور» on each, or «صدور همه», creates 2 invoices with ERP refs | — |
| Already issued | One transfer already invoiced | Row shows the invoice number with view and print; no issue button | — |
| Blocked | Missing price or snapshot | Row is blocked and shows the reasons; «صدور همه» skips it | — |
| No transfers | Branch or day without transfers | Empty state with a hint and a link to the manual tab | — |
| ERP down | ERP unreachable | Persian error and retry; the manual tab still works | 502 |
| Manual tab | Exception case | Existing manual flow works as before | — |

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `Controllers/TransfersController.cs`, `Application/Invoices/TransferInvoiceService.cs`: list (`from`, `to`, `method`), issue (`ids`, `method`). Add an optional `branchId` filter. The list rows already carry the branch, state, reasons, preview lines and the issued invoice number.
- `wwwroot/index.html` `#v-invoice` and `js/app.js`: manual invoice flow (`#i-*` ids, picker, lines). Wrap it in a second tab and add the transfer-based tab first. Reuse the transfers-page rendering helpers (`renderTransfers`, preview drawer) where possible.
- `Tests/PricingEngineTests/TransferInvoiceTests.cs`: add a branch filter test.

## Tasks & Acceptance

**Execution:**
- [ ] `TransfersController` and `TransferInvoiceService` -- optional `branchId` filter, plus a test.
- [ ] `index.html`, `app.js` and `app.css` -- the tabbed invoice page: «از حواله‌های روز» (default) and «فاکتور دستی».
- [ ] Browser check against the real ERP, preview only. Do not issue against real data.

**Acceptance Criteria:**
- Given a branch and day with approved transfers and a saved snapshot, when the page loads, then each transfer shows with its preview total, and issuing creates exactly one invoice per transfer.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all pass (build to a scratch OutDir if the dev server locks bin; the csproj-locating nav test is expected to fail only in that mode)

## Implementation Notes
- 2026-10-06: built by the implementation subagent.
  - Added a `branchId` filter on `ListAsync` and `GET api/transfers`.
  - The invoice page now has tabs: «از حواله‌های روز» (default) and «فاکتور دستی».
  - 255 of 256 tests pass; the failing one is the scratch-OutDir nav test.
  - Real-ERP check was read-only (blocked rows, empty state); the issue paths were tested with mocked responses.
  - The orchestrator restarted 5274 and the page loads.
- A formal 4-lens review was not run for this small, mostly-UI change (noted to the human).
- 2026-10-07 (human request): the day tab now takes a from/to range (`ib-from`/`ib-to`, default today, swapped if reversed, max 93 days) with a «تاریخ» column. «صدور همه» issues every pending transfer in the range, one invoice each. Verified read-only against the real ERP: تجریش 07/01–07/15 gave 19 transfers across 14 dates, with no console errors.
