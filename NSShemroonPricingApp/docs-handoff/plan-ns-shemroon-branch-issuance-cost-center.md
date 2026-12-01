---
title: 'NS Shemroon branch «ثبت حواله» — required «مرکز هزینه» for staff (4) and consumables (10) issuances'
type: 'feature'
ticket: ''
baseline_revision: 'e0ab42a401a531822ba0e7f785eece59d51a8773'
created: '2026-11-16'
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

**Problem:** In the ERP's own «ثبت حواله» screen, choosing the reason «پرسنلی» or «ملزومات مصرفی» shows a «مرکز هزینه» list, and a cost center must be picked. The branch panel's «ثبت حواله» page (`wwwroot/branch/issuance.html`) has no such field, so issuances registered from the branch panel carry no cost center.

**Approach:**
- On the branch «ثبت حواله» page, when «دلیل حواله» is پرسنلی (purpose 4) or ملزومات مصرفی (purpose 10), show a required «مرکز هزینه» select.
- Its options are read live from the ERP enum `enums/COST-CENTER`, active items only, in ERP order. The branch user can only pick from that list.
- The chosen code is sent to the ERP as `costCenter` (int) in the issuance body.
- For other purposes the field is hidden and not sent.
- The «حواله‌های من» list shows the cost center title for issuances that have one.

**Facts, verified 2026-11-16 by read-only GETs against the real ERP:**
- issuances return `costCenter` (int). Example: 4650 ملزومات مصرفی → 2; staff 4668 → 3.
- `enums/COST-CENTER` returns {code, title, isActive, order}, codes 1–14: مشاعات، تولید، انبار، اداری، مدیریت، جردن، جم سنتر، قائم، نیاوران، باغ فردوس، سعادت آباد، شمرن بورانی، سازمانی، غذای ایرانی.
- `enums/ISSUANCE-PURPOSE-TYPE`: 4 = پرسنلی, 10 = ملزومات مصرفی.

**User decisions, 2026-11-16:**
- the list comes from the ERP and the user only picks from it;
- required for these two reasons.

## Boundaries & Constraints

**Always:**
- **ERP:** read the enum with GET only, the same way purposes and waste-reasons are read.
- **Write:** the only ERP write is the existing `POST issuances` from this page, with `costCenter` added for purposes 4 and 10.
- **Server-side validation** for purposes 4 and 10 (Persian 400 errors):
  - `costCenter` missing → «مرکز هزینه را انتخاب کنید»;
  - `costCenter` not an active code from the enum → «مرکز هزینه معتبر نیست».
  - For other purposes, `costCenter` is ignored and not sent.
- **Enum fails to load:** the page shows a Persian error and the submit button stays blocked for purposes 4 and 10. Other purposes still work.
- **Additive only:** an optional `CostCenter` on `RegisterIssuanceRequest`, a new endpoint `GET /api/branch/Issuance/cost-centers` (same auth as `purposes`), and an additive field on the my-issuances DTO. No renames, no DB change.
- Persian UI; works at phone width.

**Never:**
- Local cost-center tables or settings.
- Changing other issuance writers (staff-meal orders, central orders, MRP).
- Calling ERP writes in tests.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Consumables | purpose 10, costCenter 2, items | The ERP body includes `costCenter: 2`; registered | — |
| Staff | purpose 4, costCenter 6 | Body has `costCenter: 6` | — |
| Missing | purpose 10, no costCenter | Not sent to the ERP | 400 «مرکز هزینه را انتخاب کنید» |
| Invalid | purpose 4, costCenter 99 or inactive | Not sent | 400 «مرکز هزینه معتبر نیست» |
| Other purpose | purpose 7 (transfer) with costCenter 2 | `costCenter` not in the body | — |
| UI toggle | Select purpose 10, then switch to 7 | The field shows, then hides and clears | — |
| Enum down | `enums/COST-CENTER` fails | Error note; submit blocked for 4/10 only | — |
| List | My issuances, one with costCenter 3 | The row shows «انبار» | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **`wwwroot/branch/issuance.html`:**
  - the `#purpose` select (L68-71);
  - `onPurposeChange()` (L284-288), which shows and hides `#destinationCell` / `#wasteReasonCell`. Add `#costCenterCell` the same way.
  - `loadPurposes()` (L221-246); `submitIssuance()` (L392-448), which posts to `/api/branch/Issuance/register`;
  - the my-issuances list (L450-517).
- **`Modules/Branch/Controllers/IssuanceController.cs`:** `purposes` (L36) and `waste-reasons` (L46) GETs, `register` (L76-84).
- **`Modules/Branch/Application/Common/IssuanceDtos.cs`:** `RegisterIssuanceRequest` (L36-43) and the list item DTO.
- **`Modules/Branch/Application/Services/IssuanceService.cs`:**
  - constants L15-16; add `StaffPurposeCode = 4` and `ConsumablesPurposeCode = 10`;
  - `GetPurposesAsync` (L54) and `GetWasteReasonsAsync` (L81) show the enum-read pattern;
  - `RegisterAsync` (L169-237) builds the body at L202-210;
  - the list mapping reads ERP issuances; map `costCenter`.
- **Interface:** `Modules/Branch/Application/Interfaces/IIssuanceService.cs`.
- **Tests:** add `Tests/PricingEngineTests/BranchIssuanceCostCenterTests.cs`. Use the fake-ERP factory and `Clerk()` pattern from `ErpPagingAuditTests.cs` ~L516-523, with a fake client that records the POST body and never calls the real ERP. `EndpointTableTests` needs `BranchAuthorize` on the new action.
- **`DEPLOY.md`:** add a note for the next package.

## Tasks & Acceptance

**Execution:**
- [x] Service: cost-center enum read, validation, and `costCenter` in the body for 4 and 10.
- [x] Controller endpoint and DTO fields.
- [x] UI: field, toggle, required, list column.
- [x] Tests for every matrix row; `DEPLOY.md` note.

**Acceptance Criteria:**
- Given purpose 10 and cost center «تولید» (2), when the branch user registers an issuance, then the body posted to the ERP contains `costCenter: 2`, and without a cost center the server returns 400 and posts nothing.

## Implementation Notes

Implemented 2026-11-16 in `NSShemroonPricingApp`:
- `IssuanceService`: `StaffPurposeCode = 4`, `ConsumablesPurposeCode = 10`, `RequiresCostCenter()`, `GetCostCentersAsync` (active only, sorted by the enum's `order`, stable; array order when `order` is missing).
- **Validation (after review pass 1):** both cost-center errors use the existing `200 { success: false, message }` pattern instead of the planned 400, so all register validations share one shape. The decision came from the review.
  - Missing cost center → «مرکز هزینه را انتخاب کنید», with no ERP call.
  - Invalid or inactive code → one `GET enums/COST-CENTER`, then «مرکز هزینه معتبر نیست», with no POST.
  - Enum read fails during register → `success: false` «فهرست مراکز هزینه از ERP دریافت نشد…», with nothing posted.
- **Error handling:** `IsCostCenterReadFailure` (HttpRequestException, InvalidOperationException, JsonException, TaskCanceledException, and the branch ErpClient's `ErpException`) is the only filter for catching. `GET cost-centers` maps it to `502 { message: "دریافت مراکز هزینه از ERP ناموفق بود؛ دوباره تلاش کنید." }`. The service has no ILogger, so these failures are not logged.
- **ERP body:** built once as an ordered `Dictionary`. For 4 and 10 it is the old keys plus `costCenter`; every other purpose gets the old keys exactly, with no `costCenter`.
- **List and detail:** `CostCenter` (int?, > 0) and `CostCenterTitle` are on both `IssuanceListItemDto` and `IssuanceDetailDto`. Real ERP rows carry only `costCenter`, so the title comes from one enum GET (inactive codes included, empty titles skipped). `costCenterTitle` is read independently if the ERP ever sends it. If the enum read fails, no title is shown.
- **UI:**
  - `#costCenterCell` select with three distinct states: loading, failed, and «no active cost centers». Failure shows a «تلاش دوباره» button.
  - The submit button is blocked for 4/10 until the list loads, and also during a submit, which `isSubmitting` guards.
  - Validation uses `value === ''`.
  - A successful submit clears the cost center and re-applies the purpose visibility.
  - New list column (colspans 5→6), and the detail panel shows «مرکز هزینه».

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-16)

**Verdict counts:** high 0, medium 3, low 13, false 1, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Four files rewritten whole (line endings/BOM) | medium | patch | Restore original endings |
| 2 | Two validation response shapes (400 vs Success=false) | medium | patch | Success=false pattern |
| 3 | GET cost-centers unhandled 500 on ERP failure | medium | patch | 502 + Persian message |
| 4 | Doc comment moved onto the exception | low | patch | Exception to Common |
| 5 | Detail view lacks cost center | low | patch | Add |
| 6 | DEPLOY says title from ERP; ERP rows have no title (verified) | low | patch | Wording; enum lookup kept |
| 7 | Empty title kept on duplicate code; title read only if code numeric | low | patch | Skip empty; independent read |
| 8 | Empty list reported as failure; no retry; loading state | low | patch | Separate messages, retry, loading |
| 9 | Code 0 rejected client-side | low | patch | value === '' |
| 10 | Submit button state race; form reset keeps cost center | low | patch | Guard + reset |
| 11 | Body duplicated for cost-center case | low | patch | Single conditional body |
| 12 | Broad catch(Exception) | low | patch | Narrow |
| 13 | Missing tests (waste, ERP failure, controller 502, bad enum) | low | patch | Tests |
| 14 | Purpose codes hard-coded in C# and JS | low | reject | Fixed ERP codes, verified; duplication harmless |
| 15 | No cache for the enum | low | reject | One small GET per registration |
| 16 | Brittle page substring tests | low | patch | Loosen |
| 17 | DEPLOY plan link broken | false | reject | Plan is copied to docs/plans in the repo |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild89\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local preview as a branch user: choose ملزومات مصرفی, see the 14 cost centers, switch to انتقال, and the field hides.
- Do NOT press «ثبت» against the real ERP.

**Results (2026-11-16):**
- Full suite: Passed 1375, Skipped 1 (known), Failed 0. The new `BranchIssuanceCostCenterTests` covers every matrix row. The fake ERP only records POST bodies.
- Manual check (no login; `/api/*` stubbed in the page with the 14 real titles; no ERP call made, «ثبت» never reached the server): ملزومات مصرفی → 14 options (مشاعات … غذای ایرانی); switching to انتقال hides and clears the field; submit without a cost center shows «مرکز هزینه را انتخاب کنید»; the posted body carries `costCenter: 2`; when the enum is down, the error note shows and the button is disabled for 4/10 only; at 375px wide there is no horizontal scroll.
