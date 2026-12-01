---
title: 'NS Shemroon HIFO — per-brand food cost redline (set on brand, red line on brand charts)'
type: 'feature'
ticket: ''
baseline_revision: '0892d81b42a57bb4ad060082a3abc502d30f51a7'
created: '2026-11-10'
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

**Problem:** HIFO brands («برند و منو») have no food cost target. Food cost % cells are coloured with fixed 30/40 thresholds, the same for every brand.

**Approach:**
- Each brand gets an optional «ردلاین فودکاست ٪». It is set when adding the brand and in the brand edit (pencil).
- Every chart that shows a brand's food cost % draws that brand's redline as a red dashed horizontal line labelled «ردلاین».
- Food cost % cells above the brand's redline are red.

User request, 2026-11-10: «موقع تعریف برندها، ردلاین فودکاست رو هم تنظیم کنیم و روی نمودارها ردلاین فودکاست هر برند هم با خط قرمز مشخص بشه».

Decision, 2026-11-10: there were no per-brand food cost charts, so a new bar chart «فودکاست ٪ برندها» goes above the brand table in «برند و منو» and in «مدل دوم». It has one bar per brand, and each brand's redline is a short red dashed line across its own bar. The tables get the red highlighting. The dashboard chart is unchanged.

## Boundaries & Constraints

**Always:**
- **Additive only:** a nullable `decimal(5,2)` `FoodCostRedlinePct` on `dbo.HifoBrands` through a new AppDbContext migration `HifoBrandFoodCostRedline`, plus optional JSON fields. No renames, no new routes needed.
- **Validation:** the value is between 0 and 100 (exclusive of 0), with at most 2 decimals; out of range → 400 with a Persian message. It can be cleared back to "none".
- **Roles:** the same as brand editing (Admin/Finance); Viewer sees the redline read-only.
- **No redline:** a brand without one keeps today's 30/40 colouring and its chart draws no red line.
- **UI:** Persian, works at phone width.

**Never:**
- Changing food cost formulas, ERP or Sepidz writes, or renaming anything.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Add with redline | title «فرشباکس», redline 32 | Brand saved with 32; tree shows «ردلاین ۳۲٪» | — |
| Edit | Pencil → redline 30 | Saved 30 | — |
| Clear | Pencil → empty redline | Saved NULL; 30/40 colouring is back | — |
| Invalid | 0, -5, 150, «abc» | Not saved | 400 «ردلاین باید بین ۰ و ۱۰۰ باشد» |
| Above redline | Brand redline 32, brand food cost 35% | Cell red; chart bar above the red line | — |
| Old client | PUT `{title}` only | Redline unchanged | — |
| Viewer | GET tree | Sees redline; no edit controls | PUT 403 as today |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Entity:** `Domain/Entities/HifoBrand.cs`; add the property.
- **DbContext:** `Infrastructure/Persistence/AppDbContext.cs` ~L267-274 (HifoBrand config); add `HasPrecision(5,2)`.
- **Migrations:** `Migrations/`; the latest is `20261110090418_InvoicePeriodApprovals`. Generate with `--configuration Release` (the running app locks Debug); use LF line endings.
- **Service:** `Application/Hifo/HifoBrandMenuService.cs`:
  - `BrandSaveRequest` ~L41 gets `FoodCostRedlinePct` plus `ClearRedline` (null means unchanged).
  - `BrandTreeBrand` ~L31 and `BrandMenuGroup` ~L142 get `FoodCostRedlinePct`.
  - Wire them in `CreateBrandAsync` ~285, `UpdateBrandAsync` ~298 and `GetTreeAsync` ~263.
  - Fill the report groups; `HifoModel2Service` reuses `BrandMenuGroup` (~L164/587).
- **Controller:** `Controllers/HifoBrandMenuController.cs`; unchanged routes and roles.
- **UI:**
  - `wwwroot/pricing/js/hifo.js`, IIFE `BM` ~866:
    - `addBrand` ~932 posts the new optional field;
    - `rename` ~953 becomes a two-field dialog (title + redline);
    - `renderTree` ~903 shows the redline badge;
    - `pctCls` ~869 takes an optional redline;
    - `renderReport` ~1149 and model 2 `renderBrands` ~1477/`bRow` ~1465 highlight against it;
    - the new chart goes here.
  - `wwwroot/pricing/index.html`: `#bm-newbrand` ~474 (add the redline input) and chart hosts above `#bm-rbody` (522) and `#m2-bbody` (565).
  - `wwwroot/shared/js/ui.js`:
    - `UI.prompt` ~60-94 supports one input; add a small multi-field option additively.
    - `UI.comboChart` ~435-516: add an optional `refLines:[{value, label, color, dash, index?}]` (full-width, or per-bar when `index` is set). Include it in the `lmax`/`max` scale (~450). Existing callers are unchanged.
- **Tests:** `Tests/PricingEngineTests/HifoBrandMenuTests.cs` (create/update ~95/313/377/434), `HifoModel2Tests.cs`. `EndpointTableTests.cs` needs no change (no new routes).

## Tasks & Acceptance

**Execution:**
- [x] Entity, DbContext and migration `HifoBrandFoodCostRedline`.
- [x] Service and DTOs: create, update (set, clear, unchanged), validation, tree and report groups.
- [x] `ui.js`: `refLines` in comboChart and a multi-field prompt (additive).
- [x] `hifo.js`/`index.html`: add input, edit dialog, badge, table highlight, brand food cost bar chart with per-bar redlines (both tabs).
- [x] Tests for every matrix row.

**Acceptance Criteria:**
- Given brand «فرشباکس» with redline 32 and food cost 35%, when the user opens «برند و منو», then its food cost cell is red and the brand chart shows a red dashed «ردلاین» at 32 below the top of its bar.

## Implementation Notes

- Migration `20261110111659_HifoBrandFoodCostRedline` (LF, adds nullable `decimal(5,2)` only); applied to the local dev DB.
- `BrandSaveRequest.FoodCostRedlinePct` uses `LenientRedlineConverter`: numbers, numeric strings (Persian digits / «٫» too), empty string → null; anything else (e.g. «abc») → sentinel −1 so the service returns the Persian 400 instead of ASP.NET's English model-binding error.
- Validation: `0 < v ≤ 100`; more than 2 decimals → separate Persian 400 «ردلاین حداکثر ۲ رقم اعشار دارد.». `ClearRedline: true` wins over a value. Redline is validated before the title so an invalid PUT changes nothing.
- Report: brand group and each of its menu groups carry the brand's redline (menu/dish cells highlighted against the brand redline); «تخصیص‌نشده» has none. Model 2 inherits it via `ReportAsync`.
- Colouring with a redline: `> redline` → red (`hi over`), otherwise green; without one → unchanged 30/40.
- `UI.prompt` gained `inputs` + optional `validate` (dialog stays open with an inline error). `comboChart` gained `refLines` (`index` = per-bar, `axis:'line'` = percent axis). Existing callers unchanged.
- Chart «فودکاست ٪ برندها» only redraws when new report data arrives (not on search/expand/paging). Hidden when no brand has a food cost or redline.
- Excel export unchanged (not in scope).

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-10)

**Verdict counts:** high 0, medium 3, low 15, false 2, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Converter `NumberStyles.Number` turns "3,2" into 32 | medium | patch | Strict decimal-point styles |
| 2 | Edit does not refresh the model 2 tab's redline/colours | medium | patch | Update M.data in memory and re-render |
| 3 | DEPLOY.md has no upgrade note for the new column (prod 500 without the migration) | medium | patch | Upgrade section with COL_LENGTH check |
| 4 | ClearRedline + invalid value → 200 | low | patch | Validate the value first |
| 5 | 32.04 > 32 shows red «۳۲٫۰٪» | low | patch | Compare at the displayed precision |
| 6 | Per-bar `half` goes negative when gw < 2 | low | patch | Clamp to 3 |
| 7 | Dead duplicate `niceMax` | low | patch | Delete |
| 8 | Dead `.bm-rl.none` CSS | low | patch | Delete |
| 9 | Edit dialog prefills Latin digits | low | patch | Persian digits |
| 10 | rlParse messages are wrong for ".5" and "32.123" | low | patch | Align with the server |
| 11 | Multi-input dialog: no aria-describedby, aria-invalid or focus | low | patch | Add them |
| 12 | «ردلاین» label hidden on bars narrower than 34px | low | reject | The legend entry «ردلاین» still names the red line; adding labels to crowded bars adds clutter |
| 13 | "abc" gets the range message, not "not a number" | low | reject | The Persian message is acceptable; a separate sentinel adds complexity |
| 14 | No DB check constraint on the range | low | reject | Only the service writes; the fix needs another migration |
| 15 | Viewer row has no dedicated test | low | reject | Existing role tests cover PUT 403; GET returns the same DTO for every role |
| 16 | Amber band disappears for brands with a redline | low | reject | Two states (above/not above) is the intended reading; with no redline 30/40 remains |
| 17 | Front-end colour, chart and dialog logic only string-checked | low | defer | No JS test runner in the repo; manual preview recorded |
| 18 | Shared UI.prompt single-input callers not exercised by tests | low | defer | Same; menu rename re-checked in preview |
| 19 | Excel exports lack the redline | low | defer | Out of the chart/table intent; worth a follow-up |
| 20 | Dashboard / «فودکاست ٪» dish tab have no redline (readings B1'/B3/C3) | false | reject | The user decision of 2026-11-10 keeps the dashboard unchanged and scopes the charts to the brand tabs |
| 21 | Designer/snapshot missing from the diff | false | reject | Excluded from the review diff on purpose; both are in the working tree |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild69\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Preview as admin:
  - set a redline on a brand;
  - check the badge, the red cells and the red dashed line on the chart;
  - clear it again afterwards.
