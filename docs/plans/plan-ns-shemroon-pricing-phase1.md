---
title: 'NS Shemroon Pricing App — phase 1: foundation, pricing engine, daily price snapshots'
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

**Problem:** The finished and semi-finished products of NS Shemroon (نگین سلامت شمرون) have no daily cost price. The claude.ai prototype (`Downloads\ns-shemroon-pricing.html`) has two problems: it calls the ERP from the browser, and it keeps its data in IndexedDB. Both make it unusable for real work.

**Approach:** Build a standalone .NET 10 app, `NSShemroonPricingApp`, following the FlylandBranchApp patterns. A server-side ERP client feeds a multi-level BOM pricing engine that uses two methods: the moving average for the current period at one reference warehouse, and the last purchase price. Daily price snapshots are stored in SQL Server, both manual and nightly. The UI is the prototype's pages, with the same look and colors: daily pricing, price history, settings, and login. Access depends on the user's role.

## Boundaries & Constraints

**Always:**
- The app only reads from the ERP. Only `POST /auth` and GET calls are allowed.
- Business dates are Tehran dates. The UI shows Jalali dates.
- ERP credentials stay on the server, AES-encrypted the same way as `ErpCredentialProtector`.
- Every API endpoint except login checks the session token and the role.
- Every cost row keeps its warnings: a missing price, a missing unit conversion, a BOM cycle, zero stock.
- Overhead and labor are cost components in the settings and the snapshot schema, but stay disabled. While disabled their amount is 0 and the UI shows «غیرفعال».

**Never:**
- Never call the ERP's write or calculation endpoints (`/financial-periods/{id}/calculations`, `/sub-assemblies`, `bom-calculations`, or any status/PUT call).
- No browser-to-ERP calls. No IndexedDB or localStorage for business data. localStorage is only for the session token, as in Flyland.
- Branch invoices, A5 print, and the invoice list are out of scope. They are phase 2, recorded in `deferred-work.md`.
- No changes to FlylandBranchApp or NSSemroonBranchApp.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Happy path | Date = today, reference warehouse set, ERP up | Each BOM product gets a row with the last price, the moving average, the difference %, and a cost tree | — |
| Multi-level BOM | A final product uses a semi-finished product | The semi-finished product's per-unit cost × the converted quantity rolls up | — |
| Same raw item, different variant lists | Two BOMs list different PFAs for one product | Each line is priced with its own PFA set. The cache key is productId + sorted PFA ids | — |
| Zero stock at the reference warehouse | runningQty ≤ 0 | The average falls back to the last incoming fee | Warning shown |
| No kardex rows | Product not in the period | Average is null and the row is incomplete | Warning shown, the run continues |
| BOM cycle | A→B→A | The cycle branch costs 0 | «حلقه در BOM» |
| Missing unit conversion | No conversion in either direction | Rate is 1 | Warning shows the unit names |
| ERP auth fails or ERP is down | Wrong creds or a network error | The run ends as Failed with a Persian message | Nothing is saved |
| Re-save the same date | A snapshot exists for D | Replace it, after confirmation in the UI | The previous snapshot is overwritten in one transaction |
| Nightly job | No snapshot for today at the run time | Compute and save with Source=Nightly | Logged. Retries the next night |
| Unauthorized role | A Viewer calls run or save | 403 | — |

## Decisions (2026-10-03)

- Roles: Admin (everything, including settings and users), Finance (run and save pricing, history), Viewer (history only). The Warehouse role comes in phase 2.
- Last price: use the ERP `last-purchase-price` as is. When the price date is before today, add the warning «آخرین قیمت خرید تا امروز است، نه تا تاریخ مبنا».
- Unit basis: a BOM's quantity is per 1 unit of the PFA. The last-purchase `fee` is per PFA unit and is divided by `unitFactor`. Implement this and keep it in one place in the engine, so it can be corrected after checking against real ERP data.
- Cost components: Waste %, Overhead and Labor are all in the settings and the snapshot schema, and all disabled (amount 0, the UI shows «غیرفعال»).
- Nightly snapshot: 06:00 Asia/Tehran, configurable in the settings.
- The plan stays one unit even though it is about 2200 tokens, because it is one cohesive goal.

</frozen-after-approval>

## Code Map

- `FlylandBranchApp/Infrastructure/ErpClient/ErpClient.cs`, `ErpClientFactory.cs`, `Application/Interfaces/IErpClient.cs`, `Application/Common/ErpSettings.cs`: copy the token cache, the retry on 401, and `ErpException`. Change the namespace.
- `FlylandBranchApp/Infrastructure/Auth/{PasswordHasher,ErpCredentialProtector,AuthService,CurrentUserService}.cs` and `Domain/Entities/{BranchUser,UserSession}.cs`: copy the auth pattern (PBKDF2 hash plus an opaque session token in the DB). Rename BranchUser to `AppUser` with `Role` set to Admin, Finance, or Viewer. Drop the facility fields.
- `NSSemroonBranchApp/Program.cs:63-104`: copy the bootstrap of the first Admin from `Bootstrap:*` config, and the `/api/dev` 404 outside Development.
- `FlylandBranchApp/Infrastructure/BackgroundJobs/DailyInventorySnapshotService.cs`: the BackgroundService delay loop. Use the Tehran time zone, not `DateTime.Now`.
- `FlylandBranchApp/wwwroot/js/common.js`: the `apiGet`/`apiPost` pattern with a Bearer token and a redirect on 401.
- `Downloads/ns-shemroon-pricing.html`: the source of the CSS, layout, Jalali utilities and date picker, and the engine logic (`makeEngine`, around line 538). Port the engine to C# with the fixes from the matrix.
- ERP (Swagger `Downloads/swagger (6).json`) endpoints used:
  - `/products` and `/product-feature-applicabilities`, paged with `{totalItems, items}`
  - `/boms/{date}`
  - `/facilities`
  - `/financial-periods`
  - `/financial-kardices/period/{p}/facility/{f}/product/{id}`
  - `/purchase-invoices/last-purchase-price?ProductFeatureApplicabilityId=` returns `{fee}`
  - `/unit-of-measures/{id}/conversions/{to}` returns `{rate}`
  - Responses are wrapped as `{succeeded, result, error}`.

## Tasks & Acceptance

**Execution** (all paths are under `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp\`):
- [ ] `NSShemroonPricingApp.csproj`, `.slnx`, `Properties/launchSettings.json` (ports 5274/7234), `appsettings*.json` -- scaffold the net10 web app with EF SqlServer and ClosedXML. The database is `NSShemroonPricingApp`. A new encryption key goes in the Development settings only.
- [ ] `Infrastructure/ErpClient/*`, `Application/Interfaces/IErpClient*.cs` -- ERP client and a typed `ErpReader` that unwraps `result` and pages through results.
- [ ] `Domain/Entities/{AppUser,UserSession,AppSetting,PriceSnapshot,PriceSnapshotItem}.cs`, `Infrastructure/Persistence/AppDbContext.cs`, `Migrations/*` -- schema:
  - `PriceSnapshot` has a unique PriceDate. It also stores the period, the facility, Source, CreatedBy and CreatedAt.
  - `PriceSnapshotItem` stores the PFA, product, code, title, kind, unit, LastPrice, AvgPrice, Overhead, Labor, Warnings, and a DetailJson tree.
- [ ] `Infrastructure/Auth/*`, `Controllers/AuthController.cs`, `Controllers/UsersController.cs` -- login, logout, me, and Admin-only user CRUD with roles.
- [ ] `Application/Services/SettingsService.cs`, `Controllers/SettingsController.cs` -- ERP connection (encrypted password, test button), reference warehouse, period (auto or a fixed id), ProductType codes, the multi-variant rule, company name, currency, nightly time, and cost components (disabled).
- [ ] `Application/Pricing/PricingEngine.cs` -- port of the prototype engine with the fixes. Concurrency is capped with a SemaphoreSlim of 6.
- [ ] `Application/Pricing/PricingRunService.cs`, `Controllers/PricingController.cs` -- background run with progress polling (`POST runs`, `GET runs/{id}`), save the snapshot, Excel export.
- [ ] `Infrastructure/BackgroundJobs/NightlyPricingService.cs` -- nightly snapshot at the configured Tehran time if today has none.
- [ ] `Controllers/HistoryController.cs` -- history query by date range and text, plus Excel export.
- [ ] `wwwroot/{login.html,index.html,css/app.css,js/*.js}` -- the prototype's pricing, history and settings pages backed by the API. Nav items are hidden by role. The invoice nav items are not shown.
- [ ] `Tests/PricingEngineTests` -- unit tests on the engine with a fake ERP reader, one test per matrix row.

**Acceptance Criteria:**
- Given a fresh database and Bootstrap config, when the app starts, then one Admin exists and can log in.
- Given an Admin saved the ERP creds and the reference warehouse, when «تست اتصال» is pressed, then the facilities and periods are listed.
- Given a Finance user, when they run pricing for a date and save, then History shows those rows and Excel downloads them with Jalali dates.
- Given a Viewer, when they open the app, then only History is visible and run, save and settings return 403.

## Implementation Notes

- 2026-10-03: the implementation subagent built `NSShemroonPricingApp`: the build has 0 errors, 23 tests pass, the dev database was created, and it was checked end to end against a local mock ERP.
- The orchestrator then made two changes:
  - (a) The row unit label is now the product's base unit when `unitFactor` is not 1, because `UnitBasis` returns the price per base unit.
  - (b) `NightlyPricingService.TickAsync` is now internal, and `Tests/PricingEngineTests/NightlyJobTests.cs` was added. It checks that the job saves with Source=Nightly and skips when a snapshot already exists, so the "Nightly job" matrix row is fully covered. 25 of 25 tests pass.
- Known leftovers in the dev database: test users `fin1` and `view1`, mock snapshots for 2026-10-01 and 2026-10-03, and ERP settings that point at a mock (`http://localhost:5299`).

## Design Notes

- Kinds come from `ProductType` codes in Settings (default 1=raw, 2=semi, 3=final). A product that has a BOM is priced as manufactured, whatever its type.
- A row's cost is per unit of its PFA: Σ(ingredient qty converted to the child product's unit × child unit cost) ÷ `unitFactor`. This follows the unit-basis decision.

## Verification

**Commands:**
- `dotnet build` -- expected: 0 errors
- `dotnet test` -- expected: all engine tests pass
- `dotnet ef database update` -- expected: the database is created

**Manual checks:**
- Run the preview, log in as the bootstrap Admin, and use each page as each role. Pricing with real ERP data needs a test login entered locally by the user.

## Review Triage Log

### Pass 1 (2026-10-03). Lenses: blind-hunter, edge-case-hunter, verification-gap, intent-alignment

Verdict counts: high 0, medium 7, low 9, false 6, maybe-false 2, plus 7 verification gaps (pre-verified, patch). No intent_gap and no bad_plan, so there is no loopback.

| # | Finding | Verdict | Route | Evidence |
|---|---|---|---|---|
| 1 | Test connection or save keeps the stored ERP password when the base URL or username changes, so the credentials can be sent to any host | medium | patch | `SettingsController.TestConnection` falls back to the saved decrypted password and uses the URL from the request. `SettingsService.SaveAsync` keeps `ErpPasswordEncrypted` when the password is empty |
| 2 | ERP 500/408/429 per item (and 500 from /auth) are swallowed as "no data", so a run with missing prices "succeeds" | medium | patch | `ErpException.IsFatal` is limited to 0/401/403/502-504. `ErpReader` catches `!IsFatal` and returns null |
| 3 | Selecting تومان only changes the label, so rial amounts are shown 10× too high | medium | patch | `Currency` appears only in labels, DTOs and validation. No conversion anywhere |
| 4 | History search misses ي/ك vs ی/ک | medium | patch | `HistoryController.cs:191` uses plain `Contains(term)`. ERP titles mix Arabic and Persian letters |
| 5 | A BOM cycle row is not flagged incomplete | low | patch | The cycle node returns 0 with `HasCycle`, and `IncompleteLast/Avg` is never set. Direct correction |
| 6 | Paging stops after page 1 when `totalItems` is missing | low | patch | `GetPagedAsync` sets total=0, so `all.Count >= total` is true. Direct correction (fall back to `items.Count < PageSize`) |
| 7 | Docs say "per PFA unit" but the code returns per base unit | low | patch | `PricingModels.cs:51`, `PriceSnapshotItem.cs:5` and `IErpClientReader.cs:18` contradict `UnitBasis` |
| 8 | Front-end poll stops for good after one network error | low | patch | `app.js` `poll()` has no retry on a fetch failure. Direct correction |
| 9 | Jalali day 31 in months 7-12 shifts silently into the next month | low | patch | `jalali.js` `jToIso` checks `p[2]>31` only. One-line correction with `jMonthLen` |
| 10 | Verification gap: `ErpReader` fatal/non-fatal, `Unwrap` and paging are untested | gap | patch | Pre-verified by the lens |
| 11 | Verification gap: settings to engine options mapping in `PricingRunService.ComputeAsync` is untested | gap | patch | Pre-verified |
| 12 | Verification gap: no-facility, no-period and fixed-period engine paths are untested | gap | patch | Pre-verified |
| 13 | Verification gap: role tests build their own attribute instead of reading it from the controllers | gap | patch | Pre-verified |
| 14 | Verification gap: Save 409 `needsConfirm` gate is untested | gap | patch | Pre-verified |
| 15 | Verification gap: nightly "manual save during compute wins" is untested | gap | patch | Pre-verified |
| 16 | Verification gap: `SettingsService` password-keep and round trip are untested | gap | patch | Pre-verified |
| 17 | Snapshot save race (double submit, or nightly vs manual in a millisecond window) gives a 500 or an overwrite | low | reject | Rare. A fix needs locking or serializable logic, so it adds complexity |
| 18 | Nightly: one failure loses the day; 06:00 is a partial-day price | false | reject | Matches the decision (06:00, retry next night) and the matrix row "Retries next night" |
| 19 | Runs hang indefinitely on a slow ERP | false | reject | `ErpClient.cs:39` sets `HttpClient.Timeout`, so calls cannot hang forever |
| 20 | `boms/{date}`, kardex, facilities and periods are not paged | false | reject | Swagger defines no PageNo/PageSize for these endpoints |
| 21 | `/api` fresh-DB AC fails without `Database.Migrate()` | false | reject | The plan's verification runs `dotnet ef database update` first. This is the same deploy pattern as Flyland/Semroon |
| 22 | Secrets in `appsettings.Development.json`; bootstrap re-promotion | low | reject | Dev-only file excluded from publish, no VCS. The bootstrap runs only when no Admin exists (same as Semroon) |
| 23 | Auth hardening (rate limit, session cleanup, malformed hash, HTTPS) | low | reject | Same as the Flyland pattern. HTTPS is handled by IIS on deploy |
| 24 | Fixed period not checked against the base date | low | reject | An explicit admin choice. A warning would add a branch |
| 25 | Kardex rows with unparseable dates kept; raw string sort | maybe-false | reject | Only matters if ERP mixes date formats in one response. Would be low; settle with a real kardex sample |
| 26 | Edge-case misc: `totalItems` not Int32, JSON type errors abort the run, cipher shorter than the IV, bad key length, api-version CR/LF, titles over 200 characters, concurrent admin demotion, concurrent Start, dates before the year 2000, Excel cap of 100k | low/maybe-false | reject | Each one either fails loudly or is unlikely in everyday use, and each fix adds guards |
| 27 | Intent alignment: tests do not reach the real ERP or SQL Server | maybe-false | reject | Known. Real-ERP verification needs a user-provided test login, already listed in the plan's manual checks |

- Pass 1 outcome: the implementer applied all the patches, adding `SettingsService.SameErpTarget` and 7 test groups. The orchestrator re-ran verification: build has 0 warnings, 55 out of 55 tests pass, and there are no pending EF model changes. A browser check against the mock ERP covered the admin login, a pricing run and the cost-tree drawer (roll-up sum matched by hand). The mock log shows only GET calls plus POST /auth.
