---
title: 'NS Shemroon — Sepidz sales integration and «مقایسه فروش و بهای ارسالی»'
type: 'feature'
created: '2026-10-14'
status: 'built (not yet exercised against the real Sepidz: needs the dedicated user)'
baseline_revision: 'NO_VCS'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent (human, 2026-10-14)

- Compare, **per branch and per day**, the branch's sales from **Sepidz (سپیدز)**, the restaurant POS, with the total of the invoices sent to that branch from the central warehouse. The invoices are already in the app. Show the comparison on charts.
- **Net sales = PayableTotal − TotalTax − TotalShippingCost** («جمع قابل پرداخت منهای مالیات و کرایه»).
- **Route 1, automatic:** the app logs in to Sepidz with a **dedicated report-only user** and reads the sales report every night. A manual fetch and a backfill are also available.
- **Mapping (human, same day):** Sepidz branch 2 «شیکاگو گریل قائم» = ERP «انبار شعبه تجریش» (ErpFacilityId 11). It is a known alias and stays editable. «سازمانی» is still not identified.
- **Credit sales:** the human has not decided yet. The toggle «شامل فروش اعتباری (بدهکاری)» defaults to ON, and the credit part is shown separately.
- **Rules:**
  - Never log in to the real Sepidz from development, and never try to obtain credentials.
  - Never write to ERP or Sepidz.
  - Never print secrets.
  - Do not stop the dev server on 5274.

</frozen-after-approval>

## What main.js tells us (public bundle `http://93.118.106.1:44800/main.js`; static GET, no login)

### Login
- **Login form group** (`LoginComponent.setGroup`): `Password` (required, minLength 3), `Id` (the user id, chosen from a dropdown), `RememberMe`, `BranchId` (required), `PhoneNumber` (only for `SepidzUser` OTP).
- **Branch dropdown:** `GET api/Branch/ReadBranchLookUp` returns `{Id, Title}`.
- **User dropdown:** `GET api/Authorization/GetUserList` returns `{Id, UserName, DisplayName, IsEnabled, Branches[{BranchId, IsActive}]}`. The UI filters it to users enabled and active in the chosen branch.
- **Request:** `POST api/Authorization/Login?ComputerName=<clientKey>` with body `{...form, UserName, AlReadyExistChecked}`.
  - The client key is `SEPIDZ_<LockNumber>_<browserId>_<tabId>`.
- **Response:** on success the response **is the token**. `TokenService.storeToken(response)` accepts a JWT string or `{token}`.
  - `{Status: 0}` (`SignInResultEnum.isAlreadyExist`) means the user is logged in elsewhere. The UI asks the person, then calls again with `AlReadyExistChecked: true`.
  - The backend allows one session per username. A forced logout shows «کاربر شما از دستگاه دیگری وارد سیستم شد».
- **Authenticated calls:** the `AuthInterceptor` adds `Authorization: Bearer <token>` to every request except Login (and a few printer and log URLs).
- **Logout:** `POST api/Authorization/Logout?ComputerName=…` with body `null`.

### Fiscal year
- `AuthService.saveFiscalYear` calls `GET api/FiscalYear/CurrentFiscalYear/` and gets `{Id, Year, …}`.
- The year dropdown uses `GET api/FiscalYear/FiscalYear` (`valueMember Id`, `displayMember Year`).
- The sales review's `FillFilters` sends `{Type:"F", Filed:"FiscalYearId", Value: currentFiscalYear.Id, Operator:"eq"}`.

### Grid request
- `HttpCommonService.GetFilterGrid(api, filters)` POSTs the JSON array. The api name has a `/`, so there is no `/GetFilterGrid` suffix.
- `getGridFilter` puts `Skip` (the row offset) and `Take` (the page size) on **every** filter item.
- Response: `{Data, TotalPage, AggregatesInfo}`. **`TotalPage` is the total row count** (Kendo `gridView.total`), not the number of pages.
- The day filter is `VoucherDate gte <TehranMidnightUtc>` plus `lte <same>` plus `IncludeTime=false`, which covers the whole day. This matches the chart body the coordinator captured.

## Implementation (2026-10-14)

All paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`.

### Client: `Infrastructure/Sepidz/SepidzClient.cs`
- **Named HttpClient `"Sepidz"`:** `UseProxy=false`, 15 s connect timeout, 60 s request timeout.
- **Allow-list `AllowedEndpoints`:** path and method are checked **before** sending, and anything else throws. The allowed calls are:
  - `GET GetUserList`
  - `POST Login`
  - `POST Logout`
  - `GET Branch/ReadBranchLookUp`
  - `GET FiscalYear/CurrentFiscalYear/`
  - `GET FiscalYear/FiscalYear`
  - `POST SaleReview/BranchSaleComparison`
  - Nothing writes.
- **Login:**
  - `GetUserList` finds the user id by username (case-insensitive) and checks `IsEnabled` and that the user is active in the login branch.
  - It then sends `Login` with the form body (`RememberMe=false`, `PhoneNumber=null`, `AlReadyExistChecked=false`).
  - On `{Status:0}` it retries **once** with `true`. The user is dedicated, so taking over its own session is intended.
  - The token is cached for the client's lifetime. On a 401 the client clears it, logs in again, and retries once.
- **ComputerName:** the constant `SEPIDZ__nsshemroon_report`.
- **Fiscal year:** taken from `CurrentFiscalYear` when the day's Jalali year (or its start/end dates) matches. Otherwise the client reads the `FiscalYear` list once and caches it. If nothing matches, it fails with a Persian error.
- **Sales:** `BuildSalesFilter(fy, day, skip, 100)` sends four filters, each carrying `Skip`/`Take`.
  - The client pulls pages until it has `TotalPage` rows or a page comes back empty, with a maximum of 50 pages.
  - Tehran midnight is converted to UTC with `TehranTime.Zone`. For example, 2026-10-14 becomes `2026-10-13T20:30:00.000Z`.
- **Errors:** Persian `SepidzException` messages. Network, timeout, 403, 404 and 5xx each have their own text.
  - A server message is shown only if it has no URL or IP address and does not contain the password.
  - The server address never appears in a user-facing message.

### Settings: `Application/Sepidz/SepidzSettings.cs`
- Stored in `AppSettings` under `Sepidz.*` keys, separate from the ERP settings:
  - `BaseUrl` (default `http://93.118.106.1:44800`)
  - `LoginBranchId` and `LoginBranchTitle`
  - `Username`
  - `PasswordEncrypted`, encrypted with `ErpCredentialProtector`
  - `NightlyEnabled` (default on) and `NightlyTime` (default `05:00` Tehran)
- `Configured` requires the URL, username, password and a login branch.
- **The password is write-only.** An empty password keeps the saved one. If the URL or username changes and no new password is given, the save is rejected, the same rule as for ERP.
  - The DTO only returns `HasPassword`. `SepidzConnection.ToString()` hides the password.

### Storage: migration `Migrations/20261014131044_SepidzSales`
- **`SepidzDailySales`:**
  - Columns: `SaleDate` (date), `SepidzBranchId`, `SepidzBranchTitle`, `BranchId` (FK → `dbo.Branches`, nullable, Restrict), `PayableTotal`, `TotalTax`, `TotalShippingCost`, `TotalDiscount`, `TotalDebit` (decimal 18,2), `InvoiceCount`, `FetchedAt`, `FetchedBy`.
  - **`NetSales`** is a **persisted computed column**: `[PayableTotal]-[TotalTax]-[TotalShippingCost]`.
  - **Unique** index on `(SaleDate, SepidzBranchId)`, plus an index on `(BranchId, SaleDate)`.
- **`SepidzBranchMaps`:** `SepidzBranchId` (PK), `SepidzTitle`, `BranchId` (FK, nullable), `Ignored`, `Source` (alias / auto / manual / none), `UpdatedAt`, `UpdatedBy`.
- **Applied to the dev DB** with `dotnet ef database update --configuration Release -c AppDbContext`.
- **Read-only check afterwards:**
  - Both tables, the computed column (persisted), the unique index and both FKs exist.
  - Existing counts are unchanged: Invoices 11, AppSettings 21, Branches 8, AppUsers 2. The new tables are empty.

### Services
- **`SepidzSalesService`** (`Application/Sepidz/SepidzSalesService.cs`):
  - `FetchRangeAsync`: at most **93 days**, no future days. It logs in once, makes one request per day, upserts each day, and **always logs out** in `finally`.
  - `UpsertDayAsync`: idempotent. It updates the existing `(day, branch)` rows and deletes a branch row for that day that Sepidz no longer returns, so the stored day always mirrors Sepidz.
  - New Sepidz branches get map rows automatically through `SepidzBranchMatcher`.
  - `SaveMappingsAsync` validates the input, marks the rows `manual`, and **re-points stored sales** with `ExecuteUpdate`.
  - `TestAsync`: reads the branch list, and also logs in and out if a login branch is set. It seeds the map rows.
- **`SepidzBranchMatcher`:**
  - Normalisation: ي/ك/ى, ZWNJ and spaces, tatweel and Persian digits. It strips «انبار», «شعبه», «فرش باکس» and «شیکاگو گریل».
  - Match order: **known alias** «قائم» → ErpFacilityId 11 (تجریش), then exact core match, then a unique containment match. Inactive branches are never suggested.
- **`SepidzFetchRunner`** (singleton): one global lock, so manual and nightly fetches never run at the same time. This matters because Sepidz allows a single session per user.
  - A manual fetch runs in the background and reports progress (`done/total/current/rows`).
- **`SepidzNightlyService`** (hosted, Tehran time): once a day after `NightlyTime`, if enabled and configured, it fetches **yesterday** as `system`. It reuses `NightlyPricingService.ShouldAttempt`.
- **`SalesComparisonService`:**
  - Sales come from `SepidzDailySales` with a mapped `BranchId`.
  - Shipped cost comes from **Active** invoices with a `BranchId`, by `SendDate`. Kind `goods` is always included; `staff_meal` only when the toggle is on. `center_consumption` and cancelled invoices are never included.
  - **Credit toggle:** the base sales are `NetSales`, or `max(0, NetSales − TotalDebit)` when credit is excluded. `Credit` is always reported separately.
  - **Food Cost %** = shipped ÷ base sales × 100, rounded to 2 decimals; null when sales ≤ 0.
  - **Buckets:** daily, weekly (the Iranian week starts on Saturday) or monthly (Jalali month). Buckets are clipped to the range and include periods with no data.
  - The result also lists **unmapped Sepidz sales** (not «نادیده») and branches that have shipments but no Sepidz mapping.
  - **Excel export** has three sheets:
    - «روز به روز»: one row per day and branch, with gross, tax, shipping, net, credit, base, invoice count, goods, staff meal, base shipped and %.
    - «خلاصه شعب».
    - «مشخصات»: the formulas, the toggles and the unmapped list.

### Endpoints
- **`api/sepidz`** (class-level Admin):
  - `GET/PUT settings`
  - `POST test-connection`
  - `GET/PUT mappings`
  - **Admin + Finance:** `POST fetch {from,to}` (returns 202 with the job), `GET fetch/{id}`, `GET fetch/latest`.
- **`api/sales-comparison`** and **`api/sales-comparison/excel`** (Admin + Finance): `from`, `to`, `branchId`, `granularity=daily|weekly|monthly`, `staffMeal` (default false), `credit` (default true).

### UI (`wwwroot/pricing`)
- **New view `#v-sales` «مقایسه فروش و بهای ارسالی»** in the «گزارش» nav group, for Admin and Finance (also added to `shared/js/shell.js`).
- **Filters:** date range with the quick chips, branch, period chips (روزانه / هفتگی / ماهانه), «شامل غذای پرسنلی» (off) and «شامل فروش اعتباری (بدهکاری)» (on).
- **KPIs:** net sales, shipped cost, overall %, and the last fetch.
- **Charts:**
  - An area chart of net sales vs. shipped cost, with a third line for credit when there is any. A picker chooses all branches or one branch; clicking a table row also selects that branch.
  - A **Food Cost %** line.
  - Bars of % per branch.
- **Table:** a comparison table with a totals footer.
- **Warnings** for unmapped branches.
- **«دریافت فروش» box:** range (default the last 7 days up to yesterday), start button, progress bar and status. A running job is picked up again when the page reopens.
- **Empty states:**
  - «اتصال سپیدز تنظیم نشده»: Admin gets a link to settings; Finance gets a hint to ask the admin.
  - «فروشی دریافت نشده»: a button to fetch the same range.
- **Settings, Admin only:**
  - **«اتصال سپیدز»** card: URL, user, password (write-only), login-branch select (filled by «تست اتصال»), the nightly flag and time, «تست اتصال» and «ذخیره اتصال سپیدز».
  - **«نگاشت شعب سپیدز»** table: each Sepidz branch maps to an ERP branch, «— نگاشت نشده —» or «نادیده». The suggestion is marked ★ and the source is shown as a badge. «ذخیره نگاشت» saves it.

### Tests: `Tests/PricingEngineTests/SepidzTests.cs`, 36 tests
- They use a fake `HttpMessageHandler` that imitates Sepidz. The real server is never contacted.
- **Login and token:**
  - The login body, query and token formats (JSON string, `{token}`, raw JWT).
  - The token is reused across days, and logout happens exactly once.
  - The `{Status:0}` retry.
  - Re-login on 401.
  - A wrong password gives a Persian message without the address or the password.
  - An unknown user, or a user without the login branch, is rejected before Login.
  - A network error hides the IP address.
- **Request body:** Tehran→UTC boundaries (3 days), fiscal year (current, and the previous Jalali year through the cached list), `Skip`/`Take`, paging (7 rows at 3 per page gives skips 0/3/6).
- **Allow-list:** every recorded call is in the allow-list with the right method; the only POSTs are Login, Logout and the report; `ISepidzClient` has no write methods.
- **Storage:** the net-sales formula (the computed column, checked against `SepidzDailySale.Net`); upsert idempotency and stale-row removal; the 93-day, future-day and not-configured guards.
- **Mapping:** auto-mapping of the 7 real titles, including the قائم alias, سعادت‌آباد with ZWNJ and ي; an unmatched name; an inactive branch. Mappings are editable and re-point stored sales; a later fetch keeps manual maps.
- **Comparison:** daily totals and %, cancelled and center consumption excluded; a branch without a mapping; unmapped sales; the staff-meal toggle; the credit toggle; weekly (from Saturday, clipped) and monthly (Jalali) buckets; empty states and validation; Excel sheets, headers, values and the toman divisor.
- **Secrets:** the password is encrypted, write-only and absent from every DTO and controller response (JSON checked **without** escaping, so Persian characters are compared literally).
- **Roles:** settings and mappings are Admin only; fetch is Admin and Finance; the comparison is Admin and Finance; Warehouse and Viewer get 403; no token gets 401.
- **Jobs:** nightly runs once a day after 05:00 for yesterday, only when configured. A manual background fetch reports progress and rejects ranges over 93 days.

### Verification
- **Build and tests:** `dotnet test -p:OutDir=…\nsbuild17\` gives **456 / 456 passing** (420 before plus 36 new).
- **JavaScript:** `node --check` passes on all 8 JS files, and all 20 inline `<script>` blocks parse.
- **Screenshots** in `FlylandBranchApp\_bmad-output\ns-sepidz-screens\`, with `report.json`. Each scenario was captured at 1440 and 375 px:
  - daily, all branches;
  - weekly with credit off and staff meals on;
  - monthly with the تجریش branch picked;
  - not configured, as Admin and as Finance;
  - no sales;
  - fetch in progress;
  - the settings card with the mapping table.
- **Screenshot results:** no JavaScript errors and no horizontal page overflow in any shot.
  - They were taken with headless Chrome against a local static server on 127.0.0.1:5393 that injects a stubbed `fetch`. No app server, ERP or Sepidz was involved.
  - The stub server was stopped afterwards. Port 5274 was not touched.

## What the human must do
1. **In Sepidz, create a dedicated report-only user**, for example `ns-report`:
   - permission on «بررسی فروش ← مقایسه فروش شعب» (`RestaurantSale:SaleReview` / `BranchSaleComparison`);
   - active in one branch, which becomes the login branch;
   - no other use. Logging in from the app ends any other session of that user, and a person logging in as that user would end the app's session.
2. **In «تنظیمات و اتصال» → «اتصال سپیدز»:**
   - enter the username and password;
   - press «تست اتصال» to load the branch list;
   - pick «شعبه‌ی ورود»;
   - press «تست اتصال» again to verify the login;
   - press «ذخیره اتصال سپیدز».
3. **Confirm the mapping table:**
   - قائم → تجریش is pre-filled.
   - Check the auto-suggestions.
   - Decide **«سازمانی»**: is there a Sepidz branch for it? If not, it stays without sales and the page warns about it.
   - Set any other Sepidz branch to «نادیده» if it should not count.
4. **Decide on credit sales** (شمرون بورانی is 100 % `TotalDebit`). The toggle defaults to ON.
5. **Backfill:** on «مقایسه فروش و بهای ارسالی» → «دریافت فروش», at most 93 days per run.
6. **Restart the app**, so the dev or prod server serves the new API and hosted service.

## Gaps / open
- **Not exercised against the real Sepidz.** No credentials exist, and logging in was forbidden. These are inferred from main.js and need confirming on the first «تست اتصال»:
  - the exact login response shape (JWT string vs. `{token}`; both are handled);
  - whether `GetUserList` and `ReadBranchLookUp` are anonymous;
  - whether `FiscalYear/FiscalYear` is a plain GET list.
- **Credit exclusion is an assumption:** it subtracts `TotalDebit` from net sales (floored at 0). If debit sales carry tax or shipping, the result is slightly off.
- **Excluded from shipped cost:** invoices of inactive or deleted branches stay in the data, and invoices without a `BranchId` (center consumption) never count.
- **Nightly fetch** covers **yesterday only.** If the server was down that night, use the manual fetch. A missed day is not caught up automatically.
- **SQLite tests and the computed column:** SQLite stores decimals as text, so in tests the computed column is evaluated as REAL. The tests use exact values. SQL Server computes it as exact `decimal(20,2)`.
- **Single session per user:** a manual fetch and a person using the same Sepidz user would log each other out. The user must be dedicated.
- **Guide page:** «راهنمای استفاده» has no entry for the new page yet.
- **Dev server on 5274:** it was not listening at the end of this task, and this task did not stop it. It needs a (re)start to serve the new endpoints.
