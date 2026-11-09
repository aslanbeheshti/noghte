---
title: 'NS Shemroon pricing — zero-cost items setting + own-walk child labels in cost trees'
type: 'feature'
ticket: ''
created: '2026-10-31'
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

**Problem:**
- «سوپ سبزیجات فله» (2002001) and similar dishes are «ناقص» only because «آب شرب» (water) has no purchase invoice and no warehouse movement.
- In the cost trees, children of a semi-finished item whose average comes from its own stock walk show «—» in the moving-average column, which users read as a missing price.

**Approach:**
- **A) «کالاهای بی‌هزینه»:** a settings list of item codes (e.g. water, ice). The engine prices them at 0 in every method (Last, Avg, HIFO, and model 2's fixed prices) as complete, with the note «کالای بی‌هزینه طبق تنظیمات».
- **B) Clearer trees:** in every cost tree, children of an own-walk node show a muted label «از گردش خود ‹نام والد›» instead of «—» in the average column. This is display only.

## Boundaries & Constraints

**Always:**
- **Additive only:**
  - a new `PricingSettings` property stored as an AppSettings key/value (no migration);
  - a new warning constant;
  - a new `HifoSources` value `zero` (label «بی‌هزینه»);
  - an optional `CostNode` flag `AvgFromOwnWalk` that is omitted from JSON when false.
- **Prices change only for the listed codes** and their parents. With an empty list, daily pricing, HIFO and model 2 output are byte-identical. A test proves this.
- **Codes:** matched against the product or PFA code, trimmed, with Persian/Arabic digits normalised. Unknown codes are kept and shown as «پیدا نشد» in settings.
- **Settings UI:** Admin only, in «تنظیمات و اتصال». Add or remove codes, with titles resolved from the latest saved snapshot.

**Never:**
- No ERP writes.
- No change to saved snapshots (history). New or re-saved days pick up the change.
- No change to invoices' price-picking rules.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Water listed | soup BOM with water 0.8 kg; water has no prices | water line Last = Avg = 0, complete, note; soup no longer incomplete because of water; soup prices unchanged in value | — |
| Empty list | any fixture | identical to today's output | — |
| Listed item also has real prices | ice with a purchase invoice | still 0 (setting wins); note says so | — |
| HIFO | water listed | water HIFO = 0, source «بی‌هزینه», complete; parent HIFO not incomplete because of water | — |
| Model 2 | water listed | water priced 0 even though the run's raw price is null/0 | — |
| Raw row in the daily table | water listed | raw row 0/0 with the note | — |
| Tree, own-walk child | «اسفناج (دورچین)» under «اسفناج پاک شده (دورچین)» | the average cell shows «از گردش خود ‹اسفناج پاک شده (دورچین)›» (muted), not «—» | old snapshots without the flag: detect the parent by the existing own-walk warning text |
| Unknown code in settings | «999999» | saved; shown as «پیدا نشد» | — |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

- **`Application\Common\PricingSettings.cs`:** add `ZeroCostCodes` (string, comma/newline list), stored by `SettingsService` reflection (`StoredProperties`). Also extend `SettingsDto`, `SettingsUpdateRequest` and the validation in `Application\Services\SettingsService.cs`.
- **`Application\Pricing\PricingModels.cs`:**
  - `PricingEngineOptions`: add `ZeroCostCodes` (`HashSet<string>`).
  - `PricingWarnings`: add `ZeroCostItem`.
  - `HifoSources`: add `Zero` = "zero" plus its label.
  - `CostNode`: add `AvgFromOwnWalk` (`[JsonIgnore(Condition = WhenWritingDefault)]`).
- **`Application\Pricing\PricingEngine.cs`:**
  - `RawCost` (L852): return a 0/0 complete `NodeCost` with the note for listed codes **before** any price-source / fixed-price / HIFO lookup. Set the HIFO lane to 0 with `HifoSource` zero.
  - `BuildRawRow`: the same for raw rows.
  - Set `AvgFromOwnWalk` on own-walk rows (`BuildRow`, L493 `useOwn`) and nested own-walk nodes (L832).
  - `WithoutAverages` (L649) stays.
- **`Application\Pricing\PricingRunService.cs`:** the shared engine-options builder (`ComputeInScopeAsync`) fills `ZeroCostCodes` from settings, so daily, range, nightly and HIFO all get it. Check `HifoModel2Service` builds its options the same way, or pass the set there too.
- **Front end:**
  - `wwwroot\pricing\js\app.js`: `treeHtml` (L817, the pricing and history drawers), `kardexTreeHtml` (L1473), and the settings form (`loadSettings` / `settingsForm` / `saveSettings`).
  - `wwwroot\pricing\js\hifo.js`: `treeHtml` (L276).
  - `index.html` `#v-settings`: a new card «کالاهای بی‌هزینه».
  - The label shows when the parent node has `avgFromOwnWalk` **or** (old JSON) a warning starting with the own-walk text (`OwnStockAverageLine`, or the row-level `OwnStockAverage` prefix «میانگین متحرک این کالا از روی موجودی خودش»).
- **Tests:** `Tests\PricingEngineTests`: `BomOwnAverageTests`, `PricingEngineMatrixTests` (FakeErpReader), `HifoTests`, `HifoModel2Tests`, and the settings tests (grep `SettingsUpdateRequest`).

## Tasks & Acceptance

**Execution:**
- [x] Settings model, DTO, update request, validation and normalisation -- the new key/value setting.
- [x] Engine options plus the `RawCost` / `BuildRawRow` zero-cost path, covering the HIFO and model-2 fixed-price lanes; the `AvgFromOwnWalk` flag -- core.
- [x] Options builders (`PricingRunService`, `HifoModel2Service`) fill the set from settings -- reach every caller.
- [x] Settings UI card (Admin): chip list of codes with resolved titles (from the latest snapshot via an existing read-only API, or a tiny new `GET api/settings/zero-cost-items` returning code → title) -- admin control.
- [x] Tree renderers (pricing/history drawer, kardex, HIFO): the muted own-walk label -- clarity.
- [x] Tests: every matrix row, plus byte-identical output with an empty list and settings round-trip -- proof.

**Acceptance Criteria:**
- Given water in the list, when 1405/08/01 is recomputed, then «سوپ سبزیجات فله» is not incomplete because of water.
- Given the soup drawer, then «اسفناج (دورچین)» shows the own-walk label instead of «—».
- Given an empty list, then all existing tests pass unchanged.

## Implementation Notes

- Code matching lives in `ZeroCostCodeList` (PricingSettings.cs): split on , ، ; ؛ newline/tab, trim, Persian/Arabic digits → ASCII, dedupe; stored comma-joined. Empty list → `ZeroCostCodes = null` in engine options (no code path runs).
- `RawCost` checks the list before `FixedRawCost` and every price source; the own-walk day cost (`ChildAverageOn`, BOM inflow cost) also returns 0 for listed items so own-walk parents are not incomplete because of water.
- The note «کالای بی‌هزینه طبق تنظیمات» stays on the tree line / raw row only; `CollectWarnings` and `CollectHifoWarnings` skip it so parent rows get no new warning.
- Also passed to `ItemKardexService.TraceAsync` (BOM kardex inflow costs) and model 2 (`Model2EngineSettings.ZeroCostCodes`; cache stamp gets a `/zero:` suffix only when the list is non-empty).
- `GET api/settings/zero-cost-items?codes=` (Admin): titles from the latest snapshot — row codes (PFA) first, then tree-line codes (product) via a DetailJson LIKE prefilter.
- `BomTreeLine`/`BomTree` (kardex) carry `AvgFromOwnWalk` too. HIFO tree: no label (see review fixes).
- Review fixes (2026-10-31): `ZeroCostItemsAsync` loads the latest snapshot once and walks trees in memory on normalized codes (returns `HasBom`; endpoint rejects `?codes=` over `MaxQueryLength`); matching is case-insensitive (Normalize upper-cases) and whitespace is a separator on server and client; a PFA code zeroes only that PFA — a BOM line is zero only when the product code or all its candidate PFAs are listed, otherwise priced normally with note `ZeroCostPartial`; the price kardex of a listed bomless item starts with `ZeroCostKardex` (real walk kept); model-2 stamp uses the sorted normalized list; HIFO tree own-walk label removed (HIFO never uses the own walk). UI: «بی‌اثر (BOM‌دار)» tag, 200-code cap message, no input maxlength, unresolved state on lookup failure, stale-response guard, items cleared on save, focus moves after chip delete. Tests added in ZeroCostItemsTests, PricingRunServiceTests, HifoModel2Tests and PlatformMatrixTests.

## Plan Change Log

## Review Triage Log

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild102\` -- expected: all pass (1 known skip).
- `node --check` on `app.js` and `hifo.js` -- expected: no errors.

**Manual checks:**
- In the preview, as Admin:
  - add «آب شرب»'s code;
  - run pricing for 1405/08/01 (run only, no save) and check the soup;
  - open the soup drawer from History and check the labels.

**Results (2026-10-31):**
- `dotnet test` — 964 passed, 1 known skip (new `ZeroCostItemsTests`: 11 tests).
- `node --check` app.js / hifo.js — OK.
- Preview (Admin, localhost): added 1012001 (آب شرب) + 999999 → chips «آب شرب» / «پیدا نشد»; saved. Run 2026-10-23 (no save): soup 2002001 complete, last/avg identical to a run with an empty list; across all 1045 rows only the water row's own prices changed (null → 0); 89 rows changed only incomplete flags (14 became fully complete). History drawer of the saved 10-23 soup (old snapshot, no flag) shows «از گردش خود ‹اسفناج پاک شده ( دورچین )›» etc. Settings list restored to empty afterwards.

### Review pass 1 (2026-10-31) — 4 lenses; verdicts: high 0 · medium 6 · low 12 · false 1 · maybe-false 0

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Settings→engine wiring (PricingRunService, model-2 compute + cache stamp) and ChildAverageOn zero path untested | medium | patch | verification-gap |
| 2 | Title lookup: one LIKE scan per code, raw-JSON needle misses Persian-digit/space codes | medium | patch | walk latest snapshot trees once in memory with normalized compare; cap codes |
| 3 | Listed code of a BOM item silently ignored but shown as found | medium | patch | lookup returns hasBom; UI tag «بی‌اثر (BOM‌دار)» |
| 4 | Price kardex of a listed raw item shows real walk prices, no note | medium | patch | zero-cost banner/note in trace |
| 5 | maxlength=50 truncates pasted multi-code input | medium | patch | remove maxlength |
| 6 | Settings endpoint not in Admin-only role matrix | low | patch | add to PlatformMatrixTests |
| 7 | Case-sensitive code match | low | patch | OrdinalIgnoreCase |
| 8 | A listed PFA code zeroes all variants of the product | low | patch | PFA code → that PFA only; product code → all |
| 9 | Client/server separators differ; client has no 200 cap | low | patch | align |
| 10 | zcResolve failure leaves «…» forever; stale ZC.items; races; focus lost on chip delete | low | patch | |
| 11 | Model-2 stamp uses unnormalized order-dependent text | low | patch | sorted normalized |
| 12 | HIFO tree label refers to moving average HIFO doesn't use; old-run fallback broken | low | patch | drop label from HIFO tree |
| 13 | Zero-cost list not recorded in snapshot/run meta | low | defer | provenance |
| 14 | Transfer invoices for listed items now price at 0 instead of blocked | low | defer | product decision raised to user |
| 15 | Hardcoded Persian warning prefixes in JS | low | reject | fallback only for old snapshots |
| 16 | Static lookup not on ISettingsService | low | reject | style |
| 17 | avgFromOwnWalk changes DetailJson of own-walk items | false | reject | no code compares DetailJson across days |
