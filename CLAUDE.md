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
- **ERP and Sepidz are read-only.** The only allowed ERP writes are the existing issuance flows: branch order send, staff-meal order, MRP/requirement issuance and transfer accept. Never add other writes. Never test write flows against the real ERP; use the fake ERP in tests.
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

## Conventions

- Money values are in rials. Dates are Tehran time and are shown in Jalali in the UI.
- Business rules are documented per feature in `docs/plans/plan-ns-shemroon-*.md`. Read the relevant plan before changing a feature.
- Front-end tests are C# text checks on `wwwroot` files (for example `PricingUiDeclutterTests`). Keep them meaningful when markup moves.
