---
title: 'NS Shemroon pricing — range tab: view, export and auto-open saved days'
type: 'bugfix'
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

**Problem:** In «قیمت‌گذاری روز» → tab «بازه», days are computed and saved in the background, but the page's save button, Excel, KPIs, charts, price table and detail drawer stay empty or disabled. They are wired only to the single-day run.

**Approach:** Front end only, reading saved snapshots through the existing history APIs. No new computation, no ERP calls, no backend change.

The user approved these changes («بله شروع کن»):
1. **Open a saved day:** clicking a saved (or skipped = already saved) day in the range result list loads that day's saved snapshot into the table, KPIs, charts and BOM drawer. «خروجی اکسل» then exports that day.
2. **Save button:** in range mode, hide «ذخیره قیمت‌های این روز» and show «روزهای بازه خودکار ذخیره می‌شوند».
3. **Range Excel:** «اکسل کل بازه» exports all saved days of the range.
4. **After finishing:** when a range run finishes, auto-open its last saved day.

The single-day mode is unchanged.

</frozen-after-approval>

## Implementation Notes

This is oneshot because it is front end only, about 90 lines, reusing these endpoints:
- `GET api/history?from=d&to=d` returns rows with itemId and flags (MaxRows 3000; a day has about 1,040 rows).
- `GET api/history/items/{id}` returns the detail tree.
- `GET api/history/excel?from&to` returns the workbook.

History allows Admin, Finance and Viewer, a superset of the pricing page roles.

The files are `wwwroot/pricing/js/app.js` (`RUN.source`, `loadSavedDay`, `pModeSet`, `rangeShow`, the `p-xls` handler and the detail click) and `index.html` (`#pr-xls` and `#pr-autosave`).

Verified 2026-10-31 in the local preview as Admin:
- A range 1405/07/30–08/01 auto-opened 08/01 (1,040 rows, KPIs and charts filled).
- Clicking 07/30 loaded 1,045 rows and opened the 2011002 drawer from the snapshot.
- The day Excel and the range Excel both returned 200.
- Save is hidden in range mode and visible again in day mode.
- The suite passed: 953 tests, 1 known skip.
