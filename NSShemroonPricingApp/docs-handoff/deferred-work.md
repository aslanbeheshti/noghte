- source_plan: none
  summary: NS Shemroon Pricing App phase 2 — branch invoices (issue invoice from a saved price snapshot with method choice, A5 print, issued-invoices list with cancel and Excel export, unique server-side invoice numbering).
  evidence: Split from the pricing-app intent on 2026-10-03 at the user's choice ("دو مرحله"); invoices depend on saved price snapshots delivered in phase 1.
- source_plan: `_bmad-output/plan-ns-shemroon-pricing-in-app-price-sources.md`
  summary: Add a migration test harness that applies `20261004121806_AppPriceSources` to a database with old-shape OpeningBalances rows and asserts that none survive as PfaId.
  evidence: The repo has no migration-test harness. The DELETE + rename is reviewed by reading only (dev table was empty at upgrade).

## Deferred from: code review of plan-ns-shemroon-unified-app (2026-10-14)
- Branch_Initial raw-SQL backfill and cross-schema FK to dbo.AppUsers are never executed by tests (SQLite EnsureCreated). Verify on a SQL Server copy of production before deploy.
- Branch_Initial grants every active pricing Admin an all-facility SuperAdmin profile, which contradicts the per-module separation in UserAdminRights. Revisit once more than one admin exists.
- `/pricing` → `/pricing/` and `/login.html` → `/` redirect middleware in Program.cs has no test (no in-process host).
- Migration order (AppDbContext before BranchDbContext) is not enforced or checked at startup.

## Deferred from: code review of plan-ns-shemroon-unified-app — group 2 branch module (2026-10-17)
- ErpPagedReader: an ERP that clamps PageSize below 500 and omits totalItems would stop after page 1 (unverified, medium). Check the real ERP's paging.
- ErpPagedReader: cross-page de-duplication could drop legitimate rows if keys are not unique per row (unverified, medium). Confirm inventory-items uniqueness per PFA/facility.
- BranchModule: missing Branch:ErpBaseUrl silently falls back to the production ERP URL.
- BranchModule host wiring (ErpSettings resolution, legacy page redirects) has no test.
- AdminFacilityAccesses now limits data access as well as impersonation — confirm the intended meaning once a limited admin exists.
- AdminShortage reads every branch from ERP and filters afterwards.
- Transfer receive / issuance confirm are SuperAdmin-only; impersonated writes use the branch user's ERP account (pre-existing design).

- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-branch-ordering.md`
  summary: Branch ordering reads central 1044 items and posts the 1044→branch issuance with the branch profile's ERP account; ERP may refuse cross-facility read/write for that account (unverified, high if true).
  evidence: Not exercised against real ERP; settle with one real read of facilities/1044/active-items and one approved test send using a branch account (same open question as multi-facility admin access).
- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-branch-ordering.md`
  summary: Concurrent "ارسال به ERP" on the same order is serialized only by a process-local SemaphoreSlim and has no test.
  evidence: Needs a held-open fake POST (TaskCompletionSource) plus two DbContexts on one SQLite connection; lock is wrong under multiple app instances.
- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-branch-ordering.md`
  summary: IssuanceWriter treats an ERP response with succeeded=false but no error.message (or non-string result) as success and stores raw JSON as the ERP reference (unverified, medium if true).
  evidence: Parser moved verbatim from MRP; settle by capturing the real ERP refusal shape for POST issuances.
- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-branch-ordering.md`
  summary: Resend after erp_write_unknown can create a duplicate issuance; no persisted "outcome unknown" marker blocks it.
  evidence: Intended per frozen matrix (status stays Approved with check-ERP message), same as MRP; a future marker/override would need an intent change.

- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-manual-item-price.md`
  summary: «فقط این فاکتور» line prices keep no record of the replaced computed price or a reason note (only invoice CreatedBy/At).
  evidence: Needs new InvoiceLine columns (original price, note); low impact for now.
- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-manual-item-price.md`
  summary: In the manual-invoice picker, items not in the price-date snapshot can only be priced via «ذخیره برای کالا»; the one-off scope is disabled (base unit/title unknown).
  evidence: Intent says both scopes at entry; fix needs line metadata (title/unit/kind from ERP catalog) on the create request — awaiting user decision.
- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-manual-item-price.md`
  summary: Invoice Detail DTO fields manualPrice/PriceSource are not pinned by a test; print tag could regress silently.
  evidence: No test asserts the new fields; cosmetic.

- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-pricing-date-range.md`
  summary: Range pricing jobs live only in memory; an app restart/IIS recycle loses the running job and the last summary (saved snapshots persist).
  evidence: Documented limitation; persisting job state needs a table.
- source_plan: `C:\Users\Snapp Kitchen\source\repos\FlylandBranchApp\_bmad-output\plan-ns-shemroon-pricing-date-range.md`
  summary: PricingRangeRunner KeepJobs=20 eviction (and Cts disposal) has no test.
  evidence: Needs 21+ jobs in one process; low risk.
- source_plan: `_bmad-output/plan-ns-shemroon-ai-assistant.md`
  summary: Extract a shared saved-prices query so the assistant's saved_prices tool and HistoryController.BuildQuery cannot drift.
  evidence: AssistantTools.SavedPricesAsync re-implements HistoryController.BuildQuery (Controllers/HistoryController.cs:179) by copy.
- source_plan: `_bmad-output/plan-ns-shemroon-ai-assistant.md`
  summary: Make AssistantGuide.Guide and the app.js GUIDE share one source (or add a sync check).
  evidence: AssistantGuide.cs is a hand-condensed copy of app.js GUIDE/GUIDE_ROUTINE; only a comment links them.
- source_plan: `_bmad-output/plan-ns-shemroon-ai-assistant.md`
  summary: Add a "test connection" button for the Gemini assistant settings card, like ERP and Sepidz have.
  evidence: Bad key, wrong model or blocked network only surface when a user's chat fails.
- source_plan: `_bmad-output/plan-ns-shemroon-ai-assistant.md`
  summary: Add automated browser tests for the pricing assistant widget and settings card.
  evidence: The repo has no JS test infrastructure; widget behavior is verified manually only.
- source_plan: none
  summary: HIFO food cost % per dish against the Sepidz selling price (map each final product to its Sepidz sales item and compute COGS ÷ selling price).
  evidence: Split from the 2026-10-25 «HIFO - ChosenPrice» request at the user's choice; it depends on the HIFO COGS per final product being built first.
- source_plan: none
  summary: Dynamic dish→brand and dish→menu assignment with an overall food cost % per menu and per brand.
  evidence: Split from the 2026-10-25 «HIFO - ChosenPrice» request at the user's choice; it depends on HIFO COGS and on the Sepidz food cost % per dish.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-chosenprice-cogs.md`
  summary: Add an overall timeout and cancellation to HIFO (and daily) background pricing runs.
  evidence: HifoRunService.Start runs with CancellationToken.None; a hung ERP read keeps a run Running and holds a concurrency slot.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-chosenprice-cogs.md`
  summary: Record which purchase invoices (date, qty, fee) produced each item's Last3 so finance can audit a last3-winning HIFO price.
  evidence: Last3 returns only value and count; CostNode/HifoRunItem keep no provenance.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-chosenprice-cogs.md`
  summary: Add run metadata (date, warehouse, period, variant rule, price source, saved by/at) to the HIFO Excel export.
  evidence: HifoExcel.Build writes only rows; exported files can't be traced to their settings.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-chosenprice-cogs.md`
  summary: Decide on an audit trail for replaced HIFO runs and whether Admin can delete a saved run.
  evidence: Replace hard-deletes the previous run and items; no delete endpoint exists.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-sepidz-food-cost.md`
  summary: Add a per-day/per-branch Sepidz item fetch log so "fetched, no sales" differs from "never fetched", and guard against an empty Sepidz reply wiping a stored day.
  evidence: MissingDays is inferred from row existence; UpsertDayAsync deletes rows absent from the reply.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-sepidz-food-cost.md`
  summary: Enrich the food-cost Excel spec sheet with covered/linked/unlinked totals and per-dish coverage columns; add a migration test for SepidzItemSales.
  evidence: Review pass 1 findings 20 and 22.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-brand-menu.md`
  summary: Keep an audit trail for same-date assignment replacements (UpdatedAt/By or a change log) and add UI to reorder brands/menus (SortOrder).
  evidence: AssignAsync overwrites CreatedBy/At on replace; SortOrder accepted by API but not editable in UI.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-dish-calc-breakdown.md`
  summary: Show per-day HIFO run age (stale) and the run checked for uncovered days in the dish breakdown; add a dish-filtered breakdown path instead of building the full report per click.
  evidence: Review pass 1 findings 15–16.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-food-cost-model2.md`
  summary: Key model-2 BOM groups on the sold dishes' BOM dependency closure instead of every BOM in ERP, to avoid extra engine runs over long ranges.
  evidence: Model2ErpReader.SetKey hashes all picked BOMs; an unrelated BOM change splits groups.
- source_plan: `_bmad-output/plan-ns-shemroon-zero-cost-items-and-tree-labels.md`
  summary: Record the zero-cost list used (or its hash) in run/snapshot meta; decide whether transfer invoices should issue zero-cost items at fee 0 or skip them.
  evidence: Review pass 1 findings 13–14.
- source_plan: none
  summary: Dashboard chart «بهای تمام‌شده و فودکاست» — month or from–to, dish multi-select (type-ahead, empty = all, sales-weighted), branch multi-select; column + trend charts (full Jalali month days 1..N); series selling price, HIFO cost, FC% model 1, FC% model 2 (HIFO run of range end × BOM per sale day).
  evidence: Split on 2026-11-03 from the HIFO range-base-date request; the user chose "HIFO range first, then the chart", and the chart is built right after.
- source_plan: `_bmad-output/plan-ns-shemroon-hifo-range-base-date.md`
  summary: Add a test that the app's DI resolves IHifoRunSlots and IHifoRunService to the same HifoRunService instance (shared HIFO cap).
  evidence: No Program.cs composition harness exists; a mis-registration would silently double the cap (verification-gap lens, pass 1).
- source_plan: `_bmad-output/plan-ns-shemroon-dashboard-cost-foodcost-chart.md`
  summary: Cost-trend card follow-ups — lazy-load the card (only when scrolled into view or after filter changes); reuse a cached unfiltered model 2 result for dish-only filters instead of recomputing; record BranchIds/PfaIds on Model2Result; add a JS render check for UI.comboChart single-line callers.
  evidence: Review pass 1 findings 15–18 (performance and optimisation; no current defect).
- source_plan: `_bmad-output/plan-ns-shemroon-dashboard-cost-foodcost-chart.md`
  summary: At app startup the Sepidz auto-fetch (sales + item sales) and HifoFoodCostService.BuildAsync (line ~285) both hit SQL "Execution Timeout Expired"; requests a minute later succeed.
  evidence: Preview logs 2026-11-04 right after restart; the same BuildAsync path serves the existing food-cost tab, so this is pre-existing contention (likely the fetch's upsert transaction locking SepidzItemSales/maps), not the cost-trend change. Investigate locking/indexes or stagger the startup fetch.
- source_plan: none
  summary: HIFO «برند و منو» — allow one dish to be assigned to several brands. Open decisions pending the owner: how sales/FC are split (by Sepidz branch→brand, full sales in each brand, or fixed % per brand), and whether a dish can sit in several menus within one brand.
  evidence: User request 2026-11-04; changes the locked rule "a dish's sales from all branches go to its brand". The user is asking the owner and parked it.
- source_plan: `_bmad-output/plan-ns-shemroon-branch-order-from-central-list.md`
  summary: Central-list orders follow-ups — show the order type (لیست/انبار مرکزی) in the branch order Excel export and allow filtering by it; verify the BranchOrderSource migration against the restored production backup at handoff.
  evidence: Review pass 1 findings 14–15.
- source_plan: `_bmad-output/plan-ns-shemroon-branch-staff-meal-calendar.md`
  summary: Staff-meal calendar follow-ups — store the source warehouse on menu rows (if StaffMealFacilityId changes, old menu days still point at items picked from the old warehouse); verify the StaffMealCalendar migration on the restored production backup at handoff; one real test order on production after deploy.
  evidence: Review pass 1 findings 18, 20, 21.
- source_plan: none
  summary: Staff meal — let a branch edit an existing day's order (change quantities) and update the same draft issuance in ERP.
  evidence: User request 2026-11-07 (option ب). Blocked: the codebase only uses POST issuances, PUT issuances/{id}/status/accept and GETs; there is no known ERP endpoint to edit (or delete) a draft issuance's items, and the ERP API has no public docs (swagger 404). Needs the ERP team to confirm the path and body before building.
- source_plan: `_bmad-output/plan-ns-shemroon-branch-order-lot-size.md`
  summary: Lot sizes — store the unit with each lot and flag a mismatch when the ERP order unit changes; keep a history of lot changes (who/when/old value) for disputes.
  evidence: Review pass 1 findings 5 and 12.
- source_plan: `_bmad-output/plan-ns-shemroon-branch-dashboard-sales-vs-shipped.md`
  summary: The old branch dashboard cards (30-day sales trend, top materials, near-stock-out items, safety-stock/transfer KPIs, SuperAdmin cross-branch comparison) are off the page; their endpoints remain. Decide whether any should return (e.g. as a second tab).
  evidence: User asked to remove everything from the branch dashboard on 2026-11-09; review pass 1 finding 17.

- source_plan: `plan-ns-shemroon-brand-foodcost-redline.md`
  summary: Front-end redline logic (fcCls, rlParse, editBrand payload, comboChart refLines) and the shared UI.prompt have no executable tests; only source-string checks.
  evidence: The repo has no JavaScript test runner; regressions in colour, clear or chart scale would pass dotnet test.
- source_plan: `plan-ns-shemroon-brand-foodcost-redline.md`
  summary: The brand/menu and model 2 Excel exports do not include the brand food cost redline or an over-redline marker.
  evidence: HifoBrandMenuExcel and the model 2 export were not changed by the redline feature.
- source_plan: `plan-ns-shemroon-consolidated-invoices.md`
  summary: The branch-invoice list Excel export (/api/invoices/excel) does not include the «تجمیع‌شده در TJ-…» column that the list screen shows.
  evidence: Only the JSON list gained consolidatedNumber; ExcelExportService.BuildInvoices was not changed.
- source_plan: `plan-ns-shemroon-erp-status-report-phase1.md`
  summary: ERP status report phase 2: document links and gap % (section 1), the daily process-gap analysis (section 7), and the «نکات قابل بررسی» checks as automatic rules (section 14).
  evidence: The user chose to build the 14-section report in phases; phase 2 needs agreed heuristic matching rules (production doc→receipt, receipt→onward transfer).
- source_plan: `plan-ns-shemroon-erp-status-report-phase1.md`
  summary: ERP status report phase 3: transaction flow diagram (2), production plan → branch transfer matrix (4), target flows Shemroon Borani / Organizational / MRP (5), and the sales module (6).
  evidence: Needs configured flow definitions (which production lines and warehouses form each flow) and heavy per-plan ERP reads.
- source_plan: `plan-ns-shemroon-erp-status-report-phase1.md`
  summary: The pricing panel has no dark theme at all (davur.css defines light tokens only); the ERP status page uses only theme tokens, so it follows the app once a dark theme exists, but «light and dark modes» is not testable today.
  evidence: No prefers-color-scheme or data-theme rules in wwwroot/shared/css/davur.css or pricing/css/app.css (2026-11-14).
- source_plan: `plan-ns-shemroon-erp-status-report-phase1.md`
  summary: Enum names PLAN-STATUS-TYPE, PRODUCTION-STATUS-TYPE, INVOICE-STATUS-TYPE, PURCHASE-ORDER-STATUS-TYPE, REQUIREMENT-STATUS-TYPE, BILL-OF-MATERIAL-TYPE, PARTY-TYPE and PRODUCT-TYPE are not yet confirmed on the real ERP; if one is missing the report falls back to the documents' own statusName/typeName (or «نوع N» for BOM types). Confirm with one real compute and record the confirmed names.
  evidence: Only ISSUANCE-PURPOSE-TYPE, RECEIPT-PURPOSE-TYPE and INVENTORY-TRANSACTION-STATUS-TYPE are confirmed (handoff-dotnet-v3.md).
- source_plan: `plan-ns-shemroon-erp-status-report-phase1.md`
  summary: ERP status report — tests for range Δ base selection (PreviousAsync) and for the 20-minute timeout path (needs an injectable timeout).
  evidence: Review pass 1; both paths are untested but low impact.
- source_plan: `plan-ns-shemroon-branch-inventory-count-classes.md`
  summary: Show previously saved pending count rows that are absent from the live ERP inventory in a confirmation preview.
  evidence: InventoryCountService confirms pending rows for the date and selected scope even when the live ERP inventory no longer contains a saved item. The count grid uses the live list.
- source_plan: `plan-ns-shemroon-branch-receipt-draft-approval.md`
  summary: Provide an administrator reconciliation action for a receipt draft that cannot proceed after an ERP document change or an ambiguous creation attempt.
  evidence: A mismatched or unresolved draft remains in the local queue with its history. Approval requires a matching ERP receipt, and the existing direct receive route honours pending drafts.
