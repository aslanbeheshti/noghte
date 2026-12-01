---
title: 'NS Shemroon pricing — Last price falls back to the opening-balance fee when there is no purchase'
type: 'feature'
ticket: ''
created: '2026-10-31'
status: 'done'
baseline_revision: 'NO_VCS'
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

**Problem:** Items with no purchase invoice (e.g. «ادویه پودر جوز هندی» 1011019) have no «آخرین قیمت خرید», so they and their parents are incomplete in the Last method, even though an imported opening-balance fee («فی ابتدای دوره») exists.

**Approach:** In the App price source, when no approved purchase line exists on or before the base date, Last = the imported opening-balance fee of that PFA. The fee is already per base unit; the moving-average walk uses it with `QtyFactor`. The line gets the note «آخرین خرید ندارد؛ فی ابتدای دوره جایگزین شد».

This flows through:
- BOM rollups;
- HIFO's Last lane;
- model 2 via saved runs;
- invoices with method «last».

**Unchanged:**
- ERP source mode;
- Last-3 (purchases only);
- items that have a purchase.

User request, 2026-10-31: «در محاسبات اخرین قیمت خرید، اگر کالایی خرید در هیچ دوره ای نداشت، جایگزین اخرین خرید فی ابتدای دوره گذاشته شود».

</frozen-after-approval>

## Implementation Notes

This is oneshot because it is a ~10-line source change plus tests.

**Source changes:**
- `Application/Pricing/PricingEngine.PriceSources.cs`: `AppPriceSource.LastPrice` uses `_openingFees` when `LastOnOrBefore` is null and the fee is > 0.
- `Application/Pricing/PricingModels.cs`: new `PricingWarnings.LastFromOpeningFee`.

**Tests:**
- in `Tests/PricingEngineTests/OpeningBalanceTests.cs`;
- or a new `LastPriceOpeningFeeTests.cs`.

**Verification (2026-10-31):**
- Full suite: 976 passed, 1 known skip.
- Six existing tests were adjusted to keep their «no last price» intent (salt now has a post-base-date invoice and no opening fee). The HIFO test was renamed to the new expectation. Five new tests are in `LastPriceOpeningFeeTests.cs`.
- Live run for 1405/08/01 (not saved), against the real ERP read-only:
  - 1011019 Last = 29,500 with the note.
  - 2011002 Last = 9,542,604 (complete; it was incomplete at 6,995,214).
  - 2002001 is complete in both methods (water zero-cost).
  - 153 rows use the fallback.
  - Incomplete rows: Last 55, Avg 121.
