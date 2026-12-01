---
title: 'Allowed waste issuance reasons for branches'
type: 'feature'
created: '2026-11-29'
status: 'built'
baseline_revision: 'd6bd106b079a55e634585b9c7bdc72fccde1b1ef'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['self-review', 'edge-case', 'verification', 'intent-alignment']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="administrator selects the branch waste reasons">

## Intent

When branch staff select waste issuance, show the active ERP reason codes selected by the administrator. An administrator can edit the shared list from the branch issuance page. Use stable ERP codes and apply the same restriction at submission.

## Boundaries & Constraints

The administrator has a local setting shared by all branches. Until it is first saved, the current active ERP list is the default. A saved choice contains at least one active reason. Use the existing application settings table under a dedicated key. Keep the existing ERP issuance route and avoid exercising real writes during verification.

## Acceptance Matrix

| Scenario | Expected |
|---|---|
| First deployment before a save | The active ERP list is displayed and the usual issuance path is available |
| Administrator saves selected active codes | Branch dropdown filters to current active codes |
| Branch submits an excluded code, or ERP deactivates a configured code | Validation fails before ERP posting |
| Invalid admin request or ERP lookup failure | Previous saved selections remain in effect |
| Other issuance purposes | Their dropdown and registration rules remain the same |

</frozen-after-approval>

## Code Map

- `IssuanceService.cs` owns the existing waste enum and registration. Keep ERP order and validate waste requests using the same active catalog and local allowed codes. Read admin options with branch ERP credentials when necessary.
- `IssuanceController.cs` adds explicit SuperAdmin list and save endpoints. `AppDbContext.AppSettings` holds JSON, following the existing key/value shape; no new schema.
- `wwwroot/branch/issuance.html` owns the waste dropdown and its submit state. Add a compact administrator-only checkbox editor with save feedback and use the filtered list for ordinary branches.
- Update `EndpointTableTests` and add fake ERP/SQLite coverage for filtering, persistence and blocked writes.

## Implementation Notes

- The selected codes are stored under a dedicated key in the existing settings table. The setting is shared across branches, and the active ERP catalog is the default before the first save.
- The admin editor reads the active catalog and stores a validated set of codes. Branch issuance uses the same current set on the server and checks that a selected code is active before submitting a configured waste issuance.

## Review Triage Log

- Reviewed role boundaries, stale and inactive ERP codes, empty and invalid admin submissions, missing and failed ERP reads, and existing behavior for other issuance purposes.
- The checkbox editor reloads its catalog when reopened. The waste dropdown ignores stale asynchronous responses and disables only waste registration when no reasons can be loaded.

## Verification

- Full solution tests passed 1,725 with one known skip.
- Checked inline JavaScript syntax and Chrome flows for a branch and SuperAdmin using mocked HTTP.
- The local administrator endpoint read 17 active reasons from the live ERP. Issuance posting was exercised with fake ERP.
