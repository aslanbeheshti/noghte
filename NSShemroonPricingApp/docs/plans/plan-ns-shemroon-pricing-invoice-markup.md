---
title: 'NS Shemroon Pricing App — hidden per-line markup % on branch invoices'
type: 'feature'
created: '2026-10-07'
status: 'built'
route: 'full'
baseline_revision: 'NO_VCS'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** After the transfer's prices are computed and the price method is chosen, and before the invoice is issued, the user wants to raise each line's price by a percentage. The branch invoice must show only the final price after the increase, never the percentage or the base price.

**Human decisions (2026-10-07):**
- **Per-line input:** each line gets its own percentage field.
- **Apply to all:** one percentage can also be applied to every line of the transfer or invoice in one action.
- **Who sees the markup:** only Admin and Finance, in the app's internal invoice details and in Excel (base price, %, final price). Hidden from the A5 print and the branch invoice. Warehouse and Viewer never see it, in the UI or the API.
- **Nightly auto-issue and «صدور همه»:** use the default percentage.
- **Manual invoice tab:** gets the same markup column.

**Assumption (tell the human):** "default" means a new setting «درصد افزایش پیش‌فرض» (default 0, range 0–1000).
- It prefills every line in the UI.
- Nightly auto-issue and «صدور همه» apply it.

## Boundaries
- **Pricing:** snapshot prices and pricing rules are unchanged.
  - Markup is applied at issue: `UnitPrice = round(BaseUnitPrice × (1 + pct/100))` in rial, rounded the same way prices are rounded today.
  - `LineTotal = round(UnitPrice × Qty)`.
- **Storage:** `InvoiceLine` gets `BaseUnitPrice` (decimal) and `MarkupPct` (decimal, default 0). Add an EF migration, following the project's existing pattern.
  - For existing rows: `BaseUnitPrice = UnitPrice`, `MarkupPct = 0`.
- **API:**
  - `POST api/transfers/issue` accepts optional per-transfer markups: `markups: { [issuanceId]: { all?: pct, lines?: { [pfaId]: pct } } }`. A line's own % overrides `all`. A missing entry means the default setting.
  - The manual invoice create request accepts `markupPct` per line.
  - Validation: 0 ≤ pct ≤ 1000, otherwise a Persian 400. Idempotency is unchanged.
- **Preview:** the list/preview endpoint keeps returning base prices. The UI computes the marked-up preview live. Totals shown before issuing reflect the markup.
- **Invoice detail and Excel:** the API includes `baseUnitPrice` and `markupPct` only for Admin and Finance (strip them for other roles server-side). The print/A5 template never renders them.
- **UI** (the «صدور فاكتور شعبه» day tab, the «حواله‌های انتقال» page if it issues, and the manual tab):
  - The expanded line preview gets a small «٪ افزایش» number input per line.
  - Each transfer gets an «اعمال به همه» input with a button.
  - The final unit price and total update live.
  - Davur styling.
- **Never:** no ERP writes; no markup on the print or branch-facing output; no change to numbering.

## Tasks
- [ ] Entity, migration and settings (`DefaultMarkupPct` in PricingSettings, the settings DTO and the settings UI field).
- [ ] TransferInvoiceService: apply markups in IssueAsync, IssueRangeAsync and RunNightlyAsync (default).
- [ ] InvoiceService: manual invoices, role-filtered DTOs and Excel columns.
- [ ] UI: inputs, live recompute, payloads, Admin/Finance-only internal display, print unchanged.
- [ ] Tests: rounding, override precedence, default in nightly and issue-all, role stripping, validation, print not containing the markup.

## Verification
- `dotnet build`, `dotnet test` (scratch OutDir if 5274 locks bin).
- Browser on 5274, read-only against the real ERP. Do NOT issue invoices against real data. Test issuing with mocked or SQLite tests only.
</frozen-after-approval>

## Implementation Notes (2026-10-07)

**Migration (EF Core migrations, same pattern as earlier phases):** `Migrations/20261007092301_InvoiceLineMarkup` adds `InvoiceLines.BaseUnitPrice decimal(18,2)` and `MarkupPct decimal(9,3)` (both NOT NULL, default 0), then backfills with `EXEC(N'UPDATE [InvoiceLines] SET [BaseUnitPrice] = [UnitPrice], [MarkupPct] = 0;')`. The model snapshot is updated. The migration is **NOT applied to the dev DB**. Run `dotnet ef database update` before restarting the server, or invoice queries will fail on the missing columns.

**Server**
- `InvoiceLine.BaseUnitPrice` and `MarkupPct`. `UnitPrice` is now the final price: `InvoiceService.MarkupPriceOf` = `round(base × (1 + pct/100), 0, AwayFromZero)`, and pct 0 returns base unchanged. `LineTotal = round(UnitPrice × Qty)`.
- `PricingSettings.DefaultMarkupPct` (default 0; range 0–1000 checked in `SettingsService.SaveAsync`, where null keeps the old value). It is in `SettingsDto` and `SettingsUpdateRequest`. `GET api/settings/public` returns `defaultMarkupPct` only to Admin/Finance (null for others).
- `Roles.CanSeeMarkup(role)` = Admin or Finance.
- `POST api/transfers/issue` takes `{ ids, method, markups?: { "<issuanceId>": { all?: pct, lines?: { "<pfaId>": pct } } } }`. Precedence is line → all → default setting. All values are validated before anything is issued; an out-of-range value returns a 400 with `MarkupRangeMessage`. Markups are ignored for Warehouse, which gets the default.
- `ITransferInvoiceService` gains an `IssueAsync(..., markups, ct)` overload; the old overload means the default. `IssueRangeAsync` («صدور همه») and `RunNightlyAsync` always use the default.
- `POST api/invoices` (manual): `lines[].markupPct` (optional). Null means the default. Warehouse's value is ignored and the default is applied (`InvoiceService.ApplyMarkupPolicy` in the controller).
- `InvoicesController.Detail(invoice, showMarkup)`: lines carry `BaseUnitPrice` and `MarkupPct` only for Admin/Finance (Create/Get/Cancel). For other roles the fields are absent, not null.
- The Excel «اقلام» sheet adds columns 20 «بهای واحد پایه (cur)» and 21 «٪ افزایش» only for Admin/Finance. Column 14 «بهای واحد» is the final price.
- The list/preview endpoint is unchanged and returns base prices.

**UI (Admin/Finance only; Warehouse sees no markup anywhere)**
- Settings: `#s-markup` «درصد افزایش پیش‌فرض».
- Transfers page and day tab share one line drawer (`trViewLines`). The row button reads «اقلام و ٪ افزایش». The drawer has a mk-bar with `#mk-all` and `#mk-apply` «اعمال به همه», per-line inputs `input.mk-in[data-mkline=pfaId]`, columns for base / % / final / total, and a live footer total `#mk-dtotal`.
- Row totals (`td[data-tot]`, with a «٪+» tag) and the «در انتظار صدور» KPI recompute live. State is in `MK[issuanceId]`. The issue payload is built by `mkPayload`, and only changed transfers are sent.
- «صدور همه» on both pages sends no markups (default), and its confirm dialog says so.
- Manual tab: `#i-mk-th` column with `input.mk-in[data-lmk]`, `#i-mk-bar` / `#i-mk-all` / `#i-mk-apply`, and a final price cell showing «پایه: …». `#i-total-lbl` colspan is adjusted.
- Invoice drawer: an internal table (`invoiceMarkupHtml`) appended after the A5 preview. `invoiceHtml` (A5/print) is untouched and never renders % or base.

**Tests:** `Tests/PricingEngineTests/InvoiceMarkupTests.cs` (35 cases) covers rounding, precedence, preview staying base, issue-all/nightly default, validation (transfer, manual, settings), role stripping (detail, Excel, public settings, Warehouse issue), the JSON shape binding, the print template static check, and the migration backfill. Full suite: 291 total, 290 passed, 1 failed (`Nav_KardexHiddenForWarehouse`, the expected scratch-OutDir failure).

**Deviations / open**
- Warehouse issuing (day tab / transfers / manual) sees base-price previews but its invoices get the default markup. The issued total can therefore differ from the preview Warehouse saw. This is inherent to "Warehouse never sees it".
- The browser check was done with a mocked `api/transfers` response, because the real ERP timed out. No issue request reached the server.
