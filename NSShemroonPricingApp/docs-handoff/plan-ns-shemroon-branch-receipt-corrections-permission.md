---
title: 'NS Shemroon branch «رسیدهای دریافتی» — per-branch on/off permission for «ثبت اصلاحات»; admin (and admin acting as a branch) always allowed'
type: 'feature'
ticket: ''
baseline_revision: '3f358c91018becb153a184cc173c6c7f3823daba'
created: '2026-11-16'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** on the branch page «رسیدهای دریافتی» (`wwwroot/branch/transfer.html`), every branch user can press «ثبت اصلاحات». That unlocks the received quantities and receives the transfer with edited quantities. Management wants to control this per branch.

**Approach:**
- Add a two-state permission «اجازه‌ی ثبت اصلاحات رسید» to each branch user's branch profile. In the shared «مدیریت کاربران» page (`wwwroot/users.html`), the admin turns it on or off in each branch user's branch section. In practice each branch user = one branch.
- **When off:**
  - the receipts page hides «ثبت اصلاحات»;
  - the branch can still receive the transfer exactly as sent («دریافت»);
  - the server refuses any receive that carries edited items, with 403 «ثبت اصلاحات رسید برای این شعبه غیرفعال است».
- **Always allowed:**
  - the SuperAdmin (admin) role;
  - any session where the admin entered as a branch (impersonation, `ImpersonatorUserId != null`), whatever the branch's own setting.
- **Default for existing and new branch users: on.** Nothing changes until the admin turns it off.

User request, 2026-11-16: «پنل شعبه، قسمت رسیدهای دریافتنی - دسترسی ثبت اصلاحات دو حالته شود - در مدیریت کاربران ادمین - ادمین دسترسی ثبت اصلاحات رو اکتیو و دی اکتیو کند برای هر شعبه جداگانه، ولی خود ادمین زمانیکه به جای شعبه ورود میزند دسترسی کامل اصلاحات رسید رو داشته باشد».

The default (on) was chosen so behaviour is unchanged after install.

## Boundaries & Constraints

**Always:**
- **Data, additive only:** a new column `branch.BranchProfiles.CanEditReceipts bit NOT NULL DEFAULT 1`, added by a new Branch migration `BranchProfileCanEditReceipts`.
- **API, additive only:** a new field on `BranchAccessDto`/`BranchAccessRequest` (optional on the request; omitted means unchanged), a new field on `CurrentUserInfo`, and a new field on `/api/auth/me`. No renames.
- **Server rule in `TransferController`/`TransferService` receive:**
  - When `request.Items` is non-empty: allowed if role is SuperAdmin, or `ImpersonatorUserId != null`, or the profile's `CanEditReceipts` is true.
  - Otherwise 403 with the Persian message, before any ERP call.
  - A receive with `items:null` is unaffected.
- **UI:**
  - The receipts page reads `canEditReceipts` from `/api/auth/me`. It is true for admin and during impersonation.
  - When false, it hides «ثبت اصلاحات», and the confirmed-corrections path never sends items.
  - In users.html, a checkbox «اجازه‌ی ثبت اصلاحات رسید» sits in the branch section, following the `HasAllFacilityAccess` (`ed-ball`) pattern.
  - Persian; works at phone width.
- **Saving the setting:** this already revokes the branch user's sessions (the existing `SetBranchAsync` behaviour). Keep it, so the new setting applies at once, and say so in the hint.
- **ERP:** no new ERP calls. Tests never call the real ERP.

**Never:**
- Changing who can receive at all.
- Touching the ERP receive calls themselves.
- Changing pricing-panel roles.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Default | Existing branch user after migration | CanEditReceipts = true; «ثبت اصلاحات» visible; edited receive works | — |
| Turned off | Admin unchecks for Tajrish-Branch | Tajrish sees no «ثبت اصلاحات»; «دریافت» (full) works | — |
| Bypass attempt | Tajrish (off) POSTs receive with items | No ERP call | 403 Persian |
| Full receive when off | Tajrish (off) POSTs items:null | Received as today | — |
| Admin | SuperAdmin receives with items | Allowed | — |
| Impersonation | Admin enters as Tajrish (off) | «ثبت اصلاحات» visible; edited receive allowed | — |
| Turned back on | Admin re-checks | Tajrish can edit again (after the forced re-login) | — |
| Old client | PUT branch without the new field | Value unchanged | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Entity:** `Modules/Branch/Domain/Entities/BranchProfile.cs`. Roles are at L36-44.
- **DbContext:** `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs` L52-62 (profile config); give the column a default value of true.
- **Migrations:** `Migrations/Branch/`. The latest is `20261110100307_BranchOrderLineRequestedQty`. Generate with `--configuration Release` and use LF line endings.
- **Current user:**
  - `Modules/Branch/Application/Interfaces/ICurrentUserService.cs` (`CurrentUserInfo`);
  - `Modules/Branch/Infrastructure/Auth/CurrentUserService.cs` L35-80. Map the field next to `HasAllFacilityAccess` (L64); `ImpersonatorUserId` is at L63.
- **`/api/auth/me`:** `Controllers/AuthController.cs` ~L125 (`impersonated`). Add `canEditReceipts` computed with the same rule.
- **Receive:**
  - `Modules/Branch/Controllers/TransferController.cs` L74-115;
  - `Modules/Branch/Application/Services/TransferService.cs` `ReceiveTransferAsync` L162, guard L170-179. Put the check before any ERP call, in a new exception or the existing access-denied path.
- **User admin:** `Application/Users/UserAdminService.cs`:
  - `BranchAccessDto` L12-23 and `BranchAccessRequest` L38-49;
  - `ToDto` L140-157, `ApplyBranchAsync` L352 (pattern at L359), `SetBranchAsync` L293.
- **UI:**
  - `wwwroot/users.html` `branchSection` (~L243), `wireBranch` L272-279, `branchBody()` L281-290;
  - `wwwroot/branch/transfer.html` role vars L107-109, button render L299, `startCorrections` L301, `quickReceive` ~L440.
- **Tests:** `Tests/PricingEngineTests/TransferReceiveTests.cs` (receive fakes, L125/140/229) and `UserAdminTests.cs` (impersonation at L154, 260, 286). `EndpointTableTests` has no new routes.

## Tasks & Acceptance

**Execution:**
- [x] Entity, DbContext and Branch migration (default true).
- [x] Current user, `/api/auth/me` and the receive guard.
- [x] User admin DTO, request and apply; users.html checkbox and hint.
- [x] transfer.html: hide or show by `canEditReceipts`.
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria:**
- Given Tajrish-Branch with the permission off, when it POSTs a receive with edited items, then the server returns 403 without calling the ERP. When the admin impersonates Tajrish and does the same, it is allowed.

## Implementation Notes

- **Rule in one place:** `BranchRoles.MayEditReceipts(role, impersonated, profileFlag)` (in `BranchProfile.cs`). Both the receive guard and `/api/auth/me` use it.
- **Column default:** `HasDefaultValue(true).HasSentinel(true)`. Without the sentinel, EF would skip an explicit `false` on insert and the DB default would turn it into true. A test covers this.
- **`CurrentUserInfo.CanEditReceipts`** holds the raw profile value (default true). The guard in `TransferService.ReceiveTransferAsync` runs first, before `CreateForBranch` or any ERP GET. It throws `ReceiptCorrectionsDisabledException`. The controller maps that to 403 with `code: "receipt_corrections_disabled"`.
- **Ordering:** the controller's existing no-ERP-credentials check (400) still runs before the service guard. That check makes no ERP call.
- **`BranchAccessRequest.CanEditReceipts`** is `bool?`; null leaves the value unchanged.
- **users.html:** the checkbox `ed-brc` is in `ed-rcbox`. It is hidden for the SuperAdmin role, which is always allowed, and the box is toggled in `fillFacilities`. The hint mentions the session revoke.
- **transfer.html:**
  - Before `/api/auth/me` answers, `canEditReceipts` is guessed: true for admin or impersonation, otherwise false.
  - The value is then set from the `shell:me` event. `applyCorrectionsPermission()` shows or hides the buttons and discards any in-progress or confirmed edits.
  - `finalReceive` sends `items` only when `canEditReceipts` is true.
- **Review fixes (2026-11-16):**
  - `canEditReceipts` is stored in localStorage through `Session.save`. A new token without the field resets it to unknown; `shell:me` sets it.
  - While the value is unknown, the hint is neutral.
  - `finalReceive` refuses edited values when the permission is off: it does not post, resets the row and shows a message.
  - A 403 with `receipt_corrections_disabled` turns the permission off on the page.
  - When the permission is revoked, cleared rows show a message.
  - users.html sends `canEditReceipts: null` for SuperAdmin and shows a «بدون اصلاحات رسید» tag in the users list.
  - DEPLOY.md has the upgrade order and the `COL_LENGTH` check.
- **Existing contract test updated (additive):** `UnifiedIdentityTests` checks the `/me` key list, which now includes `canEditReceipts`.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-16)

**Verdict counts:** high 0, medium 3, low 8, false 1, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | DEPLOY note lacks schema-first, impact and check query (all branch requests fail without the column) | medium | patch | Upgrade steps + COL_LENGTH check |
| 2 | finalReceive silently posts a full receive when edits exist but permission is off | medium | patch | Refuse + reset |
| 3 | Page depends on shell:me; /me failure hides the button with no explanation; wrong initial hint | medium | patch | Persist flag, neutral state, handle 403 code |
| 4 | Revoking discards edits silently | low | patch | Row message |
| 5 | SuperAdmin save sends hidden stale checkbox value | low | patch | Send null |
| 6 | No list marker for users with corrections off | low | patch | Badge |
| 7 | Missing tests (pricing session /me, SuperAdmin save) | low | patch | Tests |
| 8 | Unchanged-quantity items rejected for disabled users | low | reject | Strict rule is intended (gate runs before any ERP call); documented in DEPLOY |
| 9 | Per-user storage vs per-branch wording | low | reject | One branch user per branch in practice; user asked per branch |
| 10 | Toggle revokes sessions (logs the clerk out) | low | reject | Plan keeps revocation so the change applies at once; hint says so |
| 11 | No frontend behaviour tests | low | defer | No JS runner (already deferred) |
| 12 | Designer/snapshot/docs missing from the diff | false | reject | Excluded on purpose; in the working tree |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild91\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local: toggle the permission in «مدیریت کاربران» and check that «ثبت اصلاحات» hides and shows on the receipts page.
- Do NOT press «دریافت» against the real ERP.
