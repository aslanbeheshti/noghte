---
title: 'NS Shemroon Pricing App — staff-meal invoices and center staff consumption'
type: 'feature'
created: '2026-10-14'
status: 'built'
baseline_revision: 'NO_VCS'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent (human, 2026-10-14)

Branches receive raw materials and semi-finished goods from the central warehouse 1044, and these are already invoiced. They also receive **staff meals («غذای پرسنلی»)**, which must be invoiced with their own separate cost estimate per branch.

**Human decisions**
1. **How meals leave ERP:** staff meals go out as transfer issuances (purpose 7, approved status 2) from «انبار تولید غذای ایرانی» (ERP facility 45, under شعبه مرکزی) to the branch warehouses. They do not leave from 1044.
2. **Price:** the BOM cost of each food, taken from the saved daily snapshot of the transfer's own day. The fallback to the latest earlier snapshot and the price method (avg / last) work as for normal transfers.
3. **Invoice:** one separate invoice per transfer, distinct from the goods invoices.

**Scope change (human, 2026-10-14, same day)**
- **One dedicated page «غذای پرسنلی»** under «فاکتور شعب», for Admin, Finance and Warehouse. The markup % is visible to Admin and Finance only.
  - «حواله انتقال و صدور فاکتور» goes back to **goods only** (transfers from 1044).
- **Tab ۱ «ارسال به شعب»:** purpose-7 transfers from the staff-meal warehouse (setting, default 45) to mapped branches, with the same mechanics as the transfers page. Each transfer gets one invoice of Kind `staff_meal`, titled «فاکتور غذای پرسنلی ارسالی به شعبه».
- **Tab ۲ «مصرف پرسنلی مرکز»:** approved issuances from the same warehouse whose purpose is the **consumables («ملزومات مصرفی») purpose**.
  - That purpose is configurable in settings and chosen from the ERP issuance-purpose enum. The id is never guessed: unset means the tab is off.
  - Each line is valued at the BOM cost from the issuance-day snapshot.
  - The output is not a branch invoice. It is a stored, numbered **«برآورد ریالی مصرف پرسنلی مرکز»** document: Kind `center_consumption`, recipient «مرکز», no branch.
  - The same idempotent flow applies (one document per ERP issuance). The document is printable (A5) and exportable to Excel.
  - The tab has its own KPIs (count, rial total this month, pending) and a monthly chart.
- **Tab ۳ «اسناد صادرشده»:** staff-meal invoices and center-consumption documents, with view, print, Excel and cancel.
- **The global «فاکتورهای صادرشده»** gets a type column and filter (کالا / غذای پرسنلی / مصرف مرکز). Its Excel export includes the type.
- **Nightly:** covers staff meals. It also covers center consumption unless that is risky.
- **Rules:** read-only ERP; no real issuing (SQLite tests and a fake ERP only); no secrets; do not stop the dev server on 5274.

</frozen-after-approval>

## Implementation notes (2026-10-14)

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.

### Classification (`Application/Invoices/TransferInvoiceService.cs`)
- **A `Scope` per kind** is resolved from the settings:

  | Kind | Source facility | Issuance purpose | Destination |
  |---|---|---|---|
  | `goods` | `ReferenceFacilityId` (1044) | 7 | must be a branch |
  | `staff_meal` | `StaffMealFacilityId` (45) | 7 | must be a branch |
  | `center_consumption` | `StaffMealFacilityId` (45) | `CenterConsumptionPurpose` | none; recipient «مرکز» |

- **Reading:** `issuances?FacilityId=<source>` uses the same read-only, paged reader. A header is kept when its purpose matches and its `FacilityId` is null or equals the source.
- **States:** the same rules as before for pending, blocked, issued, cancelled and not-approved. For the two branch kinds, a destination that is not a mapped `dbo.Branches.ErpFacilityId` (or is the source facility itself) is **internal** and is never invoiced. So 45→5 and 45→1044 are internal.
- **Kind off:** if a kind is switched off in settings, the list returns an empty result with a Persian `Disabled` reason and makes no ERP read. Issue and «صدور همه» return a 400 with the same reason.
- **Drift:** «حواله در ERP تغییر کرده» is now scoped by `ErpSourceFacilityId` **and** `Kind`, because two kinds share facility 45.
- **Pricing:** unchanged (snapshot of the transfer day, else the latest earlier one with a warning, else blocked; unit conversion; avg/last).
  - For staff meals and center consumption, a food with no snapshot row blocks the whole issuance with: «قیمت «X» در قیمت‌های ذخیره‌شده‌ی روز … نیست (BOM در ERP تعریف نشده یا قیمت روز ذخیره نشده)».
  - The food name now falls back to the ERP PFA title when the snapshot has no row for it.
- **Markup:** staff meals use the same per-line % and default markup as goods (Admin/Finance only). Center consumption **always uses 0%**: it is enforced in the service and in `InvoiceService`, and any markups sent are ignored.
- **API:** `ListAsync`, `IssueAsync` and `IssueRangeAsync` gained overloads that take a `kind`. The old overloads mean `goods`, so the goods page and the dashboard are unchanged.
- **Nightly:** `RunNightlyAsync` runs goods, then staff meals, then center consumption, all from the same «صدور خودکار از تاریخ» window and as `system`. A kind that is off is skipped silently.
  - Center consumption is **included** in nightly because it only creates an internal estimate and is off until the purpose is chosen. To make it manual-only, remove it from the kind array in `RunNightlyAsync`.

### Endpoints and settings
- **`GET /api/transfers?kind=goods|staff_meal|center_consumption`** (default goods), plus `kind` in the `POST /api/transfers/issue` and `issue-all` bodies. An invalid kind returns 400. Roles are unchanged (Admin, Finance, Warehouse).
- **`GET /api/invoices` and `/api/invoices/excel`:** new `kind` filter, which may be comma-separated (`staff_meal,center_consumption`). The rows return `kind` and `kindLabel`; the detail also returns `kindTitle`.
- **`POST /api/invoices` (manual invoice):** optional `kind`, either `goods` (default) or `staff_meal`. `center_consumption` is rejected with a 400.
- **Settings (`PricingSettings`, `AppSettings` rows):**
  - `StaffMealFacilityId` (default **45**; 0 = off) and `StaffMealFacilityTitle`. It must not equal the reference warehouse.
  - `CenterConsumptionPurpose` (default **0** = off; 7 is rejected) and `CenterConsumptionPurposeTitle`.
- **`POST /api/settings/test-connection`** now also returns `issuancePurposes`, read through `IErpReader.GetIssuancePurposesAsync` (`enums/ISSUANCE-PURPOSE-TYPE`, the same read-only path the branch module uses). A failure there returns null and does not fail the connection test.
  - If the enum can't be read, the settings page shows a numeric «کد هدف» field and a Persian note, and leaves the value at 0 (off).
- **`GET /api/settings/public`:** adds `staffMealEnabled`, `staffMealFacilityTitle`, `centerConsumptionEnabled` and `centerConsumptionPurposeTitle`.

### Entity, numbering and migration
- **`Invoice.Kind`:** `nvarchar(20)`, NOT NULL, default `'goods'`. **`Invoice.BranchId` is now nullable** (only center-consumption documents have no branch; `BranchTitle` = «مرکز»).
- **`InvoiceKinds`:** label, title, prefix and the «مرکز» constant.
- **Numbering:** each kind has its own daily counter.
  - Goods: `yyMMdd-NNN` (unchanged).
  - Staff meals: `SM-yyMMdd-NNN`.
  - Center consumption: `CC-yyMMdd-NNN`.
  - All prefixes are ASCII and fit `Number` (max 20).
- **Migration** `Migrations/20261014103309_InvoiceKind`:
  - `AlterColumn BranchId → int NULL`;
  - `AddColumn Kind` with default `goods`;
  - backfill `EXEC(N'UPDATE [Invoices] SET [Kind] = N''goods'' WHERE [Kind] IS NULL OR [Kind] = N'''';')`.
  - Down works only while no center-consumption document exists.
- **Applied to the dev DB** with `dotnet ef database update --configuration Release -c AppDbContext`. Read-only verification afterwards:
  - `Invoices.Kind` is nvarchar(20), NOT NULL, default `(N'goods')`; `BranchId` is nullable.
  - `IX_Invoices_BranchId` and `FK_Invoices_Branches_BranchId` are still present.
  - Row counts are unchanged: Invoices 0, InvoiceLines 0, AppSettings 21, Branches 8, AppUsers 2. Non-goods invoices: 0.
  - The history row is present. The dev DB holds no invoices, so the backfill had nothing to update; it is covered by tests.
- **Dashboard (`DashboardService`):** branch invoice totals, the series and «سهم شعب» now **exclude** center consumption. The new `ByKind` gives the month split by type, and the KPI hint shows the staff-meal and center-consumption totals.

### UI (`wwwroot/pricing`)
- **New view `#v-meals` «غذای پرسنلی»** (nav plus `shared/js/shell.js` menu), with three tabs:
  - **`sm` «ارسال به شعب»:** a copy of the transfers page, including the drawer with hidden markup %.
  - **`cc` «مصرف پرسنلی مرکز»:** «ثبت برآورد»; KPIs for count and rial total this month, pending and blocked; a monthly bar chart from `/api/invoices?kind=center_consumption`; a state donut.
  - **`sd` «اسناد صادرشده»:** kind and status chips, branch filter, Excel, view, print and cancel.
- **Shared transfers code:** the transfers JavaScript was refactored into per-page objects (`TRP.t / sm / cc`, each with its own id prefix). The goods page calls the API without `kind` (= goods), so staff meals never show there.
- **Branch-facing output (A5 print `invoiceHtml` and per-invoice Excel):** the title comes from the kind.
  - «فاکتور غذای پرسنلی ارسالی به شعبه».
  - «برآورد ریالی مصرف پرسنلی مرکز», with recipient «مرکز» and signature «تأیید (مرکز)».
  - Still no method, price basis, «ناقص», markup or Sepidar ref.
- **«فاکتورهای صادرشده»:** «نوع» column (badge), «نوع» chip filter, and a type/source donut.
  - Excel «خلاصه فاکتورها» col 19 and «اقلام» col 20 are «نوع فاکتور». The Admin/Finance markup columns moved to 21/22.
  - In «ریز فاکتورها», each header row starts with the kind label.
- **Manual invoice:** «نوع فاکتور» select (کالا / غذای پرسنلی).
- **Settings:** «انبار غذای پرسنلی» select (from the ERP facilities after «تست اتصال»; «خاموش» = 0) and «هدف حواله‌ی ملزومات مصرفی» select (from the ERP enum, with the numeric fallback).

### Tests
- `Tests/PricingEngineTests/StaffMealInvoiceTests.cs`: 18 new tests covering:
  - classification (45→branch = staff_meal, 1044 = goods, 45→non-branch = internal, goods page excludes meals);
  - center consumption by purpose (no branch);
  - transfer-day pricing with fallback and the no-snapshot block;
  - the no-BOM block reason;
  - staff-meal issue (Kind, `SM-` number, default markup);
  - center-consumption issue (`CC-`, no branch, markup forced to 0);
  - idempotency, cancel, nightly-skip and manual re-issue;
  - nightly covering all three kinds;
  - setting 0 = off (no ERP read of 45);
  - settings save and validation;
  - manual kind;
  - migration operations and the default for rows inserted without `Kind`;
  - print-template and per-invoice Excel titles per kind;
  - list Excel and detail sheets with the type, and the list API kind filter;
  - dashboard split;
  - enum reader;
  - controller kind validation.
- **Updated existing tests:**
  - the markup Excel columns 20/21 → 21/22, plus a type column assert;
  - `Tick_…TransferStepRuns` now expects one list read per facility (1044 and 45);
  - two controller calls gained the new `kind` argument.
- **Results:** built and tested with `-p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild14\`.
  - **409 / 409 pass** (391 before, plus 18 new).
  - `node --check` passes on every JS file, and all 20 inline `<script>` blocks parse.

### Screenshots
- `FlylandBranchApp\_bmad-output\ns-staff-meal-screens\`, at 1440 and 375: the three tabs, the lines drawer with markup, the A5 preview for staff meals and for center consumption, the global invoices list with type, and the goods-only transfers page. `report.json` is in the same folder.
- They were taken with headless Chrome against a local static server that injects a stubbed `fetch` (no app server, no ERP).
- No JS exceptions and no horizontal page overflow. The only logged error is the harness's missing favicon.

### Gaps / open
- **Final products without a BOM (main gap):** the pricing run targets every PFA that has a BOM in ERP on the base date (`boms/{date}`), whatever its product type. Final products **with** a BOM are therefore already in the snapshot.
  - Foods **without** a BOM appear only if they are stocked at 1044 (as a raw-style row, usually without a price).
  - Every staff-meal or center issuance that contains such a food stays **blocked**, with the reason above, until a BOM is defined in ERP and a snapshot is saved for that day.
  - The dev DB currently has **no saved snapshots at all**, so this could not be measured on real data.
- **Variant PFAs:** if facility 45 issues a PFA variant other than the one that carries the BOM, there is no snapshot row for it and the issuance is blocked. There is intentionally no sibling fallback; tell the human if this happens.
- **Consumables purpose code:** unknown. The branch module's local enum has no «ملزومات مصرفی» entry (it lists 4 «پرسنلی»). After «تست اتصال», an Admin must pick it from the ERP list. Until then center consumption is off.
- **Not exercised against the real ERP**, since that needs a login and ERP access is read-only anyway. The dev server on 5274 still runs the old binary and needs a restart to serve the new API. The new `Kind` column is backwards-compatible with the old binary.

## Excel exports per tab (2026-10-14, human: «هر قسمت خروجی اکسل ریز فاکتور و قیمت و تعداد و تاریخ و ...»)

### Endpoints
- **New `GET /api/transfers/excel?kind&from&to&method&branchId&dest&state&q`** (`TransfersController.Excel`; roles Admin/Finance/Warehouse from the class).
  - Read-only: `TransferInvoiceService.ExportAsync` = `ListAsync` (same ERP read path) + in-memory page filters + `AsNoTracking` load of the issued documents' lines. No ERP write, no document created (the only DB write is the pre-existing drift flag update inside `ListAsync`).
  - Filters mirror the tab: `branchId` = «b…» key of the branch/destination select, `dest` = «d…» key (internal destination facility id, or title when the ERP row has none), `state` = state chip, `q` = reference-number search (same normalisation as `ui.js normSearch`: Persian/Arabic digits, ی/ک, lower case). Invalid kind/state/range → 400; a kind switched off → 400 with the Persian `Disabled` reason.
  - File names: `staff-meal-transfers-<from>-<to>.xlsx`, `center-consumption-<from>-<to>.xlsx` (goods: `transfers-…`).
- **`GET /api/invoices/excel` (tab ۳)**: unchanged content (sheet 1 «ریز فاکتورها» = header row per document + its lines; then «خلاصه فاکتورها», «اقلام»), filters already follow kind/status/branch/date. Only the file name changed: `staff-meal-documents-<from>-<to>.xlsx` (or `center-consumption-documents-…` when only center consumption); any filter that includes goods or no kind keeps `branch-invoices.xlsx`.
- **`GET /api/invoices/{id}/excel`**: already correct per kind (title «فاکتور غذای پرسنلی ارسالی به شعبه» / «برآورد ریالی مصرف پرسنلی مرکز», recipient «گیرنده: مرکز»). File name now `staff-meal-invoice-SM-….xlsx` / `center-consumption-CC-….xlsx` / `invoice-….xlsx`.

### Workbook (`Application/Invoices/TransferExcel.cs`, ClosedXML, RTL, Jalali dates, amounts in the currency setting with the unit in the headers)
- **«حواله‌ها»** (one row per ERP issuance): شماره حواله ERP، تاریخ حواله، گیرنده (branch / internal destination / «مرکز»)، وضعیت (در انتظار / مسدود / صادرشده — «ثبت‌شده» for center, as on the page / داخلی / باطل‌شده)، تعداد اقلام، جمع برآورد (center: «برآورد ریالی»)، مبنای قیمت (روز snapshot)، روش، شماره سند صادرشده (or «… (باطل‌شده)»)، دلیل مسدودی / توضیح (reasons, drift, price warning, warnings, ناقص)، شرح حواله در ERP. Admin/Finance (not center): + «جمع نهایی با ٪ افزایش». Total row «جمع (N حواله)».
- **«ریز اقلام»** (one row per line): issuance number/date/recipient/state repeated + ردیف، کد کالا (new `TransferLinePreview.Code`: snapshot code, else ERP PFA code)، نام کالا، مقدار ERP، واحد ERP، مقدار (واحد قیمت)، واحد، بهای واحد، بهای کل، ناقص / دلیل. Admin/Finance (not center): headers become «(BOM)» + «٪ افزایش»، «بهای واحد نهایی»، «بهای کل نهایی». Total row «جمع (N قلم)».
  - Pending/blocked/cancelled rows: preview lines; markup = settings default (what «صدور همه» would apply; `MarkupPriceOf`/`LineTotalOf`, same rounding as issuing).
  - Issued rows: the stored document lines. Warehouse sees the document price (base price stays hidden); Admin/Finance see base, the document's own %, final.
- **«مشخصات»**: report, source warehouse, ERP purpose, range, method, branch/destination filter, state, search, counts per state, currency, note (and default % for Admin/Finance).
- Markup columns are decided server-side (`Roles.CanSeeMarkup`), never for center consumption.

### UI (`wwwroot/pricing`)
- «خروجی اکسل» (`.btn`, `ti-file-spreadsheet`) is the first button of each tab's top `btn-row`: `#sm-xls`, `#cc-xls`, `#sd-xls` (same spot in all three tabs).
- Tabs ۱/۲: `trExport(P)` uses the range/method of the last «نمایش» (`P.data`) + state chip + branch select key + search box; disabled while loading, while a kind is off, and while the export runs (`P.xbusy`, `aria-busy`), via `trButtons`.
- Tab ۳ and the document drawer: `busyDownload(btn, …)` disables the button until `App.download` finishes.

### Tests
- `Tests/PricingEngineTests/StaffMealExcelTests.cs` (11 tests incl. a 2-case theory; SQLite + `FakeErpReader`; the stub factory throws if the raw/write ERP client is requested):
  - staff-meal workbook as Warehouse: sheet order, all headers, per-issuance rows (pending/internal/blocked/issued), per-line rows (code, ERP qty/unit, base qty/unit, price, total, reason), totals on both sheets, no markup text anywhere;
  - Admin and Finance: markup columns, default % on pending, document % on issued, blocked row has no final total, totals;
  - center consumption as Admin: «مرکز» recipient, «ثبت‌شده», no markup columns, totals, file name;
  - currency «تومان» divides and labels headers;
  - filters: branchId, dest (internal), state, Persian-digit search, empty result, 400s for bad state/kind/range;
  - kind off → 400, no ERP read;
  - exports for all roles × both kinds create no invoices/lines and leave pending rows pending; only facility 45 is read;
  - tab ۳ Excel: «ریز فاکتورها» first with per-document header + lines, «اقلام» per line, kind/branch/status/date filters, readable names, goods excluded;
  - single-document Excel for both kinds (title, recipient, no markup, name);
  - UI wiring (buttons inside each tab's btn-row, endpoint, disabled-while-running).
- Ran: `dotnet test --filter StaffMeal` with `-p:OutDir=…\nsbuild16\` → 29/29 pass (18 existing + 11 new). The unfiltered full-suite run was blocked by the session's permission classifier, so it still has to be run (expected 409 + 11 = 420). `node --check` passes on all 6 JS files; all 20 inline `<script>` blocks parse.

### Housekeeping
- During this work a failed PowerShell edit created an **empty stray file `FlylandBranchApp\Controllers\TransfersController.cs` (0 bytes)**. FlylandBranchApp never had this file (nothing references it). Deleting it was blocked by the permission classifier, so it needs to be deleted by hand. It compiles as an empty file, so it is harmless until then.
- The dev server on 5274 was not touched. It needs a restart to serve `/api/transfers/excel`.
