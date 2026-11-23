---
title: 'NS Shemroon — configurable «کالاهای حذف‌شده از BOM» (default آب شرب 1012001) across all BOM calculations'
type: 'feature'
ticket: ''
baseline_revision: '3395853b13c4ef0ca050b2a58a8721e710811783'
created: '2026-11-23'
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

**Problem.** The user asked: «محاسبات آب شرب رو از تمام BOM ها حذف کن» (2026-11-23). Drinking water (آب شرب, code 1012001) appears as an ingredient in many BOMs, for example coffee. It must not count anywhere a BOM is used.

**Approach.** Add a new pricing setting **«کالاهای حذف‌شده از BOM»** (`BomExcludedCodes`), stored like `ZeroCostCodes`: a list of ERP item codes, with default `1012001`, editable by Admin in «تنظیمات و اتصال» next to «کالاهای بدون هزینه», using the same validation and lookup UX. Every BOM line whose item matches a listed code is **dropped**, at any layer, in all four places below.

**Where it applies (user decision, 2026-11-23: all four):**
1. **Branch «محاسبات فروش»:** «محاسبه مصرف» (BOM tab) and therefore «کاردکس روزانه». The water line is not exploded and not saved.
2. **Branch «انحراف مصرف روزانه»:**
   - The layer-1 explosion drops it.
   - It is not posted in the purpose-9 sales issuance.
   - It does not appear as a sales line in the variance.
   - Receipts and issuances of water from other documents still show as they are; only the BOM-derived sales line is removed.
3. **Branch MRP and requirement calculation:** dropped from the exploded need, so it is not in the computed need or the central-warehouse order.
4. **Central «بهای تمام‌شده» / pricing:** the pricing engine, HIFO model 1/2 and per-item kardex where BOM lines are summed.
   - The line is removed from the BOM breakdown tables and from cost.
   - It was already zero-cost through `ZeroCostCodes`; that setting stays as it is.

**Matching.** A line matches when the code of its referenced product, or the code of its resolved PFA, is in the list. Codes are normalized the same way as `ZeroCostCodeList`.

**Not retroactive.** Saved results (past runs, snapshots, posted issuances) are not rewritten. New runs or recomputes use the setting.

## Boundaries & Constraints

**Always**
- **Additive storage:** use the existing settings storage (AppSettings key/value, as `ZeroCostCodes` does), so no schema migration is needed. If a column is required, add it with a default.
- **Default value:** the default is `1012001` when the setting has never been saved.
- **Branch module access:** the branch module reads the setting through the existing pricing settings service. No ERP or Sepidz calls are added.
- **Permissions:** Admin only, the same as other settings. Add the endpoint to `EndpointTableTests` if one is added.
- **UI:** Persian, works at phone width.

**Never**
- Renaming or changing `ZeroCostCodes` behaviour.
- Rewriting saved history.
- Any ERP write other than the existing flows. The sales issuance is still the same single purpose-9 issuance, just without the excluded lines.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Default | Setting never saved | List = [1012001] | — |
| Consumption | آمریکانو BOM: coffee, water 0.16, side, packaging | Water absent from consumption; others unchanged | — |
| Deeper layer | Water inside a type-2 sub-BOM | Dropped there too | — |
| Variance | Day explosion includes water | No water in preview, issuance lines or hash | — |
| MRP | Need explosion includes water | No water in need/order | — |
| Pricing | Dish cost with water line | Line absent from breakdown; cost unchanged (was 0) | — |
| Edit list | Admin adds a second code | Applies to next runs | Invalid code → same validation message as ZeroCostCodes |
| Empty list | Admin clears list | Nothing excluded | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Setting:**
  - `Application/Common/PricingSettings.cs` (`ZeroCostCodes`, line 100)
  - `Application/Services/SettingsService.cs` (load, save, DTO; `ZeroCostCodeList` parse/join/normalize)
  - `Controllers/SettingsController.cs` (code validation at line ~63)
  - The settings UI in `wwwroot/pricing` (search for «بدون هزینه» / `zeroCost`)
- **Pricing engine:** `Application/Pricing/PricingEngine.cs` (zero-cost handling around line 52, `SumBom`, `GroupLines`) and `PricingModels.cs` (`ZeroCostCodes` option). The callers are `PricingRunService.cs:165`, `HifoModel2Service.cs:405` and `ItemKardexService.cs:437`. Check the HIFO model 1 path as well.
- **Branch BOM:** `Modules/Branch/Application/Services/BomExplosionService.cs` (used by `SalesConsumptionCalculationService` and `RequirementCalculationService`), `Modules/Branch/Application/Interfaces/IBomExplosionService.cs`, `BomDtos.cs`.
- **Variance:** `Modules/Branch/.../ConsumptionVarianceExplosion.cs` and `ConsumptionVarianceService.cs` (preview, post, hash).
- **MRP:** `MrpService` and any other BOM consumer. Grep for `/ingredients` and `ExplodeManyAsync` to find every BOM reader; every one must apply the exclusion.
- **Tests:** a new `BomExcludedCodesTests.cs` covering each consumer, plus settings tests.

## Tasks & Acceptance

**Execution**
- [x] Setting: storage, default, DTO, validation, settings UI.
- [x] Shared matcher (normalized code set; matches the line's product code or its PFA code).
- [x] Apply the exclusion in every BOM consumer: pricing, HIFO, kardex, branch explosion (consumption, requirement), MRP and variance.
- [x] Tests for every matrix row.

**Acceptance Criteria**
- Given the default setting, when any BOM-based calculation runs (sales consumption, variance preview/issuance, MRP/requirement, pricing/HIFO), then no line for code 1012001 appears in its output.
- Editing the list in settings changes the next runs only.

## Implementation Notes

Implemented 2026-11-23 on baseline `3395853` (not committed). Every touched file keeps its line endings from HEAD: `BomExplosionService.cs` is CRLF, all the others are LF, and the new files are LF.

**Setting**
- `PricingSettings.BomExcludedCodes`, default `DefaultBomExcludedCodes = "1012001"`. It is stored as an AppSettings key/value through the existing reflection store, so there is no migration. A missing row means the default; a saved `""` means nothing is excluded.
- `SettingsUpdateRequest.BomExcludedCodes`: null keeps the old value, `""` clears it. `SettingsDto.BomExcludedCodes` returns the normalized list.
- Validation reuses the `ZeroCostCodeList` parsing and limits (200 codes, 50 characters). The messages have the same wording as ZeroCostCodes, with «کالای حذف‌شده از BOM» in place of «کالای بی‌هزینه».
- New helper `ZeroCostCodeList.Contains(set, code)`.
- **No new endpoint.** The UI resolves titles through the existing Admin-only `GET api/settings/zero-cost-items?codes=`, so `EndpointTableTests` is unchanged.
- **UI:** a «کالاهای حذف‌شده از BOM» section inside the «کالاهای بی‌هزینه» card (`#s-bx-code`, `#s-bx-add`, `#s-bx-list`). In `app.js`, `bxSet`/`bxRender`/`bxResolve`/`bxAdd` reuse `zcSplit` and the same limits; `settingsForm` sends `bomExcludedCodes` (null until the list has loaded). The «بی‌اثر (BOM‌دار)» badge is not shown here, because excluding a BOM line also works for items that have a BOM.

**Matching: one rule everywhere (revised after review)**

A BOM line is dropped when either of these holds:
- **Its product code is listed.**
- **Every code of the line's variants (PFAs) is listed.** The list must not be empty. If only some variants are listed, the line is kept.

The settings hint states this rule. What counts as each code differs per consumer:

- **Pricing engine:**
  - The product code comes from the product catalog.
  - The variant codes are the codes of the known candidate PFAs (`CandidatePfas`).
  - This is the same multi-variant rule as ZeroCostCodes.
- **Branch explosion (`BomExplosionService`):** the rule comes from `BomExclusion.LineExcluded` and is applied to the ingredient line itself, before the PFA lookup.
  - The product code can be any of:
    - `productId` as a string (in this ERP the product id equals its code);
    - the code prefix of `productTitle` before " - ", for example «1012001 - آب شرب».
  - The variant codes are the line's `productFeatureApplicabilities`, a string array of PFA codes. This shape was verified live on 2026-11-23 as `["1012001"]`. It is parsed into `BomIngredientRawDto.PfaCodes`.
  - There is no longer a dependency on `productCode` from `?ProductId=`; that field was removed. The lookup's `code` is kept only as an extra fallback, checked after the lookup.
- **Variance (`ConsumptionVarianceExplosion.LineExcluded`):** the same `BomExclusion.LineExcluded` rule.
  - The product code is `productId` as a string, the catalog product code, or the title prefix.
  - The variant codes come from the line's `productFeatureApplicabilities`, or else from the product's variants in the catalog. A value that is known in the catalog is replaced by its PFA code; an unknown value is used as is, because with web JSON ERP's `["1012001"]` deserializes to 1012001.
  - The old rule that matched only the picked PFA is removed. `Explode` and `NeededConversions` skip exactly the same lines.
- **Shared branch helper:** `Modules/Branch/Application/Common/BomExclusion.cs`, with `LoadAsync`, `Matches`, `LineExcluded`, `TitleCode` and `CodeOf`.

**Consumers**
- **`PricingEngine`:** BOM lines are filtered when ingredients are loaded, in `ReadIngredientsAsync` (all paths: run, kardex tree walk, HIFO) and in `Ingest` for ingredients embedded in `boms/{date}`. The option is `PricingEngineOptions.BomExcludedCodes`.
  - **BOM emptied only by exclusion** (for example ice made only of water), on both the embedded and the ERP read path: the PFA goes into `_emptiedByExclusion` and `_ingredientsFinal`, so it is not read again from ERP.
  - `SumBom` then returns a complete zero: last, average and HIFO are all 0 and not incomplete. `BomCostOn` returns `(0, false)`.
  - The «BOM خالی» warning (`IsEmptyBom`) is suppressed in all four places, so the parent dishes stay complete.
- **Engine callers:** `PricingRunService` (day, range, nightly, HIFO model 1), `ItemKardexService.TraceAsync` and `HifoModel2Service`.
  - `Model2EngineSettings.BomExcludedCodes` defaults to `""`; `EngineSettings(PricingSettings)` fills it from settings.
  - The model 2 cache stamp gets `/bomx:<sorted codes>` only when the list is non-empty, so an empty list keeps the old stamp.
- **Branch `BomExplosionService`:** a new constructor `(ISettingsService? settings = null)`; null falls back to the setting's default. It reads the set once per `ExplodeManyAsync` and drops a matching line at any depth, before recursing into it. This covers sales consumption (and therefore the kardex) and `RequirementCalculationService`. DI now uses a factory registration.
- **`MrpService`:** reads no BOM (it was grepped), so it needed no change.
- **`ConsumptionVarianceExplosion`:** `ExplosionCatalog.ExcludedCodes`; excluded lines are skipped in `Explode` and in `NeededConversions`, so no unit-conversion read or warning is triggered for them.
- **`ConsumptionVarianceService`:** an optional `settings` constructor parameter (wired in `BranchModule`) sets the catalog codes in `BuildExplosionAsync`. Preview, post and recheck all use this path, so the purpose-9 lines and the hash exclude water.
- **Not changed:** saved history; there is still a single purpose-9 issuance; no ERP or Sepidz calls were added.

**Tests**
- **New file `Tests/PricingEngineTests/BomExcludedCodesTests.cs`** (after the review: 22 test methods, including 2 theories, for 25 test cases). It covers:
  - **Settings:** default value; edit and validation; empty list.
  - **Consumption (branch):**
    - default; deeper layer
    - match on the `productFeatureApplicabilities` array, where the fake lookup returns no `code` and no `productCode` and the lookup is never called for water
    - match on the title prefix, on `productId` equal to the code, and on the lookup `code` fallback
    - no false positive when nothing identifies water; only some variant codes listed → line kept
    - empty list; edited list
  - **Requirement/MRP:** the need, including the saved items.
  - **Variance:**
    - lines and hash
    - match on the catalog PFA code with no conversion
    - two variants: one listed → kept, both listed → dropped, and `NeededConversions` skips the same lines
    - the real ERP shape: a PFA-code list on the line, and the title prefix
  - **Pricing:**
    - the breakdown at every layer, with cost equal to the zero-cost run
    - embedded ingredients, and the all-water BOM not read again
    - **BOM emptied by exclusion** (ice made only of water) gives a complete zero and no EmptyBom warning, and its parent dish is complete; tested on both the embedded and the ERP read path
    - every candidate PFA code listed while the product code is not
    - empty list unchanged; product code vs. one variant
  - **UI:** text check.
- **Added to existing files:**
  - `ConsumptionVarianceTests.Preview_StoredBomExcludedList_ReachesExplosionThroughSettings`: a real `SettingsService` with a stored list `"105"`. It shows the wiring through the service: the line is absent from the preview and from the hash.
  - `PricingRunServiceTests.ComputeAsync_PassesBomExcludedCodesFromSettings`.
  - `HifoModel2Tests.CacheStamp_BomExcludedCodes_...`.
- **One existing test adjusted:** `HifoModel2Tests.CacheStamp_ZeroCostCodes_...` now passes `BomExcludedCodes = ""` so it isolates the zero-cost stamp.
- **UI labels:** in both settings lists, a code with no title in the snapshot shows «(در اسنپ‌شات نیست)» instead of «پیدا نشد». The «کالاهای بی‌هزینه» hint was updated to match. The UI makes no new ERP calls.
- **Full suite after the review patches** (OutDir `nsbuild123`): 1628 passed, 1 known skip, total 1629.
  - The first run had 1 failure, `ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing`. It is timing-based and unrelated to this feature; it passed on the rerun.
  - `node --check wwwroot/pricing/js/app.js` passes.

## Plan Change Log

## Review Triage Log

Review round 1 (2026-11-23): 7 findings, all patched.

1. **MEDIUM — a BOM emptied by exclusion had no cost.** Its parents became «ناقص» and it showed the EmptyBom warning.
   - **Fixed.** `_emptiedByExclusion` is tracked on both the embedded and the ERP read path.
   - `SumBom` and `BomCostOn` return a complete zero, and `IsEmptyBom` suppresses EmptyBom.
   - Test: `Pricing_AllLinesExcludedSemi_ZeroComplete_ParentComplete` (both paths).
2. **MEDIUM — branch matching relied on `code`/`productCode` from `?ProductId=`, which the real ERP may not return.**
   - **Fixed.** The branch now parses the ingredient line's `productFeatureApplicabilities` code array.
   - One rule, `BomExclusion.LineExcluded`, applies in the branch explosion and in variance: the product code (`productId` as a string, the catalog code, or the title prefix), or all variant codes listed.
   - The `productCode` dependency is removed; the lookup `code` is only a fallback. In variance, the picked-PFA-only rule is removed and `NeededConversions` uses the same rule.
   - The rule is documented in the settings hint and in this plan.
3. **LOW — snapshot title not found.**
   - **Fixed.** Both lists now show the code with «(در اسنپ‌شات نیست)» instead of «پیدا نشد». There are no new ERP calls.
4. **Test gap — pricing case where every candidate PFA code is listed but the product code is not.**
   - **Added:** `Pricing_AllCandidatePfaCodesListed_ProductCodeNot_LineDropped`, which also checks that a single listed variant keeps the line.
5. **Test gap — variance with two variants.**
   - **Added:** `Variance_TwoVariants_OneListedKept_BothListedDropped_ConversionsSkipSameLines`.
6. **Test gap — `ConsumptionVarianceService` preview with a stored non-default list.**
   - **Added:** `ConsumptionVarianceTests.Preview_StoredBomExcludedList_ReachesExplosionThroughSettings`.
7. **Test gap — branch explosion matching on the `productFeatureApplicabilities` array, with the fake lookup returning no `productCode`.**
   - **Added:**
     - `Consumption_DefaultMode_MatchesOnPfaCodeArray_LookupHasNoCodes`
     - `Consumption_OtherMatchRules_WaterDropped` (title prefix, productId equal to code, lookup code)
     - `Consumption_NothingIdentifiesWater_LineKept_NoFalsePositive`
     - `Consumption_PartialPfaArrayListed_LineKept`
     - `Variance_RealErpShape_PfaCodeListOnLine_TitlePrefix`

## Verification
