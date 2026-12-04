using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Hifo;

public record ChannelFoodCostMetrics(decimal NetSales, decimal CoveredNet, decimal Quantity, decimal CoveredQuantity,
    decimal FoodCost, decimal PackagingCost, decimal? FoodCostPct, decimal? Margin, decimal? CoveragePct);

public sealed record ChannelFoodCostPeriod(string From, string To, IReadOnlyList<ChannelFoodCostBreakdown> Channels,
    [property: JsonIgnore] ChannelFoodCostMetrics Metrics) : ChannelFoodCostMetrics(Metrics);

public sealed record ChannelFoodCostBreakdown(string ChannelKey, string ChannelLabel, [property: JsonIgnore] ChannelFoodCostMetrics Metrics)
    : ChannelFoodCostMetrics(Metrics);

public sealed record ChannelFoodCostTrend(string Date, string ChannelKey, string ChannelLabel, decimal NetSales,
    decimal CoveredNet, decimal CoveredQuantity, decimal FoodCost, decimal PackagingCost, decimal? FoodCostPct);

public sealed record ChannelFoodCostEffects(decimal? DeltaPct, decimal? NormPct, decimal? RatePct, decimal? OtherPct,
    decimal ComparableCurrentNet, decimal ComparableBaseNet, decimal? ComparableCurrentPct, decimal? ComparableBasePct,
    int ComparableDishes, bool AttributionAvailable);

public sealed record ChannelFoodCostIngredient(int ProductId, string Code, string Title, string Unit,
    bool Packaging, decimal NormPct, decimal RatePct, decimal NormCost, decimal RateCost, IReadOnlyList<ChannelFoodCostDishEffect> Dishes);

public sealed record ChannelFoodCostDishEffect(int PfaId, string Title, string ChannelKey, string ChannelLabel,
    decimal BaseNorm, decimal CurrentNorm, decimal BaseRate, decimal CurrentRate, decimal NormPct, decimal RatePct);

public sealed record ChannelFoodCostChannelOption(string ChannelKey, string ChannelLabel);

/// <summary>روند روزانهٔ فروش و بهای هر بخش (شعبه/برند/کانال) برای نمودارهای سرتاسری.</summary>
public sealed record ChannelFoodCostSegmentTrend(string Date, string Scope, string Key, string Label,
    string ChannelKey, decimal Quantity, decimal NetSales, decimal FoodCost, decimal PackagingCost);

/// <summary>مارجین PC1 هر برند در دورهٔ گزارش (برای نمودار ترکیب مارجین برند).</summary>
public sealed record ChannelFoodCostBrandMargin(int? BrandId, string Title, decimal Margin, decimal CoveredNet, decimal? MarginPct);

/// <summary>سطر برند در سطح برند×شعبه×کانال×محصول با مبنای فروش پوشش‌دار؛
/// جدول عملکرد برندها، دریل‌داون محصولات و فیلترهای کارت مارجین برند از همین ساخته می‌شوند.</summary>
public sealed record ChannelFoodCostBrandFact(int? BrandId, string BrandTitle, int? BranchId, string BranchTitle,
    string ChannelKey, string ChannelLabel, int PfaId, string ProductTitle,
    decimal CoveredNet, decimal CoveredQuantity, decimal FoodCost, decimal PackagingCost);

/// <summary>فروش هر شعبه در دورهٔ گزارش (برای نمودار ترکیب فروش شعب).</summary>
public sealed record ChannelFoodCostBranchSales(int? BranchId, string Title, decimal NetSales, decimal CoveredNet,
    decimal Quantity, decimal? CoveragePct);

public sealed record ChannelFoodCostAnalysis(ChannelFoodCostPeriod Base, ChannelFoodCostPeriod Current,
    IReadOnlyList<FoodCostBranchOption> Branches, IReadOnlyList<ChannelFoodCostChannelOption> ChannelOptions,
    IReadOnlyList<ChannelFoodCostTrend> Trend, ChannelFoodCostEffects Effects,
    IReadOnlyList<ChannelFoodCostIngredient> Ingredients, IReadOnlyList<string> Warnings,
    IReadOnlyList<ChannelFoodCostBrandOption> BrandOptions, IReadOnlyList<ChannelFoodCostMenuOption> MenuOptions,
    int Model, string? EvalDate, IReadOnlyList<ChannelFoodCostBranchSales> BranchSales,
    IReadOnlyList<ChannelFoodCostBrandMargin> BrandMargins,
    IReadOnlyList<ChannelFoodCostSegmentTrend> SegmentTrend,
    IReadOnlyList<ChannelFoodCostBrandFact> BrandFacts);

public sealed class ChannelFoodCostAnalysisService(AppDbContext db, ISepidzChannelSalesService channels)
{
    public const int MaxRangeDays = 93;

    public async Task<(ChannelFoodCostAnalysis? Result, string? Error)> BuildAsync(
        ChannelFoodCostQuery baselineQuery, ChannelFoodCostQuery currentQuery, CancellationToken ct,
        Model2Result? baselineModel2 = null, Model2Result? currentModel2 = null)
    {
        if (baselineQuery.From > baselineQuery.To || currentQuery.From > currentQuery.To)
            return (null, "تاریخ آغاز هر دوره باید پیش از تاریخ پایان یا برابر با آن باشد.");
        if (baselineQuery.To.DayNumber - baselineQuery.From.DayNumber >= MaxRangeDays ||
            currentQuery.To.DayNumber - currentQuery.From.DayNumber >= MaxRangeDays)
            return (null, "هر دوره می‌تواند حداکثر ۹۳ روز باشد.");
        if (baselineQuery.Model != currentQuery.Model)
            return (null, "مدل محاسبه برای هر دو بازه باید یکسان باشد.");

        var report = new ChannelFoodCostService(db, channels);
        var baselineFacts = new List<ChannelFoodCostFact>();
        var currentFacts = new List<ChannelFoodCostFact>();
        var (baselineReport, baselineError) = await report.BuildAsync(baselineQuery, baselineModel2, ct, baselineFacts.Add);
        if (baselineReport is null) return (null, baselineError);
        var (currentReport, currentError) = await report.BuildAsync(currentQuery, currentModel2, ct, currentFacts.Add, includeAllBrandMenuOptions: true);
        if (currentReport is null) return (null, currentError);

        var (baseline, baselineCovered) = Summarize(baselineReport, baselineFacts);
        var (current, currentCovered) = Summarize(currentReport, currentFacts);
        var sameDishChannels = baselineCovered.Select(CohortOf).Intersect(currentCovered.Select(CohortOf)).ToHashSet();
        var baselineComparable = baselineCovered.Where(f => sameDishChannels.Contains(CohortOf(f))).ToLookup(CohortOf);
        var currentComparable = currentCovered.Where(f => sameDishChannels.Contains(CohortOf(f))).ToLookup(CohortOf);
        var traceKeys = baselineComparable.SelectMany(g => g).Concat(currentComparable.SelectMany(g => g))
            .Where(f => f.RunId.HasValue && !f.Incomplete && f.Quantity > 0)
            .Select(f => (RunId: f.RunId!.Value, f.PfaId)).ToHashSet();
        var traces = await ReadTracesAsync(traceKeys, ct);
        var (effects, ingredients, omittedCohorts) = Analyze(baseline, current, baselineComparable, currentComparable, traces, ct);

        var warnings = baselineReport.Warnings.Select(w => "دورهٔ مبنا — " + w)
            .Concat(currentReport.Warnings.Select(w => "دورهٔ جاری — " + w)).ToList();
        if (omittedCohorts > 0)
            warnings.Add("برای بخشی از غذاها و کانال‌های مشترک، جزئیات معتبر مواد اولیه در محاسبات هر دو دوره در دسترس نیست. فقط موارد قابل مقایسه در سهم نورم و نرخ آمده‌اند.");
        if (!effects.AttributionAvailable)
            warnings.Add("در این دو دوره دادهٔ قابل مقایسه برای محاسبهٔ اثر نورم و نرخ وجود ندارد.");

        var options = currentReport.ChannelOptions.Concat(baselineReport.ChannelOptions)
            .DistinctBy(c => c.ChannelKey).Select(c => new ChannelFoodCostChannelOption(c.ChannelKey, c.ChannelLabel)).ToList();
        var branches = currentReport.BranchOptions.Concat(baselineReport.BranchOptions).DistinctBy(b => b.Id).ToList();
        var trend = Trend(currentReport, currentFacts, currentCovered);
        var branchSales = BranchSales(currentReport, currentFacts);
        var brandMargins = BrandMargins(currentReport, currentFacts);
        var segmentTrend = SegmentTrend(currentReport, currentFacts);
        var brandFacts = BrandFacts(currentReport, currentFacts);
        return (new ChannelFoodCostAnalysis(baseline, current, branches, options, trend, effects, ingredients, warnings,
            currentReport.BrandOptions, currentReport.MenuOptions, currentReport.Model, currentReport.EvalDate, branchSales, brandMargins, segmentTrend, brandFacts), null);
    }

    /// <summary>روند روزانهٔ فروش و بهای هر بخش؛ سه سطح شعبه/برند/کانال، شکسته‌شده به کانال
    /// تا نمودار بتواند با فیلتر کانال هم جمع بزند.</summary>
    private static List<ChannelFoodCostSegmentTrend> SegmentTrend(ChannelFoodCostResult report, List<ChannelFoodCostFact> facts)
    {
        var branchTitles = report.BranchOptions.ToDictionary(b => b.Id, b => b.Title);
        var brandTitles = report.BrandOptions.ToDictionary(b => b.Id, b => b.Title);
        var channelLabels = report.ChannelOptions.ToDictionary(c => c.ChannelKey, c => c.ChannelLabel);
        var rows = new List<ChannelFoodCostSegmentTrend>();

        foreach (var scope in new[] { "branch", "brand", "channel" })
        {
            var grouped = facts.GroupBy(f => (
                Key: scope switch
                {
                    "branch" => f.BranchId?.ToString(CultureInfo.InvariantCulture) ?? "none",
                    "brand" => f.BrandId?.ToString(CultureInfo.InvariantCulture) ?? "none",
                    _ => f.ChannelKey
                },
                f.Date,
                Channel: f.ChannelKey));

            foreach (var group in grouped.OrderBy(g => g.Key.Date).ThenBy(g => g.Key.Key, StringComparer.Ordinal)
                         .ThenBy(g => g.Key.Channel, StringComparer.Ordinal))
            {
                var label = scope switch
                {
                    "branch" => group.Key.Key == "none" ? "بدون شعبه"
                        : int.TryParse(group.Key.Key, out var bid) && branchTitles.TryGetValue(bid, out var bt) ? bt : "#" + group.Key.Key,
                    "brand" => group.Key.Key == "none" ? "بدون برند"
                        : int.TryParse(group.Key.Key, out var gid) && brandTitles.TryGetValue(gid, out var gt) ? gt : "#" + group.Key.Key,
                    _ => channelLabels.TryGetValue(group.Key.Key, out var ct) ? ct : group.Key.Key
                };
                rows.Add(new ChannelFoodCostSegmentTrend(
                    group.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), scope, group.Key.Key, label,
                    group.Key.Channel, group.Sum(f => f.Quantity), group.Sum(f => f.NetSales),
                    group.Sum(f => f.Quantity * f.UnitFood), group.Sum(f => f.Quantity * f.UnitPackaging)));
            }
        }
        return rows;
    }

    /// <summary>سطرهای برند/شعبه/کانال/محصول روی فروش پوشش‌دار؛ مبنای جدول برند و دریل‌داون محصول.</summary>
    private static List<ChannelFoodCostBrandFact> BrandFacts(ChannelFoodCostResult report, List<ChannelFoodCostFact> facts)
    {
        var brands = report.BrandOptions.ToDictionary(b => b.Id, b => b.Title);
        var branches = report.BranchOptions.ToDictionary(b => b.Id, b => b.Title);
        return facts.Where(f => f.Covered)
            .GroupBy(f => (f.BrandId, f.BranchId, f.ChannelKey, f.PfaId))
            .Select(g =>
            {
                var first = g.First();
                return new ChannelFoodCostBrandFact(
                    g.Key.BrandId,
                    g.Key.BrandId is int brandId && brands.TryGetValue(brandId, out var brandTitle) ? brandTitle : "بدون برند",
                    g.Key.BranchId,
                    g.Key.BranchId is int branchId && branches.TryGetValue(branchId, out var branchTitle) ? branchTitle : "بدون شعبه",
                    g.Key.ChannelKey, first.ChannelLabel, g.Key.PfaId, first.Title,
                    g.Sum(f => f.NetSales), g.Sum(f => f.Quantity),
                    g.Sum(f => f.Quantity * f.UnitFood), g.Sum(f => f.Quantity * f.UnitPackaging));
            })
            .OrderBy(r => r.BrandTitle, StringComparer.Ordinal)
            .ThenBy(r => r.ProductTitle, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>مارجین PC1 هر برند؛ مارجین = فروش پوشش‌دار − بهای غذا − بهای بسته‌بندی.</summary>
    private static List<ChannelFoodCostBrandMargin> BrandMargins(ChannelFoodCostResult report, List<ChannelFoodCostFact> facts)
    {
        var titles = report.BrandOptions.ToDictionary(b => b.Id, b => b.Title);
        return facts.Where(f => f.Covered).GroupBy(f => f.BrandId)
            .Select(g =>
            {
                var covered = g.Sum(f => f.NetSales);
                var margin = covered - g.Sum(f => f.Quantity * f.UnitFood) - g.Sum(f => f.Quantity * f.UnitPackaging);
                return new ChannelFoodCostBrandMargin(g.Key,
                    g.Key is int id && titles.TryGetValue(id, out var title) ? title : "بدون برند",
                    margin, covered, Percent(margin, covered));
            })
            .Where(row => row.Margin > 0)
            .OrderByDescending(row => row.Margin)
            .ToList();
    }

    /// <summary>فروش هر شعبه در دورهٔ گزارش؛ فروش پوشش‌دار یعنی بخشی که بهای معتبر دارد.</summary>
    private static List<ChannelFoodCostBranchSales> BranchSales(ChannelFoodCostResult report, List<ChannelFoodCostFact> facts)
    {
        var titles = report.BranchOptions.ToDictionary(b => b.Id, b => b.Title);
        return facts.GroupBy(f => f.BranchId)
            .Select(g =>
            {
                var net = g.Sum(f => f.NetSales);
                var covered = g.Where(f => f.Covered).Sum(f => f.NetSales);
                return new ChannelFoodCostBranchSales(g.Key,
                    g.Key is int id && titles.TryGetValue(id, out var title) ? title : "بدون شعبه",
                    net, covered, g.Sum(f => f.Quantity), Percent(covered, net));
            })
            .Where(row => row.NetSales > 0)
            .OrderByDescending(row => row.NetSales)
            .ToList();
    }

    private static (ChannelFoodCostPeriod Period, List<ChannelFoodCostFact> Covered) Summarize(
        ChannelFoodCostResult report, List<ChannelFoodCostFact> facts)
    {
        var lines = report.IncludeNoChannel ? report.Rows.Concat(report.NoChannelRows) : report.Rows;
        var covered = lines.Where(l => l.FoodCostPct.HasValue)
            .Select(l => (l.PfaId, l.NoChannel ? ChannelFoodCostService.NoChannelKey : l.ChannelKey)).ToHashSet();
        var coveredFacts = facts.Where(f => f.Covered && covered.Contains(CohortOf(f))).ToList();
        var coveredQuantities = lines.Where(l => l.FoodCostPct.HasValue).GroupBy(l => l.NoChannel
            ? ChannelFoodCostService.NoChannelKey : l.ChannelKey).ToDictionary(g => g.Key, g => g.Sum(l => l.CoveredQuantity));
        var totals = report.IncludeNoChannel && report.NoChannelTotal is { } noChannel
            ? report.Channels.Append(noChannel) : report.Channels;
        var breakdown = totals.Select(t => new ChannelFoodCostBreakdown(t.ChannelKey, t.ChannelLabel,
            MetricsOf(t, coveredQuantities.GetValueOrDefault(t.ChannelKey)))).ToList();
        var all = report.IncludeNoChannel && report.NoChannelTotal != null
            ? ChannelFoodCostService.TotalOf(lines, [], []) : report.Total;
        return (new ChannelFoodCostPeriod(report.From, report.To, breakdown, MetricsOf(all, coveredQuantities.Values.Sum())), coveredFacts);
    }

    private static ChannelFoodCostMetrics MetricsOf(ChannelFoodCostTotal total, decimal coveredQuantity)
        => new(total.NetSales, total.CoveredNet, total.Quantity, coveredQuantity, total.FoodCost,
            total.PackagingCost, total.FoodCostPctWithPackaging,
            total.FoodCostPctWithPackaging.HasValue ? total.CoveredNet - total.FoodCost - total.PackagingCost : null,
            Percent(total.CoveredNet, total.NetSales));

    private static List<ChannelFoodCostTrend> Trend(ChannelFoodCostResult report, List<ChannelFoodCostFact> facts,
        List<ChannelFoodCostFact> covered)
    {
        static (DateOnly Date, string ChannelKey, string ChannelLabel) Key(ChannelFoodCostFact f)
            => (f.Date, f.ChannelKey, f.ChannelLabel);

        var coveredByDay = covered.ToLookup(Key);
        return facts.Where(f => report.IncludeNoChannel || f.ChannelKey != ChannelFoodCostService.NoChannelKey).GroupBy(Key)
            .OrderBy(g => g.Key.Date).ThenBy(g => g.Key.ChannelKey, StringComparer.Ordinal).Select(g =>
            {
                var priced = coveredByDay[g.Key];
                var net = priced.Sum(f => f.NetSales);
                var food = priced.Sum(f => f.Quantity * f.UnitFood);
                var pack = priced.Sum(f => f.Quantity * f.UnitPackaging);
                return new ChannelFoodCostTrend(g.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    g.Key.ChannelKey, g.Key.ChannelLabel, g.Sum(f => f.NetSales), net, priced.Sum(f => f.Quantity),
                    food, pack, Percent(food + pack, net));
            }).ToList();
    }

    private async Task<Dictionary<(int RunId, int PfaId), ChannelIngredient[]>> ReadTracesAsync(
        HashSet<(int RunId, int PfaId)> keys, CancellationToken ct)
    {
        var traces = new Dictionary<(int, int), ChannelIngredient[]>();
        var products = keys.Select(x => x.PfaId).Distinct().ToArray();
        foreach (var runs in keys.Select(x => x.RunId).Distinct().Chunk(16))
        {
            var items = db.HifoRunItems.AsNoTracking().Where(i => runs.Contains(i.HifoRunId)
                && products.Contains(i.PfaId) && i.DetailJson.Contains("\"channelIngredients\""))
                .Select(i => new { i.HifoRunId, i.PfaId, i.DetailJson });
            await foreach (var item in items.AsAsyncEnumerable().WithCancellation(ct))
            {
                var key = (item.HifoRunId, item.PfaId);
                if (!keys.Contains(key)) continue;
                try
                {
                    using var detail = JsonDocument.Parse(item.DetailJson);
                    if (detail.RootElement.ValueKind == JsonValueKind.Object &&
                        detail.RootElement.TryGetProperty("channelIngredients", out var property) &&
                        property.Deserialize<ChannelIngredient[]>(SnapshotService.DetailJsonOptions) is { } ingredients)
                        traces[key] = ingredients;
                }
                catch (JsonException)
                {
                    // Invalid detail is unavailable for attribution. Financial totals use channel costs.
                }
            }
        }
        return traces;
    }

    private readonly record struct IngredientKey(int ProductId, string Unit);
    private sealed record RecipeItem(ChannelIngredient Ingredient, decimal StandardQuantity, decimal Cost);
    private sealed record Recipe(decimal Quantity, decimal NetSales, Dictionary<IngredientKey, RecipeItem> Items);
    private sealed record IngredientEffect(ChannelIngredient Ingredient, decimal NormCost, decimal RateCost, ChannelFoodCostDishEffect Dish);

    private static (int PfaId, string ChannelKey) CohortOf(ChannelFoodCostFact f) => (f.PfaId, f.ChannelKey);

    private static (ChannelFoodCostEffects, List<ChannelFoodCostIngredient>, int) Analyze(
        ChannelFoodCostPeriod baseline, ChannelFoodCostPeriod current,
        ILookup<(int PfaId, string ChannelKey), ChannelFoodCostFact> baselineFacts,
        ILookup<(int PfaId, string ChannelKey), ChannelFoodCostFact> currentFacts,
        Dictionary<(int RunId, int PfaId), ChannelIngredient[]> traces, CancellationToken ct)
    {
        decimal comparableBaseNet = 0, comparableCurrentNet = 0;
        var comparableDishes = new HashSet<int>();
        var ingredientEffects = new List<IngredientEffect>();
        var omittedCohorts = 0;
        var delta = current.FoodCostPct - baseline.FoodCostPct;
        foreach (var cohort in currentFacts)
        {
            ct.ThrowIfCancellationRequested();
            var baseRecipe = BuildRecipe(baselineFacts[cohort.Key], traces);
            var currentRecipe = BuildRecipe(cohort, traces);
            if (baseRecipe is null || currentRecipe is null || HasInconsistentUnits(baseRecipe, currentRecipe))
            {
                omittedCohorts++;
                continue;
            }
            comparableBaseNet += baseRecipe.NetSales;
            comparableCurrentNet += currentRecipe.NetSales;
            comparableDishes.Add(cohort.Key.PfaId);
            var dish = cohort.First();
            foreach (var key in baseRecipe.Items.Keys.Union(currentRecipe.Items.Keys))
            {
                var previous = baseRecipe.Items.GetValueOrDefault(key);
                var latest = currentRecipe.Items.GetValueOrDefault(key);
                var baseNorm = NormOf(previous, baseRecipe.Quantity);
                var currentNorm = NormOf(latest, currentRecipe.Quantity);
                var baseRate = RateOf(previous) ?? RateOf(latest) ?? 0;
                var currentRate = RateOf(latest) ?? baseRate;
                var normCost = (currentNorm - baseNorm) * baseRate * currentRecipe.Quantity;
                var rateCost = (currentRate - baseRate) * currentNorm * currentRecipe.Quantity;
                if (normCost == 0 && rateCost == 0) continue;
                var ingredient = (latest ?? previous!).Ingredient with
                {
                    Packaging = previous?.Ingredient.Packaging != false && latest?.Ingredient.Packaging != false
                };
                ingredientEffects.Add(new IngredientEffect(ingredient, normCost, rateCost,
                    new ChannelFoodCostDishEffect(dish.PfaId, dish.Title, dish.ChannelKey, dish.ChannelLabel,
                        baseNorm, currentNorm, baseRate, currentRate, Percent(normCost, current.CoveredNet) ?? 0,
                        Percent(rateCost, current.CoveredNet) ?? 0)));
            }
        }
        var available = delta.HasValue && comparableDishes.Count > 0;
        var ingredients = available ? ingredientEffects.GroupBy(e => new IngredientKey(e.Ingredient.ProductId, e.Ingredient.Unit)).Select(g =>
        {
            var source = g.First().Ingredient;
            var normCost = g.Sum(e => e.NormCost);
            var rateCost = g.Sum(e => e.RateCost);
            return new ChannelFoodCostIngredient(source.ProductId, source.Code, source.Title, source.Unit, g.All(e => e.Ingredient.Packaging),
                Percent(normCost, current.CoveredNet) ?? 0, Percent(rateCost, current.CoveredNet) ?? 0, normCost, rateCost,
                g.Select(e => e.Dish).OrderByDescending(d => Math.Abs(d.NormPct)).ThenByDescending(d => Math.Abs(d.RatePct)).ToList());
        }).OrderByDescending(e => Math.Abs(e.NormPct)).ThenByDescending(e => Math.Abs(e.RatePct)).ToList() : [];
        var norm = available ? Percent(ingredients.Sum(e => e.NormCost), current.CoveredNet) : null;
        var rate = available ? Percent(ingredients.Sum(e => e.RateCost), current.CoveredNet) : null;
        return (new ChannelFoodCostEffects(delta, norm, rate, available ? delta - norm - rate : null, comparableCurrentNet, comparableBaseNet,
            Percent(comparableCurrentNet, current.CoveredNet), Percent(comparableBaseNet, baseline.CoveredNet), comparableDishes.Count,
            available), ingredients, omittedCohorts);
    }

    private static bool HasInconsistentUnits(Recipe baseline, Recipe current)
        => baseline.Items.Keys.Union(current.Items.Keys).GroupBy(k => k.ProductId).Any(g => g.Count() != 1);

    // Normalization can leave decimal division noise when the same fractional recipe has different sales quantities.
    private static decimal NormOf(RecipeItem? item, decimal quantity)
        => Math.Round((item?.StandardQuantity ?? 0) / quantity, 12);

    private static decimal? RateOf(RecipeItem? item)
        => item is { StandardQuantity: > 0 } ? Math.Round(item.Cost / item.StandardQuantity, 12) : null;

    private static Recipe? BuildRecipe(IEnumerable<ChannelFoodCostFact> facts,
        Dictionary<(int RunId, int PfaId), ChannelIngredient[]> traces)
    {
        var items = new Dictionary<IngredientKey, RecipeItem>();
        decimal quantity = 0, net = 0;
        foreach (var fact in facts)
        {
            if (fact.Quantity == 0 && fact.NetSales == 0) continue;
            if (fact.Quantity <= 0 || fact.Incomplete) return null;
            var trace = fact.Ingredients;
            if (trace == null && fact.RunId is int run) trace = traces.GetValueOrDefault((run, fact.PfaId));
            if (trace == null) return null;
            var applicable = trace.Where(i => i.Mask == 0 || (i.Mask & fact.ChannelMask) != 0).ToList();
            if (applicable.Any(i => i.ProductId <= 0 || i.Norm < 0 || i.Rate < 0 || string.IsNullOrWhiteSpace(i.Unit))) return null;
            var food = applicable.Where(i => !i.Packaging).Sum(i => i.Norm * i.Rate);
            var pack = applicable.Where(i => i.Packaging).Sum(i => i.Norm * i.Rate);
            if (Math.Abs(food - fact.UnitFood) > 0.01m || Math.Abs(pack - fact.UnitPackaging) > 0.01m) return null;
            quantity += fact.Quantity;
            net += fact.NetSales;
            foreach (var ingredient in applicable)
            {
                var key = new IngredientKey(ingredient.ProductId, ingredient.Unit);
                var previous = items.GetValueOrDefault(key);
                var standard = ingredient.Norm * fact.Quantity;
                var classified = ingredient with { Packaging = ingredient.Packaging && previous?.Ingredient.Packaging != false };
                items[key] = new RecipeItem(classified, (previous?.StandardQuantity ?? 0) + standard,
                    (previous?.Cost ?? 0) + standard * ingredient.Rate);
            }
        }
        return quantity > 0 && net > 0 ? new Recipe(quantity, net, items) : null;
    }

    private static decimal? Percent(decimal value, decimal basis) => basis > 0 ? value / basis * 100m : null;
}
