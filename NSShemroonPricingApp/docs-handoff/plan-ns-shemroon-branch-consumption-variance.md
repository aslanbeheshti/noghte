---
title: 'NS Shemroon branch — «انحراف مصرف روزانه» phase 1: per-branch daily variance with layer-1 sales explosion and one confirmed ERP sales issuance'
type: 'feature'
ticket: ''
baseline_revision: '028011f8bec62a0d468708adcac8279298353e58'
created: '2026-11-22'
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

**Problem.** Management wants each branch's daily consumption variance: what the branch should have left versus what it actually counted. They also want it aggregated across branches. The existing «محاسبات فروش ← کاردکس روزانه» explodes BOMs to the last layer and posts no sales issuance, so it does not match the business process.

**Approach (phase 1 of 2).** A new branch page «انحراف مصرف روزانه». The old کاردکس is not touched.

For each branch and day the page runs the user's process as ordered steps:

1. **Step 1, «دریافت فروش سپیدز».** After the branch closes its till, a button fetches that branch's Sepidz sales for the day.
   - It reuses the pricing-side Sepidz item and channel fetch, read-only, for just that day and branch.
   - Branch → Sepidz branch goes through `Branch.ErpFacilityId` / `SepidzBranchMap`. Item → PFA goes through confirmed `SepidzItemMap`.
2. **Step 2, layer-1 explosion.** Each sold product is exploded through **layer 1 only** of its sales BOM: the top-level lines of the chosen BOM; sales-package BOMs are types 3/4.
   - Channel-aware: a line counts for a sale only if the sale's channel set (phase A `SepidzChannelMap`) intersects the line's `salesChannels`. An empty set means all channels. Sales with «بدون کانال» use all lines.
   - **Packaging lines are included:** packaging is a physical branch stock item.
   - Quantities are converted into the item's stock unit, using the ERP conversion rate and the PFA unit factor, the same math as the pricing engine.
   - Products with no confirmed item map or no BOM are listed as warnings and are not posted.
3. **Step 3, «ثبت حواله‌ی فروش».** One button posts **one ERP issuance**, purpose 9 «فروش», from the branch warehouse for that day, **confirmed**: post, then accept.
   - **One per branch per day.** A local record (facility, date, ERP id/reference, status Pending / Unknown / Issued, line hash) prevents duplicates.
   - **Timeout:** status becomes Unknown and the user must check before retrying, following the StaffMeal and requirement write-safety pattern.
   - Once Issued, the sales quantities for that day are locked to what was posted.
4. **Step 4, stock count.** The branch records its end-of-day count in the existing «شمارش انبار» page and confirms it. That already posts the ERP correction adjustment, so ERP stock equals the count.
   - The variance page shows whether a confirmed count exists for the day and links to it.
   - The user decided the order: sales issuance first, then the count.
5. **Step 5, «محاسبه‌ی انحراف».** Per item, the columns are:
   - **موجودی ابتدای روز:** ERP stock as of the start of the day, which is the previous day's closing. After the previous day's count adjustment, this equals yesterday's count.
   - **رسیدهای دریافتی:** confirmed receipts into the branch warehouse that day.
   - **حواله‌های خروج:** confirmed issuances out of the warehouse that day, every purpose except this module's sales issuance. Staff, waste and so on, with a per-purpose breakdown on hover or drill-down.
   - **حواله‌ی فروش:** the posted sales issuance.
   - **موجودی پایان روز (محاسبه):** opening + receipts − issuances − sales.
   - **موجودی شمارش‌شده:** that day's confirmed count.
   - **انحراف از مصرف:** counted − computed closing, in quantity. Where a unit price is available from the latest HIFO/saved price, the amount is shown too; otherwise only the quantity.
   - The result is saved as a snapshot per branch and day. Recalculating is allowed until the day is closed.
6. **Step 6, «بستن روز».** The count becomes the day's closing and therefore the next day's opening. Already true in the ERP through the count adjustment; locally the day is marked closed and its snapshot frozen.
   - **No confirmed count:** opening for the next day is ERP stock for that date, the day shows «بدون شمارش», and no variance is computed (user decision).

**Access**
- A per-branch on/off switch «دسترسی انحراف مصرف» lives in «مدیریت کاربران», on each branch user's profile, the same pattern as «اجازه‌ی ثبت اصلاحات رسید». Default **off**.
- Admin (SuperAdmin), including admin acting as a branch, always has access and can run every step for any branch, by choosing a facility.

**Phase 2 (later):** the admin aggregation of all variances, with a tick per branch to run or collect several branches at once.

**User decisions, 2026-11-22:**
- a new page, old کاردکس untouched;
- layer 1 only;
- the sales issuance by button, confirmed;
- the order: sales issuance → count → variance;
- no count → ERP stock + warning.

## Boundaries & Constraints

**Always**
- **ERP writes:** only the new purpose-9 sales issuance (POST + accept) and the existing count adjustment. Everything else is GET.
- **Credentials:** the branch user's ERP profile; admin runs use the facility's credential resolver, as existing branch services do.
- **Sepidz:** read-only.
- **Additive DB, new Branch migration `ConsumptionVariance`:**
  - `branch.ConsumptionVarianceDays`: facility, date, status Open/Closed, sales issuance id/ref/status/hash, computed at/by, counted-exists flag, warnings JSON;
  - `branch.ConsumptionVarianceLines`: day id, PFA, unit, opening, receipts, issuances, sales, computed closing, counted, variance qty, unit price, amount;
  - `BranchProfile.CanUseConsumptionVariance bit NOT NULL DEFAULT 0`.
  - No renames.
- **Strict reads:** ERP list reads must be complete (`ErpIncompleteListException` → stop, save nothing). Receipts and issuances are counted **confirmed only** (status 2).
- **Idempotency:** a second «ثبت حواله‌ی فروش» for an Issued day is refused; Unknown requires an explicit check or retry.
- Persian UI; works at phone width.

**Never**
- Touching «کاردکس روزانه» or its services.
- Exploding BOMs below layer 1.
- Posting more than one sales issuance per branch per day.
- Fabricating a count.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Explosion | 10 pasta sold via اسنپ‌فود; package BOM 10 food lines on {1-4} + packaging on {1,2,3} | Each line qty ×10, packaging ×10 | — |
| Channel | Same pasta sold via مشترکین {4,5} | Food lines ×n, packaging not included | — |
| Units | Line in grams, stock unit kg | Converted to kg | Missing rate → warning, line excluded |
| No map/BOM | Sold item without a confirmed map | Listed in warnings, not posted | — |
| Post | Step 3 pressed | One purpose-9 issuance, accepted; record Issued with reference | — |
| Duplicate | Pressed again | — | 409 «حواله‌ی فروش این روز ثبت شده» |
| Timeout | ERP times out | Status Unknown; retry blocked until checked | Persian message |
| Variance | Opening 10, receipts 5, issuances 2, sales 8, counted 4 | Computed 5, variance −1 | — |
| No count | No confirmed count | «بدون شمارش»; no variance | Warning |
| Close | Day closed | Snapshot frozen; recompute refused | 409 |
| Access | Branch user with the switch off | Page hidden, API 403 | 403 |
| Admin | Admin picks branch X | Can run all steps | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Reusable branch reads:** `Modules/Branch/Application/Services/DailyLedgerService.cs`: receipts/issuances day readers (~l.304/319), the strict pager `ErpPagedReader` and `ErpIncompleteListException`. Do not modify the service; copy or extract the readers into a shared helper if needed.
- **Dated stock:** `inventory-items/qty/product-feature-applicabily?FacilityId&Date=` (`GetInventoryAsOfDateAsync` in `DailyInventorySnapshotService`). It has no unitId: use the PFA stock unit.
- **Counts:** `InventoryCountService` (`InventoryCountEntry`, unique (FacilityId, WorkingDate, ItemId), `IsConfirmed`) and `InventoryCorrectionService` (posts `adjustments/correction`). Page `wwwroot/branch/count.html`.
- **Sepidz (pricing side):**
  - `Application/Sepidz/SepidzItemSalesService.cs` `FetchRangeAsync` (item + channel);
  - `SepidzChannelSales.cs` (map, `ErpSalesChannels`);
  - entities `SepidzItemSale`, `SepidzItemChannelSale`, `SepidzItemMap`, `SepidzBranchMap`;
  - `Domain/Entities/Branch.cs` `ErpFacilityId`.
  - The branch module must call these through an interface; follow the existing DI patterns.
- **BOM layer 1:** `Application/Common/ErpDtos.cs` (`ErpIngredient` SalesChannels/IngredientType/UnitId, `ErpBom.Type`, `ErpBomTypes`); `Application/Pricing/PricingEngine.cs` (`IsSalesPackageBom` ~l.626, `GroupLines` ~l.607, `ConversionRate` ~l.1071, `UnitBasis` ~l.289); `ChannelCostGroup` in `PricingModels.cs`.
- **ERP write safety:** `IssuanceWriter` (`StrictReferenceNo`, `ExtractErpErrorMessage`); `ErpWriteOutcomeUnknownException` / `IssuanceGuards.IsWriteOutcomeUnknown` (`RequirementCalculationService.cs` ~l.460-505); the StaffMeal Pending/Unknown/Issued state machine (`StaffMeal.cs` ~l.37-96); accept is `issuances/{id}/status/accept` (`IssuanceService.ConfirmAsync`).
- **Per-branch flag:** the `CanEditReceipts` pattern: `BranchProfile`, `UserAdminService`, `users.html`, `AuthService`/`CurrentUserService`, `/api/auth/me`.
- **UI:** a new `wwwroot/branch/variance.html` (+ nav in `wwwroot/shared/js/shell.js`), styled like the other branch pages.
- **Migrations:** `Migrations/Branch/`, the latest is `20261116085415_BranchProfileCanEditReceipts`. Use `--configuration Release` and LF.
- **Tests:** a new `Tests/PricingEngineTests/ConsumptionVarianceTests.cs` with fake ERP and Sepidz. Reuse `IssuanceWriteSafetyTests` and `TransferReceiveTests` fakes.

## Tasks & Acceptance

**Execution**
- [x] Entities, flag and migration.
- [x] Sepidz fetch for one branch-day (reuse); sales per item × channel for the facility.
- [x] Layer-1 channel-aware explosion with unit conversion; warnings.
- [x] Sales issuance writer: purpose 9, post + accept, idempotent state machine.
- [x] Variance computation (reads, columns, snapshot), close day, no-count path.
- [x] Controller, roles and the per-branch flag; `variance.html` with the steps UI and the variance table; Excel export.
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria**
- Given a branch with the switch on, Sepidz sales for the day and a confirmed count, when the user fetches sales, posts the sales issuance and computes the variance, then exactly one confirmed purpose-9 issuance exists with the layer-1 quantities, and the table shows opening, receipts, issuances, sales, computed closing, counted and variance per item, matching the formula.

## Implementation Notes

Implemented 2026-11-22 (uncommitted, on top of 028011f).

- **Schema:** branch migration `20261122094554_ConsumptionVariance` (additive): `BranchProfiles.CanUseConsumptionVariance bit NOT NULL DEFAULT 0`, tables `ConsumptionVarianceDays` (unique FacilityId+Date) and `ConsumptionVarianceLines` (unique Day+Item). Extra columns beyond the plan list: `SalesLinesJson` (the posted lines, locked after Issued), `SalesIssuanceUpdatedAt`, `SalesFetchedAt/By`, `ClosedAt/ByUserId`, `IssuancesByPurposeJson` on lines.
- **State machine:** None → Pending (conditional `ExecuteUpdate` claim, only from None) → POST → Posted (reference saved) → find id by reference → PUT accept → Issued. Added a **Posted** state (draft created, not yet accepted): pressing «ثبت حواله‌ی فروش» again only re-runs the accept, never a second POST. Timeout on POST or accept → Unknown. Explicit refusal on POST → back to None. Pending older than 15 min counts as Unknown (same as StaffMeal).
- **«بررسی در ERP»** (`POST sales-issuance/check`): with a reference → look it up (accepted → Issued, else Posted). Without a reference → list purpose-9 issuances for that facility/day: one → adopt it; several → stays Unknown (409); none → releases the day to None, but only once 2 minutes have passed since the timeout (`check_later` before that).
- **Stale-view guard:** the preview returns `linesHash`; posting with a different hash → 409 `stale_view`, no POST.
- **Sepidz bridge:** new pricing-side `IConsumptionVarianceSource` (`Application/Sepidz/ConsumptionVarianceSource.cs`) plus `ISepidzItemSalesService.FetchBranchesDayAsync` (same fetch core as `FetchRangeAsync`, limited to the facility's mapped Sepidz branches). Explosion input = `SepidzItemChannelSales` rows (item × sale method → channels through `SepidzChannelMap`). Days that have item sales but no channel rows block posting.
- **Explosion:** reads `boms/{date}` (prefers a type 3/4 BOM for the sold PFA, then the newest), `…/{pfa}/boms/{date}/ingredients`, the full `products` and PFA catalogs, branch stock as of the date (to choose between several PFA variants) and unit conversions. Math is the same as `PricingEngine.SumBom`/`UnitBasis`: qty × rate(line unit → product unit) ÷ target PFA unitFactor ÷ sold PFA unitFactor, rounded to 3 decimals.
- **Variance:** opening = `inventory-items/qty/product-feature-applicabily?Date=…T00:00:00`. Receipts and issuances use `&Status=2`, plus a client-side status filter. The module's own sales issuance is excluded by ERP id or reference. Unit price = latest saved HIFO run with RunDate ≤ day (otherwise the latest run) × PFA unitFactor. Compute is refused (409) unless the sales issuance is Issued, except for a day whose explosion has no lines. Close is refused if a count was confirmed after the last compute.
- **Access:** `BranchRoles.MayUseConsumptionVariance` (SuperAdmin, impersonation or the flag), enforced in the service (403 `no_access`). `canUseConsumptionVariance` was added to `/api/auth/me` and to `/api/admin/users`. Toggle in `users.html`; nav item in `shell.js`, hidden unless allowed. SuperAdmin ERP calls use `IFacilityErpCredentialResolver`.
- **Verification:** full suite 1503 passed / 1 known skip. New: `ConsumptionVarianceTests` (34), plus additions to `EndpointTableTests`, `UnifiedIdentityTests` and `UserAdminTests`. Local manual check against the real ERP: GET-only preview for تجریش 2026-11-20 returned 112 lines and 3 skipped products in about 9 s. The page renders at phone width without horizontal overflow. Nothing was posted.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-22)

**Verdict counts:** high 2, medium 10, low 12, false 2, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | BOM/ingredient reads only first page → short sales issuance posted | high | patch | Strict paged read |
| 2 | Check auto-releases Unknown after 2 min → possible duplicate sales issuance | high | patch | Explicit confirm + ≥10 min grace; description match |
| 3 | TryGetInt32 on null/string → 500 | medium | patch | ValueKind guard |
| 4 | SetStatusAsync unconditional → late writer overwrites newer attempt | medium | patch | Prior-status WHERE |
| 5 | Accept retry always PUTs; partial reference lookup = not found | medium | patch | Read status first; Complete check |
| 6 | Check adopts any single purpose-9 issuance; multiple_found blocks forever | medium | patch | Description filter, item compare, admin adopt/release |
| 7 | Close accepts stale snapshot (count/issuance changed after compute) | medium | patch | Stored markers; 409 recompute_needed |
| 8 | Concurrent compute → 500; compute vs close race | medium | patch | Lock/conditional; 409 |
| 9 | Post for today freezes partial sales | medium | patch | confirmToday + UI warning |
| 10 | Non-stock-unit receipt/issuance lines summed unconverted | medium | patch | Convert or null variance |
| 11 | Single-branch fetch makes nightly skip other branches (MissingDays any-branch) | medium | patch | Per-branch missing days |
| 12 | No way back from Closed | medium | patch | Audited SuperAdmin reopen |
| 13 | Day window misses fractional last second | low | patch | Exclusive next-day bound + client filter |
| 14 | Negative sale qty / net ≤ 0 silently dropped | low | patch | Warnings |
| 15 | POST 4xx refusal shown as 502 | low | patch | 400 erp_refused |
| 16 | Central warehouse accepted via API | low | patch | 400 |
| 17 | HIFO price non-deterministic | low | patch | Order by Id |
| 18 | Adopted issuance items may differ from stored lines | low | patch | Store ERP items on mismatch |
| 19 | Default date from browser clock | low | patch | Server today |
| 20 | Excel lacks audit fields | low | patch | Add |
| 21 | Branch fetch writes shared Sepidz tables | low | patch | DEPLOY note (with #11 fix) |
| 22 | Missing tests (real fetch filter, accept paths, stale pending, unitFactor, …) | low | patch | Tests |
| 23 | Repeated full catalog reads, no cache | low | reject | Acceptable for a per-day manual workflow |
| 24 | UI nav/toggle only text-tested | low | defer | No JS runner; server guard tested |
| 25 | Count correction adjustment double-counted in issuances | false | reject | Count posts via adjustments/correction; the variance reads only receipts and issuances |
| 26 | Migration Designer/snapshot and schema.sql missing | false | reject | Excluded from the review diff on purpose; schema.sql built at handoff |

## Verification

**Commands**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild109\'` -- expected: all pass, 1 known skip

**Manual checks**
- Local, against the real ERP and Sepidz: GET only, plus the preview of the explosion. Do NOT press «ثبت حواله‌ی فروش» or confirm a count against the real ERP.
