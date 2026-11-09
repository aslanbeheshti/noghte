---
title: 'NS Shemroon Pricing App — negative-stock moving-average rule'
type: 'bugfix'
ticket: ''
created: '2026-10-05'
status: 'done'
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

**Problem:** Both moving-average walks restart the average at the cost of the next inflow once stock reaches zero or below: `AppMovingAverage.Walk` (App mode) and `PricingEngine.RecomputeFromOpening` (ERP mode with an imported opening). The human rejected that rule on 2026-10-05. The average may only be re-based when a stocktake (انبارگردانی) document is posted.

**Approach:** Replace the restart rule with these decisions:
- **Between stocktakes:** an outflow is always valued at the current (last known) average, even when it drives Q below zero, so A follows Q × avg. An inflow then blends normally: A += cost, Q += qty. The average is A/Q when Q > 0; when Q ≤ 0, the last known average is kept for valuing outflows. The average never restarts on its own.
  - Example: avg 100, Q 5. Out 8 → Q −3, A −300. In 10 @ 140 → Q 7, A 1100, avg ≈ 157.14.
- **At a stocktake inflow or outflow:**
  - If Q ≤ 0 just before it: re-base, setting Q = Q + the stocktake qty. Value that stock at the latest approved purchase fee on or before that day, or, for the first stocktake, the imported opening fee. If there is no fee, use the last known average. The accumulated negative value is discarded.
  - If Q > 0: apply the stocktake qty at the current average (no re-base).
  - The first-stocktake opening-fee rule from the in-app plan still applies to the system's initial stocktake.
- **Human fact (2026-10-05):** the ERP never lets the central warehouse go negative. A computed Q < 0 therefore means the movement data is incomplete or misordered. Whenever the walk's Q drops below zero, add the warning «موجودی محاسبه‌شده منفی شد؛ گردش انبار ناقص است» and keep computing with the rules above.
- The result uses the same fallbacks and warnings as before. Add the warning «پایه‌گذاری دوباره در انبارگردانی (موجودی منفی بود)» when a re-base happens.

</frozen-after-approval>

## Implementation Notes

- 2026-10-05, implemented directly by the orchestrator (oneshot) in `Application/Pricing/AppMovingAverage.cs`.
  - **Outflows:** valued at the current average, or `lastAvg` when Q ≤ 0, and never restart. An outflow made before any known average is held in `unvaluedOut` and valued at the next inflow's cost.
  - **Stocktakes:** a stocktake re-bases only when Q ≤ 0 (first stocktake: opening fee; later ones: `LastFeeOnOrBefore`, else the current average). `StocktakeRebased` is added when Q < 0. A stocktake with Q > 0 is applied at the current average.
  - **Warnings:** `ComputedStockNegative` is added when Q drops below 0.
  - **Result with Q ≤ 0:** `lastAvg`, else `lastInCost`.
  - **ERP-mode recompute:** no longer exists, because the earlier in-app plan removed `RecomputeFromOpening`.
  - **Tests:** 3 new tests (the user's 157.14 example, negative-stock stocktake re-base, positive-stock stocktake at the current average), plus the warning added to the existing negative-stock test. 171 of 171 pass.
