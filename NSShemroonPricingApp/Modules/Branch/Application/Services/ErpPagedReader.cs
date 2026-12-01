using System.Globalization;
using System.Text.Json;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// خواندن کامل یک فهرست صفحه‌بندی‌شده‌ی ERP (فقط GET) تا آخرین صفحه.
    /// قاعده‌ی توقف همان BranchInventoryReader / ErpReader قیمت‌گذاری:
    /// صفحه‌ی خالی؛ رسیدن به totalItems؛ بدون totalItems صفحه‌ی ناقص (کمتر از PageSize)؛
    /// آرایه‌ی خام (بدون پوسته‌ی صفحه = صفحه‌بندی نشده)؛ صفحه‌ای که هیچ کلید تازه‌ای ندارد
    /// (ERP که PageNo را نادیده بگیرد)؛ و سقف MaxPages صفحه.
    /// ردیف بی‌کلید (keyOf = null) همیشه تازه حساب می‌شود و حذف تکراری نمی‌شود؛ Result.KeylessRows/KeylessWarning آن را گزارش می‌کند.
    /// ردیفی که کلیدش در صفحه‌ی قبلی دیده شده کنار گذاشته می‌شود (هم‌پوشانی صفحه‌ها)؛ تکرار درون یک صفحه
    /// دست نمی‌خورد تا خروجی صفحه‌ی اول عیناً همان رفتار قبلی باشد.
    /// هیچ مسیر نوشتنی ERP اینجا صدا زده نمی‌شود.
    /// </summary>
    public static class ErpPagedReader
    {
        public const int DefaultPageSize = 500;
        public const int MaxPages = 200;

        /// <summary>هشدار فارسی برای نمایش/خروجی وقتی فهرست ERP کامل خوانده نشد.</summary>
        public const string IncompleteWarning = "فهرست کامل از ERP خوانده نشد؛ نتیجه ممکن است ناقص باشد.";

        public sealed class Options
        {
            public int PageSize { get; init; } = DefaultPageSize;

            /// <summary>سقف صفحه‌ها (پیش‌فرض MaxPages)؛ فقط برای کمتر کردن سقف، نه بیشتر.</summary>
            public int MaxPages { get; init; } = ErpPagedReader.MaxPages;

            /// <summary>
            /// true: پاسخ succeeded=false خطای ErpRequestFailedException می‌دهد.
            /// false: مثل کد قدیمی خواندن متوقف می‌شود و ردیف‌های تا اینجا برمی‌گردند، با Result.Complete=false.
            /// (پاسخی که JSON نباشد در هر دو حالت JsonException می‌دهد.)
            /// </summary>
            public bool ThrowOnFailure { get; init; } = true;

            /// <summary>اختیاری: اگر ردیفی از یک صفحه این شرط را داشت، صفحه‌ی بعد خوانده نمی‌شود (جست‌وجوی تطابق).</summary>
            public Func<JsonElement, bool>? StopWhen { get; init; }
        }

        public sealed class Result
        {
            /// <summary>ردیف‌های همه‌ی صفحه‌ها (Clone‌شده، مستقل از JsonDocument).</summary>
            public List<JsonElement> Rows { get; } = new();

            /// <summary>تعداد درخواست‌های GET که زده شد.</summary>
            public int Pages { get; set; }

            /// <summary>
            /// true: فهرست با یکی از توقف‌های عادی تمام شد (رسیدن به totalItems، صفحه‌ی خالی، صفحه‌ی ناقص،
            /// آرایه‌ی خام، صفحه‌ی تکراری، StopWhen).
            /// false: خواندن وسط کار قطع شد (succeeded=false، پاسخ بدشکل، یا رسیدن به سقف صفحه‌ها)؛
            /// Rows فقط بخشی از فهرست است و نویسنده‌ها نباید آن را کامل فرض کنند.
            /// </summary>
            public bool Complete { get; set; } = true;

            /// <summary>دلیل ناقص بودن (فارسی، برای لاگ)؛ وقتی Complete=true مقدار null است.</summary>
            public string? IncompleteReason { get; set; }

            /// <summary>
            /// تعداد ردیف‌هایی که keyOf برایشان null داد (مثلاً ERP شکل پاسخ را عوض کرده و فیلد کلید نیست).
            /// این ردیف‌ها همیشه «تازه» حساب می‌شوند و حذف تکراری نمی‌شوند، چون کلیدی برای مقایسه ندارند.
            /// </summary>
            public int KeylessRows { get; set; }

            /// <summary>هشدار فارسی (برای لاگ فراخواننده) از اولین باری که ردیف بی‌کلید دیده شد؛ در غیر این صورت null.</summary>
            public string? KeylessWarning { get; set; }

            internal void MarkIncomplete(string reason)
            {
                Complete = false;
                IncompleteReason = reason;
            }
        }

        /// <summary>کلید ردیف از یک فیلد عددی/رشته‌ای (برای تشخیص صفحه‌ی تکراری). null = ردیف بی‌کلید.</summary>
        public static Func<JsonElement, string?> KeyOf(string propertyName) => el =>
            el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(propertyName, out var p) &&
            (p.ValueKind == JsonValueKind.Number || p.ValueKind == JsonValueKind.String)
                ? p.GetRawText()
                : null;

        /// <param name="basePath">مسیر بدون PageNo/PageSize (می‌تواند query string داشته باشد).</param>
        /// <param name="keyOf">کلید یکتای ردیف (مثلاً id)؛ برای تشخیص صفحه‌ی تکراری.</param>
        public static async Task<Result> ReadAllAsync(
            IErpClient erpClient, string basePath, Func<JsonElement, string?> keyOf, Options? options = null)
        {
            options ??= new Options();
            var pageSize = options.PageSize > 0 ? options.PageSize : DefaultPageSize;
            var result = new Result();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var rowsRead = 0;
            var maxPages = options.MaxPages > 0 ? Math.Min(options.MaxPages, MaxPages) : MaxPages;
            var sep = basePath.Contains('?') ? "&" : "?";
            var finished = false; // یکی از توقف‌های عادی رخ داد

            for (var page = 1; page <= maxPages; page++)
            {
                var path = basePath + sep
                    + "PageNo=" + page.ToString(CultureInfo.InvariantCulture)
                    + "&PageSize=" + pageSize.ToString(CultureInfo.InvariantCulture);
                var json = await erpClient.GetAsync(path);
                result.Pages++;

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("succeeded", out var ok) && ok.ValueKind == JsonValueKind.False)
                {
                    var msg = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object &&
                              err.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                        ? m.GetString() : null;
                    if (!options.ThrowOnFailure)
                    {
                        // مثل کد قدیمی خطا نمی‌دهد، ولی فهرست ناقص علامت می‌خورد
                        result.MarkIncomplete("ERP صفحه‌ی " + page.ToString(CultureInfo.InvariantCulture) + " را رد کرد"
                                              + (msg != null ? ": " + msg : "."));
                        break;
                    }
                    throw new ErpRequestFailedException(msg ?? "ERP خواندن فهرست را رد کرد.");
                }

                JsonElement itemsEl;
                int? total = null;
                var rawArray = false;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    itemsEl = root;
                    rawArray = true;
                }
                else if (root.ValueKind == JsonValueKind.Object &&
                         root.TryGetProperty("result", out var resultEl))
                {
                    if (resultEl.ValueKind == JsonValueKind.Array)
                    {
                        itemsEl = resultEl;
                        rawArray = true;
                    }
                    else if (resultEl.ValueKind == JsonValueKind.Object &&
                             resultEl.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        itemsEl = arr;
                        if (resultEl.TryGetProperty("totalItems", out var t) && t.ValueKind == JsonValueKind.Number &&
                            t.TryGetInt32(out var totalValue))
                            total = totalValue;
                    }
                    else
                    {
                        result.MarkIncomplete(MalformedReason(page));
                        break;
                    }
                }
                else
                {
                    result.MarkIncomplete(MalformedReason(page));
                    break;
                }

                var count = 0;
                var fresh = 0;
                var stop = false;
                var pageKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var el in itemsEl.EnumerateArray())
                {
                    count++;
                    var key = keyOf(el);
                    if (key != null)
                    {
                        if (seen.Contains(key)) continue; // در صفحه‌ی قبلی آمده بود
                        if (pageKeys.Add(key)) fresh++;
                    }
                    else
                    {
                        // ردیف بی‌کلید: کلیدی برای مقایسه نیست، پس تازه حساب می‌شود و کنار گذاشته نمی‌شود
                        // (وگرنه صفحه‌ای که فیلد کلید ندارد «تکراری» فرض می‌شد و خواندن بی‌صدا بعد از صفحه‌ی ۱ تمام می‌شد)
                        fresh++;
                        result.KeylessRows++;
                        result.KeylessWarning ??= "ردیف بدون فیلد کلید از ERP در صفحه‌ی "
                            + page.ToString(CultureInfo.InvariantCulture)
                            + " دیده شد (شکل پاسخ ERP عوض شده؟)؛ تشخیص صفحه‌ی تکراری برای این ردیف‌ها ممکن نیست.";
                    }
                    result.Rows.Add(el.Clone());
                    if (options.StopWhen != null && options.StopWhen(el)) stop = true;
                }
                seen.UnionWith(pageKeys);
                rowsRead += count;

                if (stop) { finished = true; break; }
                if (count == 0 || rawArray) { finished = true; break; }
                if (fresh == 0) { finished = true; break; } // ERP همان صفحه را دوباره داد (همه‌ی ردیف‌ها کلیددار و دیده‌شده، بی ردیف بی‌کلید)
                if (total.HasValue && total.Value > 0 ? rowsRead >= total.Value : count < pageSize) { finished = true; break; }
            }

            // حلقه بدون توقف عادی و بدون خطا تمام شد = سقف صفحه‌ها پر شد؛ ادامه‌ی فهرست خوانده نشد
            if (!finished && result.Complete)
                result.MarkIncomplete("سقف " + maxPages.ToString(CultureInfo.InvariantCulture) + " صفحه پر شد و ادامه‌ی فهرست خوانده نشد.");

            return result;
        }

        private static string MalformedReason(int page)
            => "پاسخ صفحه‌ی " + page.ToString(CultureInfo.InvariantCulture) + " ERP ساختار فهرست نداشت.";
    }
}

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// فهرست صفحه‌بندی‌شده‌ی ERP کامل خوانده نشد (ErpPagedReader.Result.Complete=false) و فراخواننده
    /// قرار است از آن چیزی ذخیره کند؛ ذخیره باید کنار گذاشته شود، نه این‌که فهرست ناقص کامل فرض شود.
    /// </summary>
    public class ErpIncompleteListException : Exception
    {
        public ErpIncompleteListException(string message) : base(message) { }
    }
}

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// پیدا کردن شناسه‌ی PFA با عنوان دقیق از GET product-feature-applicabilities?Title=... (جست‌وجوی «شامل» در ERP).
    /// همه‌ی صفحه‌ها تا اولین تطابق دقیق خوانده می‌شوند (قبلاً فقط صفحه‌ی پیش‌فرض ERP، پس عنوان کوتاه/رایج
    /// که تطابق دقیقش در صفحه‌های بعد بود «پیدا نشد» می‌شد). هر خطا = null، مثل قبل.
    /// </summary>
    internal static class PfaTitleResolver
    {
        public static async Task<int?> ResolveByExactTitleAsync(IErpClient erpClient, string title)
        {
            try
            {
                var normalizedTarget = title.Trim();
                var encodedTitle = Uri.EscapeDataString(normalizedTarget);

                bool IsMatch(JsonElement item) =>
                    item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String &&
                    string.Equals((t.GetString() ?? "").Trim(), normalizedTarget, StringComparison.Ordinal) &&
                    item.TryGetProperty("id", out _);

                var rows = (await ErpPagedReader.ReadAllAsync(
                    erpClient,
                    "product-feature-applicabilities?Title=" + encodedTitle,
                    ErpPagedReader.KeyOf("id"),
                    new ErpPagedReader.Options { ThrowOnFailure = false, StopWhen = IsMatch })).Rows;

                foreach (var item in rows)
                {
                    if (!item.TryGetProperty("title", out var titleProp)) continue;

                    var itemTitle = (titleProp.GetString() ?? "").Trim();

                    if (string.Equals(itemTitle, normalizedTarget, StringComparison.Ordinal))
                    {
                        if (item.TryGetProperty("id", out var idProp))
                        {
                            return idProp.GetInt32();
                        }
                    }
                }

                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
