---
title: 'NS Shemroon pricing — HIFO brand/menu assignment and food cost % per menu and brand'
type: 'feature'
ticket: ''
created: '2026-10-26'
status: 'built'
baseline_revision: 'NO_VCS'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: ['{project-root}/_bmad-output/plan-ns-shemroon-hifo-sepidz-food-cost.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Food cost % now exists per dish, but management thinks in brands and menus. There is no way to group dishes into brands and menus, move them between them, or see a total food cost % per menu and per brand.

**Approach:** Add a new tab to the «بهای تمام‌شده HIFO» page.
- The user defines brands and menus.
- Each dish (final product) can be assigned to a brand and a menu, and moved at any time.
- An overall food cost % is computed per menu and per brand from the per-dish HIFO cost and Sepidz sales already computed by `HifoFoodCostService`.

**Decisions (2026-10-26):**
1. **Hierarchy:** a brand has many menus, and each menu belongs to exactly one brand. A dish is assigned to one menu, and its brand follows from the menu.
2. **One menu at a time:** a dish sits in exactly one menu at any moment.
3. **Moves are effective-dated:** a move applies from a chosen date. Sales before that date stay with the previous menu, so past reports do not change.
4. **Menu/brand food cost % is sales-weighted:** Σ HIFO cost ÷ Σ covered net sales of its dishes × 100, using the same coverage rule as the per-dish figure.
5. **Who manages:** Admin and Finance define brands and menus and assign or move dishes. Viewer only views.
6. **Initial data:** brands are pre-created from the Sepidz branch titles.
   - Only mapped, non-ignored Sepidz branches are used, and only when no brands exist yet.
   - Each brand also gets a default menu «منوی اصلی».
   - Brands and menus stay fully editable afterwards (rename, add, deactivate).
   - No dishes are auto-assigned.

## Boundaries & Constraints

**Always:**
- **Additive only:** new tables, tab, APIs and files. Per-dish food cost, HIFO runs, Sepidz data and links are unchanged.
- **One calculation source:** menu and brand figures reuse `HifoFoodCostService` per-dish lines for the same range and branch filter. The period is split by the effective dates of assignments, so each sale day counts in the menu the dish belonged to on that day.
- **Unassigned dishes** (linked, with sales, no menu on that day) appear in an «تخصیص‌نشده» group, and their sales are shown so totals reconcile.
- **Deactivating instead of deleting:** a brand or menu with assignment history is deactivated, not deleted. Deleting is only allowed when it has no history.
- **Assignments must be valid:** an assignment needs a final-product PfaId and an active menu. The effective date may not be in the future beyond today, and moves on the same date replace each other.

**Never:**
- No writes to ERP or Sepidz.
- No change to the HIFO or per-dish food cost formulas.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Menu FC% | menu M: dish A (HIFO 400k × 10, net 6M), dish B (HIFO 200k × 20, net 10M) | M = (4M + 4M) ÷ 16M = 50.0% | — |
| Brand FC% | brand with menus M1 (8M/16M) and M2 (3M/4M) | 11M ÷ 20M = 55.0% | — |
| Move mid-period | A in M1 until 08/02, in M2 from 08/03; range 08/01–08/04 | A's 08/01–02 sales are in M1 and its 08/03–04 sales in M2 | — |
| Move later | A moved to M2 from 08/10; range 08/01–08/04 | all in M1 (past unchanged) | — |
| Unassigned dish | linked dish with sales, no menu | listed under «تخصیص‌نشده», included in the grand total | — |
| Dish without FC% (no HIFO) | — | its net shown, excluded from FC% like the per-dish rule; a coverage note | — |
| Deactivate a menu with history | — | stays in past reports, hidden from assignment pickers | — |
| Delete a menu with history | — | rejected with a Persian message | 409 |
| Seed | no brands; mapped Sepidz branches X, Y | brands X, Y, each with «منوی اصلی»; a second seed does nothing | — |
| Viewer | edit API | 403 | — |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

- **Per-dish source:** `Application\Hifo\HifoFoodCostService.cs`.
  - `GetAsync(query)` returns FoodCostLine values: Qty, NetSales, HifoCost, FoodCostPct, coverage and per-branch rows.
  - The internal per-day accumulation (`Acc`, `Days`) is what lets the period be split by assignment date. Expose a per-dish-per-day enumeration (e.g. `GetDailyAsync`) **additively**, without changing `GetAsync` output.
- **API, roles and routes:** `Controllers\HifoFoodCostController.cs` (`api/hifo`; roles; route test in `EndpointTableTests`).
- **Sepidz branches:** `SepidzBranchMaps` (SepidzTitle, BranchId, Ignored) is the seed source.
- **UI:** `wwwroot\pricing\js\hifo.js` tabs (`data-hftab`, `setTab`); the `fc` tab is the pattern for range/branch filters, KPIs and Excel. `index.html` `#hf-tabs`; `css\app.css` `hf-`/`fc-` styles.
- **Tests:** `Tests\PricingEngineTests\HifoFoodCostTests.cs` holds the SQLite fixture and the seeding helpers for runs, sales and links.

## Tasks & Acceptance

**Execution:**
- [x] `Domain\Entities\HifoBrand.cs`, `HifoMenu.cs`, `HifoMenuAssignment.cs`, `AppDbContext.cs`, migration `…_HifoBrandMenu` -- new tables:
  - Brand: Id, Title (unique), IsActive, SortOrder, created/updated by and at.
  - Menu: Id, BrandId, Title (unique per brand), IsActive, SortOrder, audit fields.
  - Assignment: Id, PfaId, MenuId, EffectiveFrom (date), created by and at, with a unique (PfaId, EffectiveFrom).

  Purpose: storage.
- [x] `Application\Hifo\HifoBrandMenuService.cs`:
  - brand/menu CRUD (deactivate vs delete rules);
  - assign/move with an effective date;
  - the assignment history per dish;
  - the seed from Sepidz branches;
  - the report: split the per-dish daily rows by the menu effective on each day, aggregate to menu → brand → total, plus «تخصیص‌نشده»;
  - Excel with brand, menu and dish sheets.
- [x] `HifoFoodCostService.cs` -- additive per-dish-per-day enumeration reused by the report -- one calculation source.
- [x] `Controllers\HifoBrandMenuController.cs` (`api/hifo/brands…`, `menus…`, `assignments…`, `brand-menu-report`, `seed`, Excel) -- view for Admin, Finance and Viewer; edits for Admin and Finance -- API.
- [x] `wwwroot\pricing\index.html`, `js\hifo.js`, `css\app.css` -- a 5th tab «برند و منو» with:
  - left: a brand → menu tree with add, rename and deactivate, plus «ساخت برندها از شعب سپیدز» when empty;
  - right: a dish list with its current menu, a move dialog (target menu + effective date, default today) and its history;
  - a report section: range and branch filter, a brand → menu → dish table with net sales, HIFO cost and FC% (colour bands as in `fc`), an «تخصیص‌نشده» group, KPIs and Excel;
  - Davur RTL, paging and search.
- [x] `Tests\PricingEngineTests\HifoBrandMenuTests.cs` (+ `EndpointTableTests`) -- every matrix row, idempotent seed, same-date replace, role gates, and reconciliation (the grand total equals the `fc` tab's total for the same range) -- proof.

**Acceptance Criteria:**
- Given the same range and branch filter, when both tabs are viewed, then the brand/menu grand net and FC% equal the «فودکاست ٪ (سپیدز)» totals.
- Given a dish moved today, when a past range is viewed, then its past sales stay in the old menu.
- Given the existing suite, then all existing tests pass.

## Implementation Notes

Built on 2026-10-26.
- **Storage:** `HifoBrands` (unique Title), `HifoMenus` (unique BrandId+Title, FK Restrict), `HifoMenuAssignments` (unique PfaId+EffectiveFrom, FK Restrict to menu). Migration `20261026093020_HifoBrandMenu` creates 3 tables only; applied to the local dev DB. Handoff SQL not regenerated.
- **One calculation source:** `HifoFoodCostService.GetAsync` body moved unchanged into a private `BuildAsync`; new `GetDailyAsync` returns the same `FoodCostResult` plus unrounded `FoodCostDayRow`s (dish × day: qty, net, covered qty/net, Σqty×HIFO, uncovered reason). A test asserts `GetAsync` JSON is identical to `GetDailyAsync`'s result.
- **Report rule:** each dish-day goes to the menu whose latest `EffectiveFrom ≤ day` (none → «تخصیص‌نشده»). A dish × menu segment contributes its cost and covered net to the menu/brand FC% only when that dish has an FC% in the `fc` tab (same coverage rule), so brands + «تخصیص‌نشده» reconcile exactly with the `fc` totals (net, HIFO cost, covered net, FC%; total cost rounded to 2 decimals before the % as in `fc`). The segment's own FC% follows the per-dish rule on its own days. Active brands/menus always appear; inactive ones only when they have sales in the range.
- **Rules:** titles trimmed, duplicate check uses `SepidzBranchMatcher.Normalize` (ي/ك); a menu cannot move between brands (400). Delete is 409 with a Persian message when any assignment references the menu (brand: any of its menus); deleting an empty brand also deletes its empty menus. Assign: 1–1000 final-product PFAs present in a saved HIFO run, active menu in an active brand, date ≤ today (blank = today); same (PfaId, date) replaces. No delete/undo of an assignment row (past reports stay fixed; correct with a same-date move).
- **Seed:** only when no brand exists; titles of mapped, non-ignored `SepidzBranchMaps` (deduped), each with «منوی اصلی»; in one transaction; no dish assigned.
- **Dishes list:** final products of the latest saved HIFO run + confirmed-linked PFAs + any PFA with assignments; current menu = latest assignment ≤ today.
- **API (`HifoBrandMenuController`, `api/hifo`):** view (Admin/Finance/Viewer): `GET brands`, `GET assignments/dishes`, `GET assignments/{pfaId}`, `GET brand-menu-report`. Edit (Admin/Finance): `POST/PUT/DELETE brands`, `POST brands/seed`, `POST/PUT/DELETE menus`, `POST assignments`, and `GET brand-menu-report/excel` (Excel follows the `fc` precedent: Admin/Finance only). Excel sheets: «برندها» (+ «تخصیص‌نشده» and «جمع کل»), «منوها», «غذاها», «مشخصات».
- **UI:** 5th tab «برند و منو»: tree with add/rename/(de)activate/delete (delete only without history) and the seed button when empty; dish table with search, filters (unassigned/assigned/linked/menu chosen in the tree), multi-select bulk move, move dialog in the drawer (target menu + Jalali effective date, default today) with history; report with range/branch, KPIs (total FC% with a match hint vs `fc`), brand → menu → dish expandable table, search, «باز کردن همه», paging, colour bands, Excel. Write controls are `data-bmw` (hidden for Viewer).
- **Verification:** `dotnet test` 875 passed, 1 known skip (25 new test methods / 29 cases in `HifoBrandMenuTests`, 1 new route test); `node --check hifo.js` clean. Preview restarted on the new build: the new routes answer 401 unauthenticated and the page serves the tab. The Admin manual walkthrough (seed, assign the 3 linked dishes, move, compare with `fc` for 1405/08/03, Excel) was **not** run: no Admin test credential was available to the agent.
- **Review fixes (2026-10-26):**
  - **Report:** brand/total `DishCount` and `DishesWithoutFc` count distinct PfaIds (a dish moved between two menus of one brand counts once); new `TotalDishCount`/`TotalDishesWithoutFc`, also in the Excel «جمع کل» row. Group and total net sales are summed raw and rounded once.
  - **Segments:** Reason priority NoPrice > NotInRun > NoRun and warning order exactly as `Acc.ToLine`, including the stale-run (>30 days) warning.
  - **Dishes list:** `Assignable` + `NotAssignableReason` (not a final product / in no saved run) and `MenuActive` (menu and brand active). Assignments and maps grouped by PfaId once; `LatestMetaAsync` loads only the newest run's row per PFA.
  - **Assign:** returns `{saved, skipped, notes}`. A dish already in the target menu on that date is skipped (no history row); reverting a same-date move to the previous menu removes that row. A dish with a later-dated assignment is still saved with a Persian note («… از تاریخ … در منوی «…» است …»).
  - **Concurrency:** every save catches `DbUpdateException` and returns 409 («همزمان تغییر کرد؛ دوباره امتحان کنید.» or a specific message); the seed returns 0 with the message.
  - **UI:** non-assignable dishes have no checkbox/move button and show the reason; «منوی غیرفعال» hint; the move drawer does not preselect a menu; accurate brand-deactivate and move hints; report group rows are keyboard-operable (`tabindex`, `role="button"`, Enter/Space); stale-response guards on tree and dish loads; skipped count and later-assignment notes are shown.
  - **Tests:** 11 new in `HifoBrandMenuTests` (distinct brand count, mixed-reason segment = fc Reason, warnings incl. stale = fc, inactive brand with/without sales, `UpdateMenu` other brand → 400 unchanged, no-op reassign, later-assignment note, non-assignable flags, fractional-net reconciliation, concurrent unique violation → 409) plus Excel total-row counts. Touched suites (HifoBrandMenu, HifoFoodCost, EndpointTable): 101 of 101 pass.

## Plan Change Log

## Review Triage Log

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild80\` -- expected: all pass (1 known skip).
- `node --check wwwroot\pricing\js\hifo.js` -- expected: no errors.

**Manual checks:**
- In the preview, as Admin:
  - seed the brands;
  - create a menu;
  - assign the 3 linked dishes and move one with a later effective date;
  - check the menu/brand FC% against the `fc` tab for 1405/08/03;
  - export Excel.

### Review pass 1 (2026-10-26) — 4 lenses; verdicts: high 0 · medium 4 · low 17 · false 2 · maybe-false 0

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Brand DishCount double-counts a dish moved within one brand | medium | patch | ReportAsync sums menu counts; count distinct PfaId |
| 2 | Dish list offers dishes the server always rejects (not final / not in a run) | medium | patch | GetDishesAsync adds all linked PFAs; expose assignable flag, hide button |
| 3 | Segment reason uses first uncovered day, not fc priority | medium | patch | LineOf vs Acc.ToLine |
| 4 | Concurrent creates/assign/seed/delete → unhandled 500 | medium | patch | catch DbUpdateException → 409 Persian |
| 5 | TotalNetSales sums rounded groups | low | patch | sum raw, round once |
| 6 | No-op reassign to current menu adds history row | low | patch | skip; don't preselect current menu |
| 7 | Backdated move with a later assignment silently limited | low | patch | return a note naming dishes with later moves |
| 8 | Brand deactivate confirm text says menus deactivated too, server doesn't | low | patch | fix text; flag dishes on inactive menus |
| 9 | Stale-HIFO-run warning not carried to segments | low | patch | carry warning |
| 10 | Report expand rows not keyboard accessible | low | patch | tabindex + Enter/Space |
| 11 | Out-of-order tree/dish loads | low | patch | seq counter |
| 12 | Dish list per-dish linear scans; LatestMeta loads all runs | low | patch | group once |
| 13 | Excel brands total row incomplete | low | patch | fill counts |
| 14 | Hint promises past reports never change while backdating is allowed | low | patch | make hint accurate; backdating rule raised to user |
| 15 | Tests: inactive brand in report, menu brand-change 400, mixed-reason segment, same-brand move count | low | patch | verification-gap |
| 16 | Same-date replace overwrites creator (audit) | low | defer | needs UpdatedAt/By or log |
| 17 | Sort order not editable in UI | low | defer | enhancement |
| 18 | Migration untested / JS source-string tests | low | defer | repo pattern |
| 19 | Whole-period FC verdict decides segment inclusion | low | reject | chosen to keep exact reconciliation with fc tab |
| 20 | No unassign/undo | low | reject | product decision raised to user |
| 21 | Brand ≈ Sepidz branch reading | low | reject | decision 1: dish→menu→brand; noted to user |
| 22 | SQL 2100-parameter limit on Contains | false | reject | EF Core 8+ translates Contains via OPENJSON on SQL Server |
| 23 | Excel admin-only for Viewer | false | reject | consistent with prior tabs; open user question |

### User decisions after build (2026-10-26)
User: «همه سوالات بالا به همین منوال فعلی بماند و چیزی را تغییر نده». Kept as built:
- backdated moves allowed (today or earlier);
- no unassign/undo endpoint;
- a dish's sales from all branches go to its menu's brand (brands are not tied to their seed branch);
- Excel is Admin/Finance only on the HIFO, food-cost and brand/menu tabs, and Viewer has no Excel.
