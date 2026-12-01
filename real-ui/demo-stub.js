/* لایهٔ نمایش استاتیک رابط واقعی شمرون.
   هدف: دیدن پوسته، چیدمان و طراحی بدون بک‌اند.
   - نشست را در localStorage می‌سازد تا صفحات به صفحهٔ ورود نپرند.
   - درخواست‌های /api/* را با پاسخ خالی ولی خوش‌شکل جواب می‌دهد تا جدول‌ها خالی رندر شوند.
   هیچ دادهٔ واقعی، هیچ رمز و هیچ توکن معتبری در این فایل نیست. */
(function (w) {
  'use strict';

  var MOD = w.location.pathname.indexOf('/pricing/') >= 0 ? 'pricing' : 'branch';

  try {
    localStorage.setItem('token', 'demo-token');
    localStorage.setItem('module', MOD);
    localStorage.setItem('modules', JSON.stringify(['pricing', 'branch']));
    localStorage.setItem('username', 'demo');
    localStorage.setItem('displayName', 'کاربر نمونه');
    localStorage.setItem('role', 'Admin');
    localStorage.setItem('facilityId', '43');
    localStorage.setItem('facilityName', 'شمرون مرکزی');
    localStorage.setItem('canEditReceipts', 'true');
    localStorage.setItem('canUseConsumptionVariance', 'true');
  } catch (e) { }

  function emptyBlock() {
    return {
      facilities: [], branches: [], items: [], rows: [], notes: [], warnings: [],
      errors: [], days: [], lines: [], groups: [], channels: [], dishes: [], products: [],
      totals: {}, kpis: {}, summary: {}, meta: {}, series: []
    };
  }

  function payload() {
    var p = emptyBlock();
    p.data = emptyBlock();
    p.data.totals = {};
    p.success = true;
    p.ok = true;
    p.currency = 'ریال';
    p.currencyDivisor = 1;
    p.from = '';
    p.to = '';
    p.message = '';
    return p;
  }

  var ME = {
    username: 'demo', displayName: 'کاربر نمونه', role: 'Admin',
    module: MOD, modules: ['pricing', 'branch'],
    facilityId: 43, facilityName: 'شمرون مرکزی',
    canEditReceipts: true, canUseConsumptionVariance: true,
    token: 'demo-token', success: true
  };

  function fake(body) {
    var text = JSON.stringify(body);
    return Promise.resolve({
      ok: true, status: 200, statusText: 'OK', url: '',
      headers: { get: function () { return 'application/json'; } },
      json: function () { return Promise.resolve(body); },
      text: function () { return Promise.resolve(text); },
      clone: function () { return fake(body); }
    });
  }

  var orig = w.fetch ? w.fetch.bind(w) : null;

  w.fetch = function (input, init) {
    var url = typeof input === 'string' ? input : (input && input.url) || '';
    if (url.indexOf('/api/auth/me') >= 0) return fake(ME);
    if (url.indexOf('/api/auth/logout') >= 0) return fake({ success: true });
    if (url.indexOf('/api/') >= 0) return fake(payload());
    return orig ? orig(input, init) : fake(payload());
  };

  // نوار هشدار ثابت تا کسی این صفحه را با نسخهٔ واقعی اشتباه نگیرد.
  w.addEventListener('DOMContentLoaded', function () {
    var bar = document.createElement('div');
    bar.setAttribute('style', [
      'position:fixed', 'inset-inline:0', 'bottom:0', 'z-index:99999',
      'background:#78350f', 'color:#fef3c7', 'font:600 12.5px/1.9 system-ui,sans-serif',
      'text-align:center', 'padding:5px 12px', 'direction:rtl'
    ].join(';'));
    bar.textContent = 'نمای استاتیک رابط واقعی — بدون سرور و بدون دادهٔ واقعی؛ جدول‌ها خالی‌اند.';
    document.body.appendChild(bar);
    document.body.style.paddingBottom = '34px';
  });
})(window);
