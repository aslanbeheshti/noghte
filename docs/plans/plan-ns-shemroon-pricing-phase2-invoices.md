---
title: 'NS Shemroon Pricing App — phase 2: branch invoices'
type: 'feature'
ticket: ''
created: '2026-10-03'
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

**Problem:** Goods sent from the central kitchen to the branches have no invoice priced at cost. Phase 1 saves daily price snapshots, but nothing turns them into a printable, numbered branch invoice.

**Approach:** Add branch invoices to `NSShemroonPricingApp`, using the prototype's «صدور فاکتور» and «فاکتورهای صادرشده» pages with the same look:
- The user picks a branch, a send date, a saved price snapshot and a method (last purchase price or moving average), then adds lines.
- Saving stores an immutable invoice in SQL Server. Its number is unique and assigned by the server.
- Invoices can be printed on A5, listed, cancelled and exported to Excel.
- A new Warehouse role issues invoices.

## Boundaries & Constraints

**Always:**
- Unit prices are copied from the chosen `PriceSnapshotItem` at save time and stored on the line. A later re-save of that snapshot never changes an existing invoice.
- Totals and unit prices are computed on the server. Client values are ignored.
- The invoice number is unique and assigned in a DB transaction. A unique index plus a retry prevents duplicates under concurrent saves.
- Amounts are stored in rial. Display and Excel follow the currency setting (toman = ÷10), the same as phase 1.
- Every endpoint is role-tagged. The global explicit-auth filter stays.
- Dates are Tehran dates, shown in Jalali.

**Never:**
- No ERP writes. The invoice does not create any document in the ERP.
- No editing of a saved invoice. Correct a mistake by cancelling it and issuing a new one. Cancelled invoices keep their number.
- No hard delete of invoices.
- No snapshot schema change and no change to how semi-finished and finished rows are priced. The only engine change is to add raw-material rows (see Decisions).
- No blocking or capping by stock. Stock is shown for information only.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Happy path | Branch, send date, snapshot, method, 3 lines with qty > 0 | The invoice is saved with number `yyMMdd-001` (Jalali issue date), the line prices come from the snapshot, and the total equals Σ round(unit × qty) | — |
| Second invoice same day | One already exists today | `yyMMdd-002` | — |
| Concurrent saves | Two saves in the same second | Two distinct numbers | Unique index violation → retry, up to 3 times |
| Line with no price | The chosen method's price is null for that item | Save rejected | Persian 400 naming the item |
| Incomplete price | The item's price is flagged incomplete | Allowed. The line is marked «ناقص» on screen and in print | — |
| Qty ≤ 0 or empty | — | The line is ignored. If no valid line is left, save is rejected | 400 |
| Unknown item | The PFA is not in the chosen snapshot | Rejected | 400 |
| Snapshot replaced later | The snapshot for the price date is re-saved | Existing invoices keep their stored prices | — |
| Cancel | An active invoice, cancelled by an allowed role | Status Cancelled; who and when are stored; it stays in the list, shown struck through | A second cancel → 409 |
| Unauthorized | A role without access calls issue or cancel | 403 | — |
| Item picker | Central (= reference) warehouse stock at the send date | It lists the active ERP inventory items with `onHandQty > 0` (semi-finished, finished and raw). Each item shows its stock and its snapshot price for the chosen method. An item with no price in the chosen snapshot is shown but cannot be selected. | ERP down → Persian error. The picker is empty and issuing is blocked |
| Qty above stock | Qty > the `onHandQty` shown | Allowed. The row is highlighted, and the stock at issue time is stored on the line | — |
| Raw-material rows in snapshot | Pricing run | The snapshot also has one `Kind=raw` row per raw PFA in central stock or used in a BOM. Last price = that PFA's fee ÷ unitFactor. Average = the product's moving average from the kardex | Missing prices produce the same warnings as phase 1 |
| Print | Any listed invoice | A5 portrait page matching the prototype layout, amount in words, and a «باطل شده» stamp if cancelled | — |

## Decisions (2026-10-03)

- **Items:** an invoice's items come from the central warehouse's stock. This is the reference warehouse in Settings, read with ERP `GET /inventory-items?FacilityId={ref}&IsActive=true&Date={sendDate}`. Raw materials are included, so the daily snapshot now also stores raw-material rows.
- **Stock:** stock is only displayed. A quantity above stock is allowed; the row is highlighted and the stock is stored on the line.
- **Branches:** Admin picks ERP facilities as branches in Settings and can add manual ones. They are stored in a `Branch` table.
- **Roles:**
  - Warehouse (new): issue, print and list invoices.
  - Finance: list, print and cancel.
  - Admin: everything.
  - Viewer: no access to invoices.
- **Price date:** defaults to the latest snapshot on or before the send date. The user can change it.
- **Method:** chosen per invoice (last purchase price or moving average).
- **Print texts:** the same as the prototype.
- **Incomplete prices:** an item whose price is incomplete is allowed but flagged «ناقص». An item with no price is not allowed.
- **Plan size:** kept as one unit (about 2200 tokens).

</frozen-after-approval>

## Code Map

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.
- `Domain/Entities/AppUser.cs` `Roles`: add `Warehouse` to `All`. `UsersController` validates against `Roles.All`. The role list in `app.js` (`roleOptions`, `roleLabel`) is hard-coded and needs updating.
- `Infrastructure/Persistence/AppDbContext.cs`: follow the pattern of the `PriceSnapshot` entity configuration (max lengths, precision 18,2, cascade).
- `Infrastructure/Auth/RoleAuthorizeAttribute.cs`, `CurrentUserAccessor.Get`: reuse as is.
- `Application/Common/TehranTime.cs` (`Today`, `ToJalali`, `JalaliMonthLabel`) and `Application/Services/ExcelExportService.cs` (`CurrencyDivisor`, the RTL ClosedXML pattern): reuse.
- `Application/Services/SettingsService.cs` and `PricingSettings`: settings are key/value via reflection. A new property becomes a setting with no schema change.
- `Controllers/SettingsController.cs:85`: test-connection already reads ERP facilities. Reuse `IErpReader.GetFacilitiesAsync` for branch selection.
- `Controllers/HistoryController.cs` `snapshots` endpoint: lists snapshot dates. Reuse it, or add a role-wide equivalent for the invoice price-date dropdown.
- `wwwroot/index.html`, `js/app.js`, `css/app.css`:
  - nav buttons use `data-roles`, views are `v-<name>`, and `money()` handles the currency;
  - port `#v-invoice`, `#v-invoices`, the `.inv` A5 CSS, `@page`/print rules, `numToWords` and `invoiceHtml` from the prototype (`Downloads/ns-shemroon-pricing.html` lines 104-150, 202-264, 666-735).
- `Tests/PricingEngineTests`: the SQLite in-memory pattern is in `PlatformMatrixTests`, and the role reflection pattern exists there too.

## Tasks & Acceptance

**Execution:**
- [x] `Application/Interfaces/IErpClientReader.cs`, `Infrastructure/ErpClient/ErpReader.cs`, `Application/Common/ErpDtos.cs` -- add `GetInventoryItemsAsync(facilityId, date)`. It calls the paged `inventory-items` with `FacilityId`, `IsActive=true` and `Date`, and maps id, pfaId, productId, titles, `onHandQty`, unit, `unitFactor` and `categoryTitle`. The fatal / non-fatal rules are the same as phase 1.
- [x] `Application/Pricing/PricingEngine.cs` -- after the BOM targets, add `Kind=raw` rows. There is one row per raw PFA: the union of the PFAs in central stock (when a reference facility is set) and the leaf PFAs used in BOMs.
  - It reuses the existing `RawCost` logic per PFA: last price = that PFA's fee, then `UnitBasis`; average = the product's moving average.
  - The prefetch also covers these.
  - Semi-finished and finished rows are unchanged.
  - Rows sort semi → final → raw.
- [x] `wwwroot/js/app.js`, `index.html` -- add the «ماده اولیه» option to the pricing and history type filters.
- [x] `Domain/Entities/{Invoice,InvoiceLine,Branch}.cs`, `AppDbContext.cs`, `Migrations/*_Invoices.cs` -- the schema:
  - `Invoice`: unique Number; IssueDate, SendDate, BranchId and the BranchTitle snapshot; PriceSnapshotId and PriceDate; Method; Note; Total; Status; CreatedBy/At; CancelledBy/At; CancelReason.
  - `InvoiceLine`: PfaId, Code, Title, Kind, Unit, Qty (18,3), UnitPrice, LineTotal, Incomplete, StockAtIssue (nullable 18,3).
  - `Branch`: Title; ErpFacilityId (nullable); IsActive.
- [x] `Domain/Entities/AppUser.cs` -- add the `Warehouse` role.
- [x] `Application/Invoices/InvoiceService.cs` -- create (validation, server-side pricing, numbering with retry), cancel, query, get.
- [x] `Controllers/InvoicesController.cs` -- the invoice endpoints: `POST`, `GET` (filters: from/to send date, branch, status), `GET {id}`, `POST {id}/cancel`, `GET excel`, `GET price-dates` (snapshot dates), and `GET picker?sendDate=&priceDate=&method=` (central stock at the send date, joined by PfaId with the snapshot prices).
- [x] `Controllers/BranchesController.cs` -- list branches for all invoice roles. Admin CRUD covers adding manual branches, importing selected ERP facilities, and deactivating.
- [x] `Application/Services/ExcelExportService.cs` -- invoice export: a summary sheet plus a lines sheet, with Jalali dates and the currency divisor.
- [x] `wwwroot/index.html`, `js/app.js`, `css/app.css` -- invoice and invoices views, an A5 print area, a branches panel in Settings, the Warehouse role in the user form, and role-based nav.
- [x] `Tests/PricingEngineTests/InvoiceTests.cs` -- one test per matrix row (print checked manually).

**Acceptance Criteria:**
- Given a saved snapshot and a Warehouse user, when they issue and print an invoice, then the A5 page shows the branch, the dates, the method, the lines, the total and the amount in words.
- Given an invoice list filtered by month and branch, when Excel is exported, then the summary and line sheets contain exactly the listed invoices.
- Given the currency is toman, when an invoice is viewed or exported, then the amounts are ÷10 and labelled تومان.

## Verification

**Commands:**
- `dotnet build NSShemroonPricingApp.slnx` -- expected: 0 errors
- `dotnet test NSShemroonPricingApp.slnx` -- expected: all tests pass, including the new invoice tests
- `dotnet ef database update` -- expected: the Invoices migration is applied

**Manual checks:**
- Preview with the mock ERP: as Warehouse, issue 2 invoices, print preview A5, list, then Excel. As Finance, cancel one. Check the numbers and totals.

## Implementation Notes

- 2026-10-04: the implementation subagent built phase 2. Build: 0 errors, 0 warnings. Tests: 116 of 116 pass (26 new in `InvoiceTests.cs`; existing engine tests now ignore the new raw rows where they asserted a single row). Migration `20261004111759_Invoices` was applied to the dev database; no pending model changes.
- Choices the plan left open:
  - `InvoiceLine.RowNo` was added for line order. `Invoice.PriceSnapshotId` has no foreign key, because re-saving a snapshot deletes and re-inserts it.
  - The number is computed just before the insert; header + lines go in one `SaveChanges` transaction. On a `DbUpdateException` the service checks whether the number now exists, and if so retries (max 3, then 409). A test seam `BeforeInsertForTest` simulates the concurrent save.
  - Issuing (and the picker) reads central stock from the ERP at the send date to fill `StockAtIssue`; if the ERP is down, issuing is blocked with a Persian 502.
  - Stock is converted to the snapshot price unit in one place, `CentralStockService.ToPriceUnit` (onHandQty × unitFactor, mirroring `UnitBasis`). This is an assumption about the ERP's `onHandQty` unit and must be checked against real data.
  - The history page got a new type filter (`kind` query parameter on `api/history` and its Excel), because it had none.
  - The Warehouse role was added to `api/settings/public` so the shell can load the company name and currency.
- Manual check against the mock ERP (now with `inventory-items`): as Warehouse, issued `050712-001` and `050712-002`, checked the A5 preview, and saw no cancel button. As Finance, cancelled 001: the list shows it struck through, the drawer shows the «باطل شده» stamp, and a second cancel returns 409. Excel filtered by branch contained only that branch's invoice. Toman display showed ÷10 with the label. The browser print dialog itself was not opened.
- Dev DB leftovers: 2 invoices (one cancelled; invoices cannot be deleted), branches «شعبه تجریش» (ERP #11) and «شعبه ونک» (manual), a re-saved snapshot for 2026-10-04 with raw rows, and two deactivated test users (`anbar-test`, `fin-test`).

## Review Triage Log

### Pass 1 (2026-10-04). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Counts: high 0, medium 7, low 9, false 0, maybe-false 2, plus 3 verification gaps. No intent_gap or bad_plan. The intent auditor's "R2 stock-driven reading" is the human's explicit decision (see Decisions).

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | The server accepts the same PfaId on two lines | medium | patch | `CreateAsync` neither merges nor rejects duplicates. Only the UI prevents them |
| 2 | A null element in `Lines` gives a 500 | low | patch | `l.PfaId` dereferenced. Direct guard |
| 3 | Stock rows of one PFA with different units are summed raw and converted with the first row's factor | medium | patch | `CentralStockService.Build` groups, then uses `first.UnitFactor` |
| 4 | A fatal error from `inventory-items` aborts the whole pricing run, nightly included | medium | patch | `stockTask` inside `Task.WhenAll`. Stock only adds raw rows, so it should only warn |
| 5 | Stocked PFAs with no BOM are labelled raw even when their product type is semi or final | medium | patch | Kind hard-coded to `ProductKinds.Raw`. Use `KindOf(product, false)` |
| 6 | Global `@page`/print CSS blanks Ctrl+P on every other view and leaves a stale `#print-area` | medium | patch | `app.css` print rules are unscoped |
| 7 | Quantity "1,000" or "۱٬۰۰۰" is parsed as 1 | medium | patch | `parseQty` treats ',' as decimal or garbage. Strip grouping separators; only '.'/'٫' are decimals |
| 8 | List "sum of active invoices" covers only the first 2000 rows | low | patch | In-memory sum. Compute it in the database |
| 9 | With no snapshot on or before the send date, the select silently keeps the newest later snapshot | low | patch | `app.js` keeps the first option. Leave it empty and show a message |
| 10 | Browser preview uses an unrounded qty; the server rounds to 3 decimals | low | patch | Direct correction |
| 11 | Null `unitFactor`/`productId`/`unitId` in an ERP inventory row gives a JsonException 500 | low | patch | Non-nullable DTO fields. Make them nullable |
| 12 | The central warehouse can be imported as a branch | low | patch | No server check against `ReferenceFacilityId` |
| 13 | Branch rename or reactivate can duplicate an active title | low | patch | `Update` lacks the `Create` check |
| 14 | Gap: class + method RoleAuthorize composition (nearest wins) is untested | gap | patch | Pre-verified |
| 15 | Gap: History `kind` filter and raw ordering are untested | gap | patch | Pre-verified |
| 16 | Gap: branch create, import, reactivate and duplicate rules are untested | gap | patch | Pre-verified |
| 17 | Server accepts a price date after the send date | low | reject | The decision lets the user change the price date. Only the default is constrained |
| 18 | Snapshot missing gives 400 vs 404 | low | reject | Cosmetic |
| 19 | Excel caps and row limits; List vs Excel caps differ | low | reject | Beyond realistic volume |
| 20 | Concurrent branch import gives a 500 | low | reject | Admin-only, rare |
| 21 | `ErpFacilities` HttpRequestException gives a 500 | maybe-false | reject | Depends on whether ErpClient wraps it. Settle by reading `ErpClient.SendWithRetry` |
| 22 | Paging shift or duplicates double-count stock | maybe-false | reject | Requires ERP data changing mid-read |
| 23 | Unknown History `kind`; huge qty overflow | low | reject | Fails harmlessly or loudly |

- Pass 1 outcome: all 16 patches applied. Orchestrator re-verification: build has 0 warnings, 124 of 124 tests pass, no pending model changes, database up to date. Browser check: the invoice list shows 2 invoices, one cancelled; the active sum is correct. Invoice 050712-002 renders in A5 layout with lines × qty = totals (1,116,148 × 4 = 4,464,592) and the amount in words is correct.
