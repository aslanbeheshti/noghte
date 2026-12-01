using System.Text.RegularExpressions;

namespace PricingEngineTests;

/// <summary>
/// پلن plan-ns-shemroon-pricing-ui-declutter.md: منوی تاشو و فقط‌آیکن، راهنماهای پشت «؟»، داشبورد قابل سفارشی‌سازی.
/// فقط ظاهر؛ همه‌ی صفحه‌های قبلی با همان data-v / data-roles باید بمانند.
/// </summary>
public class PricingUiDeclutterTests
{
    private static readonly string[] OriginalViews =
    {
        "dashboard", "pricing", "hifo", "openings", "manualprices", "transfers", "meals", "invoice", "invoices",
        "history", "kardex", "sales", "settings", "users", "guide"
    };

    [Fact]
    public void Sidebar_AllOriginalItemsKept_GroupsCollapsible_BaseCollapsedByDefault()
    {
        var html = Read("wwwroot", "pricing", "index.html");
        foreach (var v in OriginalViews)
            Assert.Single(Regex.Matches(html, "<button data-v=\"" + v + "\" data-roles=\"[A-Za-z,]+\" hidden>"));
        foreach (var g in new[] { "prices", "invoices", "reports", "base" })
        {
            Assert.Contains("data-ng=\"" + g + "\"", html);
            Assert.Matches("class=\"nav-label nav-gh\" id=\"ng-" + g + "-h\" aria-expanded=\"(true|false)\" aria-controls=\"ng-" + g + "\"", html);
            Assert.Contains("<div class=\"nav-items\" id=\"ng-" + g + "\" role=\"group\"", html);
        }
        Assert.Contains("id=\"ng-base-h\" aria-expanded=\"false\"", html);
        Assert.Contains("id=\"ng-base\" role=\"group\" aria-labelledby=\"ng-base-h\" hidden>", html);
        Assert.Contains("داده‌های پایه و تنظیمات", html);
        Assert.Contains("id=\"side-compact\"", html);
        // عضویت و ترتیب هر گروه (بخش هر گروه تا شروع گروه بعدی؛ مستقل از عناصر تودرتو)
        Assert.Equal(new[] { "pricing", "hifo" }, GroupItems(html, "prices"));
        Assert.Equal(new[] { "transfers", "meals", "invoice", "invoices" }, GroupItems(html, "invoices"));
        Assert.Equal(new[] { "history", "kardex", "sales", "chsales", "erpstatus" }, GroupItems(html, "reports"));
        Assert.Equal(new[] { "openings", "manualprices", "settings", "users" }, GroupItems(html, "base"));
    }

    [Fact]
    public void AppJs_NavSelectorsSkipGroupHeaders_PrefsPerUserInTryCatchedStorage()
    {
        var js = Read("wwwroot", "pricing", "js", "app.js");
        // سرگروه‌ها هم button‌اند: هر انتخابگر منو باید فقط دکمه‌های صفحه (data-v) را بگیرد
        Assert.DoesNotMatch(@"#nav button(?!\[data-v\])", js);
        Assert.Contains("$$('#nav button[data-v]')", js);
        Assert.Contains("e.target.closest('#nav button[data-v]')", js);
        // ترجیحات هر کاربر: base + '.' + username؛ کلید سراسری قدیمی فقط برای انتقال یک‌باره
        Assert.Contains("var key = base + '.' + uiUser()", js);
        Assert.Contains("uiUserGet('ui.nav.groups')", js);
        Assert.Contains("uiUserGet('ui.nav.compact')", js);
        Assert.Contains("uiUserGet('ui.hints')", js);
        Assert.DoesNotContain("uiSet('ui.nav", js);
        Assert.DoesNotContain("uiSet('ui.hints'", js);
        Assert.Contains("'ui.dash.'", js);
        Assert.Contains("function uiGet(k, def) { try {", js);
        Assert.Contains("function uiSet(k, v) { try {", js);
        // صفحه‌ی فعال در گروه بسته → گروه باز
        Assert.Contains("if (gi && gi.hidden) navSetGroup(gi.closest('.nav-group'), true);", js);
    }

    [Fact]
    public void Hints_ToggleAndGlobalSwitch_TextNeverRemoved()
    {
        var html = Read("wwwroot", "pricing", "index.html");
        var js = Read("wwwroot", "pricing", "js", "app.js");
        Assert.Contains("id=\"top-hints\"", html);
        Assert.Contains("نمایش همه‌ی راهنماها", html);
        Assert.Contains("new MutationObserver(", js);
        Assert.Contains("characterData: true", js);
        Assert.Contains("var HX_MAX = 90;", js);
        Assert.Contains("b.className = 'hx-t'", js);
        Assert.Contains("b.hidden = !ids.length;", js);
        // متن راهنما فقط پنهان می‌شود (کلاس)، هرگز حذف/بازنویسی نمی‌شود
        var body = Slice(js, "function hxEval(", "function hxPrune(");
        Assert.DoesNotContain("p.textContent =", body);
        Assert.DoesNotContain("p.innerHTML", body);
        Assert.DoesNotContain("p.remove(", body);
        // تعداد p.hint / p.sub / p.note ثابت index.html کم نشده (پایه‌ی پیش از این پلن: ۵۹)
        Assert.True(Regex.Matches(html, "<p class=\"[^\"]*\\b(hint|sub|note)\\b").Count >= 59);
    }

    [Fact]
    public void Dashboard_CardsKeyed_DefaultsAndLazyLoad()
    {
        var html = Read("wwwroot", "pricing", "index.html");
        var js = Read("wwwroot", "pricing", "js", "app.js");
        Assert.Contains("id=\"dk-panel\" hidden", html);
        Assert.Contains("سفارشی‌سازی داشبورد", html);
        Assert.Contains("بازگشت به پیش‌فرض", html);
        Assert.Contains("data-dk=\"kpis\" id=\"d-kpis\"", html);
        Assert.Contains("data-dk=\"sales\" id=\"d-sales\" hidden", html);
        Assert.Contains("data-dk=\"cost\" id=\"d-cost\" hidden", html);
        foreach (var k in new[] { "range", "invtrend", "share", "prices", "recent", "warn" })
            Assert.Contains("data-dk=\"" + k + "\"", js);
        Assert.Contains("var DK_DEF_ON = { kpis: true, invtrend: true, sales: true, cost: true };", js);
        // کارت پنهان هیچ درخواستی نمی‌فرستد: نگهبان داخل همان تابع و پیش از درخواست
        foreach (var (fn, guard, fetch) in new[]
        {
            ("async function loadDashSales(", "if (!dkOn('sales')) return;", "'/api/sales-comparison?' + q"),
            ("async function loadDashCost(", "if (!dkOn('cost')) return;", "'/api/hifo/cost-trend?' + q")
        })
        {
            var body = Slice(js, fn, "\n  }\n");
            var g = body.IndexOf(guard, StringComparison.Ordinal);
            var f = body.IndexOf(fetch, StringComparison.Ordinal);
            Assert.True(g >= 0, fn + " guard");
            Assert.True(f >= 0, fn + " fetch");
            Assert.True(g < f, fn);
        }
    }

    private static string[] GroupItems(string html, string group)
    {
        var b = html.IndexOf("data-ng=\"" + group + "\"", StringComparison.Ordinal);
        Assert.True(b >= 0, group);
        var end = html.IndexOf("</nav>", b, StringComparison.Ordinal);
        var next = html.IndexOf("<div class=\"nav-group", b + 1, StringComparison.Ordinal);
        if (next < 0 || next > end) next = end;
        return Regex.Matches(html[b..next], "<button data-v=\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToArray();
    }

    private static string Slice(string text, string start, string end)
    {
        var i = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(i >= 0, start);
        var j = text.IndexOf(end, i, StringComparison.Ordinal);
        Assert.True(j > i, end);
        return text[i..j];
    }

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
