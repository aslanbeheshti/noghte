/* تب «تحلیل تغییر فودکست» ماژول HIFO (#hf-p-fcc) — دو دوره از api/hifo/food-cost-change (دیتابیس اپ).
   تغییر هزینه‌ی مواد به اثر مقدار، اثر بهای واحد، ترکیب و اثر متقابل شکسته می‌شود؛
   تغییر فودکاست ٪ به اثر بها، اثر قیمت فروش و اثر متقابل. جمع جزءها دقیقاً برابر تغییر کل است.
   فیلترها و چیدمان هر کاربر در localStorage می‌ماند. فقط خواندن. */
(function (w) {
  'use strict';
  var $ = App.$, esc = App.esc, fa = App.fa, fa2 = App.fa2;
  var API = '/api/hifo/food-cost-change';
  var PREF = 'ui.fcc.';
  var JM = ['فروردین', 'اردیبهشت', 'خرداد', 'تیر', 'مرداد', 'شهریور', 'مهر', 'آبان', 'آذر', 'دی', 'بهمن', 'اسفند'];

  var C = {
    inited: false, busy: false, seq: 0, data: null, query: '',
    role: null, currency: 'ریال', today: null, period: null
  };

  /* ---------- ابزار ---------- */
  function pad(n) { return (n < 10 ? '0' : '') + n; }
  function pref(k, v) {
    var key = PREF + k + '.' + ((w.Session && Session.get && Session.get('username')) || '_');
    try {
      if (v === undefined) return w.localStorage.getItem(key);
      if (v === null) w.localStorage.removeItem(key);
      else w.localStorage.setItem(key, String(v));
    } catch (e) { }
    return null;
  }
  function monthKey(iso) { var p = J.jParts(iso); return p[0] + '-' + p[1]; }
  function monthLabel(iso) { var p = J.jParts(iso); return JM[p[1] - 1] + ' ' + fa(p[0]); }
  /** «y-m» → بازهٔ ISO همان ماه شمسی */
  function monthRange(key) {
    var p = String(key).split('-'), y = +p[0], m = +p[1];
    var a = J.j2g(y, m, 1), b = J.j2g(y, m, J.jMonthLen(y, m));
    return { from: a[0] + '-' + pad(a[1]) + '-' + pad(a[2]), to: b[0] + '-' + pad(b[1]) + '-' + pad(b[2]) };
  }
  function monthsBack(n, fromIso) {
    var p = J.jParts(fromIso), y = p[0], m = p[1], out = [];
    for (var i = 0; i < n; i++) {
      out.push({ key: y + '-' + m, label: JM[m - 1] + ' ' + fa(y) });
      if (--m < 1) { m = 12; y--; }
    }
    return out;
  }
  function money(n) {
    if (n == null || isNaN(n)) return '—';
    var a = Math.abs(n);
    if (a >= 1e9) return fa2(n / 1e9) + ' میلیارد';
    if (a >= 1e6) return fa2(n / 1e6) + ' میلیون';
    return fa(n);
  }
  function signed(n) { return n == null ? '—' : (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n)); }
  function pct(n) { return n == null ? '—' : (n > 0 ? '+' : n < 0 ? '−' : '') + fa2(Math.abs(n)) + '٪'; }
  function cls(n) { return n > 0 ? 'is-up' : n < 0 ? 'is-down' : ''; }
  function status(msg, err) {
    var el = $('#fcc-status');
    el.className = 'status' + (err ? ' is-err' : '');
    el.textContent = msg || '';
  }

  /* ---------- فیلترها ---------- */
  function init() {
    var today = C.today || J.todayTehran();
    // پیش‌فرض: ماه گذشته‌ی کامل نسبت به ماه قبلش
    var opts = monthsBack(24, today);
    var cur = pref('cur') || opts[1].key;
    var base = pref('base') || opts[2].key;
    fillSelect($('#fcc-cur'), opts, cur);
    fillSelect($('#fcc-base'), opts, base);
    pref('cur', cur); pref('base', base);

    $('#fcc-go').addEventListener('click', load);
    $('#fcc-cur').addEventListener('change', function () { pref('cur', this.value); });
    $('#fcc-base').addEventListener('change', function () { pref('base', this.value); });
    $('#fcc-branch').addEventListener('change', function () { pref('branch', this.value); load(); });
    $('#fcc-channel').addEventListener('change', function () { pref('channel', this.value); load(); });
    $('#fcc-brand').addEventListener('change', function () {
      pref('brand', this.value);
      // منو از برند پیروی می‌کند: با عوض شدن برند، منوی قبلی پاک می‌شود
      pref('menu', null);
      fillMenus(this.value);
      load();
    });
    $('#fcc-menu').addEventListener('change', function () { pref('menu', this.value); load(); });
    $('#fcc-q').addEventListener('input', function () {
      C.query = this.value.trim();
      pref('q', C.query);
      if (C.data) table(C.data);
    });
    C.query = pref('q') || '';
    $('#fcc-q').value = C.query;
    C.inited = true;
    load();
  }

  function fillSelect(sel, opts, value) {
    sel.innerHTML = opts.map(function (o) {
      return '<option value="' + o.key + '"' + (o.key === value ? ' selected' : '') + '>' + esc(o.label) + '</option>';
    }).join('');
  }

  function query() {
    var cur = monthRange($('#fcc-cur').value);
    var base = monthRange($('#fcc-base').value);
    var qs = '?from=' + cur.from + '&to=' + cur.to + '&compareFrom=' + base.from + '&compareTo=' + base.to;
    var b = $('#fcc-branch').value, ch = $('#fcc-channel').value;
    var br = $('#fcc-brand').value, mn = $('#fcc-menu').value;
    if (b) qs += '&branchId=' + encodeURIComponent(b);
    if (ch) qs += '&channel=' + encodeURIComponent(ch);
    if (br) qs += '&brandId=' + encodeURIComponent(br);
    if (mn) qs += '&menuId=' + encodeURIComponent(mn);
    return qs;
  }

  async function load() {
    if (C.busy) return;
    C.busy = true;
    var seq = ++C.seq;
    $('#fcc-go').disabled = true;
    $('#fcc-body').hidden = true;
    $('#fcc-empty').innerHTML = '';
    $('#fcc-kpis').innerHTML = '';
    status('در حال خواندن دو دوره از گزارش کانال…');

    var r = await App.get(API + query());
    C.busy = false;
    $('#fcc-go').disabled = false;
    if (seq !== C.seq) return;
    if (!r.ok || !r.data) { status((r.data && r.data.message) || 'دریافت گزارش ناموفق بود.', true); return; }
    status('');
    C.data = r.data;
    fillOptions(r.data);
    render(r.data);
  }

  function fillOptions(d) {
    var bSel = $('#fcc-branch');
    if (bSel.options.length <= 1 && (d.branchOptions || []).length) {
      var keep = pref('branch') || '';
      bSel.innerHTML = '<option value="">همه‌ی شعب</option>' + d.branchOptions.map(function (o) {
        return '<option value="' + esc(o.key) + '">' + esc(o.title) + '</option>';
      }).join('');
      bSel.value = keep;
    }
    var brSel = $('#fcc-brand');
    if (brSel.options.length <= 1 && (d.brandOptions || []).length) {
      brSel.innerHTML = '<option value="">همه‌ی برندها</option>' + d.brandOptions.map(function (o) {
        return '<option value="' + o.id + '">' + esc(o.title) + '</option>';
      }).join('');
      brSel.value = pref('brand') || '';
    }
    C.menus = d.menuOptions || [];
    fillMenus(brSel.value);
    var cSel = $('#fcc-channel');
    if (cSel.options.length <= 1 && (d.channelOptions || []).length) {
      var keepC = pref('channel') || '';
      cSel.innerHTML = '<option value="">همه‌ی کانال‌ها</option>' + d.channelOptions.map(function (o) {
        return '<option value="' + esc(o.key) + '">' + esc(o.title) + '</option>';
      }).join('');
      cSel.value = keepC;
    }
  }

  /** فهرست منو فقط منوهای برند انتخاب‌شده را نشان می‌دهد؛ بدون برند، همه‌ی منوها */
  function fillMenus(brandId) {
    var sel = $('#fcc-menu');
    var list = (C.menus || []).filter(function (m) { return !brandId || String(m.brandId) === String(brandId); });
    sel.innerHTML = '<option value="">همه‌ی منوها</option>' + list.map(function (m) {
      return '<option value="' + m.id + '">' + esc(m.title) + '</option>';
    }).join('');
    sel.value = pref('menu') || '';
    if (!sel.value) pref('menu', null);
  }

  /* ---------- نمایش ---------- */
  function render(d) {
    var t = d.totals || {};
    UI.kpis($('#fcc-kpis'), [
      { label: 'هزینهٔ مواد دوره', icon: 'receipt', accent: true, amount: t.costCurrent, unit: C.currency,
        hint: 'فودکاست ' + (t.foodCostPctCurrent == null ? '—' : fa2(t.foodCostPctCurrent) + '٪') },
      { label: 'هزینهٔ مواد مبنا', icon: 'history', amount: t.costBase, unit: C.currency,
        hint: 'فودکاست ' + (t.foodCostPctBase == null ? '—' : fa2(t.foodCostPctBase) + '٪') },
      { label: 'تغییر هزینه', icon: 'trending-up', amount: t.change, unit: C.currency,
        hint: pct(t.changePct) + ' نسبت به مبنا' },
      { label: 'تغییر فودکاست ٪', icon: 'percentage',
        value: (t.foodCostPctChange == null ? '—' : fa2(t.foodCostPctChange) + ' واحد'),
        hint: 'اثر بها ' + pct((t.pctBridge || {}).costEffect) + ' · اثر قیمت ' + pct((t.pctBridge || {}).priceEffect) }
    ]);

    var empty = $('#fcc-empty');
    if (!d.rows || !d.rows.length) {
      empty.innerHTML = '<div class="empty-st dash-empty"><b>برای این دو دوره داده‌ی قابل‌مقایسه‌ای نیست</b>' +
        '<span>یا فروش این دوره‌ها دریافت نشده، یا اجرای HIFO برایشان ذخیره نشده، یا ترکیب غذا و کانال در هر دو دوره بهای معتبر نداشته.</span></div>';
      return;
    }
    empty.innerHTML = '';
    $('#fcc-body').hidden = false;
    bridge(t);
    table(d);

    var notes = [];
    if (d.newRows) notes.push(fa(d.newRows) + ' ترکیب غذا و کانال فقط در دورهٔ جاری.');
    if (d.removedRows) notes.push(fa(d.removedRows) + ' ترکیب غذا و کانال فقط در دورهٔ مبنا.');
    if (d.excludedRows) notes.push(fa(d.excludedRows) + ' ترکیب در یکی از دو دوره بهای معتبر نداشت.');
    (d.warnings || []).forEach(function (x) { notes.push(x); });
    $('#fcc-hint').textContent = notes.join(' ');
  }

  function bridge(t) {
    var b = t.amountBridge || {};
    var parts = [
      ['اثر مقدار فروش', b.volume || 0],
      ['اثر بهای واحد', b.rate || 0],
      ['اثر ترکیب سبد', b.mix || 0],
      ['ترکیب × بها', b.mixRate || 0],
      ['اثر متقابل حجم', b.interaction || 0]
    ];
    var host = $('#fcc-chart');
    host.innerHTML = '';
    var start = Number(t.costBase) || 0;
    var bars = [{ label: 'هزینهٔ مبنا', start: 0, end: start, total: true, value: start }];
    var run = start;
    parts.forEach(function (p) {
      bars.push({ label: p[0], start: run, end: run + p[1], total: false, value: p[1] });
      run += p[1];
    });
    bars.push({ label: 'هزینهٔ دوره', start: 0, end: run, total: true, value: run });

    var W = host.clientWidth || 720, H = 260, padL = 8, padR = 8, padT = 22, padB = 46;
    var iw = W - padL - padR, ih = H - padT - padB;
    var max = 1;
    bars.forEach(function (x) { max = Math.max(max, x.start, x.end); });
    max *= 1.06;
    var y = function (v) { return padT + ih - (v / max) * ih; };
    var bw = iw / bars.length, barW = Math.min(76, bw * 0.56);
    var NS = 'http://www.w3.org/2000/svg';
    var svg = document.createElementNS(NS, 'svg');
    svg.setAttribute('viewBox', '0 0 ' + W + ' ' + H);
    svg.setAttribute('width', '100%'); svg.setAttribute('height', H);
    svg.setAttribute('role', 'img');
    svg.setAttribute('aria-label', 'پل تغییر هزینهٔ مواد از دورهٔ مبنا تا دورهٔ جاری');

    for (var g = 0; g <= 3; g++) {
      var gv = max * g / 3;
      var ln = document.createElementNS(NS, 'line');
      ln.setAttribute('x1', padL); ln.setAttribute('x2', W - padR);
      ln.setAttribute('y1', y(gv)); ln.setAttribute('y2', y(gv));
      ln.setAttribute('stroke', 'var(--line, #ECECF4)');
      svg.appendChild(ln);
    }

    bars.forEach(function (x, i) {
      var cx = padL + i * bw + bw / 2, left = cx - barW / 2;
      var top = y(Math.max(x.start, x.end));
      var h = Math.max(2, Math.abs(y(x.start) - y(x.end)));
      var rect = document.createElementNS(NS, 'rect');
      rect.setAttribute('x', left); rect.setAttribute('y', top);
      rect.setAttribute('width', barW); rect.setAttribute('height', h);
      rect.setAttribute('rx', '4');
      rect.setAttribute('fill', x.total ? 'var(--primary, #5B4CF0)' : (x.value >= 0 ? 'var(--danger-chart, #FF4A55)' : 'var(--ok-chart, #2BC155)'));
      svg.appendChild(rect);

      var val = document.createElementNS(NS, 'text');
      val.setAttribute('x', cx); val.setAttribute('y', top - 6);
      val.setAttribute('text-anchor', 'middle'); val.setAttribute('font-size', '11.5');
      val.setAttribute('fill', 'var(--ink-2, #55536B)'); val.setAttribute('font-weight', '600');
      val.textContent = x.total ? money(x.value) : signed(x.value);
      svg.appendChild(val);

      var lab = document.createElementNS(NS, 'text');
      lab.setAttribute('x', cx); lab.setAttribute('y', H - 16);
      lab.setAttribute('text-anchor', 'middle'); lab.setAttribute('font-size', '11');
      lab.setAttribute('fill', 'var(--ink-3, #6C6985)');
      lab.textContent = x.label;
      svg.appendChild(lab);
    });

    host.appendChild(svg);
    $('#fcc-legend').innerHTML =
      '<span style="--c:var(--primary)">هزینهٔ کل</span>' +
      '<span style="--c:var(--danger-chart)">افزایش‌دهنده</span>' +
      '<span style="--c:var(--ok-chart)">کاهش‌دهنده</span>';
  }

  function table(d) {
    var rows = (d.rows || []).filter(function (r) {
      if (!C.query) return true;
      var q = C.query.toLowerCase();
      return (r.title || '').toLowerCase().indexOf(q) >= 0 || String(r.code || '').indexOf(q) >= 0;
    });
    if (!rows.length) {
      $('#fcc-tbody').innerHTML = '<tr><td colspan="10" class="muted" style="text-align:center;padding:14px">غذایی با این فیلتر پیدا نشد.</td></tr>';
      return;
    }
    var maxShare = 1;
    rows.forEach(function (r) { maxShare = Math.max(maxShare, Math.abs(r.share || 0)); });

    $('#fcc-tbody').innerHTML = rows.map(function (r) {
      var w = Math.min(100, Math.abs(r.share || 0) / maxShare * 100);
      var col = (r.share || 0) >= 0 ? 'var(--danger-chart)' : 'var(--ok-chart)';
      return '<tr>' +
        '<td><b>' + esc(r.title) + '</b><br><small class="muted">' + esc(r.code) + '</small></td>' +
        '<td><small>' + esc(r.channelLabel || 'بدون کانال') + '</small></td>' +
        '<td>' + fa2(r.quantityCurrent) + ' <small class="muted">' + esc(r.unit) + '</small></td>' +
        '<td>' + fa2(r.quantityBase) + '</td>' +
        '<td>' + money(r.unitCostCurrent) + '</td>' +
        '<td>' + money(r.unitCostBase) + '</td>' +
        '<td class="' + cls(r.volumeEffect) + '">' + signed(r.volumeEffect) + '</td>' +
        '<td class="' + cls(r.rateEffect) + '">' + signed(r.rateEffect) + '</td>' +
        '<td class="' + cls(r.delta) + '"><b>' + signed(r.delta) + '</b></td>' +
        '<td><span class="fcc-meter" aria-hidden="true"><i style="width:' + w + '%;background:' + col + '"></i></span>' +
        '<small class="muted">' + pct(r.share) + '</small></td>' +
        '</tr>';
    }).join('');
  }

  /* ---------- چرخهٔ عمر ---------- */
  w.FoodCostChangeView = {
    open: function (o) {
      C.role = o.role; C.currency = o.currency || 'ریال'; C.today = o.today || J.todayTehran();
      if (!C.inited) init();
      else if (C.data) render(C.data);
    },
    /** ترک تب: درخواست در جریان رها می‌شود تا نتیجه‌اش روی ورودی تازه ننشیند */
    leave: function () { C.seq++; }
  };
})(window);
