---
title: 'NS Shemroon pricing — AI chat assistant (Gemini) with robot-cat widget'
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

**Problem:** Users of the pricing panel («پنل مرکزی») have no quick way to ask how to use the app, or to ask simple questions about its data (invoice totals, saved prices, blocked transfers…) without opening several pages.

**Approach:** Add an original robot-cat chat widget (bottom-right, pricing panel only). It talks to a new server endpoint `POST /api/assistant/chat`, which calls Google Gemini (free tier) with function calling. Gemini can use only a fixed allow-list of read-only server tools, and every tool runs with the current user's role. The API key is stored encrypted server-side and never reaches the browser.

## Boundaries & Constraints

**Always:**
- **API key handling:**
  - The key is entered by an Admin in «تنظیمات و اتصال» and stored encrypted with the existing `ErpCredentialProtector`.
  - GET returns only a `HasApiKey` flag.
  - The key is never written to client code, logs, responses, or the handoff package.
- **Model:** the model name is configurable, default `gemini-2.5-flash`. There is also an enable/disable switch.
- **Role-gated tools:** each tool is declared to Gemini only if the current user's role may call the matching existing endpoint, and the server checks the role again when executing it.
  - Markup %, before-markup and after-markup amounts are returned only when `Roles.CanSeeMarkup(role)` is true.
  - Prices follow `CanSeePrices` and invoices follow `CanSeeInvoices`.
- **Limits:**
  - Message length: at most 1000 characters.
  - History: at most 20 turns, and the server trims the history the client sends.
  - Tool calls: at most 5 per user turn.
  - Gemini timeout: 30 s.
  - Rate limit per user: 10 per minute and 200 per day, kept in memory.
- **Persian errors:**
  - Key not configured or assistant disabled (with a hint for Admin).
  - Gemini 429 or quota exhausted.
  - Timeout.
  - Network or other failure.
  - Invalid input.
- **Logging:** only metadata — user id, tool names, duration, status. No prompt or response text.
- **Tests:** fake `HttpMessageHandler` only; no real Gemini calls.

**Never:**
- No tools that write data and no ERP writes. The assistant never edits anything.
- No widget in the branch module.
- No breaking renames of DB columns, tables, files, folders or URLs; changes are additive only.
- No EF migration (settings are key/value rows).
- Do not reuse the user's reference image. The mascot is our own inline SVG.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Help question | «چطور فاکتور شعبه بسازم؟» | Persian answer grounded in the guide text | — |
| Data question, allowed | Finance: «جمع فاکتورهای مهر شعبه X» | Gemini calls `invoice_totals`, then answers with the numbers | — |
| Data question, forbidden by role | Viewer asks about invoices | The tool is not offered; the answer says this role has no access | — |
| Markup asked by Warehouse | Warehouse asks about markup % | Tool output has no markup fields; the answer says it is not visible | — |
| No key / disabled | Key missing | 200 with `configured:false`; the widget shows a friendly message (Admin: «تنظیمات و اتصال») | — |
| Gemini 429 | Quota exceeded | 429 with «سهمیه‌ی رایگان هوش مصنوعی فعلاً تمام شده…» | Nothing logged except the status |
| Too many requests | 11th request within a minute | 429 with «لطفاً کمی صبر کنید…» | — |
| Tool loop | Gemini keeps calling tools | Stops after 5 calls and asks Gemini for a final answer without tools | — |
| Bad input | Empty message or more than 1000 characters | 400 with a Persian message | — |

</frozen-after-approval>

## Code Map

All paths below are under `NSShemroonPricingApp\`.

**Settings pattern to mirror**
- `Application\Sepidz\SepidzSettings.cs`:
  - It is a separate settings class, stored under the AppSettings key prefix `"Sepidz."`.
  - It has `PasswordEncrypted` and a DTO with `HasPassword`.
  - Mirror it as `"Assistant."` with `ApiKeyEncrypted`, `Model` and `Enabled`.
- `Infrastructure\Auth\ErpCredentialProtector.cs` provides `Encrypt` / `Decrypt` and is registered as a singleton at `Program.cs:40-43`.
- `Controllers\SepidzController.cs:46-50` shows the Admin-only `GET`/`PUT settings` pattern, where an empty password keeps the old value.

**Authorization**
- `Infrastructure\Auth\RoleAuthorizeAttribute.cs`: pricing-module only, rejects impersonation.
- `CurrentUserAccessor.Get(HttpContext)` returns `CurrentUserInfo`.
- The `Roles` class in `Domain\Entities\AppUser.cs:37-59` holds `CanSeeMarkup`.
- `DashboardService.cs:62-63` holds `CanSeePrices` and `CanSeeInvoices`.

**Read-only tool sources (reuse; do not modify)**

| Tool | Source | Roles |
|------|--------|-------|
| `dashboard_kpis` | `IDashboardService.GetAsync(role, from, to, ct)` and `ParseRange` | all roles |
| `invoice_totals` | `IInvoiceService.Query(InvoiceFilter{From,To,BranchId,Status,Kind})`; total = sum of `Total` over `InvoiceStatuses.Active`, as in `InvoicesController.List:61-114`. Markup policy as in `InvoicesController:50` | Admin, Finance, Warehouse |
| `saved_prices` | Same query as private `HistoryController.BuildQuery:179` (`PriceSnapshotItems` joined to `PriceSnapshots`, ی/ک normalisation). Re-implement read-only in the tool; **do not** change HistoryController | Admin, Finance, Viewer |
| `manual_prices` | `IManualPriceService.ListAsync` / `ItemsAsync` | same roles as `ManualPricesController` |
| `blocked_transfers` | `ITransferInvoiceService.ListAsync(kind, from, to, method, branchId, ct)` with `State == "blocked"`, plus `Reasons` | same roles as the TransfersController list |
| `sepidz_comparison` | `ISalesComparisonService.GetAsync(SalesComparisonQuery)` | Admin, Finance |
| `list_branches` | branch id/name list from the same source the invoice page uses | every role that has at least one branch tool |

**Usage guide**
- `wwwroot\pricing\js\app.js:458-490`: `GUIDE`, `GUIDE_ROUTINE`, `GUIDE_INIT` (about 7.5 KB).
- Copy a condensed Persian version into a server-side `AssistantGuide.cs` constant, used in the system prompt.

**HTTP client**
- Register a named client the way `Program.cs:84-85` does for Sepidz, with a 30 s timeout.
- Endpoint: `https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`. Send the key in the `x-goog-api-key` header, never in the URL, so it cannot end up in logs.

**Tests**
- `Tests\PricingEngineTests`: xUnit with in-memory SQLite.
- Fake handler pattern: `SepidzTests.cs:57`.
- User injection: `InvoiceMarkupTests.cs:95`.
- `EndpointTableTests.cs` audits routes and must list the new endpoints.

**Front end**
- Script order is at `wwwroot\pricing\index.html:1006-1010`; `App.get/post/put` live in `common.js:82-88`.
- The settings view is `#v-settings` (`index.html:821`), with the Sepidz card `#sz-card` at line 934.
- `loadSepidz` and `saveSepidz` are at `app.js:3294/3321`.
- Toasts sit fixed at bottom-left, z-index 70 (`davur.css:450`), so bottom-right is free.

## Tasks & Acceptance

**Execution:**
- [x] `Application\Assistant\AssistantSettings.cs` -- new settings class with prefix `"Assistant."` (`Enabled`, `Model`, `ApiKeyEncrypted`), a DTO with `HasApiKey`, an update request, and a load/save service mirroring Sepidz -- Admin config with the key kept server-side.
- [x] `Application\Assistant\AssistantGuide.cs` -- the condensed usage guide and the system prompt (Persian replies, use tools for numbers, never invent numbers, say when a role has no access, read-only) -- grounding.
- [x] `Application\Assistant\AssistantTools.cs` -- tool declarations (JSON schema) and an executor:
  - per-role filtering at both declaration and execution;
  - markup fields stripped unless `CanSeeMarkup`;
  - tool output capped at about 8 KB per call (top rows plus totals);
  - date parameters accepted as Jalali `yyyy/MM/dd` or ISO.
- [x] `Application\Assistant\GeminiClient.cs` -- builds the `generateContent` request with `tools.functionDeclarations`, parses `functionCall` and text parts, and maps 429, timeout and 5xx to typed errors -- isolates the HTTP code.
- [x] `Application\Assistant\AssistantService.cs` -- chat loop:
  - validate input;
  - trim history to 20 turns;
  - run a loop of at most 5 tool calls;
  - apply the per-user rate limiter (minute/day windows in a `ConcurrentDictionary`);
  - log metadata only.
- [x] `Controllers\AssistantController.cs` -- the API:
  - `POST api/assistant/chat` with RoleAuthorize for all 4 roles;
  - `GET api/assistant/status` (all roles: `{configured, enabled}`);
  - `GET`/`PUT api/assistant/settings` (Admin only).
- [x] `Program.cs` -- additive DI registrations and the named HttpClient `"Gemini"`.
- [x] `wwwroot\pricing\index.html` and `js\app.js` -- a new «دستیار هوشمند (Gemini)» card in `#v-settings` with enable toggle, model and key fields, plus a «کلید ذخیره شده» note -- admin UI.
- [x] `wwwroot\pricing\js\assistant.js` and `css\assistant.css`, included in pricing index.html only -- the widget:
  - **Mascot:** inline SVG robot-cat with a white head, orange ears, a dark visor with cyan blinking eyes, and an idle float. Honour `prefers-reduced-motion`.
  - **Panel:**
    - `role="dialog"` with a header «دستیار هوشمند»;
    - message list (`aria-live="polite"`), textarea (Enter sends, Shift+Enter adds a newline), typing indicator;
    - «پاک کردن گفتگو» button and the disclaimer line;
    - Esc closes and focus returns to the mascot;
    - full-width bottom sheet below 600 px.
  - **History:** kept in `sessionStorage`.
  - **Not configured:** friendly message from `/api/assistant/status`.
  - **Safety:** assistant text rendered as escaped text with simple line breaks, never `innerHTML` of raw model output.
- [x] `Tests\PricingEngineTests\AssistantTests.cs` -- covers the matrix with a fake Gemini handler:
  - help answer;
  - a tool call followed by the final answer;
  - role filtering (Viewer gets no invoice tool; Warehouse output has no markup fields);
  - not configured;
  - 429 mapping;
  - the 5-call cap;
  - rate limit;
  - input validation;
  - the API key never appears in the settings GET or in the chat response.

  Also update `EndpointTableTests` for the new routes.

**Acceptance Criteria:**
- Given an Admin saves a key, when the settings are reloaded, then the response has only `hasApiKey:true` and the stored value is encrypted.
- Given any pricing role on any pricing page, then the robot-cat appears bottom-right without overlapping toasts. Given a branch module page, it does not appear.
- Given a phone-width viewport, when the chat is opened, then it fills the bottom of the screen and is usable by keyboard.
- Given a browser network capture, then no request or response contains the API key.

## Implementation Notes

- 2026-10-24 built. 727 tests pass, plus the 1 known skip (`BranchReviewGapCredentialTests…ShortBase64`). `node --check` passes for assistant.js and app.js.
- Settings add `UseSystemProxy` (`Assistant.UseSystemProxy`, default **on**). This implements the Design Notes proxy option. Two named clients: `"Gemini"` (direct, `UseProxy=false`) and `"GeminiSystemProxy"`. `GeminiClient.Timeout` is 30 s and the HttpClient timeout is 35 s, so a slow call is reported as the typed Timeout error. Settings also accept `ClearApiKey`, and the card has a «حذف کلید» button.
- `list_branches` roles are Admin, Finance and Warehouse. Viewer has no branch tool, so it gets only `dashboard_kpis` and `saved_prices`.
- `invoice_totals` aggregates in memory, because SQLite cannot sum decimals in SQL. For CanSeeMarkup roles it adds `beforeMarkupTotal`, `afterMarkupTotal`, `markupAmount` and `markupPct`. Other roles get only `markupNote`.
- `manual_prices` uses `ListAsync` only. `ItemsAsync` would call the ERP and adds nothing.
- `blocked_transfers` uses method `avg`. Its default range is the current Jalali month.
- The model content is replayed as-is, including Gemini 2.5 `thoughtSignature`. Parts marked `thought:true` are never shown.
- Status codes: invalid input → 400; rate limit and quota → 429; timeout → 504; network, invalid key, missing model and 5xx → 502. Each comes with a Persian message.
- Manual check: run against the live dev server with a dummy key. The key did not appear in the PUT/GET/status responses or in the server log, and the key was cleared afterwards. The widget was checked with a stubbed `App` on the login page, because the token needed for a real browser login could not be used. Results: desktop panel at bottom-right; mobile 375 px bottom sheet at full width with the fab hidden; Esc returns focus to the fab; Enter sends; typing indicator shows; model HTML renders as text; the not-configured message disables the input. The widget is **not** yet checked inside a logged-in pricing page for each role.

## Plan Change Log

## Review Triage Log

## Design Notes

- **Tool selection per user.** `AssistantTools.ForRole(role)` returns only the allowed declarations, and the executor re-checks the role before running a tool. Defence in depth: the model cannot call a tool that was never declared to it.
- **Request flow per chat turn:**
  - `contents = history + user msg`.
  - Loop: POST, then:
    - if there are `functionCall` parts → execute them and append `functionResponse` parts;
    - otherwise return the text.
  - When the loop ends, make one final call with `toolConfig.functionCallingConfig.mode = "NONE"`.
- **Production note.** Gemini free tier may be unreachable or blocked from Iranian IPs. The client therefore uses the system proxy option the way ERP does (`UseProxy` follows a setting), so that ops can route it. This is a deployment concern, not a code blocker.

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir=C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild40\` -- expected: all tests pass except the known skipped test.
- `node --check wwwroot\pricing\js\assistant.js` -- expected: no syntax errors.

**Manual checks:**
- In the browser preview (`ns-shemroon-pricing`), check for every role:
  - with no key: the mascot shows and the not-configured message appears;
  - the settings card shows the key note after saving a dummy key, and the key never appears in network responses;
  - phone-width layout;
  - the branch pages have no widget.

### Review pass 1 (2026-10-24) — 4 lenses; verdicts: high 0 · medium 12 · low 13 · false 4 · maybe-false 0

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | ChatAsync catches only GeminiException; DB/parse/cancel → raw 500, log says 200 | medium | patch | AssistantService.cs catch block verified; add catch-all + cancel |
| 2 | Parse uses GetValue<string> → InvalidOperationException on odd JSON | medium | patch | GeminiClient.cs:166/181/187; merged with #1 root (unmapped exceptions) |
| 3 | sessionStorage history key fixed → next user on same tab sees prior user's data | medium | patch | assistant.js:8 STORE constant; Session.clear doesn't remove it |
| 4 | invoice_totals Take(50_000) silently truncates totals | medium | patch | AssistantTools.cs:404 |
| 5 | History ending in unanswered user turn → two consecutive user turns | low | patch | BuildContents has no trailing-user guard |
| 6 | gemini-2.5 thinking consumes maxOutputTokens 2048 → empty reply | medium | patch | GeminiClient.cs:97 |
| 7 | status/settings report ready when key cannot be decrypted | medium | patch | AssistantController.cs:44, AssistantSettings.cs:114 use IsReady only |
| 8 | 400 FAILED_PRECONDITION "location not supported" (Iran) maps to generic Server | medium | patch | map to Network so admin gets proxy hint |
| 9 | No whole-turn deadline; message says 30 s | medium | patch | up to 7 Gemini calls + tools |
| 10 | Invalid branch_id silently dropped → all-branch total shown as one branch | medium | patch | AssistantTools.cs:386/544/578 |
| 11 | ReadAsStringAsync throw leaks HttpResponseMessage | low | patch | GeminiClient.cs:121-137 |
| 12 | Gemini error.status not logged → undiagnosable 400s | low | patch | log non-sensitive error.status only |
| 13 | No disclosure that business data is sent to Google | medium | patch | add note on settings card |
| 14 | byBranch grouped by title; latest unordered | low | patch | AssistantTools.cs:419/423 |
| 15 | saved_prices / sepidz_comparison have no range cap | medium | patch | dashboard/transfers cap, these don't |
| 16 | TryParseDate accepts nonsense years | low | patch | trivial range check |
| 17 | Clear chat during in-flight request → orphan reply | low | patch | trivial generation counter |
| 18 | Typed message lost on error | low | patch | restore input |
| 19 | 4 of 7 tools never executed in tests | medium | patch | verification-gap, pre-verified |
| 20 | Auth/Model error mapping untested | medium | patch | verification-gap |
| 21 | Proxy toggle untested | low | patch | verification-gap |
| 22 | Blocked / undecryptable key / Tehran-day boundary untested | low | patch | verification-gap |
| 23 | Tool role table tested against itself, not real RoleAuthorize attributes | medium | patch | intent-alignment; read controller attributes in test |
| 24 | saved_prices duplicates HistoryController.BuildQuery | low | defer | refactor beyond this change |
| 25 | Guide text copied into C#, can drift | low | defer | needs shared source |
| 26 | No "test connection" for Gemini | low | defer | new surface |
| 27 | No JS test infra for widget | low | defer | repo verifies UI manually |
| 28 | Promo card / guide nav removal "unplanned" | false | reject | user explicitly asked for both in this session |
| 29 | Case-sensitive code search in saved_prices | false | reject | SQL Server default collation is case-insensitive; SQLite only in tests |
| 30 | Client can fabricate model turns | false | reject | tools re-check role on execution; user can only mislead their own answer |
| 31 | Rate limit counts failed requests | low | reject | defensible design; refund adds surface |
| 32 | Concurrent first-time settings save / concurrent clear-key | low | reject | rare admin race, needs extra guards |
| 33 | Last-resort cap path cuts totals | low | reject | only after row trimming fails; rare |
| 34 | Invalid saved_prices kind → empty | low | reject | enum declared to Gemini |
