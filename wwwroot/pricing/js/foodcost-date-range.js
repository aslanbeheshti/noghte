/* انتخاب‌گر دورهٔ داشبورد فودکاست: سال ← ماه ← هفته ← روز.
   هفته از شنبه تا جمعه است و هر هفته به بازهٔ همان ماه بریده می‌شود؛ هفته‌ای که
   از مرز ماه بگذرد در فهرست هر دو ماه با بازهٔ بریده‌شده دیده می‌شود.
   مقدار نهایی در دو input پنهان (from/to) به شکل تاریخ شمسی نوشته می‌شود. */
(function (w) {
  'use strict';
  var J = w.J;
  var JM = J.JM;
  var WD = ['شنبه', 'یکشنبه', 'دوشنبه', 'سه‌شنبه', 'چهارشنبه', 'پنجشنبه', 'جمعه'];
  var MAX_DAYS = 93;

  function pad(n) { return (n < 10 ? '0' : '') + n; }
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

  /** هفته‌های ماه، هرکدام بریده‌شده به بازهٔ همان ماه. */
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

  var openInstance = null;

  function create(host) {
    var fromInput = document.getElementById(host.dataset.from);
    var toInput = document.getElementById(host.dataset.to);
    var button = host.querySelector('.fca-range-btn');
    var text = host.querySelector('.fca-range-text');
    var pop = null;
    var sel = { year: 0, month: 0, week: 0, day: 0 };

    function today() { return J.todayTehran(); }
    function currentYear() { return J.jParts(today())[0]; }

    function value() {
      var from = J.jval(fromInput), to = J.jval(toInput);
      return from && to ? { from: from, to: to } : null;
    }

    function setValue(from, to) {
      J.setJ(fromInput, from);
      J.setJ(toInput, to);
      paint();
    }

    function paint() {
      var v = value();
      text.textContent = v ? rangeText(v.from, v.to) : 'انتخاب دوره';
      button.classList.toggle('is-empty', !v);
    }

    /* ---------- وضعیت داخلی ---------- */
    function syncFromValue() {
      var v = value();
      if (!v) return;
      var a = J.jParts(v.from), b = J.jParts(v.to);
      sel.year = a[0];
      sel.custom = null;
      var sameMonth = a[0] === b[0] && a[1] === b[1];
      if (!sameMonth) {
        // بازهٔ کامل هفته که از مرز ماه می‌گذرد: همان بازه نگه داشته می‌شود.
        sel.month = 0; sel.week = 0; sel.day = 0;
        sel.custom = { from: v.from, to: v.to };
        return;
      }
      sel.month = a[1];
      if (v.from === v.to) { sel.day = a[2]; sel.week = 0; return; }
      sel.day = 0;
      var weeks = monthWeeks(a[0], a[1]);
      sel.week = 0;
      weeks.forEach(function (wk) {
        if (wk.start === v.from && wk.end === v.to) sel.week = wk.index;
      });
      // بازهٔ کامل هفته که مرز ماه را رد می‌کند: نزدیک‌ترین هفتهٔ همان ماه
      if (!sel.week) {
        weeks.forEach(function (wk) {
          if (!sel.week && wk.start <= v.from && wk.end >= v.to) sel.week = wk.index;
        });
      }
    }

    function resolution() {
      if (sel.custom) return sel.custom;
      if (sel.day) return { from: sel.day, to: sel.day };
      if (sel.week) {
        var wk = monthWeeks(sel.year, sel.month).filter(function (x) { return x.index === sel.week; })[0];
        if (wk) return { from: wk.start, to: wk.end };
      }
      if (sel.month) { var b = monthBounds(sel.year, sel.month); return { from: b.start, to: b.end }; }
      return { from: J.jIso(sel.year, 1, 1), to: J.jIso(sel.year, 12, J.jMonthLen(sel.year, 12)) };
    }

    /* ---------- ساخت پاپ‌آور ---------- */
    function option(value, label, selected) {
      return '<option value="' + value + '"' + (selected ? ' selected' : '') + '>' + label + '</option>';
    }

    function build() {
      pop = document.createElement('div');
      pop.className = 'fca-rp';
      pop.setAttribute('role', 'dialog');
      pop.setAttribute('aria-label', 'انتخاب دوره');
      pop.innerHTML =
        '<div class="fca-rp-chips">' +
          '<button type="button" data-quick="today">امروز</button>' +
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
        var n = Number(event.target.value) || 0;
        sel.custom = null;
        if (lvl === 'year') { sel.year = n; sel.month = 0; sel.week = 0; sel.day = 0; }
        if (lvl === 'month') { sel.month = n; sel.week = 0; sel.day = 0; }
        if (lvl === 'week') { sel.week = n; sel.day = 0; }
        if (lvl === 'day') { sel.day = n; }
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
      var t = today();
      sel.custom = null;
      if (kind === 'today') { sel.year = J.jParts(t)[0]; sel.month = 0; sel.week = 0; sel.day = 0; }
      if (kind === 'month' || kind === 'lastmonth') {
        var p = J.jParts(t), y = p[0], m = p[1];
        if (kind === 'lastmonth') { m -= 1; if (m < 1) { m = 12; y -= 1; } }
        sel.year = y; sel.month = m; sel.week = 0; sel.day = 0;
      }
      if (kind === 'week') {
        var anchor = addDays(t, -1);
        var start = weekStart(anchor), end = weekEnd(anchor);
        var p2 = J.jParts(end);
        sel.year = p2[0]; sel.month = p2[1]; sel.week = 0; sel.day = 0;
        var weeks = monthWeeks(sel.year, sel.month);
        weeks.forEach(function (wk) { if (wk.start <= start && wk.end >= end) sel.week = wk.index; });
        if (!sel.week) {
          // هفته بین دو ماه افتاده: همان بازهٔ کامل را نگه می‌داریم
          sel.week = weeks.length;
          sel.range = { from: start, to: end };
        } else sel.range = null;
      }
      if (kind !== 'week') sel.range = null;
      render();
    }

    function render() {
      var yearSel = pop.querySelector('[data-lvl="year"]');
      var monthSel = pop.querySelector('[data-lvl="month"]');
      var weekSel = pop.querySelector('[data-lvl="week"]');
      var daySel = pop.querySelector('[data-lvl="day"]');
      var y = sel.year || currentYear();
      var years = '';
      for (var yy = currentYear() + 1; yy >= currentYear() - 6; yy--) years += option(yy, J.faD(yy), yy === y);
      yearSel.innerHTML = years;

      var months = option(0, 'کل سال', !sel.month);
      for (var mm = 1; mm <= 12; mm++) months += option(mm, JM[mm - 1], mm === sel.month);
      monthSel.innerHTML = months;
      monthSel.disabled = false;

      if (!sel.month) {
        weekSel.innerHTML = option(0, '—', true); weekSel.disabled = true;
        daySel.innerHTML = option(0, '—', true); daySel.disabled = true;
      } else {
        var weeks = monthWeeks(y, sel.month);
        var wHtml = option(0, 'کل ماه', !sel.week);
        weeks.forEach(function (wk) {
          var mark = wk.clippedStart || wk.clippedEnd ? ' · بخشی از هفته' : '';
          wHtml += option(wk.index, 'هفتهٔ ' + J.faD(wk.index) + ' · ' + rangeText(wk.start, wk.end) + mark, wk.index === sel.week);
        });
        weekSel.innerHTML = wHtml; weekSel.disabled = false;

        if (!sel.week) {
          daySel.innerHTML = option(0, 'کل ماه', true); daySel.disabled = true;
        } else {
          var wk = weeks.filter(function (x) { return x.index === sel.week; })[0];
          var dHtml = option(0, 'کل هفته', !sel.day);
          var cur = wk.start;
          while (cur <= wk.end) {
            var p = J.jParts(cur);
            dHtml += option(p[2], WD[weekday(cur)] + ' ' + J.faD(p[2]), sel.day === p[2]);
            cur = addDays(cur, 1);
          }
          daySel.innerHTML = dHtml; daySel.disabled = false;
        }
      }

      var r = sel.range || resolution();
      var days = dayCount(r.from, r.to);
      var ok = days <= MAX_DAYS;
      pop.querySelector('.fca-rp-preview').innerHTML =
        '<bdi>' + rangeText(r.from, r.to) + '</bdi><span>' + J.faD(days) + ' روز</span>' +
        (ok ? '' : '<em>بیش از سقف ' + J.faD(MAX_DAYS) + ' روز</em>');
      pop.querySelector('.fca-rp-preview').classList.toggle('is-over', !ok);
      pop.querySelector('.fca-rp-apply').disabled = !ok;
    }

    function apply() {
      var r = sel.range || resolution();
      if (dayCount(r.from, r.to) > MAX_DAYS) return;
      setValue(r.from, r.to);
      close();
      if (typeof host.onApply === 'function') host.onApply();
    }

    function open() {
      if (openInstance && openInstance !== api) openInstance.close();
      openInstance = api;
      syncFromValue();
      sel.range = null;
      if (!pop) build();
      pop.hidden = false;
      render();
      place();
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

    function place() {
      var r = button.getBoundingClientRect();
      var width = pop.offsetWidth || 340;
      var left = r.right + window.scrollX - width;
      if (left < 8) left = 8;
      var top = r.bottom + window.scrollY + 8;
      var h = pop.offsetHeight || 300;
      if (r.bottom + h + 12 > window.innerHeight && r.top - h - 8 > 0) top = r.top + window.scrollY - h - 8;
      pop.style.top = top + 'px';
      pop.style.left = left + 'px';
    }

    button.addEventListener('click', function () { pop && !pop.hidden ? close() : open(); });
    window.addEventListener('resize', function () { if (pop && !pop.hidden) place(); });

    var api = {
      setValue: setValue,
      refresh: function () { syncFromValue(); paint(); },
      value: value,
      open: open,
      close: close,
      host: host
    };
    host._fcaRange = api;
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
    weekStart: weekStart,
    weekEnd: weekEnd,
    addDays: addDays,
    weekday: weekday,
    monthWeeks: monthWeeks,
    rangeText: rangeText
  };
})(window);
