---
title: 'NS Shemroon branch — «انحراف مصرف روزانه» sales issuance: explode packaging lines to the last layer, keep other lines at layer 1'
type: 'feature'
ticket: ''
baseline_revision: '18c9c9abf59138acf081dd5189e05e825e8844dc'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-consumption-variance.md', 'plan-ns-shemroon-bom-excluded-codes.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** The sales issuance in «انحراف مصرف روزانه» explodes each sold item's sales BOM to **layer 1 only**. Some layer-1 lines are tagged **بسته‌بندی** in ERP (`ingredientType = 5`), for example «بسته بندی بشقاب‌های شیکاگو گریل» (2026001). These are packaging kits that have their own BOM: plates, containers, lids and so on. The branch stocks the physical parts, not the kit, so the issuance should carry the parts.

User request (2026-11-23): «موقع شکست BOM ها در لایه اول برای صدور حواله فروش، اگر به تگ بسته بندی در BOM ERP رسیدی، به اخرین لایه بشکن و محاسبات رو انجام بده، بقیه تگ ها در لایه اول محاسبه بشن».

**Approach.** Change the variance explosion only (`ConsumptionVarianceExplosion` and the ERP reads it uses).

1. **Layer-1 lines that are not packaging.** These are lines whose `ingredientType` is anything other than 5: غذای اصلی, نیمه‌آماده, تاپینگ, بار خشک, ادویه, or none. They stay exactly as today: layer 1 only, with the channel filter, unit conversion and BOM-exclusion rule.
2. **Layer-1 lines tagged بسته‌بندی (`ingredientType = 5`).**
   - First apply the layer-1 rules as today: channel filter, then exclusion.
   - Then explode the line's own product **recursively to the last layer**: read the BOM of its picked PFA for the day, and repeat for each line until a line has no BOM. Those leaves go into the issuance.
   - **Quantities multiply down the tree:** leaf qty = parent qty × line qty, with unit conversion at each step using the same math as layer 1.
   - **Deeper layers** have **no channel filter**; the channel decision was already made at layer 1. They do get the BOM-exclusion rule.
   - **Packaging without a BOM** stays a leaf as itself, which is the same as today.
   - **Safety:**
     - Cycle guard per path.
     - Maximum depth 10.
     - If the cap is reached, or a needed read fails, the preview stops with a Persian error, just like other strict reads. A partial issuance is never produced.
3. **Merging.** Leaves from different sold items or kits that land on the same item and unit are summed into one issuance line, as today.
4. **Already-posted days.** Days that are Posted or Issued keep their saved lines. The new rule applies to previews and posts from now on. A preview opened before this change has a different `linesHash`, so the existing `stale_view` guard sends the user to re-preview.

## Boundaries & Constraints

**Always**
- ERP access is GET only for the reads. The only write is still the existing purpose-9 issuance (post + accept).
- No schema change.
- The «مصرف مواد (BOM)» tab in «محاسبات فروش» is unchanged; it already explodes fully.
- MRP, requirement and pricing are unchanged.
- Strict reads: an incomplete list means stop.
- Tests use the fake ERP.

**Never**
- Exploding non-packaging layer-1 lines below layer 1.
- Applying the channel filter below layer 1.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Food line | Layer-1 line type 1 «غذای نیمه آماده» with its own BOM | Stays as itself at layer 1 (as today) | — |
| Packaging kit | 5 dishes; layer-1 packaging kit ×1 whose BOM = plate ×1 + lid ×1 | Issuance has plate 5, lid 5; kit not listed | — |
| Nested kit | Kit → sub-kit (packaging BOM) → cup ×2 | Cup = qty × 2, down to last layer | — |
| No BOM | Packaging line without BOM | Packaging item itself, as today | — |
| Channel | Kit line on {1,3,4}; sale on سالن {2} | Kit not counted → none of its parts | — |
| Units | Kit line in «عدد», part line in grams, stock unit kg | Converted at each step | Missing rate → warning, line excluded (as layer-1 rule) |
| Excluded code | Kit part is آب شرب / listed code | Dropped | — |
| Merge | Plate comes from two dishes' kits | One line, summed | — |
| Cycle / depth | Kit BOM refers back to itself | — | Persian error, no partial preview |
| Posted day | Day already Posted/Issued | Saved lines unchanged | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Explosion:** `Modules/Branch/Application/Services/ConsumptionVarianceExplosion.cs`.
  - `Explode`: layer-1 loop, channel `LineApplies`, `PickPfa`, unit math, `NeededConversions`, `BomExclusion`.
  - The ERP reads class in the same file: `ReadBomsAsync`, `ReadIngredientsAsync`, catalogs.
  - The catalog is pre-read before `Explode`, so the packaging sub-BOMs must be pre-read too. The simplest way is iterative: explode, collect the packaging PFAs that need ingredients, read them, and repeat until none are left, within the depth cap. Unit conversions must also be collected for the deeper lines.
- **Service:** `Modules/Branch/Application/Services/ConsumptionVarianceService.cs` (preview, post, check, Excel). Pricing reference math: `Application/Pricing/PricingEngine.cs` (`SumBom`, `ConversionRate`, `UnitBasis`).
- **DTO:** `ErpIngredient` in `Application/Common/ErpDtos.cs` (`IngredientType`). Packaging = 5.
- **Tests:** `Tests/PricingEngineTests/ConsumptionVarianceTests.cs`.

## Tasks & Acceptance

- [x] Read packaging sub-BOMs (iterative, strict, depth/cycle guard) plus their conversions.
- [x] Explode packaging layer-1 lines to leaves with multiplied, converted quantities, exclusion applied and no deeper channel filter; leave other lines unchanged.
- [x] Preview, post, hash and Excel all use the new lines; posted days stay untouched.
- [x] Tests for every matrix row.

**Acceptance Criteria**
- Given a sold dish whose sales BOM has a packaging kit line, when the sales issuance is previewed, the issuance lists the kit's last-layer parts with the right quantities instead of the kit. Every non-packaging line stays exactly as before.

## Implementation Notes

Implemented 2026-11-23 (uncommitted). Files: `Modules/Branch/Application/Services/ConsumptionVarianceExplosion.cs`, `Modules/Branch/Application/Services/ConsumptionVarianceService.cs`, `Tests/PricingEngineTests/ConsumptionVarianceTests.cs`. No schema, UI, endpoint or DTO change.

- **Explode.** The layer-1 body moved into a local `AddLine(ing, parentQty, parentFactor, layer, path, expand)`. Layer 1 calls it after the channel filter, with `expand = ingredientType == 5`. Exclusion, PFA pick, unit conversion and the quantity math are the same code as before. Quantity = `parentQty × UnitBasis(qty × rate, target.UnitFactor) ÷ parentFactor`. At layer 1 the parent is the sold PFA, so non-packaging output is identical.
  - **Packaging expansion.** If the picked PFA has a BOM with ingredients in the catalog, each sub-line is processed recursively with `expand = true`. A line's type does not matter below layer 1, and there is no channel filter there.
  - **Leaves.** No BOM, or a BOM with no ingredients, makes the line a leaf as itself.
  - **Merging.** Leaves merge in the existing `acc` by PFA, which also fixes the unit.
- **Guards.** A cycle is detected per path; the path holds the sold PFA and the kit PFAs. Expanding a PFA at layer ≥ `MaxPackagingDepth` (10) is refused, so the deepest leaf is at layer 10. Both throw `BranchOrderException(422, "bom_cycle" | "bom_too_deep")` with a Persian message. The controller already maps that, so no lines are returned.
- **Iterative loading.**
  - New `ExplosionCatalog.DayBoms` holds the picked day BOM for every PFA. `ConsumptionVarianceErp.PickDayBoms` uses the same ordering as before: sales package first, then applying date, version and id. It is extracted from `ReadCatalogForAsync`.
  - `ExplosionResult` gets `PendingBomPfas`, `PendingConversions` and `Complete`.
  - A PFA is pending when it is in the packaging subtree, is in `DayBoms` and its ingredients have not been read. A conversion is pending when its pair key is absent from `Conversions`; a pair already read and stored as null is not pending.
  - `ConsumptionVarianceService.ExplodeWithPackagingAsync` loops: explode, strictly read the pending ingredients (4 in parallel, `ReadIngredientsForAsync`) and the conversions, then repeat. A round cap of `MaxPackagingDepth + 2` is a safety net. The day BOM list is still read once.
  - `BuildExplosionAsync` is shared by preview, post (hash check), check and preview Excel, so all of them use the new lines. Posted/Issued days return their saved lines before any explosion.
- **Deviation / choice.** An empty sub-BOM (BOM with no ingredient rows) is treated like "no BOM": the kit stays as itself. The matrix did not cover this case.
- **Tests (+14 cases).**
  - Pure `Explode`: kit, nested kit, a deeper non-packaging line with a BOM, no BOM / empty BOM, the channel case (layer 1 only), units (grams→kg, kit `UnitFactor`, missing rate → warning, pending conversion), excluded part and excluded kit, merge across two dishes, cycle, and the depth cap (9 nested kits OK, 10 → error).
  - Service with the fake ERP: iterative sub-BOM and conversion reads with the post body, no sub-BOM read on a subscriber channel, a refused sub-BOM read → ERP read failure, an ERP cycle → `bom_cycle`, and Posted/Issued days keeping their saved lines.
  - Full suite: 1667 passed, 1 skipped, 0 failed.
- **After review round 1** (see the triage log):
  - Children of a kit no longer divide by the kit factor again.
  - A pending conversion and the kit's sub-BOM are read in the same round; the round cap is `2 × depth + 2`.
  - Nodes below layer 1 prefer non-sales-package BOMs, with a warning when only a sales-package BOM exists.
  - +5 test cases.

## Plan Change Log

## Review Triage Log

Review round 1 (2026-11-23):

1. **HIGH — the kit unit factor was divided twice. Verdict: confirmed and fixed.**
   - **Pricing-engine semantics.** `BomCostOn` and `SumBom` + `UnitBasis` give base-unit cost of a PFA = Σ(line qty × rate × child base-unit cost) ÷ unitFactor of that PFA. Each BOM is per 1 PFA unit and is divided once by its owner's factor.
   - **Derived quantity.** Child consumption in child PFA units = sale (sold base units) × Π line qty × rates ÷ (soldFactor × each kit factor × childFactor), with every factor applied exactly once.
   - **What the code did.** The kit qty `parentQty × UnitBasis(qb, kitFactor) ÷ parentFactor` is already in kit PFA units. Recursing with `parentFactor = kitFactor` divided by it a second time.
   - **Fix.** Recursion now passes `parentFactor = 1`. Layer 1 is unchanged: the parent there is the sold PFA and its factor is applied once.
   - **Test changes.** The test that asserted 0.04 now asserts 0.4. New pure test with sold 2 / kit 10 / child 4: plate = 20 × ½ × 1 × ⅒ × 8 × ¼ = 2 (the old code gave 0.2). New service test with factors 2/5/4/3; the hand math is in the doc comments.
2. **MEDIUM — a pending conversion cost an extra round. Verdict: fixed.**
   - When a conversion is pending on an `expand` line, the kit PFA is also added to `PendingBomPfas` if it is in `DayBoms` and its ingredients are not loaded.
   - The cap is now `2 × MaxPackagingDepth + 2`. It is an optional `maxRounds` parameter for tests, and the check is `round >= cap`.
   - **Tests:** a pure test that both are pending in the same round, and a chain of 5 kits each needing a new conversion. That chain needs 6 explosions: cap 5 passes, cap 4 gives `bom_too_deep`, and the default cap passes.
3. **LOW — sales-package BOM preferred below layer 1. Verdict: fixed, with a caveat.**
   - **Change.** `PickDayBoms(list, preferSalesPackage)`. Sold PFAs keep sales-package first. `DayBoms`, used for nodes below layer 1, now prefers types 1/2 and falls back to the latest. If the chosen sub-BOM is a sales package (3/4), `Explode` still expands it but adds a Persian warning: all channels' rows are summed.
   - **Caveat.** The ERP ingredients endpoint (`product-feature-applicabilities/{id}/boms/{date}/ingredients`) takes no BOM id. The pick therefore only decides the type check and the warning. It cannot choose which rows ERP returns when a PFA has both kinds of BOM.
   - **Test:** pick order for both preferences, plus warning or no warning.

Full suite after the fixes (OutDir `nsbuild130`): 1671 passed, 1 skipped, and 1 known-flaky test (`ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing`) failed, then passed on rerun.

## Verification
