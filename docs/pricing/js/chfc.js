/* تب «فودکاست به تفکیک کانال» ماژول HIFO (#hf-p-cf) — هزینه‌ی کانال، فاز B. فقط از api/hifo/channel-food-cost (دیتابیس اپ).
   گزارش: Admin، Finance و Viewer؛ اکسل و «محاسبه‌ی مدل ۲» (api/hifo/model2/runs): Admin و Finance.
   hifo.js با setTab('cf') → ChannelFoodCostView.open({ role, currency, today }) صدا می‌زند.
   نمایش: نوار فیلتر فشرده (هر تغییر خودکار بار می‌کند)، نوار خلاصه، کارت کانال‌ها (کلیک = فیلتر کانال)، نمودار مقایسه و جدول غذا. */
(function (w) {
  'use strict';
  var $ = App.$, fa = App.fa, fa2 = App.fa2, esc = App.esc, toast = App.toast;
  var API = '/api/hifo/channel-food-cost';
  var PAGE = 50;
  var NONE = 'none'; // ChannelFoodCostService.NoChannelKey
  var GUIDE = 30;    // راهنمای خنثی نمودار وقتی ردلاین برندی در کار نیست
  var C = { inited: false, role: null, currency: 'ریال', today: null, data: null, lastQs: null, reqQs: null, seq: 0, model: 1, pack: false, page: 1, timer: null, jobId: null, cache: {},
    deb: null, sort: { k: 'net', dir: -1 }, open: {}, unitPrices: {}, all: null, redlines: null, rlLoading: false };
  /* آخرین فیلترها و انتخاب‌ها در مرورگر می‌ماند تا با رفرش/برگشت به تب، همان گزارش دوباره نمایش داده شود */
  var KEY = 'ui.hifo.chfc';
  function saveState() {
    try {
      localStorage.setItem(KEY, JSON.stringify({ from: J.jval($('#cf-from')), to: J.jval($('#cf-to')), evalDate: J.jval($('#cf-eval')),
        branch: $('#cf-branch').value, channel: $('#cf-channel').value, brand: $('#cf-brand').value, menu: $('#cf-menu').value, model: C.model, pack: C.pack,
        sort: C.sort }));
    } catch (e) { /* مرورگر اجازه نداد؛ مهم نیست */ }
  }
  function readState() { try { return JSON.parse(localStorage.getItem(KEY) || 'null'); } catch (e) { return null; } }

  function canWrite() { return C.role === 'Admin' || C.role === 'Finance'; }
  function inCur(n) { return n == null ? n : Math.round(C.currency === 'تومان' ? n / 10 : n); }
  function moneyU(n) { return n == null || isNaN(n) ? '—' : fa(inCur(n)) + '<small class="cu">' + esc(C.currency) + '</small>'; }
  /** مبلغ کوتاه («۱۸۹٫۳B») با مبلغ کامل در tooltip */
  function moneyS(n) {
    if (n == null || isNaN(n)) return '<span class="muted">—</span>';
    return '<span class="cf-m" title="' + esc(fa(inCur(n)) + ' ' + C.currency) + '">' + esc(UI.compactNum(inCur(n))) + '</span>';
  }
  function pct2(p) { return Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + '٪'; }
  function pct1(p) { return Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + '٪'; }
  function norm(s) { return String(s || '').replace(/ي/g, 'ی').replace(/ك/g, 'ک').toLowerCase().trim(); }
  /** درصد انتخابی کلید «با/بدون بسته‌بندی» */
  function pctOf(x) { return C.pack ? x.foodCostPctWithPackaging : x.foodCostPct; }
  /** کلاس آستانه‌ی رنگ (همان pctCell): ≤۳۰ سبز، ≤۴۰ کهربایی، بیشتر قرمز */
  function tone(p) { return p == null ? 'na' : p <= 30 ? 'lo' : p <= 40 ? 'mid' : 'hi'; }
  function pctCell(x) {
    var p = pctOf(x);
    if (p == null) return '<span class="muted">—</span>' + (x.reason ? '<span class="fc-why">' + esc(x.reason) + '</span>' : '');
    return '<span class="fc-pct ' + tone(p) + '">' + pct2(p) + '</span>' + (x.incomplete ? '<span class="inc-tag">ناقص</span>' : '');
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
  /** همان پرس‌وجو بدون فیلتر کانال (برای نگه داشتن کارت همه‌ی کانال‌ها هنگام فیلتر یک کانال) */
  function baseQs(q) { return String(q || '').replace(/&channel=[^&]*/, ''); }
  function validate(p) {
    if (!p.from || !p.to) { toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1); return false; }
    if (p.from > p.to) { toast('«از تاریخ» بعد از «تا تاریخ» است.', 1); return false; }
    if (p.model === 2 && !p.evalDate) { toast('تاریخ ارزیابی مدل ۲ را وارد کنید', 1); return false; }
    if (p.model === 2 && p.to > p.evalDate) { toast('پایان بازه باید در تاریخ ارزیابی یا قبل از آن باشد.', 1); return false; }
    return true;
  }
  /** بی‌صدا: ورودی ناقص هنگام تایپ پیام نمی‌دهد */
  function quietOk(p) { return !!(p.from && p.to && p.from <= p.to && (p.model === 1 || (p.evalDate && p.to <= p.evalDate))); }
  /**
   * بارگذاری خودکار با تغییر فیلتر. loud = رویداد change/blur (خطای منطقی پیام می‌دهد)؛ وگرنه تایپ (بی‌صدا).
   * همان پرس‌وجوی در راه/نمایش‌داده‌شده دوباره درخواست نمی‌شود.
   */
  function autoLoad(loud) {
    clearTimeout(C.deb); C.deb = null;
    if (!C.inited) return;
    var p = inputs();
    if (!p.from || !p.to) return;
    if (loud ? !validate(p) : !quietOk(p)) return;
    if (qsOf(p) === C.reqQs) return;
    load();
  }
  function debounced() { clearTimeout(C.deb); C.deb = setTimeout(function () { autoLoad(false); }, 700); }

  async function load() {
    clearTimeout(C.deb); C.deb = null;
    var p = inputs();
    if (!validate(p)) return;
    var q = qsOf(p), seq = ++C.seq;
    C.reqQs = q;
    saveState();
    UI.status($('#cf-status'), 'در حال دریافت…');
    $('#hf-p-cf').classList.add('cf-busy');
    var r = await App.get(API + '?' + q);
    if (seq !== C.seq) return;
    $('#hf-p-cf').classList.remove('cf-busy');
    if (!r.ok || !r.data) {
      delete C.cache[p.model];
      C.reqQs = null;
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
    C.data = d; C.lastQs = d ? qs : null; C.page = 1; C.open = {};
    C.unitPrices = {};
    // کارت همه‌ی کانال‌ها از آخرین پاسخ بدون فیلتر کانال (با همین فیلترهای دیگر) نگه داشته می‌شود
    if (d && !d.channel) C.all = { base: baseQs(qs), channels: d.channels, noChannelTotal: d.noChannelTotal };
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

  /* ---- ردلاین برند (فقط خواندن از api/hifo/brands که هر سه نقش می‌بینند؛ یک بار) ---- */
  async function ensureRedlines() {
    if (C.redlines || C.rlLoading) return;
    C.rlLoading = true;
    var r = await App.get('/api/hifo/brands');
    C.rlLoading = false;
    C.redlines = {};
    if (r.ok && Array.isArray(r.data)) r.data.forEach(function (b) { if (b && b.foodCostRedlinePct != null) C.redlines[b.id] = +b.foodCostRedlinePct; });
    if (C.data) renderChart();
  }
  /** خط مرجع نمودار: ردلاین برند اگر دقیقاً یک برند فیلتر شده و ردلاین دارد؛ وگرنه راهنمای خنثی ۳۰٪ */
  function refLine() {
    var bc = $('#cf-brand').value;
    if (bc) {
      if (!C.redlines) { ensureRedlines(); }
      else if (C.redlines[bc] != null) {
        var bo = (C.brandOpts || []).filter(function (o) { return String(o.id) === bc; })[0];
        return { value: C.redlines[bc], label: 'ردلاین ' + (bo ? bo.title : 'برند') + ' ' + pct1(C.redlines[bc]), brand: true };
      }
    }
    return { value: GUIDE, label: 'راهنمای ۳۰٪ (آستانه‌ی سبز)', brand: false };
  }

  /* ---- نمایش ---- */
  function render() {
    var d = C.data;
    if (d) options(d);
    renderSummary(d);
    renderWarns(d);
    $('#cf-cur').textContent = d ? 'مبالغ به ' + C.currency + (C.pack ? ' · فودکاست با بسته‌بندی' : ' · فودکاست بدون بسته‌بندی') : '';
    renderCards();
    renderChart();
    renderRows();
    renderNoChannel();
  }

  function renderSummary(d) {
    var host = $('#cf-kpis');
    if (!d) { host.innerHTML = ''; host.hidden = true; return; }
    host.hidden = false;
    // فیلتر «بدون کانال»: جمع کانال‌ها خالی است؛ خلاصه همان جمع جدای بدون کانال را نشان می‌دهد
    var t = d.channel === NONE && d.noChannelTotal ? d.noChannelTotal : d.total, p = pctOf(t);
    var cap = (d.model === 2 ? 'مدل ۲ — قیمت‌های ' + J.isoToJ(d.evalDate) : 'مدل ۱ — اجراهای HIFO ذخیره‌شده') + ' · ' + (C.pack ? 'با بسته‌بندی' : 'بدون بسته‌بندی');
    var base = t.coveredNet > 0 ? t.coveredNet : t.netSales;
    var fs = base > 0 ? Math.min(100, t.foodCost / base * 100) : 0, ps = base > 0 ? Math.min(100 - fs, t.packagingCost / base * 100) : 0;
    host.innerHTML =
      '<div class="cf-sum-main ' + tone(p) + '">' +
        '<span class="cf-sum-l">فودکاست ٪ ' + (d.channel ? esc(chLabel(d.channel)) : 'همه‌ی کانال‌ها') + '</span>' +
        '<b class="cf-sum-p">' + (p != null ? pct2(p) : '—') + '</b>' +
        '<span class="cf-sum-cap">' + esc(cap) + '</span>' +
      '</div>' +
      '<div class="cf-sum-figs">' +
        fig('فروش خالص', t.netSales, 'receipt') + fig('بهای غذا', t.foodCost, 'tools-kitchen-2') + fig('هزینه بسته‌بندی', t.packagingCost, 'package') +
      '</div>' +
      '<div class="cf-sum-bar">' +
        '<div class="cf-stack" role="img" aria-label="' + esc('سهم از فروش خالص: غذا ' + pct1(fs) + '، بسته‌بندی ' + pct1(ps)) + '">' +
          '<i class="f" style="width:' + fs.toFixed(2) + '%"></i><i class="k" style="width:' + ps.toFixed(2) + '%"></i></div>' +
        '<div class="cf-stack-lg"><span><i class="f"></i>غذا ' + pct1(fs) + '</span><span><i class="k"></i>بسته‌بندی ' + pct1(ps) + '</span>' +
          '<span><i class="r"></i>باقی فروش ' + pct1(Math.max(0, 100 - fs - ps)) + '</span>' +
          (t.coveredNet > 0 && t.coveredNet < t.netSales ? '<span class="muted" title="مبنای درصدها فروش روزهای پوشش‌دار است">مبنا: ' + moneyS(t.coveredNet) + ' فروش پوشش‌دار</span>' : '') +
        '</div>' +
      '</div>';
    function fig(label, n, ic) {
      return '<div class="cf-fig">' + UI.icon(ic) + '<span class="cf-fig-l">' + label + '</span><b>' + moneyS(n) + '</b></div>';
    }
  }
  function chLabel(key) {
    if (key === NONE) return 'بدون کانال';
    var o = (C.data && C.data.channelOptions || []).filter(function (x) { return x.channelKey === key; })[0];
    return o ? o.channelLabel : key;
  }

  function renderWarns(d) {
    var ws = d ? (d.warnings || []) : [];
    var chip = $('#cf-wchip'), wl = $('#cf-warns');
    chip.hidden = !ws.length;
    wl.innerHTML = ws.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
    var open = !!ws.length && chip.getAttribute('aria-expanded') === 'true';
    chip.setAttribute('aria-expanded', String(open));
    wl.hidden = !open;
    chip.innerHTML = UI.icon('alert-triangle') + '<span>' + fa(ws.length) + ' نکته</span>' + UI.icon('chevron-down');
  }

  /** کانال‌هایی که کارت می‌گیرند: با فیلتر کانال، همه‌ی کانال‌های همان فیلترها (اگر در دست است) تا بشود جابه‌جا شد */
  function cardSet() {
    var d = C.data;
    if (!d) return null;
    if (d.channel && C.all && C.all.base === baseQs(C.lastQs)) return { channels: C.all.channels, noChannelTotal: C.all.noChannelTotal, sel: d.channel };
    return { channels: d.channels, noChannelTotal: d.noChannelTotal, sel: d.channel || null };
  }
  function renderCards() {
    var host = $('#cf-cards'), s = cardSet(), allBtn = $('#cf-all');
    allBtn.setAttribute('aria-pressed', String(!s || !s.sel));
    allBtn.hidden = !s;
    if (!s) { host.innerHTML = ''; return; }
    if (!s.channels.length && !s.noChannelTotal) { host.innerHTML = '<p class="muted cf-empty">فروشی به تفکیک کانال در این بازه نیست.</p>'; return; }
    host.innerHTML = s.channels.map(function (x, i) { return card(x, s.sel, i); }).join('') + (s.noChannelTotal ? card(s.noChannelTotal, s.sel, s.channels.length) : '');
  }
  function card(x, sel, i) {
    var p = pctOf(x), key = x.noChannel ? NONE : x.channelKey, on = sel === key;
    var methods = (x.methods || []).join('، ');
    return '<button type="button" class="cf-card ' + tone(p) + (x.noChannel ? ' none' : '') + (on ? ' sel' : sel ? ' dim' : '') + '" style="--i:' + i + '" data-cfch="' + esc(key) + '" aria-pressed="' + on + '"' +
      ' title="' + esc((methods ? 'روش‌های فروش: ' + methods + '\n' : '') + (on ? 'کلیک: برداشتن فیلتر کانال' : 'کلیک: فیلتر جدول غذا به این کانال')) + '">' +
      '<span class="cf-card-h"><span class="cf-dot" aria-hidden="true"></span><b>' + esc(x.channelLabel) + '</b>' + (on ? UI.icon('filter') : '') + '</span>' +
      '<span class="cf-card-p">' + (p != null ? pct2(p) : '—') + '</span>' +
      (x.noChannel ? '<span class="cf-card-tag">جدا؛ در جمع نیست</span>' : '') +
      '<span class="cf-card-m">' +
        '<span><em>فروش</em>' + moneyS(x.netSales) + '</span>' +
        '<span><em>بسته‌بندی</em>' + moneyS(x.packagingCost) + '</span>' +
        '<span><em>تعداد</em><span class="cf-m">' + fa2(x.quantity) + '</span></span>' +
      '</span></button>';
  }

  function renderChart() {
    var host = $('#cf-chart'), s = cardSet();
    if (!s) { host.innerHTML = ''; return; }
    var items = s.channels.map(function (x) { return { key: x.channelKey, label: x.channelLabel, p: pctOf(x) }; });
    if (!items.length) { host.innerHTML = '<p class="muted cf-empty">داده‌ای برای نمودار نیست.</p>'; return; }
    var ref = refLine();
    var mx = Math.max.apply(null, items.map(function (x) { return x.p || 0; }).concat([ref.value]));
    mx = Math.max(10, Math.ceil(mx * 1.12 / 10) * 10);
    var rp = (ref.value / mx * 100).toFixed(2);
    host.innerHTML = '<ul class="cf-bars" aria-label="مقایسه‌ی فودکاست ٪ کانال‌ها">' + items.map(function (x, i) {
      var on = s.sel === x.key;
      return '<li class="' + tone(x.p) + (on ? ' sel' : s.sel ? ' dim' : '') + '" style="--i:' + i + '">' +
        '<span class="cf-bl" title="' + esc(x.label) + '">' + esc(x.label) + '</span>' +
        '<span class="cf-bt" role="img" aria-label="' + esc(x.label + ': ' + (x.p != null ? pct2(x.p) : 'بدون درصد')) + '">' +
          (x.p != null ? '<i style="width:' + Math.min(100, x.p / mx * 100).toFixed(2) + '%"></i>' : '') +
          '<s style="inset-inline-start:' + rp + '%" aria-hidden="true"></s></span>' +
        '<span class="cf-bv">' + (x.p != null ? pct1(x.p) : '—') + '</span></li>';
    }).join('') + '</ul>' +
      '<div class="cf-bars-lg"><span class="cf-ref-sw' + (ref.brand ? '' : ' guide') + '" aria-hidden="true"></span>' + esc(ref.label) +
      '<span class="muted">· مقیاس تا ' + fa(mx) + '٪</span></div>';
  }

  /* ---- جدول غذا: مرتب‌سازی با کلیک سرستون، باز شدن جزئیات با کلیک ردیف ---- */
  function sorter(a, b) {
    var k = C.sort.k, dir = C.sort.dir, r;
    if (k === 'title') r = norm(a.title).localeCompare(norm(b.title), 'fa');
    else if (k === 'ch') r = norm(a.channelLabel || (a.methods || []).join()).localeCompare(norm(b.channelLabel || (b.methods || []).join()), 'fa');
    else if (k === 'pct') {
      var pa = pctOf(a), pb = pctOf(b);
      if (pa == null || pb == null) return pa == null && pb == null ? b.netSales - a.netSales : pa == null ? 1 : -1; // بدون درصد همیشه آخر
      r = pa - pb;
    } else r = a.netSales - b.netSales;
    return r * dir || b.netSales - a.netSales;
  }
  function rowKey(x, pre) { return pre + x.pfaId + '|' + x.channelKey; }
  function dd(l, v) { return '<div><dt>' + l + '</dt><dd>' + v + '</dd></div>'; }
  function unitDetails(pfaId, cost) {
    var price = C.unitPrices[pfaId] || {};
    var note = price.pending ? 'در حال دریافت از سپیدز…' : price.error ? 'دریافت قیمت ناموفق بود' : price.conflict ? 'چند قیمت در این روز' : '';
    var value = moneyU(price.unitPrice) +
      (price.date ? ' <small class="cu">· ' + esc(J.isoToJ(price.date)) + '</small>' : '') +
      (note ? ' <small class="cu">· ' + note + '</small>' : '');
    return dd('آخرین قیمت فروش استاندارد یک واحد', value) +
      dd('بهای غذای یک واحد', moneyU(cost)) +
      dd('فودکاست یک واحد بدون بسته‌بندی', cost != null && price.unitPrice > 0 ? pct2(cost / price.unitPrice * 100) : '—');
  }
  async function loadUnitPrice(pfaId) {
    var d = C.data, existing = C.unitPrices[pfaId];
    if (!d || (existing && !existing.error)) return;
    var pending = C.unitPrices[pfaId] = { pending: true };
    var url = API + '/standard-sale-price?pfaId=' + pfaId + '&to=' + encodeURIComponent(d.to) +
      (d.branchId ? '&branchId=' + d.branchId : '');
    var r = await App.get(url);
    if (C.data !== d || C.unitPrices[pfaId] !== pending) return;
    C.unitPrices[pfaId] = r.ok && r.data ? r.data : { error: true };
    document.querySelectorAll('#hf-p-cf .cf-unit-dl[data-cfpfa="' + pfaId + '"]').forEach(function (dl) {
      dl.innerHTML = unitDetails(pfaId, dl.dataset.unitCost === '' ? null : Number(dl.dataset.unitCost));
    });
  }
  function rowHtml(x, pre, colTxt) {
    var k = rowKey(x, pre), open = !!C.open[k], ws = x.warnings || [];
    var h = '<tr class="cf-r' + (open ? ' open' : '') + '" data-cfk="' + esc(k) + '">' +
      '<td class="cf-c-t"><button type="button" class="cf-rowbtn" aria-expanded="' + open + '">' + UI.icon('chevron-left') +
        '<span class="cf-tt"><b>' + esc(x.title) + '</b><small>' + esc(x.code) + '<span class="cf-ch-m"> · ' + esc(colTxt) + '</span></small></span></button>' +
        (ws.length ? '<span class="cf-wdot" title="' + esc(ws.join('\n')) + '">' + UI.icon('alert-triangle') + '<span class="sr-only">' + fa(ws.length) + ' هشدار</span></span>' : '') + '</td>' +
      '<td class="cf-c-ch"><span class="cf-chtag">' + esc(colTxt) + '</span></td>' +
      '<td class="n">' + moneyS(x.netSales) + '</td>' +
      '<td class="n">' + pctCell(x) + '</td></tr>';
    if (open) {
      h += '<tr class="cf-det"><td colspan="4"><dl class="cf-dl">' +
        dd('مقدار', fa2(x.quantity) + (x.unit ? ' <small class="cu">' + esc(x.unit) + '</small>' : '')) +
        dd('فروش خالص', moneyU(x.netSales)) +
        dd('بهای غذا', moneyU(x.foodCost)) +
        dd('هزینه بسته‌بندی', moneyU(x.packagingCost)) +
        dd('فودکاست بدون / با بسته‌بندی', (x.foodCostPct != null ? pct2(x.foodCostPct) : '—') + ' / ' + (x.foodCostPctWithPackaging != null ? pct2(x.foodCostPctWithPackaging) : '—')) +
        dd('روزهای پوشش‌دار', fa(x.coveredDays) + ' از ' + fa(x.salesDays)) +
        ((x.methods || []).length ? dd('روش‌های فروش', esc(x.methods.join('، '))) : '') +
        '</dl>' +
        '<dl class="cf-dl cf-unit-dl" data-cfpfa="' + x.pfaId + '" data-unit-cost="' + (x.unitFoodCost ?? '') + '">' +
        unitDetails(x.pfaId, x.unitFoodCost) + '</dl>' +
        (x.reason ? '<p class="cf-reason">' + esc(x.reason) + '</p>' : '') +
        (ws.length ? '<ul class="cf-rw">' + ws.map(function (m) { return '<li>' + UI.icon('alert-triangle') + esc(m) + '</li>'; }).join('') + '</ul>' : '') +
        '</td></tr>';
    }
    return h;
  }
  function renderRows() {
    var d = C.data;
    [].forEach.call(document.querySelectorAll('#hf-p-cf .cf-dishes th[data-cfcol]'), function (th) {
      var on = th.dataset.cfcol === C.sort.k;
      if (on) th.setAttribute('aria-sort', C.sort.dir < 0 ? 'descending' : 'ascending'); else th.removeAttribute('aria-sort');
      th.classList.toggle('cf-sorted', on);
    });
    var qq = norm($('#cf-q').value);
    var rows = d ? d.rows.filter(function (x) { return !qq || norm(x.title).indexOf(qq) >= 0 || norm(x.code).indexOf(qq) >= 0; }).sort(sorter) : [];
    var pages = Math.max(1, Math.ceil(rows.length / PAGE));
    if (C.page > pages) C.page = pages;
    var slice = rows.slice((C.page - 1) * PAGE, C.page * PAGE);
    $('#cf-count').textContent = d ? fa(rows.length) + ' ردیف' + (qq ? ' (از ' + fa(d.rows.length) + ')' : '') : '';
    $('#cf-body').innerHTML = !d ? '' : !rows.length
      ? '<tr><td colspan="4" class="muted cf-empty">' + (d.channel === NONE ? 'ردیف‌های «بدون کانال» در بخش پایین است.' : 'ردیفی نیست.') + '</td></tr>'
      : slice.map(function (x) { return rowHtml(x, 'r', x.channelLabel); }).join('');
    var pg = $('#cf-pager');
    pg.innerHTML = pages <= 1 ? ''
      : '<button type="button" class="btn ghost sm" data-cfpg="' + (C.page - 1) + '"' + (C.page <= 1 ? ' disabled' : '') + '>' + UI.icon('chevron-right') + 'قبلی</button>' +
        '<span class="muted">' + fa(C.page) + ' از ' + fa(pages) + '</span>' +
        '<button type="button" class="btn ghost sm" data-cfpg="' + (C.page + 1) + '"' + (C.page >= pages ? ' disabled' : '') + '>بعدی' + UI.icon('chevron-left') + '</button>';
  }
  function renderNoChannel() {
    var d = C.data, nr = d ? d.noChannelRows.slice().sort(sorter) : [], box = $('#cf-nobox');
    box.hidden = !nr.length;
    $('#cf-ncount').textContent = fa(nr.length);
    if (d && d.channel === NONE && nr.length) box.open = true;
    $('#cf-nbody').innerHTML = nr.map(function (x) { return rowHtml(x, 'n', (x.methods || []).join('، ')); }).join('');
  }

  /** کلیک کارت کانال: همان فیلتر کانال (منوی کشویی) را می‌گذارد و دوباره بار می‌کند؛ کلیک دوباره = همه */
  function pickChannel(key) {
    var cs = $('#cf-channel');
    if (key && !Array.prototype.some.call(cs.options, function (o) { return o.value === key; }))
      cs.insertAdjacentHTML('beforeend', '<option value="' + esc(key) + '">' + esc(chLabel(key)) + '</option>');
    cs.value = key || '';
    C.page = 1;
    autoLoad(true);
  }
  function toggleRow(e) {
    var tr = e.target.closest('tr.cf-r');
    if (!tr || e.target.closest('a')) return;
    var k = tr.dataset.cfk;
    if (C.open[k]) delete C.open[k];
    else {
      C.open[k] = true;
      loadUnitPrice(Number(k.slice(1, k.indexOf('|'))));
    }
    if (k.charAt(0) === 'n') renderNoChannel(); else renderRows();
    if (e.detail !== 0) return; // فقط برای صفحه‌کلید: فوکوس به همان ردیفِ دوباره ساخته‌شده برمی‌گردد
    var b = document.querySelector('#hf-p-cf tr.cf-r[data-cfk="' + (w.CSS && CSS.escape ? CSS.escape(k) : k) + '"] .cf-rowbtn');
    if (b) b.focus();
  }

  /** کار مدل ۲ در جریان را رها می‌کند: تایمر، شناسه و نوار پیشرفت؛ پاسخ‌های در راه هم نادیده (seq) */
  function stopJob() {
    clearTimeout(C.timer); C.timer = null; C.jobId = null; ++C.seq;
    clearTimeout(C.deb); C.deb = null; C.reqQs = null;
    $('#hf-p-cf').classList.remove('cf-busy');
    $('#cf-prog').hidden = true;
    $('#cf-m2run').disabled = false;
  }
  function setModel(m) {
    stopJob();
    C.model = m;
    [].forEach.call(document.querySelectorAll('#cf-model [data-cfmodel]'), function (b) { b.setAttribute('aria-pressed', String(+b.dataset.cfmodel === m)); });
    $('#cf-evalbox').hidden = m !== 2;
    $('#cf-m2run').hidden = m !== 2 || !canWrite();
    // نتیجه‌ی قبلی همین مدل با همین فیلترها فوراً نمایش داده می‌شود؛ وگرنه خودکار دریافت می‌شود
    var p = inputs(), hit = C.cache[m];
    if (hit && hit.qs === qsOf(p)) { UI.status($('#cf-status'), ''); C.reqQs = hit.qs; setData(hit.data, hit.qs); saveState(); return; }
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
      if (st.sort && /^(title|ch|net|pct)$/.test(st.sort.k)) C.sort = { k: st.sort.k, dir: st.sort.dir > 0 ? 1 : -1 };
      if (st.pack) setPack(true);
    }
    $('#cf-m2run').addEventListener('click', runModel2);
    $('#cf-xls').addEventListener('click', function () {
      if (C.lastQs && C.data) App.download(API + '/excel?' + C.lastQs + '&packaging=' + (C.pack ? 'true' : 'false'),
        'hifo-channel-food-cost-model' + C.data.model + '-' + C.data.from + '-' + C.data.to + (C.data.model === 2 && C.data.evalDate ? '-eval-' + C.data.evalDate : '') + '.xlsx');
    });
    $('#cf-model').addEventListener('click', function (e) { var b = e.target.closest('[data-cfmodel]'); if (b) setModel(+b.dataset.cfmodel); });
    $('#cf-pack').addEventListener('click', function (e) { var b = e.target.closest('[data-cfpack]'); if (b) setPack(b.dataset.cfpack === '1'); });
    // تاریخ‌ها: تایپ با کمی تأخیر، انتخاب از تقویم/خروج از فیلد فوری
    ['#cf-from', '#cf-to', '#cf-eval'].forEach(function (s) {
      var el = $(s);
      el.addEventListener('input', debounced);
      el.addEventListener('change', function () { autoLoad(true); });
      el.addEventListener('blur', function () { if (C.deb) autoLoad(true); });
    });
    $('#cf-rng').addEventListener('change', function () {
      var k = this.value; if (!k) return;
      var r = J.jRange(k); J.setJ($('#cf-from'), r[0]); J.setJ($('#cf-to'), r[1]);
      this.value = '';
      autoLoad(true);
    });
    $('#cf-wchip').addEventListener('click', function () {
      var open = this.getAttribute('aria-expanded') !== 'true';
      this.setAttribute('aria-expanded', String(open));
      $('#cf-warns').hidden = !open;
    });
    $('#cf-cards').addEventListener('click', function (e) {
      var b = e.target.closest('[data-cfch]'); if (!b) return;
      pickChannel(b.getAttribute('aria-pressed') === 'true' ? '' : b.dataset.cfch);
    });
    $('#cf-all').addEventListener('click', function () { if ($('#cf-channel').value) pickChannel(''); });
    $('#hf-p-cf .cf-dishes thead').addEventListener('click', function (e) {
      var b = e.target.closest('[data-cfsort]'); if (!b) return;
      var k = b.dataset.cfsort;
      C.sort = C.sort.k === k ? { k: k, dir: -C.sort.dir } : { k: k, dir: k === 'title' || k === 'ch' ? 1 : -1 };
      C.page = 1; saveState(); renderRows(); renderNoChannel();
    });
    $('#cf-body').addEventListener('click', toggleRow);
    $('#cf-nbody').addEventListener('click', toggleRow);
    $('#cf-q').addEventListener('input', function () { C.page = 1; renderRows(); });
    $('#cf-pager').addEventListener('click', function (e) { var b = e.target.closest('[data-cfpg]'); if (b && !b.disabled) { C.page = +b.dataset.cfpg; renderRows(); } });
    $('#cf-channel').addEventListener('change', function () { autoLoad(true); });
    $('#cf-branch').addEventListener('change', function () { autoLoad(true); });
    // تغییر برند: منوی برند دیگر پاک می‌شود و فهرست منو همان برند را نشان می‌دهد
    $('#cf-brand').addEventListener('change', function () { menuOptions(); autoLoad(true); });
    $('#cf-menu').addEventListener('change', function () { autoLoad(true); });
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
