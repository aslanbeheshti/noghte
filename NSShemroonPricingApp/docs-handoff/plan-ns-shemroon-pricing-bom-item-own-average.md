---
title: 'NS Shemroon Pricing App — own moving average for BOM items stocked at the reference warehouse'
type: 'feature'
created: '2026-10-07'
status: 'built'
route: 'full'
baseline_revision: 'NO_VCS'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** today a semi-finished (or any BOM) item's moving-average price is only the BOM roll-up at the base date: Σ(qty × each ingredient's moving average on the base date). The item's own stock and production history are ignored. Stock produced earlier, at different ingredient costs, is therefore valued at today's recipe cost.

**Human decision (2026-10-07):** the opening price of each semi-finished item comes from the imported stocktake fee list, not from its ingredients. During the period, the item is priced from its ingredients. These are the human-approved rules.

1. **Which items:** any PFA with a BOM that has an inventory item and movements at the reference warehouse (1044) gets its **own moving-average walk**, using the same `AppMovingAverage` rules as raw items. This is not tied to product type, so final products stocked in 1044 are included automatically.
2. **Valuation in the own walk:**
   - **First stocktake (opening):** Q₀ × **imported stocktake fee** of that PFA.
   - **Inflow «تولید» or «انتقال» (and any other non-purchase, non-stocktake inflow):** valued at the **BOM cost on that inflow's day**. That is Σ(ingredient qty × conversion × ingredient moving average **on that day**), ÷ unitFactor.
     - A raw ingredient's average is its own walk evaluated at the end of that day.
     - A nested BOM ingredient that is itself stocked uses its own walk's average on that day (recursive, cycle-safe). Otherwise it uses its BOM roll-up on that day.
   - **Purchase inflow** (rare): same as raw, i.e. the invoice fee.
   - **Outflows, negative-stock rule, later stocktakes:** exactly as raw items. A later stocktake with Q ≤ 0 re-bases at the BOM cost of that day; there is no purchase fee for BOM items.
3. **BOM version:** use the BOM valid at the base date for every inflow day. Only the ingredient prices are per-day.
4. **Last-price method:** unchanged. BOM × the ingredients' last purchase prices at the base date.
5. **Fallback:** a BOM item with no inventory item or no movements in 1044 keeps today's method (BOM roll-up at the base date).
   - If the first stocktake has no imported fee: use the BOM cost on that day, with a warning «فی انبارگردانی ایمپورت نشده؛ از بهای BOM همان روز».
6. **Opening-fee import:** BOM items at the reference warehouse are included in the Excel template, together with raw items whose first movement is a stocktake. Their imported fees are no longer marked «بی‌اثر» and are used.
7. **Parents use the walk:** when a parent BOM uses a stocked semi as an ingredient on the base date, the parent's roll-up uses that semi's **own walk average**, not its pure BOM roll-up. The final row of a stocked BOM item shows AvgPrice = its walk result.

## Boundaries
- **Unchanged:** raw-item pricing; the ERP-mode price source (`PriceSources.Erp`, which keeps today's behaviour); snapshot schema (only new warning strings / DetailJson extras are allowed); transfer invoice rules; markup feature.
- **Performance:** walk each raw PFA once and record the average after each day, so that a day's average is a lookup and no re-walk is needed. The only extra ERP reads are one transactions read per stocked BOM item.
- **ERP:** read-only.
- **Snapshot detail:** a stocked BOM item's DetailJson root keeps the BOM tree for the base date, so the drawer still works. Add a note or warning that the average comes from its own stock walk, with the closing Q and avg.
- **Kardex page («کاردکس قیمت کالا»):** stocked BOM items get the raw-style «ریز اسناد» / «خلاصه‌ی روزانه» trace.
  - Cost source for production rows: a new `AppCostSource.BomCost` «بهای BOM روز».
  - The existing BOM daily snapshot view stays available, e.g. as a third view chip.

## Verification items
- **ERP check (read-only, if reachable):** for 2–3 real semi items at 1044 (e.g. 2019011 «سس سوسیس کاری», 2003002 «پیاز آماده»), confirm their movement purposes («تولید» vs «انتقال»). Record the result in Implementation Notes. If the ERP is unreachable or needs a login you cannot do, say so and continue; rule 2 already treats both the same.
- **Tests (SQLite / pure):**
  - opening from the imported fee;
  - a production inflow valued at the BOM cost on that day, using ingredient averages that changed between days;
  - outflow at the average;
  - nested stocked semi;
  - fallbacks (no item, no fee);
  - a parent using the child's walk average;
  - last-price unchanged;
  - ERP mode unchanged;
  - template includes semi;
  - kardex trace for a semi.
- `dotnet build`, `dotnet test` (scratch OutDir if 5274 locks bin; `Nav_KardexHiddenForWarehouse` is the only expected failure in that mode).
- **Never:** do not save snapshots or issue invoices against real data.
</frozen-after-approval>

## Implementation Notes (2026-10-07)

### Files changed (NSShemroonPricingApp)
- `Application/Pricing/AppMovingAverage.cs`:
  - `AppWalkPrices.InflowCost`: optional `Func<DateOnly, decimal?>`, the BOM cost of a day.
  - New `AppCostSource.BomCost`.
  - Three `Walk` branches use `InflowCost` only when it is set, so raw behaviour is identical.
  - New `AppDayAverages`: a per-day lookup built from a step trace.
- `Application/Pricing/PricingEngine.BomWalk.cs` (new):
  - `OwnStockWalk`.
  - `BomCostOn(pfa, day)`: memoized by (pfa, day), cycle-safe.
  - `ChildAverageOn`.
  - Kardex tree helpers: `LoadTreeIngredientsAsync`, `TreeBomPfas`.
- `Application/Pricing/PricingEngine.PriceSources.cs`:
  - `IPriceSource` gains `AddBom`, `OwnWalk` and `AverageOn`. The ERP source implements them as no-op or null.
  - In `AppPriceSource`:
    - raw walks keep their steps, which gives the per-day lookup;
    - `OwnWalk` walks a stocked BOM PFA once;
    - `TraceBom` builds the kardex trace;
    - `LookupBomItems` is used by the kardex only.
- `Application/Pricing/PricingEngine.cs`:
  - `RunAsync` calls `AddBom` for each BOM target, plus a run warning if the stock list is unavailable.
  - `BuildRow` and `ProductCost` use the own-walk average (rule 7).
  - `CollectWarnings` skips the line note.
  - `Needs.BomPfas`; `MovingAverageResult.Qty`.
  - `ReadIngredientsAsync` extracted from `LoadIngredientsAsync`.
- `Application/Pricing/PricingEngine.Trace.cs`:
  - `RawTrace.BomWalk` and `RawTrace.OwnWalk`.
  - A PFA with its own BOM goes to `TraceBomAsync`, which reads only that item's tree plus the reference-warehouse stock list.
- `Application/Pricing/PricingModels.cs`: new warnings (listed below).
- `Application/Pricing/ItemKardexService.cs`:
  - `RawKardex.OwnWalk`;
  - `OwnWalkNotice`;
  - the `BomCost` cost-source label.
- `Application/Pricing/OpeningBalanceService.cs`:
  - the template includes BOM PFAs stocked at the reference warehouse;
  - `PfasWithoutEffect`: `NoEffectBom` now applies only to no-BOM sibling variants, and its label was updated.
- `wwwroot/js/app.js`, `wwwroot/index.html`: kardex views; page and help texts.
- Tests:
  - new `Tests/PricingEngineTests/BomOwnAverageTests.cs` with 14 tests;
  - 2 tests in `OpeningBalanceTests.cs` updated (see Deviations).

### How it works
- **Which items:**
  - A BOM target gets its own walk only if its PFA is in the reference-warehouse stock list that `RunAsync` already reads. No extra item-id lookups are made.
  - The only extra ERP read is one transactions read per stocked BOM PFA.
  - No movements up to the base date: `OwnWalk` = null. The item keeps the base-date roll-up, with no warning.
  - Unreadable transactions: roll-up, with the warning `OwnWalkUnavailable` plus `TransactionsUnavailable`.
- **Per-day lookup:**
  - Each raw PFA is walked once, and its steps are kept. `AppDayAverages` stores a running maximum of the step days.
  - The average at the end of day d is the `AvgAfter` of the last step in the longest prefix (in walk order) whose steps all have day ≤ d. It is found by binary search, with no re-walk.
  - When the applying-date order matches the day order (the usual case), this equals "the walk evaluated at the end of day d". The base-date value equals the walk result.
  - With out-of-order postings, a late-posted earlier-day movement is ignored until the later day. A future movement never leaks in.
- **BOM cost of a day:** `BomCostOn(pfa, d)` = Σ(qty × conversion × child average at d) ÷ unitFactor, always on the base-date BOM (rule 3).
  - Raw child: the per-day lookup, combined across variants with the multi-variant rule.
  - Stocked BOM child: its own walk's lookup. If it has no movement by day d, its BOM cost of that day.
  - Non-stocked BOM child: recursive `BomCostOn`.
  - Results are memoized by (pfa, day).
  - Cycle protection: an in-progress set in `BomCostOn` cuts the cycle, and results that depend on the cut are not cached. An in-progress set in `OwnWalk` returns null, so the caller falls back to the BOM cost.
  - Unpriced lines make the cost partial, as in `SumBom`. The inflow step gets `BomCostIncomplete` and the row is marked `IncompleteAvg`.
- **Walk with `InflowCost`:**
  - Non-purchase, non-stocktake inflow: BOM cost of the day. If null, the current average with `InflowWithoutBomCost`.
  - First stocktake without an imported fee: BOM cost of the day, with «فی انبارگردانی ایمپورت نشده؛ از بهای BOM همان روز». The first-purchase fallback is skipped.
  - Later stocktake re-base at Q ≤ 0: BOM cost of the day, not the last purchase fee.
  - Purchases and outflows: unchanged.
- **Rows:**
  - A stocked BOM row has AvgPrice = walk value and IncompleteAvg = whether the walk is incomplete.
  - LastPrice is unchanged: BOM × last purchase prices.
  - The DetailJson root keeps the base-date tree. The row warning `OwnStockAverage` gives the closing quantity and average and says the tree is for comparison.
  - Parents use the child's walk average. The parent's tree line carries `OwnStockAverageLine`, which is not copied into the parent row's warnings.

### New warning and cost-source strings
- `StocktakeFromBomCost`: «فی انبارگردانی ایمپورت نشده؛ از بهای BOM همان روز» (exact spec text).
- `InflowWithoutBomCost`, `BomCostIncomplete`.
- `OwnStockAverageLine`, `OwnStockAverage(q, avg, unit)`.
- `OwnWalkUnavailable`, `StockUnavailableBomWalk` (run warning).
- Kardex:
  - `ItemKardexService.OwnWalkNotice`;
  - the label for cost source `BomCost` is «بهای BOM روز».

### Template / import
- The template contains:
  - raw PFAs whose first movement is a stocktake;
  - all BOM PFAs that have an inventory item at the reference warehouse (no transaction reads needed);
  - already-imported rows.
- Only PFAs without a fee are added. Import itself is unchanged.
- In the list, an imported fee on a BOM PFA now shows «استفاده می‌شود». `NoEffectBom` remains only for a no-BOM sibling variant of a product that has a BOM.

### Kardex UI
- A BOM item gets a third view chip, «روزهای ذخیره‌شده (BOM)» (`k-view` option `saved`). It is added and removed dynamically.
  - «ریز اسناد» and «خلاصه‌ی روزانه» call `api/kardex/raw/{pfa}`, which now returns the own-walk trace with `ownWalk: true`.
  - The `saved` view calls `api/kardex/bom/{pfa}`, with the BOM tree drawer as before.
  - Switching between the raw and saved views reloads the data. Switching between details and daily only re-renders.
  - Excel export follows `KX.kind`, as before.
- If the item is a BOM kind without its own walk (not stocked), the UI switches automatically to the saved view with a toast. This was the previous behaviour.
- For own-walk items, the last-price KPI hint reads "BOM × آخرین قیمت خرید اجزا", and the details hint explains «بهای BOM روز».

### Tests
- `dotnet test` with the scratch OutDir: 305 total, 304 passed. The one failure is the expected `Nav_KardexHiddenForWarehouse`.
- The new tests cover:
  - opening from the imported fee;
  - production at the day's BOM cost, with ingredient averages that change between days;
  - outflow at the average;
  - a parent using the child's walk;
  - last-price unchanged;
  - the DetailJson tree;
  - a nested stocked semi;
  - the fallbacks: no item, no movements up to the base date, unreadable transactions, stock list unavailable;
  - first stocktake without a fee;
  - a partial BOM cost marked incomplete;
  - ERP mode unchanged, with no transaction reads;
  - pure `Walk` with `InflowCost`, compared against the raw walk;
  - `AppDayAverages` with out-of-order postings;
  - kardex for a stocked semi and for a non-stocked semi.
- The template including the semi is covered by the updated `OpeningBalanceTests`.

### ERP check
- **Not performed.**
  - The only ERP proxy in the app, `api/dev/erp`, needs an Admin login.
  - The ERP credentials are stored encrypted in the app database.
  - I did not log in. The movement purposes of 2019011 and 2003002 are therefore unconfirmed.
- Rule 2 treats «تولید» and «انتقال» the same, so the feature is not blocked.
- To check later, open «کاردکس قیمت کالا» for those items and look at the «شرح» column.

### Deviations / open issues
- **Two existing tests changed** because rule 6 contradicts them:
  - `OpeningBalanceTests.Template_ListsRawPfasStartingWithStocktake_WithoutImportedFee` now also expects `S-201`.
  - `List_PfaPricedByBom_ShowsNoEffect_ErpSourceShowsErp` was renamed to `List_BomPfa_FeeUsed_ErpSourceShowsErp` and now expects `Used`.
  - All other existing tests pass unchanged.
- **Pricing run with the stock list unavailable:** BOM items use the roll-up, with a run warning. Per-item id lookups are avoided to respect the performance boundary. The kardex falls back to per-item lookups, but only for a single item's tree.
- **Non-monotonic ERP posting order:** the per-day lookup is an approximation, as described above.
- **Kardex picker:** stock-only BOM items that are not in the last snapshot are still labelled «ماده اولیه» until opened. The UI relabels them and adds the chip after the first load.
- **Not verified in the browser:** the dev server needs a login and its bin holds the old build.
- No DB migration. No snapshots saved. No writes to the ERP.
