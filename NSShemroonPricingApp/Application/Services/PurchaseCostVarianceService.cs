using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSShemroonPricingApp.Application.Services;

public sealed class PurchaseCostVarianceService(ISettingsService settings, IErpClientFactory erpFactory, TimeProvider clock)
{
    public const int MaxSelection = 20;
    public const int MonthsAvailable = 24;
    private const int MaxInvoicesPerMonth = 1200;
    private const int Approved = PurchaseInvoiceIndex.ApprovedStatus;
    private static readonly SemaphoreSlim ErpReadSlots = new(6);

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TehranTime.Zone).DateTime);

    public async Task<PurchaseVarianceCatalog?> SearchAsync(string query, CancellationToken ct)
    {
        var reader = await ConnectAsync(ct);
        if (reader == null) return null;
        var term = Normalize(query);
        var pfas = await reader.GetPfasAsync(ct);
        var items = pfas.Where(p => p != null && p.Id > 0 && (Normalize(p.Code).Contains(term, StringComparison.Ordinal) ||
                        Normalize(p.Title).Contains(term, StringComparison.Ordinal) || Normalize(p.ProductTitle).Contains(term, StringComparison.Ordinal)))
            .DistinctBy(p => p.Id).Select(ToItem)
            .OrderByDescending(p => Normalize(p.Code) == term).ThenBy(p => p.Title, StringComparer.Ordinal).ThenBy(p => p.PfaId)
            .Take(51).ToArray();
        return new(items.Take(50).ToArray(), items.Length > 50 || reader.TruncatedLists.Count > 0 || pfas.Any(p => p == null), MaxSelection);
    }

    public bool TryGetPeriods(int? year, int? month, out PurchaseVariancePeriod previous, out PurchaseVariancePeriod current)
        => TryGetPeriods(Today, year, month, out previous, out current);

    internal static bool TryGetPeriods(DateOnly today, int? year, int? month, out PurchaseVariancePeriod previous, out PurchaseVariancePeriod current)
    {
        previous = current = default!;
        var (currentYear, currentMonth) = JalaliPeriod.Of(today);
        var lastClosed = JalaliPeriod.Of(JalaliPeriod.MonthStart(currentYear, currentMonth).AddDays(-1));
        if (year.HasValue != month.HasValue) return false;
        var (y, m) = (year ?? lastClosed.Year, month ?? lastClosed.Month);
        if (y < currentYear - 2 || y > currentYear || m is < 1 or > 12) return false;
        var distance = (currentYear - y) * 12 + currentMonth - m;
        if (distance is < 0 or > MonthsAvailable) return false;

        var start = JalaliPeriod.MonthStart(y, m);
        var previousEnd = start.AddDays(-1);
        var (py, pm) = JalaliPeriod.Of(previousEnd);
        previous = new(py, pm, JalaliPeriod.MonthStart(py, pm), previousEnd, false);
        current = new(y, m, start, distance == 0 ? today : JalaliPeriod.MonthEnd(y, m), distance == 0);
        return true;
    }

    public async Task<PurchaseVarianceReport?> GetReportAsync(PurchaseVariancePeriod previous, PurchaseVariancePeriod current,
        int[] pfaIds, CancellationToken ct)
    {
        var reader = await ConnectAsync(ct);
        if (reader == null) return null;

        var pfasTask = reader.GetPfasAsync(ct);
        var productsTask = reader.GetProductsAsync(ct);
        var unitsTask = reader.GetMasterListAsync(ErpMasterKind.Units, ct);
        await Task.WhenAll(pfasTask, productsTask, unitsTask);
        var selectedIds = pfaIds.ToHashSet();
        var invalidCatalogRecords = pfasTask.Result.Count(p => p == null) + productsTask.Result.Count(p => p == null) + unitsTask.Result.Count(u => u == null);
        var pfas = pfasTask.Result.Where(p => p != null && selectedIds.Contains(p.Id)).DistinctBy(p => p.Id).ToDictionary(p => p.Id);
        if (pfas.Count != selectedIds.Count)
        {
            if (reader.TruncatedLists.Count > 0 || invalidCatalogRecords > 0)
                throw new ErpException("فهرست کاتالوگ ERP کامل خوانده نشد.", 502, string.Empty);
            throw new ArgumentException("یک یا چند شناسهٔ کالا در کاتالوگ ERP یافت نشد.", nameof(pfaIds));
        }

        var products = productsTask.Result.Where(p => p != null && p.Id > 0).DistinctBy(p => p.Id).ToDictionary(p => p.Id);
        var units = unitsTask.Result.Where(u => u != null && u.Id > 0).ToArray();
        var kilograms = units.Where(u => string.Equals(u.Code?.Trim(), "kilogram", StringComparison.OrdinalIgnoreCase))
            .Select(u => u.Id).ToHashSet();
        if (kilograms.Count == 0)
            kilograms = units.Where(u => Normalize(u.Title).Replace(" ", "", StringComparison.Ordinal) == "کیلوگرم")
                .Select(u => u.Id).ToHashSet();

        var conversionRates = new ConcurrentDictionary<int, Lazy<Task<decimal?>>>();
        async Task<decimal?> ConvertToKilograms(ErpPurchaseInvoiceItem line)
        {
            if (kilograms.Contains(line.UnitId)) return line.Qty;
            if (line.UnitId <= 0 || kilograms.Count == 0) return null;
            var pfa = pfas[line.ProductFeatureApplicabilityId];
            var validPfaFactor = line.UnitId == pfa.UnitId && pfa.UnitFactor > 0 &&
                products.TryGetValue(pfa.ProductId, out var product) && kilograms.Contains(product.UnitId);
            var factor = validPfaFactor ? pfa.UnitFactor : await conversionRates.GetOrAdd(line.UnitId,
                unitId => new Lazy<Task<decimal?>>(() => ReadConversionAsync(reader, unitId, kilograms, ct))).Value;
            if (factor is not > 0) return null;

            try
            {
                var quantity = line.Qty * factor.Value;
                return quantity > 0 ? quantity : null;
            }
            catch (OverflowException) { return null; }
        }

        var catalogTruncations = reader.TruncatedLists.Count;
        var previousData = await ReadMonthAsync(reader, previous, selectedIds, ConvertToKilograms, ct);
        var currentData = await ReadMonthAsync(reader, current, selectedIds, ConvertToKilograms, ct);
        previousData.Summary.TruncatedLists += catalogTruncations;
        currentData.Summary.TruncatedLists += catalogTruncations;
        previousData.Summary.InvalidCatalogRecords = currentData.Summary.InvalidCatalogRecords = invalidCatalogRecords;
        var items = pfas.Values.Select(ToItem).OrderBy(p => p.Title, StringComparer.Ordinal).ThenBy(p => p.PfaId).ToArray();
        return Calculate(previousData.Summary, currentData.Summary, previousData.Lines, currentData.Lines, items, kilograms.Count > 0);
    }

    private async Task<IErpReader?> ConnectAsync(CancellationToken ct)
    {
        var saved = await settings.GetAsync(ct);
        var connection = settings.GetConnection(saved);
        return connection == null ? null : erpFactory.CreateReader(connection);
    }

    private static PurchaseVarianceItem ToItem(ErpPfa pfa)
        => new(pfa.Id, pfa.Code, pfa.Title ?? pfa.ProductTitle ?? $"#{pfa.Id}");

    private static string Normalize(string? value)
        => string.Concat((value ?? string.Empty).Trim().ToLowerInvariant().Select(c => c switch
        {
            'ي' => 'ی', 'ك' => 'ک', '\u200c' => ' ',
            >= '۰' and <= '۹' => (char)('0' + c - '۰'),
            >= '٠' and <= '٩' => (char)('0' + c - '٠'),
            _ => c
        }));

    private static async Task<(PurchaseVarianceMonth Summary, PurchaseVarianceLine[] Lines)> ReadMonthAsync(IErpReader reader,
        PurchaseVariancePeriod period, HashSet<int> selected, Func<ErpPurchaseInvoiceItem, Task<decimal?>> kilograms, CancellationToken ct)
    {
        var truncationsBefore = reader.TruncatedLists.Count;
        var headers = await reader.GetDocumentsAsync(ErpDocKind.PurchaseInvoices, period.From, period.To, ct);
        var summary = new PurchaseVarianceMonth(period)
        {
            UndatedInvoices = headers.Undated,
            TruncatedLists = reader.TruncatedLists.Count - truncationsBefore
        };
        var candidates = headers.Where(h => h != null && h.Status is null or Approved).ToList();
        summary.UnreadInvoices = candidates.Count(h => h.Id <= 0) + headers.InvalidRecords + headers.Count(h => h == null);
        var ids = candidates.Where(h => h.Id > 0).Select(h => h.Id).Distinct().ToArray();
        summary.OmittedInvoices = Math.Max(0, ids.Length - MaxInvoicesPerMonth);

        var lines = new List<PurchaseVarianceLine>();
        var resultLock = new object();
        await Parallel.ForEachAsync(ids.Take(MaxInvoicesPerMonth), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct },
            async (id, token) =>
            {
                var detail = await ReadDetailAsync(reader, id, token);
                var invoice = await ReadInvoiceAsync(id, detail, period, selected, kilograms);
                lock (resultLock)
                {
                    summary.UnreadInvoices += invoice.Unread;
                    summary.UndatedInvoices += invoice.Undated;
                    summary.InvalidDates += invoice.InvalidDates;
                    summary.InvalidLines += invoice.InvalidLines;
                    lines.AddRange(invoice.Lines);
                }
            });
        return (summary, lines.ToArray());
    }

    private static async Task<ErpPurchaseInvoice?> ReadDetailAsync(IErpReader reader, int id, CancellationToken ct)
    {
        await ErpReadSlots.WaitAsync(ct);
        try { return await reader.GetPurchaseInvoiceAsync(id, ct); }
        catch (JsonException) { return null; }
        catch (ErpException ex) when (!ex.IsFatal) { return null; }
        finally { ErpReadSlots.Release(); }
    }

    private static async Task<decimal?> ReadConversionAsync(IErpReader reader, int fromUnit, HashSet<int> kilograms, CancellationToken ct)
    {
        await ErpReadSlots.WaitAsync(ct);
        try
        {
            foreach (var kgUnit in kilograms.Order())
            {
                var direct = await reader.GetConversionRateAsync(fromUnit, kgUnit, ct);
                if (direct is > 0) return direct;
                var reverse = await reader.GetConversionRateAsync(kgUnit, fromUnit, ct);
                if (reverse is > 0) return 1m / reverse.Value;
            }
            return null;
        }
        catch (Exception ex) when (ex is JsonException or OverflowException || ex is ErpException { IsFatal: false })
        {
            return null;
        }
        finally { ErpReadSlots.Release(); }
    }

    private static async Task<(int Unread, int Undated, int InvalidDates, int InvalidLines, List<PurchaseVarianceLine> Lines)> ReadInvoiceAsync(int id,
        ErpPurchaseInvoice? invoice, PurchaseVariancePeriod period, HashSet<int> selected, Func<ErpPurchaseInvoiceItem, Task<decimal?>> kilograms)
    {
        if (invoice == null || invoice.Id != id || invoice.Status == 0) return (1, 0, 0, 0, []);
        if (invoice.Status != Approved) return (0, 0, 0, 0, []);
        if (ReadTehranDate(invoice.Date) is not DateTime date) return (0, 1, 0, 0, []);
        var day = DateOnly.FromDateTime(date);
        if (day < period.From || day > period.To) return (1, 0, 0, 0, []);
        if (invoice.Items == null) return (1, 0, 0, 0, []);

        var created = ReadTehranDate(invoice.CreationDate);
        DateTime? firstApproval = null;
        var invalidDates = created == null && !string.IsNullOrWhiteSpace(invoice.CreationDate) ? 1 : 0;
        foreach (var status in invoice.StatusHistories ?? [])
        {
            if (status == null || status.Status != Approved) continue;
            var approved = ReadTehranDate(status.CreationDate);
            if (approved == null)
            {
                if (!string.IsNullOrWhiteSpace(status.CreationDate)) invalidDates++;
            }
            else if (firstApproval == null || approved < firstApproval) firstApproval = approved;
        }

        var invalidLines = 0;
        var unidentifiedLine = false;
        var incompletePfas = new HashSet<int>();
        var lines = new List<PurchaseVarianceLine>();
        foreach (var item in invoice.Items)
        {
            if (item == null || item.ProductFeatureApplicabilityId <= 0)
            {
                invalidLines++;
                unidentifiedLine = true;
                continue;
            }
            if (!selected.Contains(item.ProductFeatureApplicabilityId)) continue;
            if (!item.TryGetNetAmount(out var netAmount))
            {
                invalidLines++;
                incompletePfas.Add(item.ProductFeatureApplicabilityId);
                continue;
            }
            var supplier = invoice.Supplier is > 0 ? invoice.Supplier : null;
            lines.Add(new(id, item.ProductFeatureApplicabilityId, supplier, invoice.SupplierName, invoice.Number,
                day, created, firstApproval, await kilograms(item), netAmount));
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (unidentifiedLine || incompletePfas.Contains(line.PfaId)) lines[i] = line with { Incomplete = true };
        }
        return (0, 0, invalidDates, invalidLines, lines);
    }

    private static DateTime? ReadTehranDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (TehranTime.DayOf(text) == null) return null;
        var hasZone = text.EndsWith('Z') || text.EndsWith('z') || text.AsSpan(10).IndexOfAny('+', '-') >= 0;
        if (hasZone && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var zoned))
            return TimeZoneInfo.ConvertTime(zoned, TehranTime.Zone).DateTime;
        if (!hasZone && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return local;
        return null;
    }

    internal static PurchaseVarianceReport Calculate(PurchaseVarianceMonth previous, PurchaseVarianceMonth current,
        PurchaseVarianceLine[] oldLines, PurchaseVarianceLine[] newLines, PurchaseVarianceItem[] items, bool kilogramUnitFound)
    {
        static bool Comparable(PurchaseVarianceLine l) => !l.Incomplete && l.Kilograms > 0 && l.SupplierId > 0;
        static Dictionary<(int Pfa, int Supplier), Basket> Group(PurchaseVarianceLine[] lines) => lines.Where(Comparable)
            .GroupBy(l => (l.PfaId, l.SupplierId!.Value))
            .ToDictionary(g => g.Key, g => new Basket(g.Sum(l => l.Kilograms!.Value), g.Sum(l => l.NetAmount)));

        static HashSet<(int PfaId, int SupplierId)> KnownGroups(PurchaseVarianceLine[] lines)
            => lines.Where(l => l.SupplierId > 0).Select(l => (l.PfaId, l.SupplierId!.Value)).ToHashSet();

        var oldKnown = KnownGroups(oldLines);
        var newKnown = KnownGroups(newLines);
        var oldGroups = Group(oldLines);
        var newGroups = Group(newLines);
        var common = oldGroups.Keys.Intersect(newGroups.Keys).ToHashSet();
        var oldCommon = common.Select(k => oldGroups[k]).ToArray();
        var newCommon = common.Select(k => newGroups[k]).ToArray();
        var oldKg = oldCommon.Sum(b => b.Kilograms);
        var newKg = newCommon.Sum(b => b.Kilograms);
        var oldAmount = oldCommon.Sum(b => b.NetAmount);
        var newAmount = newCommon.Sum(b => b.NetAmount);
        // Division can produce repeating decimal rates. Allocate rounding residue to mix.
        var rate = decimal.Round(common.Sum(k => newGroups[k].NetAmount - newGroups[k].Kilograms * oldGroups[k].Rate), 6);
        var quantity = oldKg == 0 ? 0 : decimal.Round((newKg - oldKg) * (oldAmount / oldKg), 6);
        var mix = newAmount - oldAmount - rate - quantity;
        var added = newGroups.Where(p => !oldKnown.Contains(p.Key)).Sum(p => p.Value.NetAmount);
        var removed = -oldGroups.Where(p => !newKnown.Contains(p.Key)).Sum(p => p.Value.NetAmount);
        var oldAmountOther = oldLines.Sum(l => l.NetAmount) - oldAmount + removed;
        var newAmountOther = newLines.Sum(l => l.NetAmount) - newAmount - added;
        var other = newAmountOther - oldAmountOther;

        CompleteSummary(previous, oldLines, oldKg);
        CompleteSummary(current, newLines, newKg);
        var effects = new PurchaseVarianceEffects(rate, quantity, mix, added, removed, other, current.NetAmount - previous.NetAmount);

        var documents = ReadDocuments(oldLines, true).Concat(ReadDocuments(newLines, false)).ToArray();
        var increases = new List<PurchaseVarianceIncrease>();
        foreach (var group in documents.Where(d => d.SupplierId != null && common.Contains((d.PfaId, d.SupplierId.Value)))
                     .GroupBy(d => (d.PfaId, d.SupplierId)))
        {
            var baseline = group.LastOrDefault(d => d.IsPrevious && d.Rate != null);
            if (baseline?.Rate == null) continue;
            baseline.IsBaseline = true;
            var first = group.FirstOrDefault(d => !d.IsPrevious && d.Rate > baseline.Rate);
            if (first == null) continue;
            first.IsFirstIncrease = true;
            increases.Add(new(first.PfaId, first.SupplierId!.Value, first.SupplierName ?? baseline.SupplierName, baseline, first));
        }

        return new(previous, current, previous.Incomplete || current.Incomplete, effects,
            increases.OrderBy(i => i.First.Date).ThenBy(i => i.First.CreatedAt).ThenBy(i => i.First.InvoiceId).ToArray(),
            documents, items, kilogramUnitFound);
    }

    private sealed record Basket(decimal Kilograms, decimal NetAmount)
    {
        public decimal Rate => NetAmount / Kilograms;
    }

    private static void CompleteSummary(PurchaseVarianceMonth month, PurchaseVarianceLine[] lines, decimal commonKg)
    {
        month.NetAmount = lines.Sum(l => l.NetAmount);
        month.Kilograms = lines.Sum(l => l.Kilograms.GetValueOrDefault());
        month.ComparableKilograms = commonKg;
        month.ValidLines = lines.Length;
        month.ConvertedLines = lines.Count(l => l.Kilograms > 0);
        month.UnconvertedLines = month.ValidLines - month.ConvertedLines;
        month.UnknownSupplierLines = lines.Count(l => !(l.SupplierId > 0));
    }

    private static IEnumerable<PurchaseVarianceDocument> ReadDocuments(PurchaseVarianceLine[] lines, bool previous)
        => lines.GroupBy(l => (l.InvoiceId, l.PfaId)).Select(g =>
        {
            var first = g.First();
            decimal? kg = g.All(l => !l.Incomplete && l.Kilograms > 0) ? g.Sum(l => l.Kilograms!.Value) : null;
            var net = g.Sum(l => l.NetAmount);
            decimal? rate = first.SupplierId > 0 && kg > 0 ? net / kg : null;
            return new PurchaseVarianceDocument(first.InvoiceId, first.PfaId, first.SupplierId, first.SupplierName, first.Number,
                first.Date, first.CreatedAt, first.FirstApprovedAt, kg, net, rate, previous);
        }).OrderBy(d => d.Date).ThenBy(d => d.CreatedAt).ThenBy(d => d.InvoiceId).ThenBy(d => d.PfaId);
}

public sealed record PurchaseVarianceItem(int PfaId, string? Code, string Title);
public sealed record PurchaseVarianceCatalog(PurchaseVarianceItem[] Items, bool Truncated, int MaxSelection);
public sealed record PurchaseVariancePeriod(int Year, int Month, DateOnly From, DateOnly To, bool IsCurrent);

public sealed class PurchaseVarianceMonth(PurchaseVariancePeriod period)
{
    public int Year => period.Year;
    public int Month => period.Month;
    public DateOnly From => period.From;
    public DateOnly To => period.To;
    public bool IsCurrent => period.IsCurrent;
    public decimal NetAmount { get; internal set; }
    public decimal Kilograms { get; internal set; }
    public decimal ComparableKilograms { get; internal set; }
    public int ValidLines { get; internal set; }
    public int ConvertedLines { get; internal set; }
    public int UnconvertedLines { get; internal set; }
    public int UnknownSupplierLines { get; internal set; }
    public int UnreadInvoices { get; internal set; }
    public int UndatedInvoices { get; internal set; }
    public int InvalidDates { get; internal set; }
    public int TruncatedLists { get; internal set; }
    public int OmittedInvoices { get; internal set; }
    public int InvalidLines { get; internal set; }
    public int InvalidCatalogRecords { get; internal set; }
    public bool Incomplete => IsCurrent || UnreadInvoices > 0 || UndatedInvoices > 0 || InvalidDates > 0
        || TruncatedLists > 0 || OmittedInvoices > 0 || InvalidLines > 0 || InvalidCatalogRecords > 0;
}

internal sealed record PurchaseVarianceLine(int InvoiceId, int PfaId, int? SupplierId, string? SupplierName, string? Number,
    DateOnly Date, DateTime? CreatedAt, DateTime? FirstApprovedAt, decimal? Kilograms, decimal NetAmount, bool Incomplete = false);

public sealed record PurchaseVarianceEffects(decimal Rate, decimal Quantity, decimal Mix, decimal NewGroups, decimal RemovedGroups,
    decimal Incomparable, decimal Change);

public sealed record PurchaseVarianceDocument(int InvoiceId, int PfaId, int? SupplierId, string? SupplierName, string? Number,
    DateOnly Date, DateTime? CreatedAt, DateTime? FirstApprovedAt, decimal? Kilograms, decimal NetAmount, decimal? Rate, bool IsPrevious)
{
    public bool IsBaseline { get; internal set; }
    public bool IsFirstIncrease { get; internal set; }
}

public sealed record PurchaseVarianceIncrease(int PfaId, int SupplierId, string? SupplierName, PurchaseVarianceDocument Baseline,
    PurchaseVarianceDocument First);

public sealed record PurchaseVarianceReport(PurchaseVarianceMonth Previous, PurchaseVarianceMonth Current, bool Incomplete,
    PurchaseVarianceEffects Effects, PurchaseVarianceIncrease[] FirstIncreases, PurchaseVarianceDocument[] Documents,
    PurchaseVarianceItem[] Items, bool KilogramUnitFound);
