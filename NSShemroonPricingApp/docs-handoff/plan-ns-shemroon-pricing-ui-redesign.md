---
title: 'NS Shemroon Pricing App — UI/UX redesign (white / pink / black)'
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

**Problem:** The UI still uses the prototype's green and pink look. The user wants it to feel more professional and up to date, with a better experience and a white, pink and black colour theme.

**Approach:** Restyle every page of `NSShemroonPricingApp/wwwroot` to the mockup approved on 2026-10-05:
- a black sidebar with icons, where the active item is a solid pink pill;
- a white and very light grey content area;
- a breadcrumb and page title, with page actions top-left;
- KPI summary cards at the top of data pages;
- tables with a search box and filter chips;
- pink as the single primary-button colour, and a pink «ناقص» badge.

Add the shared UX pieces: an in-app confirm dialog, toasts, loading skeletons, helpful empty states, a sticky table header, a mobile hamburger menu, a split login page, and the A5 invoice restyled black and pink. This is visual and interaction work only.

## Boundaries & Constraints

**Always:**
- RTL, Persian copy, and the Vazirmatn font with Tahoma as the fallback.
- Light theme only; no dark mode.
- Colours are defined once as CSS custom properties: pink accent `#E91E63` (hover `#C2185B`, tint `#FCE4EC`, text-on-tint `#AD1457`), black `#111111` for the sidebar and primary text, white surfaces, page background `#FAFAFA`, hairline borders `#EEEEEE`.
- One pink primary button per view. Other buttons are outline or ghost.
- Every existing feature, element behaviour, role-based nav visibility, API call and print output keeps working. Business logic is unchanged.
- Native `confirm()`, `alert()` and `prompt()` are replaced by the in-app dialog. The three current uses keep the same decisions.
- Icons come from Tabler Icons (outline) via the jsDelivr or cdnjs CDN webfont, with a text fallback if they don't load. No other new external dependencies.
- Responsive down to 360px. Below 860px the sidebar becomes an off-canvas drawer behind a hamburger button.
- Accessible: visible focus ring (pink), labels on all inputs, `aria-label` on icon-only buttons, AA contrast.
- The A5 invoice keeps its layout, fields and print rules; only its colours change to black and pink.

**Never:**
- No changes to C# code, the API, the database, or the pricing and invoice logic.
- No front-end framework or build step. Stay with plain HTML, CSS and JS.
- No dark mode, gradients or decorative animation. Motion is limited to short functional transitions, respecting `prefers-reduced-motion`.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Role nav | Warehouse, Finance, Viewer or Admin logs in | Only their allowed nav items show (same as now) in the black sidebar | — |
| Confirm dialog | Re-save a snapshot, cancel an invoice, delete a row | The in-app dialog opens. Confirm proceeds; cancel or Esc aborts | Focus is trapped and returns to the trigger |
| Long run | Pricing run in progress | Progress bar and skeleton rows, with buttons disabled during the run | A failure shows a toast plus an inline message |
| Empty data | No rows, invoices or history | An empty state with a next-step hint | — |
| Mobile | Viewport 375px | The hamburger opens the drawer; tables scroll horizontally inside their card; no page-level horizontal scroll | — |
| Print | Print an invoice | A5 page in the black and pink style. Other pages print normally | — |
| Icons offline | Icon CDN blocked | Labels still readable and nothing breaks | — |

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\wwwroot\`.
- `index.html` (288 lines): views `v-pricing`, `v-openings`, `v-invoice`, `v-invoices`, `v-history`, `v-settings`, `v-users`. Nav buttons use `data-roles` and `data-v`. Keep every element `id` that `app.js` queries; only add wrappers and classes.
- `css/app.css` (202 lines): rewrite on design tokens. Keep the class names `app.js` toggles (`on`, `open`, `hidden`, `print-inv`, `inv`, the tag classes).
- `js/app.js` (770 lines): has 3 native confirm/alert/prompt calls. Add the `ui.confirm`, `ui.toast`, skeleton and empty-state helpers here or in a new `js/ui.js`. KPI cards are computed from data the page already has (run rows, invoice list, history rows); no new endpoints.
- `js/common.js`: the login/token helpers. Keep them.
- `login.html`: becomes the split layout (black brand panel, white form).

## Tasks & Acceptance

**Execution:**
- [x] `css/app.css` -- the token-based design system: layout, sidebar, cards, KPI tiles, tables, chips, badges, forms, buttons, dialog, toast, skeleton, empty state, responsive drawer, and the restyled print/A5.
- [x] `index.html` -- the new shell: sidebar with icons, brand, user/ERP footer, hamburger, breadcrumb and title bar; per-view KPI rows and toolbars; all existing ids kept.
- [x] `js/ui.js` (new) plus `js/app.js` -- dialog, toast, skeleton, empty-state and drawer helpers. Replace the native dialogs. Fill the KPIs from the existing data.
- [x] `login.html` -- the split login page.
- [x] Manual verification in the browser with screenshots: every view as Admin, nav as each role, 375px mobile, print preview, and the invoice A5.

**Acceptance Criteria:**
- Given the app opens as Admin, when each nav item is clicked, then every view renders in the new theme with no console errors, and all existing actions work (run, save, Excel, import, issue, cancel, settings, users).
- Given a 375px viewport, when the hamburger is pressed, then the drawer opens and the content has no horizontal page scroll.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors (static files only)
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all pass (unchanged)

**Manual checks:**
- Preview at `http://localhost:5274` with nightly disabled in the dev DB (it currently is). Do not save snapshots or issue invoices against the real ERP. UI flows that need data can use the already-saved dev snapshots and invoices.

## Review Triage Log

### Pass 1 (2026-10-05). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Counts: high 0, medium 4, low 14, false 0, plus 4 gaps (deferred: no JS test harness; the dialog cancel paths are verified by hand instead). No intent_gap or bad_plan.

Human request during review: the login page should show the three brand logos (شمرون بورانی، فرش باکس، شیکاگو گریل), slightly blurred, on a white background. The asset is prepared at `wwwroot/img/brands.png`. It is routed with the patches as a human-requested change.

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | White on `#E91E63` is ≈4.36:1, below AA, for buttons, the active nav pill and the 10px badge | medium | patch | Use a darker pink fill (#D81B60 or #C2185B) behind white text |
| 2 | Closed off-canvas sidebar stays in the tab order (<860px) | medium | patch | `transform` only. Add visibility:hidden or inert when closed |
| 3 | `UI.dialog` has no guard against double opening (fixed ids, two promises) on destructive actions | medium | patch | Return the already-open dialog's promise or ignore the second call |
| 4 | Global print rules; stale comment | medium | patch | Keep the rules, fix the comment. Hiding the sidebar and topbar on any print is fine |
| 5 | aria-busy is left on error paths | low | patch | Direct |
| 6 | Detail drawer is aria-modal without a focus trap or a labelled title | low | patch | Reuse the dialog trap; aria-labelledby the h1 |
| 7 | Empty nav groups rely only on `:has()` | low | patch | applyRole sets group.hidden |
| 8 | `h-type` chip has no data-go; possible double fetch on `l-status` | low | patch | Make chip behaviour consistent |
| 9 | Toast alert() fallback removed; double live-region announce | low | patch | Restore the fallback when `UI` is missing; keep one live region |
| 10 | Out-of-order invoice-list responses | low | patch | Sequence guard |
| 11 | «فاکتور جدید» clears lines without confirmation | low | patch | Confirm when there are lines |
| 12 | Cancel-reason prompt has no maxlength | low | patch | Match the server limit |
| 13 | Legacy colour vars in the drawer; `-0` percentage; orphaned labels on chipified selects | low | patch | Direct |
| 14 | Icon CDN without SRI | low | reject | The plan allows the CDN, and the text fallback exists |
| 15 | Primary actions not all in the top-left page actions | low | reject | Form-bound primaries (save invoice, run pricing) stay near their form, which is better UX |
| 16 | KPIs from loaded rows under truncation or filter | low | reject | The hint labels it |
| 17 | Gaps: dialog cancel and confirm contracts, chip refetch, table search | gap | defer | No JS harness. Manual verification by the orchestrator |

- Pass 1 outcome: all patches and the human login request were applied. Orchestrator manual checks: the cancel-invoice dialog dismissed with Esc sends no POST and the invoice stays Active. The login page shows blurred brand logos on white behind the card. The prior sessions' views load. No C# changed, so the tests are unchanged (142 pass).
