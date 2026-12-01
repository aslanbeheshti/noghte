---
title: 'NS Shemroon branch — «انحراف مصرف روزانه»: staged sales issuances (stock-capped stage 1, «ناقص» items resolved by later stages or closed without issuance), variance on consumption-per-sales'
type: 'feature'
ticket: ''
baseline_revision: '33a001dfc0e4bc8240a6bb72377bbbfaaf7ea33a'
created: '2026-11-23'
status: 'built'
route: 'full'
route_source: 'auto'
review: 'thorough'
review_source: 'auto'
lenses_ran: ['blind-hunter', 'edge-case-hunter', 'verification-gap', 'intent-alignment']
review_loop_iteration: 0
context: ['plan-ns-shemroon-branch-consumption-variance.md', 'plan-ns-shemroon-branch-variance-issuance-stock.md', 'plan-ns-shemroon-branch-variance-packaging-deep.md']
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem.** Today each branch-day gets exactly one sales issuance (purpose 9) covering everything the BOM explosion says was consumed. When the branch's ERP stock is short for some items, the whole issuance is blocked or wrong, and the variance cannot be computed until that one issuance is confirmed.

On 2026-11-23 the user asked to issue in stages:
- Stage 1 issues every item that has stock.
- The rest stay tagged «ناقص» until they are resolved.
- Variance can be computed as soon as the first issuance is done.
- The variance must show which items have no sales issuance.
- The variance must include a column with consumption according to sales.

**User decisions, 2026-11-23:**
- **Partial stock:** issue **up to the available stock**. Example: stock 2, needed 6 → issue 2, and 4 stay «ناقص».
- **Resolving «ناقص» items:** two ways.
  - **«حواله‌ی مرحله‌ی بعد»:** re-read stock and issue what now has stock.
  - **«بستن بدون حواله»:** mark an item's remaining quantity as closed with no issuance, with a reason.
- **Variance formula:** computed closing = opening + receipts − other issuances − **consumption per sales** (the BOM explosion qty). Issued and not-issued quantities are shown next to it.
- **ERP writes:** **several purpose-9 sales issuances per branch per day** are allowed, one per stage, each posted and then accepted. This replaces the old "one per branch per day" rule. CLAUDE.md is updated accordingly.

**Approach**

1. **Required lines («مصرف طبق فروش»).** This is the day's explosion: layer 1, plus packaging down to the last layer, channels applied, exclusions applied. It is **frozen when stage 1 is posted**, stored as today's `SalesLinesJson`. Re-fetching sales after that is blocked, as it is today once an issuance exists.
2. **Stage preview.** For each required item:
   - **Already issued:** the sum of all stages that are Posted or Issued.
   - **Closed without issuance:** the closed quantity.
   - **Remaining:** required − issued − closed.
   - **Current ERP stock:** a live GET.
   - **Proposed:** min(remaining, max(stock, 0)).
   - Lines with proposed > 0 form the stage's issuance lines.
   - Items still showing remaining > 0 after this are tagged **«ناقص»**, with the missing quantity.
3. **Posting a stage.**
   - One stage is in flight at a time. The same safety state machine as today is used per stage: Pending → Posted → Issued, with timeout leading to Unknown and «بررسی در ERP».
   - The stale-view hash is computed over the proposed lines.
   - The ERP description includes «مرحله‌ی N».
   - A new stage cannot be posted while another stage is still Pending, Unknown or Posted.
4. **«بستن بدون حواله».**
   - Done per item: SuperAdmin only, with a reason that is required.
   - It sets the closed quantity to the item's current remaining.
   - It can be undone by SuperAdmin as long as the day is open.
5. **Compute variance.**
   - **Allowed as soon as at least one stage is Issued.** «ناقص» items do not block the computation.
   - **Columns:** موجودی ابتدای روز, رسیدها, حواله‌های خروج (other purposes; **all** of this module's sales issuances are excluded by ERP id), **مصرف طبق فروش**, **حواله‌ی فروش صادرشده**, **بدون حواله**, موجودی پایان روز (محاسبه) = ابتدا + رسید − حواله‌های دیگر − مصرف طبق فروش, شمارش‌شده, انحراف, مبلغ.
     - **بدون حواله** = remaining + closed. Rows with a value here get a «بدون حواله» / «ناقص» tag.
   - **Header summary:** the count of items with no or partial issuance.
6. **Close day.**
   - Refused (409) while any stage is Pending, Unknown or Posted.
   - Allowed with «ناقص» items left, behind a confirm dialog that lists them.
   - The existing count and recompute guards stay.
7. **UI (step ۲ on `variance.html`).**
   - A list of stages, each with number, reference, status, line count and time.
   - Current preview columns: مصرف طبق فروش, صادرشده, باقی‌مانده, موجودی ERP, این مرحله, وضعیت (ناقص / کامل / بسته بدون حواله).
   - Buttons: «صدور حواله‌ی مرحله‌ی N», the existing confirm / check-in-ERP buttons for the in-flight stage, and per-item «بستن بدون حواله» for SuperAdmin.
   - The preview Excel export includes these columns.
8. **Compatibility.**
   - Existing days that have the old single issuance are treated as **stage 1**, through an additive data migration.
   - Day-level `SalesIssuance*` fields stay, kept as a summary (status of the latest stage; Issued once any stage is Issued) so «جمع‌بندی انحراف مصرف شعب» and older code keep working.

## Boundaries & Constraints

**Always**
- **Additive branch migration `ConsumptionVarianceIssuanceStages`.** It adds:
  - table `branch.ConsumptionVarianceIssuances`: day id, stage no, status, ERP id, reference, lines JSON, lines hash, created/updated/accepted at and by; unique on (day, stage);
  - table `branch.ConsumptionVarianceItemClosures`: day id, item, unit, closed qty, reason, by/at, undone flag;
  - new nullable line columns on `ConsumptionVarianceLines`: `RequiredSalesQty`, `IssuedSalesQty`, `NotIssuedQty`;
  - a data copy of existing day issuances into stage 1.
  - No renames and no drops. The existing `SalesQty` column keeps meaning "sales consumption used in the formula".
- **ERP writes:** only purpose-9 post and accept, one stage at a time, never more than the remaining quantity per item. Everything else is GET.
- **Unchanged:** access rules (flag / SuperAdmin) and the strict read rules.
- **Tests:** fake ERP only. Every new endpoint goes into `EndpointTableTests`.
- **CLAUDE.md:** update the approved-ERP-writes line (staged sales issuances, approved by the user 2026-11-23).

**Never**
- Issuing more than the required quantity for an item, summed over all stages.
- Posting two stages at the same time.
- Changing posted stage lines.
- Rewriting history for posted days beyond the stage-1 migration copy.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Stage 1 | Required A 6 (stock 10), B 6 (stock 2), C 3 (stock 0) | Stage 1 lines A 6, B 2; B «ناقص» 4, C «ناقص» 3 | — |
| Variance after stage 1 | Stage 1 Issued | Compute allowed; uses required 6/6/3; issued 6/2/0; not-issued 0/4/3 | — |
| Stage 2 | Receipt makes B stock 5, C 0 | Stage 2 lines B 4; C still «ناقص» | — |
| Close without issuance | Admin closes C (reason) | C remaining 0, not-issued 3 shown as «بسته بدون حواله» | Branch user → 403 |
| Over-issue guard | Concurrent preview / old view | Never issue beyond remaining | 409 stale_view |
| In-flight | Stage 2 Posted (not accepted) | Stage 3 post refused; close day refused | 409 |
| Timeout | Stage POST times out | Stage Unknown → «بررسی در ERP» | as today |
| Nothing to issue | All remaining have no stock | Stage button disabled with message | — |
| Legacy day | Day with old single issuance | Appears as stage 1, totals correct | — |
| Close with ناقص | Open «ناقص» items | Confirm listing them; close allowed | — |
| Aggregation | Admin page | Day status still shown correctly | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Entities and EF:**
  - `Modules/Branch/Domain/Entities/ConsumptionVariance*.cs`
  - `Modules/Branch/Infrastructure/Persistence/BranchDbContext.cs`
  - `Migrations/Branch/`: use `--configuration Release` and LF line endings.
- **Service:** `Modules/Branch/Application/Services/ConsumptionVarianceService.cs`
  - Preview, post, accept, check, compute, close, reopen, Excel.
  - The single-issuance state machine and the `ExplodeWithPackagingAsync` / `BuildExplosionAsync` code.
  - The issuance exclusion in `Compute` (today one ERP id; it must become all stage ids).
- **Explosion:** `ConsumptionVarianceExplosion.cs` (unchanged rules).
- **Controller:** `Modules/Branch/Controllers/ConsumptionVarianceController.cs`.
- **DTOs:** `Modules/Branch/Application/Common/ConsumptionVarianceDtos.cs`.
- **Aggregation:** `ConsumptionVarianceAggregationService.cs` (keep working through the day summary fields).
- **UI:** `wwwroot/branch/variance.html` (step 2 and the variance table), `wwwroot/branch/sales-variance.html` (node texts if needed).
- **Tests:** `Tests/PricingEngineTests/ConsumptionVarianceTests.cs`, `ConsumptionVarianceAggregationTests.cs`, `EndpointTableTests.cs`.
- **Docs:** `CLAUDE.md` line 26, `DEPLOY.md` note for the migration.

## Tasks & Acceptance

- [x] Migration, entities, legacy stage-1 copy, day summary sync.
- [x] Stage preview (required / issued / closed / remaining / stock / proposed / ناقص) and stage post with the per-stage state machine and guards.
- [x] Close-without-issuance (SuperAdmin, reason, undo) endpoints.
- [x] Compute on consumption-per-sales with issued / not-issued columns; excludes all stage issuances; allowed after the first Issued stage; close-day rules.
- [x] UI for stages, columns, buttons and tags; Excel columns; aggregation still correct.
- [x] CLAUDE.md and DEPLOY.md updates; tests for every matrix row.

**Acceptance Criteria**
- Given a day where some items lack stock:
  - Stage 1 issues exactly the in-stock quantities, capped by stock.
  - Variance can be computed right after stage 1 is confirmed, using consumption per sales, and clearly shows the not-issued items.
  - Later stages issue only what is still remaining and now in stock.
  - «بستن بدون حواله» settles the rest.
  - Total issued per item never exceeds the required quantity.

## Implementation Notes

Implemented 2026-11-23 (not committed). Full suite: 1686 passed, 1 known skip, 0 failed. After the review patches: 1693 passed, 1 known skip, 0 failed (OutDir `nsbuild132`).

**Schema.** The branch migration is `20261123164023_ConsumptionVarianceIssuanceStages` (regenerated after review to add the day columns `SalesLinesFrozenAt`, `SalesLinesFrozenBy`, `ComputedStagesHash`; the earlier `20261123160123_…` file was removed before any install). It was generated with `--configuration Release` and normalized to LF.
- New tables: `ConsumptionVarianceIssuances`, unique on (DayId, StageNo), FK cascade to the day; and `ConsumptionVarianceItemClosures`, indexed on (DayId, ItemId), with an `Undone` flag instead of delete.
- `ConsumptionVarianceLines` gets three nullable columns: `RequiredSalesQty`, `IssuedSalesQty`, `NotIssuedQty`.
- The legacy copy is `migrationBuilder.Sql(LegacyStageCopySql)`, a public const on the migration class. It is idempotent through `NOT EXISTS` and copies only days with status ≠ None.
- The service has the same mapping in `LegacyStage(day)`. `EnsureLegacyStageAsync` uses it to materialize stage 1 lazily for a day that has an issuance status but no stage rows. This is a backstop for the migration, and SQLite tests rely on it.
- A test runs the migration SQL itself on SQLite (with the `[branch].` prefix stripped) and compares the result field by field with `LegacyStage`.

**Day summary.** `SyncDaySummaryAsync` runs after every stage change.
- Day status = the latest stage's raw status.
- Refs = all stage refs joined with «، ».
- ErpId = the latest stage's.
- `SalesIssuanceAt` = the latest accept time.
- `SalesIssuanceUpdatedAt` = the latest stage's UpdatedAt, so `Effective(day)` still detects a stale Pending.
- With no stages: None, and the frozen required lines and skipped list are cleared.
- Every stage change also nulls `ComputedAt`, so a recompute is needed before closing the day.
- The aggregation service is unchanged; it reads the summary.

**Required lines.** The required lines are frozen into `Day.SalesLinesJson`/`SalesLinesHash`/`SkippedJson` inside the stage-1 claim transaction.
- Day `SalesLinesJson` now means the required lines (the explosion). Each stage's lines live in its own `LinesJson`.
- Legacy days: required = the old issued lines, so remaining is 0 everywhere.

**Preview** (`SalesExplosionDto`; additive fields `StageNo`, `StageInFlight`, `StageLines`, `Items`, `ShortItemCount`, `Stages`):
- `Lines` = required lines with live stock. `StockDiff` = stock − required (old semantics).
- `Items` per item: required, issued (Posted+Issued stages), closed, remaining, stock, proposed = min(remaining, max(stock floored to 3 decimals, 0)), missing, and status short/complete/closed.
- `LinesHash` = hash of `StageLines`, so the hash now changes with stock.
- If stock cannot be read, `CanPost` is false with `StockRequiredMessage`. Before this change, a failed stock read did not block posting.
- When nothing is left in stock, `NothingInStockMessage` is shown.
- When everything is settled, `AlreadyIssuedMessage` is shown.

**Post** (`PostSalesIssuanceRequest.StageNo`, optional):
1. If a stage is Posted, the call is accept only. If the request names a different `StageNo` than the stage in flight → 409 `stage_in_flight`. Pending → `in_progress`. Unknown → `outcome_unknown`.
2. A wrong next stage number → `stale_view`.
3. `confirmToday` applies to stage 1 only.
4. Live stock is re-read.
5. The hash is compared before the nothing-to-post check, so a stale view gives 409 even when nothing is left to issue.
6. The claim is a transaction: a conditional update locks the day row, then stages and closures are re-read, then the guards are re-checked: no stage in flight, same next stage number, same required hash, and every line ≤ remaining. Only then is the stage row inserted, plus the stage-1 freeze. A unique violation → 409 `in_progress`.
7. ERP description: `StageDescription(n)` = «حواله‌ی فروش روزانه (انحراف مصرف) — مرحله‌ی n».
8. A definite ERP refusal deletes the stage row (`ReleaseStageAsync`). For stage 1 this also unfreezes the required lines.
9. Accept, timeout → Unknown, and sent-not-saved work as in phase 1, per stage.

**Check (بررسی در ERP).**
- Works on the stage in flight.
- Stage N matches its own description; stage 1 also matches the legacy description.
- Documents already adopted by other stages (by ERP id or ref) are excluded.
- A mismatch stores the real ERP lines in the stage's `LinesJson` and leaves the required lines alone, with a warning if the issued total now exceeds the required total.
- Release deletes the stage row and keeps the 10-minute grace.

**Closures.**
- `POST sales-issuance/close-item` and `POST sales-issuance/undo-close-item` are SuperAdmin only, through the controller attribute and the service.
- Close: a reason is required. It is refused when there is no stage yet or while a stage is in flight. It uses the same day-row lock transaction. Closed qty = the current remaining.
- Undo: requires the day to be open. The check is part of the conditional update.
- Neither endpoint calls ERP.

**Compute.**
- Requires at least one Issued stage; otherwise 409 `sales_unresolved`. A stage in flight only adds a warning.
- Issued = Issued stages only.
- Excludes every stage's ERP id/ref, plus the legacy day id/ref.
- `SalesQty` = `RequiredSalesQty` = required. `NotIssued` = max(0, required − issued).
- Warns when an item's issued total exceeds required.
- The response has `NotIssuedCount`.
- The state lines get a live `NotIssuedTag` («ناقص» / «بسته بدون حواله»).

**Close day.**
- 409 `stage_in_flight` first; the close update also has a NOT EXISTS guard for stages in flight.
- «ناقص» items are allowed; the message counts them and `state.ShortItems` feeds the UI confirm.

**UI.**
- Kept all existing ids.
- Step 2: a stages table (`stagesBox`), a closures list, and preview columns مصرف طبق فروش / صادرشده / باقی‌مانده / موجودی / این مرحله / وضعیت with per-item «بستن بدون حواله» and «برگرداندن» buttons for SuperAdmin.
- The post button reads «صدور حواله‌ی مرحله‌ی N» or «تأیید نهایی حواله‌ی مرحله‌ی N».
- The variance table gets the columns مصرف طبق فروش / حواله‌ی فروش صادرشده / بدون حواله with tags and a not-issued summary.
- The close-day confirm lists the «ناقص» items. The close button is disabled while a stage is in flight.

**Excel.**
- Variance Excel: columns 13–16 appended.
- Preview Excel: columns 7–11 and two header rows.

**Changes to existing tests** (behaviour changed by the spec):
- The fake ERP now defaults to ample stock.
- The hash test was rewritten: the hash now follows the stage lines, and post reads stock.
- A failed stock read now gives `CanPost` = false.
- The locked legacy-day hash is now an empty-stage hash.
- The adopt-mismatch test now checks the stage lines instead of the day lines.
- The stale-Pending test now ages the stage row.

**Not done.**
- The `sales-variance.html` node texts are unchanged; not needed.
- Plan and deferred-work were not copied to `docs/plans/`.

## Plan Change Log

- **2026-11-23, user decision (A): «تثبیت مصرف بدون حواله».** When stage 1 cannot post because no item has stock, a button freezes the required lines with **no ERP write**.
  - New endpoint `POST sales-issuance/freeze`. It has the same access as posting (no role attribute; FacilityScope on the class) and is in `EndpointTableTests`.
  - It requires the preview's `requiredHash`, takes the day-row lock, re-checks inside the lock, and refuses when any item has stock (409 `stock_available`) or the day is already frozen (409 `already_frozen`).
  - New day columns `SalesLinesFrozenAt` / `SalesLinesFrozenBy` record the freeze. Releasing stage 1 no longer unfreezes a day that was frozen this way.
  - Compute's precondition is now: an Issued stage, OR frozen without a stage.
  - «بستن بدون حواله» and later stages work after a freeze. Stage 1 then uses the frozen lines, and the BOM is not exploded again.
- **2026-11-23, user decision (B): aggregation while a later stage is in flight.** Today's behaviour is kept. The day summary shows the latest stage's raw status, so the aggregation flags the day «نیازمند پیگیری» even if earlier stages are Issued. The misleading `SyncDaySummaryAsync` doc comment ("all Issued ⇒ Issued") was rewritten, and DEPLOY.md documents the behaviour.
- **Schema change after review.** The migration was regenerated as `20261123164023_ConsumptionVarianceIssuanceStages`. It adds `SalesLinesFrozenAt`, `SalesLinesFrozenBy` and `ComputedStagesHash` to `ConsumptionVarianceDays`. The legacy stage-1 copy SQL is unchanged. The migration had not been installed anywhere, so regenerating it is safe.

## Review Triage Log

| # | Finding | Severity | Decision | What was done | Test |
|---|---------|----------|----------|---------------|------|
| A | Stage 1 impossible when nothing is in stock | user decision | patch | Freeze endpoint and «تثبیت مصرف بدون حواله» button (see the Plan Change Log). | `Freeze_NothingInStock_FreezesWithoutErpWrite_ThenComputeClosureAndStage1` |
| B | Aggregation shows only the latest stage while a later stage is in flight | user decision | keep behaviour, document | Doc comment fixed; DEPLOY note. | `InFlight_PostedStage_…_AggregationShowsPosted` (existing) |
| 1 | Compute race: stages change during Compute; close relies only on `ComputedSalesStatus` | medium | patch | `StagesFingerprint` (stage no, id, raw status, ERP id, ref, lines hash, frozen flag) taken at the start of Compute and compared inside the lock transaction (409 `recompute_needed`, nothing saved). Stored in the new `ComputedStagesHash` and compared in CloseDay. | `Compute_StageChangedDuringCompute_RecomputeNeeded_AndCloseDayComparesFingerprint` |
| 2 | Phantom stage 1 from the lazy legacy fallback racing a release | medium | patch | The release (delete plus summary sync) is one transaction under the day-row lock. `EnsureLegacyStageAsync` takes the same lock and re-reads the day and its stages inside it. Any release failure is logged and returns 0, so `erp_refused` stays 400 and the stage stays Pending (consistent). The lazy fallback is kept as a backstop for the migration. | `Release_IsAtomic_FailureStays400_NoPhantomStage` |
| 3 | Stage-1 required lines not bound to the preview | medium | patch | The preview returns `requiredHash`. Stage-1 post (when not frozen) compares it when sent; freeze always requires it. Mismatch → 409 `stale_view`. The UI always sends it. A post without it falls back to the old behaviour; the in-transaction guards still apply. | `Stage1_RequiredHashBindsPreview_NoStockItemSalesChanged_StaleView` |
| 4 | Missing «بدون حواله» tag | medium | patch | `NotIssuedTagOf`: closed → «بسته بدون حواله»; issued 0 → «بدون حواله»; partly issued → «ناقص». UI colours updated. | VarianceAfterStage1, CloseWithoutIssuance, Freeze |
| 5 | Post silently accepts a different in-flight stage | low | patch | When a stage is in flight and a non-empty `linesHash` differs from that stage's hash → 409 `stale_view`; no PUT and no POST. | `InFlight_…` (extended) |
| 6 | Swallowed sync | low | patch | `SyncDaySummaryAsync` now writes (and nulls `ComputedAt`) only on a real change. It runs (logged, never throws) at the start of Compute and CloseDay. Stage-status and adopt paths use `TrySyncDaySummaryAsync`. Adoption also nulls `ComputedAt` explicitly. | covered by Compute and Close tests |
| 7 | Excel headers | low | patch | Variance Excel column 7 → «مصرف طبق فروش (فرمول)»; the duplicate column 13 was dropped, so the issued / not-issued / tag columns are now 13–15. Preview Excel column 3 → «مصرف طبق فروش». | `PreviewExcel_*` |
| 8 | In-flight preview mislabels items | low | patch | Items of a Pending or Unknown stage are tagged «در جریان» (status `inflight`) and are not counted in `ShortItemCount`. | `Stage2_Timeout_…` (extended) |
| 9 | «صادرشده» wording | low | patch | A one-line UI note under the step-2 buttons. | `Ui_StagedIssuance_…` |
| 10 | Weak stage-2 check test | low | patch | Added a free, unadopted document with `StageDescription(1)`. Stage 2 adopts SI-2 only. | `Stage2_Timeout_…` |
| 11 | Over-required warning shows ids | low | patch | Item names come from the required and stage lines. | `Check_AdoptedErpLines_OtherUnitAndOverRequired_WarnWithItemNames` |
| 12 | Dead switch arm in Compute | low | patch | Replaced with if/else. | — |
| 13 | Unit mismatch on adopt | low | patch | A warning lists items whose adopted ERP unit differs from the required unit. Quantities are still not converted. | same as 11 |
| 14 | Undo-close without the day lock | low | patch | Undo runs in a transaction behind the day-row lock. | `CloseWithoutIssuance_…` |
| 15 | More tests | low | patch | Compute after stage 2 excludes SI-2; a definite refusal on stage 2 keeps the frozen required lines and leaves stage 1 untouched; UI asserts the canPost / canFreeze / close-button / short-items / canClose expressions. | `Compute_AfterStage2Issued_ExcludesBothStageIssuances`, `Stage2_DefiniteRefusal_KeepsFrozenRequired_Stage1Untouched`, `Ui_StagedIssuance_…` |

## Verification
