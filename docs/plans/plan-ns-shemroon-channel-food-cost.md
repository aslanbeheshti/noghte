---
title: 'NS Shemroon — channel-cost phase B: per-channel dish cost from sales-package BOMs, packaging split out, food cost % per channel (model 1 & 2)'
type: 'feature'
ticket: ''
baseline_revision: '56ae2bc41cead42d46ffd9bdbdda0db6a56401de'
created: '2026-11-17'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** the HIFO dish cost treats every BOM line as part of food cost for every sales channel. In sales-package BOMs (type 3 «پکیج فروش (با برنامه)», type 4 «پکیج فروش (هنگام تقاضا)») each line has:
- `salesChannels` ⊂ {1 اسنپ‌فود، 2 سالن، 3 سایت آنلاین، 4 مشترکین، 5 سازمانی};
- `ingredientType`, where 5 = «بسته‌بندی».

So the real cost differs per channel. Packaging must be booked separately, not as food cost.

Phase A (commit 56ae2bc) added sales per item × Sepidz sale method (`dbo.SepidzItemChannelSales`) and the mapping `SepidzChannelMap`:
- اسنپ فود→{1}
- سالن→{2}
- دلینو→{3}
- مشترکین→{4,5}
- other methods → «بدون کانال».

Verified 2026-11-17 against the real ERP (read-only):
- Sales-package BOM lines carry `salesChannels`, `ingredientType` and `excludedFromWaste`.
- Nested production-line BOMs (type 2, e.g. 2119020) carry none of these (empty / null).
- So the channel and packaging split applies only to the top-level lines of a sales-package BOM.

**Approach (phase B):**

**1. Cost split per dish (engine).**
- When a dish's chosen BOM is a sales-package BOM, its top-level lines are grouped into:
  - food vs packaging (`ingredientType == 5`);
  - channel set (`salesChannels`; an empty set means all channels).
- Each group stores its unit-basis cost: the same `LineHifo` → `UnitBasis` math the engine already uses.
- For any other BOM there is one group: food, all channels.
- The existing dish `HifoPrice` (all lines) is unchanged.

**2. Cost for a sales channel set S:**
- food(S) = Σ food groups whose channels ∩ S ≠ ∅;
- packaging(S) = Σ packaging groups whose channels ∩ S ≠ ∅.
- S comes from the sale method's mapping, e.g. مشترکین → {4,5}. A line counts if it is active in **either** channel (user decision).

**3. Food cost % per channel.**
- For each sale (day × branch × item × sale method from phase A, item → PFA via `SepidzItemMaps` as today), cost = qty × food(S), and separately qty × packaging(S).
- Two percentages, selected by a toggle «با بسته‌بندی / بدون بسته‌بندی»:
  - without packaging: Σ food ÷ Σ net;
  - with packaging: Σ(food + packaging) ÷ Σ net.
- A «هزینه بسته‌بندی» column is always shown.
- Rows for «بدون کانال» methods are shown separately and are not part of per-channel totals.
- The same coverage and null rules as today's food cost.

**4. Both pricing models.**
- A «مدل ۱ / مدل ۲» toggle:
  - model 1 uses the saved HIFO runs (latest run on or before the sale day, as today);
  - model 2 uses the existing model-2 computation.

**5. Where it shows.** A new tab «فودکاست به تفکیک کانال» on the HIFO page:
- filters: date range, branch, channel;
- toggles: with/without packaging, model 1/2;
- table per dish × channel with qty, net sales, food cost, packaging cost and food cost %;
- channel totals, and an Excel export.

The full dashboard with brand/menu filters on the first page is phase C.

**User decisions, 2026-11-17:**
- the channel mapping above;
- مشترکین → {4,5}, where a line counts if active in either;
- unmapped methods → «بدون کانال»;
- both filters: model 1/2 and with/without packaging.

## Boundaries & Constraints

**Always:**
- **ERP:** read-only (GET).
- **ERP DTOs (additive):**
  - `ErpIngredient`: `SalesChannels` (int list), `IngredientType`, `IngredientTypeTitle`, `ExcludedFromWaste`;
  - `ErpBom`: `Type`.
  - Carry them through `Model2ErpReader.Clone`.
- **BOM choice is unchanged:** newest BOM per PFA, as today. If the chosen BOM is not a sales package, the dish has a single all-channels food group.
- **Engine:**
  - Group the top-level lines in `SumBom`/`BuildRow` for the chosen BOM only. Do not change the recursion, the memo key or `HifoPrice`.
  - A cycle or incomplete line keeps its existing incomplete flag; its group cost uses the same values.
- **Storage (additive):**
  - New nullable column `dbo.HifoRunItems.ChannelCostJson` (nvarchar(max)), holding the compact groups `[{p:bool, m:channelMask, c:unitCost}]`, through migration `HifoRunItemChannelCost`.
  - Old runs without it: the channel report shows «برای این تاریخ دوباره محاسبه کنید» for days whose run has no channel data, and does not invent numbers.
  - Model 2: groups are kept on the in-memory `PricedRow`, as model 2 already does.
- **Untouched:** existing food-cost tabs, brand/menu, model-2 tab, dashboard card and their numbers.
- **Roles:** same as the HIFO food-cost tabs; amounts follow the existing rules.
- Persian UI; works at phone width.

**Never:**
- ERP or Sepidz writes.
- Changing the BOM pick rule.
- Waste (stays off).
- The phase C dashboard.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Pasta 5003001 | Package BOM: 10 food lines on {1,2,3,4}, packaging line on {1,2,3} | Snapp/salon/site: food = Σ10 lines, packaging = packaging line; مشترکین {4,5}: food = Σ10, packaging = 0 | — |
| Line-production dish | BOM type 2 | One group: food, all channels; packaging 0 | — |
| Channel-only line | Line only on {5} | Counts for مشترکین (set {4,5}), not for سالن | — |
| Empty channels | Package line with `salesChannels: []` | Treated as all channels | — |
| Toggle | 10 sold, net 1,000,000, food 300,000, packaging 50,000 | Without packaging 30%; with packaging 35%; packaging column 50,000 | — |
| Unmapped method | «ناهار تایم» sales | Separate «بدون کانال» row; not in channel totals | — |
| Old run | Day uses a run saved before this change | «دوباره محاسبه کنید» for that day | — |
| Model 2 | Same data | Per-channel numbers from model-2 prices | — |
| Existing numbers | Any existing tab | Unchanged | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **DTOs and reader:**
  - `Application/Common/ErpDtos.cs`: `ErpBom` L28, `ErpIngredient` L43.
  - `Infrastructure/ErpClient/ErpReader.cs`: `GetBomsAsync` L40, `GetBomIngredientsAsync` L133. `JsonSerializerDefaults.Web` maps camelCase.
  - Fakes: `Tests/PricingEngineTests/FakeErpReader.cs` L89, L209.
- **Engine:** `Application/Pricing/PricingEngine.cs`:
  - `Ingest` L193-200 (BOM pick); `BuildRow` L489; `SumBom` L708 (lines built at L750-774);
  - `ProductCost` L779; `UnitBasis` L289; `PricedRow` set at L555-573.
  - `Application/Pricing/PricingModels.cs`: `CostNode` L129 and `PricedRow`.
  - Add `ChannelGroups` to `PricedRow`, built from the top-level lines.
- **Model 1:**
  - `Application/Hifo/HifoService.cs`: `HifoStore.SaveAsync` L264, `HifoRowView.From` L39-55 and L278-295; write `ChannelCostJson`.
  - Entity `Domain/Entities/HifoRunItem.cs`.
  - Food-cost reading pattern: `HifoFoodCostService.BuildAsync` L243-370 (`Acc.Add` L463, `FoodCostPctOf` L198, run-per-day L276-281).
- **Model 2:** `Application/Hifo/HifoModel2Service.cs`:
  - `ComputeAsync` L336; `perDay` L480; `Model2ErpReader.Clone` L786; `Pick` L774;
  - cache `HifoModel2RunService` L900.
- **Channel sales:** `Domain/Entities/SepidzItemChannelSale.cs`; `Application/Sepidz/SepidzChannelSales.cs` (`ErpSalesChannels` L11, map read and Normalize).
- **New service and controller:** `Application/Hifo/ChannelFoodCostService.cs` + `Controllers/HifoChannelFoodCostController.cs` (`api/hifo/channel-food-cost`). Roles as `HifoFoodCostController`.
- **UI:** `wwwroot/pricing/index.html` `#hf-tabs` L348-355 (add a «فودکاست به تفکیک کانال» tab and panel); logic in `js/hifo.js` or a new js file.
- **Migration:** `Migrations/`, `HifoRunItemChannelCost`. Use `--configuration Release` and LF line endings.
- **Tests:** `HifoTests.cs`, `HifoFoodCostTests.cs`, `HifoModel2Tests.cs`, `SepidzChannelSalesTests.cs`. Add a new `ChannelFoodCostTests.cs`.

## Tasks & Acceptance

**Execution:**
- [x] DTO fields (+ fakes, Clone).
- [x] Engine channel groups on `PricedRow` (top-level package lines only).
- [x] Model 1 storage (`ChannelCostJson` + migration).
- [x] `ChannelFoodCostService` (model 1 & 2, with/without packaging, unmapped rows, old-run notice).
- [x] Controller, tab UI, Excel.
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria:**
- Given the pasta package BOM and sales of it under «اسنپ فود» and «مشترکین», when the channel report runs, then اسنپ‌فود gets food = Σ10 lines + packaging = the packaging line, مشترکین gets the same food with packaging 0, and the with/without-packaging toggle changes only the % as specified.

## Implementation Notes

- Groups are built in `BuildRow` (`ChannelGroupsOf`) by zipping `Ingredients(pfaId)` with `sum.Lines` (1:1 in `SumBom`); `SumBom`, recursion, memo and `HifoPrice` untouched. Mask 0 = all channels.
- Package detection: BOM `Type` 3/4. If ERP sends no type (0), a top-level line with non-empty `salesChannels` or `ingredientType == 5` marks it as a package (safety net; type 2 stays single group).
- ERP fields are read through lenient converters (number, string or `{id}`); unknown shape = empty, never breaks BOM reads.
- Storage: `ChannelCostJson` written only for BOM rows (cost rounded to 4 dp). Raw/no-BOM final items count as one food all-channel group = `HifoPrice` (no recompute notice).
- «بدون کانال» rows are costed with all BOM lines (channels 1–5) and shown separately; not in totals.
- Model 2: `Model2DayRow.ChannelGroups` ([JsonIgnore]) on the cached `Model2Result`; channel report reads the cache for the same from/to/branch/evalDate (404 `notComputed` otherwise; tab has «محاسبه‌ی مدل ۲» calling `api/hifo/model2/runs`).
- Report returns both % (without/with packaging); the UI toggle only chooses which one to show. Excel has both columns.
- Service is constructed in the controller (no DI registration); new UI script `wwwroot/pricing/js/chfc.js`.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-21)

**Verdict counts:** high 0, medium 4, low 12, false 2, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Invalid channel filter silently becomes «بدون کانال» | medium | patch | 400 |
| 2 | Out-of-range / unparseable salesChannels → mask 0 = all channels (packaging charged everywhere) | medium | patch | No-match mask + warning; [] only = all |
| 3 | Ingredient↔line pairing by index without check | medium | patch | Null groups + warning on mismatch / pair by id |
| 4 | Model 2 missing ChannelGroups booked as all-food | medium | patch | Mark and exclude |
| 5 | Same-date runs arbitrary; loads all runs | low | patch | ThenBy Id; bounded load |
| 6 | Total dishes counted per channel set | low | patch | Distinct |
| 7 | Dish meta from last-processed run; blank unit | low | patch | Latest run; fallback unit |
| 8 | Recompute days include filtered-out rows | low | patch | Filter |
| 9 | Unused map parameter | low | patch | Remove |
| 10 | Controller order / DI | low | patch | Validate first; DI if pattern |
| 11 | Channel select loses selection | low | patch | Keep option |
| 12 | Model-2 poll survives model switch | low | patch | Clear timer, bump seq |
| 13 | Excel name lacks eval date | low | patch | Add |
| 14 | Missing tests (filters, branches, warnings, mismatch, lenient JSON) | low | patch | Tests |
| 15 | Missing channel sales only detected per branch-day | low | reject | Phase A parity warning already checks per branch-day totals |
| 16 | Duplicate roles reflection helper in tests | low | reject | Test-only duplication, no harm |
| 17 | Migration Designer/snapshot, schema.sql missing from diff | false | reject | Excluded from review diff on purpose; schema.sql is built at handoff |
| 18 | Coverage differs from food-cost tab for old runs | false | reject | Frozen intent: old runs show «دوباره محاسبه کنید», no invented numbers |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild98\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local:
  - recompute one HIFO day against the real ERP (GET only), with Sepidz channel sales for that day;
  - open the new tab and check the pasta 5003001 channel numbers by hand from its BOM.
