---
title: 'NS Shemroon «گزارش وضعیت ERP» phase 2 — document links and gap %, process-gap analysis, automatic review notes'
type: 'feature'
ticket: ''
baseline_revision: '48bd5bc938481c699787ab164e7f2547383f2b0b'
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

**Problem:** Phase 1 of «گزارش وضعیت ERP» (`plan-ns-shemroon-erp-status-report-phase1.md`, live at HEAD 48bd5bc) counts documents. The manager also needs the template's three analysis sections: how well the documents link to each other, when each process started being used, and what needs fixing. The template is `C:\Users\Snapp Kitchen\Desktop\Yeganeh\K365\NS.Shemroon\فلو فرایندها\NS_Shemroon_گزارش_وضعیت_ERP_14.html`: section 1 starts at byte ~145359, section 7 at ~380381, section 14 at ~493204.

**Approach:** extend the same saved report: same compute, same snapshot, same page, print and Excel. Add three sections, following the template:

**Section ۱ «پیوند اسناد و درصد گپ»**
- **Rule:** approved documents only (status 2), per period.
- **Gap tiles:**
  - sales gap;
  - purchase-order gap;
  - final products without BOM;
  - plans whose production receipt was not transferred onward;
  - transfer issuances without an approved receipt;
  - purchase receipts without an invoice.
- **Part (a), "X از Y (n٪ پیوند) · گپ n" rows:**
  - purchase receipt→invoice; invoice→purchase receipt;
  - purchase receipt→purchase order;
  - transfer issuance→transfer receipt (plus how many are «دیرکرد», i.e. over the late threshold, and the max days); transfer receipt→issuance;
  - plan→consumption issuance; plan→production doc;
  - production doc→production receipt;
  - production receipt→onward transfer;
  - consumption issuance→plan; production doc→plan;
  - sales issuance→sales-item;
  - final product→BOM; semi product→BOM.
- **Heuristic links:** links with no ERP id use the template's rules and carry a «تخمینی» badge:
  - production doc→receipt: same PFA set and qty, same date;
  - receipt→onward transfer: transfer issuance from the receipt's warehouse, same or next day, shared PFAs;
  - sales issuance→sales-item: same branch, date and PFA.
- **Part (b) line-quantity matching:** receipt↔invoice lines, issuance↔transfer-receipt lines, plan↔production lines (lower / higher / not produced / extra), production↔receipt lines.

**Section ۷ «تحلیل گپ فرایندها»**
- **Window:** the report's own period.
- **Rows** are built automatically from the data:
  - one row per process;
  - one row per branch (from `dbo.Branches` / facility mapping) for transfer receipts;
  - one row per production line (`productionLineCode` on plans).
- **Columns:**
  - first data date;
  - empty days before start;
  - days with data;
  - coverage from window start;
  - coverage from first data.
- Event-type rows (adjustment, waste, correction, internal receipt, purchase return) show «—» and no gap.
- **Groups:** active from the start / started late / no data yet.
- **Daily heatmap:** grouped by Purchasing / Warehouse / Production / Distribution / Sales / Supply, with Fridays marked.
- **Daily bar chart:** transfer issuances vs transfer receipts, with «!» on days that have issuances but no receipt.
- **KPI tiles:** days with purchase receipts, days with issuances but no receipt, days with plans, days with sales-items/orders.

**Section ۱۴ «نکات قابل بررسی»** — automatic rules, each a tile with a number, a fixed caption and a small detail list:
1. approved purchase receipts without invoice (how many are today's);
2. approved transfer issuances without receipt (how many are «دیرکرد»);
3. voided transfer issuance that has an approved receipt;
4. documents stuck in temporary status, by purpose;
5. plans with no approved document;
6. items without BOM, semi and final, with codes;
7. documents dated in the future;
8. inventory rows with zero average price;
9. purchase orders / sales-items unused;
10. warehouses with stock that have the latest stock-count adjustment;
11. master-data faults: PFA unitFactor 0, final product without PFA.

The template's rule 6 (product-line items received into the wrong warehouse) is deferred to phase 3.

**User decisions, 2026-11-14:**
- heuristic links with a «تخمینی» badge;
- late threshold 2 calendar days, changeable in settings;
- today's uninvoiced receipts are counted but shown separately;
- section 7 rows automatic from the data;
- 11 of the 12 rules, rule 6 to phase 3.

## Boundaries & Constraints

**Always:**
- **Read only:** ERP is read-only, GET only. New fields are mapped additively on the existing DTOs:
  - receipts: `relatedToInventoryTransactionId`, `purchaseOrderId`, `productionPlanId`;
  - issuances: `productionPlanId`;
  - productions: `relatedToPlanId`;
  - plans: `productionLineCode`/`productionLineDescription`, `mealTitle`;
  - inventory items: `averagePrice`;
  - purchase invoice detail: keep `inventoryTransactions` and the items instead of only their count.

  Line items are parsed from the existing raw items (PFA id, qty).
- **Invoice detail fetches:** keep the existing 600 cap. Above the cap, the receipt→invoice count falls back to `receipts?NotInvoiced=true` and the line matching shows «محاسبه نشد» with a warning.
- **Storage:** the new sections live inside the existing payload JSON, so no new table is needed. New setting key `ErpStatusLateTransferDays` (default 2), edited in «تنظیمات و اتصال», added additively. No renames.
- **Old snapshots:** phase 1 snapshots without the new sections show «برای این بخش‌ها دوباره محاسبه کنید».
- **Same report behaviour:** same roles, print and Excel (one sheet per new section). Persian UI; works at phone width.
- **Performance:** the compute stays within the existing 20-minute timeout. Matching is in memory; no per-document ERP calls except the existing capped invoice details.

**Never:**
- ERP writes.
- Phase 3 content: flow diagram, plan matrix, target flows, sales module, rule 6.
- Hand-written narrative.
- Hiding the heuristic badge.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Receipt→invoice | 10 approved purchase receipts, 8 in invoices' inventoryTransactions, 1 of the 2 dated today | «۸ از ۱۰ · گپ ۲ (۱ مورد امروز)»; rule 1 = 2 | — |
| Transfer→receipt | 5 approved transfer issuances; 3 receipts whose relatedToInventoryTransactionId points at them; one unmatched issued 4 days ago | «۳ از ۵»; rule 2 = 2, «۱ دیرکرد»; max days 4 | — |
| Threshold change | Setting = 5 | The same issuance is no longer «دیرکرد» after recompute | — |
| Heuristic | Production doc with PFAs {A:10,B:5} and a receipt the same day with {A:10,B:5} | Linked; row shows «تخمینی» | — |
| Plan lines | Plan A:10, production A:8 | Counted as «کمتر» | — |
| Section 7 | Transfer receipts for branch X start on day 4 of a 30-day window | Row X: first date = day 4, 3 empty days, group «دیرتر شروع شد» | — |
| Event row | Adjustments on 2 days | «—», no gap | — |
| Over cap | 700 invoices | Receipt→invoice via NotInvoiced; line matching «محاسبه نشد» + warning | — |
| Old snapshot | Phase 1 report opened | New sections show «دوباره محاسبه کنید» | — |
| Viewer | Opens report | Sees all three sections; no amounts | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **ERP reading:**
  - `Application/Common/ErpStatusDtos.cs`: `ErpDocHeader`, `ErpInventoryItem`; add the fields above.
  - `Infrastructure/ErpClient/ErpReader.cs`: `GetDocumentsAsync`, `DocPath`; add `NotInvoiced` receipts.
  - Endpoints that reject `SortPropertyName`: plans, productions, requirements, purchase-orders, sales-items, product-features. Never add the sort to them.
  - Swagger reference: `C:\Users\Snapp Kitchen\Downloads\swagger (7).json`.
- **Compute:** `Application/Services/ErpStatusReportComputer.cs`:
  - add `ComputeLinks`, `ComputeProcessGaps` and `ComputeReviewNotes` as separate methods or files;
  - the invoice-detail fetch at the `MaxInvoiceDetailFetches` block must keep the transactions and items.
- **Models:** `ErpStatusReportModels.cs`; add the new section models as nullable for old snapshots.
- **Settings:** the existing settings entity/service, plus «تنظیمات و اتصال» UI in `wwwroot/pricing`. Follow how other numeric settings are added.
- **Excel:** `ErpStatusReportExcel.cs`.
- **UI:** `wwwroot/pricing/js/erpstatus.js`, `css/app.css`. Reuse `UI.comboChart` for the daily bars.
- **Tests:** `Tests/PricingEngineTests/ErpStatusReportTests.cs`, `ErpStatusReportReviewTests.cs`, `FakeErpReader.cs`.

## Tasks & Acceptance

**Execution:**
- [x] DTO fields and reader mapping (+ fake reader).
- [x] Section 1 links (ID-based + heuristic) and line matching.
- [x] Section 7 process rows, groups, daily series.
- [x] Section 14 rules (11).
- [x] Setting `ErpStatusLateTransferDays`.
- [x] UI sections, print, Excel sheets, old-snapshot notice.
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria:**
- Given the fake data above, when Admin recomputes, then section 1 shows the receipt→invoice and transfer→receipt rows with the stated numbers, the heuristic row carries «تخمینی», section 7 shows the late-starting branch, and section 14 tiles 1 and 2 match.

## Implementation Notes

- Review fixes (2026-11-14): lines vs links detail fetches decided separately; invoice look-ahead (To, min(To+31, Today)] for linking only; fallback note/warning; ReferenceNo matching only without id and single facility; out-of-period invoice clusters skipped in line matching; one rounding for production↔receipt; rules 1–3 «محاسبه نشد» when links fail; TryAdd maps; rule 8 known-price denominator; status labels on requirements/orders/sales-items rows; prefixed plan-line keys; AwayFromZero percents; identifiers kept Latin; lateDaysField badInput → -1.

- **DTOs/reader:** `ErpDocHeader` gained `RelatedToInventoryTransactionId`, `PurchaseOrderId`, `ProductionPlanId`, `RelatedToPlanId`, `ProductionLineCode/Description`, `ProductFeatureApplicabilityId`/`Qty`/`BranchTitle` (sales items) and `InventoryTransactions` (invoices); numeric ones accept numeric strings. `ErpInventoryItem.AveragePrice`. New `IErpReader.GetNotInvoicedReceiptsAsync` (default null) → `receipts?NotInvoiced=true&Purpose=1&OccuredOn…&Sort`. Line items are parsed from the raw `items` JSON (PFA → summed qty).
- **Purpose/status codes** (`ErpStatusCodes`, from the real ERP enums in the saved phase 1 snapshot): receipt 1 purchase, 2 internal, 3 correction, 4 transfer, 5 production; issuance 1 production consumption, 2 waste, 5 correction, 6 return, 7 transfer, 9 sales, 10 consumables; status 1 temp, 2 approved, 4 void.
- **Compute** (`ErpStatusReportComputer`): invoice details are fetched (same 600 cap, 6 parallel) for invoices without items **or** approved invoices without `inventoryTransactions` in the list (also when no approved invoice in the list has any, in case the list leaves it empty); a fetched detail without transactions = not linked; a failed one = unknown. Unknown/over cap → `NotInvoiced` fallback, «محاسبه نشد» for invoice↔receipt rows that need the links, and a warning. Receipts up to 31 days after the period end (until today) are read once, only to link transfer issuances received later. Progress steps for these are conditional (base total unchanged). Analysis runs inside the existing «شمارش و ساخت گزارش» step; an exception in one new section becomes a warning and that section is null.
- **Analysis** (`Application/Services/ErpStatusReportAnalysis.cs`): `ComputeLinks`, `ComputeProcessGaps`, `ComputeReviewNotes`, all in memory. Plans have no «approved» status, so all plans are the base (as in the template). Production doc→receipt pairs one-to-one by (day, exact PFA/qty signature). Receipt→onward transfer counts units = plans with a production receipt (receipt without plan = its own unit). Sales issuance→sales item matches facility BranchTitle = sales item branchTitle, same day, shared PFA. Receipt↔invoice line matching compares per-PFA qty over connected receipt/invoice clusters. Plan↔production lines only for plans with an approved production (template behaviour).
- **Section 7** window = period start → min(period end, today). A row whose first data is on day 1 or 2 counts as «از ابتدای بازه فعال» (`StartToleranceDays` = 1, matching the template, where rows with 1 empty day are in group a). Production-line titles drop ERP's repeated «برنامه تولید -» prefix. Event rows: returned invoices, adjustments, waste, correction issuances/receipts, internal receipts, purchase-return issuances, requirements.
- **Payload**: `Version` (2), `LateTransferDays`, `Links`, `ProcessGaps`, `ReviewNotes`; UI/Excel use `version < 2` for the «دوباره محاسبه کنید» notice. Excel: sheets «پیوند اسناد», «گپ فرایندها», «نکات قابل بررسی».
- **Setting** `ErpStatusLateTransferDays` (0–60, default 2) in `PricingSettings`/`SettingsService`, UI card «گزارش وضعیت ERP» in «تنظیمات و اتصال» (`#s-es-late`).
- **Tests:** `Tests/PricingEngineTests/ErpStatusReportPhase2Tests.cs` (16), `FakeErpReader.GetNotInvoicedReceiptsAsync`.
- **Live check (2026-11-14, local, ERP GET only):** range 2026-09-22..2026-11-01 computed in 35 s with no warnings; no invoice-detail fetch was needed (the list returns `inventoryTransactions`). Numbers track the template: plan lines 47 lower / 46 higher / 39 not produced / 95 extra (identical), 7 days with issuances but no receipt, purchase receipts on 40 of 41 days, 102 items without BOM, 6 voided transfers with an approved receipt, group a has the same 5 rows; receipt→invoice is now 419/419 and transfer→receipt 724/801 (later entries).
- **Not done:** review lenses not yet run.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-14)

**Verdict counts:** high 0, medium 6, low 19, false 1, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Cap block merges line and link fetching: lines not fetched under cap; known list links discarded | medium | patch | Separate decisions |
| 2 | Receipts invoiced next month always counted uninvoiced (no invoice look-ahead) | medium | patch | Invoice look-ahead like LaterReceipts |
| 3 | Rules 1-3 run on empty state when ComputeLinks fails (false 0 «ok») | medium | patch | Mark not computed |
| 4 | Threshold never verified through the service path | medium | patch | Test |
| 5 | LaterReceipts path never exercised (no past-period test) | medium | patch | Test |
| 6 | Within-cap detail failure → fallback untested | medium | patch | Test |
| 7 | Fallback warning emitted even when fallback failed | low | patch | Conditional warning |
| 8 | NotInvoiced fallback meaning differs from approved-invoice link; 31-day limit untold | low | patch | Captions |
| 9 | ReferenceNo-only invoice matching | low | patch | Only when id missing + same facility |
| 10 | Invoice clusters with out-of-period receipts give false line mismatches | low | patch | Skip + note |
| 11 | Signature vs Same tolerance; undated docs paired; no-line docs as gaps | low | patch | One rounding, skip undated, exclude no-line |
| 12 | Duplicate keys in ToDictionary (facilities, purposes) | low | patch | GroupBy/TryAdd |
| 13 | Zero-price rule denominator includes unknown prices | low | patch | Known-price rows only |
| 14 | Heatmap counts all statuses for requirements/orders/sales-items | low | patch | Filter or label |
| 15 | Plan line key collision code vs description | low | patch | Prefixed keys |
| 16 | Percent rounding differs UI vs C#/Excel | low | patch | AwayFromZero + «کمتر از ۱٪» |
| 17 | faTxt converts identifiers to Persian digits | low | patch | Counts only |
| 18 | Heatmap Friday hint inaccurate | low | patch | Text |
| 19 | Invalid late-days input silently ignored | low | patch | -1 on badInput |
| 20 | Fake NotInvoiced ignores list-level links | low | patch | Fake fix |
| 21 | Last-day production receipt moved next day counted as not moved | low | reject | Needs another ERP read; edge of window only |
| 22 | Section 7 window clipped to today | low | reject | Future days have no data; coverage would be misleading |
| 23 | Section<T> guard untested | low | defer | Test once a concrete throwing input is known (partly covered by #3 test) |
| 24 | JS render/parse functions only source-text tested | low | defer | No JS runner (already deferred) |
| 25 | Rule 4 only receipts/issuances; rule 9/10 interpretations; extra event group | low | reject | Reasonable readings of the template; documented in Implementation Notes |
| 26 | Branch rows not from dbo.Branches | false | reject | Facility Kind=Branch is derived from dbo.Branches mapping since the phase-1 review fix |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild81\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local: recompute 2026-09-22..2026-11-01 against the real ERP (GET only). Compare section 1 rows and section 14 tiles with the template's numbers. They will differ slightly because of later entries.
