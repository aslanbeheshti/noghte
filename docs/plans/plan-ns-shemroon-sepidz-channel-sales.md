---
title: 'NS Shemroon — channel-cost phase A: Sepidz item sales per sales channel, plus Sepidz↔ERP channel mapping'
type: 'feature'
ticket: ''
baseline_revision: 'ee0bfa0d27771a5b78fec0d86deed050563c8d8f'
created: '2026-11-17'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'quick'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter']
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** the user wants advanced food cost per product and per sales channel. Sales-package BOMs (types 3 «پکیج فروش (با برنامه)» and 4 «پکیج فروش (هنگام تقاضا)») mark each ingredient with ERP sales channels (`salesChannels` ⊂ {1 اسنپ‌فود، 2 سالن، 3 سایت آنلاین، 4 مشترکین، 5 سازمانی}). Some ingredients, such as packaging, apply only to some channels, so cost differs per channel.

Today the app stores Sepidz item sales only per branch × day × item (`dbo.SepidzItemSales`), without a channel. This phase adds the channel.

**Whole project (agreed 2026-11-17), in phases:**
- **A (this plan):** per-channel item sales from Sepidz, plus the channel mapping.
- **B:** per-channel BOM cost. Packaging (ingredient type 5 «بسته‌بندی») is split out of food cost as a separate «هزینه بسته‌بندی». Covers HIFO model 1 and model 2.
- **C:** move the cost module onto the first page: a sales and food-cost dashboard with filters for channel, brand, menu, packaging (with/without) and pricing model (model 1/2).

**Approach (A):**
- **Source:** read the Sepidz «مرور فروش» report, invoice level and line level. Both reads are POST report queries; nothing is written in Sepidz.
  - Invoice level: `api/SaleReview/InvoiceSalesSummaryList`, field `SaleMethodTitle` per invoice.
  - Line level: `api/SaleReview/InvoiceItemSalesSummaryList`, giving `ItemNumber`, `InvoiceCode`, `Quantity`, `TotalPrice`, `TotalDiscount`, `TotalTax`, `TotalService` and so on.
- **Join:** join lines to invoices by branch + day + `InvoiceCode`, giving each line its sales method.
- **Store:** aggregate to branch × day × item × Sepidz sales method (quantity, gross, discount, tax, service, net, using the same net formula as `SepidzItemSales`) in a new table.
- **When:** fetched together with the existing item-sales fetch (manual range and nightly). Same days, same branches.
- **Channel mapping**, an admin setting (Sepidz sales method title → ERP channel set):
  - اسنپ فود → {1}
  - سالن → {2}
  - دلینو → {3}
  - مشترکین → {4, 5}
  - سالنی رستورانی, بیرون بر, ناهار تایم → none («بدون کانال»): stored, but left out of per-channel cost.
  - New method titles that appear later are also «بدون کانال» until mapped.
- **Settings UI:** shows every sales method seen in the data with its mapped channels, editable.
- **Read-only report:** a small new view under the Sepidz/sales area, «فروش کالا به تفکیک کانال». Totals per channel for a range, with item drill-down. It lets the user check that the numbers match Sepidz before phase B builds on them.

**User decisions, 2026-11-17:**
- the mapping above;
- مشترکین → ERP channels 4 and 5, where an ingredient counts if it is active in either (applied in phase B);
- unmapped methods → «بدون کانال», left out of per-channel cost;
- both filters later (model 1/2 and with/without packaging).

## Boundaries & Constraints

**Always:**
- **Sepidz is read-only:** report POSTs only, the same client and login as the existing fetch (`Infrastructure/Sepidz/SepidzClient.cs`), with the same Kendo filter shape (`BuildItemSalesFilter`/`BuildSalesFilter`), paging (`PageSize` 100) and per-branch-per-day loop.
- **Additive DB:**
  - new table `dbo.SepidzItemChannelSales` (SaleDate, SepidzBranchId, ItemNumber, GoodsCode, ItemTitle, SaleMethodTitle, Quantity, GrossTotal, TotalDiscount, TotalTax, TotalService, NetSales, FetchedAt/By), unique on (SaleDate, SepidzBranchId, ItemNumber, SaleMethodTitle);
  - new AppSettings key `SepidzChannelMap` (JSON) with the defaults above.
  - One AppDbContext migration `SepidzItemChannelSales`. No change to `SepidzItemSales` or its readers.
- **Re-fetch:** a day replaces that day's rows (delete+insert per branch-day in a transaction), like the existing fetch.
- **Unmatched lines:** a line whose `InvoiceCode` has no matching invoice in the same branch-day is stored under «نامشخص» and counted in a warning.
- **Cancelled lines:** excluded, the same as `IncludeCancelled=false` today.
- **Consistency check:** per branch-day, Σ quantity and Σ net of the channel table must equal `SepidzItemSales` for the same day within rounding. Report any mismatch as a warning in the fetch result, without failing the fetch.
- **Roles:** same as the existing Sepidz fetch and settings (Admin/Finance). Viewer can see the report.
- Persian UI; works at phone width.

**Never:**
- Sepidz writes.
- Changing current food-cost numbers (phase A only adds data).
- BOM or cost changes; those are phase B.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Join | Invoice 4824 «اسنپ فود», lines 5021003×1 and 5001009×1 | Two rows under اسنپ فود | — |
| Aggregate | Same item twice in one day, salon | One row, qty summed | — |
| Mapping | «مشترکین» row | Channel set {4,5} in the report | — |
| Unmapped | «ناهار تایم» | Shown as «بدون کانال» | — |
| Orphan line | Line whose InvoiceCode has no invoice | «نامشخص» + warning count | — |
| Re-fetch | Same day fetched twice | No duplicates; latest values | — |
| Parity | Channel totals vs SepidzItemSales same day | Equal (Σ qty, Σ net) | Mismatch → warning |
| New method | Unknown title appears | Listed in settings as unmapped | — |
| Roles | Viewer edits mapping | — | 403 |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Sepidz client:** `Infrastructure/Sepidz/SepidzClient.cs`.
  - Path constants at ~L39-49 (`PathItemSales = api/SaleReview/ItemSalesSummaryList`) and the method table at ~L61.
  - Item fetch ~L284-325; `BuildItemSalesFilter` ~L332; `BuildSalesFilter` ~L370.
  - Add `PathInvoiceSales = api/SaleReview/InvoiceSalesSummaryList` and `PathInvoiceItemSales = api/SaleReview/InvoiceItemSalesSummaryList`, with the same filter body (plus BranchIds).
  - Real response fields were seen on 2026-11-17. Invoice: `Code`, `SaleMethodTitle`, `Status`, `BranchTitle`, …. Line: `ItemNumber`, `InvoiceCode`, `ItemTitle`, `Quantity`, `TotalPrice`, `TotalDiscount`, `TotalTax`, `TotalService`, `BranchTitle`.
  - The sales-method list is in `api/Invoice/GetSaleMethodBranchMenu` (`SaleMethodTitle`).
- **Fetch service:** `Application/Sepidz/SepidzItemSalesService.cs` (progress ~L110/129). Follow its loop and runner (`SepidzFetchRunner.cs`), and run the channel fetch in the same job.
- **Entity:** `Domain/Entities/SepidzItemSale.cs` (fields to mirror).
- **Settings:** `Application/Sepidz/SepidzSettings.cs`, plus the AppSettings/`SettingsService` JSON-setting pattern (e.g. `ErpStatusFlows`).
- **UI:** the existing Sepidz pages in `wwwroot/pricing` (index.html + app.js).
- **Migrations:** `Migrations/`. Use `--configuration Release` and LF line endings.
- **Tests:** `Tests/PricingEngineTests/SepidzTests.cs` and the item-sales fetch tests (fake Sepidz HTTP). Add `SepidzChannelSalesTests.cs`.

## Tasks & Acceptance

**Execution:**
- [x] Client paths and readers for invoice and line reports.
- [x] Entity, DbContext and migration `SepidzItemChannelSales`.
- [x] Fetch: join, aggregate, store, parity warning; hook it into the existing manual and nightly fetch.
- [x] Setting `SepidzChannelMap` (defaults, validation, UI listing the seen methods).
- [x] Report view «فروش کالا به تفکیک کانال».
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria:**
- Given one Sepidz day with invoices in اسنپ فود and سالن, when the fetch runs, then the channel table has per-item rows per method, the totals equal that day's `SepidzItemSales`, and the report shows them under the mapped ERP channels.

## Implementation Notes

- **Client:** `SepidzClient.PathInvoiceSales` / `PathInvoiceItemSales` (POST, allow-list now 11 endpoints), generic `PagedAsync` with the `BuildItemSalesFilter` body, page 100, max 200 pages. `ISepidzClient` gained `GetInvoiceSalesAsync` and `GetInvoiceItemSalesAsync`.
- **Line formula (live finding 2026-11-17):** on the line report `TotalPrice` is after the line discount and includes add-ons (`AdditiveAndDescription`), while invoice-level discount is in `TotalDiscount` only. Gross = max(`UnitPrice × Quantity`, `TotalPrice`); net = gross − `TotalDiscount`. With this, 1405/08/23 and 1405/08/25 matched `SepidzItemSales` exactly for all 9 branches; 1405/08/24 had one branch off by 1 unit (the two Sepidz reports differ), surfaced by the parity warning.
- **Fetch:** inside `SepidzItemSalesService.FetchRangeAsync` (same login, day loop and branches; manual and nightly). Per day after item sales are saved: invoices + lines per branch → `SepidzChannelAggregation.Aggregate` → `UpsertChannelDayAsync` (delete + insert per branch-day in one transaction). Channel failure for a day = warning only; item sales of that day stay saved and old channel rows stay. Orphan lines → «نامشخص» + warning; parity per branch-day (qty ±0.001, net ±1 rial) → warning.
- **Entity/migration:** `SepidzItemChannelSale`, table `dbo.SepidzItemChannelSales`, migration `20261117095409_SepidzItemChannelSales` (additive).
- **Setting:** AppSettings key `SepidzChannelMap` (JSON `{Methods:[{Title,Channels}]}`), defaults in code until first save; corrupt JSON → defaults. Title matching via `SepidzBranchMatcher.Normalize`. «نامشخص» cannot be mapped.
- **API:** `SepidzChannelSalesController` — `GET /api/sepidz-channel-sales` (report; Admin/Finance/Viewer), `GET /map` (all three), `PUT /map` (Admin/Finance).
- **UI:** nav «گزارش‌ها ← فروش کالا به تفکیک کانال» (`data-v="chsales"`), `wwwroot/pricing/js/chsales.js`: KPIs with parity vs item sales, totals per ERP-channel set (no double count for مشترکین), methods with item drill-down, missing-channel days, editable mapping table.
- **Nightly backfill** is still driven by days missing in `SepidzItemSales`; days fetched before install need one manual re-fetch to get channel rows (DEPLOY.md).

## Plan Change Log

- 2026-11-17: line gross formula changed from `TotalPrice` to max(`UnitPrice × Quantity`, `TotalPrice`) after the live parity check (see Implementation Notes).

## Review Triage Log

### Pass 1 (2026-11-17)

**Verdict counts:** high 0, medium 6, low 14, false 2, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Channel DB upsert outside try → whole fetch aborts; stale tracked entities | medium | patch | Wrap, rollback, ChangeTracker.Clear, warn |
| 2 | Nightly never retries a day whose channel part failed | medium | patch | Re-fetch recent days missing channel rows |
| 3 | ReportAsync loads up to 366 days of rows in memory | medium | patch | SQL GroupBy |
| 4 | Title key Ordinal vs normalized mapping vs CI collation → unique-index throw | medium | patch | Normalize key |
| 5 | Negative-quantity gross wrong; non-numeric parse; Quantity null fallback | medium | patch | Min for returns; TryParse |
| 6 | Paging stops early without TotalPage / short pages | medium | patch | Page until empty/full |
| 7 | InvalidLines never surfaced | low | patch | Warning |
| 8 | Duplicate invoice codes silently first-wins | low | patch | Conflict warning |
| 9 | Map JSON case-sensitive; null Channels → 500 | low | patch | Case-insensitive; null-safe |
| 10 | Corrupt map silently reverts with misleading text | low | patch | Log + message |
| 11 | First-save race; 200-entry limit from UI | low | patch | Retry; send configured/mapped only |
| 12 | Second index doesn't fit its query | low | patch | (SaleMethodTitle, SaleDate) |
| 13 | Missing channel days per date, not per branch-day | low | patch | Per pair |
| 14 | branchId <= 0 treated as all | low | patch | 400 |
| 15 | Literal «نامشخص» method merges with orphans | low | patch | Rename |
| 16 | UI: stale KPIs on failure, branch select, loadMap race, updatedAt | low | patch | UI fixes |
| 17 | Map save concurrency (last-writer-wins) | low | reject | Rare admin setting; updatedAt now shown |
| 18 | No way to remove stale methods / pre-add | low | reject | Unused methods are harmless; mapping applies when they appear |
| 19 | Invoice Status unused (returns) | low | reject | IncludeCancelled=false already filters; returns handled by sign |
| 20 | Test gaps in client parsing | low | patch | Tests (with #5/#6) |
| 21 | Migration Designer/snapshot missing from diff | false | reject | Excluded from the review diff on purpose |
| 22 | DEPLOY plan path | false | reject | Plan copied to docs/plans |

## Verification

- 2026-11-17: `dotnet test NSShemroonPricingApp.slnx` → 1425 passed, 1 known skip (new: `SepidzChannelSalesTests`, 14 cases + endpoint/role test). `ErpStatusReportTests.ViewerSeesRunningStatus_WhileComputing` failed once under load and passed on rerun (timing).
- Live (local app, real Sepidz read-only): fetched 1405/08/23–25; report and mapping page checked in the browser, phone width without horizontal scroll.

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild96\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local: fetch one recent day from real Sepidz (read-only) and compare channel totals with the «مرور فروش» report.
