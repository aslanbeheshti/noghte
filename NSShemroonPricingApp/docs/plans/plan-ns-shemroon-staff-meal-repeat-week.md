---
title: 'NS Shemroon staff meal calendar — repeat a week''s menu to later weeks (default: end of Jalali year)'
type: 'feature'
ticket: ''
baseline_revision: 'NO_VCS'
created: '2026-11-07'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** In «سفارش غذای پرسنلی», the admin has to assign dishes day by day for every week. Once a week's menu is settled, the admin wants to repeat it for the following weeks until the end of the year, and still be able to change any single day afterwards.

**Approach:** On the admin view of a week, add a «تکرار منوی این هفته» action.
- **Inputs:** an end week, which defaults to the last week of the current Jalali year (the week containing the last day of اسفند). The admin can pick an earlier week.
- **What it copies:** for every later week from the next week up to the end week, each weekday gets the same dishes as that weekday of the source week (شنبه → شنبه, …).
- **Days that already have dishes are left untouched; only empty days are filled.** Past days are never touched.
- **Afterwards:** every copied day is an ordinary menu day, so the admin can add or remove dishes on any day as today. Branch orders already placed are never affected.
- **Result message:** the number of days filled and the number skipped because they already had dishes.

User decisions, 2026-11-07: the user had no preference, so the recommended defaults were adopted.
- The end week defaults to year-end and can be changed.
- Only empty days are filled.

## Boundaries & Constraints

**Always:**
- **Additive only:** a new service method, a new endpoint, new UI, and no schema change. It reuses `StaffMealMenuItem` with its unique (Date, ItemId).
- **Admin only:** super-admin, like the other menu endpoints.
- **Atomic:** the copy runs in one transaction; on error nothing is written.
- **Horizon:** the menu-date horizon for admin menu edits (add and copy) is relaxed so it covers up to the end of the next Jalali year. The current 60-day limit on menu adds blocks year-end repeats. **Branch orders keep their 60-day limit.**
- **Copied items:** name and unit are taken from the source rows. No ERP call is made.
- Reply in Persian.

**Never:**
- Overwriting or deleting dishes on target days.
- Touching orders.
- Copying into past days or into the source week itself.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Happy path | Source week with dishes on شنبه–پنجشنبه, end = year-end | Every later empty weekday gets the same dishes; the message gives counts | — |
| Partly filled targets | Some target days already have dishes | Those days are unchanged and counted as skipped | — |
| Empty source week | No dishes in the source week | 400 «این هفته غذایی ندارد» | Toast |
| End before next week | End week ≤ source week | 400 | Toast |
| End too far | End beyond the end of next Jalali year | 400 | Toast |
| Edit after copy | Admin removes or adds a dish on a copied day | Works as for any day | — |
| Non-admin | A branch user calls the endpoint | 403 | — |
| Existing orders | A branch already ordered on a target day | Order unchanged; the day is skipped if it had dishes | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Modules/Branch/Application/Services/StaffMealService.cs`:
  - `AddMenuItemAsync` and the 60-day check (`date_too_far`). Split into a menu horizon (end of next Jalali year) and an order horizon (60 days, unchanged).
  - `GetWeekAsync`: computes week start (Saturday) and the Jalali labels via PersianCalendar.
- `Modules/Branch/Application/Interfaces/IStaffMealService.cs`, `Modules/Branch/Application/Common/StaffMealDtos.cs`: add `RepeatWeekRequest { WeekStart, UntilWeekStart? }` and `RepeatWeekResult { FilledDays, SkippedDays, Weeks }`. The week DTO adds `yearEndWeekStart` for the default.
- `Modules/Branch/Controllers/StaffMealController.cs`: add `POST menu/repeat-week`, super-admin only (same attribute as `POST menu`).
- `wwwroot/branch/staffmeal.html`: admin view.
  - A button «تکرار منوی این هفته» opens a small panel with a «تا هفته‌ی» Jalali date input, defaulting to `yearEndWeekStart`, and a confirm step.
  - It shows the result counts and reloads the week.
- Tests: `Tests/PricingEngineTests/StaffMealTests.cs` (fixtures: Admin(), branch users, fake ERP); `EndpointTableTests.cs`.

## Tasks & Acceptance

**Execution:**
- [x] `StaffMealService.cs` -- Add `RepeatWeekAsync(admin, req)`:
  - Normalise to the Saturday week start.
  - The source must have rows.
  - For each target week, map the weekday rows and skip days with any rows and past days.
  - Insert in one SaveChanges/transaction.
  - Relax the menu horizon. Keep the order horizon at 60 days.
- [x] DTOs, interface and controller -- Add the endpoint and DTOs, plus `yearEndWeekStart` in the week DTO.
- [x] `staffmeal.html` -- Add the admin repeat panel described in the Code Map.
- [x] Tests -- Cover each matrix row, plus: the year-end default lands on the week containing the last day of اسفند (including a leap-year Esfand), the order 60-day limit is unchanged, and an added EndpointTableTests entry.

**Acceptance Criteria:**
- Given a source week with 2 dishes on Monday and an end week 4 weeks later where one target Monday already has a dish, when the admin repeats, then 3 Mondays get the 2 dishes, 1 is skipped, and branches see them on those days.

## Implementation Notes

2026-11-07:
- `yearEndWeekStart` is worked out from the **viewed** week's Jalali year, not today's year. The server uses the same default when `untilWeekStart` is null. Example: viewing a week in 1406 defaults to the last week of 1406.
- Menu horizon = `MenuHorizon(today)` = the last day of the next Jalali year. Both `AddMenuItemAsync` and the repeat use it. The order check (`EnsureDateInRange`, 60 days) and `CanOrder` are unchanged.
- Days in the end week that fall past the horizon are not filled and are not counted.
- The repeat skips past days without counting them.
- Error codes:
  - `empty_source`, `until_before_next`, `date_too_far`, `date_missing` and `invalid_date` are all 400.
  - A unique clash with a concurrent add returns 409 `conflict`, and nothing is written.
- All inserts go in one SaveChanges, which is EF's implicit transaction.
- The week containing 29 Esfand 1405 (2027-03-20, a Saturday) also includes 1–6 Farvardin 1406. Per the spec, those days are filled too.

2026-11-07, review fixes (these replace the matching notes above where they differ):
- **Default end week:** `DefaultUntilWeekStart(source)` is the year-end week of the source week's Jalali year. If that week is the source week itself, it becomes the year-end week of the next Jalali year. The week DTO's `yearEndWeekStart` uses the same rule.
- **Transaction:** the occupancy read and the inserts run in one Serializable transaction. A unique clash or a SQL Server deadlock (1205) returns 409 `conflict`.
- **Result counts:** the result has `OutOfRangeDays` (target days that are past or beyond the horizon), and the message includes it. `Weeks` counts only weeks with at least one in-range day.
- **Source too far:** a source week beyond the horizon returns 400 `source_too_far` with its own message.
- **Logging:** one LogInformation per repeat.
- **Null body:** a null body returns 400 `date_missing` from the controller.
- **Week DTO:** adds `menuHorizon` and `orderHorizon`.
- **UI:**
  - The repeat date input's max is `menuHorizon`, and it is also checked on the client.
  - The add button is hidden past `menuHorizon`.
  - Branch days that have dishes but are past `orderHorizon` show «سفارش از ۶۰ روز قبل باز می‌شود».
  - The repeat button is disabled when the week has no dishes.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-07)

**Verdict counts:** high 0, medium 2, low 11, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Default end week = source week in the year-end week → the default always fails (UI too) | medium | patch | `YearEndWeekStart(source)` equals source when the week holds 29/30 Esfand; roll over to next year |
| 2 | The only-empty-days rule can break under concurrent adds (snapshot) | medium | patch | Serializable transaction / re-check |
| 3 | Past/out-of-horizon days counted nowhere; Weeks overstated | low | patch | OutOfRangeDays; count affected weeks only |
| 4 | Source week beyond the horizon gets the end-week message | low | patch | Own check |
| 5 | Copied items not re-validated against ERP | low | patch | Comment only (documented trade-off) |
| 6 | No log for a large write | low | patch | LogInformation |
| 7 | Null body → 500 | low | patch | Guard |
| 8 | Horizon not exposed; + button past the horizon; empty footer for days beyond 60 | low | patch | DTO fields + UI hint |
| 9 | Repeat button enabled for an empty week; duplicate label call | low | patch | UI |
| 10 | Weak message assertion; no Esfand→Farvardin or past-source tests | low | patch | Tests |
| 11 | Batch undo / batch id | low | defer | Not asked; admin can delete per day |
| 12 | IsUniqueViolation borrowed from SafetyStockBulkSaver | low | reject | Existing shared pattern (also used by BranchOrderService); refactor out of scope |
| 13 | UI not covered by automated tests | low | defer | No JS harness; manual preview check |
| 14 | Admin add horizon widened for all adds (F2) | low | reject | Required by the plan's Always rule (year-end repeats must stay editable) |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild51\'` -- expected: all pass, 1 known skip (`HifoModel2Tests.Start_SameKeyReusesRunningJob...` is known flaky; rerun once if it fails)

**Manual checks:**
- Preview as admin: assign dishes in the current week, repeat to year-end, check a few later weeks and the last week of اسفند, then edit one copied day. Clean up the test menu rows afterwards.
