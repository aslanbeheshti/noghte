---
title: 'NS Shemroon — one app: pricing (NSShemroonPricingApp) + branch (NSSemroonBranchApp)'
type: 'feature'
created: '2026-10-10'
status: 'phases 1–3 implemented (2026-10-10); phase 6 (restyle, shared users page, facility scoping) implemented (2026-10-12); phase 5 open'
baseline_revision: 'NO_VCS'
---

## Intent (human, 2026-10-10)
- One login page. The user chooses «قیمت‌گذاری» or «شعبه».
- One login identity and one database.
- Menus and permissions differ per module.
- The branch app is **NS.Semroon Branch App** (`source\repos\NSSemroonBranchApp`).

## Proposed design (from a read-only analysis)

**Host: A, the pricing app.**
- It has the strict auth pipeline (global explicit-auth filter, 403 for a wrong role), the tests, the Davur design system and the financial data.
- B's code moves to `Modules/Branch/` and keeps its namespaces.

**Database:** one database.
- A's tables stay in `dbo`.
- B gets its own schema `branch`, through `BranchDbContext` (renamed), with its own migration-history table and a fresh baseline migration.

**Identity:** one user table, `dbo.AppUsers`.
- `AppUsers.Role` becomes `PricingRole`, nullable. Null means no pricing access.
- New `branch.BranchProfiles` per user: `BranchRole` (Branch / SuperAdmin), `FacilityId`, the per-user ERP credentials, `HasAllFacilityAccess`, `IsActive`.
- `UserSessions` gets a `Module` column and an `ImpersonatorUserId` column.
- `PasswordHasher` is identical in both apps, so hashes copy over unchanged.

**Login:** `POST /api/auth/login {username, password, module}`.
- Wrong module returns 403 «به این ماژول دسترسی ندارید».
- The token is bound to its module. `POST /api/auth/switch-module` lets a user with both modules switch.
- Impersonation stays inside the branch module and records the impersonator.

**URLs:**
- `/` is the shared Davur login with two module cards.
- `/pricing/` is A's SPA.
- `/branch/` holds B's pages.
- A's APIs keep their paths. B's APIs move to `/api/branch/...` through a route convention plus a mechanical replace in B's HTML.

**Auth:** B's controllers get `[BranchAuthorize]`, which satisfies A's global filter. B's `ICurrentUserService` is reimplemented over the unified tables with the same `CurrentUserInfo`, so B's controllers barely change.

**ERP clients:** keep both.
- A's client is read-only, with one service account.
- B's client reads and writes with per-user accounts. Both point at the same host.

**Background jobs:** both run in the one host. B's job moves to Tehran time. The IIS app pool must be AlwaysRunning.

**Must fix during the merge:**
- B's anonymous `GET /api/Auth/branches`, which lists all usernames and calls ERP.
- B has no logout endpoint.
- B returns 401 instead of 403 on admin endpoints.
- B's dev seed endpoint would escape the `/api/dev` production guard once prefixed.
- B's `localStorage.clear()`.

## Phases (effort)
- **0. Preparation (S):** set up git for both apps; get the answers below.
- **1. One host, behaviour unchanged (M):** add an endpoint-table test (no duplicate routes, every endpoint authorized, B routes under `/api/branch`).
- **2. Unified identity (L):** migrations, login per module, switch-module, `BranchAuthorize`, impersonation; plus tests.
- **3. UI and URLs (M):** shared login, `/pricing` and `/branch` folders, a shared session script, module switching.
- **4. Data migration (M-L):** only if B has real data. A one-off C# command that maps users, re-keys ERP passwords and remaps IDs.
- **5. Deployment (S-M):** one IIS site, one `database.sql`, one DEPLOY guide.
- **6. Later:** a unified user-management page, a full Davur restyle of B, a namespace rename.

## Human decisions (2026-10-10)
1. **No real branch data.** B has never been used, so Phase 4 (data migration) is dropped. The branch module starts empty inside the unified database.
2. **Branch login keeps the dropdowns.** With «شعبه» chosen, the login shows a facility dropdown and then a user dropdown. With «قیمت‌گذاری» chosen, the user types a username.
   - Hardening: the anonymous list endpoint returns only users with an active branch profile (username and facility).
   - It never calls ERP anonymously. Facility names come from the branch profiles and config.
3. **Branch pages: full Davur restyle now**, with the same look as pricing.
4. **One shared user-management page** for both modules. The Admin sets each user's pricing role (or none) and branch profile (facility, Branch/SuperAdmin, ERP username/password, facility access) or none.

## Assumptions (stated to the human, not asked)
- **Branch users keep per-user ERP accounts.** B writes to ERP, and ERP attribution matters.
- **Users with both modules switch** without re-entering the password.
- **Impersonation stays branch-only.**
- **B's ERP host is nsshemroon-api,** taken from config, with a default equal to A's.
- **B's Facilities config still holds Flyland placeholder IDs.** The real Semroon facility IDs must come from the human or ERP before operational use.
- **Backups before the merge:** `source\repos\NSShemroonPricingApp-before-merge-20261010-1423.zip` and `NSSemroonBranchApp-before-merge-20261010-1423.zip`.

## Implementation Notes (2026-10-10): phases 1–3 done

**Status.** Phases 1–3 are implemented in `NSShemroonPricingApp`. Phase 4 was dropped. Phases 5–6 are still open (see "Next task" below). There is no VCS; the pre-merge zips are the only backup.

### Layout
- **Host:** `NSShemroonPricingApp`, one project on .NET 10. A's code is unchanged in place, except for the identity changes below.
- **`Modules/Branch/`:** B's `Application`, `Controllers`, `Domain` and `Infrastructure`, still in the `NSSemroonBranchApp.*` namespaces.
  - `BranchModule.cs`:
    - `AddBranchModule` registers DI, `Branch:Facilities`, B's `ErpSettings` and the named HttpClient `"BranchErp"` with `UseProxy=false`.
    - `BranchRouteConvention` prefixes B's routes with `api/` → `api/branch/`.
    - `UseBranchModule` redirects `/branch` and `/branch/` to `/branch/dashboard.html`, and B's old root page URLs to `/branch/...`. It also logs config warnings.
  - Removed:
    - B's `AuthController` and `DevSeedController`. DevSeed was deleted because it called the ERP write endpoint `issuances/{id}/status/accept`.
    - `AuthService`, `PasswordHasher` and `ErpCredentialProtector`. A's single copies are used instead, with the one key `Security:ErpCredentialEncryptionKey`.
    - `BranchUser`, B's `UserSession`, `IAuthService`, all old migrations, and the empty `BomService` folder.
  - `AppDbContext` was renamed to `BranchDbContext`, with `HasDefaultSchema("branch")` and its migration history in `[branch].[__EFMigrationsHistory]`.
- **`Infrastructure/Auth`:**
  - `RoleAuthorize` now requires `Module=pricing` and no impersonator, and reads `PricingRole`.
  - New `SessionAuthorize` accepts any module. It is used only on `/api/auth` me, logout and switch-module.
  - New marker `IExplicitAuthMetadata`, which the global `RequireExplicitAuthFilter` accepts.
  - `IdentityBootstrap` holds the bootstrap logic.
- **`Modules/Branch/Infrastructure/Auth`:**
  - `BranchAuthorizeAttribute(params string[] branchRoles)`.
  - `CurrentUserService`: B's `ICurrentUserService` reimplemented over `dbo.UserSessions`, `dbo.AppUsers` and `branch.BranchProfiles`. It keeps the same `CurrentUserInfo` with the decrypted ERP password, and adds `ImpersonatorUserId`.
- **B controllers:**
  - Every B controller has a class-level `[BranchAuthorize]`, except `HealthCheck`, which is `[AllowAnonymous]` and no longer returns the user count.
  - `UserManagement` and `AdminShortage` require `[BranchAuthorize(SuperAdmin)]` at class level.
  - At method level, `SuperAdmin` is required on:
    - `Issuance` confirm;
    - `Transfer` receive;
    - 8 `SalesCalculation` actions: snapshot run/reconcile, the admin all-facilities actions, close/reopen day, and close period.
  - Inline checks that used to return 401 for non-admins now return 403.
- **Tehran time:** `DailyInventorySnapshotService` now uses `TehranTime`. So does the ERP `date` field in `TransferService`; it used `DateTime.Now`.

### Facilities: Shemroon values (human decision, overrides "keep placeholders")
- **`Branch:Facilities` in `appsettings.json` and `appsettings.Development.json`:**
  - `CentralWarehouseFacilityId=1044`.
  - `SemiFinishedWarehouseFacilityId=1044`, the same warehouse.
  - `SplitSemiFinishedBranchFacilityId=null`, so the split is off.
  - `SemiFinishedCategoryId=0`: **TODO, unknown**, with a Persian `_comment`.
  - The list has 9 entries: 1044, 11, 1047, 37, 40, 41, 1046, 42, 44. They match `dbo.Branches.ErpFacilityId`.
- **`FacilityIds.Configure` no longer throws.** It returns warnings, which are logged at startup.
  - A split value of 0 counts as off, so facility 0, the SuperAdmin's, can no longer match.
  - `IsSplitSemiFinishedBranch()` and `HasSeparateSemiFinishedWarehouse` are new. A separate semi-finished issuance is made only when the split is on **and** the semi-finished warehouse is not the central one, so 1044==1044 gives one issuance with no duplicates.
  - Issuance refuses a central warehouse that isn't configured, and refuses central-to-central.
  - The category fallback in `BomExplosionService` is skipped when the category is 0.
- **Flyland IDs:** no hard-coded 41/43/44/6008 semantics remain in code. The only matches were in comments, which were rewritten.

### Database (one DB)
- **Migrations:**
  - `Migrations/20261010110841_UnifiedIdentity` (`AppDbContext`):
    - renames `AppUsers.Role` to `PricingRole`, which keeps the data, and makes it nullable;
    - adds `UserSessions.Module` (nvarchar(20), default `'pricing'`) and `ImpersonatorUserId` (int?).
  - `Migrations/Branch/20261010110907_Branch_Initial` (`BranchDbContext`):
    - creates all `branch.*` tables;
    - `BranchProfiles` uses PK `AppUserId`;
    - raw SQL adds `FK_BranchProfiles_AppUsers_AppUserId`, referencing `dbo.AppUsers(Id)` with ON DELETE CASCADE;
    - `AdminFacilityAccesses.AppUserId` has an FK to `BranchProfiles` with cascade;
    - raw SQL seeds a SuperAdmin profile (`HasAllFacilityAccess=1`) for every active pricing Admin that doesn't have one.
- **Order:** apply `AppDbContext` first, then `BranchDbContext`:
  - `dotnet ef database update -c AppDbContext --configuration Release`
  - `dotnet ef database update -c BranchDbContext --configuration Release`
- **Dev DB `NSShemroonPricingApp`:** both migrations are applied. Read-only check afterwards:
  - AppSettings 21, Branches 8, OpeningBalances 506 and UserSessions 1, all unchanged.
  - `admin` has `PricingRole=Admin` and a `branch.BranchProfiles` row (SuperAdmin, all facilities, active, empty ERP credentials).
  - The FK exists, and each context has its history row.
- **Scratch DB `NSShemroonUnified_Smoke`:** made from scratch with both migrations, for the smoke test. It can be dropped.

### Auth API (`/api/auth`)
- **`POST login {username, password, module}`:**
  - bad credentials → 401 «نام کاربری یا رمز عبور اشتباه است.»;
  - no access to the module → 403 «به ماژول قیمت‌گذاری/شعبه دسترسی ندارید.»;
  - no module → 400;
  - success → 200 `{token, module, modules[], username, displayName, role, facilityId, facilityName, redirect}`.
  - `role` is the `PricingRole` or the `BranchRole`. `facilityId` and `facilityName` are null for pricing.
- **`POST logout`** (`SessionAuthorize`) revokes the session.
- **`GET me`** (`SessionAuthorize`) returns `{userId, username, displayName, module, modules, role, facilityId, facilityName, impersonated}`. An impersonated session reports `modules=["branch"]`.
- **`POST switch-module {module}`** returns the same shape as login and revokes the old token.
  - 403 when the session is impersonated or the user lacks access.
  - 400 when the module is the same.
- **`GET branch-users`** (anonymous) returns `[{facilityId, facilityName, usernames[]}]`:
  - only active profiles of active AppUsers;
  - facility name from config first, then the profile, then «ادمین کل» for facility 0;
  - no ERP call and no decryption.
- **Tokens:**
  - a branch token on a pricing API → 403;
  - a pricing token on a branch API → 403;
  - an inactive or missing profile → 403;
  - no token or a revoked token → 401.
- **B's `UserManagement` on the unified tables:**
  - creating a user creates an `AppUser` with `PricingRole=null` plus a profile. The username must be unique app-wide, and the password must be at least 8 characters.
  - deactivating sets `profile.IsActive=false` and revokes that user's branch sessions only.
  - impersonating creates a `Module=branch` session with `ImpersonatorUserId`, and keeps the same facility-access rules.
- **Pricing `/api/users`:**
  - lists only users that have a `PricingRole`;
  - changing a role revokes pricing sessions only;
  - changing a password or status revokes all sessions.

### Static files
- **Shared:**
  - `/` = `wwwroot/index.html`, the shared Davur login with two module cards. It remembers the last choice in `localStorage.loginModule`.
  - «شعبه» shows a facility dropdown, then a user dropdown, from `/api/auth/branch-users`.
  - A 403 is shown inline.
  - `/login.html` redirects to `/`.
- **`/shared/js/session.js` (`window.Session`):**
  - keys: `token`, `module`, `modules`, `username`, `displayName`, `role`, `facilityId`, `facilityName`, `adminToken`; legacy `adminUsername` is only cleared;
  - functions: `requireModule`, `logout` (revokes the token and `adminToken` on the server, then clears only these keys), `switchModule`, `startImpersonation`, `returnToAdmin` (revokes the impersonated token and refreshes from `/api/auth/me`), `bindModuleControls`.
- **Pricing:** `/pricing/` = A's SPA (`index.html`, `js/{app,ui,common,jalali}.js`, `css/app.css`, `img/`).
  - API paths are now absolute (`/api/...`, 45 strings).
  - `common.js` delegates to `Session`.
  - The topbar has a module badge, «تغییر ماژول» (`#switch-mod`, shown only when there is more than one module) and logout.
  - `/pricing` redirects to `/pricing/`.
- **Branch:** `/branch/` = B's pages, `css/style.css` and `js/{common,jalali}.js`, with no old login page.
  - 79 `'/api/` strings became `'/api/branch/'`.
  - Every `localStorage.clear()` + `index.html` pair became `Session.toLogin()`.
  - `common.js` was rewritten on top of `Session`. It keeps the same function names and injects the module badge and «تغییر ماژول» into `.nav-footer`.
  - Impersonation and return-to-admin go through `Session`.
- **Login CSS:** the module-card CSS was appended to `pricing/css/app.css`. The login page loads `/pricing/css/app.css` and `/pricing/img/brands.png`.

### Tests and verification
- **Test suite:** `Tests/PricingEngineTests` has 335 tests, all green, built with `-p:OutDir=...\nsbuild6\`. That is 313 existing and 22 new.
  - `Nav_KardexHiddenForWarehouse` now finds the source root from the caller file path, so it passes with a scratch OutDir too.
  - Updated for the merge:
    - `FakeCurrentUser` now sets `Module=pricing`;
    - static paths point to `wwwroot/pricing/...`.
  - New `EndpointTableTests` (7) cover:
    - no duplicate route+verb;
    - explicit auth on every action;
    - the anonymous set is exactly login, branch-users and branch healthcheck;
    - B routes are under `/api/branch/`;
    - class-level `BranchAuthorize` and the SuperAdmin actions.
  - New `UnifiedIdentityTests` (15) cover:
    - login per module and wrong module 403;
    - inactive profile 403;
    - cross-module tokens rejected;
    - switch-module;
    - impersonation can't switch or call pricing;
    - impersonation facility rules;
    - logout revokes;
    - branch-users shows only active users and no ERP data;
    - bootstrap;
    - branch user management.
- **Other checks:**
  - `node --check` passes for all JS, and every inline `<script>` parses.
- **HTTP smoke test:** 51 checks against the scratch DB. ERP was pointed at a dead address while the branch pages were loaded.
  - Every branch page loaded.
  - Each `/api/branch/*` call returned 200, or 500 where it needed ERP. None returned 404.
- **Browser walk-through:** login, branch login, impersonate, return to admin, switch to pricing, logout. Logout cleared only the session keys, and the 403 message appeared inline.

### Known gaps / for the next task (Davur restyle of B and the unified user page)
- **Dev server:** the running dev server (old binary) is now out of step with the DB because `Role` was renamed. It must be restarted. `Bootstrap` in dev is a no-op now: `admin` already has its profile.
- **Not verified against real ERP:** no B page was exercised against the real ERP (no branch ERP accounts exist, and ERP writes are off-limits). Not verified:
  - issuance, requirement, MRP issue, transfer receive;
  - monthly and inventory-count confirm;
  - the nightly snapshot;
  - the admin-shortage combine flow.
- **`SemiFinishedCategoryId` is still unknown (0).** It only matters if a split branch is ever turned on.
- **Facility scoping is unchanged from B.** Several B GET/POST endpoints take `facilityId` from the query or body and don't check it against the user's own facility. For example:
  - `SafetyStock` GET/POST/DELETE;
  - `InventoryCount` GET;
  - `MonthlyInventory` GET;
  - `SalesForecast` and `SalesActual` GET.

  They now need a branch login, but any branch user can read or write another facility's rows. Fix this during the restyle or user-page work.
- **User management:**
  - B's `usermanagement.html` still works. It manages only branch profiles and refuses usernames that already exist.
  - Adding a branch profile to an existing pricing user, or a pricing role to a branch-only user, is for the **unified user page**.
  - That page should be one Admin page that edits `AppUsers.PricingRole` (null allowed), `IsActive` and the password, plus `branch.BranchProfiles`:
    - role, facility, ERP username/password (write-only), `HasAllFacilityAccess`, `IsActive`;
    - `AdminFacilityAccesses`.
  - It should reuse `UsersController`'s last-admin guards, and decide which role (pricing Admin or branch SuperAdmin) may manage whom.
- **Restyle:**
  - B pages still use `branch/css/style.css`.
  - The Davur tokens and components are in `pricing/css/app.css`; consider moving them to `/shared/css/` when restyling.
  - Keep the `Session` API and the `.nav-footer` hooks (`#moduleBadge`, `#switchModuleBtn`, `#logoutBtn`), or call `Session.bindModuleControls` from the new shell.
- **Errors and alerts:**
  - B pages call `res.json()` on errors. In Development, a 500 from an unreachable ERP returns plain text, which causes console JSON errors. This is existing B behaviour.
  - `confirm()` and `alert()` are still used in B pages.
- **Phase 5 (one IIS site, one `database.sql`, one DEPLOY guide) is open.**
  - The IIS app pool must be AlwaysRunning for both background jobs.
  - The `Branch` section must be in production config.
  - The deploy script must run the `AppDbContext` migrations before the `BranchDbContext` ones.

## Implementation Notes (2026-10-12): phase 6 — Davur restyle of the branch pages, one shared user page, facility scoping

**Status.** Done in `NSShemroonPricingApp`. There is still no VCS; the backup taken before this phase is `source\repos\NSShemroonPricingApp-before-phase6-20261010.zip` (without bin/obj). There are no new migrations and no schema change, so the dev DB was not touched.

### Shared design system
- **`wwwroot/shared/css/davur.css`:** tokens, base, icons, focus, shell (sidebar, topbar, drawer nav), cards, KPI, tables, buttons, forms, chips/pills, tags, status, empty states, skeleton, charts, drawer, dialog, toasts, page-head band, ERP chip, module badge, print basics, responsive and `prefers-reduced-motion`.
  - It was split mechanically from `pricing/css/app.css` with the rule order kept.
  - Added at the end, as new selectors only: `nav a.nb` (link-style menu items for the multi-page shell). They don't match anything in the pricing SPA.
- **`wwwroot/shared/css/login.css`:** the login monitor scene and the module cards. The login page (`/`) loads `davur.css` + `login.css` and no longer loads pricing CSS.
- **`pricing/css/app.css`:** now holds only pricing rules: hero/dashboard, transfers/lines/markup, A5 invoice and print, kardex/tree, Jalali picker, guide, dashboard scene.
  - One added rule, `@media (max-width:860px){.flow-card{padding:16px}}`, keeps the old cascade order.
- **`wwwroot/shared/js/ui.js`:** moved verbatim from `pricing/js/ui.js` (`UI.confirm`/`prompt`, `toast`, `kpis`, `skeleton`, `emptyRow`, charts, drawer nav). Only change: the mobile drawer also focuses and closes on `nav a` links. Pricing loads it from `/shared/js/ui.js`.
- **`wwwroot/shared/js/shell.js` (new, `window.Shell`):** builds the Davur shell for multi-page screens.
  - Sidebar: logo tile and the menu of the session's module. Branch items: SuperAdmin-only «جمع‌بندی کسری شعب»; «مدیریت کاربران» only when `/api/auth/me.canManageUsers`.
  - Topbar: module badge, «تغییر ماژول», user, logout, and «بازگشت به مدیر» while impersonating.
  - The pricing menu inside the shell (used only by `/users.html`) links to `/pricing/#view`. It must stay in step with `pricing/index.html`.
- **Pricing regression check (A/B):** done on the old DOM in the browser, comparing every computed style of every element and pseudo-element.
  - Old CSS against `davur.css` + new `app.css`, on all 11 views at 1440px and about 387px, plus a rule-multiset diff of the CSS files.
  - Result: **0 differences**. The only intermediate diffs were a sed slip (`nav button` overflow) and the `.flow-card` order, and both were fixed.

### Branch pages (full Davur restyle)
- **Pages:** `dashboard`, `mrp`, `requirement`, `monthly`, `transfer`, `issuance`, `saleschanges` and `admin-shortage` now all have:
  - the same head as pricing (Vazirmatn, Tabler 3.48.0, `davur.css`, `branch/css/branch.css`) and the module guard;
  - the shell skeleton (`#side`/`#topbar` filled by `Shell.mount` via `initShell()`);
  - a page-head band, a KPI row built only from data each page already loads, cards, `.tbl-wrap` tables, and responsive grids down to 360px.
- **Preserved:** every element id used by page JS, every API path/method/body and every role check.
  - The dashboard keeps `#adminReturnBanner`/`returnToAdmin()` and `#userManagementCard`.
- **`branch/css/branch.css` (new):** maps the legacy classes that page JS still generates (`btn-primary/secondary/mini`, `panel`, `step-num`, `error-box`/`success-box`, `loading`, `empty-state`, `badge`/`flag-*`, `tab-bar`/`tab-btn` as pills, `qty-input`, `process-card`) onto Davur tokens. It also aliases the old CSS variables (`--purple`, `--muted`, `--gold-bg` …) to Davur tokens.
- **`branch/js/common.js` (rewritten):** `initShell()` uses `Shell.mount`.
  - `apiGet/Post/Put/Delete` read JSON **or plain text** and never throw. On failure they return `{_failed, status, message}`, checked with `apiFailed()`/`apiErrorMessage()`. A 5xx shows «خطای سرور (…) — ممکن است ERP در دسترس نباشد…».
  - New helpers `apiUpload` and `apiDownload`; `notify()` wraps the Davur toast, de-duplicated for 4s, and `confirmDialog()` wraps `UI.confirm`.
  - All `alert()`/`confirm()` were replaced, and raw `fetch().json()` in the pages was replaced by these helpers.
- **`branch/js/jalali.js`:** hard-coded colours were replaced with Davur tokens.
- **Removed:** `branch/css/style.css` and `branch/usermanagement.html`. `/branch/usermanagement.html` and `/usermanagement.html` now return a 302 to `/users.html`.
- **Behaviour notes from the restyle (intended):**
  - In requirement/monthly, if the temporary save fails on the server, the final ERP send stops.
  - In monthly, a failed history read stops the confirm instead of looking like "no previous sends", which could have caused a duplicate document.
  - Issue results are appended rather than rebuilding the shortage table, so the chosen settlement mode is kept.
  - Server text inserted into the HTML is now escaped.
  - The saleschanges «محاسبه‌ی همه‌ی شعب» and snapshot buttons now show failures as errors.

### One shared user page (`/users.html`, API `/api/admin/users`)
- **Rule (safest, no escalation; `Infrastructure/Auth/UserAdminRights.cs`):**
  - Only a pricing `Admin` may change the **pricing** role.
  - Only an active branch profile with `SuperAdmin` + `HasAllFacilityAccess` may change the **branch** profile.
  - Either one may open the page. Neither can grant itself the other module.
  - Account changes (password, active, display name) are allowed only if the caller manages **every** module the target has, because a password reset amounts to taking over the account.
  - Never allowed from an impersonated session. Rights are re-read from the DB on every request.
- **Server enforcement:** `UserAdminAuthorize` accepts a session from either module, returns 401 without a valid token, and 403 for impersonated sessions or callers without rights.
- **Endpoints:**

  | Method and path | Purpose |
  |---|---|
  | `GET /api/admin/users` | `{me{canManagePricing, canManageBranch, canImpersonate}, pricingRoles, facilities (Branch:Facilities), users[]}` |
  | `POST /api/admin/users` | create; pricing role and/or branch profile, at least one module required |
  | `PUT /api/admin/users/{id}/account` | `{displayName, isActive, newPassword}` |
  | `PUT /api/admin/users/{id}/pricing` | `{role}` (null = no access) |
  | `PUT /api/admin/users/{id}/branch` | `{enabled, role, facilityId, erpUsername, erpPassword, hasAllFacilityAccess, allowedFacilityIds}` |
  | `POST /api/admin/users/{id}/impersonate` | same response shape as before for `Session.startImpersonation` |

  - Service: `Application/Users/UserAdminService.cs`; controller: `Controllers/AdminUsersController.cs`.
- **ERP password:** write-only. Responses only carry `hasErpPassword`; empty means keep.
- **Branch profile rules:**
  - `enabled:false` deactivates the profile and keeps its settings.
  - Facilities must come from `Branch:Facilities`. A `Branch` role needs a real facility; a `SuperAdmin` may use 0 («ادمین کل»).
  - `AdminFacilityAccesses` are replaced on save and cleared for all-access or `Branch` profiles.
- **Guards:**
  - You can't deactivate yourself, and you can't remove your own pricing Admin or your own all-access SuperAdmin.
  - The last active pricing Admin and the last effective all-access SuperAdmin (active account + active profile) are kept.
- **Session revocation:**
  - Pricing change → pricing sessions.
  - Branch change → branch sessions.
  - Password or status change → all sessions.
  - Each also revokes the impersonation sessions the target started (`ImpersonatorUserId`).
  - The caller's own current token is kept.
- **Impersonation:** only from a **branch** session. It keeps the old facility rule (all-access, or the target's facility in `AdminFacilityAccesses`), can't target yourself, and sends you to `/branch/dashboard.html`. «بازگشت به مدیر» returns to `/users.html`.
- **`/api/auth/me`:** now returns `canManageUsers` (always false for an impersonated session).
- **Removed:** the pricing `UsersController` (`/api/users`) and the branch `UserManagementController`, `IUserManagementService` and `UserManagementService`. In the pricing SPA, the `#v-users` view and its JS were removed; the «کاربران» nav item navigates to `/users.html`. `/pricing/#<view>` now opens that view, which the shared page's menu uses.

### Facility scoping (gap from phase 3, closed)
- **Rule:** `CurrentUserInfo.CanAccessFacility(id)`:
  - your own facility is always allowed;
  - a `Branch` user gets only that facility;
  - a `SuperAdmin` gets all facilities with `HasAllFacilityAccess`, otherwise only those in `AdminFacilityAccesses`;
  - anything else is 403 «به داده‌ی این شعبه دسترسی ندارید.».
  - The branch `CurrentUserService` now loads `HasAllFacilityAccess` and `AllowedFacilityIds`.
- **Filter:** `[FacilityScope]` (`Modules/Branch/Infrastructure/Auth/FacilityScopeAttribute.cs`) is an action filter that checks every `facilityId` argument, every `facilityIds` CSV, and every body with an `int FacilityId`.
  - Applied at class level to `SafetyStock`, `InventoryCount`, `MonthlyInventory`, `SalesForecast`, `SalesActual`, `SalesCalculation` and `AdminShortage`.
- **Explicit checks:**
  - `SafetyStock` DELETE `{id}` checks the row's own facility.
  - `SalesCalculation` all-facilities day/period reads, and the `AdminShortage` branch list, are filtered to the caller's accessible facilities.
  - The all-facilities **run**, snapshot run-manual and reconcile require `HasAllFacilityAccess`.
- **Audit of the rest:**
  - `MRP`, `Requirement`, `InventoryCorrection`, `Inventory/live`, Issuance list/register, Transfer lists and the excel import/export/confirm actions use `user.FacilityId` from the session, not the request.
  - MRP/Requirement issue/export by `calculationId` already filter `c.FacilityId == user.FacilityId`.
  - Issuance detail/confirm and Transfer receive take an ERP document id and run under the user's **own ERP account**, so the ERP decides. confirm/receive are already SuperAdmin-only.
- **Enforced by a test:** any future branch action that takes a facility from the request without `[FacilityScope]` fails `EndpointTableTests`.

### Tests and verification
- **Builds:** `dotnet build` (OutDir `nsbuild7`) and the test build (OutDir `nsbuild7t`) have 0 warnings and 0 errors.
- **`dotnet test`: 354 passed, 0 failed** (was 335).
  - New: `UserAdminTests` (11), `FacilityScopeTests` (6), and 2 in `EndpointTableTests`: one shared user API with the old endpoints gone, and every facility-taking branch action is scoped.
  - `UnifiedIdentityTests` was ported to `UserAdminService`.
- **JS checks:** `node --check` passes on all JS files and on all 18 inline scripts.
- **Scratch instance:** scratch DB `NSShemroonUnified_Smoke7` (new; it can be dropped). ERP pointed at `http://127.0.0.1:9`, a dead address. Test users exist in the scratch DB only: a bootstrap test admin and a Branch user at facility 11. Their credentials are in the session scratchpad and were never printed.
- **Live HTTP checks:**
  - a Branch user gets 403 for facility 44 on SafetyStock, SalesActual and InventoryCount, and 200 for its own;
  - the all-access SuperAdmin gets 200;
  - `/api/admin/users` returns 403 for the Branch user;
  - a dead-ERP call returns a plain-text 500, which the pages show as a Persian message;
  - `/api/users` returns 404 and the old `style.css` returns 404;
  - `/branch/usermanagement.html` returns 302 to `/users.html`;
  - `/branch/*` is served with `Cache-Control: no-cache`.
- **Screenshots and console errors:** taken with headless Chrome via CDP, saved in `FlylandBranchApp\_bmad-output\ns-unified-phase6-screens\`, with `report.json` per shot.
  - Pages covered: every branch page at 1440 and 375; the Branch-role dashboard, including the 375 drawer; the pricing dashboard; login; `/users.html` from both modules; the editor and create drawers; the reduced-motion dashboard.
  - No horizontal overflow on any shot. No JS exceptions or console errors; the only error-level logs are the browser's own network lines for the dead-ERP 500s.
- **Browser pane walk-through:** impersonate from `/users.html` → Branch-role dashboard (no switch, no admin items) → topbar «بازگشت به مدیر» → `/users.html` as admin → «تغییر ماژول» to pricing → pricing «کاربران» → `/users.html` in pricing mode → saving a pricing role in the editor.

### Known gaps / next
- **Branch ERP chip:** the branch topbar has no ERP status chip. There is no branch ERP-status endpoint, and adding one would need a per-user ERP login.
- **Not verified against real ERP:** branch flows still have not been run against the real ERP (ERP writes are off-limits). The same list as phase 3 applies.
- **Last-admin guards:** these are mostly reachable only through the self-guards, because any caller with the right is itself an admin. They are kept as defence in depth and are tested through the service directly.
- **Pricing menu duplicated:** the pricing menu in `shared/js/shell.js` duplicates the nav in `pricing/index.html`. Keep the two in step.
- **Jalali pickers:** `pricing/js/jalali.js` and `branch/js/jalali.js` are still two different implementations.
- **Phase 5 (deployment) is still open.** Add `shared/` to the deploy package. No migration is needed for phase 6.

## MRP rework (2026-10-12)

**Request.** «قسمت MRP، کالاها را از انبار شعبه در ERP بخواند + موجودی؛ بعد از اولین تنظیم Safety Stock، در حافظه‌ی سیستم Safetyها بمانند تا وارد کردن تنظیمات بعدی». There is no schema change and no migration; Safety Stock still lives in `branch.SafetyStockItems`. The dev DB was not touched.

### Endpoints
- **New: `GET /api/branch/Mrp/items`** (read-only). Returns `{facilityId, facilityName, erpItemCount, items:[{itemId, itemName, unitId, unitTitle, onHandQty, safetyStockQty|null, inErp}]}`.
  - Reads all ERP `inventory-items` of the **session** facility under the user's own ERP account.
  - Merges in the active saved Safety values. Saved items that are no longer in ERP are included with `inErp=false` and onHand 0.
- **New: `POST /api/branch/SafetyStock/bulk {facilityId, items:[{itemId, itemName, minimumQty|null}]}`** (`Application/Services/SafetyStockBulkSaver.cs`).
  - Saves in one `SaveChanges`. A number ≥ 0 upserts and reactivates the row; `null` deactivates it (the row is kept).
  - The whole request is rejected (400, nothing saved) on: a negative value, an itemId ≤ 0, a duplicate itemId, more than 20000 rows, or `facilityId` ≤ 0.
  - Returns `{message, savedCount, clearedCount, unchangedCount}`. `CreatedByUserId` is set on new rows.
  - Protected by `[FacilityScope]` on the body plus an explicit `CanAccessFacility` check.
- **Paging fix:** `Application/Services/BranchInventoryReader.cs` reads `inventory-items?FacilityId=&PageNo=&PageSize=500`, the same rule as the pricing `ErpReader`. It stops on:
  - an empty page;
  - reaching `totalItems`;
  - a short page when there is no total;
  - a raw array;
  - a page with no new PFA (an ERP that ignores PageNo);
  - 200 pages.

  A duplicate PFA keeps the first row. `MrpService.RunAsync` (it had no paging before), `GetItemsAsync` and the Excel template all use it.
- **Preconditions** (`MrpPreconditions`):
  - FacilityId 0 → 400 `{code:"no_facility"}` «برای کار با MRP به‌جای یک شعبه وارد شوید.»;
  - empty ERP username or password → 400 `{code:"no_erp_credentials"}`, and no ERP client is created;
  - ERP failure → 502 `{code:"erp_unavailable"}` with a Persian message (network details are hidden).

  These apply to Mrp `items`, `run` and `issue`, and to the SafetyStock `template`. `import-excel` and the single `POST` refuse facility 0.
- **`MrpController`:** now also has class-level `[FacilityScope]` and reads the user from `BranchCurrentUser`. `export` returns 404 instead of 500 for an unknown calculation.
- **Unchanged:** `CreateDraftIssuanceAsync` and `CreateInternalReceiptAsync`, the issue flow and the Excel export.
- **Excel template:** lists the same rows as the table (including «در انبار ERP نیست» in a «توضیح» column), with the saved values pre-filled. Import is unchanged: empty or ≤ 0 cells are skipped, so it cannot clear a value; use the table to clear.

### UI (`wwwroot/branch/mrp.html`)
- **Steps:** ۱ «کالاهای انبار شعبه» (the editable table), ۲ «ورود گروهی با اکسل (اختیاری)» (collapsed), ۳ «اجرای MRP» (date + run + the same results / settlement-mode / ثبت / Excel export).
- **Removed:** the manual «افزودن دستی با شناسه PFA» step and the old paged Safety list.
- **KPIs:** item count, items with Safety set, and items short (these include unsaved edits).
- **Table:** code, name (sortable asc/desc, Persian collation), unit, current stock, Safety input, and live shortage = max(0, safety − onHand), shown as a red pill.
  - Safety inputs accept Persian digits and «٫». Saved values are pre-filled in Persian digits.
  - Search uses multi-word AND with ي/ك/ة, digit and ZWNJ normalization.
  - Filter chips: همه / دارای Safety / دارای کسری.
  - 25 rows per page.
- **Editing:**
  - A changed row gets a warning tint and a dot. A negative or invalid value is marked red and blocks saving.
  - The sticky save bar shows the unsaved/invalid counter, «لغو تغییرات» (with confirm) and «ذخیره‌ی Safety Stock» (also Ctrl+S). Enter moves to the next input.
  - `beforeunload` warns about unsaved edits. «دریافت دوباره از ERP» keeps edits.
  - Running MRP with unsaved edits asks «ذخیره و اجرا» first. Excel upload with unsaved edits asks first.
- **States:** FacilityId 0 shows an empty state with no API call. Missing ERP credentials and ERP down each show their own empty state, and the toolbar/save bar are hidden.
- **Under 560px:** each item is a card (the inputs need no horizontal scroll).

### Tests and verification
- **Build and tests:**
  - `dotnet build` (OutDir `nsbuild9`): 0 errors.
  - `dotnet test` (OutDir `nsbuild9t`): **365 passed, 0 failed** (was 354).
- **New `MrpReworkTests` (11):**
  - paging (total, no total, repeated page, `succeeded=false`);
  - `RunAsync` sees items on page 3;
  - `GetItemsAsync` merge;
  - missing credentials (no ERP call, template too);
  - FacilityId 0;
  - ERP down → 502 without the address;
  - bulk upsert/reactivate/clear/unchanged + persistence;
  - bulk rejects negative/duplicate/bad rows;
  - bulk facility scope (filter + explicit check + limited admin);
  - both controllers keep `BranchAuthorize` + `FacilityScope`.

  The fake ERP client throws on any POST/PUT.
- **JS checks:** `node --check` passes on all JS files, and all 20 inline scripts parse.
- **Visual check:** a scratchpad static server served `wwwroot` with an injected fetch stub. There was no backend, DB or ERP, so no scratch DB was created. «ثبت» was never clicked, and the stub flags any `/issue` call; none happened.
  - Headless Chrome via CDP with device emulation.
  - Screenshots are in `FlylandBranchApp\_bmad-output\ns-mrp-rework-screens\` (`report.json`): table, dirty rows, MRP run, run-asks-save dialog, no ERP credentials, ERP down and admin facility 0, at 1440 and 375, plus 360 for table/dirty/run.
  - No horizontal overflow and no JS errors.

### Gaps
- **Not run against the real ERP:** the `totalItems` field name and paging of `inventory-items` are assumed to match the pricing `ErpReader` (which is verified). The `unitTitle` field is assumed from `InventoryController`.
- **Items not in ERP:** an item with a Safety value that is not in the ERP list still counts as onHand 0 with unitId 0 in MRP (old behaviour), so an issuance for it may be refused by ERP.
- **Other branch pages:** `InventoryController.live`, `MonthlyInventoryService`, `ItemMetadataLookupService` and the snapshot still read one page of 2000. They could use `BranchInventoryReader`.
- **Concurrency:** two users editing the same facility's Safety values is last-write-wins.

## ERP paging audit (2026-10-12)

- **Generic reader:** new `Modules/Branch/Application/Services/ErpPagedReader.cs` (GET only). Same stop rules as `BranchInventoryReader`: empty page, `totalItems` reached, short page without total, raw array, page with no new key (ERP ignoring PageNo), 200 pages (`Options.MaxPages` can lower it). Pages of 500 by default.
  - A row whose key appeared on an earlier page is dropped. Duplicates within one page are kept, so a single-page result is the same as before.
  - `ThrowOnFailure=false` keeps the old "succeeded=false → stop quietly" behaviour of legacy callers. `StopWhen` stops after the page that has a match.
  - `BranchInventoryReader.ReadAllAsync` now runs on it (same output; MRP tests unchanged). New `ReadAllRowsAsync` returns the raw rows.
- **Switched to read all pages** (same output shape and the same per-user ERP login; the nightly job keeps `IFacilityErpCredentialResolver`):
  - `InventoryController.live`, `ItemMetadataLookupService`, `MonthlyInventoryService.ExportExcelAsync` and the nightly `DailyInventorySnapshotService` live read. Before: `inventory-items` PageSize=2000, page 1.
  - `InventoryCountService.ExportExcelAsync`. Before: `inventory-items` with no PageSize, so only the ERP default page.
  - `DailyInventorySnapshotService` dated reconcile. Before: `inventory-items/qty/product-feature-applicabily` PageSize=2000, page 1.
  - `DailyLedgerService` day receipts and issuances. Before: PageSize=500, page 1. Documents are deduped by `id`, so a repeated page is not counted twice.
  - `TransferService.GetIncomingPendingTransfersAsync`. Before: `issuances?incompleteTransfer=true` with PageSize=50, so pending transfers after the first 50 were never shown.
  - `IssuanceService.GetFacilitiesAsync` (`facilities`). An array response is still one call.
  - `BomExplosionService`: central `active-items` (before: one call, no PageSize; it still counts as 1 call in the 150-call BOM budget) and `ProductType=2` (it already paged; now it also stops on a repeated page and keeps its 20-page cap).
  - Exact-title PFA lookup in `SalesActualImportService` and `SalesForecastImportService`. These now share `PfaTitleResolver`, which reads pages until the first exact match. Before, an exact match beyond the ERP default page was reported as «پیدا نشد».
- **Left as they are:**
  - Single-object calls: `issuances/{id}`, `receipts/{id}`, `product-feature-applicabilities/{id}`, `issuances/{id}/insufficientQty`.
  - Enums: arrays.
  - Bounded lookups that use the first match: `adjustments?ReferenceNo=`, `receipts?RelatedToInventoryTransactionId=` (PageSize=5), `product-feature-applicabilities?ProductId=`.
  - Per-BOM `.../boms/{date}/ingredients`: the pricing `ErpReader` reads it the same way.
  - The item search typeahead (PageSize=20).
  - Two "latest 50" history views: `IssuanceService.GetMyIssuancesAsync` and `TransferService.GetConfirmedReceiptsAsync`.
- **ERP writes:** no write path changed. The only edit in `TransferService` is the incoming list read.
- **Tests:** new `ErpPagingAuditTests` (12). They cover:
  - the reader rules: total, path, overlap, repeat, short page, raw array, failure, StopWhen, MaxPages;
  - a fake client that throws on all 4 write overloads;
  - live inventory, metadata, the monthly and count Excel exports, the nightly live and dated reads, day receipts and issuances, incoming transfers, facilities and the PFA title lookup, each with an item that is only on a later page.
- **Results:** `dotnet build` (OutDir `nsbuild10`) gives 0 errors; its 4 warnings are old. `dotnet test` gives **377 passed, 0 failed** (was 365). No JS was touched.
- **Remaining risks:**
  - Not run against the real ERP. These endpoints are assumed to accept `PageNo`/`PageSize`: `active-items`, `facilities`, `inventory-items/qty/...`, `incompleteTransfer` and the title search. If one ignores them, the repeat rule stops after page 2 (one extra call).
  - Incoming transfers make one detail GET per pending issuance, so a very long pending list is slower.
  - The two "latest 50" history views still show only 50 rows, by design. They need UI paging if users need older entries.
  - Other edge cases:
    - The semi-finished pages count against the BOM call budget, as before.
    - `ProductType=2` without `totalItems` now continues while pages are full; before, it stopped after page 1.

## Branch dashboard (2026-10-12)

**Request.** Build the branch dashboard (`wwwroot/branch/dashboard.html`) to the human-approved scope: 4 KPIs, a 30-day sales trend with a forecast overlay, top raw-material consumption (7/30 days), 5 items near stock-out, and a SuperAdmin «مقایسه‌ی شعب» view. There is no schema change and no migration. The dev DB, the real ERP and the dev server (5274) were not touched.

### Endpoints (`Modules/Branch/Controllers/BranchDashboardController.cs`, class-level `[BranchAuthorize]` + `[FacilityScope]`, no facility taken from the request)
- **`GET /api/branch/Dashboard`** (DB only, `Application/Services/BranchDashboardService.cs`). The facility always comes from the session.
  - `FacilityId > 0` (a branch user, or an admin impersonating a branch) gives `mode:"facility"`.
  - `FacilityId 0` (SuperAdmin) gives `mode:"compare"`, limited to `Branch:Facilities` entries that pass `CanAccessFacility` (`HasAllFacilityAccess` or `AdminFacilityAccesses`).
  - Sums are computed in the app from narrow projections, because the columns are decimal.
- **`GET /api/branch/Dashboard/erp`** (`BranchDashboardErpService`). It uses only GETs and the user's own ERP account, and it never throws.
  - The result is cached in `IMemoryCache` per facility (`branch-dashboard-erp:{id}`) for 5 minutes, or 1 minute after an ERP failure. `cached:true` marks a cache hit.
  - No facility returns `code:no_facility`, and missing credentials return `code:no_erp_credentials`. Neither makes an ERP call or touches the cache.
  - An ERP failure sets `stockReason` / `transfersReason`, built with `MrpPreconditions.ErpFailureMessage`, so the address is hidden.
- **`TransferService.CountIncomingPendingTransfersAsync`** (new; also in `ITransferService`). It is the same paged `incompleteTransfer` list as the incoming page, without the per-issuance detail GETs, and it throws on ERP failure. The list read was extracted into one private method; the existing list method is unchanged.
- **DI** (`BranchModule`): `AddMemoryCache` plus the two services.

### Data sources per tile and chart
| UI | Source |
|---|---|
| «کالاهای زیر Safety Stock» | ERP endpoint: all pages of `inventory-items` (`BranchInventoryReader`) + active `SafetyStockItems`. Same rule as MRP: shortage = Safety − onHand > 0. A saved item not in ERP counts as onHand 0. No Safety saved means no inventory read. |
| «حواله‌های دریافتی در انتظار تأیید» | ERP endpoint: `CountIncomingPendingTransfersAsync`. |
| «فروش دیروز» + % | `SalesActualEntries`: sum of QtySold for yesterday (Tehran date) vs yesterday−7. It is null if not entered, and the % is null if last week is missing or 0. Labelled «عدد», a quantity, not money. |
| «وضعیت بستن روز» | `DayClosureRecords` for yesterday and today. |
| «روند فروش ۳۰ روز اخیر» | `SalesActualEntries` per day for the 30 days up to yesterday; `SalesForecastEntries` as the second series when present. A day with no entries is a gap (not 0); an isolated day is drawn as a dot. |
| «پرمصرف‌ترین مواد اولیه» 7/30 | `SalesConsumptionEntries` (BOM explosion of actual sales), top 10 by quantity, with the unit shown per item. |
| «۵ کالای نزدیک به اتمام» | ERP endpoint: items with Safety > 0, ordered by onHand/Safety ascending, then larger shortage, then itemId. |
| Comparison | Per allowed branch: yesterday's sales, weekly %, the 30-day series and total, yesterday/today closed, active Safety count, and «زیر Safety» from the **latest nightly snapshot** (`DailyInventoryLedgerEntries.ActualClosingQty`, last 7 days; items missing from the snapshot are not counted). Pending transfers are **«—» with a note**: they would need each branch's ERP credentials (`FacilityErpCredentialResolver`), so that was not used. |

### UI (`wwwroot/branch/dashboard.html`)
- **Loading and layout:** the DB data renders first. The ERP tiles and list show a shimmer until `/erp` arrives, and «—» with the reason in the tooltip if no credentials, ERP down, or a request failure. Every card has a Persian empty state with a link: `saleschanges.html`, `mrp.html`, or `/users.html` for an admin with no branches.
- **Charts:** use `UI.areaChart` and `.hbars`. The bars got their own hover/focus tooltip, and the 7/30 toggle is a pill tablist with arrow keys.
- **Comparison view:** bars for yesterday and for the 30-day totals, an all-branches trend, and a status table with sparklines.
- **Kept:** the impersonation banner and «بازگشت به حساب ادمین».
- **Other:** a refresh button. If the DB load fails, an error card offers a retry.

### Tests and verification
- **`BranchDashboardTests`** (13 new) cover:
  - yesterday vs last week, own facility only;
  - the 30-day trend with the forecast overlay and gaps;
  - top consumption over 7 and 30 days (window, ranking, cap);
  - day closure;
  - the comparison covering only allowed facilities, with the snapshot «زیر Safety»;
  - an impersonated session getting the branch view;
  - the controller's attributes and its lack of request parameters;
  - ERP: no credentials and no facility give graceful results with no ERP call; near-stockout ordering; the under-Safety count; the per-facility cache; ERP down never throws and hides the address; no Safety skips the inventory read.
  - The fake ERP throws on all 4 write overloads.
- **Results:**
  - `dotnet build` and `dotnet test` (OutDir `nsbuild12`): **391 passed, 0 failed** (was 378). `EndpointTableTests` pass.
  - `node --check` passes on all JS, and all 20 inline scripts parse.
- **Screenshots:** a static stub server plus a fetch stub with no backend, then headless Chrome via CDP. Saved in `FlylandBranchApp\_bmad-output\ns-branch-dashboard-screens\` (25 PNGs + `report.json`):
  - data, empty, ERP loading, no ERP credentials, ERP down, impersonated, tooltips, sparse sales, consumption 30d, DB error and reduced motion;
  - SuperAdmin comparison, with data and empty;
  - at 1440/375/360.
  - No horizontal overflow and no JS errors. Only GETs were called.

### Gaps
- **Not run against the real ERP or a live DB.** The dev server still runs the old binary, so it needs a restart to serve the new endpoints.
- **Summed quantities:** sales and consumption totals add up different units, by design of the scope. Consumption ranks by raw quantity across units.
- **Comparison data:**
  - «زیر Safety» depends on the nightly snapshot having run; otherwise it shows «—».
  - Pending transfers per branch are not shown.
- **Cache staleness:** the ERP cache is per facility, so all users of a facility share the same 5-minute numbers. Saving Safety in MRP does not invalidate it; it updates within 5 minutes.

## Code Review

### 2026-10-14 — group 1 of 3: identity and access (thorough; lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment)
Code review complete: 2 decision-needed, 5 patch, 4 defer, 10 rejected.

- [x] [Review][Decision] Anonymous `GET /api/auth/branch-users` lists admin usernames — **resolved 2026-10-17: keep as is (human)** — The «ادمین کل» (facility 0) group returns every SuperAdmin/pricing-Admin username to unauthenticated callers. This is a consequence of decision 2 (keep dropdowns) combined with the seeded SuperAdmin profiles. Options: hide the admin group and let admins type their username under the «شعبه» card; or keep the dropdown as is.
- [x] [Review][Decision] No login throttling or lockout — **resolved 2026-10-17: patch — lock a username for 5 minutes after 5 failed attempts and log failed logins (human)** — Unlimited password guessing against known usernames. Pre-existing in both apps, but the anonymous username list makes it worse. Options: add per-username/IP throttle plus a temporary lockout (for example 5 failures → 5 minutes); or defer.
- [x] [Review][Patch] Login lockout: 5 failed attempts → username locked for 5 minutes; failed logins logged (from decision) [Infrastructure/Auth/AuthService.cs]
- [x] [Review][Patch] `switch-module` mints a fresh 12h session each time, so a token can be extended forever without a password; carry over the original `ExpiresAt` [Infrastructure/Auth/AuthService.cs:65]
- [x] [Review][Patch] Login page caches a failed branch-list load as an empty list ("no branches defined") with no retry [wwwroot/index.html:180]
- [x] [Review][Patch] No test executes the global `RequireExplicitAuthFilter` against every action; a dropped `IExplicitAuthMetadata` would 401 the whole branch module with a green suite [Tests/PricingEngineTests/EndpointTableTests.cs]
- [x] [Review][Patch] `/api/auth/login`, `/me`, `/switch-module` response bodies (front-end contract: `redirect`, `modules`, `canManageUsers`…) are not asserted [Controllers/AuthController.cs:109-139]
- [x] [Review][Patch] `branch-users` test filters out user-less facilities before asserting, so the "list every branch / exclude central warehouse / admin last" rules are unverified [Tests/PricingEngineTests/UnifiedIdentityTests.cs:350]
- [x] [Review][Defer] Branch_Initial raw-SQL backfill (SuperAdmin profile per active pricing Admin) and cross-schema FK never run under test [Migrations/Branch/20261010110907_Branch_Initial.cs] — deferred: needs a SQL Server migration harness; verify manually on a production copy before deploy
- [x] [Review][Defer] Migration grants every active pricing Admin all-branch SuperAdmin access, which conflicts with the per-module separation in `UserAdminRights` [Migrations/Branch/20261010110907_Branch_Initial.cs] — deferred: intentional at merge time (single admin); revisit when real admins exist
- [x] [Review][Defer] `/pricing` and `/login.html` redirect middleware is untested [Program.cs:136-150] — deferred: no in-process host test infrastructure
- [x] [Review][Defer] Migration run order (AppDbContext before BranchDbContext) is documented but not enforced at startup [Program.cs] — deferred: documented in DEPLOY.md; a startup check needs design

Rejected:
- false: sessions survive access removal — `UserAdminService.RevokeAsync` revokes the user's sessions per module on every access change (UserAdminService.cs:243-314).
- false: redirect loop with an expired token — on 401 `Session.toLogin()` clears the stored keys before returning to `/` (session.js:37,73).
- false: intent divergence "branch restyle / users page absent" — those files are in review groups 2 and 3, not in this group's diff.
- false: documented no-access message text mismatch — the module was renamed to «پنل مرکزی» by a later human decision; the tests assert the new text.
- low: concurrent `switch-module` can mint two tokens — rare race; fix needs a conditional update.
- low: bootstrap re-creates a deleted SuperAdmin profile — the UI deactivates rather than deletes profiles, so it is not reachable in normal use.
- low: bootstrap creates a profile for an inactive admin — needs a deactivated bootstrap admin plus a missing profile.
- low: blank facility name for an unknown non-zero facility — profiles are created from the configured facility list.
- low: unknown-username timing difference — minor, and usernames are already listed.
- low: module picker keyboard/ARIA gaps — cosmetic.

### 2026-10-17 — group 2 of 3: branch module (thorough; lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment)
Code review complete: 0 decision-needed, 14 patch, 7 defer, 10 rejected.

- [x] [Review][Patch] Paged ERP reads return partial lists as if complete when a later page fails or is malformed; the nightly snapshot and daily ledger can write under-counted figures. Expose a completeness flag and make writers refuse incomplete data [Modules/Branch/Application/Services/ErpPagedReader.cs; DailyLedgerService.cs; Infrastructure/BackgroundJobs/DailyInventorySnapshotService.cs]
- [x] [Review][Patch] Rows without the key field make `fresh == 0` and stop paging after page 1 [Modules/Branch/Application/Services/ErpPagedReader.cs]
- [x] [Review][Patch] Pending-incoming-transfer count shows 0 (and caches it) on an ERP failure instead of the reason [Modules/Branch/Application/Services/TransferService.cs:87]
- [x] [Review][Patch] Dashboard ERP catch filter swallows every exception (DB errors, bugs) and caches it as "ERP unavailable"; use `MrpPreconditions.IsErpReadFailure` [Modules/Branch/Application/Services/BranchDashboardService.cs:360,372]
- [x] [Review][Patch] (follow-up) TransferController incoming catch filter turned every exception into 502 "ERP unavailable"; use IsErpReadFailure [Modules/Branch/Controllers/TransferController.cs:43]
- [x] [Review][Patch] `mode=InternalReceipt` is silently converted into a transfer issuance written to ERP; reject it with a clear error and remove the dead receipt paths [MrpService.cs; RequirementCalculationService.cs; their controllers]
- [x] [Review][Patch] MRP issue lacks the central-warehouse guards (unset, or equal to the branch) that Requirement got, so ERP can receive an issuance from facility 0 or to itself [Modules/Branch/Application/Services/MrpService.cs]
- [x] [Review][Patch] An ERP write timeout during MRP issue is reported as a read failure (502); the user may retry and create a duplicate issuance. Say the result is unknown and to check ERP first [Modules/Branch/Controllers/MrpController.cs]
- [x] [Review][Patch] (follow-up) ERP 502/503/504 during issuance POST treated as unknown outcome [IssuanceGuards]
- [x] [Review][Patch] (follow-up) Requirement split: first issuance persisted so a retry only issues the remaining part [RequirementCalculationService.cs]
- [x] [Review][Patch] Safety Stock bulk save throws 500 when a facility has duplicate rows for one item (no unique index) [Modules/Branch/Application/Services/SafetyStockBulkSaver.cs]
- [x] [Review][Patch] Test: Requirement issue — forced transfer mode, central-warehouse guards, single issuance when semi-finished = central [Tests]
- [x] [Review][Patch] Test: BOM explosion — central active items on a later page stay leaves; category 0 never classifies items as semi-finished [Tests]
- [x] [Review][Patch] Test: FacilityErpCredentialResolver — inactive user / empty password resolve to null; active profile's credentials returned [Tests]
- [ ] [Review][Patch] Test: CurrentUserService — undecryptable ERP password authenticates with an empty password, no 500 [Tests] — BUG found: CurrentUserService.Decrypt catches only CryptographicException/FormatException; a stored value that is valid base64 but shorter than the 16-byte IV (e.g. plaintext "1234") throws OverflowException in ErpCredentialProtector.Decrypt → 500 (skipped test CurrentUser_ShortBase64StoredPassword_AuthenticatesWithEmptyPassword in Tests/PricingEngineTests/BranchReviewGapTests.cs)
- [x] [Review][Patch] Test: Safety Stock save/bulk/deactivate invalidate the dashboard ERP cache [Tests]
- [x] [Review][Patch] Test: Safety Stock Excel template lists later-page and saved-only items and re-imports cleanly [Tests]
- [x] [Review][Defer] ERP that clamps PageSize below 500 and omits totalItems would stop after page 1 [ErpPagedReader.cs] — deferred: maybe-false (medium); settle by checking the real ERP's `totalItems`/PageSize behaviour
- [x] [Review][Defer] Cross-page de-duplication could drop legitimate rows if the key is not unique per row [ErpPagedReader.cs] — deferred: maybe-false (medium); settle by confirming inventory-items are unique per PFA per facility
- [x] [Review][Defer] Missing `Branch:ErpBaseUrl` falls back to the production ERP silently [Modules/Branch/BranchModule.cs] — deferred: both appsettings set it; latent
- [x] [Review][Defer] Branch host wiring (ErpSettings resolution, legacy redirects) untested [Modules/Branch/BranchModule.cs] — deferred: no in-process host test infrastructure
- [x] [Review][Defer] `AdminFacilityAccesses` now restricts data access, not only impersonation [CurrentUserInfo.CanAccessFacility] — deferred: semantic change from phase 6; confirm when a limited admin exists
- [x] [Review][Defer] Admin shortage view reads every branch from ERP before filtering by access [AdminShortageController] — deferred: only all-access admins exist today
- [x] [Review][Defer] Receive/confirm are SuperAdmin-only, and impersonated writes go out under the branch user's ERP account [TransferController, IssuanceController] — deferred: pre-existing design of the branch app

Rejected:
- false: "no migration for the branch schema" — `Migrations/Branch/20261010110907_Branch_Initial` exists (reviewed in group 1).
- false: "controllers lack [FacilityScope]" — `FacilityScopeTests` fails if any branch action takes a facility from the request without the filter; the others take it from the session.
- false: "no tests in the diff" — tests live in Tests/PricingEngineTests, outside this diff, and cover paging, MRP, scoping and the dashboard.
- false: "saving Safety does not invalidate the dashboard cache" — `InvalidateDashboard` is called on save, bulk, delete and import.
- low: dashboard ERP cache keyed by facility rather than user — same branch data; at most a 1-minute shared error.
- low: BOM explosion with central warehouse 0 — central is configured (1044).
- low: credential resolver stops at the first undecryptable profile — rare; key is shared.
- low: incoming transfers make one detail GET per pending item — known, already reported to the user.
- low: under-Safety counts items with Safety 0 and negative stock — negative stock is rare.
- low: snapshot window covers 8 calendar days instead of 7 — negligible.
