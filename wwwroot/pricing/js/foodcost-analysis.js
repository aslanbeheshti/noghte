(function (w) {
  'use strict';
  var $ = App.$, esc = App.esc, fa = App.fa2;
  var endpoint = '/api/dashboard/channel-food-cost-analysis';
  var dateFields = { from: '#fca-from', to: '#fca-to', baseFrom: '#fca-base-from', baseTo: '#fca-base-to' };
  var state = { initialized: false, busy: false, pending: null, currency: 'ریال', result: null, page: 0, catalogBrands: [], catalogMenus: [] };
  var pageSize = 20;
  var normFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 6 });
  var chartColors = ['#5B4CF0', '#2BC155', '#FF9B52', '#4FC3F7', '#F263A6', '#8B7CF6', '#FF4A55', '#A3A1B8'];
  var reducedMotion = w.matchMedia('(prefers-reduced-motion: reduce)');
  var previousNumbers = new Map();

  function date(iso) { return iso ? J.isoToJ(iso) : '—'; }
  function shift(iso, days) {
    var d = new Date(iso + 'T00:00:00Z');
    d.setUTCDate(d.getUTCDate() + days);
    return d.toISOString().slice(0, 10);
  }
  function dayCount(from, to) { return (Date.parse(to) - Date.parse(from)) / 86400000 + 1; }
  function cashValue(value) { return state.currency === 'تومان' ? value / 10 : value; }
  function cash(value) { return value == null ? '—' : fa(cashValue(value)) + ' ' + state.currency; }
  function compactCash(value) { return value == null ? '—' : UI.shortNum(cashValue(value)) + ' ' + state.currency; }
  /** فروش را همیشه با میلیون نشان می‌دهد: «۱٬۳۰۰ میلیون ریال» به‌جای «۱٫۳ میلیارد ریال». */
  function millionCash(value) {
    if (value == null) return '—';
    var v = cashValue(value);
    return fa(Math.round(v / 1e5) / 10) + ' میلیون ' + state.currency;
  }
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
  function pp(n) { return n == null ? '—' : signed(n) + ' واحد درصد'; }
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

  function renderKpis(r) {
    var c = r.current, b = r.base;
    var totalCost = cost(c), baseTotalCost = cost(b);
    // مبنای همهٔ نسبت‌ها: فروش و تعدادِ پوشش‌دار (بخشی که بهای معتبر دارد).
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
    function coverageLines(share, coveredText, uncoveredText) {
      if (share == null) return '';
      return '<span class="fca-cov">' +
        '<span class="fca-cov-bar" role="img" aria-label="پوشش بهای ' + esc(pct(share)) + '"><i style="width:' + Math.max(0, Math.min(100, share)).toFixed(1) + '%"></i></span>' +
        '<span class="fca-cov-text"><bdi>' + esc(pct(share)) + '</bdi> با بهای کامل</span>' +
        '<span class="fca-cov-text"><bdi>' + uncoveredText + '</bdi> بدون بهای معتبر</span>' +
        '<span class="fca-cov-text"><bdi>' + coveredText + '</bdi> پوشش‌دار</span>' +
        '</span>';
    }

    var values = {
      quantity: {
        icon: 'shopping-cart', title: 'تعداد فروش', value: c.quantity, format: fa,
        sub: covQty > 0 && c.quantity
          ? coverageLines(covQty / c.quantity * 100, esc(fa(covQty)), esc(fa(Math.max(0, Number(c.quantity) - covQty))))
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
        sub: coverageLines(coverage, esc(millionCash(covNet)), esc(millionCash(uncovered)))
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
      host.innerHTML = '<h3>جزئیات تغییر</h3><p>جزئیات نُرم قابل مقایسه برای این دو بازه در دسترس نیست.</p>';
      return;
    }
    var increases = (r.ingredients || []).filter(function (m) { return m.normPct > 0; })
      .sort(function (a, b) { return b.normPct - a.normPct; });
    var topFood = increases.find(function (m) { return !m.packaging; });
    var topPack = increases.find(function (m) { return m.packaging; });
    var leaders = [topFood, topPack].filter(Boolean).map(function (material) {
      return '<strong>' + esc(material.title) + '</strong> <bdi>' + esc(pp(material.normPct)) + '</bdi>';
    });
    host.innerHTML = '<h3>اثر خالص تغییر نُرم <bdi>' + esc(pp(effects.normPct)) + '</bdi></h3>' +
      '<p>' + (leaders.length ? 'بیشترین سهم افزایشی از ' + leaders.join(' و ') + ' بود.' :
        'در اقلام قابل مقایسه، سهم افزایشی نُرم ثبت نشد.') + '</p>';
  }

  function renderBridge(r) {
    var host = $('#fca-bridge'), e = r.effects;
    if (r.base.foodCostPct == null || r.current.foodCostPct == null) {
      empty(host, 'برای مقایسه، هر دو بازه به فروش و بهای پوشش‌دار نیاز دارند.');
      return;
    }
    var rows = [{ label: 'فودکاست مبنا', from: 0, to: r.base.foodCostPct, text: pct(r.base.foodCostPct) }];
    var at = r.base.foodCostPct;
    var changes = e.attributionAvailable ? [['اثر نُرم مواد', e.normPct], ['اثر نرخ مواد', e.ratePct], ['سایر عوامل', e.otherPct]] : [['تغییر کل', e.deltaPct]];
    changes.forEach(function (entry) {
      if (entry[1] == null) return;
      rows.push({ label: entry[0], from: at, to: at + entry[1], text: pp(entry[1]), delta: entry[1] });
      at += entry[1];
    });
    rows.push({ label: 'فودکاست گزارش', from: 0, to: r.current.foodCostPct, text: pct(r.current.foodCostPct) });
    var endpoints = rows.flatMap(function (row) { return [row.from, row.to]; });
    var lo = Math.min.apply(null, endpoints), span = Math.max.apply(null, endpoints) - lo || 1;
    host.innerHTML = '<div class="fca-bridge" aria-label="تغییر فودکاست از بازهٔ مبنا تا گزارش">' + rows.map(function (row) {
      var left = 100 * (Math.min(row.from, row.to) - lo) / span;
      var width = 100 * Math.abs(row.to - row.from) / span;
      var bar = row.delta > 0 ? 'fca-loss' : row.delta < 0 ? 'fca-gain' : '';
      return '<div class="fca-bridge-row"><span>' + esc(row.label) + '</span><span class="fca-track" aria-hidden="true"><i class="' + bar +
        '" style="left:' + left.toFixed(2) + '%;width:' + width.toFixed(2) + '%"></i></span><bdi class="' + signClass(row.delta) + '">' + esc(row.text) + '</bdi></div>';
    }).join('') + '</div>';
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
    var ratio = pct(current.margin / current.coveredNet * 100);
    function share(amount) { return current.coveredNet > 0 ? amount / current.coveredNet * 100 : null; }
    var baseMargin = base.margin == null ? '' : '<span>مارجین مبنا <bdi title="' + esc(cash(base.margin)) + '">' + esc(compactCash(base.margin)) + '</bdi></span>';
    host.innerHTML = '<p class="fca-pc1-summary"><span>مارجین بازهٔ گزارش <strong><bdi>' + esc(ratio) +
      '</bdi></strong> از فروش پوشش‌دار</span>' + baseMargin + '</p>' +
      '<ol class="fca-waterfall" aria-label="مراحل محاسبهٔ مارجین PC1 بازهٔ گزارش" style="--zero:' + height(0) + '">' +
      stages.map(function (stage) {
        var tone = stage.amount < 0 ? ' fca-wf-loss' : stage.change && stage.amount > 0 ? ' fca-wf-credit' : '';
        var part = share(stage.amount);
        return '<li class="' + tone.trim() + '"><div class="fca-wf-plot" aria-hidden="true" style="--start:' +
          height(Math.min(stage.start, stage.end)) + ';--end:' + height(Math.max(stage.start, stage.end)) + ';--next:' + height(stage.end) +
          '"><i></i>' + (part == null ? '' : '<em class="fca-wf-pct">' + esc(pct(Math.abs(part))) + '</em>') +
          '</div><span>' + stage.label + '</span><bdi title="' + esc(cash(stage.amount)) + '">' + esc(compactCash(stage.amount)) + '</bdi></li>';
      }).join('') + '</ol>';
  }

  function channelRows(r) {
    var channels = new Map();
    [r.base.channels || [], r.current.channels || []].forEach(function (rows, i) {
      rows.forEach(function (row) {
        if (!channels.has(row.channelKey)) channels.set(row.channelKey, { label: row.channelLabel, base: null, current: null });
        channels.get(row.channelKey)[i ? 'current' : 'base'] = row;
      });
    });
    return Array.from(channels.values()).sort(function (a, b) { return (b.current?.netSales || 0) - (a.current?.netSales || 0); });
  }

  function pc1PctOf(row) {
    if (!row || row.margin == null || !(row.coveredNet > 0)) return null;
    return row.margin / row.coveredNet * 100;
  }

  function renderChannels(r, palette) {
    var rows = channelRows(r), host = $('#fca-channels');
    var items = (r.current.channels || []).filter(function (c) { return c.netSales > 0; }).map(function (c, i) {
      return { label: c.channelLabel, value: c.netSales, color: palette[i % palette.length] };
    });
    if (items.length) UI.donut($('#fca-mix'), { items: items, center: { value: compactCash(items.reduce(function (sum, row) { return sum + row.value; }, 0)), label: 'فروش مثبت کانال‌ها' },
      fmt: compactCash, fmtFull: cash, ariaLabel: 'سهم کانال‌ها از فروش خالص مثبت' });
    else empty($('#fca-mix'), 'فروش مثبت کانالی برای این بازه ثبت نشده است.');

    // ترکیب فروش شعب: سهم هر شعبه از فروش خالص دورهٔ گزارش
    var branchHost = $('#fca-branch-mix');
    var branchItems = (r.branchSales || []).filter(function (row) { return row.netSales > 0; }).map(function (row, i) {
      return { label: row.title, value: row.netSales, color: palette[i % palette.length] };
    });
    if (branchItems.length > 1 || (branchItems.length === 1 && branchItems[0].label)) {
      UI.donut(branchHost, {
        items: branchItems,
        center: { value: compactCash(branchItems.reduce(function (sum, row) { return sum + row.value; }, 0)), label: 'فروش شعب' },
        fmt: compactCash, fmtFull: cash, ariaLabel: 'سهم شعب از فروش خالص'
      });
    } else empty(branchHost, 'برای این بازه فروش شعبه‌ای ثبت نشده است.');
    if (!rows.length) { empty(host, 'گزارشی برای کانال‌های این بازه پیدا نشد.'); return; }
    host.innerHTML = channelColumns(rows) + '<details class="fca-channel-values"><summary>جدول مارجین PC1 کانال‌ها</summary>' +
      '<div class="fca-channel-table-wrap"><table class="fca-channel-table"><thead><tr><th scope="col">کانال</th><th scope="col">مبنا</th><th scope="col">گزارش</th><th scope="col" title="واحد درصد">تغییر</th><th scope="col">مارجین گزارش</th></tr></thead><tbody>' +
      rows.map(function (row) {
        var basePct = pc1PctOf(row.base), curPct = pc1PctOf(row.current);
        var delta = difference(curPct, basePct);
        return '<tr><th scope="row">' + esc(row.label) + '</th><td><bdi>' + esc(pct(basePct)) + '</bdi></td><td><bdi>' + esc(pct(curPct)) +
          '</bdi></td><td><bdi class="' + signClass(delta) + '">' + esc(signed(delta)) + '</bdi></td><td><bdi title="' + esc(cash(row.current?.margin)) + '">' + esc(compactCash(row.current?.margin)) + '</bdi></td></tr>';
      }).join('') + '</tbody></table></div></details>';
  }

  function channelColumns(rows) {
    var values = rows.flatMap(function (row) { return [pc1PctOf(row.base), pc1PctOf(row.current)]; })
      .filter(function (value) { return value != null; });
    if (!values.length) return '';
    var low = Math.min(0, Math.floor(Math.min(...values) / 20) * 20);
    var high = Math.max(20, Math.ceil(Math.max(...values) / 20) * 20);
    function height(value) { return (value - low) * 100 / (high - low); }
    var axis = Array.from({ length: 5 }, function (_, i) {
      return '<span class="fca-column-guide" style="--y:' + i * 25 + '%"><bdi>' + esc(pct(low + (high - low) * i / 4)) + '</bdi></span>';
    }).join('');
    var columns = rows.map(function (row) {
      var bars = [pc1PctOf(row.base), pc1PctOf(row.current)].map(function (value, i) {
        if (value == null) return '';
        return '<i class="fca-column-bar" data-period="' + (i ? 'current' : 'base') + '" title="' +
          esc((i ? 'گزارش ' : 'مبنا ') + row.label + '، مارجین PC1 ' + pct(value)) + '" style="--y:' +
          height(Math.min(0, value)) + '%;--bar-height:' + Math.abs(height(value) - height(0)) + '%">' +
          '<em class="fca-column-value">' + esc(pct(value)) + '</em></i>';
      }).join('');
      return '<div class="fca-column-group">' + bars + '</div>';
    }).join('');
    return '<div class="fca-chart-key"><span>گزارش</span><span>مبنا</span></div>' +
      '<div class="fca-columns-scroll" aria-hidden="true">' +
      '<div class="fca-columns" style="--groups:' + rows.length + ';--plot-min:' + Math.max(145, rows.length * 42) + 'px">' +
      '<div class="fca-column-plot">' + axis + columns + '</div><div class="fca-column-labels">' + rows.map(function (row) {
        return '<span title="' + esc(row.label) + '">' + esc(row.label) + '</span>';
      }).join('') + '</div></div></div>';
  }

  function trendChart(host, labels, series, format, title, unit) {
    var legend = host.nextElementSibling;
    var chartSeries = series.filter(function (line) { return line.values.some(function (value) { return value != null; }); });
    if (!chartSeries.length) { delete host._chart; legend.innerHTML = ''; empty(host, 'دادهٔ پوشش‌دار برای نمایش روند در دسترس نیست.'); return; }
    function label(i) {
      return chartSeries.map(function (line) { return line.name + ' ' + format(line.values[i]); }).join('، ');
    }
    UI.areaChart(host, { labels: labels, series: chartSeries, height: 218, unit: unit, yLeft: true, xLtr: true,
      ariaLabel: title, fmtX: function (i) { return date(labels[i]).split('/').slice(1).join('/'); },
      ariaPoint: function (i) { return date(labels[i]) + '، ' + label(i); },
      tip: function (i) { return '<b>' + esc(date(labels[i])) + '</b>' + chartSeries.map(function (line) {
        return '<div>' + esc(line.name) + ' <bdi>' + esc(format(line.values[i])) + '</bdi></div>';
      }).join(''); } });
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
    var finance = [ ['فروش خالص پوشش‌دار', 'sales'], ['بهای غذا و بسته‌بندی', 'cost'], ['مارجین PC1', 'margin'] ].map(function (pair, i) {
      return { name: pair[0], color: palette[i], values: days.map(function (day) { return dayMap.has(day) ? cashValue(dayMap.get(day)[pair[1]]) : null; }) };
    });
    trendChart($('#fca-finance-trend'), days, finance, function (n) { return n == null ? '—' : fa(n) + ' ' + state.currency; }, 'روند فروش، بهای پوشش‌دار و مارجین', state.currency);

    // روند شاخص‌های واحد: AIV = فروش پوشش‌دار ÷ تعداد پوشش‌دار، AICOGS = بها ÷ تعداد، AIPC1 = مارجین ÷ تعداد
    function perSale(key) {
      return days.map(function (day) {
        var d = dayMap.get(day);
        if (!d || !(d.qty > 0)) return null;
        return cashValue(d[key] / d.qty);
      });
    }
    var units = [
      { name: 'AIV', color: palette[0], values: perSale('sales') },
      { name: 'AICOGS', color: palette[2], values: perSale('cost') },
      { name: 'AIPC1', color: palette[1], values: perSale('margin') }
    ];
    trendChart($('#fca-unit-trend'), days, units, function (n) { return n == null ? '—' : fa(n) + ' ' + state.currency; },
      'روند روزانهٔ AIV، AICOGS و AIPC1', state.currency);
  }

  function dishList(material) {
    return '<ul class="fca-dishes">' + (material.dishes || []).map(function (dish) {
      return '<li><strong>' + esc(dish.title) + '</strong> · ' + esc(dish.channelLabel) + '<span class="muted">نُرم از <bdi>' + esc(normFormat.format(dish.baseNorm)) + '</bdi> به <bdi>' + esc(normFormat.format(dish.currentNorm)) +
        '</bdi> ' + esc(material.unit || '') + ' برای هر واحد غذا · سهم نُرم <bdi>' + esc(pp(dish.normPct)) + '</bdi></span>' +
        '<span class="muted">نرخ واحد ماده از <bdi>' + esc(cash(dish.baseRate)) + '</bdi> به <bdi>' + esc(cash(dish.currentRate)) +
        '</bdi> · سهم نرخ <bdi>' + esc(pp(dish.ratePct)) + '</bdi></span></li>';
    }).join('') + '</ul>';
  }

  function renderMaterials() {
    var host = $('#fca-materials'), result = state.result;
    if (!result || !result.effects.attributionAvailable) {
      empty(host, result?.model === 2 ? 'برای غذاهای مشترک دو بازه جزئیات قابل مقایسهٔ مواد موجود نیست.'
        : 'پس از ذخیرهٔ اجراهای بهای تمام‌شده با جزئیات مواد در هر دو بازه، سهم مواد قابل نمایش است.');
      return;
    }
    var search = J.toEn($('#fca-material-search').value).trim().replace(/\u200c/g, ' ');
    var sort = $('#fca-material-sort').value;
    var rows = (result.ingredients || []).filter(function (m) { return (m.normPct || m.ratePct || m.normCost || m.rateCost) && (!search ||
      (m.title || '').replace(/\u200c/g, ' ').includes(search) || String(m.code || '').includes(search)); });
    rows.sort(function (a, b) { return (sort === 'norm-down' ? a.normPct - b.normPct : sort === 'rate-up' ? b.ratePct - a.ratePct : b.normPct - a.normPct)
      || String(a.title).localeCompare(String(b.title), 'fa'); });
    if (!rows.length) { empty(host, search ? 'ماده‌ای با این نام یا کد پیدا نشد.' : 'در مواد قابل مقایسه تغییری در نُرم یا نرخ ثبت نشد.'); return; }
    var pageCount = Math.ceil(rows.length / pageSize);
    state.page = Math.min(state.page, pageCount - 1);
    var visible = rows.slice(state.page * pageSize, (state.page + 1) * pageSize);
    host.innerHTML = '<div class="fca-material-wrap"><table class="fca-material-table"><thead><tr><th scope="col">ماده و غذاهای تحت تأثیر</th><th scope="col">اثر نُرمی</th><th scope="col">اثر نرخ</th><th scope="col">معادل ریالی اثر نُرمی</th></tr></thead><tbody>' + visible.map(function (m) {
      return '<tr><td><details><summary>' + esc(m.title) + (m.code ? ' <bdi class="muted">' + esc(m.code) + '</bdi>' : '') +
        (m.packaging ? ' <span class="muted">بسته‌بندی</span>' : '') + '</summary>' + dishList(m) + '</details></td><td><bdi class="fca-cell-delta ' + signClass(m.normPct) + '">' + esc(pp(m.normPct)) +
        '</bdi></td><td><bdi class="fca-cell-delta ' + signClass(m.ratePct) + '">' + esc(pp(m.ratePct)) + '</bdi></td><td><bdi title="' + esc(cash(m.normCost)) + '">' + esc(compactCash(m.normCost)) + '</bdi></td></tr>';
    }).join('') + '</tbody></table></div>' + (pageCount > 1 ? '<div class="fca-pager"><button type="button" class="btn ghost sm" data-fca-page="-1"' + (state.page ? '' : ' disabled') + '>قبلی</button><span>صفحهٔ ' + fa(state.page + 1) + ' از ' + fa(pageCount) + '</span><button type="button" class="btn ghost sm" data-fca-page="1"' + (state.page + 1 < pageCount ? '' : ' disabled') + '>بعدی</button></div>' : '');
  }

  function renderNotes(r) {
    var e = r.effects;
    $('#fca-notes').innerHTML = '<ul><li>فودکاست بر پایهٔ فروش خالص پوشش‌دار و مجموع بهای غذا و بسته‌بندی است.</li>' +
      '<li>پوشش فروش در دورهٔ گزارش <bdi>' + esc(pct(r.current.coveragePct)) + '</bdi> و در دورهٔ مبنا <bdi>' + esc(pct(r.base.coveragePct)) + '</bdi> است.</li>' +
      (r.model === 2 ? '<li>مدل ۲ دستور غذای روز فروش را با قیمت‌های HIFO تاریخ ارزیابی یکسان برای هر دو بازه محاسبه می‌کند.</li>'
        : '<li>مدل ۱ برای هر روز فروش از اجرای ذخیره‌شدهٔ HIFO همان روز یا آخرین اجرای قبل از آن استفاده می‌کند.</li>') +
      '<li>مارجین PC1 از کسر بهای غذا و بسته‌بندی از فروش خالص پوشش‌دار به دست می‌آید؛ پس با همین مخرج، بهای کل و مارجین PC1 روی هم ۱۰۰٪ می‌شوند.</li>' +
      '<li>همهٔ نسبت‌ها (سهم بها، مارجین، AIV، AICOGS و AIPC1) بر مبنای فروش و تعدادِ پوشش‌دار گرفته می‌شوند؛ یعنی همان بخشی از فروش که بهای معتبر دارد.</li>' +
      '<li>کارت کل فروش، مبلغ کل و سهم آن را که بهای کامل دارد نشان می‌دهد؛ باقی‌مانده فروش بدون بهای معتبر است، نه تخفیف.</li>' +
      '<li>اثر نُرمی، تغییر مقدار استاندارد هر ماده در دستور غذا را با نرخ مبنا و تعداد فروش بازهٔ گزارش می‌سنجد. مادهٔ تازه با نرخ بازهٔ گزارش سنجیده می‌شود.</li>' +
      '<li>اثر نرخ از تغییر نرخ ماده با مقدار استاندارد بازهٔ گزارش به دست می‌آید. سایر عوامل شامل تغییر فروش، ترکیب غذاها و بخش فاقد جزئیات قابل مقایسه است.</li>' +
      (e.attributionAvailable ? '<li>پوشش انتساب مواد از فروش پوشش‌دار در مبنا ' + esc(pct(e.comparableBasePct)) + ' و در گزارش ' + esc(pct(e.comparableCurrentPct)) + ' بود.</li>' : '') +
      (r.warnings || []).map(function (warning) { return '<li>' + esc(warning) + '</li>'; }).join('') + '</ul>';
  }

  function render(r) {
    $('#fca-results').hidden = false;
    renderKpis(r); renderMargin(r); renderBridge(r); renderChannels(r, chartColors);
    renderTrends(r, chartColors);
    renderMaterials(); renderNotes(r);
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
    var status = $('#fca-status'), button = $('#fca-run'), model2Button = $('#fca-model2-run'), filters = new URLSearchParams();
    var filterToggle = $('#fca-filter-toggle');
    var auto = !!(opts && opts.auto), keepOpen = !!(opts && opts.keepOpen);
    if (state.busy) { state.pending = { calculate: calculate, opts: opts }; return; }
    if (!auto && button.disabled) return;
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
      if (!auto) status.textContent = 'دورهٔ مبنا باید کاملاً پیش از دورهٔ گزارش باشد.';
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
    $('#fca-filters').querySelectorAll('.fca-choice').forEach(function (picker) {
      selectedOptions(picker).forEach(function (input) { filters.append(picker.dataset.query, input.value); });
      if (!keepOpen) picker.open = false;
    });
    var focusFilterToggle = filterToggle.getClientRects().length && $('#fca-filter-fields').contains(document.activeElement);
    var controls = Array.from($('#fca-filters').querySelectorAll('input, select, button'));
    state.busy = true;
    if (!auto) controls.forEach(function (control) { control.disabled = true; });
    $('#fca-filters').setAttribute('aria-busy', 'true');
    button.dataset.loading = '';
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
      status.textContent = modelLabel + ' · گزارش ' + date(r.current.from) + ' تا ' + date(r.current.to) + ' · مبنا ' + date(r.base.from) + ' تا ' + date(r.base.to);
      render(r);
    } catch (error) {
      state.result = null;
      $('#fca-results').hidden = true;
      status.textContent = 'دریافت داشبورد ناموفق بود. دوباره تلاش کنید.';
      console.error(error);
    } finally {
      state.busy = false;
      $('#fca-filters').removeAttribute('aria-busy');
      delete button.dataset.loading;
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
    // فیلترها خودکار اعمال می‌شوند؛ دکمهٔ «به‌روزرسانی» فقط اجباری‌کردنِ همین کار است.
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
          if (!evaluation) return;
        }
        run(false, { auto: true, keepOpen: true });
      }, 450);
    }
    $('#fca-filters').addEventListener('change', function (e) {
      if (e.target.matches('input[type=checkbox], #fca-model, #fca-eval, input.jdate')) scheduleAuto();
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
    $('#fca-model').addEventListener('change', function (e) {
      $('#fca-eval-field').hidden = e.target.value !== '2';
      $('#fca-model2-run').hidden = true;
    });
    $('#fca-model2-run').addEventListener('click', function () { run(true); });
    if (w.FcaDateRange) {
      w.FcaDateRange.init().forEach(function (range) { range.refresh(); });
    }
    w.FoodCostLayout.init(options.username || Session.get('username'), function () {
      if (state.result) renderTrends(state.result, chartColors);
    });
    var pickers = $('#fca-filters').querySelectorAll('.fca-choice');
    pickers.forEach(function (picker) {
      picker.addEventListener('change', function (event) {
        if (event.target.type !== 'checkbox') return;
        if (!event.target.value) selectedOptions(picker).forEach(function (input) { input.checked = false; });
        updateSelection(picker);
        if (picker.id === 'fca-brand') updateMenuOptions();
      });
      picker.querySelector('summary').addEventListener('click', function (event) {
        if ($('#fca-run').disabled) event.preventDefault();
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
