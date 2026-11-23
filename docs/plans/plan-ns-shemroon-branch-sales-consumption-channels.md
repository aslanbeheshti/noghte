---
title: 'NS Shemroon branch — «محاسبات فروش ← مصرف مواد (BOM)»: apply sales channels to the sold item BOM lines'
type: 'feature'
ticket: ''
baseline_revision: 'bcb5995b04e77ea2fb84400c5dd467371447b1cc'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-sales-actual-sepidz.md', 'plan-ns-shemroon-branch-consumption-variance.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** The branch «محاسبه مصرف» (BOM tab) explodes each sold item through **all** lines of its BOM. Sales-package BOMs (types 3/4) have lines that apply only to some channels. For example, «بسته بندی نوشیدنی گرم360» applies only to {اسنپ‌فود، سایت آنلاین، مشترکین}. A dine-in (سالن) sale currently consumes packaging it never used. The user asked: «لطفا کانالهارو هم اعمال کن» (2026-11-23).

**Approach.** Apply the line's channels at the **first layer of the sold item** (depth 0). This uses the same rule as «انحراف مصرف روزانه» (`ConsumptionVarianceExplosion.LineApplies`):
- An empty line channel set means all channels.
- A sale with «بدون کانال» uses all lines.

**Where each sale's channel split comes from.** It comes from the saved Sepidz channel sales for that branch and day: `SepidzItemChannelSales` through `SepidzChannelMap`, read locally through `IConsumptionVarianceSource.GetDaySalesAsync` (**no Sepidz call**). For each sold PFA the split is a list of (channel set, qty).

**Scaling.** The BOM run's root quantity stays `SalesActualEntries.QtySold`, which is unchanged. The channel split is used only as **shares** of that quantity, so Excel days and partial channel data still add up.
- A PFA with no channel data for that day uses all lines, as today. This covers Excel days, channel fetch failures and unmapped sale methods.
- If the split total is 0 or less, all lines are used as well.

**Scope of the filter.**
- Only the sold item's own layer-1 lines are filtered.
- Deeper layers explode exactly as today, with no channel filter. Type-2 BOMs carry no channels.
- MRP and requirement calculation are unchanged: the parameter is opt-in, like `alwaysExplodeRoot`.

**Result page.** The BOM tab shows a one-line note with the number of sold items whose channels were applied, and the number that used all lines because they had no channel data.

## Boundaries & Constraints

**Always**
- **Data:** read the existing local data only. No Sepidz or ERP calls beyond the BOM GETs that already happen, and no schema change.
- **BOM response:** parse `salesChannels` from the existing ingredients response (additive DTO field).
- **Quantities:** layer-1 quantity = Σ over splits that apply of (line qty × root qty × split share).
- **Tests:** new tests and an `EndpointTableTests` update if any endpoint changes. Persian UI.

**Never**
- Changing MRP or requirement explosion.
- Filtering below layer 1.
- Changing the saved `SalesActualEntries`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Mixed channels | آمریکانو 5 = سالن 2 + اسنپ‌فود 3; packaging line on {1,3,4} | Coffee lines ×5, packaging ×3 | — |
| All one channel | 5 × سالن {2} | Packaging 0 (line absent) | — |
| Empty line channels | Line with no channels | Counted for every sale | — |
| No channel data | Excel day / no channel rows for PFA | All lines (as today) | — |
| «بدون کانال» sale | Sale method not mapped | All lines for that share | — |
| Shares | Actual 6, channel rows 2 سالن + 2 اسنپ‌فود | Shares 50/50 → packaging ×3 | — |
| Deeper layers | Layer-1 line is a type-2 product with its own BOM | Exploded further without channel filter | — |
| MRP | Requirement run | Unchanged | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **BOM explosion:**
  - `Modules/Branch/Application/Services/BomExplosionService.cs`: `ExplodeManyAsync`, `ExplodeSingleAsync` (depth 0 handling), `GetIngredientsAsync` (parse `salesChannels`).
  - `Modules/Branch/Application/Interfaces/IBomExplosionService.cs`: new optional parameter, for example `IReadOnlyDictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>? rootChannelSplits`.
  - `Modules/Branch/Application/Common/BomDtos.cs`: `BomIngredientRawDto` gets `SalesChannels`.
- **Consumption run:** `Modules/Branch/Application/Services/SalesConsumptionCalculationService.cs` `RunAsync`, which already passes `alwaysExplodeRoot: true`. Build the splits from `IConsumptionVarianceSource.GetDaySalesAsync(facility, date)`; its `Lines` carry `PfaId`, `Channels` and `Quantity`, confirmed maps only. Add the note fields to the run result DTO.
- **Shared rule:** `ConsumptionVarianceExplosion.LineApplies` (reuse).
- **UI:** `wwwroot/branch/saleschanges.html`, BOM tab: show the run message or note.
- **Tests:** `Tests/PricingEngineTests/BranchReviewGapTests.cs` (`BomErp` fake) and/or a new `SalesConsumptionChannelTests.cs`. Update the `SalesActualSepidzTests` fake `IBomExplosionService` signature.

## Tasks & Acceptance

**Execution**
- [x] DTO + parse `salesChannels`; depth-0 channel filter in the explosion with shares.
- [x] Consumption run builds the splits from local Sepidz channel sales; the run result has the applied and fallback counts; UI note.
- [x] Tests for every matrix row.

**Acceptance Criteria**
- Given a day with Sepidz channel sales, when «محاسبه مصرف» runs, each sold sales-package item's layer-1 lines are counted only for the channel shares they apply to. Days or items without channel data behave exactly as before, and MRP is unchanged.

## Implementation Notes

Implemented 2026-11-23 (uncommitted). Files (all under `NSShemroonPricingApp`):
- `Modules/Branch/Application/Common/BomDtos.cs`: `BomIngredientRawDto.SalesChannels` (`List<int>`, default empty).
- `Modules/Branch/Application/Services/BomExplosionService.cs`: `GetIngredientsAsync` parses `salesChannels` (numeric array; missing or non-array means empty). `ExplodeManyAsync` takes an opt-in `rootChannelSplits`. A root's split is used only when it exists, is non-empty and sums to more than 0; otherwise all lines are used, as before. In `ExplodeSingleAsync`, at depth 0 only, each line's factor is Σ(qty of splits where `ConsumptionVarianceExplosion.LineApplies(line.SalesChannels, split.Channels)`) / Σ(all split qty), clamped at ≥ 0. A line with factor 0 is skipped. The child qty is line qty × root qty × factor. Depth ≥ 1 is untouched.
- `Modules/Branch/Application/Interfaces/IBomExplosionService.cs`: new optional parameter `IReadOnlyDictionary<int, List<(IReadOnlyCollection<int> Channels, decimal Qty)>>? rootChannelSplits = null`. MRP and requirement calls do not pass it.
- `Modules/Branch/Application/Services/SalesConsumptionCalculationService.cs`: new optional constructor dependency `IConsumptionVarianceSource? channelSource = null`. DI resolves it from the existing Program.cs registration, so `BranchModule` is unchanged. `RunAsync` reads `GetDaySalesAsync(facility, date)` (local DB only). It keeps `Lines` that are `Confirmed`, have a `PfaId` and a non-zero qty, groups them by PFA, and passes only roots with split total > 0. A source exception is logged and falls back to all lines. `SalesActualEntries` is not modified.
- `Modules/Branch/Application/Common/SalesCalculationDtos.cs`: `SalesConsumptionRunResultDto` adds `ChannelAppliedCount`, `ChannelFallbackCount` and `ChannelNote`, all additive.
- `wwwroot/branch/saleschanges.html`: after a successful «محاسبه», `runConsumption()` shows `result.channelNote` as a one-line `.sub` div (`#consumptionChannelNote`) under the success message.
- Review patch: `LoadChannelSplitsAsync` now returns a status (`Ok` / `Failed` / `NoSepidzBranch`).
  - `Failed` covers a source exception or no source. Its note is «خواندن کانال‌های فروش ناموفق بود؛ همه‌ی ردیف‌های BOM حساب شد».
  - `NoSepidzBranch` means `SepidzBranchIds` is empty. Its note is «این شعبه به شعبه‌ی سپیدز نگاشت نشده؛ همه‌ی ردیف‌ها حساب شد».
  - `Ok` note: «برای N کالای فروخته‌شده داده‌ی کانال بود و کانال‌ها اعمال شد؛ M کالا داده‌ی کانال نداشت و با همه‌ی ردیف‌های BOM حساب شد.»
  - The two fixed notes are public constants on `SalesConsumptionCalculationService`.
- Tests: new `Tests/PricingEngineTests/SalesConsumptionChannelTests.cs` (18 tests after review). The review added: partial overlap {1,2} vs {1,3,4}; a PFA that is both a root and a layer-1 child; the no-Sepidz-branch note; `Ignored`/`None`/`Unconfirmed` lines with a PFA not used; and the failure note. The text-search MRP test was dropped in favour of the behavioural default-call test.
  - Real `BomExplosionService` with a fake ERP in the real ingredients shape. It covers every matrix row: mixed, all-one-channel, empty line channels, no data, «بدون کانال», shares 6 → 3, deeper layers unfiltered, MRP default call unchanged, plus a split total ≤ 0 case and `salesChannels` parsing.
  - Three `RunAsync` tests: applied + fallback counts; no Sepidz fetch, no ERP posts and `SalesActualEntries` unchanged; Excel day; source failure or no source.
  - A UI text check.
  - `SalesActualSepidzTests.FakeBom` gained the new parameter.
- No endpoint change, so `EndpointTableTests` is not touched. No schema change.

Deviations / choices:
- "Applied" counts sold items with a valid channel split, whether or not their BOM actually has channel-specific lines. "Fallback" is every other sold item.
- No package gate: the filter applies to all depth-0 lines, not only type 3/4 package BOMs as in variance.
  - Real ERP data shows type-2 BOMs carry no `salesChannels`, which means all channels, so the result is the same.
  - Live verification on 2026-11-23 showed the filter working on type-4 lines.

## Plan Change Log

## Review Triage Log

2026-11-23, review findings:
- **Channel read status — patched.** The run now tells apart: OK; channel read failed or no source; no Sepidz branch mapped. Each has its own Persian note, and tests assert both fallback notes.
- **Note wording — patched.** The normal note now reads «برای N کالای فروخته‌شده داده‌ی کانال بود و کانال‌ها اعمال شد؛ M کالا داده‌ی کانال نداشت و با همه‌ی ردیف‌های BOM حساب شد.»
- **`BomDtos.cs` line endings — patched.** The file is back to LF, so its diff is only the added property. Every other changed file was checked against HEAD and has no line-ending churn. `BomExplosionService.cs` is CRLF in HEAD and stays CRLF.
- **Tests — patched.** Added partial overlap {1,2} vs {1,3,4}; `Ignored`/`None` lines with a PFA left out of the split; and a PFA that is filtered as a root but unfiltered as a child. The text-search MRP test was dropped; the behavioural default-call test covers it.
- **Package gate (type 3/4 only) — rejected.** Real ERP data shows type-2 BOMs carry no `salesChannels`, and live verification on 2026-11-23 showed the filter working on type-4 lines. Documented under Implementation Notes.

## Verification

- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=<temp nsbuild119>`: 1592 passed, 1 known skip, 0 failed (initial implementation, 2026-11-23).
- After the review patches, `dotnet test NSShemroonPricingApp.slnx -p:OutDir=<temp nsbuild120>`: 1595 passed, 1 known skip, 0 failed. `SalesConsumptionChannelTests` 18/18.
- `node --check` passes on both inline scripts of `wwwroot/branch/saleschanges.html`.
- Live local run, باغ فردوس, sales day 2026-11-21, with the real ERP (read-only BOM GETs) and saved Sepidz channel sales:
  - 54 items had channels applied and 0 used the fallback.
  - آمریکانو split as 3 سالن + 2 مشترکین.
  - «بسته بندی نوشیدنی گرم360» went from 5 to 2.
- Not done: a production check.
