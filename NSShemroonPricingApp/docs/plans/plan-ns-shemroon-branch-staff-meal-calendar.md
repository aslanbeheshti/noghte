---
title: 'NS Shemroon branch app — staff meal weekly calendar (admin assigns, branches order, draft transfer issuance from the staff-meal warehouse)'
type: 'feature'
ticket: ''
baseline_revision: 'NO_VCS'
created: '2026-11-07'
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

**Problem:** Branches have no way to order staff meals («غذای پرسنلی») against a shared weekly menu. Today it is done by hand, outside the app.

**Approach:** Add a new branch-app page «سفارش غذای پرسنلی» with a weekly calendar.
- **Calendar:**
  - Columns are شنبه … جمعه, each with its Jalali date.
  - It opens on the current week, with buttons to move to later (and earlier) weeks.
- **Admin (branch-module super-admin):**
  - For each day, the admin searches the active items of the staff-meal warehouse (pricing setting `StaffMealFacilityId`, default 45 «انبار تولید غذای ایرانی») and assigns one or more dishes.
  - The admin can remove an assigned dish.
  - The admin sees, per day, how many branches have ordered.
- **Branches:**
  - Every branch sees the same calendar: day, date and that day's dishes.
  - A branch selects a day (today or later) and enters the quantity needed for each dish.
  - The system then creates **one draft (موقت) ERP transfer issuance**: source the staff-meal warehouse, destination the branch, purpose 7, date = that day. It uses the branch user's own ERP credentials.
  - The day is then locked for that branch and shows the issuance number.

User decisions (2026-11-07; the user had no preference, so the recommended defaults were adopted):
- Dishes come from the active items of the staff-meal warehouse.
- Several dishes per day; one issuance per branch per day carries all of them.
- Branches can order for today and future days; past days are view-only.
- One issuance per branch per day; after issuing, the day is locked, and corrections are made on the draft in ERP.

## Boundaries & Constraints

**Always:**
- **Additive only (memory feedback-no-breaking-renames):**
  - new tables via a new Branch migration (schema.sql at handoff);
  - new endpoints;
  - a new page and a nav link.
  - No change to existing ordering, MRP, issuance or transfer behaviour.
- **Source warehouse:** the source warehouse id is read from the existing pricing setting `StaffMealFacilityId`, which is the single source of truth. That keeps the pricing «غذای پرسنلی» invoices consistent: issuances from that warehouse to a branch already become staff-meal invoices. If it is 0 or not configured, show a clear Persian error.
- **Duplicate-issuance safety:** one order row per (facility, date) under a unique index, created before the ERP POST. On ERP refusal the row is released so the user can retry. On an unknown outcome (timeout or 5xx) it is marked unknown and the retry is blocked with a message to check ERP, mirroring `BranchOrderService.SendAsync`. After the reference number is obtained, any failure keeps the ref.
- **Who can do what:**
  - Assigning dishes is super-admin only.
  - Ordering is for branch users of their own facility only (`EnsureBranchUserOf`); the super-admin cannot order on a branch's behalf.
  - Dates use Tehran time.
- Reply in Persian. ERP writes happen only in that single issuance POST.

**Never:**
- Approving/finalising issuances in ERP (they stay draft).
- Editing or deleting issued ERP documents.
- Changing pricing staff-meal invoice logic.
- Showing warehouse stock.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Admin assigns | Admin adds dish X to 1405/08/20 | X appears on that day for every branch | — |
| Branch orders | Branch enters qty for the day's dishes (today or future) and confirms | One POST issuances {facilityId: staff-meal wh, destinationFacilityId: branch, purpose 7, date, items}; ref stored; day locked showing the ref | — |
| Zero quantities | All quantities 0 or empty | 400 «حداقل یک غذا با مقدار»; nothing posted | Toast |
| Past day | A date before today | View only; ordering refused 400 | — |
| Already ordered | Same branch and day again | Locked; 400 «already_ordered» with ref | — |
| Day without menu | No dishes assigned | Branch can't order; the day shows «غذایی تعیین نشده» | — |
| ERP refuses | ERP error message | Nothing locked; ERP message shown; retry allowed | Toast |
| ERP timeout / unknown | 5xx or timeout | Day marked «نامشخص — در ERP بررسی شود»; retry blocked | Message |
| Dish removed after order | Admin removes a dish already ordered | The issued order and its lines are unchanged | — |
| Staff-meal warehouse not set | `StaffMealFacilityId` = 0 | Admin search and ordering give a clear Persian error | — |
| Wrong role | A branch user calls the admin assign endpoint; the super-admin calls the order endpoint | 403 | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- `Modules/Branch/Application/Services/BranchOrderService.cs`: the pattern to mirror.
  - `EnsureBranchUserOf`, `EnsureSuperAdmin` (:524).
  - `ErpClientForFacilityAsync` (:564-576), the branch user's ERP client, and for the super-admin the branch-profile credentials via `FacilityErpCredentialResolver`.
  - `ReadCentralItemsAsync` (:579-585).
  - `SendAsync` (:442-512 and later): POST, refused, unknown, sent_not_saved handling.
- `Modules/Branch/Application/Services/BranchInventoryReader.cs:79-168`: `ReadActiveItemsWithMetaAsync(erp, facilityId)`. Reuse it with the staff-meal facility id.
- `Modules/Branch/Application/Services/IssuanceWriter.cs:20-57`: `CreateDraftIssuanceAsync` hard-codes `facilityId = FacilityIds.CentralWarehouse`. Add an overload with an explicit source facility; the existing signature and behaviour stay the same.
- `Application/Common/PricingSettings.cs:64-80`: `StaffMealFacilityId` / `StaffMealFacilityTitle`, read via the existing settings service (`ISettingsService.GetAsync`).
- `Modules/Branch/Domain/Entities/` + `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs`: add new entities `StaffMealMenuItem` (Date, ItemId, ItemName, UnitId, UnitTitle, SortOrder, CreatedBy/At; unique Date+ItemId) and `StaffMealOrder` (FacilityId, Date, Status pending/issued/unknown, ErpReferenceNo, CreatedBy/At, IssuedAt; unique FacilityId+Date) with `StaffMealOrderLine` (ItemId, ItemName, UnitId, UnitTitle, Qty).
- `Migrations/Branch/`: add a new migration `StaffMealCalendar`. The latest is `*_BranchOrderSource`.
- `Modules/Branch/Controllers/`: add a new `StaffMealController` (`api/branch/StaffMeal`, the same routing convention as BranchOrder, whose page base is `/api/branch/BranchOrder`).
- `wwwroot/branch/`:
  - add a new `staffmeal.html`, modelled on the `order.html` look (week grid, RTL, toasts) and using `js/common.js` (apiGet/apiPost);
  - add a nav link wherever the branch nav lists `order.html`;
  - Jalali helpers: reuse whatever `order.html` / common.js uses for Jalali dates.
- Tests: `Tests/PricingEngineTests/BranchOrderTests.cs` and `BranchCentralOrderTests.cs` show the FakeErp, SQLite and user fixtures.

## Tasks & Acceptance

**Execution:**
- [x] Entities + DbContext + migration `StaffMealCalendar` -- Add the tables above, additive only.
- [x] `IssuanceWriter.cs` -- Add `CreateDraftIssuanceAsync(erp, sourceFacilityId, destinationFacilityId, date, items)`. The old method calls the new one with the central warehouse id, so existing behaviour is unchanged.
- [x] `Modules/Branch/Application/Services/StaffMealService.cs` (new) and its interface:
  - `GetWeekAsync(user, weekStart)`: 7 days from Saturday, with Jalali labels, dishes per day, the caller's own order per day (for a branch), and the ordered-branches count (for the admin).
  - `SearchItemsAsync(admin, q)`: active items of the staff-meal warehouse.
  - `AddMenuItemAsync` / `RemoveMenuItemAsync` (admin).
  - `OrderAsync(branchUser, date, lines)`: validates, inserts the pending order (unique), POSTs, stores the ref, and applies the error mapping per the matrix.
- [x] `StaffMealController.cs` -- Endpoints `GET week?start=`, `GET items?q=` (admin), `POST menu` / `DELETE menu/{id}` (admin), `POST orders` (branch). Register in DI; add to the endpoint/role table tests.
- [x] `wwwroot/branch/staffmeal.html` + nav link:
  - Week grid with «هفته‌ی قبل / هفته‌ی جاری / هفته‌ی بعد».
  - Admin: per-day dish chips with ✕ and a search box to add.
  - Branch: per-day dish list; selecting a day opens a qty form with «ثبت و صدور حواله‌ی موقت»; locked days show the issuance number; past days are greyed out.
- [x] `Tests/PricingEngineTests/StaffMealTests.cs` -- Cover every matrix row with the fake ERP, asserting the exact POST body (source = staff-meal facility, purpose 7, date, items).

**Acceptance Criteria:**
- Given an admin assigns two dishes to a future day, when two different branches each order with quantities, then exactly two ERP POSTs are made (one per branch), each with source = `StaffMealFacilityId`, destination = that branch and purpose 7, and each branch sees its own ref on that day.
- Given the feature ships, when the existing branch tests run, then all pass unchanged.

## Implementation Notes

Implemented 2026-11-07 (NSShemroonPricingApp):
- New: `Modules/Branch/Domain/Entities/StaffMeal.cs`, `Application/Common/StaffMealDtos.cs`, `Application/Interfaces/IStaffMealService.cs`, `Application/Services/StaffMealService.cs`, `Controllers/StaffMealController.cs`, `Migrations/Branch/20261107081802_StaffMealCalendar*.cs` (3 new tables only, plus the snapshot), `wwwroot/branch/staffmeal.html`, `Tests/PricingEngineTests/StaffMealTests.cs`.
- Changed (additive): `BranchDbContext` (3 DbSets + config), `IssuanceWriter` (the old overload now delegates to a new one with an explicit source facility; body is unchanged), `BranchModule` (DI), `wwwroot/shared/js/shell.js` (nav link after «سفارش‌گذاری»), `EndpointTableTests` (StaffMeal routes + role checks).
- `StaffMealOrder.SourceFacilityId` was added beyond the Code Map for audit (it holds the StaffMealFacilityId at order time).
- Errors reuse `BranchOrderException`. Matrix codes: `nothing_to_order`, `past_date`, `already_ordered` (400 with the ref), `no_menu`, `not_in_menu`, `erp_refused`, `staff_meal_not_configured`, `forbidden` (403). Unknown outcome → 504 `erp_write_unknown`; a later retry → 409 `outcome_unknown`; a stuck Pending row → 409 `in_progress`.
- Unknown outcome = timeout, transport error, or any non-auth ERP 5xx (not just 502/503/504), plus any unexpected exception. ERP 4xx or an /auth failure = definite failure: the row is released and the error surfaces as 502 `erp_unavailable`.
- Admin item search: the super-admin has no ERP account, so it reads with the profile credentials of the staff-meal facility, falling back to the first configured branch that has an ERP profile. The result is cached for 5 minutes (IMemoryCache).
- Past days are view-only for the admin too (add and remove are refused with `past_date`). This is not in the matrix.

## Plan Change Log

### 2026-11-07 — review pass 1

- **Trigger:** blind and edge lenses found that Pending/Unknown orders can lock a branch-day forever with no in-app recovery. Recovery was possible only through manual SQL.
- **Amended (Tasks, not frozen):**
  - Add a super-admin-only `POST orders/{id}/resolve`: «issued» with the ERP ref after checking ERP, or «release» to delete the row.
  - Treat a Pending row older than 15 minutes as Unknown.
- **Known-bad state avoided:** a stuck day that only DB access can fix.
- **Why patch instead of a loopback:** it is additive and isolated, and the rest of the implementation is sound.
- **KEEP:** the duplicate-issuance protocol (Pending insert before the POST, release on definite refusal, Unknown on timeout/5xx), the source from `StaffMealFacilityId`, snapshots, and the role split.

## Review Triage Log

### Pass 1 (2026-11-07)

**Verdict counts:** high 3, medium 5, low 14, false 0, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | `CreateForBranch` outside the try after the Pending insert leaves an orphan Pending row (day locked) | high | patch | Create the client before the insert |
| 2 | succeeded=false without message, or an empty ref, stored as Issued | high | patch | Mark Unknown |
| 3 | Pending/Unknown rows have no in-app recovery | high | patch + plan change log | Admin resolve endpoint; stale Pending after 15 min |
| 4 | sent_not_saved keeps the ref only in log/toast | medium | patch | Persist via a fresh context |
| 5 | 408/409 treated as definite refusal, so a retry could duplicate | medium | patch | Unknown |
| 6 | Global static lock across the ERP POST | medium | patch | Per facility+date |
| 7 | Release failure still says erp_refused | medium | patch | in_progress message |
| 8 | Limited-scope admin filtering untested | medium | patch | Verification-gap lens |
| 9 | No qty/date bounds; 500 on extreme dates | low | patch | Bounds |
| 10 | Concurrent delete → 500 | low | patch | 404 |
| 11 | Add validates against a 5-minute cache | low | patch | Bypass cache |
| 12 | Admin search fails on the first bad credential | low | patch | Try the next profile |
| 13 | OrderedBranchCount includes Pending/Unknown | low | patch | Separate counts |
| 14 | FacilityId=0 fallback unreachable | low | patch | Remove |
| 15 | UI: stale week race, double remove, qty rounding, reload codes, visibility refresh | low | patch | UI guards |
| 16 | sent_not_saved / seeded Pending / 408 untested | low | patch | Tests |
| 17 | DEPLOY.md lacks the migration | low | patch | Docs |
| 18 | Menu rows lack SourceFacilityId (setting change) | low | defer | Setting rarely changes; ERP refusal catches it |
| 19 | Menu removal racing an in-flight order | low | reject | The order snapshots lines; issuing a dish removed seconds earlier is acceptable |
| 20 | Migration not tested against SQL Server | low | defer | Verified at handoff via schema.sql |
| 21 | Page untested in a browser / real ERP not exercised | low | defer | Manual browser check at verification; one real test order after deploy |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild49\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Preview `ns-shemroon-pricing`:
  - As the super-admin, assign dishes on a future day of the current and next week.
  - As the dev branch user (Tajrish-Branch), see the same calendar and open the qty form.
  - Do NOT confirm an order against the real ERP, because it would create a draft issuance. The POST is verified by tests with the fake ERP.
