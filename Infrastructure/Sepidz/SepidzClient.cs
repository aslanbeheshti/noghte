using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Sepidz;

namespace NSShemroonPricingApp.Infrastructure.Sepidz
{
    /// <summary>
    /// کلاینت فقط‌خواندنی وب‌اپ سپیدز (Angular؛ قرارداد از bundle عمومی main.js استخراج شده، ۲۰۲۶-۱۰-۱۴):
    /// <list type="bullet">
    /// <item>ورود: GET api/Authorization/GetUserList (شناسه‌ی کاربر از روی نام کاربری، همان فهرست فرم ورود) و
    /// POST api/Authorization/Login?ComputerName=… با بدنه‌ی فرم ورود { Password, Id, RememberMe, BranchId, PhoneNumber, UserName, AlReadyExistChecked }.
    /// پاسخ موفق خود توکن JWT است (یا {token}). پاسخ { Status: 0 } = «کاربر در جای دیگری وارد است» → یک‌بار با AlReadyExistChecked=true.</item>
    /// <item>بقیه‌ی درخواست‌ها با Authorization: Bearer؛ روی ۴۰۱ یک‌بار ورود دوباره.</item>
    /// <item>سال مالی: GET api/FiscalYear/CurrentFiscalYear/ (و اگر روز در سال دیگری بود، فهرست GET api/FiscalYear/FiscalYear).</item>
    /// <item>فروش: POST api/SaleReview/BranchSaleComparison با آرایه‌ی فیلتر grid (Type/Filed/Value/Operator/Skip/Take)؛
    /// پاسخ { Data, TotalPage } که TotalPage = تعداد کل ردیف‌ها (total گرید Kendo) است.</item>
    /// <item>فروش کالا: POST api/SaleReview/ItemSalesSummaryList با همان فیلترها + BranchIds و IncludeCancelled=false
    /// (و فراداده‌ی ستون‌ها GET api/SaleReview/GetItemSaleSummaryModelInfo).</item>
    /// <item>«مرور فروش» (فروش کالا به تفکیک کانال، ۲۰۲۶-۱۱-۱۷): POST api/SaleReview/InvoiceSalesSummaryList (فاکتور + SaleMethodTitle) و
    /// POST api/SaleReview/InvoiceItemSalesSummaryList (ردیف کالای فاکتور + InvoiceCode)، با همان بدنه‌ی فروش کالا.</item>
    /// <item>خروج: POST api/Authorization/Logout?ComputerName=….</item>
    /// </list>
    /// هر مسیری بیرون از <see cref="AllowedEndpoints"/> (یا با متد دیگر) پیش از ارسال رد می‌شود. پیام خطاها آدرس سرور را ندارند.
    /// </summary>
    public sealed class SepidzClient : ISepidzClient
    {
        public const string HttpClientName = "Sepidz";

        /// <summary>
        /// شناسه‌ی کلاینت (ComputerName). سپیدز آن را به شکل SEPIDZ_{LockNumber}_{deviceId}_{tabId} می‌سازد؛
        /// برای اپ یک مقدار ثابت و قابل‌تشخیص.
        /// </summary>
        public const string ClientKey = "SEPIDZ__nsshemroon_report";

        public const int PageSize = 100;
        public const int MaxPages = 50;

        public const string PathUserList = "api/Authorization/GetUserList";
        public const string PathLogin = "api/Authorization/Login";
        public const string PathLogout = "api/Authorization/Logout";
        public const string PathBranches = "api/Branch/ReadBranchLookUp";
        public const string PathCurrentFiscalYear = "api/FiscalYear/CurrentFiscalYear/";
        public const string PathFiscalYears = "api/FiscalYear/FiscalYear";
        public const string PathBranchSales = "api/SaleReview/BranchSaleComparison";
        /// <summary>«خلاصه فروش به تفکیک کالا» (گرید Kendo، همان FillFilters صفحه‌ی «بررسی فروش»)</summary>
        public const string PathItemSales = "api/SaleReview/ItemSalesSummaryList";
        /// <summary>فراداده‌ی ستون‌های «خلاصه فروش به تفکیک کالا» (فقط خواندن)</summary>
        public const string PathItemSalesModelInfo = "api/SaleReview/GetItemSaleSummaryModelInfo";
        /// <summary>«مرور فروش» — سطح فاکتور (روش فروش هر فاکتور: SaleMethodTitle). گزارش فقط‌خواندنی (POST گرید).</summary>
        public const string PathInvoiceSales = "api/SaleReview/InvoiceSalesSummaryList";
        /// <summary>«مرور فروش» — سطح ردیف کالای فاکتور (ItemNumber، InvoiceCode، Quantity، …). گزارش فقط‌خواندنی (POST گرید).</summary>
        public const string PathInvoiceItemSales = "api/SaleReview/InvoiceItemSalesSummaryList";
        /// <summary>سقف صفحه‌های ردیف‌های فاکتور (هر صفحه ۱۰۰ ردیف) برای یک شعبه در یک روز</summary>
        public const int MaxInvoicePages = 200;

        /// <summary>تنها فراخوانی‌های مجاز (مسیر → متد). هیچ نوشتنی در سپیدز.</summary>
        public static readonly IReadOnlyDictionary<string, HttpMethod> AllowedEndpoints = new Dictionary<string, HttpMethod>(StringComparer.Ordinal)
        {
            [PathUserList] = HttpMethod.Get,
            [PathLogin] = HttpMethod.Post,
            [PathLogout] = HttpMethod.Post,
            [PathBranches] = HttpMethod.Get,
            [PathCurrentFiscalYear] = HttpMethod.Get,
            [PathFiscalYears] = HttpMethod.Get,
            [PathBranchSales] = HttpMethod.Post,
            [PathItemSales] = HttpMethod.Post,
            [PathItemSalesModelInfo] = HttpMethod.Get,
            [PathInvoiceSales] = HttpMethod.Post,
            [PathInvoiceItemSales] = HttpMethod.Post
        };

        private static readonly PersianCalendar Persian = new();

        private readonly HttpClient _http;
        private readonly SepidzConnection _conn;
        private string? _token;
        private readonly List<FiscalYear> _fiscalYears = new();
        private bool _currentFyLoaded, _fyListLoaded;

        public SepidzClient(HttpClient http, SepidzConnection connection)
        {
            if (!Uri.TryCreate((connection.BaseUrl ?? "").Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri) ||
                (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
                throw new SepidzException("آدرس سپیدز معتبر نیست.");
            _http = http;
            _conn = connection;
            _http.BaseAddress = baseUri;
        }

        /// <summary>توکن فعلی گرفته شده است (برای تست)</summary>
        public bool IsLoggedIn => _token != null;

        // ---------------- ورود / خروج ----------------

        public async Task LoginAsync(CancellationToken ct = default)
        {
            if (_token != null) return;

            var (st, body) = await SendAsync(HttpMethod.Get, PathUserList, null, null, false, ct);
            if (!IsOk(st)) throw new SepidzException("فهرست کاربران سپیدز خوانده نشد (کد " + st + ").", st);

            JsonElement user = default;
            var found = false;
            using (var doc = ParseJson(body))
            {
                foreach (var u in Items(doc.RootElement))
                {
                    if (string.Equals(Str(u, "UserName")?.Trim(), _conn.Username.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        user = u.Clone();
                        found = true;
                        break;
                    }
                }
            }
            if (!found) throw new SepidzException("کاربر «" + _conn.Username + "» در سپیدز پیدا نشد.");
            if (user.TryGetProperty("IsEnabled", out var en) && en.ValueKind == JsonValueKind.False)
                throw new SepidzException("کاربر «" + _conn.Username + "» در سپیدز غیرفعال است.");
            if (user.TryGetProperty("Branches", out var brs) && brs.ValueKind == JsonValueKind.Array && brs.GetArrayLength() > 0 &&
                !brs.EnumerateArray().Any(b => Int(b, "BranchId") == _conn.LoginBranchId && !(b.TryGetProperty("IsActive", out var a) && a.ValueKind == JsonValueKind.False)))
                throw new SepidzException("کاربر «" + _conn.Username + "» در سپیدز به شعبه‌ی ورود #" + _conn.LoginBranchId + " دسترسی ندارد.");
            if (!user.TryGetProperty("Id", out var id)) throw new SepidzException("پاسخ فهرست کاربران سپیدز شناسه‌ی کاربر ندارد.");
            var userName = Str(user, "UserName") ?? _conn.Username;

            foreach (var alreadyExistChecked in new[] { false, true })
            {
                var payload = new Dictionary<string, object?>
                {
                    ["Password"] = _conn.Password,
                    ["Id"] = id,
                    ["RememberMe"] = false,
                    ["BranchId"] = _conn.LoginBranchId,
                    ["PhoneNumber"] = null,
                    ["UserName"] = userName,
                    ["AlReadyExistChecked"] = alreadyExistChecked
                };
                var (ls, lb) = await SendAsync(HttpMethod.Post, PathLogin, "ComputerName=" + Uri.EscapeDataString(ClientKey),
                    JsonSerializer.Serialize(payload), false, ct);
                if (!IsOk(ls)) throw new SepidzException(LoginError(ls, lb), ls);

                var token = ParseLoginToken(lb, out var alreadyExist);
                if (token != null) { _token = token; return; }
                if (alreadyExist && !alreadyExistChecked) continue; // کاربر جای دیگری وارد است: کاربر اختصاصی است → جایگزین
                throw new SepidzException(alreadyExist
                    ? "ورود به سپیدز ناموفق بود: کاربر گزارش در جای دیگری وارد است."
                    : "پاسخ ورود سپیدز توکن نداشت.");
            }
        }

        public async Task LogoutAsync(CancellationToken ct = default)
        {
            if (_token == null) return;
            try
            {
                await SendAsync(HttpMethod.Post, PathLogout, "ComputerName=" + Uri.EscapeDataString(ClientKey), "null", true, ct);
            }
            catch (Exception ex) when (ex is SepidzException or OperationCanceledException) { /* خروج best-effort است */ }
            finally { _token = null; }
        }

        public async ValueTask DisposeAsync()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await LogoutAsync(cts.Token);
        }

        /// <summary>
        /// توکن از پاسخ ورود: رشته‌ی JSON، متن خام JWT یا شیء با token. { Status: 0 } بدون توکن = «کاربر در جای دیگری وارد است».
        /// </summary>
        public static string? ParseLoginToken(string body, out bool alreadyExist)
        {
            alreadyExist = false;
            var s = (body ?? "").Trim();
            if (s.Length == 0) return null;
            if (s[0] == '"')
            {
                try { var t = JsonSerializer.Deserialize<string>(s); return string.IsNullOrWhiteSpace(t) ? null : t.Trim(); }
                catch (JsonException) { return null; }
            }
            if (s[0] == '{')
            {
                try
                {
                    using var doc = JsonDocument.Parse(s);
                    var root = doc.RootElement;
                    foreach (var name in new[] { "token", "Token", "access_token", "AccessToken", "accessToken" })
                        if (root.TryGetProperty(name, out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                            return t.GetString()!.Trim();
                    if (root.TryGetProperty("Data", out var data) && data.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(data.GetString()))
                        return data.GetString()!.Trim();
                    if (root.TryGetProperty("Status", out var stp) && stp.ValueKind == JsonValueKind.Number && stp.GetInt32() == 0)
                        alreadyExist = true;
                    return null;
                }
                catch (JsonException) { return null; }
            }
            // متن خام JWT (سه بخش با نقطه)
            return s.Count(c => c == '.') == 2 && !s.Contains(' ') ? s : null;
        }

        private string LoginError(int status, string body)
        {
            var msg = ServerMessage(body);
            if (msg != null && !msg.Contains(_conn.Password, StringComparison.Ordinal))
                return "ورود به سپیدز ناموفق بود: " + msg;
            return status is 400 or 401 or 403
                ? "ورود به سپیدز ناموفق بود: نام کاربری، رمز یا شعبه‌ی ورود را بررسی کنید."
                : "ورود به سپیدز ناموفق بود (کد " + status + ").";
        }

        /// <summary>پیام فارسی کوتاه سرور (اگر امن است: بدون آدرس/URL و حداکثر ۲۰۰ نویسه).</summary>
        internal static string? ServerMessage(string body)
        {
            var s = (body ?? "").Trim();
            string? msg = null;
            try
            {
                if (s.StartsWith('"')) msg = JsonSerializer.Deserialize<string>(s);
                else if (s.StartsWith('{'))
                {
                    using var doc = JsonDocument.Parse(s);
                    foreach (var n in new[] { "Message", "message", "error_description", "error", "title" })
                        if (doc.RootElement.TryGetProperty(n, out var m) && m.ValueKind == JsonValueKind.String) { msg = m.GetString(); break; }
                }
            }
            catch (JsonException) { msg = null; }
            msg = msg?.Trim();
            if (string.IsNullOrEmpty(msg) || msg.Length > 200) return null;
            if (msg.Contains("://") || msg.Contains("http", StringComparison.OrdinalIgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(msg, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}"))
                return null;
            return msg;
        }

        // ---------------- شعب ----------------

        public async Task<List<SepidzBranch>> GetBranchesAsync(CancellationToken ct = default)
        {
            var (st, body) = await SendAsync(HttpMethod.Get, PathBranches, null, null, _token != null, ct);
            if (!IsOk(st)) throw new SepidzException(Describe(st, "فهرست شعب سپیدز"), st);
            using var doc = ParseJson(body);
            return Items(doc.RootElement)
                .Select(b => new SepidzBranch { Id = Int(b, "Id") ?? 0, Title = (Str(b, "Title") ?? Str(b, "Name") ?? "").Trim() })
                .Where(b => b.Id > 0)
                .OrderBy(b => b.Id)
                .ToList();
        }

        // ---------------- فروش ----------------

        public async Task<List<SepidzBranchSale>> GetBranchSalesAsync(DateOnly day, CancellationToken ct = default)
        {
            await LoginAsync(ct);
            var fy = await FiscalYearIdAsync(day, ct);
            var rows = new Dictionary<int, SepidzBranchSale>();
            var skip = 0;
            for (var page = 0; ; page++)
            {
                if (page >= MaxPages) throw new SepidzException("گزارش فروش سپیدز بیش از " + MaxPages + " صفحه است؛ دریافت متوقف شد.");
                var body = await AuthedAsync(HttpMethod.Post, PathBranchSales, null, BuildSalesFilter(fy, day, skip, PageSize), "گزارش مقایسه فروش شعب", ct);
                using var doc = ParseJson(body);
                var root = doc.RootElement;
                int? total = null;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("TotalPage", out var tp) && tp.ValueKind == JsonValueKind.Number)
                    total = (int)tp.GetDouble();
                var data = Items(root).ToList();
                foreach (var r in data)
                {
                    var id = Int(r, "BranchId");
                    if (id is not > 0) continue;
                    rows[id.Value] = new SepidzBranchSale
                    {
                        BranchId = id.Value,
                        BranchTitle = (Str(r, "BranchTitle") ?? "").Trim(),
                        PayableTotal = Dec(r, "PayableTotal"),
                        TotalTax = Dec(r, "TotalTax"),
                        TotalShippingCost = Dec(r, "TotalShippingCost"),
                        TotalDiscount = Dec(r, "TotalDiscount"),
                        TotalDebit = Dec(r, "TotalDebit"),
                        InvoiceCount = (int)Math.Round(Dec(r, "InvoiceCount"), MidpointRounding.AwayFromZero)
                    };
                }
                if (data.Count == 0) break;
                skip += data.Count;
                if (total == null ? data.Count < PageSize : skip >= total) break;
            }
            return rows.Values.OrderBy(r => r.BranchId).ToList();
        }

        /// <summary>
        /// «خلاصه فروش به تفکیک کالا» یک روز برای یک شعبه (همان FillFilters صفحه‌ی «بررسی فروش»، تب «کالا»):
        /// فیلترهای روز + BranchIds contains [شعبه] + IncludeCancelled=false. صفحه‌به‌صفحه تا TotalPage ردیف.
        /// ردیف‌های تکراری یک کالا (مثلاً نوع قیمت متفاوت) همین‌جا جمع نمی‌شوند؛ سرویس جمع می‌کند.
        /// </summary>
        public async Task<List<SepidzItemSaleRow>> GetItemSalesAsync(DateOnly day, int sepidzBranchId, CancellationToken ct = default)
        {
            await LoginAsync(ct);
            var fy = await FiscalYearIdAsync(day, ct);
            var rows = new List<SepidzItemSaleRow>();
            var skip = 0;
            for (var page = 0; ; page++)
            {
                if (page >= MaxPages) throw new SepidzException("گزارش فروش کالای سپیدز بیش از " + MaxPages + " صفحه است؛ دریافت متوقف شد.");
                var body = await AuthedAsync(HttpMethod.Post, PathItemSales, null, BuildItemSalesFilter(fy, day, sepidzBranchId, skip, PageSize), "خلاصه فروش به تفکیک کالا", ct);
                using var doc = ParseJson(body);
                var root = doc.RootElement;
                int? total = null;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("TotalPage", out var tp) && tp.ValueKind == JsonValueKind.Number)
                    total = (int)tp.GetDouble();
                var data = Items(root).ToList();
                foreach (var r in data)
                {
                    // Number نبود، صفر یا غیرعددی: با Number=0 برگردانده می‌شود تا سرویس بشمارد و هشدار دهد (بی‌صدا حذف نشود)
                    var number = Long(r, "Number");
                    rows.Add(new SepidzItemSaleRow
                    {
                        Number = number is > 0 ? number.Value : 0,
                        ItemTitle = (Str(r, "ItemTitle") ?? "").Trim(),
                        GoodsCode = (Str(r, "GoodsCode") ?? "").Trim(),
                        Quantity = Dec(r, "ItemQuantity"),
                        UnitPrice = Dec(r, "UnitPrice"),
                        GrossTotal = Dec(r, "TotalPrice"),
                        TotalDiscount = Dec(r, "TotalDiscount"),
                        TotalTax = Dec(r, "TotalTax"),
                        TotalService = Dec(r, "TotalService")
                    });
                }
                if (data.Count == 0) break;
                skip += data.Count;
                if (total == null ? data.Count < PageSize : skip >= total) break;
            }
            return rows;
        }

        /// <summary>
        /// فاکتورهای «مرور فروش» یک روز برای یک شعبه (همان بدنه‌ی <see cref="BuildItemSalesFilter"/>: روز + BranchIds + IncludeCancelled=false).
        /// فقط کد فاکتور و روش فروش برای جوین با ردیف‌های کالا.
        /// </summary>
        public async Task<List<SepidzInvoiceRow>> GetInvoiceSalesAsync(DateOnly day, int sepidzBranchId, CancellationToken ct = default)
            => await PagedAsync(PathInvoiceSales, day, sepidzBranchId, "مرور فروش (فاکتورها)", r => new SepidzInvoiceRow
            {
                Code = (Str(r, "Code") ?? "").Trim(),
                SaleMethodTitle = (Str(r, "SaleMethodTitle") ?? "").Trim(),
                Status = (Str(r, "Status") ?? "").Trim()
            }, ct);

        /// <summary>
        /// ردیف‌های کالای فاکتورهای «مرور فروش» یک روز برای یک شعبه (همان بدنه‌ی <see cref="BuildItemSalesFilter"/>).
        /// ItemNumber نامعتبر = ۰ (سرویس ذخیره نمی‌کند).
        /// </summary>
        public async Task<List<SepidzInvoiceLineRow>> GetInvoiceItemSalesAsync(DateOnly day, int sepidzBranchId, CancellationToken ct = default)
            => await PagedAsync(PathInvoiceItemSales, day, sepidzBranchId, "مرور فروش (ردیف‌های فاکتور)", r =>
            {
                var number = Long(r, "ItemNumber");
                // کشف زنده‌ی ۲۰۲۶-۱۱-۱۷ (مقایسه‌ی ردیف به ردیف با «خلاصه فروش به تفکیک کالا»):
                // - تخفیف ردیف از TotalPrice کم شده است (فی ۸٬۰۰۰٬۰۰۰، تخفیف ۲٬۰۰۰٬۰۰۰ → TotalPrice ۶٬۰۰۰٬۰۰۰)؛
                // - تخفیف سطح فاکتور کم نشده است (TotalPrice = فی × مقدار ولی TotalDiscount > 0)؛
                // - افزودنی (AdditiveAndDescription) در TotalPrice هست ولی در فی نیست (فی ۴٬۰۵۰٬۰۰۰ → TotalPrice ۴٬۵۵۰٬۰۰۰).
                // ناخالص گزارش کالا = فی × مقدار + افزودنی؛ پس ناخالص ردیف = بیشینه‌ی (فی × مقدار، TotalPrice) و فروش خالص = ناخالص − TotalDiscount.
                // (ردیفی که هم افزودنی و هم تخفیف ردیف دارد ممکن است کمی کم بیاید؛ هشدار تطبیق روزانه آن را نشان می‌دهد.) بی فی → TotalPrice.
                // مرجوعی (مقدار منفی): ناخالص = کمینه (منفی‌تر)، نه بیشینه
                var discount = Dec(r, "TotalDiscount");
                var qty = DecOrNull(r, "Quantity") ?? Dec(r, "ItemQuantity");
                var unit = DecOrNull(r, "UnitPrice");
                var tp = Dec(r, "TotalPrice");
                var gross = unit == null ? tp : qty < 0 ? Math.Min(unit.Value * qty, tp) : Math.Max(unit.Value * qty, tp);
                return new SepidzInvoiceLineRow
                {
                    ItemNumber = number is > 0 ? number.Value : 0,
                    InvoiceCode = (Str(r, "InvoiceCode") ?? "").Trim(),
                    ItemTitle = (Str(r, "ItemTitle") ?? "").Trim(),
                    GoodsCode = (Str(r, "GoodsCode") ?? "").Trim(),
                    Quantity = qty,
                    GrossTotal = gross,
                    TotalDiscount = discount,
                    TotalTax = Dec(r, "TotalTax"),
                    TotalService = Dec(r, "TotalService")
                };
            }, ct);

        /// <summary>صفحه‌به‌صفحه (Skip/Take = <see cref="PageSize"/>) تا TotalPage ردیف، حداکثر <see cref="MaxInvoicePages"/> صفحه.</summary>
        private async Task<List<T>> PagedAsync<T>(string path, DateOnly day, int sepidzBranchId, string what, Func<JsonElement, T> read, CancellationToken ct)
        {
            await LoginAsync(ct);
            var fy = await FiscalYearIdAsync(day, ct);
            var rows = new List<T>();
            var skip = 0;
            for (var page = 0; ; page++)
            {
                if (page >= MaxInvoicePages) throw new SepidzException("گزارش «" + what + "» سپیدز بیش از " + MaxInvoicePages + " صفحه است؛ دریافت متوقف شد.");
                var body = await AuthedAsync(HttpMethod.Post, path, null, BuildItemSalesFilter(fy, day, sepidzBranchId, skip, PageSize), what, ct);
                using var doc = ParseJson(body);
                var root = doc.RootElement;
                int? total = null;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("TotalPage", out var tp) && tp.ValueKind == JsonValueKind.Number)
                    total = (int)tp.GetDouble();
                var data = Items(root).ToList();
                foreach (var r in data) rows.Add(read(r));
                if (data.Count == 0) break;
                skip += data.Count;
                // بی TotalPage: تا صفحه‌ی خالی (سرور ممکن است کمتر از Take بدهد)؛ با TotalPage: تا رسیدن به آن، مگر صفحه پر آمده باشد
                if (total != null && skip >= total && data.Count < PageSize) break;
            }
            return rows;
        }

        /// <summary>
        /// بدنه‌ی grid «خلاصه فروش به تفکیک کالا»: همان چهار فیلتر روز (<see cref="BuildSalesFilter"/>) به‌علاوه‌ی
        /// BranchIds (contains، آرایه) و IncludeCancelled=false (فاکتورهای باطل‌شده بیرون)، با Skip/Take روی هر فیلتر.
        /// </summary>
        public static string BuildItemSalesFilter(JsonElement fiscalYearId, DateOnly day, int sepidzBranchId, int skip, int take)
        {
            var iso = TehranDayStartUtc(day);
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartArray();
                void Item(string field, Action<Utf8JsonWriter> value, string op)
                {
                    w.WriteStartObject();
                    w.WriteString("Type", "F");
                    w.WriteString("Filed", field); // املای سپیدز
                    w.WritePropertyName("Value"); value(w);
                    w.WriteString("Operator", op);
                    w.WriteNumber("Skip", skip);
                    w.WriteNumber("Take", take);
                    w.WriteEndObject();
                }
                Item("FiscalYearId", x => fiscalYearId.WriteTo(x), "eq");
                Item("VoucherDate", x => x.WriteStringValue(iso), "gte");
                Item("VoucherDate", x => x.WriteStringValue(iso), "lte");
                Item("IncludeTime", x => x.WriteBooleanValue(false), "eq");
                Item("BranchIds", x => { x.WriteStartArray(); x.WriteNumberValue(sepidzBranchId); x.WriteEndArray(); }, "contains");
                Item("IncludeCancelled", x => x.WriteBooleanValue(false), "eq");
                w.WriteEndArray();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>نیمه‌شب تهرانِ روز به UTC (مثلاً ۱۴ اکتبر → 2026-10-13T20:30:00.000Z)، همان قالب toISOString مرورگر.</summary>
        public static string TehranDayStartUtc(DateOnly day)
            => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), TehranTime.Zone)
                .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

        /// <summary>
        /// بدنه‌ی grid برای یک روز (مثل FillFilters صفحه‌ی «بررسی فروش» + getGridFilter): سال مالی، VoucherDate ≥ و ≤ نیمه‌شب تهران همان روز
        /// با IncludeTime=false (یعنی کل روز)، و Skip/Take صفحه روی هر فیلتر.
        /// </summary>
        public static string BuildSalesFilter(JsonElement fiscalYearId, DateOnly day, int skip, int take)
        {
            var iso = TehranDayStartUtc(day);
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartArray();
                void Item(string field, Action<Utf8JsonWriter> value, string op)
                {
                    w.WriteStartObject();
                    w.WriteString("Type", "F");
                    w.WriteString("Filed", field); // املای سپیدز
                    w.WritePropertyName("Value"); value(w);
                    w.WriteString("Operator", op);
                    w.WriteNumber("Skip", skip);
                    w.WriteNumber("Take", take);
                    w.WriteEndObject();
                }
                Item("FiscalYearId", x => fiscalYearId.WriteTo(x), "eq");
                Item("VoucherDate", x => x.WriteStringValue(iso), "gte");
                Item("VoucherDate", x => x.WriteStringValue(iso), "lte");
                Item("IncludeTime", x => x.WriteBooleanValue(false), "eq");
                w.WriteEndArray();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        // ---------------- سال مالی ----------------

        private sealed class FiscalYear
        {
            public JsonElement Id;
            public int? Year;
            public DateOnly? Start, End;
            public bool Matches(DateOnly day, int jy) =>
                Start != null && End != null ? day >= Start && day <= End : Year == jy;
            public bool Unknown => Year == null && (Start == null || End == null);
        }

        private async Task<JsonElement> FiscalYearIdAsync(DateOnly day, CancellationToken ct)
        {
            var jy = Persian.GetYear(day.ToDateTime(TimeOnly.MinValue));
            var hit = _fiscalYears.FirstOrDefault(f => f.Matches(day, jy));
            if (hit != null) return hit.Id;

            if (!_currentFyLoaded)
            {
                _currentFyLoaded = true;
                var body = await AuthedAsync(HttpMethod.Get, PathCurrentFiscalYear, null, null, "سال مالی جاری", ct);
                using var doc = ParseJson(body);
                var f = ReadFiscalYear(doc.RootElement);
                if (f == null) throw new SepidzException("سال مالی جاری در سپیدز تعریف نشده است.");
                _fiscalYears.Add(f);
                if (f.Matches(day, jy) || f.Unknown) return f.Id;
            }
            if (!_fyListLoaded)
            {
                _fyListLoaded = true;
                try
                {
                    var body = await AuthedAsync(HttpMethod.Get, PathFiscalYears, null, null, "فهرست سال‌های مالی", ct);
                    using var doc = ParseJson(body);
                    foreach (var e in Items(doc.RootElement))
                    {
                        var f = ReadFiscalYear(e);
                        if (f != null) _fiscalYears.Add(f);
                    }
                }
                catch (SepidzException ex) when (ex.StatusCode != 0 && ex.StatusCode != 401) { /* فهرست در دسترس نیست */ }
                hit = _fiscalYears.FirstOrDefault(f => f.Matches(day, jy));
                if (hit != null) return hit.Id;
            }
            throw new SepidzException("سال مالی " + jy.ToString(CultureInfo.InvariantCulture) + " (روز " + TehranTime.ToJalali(day) + ") در سپیدز پیدا نشد.");
        }

        private static FiscalYear? ReadFiscalYear(JsonElement e)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("Id", out var id) || id.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            return new FiscalYear
            {
                Id = id.Clone(),
                Year = Int(e, "Year"),
                Start = TehranTime.DayOf(Str(e, "StartDate")),
                End = TehranTime.DayOf(Str(e, "EndDate"))
            };
        }

        // ---------------- HTTP ----------------

        private async Task<string> AuthedAsync(HttpMethod method, string path, string? query, string? json, string what, CancellationToken ct)
        {
            await LoginAsync(ct);
            var (st, body) = await SendAsync(method, path, query, json, true, ct);
            if (st == 401)
            {
                _token = null;
                await LoginAsync(ct);
                (st, body) = await SendAsync(method, path, query, json, true, ct);
                if (st == 401) throw new SepidzException("سپیدز نشست را نپذیرفت (ورود دوباره هم رد شد).", 401);
            }
            if (!IsOk(st)) throw new SepidzException(Describe(st, what), st);
            return body;
        }

        private static string Describe(int st, string what) => st switch
        {
            403 => "کاربر سپیدز به «" + what + "» دسترسی ندارد. دسترسی گزارش را به کاربر گزارش‌گیر در سپیدز بدهید.",
            404 => "«" + what + "» در سپیدز پیدا نشد (کد ۴۰۴)؛ ممکن است نسخه‌ی سپیدز تغییر کرده باشد.",
            >= 500 => "سرور سپیدز هنگام خواندن «" + what + "» خطا داد (کد " + st + ").",
            _ => "خواندن «" + what + "» از سپیدز ناموفق بود (کد " + st + ")."
        };

        private async Task<(int Status, string Body)> SendAsync(HttpMethod method, string path, string? query, string? json, bool auth, CancellationToken ct)
        {
            if (!AllowedEndpoints.TryGetValue(path, out var allowed) || allowed != method)
                throw new InvalidOperationException("فراخوانی سپیدز مجاز نیست: " + method + " " + path);

            using var req = new HttpRequestMessage(method, path + (query != null ? "?" + query : ""));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (auth && _token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            try
            {
                using var res = await _http.SendAsync(req, ct);
                var body = await res.Content.ReadAsStringAsync(ct);
                return ((int)res.StatusCode, body);
            }
            catch (HttpRequestException ex)
            {
                throw new SepidzException("ارتباط با سرور سپیدز برقرار نشد.", 0, ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new SepidzException("پاسخ سرور سپیدز به‌موقع نرسید.", 0, ex);
            }
        }

        private static bool IsOk(int st) => st is >= 200 and < 300;

        private static JsonDocument ParseJson(string body)
        {
            try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "null" : body); }
            catch (JsonException ex) { throw new SepidzException("پاسخ سپیدز قابل خواندن نبود.", 0, ex); }
        }

        /// <summary>آرایه‌ی ریشه یا Data/data/Items</summary>
        private static IEnumerable<JsonElement> Items(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.Array) return root.EnumerateArray();
            if (root.ValueKind == JsonValueKind.Object)
                foreach (var n in new[] { "Data", "data", "Items", "items" })
                    if (root.TryGetProperty(n, out var d) && d.ValueKind == JsonValueKind.Array) return d.EnumerateArray();
            return Array.Empty<JsonElement>();
        }

        private static string? Str(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
            return v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null
            };
        }

        private static int? Int(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.TryGetInt32(out var i) ? i : (int)v.GetDouble();
            if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var j)) return j;
            return null;
        }

        private static long? Long(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.TryGetInt64(out var i) ? i : (long)v.GetDouble();
            if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var j)) return j;
            return null;
        }

        /// <summary>عدد فقط اگر واقعاً عدد است (نبود، null یا متن غیرعددی = null)</summary>
        private static decimal? DecOrNull(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.TryGetDecimal(out var d) ? d : (decimal)v.GetDouble();
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s)) return s;
            return null;
        }

        private static decimal Dec(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return 0m;
            if (v.ValueKind == JsonValueKind.Number) return v.TryGetDecimal(out var d) ? d : (decimal)v.GetDouble();
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s)) return s;
            return 0m;
        }
    }

    public sealed class SepidzClientFactory : ISepidzClientFactory
    {
        private readonly IHttpClientFactory _factory;

        public SepidzClientFactory(IHttpClientFactory factory) => _factory = factory;

        public ISepidzClient Create(SepidzConnection connection)
            => new SepidzClient(_factory.CreateClient(SepidzClient.HttpClientName), connection);
    }
}
