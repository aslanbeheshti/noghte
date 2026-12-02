---
title: 'Channel food cost drivers dashboard'
type: 'feature'
created: '2026-11-29'
status: 'built'
baseline_revision: '09b3f7d84b3dd6f7fff8b9b4ee30ddae8e8d101c'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: [intent, implementation, edge-cases, regression]
review_loop_iteration: 1
context: []
---

<frozen-after-approval reason="attribution based on historical BOM norms">

## Intent
Add an Admin/Finance dashboard under Dashboards. Use the existing channel food cost calculation to compare two periods, filtered by branch and channel, showing sales, COGS, margin, food cost, trends and the contribution of ingredient recipe norm changes. Recipe norm is the standard ingredient quantity per unit of the sold item, after unit conversion and BOM yields.

## Boundaries
Use the same selected model for both periods. Model 1 uses saved HIFO. Model 2 uses sale-day recipes at a shared evaluation date, using the exact saved HIFO run for that date. Persist model 1 ingredient metadata in existing DetailJson at calculation time, with no schema migration or recalculation of historical data. Existing older snapshots continue to show financial summaries and clearly report unavailable attribution. Do not attribute missing recipes or cost changes to norm. Do not use actual waste or production metrics absent from this data. The consumption effect is estimated from recipe norms and quantities sold. Admin/Finance matches existing channel report authorization.

## Acceptance criteria
- Two periods compare the existing channel report metrics and reveal a quantified norm and rate effect for comparable recipe/date/channel combinations.
- Use both periods of the same dish/channel as a comparison, exclude cohorts lacking fully comparable recipe details and disclose coverage.
- Norm effect uses reference rates with current-period quantities sold. Rate effect uses current recipe norms. An added ingredient uses its current rate as reference. Changes in mix, revenue and uncovered rows stay in a separately labelled residual. Reconcile observed delta in percentage points.
- The chart and tables allow the reader to identify material contributors, with positive and negative movements. Support sampling a reasonable date range (max 93 days per period).

</frozen-after-approval>

## Code Map and tasks
- PricingModels/PricingEngine record compact channel-aware ingredient traces for HIFO BOM products in CostNode.DetailJson, normalizing quantities by root and nested BOM yield factors. Package rows apply the exact existing GroupLines masks and packaging rules.
- ChannelFoodCostService supplies optional covered daily fact observations while preserving existing results. Add analysis endpoint and service using model 1 coverage and snapshot IDs. Add calculation tests for ending/rate changes and channel masks. Route in EndpointTableTests.
- pricing/index.html, pricing/js/app.js, a scoped script and stylesheet provide the dashboard menu, front-end, and previews.

## Implementation Notes

- The overview includes the explicitly reported channel coverage and switches to the separate no-channel totals when requested. The daily trend uses the same selected cohorts and coverage rules. The comparable coverage ratio uses covered net sales as its denominator.
- A dish's ingredient norm is the sold-quantity-weighted standard quantity per sold unit. Rate is the cost per standard unit. Both periods use the recipe snapshot selected for each day by the channel food cost report. The dashboard labels packaging contributions and identifies leading food and packaging items.
- The filters default to the latest elapsed days of a Jalali month and a preceding comparison period of equal length. The dashboard permits independently editing both date ranges.
- The dashboard accepts optional brand and menu filters for both periods. Each sale uses the dish's menu assignment effective on the sale date. The menu picker follows the selected brand and otherwise groups menus by brand. All configured brands and menus are listed, including inactive entries marked as such. Both periods, the trend, and ingredient attribution use the same submitted filters.
- Branch, sales channel, brand and menu support checkbox selections. Repeated query parameters express subsets, with union within each dimension and intersection across dimensions. A combined channel key stays a single option. Selecting «بدون کانال» includes those sales alongside the other selected channels. Existing singular parameters and the unfiltered totals retain their behavior.
- A model selector defaults to model 1. For model 2 the dashboard resolves both cached results for the selected dates and branches, and can start missing periods through the existing Model 2 background runs. The existing engine keeps each sale day's ingredient trace in memory for the analysis, applying the same completeness and cost reconciliation checks. No new routes or schema changes.
- All dashboard widgets appear on one responsive grid. The layout editor supports dragging on desktop and selecting each widget's position and width. Saving stores only the order and widths in browser local storage scoped to the signed-in username. Cancel restores the last saved layout and reset loads the default layout for review before saving.

## Review Triage Log

The dashboard's controls and motion were adapted from these 21st.dev component patterns in the project's existing HTML, CSS, JavaScript and chart renderer.

| Dashboard area | Component references |
| --- | --- |
| KPI values and headline card | [Number Ticker](https://21st.dev/@dillionverma/components/number-ticker), [Animated Border](https://21st.dev/@kevingirelli/components/animated-border), [Radial Progress](https://dev.21st.dev/@infiniterraetincelle/components/radial-progress) |
| Filters, primary actions and loading | [Multiple Selector](https://21st.dev/@hsuanyi-chou/components/multiple-selector), [Shimmer Button](https://news.21st.dev/@chamaac/components/shimmer-button), [Skeleton Loader](https://preview.21st.dev/@animbits/components/loaders-skeleton) |
| Trends and breakdowns | [Dark Area Chart](https://mcp.21st.dev/@SubframeApp/components/area-chart/dark-chart), [Donut Chart](https://preview.21st.dev/@paceui/components/tanstack-charts-donut-chart), [Progress Bar](https://21st.dev/@alwkala/components/progress) |
| Channel and ingredient tables, method details | [Data Table](https://mcp.21st.dev/@wensity/components/data-table), [Accordion](https://mcp.21st.dev/@originui/components/accordion) |
| Personalized layout editor | [Sortable](https://21st.dev/@diceui/components/sortable) |

The supplied light dashboard reference uses a lavender frame, blue-gray canvas, charcoal header, near-white panels and restrained purple/orange accents. Its first two rows combine colored highlights, three-column metrics and a column chart spanning both rows. The lower grid uses three equal-width panels per row. The food cost dashboard reflects this visual order in RTL and uses Vazirmatn with Arial as a Latin fallback. Grouped columns compare channel food cost, concentric rings show the headline percentage, the donut shows the sales split, daily series use line charts, and orange markers identify effects on the change bridge. The PC1 waterfall and ingredient table retain their business-specific detail. The reference arrangement is the reset/default layout, with individually saved layouts still restored.

- Intent confirmed that the decomposition reconciles in percentage points and covers recipe norms, purchase rates and the residual. The existing report defines the financial totals, including packaging.
- Implementation review checked that snapshots retain the existing channel masks and normalize ingredient units through nested recipe yields. The saved trace must reconcile to each channel's unit costs before attribution.
- Edge-case review tightened handling of missing conversions, legacy snapshots and repeating fractional quantities. Browser preview caught clipping in the channel table and cramped cards when icons fail to load. Both layouts were corrected.
- Regression review checked the HIFO-off JSON contract, previous channel calculations, route roles, and that the dashboard only reads existing sale and cost records.

## Verification
- Automated coverage includes the allocation math, added ingredients, upstream rate-only changes, nested conversion and yield factors, channel-specific packaging, previous snapshots and authorization.
- The full solution run passed 1,736 tests with one known skip. JavaScript and both inline scripts parsed successfully.
- Local SQL preview matched the existing report's sales and cost totals for a sample with four channels and daily trends. That date sample consists of older cost runs and correctly reports unavailable ingredient attribution. Browser fixtures exercised the ingredient drill-down, filters, responsive layout and Admin/Finance/Viewer access.
- The brand and menu update passed 1,737 solution tests with one known skip. An endpoint test checks a dish that moved across brands between the two periods, the full catalog and invalid combinations. Browser fixtures check brand-dependent options, filter submission and responsive layout. The local SQL preview matched the existing channel report for a selected brand and menu.
- The checkbox update passed 1,738 solution tests with one known skip. The endpoint test covers multiple selections in each dimension, duplicate keys and combining mapped and unmapped channels. Browser checks cover multiple selections, narrowing menus, resetting to all, and desktop/mobile alignment.
- Model selection passed 1,739 solution tests and one known skip on rerun. The test suite verifies model 2 cache validation, sale-day ingredient traces from the pricing engine, and norm attribution at evaluation-date rates. Browser fixtures exercise calculation and display with two branches. Local SQL preview verified model 1 and the model 2 cache-miss response with an existing evaluation-date run.
- The unified layout passed 1,739 solution tests with one known skip. Browser checks cover the single view, desktop drag, mobile position selection, width changes, save and reload, separate settings for two usernames, cancellation, reset, and corrupted local storage.
- Browser checks for the component refresh cover localized ticker values, the radial indicator, gradient area series, searchable checkboxes, animated reorder and reduced motion. The full solution passed 1,739 tests with one known skip.
- The light reference layout passed 1,739 solution tests with one known skip. Browser checks verified grouped channel columns, the two-row chart placement, responsive stacking, keyboard-independent layout controls, saved-layout recovery and reduced motion.
