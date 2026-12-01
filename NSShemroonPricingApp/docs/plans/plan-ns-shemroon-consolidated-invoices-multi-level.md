---
title: 'NS Shemroon — an invoice can be in one active consolidated invoice per period type (day, week, month)'
type: 'feature'
ticket: ''
baseline_revision: '9df35feb9d57beb11695471241b7c9e8564ef3e9'
created: '2026-11-14'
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

**Problem:** Today an invoice can be in only one active consolidated invoice («فاکتور تجمیعی»). After a daily TJ, the same invoices are blocked from a weekly or monthly TJ.

**Approach:** The one-active rule applies **per period type**. An invoice can be in at most one active daily, one active weekly and one active monthly TJ at the same time. Only the same type is blocked: a second daily TJ for an invoice already in an active daily TJ is still refused.

User request, 2026-11-14: «اگر فاکتوری به صورت روزانه تجمیع شده بود، به صورت هفتگی هم بتونه تجمیع بشه و اگر هفتگی تجمیع شده بود، مجدد بتونه در بازه ماهانه هم تجمیع بشه».

## Boundaries & Constraints

**Always:**
- **Database (additive):**
  - A new column `ConsolidatedInvoiceMembers.PeriodType nvarchar(10) NOT NULL`, backfilled from the parent row.
  - The filtered unique index changes from `(InvoiceId) WHERE IsActive=1` to `(InvoiceId, PeriodType) WHERE IsActive=1`, under a new index name.
  - One new migration `ConsolidatedMemberPeriodType`. The old index is dropped inside it; no column or table renames.
- **Preview and create:** an invoice counts as taken only when it is in an active TJ of the **same** period type. The 409 messages and the race checks stay the same, scoped by type.
- **Labels:** the invoice list and the preview show every active TJ the invoice belongs to, e.g. «تجمیع‌شده در TJ-…-001 (روزانه)، TJ-…-004 (هفتگی)». Each one opens its own TJ.
  - API: an additive `consolidations: [{id, number, periodType, periodLabel}]`.
  - The existing `consolidatedId` and `consolidatedNumber` stay, filled from the first membership (old clients).
- **Cancel warning:** the cancel warning on a source invoice names all of its active TJs.
- **Reports:** unchanged. Nothing reads TJs for totals.
- Persian UI; works at phone width.

**Never:**
- ERP writes.
- Changing the source invoices.
- Building a weekly TJ out of daily TJs: a weekly TJ always merges the source invoices directly.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Daily then weekly | Invoice A in active daily TJ-1; weekly preview of A's week | A is selectable; the weekly TJ includes A | — |
| Weekly then monthly | A in active weekly TJ-2; monthly preview | A is selectable | — |
| Same type twice | A in active daily TJ-1; another daily for the same day | A greyed «تجمیع‌شده در TJ-1» | API 409 |
| Labels | A in daily TJ-1 and weekly TJ-2 | The list shows both badges, each with its type | — |
| Cancel daily | Cancel TJ-1 | A is free for a new daily TJ; still in weekly TJ-2 | — |
| Race | Two weekly creates with A at once | One succeeds | 409 |
| Existing data | A TJ created before this migration | Members get the parent's PeriodType; behaviour unchanged | — |

</frozen-after-approval>

## Code Map

All paths are relative to `C:\Users\Snapp Kitchen\source\repos\NSShemroonPricingApp`.

- **Entities:** `Domain/Entities/ConsolidatedInvoice.cs` (`ConsolidatedInvoiceMember`); add `PeriodType`.
- **DbContext:** `Infrastructure/Persistence/AppDbContext.cs` ~211-220, member config and `IX_ConsolidatedInvoiceMembers_InvoiceId_Active`. Replace it with `IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active`.
- **Migration:** `Migrations/`; the latest is `20261110141803_ConsolidatedInvoices`.
  - The migration adds the column with a default, backfills it with `UPDATE m SET PeriodType = c.PeriodType FROM … JOIN ConsolidatedInvoices c`, drops the old index and creates the new one.
  - Generate it with `--configuration Release`, hand-add the backfill SQL, and use LF line endings.
  - Check that `migrations script --idempotent` contains the backfill.
- **Service:** `Application/Invoices/ConsolidatedInvoiceService.cs`:
  - `ActiveMembershipAsync` ~152 gets an optional `periodType` filter for the taken checks at ~144/178/306, plus an "all memberships" variant for the labels.
  - Members are created at ~218; set PeriodType there.
- **List API:** `Controllers/InvoicesController.cs` ~119; add the additive `consolidations` field.
- **UI:** `wwwroot/pricing/js/app.js`:
  - `cjBadge` ~2492: several badges.
  - Cancel button `data-icj` ~2470: all numbers.
  - Preview row ~2622: same-type taken only, and other-type memberships shown as info.
- **Tests:** `Tests/PricingEngineTests/ConsolidatedInvoiceTests.cs`. Some existing tests assume "one active TJ per invoice"; update them to "per type" without weakening the same-type 409 checks.
- **DEPLOY.md:** add a note for the next package, including the index change.

## Tasks & Acceptance

**Execution:**
- [x] Entity, DbContext and migration (column, backfill, index swap).
- [x] Service: taken checks scoped by type; memberships listed for labels.
- [x] List API `consolidations`; UI badges, preview and cancel warning.
- [x] Tests for every matrix row; update DEPLOY.md.

**Acceptance Criteria:**
- Given invoice A in an active daily TJ, when Finance issues a weekly and then a monthly TJ covering A, then both succeed, A shows three badges, and a second daily TJ for A gets 409.

## Implementation Notes

- Migration `20261114092940_ConsolidatedMemberPeriodType`: drop old index → add column (default `''`) → backfill wrapped in `EXEC(N'…')` (the idempotent script has no `GO` between blocks, so a bare UPDATE on the new column would not compile) → create new index. Verified in `migrations script --idempotent`.
- Service: the untyped `ActiveMembershipAsync(ids, ct)` was removed (no callers; it applied the old cross-type rule); new overload `ActiveMembershipAsync(ids, periodType, ct)` for the taken/race checks; new `ActiveMembershipsAsync(ids, ct)` for labels. Membership type is read from `ConsolidatedInvoiceMembers.PeriodType`.
- Preview: `consolidatedId/Number` + `selectable` = same-type membership only; additive `consolidations` lists all types. List API: `consolidatedId/Number` = first membership; additive `consolidations`.
- UI: `cjBadge` renders one `cj-tag` per membership with its type label; preview rows show all badges (only same-type greys the row); cancel `data-icj` carries «TJ-… (روزانه)، TJ-… (هفتگی)».
- After the backfill the migration drops the temporary `''` default and adds `CK_ConsolidatedInvoiceMembers_PeriodType` (day/week/month; also declared in AppDbContext). `SaveWithNumberAsync` copies the header PeriodType to every member before insert. Down THROWs first if any invoice has more than one active member. Preview badges are non-clickable spans (blocking same-type badge first, `cj-block`, «(مانع)») so clicking cannot lose the preview ticks; list badges still open their TJ.

## Plan Change Log

## Review Triage Log

### Pass 1 (2026-11-14)

**Verdict counts:** high 0, medium 2, low 9, false 1, maybe-false 0.

| # | Finding | Verdict | Route | Evidence / action |
|---|---------|---------|-------|-------------------|
| 1 | Member PeriodType column keeps DEFAULT '' and has no value check; '' slips past the per-type index | medium | patch | Drop the default, add CHECK, set from header in one place |
| 2 | Down() fails halfway when an invoice has members of two types | medium | patch | THROW pre-check before destructive steps |
| 3 | Untyped ActiveMembershipAsync is dead and keeps the old cross-type rule | low | patch | Remove |
| 4 | Preview does not mark which badge blocks a greyed row | low | patch | Same-type badge first, marked |
| 5 | No test for a number clash while the invoice is in another type's TJ | low | patch | Test |
| 6 | Unknown PeriodType label/order mismatch | low | patch | Covered by CHECK (#1) |
| 7 | Migration behaviour only text-tested | low | reject | Tests run on SQLite; the handoff runs schema.sql twice on a real SQL Server copy |
| 8 | consolidatedId/consolidatedNumber meaning changed (first membership) | low | reject | Documented in DEPLOY.md; the UI uses `consolidations` |
| 9 | Cancel confirm mixes LTR numbers and RTL labels | low | reject | Plain-text confirm; numbers are Persian digits, order readable |
| 10 | PeriodRank ordering hard-coded in a private helper | low | reject | Three fixed types; no named harm |
| 11 | Server does not compute the cancel warning | low | reject | The list data already carries all memberships |
| 12 | Designer/snapshot/docs missing from the diff | false | reject | Excluded from the review diff on purpose; present in the working tree |

## Verification

**Commands:**
- `dotnet test NSShemroonPricingApp.slnx -p:OutDir='C:\Users\SNAPPK~1\AppData\Local\Temp\nsbuild75\'` -- expected: all pass, 1 known skip
- Apply the migration to the local dev DB and check the new index: `sys.indexes`.
