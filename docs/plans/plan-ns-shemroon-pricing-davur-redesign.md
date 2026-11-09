---
title: 'NS Shemroon Pricing App — Davur-style redesign + dashboard'
type: 'feature'
ticket: ''
created: '2026-10-05'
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

**Problem:** The user wants the UI more modern, visual, polished and animated. They supplied a reference, the "Davur – Restaurant Admin Dashboard" template, and want it to look exactly like that, colours included. This replaces the current white/pink/black theme.

**Approach:** Restyle every page of `NSShemroonPricingApp/wwwroot` to the Davur look, in RTL Persian, and add a new chart dashboard as the first page. The reference's look:
- **Sidebar:** white, with a logo tile (rounded square with a purple gradient and a white icon) and outline icons. The active item has a light-purple background with purple text and icon. There is a promo/CTA card at the bottom.
- **Page:** light grey-lavender background (≈ `#F5F5FA`).
- **Top bar:** white, with a rounded search field, round icon buttons for notifications and messages with small count badges, and a user avatar and name.
- **Cards:** white, radius ≈ 16–20px, soft diffuse shadows, generous padding.
- **KPI cards:** a circular tinted icon, a big bold number, a muted label and a small trend indicator.
- **Primary colour:** a Davur purple and blue-violet (≈ `#5B4CF0` / `#6C5DD3`, with a gradient to ≈ `#8B7CF6`), plus a light purple tint for backgrounds.
- **Charts:** a purple area chart with a soft gradient fill and a blue line, and a donut with green, orange and purple segments. Pill tabs for Monthly / Weekly / Today.
- **Font:** clean rounded sans; use Vazirmatn as the Persian equivalent.

**Animations** (the human chose rich):
- count-up numbers;
- charts that draw in (stroke and area reveal, donut sweep);
- staggered fade-up of cards and rows;
- hover lift and shadow on cards;
- ripple on buttons;
- smooth page transitions between views;
- a shimmer skeleton;
- an animated sidebar indicator;
- subtle parallax and floating on decorative shapes on the dashboard and login.

All motion is disabled under `prefers-reduced-motion`.

**New «داشبورد» view**, the default first page for every role. It shows only the tiles the role may use:
- **KPI cards:** items priced in the latest snapshot; incomplete items; transfers pending invoicing this month; invoices this month (count and total).
- **Area chart:** daily total of branch invoices in the selected period, with Monthly / Weekly tabs.
- **Donut:** invoice total per branch this month.
- **Price trends:** a small sparkline list for the top items by invoice value, from the snapshots.
- **Recent lists:** latest invoices, and latest warnings (blocked transfers, incomplete prices).

## Boundaries & Constraints

**Always:**
- **Colours and tokens:** the Davur palette (purple and blue-violet) replaces the pink/black tokens. All colours are defined once as CSS custom properties. Semantic green, orange and red are used for status and charts. White text on the primary colour must pass AA; use a darker purple fill behind white text if needed.
- **Existing behaviour:** every existing view, element id that `app.js` uses, role-based nav, API call and print output keeps working. The business logic does not change.
- **Dashboard data:** one new read-only endpoint, `GET api/dashboard`, built only from the app's own DB (snapshots, invoices, branches). It makes no ERP calls on page load.
  - "Pending transfers" is shown only if it is available cheaply from already-loaded data; otherwise the tile links to the «حواله‌های انتقال» page.
  - Role-filtered: Viewer gets no invoice tiles; Warehouse gets no price tiles.
- **Charts:** hand-written, dependency-free SVG with tooltips on hover, keyboard focusable points and RTL-aware axes. There is no chart library.
- **Login page:** restyled to Davur (white card, purple gradient accents, floating soft shapes). It keeps the blurred brand-logo backdrop the human asked for earlier, recoloured to fit.
- **A5 invoice:** keeps its layout, fields and print rules; its accent colour becomes the Davur purple.
- **Responsive and accessible:** works down to 360px (sidebar becomes a drawer, charts resize). Focus rings use the primary colour, and AA contrast applies.

**Never:**
- No change to C# business logic, pricing, invoices, transfers or ERP access, beyond the new read-only dashboard endpoint.
- No new external runtime dependencies apart from the already-allowed Tabler icons CDN. No build step.
- No motion that blocks interaction or runs longer than ≈ 900ms per element.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| First load | Admin logs in | Dashboard: cards fade up staggered, numbers count up, charts draw in | — |
| Empty data | No snapshots or invoices | Dashboard shows empty-state cards with next-step links (import fees, run pricing) | — |
| Role | Viewer / Warehouse | Only allowed tiles and nav. The dashboard API omits forbidden data | 403 never shown on the dashboard |
| Reduced motion | OS setting on | No count-up, draw or parallax; content appears instantly | — |
| Chart hover | Hover or focus a point | Tooltip with Jalali date and the amount (currency setting) | — |
| Mobile 375px | — | Drawer nav, stacked cards, charts fit the width, no page-level horizontal scroll | — |
| All views | Each nav item | Davur styling; all existing actions work | No console errors |
| Print | Invoice A5 | Same layout in purple accents; other pages print normally | — |

## Decisions added during review (2026-10-06, human)

- **Internal pages:** re-lay out every existing view in Davur compositions, not tokens only. Each view gets a Davur page header band, a KPI row, the main content in Davur cards, and a chart card where it is meaningful. Existing ids, actions, API calls and behaviour are kept.
- **Colour:** purple text and links also use exactly #5B4CF0. Only the hover/pressed state of buttons uses a darker purple.
- **Pending-transfers KPI:** filled asynchronously after the dashboard renders, from a lightweight server endpoint that reads the ERP with a short server-side cache (a few minutes). The dashboard itself still opens instantly from the DB.

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `wwwroot/css/app.css`: token-based design system from the previous redesign (`--pink*`, `--black`, and so on). Replace the tokens and component styles. Keep the class names that `app.js` and `ui.js` toggle (`on`, `open`, `print-inv`, `inv`, badge and tag classes, `.c-last`/`.c-avg`).
- `wwwroot/index.html`: the shell (sidebar, topbar, views `v-*`, nav `data-roles`). Add a `v-dashboard` view and nav item as the first item for all roles.
- `wwwroot/js/ui.js`: dialog, toast, skeleton, empty state, KPI tiles, chips and the drawer. Add the count-up, reveal (IntersectionObserver), ripple, view transition and SVG chart helpers (area or line, donut, sparkline).
- `wwwroot/js/app.js`: `show()` view switching and `applyRole`. Add `loadDashboard()`.
- `wwwroot/login.html` and `wwwroot/img/brands.png`: the existing login page and logos.
- `Controllers/` + `Application/`: add `DashboardController` with `[RoleAuthorize(Admin, Finance, Warehouse, Viewer)]`. It aggregates `PriceSnapshots`/`PriceSnapshotItems`, `Invoices`/`InvoiceLines` (Status Active) and `Branches`, with Tehran dates and `TehranTime`.
- `Tests/PricingEngineTests/`: add dashboard aggregation tests on SQLite, following the existing SQLite pattern.

## Tasks & Acceptance

**Execution:**
- [ ] `Controllers/DashboardController.cs` and `Application/Services/DashboardService.cs` -- role-filtered aggregates for the KPIs, the daily invoice series (month and week), per-branch totals, top-item price sparklines from the snapshots, recent invoices and recent warnings.
- [ ] `wwwroot/css/app.css` -- the Davur design system and the animations.
- [ ] `wwwroot/js/ui.js` -- the motion helpers and the SVG chart helpers.
- [ ] `wwwroot/index.html` and `js/app.js` -- the restyled shell (white sidebar with logo tile and CTA card, topbar with search, icon buttons and avatar), the dashboard view, and every view moved to Davur cards.
- [ ] `wwwroot/login.html` -- the Davur login page.
- [ ] Tests -- dashboard aggregates and role filtering.
- [ ] Manual browser verification with screenshots: dashboard, every view, 375px, reduced motion, print.

**Acceptance Criteria:**
- Given an Admin with saved snapshots and invoices, when the app opens, then the dashboard shows animated KPI cards, an area chart, a donut and lists matching the DB totals.
- Given each existing view, when it is opened, then it is styled like the Davur reference and all its actions still work.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all pass

**Manual checks:**
- Preview on 5274 (real ERP connected). Read-only checks only; do not save snapshots or issue invoices. The dashboard will be mostly empty until real data exists, so verify the charts with temporary in-browser fake data only (no DB writes).

## Review Triage Log

### Pass 1 (2026-10-06). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Counts: high 0, medium 7, low 18, plus 5 gaps (4 patch, 1 defer). Intent-alignment divergences (a) token-only internal pages, (b) #4A3BD9 text and (c) the empty pending KPI were taken to the human. Their decisions are recorded above, routed as human-renegotiated intent with no revert.

| # | Finding | Verdict | Route |
|---|---|---|---|
| 1 | Viewer trend ranking uses invoice values (leaks sales ranking) | medium | patch: Viewer ranks by price |
| 2 | Printed void stamp is now brand purple; a cancelled invoice no longer stands out | medium | patch: danger red |
| 3 | Bell badge counts the capped list (8) and contradicts the KPI | medium | patch: true totals |
| 4 | Every table re-render replays the staggered row fade-in | medium | patch: first load only |
| 5 | Glass buttons and promo text sit on the light gradient end (≈3:1) | medium | patch |
| 6 | Warnings: incomplete items crowd out invoice warnings; drift and price both on one invoice; empty strings | medium | patch |
| 7 | 90 days of invoice lines summed in memory on every login | low | patch: aggregate in SQL |
| 8 | ChangePct mixes the avg and last bases; first-point nulls | low | patch |
| 9 | Month-total trend inflated by future-dated sends | low | patch |
| 10 | Envelope badge vs list mismatch (status, branch, date field) | low | patch |
| 11 | Computed fields never shown (cancelled, previous MTD) | low | patch: show or drop |
| 12 | Hard-coded hex colours; chart colours not read from CSS vars | low | patch |
| 13 | Tooltip announced twice; no Home/End keys | low | patch |
| 14 | Donut with all-zero totals; sparkline null gaps | low | patch |
| 15 | Search Enter uses stale matches; bell scroll before load; history range for warning items; stale badges on error | low | patch |
| 16 | `RUN ={` whitespace churn; DashboardService has no interface; public settable clock | low | patch |
| 17 | Trend fill when the top PfaIds are missing from snapshots | low | patch |
| 18 | Gaps: dashboard role theory, price fallback, warnings cap and order, prevToDate clamping and the first day of the month | gap | patch |
| 19 | Gap: branch rename source in ByBranch | gap | defer |

- Pass 1 outcome: all patches, the 3 human decisions, and 3 extra human requests (monitor login art, #5B4CF0, user guide with flow diagram, automatic ERP connection check plus warm-up) applied.
  - Orchestrator full test run (scratch OutDir because the dev server locks bin): 247 of 248 pass. `Nav_KardexHiddenForWarehouse` fails only because it locates the csproj by walking up from the build output, which a scratch OutDir breaks. The markup it asserts is present.
  - The real ERP was unreachable during verification (timeouts), so the ERP-connected states of the chip, transfers summary and warm-up are unverified against the live ERP.
  - Screenshots: `scratchpad/shots2/`.
