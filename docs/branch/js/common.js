/* پوسته و ابزار مشترک صفحه‌های ماژول شعبه. نشست از /shared/js/session.js (کلیدهای مشترک با قیمت‌گذاری)،
   پوسته‌ی Davur از /shared/js/shell.js، اعلان/دیالوگ از /shared/js/ui.js.
   توکن باید مال ماژول شعبه باشد؛ روی 401 فقط کلیدهای نشست پاک و به صفحه‌ی ورود مشترک (/) برگردانده می‌شود.
   پاسخ خطا ممکن است JSON یا متن ساده باشد (مثلاً 500 در Development وقتی ERP در دسترس نیست):
   apiGet/apiPost/apiDelete هرگز استثنا نمی‌دهند؛ در خطا شیء {_failed:true, status, message} برمی‌گردانند (apiFailed). */

var NETWORK_ERROR = 'ارتباط با سرور برقرار نشد.';

function requireLogin() {
    return Session.requireModule('branch');
}

function getToken() {
    return Session.token();
}

function authHeaders() {
    return {
        'Authorization': 'Bearer ' + getToken(),
        'Content-Type': 'application/json'
    };
}

/** بدنه‌ی پاسخ را امن می‌خواند: JSON اگر بود، وگرنه متن. خطا ← {_failed, status, message} (فیلدهای JSON سرور هم می‌ماند). */
async function readApiResponse(res) {
    var text = '';
    try { text = await res.text(); } catch (e) { text = ''; }
    var data = null;
    if (text) {
        try { data = JSON.parse(text); } catch (e) { data = null; }
    }
    if (res.ok) return data;
    var msg = (data && typeof data === 'object' && (data.message || data.title)) ||
        (text && text.length < 300 && !/^\s*</.test(text) ? text.trim() : '') ||
        (res.status === 403 ? 'به این بخش دسترسی ندارید.'
            : res.status >= 500 ? 'خطای سرور (' + res.status + ') — ممکن است ERP در دسترس نباشد. کمی بعد دوباره تلاش کنید.'
            : 'خطای سرور (' + res.status + ').');
    var err = (data && typeof data === 'object' && !Array.isArray(data)) ? data : {};
    err._failed = true;
    err.status = res.status;
    err.success = false;
    err.message = msg;
    return err;
}

/** نتیجه‌ی apiGet/apiPost خطا بود؟ (null = 401 و رفتن به صفحه‌ی ورود) */
function apiFailed(data) {
    return !data || data._failed === true;
}

/** پیام خطای قابل نمایش از نتیجه‌ی apiGet/apiPost (یا پیش‌فرض). */
function apiErrorMessage(data, fallback) {
    return (data && data.message) || fallback || 'عملیات ناموفق بود.';
}

async function apiRequest(method, path, body, onResponse) {
    var res;
    try {
        res = await fetch(path, {
            method: method,
            headers: authHeaders(),
            body: body === undefined ? undefined : JSON.stringify(body)
        });
    } catch (e) {
        return { _failed: true, status: 0, success: false, message: NETWORK_ERROR };
    }
    if (res.status === 401) {
        Session.toLogin();
        return null;
    }
    if (onResponse) onResponse(res);
    return readApiResponse(res);
}

async function apiGet(path, onResponse) {
    return apiRequest('GET', path, undefined, onResponse);
}

async function apiPost(path, body) {
    return apiRequest('POST', path, body === undefined ? {} : body);
}

async function apiPut(path, body) {
    return apiRequest('PUT', path, body === undefined ? {} : body);
}

async function apiDelete(path) {
    return apiRequest('DELETE', path);
}

/** ارسال فایل (multipart)؛ Content-Type را مرورگر می‌گذارد. خروجی مثل apiPost. */
async function apiUpload(path, formData) {
    var res;
    try {
        res = await fetch(path, { method: 'POST', headers: { 'Authorization': 'Bearer ' + getToken() }, body: formData });
    } catch (e) {
        return { _failed: true, status: 0, success: false, message: NETWORK_ERROR };
    }
    if (res.status === 401) {
        Session.toLogin();
        return null;
    }
    return readApiResponse(res);
}

/** دانلود فایل (اکسل) با هدر Authorization. خروجی: true اگر دانلود شد؛ خطا با اعلان نشان داده می‌شود. */
async function apiDownload(path, fallbackName) {
    var res;
    try {
        res = await fetch(path, { headers: { 'Authorization': 'Bearer ' + getToken() } });
    } catch (e) {
        notify(NETWORK_ERROR, true);
        return false;
    }
    if (res.status === 401) {
        Session.toLogin();
        return false;
    }
    if (!res.ok) {
        var err = await readApiResponse(res);
        notify(apiErrorMessage(err, 'دریافت فایل ناموفق بود.'), true);
        return false;
    }
    var name = fallbackName;
    var cd = res.headers.get('Content-Disposition') || '';
    var m = /filename\*=UTF-8''([^;]+)/i.exec(cd) || /filename="?([^";]+)"?/i.exec(cd);
    if (m) { try { name = decodeURIComponent(m[1]); } catch (e) { name = m[1]; } }
    var blob = await res.blob();
    var url = URL.createObjectURL(blob);
    var a = document.createElement('a');
    a.href = url;
    a.download = name || 'export.xlsx';
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 2000);
    return true;
}

var _lastNotify = { text: '', at: 0 };

/** اعلان Davur (جایگزین alert). همان پیام در کمتر از ۴ ثانیه دوباره نشان داده نمی‌شود (چند درخواست هم‌زمان با یک خطا). */
function notify(msg, isError) {
    var text = String(msg == null ? '' : msg), now = Date.now();
    if (text === _lastNotify.text && now - _lastNotify.at < 4000) return;
    _lastNotify = { text: text, at: now };
    if (window.UI && UI.toast) UI.toast(text, !!isError);
}

/** دیالوگ تأیید Davur (جایگزین confirm). خروجی Promise<boolean>. opts: رشته یا {title, message, confirmText, danger}. */
function confirmDialog(opts) {
    if (typeof opts === 'string') opts = { message: opts };
    return UI.confirm(opts || {});
}

function renderUserChip() {
    var elFacility = document.getElementById('sideFacilityName');
    var elUser = document.getElementById('sideUsername');
    if (elFacility) elFacility.textContent = Session.get('facilityName');
    if (elUser) elUser.textContent = Session.get('displayName') || Session.get('username');
}

/** نشان ماژول + «تغییر ماژول» + خروج را پوسته (Shell.mount) در نوار بالا می‌سازد؛ برای سازگاری نگه داشته شده. */
function renderModuleControls() {
    Session.bindModuleControls({
        badge: document.getElementById('mod-badge'),
        switchBtn: document.getElementById('switch-mod'),
        logoutBtn: document.getElementById('logout'),
        onError: function (m) { notify(m, true); }
    });
}

function bindLogout() {
    var btn = document.getElementById('logout');
    if (btn) btn.onclick = function () { Session.logout(); };
}

/** «جمع‌بندی کسری شعب» فقط ادمین کل (پوسته هم نمی‌سازد)؛ «مدیریت کاربران» با /api/auth/me (canManageUsers). */
function applyNavRoleVisibility() {
    var isAdmin = Session.get('role') === 'SuperAdmin';
    var asItem = document.getElementById('navAdminShortage');
    if (asItem) asItem.hidden = !isAdmin;
}

function highlightActiveNav() {
    var path = window.location.pathname.split('/').pop() || 'dashboard.html';
    var items = document.querySelectorAll('#nav a.nb[href]');
    items.forEach(function (a) {
        var on = a.getAttribute('href').split('/').pop() === path;
        a.classList.toggle('on', on);
        if (on) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
    });
}

/** پوسته‌ی صفحه: ورود لازم، منو و نوار بالای Davur. عنوان از h1 سرصفحه‌ی صفحه (.page-head h1). */
function initShell() {
    if (!requireLogin()) return false;
    var key = (window.location.pathname.split('/').pop() || 'dashboard.html').replace(/\.html$/, '');
    // عنوان هدر: h1 کادر صفحه، وگرنه (صفحه‌ای که کادر عنوان ندارد، مثل سفارش‌گذاری) بخش اول <title> صفحه
    var h1 = document.querySelector('.page-head h1');
    var title = h1 ? h1.textContent.trim() : (document.title || '').split('|')[0].trim();
    Shell.mount({ module: 'branch', active: key, title: title, group: 'شعبه' });
    renderUserChip();
    applyNavRoleVisibility();
    highlightActiveNav();
    return true;
}
