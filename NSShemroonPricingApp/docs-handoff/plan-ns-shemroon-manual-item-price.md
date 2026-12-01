---
title: 'قیمت دستی کالا در فاکتورها (manual item / line price)'
type: 'feature'
ticket: ''
created: '2026-10-24'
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

**Problem:** In the pricing panel, a transfer or SM-/CC- row is blocked («مسدود») when a line has no price: a BOM-less product, an item missing from the snapshot, or no price for the method. The manual-invoice picker greys such items out. Users can't add a price, and can't correct a computed one.

**Approach:** Let users enter a manual unit price (ریال per the item's base unit). When entering it they choose one of:
- «فقط برای این فاکتور»: a one-off line price.
- «ذخیره برای کالا»: stored per item (PFA) with an effective date, and used by every later invoice (transfer goods, SM-, CC-, manual, nightly auto-issue) until it is changed or removed.

It works both to fill a missing price and to override a computed one (avg, last, BOM). Lines priced this way are marked «قیمت دستی».

Human decisions, 2026-10-24:
- scope = both, chosen at entry time;
- missing price and override = both;
- roles = Admin, Finance and Warehouse.

## Boundaries & Constraints

**Always:**
- **Additive only:** new table(s), new nullable column(s), new endpoints, files and nav item.
- **Precedence:** line override → active item manual price with the latest `EffectiveFrom ≤ invoice price date` → snapshot price for the method.
- **Markup** applies on top of the manual base price, the same as today.
- **Audit:** record who and when on every manual price, plus an optional note.
  - Changing an item price creates a new row (history kept).
  - Removing it deactivates the row (with who and when) and never hard-deletes.
- **Every invoice line** stores its price source («قیمت دستی» shown in the preview, invoice view and print, and Excel).
- **Roles:** Admin, Finance and Warehouse may set or remove manual prices; Viewer may not.
- **Validation:** price > 0 and ≤ 10^12; required date.
- **Non-price blocks stay blocked:** unit conversion missing, PFA not in ERP, more than 300 lines, no snapshot for the period.

**Never:**
- Rename or remove existing columns, tables, files, URLs or JSON fields.
- Edit already-issued invoices; the fix path stays cancel + reissue.
- Feed manual prices into `PricingEngine`, the snapshots, Kardex or the BOM roll-up.
- Write to ERP.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Fill missing (item) | Transfer blocked by «قیمت ندارد» for PFA X; the user saves an item price for X effective ≤ the transfer date | The transfer re-evaluates as Pending; issue uses the manual price and the line source is «قیمت دستی» | — |
| Fill missing (line) | The same, but with «فقط این فاکتور» | The issue request carries the override; that invoice uses it; the next transfer with X is still blocked | No override for a blocked line → stays blocked |
| Override computed | X has a snapshot price; an item manual price is effective | The manual price wins from its date on; earlier-dated invoices use the snapshot | — |
| Not in snapshot | PFA absent from the snapshot, but has a manual price | Priced; code, title and unit come from the manual-price row or ERP issuance data | Missing title/unit → «واحد/عنوان نامشخص» block |
| Effective date | Item price effective 1405/08/10 | A 1405/08/05 invoice ignores it | — |
| Change / remove | A new price, or deactivate | The latest active row is used; history is listed; deactivate falls back to the snapshot | Viewer → 403 |
| Manual invoice | A greyed picker item; the user adds a price | The item becomes selectable and the line is marked | Price ≤ 0 or > 10^12 → 400 |
| Issued invoice | An existing Active invoice | Unchanged | — |

</frozen-after-approval>

## Code Map

- `Application/Invoices/InvoiceService.cs`:
  - `UnitPriceOf(item, method)` :324 is the choke point. Add a resolver: line override → item manual → snapshot.
  - `BuildLines` :289 throws when the PFA is not in the snapshot (:298) or has no price (:300).
  - `CreateAsync` :140 (manual) and `CreateFromTransferAsync` :213 (issue for transfer, SM and CC) both use an exact-date snapshot.
  - `PickerAsync` :447 duplicates the price ternary at :465 and sets `Selectable` and `Reason`.
  - `CreateInvoiceLine` :32-41 needs an optional `UnitPrice` override (additive).
- `Application/Invoices/TransferInvoiceService.cs`:
  - `PriceAsync` :761 is the preview (snapshot ≤ day, `PriceWarning` :781).
  - `PriceRowAsync` :824-928 handles the block reasons :866-870, the unit conversion `ToBaseUnitAsync` :877 and the draft :912.
  - Issue: `IssueRowsAsync` :503-543 and the markups `TransferMarkup` :127 / `MarkupOf` :450. Mirror these for per-row price overrides in the issue request.
- `Domain/Entities/InvoiceLine.cs`: add a nullable `PriceSource` ("snapshot" / "manual_item" / "manual_line"), and optionally `ManualPriceId`.
- New entity `ManualItemPrice`: Id, PfaId, Code, Title, Unit, UnitPrice, EffectiveFrom (DateOnly), IsActive, Note, CreatedBy/At, DeactivatedBy/At. Index (PfaId, EffectiveFrom).
- `Infrastructure/Persistence/AppDbContext.cs` :12-24 for DbSets, plus the `Entity<>` config pattern. The migration is `dotnet ef migrations add ManualItemPrices -c AppDbContext -o Migrations --configuration Release`.
- Auth: `RoleAuthorize` and `Roles` in `Domain/Entities/AppUser.cs:37`. Model the controller on `Controllers/OpeningBalancesController.cs` (route `api/manual-prices`).
- UI (`wwwroot/pricing/index.html`, `js/app.js`):
  - Nav button: `data-v` / `data-roles` (index.html:28-31). `show(v)` is app.js:49.
  - CRUD model: openings, app.js:641-706.
  - Item picker: Kardex combobox `#k-q` (app.js:756-800, `/api/kardex/items`).
  - Jalali `.jdate` and `J.jval`. Money helpers: `cur` / `inCur` :1158-1159.
  - Blocked reasons render at app.js:1799; the transfer line view `trViewLines` is at :1876-1906.
  - Picker greyed rows: app.js:1351-1392.
- Tests: `Tests/PricingEngineTests/InvoiceTests.cs`, `TransferInvoiceTests.cs`, `StaffMealInvoiceTests.cs`, `InvoiceMarkupTests.cs`. They use SQLite in memory, `FakeErpReader`, and the `Service(db…)` factories.

## Tasks & Acceptance

**Execution:**
- [x] `Domain/Entities/ManualItemPrice.cs` (new), `InvoiceLine.cs` (`PriceSource`), `AppDbContext.cs` and the `ManualItemPrices` migration -- additive schema.
- [x] `Application/Invoices/ManualPriceService.cs` (new) -- list with history, add, deactivate, and `ResolveAsync(pfaIds, date)` giving the effective map. Register it in DI.
- [x] `InvoiceService.cs` -- a price resolver used by `BuildLines`, `PickerAsync` and `CreateAsync`/`CreateFromTransferAsync`. Support PFAs absent from the snapshot when a manual price exists. Accept optional line overrides and set `PriceSource`.
- [x] `TransferInvoiceService.cs` -- the preview uses the resolver, and per-line preview output shows the source and allows an override. The issue request accepts per-row `{pfaId: price}` overrides, the same as the markups. A row blocked only by missing prices becomes Pending when every missing price is covered.
- [x] `Controllers/ManualPricesController.cs` (new; Admin, Finance, Warehouse) plus the override fields on the transfer issue and invoice create requests.
- [x] `wwwroot/pricing/*`:
  - a «قیمت دستی» page: list, add with the item picker, date, price and note, history, deactivate;
  - an «افزودن قیمت» modal with the «فقط این فاکتور / ذخیره برای کالا» choice, reachable from blocked reasons, transfer preview lines and greyed picker items;
  - the «قیمت دستی» chip in the preview, invoice view, print and Excel.
- [x] Tests -- every matrix row, plus precedence, roles, history and deactivate; the existing invoice tests stay green.

**Acceptance Criteria:**
- Given a transfer blocked only by missing prices, when its prices are saved for the item, then the nightly/auto issue issues it with «قیمت دستی» lines.
- Given a Viewer, when they call any manual-price write, then they get 403.
- Given the full suite, when it runs, then it is green apart from the existing skip.

## Implementation Notes

Built 2026-10-24. 626 tests pass + 1 existing skip (604 before + 22 in `ManualPriceTests.cs`); no pending model changes. Migration `20261024093111_ManualItemPrices` is additive only: a new `ManualItemPrices` table, plus nullable `InvoiceLines.PriceSource` and `InvoiceLines.ManualPriceId`. It applied cleanly on top of the 2026-10-22 handoff `schema.sql`.

Decisions made inside the plan's latitude:
- **Which date applies an item's manual price:**
  - Transfers (goods, SM- and CC-, including nightly) use the transfer day (`SendDate`), not the fallback snapshot day. Otherwise a price saved "effective ≤ transfer date" would not unblock a transfer whose snapshot is an earlier day.
  - Manual invoices and the picker use the chosen price day (`PriceDate`).
- **Same-day changes:** a new item price with the same `EffectiveFrom` as an active row deactivates the older row (who and when recorded). Rows with other dates all stay active, and the latest `EffectiveFrom ≤ date` wins. API: `GET/POST api/manual-prices`, `GET api/manual-prices/items`, `POST api/manual-prices/{id}/deactivate`.
- **Rounding:** manual prices are rounded to whole rial, the same as snapshot prices.
- **«فقط این فاکتور» in a manual invoice:** only offered for items in that day's snapshot. For a PFA outside the snapshot the base unit isn't known (the picker shows the ERP stock unit), so the modal disables it and asks the user to save the price for the item. The server returns «واحد/عنوان نامشخص» if that rule is bypassed.
- **Transfer preview:** quantity is now converted even for lines with no price, so a line override can be totalled client-side. `TransferLinePreview` gains `priceSource`, `priceMissing` and `inSnapshot`. `TransferRow` gains `priceMissingOnly`.
- **Transfer issue request:** gains `prices: {issuanceId: {pfaId: price}}`, accepted from Admin, Finance and Warehouse. «صدور همه» switches to the ids path when line prices are pending, so they are sent too.
- **Where «قیمت دستی» appears:**
  - preview chips, the invoice view and the A5 print (a small tag after the title);
  - Excel: «اقلام» column 16 (with «ناقص»), the title suffix in «ریز فاکتورها» and the branch invoice sheet, and the transfer Excel «ناقص / دلیل» note.
  - No Excel column was added, so existing column positions are unchanged.

## Plan Change Log

## Review Triage Log

**Pass 1 (2026-10-24)**

- **Lenses:** blind-hunter, edge-case-hunter, verification-gap, intent-alignment.
- **Verdicts:** high 0 · medium 4 · low 13 · false 1 · maybe-false 0.
- **Routes:** patch 11 · defer 3 · rejected the rest.

| # | Lens | Finding | Verdict | Route | Evidence / action |
|---|---|---|---|---|---|
| 1 | blind | Warehouse can set a base price but not a markup | false | reject | The human decided roles = Admin, Finance and Warehouse for manual prices (frozen intent). |
| 2 | blind/edge/vgap | A line override in (0, 0.5) passes validation, then rounds to 0 | low | patch | Validate after `Normalize` in `ResolvePrice` / `ValidatePrices` / `CreateAsync`. |
| 3 | blind | Manual invoices use the price date; transfers use the send date | low | reject | A documented design choice (Implementation Notes): transfers must unblock on their own day. |
| 4 | blind | A stored manual-price unit (client-trusted for items outside the snapshot) may differ from the ERP base unit used for the qty | medium | patch | In the transfer build, when the item is outside the snapshot and `man.Unit` ≠ the converted base-unit title, block with a «واحد قیمت دستی با واحد پایه‌ی کالا یکی نیست» reason. |
| 5 | blind | `Kind` is empty for items outside the snapshot on manual invoices | low | reject | Display/report only; the fix needs a new column. |
| 6 | blind | «فقط این فاکتور» keeps no original price or note | low | defer | Who/when exist via the invoice's CreatedBy/At; storing the replaced price needs a column. |
| 7 | blind | Excel prints a generic tag; `InvoicePriceSources.Label` is unused | low | patch | Use `Label(PriceSource)` in the Excel and TransferExcel tags. |
| 8 | blind/edge | Concurrent same-day adds can leave two active rows | low | reject | Pricing is deterministic (Id tie-break); the cost of a filtered unique index is not justified now. |
| 9 | blind/edge | «صدور همه» with any one-off price switches to an ids list that can exceed `MaxIssueIds` | medium | patch | `app.js`: chunk the ids into batches of the maximum. |
| 10 | blind/edge | Unmatched override keys are dropped silently; the default interface method throws | low | reject | The UI generates keys from the same data; there is no other implementer. |
| 11 | edge | The `ItemsAsync` catch filter is too narrow, so a non-ERP exception gives 500 | low | patch | Broaden it to everything except caller cancellation. |
| 12 | edge | `AddAsync` accepts an empty unit or title for an item outside the snapshot | low | patch | Reject with `UnknownMetaReason` (400). |
| 13 | edge | `INV.ov` is stale after a date change | low | reject | Rare; the server returns a clear 400. |
| 14 | intent/edge | In the manual-invoice picker, «فقط این فاکتور» is disabled for items outside the snapshot (only «ذخیره برای کالا») | medium | defer (ask human) | The fix needs line-metadata fields on the create request (new surface). Surfaced to the user for a decision. |
| 15 | vgap | A transfer on a fallback (older) snapshot day with a manual price is untested | gap | patch | Add a test: snapshot D-2, transfer D, manual price from D-1; preview Pending and the issued BaseUnitPrice. |
| 16 | vgap | `TransfersController.Issue` with `Prices` is untested (JSON binding) | gap | patch | Add a binding test beside the markups one. |
| 17 | vgap | The TransferExcel manual tag is untested | gap | patch | Add a test. |
| 18 | vgap | `ItemsAsync` is untested | gap | patch | Add a test: snapshot + catalog, inactive excluded, unit precedence, ERP failure degrades. |
| 19 | vgap | The Detail DTO `manualPrice` / `PriceSource` is unpinned | gap | defer | Cosmetic; as filed. |
| 20 | intent | SM-/CC- are not exercised | gap | patch | Add one staff-meal (BOM-less) manual-price test. |
| 21 | vgap | Conversion now runs before the price check for items outside the snapshot | — | reject | Intentional; it gives a more accurate reason. |

## Design Notes

**Line overrides** are sent only with the issue request; they are not stored before issue, matching the client-side markup preview. The item manual price, by contrast, is persisted, so nightly auto-issue can use it.

**Metadata for PFAs missing from the snapshot:** for transfers, take it from the ERP issuance line (title and unit are already read). For manual invoices, take it from the manual-price row.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild42\` -- expected: all pass (604 before plus the new ones), 1 existing skip.
- `dotnet ef migrations has-pending-model-changes -c AppDbContext --configuration Release` -- expected: no changes.

**Manual checks:**
- In the browser, a blocked transfer becomes issuable after an «افزودن قیمت», and the chip shows on the line.
