/* لایهٔ نمایش استاتیک سامانهٔ شمرون — دادهٔ نمونه برای دیدن دیزاین.
   هیچ دادهٔ واقعی، رمز یا توکن معتبری در این فایل نیست؛ همه‌ی اعداد ساختگی‌اند.
   شکل پاسخ‌ها همان DTOهای سرور است تا چیزی که می‌بینی با نسخهٔ واقعی یکی باشد. */
(function (w) {
  'use strict';
  var MOD = w.location.pathname.indexOf('/branch/') >= 0 ? 'branch' : 'pricing';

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
    localStorage.setItem('loginModule', 'pricing');
  } catch (e) { }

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

  var TODAY = '2026-12-01';
  var BASE_FROM = '2026-10-23', BASE_TO = '2026-11-21';
  var CUR_FROM = '2026-11-22', CUR_TO = '2026-12-20';

  function iso(y, m, d) { return y + '-' + (m < 10 ? '0' : '') + m + '-' + (d < 10 ? '0' : '') + d; }
  function dayList(from, to, n) {
    var out = [], d = new Date(from + 'T00:00:00Z'), end = new Date(to + 'T00:00:00Z');
    while (d <= end && out.length < n) { out.push(d.toISOString().slice(0, 10)); d.setUTCDate(d.getUTCDate() + 1); }
    return out;
  }

  /* ---------- داشبورد تحلیل تغییر فودکاست ---------- */
  function metrics(o) {
    // درصدها و مارجین از مبالغ محاسبه می‌شوند تا اعداد صفحه با هم بخوانند.
    var r2 = function (v) { return Math.round(v * 100) / 100; };
    var margin = o.margin != null ? o.margin : o.coveredNet - o.foodCost - o.packagingCost;
    return {
      netSales: o.netSales, coveredNet: o.coveredNet,
      quantity: o.quantity, coveredQuantity: o.coveredQuantity,
      foodCost: o.foodCost, packagingCost: o.packagingCost,
      foodCostPct: o.coveredNet > 0 ? r2((o.foodCost + o.packagingCost) / o.coveredNet * 100) : null,
      margin: margin,
      coveragePct: o.netSales > 0 ? r2(o.coveredNet / o.netSales * 100) : null
    };
  }

  function period(from, to, m, channels) {
    return Object.assign({ from: from, to: to, channels: channels }, metrics(m));
  }

  function segmentTrend() {
    var out = [];
    var days = dayList(CUR_FROM, TODAY, 10);
    var branches = [
      { key: '1', label: 'شمرون مرکزی', share: 0.42 },
      { key: '2', label: 'شعبه ونک', share: 0.33 },
      { key: '3', label: 'شعبه سعادت‌آباد', share: 0.25 }
    ];
    var brands = [
      { key: '1', label: 'نگین سلامت شمرون', share: 0.7 },
      { key: '2', label: 'فست‌فود شمرون', share: 0.3 }
    ];
    days.forEach(function (d, i) {
      var total = 96_000_000 + i * 2_100_000;
      var qty = 640 + i * 12;
      branches.forEach(function (b) {
        out.push({ date: d, scope: 'branch', key: b.key, label: b.label,
          quantity: Math.round(qty * b.share), netSales: Math.round(total * b.share) });
      });
      brands.forEach(function (b) {
        out.push({ date: d, scope: 'brand', key: b.key, label: b.label,
          quantity: Math.round(qty * b.share), netSales: Math.round(total * b.share) });
      });
    });
    return out;
  }

  function analysisPayload() {
    var base = period(BASE_FROM, BASE_TO,
      { netSales: 1_150_000_000, coveredNet: 1_045_000_000, quantity: 5_500, coveredQuantity: 5_180,
        foodCost: 418_000_000, packagingCost: 22_000_000, foodCostPct: 40.0, margin: 605_000_000, coveragePct: 90.9 },
      [
        period(BASE_FROM, BASE_TO,
          { netSales: 735_000_000, coveredNet: 668_000_000, quantity: 3_520, coveredQuantity: 3_310,
            foodCost: 268_000_000, packagingCost: 13_000_000, foodCostPct: 40.1, margin: 387_000_000, coveragePct: 90.9 },
          []),
        period(BASE_FROM, BASE_TO,
          { netSales: 415_000_000, coveredNet: 377_000_000, quantity: 1_980, coveredQuantity: 1_870,
            foodCost: 150_000_000, packagingCost: 9_000_000, foodCostPct: 39.8, margin: 218_000_000, coveragePct: 90.8 },
          [])
      ]);

    var current = period(CUR_FROM, CUR_TO,
      { netSales: 1_300_000_000, coveredNet: 1_248_000_000, quantity: 6_000, coveredQuantity: 5_880,
        foodCost: 602_000_000, packagingCost: 28_000_000, foodCostPct: 48.2, margin: 618_000_000, coveragePct: 96.0 },
      [
        period(CUR_FROM, CUR_TO,
          { netSales: 832_000_000, coveredNet: 798_000_000, quantity: 3_840, coveredQuantity: 3_760,
            foodCost: 392_000_000, packagingCost: 17_000_000, foodCostPct: 49.1, margin: 389_000_000, coveragePct: 95.9 },
          []),
        period(CUR_FROM, CUR_TO,
          { netSales: 468_000_000, coveredNet: 450_000_000, quantity: 2_160, coveredQuantity: 2_120,
            foodCost: 210_000_000, packagingCost: 11_000_000, foodCostPct: 46.7, margin: 229_000_000, coveragePct: 96.2 },
          [])
      ]);

    // دو کانال در هر دوره، با کلید و برچسب
    base.channels[0].channelKey = '2'; base.channels[0].channelLabel = 'سالن';
    base.channels[1].channelKey = '1'; base.channels[1].channelLabel = 'اسنپ‌فود';
    current.channels[0].channelKey = '2'; current.channels[0].channelLabel = 'سالن';
    current.channels[1].channelKey = '1'; current.channels[1].channelLabel = 'اسنپ‌فود';

    var ds = dayList(CUR_FROM, TODAY, 10);
    var trend = [];
    ds.forEach(function (d, i) {
      var snap = 62_000_000 + i * 1_400_000, snapCov = 59_000_000 + i * 1_350_000;
      var snapFood = 29_000_000 + i * 900_000, snapPack = 1_300_000;
      trend.push({ date: d, channelKey: '1', channelLabel: 'اسنپ‌فود',
        netSales: snap, coveredNet: snapCov, coveredQuantity: 288 + i * 6,
        foodCost: snapFood, packagingCost: snapPack,
        foodCostPct: Math.round((snapFood + snapPack) / snapCov * 1000) / 10 });
      var hall = 34_000_000 + i * 700_000, hallCov = 32_600_000 + i * 670_000;
      var hallFood = 15_200_000 + i * 460_000, hallPack = 800_000;
      trend.push({ date: d, channelKey: '2', channelLabel: 'سالن',
        netSales: hall, coveredNet: hallCov, coveredQuantity: 156 + i * 3,
        foodCost: hallFood, packagingCost: hallPack,
        foodCostPct: Math.round((hallFood + hallPack) / hallCov * 1000) / 10 });
    });
    var bds = dayList(BASE_FROM, BASE_FROM, 10);
    bds.forEach(function (d, i) {
      var bsnap = 54_000_000 + i * 1_100_000, bsnapCov = 49_000_000 + i * 1_000_000;
      var bsnapFood = 19_700_000 + i * 420_000, bsnapPack = 1_000_000;
      trend.unshift({ date: d, channelKey: '1', channelLabel: 'اسنپ‌فود',
        netSales: bsnap, coveredNet: bsnapCov, coveredQuantity: 262 + i * 5,
        foodCost: bsnapFood, packagingCost: bsnapPack,
        foodCostPct: Math.round((bsnapFood + bsnapPack) / bsnapCov * 1000) / 10 });
      var bhall = 30_000_000 + i * 600_000, bhallCov = 27_400_000 + i * 550_000;
      var bhallFood = 10_900_000 + i * 220_000, bhallPack = 700_000;
      trend.unshift({ date: d, channelKey: '2', channelLabel: 'سالن',
        netSales: bhall, coveredNet: bhallCov, coveredQuantity: 141 + i * 2,
        foodCost: bhallFood, packagingCost: bhallPack,
        foodCostPct: Math.round((bhallFood + bhallPack) / bhallCov * 1000) / 10 });
    });

    var ingredients = [
      { productId: 1, code: '2001', title: 'گوشت چرخ‌کرده', unit: 'کیلوگرم', packaging: false,
        normPct: 4.8, ratePct: 3.1, normCost: 31_200_000, rateCost: 20_100_000,
        dishes: [
          { pfaId: 1, title: 'چلوکباب کوبیده', channelKey: '2', channelLabel: 'سالن',
            baseNorm: 0.142, currentNorm: 0.161, baseRate: 3_950_000, currentRate: 4_680_000, normPct: 2.9, ratePct: 2.1 },
          { pfaId: 2, title: 'برگر دوبل', channelKey: '1', channelLabel: 'اسنپ‌فود',
            baseNorm: 0.104, currentNorm: 0.118, baseRate: 3_950_000, currentRate: 4_680_000, normPct: 1.9, ratePct: 1.0 }
        ] },
      { productId: 2, code: '2002', title: 'پنیر پیتزا', unit: 'کیلوگرم', packaging: false,
        normPct: 1.6, ratePct: 0.9, normCost: 10_400_000, rateCost: 5_800_000,
        dishes: [
          { pfaId: 3, title: 'پیتزا مخصوص', channelKey: '1', channelLabel: 'اسنپ‌فود',
            baseNorm: 0.083, currentNorm: 0.091, baseRate: 1_820_000, currentRate: 1_960_000, normPct: 1.6, ratePct: 0.9 }
        ] },
      { productId: 3, code: '2003', title: 'روغن سرخ‌کردنی', unit: 'لیتر', packaging: false,
        normPct: 0.7, ratePct: 0.4, normCost: 4_500_000, rateCost: 2_400_000,
        dishes: [
          { pfaId: 4, title: 'سیب‌زمینی سرخ‌کرده', channelKey: '1', channelLabel: 'اسنپ‌فود',
            baseNorm: 0.051, currentNorm: 0.056, baseRate: 1_180_000, currentRate: 1_290_000, normPct: 0.7, ratePct: 0.4 }
        ] },
      { productId: 4, code: '3001', title: 'ظرف یک‌بارمصرف', unit: 'عدد', packaging: true,
        normPct: 0.5, ratePct: 0.3, normCost: 3_200_000, rateCost: 1_900_000,
        dishes: [
          { pfaId: 1, title: 'چلوکباب کوبیده', channelKey: '1', channelLabel: 'اسنپ‌فود',
            baseNorm: 1.0, currentNorm: 1.06, baseRate: 21_000, currentRate: 29_000, normPct: 0.5, ratePct: 0.3 }
        ] }
    ];

    return {
      base: base, current: current,
      branches: BRANCHES.map(function (b) { return { id: b.id, title: b.title, isActive: true }; }),
      channelOptions: [
        { channelKey: '1', channelLabel: 'اسنپ‌فود' },
        { channelKey: '2', channelLabel: 'سالن' },
        { channelKey: '3', channelLabel: 'سایت آنلاین' }
      ],
      trend: trend,
      effects: {
        deltaPct: 8.2, normPct: 5.1, ratePct: 2.6, otherPct: 0.5,
        comparableCurrentNet: 1_120_000_000, comparableBaseNet: 980_000_000,
        comparableCurrentPct: 48.4, comparableBasePct: 40.2,
        comparableDishes: 42, attributionAvailable: true
      },
      ingredients: ingredients,
      warnings: [],
      brandOptions: [
        { id: 1, title: 'نگین سلامت شمرون', isActive: true },
        { id: 2, title: 'فست‌فود شمرون', isActive: false }
      ],
      menuOptions: [
        { id: 1, brandId: 1, title: 'منوی اصلی', isActive: true },
        { id: 2, brandId: 1, title: 'منوی کافه', isActive: true },
        { id: 3, brandId: 2, title: 'منوی فست‌فود', isActive: true }
      ],
      branchSales: [
        { branchId: 1, title: 'شمرون مرکزی', netSales: 540_000_000, coveredNet: 520_000_000, quantity: 2_480, coveragePct: 96.3 },
        { branchId: 2, title: 'شعبهٔ ونک', netSales: 430_000_000, coveredNet: 415_000_000, quantity: 1_990, coveragePct: 96.5 },
        { branchId: 3, title: 'شعبهٔ سعادت‌آباد', netSales: 330_000_000, coveredNet: 313_000_000, quantity: 1_530, coveragePct: 94.8 }
      ],
      brandMargins: [
        { brandId: 1, title: 'نگین سلامت شمرون', margin: 430_000_000, coveredNet: 860_000_000, marginPct: 50.0 },
        { brandId: 2, title: 'فست‌فود شمرون', margin: 188_000_000, coveredNet: 388_000_000, marginPct: 48.45 }
      ],
      segmentTrend: segmentTrend(),
      model: 1, evalDate: null
    };
  }

  /* ---------- سایر endpointها ---------- */
  function dashboardPayload() {
    var days = dayList(CUR_FROM, TODAY, 10);
    var shape = [0.42, 0.55, 0.78, 0.92, 1.05, 1.32, 1.58, 1.74, 1.66, 1.52];
    var month = days.map(function (d, i) {
      return { date: d, total: Math.round(1_450_000_000 * shape[i]), count: 8 + (i % 4) * 3 };
    });
    var byBranch = [
      { branchId: 1, title: 'شمرون مرکزی', total: 4_120_000_000, count: 34 },
      { branchId: 2, title: 'شعبهٔ ونک', total: 3_480_000_000, count: 29 },
      { branchId: 3, title: 'شعبهٔ سعادت‌آباد', total: 2_910_000_000, count: 25 }
    ];
    var total = byBranch.reduce(function (s, b) { return s + b.total; }, 0);
    var count = byBranch.reduce(function (s, b) { return s + b.count; }, 0);
    return {
      today: TODAY, monthStart: CUR_FROM, monthEnd: CUR_TO, monthLabel: 'آذر ۱۴۰۵',
      prices: { snapshotCount: 42, latestDate: TODAY, latestSource: 'Nightly',
        itemCount: 1_074, incompleteCount: 172, incompleteMethod: 'avg', incompleteMethodLabel: 'میانگین متحرک',
        prevDate: '2026-11-24', prevItemCount: 1_052, trendBasis: 'invoices', trends: [] },
      invoices: { monthCount: 135, monthTotal: 38_200_000_000,
        monthToDateCount: count, monthToDateTotal: total,
        prevMonthToDateCount: 104, prevMonthToDateTotal: 12_200_000_000,
        todayCount: 12, cancelledMonthCount: 3,
        month: month, week: month.slice(-7), byBranch: byBranch,
        byKind: [{ kind: 'goods', label: 'کالا', count: 112, total: 31_400_000_000 }],
        recent: [], range: null },
      warnings: [], warningTotals: { incomplete: 12, drift: 3, price: 172 }
    };
  }

  function emptyBlock() {
    return { facilities: [], branches: [], items: [], rows: [], notes: [], warnings: [],
      errors: [], days: [], lines: [], groups: [], channels: [], dishes: [], products: [],
      totals: {}, kpis: {}, summary: {}, meta: {}, series: [] };
  }
  function payload() {
    var p = emptyBlock();
    p.data = emptyBlock(); p.data.totals = {};
    p.success = true; p.ok = true; p.currency = 'ریال'; p.currencyDivisor = 1;
    p.from = ''; p.to = ''; p.message = '';
    return p;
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
    var u = url.toLowerCase();
    if (u.indexOf('/api/auth/me') >= 0) return fake(ME);
    if (u.indexOf('/api/auth/logout') >= 0) return fake({ success: true });
    if (u.indexOf('/api/auth/login') >= 0) {
      var body = {};
      try { body = JSON.parse((init && init.body) || '{}'); } catch (e) { }
      var m = body.module === 'branch' ? 'branch' : 'pricing';
      return fake(Object.assign({}, ME, { module: m, token: 'demo-token',
        redirect: m === 'branch' ? 'branch/dashboard.html' : 'pricing/index.html' }));
    }
    if (u.indexOf('/api/auth/branch-users') >= 0) return fake([
      { facilityId: 43, facilityName: 'شمرون مرکزی', usernames: ['admin', 'markaz'] },
      { facilityId: 49, facilityName: 'شعبهٔ ونک', usernames: ['vanak'] }
    ]);
    if (u.indexOf('/api/dashboard/channel-food-cost-analysis') >= 0) return fake(analysisPayload());
    if (u.indexOf('/api/dashboard/transfers-summary') >= 0)
      return fake({ available: true, from: CUR_FROM, to: CUR_TO, pending: 67, blocked: 5, asOf: TODAY, message: null });
    if (u.indexOf('/api/dashboard') >= 0) return fake(dashboardPayload());
    if (u.indexOf('/api/branches') >= 0) return fake(BRANCHES);
    if (u.indexOf('/api/') >= 0) return fake(payload());
    return orig ? orig(input, init) : fake(payload());
  };

  function bar() {
    var b = document.createElement('div');
    b.setAttribute('style', [
      'position:fixed', 'inset-inline:0', 'bottom:0', 'z-index:99999',
      'background:#78350f', 'color:#fef3c7', 'font:600 12px/1.8 Tahoma,sans-serif',
      'text-align:center', 'padding:4px 12px', 'direction:rtl'
    ].join(';'));
    b.innerHTML = '<span>نمای استاتیک <b>v9</b> با دادهٔ نمونه — هیچ دادهٔ واقعی در کار نیست.</span>' +
      '<span style="margin-inline-start:14px">' +
      '<a href="pricing/index.html#dashboard" style="color:#fde68a;margin-inline:6px">داشبورد مدیریت</a>·' +
      '<a href="branch/dashboard.html" style="color:#fde68a;margin-inline:6px">پنل شعبه</a></span>';
    document.body.appendChild(b);
  }
  if (document.readyState === 'loading') w.addEventListener('DOMContentLoaded', bar);
  else bar();

  try {
    w.localStorage.setItem('module', w.location.pathname.indexOf('/branch/') >= 0 ? 'branch' : 'pricing');
    w.localStorage.setItem('loginModule', 'pricing');
  } catch (e) { }
})(window);
