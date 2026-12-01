---
title: 'قیمت‌گذاری بازه‌ای (price a date range day by day)'
type: 'feature'
ticket: ''
created: '2026-10-24'
status: 'built'
baseline_revision: 'NO_VCS'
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

**Problem:** On «محاسبه قیمت ← قیمت‌گذاری روز», prices can only be computed and saved one day at a time. Back-filling a week means about 14 manual steps.

**Approach:** Add a «بازه» mode. The user picks from/to (≤ 31 days). A background job computes and saves each day in turn, oldest first, using the exact single-day compute and save path.

Human decisions, 2026-10-24:
- Days that already have a snapshot are skipped, unless the checkbox «محاسبه‌ی دوباره‌ی روزهای ذخیره‌شده» is ticked; then they are recomputed and replaced.
- The range is at most 31 days.

## Boundaries & Constraints

**Always:**
- **Sequential:** one day at a time, through the same `IPricingRunService.ComputeAsync(date, Manual source, user, progress, ct)` and `SnapshotService.SaveAsync` used by a manual save.
- **Nightly re-check:** when recompute is off, re-check `ExistsAsync` right before saving. If a snapshot appeared meanwhile, skip that day.
- **Progress:** «روز n از m», the current day and the per-day progress. There is a «توقف» button.
  - Cancel stops after the current day, or aborts the current compute through its token. The remaining days are reported as «لغو شد».
- **Failures don't stop the job:** a failed day records its reason (via `DescribeError`) and the job continues.
- **Final summary:** the days saved, skipped and failed (with reasons), and cancelled.
- **One range job at a time:** a second start returns the running job.
- **Reload-safe:** the page resumes the latest job after a reload.
- **Roles:** Admin and Finance only, the same as day pricing.
- **Validation:** from ≤ to; to ≤ today (Tehran); length ≤ 31 days.
- **Additive only:** a new service, endpoints and UI; existing routes and DTOs unchanged.

**Never:**
- Rename or remove existing code paths, routes, fields or files.
- Change single-day behaviour or the nightly job.
- Write to ERP.
- Run days in parallel.
- Add methods to `IPricingRunService`, which would break the test fakes.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Happy | 7 days, none saved | 7 snapshots saved oldest first; summary «۷ ذخیره» | — |
| Skip existing | 2 of 7 already saved, recompute off | 5 saved, 2 «رد شد (قبلاً ذخیره شده)»; existing snapshots untouched | — |
| Recompute | The same, recompute on | All 7 computed; the 2 existing ones are replaced | — |
| Saved meanwhile | Recompute off; a manual save lands while a day computes | That day is skipped at the pre-save re-check | — |
| Day fails | ERP error on day 3 | Day 3 «ناموفق: …»; days 4–7 continue | — |
| Cancel | Cancel during day 4 | Day 4 not saved (or finishes); days 5–7 «لغو شد»; job ends | — |
| Busy | A second start while running | Returns the running job's id/state | — |
| Invalid | from > to, > 31 days, or to in the future | 400 with a Persian message | — |

</frozen-after-approval>

## Code Map

- `Application/Pricing/PricingRunService.cs`:
  - `ComputeAsync` :108 is the reuse point. `DescribeError` :170 maps OCE to «محاسبه لغو شد.». `MaxConcurrentRuns` :53.
  - The service is a singleton (`Program.cs:79`). Do NOT add methods to `IPricingRunService` (:35); fakes in 5 test files implement it.
- `Application/Pricing/SnapshotService.cs`: `ExistsAsync` :43. `SaveAsync` :46 replaces the existing snapshot for that date in a transaction (:79-94). It is scoped, so resolve it via `IServiceScopeFactory` per day.
- `Infrastructure/BackgroundJobs/NightlyPricingService.cs` :128-157 has the skip / compute / re-check / save pattern to copy.
- `Application/Sepidz/SepidzFetchRunner.cs` is the model for a singleton job runner:
  - job record `SepidzFetchJob` :6, `SemaphoreSlim(1,1)` :43, `Latest`/`Get`/`NewJob` :54-58, `Start` with `Wait(0)` :72;
  - add a per-job `CancellationTokenSource`.
  - The validation model is `SepidzSalesService.ValidateRange` ~:86.
- `Controllers/PricingController.cs` (`api/pricing`, Admin and Finance): add `POST range`, `GET range/latest`, `GET range/{id}`, `POST range/{id}/cancel`.
- `Program.cs`: register the new runner as a singleton.
- UI:
  - `wwwroot/pricing/index.html` :243-251 is the date card (`#p-date`, `#p-run`, `#p-prog`, `#p-status`).
  - `js/app.js`: `RUN` :558, `runPricing` :600, `poll` :618, wiring :3233-3235, default date :3395.
  - Resume pattern: `saResumeJob` ~:2875.
  - Jalali helpers: `J.jval`, `J.setJ`, `J.isoToJ`.
- Tests: `Tests/PricingEngineTests/PricingRunServiceTests.cs` and `NightlyJobTests.cs` (`FakeRuns : IPricingRunService` :97). Use SQLite in memory with `SnapshotService`.

## Tasks & Acceptance

**Execution:**
- [ ] `Application/Pricing/PricingRangeRunner.cs` (new) -- `PricingRangeJob` holds from, to, recompute, state, total, done, current day plus its done/total, per-day results (date, status saved/skipped/failed/cancelled, message) and timestamps. The runner is a singleton with a lock, `Start`, `Get`, `Latest` and `Cancel`; it validates the range, runs the days in sequence with a scope per day, and copies the nightly pattern.
- [ ] `Controllers/PricingController.cs` -- the four new endpoints; 400 on validation errors.
- [ ] `Program.cs` -- DI registration.
- [ ] `wwwroot/pricing/index.html` + `js/app.js` -- a «روز / بازه» toggle in the date card; from/to `.jdate` inputs, the recompute checkbox, the «شروع» and «توقف» buttons, a progress bar, and a per-day result list with Jalali dates and status chips. Resume on load. Keep single-day mode unchanged.
- [ ] `Tests/PricingEngineTests/PricingRangeRunnerTests.cs` (new) -- every matrix row, with a fake `IPricingRunService` that yields results per date and can throw or delay for the failure and cancel cases.

**Acceptance Criteria:**
- Given a finished range job, when the user reloads the page, then the last job's summary is shown.
- Given single-day mode, when it is used, then its behaviour and API are unchanged.
- Given the full suite, when it runs, then it is green apart from the existing skip.

## Implementation Notes

## Plan Change Log

## Review Triage Log

**Pass 1 (2026-10-24)**

- **Lenses:** blind-hunter, edge-case-hunter, verification-gap, intent-alignment.
- **Verdicts:** high 0 · medium 2 · low 17 · false 0 · maybe-false 1.
- **Routes:** patch 12 · defer 2 · rejected the rest.

| # | Lens | Finding | Verdict | Route | Evidence / action |
|---|---|---|---|---|---|
| 1 | edge | Snapshots with zero rows or with RunWarnings are saved silently as «ذخیره» | medium | patch | Zero rows → Failed. Append the warnings to the day message, and show a warning chip. |
| 2 | intent/edge | After a reload, a finished job's summary sits in the hidden «بازه» panel | medium | patch | `rangeResume`: switch to «بازه» when the latest job is running or finished within the last 2h. |
| 3 | edge | A timeout OCE (job not cancelled) is reported as «لغو شد» | low | patch | Use a distinct timeout message. |
| 4 | edge | An unexpected loop exception marks the rest cancelled and the state Cancelled | low | patch | Use a faulted flag: remaining days Failed, state Failed. |
| 5 | edge | Progress overwrites «در حال توقف…» | low | patch | Ignore progress once cancellation is requested. |
| 6 | edge | Host shutdown → `CreateScope` throws per day → all days Failed | low | patch | Treat ObjectDisposed / ApplicationStopping as cancel and stop. |
| 7 | edge | ERP not configured → every day fails | low | patch | Preflight `IsErpConfigured` → 400 before the job is created. |
| 8 | blind/edge | Cancel is not attributed (any user can cancel, and it isn't recorded) | low | patch | `Cancel(id, user)` records CancelledBy (logged and in the view). |
| 9 | blind | Recompute replaces up to 31 days without confirmation | low | patch | A UI confirm when recompute is checked. |
| 10 | blind | The UI hides startedBy / startedAt | low | patch | Show them in the summary header. |
| 11 | vgap | No controller-level contract tests | gap | patch | Add PricingControllerRangeTests (shape, 400, 204, 404, alreadyRunning). |
| 12 | vgap | The role matrix omits the range actions | gap | patch | Add them to `PlatformMatrixTests.RoleFilter_ViewerGets403OnRunAndSave`. |
| 13 | blind/edge | Jobs are in memory only; lost on restart | low | defer | Documented limitation. Snapshots already saved persist. |
| 14 | vgap | `KeepJobs` eviction is untested | gap | defer | As filed. |
| 15 | blind | A range ending today blocks the nightly snapshot | low | reject | The same as a single-day manual save of today (an existing rule). |
| 16 | blind/edge | No lock against single-day or nightly runs; a race at save | low | reject | `SaveAsync` is transactional; a rare collision marks the day failed with a reason. |
| 17 | blind | Cancelling a finished job returns 200 | low | reject | Harmless. |
| 18 | blind | Latin digits in server messages; ARIA tab keys; polling backoff; midnight test flake | low | reject | Cosmetic or rare. |
| 19 | edge | A far-past `from` | low | reject | The user's choice; days fail with a reason. |

## Design Notes

**Caching:** each day's `ComputeAsync` refreshes the purchase-invoice cache. This only re-reads the ERP headers (the details are cached), which is acceptable for ≤ 31 days. Do not add a cross-day cache in this change.

**Settings:** they are re-read each day (period resolution per date), so a range may cross ERP periods correctly.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild45\` -- expected: all pass (650 before plus the new ones), 1 existing skip.
- `node --check` on `wwwroot/pricing/js/app.js` -- expected: OK.
