# NS Shemroon — unified app (pricing panel + branch app)

A .NET 10 web app with EF Core on SQL Server and vanilla JS, in Persian and RTL. It has two modules in one process:

- **«پنل مرکزی» (pricing):** `wwwroot/pricing/`, `Application/`, `Controllers/`; DbContext `AppDbContext`, schema `dbo`.
- **Branch app (شعبه):** `wwwroot/branch/`, `Modules/Branch/`; DbContext `BranchDbContext`, schema `branch`.

Shared UI is in `wwwroot/shared/`. Treat any change there as affecting both modules.

Feature plans, decisions and the deferred-work list live in `docs/plans/` (see its README). Install and upgrade notes are in `DEPLOY.md`.

## Commands

- **Run:** `dotnet run --project NSShemroonPricingApp.csproj --launch-profile http`. The app listens on http://localhost:5274.
- **Full tests:** `dotnet test NSShemroonPricingApp.slnx`.
  - Expected: all pass with 1 known skip.
  - `HifoModel2Tests.Start_SameKeyReusesRunningJob...` is timing-flaky; rerun once before treating it as a failure.
  - If the running app locks `bin/`, add `-p:OutDir=<temp dir>`.
- **JS syntax check:** `node --check <file.js>`. Inline `<script>` blocks in `.html` pages must be checked separately.
- **Migrations:** one migration set per context: `dotnet ef migrations add <Name> -c AppDbContext` or `-c BranchDbContext`.
- **Production schema:** `db/schema.sql` in each handoff package is `dotnet ef migrations script --idempotent` per context, concatenated (`dbo` first, then `branch`).

## Hard rules

- **Additive only.** Never rename or delete DB columns, tables, files, folders, URLs, routes, `data-v` ids or JSON fields. New features add columns with defaults, new tables and new endpoints. Production is upgraded in place.
- **ERP and Sepidz are read-only.** The only allowed ERP writes are the existing flows: branch order send, staff-meal order, MRP/requirement issuance, transfer receive/accept, branch «ثبت حواله» (incl. cost center), stock-count adjustments, and the «انحراف مصرف روزانه» sales issuance (purpose 9, staged: several per branch per day, one stage at a time, never beyond the BOM consumption per item; post + accept; approved by the user 2026-11-22/2026-11-23). Never add other writes without the user's explicit approval. Never test write flows against the real ERP; use the fake ERP in tests.
- **No secrets in code, logs, git or handoff packages.**
  - Do not commit `appsettings.Development.json` or `*.local.txt`; `.gitignore` already covers them.
  - Do not put the AI-assistant API key, ERP or Sepidz passwords, or branch ERP passwords anywhere in the repo.
- **Handoff packages only on explicit request.**
  - Mirror the previous `NSShemroon-unified-handoff-<date>` structure.
  - Build the `.bak` from a copy of the dev DB, never the dev DB itself, and scrub secrets, sessions, locks and test data.
  - Turn nightly jobs off in the `.bak`.
  - Verify that `schema.sql` is idempotent against the previous package's bak.
- **Production upgrade:** run `db/schema.sql` first, then replace `app/`. Never restore the package `.bak` onto production, because production has its own data (for example its own brand/menu setup).
- **Communication:** reply to the user in Persian.

## Roles and visibility

- **Pricing roles** (`Domain/Entities/AppUser.cs`): `Admin`, `Finance`, `Warehouse`, `Viewer`.
  - Markup % and before/after-markup amounts are Admin/Finance only.
  - Brand/menu Excel is Admin/Finance only.
  - Warehouse and Viewer have narrower menus; the server enforces this with `RoleAuthorize`, the UI with `applyRole`.
- **Branch roles** (`Modules/Branch/Domain/Entities/BranchProfile.cs`): `Branch`, a branch user scoped to its own facility, and `SuperAdmin`.
  - SuperAdmin manages lists and menus.
  - Branch users place orders.
  - SuperAdmin cannot place orders on a branch's behalf.
- Every new endpoint needs explicit roles and an entry in `EndpointTableTests`.

## Locked business decisions (do not change without the user)

- **HIFO brand/menu:**
  - backdated menu moves are allowed;
  - there is no unassign;
  - a dish's sales from all branches go to its brand;
  - a dish belongs to one menu at a time.
  - Pending owner decision: one dish in several brands (see `docs/plans/deferred-work.md`).
- **Sales comparison («مقایسه فروش و بهای ارسالی»):** net sales = payable − tax − shipping + total discount. It is computed in `SalesComparisonService`. The DB computed column `SepidzDailySales.NetSales` (payable − tax − shipping) must stay unchanged.
- **Staff-meal orders:**
  - Each order creates its own draft ERP transfer issuance from `StaffMealFacilityId` to the branch, purpose 7.
  - Supplementary orders are allowed, guarded by `knownOrderCount` → 409 `stale_view`.
  - Unresolved (Pending/Unknown) orders block new ones until the admin resolves them.
  - Editing an issued order in ERP waits for the ERP team to confirm an edit/cancel API.
- **Branch «سفارش از انبار مرکزی»:** a separate order type (`BranchOrders.Source = 'central'`). After a successful send, its items join the branch's main order list.

## Key settings

- Central warehouse facility: `1044` (`Branch:Facilities:CentralWarehouseFacilityId`).
- Staff-meal warehouse: pricing setting `StaffMealFacilityId`, default `45` («انبار تولید غذای ایرانی»). Its transfers to a branch become «غذای پرسنلی» invoices.
- Zero-cost items: pricing setting `ZeroCostCodes`; locally `1012001`, water.
- ERP API: `https://nsshemroon-api.snappkitchen.ir` (SnappKitchen ERP). There are no public API docs. Never probe write endpoints.

## Environments

- **Production:** https://nsshemroon-pricingapp.snappkitchen.ir
  - The user signs in there themselves. Never type or store a production password.
  - On production, read-only checks only, unless the user explicitly approves a specific change.
  - Production data differs from local; for example it has its own brand/menu structure: 5 brands, 37 menus.
  - The dev team installs handoff packages; Claude has no deploy access.
- **Local:** SQL Server `localhost\SQLEXPRESS`; connection string in `appsettings.Development.json` (not in git).
  - Dev test logins live in `appsettings.Development.json` (Bootstrap admin) and `dev-test-credentials.local.txt` (branch users). Both are local-only and git-ignored; never copy their values anywhere.
  - The local app talks to the **real** ERP. Remove test data you create (menu rows, draft orders) after testing.
  - On Windows, read the local DB from PowerShell with `System.Data.SqlClient`; sqlcmd quoting from bash is unreliable.

## Workflow

- Features are built with the BMAD `bmad-build` workflow:
  - plan → implement → four review lenses → triage and patches → full tests → preview check.
  - The source of truth for plans is the workspace `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\`.
  - Copy `plan-ns-shemroon-*.md` and `deferred-work.md` into `docs/plans/` when a feature is built, and update its README table.
- **Git:** GitHub remote `origin` (private).
  - Commit after each built feature with a conventional message.
  - Push only when the user wants it.
  - Never commit secrets or `.bak` files.
- **Explain to the user in Persian:** what changed, the test count, what was verified live, and what still needs a real-ERP check by the user.

## Conventions

- Money values are in rials. Dates are Tehran time and are shown in Jalali in the UI.
- Business rules are documented per feature in `docs/plans/plan-ns-shemroon-*.md`. Read the relevant plan before changing a feature.
- Front-end tests are C# text checks on `wwwroot` files (for example `PricingUiDeclutterTests`). Keep them meaningful when markup moves.
