/* ماژول «محاسبات بهای تمام‌شده» (پیش‌تر «بهای تمام‌شده HIFO»؛ #v-hifo) — فقط از api/hifo. صفحه‌ی اول کارت بخش‌هاست (#hf-home)، و هشت تب:
   قیمت مواد اولیه، بهای تمام‌شده محصولات، اجراهای ذخیره‌شده، فودکاست ٪ (سپیدز)، برند و منو، فودکاست ٪ — مدل دوم، فودکاست به تفکیک کانال.
   Admin/Finance: محاسبه، ذخیره و اکسل؛ Viewer: فقط اجراهای ذخیره‌شده. app.js با show('hifo', tab) → HifoView.open({..., tab}) صدا می‌زند (#hifo یا #hifo/<tab>). */
(function (w) {
  'use strict';
  var $ = App.$, $$ = App.$$, fa = App.fa, fa2 = App.fa2, esc = App.esc, toast = App.toast;
  var PAGE = 50;
  var KIND = { raw: 'ماده اولیه', semi: 'نیمه‌ساخته', final: 'نهایی', cycle: 'حلقه' };
  var SRC = { last: 'آخرین قیمت خرید', avg: 'میانگین متحرک', last3: 'میانگین ۳ خرید آخر', bom: 'BOM', zero: 'بی‌هزینه' };
  var H = {
    inited: false, role: null, currency: 'ریال', today: null,
    mode: null,          // 'run' (محاسبه‌ی در حافظه) | 'saved' (اجرای ذخیره‌شده)
    runId: null, savedId: null, date: null, rows: null, meta: null,
    running: false, timer: null, tab: 'raw', page: { raw: 1, prod: 1 }, saved: null
  };

  function canWrite() { return H.role === 'Admin' || H.role === 'Finance'; }
  function cur() { return H.currency || 'ریال'; }
  /* مثل اکسل: به واحد پول نمایش، گرد به عدد صحیح */
  function inCur(n) { return n == null ? n : Math.round(cur() === 'تومان' ? n / 10 : n); }
  function moneyU(n) { return n == null || isNaN(n) ? '—' : fa(inCur(n)) + '<small class="cu">' + esc(cur()) + '</small>'; }
  function norm(s) { return String(s || '').replace(/ي/g, 'ی').replace(/ك/g, 'ک').toLowerCase().trim(); }
  function dtFa(s) {
    if (!s) return '';
    var d = new Date(/Z$|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z');
    if (isNaN(d)) return '';
    return d.toLocaleString('fa-IR', { timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' });
  }
  function winTag(src) {
    if (!src || src === 'bom') return src === 'bom' ? '<span class="hf-win bom">BOM</span>' : '<span class="hf-win none">بدون قیمت</span>';
    return '<span class="hf-win ' + esc(src) + '">' + esc(SRC[src] || src) + '</span>';
  }
  function warnHtml(r) {
    var ws = r.warnings || [];
    if (!ws.length) return '';
    var head = r.incomplete ? (r.isProduct ? 'برخی اجزا قیمت HIFO ندارند' : 'قیمت HIFO ندارد') : ws[0];
    return '<div class="warn" title="' + esc(ws.join('\n')) + '">' + esc(head) + (ws.length > 1 ? ' (+' + fa(ws.length - 1) + ' هشدار)' : '') + '</div>';
  }

  /* ---------- ردلاین فودکاست برند (اختیاری؛ بدون ردلاین = رنگ‌بندی ثابت ۳۰/۴۰) ---------- */
  // همان پیام‌های سرور (HifoBrandMenuService.RedlineRangeMessage / RedlineDecimalsMessage)
  var RL_MSG = 'ردلاین باید بین ۰ و ۱۰۰ باشد (بیشتر از ۰ و حداکثر ۱۰۰).';
  var RL_DEC_MSG = 'ردلاین حداکثر ۲ رقم اعشار دارد.';
  /** متن کاربر → {empty:true} | {value:n} | {error:msg}؛ ارقام فارسی/عربی و ممیز «٫» پذیرفته می‌شوند («.5» و «32.» هم). */
  function rlParse(s) {
    var t = String(s == null ? '' : s).trim()
      .replace(/[۰-۹]/g, function (c) { return '۰۱۲۳۴۵۶۷۸۹'.indexOf(c); })
      .replace(/[٠-٩]/g, function (c) { return '٠١٢٣٤٥٦٧٨٩'.indexOf(c); })
      .replace(/[٫]/g, '.').replace(/[٪%]/g, '').trim();
    if (!t) return { empty: true };
    if (!/^(\d+\.?\d*|\.\d+)$/.test(t)) return { error: RL_MSG };
    var v = parseFloat(t);
    if (!(v > 0 && v <= 100)) return { error: RL_MSG };
    var dot = t.indexOf('.');
    if (dot >= 0 && t.length - dot - 1 > 2) return { error: RL_DEC_MSG };
    return { value: v };
  }
  function rlTxt(v) { return Number(v).toLocaleString('fa-IR', { maximumFractionDigits: 2 }) + '٪'; }
  /** کلاس رنگ فودکاست: با ردلاین → بالاتر قرمز (در دقت نمایش، یک رقم اعشار)، وگرنه سبز؛ بدون ردلاین → ۳۰/۴۰ */
  function fcCls(p, rl) {
    if (rl != null) return Math.round(p * 10) / 10 > rl ? 'hi over' : 'lo';
    return p <= 30 ? 'lo' : p <= 40 ? 'mid' : 'hi';
  }
  /**
   * نمودار ستونی «فودکاست ٪ برندها»: یک ستون برای هر برند و ردلاین هر برند خط‌چین قرمز روی همان ستون.
   * pre = پیشوند شناسه‌ها (bm / m2): #pre-chartbox، #pre-chart، #pre-chlegend.
   */
  function brandFcChart(pre, brands, pctFmt) {
    var box = $('#' + pre + '-chartbox'), host = $('#' + pre + '-chart'), leg = $('#' + pre + '-chlegend');
    if (!box) return;
    var rows = (brands || []).filter(function (b) { return b.foodCostPct != null || b.foodCostRedlinePct != null; });
    if (!rows.length) { box.hidden = true; host.innerHTML = ''; leg.innerHTML = ''; return; }
    box.hidden = false;
    var anyRl = rows.some(function (b) { return b.foodCostRedlinePct != null; });
    UI.comboChart(host, {
      labels: rows.map(function (b) { return b.title; }), unit: '٪', height: 240,
      bars: [{ name: 'فودکاست ٪', color: 'var(--chart-1)', values: rows.map(function (b) { return b.foodCostPct; }) }],
      refLines: rows.map(function (b, i) { return b.foodCostRedlinePct == null ? null : { value: b.foodCostRedlinePct, index: i, label: 'ردلاین' }; }).filter(Boolean),
      tip: function (i) {
        var b = rows[i], rl = b.foodCostRedlinePct, over = rl != null && b.foodCostPct != null && b.foodCostPct > rl;
        return '<div>' + esc(b.title) + '</div>' +
          '<div><i style="background:var(--chart-1)"></i>فودکاست: <b>' + (b.foodCostPct != null ? esc(pctFmt(b.foodCostPct)) : '—') + '</b></div>' +
          '<div><i style="background:var(--danger-chart,#FF4A55)"></i>ردلاین: <b>' + (rl != null ? esc(rlTxt(rl)) : 'تعریف نشده') + '</b></div>' +
          (over ? '<div class="tip-sub">بالاتر از ردلاین</div>' : '');
      },
      ariaPoint: function (i) {
        var b = rows[i];
        return b.title + ': فودکاست ' + (b.foodCostPct != null ? pctFmt(b.foodCostPct) : 'ندارد') + (b.foodCostRedlinePct != null ? '، ردلاین ' + rlTxt(b.foodCostRedlinePct) : '');
      },
      ariaLabel: 'فودکاست ٪ هر برند با ردلاین فودکاست آن برند (خط‌چین قرمز)'
    });
    leg.innerHTML = '<span style="--c:var(--chart-1)">فودکاست ٪ برند</span>' +
      (anyRl ? '<span class="rl">ردلاین فودکاست برند (خط‌چین قرمز)</span>' : '<span class="muted">هیچ برندی ردلاین ندارد؛ ردلاین را در «برند و منو» با مداد برند تنظیم کنید.</span>');
  }

  /* ---------- نقش و ابزار ---------- */
  function applyRole() {
    $$('#v-hifo [data-hfw]').forEach(function (el) { el.hidden = !canWrite(); });
    // فودکاست: دریافت و اکسل برای Admin/Finance؛ اتصال کالاها فقط Admin
    $$('#v-hifo [data-fcw]').forEach(function (el) { el.hidden = !canWrite(); });
    $$('#v-hifo [data-fca]').forEach(function (el) { el.hidden = H.role !== 'Admin'; });
    // برند و منو: تعریف، تخصیص و اکسل برای Admin/Finance؛ Viewer فقط مشاهده
    $$('#v-hifo [data-bmw]').forEach(function (el) { el.hidden = !canWrite(); });
    // مدل دوم: «محاسبه» و اکسل برای Admin/Finance؛ Viewer فقط نتیجه‌ی محاسبه‌شده را می‌بیند
    $$('#v-hifo [data-m2w]').forEach(function (el) { el.hidden = !canWrite(); });
    // فودکاست به تفکیک کانال: «محاسبه‌ی مدل ۲» و اکسل برای Admin/Finance؛ Viewer فقط گزارش
    $$('#v-hifo [data-cfw]').forEach(function (el) { el.hidden = !canWrite(); });
    // HIFO بازه‌ای: روزها خودکار ذخیره می‌شوند؛ «ذخیره»ی یک روز در حالت بازه پنهان
    if (HR.mode === 'range') $('#hf-save').hidden = true;
  }
  function setActions() {
    var has = !!(H.rows && (H.mode === 'run' ? H.runId : H.savedId));
    $('#hf-save').disabled = !(H.mode === 'run' && has && !H.running && !(H.meta && H.meta.saved));
    $('#hf-xls').disabled = !has || H.running;
  }
  function srcLine() {
    var el = $('#hf-src');
    if (!H.rows) { el.textContent = H.running ? 'در حال محاسبه…' : (canWrite() ? 'هنوز محاسبه‌ای نشده؛ تاریخ را انتخاب و «محاسبه» را بزنید، یا یک اجرای ذخیره‌شده را باز کنید.' : 'یک اجرای ذخیره‌شده را از تب «اجراهای ذخیره‌شده» باز کنید.'); return; }
    var m = H.meta || {};
    var t = (H.mode === 'saved' ? 'اجرای ذخیره‌شده‌ی ' : 'محاسبه‌ی ') + J.isoToJ(H.date) +
      (m.facilityTitle ? ' — انبار مبنا: ' + m.facilityTitle : '') +
      (H.mode === 'saved' && m.savedBy ? ' — ذخیره: ' + m.savedBy + (m.savedAt ? '، ' + dtFa(m.savedAt) : '') : '') +
      (H.mode === 'run' ? (m.saved ? ' — ذخیره شد' : ' — هنوز ذخیره نشده') : '');
    el.textContent = t;
  }

  /* ---------- تب‌ها ---------- */
  // ترتیب تب‌ها = ترتیب کارت‌های صفحه‌ی اول؛ 'home' = صفحه‌ی اول (کارت بخش‌ها)
  var TABS = ['raw', 'prod', 'saved', 'fc', 'bm', 'm2', 'cf', 'fcc'];
  /** تبی که وجود دارد و برای این نقش پنهان نیست */
  function tabOk(tab) { var b = TABS.indexOf(tab) >= 0 && $('#hf-t-' + tab); return !!b && !b.hidden; }
  /** نشانی #hifo یا #hifo/<tab> تا تازه‌سازی روی همان بخش بماند (فقط وقتی همین صفحه باز است؛ بدون ردیف تازه در تاریخچه) */
  function syncHash(tab) {
    if (!$('#v-hifo').classList.contains('on') || !w.history || !w.history.replaceState) return;
    var h = tab === 'home' ? '#hifo' : '#hifo/' + tab;
    if (w.location.hash !== h) w.history.replaceState(w.history.state, '', h);
  }
  /** صفحه‌ی اول: کارت هر تب، مگر تبش برای نقش پنهان باشد */
  function homeCards() {
    $$('#hf-home [data-hfcard]').forEach(function (c) { c.hidden = !tabOk(c.dataset.hfcard); });
  }
  function setTab(tab) {
    if (tab !== 'home' && !tabOk(tab)) tab = 'home';
    H.tab = tab;
    var home = tab === 'home';
    $('#v-hifo').classList.toggle('home-mode', home);
    $('#hf-home').hidden = !home;
    if (home) homeCards();
    syncHash(tab);
    $$('#hf-tabs [data-hftab]').forEach(function (b) { b.setAttribute('aria-selected', String(b.dataset.hftab === tab)); });
    $('#hf-p-raw').hidden = tab !== 'raw';
    $('#hf-p-prod').hidden = tab !== 'prod';
    $('#hf-p-saved').hidden = tab !== 'saved';
    $('#hf-p-fc').hidden = tab !== 'fc';
    $('#hf-p-bm').hidden = tab !== 'bm';
    $('#hf-p-m2').hidden = tab !== 'm2';
    $('#hf-p-cf').hidden = tab !== 'cf';
    $('#hf-p-fcc').hidden = tab !== 'fcc';
    // تب‌های فودکاست، برند و منو، مدل دوم و کانال از اجرای جاری مستقل‌اند: کارت محاسبه، KPIها و دکمه‌های ذخیره/اکسل اجرا پنهان
    $('#v-hifo').classList.toggle('fc-mode', tab === 'fc' || tab === 'bm' || tab === 'm2' || tab === 'cf' || tab === 'fcc');
    if (tab === 'saved') loadSaved();
    if (tab === 'fc') FC.open();
    if (tab === 'bm') BM.open();
    if (tab === 'm2') M2.open();
    // فودکاست به تفکیک کانال (js/chfc.js)
    if (tab === 'cf' && w.ChannelFoodCostView) { applyRole(); w.ChannelFoodCostView.open({ role: H.role, currency: H.currency, today: H.today }); }
    else if (w.ChannelFoodCostView) w.ChannelFoodCostView.leave();
    // تحلیل تغییر فودکاست (js/fc-change.js)
    if (tab === 'fcc' && w.FoodCostChangeView) w.FoodCostChangeView.open({ role: H.role, currency: H.currency, today: H.today });
    else if (w.FoodCostChangeView) w.FoodCostChangeView.leave();
  }

  /* ---------- KPI و جدول‌ها ---------- */
  function kpis() {
    var rows = H.rows;
    var raw = rows ? rows.filter(function (r) { return !r.isProduct; }) : null;
    var prod = rows ? rows.filter(function (r) { return r.isProduct; }) : null;
    var by = function (s) { return raw ? raw.filter(function (r) { return r.hifoSource === s; }).length : 0; };
    UI.kpis($('#hf-kpis'), [
      { label: 'مواد اولیه', value: raw ? fa(raw.length) : '—', hint: H.date && rows ? 'تاریخ مبنا ' + J.isoToJ(H.date) : (H.running ? 'در حال محاسبه…' : ''), icon: 'leaf', accent: true },
      { label: 'برنده‌ها', value: raw ? fa(by('last')) + ' / ' + fa(by('avg')) + ' / ' + fa(by('last3')) : '—', hint: 'آخرین خرید / میانگین متحرک / ۳ خرید آخر', icon: 'trophy' },
      { label: 'نیمه‌ساخته / نهایی', value: prod ? fa(prod.filter(function (r) { return r.kind === 'semi'; }).length) + ' / ' + fa(prod.filter(function (r) { return r.kind === 'final'; }).length) : '—', icon: 'package' },
      { label: 'ناقص', value: rows ? fa(rows.filter(function (r) { return r.incomplete; }).length) : '—', hint: 'ردیف بی‌قیمت یا با جزء بی‌قیمت', icon: 'alert-triangle' }
    ]);
  }
  function pager(host, total, key) {
    var pages = Math.max(1, Math.ceil(total / PAGE));
    if (H.page[key] > pages) H.page[key] = pages;
    var p = H.page[key];
    if (pages <= 1) { host.innerHTML = total ? '<span class="muted">' + fa(total) + ' ردیف</span>' : ''; return; }
    host.innerHTML = '<button type="button" class="btn ghost sm" data-hfpg="' + key + '" data-to="' + (p - 1) + '"' + (p <= 1 ? ' disabled' : '') + '>' + UI.icon('chevron-right') + 'قبلی</button>' +
      '<span class="muted">صفحه‌ی ' + fa(p) + ' از ' + fa(pages) + ' — ' + fa(total) + ' ردیف</span>' +
      '<button type="button" class="btn ghost sm" data-hfpg="' + key + '" data-to="' + (p + 1) + '"' + (p >= pages ? ' disabled' : '') + '>بعدی' + UI.icon('chevron-left') + '</button>';
  }
  function slice(list, key) { var p = H.page[key]; return list.slice((p - 1) * PAGE, p * PAGE); }
  /* فیلتر چندانتخابی برنده: مقادیر تیک‌خورده + خلاصه‌ی روی دکمه */
  function winChecked() {
    return $$('#hf-rwin input[type=checkbox]').filter(function (c) { return c.checked; }).map(function (c) { return c.value; });
  }
  function winSummary() {
    var on = $$('#hf-rwin input[type=checkbox]').filter(function (c) { return c.checked; });
    $('#hf-rwin-sum').textContent = !on.length ? 'همه‌ی برنده‌ها'
      : on.length === 1 ? on[0].parentNode.textContent.trim() : fa(on.length) + ' مورد انتخاب‌شده';
  }
  function renderRaw() {
    var body = $('#hf-rbody');
    if (H.running && !H.rows) return UI.skeleton(body, 8, 6);
    body.removeAttribute('aria-busy');
    var q = norm($('#hf-rq').value), wins = winChecked();
    var list = (H.rows || []).filter(function (r) {
      if (r.isProduct) return false;
      if (q && (norm(r.title) + ' ' + norm(r.code)).indexOf(q) < 0) return false;
      // هیچ تیکی = همه؛ چند تیک = ردیفی که با هر کدام جور باشد
      return !wins.length || wins.some(function (w) {
        if (w === 'none') return r.hifoPrice == null;
        if (w === 'warn') return (r.warnings || []).length > 0;
        return r.hifoSource === w;
      });
    });
    body.innerHTML = slice(list, 'raw').map(function (r) {
      var c = function (key, v) { return '<td class="n' + (r.hifoSource === key ? ' hf-chosen' : '') + '">' + moneyU(v) + '</td>'; };
      var l3 = r.last3Price == null ? '—' : moneyU(r.last3Price) + (r.last3Count ? '<small class="hf-cnt">' + fa(r.last3Count) + ' خرید</small>' : '');
      return '<tr class="click" data-hfrow="' + r.pfaId + '"><td>' + esc(r.code) + '</td><td><b>' + esc(r.title) + '</b>' + warnHtml(r) + '</td><td>' + esc(r.unit) + '</td>' +
        c('last', r.lastPrice) + c('avg', r.avgPrice) + '<td class="n' + (r.hifoSource === 'last3' ? ' hf-chosen' : '') + '">' + l3 + '</td>' +
        '<td class="n"><b>' + moneyU(r.hifoPrice) + '</b></td><td>' + winTag(r.hifoSource) + '</td></tr>';
    }).join('') || (H.rows
      ? UI.emptyRow(8, { icon: 'filter', title: 'موردی با این فیلتر نیست', hint: 'جستجو یا فیلتر را تغییر دهید.' })
      : UI.emptyRow(8, { icon: 'stack-2', title: 'هنوز نتیجه‌ای نیست', hint: canWrite() ? 'تاریخ مبنا را انتخاب و «محاسبه» را بزنید.' : 'یک اجرای ذخیره‌شده را باز کنید.' }));
    pager($('#hf-rpager'), list.length, 'raw');
    $('#hf-rcur').textContent = 'مبالغ به ' + cur() + ' و به ازای واحد پایه‌ی کالا';
  }
  function renderProd() {
    var body = $('#hf-pbody');
    if (H.running && !H.rows) return UI.skeleton(body, 8, 6);
    body.removeAttribute('aria-busy');
    var q = norm($('#hf-pq').value), k = $('#hf-pkind').value;
    var list = (H.rows || []).filter(function (r) {
      if (!r.isProduct) return false;
      if (q && (norm(r.title) + ' ' + norm(r.code)).indexOf(q) < 0) return false;
      if (k === 'incomplete') return r.incomplete;
      return k === 'all' || r.kind === k;
    });
    body.innerHTML = slice(list, 'prod').map(function (r) {
      return '<tr class="click" data-hfrow="' + r.pfaId + '"><td>' + esc(r.code) + '</td><td><b>' + esc(r.title) + '</b>' + warnHtml(r) + '</td>' +
        '<td><span class="tag ' + esc(r.kind) + '">' + esc(KIND[r.kind] || r.kind) + '</span></td><td>' + esc(r.unit) + '</td>' +
        '<td class="n hf-chosen"><b>' + moneyU(r.hifoPrice) + '</b>' + (r.incomplete ? '<span class="inc-tag">ناقص</span>' : '') + '</td>' +
        '<td class="n">' + moneyU(r.lastPrice) + '</td><td class="n">' + moneyU(r.avgPrice) + '</td>' +
        '<td><button type="button" class="btn ghost sm">' + UI.icon('list-details') + 'درخت BOM</button></td></tr>';
    }).join('') || (H.rows
      ? UI.emptyRow(8, { icon: 'filter', title: 'موردی با این فیلتر نیست', hint: 'جستجو یا نوع محصول را تغییر دهید.' })
      : UI.emptyRow(8, { icon: 'stack-2', title: 'هنوز نتیجه‌ای نیست', hint: canWrite() ? 'تاریخ مبنا را انتخاب و «محاسبه» را بزنید.' : 'یک اجرای ذخیره‌شده را باز کنید.' }));
    pager($('#hf-ppager'), list.length, 'prod');
    $('#hf-pcur').textContent = 'HIFO = Σ مقدار × HIFO جزء، تا مواد اولیه؛ آخرین قیمت و میانگین فقط برای مقایسه';
  }
  function render() { kpis(); renderRaw(); renderProd(); srcLine(); setActions(); }

  /* ---------- محاسبه ---------- */
  async function run() {
    var dateISO = J.jval($('#hf-date'));
    if (!dateISO) return toast('تاریخ را به شکل ۱۴۰۵/۰۷/۱۱ وارد کنید', 1);
    $('#hf-run').disabled = true;
    $('#hf-prog').hidden = false; $('#hf-prog b').style.width = '3%';
    $('#hf-runwarn').hidden = true;
    UI.status($('#hf-status'), 'در حال شروع محاسبه…');
    var r = await App.post('/api/hifo/runs', { date: dateISO });
    if (!r.ok) {
      $('#hf-run').disabled = false; $('#hf-prog').hidden = true;
      var m = (r.data && r.data.message) || 'شروع محاسبه ناموفق بود.';
      UI.status($('#hf-status'), m, 'err'); return toast(m, 1);
    }
    H.mode = 'run'; H.runId = r.data.id; H.savedId = null; H.date = dateISO; H.rows = null; H.meta = null; H.running = true;
    H.page = { raw: 1, prod: 1 };
    if (H.tab === 'saved') setTab('raw');
    render();
    poll();
  }
  async function poll() {
    clearTimeout(H.timer);
    var id = H.runId;
    var r = await App.get('/api/hifo/runs/' + id);
    if (id !== H.runId || H.mode !== 'run') return;
    if (!r.ok && (r.status === 0 || r.status >= 500)) {
      UI.status($('#hf-status'), 'ارتباط با سرور قطع شد؛ تلاش دوباره…');
      H.timer = setTimeout(poll, 2000); return;
    }
    if (!r.ok) {
      H.running = false; $('#hf-run').disabled = false; $('#hf-prog').hidden = true; render();
      var m = (r.data && r.data.message) || 'وضعیت محاسبه دریافت نشد.';
      UI.status($('#hf-status'), m, 'err'); return toast(m, 1);
    }
    var s = r.data;
    if (s.status === 'Running') {
      $('#hf-prog b').style.width = (s.total > 0 ? 5 + 90 * s.done / s.total : 4) + '%';
      UI.status($('#hf-status'), s.message + (s.total > 0 ? ' — ' + fa(s.done) + ' از ' + fa(s.total) : ''));
      H.timer = setTimeout(poll, 1000); return;
    }
    H.running = false; $('#hf-run').disabled = false;
    $('#hf-prog b').style.width = '100%'; setTimeout(function () { $('#hf-prog').hidden = true; }, 500);
    if (s.status === 'Failed') { render(); UI.status($('#hf-status'), s.message, 'err'); return toast(s.message, 1); }
    H.rows = s.rows || [];
    H.meta = { facilityTitle: s.facilityTitle, periodTitle: s.periodTitle, saved: s.saved };
    render();
    UI.status($('#hf-status'), s.message + ' برای نگه‌داشتن، «ذخیره» را بزنید.' + (s.savedExists ? ' (برای این روز قبلاً اجرای HIFO ذخیره شده است.)' : ''));
    var rw = s.runWarnings || [];
    $('#hf-runwarn').innerHTML = rw.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
    $('#hf-runwarn').hidden = !rw.length;
  }
  async function save(replace) {
    if (H.mode !== 'run' || !H.runId) return;
    var btn = $('#hf-save'); btn.disabled = true;
    var r = await App.post('/api/hifo/runs/' + H.runId + '/save', { replace: !!replace });
    setActions();
    if (r.status === 409 && r.data && r.data.needsConfirm) {
      var ok = await UI.confirm({
        title: 'جایگزینی اجرای ذخیره‌شده',
        message: 'برای ' + J.isoToJ(H.date) + ' قبلاً اجرای HIFO ذخیره شده. جایگزین شود؟',
        confirmText: 'جایگزین شود', cancelText: 'انصراف', danger: true, icon: 'refresh'
      });
      if (ok) return save(true);
      return;
    }
    if (!r.ok) return toast((r.data && r.data.message) || 'ذخیره ناموفق بود.', 1);
    if (H.meta) H.meta.saved = true;
    H.saved = null; srcLine(); setActions(); // ذخیره‌شده: دکمه غیرفعال تا کلیک دوباره جایگزینی ذخیره‌ی خود کاربر را نپرسد
    toast('اجرای HIFO ' + J.isoToJ(H.date) + ' ذخیره شد (' + fa(r.data.items) + ' ردیف)');
  }
  function excel() {
    if (H.mode === 'run' && H.runId) return App.download('/api/hifo/runs/' + H.runId + '/excel', 'hifo.xlsx');
    if (H.mode === 'saved' && H.savedId) return App.download('/api/hifo/saved/' + H.savedId + '/excel', 'hifo.xlsx');
  }

  /* ---------- اجراهای ذخیره‌شده ---------- */
  async function loadSaved() {
    var body = $('#hf-sbody');
    UI.skeleton(body, 7, 3);
    var r = await App.get('/api/hifo/saved');
    body.removeAttribute('aria-busy');
    if (!r.ok) { body.innerHTML = UI.emptyRow(7, { icon: 'alert-circle', title: 'فهرست دریافت نشد', hint: (r.data && r.data.message) || '' }); return; }
    H.saved = r.data || [];
    body.innerHTML = H.saved.map(function (s) {
      return '<tr><td><b>' + esc(J.isoToJ(s.date)) + '</b></td><td>' + esc(s.facilityTitle || '—') + '</td>' +
        '<td class="n">' + fa(s.rawCount) + '</td><td class="n">' + fa(s.productCount) + '</td><td class="n">' + (s.incompleteCount ? '<span class="inc-tag">' + fa(s.incompleteCount) + '</span>' : fa(0)) + '</td>' +
        '<td>' + esc(s.savedBy || '') + '<div class="muted">' + esc(dtFa(s.savedAt)) + '</div></td>' +
        '<td class="hf-sact"><button type="button" class="btn soft sm" data-hfopen="' + s.id + '">' + UI.icon('eye') + 'باز کردن</button>' +
        (canWrite() ? '<button type="button" class="btn ghost sm" data-hfsx="' + s.id + '" data-date="' + esc(s.date) + '">' + UI.icon('file-spreadsheet') + 'اکسل</button>' : '') + '</td></tr>';
    }).join('') || UI.emptyRow(7, { icon: 'archive', title: 'هنوز اجرایی ذخیره نشده', hint: canWrite() ? 'بعد از «محاسبه»، «ذخیره» را بزنید.' : '' });
  }
  async function openSaved(id) {
    clearTimeout(H.timer);
    var r = await App.get('/api/hifo/saved/' + id);
    if (!r.ok || !r.data) return toast((r.data && r.data.message) || 'اجرای ذخیره‌شده دریافت نشد.', 1);
    var d = r.data;
    H.mode = 'saved'; H.savedId = d.id; H.runId = null; H.running = false; H.date = d.date; H.rows = d.rows || [];
    H.meta = { facilityTitle: d.facilityTitle, periodTitle: d.periodTitle, savedBy: d.savedBy, savedAt: d.savedAt };
    H.page = { raw: 1, prod: 1 };
    if (canWrite()) { $('#hf-run').disabled = false; $('#hf-prog').hidden = true; UI.status($('#hf-status'), ''); }
    var rw = d.runWarnings || [];
    $('#hf-runwarn').innerHTML = rw.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
    $('#hf-runwarn').hidden = !rw.length || !canWrite();
    setTab('raw');
    render();
  }

  /* ---------- HIFO بازه‌ای (api/hifo/range) ----------
     هر روزِ بازه روی سرور جدا محاسبه و ذخیره می‌شود؛ این بخش فقط شروع/توقف، پیشرفت و باز کردن روزهای ذخیره‌شده است.
     حالت «روز» (run/poll/save) دست‌نخورده. */
  var HR = { mode: 'day', id: null, timer: null, running: false, autoOpened: null };
  var HR_LABEL = { pending: 'در صف', running: 'در حال محاسبه', saved: 'ذخیره شد', skipped: 'رد شد (ذخیره‌شده)', failed: 'ناموفق', cancelled: 'لغو شد' };
  function hfrIsoAdd(iso, days) { var d = new Date(iso + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + days); return d.toISOString().slice(0, 10); }
  function hfModeSet(mode) {
    HR.mode = mode === 'range' ? 'range' : 'day';
    $$('#hf-mode [data-hfmode]').forEach(function (b) { b.setAttribute('aria-selected', String(b.dataset.hfmode === HR.mode)); });
    $('#hf-single').hidden = HR.mode !== 'day';
    $('#hf-range').hidden = HR.mode !== 'range';
    // در حالت بازه روزها خودکار ذخیره می‌شوند؛ «ذخیره»ی یک روز معنا ندارد
    $('#hf-save').hidden = HR.mode === 'range' || !canWrite();
  }
  function hfrPressed() {
    $$('#hfr-days [data-hfrday]').forEach(function (b) { b.setAttribute('aria-pressed', String(H.mode === 'saved' && String(H.savedId) === b.dataset.hfrday)); });
  }
  async function hfrOpenDay(id) {
    await openSaved(id);
    hfrPressed();
  }
  async function hfrStart() {
    var f = J.jval($('#hfr-from')), t = J.jval($('#hfr-to'));
    if (!f || !t) return toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1);
    var recompute = $('#hfr-recompute').checked;
    if (recompute) {
      var ok = await UI.confirm({
        title: 'محاسبه‌ی مجدد روزهای ذخیره‌شده',
        message: 'اجرای HIFO ذخیره‌شده‌ی روزهای این بازه دوباره محاسبه و جایگزین می‌شود. ادامه؟',
        confirmText: 'ادامه', cancelText: 'انصراف', danger: true, icon: 'refresh'
      });
      if (!ok) return;
    }
    $('#hfr-start').disabled = true;
    UI.status($('#hfr-status'), 'در حال شروع…');
    var r = await App.post('/api/hifo/range', { from: f, to: t, recompute: recompute });
    if (!r.ok || !r.data) {
      $('#hfr-start').disabled = false;
      var m = (r.data && r.data.message) || 'شروع HIFO بازه‌ای ناموفق بود.';
      UI.status($('#hfr-status'), m, 'err'); return toast(m, 1);
    }
    if (r.data.alreadyRunning) {
      toast('یک HIFO بازه‌ای دیگر در جریان است؛ پیشرفت همان نمایش داده می‌شود.', 1);
      // ورودی‌ها همان کار در جریان را نشان دهند، نه بازه‌ی واردشده
      J.setJ($('#hfr-from'), r.data.from); J.setJ($('#hfr-to'), r.data.to);
      $('#hfr-recompute').checked = !!r.data.recompute;
    }
    hfrShow(r.data);
  }
  async function hfrStop() {
    if (!HR.id) return;
    $('#hfr-stop').disabled = true;
    var r = await App.post('/api/hifo/range/' + HR.id + '/cancel', {});
    if (!r.ok) { $('#hfr-stop').disabled = false; return toast((r.data && r.data.message) || 'توقف ناموفق بود.', 1); }
    hfrShow(r.data);
  }
  async function hfrPoll() {
    clearTimeout(HR.timer);
    var id = HR.id; if (!id) return;
    var r = await App.get('/api/hifo/range/' + id);
    if (id !== HR.id) return;
    if (!r.ok && (r.status === 0 || r.status >= 500)) {
      UI.status($('#hfr-status'), 'ارتباط با سرور قطع شد؛ تلاش دوباره…');
      HR.timer = setTimeout(hfrPoll, 2000); return;
    }
    if (!r.ok || !r.data) {
      HR.id = null; HR.running = false;
      $('#hfr-start').disabled = false; $('#hfr-stop').hidden = true; $('#hfr-prog').hidden = true; $('#hfr-dayprog').hidden = true;
      return UI.status($('#hfr-status'), (r.data && r.data.message) || 'وضعیت HIFO بازه‌ای دریافت نشد.', 'err');
    }
    hfrShow(r.data);
  }
  function hfrShow(j) {
    clearTimeout(HR.timer);
    var wasRunning = HR.running;
    HR.id = j.id;
    var running = j.state === 'running', days = j.days || [];
    HR.running = running;
    $('#hfr-start').disabled = running;
    // توقف درخواست شده ولی روز جاری هنوز تمام نشده: «توقف» غیرفعال بماند
    var stopping = running && !!j.cancelledBy;
    $('#hfr-stop').hidden = !running; if (running) $('#hfr-stop').disabled = stopping;
    $('#hfr-prog').hidden = !running; $('#hfr-dayprog').hidden = !running || !j.dayTotal;
    $('#hfr-days').innerHTML = days.map(function (d) {
      var msg = d.status === 'running' ? (j.dayMessage || '') : d.status === 'pending' ? '' : d.message;
      // روز ذخیره‌شده (یا ردشده چون قبلاً ذخیره بود): با کلیک همان اجرای ذخیره‌شده در «قیمت مواد اولیه» باز می‌شود
      var day = d.savedRunId
        ? '<button type="button" class="btn ghost sm" data-hfrday="' + esc(String(d.savedRunId)) + '" aria-pressed="' + String(H.mode === 'saved' && String(H.savedId) === String(d.savedRunId)) + '" title="باز کردن اجرای ذخیره‌شده‌ی این روز"><i class="ti ti-eye" aria-hidden="true"></i>' + esc(J.isoToJ(d.date)) + '</button>'
        : '<b>' + esc(J.isoToJ(d.date)) + '</b>';
      return '<li>' + day + '<span class="pr-st ' + esc(d.status) + '">' + esc(HR_LABEL[d.status] || d.status) + '</span>' +
        (d.hasWarnings ? '<span class="pr-st warning">هشدار</span>' : '') +
        (msg ? '<span class="m">' + esc(msg) + '</span>' : '') + '</li>';
    }).join('');
    var c = { saved: 0, skipped: 0, failed: 0, cancelled: 0 };
    days.forEach(function (d) { if (c[d.status] != null) c[d.status]++; });
    var head = 'بازه‌ی ' + J.isoToJ(j.from) + ' تا ' + J.isoToJ(j.to) + (j.recompute ? ' (با محاسبه‌ی مجدد روزهای ذخیره‌شده)' : '') +
      ' — شروع: ' + (j.startedBy || '') + (j.startedAt ? '، ' + dtFa(j.startedAt) : '') +
      (j.cancelledBy ? ' — توقف: ' + j.cancelledBy : '');
    if (running) {
      $('#hfr-prog b').style.width = Math.max(3, 100 * j.done / Math.max(1, j.total)) + '%';
      $('#hfr-dayprog b').style.width = (j.dayTotal ? 100 * j.dayDone / j.dayTotal : 0) + '%';
      var curDay = j.current ? ' — روز ' + fa(Math.min(j.done + 1, j.total)) + ' از ' + fa(j.total) + ': ' + J.isoToJ(j.current) : '';
      var dp = j.dayMessage ? ' — ' + j.dayMessage + (j.dayTotal ? ' (' + fa(j.dayDone) + ' از ' + fa(j.dayTotal) + ')' : '') : '';
      var stopNote = stopping && (j.dayMessage || '').indexOf('در حال توقف…') < 0 ? ' — در حال توقف…' : '';
      UI.status($('#hfr-status'), head + curDay + dp + stopNote);
      HR.timer = setTimeout(hfrPoll, 1000);
      return;
    }
    // روزهای تازه ذخیره شدند: فهرست «اجراهای ذخیره‌شده» دوباره خوانده شود
    if (wasRunning) { H.saved = null; if (H.tab === 'saved') loadSaved(); }
    // بعد از پایان کار: آخرین روز ذخیره‌شده یک بار خودکار باز شود — فقط اگر همین صفحه پایان کار را دیده باشد
    // (نه با هر بارگذاری دوباره، و نه وقتی کاربر در تب‌های فودکاست/برند/مدل دوم است)
    var openDays = days.filter(function (d) { return d.savedRunId; });
    if (wasRunning && openDays.length && HR.autoOpened !== j.id && HR.mode === 'range' && ['raw', 'prod', 'saved'].indexOf(H.tab) >= 0 &&
        !(H.mode === 'run' && H.rows)) {
      HR.autoOpened = j.id;
      hfrOpenDay(openDays[openDays.length - 1].savedRunId);
    }
    var parts = [fa(c.saved) + ' ذخیره', fa(c.skipped) + ' رد شد', fa(c.failed) + ' ناموفق'];
    if (c.cancelled) parts.push(fa(c.cancelled) + ' لغو شد');
    UI.status($('#hfr-status'), head + ' — ' + (j.state === 'cancelled' ? 'متوقف شد' : j.state === 'failed' ? 'با خطا متوقف شد' : 'پایان یافت') + ': ' + parts.join('، ') + '.', c.failed ? 'err' : 'ok');
  }
  /** بعد از بارگذاری دوباره‌ی صفحه: آخرین کار بازه‌ای (در جریان یا تمام‌شده در ۲ ساعت اخیر) نمایش داده می‌شود. */
  async function hfrResume() {
    if (!canWrite() || HR.id) return;
    var r = await App.get('/api/hifo/range/latest');
    if (!r.ok || !r.data || !r.data.id || HR.id) return;
    J.setJ($('#hfr-from'), r.data.from); J.setJ($('#hfr-to'), r.data.to);
    $('#hfr-recompute').checked = !!r.data.recompute;
    var fin = r.data.finishedAt ? Date.parse(/Z$|[+-]\d\d:\d\d$/.test(r.data.finishedAt) ? r.data.finishedAt : r.data.finishedAt + 'Z') : NaN;
    if (r.data.state === 'running' || (!isNaN(fin) && Date.now() - fin < 2 * 36e5)) hfModeSet('range');
    hfrShow(r.data);
  }

  /* ---------- درخت BOM / جزئیات ---------- */
  function treeHtml(nodes) {
    return (nodes || []).map(function (l) {
      var k = l.kind === 'semi' ? 'semi' : l.kind === 'cycle' ? 'cycle' : 'raw';
      var ws = l.hifoWarnings || [];
      var h = '<div class="node"><div class="t"><span class="tag ' + k + '">' + KIND[k] + '</span>' + esc(l.title) +
        (ws.length ? '<span class="warn" title="' + esc(ws.join('، ')) + '">⚠</span>' : '') + '</div>' +
        '<div class="v">' + fa2(l.qty) + ' ' + esc(l.unitTitle || '') + '</div>' +
        '<div class="v">' + moneyU(l.unitHifo) + '</div>' +
        '<div class="v c-last">' + moneyU(l.lineHifo) + '</div>' +
        '<div class="v">' + (l.hifoSource && l.hifoSource !== 'bom' ? winTag(l.hifoSource) : '') + '</div></div>';
      if (l.children && l.children.length) h += '<div class="kid">' + treeHtml(l.children) + '</div>';
      return h;
    }).join('');
  }
  async function detail(pfaId) {
    var r = (H.rows || []).find(function (x) { return String(x.pfaId) === String(pfaId); });
    if (!r) return;
    var ws = r.warnings || [];
    var body;
    if (r.isProduct) {
      // درخت فقط برای کالای BOM‌دار؛ ماده اولیه همه‌چیز را در ردیف دارد
      var url = H.mode === 'saved' ? '/api/hifo/saved/' + H.savedId + '/rows/' + pfaId : '/api/hifo/runs/' + H.runId + '/rows/' + pfaId;
      var d = await App.get(url);
      if (!d.ok) return toast((d.data && d.data.message) || 'جزئیات دریافت نشد.', 1);
      var det = d.data || {};
      body = '<div style="overflow-x:auto"><div class="tree hf-tree"><div class="node head"><div>جزء</div><div class="v">مقدار مصرف</div><div class="v">HIFO واحد</div><div class="v">HIFO خط</div><div class="v">منبع</div></div>' +
        (det.children && det.children.length ? treeHtml(det.children) : '<p class="muted">BOM جزئی ندارد.</p>') +
        '<div class="node tot"><div>بهای تمام‌شده HIFO</div><div></div><div></div><div class="v c-last">' + moneyU(r.hifoPrice) + '</div><div></div></div></div></div>' +
        '<p class="muted">HIFO هر جزء: ماده اولیه = بیشترینِ سه قیمت؛ نیمه‌ساخته = جمع BOM خودش (میانگین موجودی خود نیمه‌ساخته وارد نمی‌شود). زیرشاخه‌ها به ازای یک واحد همان جزء‌اند.</p>';
    } else {
      var line = function (key, label, v, extra) {
        return '<div class="node' + (r.hifoSource === key ? ' hf-chosen' : '') + '"><div>' + label + (r.hifoSource === key ? ' ' + winTag(key) : '') + '</div><div class="v">' + (extra || '') + '</div><div class="v">' + moneyU(v) + '</div></div>';
      };
      body = '<div class="tree hf-three"><div class="node head"><div>قیمت</div><div class="v"></div><div class="v">مبلغ</div></div>' +
        line('last', 'آخرین قیمت خرید', r.lastPrice) + line('avg', 'میانگین متحرک', r.avgPrice) +
        line('last3', 'میانگین وزنی ۳ خرید آخر', r.last3Price, r.last3Count ? fa(r.last3Count) + ' خرید' : '') +
        '<div class="node tot"><div>قیمت انتخابی HIFO (بیشترین)</div><div></div><div class="v c-last">' + moneyU(r.hifoPrice) + '</div></div></div>';
    }
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title">' + esc(r.title) + '</h1>' +
      '<p class="sub">' + esc(r.code) + ' — ' + esc(KIND[r.kind] || r.kind) + ' — به ازای هر ' + esc(r.unit || 'واحد') + ' — ' + J.isoToJ(H.date) + ' — HIFO</p></div>' +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' + body +
      (ws.length ? '<ul class="warns">' + ws.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' : '') +
      '<p class="muted">مبالغ به ' + esc(cur()) + '.</p>';
    var trigger = document.activeElement;
    $('#drawer').classList.add('open');
    $('#dclose').onclick = function () {
      $('#drawer').classList.remove('open');
      if (trigger && document.contains(trigger) && trigger.focus) trigger.focus();
    };
    $('#dclose').focus();
  }

  /* ---------- فودکاست ٪ (سپیدز) ----------
     api/hifo/food-cost (گزارش؛ Admin، Finance، Viewer)، food-cost/fetch (دریافت فروش کالا؛ Admin، Finance)،
     item-maps (اتصال کالاهای سپیدز؛ ویرایش فقط Admin). */
  var FC = (function () {
    var F = { inited: false, data: null, seq: 0, detSeq: 0, open: {}, page: { d: 1, u: 1, m: 1 }, maps: null, cands: null, candBy: {}, editing: null, timer: null };
    var MAX_FETCH = 93; // همان SepidzSalesService.MaxRangeDays سرور
    function isAdmin() { return H.role === 'Admin'; }
    function isoAdd(iso, days) { var d = new Date(iso + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + days); return d.toISOString().slice(0, 10); }
    function daysBetween(f, t) { return Math.round((new Date(t + 'T12:00:00Z') - new Date(f + 'T12:00:00Z')) / 864e5) + 1; }
    function pctTxt(p) { return Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + '٪'; }
    function pctCls(p) { return p <= 30 ? 'lo' : p <= 40 ? 'mid' : 'hi'; }
    function runTxt(dates) {
      if (!dates || !dates.length) return '—';
      return 'HIFO از ' + dates.map(function (d) { return J.isoToJ(d); }).join('، ');
    }
    function fcCell(l) {
      if (l.foodCostPct == null) return '<span class="muted">—</span><span class="fc-why">' + esc(l.reason || '') + '</span>';
      return '<span class="fc-pct ' + pctCls(l.foodCostPct) + '">' + pctTxt(l.foodCostPct) + '</span>' + (l.incomplete ? '<span class="inc-tag">ناقص</span>' : '');
    }
    function candLabel(id, code, title) { return code + ' — ' + title + ' [#' + id + ']'; }
    function range() { return [J.jval($('#fc-from')), J.jval($('#fc-to'))]; }
    function qs() {
      var r = range(), b = $('#fc-branch').value;
      return 'from=' + encodeURIComponent(r[0]) + '&to=' + encodeURIComponent(r[1]) + (b ? '&branchId=' + encodeURIComponent(b) : '');
    }
    function pg(host, total, key) {
      var pages = Math.max(1, Math.ceil(total / PAGE));
      if (F.page[key] > pages) F.page[key] = pages;
      var p = F.page[key];
      if (pages <= 1) { host.innerHTML = total ? '<span class="muted">' + fa(total) + ' ردیف</span>' : ''; return; }
      host.innerHTML = '<button type="button" class="btn ghost sm" data-fcpg="' + key + '" data-to="' + (p - 1) + '"' + (p <= 1 ? ' disabled' : '') + '>' + UI.icon('chevron-right') + 'قبلی</button>' +
        '<span class="muted">صفحه‌ی ' + fa(p) + ' از ' + fa(pages) + ' — ' + fa(total) + ' ردیف</span>' +
        '<button type="button" class="btn ghost sm" data-fcpg="' + key + '" data-to="' + (p + 1) + '"' + (p >= pages ? ' disabled' : '') + '>بعدی' + UI.icon('chevron-left') + '</button>';
    }
    function pslice(list, key) { var p = F.page[key]; return list.slice((p - 1) * PAGE, p * PAGE); }

    /* ---- گزارش ---- */
    async function load() {
      var r0 = range();
      if (!r0[0] || !r0[1]) return toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1);
      var seq = ++F.seq, q = qs();
      UI.skeleton($('#fc-body'), 10, 6);
      var r = await App.get('/api/hifo/food-cost?' + q);
      if (seq !== F.seq) return;
      $('#fc-body').removeAttribute('aria-busy');
      if (!r.ok || !r.data) {
        F.data = null; F.lastQs = null; $('#fc-xls').disabled = true; render();
        var m = (r.data && r.data.message) || 'گزارش فودکاست دریافت نشد.';
        UI.status($('#fc-status'), m, 'err'); return;
      }
      F.data = r.data.result; F.configured = r.data.sepidzConfigured;
      F.page.d = 1; F.page.u = 1; F.open = {};
      var sel = $('#fc-branch'), cur0 = sel.value;
      sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (F.data.branchOptions || []).map(function (o) {
        return '<option value="' + o.id + '"' + (String(o.id) === cur0 ? ' selected' : '') + '>' + esc(o.title) + '</option>';
      }).join('');
      F.lastQs = q; // اکسل همان گزارشِ نمایش‌داده‌شده، نه ورودی‌های فعلی
      $('#fc-xls').disabled = false;
      if (r.data.lastFetch && r.data.lastFetch.state === 'running') showJob(r.data.lastFetch);
      else if (!F.timer) UI.status($('#fc-status'), '');
      render();
    }
    function render() {
      var d = F.data;
      var dishes = d ? d.dishes : [];
      var withFc = dishes.filter(function (x) { return x.foodCostPct != null; });
      UI.kpis($('#fc-kpis'), [
        { label: 'فودکاست ٪ کل', value: d && d.totalFoodCostPct != null ? pctTxt(d.totalFoodCostPct) : '—', hint: 'Σ بهای HIFO ÷ Σ فروش خالص غذاهای دارای فودکاست', icon: 'percentage', accent: true },
        { label: 'غذاهای متصل', value: d ? fa(withFc.length) + ' / ' + fa(dishes.length) : '—', hint: 'دارای فودکاست / کل', icon: 'tools-kitchen-2' },
        { label: 'فروش خالص متصل', amount: d ? inCur(d.linkedNetSales) : null, unit: cur(), value: d ? null : '—', hint: d && d.unlinkedNetSales ? 'اتصال‌نشده: ' + fa(inCur(d.unlinkedNetSales)) + ' ' + cur() : '', icon: 'cash' },
        { label: 'اتصال‌نشده', value: d ? fa(d.unlinked.length) : '—', hint: d && d.ignoredItems ? fa(d.ignoredItems) + ' کالای نادیده' : 'کالای سپیدز بدون اتصال تأییدشده', icon: 'unlink' }
      ]);
      var ws = [];
      if (d) {
        if (F.configured === false) ws.push('اتصال سپیدز تنظیم نشده است؛ ' + (isAdmin() ? 'از «تنظیمات و اتصال» آن را کامل کنید.' : 'از مدیر سیستم بخواهید آن را تنظیم کند.'));
        if (!d.hifoRuns.length) ws.push('هیچ اجرای HIFO ذخیره‌شده‌ای تا پایان بازه نیست؛ ابتدا در تب‌های HIFO محاسبه و «ذخیره» کنید.');
        if (d.missingDays.length) ws.push('فروش کالای ' + fa(d.missingDays.length) + ' روز از بازه هنوز از سپیدز دریافت نشده' + (d.missingDays.length <= 7 ? ' (' + d.missingDays.map(function (x) { return J.isoToJ(x); }).join('، ') + ')' : '') + (canWrite() ? '؛ «دریافت فروش کالا از سپیدز» را بزنید.' : '.'));
      }
      $('#fc-warns').innerHTML = ws.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
      $('#fc-warns').hidden = !ws.length;
      $('#fc-cur').textContent = 'مبالغ به ' + cur() + '؛ هر غذا با واحد خودش؛ رنگ فودکاست: سبز ≤ ۳۰٪، نارنجی ≤ ۴۰٪، قرمز > ۴۰٪';
      renderDishes(); renderUnlinked();
    }
    function dishRow(l, sub) {
      var ws = (l.warnings || []);
      var name = sub ? '<b>' + esc(l.branchTitle) + '</b>' :
        '<span class="fc-caret" aria-hidden="true">' + UI.icon('chevron-left') + '</span><b>' + esc(l.title) + '</b>' +
        (l.sepidzItems && l.sepidzItems.length ? '<div class="fc-src">سپیدز: ' + esc(l.sepidzItems.join('، ')) + '</div>' : '');
      if (ws.length) {
        // خلاصه‌ی کوتاه در جدول؛ متن کامل هشدارها در title
        var head = l.salesDays > l.coveredDays && l.coveredDays > 0 ? fa(l.salesDays - l.coveredDays) + ' از ' + fa(l.salesDays) + ' روز بدون HIFO' : l.incomplete ? 'HIFO ناقص' : ws[0];
        name += '<div class="warn" title="' + esc(ws.join('\n')) + '">' + esc(head) + (ws.length > 1 ? ' (+' + fa(ws.length - 1) + ' هشدار)' : '') + '</div>';
      }
      return '<tr class="' + (sub ? 'fc-sub' : 'click' + (F.open[l.pfaId] ? ' fc-open' : '')) + '"' + (sub ? '' : ' data-fcrow="' + l.pfaId + '" aria-expanded="' + !!F.open[l.pfaId] + '"') + '>' +
        '<td>' + (sub ? '' : esc(l.code)) + '</td><td>' + name + '</td><td>' + esc(l.unit) + '</td>' +
        '<td class="n">' + fa2(l.quantity) + '</td><td class="n">' + moneyU(l.netSales) + '</td><td class="n">' + moneyU(l.avgPrice) + '</td>' +
        '<td class="n">' + moneyU(l.hifoCost) + '</td><td class="n">' + fcCell(l) + '</td><td class="fc-run">' + esc(runTxt(l.hifoRunDates)) + '</td>' +
        // «جزئیات محاسبه»: دکمه‌ی جدا (باز/بسته شدن شعب را تغییر نمی‌دهد)
        '<td>' + (sub ? '' : '<button type="button" class="btn ghost sm fc-det" data-fcdet="' + l.pfaId + '" aria-label="جزئیات محاسبه‌ی ' + esc(l.title) + '" title="جزئیات محاسبه">' + UI.icon('list-details') + '</button>') + '</td></tr>';
    }

    /* ---- «جزئیات محاسبه»ی یک غذا (همان بازه و شعبه‌ی گزارش نمایش‌داده‌شده) ----
       api/hifo/food-cost/dish/{pfaId} (Admin، Finance، Viewer) و …/excel (Admin، Finance). همان چهار بخش نمونه‌ی اکسل ۱۰ روزه. */
    function pct2(p) { return p == null ? '—' : Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + '٪'; }
    function breakdownHtml(b) {
      var p = b.period || {};
      var runs = (b.runs || []).map(function (r) {
        return '<tr><td>' + esc(J.isoToJ(r.runDate)) + '</td><td class="n">' + moneyU(r.hifoUnitCost) + '</td><td class="n">' + fa(r.days) + '</td></tr>';
      }).join('') || '<tr><td colspan="3" class="muted">هیچ اجرای HIFO معتبری برای روزهای فروش به کار نرفت.</td></tr>';
      var days = (b.days || []).map(function (d) {
        return '<tr class="' + (d.covered ? '' : 'fc-unc') + '"><td>' + esc(J.isoToJ(d.date)) + '</td><td class="n">' + fa2(d.quantity) + '</td><td class="n">' + moneyU(d.netSales) + '</td>' +
          '<td class="n">' + moneyU(d.unitPrice) + '</td><td class="n">' + (d.covered ? moneyU(d.hifoUnitCost) + (d.incomplete ? '<span class="inc-tag">ناقص</span>' : '') : '—') + '</td>' +
          '<td>' + (d.covered ? 'بله' + (d.hifoRunDate ? '<span class="fc-src"> از ' + esc(J.isoToJ(d.hifoRunDate)) + '</span>' : '') : 'خیر<span class="fc-why">' + esc(d.reason || '') + '</span>') + '</td>' +
          '<td class="n">' + (d.covered ? moneyU(d.dayCost) : '—') + '</td><td class="n">' + (d.covered ? moneyU(d.coveredNet) : '—') + '</td>' +
          '<td class="n">' + (d.foodCostPct == null ? '—' : pct2(d.foodCostPct)) + '</td></tr>';
      }).join('');
      var tot = '<tr class="fc-tot"><td>جمع</td><td class="n">' + fa2(p.quantity) + '</td><td class="n">' + moneyU(p.netSales) + '</td><td></td><td></td><td></td>' +
        '<td class="n">' + moneyU(p.hifoCostTotal) + '</td><td class="n">' + moneyU(p.coveredNet) + '</td><td></td></tr>';
      var fcv = p.foodCostPct == null ? '<span class="muted">—</span>' + (p.reason ? '<span class="fc-why">' + esc(p.reason) + '</span>' : '')
        : '<span class="fc-pct ' + pctCls(p.foodCostPct) + '">' + pct2(p.foodCostPct) + '</span>' + (p.incomplete ? '<span class="inc-tag">ناقص</span>' : '');
      var calc = [
        ['تعداد فروش روزهای پوشش‌دار', fa2(p.coveredQuantity) + ' ' + esc(b.unit || '')],
        ['بهای کل = Σ (تعداد × بهای HIFO همان روز)', moneyU(p.hifoCostTotal)],
        ['فروش خالص همان روزها', moneyU(p.coveredNet)],
        ['فودکاست ٪ دوره = بهای کل ÷ فروش خالص همان روزها', fcv, 'key'],
        ['بهای HIFO میانگین واحد = بهای کل ÷ تعداد پوشش‌دار', moneyU(p.avgHifoCost)],
        ['قیمت فروش میانگین روزهای پوشش‌دار', moneyU(p.avgCoveredPrice)],
        ['کنترل: بهای میانگین ÷ قیمت میانگین (باید برابر فودکاست دوره باشد)', pct2(p.controlPct)],
        ['ستون «میانگین قیمت فروش» در جدول (همه‌ی روزها)', moneyU(p.avgPriceAllDays)],
        ['برای مقایسه — میانگین ساده‌ی درصدهای روزانه (در برنامه استفاده نمی‌شود)', pct2(p.simpleAvgPct)],
        ['پوشش (روزهای پوشش‌دار از کل روزهای فروش)', esc(p.coverageText || '')]
      ].map(function (x, i) {
        return '<li class="' + (x[2] || '') + '"><span class="fc-calc-i">' + fa(i + 1) + '</span><span class="fc-calc-l">' + esc(x[0]) + '</span><span class="fc-calc-v">' + x[1] + '</span></li>';
      }).join('');
      var notes = (b.notes || []).concat((b.warnings || []).filter(function (w) { return (b.notes || []).indexOf(w) < 0; }));
      return '<div class="d-head" data-fcbd="' + b.pfaId + '"><div><h1 id="d-title">' + esc(b.title) + '</h1>' +
        '<p class="sub">' + esc(b.code) + ' — ' + esc(J.isoToJ(b.from)) + (b.to !== b.from ? ' تا ' + esc(J.isoToJ(b.to)) : '') + ' — ' + esc(b.branchTitle) + (b.unit ? ' — به ازای هر ' + esc(b.unit) : '') + ' — جزئیات محاسبه</p>' +
        ((b.sepidzItems || []).length ? '<p class="fc-src">سپیدز: ' + esc(b.sepidzItems.join('، ')) + '</p>' : '') + '</div>' +
        '<div class="fc-det-act">' + (canWrite() ? '<button type="button" class="btn ghost" id="fc-dxls">' + UI.icon('file-spreadsheet') + 'اکسل</button>' : '') +
        '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div></div>' +
        '<h2 class="fc-h">' + UI.icon('history') + 'اجراهای HIFO به‌کاررفته</h2>' +
        '<p class="hint">برای هر روز، آخرین اجرای HIFO ذخیره‌شده در همان روز یا قبل از آن؛ روزی که اجرای معتبر ندارد «بدون پوشش» است.</p>' +
        '<div class="tbl-wrap"><table class="fc-det-t"><thead><tr><th>روز اجرا</th><th class="n">بهای HIFO هر واحد</th><th class="n">روزهای فروش</th></tr></thead><tbody>' + runs + '</tbody></table></div>' +
        '<h2 class="fc-h">' + UI.icon('calendar') + 'روز به روز</h2>' +
        '<div class="tbl-wrap"><table class="fc-det-t fc-det-days"><thead><tr><th>روز</th><th class="n">تعداد فروش</th><th class="n">فروش خالص</th><th class="n">قیمت فروش واحد</th><th class="n">بهای HIFO</th><th>پوشش‌دار؟</th><th class="n">بهای روز</th><th class="n">فروش پوشش‌دار</th><th class="n">فودکاست ٪ روز</th></tr></thead><tbody>' +
        days + tot + '</tbody></table></div>' +
        '<h2 class="fc-h">' + UI.icon('calculator') + 'محاسبه‌ی فودکاست ٪ دوره</h2>' +
        '<ol class="fc-calc">' + calc + '</ol>' +
        '<h2 class="fc-h">' + UI.icon('info-circle') + 'نکته‌ها</h2>' +
        '<ul class="fc-notes">' + notes.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' +
        '<p class="muted">مبالغ به ' + esc(cur()) + '. همه‌ی اعداد از همان گزارش تب فودکاست‌اند.</p>';
    }
    /* نام فایل مثل سرور (HifoDishBreakdownExcel.FileName): hifo-food-cost-{کد یا pfaId}-{از}-{تا}.xlsx */
    function breakdownFile(b) { return 'hifo-food-cost-' + (b.code || b.pfaId) + '-' + b.from + '-' + b.to + '.xlsx'; }
    async function openBreakdown(btn) {
      if (!F.lastQs) return toast('ابتدا گزارش را نمایش دهید.', 1);
      if (btn.getAttribute('aria-busy') === 'true') return;
      var pfaId = +btn.dataset.fcdet, q = F.lastQs, seq = ++F.detSeq;
      btn.setAttribute('aria-busy', 'true'); btn.classList.add('busy');
      var r;
      try { r = await App.get('/api/hifo/food-cost/dish/' + pfaId + '?' + q); }
      finally { btn.removeAttribute('aria-busy'); btn.classList.remove('busy'); }
      if (seq !== F.detSeq) return; // پاسخ کهنه (کلیک بعدی جایش را گرفته)
      if (!r.ok || !r.data) return toast((r.data && r.data.message) || 'جزئیات محاسبه دریافت نشد.', 1);
      var b = r.data;
      $('#drawer-in').innerHTML = breakdownHtml(b);
      // مسیر مشترک app.js: بستن با دکمه، پس‌زمینه یا Escape فوکوس را به همین دکمه برمی‌گرداند
      App.openDrawerShell(btn);
      var x = $('#fc-dxls');
      if (x) x.onclick = function () { App.download('/api/hifo/food-cost/dish/' + pfaId + '/excel?' + q, breakdownFile(b)); };
    }
    function renderDishes() {
      var body = $('#fc-body');
      body.removeAttribute('aria-busy');
      var q = norm($('#fc-q').value), f = $('#fc-filter').value;
      var list = (F.data ? F.data.dishes : []).filter(function (l) {
        if (q && (norm(l.title) + ' ' + norm(l.code) + ' ' + norm((l.sepidzItems || []).join(' '))).indexOf(q) < 0) return false;
        if (f === 'ok') return l.foodCostPct != null;
        if (f === 'none') return l.foodCostPct == null;
        if (f === 'inc') return l.incomplete;
        if (f === 'warn') return (l.warnings || []).length > 0 || l.foodCostPct == null;
        return true;
      });
      body.innerHTML = pslice(list, 'd').map(function (l) {
        var h = dishRow(l, false);
        if (F.open[l.pfaId]) h += (l.branches || []).map(function (b) { return dishRow(b, true); }).join('');
        return h;
      }).join('') || (F.data
        ? UI.emptyRow(10, F.data.dishes.length ? { icon: 'filter', title: 'موردی با این فیلتر نیست', hint: 'جستجو یا فیلتر را تغییر دهید.' }
          : { icon: 'tools-kitchen-2', title: 'غذای متصلی با فروش در این بازه نیست', hint: F.data.unlinked.length ? 'کالاهای سپیدز را در پایین صفحه به کالای ERP متصل کنید.' : (canWrite() ? 'فروش کالا را از سپیدز دریافت کنید.' : '') })
        : UI.emptyRow(10, { icon: 'percentage', title: 'هنوز گزارشی نیست', hint: 'بازه را انتخاب و «نمایش» را بزنید.' }));
      pg($('#fc-pager'), list.length, 'd');
    }
    function suggText(code, title, src) {
      if (!title && !code) return '<span class="muted">بدون پیشنهاد</span>';
      return esc(code) + ' — ' + esc(title) + (src && src !== 'none' ? ' <span class="fc-src">(' + (src === 'code' ? 'هم‌کد' : src === 'name' ? 'هم‌نام' : 'ذخیره‌شده') + ')</span>' : '');
    }
    function renderUnlinked() {
      var body = $('#fc-ubody');
      var list = F.data ? F.data.unlinked : [];
      body.innerHTML = pslice(list, 'u').map(function (u) {
        var act = isAdmin() ? '<td><div class="fc-act">' +
          (u.suggestedPfaId ? '<button type="button" class="btn soft sm" data-fcok="' + u.itemNumber + '" data-pfa="' + u.suggestedPfaId + '">' + UI.icon('check') + 'تأیید پیشنهاد</button>' : '') +
          '<button type="button" class="btn ghost sm" data-fcfind="' + u.itemNumber + '">' + UI.icon('pencil') + 'ویرایش</button>' +
          '<button type="button" class="btn ghost sm" data-fcign="' + u.itemNumber + '">' + UI.icon('eye-off') + 'نادیده</button></div></td>' : '';
        return '<tr><td>' + esc(u.itemNumber) + '</td><td><b>' + esc(u.itemTitle) + '</b>' + (u.goodsCode ? '<div class="fc-src">کد انبار: ' + esc(u.goodsCode) + '</div>' : '') + '</td>' +
          '<td class="n">' + fa2(u.quantity) + '</td><td class="n">' + moneyU(u.netSales) + '</td><td>' + suggText(u.suggestedCode, u.suggestedTitle, u.suggestedSource) + '</td>' + act + '</tr>';
      }).join('') || UI.emptyRow(isAdmin() ? 6 : 5, { icon: 'link', title: F.data ? 'همه‌ی کالاهای فروخته‌شده متصل یا نادیده‌اند' : '—' });
      pg($('#fc-upager'), list.length, 'u');
    }

    /* ---- دریافت فروش کالا ---- */
    async function fetchStart() {
      var r0 = range(), today = H.today || J.todayTehran();
      if (!r0[0] || !r0[1]) return toast('بازه را درست وارد کنید.', 1);
      var t = r0[1] > today ? today : r0[1];
      if (daysBetween(r0[0], t) > MAX_FETCH) return toast('حداکثر ' + fa(MAX_FETCH) + ' روز در هر دریافت؛ بازه را کوتاه‌تر کنید.', 1);
      $('#fc-fetch').disabled = true;
      var r = await App.post('/api/hifo/food-cost/fetch', { from: r0[0], to: t });
      if (!r.ok) {
        $('#fc-fetch').disabled = false;
        var m = (r.data && r.data.message) || 'شروع دریافت ناموفق بود.';
        UI.status($('#fc-status'), m, 'err'); return toast(m, 1);
      }
      showJob(r.data);
    }
    function showJob(j) {
      clearTimeout(F.timer); F.timer = null;
      var prog = $('#fc-prog');
      if (j.state === 'running') {
        prog.hidden = false;
        prog.querySelector('b').style.width = (j.total ? Math.max(4, Math.round(j.done / j.total * 100)) : 4) + '%';
        UI.status($('#fc-status'), 'در حال دریافت فروش کالا: ' + fa(j.done) + ' از ' + fa(j.total) + ' روز' + (j.current ? ' — ' + J.isoToJ(j.current) : '') + '…');
        $('#fc-fetch').disabled = true;
        F.timer = setTimeout(async function () {
          var r = await App.get('/api/hifo/food-cost/fetch/' + j.id);
          if (r.ok && r.data) return showJob(r.data);
          F.timer = null; $('#fc-fetch').disabled = false; prog.hidden = true;
          UI.status($('#fc-status'), (r.data && r.data.message) || 'وضعیت دریافت فروش کالا خوانده نشد؛ ممکن است دریافت هنوز در جریان باشد. کمی بعد صفحه را تازه کنید.', 'err');
        }, 1000);
        return;
      }
      $('#fc-fetch').disabled = false;
      prog.hidden = true;
      if (j.state === 'succeeded') {
        var un = j.unmapped || [], jw = j.warnings || [];
        UI.status($('#fc-status'), 'دریافت شد: ' + fa(j.done) + ' روز، ' + fa(j.rows) + ' ردیف کالا×شعبه×روز' + (un.length ? ' — ' + fa(un.length) + ' کالای اتصال‌نشده' : '') + '.' +
          (jw.length ? ' هشدار: ' + jw.join(' ') : ''), jw.length ? 'err' : 'ok');
        toast('فروش کالای سپیدز دریافت شد');
        load();
        if (isAdmin()) loadMaps(true);
      } else {
        UI.status($('#fc-status'), j.error || 'دریافت ناموفق بود.', 'err');
      }
    }
    async function resume() {
      if (!canWrite()) return;
      var r = await App.get('/api/hifo/food-cost/fetch/latest');
      if (r.ok && r.data && r.data.state === 'running') showJob(r.data);
    }

    /* ---- اتصال کالاها (Admin) ---- */
    async function loadMaps(force) {
      if (!isAdmin()) return;
      if (!F.cands || force) {
        var c = await App.get('/api/hifo/item-maps/candidates');
        if (c.ok && c.data) {
          F.cands = c.data.items || []; F.candBy = {};
          $('#fc-cands').innerHTML = F.cands.map(function (x) {
            // برچسب با pfaId یکتا می‌شود (دو کالا با «کد — نام» یکسان اشتباه انتخاب نشوند)
            var label = candLabel(x.pfaId, x.code, x.title);
            F.candBy[x.pfaId] = x;
            return '<option value="' + esc(label) + '">' + esc((KIND[x.kind] || x.kind) + (x.unit ? '، ' + x.unit : '')) + '</option>';
          }).join('');
        }
      }
      var r = await App.get('/api/hifo/item-maps');
      if (!r.ok) { $('#fc-mbody').innerHTML = UI.emptyRow(5, { icon: 'alert-circle', title: 'اتصال‌ها دریافت نشد', hint: (r.data && r.data.message) || '' }); return; }
      F.maps = r.data || [];
      renderMaps();
    }
    function mapSugg(m) {
      if (m.confirmed) return null;
      if (m.suggestedPfaId) return { id: m.suggestedPfaId, code: m.suggestedCode, title: m.suggestedTitle, src: m.suggestedSource };
      if (m.pfaId) return { id: m.pfaId, code: m.pfaCode, title: m.pfaTitle, src: m.source };
      return null;
    }
    function filteredMaps() {
      var q = norm($('#fc-mq').value), f = $('#fc-mf').value;
      return (F.maps || []).filter(function (m) {
        if (q && (norm(m.itemTitle) + ' ' + m.itemNumber + ' ' + norm(m.goodsCode) + ' ' + norm(m.pfaTitle) + ' ' + norm(m.pfaCode) + ' ' + norm(m.suggestedTitle)).indexOf(q) < 0) return false;
        if (f === 'open') return !m.confirmed && !m.ignored;
        if (f === 'sugg') return !m.confirmed && !m.ignored && !!mapSugg(m);
        if (f === 'ok') return m.confirmed && !m.ignored;
        if (f === 'ign') return m.ignored;
        return true;
      });
    }
    function renderMaps() {
      var list = filteredMaps();
      $('#fc-mbody').innerHTML = pslice(list, 'm').map(function (m) {
        var s = mapSugg(m), st, link, act;
        if (m.ignored) { st = '<span class="fc-st ign">نادیده</span>'; link = '<span class="muted">—</span>'; }
        else if (m.confirmed) { st = '<span class="fc-st ok">تأییدشده</span> <span class="fc-src">' + esc(m.sourceLabel) + '</span>'; link = esc(m.pfaCode) + ' — <b>' + esc(m.pfaTitle) + '</b>'; }
        else if (s) { st = '<span class="fc-st sugg">پیشنهاد</span>'; link = suggText(s.code, s.title, s.src); }
        else { st = '<span class="fc-st none">بدون اتصال</span>'; link = '<span class="muted">بدون پیشنهاد</span>'; }
        if (F.editing === m.itemNumber) {
          link = '<div class="fc-edit"><label class="sr-only" for="fc-ein">کالای ERP</label><input id="fc-ein" list="fc-cands" placeholder="کد یا نام کالای ERP" value="' + esc(m.confirmed ? candLabel(m.pfaId, m.pfaCode, m.pfaTitle) : s ? candLabel(s.id, s.code, s.title) : '') + '">' +
            '<button type="button" class="btn primary sm" data-fcesave="' + m.itemNumber + '">' + UI.icon('device-floppy') + 'ذخیره</button>' +
            '<button type="button" class="btn ghost sm" data-fcecancel="1">انصراف</button></div>';
        }
        act = '<div class="fc-act">' +
          (s && !m.ignored ? '<button type="button" class="btn soft sm" data-fcok="' + m.itemNumber + '" data-pfa="' + s.id + '">' + UI.icon('check') + 'تأیید</button>' : '') +
          (!m.ignored && F.editing !== m.itemNumber ? '<button type="button" class="btn ghost sm" data-fcedit="' + m.itemNumber + '">' + UI.icon('pencil') + 'ویرایش</button>' : '') +
          (m.ignored ? '<button type="button" class="btn ghost sm" data-fcun="' + m.itemNumber + '">' + UI.icon('arrow-back-up') + 'برگرداندن</button>'
            : '<button type="button" class="btn ghost sm" data-fcign="' + m.itemNumber + '">' + UI.icon('eye-off') + 'نادیده</button>') +
          (m.confirmed && !m.ignored ? '<button type="button" class="btn ghost sm" data-fcun="' + m.itemNumber + '">' + UI.icon('unlink') + 'لغو اتصال</button>' : '') +
          '</div>';
        return '<tr><td>' + esc(m.itemNumber) + '</td><td><b>' + esc(m.itemTitle) + '</b>' + (m.goodsCode ? '<div class="fc-src">کد انبار: ' + esc(m.goodsCode) + '</div>' : '') + '</td>' +
          '<td>' + link + '</td><td>' + st + '</td><td>' + act + '</td></tr>';
      }).join('') || UI.emptyRow(5, { icon: 'link', title: (F.maps || []).length ? 'موردی با این فیلتر نیست' : 'هنوز کالایی از سپیدز دریافت نشده', hint: (F.maps || []).length ? '' : 'اول «دریافت فروش کالا از سپیدز» را بزنید.' });
      pg($('#fc-mpager'), list.length, 'm');
      $('#fc-mall').disabled = !list.some(function (m) { return !m.ignored && mapSugg(m); });
      var ein = $('#fc-ein'); if (ein) ein.focus();
    }
    async function saveMaps(items, msg) {
      var r = await App.put('/api/hifo/item-maps', { items: items });
      if (!r.ok) return toast((r.data && r.data.message) || 'ذخیره‌ی اتصال ناموفق بود.', 1);
      F.maps = r.data || []; F.editing = null;
      renderMaps();
      toast(msg || 'اتصال ذخیره شد');
      if (F.data) load();
    }
    async function confirmAll() {
      var list = filteredMaps().filter(function (m) { return !m.ignored && mapSugg(m); });
      if (!list.length) return;
      var ok = await UI.confirm({ title: 'تأیید پیشنهادها', message: fa(list.length) + ' پیشنهاد اتصال نمایش‌داده‌شده تأیید شود؟ پیش از تأیید، پیشنهادها را بررسی کنید.', confirmText: 'تأیید همه', cancelText: 'انصراف', icon: 'checks' });
      if (!ok) return;
      saveMaps(list.map(function (m) { return { itemNumber: m.itemNumber, pfaId: mapSugg(m).id, ignored: false }; }), fa(list.length) + ' اتصال تأیید شد');
    }
    function findMap(num) {
      $('#fc-mq').value = String(num); $('#fc-mf').value = 'all'; F.page.m = 1; F.editing = +num;
      renderMaps();
      $('#fc-maps').scrollIntoView({ behavior: 'smooth', block: 'start' });
    }

    function init() {
      F.inited = true;
      var t = H.today || J.todayTehran();
      J.setJ($('#fc-from'), isoAdd(t, -7)); J.setJ($('#fc-to'), isoAdd(t, -1));
      $('#fc-go').onclick = load;
      $('#fc-branch').onchange = load;
      $('#fc-fetch').onclick = fetchStart;
      $('#fc-xls').onclick = function () { if (F.lastQs) App.download('/api/hifo/food-cost/excel?' + F.lastQs, 'hifo-food-cost.xlsx'); };
      $('#fc-q').addEventListener('input', function () { F.page.d = 1; renderDishes(); });
      $('#fc-filter').addEventListener('change', function () { F.page.d = 1; renderDishes(); });
      $('#fc-mq').addEventListener('input', function () { F.page.m = 1; renderMaps(); });
      $('#fc-mf').addEventListener('change', function () { F.page.m = 1; renderMaps(); });
      $('#fc-mall').onclick = confirmAll;
      $('#hf-p-fc').addEventListener('click', function (e) {
        var p = e.target.closest('[data-fcpg]');
        if (p) { if (p.disabled) return; F.page[p.dataset.fcpg] = +p.dataset.to; return p.dataset.fcpg === 'd' ? renderDishes() : p.dataset.fcpg === 'u' ? renderUnlinked() : renderMaps(); }
        var ok = e.target.closest('[data-fcok]');
        if (ok) return saveMaps([{ itemNumber: +ok.dataset.fcok, pfaId: +ok.dataset.pfa, ignored: false }], 'اتصال تأیید شد');
        var ig = e.target.closest('[data-fcign]');
        if (ig) return saveMaps([{ itemNumber: +ig.dataset.fcign, pfaId: null, ignored: true }], 'کالا نادیده گرفته شد');
        var un = e.target.closest('[data-fcun]');
        if (un) return saveMaps([{ itemNumber: +un.dataset.fcun, pfaId: null, ignored: false }], 'اتصال برداشته شد');
        var ed = e.target.closest('[data-fcedit]');
        if (ed) { F.editing = +ed.dataset.fcedit; return renderMaps(); }
        if (e.target.closest('[data-fcecancel]')) { F.editing = null; return renderMaps(); }
        var es = e.target.closest('[data-fcesave]');
        if (es) {
          var mm = /\[#(\d+)\]\s*$/.exec(($('#fc-ein').value || '').trim());
          var c = mm ? F.candBy[mm[1]] : null;
          if (!c) return toast('کالای ERP را از فهرست پیشنهادی انتخاب کنید.', 1);
          return saveMaps([{ itemNumber: +es.dataset.fcesave, pfaId: c.pfaId, ignored: false }], 'اتصال ذخیره شد');
        }
        var fd = e.target.closest('[data-fcfind]');
        if (fd) return findMap(fd.dataset.fcfind);
        var det = e.target.closest('[data-fcdet]');
        if (det) return openBreakdown(det);
        var tr = e.target.closest('tr[data-fcrow]');
        if (tr) { var id = tr.dataset.fcrow; F.open[id] = !F.open[id]; return renderDishes(); }
      });
      $('#hf-p-fc').addEventListener('keydown', function (e) {
        if (e.key === 'Enter' && e.target.id === 'fc-ein') { var b = $('[data-fcesave]'); if (b) b.click(); }
      });
    }

    return {
      open: function () {
        applyRole();
        if (!F.inited) { init(); load(); resume(); }
        if (isAdmin() && !F.maps) loadMaps();
      }
    };
  })();

  /* ---------- برند و منو ----------
     api/hifo/brands، menus، assignments (مشاهده: Admin، Finance، Viewer؛ ویرایش: Admin، Finance)،
     brand-menu-report (گزارش) و brand-menu-report/excel (Admin، Finance). */
  var BM = (function () {
    var B = { inited: false, tree: null, dishes: null, sel: {}, menuFilter: null, page: { d: 1, r: 1 }, data: null, seq: 0, treeSeq: 0, dishSeq: 0, open: {}, lastQs: null, expandAll: false };
    function pctTxt(p) { return Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + '٪'; }
    function pctCls(p, rl) { return fcCls(p, rl); }
    function pctCell(p, why, rl) {
      if (p == null) return '<span class="muted">—</span>' + (why ? '<span class="fc-why">' + esc(why) + '</span>' : '');
      return '<span class="fc-pct ' + pctCls(p, rl) + '"' + (rl != null ? ' title="ردلاین برند: ' + rlTxt(rl) + '"' : '') + '>' + pctTxt(p) + '</span>';
    }
    function isoAdd(iso, days) { var d = new Date(iso + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + days); return d.toISOString().slice(0, 10); }
    function today() { return H.today || J.todayTehran(); }
    function err(r, m) { return (r && r.data && r.data.message) || m; }
    function pg(host, total, key) {
      var pages = Math.max(1, Math.ceil(total / PAGE));
      if (B.page[key] > pages) B.page[key] = pages;
      var p = B.page[key];
      if (pages <= 1) { host.innerHTML = total ? '<span class="muted">' + fa(total) + ' ردیف</span>' : ''; return; }
      host.innerHTML = '<button type="button" class="btn ghost sm" data-bmpg="' + key + '" data-to="' + (p - 1) + '"' + (p <= 1 ? ' disabled' : '') + '>' + UI.icon('chevron-right') + 'قبلی</button>' +
        '<span class="muted">صفحه‌ی ' + fa(p) + ' از ' + fa(pages) + ' — ' + fa(total) + ' ردیف</span>' +
        '<button type="button" class="btn ghost sm" data-bmpg="' + key + '" data-to="' + (p + 1) + '"' + (p >= pages ? ' disabled' : '') + '>بعدی' + UI.icon('chevron-left') + '</button>';
    }
    function pslice(list, key) { var p = B.page[key]; return list.slice((p - 1) * PAGE, p * PAGE); }
    function menuById(id) {
      var hit = null;
      (B.tree || []).forEach(function (b) { b.menus.forEach(function (m) { if (m.id === id) hit = { menu: m, brand: b }; }); });
      return hit;
    }

    /* ---- درخت برند → منو ---- */
    async function loadTree() {
      var seq = ++B.treeSeq;
      var r = await App.get('/api/hifo/brands');
      if (seq !== B.treeSeq) return; // پاسخ کهنه
      if (!r.ok) { $('#bm-tree').innerHTML = '<p class="muted">' + esc(err(r, 'برندها دریافت نشد.')) + '</p>'; return; }
      B.tree = r.data || [];
      renderTree();
    }
    function setTree(data) { if (data) { B.treeSeq++; B.tree = data; renderTree(); } }
    function renderTree() {
      var all = B.tree || [], showOff = $('#bm-inactive').checked, w = canWrite();
      $('#bm-seed').hidden = !w || all.length > 0;
      var list = all.filter(function (b) { return showOff || b.isActive; });
      if (!list.length) {
        $('#bm-tree').innerHTML = '<div class="empty-st"><span class="ei">' + UI.icon('building-store') + '</span><b>' + (all.length ? 'برند فعالی نیست' : 'هنوز برندی تعریف نشده') + '</b>' +
          '<span>' + (all.length ? '«نمایش غیرفعال‌ها» را بزنید.' : w ? 'برند تازه اضافه کنید یا «ساخت برندها از شعب سپیدز» را بزنید.' : 'مدیر مالی یا مدیر سیستم برندها را تعریف می‌کند.') + '</span></div>';
        return;
      }
      $('#bm-tree').innerHTML = list.map(function (b) {
        var menus = b.menus.filter(function (m) { return showOff || m.isActive; });
        var bAct = w ? '<span class="bm-acts">' +
          '<button type="button" class="btn ghost sm" data-bmaddmenu="' + b.id + '" title="افزودن منو">' + UI.icon('plus') + '<span class="sr-only">افزودن منو به ' + esc(b.title) + '</span></button>' +
          '<button type="button" class="btn ghost sm" data-bmren="b' + b.id + '" title="ویرایش نام و ردلاین">' + UI.icon('pencil') + '<span class="sr-only">ویرایش نام و ردلاین فودکاست ' + esc(b.title) + '</span></button>' +
          '<button type="button" class="btn ghost sm" data-bmtog="b' + b.id + '" title="' + (b.isActive ? 'غیرفعال کردن' : 'فعال کردن') + '">' + UI.icon(b.isActive ? 'eye-off' : 'eye') + '<span class="sr-only">' + (b.isActive ? 'غیرفعال کردن ' : 'فعال کردن ') + esc(b.title) + '</span></button>' +
          (b.hasHistory ? '' : '<button type="button" class="btn ghost sm" data-bmdel="b' + b.id + '" title="حذف">' + UI.icon('trash') + '<span class="sr-only">حذف ' + esc(b.title) + '</span></button>') +
          '</span>' : '';
        var rlB = b.foodCostRedlinePct != null ? '<span class="bm-rl" title="ردلاین فودکاست ٪ برند">ردلاین ' + rlTxt(b.foodCostRedlinePct) + '</span>' : '';
        return '<div class="bm-brand' + (b.isActive ? '' : ' off') + '"><div class="bm-bh"><b>' + esc(b.title) + '</b>' + rlB + (b.isActive ? '' : '<span class="fc-st ign">غیرفعال</span>') + bAct + '</div>' +
          (menus.length ? '<ul class="bm-menus">' + menus.map(function (m) {
            var mAct = w ? '<span class="bm-acts">' +
              '<button type="button" class="btn ghost sm" data-bmren="m' + m.id + '" title="تغییر نام">' + UI.icon('pencil') + '<span class="sr-only">تغییر نام ' + esc(m.title) + '</span></button>' +
              '<button type="button" class="btn ghost sm" data-bmtog="m' + m.id + '" title="' + (m.isActive ? 'غیرفعال کردن' : 'فعال کردن') + '">' + UI.icon(m.isActive ? 'eye-off' : 'eye') + '<span class="sr-only">' + (m.isActive ? 'غیرفعال کردن ' : 'فعال کردن ') + esc(m.title) + '</span></button>' +
              (m.hasHistory ? '' : '<button type="button" class="btn ghost sm" data-bmdel="m' + m.id + '" title="حذف">' + UI.icon('trash') + '<span class="sr-only">حذف ' + esc(m.title) + '</span></button>') +
              '</span>' : '';
            return '<li class="' + (m.isActive ? '' : 'off') + (B.menuFilter === m.id ? ' sel' : '') + '"><button type="button" class="bm-mbtn" data-bmmenu="' + m.id + '" aria-pressed="' + (B.menuFilter === m.id) + '">' +
              esc(m.title) + ' <small class="muted">(' + fa(m.currentDishes) + ' غذا)</small>' + (m.isActive ? '' : ' <span class="fc-st ign">غیرفعال</span>') + '</button>' + mAct + '</li>';
          }).join('') + '</ul>' : '<p class="muted bm-nomenu">منویی ندارد.</p>') + '</div>';
      }).join('');
    }
    async function addBrand() {
      var t = $('#bm-newbrand').value.trim();
      if (!t) return toast('عنوان برند را وارد کنید.', 1);
      var rl = rlParse($('#bm-newredline').value);
      if (rl.error) { $('#bm-newredline').focus(); return toast(rl.error, 1); }
      var body = { title: t };
      if (rl.value != null) body.foodCostRedlinePct = rl.value;
      var r = await App.post('/api/hifo/brands', body);
      if (!r.ok) return toast(err(r, 'افزودن برند ناموفق بود.'), 1);
      $('#bm-newbrand').value = ''; $('#bm-newredline').value = '';
      setTree(r.data.tree); toast('برند «' + t + '» اضافه شد' + (rl.value != null ? ' (ردلاین ' + rlTxt(rl.value) + ')' : ''));
    }
    async function addMenu(brandId) {
      var b = (B.tree || []).find(function (x) { return x.id === brandId; });
      var t = await UI.prompt({ title: 'منوی تازه' + (b ? ' برای «' + b.title + '»' : ''), input: { label: 'عنوان منو', value: '', maxlength: 200 }, confirmText: 'افزودن', cancelText: 'انصراف', icon: 'plus' });
      if (t == null || !t.trim()) return;
      var r = await App.post('/api/hifo/menus', { brandId: brandId, title: t.trim() });
      if (!r.ok) return toast(err(r, 'افزودن منو ناموفق بود.'), 1);
      setTree(r.data.tree); toast('منوی «' + t.trim() + '» اضافه شد');
    }
    function target(code) {
      var id = +code.slice(1);
      if (code[0] === 'b') { var b = (B.tree || []).find(function (x) { return x.id === id; }); return b ? { kind: 'brands', item: b, what: 'برند' } : null; }
      var m = menuById(id); return m ? { kind: 'menus', item: m.menu, what: 'منو' } : null;
    }
    async function rename(code) {
      var t = target(code); if (!t) return;
      if (t.kind === 'brands') return editBrand(t.item);
      var v = await UI.prompt({ title: 'تغییر نام ' + t.what, input: { label: 'عنوان', value: t.item.title, maxlength: 200 }, confirmText: 'ذخیره', cancelText: 'انصراف', icon: 'pencil' });
      if (v == null || !v.trim() || v.trim() === t.item.title) return;
      var r = await App.put('/api/hifo/' + t.kind + '/' + t.item.id, { title: v.trim() });
      if (!r.ok) return toast(err(r, 'تغییر نام ناموفق بود.'), 1);
      setTree(r.data); toast('نام ذخیره شد'); loadDishes(); if (B.data) load();
    }
    /** ویرایش برند: عنوان + ردلاین فودکاست ٪ (خالی = بدون ردلاین). فقط فیلدهای تغییرکرده فرستاده می‌شوند. */
    async function editBrand(b) {
      var oldRl = b.foodCostRedlinePct;
      var v = await UI.prompt({
        title: 'ویرایش برند «' + b.title + '»', icon: 'pencil', confirmText: 'ذخیره', cancelText: 'انصراف',
        inputs: [
          { label: 'عنوان', value: b.title, maxlength: 200 },
          { label: 'ردلاین فودکاست ٪ (اختیاری)', value: oldRl != null ? Number(oldRl).toLocaleString('fa-IR', { maximumFractionDigits: 2, useGrouping: false }) : '', maxlength: 6, inputmode: 'decimal', placeholder: 'مثلاً ۳۲', hint: 'خالی = بدون ردلاین (رنگ‌بندی ۳۰/۴۰). روی نمودار برندها خط‌چین قرمز می‌شود.' }
        ],
        validate: function (vals) {
          if (!vals[0].trim()) return { message: 'عنوان برند را وارد کنید.', field: 0 };
          var e = rlParse(vals[1]).error;
          return e ? { message: e, field: 1 } : '';
        }
      });
      if (v == null) return;
      var title = v[0].trim(), rl = rlParse(v[1]), body = {};
      if (!title || rl.error) return;
      if (title !== b.title) body.title = title;
      if (rl.empty) { if (oldRl != null) body.clearRedline = true; }
      else if (rl.value !== oldRl) body.foodCostRedlinePct = rl.value;
      if (!Object.keys(body).length) return;
      var r = await App.put('/api/hifo/brands/' + b.id, body);
      if (!r.ok) return toast(err(r, 'ذخیره‌ی برند ناموفق بود.'), 1);
      setTree(r.data);
      toast(body.title ? 'برند ذخیره شد' : body.clearRedline ? 'ردلاین برداشته شد' : 'ردلاین ذخیره شد');
      if (body.title) loadDishes();
      if (B.data) load();
      // نتیجه‌ی مدل دوم در حافظه: فقط ردلاین برند به‌روز می‌شود (بدون محاسبه‌ی دوباره)
      if ('clearRedline' in body || 'foodCostRedlinePct' in body) M2.setRedline(b.id, body.clearRedline ? null : body.foodCostRedlinePct);
    }
    async function toggle(code) {
      var t = target(code); if (!t) return;
      if (t.item.isActive) {
        var ok = await UI.confirm({ title: 'غیرفعال کردن ' + t.what, message: '«' + t.item.title + '» غیرفعال شود؟ در گزارش‌های گذشته می‌ماند ولی برای تخصیص تازه انتخاب نمی‌شود.' + (t.kind === 'brands' ? ' منوهایش همان‌طور می‌مانند، ولی تا برند غیرفعال است تخصیص تازه به آن‌ها ممکن نیست.' : ''), confirmText: 'غیرفعال شود', cancelText: 'انصراف', icon: 'eye-off' });
        if (!ok) return;
      }
      var r = await App.put('/api/hifo/' + t.kind + '/' + t.item.id, { isActive: !t.item.isActive });
      if (!r.ok) return toast(err(r, 'ذخیره ناموفق بود.'), 1);
      setTree(r.data); toast(t.item.isActive ? 'غیرفعال شد' : 'فعال شد'); if (B.data) load();
    }
    async function remove(code) {
      var t = target(code); if (!t) return;
      var ok = await UI.confirm({ title: 'حذف ' + t.what, message: '«' + t.item.title + '» حذف شود؟' + (t.kind === 'brands' ? ' منوهای خالی آن هم حذف می‌شوند.' : ''), confirmText: 'حذف', cancelText: 'انصراف', danger: true, icon: 'trash' });
      if (!ok) return;
      var r = await App.del('/api/hifo/' + t.kind + '/' + t.item.id);
      if (!r.ok) return toast(err(r, 'حذف ناموفق بود.'), 1);
      if (t.kind === 'menus' && B.menuFilter === t.item.id) B.menuFilter = null;
      setTree(r.data); toast('حذف شد'); if (B.data) load();
    }
    async function seed() {
      var ok = await UI.confirm({ title: 'ساخت برندها از شعب سپیدز', message: 'برای هر شعبه‌ی نگاشت‌شده‌ی سپیدز (نه «نادیده») یک برند با «منوی اصلی» ساخته می‌شود. هیچ غذایی خودکار تخصیص نمی‌یابد و همه‌چیز بعداً قابل ویرایش است.', confirmText: 'بساز', cancelText: 'انصراف', icon: 'wand' });
      if (!ok) return;
      var r = await App.post('/api/hifo/brands/seed', {});
      if (!r.ok) return toast(err(r, 'ساخت برندها ناموفق بود.'), 1);
      setTree(r.data.tree); toast(r.data.message, !r.data.created);
    }

    /* ---- غذاها و جابه‌جایی ---- */
    async function loadDishes() {
      var seq = ++B.dishSeq;
      if (!B.dishes) UI.skeleton($('#bm-dbody'), canWrite() ? 6 : 5, 5);
      var r = await App.get('/api/hifo/assignments/dishes');
      if (seq !== B.dishSeq) return; // پاسخ کهنه
      $('#bm-dbody').removeAttribute('aria-busy');
      if (!r.ok) { $('#bm-dbody').innerHTML = UI.emptyRow(6, { icon: 'alert-circle', title: 'غذاها دریافت نشد', hint: err(r, '') }); return; }
      B.dishes = r.data || [];
      var keep = {}; B.dishes.forEach(function (d) { if (B.sel[d.pfaId] && d.assignable) keep[d.pfaId] = true; }); B.sel = keep;
      renderDishes();
    }
    function filteredDishes() {
      var q = norm($('#bm-dq').value), f = $('#bm-df').value;
      return (B.dishes || []).filter(function (d) {
        if (q && (norm(d.title) + ' ' + norm(d.code) + ' ' + norm(d.menuTitle) + ' ' + norm(d.brandTitle)).indexOf(q) < 0) return false;
        if (f === 'none') return !d.menuId;
        if (f === 'assigned') return !!d.menuId;
        if (f === 'linked') return d.linked;
        if (f === 'menu') return B.menuFilter != null && d.menuId === B.menuFilter;
        return true;
      });
    }
    function renderDishes() {
      var w = canWrite(), list = filteredDishes(), cols = w ? 6 : 5;
      var rows = pslice(list, 'd');
      $('#bm-dbody').innerHTML = rows.map(function (d) {
        // غذای غیرقابل‌تخصیص (نیمه‌ساخته، یا در هیچ اجرای HIFO نیست): بدون انتخاب و جابه‌جایی، با علت
        return '<tr>' + (w ? '<td><label class="sr-only" for="bm-c' + d.pfaId + '">انتخاب ' + esc(d.title) + '</label><input type="checkbox" id="bm-c' + d.pfaId + '" data-bmsel="' + d.pfaId + '"' + (B.sel[d.pfaId] ? ' checked' : '') + (d.assignable ? '' : ' disabled') + '></td>' : '') +
          '<td>' + esc(d.code) + '</td><td><b>' + esc(d.title) + '</b>' + (d.linked ? '' : '<div class="fc-src">به سپیدز متصل نیست</div>') +
          (d.assignable ? '' : '<div class="warn">قابل تخصیص نیست: ' + esc(d.notAssignableReason || '') + '</div>') + '</td>' +
          '<td>' + (d.menuId ? esc(d.brandTitle) + ' › <b>' + esc(d.menuTitle) + '</b>' + (d.menuActive ? '' : ' <span class="fc-st ign">منوی غیرفعال</span>') : '<span class="fc-st none">تخصیص‌نشده</span>') + '</td>' +
          '<td>' + (d.effectiveFrom ? esc(J.isoToJ(d.effectiveFrom)) : '—') + '</td>' +
          '<td><div class="fc-act">' + (w && d.assignable ? '<button type="button" class="btn soft sm" data-bmmove="' + d.pfaId + '">' + UI.icon('arrows-exchange') + (d.menuId ? 'جابه‌جایی' : 'تخصیص') + '</button>' : '') +
          (d.historyCount ? '<button type="button" class="btn ghost sm" data-bmhist="' + d.pfaId + '">' + UI.icon('history') + 'سابقه</button>' : '') + '</div></td></tr>';
      }).join('') || UI.emptyRow(cols, (B.dishes || []).length
        ? { icon: 'filter', title: 'موردی با این فیلتر نیست', hint: $('#bm-df').value === 'menu' && B.menuFilter == null ? 'یک منو را در درخت انتخاب کنید.' : 'جستجو یا فیلتر را تغییر دهید.' }
        : { icon: 'tools-kitchen-2', title: 'غذایی نیست', hint: 'غذاها از محصولات نهایی آخرین اجرای HIFO ذخیره‌شده می‌آیند.' });
      pg($('#bm-dpager'), list.length, 'd');
      var n = Object.keys(B.sel).length;
      $('#bm-bulk').disabled = !n;
      $('#bm-bulk').lastChild.textContent = n ? 'جابه‌جایی ' + fa(n) + ' غذای انتخاب‌شده' : 'جابه‌جایی انتخاب‌شده‌ها';
      $('#bm-dall').checked = rows.length > 0 && rows.filter(function (d) { return d.assignable; }).every(function (d) { return B.sel[d.pfaId]; });
    }
    function menuOptions(cur) {
      return (B.tree || []).filter(function (b) { return b.isActive; }).map(function (b) {
        var ms = b.menus.filter(function (m) { return m.isActive; });
        if (!ms.length) return '';
        return '<optgroup label="' + esc(b.title) + '">' + ms.map(function (m) { return '<option value="' + m.id + '"' + (m.id === cur ? ' selected' : '') + '>' + esc(m.title) + '</option>'; }).join('') + '</optgroup>';
      }).join('');
    }
    function histHtml(rows) {
      if (!rows || !rows.length) return '<p class="muted">هنوز به منویی تخصیص نیافته است.</p>';
      return '<div class="tbl-wrap"><table><thead><tr><th>برند › منو</th><th>از تاریخ</th><th>تا تاریخ</th><th>ثبت</th></tr></thead><tbody>' + rows.map(function (h) {
        return '<tr><td>' + esc(h.brandTitle) + ' › <b>' + esc(h.menuTitle) + '</b>' + (h.menuActive ? '' : ' <span class="fc-st ign">غیرفعال</span>') + '</td>' +
          '<td>' + esc(J.isoToJ(h.effectiveFrom)) + '</td><td>' + (h.effectiveTo ? esc(J.isoToJ(h.effectiveTo)) : 'اکنون') + '</td>' +
          '<td>' + esc(h.createdBy) + '<div class="muted">' + esc(dtFa(h.createdAt)) + '</div></td></tr>';
      }).join('') + '</tbody></table></div>';
    }
    function openDrawer(html, focusSel) {
      var trigger = document.activeElement;
      $('#drawer-in').innerHTML = html;
      $('#drawer').classList.add('open');
      $('#dclose').onclick = function () {
        $('#drawer').classList.remove('open');
        if (trigger && document.contains(trigger) && trigger.focus) trigger.focus();
      };
      var f = focusSel ? $(focusSel) : null;
      (f || $('#dclose')).focus();
    }
    async function history(pfaId) {
      var d = (B.dishes || []).find(function (x) { return x.pfaId === pfaId; });
      var r = await App.get('/api/hifo/assignments/' + pfaId);
      if (!r.ok) return toast(err(r, 'سابقه دریافت نشد.'), 1);
      openDrawer('<div class="d-head"><div><h1 id="d-title">' + esc(d ? d.title : '#' + pfaId) + '</h1><p class="sub">' + esc(d ? d.code : '') + ' — سابقه‌ی منو</p></div>' +
        '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' + histHtml(r.data));
    }
    async function moveDialog(pfaIds) {
      if (!pfaIds.length) return;
      var opts = menuOptions(null);
      if (!opts) return toast('منوی فعالی نیست؛ ابتدا برند و منو تعریف کنید.', 1);
      var one = pfaIds.length === 1 ? (B.dishes || []).find(function (x) { return x.pfaId === pfaIds[0]; }) : null;
      var hist = '';
      if (one && one.historyCount) {
        var r = await App.get('/api/hifo/assignments/' + one.pfaId);
        hist = r.ok ? '<h2 class="fc-h">' + UI.icon('history') + 'سابقه</h2>' + histHtml(r.data) : '';
      }
      var title = one ? one.title : fa(pfaIds.length) + ' غذا';
      openDrawer('<div class="d-head"><div><h1 id="d-title">' + (one && one.menuId ? 'جابه‌جایی ' : 'تخصیص ') + esc(title) + '</h1>' +
        '<p class="sub">' + (one ? esc(one.code) + ' — منوی فعلی: ' + (one.menuId ? esc(one.brandTitle) + ' › ' + esc(one.menuTitle) : 'تخصیص‌نشده') : 'غذاهای انتخاب‌شده') + '</p></div>' +
        '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
        '<div class="row bm-move"><div class="field"><label for="bm-mto">منوی مقصد</label><select id="bm-mto"><option value="">— منو را انتخاب کنید —</option>' + opts + '</select></div>' +
        '<div class="field"><label for="bm-mdate">تاریخ اعتبار</label><input id="bm-mdate" class="jdate" autocomplete="off"></div>' +
        '<button type="button" class="btn primary" id="bm-msave">' + UI.icon('device-floppy') + 'ذخیره</button></div>' +
        '<p class="hint">جابه‌جایی از تاریخ انتخاب‌شده به بعد اعمال می‌شود؛ فروش قبل از آن تاریخ در منوی قبلی می‌ماند. تاریخ اعتبار بعد از امروز نمی‌شود و جابه‌جایی دوباره در همان تاریخ، قبلی را جایگزین می‌کند.</p>' + hist, '#bm-mto');
      J.setJ($('#bm-mdate'), today());
      $('#bm-msave').onclick = async function () {
        var iso = J.jval($('#bm-mdate'));
        if (!iso) return toast('تاریخ را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1);
        if (iso > today()) return toast('تاریخ اعتبار نمی‌تواند بعد از امروز باشد.', 1);
        if (!$('#bm-mto').value) return toast('منوی مقصد را انتخاب کنید.', 1);
        this.disabled = true;
        var res = await App.post('/api/hifo/assignments', { pfaIds: pfaIds, menuId: +$('#bm-mto').value, effectiveFrom: iso });
        this.disabled = false;
        if (!res.ok) return toast(err(res, 'ذخیره ناموفق بود.'), 1);
        $('#dclose').click();
        pfaIds.forEach(function (p) { delete B.sel[p]; });
        var rd = res.data || {}, notes = rd.notes || [];
        toast(fa(rd.saved || 0) + ' غذا از ' + J.isoToJ(iso) + ' به منو رفت' + (rd.skipped ? '؛ ' + fa(rd.skipped) + ' غذا از قبل در همین منو بود (بدون تغییر)' : ''));
        // غذاهای دارای تخصیص بعدتر: این جابه‌جایی فقط تا روز قبل از آن اعمال می‌شود
        UI.status($('#bm-status'), notes.join(' '), notes.length ? 'err' : undefined);
        loadDishes(); loadTree(); if (B.data) load();
      };
    }

    /* ---- گزارش ---- */
    function range() { return [J.jval($('#bm-from')), J.jval($('#bm-to'))]; }
    async function load() {
      var r0 = range();
      if (!r0[0] || !r0[1]) return toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1);
      var b = $('#bm-branch').value;
      var q = 'from=' + encodeURIComponent(r0[0]) + '&to=' + encodeURIComponent(r0[1]) + (b ? '&branchId=' + encodeURIComponent(b) : '');
      var seq = ++B.seq;
      UI.skeleton($('#bm-rbody'), 7, 5);
      var r = await App.get('/api/hifo/brand-menu-report?' + q);
      if (seq !== B.seq) return;
      $('#bm-rbody').removeAttribute('aria-busy');
      if (!r.ok || !r.data) {
        B.data = null; B.lastQs = null; $('#bm-xls').disabled = true; renderReport();
        UI.status($('#bm-status'), err(r, 'گزارش برند و منو دریافت نشد.'), 'err'); return;
      }
      B.data = r.data; B.lastQs = q; B.page.r = 1;
      $('#bm-xls').disabled = false;
      UI.status($('#bm-status'), '');
      var sel = $('#bm-branch'), cur0 = sel.value;
      sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (B.data.branchOptions || []).map(function (o) {
        return '<option value="' + o.id + '"' + (String(o.id) === cur0 ? ' selected' : '') + '>' + esc(o.title) + '</option>';
      }).join('');
      renderReport();
    }
    function cov(g) {
      var parts = [];
      if (g.dishesWithoutFc) parts.push(fa(g.dishesWithoutFc) + ' غذا بدون فودکاست');
      if (g.uncoveredNet > 0.5 || g.uncoveredNet < -0.5) parts.push('فروش بیرون از فودکاست: ' + moneyU(g.uncoveredNet));
      return parts.length ? '<span class="fc-why">' + parts.join('<br>') + '</span>' : '<span class="muted">کامل</span>';
    }
    function groupRow(g, level, key, opened, title) {
      return '<tr class="click bm-l' + level + (opened ? ' fc-open' : '') + '" data-bmtg="' + key + '" aria-expanded="' + opened + '" tabindex="0" role="button">' +
        '<td><span class="fc-caret" aria-hidden="true">' + UI.icon('chevron-left') + '</span>' + title + (g.isActive === false ? ' <span class="fc-st ign">غیرفعال</span>' : '') + '</td>' +
        '<td class="n">' + moneyU(g.netSales) + '</td><td class="n">' + moneyU(g.coveredNet) + '</td><td class="n">' + moneyU(g.hifoCostTotal) + '</td>' +
        '<td class="n">' + pctCell(g.foodCostPct, null, g.foodCostRedlinePct) + '</td><td class="n">' + fa(g.dishCount) + '</td><td>' + cov(g) + '</td></tr>';
    }
    function dishRow(l, rl) {
      var ws = l.warnings || [];
      var span = l.firstDay === B.data.from && l.lastDay === B.data.to ? '' : '<div class="fc-src">فروش ' + esc(J.isoToJ(l.firstDay)) + (l.lastDay !== l.firstDay ? ' تا ' + esc(J.isoToJ(l.lastDay)) : '') + '</div>';
      return '<tr class="bm-l3"><td>' + esc(l.code) + ' — <b>' + esc(l.title) + '</b>' + span +
        (ws.length ? '<div class="warn" title="' + esc(ws.join('\n')) + '">' + esc(ws[0]) + (ws.length > 1 ? ' (+' + fa(ws.length - 1) + ')' : '') + '</div>' : '') + '</td>' +
        '<td class="n">' + moneyU(l.netSales) + '</td><td class="n">' + (l.foodCostPct != null ? moneyU(l.coveredNet) : '—') + '</td><td class="n">' + moneyU(l.hifoCostTotal) +
        (l.hifoCost != null ? '<small class="hf-cnt">' + moneyU(l.hifoCost) + ' هر ' + esc(l.unit || 'واحد') + ' × ' + fa2(l.quantity) + '</small>' : '') + '</td>' +
        '<td class="n">' + pctCell(l.foodCostPct, l.reason, rl) + (l.incomplete ? '<span class="inc-tag">ناقص</span>' : '') + '</td><td></td><td></td></tr>';
    }
    function renderReport() {
      var d = B.data;
      var assigned = d ? d.totalNetSales - d.unassigned.netSales : 0;
      var match = d && d.totalFoodCostPct === d.fcTotalFoodCostPct && Math.abs(d.totalNetSales - d.fcLinkedNetSales) < 0.01;
      UI.kpis($('#bm-kpis'), [
        { label: 'فودکاست ٪ کل', value: d && d.totalFoodCostPct != null ? pctTxt(d.totalFoodCostPct) : '—', hint: d ? (match ? 'برابر با جمع تب «فودکاست ٪ (سپیدز)»' : 'تب فودکاست: ' + (d.fcTotalFoodCostPct != null ? pctTxt(d.fcTotalFoodCostPct) : '—')) : '', icon: 'percentage', accent: true },
        { label: 'برندها', value: d ? fa(d.brands.length) : '—', hint: d ? fa(d.brands.reduce(function (s, b) { return s + b.menus.length; }, 0)) + ' منو' : '', icon: 'building-store' },
        { label: 'فروش خالص تخصیص‌یافته', amount: d ? inCur(assigned) : null, unit: cur(), value: d ? null : '—', hint: d ? 'کل غذاهای متصل: ' + fa(inCur(d.totalNetSales)) + ' ' + cur() : '', icon: 'cash' },
        { label: 'تخصیص‌نشده', amount: d ? inCur(d.unassigned.netSales) : null, unit: cur(), value: d ? null : '—', hint: d ? fa(d.unassigned.dishCount) + ' غذا' : '', icon: 'alert-triangle' }
      ]);
      var ws = [];
      if (d) {
        if (!d.hifoRuns.length) ws.push('هیچ اجرای HIFO ذخیره‌شده‌ای تا پایان بازه نیست.');
        if (d.missingDays.length) ws.push('فروش کالای ' + fa(d.missingDays.length) + ' روز از بازه هنوز از سپیدز دریافت نشده (از تب «فودکاست ٪ (سپیدز)» دریافت کنید).');
        if (d.unassigned.dishCount) ws.push(fa(d.unassigned.dishCount) + ' غذای فروخته‌شده در بخشی از بازه منو نداشته؛ زیر «تخصیص‌نشده» آمده و در جمع کل هست.');
        if (d.unlinkedNetSales) ws.push('فروش کالاهای سپیدزِ اتصال‌نشده (' + fa(inCur(d.unlinkedNetSales)) + ' ' + cur() + ') در هیچ برند و منویی نیست.');
      }
      $('#bm-warns').innerHTML = ws.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
      $('#bm-warns').hidden = !ws.length;
      $('#bm-cur').textContent = 'مبالغ به ' + cur() + '؛ رنگ فودکاست: برند دارای ردلاین → قرمز بالاتر از ردلاین، سبز تا ردلاین؛ بقیه سبز ≤ ۳۰٪، نارنجی ≤ ۴۰٪، قرمز > ۴۰٪';
      // نمودار فقط با داده‌ی تازه (جستجو، صفحه و باز/بسته کردن دوباره نمی‌کشندش)
      if (B.chartData !== d || B.chartData === undefined) { B.chartData = d; brandFcChart('bm', d ? d.brands : null, pctTxt); }
      var body = $('#bm-rbody');
      if (!d) { body.innerHTML = UI.emptyRow(7, { icon: 'percentage', title: 'هنوز گزارشی نیست', hint: 'بازه را انتخاب و «نمایش» را بزنید.' }); $('#bm-rpager').innerHTML = ''; return; }
      var q = norm($('#bm-rq').value);
      var hit = function (s) { return !q || norm(s).indexOf(q) >= 0; };
      var dishHit = function (l) { return hit(l.title + ' ' + l.code); };
      var groups = d.brands.slice();
      if (d.unassigned.dishes.length) groups.push(d.unassigned);
      groups = groups.filter(function (g) {
        if (!q || hit(g.title)) return true;
        return g.kind === 'unassigned' ? g.dishes.some(dishHit) : g.menus.some(function (m) { return hit(m.title) || m.dishes.some(dishHit); });
      });
      var isOpen = function (k) { return !!q || !!B.open[k]; };
      var html = pslice(groups, 'r').map(function (g) {
        if (g.kind === 'unassigned') {
          var ku = 'u';
          return groupRow(g, 1, ku, isOpen(ku), '<b>' + esc(g.title) + '</b>') +
            (isOpen(ku) ? g.dishes.filter(function (l) { return !q || hit(g.title) || dishHit(l); }).map(function (l) { return dishRow(l, null); }).join('') : '');
        }
        var kb = 'b' + g.id, bHit = hit(g.title);
        var h = groupRow(g, 1, kb, isOpen(kb), '<b>' + esc(g.title) + '</b>');
        if (!isOpen(kb)) return h;
        return h + g.menus.filter(function (m) { return !q || bHit || hit(m.title) || m.dishes.some(dishHit); }).map(function (m) {
          var km = 'm' + m.id, mHit = bHit || hit(m.title);
          var mh = groupRow(m, 2, km, isOpen(km), esc(m.title));
          if (!isOpen(km)) return mh;
          var ds = m.dishes.filter(function (l) { return !q || mHit || dishHit(l); });
          return mh + (ds.length ? ds.map(function (l) { return dishRow(l, g.foodCostRedlinePct); }).join('') : '<tr class="bm-l3"><td colspan="7" class="muted">در این بازه غذای فروخته‌شده‌ای در این منو نیست.</td></tr>');
        }).join('');
      }).join('');
      var total = '<tr class="bm-total"><td><b>جمع کل</b></td><td class="n"><b>' + moneyU(d.totalNetSales) + '</b></td><td class="n">' + moneyU(d.totalCoveredNet) + '</td><td class="n">' + moneyU(d.totalHifoCost) + '</td>' +
        '<td class="n">' + pctCell(d.totalFoodCostPct) + '</td><td></td><td></td></tr>';
      body.innerHTML = html ? html + total : UI.emptyRow(7, q ? { icon: 'filter', title: 'موردی با این جستجو نیست' } : { icon: 'building-store', title: 'برندی تعریف نشده و فروشی نیست', hint: 'برندها و منوها را بالا تعریف کنید.' });
      pg($('#bm-rpager'), groups.length, 'r');
      $('#bm-expand').lastChild.textContent = B.expandAll ? 'بستن همه' : 'باز کردن همه';
    }

    function init() {
      B.inited = true;
      var t = today();
      J.setJ($('#bm-from'), isoAdd(t, -7)); J.setJ($('#bm-to'), isoAdd(t, -1));
      $('#bm-go').onclick = load;
      $('#bm-branch').onchange = load;
      $('#bm-xls').onclick = function () { if (B.lastQs) App.download('/api/hifo/brand-menu-report/excel?' + B.lastQs, 'hifo-brand-menu.xlsx'); };
      $('#bm-addbrand').onclick = addBrand;
      $('#bm-newbrand').addEventListener('keydown', function (e) { if (e.key === 'Enter') addBrand(); });
      $('#bm-newredline').addEventListener('keydown', function (e) { if (e.key === 'Enter') addBrand(); });
      $('#bm-seed').onclick = seed;
      $('#bm-inactive').onchange = renderTree;
      $('#bm-dq').addEventListener('input', function () { B.page.d = 1; renderDishes(); });
      $('#bm-df').addEventListener('change', function () { B.page.d = 1; renderDishes(); });
      $('#bm-rq').addEventListener('input', function () { B.page.r = 1; renderReport(); });
      $('#bm-expand').onclick = function () {
        if (B.expandAll) B.open = {};
        else if (B.data) { B.open = { u: true }; B.data.brands.forEach(function (b) { B.open['b' + b.id] = true; b.menus.forEach(function (m) { B.open['m' + m.id] = true; }); }); }
        B.expandAll = !B.expandAll; renderReport();
      };
      $('#bm-bulk').onclick = function () { moveDialog(Object.keys(B.sel).map(Number)); };
      $('#bm-dall').onchange = function () {
        var on = this.checked;
        pslice(filteredDishes(), 'd').forEach(function (d) { if (on && d.assignable) B.sel[d.pfaId] = true; else delete B.sel[d.pfaId]; });
        renderDishes();
      };
      $('#hf-p-bm').addEventListener('keydown', function (e) {
        var tr = e.target.closest && e.target.closest('tr[data-bmtg]');
        if (!tr || (e.key !== 'Enter' && e.key !== ' ')) return;
        e.preventDefault();
        var k = tr.dataset.bmtg; B.open[k] = !B.open[k]; renderReport();
        var again = $('#bm-rbody tr[data-bmtg="' + k + '"]'); if (again) again.focus();
      });
      $('#hf-p-bm').addEventListener('change', function (e) {
        var c = e.target.closest('[data-bmsel]');
        if (c) { if (c.checked) B.sel[c.dataset.bmsel] = true; else delete B.sel[c.dataset.bmsel]; renderDishes(); }
      });
      $('#hf-p-bm').addEventListener('click', function (e) {
        var p = e.target.closest('[data-bmpg]');
        if (p) { if (p.disabled) return; B.page[p.dataset.bmpg] = +p.dataset.to; return p.dataset.bmpg === 'd' ? renderDishes() : renderReport(); }
        var a;
        if ((a = e.target.closest('[data-bmaddmenu]'))) return addMenu(+a.dataset.bmaddmenu);
        if ((a = e.target.closest('[data-bmren]'))) return rename(a.dataset.bmren);
        if ((a = e.target.closest('[data-bmtog]'))) return toggle(a.dataset.bmtog);
        if ((a = e.target.closest('[data-bmdel]'))) return remove(a.dataset.bmdel);
        if ((a = e.target.closest('[data-bmmenu]'))) {
          var id = +a.dataset.bmmenu;
          B.menuFilter = B.menuFilter === id ? null : id;
          $('#bm-df').value = B.menuFilter == null ? 'all' : 'menu';
          B.page.d = 1; renderTree(); return renderDishes();
        }
        if ((a = e.target.closest('[data-bmmove]'))) return moveDialog([+a.dataset.bmmove]);
        if ((a = e.target.closest('[data-bmhist]'))) return history(+a.dataset.bmhist);
        var tr = e.target.closest('tr[data-bmtg]');
        if (tr) { var k = tr.dataset.bmtg; B.open[k] = !B.open[k]; return renderReport(); }
      });
    }

    return {
      open: function () {
        applyRole();
        if (!B.inited) { init(); loadTree(); loadDishes(); load(); }
      }
    };
  })();

  /* ---------- فودکاست ٪ — مدل دوم ----------
     BOM معتبر هر روز فروش × قیمت HIFO مواد اولیه‌ی اجرای ذخیره‌شده‌ی روز ارزیابی.
     api/hifo/model2/runs (محاسبه‌ی پس‌زمینه؛ Admin، Finance)، model2/result و model2/dish/{pfaId} (نتیجه‌ی کش‌شده؛ Admin، Finance، Viewer)،
     model2/excel و model2/dish/{pfaId}/excel (Admin، Finance). */
  var M2 = (function () {
    var M = { inited: false, data: null, lastQs: null, seq: 0, detSeq: 0, timer: null, jobId: null, page: 1, open: {}, maxDays: 93 };
    function isoAdd(iso, days) { var d = new Date(iso + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + days); return d.toISOString().slice(0, 10); }
    function daysBetween(f, t) { return Math.round((new Date(t + 'T12:00:00Z') - new Date(f + 'T12:00:00Z')) / 864e5) + 1; }
    function today() { return H.today || J.todayTehran(); }
    function pctTxt(p) { return Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 1, maximumFractionDigits: 1 }) + '٪'; }
    function pct2(p) { return p == null ? '—' : Number(p).toLocaleString('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + '٪'; }
    function pctCls(p, rl) { return fcCls(p, rl); }
    function pctCell(p, why, inc, rl) {
      if (p == null) return '<span class="muted">—</span>' + (why ? '<span class="fc-why">' + esc(why) + '</span>' : '');
      return '<span class="fc-pct ' + pctCls(p, rl) + '"' + (rl != null ? ' title="ردلاین برند: ' + rlTxt(rl) + '"' : '') + '>' + pct2(p) + '</span>' + (inc ? '<span class="inc-tag">ناقص</span>' : '');
    }
    function deltaNum(d) { return d == null ? '—' : (d > 0 ? '+' : d < 0 ? '−' : '') + Math.abs(d).toLocaleString('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
    function deltaTxt(d) {
      if (d == null) return '<span class="muted">—</span>';
      var s = (d > 0 ? '+' : d < 0 ? '−' : '') + Math.abs(d).toLocaleString('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
      return '<span class="m2-delta ' + (d > 0.005 ? 'up' : d < -0.005 ? 'dn' : '') + '" title="مدل دوم − مدل اول (واحد درصد)">' + s + '</span>';
    }
    function inputs() {
      var b = $('#m2-branch').value;
      return { from: J.jval($('#m2-from')), to: J.jval($('#m2-to')), evalDate: J.jval($('#m2-eval')), branchId: b ? +b : null };
    }
    function qsOf(p) {
      return 'from=' + encodeURIComponent(p.from) + '&to=' + encodeURIComponent(p.to) + '&evalDate=' + encodeURIComponent(p.evalDate) + (p.branchId ? '&branchId=' + encodeURIComponent(p.branchId) : '');
    }
    function validate(p) {
      if (!p.from || !p.to || !p.evalDate) { toast('بازه و تاریخ ارزیابی را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1); return false; }
      if (p.from > p.to) { toast('«از تاریخ» بعد از «تا تاریخ» است.', 1); return false; }
      if (p.to > p.evalDate) { toast('پایان بازه باید در تاریخ ارزیابی یا قبل از آن باشد.', 1); return false; }
      if (daysBetween(p.from, p.to) > M.maxDays) { toast('حداکثر ' + fa(M.maxDays) + ' روز در هر محاسبه.', 1); return false; }
      return true;
    }
    function noRun(msg, evalDate) {
      var box = $('#m2-norun');
      if (!msg) { box.hidden = true; box.innerHTML = ''; return; }
      box.innerHTML = UI.icon('alert-triangle') + '<span>' + esc(msg) + '</span>' +
        (canWrite() ? '<button type="button" class="btn sm" id="m2-goraw">' + UI.icon('arrow-left') + 'رفتن به «قیمت مواد اولیه» برای ' + esc(J.isoToJ(evalDate)) + '</button>' : '');
      box.hidden = false;
      var go = $('#m2-goraw');
      if (go) go.onclick = function () {
        J.setJ($('#hf-date'), evalDate);
        hfModeSet('day'); // فیلد «تاریخ مبنا» فقط در حالت «روز» دیده می‌شود
        setTab('raw');
        var card = $('#hf-runcard'); if (card) { card.scrollIntoView({ behavior: 'smooth', block: 'start' }); $('#hf-date').focus(); }
      };
    }
    function setData(d, qs) {
      // اکسل و جزئیات همیشه با پارامترهای خودِ نتیجه‌ی نمایش‌داده‌شده (نه ورودی‌های فعلی فرم)
      M.data = d; M.lastQs = d ? qsOf({ from: d.from, to: d.to, evalDate: d.evalDate, branchId: d.branchId }) : null; M.page = 1; M.open = {};
      $('#m2-xls').disabled = !d;
      render();
    }

    /* ---- گزینه‌ها: شعب و اجراهای ذخیره‌شده ---- */
    async function loadOptions() {
      var r = await App.get('/api/hifo/model2/options');
      if (!r.ok || !r.data) return;
      M.maxDays = r.data.maxRangeDays || 93;
      var sel = $('#m2-branch'), cur0 = sel.value;
      sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (r.data.branchOptions || []).map(function (o) {
        return '<option value="' + o.id + '"' + (String(o.id) === cur0 ? ' selected' : '') + '>' + esc(o.title) + '</option>';
      }).join('');
      var rd = r.data.runDates || [];
      $('#m2-runs').textContent = rd.length ? 'اجراهای HIFO ذخیره‌شده (تاریخ ارزیابی باید یکی از این‌ها باشد): ' + rd.slice(0, 8).map(function (x) { return J.isoToJ(x); }).join('، ') + (rd.length > 8 ? ' و …' : '')
        : 'هنوز هیچ اجرای HIFO ذخیره نشده؛ اول در تب «قیمت مواد اولیه» محاسبه و ذخیره کنید.';
    }

    /* ---- نمایش نتیجه‌ی کش‌شده (همه‌ی نقش‌ها) ---- */
    async function show() {
      var p = inputs();
      if (!validate(p)) return;
      var q = qsOf(p), seq = ++M.seq;
      noRun(null);
      UI.skeleton($('#m2-body'), 11, 5);
      var r = await App.get('/api/hifo/model2/result?' + q);
      if (seq !== M.seq) return;
      $('#m2-body').removeAttribute('aria-busy');
      if (r.ok && r.data) { setData(r.data, q); UI.status($('#m2-status'), ''); return; }
      setData(null);
      var m = (r.data && r.data.message) || 'نتیجه دریافت نشد.';
      if (r.data && r.data.noRun) { noRun(m, p.evalDate); UI.status($('#m2-status'), ''); return; }
      if (r.data && r.data.notComputed && !canWrite()) m = 'این بازه با این تاریخ ارزیابی هنوز محاسبه نشده؛ از مدیر مالی بخواهید «محاسبه» را بزند.';
      UI.status($('#m2-status'), m, r.status === 404 ? '' : 'err');
    }

    /* ---- محاسبه‌ی پس‌زمینه (Admin، Finance) ---- */
    async function run() {
      var p = inputs();
      if (!validate(p)) return;
      noRun(null);
      $('#m2-run').disabled = true;
      var r = await App.post('/api/hifo/model2/runs', p);
      if (!r.ok || !r.data) {
        $('#m2-run').disabled = false;
        var m = (r.data && r.data.message) || 'شروع محاسبه ناموفق بود.';
        if (r.data && r.data.noRun) { noRun(m, p.evalDate); return; }
        UI.status($('#m2-status'), m, 'err'); return toast(m, 1);
      }
      M.jobId = r.data.id;
      poll(r.data, qsOf(p));
    }
    function poll(j, qs) {
      clearTimeout(M.timer); M.timer = null;
      if (j.id !== M.jobId) return;
      var prog = $('#m2-prog');
      if (j.status === 'Running') {
        prog.hidden = false;
        prog.querySelector('b').style.width = (j.total > 0 ? 5 + 90 * j.done / j.total : 4) + '%';
        UI.status($('#m2-status'), j.message + (j.total > 0 ? ' — ' + fa(j.done) + ' از ' + fa(j.total) : ''));
        M.timer = setTimeout(async function () {
          var s = await App.get('/api/hifo/model2/runs/' + j.id);
          if (s.ok && s.data) return poll(s.data, qs);
          if (!s.ok && (s.status === 0 || s.status >= 500)) { M.timer = setTimeout(function () { poll(j, qs); }, 2000); return; }
          prog.hidden = true; $('#m2-run').disabled = false;
          UI.status($('#m2-status'), (s.data && s.data.message) || 'وضعیت محاسبه دریافت نشد.', 'err');
        }, 1000);
        return;
      }
      $('#m2-run').disabled = false;
      prog.querySelector('b').style.width = '100%';
      setTimeout(function () { prog.hidden = true; }, 500);
      if (j.status === 'Failed') { UI.status($('#m2-status'), j.message, 'err'); return toast(j.message, 1); }
      (async function () {
        var r = await App.get('/api/hifo/model2/runs/' + j.id + '/result');
        if (!r.ok || !r.data) return UI.status($('#m2-status'), (r.data && r.data.message) || 'نتیجه دریافت نشد.', 'err');
        ++M.seq;
        setData(r.data, qs);
        UI.status($('#m2-status'), j.message, 'ok');
        toast('مدل دوم محاسبه شد');
      })();
    }

    /* ---- نمایش ---- */
    function render() {
      var d = M.data;
      var dishes = d ? d.dishes : [];
      var withFc = dishes.filter(function (x) { return x.foodCostPct != null; });
      UI.kpis($('#m2-kpis'), [
        { label: 'فودکاست ٪ کل — مدل دوم', value: d && d.totalFoodCostPct != null ? pct2(d.totalFoodCostPct) : '—', hint: d ? 'قیمت‌های HIFO ' + J.isoToJ(d.evalDate) + ' × BOM روز فروش' : 'BOM روز فروش × HIFO روز ارزیابی', icon: 'percentage', accent: true },
        { label: 'فودکاست ٪ کل — مدل اول', value: d && d.model1TotalFoodCostPct != null ? pct2(d.model1TotalFoodCostPct) : '—', hint: 'تب «فودکاست ٪ (سپیدز)»، همان بازه و شعبه', icon: 'history' },
        { label: 'اختلاف کل', value: d ? deltaNum(d.deltaPct) : '—', hint: 'مدل دوم − مدل اول (واحد درصد)؛ غذاهای دو جمع ممکن است یکی نباشند', icon: 'arrows-diff' },
        { label: 'اختلاف روی غذاهای مشترک', value: d ? deltaNum(d.comparableDelta) : '—',
          hint: d ? 'مدل دوم ' + pct2(d.comparableModel2Pct) + ' / مدل اول ' + pct2(d.comparableModel1Pct) + ' — ' + fa(d.comparableDishCount) + ' غذا با فودکاست در هر دو مدل' : 'فقط غذاهای دارای فودکاست در هر دو مدل', icon: 'scale' }
      ]);
      var ws = [];
      if (d) {
        ws = ws.concat(d.warnings || []);
        if (d.missingDays.length) ws.push('فروش کالای ' + fa(d.missingDays.length) + ' روز از بازه هنوز از سپیدز دریافت نشده (از تب «فودکاست ٪ (سپیدز)» دریافت کنید).');
        if (d.unlinkedNetSales) ws.push('فروش کالاهای سپیدزِ اتصال‌نشده (' + fa(inCur(d.unlinkedNetSales)) + ' ' + cur() + ') در فودکاست نیست.');
      }
      $('#m2-warns').innerHTML = ws.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');
      $('#m2-warns').hidden = !ws.length;
      $('#m2-cur').textContent = d
        ? 'بازه ' + J.isoToJ(d.from) + ' تا ' + J.isoToJ(d.to) + ' — ارزیابی ' + J.isoToJ(d.evalDate) + ' — ' + d.branchTitle +
          ' — ' + fa(withFc.length) + ' از ' + fa(dishes.length) + ' غذا دارای فودکاست؛ ' + fa(d.saleDays) + ' روز فروش، ' + fa(d.bomGroups) + ' مجموعه‌ی BOM' +
          ' — محاسبه‌شده در ' + dtFa(d.computedAt) + ' توسط ' + (d.computedBy || '—') + ' — مبالغ به ' + cur() + '؛ رنگ: سبز ≤ ۳۰٪، نارنجی ≤ ۴۰٪، قرمز > ۴۰٪'
        : 'مبالغ به ' + cur();
      renderDishes(); renderBrands();
    }
    function dishRow(l) {
      var ws = l.warnings || [];
      var name = '<b>' + esc(l.title) + '</b>' + (l.bomDates && l.bomDates.length ? '<div class="fc-src">BOM: ' + esc(l.bomDates.map(function (x) { return J.isoToJ(x); }).join('، ')) + '</div>' : '') +
        (ws.length ? '<div class="warn" title="' + esc(ws.join('\n')) + '">' + esc(ws[0]) + (ws.length > 1 ? ' (+' + fa(ws.length - 1) + ')' : '') + '</div>' : '');
      return '<tr><td>' + esc(l.code) + '</td><td>' + name + '</td><td>' + esc(l.unit) + '</td>' +
        '<td class="n">' + fa2(l.quantity) + '</td><td class="n">' + moneyU(l.netSales) + '</td><td class="n">' + moneyU(l.avgPrice) + '</td>' +
        '<td class="n">' + moneyU(l.unitCost) + '</td><td class="n">' + pctCell(l.foodCostPct, l.reason, l.incomplete) + '</td>' +
        '<td class="n">' + pctCell(l.model1FoodCostPct, l.model1Reason) + '</td><td class="n">' + deltaTxt(l.deltaPct) + '</td>' +
        '<td><button type="button" class="btn ghost sm fc-det" data-m2det="' + l.pfaId + '" aria-label="جزئیات محاسبه‌ی ' + esc(l.title) + '" title="جزئیات محاسبه">' + UI.icon('list-details') + '</button></td></tr>';
    }
    function renderDishes() {
      var body = $('#m2-body');
      body.removeAttribute('aria-busy');
      var q = norm($('#m2-q').value), f = $('#m2-filter').value;
      var list = (M.data ? M.data.dishes : []).filter(function (l) {
        if (q && (norm(l.title) + ' ' + norm(l.code)).indexOf(q) < 0) return false;
        if (f === 'ok') return l.foodCostPct != null;
        if (f === 'none') return l.foodCostPct == null;
        if (f === 'up') return l.deltaPct != null && l.deltaPct > 0;
        if (f === 'inc') return l.incomplete;
        return true;
      });
      var p = Math.max(1, Math.min(M.page, Math.ceil(list.length / PAGE) || 1)); M.page = p;
      body.innerHTML = list.slice((p - 1) * PAGE, p * PAGE).map(dishRow).join('') || (M.data
        ? UI.emptyRow(11, M.data.dishes.length ? { icon: 'filter', title: 'موردی با این فیلتر نیست' } : { icon: 'tools-kitchen-2', title: 'غذای متصلی با فروش در این بازه نیست' })
        : UI.emptyRow(11, { icon: 'percentage', title: 'هنوز نتیجه‌ای نیست', hint: canWrite() ? 'بازه و تاریخ ارزیابی را انتخاب و «محاسبه» را بزنید.' : 'بازه و تاریخ ارزیابی را انتخاب و «نمایش نتیجه‌ی محاسبه‌شده» را بزنید.' }));
      var pages = Math.max(1, Math.ceil(list.length / PAGE));
      $('#m2-pager').innerHTML = pages <= 1 ? (list.length ? '<span class="muted">' + fa(list.length) + ' ردیف</span>' : '') :
        '<button type="button" class="btn ghost sm" data-m2pg="' + (p - 1) + '"' + (p <= 1 ? ' disabled' : '') + '>' + UI.icon('chevron-right') + 'قبلی</button>' +
        '<span class="muted">صفحه‌ی ' + fa(p) + ' از ' + fa(pages) + ' — ' + fa(list.length) + ' ردیف</span>' +
        '<button type="button" class="btn ghost sm" data-m2pg="' + (p + 1) + '"' + (p >= pages ? ' disabled' : '') + '>بعدی' + UI.icon('chevron-left') + '</button>';
    }
    function bRow(g, level, key, title) {
      var opened = !!M.open[key];
      return '<tr class="click bm-l' + level + (opened ? ' fc-open' : '') + '" data-m2tg="' + key + '" aria-expanded="' + opened + '" tabindex="0" role="button">' +
        '<td><span class="fc-caret" aria-hidden="true">' + UI.icon('chevron-left') + '</span>' + title + (g.isActive === false ? ' <span class="fc-st ign">غیرفعال</span>' : '') + '</td>' +
        '<td class="n">' + moneyU(g.netSales) + '</td><td class="n">' + moneyU(g.coveredNet) + '</td><td class="n">' + moneyU(g.hifoCostTotal) + '</td>' +
        '<td class="n">' + pctCell(g.foodCostPct, null, null, g.foodCostRedlinePct) + '</td><td class="n">' + fa(g.dishCount) + '</td></tr>';
    }
    function bDish(l, rl) {
      return '<tr class="bm-l3"><td>' + esc(l.code) + ' — <b>' + esc(l.title) + '</b>' + ((l.warnings || []).length ? '<div class="warn" title="' + esc(l.warnings.join('\n')) + '">' + esc(l.warnings[0]) + '</div>' : '') + '</td>' +
        '<td class="n">' + moneyU(l.netSales) + '</td><td class="n">' + (l.foodCostPct != null ? moneyU(l.coveredNet) : '—') + '</td><td class="n">' + moneyU(l.hifoCostTotal) + '</td>' +
        '<td class="n">' + pctCell(l.foodCostPct, l.reason, l.incomplete, rl) + '</td><td></td></tr>';
    }
    function renderBrands() {
      var body = $('#m2-bbody'), bm = M.data && M.data.brandMenu;
      if (M.chartData !== bm || M.chartData === undefined) { M.chartData = bm; brandFcChart('m2', bm ? bm.brands : null, pct2); }
      if (!bm) { body.innerHTML = UI.emptyRow(6, { icon: 'building-store', title: M.data ? 'گزارش برند و منو در دسترس نیست' : 'هنوز نتیجه‌ای نیست' }); return; }
      var html = bm.brands.map(function (b) {
        var kb = 'b' + b.id, h = bRow(b, 1, kb, '<b>' + esc(b.title) + '</b>');
        if (!M.open[kb]) return h;
        return h + (b.menus || []).map(function (m) {
          var km = 'm' + m.id, mh = bRow(m, 2, km, esc(m.title));
          if (!M.open[km]) return mh;
          return mh + ((m.dishes || []).length ? m.dishes.map(function (l) { return bDish(l, b.foodCostRedlinePct); }).join('') : '<tr class="bm-l3"><td colspan="6" class="muted">در این بازه غذای فروخته‌شده‌ای در این منو نیست.</td></tr>');
        }).join('');
      }).join('');
      var un = (bm.unassigned && bm.unassigned.dishes) || [];
      if (un.length) {
        html += bRow(bm.unassigned, 1, 'u', '<b>' + esc(bm.unassigned.title) + '</b>') + (M.open.u ? un.map(function (l) { return bDish(l, null); }).join('') : '');
      }
      html += '<tr class="bm-total"><td><b>جمع کل</b>' + (bm.totalFoodCostPct === M.data.totalFoodCostPct ? '<div class="fc-src">برابر با جمع غذاهای بالا</div>' : '') + '</td><td class="n"><b>' + moneyU(bm.totalNetSales) + '</b></td><td class="n">' + moneyU(bm.totalCoveredNet) + '</td>' +
        '<td class="n">' + moneyU(bm.totalHifoCost) + '</td><td class="n">' + pctCell(bm.totalFoodCostPct) + '</td><td class="n">' + fa(bm.totalDishCount) + '</td></tr>';
      body.innerHTML = html;
    }

    /* ---- «جزئیات محاسبه»ی یک غذا ---- */
    function breakdownHtml(b) {
      var p = b.period || {};
      var sets = (b.priceSets || []).map(function (s) {
        return '<tr><td>' + esc(s.key) + '</td><td class="n">' + moneyU(s.unitCost) + (s.incomplete ? '<span class="inc-tag">ناقص</span>' : '') + '</td><td class="n">' + fa(s.days) + '</td></tr>';
      }).join('') || '<tr><td colspan="3" class="muted">هیچ روزی بها نگرفت.</td></tr>';
      var days = (b.days || []).map(function (d) {
        return '<tr class="' + (d.covered ? '' : 'fc-unc') + '"><td>' + esc(J.isoToJ(d.date)) + '</td><td class="n">' + fa2(d.quantity) + '</td><td class="n">' + moneyU(d.netSales) + '</td>' +
          '<td class="n">' + moneyU(d.unitPrice) + '</td><td>' + (d.bomDate ? esc(J.isoToJ(d.bomDate)) + (d.bomVersion != null ? '<span class="fc-src"> نسخه ' + fa(d.bomVersion) + '</span>' : '') : '—') + '</td>' +
          '<td class="n">' + (d.covered ? moneyU(d.unitCost) + (d.incomplete ? '<span class="inc-tag">ناقص</span>' : '') : '—') + '</td>' +
          '<td>' + (d.covered ? 'بله' + (d.sourceNote ? '<span class="fc-src"> ' + esc(d.sourceNote) + '</span>' : '') : 'خیر<span class="fc-why">' + esc(d.reason || '') + '</span>') + '</td>' +
          '<td class="n">' + (d.covered ? moneyU(d.dayCost) : '—') + '</td><td class="n">' + (d.foodCostPct == null ? '—' : pct2(d.foodCostPct)) + '</td>' +
          '<td class="n">' + moneyU(d.model1UnitCost) + '</td></tr>';
      }).join('');
      var tot = '<tr class="fc-tot"><td>جمع</td><td class="n">' + fa2(p.quantity) + '</td><td class="n">' + moneyU(p.netSales) + '</td><td></td><td></td><td></td><td></td>' +
        '<td class="n">' + moneyU(p.costTotal) + '</td><td></td><td></td></tr>';
      var fcv = p.foodCostPct == null ? '<span class="muted">—</span>' + (p.reason ? '<span class="fc-why">' + esc(p.reason) + '</span>' : '')
        : '<span class="fc-pct ' + pctCls(p.foodCostPct) + '">' + pct2(p.foodCostPct) + '</span>' + (p.incomplete ? '<span class="inc-tag">ناقص</span>' : '');
      var calc = [
        ['تعداد فروش روزهای پوشش‌دار', fa2(p.coveredQuantity) + ' ' + esc(b.unit || '')],
        ['بهای کل = Σ (تعداد × بهای واحد BOM همان روز)', moneyU(p.costTotal)],
        ['فروش خالص همان روزها', moneyU(p.coveredNet)],
        ['فودکاست ٪ دوره (مدل دوم) = بهای کل ÷ فروش خالص همان روزها', fcv, 'key'],
        ['بهای میانگین واحد = بهای کل ÷ تعداد پوشش‌دار', moneyU(p.avgUnitCost)],
        ['قیمت فروش میانگین روزهای پوشش‌دار', moneyU(p.avgCoveredPrice)],
        ['کنترل: بهای میانگین ÷ قیمت میانگین (باید برابر فودکاست دوره باشد)', pct2(p.controlPct)],
        ['میانگین قیمت فروش (همه‌ی روزها)', moneyU(p.avgPriceAllDays)],
        ['فودکاست ٪ مدل اول (تب «فودکاست ٪ (سپیدز)»)', pct2(p.model1FoodCostPct)],
        ['اختلاف = مدل دوم − مدل اول', deltaTxt(p.deltaPct)],
        ['پوشش (روزهای پوشش‌دار از کل روزهای فروش)', esc(p.coverageText || '')]
      ].map(function (x, i) {
        return '<li class="' + (x[2] || '') + '"><span class="fc-calc-i">' + fa(i + 1) + '</span><span class="fc-calc-l">' + esc(x[0]) + '</span><span class="fc-calc-v">' + x[1] + '</span></li>';
      }).join('');
      var notes = (b.notes || []).concat((b.warnings || []).filter(function (w) { return (b.notes || []).indexOf(w) < 0; }));
      return '<div class="m2-drawer"><div class="d-head"><div><h1 id="d-title">' + esc(b.title) + '</h1>' +
        '<p class="sub">' + esc(b.code) + ' — ' + esc(J.isoToJ(b.from)) + (b.to !== b.from ? ' تا ' + esc(J.isoToJ(b.to)) : '') + ' — ' + esc(b.branchTitle) + (b.unit ? ' — به ازای هر ' + esc(b.unit) : '') +
        ' — مدل دوم: HIFO ' + esc(J.isoToJ(b.evalDate)) + ' × BOM روز فروش</p></div>' +
        '<div class="fc-det-act">' + (canWrite() ? '<button type="button" class="btn ghost" id="m2-dxls">' + UI.icon('file-spreadsheet') + 'اکسل</button>' : '') +
        '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div></div>' +
        '<h2 class="fc-h">' + UI.icon('stack-2') + 'بهای هر واحد: BOM روز فروش × HIFO ' + esc(J.isoToJ(b.evalDate)) + '</h2>' +
        '<div class="tbl-wrap"><table class="fc-det-t"><thead><tr><th>BOM روز فروش</th><th class="n">بهای هر واحد</th><th class="n">روزهای فروش</th></tr></thead><tbody>' + sets + '</tbody></table></div>' +
        '<h2 class="fc-h">' + UI.icon('calendar') + 'روز به روز</h2>' +
        '<div class="tbl-wrap"><table class="fc-det-t fc-det-days"><thead><tr><th>روز</th><th class="n">تعداد</th><th class="n">فروش خالص</th><th class="n">قیمت فروش واحد</th><th>تاریخ BOM</th><th class="n">بهای واحد مدل دوم</th><th>پوشش‌دار؟</th><th class="n">بهای روز</th><th class="n">فودکاست ٪ روز</th><th class="n">مدل اول: بهای واحد</th></tr></thead><tbody>' +
        days + tot + '</tbody></table></div>' +
        '<h2 class="fc-h">' + UI.icon('calculator') + 'محاسبه‌ی فودکاست ٪ دوره</h2>' +
        '<ol class="fc-calc">' + calc + '</ol>' +
        '<h2 class="fc-h">' + UI.icon('info-circle') + 'نکته‌ها</h2>' +
        '<ul class="fc-notes">' + notes.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' +
        '<p class="muted">مبالغ به ' + esc(cur()) + '. همه‌ی اعداد از همان نتیجه‌ی محاسبه‌شده‌ی این تب‌اند.</p></div>';
    }
    async function openBreakdown(btn) {
      if (!M.lastQs) return toast('ابتدا نتیجه را نمایش دهید.', 1);
      if (btn.getAttribute('aria-busy') === 'true') return;
      var pfaId = +btn.dataset.m2det, q = M.lastQs, seq = ++M.detSeq;
      btn.setAttribute('aria-busy', 'true'); btn.classList.add('busy');
      var r;
      try { r = await App.get('/api/hifo/model2/dish/' + pfaId + '?' + q); }
      finally { btn.removeAttribute('aria-busy'); btn.classList.remove('busy'); }
      if (seq !== M.detSeq) return;
      if (!r.ok || !r.data) return toast((r.data && r.data.message) || 'جزئیات محاسبه دریافت نشد.', 1);
      var b = r.data;
      $('#drawer-in').innerHTML = breakdownHtml(b);
      App.openDrawerShell(btn);
      var x = $('#m2-dxls');
      // همان نام فایل سرور (HifoModel2DishExcel.FileName)
      if (x) x.onclick = function () { App.download('/api/hifo/model2/dish/' + pfaId + '/excel?' + q, 'hifo-food-cost-model2-' + (b.code || b.pfaId) + '-' + b.from + '-' + b.to + '-eval-' + b.evalDate + '.xlsx'); };
    }

    function init() {
      M.inited = true;
      var t = today();
      J.setJ($('#m2-from'), isoAdd(t, -7)); J.setJ($('#m2-to'), isoAdd(t, -1)); J.setJ($('#m2-eval'), t);
      $('#m2-run').onclick = run;
      $('#m2-show').onclick = show;
      $('#m2-branch').onchange = function () { if (M.data) show(); };
      // همان نام فایل سرور (HifoModel2Excel.FileName) با بازه و تاریخ ارزیابی نتیجه‌ی نمایش‌داده‌شده
      $('#m2-xls').onclick = function () {
        if (M.lastQs && M.data) App.download('/api/hifo/model2/excel?' + M.lastQs, 'hifo-food-cost-model2-' + M.data.from + '-' + M.data.to + '-eval-' + M.data.evalDate + '.xlsx');
      };
      $('#m2-q').addEventListener('input', function () { M.page = 1; renderDishes(); });
      $('#m2-filter').addEventListener('change', function () { M.page = 1; renderDishes(); });
      $('#hf-p-m2').addEventListener('click', function (e) {
        var pg = e.target.closest('[data-m2pg]');
        if (pg) { if (pg.disabled) return; M.page = +pg.dataset.m2pg; return renderDishes(); }
        var det = e.target.closest('[data-m2det]');
        if (det) return openBreakdown(det);
        var tr = e.target.closest('tr[data-m2tg]');
        if (tr) { var k = tr.dataset.m2tg; M.open[k] = !M.open[k]; return renderBrands(); }
      });
      $('#hf-p-m2').addEventListener('keydown', function (e) {
        var tr = e.target.closest && e.target.closest('tr[data-m2tg]');
        if (!tr || (e.key !== 'Enter' && e.key !== ' ')) return;
        e.preventDefault();
        var k = tr.dataset.m2tg; M.open[k] = !M.open[k]; renderBrands();
        var again = $('#m2-bbody tr[data-m2tg="' + k + '"]'); if (again) again.focus();
      });
      render();
      loadOptions();
    }

    /** ردلاین تازه‌ی یک برند روی نتیجه‌ی مدل دوم در حافظه (گروه برند و منوهایش)؛ جدول و نمودار برندها دوباره کشیده می‌شوند. */
    function setRedline(brandId, rl) {
      var bm = M.data && M.data.brandMenu;
      if (!bm) return;
      (bm.brands || []).forEach(function (g) {
        if (g.id !== brandId) return;
        g.foodCostRedlinePct = rl;
        (g.menus || []).forEach(function (m) { m.foodCostRedlinePct = rl; });
      });
      M.chartData = undefined;
      renderBrands();
    }

    return {
      open: function () {
        applyRole();
        if (!M.inited) init();
      },
      setRedline: setRedline
    };
  })();

  /* ---------- راه‌اندازی ---------- */
  function init() {
    $('#hf-run').onclick = run;
    $('#hf-save').onclick = function () { save(false); };
    $('#hf-xls').onclick = excel;
    // HIFO بازه‌ای
    $('#hf-mode').addEventListener('click', function (e) { var b = e.target.closest('[data-hfmode]'); if (b) hfModeSet(b.dataset.hfmode); });
    $('#hfr-start').onclick = hfrStart;
    $('#hfr-stop').onclick = hfrStop;
    $('#hfr-days').addEventListener('click', function (e) { var b = e.target.closest('[data-hfrday]'); if (b) hfrOpenDay(b.dataset.hfrday); });
    $('#hf-tabs').addEventListener('click', function (e) {
      var b = e.target.closest('[data-hftab]'); if (!b) return;
      var prev = H.tab;
      setTab(b.dataset.hftab);
      // «همه‌ی بخش‌ها»: برگشت به کارت‌ها؛ فوکوس روی کارت همان بخشی که از آن برگشتیم
      if (H.tab === 'home') {
        w.scrollTo(0, 0);
        var c = $('#hf-home [data-hfcard="' + prev + '"]:not([hidden])') || $('#hf-home [data-hfcard]:not([hidden])');
        if (c) c.focus({ preventScroll: true });
      }
    });
    // کارت‌های صفحه‌ی اول: باز کردن همان تب (با نوار تب برای جابه‌جایی)
    $('#hf-home').addEventListener('click', function (e) {
      var c = e.target.closest('[data-hfcard]'); if (!c) return;
      setTab(c.dataset.hfcard);
      w.scrollTo(0, 0);
      var t = $('#hf-t-' + H.tab); if (t) t.focus({ preventScroll: true });
    });
    $('#hf-rq').addEventListener('input', function () { H.page.raw = 1; renderRaw(); });
    $('#hf-rwin').addEventListener('change', function () { winSummary(); H.page.raw = 1; renderRaw(); });
    $('#hf-rwin-clear').addEventListener('click', function () {
      $$('#hf-rwin input[type=checkbox]').forEach(function (c) { c.checked = false; });
      winSummary(); H.page.raw = 1; renderRaw();
      $('#hf-rwin').open = false; $('#hf-rwin summary').focus();
    });
    // بستن با کلیک بیرون یا Esc
    document.addEventListener('click', function (e) { var d = $('#hf-rwin'); if (d.open && !d.contains(e.target)) d.open = false; });
    $('#hf-rwin').addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && this.open) { this.open = false; $('#hf-rwin summary').focus(); }
    });
    ['hf-pq', 'hf-pkind'].forEach(function (id) { $('#' + id).addEventListener(id === 'hf-pq' ? 'input' : 'change', function () { H.page.prod = 1; renderProd(); }); });
    $('#v-hifo').addEventListener('click', function (e) {
      var pg = e.target.closest('[data-hfpg]');
      if (pg) { if (pg.disabled) return; H.page[pg.dataset.hfpg] = +pg.dataset.to; return pg.dataset.hfpg === 'raw' ? renderRaw() : renderProd(); }
      var op = e.target.closest('[data-hfopen]'); if (op) return openSaved(op.dataset.hfopen);
      var sx = e.target.closest('[data-hfsx]');
      if (sx) return App.download('/api/hifo/saved/' + sx.dataset.hfsx + '/excel', 'hifo-' + sx.dataset.date + '.xlsx');
      var tr = e.target.closest('tr[data-hfrow]'); if (tr) return detail(tr.dataset.hfrow);
    });
  }

  w.HifoView = {
    open: function (o) {
      o = o || {};
      H.role = o.role; H.currency = o.currency || 'ریال'; H.today = o.today || J.todayTehran();
      if (!H.inited) {
        H.inited = true;
        init();
        J.setJ($('#hf-date'), H.today);
        J.setJ($('#hfr-from'), hfrIsoAdd(H.today, -6)); J.setJ($('#hfr-to'), H.today);
      }
      applyRole();
      hfModeSet(HR.mode); // applyRole دکمه‌ی «ذخیره» را دوباره نشان می‌دهد؛ در حالت بازه پنهان بماند
      hfrResume();
      render();
      // باز کردن ماژول (منو یا #hifo) = صفحه‌ی اول کارت‌ها؛ o.tab از #hifo/<tab> همان تب را باز می‌کند
      // (تب نامعتبر یا پنهان برای نقش → کارت‌ها). تب «اجراهای ذخیره‌شده» هر بار فهرست را تازه می‌کند.
      setTab(o.tab || 'home');
    }
  };
})(window);
