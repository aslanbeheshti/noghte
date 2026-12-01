using System.Collections.Concurrent;
using System.Globalization;
using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Application.Pricing
{
    /// <summary>خواندن فی‌های انبارگردانی ایمپورت‌شده برای یک اجرای قیمت‌گذاری (فقط دیتابیس).</summary>
    public interface IOpeningBalanceStore
    {
        /// <summary>فی اولین انبارگردانی به ازای PFA در این انبار.</summary>
        Task<IReadOnlyDictionary<int, decimal>> LoadFeesAsync(int facilityId, CancellationToken ct = default);
    }

    public class OpeningBalanceStore : IOpeningBalanceStore
    {
        private readonly AppDbContext _db;
        public OpeningBalanceStore(AppDbContext db) => _db = db;

        public async Task<IReadOnlyDictionary<int, decimal>> LoadFeesAsync(int facilityId, CancellationToken ct = default)
        {
            var rows = await _db.OpeningBalances.AsNoTracking()
                .Where(o => o.FacilityId == facilityId)
                .Select(o => new { o.PfaId, o.Fee })
                .ToListAsync(ct);
            return rows.GroupBy(o => o.PfaId).ToDictionary(g => g.Key, g => g.First().Fee);
        }
    }

    public static class OpeningBalanceStatuses
    {
        public const string Used = "used";
        public const string NoEffectBom = "bom";
        public const string ErpSource = "erp";
        public const string Unchecked = "unchecked";

        public static string Label(string status) => status switch
        {
            Used => "استفاده می‌شود",
            NoEffectBom => "بی‌اثر: این واریانت BOM ندارد و کالایش از روی BOM واریانت دیگر قیمت می‌خورد",
            ErpSource => "بی‌اثر: «منبع قیمت» روی ERP است",
            _ => "ERP هنوز بررسی نشده"
        };
    }

    public class OpeningBalanceRowDto
    {
        public int Id { get; set; }
        public int PfaId { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductTitle { get; set; } = string.Empty;
        public decimal Fee { get; set; }
        public string ImportedBy { get; set; } = string.Empty;
        public DateTime ImportedAt { get; set; }
        public string Status { get; set; } = OpeningBalanceStatuses.Unchecked;
        public string StatusLabel { get; set; } = string.Empty;
    }

    public class OpeningBalanceListDto
    {
        public int? FacilityId { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;
        public string PriceSource { get; set; } = PriceSources.App;
        /// <summary>وضعیت ردیف‌ها با BOMهای ERP بررسی شد</summary>
        public bool ErpChecked { get; set; }
        /// <summary>پیام برای کاربر (مثلاً ERP در دسترس نیست)</summary>
        public string? Message { get; set; }
        public List<OpeningBalanceRowDto> Rows { get; set; } = new();
    }

    public class OpeningBalanceImportResult
    {
        public bool Ok => Errors.Count == 0;
        public int Inserted { get; set; }
        public int Updated { get; set; }
        public List<string> Errors { get; set; } = new();
    }

    /// <summary>خطای کسب‌وکاری صفحه‌ی فی انبارگردانی (پیام فارسی، پاسخ 400).</summary>
    public class OpeningBalanceException : Exception
    {
        public OpeningBalanceException(string message) : base(message) { }
    }

    public interface IOpeningBalanceService
    {
        Task<OpeningBalanceListDto> ListAsync(CancellationToken ct = default);
        Task<(byte[] Bytes, string FileName)> TemplateAsync(CancellationToken ct = default);
        Task<OpeningBalanceImportResult> ImportAsync(Stream xlsx, string importedBy, CancellationToken ct = default);
        Task<bool> DeleteAsync(int id, CancellationToken ct = default);
    }

    /// <summary>
    /// «فی اولین انبارگردانی» هر PFA خام یا دارای BOM در انبار مبنا (منبع قیمت «محاسبه داخل اپ»): ورود انبارگردانی در پیمایش میانگین متحرک
    /// با همین فی ارزش‌گذاری می‌شود؛ مقدار را گردش قلم موجودی ERP می‌دهد. کلید (انبار مبنا، PFA)؛ دوره‌ی مالی لازم نیست.
    /// فقط از ERP می‌خواند؛ هیچ نوشتنی در ERP نیست. ایمپورت همه‌یا‌هیچ است و upsert می‌کند.
    /// </summary>
    public class OpeningBalanceService : IOpeningBalanceService
    {
        public const int MaxRows = 20000;
        private const decimal MaxFee = 9_999_999_999_999_999m; // decimal(18,2)
        private const int MaxConcurrency = 6;

        private readonly AppDbContext _db;
        private readonly ISettingsService _settings;
        private readonly IErpClientFactory _factory;

        public OpeningBalanceService(AppDbContext db, ISettingsService settings, IErpClientFactory factory)
        {
            _db = db;
            _settings = settings;
            _factory = factory;
        }

        // ------------------------------------------------------------------ list

        public async Task<OpeningBalanceListDto> ListAsync(CancellationToken ct = default)
        {
            var s = await _settings.GetAsync(ct);
            var dto = new OpeningBalanceListDto
            {
                FacilityId = s.ReferenceFacilityId,
                FacilityTitle = s.ReferenceFacilityTitle,
                PriceSource = s.PriceSource
            };

            if (s.ReferenceFacilityId is not int facilityId)
            {
                dto.Message = "انبار مبنای میانگین متحرک در «تنظیمات و اتصال» انتخاب نشده.";
                return dto;
            }

            var rows = await _db.OpeningBalances.AsNoTracking()
                .Where(o => o.FacilityId == facilityId)
                .OrderBy(o => o.ProductCode)
                .ToListAsync(ct);

            HashSet<int>? withBom = null;
            if (s.PriceSource == PriceSources.Erp)
            {
                dto.Message = "«منبع قیمت» در تنظیمات روی ERP است؛ این فی‌ها فقط در «محاسبه داخل اپ» اثر دارند.";
            }
            else if (rows.Count > 0)
            {
                var conn = _settings.GetConnection(s);
                if (conn == null) dto.Message = "اتصال ERP تنظیم نشده؛ وضعیت ردیف‌ها بررسی نشد.";
                else
                {
                    try
                    {
                        var reader = _factory.CreateReader(conn);
                        var pfasTask = reader.GetPfasAsync(ct);
                        var bomsTask = reader.GetBomsAsync(TehranTime.Today(), ct);
                        await Task.WhenAll(pfasTask, bomsTask);
                        withBom = PfasWithoutEffect(pfasTask.Result, bomsTask.Result);
                        dto.ErpChecked = true;
                    }
                    catch (ErpException ex) { dto.Message = "ERP بررسی نشد: " + PricingRunService.DescribeError(ex); }
                }
            }

            dto.Rows = rows.Select(o =>
            {
                var status = s.PriceSource == PriceSources.Erp ? OpeningBalanceStatuses.ErpSource
                    : withBom == null ? OpeningBalanceStatuses.Unchecked
                    : withBom.Contains(o.PfaId) ? OpeningBalanceStatuses.NoEffectBom
                    : OpeningBalanceStatuses.Used;
                return new OpeningBalanceRowDto
                {
                    Id = o.Id,
                    PfaId = o.PfaId,
                    ProductId = o.ProductId,
                    ProductCode = o.ProductCode,
                    ProductTitle = o.ProductTitle,
                    Fee = o.Fee,
                    ImportedBy = o.ImportedBy,
                    ImportedAt = o.ImportedAt,
                    Status = status,
                    StatusLabel = OpeningBalanceStatuses.Label(status)
                };
            }).ToList();
            return dto;
        }

        /// <summary>PFAهایی که از روی BOM قیمت می‌خورند: خودشان BOM دارند یا کالایشان یک PFA دارای BOM دارد (فی انبارگردانی بی‌اثر است).</summary>
        internal static HashSet<int> PfasPricedByBom(List<ErpPfa> pfas, List<ErpBom> boms)
        {
            var bomPfas = boms.Select(b => b.ProductFeatureApplicabilityId).ToHashSet();
            var productsWithBom = pfas.Where(p => bomPfas.Contains(p.Id)).Select(p => p.ProductId).ToHashSet();
            var result = new HashSet<int>(bomPfas);
            foreach (var p in pfas.Where(p => productsWithBom.Contains(p.ProductId))) result.Add(p.Id);
            return result;
        }

        /// <summary>
        /// PFAهایی که فی انبارگردانی‌شان بی‌اثر است: واریانت بدون BOM کالایی که واریانت دیگرش BOM دارد (موتور آن را قیمت نمی‌زند).
        /// خود PFA دارای BOM بی‌اثر نیست: اگر در انبار مبنا گردش دارد، اولین انبارگردانی‌اش با همین فی ارزش می‌گیرد (تصمیم ۲۰۲۶-۱۰-۰۷).
        /// </summary>
        internal static HashSet<int> PfasWithoutEffect(List<ErpPfa> pfas, List<ErpBom> boms)
        {
            var result = PfasPricedByBom(pfas, boms);
            result.ExceptWith(boms.Select(b => b.ProductFeatureApplicabilityId));
            return result;
        }

        // ------------------------------------------------------------------ template

        /// <summary>
        /// قالب: PFAهای خامِ انبار مبنا (بدون BOM) که اولین گردششان «انبارگردانی» (ورود) است و هنوز فی ایمپورت‌شده ندارند،
        /// همه‌ی PFAهای دارای BOM که در انبار مبنا قلم موجودی دارند و هنوز فی ندارند (موجودی ابتدای کار نیمه‌ساخته‌ها از فی
        /// انبارگردانی می‌آید، نه از اجزا؛ تصمیم ۲۰۲۶-۱۰-۰۷)، به‌علاوه‌ی همه‌ی PFAهایی که فی ایمپورت‌شده دارند (با همان فی، برای اصلاح
        /// و بارگذاری دوباره). گردش هر قلم خام یک‌بار خوانده می‌شود (حداکثر ۶ هم‌زمان)؛ برای کالای BOM‌دار گردشی خوانده نمی‌شود.
        /// </summary>
        public async Task<(byte[] Bytes, string FileName)> TemplateAsync(CancellationToken ct = default)
        {
            var (s, reader, facilityId) = await RequireErpAsync(ct);
            var today = TehranTime.Today();

            var productsTask = reader.GetProductsAsync(ct);
            var pfasTask = reader.GetPfasAsync(ct);
            var bomsTask = reader.GetBomsAsync(today, ct);
            var stockTask = reader.GetInventoryItemsAsync(facilityId, today, ct);
            await Task.WhenAll(productsTask, pfasTask, bomsTask, stockTask);

            var stock = stockTask.Result
                ?? throw new OpeningBalanceException("موجودی انبار مبنا از ERP خوانده نشد؛ قالب ساخته نشد.");
            var products = productsTask.Result.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            var pfas = pfasTask.Result.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            var byBom = PfasPricedByBom(pfasTask.Result, bomsTask.Result);
            var importedRows = await _db.OpeningBalances.AsNoTracking()
                .Where(o => o.FacilityId == facilityId).ToListAsync(ct);
            var imported = importedRows.Select(o => o.PfaId).ToHashSet();

            var candidates = stock
                .Where(i => i.Id is > 0 && i.PfaId is int pfa && pfas.ContainsKey(pfa) && !byBom.Contains(pfa) && !imported.Contains(pfa)
                            && (i.FacilityId == null || i.FacilityId == facilityId))
                .GroupBy(i => i.PfaId!.Value)
                .Select(g => (PfaId: g.Key, ItemId: g.First().Id!.Value))
                .ToList();

            // PFAهای دارای BOM با قلم موجودی در انبار مبنا (نیمه‌ساخته و هر کالای BOM‌دارِ موجود، بدون توجه به نوع کالا)
            var bomPfas = bomsTask.Result.Select(b => b.ProductFeatureApplicabilityId).ToHashSet();
            var bomCandidates = stock
                .Where(i => i.Id is > 0 && i.PfaId is int pfa && pfas.ContainsKey(pfa) && bomPfas.Contains(pfa) && !imported.Contains(pfa)
                            && (i.FacilityId == null || i.FacilityId == facilityId))
                .Select(i => i.PfaId!.Value)
                .Distinct()
                .ToList();

            var firstIsStocktake = new ConcurrentDictionary<int, bool>();
            using (var gate = new SemaphoreSlim(MaxConcurrency))
            {
                await Task.WhenAll(candidates.Select(async c =>
                {
                    await gate.WaitAsync(ct);
                    try
                    {
                        var txs = await reader.GetInventoryItemTransactionsAsync(c.ItemId, ct);
                        firstIsStocktake[c.PfaId] = txs != null && FirstIsStocktake(txs);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }));
            }

            OpeningBalanceTemplateRow RowFor(int pfaId, decimal? fee, string? storedCode = null, string? storedTitle = null)
            {
                if (!pfas.TryGetValue(pfaId, out var pf))
                    return new OpeningBalanceTemplateRow { Code = storedCode ?? "", Title = storedTitle ?? "", Fee = fee };
                products.TryGetValue(pf.ProductId, out var p);
                return new OpeningBalanceTemplateRow
                {
                    Code = !string.IsNullOrWhiteSpace(pf.Code) ? pf.Code! : p?.Code ?? storedCode ?? "",
                    Title = pf.Title ?? p?.Title ?? pf.ProductTitle ?? storedTitle ?? "",
                    Fee = fee
                };
            }

            var rows = candidates
                .Where(c => firstIsStocktake.TryGetValue(c.PfaId, out var yes) && yes)
                .Select(c => RowFor(c.PfaId, null))
                .Concat(bomCandidates.Select(pfa => RowFor(pfa, null)))
                .Concat(importedRows.Select(o => RowFor(o.PfaId, o.Fee, o.ProductCode, o.ProductTitle)))
                .Where(r => r.Code.Length > 0)
                .OrderBy(r => r.Code, StringComparer.Ordinal)
                .ToList();

            var bytes = ExcelExportService.BuildOpeningBalanceTemplate(
                "فی اولین انبارگردانی" + (s.ReferenceFacilityTitle.Length > 0 ? " — " + s.ReferenceFacilityTitle.Trim() : ""), rows);
            return (bytes, "stocktake-fee-" + facilityId.ToString(CultureInfo.InvariantCulture) + ".xlsx");
        }

        /// <summary>اولین گردش (به ترتیب AppMovingAverage.Order) یک ورود «انبارگردانی» است.</summary>
        internal static bool FirstIsStocktake(IEnumerable<ErpInventoryTransaction> txs)
        {
            // همان ترتیب پیمایش میانگین متحرک
            var first = AppMovingAverage.Order(txs.Where(t => t.Qty > 0 && t.InventoryItemTransactionType != 0), out _)
                .Select(x => x.T)
                .FirstOrDefault();
            return first != null && first.InventoryItemTransactionType > 0 &&
                   AppMovingAverage.NormalizePurpose(first.Purpose) == AppMovingAverage.PurposeStocktake;
        }

        // ------------------------------------------------------------------ import

        internal sealed class ParsedRow
        {
            public int RowNo;
            public string Code = string.Empty;
            public bool CodeWasNumeric;
            public decimal Fee;
        }

        public async Task<OpeningBalanceImportResult> ImportAsync(Stream xlsx, string importedBy, CancellationToken ct = default)
        {
            var result = new OpeningBalanceImportResult();

            // اول فایل (بدون نیاز به ERP)، بعد کدها در ERP
            var parsed = ParseWorkbook(xlsx, result);
            if (!result.Ok) return result;
            if (parsed.Count == 0)
            {
                result.Errors.Add("فایل هیچ ردیف پرشده‌ای ندارد (کد کالا و فی).");
                return result;
            }

            var (_, reader, facilityId) = await RequireErpAsync(ct);
            var productsTask = reader.GetProductsAsync(ct);
            var pfasTask = reader.GetPfasAsync(ct);
            await Task.WhenAll(productsTask, pfasTask);

            var products = productsTask.Result.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            var pfaList = pfasTask.Result.GroupBy(p => p.Id).Select(g => g.First()).ToList();
            var pfaByCode = pfaList
                .Where(p => !string.IsNullOrWhiteSpace(p.Code))
                .GroupBy(p => NormalizeCode(p.Code!), CodeComparer)
                .ToDictionary(g => g.Key, g => g.ToList(), CodeComparer);
            var productByCode = products.Values
                .Where(p => !string.IsNullOrWhiteSpace(p.Code))
                .GroupBy(p => NormalizeCode(p.Code!), CodeComparer)
                .ToDictionary(g => g.Key, g => g.ToList(), CodeComparer);
            var pfasByProduct = pfaList.GroupBy(p => p.ProductId).ToDictionary(g => g.Key, g => g.ToList());

            var resolved = new List<(ParsedRow Row, ErpPfa Pfa)>();
            var firstRowOfPfa = new Dictionary<int, int>();
            foreach (var row in parsed)
            {
                ErpPfa? pfa = null;
                if (pfaByCode.TryGetValue(row.Code, out var pfaMatches))
                {
                    if (pfaMatches.Count > 1) result.Errors.Add($"ردیف {row.RowNo}: کد «{row.Code}» در ERP به بیش از یک واریانت (PFA) تعلق دارد.");
                    else pfa = pfaMatches[0];
                }
                else if (productByCode.TryGetValue(row.Code, out var productMatches))
                {
                    var variants = productMatches.Count == 1 && pfasByProduct.TryGetValue(productMatches[0].Id, out var v) ? v : new List<ErpPfa>();
                    if (productMatches.Count > 1) result.Errors.Add($"ردیف {row.RowNo}: کد کالای «{row.Code}» در ERP به بیش از یک کالا تعلق دارد.");
                    else if (variants.Count == 0) result.Errors.Add($"ردیف {row.RowNo}: کالای «{row.Code}» در ERP واریانت (PFA) ندارد.");
                    else if (variants.Count > 1) result.Errors.Add($"ردیف {row.RowNo}: کالای «{row.Code}» چند واریانت دارد؛ کد واریانت را از قالب وارد کنید.");
                    else pfa = variants[0];
                }
                else
                {
                    result.Errors.Add($"ردیف {row.RowNo}: کد کالای «{row.Code}» در فهرست کالاهای ERP پیدا نشد." +
                        (row.CodeWasNumeric ? " (این خانه عددی است و ممکن است صفرهای ابتدای کد حذف شده باشد؛ ستون «کد کالا» را به‌صورت متن (Text) قالب‌بندی کنید.)" : ""));
                }

                if (pfa == null) continue;
                if (firstRowOfPfa.TryGetValue(pfa.Id, out var firstRow))
                {
                    result.Errors.Add($"ردیف {firstRow} و ردیف {row.RowNo}: هر دو به یک کالا («{pfa.Title ?? row.Code}») می‌رسند.");
                    continue;
                }
                firstRowOfPfa[pfa.Id] = row.RowNo;
                resolved.Add((row, pfa));
            }
            if (!result.Ok) return result;

            var now = DateTime.UtcNow;
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var ids = resolved.Select(r => r.Pfa.Id).ToList();
            var existing = await _db.OpeningBalances
                .Where(o => o.FacilityId == facilityId && ids.Contains(o.PfaId))
                .ToDictionaryAsync(o => o.PfaId, ct);

            foreach (var (row, pfa) in resolved)
            {
                if (!existing.TryGetValue(pfa.Id, out var entity))
                {
                    entity = new OpeningBalance { FacilityId = facilityId, PfaId = pfa.Id };
                    _db.OpeningBalances.Add(entity);
                    result.Inserted++;
                }
                else result.Updated++;

                products.TryGetValue(pfa.ProductId, out var product);
                entity.ProductId = pfa.ProductId;
                entity.ProductCode = Trim(!string.IsNullOrWhiteSpace(pfa.Code) ? pfa.Code! : product?.Code ?? row.Code, 100);
                entity.ProductTitle = Trim(pfa.Title ?? product?.Title ?? pfa.ProductTitle ?? "", 300);
                entity.Fee = row.Fee;
                entity.ImportedBy = Trim(importedBy, 100);
                entity.ImportedAt = now;
            }
            try
            {
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException)
            {
                // ایمپورت هم‌زمانِ همان کالا: ایندکس یکتا (انبار، PFA) نقض شد؛ هیچ ردیفی ذخیره نشده
                _db.ChangeTracker.Clear();
                return new OpeningBalanceImportResult { Errors = { "ایمپورت هم‌زمان انجام شد؛ دوباره تلاش کنید." } };
            }
            return result;
        }

        /// <summary>
        /// خواندن و اعتبارسنجی فایل: ستون‌های «کد کالا | نام کالا | فی انبارگردانی (ریال)» از ردیف ۲.
        /// ردیف کاملاً خالی، یا ردیفی که فقط کد/نام دارد (قالبِ پرنشده)، رد نمی‌شود و فقط کنار گذاشته می‌شود.
        /// </summary>
        internal static List<ParsedRow> ParseWorkbook(Stream xlsx, OpeningBalanceImportResult result)
        {
            XLWorkbook wb;
            try
            {
                wb = new XLWorkbook(xlsx);
            }
            catch (Exception)
            {
                result.Errors.Add("فایل اکسل (xlsx) قابل خواندن نیست. از قالب دانلودی استفاده کنید.");
                return new List<ParsedRow>();
            }

            using (wb)
            {
                var ws = wb.Worksheets.FirstOrDefault();
                if (ws == null)
                {
                    result.Errors.Add("فایل اکسل هیچ برگه‌ای ندارد.");
                    return new List<ParsedRow>();
                }

                var h = ExcelExportService.OpeningBalanceHeaders;
                string HeaderText(int col) => ws.Cell(1, col).GetFormattedString().Trim();
                if (!HeaderText(1).Contains("کد") || !HeaderText(3).Contains("فی"))
                {
                    result.Errors.Add($"سطر اول باید سرستون‌های قالب باشد: «{string.Join(" | ", h)}».");
                    return new List<ParsedRow>();
                }

                var last = ws.LastRowUsed()?.RowNumber() ?? 1;
                if (last - 1 > MaxRows)
                {
                    result.Errors.Add($"فایل بیش از {MaxRows} ردیف دارد.");
                    return new List<ParsedRow>();
                }

                var rows = new List<ParsedRow>();
                var firstRowOfCode = new Dictionary<string, int>(CodeComparer);
                for (var r = 2; r <= last; r++)
                {
                    var codeCell = ws.Cell(r, 1);
                    var feeCell = ws.Cell(r, 3);
                    var code = CellCode(codeCell);

                    if (IsBlank(feeCell)) continue; // ردیف خالی یا قالبِ پرنشده

                    if (code.Length == 0)
                    {
                        result.Errors.Add($"ردیف {r}، ستون «{h[0]}»: کد کالا خالی است.");
                        continue;
                    }

                    var fee = CellNumber(feeCell, r, h[2], MaxFee, result);

                    if (firstRowOfCode.TryGetValue(code, out var firstRow))
                    {
                        result.Errors.Add($"ردیف {firstRow} و ردیف {r}: کد کالای «{code}» تکراری است.");
                        continue;
                    }
                    firstRowOfCode[code] = r;

                    if (fee is decimal f)
                        rows.Add(new ParsedRow { RowNo = r, Code = code, CodeWasNumeric = codeCell.Value.IsNumber, Fee = Math.Round(f, 2, MidpointRounding.AwayFromZero) });
                }
                return rows;
            }
        }

        private static bool IsBlank(IXLCell cell)
            => cell.Value.IsBlank || (cell.Value.IsText && string.IsNullOrWhiteSpace(cell.Value.GetText()));

        private static string CellCode(IXLCell cell)
        {
            var v = cell.Value;
            if (v.IsBlank) return string.Empty;
            if (v.IsNumber) return NormalizeCode(((decimal)v.GetNumber()).ToString(CultureInfo.InvariantCulture));
            return NormalizeCode(cell.GetFormattedString());
        }

        private static decimal? CellNumber(IXLCell cell, int rowNo, string column, decimal max, OpeningBalanceImportResult result)
        {
            decimal? value = null;
            var v = cell.Value;
            if (v.IsNumber)
            {
                var d = v.GetNumber();
                if (!double.IsNaN(d) && !double.IsInfinity(d) && Math.Abs(d) < 7.9e28) value = (decimal)d;
            }
            else if (v.IsText)
            {
                var text = ToEnglishDigits(v.GetText()).Trim()
                    .Replace(",", "").Replace("٬", "").Replace("،", "").Replace(" ", "").Replace("٫", ".");
                if (decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
                    value = d;
            }

            if (value == null)
            {
                result.Errors.Add(IsBlank(cell)
                    ? $"ردیف {rowNo}، ستون «{column}»: خالی است."
                    : $"ردیف {rowNo}، ستون «{column}»: عدد معتبر نیست.");
                return null;
            }
            if (value < 0)
            {
                result.Errors.Add($"ردیف {rowNo}، ستون «{column}»: نمی‌تواند منفی باشد.");
                return null;
            }
            if (value > max)
            {
                result.Errors.Add($"ردیف {rowNo}، ستون «{column}»: عدد خیلی بزرگ است.");
                return null;
            }
            return value;
        }

        /// <summary>مقایسه‌ی کد کالا بعد از NormalizeCode، بدون حساسیت به حروف کوچک و بزرگ.</summary>
        internal static readonly StringComparer CodeComparer = StringComparer.OrdinalIgnoreCase;

        /// <summary>
        /// یکسان‌سازی کد کالا (هر دو طرف: فایل و ERP): ارقام فارسی/عربی → انگلیسی، ي/ك عربی → ی/ک فارسی،
        /// حذف نیم‌فاصله، علامت‌های جهت (LRM/RLM/LRE…/LRI…) و BOM، و حذف فاصله‌ی دو طرف.
        /// </summary>
        internal static string NormalizeCode(string code)
        {
            var sb = new System.Text.StringBuilder(code.Length);
            foreach (var c in ToEnglishDigits(code))
            {
                if (c is '‌' or '‍' or '‎' or '‏' or '﻿' or (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩')) continue;
                sb.Append(c switch { 'ي' => 'ی', 'ى' => 'ی', 'ك' => 'ک', _ => c });
            }
            return sb.ToString().Trim();
        }

        private static string ToEnglishDigits(string s)
        {
            var chars = s.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                if (c >= '۰' && c <= '۹') chars[i] = (char)('0' + (c - '۰'));
                else if (c >= '٠' && c <= '٩') chars[i] = (char)('0' + (c - '٠'));
            }
            return new string(chars);
        }

        // ------------------------------------------------------------------ delete

        public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
        {
            var row = await _db.OpeningBalances.FirstOrDefaultAsync(o => o.Id == id, ct);
            if (row == null) return false;
            _db.OpeningBalances.Remove(row);
            await _db.SaveChangesAsync(ct);
            return true;
        }

        // ------------------------------------------------------------------ helpers

        private async Task<(PricingSettings Settings, IErpReader Reader, int FacilityId)> RequireErpAsync(CancellationToken ct)
        {
            var s = await _settings.GetAsync(ct);
            var conn = _settings.GetConnection(s)
                ?? throw new OpeningBalanceException("اتصال ERP در «تنظیمات و اتصال» کامل نشده است (آدرس، نام کاربری و رمز).");
            if (s.ReferenceFacilityId is not int facilityId)
                throw new OpeningBalanceException("انبار مبنای میانگین متحرک در «تنظیمات و اتصال» انتخاب نشده.");
            return (s, _factory.CreateReader(conn), facilityId);
        }

        private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
