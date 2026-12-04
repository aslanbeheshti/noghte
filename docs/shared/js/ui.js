/* اجزای مشترک رابط کاربری: دیالوگ تأیید، اعلان (toast)، اسکلت بارگذاری، حالت خالی، کارت‌های KPI،
   چیپ‌های فیلتر، جستجوی جدول و منوی کشویی موبایل. فقط نمایش — هیچ منطق کسب‌وکاری اینجا نیست. */
(function (w, d) {
  'use strict';
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function icon(name) { return name ? '<i class="ti ti-' + name + '" aria-hidden="true"></i>' : ''; }

  /* ---------- آیکن‌ها: فقط وقتی فونت Tabler واقعاً لود شد نمایش داده می‌شوند (وگرنه متن جایگزین) ---------- */
  function detectIcons() {
    try {
      if (!d.fonts || !d.fonts.load) return;
      d.fonts.load('16px "tabler-icons"').then(function (faces) {
        if (faces && faces.length) d.documentElement.classList.add('icons-ok');
      }).catch(function () { });
    } catch (e) { }
  }
  if (d.readyState === 'complete') detectIcons(); else w.addEventListener('load', detectIcons);

  /* ---------- toast ---------- */
  function toast(msg, err) {
    var host = d.getElementById('toast');
    if (!host) return;
    var el = d.createElement('div');
    el.className = 'toast-i' + (err ? ' err' : '');
    el.innerHTML = icon(err ? 'alert-circle' : 'circle-check') + '<span></span><button type="button" aria-label="بستن اعلان">×</button>';
    el.querySelector('span').textContent = msg;
    host.appendChild(el);
    while (host.children.length > 4) host.removeChild(host.firstChild);
    requestAnimationFrame(function () { el.classList.add('show'); });
    var t = setTimeout(close, err ? 6000 : 3800);
    function close() { clearTimeout(t); el.classList.remove('show'); setTimeout(function () { el.remove(); }, 200); }
    el.querySelector('button').onclick = close;
  }

  /* ---------- confirm / prompt (جایگزین confirm() و prompt() بومی) ----------
     opts: {title, message, confirmText, cancelText, danger, icon, input: {label, placeholder, value, maxlength}}
     خروجی Promise: بدون input → true/false؛ با input → متن وارد‌شده یا null در صورت انصراف.
     چند فیلدی: opts.inputs = [{name, label, placeholder, value, maxlength, inputmode, hint}] و opts.validate(values) → '' یا پیام خطا
     یا {message, field: شماره یا name} (اختیاری)؛
     خروجی آرایه‌ی متن‌ها یا null در صورت انصراف. */
  var pending = null; // دیالوگ باز؛ فراخوانی دوم همان promise را می‌گیرد (جلوگیری از دو دیالوگ/دو تأیید)
  /** نگه‌داشتن Tab داخل container (برای دیالوگ و پنل جزئیات). */
  function trapTab(container, e) {
    if (e.key !== 'Tab' || !container) return;
    var f = Array.prototype.slice.call(container.querySelectorAll('button,input,select,textarea,a[href],[tabindex]:not([tabindex="-1"])'))
      .filter(function (x) { return !x.disabled && !x.hidden && x.offsetParent !== null; });
    if (!f.length) { e.preventDefault(); return; }
    var first = f[0], last = f[f.length - 1];
    if (e.shiftKey && (d.activeElement === first || !container.contains(d.activeElement))) { e.preventDefault(); last.focus(); }
    else if (!e.shiftKey && (d.activeElement === last || !container.contains(d.activeElement))) { e.preventDefault(); first.focus(); }
  }
  function dialog(opts) {
    if (pending) return pending;
    opts = opts || {};
    pending = new Promise(function (resolve) {
      var trigger = d.activeElement;
      var dlg = d.createElement('dialog');
      dlg.className = 'dlg' + (opts.danger ? ' danger' : '');
      dlg.setAttribute('aria-labelledby', 'dlg-t');
      dlg.setAttribute('aria-describedby', 'dlg-m');
      var inp = opts.input;
      // چند فیلدی (افزودنی): opts.inputs = [{label, placeholder, value, maxlength, inputmode, hint}] → آرایه‌ی متن‌ها یا null
      var multi = !inp && Array.isArray(opts.inputs) && opts.inputs.length ? opts.inputs : null;
      function fieldHtml(f, id) {
        f = f || {};
        return '<div class="field"><label for="' + id + '">' + esc(f.label || '') + '</label><input id="' + id + '" autocomplete="off"' +
          (f.maxlength ? ' maxlength="' + f.maxlength + '"' : '') + (f.inputmode ? ' inputmode="' + esc(f.inputmode) + '"' : '') +
          (f.hint ? ' aria-describedby="' + id + '-h"' : '') +
          ' placeholder="' + esc(f.placeholder || '') + '">' + (f.hint ? '<small class="muted" id="' + id + '-h">' + esc(f.hint) + '</small>' : '') + '</div>';
      }
      dlg.innerHTML = '<form method="dialog">' +
        '<div class="dlg-b"><div class="dlg-ic">' + icon(opts.icon || (opts.danger ? 'alert-triangle' : 'info-circle')) + '</div><div style="flex:1;min-width:0">' +
        '<h3 id="dlg-t">' + esc(opts.title || 'تأیید') + '</h3><p id="dlg-m">' + esc(opts.message || '') + '</p>' +
        (inp ? fieldHtml(inp, 'dlg-in') : '') +
        (multi ? multi.map(function (f, i) { return fieldHtml(f, 'dlg-in' + i); }).join('') + '<p class="dlg-err" role="alert" style="color:var(--danger,#c0392b);margin:6px 0 0" hidden></p>' : '') +
        '</div></div>' +
        '<div class="dlg-f"><button type="submit" class="btn ' + (opts.danger ? 'danger-solid' : 'primary') + '" value="ok" id="dlg-ok">' + esc(opts.confirmText || 'تأیید') + '</button>' +
        '<button type="button" class="btn ghost" id="dlg-no">' + esc(opts.cancelText || 'انصراف') + '</button></div></form>';
      d.body.appendChild(dlg);
      var input = dlg.querySelector('#dlg-in');
      if (input) input.value = inp.value || '';
      var inputs = multi ? multi.map(function (f, i) { var el = dlg.querySelector('#dlg-in' + i); el.value = f && f.value != null ? f.value : ''; return el; }) : null;
      if (inputs) input = inputs[0];
      var done = false;
      function finish(ok) {
        if (done) return;
        if (ok && inputs && typeof opts.validate === 'function') {
          // اعتبارسنجی اختیاری: پیام خطا (متن، یا {message, field: شماره یا name فیلد}) → دیالوگ باز می‌ماند،
          // فیلد خطادار aria-invalid می‌گیرد و فوکوس به آن می‌رود (بدون field: فیلد اول)
          var res = opts.validate(inputs.map(function (x) { return x.value; }));
          var msg = res && typeof res === 'object' ? res.message : res;
          var errEl = dlg.querySelector('.dlg-err');
          inputs.forEach(function (x) { x.removeAttribute('aria-invalid'); });
          if (msg) {
            var fi = res && typeof res === 'object' ? res.field : null;
            if (typeof fi === 'string') fi = multi.findIndex(function (f) { return f && f.name === fi; });
            var bad = inputs[typeof fi === 'number' && fi >= 0 && fi < inputs.length ? fi : 0];
            errEl.textContent = msg; errEl.hidden = false;
            bad.setAttribute('aria-invalid', 'true');
            bad.focus();
            return;
          }
          errEl.hidden = true;
        }
        done = true; pending = null;
        var val = inputs ? (ok ? inputs.map(function (x) { return x.value; }) : null)
          : ok ? (input ? input.value : true) : (input ? null : false);
        if (dlg.open) dlg.close();
        dlg.remove();
        if (trigger && trigger.focus && d.contains(trigger)) { try { trigger.focus(); } catch (e) { } }
        resolve(val);
      }
      dlg.querySelector('form').addEventListener('submit', function (e) { e.preventDefault(); finish(true); });
      dlg.querySelector('#dlg-no').onclick = function () { finish(false); };
      dlg.addEventListener('cancel', function (e) { e.preventDefault(); finish(false); }); // Esc
      dlg.addEventListener('click', function (e) { if (e.target === dlg) finish(false); }); // کلیک روی پس‌زمینه
      // نگه‌داشتن فوکوس داخل دیالوگ
      dlg.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); finish(false); return; }
        trapTab(dlg, e);
      });
      if (dlg.showModal) dlg.showModal(); else dlg.setAttribute('open', '');
      (input || dlg.querySelector(opts.danger ? '#dlg-no' : '#dlg-ok')).focus();
    });
    return pending;
  }
  function confirmDlg(opts) { return dialog(opts); }
  function promptDlg(opts) { opts = opts || {}; if (!(Array.isArray(opts.inputs) && opts.inputs.length)) opts.input = opts.input || {}; return dialog(opts); }
  function dialogOpen() { return !!d.querySelector('dialog.dlg'); }

  /* ---------- skeleton / empty state ---------- */
  function skeleton(tbody, cols, rows) {
    if (!tbody) return;
    var widths = [40, 70, 55, 85, 45, 60, 75, 50];
    var h = '';
    for (var r = 0; r < (rows || 6); r++) {
      h += '<tr class="sk-row" aria-hidden="true">';
      for (var c = 0; c < cols; c++) h += '<td><span class="sk" style="width:' + widths[(r + c) % widths.length] + '%"></span></td>';
      h += '</tr>';
    }
    tbody.innerHTML = h;
    tbody.setAttribute('aria-busy', 'true');
    // نمودارهای همان صفحه تا رسیدن داده شیمر نشان می‌دهند
    var v = tbody.closest('.view');
    if (v) Array.prototype.forEach.call(v.querySelectorAll('.view-charts .card > div[id]'), function (h) { if (!h.querySelector('svg,.hbars,.empty-st')) h.innerHTML = '<span class="sk blk" style="height:150px" aria-hidden="true"></span>'; });
  }
  function emptyRow(cols, o) {
    o = o || {};
    return '<tr class="empty-row"><td colspan="' + cols + '" class="empty"><div class="empty-st">' +
      '<span class="ei">' + icon(o.icon || 'inbox') + '</span>' +
      '<b>' + esc(o.title || 'موردی نیست') + '</b>' + (o.hint ? '<span>' + esc(o.hint) + '</span>' : '') +
      '</div></td></tr>';
  }

  /* ---------- motion: فقط وقتی کاربر «کاهش حرکت» را نخواسته ---------- */
  var mq = w.matchMedia ? w.matchMedia('(prefers-reduced-motion: reduce)') : null;
  function motionOk() { return !(mq && mq.matches); }
  function syncMotion() { d.documentElement.classList.toggle('motion', motionOk()); }
  syncMotion();
  if (mq && mq.addEventListener) mq.addEventListener('change', syncMotion);

  /** عدد فارسیِ قالب‌بندی‌شده (مثل «۱۲٬۳۴۵») → عدد صحیح؛ هر چیز دیگر (کسری، «۳ / ۴»، «+۲٪») → null. */
  function parseFaInt(s) {
    var t = String(s == null ? '' : s).replace(/[۰-۹]/g, function (c) { return '۰۱۲۳۴۵۶۷۸۹'.indexOf(c); }).replace(/[٬,\s]/g, '');
    return /^-?\d{1,15}$/.test(t) ? parseInt(t, 10) : null;
  }
  function faInt(n) { return Math.round(n).toLocaleString('fa-IR'); }
  /** عدد با واحد پول (اگر unit داده شده): «۱۲٬۳۴۵ ریال». */
  function withUnit(s, unit) { return unit ? s + ' ' + unit : s; }
  /**
   * شکل فشرده‌ی مبلغ برای جاهای تنگ (کاشی KPI، تیک محور): K/M/B با ارقام فارسی و ممیز «٫»؛
   * مثل «۲٫۲۷B ریال»، «۷۰۷٫۷M ریال»، «۸۲٫۷K ریال». زیر هزار همان عدد کامل.
   */
  var CMP = [[1e9, 'B'], [1e6, 'M'], [1e3, 'K']];
  function compactNum(v, unit) {
    if (v == null || !isFinite(v)) return '—';
    var a = Math.abs(v), i = a >= 1e9 ? 0 : a >= 1e6 ? 1 : a >= 1e3 ? 2 : -1, s;
    function rnd(q) { var p = q < 10 ? 100 : 10; return Math.round(q * p) / p; }
    if (i < 0) s = faInt(a);
    else {
      var r = rnd(a / CMP[i][0]);
      if (r >= 1000 && i > 0) { i--; r = rnd(a / CMP[i][0]); } // ۹۹۹٫۹۶K → ۱M (نه ۱٬۰۰۰K)
      s = r.toLocaleString('fa-IR', { maximumFractionDigits: 2 }) + CMP[i][1];
    }
    return withUnit((v < 0 && Math.round(a) ? '-' : '') + s, unit);
  }
  /** شمارش عدد از مقدار قبلی تا مقدار نهایی (حداکثر ~۹۰۰ms)؛ متن نهایی دقیقاً همان final است. fmt: قالب عددهای میانی (پیش‌فرض faInt). */
  function countUp(el, to, finalText, from, ms, fmt) {
    if (!el) return;
    if (el._cu) { cancelAnimationFrame(el._cu); el._cu = null; }
    if (!motionOk() || to == null || !isFinite(to) || from === to) { el.textContent = finalText; return; }
    from = from || 0; ms = ms || 850; fmt = fmt || faInt;
    var t0 = null;
    el.textContent = fmt(from);
    function step(t) {
      if (t0 == null) t0 = t;
      var p = Math.min(1, (t - t0) / ms), e = 1 - Math.pow(1 - p, 3);
      el.textContent = p < 1 ? fmt(from + (to - from) * e) : finalText;
      if (p < 1) el._cu = requestAnimationFrame(step); else el._cu = null;
    }
    el._cu = requestAnimationFrame(step);
  }

  /* ---------- KPI tiles ----------
     k.amount (عدد مبلغ به واحد نمایش) + k.unit: مبلغ کامل؛ اگر بلند است (۱۰ رقم به بالا) یا در کاشی جا نمی‌شود،
     شکل فشرده (K/M/B) نمایش داده می‌شود و مبلغ کامل در title و متن صفحه‌خوان می‌ماند. */
  var AMT_COMPACT_FROM = 1e9;
  /** متن نهایی کاشی مبلغ: کامل، یا فشرده اگر بلند است/سرریز می‌کند. خروجی: فشرده شد؟ */
  function fitAmount(el) {
    var a = +el.getAttribute('data-amt'), kv = el.parentNode;
    el.textContent = faInt(a);
    var cmp = Math.abs(a) >= AMT_COMPACT_FROM || (kv && kv.clientWidth > 0 && kv.scrollWidth > kv.clientWidth + 1);
    if (cmp) el.textContent = compactNum(a);
    el.classList.toggle('cmp', cmp);
    return cmp;
  }
  /** بعد از تغییر اندازه یا نمایش صفحه: کاشی‌های مبلغ دوباره اندازه‌گیری شوند (در حال شمارش نه). */
  function refitAmounts(root) {
    Array.prototype.forEach.call((root || d).querySelectorAll('.kpi .kn[data-amt]'), function (el) { if (!el._cu) fitAmount(el); });
  }
  function kpis(host, items) {
    if (!host) return;
    var prev = host._vals || [];
    host.innerHTML = (items || []).map(function (k, i) {
      var tr = k.trend != null && isFinite(k.trend) ? '<span class="trend ' + (k.trend > 0.05 ? 'up' : k.trend < -0.05 ? 'dn' : 'eq') + '" title="' + esc(k.trendHint || '') + '">' +
        icon(k.trend > 0.05 ? 'trending-up' : k.trend < -0.05 ? 'trending-down' : 'minus') + (k.trend > 0 ? '+' : '') + Number(Math.round(k.trend * 10) / 10).toLocaleString('fa-IR') + '٪</span>' : '';
      var hint = k.go ? '<button type="button" class="kh" data-goto="' + esc(k.go) + '">' + esc(k.hint || 'مشاهده') + '</button>'
        : (k.hint ? '<span class="kh" title="' + esc(k.hint) + '">' + esc(k.hint) + '</span>' : '');
      var amt = !k.loading && k.amount != null && isFinite(k.amount), full = amt ? withUnit(faInt(k.amount), k.unit) : '';
      var kv = amt
        ? '<span class="kv" title="' + esc(full) + '"><span class="kn" data-amt="' + Number(k.amount) + '" aria-hidden="true">' + esc(faInt(k.amount)) + '</span>' +
          (k.unit ? '<small aria-hidden="true">' + esc(k.unit) + '</small>' : '') + '<span class="sr-only">' + esc(full) + '</span></span>'
        : '<span class="kv"><span class="kn' + (k.loading ? ' loading' : '') + '">' + esc(k.loading ? '' : k.value == null ? '—' : k.value) + '</span>' + (k.unit && k.value != null && k.value !== '—' || k.unit && k.loading ? '<small>' + esc(k.unit) + '</small>' : '') + '</span>';
      return '<div class="kpi' + (k.accent ? ' accent' : '') + '"' + (k.id ? ' data-k="' + esc(k.id) + '"' : '') + (k.title ? ' title="' + esc(k.title) + '"' : '') + ' style="--i:' + i + '"><span class="ic">' + icon(k.icon || 'chart-bar') + '</span><div class="kt">' +
        '<span class="kl">' + esc(k.label) + tr + '</span>' + kv + hint + '</div></div>';
    }).join('');
    var vals = [];
    Array.prototype.forEach.call(host.querySelectorAll('.kn'), function (el, i) {
      var from = prev[i] != null ? prev[i] : 0;
      if (el.hasAttribute('data-amt')) {
        var a = +el.getAttribute('data-amt'), cmp = fitAmount(el);
        vals[i] = a;
        // شمارش با همان قالب متن نهایی؛ فشرده از اول فشرده می‌شمارد تا هیچ‌وقت از کاشی بیرون نزند
        countUp(el, a, el.textContent, from, null, cmp ? function (x) { return compactNum(x); } : null);
        return;
      }
      var txt = el.textContent, n = parseFaInt(txt);
      vals[i] = n;
      if (n != null) countUp(el, n, txt, from);
      if (el.classList.contains('loading')) el.insertAdjacentHTML('afterend', '<span class="sr-only">در حال دریافت</span>');
    });
    host._vals = vals;
  }

  /* ---------- ripple روی دکمه‌ها ---------- */
  d.addEventListener('pointerdown', function (e) {
    if (!motionOk() || e.button !== 0) return;
    var b = e.target.closest && e.target.closest('.btn,nav button:not(.nav-gh),.chipset button,.chips button,.pills button,.ibtn');
    if (!b || b.disabled) return;
    var r = b.getBoundingClientRect(), s = Math.max(r.width, r.height);
    var sp = d.createElement('span');
    sp.className = 'ripple';
    sp.style.width = sp.style.height = s + 'px';
    sp.style.left = (e.clientX - r.left - s / 2) + 'px';
    sp.style.top = (e.clientY - r.top - s / 2) + 'px';
    b.appendChild(sp);
    setTimeout(function () { sp.remove(); }, 650);
  }, true);

  /* ---------- reveal با IntersectionObserver ---------- */
  var io = ('IntersectionObserver' in w) ? new IntersectionObserver(function (ents) {
    ents.forEach(function (en) { if (en.isIntersecting) { en.target.classList.add('in'); io.unobserve(en.target); } });
  }, { rootMargin: '0px 0px -40px 0px', threshold: 0.08 }) : null;
  // اسکرول سریع ممکن است از روی کارت بپرد (IntersectionObserver خبر نمی‌دهد): هر کارتِ بالاتر از پایین صفحه نمایش داده شود
  var rvT = null;
  w.addEventListener('scroll', function () {
    if (rvT) return;
    rvT = setTimeout(function () {
      rvT = null;
      Array.prototype.forEach.call(d.querySelectorAll('.reveal:not(.in)'), function (el) {
        if (el.getBoundingClientRect().top < w.innerHeight) { el.classList.add('in'); if (io) io.unobserve(el); }
      });
    }, 120);
  }, { passive: true });
  function reveal(root) {
    Array.prototype.forEach.call((root || d).querySelectorAll('.reveal:not(.in)'), function (el) {
      if (!io || !motionOk()) el.classList.add('in'); else io.observe(el);
    });
  }

  /* ---------- ورود صفحه: ترتیب ظاهر شدن فرزندان مستقیم view ---------- */
  function enterView(view) {
    if (!view) return;
    var i = 0;
    Array.prototype.forEach.call(view.children, function (c) { if (!c.hidden) c.style.setProperty('--i', Math.min(i++, 8)); });
    reveal(view);
    refitAmounts(view);
  }

  /* ---------- نشانگر متحرک منوی کناری ---------- */
  function navIndicator() {
    var nav = d.getElementById('nav'); if (!nav) return;
    var ind = nav.querySelector('.nav-ind');
    if (!ind) { ind = d.createElement('span'); ind.className = 'nav-ind'; ind.setAttribute('aria-hidden', 'true'); nav.insertBefore(ind, nav.firstChild); }
    var on = nav.querySelector('button.on:not([hidden])');
    if (!on || !on.offsetParent) { ind.classList.remove('show'); return; }
    var nr = nav.getBoundingClientRect(), br = on.getBoundingClientRect();
    ind.style.transform = 'translateY(' + (br.top - nr.top) + 'px)';
    ind.style.height = br.height + 'px';
    ind.classList.add('show');
    d.documentElement.classList.add('ind-ok');
  }
  w.addEventListener('resize', function () { navIndicator(); });

  /* ---------- parallax ملایم روی اشکال تزئینی (.px با data-depth) ---------- */
  function parallax(scope) {
    if (!scope || scope._px) return;
    scope._px = true;
    scope.addEventListener('pointermove', function (e) {
      if (!motionOk()) return;
      var r = scope.getBoundingClientRect();
      var x = (e.clientX - r.left) / r.width - 0.5, y = (e.clientY - r.top) / r.height - 0.5;
      Array.prototype.forEach.call(scope.querySelectorAll('.px'), function (el) {
        var k = parseFloat(el.getAttribute('data-depth') || '10');
        el.style.translate = (x * k).toFixed(1) + 'px ' + (y * k).toFixed(1) + 'px';
      });
    });
    scope.addEventListener('pointerleave', function () {
      Array.prototype.forEach.call(scope.querySelectorAll('.px'), function (el) { el.style.translate = ''; });
    });
  }

  /* =====================================================================
     نمودارهای SVG دست‌نویس (بدون کتابخانه). محور زمان راست‌به‌چپ (RTL): اولین روز سمت راست.
     ===================================================================== */
  var NS = 'http://www.w3.org/2000/svg';
  var CHARTS = [];
  function niceMax(v) {
    if (!(v > 0)) return 1;
    var p = Math.pow(10, Math.floor(Math.log10(v))), n = v / p;
    return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10) * p;
  }
  /** مبلغ کوتاه با کلمه و واحد پول: «۱٫۲ میلیارد ریال»، «۷۰۷٫۷ میلیون ریال» (unit = cur() در app.js). */
  function shortNum(v, unit) {
    var a = Math.abs(v), s;
    if (a >= 1e9) s = (Math.round(v / 1e8) / 10).toLocaleString('fa-IR') + ' میلیارد';
    else if (a >= 1e6) s = (Math.round(v / 1e5) / 10).toLocaleString('fa-IR') + ' میلیون';
    else if (a >= 1e3) s = (Math.round(v / 1e2) / 10).toLocaleString('fa-IR') + ' هزار';
    else s = faInt(v);
    return withUnit(s, unit);
  }
  /** مسیر صاف با شکاف برای مقدارهای null: pts = [[x,y]|null]. */
  function gapPath(pts) { return runs(pts).map(smoothPath).join(' '); }
  function runs(pts) { var r = [], cur = []; pts.concat([null]).forEach(function (q) { if (q) cur.push(q); else { if (cur.length) r.push(cur); cur = []; } }); return r; }
  /** رنگ از متغیر CSS (یک‌جا تعریف‌شده در /shared/css/davur.css). */
  function color(name) { try { return getComputedStyle(d.documentElement).getPropertyValue(name).trim() || 'currentColor'; } catch (e) { return 'currentColor'; } }
  function palette() { var p = []; for (var i = 1; i <= 8; i++) p.push(color('--chart-' + i)); return p; }
  function smoothPath(pts) {
    if (!pts.length) return '';
    var p = 'M' + pts[0][0].toFixed(1) + ',' + pts[0][1].toFixed(1);
    for (var i = 1; i < pts.length; i++) {
      var a = pts[i - 1], b = pts[i], mx = (a[0] + b[0]) / 2;
      p += ' C' + mx.toFixed(1) + ',' + a[1].toFixed(1) + ' ' + mx.toFixed(1) + ',' + b[1].toFixed(1) + ' ' + b[0].toFixed(1) + ',' + b[1].toFixed(1);
    }
    return p;
  }
  function tipShow(host, x, y, html) {
    var t = host.querySelector('.ch-tip');
    if (!t) { t = d.createElement('div'); t.className = 'ch-tip'; t.setAttribute('aria-hidden', 'true'); /* نقطه‌ی فوکوس‌شده خودش aria-label دارد */ host.appendChild(t); }
    t.innerHTML = html;
    t.classList.add('on');
    // اندازهٔ واقعی تولتیپ را بعد از رندر می‌گیریم تا همیشه داخل کادر بماند.
    var hw = host.clientWidth, hh = host.clientHeight || 260;
    var tw = t.offsetWidth || 200, th = t.offsetHeight || 56;
    // اگر بالای نقطه جا نیست، زیر نقطه می‌نشیند؛ و اگر آن‌جا هم نبود، داخل کادر می‌ماند.
    var below = y - th - 12 < 4;
    t.classList.toggle('is-below', below);
    var half = Math.min(tw / 2, Math.max(0, hw / 2 - 6));
    t.style.left = Math.max(half, Math.min(hw - half, x)) + 'px';
    t.style.top = (below ? Math.max(4, Math.min(y + 16, hh - th - 6)) : y) + 'px';
  }
  function tipHide(host) { var t = host.querySelector('.ch-tip'); if (t) t.classList.remove('on'); }

  /**
   * نمودار ناحیه‌ای/خطی.
   * cfg: { labels: [iso...], series: [{name, color, values:[n|null], area:bool}], fmtX(i) → متن محور، tip(i) → HTML، height, ariaLabel }
   */
  function areaChart(host, cfg, noAnim) {
    if (!host) return;
    host._chart = { kind: 'area', cfg: cfg };
    if (CHARTS.indexOf(host) < 0) CHARTS.push(host);
    var W = Math.max(280, host.clientWidth || 600), H = cfg.height || 260;
    // yLeft: محور عمودی در سمت چپ (چیدمان راست‌به‌چپ داشبوردها)؛ پیش‌فرض همان چیدمان قبلی است.
    var padT = 14, padB = 30, padR = cfg.yLeft ? 16 : 74, padL = cfg.yLeft ? 76 : 12;
    var n = cfg.labels.length;
    var all = [];
    cfg.series.forEach(function (s) { s.values.forEach(function (v) { if (v != null) all.push(v); }); });
    var max = niceMax(Math.max.apply(null, all.concat([0])));
    var iw = W - padR - padL, ih = H - padT - padB;
    // xLtr: محور افقی از چپ به راست (قدیمی‌ترین نقطه سمت چپ)؛ پیش‌فرض همان RTL قبلی است.
    function X(i) { return n <= 1 ? padL + iw / 2 : (cfg.xLtr ? padL + i * iw / (n - 1) : W - padR - i * iw / (n - 1)); }
    function Y(v) { return padT + ih - (v / max) * ih; }
    var anim = !noAnim && motionOk();
    var uid = 'g' + Math.random().toString(36).slice(2, 8);
    var s = '<svg viewBox="0 0 ' + W + ' ' + H + '" role="group" aria-label="' + esc(cfg.ariaLabel || '') + '"><defs>';
    cfg.series.forEach(function (se, k) {
      s += '<linearGradient id="' + uid + k + '" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="' + se.color + '" stop-opacity=".32"/><stop offset="1" stop-color="' + se.color + '" stop-opacity="0"/></linearGradient>';
    });
    s += '</defs><g class="grid">';
    for (var g = 0; g <= 4; g++) {
      var gy = padT + ih * g / 4;
      s += '<line x1="' + padL + '" x2="' + (W - padR) + '" y1="' + gy + '" y2="' + gy + '"/>';
    }
    s += '</g><g class="ax">';
    // تیک‌های محور مبلغ: جای تنگ (padR) → شکل فشرده با واحد پول («۲٫۵B ریال»)
    for (g = 0; g <= 4; g++) {
      var yv = max * (4 - g) / 4;
      var yt = cfg.fmtY ? cfg.fmtY(yv) : cfg.unit ? compactNum(yv, cfg.unit) : shortNum(yv);
      s += '<text x="' + (cfg.yLeft ? padL - 8 : W - padR + 8) + '" y="' + (padT + ih * g / 4 + 4) + '" text-anchor="' + (cfg.yLeft ? 'end' : 'start') + '">' + esc(yt) + '</text>';
    }
    var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor(iw / 64))));
    for (var i = 0; i < n; i++) if (i % every === 0 || i === n - 1) s += '<text x="' + X(i) + '" y="' + (H - 8) + '" text-anchor="middle">' + esc(cfg.fmtX(i)) + '</text>';
    s += '</g><line class="guide" x1="0" x2="0" y1="' + padT + '" y2="' + (padT + ih) + '"/>';
    cfg.series.forEach(function (se, k) {
      // null = بدون مقدار: خط قطع می‌شود (cfg.zeroNull برای سری جمع روزانه، null را صفر می‌گیرد)
      var pts = se.values.map(function (v, j) { return v == null ? (cfg.zeroNull ? [X(j), Y(0)] : null) : [X(j), Y(v)]; });
      if (se.area) runs(pts).forEach(function (r) {
        var ar = smoothPath(r) + ' L' + r[r.length - 1][0].toFixed(1) + ',' + (padT + ih) + ' L' + r[0][0].toFixed(1) + ',' + (padT + ih) + ' Z';
        s += '<path class="ar' + (anim ? ' draw' : '') + '" d="' + ar + '" fill="url(#' + uid + k + ')"/>';
      });
      s += '<path class="ln' + (k ? ' l2' : '') + (anim ? ' draw' : '') + '" d="' + gapPath(pts) + '" stroke="' + se.color + '"/>';
    });
    // نقطه‌های قابل فوکوس: برای هر روز، روی همهٔ سری‌ها (نه فقط خط اول)
    s += '<g class="pts">';
    for (i = 0; i < n; i++) {
      var dots = '';
      cfg.series.forEach(function (se, k) {
        var raw = se.values[i], has = raw != null || cfg.zeroNull;
        var base = n > 20 || !has ? 0 : 4;
        dots += '<circle class="dot' + (k ? ' dk' + k : '') + '" data-k="' + k + '" data-r="' + base + '" cx="' + X(i) +
          '" cy="' + Y(raw == null ? 0 : raw) + '" r="' + base + '" stroke="' + se.color + '"/>';
      });
      s += '<g class="pt" tabindex="0" data-i="' + i + '" role="img" aria-label="' + esc(cfg.ariaPoint ? cfg.ariaPoint(i) : '') + '">' +
        '<rect class="hit" x="' + (X(i) - Math.max(6, iw / Math.max(1, n - 1) / 2)) + '" y="' + padT + '" width="' + Math.max(12, iw / Math.max(1, n - 1)) + '" height="' + ih + '"/>' +
        dots + '</g>';
    }
    s += '</g></svg>';
    host.innerHTML = s;
    var svg = host.querySelector('svg');
    if (anim) Array.prototype.forEach.call(svg.querySelectorAll('.ln'), function (p) { try { p.style.setProperty('--len', Math.ceil(p.getTotalLength()) + 'px'); } catch (e) { } });
    var guide = svg.querySelector('.guide');
    function act(i) {
      Array.prototype.forEach.call(svg.querySelectorAll('.pt'), function (p) { p.classList.toggle('act', +p.dataset.i === i); });
      Array.prototype.forEach.call(svg.querySelectorAll('.pt[data-i="' + i + '"] circle.dot'), function (dot) {
        if (+dot.dataset.r > 0) dot.setAttribute('r', 6.5);
      });
      guide.setAttribute('x1', X(i)); guide.setAttribute('x2', X(i)); guide.classList.add('on');
      var sc = host.clientWidth / W;
      tipShow(host, X(i) * sc, Y(Math.max.apply(null, cfg.series.map(function (q) { return q.values[i] || 0; }))) * sc, cfg.tip(i));
    }
    function deact() {
      Array.prototype.forEach.call(svg.querySelectorAll('.pt'), function (p) {
        p.classList.remove('act');
        Array.prototype.forEach.call(p.querySelectorAll('circle.dot'), function (dot) { dot.setAttribute('r', dot.dataset.r); });
      });
      guide.classList.remove('on'); tipHide(host);
    }
    svg.addEventListener('pointerover', function (e) { var p = e.target.closest('.pt'); if (p) act(+p.dataset.i); });
    svg.addEventListener('pointerleave', deact);
    svg.addEventListener('focusin', function (e) { var p = e.target.closest('.pt'); if (p) act(+p.dataset.i); });
    svg.addEventListener('focusout', deact);
    svg.addEventListener('keydown', function (e) {
      var p = e.target.closest('.pt'); if (!p) return;
      var i = +p.dataset.i, k = e.key === 'ArrowLeft' ? 1 : e.key === 'ArrowRight' ? -1 : 0; // RTL: چپ = روز بعد
      var to = e.key === 'Home' ? 0 : e.key === 'End' ? n - 1 : k ? Math.max(0, Math.min(n - 1, i + k)) : null;
      if (to == null) return;
      e.preventDefault();
      var nx = svg.querySelector('.pt[data-i="' + to + '"]'); if (nx) nx.focus();
    });
  }

  /**
   * ستون‌های گروهی + خط درصد روی محور دوم (راست‌به‌چپ: اولین گروه سمت راست).
   * cfg: { labels:[متن محور هر گروه], bars:[{name, color, values:[n]}], line:{name, color, values:[n|null]},
   *        unit (محور مبلغ، راست)، lineUnit (محور خط، چپ؛ پیش‌فرض «٪»)، tip(i) → HTML، ariaPoint(i)، ariaLabel، height، lineLabels(bool) }
   * افزودنی: cfg.lines = [{name, color, values:[n|null], money:bool, dash:bool}] به جای line (چند خط)؛ money = روی محور مبلغ (راست)،
   * بقیه روی محور درصد (چپ). null = شکاف. با line تنها رفتار قبلی بی‌تغییر است؛ bars می‌تواند [] باشد (نمودار فقط خطی).
   * رنگ‌ها می‌توانند var(--chart-n) باشند (در style نوشته می‌شوند تا با تم عوض شوند).
   * افزودنی: cfg.refLines = [{value, label, color, dash, index, axis}] خط مرجع افقی (پیش‌فرض قرمز خط‌چین)؛ index داده شود → فقط روی
   * همان گروه ستون، وگرنه سراسری؛ axis:'line' → محور درصد (چپ)، وگرنه محور ستون‌ها. مقدارش در مقیاس محور حساب می‌شود.
   */
  function comboChart(host, cfg, noAnim) {
    if (!host) return;
    host._chart = { kind: 'combo', cfg: cfg };
    if (CHARTS.indexOf(host) < 0) CHARTS.push(host);
    var W = Math.max(280, host.clientWidth || 600), H = cfg.height || 280;
    var lines = cfg.lines || (cfg.line ? [cfg.line] : []);
    var pctLines = lines.filter(function (l) { return !l.money; });
    var padT = 22, padB = 32, padR = 74, padL = pctLines.length ? 44 : 12;
    var n = cfg.labels.length, nb = cfg.bars.length;
    var all = [];
    cfg.bars.forEach(function (b) { b.values.forEach(function (v) { if (v != null) all.push(v); }); });
    lines.forEach(function (l) { if (l.money) l.values.forEach(function (v) { if (v != null) all.push(v); }); });
    var lv = [];
    pctLines.forEach(function (l) { l.values.forEach(function (v) { if (v != null) lv.push(v); }); });
    // خطوط مرجع (افزودنی): هم در مقیاس محور خودشان حساب می‌شوند تا خط بیرون نمودار نیفتد
    var refs = (cfg.refLines || []).filter(function (r) { return r && r.value != null && isFinite(r.value); });
    refs.forEach(function (r) { if (r.axis === 'line') lv.push(r.value); else all.push(r.value); });
    var max = niceMax(Math.max.apply(null, all.concat([0])));
    var lmax = niceMax(Math.max.apply(null, lv.concat([0])));
    var iw = W - padR - padL, ih = H - padT - padB, gw = iw / Math.max(1, n);
    var bw = Math.max(3, Math.min(30, gw * 0.72 / Math.max(1, nb))), gap = nb > 1 ? Math.min(4, bw * 0.2) : 0;
    function C(i) { return W - padR - (i + 0.5) * gw; } // مرکز گروه i (RTL)
    function Y(v) { return padT + ih - (Math.max(0, v) / max) * ih; }
    function YL(v) { return padT + ih - (Math.max(0, v) / lmax) * ih; }
    var lu = cfg.lineUnit == null ? '٪' : cfg.lineUnit;
    var anim = !noAnim && motionOk();
    var s = '<svg viewBox="0 0 ' + W + ' ' + H + '" role="group" aria-label="' + esc(cfg.ariaLabel || '') + '"><g class="grid">';
    for (var g = 0; g <= 4; g++) { var gy = padT + ih * g / 4; s += '<line x1="' + padL + '" x2="' + (W - padR) + '" y1="' + gy + '" y2="' + gy + '"/>'; }
    s += '</g><g class="ax">';
    for (g = 0; g <= 4; g++) s += '<text x="' + (cfg.yLeft ? padL - 8 : W - padR + 8) + '" y="' + (padT + ih * g / 4 + 4) + '" text-anchor="' + (cfg.yLeft ? 'end' : 'start') + '">' + esc(cfg.unit ? compactNum(max * (4 - g) / 4, cfg.unit) : shortNum(max * (4 - g) / 4)) + '</text>';
    if (pctLines.length) for (g = 0; g <= 4; g++) s += '<text class="ax-l" x="' + (padL - 6) + '" y="' + (padT + ih * g / 4 + 4) + '" text-anchor="end">' + esc(Number(Math.round(lmax * (4 - g) / 4 * 10) / 10).toLocaleString('fa-IR') + lu) + '</text>';
    // برچسب محور افقی: اگر جا تنگ است یکی‌درمیان، و متن بلند کوتاه می‌شود (متن کامل در tooltip)
    var every = Math.max(1, Math.ceil(n / Math.max(1, Math.floor(iw / 64)))), maxCh = Math.max(4, Math.floor(gw * every / 7));
    for (var i = 0; i < n; i++) if (i % every === 0) {
      var lb = String(cfg.labels[i] == null ? '' : cfg.labels[i]);
      s += '<text x="' + C(i).toFixed(1) + '" y="' + (H - 9) + '" text-anchor="middle">' + esc(lb.length > maxCh ? lb.slice(0, maxCh - 1) + '…' : lb) + '</text>';
    }
    s += '</g><g class="cbars">';
    for (i = 0; i < n; i++) {
      var tw = nb * bw + (nb - 1) * gap, x0 = C(i) + tw / 2;
      cfg.bars.forEach(function (b, k) {
        var v = b.values[i] || 0, y = Y(v), h = padT + ih - y;
        s += '<rect class="cb' + (anim ? ' grow' : '') + '" style="fill:' + b.color + ';--i:' + Math.min(i, 20) + '" x="' + (x0 - (k + 1) * bw - k * gap).toFixed(1) + '" y="' + y.toFixed(1) + '" width="' + bw.toFixed(1) + '" height="' + Math.max(v > 0 ? 1 : 0, h).toFixed(1) + '" rx="' + Math.min(4, bw / 3).toFixed(1) + '"/>';
      });
    }
    s += '</g>';
    if (refs.length) {
      s += '<g class="crefs" aria-hidden="true">';
      refs.forEach(function (r) {
        var col = r.color || 'var(--danger-chart, #FF4A55)', y = (r.axis === 'line' ? YL(r.value) : Y(r.value)).toFixed(1);
        var per = r.index != null && r.index >= 0 && r.index < n, x1, x2;
        if (per) { var half = Math.max(3, Math.min(gw / 2 - 1, (nb * bw + (nb - 1) * gap) / 2 + 6)); x1 = C(r.index) - half; x2 = C(r.index) + half; }
        else { x1 = padL; x2 = W - padR; }
        s += '<line x1="' + x1.toFixed(1) + '" x2="' + x2.toFixed(1) + '" y1="' + y + '" y2="' + y + '" style="stroke:' + col + ';stroke-width:2' + (r.dash === false ? '' : ';stroke-dasharray:5 3') + '"/>';
        // برچسب: سراسری کنار چپ، تک‌ستونی بالای خط وسط ستون (فقط اگر جا هست)
        if (r.label && (!per || gw >= 34))
          s += '<text x="' + (per ? C(r.index) : x1 + 4).toFixed(1) + '" y="' + (+y - 4).toFixed(1) + '" text-anchor="' + (per ? 'middle' : 'start') + '" style="fill:' + col + ';font-size:10px;font-weight:700">' + esc(r.label) + '</text>';
      });
      s += '</g>';
    }
    lines.forEach(function (ln) {
      var pts = ln.values.map(function (v, j) { return v == null ? null : [C(j), ln.money ? Y(v) : YL(v)]; });
      s += '<path class="ln l2' + (anim ? ' draw' : '') + '" d="' + runs(pts).map(function (r) { return r.map(function (q, j) { return (j ? 'L' : 'M') + q[0].toFixed(1) + ',' + q[1].toFixed(1); }).join(' '); }).join(' ') + '" style="stroke:' + ln.color + (ln.dash ? ';stroke-dasharray:6 4' : '') + '"/>';
      // برچسب مقدار فقط وقتی یک خط درصد تنهاست (همان رفتار قبلی)
      var showLbl = lines.length === 1 && !ln.money && cfg.lineLabels !== false && n <= 16;
      pts.forEach(function (q, j) {
        if (!q) return;
        s += '<circle class="cdot" cx="' + q[0].toFixed(1) + '" cy="' + q[1].toFixed(1) + '" r="' + (n > 40 ? 2.5 : 4) + '" style="stroke:' + ln.color + '"/>';
        if (showLbl) s += '<text class="clbl" x="' + q[0].toFixed(1) + '" y="' + (q[1] - 9).toFixed(1) + '" text-anchor="middle">' + esc(Number(Math.round(ln.values[j] * 10) / 10).toLocaleString('fa-IR') + lu) + '</text>';
      });
    });
    s += '<g class="pts">';
    for (i = 0; i < n; i++) s += '<g class="pt" tabindex="0" data-i="' + i + '" role="img" aria-label="' + esc(cfg.ariaPoint ? cfg.ariaPoint(i) : '') + '"><rect class="hit" x="' + (C(i) - gw / 2).toFixed(1) + '" y="' + padT + '" width="' + gw.toFixed(1) + '" height="' + ih + '"/></g>';
    s += '</g></svg>';
    host.innerHTML = s;
    var svg = host.querySelector('svg');
    if (anim) Array.prototype.forEach.call(svg.querySelectorAll('.ln'), function (p) { try { p.style.setProperty('--len', Math.ceil(p.getTotalLength()) + 'px'); } catch (e) { } });
    function act(i) {
      Array.prototype.forEach.call(svg.querySelectorAll('.pt'), function (p) { p.classList.toggle('act', +p.dataset.i === i); });
      var top = Math.min.apply(null, cfg.bars.map(function (b) { return Y(b.values[i] || 0); })
        .concat(lines.filter(function (l) { return l.values[i] != null; }).map(function (l) { return l.money ? Y(l.values[i]) : YL(l.values[i]); }))
        .concat([padT + ih]));
      var sc = host.clientWidth / W;
      if (cfg.tip) tipShow(host, C(i) * sc, top * sc, cfg.tip(i));
    }
    function deact() { Array.prototype.forEach.call(svg.querySelectorAll('.pt'), function (p) { p.classList.remove('act'); }); tipHide(host); }
    svg.addEventListener('pointerover', function (e) { var p = e.target.closest('.pt'); if (p) act(+p.dataset.i); });
    svg.addEventListener('pointerleave', deact);
    svg.addEventListener('focusin', function (e) { var p = e.target.closest('.pt'); if (p) act(+p.dataset.i); });
    svg.addEventListener('focusout', deact);
    svg.addEventListener('keydown', function (e) {
      var p = e.target.closest('.pt'); if (!p) return;
      var i = +p.dataset.i, k = e.key === 'ArrowLeft' ? 1 : e.key === 'ArrowRight' ? -1 : 0; // RTL: چپ = بعدی
      var to = e.key === 'Home' ? 0 : e.key === 'End' ? n - 1 : k ? Math.max(0, Math.min(n - 1, i + k)) : null;
      if (to == null) return;
      e.preventDefault();
      var nx = svg.querySelector('.pt[data-i="' + to + '"]'); if (nx) nx.focus();
    });
  }

  /** دونات. cfg: { items:[{label, value, color}], center:{value, label}, fmt(v), ariaLabel } */
  function donut(host, cfg, noAnim) {
    if (!host) return;
    host._chart = { kind: 'donut', cfg: cfg };
    var items = cfg.items.filter(function (x) { return x.value > 0; });
    var tot = items.reduce(function (a, x) { return a + x.value; }, 0);
    if (!(tot > 0)) { host.innerHTML = emptyBlock(cfg.empty); return; }
    var R = 80, C = 2 * Math.PI * R, off = 0, anim = !noAnim && motionOk();
    var s = '<div class="donut"><svg viewBox="0 0 200 200" role="group" aria-label="' + esc(cfg.ariaLabel || '') + '">' +
      '<circle cx="100" cy="100" r="' + R + '" fill="none" stroke="var(--surface-3)" stroke-width="22"/>';
    items.forEach(function (x, i) {
      var len = tot ? x.value / tot * C : 0, gapL = items.length > 1 ? Math.min(3, len / 3) : 0;
      s += '<circle class="seg' + (anim ? ' draw' : '') + '" tabindex="0" data-i="' + i + '" role="img" aria-label="' + esc(x.label + ': ' + (cfg.fmtFull || cfg.fmt)(x.value) + ' (' + faInt(x.value / tot * 100) + '٪)') + '" cx="100" cy="100" r="' + R + '" stroke="' + x.color + '"' +
        ' style="--i:' + i + ';--c:' + C.toFixed(1) + 'px;stroke-dasharray:' + Math.max(0, len - gapL).toFixed(1) + ' ' + C.toFixed(1) + ';stroke-dashoffset:' + (-off).toFixed(1) + '"/>';
      off += len;
    });
    s += '</svg><div class="ctr"><div><b' + (cfg.center.title ? ' title="' + esc(cfg.center.title) + '"' : '') + '>' + esc(cfg.center.value) + '</b>' +
      (cfg.center.unit ? '<u>' + esc(cfg.center.unit) + '</u>' : '') +
      '<span>' + esc(cfg.center.label) + '</span></div></div></div>' +
      '<ul class="dlegend">' + items.map(function (x, i) {
        return '<li data-i="' + i + '" style="--c:' + x.color + '"><i></i><span title="' + esc(x.label) + '">' + esc(x.label) + '</span><b' + (cfg.fmtFull ? ' title="' + esc(cfg.fmtFull(x.value)) + '"' : '') + '>' + esc(cfg.fmt(x.value)) + '</b><small>' + faInt(x.value / tot * 100) + '٪</small></li>';
      }).join('') + '</ul>';
    host.innerHTML = '<div class="donut-wrap">' + s + '</div>';
    function act(i, on) {
      Array.prototype.forEach.call(host.querySelectorAll('.seg,.dlegend li'), function (el) { el.classList.toggle('act', on && +el.dataset.i === i); });
    }
    host.onpointerover = function (e) { var el = e.target.closest('[data-i]'); if (el) act(+el.dataset.i, true); };
    host.onpointerout = function () { act(-1, false); };
    host.onfocusin = function (e) { var el = e.target.closest('[data-i]'); if (el) act(+el.dataset.i, true); };
    host.onfocusout = function () { act(-1, false); };
  }

  /** اسپارک‌لاین کوچک (SVG). values: اعداد یا null؛ null جای خودش روی محور x را نگه می‌دارد (شکاف). */
  function sparkline(values, color, label) {
    var v = values.filter(function (x) { return x != null; });
    var W = 110, H = 36, p = 3, n = values.length;
    if (v.length < 2) return '<svg class="spark" viewBox="0 0 ' + W + ' ' + H + '" role="img" aria-label="' + esc(label) + '"><line x1="' + p + '" x2="' + (W - p) + '" y1="' + H / 2 + '" y2="' + H / 2 + '" stroke="' + color + '" stroke-width="2" stroke-dasharray="3 4"/></svg>';
    var mn = Math.min.apply(null, v), mx = Math.max.apply(null, v), rg = mx - mn || 1;
    var pts = values.map(function (x, i) { return x == null ? null : [W - p - i * (W - 2 * p) / (n - 1), H - p - (x - mn) / rg * (H - 2 * p)]; }); // RTL
    var anim = motionOk();
    var areas = runs(pts).filter(function (r) { return r.length > 1; }).map(function (r) {
      return '<path class="ar" d="' + smoothPath(r) + ' L' + r[r.length - 1][0] + ',' + H + ' L' + r[0][0] + ',' + H + ' Z" fill="' + color + '"/>';
    }).join('');
    return '<svg class="spark" viewBox="0 0 ' + W + ' ' + H + '" role="img" aria-label="' + esc(label) + '"><title>' + esc(label) + '</title>' + areas +
      '<path class="ln' + (anim ? ' sp-draw' : '') + '" d="' + gapPath(pts) + '" stroke="' + color + '"/></svg>';
  }

  function emptyBlock(o) {
    o = o || {};
    return '<div class="empty-st chart-empty"><span class="ei">' + icon(o.icon || 'chart-donut') + '</span><b>' + esc(o.title || 'داده‌ای برای نمودار نیست') + '</b>' + (o.hint ? '<span>' + esc(o.hint) + '</span>' : '') + '</div>';
  }
  /** میله‌های افقی. cfg: { items:[{label, value, color?}], fmt(v), ariaLabel, empty } */
  function bars(host, cfg) {
    if (!host) return;
    var items = (cfg.items || []).filter(function (x) { return x.value > 0; });
    var mx = Math.max.apply(null, items.map(function (x) { return x.value; }).concat([0]));
    if (!(mx > 0)) { host.innerHTML = emptyBlock(cfg.empty); return; }
    var pal = palette();
    host.innerHTML = '<ul class="hbars" aria-label="' + esc(cfg.ariaLabel || '') + '">' + items.map(function (x, i) {
      return '<li style="--i:' + i + '"><span class="hb-l" title="' + esc(x.label) + '">' + esc(x.label) + '</span>' +
        '<span class="hb-t" role="img" aria-label="' + esc(x.label + ': ' + (cfg.fmtFull || cfg.fmt)(x.value)) + '"><i style="width:' + (x.value / mx * 100).toFixed(1) + '%;--c:' + (x.color || pal[i % pal.length]) + '"></i></span>' +
        '<span class="hb-v"' + (cfg.fmtFull ? ' title="' + esc(cfg.fmtFull(x.value)) + '"' : '') + '>' + esc(cfg.fmt(x.value)) + '</span></li>';
    }).join('') + '</ul>';
  }

  /* ---------- fade-in ردیف‌ها فقط در اولین رندر هر جدول (نه با هر فیلتر/مرتب‌سازی/تازه‌سازی) ---------- */
  function firstRowsAnim() {
    Array.prototype.forEach.call(d.querySelectorAll('table tbody[id]'), function (tb) {
      var mo = new MutationObserver(function () {
        var real = Array.prototype.some.call(tb.rows, function (r) { return !r.classList.contains('sk-row'); });
        if (!real) return;
        mo.disconnect();
        if (!motionOk()) return;
        tb.classList.add('rows-anim');
        setTimeout(function () { tb.classList.remove('rows-anim'); }, 900);
      });
      mo.observe(tb, { childList: true });
    });
  }
  /** بعد از درج اسپارک‌لاین‌ها: طول مسیر برای انیمیشن رسم. */
  function sparkDraw(root) {
    Array.prototype.forEach.call((root || d).querySelectorAll('.spark .ln.sp-draw'), function (p, i) {
      try { p.style.setProperty('--len', Math.ceil(p.getTotalLength()) + 'px'); p.style.animation = 'draw .9s var(--ease) ' + (0.25 + i * 0.08) + 's backwards'; } catch (e) { }
    });
  }
  var rsT = null;
  w.addEventListener('resize', function () {
    clearTimeout(rsT);
    rsT = setTimeout(function () {
      CHARTS = CHARTS.filter(function (h) { return d.contains(h); });
      CHARTS.forEach(function (h) { if (!h._chart || !h.offsetParent) return; if (h._chart.kind === 'area') areaChart(h, h._chart.cfg, true); else if (h._chart.kind === 'combo') comboChart(h, h._chart.cfg, true); });
      refitAmounts();
    }, 180);
  });

  /* ---------- status line (متن وضعیت زیر فرم‌ها) ---------- */
  function status(el, text, kind) {
    if (!el) return;
    el.textContent = text || '';
    el.classList.toggle('is-err', kind === 'err');
    el.classList.toggle('is-ok', kind === 'ok');
  }

  /* ---------- filter chips: یک select موجود را به صورت چیپ نشان می‌دهد (select و onchange اصلی دست‌نخورده) ---------- */
  function chipify(sel) {
    var box = d.createElement('div');
    box.className = 'chipset';
    box.setAttribute('role', 'group');
    var lb = d.querySelector('label[for="' + sel.id + '"]');
    if (lb) { lb.id = lb.id || sel.id + '-lbl'; lb.removeAttribute('for'); box.setAttribute('aria-labelledby', lb.id); }
    else box.setAttribute('aria-label', sel.dataset.chips || '');
    sel.parentNode.insertBefore(box, sel.nextSibling);
    sel.hidden = true;
    function render() {
      box.innerHTML = Array.prototype.map.call(sel.options, function (o) {
        return '<button type="button" data-val="' + esc(o.value) + '" aria-pressed="' + (o.value === sel.value) + '">' + esc(o.textContent) + '</button>';
      }).join('');
    }
    box.addEventListener('click', function (e) {
      var b = e.target.closest('button[data-val]'); if (!b) return;
      if (sel.value === b.dataset.val) return;
      sel.value = b.dataset.val;
      sel.dispatchEvent(new Event('change', { bubbles: true }));
    });
    sel.addEventListener('change', render);
    render();
  }

  /* ---------- جستجوی سمت کاربر روی ردیف‌های یک جدول (data-filter="tbody-id") ---------- */
  /** ی/ک عربی، ارقام فارسی/عربی → لاتین، حروف کوچک (تا «۳۲۵» و «325» هر دو پیدا شوند) */
  function normSearch(s) {
    return String(s).replace(/ي/g, 'ی').replace(/ك/g, 'ک')
      .replace(/[۰-۹]/g, function (c) { return String(c.charCodeAt(0) - 0x06F0); })
      .replace(/[٠-٩]/g, function (c) { return String(c.charCodeAt(0) - 0x0660); })
      .toLowerCase();
  }
  function rowText(tr, cellSel) {
    // data-filter-cell: جستجو فقط در همان خانه (مثلاً فقط شماره حواله)
    var cell = cellSel && tr.querySelector(cellSel);
    if (cellSel) return normSearch(cell ? cell.textContent : '');
    var t = tr.textContent;
    Array.prototype.forEach.call(tr.querySelectorAll('input:not([type=checkbox]):not([type=password]),select'), function (i) {
      t += ' ' + (i.tagName === 'SELECT' ? (i.options[i.selectedIndex] || {}).textContent : i.value);
    });
    return normSearch(t);
  }
  function tableFilter(input) {
    var tb = d.getElementById(input.dataset.filter); if (!tb) return;
    function apply() {
      var q = normSearch(input.value.trim());
      var rows = Array.prototype.slice.call(tb.rows).filter(function (r) { return !r.classList.contains('empty-row') && !r.classList.contains('sk-row') && !r.classList.contains('nomatch'); });
      var shown = 0;
      rows.forEach(function (r) { var ok = !q || rowText(r, input.dataset.filterCell).indexOf(q) >= 0; r.hidden = !ok; if (ok) shown++; });
      var nm = tb.querySelector('tr.nomatch');
      if (q && rows.length && !shown) {
        if (!nm) {
          var cols = (tb.closest('table').tHead.rows[0] || { cells: [] }).cells.length || 1;
          tb.insertAdjacentHTML('beforeend', emptyRow(cols, { icon: 'search', title: 'نتیجه‌ای پیدا نشد', hint: 'عبارت دیگری را جستجو کنید.' }).replace('empty-row', 'nomatch'));
        }
      } else if (nm) nm.remove();
    }
    input.addEventListener('input', apply);
    new MutationObserver(function (m) {
      if (m.some(function (x) { return Array.prototype.some.call(x.addedNodes, function (n) { return !(n.classList && n.classList.contains('nomatch')); }); })) apply();
    }).observe(tb, { childList: true });
  }

  /* ---------- منوی کشویی موبایل ---------- */
  function initDrawerNav() {
    var side = d.getElementById('side'), scrim = d.getElementById('scrim'), btn = d.getElementById('menu-btn'), x = d.getElementById('side-close');
    if (!side || !btn) return;
    function set(open) {
      side.classList.toggle('open', open); if (scrim) scrim.classList.toggle('open', open);
      btn.setAttribute('aria-expanded', String(open));
      if (open) { void side.offsetWidth; /* visibility:visible باید قبل از focus اعمال شود */ var f = side.querySelector('nav button.on, nav a.on') || side.querySelector('nav button:not([hidden]):not(.nav-gh), nav a:not([hidden])'); if (f) f.focus(); }
    }
    btn.addEventListener('click', function () { set(!side.classList.contains('open')); });
    if (x) x.addEventListener('click', function () { set(false); btn.focus(); });
    if (scrim) scrim.addEventListener('click', function () { set(false); });
    side.addEventListener('click', function (e) { if (e.target.closest('nav button:not(.nav-gh), nav a')) set(false); }); // .nav-gh = سرگروه تاشوی منوی قیمت‌گذاری (صفحه نیست)
    d.addEventListener('keydown', function (e) { if (e.key === 'Escape' && side.classList.contains('open') && !dialogOpen()) { set(false); btn.focus(); } });
    w.addEventListener('resize', function () { if (w.innerWidth > 860 && side.classList.contains('open')) set(false); });
  }

  function init() {
    Array.prototype.forEach.call(d.querySelectorAll('select.chip-src'), chipify);
    Array.prototype.forEach.call(d.querySelectorAll('input[data-filter]'), tableFilter);
    initDrawerNav();
    firstRowsAnim();
  }
  if (d.readyState === 'loading') d.addEventListener('DOMContentLoaded', init); else init();

  w.UI = {
    toast: toast, trapTab: trapTab, confirm: confirmDlg, prompt: promptDlg, dialogOpen: dialogOpen,
    skeleton: skeleton, emptyRow: emptyRow, kpis: kpis, status: status, icon: icon,
    motionOk: motionOk, countUp: countUp, parseFaInt: parseFaInt, reveal: reveal, enterView: enterView, navIndicator: navIndicator, parallax: parallax,
    areaChart: areaChart, comboChart: comboChart, donut: donut, bars: bars, emptyBlock: emptyBlock, color: color, palette: palette, sparkline: sparkline, sparkDraw: sparkDraw, shortNum: shortNum,
    compactNum: compactNum, refitAmounts: refitAmounts
  };
})(window, document);
