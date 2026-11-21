/* تب «فودکاست به تفکیک کانال» ماژول HIFO (#hf-p-cf) — هزینه‌ی کانال، فاز B. فقط از api/hifo/channel-food-cost (دیتابیس اپ).
   گزارش: Admin، Finance و Viewer؛ اکسل و «محاسبه‌ی مدل ۲» (api/hifo/model2/runs): Admin و Finance.
   hifo.js با setTab('cf') → ChannelFoodCostView.open({ role, currency, today }) صدا می‌زند. */
(function (w) {
  'use strict';
  var $ = App.$, fa = App.fa, fa2 = App.fa2, esc = App.esc, toast = App.toast;
  var API = '/api/hifo/channel-food-cost';
  var PAGE = 50;
  var C = { inited: false, role: null, currency: 'ریال', today: null, data: null, lastQs: null, seq: 0, model: 1, pack: false, page: 1, timer: null, jobId: null, cache: {} };
  /* آخرین فیلترها و انتخاب‌ها در مرورگر می‌ماند تا با رفرش/برگشت به تب، همان گزارش دوباره نمایش داده شود */
  var KEY = 'ui.hifo.chfc';
  function saveState() {
    try {
      localStorage.setItem(KEY, JSON.stringify({ from: J.jval($('#cf-from')), to: J.jval($('#cf-to')), evalDate: J.jval($('#cf-eval')),
        branch: $('#cf-branch').value, channel: $('#cf-channel').value, brand: $('#cf-brand').value, menu: $('#cf-menu').value, model: C.model, pack: C.pack }));
    } catch (e) { /* مرورگر اجازه نداد؛ مهم نیست */ }
  }
  function readState() { try { return JSON.parse(localStorage.getItem(KEY) || 'null'); } catch (e) { return null; } }

  function canWrite() { return C.role === 'Admin' || C.role === 'Finance'; }
  function inCur(n) { return n == null ? n : Math.round(C.currency === 'تومان' ? n / 10 : n); }
  function moneyU(n) { return n == null || isNaN(n) ? '—' : fa(inCur(n)) + '<small class="cu">' + esc(C.currency) + '</small>'; }
  function pct2(p) { return Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + '٪'; }
  function norm(s) { return String(s || '').replace(/ي/g, 'ی').replace(/ك/g, 'ک').toLowerCase().trim(); }
  /** درصد انتخابی کلید «با/بدون بسته‌بندی» */
  function pctOf(x) { return C.pack ? x.foodCostPctWithPackaging : x.foodCostPct; }
  function pctCell(x) {
    var p = pctOf(x);
    if (p == null) return '<span class="muted">—</span>' + (x.reason ? '<span class="fc-why">' + esc(x.reason) + '</span>' : '');
    return '<span class="fc-pct ' + (p <= 30 ? 'lo' : p <= 40 ? 'mid' : 'hi') + '">' + pct2(p) + '</span>' + (x.incomplete ? '<span class="inc-tag">ناقص</span>' : '');
  }
  function warnLine(x) {
    var ws = x.warnings || [];
    return ws.length ? '<div class="warn" title="' + esc(ws.join('\n')) + '">' + esc(ws[0]) + (ws.length > 1 ? ' (+' + fa(ws.length - 1) + ')' : '') + '</div>' : '';
  }

  function inputs() {
    var b = $('#cf-branch').value, ch = $('#cf-channel').value, br = $('#cf-brand').value, mn = $('#cf-menu').value;
    return {
      from: J.jval($('#cf-from')), to: J.jval($('#cf-to')), branchId: b ? +b : null, channel: ch || null, brandId: br ? +br : null, menuId: mn ? +mn : null,
      model: C.model, evalDate: C.model === 2 ? J.jval($('#cf-eval')) : null
    };
  }
  function qsOf(p) {
    return 'from=' + encodeURIComponent(p.from) + '&to=' + encodeURIComponent(p.to) + '&model=' + p.model +
      (p.branchId ? '&branchId=' + encodeURIComponent(p.branchId) : '') + (p.channel ? '&channel=' + encodeURIComponent(p.channel) : '') +
      (p.brandId ? '&brandId=' + encodeURIComponent(p.brandId) : '') + (p.menuId ? '&menuId=' + encodeURIComponent(p.menuId) : '') +
      (p.evalDate ? '&evalDate=' + encodeURIComponent(p.evalDate) : '');
  }
  function validate(p) {
    if (!p.from || !p.to) { toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1); return false; }
    if (p.from > p.to) { toast('«از تاریخ» بعد از «تا تاریخ» است.', 1); return false; }
    if (p.model === 2 && !p.evalDate) { toast('تاریخ ارزیابی مدل ۲ را وارد کنید', 1); return false; }
    if (p.model === 2 && p.to > p.evalDate) { toast('پایان بازه باید در تاریخ ارزیابی یا قبل از آن باشد.', 1); return false; }
    return true;
  }

  async function load() {
    var p = inputs();
    if (!validate(p)) return;
    var q = qsOf(p), seq = ++C.seq;
    saveState();
    UI.status($('#cf-status'), 'در حال دریافت…');
    var r = await App.get(API + '?' + q);
    if (seq !== C.seq) return;
    if (!r.ok || !r.data) {
      delete C.cache[p.model];
      setData(null);
      var m = (r.data && r.data.message) || 'دریافت گزارش ناموفق بود.';
      if (r.data && r.data.notComputed && !canWrite()) m = 'مدل دوم برای این بازه هنوز محاسبه نشده؛ از مدیر مالی بخواهید «محاسبه‌ی مدل ۲» را بزند.';
      UI.status($('#cf-status'), m, r.status === 404 ? '' : 'err');
      return;
    }
    UI.status($('#cf-status'), '');
    C.cache[p.model] = { data: r.data, qs: q };
    setData(r.data, q);
  }
  function setData(d, qs) {
    C.data = d; C.lastQs = d ? qs : null; C.page = 1;
    $('#cf-xls').disabled = !d;
    render();
  }

  /* ---- مدل ۲: همان محاسبه‌ی پس‌زمینه‌ی تب «مدل دوم» (api/hifo/model2/runs)، سپس گزارش کانال از نتیجه‌ی کش‌شده ---- */
  async function runModel2() {
    var p = inputs();
    if (!validate(p)) return;
    $('#cf-m2run').disabled = true;
    var seq = C.seq;
    var r = await App.post('/api/hifo/model2/runs', { from: p.from, to: p.to, evalDate: p.evalDate, branchId: p.branchId });
    if (seq !== C.seq || C.model !== 2) return; // مدل یا تب در این فاصله عوض شد
    if (!r.ok || !r.data) {
      $('#cf-m2run').disabled = false;
      var m = (r.data && r.data.message) || 'شروع محاسبه ناموفق بود.';
      UI.status($('#cf-status'), m, 'err'); return toast(m, 1);
    }
    C.jobId = r.data.id;
    poll(r.data);
  }
  function poll(j) {
    clearTimeout(C.timer); C.timer = null;
    if (j.id !== C.jobId) return;
    var prog = $('#cf-prog');
    if (j.status === 'Running') {
      prog.hidden = false;
      prog.querySelector('b').style.width = (j.total > 0 ? 5 + 90 * j.done / j.total : 4) + '%';
      UI.status($('#cf-status'), j.message + (j.total > 0 ? ' — ' + fa(j.done) + ' از ' + fa(j.total) : ''));
      C.timer = setTimeout(async function () {
        var s = await App.get('/api/hifo/model2/runs/' + j.id);
        if (j.id !== C.jobId) return; // مدل یا تب عوض شد
        if (s.ok && s.data) return poll(s.data);
        if (!s.ok && (s.status === 0 || s.status >= 500)) { C.timer = setTimeout(function () { poll(j); }, 2000); return; }
        prog.hidden = true; $('#cf-m2run').disabled = false;
        UI.status($('#cf-status'), (s.data && s.data.message) || 'وضعیت محاسبه دریافت نشد.', 'err');
      }, 1000);
      return;
    }
    $('#cf-m2run').disabled = false;
    prog.hidden = true;
    if (j.status === 'Failed') { UI.status($('#cf-status'), j.message, 'err'); return toast(j.message, 1); }
    load();
  }

  function options(d) {
    var sel = $('#cf-branch'), cur = sel.value;
    sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (d.branchOptions || []).map(function (o) {
      return '<option value="' + o.id + '">' + esc(o.title) + '</option>';
    }).join('');
    if (cur && !(d.branchOptions || []).some(function (o) { return String(o.id) === cur; }))
      sel.insertAdjacentHTML('beforeend', '<option value="' + esc(cur) + '">#' + esc(cur) + '</option>');
    sel.value = cur;
    var cs = $('#cf-channel'), cc = cs.value;
    cs.innerHTML = '<option value="">همه‌ی کانال‌ها</option>' + (d.channelOptions || []).map(function (o) {
      return '<option value="' + esc(o.channelKey) + '">' + esc(o.channelLabel) + (o.methods && o.methods.length ? ' (' + esc(o.methods.join('، ')) + ')' : '') + '</option>';
    }).join('');
    // کانال انتخاب‌شده‌ای که در گزینه‌ها نیست هم بماند (مثل شعبه)
    if (cc && !(d.channelOptions || []).some(function (o) { return o.channelKey === cc; }))
      cs.insertAdjacentHTML('beforeend', '<option value="' + esc(cc) + '">' + esc(cc) + '</option>');
    cs.value = cc;
    // برند و منو: فعال‌ها + غیرفعال‌های دارای تخصیص در بازه (از سرور)؛ فهرست منو از برند انتخاب‌شده پیروی می‌کند
    C.brandOpts = d.brandOptions || []; C.menuOpts = d.menuOptions || [];
    var bs = $('#cf-brand'), bc = bs.value;
    bs.innerHTML = '<option value="">همه‌ی برندها</option>' + C.brandOpts.map(function (o) {
      return '<option value="' + o.id + '">' + esc(o.title) + (o.isActive ? '' : ' (غیرفعال)') + '</option>';
    }).join('');
    if (bc && !C.brandOpts.some(function (o) { return String(o.id) === bc; }))
      bs.insertAdjacentHTML('beforeend', '<option value="' + esc(bc) + '">#' + esc(bc) + '</option>');
    bs.value = bc;
    menuOptions();
  }
  /** گزینه‌های منو برای برند انتخاب‌شده (بدون برند: همه‌ی منوها با نام برند) */
  function menuOptions() {
    var ms = $('#cf-menu'), mc = ms.value, bc = $('#cf-brand').value;
    var brandTitle = {}; (C.brandOpts || []).forEach(function (b) { brandTitle[b.id] = b.title; });
    var list = (C.menuOpts || []).filter(function (o) { return !bc || String(o.brandId) === bc; });
    ms.innerHTML = '<option value="">همه‌ی منوها</option>' + list.map(function (o) {
      return '<option value="' + o.id + '">' + (bc ? '' : esc(brandTitle[o.brandId] || '') + ' — ') + esc(o.title) + (o.isActive ? '' : ' (غیرفعال)') + '</option>';
    }).join('');
    // منوی انتخاب‌شده‌ای که در گزینه‌ها نیست (هنوز پاسخی نرسیده) بماند؛ منوی برند دیگر نه
    if (mc && !list.some(function (o) { return String(o.id) === mc; }) && !(C.menuOpts || []).some(function (o) { return String(o.id) === mc; }))
      ms.insertAdjacentHTML('beforeend', '<option value="' + esc(mc) + '">#' + esc(mc) + '</option>');
    ms.value = mc;
    if (ms.value !== mc) ms.value = '';
  }

  function render() {
    var d = C.data;
    if (d) options(d);
    var t = d ? d.total : null;
    UI.kpis($('#cf-kpis'), [
      { label: 'فودکاست ٪ همه‌ی کانال‌ها — ' + (C.pack ? 'با بسته‌بندی' : 'بدون بسته‌بندی'), value: t && pctOf(t) != null ? pct2(pctOf(t)) : '—',
        hint: d ? (d.model === 2 ? 'مدل ۲ — قیمت‌های ' + J.isoToJ(d.evalDate) : 'مدل ۱ — اجراهای HIFO ذخیره‌شده') : '', icon: 'percentage', accent: true },
      { label: 'فروش خالص کانال‌ها', amount: t ? inCur(t.netSales) : null, value: '—', unit: C.currency, icon: 'receipt' },
      { label: 'بهای غذا', amount: t ? inCur(t.foodCost) : null, value: '—', unit: C.currency, icon: 'tools-kitchen-2' },
      { label: 'هزینه بسته‌بندی', amount: t ? inCur(t.packagingCost) : null, value: '—', unit: C.currency, icon: 'package' }
    ]);
    var ws = d ? (d.warnings || []).slice() : [];
    var wl = $('#cf-warns'); wl.hidden = !ws.length; wl.innerHTML = ws.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
    $('#cf-cur').textContent = 'مبالغ به ' + C.currency + (C.pack ? '؛ فودکاست با بسته‌بندی' : '؛ فودکاست بدون بسته‌بندی');

    // جمع کانال‌ها
    var totals = d ? d.channels.concat([d.total]) : [];
    $('#cf-tbody').innerHTML = !d ? '' : !d.channels.length ? '<tr><td colspan="7" class="muted">فروشی به تفکیک کانال در این بازه نیست.</td></tr>'
      : totals.map(function (x, i) {
        var last = i === totals.length - 1;
        return '<tr' + (last ? ' class="cf-total"' : '') + '><td>' + esc(x.channelLabel) + '</td><td>' + esc((x.methods || []).join('، ')) + '</td><td class="n">' + fa2(x.quantity) +
          '</td><td class="n">' + moneyU(x.netSales) + '</td><td class="n">' + moneyU(x.foodCost) + '</td><td class="n">' + moneyU(x.packagingCost) + '</td><td class="n">' + pctCell(x) + '</td></tr>';
      }).join('') + (d.noChannelTotal ? '<tr class="muted"><td>' + esc(d.noChannelTotal.channelLabel) + ' <small>(جدا؛ در جمع نیست)</small></td><td>' + esc(d.noChannelTotal.methods.join('، ')) +
        '</td><td class="n">' + fa2(d.noChannelTotal.quantity) + '</td><td class="n">' + moneyU(d.noChannelTotal.netSales) + '</td><td class="n">' + moneyU(d.noChannelTotal.foodCost) +
        '</td><td class="n">' + moneyU(d.noChannelTotal.packagingCost) + '</td><td class="n">' + pctCell(d.noChannelTotal) + '</td></tr>' : '');

    // غذا × کانال
    var qq = norm($('#cf-q').value);
    var rows = d ? d.rows.filter(function (x) { return !qq || norm(x.title).indexOf(qq) >= 0 || norm(x.code).indexOf(qq) >= 0; }) : [];
    var pages = Math.max(1, Math.ceil(rows.length / PAGE));
    if (C.page > pages) C.page = pages;
    var slice = rows.slice((C.page - 1) * PAGE, C.page * PAGE);
    $('#cf-body').innerHTML = !d ? '' : !rows.length ? '<tr><td colspan="8" class="muted">ردیفی نیست.</td></tr>' : slice.map(function (x) {
      return '<tr><td>' + esc(x.channelLabel) + '</td><td>' + esc(x.code) + '</td><td><b>' + esc(x.title) + '</b>' + warnLine(x) + '</td><td class="n">' + fa2(x.quantity) +
        '</td><td class="n">' + moneyU(x.netSales) + '</td><td class="n">' + moneyU(x.foodCost) + '</td><td class="n">' + moneyU(x.packagingCost) + '</td><td class="n">' + pctCell(x) + '</td></tr>';
    }).join('');
    var pg = $('#cf-pager');
    pg.innerHTML = pages <= 1 ? (rows.length ? '<span class="muted">' + fa(rows.length) + ' ردیف</span>' : '')
      : '<button type="button" class="btn ghost sm" data-cfpg="' + (C.page - 1) + '"' + (C.page <= 1 ? ' disabled' : '') + '>' + UI.icon('chevron-right') + 'قبلی</button>' +
        '<span class="muted">' + fa(C.page) + ' از ' + fa(pages) + '</span>' +
        '<button type="button" class="btn ghost sm" data-cfpg="' + (C.page + 1) + '"' + (C.page >= pages ? ' disabled' : '') + '>بعدی' + UI.icon('chevron-left') + '</button>';

    // بدون کانال
    var nr = d ? d.noChannelRows : [];
    $('#cf-nobox').hidden = !nr.length;
    $('#cf-nbody').innerHTML = nr.map(function (x) {
      return '<tr><td>' + esc(x.methods.join('، ')) + '</td><td>' + esc(x.code) + '</td><td><b>' + esc(x.title) + '</b>' + warnLine(x) + '</td><td class="n">' + fa2(x.quantity) +
        '</td><td class="n">' + moneyU(x.netSales) + '</td><td class="n">' + moneyU(x.foodCost) + '</td><td class="n">' + moneyU(x.packagingCost) + '</td><td class="n">' + pctCell(x) + '</td></tr>';
    }).join('');
  }

  /** کار مدل ۲ در جریان را رها می‌کند: تایمر، شناسه و نوار پیشرفت؛ پاسخ‌های در راه هم نادیده (seq) */
  function stopJob() {
    clearTimeout(C.timer); C.timer = null; C.jobId = null; ++C.seq;
    $('#cf-prog').hidden = true;
    $('#cf-m2run').disabled = false;
  }
  function setModel(m) {
    stopJob();
    C.model = m;
    [].forEach.call(document.querySelectorAll('#cf-model [data-cfmodel]'), function (b) { b.setAttribute('aria-pressed', String(+b.dataset.cfmodel === m)); });
    $('#cf-evalbox').hidden = m !== 2;
    $('#cf-m2run').hidden = m !== 2 || !canWrite();
    // نتیجه‌ی قبلی همین مدل با همین فیلترها فوراً نمایش داده می‌شود؛ وگرنه خودکار دریافت می‌شود (نیازی به زدن «نمایش» نیست)
    var p = inputs(), hit = C.cache[m];
    if (hit && hit.qs === qsOf(p)) { UI.status($('#cf-status'), ''); setData(hit.data, hit.qs); saveState(); return; }
    if (C.inited && p.from && p.to && (m === 1 || p.evalDate)) { load(); return; }
    setData(null);
  }
  function setPack(on) {
    C.pack = on;
    [].forEach.call(document.querySelectorAll('#cf-pack [data-cfpack]'), function (b) { b.setAttribute('aria-pressed', String((b.dataset.cfpack === '1') === on)); });
    saveState();
    render(); // هر دو درصد در پاسخ هست؛ فقط نمایش عوض می‌شود
  }

  function init() {
    var mr = J.jRange('month'), st = readState();
    J.setJ($('#cf-from'), (st && st.from) || mr[0]); J.setJ($('#cf-to'), (st && st.to) || C.today); J.setJ($('#cf-eval'), (st && st.evalDate) || C.today);
    if (st) {
      // شعبه/کانال ذخیره‌شده تا رسیدن گزینه‌ها به‌صورت گزینه‌ی موقت می‌ماند (options() آن را نگه می‌دارد)
      if (st.branch) $('#cf-branch').insertAdjacentHTML('beforeend', '<option value="' + esc(st.branch) + '">#' + esc(st.branch) + '</option>'), $('#cf-branch').value = st.branch;
      if (st.channel) $('#cf-channel').insertAdjacentHTML('beforeend', '<option value="' + esc(st.channel) + '">' + esc(st.channel) + '</option>'), $('#cf-channel').value = st.channel;
      if (st.brand) $('#cf-brand').insertAdjacentHTML('beforeend', '<option value="' + esc(st.brand) + '">#' + esc(st.brand) + '</option>'), $('#cf-brand').value = st.brand;
      if (st.menu) $('#cf-menu').insertAdjacentHTML('beforeend', '<option value="' + esc(st.menu) + '">#' + esc(st.menu) + '</option>'), $('#cf-menu').value = st.menu;
      if (st.pack) setPack(true);
    }
    $('#cf-go').addEventListener('click', load);
    $('#cf-m2run').addEventListener('click', runModel2);
    $('#cf-xls').addEventListener('click', function () {
      if (C.lastQs && C.data) App.download(API + '/excel?' + C.lastQs + '&packaging=' + (C.pack ? 'true' : 'false'),
        'hifo-channel-food-cost-model' + C.data.model + '-' + C.data.from + '-' + C.data.to + (C.data.model === 2 && C.data.evalDate ? '-eval-' + C.data.evalDate : '') + '.xlsx');
    });
    $('#cf-model').addEventListener('click', function (e) { var b = e.target.closest('[data-cfmodel]'); if (b) setModel(+b.dataset.cfmodel); });
    $('#cf-pack').addEventListener('click', function (e) { var b = e.target.closest('[data-cfpack]'); if (b) setPack(b.dataset.cfpack === '1'); });
    $('#cf-q').addEventListener('input', function () { C.page = 1; render(); });
    $('#cf-pager').addEventListener('click', function (e) { var b = e.target.closest('[data-cfpg]'); if (b && !b.disabled) { C.page = +b.dataset.cfpg; render(); } });
    $('#cf-channel').addEventListener('change', function () { load(); });
    $('#cf-branch').addEventListener('change', function () { load(); });
    // تغییر برند: منوی برند دیگر پاک می‌شود و فهرست منو همان برند را نشان می‌دهد
    $('#cf-brand').addEventListener('change', function () { menuOptions(); load(); });
    $('#cf-menu').addEventListener('change', function () { load(); });
    C.inited = true;
    return st;
  }

  w.ChannelFoodCostView = {
    open: function (o) {
      C.role = o.role; C.currency = o.currency || 'ریال'; C.today = o.today || J.todayTehran();
      // بار اول: فیلترها و مدل آخرین بار برمی‌گردد و گزارش خودکار نمایش داده می‌شود؛ برگشت به تب: همان نتیجه می‌ماند
      if (!C.inited) { var st = init(); setModel(st && st.model === 2 ? 2 : 1); }
      else $('#cf-m2run').hidden = C.model !== 2 || !canWrite();
    },
    /** ترک تب: کار مدل ۲ در جریان رها می‌شود (نتیجه‌اش با ورودی‌های تازه بار نمی‌شود) */
    leave: function () {
      if (C.inited) stopJob();
    }
  };
})(window);
