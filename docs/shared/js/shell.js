/* پوسته‌ی Davur برای صفحه‌های چندصفحه‌ای (ماژول شعبه و صفحه‌ی مشترک کاربران):
   منوی کناری سفید با کاشی لوگو و منوی همان ماژول، نوار بالا با نشان ماژول، «تغییر ماژول»، کاربر و خروج.
   صفحه باید <aside id="side">، <div id="scrim">، <header id="topbar"> و <div id="toast"> داشته باشد و
   Shell.mount را همزمان (قبل از DOMContentLoaded) صدا بزند تا منوی کشویی موبایل /shared/js/ui.js وصل شود.
   منوی قیمت‌گذاری اینجا فقط برای صفحه‌ی مشترک کاربران است (پیوند به /pricing/#view)؛ باید با nav در pricing/index.html هم‌خوان بماند. */
(function (w, d) {
  'use strict';
  var S = w.Session;
  // ریشهٔ سایت را از محل همین فایل حساب می‌کنیم تا مسیر لوگو هم روی دامنه و هم
  // روی میزبانی زیرمسیر (مثل پیش‌نمایش گیت‌هاب) درست باشد.
  var ROOT = (function () {
    var sc = d.currentScript;
    if (!sc) { var all = d.getElementsByTagName('script'); sc = all[all.length - 1]; }
    var src = (sc && sc.src) || '';
    var at = src.indexOf('shared/js/shell.js');
    return at >= 0 ? src.slice(0, at) : '/';
  })();
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function ic(n) { return '<i class="ti ti-' + n + '" aria-hidden="true"></i>'; }

  // منوی ماژول شعبه — role: فقط آن نقش شعبه؛ users: فقط کسی که اجازه‌ی مدیریت کاربران دارد (از /api/auth/me)
  var BRANCH_NAV = [
    { label: 'عملیات شعبه', items: [
      { href: '/branch/dashboard.html', key: 'dashboard', icon: 'layout-dashboard', text: 'داشبورد' },
      { href: '/branch/mrp.html', key: 'mrp', icon: 'package', text: 'درخواست بار خشک (MRP)' },
      { href: '/branch/order.html', key: 'order', icon: 'shopping-cart', text: 'سفارش‌گذاری' },
      { href: '/branch/staffmeal.html', key: 'staffmeal', icon: 'tools-kitchen-2', text: 'سفارش غذای پرسنلی' },
      { href: '/branch/requirement.html', key: 'requirement', icon: 'refresh', text: 'درخواست نیازمندی خودکار' },
      { href: '/branch/count.html', key: 'count', icon: 'clipboard-check', text: 'شمارش انبار - تصحیح موجودی' },
      { href: '/branch/monthly.html', key: 'monthly', icon: 'clipboard-list', text: 'انبارگردانی ماهانه' }
    ] },
    { label: 'حواله و رسید', items: [
      { href: '/branch/transfer.html', key: 'transfer', icon: 'truck-delivery', text: 'رسیدهای دریافتی' },
      { href: '/branch/issuance.html', key: 'issuance', icon: 'file-plus', text: 'ثبت حواله' }
    ] },
    { label: 'گزارش', items: [
      // «محاسبات فروش و انحراف مصرف» (۲۰۲۶-۱۱-۲۳): یک پیوند به صفحه‌ی مراحل؛ روی دو صفحه‌ی قدیمی هم (also) فعال نشان داده می‌شود
      { href: '/branch/sales-variance.html', key: 'sales-variance', icon: 'route', text: 'محاسبات فروش و انحراف مصرف', id: 'navSalesVariance', also: ['saleschanges', 'variance'] },
      // دو پیوند قدیمی: نشانی‌ها کار می‌کنند ولی در منو پنهان‌اند (legacy)
      { href: '/branch/saleschanges.html', key: 'saleschanges', icon: 'chart-line', text: 'محاسبات فروش', legacy: true },
      { href: '/branch/variance.html', key: 'variance', icon: 'scale', text: 'انحراف مصرف روزانه', id: 'navVariance', variance: true, legacy: true }
    ] },
    { label: 'مدیریت', items: [
      { href: '/users.html', key: 'users', icon: 'users', text: 'مدیریت کاربران', id: 'navUserManagement', users: true },
      { href: '/branch/admin-shortage.html', key: 'admin-shortage', icon: 'report-analytics', text: 'جمع‌بندی کسری شعب', id: 'navAdminShortage', role: 'SuperAdmin' },
      { href: '/branch/admin-variance.html', key: 'admin-variance', icon: 'chart-histogram', text: 'جمع‌بندی انحراف مصرف شعب', id: 'navAdminVariance', role: 'SuperAdmin' },
      { href: '/branch/lotsize.html', key: 'lotsize', icon: 'packages', text: 'لات سایز کالاها', id: 'navLotSize', role: 'SuperAdmin' }
    ] }
  ];
  // هم‌خوان با nav در /pricing/index.html (data-roles)
  var PRICING_NAV = [
    { label: 'داشبوردها', items: [
      { v: 'dashboard', roles: 'Admin,Finance,Warehouse,Viewer', icon: 'layout-dashboard', text: 'داشبورد' },
      { v: 'foodcost-analysis', roles: 'Admin,Finance', icon: 'chart-dots-3', text: 'پایش حاشیه سود' }] },
    { label: 'قیمت‌ها', items: [
      { v: 'pricing', roles: 'Admin,Finance', icon: 'calculator', text: 'قیمت‌گذاری روز' },
      { v: 'openings', roles: 'Admin,Finance', icon: 'clipboard-list', text: 'فی انبارگردانی' }] },
    { label: 'فاکتور شعب', items: [
      { v: 'transfers', roles: 'Admin,Finance,Warehouse', icon: 'truck-delivery', text: 'حواله انتقال و صدور فاکتور' },
      { v: 'meals', roles: 'Admin,Finance,Warehouse', icon: 'tools-kitchen-2', text: 'غذای پرسنلی' },
      { v: 'invoice', roles: 'Admin,Warehouse', icon: 'file-plus', text: 'فاکتور دستی' },
      { v: 'invoices', roles: 'Admin,Finance,Warehouse', icon: 'file-invoice', text: 'فاکتورهای صادرشده' }] },
    { label: 'گزارش', items: [
      { v: 'history', roles: 'Admin,Finance,Viewer', icon: 'history', text: 'سابقه قیمت‌ها' },
      { v: 'kardex', roles: 'Admin,Finance,Viewer', icon: 'list-search', text: 'کاردکس قیمت کالا' },
      { v: 'sales', roles: 'Admin,Finance', icon: 'chart-arrows-vertical', text: 'مقایسه فروش و بهای ارسالی' }] },
    { label: 'مدیریت', items: [
      { v: 'settings', roles: 'Admin', icon: 'settings', text: 'تنظیمات و اتصال' },
      { href: '/users.html', key: 'users', roles: 'Admin', icon: 'users', text: 'کاربران', users: true }] },
    { label: 'راهنما', items: [{ v: 'guide', roles: 'Admin,Finance,Warehouse,Viewer', icon: 'help-circle', text: 'راهنمای استفاده' }] }
  ];
  var ROLE_FA = { Admin: 'مدیر', Finance: 'مالی', Warehouse: 'انبار', Viewer: 'مشاهده‌گر', SuperAdmin: 'ادمین کل', Branch: 'کاربر شعبه' };
  var SUB = { branch: 'مدیریت شعبه', pricing: 'پنل مرکزی' };

  function navHtml(module, active) {
    var role = S.get('role');
    var groups = module === 'pricing' ? PRICING_NAV : BRANCH_NAV;
    return groups.map(function (g) {
      var items = g.items.filter(function (it) {
        if (module === 'pricing') return it.roles.split(',').indexOf(role) >= 0;
        return !it.role || it.role === role;
      }).map(function (it) {
        var href = it.href || ('/pricing/#' + it.v), key = it.key || it.v;
        var on = !it.legacy && (key === active || (!!it.also && it.also.indexOf(active) >= 0));
        // «انحراف مصرف روزانه»: ادمین کل همیشه؛ بقیه طبق canUseConsumptionVariance (اول از localStorage، بعد از /api/auth/me)
        var cvHidden = it.variance && role !== 'SuperAdmin' && S.get('canUseConsumptionVariance') !== 'true';
        return '<a class="nb' + (on ? ' on' : '') + '" href="' + esc(href) + '"' + (it.id ? ' id="' + it.id + '"' : '') +
          (it.users ? ' data-users="1" hidden' : '') + (it.variance ? ' data-variance="1"' + (cvHidden && !it.legacy ? ' hidden' : '') : '') +
          (it.legacy ? ' data-legacy="1" hidden' : '') + (it.also ? ' data-also="' + esc(it.also.join(' ')) + '"' : '') +
          (on ? ' aria-current="page"' : '') + '>' + ic(it.icon) + '<span>' + esc(it.text) + '</span></a>';
      }).join('');
      return items ? '<div class="nav-group"><div class="nav-label">' + esc(g.label) + '</div>' + items + '</div>' : '';
    }).join('');
  }

  function who() { return S.get('displayName') || S.get('username') || ''; }
  /** تاریخ امروز (تهران) برای هدر اصلی، مثل «شنبه ۱۴۰۵/۰۸/۰۲» */
  function todayFa() {
    try {
      var o = { timeZone: 'Asia/Tehran' };
      var wd = new Intl.DateTimeFormat('fa-IR', Object.assign({ weekday: 'long' }, o)).format(new Date());
      var dt = new Intl.DateTimeFormat('fa-IR-u-ca-persian', Object.assign({ year: 'numeric', month: '2-digit', day: '2-digit' }, o)).format(new Date());
      return wd + ' ' + dt.replace(/\s*ه‍?\.ش\.?\s*/, '').trim();
    } catch (e) { return ''; }
  }
  /* ماژول شعبه: نام شعبه فقط یک بار و در نشان نارنجی (session.bindModuleControls)؛ خط نقش فقط نقش است و
     نام نمایشی کاربر اگر همان نام شعبه باشد (مثل «شعبه باغ فردوس») پنهان می‌شود. */
  function branchShort() { return S.get('facilityName').replace(/^انبار\s+/, '').trim(); }
  function nameDupOfBranch(module) { var s = module === 'branch' ? branchShort() : ''; return !!s && who().indexOf(s) >= 0; }
  function roleLine(module) {
    return ROLE_FA[S.get('role')] || S.get('role') || '';
  }

  function renderSide(module, active) {
    var side = d.getElementById('side'); if (!side) return;
    side.setAttribute('aria-label', 'منوی اصلی');
    side.innerHTML =
      '<div class="brand"><span class="mark" aria-hidden="true">' + '<img class="logo-full" src="' + ROOT + 'shared/img/k365-logo.svg" alt="" width="104" height="42" decoding="async"><img class="logo-mark" src="' + ROOT + 'shared/img/k365-mark.svg" alt="" width="40" height="40" decoding="async">' + '<span class="ifb">ن</span></span>' +
      '<div class="bt"><b>نگین سلامت شمرون</b><span>' + esc(SUB[module] || '') + '</span></div>' +
      '<button type="button" class="btn sm icon x-close" id="side-close" aria-label="بستن منو">' + ic('x') + '<span class="ifb">×</span></button></div>' +
      '<nav id="nav" aria-label="صفحه‌های ' + esc(S.TITLES[module] || '') + '">' + navHtml(module, active) + '</nav>' +
      '<div class="side-foot">' +
      (module === 'branch' ? '<div class="conn"><i></i><span>' + esc(S.get('facilityName') || '') + '</span></div>' : '') +
      '<div class="side-copy">ماژول ' + esc(S.TITLES[module] || '') + '</div></div>';
  }

  function renderTop(module, opts) {
    var top = d.getElementById('topbar'); if (!top) return;
    var name = who();
    top.className = 'topbar';
    top.innerHTML =
      '<button type="button" class="btn icon menu-btn" id="menu-btn" aria-label="باز کردن منو" aria-controls="side" aria-expanded="false">' + ic('menu-2') + '<span class="ifb">☰</span></button>' +
      '<div class="tb-title"><div class="crumbs" aria-label="مسیر"><span>' + esc(opts.group || S.TITLES[module] || '') + '</span></div><b id="crumb">' + esc(opts.title || '') + '</b></div>' +
      '<span class="tb-date" id="tb-date">' + esc(todayFa()) + '</span>' +
      '<div class="tb-actions">' +
      (S.isImpersonating() ? '<button type="button" class="erp-chip off" id="shell-return" title="بازگشت به حساب مدیر">' + ic('arrow-back-up') + '<span>بازگشت به مدیر</span></button>' : '') +
      '<div class="tb-user"><span class="avatar" id="who-av" aria-hidden="true">' + esc(name.trim().charAt(0)) + '</span>' +
      '<div class="who"><b id="who"' + (nameDupOfBranch(module) ? ' hidden' : '') + '>' + esc(name) + '</b><span id="who-role">' + esc(roleLine(module)) + '</span></div>' +
      '<span class="mod-badge" id="mod-badge"></span>' +
      '<button type="button" class="btn ghost icon" id="switch-mod" hidden>' + ic('switch-horizontal') + '<span class="ifb">⇄</span></button>' +
      '<button type="button" class="btn ghost icon" id="logout" title="خروج از حساب" aria-label="خروج از حساب">' + ic('logout') + '<span class="ifb">خروج</span></button>' +
      '</div></div>';
  }

  function toast(m, err) { if (w.UI && w.UI.toast) w.UI.toast(m, err); }

  /** پیوند منو با data-also (مثل «محاسبات فروش و انحراف مصرف») روی صفحه‌های هم‌خانواده هم فعال می‌ماند؛
      پیوندهای legacy (پنهان) هیچ‌وقت فعال نیستند. بعد از highlightActiveNav (branch/js/common.js) هم دوباره اجرا می‌شود. */
  function syncNavAliases(active) {
    Array.prototype.forEach.call(d.querySelectorAll('#nav a[data-legacy]'), function (a) { a.classList.remove('on'); a.removeAttribute('aria-current'); });
    Array.prototype.forEach.call(d.querySelectorAll('#nav a[data-also]'), function (a) {
      if ((a.getAttribute('data-also') || '').split(' ').indexOf(active) < 0) return;
      a.classList.add('on'); a.setAttribute('aria-current', 'page');
    });
  }

  /** opts: {module?, active, title, group?} — module پیش‌فرض: ماژول نشست فعلی. */
  function mount(opts) {
    opts = opts || {};
    var module = opts.module || S.module();
    renderSide(module, opts.active);
    // initShell صفحه‌های شعبه بعد از mount، highlightActiveNav را همزمان صدا می‌زند؛ این microtask بعد از آن اجرا می‌شود
    if (module === 'branch' && w.Promise) w.Promise.resolve().then(function () { syncNavAliases(opts.active); });
    renderTop(module, opts);
    if (opts.title) d.title = opts.title + ' | نگین سلامت شمرون';
    S.bindModuleControls({ badge: d.getElementById('mod-badge'), switchBtn: d.getElementById('switch-mod'), logoutBtn: d.getElementById('logout'), onError: function (m) { toast(m, 1); } });
    var ret = d.getElementById('shell-return');
    if (ret) ret.onclick = async function () {
      ret.disabled = true;
      if (await S.returnToAdmin()) w.location.href = '/users.html';
      ret.disabled = false;
    };
    refreshMe(module);
  }

  /** نام، نقش و اجازه‌ی «مدیریت کاربران» از سرور (منبع اصلی؛ localStorage فقط برای نمایش اولیه). */
  async function refreshMe(module) {
    var res;
    try { res = await fetch('/api/auth/me', { headers: { 'Authorization': 'Bearer ' + S.token() } }); } catch (e) { return; }
    if (res.status === 401) { S.toLogin(); return; }
    if (!res.ok) return;
    var me = null;
    try { me = await res.json(); } catch (e) { return; }
    if (!me) return;
    S.save({ username: me.username, displayName: me.displayName, role: me.role, modules: me.modules, facilityId: me.facilityId, facilityName: me.facilityName, canEditReceipts: me.canEditReceipts === true, canUseConsumptionVariance: me.canUseConsumptionVariance === true });
    var name = who();
    var el = d.getElementById('who'); if (el) { el.textContent = name; el.hidden = nameDupOfBranch(module); }
    el = d.getElementById('who-av'); if (el) el.textContent = name.trim().charAt(0);
    el = d.getElementById('who-role'); if (el) el.textContent = roleLine(module);
    Array.prototype.forEach.call(d.querySelectorAll('#nav a[data-users]'), function (a) { a.hidden = !me.canManageUsers; });
    Array.prototype.forEach.call(d.querySelectorAll('#nav a[data-variance]:not([data-legacy])'), function (a) { a.hidden = me.canUseConsumptionVariance !== true; });
    S.bindModuleControls({ badge: d.getElementById('mod-badge'), switchBtn: d.getElementById('switch-mod'), onError: function (m) { toast(m, 1); } });
    w.dispatchEvent(new CustomEvent('shell:me', { detail: me }));
  }

  w.Shell = { mount: mount, refreshMe: refreshMe, esc: esc, icon: ic, ROLE_FA: ROLE_FA, todayFa: todayFa, syncNavAliases: syncNavAliases };
})(window, document);
