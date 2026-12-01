/* صفحه‌های قیمت‌گذاری روز، فاکتور شعب، سابقه، تنظیمات و کاربران — همه از API سرور (هیچ تماس مستقیم با ERP از مرورگر). */
(function () {
  'use strict';
  var $ = App.$, $$ = App.$$, fa = App.fa, fa2 = App.fa2, esc = App.esc, toast = App.toast;
  var kindLabel = { raw: 'ماده اولیه', semi: 'نیمه‌ساخته', final: 'نهایی', cycle: 'حلقه' };
  var roleLabel = { Admin: 'مدیر', Finance: 'مالی', Warehouse: 'انبار', Viewer: 'مشاهده‌گر' };
  var ME = { role: App.getRole() };
  var PUB = { currency: 'ریال', costComponents: [] };
  /* مبالغ API همیشه ریال‌اند؛ اگر واحد پول تومان باشد، برای نمایش بر ۱۰ تقسیم می‌شوند. */
  function money(n) { return fa(n == null ? n : (PUB.currency === 'تومان' ? n / 10 : n)); }
  /* مبلغ با واحد پول (همیشه cur()، تا تنظیم «تومان» هم درست نشان داده شود). فاکتور A5 و اکسل از این‌ها استفاده نمی‌کنند. */
  function noAmt(n) { return n == null || isNaN(n); }
  /** متن ساده: «۱۲٬۳۴۵ ریال» (برای textContent، toast، دیالوگ، title، aria) */
  function moneyT(n) { return noAmt(n) ? '—' : money(n) + ' ' + cur(); }
  /** HTML: عدد + واحد کوچک کم‌رنگ (برای جدول‌ها و فهرست‌ها) */
  function moneyU(n) { return noAmt(n) ? '—' : money(n) + '<small class="cu">' + esc(cur()) + '</small>'; }
  /** مثل moneyU با دو رقم اعشار (کاردکس) */
  function money2T(n) { return noAmt(n) ? '—' : money2(n) + ' ' + cur(); }
  function money2U(n) { return noAmt(n) ? '—' : money2(n) + '<small class="cu">' + esc(cur()) + '</small>'; }
  /** مبلغ کوتاه با کلمه و واحد: «۷۰۷٫۷ میلیون ریال»؛ n به ریال (API) */
  function moneyW(n) { return noAmt(n) ? '—' : UI.shortNum(inCur(n), cur()); }

  if (!App.requireLogin()) return;

  /* ================= shell ================= */
  function allowedViews() {
    return $$('#nav button[data-v]').filter(function (b) { return b.dataset.roles.split(',').indexOf(ME.role) >= 0; }).map(function (b) { return b.dataset.v; });
  }
  function applyRole() {
    $$('#nav button[data-v]').forEach(function (b) { b.hidden = b.dataset.roles.split(',').indexOf(ME.role) < 0; });
    $$('#nav .nav-group').forEach(function (g) { g.hidden = !g.querySelector('button[data-v]:not([hidden])'); });
    var who = ME.displayName || ME.username || '';
    $('#who').textContent = who;
    $('#who-role').textContent = roleLabel[ME.role] || ME.role || '';
    $('#who-av').textContent = who ? who.trim().charAt(0) : '';
    $('#top-msg').hidden = !canSee('invoices');
  }
  function canSee(v) { return allowedViews().indexOf(v) >= 0; }
  /** sub: زیربخش اختیاری view (فعلاً فقط تب «محاسبات بهای تمام‌شده» از #hifo/<tab>) */
  function show(v, sub) {
    var allowed = allowedViews();
    // «کاربران» صفحه‌ی مشترک دو ماژول است، نه یک view این SPA
    if (v === 'users' && allowed.indexOf(v) >= 0) { window.location.href = '/users.html'; return; }
    if (allowed.indexOf(v) < 0) v = allowed[0];
    if (!v) return;
    // نشانی #hifo/<tab> فقط تا وقتی همان صفحه باز است بماند؛ با رفتن به صفحه‌ی دیگر پاک می‌شود تا تازه‌سازی به آن برنگردد
    if (v !== 'hifo' && /^#hifo(\/|$)/.test(window.location.hash) && window.history.replaceState)
      window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
    $$('#nav button[data-v]').forEach(function (b) {
      var on = b.dataset.v === v;
      b.classList.toggle('on', on);
      if (on) { b.setAttribute('aria-current', 'page'); } else b.removeAttribute('aria-current');
      if (on) {
        $('#crumb').textContent = b.textContent.trim();
        $('#crumb-group').textContent = navGroupLabel(b) || 'پنل مرکزی';
        // صفحه‌ی فعال در گروه بسته: گروه باز می‌شود (فقط نمایش؛ در ui.nav.groups ذخیره نمی‌شود)
        var gi = b.closest('.nav-items'); if (gi && gi.hidden) navSetGroup(gi.closest('.nav-group'), true);
        document.title = b.textContent.trim() + ' | ' + (PUB.companyName || 'نگین سلامت شمرون');
      }
    });
    $$('.view').forEach(function (s) { s.classList.toggle('on', s.id === 'v-' + v); });
    UI.enterView($('#v-' + v)); UI.navIndicator(); topOpen(false);
    if (v === 'dashboard') { if (!DK.keepTemp) DK.temp = {}; DK.keepTemp = false; loadDashboard(); }
    if (v === 'guide') renderGuide();
    if (v === 'invoice') openInvoiceView();
    if (v === 'invoices') { loadBranchOptions(); listInvoices(); }
    if (v === 'transfers') openTransfers(TRP.t);
    if (v === 'meals') openMeals();
    if (v === 'history') history();
    if (v === 'kardex') openKardex();
    if (v === 'sales') openSales();
    if (v === 'chsales' && window.ChannelSalesView) window.ChannelSalesView.open({ role: ME.role, currency: cur(), today: PUB.todayTehran || J.todayTehran() });
    if (v === 'erpstatus' && window.ErpStatusView) window.ErpStatusView.open({ role: ME.role, currency: cur(), today: PUB.todayTehran || J.todayTehran() });
    if (v === 'purchase-variance' && window.PurchaseVarianceView) window.PurchaseVarianceView.open({ currency: cur(), today: PUB.todayTehran || J.todayTehran() });
    if (v === 'openings') { obErrors(null); loadOpenings(); }
    if (v === 'manualprices') openManualPrices();
    if (v === 'hifo' && window.HifoView) window.HifoView.open({ role: ME.role, currency: cur(), today: PUB.todayTehran || J.todayTehran(), tab: sub || null });
    if (v === 'settings') loadSettings();
    window.scrollTo(0, 0);
  }
  function setConn() {
    $('#brand-name').textContent = PUB.companyName || 'نگین سلامت شمرون';
    $('#p-cur').textContent = 'مبالغ به ' + (PUB.currency || 'ریال') + ' و به ازای هر واحد محصول';
    if (ERP.last) return; // وضعیت زنده‌ی اتصال (checkErp) جای متن تنظیمات را گرفته است
    var c = $('#conn');
    c.className = 'conn ' + (PUB.erpConfigured ? 'live' : '');
    var txt = PUB.erpConfigured ? 'ERP تنظیم شده' : 'ERP تنظیم نشده';
    if (PUB.erpConfigured && PUB.referenceFacilityTitle) txt += ' — انبار مبنا: ' + PUB.referenceFacilityTitle;
    else if (PUB.erpConfigured) txt += ' — انبار مبنا انتخاب نشده';
    c.querySelector('span').textContent = txt;
    $('#brand-name').textContent = PUB.companyName || 'نگین سلامت شمرون';
    $('#p-cur').textContent = 'مبالغ به ' + (PUB.currency || 'ریال') + ' و به ازای هر واحد محصول';
  }
  async function loadPublic() {
    var r = await App.get('/api/settings/public');
    if (r.ok && r.data) { PUB = r.data; setConn(); }
  }

  /* ================= dashboard (داشبورد) ================= */
  /* داده از api/dashboard (دیتابیس اپ، بدون ERP). بخش‌هایی که نقش نمی‌بیند از سرور null می‌آیند و اینجا ساخته نمی‌شوند.
     «حواله‌های در انتظار/مسدود» بعد از نمایش، جدا از api/dashboard/transfers-summary (ERP با کش ۵ دقیقه‌ای سرور) پر می‌شود. */
  // rng = بازه‌ی انتخابی کارت‌های روند/سهم شعب ({from,to} میلادی)؛ null = ماه جاری
  var DASH = { data: null, seq: 0, period: 'month', tr: null, trSeq: 0, loading: null, rng: null, rseq: 0 };
  var WD = ['یکشنبه', 'دوشنبه', 'سه‌شنبه', 'چهارشنبه', 'پنجشنبه', 'جمعه', 'شنبه'];
  function weekday(iso) { return WD[new Date(iso + 'T12:00:00').getDay()]; }
  function pctChange(now, prev) { return prev > 0 && now != null ? (now - prev) / prev * 100 : null; }
  function faDigits(s) { return String(s).replace(/\d/g, function (c) { return '۰۱۲۳۴۵۶۷۸۹'[c]; }); }
  function dashHello() {
    var t = PUB.todayTehran || J.todayTehran();
    // عنوان ثابت «داشبورد» (خوشامد با نام کاربر به درخواست کاربر حذف شد)
    $('#d-hello-sub').textContent = weekday(t) + ' ' + J.isoToJ(t) + ' — خلاصه‌ی ' + (canSee('invoices') && canSee('history') ? 'قیمت‌ها و فاکتورهای شعب' : canSee('invoices') ? 'فاکتورهای شعب' : 'قیمت‌های ذخیره‌شده') + ' در یک نگاه.';
    // دکمه‌های میان‌بر کارت خوشامد («قیمت‌گذاری روز» / «حواله انتقال و صدور فاکتور» و …) به درخواست کاربر حذف شدند؛ از منو در دسترس‌اند
    $('#d-hero-act').innerHTML = '';
    $('#d-hero-act').hidden = true;
    UI.parallax($('#d-hero'));
  }
  function dashSkeleton() {
    $('#d-kpis').innerHTML = [0, 1, 2, 3].map(function () { return '<div class="dash-sk"><span class="sk"></span></div>'; }).join('');
    dashSetGen('<div class="dash-sk dk-sk" data-dgen data-dk="state" aria-hidden="true"><span class="sk tall"></span><span class="sk tall"></span></div>');
  }
  function setBadges() {
    var d = DASH.data;
    var nw = d ? (d.warningTotals ? d.warningTotals.total : 0) + (DASH.tr && DASH.tr.available ? DASH.tr.blocked : 0) : 0;
    $('#top-bell-n').textContent = nw > 99 ? '۹۹+' : fa(nw); $('#top-bell-n').hidden = !nw;
    var nm = d && d.invoices ? d.invoices.todayCount : 0;
    $('#top-msg-n').textContent = fa(nm); $('#top-msg-n').hidden = !nm;
  }
  /** بارگذاری داشبورد؛ Promise تا وقتی رندر تمام شود (برای اسکرول زنگ هشدار). */
  function loadDashboard() {
    var seq = ++DASH.seq;
    dkLayout(); // نمایش/ترتیب کارت‌ها پیش از خواندن داده (کارت پنهان فروش/بها چیزی نمی‌خواند)
    dashHello();
    loadDashSales(); // کارت فروش شعب مستقل از api/dashboard
    loadDashCost(); // کارت بهای تمام‌شده و فودکاست (api/hifo/cost-trend)
    loadDashFcChange(); // کارت تحلیل تغییر فودکست (api/hifo/food-cost-change)
    if (!DASH.data) dashSkeleton();
    DASH.rseq++; // پاسخ قدیمی‌ترِ فیلتر بازه روی این بارگذاری ننشیند
    DASH.loading = App.get('/api/dashboard' + dashQuery()).then(function (r) {
      if (seq !== DASH.seq) return;
      if (!r.ok) {
        DASH.data = null; DASH.tr = null; setBadges();
        UI.kpis($('#d-kpis'), []);
        dashSetGen('<div class="card" data-dgen data-dk="state"><div class="empty-st dash-empty"><span class="ei">' + UI.icon('alert-circle') + '</span><b>داشبورد دریافت نشد</b><span>' + esc((r.data && r.data.message) || 'اتصال به سرور را بررسی کنید.') + '</span>' +
          '<div class="btn-row"><button type="button" class="btn" data-goto="dashboard">' + UI.icon('refresh') + 'تلاش دوباره</button></div></div></div>');
        return;
      }
      DASH.data = r.data;
      renderDashboard();
      if (r.data.invoices && canSee('transfers')) loadTransfersSummary();
    });
    return DASH.loading;
  }
  /** خلاصه‌ی حواله‌ها از سرور (ERP + کش ۵ دقیقه)؛ تا رسیدن، کاشی شیمر دارد. */
  async function loadTransfersSummary() {
    var seq = ++DASH.trSeq;
    var r = await App.get('/api/dashboard/transfers-summary');
    if (seq !== DASH.trSeq) return;
    DASH.tr = r.ok && r.data ? r.data : { available: false, message: (r.data && r.data.message) || 'ارتباط با سرور برقرار نشد.' };
    applyTransfersSummary();
  }
  function applyTransfersSummary() {
    var t = DASH.tr, tile = document.querySelector('#d-kpis .kpi[data-k="pending"]');
    if (tile && t) {
      var kn = tile.querySelector('.kn'), kh = tile.querySelector('.kh');
      kn.classList.remove('loading');
      if (t.available) {
        UI.countUp(kn, t.pending, fa(t.pending), 0);
        tile.removeAttribute('title');
        if (kh) kh.textContent = t.blocked ? fa(t.blocked) + ' مسدود — مشاهده' : 'این ماه — مشاهده';
      } else {
        kn.textContent = '—';
        tile.title = 'حواله‌ها از ERP خوانده نشد: ' + (t.message || '');
        if (kh) kh.textContent = 'ERP در دسترس نیست';
      }
    }
    var row = $('#d-blocked');
    if (row && t) {
      row.querySelector('b').textContent = t.available ? (t.blocked ? fa(t.blocked) + ' حواله‌ی مسدود این ماه' : 'حواله‌ی مسدودی در این ماه نیست') : 'وضعیت حواله‌ها خوانده نشد';
      row.querySelector('.li-t span').textContent = t.available ? (t.blocked ? 'دلیل در «حواله انتقال و صدور فاکتور»' : 'همه‌ی حواله‌های ماه قابل صدورند') : (t.message || 'ERP در دسترس نیست');
      row.querySelector('.li-ic').className = 'li-ic ' + (t.available && !t.blocked ? '' : 'd');
    }
    setBadges();
  }
  function emptyCard(icon, title, hint, actions) {
    var btns = (actions || []).filter(function (a) { return canSee(a[0]); });
    return '<div class="empty-st dash-empty"><span class="ei">' + UI.icon(icon) + '</span><b>' + esc(title) + '</b>' + (hint ? '<span>' + esc(hint) + '</span>' : '') +
      (btns.length ? '<div class="btn-row">' + btns.map(function (a, i) { return '<button type="button" class="btn ' + (i ? '' : 'soft') + ' sm" data-goto="' + a[0] + '">' + UI.icon(a[1]) + esc(a[2]) + '</button>'; }).join('') + '</div>' : '') + '</div>';
  }
  /** مقدارهای اسپارک‌لاین روی همان مبنای سرور (avg یا last)؛ null جای خودش را نگه می‌دارد. */
  function trendValues(t) { return t.points.map(function (x) { var v = t.basis === 'last' ? x.last : x.avg; return v == null ? null : inCur(v); }); }
  function renderDashboard() {
    var d = DASH.data; if (!d) return;
    var p = d.prices, inv = d.invoices, k = [], pal = UI.palette();
    if (p) {
      var hasSnap = !!p.latestDate;
      k.push({ label: 'اقلام قیمت‌دار آخرین ذخیره', value: fa(p.itemCount), icon: 'tag', accent: true,
        hint: hasSnap ? 'ذخیره‌ی ' + J.isoToJ(p.latestDate) + (p.latestSource === 'Nightly' ? ' (شبانه)' : '') : (canSee('pricing') ? 'محاسبه و ذخیره‌ی قیمت روز' : 'هنوز قیمتی ذخیره نشده'),
        go: !hasSnap && canSee('pricing') ? 'pricing' : null,
        trend: p.prevItemCount ? pctChange(p.itemCount, p.prevItemCount) : null, trendHint: p.prevDate ? 'نسبت به ذخیره‌ی ' + J.isoToJ(p.prevDate) : '' });
      // شمارش بر اساس روش فاکتور در تنظیمات (سرور: incompleteMethod)؛ روش در راهنما نام برده می‌شود
      // روش «last»: ناقص یعنی آخرین قیمت خرید اجزا نیست (نه فی انبارگردانی) → صفحه‌ی سوابق قیمت
      var incLbl = p.incompleteMethodLabel || '', incBasis = incLbl ? 'بر اساس روش فاکتور: ' + incLbl : '';
      var incHint, incGo = null;
      if (!p.incompleteCount) incHint = hasSnap ? 'همه‌ی اقلام کامل‌اند' : '—';
      else if (p.incompleteMethod === 'last') { incHint = 'برخی اجزا آخرین قیمت خرید ندارند'; incGo = canSee('history') ? 'history' : null; }
      else if (canSee('openings')) { incHint = 'فی انبارگردانی را بررسی کنید'; incGo = 'openings'; }
      else incHint = p.incompleteMethod ? 'برخی اجزا میانگین ندارند' : 'برخی اجزا قیمت ندارند';
      k.push({ label: 'اقلام با قیمت ناقص', value: fa(p.incompleteCount), icon: 'alert-triangle',
        // نام روش یک‌بار: اگر راهنما خودش روش را نام برده، پسوند «بر اساس روش فاکتور» اضافه نمی‌شود
        hint: hasSnap && incLbl && incHint.indexOf(incLbl) < 0 ? incHint + ' — ' + incBasis : incHint,
        title: incBasis,
        go: incGo });
    }
    if (inv) {
      if (canSee('transfers')) {
        var t = DASH.tr;
        k.push({ id: 'pending', label: 'حواله‌های در انتظار فاکتور', icon: 'truck-delivery', go: 'transfers', loading: !t,
          value: t ? (t.available ? fa(t.pending) : '—') : null, hint: t ? (t.available ? 'این ماه — مشاهده' : 'ERP در دسترس نیست') : 'در حال خواندن از ERP…',
          title: t && !t.available ? 'حواله‌ها از ERP خوانده نشد: ' + (t.message || '') : '' });
      }
      k.push({ label: 'فاکتورهای ' + faDigits(d.monthLabel), value: fa(inv.monthCount), unit: 'فاکتور', icon: 'file-invoice',
        hint: 'جمع ' + moneyW(inv.monthTotal) + (inv.cancelledMonthCount ? ' — ' + fa(inv.cancelledMonthCount) + ' باطل‌شده' : '') +
          // تفکیک نوع: غذای پرسنلی (در جمع شعب) و مصرف مرکز (بیرون از جمع شعب)
          (inv.byKind || []).filter(function (x) { return x.kind !== 'goods' && x.count; }).map(function (x) { return ' — ' + x.label + ': ' + moneyW(x.total); }).join(''),
        trend: pctChange(inv.monthToDateTotal, inv.prevMonthToDateTotal),
        trendHint: 'تا امروز: ' + fa(inv.monthToDateCount) + ' فاکتور، ' + moneyT(inv.monthToDateTotal) + ' — هم‌بازه‌ی ماه قبل: ' + fa(inv.prevMonthToDateCount) + ' فاکتور، ' + moneyT(inv.prevMonthToDateTotal) });
    }
    UI.kpis($('#d-kpis'), k);

    var h = '';
    var gb = dashGen(d);
    DASH_GEN.forEach(function (key) { if (gb[key]) h += dkWants(key) ? gb[key]() : dashPh(key); });
    dashSetGen(h);
    $$('#d-body > [data-dgen].reveal').forEach(function (c, i) { c.style.setProperty('--i', i % 3); });
    UI.reveal($('#d-body'));
    UI.sparkDraw($('#d-body'));
    if (inv) dashDrawInv(inv);
    if (DASH.tr) applyTransfersSummary(); else setBadges();
  }
  /* کارت‌های ساخته‌شده از api/dashboard؛ کارتی که کاربر پنهان کرده فقط جای‌نگه‌دار خالی می‌گیرد و رسم نمی‌شود (dashRenderOne هنگام نمایش) */
  var DASH_GEN = ['range', 'invtrend', 'share', 'prices', 'recent', 'warn'];
  function dkWants(k) { return k === 'range' ? dkOn('invtrend') || dkOn('share') : dkOn(k); }
  function dashPh(k) { return '<div data-dgen data-dkph data-dk="' + k + '" hidden></div>'; }
  /** سازنده‌ی HTML هر کارت موجود برای این داده/نقش */
  function dashGen(d) {
    var p = d.prices, inv = d.invoices, pal = UI.palette(), g = {};
    if (inv) {
      g.range = dashRangeBar;
      g.invtrend = function () { return dashInvCard(inv, 'invtrend'); };
      g.share = function () { return dashInvCard(inv, 'share'); };
    }
    if (p) g.prices = function () {
      var trends = p.trends || [];
      return ('<div class="card reveal" data-dgen data-dk="prices"><div class="card-head"><h2>' + UI.icon('chart-line') + 'روند قیمت اقلام اصلی</h2><span class="muted">' + (p.trendBasis === 'invoices' ? 'بیشترین ارزش فاکتور' : 'گران‌ترین محصولات') + '</span></div>' +
        (trends.length ? '<ul class="dlist">' + trends.map(function (t, i) {
          var ch = t.changePct, col = ch > 0.05 ? pal[6] : ch < -0.05 ? pal[1] : pal[0];
          var first = t.points[0] && t.points[0].date, last = t.points.length ? t.points[t.points.length - 1].date : '';
          return '<li style="--i:' + i + '"><button type="button" class="li-go" data-dhist="' + esc(t.code) + '" data-dfrom="' + esc(first || '') + '" data-dto="' + esc(last) + '"><span class="li-t"><b>' + esc(t.title) + '</b><span>' + esc(t.code) + ' — هر ' + esc(t.unit || 'واحد') + ' — ' + (t.basis === 'last' ? 'آخرین خرید' : 'میانگین متحرک') + '</span></span>' +
            UI.sparkline(trendValues(t), col, 'روند قیمت ' + t.title + (ch == null ? '' : '، تغییر ' + fa2(ch) + '٪')) + '</button>' +
            '<span class="li-v">' + moneyU(t.latest) + '<small>' + (ch == null ? '—' : '<span class="delta ' + (ch > 0 ? 'up' : ch < 0 ? 'dn' : '') + '">' + (ch > 0 ? '+' : '') + fa2(ch) + '٪</span>') + '</small></span></li>';
        }).join('') + '</ul>'
          : emptyCard('chart-line', 'هنوز قیمتی ذخیره نشده', canSee('pricing') ? 'ابتدا فی انبارگردانی را ایمپورت و سپس قیمت روز را محاسبه و ذخیره کنید.' : 'پس از ذخیره‌ی قیمت توسط مالی، روند قیمت‌ها اینجا دیده می‌شود.',
            [['openings', 'file-spreadsheet', 'ایمپورت فی انبارگردانی'], ['pricing', 'calculator', 'محاسبه قیمت روز']])) + '</div>');
    };
    if (inv) g.recent = function () {
      return ('<div class="card reveal" data-dgen data-dk="recent"><div class="card-head"><h2>' + UI.icon('receipt') + 'آخرین فاکتورها</h2>' + (canSee('invoices') ? '<button type="button" class="btn ghost sm" data-goto="invoices">همه' + UI.icon('arrow-left') + '</button>' : '') + '</div>' +
        (inv.recent.length ? '<ul class="dlist">' + inv.recent.map(function (x, i) {
          var c = x.status === 'Cancelled';
          return '<li style="--i:' + i + '"><button type="button" class="li-go" data-dinv="' + x.id + '"><span class="li-ic' + (x.source === 'transfer' ? ' b' : '') + '">' + UI.icon(x.source === 'transfer' ? 'truck-delivery' : 'file-invoice') + '</span>' +
            '<span class="li-t"><b dir="ltr" style="text-align:right">' + esc(toFa(x.number)) + '</b><span>' + esc(x.branchTitle) + ' — ' + J.isoToJ(x.sendDate) + '</span></span></button>' +
            '<span class="li-v"' + (c ? ' style="text-decoration:line-through;color:var(--ink-3)"' : '') + '>' + moneyU(x.total) + (c ? '<small>باطل شده</small>' : '') + '</span></li>';
        }).join('') + '</ul>'
          : emptyCard('file-off', 'هنوز فاکتوری صادر نشده', 'فاکتور شعبه از حواله‌های انتقال یا دستی صادر می‌شود.', [['transfers', 'truck-delivery', 'حواله انتقال و صدور فاکتور'], ['invoice', 'file-plus', 'فاکتور دستی']])) + '</div>');
    };
    g.warn = function () {
      var ws = d.warnings || [], tot = d.warningTotals ? d.warningTotals.total : ws.length;
      var wIcon = { incomplete: ['alert-triangle', 'w'], drift: ['refresh-alert', 'd'], price: ['clock-exclamation', 'w'] };
      var wl = ws.map(function (w, i) {
        var ic = wIcon[w.kind] || ['info-circle', ''];
        var target = w.invoiceId ? 'data-dinv="' + w.invoiceId + '"' : 'data-dhist="' + esc(w.ref || '') + '" data-dfrom="' + esc(w.date || '') + '" data-dto="' + esc(w.date || '') + '"';
        return '<li style="--i:' + i + '"><button type="button" class="li-go" ' + target + '><span class="li-ic ' + ic[1] + '">' + UI.icon(ic[0]) + '</span>' +
          '<span class="li-t"><b>' + esc(toFa(w.title)) + '</b><span title="' + esc(w.text) + '">' + esc(w.text) + (w.date ? ' — ' + J.isoToJ(w.date) : '') + '</span></span></button></li>';
      });
      if (inv && canSee('transfers')) wl.push('<li style="--i:' + wl.length + '" id="d-blocked"><button type="button" class="li-go" data-goto="transfers"><span class="li-ic d">' + UI.icon('ban') + '</span><span class="li-t"><b>حواله‌های مسدود</b><span>در حال خواندن وضعیت حواله‌ها از ERP…</span></span></button></li>');
      return ('<div class="card reveal" data-dgen data-dk="warn" id="d-warn"><div class="card-head"><h2>' + UI.icon('bell') + 'آخرین هشدارها</h2>' +
        (tot > ws.length ? '<span class="muted">' + fa(ws.length) + ' هشدار آخر از ' + fa(tot) + '</span>' : '') + '</div>' +
        (wl.length ? '<ul class="dlist">' + wl.join('') + '</ul>' : emptyCard('circle-check', 'هشداری نیست', 'قیمت‌های آخرین ذخیره کامل‌اند.')) + '</div>');
    };
    return g;
  }
  /** ساختن یک کارت پنهان‌مانده هنگام نمایش (داده از همان api/dashboard قبلی) */
  function dashRenderOne(k) {
    var d = DASH.data, old = $('#d-body > [data-dk="' + k + '"][data-dkph]'); if (!d || !old) return;
    var g = dashGen(d); if (!g[k]) return;
    var t = document.createElement('template'); t.innerHTML = g[k]();
    var nw = t.content.firstElementChild; if (!nw) return;
    old.replaceWith(nw); dkDecorate(nw);
    UI.reveal($('#d-body')); UI.sparkDraw(nw);
    if (k === 'invtrend' || k === 'share') { dashRenderOne('range'); if (d.invoices) dashDrawInv(d.invoices); }
    if (k === 'warn' && DASH.tr) applyTransfersSummary();
    dkLayout();
  }

  /* ---------- فیلتر بازه‌ی «روند فاکتورهای شعب» و «سهم شعب»: ماه شمسی یا بازه‌ی دلخواه (api/dashboard?from&to) ---------- */
  var DASH_MONTHS = 24, DASH_MAX_DAYS = 400;
  /** ۲۴ ماه شمسی اخیر، جدیدترین (ماه جاری) اول */
  function dashMonths() {
    var p = J.jParts(PUB.todayTehran || J.todayTehran()), y = p[0], m = p[1], out = [];
    for (var i = 0; i < DASH_MONTHS; i++) {
      out.push({ key: y + '-' + m, from: J.jIso(y, m, 1), to: J.jIso(y, m, J.jMonthLen(y, m)), label: J.JM[m - 1] + ' ' + J.faD(y) });
      if (--m < 1) { m = 12; y--; }
    }
    return out;
  }
  /** اگر بازه دقیقاً یک ماه شمسی است، همان ماه؛ وگرنه null */
  function dashMonthOf(from, to) {
    if (!from || !to) return null;
    var p = J.jParts(from);
    if (p[2] !== 1 || J.jIso(p[0], p[1], J.jMonthLen(p[0], p[1])) !== to) return null;
    return { key: p[0] + '-' + p[1], from: from, to: to, label: J.JM[p[1] - 1] + ' ' + J.faD(p[0]) };
  }
  /** بازه‌ی فعلی کارت‌ها: انتخاب کاربر یا ماه جاری (DASH.rng = null) */
  function dashRange() { return DASH.rng || dashMonths()[0]; }
  function dashQuery() { return DASH.rng ? '?from=' + encodeURIComponent(DASH.rng.from) + '&to=' + encodeURIComponent(DASH.rng.to) : ''; }
  function dashRangeTitle(from, to) { var mo = dashMonthOf(from, to); return mo ? mo.label : J.isoToJ(from) + ' تا ' + J.isoToJ(to); }
  function dashRangeBar() {
    var g = dashRange(), mo = dashMonthOf(g.from, g.to), months = dashMonths();
    var inList = mo && months.some(function (x) { return x.key === mo.key; });
    return '<div class="card dash-range reveal" data-dgen data-dk="range" id="d-range"><div class="filters">' +
      '<div class="field dr-month"><label for="d-rmonth">ماه</label><select id="d-rmonth">' +
      months.map(function (x) { return '<option value="' + x.key + '"' + (inList && x.key === mo.key ? ' selected' : '') + '>' + esc(x.label) + '</option>'; }).join('') +
      '<option value="custom"' + (inList ? '' : ' selected') + '>بازه‌ی دلخواه</option></select></div>' +
      '<div class="field"><label for="d-rfrom">از تاریخ</label><input id="d-rfrom" class="jdate" autocomplete="off" value="' + J.isoToJ(g.from) + '"></div>' +
      '<div class="field"><label for="d-rto">تا تاریخ</label><input id="d-rto" class="jdate" autocomplete="off" value="' + J.isoToJ(g.to) + '"></div>' +
      '</div><div class="status" id="d-rstat" role="status"></div></div>';
  }
  /** بازه‌ی کارت‌ها از پاسخ سرور؛ اگر سرور قدیمی range نفرستاد، همان فیلدهای ماه */
  function dashInvRange(inv) {
    return inv.range || { from: DASH.data.monthStart, to: DASH.data.monthEnd, isMonth: true, count: inv.monthCount, total: inv.monthTotal, daily: inv.month, week: inv.week, byBranch: inv.byBranch };
  }
  function dashInvCard(inv, k) {
    var R = dashInvRange(inv), title = dashRangeTitle(R.from, R.to), isMonth = !!dashMonthOf(R.from, R.to);
    if (k === 'share') return '<div class="card reveal" data-dgen data-dk="share" style="--i:1"><div class="card-head"><h2>' + UI.icon('chart-donut') + 'سهم شعب — ' + esc(title) + '</h2></div><div id="d-donut"></div></div>';
    var any = R.daily.some(function (x) { return x.total > 0; }) || R.week.some(function (x) { return x.total > 0; });
    return '<div class="card reveal" data-dgen data-dk="invtrend" style="--i:0"><div class="card-head"><h2>' + UI.icon('chart-area-line') + 'روند فاکتورهای شعب</h2>' +
      '<div class="pills" role="tablist" aria-label="بازه‌ی نمودار"><button type="button" role="tab" data-dper="month" aria-selected="' + (DASH.period === 'month') + '">' + (isMonth ? 'ماهانه' : 'کل بازه') + '</button><button type="button" role="tab" data-dper="week" aria-selected="' + (DASH.period === 'week') + '">هفتگی</button></div></div>' +
      (any ? '<div class="chart" id="d-area"></div><div class="ch-legend"><span style="--c:var(--chart-1)">جمع روزانه‌ی فاکتورها (' + esc(cur()) + ')</span><span style="--c:var(--chart-4)">میانگین ۳ روزه</span></div>'
        : emptyCard('chart-area-line', (isMonth ? 'در ' + title : 'در این بازه') + ' فاکتور فعالی صادر نشده', 'فاکتورها بر اساس تاریخ ارسال شمرده می‌شوند.', [['transfers', 'truck-delivery', 'حواله انتقال و صدور فاکتور'], ['invoice', 'file-plus', 'فاکتور دستی']])) + '</div>';
  }
  function dashDrawInv(inv) {
    var R = dashInvRange(inv), pal = UI.palette(), title = dashRangeTitle(R.from, R.to);
    if ($('#d-area')) dashArea();
    if (!$('#d-donut')) return; // «سهم شعب» پنهان: رسم نمی‌شود
    UI.donut($('#d-donut'), {
      items: R.byBranch.map(function (b, i) { return { label: b.title, value: inCur(b.total), color: pal[i % pal.length] }; }),
      // مرکز دونات جای تنگی است: شکل فشرده با واحد («۲٫۲۷B ریال»)، مبلغ کامل در title
      center: { value: UI.compactNum(inCur(R.total), cur()), title: moneyT(R.total), label: fa(R.count) + ' فاکتور' },
      fmt: function (v) { return UI.shortNum(v, cur()); }, fmtFull: function (v) { return fa(v) + ' ' + cur(); },
      ariaLabel: 'سهم هر شعبه از جمع فاکتورهای ' + title + ' (' + moneyT(R.total) + ')',
      empty: { icon: 'building-store', title: 'هنوز سهمی ثبت نشده', hint: DASH.rng ? 'در این بازه فاکتور فعالی برای شعب نیست.' : 'با اولین فاکتور ماه، سهم هر شعبه اینجا دیده می‌شود.' }
    });
  }
  /** فقط دو کارت بازه دوباره ساخته می‌شوند (فیلتر و بقیه‌ی داشبورد دست نمی‌خورند تا فوکوس و انیمیشن‌ها بمانند) */
  function dashRenderInv() {
    var inv = DASH.data && DASH.data.invoices; if (!inv) return;
    dashInvEls().forEach(function (old) {
      var t = document.createElement('template'); t.innerHTML = dashInvCard(inv, old.dataset.dk);
      var nw = t.content.firstElementChild;
      nw.classList.add('in'); old.replaceWith(nw); dkDecorate(nw);
    });
    dkLayout();
    dashDrawInv(inv);
  }
  /** دو کارت ساخته‌شده‌ی وابسته به فیلتر بازه («روند فاکتورهای شعب» و «سهم شعب»)؛ جای‌نگه‌دار پنهان نه */
  function dashInvEls() { return $$('#d-body > [data-dk="invtrend"]:not([data-dkph]), #d-body > [data-dk="share"]:not([data-dkph])'); }
  function dashRangeStatus(msg, err) { var s = $('#d-rstat'); if (!s) return; s.className = 'status' + (err ? ' is-err' : ''); s.textContent = msg || ''; }
  /** اعتبارسنجی هم‌سو با سرور (از ≤ تا، حداکثر ۴۰۰ روز) و خواندن دوباره‌ی داشبورد با بازه */
  function dashApplyRange(from, to) {
    if (!from || !to) return dashRangeStatus('تاریخ را به شکل ۱۴۰۵/۰۷/۱۱ وارد کنید.', 1);
    if (from > to) return dashRangeStatus('تاریخ «از» نباید بعد از تاریخ «تا» باشد.', 1);
    if (daysBetween(from, to) > DASH_MAX_DAYS) return dashRangeStatus('بازه‌ی تاریخ حداکثر ' + fa(DASH_MAX_DAYS) + ' روز می‌تواند باشد.', 1);
    var cm = dashMonths()[0];
    DASH.rng = from === cm.from && to === cm.to ? null : { from: from, to: to };
    dashRefreshRange();
  }
  async function dashRefreshRange() {
    var seq = ++DASH.rseq, row = dashInvEls();
    row.forEach(function (c) { c.setAttribute('aria-busy', 'true'); });
    dashRangeStatus('در حال دریافت…');
    var r = await App.get('/api/dashboard' + dashQuery());
    if (seq !== DASH.rseq) return;
    row.forEach(function (c) { c.removeAttribute('aria-busy'); });
    if (!r.ok || !r.data) return dashRangeStatus((r.data && r.data.message) || 'داده‌ی بازه دریافت نشد؛ اتصال به سرور را بررسی کنید.', 1);
    DASH.data = r.data;
    dashRangeStatus('');
    dashRenderInv();
  }
  function dashRangeChange(e) {
    var t = e.target, sel = $('#d-rmonth'), fi = $('#d-rfrom'), ti = $('#d-rto');
    if (!sel || !fi || !ti) return;
    if (t === sel) {
      if (sel.value === 'custom') { fi.focus(); return; }
      var mo = dashMonths().filter(function (x) { return x.key === sel.value; })[0]; if (!mo) return;
      J.setJ(fi, mo.from); J.setJ(ti, mo.to); fi.style.borderColor = ti.style.borderColor = '';
      return dashApplyRange(mo.from, mo.to);
    }
    if (t !== fi && t !== ti) return;
    var f = J.jval(fi), to = J.jval(ti);
    fi.style.borderColor = fi.value && !f ? 'var(--pom)' : '';
    ti.style.borderColor = ti.value && !to ? 'var(--pom)' : '';
    // ویرایش تاریخ‌ها = «بازه‌ی دلخواه»، مگر دقیقاً یکی از ماه‌های فهرست باشد
    var m = dashMonthOf(f, to), hit = m && [].some.call(sel.options, function (o) { return o.value === m.key; });
    sel.value = hit ? m.key : 'custom';
    dashApplyRange(f, to);
  }
  function dashArea() {
    var inv = DASH.data && DASH.data.invoices, host = $('#d-area'); if (!inv || !host) return;
    var R = dashInvRange(inv), week = DASH.period === 'week';
    var pts = week ? R.week : R.daily;
    // بازه‌ی چندماهه: برچسب محور «ماه/روز»، وگرنه فقط روز
    var multi = pts.length > 0 && J.jParts(pts[0].date)[1] !== J.jParts(pts[pts.length - 1].date)[1];
    var tot = pts.map(function (x) { return inCur(x.total); });
    var avg = tot.map(function (v, i) { var a = tot.slice(Math.max(0, i - 2), i + 1); return a.reduce(function (s, x) { return s + x; }, 0) / a.length; });
    UI.areaChart(host, {
      labels: pts.map(function (x) { return x.date; }), zeroNull: true, unit: cur(),
      series: [{ name: 'جمع روزانه', color: UI.color('--chart-1'), values: tot, area: true }, { name: 'میانگین ۳ روزه', color: UI.color('--chart-4'), values: avg }],
      fmtX: function (i) { var j = J.isoToJ(pts[i].date); return week ? weekday(pts[i].date) : multi ? j.slice(-5) : j.slice(-2); },
      tip: function (i) { var x = pts[i]; return '<div>' + weekday(x.date) + ' ' + J.isoToJ(x.date) + '</div><div><i style="background:var(--chart-6)"></i><b>' + money(x.total) + '</b> ' + esc(cur()) + '</div><div class="tip-sub">' + fa(x.count) + ' فاکتور — میانگین ۳ روزه ' + esc(UI.shortNum(avg[i], cur())) + '</div>'; },
      ariaPoint: function (i) { var x = pts[i]; return J.isoToJ(x.date) + ': ' + moneyT(x.total) + '، ' + fa(x.count) + ' فاکتور، میانگین ۳ روزه ' + fa(avg[i]) + ' ' + cur(); },
      ariaLabel: 'نمودار جمع روزانه‌ی فاکتورهای شعب، ' + (week ? 'هفت روز آخر ' : '') + dashRangeTitle(R.from, R.to) + '؛ با کلیدهای جهت، Home و End بین روزها حرکت کنید.'
    });
  }

  /* ================= ERP status chip (بعد از ورود و هر ۵ دقیقه) ================= */
  var ERP = { timer: null, busy: false, last: null };
  function erpChip(kind, text, tip) {
    var c = $('#erp-chip'); if (!c) return;
    c.className = 'erp-chip ' + kind;
    $('#erp-chip-t').textContent = text;
    c.title = tip || text;
    c.setAttribute('aria-label', text + (tip && tip !== text ? ' — ' + tip : ''));
    var conn = $('#conn');
    conn.className = 'conn ' + (kind === 'ok' ? 'live' : kind === 'checking' ? 'checking' : 'bad');
    conn.querySelector('span').textContent = text + (kind === 'ok' && ERP.last && ERP.last.referenceFacilityTitle ? ' — انبار مبنا: ' + ERP.last.referenceFacilityTitle : '');
    conn.title = tip || '';
  }
  async function checkErp(silent) {
    if (ERP.busy) return;
    ERP.busy = true;
    if (!silent || !ERP.last) erpChip('checking', 'در حال اتصال به ERP…');
    var r = await App.get('/api/erp/status');
    ERP.busy = false;
    var s = r.ok && r.data ? r.data : null;
    var wasOk = ERP.last && ERP.last.connected;
    ERP.last = s;
    var admin = canSee('settings');
    if (!s) erpChip('bad', 'اتصال ERP برقرار نشد', (r.data && r.data.message) || 'سرور پاسخ نداد.');
    else if (!s.configured) erpChip('off', 'ERP تنظیم نشده', admin ? 'برای تنظیم، «تنظیمات و اتصال» را باز کنید.' : 'از مدیر سیستم بخواهید اتصال ERP را تنظیم کند.');
    else if (!s.connected) erpChip('bad', 'اتصال ERP برقرار نشد', (s.message || '') + (admin ? ' — برای بررسی، «تنظیمات و اتصال» را باز کنید.' : ''));
    else erpChip('ok', 'متصل به ERP', 'آخرین بررسی ' + new Date(s.checkedAt).toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit' }));
    if (s && !s.connected && admin) $('#erp-chip').dataset.goto = 'settings'; else $('#erp-chip').removeAttribute('data-goto');
    if (s && s.connected && !wasOk) erpWarmup();
    if ($('#v-settings').classList.contains('on')) settingsKpis();
  }
  /** گرم کردن در پس‌زمینه برای نقش‌هایی که لازم دارند؛ هیچ‌کدام UI را منتظر نمی‌گذارد. */
  function erpWarmup() {
    if (canSee('pricing')) App.post('/api/erp/warmup');
    if (canSee('transfers') && canSee('invoices') && !DASH.tr) loadTransfersSummary();
  }
  function startErpChecks() {
    checkErp(false);
    clearInterval(ERP.timer);
    ERP.timer = setInterval(function () { if (document.visibilityState === 'visible') checkErp(true); }, 5 * 60 * 1000);
    document.addEventListener('visibilitychange', function () {
      if (document.visibilityState === 'visible' && (!ERP.last || Date.now() - new Date(ERP.last.checkedAt).getTime() > 60 * 1000)) checkErp(true);
    });
  }

  /* ================= top bar: جستجوی صفحه، هشدارها ================= */
  var TOP = { matches: [], active: -1 };
  function topOpen(open) {
    var l = $('#top-list'); if (!l) return;
    l.hidden = !open; $('#top-q').setAttribute('aria-expanded', String(open));
    if (!open) $('#top-q').removeAttribute('aria-activedescendant');
  }
  function topFilter() {
    var q = String($('#top-q').value || '').replace(/ي/g, 'ی').replace(/ك/g, 'ک').trim();
    TOP.matches = $$('#nav button[data-v]').filter(function (b) { return !b.hidden; }).map(function (b) {
      return { v: b.dataset.v, t: b.textContent.trim(), g: navGroupLabel(b), a: NAV_ALIAS[b.dataset.v] || '', ic: (b.querySelector('.ti') || { className: '' }).className.replace('ti ', '') };
    }).filter(function (x) { return !q || (x.t + ' ' + x.g + ' ' + x.a).indexOf(q) >= 0; });
    TOP.active = TOP.matches.length ? 0 : -1;
    topRender(); topOpen(true);
  }
  function topRender() {
    $('#top-list').innerHTML = TOP.matches.map(function (x, i) {
      return '<li role="option" id="tq-' + i + '" data-tq="' + i + '" aria-selected="' + (i === TOP.active) + '"><i class="ti ' + esc(x.ic) + '" aria-hidden="true"></i>' + esc(x.t) + '<small>' + esc(x.g) + '</small></li>';
    }).join('') || '<li class="none">صفحه‌ای پیدا نشد</li>';
    if (TOP.active >= 0) $('#top-q').setAttribute('aria-activedescendant', 'tq-' + TOP.active);
  }
  function topPick(i) { var x = TOP.matches[i]; if (!x) return; $('#top-q').value = ''; topOpen(false); show(x.v); }

  /* ================= راهنمای استفاده (محتوای ثابت؛ نمودار جریان SVG دست‌نویس) ================= */
  var GUIDE = [
    { id: 'setup', icon: 'settings', title: 'راه‌اندازی', short: 'ادمین: ERP، انبار مرکزی، شعب، کاربران', roles: ['Admin'], views: ['settings', 'users'], go: 'settings',
      steps: ['در «تنظیمات و اتصال» آدرس API، نام کاربری و رمز ERP را وارد و «تست اتصال» را بزنید.', 'انبار مرکزی (انبار مبنای میانگین متحرک) و در صورت نیاز دوره‌ی مالی را انتخاب کنید.',
        'منبع قیمت را انتخاب کنید: «محاسبه داخل اپ» (فاکتور خرید تأییدشده و گردش انبار مرکزی) یا «ERP».', 'شعب گیرنده را از انبارهای ERP اضافه یا دستی تعریف کنید.',
        'در «کاربران» برای هر نفر کاربر و نقش (مدیر، مالی، انبار، مشاهده‌گر) بسازید.', 'در صورت نیاز ذخیره‌ی خودکار شبانه و «صدور خودکار از تاریخ» را فعال کنید.'],
      tips: [['info', 'رمز ERP فقط روی سرور و رمزنگاری‌شده نگه‌داری می‌شود؛ بعد از هر ورود، اتصال ERP خودکار بررسی می‌شود (چیپ نوار بالا).']] },
    { id: 'openings', icon: 'clipboard-list', title: 'فی انبارگردانی', short: 'دانلود قالب، پر کردن فی، ایمپورت', roles: ['Admin', 'Finance'], views: ['openings'], go: 'openings',
      steps: ['«دانلود قالب اکسل» را بزنید؛ مواد اولیه‌ای که اولین گردششان انبارگردانی است و فی ندارند در قالب هستند.', 'فی هر کالا را به ریال و به ازای واحد پایه‌ی کالا پر کنید.', 'فایل را انتخاب و «بارگذاری و ایمپورت» را بزنید؛ ایمپورت همه‌یا‌هیچ است.'],
      tips: [['warn', 'اگر برای کالایی فی وارد نشود، فی اولین خرید تأییدشده بعد از انبارگردانی مبنا می‌شود (با هشدار).']] },
    { id: 'pricing', icon: 'calculator', title: 'قیمت‌گذاری روز', short: 'محاسبه، بررسی هشدارها، ذخیره', roles: ['Admin', 'Finance'], views: ['pricing'], go: 'pricing', back: 'هشدار یا قیمت ناقص؟ ← فی انبارگردانی',
      steps: ['تاریخ مبنا را انتخاب و «محاسبه قیمت‌ها» را بزنید: آخرین قیمت خرید و میانگین متحرک از گردش انبار مرکزی و BOM چندسطحی.', 'ردیف‌های هشدار و «ناقص» را بررسی کنید؛ با زدن هر ردیف درخت هزینه باز می‌شود.',
        'اگر جزئی قیمت ندارد، فی انبارگردانی آن را ایمپورت و دوباره محاسبه کنید.', '«ذخیره قیمت‌های این روز» را بزنید (یا بگذارید ذخیره‌ی خودکار شبانه انجام شود).'],
      tips: [['warn', 'قبل از ذخیره، هشدارها را بررسی کنید.'], ['warn', 'انبار ERP منفی نمی‌شود؛ هشدار موجودی منفی یعنی گردش ناقص است.']] },
    { id: 'kardex', icon: 'list-search', title: 'کاردکس قیمت کالا', short: 'ریز اسناد و نحوه‌ی محاسبه', roles: ['Admin', 'Finance', 'Viewer'], views: ['kardex'], go: 'kardex',
      steps: ['کالا را جستجو و انتخاب کنید و بازه‌ی تاریخ را بدهید.', 'برای ماده‌ی اولیه هر ورود و خروج انبار مرکزی با فی، منبع فی و میانگین متحرک جاری دیده می‌شود.', 'برای نیمه‌ساخته و نهایی، قیمت ذخیره‌شده‌ی هر روز و درخت BOM با سهم هر جزء را ببینید.'] },
    { id: 'transfers', icon: 'truck-delivery', title: 'حواله انتقال و صدور فاکتور', short: 'وضعیت حواله‌ها و صدور فاکتور', roles: ['Admin', 'Finance', 'Warehouse'], views: ['transfers'], go: 'transfers', back: 'مسدود؟ ← ذخیره‌ی قیمت / اصلاح فی',
      steps: ['بازه‌ی تاریخ و روش قیمت را انتخاب و «نمایش» را بزنید؛ حواله‌های تأییدشده‌ی انبار مرکزی به شعب از ERP خوانده می‌شوند.',
        'وضعیت هر حواله: در انتظار، مسدود، صادرشده، داخلی (بدون فاکتور) یا باطل‌شده.', 'حواله‌ی مسدود را با ذخیره‌ی قیمت روز یا اصلاح فی رفع کنید.',
        'برای یک حواله دکمه‌ی «صدور» همان ردیف، برای چند حواله «صدور انتخاب‌شده‌ها» یا «صدور همه» (با فیلتر شعبه، فقط همان شعبه)؛ یا صدور خودکار شبانه از «صدور خودکار از تاریخ».'],
      tips: [['info', 'از ERP فقط خوانده می‌شود؛ هر حواله دقیقاً یک فاکتور شعبه می‌شود.']] },
    { id: 'invoices', icon: 'file-invoice', title: 'فاکتور شعب', short: 'فاکتور دستی، فهرست، چاپ A5، ابطال، اکسل', roles: ['Admin', 'Finance', 'Warehouse'], views: ['invoice', 'invoices'], go: 'invoices',
      steps: ['فاکتور حواله‌ها از «حواله انتقال و صدور فاکتور» صادر می‌شود (هر حواله یک فاکتور).',
        'برای موارد استثنا (کالای ارسال‌شده بدون حواله)، «فاکتور دستی» را باز کنید، شعبه، تاریخ ارسال و روز مبنای قیمت را انتخاب و اقلام را اضافه کنید.', 'در «فاکتورهای صادرشده» فاکتورها را ببینید، چاپ A5 بگیرید یا خروجی اکسل بگیرید.', 'برای اصلاح، فاکتور را باطل و دوباره صادر کنید.'],
      tips: [['warn', 'فاکتور ذخیره‌شده ویرایش نمی‌شود؛ باطل و دوباره صادر کنید.']] },
    { id: 'reports', icon: 'chart-dots', title: 'گزارش‌ها', short: 'داشبورد، سابقه قیمت‌ها، اکسل', roles: ['Admin', 'Finance', 'Warehouse', 'Viewer'], views: ['dashboard', 'history'], go: 'dashboard',
      steps: ['داشبورد خلاصه‌ی قیمت‌ها، فاکتورها و هشدارها را نشان می‌دهد.', 'در «سابقه قیمت‌ها» قیمت ذخیره‌شده‌ی هر محصول را روز به روز ببینید و روند آن را روی نمودار دنبال کنید.', 'از هر فهرست خروجی اکسل بگیرید.'] }
  ];
  var GUIDE_ROUTINE = ['صبح: قیمت ذخیره‌شده‌ی شبانه و هشدارهای آن را بررسی کنید.', 'حواله‌های مسدود را بررسی و دلیلشان را رفع کنید.', 'فاکتورهای حواله را صادر و فاکتورهای لازم را چاپ کنید.'];
  // جای گره‌ها روی viewBox 1000×400: ردیف اول راست به چپ، ردیف دوم دوباره از راست
  var FLOW_POS = [[873, 90], [618, 90], [363, 90], [108, 90], [873, 300], [618, 300], [363, 300]];
  var GUIDE_INIT = false;
  function guideAllowed(g) { return g.views.some(canSee); }
  function renderGuide() {
    if (!GUIDE_INIT) {
      GUIDE_INIT = true;
      var flow = $('#g-flow');
      var nodes = GUIDE.map(function (g, i) {
        var lock = !guideAllowed(g);
        return '<div class="fl-node' + (lock ? ' locked' : '') + '" style="--i:' + i + ';left:' + (FLOW_POS[i][0] / 10) + '%;top:' + (FLOW_POS[i][1] / 4) + '%;--w:19%">' +
          '<button type="button" data-gstep="' + g.id + '" aria-label="' + esc('مرحله‌ی ' + faDigits(i + 1) + ': ' + g.title + ' — ' + g.short + (lock ? ' (بدون دسترسی برای نقش شما)' : '')) + '">' +
          '<span class="fl-num">' + faDigits(i + 1) + '</span><span class="fl-t"><b>' + esc(g.title) + '</b><span>' + esc(g.short) + '</span></span>' + UI.icon(lock ? 'lock' : g.icon) + '</button>' +
          (g.back ? '<div class="fl-back">' + UI.icon('arrow-back-up') + ' ' + esc(g.back) + '</div>' : '') + '</div>';
      }).join('');
      var main = [
        'M773,90 H718', 'M518,90 H463', 'M263,90 H208',
        'M108,126 V190 Q108,200 118,200 H863 Q873,200 873,210 V262',
        'M773,300 H718', 'M518,300 H463'
      ];
      var alt = [['M363,54 C363,4 618,4 618,52', 490, 18, 'هشدار یا قیمت ناقص؟'], ['M873,336 V372 H230 V170 H330 V128', 560, 392, 'مسدود؟ قیمت را ذخیره یا فی را اصلاح کنید']];
      var svg = '<svg viewBox="0 0 1000 400" aria-hidden="true" focusable="false"><defs>' +
        '<marker id="fl-ah" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path class="fl-head" d="M0,0 L10,5 L0,10 z"/></marker>' +
        '<marker id="fl-ah2" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path class="fl-head alt" d="M0,0 L10,5 L0,10 z"/></marker></defs>' +
        main.map(function (dd, i) { return '<path class="fl-edge" style="--i:' + (i + 1) + '" d="' + dd + '" marker-end="url(#fl-ah)"/>'; }).join('') +
        alt.map(function (a, i) {
          var w = a[3].length * 6.4 + 20;
          return '<path class="fl-edge alt" style="--i:' + (7 + i) + '" d="' + a[0] + '" marker-end="url(#fl-ah2)"/>' +
            '<rect class="fl-lbl-bg" style="--i:' + (7 + i) + '" x="' + (a[1] - w / 2) + '" y="' + (a[2] - 13) + '" width="' + w + '" height="20" rx="10"/>' +
            '<text class="fl-lbl" style="--i:' + (7 + i) + '" x="' + a[1] + '" y="' + (a[2] + 2) + '" text-anchor="middle">' + esc(a[3]) + '</text>';
        }).join('') + '</svg>';
      flow.innerHTML = svg + nodes;
      Array.prototype.forEach.call(flow.querySelectorAll('.fl-edge'), function (p) { try { p.style.setProperty('--len', Math.ceil(p.getTotalLength()) + 'px'); } catch (e) { } });
      $('#g-steps').innerHTML = GUIDE.map(function (g, i) {
        var lock = !guideAllowed(g);
        var goV = canSee(g.go) ? g.go : g.views.filter(canSee)[0];
        return '<details class="card step reveal" id="gs-' + g.id + '"' + (i === 0 ? ' open' : '') + '><summary><span class="fl-num">' + faDigits(i + 1) + '</span><h2>' + esc(g.title) + '</h2>' + UI.icon(lock ? 'lock' : 'chevron-down').replace('class="ti', 'class="chev ti') + '</summary>' +
          '<div class="st-body"><div class="st-meta"><span class="muted">چه کسی:</span>' + g.roles.map(function (r) { return '<span class="role-chip">' + esc(roleLabel[r]) + '</span>'; }).join('') +
          (goV ? '<button type="button" class="btn soft sm" data-goto="' + goV + '">' + UI.icon('arrow-left') + 'رفتن به صفحه</button>' : '<span class="muted">' + UI.icon('lock') + ' این صفحه برای نقش شما باز نیست</span>') + '</div>' +
          '<ol>' + g.steps.map(function (s) { return '<li>' + esc(s) + '</li>'; }).join('') + '</ol>' +
          (g.tips || []).map(function (t) { return '<div class="tip' + (t[0] === 'info' ? ' info' : '') + '">' + UI.icon(t[0] === 'info' ? 'info-circle' : 'alert-triangle') + '<span>' + esc(t[1]) + '</span></div>'; }).join('') + '</div></details>';
      }).join('');
      $('#g-routine').innerHTML = GUIDE_ROUTINE.map(function (r) { return '<li>' + esc(r) + '</li>'; }).join('');
      var roles = ['Admin', 'Finance', 'Warehouse', 'Viewer'];
      $('#g-roles-h').innerHTML = '<tr><th>صفحه</th>' + roles.map(function (r) { return '<th class="c">' + esc(roleLabel[r]) + '</th>'; }).join('') + '</tr>';
      $('#g-roles').innerHTML = $$('#nav button[data-v]').map(function (b) {
        var rr = b.dataset.roles.split(',');
        return '<tr><td>' + esc(b.textContent.trim()) + '</td>' + roles.map(function (r) {
          return '<td class="c">' + (rr.indexOf(r) >= 0 ? '<span class="yes" aria-label="دارد">✓</span>' : '<span class="no" aria-label="ندارد">—</span>') + '</td>';
        }).join('') + '</tr>';
      }).join('');
      window.addEventListener('resize', guideLayout);
    }
    guideLayout();
    UI.reveal($('#v-guide'));
    var f = $('#g-flow');
    if (!f.classList.contains('go')) requestAnimationFrame(function () { f.classList.add('go'); });
  }
  function guideLayout() { var f = $('#g-flow'); if (f && f.offsetParent) f.classList.toggle('vertical', f.clientWidth < 900); }
  function guideFocus(id) {
    var el = document.getElementById('gs-' + id); if (!el) return;
    el.open = true;
    $$('#g-flow [data-gstep]').forEach(function (b) { b.classList.toggle('act', b.dataset.gstep === id); });
    el.scrollIntoView({ behavior: UI.motionOk() ? 'smooth' : 'auto', block: 'start' });
    el.classList.add('hl'); setTimeout(function () { el.classList.remove('hl'); }, 1600);
    var s = el.querySelector('summary'); if (s) s.focus({ preventScroll: true });
  }

  /* ================= pricing ================= */
  // source: 'run' = محاسبه‌ی همین صفحه (قابل ذخیره)، 'saved' = قیمت‌های ذخیره‌شده‌ی یک روز (از تب بازه)
  var RUN = { id: null, date: null, rows: null, timer: null, running: false, source: null };

  /** کارت‌های KPI قیمت‌گذاری — فقط از ردیف‌های همین محاسبه (بدون endpoint جدید). */
  function pricingKpis() {
    var rows = RUN.rows;
    var n = function (k) { return rows ? rows.filter(function (r) { return r.kind === k; }).length : null; };
    var deltas = (rows || []).filter(function (r) { return r.lastPrice && r.avgPrice; }).map(function (r) { return (r.avgPrice - r.lastPrice) / r.lastPrice * 100; });
    var avgD = deltas.length ? Math.round(deltas.reduce(function (a, b) { return a + b; }, 0) / deltas.length * 10) / 10 : null;
    if (avgD === 0) avgD = 0; // -0 → 0 (نمایش «-۰٪» نشود)
    UI.kpis($('#p-kpis'), [
      { label: 'محصولات محاسبه‌شده', value: rows ? fa(rows.length) : '—', hint: RUN.date && rows ? 'تاریخ مبنا ' + J.isoToJ(RUN.date) : (RUN.running ? 'در حال محاسبه…' : 'هنوز محاسبه‌ای اجرا نشده'), icon: 'calculator', accent: true },
      { label: 'نیمه‌ساخته / نهایی', value: rows ? fa(n('semi')) + ' / ' + fa(n('final')) : '—', hint: rows ? fa(n('raw')) + ' ماده اولیه' : '', icon: 'package' },
      { label: 'دارای هشدار', value: rows ? fa(rows.filter(function (r) { return (r.warnings || []).length; }).length) : '—', hint: 'برای دیدن جزئیات روی ردیف بزنید', icon: 'alert-triangle' },
      { label: 'میانگین اختلاف دو روش', value: avgD == null ? '—' : (avgD > 0 ? '+' : '') + fa2(avgD) + '٪', hint: 'میانگین متحرک نسبت به آخرین خرید', icon: 'trending-up' }
    ]);
  }
  function renderPricing() {
    pricingKpis(); pricingCharts();
    if (RUN.running && !RUN.rows) return UI.skeleton($('#p-body'), 8, 7);
    $('#p-body').removeAttribute('aria-busy');
    var rows = RUN.rows || [];
    var q = $('#p-q').value.trim(), t = $('#p-type').value;
    var f = rows.filter(function (r) { return (t === 'all' || r.kind === t) && (!q || (r.title + ' ' + r.code).indexOf(q) >= 0); });
    $('#p-body').innerHTML = f.map(function (r) {
      var d = (r.lastPrice && r.avgPrice) ? (r.avgPrice - r.lastPrice) / r.lastPrice * 100 : null;
      return '<tr class="click" data-pfa="' + r.pfaId + '"><td>' + esc(r.code) + '</td><td><b>' + esc(r.title) + '</b>' + rowWarn(r) + '</td>' +
        '<td><span class="tag ' + r.kind + '">' + (kindLabel[r.kind] || r.kind) + '</span></td><td>' + esc(r.unit) + '</td>' +
        '<td class="n c-last">' + moneyU(r.lastPrice) + '</td><td class="n c-avg">' + moneyU(r.avgPrice) + '</td>' +
        '<td class="n">' + (d == null ? '—' : '<span class="delta ' + (d > 0 ? 'up' : 'dn') + '">' + (d > 0 ? '+' : '') + fa2(Math.round(d * 10) / 10) + '٪</span>') + '</td>' +
        '<td><button class="btn ghost sm"><i class="ti ti-list-details" aria-hidden="true"></i>جزئیات</button></td></tr>';
    }).join('') || (RUN.rows
      ? UI.emptyRow(8, { icon: 'filter', title: 'موردی با این فیلتر نیست', hint: 'جستجو یا نوع محصول را تغییر دهید.' })
      : UI.emptyRow(8, { icon: 'calculator', title: 'هنوز قیمتی محاسبه نشده', hint: 'تاریخ مبنا را انتخاب و «محاسبه قیمت‌ها» را بزنید.' }));
  }
  function rowWarn(r) {
    var w = r.warnings || [];
    if (!w.length) return '';
    var incomplete = r.incompleteLast || r.incompleteAvg || r.incomplete;
    // فقط یک روش ناقص: همان روش نام برده می‌شود (مثل هشدار ردیف سرور)
    var head = !incomplete ? w[0]
      : r.incompleteLast && !r.incompleteAvg ? 'آخرین قیمت خرید ناقص است'
      : r.incompleteAvg && !r.incompleteLast ? 'میانگین متحرک ناقص است'
      : 'برخی اجزا قیمت ندارند';
    return '<div class="warn" title="' + esc(w.join('\n')) + '">' + esc(head) + (w.length > 1 ? ' (+' + fa(w.length - 1) + ' هشدار)' : '') + '</div>';
  }

  async function runPricing() {
    var dateISO = J.jval($('#p-date'));
    if (!dateISO) return toast('تاریخ را به شکل ۱۴۰۵/۰۷/۱۱ وارد کنید', 1);
    var btn = $('#p-run'); btn.disabled = true;
    $('#p-save').disabled = true; $('#p-xls').disabled = true;
    $('#p-prog').hidden = false; var bar = $('#p-prog b'); bar.style.width = '3%';
    $('#p-runwarn').hidden = true;
    UI.status($('#p-status'), 'در حال شروع محاسبه…');
    var r = await App.post('/api/pricing/runs', { date: dateISO });
    if (!r.ok) {
      btn.disabled = false; $('#p-prog').hidden = true;
      var m = (r.data && r.data.message) || 'شروع محاسبه ناموفق بود.';
      UI.status($('#p-status'), m, 'err'); return toast(m, 1);
    }
    RUN.id = r.data.id; RUN.source = 'run'; RUN.date = dateISO; RUN.rows = null; RUN.running = true; renderPricing();
    poll();
  }
  function runEnded() { RUN.running = false; }
  async function poll() {
    clearTimeout(RUN.timer);
    var id = RUN.id;
    var r = await App.get('/api/pricing/runs/' + id);
    if (id !== RUN.id) return;
    var bar = $('#p-prog b');
    if (!r.ok && (r.status === 0 || r.status >= 500)) {
      // خطای شبکه/سرورِ گذرا: محاسبه روی سرور ادامه دارد، کمی بعد دوباره بپرس
      UI.status($('#p-status'), 'ارتباط با سرور قطع شد؛ تلاش دوباره…');
      RUN.timer = setTimeout(poll, 2000);
      return;
    }
    if (!r.ok) {
      $('#p-run').disabled = false; $('#p-prog').hidden = true; runEnded(); renderPricing();
      var m = (r.data && r.data.message) || 'وضعیت محاسبه دریافت نشد.';
      UI.status($('#p-status'), m, 'err'); return toast(m, 1);
    }
    var s = r.data;
    if (s.status === 'Running') {
      var pct = s.total > 0 ? 5 + 90 * s.done / s.total : 4;
      bar.style.width = pct + '%';
      UI.status($('#p-status'), s.message + (s.total > 0 ? ' — ' + fa(s.done) + ' از ' + fa(s.total) : ''));
      RUN.timer = setTimeout(poll, 1000);
      return;
    }
    $('#p-run').disabled = false; runEnded();
    bar.style.width = '100%'; setTimeout(function () { $('#p-prog').hidden = true; }, 500);
    if (s.status === 'Failed') {
      renderPricing();
      UI.status($('#p-status'), s.message, 'err'); toast(s.message, 1); return;
    }
    RUN.rows = s.rows || [];
    renderPricing();
    var period = s.period ? (s.period.title + (s.period.startDay && s.period.endDay ? ' (' + J.isoToJ(s.period.startDay) + ' تا ' + J.isoToJ(s.period.endDay) + ')' : '')) : 'پیدا نشد (میانگین متحرک محاسبه نمی‌شود)';
    UI.status($('#p-status'), fa(RUN.rows.length) + ' محصول برای ' + J.isoToJ(s.date) + ' محاسبه شد — دوره: ' + period +
      (s.facilityTitle ? ' — انبار مبنا: ' + s.facilityTitle : '') + '. برای نگه‌داشتن، قیمت‌ها را ذخیره کنید.' +
      (s.snapshotExists ? ' (برای این روز قبلاً قیمت ذخیره شده است.)' : ''));
    var rw = s.runWarnings || [];
    $('#p-runwarn').innerHTML = rw.map(function (w) { return '<li>' + esc(w) + '</li>'; }).join('');
    $('#p-runwarn').hidden = !rw.length;
    $('#p-save').disabled = false; $('#p-xls').disabled = false;
  }
  async function savePrices(replace) {
    if (!RUN.id) return;
    var btn = $('#p-save'); btn.disabled = true;
    var r = await App.post('/api/pricing/runs/' + RUN.id + '/save', { replace: !!replace });
    btn.disabled = false;
    if (r.status === 409 && r.data && r.data.needsConfirm) {
      var ok = await UI.confirm({
        title: 'جایگزینی قیمت‌های ذخیره‌شده',
        message: 'برای ' + J.isoToJ(RUN.date) + ' قبلاً قیمت ذخیره شده. جایگزین شود؟',
        confirmText: 'جایگزین شود', cancelText: 'انصراف', danger: true, icon: 'refresh'
      });
      if (ok) return savePrices(true);
      return;
    }
    if (!r.ok) return toast((r.data && r.data.message) || 'ذخیره ناموفق بود.', 1);
    toast('قیمت‌های ' + J.isoToJ(RUN.date) + ' ذخیره شد (' + fa(r.data.items) + ' ردیف)');
  }

  /* ================= قیمت‌گذاری بازه‌ای (api/pricing/range) =================
     روزها یکی‌یکی روی سرور محاسبه و ذخیره می‌شوند؛ این بخش فقط شروع/توقف و نمایش پیشرفت است. حالت «روز» دست‌نخورده. */
  var PR = { id: null, timer: null };
  var PR_LABEL = { pending: 'در صف', running: 'در حال محاسبه', saved: 'ذخیره شد', skipped: 'رد شد', failed: 'ناموفق', cancelled: 'لغو شد' };
  function pModeSet(mode) {
    $$('#p-mode [data-pmode]').forEach(function (b) { b.setAttribute('aria-selected', String(b.dataset.pmode === mode)); });
    $('#p-single').hidden = mode !== 'day';
    $('#p-range').hidden = mode !== 'range';
    // در حالت بازه روزها خودکار ذخیره می‌شوند؛ دکمه‌ی ذخیره‌ی یک روز معنا ندارد
    $('#p-save').hidden = mode === 'range';
  }
  /** قیمت‌های ذخیره‌شده‌ی یک روز (snapshot) در جدول، KPIها، نمودارها و کشوی جزئیات؛ از api/history (بدون محاسبه‌ی جدید). */
  async function loadSavedDay(iso) {
    clearTimeout(RUN.timer);
    RUN.id = null; RUN.source = 'saved'; RUN.date = iso; RUN.rows = null; RUN.running = true; renderPricing();
    $('#p-xls').disabled = true; $('#p-save').disabled = true; $('#p-runwarn').hidden = true;
    var r = await App.get('/api/history?from=' + iso + '&to=' + iso);
    if (RUN.source !== 'saved' || RUN.date !== iso) return;
    RUN.running = false;
    if (!r.ok || !r.data) { RUN.rows = []; renderPricing(); return toast((r.data && r.data.message) || 'قیمت‌های ذخیره‌شده‌ی این روز دریافت نشد.', 1); }
    RUN.rows = (r.data.rows || []).map(function (x) {
      return { pfaId: 'i' + x.itemId, itemId: x.itemId, code: x.code, title: x.title, kind: x.kind, unit: x.unit, lastPrice: x.lastPrice, avgPrice: x.avgPrice,
        incomplete: x.incomplete, incompleteLast: x.incompleteLast, incompleteAvg: x.incompleteAvg, warnings: x.warnings || [] };
    });
    renderPricing();
    $('#p-xls').disabled = !RUN.rows.length;
    $$('#pr-days [data-prday]').forEach(function (b) { b.setAttribute('aria-pressed', String(b.dataset.prday === iso)); });
    UI.status($('#pr-status'), 'قیمت‌های ذخیره‌شده‌ی ' + J.isoToJ(iso) + ' (' + fa(RUN.rows.length) + ' محصول) در جدول پایین نمایش داده شد.' +
      (r.data.truncated ? ' (فقط بخشی از ردیف‌ها نمایش داده شد)' : ''), 'ok');
  }
  async function rangeStart() {
    var f = J.jval($('#pr-from')), t = J.jval($('#pr-to'));
    if (!f || !t) return toast('بازه را به شکل ۱۴۰۵/۰۷/۰۱ وارد کنید', 1);
    if ($('#pr-recompute').checked) {
      var ok = await UI.confirm({
        title: 'محاسبه‌ی دوباره‌ی روزهای ذخیره‌شده',
        message: 'روزهای ذخیره‌شده‌ی این بازه دوباره محاسبه و جایگزین می‌شوند. ادامه؟',
        confirmText: 'ادامه', cancelText: 'انصراف', danger: true, icon: 'refresh'
      });
      if (!ok) return;
    }
    $('#pr-start').disabled = true;
    UI.status($('#pr-status'), 'در حال شروع…');
    var r = await App.post('/api/pricing/range', { from: f, to: t, recompute: $('#pr-recompute').checked });
    if (!r.ok || !r.data) {
      $('#pr-start').disabled = false;
      var m = (r.data && r.data.message) || 'شروع قیمت‌گذاری بازه‌ای ناموفق بود.';
      UI.status($('#pr-status'), m, 'err'); return toast(m, 1);
    }
    if (r.data.alreadyRunning) toast('یک قیمت‌گذاری بازه‌ای دیگر در جریان است؛ پیشرفت همان نمایش داده می‌شود.', 1);
    rangeShow(r.data);
  }
  async function rangeStop() {
    if (!PR.id) return;
    $('#pr-stop').disabled = true;
    var r = await App.post('/api/pricing/range/' + PR.id + '/cancel', {});
    if (!r.ok) { $('#pr-stop').disabled = false; return toast((r.data && r.data.message) || 'توقف ناموفق بود.', 1); }
    rangeShow(r.data);
  }
  async function rangePoll() {
    clearTimeout(PR.timer);
    var id = PR.id; if (!id) return;
    var r = await App.get('/api/pricing/range/' + id);
    if (id !== PR.id) return;
    if (!r.ok && (r.status === 0 || r.status >= 500)) {
      UI.status($('#pr-status'), 'ارتباط با سرور قطع شد؛ تلاش دوباره…');
      PR.timer = setTimeout(rangePoll, 2000); return;
    }
    if (!r.ok || !r.data) {
      PR.id = null; $('#pr-start').disabled = false; $('#pr-stop').hidden = true; $('#pr-prog').hidden = true; $('#pr-dayprog').hidden = true;
      return UI.status($('#pr-status'), (r.data && r.data.message) || 'وضعیت قیمت‌گذاری بازه‌ای دریافت نشد.', 'err');
    }
    rangeShow(r.data);
  }
  function rangeCounts(days) {
    var c = { saved: 0, skipped: 0, failed: 0, cancelled: 0 };
    days.forEach(function (d) { if (c[d.status] != null) c[d.status]++; });
    return c;
  }
  function rangeShow(j) {
    clearTimeout(PR.timer);
    PR.id = j.id;
    var running = j.state === 'running', days = j.days || [];
    $('#pr-start').disabled = running;
    $('#pr-stop').hidden = !running; if (running) $('#pr-stop').disabled = false;
    $('#pr-prog').hidden = !running; $('#pr-dayprog').hidden = !running || !j.dayTotal;
    $('#pr-days').innerHTML = days.map(function (d) {
      var msg = d.status === 'running' ? (j.dayMessage || '') : d.status === 'pending' ? '' : d.message;
      // روز ذخیره‌شده (یا ردشده چون قبلاً ذخیره بود): با کلیک قیمت‌هایش در جدول پایین باز می‌شود
      var open = d.status === 'saved' || d.status === 'skipped';
      var day = open
        ? '<button type="button" class="btn ghost sm" data-prday="' + esc(d.date) + '" aria-pressed="' + String(RUN.source === 'saved' && RUN.date === d.date) + '" title="نمایش قیمت‌های ذخیره‌شده‌ی این روز"><i class="ti ti-eye" aria-hidden="true"></i>' + esc(J.isoToJ(d.date)) + '</button>'
        : '<b>' + esc(J.isoToJ(d.date)) + '</b>';
      return '<li>' + day + '<span class="pr-st ' + esc(d.status) + '">' + esc(PR_LABEL[d.status] || d.status) + '</span>' +
        (d.hasWarnings ? '<span class="pr-st warning">هشدار</span>' : '') +
        (msg ? '<span class="m">' + esc(msg) + '</span>' : '') + '</li>';
    }).join('');
    var c = rangeCounts(days);
    var head = 'بازه‌ی ' + J.isoToJ(j.from) + ' تا ' + J.isoToJ(j.to) + (j.recompute ? ' (با محاسبه‌ی دوباره‌ی روزهای ذخیره‌شده)' : '') +
      ' — شروع: ' + (j.startedBy || '') + (j.startedAt ? '، ' + dtFa(j.startedAt) : '') +
      (j.cancelledBy ? ' — توقف: ' + j.cancelledBy : '');
    if (running) {
      $('#pr-prog b').style.width = Math.max(3, 100 * j.done / Math.max(1, j.total)) + '%';
      $('#pr-dayprog b').style.width = (j.dayTotal ? 100 * j.dayDone / j.dayTotal : 0) + '%';
      var cur = j.current ? ' — روز ' + fa(Math.min(j.done + 1, j.total)) + ' از ' + fa(j.total) + ': ' + J.isoToJ(j.current) : '';
      var dp = j.dayMessage ? ' — ' + j.dayMessage + (j.dayTotal ? ' (' + fa(j.dayDone) + ' از ' + fa(j.dayTotal) + ')' : '') : '';
      UI.status($('#pr-status'), head + cur + dp);
      PR.timer = setTimeout(rangePoll, 1000);
      return;
    }
    // اکسل کل بازه: همه‌ی روزهای ذخیره‌شده‌ی این بازه (از api/history)
    var openDays = days.filter(function (d) { return d.status === 'saved' || d.status === 'skipped'; });
    PR.from = j.from; PR.to = j.to;
    $('#pr-xls').disabled = !openDays.length;
    // بعد از پایان کار: آخرین روز ذخیره‌شده یک بار خودکار در جدول باز شود
    if (openDays.length && PR.autoOpened !== j.id && !$('#p-range').hidden) {
      PR.autoOpened = j.id;
      if (!(RUN.source === 'run' && RUN.rows)) loadSavedDay(openDays[openDays.length - 1].date);
    }
    var parts = [fa(c.saved) + ' ذخیره', fa(c.skipped) + ' رد شد', fa(c.failed) + ' ناموفق'];
    if (c.cancelled) parts.push(fa(c.cancelled) + ' لغو شد');
    UI.status($('#pr-status'), head + ' — ' + (j.state === 'cancelled' ? 'متوقف شد' : j.state === 'failed' ? 'با خطا متوقف شد' : 'پایان یافت') + ': ' + parts.join('، ') + '.', c.failed ? 'err' : 'ok');
  }
  /** بعد از بارگذاری دوباره‌ی صفحه: آخرین کار بازه‌ای (در جریان یا تمام‌شده) نمایش داده می‌شود. */
  async function rangeResume() {
    var r = await App.get('/api/pricing/range/latest');
    if (!r.ok || !r.data || !r.data.id) return;
    J.setJ($('#pr-from'), r.data.from); J.setJ($('#pr-to'), r.data.to);
    $('#pr-recompute').checked = !!r.data.recompute;
    // در جریان، یا تمام‌شده در ۲ ساعت اخیر: خلاصه بعد از بارگذاری دوباره دیده شود
    var fin = r.data.finishedAt ? Date.parse(/Z$|[+-]\d\d:\d\d$/.test(r.data.finishedAt) ? r.data.finishedAt : r.data.finishedAt + 'Z') : NaN;
    if (r.data.state === 'running' || (!isNaN(fin) && Date.now() - fin < 2 * 36e5)) pModeSet('range');
    rangeShow(r.data);
  }

  /* ================= detail drawer ================= */
  /* میانگین گره از گردش خود کالاست (زیرشاخه‌ها ستون میانگین ندارند): پرچم avgFromOwnWalk، یا در snapshotهای قدیمی
     یادداشت خط (OwnStockAverageLine) / یادداشت ردیف (OwnStockAverage) سرور. */
  var OWN_WALK_LINE = 'میانگین این جزء از روی موجودی خودش در انبار مرکزی حساب شده، نه از قیمت اجزایش؛ جزئیات در صفحه‌ی «کاردکس قیمت کالا»';
  var OWN_WALK_ROW = 'میانگین متحرک این کالا از روی موجودی خودش';
  function isOwnWalk(node, warns) {
    if (node && node.avgFromOwnWalk) return true;
    return (warns || (node && node.warnings) || []).some(function (w) { w = String(w || ''); return w === OWN_WALK_LINE || w.indexOf(OWN_WALK_ROW) === 0; });
  }
  /** برچسب کم‌رنگ به‌جای «—» در ستون میانگین زیرشاخه‌های کالای گردش‌دار (فقط نمایشی) */
  function ownWalkLabel(name) {
    return '<span class="ow-lbl" title="میانگین متحرک ‹' + esc(name) + '› از گردش خودش در انبار مرکزی حساب شده، نه از جمع اجزا">از گردش خود ‹' + esc(name) + '›</span>';
  }
  /** ownAnc = عنوان نزدیک‌ترین نیای گردش‌دار (null = ندارد) */
  function treeHtml(nodes, depth, ownAnc) {
    return (nodes || []).map(function (l) {
      var k = l.kind === 'semi' ? 'semi' : l.kind === 'cycle' ? 'cycle' : 'raw';
      var w = l.warnings || [];
      var h = '<div class="node"><div class="t"><span class="tag ' + k + '">' + kindLabel[k] + '</span>' + esc(l.title) +
        (w.length ? '<span class="warn" title="' + esc(w.join('، ')) + '">⚠</span>' : '') + '</div>' +
        '<div class="v">' + fa2(l.qty) + ' ' + esc(l.unitTitle || '') + '</div><div class="v c-last">' + moneyU(l.lineLast) + '</div><div class="v c-avg">' +
        (ownAnc && noAmt(l.lineAvg) ? ownWalkLabel(ownAnc) : moneyU(l.lineAvg)) + '</div></div>';
      if (l.children && l.children.length) h += '<div class="kid">' + treeHtml(l.children, depth + 1, isOwnWalk(l) ? l.title : ownAnc) + '</div>';
      return h;
    }).join('');
  }
  function openDrawer(r, detail, dateISO, extra) {
    var cc = (PUB.costComponents || []).map(function (c) {
      return '<div class="node"><div>' + esc(c.title) + '</div><div></div><div class="v">' + (c.enabled ? moneyU(0) : '<span class="disabled-tag">غیرفعال</span>') + '</div><div class="v">' + (c.enabled ? moneyU(0) : '<span class="disabled-tag">غیرفعال</span>') + '</div></div>';
    }).join('');
    var warns = r.warnings || [];
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title">' + esc(r.title) + '</h1>' +
      '<p class="sub">' + esc(r.code) + ' — ' + (kindLabel[r.kind] || r.kind) + ' — به ازای هر ' + esc(r.unit || 'واحد') + ' — ' + J.isoToJ(dateISO) + (extra ? ' — ' + esc(extra) : '') + '</p></div>' +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
      '<div style="overflow-x:auto">' +
      '<div class="tree"><div class="node head"><div>جزء</div><div class="v">مقدار مصرف</div><div class="v">آخرین قیمت خرید</div><div class="v">میانگین متحرک</div></div>' +
      (detail ? treeHtml(detail.children || [], 0, isOwnWalk(detail) || isOwnWalk(null, warns) ? (detail.title || r.title) : null) : '<p class="muted">درخت هزینه در دسترس نیست.</p>') + cc +
      '<div class="node tot"><div>بهای تمام‌شده</div><div></div><div class="v c-last">' + moneyU(r.lastPrice) + '</div><div class="v c-avg">' + moneyU(r.avgPrice) + '</div></div></div></div>' +
      (warns.length ? '<ul class="warns">' + warns.map(function (w) { return '<li>' + esc(w) + '</li>'; }).join('') + '</ul>' : '') +
      '<p class="muted">مقادیر زیرشاخه‌ها به ازای یک واحد از همان نیمه‌ساخته است و در مقدار مصرف سطح بالاتر ضرب شده. مبالغ به ' + esc(PUB.currency || 'ریال') + '.</p>';
    openDrawerShell();
  }
  /** باز کردن پنل جزئیات با برگرداندن فوکوس به دکمه/ردیف شروع‌کننده هنگام بستن. */
  var drawerTrigger = null;
  function openDrawerShell(trigger) {
    if (!$('#drawer').classList.contains('open')) drawerTrigger = trigger || document.activeElement;
    $('#drawer').classList.add('open');
    $('#dclose').onclick = closeDrawer;
    $('#dclose').focus();
  }
  function closeDrawer() {
    if (!$('#drawer').classList.contains('open')) return;
    $('#drawer').classList.remove('open');
    MKD.id = null; MKD.src = null;
    if (drawerTrigger && document.contains(drawerTrigger) && drawerTrigger.focus) drawerTrigger.focus();
    drawerTrigger = null;
  }
  // مسیر مشترک کشو برای hifo.js: بستن با دکمه، پس‌زمینه یا Escape همه از closeDrawer و فوکوس را برمی‌گردانند
  App.openDrawerShell = openDrawerShell;
  App.closeDrawer = closeDrawer;
  async function openRunDetail(pfaId) {
    var r = (RUN.rows || []).find(function (x) { return String(x.pfaId) === String(pfaId); });
    if (!r) return;
    // ردیف ذخیره‌شده (تب بازه): درخت از snapshot
    if (RUN.source === 'saved') return openHistoryDetail(r.itemId);
    var d = await App.get('/api/pricing/runs/' + RUN.id + '/rows/' + pfaId);
    if (!d.ok) return toast((d.data && d.data.message) || 'جزئیات دریافت نشد.', 1);
    openDrawer(r, d.data, RUN.date);
  }
  async function openHistoryDetail(itemId) {
    var d = await App.get('/api/history/items/' + itemId);
    if (!d.ok) return toast((d.data && d.data.message) || 'جزئیات دریافت نشد.', 1);
    var x = d.data;
    openDrawer(x, x.detail, x.date, x.source === 'Nightly' ? 'ذخیره‌ی شبانه' : 'ذخیره‌ی دستی');
  }

  /* ================= opening balances (فی اولین انبارگردانی) ================= */
  function obErrors(list) {
    var ul = $('#o-errors');
    ul.innerHTML = (list || []).map(function (e) { return '<li>' + esc(e) + '</li>'; }).join('');
    ul.hidden = !(list && list.length);
  }
  async function loadOpenings() {
    UI.status($('#o-status'), 'در حال دریافت…');
    UI.skeleton($('#o-body'), 6, 5);
    var r = await App.get('/api/opening-balances');
    if (!r.ok) {
      var em = (r.data && r.data.message) || 'دریافت فی‌ها ناموفق بود.';
      UI.status($('#o-status'), em, 'err');
      $('#o-body').removeAttribute('aria-busy');
      $('#o-body').innerHTML = UI.emptyRow(6, { icon: 'alert-circle', title: 'دریافت فی‌ها ناموفق بود', hint: 'اتصال را بررسی و صفحه را دوباره باز کنید.' });
      return toast(em, 1);
    }
    var d = r.data;
    var rows = d.rows || [];
    $('#o-body').removeAttribute('aria-busy');
    $('#o-body').innerHTML = rows.map(function (x) {
      var cls = x.status === 'used' ? 'ok' : (x.status === 'erp' || x.status === 'bom') ? 'ign' : 'unk';
      return '<tr><td>' + esc(x.productCode) + '</td><td>' + esc(x.productTitle) + '</td><td class="n">' + fa(x.fee) + '</td>' +
        '<td><span class="ob-st ' + cls + '">' + esc(x.statusLabel) + '</span></td>' +
        '<td class="muted">' + esc(x.importedBy) + '</td>' +
        '<td><button class="btn danger sm" data-obdel="' + x.id + '" data-obname="' + esc(x.productTitle || x.productCode) + '"><i class="ti ti-trash" aria-hidden="true"></i>حذف</button></td></tr>';
    }).join('') || UI.emptyRow(6, { icon: 'file-spreadsheet', title: 'برای انبار مبنا فی‌ای ایمپورت نشده', hint: 'قالب اکسل را دانلود، پر و بارگذاری کنید.' });
    var facility = d.facilityTitle ? 'انبار مبنا: ' + d.facilityTitle + ' — ' : '';
    UI.status($('#o-status'), facility + fa(rows.length) + ' ردیف' + (d.message ? ' — ' + d.message : ''));
    var cnt = function (f) { return rows.filter(f).length; };
    UI.kpis($('#o-kpis'), [
      { label: 'فی‌های ایمپورت‌شده', value: fa(rows.length), hint: d.facilityTitle ? 'انبار مبنا: ' + d.facilityTitle : 'انبار مبنا انتخاب نشده', icon: 'clipboard-list', accent: true },
      { label: 'در محاسبه استفاده می‌شود', value: fa(cnt(function (x) { return x.status === 'used'; })), icon: 'circle-check' },
      { label: 'نادیده گرفته می‌شود', value: fa(cnt(function (x) { return x.status === 'erp' || x.status === 'bom'; })), hint: 'فی از ERP یا BOM می‌آید', icon: 'ban' },
      { label: 'وضعیت نامشخص', value: fa(cnt(function (x) { return x.status !== 'used' && x.status !== 'erp' && x.status !== 'bom'; })), icon: 'info-circle' }
    ]);
    openingsChart(rows);
  }
  async function uploadOpenings() {
    var f = $('#o-file').files[0];
    if (!f) return toast('فایل اکسل پرشده را انتخاب کنید.', 1);
    var fd = new FormData();
    fd.append('file', f, f.name);
    var btn = $('#o-up'); btn.disabled = true; obErrors(null);
    UI.status($('#o-status'), 'در حال بررسی و ایمپورت…');
    var r = await App.upload('/api/opening-balances/import', fd);
    btn.disabled = false;
    if (!r.ok) {
      var m = (r.data && r.data.message) || 'ایمپورت ناموفق بود.';
      UI.status($('#o-status'), m, 'err'); obErrors(r.data && r.data.errors);
      return toast(m, 1);
    }
    $('#o-file').value = '';
    toast('ایمپورت شد: ' + fa(r.data.inserted) + ' ردیف جدید، ' + fa(r.data.updated) + ' ردیف جایگزین');
    loadOpenings();
  }
  async function deleteOpening(id, name) {
    var ok = await UI.confirm({
      title: 'حذف فی انبارگردانی',
      message: 'فی انبارگردانی «' + name + '» حذف شود؟ محاسبه‌ی بعدی برای انبارگردانی این کالا فی اولین خرید تأییدشده را مبنا می‌گیرد.',
      confirmText: 'حذف شود', cancelText: 'انصراف', danger: true, icon: 'trash'
    });
    if (!ok) return;
    var r = await App.del('/api/opening-balances/' + id);
    if (!r.ok) return toast((r.data && r.data.message) || 'حذف ناموفق بود.', 1);
    toast('حذف شد'); loadOpenings();
  }

  /* ================= «قیمت دستی» کالا و قلم =================
     ذخیره برای کالا: POST api/manual-prices (از تاریخ اجرا در همه‌ی فاکتورهای بعدی، از جمله صدور خودکار).
     فقط این فاکتور: سمت مرورگر نگه داشته و فقط با درخواست صدور فرستاده می‌شود (مثل ٪ افزایش). مبالغ ورودی همیشه ریال‌اند. */
  var MPX = { items: null, loading: null, matches: [], active: -1, sel: null, rows: null, more: false, busy: false };
  var MP = {}; // حواله‌ها: issuanceId → { pfaId: بهای پایه‌ی «فقط این فاکتور» (ریال) }
  // برچسب نوع کالا (kindLabel بالاتر در همین فایل با برچسب نوع فاکتور بازتعریف می‌شود)
  var MP_KIND = { raw: 'ماده اولیه', semi: 'نیمه‌ساخته', final: 'نهایی' };
  function isManualSrc(s) { return s === 'manual_item' || s === 'manual_line'; }
  function mpTag(src) {
    return '<span class="mp-tag" title="' + (src === 'manual_line' ? 'قیمت دستی فقط برای این فاکتور' : 'قیمت دستی ذخیره‌شده برای کالا') + '">قیمت دستی</span>';
  }
  /** ریال صحیح بیشتر از ۰ و حداکثر ۱۰^۱۲؛ null = نامعتبر */
  function parsePrice(s) {
    var v = J.toEn(String(s == null ? '' : s).trim()).replace(/[,٬\s]/g, '').replace(/٫/g, '.');
    if (!/^(\d+\.?\d*|\.\d+)$/.test(v)) return null;
    var n = Math.round(parseFloat(v));
    return isNaN(n) || n <= 0 || n > 1e12 ? null : n;
  }
  /** زمان UTC سرور → «۱۴۰۵/۰۸/۰۲ ۱۰:۱۵» به وقت تهران */
  var TZT = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Tehran', hour: '2-digit', minute: '2-digit', hour12: false });
  var TZD = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit' });
  function dtFa(s) {
    if (!s) return '';
    var d = new Date(/Z$|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z');
    if (isNaN(d)) return '';
    return J.isoToJ(TZD.format(d)) + ' ' + J.faD(TZT.format(d));
  }

  /**
   * دیالوگ «افزودن قیمت». o = { title, code, unit, price (قیمت فعلی یا null), date (پیش‌فرض «از تاریخ»), allowLine, lineOff (چرا نه),
   * lineValue (قیمت فعلی «فقط این فاکتور»), canClear } → Promise<{ scope: 'line'|'item'|'clear', price, from, note } | null>
   * لایه‌ی خودش (نه dialog مودال) تا انتخاب‌گر تاریخ شمسی رویش باز شود.
   */
  function mpDialog(o) {
    return new Promise(function (resolve) {
      var trigger = document.activeElement;
      var scope0 = o.allowLine && o.lineValue != null ? 'line' : o.allowLine && o.preferLine ? 'line' : 'item';
      var ov = document.createElement('div'); ov.className = 'mp-ov';
      ov.innerHTML = '<div class="mp-dlg" role="dialog" aria-modal="true" aria-labelledby="mpd-t" aria-describedby="mpd-s">' +
        '<h3 id="mpd-t">افزودن قیمت دستی</h3><p class="sub" id="mpd-s"><b>' + esc(o.title || '') + '</b>' + (o.code ? ' — ' + esc(o.code) : '') + (o.unit ? ' — واحد: ' + esc(o.unit) : '') +
        '<br>' + (o.price != null ? 'قیمت فعلی: ' + esc(moneyT(o.price)) : '<span class="warn">قیمت ندارد</span>') + '</p>' +
        '<div class="field"><label for="mpd-price">بهای واحد پایه (ریال به ازای هر ' + esc(o.unit || 'واحد') + '، پیش از ٪ افزایش)</label>' +
        '<input id="mpd-price" inputmode="decimal" dir="ltr" autocomplete="off" value="' + (o.lineValue != null ? o.lineValue : '') + '"></div>' +
        '<fieldset><legend class="sr-only">دامنه‌ی قیمت دستی</legend>' +
        '<label class="' + (o.allowLine ? '' : 'off') + '"><input type="radio" name="mpd-scope" value="line"' + (o.allowLine ? '' : ' disabled') + (scope0 === 'line' ? ' checked' : '') + '>' +
        '<span>فقط برای این فاکتور<small>' + esc(o.allowLine ? 'ذخیره نمی‌شود؛ فقط همراه صدور همین فاکتور فرستاده می‌شود.' : (o.lineOff || 'برای این کالا ممکن نیست.')) + '</small></span></label>' +
        '<label><input type="radio" name="mpd-scope" value="item"' + (scope0 === 'item' ? ' checked' : '') + '>' +
        '<span>ذخیره برای کالا<small>از تاریخ اجرا در همه‌ی فاکتورهای بعدی (حواله، غذای پرسنلی، دستی و صدور خودکار) به‌جای قیمت روز.</small></span></label></fieldset>' +
        '<div class="field" data-mpitem><label for="mpd-from">از تاریخ</label><input id="mpd-from" class="jdate" autocomplete="off"></div>' +
        '<div class="field" data-mpitem><label for="mpd-note">توضیح (اختیاری)</label><input id="mpd-note" maxlength="500" autocomplete="off"></div>' +
        '<div class="err" id="mpd-err" role="alert"></div>' +
        '<div class="dlg-f"><button type="button" class="btn primary" id="mpd-ok"><i class="ti ti-device-floppy" aria-hidden="true"></i>ثبت قیمت</button>' +
        (o.canClear ? '<button type="button" class="btn danger sm" id="mpd-clear"><i class="ti ti-eraser" aria-hidden="true"></i>حذف قیمت این فاکتور</button>' : '') +
        '<button type="button" class="btn ghost" id="mpd-no">انصراف</button></div></div>';
      document.body.appendChild(ov);
      var dlg = ov.querySelector('.mp-dlg');
      J.setJ(ov.querySelector('#mpd-from'), o.date || PUB.todayTehran || J.todayTehran());
      function scope() { var c = ov.querySelector('input[name="mpd-scope"]:checked'); return c ? c.value : 'item'; }
      function sync() { Array.prototype.forEach.call(ov.querySelectorAll('[data-mpitem]'), function (f) { f.hidden = scope() !== 'item'; }); }
      sync();
      var done = false;
      function finish(v) {
        if (done) return; done = true;
        ov.remove();
        if (trigger && trigger.focus && document.contains(trigger)) { try { trigger.focus(); } catch (e) { } }
        resolve(v);
      }
      function ok() {
        var err = ov.querySelector('#mpd-err');
        var p = parsePrice(ov.querySelector('#mpd-price').value);
        if (p == null) { err.textContent = 'قیمت باید عددی بیشتر از صفر و حداکثر ۱۰۰۰ میلیارد ریال باشد.'; ov.querySelector('#mpd-price').focus(); return; }
        var sc = scope();
        if (sc === 'line') return finish({ scope: 'line', price: p });
        var from = J.jval(ov.querySelector('#mpd-from'));
        if (!from) { err.textContent = 'تاریخ اجرا را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید.'; ov.querySelector('#mpd-from').focus(); return; }
        finish({ scope: 'item', price: p, from: from, note: ov.querySelector('#mpd-note').value.trim() });
      }
      ov.addEventListener('change', function (e) { if (e.target.name === 'mpd-scope') sync(); });
      ov.querySelector('#mpd-ok').onclick = ok;
      ov.querySelector('#mpd-no').onclick = function () { finish(null); };
      var clr = ov.querySelector('#mpd-clear'); if (clr) clr.onclick = function () { finish({ scope: 'clear' }); };
      ov.addEventListener('mousedown', function (e) { if (e.target === ov) finish(null); });
      ov.addEventListener('keydown', function (e) {
        e.stopPropagation(); // Esc/Tab به کشوی زیر نرسد
        if (e.key === 'Escape') { e.preventDefault(); finish(null); return; }
        if (e.key === 'Enter' && e.target.tagName === 'INPUT' && e.target.type !== 'radio') { e.preventDefault(); ok(); return; }
        UI.trapTab(dlg, e);
      });
      ov.querySelector('#mpd-price').focus();
    });
  }
  /** «ذخیره برای کالا»: it = { pfaId, code, title, unit }، r از mpDialog */
  async function mpSaveItem(it, r) {
    var res = await App.post('/api/manual-prices', { pfaId: it.pfaId, unitPrice: r.price, effectiveFrom: r.from, note: r.note || null, code: it.code, title: it.title, unit: it.unit });
    if (!res.ok) { toast((res.data && res.data.message) || 'ثبت قیمت دستی ناموفق بود.', 1); return false; }
    MPX.rows = null;
    toast('قیمت دستی «' + (it.title || ('#' + it.pfaId)) + '» از ' + J.isoToJ(r.from) + ' ذخیره شد');
    return true;
  }

  /* ---------- صفحه‌ی «قیمت دستی» ---------- */
  function openManualPrices() {
    if (!J.jval($('#mp-from'))) J.setJ($('#mp-from'), PUB.todayTehran || J.todayTehran());
    loadManualPrices();
  }
  async function loadManualPrices() {
    UI.status($('#mp-status'), 'در حال دریافت…');
    UI.skeleton($('#mp-body'), 9, 4);
    var r = await App.get('/api/manual-prices');
    $('#mp-body').removeAttribute('aria-busy');
    if (!r.ok) {
      var em = (r.data && r.data.message) || 'دریافت قیمت‌های دستی ناموفق بود.';
      UI.status($('#mp-status'), em, 'err');
      $('#mp-body').innerHTML = UI.emptyRow(9, { icon: 'alert-circle', title: 'دریافت قیمت‌های دستی ناموفق بود', hint: 'صفحه را دوباره باز کنید.' });
      return toast(em, 1);
    }
    MPX.rows = r.data.rows || [];
    UI.status($('#mp-status'), '');
    renderManualPrices();
  }
  function mpStateHtml(x) {
    if (!x.isActive) return '<span class="st Cancelled">حذف‌شده</span>';
    if (x.isCurrent) return '<span class="st Active">جاری</span>';
    if (x.isFuture) return '<span class="tag">از ' + J.isoToJ(x.effectiveFrom) + '</span>';
    return '<span class="muted">جایگزین‌شده (تاریخ قبل‌تر)</span>';
  }
  function mpRowHtml(x, withHist) {
    return '<tr' + (x.isActive ? '' : ' class="muted"') + '><td>' + esc(x.code) + '</td><td>' + esc(x.title || ('#' + x.pfaId)) + '</td><td>' + esc(x.unit) + '</td>' +
      '<td class="n">' + moneyU(x.unitPrice) + '</td><td>' + J.isoToJ(x.effectiveFrom) + '</td><td>' + mpStateHtml(x) + '</td>' +
      '<td class="muted">' + esc(x.createdBy) + ' — ' + dtFa(x.createdAt) + (x.deactivatedBy ? '<div>حذف: ' + esc(x.deactivatedBy) + ' — ' + dtFa(x.deactivatedAt) + '</div>' : '') + '</td>' +
      '<td>' + esc(x.note || '') + '</td><td style="white-space:nowrap">' +
      (x.isActive ? '<button class="btn danger sm" data-mpdel="' + x.id + '" data-mpname="' + esc(x.title || ('#' + x.pfaId)) + '"><i class="ti ti-trash" aria-hidden="true"></i>حذف</button> ' : '') +
      (withHist ? '<button class="btn ghost sm" data-mphist="' + x.pfaId + '"><i class="ti ti-history" aria-hidden="true"></i>سابقه</button>' : '') + '</td></tr>';
  }
  function renderManualPrices() {
    var rows = MPX.rows || [], showOff = $('#mp-inactive').checked;
    var shown = rows.filter(function (x) { return showOff || x.isActive; });
    $('#mp-body').innerHTML = shown.map(function (x) { return mpRowHtml(x, true); }).join('') ||
      UI.emptyRow(9, { icon: 'edit-circle', title: showOff ? 'هنوز قیمت دستی ثبت نشده' : 'قیمت دستی فعالی نیست', hint: 'کالا را جستجو کنید، بهای واحد پایه و تاریخ اجرا را وارد و «ذخیره» را بزنید.' });
    $('#mp-fq').dispatchEvent(new Event('input'));
    var active = rows.filter(function (x) { return x.isActive; });
    var items = {}; active.forEach(function (x) { items[x.pfaId] = 1; });
    UI.kpis($('#mp-kpis'), [
      { label: 'کالاهای با قیمت دستی', value: fa(Object.keys(items).length), hint: 'دارای ردیف فعال', icon: 'edit-circle', accent: true },
      { label: 'جاری (امروز اعمال می‌شود)', value: fa(active.filter(function (x) { return x.isCurrent; }).length), icon: 'circle-check' },
      { label: 'از تاریخ آینده', value: fa(active.filter(function (x) { return x.isFuture; }).length), icon: 'calendar-event' },
      { label: 'حذف‌شده (سابقه)', value: fa(rows.length - active.length), icon: 'history' }
    ]);
  }
  function mpHistory(pfaId) {
    var rows = (MPX.rows || []).filter(function (x) { return x.pfaId === Number(pfaId); }); if (!rows.length) return;
    var x0 = rows[0];
    $('#drawer-in').innerHTML = '<div class="d-head" data-mphv="' + x0.pfaId + '"><div><h1 id="d-title">' + esc(x0.title || ('#' + x0.pfaId)) + '</h1>' +
      '<p class="sub">سابقه‌ی قیمت دستی — ' + esc(x0.code) + (x0.unit ? ' — واحد: ' + esc(x0.unit) : '') + '</p></div><button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
      '<div class="tbl-wrap"><table><thead><tr><th>کد</th><th>کالا</th><th>واحد</th><th class="n">بهای واحد پایه</th><th>از تاریخ</th><th>وضعیت</th><th>ثبت</th><th>توضیح</th><th></th></tr></thead><tbody>' +
      rows.map(function (x) { return mpRowHtml(x, false); }).join('') + '</tbody></table></div>' +
      '<p class="muted">از چند ردیف فعال، ردیف با آخرین «از تاریخ» که به تاریخ فاکتور رسیده اعمال می‌شود. حذف فقط غیرفعال می‌کند؛ اگر ردیف فعال دیگری نماند، قیمت روز (snapshot) استفاده می‌شود.</p>';
    openDrawerShell();
  }
  async function mpDeactivate(id, name) {
    var ok = await UI.confirm({
      title: 'حذف قیمت دستی', message: 'قیمت دستی «' + name + '» حذف (غیرفعال) شود؟ فاکتورهای صادرشده تغییر نمی‌کنند؛ فاکتورهای بعدی قیمت دستی قبلی یا قیمت روز را می‌گیرند. سابقه می‌ماند.',
      confirmText: 'حذف شود', cancelText: 'انصراف', danger: true, icon: 'trash'
    });
    if (!ok) return;
    var r = await App.post('/api/manual-prices/' + id + '/deactivate');
    if (!r.ok) return toast((r.data && r.data.message) || 'حذف ناموفق بود.', 1);
    toast('قیمت دستی حذف شد');
    await loadManualPrices();
    // کشوی سابقه‌ی همان کالا باز است: تازه شود
    var hv = document.querySelector('#drawer.open #drawer-in [data-mphv]'); if (hv) mpHistory(hv.dataset.mphv);
  }
  async function mpAdd() {
    if (MPX.busy) return;
    if (!MPX.sel) { toast('کالا را از فهرست انتخاب کنید.', 1); return $('#mp-q').focus(); }
    var p = parsePrice($('#mp-price').value);
    if (p == null) { toast('قیمت باید عددی بیشتر از صفر و حداکثر ۱۰۰۰ میلیارد ریال باشد.', 1); return $('#mp-price').focus(); }
    var from = J.jval($('#mp-from'));
    if (!from) { toast('تاریخ اجرا را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید.', 1); return $('#mp-from').focus(); }
    MPX.busy = true; $('#mp-add').disabled = true;
    var saved = await mpSaveItem(MPX.sel, { price: p, from: from, note: $('#mp-note').value.trim() });
    MPX.busy = false; $('#mp-add').disabled = false;
    if (!saved) return;
    $('#mp-price').value = ''; $('#mp-note').value = '';
    loadManualPrices();
  }
  function mpLoadItems() {
    if (MPX.items) return Promise.resolve();
    if (MPX.loading) return MPX.loading;
    $('#mp-q').placeholder = 'در حال دریافت فهرست کالاها…';
    MPX.loading = App.get('/api/manual-prices/items').then(function (r) {
      MPX.loading = null;
      $('#mp-q').placeholder = 'جستجوی نام یا کد کالا';
      if (!r.ok) { toast((r.data && r.data.message) || 'فهرست کالاها دریافت نشد.', 1); return; }
      MPX.items = r.data.items || [];
      if (r.data.erpUnavailable) UI.status($('#mp-status'), 'کالاهای ERP خوانده نشد؛ فهرست فقط کالاهای آخرین قیمت ذخیره‌شده را دارد.');
      if (document.activeElement === $('#mp-q')) mpFilter();
    });
    return MPX.loading;
  }
  function mpOpen(open) {
    $('#mp-list').hidden = !open;
    $('#mp-q').setAttribute('aria-expanded', String(open));
    if (!open) $('#mp-q').removeAttribute('aria-activedescendant');
  }
  function mpFilter() {
    var q = norm($('#mp-q').value);
    var found = (MPX.items || []).filter(function (x) { return !q || norm(x.title).indexOf(q) >= 0 || norm(x.code).indexOf(q) >= 0; });
    MPX.more = found.length > 60;
    MPX.matches = found.slice(0, 60);
    MPX.active = MPX.matches.length ? 0 : -1;
    mpRenderList(); mpOpen(true);
  }
  function mpRenderList() {
    $('#mp-list').innerHTML = MPX.matches.map(function (x, i) {
      return '<li role="option" id="mpo-' + i + '" data-mpo="' + i + '" aria-selected="' + (i === MPX.active) + '">' + (x.kind ? '<span class="tag ' + esc(x.kind) + '">' + (MP_KIND[x.kind] || esc(x.kind)) + '</span>' : '') +
        '<span>' + esc(x.title) + '</span><span class="c">' + esc(x.code || '') + (x.unit ? ' — ' + esc(x.unit) : '') + '</span></li>';
    }).join('') + (MPX.matches.length && MPX.more ? '<li class="none" role="presentation">نتایج بیشتر — جستجو را دقیق‌تر کنید</li>' : '') ||
      '<li class="none">' + (MPX.items ? 'کالایی پیدا نشد' : 'در حال دریافت فهرست کالاها…') + '</li>';
    if (MPX.active >= 0) {
      $('#mp-q').setAttribute('aria-activedescendant', 'mpo-' + MPX.active);
      var el = document.getElementById('mpo-' + MPX.active); if (el) el.scrollIntoView({ block: 'nearest' });
    }
  }
  function mpPick(i) {
    var x = MPX.matches[i]; if (!x) return;
    MPX.sel = x;
    $('#mp-q').value = x.title;
    mpOpen(false);
    var cur0 = (MPX.rows || []).find(function (r) { return r.pfaId === x.pfaId && r.isCurrent; });
    $('#mp-sel').textContent = 'کالا: ' + x.title + (x.code ? ' (' + x.code + ')' : '') + ' — واحد پایه: ' + (x.unit || 'نامشخص') +
      (cur0 ? ' — قیمت دستی جاری: ' + moneyT(cur0.unitPrice) + ' از ' + J.isoToJ(cur0.effectiveFrom) : '') + (x.inSnapshot ? '' : ' — در قیمت‌های ذخیره‌شده نیست');
    $('#mp-price').focus();
  }

  /* ================= history ================= */
  function historyQuery() {
    var f = J.jval($('#h-from')), t = J.jval($('#h-to')), q = $('#h-q').value.trim();
    var p = new URLSearchParams();
    if (f) p.set('from', f); if (t) p.set('to', t); if (q) p.set('q', q);
    var k = $('#h-type').value; if (k && k !== 'all') p.set('kind', k);
    return p.toString();
  }
  async function history() {
    $('#h-status').textContent = 'در حال دریافت…';
    UI.skeleton($('#h-body'), 7, 7);
    var r = await App.get('/api/history?' + historyQuery());
    if (!r.ok) {
      $('#h-status').textContent = '';
      $('#h-body').removeAttribute('aria-busy');
      $('#h-body').innerHTML = UI.emptyRow(7, { icon: 'alert-circle', title: 'دریافت سابقه ناموفق بود', hint: 'دوباره «نمایش» را بزنید.' });
      return toast((r.data && r.data.message) || 'دریافت سابقه ناموفق بود.', 1);
    }
    var rows = r.data.rows || [];
    $('#h-body').removeAttribute('aria-busy');
    $('#h-body').innerHTML = rows.map(function (x) {
      return '<tr class="click" data-item="' + x.itemId + '"><td>' + J.isoToJ(x.date) + (x.source === 'Nightly' ? '<span class="badge">شبانه</span>' : '') + '</td><td>' + esc(x.code) + '</td><td>' + esc(x.title) + rowWarn(x) + '</td>' +
        '<td><span class="tag ' + x.kind + '">' + (kindLabel[x.kind] || x.kind) + '</span></td><td>' + esc(x.unit) + '</td><td class="n c-last">' + moneyU(x.lastPrice) + '</td><td class="n c-avg">' + moneyU(x.avgPrice) + '</td></tr>';
    }).join('') || UI.emptyRow(7, { icon: 'history', title: 'در این بازه قیمتی ذخیره نشده', hint: ME.role !== 'Viewer' ? 'بازه را تغییر دهید یا از «قیمت‌گذاری روز» محاسبه و ذخیره کنید.' : 'بازه‌ی تاریخ یا فیلترها را تغییر دهید.' });
    $('#h-status').textContent = r.data.truncated ? ('فقط ' + fa(rows.length) + ' ردیف از ' + fa(r.data.total) + ' نمایش داده شد؛ برای همه، خروجی اکسل بگیرید یا بازه را کوچک کنید.') : (fa(r.data.total) + ' ردیف');
    var uniq = function (f) { var s = {}; rows.forEach(function (x) { s[f(x)] = 1; }); return Object.keys(s).length; };
    var part = r.data.truncated ? 'از ردیف‌های نمایش‌داده‌شده' : '';
    UI.kpis($('#h-kpis'), [
      { label: 'ردیف‌های قیمت', value: fa(r.data.total), hint: r.data.truncated ? fa(rows.length) + ' ردیف نمایش داده شد' : 'در بازه‌ی انتخابی', icon: 'list-details', accent: true },
      { label: 'روزهای ذخیره‌شده', value: fa(uniq(function (x) { return x.date; })), hint: part, icon: 'calendar' },
      { label: 'محصولات', value: fa(uniq(function (x) { return x.code; })), hint: part, icon: 'package' },
      { label: 'ذخیره‌ی شبانه', value: fa(rows.filter(function (x) { return x.source === 'Nightly'; }).length), hint: 'ردیف' + (part ? ' — ' + part : ''), icon: 'refresh' }
    ]);
    historyChart(rows);
  }

  /* ================= kardex (کاردکس قیمت کالا) ================= */
  var KX = { items: null, loadingItems: null, stockUnavailable: false, matches: [], active: -1, sel: null, kind: null, data: null, seq: 0, method: 'last', dayIdx: null };
  /** فی و میانگین با دو رقم اعشار (برای دنبال کردن دستی میانگین)؛ تومان = ریال ÷ ۱۰. */
  function money2(n) {
    if (n == null || isNaN(n)) return '—';
    var v = PUB.currency === 'تومان' ? n / 10 : n;
    return Number(v).toLocaleString('fa-IR', { maximumFractionDigits: 2 });
  }
  function pct(d) { return d == null ? '—' : '<span class="delta ' + (d > 0 ? 'up' : d < 0 ? 'dn' : '') + '">' + (d > 0 ? '+' : '') + fa2(Math.round(d * 100) / 100) + '٪</span>'; }
  function norm(s) { return String(s || '').replace(/ي/g, 'ی').replace(/ك/g, 'ک').toLowerCase().trim(); }

  async function openKardex() {
    $('#k-cur').textContent = 'مبالغ به ' + (PUB.currency || 'ریال');
    if (!KX.data) renderKardex();
    await loadKardexItems();
  }
  function loadKardexItems() {
    // فهرست ناقص (موجودی انبار مبنا خوانده نشد) کش نمی‌شود: باز کردن بعدی دوباره امتحان می‌کند
    if (KX.items && !KX.stockUnavailable) return Promise.resolve();
    if (KX.loadingItems) return KX.loadingItems;
    $('#k-q').placeholder = 'در حال دریافت فهرست کالاها…';
    KX.loadingItems = App.get('/api/kardex/items').then(function (r) {
      KX.loadingItems = null;
      $('#k-q').placeholder = 'جستجوی نام یا کد کالا';
      if (!r.ok) { toast((r.data && r.data.message) || 'فهرست کالاها دریافت نشد.', 1); return; }
      KX.items = r.data.items || [];
      KX.stockUnavailable = !!r.data.stockUnavailable;
      if (KX.stockUnavailable) UI.status($('#k-status'), 'موجودی انبار مبنا از ERP خوانده نشد؛ فهرست فقط کالاهای آخرین قیمت ذخیره‌شده را دارد.');
      if (document.activeElement === $('#k-q')) kpFilter();
    });
    return KX.loadingItems;
  }
  function kpOpen(open) {
    $('#k-list').hidden = !open;
    $('#k-q').setAttribute('aria-expanded', String(open));
    if (!open) $('#k-q').removeAttribute('aria-activedescendant');
  }
  function kpFilter() {
    var q = norm($('#k-q').value);
    var all = KX.items || [];
    var found = all.filter(function (x) { return !q || norm(x.title).indexOf(q) >= 0 || norm(x.code).indexOf(q) >= 0; });
    KX.more = found.length > 60;
    KX.matches = found.slice(0, 60);
    KX.active = KX.matches.length ? 0 : -1;
    kpRender();
    kpOpen(true);
  }
  function kpRender() {
    $('#k-list').innerHTML = KX.matches.map(function (x, i) {
      return '<li role="option" id="kp-' + i + '" data-kp="' + i + '" aria-selected="' + (i === KX.active) + '"><span class="tag ' + esc(x.kind) + '">' + (kindLabel[x.kind] || esc(x.kind)) + '</span>' +
        '<span>' + esc(x.title) + '</span><span class="c">' + esc(x.code || '') + '</span></li>';
    }).join('') + (KX.matches.length && KX.more ? '<li class="none" role="presentation">نتایج بیشتر — جستجو را دقیق‌تر کنید</li>' : '') ||
      '<li class="none">' + (KX.items ? 'کالایی پیدا نشد' : 'در حال دریافت فهرست کالاها…') + '</li>';
    if (KX.active >= 0) {
      $('#k-q').setAttribute('aria-activedescendant', 'kp-' + KX.active);
      var el = document.getElementById('kp-' + KX.active); if (el) el.scrollIntoView({ block: 'nearest' });
    }
  }
  /** کالای BOM‌دار (نیمه‌ساخته/نهایی): نمای سوم «روزهای ذخیره‌شده (BOM)» کنار ریز اسناد و خلاصه‌ی روزانه؛ برای ماده اولیه حذف می‌شود. */
  function kardexViews(isBom) {
    var sel = $('#k-view'), opt = sel.querySelector('option[value="saved"]');
    if (isBom && !opt) {
      opt = document.createElement('option'); opt.value = 'saved'; opt.textContent = 'روزهای ذخیره‌شده (BOM)';
      sel.appendChild(opt);
    } else if (!isBom && opt) {
      if (sel.value === 'saved') sel.value = 'details';
      opt.remove();
    } else return;
    // چیپ‌ها با رویداد change دوباره ساخته می‌شوند؛ هندلر نما در این حالت کاری نمی‌کند
    KX.syncing = true; sel.dispatchEvent(new Event('change')); KX.syncing = false;
  }
  function kardexSetView(v) {
    $('#k-view').value = v;
    KX.syncing = true; $('#k-view').dispatchEvent(new Event('change')); KX.syncing = false;
  }
  function kpPick(i) {
    var x = KX.matches[i]; if (!x) return;
    KX.sel = x;
    $('#k-q').value = x.title + (x.code ? ' — ' + x.code : '');
    kpOpen(false);
    loadKardex();
  }
  function kardexQuery() {
    var p = new URLSearchParams();
    var f = J.jval($('#k-from')), t = J.jval($('#k-to'));
    if (f) p.set('from', f); if (t) p.set('to', t);
    return p;
  }
  async function loadKardex() {
    if (!KX.sel) { $('#k-q').focus(); return toast('ابتدا کالا را جستجو و انتخاب کنید.', 1); }
    var f = J.jval($('#k-from')), t = J.jval($('#k-to'));
    if (!f || !t) return toast('بازه‌ی تاریخ را به شکل ۱۴۰۵/۰۷/۱۱ وارد کنید', 1);
    if (f > t) return toast('«از تاریخ» نباید بعد از «تا تاریخ» باشد.', 1);
    var seq = ++KX.seq;
    // کالای BOM‌دار: ریز اسناد/خلاصه‌ی روزانه از گردش خودش در انبار مبنا (مثل ماده اولیه)؛ نمای «روزهای ذخیره‌شده» = قیمت‌ها و درخت BOM
    kardexViews(KX.sel.kind !== 'raw');
    KX.kind = KX.sel.kind !== 'raw' && $('#k-view').value === 'saved' ? 'bom' : 'raw';
    KX.data = null; KX.loading = true; KX.failed = false;
    KX.dayIdx = null; closeDrawer();
    $('#k-xls').disabled = true; $('#k-go').disabled = true;
    $('#k-warn').hidden = true;
    UI.status($('#k-status'), KX.kind === 'raw' ? 'در حال خواندن گردش انبار مبنا از ERP و محاسبه‌ی میانگین…' : 'در حال دریافت قیمت‌های ذخیره‌شده…');
    kardexHead(); UI.skeleton($('#k-body'), KX.kind === 'raw' ? 13 : 7, 8);
    var r = await App.get('/api/kardex/' + KX.kind + '/' + KX.sel.pfaId + '?' + kardexQuery().toString());
    if (seq !== KX.seq) return;
    KX.loading = false;
    $('#k-go').disabled = false;
    $('#k-body').removeAttribute('aria-busy');
    if (!r.ok) {
      KX.failed = true;
      var m = (r.data && r.data.message) || 'دریافت کاردکس ناموفق بود.';
      UI.status($('#k-status'), m, 'err');
      $('#k-body').innerHTML = UI.emptyRow(KX.kind === 'raw' ? 13 : 7, { icon: 'alert-circle', title: 'کاردکس دریافت نشد', hint: m });
      kardexKpisEmpty();
      return toast(m, 1);
    }
    if (KX.kind === 'raw' && r.data.mode !== 'erp' && r.data.kind && r.data.kind !== 'raw') {
      // نیمه‌ساخته/نهایی (شاید فهرست بدون قیمت ذخیره‌شده آن را ماده اولیه نشان داده بود): نمای سوم BOM اضافه می‌شود
      var wasRaw = KX.sel.kind === 'raw';
      KX.sel.kind = r.data.kind;
      kardexViews(true);
      if (!r.data.ownWalk) {
        // گردش خودش را در انبار مبنا ندارد: قیمتش از BOM روز مبناست؛ قیمت‌های ذخیره‌شده و درخت BOM
        kardexSetView('saved');
        toast('این کالا ' + (kindLabel[r.data.kind] || r.data.kind) + ' است و در انبار مبنا گردش خودش را ندارد؛ قیمت‌های ذخیره‌شده و درخت BOM نمایش داده می‌شود.');
        return loadKardex();
      }
      if (wasRaw) toast('این کالا ' + (kindLabel[r.data.kind] || r.data.kind) + ' است؛ میانگینش از گردش خودش در انبار مبنا ساخته می‌شود.');
    }
    KX.data = r.data;
    $('#k-xls').disabled = false;
    var d = KX.data;
    var msgs = [];
    if (d.notice) msgs.push(d.notice);
    UI.status($('#k-status'), (d.code || KX.sel.code ? (d.code || KX.sel.code) + ' — ' : '') + (d.title || KX.sel.title) + ' — ' + J.isoToJ(d.from) + ' تا ' + J.isoToJ(d.to) +
      (d.facilityTitle && d.mode !== 'erp' && KX.kind === 'raw' ? ' — انبار مبنا: ' + d.facilityTitle : ''));
    (d.warnings || []).forEach(function (w) { if (msgs.indexOf(w) < 0) msgs.push(w); });
    $('#k-warn').innerHTML = msgs.map(function (w) { return '<li>' + esc(w) + '</li>'; }).join('');
    $('#k-warn').hidden = !msgs.length;
    renderKardex();
  }
  function kardexIsSaved() { return KX.kind === 'bom' || (KX.data && KX.data.mode === 'erp'); }
  function kardexHead() {
    var saved = kardexIsSaved(), daily = $('#k-view').value === 'daily';
    var cols = saved
      ? ['تاریخ', 'منبع', 'آخرین قیمت خرید', '٪ تغییر', 'میانگین متحرک', '٪ تغییر', '']
      : daily
        ? ['تاریخ', 'مانده اول روز', 'ارزش اول روز', 'ورود', 'ارزش ورود', 'خروج', 'ارزش خروج', 'مانده پایان روز', 'ارزش پایان روز', 'میانگین پایان روز', 'آخرین قیمت خرید', 'گردش', 'هشدار']
        : ['تاریخ', 'شرح', 'شماره سند ERP', 'ورود', 'خروج', 'فی', 'منبع فی', 'ارزش ورود', 'ارزش خروج', 'مانده', 'ارزش مانده', 'میانگین متحرک', 'هشدار'];
    var num = saved ? [2, 3, 4, 5] : daily ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11] : [3, 4, 5, 7, 8, 9, 10, 11];
    $('#k-head').innerHTML = '<tr>' + cols.map(function (c, i) {
      var cls = (num.indexOf(i) >= 0 ? 'n' : '') + (saved && i === 2 ? ' c-last' : '') + (saved && i === 4 ? ' c-avg' : '') + (!saved && ((daily && i === 9) || (!daily && i === 11)) ? ' c-avg' : '');
      return '<th' + (cls.trim() ? ' class="' + cls.trim() + '"' : '') + '>' + c + '</th>';
    }).join('') + '</tr>';
    // کالای BOM‌دار همیشه بین سه نما جابه‌جا می‌شود؛ ماده اولیه در حالت ERP فقط قیمت‌های ذخیره‌شده دارد
    $('#k-viewbox').hidden = saved && !(KX.sel && KX.sel.kind !== 'raw');
  }
  function warnCell(list) {
    list = list || [];
    if (!list.length) return '';
    return '<div class="warn" title="' + esc(list.join('\n')) + '">' + esc(list[0]) + (list.length > 1 ? ' (+' + fa(list.length - 1) + ')' : '') + '</div>';
  }
  function kardexKpisEmpty() {
    UI.kpis($('#k-kpis'), [
      { label: 'مانده پایان بازه', value: '—', icon: 'package', accent: true },
      { label: 'میانگین متحرک پایان بازه', value: '—', icon: 'chart-line' },
      { label: 'آخرین قیمت خرید', value: '—', icon: 'receipt' },
      { label: 'تعداد گردش در بازه', value: '—', icon: 'list-details' }
    ]);
  }
  function renderKardex() {
    kardexChart();
    var d = KX.data;
    if (!d && KX.sel && (KX.loading || KX.failed)) {
      // در حال دریافت یا خطا: اسکلت/پیام خطا می‌ماند، فقط سرستون‌ها با نمای انتخابی عوض می‌شوند
      kardexHead();
      if (KX.loading) UI.skeleton($('#k-body'), KX.kind === 'raw' ? 13 : 7, 8);
      return;
    }
    if (!KX.sel || !d) {
      kardexHead();
      $('#k-body').innerHTML = UI.emptyRow(13, { icon: 'list-search', title: 'کالایی انتخاب نشده', hint: 'نام یا کد کالا را جستجو و انتخاب کنید؛ بازه‌ی پیش‌فرض ماه جاری است.' });
      kardexKpisEmpty();
      $('#k-hint').textContent = '';
      return;
    }
    kardexHead();
    KX.view = kardexIsSaved() ? 'details' : $('#k-view').value; // نمای واقعاً نمایش‌داده‌شده (برای اکسل)
    if (kardexIsSaved()) return renderKardexSaved();
    var daily = $('#k-view').value === 'daily', unit = d.unit || '';
    UI.kpis($('#k-kpis'), [
      { label: 'مانده پایان بازه', value: d.closingQty == null ? '—' : fa2(d.closingQty), unit: unit, hint: 'تا ' + J.isoToJ(d.to), icon: 'package', accent: true },
      { label: 'میانگین متحرک پایان بازه', value: money2(d.closingAvg), unit: cur(), hint: 'همان میانگین قیمت‌گذاری روز در ' + J.isoToJ(d.to), icon: 'chart-line' },
      { label: 'آخرین قیمت خرید', value: money2(d.lastPrice), unit: cur(), hint: (d.ownWalk ? 'BOM × آخرین قیمت خرید اجزا تا ' : 'آخرین فاکتور تأییدشده تا ') + J.isoToJ(d.to), icon: 'receipt' },
      { label: 'تعداد گردش در بازه', value: fa(d.movements || 0), hint: d.opening && d.opening.movements ? fa(d.opening.movements) + ' گردش قبلی در مانده‌ی ابتدای بازه' : '', icon: 'list-details' }
    ]);
    if (d.emptyReason) {
      $('#k-body').innerHTML = UI.emptyRow(13, { icon: 'inbox', title: 'گردشی برای نمایش نیست', hint: d.emptyReason });
      $('#k-hint').textContent = '';
      return;
    }
    var o = d.opening, h = '';
    if (daily) {
      if (o) h += '<tr class="open-row"><td>' + J.isoToJ(o.date) + ' — مانده ابتدای بازه</td><td class="n"></td><td class="n"></td><td class="n"></td><td class="n"></td><td class="n"></td><td class="n"></td>' +
        '<td class="n">' + fa2(o.qty) + '</td><td class="n">' + moneyU(o.value) + '</td><td class="n c-avg">' + money2U(o.avg) + '</td><td class="n"></td><td class="n"></td><td></td></tr>';
      h += (d.daily || []).map(function (x) {
        return '<tr' + ((x.warnings || []).length ? ' class="flag"' : '') + '><td>' + J.isoToJ(x.date) + '</td><td class="n">' + fa2(x.openingQty) + '</td><td class="n">' + moneyU(x.openingValue) + '</td>' +
          '<td class="n">' + fa2(x.inQty) + '</td><td class="n">' + moneyU(x.inValue) + '</td><td class="n">' + fa2(x.outQty) + '</td><td class="n">' + moneyU(x.outValue) + '</td>' +
          '<td class="n">' + fa2(x.closingQty) + '</td><td class="n">' + moneyU(x.closingValue) + '</td><td class="n c-avg">' + money2U(x.avg) + '</td><td class="n">' + money2U(x.lastPrice) + '</td>' +
          '<td class="n">' + fa(x.movements) + '</td><td>' + warnCell(x.warnings) + '</td></tr>';
      }).join('');
      if (!(d.daily || []).length) h += UI.emptyRow(13, { icon: 'calendar', title: 'در این بازه گردشی نیست', hint: 'مانده‌ی ابتدای بازه همان مانده‌ی پایان بازه است.' });
      $('#k-hint').textContent = 'یک ردیف برای هر روزِ دارای گردش؛ مانده‌ی پایان هر روز همان مانده‌ی اول روز گردش بعدی است. مقدارها به ' + (unit || 'واحد پایه‌ی کالا') + '.';
    } else {
      if (o) h += '<tr class="open-row"><td>' + J.isoToJ(o.date) + '</td><td>مانده ابتدای بازه</td><td></td><td class="n"></td><td class="n"></td><td class="n"></td><td></td><td class="n"></td><td class="n"></td>' +
        '<td class="n">' + fa2(o.qty) + '</td><td class="n">' + moneyU(o.value) + '</td><td class="n c-avg">' + money2U(o.avg) + '</td><td></td></tr>';
      h += (d.rows || []).map(function (x) {
        return '<tr' + ((x.warnings || []).length ? ' class="flag"' : '') + '><td>' + J.isoToJ(x.date) + '</td><td>' + esc(x.purpose) + '</td><td dir="ltr" style="text-align:right">' + esc(x.referenceNo || '') + '</td>' +
          '<td class="n">' + (x.inQty ? fa2(x.inQty) : '') + '</td><td class="n">' + (x.outQty ? fa2(x.outQty) : '') + '</td>' +
          '<td class="n">' + money2U(x.unitCost) + '</td><td class="src">' + esc(x.costSourceLabel) + '</td>' +
          '<td class="n">' + (x.valueIn ? moneyU(x.valueIn) : '') + '</td><td class="n">' + (x.valueOut ? moneyU(x.valueOut) : '') + '</td>' +
          '<td class="n">' + fa2(x.qty) + '</td><td class="n">' + moneyU(x.value) + '</td><td class="n c-avg">' + money2U(x.avg) + '</td><td>' + warnCell(x.warnings) + '</td></tr>';
      }).join('');
      if (!(d.rows || []).length) h += UI.emptyRow(13, { icon: 'calendar', title: 'در این بازه گردشی نیست', hint: 'مانده‌ی ابتدای بازه همان مانده‌ی پایان بازه است.' });
      $('#k-hint').textContent = 'هر ردیف یک گردش انبار مبنا، به ترتیب پیمایش محاسبه‌ی قیمت؛ مقدارها به ' + (unit || 'واحد پایه‌ی کالا') +
        '. میانگین هر ردیف = ارزش مانده ÷ مانده؛ میانگین آخرین ردیف همان میانگین متحرک قیمت‌گذاری روز در «تا تاریخ» است.' +
        (d.ownWalk ? ' ورود تولید/انتقال با «بهای BOM روز» = BOM روز مبنا × میانگین اجزا در پایان همان روز.' : '');
    }
    $('#k-body').innerHTML = h;
  }
  function renderKardexSaved() {
    var d = KX.data, days = (KX.kind === 'bom' ? d.days : d.saved) || [];
    var first = days[0], last = days[days.length - 1];
    var span = function (k) { return first && last && first[k] > 0 && last[k] != null ? (last[k] - first[k]) / first[k] * 100 : null; };
    UI.kpis($('#k-kpis'), [
      { label: 'آخرین قیمت خرید (آخرین روز)', value: '—', amount: last ? inCur(last.lastPrice) : null, unit: cur(), hint: last ? J.isoToJ(last.date) : '', icon: 'receipt', accent: true },
      { label: 'میانگین متحرک (آخرین روز)', value: '—', amount: last ? inCur(last.avgPrice) : null, unit: cur(), hint: last ? J.isoToJ(last.date) : '', icon: 'chart-line' },
      { label: 'روزهای ذخیره‌شده', value: fa(days.length), hint: 'در بازه‌ی انتخابی', icon: 'calendar' },
      { label: 'تغییر در بازه', value: span('lastPrice') == null ? '—' : (span('lastPrice') > 0 ? '+' : '') + fa2(Math.round(span('lastPrice') * 10) / 10) + '٪', hint: 'آخرین قیمت خرید، اولین تا آخرین روز', icon: 'trending-up' }
    ]);
    if (!days.length) {
      $('#k-body').innerHTML = UI.emptyRow(7, { icon: 'history', title: 'قیمت ذخیره‌شده‌ای نیست', hint: d.emptyReason || 'بازه را تغییر دهید.' });
      $('#k-hint').textContent = '';
      return;
    }
    var bom = KX.kind === 'bom';
    $('#k-body').innerHTML = days.map(function (x, i) {
      return '<tr' + (bom ? ' class="click" data-kday="' + i + '"' : '') + '><td>' + J.isoToJ(x.date) + '</td><td>' + (x.source === 'Nightly' ? '<span class="badge">شبانه</span>' : 'دستی') + rowWarn(x) + '</td>' +
        '<td class="n c-last">' + moneyU(x.lastPrice) + '</td><td class="n">' + pct(x.changeLast) + '</td>' +
        '<td class="n c-avg">' + moneyU(x.avgPrice) + '</td><td class="n">' + pct(x.changeAvg) + '</td>' +
        '<td>' + (bom ? '<button class="btn ghost sm" type="button"><i class="ti ti-binary-tree" aria-hidden="true"></i>درخت BOM</button>' : '') + '</td></tr>';
    }).join('');
    $('#k-hint').textContent = bom
      ? 'فقط روزهایی که قیمت ذخیره شده‌اند. ٪ تغییر نسبت به روز ذخیره‌شده‌ی قبلی است. برای دیدن اجزا و سهم هر جزء، روی روز بزنید.'
      : 'قیمت‌های ذخیره‌شده‌ی روزانه‌ی این ماده‌ی اولیه؛ ٪ تغییر نسبت به روز ذخیره‌شده‌ی قبلی است.';
  }
  /** ownAnc = عنوان نزدیک‌ترین نیای گردش‌دار (روش میانگین: برچسب به‌جای «—»)؛ null = ندارد */
  function kardexTreeHtml(lines, m, ownAnc) {
    return (lines || []).map(function (l) {
      var k = l.kind === 'semi' ? 'semi' : l.kind === 'cycle' ? 'cycle' : 'raw';
      var w = l.warnings || [];
      var unitP = m === 'last' ? l.unitLast : l.unitAvg, line = m === 'last' ? l.lineLast : l.lineAvg, share = m === 'last' ? l.shareLast : l.shareAvg;
      var ow = m !== 'last' && ownAnc && noAmt(unitP) && noAmt(line);
      var h = '<div class="node"><div class="t"><span class="tag ' + k + '">' + kindLabel[k] + '</span>' + esc(l.title) +
        (w.length ? '<span class="warn" title="' + esc(w.join('، ')) + '">⚠</span>' : '') + '</div>' +
        '<div class="v">' + fa2(l.qty) + ' ' + esc(l.unitTitle || '') + '</div><div class="v">' + (ow ? '' : money2U(unitP)) + '</div>' +
        '<div class="v ' + (m === 'last' ? 'c-last' : 'c-avg') + '">' + (ow ? ownWalkLabel(ownAnc) : money2U(line)) + '</div><div class="v share">' + (share == null ? (ow ? '' : '—') : fa2(Math.round(share * 10) / 10) + '٪') + '</div></div>';
      if (l.children && l.children.length) h += '<div class="kid">' + kardexTreeHtml(l.children, m, isOwnWalk(l) ? l.title : ownAnc) + '</div>';
      return h;
    }).join('');
  }
  function openKardexDay(i) {
    var d = KX.data, x = d && d.days && d.days[i];
    if (!x) return;
    KX.dayIdx = i;
    var m = KX.method, t = x.tree;
    var saved = m === 'last' ? x.lastPrice : x.avgPrice, total = t ? (m === 'last' ? t.totalLast : t.totalAvg) : null;
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title">' + esc(d.title || (KX.sel && KX.sel.title)) + '</h1>' +
      '<p class="sub">' + esc(d.code) + ' — ' + (kindLabel[d.kind] || esc(d.kind)) + ' — به ازای هر ' + esc(d.unit || 'واحد') + ' — ' + J.isoToJ(x.date) + ' — ' + (x.source === 'Nightly' ? 'ذخیره‌ی شبانه' : 'ذخیره‌ی دستی') + '</p></div>' +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
      '<div class="chipset" role="group" aria-label="روش قیمت" style="margin-bottom:12px">' +
      '<button type="button" data-kmeth="last" aria-pressed="' + (m === 'last') + '">آخرین قیمت خرید</button><button type="button" data-kmeth="avg" aria-pressed="' + (m === 'avg') + '">میانگین متحرک</button></div>' +
      '<div style="overflow-x:auto"><div class="tree k5"><div class="node head"><div>جزء</div><div class="v">مقدار مصرف</div><div class="v">فی واحد</div><div class="v">مبلغ</div><div class="v">سهم</div></div>' +
      (t ? kardexTreeHtml(t.lines, m, t.avgFromOwnWalk || isOwnWalk(null, x.warnings) ? (d.title || (KX.sel && KX.sel.title) || '') : null) : '<p class="muted">درخت هزینه‌ی این روز در دسترس نیست.</p>') +
      (t ? '<div class="node"><div>جمع اجزا</div><div></div><div></div><div class="v">' + money2U(total) + '</div><div class="v share">' + (total ? fa(100) + '٪' : '—') + '</div></div>' : '') +
      '<div class="node tot"><div>بهای تمام‌شده‌ی ذخیره‌شده</div><div></div><div></div><div class="v ' + (m === 'last' ? 'c-last' : 'c-avg') + '">' + moneyU(saved) + '</div><div></div></div></div></div>' +
      ((x.warnings || []).length ? '<ul class="warns">' + x.warnings.map(function (w) { return '<li>' + esc(w) + '</li>'; }).join('') + '</ul>' : '') +
      (t && (m === 'last' ? t.gapLast : t.gapAvg) != null ? '<p class="warn">اختلاف بهای ذخیره‌شده با جمع اجزا: ' + money2(m === 'last' ? t.gapLast : t.gapAvg) + ' ' + esc(cur()) + ' (گرد کردن ریال یا اجزای بدون قیمت).</p>' : '') +
      '<p class="muted">سهم هر جزء (و هر زیرشاخه) از کل بهای تمام‌شده است. مقدار و مبلغ زیرشاخه‌ها به ازای یک واحد از همان نیمه‌ساخته‌اند.' +
      (t && t.unitFactor && Math.abs(t.unitFactor - 1) > 1e-6 ? ' اجزای سطح اول بر ضریب واحد ' + fa2(t.unitFactor) + ' تقسیم شده‌اند تا به ازای هر ' + esc(d.unit || 'واحد') + ' باشند.' : '') +
      ' بهای ذخیره‌شده به ریال گرد شده است. مبالغ به ' + esc(PUB.currency || 'ریال') + '.</p>';
    openDrawerShell();
  }

  /* ================= settings ================= */
  var SET = null, ERP_LISTS = null;
  function log(m) { var l = $('#log'); l.textContent = (new Date().toLocaleTimeString('en-GB') + '  ' + m + '\n' + l.textContent).slice(0, 8000); }
  function fillLists() {
    var ps = $('#s-period');
    var periods = ERP_LISTS ? ERP_LISTS.periods : [];
    var popts = '<option value="">خودکار: دوره‌ای که تاریخ مبنا در آن است</option>' + periods.map(function (p) {
      return '<option value="' + p.id + '">' + esc(p.title) + (p.startDay && p.endDay ? ' (' + J.isoToJ(p.startDay) + ' تا ' + J.isoToJ(p.endDay) + ')' : '') + '</option>';
    }).join('');
    if (SET.periodId && !periods.some(function (p) { return p.id === SET.periodId; })) popts += '<option value="' + SET.periodId + '">دوره #' + SET.periodId + '</option>';
    ps.innerHTML = popts; ps.value = SET.periodId ? String(SET.periodId) : '';

    var fs = $('#s-fac');
    var facs = ERP_LISTS ? ERP_LISTS.facilities : [];
    var fopts = '<option value="">— انتخاب —</option>' + facs.map(function (f) { return '<option value="' + f.id + '">' + esc(f.title) + '</option>'; }).join('');
    if (SET.referenceFacilityId && !facs.some(function (f) { return f.id === SET.referenceFacilityId; }))
      fopts += '<option value="' + SET.referenceFacilityId + '">' + esc(SET.referenceFacilityTitle || ('#' + SET.referenceFacilityId)) + '</option>';
    fs.innerHTML = fopts; fs.value = SET.referenceFacilityId ? String(SET.referenceFacilityId) : '';

    // «انبار غذای پرسنلی»: ۰ = خاموش؛ پیش‌فرض ۴۵
    var ms = $('#s-meal'), mid = SET.staffMealFacilityId || 0;
    var mopts = '<option value="0">— خاموش —</option>' + facs.map(function (f) { return '<option value="' + f.id + '">' + esc(f.title) + '</option>'; }).join('');
    if (mid && !facs.some(function (f) { return f.id === mid; }))
      mopts += '<option value="' + mid + '">' + esc(SET.staffMealFacilityTitle || ('انبار #' + mid)) + '</option>';
    ms.innerHTML = mopts; ms.value = String(mid);
    // «هدف حواله‌ی ملزومات مصرفی» ثابت در کد است (۱۰)؛ در تنظیمات انتخاب نمی‌شود
    esfFillFacilities();
  }
  function renderCostComponents() {
    $('#s-cc').innerHTML = (SET.costComponents || []).map(function (c) {
      return '<div class="cc"><label class="chk"><input type="checkbox" disabled ' + (c.enabled ? 'checked' : '') + '> ' + esc(c.title) + '</label>' +
        '<input disabled value="' + fa2(c.value) + '" aria-label="' + esc(c.title) + '"><span class="disabled-tag">غیرفعال</span></div>';
    }).join('');
  }
  async function loadSettings() {
    var r = await App.get('/api/settings');
    if (!r.ok) return toast((r.data && r.data.message) || 'دریافت تنظیمات ناموفق بود.', 1);
    SET = r.data;
    // آدرس ERP فقط‌نوشتنی است (مثل رمز): سرور آن را نمی‌فرستد؛ خالی = همان آدرس ذخیره‌شده
    $('#s-base').value = ''; baseNote(); $('#s-user').value = SET.erpUsername || ''; $('#s-pass').value = '';
    $('#s-ver').value = SET.erpApiVersion || 'v1.0';
    $('#s-proxy').checked = !!SET.erpUseSystemProxy;
    $('#s-passnote').textContent = SET.hasErpPassword ? 'رمز ERP ذخیره شده است؛ برای تغییر، رمز جدید را وارد کنید.' : 'رمز ERP هنوز ذخیره نشده.';
    $('#s-traw').value = SET.typeRaw; $('#s-tsemi').value = SET.typeSemi; $('#s-tfin').value = SET.typeFinal;
    $('#s-multi').value = SET.multiVariantRule; $('#s-co').value = SET.companyName; $('#s-cur').value = SET.currency;
    $('#s-source').value = SET.priceSource || 'app';
    $('#s-night-on').checked = !!SET.nightlyEnabled; $('#s-night').value = SET.nightlyTime || '06:00';
    $('#s-tr-auto').checked = !!SET.transferAutoIssue; $('#s-tr-method').value = SET.transferInvoiceMethod || 'avg';
    J.setJ($('#s-tr-from'), SET.transferAutoIssueFrom || '');
    $('#s-markup').value = SET.defaultMarkupPct != null ? SET.defaultMarkupPct : 0;
    $('#s-es-late').value = SET.erpStatusLateTransferDays != null ? SET.erpStatusLateTransferDays : 2;
    fillLists(); renderCostComponents(); zcSet(SET.zeroCostCodes); bxSet(SET.bomExcludedCodes); esfSet(SET); loadBranchesAdmin(); settingsKpis(); loadSepidz(); loadAssistantSettings();
  }
  /* «کالاهای حذف‌شده از BOM» (BomExcludedCodes): همان قالب، جداکننده و سقف «کالاهای بی‌هزینه»؛ عنوان از همان api/settings/zero-cost-items?codes= */
  var BX = { loaded: false, codes: [], items: {}, seq: 0 };
  function bxSet(codes) {
    BX.loaded = true; BX.codes = (codes || []).slice(); BX.items = {}; BX.seq++;
    bxRender(); bxResolve();
  }
  function bxRender() {
    var box = $('#s-bx-list');
    if (!box) return;
    if (!BX.codes.length) { box.innerHTML = '<p class="muted" style="margin:0">هیچ کالایی حذف نمی‌شود.</p>'; return; }
    box.innerHTML = BX.codes.map(function (c, i) {
      var it = BX.items[c];
      var title = !it ? '<span class="muted">…</span>'
        : it.unresolved ? '<span class="zc-miss">عنوان دریافت نشد</span>'
        : it.found ? esc(it.title) : '<span class="muted">(در اسنپ‌شات نیست)</span>';
      return '<span class="zc-chip"><b dir="ltr">' + esc(c) + '</b> ' + title +
        '<button type="button" class="zc-x" data-bx-del="' + i + '" aria-label="حذف ' + esc(c) + '" title="حذف"><i class="ti ti-x" aria-hidden="true"></i></button></span>';
    }).join('');
  }
  async function bxResolve() {
    var need = BX.codes.filter(function (c) { return !BX.items[c]; });
    if (!need.length) return bxRender();
    var seq = BX.seq;
    var r = await App.get('/api/settings/zero-cost-items?codes=' + encodeURIComponent(need.join(',')));
    if (seq !== BX.seq) return;
    if (r.ok) (r.data || []).forEach(function (x) { BX.items[x.code] = x; });
    need.forEach(function (c) { if (!BX.items[c]) BX.items[c] = { code: c, title: '', found: false, unresolved: !r.ok }; });
    bxRender();
  }
  function bxAdd() {
    var inp = $('#s-bx-code');
    var tooLong = false, full = false;
    var added = zcSplit(inp.value).filter(function (c) {
      if (c.length > ZC_MAX_LEN) { tooLong = true; return false; }
      if (BX.codes.indexOf(c) >= 0) return false;
      if (BX.codes.length >= ZC_MAX) { full = true; return false; }
      BX.codes.push(c); return true;
    });
    if (full) toast('حداکثر ' + fa(ZC_MAX) + ' کالای حذف‌شده از BOM مجاز است' + (added.length ? '؛ فقط ' + fa(added.length) + ' کد اضافه شد.' : '.'), 1);
    else if (tooLong) toast('کد کالا حداکثر ' + fa(ZC_MAX_LEN) + ' نویسه است.', 1);
    if (!added.length) { if (!full && !tooLong && inp.value.trim()) toast('این کد قبلاً در فهرست است.', 1); return; }
    inp.value = ''; bxRender(); bxResolve();
    if (!full && !tooLong) toast('برای اعمال، «ذخیره تنظیمات» را بزنید.');
  }
  /* «کالاهای بی‌هزینه»: فهرست کدها (با «ذخیره تنظیمات» ثبت می‌شود) و عنوان از آخرین snapshot (api/settings/zero-cost-items) */
  var ZC = { loaded: false, codes: [], items: {}, seq: 0 };
  var ZC_MAX = 200, ZC_MAX_LEN = 50;
  /* همان جداکننده‌ها و یکسان‌سازی سرور (ZeroCostCodeList): , ، ; ؛ خط جدید، tab، فاصله، nbsp، نیم‌فاصله؛ ارقام لاتین؛ حروف بزرگ */
  var ZC_SEP = /[,،;؛\n\r\t  ‌]+/;
  function zcSplit(s) {
    return J.toEn(String(s == null ? '' : s)).split(ZC_SEP).map(function (c) { return c.trim().toUpperCase(); }).filter(Boolean);
  }
  function zcSet(codes) {
    // بعد از بارگذاری/ذخیره: عنوان‌های قبلی کنار گذاشته می‌شوند و پاسخ‌های در راهِ قبلی نادیده گرفته می‌شوند
    ZC.loaded = true; ZC.codes = (codes || []).slice(); ZC.items = {}; ZC.seq++;
    zcRender(); zcResolve();
  }
  function zcRender() {
    var box = $('#s-zc-list');
    if (!ZC.codes.length) { box.innerHTML = '<p class="muted" style="margin:0">هیچ کالایی تعریف نشده.</p>'; return; }
    box.innerHTML = ZC.codes.map(function (c, i) {
      var it = ZC.items[c];
      var title = !it ? '<span class="muted">…</span>'
        : it.unresolved ? '<span class="zc-miss">عنوان دریافت نشد</span>'
        : it.found ? esc(it.title) + (it.hasBom ? ' <span class="zc-bom" title="فقط کالای بدون BOM صفر می‌شود؛ این کالا BOM دارد">بی‌اثر (BOM‌دار)</span>' : '')
        : '<span class="muted">(در اسنپ‌شات نیست)</span>';
      return '<span class="zc-chip"><b dir="ltr">' + esc(c) + '</b> ' + title +
        '<button type="button" class="zc-x" data-zc-del="' + i + '" aria-label="حذف ' + esc(c) + '" title="حذف"><i class="ti ti-x" aria-hidden="true"></i></button></span>';
    }).join('');
  }
  async function zcResolve() {
    var need = ZC.codes.filter(function (c) { return !ZC.items[c]; });
    if (!need.length) return zcRender();
    var seq = ZC.seq;
    var r = await App.get('/api/settings/zero-cost-items?codes=' + encodeURIComponent(need.join(',')));
    if (seq !== ZC.seq) return; // پاسخ کهنه (فهرست بعد از درخواست دوباره بارگذاری شد)
    if (r.ok) (r.data || []).forEach(function (x) { ZC.items[x.code] = x; });
    // خطای درخواست، یا کدی که سرور به شکل دیگری یکسان‌سازی کرد: «…» بی‌پایان نماند
    need.forEach(function (c) { if (!ZC.items[c]) ZC.items[c] = { code: c, title: '', found: false, unresolved: !r.ok }; });
    zcRender();
  }
  function zcAdd() {
    var inp = $('#s-zc-code');
    var tooLong = false, full = false;
    var added = zcSplit(inp.value).filter(function (c) {
      if (c.length > ZC_MAX_LEN) { tooLong = true; return false; }
      if (ZC.codes.indexOf(c) >= 0) return false;
      if (ZC.codes.length >= ZC_MAX) { full = true; return false; }
      ZC.codes.push(c); return true;
    });
    if (full) toast('حداکثر ' + fa(ZC_MAX) + ' کالای بی‌هزینه مجاز است' + (added.length ? '؛ فقط ' + fa(added.length) + ' کد اضافه شد.' : '.'), 1);
    else if (tooLong) toast('کد کالا حداکثر ' + fa(ZC_MAX_LEN) + ' نویسه است.', 1);
    if (!added.length) { if (!full && !tooLong && inp.value.trim()) toast('این کد قبلاً در فهرست است.', 1); return; }
    inp.value = ''; zcRender(); zcResolve();
    if (!full && !tooLong) toast('برای اعمال، «ذخیره تنظیمات» را بزنید.');
  }
  /* «فلوهای گزارش وضعیت ERP» (تنظیم ErpStatusFlows): عنوان، کد خطوط و انبار هر فلو؛ خطوط آزمایشی؛ انبارهای «سایر»؛ کانال‌های فروش.
     گزینه‌ها از آخرین گزارش ذخیره‌شده (erpStatusLines / erpStatusFacilities) و «تست اتصال»؛ بدون تماس اضافه با ERP. */
  var ESF = { loaded: false, cfg: null };
  function esfCodes(v) {
    // ارقام فارسی → لاتین؛ کد نامعتبر = -1 تا سرور پیام فارسی برگرداند
    // حداکثر ۹ رقم (بزرگ‌تر از int سرور را خراب نکند)؛ نامعتبر = -1 تا سرور پیام فارسی برگرداند
    return J.toEn(String(v == null ? '' : v)).split(/[,،;؛\s]+/).filter(Boolean).map(function (x) { return /^\d{1,9}$/.test(x) ? Number(x) : -1; });
  }
  function esfFacOptions(selected) {
    // سرور انبار تازه را فقط از انبارهای آخرین گزارش می‌پذیرد: اگر آن فهرست هست، فقط همان؛ وگرنه انبارهای «تست اتصال»
    var facs = [], seen = {}, fromReport = (SET && SET.erpStatusFacilities) || [];
    (fromReport.length ? fromReport : (ERP_LISTS ? ERP_LISTS.facilities : [])).forEach(function (f) {
      if (!seen[f.id]) { seen[f.id] = 1; facs.push(f); }
    });
    if (selected && !seen[selected]) facs.push({ id: selected, title: 'انبار #' + selected });
    return '<option value="">— انتخاب —</option>' + facs.map(function (f) { return '<option value="' + f.id + '">' + esc(f.title) + ' (' + f.id + ')</option>'; }).join('');
  }
  function esfChips(row) {
    var codes = esfCodes(row.querySelector('.esf-lines').value);
    [].forEach.call(row.querySelectorAll('[data-esf-code]'), function (b) {
      var on = codes.indexOf(Number(b.dataset.esfCode)) >= 0;
      b.classList.toggle('on', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
    });
  }
  function esfSet(set) {
    ESF.loaded = true;
    ESF.cfg = JSON.parse(JSON.stringify(set.erpStatusFlows || { flows: [], testLines: [], channels: [], excludedFacilities: [] }));
    $('#s-esf-def').hidden = !set.erpStatusFlowsDefault;
    var known = set.erpStatusLines || [];
    $('#s-esf').innerHTML = ESF.cfg.flows.map(function (f, i) {
      return '<div class="esf-row" data-esf="' + i + '"><div class="row">' +
        '<div class="field" style="flex:1"><label for="s-esf-t' + i + '">عنوان فلو</label><input id="s-esf-t' + i + '" class="esf-title" maxlength="100" value="' + esc(f.title) + '"></div>' +
        '<div class="field" style="flex:1"><label for="s-esf-f' + i + '">انبار فلو</label><select id="s-esf-f' + i + '" class="esf-fac">' + esfFacOptions(f.facilityId) + '</select></div></div>' +
        '<div class="field"><label for="s-esf-l' + i + '">کد خطوط تولید</label><input id="s-esf-l' + i + '" class="esf-lines" dir="ltr" autocomplete="off" value="' + esc((f.lines || []).join(', ')) + '"></div>' +
        (known.length ? '<div class="esf-known" role="group" aria-label="' + esc('خطوط دیده‌شده در آخرین گزارش برای ' + f.title) + '">' + known.map(function (l) {
          return '<button type="button" class="esf-chip" data-esf-code="' + l.id + '" title="' + esc(l.title) + '"><b dir="ltr">' + l.id + '</b> ' + esc(l.title) + '</button>';
        }).join('') + '</div>' : '') + '</div>';
    }).join('');
    ESF.cfg.flows.forEach(function (f, i) { var s = $('#s-esf-f' + i); s.value = f.facilityId ? String(f.facilityId) : ''; });
    [].forEach.call(document.querySelectorAll('#s-esf .esf-row'), esfChips);
    $('#s-esf-test').value = (ESF.cfg.testLines || []).join(', ');
    $('#s-esf-excl').value = (ESF.cfg.excludedFacilities || []).join(', ');
    $('#s-esf-ch').value = (ESF.cfg.channels || []).join('، ');
  }
  /** بعد از «تست اتصال»: فهرست انبار فلوها با انبارهای ERP (انتخاب فعلی حفظ می‌شود) */
  function esfFillFacilities() {
    if (!ESF.loaded) return;
    [].forEach.call(document.querySelectorAll('#s-esf .esf-fac'), function (s) { var v = s.value; s.innerHTML = esfFacOptions(v ? Number(v) : 0); s.value = v; });
  }
  function esfForm() {
    if (!ESF.loaded) return null; // بارگذاری نشده: سرور مقدار قبلی را نگه می‌دارد
    return {
      flows: ESF.cfg.flows.map(function (f, i) {
        return { key: f.key, title: $('#s-esf-t' + i).value.trim(), lines: esfCodes($('#s-esf-l' + i).value), facilityId: Number($('#s-esf-f' + i).value) || 0 };
      }),
      testLines: esfCodes($('#s-esf-test').value),
      excludedFacilities: esfCodes($('#s-esf-excl').value),
      channels: $('#s-esf-ch').value.split(/[,،;؛\n]+/).map(function (x) { return x.trim(); }).filter(Boolean)
    };
  }
  function esfToggle(e) {
    var b = e.target.closest('[data-esf-code]');
    if (!b) return;
    var row = b.closest('.esf-row'), inp = row.querySelector('.esf-lines'), code = Number(b.dataset.esfCode);
    var codes = esfCodes(inp.value), i = codes.indexOf(code);
    if (i >= 0) codes.splice(i, 1); else codes.push(code);
    // کد نامعتبر (-1) نگه داشته می‌شود تا ذخیره پیام فارسی سرور را بگیرد، نه این‌که بی‌صدا حذف شود
    inp.value = codes.sort(function (a, c) { return a - c; }).join(', ');
    esfChips(row);
  }
  function baseNote() {
    var has = SET && SET.hasErpBaseUrl;
    $('#s-base').placeholder = has ? 'ذخیره شده (پنهان)' : 'https://…';
    $('#s-basenote').textContent = has ? 'آدرس ERP ذخیره شده و برای امنیت نمایش داده نمی‌شود؛ فقط برای تغییر، آدرس جدید را وارد کنید.' : 'آدرس ERP هنوز ذخیره نشده.';
  }
  // آدرس صفحه‌ی Swagger (/index.html، /swagger) به آدرس پایه‌ی API برمی‌گردد (هم‌سو با ErpUrl.Normalize سرور)
  function normalizeErpUrl(v) {
    var u = String(v || '').trim().replace(/\/+$/, '');
    ['/swagger/index.html', '/swagger', '/index.html'].forEach(function (s) {
      if (u.toLowerCase().slice(-s.length) === s) u = u.slice(0, -s.length).replace(/\/+$/, '');
    });
    return u;
  }
  function settingsForm() {
    var fs = $('#s-fac'), opt = fs.options[fs.selectedIndex];
    return {
      erpBaseUrl: normalizeErpUrl($('#s-base').value), erpApiVersion: $('#s-ver').value.trim(), erpUsername: $('#s-user').value.trim(),
      erpPassword: $('#s-pass').value,
      erpUseSystemProxy: $('#s-proxy').checked,
      referenceFacilityId: fs.value ? Number(fs.value) : null, referenceFacilityTitle: fs.value && opt ? opt.textContent : '',
      periodId: $('#s-period').value ? Number($('#s-period').value) : null,
      typeRaw: J.toEn($('#s-traw').value.trim()), typeSemi: J.toEn($('#s-tsemi').value.trim()), typeFinal: J.toEn($('#s-tfin').value.trim()),
      multiVariantRule: $('#s-multi').value, priceSource: $('#s-source').value, companyName: $('#s-co').value.trim(), currency: $('#s-cur').value,
      nightlyEnabled: $('#s-night-on').checked, nightlyTime: $('#s-night').value || '06:00',
      transferAutoIssue: $('#s-tr-auto').checked, transferInvoiceMethod: $('#s-tr-method').value || 'avg',
      transferAutoIssueFrom: J.jval($('#s-tr-from')) || '',
      // خالی = ۰؛ مقدار نامعتبر همان‌طور فرستاده می‌شود تا سرور پیام فارسی برگرداند
      defaultMarkupPct: markupField($('#s-markup').value),
      staffMealFacilityId: Number($('#s-meal').value) || 0,
      staffMealFacilityTitle: Number($('#s-meal').value) ? $('#s-meal').options[$('#s-meal').selectedIndex].textContent : '',
      // «کالاهای بی‌هزینه»: null = فهرست بارگذاری نشده (سرور مقدار قبلی را نگه می‌دارد)
      zeroCostCodes: ZC.loaded ? ZC.codes.join(',') : null,
      // «کالاهای حذف‌شده از BOM»: null = بارگذاری نشده (سرور مقدار قبلی را نگه می‌دارد)؛ "" = فهرست خالی
      bomExcludedCodes: BX.loaded ? BX.codes.join(',') : null,
      // «گزارش وضعیت ERP»: آستانه‌ی دیرکرد؛ خالی = مقدار قبلی؛ مقدار نامعتبر = -1 تا سرور پیام فارسی برگرداند
      erpStatusLateTransferDays: lateDaysField($('#s-es-late')),
      // «فلوهای گزارش وضعیت ERP»: null = بارگذاری نشده (سرور مقدار قبلی را نگه می‌دارد)
      erpStatusFlows: esfForm()
    };
  }
  function lateDaysField(el) {
    // ورودی عددی نامعتبر در مرورگر مقدار '' می‌دهد (badInput): -1 تا سرور پیام فارسی برگرداند، نه حفظ بی‌صدای مقدار قبلی
    if (el.validity && el.validity.badInput) return -1;
    var v = J.toEn(String(el.value == null ? '' : el.value).trim());
    if (!v) return null;
    var n = Number(v);
    return isNaN(n) || n !== Math.floor(n) ? -1 : n;
  }
  function markupField(s) {
    var v = J.toEn(String(s == null ? '' : s).trim()).replace(/٫/g, '.');
    if (!v) return 0;
    var n = Number(v);
    return isNaN(n) ? -1 : n;
  }
  async function saveSettings() {
    var btn = $('#s-save'); btn.disabled = true;
    var r = await App.put('/api/settings', settingsForm());
    btn.disabled = false;
    if (!r.ok) return toast((r.data && r.data.message) || 'ذخیره ناموفق بود.', 1);
    SET = r.data; $('#s-pass').value = ''; $('#s-base').value = ''; baseNote();
    $('#s-passnote').textContent = SET.hasErpPassword ? 'رمز ERP ذخیره شده است؛ برای تغییر، رمز جدید را وارد کنید.' : 'رمز ERP هنوز ذخیره نشده.';
    fillLists(); zcSet(SET.zeroCostCodes); bxSet(SET.bomExcludedCodes); esfSet(SET);
    toast('تنظیمات ذخیره شد'); loadPublic();
  }
  async function testConnection() {
    var btn = $('#s-test'); btn.disabled = true; log('تست اتصال…');
    var f = settingsForm();
    var r = await App.post('/api/settings/test-connection', { erpBaseUrl: f.erpBaseUrl, erpApiVersion: f.erpApiVersion, erpUsername: f.erpUsername, erpPassword: f.erpPassword, erpUseSystemProxy: f.erpUseSystemProxy });
    btn.disabled = false;
    if (!r.ok) { var m = (r.data && r.data.message) || 'اتصال ناموفق بود.'; log('خطا: ' + m); return toast(m, 1); }
    ERP_LISTS = r.data;
    log('اتصال برقرار شد: ' + ERP_LISTS.facilities.length + ' انبار، ' + ERP_LISTS.periods.length + ' دوره‌ی مالی');
    var keepFac = $('#s-fac').value, keepPer = $('#s-period').value, keepMeal = $('#s-meal').value;
    fillLists();
    if (keepFac) $('#s-fac').value = keepFac; if (keepPer) $('#s-period').value = keepPer;
    if (keepMeal) $('#s-meal').value = keepMeal;
    toast('اتصال برقرار شد. انبار مبنا و دوره را انتخاب و «ذخیره تنظیمات» را بزنید.');
  }

  /* ================= users =================
     «کاربران» به صفحه‌ی مشترک کاربران هر دو ماژول (/users.html) منتقل شد. */

  /* ================= branch invoices ================= */
  var methodLabel = { last: 'آخرین قیمت خرید', avg: 'میانگین متحرک' };
  var INV = { lines: [], picker: null, facility: '', branches: [], seq: 0, pdateTouched: false, ov: {} }; // ov: pfaId → «قیمت دستی — فقط این فاکتور» (ریال)
  function toFa(s) { return J.faD(String(s == null ? '' : s)); }
  function cur() { return PUB.currency || 'ریال'; }
  function inCur(n) { return n == null ? n : (PUB.currency === 'تومان' ? n / 10 : n); }
  function norm(s) { return String(s || '').replace(/ي/g, 'ی').replace(/ك/g, 'ک'); }
  function parseQty(s) {
    // جداکننده‌ی هزارگان (, و ٬) حذف؛ فقط . و ٫ ممیز است؛ مثل سرور به ۳ رقم اعشار گرد می‌شود
    var v = J.toEn(String(s || '').trim()).replace(/[,٬\s]/g, '').replace(/٫/g, '.');
    if (!/^-?(\d+\.?\d*|\.\d+)$/.test(v)) return null;
    var n = parseFloat(v);
    return isNaN(n) ? null : Math.round(n * 1000) / 1000;
  }

  /* ---------- «٪ افزایش» قیمت اقلام فاکتور ----------
     فقط مدیر و مالی می‌بینند و تعیین می‌کنند (سرور هم برای بقیه حذف/نادیده می‌گیرد). پیش‌نمایش سرور بهای پایه است؛
     بهای نهایی اینجا زنده حساب می‌شود و هنگام صدور روی سرور با همان فرمول: round(پایه × (۱ + ٪/۱۰۰)). چاپ A5 هرگز درصد/پایه ندارد. */
  var MK = {}; // issuanceId → { all: ٪ | null, lines: { pfaId: ٪ } }
  var MKD = { id: null, src: null }; // حواله‌ی باز در کشوی اقلام
  function canMarkup() { return ME.role === 'Admin' || ME.role === 'Finance'; }
  function defMarkup() { return canMarkup() && PUB.defaultMarkupPct != null ? Number(PUB.defaultMarkupPct) || 0 : 0; }
  /** null = نامعتبر (خالی، غیرعدد یا بیرون از ۰ تا ۱۰۰۰) */
  function parsePct(s) {
    var v = J.toEn(String(s == null ? '' : s).trim()).replace(/٫/g, '.').replace(/[٪%\s]/g, '');
    if (!/^(\d+\.?\d*|\.\d+)$/.test(v)) return null;
    var n = parseFloat(v);
    return isNaN(n) || n < 0 || n > 1000 ? null : Math.round(n * 1000) / 1000;
  }
  /** بهای واحد نهایی (ریال، گرد به عدد صحیح مثل سرور) */
  function mkPrice(base, pct) { return base == null ? null : (pct ? Math.round(base * (100 + pct) / 100) : base); }
  function mkLinePct(id, pfaId) {
    var m = MK[id];
    if (m && m.lines[pfaId] != null) return m.lines[pfaId];
    if (m && m.all != null) return m.all;
    return defMarkup();
  }
  function trIssuable(x) { return x.state === 'pending' || x.state === 'cancelled' || trCovered(x); }
  /** حواله‌ی مسدود فقط به خاطر قیمت که همه‌ی قلم‌های بدون قیمتش «قیمت دستی — فقط این فاکتور» گرفته‌اند (سرور هنگام صدور دوباره می‌سنجد) */
  function trCovered(x) {
    if (x.state !== 'blocked' || !x.priceMissingOnly || !x.lines || !x.lines.length) return false;
    var m = MP[x.issuanceId] || {};
    return x.lines.every(function (l) { return !l.priceMissing || m[l.pfaId] != null; });
  }
  /** بهای پایه‌ی قلم حواله: «قیمت دستی — فقط این فاکتور» ← پیش‌نمایش سرور (قیمت دستی کالا یا snapshot) */
  function trBase(x, l) { var m = MP[x.issuanceId]; return m && m[l.pfaId] != null ? m[l.pfaId] : l.unitPrice; }
  function trLineSrc(x, l) { var m = MP[x.issuanceId]; return m && m[l.pfaId] != null ? 'manual_line' : l.priceSource; }
  function trHasOverride(x) { var m = MP[x.issuanceId]; return !!(m && Object.keys(m).length); }
  /** ٪ افزایش برای این حواله: فقط مدیر و مالی، و نه برای برآورد مصرف مرکز (فاکتور شعبه نیست) */
  function rowMarkup(x) { return canMarkup() && x.type !== 'center_consumption'; }
  /** جمع پیش‌نمایش یک حواله با ٪ افزایش و قیمت‌های دستی (useDefault: همه با درصد پیش‌فرض، مثل «صدور همه») */
  function trTotal(x, useDefault) {
    if ((!rowMarkup(x) && !trHasOverride(x)) || !trIssuable(x) || !x.lines || !x.lines.length || x.lines.some(function (l) { return trBase(x, l) == null || l.qty == null; })) return x.total;
    return x.lines.reduce(function (a, l) {
      var pct = rowMarkup(x) ? (useDefault ? defMarkup() : mkLinePct(x.issuanceId, l.pfaId)) : 0;
      return a + Math.round(mkPrice(trBase(x, l), pct) * l.qty);
    }, 0);
  }
  function trHasMarkup(x) {
    return rowMarkup(x) && trIssuable(x) && (x.lines || []).some(function (l) { return mkLinePct(x.issuanceId, l.pfaId) > 0; });
  }
  function trTotalCell(x) {
    var t = trTotal(x);
    return t == null ? '—' : moneyU(t) + (trHasMarkup(x) ? '<span class="mk-tag" title="با ٪ افزایش">٪+</span>' : '');
  }
  /** prices برای POST api/transfers/issue — فقط حواله‌هایی که «قیمت دستی — فقط این فاکتور» دارند */
  function mpPayload(ids) {
    var out = {}, any = false;
    (ids || []).forEach(function (id) { var m = MP[id]; if (m && Object.keys(m).length) { out[id] = m; any = true; } });
    return any ? out : undefined;
  }
  /** «افزودن قیمت» برای یک قلم حواله (کشوی اقلام) */
  async function trManualPrice(P, id, pfaId) {
    var x = P.data && (P.data.rows || []).find(function (r) { return r.issuanceId === id; }); if (!x) return;
    var l = (x.lines || []).find(function (q) { return q.pfaId === pfaId; }); if (!l) return;
    var m = MP[id] || {};
    var r = await mpDialog({ title: l.title, code: l.code, unit: l.unit, price: l.unitPrice, date: x.date, allowLine: true, preferLine: true, lineValue: m[pfaId], canClear: m[pfaId] != null });
    if (!r) return;
    if (r.scope === 'item') {
      if (!(await mpSaveItem({ pfaId: pfaId, code: l.code, title: l.title, unit: l.unit }, r))) return;
      delete m[pfaId]; if (!Object.keys(m).length) delete MP[id];
      closeDrawer();
      return loadTransfers(P); // حواله دوباره سنجیده می‌شود (مسدود → در انتظار)
    }
    if (r.scope === 'clear') delete m[pfaId]; else { m[pfaId] = r.price; MP[id] = m; }
    if (!Object.keys(m).length) delete MP[id];
    trRowRefresh(P, x);
    trViewLines(P, id);
  }
  /** بعد از قیمت دستی «فقط این فاکتور»: ردیف (تیک، صدور، جمع) و KPIها؛ تیک قبلی حفظ می‌شود */
  function trRowRefresh(P, x) {
    var tr = P.el('body').querySelector('tr[data-tr="' + x.issuanceId + '"]');
    if (tr) {
      var ck = tr.querySelector('input[data-trck]'), was = !!(ck && ck.checked);
      tr.outerHTML = trRowHtml(x, P);
      var n = P.el('body').querySelector('tr[data-tr="' + x.issuanceId + '"] input[data-trck]');
      if (n && was && trIssuable(x)) n.checked = true;
      P.el('q').dispatchEvent(new Event('input'));
    }
    trKpis(P, trView(P)); trButtons(P);
  }
  function pendingTotal(d) {
    return (d.rows || []).filter(function (x) { return x.state === 'pending'; }).reduce(function (a, x) { return a + (trTotal(x) || 0); }, 0);
  }
  /** markups برای POST api/transfers/issue — فقط حواله‌هایی که درصدشان تغییر کرده؛ بقیه پیش‌فرض سرور */
  function mkPayload(ids) {
    if (!canMarkup()) return undefined;
    var out = {}, any = false;
    ids.forEach(function (id) {
      var m = MK[id]; if (!m) return;
      var e = {};
      if (m.all != null) e.all = m.all;
      if (Object.keys(m.lines).length) e.lines = m.lines;
      if (e.all != null || e.lines) { out[id] = e; any = true; }
    });
    return any ? out : undefined;
  }
  /** بعد از تغییر درصد: جمع ردیف حواله و KPIهای صفحه‌ی همان حواله (کالا یا غذای پرسنلی) */
  function mkRefreshRow(id) {
    var P = MKD.page || TRP.t;
    var x = P.data && (P.data.rows || []).find(function (r) { return r.issuanceId === Number(id); });
    if (x) $$('[data-tot="' + id + '"]').forEach(function (c) { c.innerHTML = trTotalCell(x); });
    if (P.data) trKpis(P, trView(P));
    mkbRender(P);
  }
  /** کشوی اقلام: بهای واحد/جمع هر قلم و جمع حواله با درصدهای فعلی */
  function mkRefreshDrawer() {
    var x = MKD.src && (MKD.src.rows || []).find(function (r) { return r.issuanceId === MKD.id; }); if (!x) return;
    var tot = 0;
    x.lines.forEach(function (l) {
      var tr = document.querySelector('#drawer-in tr[data-mkrow="' + l.pfaId + '"]'); if (!tr) return;
      var p = mkPrice(trBase(x, l), mkLinePct(x.issuanceId, l.pfaId));
      var t = p == null || l.qty == null ? null : Math.round(p * l.qty);
      if (t != null) tot += t;
      tr.querySelector('[data-mkp]').innerHTML = moneyU(p);
      tr.querySelector('[data-mkt]').innerHTML = moneyU(t);
    });
    var f = $('#mk-dtotal'); if (f) f.innerHTML = moneyU(tot);
    mkRefreshRow(x.issuanceId);
  }
  function onMkLineInput(e) {
    var pfa = e.target.dataset.mkline; if (pfa == null || MKD.id == null) return;
    var v = parsePct(e.target.value);
    e.target.classList.toggle('bad', v == null);
    if (v == null) return;
    var m = MK[MKD.id] || (MK[MKD.id] = { all: null, lines: {} });
    m.lines[pfa] = v;
    mkRefreshDrawer();
  }
  function mkApplyAll() {
    var inp = $('#mk-all'); if (!inp || MKD.id == null) return;
    var v = parsePct(inp.value);
    inp.classList.toggle('bad', v == null);
    if (v == null) return toast('درصد افزایش باید عددی بین ۰ تا ۱۰۰۰ باشد.', 1);
    MK[MKD.id] = { all: v, lines: {} };
    $$('#drawer-in input[data-mkline]').forEach(function (i) { i.value = v; i.classList.remove('bad'); });
    mkRefreshDrawer();
  }

  /* ---------- «٪ افزایش» یک‌جا روی حواله‌های انتخاب‌شده (فقط صفحه‌ای که کارت «{p}-mkb» دارد: غذای پرسنلی ← ارسال به شعب) ----------
     فقط مدیر و مالی (canMarkup). یک درصد → MK[id] = { all: ٪ } برای هر حواله‌ی تیک‌خورده (درصدهای تک‌قلم همان حواله پاک می‌شود)،
     یعنی همان مسیر «اعمال به همه»ی کشوی اقلام و همان markups درخواست صدور. فهرست قبل/بعد و پیش‌نمایش موقت داخلی‌اند:
     بیرون از invoiceHtml و هرگز در فاکتور صادرشده، چاپ A5 یا اکسل شعبه نمی‌آیند. */
  /** حواله‌های تیک‌خورده‌ی دیده‌شده که ٪ افزایش می‌گیرند */
  function mkbRows(P) {
    if (!P.data || !P.data.rows) return [];
    return trSelected(P).map(function (id) { return P.data.rows.find(function (r) { return r.issuanceId === id; }); })
      .filter(function (x) { return x && rowMarkup(x) && trIssuable(x) && x.lines && x.lines.length; });
  }
  /** جمع قبل از افزایش (بهای پایه، با «قیمت دستی — فقط این فاکتور»)؛ null = بهای قلمی معلوم نیست */
  function mkbBefore(x) {
    if ((x.lines || []).some(function (l) { return trBase(x, l) == null || l.qty == null; })) return null;
    return x.lines.reduce(function (a, l) { return a + Math.round(trBase(x, l) * l.qty); }, 0);
  }
  /** درصد یکسان اقلام، یا null = متفاوت */
  function mkbPct(x) {
    var ps = (x.lines || []).map(function (l) { return mkLinePct(x.issuanceId, l.pfaId); });
    return ps.every(function (p) { return p === ps[0]; }) ? ps[0] : null;
  }
  function mkbPctLabel(x) {
    var p = mkbPct(x);
    return (p == null ? 'متفاوت' : fa2(p) + '٪') + (MK[x.issuanceId] ? '' : ' <small class="muted">(پیش‌فرض)</small>');
  }
  function mkbRender(P) {
    var card = P && P.el && P.el('mkb'); if (!card) return;
    var on = canMarkup() && !!P.data && !P.data.disabled;
    card.hidden = !on;
    if (!on) return;
    var rows = mkbRows(P), busy = !!P.busy;
    P.mkbOpen = P.mkbOpen || {};
    P.el('mkb-count').textContent = rows.length ? fa(rows.length) + ' فاکتور انتخاب‌شده' : '';
    ['mkb-apply', 'mkb-clear', 'mkb-prev', 'mkb-xls'].forEach(function (k) { P.el(k).disabled = busy || !rows.length || (k === 'mkb-xls' && !!P.mkbX); });
    if (!rows.length) {
      P.el('mkb-list').innerHTML = '<p class="muted mkb-empty"><i class="ti ti-square-check" aria-hidden="true"></i> حواله‌های در انتظار را در جدول پایین تیک بزنید؛ فهرست قیمت قبل و بعد از افزایش اینجا می‌آید.</p>';
      return;
    }
    var sb = 0, sa = 0, unknown = false;
    var body = rows.map(function (x) {
      var b = mkbBefore(x), a = trTotal(x), open = !!P.mkbOpen[x.issuanceId];
      if (b == null || a == null) unknown = true; else { sb += b; sa += a; }
      var lines = open ? '<tr class="mkb-sub"><td colspan="8"><div class="tbl-wrap"><table class="mkb-lines"><thead><tr><th>#</th><th>کالا</th><th class="n">مقدار</th><th class="n">بهای واحد قبل</th><th class="n">٪</th><th class="n">بهای واحد بعد</th><th class="n">بهای کل بعد</th></tr></thead><tbody>' +
        x.lines.map(function (l, i) {
          var base = trBase(x, l), pct = mkLinePct(x.issuanceId, l.pfaId), p = mkPrice(base, pct);
          return '<tr><td>' + fa(i + 1) + '</td><td>' + esc(l.title) + (isManualSrc(trLineSrc(x, l)) ? mpTag(trLineSrc(x, l)) : '') + '</td><td class="n">' + (l.qty == null ? '—' : fa2(l.qty) + ' ' + esc(l.unit)) + '</td>' +
            '<td class="n">' + moneyU(base) + '</td><td class="n">' + fa2(pct) + '٪</td><td class="n">' + moneyU(p) + '</td><td class="n">' + moneyU(p == null || l.qty == null ? null : Math.round(p * l.qty)) + '</td></tr>';
        }).join('') + '</tbody></table></div></td></tr>' : '';
      return '<tr><td><button type="button" class="btn ghost sm" data-mkbx="' + x.issuanceId + '" data-pg="' + P.p + '" aria-expanded="' + open + '" aria-label="ریز اقلام حواله ' + esc(toFa(x.referenceNo)) + '"><i class="ti ti-chevron-' + (open ? 'up' : 'down') + '" aria-hidden="true"></i></button></td>' +
        '<td>' + esc(x.branchTitle || x.destinationTitle || '—') + '</td><td dir="ltr" style="text-align:right">' + esc(toFa(x.referenceNo)) + '</td><td>' + (x.date ? J.isoToJ(x.date) : '—') + '</td>' +
        '<td class="n">' + moneyU(b) + '</td><td class="n">' + mkbPctLabel(x) + '</td><td class="n"><b>' + moneyU(a) + '</b></td>' +
        '<td><button type="button" class="btn ghost sm" data-mkbprev="' + x.issuanceId + '" data-pg="' + P.p + '"><i class="ti ti-eye" aria-hidden="true"></i>پیش‌نمایش</button></td></tr>' + lines;
    }).join('');
    P.el('mkb-list').innerHTML = '<div class="tbl-wrap"><table class="mkb-tbl"><thead><tr><th class="ck"></th><th>شعبه</th><th>شماره حواله</th><th>تاریخ</th><th class="n">جمع قبل از افزایش</th><th class="n">٪ افزایش</th><th class="n">جمع بعد از افزایش</th><th></th></tr></thead><tbody>' + body + '</tbody>' +
      '<tfoot><tr><td></td><td colspan="3" style="font-weight:700">جمع ' + fa(rows.length) + ' فاکتور' + (unknown ? ' <small class="muted">(بدون حواله‌های ناقص)</small>' : '') + '</td><td class="n" style="font-weight:700">' + moneyW(sb) + '</td>' +
      '<td class="n muted">+' + moneyW(sa - sb) + '</td><td class="n" style="font-weight:800">' + moneyW(sa) + '</td><td></td></tr></tfoot></table></div>';
  }
  function mkbApply(P, clear) {
    var rows = mkbRows(P); if (!rows.length) return toast('حواله‌ی در انتظاری انتخاب نشده.', 1);
    var v = null;
    if (!clear) {
      var inp = P.el('mkb-pct');
      v = parsePct(inp.value);
      inp.classList.toggle('bad', v == null);
      if (v == null) return toast('درصد افزایش باید عددی بین ۰ تا ۱۰۰۰ باشد.', 1);
    }
    rows.forEach(function (x) {
      if (clear) delete MK[x.issuanceId]; else MK[x.issuanceId] = { all: v, lines: {} };
      $$('[data-tot="' + x.issuanceId + '"]').forEach(function (c) { c.innerHTML = trTotalCell(x); });
    });
    trKpis(P, trView(P)); mkbRender(P);
    toast(clear ? '٪ افزایش ' + fa(rows.length) + ' فاکتور به پیش‌فرض (' + fa2(defMarkup()) + '٪) برگشت'
      : fa2(v) + '٪ افزایش روی همه‌ی اقلام ' + fa(rows.length) + ' فاکتور اعمال شد (هنوز صادر نشده)');
  }
  /** فاکتورِ هنوز صادرنشده به شکل پاسخ /api/invoices/{id} برای همان قالب invoiceHtml (فقط بهای واحد نهایی) */
  function mkbDraftInvoice(P, x) {
    var tot = 0;
    var lines = x.lines.map(function (l, i) {
      var p = mkPrice(trBase(x, l), mkLinePct(x.issuanceId, l.pfaId)), t = p == null || l.qty == null ? null : Math.round(p * l.qty);
      tot += t || 0;
      return { rowNo: i + 1, code: l.code, title: l.title, unit: l.unit, qty: l.qty, unitPrice: p, lineTotal: t };
    });
    return {
      kind: P.kind, status: 'Draft', number: null, issueDate: J.jRange('today')[0], branchTitle: x.branchTitle || x.destinationTitle,
      sendDate: x.date, source: 'transfer', erpReferenceNo: x.referenceNo, lines: lines, total: tot,
      note: (x.description || '').trim() || ((P.kind === 'staff_meal' ? 'غذای پرسنلی — حواله‌ی انتقال ' : 'حواله‌ی انتقال ') + x.referenceNo)
    };
  }
  /** «پیش‌نمایش موقت»: همان قالب فاکتور با مُهر «پیش‌نمایش — هنوز صادر نشده»؛ بدون شماره، بدون چاپ */
  function mkbPreview(P, only) {
    var rows = mkbRows(P).filter(function (x) { return !only || x.issuanceId === only; });
    if (!rows.length) return toast('حواله‌ی در انتظاری انتخاب نشده.', 1);
    var stamp = '<div class="void draft"><span>پیش‌نمایش<small>هنوز صادر نشده</small></span></div>';
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title">پیش‌نمایش موقت ' + (rows.length > 1 ? fa(rows.length) + ' فاکتور' : 'فاکتور ' + esc(toFa(rows[0].referenceNo))) + '</h1>' +
      '<p class="sub"><span class="tst pending">پیش‌نمایش — هنوز صادر نشده</span> شماره هنگام صدور داده می‌شود؛ قیمت و جمع قطعی هنگام صدور روی سرور با همین درصدها محاسبه می‌شود. فاکتور صادرشده فقط بهای واحد نهایی را دارد.</p></div>' +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
      rows.map(function (x) {
        return '<div class="mkb-pv"><div style="overflow-x:auto">' + invoiceHtml(mkbDraftInvoice(P, x)).replace('<div class="inv">', '<div class="inv inv-draft">' + stamp) + '</div></div>';
      }).join('');
    openDrawerShell();
  }
  /** اکسل داخلی «قبل و بعد از افزایش» (سرور همان قیمت‌ها را دوباره می‌سازد؛ فقط مدیر و مالی) */
  async function mkbExcel(P) {
    var rows = mkbRows(P); if (!rows.length || P.mkbX) return;
    var ids = rows.map(function (x) { return x.issuanceId; });
    P.mkbX = true; mkbRender(P);
    var b = P.el('mkb-xls'); b.setAttribute('aria-busy', 'true');
    try {
      await postDownload('/api/transfers/markup-summary/excel', { ids: ids, method: P.data.method, kind: P.kind, markups: mkPayload(ids), prices: mpPayload(ids) },
        (P.kind === 'staff_meal' ? 'staff-meal' : 'transfers') + '-markup-before-after.xlsx');
    } finally { P.mkbX = false; b.removeAttribute('aria-busy'); mkbRender(P); }
  }
  /** دانلود فایل با POST و بدنه‌ی JSON (App.download فقط GET است) */
  async function postDownload(path, body, fallbackName) {
    var res;
    try { res = await fetch(path, { method: 'POST', headers: { 'Authorization': 'Bearer ' + App.getToken(), 'Content-Type': 'application/json' }, body: JSON.stringify(body) }); }
    catch (e) { toast('ارتباط با سرور برقرار نشد.', 1); return; }
    if (res.status === 401) { App.toLogin(); return; }
    if (!res.ok) {
      var msg = 'دریافت فایل ناموفق بود.';
      try { var j = await res.json(); if (j && j.message) msg = j.message; } catch (e) { }
      toast(msg, 1); return;
    }
    var name = fallbackName, cd = res.headers.get('Content-Disposition') || '';
    var m = /filename\*=UTF-8''([^;]+)/i.exec(cd) || /filename="?([^";]+)"?/i.exec(cd);
    if (m) { try { name = decodeURIComponent(m[1]); } catch (e) { name = m[1]; } }
    var url = URL.createObjectURL(await res.blob());
    var a = document.createElement('a');
    a.href = url; a.download = name;
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 2000);
  }

  async function loadBranchOptions() {
    var r = await App.get('/api/branches?all=true');
    if (!r.ok) return toast((r.data && r.data.message) || 'دریافت شعب ناموفق بود.', 1);
    INV.branches = r.data || [];
    var active = INV.branches.filter(function (b) { return b.isActive; });
    var sel = $('#i-branch'), keep = sel.value;
    sel.innerHTML = active.length
      ? '<option value="">— انتخاب شعبه —</option>' + active.map(function (b) { return '<option value="' + b.id + '">' + esc(b.title) + '</option>'; }).join('')
      : '<option value="">شعبه‌ای تعریف نشده (تنظیمات و اتصال ← شعب)</option>';
    if (keep && active.some(function (b) { return String(b.id) === keep; })) sel.value = keep;
    // فیلتر شعبه‌ی «فاکتورهای صادرشده» و «غذای پرسنلی ← اسناد صادرشده»
    ['#l-branch', '#sd-branch'].forEach(function (id) {
      var lb = $(id), keepL = lb.value;
      lb.innerHTML = '<option value="">همه شعب</option>' + INV.branches.map(function (b) {
        return '<option value="' + b.id + '">' + esc(b.title) + (b.isActive ? '' : ' (غیرفعال)') + '</option>';
      }).join('');
      if (keepL) lb.value = keepL;
    });
  }

  /** «فاکتور دستی» (موارد استثنا): شعب، سپس روزهای قیمت + موجودی انبار مرکزی */
  async function openInvoiceView() {
    await loadBranchOptions();
    await loadPriceDates(!INV.pdateTouched);
  }

  /** روزهای دارای قیمت؛ پیش‌فرض = آخرین snapshot در روز ارسال یا قبل از آن. */
  async function loadPriceDates(useDefault) {
    var send = J.jval($('#i-send'));
    var r = await App.get('/api/invoices/price-dates' + (send ? '?sendDate=' + send : ''));
    if (!r.ok) { toast((r.data && r.data.message) || 'دریافت روزهای قیمت ناموفق بود.', 1); return; }
    var dates = r.data.dates || [];
    var sel = $('#i-pdate'), keep = sel.value;
    // گزینه‌ی خالی: وقتی تا تاریخ ارسال قیمتی نیست، snapshot جدیدتر بی‌صدا انتخاب نشود
    sel.innerHTML = '<option value="">' + (dates.length ? '— انتخاب روز —' : 'قیمتی ذخیره نشده') + '</option>' + dates.map(function (d) {
      return '<option value="' + d.date + '">' + J.isoToJ(d.date) + (d.source === 'Nightly' ? ' (شبانه)' : '') + '</option>';
    }).join('');
    if (!useDefault && keep && dates.some(function (d) { return d.date === keep; })) sel.value = keep;
    else sel.value = r.data.defaultDate || '';
    INV.dateCount = dates.length;
    await loadPicker();
  }

  /** موجودی انبار مرکزی در تاریخ ارسال + قیمت روز مبنا به روش انتخابی (از سرور). */
  async function loadPicker() {
    var seq = ++INV.seq;
    var send = J.jval($('#i-send')), pd = $('#i-pdate').value, m = $('#i-method').value;
    INV.picker = null;
    var st = $('#i-pstatus');
    st.classList.remove('is-err');
    if (!send) { st.textContent = 'تاریخ ارسال را وارد کنید.'; renderPicker(); renderLines(); return; }
    if (!pd) {
      st.textContent = INV.dateCount
        ? 'تا تاریخ ارسال (' + J.isoToJ(send) + ') قیمتی ذخیره نشده؛ روز مبنای قیمت را دستی انتخاب کنید یا قیمت‌های آن روز را ذخیره کنید.'
        : 'هنوز قیمتی ذخیره نشده؛ ابتدا در «قیمت‌گذاری روز» قیمت‌ها را محاسبه و ذخیره کنید.';
      renderPicker(); renderLines(); return;
    }
    UI.status(st, 'در حال دریافت موجودی انبار مرکزی…');
    UI.skeleton($('#i-picker'), 7, 5);
    var r = await App.get('/api/invoices/picker?sendDate=' + send + '&priceDate=' + pd + '&method=' + m);
    if (seq !== INV.seq) return;
    if (!r.ok) {
      var msg = (r.data && r.data.message) || 'دریافت موجودی انبار مرکزی ناموفق بود.';
      UI.status(st, msg + ' — تا دریافت موجودی، صدور فاکتور ممکن نیست.', 'err');
      toast(msg, 1); renderPicker(); renderLines(); return;
    }
    st.classList.remove('is-err');
    INV.picker = r.data.items || [];
    INV.facility = r.data.facilityTitle || '';
    INV.lines.forEach(function (l) {
      var it = INV.picker.find(function (x) { return x.pfaId === l.pfaId; });
      l.item = it || null; if (it) l.info = it;
    });
    var ok = INV.picker.filter(function (x) { return x.selectable; }).length;
    st.textContent = (INV.facility ? 'انبار مرکزی: ' + INV.facility + ' — ' : '') + fa(INV.picker.length) + ' کالا با موجودی در ' + J.isoToJ(send) +
      ' — ' + fa(ok) + ' کالا با قیمت ' + methodLabel[m] + ' روز ' + J.isoToJ(pd) + '. کالای بدون قیمت قابل انتخاب نیست.';
    renderPicker(); renderLines();
  }

  function renderPicker() {
    var items = INV.picker || [];
    var q = norm($('#i-pq').value.trim());
    var f = items.filter(function (x) { return !q || norm(x.title + ' ' + x.code).indexOf(q) >= 0; });
    var shown = f.slice(0, 400);
    $('#i-picker').removeAttribute('aria-busy');
    $('#i-picker').innerHTML = shown.map(function (x) {
      var ov = INV.ov[x.pfaId], ok = x.selectable || ov != null, src = ov != null ? 'manual_line' : x.priceSource;
      return '<tr class="' + (ok ? '' : 'off') + '"><td>' + esc(x.code) + '</td><td>' + esc(x.title) + (x.incomplete && ov == null ? '<span class="inc-tag">ناقص</span>' : '') + (isManualSrc(src) ? mpTag(src) : '') + '</td>' +
        '<td>' + (x.kind ? '<span class="tag ' + x.kind + '">' + (kindLabel[x.kind] || x.kind) + '</span>' : '—') + '</td>' +
        '<td class="n" title="' + esc('ERP: ' + x.erpStock + ' ' + (x.erpUnit || '')) + '">' + fa2(x.stock) + '</td><td>' + esc(ovUnit(x)) + '</td>' +
        '<td class="n">' + moneyU(ov != null ? ov : x.price) + '</td>' +
        '<td>' + (ok ? '<button class="btn sm" data-pick="' + x.pfaId + '"><i class="ti ti-plus" aria-hidden="true"></i>افزودن</button>'
          : '<span class="muted">' + esc(x.reason || '') + '</span> <button class="btn ghost sm" data-pickmp="' + x.pfaId + '"><i class="ti ti-edit-circle" aria-hidden="true"></i>افزودن قیمت</button>') + '</td></tr>';
    }).join('') || (INV.picker
      ? (q ? UI.emptyRow(7, { icon: 'search', title: 'کالایی با این جستجو نیست', hint: 'نام یا کد دیگری را جستجو کنید.' })
           : UI.emptyRow(7, { icon: 'building-warehouse', title: 'در این تاریخ کالایی با موجودی در انبار مرکزی نیست', hint: 'تاریخ ارسال را تغییر دهید.' }))
      : UI.emptyRow(7, { icon: 'calendar', title: 'موجودی هنوز دریافت نشده', hint: 'تاریخ ارسال و روز مبنای قیمت را انتخاب کنید.' }));
    if (f.length > shown.length) $('#i-picker').insertAdjacentHTML('beforeend', '<tr><td colspan="7" class="muted">' + fa(f.length - shown.length) + ' کالای دیگر؛ برای دیدن، جستجو کنید.</td></tr>');
  }

  /** «افزودن قیمت» در فاکتور دستی (کالای خاکستری انتخاب‌گر یا قلم فاکتور): فقط این فاکتور، یا ذخیره برای کالا از روز مبنای قیمت */
  async function pickerManualPrice(pfaId) {
    var it = (INV.picker || []).find(function (x) { return x.pfaId === pfaId; });
    var line = INV.lines.find(function (l) { return l.pfaId === pfaId; });
    var info = it || (line && line.info); if (!info) return;
    var meta = { pfaId: pfaId, code: info.code, title: info.title, unit: info.unit };
    var inSnap = !!(it && it.inSnapshot);
    // «فقط این فاکتور»: در snapshot، یا عنوان/واحد از قیمت دستی کالا یا کاتالوگ ERP معلوم (سرور: lineAllowed)
    var lineOk = !!(it && (it.lineAllowed || it.inSnapshot));
    if (!inSnap) {
      // بیرون از قیمت‌های روز: واحد پایه و کد از کاتالوگ کالاهای ERP (واحد انتخاب‌گر واحد موجودی ERP است)
      await mpLoadItems();
      var cat = (MPX.items || []).find(function (x) { return x.pfaId === pfaId; });
      if (cat) meta = { pfaId: pfaId, code: cat.code || meta.code, title: cat.title || meta.title, unit: cat.unit || '' };
      else meta.unit = '';
      if (it && it.catalogUnit) meta.unit = it.catalogUnit;
    }
    var r = await mpDialog({
      title: meta.title, code: meta.code, unit: meta.unit, price: it ? it.price : null, date: $('#i-pdate').value || J.jval($('#i-send')),
      allowLine: lineOk, preferLine: true, lineValue: INV.ov[pfaId], canClear: INV.ov[pfaId] != null,
      lineOff: 'عنوان یا واحد این کالا در ERP معلوم نیست؛ قیمت را برای کالا ذخیره کنید.'
    });
    if (!r) return;
    if (r.scope === 'item') {
      if (!(await mpSaveItem(meta, r))) return;
      delete INV.ov[pfaId];
      return loadPicker();
    }
    if (r.scope === 'clear') delete INV.ov[pfaId]; else INV.ov[pfaId] = r.price;
    renderPicker(); renderLines();
  }
  function lineManualPrice(i) { var l = INV.lines[i]; if (l) pickerManualPrice(l.pfaId); }
  /** واحد نمایش: کالای بیرون از snapshot با «فقط این فاکتور» → واحد پایه‌ی کاتالوگ ERP (واحد قیمت سرور)، وگرنه واحد انتخاب‌گر */
  function ovUnit(x) { return x && !x.inSnapshot && INV.ov[x.pfaId] != null && x.catalogUnit ? x.catalogUnit : (x ? x.unit : ''); }
  function addLine(pfaId) {
    var it = (INV.picker || []).find(function (x) { return x.pfaId === Number(pfaId); });
    if (!it || !(it.selectable || INV.ov[it.pfaId] != null)) return;
    var idx = INV.lines.findIndex(function (l) { return l.pfaId === it.pfaId; });
    if (idx < 0) { INV.lines.push({ pfaId: it.pfaId, qty: null, item: it, info: it }); idx = INV.lines.length - 1; }
    renderLines();
    var inp = document.querySelector('#i-lines input[data-qty="' + idx + '"]'); if (inp) inp.focus();
  }
  /** بهای پایه: «قیمت دستی — فقط این فاکتور» ← قیمت انتخاب‌گر (قیمت دستی کالا یا snapshot) */
  function lineBase(l) { return INV.ov[l.pfaId] != null ? INV.ov[l.pfaId] : l.item && l.item.selectable ? l.item.price : null; }
  function lineSrc(l) { return INV.ov[l.pfaId] != null ? 'manual_line' : l.item && l.item.selectable ? l.item.priceSource : null; }
  /** ٪ افزایش قلم دستی (خالی = پیش‌فرض تنظیمات)؛ برای انبار همیشه ۰ در پیش‌نمایش (سرور پیش‌فرض را اعمال می‌کند) */
  function lineMarkup(l) { return !canMarkup() ? 0 : l.markup != null ? l.markup : defMarkup(); }
  /** بهای واحد نهایی (با ٪ افزایش) */
  function linePrice(l) { return mkPrice(lineBase(l), lineMarkup(l)); }
  function lineTotal(l) { var p = linePrice(l); return (p != null && l.qty > 0) ? Math.round(p * l.qty) : null; }
  function lineOver(l) { return !!(l.item && l.qty > 0 && l.qty > l.item.stock); }
  function linePriceCell(l) {
    var p = linePrice(l), b = lineBase(l);
    return moneyU(p) + (canMarkup() && b != null && p !== b ? '<span class="mk-base">پایه: ' + esc(moneyT(b)) + '</span>' : '');
  }
  function renderLines() {
    var mk = canMarkup();
    $('#i-mk-th').hidden = !mk; $('#i-mk-bar').hidden = !mk;
    $('#i-total-lbl').colSpan = mk ? 8 : 7;
    $('#i-lines').innerHTML = INV.lines.map(function (l, i) {
      var it = l.item, info = l.info || {}, t = lineTotal(l), src = lineSrc(l);
      var miss = !it || (!it.selectable && INV.ov[l.pfaId] == null);
      return '<tr data-li="' + i + '" class="' + (lineOver(l) ? 'over' : '') + '"><td>' + fa(i + 1) + '</td><td>' + esc(info.code) + '</td>' +
        '<td>' + esc(info.title || ('#' + l.pfaId)) + (it && it.incomplete && src === 'snapshot' ? '<span class="inc-tag">ناقص</span>' : '') + (isManualSrc(src) ? mpTag(src) : '') +
        (miss ? '<div class="warn">' + esc(it ? it.reason : 'در موجودی انبار مرکزی این تاریخ نیست') + '</div>' : '') +
        (it ? '<div><button class="btn ghost sm" data-lmp="' + i + '"><i class="ti ti-edit-circle" aria-hidden="true"></i>' + (lineBase(l) == null ? 'افزودن قیمت' : 'قیمت دستی') + '</button></div>' : '') + '</td>' +
        '<td>' + esc(it ? ovUnit(it) : info.unit) + '</td><td class="n stk">' + (it ? fa2(it.stock) : '—') + '</td>' +
        '<td class="n"><input data-qty="' + i + '" inputmode="decimal" value="' + (l.qty != null ? l.qty : '') + '" aria-label="مقدار"></td>' +
        (mk ? '<td class="n"><input class="mk-in" data-lmk="' + i + '" type="number" min="0" max="1000" step="0.01" inputmode="decimal" dir="ltr" value="' + lineMarkup(l) + '" aria-label="٪ افزایش"></td>' : '') +
        '<td class="n" data-lp>' + linePriceCell(l) + '</td><td class="n" data-lt>' + moneyU(t) + '</td>' +
        '<td><button class="btn danger sm" data-ldel="' + i + '"><i class="ti ti-trash" aria-hidden="true"></i>حذف</button></td></tr>';
    }).join('') || UI.emptyRow(mk ? 10 : 9, { icon: 'package', title: 'هنوز قلمی اضافه نشده', hint: 'از جدول موجودی انبار مرکزی، کالا را «افزودن» کنید.' });
    renderTotals();
  }
  function onLineMarkupInput(e) {
    var i = e.target.dataset.lmk; if (i == null) return;
    var l = INV.lines[+i]; if (!l) return;
    var v = parsePct(e.target.value);
    e.target.classList.toggle('bad', v == null);
    if (v == null) return;
    l.markup = v;
    var tr = e.target.closest('tr');
    tr.querySelector('[data-lp]').innerHTML = linePriceCell(l);
    tr.querySelector('[data-lt]').innerHTML = moneyU(lineTotal(l));
    renderTotals();
  }
  function applyManualMarkupAll() {
    var v = parsePct($('#i-mk-all').value);
    $('#i-mk-all').classList.toggle('bad', v == null);
    if (v == null) return toast('درصد افزایش باید عددی بین ۰ تا ۱۰۰۰ باشد.', 1);
    INV.lines.forEach(function (l) { l.markup = v; });
    renderLines();
  }
  function renderTotals() {
    var tot = INV.lines.reduce(function (a, l) { return a + (lineTotal(l) || 0); }, 0);
    $('#i-total').innerHTML = moneyU(tot);
    renderSummary();
  }
  function onQtyInput(e) {
    var i = e.target.dataset.qty; if (i == null) return;
    var l = INV.lines[+i]; if (!l) return;
    l.qty = parseQty(e.target.value);
    var tr = e.target.closest('tr');
    tr.classList.toggle('over', lineOver(l));
    tr.querySelector('[data-lt]').innerHTML = moneyU(lineTotal(l));
    renderTotals();
  }

  /** فاکتور در حال ساخت به شکل پاسخ سرور (برای پیش‌نمایش؛ قیمت نهایی را سرور حساب می‌کند). */
  function draftInvoice() {
    var b = INV.branches.find(function (x) { return String(x.id) === $('#i-branch').value; });
    var m = $('#i-method').value;
    var lines = INV.lines.filter(function (l) { return linePrice(l) != null && l.qty > 0; }).map(function (l, i) {
      // پیش‌نمایش چاپ: فقط بهای نهایی (بدون درصد و بهای پایه)
      var src = lineSrc(l);
      return { rowNo: i + 1, code: l.item.code, title: l.item.title, unit: ovUnit(l.item), qty: l.qty, unitPrice: linePrice(l), lineTotal: lineTotal(l), incomplete: l.item.incomplete && src === 'snapshot', priceSource: src, manualPrice: isManualSrc(src) };
    });
    return {
      number: null, issueDate: PUB.todayTehran || J.todayTehran(), sendDate: J.jval($('#i-send')), branchTitle: b ? b.title : '',
      kind: $('#i-kind').value || 'goods', method: m, methodLabel: methodLabel[m], priceDate: $('#i-pdate').value, note: $('#i-note').value.trim(),
      lines: lines, total: lines.reduce(function (a, l) { return a + l.lineTotal; }, 0), status: 'Active'
    };
  }
  function renderSummary() {
    var v = draftInvoice();
    var over = INV.lines.filter(lineOver).length;
    $('#i-sum').innerHTML = '<span class="muted">شعبه</span><b>' + esc(v.branchTitle || '—') + '</b>' +
      '<span class="muted">نوع فاکتور</span><b>' + kindBadge(v.kind) + '</b>' +
      '<span class="muted">تاریخ ارسال</span><b>' + (J.isoToJ(v.sendDate) || '—') + '</b>' +
      '<span class="muted">روش</span><b>' + esc(v.methodLabel) + '</b>' +
      '<span class="muted">مبنای قیمت</span><b>' + (J.isoToJ(v.priceDate) || '—') + '</b>' +
      '<span class="muted">اقلام معتبر</span><b>' + fa(v.lines.length) + '</b>' +
      (over ? '<span class="muted">بیشتر از موجودی</span><b class="warn">' + fa(over) + ' قلم</b>' : '') +
      '<span class="muted">جمع کل</span><b class="total">' + moneyU(v.total) + '</b>';
    invoiceKpis(v, over);
  }

  async function saveInvoice() {
    var v = draftInvoice();
    if (!$('#i-branch').value) { toast('شعبه را انتخاب کنید', 1); return null; }
    if (!v.sendDate) { toast('تاریخ ارسال معتبر نیست', 1); return null; }
    if (!v.priceDate) { toast('ابتدا قیمت‌های یک روز را ذخیره کنید', 1); return null; }
    if (!INV.picker) { toast('موجودی انبار مرکزی دریافت نشده؛ صدور فاکتور ممکن نیست.', 1); return null; }
    if (INV.lines.some(function (l) { return l.qty > 0 && linePrice(l) == null; })) { toast('برخی اقلام با این روز و روش قیمت ندارند؛ حذفشان کنید.', 1); return null; }
    if (!v.lines.length) { toast('حداقل یک قلم با مقدار وارد کنید', 1); return null; }
    if ($$('#i-lines input.mk-in.bad').length) { toast('درصد افزایش باید عددی بین ۰ تا ۱۰۰۰ باشد.', 1); return null; }
    var btns = [$('#i-save'), $('#i-saveprint')];
    btns.forEach(function (b) { b.disabled = true; });
    var r = await App.post('/api/invoices', {
      branchId: Number($('#i-branch').value), kind: v.kind, sendDate: v.sendDate, priceDate: v.priceDate, method: v.method, note: v.note,
      lines: INV.lines.filter(function (l) { return l.qty > 0; }).map(function (l) {
        var x = { pfaId: l.pfaId, qty: l.qty };
        if (canMarkup()) x.markupPct = lineMarkup(l);
        if (INV.ov[l.pfaId] != null) x.unitPrice = INV.ov[l.pfaId]; // «قیمت دستی — فقط این فاکتور»
        return x;
      })
    });
    btns.forEach(function (b) { b.disabled = false; });
    if (!r.ok) { toast((r.data && r.data.message) || 'ذخیره‌ی فاکتور ناموفق بود.', 1); return null; }
    toast('فاکتور ' + toFa(r.data.number) + ' ذخیره شد');
    INV.lines = []; INV.ov = {}; $('#i-note').value = ''; renderLines(); renderPicker();
    $('#i-inv-preview').innerHTML = invoiceHtml(r.data);
    return r.data;
  }

  function numToWords(n) {
    n = Math.round(n || 0); if (n === 0) return 'صفر';
    var neg = n < 0; n = Math.abs(n);
    var o = ['', 'یک', 'دو', 'سه', 'چهار', 'پنج', 'شش', 'هفت', 'هشت', 'نه'], t = ['ده', 'یازده', 'دوازده', 'سیزده', 'چهارده', 'پانزده', 'شانزده', 'هفده', 'هجده', 'نوزده'],
      d = ['', '', 'بیست', 'سی', 'چهل', 'پنجاه', 'شصت', 'هفتاد', 'هشتاد', 'نود'], h = ['', 'صد', 'دویست', 'سیصد', 'چهارصد', 'پانصد', 'ششصد', 'هفتصد', 'هشتصد', 'نهصد'], sc = ['', 'هزار', 'میلیون', 'میلیارد', 'هزار میلیارد'];
    function three(x) { var a = [], hh = Math.floor(x / 100), r = x % 100; if (hh) a.push(h[hh]); if (r >= 10 && r < 20) a.push(t[r - 10]); else { if (Math.floor(r / 10)) a.push(d[Math.floor(r / 10)]); if (r % 10) a.push(o[r % 10]); } return a.join(' و '); }
    var parts = [], i = 0; while (n > 0 && i < sc.length) { var c = n % 1000; if (c) parts.unshift(three(c) + (sc[i] ? ' ' + sc[i] : '')); n = Math.floor(n / 1000); i++; }
    return (neg ? 'منفی ' : '') + parts.join(' و ');
  }

  /**
   * فاکتور A5 — همان چیدمان نمونه‌ی اولیه؛ فاکتور باطل‌شده مهر «باطل شده» دارد. عنوان از نوع سند (kindTitle):
   * کالا / «فاکتور غذای پرسنلی ارسالی به شعبه» / «برآورد ریالی مصرف پرسنلی مرکز» (گیرنده «مرکز»).
   */
  function invoiceHtml(v) {
    var c = esc(cur()), center = v.kind === 'center_consumption';
    return '<div class="inv">' +
      (v.status === 'Cancelled' ? '<div class="void"><span>باطل شده' + (v.cancelReason ? '<small>' + esc(v.cancelReason) + '</small>' : '') + '</span></div>' : '') +
      '<div class="ih"><div class="co"><b>' + esc(PUB.companyName || 'نگین سلامت شمرون') + '</b><span>واحد تولید و توزیع</span></div>' +
      '<div class="ttl">' + esc(kindTitle(v.kind)) + '<small>' + (center ? 'به بهای تمام‌شده (BOM)' : 'حواله‌ی بهای تمام‌شده') + '</small></div>' +
      '<div class="meta"><div><span>شماره:</span><b dir="ltr">' + (v.number ? toFa(v.number) : 'پیش‌نویس') + '</b></div><div><span>تاریخ صدور:</span><b>' + J.isoToJ(v.issueDate) + '</b></div></div></div>' +
      // فاکتور شعبه: روش قیمت‌گذاری، مبنای قیمت، هشدار قیمت و «ناقص» نمی‌آیند (فقط در زیرعنوان کشوی داخلی)
      '<div class="info"><div><em>' + (center ? 'گیرنده:' : 'شعبه گیرنده:') + '</em><b>' + esc(v.branchTitle || '') + '</b></div><div><em>' + (center ? 'تاریخ حواله:' : 'تاریخ ارسال:') + '</em><b>' + J.isoToJ(v.sendDate) + '</b></div>' +
      '<div><em>منبع:</em>' + (v.source === 'transfer' ? 'حواله' : 'دستی') + '</div><div><em>شماره حواله ERP:</em><b dir="ltr">' + (v.erpReferenceNo ? esc(toFa(v.erpReferenceNo)) : '—') + '</b></div></div>' +
      '<table><thead><tr><th style="width:7mm">ردیف</th><th style="width:15mm">کد</th><th>شرح کالا</th><th style="width:13mm">واحد</th><th style="width:14mm">مقدار</th><th style="width:21mm">بهای واحد</th><th style="width:24mm">بهای کل</th></tr></thead>' +
      '<tbody>' + (v.lines || []).map(function (l, i) {
        // فاکتور شعبه: «قیمت دستی» مثل «ناقص» نمی‌آید (علامت داخلی در کشوی پنل: invoiceManualHtml)
        return '<tr><td>' + fa(l.rowNo || i + 1) + '</td><td>' + esc(l.code) + '</td><td>' + esc(l.title) + '</td><td>' + esc(l.unit) + '</td>' +
          '<td class="n">' + fa2(l.qty) + '</td><td class="n">' + money(l.unitPrice) + '</td><td class="n">' + money(l.lineTotal) + '</td></tr>';
      }).join('') + '</tbody>' +
      '<tfoot><tr><td colspan="6">جمع کل (' + c + ')</td><td class="n">' + money(v.total) + '</td></tr></tfoot></table>' +
      '<div class="words">مبلغ به حروف: ' + numToWords(inCur(v.total)) + ' ' + c + '</div>' +
      (invoiceNote(v.note) ? '<div class="note">توضیحات: ' + esc(invoiceNote(v.note)) + '</div>' : '') +
      '<div class="sign"><div>صادرکننده</div><div>' + (v.kind === 'goods' || !v.kind ? 'تحویل‌دهنده (انبار مرکزی)' : 'تحویل‌دهنده (انبار غذای پرسنلی)') + '</div><div>' + (center ? 'تأیید (مرکز)' : 'تحویل‌گیرنده (شعبه)') + '</div></div></div>';
  }
  /** توضیح فاکتور برای شعبه: بدون «سند سپیدار N» (هم‌سو با ExcelExportService.BranchNote) */
  function invoiceNote(n) {
    return String(n || '').replace(/\s*[—–-]?\s*سند\s*سپیدار\s*:?\s*[0-9۰-۹٠-٩]+/g, '').trim().replace(/[—–-]+$/, '').trim();
  }
  /** اندازه‌ی کاغذ چاپ فاکتور (A5 پیش‌فرض یا A4)؛ انتخاب هر کاربر در همین مرورگر می‌ماند. */
  var PAPER_KEY = 'ui.print.paper';
  function paperSize() { try { return localStorage.getItem(PAPER_KEY) === 'A4' ? 'A4' : 'A5'; } catch (e) { return 'A5'; } }
  function setPaperSize(s) { try { localStorage.setItem(PAPER_KEY, s === 'A4' ? 'A4' : 'A5'); } catch (e) { } syncPaperUi(); }
  function paperSelectHtml() { var p = paperSize(); return '<select class="paper-sel" data-paper aria-label="اندازه‌ی کاغذ چاپ"><option value="A5"' + (p === 'A5' ? ' selected' : '') + '>A5</option><option value="A4"' + (p === 'A4' ? ' selected' : '') + '>A4</option></select>'; }
  function syncPaperUi() { var p = paperSize(); $$('[data-paper]').forEach(function (s) { s.value = p; }); $$('[data-paper-lbl]').forEach(function (e) { e.textContent = p; }); }
  document.addEventListener('change', function (e) { if (e.target && e.target.matches && e.target.matches('[data-paper]')) setPaperSize(e.target.value); });
  syncPaperUi();
  /** چاپ فاکتور (A5 یا A4): قواعد چاپ فقط با کلاس body.print-inv و @page تزریقی فعال‌اند و بعد از چاپ (afterprint) پاک می‌شوند. */
  function printInvoice(v) { printDoc(invoiceHtml(v)); }
  /** چاپ یک سند با چیدمان فاکتور (فاکتور و «فاکتور تجمیعی»)، با همان انتخاب A5/A4 */
  function printDoc(html) {
    var size = paperSize();
    $('#print-area').innerHTML = html;
    var st = document.getElementById('inv-page');
    if (!st) { st = document.createElement('style'); st.id = 'inv-page'; document.head.appendChild(st); }
    st.textContent = '@page{size:' + size + ' portrait;margin:0}';
    document.body.classList.toggle('print-a4', size === 'A4');
    document.body.classList.add('print-inv');
    setTimeout(function () { window.print(); }, 120);
  }
  window.addEventListener('afterprint', function () {
    if (!document.body.classList.contains('print-inv')) return;
    document.body.classList.remove('print-inv', 'print-a4');
    $('#print-area').innerHTML = '';
    var st = document.getElementById('inv-page'); if (st) st.remove();
  });
  async function fetchInvoice(id) {
    var r = await App.get('/api/invoices/' + id);
    if (!r.ok) { toast((r.data && r.data.message) || 'فاکتور دریافت نشد.', 1); return null; }
    return r.data;
  }
  async function viewInvoice(id) {
    var v = await fetchInvoice(id); if (!v) return;
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title" dir="ltr" style="text-align:right">' + toFa(v.number) + '</h1>' +
      '<p class="sub">' + kindBadge(v.kind) + ' ' + esc(v.branchTitle) + ' — ' + srcBadge(v) + ' — صادرکننده: ' + esc(v.createdBy) +
      (v.erpStatusDrift ? ' — <span class="warn">حواله در ERP تغییر کرده (' + esc(v.erpStatusDrift) + ')</span>' : '') + (v.status === 'Cancelled' ? ' — باطل‌شده توسط ' + esc(v.cancelledBy || '') + (v.cancelReason ? ' (' + esc(v.cancelReason) + ')' : '') : '') + '</p>' +
      // داخلی (در چاپ و اکسل شعبه نمی‌آید): روش و مبنای قیمت
      '<p class="sub muted">روش: ' + esc(v.methodLabel || methodLabel[v.method] || '') + ' — مبنای قیمت: ' + J.isoToJ(v.priceDate) + (v.priceWarning ? ' — ' + esc(v.priceWarning) : '') + '</p>' + invoiceManualHtml(v) + '</div>' +
      '<div class="page-actions" style="width:auto">' + paperSelectHtml() + '<button class="btn primary" data-dprint="' + v.id + '"><i class="ti ti-printer" aria-hidden="true"></i>چاپ <span data-paper-lbl>' + paperSize() + '</span></button>' +
      '<button class="btn ghost" data-dxls="' + v.id + '" data-dnum="' + esc(v.number || '') + '"><i class="ti ti-file-spreadsheet" aria-hidden="true"></i>خروجی اکسل</button><button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div></div>' +
      '<div style="overflow-x:auto">' + invoiceHtml(v) + '</div>' + invoiceMarkupHtml(v);
    openDrawerShell();
  }
  /** اقلام با «قیمت دستی» (داخلی، فقط کشوی پنل؛ بیرون از invoiceHtml تا در چاپ A5 شعبه نیاید) */
  function invoiceManualHtml(v) {
    var ls = (v.lines || []).filter(function (l) { return l.manualPrice || isManualSrc(l.priceSource); });
    if (!ls.length) return '';
    return '<p class="sub">' + mpTag() + ' داخلی (در چاپ و اکسل شعبه نمی‌آید): ' + ls.map(function (l) {
      return 'ردیف ' + fa(l.rowNo) + ' «' + esc(l.title) + '» (' + (l.priceSource === 'manual_line' ? 'فقط این فاکتور' : 'ذخیره‌شده برای کالا') + ')';
    }).join('، ') + '</p>';
  }
  /** جزئیات داخلی ٪ افزایش (فقط وقتی سرور baseUnitPrice فرستاده: مدیر و مالی). بیرون از invoiceHtml تا هرگز چاپ نشود. */
  function invoiceMarkupHtml(v) {
    var lines = v.lines || [];
    if (!canMarkup() || !lines.length || lines[0].baseUnitPrice === undefined) return '';
    var any = lines.some(function (l) { return Number(l.markupPct) > 0; });
    return '<div class="mk-int"><h2><i class="ti ti-percentage" aria-hidden="true"></i>٪ افزایش قیمت (داخلی — در فاکتور شعبه و چاپ نمی‌آید)</h2>' +
      (any ? '' : '<p class="muted">این فاکتور بدون افزایش قیمت صادر شده است.</p>') +
      '<div class="tbl-wrap"><table><thead><tr><th>#</th><th>کد</th><th>کالا</th><th class="n">مقدار</th><th class="n">بهای واحد پایه</th><th class="n">٪ افزایش</th><th class="n">بهای واحد نهایی</th><th class="n">بهای کل</th></tr></thead><tbody>' +
      lines.map(function (l) {
        return '<tr><td>' + fa(l.rowNo) + '</td><td>' + esc(l.code) + '</td><td>' + esc(l.title) + '</td><td class="n">' + fa2(l.qty) + '</td>' +
          '<td class="n">' + moneyU(l.baseUnitPrice) + '</td><td class="n">' + fa2(l.markupPct) + '٪</td><td class="n">' + moneyU(l.unitPrice) + '</td><td class="n">' + moneyU(l.lineTotal) + '</td></tr>';
      }).join('') + '</tbody></table></div><p class="muted">مبالغ به ' + esc(cur()) + '.</p></div>';
  }
  async function printInvoiceById(id) { var v = await fetchInvoice(id); if (v) printInvoice(v); }
  async function cancelInvoice(id, number, listKey, cjNumber) {
    var L = LISTS[listKey] || LISTS.l;
    var reason = await UI.prompt({
      title: 'ابطال فاکتور ' + toFa(number),
      message: 'فاکتور باطل‌شده با همین شماره در فهرست می‌ماند و ویرایش نمی‌شود.' +
        // هشدار «فاکتور تجمیعی» (ابطال مسدود نمی‌شود)
        // cjNumber = همه‌ی تجمیعی‌های فعال، مثل «TJ-…-001 (روزانه)، TJ-…-004 (هفتگی)»
        (cjNumber ? ' این فاکتور در ' + toFa(cjNumber) + ' تجمیع شده است؛ بعد از لغو، فاکتورهای تجمیعی را لغو و دوباره صادر کنید.' : ''),
      input: { label: 'دلیل ابطال (اختیاری)', value: '', maxlength: 500 }, // InvoiceService.MaxReasonLength
      confirmText: 'ابطال فاکتور', cancelText: 'انصراف', danger: true, icon: 'ban'
    });
    if (reason === null) return;
    var r = await App.post('/api/invoices/' + id + '/cancel', { reason: reason });
    if (!r.ok) { toast((r.data && r.data.message) || 'ابطال ناموفق بود.', 1); listInvoices(L); return; }
    toast('سند ' + toFa(number) + ' باطل شد'); listInvoices(L);
  }

  /* ---------- فهرست اسناد: «فاکتورهای صادرشده» (همه‌ی انواع) و تب «اسناد صادرشده»ی «غذای پرسنلی» ---------- */
  // نام جدا از kindLabel (نوع کالا، بالای فایل) — قبلاً هم‌نام بود و برچسب نوع کالا را در کاردکس و فاکتور دستی خام نشان می‌داد
  var invKindLabel = { goods: 'کالا', staff_meal: 'غذای پرسنلی', center_consumption: 'مصرف مرکز' };
  /** عنوان سند در چاپ A5 (هم‌سو با InvoiceKinds.Title) */
  function kindTitle(k) {
    return k === 'staff_meal' ? 'فاکتور غذای پرسنلی ارسالی به شعبه' : k === 'center_consumption' ? 'برآورد ریالی مصرف پرسنلی مرکز' : 'فاکتور ارسال کالا به شعبه';
  }
  function kindBadge(k) { k = invKindLabel[k] ? k : 'goods'; return '<span class="kind ' + k + '">' + invKindLabel[k] + '</span>'; }
  /** p = پیشوند شناسه‌ها؛ kinds = نوع‌های ثابت این فهرست (کاما) وقتی فیلتر نوع «همه» است */
  var LISTS = {
    l: { p: 'l', kinds: '', seq: 0, xls: 'branch-invoices.xlsx' },
    sd: { p: 'sd', kinds: 'staff_meal,center_consumption', seq: 0, xls: 'staff-meal-documents.xlsx' }
  };
  function lel(L, id) { return document.getElementById(L.p + '-' + id); }
  function invoicesQuery(L) {
    L = L || LISTS.l;
    var f = J.jval(lel(L, 'from')), t = J.jval(lel(L, 'to')), b = lel(L, 'branch').value, s = lel(L, 'status').value, k = lel(L, 'kind').value || L.kinds;
    var p = new URLSearchParams();
    if (f) p.set('from', f); if (t) p.set('to', t); if (b) p.set('branchId', b); if (s) p.set('status', s); if (k) p.set('kind', k);
    return p.toString();
  }
  async function listInvoices(L) {
    L = L && L.p ? L : LISTS.l;
    var seq = ++L.seq, body = lel(L, 'body');
    if (L.p === 'l') listConsolidated(); // «فاکتورهای تجمیعی» با همان فیلترها
    lel(L, 'status-txt').textContent = 'در حال دریافت…';
    UI.skeleton(body, 11, 6);
    var r = await App.get('/api/invoices?' + invoicesQuery(L));
    if (seq !== L.seq) return; // پاسخ قدیمی‌تر از فیلتر جدیدتر؛ نادیده
    if (!r.ok) {
      lel(L, 'status-txt').textContent = '';
      body.removeAttribute('aria-busy');
      body.innerHTML = UI.emptyRow(11, { icon: 'alert-circle', title: 'دریافت فاکتورها ناموفق بود', hint: 'دوباره «نمایش» را بزنید.' });
      return toast((r.data && r.data.message) || 'دریافت فاکتورها ناموفق بود.', 1);
    }
    var rows = r.data.rows || [];
    var canCancel = ME.role === 'Admin' || ME.role === 'Finance';
    var nCancelled = rows.filter(function (x) { return x.status === 'Cancelled'; }).length;
    var part = r.data.truncated ? 'از فاکتورهای نمایش‌داده‌شده' : '';
    var brs = {}, byKind = { goods: 0, staff_meal: 0, center_consumption: 0 };
    rows.forEach(function (x) { if (x.status !== 'Cancelled') { brs[x.branchTitle] = 1; byKind[invKindLabel[x.kind] ? x.kind : 'goods'] += x.total; } });
    var kindHint = ['goods', 'staff_meal', 'center_consumption'].filter(function (k) { return byKind[k]; })
      .map(function (k) { return invKindLabel[k] + ': ' + moneyW(byKind[k]); }).join(' — ');
    UI.kpis(lel(L, 'kpis'), [
      { label: L.p === 'sd' ? 'اسناد' : 'فاکتورها', value: fa(r.data.total), hint: 'در بازه و فیلتر انتخابی', icon: 'file-invoice' },
      { label: L.p === 'sd' ? 'جمع اسناد فعال' : 'جمع فاکتورهای فعال', amount: inCur(r.data.sum), unit: cur(), icon: 'receipt', accent: true, hint: kindHint + (kindHint && part ? ' — ' + part : '') },
      { label: 'باطل‌شده', value: fa(nCancelled), hint: part, icon: 'ban' },
      { label: L.p === 'sd' ? 'گیرندگان' : 'شعب دریافت‌کننده', value: fa(Object.keys(brs).length), hint: 'با سند فعال' + (part ? ' — ' + part : ''), icon: 'building-store' }
    ]);
    invoicesCharts(L, rows, r.data.truncated);
    body.removeAttribute('aria-busy');
    body.innerHTML = rows.map(function (x) {
      var cancelled = x.status === 'Cancelled';
      return '<tr class="' + (cancelled ? 'cancelled' : '') + '"><td dir="ltr" style="text-align:right" class="strike">' + toFa(x.number) + '</td><td>' + J.isoToJ(x.issueDate) + '</td><td>' + J.isoToJ(x.sendDate) + '</td>' +
        '<td>' + esc(x.branchTitle) + '</td><td>' + kindBadge(x.kind) + '</td><td>' + esc(x.methodLabel) + '</td>' +
        '<td>' + srcBadge(x) + (x.erpReferenceNo ? '<div class="muted" dir="ltr" style="text-align:right">' + esc(toFa(x.erpReferenceNo)) + '</div>' : '') +
        (x.erpStatusDrift && !cancelled ? '<div class="warn" title="' + esc(x.erpStatusDrift) + '">حواله در ERP تغییر کرده</div>' : '') +
        (x.priceWarning ? '<div class="muted" title="' + esc(x.priceWarning) + '">⚠ قیمت روز قبل‌تر</div>' : '') + '</td>' +
        '<td class="n">' + fa(x.lineCount) + '</td><td class="n strike">' + moneyU(x.total) + '</td>' +
        '<td><span class="st ' + x.status + '" title="' + esc(cancelled ? ('توسط ' + (x.cancelledBy || '') + (x.cancelReason ? ' — ' + x.cancelReason : '')) : ('صادرکننده: ' + x.createdBy)) + '">' + (cancelled ? 'باطل شده' : 'فعال') + '</span>' + cjBadge(x) + '</td>' +
        '<td><button class="btn ghost sm" data-iview="' + x.id + '"><i class="ti ti-eye" aria-hidden="true"></i>مشاهده</button> <button class="btn ghost sm" data-iprint="' + x.id + '"><i class="ti ti-printer" aria-hidden="true"></i>چاپ</button>' +
        (canCancel && !cancelled ? ' <button class="btn danger sm" data-icancel="' + x.id + '" data-inum="' + esc(x.number) + '" data-ilist="' + L.p + '"' + (cjList(x).length ? ' data-icj="' + esc(cjNumbersText(x)) + '"' : '') + '><i class="ti ti-ban" aria-hidden="true"></i>ابطال</button>' : '') + '</td></tr>';
    }).join('') || UI.emptyRow(11, L.p === 'sd'
      ? { icon: 'file-off', title: 'سندی در این بازه نیست', hint: 'بازه را تغییر دهید یا از تب‌های «ارسال به شعب» و «مصرف پرسنلی مرکز» سند صادر کنید.' }
      : { icon: 'file-off', title: 'فاکتوری در این بازه نیست', hint: ME.role === 'Finance' ? 'بازه‌ی تاریخ یا فیلترها را تغییر دهید.' : 'بازه را تغییر دهید یا از «حواله انتقال و صدور فاکتور» (موارد استثنا: «فاکتور دستی») فاکتور صادر کنید.' });
    lel(L, 'status-txt').textContent = fa(r.data.total) + (L.p === 'sd' ? ' سند — جمع اسناد فعال: ' : ' فاکتور — جمع فاکتورهای فعال: ') + moneyT(r.data.sum) +
      (r.data.truncated ? ' — فقط ' + fa(rows.length) + ' ردیف نمایش داده شد؛ برای همه، خروجی اکسل بگیرید یا بازه را کوچک کنید.' : '');
  }

  /** نشان منبع فاکتور: «حواله» (از حواله‌ی ERP) یا «دستی». */
  function srcBadge(x) {
    return x.source === 'transfer' ? '<span class="src transfer">حواله</span>' : '<span class="src manual">دستی</span>';
  }

  /* ================= «فاکتور تجمیعی»: فاکتورهای یک شعبه و یک نوع در یک روز یا هفته‌ی شمسی (شنبه تا جمعه) در یک سند جدا =================
     فاکتورهای مبدأ فعال و بدون تغییر می‌مانند (فقط نشان «تجمیع‌شده در …»)؛ گزارش‌ها همچنان فقط فاکتورها را می‌شمارند. */
  var CJ = { prev: null, pseq: 0, lseq: 0, viewId: null };
  /** عنوان سند (هم‌سو با ExcelExportService.ConsolidatedTitle) */
  function consolidatedTitle(k) { return k === 'staff_meal' ? 'فاکتور تجمیعی غذای پرسنلی' : 'فاکتور تجمیعی'; }
  function cjPeriodText(from, to) { return from === to ? J.isoToJ(from) : J.isoToJ(from) + ' تا ' + J.isoToJ(to); }
  function cjCanCancel() { return ME.role === 'Admin' || ME.role === 'Finance'; }
  /** نشان ردیف فهرست فاکتورها (افزودنی؛ فاکتور خودش تغییر نمی‌کند) */
  function cjBadge(x) {
    // هر فاکتور تجمیعیِ فعال (روزانه/هفتگی/ماهانه) یک نشان؛ هر کدام فاکتور تجمیعی خودش را باز می‌کند
    return cjList(x).map(function (m) {
      return '<button type="button" class="cj-tag" data-cjview="' + m.id + '" title="مشاهده‌ی فاکتور تجمیعی">تجمیع‌شده در <bdi dir="ltr">' + esc(toFa(m.number)) + '</bdi>' +
        (m.periodLabel ? ' (' + esc(m.periodLabel) + ')' : '') + '</button>';
    }).join(' ');
  }
  /** نشان‌های ردیف پیش‌نمایش: تجمیعیِ هم‌نوع (مانع انتخاب) اول و متمایز؛ span (نه دکمه) تا کلیک، پیش‌نمایش و تیک‌ها را عوض نکند */
  function cjPrevBadges(x) {
    var list = cjList(x).slice().sort(function (a, b) { return (b.id === x.consolidatedId) - (a.id === x.consolidatedId); });
    return list.map(function (m) {
      var block = m.id === x.consolidatedId;
      return '<span class="cj-tag cj-info' + (block ? ' cj-block' : '') + '">تجمیع‌شده در <bdi dir="ltr">' + esc(toFa(m.number)) + '</bdi>' +
        (m.periodLabel ? ' (' + esc(m.periodLabel) + ')' : '') + (block ? ' (مانع)' : '') + '</span>';
    }).join(' ');
  }
  /** همه‌ی فاکتورهای تجمیعیِ فعال یک فاکتور (consolidations؛ پاسخ قدیمی: فقط consolidatedNumber) */
  function cjList(x) {
    if (x.consolidations && x.consolidations.length) return x.consolidations;
    return x.consolidatedNumber ? [{ id: x.consolidatedId, number: x.consolidatedNumber, periodLabel: '' }] : [];
  }
  /** «TJ-…-001 (روزانه)، TJ-…-004 (هفتگی)» برای هشدار ابطال */
  function cjNumbersText(x) {
    return cjList(x).map(function (m) { return m.number + (m.periodLabel ? ' (' + m.periodLabel + ')' : ''); }).join('، ');
  }
  /** چیدمان چاپ فاکتور (A5/A4) با عنوان «فاکتور تجمیعی»، دوره و فهرست شماره‌ی فاکتورهای مبدأ */
  function consolidatedHtml(v) {
    var c = esc(cur()), members = v.members || [];
    return '<div class="inv">' +
      (v.status === 'Cancelled' ? '<div class="void"><span>باطل شده' + (v.cancelReason ? '<small>' + esc(v.cancelReason) + '</small>' : '') + '</span></div>' : '') +
      '<div class="ih"><div class="co"><b>' + esc(PUB.companyName || 'نگین سلامت شمرون') + '</b><span>واحد تولید و توزیع</span></div>' +
      '<div class="ttl">' + esc(consolidatedTitle(v.kind)) + '<small>' + esc(v.periodLabel || '') + ' — ' + fa(v.invoiceCount) + ' فاکتور</small></div>' +
      '<div class="meta"><div><span>شماره:</span><b dir="ltr">' + toFa(v.number) + '</b></div><div><span>تاریخ صدور:</span><b>' + J.isoToJ(v.issueDate) + '</b></div></div></div>' +
      '<div class="info"><div><em>شعبه گیرنده:</em><b>' + esc(v.branchTitle || '') + '</b></div><div><em>دوره:</em><b>' + cjPeriodText(v.periodFrom, v.periodTo) + '</b></div>' +
      '<div><em>نوع:</em>' + esc(v.kindLabel || invKindLabel[v.kind] || '') + '</div><div><em>تعداد فاکتورها:</em><b>' + fa(v.invoiceCount) + '</b></div></div>' +
      '<table><thead><tr><th style="width:7mm">ردیف</th><th style="width:15mm">کد</th><th>شرح کالا</th><th style="width:13mm">واحد</th><th style="width:14mm">مقدار</th><th style="width:21mm">بهای واحد</th><th style="width:24mm">بهای کل</th></tr></thead>' +
      '<tbody>' + (v.lines || []).map(function (l, i) {
        return '<tr><td>' + fa(l.rowNo || i + 1) + '</td><td>' + esc(l.code) + '</td><td>' + esc(l.title) + '</td><td>' + esc(l.unit) + '</td>' +
          '<td class="n">' + fa2(l.qty) + '</td><td class="n">' + money(l.unitPrice) + '</td><td class="n">' + money(l.lineTotal) + '</td></tr>';
      }).join('') + '</tbody>' +
      '<tfoot><tr><td colspan="6">جمع کل (' + c + ')</td><td class="n">' + money(v.total) + '</td></tr></tfoot></table>' +
      '<div class="words">مبلغ به حروف: ' + numToWords(inCur(v.total)) + ' ' + c + '</div>' +
      '<div class="note">فاکتورهای مبدأ: ' + members.map(function (m) { return '<bdi dir="ltr">' + esc(toFa(m.number)) + '</bdi>'; }).join('، ') +
      ((v.warnings || []).length ? '<br>' + v.warnings.map(esc).join('، ') : '') + '</div>' +
      '<div class="sign"><div>صادرکننده</div><div>' + (v.kind === 'staff_meal' ? 'تحویل‌دهنده (انبار غذای پرسنلی)' : 'تحویل‌دهنده (انبار مرکزی)') + '</div><div>تحویل‌گیرنده (شعبه)</div></div></div>';
  }
  async function fetchConsolidated(id) {
    var r = await App.get('/api/consolidated-invoices/' + id);
    if (!r.ok) { toast((r.data && r.data.message) || 'فاکتور تجمیعی دریافت نشد.', 1); return null; }
    return r.data;
  }
  async function printConsolidatedById(id) { var v = await fetchConsolidated(id); if (v) printDoc(consolidatedHtml(v)); }
  async function viewConsolidated(id) { var v = await fetchConsolidated(id); if (v) renderConsolidated(v); }
  function renderConsolidated(v) {
    CJ.viewId = v.id;
    var cancelled = v.status === 'Cancelled';
    var lines = v.lines || [];
    // داخلی (فقط Admin/Finance؛ سرور برای بقیه baseUnitPrice نمی‌فرستد): بهای پایه و ٪ افزایش؛ null = اقلام ادغام‌شده یکسان نبودند
    var mk = canMarkup() && lines.length && lines[0].baseUnitPrice !== undefined
      ? '<div class="mk-int"><h2><i class="ti ti-percentage" aria-hidden="true"></i>٪ افزایش قیمت (داخلی — در چاپ نمی‌آید)</h2><div class="tbl-wrap"><table><thead><tr><th>#</th><th>کد</th><th>کالا</th><th class="n">مقدار</th><th class="n">بهای واحد پایه</th><th class="n">٪ افزایش</th><th class="n">بهای واحد نهایی</th><th class="n">بهای کل</th></tr></thead><tbody>' +
        lines.map(function (l) {
          return '<tr><td>' + fa(l.rowNo) + '</td><td>' + esc(l.code) + '</td><td>' + esc(l.title) + '</td><td class="n">' + fa2(l.qty) + '</td>' +
            '<td class="n">' + (l.baseUnitPrice == null ? '<span class="muted" title="اقلام ادغام‌شده بهای پایه‌ی یکسان نداشتند">متفاوت</span>' : moneyU(l.baseUnitPrice)) + '</td>' +
            '<td class="n">' + (l.markupPct == null ? '<span class="muted">متفاوت</span>' : fa2(l.markupPct) + '٪') + '</td><td class="n">' + moneyU(l.unitPrice) + '</td><td class="n">' + moneyU(l.lineTotal) + '</td></tr>';
        }).join('') + '</tbody></table></div></div>'
      : '';
    var members = '<div class="mk-int"><h2><i class="ti ti-files" aria-hidden="true"></i>فاکتورهای مبدأ (' + fa((v.members || []).length) + ')</h2><div class="tbl-wrap"><table><thead><tr><th>شماره</th><th>تاریخ ارسال</th><th>شماره حواله ERP</th><th class="n">مبلغ</th><th></th></tr></thead><tbody>' +
      (v.members || []).map(function (m) {
        return '<tr class="' + (m.cancelled ? 'cancelled' : '') + '"><td dir="ltr" style="text-align:right">' + esc(toFa(m.number)) + '</td><td>' + J.isoToJ(m.sendDate) + '</td>' +
          '<td dir="ltr" style="text-align:right">' + (m.erpReferenceNo ? esc(toFa(m.erpReferenceNo)) : '—') + '</td><td class="n">' + moneyU(m.total) + '</td>' +
          '<td>' + (m.cancelled ? '<span class="warn">لغو شده</span> ' : '') + '<button type="button" class="btn ghost sm" data-iview="' + m.invoiceId + '">مشاهده</button></td></tr>';
      }).join('') + '</tbody></table></div></div>';
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title" dir="ltr" style="text-align:right">' + toFa(v.number) + '</h1>' +
      '<p class="sub">' + kindBadge(v.kind) + ' ' + esc(consolidatedTitle(v.kind)) + ' ' + esc(v.periodLabel) + ' — ' + esc(v.branchTitle) + ' — ' + cjPeriodText(v.periodFrom, v.periodTo) +
      ' — صادرکننده: ' + esc(v.createdBy) + (cancelled ? ' — باطل‌شده توسط ' + esc(v.cancelledBy || '') + (v.cancelReason ? ' (' + esc(v.cancelReason) + ')' : '') : '') + '</p>' +
      ((v.warnings || []).length ? '<p class="sub warn" role="status"><i class="ti ti-alert-triangle" aria-hidden="true"></i> ' + v.warnings.map(esc).join('، ') + ' — مبالغ فاکتور تجمیعی تغییر نکرده است.</p>' : '') + '</div>' +
      '<div class="page-actions" style="width:auto">' + paperSelectHtml() + '<button class="btn primary" data-cjprint="' + v.id + '"><i class="ti ti-printer" aria-hidden="true"></i>چاپ <span data-paper-lbl>' + paperSize() + '</span></button>' +
      '<button class="btn ghost" data-cjxls="' + v.id + '" data-cjnum="' + esc(v.number) + '"><i class="ti ti-file-spreadsheet" aria-hidden="true"></i>خروجی اکسل</button>' +
      (cjCanCancel() && !cancelled ? '<button class="btn danger" data-cjcancel="' + v.id + '" data-cjnum="' + esc(v.number) + '"><i class="ti ti-ban" aria-hidden="true"></i>ابطال</button>' : '') +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div></div>' +
      '<div style="overflow-x:auto">' + consolidatedHtml(v) + '</div>' + members + mk;
    openDrawerShell();
  }
  async function cancelConsolidated(id, number) {
    var reason = await UI.prompt({
      title: 'ابطال فاکتور تجمیعی ' + toFa(number),
      message: 'فاکتورهای مبدأ تغییر نمی‌کنند و برای فاکتور تجمیعی جدید آزاد می‌شوند. فاکتور تجمیعی باطل‌شده با همین شماره در فهرست می‌ماند.',
      input: { label: 'دلیل ابطال (اختیاری)', value: '', maxlength: 500 },
      confirmText: 'ابطال فاکتور تجمیعی', cancelText: 'انصراف', danger: true, icon: 'ban'
    });
    if (reason === null) return;
    var r = await App.post('/api/consolidated-invoices/' + id + '/cancel', { reason: reason });
    if (!r.ok) toast((r.data && r.data.message) || 'ابطال ناموفق بود.', 1);
    else { toast('فاکتور تجمیعی ' + toFa(number) + ' باطل شد'); if (CJ.viewId === r.data.id && $('#drawer').classList.contains('open')) renderConsolidated(r.data); }
    listInvoices(LISTS.l);
  }

  /** فرم «فاکتور تجمیعی» در کشو: شعبه، نوع، روزانه/هفتگی/ماهانه، تاریخ → پیش‌نمایش با تیک → صدور */
  function openConsolidate() {
    CJ.prev = null; CJ.viewId = null;
    var active = (INV.branches || []).filter(function (b) { return b.isActive; });
    var lb = $('#l-branch').value, lk = $('#l-kind').value;
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title">فاکتور تجمیعی</h1>' +
      '<p class="sub">فاکتورهای فعال یک شعبه و یک نوع در یک روز یا یک هفته (شنبه تا جمعه) در یک فاکتور جمع می‌شوند. فاکتورهای مبدأ تغییر نمی‌کنند و گزارش‌ها همان می‌مانند.</p></div>' +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
      '<div class="filters cj-form">' +
      '<div class="field grow"><label for="cj-branch">شعبه</label><select id="cj-branch"><option value="">— انتخاب شعبه —</option>' +
      active.map(function (b) { return '<option value="' + b.id + '"' + (String(b.id) === lb ? ' selected' : '') + '>' + esc(b.title) + '</option>'; }).join('') + '</select></div>' +
      '<div class="field"><label for="cj-kind">نوع</label><select id="cj-kind"><option value="goods">کالا</option><option value="staff_meal"' + (lk === 'staff_meal' ? ' selected' : '') + '>غذای پرسنلی</option></select></div>' +
      '<div class="field"><label for="cj-period">دوره</label><select id="cj-period"><option value="day">روزانه</option><option value="week">هفتگی (شنبه تا جمعه)</option><option value="month">ماهانه (اول تا آخر ماه)</option></select></div>' +
      '<div class="field"><label for="cj-date">تاریخ ارسال</label><input id="cj-date" class="jdate" autocomplete="off"></div>' +
      '<button class="btn primary" id="cj-preview"><i class="ti ti-eye" aria-hidden="true"></i>پیش‌نمایش</button></div>' +
      '<div id="cj-prev" aria-live="polite"></div>';
    J.setJ($('#cj-date'), PUB.todayTehran || J.todayTehran());
    openDrawerShell();
  }
  function cjForm() {
    var b = $('#cj-branch').value, d = J.jval($('#cj-date'));
    if (!b) { toast('شعبه را انتخاب کنید', 1); return null; }
    if (!d) { toast('تاریخ را به شکل ۱۴۰۵/۰۸/۱۹ وارد کنید', 1); return null; }
    return { branchId: Number(b), kind: $('#cj-kind').value, periodType: $('#cj-period').value, date: d };
  }
  /** q0 = پرس‌وجوی قبلی (بعد از ۴۰۹/پیش‌نمایش کهنه)؛ keep = فقط این شناسه‌ها تیک بخورند (اگر هنوز آزادند)؛ note = پیام سرور بالای جدول */
  async function cjPreview(q0, keep, note) {
    var q = q0 || cjForm(); if (!q) return;
    var seq = ++CJ.pseq, box = $('#cj-prev');
    CJ.prev = null;
    box.innerHTML = '<p class="muted">در حال دریافت فاکتورها…</p>';
    var r = await App.get('/api/consolidated-invoices/preview?branchId=' + q.branchId + '&kind=' + q.kind + '&periodType=' + q.periodType + '&date=' + q.date);
    if (seq !== CJ.pseq || !$('#cj-prev')) return;
    if (!r.ok) { box.innerHTML = '<p class="warn">' + esc((r.data && r.data.message) || 'پیش‌نمایش ناموفق بود.') + '</p>'; return; }
    var p = r.data; CJ.prev = { q: q, data: p };
    var head = (note ? '<p class="warn" role="alert">' + esc(note) + '</p>' : '') +
      '<p class="sub"><b>' + esc(p.branchTitle) + '</b> — ' + esc(p.kindLabel) + ' — ' + esc(p.periodLabel) + ': ' + cjPeriodText(p.from, p.to) + '</p>';
    if (!p.freeCount) {
      box.innerHTML = head + '<div class="empty-note"><i class="ti ti-file-off" aria-hidden="true"></i> فاکتوری برای تجمیع نیست' +
        (p.invoices.length ? ' (همه‌ی ' + fa(p.invoices.length) + ' فاکتور این دوره قبلاً تجمیع شده‌اند)' : '') + '.</div>' + cjPrevTable(p);
      return;
    }
    box.innerHTML = head + cjPrevTable(p) +
      '<div class="cj-foot"><span id="cj-sum" role="status"></span><button class="btn primary" id="cj-issue"><i class="ti ti-files" aria-hidden="true"></i>صدور فاکتور تجمیعی</button></div>';
    // بعد از ۴۰۹: تیک فقط برای فاکتورهایی که کاربر قبلاً انتخاب کرده بود و هنوز آزادند (برداشته‌ها دوباره انتخاب نمی‌شوند)
    if (keep) $$('#cj-prev input[data-cjinv]').forEach(function (c) { c.checked = keep.indexOf(Number(c.value)) >= 0; });
    cjSum();
  }
  function cjPrevTable(p) {
    if (!p.invoices.length) return '';
    return '<div class="tbl-wrap"><table class="cj-prev"><thead><tr><th><span class="sr-only">انتخاب</span></th><th>شماره</th><th>تاریخ ارسال</th><th>منبع</th><th class="n">اقلام</th><th class="n">مبلغ</th></tr></thead><tbody>' +
      p.invoices.map(function (x) {
        var free = x.selectable;
        return '<tr class="' + (free ? '' : 'cj-taken') + '"><td>' + (free
          ? '<input type="checkbox" data-cjinv value="' + x.id + '" checked aria-label="انتخاب فاکتور ' + esc(toFa(x.number)) + '">'
          : '<input type="checkbox" disabled aria-label="تجمیع‌شده">') + '</td>' +
          // فقط تجمیعیِ هم‌نوع ردیف را خاکستری می‌کند؛ تجمیعی‌های نوع دیگر (مثلاً روزانه در پیش‌نمایش هفتگی) فقط نشان اطلاع‌اند
          '<td dir="ltr" style="text-align:right">' + esc(toFa(x.number)) + (cjList(x).length ? '<div dir="rtl">' + cjPrevBadges(x) + '</div>' : '') + '</td>' +
          '<td>' + J.isoToJ(x.sendDate) + '</td><td>' + srcBadge(x) + '</td><td class="n">' + fa(x.lineCount) + '</td><td class="n">' + moneyU(x.total) + '</td></tr>';
      }).join('') + '</tbody></table></div>';
  }
  function cjChecked() { return $$('#cj-prev input[data-cjinv]:checked').map(function (c) { return Number(c.value); }); }
  function cjSum() {
    var el = $('#cj-sum'); if (!el || !CJ.prev) return;
    var ids = cjChecked(), total = CJ.prev.data.invoices.filter(function (x) { return ids.indexOf(x.id) >= 0; }).reduce(function (s, x) { return s + x.total; }, 0);
    el.textContent = fa(ids.length) + ' فاکتور انتخاب شد — جمع: ' + moneyT(total);
    $('#cj-issue').disabled = !ids.length;
  }
  async function cjIssue() {
    if (!CJ.prev) return;
    var ids = cjChecked();
    if (!ids.length) return toast('فاکتوری برای تجمیع نیست', 1);
    var btn = $('#cj-issue'); btn.disabled = true;
    var pq = CJ.prev.q, body = Object.assign({}, pq, { invoiceIds: ids });
    var r = await App.post('/api/consolidated-invoices', body);
    if (!r.ok) {
      btn.disabled = false;
      var msg = (r.data && r.data.message) || 'صدور فاکتور تجمیعی ناموفق بود.';
      toast(msg, 1);
      // فاکتوری هم‌زمان تجمیع/باطل شد (۴۰۹) یا پیش‌نمایش کهنه است (۴۰۰): همان پرس‌وجوی قبلی، با تیک‌های قبلی
      if ((r.status === 409 || (r.status === 400 && msg.indexOf('پیش‌نمایش') >= 0)) && $('#cj-prev')) cjPreview(pq, ids, msg);
      return;
    }
    toast('فاکتور تجمیعی ' + toFa(r.data.number) + ' صادر شد');
    renderConsolidated(r.data);
    listInvoices(LISTS.l);
  }

  /** فهرست «فاکتورهای تجمیعی» زیر فاکتورهای صادرشده (همان فیلترهای بازه، شعبه، وضعیت و نوع؛ دوره‌ی هم‌پوشان با بازه) */
  async function listConsolidated() {
    var body = $('#cj-body'); if (!body) return;
    var seq = ++CJ.lseq, k = $('#l-kind').value;
    var p = new URLSearchParams(), f = J.jval($('#l-from')), t = J.jval($('#l-to')), b = $('#l-branch').value, s = $('#l-status').value;
    if (f) p.set('from', f); if (t) p.set('to', t); if (b) p.set('branchId', b); if (s) p.set('status', s);
    if (k === 'center_consumption') { body.innerHTML = UI.emptyRow(9, { icon: 'file-off', title: 'برآورد مصرف مرکز فاکتور تجمیعی ندارد' }); $('#cj-status-txt').textContent = ''; return; }
    if (k) p.set('kind', k);
    $('#cj-status-txt').textContent = 'در حال دریافت…';
    var r = await App.get('/api/consolidated-invoices?' + p.toString());
    if (seq !== CJ.lseq) return;
    if (!r.ok) { $('#cj-status-txt').textContent = ''; body.innerHTML = UI.emptyRow(9, { icon: 'alert-circle', title: 'دریافت فاکتورهای تجمیعی ناموفق بود' }); return; }
    var rows = r.data.rows || [], canCancel = cjCanCancel();
    body.innerHTML = rows.map(function (x) {
      var cancelled = x.status === 'Cancelled';
      return '<tr class="' + (cancelled ? 'cancelled' : '') + '"><td dir="ltr" style="text-align:right" class="strike">' + toFa(x.number) + '</td><td>' + J.isoToJ(x.issueDate) + '</td>' +
        '<td>' + esc(x.periodLabel) + '<div class="muted">' + cjPeriodText(x.periodFrom, x.periodTo) + '</div></td><td>' + esc(x.branchTitle) + '</td><td>' + kindBadge(x.kind) + '</td>' +
        '<td class="n">' + fa(x.invoiceCount) + '</td><td class="n strike">' + moneyU(x.total) + '</td>' +
        '<td><span class="st ' + x.status + '" title="' + esc(cancelled ? ('توسط ' + (x.cancelledBy || '') + (x.cancelReason ? ' — ' + x.cancelReason : '')) : ('صادرکننده: ' + x.createdBy)) + '">' + (cancelled ? 'باطل شده' : 'فعال') + '</span></td>' +
        '<td><button class="btn ghost sm" data-cjview="' + x.id + '"><i class="ti ti-eye" aria-hidden="true"></i>مشاهده</button> <button class="btn ghost sm" data-cjprint="' + x.id + '"><i class="ti ti-printer" aria-hidden="true"></i>چاپ</button>' +
        ' <button class="btn ghost sm" data-cjxls="' + x.id + '" data-cjnum="' + esc(x.number) + '"><i class="ti ti-file-spreadsheet" aria-hidden="true"></i>اکسل</button>' +
        (canCancel && !cancelled ? ' <button class="btn danger sm" data-cjcancel="' + x.id + '" data-cjnum="' + esc(x.number) + '"><i class="ti ti-ban" aria-hidden="true"></i>ابطال</button>' : '') + '</td></tr>';
    }).join('') || UI.emptyRow(9, { icon: 'file-off', title: 'فاکتور تجمیعی‌ای در این بازه نیست', hint: 'با دکمه‌ی «فاکتور تجمیعی» بالای صفحه، فاکتورهای یک روز یا یک هفته را جمع کنید.' });
    $('#cj-status-txt').textContent = fa(r.data.total) + ' فاکتور تجمیعی' + (r.data.truncated ? ' — فقط ' + fa(rows.length) + ' ردیف نمایش داده شد' : '');
  }

  /* ================= حواله‌های ERP: «حواله انتقال و صدور فاکتور» (کالا) و «غذای پرسنلی» (ارسال به شعب، مصرف مرکز) =================
     هر صفحه/تب یک شیء P با پیشوند شناسه‌های خودش؛ داده و انتخاب‌ها جدا، کشوی اقلام و ٪ افزایش مشترک. */
  var trStateLabel = { pending: 'در انتظار', blocked: 'مسدود', issued: 'صادرشده', internal: 'انبار داخلی — بدون فاکتور', cancelled: 'باطل‌شده' };
  function TrPage(p, kind) {
    var center = kind === 'center_consumption';
    return {
      p: p, kind: kind, center: center, data: null, seq: 0, inited: false, busy: false,
      el: function (id) { return document.getElementById(p + '-' + id); },
      doc: center ? 'برآورد' : 'فاکتور', verb: center ? 'ثبت برآورد' : 'صدور',
      src: kind === 'goods' ? 'انبار مرکزی' : 'انبار غذای پرسنلی'
    };
  }
  var TRP = { t: TrPage('t', 'goods'), sm: TrPage('sm', 'staff_meal'), cc: TrPage('cc', 'center_consumption') };
  function stLabel(P, s) { return P.center && s === 'issued' ? 'ثبت‌شده' : trStateLabel[s]; }

  function openTransfers(P) {
    P = P || TRP.t;
    if (!P.inited) {
      P.inited = true;
      var r = J.jRange('month'); J.setJ(P.el('from'), r[0]); J.setJ(P.el('to'), r[1]);
      P.el('method').value = PUB.transferInvoiceMethod || 'avg';
    }
    loadTransfers(P);
  }
  function trRange(P) {
    var f = J.jval(P.el('from')), t = J.jval(P.el('to'));
    if (!f || !t) { toast('بازه‌ی تاریخ را به شکل ۱۴۰۵/۰۷/۱۱ وارد کنید', 1); return null; }
    return { from: f, to: t, method: P.el('method').value };
  }
  async function loadTransfers(P) {
    P = P || TRP.t;
    var q = trRange(P); if (!q) return;
    var seq = ++P.seq;
    P.data = null; trButtons(P);
    UI.status(P.el('status'), 'در حال خواندن حواله‌های ' + P.src + ' از ERP و پیش‌نمایش قیمت…');
    UI.skeleton(P.el('body'), 9, 5);
    if (P.center) loadCenterMonthly(P);
    var r = await App.get('/api/transfers?kind=' + P.kind + '&from=' + q.from + '&to=' + q.to + '&method=' + q.method);
    if (seq !== P.seq) return;
    P.el('body').removeAttribute('aria-busy');
    if (!r.ok) {
      var m = (r.data && r.data.message) || 'دریافت حواله‌ها ناموفق بود.';
      UI.status(P.el('status'), m, 'err');
      P.el('body').innerHTML = UI.emptyRow(9, { icon: 'alert-circle', title: 'دریافت حواله‌ها ناموفق بود', hint: 'اتصال ERP و ' + P.src + ' را بررسی و دوباره «نمایش» را بزنید.' });
      trKpis(P, null); transfersCharts(P);
      return toast(m, 1);
    }
    P.data = r.data;
    if (r.data.disabled) {
      // نوع خاموش در تنظیمات: پیام روشن، بدون خواندن ERP
      UI.status(P.el('status'), r.data.disabled + (ME.role === 'Admin' ? ' (تنظیمات و اتصال ← ذخیره‌ی خودکار شبانه)' : ' به مدیر سیستم اطلاع دهید.'), 'err');
      P.el('body').innerHTML = UI.emptyRow(9, { icon: 'settings', title: 'این بخش در تنظیمات خاموش است', hint: r.data.disabled });
      trKpis(P, trView(P)); transfersCharts(P); trButtons(P);
      return;
    }
    UI.status(P.el('status'), P.src + ': ' + (r.data.facilityTitle || '—') + (P.kind !== 'goods' && r.data.purposeTitle ? ' — هدف حواله: ' + r.data.purposeTitle : '') +
      ' — ' + J.isoToJ(r.data.from) + ' تا ' + J.isoToJ(r.data.to) + ' — روش: ' + methodLabel[r.data.method]);
    trBranchOptions(P);
    trRefresh(P);
  }
  /* فیلتر شعبه / مقصد: فقط سمت مرورگر روی داده‌ی خوانده‌شده (بدون خواندن دوباره از ERP) */
  function trDestKey(x) { return x.branchId ? 'b' + x.branchId : 'd' + (x.destinationFacilityId || x.destinationTitle || ''); }
  function trBranchOptions(P) {
    var sel = P.el('branch'); if (!sel) return;
    var keep = sel.value, seen = {};
    (P.data.rows || []).forEach(function (x) {
      var k = trDestKey(x);
      if (!seen[k]) seen[k] = (x.branchTitle || x.destinationTitle || '—') + (x.state === 'internal' ? ' (داخلی)' : '');
    });
    var keys = Object.keys(seen).sort(function (a, b) { return seen[a].localeCompare(seen[b], 'fa'); });
    sel.innerHTML = '<option value="">همه شعب</option>' + keys.map(function (k) { return '<option value="' + esc(k) + '">' + esc(seen[k]) + '</option>'; }).join('');
    sel.value = seen[keep] ? keep : '';
  }
  /** داده‌ی دیده‌شده: همه، یا فقط حواله‌های شعبه‌ی انتخاب‌شده با شمارش‌های همان شعبه */
  function trView(P) {
    var d = P.data, sel = P.el('branch'), k = sel ? sel.value : '';
    if (!d || !k) return d;
    var rows = (d.rows || []).filter(function (x) { return trDestKey(x) === k; });
    var n = function (s) { return rows.filter(function (x) { return x.state === s; }).length; };
    return Object.assign({}, d, {
      rows: rows, pending: n('pending'), blocked: n('blocked'), issued: n('issued'), internal: n('internal'), cancelled: n('cancelled'),
      pendingTotal: rows.filter(function (x) { return x.state === 'pending'; }).reduce(function (a, x) { return a + (x.total || 0); }, 0)
    });
  }
  function trRefresh(P) {
    var v = trView(P); if (!v) return;
    trKpis(P, v);
    transfersCharts(P);
    renderTransfers(P);
  }
  function trKpis(P, d) {
    if (P.center) return ccKpis(P, d);
    if (!d) return UI.kpis(P.el('kpis'), []);
    UI.kpis(P.el('kpis'), [
      { label: 'در انتظار صدور', value: fa(d.pending), hint: 'جمع پیش‌نمایش: ' + moneyT(pendingTotal(d)), icon: 'clock', accent: true },
      { label: 'مسدود', value: fa(d.blocked), hint: P.kind === 'staff_meal' ? 'معمولاً غذای بدون BOM — دلیل در «توضیح»' : 'دلیل در ستون «توضیح»', icon: 'alert-triangle' },
      { label: 'صادرشده', value: fa(d.issued), hint: d.cancelled ? 'باطل‌شده (صدور دستی): ' + fa(d.cancelled) : '', icon: 'circle-check' },
      { label: 'انبار داخلی', value: fa(d.internal), hint: 'بدون فاکتور', icon: 'building-warehouse' }
    ]);
  }
  /** «مصرف پرسنلی مرکز»: تعداد و جمع ریالی برآوردهای ثبت‌شده‌ی این ماه + در انتظار ثبت */
  function ccKpis(P, d) {
    var m = P.month, cm = m && m.current;
    UI.kpis(P.el('kpis'), [
      { label: 'برآوردهای این ماه', value: cm ? fa(cm.count) : '—', unit: 'سند', hint: 'ثبت‌شده و فعال — ماه جاری', icon: 'file-invoice' },
      { label: 'جمع ریالی این ماه', amount: cm ? inCur(cm.total) : null, value: cm ? null : '—', unit: cur(), hint: 'برآورد ریالی مصرف پرسنلی مرکز', icon: 'receipt', accent: true },
      { label: 'در انتظار ثبت', value: d ? fa(d.pending) : '—', hint: d ? 'جمع پیش‌نمایش: ' + moneyT(pendingTotal(d)) : '', icon: 'clock' },
      { label: 'مسدود', value: d ? fa(d.blocked) : '—', hint: 'غذای بدون قیمت (BOM) — دلیل در «توضیح»', icon: 'alert-triangle' }
    ]);
  }
  /** برآوردهای فعال سال جاری برای KPI و نمودار ماهانه (از فهرست اسناد؛ بدون ERP) */
  async function loadCenterMonthly(P) {
    var y = J.jRange('year'), mo = J.jRange('month');
    var r = await App.get('/api/invoices?kind=center_consumption&status=Active&from=' + y[0] + '&to=' + y[1]);
    if (!r.ok) { P.month = null; ccKpis(P, trView(P)); centerMonthChart(P); return; }
    var by = {}, cur0 = { count: 0, total: 0 };
    (r.data.rows || []).forEach(function (x) {
      var key = J.isoToJ(x.sendDate).slice(0, 7);
      by[key] = (by[key] || 0) + x.total;
      if (x.sendDate >= mo[0] && x.sendDate <= mo[1]) { cur0.count++; cur0.total += x.total; }
    });
    P.month = { by: by, current: cur0 };
    ccKpis(P, trView(P)); centerMonthChart(P);
  }
  function centerMonthChart(P) {
    var host = P.el('ch-month'), by = P.month ? P.month.by : {};
    var keys = Object.keys(by).sort();
    UI.bars(host, { items: keys.map(function (k) { return { label: toFa(k), value: inCur(by[k]) }; }),
      fmt: function (v) { return UI.shortNum(v, cur()); }, fmtFull: function (v) { return fa(v) + ' ' + cur(); }, ariaLabel: 'جمع ریالی ماهانه‌ی مصرف پرسنلی مرکز',
      empty: { icon: 'chart-bar', title: P.month ? 'هنوز برآوردی ثبت نشده' : 'دریافت برآوردها ناموفق بود', hint: 'برآوردهای ثبت‌شده‌ی فعال سال جاری اینجا جمع می‌شوند.' } });
  }
  /** دکمه‌ی کشوی اقلام؛ برای مدیر و مالی روی حواله‌ی قابل صدور = اقلام و ٪ افزایش */
  function trLinesBtn(x, P) {
    var mk = rowMarkup(x) && trIssuable(x);
    return '<button class="btn ghost sm" data-trview="' + x.issuanceId + '" data-pg="' + P.p + '"><i class="ti ti-' + (mk ? 'percentage' : 'list-details') + '" aria-hidden="true"></i>' + (mk ? 'اقلام و ٪ افزایش' : 'اقلام') + '</button>';
  }
  /** ستون «توضیح» یک حواله (دلیل مسدودی، شماره سند، هشدار قیمت، …). */
  function trNote(x, P) {
    var note = '';
    if (x.state === 'blocked') {
      note = (x.reasons || []).map(function (m) { return '<div class="warn">' + esc(m) + '</div>'; }).join('');
      // فقط قیمت ندارد: «افزودن قیمت» در کشوی اقلام (فقط این فاکتور / ذخیره برای کالا)
      if (x.priceMissingOnly && x.lines && x.lines.length)
        note += trCovered(x) ? '<div>' + mpTag('manual_line') + ' همه‌ی اقلام بدون قیمت، قیمت دستی گرفتند؛ قابل ' + P.verb + ' است.</div>'
          : '<button class="btn sm" data-trview="' + x.issuanceId + '" data-pg="' + P.p + '"><i class="ti ti-edit-circle" aria-hidden="true"></i>افزودن قیمت</button>';
    }
    else if (x.state === 'issued') note = P.doc + ' <b dir="ltr">' + esc(toFa(x.invoiceNumber || '')) + '</b>' + (x.erpStatusDrift ? '<div class="warn">حواله در ERP تغییر کرده (' + esc(x.erpStatusDrift) + ')</div>' : '');
    else if (x.state === 'internal') note = '<span class="muted">انتقال داخلی؛ فاکتور صادر نمی‌شود.</span>';
    else if (x.state === 'cancelled') note = P.doc + ' <b dir="ltr">' + esc(toFa(x.cancelledInvoiceNumber || '')) + '</b> باطل شده؛ ' + P.verb + ' خودکار نمی‌شود. برای ' + P.verb + ' دوباره انتخابش کنید.';
    if (x.state === 'blocked' && x.cancelledInvoiceNumber) note += '<div class="muted">' + P.doc + ' قبلی ' + esc(toFa(x.cancelledInvoiceNumber)) + ' باطل شده است.</div>';
    if (x.priceWarning && x.state !== 'internal') note += '<div class="pwt">' + esc(x.priceWarning) + '</div>';
    (x.warnings || []).forEach(function (w) { note += '<div class="pwt">' + esc(w) + '</div>'; });
    if (x.incomplete) note += '<span class="inc-tag">ناقص</span>';
    if (x.state !== 'blocked' && (x.lines || []).some(function (l) { return isManualSrc(trLineSrc(x, l)); })) note += mpTag();
    return note;
  }
  /** «صدور» / «ثبت» تکی روی همان ردیف؛ همان قاعده‌ی تیک (در انتظار، یا باطل‌شده برای صدور دوباره) */
  function trIssueBtn(x, P) {
    if (!trIssuable(x)) return '';
    var re = x.state === 'cancelled';
    return '<button class="btn ' + (re ? '' : 'primary ') + 'sm" data-trissue="' + x.issuanceId + '" data-pg="' + P.p + '"' + (P.busy ? ' disabled' : '') +
      ' aria-label="' + esc((re ? P.verb + ' دوباره‌ی ' + P.doc + ' حواله ' : P.verb + ' ' + P.doc + ' حواله ') + toFa(x.referenceNo)) + '"><i class="ti ti-' + (P.center ? 'calculator' : 'file-invoice') + '" aria-hidden="true"></i>' + (P.center ? 'ثبت' : 'صدور') + '</button> ';
  }
  function trRowHtml(x, P) {
    var note = trNote(x, P);
    var dest = x.branchTitle ? esc(x.branchTitle) + (!P.center && x.destinationTitle && x.destinationTitle !== x.branchTitle ? '<div class="muted">' + esc(x.destinationTitle) + '</div>' : '') : esc(x.destinationTitle);
    return '<tr data-tr="' + x.issuanceId + '" class="tr-' + x.state + '">' +
      '<td class="ck">' + (trIssuable(x) ? '<input type="checkbox" data-trck="' + x.issuanceId + '" aria-label="انتخاب حواله ' + esc(x.referenceNo) + '">' : '') + '</td>' +
      '<td data-ref dir="ltr" style="text-align:right">' + esc(toFa(x.referenceNo)) + '</td><td>' + (x.date ? J.isoToJ(x.date) : '—') + '</td><td>' + dest + '</td>' +
      '<td class="n">' + (x.lineCount ? fa(x.lineCount) : '—') + '</td><td class="n" data-tot="' + x.issuanceId + '">' + trTotalCell(x) + '</td>' +
      '<td>' + (trCovered(x) ? '<span class="tst pending">آماده با قیمت دستی</span>' : '<span class="tst ' + x.state + '">' + stLabel(P, x.state) + '</span>') + '</td><td class="tnote">' + note + '</td>' +
      '<td class="tr-act">' + (x.invoiceId ? '<button class="btn ghost sm" data-iview="' + x.invoiceId + '"><i class="ti ti-eye" aria-hidden="true"></i>' + P.doc + '</button>'
        : trIssueBtn(x, P) + (x.lines && x.lines.length ? trLinesBtn(x, P) : '')) + '</td></tr>';
  }
  function renderTransfers(P) {
    P = P || TRP.t;
    var d = trView(P); if (!d) return;
    if (d.disabled) return;
    var st = P.el('state').value;
    var rows = (d.rows || []).filter(function (x) { return !st || x.state === st; });
    P.el('all').checked = false;
    P.el('body').innerHTML = rows.map(function (x) { return trRowHtml(x, P); }).join('') || UI.emptyRow(9, st
      ? { icon: 'filter', title: 'حواله‌ای با این وضعیت نیست', hint: 'وضعیت دیگری را انتخاب کنید.' }
      : { icon: P.center ? 'tools-kitchen-2' : 'truck-delivery', title: P.center ? 'در این بازه حواله‌ی «ملزومات مصرفی» تأییدشده‌ای نیست' : 'در این بازه حواله‌ی انتقالِ تأییدشده‌ای نیست', hint: 'بازه‌ی تاریخ را تغییر دهید.' });
    P.el('status-txt').textContent = fa(rows.length) + ' حواله';
    // جستجوی فعلی روی ردیف‌های تازه دوباره اعمال شود
    P.el('q').dispatchEvent(new Event('input'));
    trButtons(P);
  }
  /** فقط ردیف‌های دیده‌شده (پنهان‌نشده با جستجو) و تیک‌خورده صادر می‌شوند. */
  function trSelected(P) {
    return $$('#' + P.p + '-body input[data-trck]:checked').filter(function (c) { return !c.closest('tr').hidden; }).map(function (c) { return Number(c.dataset.trck); });
  }
  function trButtons(P) {
    P = P || TRP.t;
    var can = !!P.data && !P.data.disabled && !P.busy;
    P.el('issue').disabled = !can || !trSelected(P).length;
    P.el('issueall').disabled = !can || !(P.data && trView(P).pending);
    $$('#' + P.p + '-body [data-trissue]').forEach(function (b) { b.disabled = !can; });
    if (P.el('xls')) P.el('xls').disabled = !P.data || !!P.data.disabled || !!P.xbusy;
    mkbRender(P);
  }
  /** «خروجی اکسل» تب حواله‌ها: همان داده‌ی نمایش‌داده‌شده (بازه و روش آخرین «نمایش»، فیلتر شعبه/مقصد، وضعیت، جستجو). فقط خواندن. */
  async function trExport(P) {
    var d = P.data; if (!d || d.disabled || P.xbusy) return;
    var p = new URLSearchParams({ kind: P.kind, from: d.from, to: d.to, method: d.method });
    var st = P.el('state').value; if (st) p.set('state', st);
    var sel = P.el('branch'), key = sel ? sel.value : '';
    if (key.charAt(0) === 'b') p.set('branchId', key.slice(1)); else if (key.charAt(0) === 'd' && key.length > 1) p.set('dest', key.slice(1));
    var q = (P.el('q').value || '').trim(); if (q) p.set('q', q);
    var name = (P.kind === 'staff_meal' ? 'staff-meal-transfers-' : P.center ? 'center-consumption-' : 'transfers-') + d.from + '-' + d.to + '.xlsx';
    P.xbusy = true; trButtons(P);
    var b = P.el('xls'); b.setAttribute('aria-busy', 'true');
    try { await App.download('/api/transfers/excel?' + p.toString(), name); }
    finally { P.xbusy = false; b.removeAttribute('aria-busy'); trButtons(P); }
  }
  /** دانلود اکسل با غیرفعال‌کردن همان دکمه تا پایان دریافت */
  async function busyDownload(btn, path, name) {
    if (btn && btn.disabled) return;
    if (btn) { btn.disabled = true; btn.setAttribute('aria-busy', 'true'); }
    try { await App.download(path, name); }
    finally { if (btn) { btn.disabled = false; btn.removeAttribute('aria-busy'); } }
  }
  function trViewLines(P, id) {
    var src = P.data;
    var x = ((src && src.rows) || []).find(function (r) { return r.issuanceId === Number(id); }); if (!x) return;
    // مدیر و مالی روی حواله‌ی قابل صدور (نه برآورد مصرف مرکز): ستون «٪ افزایش» هر قلم + «اعمال به همه» (جمع‌ها زنده)
    var mk = rowMarkup(x) && trIssuable(x);
    // قیمت دستی: حواله‌ی قابل صدور، یا مسدودی که فقط قیمت ندارد
    var mpOk = !x.invoiceId && (trIssuable(x) || (x.state === 'blocked' && x.priceMissingOnly));
    MKD.id = mk ? x.issuanceId : null; MKD.src = mk ? src : null; MKD.page = P;
    var m = MK[x.issuanceId];
    var allVal = m && m.all != null ? m.all : defMarkup();
    var tot = 0;
    $('#drawer-in').innerHTML = '<div class="d-head"><div><h1 id="d-title" dir="ltr" style="text-align:right">' + esc(toFa(x.referenceNo)) + '</h1>' +
      '<p class="sub">' + kindBadge(x.type) + ' ' + esc(x.branchTitle || x.destinationTitle) + ' — ' + (x.date ? J.isoToJ(x.date) : '') + ' — مبنای قیمت: ' + (x.priceDate ? J.isoToJ(x.priceDate) : '—') + ' — ' + methodLabel[src.method] + '</p></div>' +
      '<button class="btn" id="dclose"><i class="ti ti-x" aria-hidden="true"></i>بستن</button></div>' +
      (mk ? '<div class="mk-bar"><div class="field"><label for="mk-all">٪ افزایش همه‌ی اقلام</label><input id="mk-all" class="mk-in" type="number" min="0" max="1000" step="0.01" inputmode="decimal" dir="ltr" value="' + allVal + '"></div>' +
        '<button type="button" class="btn sm" id="mk-apply"><i class="ti ti-percentage" aria-hidden="true"></i>اعمال به همه</button>' +
        '<p class="hint">پیش‌فرض: ' + fa2(defMarkup()) + '٪. درصد هر قلم بر «اعمال به همه» مقدم است. داخلی: فاکتور شعبه و چاپ A5 فقط بهای واحد نهایی را نشان می‌دهند. «صدور همه» با درصد پیش‌فرض صادر می‌کند.</p></div>' : '') +
      '<div class="tbl-wrap"><table><thead><tr><th>#</th><th>کالا</th><th class="n">مقدار حواله</th><th class="n">مقدار (واحد قیمت)</th>' +
      (mk ? '<th class="n">بهای واحد پایه</th><th class="n">٪ افزایش</th><th class="n">بهای واحد نهایی</th>' : '<th class="n">بهای واحد</th>') +
      '<th class="n">بهای کل</th><th></th></tr></thead><tbody>' +
      x.lines.map(function (l) {
        var base = trBase(x, l), src = trLineSrc(x, l), ovr = src === 'manual_line' && l.priceSource !== 'manual_line';
        var pct = mk ? mkLinePct(x.issuanceId, l.pfaId) : 0;
        var p = mk ? mkPrice(base, pct) : base;
        var t = p == null || l.qty == null ? null : (mk || ovr ? Math.round(p * l.qty) : l.lineTotal);
        if (t != null) tot += t;
        // «افزودن قیمت»: قلم بدون قیمت (فقط وقتی تنها مشکلش قیمت است) یا قلم قیمت‌دار حواله‌ی قابل صدور (جایگزینی قیمت محاسبه‌شده)
        var canMp = mpOk && (l.priceMissing || (l.unitPrice != null && trIssuable(x)));
        return '<tr data-mkrow="' + l.pfaId + '"><td>' + fa(l.rowNo) + '</td><td>' + esc(l.title) + (l.incomplete && !ovr ? '<span class="inc-tag">ناقص</span>' : '') + (isManualSrc(src) ? mpTag(src) : '') + '</td>' +
          '<td class="n">' + (l.erpQty == null ? '' : fa2(l.erpQty) + ' ') + esc(l.erpUnit) + '</td><td class="n">' + (l.qty == null ? '—' : fa2(l.qty) + ' ' + esc(l.unit)) + '</td>' +
          (mk ? '<td class="n">' + moneyU(base) + '</td><td class="n"><input class="mk-in" data-mkline="' + l.pfaId + '" type="number" min="0" max="1000" step="0.01" inputmode="decimal" dir="ltr" value="' + pct + '" aria-label="٪ افزایش ' + esc(l.title) + '"></td>' : '') +
          '<td class="n" data-mkp>' + moneyU(p) + '</td><td class="n" data-mkt>' + moneyU(t) + '</td><td>' +
          (l.reason && !(l.priceMissing && base != null) ? '<span class="warn">' + esc(l.reason) + '</span>' : '') +
          (canMp ? ' <button class="btn ' + (l.priceMissing && base == null ? 'primary ' : 'ghost ') + 'sm" data-trmp="' + l.pfaId + '" data-trid="' + x.issuanceId + '" data-pg="' + P.p + '"><i class="ti ti-edit-circle" aria-hidden="true"></i>' + (base == null ? 'افزودن قیمت' : 'قیمت دستی') + '</button>' : '') + '</td></tr>';
      }).join('') + '</tbody>' +
      (mk ? '<tfoot><tr><td colspan="7" style="font-weight:700">جمع (با ٪ افزایش)</td><td class="n" id="mk-dtotal" style="font-weight:800">' + moneyU(tot) + '</td><td></td></tr></tfoot>' : '') +
      '</table></div>' +
      (x.priceWarning ? '<p class="pwt">' + esc(x.priceWarning) + '</p>' : '') +
      '<p class="muted">پیش‌نمایش است؛ قیمت و جمع نهایی هنگام ' + P.verb + ' روی سرور محاسبه می‌شود. مبالغ به ' + esc(cur()) + '.</p>';
    openDrawerShell();
  }
  /** سقف حواله در هر درخواست صدور = TransferInvoiceService.MaxIssueIds */
  var TR_MAX_IDS = 500;
  /** all = «صدور همه»؛ only = فقط همین حواله‌ها (دکمه‌ی «صدور» ردیف)؛ وگرنه تیک‌خورده‌ها. */
  async function issueTransfers(P, all, only) {
    if (P.busy) return;
    var q = trRange(P); if (!q || !P.data) return;
    if (q.method !== P.data.method || q.from !== P.data.from || q.to !== P.data.to) { toast('فیلترها تغییر کرده‌اند؛ ابتدا «نمایش» را بزنید.', 1); return; }
    // «صدور همه» با فیلتر شعبه: فقط حواله‌های در انتظارِ همان شعبه (همان مسیر ids، با درصد پیش‌فرض)
    var branchSel = P.el('branch'), branchKey = branchSel ? branchSel.value : '';
    var branchName = branchKey ? branchSel.options[branchSel.selectedIndex].text : '';
    // «صدور همه» وقتی «قیمت دستی — فقط این فاکتور» وارد شده: همان مسیر ids تا قیمت‌ها هم فرستاده شوند (حواله‌های مسدودِ پوشش‌داده‌شده هم صادر می‌شوند)
    var anyMp = (P.data.rows || []).some(function (x) { return (x.state === 'pending' || trCovered(x)) && trHasOverride(x); });
    var ids = only ? only.filter(function (id) { var x = P.data.rows.find(function (r) { return r.issuanceId === id; }); return x && trIssuable(x); })
      : all ? (branchKey || anyMp ? (branchKey ? trView(P) : P.data).rows.filter(function (x) { return x.state === 'pending' || trCovered(x); }).map(function (x) { return x.issuanceId; }) : null)
      : trSelected(P);
    var prices = mpPayload(ids);
    if (ids && !ids.length) return toast(only ? 'این حواله قابل ' + P.verb + ' نیست.' : all ? 'حواله‌ی در انتظاری برای این شعبه نیست.' : 'حواله‌ای انتخاب نشده.', 1);
    var n = ids ? ids.length : P.data.pending;
    var one = only && ids.length === 1 ? P.data.rows.find(function (r) { return r.issuanceId === ids[0]; }) : null;
    var docName = P.center ? 'سند «برآورد ریالی مصرف پرسنلی مرکز»' : P.kind === 'staff_meal' ? '«فاکتور غذای پرسنلی»' : 'فاکتور شعبه';
    var mkNote = P.center ? ' (بدون ٪ افزایش)' : canMarkup() ? (all ? '، همه با درصد افزایش پیش‌فرض (' + fa2(defMarkup()) + '٪)' : '، با ٪ افزایش تعیین‌شده برای هر قلم (بقیه پیش‌فرض ' + fa2(defMarkup()) + '٪)') : '';
    // صفحه‌ای که «٪ افزایش یک‌جا» دارد (غذای پرسنلی): جمع قبل و بعد از افزایش انتخاب‌شده‌ها در تأیید (داخلی؛ فقط مدیر و مالی)
    if (!all && !P.center && canMarkup() && P.el('mkb')) {
      var mkRows = ids.map(function (id) { return P.data.rows.find(function (r) { return r.issuanceId === id; }); }).filter(function (x) { return x && x.lines && x.lines.length; });
      var mb = mkRows.map(mkbBefore), ma = mkRows.map(function (x) { return trTotal(x); });
      if (mkRows.length && mb.every(function (v) { return v != null; }) && ma.every(function (v) { return v != null; }))
        mkNote += ' (جمع قبل از افزایش ' + moneyT(mb.reduce(function (a, v) { return a + v; }, 0)) + '، بعد از افزایش ' + moneyT(ma.reduce(function (a, v) { return a + v; }, 0)) + ')';
    }
    var ok = await UI.confirm({
      title: one ? P.verb + ' ' + P.doc + ' حواله‌ی ' + toFa(one.referenceNo) : all ? P.verb + ' همه‌ی حواله‌های در انتظار' + (branchName ? ' — ' + branchName : '') : P.verb + ' حواله‌های انتخاب‌شده',
      message: (one ? 'برای حواله‌ی ' + toFa(one.referenceNo) + ' «' + (one.branchTitle || one.destinationTitle || '—') + '» یک ' + docName + ' با روش «' + methodLabel[q.method] + '» صادر می‌شود (جمع پیش‌نمایش ' + moneyT(trTotal(one)) + ')'
        : 'برای ' + fa(n) + ' حواله' + (all && branchName ? ' «' + branchName + '»' : '') + ' ' + docName + ' با روش «' + methodLabel[q.method] + '» صادر می‌شود' + (all ? ' (' + J.isoToJ(q.from) + ' تا ' + J.isoToJ(q.to) + ')' : '')) +
        mkNote + (prices ? '، با «قیمت دستی — فقط این فاکتور» واردشده برای ' + fa(Object.keys(prices).length) + ' حواله' : '') + '.' +
        (one && one.state === 'cancelled' ? ' سند قبلی این حواله باطل شده و سند جدید با شماره‌ی جدید صادر می‌شود.' : '') +
        ' سند صادرشده ویرایش نمی‌شود؛ برای اصلاح باید باطل شود. به ERP چیزی نوشته نمی‌شود.',
      confirmText: P.verb + ' ' + P.doc, cancelText: 'انصراف', icon: P.center ? 'calculator' : 'file-invoice'
    });
    if (!ok) return;
    P.busy = true; trButtons(P);
    UI.status(P.el('status'), 'در حال ' + P.verb + '…');
    var issued = [], skipped = [], err = null;
    if (all && !ids) {
      var r = await App.post('/api/transfers/issue-all', { from: q.from, to: q.to, method: q.method, kind: P.kind });
      if (r.ok) { issued = r.data.issued || []; skipped = r.data.skipped || []; } else err = (r.data && r.data.message) || P.verb + ' ناموفق بود.';
    } else {
      // سرور در هر درخواست حداکثر TR_MAX_IDS حواله می‌پذیرد (TransferInvoiceService.MaxIssueIds): دسته‌دسته و پشت سر هم
      for (var ci = 0; ci < ids.length && !err; ci += TR_MAX_IDS) {
        var chunk = ids.slice(ci, ci + TR_MAX_IDS);
        if (ids.length > TR_MAX_IDS) UI.status(P.el('status'), 'در حال ' + P.verb + '… (' + fa(Math.min(ci + chunk.length, ids.length)) + ' از ' + fa(ids.length) + ')');
        var rc = await App.post('/api/transfers/issue', { ids: chunk, method: q.method, kind: P.kind, markups: all || P.center ? undefined : mkPayload(chunk), prices: mpPayload(chunk) });
        if (!rc.ok) { err = (rc.data && rc.data.message) || P.verb + ' ناموفق بود.'; break; }
        issued = issued.concat(rc.data.issued || []); skipped = skipped.concat(rc.data.skipped || []);
      }
    }
    P.busy = false;
    if (err && !issued.length && !skipped.length) { UI.status(P.el('status'), err, 'err'); trButtons(P); return toast(err, 1); }
    if (err) { UI.status(P.el('status'), err + ' — ' + P.verb + ' دسته‌های بعدی انجام نشد.', 'err'); toast(err, 1); }
    issued.forEach(function (x) { delete MK[x.issuanceId]; delete MP[x.issuanceId]; });
    var ul = P.el('result');
    ul.innerHTML = issued.map(function (x) { return '<li>' + esc(toFa(x.referenceNo)) + ' ← ' + P.doc + ' ' + esc(toFa(x.number)) + ' (' + esc(x.branchTitle) + '، ' + esc(moneyT(x.total)) + ')</li>'; }).join('') +
      skipped.map(function (x) { return '<li class="warn">' + esc(toFa(x.referenceNo)) + ' ' + (P.center ? 'ثبت نشد' : 'صادر نشد') + ': ' + esc(x.reason) + '</li>'; }).join('');
    ul.hidden = !(issued.length || skipped.length);
    toast(fa(issued.length) + ' ' + P.doc + (P.center ? ' ثبت شد' : ' صادر شد') + (skipped.length ? '، ' + fa(skipped.length) + ' حواله ' + (P.center ? 'ثبت نشد' : 'صادر نشد') : ''), !issued.length && skipped.length);
    loadTransfers(P);
  }

  /* ---------- صفحه‌ی «غذای پرسنلی»: سه تب ---------- */
  var MEALS = { tab: 'sm' };
  function openMeals(tab) {
    if (tab) MEALS.tab = tab;
    $$('[data-mtab]').forEach(function (b) { b.setAttribute('aria-selected', String(b.dataset.mtab === MEALS.tab)); b.tabIndex = b.dataset.mtab === MEALS.tab ? 0 : -1; });
    ['sm', 'cc', 'sd'].forEach(function (k) { $('#m-pane-' + k).hidden = k !== MEALS.tab; });
    if (MEALS.tab === 'sd') {
      if (!LISTS.sd.inited) { LISTS.sd.inited = true; var mr = J.jRange('month'); J.setJ($('#sd-from'), mr[0]); J.setJ($('#sd-to'), mr[1]); }
      loadBranchOptions(); listInvoices(LISTS.sd);
    } else openTransfers(TRP[MEALS.tab]);
  }

  /* ---------- شعب در تنظیمات (Admin) ---------- */
  async function loadBranchesAdmin() {
    var r = await App.get('/api/branches?all=true');
    if (!r.ok) return toast((r.data && r.data.message) || 'دریافت شعب ناموفق بود.', 1);
    SETK.branches = r.data || []; settingsKpis();
    $('#s-blist').innerHTML = (r.data || []).map(function (b) {
      return '<tr data-bid="' + b.id + '"><td><input data-f="btitle" value="' + esc(b.title) + '" maxlength="200" aria-label="نام شعبه"></td>' +
        '<td>' + (b.erpFacilityId ? 'انبار ERP #' + fa(b.erpFacilityId) : 'دستی') + '</td>' +
        '<td><input type="checkbox" data-f="bactive"' + (b.isActive ? ' checked' : '') + ' aria-label="فعال"></td>' +
        '<td><button class="btn sm" data-bsave="' + b.id + '"><i class="ti ti-device-floppy" aria-hidden="true"></i>ذخیره</button></td></tr>';
    }).join('') || UI.emptyRow(4, { icon: 'building-store', title: 'شعبه‌ای ثبت نشده', hint: 'شعبه‌ی دستی اضافه کنید یا از انبارهای ERP بخوانید.' });
  }
  async function addBranch() {
    var title = $('#s-bname').value.trim(); if (!title) return toast('نام شعبه را وارد کنید', 1);
    var r = await App.post('/api/branches', { title: title });
    if (!r.ok) return toast((r.data && r.data.message) || 'افزودن شعبه ناموفق بود.', 1);
    $('#s-bname').value = ''; toast('شعبه‌ی «' + title + '» اضافه شد'); loadBranchesAdmin();
  }
  async function saveBranch(id) {
    var tr = document.querySelector('tr[data-bid="' + id + '"]');
    var r = await App.put('/api/branches/' + id, { title: tr.querySelector('[data-f=btitle]').value.trim(), isActive: tr.querySelector('[data-f=bactive]').checked });
    if (!r.ok) return toast((r.data && r.data.message) || 'ذخیره ناموفق بود.', 1);
    toast('شعبه ذخیره شد'); loadBranchesAdmin();
  }
  async function loadErpFacilities() {
    var btn = $('#s-bfac'); btn.disabled = true;
    var r = await App.get('/api/branches/erp-facilities');
    btn.disabled = false;
    if (!r.ok) return toast((r.data && r.data.message) || 'خواندن انبارهای ERP ناموفق بود.', 1);
    var list = r.data || [];
    $('#s-bfaclist').innerHTML = list.map(function (f) {
      return '<label><input type="checkbox" data-fid="' + f.id + '" data-ftitle="' + esc(f.title) + '"' + (f.added ? ' checked disabled' : '') + '> ' + esc(f.title) +
        (f.isReference ? ' <span class="badge">انبار مرکزی</span>' : '') + (f.added ? ' <span class="muted">(شعبه است)</span>' : '') + '</label>';
    }).join('') || '<p class="muted">انباری در ERP پیدا نشد.</p>';
    $('#s-bimport').hidden = !list.length;
  }
  async function importBranches() {
    var picked = $$('#s-bfaclist input[data-fid]').filter(function (c) { return c.checked && !c.disabled; })
      .map(function (c) { return { id: Number(c.dataset.fid), title: c.dataset.ftitle }; });
    if (!picked.length) return toast('انباری انتخاب نشده.', 1);
    var r = await App.post('/api/branches/import', { facilities: picked });
    if (!r.ok) return toast((r.data && r.data.message) || 'افزودن شعب ناموفق بود.', 1);
    toast(fa(r.data.added + r.data.reactivated) + ' شعبه اضافه شد'); loadBranchesAdmin(); loadErpFacilities();
  }

  /* ================= نمودارها و KPIهای صفحه‌ها (فقط از داده‌ی همان صفحه؛ بدون endpoint جدید) ================= */
  function lineChart(host, pts, names, aria) {
    if (!host) return;
    if (!pts.length) { host.innerHTML = UI.emptyBlock({ icon: 'chart-line', title: 'داده‌ای برای نمودار نیست' }); return; }
    if (!host.classList.contains('chart')) host.classList.add('chart');
    var c1 = UI.color('--chart-1'), c2 = UI.color('--chart-3');
    UI.areaChart(host, {
      labels: pts.map(function (x) { return x.date; }), height: 220, unit: cur(),
      series: [{ name: names[0], color: c1, values: pts.map(function (x) { return x.a == null ? null : inCur(x.a); }), area: true }]
        .concat(names[1] ? [{ name: names[1], color: c2, values: pts.map(function (x) { return x.b == null ? null : inCur(x.b); }) }] : []),
      fmtX: function (i) { return pts[i].label || J.isoToJ(pts[i].date).slice(5); },
      tip: function (i) {
        var x = pts[i];
        return '<div>' + esc(x.label || J.isoToJ(x.date)) + '</div><div><i style="background:var(--chart-1)"></i>' + esc(names[0]) + ': <b>' + esc(money2T(x.a)) + '</b></div>' +
          (names[1] ? '<div><i style="background:var(--chart-3)"></i>' + esc(names[1]) + ': <b>' + esc(money2T(x.b)) + '</b></div>' : '');
      },
      ariaPoint: function (i) { var x = pts[i]; return (x.label || J.isoToJ(x.date)) + ': ' + names[0] + ' ' + money2T(x.a) + (names[1] ? '، ' + names[1] + ' ' + money2T(x.b) : ''); },
      ariaLabel: aria
    });
    if (!host.nextElementSibling || !host.nextElementSibling.classList.contains('ch-legend'))
      host.insertAdjacentHTML('afterend', '<div class="ch-legend"><span style="--c:var(--chart-1)">' + esc(names[0]) + '</span>' + (names[1] ? '<span style="--c:var(--chart-3)">' + esc(names[1]) + '</span>' : '') + '</div>');
  }
  function countDonut(host, items, centerLabel, aria, empty) {
    var pal = UI.palette(), tot = items.reduce(function (a, x) { return a + x[1]; }, 0);
    UI.donut(host, {
      items: items.map(function (x, i) { return { label: x[0], value: x[1], color: x[2] || pal[i % pal.length] }; }),
      center: { value: fa(tot), label: centerLabel }, fmt: function (v) { return fa(v); }, ariaLabel: aria, empty: empty
    });
  }
  function pricingCharts() {
    var rows = RUN.rows;
    var none = { icon: 'calculator', title: 'هنوز محاسبه‌ای نشده', hint: '«محاسبه قیمت‌ها» را بزنید.' };
    if (!rows) { $('#p-ch-kind').innerHTML = UI.emptyBlock(none); $('#p-ch-delta').innerHTML = UI.emptyBlock(none); return; }
    var n = function (k) { return rows.filter(function (r) { return r.kind === k; }).length; };
    countDonut($('#p-ch-kind'), [['نیمه‌ساخته', n('semi')], ['نهایی', n('final')], ['ماده اولیه', n('raw')]], 'محصول', 'ترکیب محصولات محاسبه‌شده', none);
    var b = [['کمتر از −۱۰٪', 0], ['−۱۰٪ تا −۲٪', 0], ['−۲٪ تا +۲٪', 0], ['+۲٪ تا +۱۰٪', 0], ['بیشتر از +۱۰٪', 0]];
    rows.forEach(function (r) {
      if (!r.lastPrice || !r.avgPrice) return;
      var d = (r.avgPrice - r.lastPrice) / r.lastPrice * 100;
      b[d < -10 ? 0 : d < -2 ? 1 : d <= 2 ? 2 : d <= 10 ? 3 : 4][1]++;
    });
    var pal = UI.palette();
    UI.bars($('#p-ch-delta'), { items: b.map(function (x, i) { return { label: x[0], value: x[1], color: [pal[1], pal[1], pal[0], pal[2], pal[6]][i] }; }), fmt: function (v) { return fa(v) + ' محصول'; },
      ariaLabel: 'تعداد محصولات در هر بازه‌ی اختلاف میانگین متحرک با آخرین قیمت خرید', empty: { icon: 'chart-bar', title: 'محصولی هر دو قیمت را ندارد' } });
  }
  function openingsChart(rows) {
    var c = function (f) { return rows.filter(f).length; };
    var pal = UI.palette();
    countDonut($('#o-ch-status'), [
      ['در محاسبه استفاده می‌شود', c(function (x) { return x.status === 'used'; }), pal[1]],
      ['نادیده (فی از ERP یا BOM)', c(function (x) { return x.status === 'erp' || x.status === 'bom'; }), pal[0]],
      ['وضعیت نامشخص', c(function (x) { return x.status !== 'used' && x.status !== 'erp' && x.status !== 'bom'; }), pal[7]]
    ], 'فی', 'وضعیت فی‌های انبارگردانی', { icon: 'file-spreadsheet', title: 'فی‌ای ایمپورت نشده', hint: 'قالب اکسل را دانلود، پر و بارگذاری کنید.' });
  }
  function transfersCharts(P) {
    P = P || TRP.t;
    var d = trView(P), pal = UI.palette();
    var empty = { icon: 'truck-delivery', title: d && d.disabled ? 'این بخش در تنظیمات خاموش است' : d ? 'حواله‌ای در این بازه نیست' : 'حواله‌ها خوانده نشده‌اند', hint: d && d.disabled ? '' : d ? 'بازه‌ی تاریخ را تغییر دهید.' : 'بازه را انتخاب و «نمایش» را بزنید.' };
    var stHost = P.el('ch-state'), brHost = P.el('ch-branch');
    if (!d || d.disabled) { stHost.innerHTML = UI.emptyBlock(empty); if (brHost) brHost.innerHTML = UI.emptyBlock(empty); return; }
    countDonut(stHost, [['در انتظار', d.pending, pal[0]], ['مسدود', d.blocked, pal[6]], [P.center ? 'ثبت‌شده' : 'صادرشده', d.issued, pal[1]]]
      .concat(P.center ? [] : [['داخلی', d.internal, pal[7]]]).concat([['باطل‌شده', d.cancelled, pal[2]]]),
      'حواله', 'وضعیت حواله‌های بازه', empty);
    if (!brHost) return;
    var by = {};
    (d.rows || []).forEach(function (x) { if (x.state === 'pending') { var k = x.branchTitle || x.destinationTitle || '—'; by[k] = (by[k] || 0) + 1; } });
    UI.bars(brHost, { items: Object.keys(by).map(function (k) { return { label: k, value: by[k] }; }).sort(function (a, b) { return b.value - a.value; }).slice(0, 8),
      fmt: function (v) { return fa(v) + ' حواله'; }, ariaLabel: 'حواله‌های در انتظار هر مقصد', empty: { icon: 'circle-check', title: 'حواله‌ی در انتظاری نیست' } });
  }
  function invoicesCharts(L, rows, truncated) {
    var by = {}, src = { goodsTr: 0, goodsMan: 0 }, kinds = { goods: 0, staff_meal: 0, center_consumption: 0 };
    rows.forEach(function (x) {
      if (x.status === 'Cancelled') return;
      var k = invKindLabel[x.kind] ? x.kind : 'goods';
      by[x.branchTitle] = (by[x.branchTitle] || 0) + inCur(x.total);
      kinds[k]++;
      if (k === 'goods') src[x.source === 'transfer' ? 'goodsTr' : 'goodsMan']++;
    });
    UI.bars(lel(L, 'ch-branch'), { items: Object.keys(by).map(function (k) { return { label: k, value: by[k] }; }).sort(function (a, b) { return b.value - a.value; }).slice(0, 10),
      fmt: function (v) { return UI.shortNum(v, cur()); }, fmtFull: function (v) { return fa(v) + ' ' + cur(); }, ariaLabel: 'جمع اسناد فعال هر گیرنده' + (truncated ? '، از ردیف‌های نمایش‌داده‌شده' : ''),
      empty: { icon: 'file-off', title: 'سند فعالی در این بازه نیست' } });
    var pal = UI.palette();
    if (L.p === 'sd')
      countDonut(lel(L, 'ch-src'), [['غذای پرسنلی', kinds.staff_meal, pal[0]], ['مصرف مرکز', kinds.center_consumption, pal[1]]], 'سند فعال', 'نوع اسناد فعال', { icon: 'file-off', title: 'سند فعالی در این بازه نیست' });
    else
      countDonut(lel(L, 'ch-src'), [['کالا — حواله', src.goodsTr, pal[3]], ['کالا — دستی', src.goodsMan, pal[7]],
        ['غذای پرسنلی', kinds.staff_meal, pal[0]], ['مصرف مرکز', kinds.center_consumption, pal[1]]], 'فاکتور فعال', 'نوع و منبع فاکتورهای فعال', { icon: 'file-off', title: 'فاکتور فعالی در این بازه نیست' });
  }
  function historyChart(rows) {
    var host = $('#h-ch-trend');
    var codes = {}; rows.forEach(function (x) { codes[x.code] = 1; });
    var list = Object.keys(codes);
    if (list.length !== 1) {
      host.classList.remove('chart');
      var n = host.nextElementSibling; if (n && n.classList.contains('ch-legend')) n.remove();
      host.innerHTML = UI.emptyBlock(list.length ? { icon: 'search', title: 'برای دیدن روند، یک محصول را جستجو کنید', hint: fa(list.length) + ' محصول در نتیجه است؛ نام یا کد دقیق یک محصول را در «محصول» بنویسید.' }
        : { icon: 'chart-line', title: 'قیمتی در این بازه نیست' });
      return;
    }
    var pts = rows.slice().sort(function (a, b) { return a.date < b.date ? -1 : a.date > b.date ? 1 : 0; }).map(function (x) { return { date: x.date, a: x.lastPrice, b: x.avgPrice }; });
    lineChart(host, pts, ['آخرین قیمت خرید', 'میانگین متحرک'], 'روند قیمت ' + rows[0].title + ' در بازه‌ی انتخابی');
  }
  function kardexChart() {
    var host = $('#k-ch'), d = KX.data;
    if (!d || !KX.sel) {
      host.classList.remove('chart');
      var n = host.nextElementSibling; if (n && n.classList.contains('ch-legend')) n.remove();
      host.innerHTML = UI.emptyBlock({ icon: 'chart-line', title: 'کالایی انتخاب نشده', hint: 'کالا و بازه را انتخاب و «نمایش» را بزنید.' });
      return;
    }
    if (kardexIsSaved()) {
      var days = (KX.kind === 'bom' ? d.days : d.saved) || [];
      lineChart(host, days.map(function (x) { return { date: x.date, a: x.avgPrice, b: x.lastPrice }; }), ['میانگین متحرک', 'آخرین قیمت خرید'], 'روند قیمت ذخیره‌شده‌ی ' + (d.title || KX.sel.title));
    } else if ((d.daily || []).length) {
      lineChart(host, d.daily.map(function (x) { return { date: x.date, a: x.avg, b: x.lastPrice }; }), ['میانگین پایان روز', 'آخرین قیمت خرید'], 'روند میانگین متحرک روزانه‌ی ' + (d.title || KX.sel.title));
    } else {
      lineChart(host, (d.rows || []).map(function (x, i) { return { date: x.date, label: J.isoToJ(x.date).slice(5) + ' #' + faDigits(i + 1), a: x.avg }; }), ['میانگین متحرک جاری'], 'میانگین متحرک بعد از هر گردش ' + (d.title || KX.sel.title));
    }
  }
  function invoiceKpis(v, over) {
    UI.kpis($('#i-kpis'), [
      { label: 'اقلام معتبر', value: fa(v.lines.length), hint: INV.lines.length > v.lines.length ? fa(INV.lines.length - v.lines.length) + ' قلم بدون مقدار یا قیمت' : 'آماده‌ی ذخیره', icon: 'package', accent: true },
      { label: 'جمع کل', amount: inCur(v.total), unit: cur(), icon: 'receipt' },
      { label: 'بیشتر از موجودی', value: fa(over), hint: over ? 'مجاز است؛ فقط علامت می‌خورد' : 'همه در حد موجودی', icon: 'alert-triangle' },
      { label: 'روز مبنای قیمت', value: v.priceDate ? J.isoToJ(v.priceDate) : '—', hint: methodLabel[v.method], icon: 'calendar' }
    ]);
  }
  var SETK = { branches: null };
  function settingsKpis() {
    if (!SET) return;
    var e = ERP.last;
    UI.kpis($('#s-kpis'), [
      { label: 'اتصال ERP', value: !e ? '…' : !e.configured ? 'تنظیم نشده' : e.connected ? 'متصل' : 'قطع', hint: e && e.message ? e.message : '', icon: 'plug-connected', accent: true },
      { label: 'انبار مبنا', value: SET.referenceFacilityTitle || '—', hint: 'میانگین متحرک و موجودی', icon: 'building-warehouse' },
      { label: 'شعب فعال', value: SETK.branches == null ? '—' : fa(SETK.branches.filter(function (b) { return b.isActive; }).length), hint: SETK.branches ? 'از ' + fa(SETK.branches.length) + ' شعبه' : '', icon: 'building-store' },
      { label: 'ذخیره‌ی شبانه', value: SET.nightlyEnabled ? 'فعال' : 'خاموش', hint: SET.nightlyEnabled ? 'ساعت ' + faDigits(SET.nightlyTime || '06:00') : '', icon: 'calendar' }
    ]);
  }

  /* ================= مقایسه فروش و بهای ارسالی (فروش از سپیدز، ذخیره‌شده در اپ) ================= */
  var SA = { data: null, seq: 0, chb: '', job: null, timer: null, init: false };
  function pctF(v) { return v == null ? '—' : (Math.round(v * 10) / 10).toLocaleString('fa-IR') + '٪'; }
  function saQuery() {
    var p = new URLSearchParams();
    p.set('from', J.jval($('#sa-from')) || ''); p.set('to', J.jval($('#sa-to')) || '');
    if ($('#sa-branch').value) p.set('branchId', $('#sa-branch').value);
    p.set('granularity', $('#sa-gran').value || 'daily');
    p.set('staffMeal', $('#sa-meal').checked ? 'true' : 'false');
    p.set('credit', $('#sa-credit').checked ? 'true' : 'false');
    return p.toString();
  }
  function openSales() {
    if (!SA.init) {
      SA.init = true;
      var t = PUB.todayTehran || J.todayTehran(), mr = J.jRange('month');
      J.setJ($('#sa-from'), mr[0]); J.setJ($('#sa-to'), t);
      saFetchDefaults();
    }
    loadSales();
    saResumeJob();
    var apOk = apCan();
    $('#ap-card').hidden = !apOk;
    if (apOk) apLoad();
  }

  /* ================= «تأیید نهایی فاکتورها» (شعبه × ماه شمسی) =================
     api/invoice-period-approvals (Admin و Finance). داشبورد شعبه فقط عدد ماه‌های تأییدشده را نشان می‌دهد.
     «تغییر بعد از تأیید» = جمع‌های زنده با جمع‌های لحظه‌ی تأیید فرق دارد؛ «تأیید دوباره» جمع‌های ذخیره‌شده را تازه می‌کند. */
  var AP = { data: null, seq: 0, year: null, busy: false };
  function apCan() { return ME.role === 'Admin' || ME.role === 'Finance'; }
  /** زمان UTC سرور (گاهی بدون Z) → تاریخ و ساعت شمسی تهران */
  function apWhen(s) {
    if (!s) return '';
    var iso = /[zZ]|[+-]\d\d:?\d\d$/.test(s) ? s : s + 'Z';
    var d = new Date(iso);
    if (isNaN(d)) return '';
    return d.toLocaleDateString('fa-IR-u-ca-persian', { timeZone: 'Asia/Tehran' }) + ' ' + d.toLocaleTimeString('fa-IR', { timeZone: 'Asia/Tehran', hour: '2-digit', minute: '2-digit' });
  }
  function apLast(c) {
    if (!c.lastAction) return '';
    return ' آخرین اقدام: ' + (c.lastAction === 'withdraw' ? 'لغو تأیید' : 'تأیید') + ' توسط ' + (c.lastBy || '') + ' — ' + apWhen(c.lastAt) + '.';
  }
  async function apLoad() {
    if (!apCan()) return;
    var seq = ++AP.seq;
    $('#ap-status').className = 'status'; $('#ap-status').textContent = AP.data ? '' : 'در حال دریافت…';
    var r = await App.get('/api/invoice-period-approvals' + (AP.year ? '?year=' + AP.year : ''));
    if (seq !== AP.seq) return;
    if (!r.ok) {
      $('#ap-status').className = 'status is-err';
      $('#ap-status').textContent = (r.data && r.data.message) || 'دریافت وضعیت تأیید نهایی ناموفق بود.';
      return;
    }
    $('#ap-status').textContent = '';
    AP.data = r.data; AP.year = r.data.year;
    apRender();
  }
  function apRender() {
    var d = AP.data, JM = J.JM;
    $('#ap-year').innerHTML = d.years.map(function (y) { return '<option value="' + y + '">' + faDigits(y) + '</option>'; }).join('');
    $('#ap-year').value = String(d.year);
    $('#ap-thead').innerHTML = '<tr><th scope="col">شعبه</th>' + JM.map(function (m) { return '<th scope="col">' + esc(m) + '</th>'; }).join('') + '</tr>';
    $('#ap-tbody').innerHTML = d.branches.map(function (b) {
      return '<tr><th scope="row">' + esc(b.title) + (b.isActive ? '' : ' <span class="muted">(غیرفعال)</span>') + '</th>' + b.months.map(function (c) {
        var lbl = b.title + '، ' + JM[c.month - 1] + ' ' + faDigits(d.year);
        if (c.approved) {
          var when = apWhen(c.approvedAt);
          var who = 'تأیید نهایی: ' + (c.approvedBy || '') + (when ? ' — ' + when : '') + '.' + apLast(c) + ' برای لغو بزنید.';
          var changed = c.changedSinceApproval
            ? '<button type="button" class="btn sm ap-c ap-chg" data-apb="' + b.branchId + '" data-apm="' + c.month + '" data-re="1" title="جمع فروش یا مواد ارسالی این ماه بعد از تأیید عوض شده؛ برای تأیید دوباره با عددهای تازه بزنید." aria-label="' + esc(lbl + ': تغییر بعد از تأیید؛ تأیید دوباره') + '">' + UI.icon('alert-triangle') + 'تغییر بعد از تأیید</button>' : '';
          return '<td><button type="button" class="btn sm ap-c on" data-apb="' + b.branchId + '" data-apm="' + c.month + '" data-on="1" title="' + esc(who) + '" aria-label="' + esc(lbl + ': تأییدشده؛ لغو تأیید') + '">' + UI.icon('check') + 'تأییدشده</button>' + changed + '</td>';
        }
        if (c.isFuture) return '<td><span class="ap-f" title="ماه هنوز شروع نشده">—</span></td>';
        return '<td><button type="button" class="btn ghost sm ap-c" data-apb="' + b.branchId + '" data-apm="' + c.month + '"' + (c.lastAction ? ' title="' + esc(apLast(c).trim()) + '"' : '') + ' aria-label="' + esc(lbl + ': تأیید نهایی') + '">تأیید</button></td>';
      }).join('') + '</tr>';
    }).join('') || UI.emptyRow(13, { icon: 'building-store', title: 'شعبه‌ای تعریف نشده' });
  }
  async function apToggle(btn) {
    if (AP.busy) return;
    var on = btn.dataset.on === '1', re = btn.dataset.re === '1', bid = +btn.dataset.apb, m = +btn.dataset.apm;
    var b = AP.data.branches.filter(function (x) { return x.branchId === bid; })[0];
    var label = (b ? b.title : '') + ' — ' + J.JM[m - 1] + ' ' + faDigits(AP.data.year);
    var ok = await UI.confirm(on
      ? { title: 'لغو تأیید نهایی', message: 'تأیید نهایی ' + label + ' لغو شود؟ این ماه دیگر در داشبورد شعبه دیده نمی‌شود.', confirmText: 'لغو تأیید', danger: true, icon: 'arrow-back-up' }
      : re
        ? { title: 'تأیید دوباره', message: 'جمع فروش یا مواد ارسالی ' + label + ' بعد از تأیید عوض شده است. با عددهای تازه دوباره تأیید شود؟', confirmText: 'تأیید دوباره', icon: 'rosette-discount-check' }
        : { title: 'تأیید نهایی فاکتورها', message: 'فاکتورهای ' + label + ' به‌طور نهایی تأیید شود؟ شعبه فروش و مواد ارسالی این ماه را در داشبورد خودش می‌بیند.', confirmText: 'تأیید نهایی', icon: 'rosette-discount-check' });
    if (!ok) return;
    AP.busy = true; btn.disabled = true;
    var r = await App.post('/api/invoice-period-approvals/' + (on ? 'withdraw' : 'approve'), { branchId: bid, year: AP.data.year, month: m });
    AP.busy = false;
    if (!r.ok) { btn.disabled = false; return toast((r.data && r.data.message) || 'ثبت ناموفق بود.', 1); }
    toast(on ? 'تأیید نهایی ' + label + ' لغو شد.' : label + (re ? ' دوباره' : '') + ' تأیید نهایی شد.');
    apLoad();
  }
  $('#ap-year').addEventListener('change', function () { AP.year = +this.value || null; apLoad(); });
  $('#ap-tbody').addEventListener('click', function (e) { var b = e.target.closest('button[data-apb]'); if (b) apToggle(b); });
  function saFetchDefaults() {
    var t = PUB.todayTehran || J.todayTehran();
    var y = new Date(t + 'T12:00:00Z'); y.setUTCDate(y.getUTCDate() - 1);
    var w = new Date(y); w.setUTCDate(w.getUTCDate() - 6);
    J.setJ($('#sa-ffrom'), w.toISOString().slice(0, 10)); J.setJ($('#sa-fto'), y.toISOString().slice(0, 10));
  }
  async function loadSales() {
    var f = J.jval($('#sa-from')), t = J.jval($('#sa-to'));
    if (!f || !t) return toast('بازه‌ی تاریخ را درست وارد کنید.', 1);
    var seq = ++SA.seq;
    $('#sa-status').className = 'status'; $('#sa-status').textContent = 'در حال دریافت…';
    $('#sa-go').disabled = true;
    var r = await App.get('/api/sales-comparison?' + saQuery());
    if (seq !== SA.seq) return;
    $('#sa-go').disabled = false;
    if (!r.ok) {
      $('#sa-status').className = 'status is-err';
      $('#sa-status').textContent = (r.data && r.data.message) || 'دریافت گزارش ناموفق بود.';
      return;
    }
    $('#sa-status').textContent = '';
    SA.data = r.data;
    renderSales();
  }
  function saBranchOptions(d) {
    var sel = $('#sa-branch'), keep = sel.value;
    sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (d.branchOptions || []).map(function (b) {
      return '<option value="' + b.id + '">' + esc(b.title) + (b.isActive ? '' : ' (غیرفعال)') + '</option>';
    }).join('');
    sel.value = keep;
  }
  function renderSales() {
    var d = SA.data; if (!d) return;
    saBranchOptions(d);
    var tot = d.totals || {};
    var lastIso = d.lastFetchedAt ? new Date(d.lastFetchedAt).toLocaleDateString('en-CA', { timeZone: 'Asia/Tehran' }) : null;
    var JM = ['فروردین', 'اردیبهشت', 'خرداد', 'تیر', 'مرداد', 'شهریور', 'مهر', 'آبان', 'آذر', 'دی', 'بهمن', 'اسفند'];
    var last = lastIso ? (function (p) { return faDigits(+p[2]) + ' ' + JM[+p[1] - 1]; })(J.toEn(J.isoToJ(lastIso)).split('/')) : '—';
    UI.kpis($('#sa-kpis'), [
      { label: 'فروش خالص', amount: inCur(tot.netSales || 0), unit: cur(), icon: 'cash', accent: true,
        hint: tot.credit ? 'اعتباری: ' + moneyW(tot.credit) + (d.includeCredit ? ' (شامل)' : ' (کسرشده)') : 'جمع قابل پرداخت − مالیات − کرایه + جمع تخفیف' },
      { label: 'بهای ارسالی', amount: inCur(tot.shipped || 0), unit: cur(), icon: 'truck-delivery',
        hint: d.includeStaffMeal ? 'کالا + غذای پرسنلی' : 'فقط کالا' + (tot.shippedStaffMeal ? ' (غذای پرسنلی: ' + moneyW(tot.shippedStaffMeal) + ')' : '') },
      { label: 'بهای ارسالی به فروش ٪', value: pctF(tot.foodCostPct), icon: 'percentage', hint: 'کل شعب نمایش‌داده‌شده' },
      { label: 'آخرین دریافت از سپیدز', value: last, icon: 'cloud-download', hint: d.lastSaleDate ? (lastIso ? J.isoToJ(lastIso) + ' — ' : '') + 'آخرین روز فروش: ' + J.isoToJ(d.lastSaleDate) : 'هنوز فروشی دریافت نشده' }
    ]);
    var warns = [];
    if (!d.configured && d.hasAnySales) warns.push('اتصال سپیدز تنظیم نشده؛ فروش‌های قبلاً دریافت‌شده نمایش داده می‌شوند ولی دریافت جدید ممکن نیست.');
    (d.unmapped || []).forEach(function (u) { warns.push('فروش شعبه‌ی سپیدز «' + u.title + '» (' + moneyT(u.netSales) + ') به شعبه‌ای نگاشت نشده و در مقایسه نیست' + (canSee('settings') ? ' — «تنظیمات و اتصال» ← «نگاشت شعب سپیدز».' : '.')); });
    (d.branches || []).filter(function (b) { return !b.hasMapping && b.total.shipped > 0; }).forEach(function (b) {
      warns.push('«' + b.title + '» بهای ارسالی دارد ولی هیچ شعبه‌ی سپیدزی به آن نگاشت نشده؛ درصد آن محاسبه نمی‌شود.');
    });
    var w = $('#sa-warn'); w.hidden = !warns.length; w.innerHTML = warns.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');

    var empty = $('#sa-empty'), body = $('#sa-body');
    var settingsBtn = canSee('settings') ? [['settings', 'settings', 'تنظیم اتصال سپیدز']] : [];
    if (!d.configured && !d.hasAnySales) {
      empty.innerHTML = '<div class="card">' + emptyCard('plug-off', 'اتصال سپیدز تنظیم نشده', canSee('settings') ? 'نشانی، کاربر اختصاصی گزارش و شعبه‌ی ورود سپیدز را در تنظیمات وارد و «تست اتصال» را بزنید.' : 'از مدیر سیستم بخواهید اتصال سپیدز را در تنظیمات وارد کند.', settingsBtn) + '</div>';
      body.hidden = true; $('#sa-xls').disabled = true; return;
    }
    if (!d.hasSalesInRange) {
      empty.innerHTML = '<div class="card"><div class="empty-st dash-empty"><span class="ei">' + UI.icon('cloud-download') + '</span><b>فروشی دریافت نشده</b><span>برای این بازه هنوز فروشی از سپیدز دریافت نشده است.</span>' +
        (d.configured ? '<div class="btn-row"><button type="button" class="btn soft sm" id="sa-empty-fetch">' + UI.icon('cloud-download') + 'دریافت فروش همین بازه</button></div>' : '') + '</div></div>';
      var eb = $('#sa-empty-fetch');
      if (eb) eb.onclick = function () { $('#sa-ffrom').value = $('#sa-from').value; $('#sa-fto').value = $('#sa-to').value; saToggleFetch(true); $('#sa-fstart').focus(); };
    } else empty.innerHTML = '';
    if (!d.hasSalesInRange && !(d.branches || []).length) { body.hidden = true; $('#sa-xls').disabled = true; return; }
    body.hidden = false;
    $('#sa-xls').disabled = false;

    var chb = $('#sa-chb');
    if (SA.chb && !(d.branches || []).some(function (b) { return String(b.branchId) === SA.chb; })) SA.chb = '';
    chb.innerHTML = '<option value="">همه‌ی شعب (جمع)</option>' + (d.branches || []).map(function (b) { return '<option value="' + b.branchId + '">' + esc(b.title) + '</option>'; }).join('');
    chb.value = SA.chb;
    saCharts();
    saTable();
    $('#sa-cur').textContent = 'مبالغ به ' + cur();
  }
  function saSeries() {
    var d = SA.data;
    if (!SA.chb) return { title: 'همه‌ی شعب', series: d.overall || [] };
    var b = (d.branches || []).filter(function (x) { return String(x.branchId) === SA.chb; })[0];
    return b ? { title: b.title, series: b.series } : { title: 'همه‌ی شعب', series: d.overall || [] };
  }
  function saX(d, pts, i) { return d.granularity === 'monthly' ? faDigits(pts[i].label) : J.isoToJ(pts[i].key).slice(5); }
  function saCharts() {
    var d = SA.data, s = saSeries(), pts = s.series;
    var host = $('#sa-ch-main');
    var hasCredit = pts.some(function (x) { return x.credit > 0; });
    var names = ['فروش خالص', 'بهای ارسالی'].concat(hasCredit ? ['فروش اعتباری (بدهکاری)'] : []);
    var colors = ['--chart-1', '--chart-3', '--chart-5'];
    if (!pts.length) host.innerHTML = UI.emptyBlock({ icon: 'chart-line', title: 'داده‌ای برای نمودار نیست' });
    else {
      host.classList.add('chart');
      UI.areaChart(host, {
        labels: pts.map(function (x) { return x.key; }), height: 260, unit: cur(), zeroNull: true,
        series: [
          { name: names[0], color: UI.color(colors[0]), values: pts.map(function (x) { return inCur(x.netSales); }), area: true },
          { name: names[1], color: UI.color(colors[1]), values: pts.map(function (x) { return inCur(x.shipped); }) }
        ].concat(hasCredit ? [{ name: names[2], color: UI.color(colors[2]), values: pts.map(function (x) { return inCur(x.credit); }) }] : []),
        fmtX: function (i) { return saX(d, pts, i); },
        tip: function (i) {
          var x = pts[i];
          return '<div>' + esc(faDigits(x.label)) + '</div>' +
            '<div><i style="background:var(--chart-1)"></i>فروش خالص: <b>' + esc(moneyT(x.netSales)) + '</b></div>' +
            '<div><i style="background:var(--chart-3)"></i>بهای ارسالی: <b>' + esc(moneyT(x.shipped)) + '</b></div>' +
            (hasCredit ? '<div><i style="background:var(--chart-5)"></i>اعتباری: <b>' + esc(moneyT(x.credit)) + '</b></div>' : '') +
            '<div>بهای ارسالی به فروش: <b>' + esc(pctF(x.foodCostPct)) + '</b></div>';
        },
        ariaPoint: function (i) { var x = pts[i]; return faDigits(x.label) + ': فروش خالص ' + moneyT(x.netSales) + '، بهای ارسالی ' + moneyT(x.shipped) + '، ' + pctF(x.foodCostPct); },
        ariaLabel: 'فروش خالص و بهای ارسالی ' + s.title
      });
    }
    var lg = host.nextElementSibling;
    if (lg && lg.classList.contains('ch-legend')) lg.remove();
    if (pts.length) host.insertAdjacentHTML('afterend', '<div class="ch-legend">' + names.map(function (n, i) { return '<span style="--c:var(' + colors[i] + ')">' + esc(n) + '</span>'; }).join('') + '</div>');

    $('#sa-pct-who').textContent = '— ' + s.title;
    var ph = $('#sa-ch-pct');
    if (!pts.some(function (x) { return x.foodCostPct != null; })) { ph.classList.remove('chart'); ph.innerHTML = UI.emptyBlock({ icon: 'percentage', title: 'درصدی برای نمایش نیست', hint: 'فقط برای دوره‌هایی که فروش دارند محاسبه می‌شود.' }); }
    else {
      ph.classList.add('chart');
      UI.areaChart(ph, {
        labels: pts.map(function (x) { return x.key; }), height: 200, unit: '٪',
        series: [{ name: 'بهای ارسالی به فروش ٪', color: UI.color('--chart-2'), values: pts.map(function (x) { return x.foodCostPct; }), area: true }],
        fmtX: function (i) { return saX(d, pts, i); },
        tip: function (i) { var x = pts[i]; return '<div>' + esc(faDigits(x.label)) + '</div><div><i style="background:var(--chart-2)"></i>بهای ارسالی به فروش: <b>' + esc(pctF(x.foodCostPct)) + '</b></div>'; },
        ariaPoint: function (i) { return faDigits(pts[i].label) + ': ' + pctF(pts[i].foodCostPct); },
        ariaLabel: 'بهای ارسالی به فروش ٪ ' + s.title
      });
    }
    UI.bars($('#sa-ch-bars'), {
      items: (d.branches || []).filter(function (b) { return b.total.foodCostPct != null; })
        .map(function (b) { return { label: b.title.replace(/^انبار شعبه\s*/, ''), value: b.total.foodCostPct }; })
        .sort(function (a, b) { return b.value - a.value; }),
      fmt: function (v) { return pctF(v); }, ariaLabel: 'بهای ارسالی به فروش ٪ هر شعبه در بازه',
      empty: { icon: 'chart-bar', title: 'هیچ شعبه‌ای فروش و بهای ارسالی هم‌زمان ندارد' }
    });
  }
  function saTable() {
    var d = SA.data, rows = d.branches || [];
    $('#sa-tbody').innerHTML = rows.map(function (b) {
      var t = b.total;
      return '<tr class="click' + (String(b.branchId) === SA.chb ? ' sel' : '') + '" data-sab="' + b.branchId + '" tabindex="0"><td>' + esc(b.title) + '</td>' +
        '<td>' + (b.hasMapping ? esc(b.sepidzTitles.join('، ')) : '<span class="tag cycle">نگاشت نشده</span>') + '</td>' +
        '<td class="n">' + moneyU(t.netSales) + '</td><td class="n">' + (t.credit ? moneyU(t.credit) : '—') + '</td>' +
        '<td class="n">' + moneyU(t.shipped) + (d.includeStaffMeal || !t.shippedStaffMeal ? '' : ' <small class="muted" title="غذای پرسنلی (در جمع نیست)">+' + esc(moneyW(t.shippedStaffMeal)) + '</small>') + '</td>' +
        '<td class="n"><b>' + pctF(t.foodCostPct) + '</b></td><td class="n">' + fa(b.salesDays) + '</td></tr>';
    }).join('') || UI.emptyRow(7, { icon: 'building-store', title: 'شعبه‌ای در این بازه داده ندارد' });
    var tot = d.totals || {};
    $('#sa-tfoot').innerHTML = rows.length ? '<tr><th colspan="2">جمع</th><th class="n">' + moneyU(tot.netSales) + '</th><th class="n">' + (tot.credit ? moneyU(tot.credit) : '—') + '</th><th class="n">' + moneyU(tot.shipped) + '</th><th class="n">' + pctF(tot.foodCostPct) + '</th><th></th></tr>' : '';
  }
  function saPickBranch(id) {
    SA.chb = String(id || ''); $('#sa-chb').value = SA.chb;
    saCharts(); saTable();
    $('#sa-ch-main').closest('.card').scrollIntoView({ behavior: UI.motionOk() ? 'smooth' : 'auto', block: 'start' });
  }
  function saToggleFetch(open) {
    var box = $('#sa-fetchbox');
    box.hidden = open == null ? !box.hidden : !open;
    $('#sa-fetch-open').setAttribute('aria-expanded', String(!box.hidden));
  }
  /* «دریافت فروش» سپیدز (کار پس‌زمینه‌ی سرور + پیشرفت هر ثانیه): مشترک بین این صفحه و کارت داشبورد.
     ui: { prog, st, btn (المان‌ها)، done() بعد از موفقیت، timer } */
  var SA_FETCH = { prog: function () { return $('#sa-fprog'); }, st: function () { return $('#sa-fstatus'); }, btn: function () { return $('#sa-fstart'); }, done: function () { loadSales(); }, timer: null };
  /** سقف روزهای هر درخواست «دریافت فروش» — همان SepidzSalesService.MaxRangeDays سرور (۹۳). */
  var SEPIDZ_MAX_FETCH_DAYS = 93;
  /** بازه را به بخش‌های پیاپی حداکثر max روزه (قدیمی‌تر اول) می‌شکند؛ بازه‌ی نامعتبر دست‌نخورده می‌ماند تا پیام خود سرور نمایش داده شود. */
  function sepidzChunks(f, t, max) {
    max = max || SEPIDZ_MAX_FETCH_DAYS;
    if (!/^\d{4}-\d{2}-\d{2}$/.test(f || '') || !/^\d{4}-\d{2}-\d{2}$/.test(t || '') || f > t || daysBetween(f, t) <= max) return [[f, t]];
    var out = [], s = f;
    while (s <= t) { var e = isoAdd(s, max - 1); if (e > t) e = t; out.push([s, e]); s = isoAdd(e, 1); }
    return out;
  }
  /** بازه‌ی بلندتر از سقف سرور: بخش‌ها پشت سر هم (هر بخش یک کار سرور؛ بخش بعد پس از پایان موفق قبلی). اولین خطا متوقف می‌کند. */
  async function sepidzStartFetch(f, t, ui) {
    var chunks = sepidzChunks(f, t);
    ui.run = { chunks: chunks, idx: 0, done: 0, rows: 0, unmapped: [], jobId: null };
    return sepidzStartChunk(ui);
  }
  async function sepidzStartChunk(ui) {
    var run = ui.run, c = run.chunks[run.idx];
    ui.btn().disabled = true;
    var r = await App.post('/api/sepidz/fetch', { from: c[0], to: c[1] });
    if (!r.ok) {
      ui.btn().disabled = false;
      ui.prog().hidden = true;
      ui.st().className = 'status is-err';
      ui.st().textContent = sepidzPart(run) + ((r.data && r.data.message) || 'شروع دریافت ناموفق بود.') + (run.done ? ' (' + fa(run.done) + ' روز اول ذخیره شد.)' : '');
      ui.run = null;
      return;
    }
    run.jobId = r.data && r.data.id;
    sepidzShowJob(r.data, ui);
  }
  /** پیشوند «بخش ۲ از ۴ — » فقط وقتی بازه چندبخشی است. */
  function sepidzPart(run) { return run && run.chunks.length > 1 ? 'بخش ' + fa(run.idx + 1) + ' از ' + fa(run.chunks.length) + ' — ' : ''; }
  function sepidzShowJob(j, ui) {
    var prog = ui.prog(), st = ui.st();
    // کار ادامه‌داده‌شده از جای دیگر (مثلاً fetch/latest) جزو اجرای چندبخشی جاری نیست
    var run = ui.run && ui.run.jobId === j.id ? ui.run : null;
    clearTimeout(ui.timer);
    if (j.state === 'running') {
      var allDays = run && run.chunks.length > 1 ? daysBetween(run.chunks[0][0], run.chunks[run.chunks.length - 1][1]) : j.total;
      var doneDays = (run ? run.done : 0) + (j.done || 0);
      prog.hidden = false;
      prog.querySelector('b').style.width = (allDays ? Math.max(4, Math.round(doneDays / allDays * 100)) : 4) + '%';
      st.className = 'status';
      st.textContent = sepidzPart(run) + 'در حال دریافت: ' + fa(j.done) + ' از ' + fa(j.total) + ' روز' + (j.current ? ' — ' + J.isoToJ(j.current) : '') + '…';
      ui.btn().disabled = true;
      ui.timer = setTimeout(async function () {
        var r = await App.get('/api/sepidz/fetch/' + j.id);
        if (r.ok && r.data) sepidzShowJob(r.data, ui); else { ui.btn().disabled = false; ui.run = null; }
      }, 1000);
      return;
    }
    if (j.state === 'succeeded' && run && run.idx < run.chunks.length - 1) {
      run.done += j.done || 0; run.rows += j.rows || 0;
      (j.unmapped || []).forEach(function (u) { if (run.unmapped.indexOf(u) < 0) run.unmapped.push(u); });
      run.idx++;
      sepidzStartChunk(ui);
      return;
    }
    ui.btn().disabled = false;
    prog.hidden = true;
    if (j.state === 'succeeded') {
      var days = j.done, rows = j.rows, unm = j.unmapped || [];
      if (run) {
        days += run.done; rows += run.rows;
        unm = run.unmapped.concat(unm.filter(function (u) { return run.unmapped.indexOf(u) < 0; }));
      }
      st.className = 'status is-ok';
      st.textContent = 'دریافت شد: ' + fa(days) + ' روز' + (run && run.chunks.length > 1 ? ' در ' + fa(run.chunks.length) + ' بخش' : '') + '، ' + fa(rows) + ' ردیف شعبه×روز' + (unm.length ? ' — نگاشت‌نشده: ' + unm.join('، ') : '') + '.';
      ui.run = null;
      toast('فروش سپیدز دریافت شد');
      ui.done();
    } else {
      var saved = (run ? run.done : 0) + (j.done || 0);
      st.className = 'status is-err';
      st.textContent = sepidzPart(run) + (j.error || 'دریافت ناموفق بود.') + (saved ? ' (' + fa(saved) + ' روز اول ذخیره شد.)' : '');
      ui.run = null;
    }
  }
  async function saStartFetch() {
    var f = J.jval($('#sa-ffrom')), t = J.jval($('#sa-fto'));
    if (!f || !t) return toast('بازه‌ی دریافت را درست وارد کنید.', 1);
    sepidzStartFetch(f, t, SA_FETCH);
  }
  async function saResumeJob() {
    var r = await App.get('/api/sepidz/fetch/latest');
    if (r.ok && r.data && r.data.state === 'running') { saToggleFetch(true); saShowJob(r.data); }
  }
  function saShowJob(j) { SA.job = j; sepidzShowJob(j, SA_FETCH); }

  /* ================= داشبورد: «فروش شعب در برابر مواد ارسالی از مرکز» =================
     همان api/sales-comparison (فروش خالص سپیدز در برابر فاکتورهای فعال ارسالی به شعبه)؛ هیچ محاسبه‌ی تکراری اینجا نیست.
     بازه‌ها شمسی: امروز، هفته‌ی جاری (از شنبه)، ماه و سال شمسی جاری تا امروز، یا بازه‌ی دلخواه. */
  var DS = { per: 'month', data: null, seq: 0, sel: '', ready: false };
  var DS_FETCH = { prog: function () { return $('#ds-fprog'); }, st: function () { return $('#ds-fstatus'); }, btn: function () { return $('#ds-fetch'); }, done: function () { loadDashSales(); }, timer: null };
  function isoAdd(iso, days) { var d = new Date(iso + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + days); return d.toISOString().slice(0, 10); }
  function daysBetween(a, b) { return Math.round((Date.parse(b + 'T12:00:00Z') - Date.parse(a + 'T12:00:00Z')) / 864e5) + 1; }
  /** مرز بازه‌ها به تقویم شمسی؛ «تا» همیشه امروز (روزهای آینده فروشی ندارند). شنبه = اول هفته. */
  function dsPeriodRange(per, today) {
    var t = today || PUB.todayTehran || J.todayTehran(), p = J.jParts(t);
    if (per === 'today') return [t, t];
    if (per === 'week') return [isoAdd(t, -((new Date(t + 'T12:00:00Z').getUTCDay() + 1) % 7)), t];
    if (per === 'year') return [J.jIso(p[0], 1, 1), t];
    return [J.jIso(p[0], p[1], 1), t]; // ماه جاری
  }
  /** دوره‌ی خودکار نمودار یک شعبه: تا ۳۱ روز روزانه، تا ۱۲۰ روز هفتگی، بیشتر ماهانه. */
  function dsGranularity(from, to) { var n = daysBetween(from, to); return n <= 31 ? 'daily' : n <= 120 ? 'weekly' : 'monthly'; }
  function dsRange() {
    if (DS.per === 'custom') return [J.jval($('#ds-from')), J.jval($('#ds-to'))];
    return dsPeriodRange(DS.per);
  }
  function dsQuery() {
    var r = dsRange(), p = new URLSearchParams();
    p.set('from', r[0] || ''); p.set('to', r[1] || '');
    if ($('#ds-branch').value) p.set('branchId', $('#ds-branch').value);
    p.set('granularity', r[0] && r[1] ? dsGranularity(r[0], r[1]) : 'daily');
    p.set('staffMeal', $('#ds-meal').checked ? 'true' : 'false');
    p.set('credit', $('#ds-credit').checked ? 'true' : 'false');
    return p.toString();
  }
  function dsSetPer(per) {
    var prev = DS.per; DS.per = per;
    $$('#ds-per [data-dsp]').forEach(function (b) { b.setAttribute('aria-selected', String(b.dataset.dsp === per)); });
    var custom = per === 'custom';
    if (custom && !J.jval($('#ds-from'))) { var r = dsPeriodRange(prev === 'custom' ? 'month' : prev); J.setJ($('#ds-from'), r[0]); J.setJ($('#ds-to'), r[1]); }
    $('#ds-custom').hidden = !custom;
    if (!custom) loadDashSales();
  }
  /** کارت فقط برای نقش‌هایی که «مقایسه فروش و بهای ارسالی» را می‌بینند؛ با هر بار باز شدن داشبورد تازه می‌شود. */
  async function loadDashSales() {
    var card = $('#d-sales');
    if (!canSee('sales')) { card.hidden = true; return; }
    card.hidden = false;
    if (!dkOn('sales')) return; // پنهان در «سفارشی‌سازی داشبورد»: تا نمایش دوباره چیزی خوانده نمی‌شود
    var r0 = dsRange();
    if (!r0[0] || !r0[1]) { $('#ds-status').className = 'status is-err'; $('#ds-status').textContent = 'بازه‌ی تاریخ را درست وارد کنید.'; return; }
    var seq = ++DS.seq;
    $('#ds-status').className = 'status'; $('#ds-status').textContent = DS.data ? '' : 'در حال دریافت…';
    card.setAttribute('aria-busy', 'true');
    var q = dsQuery();
    var r = await App.get('/api/sales-comparison?' + q);
    if (seq !== DS.seq) return;
    card.removeAttribute('aria-busy');
    $('#ds-range').textContent = J.isoToJ(r0[0]) + (r0[0] === r0[1] ? '' : ' تا ' + J.isoToJ(r0[1])) + ' — ' + fa(daysBetween(r0[0], r0[1])) + ' روز';
    if (!r.ok) {
      // مثل بازه‌ی دلخواه بیش از ۴۰۰ روز: پیام خود سرور
      DS.data = null;
      $('#ds-status').className = 'status is-err';
      $('#ds-status').textContent = (r.data && r.data.message) || 'دریافت گزارش فروش شعب ناموفق بود.';
      $('#ds-stats').innerHTML = ''; $('#ds-empty').innerHTML = ''; $('#ds-note').hidden = true; $('#ds-body').hidden = true; $('#ds-xls').disabled = true;
      return;
    }
    $('#ds-status').textContent = '';
    DS.data = r.data; DS.q = q;
    renderDashSales();
  }
  function dsBranchOptions(d) {
    var sel = $('#ds-branch'), keep = sel.value;
    sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (d.branchOptions || []).map(function (b) {
      return '<option value="' + b.id + '">' + esc(b.title) + (b.isActive ? '' : ' (غیرفعال)') + '</option>';
    }).join('');
    sel.value = keep;
  }
  function dsStat(label, valHtml, hint, accent) {
    return '<div class="ds-stat' + (accent ? ' accent' : '') + '"><span class="l">' + esc(label) + '</span><b>' + valHtml + '</b>' + (hint ? '<span class="h" title="' + esc(hint) + '">' + esc(hint) + '</span>' : '') + '</div>';
  }
  /** مبلغ کوتاه K/M/B با واحد (متن کامل در title) — جای تنگ کاشی. */
  function dsAmt(n) { return '<span title="' + esc(moneyT(n)) + '">' + esc(UI.compactNum(inCur(n || 0))) + '</span><small>' + esc(cur()) + '</small>'; }
  /** درصد غیرعادی نسبت به میانه‌ی ردیف‌ها (حداقل ۳ ردیف درصددار): بالاتر از ۱٫۲۵× یا پایین‌تر از ۰٫۷۵× میانه و دست‌کم ۳ واحد فاصله. */
  function dsOutliers(values) {
    var v = values.filter(function (x) { return x != null; }).sort(function (a, b) { return a - b; });
    if (v.length < 3) return function () { return ''; };
    var m = v.length % 2 ? v[(v.length - 1) / 2] : (v[v.length / 2 - 1] + v[v.length / 2]) / 2;
    return function (x) { return x == null ? '' : x > m * 1.25 && x - m >= 3 ? 'hi' : x < m * 0.75 && m - x >= 3 ? 'lo' : ''; };
  }
  function renderDashSales() {
    var d = DS.data; if (!d) return;
    dsBranchOptions(d);
    var one = !!$('#ds-branch').value, tot = d.totals || {};
    var withSales = (d.branches || []).filter(function (b) { return b.total.netSales > 0; }).length;
    var activeN = (d.branchOptions || []).filter(function (b) { return b.isActive; }).length;
    $('#ds-stats').innerHTML =
      dsStat('جمع فروش', dsAmt(tot.netSales), d.includeCredit ? 'فروش خالص سپیدز (شامل اعتباری)' : 'فروش خالص سپیدز (بدون اعتباری)', true) +
      dsStat('جمع مواد ارسالی از مرکز', dsAmt(tot.shipped), d.includeStaffMeal ? 'فاکتورهای فعال: کالا + غذای پرسنلی' : 'فاکتورهای فعال کالا') +
      dsStat('درصد (مواد ÷ فروش)', esc(pctF(tot.foodCostPct)), tot.foodCostPct == null ? 'فروشی در بازه نیست' : 'کل ' + (one ? 'شعبه' : 'شعب نمایش‌داده‌شده')) +
      (one ? '' : dsStat('شعب دارای فروش', esc(fa(withSales)), 'از ' + fa(activeN) + ' شعبه‌ی فعال'));

    // یادداشت: شعب نگاشت‌نشده‌ی سپیدز و اتصال تنظیم‌نشده
    var notes = [];
    if ((d.unmapped || []).length) notes.push('فروش ' + fa(d.unmapped.length) + ' شعبه‌ی سپیدز به شعبه‌ای نگاشت نشده و در این مقایسه نیست: ' + d.unmapped.map(function (u) { return u.title; }).join('، ') + (canSee('settings') ? ' (تنظیمات ← نگاشت شعب سپیدز)' : '') + '.');
    if (!d.configured && d.hasAnySales) notes.push('اتصال سپیدز تنظیم نشده؛ فقط فروش‌های قبلاً دریافت‌شده نمایش داده می‌شوند.');
    $('#ds-note').hidden = !notes.length; $('#ds-note').textContent = notes.join(' ');

    var empty = $('#ds-empty'), body = $('#ds-body');
    if (!d.configured && !d.hasAnySales) {
      empty.innerHTML = emptyCard('plug-off', 'اتصال سپیدز تنظیم نشده', canSee('settings') ? 'نشانی، کاربر گزارش و شعبه‌ی ورود سپیدز را در تنظیمات وارد و «تست اتصال» را بزنید.' : 'از مدیر سیستم بخواهید اتصال سپیدز را در تنظیمات وارد کند.', [['settings', 'settings', 'تنظیم اتصال سپیدز']]);
      $('#ds-stats').innerHTML = ''; body.hidden = true; $('#ds-xls').disabled = true; return;
    }
    if (!d.hasSalesInRange) {
      empty.innerHTML = '<div class="empty-st dash-empty"><span class="ei">' + UI.icon('cloud-download') + '</span><b>فروشی برای این بازه دریافت نشده</b>' +
        '<span>' + (d.lastSaleDate ? 'آخرین روز فروش دریافت‌شده: ' + J.isoToJ(d.lastSaleDate) + '. ' : '') + (d.configured ? 'فروش این بازه را از سپیدز دریافت کنید (بازه‌ی بلندتر از ۹۳ روز خودکار در چند بخش دریافت می‌شود).' : '') + '</span>' +
        (d.configured ? '<div class="btn-row"><button type="button" class="btn soft sm" id="ds-fetch">' + UI.icon('cloud-download') + 'دریافت فروش از سپیدز</button></div>' +
          '<div class="progress" id="ds-fprog" hidden><b></b></div><div class="status" id="ds-fstatus" role="status"></div>' : '') + '</div>';
      var fb = $('#ds-fetch');
      if (fb) fb.onclick = function () { var r = dsRange(); sepidzStartFetch(r[0], r[1], DS_FETCH); };
      body.hidden = true;
      $('#ds-xls').disabled = !(d.branches || []).length;
      return;
    }
    empty.innerHTML = '';
    body.hidden = false;
    $('#ds-xls').disabled = false;
    dsChart(); dsTable();
  }
  /** ردیف‌های نمودار/جدول: همه‌ی شعب → هر شعبه؛ یک شعبه → دوره‌های بازه (روزانه/هفتگی/ماهانه). */
  function dsRows() {
    var d = DS.data;
    if ($('#ds-branch').value) return (d.overall || []).map(function (x) { return { key: x.key, label: d.granularity === 'monthly' ? faDigits(x.label) : J.isoToJ(x.key) + (x.end !== x.key ? ' تا ' + J.isoToJ(x.end) : ''), short: saX(d, d.overall, d.overall.indexOf(x)), t: x }; });
    return (d.branches || []).filter(function (b) { return b.total.netSales > 0 || b.total.shipped > 0; })
      .map(function (b) { return { key: String(b.branchId), label: b.title, short: b.title.replace(/^انبار شعبه\s*/, ''), t: b.total, mapped: b.hasMapping }; });
  }
  function dsChart() {
    var d = DS.data, rows = dsRows(), one = !!$('#ds-branch').value, host = $('#ds-chart');
    var names = ['فروش', 'مواد ارسالی از مرکز', 'درصد (مواد ÷ فروش)'], colors = ['--chart-1', '--chart-3', '--chart-2'];
    if (!rows.length) { host.innerHTML = UI.emptyBlock({ icon: 'chart-bar', title: 'داده‌ای برای نمودار نیست' }); $('#ds-legend').innerHTML = ''; return; }
    var gl = { daily: 'روزانه', weekly: 'هفتگی', monthly: 'ماهانه' }[d.granularity] || '';
    UI.comboChart(host, {
      labels: rows.map(function (x) { return x.short; }), unit: cur(), height: 280,
      bars: [
        { name: names[0], color: 'var(' + colors[0] + ')', values: rows.map(function (x) { return inCur(x.t.netSales); }) },
        { name: names[1], color: 'var(' + colors[1] + ')', values: rows.map(function (x) { return inCur(x.t.shipped); }) }
      ],
      line: { name: names[2], color: 'var(' + colors[2] + ')', values: rows.map(function (x) { return x.t.foodCostPct; }) },
      lineLabels: !one || rows.length <= 16,
      tip: function (i) {
        var x = rows[i];
        return '<div>' + esc(x.label) + '</div>' +
          '<div><i style="background:var(--chart-1)"></i>فروش: <b>' + esc(moneyT(x.t.netSales)) + '</b></div>' +
          '<div><i style="background:var(--chart-3)"></i>مواد ارسالی: <b>' + esc(moneyT(x.t.shipped)) + '</b></div>' +
          '<div><i style="background:var(--chart-2)"></i>درصد: <b>' + esc(pctF(x.t.foodCostPct)) + '</b></div>' +
          (x.mapped === false ? '<div class="tip-sub">به شعبه‌ی سپیدزی نگاشت نشده</div>' : '');
      },
      ariaPoint: function (i) { var x = rows[i]; return x.label + ': فروش ' + moneyT(x.t.netSales) + '، مواد ارسالی ' + moneyT(x.t.shipped) + '، ' + pctF(x.t.foodCostPct); },
      ariaLabel: one ? 'فروش و مواد ارسالی ' + gl + ' شعبه‌ی انتخاب‌شده، با درصد' : 'فروش و مواد ارسالی هر شعبه، با درصد مواد به فروش'
    });
    $('#ds-legend').innerHTML = names.map(function (n, i) { return '<span style="--c:var(' + colors[i] + ')">' + esc(n) + (i === 2 ? ' — محور چپ' : '') + '</span>'; }).join('') +
      (one ? '<span class="muted" style="--c:transparent">دوره: ' + esc(gl) + '</span>' : '');
  }
  function dsTable() {
    var d = DS.data, rows = dsRows(), one = !!$('#ds-branch').value, tot = d.totals || {};
    var flag = dsOutliers(rows.map(function (x) { return x.t.foodCostPct; }));
    $('#ds-th1').textContent = one ? 'دوره' : 'شعبه';
    $('#ds-tbody').innerHTML = rows.map(function (x) {
      var f = flag(x.t.foodCostPct);
      return '<tr' + (one ? '' : ' class="click" data-dsb="' + x.key + '" tabindex="0"') + '><td>' + esc(x.label) + (x.mapped === false ? ' <span class="tag cycle">نگاشت نشده</span>' : '') + '</td>' +
        '<td class="n">' + moneyU(x.t.netSales) + '</td><td class="n">' + moneyU(x.t.shipped) + '</td>' +
        '<td class="n"><span class="ds-pct' + (f ? ' ' + f : '') + '"' + (f ? ' title="' + (f === 'hi' ? 'به‌طور محسوس بالاتر از میانه' : 'به‌طور محسوس پایین‌تر از میانه') + '"' : '') + '>' + pctF(x.t.foodCostPct) + '</span></td></tr>';
    }).join('') || UI.emptyRow(4, { icon: 'building-store', title: 'داده‌ای در این بازه نیست' });
    $('#ds-tfoot').innerHTML = rows.length ? '<tr><th>جمع</th><th class="n">' + moneyU(tot.netSales) + '</th><th class="n">' + moneyU(tot.shipped) + '</th><th class="n">' + pctF(tot.foodCostPct) + '</th></tr>' : '';
    $('#ds-hint').textContent = 'مبالغ به ' + cur() + '. درصد = مواد ارسالی ÷ فروش × ۱۰۰؛ درصدهای به‌طور محسوس بالاتر/پایین‌تر از میانه‌ی ' + (one ? 'دوره‌ها' : 'شعب') + ' رنگی‌اند.' + (one ? '' : ' برای دیدن روند یک شعبه روی ردیف آن بزنید.');
  }
  function dsPickBranch(id) { $('#ds-branch').value = String(id); loadDashSales(); }

  /* ================= داشبورد: «بهای تمام‌شده و فودکاست» =================
     همان api/hifo/cost-trend (ردیف‌های روزانه‌ی تب «فودکاست ٪ (سپیدز)» و نتیجه‌ی کش‌شده‌ی «مدل دوم»)؛ هیچ فرمولی اینجا نیست.
     ماه شمسی: محور همیشه روز ۱ تا آخر ماه (روز بی‌فروش و روزهای آینده = شکاف). مدل دوم فقط با دکمه شروع می‌شود. */
  var DC = { data: null, seq: 0, ready: false, dishes: [], branches: [], selD: [], selB: [], dirty: false, r0: null, timer: null, job: null };
  function dcCanRun() { return ME.role === 'Admin' || ME.role === 'Finance'; }
  function dcToday() { return PUB.todayTehran || J.todayTehran(); }
  function dcInit() {
    if (DC.ready) return;
    DC.ready = true;
    var months = dashMonths();
    $('#dc-month').innerHTML = months.map(function (x) { return '<option value="' + x.key + '">' + esc(x.label) + '</option>'; }).join('') + '<option value="custom">بازه‌ی دلخواه</option>';
    $('#dc-month').value = months[0].key;
    J.setJ($('#dc-from'), months[0].from); J.setJ($('#dc-to'), months[0].to);
  }
  /** بازه‌ی محور (from..to) و بازه‌ی پرس‌وجو (to ماه جاری = امروز) */
  function dcRange() {
    var v = $('#dc-month').value, mo = dashMonths().filter(function (x) { return x.key === v; })[0], t = dcToday();
    if (mo) return { from: mo.from, to: mo.to, qFrom: mo.from, qTo: mo.to > t ? t : mo.to, isMonth: true, label: mo.label };
    var f = J.jval($('#dc-from')), to = J.jval($('#dc-to'));
    if (!f || !to) return null;
    if (f > to) return { err: '«از تاریخ» بعد از «تا تاریخ» است.' };
    if (f > t) return { err: '«از تاریخ» نمی‌تواند بعد از امروز باشد.' };
    // مثل حالت ماه: پرس‌وجو تا امروز، محور تا «تا تاریخ»
    return { from: f, to: to, qFrom: f, qTo: to > t ? t : to, isMonth: false, label: J.isoToJ(f) + ' تا ' + J.isoToJ(to) };
  }
  function dcPickMonth() {
    var v = $('#dc-month').value, mo = dashMonths().filter(function (x) { return x.key === v; })[0];
    if (!mo) { $('#dc-from').focus(); return; }
    J.setJ($('#dc-from'), mo.from); J.setJ($('#dc-to'), mo.to);
    loadDashCost();
  }
  /** «نمایش»: اگر تاریخ‌ها دقیقاً یک ماه فهرست‌اند همان ماه، وگرنه «بازه‌ی دلخواه» */
  function dcGo() {
    var f = J.jval($('#dc-from')), t = J.jval($('#dc-to')), mo = dashMonthOf(f, t);
    $('#dc-month').value = mo && dashMonths().some(function (x) { return x.key === mo.key; }) ? mo.key : 'custom';
    loadDashCost();
  }
  function dcQuery(r0) {
    var p = new URLSearchParams();
    p.set('from', r0.qFrom); p.set('to', r0.qTo);
    if (DC.selB.length) p.set('branchIds', DC.selB.join(','));
    if (DC.selD.length) p.set('pfaIds', DC.selD.join(','));
    return p.toString();
  }

  /* ---- چندانتخابی عمومی (فهرست تیک + خلاصه)؛ hifo.js winChecked/winSummary فقط به #hf-rwin بسته‌اند ---- */
  function msList(el, items, sel, q) {
    var qq = (q || '').trim().toLowerCase();
    var shown = items.filter(function (x) { return !qq || x.label.toLowerCase().indexOf(qq) >= 0 || (x.sub || '').toLowerCase().indexOf(qq) >= 0 || String(x.id) === qq; });
    // انتخاب‌شده‌ها اول
    shown.sort(function (a, b) { return (sel.indexOf(b.id) >= 0) - (sel.indexOf(a.id) >= 0); });
    var more = shown.length > 200 ? shown.length - 200 : 0;
    el.innerHTML = shown.slice(0, 200).map(function (x) {
      return '<label><input type="checkbox" value="' + x.id + '"' + (sel.indexOf(x.id) >= 0 ? ' checked' : '') + '> <span>' + esc(x.label) + '</span>' + (x.sub ? '<small>' + esc(x.sub) + '</small>' : '') + '</label>';
    }).join('') + (shown.length ? '' : '<span class="muted">موردی پیدا نشد</span>') + (more ? '<span class="muted">' + fa(more) + ' مورد دیگر — جستجو را دقیق‌تر کنید</span>' : '');
  }
  function msSummary(items, sel, all, unit) {
    if (!sel.length) return all;
    if (sel.length === 1) { var x = items.filter(function (i) { return i.id === sel[0]; })[0]; return x ? x.label : '#' + sel[0]; }
    return fa(sel.length) + ' ' + unit;
  }
  function dcItems() {
    return {
      d: DC.dishes.map(function (o) { return { id: o.pfaId, label: o.title, sub: o.code }; }),
      b: DC.branches.map(function (o) { return { id: o.id, label: o.title.replace(/^انبار شعبه\s*/, '') }; })
    };
  }
  /** keepLists: فقط خلاصه و برچسب‌ها (تیک تازه‌زده جابه‌جا نشود) */
  function dcFilters(keepLists) {
    var it = dcItems();
    if (!keepLists) {
      msList($('#dc-dish-list'), it.d, DC.selD, $('#dc-dq').value);
      msList($('#dc-branch-list'), it.b, DC.selB, '');
    }
    $('#dc-dish-sum').textContent = msSummary(it.d, DC.selD, 'همه‌ی غذاها', 'غذا');
    $('#dc-branch-sum').textContent = msSummary(it.b, DC.selB, 'همه‌ی شعب', 'شعبه');
    $('#dc-chips').innerHTML = DC.selD.map(function (id) {
      var x = it.d.filter(function (i) { return i.id === id; })[0];
      return '<button type="button" class="dc-chip" data-dcd="' + id + '" title="حذف از فیلتر">' + esc(x ? x.label : '#' + id) + UI.icon('x') + '</button>';
    }).join('') + DC.selB.map(function (id) {
      var x = it.b.filter(function (i) { return i.id === id; })[0];
      return '<button type="button" class="dc-chip br" data-dcb="' + id + '" title="حذف از فیلتر">' + UI.icon('building-store') + esc(x ? x.label : '#' + id) + UI.icon('x') + '</button>';
    }).join('');
  }
  function dcToggle(list, id, on) {
    var i = list.indexOf(id);
    if (on && i < 0) list.push(id);
    if (!on && i >= 0) list.splice(i, 1);
    DC.dirty = true;
  }

  /** کارت فقط برای نقش‌هایی که تب HIFO را می‌بینند (Admin، Finance و Viewer)؛ Warehouse نه. */
  async function loadDashCost() {
    var card = $('#d-cost');
    if (!canSee('hifo')) { card.hidden = true; return; }
    card.hidden = false;
    if (!dkOn('cost')) return; // پنهان در «سفارشی‌سازی داشبورد»: تا نمایش دوباره چیزی خوانده نمی‌شود
    dcInit();
    var r0 = dcRange();
    var st = $('#dc-status');
    if (!r0 || r0.err) {
      ++DC.seq; // پاسخ در راهِ قبلی روی این خطا ننشیند
      var em = r0 ? r0.err : 'بازه‌ی تاریخ را درست وارد کنید.';
      st.className = 'status is-err'; st.textContent = em;
      if (r0) toast(em, 1);
      return;
    }
    var seq = ++DC.seq;
    DC.dirty = false;
    st.className = 'status'; st.textContent = DC.data ? '' : 'در حال دریافت…';
    card.setAttribute('aria-busy', 'true');
    var q = dcQuery(r0);
    var r = await App.get('/api/hifo/cost-trend?' + q);
    if (seq !== DC.seq) return;
    card.removeAttribute('aria-busy');
    $('#dc-range').textContent = r0.label + ' — ' + fa(daysBetween(r0.from, r0.to)) + ' روز' + (r0.qTo !== r0.to ? ' (فروش تا امروز)' : '');
    if (!r.ok) {
      DC.data = null;
      clearTimeout(DC.timer); DC.timer = null; DC.job = null; $('#dc-m2prog').hidden = true;
      var m = (r.data && r.data.message) || 'دریافت بهای تمام‌شده و فودکاست ناموفق بود.';
      st.className = 'status is-err'; st.textContent = m;
      toast(m, 1);
      $('#dc-stats').innerHTML = ''; $('#dc-empty').innerHTML = ''; $('#dc-m2').hidden = true; $('#dc-body').hidden = true;
      return;
    }
    st.textContent = '';
    DC.data = r.data; DC.r0 = r0; DC.q = q;
    DC.dishes = r.data.dishOptions || []; DC.branches = r.data.branchOptions || [];
    dcFilters();
    renderDashCost();
  }
  function dcAmt(n) { return n == null ? '—' : dsAmt(n); }
  function renderDashCost() {
    var d = DC.data; if (!d) return;
    var per = d.period || {}, m2ok = d.model2Status === 'ok';
    $('#dc-stats').innerHTML =
      dsStat('قیمت فروش واحد', dcAmt(per.price), 'Σ فروش خالص ÷ Σ مقدار', true) +
      dsStat('بهای HIFO واحد', dcAmt(per.hifoUnit), 'روزهای دارای HIFO: ' + fa(d.coveredDays) + ' از ' + fa(d.salesDays)) +
      dsStat('فودکاست ٪ مدل اول', esc(pctF(per.fc1)), 'آخرین اجرای HIFO هر روز') +
      dsStat('فودکاست ٪ مدل دوم', esc(pctF(m2ok ? per.fc2 : null)), m2ok ? 'اجرای HIFO ' + J.isoToJ(d.model2EvalDate) : 'رسم نشده');
    dcModel2(d);
    var empty = $('#dc-empty'), body = $('#dc-body');
    if (!d.salesDays) {
      empty.innerHTML = '<div class="empty-st dash-empty"><span class="ei">' + UI.icon('chart-dots-3') + '</span><b>فروشی برای این بازه و فیلترها نیست</b>' +
        '<span>فروش کالا در تب «فودکاست ٪ (سپیدز)» از سپیدز دریافت و به غذاها متصل می‌شود.</span></div>';
      body.hidden = true; return;
    }
    empty.innerHTML = '';
    body.hidden = false;
    dcCharts();
  }
  /** محور: هر روز from..to (ماه = ۱ تا آخر ماه)؛ روز بدون نقطه‌ی سرور = null */
  function dcRows() {
    var d = DC.data, r0 = DC.r0, by = {}, out = [];
    (d.points || []).forEach(function (p) { by[p.date] = p; });
    var n = daysBetween(r0.from, r0.to);
    for (var i = 0; i < n; i++) {
      var iso = isoAdd(r0.from, i), p = by[iso] || { date: iso };
      out.push({ iso: iso, p: p, has: p.quantity > 0 || p.netSales > 0 });
    }
    return out;
  }
  function dcCharts() {
    var d = DC.data, r0 = DC.r0, rows = dcRows(), m2ok = d.model2Status === 'ok';
    var lbl = rows.map(function (x) { return r0.isMonth ? fa(J.jParts(x.iso)[2]) : J.isoToJ(x.iso).slice(5); });
    function v(x, k) { return x.has && x.p[k] != null ? x.p[k] : null; }
    function m(x, k) { var y = v(x, k); return y == null ? null : inCur(y); }
    var C = { price: 'var(--chart-1)', cost: 'var(--chart-3)', fc1: 'var(--chart-2)', fc2: 'var(--chart-4)' };
    function tip(i) {
      var x = rows[i], p = x.p;
      if (!x.has) return '<div>' + esc(J.isoToJ(x.iso)) + '</div><div class="tip-sub">فروشی ثبت نشده</div>';
      return '<div>' + esc(J.isoToJ(x.iso)) + ' — ' + esc(fa(p.quantity)) + ' عدد</div>' +
        '<div><i style="background:' + C.price + '"></i>قیمت فروش: <b>' + esc(moneyT(p.price)) + '</b></div>' +
        '<div><i style="background:' + C.cost + '"></i>بهای HIFO: <b>' + esc(moneyT(p.hifoUnit)) + '</b></div>' +
        '<div><i style="background:' + C.fc1 + '"></i>فودکاست مدل اول: <b>' + esc(pctF(p.fc1)) + '</b></div>' +
        (m2ok ? '<div><i style="background:' + C.fc2 + '"></i>فودکاست مدل دوم: <b>' + esc(pctF(p.fc2)) + '</b></div>' : '') +
        (p.hifoUnit == null ? '<div class="tip-sub">بهای HIFO برای این روز نیست</div>' : '');
    }
    function aria(i) {
      var x = rows[i], p = x.p;
      return J.isoToJ(x.iso) + (x.has ? ': قیمت ' + moneyT(p.price) + '، بهای HIFO ' + moneyT(p.hifoUnit) + '، مدل اول ' + pctF(p.fc1) + (m2ok ? '، مدل دوم ' + pctF(p.fc2) : '') : ': بدون فروش');
    }
    var pctLines = [{ name: 'فودکاست ٪ مدل اول', color: C.fc1, values: rows.map(function (x) { return v(x, 'fc1'); }) }];
    if (m2ok) pctLines.push({ name: 'فودکاست ٪ مدل دوم', color: C.fc2, dash: true, values: rows.map(function (x) { return v(x, 'fc2'); }) });
    UI.comboChart($('#dc-chart'), {
      labels: lbl, unit: cur(), height: 290,
      bars: [
        { name: 'قیمت فروش', color: C.price, values: rows.map(function (x) { return m(x, 'price'); }) },
        { name: 'بهای HIFO', color: C.cost, values: rows.map(function (x) { return m(x, 'hifoUnit'); }) }
      ],
      lines: pctLines, lineLabels: false, tip: tip, ariaPoint: aria,
      ariaLabel: 'قیمت فروش و بهای HIFO واحد هر روز (ستون) با فودکاست ٪ (خط)'
    });
    UI.comboChart($('#dc-trend'), {
      labels: lbl, unit: cur(), height: 260, bars: [],
      lines: [
        { name: 'قیمت فروش', color: C.price, money: true, values: rows.map(function (x) { return m(x, 'price'); }) },
        { name: 'بهای HIFO', color: C.cost, money: true, values: rows.map(function (x) { return m(x, 'hifoUnit'); }) }
      ].concat(pctLines), tip: tip, ariaPoint: aria,
      ariaLabel: 'روند قیمت فروش، بهای HIFO و فودکاست ٪'
    });
    var lg = [['قیمت فروش', C.price], ['بهای HIFO واحد', C.cost], ['فودکاست ٪ مدل اول', C.fc1]].concat(m2ok ? [['فودکاست ٪ مدل دوم (خط‌چین)', C.fc2]] : []);
    $('#dc-legend').innerHTML = lg.map(function (x, i) { return '<span style="--c:' + x[1] + '">' + esc(x[0]) + (i < 2 ? ' — محور راست' : ' — محور چپ') + '</span>'; }).join('');
    $('#dc-legend2').innerHTML = $('#dc-legend').innerHTML;
    $('#dc-hint').textContent = 'مبالغ به ' + cur() + '؛ ' + (DC.selD.length ? '' : 'همه‌ی غذاهای متصل با وزن فروش؛ ') +
      'قیمت = Σ فروش خالص ÷ Σ مقدار؛ بهای HIFO = Σ مقدار×HIFO ÷ Σ مقدار روزهای دارای HIFO؛ فودکاست = Σ مقدار×HIFO ÷ Σ فروش خالص همان روزها. ' +
      'روزهای بدون فروش خالی‌اند (صفر نیستند).';
  }
  /** مدل دوم: یادداشت، دکمه‌ی «محاسبه‌ی مدل دوم» (Admin و Finance) و پیشرفت کار در جریان */
  function dcModel2(d) {
    var box = $('#dc-m2'), btn = $('#dc-m2run');
    box.hidden = !d.model2Note;
    $('#dc-m2note').textContent = d.model2Note || '';
    btn.hidden = !(d.model2Status === 'notComputed' && dcCanRun());
    btn.disabled = false;
    btn.parentNode.hidden = btn.hidden;
    if (d.model2Status === 'running' && d.model2JobId && dcCanRun()) {
      if (DC.job !== d.model2JobId) { DC.job = d.model2JobId; dcPoll({ id: d.model2JobId, status: 'Running', message: 'در حال محاسبه…', done: 0, total: 0 }); }
    } else if (d.model2Status === 'running') {
      // Viewer نمی‌تواند model2/runs را بپرسد: همین کارت هر ۵ ثانیه تا عوض شدن وضعیت دوباره خوانده می‌شود
      clearTimeout(DC.timer); DC.job = null;
      DC.timer = setTimeout(function () { if (DC.data && DC.data.model2Status === 'running') loadDashCost(); }, 5000);
    } else if (d.model2Status !== 'running') {
      clearTimeout(DC.timer); DC.job = null; $('#dc-m2prog').hidden = true;
      var ms = $('#dc-m2status'); ms.className = 'status'; ms.textContent = '';
    }
  }
  /** کارت «تحلیل تغییر فودکست»؛ منطق نمایش در js/fc-change.js است و این فقط نمایش/پنهان و بارگذاری را مدیریت می‌کند. */
  function loadDashFcChange() {
    var card = $('#d-fcchange');
    if (!card) return;
    if (!canSee('hifo')) { card.hidden = true; return; }
    card.hidden = false;
    if (!dkOn('fcchange')) return; // پنهان در «سفارشی‌سازی داشبورد»
    if (window.FcChangeCard) window.FcChangeCard.load();
  }
  async function dcStartModel2() {
    // فیلترهای نتیجه‌ی نمایش‌داده‌شده (نه انتخاب فعلی فرم)؛ اگر انتخاب عوض شده، اول همان را نمایش بده
    var d = DC.data; if (!d) return;
    if (DC.dirty) { toast('فیلترها عوض شده‌اند؛ اول نتیجه‌ی تازه نمایش داده می‌شود.'); return loadDashCost(); }
    var btn = $('#dc-m2run'); btn.disabled = true;
    UI.status($('#dc-m2status'), 'در حال شروع محاسبه‌ی مدل دوم…');
    var r = await App.post('/api/hifo/cost-trend/model2', { from: d.from, to: d.to, branchIds: (d.branchIds || []).slice(), pfaIds: (d.pfaIds || []).slice() });
    if (!r.ok || !r.data) {
      btn.disabled = false;
      var m = (r.data && r.data.message) || 'شروع محاسبه‌ی مدل دوم ناموفق بود.';
      UI.status($('#dc-m2status'), m, 'err'); return toast(m, 1);
    }
    DC.job = r.data.id;
    dcPoll(r.data);
  }
  function dcPoll(j) {
    clearTimeout(DC.timer); DC.timer = null;
    if (j.id !== DC.job) return;
    var prog = $('#dc-m2prog');
    if (j.status === 'Running') {
      prog.hidden = false;
      prog.querySelector('b').style.width = (j.total > 0 ? 5 + 90 * j.done / j.total : 4) + '%';
      UI.status($('#dc-m2status'), j.message + (j.total > 0 ? ' — ' + fa(j.done) + ' از ' + fa(j.total) : ''));
      DC.timer = setTimeout(async function () {
        var s = await App.get('/api/hifo/model2/runs/' + j.id);
        if (s.ok && s.data) return dcPoll(s.data);
        if (!s.ok && (s.status === 0 || s.status >= 500)) { DC.timer = setTimeout(function () { dcPoll(j); }, 2000); return; }
        prog.hidden = true; $('#dc-m2run').disabled = false;
        UI.status($('#dc-m2status'), (s.data && s.data.message) || 'وضعیت محاسبه دریافت نشد.', 'err');
      }, 1000);
      return;
    }
    prog.querySelector('b').style.width = '100%';
    setTimeout(function () { prog.hidden = true; }, 500);
    DC.job = null;
    if (j.status === 'Failed') { $('#dc-m2run').disabled = false; UI.status($('#dc-m2status'), j.message, 'err'); return toast(j.message, 1); }
    toast('مدل دوم محاسبه شد');
    loadDashCost(); // نتیجه از کش همان فیلترها
  }

  /* ---------- تنظیمات: «دستیار هوشمند (Gemini)» (فقط Admin). کلید فقط‌نوشتنی است؛ سرور فقط hasApiKey برمی‌گرداند ---------- */
  function asStatus(text, kind) { var s = $('#as-status'); s.className = 'status' + (kind ? ' is-' + kind : ''); s.textContent = text || ''; }
  function asFill(d) {
    $('#as-on').checked = !!d.enabled; $('#as-model').value = d.model || 'gemini-2.5-flash'; $('#as-key').value = '';
    $('#as-proxy').checked = !!d.useSystemProxy;
    $('#as-keynote').textContent = d.hasApiKey ? 'کلید ذخیره شده است؛ برای تغییر، کلید جدید را وارد کنید.' : 'کلید API هنوز ذخیره نشده.';
    $('#as-clear').hidden = !d.hasApiKey;
  }
  async function loadAssistantSettings() {
    var r = await App.get('/api/assistant/settings');
    if (r.ok && r.data) asFill(r.data);
  }
  async function saveAssistantSettings(clearKey) {
    var b = $('#as-save'); b.disabled = true;
    var r = await App.put('/api/assistant/settings', {
      enabled: $('#as-on').checked, model: $('#as-model').value.trim(), apiKey: clearKey ? '' : $('#as-key').value.trim(),
      clearApiKey: !!clearKey, useSystemProxy: $('#as-proxy').checked
    });
    b.disabled = false;
    if (!r.ok) return asStatus((r.data && r.data.message) || 'ذخیره ناموفق بود.', 'err');
    asFill(r.data);
    asStatus(r.data.configured ? 'دستیار ذخیره شد و آماده است.' : (r.data.hasApiKey ? 'ذخیره شد؛ دستیار خاموش است.' : 'ذخیره شد؛ برای فعال شدن کلید API لازم است.'), 'ok');
    toast('تنظیمات دستیار ذخیره شد');
    if (window.Assistant && window.Assistant.refresh) window.Assistant.refresh();
  }

  // تست اتصال با مقادیر فرم (کلید خالی = کلید ذخیره‌شده)؛ چیزی ذخیره نمی‌شود
  async function testAssistant() {
    var b = $('#as-test'); b.disabled = true; asStatus('در حال تست اتصال به Gemini…');
    var r = await App.post('/api/assistant/test-connection', {
      model: $('#as-model').value.trim(), apiKey: $('#as-key').value.trim(), useSystemProxy: $('#as-proxy').checked
    });
    b.disabled = false;
    if (!r.ok) return asStatus((r.data && r.data.message) || 'اتصال به Gemini ناموفق بود.', 'err');
    asStatus(r.data.message, 'ok');
  }

  /* ---------- تنظیمات: «اتصال سپیدز» و «نگاشت شعب سپیدز» (فقط Admin) ---------- */
  var SZ = { set: null, branches: null, maps: null, appBranches: [] };
  function szStatus(text, kind) { var s = $('#sz-status'); s.className = 'status' + (kind ? ' is-' + kind : ''); s.textContent = text || ''; }
  async function loadSepidz() {
    var r = await App.get('/api/sepidz/settings');
    if (!r.ok) return;
    SZ.set = r.data;
    $('#sz-base').value = SZ.set.baseUrl || ''; $('#sz-user').value = SZ.set.username || ''; $('#sz-pass').value = '';
    $('#sz-passnote').textContent = SZ.set.hasPassword ? 'رمز سپیدز ذخیره شده است؛ برای تغییر، رمز جدید را وارد کنید.' : 'رمز سپیدز هنوز ذخیره نشده.';
    $('#sz-night-on').checked = !!SZ.set.nightlyEnabled; $('#sz-night').value = SZ.set.nightlyTime || '05:00';
    szBranchSelect();
    var m = await App.get('/api/sepidz/mappings');
    if (m.ok && m.data) { SZ.maps = m.data.mappings; SZ.appBranches = m.data.appBranches || []; szMaps(); }
  }
  function szBranchSelect() {
    var sel = $('#sz-branch'), id = SZ.set ? SZ.set.loginBranchId : 0, list = SZ.branches || [];
    var opts = '<option value="0">' + (list.length ? '— انتخاب —' : '— ابتدا «تست اتصال» —') + '</option>' + list.map(function (b) { return '<option value="' + b.id + '">' + esc(b.title) + ' (#' + b.id + ')</option>'; }).join('');
    if (id && !list.some(function (b) { return b.id === id; })) opts += '<option value="' + id + '">' + esc(SZ.set.loginBranchTitle || ('شعبه')) + ' (#' + id + ')</option>';
    var keep = sel.value;
    sel.innerHTML = opts;
    sel.value = keep && keep !== '0' && sel.querySelector('option[value="' + keep + '"]') ? keep : String(id || 0);
  }
  function szForm() {
    var sel = $('#sz-branch'), opt = sel.options[sel.selectedIndex];
    return {
      baseUrl: $('#sz-base').value.trim(), username: $('#sz-user').value.trim(), password: $('#sz-pass').value,
      loginBranchId: Number(sel.value) || 0, loginBranchTitle: Number(sel.value) && opt ? opt.textContent.replace(/\s*\(#\d+\)$/, '') : '',
      nightlyEnabled: $('#sz-night-on').checked, nightlyTime: $('#sz-night').value || '05:00'
    };
  }
  async function saveSepidz() {
    var b = $('#sz-save'); b.disabled = true;
    var r = await App.put('/api/sepidz/settings', szForm());
    b.disabled = false;
    if (!r.ok) return szStatus((r.data && r.data.message) || 'ذخیره ناموفق بود.', 'err');
    SZ.set = r.data; $('#sz-pass').value = '';
    $('#sz-passnote').textContent = SZ.set.hasPassword ? 'رمز سپیدز ذخیره شده است؛ برای تغییر، رمز جدید را وارد کنید.' : 'رمز سپیدز هنوز ذخیره نشده.';
    szStatus(SZ.set.configured ? 'اتصال سپیدز ذخیره شد.' : 'ذخیره شد؛ برای فعال شدن، کاربر، رمز و شعبه‌ی ورود لازم است.', 'ok');
    toast('اتصال سپیدز ذخیره شد');
  }
  async function testSepidz() {
    var b = $('#sz-test'); b.disabled = true; szStatus('در حال تست اتصال سپیدز…');
    var r = await App.post('/api/sepidz/test-connection', szForm());
    b.disabled = false;
    if (!r.ok) return szStatus((r.data && r.data.message) || 'اتصال به سپیدز ناموفق بود.', 'err');
    SZ.branches = r.data.branches || []; SZ.maps = r.data.mappings || []; SZ.appBranches = r.data.appBranches || [];
    szBranchSelect(); szMaps();
    szStatus(r.data.message, r.data.loggedIn ? 'ok' : '');
  }
  function szMaps() {
    var maps = SZ.maps || [], br = SZ.appBranches || [];
    $('#sz-msave').disabled = !maps.length;
    $('#sz-maps').innerHTML = maps.map(function (m) {
      var val = m.ignored ? 'ignore' : (m.branchId ? String(m.branchId) : '');
      var opts = '<option value=""' + (val === '' ? ' selected' : '') + '>— نگاشت نشده —</option>' + br.map(function (b) {
        return '<option value="' + b.id + '"' + (val === String(b.id) ? ' selected' : '') + '>' + esc(b.title) + (b.isActive ? '' : ' (غیرفعال)') + (m.suggestedBranchId === b.id ? ' ★' : '') + '</option>';
      }).join('') + '<option value="ignore"' + (val === 'ignore' ? ' selected' : '') + '>نادیده</option>';
      return '<tr><td>' + esc(m.sepidzTitle) + ' <small class="muted">#' + fa(m.sepidzBranchId) + '</small></td>' +
        '<td><label class="sr-only" for="szm-' + m.sepidzBranchId + '">شعبه‌ی ERP برای ' + esc(m.sepidzTitle) + '</label><select id="szm-' + m.sepidzBranchId + '" data-szm="' + m.sepidzBranchId + '">' + opts + '</select></td>' +
        '<td><span class="badge">' + esc(m.sourceLabel) + '</span></td></tr>';
    }).join('') || UI.emptyRow(3, { icon: 'arrows-exchange', title: 'هنوز شعبه‌ای از سپیدز خوانده نشده', hint: '«تست اتصال» را بزنید.' });
  }
  async function saveSepidzMaps() {
    var ups = $$('#sz-maps select[data-szm]').map(function (s) {
      return { sepidzBranchId: Number(s.dataset.szm), ignored: s.value === 'ignore', branchId: s.value && s.value !== 'ignore' ? Number(s.value) : null };
    });
    var b = $('#sz-msave'); b.disabled = true;
    var r = await App.put('/api/sepidz/mappings', ups);
    b.disabled = false;
    if (!r.ok) return toast((r.data && r.data.message) || 'ذخیره‌ی نگاشت ناموفق بود.', 1);
    SZ.maps = r.data.mappings; SZ.appBranches = r.data.appBranches || []; szMaps();
    toast('نگاشت شعب سپیدز ذخیره شد');
  }

  /* ================= ترجیحات ظاهری (localStorage؛ همیشه با try/catch و پیش‌فرض) =================
     همه برای هر کاربر: ui.nav.groups.<username>، ui.nav.compact.<username>، ui.hints.<username>، ui.dash.<username>.
     کلیدهای سراسری قدیمی (ui.nav.groups، ui.nav.compact، ui.hints) فقط یک‌بار به‌عنوان مقدار اولیه خوانده می‌شوند.
     فقط ظاهر؛ هیچ داده یا API‌ای عوض نمی‌شود. */
  function uiGet(k, def) { try { var v = window.localStorage.getItem(k); return v == null ? def : v; } catch (e) { return def; } }
  function uiSet(k, v) { try { window.localStorage.setItem(k, v); } catch (e) { } }
  function uiDel(k) { try { window.localStorage.removeItem(k); } catch (e) { } }
  function uiJsonStr(v) { try { var o = JSON.parse(v || 'null'); return o && typeof o === 'object' ? o : null; } catch (e) { return null; } }
  function uiJson(k) { return uiJsonStr(uiGet(k, '')); }
  function uiUser() { return ME.username || (window.Session && Session.get ? Session.get('username') : '') || '_'; }
  /** مقدار کاربرمحور؛ اگر نبود، کلید سراسری قدیمی یک‌بار به کلید کاربر منتقل می‌شود */
  function uiUserGet(base) {
    var key = base + '.' + uiUser(), v = uiGet(key, null);
    if (v == null) { v = uiGet(base, null); if (v != null) uiSet(key, v); }
    return v;
  }
  function uiUserSet(base, v) { uiSet(base + '.' + uiUser(), v); }

  /* ---------- منوی کناری: گروه‌های تاشو و حالت فقط‌آیکن ---------- */
  var NAV_DEF = { prices: true, invoices: true, reports: true, base: false };
  var NAV = { open: {} };
  // نام گروه‌های قبلی منو تا جستجوی بالا با همان واژه‌ها هم صفحه را پیدا کند
  var NAV_ALIAS = { dashboard: 'نمای کلی', settings: 'مدیریت', users: 'مدیریت', history: 'گزارش', kardex: 'گزارش', sales: 'گزارش', openings: 'قیمت‌ها', manualprices: 'قیمت‌ها' };
  /** نام گروه یک دکمه‌ی منو (برای مسیر بالای صفحه و جستجوی بالا) */
  function navGroupLabel(b) {
    var g = b.closest('.nav-group'), l = g && (g.querySelector('.nl-t') || g.querySelector('.nav-label'));
    return l ? l.textContent.trim() : '';
  }
  function navSetGroup(g, open) {
    var h = g && g.querySelector('.nav-gh'), items = g && g.querySelector('.nav-items');
    if (!h || !items) return;
    h.setAttribute('aria-expanded', String(open));
    items.hidden = !open;
  }
  /** بعد از پایان تغییر عرض منو (یا حداکثر ۴۰۰ms): نمودارها و نشانگر منو با عرض تازه */
  function navAfterResize() {
    var side = $('#side'), done = false, t = null;
    function fire() { if (done) return; done = true; clearTimeout(t); side.removeEventListener('transitionend', onEnd); window.dispatchEvent(new Event('resize')); }
    function onEnd(e) { if (e.target === side) fire(); }
    side.addEventListener('transitionend', onEnd);
    t = setTimeout(fire, 400);
  }
  function navCompact(on, save) {
    document.documentElement.classList.toggle('nav-compact', on);
    var b = $('#side-compact');
    if (b) {
      b.querySelector('span').textContent = on ? 'باز کردن منو' : 'جمع کردن منو';
      b.title = on ? 'باز کردن منو (نمایش نام صفحه‌ها)' : 'جمع کردن منو (فقط آیکن)';
    }
    // در حالت فقط‌آیکن نام هر صفحه tooltip دکمه است
    $$('#nav button[data-v]').forEach(function (x) { if (on) x.title = x.textContent.trim(); else x.removeAttribute('title'); });
    if (save) { uiUserSet('ui.nav.compact', on ? '1' : '0'); navAfterResize(); }
    UI.navIndicator();
  }
  function navInit() {
    var saved = uiJsonStr(uiUserGet('ui.nav.groups')) || {};
    Object.keys(NAV_DEF).forEach(function (k) { NAV.open[k] = typeof saved[k] === 'boolean' ? saved[k] : NAV_DEF[k]; });
    $$('#nav .nav-group[data-ng]').forEach(function (g) { navSetGroup(g, NAV.open[g.dataset.ng] !== false); });
    // ui.js سرگروه‌ها (.nav-gh) را صفحه نمی‌داند (منوی کشویی بسته نمی‌شود)؛ رویداد به document هم می‌رسد
    $$('#nav .nav-gh').forEach(function (h) {
      h.addEventListener('click', function () {
        var g = h.closest('.nav-group'), open = h.getAttribute('aria-expanded') !== 'true';
        navSetGroup(g, open);
        NAV.open[g.dataset.ng] = open;
        uiUserSet('ui.nav.groups', JSON.stringify(NAV.open));
        UI.navIndicator();
      });
    });
    navCompact(uiUserGet('ui.nav.compact') === '1', false);
    $('#side-compact').addEventListener('click', function () { navCompact(!document.documentElement.classList.contains('nav-compact'), true); });
  }

  /* ---------- راهنماهای تاشو: هر پاراگراف راهنما پشت «؟» کنار عنوان کارتش (متن هرگز حذف یا بازنویسی نمی‌شود) ----------
     هر بار که متن پاراگراف عوض شود (حتی یادداشت‌هایی که JS بعداً پر می‌کند، مثل #ds-hint) دوباره سنجیده می‌شود:
     حداکثر ۹۰ نویسه → همان‌طور دیده می‌شود؛ بلندتر → پشت «؟» با خلاصه‌ی جمله‌ی اول (اگر حداکثر ۹۰ نویسه).
     فقط خط‌های وضعیت زنده data-nohint دارند (#mp-sel). عنوان بالای صفحه (.ph-text)، کشو، دیالوگ و قالب چاپ دست نمی‌خورند. */
  var HX = { all: false, ov: {}, seq: 0 };
  var HX_MAX = 90;
  var HX_SEL = 'p.hint, p.sub, p.note';
  function hxText(p) { return p.textContent.replace(/\s+/g, ' ').trim(); }
  function hxFirst(t) { var m = /^([\s\S]*?[.!?؟])(\s|$)/.exec(t); return m ? m[1].trim() : t; }
  function hxEligible(p) {
    return !p.closest('[data-nohint], .ph-text, .drawer, dialog, .inv, .dk-panel');
  }
  /** نزدیک‌ترین عنوان پیش از راهنما در همان کارت */
  function hxHeading(p) {
    var box = p.closest('.card, .panel'); if (!box) return null;
    var hs = box.querySelectorAll('h2, h3'), best = null;
    for (var i = 0; i < hs.length; i++) {
      var h = hs[i];
      if (h.closest('.card, .panel') !== box || h.contains(p)) continue;
      if (h.compareDocumentPosition(p) & Node.DOCUMENT_POSITION_FOLLOWING) best = h;
    }
    return best;
  }
  function hxLineOf(p) {
    var l = p.previousElementSibling;
    return p.id && l && l.classList.contains('hx-line') && l.dataset.hxfor === p.id ? l : null;
  }
  function hxNewBtn(h) {
    var label = h ? h.textContent.trim() : '', b = document.createElement('button');
    b.type = 'button'; b.className = 'hx-t'; b.textContent = '؟';
    b.dataset.hxg = 'g' + (++HX.seq);
    b.title = 'نمایش یا پنهان کردن راهنما';
    b.setAttribute('aria-label', label ? 'راهنمای «' + label + '»' : 'راهنما');
    return b;
  }
  /** سنجش (دوباره‌ی) یک پاراگراف با متن فعلی‌اش */
  function hxEval(p) {
    if (!p.isConnected || !hxEligible(p)) return;
    var t = hxText(p), line = hxLineOf(p);
    if (t.length <= HX_MAX) {
      p.dataset.hx = 'short';
      p.classList.remove('hx-p', 'hx-open'); delete p.dataset.hxg;
      if (line) line.remove();
      return;
    }
    p.dataset.hx = '1';
    if (!p.id) p.id = 'hx-p' + (++HX.seq);
    if (!line) {
      line = document.createElement('div');
      line.className = 'hx-line hint'; line.dataset.hxfor = p.id;
      line.style.cssText = p.style.cssText;
      p.parentNode.insertBefore(line, p);
    }
    var g = p.dataset.hxg, btn = g ? document.querySelector('.hx-t[data-hxg="' + g + '"]') : null;
    if (!btn) {
      var h = hxHeading(p);
      btn = h && h.querySelector(':scope > .hx-t');
      if (!btn) { btn = hxNewBtn(h); if (h) h.appendChild(btn); else line.insertBefore(btn, line.firstChild); }
    }
    g = btn.dataset.hxg;
    var ids = (btn.getAttribute('aria-controls') || '').split(' ').filter(Boolean);
    if (ids.indexOf(p.id) < 0) { ids.push(p.id); btn.setAttribute('aria-controls', ids.join(' ')); }
    p.dataset.hxg = g; line.dataset.hxg = g;
    p.classList.add('hx-p');
    var first = hxFirst(t), sum = first.length <= HX_MAX && first.length < t.length ? first : '', s = line.querySelector('.hx-sum');
    if (sum) {
      if (!s) { s = document.createElement('span'); s.className = 'hx-sum'; line.appendChild(s); }
      if (s.textContent !== sum) s.textContent = sum;
    } else if (s) s.remove();
  }
  /** «؟»‌ها: شناسه‌ی پاراگراف‌های رفته از aria-controls حذف؛ «؟» بی‌پاراگراف پنهان؛ خط خلاصه‌ی بی‌پاراگراف حذف */
  function hxPrune() {
    $$('.hx-line[data-hxfor]').forEach(function (l) { var p = document.getElementById(l.dataset.hxfor); if (!p || p.previousElementSibling !== l || !p.classList.contains('hx-p')) l.remove(); });
    $$('.hx-t').forEach(function (b) {
      var g = b.dataset.hxg, ids = (b.getAttribute('aria-controls') || '').split(' ').filter(function (id) {
        var p = id && document.getElementById(id); return p && p.classList.contains('hx-p') && p.dataset.hxg === g;
      });
      if (ids.length) b.setAttribute('aria-controls', ids.join(' ')); else b.removeAttribute('aria-controls');
      b.hidden = !ids.length;
    });
  }
  function hxOpen(g) { return Object.prototype.hasOwnProperty.call(HX.ov, g) ? HX.ov[g] : HX.all; }
  function hxApply() {
    $$('[data-hxg]').forEach(function (el) {
      var open = hxOpen(el.dataset.hxg);
      if (el.classList.contains('hx-t')) el.setAttribute('aria-expanded', String(open));
      else el.classList.toggle('hx-open', open);
    });
  }
  function hxSetAll(on, save) {
    HX.all = on; HX.ov = {};
    var b = $('#top-hints');
    if (b) {
      b.setAttribute('aria-pressed', String(on));
      b.title = on ? 'پنهان کردن همه‌ی راهنماها' : 'نمایش همه‌ی راهنماها';
    }
    if (save) uiUserSet('ui.hints', on ? '1' : '0');
    hxApply();
  }
  function hxCollect(n, out) {
    if (n.nodeType !== 1) return;
    if (n.matches(HX_SEL)) out.add(n);
    else if (n.firstElementChild) Array.prototype.forEach.call(n.querySelectorAll(HX_SEL), function (p) { out.add(p); });
  }
  /** یک دسته: سنجش پاراگراف‌ها، پاک‌سازی «؟»ها و یک‌بار اعمال باز/بسته */
  function hxBatch(set) { set.forEach(hxEval); hxPrune(); hxApply(); }
  function hxInit() {
    hxSetAll(uiUserGet('ui.hints') === '1', false);
    $('#top-hints').addEventListener('click', function () { hxSetAll(!HX.all, true); });
    document.addEventListener('click', function (e) {
      var b = e.target.closest('.hx-t'); if (!b) return;
      e.preventDefault();
      HX.ov[b.dataset.hxg] = !hxOpen(b.dataset.hxg);
      hxApply();
    });
    var root = document.querySelector('main .content'); if (!root) return;
    var first = new Set(); hxCollect(root, first); hxBatch(first);
    // راهنماهای ساخته‌شده یا متن‌عوض‌شده با JS (textContent/innerHTML، characterData)؛ درج ظرف‌ها (li/tr/…) هم بررسی می‌شود
    var pend = new Set(), timer = null;
    new MutationObserver(function (ms) {
      ms.forEach(function (m) {
        var tg = m.target.nodeType === 1 ? m.target : m.target.parentElement;
        var hp = tg && tg.closest(HX_SEL); if (hp) pend.add(hp);
        Array.prototype.forEach.call(m.addedNodes, function (n) { hxCollect(n, pend); });
        if (m.removedNodes.length && !hp) pend.add(null); // فقط برای پاک‌سازی
      });
      if (pend.size && !timer) timer = setTimeout(function () {
        timer = null; var a = pend; pend = new Set(); a.delete(null);
        hxBatch(a);
      }, 0);
    }).observe(root, { childList: true, subtree: true, characterData: true });
  }

  /* ---------- داشبورد قابل سفارشی‌سازی (ui.dash.<username>) ---------- */
  var DK_KEYS = ['kpis', 'invtrend', 'share', 'prices', 'recent', 'warn', 'sales', 'cost', 'fcchange'];
  var DK_HALF = ['share', 'prices', 'recent', 'warn'];
  var DK_TITLE = {
    kpis: 'کاشی‌های خلاصه', invtrend: 'روند فاکتورهای شعب', share: 'سهم شعب', prices: 'روند قیمت اقلام اصلی',
    recent: 'آخرین فاکتورها', warn: 'آخرین هشدارها', sales: 'فروش شعب در برابر مواد ارسالی از مرکز', cost: 'بهای تمام‌شده و فودکاست',
    fcchange: 'تحلیل تغییر فودکست'
  };
  var DK_DEF_ON = { kpis: true, invtrend: true, sales: true, cost: true, fcchange: true };
  // temp: نمایش موقت (زنگ هشدار) — هرگز ذخیره نمی‌شود؛ با ورود بعدی به داشبورد پاک می‌شود
  var DK = { p: null, key: null, temp: {}, keepTemp: false };
  function dkStoreKey() { return 'ui.dash.' + uiUser(); }
  function dkPrefs() {
    var key = dkStoreKey();
    if (DK.p && DK.key === key) return DK.p;
    var o = uiJson(key) || {};
    var order = Array.isArray(o.order) ? o.order.filter(function (k, i, a) { return DK_KEYS.indexOf(k) >= 0 && a.indexOf(k) === i; }) : [];
    DK_KEYS.forEach(function (k, i) { if (order.indexOf(k) < 0) order.splice(Math.min(i, order.length), 0, k); });
    var showP = {}, col = {};
    DK_KEYS.forEach(function (k) {
      showP[k] = o.show && typeof o.show[k] === 'boolean' ? o.show[k] : !!DK_DEF_ON[k];
      col[k] = !!(o.collapsed && o.collapsed[k] === true);
    });
    DK.p = { order: order, show: showP, collapsed: col }; DK.key = key;
    return DK.p;
  }
  function dkSave() { var p = dkPrefs(); uiSet(DK.key, JSON.stringify({ v: 1, order: p.order, show: p.show, collapsed: p.collapsed })); }
  function dkOn(k) { return !!dkPrefs().show[k] || !!DK.temp[k]; }
  function dkCollapsed(k) { return DK.temp[k] ? !!DK.temp[k].col : !!dkPrefs().collapsed[k]; }
  /** نمایش موقت یک کارت (زنگ هشدار → «آخرین هشدارها»)، باز و بدون دست زدن به ترجیحات ذخیره‌شده */
  function dkReveal(k) { if (!dkPrefs().show[k] || dkPrefs().collapsed[k]) DK.temp[k] = { col: false }; DK.keepTemp = true; }
  /** کارت‌هایی که این نقش/داده دارد، به ترتیب کاربر */
  function dkAvail() {
    var d = DASH.data;
    return dkPrefs().order.filter(function (k) {
      if (k === 'kpis') return true;
      if (k === 'sales') return canSee('sales');
      if (k === 'cost') return canSee('hifo');
      if (k === 'fcchange') return canSee('hifo');
      if (k === 'warn') return !!d || !!$('#d-body > [data-dk="warn"]');
      if (k === 'prices') return d ? !!d.prices : !!$('#d-body > [data-dk="prices"]');
      return d ? !!d.invoices : !!$('#d-body > [data-dk="' + k + '"]');
    });
  }
  /** نمایش/جمع‌شدن و دکمه‌ی جمع‌کردن یک کارت */
  function dkDecorate(el) {
    var k = el.dataset.dk; if (DK_KEYS.indexOf(k) < 0) return;
    var col = dkCollapsed(k);
    el.classList.toggle('dk-off', !dkOn(k));
    var head = el.querySelector(':scope > .card-head');
    if (!head) return;
    if (!el.id) el.id = 'd-c-' + k;
    var b = head.querySelector(':scope > .dk-col');
    if (!b) {
      b = document.createElement('button');
      b.type = 'button'; b.className = 'btn ghost sm icon dk-col'; b.dataset.dkcol = k;
      b.innerHTML = UI.icon('chevron-down');
      head.appendChild(b);
    }
    b.setAttribute('aria-expanded', String(!col));
    b.setAttribute('aria-controls', el.id);
    b.setAttribute('aria-label', (col ? 'باز کردن کارت «' : 'جمع کردن کارت «') + DK_TITLE[k] + '»');
    b.title = col ? 'باز کردن کارت' : 'جمع کردن کارت';
    el.classList.toggle('dk-collapsed', col);
  }
  function dkVisible(el) { return !el.hidden && !el.classList.contains('dk-off'); }
  /** چیدن کارت‌های d-body به ترتیب کاربر (فقط جابه‌جایی لازم، تا فوکوس و نمودارها بمانند) */
  function dkLayout() {
    var body = $('#d-body'); if (!body) return;
    var p = dkPrefs(), seq = [], rangeAt = null;
    var range = body.querySelector(':scope > [data-dk="range"]'), state = body.querySelector(':scope > [data-dk="state"]');
    p.order.forEach(function (k) {
      var el = body.querySelector(':scope > [data-dk="' + k + '"]'); if (!el) return;
      // فیلتر بازه بالای اولین کارتِ نمایان از «روند فاکتورها» / «سهم شعب»
      if (range && !rangeAt && (k === 'invtrend' || k === 'share') && dkOn(k)) { seq.push(range); rangeAt = k; }
      seq.push(el);
      if (k === 'kpis' && state) seq.push(state);
    });
    if (state && seq.indexOf(state) < 0) seq.unshift(state);
    if (range && !rangeAt) seq.push(range);
    seq.forEach(function (el, i) { if (body.children[i] !== el) body.insertBefore(el, body.children[i] || null); });
    seq.forEach(dkDecorate);
    if (range) range.classList.toggle('dk-off', !rangeAt);
    // کارت نیم‌عرض تک (تعداد فرد) تمام ردیف را می‌گیرد تا خانه‌ی خالی نماند؛ ورود پله‌ای مثل بقیه‌ی صفحه‌ها
    var vis = seq.filter(dkVisible), halves = vis.filter(function (el) { return DK_HALF.indexOf(el.dataset.dk) >= 0; });
    seq.forEach(function (el) { el.classList.remove('dk-wide'); });
    if (halves.length % 2) halves[halves.length - 1].classList.add('dk-wide');
    vis.forEach(function (el, i) { el.style.setProperty('--i', Math.min(i, 8)); });
  }
  /** بعد از نمایان شدن یا باز شدن کارت: کارت فروش/بها داده‌اش را تازه می‌خواند، کارت ساخته‌نشده ساخته می‌شود، نمودارها با عرض واقعی */
  function dkShown(k) {
    if (!$('#v-dashboard').classList.contains('on')) return;
    if (k === 'sales') loadDashSales();
    else if (k === 'cost') loadDashCost();
    else if (k === 'fcchange') loadDashFcChange();
    else if (k) dashRenderOne(k);
    window.dispatchEvent(new Event('resize'));
  }
  function dkPanel() {
    if ($('#dk-panel').hidden) return;
    var av = dkAvail(), p = dkPrefs();
    $('#dk-list').innerHTML = av.map(function (k, i) {
      var t = esc(DK_TITLE[k]), tmp = DK.temp[k] && !p.show[k];
      return '<li><label><input type="checkbox" data-dkshow="' + k + '"' + (p.show[k] ? ' checked' : '') + '>' + t +
        (tmp ? ' <small class="muted">(موقت — فقط همین بار نمایش داده شده)</small>' : '') + '</label>' +
        '<button type="button" class="btn ghost sm icon" data-dkmv="' + k + '" data-d="-1" aria-label="بالا بردن «' + t + '»" title="بالاتر"' + (i ? '' : ' disabled') + '>' + UI.icon('arrow-up') + '<span class="ifb">↑</span></button>' +
        '<button type="button" class="btn ghost sm icon" data-dkmv="' + k + '" data-d="1" aria-label="پایین بردن «' + t + '»" title="پایین‌تر"' + (i < av.length - 1 ? '' : ' disabled') + '>' + UI.icon('arrow-down') + '<span class="ifb">↓</span></button></li>';
    }).join('');
  }
  function dkSetShow(k, on) {
    var p = dkPrefs();
    p.show[k] = on; delete DK.temp[k];
    dkSave(); dkLayout(); dkPanel();
    if (on) dkShown(k);
  }
  function dkMove(k, d) {
    var p = dkPrefs(), av = dkAvail(), i = av.indexOf(k), j = i + d;
    if (i < 0 || j < 0 || j >= av.length) return;
    var a = p.order.indexOf(k), b = p.order.indexOf(av[j]);
    p.order[a] = av[j]; p.order[b] = k;
    dkSave(); dkLayout(); dkPanel();
    var f = $('#dk-list [data-dkmv="' + k + '"][data-d="' + d + '"]');
    if (!f || f.disabled) f = $('#dk-list [data-dkmv="' + k + '"]:not([disabled])');
    if (f) f.focus();
  }
  function dkReset() {
    var before = DK_KEYS.filter(dkOn);
    uiDel(dkStoreKey()); DK.p = null; DK.temp = {};
    dkLayout(); dkPanel();
    DK_KEYS.filter(function (k) { return dkOn(k) && before.indexOf(k) < 0; }).forEach(dkShown);
    toast('داشبورد به چیدمان پیش‌فرض برگشت');
  }
  function dkOpenPanel(open) {
    $('#dk-panel').hidden = !open;
    $('#dk-open').setAttribute('aria-expanded', String(open));
    if (open) { dkPanel(); var f = $('#dk-list input'); if (f) f.focus(); }
  }
  function dkWire() {
    $('#dk-open').addEventListener('click', function () { dkOpenPanel($('#dk-panel').hidden); });
    $('#dk-close').addEventListener('click', function () { dkOpenPanel(false); $('#dk-open').focus(); });
    $('#dk-reset').addEventListener('click', dkReset);
    $('#dk-panel').addEventListener('keydown', function (e) { if (e.key === 'Escape') { e.stopPropagation(); dkOpenPanel(false); $('#dk-open').focus(); } });
    $('#dk-list').addEventListener('change', function (e) { var c = e.target.closest('[data-dkshow]'); if (c) dkSetShow(c.dataset.dkshow, c.checked); });
    $('#dk-list').addEventListener('click', function (e) { var b = e.target.closest('[data-dkmv]'); if (b && !b.disabled) dkMove(b.dataset.dkmv, +b.dataset.d); });
    $('#d-body').addEventListener('click', function (e) {
      var b = e.target.closest('[data-dkcol]'); if (!b) return;
      var k = b.dataset.dkcol, el = b.closest('[data-dk]'), col = !dkCollapsed(k);
      if (DK.temp[k]) DK.temp[k].col = col; // کارت موقت: فقط در حافظه
      else { dkPrefs().collapsed[k] = col; dkSave(); }
      if (el) dkDecorate(el);
      if (!col) dkShown(''); // باز شدن: فقط رسم دوباره‌ی نمودارها
      b.focus();
    });
  }
  /** کارت‌های ساخته‌شده از api/dashboard را جایگزین می‌کند (کارت‌های ثابت فروش/بها و کاشی‌ها دست نمی‌خورند) */
  function dashSetGen(html) {
    var body = $('#d-body');
    $$('#d-body > [data-dgen]').forEach(function (el) { body.removeChild(el); });
    var t = document.createElement('template'); t.innerHTML = html;
    body.appendChild(t.content);
    dkLayout();
    dkPanel();
  }

  /* ================= wiring ================= */
  $('#d-body').addEventListener('change', dashRangeChange); // فیلتر بازه‌ی داشبورد (ماه / از‌ـ‌تا)
  document.addEventListener('click', function (e) {
    if (!e.target.closest('.tb-search')) topOpen(false);
    var tq = e.target.closest('#top-list li[data-tq]'); if (tq) return topPick(+tq.dataset.tq);
    var dp = e.target.closest('[data-dper]');
    if (dp) { DASH.period = dp.dataset.dper; $$('[data-dper]').forEach(function (b) { b.setAttribute('aria-selected', String(b === dp)); }); return dashArea(); }
    var di = e.target.closest('[data-dinv]'); if (di) return viewInvoice(di.dataset.dinv);
    var dh = e.target.closest('[data-dhist]');
    if (dh) {
      if (!canSee('history')) return;
      // بازه‌ی سابقه طوری تنظیم می‌شود که روزهای این قلم را بپوشاند
      $('#h-q').value = dh.dataset.dhist || '';
      var hf = dh.dataset.dfrom, ht = dh.dataset.dto;
      if (hf) J.setJ($('#h-from'), hf);
      if (ht) J.setJ($('#h-to'), ht);
      if ($('#h-type').value !== 'all') { $('#h-type').value = 'all'; $('#h-type').dispatchEvent(new Event('change')); }
      return show('history');
    }
    var gs = e.target.closest('[data-gstep]'); if (gs) return guideFocus(gs.dataset.gstep);
    if (e.target.closest('#top-help')) return show('guide');
    var go = e.target.closest('[data-goto]');
    if (go) { if ($('#side').classList.contains('open')) $('#scrim').click(); return show(go.dataset.goto); }
    if (e.target.closest('#top-bell')) {
      dkReveal('warn'); // «آخرین هشدارها» حتی اگر کاربر پنهانش کرده باشد این بار نمایش داده می‌شود (ذخیره نمی‌شود)
      show('dashboard');
      // بعد از رندر داشبورد (نه با تأخیر ثابت)
      Promise.resolve(DASH.loading).then(function () {
        var w = $('#d-warn'); if (w) { w.classList.add('in'); w.scrollIntoView({ behavior: UI.motionOk() ? 'smooth' : 'auto', block: 'center' }); }
      });
      return;
    }
    if (e.target.closest('#top-msg')) {
      // همان شمارش نشان: فاکتورهای فعال با تاریخ ارسال امروز، همه‌ی شعب
      var td = PUB.todayTehran || J.todayTehran();
      J.setJ($('#l-from'), td); J.setJ($('#l-to'), td); $('#l-branch').value = '';
      if ($('#l-status').value !== 'Active') { $('#l-status').value = 'Active'; $('#l-status').dispatchEvent(new Event('change')); }
      return show('invoices');
    }
    if (!e.target.closest('.kpick')) kpOpen(false);
    if (!e.target.closest('.mpick')) mpOpen(false);
    var kp = e.target.closest('#k-list li[data-kp]'); if (kp) return kpPick(+kp.dataset.kp);
    var mpo = e.target.closest('#mp-list li[data-mpo]'); if (mpo) return mpPick(+mpo.dataset.mpo);
    var mpb = e.target.closest('[data-mpdel],[data-mphist],[data-trmp],[data-pickmp],[data-lmp]');
    if (mpb) {
      var md = mpb.dataset;
      if (md.mpdel) return mpDeactivate(md.mpdel, md.mpname);
      if (md.mphist) return mpHistory(md.mphist);
      if (md.trmp) return trManualPrice(TRP[md.pg] || TRP.t, Number(md.trid), Number(md.trmp));
      if (md.pickmp) return pickerManualPrice(Number(md.pickmp));
      if (md.lmp != null) return lineManualPrice(+md.lmp);
    }
    var kd = e.target.closest('#k-body tr[data-kday]'); if (kd) return openKardexDay(+kd.dataset.kday);
    var km = e.target.closest('#drawer-in [data-kmeth]'); if (km) { KX.method = km.dataset.kmeth; return openKardexDay(KX.dayIdx); }
    var n = e.target.closest('#nav button[data-v]'); if (n) return show(n.dataset.v);
    var tri = e.target.closest('[data-trissue]'); if (tri) return issueTransfers(TRP[tri.dataset.pg] || TRP.t, false, [Number(tri.dataset.trissue)]);
    var mt = e.target.closest('[data-mtab]'); if (mt) return openMeals(mt.dataset.mtab);
    if (e.target.closest('#mk-apply')) return mkApplyAll();
    if (e.target.closest('#i-mk-apply')) return applyManualMarkupAll();
    var tr = e.target.closest('#p-body tr[data-pfa]'); if (tr) return openRunDetail(tr.dataset.pfa);
    var hr = e.target.closest('#h-body tr[data-item]'); if (hr) return openHistoryDetail(hr.dataset.item);
    if (e.target.id === 'drawer') return closeDrawer();
    if (e.target.dataset && e.target.dataset.obdel) return deleteOpening(e.target.dataset.obdel, e.target.dataset.obname);
    // «فاکتور تجمیعی»
    var cjb = e.target.closest('[data-cjview],[data-cjprint],[data-cjxls],[data-cjcancel],#cj-preview,#cj-issue,#l-cj');
    if (cjb) {
      var cd = cjb.dataset;
      if (cjb.id === 'l-cj') return openConsolidate();
      if (cjb.id === 'cj-preview') return cjPreview();
      if (cjb.id === 'cj-issue') return cjIssue();
      if (cd.cjview) return viewConsolidated(cd.cjview);
      if (cd.cjprint) return printConsolidatedById(cd.cjprint);
      if (cd.cjxls) return busyDownload(cjb, '/api/consolidated-invoices/' + cd.cjxls + '/excel', 'consolidated-invoice-' + (cd.cjnum || cd.cjxls) + '.xlsx');
      if (cd.cjcancel) return cancelConsolidated(cd.cjcancel, cd.cjnum);
    }
    var d = e.target.dataset || {};
    if (d.pick) return addLine(d.pick);
    if (d.ldel != null) { INV.lines.splice(+d.ldel, 1); return renderLines(); }
    if (d.iview) return viewInvoice(d.iview);
    if (d.iprint) return printInvoiceById(d.iprint);
    if (d.dprint) return printInvoiceById(d.dprint);
    if (d.dxls) return busyDownload(e.target.closest('[data-dxls]'), '/api/invoices/' + d.dxls + '/excel', 'invoice-' + (d.dnum || d.dxls) + '.xlsx');
    if (d.icancel) return cancelInvoice(d.icancel, d.inum, d.ilist, d.icj);
    if (d.bsave) return saveBranch(d.bsave);
    if (d.trview) return trViewLines(TRP[d.pg] || TRP.t, d.trview);
  });
  // حواله‌ها: «حواله انتقال و صدور فاکتور» (t) و دو تب «غذای پرسنلی» (sm، cc) — همان سیم‌کشی با پیشوند هر صفحه
  Object.keys(TRP).forEach(function (k) {
    var P = TRP[k];
    P.el('body').addEventListener('change', function (e) {
      if (!e.target.dataset.trck) return;
      var all = $$('#' + P.p + '-body input[data-trck]');
      P.el('all').checked = all.length > 0 && all.every(function (c) { return c.checked; });
      trButtons(P);
    });
    P.el('all').onchange = function () {
      var on = P.el('all').checked;
      $$('#' + P.p + '-body input[data-trck]').forEach(function (c) { if (!c.closest('tr').hidden) c.checked = on; });
      trButtons(P);
    };
    P.el('go').onclick = function () { loadTransfers(P); };
    P.el('method').onchange = function () { loadTransfers(P); };
    P.el('state').onchange = function () { renderTransfers(P); };
    if (P.el('branch')) P.el('branch').onchange = function () { if (P.data) { trRefresh(P); trButtons(P); } };
    P.el('issue').onclick = function () { issueTransfers(P, false); };
    P.el('issueall').onclick = function () { issueTransfers(P, true); };
    if (P.el('xls')) P.el('xls').onclick = function () { trExport(P); };
    // «٪ افزایش یک‌جا» (فقط صفحه‌ای که کارتش را دارد)
    if (P.el('mkb')) {
      P.el('mkb-apply').onclick = function () { mkbApply(P, false); };
      P.el('mkb-clear').onclick = function () { mkbApply(P, true); };
      P.el('mkb-prev').onclick = function () { mkbPreview(P); };
      P.el('mkb-xls').onclick = function () { mkbExcel(P); };
      P.el('mkb-pct').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); mkbApply(P, false); } });
      P.el('q').addEventListener('input', function () { mkbRender(P); });
      P.el('mkb-list').addEventListener('click', function (e) {
        var x = e.target.closest('[data-mkbx]');
        if (x) { P.mkbOpen = P.mkbOpen || {}; P.mkbOpen[x.dataset.mkbx] = !P.mkbOpen[x.dataset.mkbx]; return mkbRender(P); }
        var pv = e.target.closest('[data-mkbprev]'); if (pv) return mkbPreview(P, Number(pv.dataset.mkbprev));
      });
    }
  });
  $('#m-pane-sm').closest('section').querySelector('[role=tablist]').addEventListener('keydown', function (e) {
    // پیمایش تب‌ها با کلید جهت (RTL: چپ = بعدی)
    if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
    var tabs = ['sm', 'cc', 'sd'], i = tabs.indexOf(MEALS.tab) + (e.key === 'ArrowLeft' ? 1 : -1);
    openMeals(tabs[(i + tabs.length) % tabs.length]); $('#m-tab-' + MEALS.tab).focus(); e.preventDefault();
  });
  document.addEventListener('keydown', function (e) {
    if (UI.dialogOpen() || !$('#drawer').classList.contains('open')) return;
    if (e.key === 'Escape') closeDrawer();
    else UI.trapTab($('#drawer-in'), e);
  });
  $('#p-run').onclick = runPricing;
  $('#p-mode').addEventListener('click', function (e) { var b = e.target.closest('[data-pmode]'); if (b) pModeSet(b.dataset.pmode); });
  $('#pr-start').onclick = rangeStart;
  $('#pr-stop').onclick = rangeStop;
  $('#p-save').onclick = function () { savePrices(false); };
  $('#p-xls').onclick = function () {
    if (RUN.source === 'saved' && RUN.date) return App.download('/api/history/excel?from=' + RUN.date + '&to=' + RUN.date, 'prices-' + J.isoToJ(RUN.date).replace(/\//g, '-') + '.xlsx');
    if (RUN.id) App.download('/api/pricing/runs/' + RUN.id + '/excel', 'prices.xlsx');
  };
  $('#pr-xls').onclick = function () {
    if (PR.from && PR.to) App.download('/api/history/excel?from=' + PR.from + '&to=' + PR.to, 'prices-' + J.isoToJ(PR.from).replace(/\//g, '-') + '-' + J.isoToJ(PR.to).replace(/\//g, '-') + '.xlsx');
  };
  $('#pr-days').addEventListener('click', function (e) { var b = e.target.closest('[data-prday]'); if (b) loadSavedDay(b.dataset.prday); });
  $('#p-q').oninput = renderPricing; $('#p-type').onchange = renderPricing;
  $('#h-go').onclick = history;
  $('#h-xls').onclick = function () { App.download('/api/history/excel?' + historyQuery(), 'price-history.xlsx'); };
  $('#s-save').onclick = saveSettings; $('#s-test').onclick = testConnection;
  $('#s-zc-add').onclick = zcAdd;
  $('#s-bx-add').onclick = bxAdd;
  $('#s-bx-code').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); bxAdd(); } });
  $('#s-bx-list').addEventListener('click', function (e) {
    var b = e.target.closest('[data-bx-del]');
    if (!b) return;
    var idx = Number(b.getAttribute('data-bx-del'));
    BX.codes.splice(idx, 1);
    bxRender();
    var next = $('#s-bx-list [data-bx-del="' + Math.min(idx, BX.codes.length - 1) + '"]');
    (next || $('#s-bx-code')).focus();
    toast('برای اعمال، «ذخیره تنظیمات» را بزنید.');
  });
  $('#s-esf').addEventListener('click', esfToggle);
  $('#s-esf').addEventListener('input', function (e) { var row = e.target.closest('.esf-row'); if (row && e.target.classList.contains('esf-lines')) esfChips(row); });
  $('#s-zc-code').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); zcAdd(); } });
  $('#s-zc-list').addEventListener('click', function (e) {
    var b = e.target.closest('[data-zc-del]');
    if (!b) return;
    var idx = Number(b.getAttribute('data-zc-del'));
    ZC.codes.splice(idx, 1);
    zcRender();
    // فوکوس: دکمه‌ی حذف تراشه‌ی بعدی (همان جایگاه)، وگرنه قبلی، وگرنه ورودی کد
    var next = $('#s-zc-list [data-zc-del="' + Math.min(idx, ZC.codes.length - 1) + '"]');
    (next || $('#s-zc-code')).focus();
    toast('برای اعمال، «ذخیره تنظیمات» را بزنید.');
  });
  $('#o-tpl').onclick = function () { App.download('/api/opening-balances/template', 'stocktake-fee.xlsx'); };
  $('#o-up').onclick = uploadOpenings;
  $('#mp-add').onclick = mpAdd;
  $('#mp-inactive').onchange = renderManualPrices;
  $('#mp-q').addEventListener('input', function () { MPX.sel = null; $('#mp-sel').textContent = 'کالایی انتخاب نشده.'; mpFilter(); });
  $('#mp-q').addEventListener('focus', function () { mpLoadItems().then(function () { if (document.activeElement === $('#mp-q')) mpFilter(); }); });
  $('#mp-pick').addEventListener('focusout', function (e) { if (!e.currentTarget.contains(e.relatedTarget)) mpOpen(false); });
  $('#mp-list').addEventListener('mousedown', function (e) { e.preventDefault(); });
  $('#mp-q').addEventListener('keydown', function (e) {
    var open = !$('#mp-list').hidden;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!open) return mpFilter();
      if (!MPX.matches.length) return;
      MPX.active = (MPX.active + (e.key === 'ArrowDown' ? 1 : -1) + MPX.matches.length) % MPX.matches.length;
      mpRenderList();
    } else if (e.key === 'Enter') { e.preventDefault(); if (open && MPX.active >= 0) mpPick(MPX.active); }
    else if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); mpOpen(false); }
  });
  $('#mp-price').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); mpAdd(); } });
  $('#h-type').onchange = history;
  $('#k-go').onclick = loadKardex;
  $('#k-view').onchange = function () {
    if (KX.syncing) return;
    // جابه‌جایی بین گردش (raw) و قیمت‌های ذخیره‌شده (bom) کالای BOM‌دار داده‌ی دیگری لازم دارد
    var want = KX.sel && KX.sel.kind !== 'raw' && $('#k-view').value === 'saved' ? 'bom' : 'raw';
    if (KX.sel && (KX.data || KX.loading || KX.failed) && want !== KX.kind) return loadKardex();
    renderKardex();
  };
  $('#k-xls').onclick = function () {
    if (!KX.sel || !KX.data) return;
    // همان داده‌ی نمایش‌داده‌شده: بازه و کالای بارشده و نمای رندرشده، نه فیلدهای فعلی فرم
    var p = new URLSearchParams();
    p.set('pfaId', KX.data.pfaId); p.set('kind', KX.kind); p.set('view', KX.view || 'details');
    p.set('from', KX.data.from); p.set('to', KX.data.to);
    App.download('/api/kardex/excel?' + p.toString(), 'kardex.xlsx');
  };
  $('#top-q').addEventListener('input', topFilter);
  $('#top-q').addEventListener('focus', topFilter);
  $('#top-list').addEventListener('mousedown', function (e) { e.preventDefault(); });
  $('.tb-search').addEventListener('focusout', function (e) { if (!e.currentTarget.contains(e.relatedTarget)) topOpen(false); });
  $('#top-q').addEventListener('keydown', function (e) {
    var open = !$('#top-list').hidden;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!open) return topFilter();
      if (!TOP.matches.length) return;
      TOP.active = (TOP.active + (e.key === 'ArrowDown' ? 1 : -1) + TOP.matches.length) % TOP.matches.length;
      topRender();
    } else if (e.key === 'Enter') { e.preventDefault(); if (!open) topFilter(); if (TOP.active >= 0) topPick(TOP.active); }
    else if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); topOpen(false); }
  });
  $('#k-q').addEventListener('input', function () {
    // انتخاب پاک شد: درخواست در جریان کنار گذاشته می‌شود و اکسل غیرفعال
    if (KX.sel) { KX.sel = null; KX.seq++; KX.loading = false; $('#k-go').disabled = false; }
    $('#k-xls').disabled = true;
    kpFilter();
  });
  $('.kpick').addEventListener('focusout', function (e) { if (!e.currentTarget.contains(e.relatedTarget)) kpOpen(false); });
  $('#k-list').addEventListener('mousedown', function (e) { e.preventDefault(); }); // کلیک روی گزینه فوکوس را از جستجو نگیرد
  $('#k-q').addEventListener('focus', function () { loadKardexItems().then(function () { if (document.activeElement === $('#k-q')) kpFilter(); }); });
  $('#k-q').addEventListener('keydown', function (e) {
    var open = !$('#k-list').hidden;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!open) return kpFilter();
      if (!KX.matches.length) return;
      KX.active = (KX.active + (e.key === 'ArrowDown' ? 1 : -1) + KX.matches.length) % KX.matches.length;
      kpRender();
    } else if (e.key === 'Enter') {
      e.preventDefault();
      if (open && KX.active >= 0) kpPick(KX.active); else if (KX.sel) loadKardex();
    } else if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); kpOpen(false); }
  });
  $('#i-send').addEventListener('change', function () { if (J.jval($('#i-send'))) { INV.pdateTouched = false; loadPriceDates(true); } });
  $('#i-pdate').onchange = function () { INV.pdateTouched = true; loadPicker(); };
  $('#i-method').onchange = loadPicker;
  $('#i-branch').onchange = renderSummary;
  $('#i-kind').onchange = renderSummary;
  $('#i-note').oninput = renderSummary;
  $('#i-pq').oninput = renderPicker;
  $('#i-lines').addEventListener('input', onQtyInput);
  $('#i-lines').addEventListener('input', onLineMarkupInput);
  $('#i-mk-all').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); applyManualMarkupAll(); } });
  $('#drawer-in').addEventListener('input', onMkLineInput);
  // «فاکتور تجمیعی»: تیک فاکتورها → جمع انتخاب؛ تغییر فرم → پیش‌نمایش قبلی کنار می‌رود
  $('#drawer-in').addEventListener('change', function (e) {
    if (e.target.matches('#cj-prev input[data-cjinv]')) return cjSum();
    if (e.target.matches('#cj-branch,#cj-kind,#cj-period,#cj-date')) { CJ.prev = null; CJ.pseq++; var b = $('#cj-prev'); if (b) b.innerHTML = '<p class="muted">برای دیدن فاکتورها «پیش‌نمایش» را بزنید.</p>'; }
  });
  $('#drawer-in').addEventListener('keydown', function (e) { if (e.key === 'Enter' && e.target.id === 'mk-all') { e.preventDefault(); mkApplyAll(); } });
  $('#i-save').onclick = function () { saveInvoice(); };
  $('#i-saveprint').onclick = async function () { var v = await saveInvoice(); if (v) printInvoice(v); };
  $('#i-preview').onclick = function () { $('#i-inv-preview').innerHTML = invoiceHtml(draftInvoice()); $('#i-inv-preview').scrollIntoView({ behavior: 'smooth' }); };
  $('#i-clear').onclick = async function () {
    if (INV.lines.length && !(await UI.confirm({
      title: 'فاکتور جدید', message: fa(INV.lines.length) + ' قلم واردشده و توضیحات پاک می‌شوند. ادامه می‌دهید؟',
      confirmText: 'پاک کن و شروع کن', cancelText: 'انصراف', danger: true, icon: 'file-plus'
    }))) return;
    INV.lines = []; INV.ov = {}; $('#i-note').value = ''; $('#i-inv-preview').innerHTML = ''; renderLines(); renderPicker();
  };
  $('#l-go').onclick = listInvoices;
  $('#l-status').onchange = listInvoices;
  $('#l-branch').onchange = listInvoices; // فیلتر شعبه بدون نیاز به «نمایش»
  $('#l-xls').onclick = function () { App.download('/api/invoices/excel?' + invoicesQuery(), 'branch-invoices.xlsx'); };
  $('#l-kind').onchange = function () { listInvoices(LISTS.l); };
  // «غذای پرسنلی» ← «اسناد صادرشده»
  $('#sd-go').onclick = function () { listInvoices(LISTS.sd); };
  $('#sd-status').onchange = function () { listInvoices(LISTS.sd); };
  $('#sd-kind').onchange = function () { listInvoices(LISTS.sd); };
  $('#sd-branch').onchange = function () { listInvoices(LISTS.sd); };
  $('#sd-xls').onclick = function () {
    var f = J.jval($('#sd-from')), t = J.jval($('#sd-to')), k = $('#sd-kind').value;
    var name = (k === 'center_consumption' ? 'center-consumption-documents' : 'staff-meal-documents') + (f ? '-' + f : '') + (t ? '-' + t : '') + '.xlsx';
    busyDownload($('#sd-xls'), '/api/invoices/excel?' + invoicesQuery(LISTS.sd), name);
  };
  $('#s-badd').onclick = addBranch;
  $('#s-bfac').onclick = loadErpFacilities;
  $('#s-bimport').onclick = importBranches;
  // سپیدز
  $('#sz-save').onclick = saveSepidz; $('#sz-test').onclick = testSepidz; $('#sz-msave').onclick = saveSepidzMaps;
  // دستیار هوشمند
  $('#as-save').onclick = function () { saveAssistantSettings(false); };
  $('#as-test').onclick = testAssistant;
  $('#as-clear').onclick = async function () {
    var ok = await UI.confirm({ title: 'حذف کلید دستیار', message: 'کلید API دستیار حذف شود؟ دستیار تا ورود کلید جدید کار نمی‌کند.', confirmText: 'حذف کلید', danger: true });
    if (!ok) return;
    saveAssistantSettings(true);
  };
  $('#sa-go').onclick = loadSales;
  $('#sa-gran').onchange = loadSales; $('#sa-meal').onchange = loadSales; $('#sa-credit').onchange = loadSales; $('#sa-branch').onchange = loadSales;
  $('#sa-chb').onchange = function () { SA.chb = $('#sa-chb').value; saCharts(); saTable(); };
  $('#sa-tbody').addEventListener('click', function (e) { var tr = e.target.closest('tr[data-sab]'); if (tr) saPickBranch(tr.dataset.sab); });
  $('#sa-tbody').addEventListener('keydown', function (e) { var tr = e.target.closest('tr[data-sab]'); if (tr && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); saPickBranch(tr.dataset.sab); } });
  $('#sa-fetch-open').onclick = function () { saToggleFetch(); };
  $('#sa-fstart').onclick = saStartFetch;
  $('#sa-xls').onclick = function () { busyDownload($('#sa-xls'), '/api/sales-comparison/excel?' + saQuery(), 'sales-vs-shipped.xlsx'); };
  // داشبورد: فروش شعب در برابر مواد ارسالی از مرکز
  $('#ds-per').addEventListener('click', function (e) { var b = e.target.closest('[data-dsp]'); if (b) dsSetPer(b.dataset.dsp); });
  $('#ds-go').onclick = loadDashSales;
  $('#ds-branch').onchange = loadDashSales; $('#ds-credit').onchange = loadDashSales; $('#ds-meal').onchange = loadDashSales;
  $('#ds-tbody').addEventListener('click', function (e) { var tr = e.target.closest('tr[data-dsb]'); if (tr) dsPickBranch(tr.dataset.dsb); });
  $('#ds-tbody').addEventListener('keydown', function (e) { var tr = e.target.closest('tr[data-dsb]'); if (tr && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); dsPickBranch(tr.dataset.dsb); } });
  $('#ds-xls').onclick = function () {
    // همان پرس‌وجوی نمایش‌داده‌شده (نه فیلدهای فعلی فرم)
    var q = DS.q || dsQuery(), p = new URLSearchParams(q);
    busyDownload($('#ds-xls'), '/api/sales-comparison/excel?' + q, 'branch-sales-vs-central-' + p.get('from') + '-' + p.get('to') + '.xlsx');
  };
  // داشبورد: بهای تمام‌شده و فودکاست
  $('#dc-month').onchange = dcPickMonth;
  $('#dc-go').onclick = dcGo;
  $('#dc-m2run').onclick = dcStartModel2;
  $('#dc-dq').addEventListener('input', function () { msList($('#dc-dish-list'), dcItems().d, DC.selD, $('#dc-dq').value); });
  $('#dc-dish-list').addEventListener('change', function (e) { if (e.target.type === 'checkbox') { dcToggle(DC.selD, +e.target.value, e.target.checked); dcFilters(true); } });
  $('#dc-branch-list').addEventListener('change', function (e) { if (e.target.type === 'checkbox') { dcToggle(DC.selB, +e.target.value, e.target.checked); dcFilters(true); } });
  $('#dc-dish-clear').onclick = function () { DC.selD = []; $('#dc-dq').value = ''; $('#dc-dish').open = false; loadDashCost(); };
  $('#dc-branch-clear').onclick = function () { DC.selB = []; $('#dc-branch').open = false; loadDashCost(); };
  // بستن فهرست بعد از تغییر تیک‌ها → بارگذاری دوباره
  ['#dc-dish', '#dc-branch'].forEach(function (s) {
    $(s).addEventListener('toggle', function () { if (!$(s).open && DC.dirty) loadDashCost(); else if ($(s).open && s === '#dc-dish') $('#dc-dq').focus(); });
  });
  $('#dc-chips').addEventListener('click', function (e) {
    var b = e.target.closest('.dc-chip'); if (!b) return;
    if (b.dataset.dcd) dcToggle(DC.selD, +b.dataset.dcd, false); else dcToggle(DC.selB, +b.dataset.dcb, false);
    loadDashCost();
  });
  Session.bindModuleControls({ badge: $('#mod-badge'), switchBtn: $('#switch-mod'), logoutBtn: $('#logout'), onError: function (m) { toast(m, 1); } });
  $$('.jdate').forEach(function (el) {
    el.addEventListener('blur', function () {
      if (el.value && !J.jval(el)) { el.style.borderColor = 'var(--pom)'; toast('تاریخ را به شکل ۱۴۰۵/۰۷/۱۱ وارد کنید', 1); }
      else el.style.borderColor = '';
    });
  });

  navInit();
  hxInit();
  dkWire();

  (async function init() {
    applyRole();
    var me = await App.get('/api/auth/me');
    if (!me.ok || !me.data) return;
    ME = me.data;
    App.saveSession({ username: ME.username, displayName: ME.displayName, role: ME.role, modules: ME.modules });
    Session.bindModuleControls({ badge: $('#mod-badge'), switchBtn: $('#switch-mod'), logoutBtn: $('#logout'), onError: function (m) { toast(m, 1); } });
    applyRole();
    await loadPublic();
    // تاریخ امروز (تهران) در هدر اصلی؛ کارت خوشامد داشبورد پنهان است
    var tToday = PUB.todayTehran || J.todayTehran();
    $('#tb-date').textContent = weekday(tToday) + ' ' + faDigits(J.isoToJ(tToday));
    startErpChecks();

    var t = PUB.todayTehran || J.todayTehran();
    J.setJ($('#p-date'), t);
    J.setJ($('#pr-from'), isoAdd(t, -6)); J.setJ($('#pr-to'), t);
    if (canSee('pricing')) rangeResume();
    J.setJ($('#i-send'), t);
    var mr = J.jRange('month'); J.setJ($('#h-from'), mr[0]); J.setJ($('#h-to'), mr[1]);
    J.setJ($('#l-from'), mr[0]); J.setJ($('#l-to'), mr[1]);
    J.setJ($('#k-from'), mr[0]); J.setJ($('#k-to'), mr[1]);
    renderLines(); renderPricing();
    $$('.chips').forEach(function (c) {
      c.innerHTML = [['today', 'امروز'], ['month', 'این ماه'], ['prev', 'ماه قبل'], ['year', 'سال جاری']].map(function (k) { return '<button type="button" data-rng="' + k[0] + '">' + k[1] + '</button>'; }).join('');
      c.addEventListener('click', function (e) {
        var k = e.target.dataset.rng; if (!k) return;
        var r = J.jRange(k); J.setJ($('#' + c.dataset.from), r[0]); J.setJ($('#' + c.dataset.to), r[1]); $('#' + c.dataset.go).click();
      });
    });
    // /pricing/#view (پیوندهای منوی صفحه‌ی مشترک کاربران): همان صفحه، اگر نقش اجازه دارد
    // #hifo/<tab>: همان تب «محاسبات بهای تمام‌شده» (تازه‌سازی روی همان بخش می‌ماند)
    var hp = (window.location.hash || '').slice(1).split('/'), hv = hp[0];
    if (hv && hv !== 'users' && allowedViews().indexOf(hv) >= 0) show(hv, hv === 'hifo' ? hp[1] : null);
    else show(allowedViews()[0]);
    // ارتفاع دکمه‌های منو بعد از لود فونت عوض می‌شود: نشانگر دوباره جا بیفتد
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(UI.navIndicator);
    window.addEventListener('load', UI.navIndicator);
  })();
})();
