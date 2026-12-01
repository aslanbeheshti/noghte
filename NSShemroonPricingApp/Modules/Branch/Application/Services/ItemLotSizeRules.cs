using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Infrastructure.Persistence;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// قاعده‌ی «لات سایز» سفارش شعبه (۲۰۲۶-۱۱-۰۹): مقدار هر ردیف (بعد از گرد کردن ۳ رقمی) باید مضرب لات کالا باشد،
    /// به‌طور دقیق در هزارم (round(qty×1000) بخش‌پذیر بر round(lot×1000)). کالای بدون لات = بدون محدودیت. فقط دیتابیس (بدون ERP).
    /// </summary>
    public static class ItemLotSizeRules
    {
        /// <summary>سقف decimal(18,3)</summary>
        public const decimal MaxLotSize = 999_999_999_999_999m;

        public const string InvalidLotMessage = "لات سایز باید عدد مثبت باشد.";
        public const string TooLargeLotMessage = "لات سایز بیش از حد بزرگ است.";
        public const string NotMultipleCode = "not_lot_multiple";
        public const string NotMultipleMessagePrefix = "مقدار سفارش این کالاها باید مضرب لات سایز باشد: ";

        /// <summary>مقدار به هزارم (decimal(18,3))؛ مقایسه‌ی دقیق بدون تلورانس نسبی.</summary>
        private static decimal Milli(decimal v) => Math.Round(v * 1000m, 0, MidpointRounding.AwayFromZero);

        /// <summary>مضرب دقیق در دقت ۳ رقمی: round(qty×1000) mod round(lot×1000) == 0 (لات ۵۰۰۰ مقدار ۵۰۰۲ را نمی‌پذیرد).</summary>
        public static bool IsMultiple(decimal qty, decimal lot)
        {
            var l = Milli(lot);
            if (l <= 0) return true;
            return Milli(qty) % l == 0;
        }

        /// <summary>نزدیک‌ترین مضرب بزرگ‌تر یا مساوی (۷ با لات ۵ = ۱۰): ceil(qtyMilli/lotMilli) × lotMilli / 1000.</summary>
        public static decimal RoundUp(decimal qty, decimal lot)
        {
            var l = Milli(lot);
            if (l <= 0 || qty <= 0) return qty;
            var q = Milli(qty);
            if (q % l == 0) return q / 1000m;
            return Math.Ceiling(q / l) * l / 1000m;
        }

        /// <summary>اعتبار و نرمال‌سازی لات ورودی: &gt; ۰ و بعد از گرد ۳ رقمی هم &gt; ۰؛ وگرنه پیام خطا.</summary>
        public static bool TryNormalize(decimal? value, out decimal lot, out string? error)
        {
            lot = 0;
            error = null;
            if (value == null || value.Value <= 0) { error = InvalidLotMessage; return false; }
            if (value.Value > MaxLotSize) { error = TooLargeLotMessage; return false; }
            lot = Math.Round(value.Value, 3, MidpointRounding.AwayFromZero);
            if (lot <= 0) { error = InvalidLotMessage; return false; }
            return true;
        }

        public static async Task<Dictionary<int, decimal>> LoadAsync(BranchDbContext db, IEnumerable<int> itemIds)
        {
            var ids = itemIds.Distinct().ToList();
            if (ids.Count == 0) return new Dictionary<int, decimal>();
            return await db.ItemLotSizes.AsNoTracking()
                .Where(l => ids.Contains(l.ItemId))
                .ToDictionaryAsync(l => l.ItemId, l => l.LotSize);
        }

        /// <summary>ردیف‌های مقدار &gt; ۰ که مضرب لات کالایشان نیستند.</summary>
        public static List<LotViolationDto> FindViolations(IEnumerable<(int ItemId, string ItemName, decimal Qty)> lines, IReadOnlyDictionary<int, decimal> lots)
        {
            var result = new List<LotViolationDto>();
            foreach (var (itemId, name, qty) in lines)
            {
                if (qty <= 0 || !lots.TryGetValue(itemId, out var lot) || lot <= 0) continue;
                if (IsMultiple(qty, lot)) continue;
                result.Add(new LotViolationDto { ItemId = itemId, ItemName = name, Qty = qty, LotSize = lot, SuggestedQty = RoundUp(qty, lot) });
            }
            return result;
        }

        public static string ViolationMessage(IEnumerable<LotViolationDto> violations)
            => NotMultipleMessagePrefix + string.Join("، ", violations.Select(v =>
                (string.IsNullOrWhiteSpace(v.ItemName) ? v.ItemId.ToString(CultureInfo.InvariantCulture) : v.ItemName)
                + " (لات " + Num(v.LotSize) + "، مقدار " + Num(v.Qty) + ")")) + ".";

        public static string Num(decimal d) => d.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
