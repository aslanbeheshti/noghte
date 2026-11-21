---
title: 'NS Shemroon — rename «بهای تمام‌شده HIFO» to «محاسبات بهای تمام‌شده» and add a card landing page for its tabs'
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

User request, 2026-11-21, with screenshots of the current HIFO page and a reference card grid:
1. Rename the module to «محاسبات بهای تمام‌شده».
2. Make the first page a menu of cards, one card per tab heading. Clicking a card opens that tab's page. Every tab page shows the tab bar, so the user can move between tabs.

**Approach.**
- **Visible label only.** The sidebar item, the page title and the browser title become «محاسبات بهای تمام‌شده». Keep the view id `hifo`, the hash/URL, the file names, the element ids and the API routes unchanged (the no-breaking-renames rule).
- **Landing view.** Opening the module (sidebar click or `#hifo` with no tab) shows a card grid in the app's own theme, one card per existing tab, in the current tab order:
  - قیمت مواد اولیه
  - بهای تمام‌شده محصولات
  - اجراهای ذخیره‌شده
  - فودکاست ٪ (سپیدز)
  - برند و منو
  - فودکاست ٪ — مدل دوم
  - فودکاست به تفکیک کانال

  Each card has an icon, the title, a one-line Persian description of what the tab does, and an arrow.
  - The layout is inspired by the reference: a responsive 2–3 column grid, one column at phone width.
  - It uses the app's existing light card style, not the dark reference colours.
- **Opening a card.** It shows that tab exactly as today: the existing date/calc controls and the tab bar `#hf-tabs`.
  - The tab bar gets a first item «همه‌ی بخش‌ها» (a back to the cards).
  - Moving between tabs works as today.
- **Deep links.** If the app already supports a tab deep-link, keep it. Otherwise add `#hifo/<tab>` so refresh and back stay on the tab. A plain `#hifo` opens the landing view.
- **Role visibility.** Cards follow the same role rules as their tabs; a card is hidden when its tab is hidden for the role.

## Boundaries & Constraints

- UI only: `wwwroot/pricing/index.html` (`#v-hifo`, `#hf-tabs`, sidebar item), `wwwroot/pricing/js/hifo.js` (`setTab`) and `app.js` (nav/title), plus CSS in `css/app.css`.
- No server, API, DB or route change. No renames of ids or files.
- The calc box (`تاریخ مبنا`/«محاسبه», KPIs) belongs to the raw/products tabs. It must not show on the landing view. On other tabs keep today's behaviour.
- Persian, RTL; works at phone width, light and dark.
- Existing UI tests that assert the old label text must be updated to the new label (presence checks only).

## I/O & Edge-Case Matrix

| Scenario | Expected |
|---|---|
| Sidebar click on «محاسبات بهای تمام‌شده» | Card grid with 7 cards |
| Click «فودکاست به تفکیک کانال» card | That tab opens, tab bar visible, the same tab state as before |
| Click «همه‌ی بخش‌ها» in the tab bar | Back to the cards |
| Refresh on a tab | Stays on that tab |
| Viewer role | Only cards for tabs the Viewer can see |
| Phone width | One-column cards, no horizontal scroll |

</frozen-after-approval>

## Implementation Notes

- Look at how `hifo.js` opens tabs (`setTab`, `#hf-tabs`, the `#hf-p-*` panels) and how `app.js` `show()` routes `#hifo`. Look at existing card styles (dashboard tiles) for the look.
- Copy this plan to `docs/plans/` and add a README row. Add a short DEPLOY.md note (UI only).

## Verification

- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild102\'`: all pass, 1 known skip.
- `node --check` on the edited JS files.
