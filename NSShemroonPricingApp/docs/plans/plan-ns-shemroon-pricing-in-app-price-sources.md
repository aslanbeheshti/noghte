---
title: 'NS Shemroon Pricing App — compute prices in-app from ERP raw documents'
type: 'feature'
ticket: ''
created: '2026-10-04'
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

**Problem:** These findings come from tests against the real NS Shemroon ERP on 2026-10-04.
- `/boms/{date}` returns BOMs with `ingredients: null`, so every BOM looks empty. Each BOM's ingredients must be read per PFA from `product-feature-applicabilities/{id}/boms/{date}/ingredients`.
- `last-purchase-price` returns `fee: -1` even for items with approved purchase invoices.
- The financial kardex is empty for every warehouse, and the ERP has only one financial period (Khordad 1405).
- `inventory-items.averagePrice` is 0.

So both price methods return nothing, even though the raw documents exist:
- approved purchase invoices with fees, linked to warehouse receipts by `inventoryTransactions[].referenceNo`;
- per-item stock movements from `inventory-items/{id}/transactions`, with purpose خرید / انتقال / تولید / انبارگردانی and in/out signs;
- BOM ingredients.

**Approach:** Compute both methods inside the app from these raw documents, for raw PFAs at the reference (central) warehouse 1044:
- **Last price** = the latest approved purchase invoice line on or before the base date.
- **Moving average** = a walk over the item's stock movements.

Fix the BOM ingredient reading. Semi-finished and finished pricing (BOM roll-up), snapshots, invoices and the UI stay as they are.

## Boundaries & Constraints

**Always:**
- ERP stays read-only: GET calls plus `POST /auth`.
- Only approved purchase invoices (`status == 2`, «تایید شده») count. Other statuses are ignored.
- **Last price per PFA** is the line fee of the latest approved invoice by `date` up to the base date, with ties broken by higher invoice id. The fee is converted to the PFA's base unit: the line `unitId` is converted to the product unit, then `UnitBasis`. There is no fallback to the ERP endpoint.
- **Moving average per raw PFA at the reference warehouse.** Walk that inventory item's transactions in order (`occuredOn`, then `creationDate`) up to the base date, starting from Q = 0 and A = 0. The **reporting month** is the Jalali month of the base date. The walk is continuous from the first transaction, so each month starts from the previous month's closing Q and A (the human chose monthly; carry-forward makes it the same as continuous). For each transaction:
  - **Inflow «انبارگردانی» (stocktake):** valued at the imported opening fee for that PFA. If there is none, use the fee of the first approved purchase after it, with the warning «فی انبارگردانی از اولین خرید».
  - **Inflow «خرید» (purchase):** valued at the fee of the approved invoice line whose `inventoryTransactions` contains this transaction's `referenceNo` (same PFA). If there is none, use the latest approved fee for that PFA on or before the transaction date, with the warning «رسید بدون فاکتور تأییدشده». If there is no fee at all, use the current average, with a warning.
  - **Inflow «تولید» (production) or «انتقال» (transfer in), or any other inflow:** valued at the current average. Q increases and the average is unchanged.
  - **Outflow (any purpose):** A −= qty × (A/Q, or 0 when Q ≤ 0); Q −= qty. When Q ≤ 0 before an inflow, after that inflow A = Q × that inflow's unit cost. This is the same rule as the opening-balance recompute.
  - **Result:** A/Q when Q > 0. Otherwise fall back to the last inflow unit cost, with the zero-stock warning.
- **Opening-balance import** becomes "the opening fee of the first stocktake". Rows are keyed by (reference facility, PFA via product code). Only the fee is used; ERP supplies the quantity. The import page no longer needs an ERP financial period. The template lists the raw PFAs whose first transaction is a stocktake and which have no imported fee.
- **Performance:** fetch each approved invoice's detail at most once. Cache the lines in SQL Server by invoice id, and re-fetch only invoices that are new or whose `status` or `lastModified` changed. Transactions are fetched once per needed raw PFA per run, with the existing concurrency cap of 6.
- The ERP financial-kardex path stays in the code behind the setting «منبع قیمت» = ERP. The default is «محاسبه داخل اپ».

**Never:**
- No calls to ERP write or calculation endpoints.
- No change to the semi-finished and finished BOM roll-up formula, the invoice rules, or the snapshot schema (adding columns is not needed).

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| BOM ingredients | `/boms/{date}` items with `ingredients: null` | Ingredients are read per PFA and costs roll up | Ingredient read fails for one PFA → that row is marked incomplete, with a warning |
| Last price | Two approved invoices on 07/01 @ 100 and 07/05 @ 120. Base date 07/04 | 100 | — |
| Last price, unapproved | The latest invoice is not approved | Ignored | — |
| Last price, unit | Line in grams, PFA in kg (rate 1000) | The fee is converted per kg | Missing conversion → rate 1 plus the phase-1 warning |
| Spinach walk | Stocktake 18 (imported fee 50), purchase 10 @ 60 (invoice-linked), transfer out 10 | Q = 18 → 28; A = 900 → 1500; outflow removes 10 × 53.57. Average ≈ 53.57 | — |
| Stocktake without import | Stocktake 18, then the first approved purchase @ 60 | Stocktake valued at 60 | Warning «فی انبارگردانی از اولین خرید» |
| Receipt without invoice | Purchase receipt with no linked approved invoice | Valued at the latest approved fee before it | Warning |
| Production or transfer inflow | Inflow «تولید» or «انتقال» | Q increases; the average is unchanged | — |
| Negative then inflow | Q ≤ 0, then purchase 10 @ 100 | Average 100 | — |
| Invoice cache | Second run, nothing changed | No invoice detail calls | — |
| Source = ERP | Setting switched to ERP | Phase-1 kardex and endpoint behaviour, unchanged | — |

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `Infrastructure/ErpClient/ErpReader.cs`, `Application/Interfaces/IErpClientReader.cs`, `Application/Common/ErpDtos.cs`:
  - Add `GetBomIngredientsAsync(pfaId, date)`.
  - Add `GetPurchaseInvoicesAsync()`, which is paged. Its fields are id, date, status and lastModified (check the field names against the real response with the dev tool).
  - Add `GetPurchaseInvoiceAsync(id)`, which returns items (`productFeatureApplicabilityId`, `qty`, `unitId`, `fee`) and `inventoryTransactions[{inventoryTransactionId, referenceNo}]`.
  - Add `GetInventoryItemTransactionsAsync(inventoryItemId)`, which returns `inventoryItemTransactionType` (+1/−1), `purpose`, `referenceNo`, `occuredOn`, `creationDate`, `qty` and `remaining`. The inventory item id comes from `inventory-items?FacilityId=&ProductFeatureApplicabilityId=`.
- `Application/Pricing/PricingEngine.cs`:
  - `ComputeMovingAverage` / `RawCost` / `CollectPfa` / `PrefetchAsync`: plug the new sources in behind an `IPriceSource` abstraction (ERP vs App).
  - `RecomputeFromOpening` has the negative-stock rule to reuse.
  - The `Ingest` BOM handling needs per-PFA ingredients.
- `Application/Pricing/OpeningBalanceService.cs`, `Controllers/OpeningBalancesController.cs`, the UI view `v-openings`: rekey to (facility, PFA). Drop the period requirement in App mode.
- `Controllers/DevErpController.cs` (dev-only raw ERP GET, Admin): use it to verify real response shapes. Keep it.
- `Infrastructure/Persistence/AppDbContext.cs`: new `PurchaseInvoiceCache` and `PurchaseInvoiceCacheLine` tables, plus a migration.
- `Application/Common/PricingSettings.cs`: add `PriceSource` (`app` | `erp`, default `app`).
- Real data samples for tests: PFA 1001037 (spinach) at warehouse 1044, inventory item 20903; invoice 18656 links referenceNo 1405-01-01-0000010.

## Tasks & Acceptance

**Execution:**
- [x] ERP reader and DTOs -- add the four new reads, with the paging and fatal rules as before.
- [x] `PurchaseInvoiceCache` entities, migration, and `Application/Pricing/PurchaseInvoiceIndex.cs` -- incremental cache refresh. Builds the last fee per PFA by date and a map from referenceNo to (PFA, fee).
- [x] `Application/Pricing/AppMovingAverage.cs` -- the walk described in the constraints, as a pure function plus its warnings.
- [x] `PricingEngine.cs` -- per-PFA BOM ingredients; source switch; app last price and moving average for raw PFAs.
- [x] `PricingRunService.cs` and `NightlyPricingService` -- load the cache and openings in App mode.
- [x] `OpeningBalanceService.cs`, controller and UI -- rekey to the opening fee per PFA; new template.
- [x] Settings UI -- the «منبع قیمت» select.
- [x] Tests -- one per matrix row, plus updates to existing tests affected by the BOM-ingredient change.

**Acceptance Criteria:**
- Given the real ERP (warehouse 1044), when pricing runs for today, then the semi-finished and finished rows have non-empty BOM roll-ups, the raw rows have a last price from approved invoices, and the raw rows have a moving average from their movements.
- Given spinach (PFA 1001037), when its cost tree is opened, then the average matches a hand walk over its transactions.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all pass
- `dotnet ef database update` -- expected: applied

**Manual checks:**
- With the real ERP connection already saved in the dev database: run pricing for today without saving. Spot-check spinach and one BOM product by hand against the dev tool (`/api/dev/erp?path=`).

## Review Triage Log

### Pass 1 (2026-10-05). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Counts: high 0, medium 5, low 12, false 2, maybe-false 2, plus 8 gaps (7 patch, 1 defer). No intent_gap or bad_plan. The intent auditor's points (OB redesign, the price-source setting, an imported fee as an input) are all in the approved plan constraints.

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | Every stocktake inflow uses the imported opening fee, not only the first | medium | patch | `Walk` case PurposeStocktake. Later stocktake surpluses should enter at the current average |
| 2 | `FeePerBase` divides twice when a PFA's unitFactor is not 1 (rate conversion, then `UnitBasis`) | medium | patch | Latent today (all real factors are 1). A line in the PFA unit should be ÷factor; a line in the product unit should be converted only |
| 3 | The invoice cache never re-fetches when lines or receipt links change but the header does not | medium | patch | The signature lacks lastModified in the real ERP. Re-fetch cached details older than 24h |
| 4 | An empty or short invoice list purges the whole cache | medium | patch | `RefreshAsync` removal logic. Skip removal when the list is empty while the cache is not |
| 5 | A non-fatal error on the purchase-invoice list aborts the App-mode run | medium | patch | It should keep the cache and add a run warning |
| 6 | Template first-movement ordering differs from `Walk` (missing OccuredOn) | low | patch | Share one ordering. Direct |
| 7 | The template cannot re-download already-imported fees | low | patch | Include them prefilled, as the old template did |
| 8 | Undated movements are dropped silently | low | patch | Add a warning. Direct |
| 9 | `UseStock` may pick an inactive item over an active one | low | patch | Prefer active. Direct |
| 10–16 | Gaps: InvoicesUnreadable run warning; PriceSource settings round trip; App mode with unitFactor ≠ 1; multi-variant combine; multi-line aggregation and duplicate receipt; raw-array paging; sibling-variant NoEffectBom; ported code-normalisation and Unchecked tests | gap | patch | Pre-verified |
| 17 | Migration DELETE plus rename is not exercised | gap | defer | No migration harness. The dev table was empty |
| 18 | Upgrade switches existing installs to App silently | false | reject | There is no production install yet. App is the human-chosen default |
| 19 | Raw-array break truncates existing callers | false | reject | The real products, PFA and invoice responses are wrapped `{totalItems, items}`, checked through the dev tool |
| 20 | A missing unit conversion still yields a price | low | reject | Consistent with the phase-1 rule (rate 1 plus a warning) |
| 21 | Snapshot does not record the price source | low | reject | Needs a schema change. Not in the intent |
| 22 | Truncated transaction history at the page cap | low | reject | 100k movements per item is unrealistic |
| 23 | Import accepts ineffective fees; list status at today's BOMs | low | reject | Informational. A guard adds branches |
| 24 | ERP call volume per run (≈150 ingredient calls + ≈2 per raw PFA) | low | reject | Within the cap of 6. To be measured in the real-ERP check |
| 25 | Mixed-unit largest qty; double warning; hidden variant warnings; comma in refNo; omitted template rows | low/maybe-false | reject | Rare or cosmetic |

- Pass 1 outcome: all patches applied. Orchestrator re-verification: build has 0 warnings, 142 of 142 tests pass, migration applied. Real-ERP run for 2026-10-05 (not saved; nightly temporarily disabled in the dev DB): 946 rows in 6s.
  - Semi 97: 86 priced, 69 incomplete. Final 407: 60 priced. Raw 442: 146 priced.
  - Hand check: the سس آنتروکوت BOM line sum (1,590,000+161,250+195,477+58,200+31,250) = 2,036,177 equals its last price. Spinach is 3,060,000.
  - Data findings for the human: final products (code 5xxxxxx) have no BOMs in the ERP. ERP ProductType 3 mixes final, semi and consumables, so classification by type is wrong.
