---
title: 'NS Shemroon branch app — item lot sizes; branch orders only in multiples of the lot size'
type: 'feature'
ticket: ''
baseline_revision: '081559f2c24c9ec5a0b8f81e0a9fd0f26cd2f6c2'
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

**Problem:** Branches can order any quantity. The central warehouse ships some items only in fixed packs (lots), so orders like 7 when the pack is 5 have to be corrected by hand.

**Approach:**

**Admin page «لات سایز کالاها» (branch-module super-admin):**
- Lists **all items defined in ERP**: the product-feature-applicability catalog, read-only, with name, code, unit, type and category.
- Search, filters, and «فقط کالاهای دارای لات».
- Inline edit of a **lot size** per item, in the item's order unit, as a positive number. Clearing it removes the lot.
- Excel export and import, the same pattern as the existing safety-stock Excel.

**Branch ordering («سفارش از لیست شعبه» and «سفارش از انبار مرکزی»):**
- Quantities must be **multiples of the item's lot size**.
- The page shows «لات N» next to the quantity.
- A non-multiple is **rounded up to the next multiple** automatically, with a short notice. For example, 7 with lot 5 becomes 10.
- The server **rejects** any non-multiple: 400 with the item names and their lots. Nothing saves.
- Items without a lot size behave exactly as today.

User decisions, 2026-11-09. The user had no preference on the follow-up questions, so the recommended defaults were adopted:
- one lot size per item for all branches;
- round up with a notice on the page, and strict server validation;
- applies to normal and central branch orders, not staff meals;
- items without a lot are unrestricted.

## Boundaries & Constraints

**Always:**
- **Additive only:** a new table `branch.ItemLotSizes` (ItemId PK, LotSize decimal(18,3) > 0, UpdatedBy/At) through a new Branch migration; new endpoints; a new page and nav link; new optional DTO fields (`lotSize`) on order item lists. No renames.
- **Who:** only the super-admin edits lots. Branch users only see lots on their order page.
- **ERP:** read-only; the catalog comes from the existing reader used by `BranchItemTypeLookup`/`product-feature-applicabilities` (paged), cached briefly.
- **Validation:** the server checks every saved or changed line in `SaveDraftAsync`, for both list and central sources. The check is `qty / lot` integer within a tolerance of 0.0005, after the existing 3-decimal rounding. Lines already saved in a draft before a lot was set are re-validated on the next save. Approve and send re-check too, so an old draft cannot bypass the rule.
- Persian messages; works at phone width.

**Never:**
- Changing staff-meal ordering, MRP or requirement issuance quantities.
- Writing to ERP.
- Changing existing safety-stock behaviour.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Admin sets a lot | Item X → 5 | Saved; X shows «لات ۵» on every branch's order page | — |
| Admin clears a lot | X → empty | Lot removed; any qty allowed again | — |
| Invalid lot | 0, negative or not a number | 400 «لات سایز باید عدد مثبت باشد» | Toast |
| Branch types a multiple | X qty 10 (lot 5) | Accepted | — |
| Branch types a non-multiple | X qty 7 | The page rounds to 10 and shows a notice | — |
| API sends a non-multiple | qty 7 via the API | 400 `not_lot_multiple` listing X and lot 5; nothing saved | — |
| Decimal lot | lot 2.5, qty 7.5 | Accepted (3 × 2.5) | — |
| Old draft | Draft has X qty 7, then lot 5 is set | Approve/send refused with the same 400 until it is edited | — |
| No lot | Item Y without a lot | Unchanged behaviour | — |
| Central order | Central item with lot 6, qty 6 | Accepted; qty 4 → 400 | — |
| Excel import | Rows with code + lot; some bad | Valid rows saved, bad rows reported per row (same pattern as safety stock) | — |
| Branch user calls the admin API | — | 403 | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Modules/Branch/Application/Services/BranchOrderService.cs`:
  - `SaveDraftAsync` (validation, plus the source 'list'/'central' branches), `ApproveAsync`, `SendAsync`.
  - Item list DTO building: `BuildListDtoAsync`, `GetCentralOrderItemsAsync`.
- `Modules/Branch/Application/Services/BranchItemTypeLookup.cs`: reads `product-feature-applicabilities?ProductType=1|2|3`, cached for 30 minutes. Reuse its reader for the full catalog.
- Safety-stock pattern to mirror for the admin page and Excel:
  - `Modules/Branch/Application/Services/SafetyStockExcelService.cs`, `SafetyStockBulkSaver.cs`;
  - `Modules/Branch/Application/Common/SafetyStock*Dtos.cs`;
  - the controller and page: grep the `safety` endpoints and `wwwroot/branch/*.html`.
- `Modules/Branch/Domain/Entities/`, `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs`, `Migrations/Branch/`: the latest migration is `*_StaffMealOrderSeq`.
- `wwwroot/branch/order.html`: the quantity inputs and render (`renderItems`, the qty input handler), the save payload, and toasts.
- `wwwroot/shared/js/shell.js`: branch nav entries; add the admin page link with SuperAdmin role only.
- Tests: `Tests/PricingEngineTests/BranchOrderTests.cs`, `BranchCentralOrderTests.cs` (fixtures, FakeErp), `EndpointTableTests.cs`.

## Tasks & Acceptance

**Execution:**
- [x] Entity `ItemLotSize` + DbContext + migration `ItemLotSizes`.
- [x] `ItemLotSizeService` (new):
  - catalog read (paged ERP PFAs, merged with saved lots);
  - set/clear single (SuperAdmin);
  - Excel export and import (mirror safety stock).
- [x] Controller `ItemLotSizeController` (`api/branch/ItemLotSize`). Add EndpointTableTests entries.
- [x] `BranchOrderService`:
  - add `lotSize` to the list and central item DTOs;
  - validate multiples in `SaveDraftAsync`, and re-check in `ApproveAsync`/`SendAsync`;
  - the error is `not_lot_multiple` with the item names and lots.
- [x] New page `wwwroot/branch/lotsize.html` + nav link (SuperAdmin).
- [x] `order.html`: show «لات N» per item; round a typed non-multiple up on blur/change with a notice; show the server error on rejection.
- [x] Tests: cover every matrix row with the fake ERP.

**Acceptance Criteria:**
- Given lot 5 on item X, when a branch saves X qty 7 through the API, then a 400 `not_lot_multiple` is returned and nothing is saved. Through the page, 7 becomes 10 and saving succeeds.
- Given the feature ships, when the existing branch order tests run, then they pass unchanged, since items without lots behave as before.

## Implementation Notes

Implemented 2026-11-09 (uncommitted in `NSShemroonPricingApp`):

- **DB:** `branch.ItemLotSizes` (ItemId PK, not identity; `LotSize decimal(18,3)` with check constraint `CK_ItemLotSizes_LotSize_Positive` `[LotSize] > 0`; `UpdatedByUserId`, `UpdatedAt`). Migration `20261109134024_ItemLotSizes` creates the table only. Clearing a lot deletes the row. Applied to the local dev DB; production needs it in the next `schema.sql`.
- **Rule** (`ItemLotSizeRules`, mirrored in `order.html`): exact test in thousandths, `round(qty×1000) mod round(lot×1000) == 0` (see Plan Change Log). Round-up = `ceil(qtyMilli / lotMilli) × lotMilli / 1000`. A lot must be > 0 and still > 0 after 3-decimal rounding (0.0001 → 400). DB only, no ERP.
- **Server validation** (`BranchOrderService.EnsureLotMultiplesAsync`):
  - `SaveDraftAsync` checks every line in the request before the lines are replaced, for list and central orders, so older lines are re-validated too.
  - `ApproveAsync` checks the draft's lines.
  - `SendAsync` checks before building the ERP client and before any ERP call.
  - On failure: 400 `not_lot_multiple`, a Persian message listing each item with its lot and qty, plus an `items` array (`itemId`, `itemName`, `qty`, `lotSize`, `suggestedQty`). `items` is added to the `BranchOrderController` error body only when present, so other errors keep their shape.
- **Catalog:**
  - `BranchItemTypeLookup.ReadTypeRowsAsync` was extracted (same paged call, same options) and is now shared by `ReadAsync` and the catalog.
  - The catalog reads `ProductType=1|2|3` and parses id, title, code, unitTitle, categoryId and type. An item listed under more than one type gets no type.
  - Cache: 10 min, or 2 min when incomplete. `?refresh=true` bypasses the cache.
  - ERP reader: the user's own ERP account, else the first active branch profile (same fallback as staff meal). Super-admin has no ERP account.
  - Real PFA rows carry `categoryId` but no title. The title is resolved from `BranchOrderItemListEntries` (by categoryId, then by item); DB only. This resolved 598 of 1,069 live items; the rest show «گروه <id>».
  - Saved lots whose item is not in the read catalog are still listed (`inCatalog=false`) so they can be cleared.
- **Endpoints** (class-level `BranchAuthorize(SuperAdmin)`; branch user → 403):
  - `GET /api/branch/ItemLotSize?refresh=`
  - `POST /api/branch/ItemLotSize {itemId, lotSize|null}`
  - `GET /api/branch/ItemLotSize/excel`
  - `POST /api/branch/ItemLotSize/import-excel`
- **Excel:**
  - Columns: کد کالا (= itemId, as on the order page), کد ERP, نام کالا, واحد, نوع کالا, گروه کالا, لات سایز, توضیح.
  - Import matches on «کد کالا» or «شناسه کالا» plus a column starting with «لات». Persian digits are accepted.
  - An empty lot cell means unchanged; the word «حذف» clears that item's lot (documented in a «راهنما» sheet, a header comment and on the page).
  - When «کد کالا» is empty the row is matched by «کد ERP» through the catalog. When the catalog read is complete, an id not in it is a per-row error and is skipped. Duplicate ids are detected before any other validation. A workbook with no sheet → 400 `invalid_file`; the controller rejects files over 5 MB before opening them.
  - A 409 during import returns the per-row errors already collected with the conflict message.
  - Bad rows (bad id, non-number, ≤ 0, duplicate in the file) are reported per row; valid rows are saved. A non-xlsx file returns 400.
- **UI:**
  - `order.html`: «لات N» tag next to the qty input. A non-multiple is rounded up on `change` (blur/Enter/Tab) with a toast. Rounding also runs before «ثبت موقت» and on «تکرار سفارش». On `not_lot_multiple` the page shows a toast and re-reads the item list to refresh lots.
  - `lotsize.html`: search, type and category filters, «فقط کالاهای دارای لات», inline edit (Enter/blur saves, × clears), Excel export/import. Phone-width card layout.
  - Nav link «لات سایز کالاها» under «مدیریت», SuperAdmin only.
- **Tests:**
  - `ItemLotSizeTests` covers every matrix row with the fake ERP, plus the rule, catalog, Excel round-trip and page text checks.
  - `EndpointTableTests`: SuperAdmin roles for all 4 actions, plus the `ItemLotSize_Routes` table.
  - Existing branch-order tests are unchanged and pass.

## Plan Change Log

- 2026-11-09 (implementation): «add `lotSize` to the list and central item DTOs» is implemented as a `lotSizes` map (itemId → lot, only items that have one) on `BranchOrderItemListDto` and `CentralItemsDto`, not as a per-row field on `BranchOrderItemDto`. Reason: `BranchCentralOrderTests` pins the exact property list of `BranchOrderItemDto`, and the acceptance criterion requires existing tests to pass unchanged. Still additive JSON.
- 2026-11-09: Category titles in the catalog come from the branch order lists, because the PFA endpoint returns only `categoryId`.
- 2026-11-09 (review): the multiple test is exact in thousandths instead of «qty / lot within 0.0005» from the frozen Boundaries. The relative tolerance accepted 5002 for lot 5000 and 10.004 for lot 10. The coordinator asked for this change; the frozen block itself was not edited.

## Review Triage Log

- 2026-11-09 review round 1, all fixed:
  - Tolerance on qty/lot let large lots accept non-multiples → exact thousandths test (server and page).
  - A draft line no longer in any list had no lot on the page → additive `lotSizes` on `BranchOrderDto` (get, list, and action results), merged into `lotFor`.
  - `not_lot_multiple` on the page: one message; `items[].suggestedQty` applied; rest rounded; draft marked dirty; both lot sources reloaded.
  - Concurrent delete in `SetAsync` → 409 `concurrent_save`; import keeps per-row errors on 409.
  - Import: catalog-orphan ids rejected per row, no-sheet → 400, duplicates tracked before validation, «حذف» clears, match by «کد ERP».
  - Import size cap 5 MB.
  - Category titles via DB-side `Distinct`; order lots load only the requested ids.
  - `lotsize.html` updates only the saved row; × works on mousedown.
  - `DEPLOY.md` section for the migration, endpoints and page.
  - New tests: cache, incomplete read, login fallback, no profiles, concurrent clear, import cases, file size, order DTO lots, untouched old line, error body.

### Pass 1 (2026-11-09)

**Verdict counts:** high 1, medium 4, low 10, false 2, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Tolerance applied to qty/lot accepts non-multiples of large lots (5000/5002) on server and client | high | patch | Exact thousandths test on both sides |
| 2 | Draft lines outside both lists never get their lot on the page; every save is rejected | medium | patch | lotSizes on the order DTO |
| 3 | After rejection: duplicate message, stale lots, suggestedQty ignored | medium | patch | Apply suggestions, re-round, mark dirty |
| 4 | Catalog cache/refresh, partial read and login fallback untested | medium | patch | Verification-gap lens, pre-verified |
| 5 | Lot not tied to a unit (ERP unit change silently changes meaning) | medium | defer | Needs a design decision; documented to the user |
| 6 | Concurrent clear/update → 500 | low | patch | 409 |
| 7 | Import: orphan ids, empty workbook, duplicate order, no clear marker, no ERP-code match | low | patch | Per-row errors, «حذف», code match |
| 8 | Import file size checked after load | low | patch | Size cap |
| 9 | Category titles over-fetched; whole lot table per request | low | patch | DB-side distinct; ids only |
| 10 | lotsize.html re-render loses focus; × click lost after edit | low | patch | Row-only update |
| 11 | DEPLOY.md lacks the migration step (branch ordering would fail without the table) | low | patch | Docs |
| 12 | No audit history of lot changes | low | defer | Not asked |
| 13 | JS rounding only text-checked | low | defer | No JS harness; manual preview check |
| 14 | Patch lacks Designer/snapshot | false | reject | Excluded from the review diff on purpose; both files exist and are in the tree |
| 15 | schema.sql not updated | false | reject | schema.sql is produced at handoff time by design (CLAUDE.md); DEPLOY.md patch covers the step |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild63\'` -- expected: all pass, 1 known skip (rerun once if the flaky HIFO model-2 test fails)

**Manual checks:**
- Preview:
  - As SuperAdmin, open «لات سایز کالاها» and check that the catalog loads from ERP (read-only). Set a lot on one item.
  - As Tajrish-Branch, check that «لات ۵» shows and 7 rounds to 10. Do NOT press «ارسال».
  - Clear the test lot afterwards.
