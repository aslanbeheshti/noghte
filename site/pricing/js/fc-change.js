/* کارت داشبورد «تحلیل تغییر فودکست».
   دو دوره از همان گزارش فودکاست ٪ می‌گیرد و تغییر هزینهٔ مواد را به اثر حجم، نرخ،
   ترکیب منو و اثر متقابل می‌شکند؛ تغییر فودکاست ٪ هم به اثر بها، اثر قیمت فروش و اثر متقابل.
   جمع جزءها دقیقاً برابر تغییر کل است. فقط خواندن. */
(function (w) {
  'use strict';
  var $ = App.$, esc = App.esc, fa = App.fa, fa2 = App.fa2;
  var api = '/api/hifo/food-cost-change';
  var JM = ['فروردین', 'اردیبهشت', 'خرداد', 'تیر', 'مرداد', 'شهریور', 'مهر', 'آبان', 'آذر', 'دی', 'بهمن', 'اسفند'];
  var state = { ready: false, busy: false, seq: 0, data: null, query: '' };

  function pad(n) { return (n < 10 ? '0' : '') + n; }
  function monthLabel(y, m) { return JM[m - 1] + ' ' + fa(y); }

  /** «y-m» → بازهٔ ISO همان ماه شمسی */
  function range(key) {
    var p = String(key).split('-'), y = Number(p[0]), m = Number(p[1]);
    var g1 = J.j2g(y, m, 1);
    var g2 = J.j2g(y, m, J.jMonthLen(y, m));
    return { from: g1[0] + '-' + pad(g1[1]) + '-' + pad(g1[2]),
             to: g2[0] + '-' + pad(g2[1]) + '-' + pad(g2[2]) };
  }

  function months(count) {
    var t = J.jParts(J.jIso(new Date().toISOString())), y = t[0], m = t[1], out = [];
    for (var i = 0; i < count; i++) {
      out.push({ key: y + '-' + m, label: monthLabel(y, m) });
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
    var el = $('#fc-status');
    el.className = 'status' + (err ? ' is-err' : '');
    el.textContent = msg || '';
  }

  function initControls() {
    var opts = months(24);
    $('#fc-month').innerHTML = opts.map(function (o) { return '<option value="' + o.key + '">' + o.label + '</option>'; }).join('');
    $('#fc-compare').innerHTML = opts.map(function (o) { return '<option value="' + o.key + '">' + o.label + '</option>'; }).join('');
    // پیش‌فرض: ماه گذشته‌ی کامل نسبت به ماه قبلش
    $('#fc-month').value = opts[1].key;
    $('#fc-compare').value = opts[2].key;

    App.get('/api/branches').then(function (r) {
      if (!r.ok || !Array.isArray(r.data)) return; // Viewer: دسترسی ندارد؛ «همه‌ی شعب» می‌ماند
      var html = '<option value="">همه‌ی شعب</option>';
      r.data.forEach(function (b) {
        html += '<option value="' + b.id + '">' + esc(b.title) + '</option>';
      });
      $('#fc-branch').innerHTML = html;
    }).catch(function () { });

    $('#fc-go').addEventListener('click', load);
    $('#fc-q').addEventListener('input', function (e) {
      state.query = e.target.value.trim();
      if (state.data) renderTable(state.data);
    });
  }

  function bridgeParts(t) {
    var b = t.amountBridge || {};
    return [
      ['اثر حجم فروش', b.volume || 0],
      ['اثر نرخ مواد', b.rate || 0],
      ['اثر ترکیب منو', b.mix || 0],
      ['اثر ترکیب × نرخ', b.mixRate || 0],
      ['اثر متقابل حجم', b.interaction || 0]
    ];
  }

  function renderStats(t) {
    var items = [
      { label: 'هزینهٔ مواد دوره', value: money(t.costCurrent), sub: 'فودکاست ' + fa2(t.foodCostPctCurrent) + '٪', cls: '' },
      { label: 'هزینهٔ مواد مبنا', value: money(t.costBase), sub: 'فودکاست ' + fa2(t.foodCostPctBase) + '٪', cls: '' },
      { label: 'تغییر هزینه', value: signed(t.change), sub: pct(t.changePct) + ' نسبت به مبنا', cls: cls(t.change) },
      { label: 'تغییر فودکاست ٪', value: (t.foodCostPctChange > 0 ? '+' : t.foodCostPctChange < 0 ? '−' : '') + fa2(Math.abs(t.foodCostPctChange || 0)) + ' واحد',
        sub: 'اثر بها ' + pct((t.pctBridge || {}).costEffect) + ' · اثر قیمت ' + pct((t.pctBridge || {}).priceEffect), cls: cls(t.foodCostPctChange) }
    ];
    $('#fc-stats').innerHTML = items.map(function (x) {
      return '<article class="card"><span class="muted">' + x.label + '</span><strong class="' + x.cls + '">' + x.value +
        '</strong><small class="muted">' + x.sub + '</small></article>';
    }).join('');
  }

  function renderBridge(t) {
    var host = $('#fc-bridge');
    host.innerHTML = '';
    var parts = bridgeParts(t);
    var start = Number(t.costBase) || 0;
    var bars = [{ label: 'هزینهٔ مبنا', start: 0, end: start, total: true, value: start }];
    var run = start;
    parts.forEach(function (p) {
      var st = run, en = run + p[1];
      bars.push({ label: p[0], start: st, end: en, total: false, value: p[1] });
      run = en;
    });
    bars.push({ label: 'هزینهٔ دوره', start: 0, end: run, total: true, value: run });

    var W = host.clientWidth || 720, H = 260, padL = 8, padR = 8, padT = 22, padB = 46;
    var iw = W - padL - padR, ih = H - padT - padB;
    var max = Math.max.apply(null, bars.map(function (b) { return Math.max(b.start, b.end); })) || 1;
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
      var v = max * g / 3;
      var ln = document.createElementNS(NS, 'line');
      ln.setAttribute('x1', padL); ln.setAttribute('x2', W - padR);
      ln.setAttribute('y1', y(v)); ln.setAttribute('y2', y(v));
      ln.setAttribute('stroke', 'var(--line, #eef1f0)');
      svg.appendChild(ln);
    }

    bars.forEach(function (b, i) {
      var cx = padL + i * bw + bw / 2, x = cx - barW / 2;
      var top = y(Math.max(b.start, b.end));
      var h = Math.max(2, Math.abs(y(b.start) - y(b.end)));
      var rect = document.createElementNS(NS, 'rect');
      rect.setAttribute('x', x); rect.setAttribute('y', top);
      rect.setAttribute('width', barW); rect.setAttribute('height', h);
      rect.setAttribute('rx', '4');
      rect.setAttribute('fill', b.total ? '#0f766e' : (b.value >= 0 ? '#e11d48' : '#0d9488'));
      svg.appendChild(rect);

      var val = document.createElementNS(NS, 'text');
      val.setAttribute('x', cx); val.setAttribute('y', top - 6);
      val.setAttribute('text-anchor', 'middle'); val.setAttribute('font-size', '11.5');
      val.setAttribute('fill', '#41524f'); val.setAttribute('font-weight', '600');
      val.textContent = b.total ? money(b.value) : signed(b.value);
      svg.appendChild(val);

      var lab = document.createElementNS(NS, 'text');
      lab.setAttribute('x', cx); lab.setAttribute('y', H - 16);
      lab.setAttribute('text-anchor', 'middle'); lab.setAttribute('font-size', '11');
      lab.setAttribute('fill', '#6b7b78');
      lab.textContent = b.label;
      svg.appendChild(lab);
    });

    host.appendChild(svg);
    $('#fc-legend').innerHTML =
      '<span><i class="dot" style="background:#0f766e"></i>هزینهٔ کل</span>' +
      '<span><i class="dot" style="background:#e11d48"></i>افزایش‌دهنده</span>' +
      '<span><i class="dot" style="background:#0d9488"></i>کاهش‌دهنده</span>';
  }

  function renderTable(r) {
    var rows = (r.dishes || []).filter(function (d) {
      if (!state.query) return true;
      var q = state.query.toLowerCase();
      return (d.title || '').toLowerCase().indexOf(q) >= 0 || String(d.code || '').indexOf(q) >= 0;
    });
    if (!rows.length) {
      $('#fc-tbody').innerHTML = '<tr><td colspan="9" class="muted" style="text-align:center;padding:14px">غذایی با این فیلتر پیدا نشد.</td></tr>';
      return;
    }
    var maxShare = Math.max.apply(null, rows.map(function (d) { return Math.abs(d.share || 0); }).concat([1]));
    $('#fc-tbody').innerHTML = rows.map(function (d) {
      var w = Math.min(100, Math.abs(d.share || 0) / maxShare * 100);
      var color = (d.share || 0) >= 0 ? '#e11d48' : '#0d9488';
      return '<tr>' +
        '<td><b>' + esc(d.title || '') + '</b><br><small class="muted"><bdi>' + esc(d.code || '') + '</bdi></small></td>' +
        '<td><bdi>' + fa2(d.quantityCurrent) + '</bdi> <small class="muted">' + esc(d.unit || '') + '</small></td>' +
        '<td><bdi>' + fa2(d.quantityBase) + '</bdi></td>' +
        '<td><bdi>' + money(d.unitCostCurrent) + '</bdi></td>' +
        '<td><bdi>' + money(d.unitCostBase) + '</bdi></td>' +
        '<td class="' + cls(d.rateEffect) + '"><bdi>' + signed(d.rateEffect) + '</bdi></td>' +
        '<td class="' + cls(d.quantityEffect) + '"><bdi>' + signed(d.quantityEffect) + '</bdi></td>' +
        '<td class="' + cls(d.delta) + '"><bdi>' + signed(d.delta) + '</bdi></td>' +
        '<td><span class="fc-meter" aria-hidden="true"><i style="width:' + w + '%;background:' + color + '"></i></span>' +
        '<small class="muted">' + pct(d.share) + '</small></td>' +
        '</tr>';
    }).join('');
  }

  function render(r) {
    state.data = r;
    var t = r.totals || {};
    renderStats(t);
    renderBridge(t);
    renderTable(r);
    $('#fc-body').hidden = false;

    var notes = [];
    if (r.newDishes) notes.push(fa(r.newDishes) + ' غذای تازه در دوره.');
    if (r.removedDishes) notes.push(fa(r.removedDishes) + ' غذا فقط در دورهٔ مبنا.');
    (r.warnings || []).forEach(function (x) { notes.push(x); });
    $('#fc-hint').textContent = notes.join(' ');

    var empty = $('#fc-empty');
    empty.innerHTML = (t.costCurrent || t.costBase)
      ? ''
      : '<div class="empty-st dash-empty"><b>برای این دوره داده‌ای نیست</b><span>یا فروش این دوره دریافت نشده، یا اجرای HIFO برای آن ذخیره نشده است.</span></div>';
  }

  async function load() {
    if (state.busy) return;
    var cur = range($('#fc-month').value);
    var cmp = range($('#fc-compare').value);
    var branch = $('#fc-branch').value;
    var qs = new URLSearchParams({
      from: cur.from, to: cur.to, compareFrom: cmp.from, compareTo: cmp.to
    });
    if (branch) qs.set('branchIds', branch);

    state.busy = true;
    var seq = ++state.seq;
    $('#fc-go').disabled = true;
    $('#fc-body').hidden = true;
    $('#fc-empty').innerHTML = '';
    status('در حال خواندن دو دوره از گزارش فودکاست…');

    var r = await App.get(api + '?' + qs);
    state.busy = false;
    $('#fc-go').disabled = false;
    if (seq !== state.seq) return;

    if (!r.ok || !r.data) {
      status((r.data && r.data.message) || 'دریافت گزارش ناموفق بود.', true);
      return;
    }
    status('');
    render(r.data);
  }

  w.FcChangeCard = {
    /** از app.js صدا زده می‌شود: اولین بار کنترل‌ها ساخته و گزارش خوانده می‌شود. */
    load: function () {
      var card = $('#d-fcchange');
      if (!card) return;
      card.hidden = false;
      if (!state.ready) { initControls(); state.ready = true; }
      load();
    }
  };
})(window);
