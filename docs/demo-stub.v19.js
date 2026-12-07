/* لایهٔ نمایش استاتیک سامانهٔ شمرون — دادهٔ نمونه برای دیدن دیزاین.
   هیچ دادهٔ واقعی، رمز یا توکن معتبری در این فایل نیست؛ همه‌ی اعداد ساختگی‌اند.
   شکل پاسخ‌ها همان DTOهای سرور است تا چیزی که می‌بینی با نسخهٔ واقعی یکی باشد. */
(function (w) {
  'use strict';
  var MOD = w.location.pathname.indexOf('/branch/') >= 0 ? 'branch' : 'pricing';
  // صفحهٔ لاگین باید قابل دیدن بماند؛ اگر توکن از قبل هست، ورود خودش ریدایرکت می‌کند.
  var PATH = w.location.pathname;
  var IS_LOGIN = /(^|\/)index\.html$/.test(PATH) || /\/$/.test(PATH) && PATH.indexOf('/pricing/') < 0 && PATH.indexOf('/branch/') < 0;

  try {
    // در صفحهٔ لاگین توکن پاک می‌شود تا فرم ورود همیشه دیده شود؛ ورود بعد از آن آزاد است.
    if (IS_LOGIN) { localStorage.removeItem('token'); localStorage.removeItem('module'); }
    else localStorage.setItem('token', 'demo-token');
    if (!IS_LOGIN) localStorage.setItem('module', MOD);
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

  /* ---------- داشبورد تحلیل تغییر فودکاست ---------- */
  /* اعداد پایه در حالت «همه انتخاب‌شده»؛ هر فیلتر سهم خودش را از همین پایه برمی‌دارد
     تا خروجی با هر ترکیب فیلتر واقعاً عوض شود و جمع اجزا با کل بخواند. */
  var BRANCH_W = { 1: 0.42, 2: 0.33, 3: 0.25 };
  var BRAND_W = { 1: 0.70, 2: 0.30 };
  var CHANNEL_W = { '1': 0.55, '2': 0.35, '3': 0.10 };
  var MENU_W = { 1: 0.70, 2: 0.30, 3: 1.00 };
  var CHANNEL_LABEL = { '1': 'اسنپ‌فود', '2': 'سالن', '3': 'سایت آنلاین' };
  var BRAND_TITLE = { 1: 'نگین سلامت شمرون', 2: 'فست‌فود شمرون' };
  var MENU_DEFS = [
    { id: 1, brandId: 1, title: 'منوی اصلی' },
    { id: 2, brandId: 1, title: 'منوی کافه' },
    { id: 3, brandId: 2, title: 'منوی فست‌فود' }
  ];
  var CUR_SPEC = { netSales: 1_300_000_000, coveredNet: 1_248_000_000, quantity: 6_000, coveredQuantity: 5_880,
    foodCost: 602_000_000, packagingCost: 28_000_000 };
  var BASE_SPEC = { netSales: 1_150_000_000, coveredNet: 1_045_000_000, quantity: 5_500, coveredQuantity: 5_180,
    foodCost: 418_000_000, packagingCost: 22_000_000 };
  var BASE_INGREDIENTS = [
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

  var BRAND_PRODUCTS = {
    1: [
      { pfaId: 1, title: 'چلوکباب کوبیده', w: 0.34 },
      { pfaId: 2, title: 'جوجه‌کباب زعفرانی', w: 0.28 },
      { pfaId: 3, title: 'پیتزا مخصوص', w: 0.22 },
      { pfaId: 5, title: 'خورش قیمه', w: 0.16 }
    ],
    2: [
      { pfaId: 2, title: 'برگر دوبل', w: 0.46 },
      { pfaId: 4, title: 'سیب‌زمینی سرخ‌کرده', w: 0.31 },
      { pfaId: 6, title: 'نوشیدنی گازدار', w: 0.23 }
    ]
  };

  function hashNum(str) {
    var h = 0;
    for (var i = 0; i < str.length; i++) h = (h * 31 + str.charCodeAt(i)) | 0;
    return Math.abs(h);
  }

  function spanDays(from, to) {
    var a = new Date(from + 'T00:00:00Z'), b = new Date(to + 'T00:00:00Z');
    return Math.max(1, Math.round((b - a) / 86400000) + 1);
  }

  function dailyShape(n) {
    var raw = [], sum = 0;
    for (var i = 0; i < n; i++) {
      var v = 1 + 0.24 * Math.sin(i / 2.4) + 0.13 * Math.cos(i / 1.7);
      raw.push(v); sum += v;
    }
    return raw.map(function (v) { return v / sum; });
  }

  function analysisPayload(params) {
    var q = params || new URLSearchParams('');
    var list = function (key) { return (q.getAll(key) || []).map(String).filter(Boolean); };
    var isoDay = function (v, fallback) { return /^\d{4}-\d{2}-\d{2}$/.test(v || '') ? v : fallback; };
    var from = isoDay(q.get('from'), CUR_FROM), to = isoDay(q.get('to'), CUR_TO);
    var baseFrom = isoDay(q.get('baseFrom'), BASE_FROM), baseTo = isoDay(q.get('baseTo'), BASE_TO);
    if (from > to) { var swapFrom = from; from = to; to = swapFrom; }
    if (baseFrom > baseTo) { var swapBase = baseFrom; baseFrom = baseTo; baseTo = swapBase; }
    var model = q.get('model') === '2' ? 2 : 1;
    var evalDate = q.get('evalDate') || null;

    var branchIds = list('branchIds'), brandIds = list('brandIds'),
      channelKeys = list('channels'), menuIds = list('menuIds');

    var branches = BRANCHES.filter(function (b) { return !branchIds.length || branchIds.indexOf(String(b.id)) >= 0; });
    var channelOptions = Object.keys(CHANNEL_W).map(function (k) { return { channelKey: k, channelLabel: CHANNEL_LABEL[k] }; });
    var channels = channelOptions.filter(function (c) { return !channelKeys.length || channelKeys.indexOf(c.channelKey) >= 0; });

    var brands = [1, 2].filter(function (id) { return !brandIds.length || brandIds.indexOf(String(id)) >= 0; })
      .map(function (id) {
        var own = MENU_DEFS.filter(function (m) { return m.brandId === id; });
        var totalW = own.reduce(function (s, m) { return s + MENU_W[m.id]; }, 0);
        var picked = own.filter(function (m) { return !menuIds.length || menuIds.indexOf(String(m.id)) >= 0; });
        var pickedW = picked.reduce(function (s, m) { return s + MENU_W[m.id]; }, 0);
        return { id: id, title: BRAND_TITLE[id], menus: picked, factor: totalW > 0 ? pickedW / totalW : 0 };
      })
      .filter(function (b) { return b.factor > 0; });

    var sumB = branches.reduce(function (s, b) { return s + BRANCH_W[b.id]; }, 0);
    var sumC = channels.reduce(function (s, c) { return s + CHANNEL_W[c.channelKey]; }, 0);
    var sumBrand = brands.reduce(function (s, b) { return s + BRAND_W[b.id] * b.factor; }, 0);
    var share = sumB * sumC * sumBrand;

    // نسبت روزهای بازه و یک نوسان کوچک قطعی تا بازه‌های مختلف عدد یکسان ندهند.
    var curMul = share * (spanDays(from, to) / 29) * (0.97 + (hashNum(from + to) % 7) / 100);
    var baseMul = share * (spanDays(baseFrom, baseTo) / 30) * (0.97 + (hashNum(baseFrom + baseTo) % 7) / 100);

    function totals(mul, spec) {
      return {
        netSales: Math.round(spec.netSales * mul),
        coveredNet: Math.round(spec.coveredNet * mul),
        quantity: Math.round(spec.quantity * mul),
        coveredQuantity: Math.round(spec.coveredQuantity * mul),
        foodCost: Math.round(spec.foodCost * mul),
        packagingCost: Math.round(spec.packagingCost * mul)
      };
    }

    function buildPeriod(pFrom, pTo, spec, mul) {
      var p = period(pFrom, pTo, totals(mul, spec), []);
      p.channels = channels.map(function (c) {
        var cs = CHANNEL_W[c.channelKey] / sumC;
        var cp = period(pFrom, pTo, totals(mul * cs, spec), []);
        cp.channelKey = c.channelKey;
        cp.channelLabel = c.channelLabel;
        return cp;
      });
      return p;
    }

    var base = buildPeriod(baseFrom, baseTo, BASE_SPEC, baseMul);
    var current = buildPeriod(from, to, CUR_SPEC, curMul);
    var curTotals = totals(curMul, CUR_SPEC);

    function trendRows(pFrom, pTo, spec, mul) {
      var days = dayList(pFrom, pTo, 400), shape = dailyShape(days.length), rows = [];
      days.forEach(function (d, i) {
        channels.forEach(function (c) {
          var m = totals(mul * (CHANNEL_W[c.channelKey] / sumC) * shape[i], spec);
          rows.push({
            date: d, channelKey: c.channelKey, channelLabel: c.channelLabel,
            netSales: m.netSales, coveredNet: m.coveredNet, coveredQuantity: m.coveredQuantity,
            foodCost: m.foodCost, packagingCost: m.packagingCost,
            foodCostPct: m.coveredNet > 0 ? Math.round((m.foodCost + m.packagingCost) / m.coveredNet * 1000) / 10 : null
          });
        });
      });
      return rows;
    }

    var trend = trendRows(baseFrom, baseTo, BASE_SPEC, baseMul).concat(trendRows(from, to, CUR_SPEC, curMul));

    // روند روزانه به سه سطح شعبه/برند/کانال، شکسته‌شده به کانال تا فیلتر کانال کار کند.
    var segDays = dayList(from, to, 400), segShape = dailyShape(segDays.length), segmentTrend = [];
    function pushSegment(scope, key, label, share) {
      segDays.forEach(function (d, i) {
        channels.forEach(function (channel) {
          var m = totals(curMul * share * (CHANNEL_W[channel.channelKey] / sumC) * segShape[i], CUR_SPEC);
          segmentTrend.push({
            date: d, scope: scope, key: key, label: label,
            channelKey: channel.channelKey, channelLabel: channel.channelLabel,
            quantity: m.quantity, netSales: m.netSales,
            foodCost: m.foodCost, packagingCost: m.packagingCost
          });
        });
      });
    }
    branches.forEach(function (b) { pushSegment('branch', String(b.id), b.title, BRANCH_W[b.id] / sumB); });
    brands.forEach(function (b) { pushSegment('brand', String(b.id), b.title, (BRAND_W[b.id] * b.factor) / sumBrand); });
    channels.forEach(function (c) { pushSegment('channel', c.channelKey, c.channelLabel, CHANNEL_W[c.channelKey] / sumC); });

    var branchSales = branches.map(function (b) {
      var m = totals(curMul * (BRANCH_W[b.id] / sumB), CUR_SPEC);
      return { branchId: b.id, title: b.title, netSales: m.netSales, coveredNet: m.coveredNet,
        quantity: m.quantity, coveragePct: m.netSales > 0 ? Math.round(m.coveredNet / m.netSales * 1000) / 10 : null };
    });

    var brandMargins = brands.map(function (b) {
      var bs = (BRAND_W[b.id] * b.factor) / sumBrand;
      var cov = curTotals.coveredNet * bs;
      var margin = cov - (curTotals.foodCost + curTotals.packagingCost) * bs;
      return { brandId: b.id, title: b.title, margin: Math.round(margin), coveredNet: Math.round(cov),
        marginPct: cov > 0 ? Math.round(margin / cov * 1000) / 10 : null };
    });

    // سطرهای برند×شعبه×کانال×محصول؛ مبنای جدول برند، دریل‌داون و فیلترهای کارت مارجین برند.
    // هر برند نسبت بهای متفاوتی دارد تا درصد PC1 برندها واقعاً با هم مقایسه شود.
    var costFactor = { 1: 0.97, 2: 1.07 };
    var weightedFactor = brands.reduce(function (sum, b) {
      return sum + (BRAND_W[b.id] * b.factor) * (costFactor[b.id] || 1);
    }, 0) / (sumBrand || 1);
    // تفکیک کوچک نسبت بهای بین شعبه/کانال تا مقایسهٔ درصد PC1 معنا پیدا کند.
    function placeFactor(branch, channel) {
      return 1 + ((hashNum('p' + branch.id + '-' + channel.channelKey) % 9) - 4) / 100;
    }
    var placeMean = branches.reduce(function (sum, branch) {
      return sum + BRANCH_W[branch.id] / sumB * channels.reduce(function (cs, channel) {
        return cs + CHANNEL_W[channel.channelKey] / sumC * placeFactor(branch, channel);
      }, 0);
    }, 0) || 1;

    var brandFacts = [];
    brands.forEach(function (b) {
      var brandShare = (BRAND_W[b.id] * b.factor) / sumBrand;
      var costScale = (costFactor[b.id] || 1) / (weightedFactor || 1);
      var products = BRAND_PRODUCTS[b.id] || [];
      branches.forEach(function (branch) {
        var branchShare = BRANCH_W[branch.id] / sumB;
        channels.forEach(function (channel) {
          var channelShare = CHANNEL_W[channel.channelKey] / sumC;
          var placeScale = placeFactor(branch, channel) / placeMean;
          products.forEach(function (product) {
            var w = brandShare * branchShare * channelShare * product.w;
            brandFacts.push({
              brandId: b.id, brandTitle: b.title,
              branchId: branch.id, branchTitle: branch.title,
              channelKey: channel.channelKey, channelLabel: channel.channelLabel,
              pfaId: product.pfaId, productTitle: product.title,
              coveredNet: Math.round(curTotals.coveredNet * w),
              coveredQuantity: Math.round(curTotals.coveredQuantity * w),
              foodCost: Math.round(curTotals.foodCost * w * costScale * placeScale),
              packagingCost: Math.round(curTotals.packagingCost * w * costScale * placeScale)
            });
          });
        });
      });
    });

    var ingredients = BASE_INGREDIENTS.map(function (row) {
      return Object.assign({}, row, {
        normCost: Math.round(row.normCost * curMul),
        rateCost: Math.round(row.rateCost * curMul),
        dishes: (row.dishes || []).filter(function (d) { return !channelKeys.length || channelKeys.indexOf(d.channelKey) >= 0; })
      });
    }).filter(function (row) { return row.dishes.length > 0; });

    var curCostPct = curTotals.coveredNet > 0 ? (curTotals.foodCost + curTotals.packagingCost) / curTotals.coveredNet * 100 : 0;
    var baseTotals = totals(baseMul, BASE_SPEC);
    var baseCostPct = baseTotals.coveredNet > 0 ? (baseTotals.foodCost + baseTotals.packagingCost) / baseTotals.coveredNet * 100 : 0;
    var deltaPct = Math.round((curCostPct - baseCostPct) * 1000) / 1000;

    var warnings = [];
    if (share <= 0) warnings.push('ترکیب فیلترهای انتخاب‌شده هیچ فروشی ندارد.');

    return {
      base: base, current: current,
      branches: BRANCHES.map(function (b) { return { id: b.id, title: b.title, isActive: true }; }),
      channelOptions: channelOptions,
      trend: trend,
      effects: {
        deltaPct: deltaPct,
        normPct: Math.round(deltaPct * 0.62 * 1000) / 1000,
        ratePct: Math.round(deltaPct * 0.32 * 1000) / 1000,
        otherPct: Math.round(deltaPct * 0.06 * 1000) / 1000,
        comparableCurrentNet: Math.round(1_120_000_000 * curMul),
        comparableBaseNet: Math.round(980_000_000 * baseMul),
        comparableCurrentPct: Math.round(curCostPct * 10) / 10,
        comparableBasePct: Math.round(baseCostPct * 10) / 10,
        comparableDishes: Math.max(1, Math.round(42 * share)),
        attributionAvailable: true
      },
      ingredients: ingredients,
      warnings: warnings,
      brandOptions: [1, 2].map(function (id) { return { id: id, title: BRAND_TITLE[id], isActive: id === 1 }; }),
      menuOptions: MENU_DEFS.map(function (m) { return { id: m.id, brandId: m.brandId, title: m.title, isActive: true }; }),
      branchSales: branchSales,
      brandMargins: brandMargins,
      brandFacts: brandFacts,
      segmentTrend: segmentTrend,
      model: model, evalDate: evalDate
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


  /* ---------- تحلیل تغییر فودکاست: دو بازه از گزارش کانال با شکست اثر مقدار/بهای واحد ---------- */
  function foodCostChangePayload(params) {
    var one = function (k) { return params.get(k) || ''; };
    var branch = one('branchId'), brand = one('brandId'), menu = one('menuId'), channel = one('channel');
    var scale = 1;
    if (branch && BRANCH_W[branch] != null) scale *= BRANCH_W[branch];
    if (brand && BRAND_W[brand] != null) scale *= BRAND_W[brand];
    if (menu && MENU_W[menu] != null) scale *= MENU_W[menu];
    if (channel && CHANNEL_W[channel] != null) scale *= CHANNEL_W[channel];

    var labels = { 1: 'اسنپ‌فود', 2: 'سالن', 3: 'سایت آنلاین' };
    var brands = [1, 2].filter(function (id) { return !brand || String(id) === brand; });
    var rows = [];
    brands.forEach(function (bid) {
      (BRAND_PRODUCTS[bid] || []).forEach(function (pr, i) {
        var chKey = Object.keys(CHANNEL_W)[(i + bid) % 3];
        if (channel && chKey !== channel) return;
        if (menu && MENU_DEFS.filter(function (m) { return String(m.id) === menu; })[0].brandId !== bid) return;
        var h = hashNum(bid + ':' + pr.pfaId);
        var qb = Math.round(180 * pr.w * (0.8 + h % 90 / 100));
        var qc = Math.round(qb * (1 + ((h % 37) - 12) / 100));
        var ub = 24000 + (h % 7) * 3100;
        var uc = Math.round(ub * (1 + ((h % 53) - 8) / 100));
        var volumeEffect = (qc - qb) * ub, rateEffect = qc * (uc - ub);
        var delta = volumeEffect + rateEffect;
        rows.push({ title: pr.title, code: String(1000 + bid * 20 + pr.pfaId), channelLabel: labels[chKey],
          unit: 'عدد', quantityBase: qb, quantityCurrent: qc, unitCostBase: ub, unitCostCurrent: uc,
          volumeEffect: Math.round(volumeEffect * scale), rateEffect: Math.round(rateEffect * scale),
          delta: Math.round(delta * scale) });
      });
    });

    var costBase = 0, costCurrent = 0, volume = 0, rate = 0;
    rows.forEach(function (r) { costBase += r.quantityBase * r.unitCostBase; costCurrent += r.quantityCurrent * r.unitCostCurrent; volume += r.volumeEffect; rate += r.rateEffect; });
    costBase = Math.round(costBase * scale); costCurrent = Math.round(costCurrent * scale);
    volume = Math.round(volume); rate = Math.round(rate);
    var change = costCurrent - costBase;
    rows.forEach(function (r) { r.share = change ? Math.round(r.delta / change * 10000) / 100 : null; });

    var netCur = Math.round(CUR_SPEC.coveredNet * scale), netBase = Math.round(BASE_SPEC.coveredNet * scale);
    var pctCur = netCur ? Math.round(costCurrent / netCur * 10000) / 100 : null;
    var pctBase = netBase ? Math.round(costBase / netBase * 10000) / 100 : null;
    var pctChange = (pctCur == null || pctBase == null) ? null : Math.round((pctCur - pctBase) * 100) / 100;
    var costEffect = netCur ? Math.round(change / netCur * 10000) / 100 : null;

    return {
      branchOptions: BRANCHES.map(function (b) { return { key: String(b.id), title: b.title }; }),
      brandOptions: [1, 2].map(function (id) { return { id: id, title: BRAND_TITLE[id] }; }),
      menuOptions: MENU_DEFS,
      channelOptions: Object.keys(CHANNEL_LABEL).map(function (k) { return { key: k, title: CHANNEL_LABEL[k] }; }),
      totals: {
        costBase: costBase, costCurrent: costCurrent, change: change,
        changePct: costBase ? Math.round(change / costBase * 10000) / 100 : null,
        foodCostPctBase: pctBase, foodCostPctCurrent: pctCur, foodCostPctChange: pctChange,
        amountBridge: { volume: volume, rate: rate, mix: 0, mixRate: 0, interaction: 0 },
        pctBridge: { costEffect: costEffect, priceEffect: (pctChange == null || costEffect == null) ? null : Math.round((pctChange - costEffect) * 100) / 100 }
      },
      rows: rows, newRows: 0, removedRows: 0, excludedRows: 0, warnings: []
    };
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
    if (u.indexOf('/api/hifo/food-cost-change') >= 0) {
      return fake(foodCostChangePayload(new URLSearchParams(url.split('?')[1] || '')));
    }
    if (u.indexOf('/api/dashboard/channel-food-cost-analysis') >= 0) {
      var qs = url.split('?')[1] || '';
      return fake(analysisPayload(new URLSearchParams(qs)));
    }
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
