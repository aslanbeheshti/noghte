---
title: 'Approval for edited branch transfer receipts'
type: 'feature'
created: '2026-11-28'
status: 'built'
baseline_revision: 'f9faaabad455da9ac407c11ca97294ee6b813dd2'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="branch staff draft, admins approve">

## Intent

Users on the Incoming Receipts screen with permission to edit can change quantities and save a local draft. An authorized SuperAdmin reviews original and proposed quantities and approves the draft for ERP. Full receive without edits retains its existing path. An impersonated branch session can edit under the existing policy and approves after returning to the actual SuperAdmin session.

## Boundaries & Constraints

Use only the existing transfer receipt creation and acceptance calls. Test only against fake ERP. Draft save and queue have no ERP writes. Retain old routes, URLs, IDs, JSON fields, and existing administrator direct receive where there is no draft. Scope staff to their own facility and admin review to assigned facilities. Persist a unique immutable pending draft per issuance, with auditable submitter and approver. Display real status to both roles and guard direct and quick receive against bypassing a pending draft.

## Acceptance Matrix

| Input | Expected result |
|---|---|
| Branch allowed, changed quantities and own issuance | Write draft in branch DB and zero ERP writes until approval |
| Branch direct edited receive or unedited receive while draft pending | Reject before ERP write |
| Branch denied or wrong facility | Reject |
| SuperAdmin with access reviews pending item | Original/edited quantities visible and existing ERP receipt flow only on approval |
| Retry/repeated click | No duplicate draft or ERP receipt; existing matching ERP receipt resumed, mismatched one blocked |
| Admin with no access or branch role tries approval | Reject before ERP |

</frozen-after-approval>

## Code Map

- `Modules/Branch/Application/Services/TransferService.cs` and `Modules/Branch/Controllers/TransferController.cs` own the existing accept flow. Keep ITransferService source compatibility for implementations. Prefer a second partial TransferService file or a small cohesive service. Existing tests construct TransferService directly, so preserve the constructor call with optional dependencies or overload.
- `Modules/Branch/Application/Common/TransferDtos.cs` holds typed issuance and receipt items. Full list uses existing pending ERP GET. Add DB metadata to incoming DTO or retrieve drafts in same UI. Use `IFacilityErpCredentialResolver` for admins without credentials for the destination, consistent with BranchOrderService.
- `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs` and `Migrations/Branch` for one additive draft table. Composite item/unit group validation supports existing issuance rows. Use limited-length metadata and JSON for complete original/proposed receipt items.
- `wwwroot/branch/transfer.html` owns incoming/confirmed tabs, local edit state and quick receive. Add admin draft queue in the same view, searchable by browser or basic list, and keep server checks authoritative. Disable controls on in-flight submit/approve. Make pending clear after reload.
- `Tests/PricingEngineTests/TransferReceiveTests.cs` has fake ERP and expected direct edited receive tests which must be adjusted. Add scoped endpoints in EndpointTableTests. Test local persistence, mismatched scope, permissions and approvals with SQLite/fake ERP.

## Tasks & Acceptance

- Implement per-issuance lock shared by full receive, save and approval and the unique stored key. If a prior ERP attempt is ambiguous, retry only through strict ERP lookup before writes. Before accepting an ERP receipt already present for an approved draft, verify that its destination and items match the saved draft. Never accept a mismatched ERP receipt.
- Provide explicit Branch/SuperAdmin route guards. Bind the admin filter or check facility access server-side on list and approval. Persist final status only after ERP success and surface failures for retry.
- Add branch draft and admin approval UI to transfer.html. Preserve existing full/no-edit behavior.
- Verify focused fake tests, full tests, syntax and local preview; do not execute a live ERP transfer. Use generated migration and preserve existing LF.

## Implementation Notes

- Draft submit uses the existing ERP issuance read and stores original and proposed amounts in a new branch table. The branch has one submitted draft per issuance. Access to an admin queue is limited by branch role and facility access.
- Approval uses the pre-existing transfer receipt creation and acceptance paths. It confirms the related issuance, branch, and amounts before acceptance. The database reserves a creation attempt atomically, and an ambiguous creation is resumed only from an existing matching ERP receipt.
- The preview shows original and proposed amounts before approval. A completed draft is marked approved in the incoming view and shown with the approver in confirmed receipts.

## Review Triage Log

- Patched strict lookup, the explicit quantity requirement, validation of source issuance type and status, and matching the ERP receipt to the original issuance.
- Patched retry after definitive ERP rejection and database reservation before attempting creation, as well as refreshed status in both receipt tabs.
- The ordinary full-receive workflow and its pre-existing authorization rules keep their original contract. The new draft gate also prevents the ordinary path from sending an issuance with a pending draft.
- Deferred a supervised recovery action for incompatible or unresolved drafts. The UI reports the conflict and keeps the draft for review.

## Verification

- Tested draft save, permission and facility boundaries, normal receive, approval, mismatched ERP receipts, unknown creation recovery and definitive ERP rejection using a fake ERP.
- Exercised the allowed branch, disabled branch and SuperAdmin workflows in Chrome with mocked HTTP. Verified the local receipt page and authenticated admin queue.
- Verified the additive SQL migration and applied it to the local development database.
- Full solution tests passed 1,724 with one known skip.
