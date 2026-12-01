/* لایهٔ نمایش استاتیک رابط واقعی شمرون — دادهٔ نمونه برای دیدن دیزاین.
   هیچ دادهٔ واقعی، رمز یا توکن معتبری در این فایل نیست؛ همه‌ی اعداد ساختگی‌اند.
   هدف: پوسته، چیدمان و طراحی دقیقاً همان باشد که روی سرور دیده می‌شود. */
(function (w) {
  'use strict';

  /* در نمای استاتیک، پیش‌فرض «پنل مرکزی» (مدیر سامانه) است؛ صفحه‌های /branch/ همچنان ماژول شعبه‌اند. */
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
    /* پیش‌فرض صفحهٔ ورود = پنل مدیریت سامانه (نه شعبه) */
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
    { id: 3, title: 'شعبهٔ سعادت‌آباد', erpFacilityId: 47, isActive: true },
    { id: 4, title: 'شعبهٔ باغ فردوس', erpFacilityId: 51, isActive: true }
  ];

  /* ---------- تاریخ‌های مبنا (هم‌سو با امروز نمونه) ---------- */
  var TODAY = '2026-12-01';
  var MONTH_START = '2026-11-22';
  var MONTH_END = '2026-12-21';

  function iso(y, m, d) { return y + '-' + (m < 10 ? '0' : '') + m + '-' + (d < 10 ? '0' : '') + d; }
  function daysOfMonth() {
    var out = [], d = 22, m = 11;
    while (out.length < 30) {
      out.push(iso(2026, m, d));
      if (++d > 30) { d = 1; m = 12; }
    }
    return out;
  }

  /* ---------- داشبورد پنل مرکزی ---------- */
  function dashboardPayload() {
    var days = daysOfMonth().slice(0, 10);
    // روند صعودی با نوسان، مثل نمودار واقعی
    var shape = [0.42, 0.55, 0.78, 0.92, 1.05, 1.32, 1.58, 1.74, 1.66, 1.52];
    var month = days.map(function (d, i) {
      return { date: d, total: Math.round(1_450_000_000 * shape[i]), count: 8 + (i % 4) * 3 };
    });
    var week = month.slice(-7).map(function (x) { return { date: x.date, total: x.total, count: x.count }; });

    var byBranch = [
      { branchId: 1, title: 'شمرون مرکزی', total: 4_120_000_000, count: 34 },
      { branchId: 2, title: 'شعبهٔ ونک', total: 3_480_000_000, count: 29 },
      { branchId: 3, title: 'شعبهٔ سعادت‌آباد', total: 2_910_000_000, count: 25 },
      { branchId: 4, title: 'شعبهٔ باغ فردوس', total: 1_940_000_000, count: 18 }
    ];
    var total = byBranch.reduce(function (s, b) { return s + b.total; }, 0);
    var count = byBranch.reduce(function (s, b) { return s + b.count; }, 0);

    var trends = [
      { pfaId: 1, code: '1001', title: 'گوشت چرخ‌کرده', unit: 'کیلوگرم', kind: 'goods', basis: 'avg', latest: 4_680_000, changePct: 18.5,
        points: [3_950_000, 4_020_000, 4_180_000, 4_350_000, 4_480_000, 4_680_000].map(function (v, i) { return { date: days[i], last: v, avg: v }; }) },
      { pfaId: 2, code: '1002', title: 'مرغ بدون استخوان', unit: 'کیلوگرم', kind: 'goods', basis: 'avg', latest: 2_210_000, changePct: 3.3,
        points: [2_140_000, 2_155_000, 2_160_000, 2_180_000, 2_195_000, 2_210_000].map(function (v, i) { return { date: days[i], last: v, avg: v }; }) },
      { pfaId: 3, code: '1003', title: 'پنیر پیتزا', unit: 'کیلوگرم', kind: 'goods', basis: 'avg', latest: 1_960_000, changePct: 7.7,
        points: [1_820_000, 1_850_000, 1_880_000, 1_910_000, 1_930_000, 1_960_000].map(function (v, i) { return { date: days[i], last: v, avg: v }; }) },
      { pfaId: 4, code: '1004', title: 'گوجه‌فرنگی', unit: 'کیلوگرم', kind: 'goods', basis: 'avg', latest: 402_000, changePct: 26.4,
        points: [318_000, 335_000, 352_000, 370_000, 388_000, 402_000].map(function (v, i) { return { date: days[i], last: v, avg: v }; }) }
    ];

    return {
      today: TODAY, monthStart: MONTH_START, monthEnd: MONTH_END, monthLabel: 'آذر ۱۴۰۵',
      prices: {
        snapshotCount: 42, latestDate: TODAY, latestSource: 'Nightly',
        itemCount: 1_074, incompleteCount: 172, incompleteMethod: 'avg', incompleteMethodLabel: 'میانگین متحرک',
        prevDate: '2026-11-24', prevItemCount: 1_052, trendBasis: 'invoices', trends: trends
      },
      invoices: {
        monthCount: 135, monthTotal: 38_200_000_000,
        monthToDateCount: count, monthToDateTotal: total,
        prevMonthToDateCount: 104, prevMonthToDateTotal: 12_200_000_000,
        todayCount: 12, cancelledMonthCount: 3,
        month: month, week: week, byBranch: byBranch,
        byKind: [
          { kind: 'goods', label: 'کالا', count: 112, total: 31_400_000_000 },
          { kind: 'staffmeal', label: 'غذای پرسنلی', count: 15, total: 3_100_000_000 },
          { kind: 'centeruse', label: 'مصرف مرکز', count: 8, total: 3_700_000_000 }
        ],
        recent: [
          { id: 9121, number: 'INV-1405-0912', branchTitle: 'شمرون مرکزی', total: 842_000_000, status: 'issued', source: 'transfer', kind: 'goods', issueDate: TODAY, sendDate: TODAY },
          { id: 9120, number: 'INV-1405-0911', branchTitle: 'شعبهٔ ونک', total: 615_500_000, status: 'issued', source: 'transfer', kind: 'goods', issueDate: '2026-11-30', sendDate: '2026-11-30' },
          { id: 9119, number: 'INV-1405-0910', branchTitle: 'شعبهٔ سعادت‌آباد', total: 498_200_000, status: 'draft', source: 'transfer', kind: 'goods', issueDate: '2026-11-29', sendDate: '' },
          { id: 9118, number: 'INV-1405-0909', branchTitle: 'شعبهٔ باغ فردوس', total: 372_900_000, status: 'issued', source: 'manual', kind: 'goods', issueDate: '2026-11-29', sendDate: '2026-11-29' },
          { id: 9117, number: 'SM-1405-014', branchTitle: 'شمرون مرکزی', total: 188_400_000, status: 'issued', source: 'staffmeal', kind: 'staffmeal', issueDate: '2026-11-28', sendDate: '2026-11-28' }
        ],
        range: {
          from: MONTH_START, to: MONTH_END, isMonth: true, label: 'آذر ۱۴۰۵', days: 30,
          count: count, total: total, daily: month, week: week, byBranch: byBranch
        }
      },
      warnings: [
        { kind: 'price', title: '۱۷۲ قلم بدون قیمت', text: 'آخرین ذخیرهٔ قیمت این اقلام ناقص است.', date: TODAY, go: 'openings' },
        { kind: 'incomplete', title: '۱۲ فاکتور بدون تأیید نهایی', text: 'ماه‌های تأییدنشده در داشبورد شعبه عدد ندارند.', go: 'sales' },
        { kind: 'drift', title: '۳ فاکتور پس از تأیید تغییر کرده', text: 'جمع‌ها با لحظهٔ تأیید فرق دارند؛ تأیید دوباره لازم است.', go: 'sales' }
      ],
      warningTotals: { incomplete: 12, drift: 3, price: 172 }
    };
  }

  /* ---------- حواله‌های در انتظار ---------- */
  function transfersSummary() {
    return { available: true, from: MONTH_START, to: MONTH_END, pending: 67, blocked: 5, asOf: TODAY, message: null };
  }

  /* ---------- کارت «بهای تمام‌شده و فودکاست» ---------- */
  function costTrendPayload() {
    var days = daysOfMonth().slice(0, 10);
    var pts = days.map(function (d, i) {
      var q = 950 + i * 22;
      var price = 268_000 + i * 1_600;
      var hifo = 168_000 + i * 2_900;
      var net = q * price;
      return {
        date: d, quantity: q, netSales: net, price: price, hifoUnit: hifo,
        fc1: hifo / price * 100, fc2: hifo / price * 100 + 0.8,
        coveredQuantity: q, coveredNet: net, hifoCostTotal: q * hifo
      };
    });
    var tq = pts.reduce(function (s, p) { return s + p.quantity; }, 0);
    var tn = pts.reduce(function (s, p) { return s + p.netSales; }, 0);
    var th = pts.reduce(function (s, p) { return s + p.hifoCostTotal; }, 0);
    return {
      from: MONTH_START, to: TODAY, branchIds: [], pfaIds: [],
      points: pts, salesDays: pts.length, coveredDays: pts.length,
      model2Status: 'ok', model2Note: null, model2RunDate: TODAY,
      period: {
        date: '', quantity: tq, netSales: tn, price: tn / tq, hifoUnit: th / tq,
        fc1: th / tn * 100, fc2: th / tn * 100 + 0.8,
        coveredQuantity: tq, coveredNet: tn, hifoCostTotal: th
      }
    };
  }

  /* ---------- کارت «تحلیل تغییر فودکست» ---------- */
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

    var change = C1 - C0, abs = Math.abs(change) || 1;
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
          costEffect: change / N0 * 100,
          priceEffect: C0 * (1 / N1 - 1 / N0) * 100,
          interaction: change * (1 / N1 - 1 / N0) * 100
        }
      },
      dishes: rows, warnings: [], newDishes: 0, removedDishes: 0
    };
  }

  /* ---------- داشبورد شعبه ---------- */
  function salesShippedPayload() {
    var buckets = [0.72, 0.81, 0.94, 1.02, 0.97].map(function (k, i) {
      var net = Math.round(820_000_000 * k);
      var shipped = Math.round(310_000_000 * k);
      return {
        label: 'هفتهٔ ' + (i + 1), short: 'ه' + (i + 1),
        status: i >= 4 ? 'pending' : 'approved',
        netSales: i >= 4 ? 0 : net,
        shipped: i >= 4 ? 0 : shipped,
        foodCostPct: i >= 4 ? null : shipped / net * 100
      };
    });
    return {
      facilityId: 43, needsFacility: false, hasBranch: true,
      facilities: BRANCHES.map(function (b) { return { facilityId: b.erpFacilityId, title: b.title }; }),
      currency: 'ریال', currencyDivisor: 1,
      data: {
        branchTitle: 'شمرون مرکزی',
        from: MONTH_START, to: MONTH_END,
        granularity: 'weekly',
        anyApproved: true, earlierPending: false,
        approvedMonths: ['آبان ۱۴۰۵', 'مهر ۱۴۰۵', 'شهریور ۱۴۰۵'],
        hasSepidzMapping: true,
        includeCredit: true, includeStaffMeal: false,
        totals: { netSales: 4_120_000_000, shipped: 1_540_000_000, foodCostPct: 37.4 },
        buckets: buckets,
        notes: []
      }
    };
  }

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

  try {
    var onBranch = w.location.pathname.indexOf('/branch/') >= 0;
    w.localStorage.setItem('module', onBranch ? 'branch' : 'pricing');
    w.localStorage.setItem('loginModule', 'pricing');
  } catch (e) { }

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
      return fake(Object.assign({}, ME, {
        module: m, token: 'demo-token',
        redirect: m === 'branch' ? 'branch/dashboard.html' : 'pricing/index.html'
      }));
    }
    if (u.indexOf('/api/auth/branch-users') >= 0) return fake([
      { facilityId: 43, facilityName: 'شمرون مرکزی', usernames: ['admin', 'markaz'] },
      { facilityId: 49, facilityName: 'شعبهٔ ونک', usernames: ['vanak'] },
      { facilityId: 47, facilityName: 'شعبهٔ سعادت‌آباد', usernames: ['saadat'] }
    ]);

    if (u.indexOf('/api/dashboard/transfers-summary') >= 0) return fake(transfersSummary());
    if (u.indexOf('/api/dashboard') >= 0) return fake(dashboardPayload());
    if (u.indexOf('/api/hifo/food-cost-change') >= 0) return fake(fcChangePayload());
    if (u.indexOf('/api/hifo/cost-trend') >= 0) return fake(costTrendPayload());
    if (u.indexOf('/api/branch/salesshipped') >= 0) return fake(salesShippedPayload());
    if (u.indexOf('/api/branches') >= 0) return fake(BRANCHES);

    if (u.indexOf('/api/') >= 0) return fake(payload());
    return orig ? orig(input, init) : fake(payload());
  };

  // نوار هشدار ثابت تا کسی این صفحه را با نسخهٔ واقعی اشتباه نگیرد.
  function bar() {
    var b = document.createElement('div');
    b.setAttribute('style', [
      'position:fixed', 'inset-inline:0', 'bottom:0', 'z-index:99999',
      'background:#78350f', 'color:#fef3c7', 'font:600 12px/1.8 Tahoma,sans-serif',
      'text-align:center', 'padding:4px 12px', 'direction:rtl'
    ].join(';'));
    b.innerHTML = '<span>نمای استاتیک <b>v5</b> با دادهٔ نمونه — هیچ دادهٔ واقعی در کار نیست.</span>' +
      '<span style="margin-inline-start:14px;opacity:.95">' +
      '<a href="pricing/index.html" style="color:#fde68a;text-decoration:underline;margin-inline:6px">پنل مدیریت سامانه</a>·' +
      '<a href="branch/dashboard.html" style="color:#fde68a;text-decoration:underline;margin-inline:6px">پنل شعبه</a>·' +
      '<a href="pages.html" style="color:#fde68a;text-decoration:underline;margin-inline:6px">همهٔ صفحات</a>' +
      '</span>';
    document.body.appendChild(b);
  }
  if (document.readyState === 'loading') w.addEventListener('DOMContentLoaded', bar);
  else bar();
})(window);
