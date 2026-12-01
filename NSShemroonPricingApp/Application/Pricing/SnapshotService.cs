using System.Text.Json;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Application.Pricing
{
    public class SnapshotMeta
    {
        public string Source { get; set; } = SnapshotSources.Manual;
        public string CreatedBy { get; set; } = string.Empty;
        public int? FacilityId { get; set; }
        public string FacilityTitle { get; set; } = string.Empty;
        public string MultiVariantRule { get; set; } = string.Empty;
    }

    public interface ISnapshotService
    {
        Task<bool> ExistsAsync(DateOnly date, CancellationToken ct = default);

        /// <summary>
        /// snapshot روز را ذخیره می‌کند؛ اگر برای همان روز وجود داشت، در یک تراکنش جایگزین می‌شود
        /// (تأیید کاربر قبل از صدا زدن این متد گرفته شده است).
        /// </summary>
        Task<PriceSnapshot> SaveAsync(PricingRunResult result, SnapshotMeta meta, CancellationToken ct = default);
    }

    public class SnapshotService : ISnapshotService
    {
        // حروف فارسی به‌صورت خام (نه escape) ذخیره می‌شوند: حجم کمتر و خواناتر در دیتابیس
        internal static readonly JsonSerializerOptions DetailJsonOptions = new(JsonSerializerDefaults.Web)
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private readonly AppDbContext _db;

        public SnapshotService(AppDbContext db)
        {
            _db = db;
        }

        public Task<bool> ExistsAsync(DateOnly date, CancellationToken ct = default)
            => _db.PriceSnapshots.AnyAsync(s => s.PriceDate == date, ct);

        public async Task<PriceSnapshot> SaveAsync(PricingRunResult result, SnapshotMeta meta, CancellationToken ct = default)
        {
            var snapshot = new PriceSnapshot
            {
                PriceDate = result.Date,
                PeriodId = result.Period?.Id,
                PeriodTitle = result.Period?.Title ?? string.Empty,
                FacilityId = meta.FacilityId,
                FacilityTitle = meta.FacilityTitle,
                MultiVariantRule = meta.MultiVariantRule,
                Source = meta.Source,
                CreatedBy = meta.CreatedBy,
                CreatedAt = DateTime.UtcNow,
                Items = result.Rows.Select(r => new PriceSnapshotItem
                {
                    PfaId = r.PfaId,
                    ProductId = r.ProductId,
                    Code = Trim(r.Code, 100),
                    Title = Trim(r.Title, 300),
                    Kind = r.Kind,
                    Unit = Trim(r.Unit, 100),
                    LastPrice = Round(r.LastPrice),
                    AvgPrice = Round(r.AvgPrice),
                    Waste = r.Waste,
                    Overhead = r.Overhead,
                    Labor = r.Labor,
                    IncompleteLast = r.IncompleteLast,
                    IncompleteAvg = r.IncompleteAvg,
                    Warnings = string.Join("\n", r.Warnings),
                    DetailJson = JsonSerializer.Serialize(r.Detail, DetailJsonOptions)
                }).ToList()
            };

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var existing = await _db.PriceSnapshots
                .Include(s => s.Items)
                .Where(s => s.PriceDate == result.Date)
                .ToListAsync(ct);
            if (existing.Count > 0)
            {
                _db.PriceSnapshots.RemoveRange(existing);
                await _db.SaveChangesAsync(ct);
            }

            _db.PriceSnapshots.Add(snapshot);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return snapshot;
        }

        /// <summary>قیمت‌های ذخیره‌شده مثل نمونه‌ی اولیه به عدد صحیح (ریال) گرد می‌شوند.</summary>
        private static decimal? Round(decimal? v) => v.HasValue ? Math.Round(v.Value, 0, MidpointRounding.AwayFromZero) : null;

        private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
