using System.Text.RegularExpressions;

namespace PricingEngineTests;

/// <summary>
/// «محاسبات فروش و انحراف مصرف» (پلن plan-ns-shemroon-branch-sales-variance-hub، ۲۰۲۶-۱۱-۲۳): بررسی متنی UI.
/// یک پیوند منو → صفحه‌ی مراحل sales-variance.html؛ دو پیوند قدیمی پنهان ولی نشانی‌ها و idها سر جایشان؛
/// گره‌های ۴، ۵، ۷، ۸ برای کاربر بدون «دسترسی انحراف مصرف» قفل؛ پیوندهای مستقیم #tab و #step-N.
/// </summary>
public class SalesVarianceHubUiTests
{
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    [Fact]
    public void Nav_OneNewItem_OldTwoHiddenButKept_ActiveOnAllThreePages()
    {
        var shell = Read("wwwroot", "shared", "js", "shell.js");
        var line = shell.Split('\n').Single(l => l.Contains("/branch/sales-variance.html"));
        Assert.Contains("key: 'sales-variance'", line);
        Assert.Contains("text: 'محاسبات فروش و انحراف مصرف'", line);
        Assert.Contains("id: 'navSalesVariance'", line);
        Assert.Contains("also: ['saleschanges', 'variance']", line);
        Assert.DoesNotContain("variance: true", line); // پیوند تازه برای همه‌ی کاربران شعبه پیداست

        // پیوندهای قدیمی: نشانی و id می‌مانند، فقط پنهان (legacy)
        var sc = shell.Split('\n').Single(l => l.Contains("href: '/branch/saleschanges.html'"));
        Assert.Contains("legacy: true", sc);
        var cv = shell.Split('\n').Single(l => l.Contains("href: '/branch/variance.html'"));
        Assert.Contains("id: 'navVariance'", cv);
        Assert.Contains("legacy: true", cv);
        Assert.Contains("' data-legacy=\"1\" hidden'", shell);
        // refreshMe پیوند legacy انحراف را دوباره پیدا نمی‌کند
        Assert.Contains("#nav a[data-variance]:not([data-legacy])", shell);

        // فعال: کلید خودش یا also؛ legacy هیچ‌وقت؛ بعد از highlightActiveNav (common.js) با microtask دوباره
        Assert.Contains("var on = !it.legacy && (key === active || (!!it.also && it.also.indexOf(active) >= 0));", shell);
        Assert.Contains("function syncNavAliases(active)", shell);
        Assert.Contains("Promise.resolve().then(function () { syncNavAliases(opts.active); })", shell);
        var common = Read("wwwroot", "branch", "js", "common.js");
        Assert.Contains("highlightActiveNav();", common);
        Assert.DoesNotContain("\r", shell);
    }

    [Fact]
    public void Landing_NodesInOrder_WithRightTargets_AdminRowHidden()
    {
        var html = Read("wwwroot", "branch", "sales-variance.html");
        Assert.Contains("<h1>محاسبات فروش و انحراف مصرف</h1>", html);
        Assert.Contains("width=device-width", html);
        Assert.Contains("initShell();", html);
        Assert.DoesNotContain("/pricing/css/app.css", html); // سبک کپی شده، نه وابسته
        Assert.Contains(".sv-flow", html);
        Assert.Contains("@media (max-width:640px)", html);
        Assert.Contains("flex-direction:column", html);

        var expected = new (string Key, string Num, string Title, string Href)[]
        {
            ("preview", "۱", "دریافت فروش و پیش‌نمایش حواله", "/branch/variance.html#step-1"),
            ("post", "۲", "ثبت حواله‌ی فروش در ERP", "/branch/variance.html#step-2"),
            ("count", "۳", "شمارش انبار", "/branch/count.html"),
            ("compute", "۴", "محاسبه‌ی انحراف", "/branch/variance.html#step-4"),
            ("close", "۵", "بستن روز", "/branch/variance.html#step-5"),
        };
        var last = -1;
        foreach (var e in expected)
        {
            var m = Regex.Match(html, "<a class=\"sv-card\" data-svcard=\"" + e.Key + "\"[^>]*>.*?</a>");
            Assert.True(m.Success, e.Key);
            Assert.True(m.Index > last, "order: " + e.Key);
            last = m.Index;
            Assert.Contains("data-href=\"" + e.Href + "\" href=\"" + e.Href + "\"", m.Value);
            Assert.Contains("<span class=\"sv-card-n\" aria-hidden=\"true\">" + e.Num + "</span>", m.Value);
            Assert.Contains("<b>" + e.Title + "</b>", m.Value);
            var locks = e.Key is "preview" or "post" or "compute" or "close";
            Assert.Equal(locks, m.Value.Contains("data-svlock=\"1\""));
        }
        Assert.Equal(4, Regex.Matches(html, "data-svlock=\"1\"").Count);
        Assert.Equal(expected.Length, Regex.Matches(html, "class=\"sv-card-n\"").Count);
        Assert.DoesNotContain("فروش و مصرف مواد", html);
        Assert.Contains("id=\"svSecSales\" href=\"/branch/saleschanges.html#sales\"", html);
        Assert.Contains("حواله‌ی فروش و انحراف", html);

        // ردیف ادمین: پیش‌فرض پنهان؛ «همه‌ی شعب» و «جمع‌بندی انحراف مصرف شعب»
        Assert.Contains("<section class=\"sv-sec\" id=\"svAdmin\" aria-labelledby=\"svSecAdmin\" hidden>", html);
        Assert.Contains("href=\"/branch/saleschanges.html#admin\"", html);
        Assert.Contains("href=\"/branch/admin-variance.html\"", html);
        Assert.DoesNotContain("\r", html);
    }

    [Fact]
    public void Landing_LocksFollowVarianceFlag_SuperAdminAlwaysOpen_LockedDoesNotNavigate()
    {
        var html = Read("wwwroot", "branch", "sales-variance.html");
        Assert.Contains("var locked = !isAdmin && canVariance !== true;", html);
        Assert.Contains("var isAdmin = role === 'SuperAdmin';", html);
        Assert.Contains("applyAccess(Session.get('role'), Session.get('canUseConsumptionVariance') === 'true');", html);
        Assert.Contains("window.addEventListener('shell:me'", html);
        Assert.Contains("applyAccess(me.role, me.canUseConsumptionVariance === true);", html);
        Assert.Contains("document.getElementById('svAdmin').hidden = !isAdmin;", html);
        Assert.Contains("document.getElementById('svLockNote').hidden = !locked;", html);
        // قفل: بدون href، ولی با صفحه‌کلید در دسترس و برچسب‌دار
        Assert.Contains("a.removeAttribute('href');", html);
        Assert.Contains("a.setAttribute('aria-disabled', 'true');", html);
        Assert.Contains("a.setAttribute('tabindex', '0');", html);
        Assert.Contains("a.setAttribute('aria-describedby', 'svLockNote');", html);
        Assert.Contains("e.target.closest('a.is-locked')", html);
        Assert.Contains("e.preventDefault();", html);
        Assert.Contains("از ادمین کل بخواهید", html);
    }

    [Fact]
    public void SalesChanges_BackLink_TabHash_IdsKept()
    {
        var html = Read("wwwroot", "branch", "saleschanges.html");
        Assert.Contains("<a class=\"sv-back\" id=\"svBackLink\" href=\"/branch/sales-variance.html\">", html);
        Assert.Contains("همه‌ی مراحل", html);
        Assert.True(html.IndexOf("id=\"svBackLink\"", StringComparison.Ordinal) < html.IndexOf("<div class=\"page-head\">", StringComparison.Ordinal));
        Assert.Contains("<title>محاسبات فروش و انحراف مصرف — محاسبات فروش", html);
        Assert.Contains("document.title = 'محاسبات فروش و انحراف مصرف — ' + document.title;", html);

        var start = html.IndexOf("function applyTabHash()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var fn = html.Substring(start, html.IndexOf("window.addEventListener('hashchange', applyTabHash);", start, StringComparison.Ordinal) - start);
        Assert.Contains("tab === 'sales' || tab === 'consumption' || tab === 'ledger' || (tab === 'admin' && isAdmin)", fn);
        Assert.Contains("switchTab(tab)", fn);
        Assert.Contains("applyTabHash();", fn);
        // بعد از تعریف isAdmin
        Assert.True(html.IndexOf("var isAdmin = localStorage.getItem('role') === 'SuperAdmin';", StringComparison.Ordinal) < start);

        foreach (var id in new[] { "tabBtnSales", "tabBtnConsumption", "tabBtnLedger", "tabBtnAdmin", "panelSales", "panelConsumption", "panelLedger", "panelAdmin", "v-saleschanges" })
            Assert.Contains("id=\"" + id + "\"", html);
        Assert.Contains("<h1>محاسبات فروش</h1>", html);
        Assert.DoesNotContain("\r", html);
    }

    [Fact]
    public void Variance_BackLink_StepAnchors_ScrollAfterStateLoads()
    {
        var html = Read("wwwroot", "branch", "variance.html");
        Assert.Contains("<a class=\"sv-back\" id=\"svBackLink\" href=\"/branch/sales-variance.html\">", html);
        Assert.Contains("<title>محاسبات فروش و انحراف مصرف — انحراف مصرف روزانه", html);
        Assert.Contains("<h1>انحراف مصرف روزانه</h1>", html);
        Assert.Contains("<h2><span class=\"step-num\">۳</span>شمارش انبار</h2>", html);
        Assert.Contains("<span class=\"flag-idle\">شمارش تأییدشده ندارد</span>", html);

        // پنج مرحله به ترتیب با id پایدار؛ id دکمه‌ها همان
        var last = -1;
        foreach (var (n, inner) in new[] { (1, "fetchBtn"), (2, "postBtn"), (3, "s4Status"), (4, "computeBtn"), (5, "closeBtn") })
        {
            var at = html.IndexOf("<div class=\"panel\" id=\"step-" + n + "\" tabindex=\"-1\">", StringComparison.Ordinal);
            Assert.True(at > last, "step-" + n);
            Assert.True(html.IndexOf("id=\"" + inner + "\"", at, StringComparison.Ordinal) > at);
            last = at;
        }

        var start = html.IndexOf("function scrollToStep()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var fn = html.Substring(start, html.IndexOf("window.addEventListener('hashchange'", start, StringComparison.Ordinal) - start);
        Assert.Contains("/^#step-([1-5])$/", fn);
        Assert.Contains("$('steps').hidden", fn); // مرحله‌ها تا پاسخ وضعیت پنهان‌اند
        Assert.Contains("scrollIntoView", fn);
        Assert.Contains("behavior: 'auto'", fn);
        Assert.Contains("render();\n        scrollToStep();", html);
        Assert.DoesNotContain("\r", html);
    }
}
