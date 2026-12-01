---
title: 'NS Shemroon branch app — dashboard replaced by own «فروش در برابر مواد ارسالی» chart, visible only for finally-approved months'
type: 'feature'
ticket: ''
baseline_revision: '79d6eab45d15af28762619179c57d2138dd77054'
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

**Problem:** The branch app dashboard shows operational cards: the 30-day sales trend, top consumed materials, items near stock-out and so on. The user wants each branch to see instead its own version of the central panel's «فروش شعب در برابر مواد ارسالی از مرکز» chart:
- the branch's Sepidz net sales;
- the materials shipped to it from the centre (the sum of active transfer invoices);
- «درصد (مواد ÷ فروش)».

A branch should see a period only after the centre has **finally approved** that branch's invoices for it.

**Approach:**

1. **Branch dashboard**
   - The existing cards are removed from the dashboard **page**. Their code and endpoints stay, so they can return later.
   - The page gets one card, «فروش در برابر مواد ارسالی از مرکز», computed **for the logged-in branch only**, using the same formulas as the central `SalesComparisonService`.
   - KPI tiles: «جمع فروش», «جمع مواد ارسالی از مرکز», «درصد (مواد ÷ فروش)».
   - Period filter and X axis:

     | Filter | X axis |
     |---|---|
     | «هفته جاری» | days of the week (شنبه…جمعه) |
     | «ماه جاری» | weeks of the month |
     | «سال جاری» | months of the year |
     | «سالانه» | years |

   - Toggles «شامل فروش اعتباری» and «شامل غذای پرسنلی», as in the central panel.
   - Chart: sales and shipped bars, plus the % line on a separate axis, mirroring the central chart.

2. **Final approval of a branch's month («تأیید نهایی فاکتورها»), new, in «پنل مرکزی»**
   - Admin/Finance mark a (branch, Jalali month) as finally approved, and can withdraw that approval.
   - The branch dashboard includes **only finally-approved months**. Buckets that fall in a not-yet-approved month show as «در انتظار تأیید نهایی» with no numbers.
   - If nothing in the chosen period is approved, the card shows only that notice.

User decisions, 2026-11-09. The user had no preference on the follow-ups, so the recommended defaults were adopted:
- "final approval" is a per-branch, per-month period close in the central panel;
- old dashboard cards are hidden, not deleted;
- the branch gets both toggles.

Review follow-up decisions, 2026-11-09 (the user had no preference, so the recommended defaults were adopted):
- The current, unfinished month can be approved. Days after today are never counted; buckets entirely after today show as «هنوز نیامده», not as zero.
- Branch numbers stay live. At approval time the totals are stored; when live totals later differ, the central approval grid marks the cell «تغییر بعد از تأیید» so Finance can re-approve.
- Approvals and withdrawals keep an audit log (who, when, action).

The original message was cut off after «…در مرحله تایید نهایی قرار ب»; this plan reads it as «قرار بگیرند».

## Boundaries & Constraints

**Always:**
- **Additive only:** a new table `dbo.InvoicePeriodApprovals` (BranchId, JalaliYear, JalaliMonth, ApprovedBy, ApprovedAt; unique BranchId+Year+Month) through a new AppDbContext migration; new endpoints; new UI. No renames. Old dashboard endpoints stay.
- **Same numbers as the centre:** reuse `SalesComparisonService` (net = payable − tax − shipping + discount, credit and staff-meal toggles, active non-cancelled invoices by send date). For a branch the result must equal the central chart filtered to that branch.
- **Branch mapping:** map the branch user's facility to the pricing `Branches` row using the existing mapping used by transfer invoices. A branch can never see another branch's data.
- **Roles:**
  - approving a month: Admin/Finance;
  - the branch endpoint: branch users for their own facility; the SuperAdmin sees it for a selected facility.
- Weeks are Saturday-start Jalali weeks, and buckets are clipped to the period. Dates are Tehran time. The new «سالانه» granularity spans the years that have data.
- Persian UI; works at phone width.

**Never:**
- Showing a non-approved month's numbers to a branch.
- Changing the central chart or its formulas.
- Deleting the old dashboard services.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Month approved | Tajrish, Mehr approved; filter «سال جاری» | Mehr bar shows Tajrish's sales, shipped and % (equal to the central chart for Tajrish); other months show «در انتظار تأیید نهایی» | — |
| Nothing approved | Current week/month not approved | Only the notice; no numbers | — |
| Week axis | «هفته جاری», month approved | 7 day buckets شنبه…جمعه | — |
| Month axis | «ماه جاری» | Week buckets of the month | — |
| Yearly | «سالانه» | One bucket per year; only approved months summed; partly-approved year labelled «بخشی تأییدشده» | — |
| Toggles | Credit off / staff meal on | Same effect as the central panel | — |
| Approve/withdraw | Finance approves Mehr for Tajrish, then withdraws | The branch sees Mehr, then no longer sees it | — |
| Wrong role | Viewer/Warehouse approving | 403 | — |
| Other branch | Branch A requests facility B | 403/404 | — |
| No Sepidz mapping | Branch has no Sepidz map | KPI shows a «فروش سپیدز برای این شعبه وصل نیست» note | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Application/Sepidz/SalesComparisonService.cs`: `GetAsync(SalesComparisonQuery)` with granularity daily/weekly/monthly, `BaseSales`, `ComparisonNet`, `SalesBucket`; Excel at ~L456.
  - Add an additive yearly granularity and a "branch-only view" helper.
  - Keep the central behaviour identical.
- `Controllers/` (sales comparison controller, `api/sales-comparison`) for the pattern.
- `Domain/Entities/`, `Infrastructure/Persistence/AppDbContext.cs`, `Migrations/` (dbo) for the new approval entity and migration.
- Central UI, `wwwroot/pricing/index.html` + `js/app.js`: the sales comparison page (`#v-sales`) and the dashboard sales card (`dsChart`, `UI.comboChart`). Add an «تأیید نهایی فاکتورها» panel on the sales comparison page with per-branch × month approve/withdraw buttons for Admin/Finance.
- Branch module:
  - `wwwroot/branch/dashboard.html`: remove the existing cards from the markup/JS render, keeping the files and endpoints.
  - `Modules/Branch/Application/Services/BranchDashboardService.cs`: kept, no longer called by the page.
  - Facility ↔ pricing branch mapping: grep for how transfer invoices map ERP facility to `Branches`.
  - Charts: `wwwroot/shared/js/ui.js` `UI.comboChart` (supports `lines[]`).
- Tests: `SepidzTests.cs` (comparison fixtures), `EndpointTableTests.cs`, branch fixtures (`BranchOrderTests.cs` users).

## Tasks & Acceptance

**Execution:**
- [ ] Entity `InvoicePeriodApproval` + AppDbContext + migration `InvoicePeriodApprovals`.
- [ ] Service and endpoints for approvals: list a branch × month grid, approve, withdraw (Admin/Finance), with a central UI panel.
- [ ] `SalesComparisonService`: yearly granularity plus a branch-scoped query that blanks non-approved months and marks them `pending`; reuse the existing aggregation.
- [ ] Branch endpoint `GET api/branch/SalesShipped?period=week|month|year|all&credit&meal` with facility scoping.
- [ ] `wwwroot/branch/dashboard.html`: the new single card (period pills, toggles, KPI tiles, combo chart, pending notice); remove the old cards from the page.
- [ ] Tests: cover each matrix row. The parity test checks branch view = central chart filtered to the branch for an approved month. Add EndpointTableTests entries.

**Acceptance Criteria:**
- Given Mehr 1405 is approved for Tajrish, when Tajrish opens its dashboard with «سال جاری», then the Mehr bucket's sales, shipped and % equal the central chart's Tajrish values for Mehr, and unapproved months show no numbers.

## Implementation Notes

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-09)

**Verdict counts:** high 0, medium 7, low 10, false 1, intent_gap 2 (resolved by the user, recorded in the frozen block).

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Current month approvable; future days count as zeros | medium | intent_gap → resolved | User decision: allowed; days after today excluded, `future` buckets |
| 2 | Approved numbers change silently after approval | medium | intent_gap → resolved | User decision: live numbers + «تغییر بعد از تأیید» flag via stored totals |
| 3 | No audit trail for approve/withdraw | medium | patch | Log table (part of decision 2) |
| 4 | ApproveAsync swallows every DbUpdateException | medium | patch | Re-query; rethrow otherwise |
| 5 | Dashboard and transfer invoices map duplicate facilities differently | medium | patch | Shared helper |
| 6 | `all` range unbounded | medium | patch | Start at the first approved year; cap |
| 7 | Grid years/inactive branches limit reachable backlog | medium | patch | Data-driven years |
| 8 | Concurrent withdraw → 500; null username NRE | low | patch | Idempotent; 400 |
| 9 | Dead IsValidAny | low | patch | Remove |
| 10 | Short clipped weeks look like weak weeks | low | patch | Day-count label |
| 11 | Saved facility wiped on any error | low | patch | 403/404 only |
| 12 | FacilityId 0 branch user gets a misleading message | low | patch | 403 |
| 13 | Notice-only state still shows extra notes; misleading % hint | low | patch | UI |
| 14 | approvedAt parsed as local time | low | patch | Append Z, Tehran zone |
| 15 | Approval card loads for roles that can't use it | low | patch | Role gate |
| 16 | Tests missing for grid, duplicates, races, ranges, leap year | low | patch | Verification-gap lens |
| 17 | Old dashboard functionality (SuperAdmin comparison, KPIs) no longer reachable | low | defer | User asked to remove everything from the page; endpoints kept; DEPLOY.md note |
| 18 | Migration Designer/snapshot/schema.sql missing from diff | false | reject | Excluded from the review diff on purpose; schema.sql is built at handoff |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild65\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Preview:
  - As admin, approve Mehr for Tajrish in the central panel.
  - As Tajrish-Branch, the dashboard shows only the new card; «سال جاری» shows Mehr numbers and the other months pending; check the week/month/yearly axes.
  - Withdraw the test approval afterwards.
