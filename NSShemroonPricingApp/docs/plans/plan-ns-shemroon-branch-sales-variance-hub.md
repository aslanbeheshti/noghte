---
title: 'NS Shemroon branch — merge «محاسبات فروش» and «انحراف مصرف روزانه» into one module «محاسبات فروش و انحراف مصرف» with a step-flow landing'
type: 'feature'
ticket: ''
baseline_revision: '3395853b13c4ef0ca050b2a58a8721e710811783'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['self-check-live']
review_loop_iteration: 0
context: ['plan-ns-shemroon-cost-module-landing.md', 'plan-ns-shemroon-branch-consumption-variance.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** In the branch panel, «محاسبات فروش» and «انحراف مصرف روزانه» are two separate menu items. The user asked where the ERP sales issuance, built from the BOM and Sepidz sales, lives. They want the two merged into one module named **«محاسبات فروش و انحراف مصرف»**, with a first page like the central «محاسبات بهای تمام‌شده» landing: rounded step nodes joined by arrows, in order (2026-11-23).

**Approach.** This is a UI-only merge, additive. No existing page, URL, route or id is removed.

1. **Menu.** One branch nav item, «محاسبات فروش و انحراف مصرف», opens a new landing page `wwwroot/branch/sales-variance.html`.
   - The two old nav items are hidden.
   - The old URLs `saleschanges.html` and `variance.html` keep working.
   - The new item is highlighted on the landing page and on both old pages.
2. **Landing.** The same visual language as `#hf-home` in `pricing/index.html`: section titles, small rounded numbered nodes, dashed arrows, RTL, wraps at phone width. There are two sections plus an admin row.
   - **«فروش و مصرف مواد»:**
     - ۱ «فروش واقعی» opens the actual-sales tab, with Sepidz fetch or Excel.
     - ۲ «مصرف مواد (BOM)» opens the BOM consumption tab.
     - ۳ «کاردکس روزانه» opens the daily ledger tab.
   - **«حواله‌ی فروش و انحراف»** (the same order as the variance page steps):
     - ۴ «دریافت فروش و پیش‌نمایش حواله»
     - ۵ «ثبت حواله‌ی فروش در ERP»
     - ۶ «شمارش انبار» (the existing `count.html`)
     - ۷ «محاسبه‌ی انحراف»
     - ۸ «بستن روز»
     - Nodes ۴, ۵, ۷ and ۸ open `variance.html` scrolled to that step.
   - **SuperAdmin only:**
     - «همه‌ی شعب» opens the admin tab of `saleschanges.html`.
     - «جمع‌بندی انحراف مصرف شعب» opens `admin-variance.html`.
   - **Locked nodes.** For a branch user without «دسترسی انحراف مصرف», nodes ۴–۸ (except ۶) are shown locked with a short note to ask the admin, and they do not navigate. The page and the server permissions are unchanged.
3. **Back to steps.** `saleschanges.html` and `variance.html` get a small top link «همه‌ی مراحل», placed at the top like the HIFO tab bar, that returns to the landing page.
   - Both pages honour deep links: `saleschanges.html#sales|consumption|ledger|admin` opens that tab, and `variance.html#step-N` scrolls to step N.
   - The page title becomes «محاسبات فروش و انحراف مصرف — …». Display text only.

## Boundaries & Constraints

**Always**
- Additive only: new file, nav and display changes. No server, API or DB change; no ERP or Sepidz change.
- Keep every existing id, route and URL. The `#scKpis` tiles stay hidden.
- Persian, phone width, keyboard accessible (nodes are buttons or links with labels).
- Update UI text tests that pin the nav or titles meaningfully.

**Never**
- Removing `saleschanges.html` or `variance.html`, or changing their logic.
- Bypassing the variance access flag.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Nav | Any branch user | One item «محاسبات فروش و انحراف مصرف» → landing | — |
| Node 1–3 | Click | `saleschanges.html#…` opens that tab | — |
| Node 4,5,7,8 | User with access | `variance.html#step-N` scrolled to that step | — |
| Locked | Branch user without flag | Nodes 4–8 (except 6) locked with note | — |
| Admin row | SuperAdmin | «همه‌ی شعب» and «جمع‌بندی انحراف» shown | Hidden for branch users |
| Old URL | Bookmark to `variance.html` | Still works; nav highlights the new item | — |
| Back | «همه‌ی مراحل» on either page | Landing page | — |
| Phone | 375px | Nodes wrap, no horizontal scroll | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Nav:** `wwwroot/shared/js/shell.js`, the `BRANCH_NAV` «گزارش» group (`saleschanges` and `variance` items; the variance item has the `variance: true` flag logic around lines 70 and 162).
- **Landing look:** `wwwroot/pricing/index.html` `#hf-home` (around line 365) and its CSS in `wwwroot/pricing/css/app.css` (`.hf-home`, `.hf-flow`, `.hf-card`, `.hf-node`). Copy the styles into the new page or a branch CSS file; do not couple to the pricing CSS.
- **Pages:**
  - `wwwroot/branch/saleschanges.html`: `switchTab(name)` at around line 323, tab buttons at around line 101.
  - `wwwroot/branch/variance.html`: step sections, which need `id="step-N"` anchors (additive).
  - `wwwroot/branch/count.html`
  - `wwwroot/branch/admin-variance.html`
- **Session flags:** `S.get('canUseConsumptionVariance')` and `role`, as in `shell.js`.
- **Tests:** existing UI text tests that check the nav and these pages. Add a test for the new page.

## Tasks & Acceptance

**Execution**
- [x] New `sales-variance.html` landing with sections, nodes, arrows, locks, admin row.
- [x] Nav: one new item, old two hidden, active highlight on all three pages.
- [x] Deep links and the «همه‌ی مراحل» link on `saleschanges.html` and `variance.html`.
- [x] Tests.

**Acceptance Criteria**
- From the branch menu, one item opens the step page. Every node opens the right tab or step. Access locks follow the flag. The old URLs still work.

## Implementation Notes

Implemented 2026-11-23 on baseline `3395853` (uncommitted). UI only; no server, API, DB, ERP or Sepidz change. All edited files keep LF endings, as in HEAD.

**Files**
- `wwwroot/branch/sales-variance.html` (new): the landing page.
  - `page-head` with h1 «محاسبات فروش و انحراف مصرف». As on other branch pages, `branch.css` hides it visually and the topbar shows the title.
  - A `<nav id="svHome">` holds three `.sv-sec` sections. Nodes are `<a class="sv-card">` links with `data-svcard`, `data-href` and `href`.
  - The `.sv-*` CSS is copied from the pricing `.hf-*` rules: numbered rounded nodes, dashed animated arrows, a compact tooltip-free layout at 641–1199px, and a vertical pill list with down arrows at ≤640px. It respects reduced motion and does not link `pricing/css/app.css`.
  - Node targets:
    - ۱–۳ → `saleschanges.html#sales|consumption|ledger`.
    - ۴ → `variance.html#step-1` and ۵ → `#step-2`. The variance page's own step 2 holds both preview and post; ۴ lands on step 1 (fetch) and the preview button sits directly below it.
    - ۶ → `count.html`.
    - ۷ → `#step-4` and ۸ → `#step-5`.
    - Admin row (`#svAdmin`, hidden by default): «همه‌ی شعب» → `saleschanges.html#admin`, and «جمع‌بندی انحراف مصرف شعب» → `admin-variance.html`. This row has no arrows.
  - Locks: `applyAccess(role, flag)` sets `locked = role !== 'SuperAdmin' && flag !== true`. It reads `Session.get('canUseConsumptionVariance') === 'true'` first, then re-applies on the `shell:me` event.
    - A locked node loses its `href` and gets `role=link`, `tabindex=0`, `aria-disabled=true` and `aria-describedby=svLockNote`. It is greyed and shows a lock badge.
    - Click, Enter or Space on a locked node shows a toast and does not navigate. The note «…از ادمین کل بخواهید…» is shown above the flow.
- `wwwroot/shared/js/shell.js`:
  - New nav item `{ href: '/branch/sales-variance.html', key: 'sales-variance', id: 'navSalesVariance', also: ['saleschanges','variance'] }`, visible to all branch users.
  - The two old items stay in `BRANCH_NAV` with `legacy: true`. They render with `data-legacy="1" hidden`, and `navVariance` keeps its id.
  - The `refreshMe` variance-unhide selector now skips legacy items (`a[data-variance]:not([data-legacy])`).
  - `on` is true for the item's own key or a key in `also`, and never for legacy items.
  - `common.js` `highlightActiveNav()` runs synchronously after `Shell.mount` and matches by href only, so it would un-highlight the new item on the old pages. `mount` therefore queues a microtask, `syncNavAliases(opts.active)`, which re-applies the alias highlight after `initShell` returns.
  - `common.js` is not touched. `Shell.syncNavAliases` is exported.
- `wwwroot/branch/saleschanges.html`:
  - Adds an `a.sv-back#svBackLink` «همه‌ی مراحل» pill above the page head.
  - `<title>` and `document.title` are prefixed «محاسبات فروش و انحراف مصرف — ». The h1 is unchanged.
  - `applyTabHash()` runs on load and on `hashchange`. It calls `switchTab` for `sales|consumption|ledger`, and for `admin` only when `isAdmin`. Other hashes are ignored and the default tab stays.
  - No existing id or logic changed. `#scKpis` stays hidden.
- `wwwroot/branch/variance.html`:
  - The same back link and title prefix.
  - The five step panels get `id="step-1"` … `id="step-5"` and `tabindex="-1"`, added alongside the existing attributes, with `scroll-margin-top`.
  - `scrollToStep()` is called after `render()` in `load()` and on `hashchange`. It waits until `#steps` is visible, because a SuperAdmin must pick a facility first and a branch user without access gets a 403. It then scrolls once per hash, adds a `.cv-target` ring and focuses the panel.
  - The scroll is instant: in the preview, a smooth scroll was cut short by the later renders.
- `Tests/PricingEngineTests/SalesVarianceHubUiTests.cs` (new): five text tests.
  - The nav item, legacy items and alias highlight.
  - Node order, numbers, titles, targets and lock markers.
  - The lock logic and accessibility attributes.
  - On saleschanges: the back link, the tab-hash handler and the kept ids.
  - On variance: the back link, the step anchors in order and the scroll-after-load.

**Deviation / interpretation**
- `variance.html#step-N` uses the variance page's own step numbers (1–5), not the landing node numbers (4–8). The landing maps its nodes onto them (۴→1, ۵→2, ۷→4, ۸→5).
- The «همه‌ی مراحل» link is a standalone pill above the page head on both pages. It is not inside the `role=tablist` tab bar, which keeps the tablist semantics clean and looks the same on both pages.

**Verification**
- `node --check` passes for `shell.js` and for every inline script of the three pages.
- Full suite: 1617 passed, 1 known skip, 0 failed. Total 1618, including the 5 new tests.
- Checked in the running preview as SuperAdmin:
  - Landing at 1280px and 375px: no horizontal scroll, the nodes wrap vertically on the phone, and the admin row is visible.
  - Locked state, simulated with a `shell:me` event: 4 locked nodes, no `href`, the note shown and the admin row hidden.
  - `saleschanges.html#ledger` and `#admin` open the right tab, and the nav highlights «محاسبات فروش و انحراف مصرف».
  - `variance.html#step-2` and `#step-4` scroll and focus that step after a facility is chosen.

## Plan Change Log

## Review Triage Log

## Verification
