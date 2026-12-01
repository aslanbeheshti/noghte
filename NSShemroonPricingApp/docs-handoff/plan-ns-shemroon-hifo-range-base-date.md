---
title: 'NS Shemroon HIFO — range base date (compute and save each day)'
type: 'feature'
ticket: ''
baseline_revision: 'NO_VCS'
created: '2026-11-03'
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

**Problem:** In «بهای تمام‌شده HIFO», the raw-material price (tab «قیمت مواد اولیه») can only be computed for one base date at a time. To get a saved HIFO run for every day of a period, which model 1 and model 2 food cost and the upcoming dashboard chart all need, the user has to run and save each day by hand.

**Approach:** Add a «روز / بازه» mode to the HIFO run card, mirroring the «بازه» tab of «قیمت‌گذاری روز».
- In range mode the user picks from..to and an optional «محاسبه‌ی مجدد روزهای ذخیره‌شده» checkbox.
- A server background job computes HIFO for each day, oldest first, and saves each day's run automatically.
- The job shows per-day status and progress and can be stopped.
- Clicking any saved day opens it as a saved run.

The single-day flow stays exactly as it is.

User decision (2026-11-03): «هر روز جدا محاسبه و ذخیره».

## Boundaries & Constraints

**Always:**
- **Additive only:** add new endpoints, a new service, new JS and new HTML; no renames of routes, files, columns or ids (memory feedback-no-breaking-renames).
- **Validation:** same as the pricing range — from ≤ to ≤ today (Tehran), at most 31 days, ERP configured.
- **Concurrency:** one HIFO range job at a time; a second start returns the running job. Each day counts against the existing HIFO concurrency cap, so it must not bypass it.
- **Existing days:** with recompute off, a day that already has a saved run is «skipped»; with recompute on, it is replaced.
- **Roles:** Admin and Finance can start and stop. Viewer sees nothing new (the run card is already hidden for Viewer).
- Reply in Persian; ERP is read-only.

**Never:**
- Changing single-day `POST /api/hifo/runs`, the save semantics, or HifoStore's unique-per-date rule.
- Computing a "range average".
- Touching the pricing range runner's behaviour.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Happy path | 1405/08/01..08/03, nothing saved | 3 days are computed and saved; the list shows «ذخیره شد» for each; the last day opens automatically | No error expected |
| Already saved | 08/02 saved, recompute off | 08/02 is «رد شد (ذخیره‌شده)»; the others are saved | — |
| Recompute | 08/02 saved, recompute on | 08/02 is replaced with a new run | — |
| Invalid range | from > to, a future date, or more than 31 days | 400 with a Persian message; nothing starts | Toast |
| Double start | a job is running | Returns the running job (AlreadyRunning) and the UI resumes it | — |
| Stop | user presses «توقف» mid-range | The current day finishes; the remaining days become «لغو شد» | — |
| Day failure | the engine throws or returns zero rows | That day is «ناموفق» with its message; the next days continue | — |
| Page reload | job running or finished less than 2h ago | The UI resumes range mode and the day list | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Application/Pricing/PricingRangeRunner.cs`: the pattern to mirror.
  - State types `RangeJobStates` / `RangeDayStatuses` / `PricingRangeDay` / `PricingRangeJobView` (:7-43). Reuse these types; do not copy them.
  - `ValidateRange` (:129), `StartAsync` (:137, single job and AlreadyRunning), `Cancel` (:169), `ExecuteAsync` (:188), `RunDayAsync` (:245, its per-day scope, exception mapping, and save with CancellationToken.None).
- `Application/Hifo/HifoService.cs`:
  - `HifoRunService` (:113-195), a singleton. It has `MaxConcurrentRuns` = 2 (:116, `_startLock`) and calls `PricingRunService.ComputeInScopeAsync(..., computeHifo:true, ...)`, then `Fill(run, result, meta)` (:173, internal static).
  - `HifoStore.SaveAsync(state, by, replace)` (:244-290) and `ExistsAsync(date)` (:242).
- `Controllers/HifoController.cs`: `[RoleAuthorize(Admin, Finance)]` (:20). The single-day endpoints (:34-108) stay untouched.
- `Controllers/PricingController.cs:159-205`: the range endpoints and `RangeView` shape to mirror.
- `Program.cs:80-84`: DI registrations. The new runner is a singleton.
- `wwwroot/pricing/js/app.js:681-814`: pricing range JS (`pModeSet`, `rangeStart`, `rangeStop`, `rangePoll`, `rangeShow`, `rangeResume`). Mirror its UX; do not edit it.
- `wwwroot/pricing/index.html:243-270`: range markup to mirror. The HIFO run card is at :304-312 (`#hf-runcard[data-hfw]`, `#hf-date`, `#hf-run`, `#hf-prog`, `#hf-status`).
- `wwwroot/pricing/js/hifo.js`:
  - state `H` (:9-14), `run()` (:169), `poll()` (:188), `loadSaved()` (:244), `openSaved(id)` (:259), `setTab` (:67), `init()` (:1470), `HifoView.open` (:1497);
  - Model 2 sets `#hf-date` (:1177).
- `Tests/PricingEngineTests/`: `HifoTests.cs`, `PricingRangeRunnerTests.cs`, `PricingControllerRangeTests.cs`. `EndpointTableTests.cs:226-236` pins the HifoController route and role list; add the new routes there.

## Tasks & Acceptance

**Execution:**
- [x] `Application/Hifo/HifoRangeRunner.cs` (new) -- Add a singleton `HifoRangeRunner`.
  - Reuse `PricingRangeRunner.ValidateRange` and its state types.
  - **Per day:** in a new scope, skip if `HifoStore.ExistsAsync` is true and recompute is off. Otherwise compute via `PricingRunService.ComputeInScopeAsync(computeHifo:true, ct)`, build state with `HifoRunService.Fill`, and save with `HifoStore.SaveAsync(replace: recompute)` using CancellationToken.None.
  - Record the saved run id on the day.
  - Hold a slot of the HIFO concurrency cap while a day computes. Expose a small acquire/release on `HifoRunService`, or a shared semaphore; when the cap is full, wait rather than fail.
  - Use the same exception mapping as `RunDayAsync`.
  - **Why:** server-side, so the job survives tab closes.
- [x] `Application/Pricing/PricingRangeRunner.cs` -- Only if needed, add an optional `SavedRunId` (int?) to `PricingRangeDay` and its view.
- [x] `Controllers/HifoController.cs` -- Add `POST api/hifo/range {from,to,recompute}`, `GET range/latest` (204 when none), `GET range/{guid}` and `POST range/{guid}/cancel`. Use the same shapes and messages as the PricingController range, plus a per-day `savedRunId`. Roles: Admin and Finance.
- [x] `Program.cs` -- Register `HifoRangeRunner` as a singleton.
- [x] `wwwroot/pricing/index.html` -- Inside `#hf-runcard`, add mode pills `#hf-mode [data-hfmode=day|range]` and a hidden `#hf-range` block. It holds `#hfr-from` and `#hfr-to` (jdate), `#hfr-recompute`, `#hfr-start`, `#hfr-stop`, `#hfr-prog`, `#hfr-status`, `#hfr-dayprog` and `ul#hfr-days`, plus an autosave hint.
- [x] `wwwroot/pricing/js/hifo.js` -- Add a range state and the functions `hfModeSet`, `hfrStart` (confirm when recompute is on), `hfrStop`, `hfrPoll`, `hfrShow` and `hfrResume`.
  - Mirror the app.js range functions.
  - Clicking a saved day calls `openSaved(savedRunId)` and marks it aria-pressed.
  - After the job finishes, auto-open the last saved day once.
  - Hide `#hf-save` in range mode.
  - Wire this up in `init()` and resume in `HifoView.open`.
- [x] `wwwroot/pricing/css/*` -- Reuse the existing range classes; add minimal styles only if needed.
- [x] `Tests/PricingEngineTests/HifoRangeRunnerTests.cs` (new) -- Cover the I/O matrix with a fake compute, same as `PricingRangeRunnerTests`: happy path, skip, recompute, validation, double start, cancel, a failing day, and the run cap respected.
- [x] `Tests/PricingEngineTests/EndpointTableTests.cs` -- Add the 4 new routes with Admin/Finance.

**Acceptance Criteria:**
- Given range mode, when a 3-day range completes, then `/api/hifo/saved` lists 3 runs whose RunDates are those days, and clicking each day in the list opens that saved run in «قیمت مواد اولیه».
- Given day mode, when the user runs and saves a single date, then the behaviour is identical to before.
- Given a Viewer login, when the HIFO page opens, then no range controls are visible and the range endpoints return 403.

## Implementation Notes

- 2026-11-03: implemented. `HifoRangeRunner` reuses `PricingRangeJob` and its view as well as the state types. The cap is shared through a new `IHifoRunSlots` (TryAcquireSlot/ReleaseSlot), which `HifoRunService` implements; `Start` now counts held range slots. DI resolves the same singleton. A compute delegate is injected through an internal ctor for tests.
- Stop: the current day's compute receives the job token (per Tasks, same as the pricing runner). A day still computing therefore ends «لغو شد», but a day already past compute is still saved.
- Skipped days also carry `savedRunId` (looked up via AppDbContext), so they can be clicked too. A concurrent same-day DbUpdateException with recompute off is marked «رد شد».
- Additional small edits: `applyRole()` keeps `#hf-save` hidden in range mode, and model 2's «رفتن به قیمت مواد اولیه» switches the card back to day mode.
- Verified: dotnet test 993 passed, 1 skip; node --check is clean. Preview against the real ERP: 1405/08/10..11 were saved (ids 7, 8) and each opened; with 08/10..12, two days were skipped and the 3rd was stopped; reload resumed; day mode unchanged.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-03)

**Verdict counts:** high 0, medium 5, low 9, false 2, maybe-false 0.

**Pre-review fix:** the implementer passed the job token to compute, which contradicts the frozen matrix ("current day finishes"). The orchestrator changed compute to use only the ApplicationStopping token and updated the cancel test.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | `IHifoRangeRunner.Cancel` doc says the current day is cancelled via token | low | patch | The doc contradicts the code after the stop fix; rewrite it |
| 2 | `DbUpdateException` swallowed as Skipped for any cause | medium | patch | The catch has no cause check; guard it with ExistsAsync |
| 3 | Stop during the last day leaves job state Done | low | patch | The finally only checks for Cancelled days; use CancelledBy |
| 4 | Cancelled-day message differs (DescribeError vs «لغو شد») | low | patch | Two code paths; unify on «لغو شد» |
| 5 | No log when a job starts | low | patch | A recompute run replaces up to 31 saved days; one log line |
| 6 | Program.cs cast of IHifoRunService to HifoRunService | low | patch | Brittle under a decorator; register the concrete singleton and map both interfaces |
| 7 | «توقف» re-enabled while a stop is pending | medium | patch | `hfrShow` enables it whenever running; `cancelledBy` is ignored |
| 8 | Finished job auto-opens its last day on every reload for 2h | medium | patch | `autoOpened` lives only in page memory; require `wasRunning` |
| 9 | alreadyRunning leaves the inputs showing another range | low | patch | Set the inputs from the returned job |
| 10 | TryAcquireSlot never tested with running single-day runs | medium | patch | Verification-gap lens, pre-verified |
| 11 | The real `DefaultCompute` (computeHifo:true) is never tested | medium | patch | Verification-gap lens, pre-verified |
| 12 | Controller range JSON and input paths untested | low | patch | Verification-gap lens; savedRunId drives the UI |
| 13 | DI shared-instance registration untested | low | defer | No Program.cs composition harness exists |
| 14 | OCE after a user stop could mislabel an ERP timeout as Cancelled | low | reject | Compute no longer receives the user token; the window is negligible |
| 15 | Shutdown OCE seen before the job.Cts callback | low | reject | The ApplicationStopping registration cancels the job token synchronously first; rare, and adds complexity |
| 16 | Slot wait has no upper bound | false | reject | Single-day runs end via ERP HTTP timeouts; the user can stop the range |
| 17 | `hfrStop` with null data | false | reject | The server always returns a JSON body on 200 |
| 18 | "منقضی شده" message vs no time-based expiry | low | reject | KeepJobs eviction is expiry from the user's view; cosmetic |
| 19 | ARIA tabs without arrow keys | low | reject | Mirrors the existing `#p-mode` pattern; buttons are tab-focusable |
| 20 | A range holds one HIFO slot for its duration | low | reject | Required by the plan's Always rule (respect the cap) |
| 21 | ReleaseSlot underflow ignored | low | reject | Acquire and release are paired in try/finally; adds complexity |
| 22 | Intent: stop is C2 (graceful), not C1 | — | no action | C2 matches the frozen I/O matrix |
| 23 | Intent: single-day can be refused during a range | — | no action | The plan's Always rule requires the shared cap |

## Design Notes

The compute path is shared with single-day runs (`ComputeInScopeAsync` + `Fill`), so a range day's saved run is byte-equivalent to a manual run plus save for that date. Model 1, model 2 and the dashboard chart consume these saved runs unchanged.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild42\'` -- expected: all pass (≥ 977 + new), 1 known skip
- `node --check wwwroot/pricing/js/hifo.js` -- expected: no output

**Manual checks:**
- Preview `ns-shemroon-pricing`, HIFO page, «بازه» mode. Run 2 recent days against the real ERP (read-only). Both are saved; each day opens; stop works; the single-day mode is unchanged.
