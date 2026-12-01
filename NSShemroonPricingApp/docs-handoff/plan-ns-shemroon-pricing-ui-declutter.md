---
title: 'NS Shemroon pricing panel — declutter UI (collapsible sidebar, hints behind «؟», customizable dashboard)'
type: 'feature'
ticket: ''
baseline_revision: '9514a5c95b97db286d5975d0777fd1c269400e91'
created: '2026-11-09'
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

**Problem:** The «پنل مرکزی» UI is cluttered.
- The sidebar shows 14 items in 5 always-open groups.
- The pages carry about 70 paragraphs of hints and descriptions, around 10,000 characters. Settings has 21 (about 2,960 characters), HIFO 10 (about 1,970), staff meals about 910, openings about 770.
- The dashboard shows KPI tiles plus 7 large cards at once.

**Approach:** Three UI-only changes, approved by the user on 2026-11-09. Amended by the user on 2026-11-09: «فاکتور دستی» moves to «فاکتور شعب».

1. **Sidebar**
   - Nav groups become **collapsible**, and each user's open/closed state is remembered.
   - Regrouped:
     - **قیمت‌ها:** قیمت‌گذاری روز, HIFO
     - **فاکتور شعب:** حواله و فاکتور, غذای پرسنلی, فاکتور دستی, فاکتورهای صادرشده
     - **گزارش‌ها:** سابقه قیمت, کاردکس, مقایسه فروش
     - **داده‌های پایه و تنظیمات** (collapsed by default): فی انبارگردانی, قیمت دستی, تنظیمات, کاربران
     - داشبورد stays on top.
   - A button collapses the sidebar to **icons only** (tooltips on hover), and the choice is remembered.
2. **Hints**
   - Each hint or description paragraph collapses behind a «؟» toggle next to its card title. At most a one-line summary stays visible.
   - Hints are collapsed by default. A global «نمایش همه‌ی راهنماها» switch shows them all, and its state is remembered.
   - **No hint text is deleted.**
3. **Dashboard**
   - By default only these are visible: the KPI tiles, «روند فاکتورهای شعب», «فروش شعب در برابر مواد ارسالی از مرکز», «بهای تمام‌شده و فودکاست».
   - A «سفارشی‌سازی داشبورد» panel lets each user show or hide each card and reorder them.
   - Each card can be collapsed to its title.
   - Preferences are saved per user, in localStorage keyed by username.

## Boundaries & Constraints

**Always:**
- **UI only:** no backend, DB, endpoint, route, view id or file renames (memory feedback-no-breaking-renames). Every page and feature stays reachable.
- **Role rules unchanged:** role-based visibility (`applyRole`/`data-*` gates, Warehouse/Viewer hiding) still decides; the new grouping never shows an item a role couldn't see.
- **Hidden cards:** a hidden dashboard card does not fetch its data until shown.
- **Accessibility:** RTL; keyboard and screen-reader accessible (`button`, `aria-expanded`, `aria-controls`); works at phone width, where the existing mobile drawer behaviour is kept.
- **Storage:** all localStorage access in try/catch with defaults when unavailable; keys namespaced (`ui.nav.*`, `ui.hints`, `ui.dash.<username>`).
- **Persian UI.**

**Never:**
- Deleting hint text, menu items or dashboard cards.
- Changing the branch module.
- Changing data, calculations or APIs.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| First visit | No saved prefs | New grouping; «داده‌های پایه و تنظیمات» collapsed; hints collapsed; dashboard shows the 4 default sections | — |
| Group toggle | Click a group header | Opens/closes with `aria-expanded`; remembered after reload | — |
| Active page in collapsed group | Current view's item is in a collapsed group | That group auto-opens, so the active item is visible | — |
| Icon-only sidebar | Toggle compact | Icons only with tooltips; content area wider; remembered | — |
| Hint toggle | Click «؟» | That hint expands/collapses; the global switch shows all | — |
| Dashboard customize | Hide «سهم شعب», show «آخرین هشدارها», move it up | Layout follows; persisted per user; a hidden card makes no API call | — |
| Two users, same browser | admin vs finance | Each gets their own dashboard prefs | — |
| Role hiding | Warehouse/Viewer | Items and cards they lacked stay hidden, whatever the prefs | — |
| Storage blocked | localStorage throws | Defaults apply, no errors | — |
| Phone width | 375px | The drawer menu still works; groups collapsible; no horizontal scroll | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `wwwroot/pricing/index.html`:
  - Sidebar `.nav-group` blocks at :25-57; items are `[data-v]` buttons/links; one hidden group at :55 (guide).
  - Views are `section#v-*`; the dashboard is `#v-dashboard` at :97 (`#d-hero`, `#d-kpis`, `#d-body`, `#d-sales` :111-150, `#d-cost`).
  - Hints use `p.hint`, `p.sub`, `.note`.
- `wwwroot/pricing/js/app.js` (~4,100 lines):
  - View routing and nav activation (search for `data-v` handlers / `show(`).
  - `applyRole`.
  - Dashboard loaders: `loadDash`, `loadDashCost`, `dsChart`, and the sales card.
  - Top search `#top-q`.
- `wwwroot/pricing/js/hifo.js`: HIFO hints and tabs.
- `wwwroot/pricing/css/app.css`, `wwwroot/shared/css/davur.css`, `wwwroot/shared/js/shell.js`: shared shell and sidebar styles. Check whether the pricing sidebar uses shell.js; the branch module uses shell.js, so **any shared change must not alter the branch module**. Prefer pricing-only CSS and JS, scoped under the pricing body or root.
- `Tests/PricingEngineTests/` has a few front-end text-check tests (grep for `index.html` / `app.js` in tests). Keep them passing; update an assertion only if it checks markup that legitimately moved, never weaken it.

## Tasks & Acceptance

**Execution:**
- [x] `wwwroot/pricing/index.html` + `css/app.css` + `js/app.js`: **Sidebar**
  - Regroup the existing `[data-v]` items with the same ids and handlers.
  - Make the group headers collapsible (button, `aria-expanded`); persist the state.
  - Auto-open the active item's group.
  - Add an icon-only compact toggle with tooltips; persist it.
- [x] `index.html` + `app.js` + `hifo.js` + CSS: **Hints**
  - Add a generic enhancer that wraps each hint/description paragraph in a collapsible block with a «؟» toggle on its card header. Keep the first sentence as an inline summary only if it is ≤ 90 chars, otherwise none.
  - Add the global «نمایش همه‌ی راهنماها» switch in the top bar (or user menu); persist it.
  - Make it work for hints rendered later by JS: run it after view render, or use a MutationObserver scoped to `main`.
- [x] `index.html` + `app.js` + CSS: **Dashboard**
  - Give each card a stable key.
  - Use the default visible set above.
  - Add the «سفارشی‌سازی داشبورد» panel: a checkbox per card plus up/down buttons, and «بازگشت به پیش‌فرض».
  - Add a collapse button on each card.
  - Persist per username.
  - Skip data loading for hidden cards, and load on show.
- [x] Tests: add a small C# text-check test asserting the new structural hooks exist, following the pattern of existing front-end checks, and that all original `data-v` ids are still present. Run `node --check` on the edited JS.

**Acceptance Criteria:**
- Given a fresh browser, when the admin opens «پنل مرکزی», then the sidebar shows the 4 groups with «داده‌های پایه و تنظیمات» collapsed, no hint paragraph is expanded, and the dashboard shows exactly the 4 default sections.
- Given every original menu item, when searched via the sidebar or the top search, then each is still reachable and opens the same view.

## Implementation Notes

- Group headers are `button.nav-label.nav-gh` inside #nav, so every nav selector in app.js is now `#nav button[data-v]`; header click stops propagation so the mobile drawer (shared ui.js) stays open.
- Compact mode shows all items (headers hidden, groups separated by a line); applied in <head> to avoid a flash; only at >860px.
- Hints: `p.hint/p.sub/p.note` in main .content; ≤90 chars stay visible as-is; longer ones get a hidden body plus first-sentence summary (if ≤90). One «؟» per card heading (nearest preceding h2/h3), inline «؟» when no heading. Skipped: .ph-text (already hidden), drawers/dialogs/print, `data-nohint` (#mp-sel), and id'd paragraphs empty at load (runtime status/data notes such as #ds-hint, #s-passnote).
- Dashboard: all cards are direct children of #d-body with data-dk (kpis, range, invtrend, share, prices, recent, warn, sales, cost); dkLayout reorders DOM; hidden sales/cost return before fetch; /api/dashboard is still always fetched (KPIs + badges). Bell temporarily shows «آخرین هشدارها» even if hidden.
- shared/js/shell.js PRICING_NAV (users.html) left unchanged to keep shared files untouched.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-09)

**Verdict counts:** high 0, medium 6, low 12, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Sidebar/hint state stored per browser, not per user | medium | patch | Global keys; key by username |
| 2 | Runtime-filled or rewritten hints never collapse or keep a stale summary (#dc-hint on a default card) | medium | patch | The observer ignores text changes; acceptance says no hint is expanded |
| 3 | Header stopPropagation blocks document handlers; shared ui.js treats headers as page buttons | medium | patch | Minimal guarded ui.js exclusion of `.nav-gh` |
| 4 | Bell reveal leaks into saved prefs; temp flag persists; checkbox wrong | medium | patch | Purely temporary |
| 5 | Empty-group hiding (davur :91) broken | medium | patch | Hide groups whose items are all hidden |
| 6 | Lazy-load test asserts pass when the guard is missing | medium | patch | Verification-gap lens, pre-verified |
| 7 | hxApply quadratic | low | patch | Once per batch |
| 8 | aria-controls growth / orphaned «؟» | low | patch | Prune |
| 9 | Hidden generated cards still render charts | low | patch | Render on show |
| 10 | Grid holes; dead CSS; :has() list fragility | low | patch | dense + span; cleanup |
| 11 | Dashboard entrance stagger lost | low | patch | Pricing-scoped |
| 12 | Search by old group names lost | low | patch | Aliases |
| 13 | Compact resize fires before the transition | low | patch | transitionend |
| 14 | No-op selector test; narrow hint floor | low | patch | Tests |
| 15 | Warehouse's «فاکتور دستی» now in the collapsed base group | low | reject | User-approved grouping (frozen); the active page auto-opens its group and state is remembered; noted to the user |
| 16 | Short hints (≤90 chars) stay visible | low | reject | "At most a one-line summary stays visible" — a ≤90-char hint is that line |
| 17 | Range filter / decorative scene visible by default | low | reject | Supporting chrome of the default «روند فاکتورهای شعب» card |
| 18 | KPI tiles not collapsible | low | reject | No title to collapse to; they can be hidden in the customize panel |
| 19 | JS behaviour not executed by tests | low | defer | No JS harness; manual browser verification |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild61\'` -- expected: all pass, 1 known skip (the flaky `HifoModel2Tests.Start_SameKeyReusesRunningJob...` may need one rerun)
- `node --check` on every edited JS file -- expected: clean

**Manual checks:**
- Preview `ns-shemroon-pricing` as admin at desktop and 375px:
  - sidebar groups, compact mode and persistence after reload;
  - hint toggles on Settings, HIFO and staff meals;
  - dashboard customize, hide/show and order, with a hidden card making no network request.
- The branch module (`/branch/order.html`) looks unchanged.
