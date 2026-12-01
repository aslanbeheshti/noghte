/* «گزارش وضعیت ERP» (#v-erpstatus) — فقط از api/erp-status-report (هیچ تماس مستقیم با ERP از مرورگر).
   دوره: ماه شمسی (پیش‌فرض) یا بازه‌ی دلخواه. «محاسبه» (Admin، Finance) در پس‌زمینه از ERP می‌خواند و برای همان دوره ذخیره می‌کند؛
   باز کردن گزارش ذخیره‌شده فوری است. Viewer فقط گزارش ذخیره‌شده را بدون مبالغ می‌بیند. app.js با show('erpstatus') → ErpStatusView.open(...) صدا می‌زند. */
(function (w) {
  'use strict';
  var $ = App.$, fa = App.fa, esc = App.esc, toast = App.toast;
  var API = '/api/erp-status-report';
  var S = { inited: false, role: null, currency: 'ریال', today: null, list: [], data: null, period: null, seq: 0, timer: null, jobId: null };
  var TILE_COLORS = ['var(--chart-1)', 'var(--chart-6)', 'var(--chart-2)', 'var(--chart-3)', 'var(--chart-4)', 'var(--chart-5)', 'var(--chart-7)', 'var(--chart-8)'];
  var STATUS_COLORS = ['var(--chart-2)', 'var(--chart-3)', 'var(--chart-7)', 'var(--chart-8)', 'var(--chart-4)', 'var(--chart-6)', 'var(--chart-5)', 'var(--chart-1)'];

  function canCompute() { return S.role === 'Admin' || S.role === 'Finance'; }
  function today() { return S.today || J.todayTehran(); }
  function dot(n) { return n ? fa(n) : '<span class="mt">·</span>'; }
  function num(n) { return n == null ? '<span class="mt">—</span>' : fa(n); }
  function money(n) { return n == null ? '—' : fa(S.currency === 'تومان' ? n / 10 : n); }
  function dtFa(s) {
    if (!s) return '';
    var d = new Date(/Z$|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z');
    if (isNaN(d)) return '';
    return d.toLocaleString('fa-IR', { timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' });
  }
  function none() { return '<div class="es-none">سندی نیست</div>'; }
  function periodLabel(type, from, to) {
    return type === 'month' ? J.jMonthLabel(from) : J.isoToJ(from) + ' تا ' + J.isoToJ(to);
  }
  function qs(p) { return 'type=' + encodeURIComponent(p.type) + '&from=' + encodeURIComponent(p.from) + '&to=' + encodeURIComponent(p.to); }

  /* ---------- دوره ---------- */
  function monthOptions() {
    var p = J.jParts(today()), y = p[0], m = p[1], html = '';
    for (var i = 0; i < 24; i++) {
      var from = J.jIso(y, m, 1), to = J.jIso(y, m, J.jMonthLen(y, m));
      html += '<option value="' + from + '|' + to + '">' + esc(J.JM[m - 1] + ' ' + J.faD(y)) + (i === 0 ? ' (جاری)' : '') + '</option>';
      m--; if (m < 1) { m = 12; y--; }
    }
    $('#es-month').innerHTML = html;
  }
  function current() {
    var type = $('#es-type').value;
    if (type === 'month') {
      var v = ($('#es-month').value || '').split('|');
      return { type: 'month', from: v[0], to: v[1] };
    }
    return { type: 'range', from: J.jval($('#es-from')), to: J.jval($('#es-to')) };
  }
  function validate(p) {
    if (!p.from || !p.to) { toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1); return false; }
    if (p.from > p.to) { toast('«از تاریخ» بعد از «تا تاریخ» است.', 1); return false; }
    if (p.from > today()) { toast('این دوره هنوز شروع نشده است.', 1); return false; }
    return true;
  }
  function syncType() {
    var range = $('#es-type').value === 'range';
    $('#es-month-f').hidden = range;
    $('#es-from-f').hidden = !range;
    $('#es-to-f').hidden = !range;
  }
  function setPeriod(p) {
    $('#es-type').value = p.type;
    $('#es-type').dispatchEvent(new Event('change', { bubbles: true }));
    if (p.type === 'month') {
      var val = p.from + '|' + p.to;
      if (![].some.call($('#es-month').options, function (o) { return o.value === val; }))
        $('#es-month').insertAdjacentHTML('beforeend', '<option value="' + val + '">' + esc(J.jMonthLabel(p.from)) + '</option>');
      $('#es-month').value = val;
    } else { J.setJ($('#es-from'), p.from); J.setJ($('#es-to'), p.to); }
    syncType();
  }

  /* ---------- فهرست گزارش‌های ذخیره‌شده ---------- */
  async function loadList() {
    var r = await App.get(API);
    if (!r.ok || !r.data) return;
    S.today = r.data.today || S.today;
    S.list = r.data.reports || [];
    var box = $('#es-saved');
    var saved = S.list.filter(function (x) { return x.hasPayload || x.status === 'failed'; });
    box.hidden = !saved.length;
    box.innerHTML = saved.length ? '<span>گزارش‌های ذخیره‌شده:</span>' + saved.slice(0, 24).map(function (x) {
      return '<button type="button" data-p="' + esc(x.periodType + '|' + x.from + '|' + x.to) + '"' + (x.hasPayload ? '' : ' class="fail"') +
        ' title="' + esc(x.hasPayload ? 'محاسبه: ' + dtFa(x.computedAt) + ' — ' + (x.computedBy || '') : (x.error || 'محاسبه ناموفق')) + '">' +
        esc(periodLabel(x.periodType, x.from, x.to)) + (x.periodType === 'range' ? ' (بازه)' : '') + '</button>';
    }).join('') : '';
  }

  /* ---------- نمایش گزارش ذخیره‌شده ---------- */
  async function load(p) {
    p = p || current();
    if (!validate(p)) return;
    S.period = p;
    var seq = ++S.seq;
    $('#es-run').hidden = !canCompute();
    UI.status($('#es-status'), 'در حال دریافت گزارش ذخیره‌شده…');
    var r = await App.get(API + '/report?' + qs(p));
    if (seq !== S.seq) return;
    // «در حال محاسبه…» برای همه‌ی نقش‌ها (Viewer به /jobs دسترسی ندارد؛ فقط دکمه‌ی بارگذاری دوباره)
    $('#es-running').hidden = !(r.data && r.data.status === 'running');
    if (r.ok && r.data) {
      S.data = r.data;
      UI.status($('#es-status'), '');
      render();
    } else {
      S.data = null;
      $('#es-body').hidden = true;
      $('#es-print').disabled = $('#es-xls').disabled = true;
      var m = (r.data && r.data.message) || 'گزارش دریافت نشد.';
      if (r.status === 404 && r.data && r.data.notComputed) {
        UI.status($('#es-status'), '');
        $('#es-empty').innerHTML = '<div class="card"><div class="empty-st"><span class="ei"><i class="ti ti-report-analytics" aria-hidden="true"></i></span><b>' +
          esc(periodLabel(p.type, p.from, p.to)) + ' هنوز محاسبه نشده است</b><span>' + esc(canCompute() ? 'برای خواندن اعداد از ERP و ذخیره‌ی گزارش، «محاسبه» را بزنید.' : 'گزارش این دوره را مدیر یا مالی محاسبه می‌کند.') + '</span>' +
          (r.data.error ? '<span class="es-fail" style="display:block;margin-top:10px">' + esc('آخرین محاسبه ناموفق بود: ' + r.data.error) + '</span>' : '') + '</div></div>';
      } else { $('#es-empty').innerHTML = ''; UI.status($('#es-status'), m, 'err'); }
    }
    runLabel();
    var job = r.data && r.data.job;
    if (job && job.status === 'Running' && canCompute()) { S.jobId = job.id; poll(job); }
  }
  function runLabel() {
    var has = !!(S.data && S.data.payload);
    $('#es-run').querySelector('span').textContent = has ? 'محاسبه‌ی مجدد' : 'محاسبه';
  }

  /* ---------- محاسبه (پس‌زمینه) ---------- */
  async function run() {
    var p = current();
    if (!validate(p)) return;
    if (S.data && S.data.payload && S.period && S.period.from === p.from && S.period.to === p.to && S.period.type === p.type) {
      var ok = await UI.confirm({ title: 'محاسبه‌ی مجدد', message: 'گزارش ذخیره‌شده‌ی ' + periodLabel(p.type, p.from, p.to) + ' با اعداد تازه‌ی ERP جایگزین می‌شود (نتیجه‌ی قبلی برای مقایسه نگه داشته می‌شود). ادامه می‌دهید؟', confirmText: 'محاسبه‌ی مجدد' });
      if (!ok) return;
    }
    S.period = p;
    $('#es-run').disabled = true;
    var r = await App.post(API + '/compute', p);
    if (!r.ok || !r.data) {
      $('#es-run').disabled = false;
      var m = (r.data && r.data.message) || 'شروع محاسبه ناموفق بود.';
      UI.status($('#es-status'), m, 'err'); return toast(m, 1);
    }
    S.jobId = r.data.id;
    poll(r.data);
  }
  function poll(j) {
    clearTimeout(S.timer); S.timer = null;
    if (j.id !== S.jobId) return;
    var prog = $('#es-prog');
    if (j.status === 'Running') {
      $('#es-run').disabled = true;
      prog.hidden = false;
      prog.querySelector('b').style.width = (j.total > 0 ? 5 + 90 * j.done / j.total : 4) + '%';
      UI.status($('#es-status'), j.message + (j.total > 0 ? ' — ' + fa(j.done) + ' از ' + fa(j.total) : ''));
      S.timer = setTimeout(async function () {
        var s = await App.get(API + '/jobs/' + j.id);
        if (s.ok && s.data) return poll(s.data);
        if (!s.ok && (s.status === 0 || s.status >= 500)) { S.timer = setTimeout(function () { poll(j); }, 2000); return; }
        prog.hidden = true; $('#es-run').disabled = false;
        UI.status($('#es-status'), (s.data && s.data.message) || 'وضعیت محاسبه دریافت نشد.', 'err');
      }, 1200);
      return;
    }
    $('#es-run').disabled = false;
    prog.querySelector('b').style.width = '100%';
    setTimeout(function () { prog.hidden = true; }, 500);
    var p = { type: j.periodType, from: j.from, to: j.to };
    loadList();
    // کاربر در این فاصله دوره‌ی دیگری انتخاب کرده: فقط فهرست ذخیره‌شده‌ها تازه می‌شود
    var sel = current();
    if (sel.type !== p.type || sel.from !== p.from || sel.to !== p.to) {
      if (j.status === 'Failed') toast(j.message, 1); else toast('گزارش ' + periodLabel(p.type, p.from, p.to) + ' محاسبه شد');
      return;
    }
    if (j.status === 'Failed') {
      toast(j.message, 1);
      load(p).then(function () { UI.status($('#es-status'), j.message, 'err'); });
      return;
    }
    toast('گزارش وضعیت ERP محاسبه شد');
    load(p).then(function () { UI.status($('#es-status'), j.message, 'ok'); });
  }

  /* ---------- رندر ---------- */
  function render() {
    var d = S.data, p = d.payload;
    $('#es-empty').innerHTML = '';
    $('#es-body').hidden = false;
    $('#es-print').disabled = $('#es-xls').disabled = false;
    var label = periodLabel(p.periodType, p.from, p.to);
    var cur = $('#es-cur');
    cur.hidden = !p.isCurrent;
    if (p.isCurrent) {
      var t = J.jParts(p.dataThrough);
      cur.textContent = 'ناقص — ' + (p.periodType === 'month' ? 'ماه جاری' : 'بازه‌ی جاری') + ' تا ' + J.faD(t[2]) + ' ' + J.JM[t[1] - 1];
    }
    var fail = $('#es-fail');
    fail.hidden = d.status !== 'failed';
    fail.textContent = d.status === 'failed' ? 'آخرین «محاسبه‌ی مجدد» ناموفق بود: ' + (d.error || '') + ' — گزارش ذخیره‌شده‌ی قبلی نمایش داده می‌شود.' : '';
    $('#es-meta').innerHTML = '<b>' + esc(label) + '</b>' + (p.periodType === 'range' ? ' (' + esc(J.isoToJ(p.from) + ' تا ' + J.isoToJ(p.to)) + ')' : '') +
      ' · محاسبه: ' + esc(dtFa(p.computedAt)) + (p.computedBy ? ' — ' + esc(p.computedBy) : '') +
      '<br>اسناد بر اساس تاریخ سند (تهران) در دوره شمرده شده‌اند؛ داده‌های پایه و موجودی مربوط به لحظه‌ی محاسبه (' + esc(J.isoToJ(p.asOf)) + ') هستند.';
    var hasRun = !!d.previousRun;
    $('#es-cmp-box').hidden = !hasRun;
    if (!hasRun) $('#es-cmp').value = 'period';
    renderTiles();
    var wl = $('#es-warn');
    wl.hidden = !(p.warnings && p.warnings.length);
    wl.innerHTML = (p.warnings || []).map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
    renderLinks(p);
    renderDiagram(p);
    renderS3(p);
    renderPlanFlow(p);
    renderTargets(p);
    renderSales(p);
    renderGaps(p);
    renderMaster(p);
    renderBom(p);
    $('#es-rc-n').textContent = p.receipts ? '(' + fa(p.receipts.total) + ' سند)' : '';
    $('#es-is-n').textContent = p.issuances ? '(' + fa(p.issuances.total) + ' سند)' : '';
    $('#es-receipts').innerHTML = docTable(p.receipts, p.statuses, 'هدف رسید');
    $('#es-issuances').innerHTML = docTable(p.issuances, p.statuses, 'هدف حواله');
    var td = p.transferDestinations;
    $('#es-dest').innerHTML = td && (td.branches + td.production + td.central + td.other) > 0
      ? '<div class="es-dest"><b>حواله‌ی انتقال تأییدشده ←</b><span>' + fa(td.branches) + ' به انبار شعب</span><span>' + fa(td.production) + ' به انبارهای تولید</span><span>' + fa(td.central) + ' به انبار مرکزی</span>' +
        (td.other ? '<span>' + fa(td.other) + ' سایر/نامشخص</span>' : '') + '</div>' : '';
    renderOther(p);
    renderStock(p);
    renderNotes(p);
    UI.reveal && UI.reveal($('#v-erpstatus'));
  }

  function renderTiles() {
    var d = S.data, t = d.payload.tiles;
    var base = $('#es-cmp').value === 'run' && d.previousRun ? { tiles: d.previousRun.tiles, label: 'محاسبه‌ی قبلی (' + dtFa(d.previousRun.computedAt) + ')' }
      : d.compare ? { tiles: d.compare.tiles, label: periodLabel(d.compare.periodType, d.compare.from, d.compare.to) } : null;
    function delta(key) {
      if (!base || base.tiles[key] == null || t[key] == null) return '';
      var x = t[key] - base.tiles[key];
      return '<span class="td ' + (x > 0 ? 'up' : x < 0 ? 'dn' : '') + '" title="' + esc('نسبت به ' + base.label) + '">Δ ' + (x > 0 ? '+' : x < 0 ? '−' : '') + fa(Math.abs(x)) + ' نسبت به ' + esc(base.label) + '</span>';
    }
    var tiles = [
      { k: 'products', l: 'محصول/کالا', s: t.products == null ? '' : fa(t.productsRaw) + ' خام · ' + fa(t.productsSemi) + ' واسط · ' + fa(t.productsFinal) + ' نهایی' },
      { k: 'boms', l: 'BOM', s: 'نسخه‌ی فعال' },
      { k: 'receipts', l: 'رسید', s: t.receiptLines == null ? '' : fa(t.receiptLines) + ' ردیف' },
      { k: 'issuances', l: 'حواله', s: t.issuanceLines == null ? '' : fa(t.issuanceLines) + ' ردیف' },
      { k: 'transfers', l: 'حواله انتقال', s: t.transfersConfirmed == null ? '' : fa(t.transfersConfirmed) + ' تأییدشده' },
      { k: 'purchaseInvoices', l: 'صورتحساب خرید', s: t.purchaseInvoiceLines == null ? '' : fa(t.purchaseInvoiceLines) + ' ردیف' },
      { k: 'plans', l: 'برنامه تولید', s: t.planLines == null ? '' : fa(t.planLines) + ' ردیف' },
      { k: 'productions', l: 'سند تولید', s: t.productionLines == null ? '' : fa(t.productionLines) + ' ردیف' }
    ];
    var note = '', c = d.compare;
    if (base && !($('#es-cmp').value === 'run' && d.previousRun) && c) {
      var thru = function (iso) { var q = J.jParts(iso); return J.faD(q[2]) + ' ' + J.JM[q[1] - 1]; };
      if (c.isCurrent && !c.baseIsCurrent) note = 'مقایسه‌ی دوره‌ی ناقص (تا ' + thru(c.dataThrough) + ') با دوره‌ی کامل ' + base.label + '.';
      else if (c.baseIsCurrent) note = 'مبنا (' + base.label + ') هنگام محاسبه ناقص بوده (تا ' + thru(c.baseDataThrough) + ')؛ برای Δ دقیق آن را دوباره محاسبه کنید.';
    }
    $('#es-cmp-note').hidden = !note;
    $('#es-cmp-note').textContent = note;
    $('#es-tiles').innerHTML = tiles.map(function (x, i) {
      return '<div class="es-tile" style="--c:' + TILE_COLORS[i % TILE_COLORS.length] + '"><span class="tl">' + esc(x.l) + '</span><span class="tv">' + num(t[x.k]) + '</span>' +
        (x.s ? '<span class="ts">' + x.s + '</span>' : '') + delta(x.k) + '</div>';
    }).join('');
  }

  function facMap(p) { var m = {}; (p.facilities || []).forEach(function (f) { m[f.id] = f.title; }); return m; }
  function facName(m, id) { return id === 0 ? 'نامشخص' : m[id] || ('#' + id); }

  function renderS3(p) {
    var fm = facMap(p);
    $('#es-branches').innerHTML = p.branches && p.branches.length
      ? '<div class="tbl-wrap"><table><thead><tr><th>شعبه</th><th class="n">تعداد مکان/انبار</th><th>مکان‌ها</th></tr></thead><tbody>' +
        p.branches.map(function (b) { return '<tr><td>' + esc(b.title) + '</td><td class="n">' + fa(b.facilities.length) + '</td><td class="es-parts">' + esc(b.facilities.join(' · ')) + '</td></tr>'; }).join('') +
        '</tbody><tfoot><tr><th>جمع ' + fa(p.branches.length) + ' شعبه</th><th class="n">' + fa((p.facilities || []).length) + '</th><th></th></tr></tfoot></table></div>'
      : '<div class="es-none">انبارها از ERP خوانده نشد</div>';

    var cells = p.transferMatrix || [];
    if (!cells.length) $('#es-matrix').innerHTML = none();
    else {
      var froms = [], tos = [], max = 0, at = {};
      cells.forEach(function (c) {
        if (froms.indexOf(c.from) < 0) froms.push(c.from);
        if (tos.indexOf(c.to) < 0) tos.push(c.to);
        max = Math.max(max, c.total); at[c.from + '|' + c.to] = c;
      });
      var tot = function (id, key) { return cells.filter(function (c) { return c[key] === id; }).reduce(function (s, c) { return s + c.total; }, 0); };
      froms.sort(function (a, b) { return tot(b, 'from') - tot(a, 'from'); });
      tos.sort(function (a, b) { return tot(b, 'to') - tot(a, 'to'); });
      $('#es-matrix').innerHTML = '<div class="tbl-wrap"><table class="es-mx"><thead><tr><th>مبدأ ↓ / مقصد ←</th>' +
        tos.map(function (t) { return '<th class="rot">' + esc(facName(fm, t)) + '</th>'; }).join('') + '<th class="n">جمع</th></tr></thead><tbody>' +
        froms.map(function (f) {
          var rowC = 0, rowT = 0;
          return '<tr><th>' + esc(facName(fm, f)) + '</th>' + tos.map(function (t) {
            var c = at[f + '|' + t];
            if (!c) return '<td class="hc mt">·</td>';
            rowC += c.confirmed; rowT += c.total;
            var v = max ? c.total / max : 0;
            return '<td class="hc' + (v > 0.6 ? ' hi' : '') + '" style="--v:' + v.toFixed(3) + '" title="' + esc(facName(fm, f) + ' ← ' + facName(fm, t) + ': ' + c.confirmed + ' تأییدشده از ' + c.total) + '">' +
              fa(c.confirmed) + '<small>/' + fa(c.total) + '</small></td>';
          }).join('') + '<td class="n">' + fa(rowC) + '/' + fa(rowT) + '</td></tr>';
        }).join('') + '</tbody></table></div>';
    }

    var rows = p.warehouseFlows || [];
    var rp = p.receiptPurposes || [], ip = p.issuancePurposes || [];
    if (!rows.length) { $('#es-flows').innerHTML = none(); return; }
    var sum = function (key, code) { return rows.reduce(function (s, r) { return s + (code == null ? r[key + 'Total'] : (r[key][code] || 0)); }, 0); };
    $('#es-flows').innerHTML = '<div class="tbl-wrap"><table><thead><tr><th rowspan="2">انبار</th><th colspan="' + (rp.length + 1) + '">ورودی‌ها (رسید تأییدشده)</th><th colspan="' + (ip.length + 1) + '">خروجی‌ها (حواله تأییدشده)</th></tr><tr>' +
      rp.map(function (x) { return '<th class="n">' + esc(x.title) + '</th>'; }).join('') + '<th class="n">جمع</th>' +
      ip.map(function (x) { return '<th class="n">' + esc(x.title) + '</th>'; }).join('') + '<th class="n">جمع</th></tr></thead><tbody>' +
      rows.map(function (r) {
        return '<tr><td>' + esc(r.title) + '</td>' + rp.map(function (x) { return '<td class="n">' + dot(r.receipts[x.code]) + '</td>'; }).join('') + '<td class="n"><b>' + fa(r.receiptsTotal) + '</b></td>' +
          ip.map(function (x) { return '<td class="n">' + dot(r.issuances[x.code]) + '</td>'; }).join('') + '<td class="n"><b>' + fa(r.issuancesTotal) + '</b></td></tr>';
      }).join('') + '</tbody><tfoot><tr><th>جمع</th>' + rp.map(function (x) { return '<th class="n">' + fa(sum('receipts', x.code)) + '</th>'; }).join('') + '<th class="n">' + fa(sum('receipts')) + '</th>' +
      ip.map(function (x) { return '<th class="n">' + fa(sum('issuances', x.code)) + '</th>'; }).join('') + '<th class="n">' + fa(sum('issuances')) + '</th></tr></tfoot></table></div>' +
      '<p class="hint">«·» یعنی صفر. تعدیل انبار شامل نمی‌شود.</p>';
  }

  function parts(list) {
    return (list || []).map(function (x) { return x.count == null ? esc(x.label) : fa(x.count) + ' ' + esc(x.label); }).join(' · ');
  }
  function renderMaster(p) {
    $('#es-asof').textContent = 'وضعیت لحظه‌ی محاسبه (' + J.isoToJ(p.asOf) + ')، مستقل از دوره.';
    $('#es-master').innerHTML = '<div class="tbl-wrap"><table><thead><tr><th>مورد</th><th class="n">تعداد</th><th>تفکیک</th></tr></thead><tbody>' +
      (p.masterData || []).map(function (m) { return '<tr><td>' + esc(m.title) + '</td><td class="n">' + num(m.count) + '</td><td class="es-parts">' + parts(m.parts) + '</td></tr>'; }).join('') +
      '</tbody></table></div>';
  }
  function renderBom(p) {
    var b = p.bom;
    if (!b) { $('#es-bom').innerHTML = '<div class="es-none">BOM از ERP خوانده نشد</div>'; return; }
    $('#es-bom').innerHTML = '<div class="tbl-wrap"><table><thead><tr><th>نوع BOM</th><th class="n">تعداد</th></tr></thead><tbody>' +
      (b.byType.length ? b.byType.map(function (x) { return '<tr><td>' + esc(x.label) + '</td><td class="n">' + fa(x.count) + '</td></tr>'; }).join('') : '<tr><td colspan="2" class="mt">BOM فعالی نیست</td></tr>') +
      '</tbody><tfoot><tr><th>جمع</th><th class="n">' + fa(b.total) + '</th></tr></tfoot></table></div>' +
      (b.coverage.length ? '<h3>پوشش BOM</h3><div class="tbl-wrap"><table><thead><tr><th>نوع کالا</th><th class="n">دارای BOM</th><th class="n">کل کالا</th><th>پوشش</th></tr></thead><tbody>' +
        b.coverage.map(function (c) {
          var pct = c.total > 0 ? c.withBom / c.total * 100 : null;
          return '<tr><td>' + esc(c.label) + '</td><td class="n">' + fa(c.withBom) + '</td><td class="n">' + fa(c.total) + '</td><td><span class="es-bar"><i><b style="--w:' + (pct || 0).toFixed(1) + '%"></b></i>' +
            (pct == null ? '—' : fa(Math.round(pct)) + '٪') + '</span></td></tr>';
        }).join('') + '</tbody></table></div>' : '');
  }
  function docTable(t, statuses, head) {
    if (!t) return '<div class="es-none">از ERP خوانده نشد</div>';
    if (!t.rows.length) return none();
    statuses = statuses || [];
    return '<div class="tbl-wrap"><table><thead><tr><th>' + esc(head) + '</th><th class="n">کل</th>' + statuses.map(function (s) { return '<th class="n">' + esc(s.title) + '</th>'; }).join('') + '</tr></thead><tbody>' +
      t.rows.map(function (r) {
        return '<tr><td>' + esc(r.title) + '</td><td class="n"><b>' + fa(r.total) + '</b></td>' + statuses.map(function (s) { return '<td class="n">' + fa(r.byStatus[s.code] || 0) + '</td>'; }).join('') + '</tr>';
      }).join('') + '</tbody><tfoot><tr><th>جمع</th><th class="n">' + fa(t.total) + '</th>' +
      statuses.map(function (s) { return '<th class="n">' + fa(t.rows.reduce(function (x, r) { return x + (r.byStatus[s.code] || 0); }, 0)) + '</th>'; }).join('') + '</tr></tfoot></table></div>';
  }
  function stack(list) {
    var tot = (list || []).reduce(function (s, x) { return s + (x.count || 0); }, 0);
    if (!tot) return '';
    return '<div class="es-stack" role="img" aria-label="' + esc(list.map(function (x) { return x.label + ' ' + x.count; }).join('، ')) + '">' +
      list.map(function (x, i) { return '<span style="--w:' + (x.count / tot * 100).toFixed(2) + '%;--c:' + STATUS_COLORS[i % STATUS_COLORS.length] + '"></span>'; }).join('') + '</div>' +
      '<div class="es-legend">' + list.map(function (x, i) { return '<span><i style="--c:' + STATUS_COLORS[i % STATUS_COLORS.length] + '"></i>' + fa(x.count) + ' ' + esc(x.label) + '</span>'; }).join('') + '</div>';
  }
  function renderOther(p) {
    var amt = p.hasAmounts;
    $('#es-other').innerHTML = '<div class="tbl-wrap"><table><thead><tr><th>نوع سند</th><th class="n">تعداد</th><th class="n">ردیف‌ها</th><th>وضعیت‌ها</th><th>تفکیک</th>' +
      (amt ? '<th class="n">جمع مبلغ تأییدشده‌ها (' + esc(S.currency) + ')</th>' : '') + '</tr></thead><tbody>' +
      (p.otherDocs || []).map(function (d) {
        var extra = parts(d.extra);
        if (d.suppliers != null && d.count) extra = (extra ? extra + ' · ' : '') + fa(d.suppliers) + ' تأمین‌کننده';
        return '<tr><td>' + esc(d.title) + '</td><td class="n"><b>' + num(d.count) + '</b></td><td class="n">' + num(d.lines) + '</td><td>' +
          (d.count == null ? '<span class="mt">از ERP خوانده نشد</span>' : d.count === 0 ? '<span class="mt">سندی نیست</span>' : stack(d.statuses)) + '</td><td class="es-parts">' + extra + '</td>' +
          (amt ? '<td class="n">' + (d.confirmedAmount == null ? '<span class="mt">—</span>' : money(d.confirmedAmount)) + '</td>' : '') + '</tr>';
      }).join('') + '</tbody></table></div>';
  }
  function renderStock(p) {
    $('#es-stock-asof').textContent = 'موجودی لحظه‌ی محاسبه (' + J.isoToJ(p.asOf) + ')، مستقل از دوره.';
    var rows = p.stock;
    if (!rows) { $('#es-stock').innerHTML = '<div class="es-none">موجودی از ERP خوانده نشد</div>'; return; }
    if (!rows.length) { $('#es-stock').innerHTML = '<div class="es-none">ردیف موجودی‌ای نیست</div>'; return; }
    var max = Math.max.apply(null, rows.map(function (r) { return r.positiveItems; }).concat([1]));
    var sum = function (k) { return rows.reduce(function (s, r) { return s + r[k]; }, 0); };
    $('#es-stock').innerHTML = '<div class="tbl-wrap"><table><thead><tr><th>انبار</th><th>کالا (PFA) دارای موجودی</th><th class="n">ردیف موجودی</th><th class="n">ردیف با موجودی منفی</th></tr></thead><tbody>' +
      rows.map(function (r) {
        return '<tr><td>' + esc(r.title) + '</td><td><span class="es-bar"><i><b style="--w:' + (r.positiveItems / max * 100).toFixed(1) + '%"></b></i>' + fa(r.positiveItems) + '</span></td><td class="n">' + fa(r.rows) + '</td><td class="n">' + dot(r.negativeRows) + '</td></tr>';
      }).join('') + '</tbody><tfoot><tr><th>جمع</th><th>' + fa(sum('positiveItems')) + '</th><th class="n">' + fa(sum('rows')) + '</th><th class="n">' + fa(sum('negativeRows')) + '</th></tr></tfoot></table></div>';
  }

  /* ---------- فاز ۲: بخش‌های ۱، ۷ و ۱۴ ---------- */
  // گزارش‌های فاز ۱ (version < 2) این بخش‌ها را ندارند
  var RECOMPUTE = '<div class="es-none">این گزارش پیش از اضافه شدن این بخش محاسبه شده است؛ برای این بخش‌ها دوباره محاسبه کنید.</div>';
  var NOT_DONE = '<div class="es-none">این بخش محاسبه نشد (هشدارهای بالای گزارش را ببینید).</div>';
  var EST = '<span class="es-est" title="پیوند بدون شناسه‌ی ERP؛ با قاعده‌ی هم‌روز، هم‌انبار و هم‌کالا">تخمینی</span>';
  function isV2(p) { return (p.version || 0) >= 2; }
  /** متن سرور: شمارش‌ها و درصدها با ارقام فارسی؛ شناسه‌ها (شماره‌ی سند، کد کالا، #id) که سرور بین \u2068…\u2069 گذاشته لاتین و ltr می‌مانند */
  function faTxt(s) {
    return String(s == null ? '' : s).split(/\u2068([^\u2069]*)\u2069/).map(function (part, i) {
      return i % 2 ? '<bdi dir="ltr">' + esc(part) + '</bdi>' : esc(part.replace(/[0-9]/g, function (c) { return '۰۱۲۳۴۵۶۷۸۹'[+c]; }));
    }).join('');
  }
  function gapPct(gap, total) {
    if (!total) return '';
    var x = gap * 100 / total;
    return x > 0 && x < 1 ? 'کمتر از ۱٪' : fa(Math.round(x)) + '٪';
  }
  function jDay(iso) { var q = J.jParts(iso); return J.faD(('0' + q[1]).slice(-2)) + '/' + J.faD(('0' + q[2]).slice(-2)); }
  function isFriday(iso) { return new Date(iso + 'T00:00:00Z').getUTCDay() === 5; }

  function linkRows(rows) {
    return '<div class="es-links">' + rows.map(function (r) {
      var ok = r.linked != null && r.total != null;
      var pc = ok && r.total > 0 ? r.linked * 100 / r.total : null, gap = ok ? r.total - r.linked : null;
      var sum = !ok ? '<span class="mt">محاسبه نشد</span>'
        : fa(r.linked) + ' از ' + fa(r.total) + (pc == null ? '' : ' (' + fa(Math.round(pc)) + '٪ وصل)') + ' · ' +
          (gap ? '<b class="es-gp">گپ ' + gapPct(gap, r.total) + ' (' + fa(gap) + ' مورد)</b>' : r.total ? '<span class="es-ok">بدون گپ</span>' : '<span class="mt">سندی نیست</span>');
      return '<div class="es-lr"><div class="es-lh"><b>' + esc(r.title) + '</b>' + (r.estimated ? ' ' + EST : '') +
        '<span class="es-lq">' + esc(r.caption) + '</span>' + (r.note ? '<span class="es-ln">' + faTxt(r.note) + '</span>' : '') + '</div>' +
        '<div class="es-lb"><span class="es-lbar' + (ok && r.total > 0 ? ' has' : '') + '" role="img" aria-label="' + esc(ok ? r.linked + ' از ' + r.total + ' وصل' : 'محاسبه نشد') + '"><i style="--w:' + (pc || 0).toFixed(1) + '%"></i></span>' +
        '<span class="es-lv">' + sum + '</span></div></div>';
    }).join('') + '</div>';
  }
  function renderLinks(p) {
    var box = $('#es-links');
    if (!isV2(p)) { box.innerHTML = RECOMPUTE; return; }
    var L = p.links;
    if (!L) { box.innerHTML = NOT_DONE; return; }
    box.innerHTML = '<div class="es-gtiles">' + L.tiles.map(function (t) {
      var g = t.gap == null || !t.total ? null : t.gap * 100 / t.total;
      var lv = t.gap == null ? '' : g == null || t.gap === 0 ? 'ok' : g >= 50 ? 'bad' : g >= 10 ? 'warn' : 'info';
      return '<div class="es-gt ' + lv + '"><span class="tv">' + (t.gap == null ? '—' : g == null ? fa(0) + '٪' : gapPct(t.gap, t.total)) + '</span>' +
        '<span class="tl">' + esc(t.label) + (t.estimated ? ' ' + EST : '') + '</span>' +
        '<span class="ts">' + (t.gap == null ? 'محاسبه نشد' : fa(t.gap) + ' از ' + fa(t.total || 0)) + '</span></div>';
    }).join('') + '</div>' +
      '<h3>الف) پیوند تعداد اسناد (فقط اسناد تأییدشده)</h3>' + linkRows(L.docs) +
      '<h3>ب) تطبیق مقدار و ردیف کالا بین اسناد وصل‌شده</h3>' + linkRows(L.lines) +
      '<p class="hint">«گپ» یعنی سند یا ردیفی که انتظار می‌رفت به سند بعدی وصل باشد ولی نیست. حواله‌ی انتقال بدون رسید که بیش از ' + fa(p.lateTransferDays == null ? 2 : p.lateTransferDays) +
      ' روز در راه است «دیرکرد» شمرده می‌شود (تنظیمات و اتصال). پیوند «حواله انتقال ← رسید» رسیدهای ثبت‌شده بعد از دوره را هم می‌بیند.</p>';
  }

  var GROUPS = [['start', 'الف) از ابتدای بازه فعال بوده‌اند'], ['late', 'ب) دیرتر شروع شده‌اند'], ['none', 'ج) هنوز هیچ داده‌ای ندارند'], ['event', 'د) رویدادی (گپ ندارند)']];
  var CATS = ['خرید', 'انبار', 'تولید', 'توزیع', 'فروش', 'تأمین'];
  function renderGaps(p) {
    var box = $('#es-gaps');
    $('#es-gap-n').textContent = '';
    if (!isV2(p)) { box.innerHTML = RECOMPUTE; return; }
    var G = p.processGaps;
    if (!G) { box.innerHTML = NOT_DONE; return; }
    var n = G.days.length;
    $('#es-gap-n').textContent = n ? '(' + J.isoToJ(G.days[0]) + ' تا ' + J.isoToJ(G.days[n - 1]) + '، ' + fa(n) + ' روز)' : '';
    var pc = function (v) { return v == null ? '<span class="mt">—</span>' : fa(v) + '٪'; };
    var html = '<div class="es-kpis">' + G.kpis.map(function (k) {
      return '<div class="es-kpi"><b>' + fa(k.value) + (k.of != null ? '<small> از ' + fa(k.of) + '</small>' : '') + '</b><span>' + esc(k.label) + '</span></div>';
    }).join('') + '</div>';
    html += '<div class="tbl-wrap"><table class="es-gt-tbl"><thead><tr><th>فرایند</th><th class="n">اولین داده</th><th class="n">روز بدون داده قبل از شروع</th><th class="n">روز دارای داده</th><th class="n">پوشش از ابتدای بازه (از ' + fa(n) + ' روز)</th><th class="n">پوشش از اولین داده</th></tr></thead><tbody>' +
      GROUPS.map(function (g) {
        var rows = G.rows.filter(function (r) { return r.group === g[0]; }).sort(function (a, b) { return (a.emptyBefore || 0) - (b.emptyBefore || 0); });
        if (!rows.length) return '';
        return '<tr class="es-grp es-grp-' + g[0] + '"><th colspan="6">' + esc(g[1]) + ' <small>(' + fa(rows.length) + ')</small></th></tr>' + rows.map(function (r) {
          return '<tr><td>' + esc(r.title) + ' <small class="muted">' + esc(r.category) + '</small></td><td class="n">' + (r.firstDate ? jDay(r.firstDate) : '<span class="mt">—</span>') + '</td>' +
            '<td class="n">' + (r.event ? '<span class="mt">—</span>' : fa(r.emptyBefore)) + '</td><td class="n">' + fa(r.daysWithData) + '</td>' +
            '<td class="n">' + (r.event ? '<span class="mt">—</span>' : pc(r.coverageFromStart)) + '</td><td class="n">' + (r.event ? '<span class="mt">—</span>' : pc(r.coverageFromFirst)) + '</td></tr>';
        }).join('');
      }).join('') + '</tbody></table></div>';

    // نمودار روزانه‌ی حواله و رسید انتقال؛ «!» = حواله صادر شده ولی هیچ رسیدی ثبت نشده
    html += '<h3>حواله و رسید انتقال روزانه <small class="muted">! = حواله صادر شده ولی هیچ رسیدی ثبت نشده</small></h3><div class="chart" id="es-tchart"></div>' +
      '<div class="es-legend"><span><i style="--c:var(--chart-1)"></i>حواله‌ی انتقال صادرشده</span><span><i style="--c:var(--chart-2)"></i>رسید انتقال ثبت‌شده</span><span><i style="--c:var(--danger-chart,#FF4A55)"></i>!</span></div>';

    // نقشه‌ی حرارتی روزانه به تفکیک دسته؛ جمعه‌ها مشخص
    var max = 1;
    G.rows.forEach(function (r) { r.counts.forEach(function (c) { if (c > max) max = c; }); });
    html += '<h3>تعداد سند هر روز</h3><div class="tbl-wrap es-heat-wrap"><table class="es-heat"><thead><tr><th>فرایند</th>' +
      G.days.map(function (d) { return '<th class="' + (isFriday(d) ? 'fri' : '') + '" title="' + esc(J.isoToJ(d) + (isFriday(d) ? ' (جمعه)' : '')) + '">' + jDay(d).slice(-2) + '</th>'; }).join('') + '<th class="n">گپ</th></tr></thead><tbody>' +
      CATS.map(function (c) {
        var rows = G.rows.filter(function (r) { return r.category === c; });
        if (!rows.length) return '';
        return '<tr class="es-grp"><th colspan="' + (n + 2) + '">' + esc(c) + '</th></tr>' + rows.map(function (r) {
          return '<tr><th>' + esc(r.title) + (r.event ? ' <small class="muted">رویدادی</small>' : '') + '</th>' + r.counts.map(function (v, i) {
            return '<td class="hc' + (isFriday(G.days[i]) ? ' fri' : '') + (v ? '' : ' z') + '" style="--v:' + (v / max).toFixed(3) + '">' + (v ? fa(v) : '') + '</td>';
          }).join('') + '<td class="n">' + (r.event ? '<span class="mt">—</span>' : r.emptyBefore ? fa(r.emptyBefore) : '') + '</td></tr>';
        }).join('');
      }).join('') + '</tbody></table></div><p class="hint">جمعه‌ها: شماره‌ی روز در سرستون قرمز است و خانه‌هایشان خط قرمز بالایی دارند. ' + (p.isCurrent ? 'داده‌ی امروز ناقص است.' : '') + '</p>';
    box.innerHTML = html;

    var host = $('#es-tchart');
    if (host && n) {
      var flags = [];
      for (var i = 0; i < n; i++) if (G.transferIssued[i] > 0 && !G.transferReceived[i]) flags.push({ index: i, value: G.transferIssued[i], label: '!', dash: false });
      UI.comboChart(host, {
        labels: G.days.map(jDay), height: 240,
        bars: [
          { name: 'حواله‌ی انتقال صادرشده', color: 'var(--chart-1)', values: G.transferIssued },
          { name: 'رسید انتقال ثبت‌شده', color: 'var(--chart-2)', values: G.transferReceived }
        ],
        refLines: flags,
        tip: function (i) {
          return esc(J.isoToJ(G.days[i]) + (isFriday(G.days[i]) ? ' (جمعه)' : '') + ': ' + G.transferIssued[i] + ' حواله، ' + G.transferReceived[i] + ' رسید' +
            (G.transferIssued[i] > 0 && !G.transferReceived[i] ? ' — حواله بدون هیچ رسید' : '')).replace(/[0-9]/g, function (c) { return '۰۱۲۳۴۵۶۷۸۹'[+c]; });
        },
        ariaPoint: function (i) { return J.isoToJ(G.days[i]) + ': ' + G.transferIssued[i] + ' حواله، ' + G.transferReceived[i] + ' رسید'; },
        ariaLabel: 'حواله‌ی انتقال صادرشده و رسید انتقال ثبت‌شده‌ی هر روز'
      });
    }
  }

  function renderNotes(p) {
    var box = $('#es-notes');
    if (!isV2(p)) { box.innerHTML = RECOMPUTE; return; }
    var N = p.reviewNotes;
    if (!N) { box.innerHTML = NOT_DONE; return; }
    box.innerHTML = '<div class="es-notes">' + N.notes.map(function (x) {
      return '<div class="es-note ' + esc(x.level) + '"><span class="tv">' + (x.value == null ? '—' : fa(x.value) + (x.of != null ? '<small> از ' + fa(x.of) + '</small>' : '')) + '</span>' +
        '<span class="tl">' + esc(x.caption) + '</span>' +
        (x.value == null && !x.details.length ? '<span class="ts mt">محاسبه نشد</span>' : '') +
        (x.details.length ? '<ul>' + x.details.map(function (d) { return '<li>' + faTxt(d) + '</li>'; }).join('') + '</ul>' : '') + '</div>';
    }).join('') + '</div><p class="hint">داده‌ها هنگام محاسبه‌ی گزارش از ERP خوانده شده و ممکن است بعداً تغییر کنند. قاعده‌ها خودکارند.</p>';
  }

  /* ---------- فاز ۳: بخش‌های ۲، ۴، ۵ و ۶ ---------- */
  // گزارش‌های قبلی (version < 3) این بخش‌ها را ندارند
  function isV3(p) { return (p.version || 0) >= 3; }
  var STATE = { done: ['کامل', 'ok'], partial: ['نیمه‌کاره', 'warn'], none: ['شروع نشده', 'bad'], unknown: ['از ERP قابل خواندن نیست', 'info'] };
  function chip(state) { var s = STATE[state] || STATE.none; return '<span class="es-chip ' + s[1] + '">' + esc(s[0]) + '</span>'; }
  function flowNote(p) { return p.flowsDefault ? '<p class="es-defnote">تعریف فلوها پیش‌فرض است (در «تنظیمات و اتصال» تنظیم نشده).</p>' : ''; }
  /** عنوان کوتاه انبار برای خانه‌های ماتریس (بدون «انبار» و «شعبه») */
  function facShort(fm, id) { return String(facName(fm, id)).replace(/^انبار\s+/, '').replace(/^شعبه\s+/, '').replace(/^تولید غذای\s+/, ''); }
  /** تاریخ ردیف ماتریس؛ d == null = برنامه‌ی بدون تاریخ */
  function rowIso(p, r) { return r.d == null ? null : addDays(p.from, r.d); }
  function rowDate(p, r) { var iso = rowIso(p, r); return iso ? J.isoToJ(iso) : '—'; }
  var EST_MOVE = 'تخمینی؛ یک حواله ممکن است برای چند برنامه شمرده شود';
  function addDays(iso, n) { var d = new Date(iso + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() + (n || 0)); return d.toISOString().slice(0, 10); }
  function partsTxt(list) {
    return (list || []).map(function (x) { return x.count == null ? faTxt(x.label) : fa(x.count) + ' ' + faTxt(x.label); }).join(' · ');
  }

  /* ---------- بخش ۲: نمودار SVG در سه نوار راست‌به‌چپ ---------- */
  var BANDS = [['buy', '۱) خرید و صورتحساب'], ['plan', '۲) برنامه‌ریزی و تولید'], ['dist', '۳) توزیع به شعب و مصارف']];
  function svgTxt(s) { return esc(String(s == null ? '' : s).replace(/[⁨⁩]/g, '').replace(/[0-9]/g, function (c) { return '۰۱۲۳۴۵۶۷۸۹'[+c]; })); }
  function clip(s, n) { s = String(s || ''); return s.length > n ? s.slice(0, n - 1) + '…' : s; }
  function renderDiagram(p) {
    var box = $('#es-diagram');
    if (!isV3(p)) { box.innerHTML = RECOMPUTE; return; }
    var D = p.flowDiagram;
    if (!D) { box.innerHTML = NOT_DONE; return; }
    var W = 1000, NW = 172, NH = 92, GAP = 22, RH = 118, HEAD = 30, PAD = 14;
    var y = 0, pos = {}, bandsSvg = '';
    BANDS.forEach(function (b) {
      var nodes = D.nodes.filter(function (n) { return n.band === b[0]; });
      if (!nodes.length) return;
      var rows = Math.max.apply(null, nodes.map(function (n) { return n.row; })) + 1;
      var h = HEAD + rows * RH;
      bandsSvg += '<rect class="es-dg-band" x="4" y="' + (y + 4) + '" width="' + (W - 8) + '" height="' + (h - 8) + '" rx="12"/>' +
        '<text class="es-dg-bt" x="' + (W - 22) + '" y="' + (y + 24) + '" text-anchor="start">' + esc(b[1]) + '</text>';
      nodes.forEach(function (n) {
        var x = W - PAD - 10 - n.col * (NW + GAP) - NW, ny = y + HEAD + n.row * RH + 6;
        pos[n.key] = { x: x, y: ny, n: n };
      });
      y += h;
    });
    var H = y;
    var edges = D.edges.map(function (e) {
      var a = pos[e.from], c = pos[e.to];
      if (!a || !c) return '';
      var x1, y1, x2, y2;
      if (a.y === c.y) { // هم‌ردیف: از لبه‌ی چپ مبدأ به لبه‌ی راست مقصد (راست‌به‌چپ)
        if (a.x > c.x) { x1 = a.x; x2 = c.x + NW; } else { x1 = a.x + NW; x2 = c.x; }
        y1 = y2 = a.y + NH / 2;
      } else {
        x1 = a.x + NW / 2; x2 = c.x + NW / 2;
        if (a.y < c.y) { y1 = a.y + NH; y2 = c.y; } else { y1 = a.y; y2 = c.y + NH; }
      }
      var mx = (x1 + x2) / 2, my = (y1 + y2) / 2;
      var label = e.label || (e.count != null ? fa(e.count) : '');
      return '<line class="es-dg-e' + (e.logical ? ' lg' : '') + '" x1="' + x1 + '" y1="' + y1 + '" x2="' + x2 + '" y2="' + y2 + '" marker-end="url(#es-dg-arr)"/>' +
        (label ? '<text class="es-dg-el" x="' + mx + '" y="' + (my - 6) + '" text-anchor="middle">' + svgTxt(clip(label, 30)) + '</text>' : '');
    }).join('');
    var nodes = Object.keys(pos).map(function (k) {
      var q = pos[k], n = q.n, cx = q.x + NW - 10;
      var parts = (n.parts || []).map(function (x) { return x.count == null ? x.label : x.count + ' ' + x.label; });
      var sub = n.sub ? [n.sub].concat(parts) : parts;
      var line1 = clip(sub.slice(0, 2).join(' · '), 34), line2 = clip(sub.slice(2).join(' · '), 34);
      var amt = p.hasAmounts && n.amount != null ? money(n.amount) + ' ' + S.currency : '';
      var tip = n.title + (n.count != null ? ': ' + n.count : '') + (sub.length ? ' — ' + sub.join(' · ') : '') + (amt ? ' — ' + amt : '');
      return '<g class="es-dg-n"><title>' + svgTxt(tip) + '</title><rect x="' + q.x + '" y="' + q.y + '" width="' + NW + '" height="' + NH + '" rx="10"/>' +
        '<text class="es-dg-nt" x="' + cx + '" y="' + (q.y + 20) + '">' + svgTxt(clip(n.title, 26)) + '</text>' +
        '<text class="es-dg-nv" x="' + cx + '" y="' + (q.y + 45) + '">' + (n.count == null ? '—' : svgTxt(n.count.toLocaleString('en-US'))) + '</text>' +
        (amt ? '<text class="es-dg-ns" x="' + cx + '" y="' + (q.y + 62) + '">' + svgTxt(clip(amt, 30)) + '</text>' : '<text class="es-dg-ns" x="' + cx + '" y="' + (q.y + 62) + '">' + svgTxt(line1) + '</text>') +
        '<text class="es-dg-ns" x="' + cx + '" y="' + (q.y + 78) + '">' + svgTxt(amt ? line1 : line2) + '</text></g>';
    }).join('');
    box.innerHTML = '<div class="es-dg-wrap"><svg class="es-dg" viewBox="0 0 ' + W + ' ' + H + '" role="img" aria-label="' + esc('فلو تراکنش‌های به‌هم‌پیوسته: ' + D.nodes.map(function (n) { return n.title + ' ' + (n.count == null ? '—' : n.count); }).join('، ')) + '">' +
      '<defs><marker id="es-dg-arr" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" class="es-dg-ah"/></marker></defs>' +
      bandsSvg + edges + nodes + '</svg></div>' +
      '<div class="es-legend"><span><i class="es-dg-lsolid"></i>پیوند ثبت‌شده در ERP (شناسه)</span><span><i class="es-dg-ldash"></i>ارتباط منطقی / مصرف داده</span>' +
      (p.hasAmounts ? '' : '<span>مبالغ برای این نقش نمایش داده نمی‌شود</span>') + '</div>';
  }

  /* ---------- بخش ۴: خطوط، ماتریس برنامه‌ها، نمودارها و نمونه‌ی یک برنامه ---------- */
  var PF = { id: null };
  function renderPlanFlow(p) {
    var box = $('#es-planflow');
    if (!isV3(p)) { box.innerHTML = RECOMPUTE; return; }
    var F = p.planFlow;
    if (!F) { box.innerHTML = NOT_DONE; return; }
    var fm = facMap(p), flowTitle = {};
    ((p.flowConfig && p.flowConfig.flows) || []).forEach(function (f) { flowTitle[f.key] = f.title; });
    var sum = function (k) { return F.lines.reduce(function (s, l) { return s + l[k]; }, 0); };
    var html = flowNote(p) + '<h3>به تفکیک خط تولید</h3><div class="tbl-wrap"><table><thead><tr><th>خط تولید</th><th class="n">برنامه</th><th class="n">محصول برنامه</th><th class="n">برنامه با سند تولید تأییدشده</th><th class="n">زنجیره کامل (مصرف + تولید)</th><th>انبار رسید محصول</th></tr></thead><tbody>' +
      F.lines.map(function (l) {
        return '<tr><td>' + esc(l.title) + (l.code != null ? ' <small class="muted"><bdi dir="ltr">' + esc(String(l.code)) + '</bdi></small>' : '') +
          (l.flow && flowTitle[l.flow] ? ' <span class="es-tag">' + esc(flowTitle[l.flow]) + '</span>' : '') + (l.test ? ' <span class="es-tag t">آزمایشی</span>' : '') + '</td>' +
          '<td class="n">' + fa(l.plans) + '</td><td class="n">' + fa(l.products) + '</td><td class="n">' + fa(l.withProduction) + '</td><td class="n">' + fa(l.fullChain) + '</td>' +
          '<td class="es-parts">' + (l.receiptWarehouses.length ? partsTxt(l.receiptWarehouses) : '<span class="mt">—</span>') + '</td></tr>';
      }).join('') + '</tbody><tfoot><tr><th>جمع</th><th class="n">' + fa(sum('plans')) + '</th><th class="n">' + fa(sum('products')) + '</th><th class="n">' + fa(sum('withProduction')) + '</th><th class="n">' + fa(sum('fullChain')) + '</th><th></th></tr></tfoot></table></div>';

    // ماتریس
    var dests = F.destinations || [];
    var st = {}; (F.planStatuses || []).forEach(function (x) { st[x.code] = x.title; });
    html += '<h3>ماتریس برنامه‌ها به ترتیب تاریخ <small class="muted">روی هر ردیف بزنید تا زنجیره‌اش در «نمونه‌ی یک برنامه» بیاید</small></h3>' +
      (F.totalPlans > F.rows.length ? '<p class="es-defnote">ماتریس فقط ' + fa(F.rows.length) + ' برنامه‌ی اول (به ترتیب تاریخ) از ' + fa(F.totalPlans) + ' برنامه را نشان می‌دهد؛ نمودارها و جدول خطوط همه‌ی برنامه‌ها را می‌شمارند.</p>' : '') +
      '<div class="es-legend"><span><i style="--c:var(--ok-chart)"></i>ثبت‌شده و تأییدشده</span><span><i style="--c:var(--warn-chart)"></i>هست ولی تأییدنشده، تعداد کالا با برنامه فرق دارد یا انبار مغایر فلو</span><span><i style="--c:var(--danger-chart)"></i>ثبت نشده</span><span><i style="--c:var(--chart-1)"></i>تعداد کالای رسید که همان روز یا فردا به آن انبار منتقل شد (' + EST + ' ' + esc(EST_MOVE) + ')</span></div>' +
      '<div class="es-pm-wrap"><table class="es-pm"><thead><tr><th>شناسه</th><th>تاریخ</th><th>وعده</th><th>خط تولید</th><th class="n">محصول</th><th>وضعیت</th><th>حواله مصرف</th><th>سند تولید</th><th>رسید تولید</th>' +
      dests.map(function (d) { return '<th class="rot" title="' + esc(d.title + ' — ' + EST_MOVE) + '">' + esc(facShort(fm, d.id)) + '</th>'; }).join('') + '</tr></thead><tbody>' +
      F.rows.map(function (r) {
        var iso = rowIso(p, r), line = F.lines[r.l] || {}, meal = r.m >= 0 ? F.meals[r.m] || '' : '';
        var n = r.n || 0, c = r.c || 0, cx = r.cx || 0, pr = r.p || 0, pn = r.pn || 0, rs = r.rs || 0;
        var cons = c ? '<td class="ok">' + fa(c) + '·' + esc(facShort(fm, r.cf || 0)) + '</td>' : cx ? '<td class="warn">تأییدنشده</td>' : '<td class="bad">—</td>';
        var prod = pr === 2 ? '<td class="' + (pn === n ? 'ok' : 'warn') + '" title="' + esc(pn === n ? '' : 'تعداد کالای تولیدشده با برنامه فرق دارد') + '">' + fa(pn) + ' کالا</td>' : pr === 1 ? '<td class="warn">تأییدنشده</td>' : '<td class="bad">—</td>';
        var rec = rs === 2 ? '<td class="' + (r.rw ? 'warn' : 'ok') + '"' + (r.rw ? ' title="رسید در انباری غیر از انبار فلوی این خط"' : '') + '>' + esc(facShort(fm, r.r || 0)) + '</td>' : rs === 1 ? '<td class="warn">تأییدنشده</td>' : '<td class="bad">—</td>';
        var t = r.t || [], max = Math.max.apply(null, [1].concat(t));
        return '<tr data-plan="' + r.i + '"' + (r.i === PF.id ? ' class="sel"' : '') + '><td><bdi dir="ltr">' + esc(String(r.i)) + '</bdi></td><td class="' + (iso && isFriday(iso) ? 'fri' : '') + '">' + (iso ? jDay(iso) : '<span class="mt">—</span>') + '</td>' +
          '<td title="' + esc(meal) + '">' + esc(meal.slice(0, 1)) + '</td><td>' + esc(line.title || '') + '</td><td class="n">' + fa(n) + '</td><td>' + esc(st[r.s || 0] || '') + '</td>' + cons + prod + rec +
          dests.map(function (d, i) { var v = t[i] || 0; return v ? '<td class="hc" style="--v:' + (v / max).toFixed(3) + '">' + fa(v) + '</td>' : '<td class="hc z"></td>'; }).join('') + '</tr>';
      }).join('') + '</tbody></table></div><p class="hint es-print-only">ماتریس در چاپ به عرض صفحه‌ی افقی کوچک شده است؛ نسخه‌ی کامل در اکسل («فلو برنامه تولید»).</p>' +
      '<p class="hint">«کامل» یعنی حواله‌ی مصرف و سند تولید هر دو تأییدشده باشند. پیوند رسید تولید و حواله‌ی انتقال شناسه ندارد و با انبار، تاریخ (همان روز یا فردا) و کالای مشترک تشخیص داده شده است؛ عددهای ستون‌های مقصد ' + esc(EST_MOVE) + '.</p>';

    // نمودارها و کاشی‌ها
    var total = function (l) { return l.reduce(function (s, x) { return s + (x.count || 0); }, 0); };
    html += '<div class="es-grid es-pf-bars"><div><h3>نتیجه‌ی ' + fa(F.totalPlans) + ' برنامه‌ی تولید</h3>' + stack(F.chain) + '</div>' +
      '<div><h3>انبار رسید محصول <small class="muted">(' + fa(total(F.receiptWarehouses)) + ' برنامه با سند تولید تأییدشده)</small></h3>' + (stack(F.receiptWarehouses) || none()) + '</div>' +
      '<div><h3>مقدار تولید در برابر برنامه <small class="muted">(' + fa(total(F.quantity)) + ' ردیف کالای برنامه)</small></h3>' + (stack(F.quantity) || none()) + '</div></div>' +
      '<div class="es-notes es-pf-tiles">' + F.tiles.map(noteCard).join('') + '</div>';

    // نمونه‌ی یک برنامه
    html += '<h3>نمونه‌ی یک برنامه</h3><div class="row es-pf-pick"><div class="field" style="flex:1;max-width:520px"><label for="es-pf-sel">برنامه</label><select id="es-pf-sel">' +
      F.rows.map(function (r) {
        var line = F.lines[r.l] || {};
        return '<option value="' + r.i + '">' + esc(r.i + ' · ' + rowDate(p, r) + ' · ' + (line.title || '') + (r.m >= 0 && F.meals[r.m] ? ' · ' + F.meals[r.m] : '')) + '</option>';
      }).join('') + '</select></div></div><div id="es-pf-sample"></div>';
    box.innerHTML = html;
    var known = F.rows.some(function (r) { return r.i === PF.id; });
    if (!known) PF.id = F.samplePlanId != null && F.rows.some(function (r) { return r.i === F.samplePlanId; }) ? F.samplePlanId : (F.rows.length ? F.rows[F.rows.length - 1].i : null);
    if (PF.id != null) $('#es-pf-sel').value = String(PF.id);
    renderSample(p);
  }
  function noteCard(x) {
    return '<div class="es-note ' + esc(x.level) + '"><span class="tv">' + (x.value == null ? '—' : fa(x.value) + (x.of != null ? '<small> از ' + fa(x.of) + '</small>' : '')) + '</span>' +
      '<span class="tl">' + esc(x.caption) + '</span>' +
      (x.details && x.details.length ? '<ul>' + x.details.map(function (d) { return '<li>' + faTxt(d) + '</li>'; }).join('') + '</ul>' : '') + '</div>';
  }
  function selectPlan(id) {
    PF.id = id;
    var p = S.data && S.data.payload;
    if (!p) return;
    [].forEach.call(document.querySelectorAll('#es-planflow tr[data-plan]'), function (tr) { tr.classList.toggle('sel', Number(tr.dataset.plan) === id); });
    var sel = $('#es-pf-sel'); if (sel) sel.value = String(id);
    renderSample(p);
  }
  function renderSample(p) {
    var host = $('#es-pf-sample'), F = p.planFlow;
    if (!host) return;
    var r = F.rows.filter(function (x) { return x.i === PF.id; })[0];
    if (!r) { host.innerHTML = none(); return; }
    var fm = facMap(p), line = F.lines[r.l] || {}, st = {};
    (F.planStatuses || []).forEach(function (x) { st[x.code] = x.title; });
    var meal = r.m >= 0 ? F.meals[r.m] : '';
    function card(no, title, cls, body) { return '<div class="es-pc ' + cls + '"><span class="es-pc-no">' + fa(no) + '</span><b>' + esc(title) + '</b>' + body + '</div>'; }
    function li(s) { return '<span>' + s + '</span>'; }
    var c = r.c || 0, pr = r.p || 0, rs = r.rs || 0;
    var t = r.t || [], dests = (F.destinations || []).map(function (d, i) { return { d: d, v: t[i] || 0 }; }).filter(function (x) { return x.v > 0; });
    host.innerHTML = '<p class="es-pc-head">' + esc((line.title || '') + '، ' + rowDate(p, r) + (meal ? '، ' + meal : '')) + ' (شناسه <bdi dir="ltr">' + esc(String(r.i)) + '</bdi>)</p><div class="es-pc-row">' +
      card(1, 'برنامه تولید', 'ok', li(fa(r.n || 0) + ' محصول') + li('خط: ' + esc(line.title || '—')) + li('وضعیت: ' + esc(st[r.s || 0] || '—'))) +
      card(2, 'حواله مصرف مواد', c ? 'ok' : r.cx ? 'warn' : 'bad',
        c ? li(fa(c) + ' حواله تأییدشده') + li(fa(r.cm || 0) + ' ماده، ' + fa(r.cl || 0) + ' ردیف') + li('خروج از: ' + esc(facName(fm, r.cf || 0))) : li(r.cx ? fa(r.cx) + ' حواله‌ی تأییدنشده' : 'ثبت نشده')) +
      card(3, 'سند تولید', pr === 2 ? ((r.pn || 0) === (r.n || 0) ? 'ok' : 'warn') : pr === 1 ? 'warn' : 'bad',
        pr ? (r.pr ? li('<bdi dir="ltr">' + esc(r.pr) + '</bdi>') : '') + li(pr === 2 ? fa(r.pn || 0) + ' محصول تولیدشده' : 'تأییدنشده') : li('ثبت نشده')) +
      card(4, 'رسید تولید', rs === 2 ? (r.rw ? 'warn' : 'ok') : rs === 1 ? 'warn' : 'bad',
        rs ? (r.rr ? li('<bdi dir="ltr">' + esc(r.rr) + '</bdi>') : '') + li(rs === 2 ? fa(r.rn || 0) + ' کالا' : 'تأییدنشده') + li('ورود به: ' + esc(facName(fm, r.r || 0))) + (r.rw ? li('مغایر با انبار فلوی این خط') : '') : li('ثبت نشده')) +
      '</div>' + (rs === 2 ? '<h3>انتقال از ' + esc(facName(fm, r.r || 0)) + ' <small class="muted">(همان روز یا فردا؛ عدد = تعداد کالای مشترک با رسید)</small> ' + EST + '</h3><p class="hint">' + esc(EST_MOVE) + '.</p>' +
        (dests.length ? '<div class="es-pc-dest">' + dests.map(function (x) { return '<span class="es-pc-d ' + (x.d.kind === 'branch' ? 'br' : '') + '"><b>' + esc(x.d.title) + '</b>' + fa(x.v) + ' کالا</span>'; }).join('') + '</div>'
          : '<div class="es-none">انتقالی از انبار رسید در همان روز یا فردا با کالای مشترک پیدا نشد</div>') : '');
  }

  /* ---------- بخش ۵ و ۶: کارت مراحل ---------- */
  function stepsHtml(steps) {
    return '<div class="es-steps' + (steps.length === 3 ? ' n3' : '') + '">' + steps.map(function (s, i) {
      return (i ? '<span class="es-step-arr" aria-hidden="true">←</span>' : '') + '<div class="es-step ' + esc(s.state) + '"><div class="es-step-h"><span class="es-step-no">' + fa(s.no) + '</span><b>' + faTxt(s.title) + '</b>' + chip(s.state) + '</div>' +
        '<span class="tv">' + (s.value == null ? '—' : fa(s.value) + (s.of != null ? '<small> از ' + fa(s.of) + '</small>' : '')) + '</span><span class="tl">' + faTxt(s.caption) + '</span>' +
        (s.metrics && s.metrics.length ? '<ul>' + s.metrics.map(function (m) { return '<li>' + faTxt(m) + '</li>'; }).join('') + '</ul>' : '') + '</div>';
    }).join('') + '</div>';
  }
  function renderTargets(p) {
    var box = $('#es-targets');
    if (!isV3(p)) { box.innerHTML = RECOMPUTE; return; }
    var T = p.targetFlows;
    if (!T) { box.innerHTML = NOT_DONE; return; }
    box.innerHTML = flowNote(p) + T.flows.map(function (f) {
      return '<div class="es-flow"><h3>' + faTxt(f.title) + '</h3><p class="es-flow-path">' + faTxt(f.path) + '</p>' + stepsHtml(f.steps) + '</div>';
    }).join('');
  }
  function renderSales(p) {
    var box = $('#es-sales');
    if (!isV3(p)) { box.innerHTML = RECOMPUTE; return; }
    var X = p.sales;
    if (!X) { box.innerHTML = NOT_DONE; return; }
    var html = '<div class="es-kpis">' + X.kpis.map(function (k) {
      return '<div class="es-kpi"><b>' + (k.value == null ? '<span class="mt">' + esc(k.note || '—') + '</span>' : fa(k.value)) + '</b><span>' + esc(k.label) + '</span>' +
        (k.parts && k.parts.length ? '<small class="es-parts" style="display:block">' + partsTxt(k.parts) + '</small>' : '') +
        (k.value != null && k.note ? '<small class="muted" style="display:block">' + esc(k.note) + '</small>' : '') + '</div>';
    }).join('') + '</div>';
    html += '<div class="es-flow"><h3>فلو فروش در وضعیت فعلی</h3><p class="es-flow-path">ثبت فروش گروهی (اقلام فروش) ← حواله فروش از انبار شعبه ← شعبه‌های دارای حواله‌ی فروش</p>' + stepsHtml(X.steps) + '</div>';
    html += '<div class="es-grid es-pf-bars">' + X.bars.map(function (b) { return '<div><h3>' + esc(b.title) + ' <small class="muted">(' + fa(b.total) + ')</small></h3>' + (stack(b.parts) || none()) + '</div>'; }).join('') + '</div>';
    html += '<div class="es-notes" style="margin-top:12px">' + noteCard({
      level: X.noSalesBranches.length ? 'warn' : 'ok', value: X.noSalesBranches.length, of: X.branches,
      caption: 'انبار شعبه بدون هیچ حواله‌ی فروش تأییدشده', details: X.noSalesBranches
    }) + '</div>';
    box.innerHTML = html;
  }

  /* ---------- چاپ و اکسل ---------- */
  function print() {
    if (!S.data) return;
    var st = document.getElementById('es-page');
    if (!st) { st = document.createElement('style'); st.id = 'es-page'; document.head.appendChild(st); }
    // بخش ۴ (ماتریس برنامه‌ها) روی صفحه‌ی A4 افقی (صفحه‌ی نام‌دار es-land در app.css)
    st.textContent = '@page{size:A4 portrait;margin:12mm}@page es-land{size:A4 landscape;margin:10mm}';
    document.body.classList.add('print-es');
    setTimeout(function () { window.print(); }, 120);
  }
  w.addEventListener('afterprint', function () {
    if (!document.body.classList.contains('print-es')) return;
    document.body.classList.remove('print-es');
    var st = document.getElementById('es-page'); if (st) st.remove();
  });
  function excel() {
    if (!S.data || !S.period) return;
    var p = S.data.payload;
    App.download(API + '/excel?' + qs({ type: p.periodType, from: p.from, to: p.to }), 'erp-status-' + p.periodType + '-' + p.from + '-' + p.to + '.xlsx');
  }

  function init() {
    S.inited = true;
    monthOptions();
    var r = J.jRange('month');
    J.setJ($('#es-from'), r[0]); J.setJ($('#es-to'), today());
    $('#es-type').addEventListener('change', syncType);
    $('#es-month').addEventListener('change', function () { load(); });
    $('#es-go').addEventListener('click', function () { load(); });
    $('#es-run').addEventListener('click', run);
    $('#es-print').addEventListener('click', print);
    $('#es-xls').addEventListener('click', excel);
    $('#es-reload').addEventListener('click', function () { if (S.period) load(S.period); });
    $('#es-cmp').addEventListener('change', function () { if (S.data) renderTiles(); });
    // بخش ۴: انتخاب برنامه از ماتریس یا فهرست → «نمونه‌ی یک برنامه» (از همان snapshot؛ بدون تماس با ERP)
    $('#es-planflow').addEventListener('click', function (e) {
      var tr = e.target.closest('tr[data-plan]'); if (tr) selectPlan(Number(tr.dataset.plan));
    });
    $('#es-planflow').addEventListener('change', function (e) { if (e.target.id === 'es-pf-sel') selectPlan(Number(e.target.value)); });
    $('#es-saved').addEventListener('click', function (e) {
      var b = e.target.closest('button[data-p]'); if (!b) return;
      var a = b.dataset.p.split('|');
      setPeriod({ type: a[0], from: a[1], to: a[2] });
      load({ type: a[0], from: a[1], to: a[2] });
    });
    syncType();
  }

  w.ErpStatusView = {
    open: function (o) {
      S.role = o.role; S.currency = o.currency || 'ریال'; S.today = o.today || S.today;
      if (!S.inited) init();
      $('#es-run').hidden = !canCompute();
      loadList();
      load(S.period || current());
    }
  };
})(window);
