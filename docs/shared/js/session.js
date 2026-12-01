/* نشست مشترک هر دو ماژول (قیمت‌گذاری و شعبه): یک مجموعه کلید localStorage، بدون هیچ داده‌ی کسب‌وکاری.
   هر توکن به یک ماژول بسته است؛ صفحه‌ها با requireModule() مطمئن می‌شوند توکن همان ماژول را دارند.
   خروج فقط کلیدهای خودش را پاک می‌کند (هرگز localStorage.clear()). */
(function (w) {
  'use strict';
  var KEYS = ['token', 'module', 'modules', 'username', 'displayName', 'role', 'facilityId', 'facilityName', 'adminToken', 'canEditReceipts', 'canUseConsumptionVariance'];
  var LEGACY_KEYS = ['adminUsername']; // کلید قدیمی اپ شعبه؛ فقط پاک می‌شود
  var LAST_MODULE = 'loginModule';      // آخرین انتخاب صفحه‌ی ورود (بعد از خروج هم می‌ماند)
  var TITLES = { pricing: 'پنل مرکزی', branch: 'شعبه' };
  var HOME = { pricing: '/pricing/', branch: '/branch/dashboard.html' };

  function get(k) { try { return localStorage.getItem(k) || ''; } catch (e) { return ''; } }
  function set(k, v) { try { if (v == null || v === '') localStorage.removeItem(k); else localStorage.setItem(k, String(v)); } catch (e) { } }

  function token() { return get('token'); }
  function module() { return get('module'); }
  function modules() {
    try { var m = JSON.parse(get('modules') || '[]'); return Array.isArray(m) ? m : []; } catch (e) { return []; }
  }
  function isImpersonating() { return !!get('adminToken'); }

  /** پاسخ login / switch-module / me را ذخیره می‌کند. فقط فیلدهای موجود در s نوشته می‌شوند (ادغام). */
  function save(s) {
    if (!s) return;
    if ('token' in s) set('token', s.token);
    if ('module' in s) set('module', s.module);
    if ('modules' in s) set('modules', JSON.stringify(s.modules || []));
    if ('username' in s) set('username', s.username);
    if ('displayName' in s) set('displayName', s.displayName);
    if ('role' in s) set('role', s.role);
    if ('facilityId' in s) set('facilityId', s.facilityId == null ? '' : s.facilityId);
    if ('facilityName' in s) set('facilityName', s.facilityName);
    // «ثبت اصلاحات رسید» (فقط از /api/auth/me)؛ توکن تازه بدون این فیلد = نامعلوم تا پاسخ me
    if ('canEditReceipts' in s) set('canEditReceipts', s.canEditReceipts === true ? 'true' : 'false');
    else if ('token' in s) set('canEditReceipts', '');
    // «دسترسی انحراف مصرف» (فقط از /api/auth/me)؛ همان قاعده
    if ('canUseConsumptionVariance' in s) set('canUseConsumptionVariance', s.canUseConsumptionVariance === true ? 'true' : 'false');
    else if ('token' in s) set('canUseConsumptionVariance', '');
  }

  function clear() { try { KEYS.concat(LEGACY_KEYS).forEach(function (k) { localStorage.removeItem(k); }); } catch (e) { } }

  function toLogin() { clear(); w.location.href = '/'; }

  /** صفحه‌ی ماژول m: بدون توکن → ورود؛ توکن ماژول دیگر → صفحه‌ی همان ماژول. خروجی: آیا ادامه بدهد. */
  function requireModule(m) {
    /* نسخهٔ استاتیک: هیچ صفحه‌ای به ماژول دیگر یا صفحهٔ ورود نمی‌پرد. */
    if (w.__DEMO_STATIC__ !== false) return true;
    if (!token() || !module()) { toLogin(); return false; }
    if (module() !== m) { w.location.replace(HOME[module()] || '/'); return false; }
    return true;
  }

  async function post(path, body, tok) {
    var res = await fetch(path, {
      method: 'POST',
      headers: { 'Authorization': 'Bearer ' + (tok || token()), 'Content-Type': 'application/json' },
      body: JSON.stringify(body || {})
    });
    var data = null;
    try { data = await res.json(); } catch (e) { }
    return { ok: res.ok, status: res.status, data: data };
  }

  /** خروج: نشست فعلی (و نشست ادمین در حالت «به‌جای کاربر») در سرور باطل می‌شود، بعد فقط کلیدهای خودمان پاک می‌شوند. */
  async function logout() {
    var toks = [token(), get('adminToken')].filter(Boolean);
    for (var i = 0; i < toks.length; i++) { try { await post('/api/auth/logout', {}, toks[i]); } catch (e) { } }
    toLogin();
  }

  /** رفتن به ماژول دیگر بدون رمز (توکن تازه، توکن فعلی باطل). در حالت «به‌جای کاربر» ممکن نیست. */
  async function switchModule(target) {
    var cur = module();
    target = target || modules().filter(function (m) { return m !== cur; })[0];
    if (!target) return { ok: false, message: 'ماژول دیگری در دسترس نیست.' };
    if (isImpersonating()) return { ok: false, message: 'در حالت «ورود به‌جای کاربر» تغییر ماژول ممکن نیست.' };
    var r;
    try { r = await post('/api/auth/switch-module', { module: target }); }
    catch (e) { return { ok: false, message: 'ارتباط با سرور برقرار نشد.' }; }
    if (r.status === 401) { toLogin(); return { ok: false }; }
    if (!r.ok || !r.data) return { ok: false, message: (r.data && r.data.message) || 'تغییر ماژول ناموفق بود.' };
    save(r.data);
    set(LAST_MODULE, r.data.module);
    w.location.href = r.data.redirect || HOME[r.data.module] || '/';
    return { ok: true };
  }

  /** ورود به‌جای کاربر شعبه (پاسخ /api/admin/users/{id}/impersonate): توکن ادمین در adminToken نگه داشته می‌شود. */
  function startImpersonation(result) {
    if (!get('adminToken')) set('adminToken', token());
    save({
      token: result.token, module: 'branch', modules: ['branch'],
      username: result.username, displayName: result.displayName || result.username,
      role: result.role, facilityId: result.facilityId, facilityName: result.facilityName
    });
  }

  /** بازگشت به حساب ادمین: نشست «به‌جای کاربر» باطل، توکن ادمین برمی‌گردد و اطلاعاتش از /api/auth/me خوانده می‌شود. */
  async function returnToAdmin() {
    var adminToken = get('adminToken');
    if (!adminToken) return false;
    try { await post('/api/auth/logout', {}); } catch (e) { }
    set('token', adminToken);
    set('adminToken', '');
    try {
      var res = await fetch('/api/auth/me', { headers: { 'Authorization': 'Bearer ' + adminToken } });
      if (res.status === 401) { toLogin(); return false; }
      if (res.ok) save(await res.json());
    } catch (e) { }
    return true;
  }

  /** نشان ماژول + «تغییر ماژول» (فقط اگر بیش از یک ماژول) + خروج، در هر دو پوسته. */
  function bindModuleControls(opts) {
    opts = opts || {};
    if (opts.badge) {
      // ماژول شعبه: نام شعبه‌ی کاربر (بدون پیشوند «انبار ») در نشان نارنجی هدر؛ تنها جایی که نام شعبه نمایش داده می‌شود
      var fac = module() === 'branch' ? get('facilityName').replace(/^انبار\s+/, '').trim() : '';
      // پنل مرکزی: نام ماژول همین حالا در سربرگ منوی کناری هست؛ در هدر تکرار نمی‌شود (نشان خالی = پنهان)
      opts.badge.textContent = module() === 'branch' ? fac : '';
      opts.badge.title = 'ماژول فعلی: ' + (TITLES[module()] || '') + (fac ? ' — ' + fac : '');
    }
    if (opts.switchBtn) {
      var others = modules().filter(function (m) { return m !== module(); });
      var can = others.length > 0 && !isImpersonating();
      opts.switchBtn.hidden = !can;
      if (can) {
        var label = 'رفتن به ' + (TITLES[others[0]] || '');
        opts.switchBtn.title = label;
        opts.switchBtn.setAttribute('aria-label', label);
        opts.switchBtn.onclick = async function () {
          opts.switchBtn.disabled = true;
          var r = await switchModule(others[0]);
          opts.switchBtn.disabled = false;
          if (!r.ok && r.message) (opts.onError || alert)(r.message);
        };
      }
    }
    if (opts.logoutBtn) opts.logoutBtn.onclick = function (e) { if (e) e.preventDefault(); logout(); };
  }

  w.Session = {
    KEYS: KEYS, TITLES: TITLES, HOME: HOME, LAST_MODULE: LAST_MODULE,
    get: get, set: set, token: token, module: module, modules: modules, isImpersonating: isImpersonating,
    save: save, clear: clear, toLogin: toLogin, requireModule: requireModule,
    logout: logout, switchModule: switchModule,
    startImpersonation: startImpersonation, returnToAdmin: returnToAdmin,
    bindModuleControls: bindModuleControls
  };
})(window);
