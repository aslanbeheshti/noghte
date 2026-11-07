using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Invoices;
using NSShemroonPricingApp.Application.Sepidz;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace NSShemroonPricingApp.Application.Assistant
{
    /// <summary>یک ابزار فقط‌خواندنی دستیار: اعلان JSON-schema برای Gemini و نقش‌های مجاز (همان نقش‌های endpoint متناظر).</summary>
    public sealed class AssistantTool
    {
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public JsonObject Parameters { get; init; } = new();
        public string[] Roles { get; init; } = Array.Empty<string>();

        public bool Allows(string? role) => role != null && Roles.Contains(role);

        public JsonObject Declaration()
        {
            var d = new JsonObject { ["name"] = Name, ["description"] = Description };
            if (Parameters.Count > 0) d["parameters"] = Parameters.DeepClone();
            return d;
        }
    }

    /// <summary>
    /// فهرست ثابت ابزارهای فقط‌خواندنی دستیار. هر ابزار فقط به نقشی اعلان می‌شود که endpoint متناظرش را دارد
    /// (ForRole)، و اجراکننده دوباره نقش را بررسی می‌کند. هیچ ابزاری چیزی نمی‌نویسد (نه دیتابیس، نه ERP).
    /// </summary>
    public static class AssistantTools
    {
        public const string DashboardKpis = "dashboard_kpis";
        public const string InvoiceTotals = "invoice_totals";
        public const string SavedPrices = "saved_prices";
        public const string ManualPrices = "manual_prices";
        public const string BlockedTransfers = "blocked_transfers";
        public const string SepidzComparison = "sepidz_comparison";
        public const string ListBranches = "list_branches";

        private static readonly string[] AllRoles = { Roles.Admin, Roles.Finance, Roles.Warehouse, Roles.Viewer };

        private static JsonObject Str(string description, params string[] enumValues)
        {
            var o = new JsonObject { ["type"] = "string", ["description"] = description };
            if (enumValues.Length > 0) o["enum"] = new JsonArray(enumValues.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
            return o;
        }

        private static JsonObject Int(string description) => new() { ["type"] = "integer", ["description"] = description };

        private static JsonObject Obj(params (string Name, JsonObject Schema)[] props)
        {
            var p = new JsonObject();
            foreach (var (name, schema) in props) p[name] = schema;
            return new JsonObject { ["type"] = "object", ["properties"] = p };
        }

        private const string DateHint = "تاریخ شمسی yyyy/MM/dd (مثل 1405/07/01) یا میلادی yyyy-MM-dd";

        public static readonly IReadOnlyList<AssistantTool> All = new List<AssistantTool>
        {
            new()
            {
                Name = DashboardKpis,
                Description = "خلاصه‌ی داشبورد: تعداد و جمع فاکتورهای ماه جاری و ماه قبل تا امروز، تفکیک نوع، سهم شعب در بازه، آخرین قیمت ذخیره‌شده و تعداد هشدارها (بر اساس نقش کاربر).",
                Parameters = Obj(("from", Str("شروع بازه‌ی سهم شعب؛ " + DateHint + ". خالی = ماه جاری")), ("to", Str("پایان بازه؛ " + DateHint))),
                Roles = AllRoles
            },
            new()
            {
                Name = InvoiceTotals,
                Description = "جمع و تعداد فاکتورهای ارسالی به شعب در بازه‌ی تاریخ ارسال (فقط فاکتورهای فعال در جمع)، به تفکیک شعبه و نوع، با چند فاکتور آخر.",
                Parameters = Obj(
                    ("from", Str("شروع بازه‌ی تاریخ ارسال؛ " + DateHint)),
                    ("to", Str("پایان بازه‌ی تاریخ ارسال؛ " + DateHint)),
                    ("branch_id", Int("شناسه‌ی شعبه از list_branches؛ خالی = همه")),
                    ("kind", Str("نوع فاکتور؛ خالی = همه", InvoiceKinds.Goods, InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption)),
                    ("status", Str("وضعیت؛ خالی = همه (جمع فقط فعال‌ها)", InvoiceStatuses.Active, InvoiceStatuses.Cancelled))),
                Roles = new[] { Roles.Admin, Roles.Finance, Roles.Warehouse }
            },
            new()
            {
                Name = SavedPrices,
                Description = "قیمت‌های ذخیره‌شده (snapshot روزانه): آخرین قیمت خرید و میانگین متحرک هر کالا. بدون تاریخ = آخرین روز ذخیره‌شده.",
                Parameters = Obj(
                    ("q", Str("جستجو در نام یا کد کالا")),
                    ("from", Str("شروع بازه؛ " + DateHint)),
                    ("to", Str("پایان بازه؛ " + DateHint)),
                    ("kind", Str("نوع کالا: raw = ماده‌ی اولیه، semi = نیمه‌ساخته، final = نهایی", "raw", "semi", "final"))),
                Roles = new[] { Roles.Admin, Roles.Finance, Roles.Viewer }
            },
            new()
            {
                Name = ManualPrices,
                Description = "قیمت‌های دستی ثبت‌شده (بهای واحد پایه از تاریخ اجرا) با وضعیت جاری/آینده/غیرفعال.",
                Parameters = Obj(("q", Str("جستجو در نام یا کد کالا")), ("active_only", new JsonObject { ["type"] = "boolean", ["description"] = "فقط ردیف‌های فعال (پیش‌فرض true)" })),
                Roles = new[] { Roles.Admin, Roles.Finance, Roles.Warehouse }
            },
            new()
            {
                Name = BlockedTransfers,
                Description = "حواله‌های انتقال «مسدود» (قابل صدور فاکتور نیستند) در بازه، با دلیل‌ها، و شمار وضعیت‌ها. از ERP خوانده می‌شود (حداکثر ۹۳ روز).",
                Parameters = Obj(
                    ("from", Str("شروع بازه؛ " + DateHint)),
                    ("to", Str("پایان بازه؛ " + DateHint)),
                    ("branch_id", Int("شناسه‌ی شعبه از list_branches؛ خالی = همه")),
                    ("kind", Str("نوع حواله؛ پیش‌فرض goods", InvoiceKinds.Goods, InvoiceKinds.StaffMeal, InvoiceKinds.CenterConsumption))),
                Roles = new[] { Roles.Admin, Roles.Finance, Roles.Warehouse }
            },
            new()
            {
                Name = SepidzComparison,
                Description = "مقایسه‌ی فروش خالص شعب (سپیدز) با بهای ارسالی (فاکتورهای فعال) و درصد Food Cost در بازه، به تفکیک شعبه.",
                Parameters = Obj(
                    ("from", Str("شروع بازه؛ " + DateHint)),
                    ("to", Str("پایان بازه؛ " + DateHint)),
                    ("branch_id", Int("شناسه‌ی شعبه از list_branches؛ خالی = همه")),
                    ("include_staff_meal", new JsonObject { ["type"] = "boolean", ["description"] = "غذای پرسنلی هم در بهای ارسالی شمرده شود (پیش‌فرض false)" })),
                Roles = new[] { Roles.Admin, Roles.Finance }
            },
            new()
            {
                Name = ListBranches,
                Description = "فهرست شعب (شناسه و نام) برای پیدا کردن branch_id.",
                Parameters = new JsonObject(),
                // هر نقشی که دست‌کم یک ابزار شعبه‌دار دارد (همان نقش‌های GET api/branches)
                Roles = new[] { Roles.Admin, Roles.Finance, Roles.Warehouse }
            }
        };

        /// <summary>ابزارهایی که این نقش مجاز است (فقط همین‌ها به Gemini اعلان می‌شوند).</summary>
        public static IReadOnlyList<AssistantTool> ForRole(string? role) => All.Where(t => t.Allows(role)).ToList();

        public static AssistantTool? Find(string name) => All.FirstOrDefault(t => t.Name == name);

        // ---------------------------------------------------------------- تاریخ

        private static readonly PersianCalendar Persian = new();

        /// <summary>تاریخ شمسی (yyyy/MM/dd یا yyyy-MM-dd با سال کمتر از ۱۷۰۰) یا میلادی؛ ارقام فارسی/عربی هم پذیرفته می‌شوند.</summary>
        public static bool TryParseDate(string? s, out DateOnly date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(s)) return false;
            var sb = new StringBuilder();
            foreach (var c in s.Trim())
            {
                if (c >= '۰' && c <= '۹') sb.Append((char)('0' + (c - '۰')));
                else if (c >= '٠' && c <= '٩') sb.Append((char)('0' + (c - '٠')));
                else sb.Append(c);
            }
            var parts = sb.ToString().Split('/', '-', '.');
            if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var y) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var d)) return false;
            try
            {
                // شمسی ۱۳۰۰ تا ۱۵۰۰ یا میلادی ۱۹۰۰ تا ۲۱۰۰؛ بقیه (مثل سال ۵) نامعتبر
                if (y is >= 1300 and <= 1500)
                {
                    if (m < 1 || m > 12 || d < 1 || d > Persian.GetDaysInMonth(y, m)) return false;
                    date = DateOnly.FromDateTime(Persian.ToDateTime(y, m, d, 0, 0, 0, 0));
                }
                else if (y is >= 1900 and <= 2100) date = new DateOnly(y, m, d);
                else return false;
                return true;
            }
            catch (ArgumentOutOfRangeException) { return false; }
        }

        // ---------------------------------------------------------------- سقف خروجی

        /// <summary>سقف تقریبی خروجی هر ابزار (بایت UTF-8)</summary>
        public const int MaxOutputBytes = 8 * 1024;

        private static readonly JsonSerializerOptions OutJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public static int Size(JsonNode node) => Encoding.UTF8.GetByteCount(node.ToJsonString(OutJson));

        /// <summary>
        /// خروجی را زیر MaxOutputBytes نگه می‌دارد: از انتهای بلندترین آرایه‌ها ردیف حذف می‌کند (جمع‌ها و شمارها می‌مانند) و truncated می‌گذارد.
        /// </summary>
        public static JsonObject Cap(JsonObject result, int maxBytes = MaxOutputBytes)
        {
            if (Size(result) <= maxBytes) return result;
            result["truncated"] = true;
            for (var guard = 0; guard < 200 && Size(result) > maxBytes; guard++)
            {
                var arrays = new List<JsonArray>();
                Collect(result, arrays);
                var longest = arrays.Where(a => a.Count > 1).OrderByDescending(a => a.Count).FirstOrDefault();
                if (longest == null) break;
                var remove = Math.Max(1, longest.Count / 4);
                for (var i = 0; i < remove && longest.Count > 1; i++) longest.RemoveAt(longest.Count - 1);
            }
            if (Size(result) > maxBytes)
            {
                // آخرین راه: فقط متن کوتاه‌شده
                var text = result.ToJsonString(OutJson);
                var cut = text[..Math.Min(text.Length, maxBytes / 3)];
                return new JsonObject { ["truncated"] = true, ["partial"] = cut };
            }
            return result;
        }

        private static void Collect(JsonNode? node, List<JsonArray> into)
        {
            switch (node)
            {
                case JsonArray a:
                    into.Add(a);
                    foreach (var x in a) Collect(x, into);
                    break;
                case JsonObject o:
                    foreach (var kv in o) Collect(kv.Value, into);
                    break;
            }
        }
    }

    /// <summary>
    /// اجرای ابزارهای دستیار با نقش کاربر جاری. سرویس‌ها از DI همان درخواست (scope) گرفته می‌شوند؛ همه فقط‌خواندنی‌اند.
    /// خطای ورودی/داده به شکل {error: "…"} به مدل برمی‌گردد (نه استثنا).
    /// </summary>
    public class AssistantToolExecutor
    {
        public const int MaxRows = 25;
        /// <summary>سقف فاکتورهایی که برای جمع به حافظه آورده می‌شوند (بیشتر = truncated)</summary>
        public const int MaxInvoiceRows = 100_000;

        private readonly IServiceProvider _sp;
        private readonly TimeProvider _clock;

        public AssistantToolExecutor(IServiceProvider sp, TimeProvider? clock = null)
        {
            _sp = sp;
            _clock = clock ?? TimeProvider.System;
        }

        private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), TehranTime.Zone).DateTime);

        private static JsonObject Error(string message) => new() { ["error"] = message };

        private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string? Arg(JsonObject args, string name)
        {
            var n = args[name];
            if (n is not JsonValue v) return null;
            if (v.TryGetValue<string>(out var s)) return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            return v.ToJsonString();
        }

        private static int? IntArg(JsonObject args, string name)
        {
            var n = args[name];
            if (n is not JsonValue v) return null;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l) && l is > 0 and < int.MaxValue) return (int)l;
            if (v.TryGetValue<double>(out var d) && d is > 0 and < int.MaxValue && Math.Abs(d - Math.Round(d)) < 1e-9) return (int)d;
            if (v.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
            return null;
        }

        public const string InvalidBranchMessage = "شناسه‌ی شعبه نامعتبر است.";

        /// <summary>branch_id اختیاری؛ اگر هست ولی عدد صحیح مثبت نیست → Bad (نه «همه‌ی شعب» بی‌صدا).</summary>
        private static (int? Id, bool Bad) BranchArg(JsonObject args)
        {
            var n = args["branch_id"];
            if (n == null) return (null, false);
            if (n is JsonValue v && v.TryGetValue<string>(out var s) && string.IsNullOrWhiteSpace(s)) return (null, false);
            var id = IntArg(args, "branch_id");
            return id is > 0 ? (id, false) : (null, true);
        }

        /// <summary>سقف بازه (همان DashboardService.MaxRangeDays)؛ null = مجاز.</summary>
        private static string? RangeCap(DateOnly from, DateOnly to)
            => to.DayNumber - from.DayNumber + 1 > DashboardService.MaxRangeDays
                ? "بازه حداکثر " + DashboardService.MaxRangeDays + " روز می‌تواند باشد."
                : null;

        private static bool? BoolArg(JsonObject args, string name)
        {
            var n = args[name];
            if (n is not JsonValue v) return null;
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s) && bool.TryParse(s, out var p)) return p;
            return null;
        }

        /// <summary>from/to اختیاری؛ یکی خالی = همان دیگری.</summary>
        private static (DateOnly? From, DateOnly? To, string? Error) Range(JsonObject args, bool required)
        {
            var fs = Arg(args, "from");
            var ts = Arg(args, "to");
            if (fs == null && ts == null) return required ? (null, null, "بازه‌ی تاریخ (from و to) لازم است.") : (null, null, null);
            DateOnly f = default, t = default;
            if (fs != null && !AssistantTools.TryParseDate(fs, out f)) return (null, null, "تاریخ «از» نامعتبر است: " + fs);
            if (ts != null && !AssistantTools.TryParseDate(ts, out t)) return (null, null, "تاریخ «تا» نامعتبر است: " + ts);
            if (fs == null) f = t;
            if (ts == null) t = f;
            if (f > t) return (null, null, "تاریخ «از» بعد از «تا» است.");
            return (f, t, null);
        }

        /// <summary>اجرای ابزار با بررسی دوباره‌ی نقش. خروجی همیشه زیر سقف ۸ کیلوبایت.</summary>
        public async Task<JsonObject> ExecuteAsync(string name, JsonObject? args, string role, CancellationToken ct = default)
        {
            var tool = AssistantTools.Find(name);
            if (tool == null) return Error("ابزار ناشناخته: " + name);
            if (!tool.Allows(role)) return Error("نقش کاربر به این داده دسترسی ندارد.");
            args ??= new JsonObject();
            JsonObject result;
            try
            {
                result = name switch
                {
                    AssistantTools.DashboardKpis => await DashboardAsync(args, role, ct),
                    AssistantTools.InvoiceTotals => await InvoiceTotalsAsync(args, role, ct),
                    AssistantTools.SavedPrices => await SavedPricesAsync(args, ct),
                    AssistantTools.ManualPrices => await ManualPricesAsync(args, ct),
                    AssistantTools.BlockedTransfers => await BlockedTransfersAsync(args, ct),
                    AssistantTools.SepidzComparison => await SepidzAsync(args, ct),
                    AssistantTools.ListBranches => await BranchesAsync(ct),
                    _ => Error("ابزار ناشناخته: " + name)
                };
            }
            catch (InvoiceException ex)
            {
                result = Error(ex.Message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // ERP/سپیدز در دسترس نیست یا خطای دیگر: فقط پیام کلی (جزئیات فنی به مدل نمی‌رود)
                result = Error("خواندن این داده ناموفق بود (" + ex.GetType().Name + "). ممکن است اتصال ERP برقرار نباشد.");
            }
            return AssistantTools.Cap(result);
        }

        // ---------------------------------------------------------------- dashboard_kpis

        private async Task<JsonObject> DashboardAsync(JsonObject args, string role, CancellationToken ct)
        {
            var (f, t, error) = Range(args, false);
            if (error != null) return Error(error);
            if (f != null && RangeCap(f.Value, t!.Value) is string capError) return Error(capError);
            var svc = _sp.GetRequiredService<IDashboardService>();
            var d = await svc.GetAsync(role, f, t, ct);
            var o = new JsonObject
            {
                ["today"] = d.Today,
                ["month"] = d.MonthLabel,
                ["monthStart"] = d.MonthStart,
                ["monthEnd"] = d.MonthEnd,
                ["warnings"] = new JsonObject { ["incomplete"] = d.WarningTotals.Incomplete, ["drift"] = d.WarningTotals.Drift, ["price"] = d.WarningTotals.Price }
            };
            if (d.Prices != null)
                o["prices"] = new JsonObject
                {
                    ["snapshotCount"] = d.Prices.SnapshotCount, ["latestDate"] = d.Prices.LatestDate, ["latestSource"] = d.Prices.LatestSource,
                    ["itemCount"] = d.Prices.ItemCount, ["incompleteCount"] = d.Prices.IncompleteCount,
                    ["incompleteMethod"] = d.Prices.IncompleteMethod
                };
            else o["prices"] = "برای این نقش قابل مشاهده نیست";
            if (d.Invoices != null)
            {
                var i = d.Invoices;
                var inv = new JsonObject
                {
                    ["monthCount"] = i.MonthCount, ["monthTotal"] = i.MonthTotal,
                    ["monthToDateCount"] = i.MonthToDateCount, ["monthToDateTotal"] = i.MonthToDateTotal,
                    ["prevMonthToDateCount"] = i.PrevMonthToDateCount, ["prevMonthToDateTotal"] = i.PrevMonthToDateTotal,
                    ["todayCount"] = i.TodayCount, ["cancelledMonthCount"] = i.CancelledMonthCount,
                    ["byKind"] = new JsonArray(i.ByKind.Select(k => (JsonNode)new JsonObject { ["kind"] = k.Label, ["count"] = k.Count, ["total"] = k.Total }).ToArray())
                };
                if (i.Range != null)
                    inv["range"] = new JsonObject
                    {
                        ["from"] = i.Range.From, ["to"] = i.Range.To, ["label"] = i.Range.Label, ["count"] = i.Range.Count, ["total"] = i.Range.Total,
                        ["byBranch"] = new JsonArray(i.Range.ByBranch.Take(MaxRows).Select(b => (JsonNode)new JsonObject { ["branch"] = b.Title, ["count"] = b.Count, ["total"] = b.Total }).ToArray())
                    };
                o["invoices"] = inv;
            }
            else o["invoices"] = "برای این نقش قابل مشاهده نیست";
            o["currency"] = "ریال";
            return o;
        }

        // ---------------------------------------------------------------- invoice_totals

        private async Task<JsonObject> InvoiceTotalsAsync(JsonObject args, string role, CancellationToken ct)
        {
            var (f, t, error) = Range(args, false);
            if (error != null) return Error(error);
            var (branchId, badBranch) = BranchArg(args);
            if (badBranch) return Error(InvalidBranchMessage);
            var filter = new InvoiceFilter { From = f, To = t, BranchId = branchId };
            var status = Arg(args, "status");
            if (status != null)
            {
                if (status != InvoiceStatuses.Active && status != InvoiceStatuses.Cancelled) return Error("وضعیت معتبر نیست.");
                filter.Status = status;
            }
            var kind = Arg(args, "kind");
            if (kind != null)
            {
                if (!InvoiceKinds.IsValid(kind)) return Error("نوع فاکتور معتبر نیست.");
                filter.Kind = kind;
            }

            var invoices = _sp.GetRequiredService<IInvoiceService>();
            // شمارها با دیتابیس (دقیق)؛ جمع‌ها در حافظه (جمع decimal در SQLite ترجمه نمی‌شود) با سقف MaxInvoiceRows و علامت truncated
            var query = invoices.Query(filter);
            var count = await query.CountAsync(ct);
            var activeCount = await query.CountAsync(i => i.Status == InvoiceStatuses.Active, ct);
            var rows = await query
                .Select(i => new { i.Id, i.Number, i.SendDate, i.BranchId, i.BranchTitle, i.Total, i.Status, i.Kind })
                .Take(MaxInvoiceRows)
                .ToListAsync(ct);
            var active = rows.Where(r => r.Status == InvoiceStatuses.Active).ToList();

            var o = new JsonObject
            {
                ["from"] = f == null ? null : Iso(f.Value),
                ["to"] = t == null ? null : Iso(t.Value),
                ["fromJalali"] = f == null ? null : TehranTime.ToJalali(f.Value),
                ["toJalali"] = t == null ? null : TehranTime.ToJalali(t.Value),
                ["count"] = count,
                ["activeCount"] = activeCount,
                ["cancelledCount"] = count - activeCount,
                ["activeTotal"] = active.Sum(r => r.Total),
                ["currency"] = "ریال",
                ["byBranch"] = new JsonArray(active.GroupBy(r => r.BranchId).OrderByDescending(g => g.Sum(x => x.Total)).Take(MaxRows)
                    .Select(g => (JsonNode)new JsonObject
                    {
                        ["branchId"] = g.Key, ["branch"] = g.OrderByDescending(x => x.SendDate).First().BranchTitle,
                        ["count"] = g.Count(), ["total"] = g.Sum(x => x.Total)
                    }).ToArray()),
                ["byKind"] = new JsonArray(active.GroupBy(r => r.Kind).OrderBy(g => g.Key)
                    .Select(g => (JsonNode)new JsonObject { ["kind"] = InvoiceKinds.Label(g.Key), ["count"] = g.Count(), ["total"] = g.Sum(x => x.Total) }).ToArray()),
                ["latest"] = new JsonArray(rows.OrderByDescending(r => r.SendDate).ThenByDescending(r => r.Id).Take(10).Select(r => (JsonNode)new JsonObject
                {
                    ["number"] = r.Number, ["sendDate"] = TehranTime.ToJalali(r.SendDate), ["branch"] = r.BranchTitle,
                    ["total"] = r.Total, ["status"] = r.Status == InvoiceStatuses.Active ? "فعال" : "باطل", ["kind"] = InvoiceKinds.Label(r.Kind)
                }).ToArray())
            };
            if (count > rows.Count)
            {
                o["truncated"] = true;
                o["note"] = "تعداد فاکتورها بیش از " + MaxInvoiceRows + " است؛ جمع‌ها فقط روی بخشی از فاکتورهاست. بازه را کوتاه‌تر کنید.";
            }

            // «٪ افزایش» و مبالغ پیش/پس از افزایش فقط برای نقش‌هایی که می‌بینند (همان سیاست InvoicesController)
            if (Roles.CanSeeMarkup(role) && active.Count > 0)
            {
                var db = _sp.GetRequiredService<AppDbContext>();
                var ids = active.Select(r => r.Id).ToList();
                var lines = new List<(decimal Base, decimal Qty, decimal Total)>();
                foreach (var chunk in ids.Chunk(1000))
                {
                    var part = await db.InvoiceLines.AsNoTracking().Where(l => chunk.Contains(l.InvoiceId))
                        .Select(l => new { l.BaseUnitPrice, l.Qty, l.LineTotal }).ToListAsync(ct);
                    lines.AddRange(part.Select(p => (p.BaseUnitPrice, p.Qty, p.LineTotal)));
                }
                var before = lines.Sum(l => Math.Round(l.Base * l.Qty, 0, MidpointRounding.AwayFromZero));
                var after = lines.Sum(l => l.Total);
                o["beforeMarkupTotal"] = before;
                o["afterMarkupTotal"] = after;
                o["markupAmount"] = after - before;
                o["markupPct"] = before > 0 ? Math.Round((after - before) * 100m / before, 2) : null;
            }
            else if (!Roles.CanSeeMarkup(role))
            {
                o["markupNote"] = "درصد افزایش و بهای پیش از افزایش برای این نقش قابل مشاهده نیست.";
            }
            return o;
        }

        // ---------------------------------------------------------------- saved_prices

        private async Task<JsonObject> SavedPricesAsync(JsonObject args, CancellationToken ct)
        {
            var (f, t, error) = Range(args, false);
            if (error != null) return Error(error);
            var db = _sp.GetRequiredService<AppDbContext>();
            if (f == null)
            {
                var latest = await db.PriceSnapshots.AsNoTracking().OrderByDescending(s => s.PriceDate).Select(s => (DateOnly?)s.PriceDate).FirstOrDefaultAsync(ct);
                if (latest == null) return new JsonObject { ["count"] = 0, ["note"] = "هنوز هیچ قیمتی ذخیره نشده است." };
                f = t = latest;
            }
            var capError = RangeCap(f.Value, t!.Value);
            if (capError != null) return Error(capError);

            // همان کوئری HistoryController.BuildQuery (فقط‌خواندنی؛ آن کنترلر تغییر نکرده)
            var q = from i in db.PriceSnapshotItems.AsNoTracking()
                    join s in db.PriceSnapshots.AsNoTracking() on i.PriceSnapshotId equals s.Id
                    select new { i, s };
            q = q.Where(x => x.s.PriceDate >= f && x.s.PriceDate <= t);
            var kind = Arg(args, "kind");
            if (kind != null && kind != "all") q = q.Where(x => x.i.Kind == kind);
            var term = (Arg(args, "q") ?? "").Replace("ي", "ی").Replace("ك", "ک");
            if (term.Length > 0)
                q = q.Where(x => x.i.Title.Replace("ي", "ی").Replace("ك", "ک").Contains(term) ||
                                 x.i.Code.Replace("ي", "ی").Replace("ك", "ک").Contains(term));

            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(x => x.s.PriceDate)
                .ThenBy(x => x.i.Kind == "semi" ? 0 : x.i.Kind == "raw" ? 2 : 1)
                .ThenBy(x => x.i.Code)
                .Take(MaxRows)
                .Select(x => new { x.s.PriceDate, x.i.Code, x.i.Title, x.i.Kind, x.i.Unit, x.i.LastPrice, x.i.AvgPrice, x.i.IncompleteLast, x.i.IncompleteAvg })
                .ToListAsync(ct);
            return new JsonObject
            {
                ["from"] = TehranTime.ToJalali(f.Value),
                ["to"] = TehranTime.ToJalali(t!.Value),
                ["count"] = total,
                ["shown"] = rows.Count,
                ["currency"] = "ریال به ازای واحد",
                ["rows"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
                {
                    ["date"] = TehranTime.ToJalali(r.PriceDate), ["code"] = r.Code, ["title"] = r.Title,
                    ["kind"] = r.Kind switch { "raw" => "ماده‌ی اولیه", "semi" => "نیمه‌ساخته", "final" => "نهایی", _ => r.Kind },
                    ["unit"] = r.Unit, ["lastPrice"] = r.LastPrice, ["avgPrice"] = r.AvgPrice,
                    ["incomplete"] = r.IncompleteLast || r.IncompleteAvg
                }).ToArray())
            };
        }

        // ---------------------------------------------------------------- manual_prices

        private async Task<JsonObject> ManualPricesAsync(JsonObject args, CancellationToken ct)
        {
            var svc = _sp.GetRequiredService<IManualPriceService>();
            var list = await svc.ListAsync(null, ct);
            var term = (Arg(args, "q") ?? "").Replace("ي", "ی").Replace("ك", "ک");
            var activeOnly = BoolArg(args, "active_only") ?? true;
            var rows = list.Rows.Where(r => !activeOnly || r.IsActive)
                .Where(r => term.Length == 0 || r.Title.Replace("ي", "ی").Replace("ك", "ک").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                            r.Code.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return new JsonObject
            {
                ["today"] = list.Today,
                ["count"] = rows.Count,
                ["currency"] = "ریال به ازای واحد پایه",
                ["rows"] = new JsonArray(rows.Take(MaxRows).Select(r => (JsonNode)new JsonObject
                {
                    ["code"] = r.Code, ["title"] = r.Title, ["unit"] = r.Unit, ["unitPrice"] = r.UnitPrice,
                    ["effectiveFrom"] = DateOnly.TryParseExact(r.EffectiveFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ef) ? TehranTime.ToJalali(ef) : r.EffectiveFrom,
                    ["state"] = !r.IsActive ? "غیرفعال" : r.IsCurrent ? "جاری" : r.IsFuture ? "آینده" : "فعال (جایگزین‌شده)",
                    ["note"] = r.Note
                }).ToArray())
            };
        }

        // ---------------------------------------------------------------- blocked_transfers

        private async Task<JsonObject> BlockedTransfersAsync(JsonObject args, CancellationToken ct)
        {
            var (f, t, error) = Range(args, false);
            if (error != null) return Error(error);
            if (f == null) { t = Today(); f = DashboardService.JalaliMonth(t.Value).Start; }
            if (t!.Value.DayNumber - f!.Value.DayNumber + 1 > TransferInvoiceService.MaxRangeDays)
                return Error("بازه‌ی حواله‌ها حداکثر " + TransferInvoiceService.MaxRangeDays + " روز است.");
            var kind = Arg(args, "kind") ?? InvoiceKinds.Goods;
            if (!InvoiceKinds.IsValid(kind)) return Error("نوع حواله معتبر نیست.");
            var (branchId, badBranch) = BranchArg(args);
            if (badBranch) return Error(InvalidBranchMessage);

            var svc = _sp.GetRequiredService<ITransferInvoiceService>();
            var r = await svc.ListAsync(kind, f.Value, t.Value, InvoiceMethods.Avg, branchId, ct);
            if (r.Disabled != null) return new JsonObject { ["disabled"] = r.Disabled };
            var blocked = r.Rows.Where(x => x.State == TransferStates.Blocked).ToList();
            return new JsonObject
            {
                ["from"] = TehranTime.ToJalali(f.Value),
                ["to"] = TehranTime.ToJalali(t.Value),
                ["counts"] = new JsonObject { ["pending"] = r.Pending, ["blocked"] = r.Blocked, ["issued"] = r.Issued, ["internal"] = r.Internal, ["cancelled"] = r.Cancelled },
                ["blocked"] = new JsonArray(blocked.Take(MaxRows).Select(x => (JsonNode)new JsonObject
                {
                    ["referenceNo"] = x.ReferenceNo,
                    ["date"] = DateOnly.TryParseExact(x.Date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dd) ? TehranTime.ToJalali(dd) : x.Date,
                    ["destination"] = x.BranchTitle ?? x.DestinationTitle,
                    ["lineCount"] = x.LineCount,
                    ["priceMissingOnly"] = x.PriceMissingOnly,
                    ["reasons"] = new JsonArray(x.Reasons.Take(5).Select(s => (JsonNode)JsonValue.Create(s)!).ToArray())
                }).ToArray())
            };
        }

        // ---------------------------------------------------------------- sepidz_comparison

        private async Task<JsonObject> SepidzAsync(JsonObject args, CancellationToken ct)
        {
            var (f, t, error) = Range(args, false);
            if (error != null) return Error(error);
            if (f == null) { t = Today(); f = DashboardService.JalaliMonth(t.Value).Start; }
            var capError = RangeCap(f.Value, t!.Value);
            if (capError != null) return Error(capError);
            var (branchId, badBranch) = BranchArg(args);
            if (badBranch) return Error(InvalidBranchMessage);
            var svc = _sp.GetRequiredService<ISalesComparisonService>();
            var (r, err) = await svc.GetAsync(new SalesComparisonQuery
            {
                From = f.Value, To = t!.Value,
                BranchId = branchId,
                Granularity = SalesGranularity.Monthly,
                IncludeStaffMeal = BoolArg(args, "include_staff_meal") ?? false,
                IncludeCredit = true
            }, ct);
            if (r == null) return Error(err ?? "خواندن مقایسه ناموفق بود.");
            JsonObject Bucket(SalesBucket x) => new()
            {
                ["netSales"] = x.NetSales, ["shipped"] = x.Shipped, ["foodCostPct"] = x.FoodCostPct, ["invoiceCount"] = x.InvoiceCount
            };
            var o = new JsonObject
            {
                ["from"] = TehranTime.ToJalali(f.Value),
                ["to"] = TehranTime.ToJalali(t.Value),
                ["sepidzConfigured"] = r.Configured,
                ["hasSalesInRange"] = r.HasSalesInRange,
                ["lastSaleDate"] = r.LastSaleDate,
                ["currency"] = "ریال",
                ["totals"] = Bucket(r.Totals),
                ["branches"] = new JsonArray(r.Branches.Take(MaxRows).Select(x =>
                {
                    var bo = Bucket(x.Total);
                    bo["branch"] = x.Title;
                    bo["hasMapping"] = x.HasMapping;
                    return (JsonNode)bo;
                }).ToArray())
            };
            if (r.Unmapped.Count > 0)
                o["unmappedSepidzBranches"] = new JsonArray(r.Unmapped.Take(10).Select(u => (JsonNode)new JsonObject { ["title"] = u.Title, ["netSales"] = u.NetSales }).ToArray());
            return o;
        }

        // ---------------------------------------------------------------- list_branches

        private async Task<JsonObject> BranchesAsync(CancellationToken ct)
        {
            var db = _sp.GetRequiredService<AppDbContext>();
            var list = await db.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Title)
                .Select(b => new { b.Id, b.Title }).ToListAsync(ct);
            return new JsonObject
            {
                ["branches"] = new JsonArray(list.Select(b => (JsonNode)new JsonObject { ["id"] = b.Id, ["title"] = b.Title }).ToArray())
            };
        }
    }
}
