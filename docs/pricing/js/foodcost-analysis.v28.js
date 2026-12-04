(function (w) {
  'use strict';
  var $ = App.$, esc = App.esc, fa = App.fa2;
  var endpoint = '/api/dashboard/channel-food-cost-analysis';
  var dateFields = { from: '#fca-from', to: '#fca-to', baseFrom: '#fca-base-from', baseTo: '#fca-base-to' };
  var state = { initialized: false, busy: false, pending: null, currency: 'ریال', result: null, page: 0, catalogBrands: [], catalogMenus: [] };
  var pageSize = 20;
  var normFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 6 });
  var chartColors = ['#5B4CF0', '#2BC155', '#FF9B52', '#4FC3F7', '#F263A6', '#8B7CF6', '#FF4A55', '#A3A1B8'];
  // رنگ ثابت نمودارهای روند: فروش سبز، بها نارنجی، مارجین بنفش.
  var TREND_COLORS = { sales: '#2BC155', cost: '#FF9B52', margin: '#5B4CF0' };
  var reducedMotion = w.matchMedia('(prefers-reduced-motion: reduce)');
  var previousNumbers = new Map();

  function date(iso) { return iso ? J.isoToJ(iso) : '—'; }
  function shift(iso, days) {
    var d = new Date(iso + 'T00:00:00Z');
    d.setUTCDate(d.getUTCDate() + days);
    return d.toISOString().slice(0, 10);
  }
  function dayCount(from, to) { return (Date.parse(to) - Date.parse(from)) / 86400000 + 1; }
  /* ---------- واحد یکسان کل صفحه ----------
     همهٔ مبالغ صفحه با یک واحد نمایش داده می‌شوند: ۱۰٬۰۰۰ ریال.
     عدد خام تقسیم می‌شود و واحد فقط یک‌بار در سربرگ و عنوان‌ها می‌آید. */
  var UNIT_RIAL = 10000, UNIT_TOMAN = 1000;
  function unitDivisor() { return state.currency === 'تومان' ? UNIT_TOMAN : UNIT_RIAL; }
  function unitLabel() { return state.currency === 'تومان' ? '۱٬۰۰۰ تومان' : '۱۰٬۰۰۰ ریال'; }
  /** عدد با جداکنندهٔ هزار؛ مبلغ‌های بزرگ بدون اعشار، عددهای کوچک (مثل هر فروش) با یک اعشار. */
  function num(value, digits) {
    if (value == null || !isFinite(value)) return '—';
    var d = digits == null ? (Math.abs(value) >= 100 ? 0 : 1) : digits;
    var p = Math.pow(10, d);
    return fa(Math.round(value * p) / p);
  }
  function cashValue(value) { return value == null ? null : value / unitDivisor(); }
  function cash(value) { return value == null ? '—' : num(cashValue(value)); }
  function compactCash(value) { return cash(value); }
  /** با واحد یکسان، نمایش فروش هم همان عدد واحد است. */
  function millionCash(value) { return cash(value); }
  function cashChange(value) { return value > 0 ? '+' + compactCash(value) : compactCash(value); }
  function signedCash(n) { return n == null ? '—' : (n > 0 ? '+' : n < 0 ? '−' : '') + compactCash(Math.abs(n)); }
  function signedCount(n) { return n == null ? '—' : (n > 0 ? '+' : n < 0 ? '−' : '') + fa(Math.abs(n)); }
  function changePct(current, base) {
    return current == null || base == null || base === 0 ? null : (current - base) / Math.abs(base) * 100;
  }
  function changePctText(current, base) {
    var v = changePct(current, base);
    return v == null ? '' : (v > 0 ? '+' : v < 0 ? '−' : '') + fa(Math.abs(v)) + '٪';
  }
  function toneClass(delta, goodWhenUp) {
    if (!delta) return '';
    return (delta > 0) === goodWhenUp ? 'fca-good' : 'fca-bad';
  }
  function pct(n) { return n == null ? '—' : fa(n) + '٪'; }
  function signed(n) { return n == null ? '—' : (n > 0 ? '+' : n < 0 ? '−' : '') + fa(Math.abs(n)); }
  function pp(n) { return n == null ? '—' : signed(n) + '٪'; }
  function difference(a, b) { return a == null || b == null ? null : a - b; }
  function cost(p) { return p.foodCost + p.packagingCost; }
  function signClass(n) { return n > 0 ? 'fca-up' : n < 0 ? 'fca-down' : ''; }
  function empty(host, message) { host.innerHTML = '<p class="fca-empty">' + esc(message) + '</p>'; }

  // Number Ticker pattern adapted for the dashboard's localized numeric formatters.
  function tickNumber(host, id, value, format) {
    var visual = host.querySelector('[data-fca-ticker]');
    var from = previousNumbers.get(id) ?? 0;
    previousNumbers.set(id, value);
    if (value == null || value === from || reducedMotion.matches) return;
    var start = performance.now();
    visual.textContent = format(from);
    function frame(now) {
      if (!visual.isConnected) return;
      var fraction = Math.min(1, (now - start) / 420);
      var eased = 1 - Math.pow(1 - fraction, 3);
      visual.textContent = format(fraction === 1 ? value : from + (value - from) * eased);
      if (fraction < 1 && !reducedMotion.matches) requestAnimationFrame(frame);
      else visual.textContent = format(value);
    }
    requestAnimationFrame(frame);
  }

  function ticker(text) {
    return '<bdi data-fca-ticker aria-hidden="true">' + esc(text) + '</bdi><span class="fca-sr-only">' + esc(text) + '</span>';
  }

  function selectedOptions(picker) {
    return Array.from(picker.querySelectorAll('input:checked')).filter(function (input) { return input.value; });
  }

  function catalogTitle(row) { return row.title + (row.isActive ? '' : ' (غیرفعال)'); }

  function updateSelection(picker) {
    var selected = selectedOptions(picker), all = picker.querySelector('input[value=""]');
    all.checked = selected.length === 0;
    var label = picker.querySelector('summary span');
    label.textContent = selected.length === 1 ? selected[0].dataset.title
      : selected.length > 1 ? fa(selected.length) + ' گزینه' : picker.dataset.all;
    label.title = selected.map(function (input) { return input.dataset.title; }).join('، ');
  }

  function updateChoices(picker, groups) {
    var chosen = new Set(selectedOptions(picker).map(function (input) { return input.value; }));
    var list = picker.querySelector('.fca-choice-list');
    var optionsCount = groups.reduce(function (count, group) { return count + group.items.length; }, 0);
    function choice(value, title) {
      var label = document.createElement('label'), input = document.createElement('input');
      input.type = 'checkbox';
      input.value = value;
      input.dataset.title = title;
      input.checked = chosen.has(String(value));
      label.append(input, document.createTextNode(title));
      return label;
    }
    var all = choice('', picker.dataset.all);
    list.replaceChildren();
    var search;
    if (optionsCount > 7) {
      search = document.createElement('input');
      search.type = 'search';
      search.className = 'fca-choice-search';
      search.placeholder = 'جست‌وجو';
      search.setAttribute('aria-label', 'جست‌وجو در ' + picker.dataset.all);
      search.autocomplete = 'off';
      list.append(search);
    }
    list.append(all);
    var sections = [];
    groups.forEach(function (group) {
      var section = document.createElement('div');
      section.className = 'fca-choice-section';
      if (group.title) {
        var heading = document.createElement('div');
        heading.className = 'fca-choice-group';
        heading.textContent = group.title;
        section.append(heading);
      }
      var entries = group.items.map(function (item) { return choice(item.value, item.title); });
      section.append(...entries);
      list.append(section);
      sections.push({ node: section, entries: entries });
    });
    if (search) {
      var noMatch = document.createElement('p');
      noMatch.className = 'fca-choice-empty';
      noMatch.textContent = 'گزینه‌ای پیدا نشد.';
      noMatch.hidden = true;
      list.append(noMatch);
      search.addEventListener('input', function () {
        var query = J.toEn(search.value).trim().toLocaleLowerCase('fa');
        sections.forEach(function (section) {
          section.entries.forEach(function (entry) {
            entry.hidden = !J.toEn(entry.textContent).toLocaleLowerCase('fa').includes(query);
          });
          section.node.hidden = section.entries.every(function (entry) { return entry.hidden; });
        });
        noMatch.hidden = sections.some(function (section) { return !section.node.hidden; });
      });
    }
    updateSelection(picker);
  }

  function updateMenuOptions() {
    var chosenBrands = new Set(selectedOptions($('#fca-brand')).map(function (input) { return Number(input.value); }));
    var groups = state.catalogBrands.filter(function (brand) { return !chosenBrands.size || chosenBrands.has(brand.id); })
      .map(function (brand) {
        return { title: catalogTitle(brand), items: state.catalogMenus.filter(function (menu) { return menu.brandId === brand.id; })
          .map(function (menu) { return { value: menu.id, title: catalogTitle(menu) }; }) };
      }).filter(function (group) { return group.items.length; });
    updateChoices($('#fca-menu'), groups);
  }

  function refreshChoices(report) {
    updateChoices($('#fca-branch'), [{ items: (report.branches || []).map(function (row) { return { value: row.id, title: row.title }; }) }]);
    updateChoices($('#fca-channel'), [{ items: (report.channelOptions || []).map(function (row) { return { value: row.channelKey, title: row.channelLabel }; }) }]);
    state.catalogBrands = report.brandOptions || [];
    state.catalogMenus = report.menuOptions || [];
    updateChoices($('#fca-brand'), [{ items: state.catalogBrands.map(function (row) { return { value: row.id, title: catalogTitle(row) }; }) }]);
    updateMenuOptions();
  }

  function shareWidth(value) {
    return value == null || !isFinite(value) ? 0 : Math.max(0, Math.min(100, value));
  }

  function renderKpis(r) {
    var c = r.current, b = r.base;
    var totalCost = cost(c), baseTotalCost = cost(b);
    // مبنای همهٔ نسبت‌ها: فروش و تعداد پوشش‌دار (بخشی که بهای معتبر دارد).
    var covNet = Number(c.coveredNet) || 0, baseCovNet = Number(b.coveredNet) || 0;
    var covQty = Number(c.coveredQuantity) || 0, baseCovQty = Number(b.coveredQuantity) || 0;
    var aiv = covQty > 0 ? covNet / covQty : null;
    var aicogs = covQty > 0 ? totalCost / covQty : null;
    var aipc1 = covQty > 0 && c.margin != null ? c.margin / covQty : null;
    var baseAiv = baseCovQty > 0 ? baseCovNet / baseCovQty : null;
    var baseAicogs = baseCovQty > 0 ? baseTotalCost / baseCovQty : null;
    var baseAipc1 = baseCovQty > 0 && b.margin != null ? b.margin / baseCovQty : null;
    var costPct = covNet > 0 ? totalCost / covNet * 100 : null;
    var baseCostPct = baseCovNet > 0 ? baseTotalCost / baseCovNet * 100 : null;
    var pc1Pct = covNet > 0 && c.margin != null ? c.margin / covNet * 100 : null;
    var basePc1Pct = baseCovNet > 0 && b.margin != null ? b.margin / baseCovNet * 100 : null;

    var uncovered = Math.max(0, (Number(c.netSales) || 0) - covNet);
    var coverage = c.coveragePct == null ? (c.netSales > 0 ? covNet / c.netSales * 100 : null) : Number(c.coveragePct);
    var hasCompare = !!(b && (b.netSales != null || b.quantity != null));

    /** سه خط مستقل: درصد با بهای کامل / مقدار بدون بهای معتبر / مقدار پوشش‌دار. */
    function coverageLines(share, coveredText, uncoveredText, warn) {
      if (share == null) return '';
      return '<span class="fca-cov">' +
        '<span class="fca-cov-bar" role="img" aria-label="پوشش بهای ' + esc(pct(share)) + '"><i style="width:' + Math.max(0, Math.min(100, share)).toFixed(1) + '%"></i></span>' +
        '<span class="fca-cov-text"><bdi>' + esc(pct(share)) + '</bdi> با بهای کامل</span>' +
        '<span class="fca-cov-text">' + (warn ? '<i class="ti ti-alert-triangle fca-cov-warn" aria-label="هشدار: فروش بدون بهای معتبر" title="بخشی از فروش بهای معتبر ندارد"></i>' : '') +
          '<bdi>' + uncoveredText + '</bdi> بدون بهای معتبر</span>' +
        '<span class="fca-cov-text"><bdi>' + coveredText + '</bdi> پوشش‌دار</span>' +
        '</span>';
    }

    var values = {
      quantity: {
        icon: 'shopping-cart', title: 'تعداد فروش', value: c.quantity, format: fa,
        sub: covQty > 0 && c.quantity
          ? coverageLines(covQty / c.quantity * 100, esc(fa(covQty)), esc(fa(Math.max(0, Number(c.quantity) - covQty))),
            Number(c.quantity) - covQty > 0)
          : ''
      },
      'food-cost': { icon: 'meat', title: 'بهای غذا', value: c.foodCost, format: compactCash },
      'packaging-cost': { icon: 'package', title: 'بهای بسته‌بندی', value: c.packagingCost, format: compactCash },
      cost: {
        icon: 'receipt-2', title: 'کل بهای غذا و بسته‌بندی', value: totalCost, format: compactCash,
        sub: costPct == null ? '' : '<bdi>' + esc(pct(costPct)) + '</bdi> از فروش پوشش‌دار'
      },
      sales: {
        icon: 'coins', title: 'کل فروش', value: c.netSales, format: millionCash,
        sub: coverageLines(coverage, esc(millionCash(covNet)), esc(millionCash(uncovered)), uncovered > 0)
      },
      pc1: {
        icon: 'chart-bar', title: 'مارجین PC1', value: c.margin, format: compactCash,
        sub: pc1Pct == null ? '' : '<bdi>' + esc(pct(pc1Pct)) + '</bdi> از فروش پوشش‌دار'
      },
      aiv: { icon: 'receipt-2', title: 'AIV', value: aiv, format: compactCash, sub: 'میانگین فروش هر فروش (پوشش‌دار)' },
      aicogs: { icon: 'receipt-tax', title: 'AICOGS', value: aicogs, format: compactCash, sub: 'میانگین بهای هر فروش (پوشش‌دار)' },
      aipc1: { icon: 'receipt-refund', title: 'AIPC1', value: aipc1, format: compactCash, sub: 'میانگین مارجین هر فروش (پوشش‌دار)' }
    };

    Array.prototype.forEach.call($('#fca-layout').querySelectorAll('[data-metric]'), function (slot) {
      var v = values[slot.dataset.metric];
      if (!v) return;
      slot.innerHTML = '<span class="fca-metric-label"><i aria-hidden="true" class="ti ti-' + v.icon + '"></i><span class="fca-metric-title">' + esc(v.title) + '</span></span>' +
        '<strong>' + ticker(v.format(v.value)) + '</strong>' + (v.sub ? '<small>' + v.sub + '</small>' : '');
      tickNumber(slot, slot.dataset.metric, v.value, v.format);
    });

    // ---------- مقایسه با مبنا: داخل همان کارت، زیر خط جداکننده ----------
    function compare(current, base, format, goodWhenUp, note) {
      if (!hasCompare || current == null || base == null) return '';
      var delta = current - base;
      var pctText = changePctText(current, base);
      var tone = toneClass(delta, goodWhenUp);
      var sign = delta > 0 ? '+' : delta < 0 ? '−' : '';
      return '<span class="fca-cmp">' +
        '<span class="fca-cmp-delta ' + tone + '" title="مبنا ' + esc(format(base)) + '">' + esc(sign + format(Math.abs(delta))) +
          (pctText ? '<em>' + esc(pctText) + '</em>' : '') + '</span>' +
        (note ? '<span class="fca-cmp-note">' + note + '</span>' : '') +
        '</span>';
    }

    function splitDelta() {
      if (!hasCompare || c.foodCost == null || b.foodCost == null) return '';
      var rows = [
        { cur: c.foodCost, base: b.foodCost },
        { cur: c.packagingCost, base: b.packagingCost }
      ].filter(function (row) { return row.cur != null && row.base != null; });
      if (!rows.length) return '';
      return '<span class="fca-split-cmp">' + rows.map(function (row) {
        var delta = row.cur - row.base;
        var pctText = changePctText(row.cur, row.base);
        return '<span class="fca-cmp-delta ' + toneClass(delta, false) + '">' +
          esc((delta > 0 ? '+' : delta < 0 ? '−' : '') + compactCash(Math.abs(delta))) +
          (pctText ? '<em>' + esc(pctText) + '</em>' : '') + '</span>';
      }).join('') + '</span>';
    }

    var compares = {
      'cost-split': splitDelta(),
      quantity: compare(c.quantity, b.quantity, fa, true),
      'food-cost': compare(c.foodCost, b.foodCost, compactCash, false),
      'packaging-cost': compare(c.packagingCost, b.packagingCost, compactCash, false),
      cost: compare(totalCost, baseTotalCost, compactCash, false),
      sales: compare(c.netSales, b.netSales, millionCash, true),
      pc1: compare(c.margin, b.margin, compactCash, true),
      aiv: compare(aiv, baseAiv, compactCash, true),
      aicogs: compare(aicogs, baseAicogs, compactCash, false),
      aipc1: compare(aipc1, baseAipc1, compactCash, true)
    };

    Array.prototype.forEach.call($('#fca-layout').querySelectorAll('[data-compare]'), function (host) {
      var html = compares[host.dataset.compare];
      host.innerHTML = html || '';
      host.hidden = !html;
    });

    Array.prototype.forEach.call($('#fca-layout').querySelectorAll('[data-half-delta]'), function (chip) {
      var isFood = chip.dataset.halfDelta === 'food-cost';
      var cur = isFood ? c.foodCost : c.packagingCost;
      var base = isFood ? b.foodCost : b.packagingCost;
      if (!hasCompare || cur == null || base == null) { chip.textContent = ''; chip.hidden = true; return; }
      var delta = cur - base;
      var pctText = changePctText(cur, base);
      chip.hidden = false;
      chip.className = 'fca-half-delta ' + toneClass(delta, false);
      chip.innerHTML = '<bdi>' + esc((delta > 0 ? '+' : delta < 0 ? '−' : '') + compactCash(Math.abs(delta))) + '</bdi>' +
        (pctText ? '<em>' + esc(pctText) + '</em>' : '');
    });

  }

  function renderInsight(r) {
    var host = $('#fca-insight');
    if (!host) return;
    var effects = r.effects;
    if (!effects.attributionAvailable) {
      host.innerHTML = '<h3>جزئیات تغییر</h3><p>جزئیات نرم قابل مقایسه برای این دو بازه در دسترس نیست.</p>';
      return;
    }
    var increases = (r.ingredients || []).filter(function (m) { return m.normPct > 0; })
      .sort(function (a, b) { return b.normPct - a.normPct; });
    var topFood = increases.find(function (m) { return !m.packaging; });
    var topPack = increases.find(function (m) { return m.packaging; });
    var leaders = [topFood, topPack].filter(Boolean).map(function (material) {
      return '<strong>' + esc(material.title) + '</strong> <bdi>' + esc(pp(material.normPct)) + '</bdi>';
    });
    host.innerHTML = '<h3>اثر خالص تغییر نرم <bdi>' + esc(pp(effects.normPct)) + '</bdi></h3>' +
      '<p>' + (leaders.length ? 'بیشترین سهم افزایشی از ' + leaders.join(' و ') + ' بود.' :
        'در اقلام قابل مقایسه، سهم افزایشی نرم ثبت نشد.') + '</p>';
  }

  /** پل تغییر: آبشار با خطوط اتصال، خط مبنا و خلاصهٔ تغییر. */
  function renderBridge(r) {
    var host = $('#fca-bridge'), e = r.effects;
    if (r.base.foodCostPct == null || r.current.foodCostPct == null) {
      empty(host, 'برای مقایسه، هر دو بازه به فروش و بهای پوشش‌دار نیاز دارند.');
      return;
    }
    var basePct = Number(r.base.foodCostPct), currentPct = Number(r.current.foodCostPct);
    // درصدهای پل حداکثر دو رقم اعشار؛ ارقام طولانی خواندن نمودار را سخت می‌کند.
    function round2(v) { return Math.round(Number(v) * 100) / 100; }
    var stages = [{ label: 'فودکاست مبنا', start: 0, end: basePct, text: pct(basePct), total: true }];
    var at = basePct;
    var changes = e.attributionAvailable
      ? [['اثر نرم', e.normPct], ['اثر نرخ', e.ratePct], ['سایر', e.otherPct]]
      : [['تغییر کل', e.deltaPct]];
    changes.forEach(function (entry) {
      if (entry[1] == null) return;
      stages.push({ label: entry[0], start: at, end: at + entry[1], amount: entry[1], text: pp(round2(entry[1])) });
      at += entry[1];
    });
    stages.push({ label: 'فودکاست گزارش', start: 0, end: currentPct, text: pct(currentPct), total: true });

    var levels = stages.flatMap(function (stage) { return [stage.start, stage.end]; });
    var low = Math.min.apply(null, levels), high = Math.max.apply(null, levels);
    var padding = (high - low) * .18 || 1;
    low -= padding; high += padding;
    var range = high - low || 1;
    function place(value) { return ((value - low) / range * 100).toFixed(4) + '%'; }

    var delta = currentPct - basePct;
    var badge = (delta > 0.0001 ? '▲ ' : delta < -0.0001 ? '▼ ' : '') + pp(round2(delta));
    var badgeTone = delta > 0.0001 ? 'fca-bad' : delta < -0.0001 ? 'fca-good' : '';

    host.innerHTML = '<div class="fca-bridge">' +
      '<ol class="fca-bridge-plot" aria-label="پل تغییر فودکاست از بازهٔ مبنا تا گزارش" style="--cols:' + stages.length +
        ';--base:' + place(basePct) + '">' +
        stages.map(function (stage, index) {
          var top = Math.max(stage.start, stage.end), bottom = Math.min(stage.start, stage.end);
          var tone = stage.total ? 'is-total' : stage.amount < 0 ? 'is-credit' : 'is-loss';
          var arrow = stage.total ? '' : stage.amount < 0 ? '▼ ' : stage.amount > 0 ? '▲ ' : '';
          var classes = [tone, index > 0 ? 'has-prev' : '', index < stages.length - 1 ? 'has-next' : ''].filter(Boolean).join(' ');
          var prev = index > 0 ? stages[index - 1].end : stage.end;
          return '<li class="' + classes + '" style="--start:' + place(bottom) + ';--end:' + place(top) +
            ';--next:' + place(stage.end) + ';--prev:' + place(prev) + '">' +
            '<span class="fca-bridge-bar" aria-hidden="true"><i></i></span>' +
            '<em class="fca-bridge-value">' + esc(arrow + stage.text) + '</em>' +
            '<span class="fca-bridge-name">' + esc(stage.label) + '</span></li>';
        }).join('') +
      '</ol>' +
      '<div class="fca-bridge-foot">' +
        '<span class="fca-bridge-badge ' + badgeTone + '">' + esc(badge) + '</span>' +
        '<span class="fca-bridge-caption">فودکاست از <bdi>' + esc(pct(basePct)) + '</bdi> به <bdi>' + esc(pct(currentPct)) + '</bdi></span>' +
        '<ul class="fca-bridge-legend">' +
          '<li style="--c:var(--primary)"><i></i>مبنا و گزارش</li>' +
          '<li style="--c:var(--warn-chart)"><i></i>افزایش بها</li>' +
          '<li style="--c:var(--ok-chart)"><i></i>کاهش بها</li>' +
        '</ul>' +
      '</div></div>';
  }

  function renderMargin(r) {
    var host = $('#fca-pc1'), current = r.current, base = r.base;
    if (current.margin == null || current.coveredNet <= 0) {
      empty(host, 'برای نمایش مارجین PC1 به فروش خالص و بهای پوشش‌دار نیاز است.');
      return;
    }
    var afterFood = current.coveredNet - current.foodCost;
    var stages = [
      { label: 'فروش خالص پوشش‌دار', start: 0, end: current.coveredNet, amount: current.coveredNet },
      { label: 'بهای غذا', start: current.coveredNet, end: afterFood, amount: -current.foodCost, change: true },
      { label: 'هزینهٔ بسته‌بندی', start: afterFood, end: current.margin, amount: -current.packagingCost, change: true },
      { label: 'مارجین PC1', start: 0, end: current.margin, amount: current.margin }
    ];
    var levels = [0, current.coveredNet, afterFood, current.margin];
    var low = Math.min.apply(null, levels), range = Math.max.apply(null, levels) - low;
    function height(value) { return ((value - low) / range * 100).toFixed(6) + '%'; }
    function share(amount) { return current.coveredNet > 0 ? amount / current.coveredNet * 100 : null; }
    host.innerHTML = '<ol class="fca-waterfall" aria-label="مراحل محاسبهٔ مارجین PC1 بازهٔ گزارش" style="--zero:' + height(0) + '">' +
      stages.map(function (stage) {
        var tone = stage.amount < 0 ? ' fca-wf-loss' : stage.change && stage.amount > 0 ? ' fca-wf-credit' : '';
        var part = share(stage.amount);
        return '<li class="' + tone.trim() + '"><div class="fca-wf-plot" aria-hidden="true" style="--start:' +
          height(Math.min(stage.start, stage.end)) + ';--end:' + height(Math.max(stage.start, stage.end)) + ';--next:' + height(stage.end) +
          '"><i></i>' + (part == null ? '' : '<em class="fca-wf-pct">' + esc(pct(Math.abs(part))) + '</em>') +
          '</div><span>' + stage.label + '</span><bdi title="' + esc(cash(stage.amount)) + '">' + esc(compactCash(stage.amount)) + '</bdi></li>';
      }).join('') + '</ol>';
  }

  /** دونات‌ها: ترکیب فروش کانال‌ها، ترکیب فروش شعب و ترکیب مارجین برند. */
  // شاخص هر دونات جداگانه انتخاب می‌شود: ریالی (فروش) یا تعدادی.
  var mixState = { channel: 'netSales', branch: 'netSales' };

  function faInt(v) { return Number(v || 0).toLocaleString('fa-IR', { maximumFractionDigits: 0 }); }

  /** مقدار وسط دونات را به «عدد» و «واحد» می‌شکند تا در حلقهٔ دونات جا شود. */
  function centerParts(value, metric) {
    if (metric === 'quantity') return { value: faInt(value), unit: 'عدد' };
    return { value: num(cashValue(value), 0), unit: unitLabel() };
  }

  // فقط دوناتی که کاربر تغییرش داده انیمیشن می‌گیرد؛ بقیه بی‌حرکت بازرسم می‌شوند.
  function mixDonut(host, rows, metric, labelText, emptyText, animate) {
    var items = rows.filter(function (row) { return (metric === 'quantity' ? row.quantity : row.netSales) > 0; })
      .map(function (row, i) {
        return { label: row.label, value: metric === 'quantity' ? row.quantity : row.netSales, color: chartColors[i % chartColors.length] };
      });
    if (!items.length) { empty(host, emptyText); return; }
    var total = items.reduce(function (sum, row) { return sum + row.value; }, 0);
    var money = metric !== 'quantity';
    UI.donut(host, {
      items: items,
      center: Object.assign(centerParts(total, metric), { label: labelText }),
      fmt: money ? compactCash : function (v) { return faInt(v) + ' عدد'; },
      fmtFull: money ? cash : function (v) { return faInt(v) + ' عدد'; },
      ariaLabel: money ? 'سهم ' + labelText + ' از فروش خالص' : 'سهم ' + labelText + ' از تعداد فروش'
    }, !animate);
  }

  function renderMix(r, animateTarget) {
    mixDonut($('#fca-mix'),
      (r.current.channels || []).map(function (c) { return { label: c.channelLabel, netSales: c.netSales, quantity: c.quantity }; }),
      mixState.channel, 'فروش کانال‌ها', 'فروشی برای این بازه در کانال‌ها ثبت نشده است.', animateTarget === 'channel');

    mixDonut($('#fca-branch-mix'),
      (r.branchSales || []).map(function (row) { return { label: row.title, netSales: row.netSales, quantity: row.quantity }; }),
      mixState.branch, 'فروش شعب', 'برای این بازه فروش شعبه‌ای ثبت نشده است.', animateTarget === 'branch');

    renderBrandMix(r, animateTarget === 'brand');
  }

  /* ---------- ترکیب مارجین: سه سطح برند / شعبه / کانال + مقایسهٔ درصد PC1 ---------- */
  var brandMixState = { scope: 'brand' };

  // هر سطر brandFacts به یک سطح تجمیع می‌شود تا دونات «سهم هر کدوم» ساخته شود.
  var BRAND_SCOPES = {
    brand: {
      title: 'برند', all: 'همه برندها', compare: 'درصد PC1 هر برند', center: 'مارجین برندها',
      key: function (f) { return f.brandId == null ? 'none' : 'b' + f.brandId; },
      label: function (f) { return f.brandTitle || 'بدون برند'; }
    },
    branch: {
      title: 'شعبه', all: 'همه شعب', compare: 'درصد PC1 هر شعبه', center: 'مارجین شعب',
      key: function (f) { return f.branchId == null ? 'none' : 's' + f.branchId; },
      label: function (f) { return f.branchTitle || 'بدون شعبه'; }
    },
    channel: {
      title: 'کانال', all: 'همه کانال‌ها', compare: 'درصد PC1 هر کانال', center: 'مارجین کانال‌ها',
      key: function (f) { return 'c' + (f.channelKey || 'none'); },
      label: function (f) { return f.channelLabel || 'بدون کانال'; }
    }
  };

  function aggregateBy(facts, scope) {
    var def = BRAND_SCOPES[scope], map = new Map();
    facts.forEach(function (f) {
      var key = def.key(f);
      if (!map.has(key)) map.set(key, { key: key, title: def.label(f), net: 0, qty: 0, food: 0, pack: 0 });
      var row = map.get(key);
      row.net += Number(f.coveredNet) || 0;
      row.qty += Number(f.coveredQuantity) || 0;
      row.food += Number(f.foodCost) || 0;
      row.pack += Number(f.packagingCost) || 0;
    });
    return Array.from(map.values()).map(function (row) {
      row.total = row.food + row.pack;
      row.margin = row.net - row.total;
      row.marginPct = row.net > 0 ? row.margin / row.net * 100 : null;
      return row;
    }).filter(function (row) { return row.net > 0 || row.margin !== 0; })
      .sort(function (a, b) { return b.margin - a.margin; });
  }

  function renderBrandMix(r, animate) {
    var facts = r.brandFacts || [], def = BRAND_SCOPES[brandMixState.scope];
    var rows = aggregateBy(facts, brandMixState.scope);
    var items = rows.filter(function (row) { return row.margin > 0; }).map(function (row, i) {
      return { label: row.title, value: row.margin, color: chartColors[i % chartColors.length] };
    });
    if (items.length) {
      var total = items.reduce(function (sum, row) { return sum + row.value; }, 0);
      UI.donut($('#fca-brand-mix'), {
        items: items,
        center: Object.assign(centerParts(total, 'netSales'), { label: def.center }),
        fmt: compactCash, fmtFull: cash, ariaLabel: 'سهم ' + def.title + ' از مارجین PC1'
      }, !animate);
    } else empty($('#fca-brand-mix'), 'برای این سطح، مارجینی ثبت نشده است.');

    // مقایسهٔ درصد PC1 در همین سطح: هر جزء چه سهمی از فروش پوشش‌دارش مارجین نگه می‌دارد.
    var host = $('#fca-brand-pc1');
    if (!host) return;
    var ranked = rows.filter(function (row) { return row.marginPct != null; })
      .sort(function (a, b) { return b.marginPct - a.marginPct; });
    if (!ranked.length) { host.innerHTML = ''; return; }
    host.innerHTML = '<p class="fca-bm-compare-title">' + esc(def.compare) + '</p><ul class="fca-bm-compare-list">' +
      ranked.map(function (row) {
        var index = Math.max(0, items.findIndex(function (item) { return item.label === row.title; }));
        return '<li><span class="fca-bm-name"><i style="--c:' + esc(chartColors[index % chartColors.length]) + '"></i>' + esc(row.title) + '</span>' +
          '<span class="fca-bm-bar"><i style="width:' + shareWidth(row.marginPct).toFixed(1) + '%"></i></span>' +
          '<bdi>' + esc(pct(row.marginPct)) + '</bdi></li>';
      }).join('') + '</ul>';
  }

  function initBrandMixControls() {
    var buttons = Array.prototype.slice.call(document.querySelectorAll('[data-bm-scope]'));
    if (!buttons.length) return;
    function setScope(scope) {
      if (!BRAND_SCOPES[scope]) return;
      brandMixState.scope = scope;
      buttons.forEach(function (button) {
        var on = button.dataset.bmScope === scope;
        button.classList.toggle('is-on', on);
        button.setAttribute('aria-pressed', String(on));
      });
      if (state.result) renderBrandMix(state.result, true);
    }
    buttons.forEach(function (button) {
      button.addEventListener('click', function () { setScope(button.dataset.bmScope); });
    });
    setScope(brandMixState.scope);
  }

  function initMixControls() {
    var host = $('#fca-results');
    if (!host) return;
    host.addEventListener('click', function (event) {
      var button = event.target.closest('[data-mix-target]');
      if (!button) return;
      var target = button.dataset.mixTarget;
      mixState[target] = button.dataset.mixMetric;
      Array.prototype.forEach.call(button.parentNode.querySelectorAll('[data-mix-target]'), function (tab) {
        tab.classList.toggle('is-on', tab === button);
        tab.setAttribute('aria-pressed', String(tab === button));
      });
      if (state.result) renderMix(state.result, target);
    });
  }

  /* نمودارهای سرتاسری: فروش (ریالی/تعدادی) و بهای‌ها، هر دو با تفکیک شعبه/برند/کانال. */
  var segmentState = { metric: 'netSales', scope: 'branch', channel: '' };
  var costState = { scope: 'brand', key: '' };

  var SCOPE_LABEL = { branch: 'شعبه', brand: 'برند', channel: 'کانال' };

  /** ردیف‌های یک سطح را به «کلید → روز → جمع» تبدیل می‌کند (چون هر سطر به کانال شکسته شده). */
  function segmentAggregate(rows) {
    var map = new Map();
    rows.forEach(function (row) {
      if (!map.has(row.key)) map.set(row.key, { key: row.key, label: row.label, totals: { netSales: 0, quantity: 0, foodCost: 0, packagingCost: 0 }, days: new Map() });
      var item = map.get(row.key);
      var net = Number(row.netSales) || 0, qty = Number(row.quantity) || 0;
      var food = Number(row.foodCost) || 0, pack = Number(row.packagingCost) || 0;
      item.totals.netSales += net; item.totals.quantity += qty;
      item.totals.foodCost += food; item.totals.packagingCost += pack;
      if (!item.days.has(row.date)) item.days.set(row.date, { netSales: 0, quantity: 0, foodCost: 0, packagingCost: 0 });
      var day = item.days.get(row.date);
      day.netSales += net; day.quantity += qty; day.foodCost += food; day.packagingCost += pack;
    });
    return Array.from(map.values()).sort(function (a, b) { return b.totals.netSales - a.totals.netSales; });
  }

  function fillChannelFilter(select, rows, current, allLabel) {
    if (!select) return '';
    var seen = new Map();
    rows.forEach(function (row) {
      if (row.channelKey && !seen.has(row.channelKey)) seen.set(row.channelKey, row.channelLabel || row.channelKey);
    });
    var html = '<option value="">' + esc(allLabel) + '</option>';
    Array.from(seen.entries()).forEach(function (entry) {
      html += '<option value="' + esc(entry[0]) + '">' + esc(entry[1]) + '</option>';
    });
    select.innerHTML = html;
    select.value = seen.has(current) ? current : '';
    return select.value;
  }

  function renderSegmentTrend(r) {
    var host = $('#fca-segment-trend');
    if (!host) return;
    var rows = r.segmentTrend || [];
    segmentState.channel = fillChannelFilter($('#fca-seg-channel'), rows, segmentState.channel, 'همه کانال‌ها');
    var channelField = $('#fca-seg-channel');
    if (channelField) {
      // در سطح «کانال» خودِ نمودار کانال‌ها را نشان می‌دهد؛ فیلتر کانال معنا ندارد.
      var byChannel = segmentState.scope === 'channel';
      channelField.disabled = byChannel;
      channelField.closest('.fca-seg-filter').hidden = byChannel;
    }

    var scoped = rows.filter(function (row) {
      return row.scope === segmentState.scope && (!segmentState.channel || row.channelKey === segmentState.channel);
    });
    var groups = segmentAggregate(scoped);
    var days = Array.from({ length: dayCount(r.current.from, r.current.to) }, function (_, i) { return shift(r.current.from, i); });
    var metric = segmentState.metric;
    var money = metric === 'netSales';
    var series = groups.map(function (item, i) {
      return {
        name: item.label,
        color: chartColors[i % chartColors.length],
        values: days.map(function (day) {
          var d = item.days.get(day);
          return d ? cashValue(d[metric]) : null;
        })
      };
    });
    var fmt = money
      ? function (n) { return n == null ? '—' : num(n); }
      : function (n) { return n == null ? '—' : fa(n) + ' عدد'; };
    var title = (money ? 'روند فروش ریالی' : 'روند فروش تعدادی') + ' به تفکیک ' + SCOPE_LABEL[segmentState.scope];
    trendChart(host, days, series, fmt, title);

    var legend = $('#fca-segment-legend');
    if (legend) {
      legend.innerHTML = series.map(function (line) {
        return '<li><i aria-hidden="true" style="--swatch:' + esc(line.color) + '"></i>' + esc(line.name) + '</li>';
      }).join('');
    }
  }

  var COST_COLORS = { packaging: '#4FC3F7', food: '#FF9B52', total: '#8B7CF6', margin: '#2BC155' };

  function renderCostTrend(r) {
    var host = $('#fca-cost-trend');
    if (!host) return;
    var rows = (r.segmentTrend || []).filter(function (row) { return row.scope === costState.scope; });

    // فهرست بخش‌ها برای فیلتر، از همان سطح انتخاب‌شده
    var select = $('#fca-cost-segment');
    if (select) {
      var labels = new Map();
      rows.forEach(function (row) { if (!labels.has(row.key)) labels.set(row.key, row.label); });
      select.innerHTML = '<option value="">همه</option>' + Array.from(labels.entries()).map(function (entry) {
        return '<option value="' + esc(entry[0]) + '">' + esc(entry[1]) + '</option>';
      }).join('');
      select.value = labels.has(costState.key) ? costState.key : '';
      costState.key = select.value;
    }

    var filtered = rows.filter(function (row) { return !costState.key || row.key === costState.key; });
    var days = Array.from({ length: dayCount(r.current.from, r.current.to) }, function (_, i) { return shift(r.current.from, i); });
    var totals = new Map();
    filtered.forEach(function (row) {
      if (!totals.has(row.date)) totals.set(row.date, { food: 0, pack: 0, net: 0 });
      var d = totals.get(row.date);
      d.food += Number(row.foodCost) || 0;
      d.pack += Number(row.packagingCost) || 0;
      d.net += Number(row.netSales) || 0;
    });
    function pick(key) {
      return days.map(function (day) {
        var d = totals.get(day);
        if (!d) return null;
        var total = d.food + d.pack;
        var value = key === 'food' ? d.food : key === 'pack' ? d.pack : key === 'total' ? total : d.net - total;
        return cashValue(value);
      });
    }
    var series = [
      { name: 'بهای بسته‌بندی', color: COST_COLORS.packaging, values: pick('pack') },
      { name: 'بهای غذا', color: COST_COLORS.food, values: pick('food') },
      { name: 'بهای کل', color: COST_COLORS.total, values: pick('total') },
      { name: 'مارجین PC1', color: COST_COLORS.margin, values: pick('margin') }
    ];
    var title = 'روند بهای بسته‌بندی، غذا، کل و مارجین به تفکیک ' + SCOPE_LABEL[costState.scope] +
      (costState.key ? ' · ' + (select ? select.options[select.selectedIndex].textContent : '') : '');
    trendChart(host, days, series, function (n) { return n == null ? '—' : num(n); }, title);

    var legend = $('#fca-cost-legend');
    if (legend) {
      legend.innerHTML = series.map(function (line) {
        return '<li><i aria-hidden="true" style="--swatch:' + esc(line.color) + '"></i>' + esc(line.name) + '</li>';
      }).join('');
    }
  }

  function setSegTab(host, attr, value) {
    host.querySelectorAll('.fca-seg-tab').forEach(function (tab) {
      if (!tab.hasAttribute(attr)) return;
      var on = tab.getAttribute(attr) === value;
      tab.classList.toggle('is-on', on);
      tab.setAttribute('aria-pressed', String(on));
    });
  }

  function initSegmentControls() {
    var salesHost = $('[data-fca-tile="segment-trend"]');
    if (salesHost) {
      salesHost.addEventListener('click', function (event) {
        var button = event.target.closest('.fca-seg-tab');
        if (!button) return;
        if (button.dataset.segMetric) { segmentState.metric = button.dataset.segMetric; setSegTab(salesHost, 'data-seg-metric', segmentState.metric); }
        if (button.dataset.segScope) { segmentState.scope = button.dataset.segScope; setSegTab(salesHost, 'data-seg-scope', segmentState.scope); }
        if (state.result) renderSegmentTrend(state.result);
      });
      var channel = $('#fca-seg-channel');
      if (channel) channel.addEventListener('change', function () {
        segmentState.channel = channel.value;
        if (state.result) renderSegmentTrend(state.result);
      });
    }

    var costHost = $('[data-fca-tile="cost-trend"]');
    if (costHost) {
      costHost.addEventListener('click', function (event) {
        var button = event.target.closest('.fca-seg-tab');
        if (!button || !button.dataset.costScope) return;
        costState.scope = button.dataset.costScope;
        costState.key = '';
        setSegTab(costHost, 'data-cost-scope', costState.scope);
        if (state.result) renderCostTrend(state.result);
      });
      var select = $('#fca-cost-segment');
      if (select) select.addEventListener('change', function () {
        costState.key = select.value;
        if (state.result) renderCostTrend(state.result);
      });
    }
  }

  function trendChart(host, labels, series, format, title) {
    var legend = host.nextElementSibling;
    var chartSeries = series.filter(function (line) { return line.values.some(function (value) { return value != null; }); });
    if (!chartSeries.length) { delete host._chart; legend.innerHTML = ''; empty(host, 'دادهٔ پوشش‌دار برای نمایش روند در دسترس نیست.'); return; }
    function label(i) {
      return chartSeries.map(function (line) { return line.name + ' ' + format(line.values[i]); }).join('، ');
    }
    UI.areaChart(host, { labels: labels, series: chartSeries, height: 218, yLeft: true, xLtr: true,
      fmtY: function (v) { return num(v, 0); },
      ariaLabel: title, fmtX: function (i) { return date(labels[i]).split('/').slice(1).join('/'); },
      ariaPoint: function (i) { return date(labels[i]) + '، ' + label(i); },
      tip: function (i) {
        return '<b>' + esc(date(labels[i])) + '</b>' + chartSeries.map(function (line) {
          return '<span class="tip-row"><i style="background:' + esc(line.color) + '"></i>' +
            '<span>' + esc(line.name) + '</span><bdi>' + esc(format(line.values[i])) + '</bdi></span>';
        }).join('');
      } });
    legend.innerHTML = '<ul class="fca-legend">' + chartSeries.map(function (line) {
      return '<li><i aria-hidden="true" style="--swatch:' + esc(line.color) + '"></i>' + esc(line.name) + '</li>';
    }).join('') + '</ul>';
  }

  function renderTrends(r, palette) {
    var rows = r.trend || [], dayMap = new Map(), byChannel = new Map();
    var days = Array.from({ length: dayCount(r.current.from, r.current.to) }, function (_, i) { return shift(r.current.from, i); });
    rows.forEach(function (row) {
      if (!byChannel.has(row.channelKey)) byChannel.set(row.channelKey, { label: row.channelLabel, days: new Map() });
      byChannel.get(row.channelKey).days.set(row.date, row.foodCostPct);
      if (!dayMap.has(row.date)) dayMap.set(row.date, { sales: 0, cost: 0, qty: 0, margin: 0 });
      var d = dayMap.get(row.date);
      d.sales += row.coveredNet;
      d.cost += cost(row);
      d.qty += Number(row.coveredQuantity) || 0;
      d.margin += row.coveredNet - cost(row);
    });
    var finance = [ ['فروش خالص پوشش‌دار', 'sales'], ['بهای غذا و بسته‌بندی', 'cost'], ['مارجین PC1', 'margin'] ].map(function (pair) {
      return { name: pair[0], color: TREND_COLORS[pair[1]], values: days.map(function (day) { return dayMap.has(day) ? cashValue(dayMap.get(day)[pair[1]]) : null; }) };
    });
    trendChart($('#fca-finance-trend'), days, finance, function (n) { return n == null ? '—' : num(n); }, 'روند فروش، بهای پوشش‌دار و مارجین');

    // روند شاخص‌های واحد: AIV = فروش پوشش‌دار ÷ تعداد پوشش‌دار، AICOGS = بها ÷ تعداد، AIPC1 = مارجین ÷ تعداد
    function perSale(key) {
      return days.map(function (day) {
        var d = dayMap.get(day);
        if (!d || !(d.qty > 0)) return null;
        return cashValue(d[key] / d.qty);
      });
    }
    var units = [
      { name: 'AIV', color: TREND_COLORS.sales, values: perSale('sales') },
      { name: 'AICOGS', color: TREND_COLORS.cost, values: perSale('cost') },
      { name: 'AIPC1', color: TREND_COLORS.margin, values: perSale('margin') }
    ];
    trendChart($('#fca-unit-trend'), days, units, function (n) { return n == null ? '—' : num(n); },
      'روند روزانهٔ AIV، AICOGS و AIPC1');
  }

  function dishList(material) {
    return '<ul class="fca-dishes">' + (material.dishes || []).map(function (dish) {
      return '<li><strong>' + esc(dish.title) + '</strong> · ' + esc(dish.channelLabel) + '<span class="muted">نرم از <bdi>' + esc(normFormat.format(dish.baseNorm)) + '</bdi> به <bdi>' + esc(normFormat.format(dish.currentNorm)) +
        '</bdi> ' + esc(material.unit || '') + ' برای هر واحد غذا · سهم نرم <bdi>' + esc(pp(dish.normPct)) + '</bdi></span>' +
        '<span class="muted">نرخ واحد ماده از <bdi>' + esc(cash(dish.baseRate)) + '</bdi> به <bdi>' + esc(cash(dish.currentRate)) +
        '</bdi> · سهم نرخ <bdi>' + esc(pp(dish.ratePct)) + '</bdi></span></li>';
    }).join('') + '</ul>';
  }

  /** یک ستون اثر: برچسب درصدی به‌همراه میلهٔ نسبی نسبت به بزرگ‌ترین اثر جدول. */
  function effectCell(value, scale, label) {
    var width = scale > 0 ? Math.min(100, Math.abs(value || 0) / scale * 100) : 0;
    return '<td class="fca-mt-cell"><div class="fca-mt-effect">' +
      '<bdi class="fca-cell-delta ' + signClass(value) + '">' + esc(pp(value)) + '</bdi>' +
      '<span class="fca-mt-bar ' + (value < 0 ? 'is-down' : 'is-up') + '" style="--w:' + width.toFixed(1) + '%" aria-hidden="true"><i></i></span>' +
      '</div><span class="fca-mt-hint">' + esc(label) + '</span></td>';
  }

  /* ---------- جدول عملکرد برندها و محصولات ---------- */
  var brandTableOpen = new Set();

  function unitMetrics(net, qty, food, pack) {
    var total = food + pack, margin = net - total;
    return { net: net, qty: qty, food: food, pack: pack, total: total, margin: margin,
      aiv: qty > 0 ? net / qty : null,
      aicogs: qty > 0 ? total / qty : null,
      aipc1: qty > 0 ? margin / qty : null,
      marginPct: net > 0 ? margin / net * 100 : null };
  }

  // واحد یک‌بار در سرستون اعلام می‌شود؛ داخل سلول‌ها فقط عدد می‌آید.
  // واحد جدول همان واحد کل صفحه است؛ سلول‌ها فقط عدد دارند.
  function millionNumber(value) { return num(cashValue(value), 0); }
  function thousandNumber(value) { return num(cashValue(value), 0); }

  function brandCells(m) {
    return '<td class="is-qty"><bdi>' + esc(fa(Math.round(m.qty))) + '</bdi></td>' +
      '<td class="is-money"><bdi>' + esc(thousandNumber(m.net)) + '</bdi></td>' +
      '<td class="is-money"><bdi>' + esc(thousandNumber(m.food)) + '</bdi></td>' +
      '<td class="is-money"><bdi>' + esc(thousandNumber(m.pack)) + '</bdi></td>' +
      '<td class="is-money is-total"><bdi>' + esc(thousandNumber(m.total)) + '</bdi></td>' +
      '<td class="is-unit"><bdi>' + esc(thousandNumber(m.aiv)) + '</bdi></td>' +
      '<td class="is-unit"><bdi>' + esc(thousandNumber(m.aicogs)) + '</bdi></td>' +
      '<td class="is-unit"><bdi>' + esc(thousandNumber(m.aipc1)) + '</bdi></td>' +
      '<td class="is-margin"><bdi>' + esc(thousandNumber(m.margin)) + '</bdi>' +
        '<span class="fca-bt-gauge" aria-hidden="true"><i style="width:' + shareWidth(m.marginPct).toFixed(1) + '%"></i></span>' +
        '<small class="fca-bt-pct">' + esc(pct(m.marginPct)) + '</small></td>';
  }

  /** تجمیع سطرهای یک برند به سطح محصول برای دریل‌داون. */
  function productRows(facts, brandKey) {
    var map = new Map();
    facts.forEach(function (f) {
      if ((f.brandId == null ? 'none' : String(f.brandId)) !== brandKey) return;
      var key = String(f.pfaId);
      if (!map.has(key)) map.set(key, { title: f.productTitle || '#' + f.pfaId, net: 0, qty: 0, food: 0, pack: 0, channels: new Set() });
      var row = map.get(key);
      row.net += Number(f.coveredNet) || 0;
      row.qty += Number(f.coveredQuantity) || 0;
      row.food += Number(f.foodCost) || 0;
      row.pack += Number(f.packagingCost) || 0;
      if (f.channelLabel) row.channels.add(f.channelLabel);
    });
    return Array.from(map.values()).sort(function (a, b) { return b.net - a.net; });
  }

  function renderBrandTable(r) {
    var host = $('#fca-brand-table');
    if (!host) return;
    var facts = r.brandFacts || [];
    if (!facts.length) { empty(host, 'برای این بازه دادهٔ برندی روی فروش پوشش‌دار ثبت نشده است.'); return; }
    var brands = aggregateBy(facts, 'brand');
    var all = unitMetrics(
      brands.reduce(function (sum, b) { return sum + b.net; }, 0),
      brands.reduce(function (sum, b) { return sum + b.qty; }, 0),
      brands.reduce(function (sum, b) { return sum + b.food; }, 0),
      brands.reduce(function (sum, b) { return sum + b.pack; }, 0));
    var totalNet = brands.reduce(function (sum, b) { return sum + Math.max(0, b.net); }, 0) || 1;

    var head = '<thead>' +
      '<tr class="fca-bt-groups">' +
        '<th scope="col" class="fca-bt-c-name" rowspan="2">برند و محصول</th>' +
        '<th scope="colgroup" colspan="2">فروش</th>' +
        '<th scope="colgroup" colspan="3">بهای تمام‌شده</th>' +
        '<th scope="colgroup" colspan="3">شاخص هر فروش</th>' +
        '<th scope="colgroup" colspan="1">مارجین</th>' +
      '</tr>' +
      '<tr class="fca-bt-cols">' +
        '<th scope="col">تعداد</th>' +
        '<th scope="col">ریالی</th>' +
        '<th scope="col">بهای غذا</th>' +
        '<th scope="col">بسته‌بندی</th>' +
        '<th scope="col">بهای کل</th>' +
        '<th scope="col">AIV</th>' +
        '<th scope="col">AICOGS</th>' +
        '<th scope="col">AIPC1</th>' +
        '<th scope="col">PC1</th>' +
      '</tr></thead>';

    var body = brands.map(function (brand, index) {
      var key = brand.key.replace(/^b/, '');
      var m = unitMetrics(brand.net, brand.qty, brand.food, brand.pack);
      var products = productRows(facts, key);
      var open = brandTableOpen.has(key);
      var share = Math.max(0, brand.net) / totalNet * 100;
      var color = chartColors[index % chartColors.length];

      var brandRow = '<tr class="fca-bt-brand' + (open ? ' is-open' : '') + '" data-brand-key="' + esc(key) +
        '" tabindex="0" role="button" aria-expanded="' + open + '" style="--c:' + esc(color) + '">' +
        '<th scope="row" class="fca-bt-c-name"><span class="fca-bt-cell">' +
          '<span class="fca-bt-swatch" aria-hidden="true"></span>' +
          '<span class="fca-bt-label"><span class="fca-bt-title">' + esc(brand.title) + '</span>' +
            '<span class="fca-bt-meta">' + esc(fa(products.length)) + ' محصول · ' +
              esc(pct(share)) + ' از فروش</span></span>' +
          '<i class="ti ti-chevron-down fca-bt-caret" aria-hidden="true"></i>' +
        '</span></th>' + brandCells(m) + '</tr>';

      if (!open) return brandRow;
      return brandRow + products.map(function (product) {
        var pm = unitMetrics(product.net, product.qty, product.food, product.pack);
        return '<tr class="fca-bt-product" style="--c:' + esc(color) + '">' +
          '<th scope="row" class="fca-bt-c-name"><span class="fca-bt-cell">' +
            '<span class="fca-bt-rail" aria-hidden="true"></span>' +
            '<span class="fca-bt-label"><span class="fca-bt-title">' + esc(product.title) + '</span>' +
            '<span class="fca-bt-chips">' + Array.from(product.channels).map(function (c) {
              return '<span>' + esc(c) + '</span>';
            }).join('') + '</span></span></span></th>' +
          brandCells(pm) + '</tr>';
      }).join('');
    }).join('');

    var cols = '<colgroup><col class="fca-bt-col-name"><col class="fca-bt-col-qty"><col class="fca-bt-col-net">' +
      '<col class="fca-bt-col-cost"><col class="fca-bt-col-cost"><col class="fca-bt-col-total">' +
      '<col class="fca-bt-col-unit"><col class="fca-bt-col-unit"><col class="fca-bt-col-unit"><col class="fca-bt-col-margin"></colgroup>';

    var openAll = brands.length > 0 && brands.every(function (brand) { return brandTableOpen.has(brand.key.replace(/^b/, '')); });

    host.innerHTML =
      '<div class="fca-bt-summary">' +
        '<span class="fca-bt-chip is-unit"><i class="ti ti-ruler-measure" aria-hidden="true"></i><span>واحد</span><bdi>' + esc(unitLabel()) + '</bdi></span>' +
        '<span class="fca-bt-chip"><i class="ti ti-building-store" aria-hidden="true"></i><span>برند</span><bdi>' + esc(fa(brands.length)) + '</bdi></span>' +
        '<span class="fca-bt-chip is-sales"><i class="ti ti-coins" aria-hidden="true"></i><span>فروش پوشش‌دار</span><bdi>' + esc(thousandNumber(all.net)) + '</bdi></span>' +
        '<span class="fca-bt-chip is-cost"><i class="ti ti-receipt-2" aria-hidden="true"></i><span>بهای کل</span><bdi>' + esc(thousandNumber(all.total)) + '</bdi></span>' +
        '<span class="fca-bt-chip is-margin"><i class="ti ti-chart-pie" aria-hidden="true"></i><span>مارجین</span><bdi>' + esc(thousandNumber(all.margin)) + '</bdi><em>' + esc(pct(all.marginPct)) + '</em></span>' +
        '<button type="button" class="fca-bt-expand" data-bt-expand="' + (openAll ? 'close' : 'open') + '">' +
          '<i class="ti ti-' + (openAll ? 'chevrons-up' : 'chevrons-down') + '" aria-hidden="true"></i>' +
          (openAll ? 'بستن همه' : 'باز کردن همه') + '</button>' +
      '</div>' +
      '<div class="fca-bt-wrap"><table class="fca-bt-table">' + cols + head +
      '<tbody>' + body + '</tbody>' +
      '<tfoot><tr><th scope="row" class="fca-bt-c-name">جمع برندها</th>' + brandCells(all) + '</tr></tfoot>' +
      '</table></div>';
  }

  function initBrandTable() {
    var host = $('#fca-brand-table');
    if (!host) return;
    function toggle(row) {
      var key = row.dataset.brandKey;
      if (brandTableOpen.has(key)) brandTableOpen.delete(key); else brandTableOpen.add(key);
      if (state.result) renderBrandTable(state.result);
    }
    host.addEventListener('click', function (event) {
      var expand = event.target.closest('[data-bt-expand]');
      if (expand) {
        var open = expand.dataset.btExpand === 'open';
        brandTableOpen.clear();
        if (open && state.result) {
          (state.result.brandFacts ? aggregateBy(state.result.brandFacts, 'brand') : []).forEach(function (brand) {
            brandTableOpen.add(brand.key.replace(/^b/, ''));
          });
        }
        if (state.result) renderBrandTable(state.result);
        return;
      }
      var row = event.target.closest('tr.fca-bt-brand');
      if (row) toggle(row);
    });
    host.addEventListener('keydown', function (event) {
      if (event.key !== 'Enter' && event.key !== ' ') return;
      var row = event.target.closest('tr.fca-bt-brand');
      if (!row) return;
      event.preventDefault();
      toggle(row);
    });
  }

  function renderMaterials() {
    var host = $('#fca-materials'), result = state.result;
    if (!result || !result.effects.attributionAvailable) {
      empty(host, result?.model === 2 ? 'برای غذاهای مشترک دو بازه جزئیات قابل مقایسهٔ مواد موجود نیست.'
        : 'پس از ذخیرهٔ اجراهای بهای تمام‌شده با جزئیات مواد در هر دو بازه، سهم مواد قابل نمایش است.');
      return;
    }
    var search = J.toEn($('#fca-material-search').value).trim().replace(/‌/g, ' ');
    var sort = $('#fca-material-sort').value;
    var all = (result.ingredients || []).filter(function (m) { return m.normPct || m.ratePct || m.normCost || m.rateCost; });
    var rows = all.filter(function (m) { return !search ||
      (m.title || '').replace(/‌/g, ' ').includes(search) || String(m.code || '').includes(search); });

    function totalPct(m) { return (Number(m.normPct) || 0) + (Number(m.ratePct) || 0); }
    function totalCost(m) { return (Number(m.normCost) || 0) + (Number(m.rateCost) || 0); }
    rows.sort(function (a, b) {
      switch (sort) {
        case 'norm-up': return (Number(b.normPct) || 0) - (Number(a.normPct) || 0);
        case 'rate-up': return (Number(b.ratePct) || 0) - (Number(a.ratePct) || 0);
        case 'total-down': return totalPct(a) - totalPct(b);
        case 'cost': return totalCost(b) - totalCost(a);
        case 'name': return String(a.title).localeCompare(String(b.title), 'fa');
        default: return totalPct(b) - totalPct(a);
      }
    });
    if (!rows.length) {
      empty(host, search ? 'ماده‌ای با این نام یا کد پیدا نشد.' : 'در مواد قابل مقایسه تغییری در نرم یا نرخ ثبت نشد.');
      return;
    }

    var sumNorm = 0, sumRate = 0, sumCost = 0, sumAbsCost = 0;
    all.forEach(function (m) {
      sumNorm += Number(m.normPct) || 0;
      sumRate += Number(m.ratePct) || 0;
      sumCost += totalCost(m);
      sumAbsCost += Math.abs(totalCost(m));
    });
    var scale = Math.max.apply(null, all.map(function (m) {
      return Math.max(Math.abs(Number(m.normPct) || 0), Math.abs(Number(m.ratePct) || 0));
    }).concat([0]));

    var pageCount = Math.ceil(rows.length / pageSize);
    state.page = Math.min(state.page, pageCount - 1);
    var visible = rows.slice(state.page * pageSize, (state.page + 1) * pageSize);

    host.innerHTML =
      '<div class="fca-material-summary">' +
        '<span class="fca-mt-chip"><i class="ti ti-meat" aria-hidden="true"></i>' + esc(fa(rows.length)) + ' ماده</span>' +
        '<span class="fca-mt-chip is-up"><i class="ti ti-arrow-up-right" aria-hidden="true"></i>اثر نرم <bdi>' + esc(pp(sumNorm)) + '</bdi></span>' +
        '<span class="fca-mt-chip is-up"><i class="ti ti-arrow-up-right" aria-hidden="true"></i>اثر نرخ <bdi>' + esc(pp(sumRate)) + '</bdi></span>' +
        '<span class="fca-mt-chip is-total"><i class="ti ti-sigma" aria-hidden="true"></i>اثر کل <bdi>' + esc(pp(sumNorm + sumRate)) + '</bdi></span>' +
        '<span class="fca-mt-chip"><i class="ti ti-cash" aria-hidden="true"></i>معادل مبلغی <bdi title="' + esc(cash(sumCost)) + '">' + esc(compactCash(sumCost)) + '</bdi></span>' +
      '</div>' +
      '<div class="fca-material-wrap"><table class="fca-material-table"><thead><tr>' +
        '<th scope="col">ماده و غذاهای تحت تأثیر</th>' +
        '<th scope="col">اثر نرمی</th>' +
        '<th scope="col">اثر نرخ</th>' +
        '<th scope="col">اثر کل</th>' +
        '<th scope="col">سهم از تغییر</th>' +
        '<th scope="col">معادل مبلغی</th>' +
      '</tr></thead><tbody>' +
      visible.map(function (m) {
        var share = sumAbsCost > 0 ? Math.abs(totalCost(m)) / sumAbsCost * 100 : 0;
        var dishCount = (m.dishes || []).length;
        return '<tr>' +
          '<td class="fca-mt-name"><details><summary>' + esc(m.title) +
            (m.code ? '<bdi class="fca-mt-code">' + esc(m.code) + '</bdi>' : '') +
            (m.packaging ? '<span class="fca-mt-tag">بسته‌بندی</span>' : '') +
            (dishCount ? '<span class="fca-mt-tag is-plain">' + esc(fa(dishCount)) + ' غذا</span>' : '') +
            '</summary>' + dishList(m) + '</details></td>' +
          effectCell(Number(m.normPct) || 0, scale, 'تغییر مقدار در دستور') +
          effectCell(Number(m.ratePct) || 0, scale, 'تغییر نرخ ماده') +
          '<td class="fca-mt-cell"><bdi class="fca-mt-total ' + signClass(totalPct(m)) + '">' + esc(pp(totalPct(m))) + '</bdi>' +
            '<span class="fca-mt-hint">نرم + نرخ</span></td>' +
          '<td class="fca-mt-cell"><div class="fca-mt-share"><span style="--w:' + share.toFixed(1) + '%"><i></i></span><bdi>' + esc(fa(Math.round(share))) + '٪</bdi></div></td>' +
          '<td class="fca-mt-cell"><bdi class="fca-mt-cost" title="' + esc(cash(totalCost(m))) + '">' + esc(compactCash(totalCost(m))) + '</bdi>' +
            '<span class="fca-mt-hint">نرم ' + esc(fa(Math.round(Math.abs(Number(m.normCost) || 0) / (Math.abs(totalCost(m)) || 1) * 100))) +
            '٪ · نرخ ' + esc(fa(Math.round(Math.abs(Number(m.rateCost) || 0) / (Math.abs(totalCost(m)) || 1) * 100))) + '٪</span></td>' +
          '</tr>';
      }).join('') +
      '</tbody><tfoot><tr>' +
        '<th scope="row">جمع ' + esc(fa(rows.length)) + ' ماده</th>' +
        '<td><bdi class="fca-cell-delta ' + signClass(sumNorm) + '">' + esc(pp(sumNorm)) + '</bdi></td>' +
        '<td><bdi class="fca-cell-delta ' + signClass(sumRate) + '">' + esc(pp(sumRate)) + '</bdi></td>' +
        '<td><bdi class="fca-mt-total ' + signClass(sumNorm + sumRate) + '">' + esc(pp(sumNorm + sumRate)) + '</bdi></td>' +
        '<td><bdi>' + esc(fa(100)) + '٪</bdi></td>' +
        '<td><bdi class="fca-mt-cost" title="' + esc(cash(sumCost)) + '">' + esc(compactCash(sumCost)) + '</bdi></td>' +
      '</tr></tfoot></table></div>' +
      (pageCount > 1 ? '<div class="fca-pager"><button type="button" class="btn ghost sm" data-fca-page="-1"' + (state.page ? '' : ' disabled') + '>قبلی</button><span>صفحهٔ ' + fa(state.page + 1) + ' از ' + fa(pageCount) + '</span><button type="button" class="btn ghost sm" data-fca-page="1"' + (state.page + 1 < pageCount ? '' : ' disabled') + '>بعدی</button></div>' : '');
  }

  function renderNotes(r) {
    var e = r.effects;
    $('#fca-notes').innerHTML = '<ul><li>فودکاست بر پایهٔ فروش خالص پوشش‌دار و مجموع بهای غذا و بسته‌بندی است.</li>' +
      '<li>پوشش فروش در دورهٔ گزارش <bdi>' + esc(pct(r.current.coveragePct)) + '</bdi> و در دورهٔ مبنا <bdi>' + esc(pct(r.base.coveragePct)) + '</bdi> است.</li>' +
      (r.model === 2 ? '<li>مدل ۲ دستور غذای روز فروش را با قیمت‌های HIFO تاریخ ارزیابی یکسان برای هر دو بازه محاسبه می‌کند.</li>'
        : '<li>مدل ۱ برای هر روز فروش از اجرای ذخیره‌شدهٔ HIFO همان روز یا آخرین اجرای قبل از آن استفاده می‌کند.</li>') +
      '<li>مارجین PC1 از کسر بهای غذا و بسته‌بندی از فروش خالص پوشش‌دار به دست می‌آید؛ پس با همین مخرج، بهای کل و مارجین PC1 روی هم ۱۰۰٪ می‌شوند.</li>' +
      '<li>همهٔ نسبت‌ها (سهم بها، مارجین، AIV، AICOGS و AIPC1) بر مبنای فروش و تعداد پوشش‌دار گرفته می‌شوند؛ یعنی همان بخشی از فروش که بهای معتبر دارد.</li>' +
      '<li>کارت کل فروش، مبلغ کل و سهم آن را که بهای کامل دارد نشان می‌دهد؛ باقی‌مانده فروش بدون بهای معتبر است، نه تخفیف.</li>' +
      '<li>اثر نرمی، تغییر مقدار استاندارد هر ماده در دستور غذا را با نرخ مبنا و تعداد فروش بازهٔ گزارش می‌سنجد. مادهٔ تازه با نرخ بازهٔ گزارش سنجیده می‌شود.</li>' +
      '<li>اثر نرخ از تغییر نرخ ماده با مقدار استاندارد بازهٔ گزارش به دست می‌آید. سایر عوامل شامل تغییر فروش، ترکیب غذاها و بخش فاقد جزئیات قابل مقایسه است.</li>' +
      (e.attributionAvailable ? '<li>پوشش انتساب مواد از فروش پوشش‌دار در مبنا ' + esc(pct(e.comparableBasePct)) + ' و در گزارش ' + esc(pct(e.comparableCurrentPct)) + ' بود.</li>' : '') +
      (r.warnings || []).map(function (warning) { return '<li>' + esc(warning) + '</li>'; }).join('') + '</ul>';
  }

  function render(r) {
    $('#fca-results').hidden = false;
    renderKpis(r); renderMargin(r); renderBridge(r); renderMix(r, 'all'); renderSegmentTrend(r); renderCostTrend(r);
    renderTrends(r, chartColors);
    renderMaterials(); renderBrandTable(r); renderNotes(r);
  }

  async function calculateModel2(filters, periods, status) {
    var branches = filters.getAll('branchIds').map(Number);
    var ranges = new Set();
    for (var period of periods) {
      var baseline = period === 'base';
      var from = filters.get(baseline ? 'baseFrom' : 'from'), to = filters.get(baseline ? 'baseTo' : 'to');
      var range = from + '/' + to;
      if (ranges.has(range)) continue;
      ranges.add(range);
      var response = await App.post('/api/hifo/model2/runs', {
        from: from, to: to,
        evalDate: filters.get('evalDate'), branchId: branches.length === 1 ? branches[0] : null, branchIds: branches
      });
      if (!response.ok || !response.data?.id) throw new Error(response.data?.message || 'شروع محاسبه مدل ۲ ناموفق بود.');
      var job = response.data;
      while (job.status === 'Running') {
        status.textContent = (baseline ? 'بازهٔ مبنا' : 'بازهٔ گزارش') + ' · ' + (job.message || 'در حال محاسبهٔ مدل ۲…');
        await new Promise(function (resolve) { setTimeout(resolve, 1000); });
        var update = await App.get('/api/hifo/model2/runs/' + encodeURIComponent(job.id));
        if (!update.ok || !update.data) throw new Error(update.data?.message || 'وضعیت محاسبه دریافت نشد. دوباره تلاش کنید.');
        job = update.data;
      }
      if (job.status !== 'Succeeded') throw new Error(job.message || 'محاسبه مدل ۲ ناموفق بود.');
    }
  }

  async function run(calculate, opts) {
    var status = $('#fca-status'), model2Button = $('#fca-model2-run'), filters = new URLSearchParams();
    var filterToggle = $('#fca-filter-toggle');
    var auto = !!(opts && opts.auto), keepOpen = !!(opts && opts.keepOpen);
    if (state.busy) { state.pending = { calculate: calculate, opts: opts }; return; }
    Object.keys(dateFields).forEach(function (key) { filters.set(key, J.jval($(dateFields[key])) || ''); });
    if (Object.keys(dateFields).some(function (key) { return !filters.get(key); }) || filters.get('from') > filters.get('to') || filters.get('baseFrom') > filters.get('baseTo')) {
      if (!auto) status.textContent = 'تاریخ هر دو بازه را به ترتیب درست وارد کنید.';
      return;
    }
    if (dayCount(filters.get('from'), filters.get('to')) > 93 || dayCount(filters.get('baseFrom'), filters.get('baseTo')) > 93) {
      if (!auto) status.textContent = 'هر بازه حداکثر ۹۳ روز است.';
      return;
    }
    if (filters.get('baseTo') >= filters.get('from')) {
      if (!auto) status.textContent = 'دورهٔ مبنا باید کاملا پیش از دورهٔ گزارش باشد.';
      return;
    }
    var rangeLevels = w.FcaDateRange ? w.FcaDateRange.levels() : null;
    var baseLevel = rangeLevels && rangeLevels.base;
    var reportLevelValue = rangeLevels && rangeLevels.report;
    if (!baseLevel || !reportLevelValue) {
      baseLevel = w.FcaDateRange && w.FcaDateRange.levelOf(filters.get('baseFrom'), filters.get('baseTo'));
      reportLevelValue = w.FcaDateRange && w.FcaDateRange.levelOf(filters.get('from'), filters.get('to'));
    }
    if (w.FcaDateRange && baseLevel !== reportLevelValue) {
      if (!auto) status.textContent = 'دورهٔ مبنا باید هم‌نوع دورهٔ گزارش باشد: روز با روز، هفته با هفته، ماه با ماه، سال با سال.';
      return;
    }
    var model = $('#fca-model').value;
    filters.set('model', model);
    if (model === '2') {
      var evaluation = J.jval($('#fca-eval'));
      if (!evaluation || evaluation < filters.get('to') || evaluation < filters.get('baseTo')) {
        if (!auto) status.textContent = 'تاریخ ارزیابی مدل ۲ باید معتبر و برابر یا بعد از پایان هر دو بازه باشد.';
        return;
      }
      filters.set('evalDate', evaluation);
    }
    $('#fca-filters').querySelectorAll('.fca-choice:not([data-single])').forEach(function (picker) {
      selectedOptions(picker).forEach(function (input) { filters.append(picker.dataset.query, input.value); });
      if (!keepOpen) picker.open = false;
    });
    var focusFilterToggle = filterToggle.getClientRects().length && $('#fca-filter-fields').contains(document.activeElement);
    var controls = Array.from($('#fca-filters').querySelectorAll('input, select, button'));
    state.busy = true;
    if (!auto) controls.forEach(function (control) { control.disabled = true; });
    $('#fca-filters').setAttribute('aria-busy', 'true');
    if (!auto) {
      $('#fca-loading').hidden = false;
      state.result = null;
      $('#fca-results').hidden = true;
    }
    model2Button.hidden = true;
    status.textContent = 'در حال خواندن فروش و محاسبات بهای ذخیره‌شده…';
    try {
      var response = await App.get(endpoint + '?' + filters.toString());
      if (model === '2' && calculate && response.data?.missingPeriods?.length) {
        try {
          await calculateModel2(filters, response.data.missingPeriods, status);
        } catch (error) {
          status.textContent = error.message;
          model2Button.hidden = false;
          return;
        }
        response = await App.get(endpoint + '?' + filters.toString());
      }
      if (!response.ok || !response.data?.current) {
        status.textContent = response.data?.message || 'دریافت داشبورد ناموفق بود. دوباره تلاش کنید.';
        model2Button.hidden = !(model === '2' && response.data?.missingPeriods?.length);
        return;
      }
      var r = response.data;
      state.result = r;
      state.page = 0;
      if (!auto) refreshChoices(r);
      if (focusFilterToggle) {
        filterToggle.disabled = false;
        filterToggle.focus();
      }
      filterToggle.setAttribute('aria-expanded', 'false');
      var modelLabel = r.model === 2 ? 'مدل ۲ · ارزیابی ' + date(r.evalDate) : 'مدل ۱';
      status.textContent = modelLabel + ' · گزارش ' + date(r.current.from) + ' تا ' + date(r.current.to) +
        ' · مبنا ' + date(r.base.from) + ' تا ' + date(r.base.to) + ' · واحد ' + unitLabel();
      render(r);
    } catch (error) {
      state.result = null;
      $('#fca-results').hidden = true;
      status.textContent = 'دریافت داشبورد ناموفق بود. دوباره تلاش کنید.';
      console.error(error);
    } finally {
      state.busy = false;
      $('#fca-filters').removeAttribute('aria-busy');
      $('#fca-loading').hidden = true;
      if (!auto) controls.forEach(function (control) { control.disabled = false; });
      if (state.pending) {
        var next = state.pending;
        state.pending = null;
        run(next.calculate, next.opts);
      }
    }
  }

  function open(options) {
    state.currency = options.currency || 'ریال';
    if (state.initialized) { if (state.result) render(state.result); return; }
    state.initialized = true;
    // پیش‌فرض: دورهٔ گزارش روی هفتهٔ آخر (شنبه تا جمعه) و مبنا روی هفتهٔ قبل.
    var lastWeek = w.FcaDateRange.lastWeek(options.today || J.todayTehran());
    J.setJ($('#fca-from'), lastWeek.from); J.setJ($('#fca-to'), lastWeek.to);
    J.setJ($('#fca-base-from'), lastWeek.baseFrom); J.setJ($('#fca-base-to'), lastWeek.baseTo);
    J.setJ($('#fca-eval'), options.today || J.todayTehran());
    $('#fca-filters').addEventListener('submit', function (e) { e.preventDefault(); run(); });
    // فیلترها خودکار اعمال می‌شوند؛ دکمهٔ «به‌روزرسانی» فقط اجباری‌کردن همین کار است.
    var autoTimer = null;
    function datesReady() {
      var values = Object.keys(dateFields).map(function (key) { return J.jval($(dateFields[key])); });
      if (values.some(function (value) { return !value; })) return false;
      return values[0] <= values[1] && values[2] <= values[3];
    }
    function scheduleAuto() {
      clearTimeout(autoTimer);
      autoTimer = setTimeout(function () {
        if (!datesReady()) return;
        if (!$('#fca-eval-field').hidden) {
          var evaluation = J.jval($('#fca-eval'));
          if (!evaluation) { $('#fca-status').textContent = 'تاریخ ارزیابی مدل ۲ را وارد کنید.'; return; }
        }
        run(false, { auto: true, keepOpen: true });
      }, 450);
    }
    $('#fca-filters').addEventListener('change', function (e) {
      if (e.target.matches('input[type=checkbox], input[type=radio], #fca-eval, input.jdate')) scheduleAuto();
    });
    // کنترل‌های دوره: پس از «اعمال» در پاپ‌آور، فیلترها خودکار به‌روز می‌شوند.
    Array.prototype.forEach.call($('#fca-filters').querySelectorAll('[data-fca-range]'), function (host) {
      host.onApply = scheduleAuto;
    });
    $('#fca-filters').addEventListener('input', function (e) {
      if (e.target.classList.contains('jdate')) scheduleAuto();
    });
    $('#fca-filter-toggle').addEventListener('click', function (event) {
      var toggle = event.currentTarget;
      toggle.setAttribute('aria-expanded', String(toggle.getAttribute('aria-expanded') !== 'true'));
    });
    var modelChoice = $('#fca-model-choice');
    if (modelChoice) {
      modelChoice.addEventListener('change', function (event) {
        var input = event.target.closest('input[name=fca-model-option]');
        if (!input) return;
        $('#fca-model').value = input.value;
        $('#fca-model-selection').textContent = input.parentNode.textContent.trim();
        $('#fca-eval-field').hidden = input.value !== '2';
        $('#fca-model2-run').hidden = true;
        modelChoice.open = false;
        // تاریخ ارزیابی نباید پیش از پایان بازه‌ها باشد؛ وگرنه اعمال فیلتر بی‌صدا رد می‌شود.
        if (input.value === '2') {
          var lastEnd = ['#fca-to', '#fca-base-to'].map(function (id) { return J.jval($(id)); })
            .filter(Boolean).sort().pop();
          var evaluation = J.jval($('#fca-eval'));
          if (lastEnd && (!evaluation || evaluation < lastEnd)) J.setJ($('#fca-eval'), lastEnd);
        }
      });
    }
    $('#fca-model2-run').addEventListener('click', function () { run(true); });
    if (w.FcaDateRange) {
      w.FcaDateRange.init().forEach(function (range) { range.refresh(); });
    }
    initSegmentControls();
    initMixControls();
    initBrandMixControls();
    initBrandTable();
    var pickers = $('#fca-filters').querySelectorAll('.fca-choice');
    pickers.forEach(function (picker) {
      picker.addEventListener('change', function (event) {
        if (event.target.type !== 'checkbox') return;
        if (!event.target.value) selectedOptions(picker).forEach(function (input) { input.checked = false; });
        updateSelection(picker);
        if (picker.id === 'fca-brand') updateMenuOptions();
      });
      picker.addEventListener('keydown', function (event) {
        if (event.key !== 'Escape' || !picker.open) return;
        event.preventDefault();
        picker.open = false;
        picker.querySelector('summary').focus();
      });
    });
    document.addEventListener('click', function (event) {
      pickers.forEach(function (picker) { if (!picker.contains(event.target)) picker.open = false; });
    });
    ['#fca-material-search', '#fca-material-sort'].forEach(function (id) {
      $(id).addEventListener(id.endsWith('search') ? 'input' : 'change', function () { state.page = 0; renderMaterials(); });
    });
    $('#fca-materials').addEventListener('click', function (e) {
      var button = e.target.closest('[data-fca-page]');
      if (!button) return;
      state.page += Number(button.dataset.fcaPage);
      renderMaterials();
    });
    run();
  }

  w.FoodCostAnalysisView = { open: open };
})(window);
