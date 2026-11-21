using System.Collections.Concurrent;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo
{
    /// <summary>
    /// یک ردیف ماژول HIFO (همان شکل برای اجرای در حافظه و اجرای ذخیره‌شده، تا ذخیره و بازکردن دوباره دقیقاً یک عدد بدهد).
    /// مبالغ به ریال، به ازای واحد پایه‌ی کالا، گرد به ۲ رقم اعشار.
    /// </summary>
    public sealed class HifoRowView
    {
        public int PfaId { get; init; }
        public int ProductId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public string Unit { get; init; } = string.Empty;
        public decimal? LastPrice { get; init; }
        public decimal? AvgPrice { get; init; }
        public decimal? Last3Price { get; init; }
        public int? Last3Count { get; init; }
        public decimal? HifoPrice { get; init; }
        /// <summary>last / avg / last3 / bom / null</summary>
        public string? HifoSource { get; init; }
        /// <summary>کالای BOM‌دار (تب «بهای تمام‌شده محصولات»)؛ وگرنه ماده اولیه (تب «قیمت مواد اولیه»)</summary>
        public bool IsProduct => HifoSource == HifoSources.Bom;
        public bool Incomplete { get; init; }
        public List<string> Warnings { get; init; } = new();

        internal static decimal? Round(decimal? v) => v.HasValue ? Math.Round(v.Value, 2, MidpointRounding.AwayFromZero) : null;

        internal static HifoRowView From(PricedRow r) => new()
        {
            PfaId = r.PfaId,
            ProductId = r.ProductId,
            Code = Trim(r.Code, 100),
            Title = Trim(r.Title, 300),
            Kind = r.Kind,
            Unit = Trim(r.Unit, 100),
            LastPrice = Round(r.LastPrice),
            AvgPrice = Round(r.AvgPrice),
            Last3Price = Round(r.Last3Price),
            Last3Count = r.Last3Count,
            HifoPrice = Round(r.HifoPrice),
            HifoSource = r.HifoSource,
            Incomplete = r.IncompleteHifo,
            Warnings = (r.HifoWarnings ?? new List<string>()).ToList()
        };

        internal static HifoRowView From(HifoRunItem i) => new()
        {
            PfaId = i.PfaId,
            ProductId = i.ProductId,
            Code = i.Code,
            Title = i.Title,
            Kind = i.Kind,
            Unit = i.Unit,
            LastPrice = i.LastPrice,
            AvgPrice = i.AvgPrice,
            Last3Price = i.Last3Price,
            Last3Count = i.Last3Count,
            HifoPrice = i.HifoPrice,
            HifoSource = i.HifoSource,
            Incomplete = i.Incomplete,
            Warnings = string.IsNullOrEmpty(i.Warnings) ? new List<string>() : i.Warnings.Split('\n').ToList()
        };

        internal static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
    }

    /// <summary>وضعیت یک اجرای پس‌زمینه‌ی HIFO (فقط در حافظه تا «ذخیره»).</summary>
    public sealed class HifoRunState
    {
        public Guid Id { get; } = Guid.NewGuid();
        public DateOnly Date { get; init; }
        public string StartedBy { get; init; } = string.Empty;
        public DateTime StartedAt { get; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; set; }

        public volatile string Status = RunStatuses.Running;
        public volatile string Message = "در صف اجرا…";
        public int Done;
        public int Total;

        public PeriodInfo? Period { get; set; }
        public SnapshotMeta? Meta { get; set; }
        public List<string> RunWarnings { get; set; } = new();
        public List<HifoRowView>? Rows { get; set; }
        /// <summary>درخت هزینه‌ی هر PFA به شکل JSON (همان رشته‌ای که ذخیره می‌شود)</summary>
        public Dictionary<int, string> Details { get; set; } = new();
        /// <summary>افزودنی (هزینه‌ی کانال): ChannelCostJson هر PFA BOM‌دار (همان رشته‌ای که ذخیره می‌شود)</summary>
        public Dictionary<int, string> ChannelCosts { get; set; } = new();
        public bool Saved { get; set; }
    }

    public interface IHifoRunService
    {
        /// <summary>محاسبه‌ی پس‌زمینه‌ی HIFO برای یک روز (پیگیری با Get).</summary>
        HifoRunState Start(DateOnly date, string startedBy);

        HifoRunState? Get(Guid id);
    }

    /// <summary>
    /// اجرای پس‌زمینه‌ی ماژول HIFO: همان موتور و همان مسیر داده‌ی قیمت‌گذاری روز (PricingRunService.ComputeInScopeAsync) با مسیر HIFO روشن.
    /// Singleton؛ هر اجرا scope خودش را دارد.
    /// </summary>
    public sealed class HifoRunService : IHifoRunService, IHifoRunSlots
    {
        private static readonly TimeSpan RunRetention = TimeSpan.FromHours(3);
        private const int MaxConcurrentRuns = 2;

        private readonly ConcurrentDictionary<Guid, HifoRunState> _runs = new();
        private readonly object _startLock = new();
        /// <summary>جایگاه‌های گرفته‌شده توسط HIFO بازه‌ای (زیر _startLock)؛ در همان سقف MaxConcurrentRuns شمرده می‌شوند.</summary>
        private int _heldSlots;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<HifoRunService> _logger;

        public HifoRunService(IServiceScopeFactory scopeFactory, ILogger<HifoRunService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public HifoRunState Start(DateOnly date, string startedBy)
        {
            var run = new HifoRunState { Date = date, StartedBy = startedBy };
            // شمارش اجراهای در جریان و ثبت اجرای جدید یک‌جا (دو درخواست هم‌زمان از سقف رد نشوند)
            lock (_startLock)
            {
                Cleanup();
                if (_runs.Values.Count(r => r.Status == RunStatuses.Running) + _heldSlots >= MaxConcurrentRuns)
                    throw new PricingException("چند محاسبه‌ی HIFO هم‌اکنون در حال اجراست؛ کمی بعد دوباره امتحان کنید.");
                _runs[run.Id] = run;
            }
            var progress = new InlineProgress(p =>
            {
                run.Message = p.Message;
                Volatile.Write(ref run.Done, p.Done);
                Volatile.Write(ref run.Total, p.Total);
            });

            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var (result, meta) = await PricingRunService.ComputeInScopeAsync(scope.ServiceProvider, date, SnapshotSources.Manual,
                        startedBy, computeHifo: true, progress, CancellationToken.None);
                    Fill(run, result, meta);
                    run.Message = $"{run.Rows!.Count(r => !r.IsProduct)} ماده اولیه و {run.Rows!.Count(r => r.IsProduct)} محصول محاسبه شد.";
                    run.Status = RunStatuses.Succeeded;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "اجرای HIFO {Date} شکست خورد", date);
                    run.Message = PricingRunService.DescribeError(ex);
                    run.Status = RunStatuses.Failed;
                }
                finally
                {
                    run.FinishedAt = DateTime.UtcNow;
                }
            });
            return run;
        }

        public bool TryAcquireSlot()
        {
            lock (_startLock)
            {
                if (_runs.Values.Count(r => r.Status == RunStatuses.Running) + _heldSlots >= MaxConcurrentRuns) return false;
                _heldSlots++;
                return true;
            }
        }

        public void ReleaseSlot()
        {
            lock (_startLock)
            {
                if (_heldSlots > 0) _heldSlots--;
            }
        }

        /// <summary>نتیجه‌ی موتور ← ردیف‌های ماژول (گرد شده) و درخت JSON؛ همان چیزی که ذخیره می‌شود.</summary>
        internal static void Fill(HifoRunState run, PricingRunResult result, SnapshotMeta meta)
        {
            run.Period = result.Period;
            run.Meta = meta;
            run.RunWarnings = result.RunWarnings.ToList();
            run.Details = result.Rows.GroupBy(r => r.PfaId).ToDictionary(g => g.Key, g => JsonSerializer.Serialize(g.First().Detail, SnapshotService.DetailJsonOptions));
            run.Rows = result.Rows.GroupBy(r => r.PfaId).Select(g => HifoRowView.From(g.First())).ToList();
            run.ChannelCosts = result.Rows.GroupBy(r => r.PfaId).Where(g => g.First().ChannelGroups != null)
                .ToDictionary(g => g.Key, g => ChannelCostGroup.Serialize(g.First().ChannelGroups!));
        }

        public HifoRunState? Get(Guid id)
        {
            Cleanup(); // اجراهای تمام‌شده‌ی قدیمی بدون Start جدید هم منقضی شوند
            return _runs.TryGetValue(id, out var r) ? r : null;
        }

        private void Cleanup()
        {
            var cutoff = DateTime.UtcNow - RunRetention;
            foreach (var kv in _runs)
            {
                if (kv.Value.Status != RunStatuses.Running && kv.Value.StartedAt < cutoff) _runs.TryRemove(kv.Key, out _);
            }
        }

        private sealed class InlineProgress : IProgress<PricingProgress>
        {
            private readonly Action<PricingProgress> _handler;
            public InlineProgress(Action<PricingProgress> handler) => _handler = handler;
            public void Report(PricingProgress value) => _handler(value);
        }
    }

    public sealed class HifoSavedSummary
    {
        public int Id { get; init; }
        public DateOnly RunDate { get; init; }
        public string PeriodTitle { get; init; } = string.Empty;
        public string FacilityTitle { get; init; } = string.Empty;
        public string SavedBy { get; init; } = string.Empty;
        public DateTime SavedAt { get; init; }
        public int RawCount { get; init; }
        public int ProductCount { get; init; }
        public int IncompleteCount { get; init; }
    }

    public interface IHifoStore
    {
        Task<bool> ExistsAsync(DateOnly date, CancellationToken ct = default);

        /// <summary>
        /// اجرای روز را ذخیره می‌کند. اگر همان روز ذخیره شده: replace=true → در همان تراکنش جایگزین می‌شود؛
        /// replace=false → null (نیاز به تأیید کاربر). بررسی وجود داخل تراکنش است.
        /// </summary>
        Task<HifoRun?> SaveAsync(HifoRunState run, string savedBy, bool replace, CancellationToken ct = default);

        Task<List<HifoSavedSummary>> ListAsync(CancellationToken ct = default);

        /// <summary>اجرای ذخیره‌شده با ردیف‌ها (بدون DetailJson)؛ null = پیدا نشد.</summary>
        Task<(HifoRun Run, List<HifoRowView> Rows)?> GetAsync(int id, CancellationToken ct = default);

        Task<string?> GetDetailJsonAsync(int id, int pfaId, CancellationToken ct = default);
    }

    public sealed class HifoStore : IHifoStore
    {
        private readonly AppDbContext _db;

        public HifoStore(AppDbContext db) => _db = db;

        public Task<bool> ExistsAsync(DateOnly date, CancellationToken ct = default) => _db.HifoRuns.AnyAsync(r => r.RunDate == date, ct);

        public async Task<HifoRun?> SaveAsync(HifoRunState run, string savedBy, bool replace, CancellationToken ct = default)
        {
            if (run.Rows == null) throw new PricingException("نتیجه‌ی محاسبه پیدا نشد؛ دوباره محاسبه کنید.");
            var entity = new HifoRun
            {
                RunDate = run.Date,
                PeriodId = run.Period?.Id,
                PeriodTitle = HifoRowView.Trim(run.Period?.Title ?? string.Empty, 200),
                FacilityId = run.Meta?.FacilityId,
                FacilityTitle = HifoRowView.Trim(run.Meta?.FacilityTitle ?? string.Empty, 200),
                MultiVariantRule = HifoRowView.Trim(run.Meta?.MultiVariantRule ?? string.Empty, 10),
                RunWarnings = string.Join("\n", run.RunWarnings),
                SavedBy = HifoRowView.Trim(savedBy, 100),
                SavedAt = DateTime.UtcNow,
                Items = run.Rows.Select(r => new HifoRunItem
                {
                    PfaId = r.PfaId,
                    ProductId = r.ProductId,
                    Code = r.Code,
                    Title = r.Title,
                    Kind = r.Kind,
                    Unit = r.Unit,
                    LastPrice = r.LastPrice,
                    AvgPrice = r.AvgPrice,
                    Last3Price = r.Last3Price,
                    Last3Count = r.Last3Count,
                    HifoPrice = r.HifoPrice,
                    HifoSource = r.HifoSource,
                    Incomplete = r.Incomplete,
                    Warnings = string.Join("\n", r.Warnings),
                    DetailJson = run.Details.TryGetValue(r.PfaId, out var d) ? d : string.Empty,
                    ChannelCostJson = run.ChannelCosts.TryGetValue(r.PfaId, out var cc) ? cc : null
                }).ToList()
            };

            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var existing = await _db.HifoRuns.Include(r => r.Items).Where(r => r.RunDate == run.Date).ToListAsync(ct);
            if (existing.Count > 0)
            {
                if (!replace) return null; // تراکنش بدون Commit برگردانده می‌شود
                _db.HifoRuns.RemoveRange(existing);
                await _db.SaveChangesAsync(ct);
            }
            _db.HifoRuns.Add(entity);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return entity;
        }

        public async Task<List<HifoSavedSummary>> ListAsync(CancellationToken ct = default)
        {
            var list = await _db.HifoRuns.AsNoTracking()
                .Select(r => new HifoSavedSummary
                {
                    Id = r.Id,
                    RunDate = r.RunDate,
                    PeriodTitle = r.PeriodTitle,
                    FacilityTitle = r.FacilityTitle,
                    SavedBy = r.SavedBy,
                    SavedAt = r.SavedAt,
                    RawCount = r.Items.Count(i => i.HifoSource != HifoSources.Bom),
                    ProductCount = r.Items.Count(i => i.HifoSource == HifoSources.Bom),
                    IncompleteCount = r.Items.Count(i => i.Incomplete)
                })
                .ToListAsync(ct);
            return list.OrderByDescending(r => r.RunDate).ToList();
        }

        public async Task<(HifoRun Run, List<HifoRowView> Rows)?> GetAsync(int id, CancellationToken ct = default)
        {
            var run = await _db.HifoRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
            if (run == null) return null;
            var items = await _db.HifoRunItems.AsNoTracking()
                .Where(i => i.HifoRunId == id)
                .OrderBy(i => i.Id)
                .Select(i => new HifoRunItem
                {
                    PfaId = i.PfaId, ProductId = i.ProductId, Code = i.Code, Title = i.Title, Kind = i.Kind, Unit = i.Unit,
                    LastPrice = i.LastPrice, AvgPrice = i.AvgPrice, Last3Price = i.Last3Price, Last3Count = i.Last3Count,
                    HifoPrice = i.HifoPrice, HifoSource = i.HifoSource, Incomplete = i.Incomplete, Warnings = i.Warnings
                })
                .ToListAsync(ct);
            return (run, items.Select(HifoRowView.From).ToList());
        }

        public Task<string?> GetDetailJsonAsync(int id, int pfaId, CancellationToken ct = default)
            => _db.HifoRunItems.AsNoTracking().Where(i => i.HifoRunId == id && i.PfaId == pfaId).Select(i => (string?)i.DetailJson).FirstOrDefaultAsync(ct);
    }

    /// <summary>خروجی اکسل HIFO: دو برگه («قیمت مواد اولیه» و «بهای تمام‌شده محصولات»)، راست‌به‌چپ، تاریخ شمسی.</summary>
    public static class HifoExcel
    {
        public static byte[] Build(DateOnly date, IReadOnlyList<HifoRowView> rows, string currency)
        {
            var divisor = ExcelExportService.CurrencyDivisor(currency);
            using var wb = new XLWorkbook();

            var raw = wb.Worksheets.Add("قیمت مواد اولیه");
            Sheet(raw, date, new[]
            {
                "تاریخ", "کد", "کالا", "نوع", "واحد",
                "آخرین قیمت خرید (" + currency + ")", "میانگین متحرک (" + currency + ")", "میانگین ۳ خرید آخر (" + currency + ")",
                "تعداد خرید", "قیمت انتخابی HIFO (" + currency + ")", "برنده", "ناقص", "هشدارها"
            }, rows.Where(r => !r.IsProduct), (ws, r, x) =>
            {
                Money(ws.Cell(r, 6), x.LastPrice, divisor);
                Money(ws.Cell(r, 7), x.AvgPrice, divisor);
                Money(ws.Cell(r, 8), x.Last3Price, divisor);
                if (x.Last3Count is > 0) ws.Cell(r, 9).Value = x.Last3Count.Value;
                Money(ws.Cell(r, 10), x.HifoPrice, divisor);
                ws.Cell(r, 11).Value = HifoSources.Label(x.HifoSource);
                ws.Cell(r, 12).Value = x.Incomplete ? "بله" : "";
                ws.Cell(r, 13).Value = string.Join(" | ", x.Warnings);
            }, new[] { 6, 7, 8, 10 });

            var products = wb.Worksheets.Add("بهای تمام‌شده محصولات");
            Sheet(products, date, new[]
            {
                "تاریخ", "کد", "محصول", "نوع", "واحد",
                "بهای تمام‌شده HIFO (" + currency + ")", "آخرین قیمت خرید (" + currency + ")", "میانگین متحرک (" + currency + ")",
                "ناقص", "هشدارها"
            }, rows.Where(r => r.IsProduct), (ws, r, x) =>
            {
                Money(ws.Cell(r, 6), x.HifoPrice, divisor);
                Money(ws.Cell(r, 7), x.LastPrice, divisor);
                Money(ws.Cell(r, 8), x.AvgPrice, divisor);
                ws.Cell(r, 9).Value = x.Incomplete ? "بله" : "";
                ws.Cell(r, 10).Value = string.Join(" | ", x.Warnings);
            }, new[] { 6, 7, 8 });

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        private static void Money(IXLCell cell, decimal? v, decimal divisor)
        {
            if (v.HasValue) cell.Value = Math.Round(v.Value / divisor, 0, MidpointRounding.AwayFromZero);
        }

        private static void Sheet(IXLWorksheet ws, DateOnly date, string[] headers, IEnumerable<HifoRowView> rows,
            Action<IXLWorksheet, int, HifoRowView> fill, int[] moneyColumns)
        {
            ws.RightToLeft = true;
            for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
            var header = ws.Range(1, 1, 1, headers.Length);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EEF8F2");

            var r = 2;
            foreach (var x in rows.OrderBy(x => x.Code, StringComparer.Ordinal).ThenBy(x => x.PfaId))
            {
                ws.Cell(r, 1).Value = TehranTime.ToJalali(date);
                ws.Cell(r, 2).Value = x.Code;
                ws.Cell(r, 3).Value = x.Title;
                ws.Cell(r, 4).Value = ProductKinds.Label(x.Kind);
                ws.Cell(r, 5).Value = x.Unit;
                fill(ws, r, x);
                r++;
            }
            if (r == 2) ws.Cell(2, 1).Value = "بدون داده";

            foreach (var c in moneyColumns) ws.Column(c).Style.NumberFormat.Format = "#,##0";
            ws.Columns(1, headers.Length - 1).AdjustToContents(1, Math.Min(r, 500));
            ws.Column(headers.Length).Width = 60;
            ws.SheetView.FreezeRows(1);
        }
    }
}
