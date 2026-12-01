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

  var BRANCHES = [
    { id: 1, title: 'شمرون مرکزی', erpFacilityId: 43, isActive: true },
    { id: 2, title: 'شعبهٔ ونک', erpFacilityId: 49, isActive: true },
    { id: 3, title: 'شعبهٔ سعادت‌آباد', erpFacilityId: 47, isActive: true }
  ];

  /* دادهٔ نمونهٔ کارت «تحلیل تغییر فودکست» — ساختگی، با همان فرمول‌های سرویس
     تا جمع جزءهای پل دقیقاً برابر تغییر کل باشد. */
  var FC_DISHES = [
    { pfaId: 1, code: '1001', title: 'چلوکباب کوبیده', unit: 'پرس', q0: 4200, q1: 4410, c0: 168000, c1: 196000 },
    { pfaId: 2, code: '1002', title: 'جوجه کباب زعفرانی', unit: 'پرس', q0: 3600, q1: 3720, c0: 142000, c1: 151000 },
    { pfaId: 3, code: '1003', title: 'پیتزا مخصوص', unit: 'عدد', q0: 2800, q1: 3050, c0: 118000, c1: 134000 },
    { pfaId: 4, code: '1004', title: 'برگر دوبل', unit: 'عدد', q0: 2400, q1: 2280, c0: 96000, c1: 104000 },
    { pfaId: 5, code: '1005', title: 'سالاد فصل', unit: 'پرس', q0: 3100, q1: 3350, c0: 24000, c1: 31500 },
    { pfaId: 6, code: '1006', title: 'سوپ جو', unit: 'کاسه', q0: 1800, q1: 1720, c0: 19000, c1: 21500 },
    { pfaId: 7, code: '1007', title: 'نوشیدنی گازدار', unit: 'عدد', q0: 5200, q1: 5400, c0: 12000, c1: 14000 },
    { pfaId: 8, code: '1008', title: 'دسر روز', unit: 'عدد', q0: 1400, q1: 1620, c0: 34000, c1: 36000 },
    { pfaId: 9, code: '1009', title: 'املت ویژه', unit: 'پرس', q0: 1100, q1: 980, c0: 42000, c1: 49000 },
    { pfaId: 10, code: '1010', title: 'چای و دمنوش', unit: 'لیوان', q0: 4300, q1: 4550, c0: 6000, c1: 6800 }
  ];

  function fcChangePayload() {
    var rows = FC_DISHES.map(function (d) {
      var cost0 = d.q0 * d.c0, cost1 = d.q1 * d.c1;
      var rate = (d.c1 - d.c0) * d.q0;
      var qty = d.c0 * (d.q1 - d.q0);
      return {
        pfaId: d.pfaId, code: d.code, title: d.title, unit: d.unit,
        quantityBase: d.q0, quantityCurrent: d.q1,
        unitCostBase: d.c0, unitCostCurrent: d.c1,
        costBase: cost0, costCurrent: cost1,
        delta: cost1 - cost0, rateEffect: rate, quantityEffect: qty,
        interaction: (cost1 - cost0) - rate - qty
      };
    });

    var Q0 = rows.reduce(function (s, r) { return s + r.quantityBase; }, 0);
    var Q1 = rows.reduce(function (s, r) { return s + r.quantityCurrent; }, 0);
    var C0 = rows.reduce(function (s, r) { return s + r.costBase; }, 0);
    var C1 = rows.reduce(function (s, r) { return s + r.costCurrent; }, 0);
    // فروش خالص فرضی: قیمت فروش هر پرس حدود ۲.۶ برابر بهای مواد در دورهٔ مبنا
    var N0 = C0 * 2.6, N1 = C1 * 2.52;
    var c0 = C0 / Q0, c1 = C1 / Q1;

    var rate = 0, mix = 0, mixRate = 0;
    rows.forEach(function (r) {
      var s0 = r.quantityBase / Q0, s1 = r.quantityCurrent / Q1;
      var dC = r.unitCostCurrent - r.unitCostBase;
      rate += Q0 * s0 * dC;
      mix += Q0 * (s1 - s0) * r.unitCostBase;
      mixRate += Q0 * (s1 - s0) * dC;
    });

    var change = C1 - C0;
    var dCost = change;
    var abs = Math.abs(change) || 1;
    rows.forEach(function (r) { r.share = r.delta / abs * 100; });
    rows.sort(function (a, b) { return Math.abs(b.delta) - Math.abs(a.delta); });

    return {
      from: '', to: '', compareFrom: '', compareTo: '',
      totals: {
        quantityBase: Q0, quantityCurrent: Q1,
        coveredNetBase: N0, coveredNetCurrent: N1,
        costBase: C0, costCurrent: C1, change: change,
        changePct: change / C0 * 100,
        averageCostBase: c0, averageCostCurrent: c1,
        foodCostPctBase: C0 / N0 * 100, foodCostPctCurrent: C1 / N1 * 100,
        foodCostPctChange: C1 / N1 * 100 - C0 / N0 * 100,
        amountBridge: {
          volume: (Q1 - Q0) * c0, rate: rate, mix: mix, mixRate: mixRate,
          interaction: (Q1 - Q0) * (c1 - c0)
        },
        pctBridge: {
          costEffect: dCost / N0 * 100,
          priceEffect: C0 * (1 / N1 - 1 / N0) * 100,
          interaction: dCost * (1 / N1 - 1 / N0) * 100
        }
      },
      dishes: rows, warnings: [], newDishes: 0, removedDishes: 0
    };
  }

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
    if (url.indexOf('/api/auth/login') >= 0) {
      var body = {};
      try { body = JSON.parse((init && init.body) || '{}'); } catch (e) { }
      var m = body.module === 'branch' ? 'branch' : 'pricing';
      var who = Object.assign({}, ME, {
        module: m, token: 'demo-token',
        redirect: m === 'branch' ? 'branch/dashboard.html' : 'pricing/index.html'
      });
      return fake(who);
    }
    if (url.indexOf('/api/hifo/food-cost-change') >= 0) return fake(fcChangePayload());
    if (url.indexOf('/api/auth/branch-users') >= 0) return fake([
      { facilityId: 43, facilityName: 'شمرون مرکزی', usernames: ['admin', 'markaz'] },
      { facilityId: 49, facilityName: 'شعبهٔ ونک', usernames: ['vanak'] },
      { facilityId: 47, facilityName: 'شعبهٔ سعادت‌آباد', usernames: ['saadat'] }
    ]);
    if (url.indexOf('/api/branches') >= 0) return fake(BRANCHES);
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
