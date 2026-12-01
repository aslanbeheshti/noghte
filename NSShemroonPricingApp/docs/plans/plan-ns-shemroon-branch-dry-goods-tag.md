---
title: 'NS Shemroon branch — «سفارش‌گذاری بار خشک» tag on MRP, ordering and requirement transfer issuances (ERP description)'
type: 'feature'
ticket: ''
baseline_revision: '5718784ebf1e0710a0104d3cf8f07ae77edc878c'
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

**Problem:** the ERP issuance has a «توضیحات» (`description`) field that people fill by hand. Transfer issuances created from the branch panel always send it empty, so dry-goods orders cannot be recognised in the ERP.

**Approach:**
- **Where:** the three branch-panel flows that create transfer issuances. In each, add an optional tag (checkbox) «سفارش‌گذاری بار خشک» at the final step, before the issuance is sent to the ERP.
  - «درخواست بار خشک MRP»: `mrp.html`, «ثبت».
  - «سفارش‌گذاری»: `order.html`, «ارسال به ERP», in both list and central orders. The checkbox goes inside the existing confirm dialog or next to the button.
  - «درخواست نیازمندی خودکار»: `requirement.html`, «ثبت».
- **When checked:** each transfer issuance that send creates is posted with `description: "سفارش گذاری بار خشک"`. That covers both issuances when the requirement flow splits semi-finished and normal items, and the remaining one on a resume.
- **When unchecked:** the ERP body is exactly as today, with no `description` key.
- **Default:** unchecked.

User request, 2026-11-16: «…در هر قسمتی که قابلیت سفارش‌گذاری و صدور حواله انتقال وجود دارد: درخواست بار خشک MRP، سفارش‌گذاری، درخواست نیازمندی خودکار، در پایان ثبت حواله انتقال و قبل از ارسال به ERP تگ سفارش‌گذاری بار خشک اضافه بشه؛ در صورت انتخاب این تگ، در قسمت توضیحات حواله انتقال در ERP این پیام نوشته شود: سفارش گذاری بار خشک».

## Boundaries & Constraints

**Always:**
- **Shared writer:** the description goes through `IssuanceWriter` as an optional parameter (default null = no `description` key). `RequirementCalculationService`'s private `CreateIssuanceAsync` gets the same optional parameter.
- **Unchanged bodies:** staff meal and every other caller send the same body as today; the exact-body tests must still pass.
- **Requests, additive only:** the three send/issue endpoints accept an optional JSON body `{ "dryGoods": true }`. A missing body or `false` means no tag, so old clients behave as today. No new routes, no renames, no DB change.
- **Fixed text:** exactly «سفارش گذاری بار خشک», defined as one constant in one place.
- **UI:** Persian, works at phone width. The checkbox state is sent with the final action and resets after a successful send.
- **ERP:** the only ERP writes are the existing issuance POSTs. Tests use fake ERP clients only.

**Never:**
- Free-text descriptions.
- Changing the issuance purpose, items or warehouses.
- Changing staff-meal, cost-center or receipt flows.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| MRP tagged | issue with `{dryGoods:true}` | ERP body has `description: "سفارش گذاری بار خشک"` | — |
| MRP untagged | issue with no body | Body identical to today (no description key) | — |
| Order tagged | send list or central order, tag checked | One issuance with the description | — |
| Order untagged | send without the tag | Exact body as today | — |
| Requirement split tagged | split branch, tag checked | Both issuances carry the description | — |
| Requirement resume | first issuance already sent, resume with tag | Only the second issuance is posted, with the description | — |
| Staff meal | Any | Body unchanged | — |
| Old client | POST with `{}` | No description | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Shared writer:** `Modules/Branch/Application/Services/IssuanceWriter.cs`. `PostDraftIssuanceRawAsync` (L54-84) builds the body; `CreateDraftIssuanceAsync` overloads are at L21/L32. Add an optional `description` that is added to the body only when not null. Staff meal calls it at `StaffMealService.cs:499`; leave that call unchanged.
- **MRP:**
  - `Modules/Branch/Controllers/MrpController.cs` L76-91, `issue?mode=`: add an optional `[FromBody]` DTO.
  - `MrpService.IssueAsync` L152-230 and its private `CreateDraftIssuanceAsync` L282-289.
  - UI `wwwroot/branch/mrp.html`: `#issueBtn` L566, `issueMrp()` L593-607.
- **Orders:**
  - `BranchOrderController.cs` L124-126, `orders/{id}/send`.
  - `BranchOrderService.SendAsync` L582-701; the call is at L649-651.
  - UI `wwwroot/branch/order.html`: `#sendBtn` L227, handler L1156, `orderAction` L997-1013, `confirmDialog` (`wwwroot/branch/js/common.js:150`).
- **Requirement:**
  - `RequirementCalculationController.cs` L54-71.
  - `RequirementCalculationService.IssueAsync` L151-283, with the split at L227/L239/L245; the private `CreateIssuanceAsync` is at L336-373.
  - UI `wwwroot/branch/requirement.html`: «ثبت» L534, `issueRequirement()` L583-601.
- **Tests:**
  - Reuse `IssuanceWriteSafetyTests.ScriptedWriteErp` (L64-79), `BranchOrderTests.FakeErp`, `BranchCentralOrderTests.FakeErp`, `MrpReworkTests.RecordingWriteErp`, and `BranchIssuanceCostCenterTests.RecordingErp` (JsonDocument property check).
  - Exact-body asserts at `BranchOrderTests` L479/L706 and `BranchCentralOrderTests` L223 must keep passing. `StaffMealTests` is the regression guard.
- **Docs:** `DEPLOY.md` note.

## Tasks & Acceptance

**Execution:**
- [x] `IssuanceWriter` and requirement writer: optional description.
- [x] Three endpoints: optional `{dryGoods}` body; services pass the constant text.
- [x] Three pages: the checkbox, sent with the final action.
- [x] Tests for every matrix row; DEPLOY.md note.

**Acceptance Criteria:**
- Given an order sent with «سفارش‌گذاری بار خشک» checked, when it is sent to the ERP, then the posted issuance body contains `description: "سفارش گذاری بار خشک"`. Without the tag the body is byte-identical to today's.

## Implementation Notes

- **Constant:** `IssuanceWriter.DryGoodsDescription = "سفارش گذاری بار خشک"` plus `IssuanceWriter.DescriptionFor(bool)` (true → text, false → null). The requirement service uses the same helper.
- **Body:** `IssuanceWriter.PostDraftIssuanceRawAsync` and `RequirementCalculationService.CreateIssuanceAsync` keep the original anonymous object when `description == null`, so untagged bodies stay byte-identical. When tagged, a second anonymous object has the same keys in the same order with `description` appended last. Staff meal's call (`StaffMealService.cs:499`) is unchanged and never passes a description.
- **Services:** `IMrpService.IssueAsync`, `IRequirementCalculationService.IssueAsync` and `IBranchOrderService.SendAsync` each get an optional `bool dryGoods = false` as the last parameter. The requirement service applies it to every POST in that call (both halves of a split; only the remaining one on resume).
- **Endpoints:** a new DTO `Modules/Branch/Application/Common/DryGoodsTagRequest.cs` (`bool DryGoods`). Each of the three actions takes `[FromBody(EmptyBodyBehavior = Allow)] DryGoodsTagRequest? request = null`, so a missing body, `{}` or `false` means no tag. No new routes.
- **UI:**
  - `mrp.html` and `requirement.html` render `<label class="chk">` above the «ثبت» row (`#mrpDryGoods`, `#requirementDryGoods`). It is sent as `{ dryGoods }` and cleared after a successful issue.
  - `order.html` has `#dryGoodsWrap` next to «ارسال به ERP», shown and hidden with `#sendBtn` (list and central orders alike). Only `send` sends `{ dryGoods }`; approve and return still send `{}`. The confirm message mentions the tag when it is checked. The checkbox is cleared after a successful send and on «سفارش جدید».
  - The global `[hidden]{display:none!important}` in davur.css hides the `.chk` label.
- **Tests:**
  - `IssuanceWriteSafetyTests`: the constant; MRP tagged/untagged with the exact body; requirement split tagged (both bodies); resume tagged (only the second body); requirement untagged with the exact body.
  - `BranchOrderTests`: list order tagged via the controller; untagged/old client (null, `{}`, false) with the exact body.
  - `BranchCentralOrderTests`: central order tagged.
  - `MrpReworkTests`: MRP and requirement controllers pass the flag, and a missing body means false; `{}`/false/true JSON binding plus `EmptyBodyBehavior.Allow` on all three actions; text checks on the three pages.
  - The existing exact-body asserts and `StaffMealTests` pass unchanged.

- **Review fixes (2026-11-16):**
  - `DryGoods` is now `bool?`, so `{"dryGoods":null}` means no tag instead of a 400.
  - `order.html` `openOrder` clears the tag.
  - On mrp and requirement, the checkbox is disabled while the request is in flight; requirement's «ثبت» is disabled too.
  - A hint line «توضیحات حواله در ERP: سفارش گذاری بار خشک» shows when the box is ticked. On requirement, after a partial issue (the refused or timed-out second issuance), the hint says only the remaining issuance gets the tag.
  - `RequirementCalculationController.cs` line endings are restored to LF.
  - Tests:
    - requirement controller with `{}`, `false` and `null`;
    - staff-meal `AssertBody` checks there is no `description`;
    - the page asserts use stable markers.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-16)

**Verdict counts:** high 0, medium 2, low 10, false 2, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Tag carries over to another opened order (openOrder doesn't clear) | medium | patch | Clear in openOrder |
| 2 | `{"dryGoods":null}` → automatic 400 | medium | patch | bool? |
| 3 | RequirementCalculationController rewritten (line endings) | low | patch | Restore endings |
| 4 | MRP/requirement pages: checkbox not disabled while busy; requirement button not disabled; no preview of the text | low | patch | Disable + hint |
| 5 | Resume may tag halves differently | low | patch | UI note (split is off in Shemroon) |
| 6 | Test gaps (requirement {}/false/null, staff meal no description); brittle snippet asserts | low | patch | Tests |
| 7 | Constant uses a space, label uses ZWNJ | low | reject | Frozen intent: exact text as the user wrote it («سفارش گذاری بار خشک») |
| 8 | Tag not stored locally | low | reject | Plan: no DB change; ERP description is the record |
| 9 | Body built in four places | low | reject | Keeps untagged bodies byte-identical; no named harm |
| 10 | Non-JSON content type now 415 | low | reject | Only our own pages call these endpoints, always JSON |
| 11 | DryGoodsTagRequest in Application.Common | low | reject | Cosmetic |
| 12 | ERP may not accept description | false | reject | The ERP swagger RegisterIssuanceModel lists `description` (nullable string) |
| 13 | DEPLOY gaps (which field to check) | false | reject | DEPLOY already asks the user to check «توضیحات» on a tagged test issuance |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild93\'` -- expected: all pass, 1 known skip

**Manual checks:**
- Local: the checkbox appears on the three pages.
- Do NOT press the final send/issue against the real ERP.

**Results (2026-11-16):**
- Full suite: 1408 passed, 1 known skip, 0 failed.
- Targeted run (DryGoods, StaffMeal and the existing exact-body send tests): 137 passed.
- `node --check` passes on the inline scripts of `mrp.html`, `requirement.html` and `order.html`.
- The running local server serves the new markup on all three pages (checked with curl).
- Not checked visually while signed in: that would need a branch login plus an MRP/requirement run or an approved order against the real ERP. The send/issue was never pressed.
- Open for the user: send one tagged test issuance against the real ERP and confirm the text lands in «توضیحات». Whether the ERP API accepts `description` is unverified, because the API has no public docs.
