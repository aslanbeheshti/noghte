/* انتخاب‌گر دورهٔ داشبورد فودکاست: سال ← ماه ← هفته ← روز.
   هفته از شنبه تا جمعه است و هر هفته به بازهٔ همان ماه بریده می‌شود؛ هفته‌ای که
   از مرز ماه بگذرد در فهرست هر دو ماه با بازهٔ بریده‌شده دیده می‌شود.
   دورهٔ مبنا هم‌نوع دورهٔ گزارش است (روز با روز، هفته با هفته، ماه با ماه، سال با سال)
   و همیشه کاملا پیش از شروع دورهٔ گزارش می‌نشیند؛ نه برابر و نه بعد از آن.
   مقدار نهایی در دو input پنهان (from/to) به شکل تاریخ شمسی نوشته می‌شود. */
(function (w) {
  'use strict';
  var J = w.J;
  var JM = J.JM;
  var WD = ['شنبه', 'یکشنبه', 'دوشنبه', 'سه‌شنبه', 'چهارشنبه', 'پنجشنبه', 'جمعه'];
  var MAX_DAYS = 93;
  var LEVEL_LABEL = { day: 'روزانه', week: 'هفتگی', month: 'ماهانه', year: 'سالانه', custom: 'بازهٔ آزاد' };

  function addDays(iso, n) {
    var d = new Date(iso + 'T00:00:00Z');
    d.setUTCDate(d.getUTCDate() + n);
    return d.toISOString().slice(0, 10);
  }
  /** ۰ = شنبه … ۶ = جمعه */
  function weekday(iso) { return (new Date(iso + 'T00:00:00Z').getUTCDay() + 1) % 7; }
  function weekStart(iso) { return addDays(iso, -weekday(iso)); }
  function weekEnd(iso) { return addDays(weekStart(iso), 6); }
  function dayCount(from, to) { return Math.round((Date.parse(to) - Date.parse(from)) / 86400000) + 1; }

  function monthBounds(jy, jm) {
    return { start: J.jIso(jy, jm, 1), end: J.jIso(jy, jm, J.jMonthLen(jy, jm)) };
  }
  function yearBounds(jy) {
    return { start: J.jIso(jy, 1, 1), end: J.jIso(jy, 12, J.jMonthLen(jy, 12)) };
  }
  function monthWeeks(jy, jm) {
    var b = monthBounds(jy, jm);
    var cur = weekStart(b.start), out = [], i = 1;
    while (cur <= b.end) {
      var end = addDays(cur, 6);
      out.push({
        index: i++,
        start: cur < b.start ? b.start : cur,
        end: end > b.end ? b.end : end,
        clippedStart: cur < b.start,
        clippedEnd: end > b.end
      });
      cur = addDays(cur, 7);
    }
    return out;
  }

  function jLabel(iso) {
    var p = J.jParts(iso);
    return J.faD(p[2]) + ' ' + JM[p[1] - 1] + ' ' + J.faD(p[0]);
  }
  function jShort(iso) {
    var p = J.jParts(iso);
    return J.faD(p[2]) + ' ' + JM[p[1] - 1];
  }
  function rangeText(from, to) {
    var a = J.jParts(from), b = J.jParts(to);
    if (from === to) return jLabel(from);
    if (a[0] === b[0] && a[1] === b[1]) return J.faD(a[2]) + ' تا ' + J.faD(b[2]) + ' ' + JM[a[1] - 1] + ' ' + J.faD(a[0]);
    return jShort(from) + ' تا ' + jShort(to) + ' ' + J.faD(b[0]);
  }

  /** هم‌نوعی بازه: روز، هفته (کامل یا بریده)، ماه، سال، وگرنه آزاد. */
  function levelOf(from, to) {
    if (!from || !to || from > to) return null;
    if (from === to) return 'day';
    var a = J.jParts(from), b = J.jParts(to);
    if (a[0] === b[0] && a[1] === b[1]) {
      var weeks = monthWeeks(a[0], a[1]);
      for (var i = 0; i < weeks.length; i++) {
        if (weeks[i].start === from && weeks[i].end === to) return 'week';
      }
      var mb = monthBounds(a[0], a[1]);
      if (mb.start === from && mb.end === to) return 'month';
    }
    if (dayCount(from, to) === 7 && weekday(from) === 0) return 'week';
    var yb = yearBounds(a[0]);
    if (a[0] === b[0] && yb.start === from && yb.end === to) return 'year';
    return 'custom';
  }

  /** دورهٔ هم‌نوع و بلافاصله قبل از بازهٔ داده‌شده. */
  function previousComparable(from, to) {
    var level = levelOf(from, to);
    if (level === 'day') { var d = addDays(from, -1); return { from: d, to: d, level: 'day' }; }
    if (level === 'week') return { from: addDays(from, -7), to: addDays(to, -7), level: 'week' };
    if (level === 'month') {
      var p = J.jParts(from), y = p[0], m = p[1] - 1;
      if (m < 1) { m = 12; y -= 1; }
      var b = monthBounds(y, m);
      return { from: b.start, to: b.end, level: 'month' };
    }
    if (level === 'year') {
      var py = J.jParts(from)[0] - 1, yb = yearBounds(py);
      return { from: yb.start, to: yb.end, level: 'year' };
    }
    var len = dayCount(from, to);
    return { from: addDays(from, -len), to: addDays(to, -len), level: 'custom' };
  }

  var registry = { report: null, base: null };
  var openInstance = null;

  function reportRange() {
    return registry.report ? registry.report.value() : null;
  }
  function reportLevel() {
    if (registry.report) {
      var stored = registry.report.level();
      if (stored) return stored;
    }
    var r = reportRange();
    return r ? levelOf(r.from, r.to) : null;
  }

  function create(host) {
    var role = host.dataset.role === 'base' ? 'base' : 'report';
    var isBase = role === 'base';
    var fromInput = document.getElementById(host.dataset.from);
    var toInput = document.getElementById(host.dataset.to);
    var button = host.querySelector('.fca-range-btn');
    var text = host.querySelector('.fca-range-text');
    var pop = null;
    var sel = { year: 0, month: 0, week: 0, day: 0, custom: null, customLevel: null };
    var appliedLevel = null;

    function today() { return J.todayTehran(); }
    function currentYear() { return J.jParts(today())[0]; }

    function value() {
      var from = J.jval(fromInput), to = J.jval(toInput);
      return from && to ? { from: from, to: to } : null;
    }

    function setValue(from, to, level) {
      J.setJ(fromInput, from);
      J.setJ(toInput, to);
      appliedLevel = level || levelOf(from, to);
      paint();
    }

    function paint() {
      var v = value();
      text.textContent = v ? rangeText(v.from, v.to) : 'انتخاب دوره';
      button.classList.toggle('is-empty', !v);
      button.title = v ? (LEVEL_LABEL[appliedLevel] || '') + ' · ' + rangeText(v.from, v.to) : 'انتخاب دوره';
    }

    /** سقف مجاز برای پایان دورهٔ مبنا: یک روز پیش از شروع دورهٔ گزارش. */
    function limit() {
      if (!isBase) return null;
      var r = reportRange();
      return r ? addDays(r.from, -1) : null;
    }
    function forcedLevel() {
      if (!isBase) return null;
      return reportLevel() || 'custom';
    }

    /* ---------- وضعیت داخلی ---------- */
    function syncFromValue() {
      var v = value();
      sel.custom = null; sel.customLevel = null;
      if (!v) return;
      var a = J.jParts(v.from), b = J.jParts(v.to);
      var level = isBase ? forcedLevel() : levelOf(v.from, v.to);
      sel.year = a[0];

      if (level === 'day') { sel.month = a[1]; sel.week = 0; sel.day = v.from; return; }

      if (level === 'week') {
        var sameMonth = a[0] === b[0] && a[1] === b[1];
        sel.month = sameMonth ? a[1] : 0; sel.week = 0; sel.day = 0;
        if (sameMonth) {
          monthWeeks(a[0], a[1]).forEach(function (wk) {
            if (wk.start === v.from && wk.end === v.to) sel.week = wk.index;
          });
        }
        if (!sel.week) { sel.custom = { from: v.from, to: v.to }; sel.customLevel = 'week'; }
        return;
      }

      if (level === 'month') {
        var same = a[0] === b[0] && a[1] === b[1];
        sel.month = same ? a[1] : 0; sel.week = 0; sel.day = 0;
        if (!same) { sel.custom = { from: v.from, to: v.to }; sel.customLevel = 'month'; }
        return;
      }

      if (level === 'year') { sel.month = 0; sel.week = 0; sel.day = 0; return; }

      sel.month = a[0] === b[0] && a[1] === b[1] ? a[1] : 0;
      sel.week = 0; sel.day = 0;
      sel.custom = { from: v.from, to: v.to }; sel.customLevel = 'custom';
    }

    function weekEntry(year, month, index) {
      if (!month || !index) return null;
      var list = monthWeeks(year, month);
      for (var i = 0; i < list.length; i++) if (list[i].index === index) return list[i];
      return null;
    }

    function resolution() {
      var level = forcedLevel();
      if (isBase) {
        if (level === 'day') return sel.day ? { from: sel.day, to: sel.day, level: 'day' } : null;
        if (level === 'week') {
          if (sel.custom && sel.customLevel === 'week') return { from: sel.custom.from, to: sel.custom.to, level: 'week' };
          var wk = weekEntry(sel.year, sel.month, sel.week);
          return wk ? { from: wk.start, to: wk.end, level: 'week' } : null;
        }
        if (level === 'month') {
          if (sel.custom && sel.customLevel === 'month') return { from: sel.custom.from, to: sel.custom.to, level: 'month' };
          if (!sel.month) return null;
          var mb = monthBounds(sel.year, sel.month);
          return { from: mb.start, to: mb.end, level: 'month' };
        }
        if (level === 'year') {
          var yb = yearBounds(sel.year);
          return { from: yb.start, to: yb.end, level: 'year' };
        }
        return sel.custom ? { from: sel.custom.from, to: sel.custom.to, level: 'custom' } : null;
      }

      if (sel.custom) return { from: sel.custom.from, to: sel.custom.to, level: sel.customLevel || 'custom' };
      if (sel.day) return { from: sel.day, to: sel.day, level: 'day' };
      var w = weekEntry(sel.year, sel.month, sel.week);
      if (w) return { from: w.start, to: w.end, level: 'week' };
      if (sel.month) { var m2 = monthBounds(sel.year, sel.month); return { from: m2.start, to: m2.end, level: 'month' }; }
      var y2 = yearBounds(sel.year);
      return { from: y2.start, to: y2.end, level: 'year' };
    }

    /** چرا این بازه پذیرفته نیست؟ null یعنی مشکلی نیست. */
    function problem(range) {
      if (!range) return 'یک دوره انتخاب کنید.';
      if (dayCount(range.from, range.to) > MAX_DAYS) return 'هر دوره حداکثر ' + J.faD(MAX_DAYS) + ' روز است.';
      if (!isBase) return null;
      var r = reportRange();
      if (!r) return null;
      if (range.to >= r.from) return 'دورهٔ مبنا باید کاملا پیش از دورهٔ گزارش باشد.';
      if (range.level !== reportLevel()) {
        return 'دورهٔ مبنا باید هم‌نوع دورهٔ گزارش (' + (LEVEL_LABEL[reportLevel()] || '') + ') باشد.';
      }
      return null;
    }

    /* ---------- ساخت پاپ‌آور ---------- */
    function option(value, label, selected, disabled) {
      return '<option value="' + value + '"' + (selected ? ' selected' : '') + (disabled ? ' disabled' : '') + '>' + label + '</option>';
    }

    function build() {
      pop = document.createElement('div');
      pop.className = 'fca-rp';
      pop.setAttribute('role', 'dialog');
      pop.setAttribute('aria-label', 'انتخاب دوره');
      pop.innerHTML =
        '<div class="fca-rp-chips">' +
          '<button type="button" data-quick="today">امروز</button>' +
          '<button type="button" data-quick="thisweek">هفتهٔ جاری</button>' +
          '<button type="button" data-quick="week">هفتهٔ گذشته</button>' +
          '<button type="button" data-quick="month">ماه جاری</button>' +
          '<button type="button" data-quick="lastmonth">ماه گذشته</button>' +
        '</div>' +
        '<div class="fca-rp-grid">' +
          '<label><span>سال</span><select data-lvl="year"></select></label>' +
          '<label><span>ماه</span><select data-lvl="month"></select></label>' +
          '<label><span>هفته</span><select data-lvl="week"></select></label>' +
          '<label><span>روز</span><select data-lvl="day"></select></label>' +
        '</div>' +
        '<p class="fca-rp-preview" aria-live="polite"></p>' +
        '<div class="fca-rp-ft">' +
          '<button type="button" class="btn fca-rp-apply" data-act="apply">اعمال</button>' +
          '<button type="button" class="btn ghost fca-rp-close" data-act="close">بستن</button>' +
        '</div>';
      document.body.appendChild(pop);
      pop.addEventListener('change', function (event) {
        var lvl = event.target.dataset.lvl;
        if (!lvl) return;
        var raw = event.target.value;
        if (raw === 'custom') { render(); return; }
        sel.custom = null; sel.customLevel = null;
        var n = Number(raw) || 0;
        if (lvl === 'year') { sel.year = n; sel.month = 0; sel.week = 0; sel.day = 0; }
        if (lvl === 'month') { sel.month = n; sel.week = 0; sel.day = 0; }
        if (lvl === 'week') { sel.week = n; sel.day = 0; }
        if (lvl === 'day') { sel.day = raw || 0; }
        render();
      });
      pop.addEventListener('click', function (event) {
        var quick = event.target.closest('[data-quick]');
        if (quick) { quickPick(quick.dataset.quick); return; }
        var act = event.target.closest('[data-act]');
        if (!act) return;
        if (act.dataset.act === 'apply') apply();
        else close();
      });
    }

    function quickPick(kind) {
      sel.custom = null; sel.customLevel = null;
      if (isBase) {
        // میان‌برها برای مبنا: معادل دورهٔ قبلی همان نوع نسبت به گزارش.
        var r = reportRange();
        if (r) {
          var prev = previousComparable(r.from, r.to);
          var a = J.jParts(prev.from);
          sel.year = a[0]; sel.month = 0; sel.week = 0; sel.day = 0;
          sel.custom = { from: prev.from, to: prev.to };
          sel.customLevel = prev.level;
        }
        render();
        return;
      }
      var t = today();
      if (kind === 'today') { sel.year = J.jParts(t)[0]; sel.month = 0; sel.week = 0; sel.day = 0; }
      if (kind === 'month' || kind === 'lastmonth') {
        var p = J.jParts(t), y = p[0], m = p[1];
        if (kind === 'lastmonth') { m -= 1; if (m < 1) { m = 12; y -= 1; } }
        sel.year = y; sel.month = m; sel.week = 0; sel.day = 0;
      }
      if (kind === 'week' || kind === 'thisweek') {
        var anchor = kind === 'thisweek' ? t : addDays(t, -1);
        var start = weekStart(anchor), end = weekEnd(anchor);
        var partial = kind === 'thisweek' && end > t;
        if (partial) end = t;
        var p2 = J.jParts(end);
        sel.year = p2[0]; sel.month = p2[1]; sel.week = 0; sel.day = 0;
        if (partial) {
          // هفتهٔ جاری تا امروز؛ بریدن هفته یعنی بازهٔ سفارشی با همان سطح هفتگی.
          sel.custom = { from: start, to: end }; sel.customLevel = 'week';
        } else {
          monthWeeks(sel.year, sel.month).forEach(function (wk) {
            if (wk.start <= start && wk.end >= end) sel.week = wk.index;
          });
          if (!sel.week) { sel.custom = { from: start, to: end }; sel.customLevel = 'week'; }
        }
      }
      render();
    }

    function render() {
      var yearSel = pop.querySelector('[data-lvl="year"]');
      var monthSel = pop.querySelector('[data-lvl="month"]');
      var weekSel = pop.querySelector('[data-lvl="week"]');
      var daySel = pop.querySelector('[data-lvl="day"]');
      var y = sel.year || currentYear();
      var max = limit();
      var level = forcedLevel();

      var years = '';
      for (var yy = currentYear() + 1; yy >= currentYear() - 6; yy--) {
        var yEnd = yearBounds(yy).end;
        var blocked = max && yEnd > max;
        years += option(yy, J.faD(yy) + (blocked ? ' · بعد از گزارش' : ''), yy === y, blocked);
      }
      yearSel.innerHTML = years;

      var months = '';
      months += option(0, 'کل سال · بیش از سقف ' + J.faD(MAX_DAYS) + ' روز', !sel.month, true);
      for (var mm = 1; mm <= 12; mm++) {
        var mEnd = monthBounds(y, mm).end;
        var mBlocked = max && mEnd > max;
        months += option(mm, JM[mm - 1] + (mBlocked ? ' · بعد از گزارش' : ''), mm === sel.month, mBlocked);
      }
      monthSel.innerHTML = months;
      monthSel.disabled = !!(isBase && level === 'year');

      if (!sel.month) {
        weekSel.innerHTML = option(0, '—', true); weekSel.disabled = true;
        daySel.innerHTML = option(0, '—', true); daySel.disabled = true;
      } else {
        var weeks = monthWeeks(y, sel.month);
        var wHtml = '';
        if (sel.custom && sel.customLevel === 'week') {
          wHtml += option('custom', 'بازهٔ فعلی · ' + rangeText(sel.custom.from, sel.custom.to), true);
        }
        if (!isBase) wHtml += option(0, 'کل ماه', !sel.week && !sel.custom, false);
        weeks.forEach(function (wk) {
          var mark = wk.clippedStart || wk.clippedEnd ? ' · بخشی از هفته' : '';
          var wBlocked = max && wk.end > max;
          wHtml += option(wk.index, 'هفتهٔ ' + J.faD(wk.index) + ' · ' + rangeText(wk.start, wk.end) + mark,
            wk.index === sel.week && !sel.custom, wBlocked);
        });
        weekSel.innerHTML = wHtml;
        weekSel.disabled = !!(isBase && level !== 'week');

        if (isBase && level !== 'day') {
          daySel.innerHTML = option(0, '—', true); daySel.disabled = true;
        } else if (!sel.week) {
          daySel.innerHTML = option(0, 'کل ماه', true); daySel.disabled = true;
        } else {
          var wk2 = weekEntry(y, sel.month, sel.week);
          var dHtml = isBase ? '' : option(0, 'کل هفته', !sel.day);
          if (wk2) {
            var cur = wk2.start;
            while (cur <= wk2.end) {
              var p = J.jParts(cur);
              var dBlocked = max && cur > max;
              dHtml += option(cur, WD[weekday(cur)] + ' ' + J.faD(p[2]) + (dBlocked ? ' · بعد از گزارش' : ''),
                sel.day === cur, dBlocked);
              cur = addDays(cur, 1);
            }
          }
          daySel.innerHTML = dHtml; daySel.disabled = false;
        }
      }

      var r = resolution();
      var err = problem(r);
      var days = r ? dayCount(r.from, r.to) : 0;
      var preview = pop.querySelector('.fca-rp-preview');
      preview.innerHTML = r
        ? '<bdi>' + rangeText(r.from, r.to) + '</bdi><span>' + J.faD(days) + ' روز</span>' +
          (err ? '<em>' + err + '</em>' : (isBase ? '<span>' + LEVEL_LABEL[r.level] + ' · پیش از گزارش</span>' : ''))
        : '<em>' + err + '</em>';
      preview.classList.toggle('is-over', !!err);
      pop.querySelector('.fca-rp-apply').disabled = !!err;
    }

    function apply() {
      var r = resolution();
      if (problem(r)) return;
      setValue(r.from, r.to, r.level);
      close();
      if (typeof host.onApply === 'function') host.onApply();
      if (!isBase) syncBase();
    }

    /** اگر مبنا با گزارش هم‌خوان نبود، به دورهٔ قبلی هم‌نوع برده می‌شود. */
    function syncBase() {
      var base = registry.base;
      if (!base) return;
      var r = reportRange();
      if (!r) return;
      var b = base.value();
      var level = reportLevel();
      var invalid = !b || b.to >= r.from || levelOf(b.from, b.to) !== level;
      if (invalid) {
        var prev = previousComparable(r.from, r.to);
        base.setValue(prev.from, prev.to, prev.level);
        base.refresh();
      }
    }

    function open() {
      if (openInstance && openInstance !== api) openInstance.close();
      openInstance = api;
      syncFromValue();
      if (!pop) build();
      pop.hidden = false;
      render();
      place();
      requestAnimationFrame(place);
      button.setAttribute('aria-expanded', 'true');
      document.addEventListener('mousedown', onOutside, true);
      document.addEventListener('keydown', onKey, true);
      var first = pop.querySelector('select:not(:disabled)');
      if (first) first.focus();
    }

    function close() {
      if (!pop) return;
      pop.hidden = true;
      button.setAttribute('aria-expanded', 'false');
      document.removeEventListener('mousedown', onOutside, true);
      document.removeEventListener('keydown', onKey, true);
      if (openInstance === api) openInstance = null;
    }

    function onOutside(event) {
      if (!pop.contains(event.target) && !host.contains(event.target)) close();
    }
    function onKey(event) {
      if (event.key === 'Escape') { close(); button.focus(); event.preventDefault(); }
      if (event.key === 'Enter' && event.target.tagName === 'SELECT') { event.preventDefault(); apply(); }
    }

    /** پاپ‌آور position:fixed است؛ پس مختصات دقیقاً از viewport گرفته می‌شود. */
    function place() {
      var r = button.getBoundingClientRect();
      var width = pop.offsetWidth || 352;
      var height = pop.offsetHeight || 320;
      var margin = 8;

      var left = r.right - width;
      if (left < margin) left = margin;
      if (left + width > window.innerWidth - margin) left = Math.max(margin, window.innerWidth - margin - width);

      var top = r.bottom + margin;
      if (top + height > window.innerHeight - margin) {
        var above = r.top - height - margin;
        top = above >= margin ? above : Math.max(margin, window.innerHeight - margin - height);
      }
      pop.style.top = Math.round(top) + 'px';
      pop.style.left = Math.round(left) + 'px';
    }

    button.addEventListener('click', function () { pop && !pop.hidden ? close() : open(); });
    window.addEventListener('resize', function () { if (pop && !pop.hidden) place(); });
    window.addEventListener('scroll', function () { if (pop && !pop.hidden) place(); }, { passive: true });

    var api = {
      role: role,
      setValue: setValue,
      refresh: function () {
        syncFromValue();
        var v = value();
        if (v) appliedLevel = isBase ? (forcedLevel() || levelOf(v.from, v.to)) : levelOf(v.from, v.to);
        paint();
      },
      value: value,
      level: function () { return appliedLevel; },
      open: open,
      close: close,
      host: host
    };
    host._fcaRange = api;
    registry[role] = api;
    paint();
    return api;
  }

  w.FcaDateRange = {
    init: function () {
      return Array.prototype.map.call(document.querySelectorAll('[data-fca-range]'), create);
    },
    /** پیش‌فرض: هفتهٔ آخر (شنبه تا جمعه) به‌عنوان دورهٔ گزارش و هفتهٔ قبلش به‌عنوان مبنا. */
    lastWeek: function (todayIso) {
      var anchor = addDays(todayIso || J.todayTehran(), -1);
      var start = weekStart(anchor), end = weekEnd(anchor);
      return { from: start, to: end, baseFrom: addDays(start, -7), baseTo: addDays(start, -1) };
    },
    levelOf: levelOf,
    levels: function () {
      return {
        report: registry.report ? registry.report.level() : null,
        base: registry.base ? registry.base.level() : null
      };
    },
    previousComparable: previousComparable,
    weekStart: weekStart,
    weekEnd: weekEnd,
    addDays: addDays,
    weekday: weekday,
    monthWeeks: monthWeeks,
    rangeText: rangeText
  };
})(window);
