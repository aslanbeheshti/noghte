---
title: 'NS Shemroon «گزارش وضعیت ERP» phase 3 — transaction flow, plan→branch matrix, target flows, sales module, rule 6'
type: 'feature'
ticket: ''
baseline_revision: '0373850f3867c09f5c35dfc8dc9097b1a9b39b23'
created: '2026-11-14'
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

**Problem:** phases 1 and 2 of «گزارش وضعیت ERP» (HEAD 0373850) cover template sections 1, 3, 7–14. The manager's template still has four sections the app does not show: ۲, ۴, ۵, ۶. Rule 6 of section 14 is also missing. Template: `C:\Users\Snapp Kitchen\Desktop\Yeganeh\K365\NS.Shemroon\فلو فرایندها\NS_Shemroon_گزارش_وضعیت_ERP_14.html`, with section bytes ۲ 155648–163342, ۴ 195701–365963, ۵ 365963–374871, ۶ 374871–380381.

**Approach:** extend the same saved report: same compute, snapshot, page, print and Excel (one sheet per new section). Payload version 3.

- **۲ «فلو تراکنش‌های به‌هم‌پیوسته»:** one diagram (inline SVG, app theme) in three right-to-left bands: purchase/invoice, planning/production, distribution/consumption.
  - Nodes and their counts:
    - suppliers;
    - purchase receipts;
    - invoices + lines + amount (hidden for Viewer);
    - returned invoices;
    - requirements;
    - plans;
    - consumption issuances;
    - production docs;
    - production receipts;
    - BOM;
    - central/production warehouses;
    - transfer issuances/receipts;
    - destinations;
    - other issuances by purpose;
    - adjustments.
  - Edges carry link counts. Solid = ERP id link; dashed = logical link.
  - All numbers come from the phase 1/2 data.
- **۴ «فلو برنامه تولید تا انتقال به شعب»:**
  - **Per production line table:** plans, plan products, plans with an approved production doc, full chain (consumption + production), receipt warehouse counts.
  - **Plan matrix:** one row per plan, by date. Columns:
    - id, date, meal, line, product count, status;
    - consumption (count · source warehouse);
    - production (item count, status);
    - receipt (warehouse);
    - then one column per destination warehouse (branches first, dynamic). Each destination cell shows how many of the receipt's PFAs were transferred there the same or next day.
    - Cell colours: green complete, amber exists-but-unconfirmed/differs, red missing.
  - **Below the matrix:**
    - chain-outcome bars;
    - receipt-warehouse bars;
    - production qty vs plan bars (exact / less / more / not produced);
    - tiles: exact matches, extra items, produced without consumption, receipts into the production warehouse, flow receipts into a wrong warehouse.
  - **«نمونه‌ی یک برنامه»:** click a matrix row (or pick a plan) to show its four-card chain: plan → consumption → production doc → receipt → destination boxes. Defaults to the latest plan with a full chain. Data comes from the snapshot, with no extra ERP calls.
- **۵ «وضعیت فلوهای هدف»:** three cards with four steps each. Each step has a number, a status chip (کامل / نیمه‌کاره / شروع نشده) and metrics.
  - **Flow 1 شمرون بورانی and flow 2 سازمانی:**
    1. plans of the flow's lines;
    2. consumption from the flow warehouse linked to a plan;
    3. approved production doc + receipt in the flow warehouse;
    4. sales issuances from the flow warehouse.
  - **Flow 3 MRP:** requirements, purchase orders, «قفل تأمین‌کننده» shown as «از ERP قابل خواندن نیست», receipt→purchase order.
- **۶ «ماژول فروش»:**
  - KPIs: sales items; sales issuances by status; sales-package BOMs (with plan / on demand); final products with/without sales BOM; channel names from settings.
  - Step card: bulk sales entry → sales issuance from branch warehouse → branches with sales issuances.
  - Bars: items on sales issuances by BOM kind; final products by BOM kind.
  - Tile: branches with no sales issuance (listed).
  - The template's static ERP UI bug note is dropped.
- **Rule 6 (section 14):** production receipts whose warehouse differs from the flow's expected warehouse, using plan line → flow → warehouse. Shown per flow, e.g. «۵ از ۵ رسید سازمانی در انبار مرکزی».
- **New admin setting «فلوهای گزارش وضعیت ERP»**, in «تنظیمات و اتصال». Defaults:

  | Flow | Lines | Warehouse |
  |---|---|---|
  | شمرون بورانی | 3, 4 | 42 |
  | سازمانی | 9 | 41 |
  | ایرانی | 1, 2 | 45 |
  | مرکزی و تکمیلی | 6, 7, 8, 11, 12 | 1044 |

  - Test lines 2 and 8 appear in the matrix but are excluded from flow KPIs.
  - Channel names: a list, empty by default.
  - Excluded facilities: [1043], counted as «سایر», not production.
  - Editable: per flow, a title, line codes (chosen from codes seen in the latest report, plus free entry), and a warehouse (facility drop-down).

**User decisions, 2026-11-14:**
- the flow definition above, editable in settings;
- supplier lock shown as «از ERP قابل خواندن نیست»;
- channel names from settings with no extra ERP calls;
- waste warehouse 1043 → «سایر».

## Boundaries & Constraints

**Always:**
- **ERP:** read-only, GET only. No new per-document ERP calls; everything comes from data phases 1 and 2 already read.
  - New fields only if needed: plan `facilityId`/`status`/`mealTitle`, issuance `wasteReason`.
  - The ERP rejects `SortPropertyName` on plans, productions, requirements, purchase-orders, sales-items and product-features.
- **Storage:** new sections live in the payload JSON, with no new table.
  - The setting is a new AppSettings key `ErpStatusFlows` (JSON) with the defaults above.
  - The facility-kind rule gains the excluded-facilities list.
  - No renames; additive only.
- **Matrix size:**
  - Compact row encoding (small ints/codes), so a 220-plan month stays under about 60 KB of JSON.
  - Matrices over 400 plans: show the first 400 by date, with a notice.
- **Missing or bad flow setting:** fall back to the defaults and show a «تعریف فلوها پیش‌فرض است» note.
- **Old snapshots** (version < 3): the new sections show «برای این بخش‌ها دوباره محاسبه کنید».
- **Shared rules:** same roles (Viewer sees no amounts), print (the matrix prints in landscape A4, or is truncated with a note) and Excel. Persian UI; works at phone width (the matrix scrolls horizontally inside its own box only).

**Never:**
- ERP writes.
- Extra ERP calls for sales channels.
- Hand-written narrative.
- Product → line mapping tables (rule 6 uses plan line → flow warehouse).

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Flow 1 complete | 3 plans on line 3; consumptions from 42 with planId; approved productions; receipts into 42; 2 sales issuances from 42 | Steps 1–4 show 3/3, 3/3, 3/3, 2; chips «کامل» | — |
| Wrong warehouse | 2 line-9 receipts into 1044 | Rule 6 «۲ از ۲ رسید سازمانی در انبار مرکزی»; flow 2 step 3 amber | — |
| Test line | Plans on line 8 | In matrix; not in flow KPIs | — |
| Matrix cell | Receipt into 1044 with PFAs {A,B}; transfer from 1044 next day to branch 11 with {A} | Row's branch-11 cell = 1 | — |
| Sample plan | Click row | Chain cards show that plan's consumption, production and receipt numbers and destinations | — |
| Waste warehouse | Facility 1043 | Kind «سایر»; not in production counts | — |
| Setting edited | Flow 2 warehouse changed to 1044 | After recompute, rule 6 no longer flags those receipts | Invalid JSON/unknown facility → 400 Persian |
| Supplier lock | Any | «از ERP قابل خواندن نیست» | — |
| Channels unset | Empty list | Channel KPI hidden with «تنظیم نشده» | — |
| Big month | 450 plans | 400 rows + notice | — |
| Old snapshot | Version 2 | New sections «دوباره محاسبه کنید» | — |
| Viewer | Opens | Diagram without amount | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Compute:**
  - `Application/Services/ErpStatusReportComputer.cs`: facility kind at ~250–260; add the excluded-facilities rule.
  - `Application/Services/ErpStatusReportAnalysis.cs`: reuse `Moved()` ~335 for matrix transfer cells, the plan↔production line comparison, and the link maps.
  - Add `ComputeFlowDiagram`, `ComputePlanMatrix`, `ComputeTargetFlows`, `ComputeSales` and rule 6, as new methods or a new file.
  - Run each through the existing `Section(...)` guard.
- **DTOs:** `Application/Common/ErpStatusDtos.cs`; add any plan/issuance fields that are needed.
- **Models:** `ErpStatusReportModels.cs`; the version 3 sections are nullable.
- **Settings:** `PricingSettings` / `SettingsService` (validation, defaults, JSON). Use `ErpStatusLateTransferDays` as the pattern, and `#s-es-late` in `wwwroot/pricing/js/app.js` for the settings UI.
- **Excel:** `ErpStatusReportExcel.cs`.
- **UI:**
  - `wwwroot/pricing/js/erpstatus.js`: SVG diagram, matrix, sample-plan cards, flow cards, sales; keep identifiers Latin with `<bdi>`.
  - `wwwroot/pricing/index.html`: section order ۱ ۲ ۳ ۴ ۵ ۶ ۷ … as in the template.
  - `css/app.css`, including print.
- **Tests:** `Tests/PricingEngineTests/ErpStatusReportPhase2Tests.cs` (patterns) and `FakeErpReader.cs`. Add a new `ErpStatusReportPhase3Tests.cs`.

## Tasks & Acceptance

**Execution:**
- [ ] Setting `ErpStatusFlows` (defaults, validation, UI) and the excluded-facilities rule.
- [ ] Section ۲ data + SVG.
- [ ] Section ۴ line table, compact matrix, bars and tiles, sample-plan chain.
- [ ] Section ۵ three flow cards.
- [ ] Section ۶ sales module.
- [ ] Rule 6.
- [ ] Excel sheets, print, old-snapshot notice.
- [ ] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria:**
- Given the flow-1 fake data and two line-9 receipts into 1044, when Admin recomputes, then flow 1 shows four «کامل» steps, rule 6 reports «۲ از ۲», the matrix has the plans with correct branch cells, and clicking a row shows its chain.

## Implementation Notes

## Plan Change Log

- 2026-11-14 review: a "two flows cannot share a warehouse" validation was added by triage and then removed, because it contradicted the frozen I/O row «Flow 2 warehouse changed to 1044». KEEP: flows may share a warehouse; excluded facilities still may not overlap a flow warehouse.

## Review Triage Log

### Pass 1 (2026-11-14)

**Verdict counts:** high 0, medium 7, low 20, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Flow-warehouse check blocks every unrelated settings save | medium | patch | Validate only changed flows |
| 2 | Section 5 lost entirely when plans not read (MRP too) | medium | patch | MRP independent; flows Unknown |
| 3 | One transfer credited to several plans in matrix cells | medium | patch | Estimate label + legend |
| 4 | Rule 12 double-counts a receipt linked to two flows | medium | patch | Dedupe |
| 5 | Saved flows never verified through the background run | medium | patch | Test |
| 6 | Receipt-without-planId pairing fallback untested | medium | patch | Test |
| 7 | Sales step 2 counts non-branch sales issuances | medium | patch | Branch filter |
| 8 | Settings load deserializes whole payload | low | patch | Partial JSON read |
| 9 | Validate misses excluded/flow overlap and shared warehouses | low | patch | Validation |
| 10 | Exclusion turns branches into Other | low | patch | Production-only exclusion |
| 11 | Dropdown offers warehouses the server rejects | low | patch | Report list only |
| 12 | Invalid/huge line codes dropped or break binding | low | patch | -1 + 9-digit limit |
| 13 | Null facility keyed 0 in Moved() | low | patch | Skip |
| 14 | Undated plans shown on day 0 | low | patch | null → «—» |
| 15 | "#0" warehouse label; «رسید» caption counts plans | low | patch | Labels |
| 16 | Diagram plan count raw vs deduped | low | patch | Deduped |
| 17 | BOM enum missing → definitive 0 | low | patch | Unknown |
| 18 | Sample plan may be outside the first 400 rows | low | patch | Pick within rows |
| 19 | Excel captions leak direction marks | low | patch | Plain() |
| 20 | Section 5 shows only two flows without saying so | low | patch | Hints |
| 21 | Sales step 1 with data untested | low | patch | Test |
| 22 | Diagram _links edges untested | low | patch | Test |
| 23 | Brittle whitespace-dependent source-text tests | low | patch | Loosen |
| 24 | v2-payload line suggestions untested | low | defer | Free entry allowed; gap until first recompute |
| 25 | New rule shown as note 12, not «rule 6» | low | reject | App's own numbering; caption is self-explanatory |
| 26 | 1043 reclassification changes phase-1 numbers | low | reject | User decision (waste warehouse → «سایر») |
| 27 | UI rendering only source-text tested | low | defer | No JS runner (already deferred) |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild83\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Locally, recompute 2026-09-22..2026-11-01 against the real ERP (GET only) and compare with the template:
  - section 5 numbers, e.g. Shemroon 25/25 plans and Organizational receipts in central 5/5;
  - section 4 line table;
  - rule 6.
- Screenshot the diagram and matrix at desktop and phone width.
