---
title: 'Branch inventory count classes'
type: 'feature'
ticket: ''
created: '2026-11-28'
status: 'built'
baseline_revision: 'cb8f12e72e319f74fb54fa7ec78100e5a82638e6'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'intent-alignment']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="inventory count scope">

## Intent

Allow an administrator to assign A, B or C to individual branch inventory items. Branch users can count A, A+B or A+B+C. Match the branch order stars workflow by staging changes and applying them together with Save and Close, with a Cancel option.

## Boundaries & Constraints

Classifications are per facility and separate from order stars. Enforce assigned facility access and SuperAdmin editing on the server. Preserve the existing unfiltered count option, including unclassified items. Scope also applies to Excel and to the existing final confirmation. ERP inventory reads use existing branch credentials; final confirmation uses the existing correction path and must only be exercised with fake ERP. Schema and API changes are additive.

## I/O & Edge-Case Matrix

| Scenario | Input | Expected behavior |
|---|---|---|
| Facility isolation | Same ERP item in two branches | Independent classes and enforcement of authorized facility scope |
| Scope | A / A+B / A+B+C | Include only assigned items in the selected cumulative range |
| Legacy | Scope omitted | Existing workflows include unclassified items |
| Staged editing | Change or clear a class, then cancel or save | Cancel discards drafts; save applies only edited item IDs for that facility |
| Mixed counts | Unsaved B, switch to A; saved B still pending | B draft survives switching and A confirmation leaves B pending |
| Invalid changes | Duplicate IDs, nonpositive IDs or class outside 1–3 | Reject the entire change |
| Excel | Import a counted row outside selected scope | Reject before committing any of that import and explain the mismatch |

</frozen-after-approval>

## Code Map

- `wwwroot/branch/count.html` owns the branch count UI. Add a SuperAdmin view/editor using the existing branch picker data from `BranchOrder/facilities`; use `order.html` pin-edit UX as reference.
- `InventoryCountController.cs`, `InventoryCountService.cs`, `InventoryCountDtos.cs` and `IInventoryCountService.cs` own quantity save, confirmation and Excel. Use an optional nullable max class (1–3). The confirmation query must intersect pending entries with the class list before any ERP call.
- Add a facility-scoped classification controller with explicit roles and add `EndpointTableTests`. For editor item reads use `BranchInventoryReader`, the facility credential resolver used by `BranchOrderService.ErpClientForFacilityAsync`, and the standard ERP factory. Ensure partial reads are surfaced and saved rows absent from current stock remain editable.
- Add a BranchDbContext entity and EF migration under `Migrations/Branch` for one class per facility and ERP item. Persist only changed assignments.

## Tasks & Acceptance

- [ ] Add schema and facilities-scoped read/write APIs, validate inputs and check branch roles.
- [ ] Apply the scope in count UI, temporary save, Excel and existing final confirmation. Keep drafts when switching count scope.
- [ ] Add a role/scope route test and a SQLite service test with fake correction for subset confirmation and facility isolation.
- [ ] Verify full tests, JavaScript syntax, additive migration and local preview.

Given a saved B and A draft, when a branch selects A and confirms, then only A is sent through the existing correction flow. Given two facilities, when an admin changes class in one facility, then it appears only for that facility. Given a branch profile, when it requests another facility or tries to edit classifications, then access is denied.

## Implementation Notes

- The administrator stages changed items and saves them per facility. The counting client sends its eligible IDs in scoped confirmation requests.

## Plan Change Log

## Review Triage Log

- Medium, patched. Scoped confirmation checks the class snapshot displayed by the UI before any ERP request. A conflict reloads the class map while preserving entered quantities.
- High, patched. A facility lock serializes correction calls and scoped saves and imports within the process. Scoped writes preserve confirmed rows.
- Medium, patched. Excel import returns the exact stored item IDs so the UI gives imported rows precedence and retains other drafts.
- Medium, patched. The page distinguishes entered zero from blank and surfaces partial ERP inventory reads.
- Medium, patched. Classification edits require an explicit class field, handle competing inserts or deletes with a retryable response, and allow retrying an initial classification read.
- Medium, patched. An administrator assigned to a facility still has access to the existing count workflow for that facility.
- Low, deferred. A previously stored pending row may be absent from the live ERP inventory. The confirmation dialog identifies the selected scope and covers all pending counts in that scope. A dedicated list of saved pending rows is tracked in deferred work.
- Verification lenses covered direct service tests, endpoint metadata and facility scope, live ERP catalog reads, and real Chrome builds with mocked save, import and confirmation. The edge-review prompt was inaccessible to the reviewer and the primary agent traced those paths directly.

## Verification

- `dotnet test NSShemroonPricingApp.slnx` passed 1,720 tests with one known skip.
- Node verified both inline scripts in `count.html` and syntax of `wwwroot/branch/js/common.js`.
- The idempotent Branch migration script adds the classification table. The migration ran on local SQL Server.
- Chrome exercised branch scope selection, zero quantity, imported quantities and existing drafts, scoped confirmation and changed classes. It also exercised administrator staging and cancellation.
- The local administrator editor read 250 items through the live ERP. Correction ran against a fake service during tests.
