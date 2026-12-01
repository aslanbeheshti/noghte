---
title: 'NS Shemroon — brand and menu filters on «فودکاست به تفکیک کانال»'
type: 'feature'
ticket: ''
created: '2026-11-21'
status: 'built'
route: 'oneshot'
route_source: 'auto'
review: ''
review_source: ''
lenses_ran: []
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

User request, 2026-11-21: «تو فودکاست به تفکیک کانال، فیلتر برند و منو رو هم اضافه کن».

**Problem.** The channel food-cost tab can't be narrowed to one brand or one menu.

**Approach.**
- Add two optional filters, «برند» and «منو», to the tab (`wwwroot/pricing/js/chfc.js` + `index.html` `#hf-p-cf`) and to `GET api/hifo/channel-food-cost` (+ `/excel`) as `brandId` and `menuId`.
- A sale counts only if, on its sale day, the dish's menu matches the filter. Menu membership is effective-dated through `dbo.HifoMenuAssignments` (latest `EffectiveFrom` ≤ sale day), the same rule the «برند و منو» tab uses.
- `menuId` means that menu. `brandId` means any menu of that brand.
- The menu list follows the chosen brand.
- Inactive brands and menus still appear in the lists only if they have assignments in the range.
- A dish with no menu on that day is excluded when a brand or menu filter is set.

## Boundaries & Constraints

- **Additive only:** two optional query params, no DB change. Old calls without them behave as before.
- **Filter checks:**
  - an unknown `brandId` or `menuId` → 400 with a Persian message;
  - a `menuId` that doesn't belong to the given `brandId` → 400.
- **Same rules everywhere:** the filters apply to channel totals, dish rows, «بدون کانال» rows, KPIs and the Excel export, for both model 1 and model 2.
- **Filter state** is remembered with the other tab state (`ui.hifo.chfc`) and auto-reloads on change, like branch/channel.
- **Roles** stay the same. Persian UI; works at phone width.
- **ERP and Sepidz** are not touched.

## I/O & Edge-Case Matrix

| Scenario | Input | Expected |
|---|---|---|
| Brand | Sales of dishes in brand A's menus and brand B's menus | Only brand A dishes |
| Menu | menuId = M1 | Only dishes in M1 on their sale day |
| Effective date | Dish moved from M1 to M2 on day 10 | Days 1–9 count for M1, days 10+ for M2 |
| No menu | Dish without an assignment, brand filter set | Excluded |
| Mismatch | menuId not in brandId | 400 |
| No filter | Neither param | Same totals as before |

</frozen-after-approval>

## Implementation Notes

- Service: `Application/Hifo/ChannelFoodCostService.cs` (`ChannelFoodCostQuery`, `BuildAsync`). Read `HifoBrands`, `HifoMenus` and `HifoMenuAssignments` once per request, then resolve the menu per (PfaId, day) with the effective-date rule; see the logic in `HifoBrandMenuService`.
- Controller: `Controllers/HifoChannelFoodCostController.cs`.
- Return `brandOptions` and `menuOptions` (id, title, brandId) in the response for the dropdowns.
- Tests: extend `Tests/PricingEngineTests/ChannelFoodCostTests.cs` with every matrix row.
- Add a short DEPLOY.md note for the next package, then copy this plan to `docs/plans/` and add a README row.

## Verification

- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild101\'`: all pass, 1 known skip.
- `node --check wwwroot/pricing/js/chfc.js`.
