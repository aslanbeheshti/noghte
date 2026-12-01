---
title: 'Branch-specific cost centers on issuance'
type: 'feature'
created: '2026-11-29'
status: 'built'
baseline_revision: '1df45be01421cc713c2eebfd16293e9ee12817e5'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['self-review', 'edge-case', 'verification', 'intent-alignment']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="branch-specific cost center">

## Intent

Show only the current branch's cost center for staff and consumables issuances and select it automatically when available. The server must reject another branch's cost center.

## Boundaries & Constraints

Match an active ERP cost center by exact normalized facility title, with an explicit normalization for the known Shemroon Borani spelling difference. Use the trusted facility ID and configured name, with the profile name as fallback when there is no configured facility. An ambiguous or missing match requires an explicit administrator assignment. SuperAdmin can assign or restore automatic matching for facilities they are allowed to manage. Existing ERP writes and other issuance purposes stay on their existing path.

## Acceptance Matrix

| Input | Expected |
|---|---|
| Baghe Ferdows branch and active same-title center | Only Baghe Ferdows appears and is automatically selected |
| Employee or consumables request sends another active center | Reject before ERP posting |
| No exact match or ambiguous matches | Explain that an admin assignment is needed |
| SuperAdmin assigns an active center for a permitted branch | Only that branch uses the explicit code |
| Restricted admin attempts an unrelated facility | Reject |
| Configured center disabled in ERP | Reject affected branch's two issuance purposes until corrected |

</frozen-after-approval>

## Code Map

- IssuanceService reuses the existing active ERP cost center catalog for listing and registration. Save optional overrides as facility-specific keys in AppSettings. Reuse ERP credential fallback from waste settings.
- IssuanceController exposes scoped SuperAdmin read and save actions and keeps the existing cost-center route.
- issuance.html auto-selects the branch center and provides a compact admin facility/center editor. The existing waste editor keeps its behavior.
- BranchIssuanceCostCenterTests and EndpointTableTests cover the mapping, ERP write guard, and scoped role attributes.

## Implementation Notes

- Branch issuance resolves the center from the authenticated facility. A configured ERP code takes precedence and must still be active. Otherwise a unique normalized title match is required.
- The local override is a facility-specific setting. SuperAdmin can assign a current ERP center or restore automatic matching for an authorized facility.

## Review Triage Log

- Reviewed facility scope, duplicate names, inactive assignments, stale branch selections, and fallback ERP credentials for administrators.
- A live read matched seven configured facilities including Baghe Ferdows. Tajrish requires an explicit assignment because its name has no unique active match.

## Verification

- Full solution tests passed 1,731 with one known skip.
- Checked inline JavaScript and Chrome flows for a matched branch, an unmatched branch, and the admin editor.
- Verified the live ERP catalog and local administration endpoint through read-only requests. All issuance writes were tested with the fake ERP.
