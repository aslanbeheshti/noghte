/* «فروش کالا به تفکیک کانال» (#v-chsales) — فاز A هزینه‌ی کانال. فقط از api/sepidz-channel-sales (دیتابیس اپ؛ هیچ تماس با سپیدز از مرورگر).
   گزارش: هر سه نقش Admin، Finance و Viewer. نگاشت روش فروش سپیدز → کانال ERP: مشاهده هر سه، ویرایش Admin و Finance.
   app.js با show('chsales') → ChannelSalesView.open({ role, currency, today }) صدا می‌زند. */
(function (w) {
  'use strict';
  var $ = App.$, fa = App.fa, fa2 = App.fa2, esc = App.esc, toast = App.toast;
  var API = '/api/sepidz-channel-sales';
  var S = { inited: false, role: null, currency: 'ریال', today: null, data: null, map: null, seq: 0, mapSeq: 0, sel: null };

  function canEdit() { return S.role === 'Admin' || S.role === 'Finance'; }
  function money(n) { return fa(n == null ? n : (S.currency === 'تومان' ? n / 10 : n)); }
  function moneyU(n) { return n == null || isNaN(n) ? '—' : money(n) + '<small class="cu">' + esc(S.currency) + '</small>'; }
  /** زمان UTC سرور (گاهی بدون Z) → تاریخ و ساعت شمسی تهران */
  function when(s) {
    var d = new Date(/[zZ]|[+-]dd:?dd$/.test(s) ? s : s + 'Z');
    if (isNaN(d)) return '';
    return d.toLocaleDateString('fa-IR-u-ca-persian', { timeZone: 'Asia/Tehran' }) + ' ' + d.toLocaleTimeString('fa-IR', { timeZone: 'Asia/Tehran', hour: '2-digit', minute: '2-digit' });
  }
  function pct(a, b) { return b ? (a / b * 100).toLocaleString('fa-IR', { maximumFractionDigits: 1 }) + '٪' : '—'; }

  async function load() {
    var from = J.jval($('#cs-from')), to = J.jval($('#cs-to'));
    if (!from || !to) { toast('بازه را به شکل ۱۴۰۵/۰۸/۰۱ وارد کنید', 1); return; }
    if (from > to) { toast('«از تاریخ» بعد از «تا تاریخ» است.', 1); return; }
    var seq = ++S.seq, branch = $('#cs-branch').value;
    var st = $('#cs-status'); st.className = 'status'; st.textContent = 'در حال دریافت…';
    var r = await App.get(API + '?from=' + from + '&to=' + to + (branch ? '&branchId=' + encodeURIComponent(branch) : ''));
    if (seq !== S.seq) return;
    if (!r.ok || !r.data) {
      st.className = 'status is-err'; st.textContent = (r.data && r.data.message) || 'دریافت گزارش ناموفق بود.';
      // بارگذاری ناموفق: کاشی‌ها و هشدارهای قبلی نمانند
      S.data = null; UI.kpis($('#cs-kpis'), []);
      $('#cs-warn').hidden = true; $('#cs-warn').innerHTML = '';
      $('#cs-body').hidden = true; return;
    }
    st.textContent = '';
    S.data = r.data;
    render();
  }

  function branchOptions(opts) {
    var sel = $('#cs-branch'), cur = sel.value;
    sel.innerHTML = '<option value="">همه‌ی شعب</option>' + (opts || []).map(function (o) {
      return '<option value="' + o.id + '">' + esc(o.title) + '</option>';
    }).join('');
    // شعبه‌ی انتخاب‌شده‌ای که در گزینه‌ها نیست (مثلاً نگاشتش برداشته شد) هم بماند
    if (cur && !(opts || []).some(function (o) { return String(o.id) === cur; }))
      sel.insertAdjacentHTML('beforeend', '<option value="' + esc(cur) + '">#' + esc(cur) + '</option>');
    sel.value = cur;
  }

  function render() {
    var d = S.data;
    branchOptions(d.branchOptions);
    var diffQ = Math.abs(d.quantity - d.itemSalesQuantity) > 0.001, diffN = Math.abs(d.netSales - d.itemSalesNet) > 1;
    UI.kpis($('#cs-kpis'), [
      { label: 'فروش خالص (به تفکیک کانال)', amount: S.currency === 'تومان' ? d.netSales / 10 : d.netSales, unit: S.currency, icon: 'arrows-split-2', accent: true },
      { label: 'فروش خالص «خلاصه فروش به تفکیک کالا»', amount: S.currency === 'تومان' ? d.itemSalesNet / 10 : d.itemSalesNet, unit: S.currency, icon: 'receipt', hint: diffN ? 'برابر نیست' : 'برابر' },
      { label: 'مقدار فروخته‌شده', value: fa2(d.quantity), icon: 'package', hint: diffQ ? 'خلاصه‌ی کالا: ' + fa2(d.itemSalesQuantity) : 'برابر با خلاصه‌ی کالا' }
    ]);
    var warns = [];
    if (diffQ || diffN) warns.push('جمع این گزارش با «خلاصه فروش به تفکیک کالا» همان بازه برابر نیست (مقدار ' + fa2(d.quantity) + ' در برابر ' + fa2(d.itemSalesQuantity) +
      '، فروش خالص ' + money(d.netSales) + ' در برابر ' + money(d.itemSalesNet) + '). روزی که ناقص دریافت شده را دوباره دریافت کنید؛ اگر باقی ماند، دو گزارش سپیدز («مرور فروش» و «خلاصه فروش به تفکیک کالا») برای آن روز با هم فرق دارند.');
    if (d.missingChannelDays && d.missingChannelDays.length)
      warns.push('برای ' + fa(d.missingChannelDays.length) + ' روز فروش کالا هست ولی فروش به تفکیک کانال نیست (' +
        d.missingChannelDays.slice(0, 8).map(J.isoToJ).join('، ') + (d.missingChannelDays.length > 8 ? '، …' : '') + ')؛ این روزها را دوباره از سپیدز دریافت کنید.');
    var unknown = (d.methods || []).filter(function (m) { return m.unknown; })[0];
    if (unknown) warns.push(fa2(unknown.quantity) + ' واحد (فروش خالص ' + money(unknown.netSales) + ') زیر «نامشخص» است: فاکتورش در همان روز و شعبه پیدا نشد.');
    var wl = $('#cs-warn'); wl.hidden = !warns.length; wl.innerHTML = warns.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('');

    var body = $('#cs-body');
    if (!d.methods || !d.methods.length) {
      body.hidden = true;
      $('#cs-status').textContent = 'برای این بازه فروشی به تفکیک کانال ذخیره نشده است؛ فروش کالا را از سپیدز دریافت کنید.';
      return;
    }
    body.hidden = false;
    $('#cs-groups').innerHTML = d.groups.map(function (g) {
      return '<tr><td><b>' + esc(g.label) + '</b>' + (g.channels.length ? '' : ' <small class="muted">(در هزینه‌ی کانال نمی‌آید)</small>') + '</td><td>' + esc(g.methods.join('، ')) +
        '</td><td class="n">' + fa2(g.quantity) + '</td><td class="n">' + moneyU(g.netSales) + '</td><td class="n">' + pct(g.netSales, d.netSales) + '</td></tr>';
    }).join('');
    $('#cs-methods').innerHTML = d.methods.map(function (m, i) {
      return '<tr data-i="' + i + '" tabindex="0" style="cursor:pointer"' + (S.sel === m.title ? ' class="sel"' : '') + '><td>' + esc(m.title) + '</td><td>' + esc(m.channelLabel) +
        '</td><td class="n">' + fa2(m.quantity) + '</td><td class="n">' + moneyU(m.grossTotal) + '</td><td class="n">' + moneyU(m.totalDiscount) + '</td><td class="n">' + moneyU(m.netSales) + '</td></tr>';
    }).join('');
    var still = d.methods.filter(function (m) { return m.title === S.sel; })[0];
    showItems(still || null);
  }

  function showItems(m) {
    S.sel = m ? m.title : null;
    var card = $('#cs-items-card');
    card.hidden = !m;
    [].forEach.call($('#cs-methods').querySelectorAll('tr'), function (tr) {
      var mm = S.data.methods[+tr.dataset.i]; tr.classList.toggle('sel', !!m && mm && mm.title === m.title);
    });
    if (!m) return;
    $('#cs-items-h').textContent = 'کالاهای «' + m.title + '» — ' + m.channelLabel;
    $('#cs-items').innerHTML = m.items.map(function (it) {
      return '<tr><td>' + esc(String(it.itemNumber)) + '</td><td>' + esc(it.itemTitle) + (it.goodsCode ? ' <small class="muted">' + esc(it.goodsCode) + '</small>' : '') +
        '</td><td class="n">' + fa2(it.quantity) + '</td><td class="n">' + moneyU(it.grossTotal) + '</td><td class="n">' + moneyU(it.totalDiscount) + '</td><td class="n">' + moneyU(it.netSales) + '</td></tr>';
    }).join('');
  }

  /* ---------- نگاشت ---------- */
  async function loadMap() {
    var seq = ++S.mapSeq;
    var st = $('#cs-map-status'); st.className = 'status'; st.textContent = 'در حال دریافت…';
    var r = await App.get(API + '/map');
    if (seq !== S.mapSeq) return; // پاسخ قدیمی‌تر روی تازه‌تر ننشیند
    if (!r.ok || !r.data) { st.className = 'status is-err'; st.textContent = (r.data && r.data.message) || 'دریافت نگاشت ناموفق بود.'; return; }
    S.map = r.data;
    renderMap();
  }

  function renderMap() {
    var m = S.map, edit = canEdit();
    var st = $('#cs-map-status'); st.className = 'status';
    if (m.storedInvalid) { st.className = 'status is-err'; st.textContent = m.notice || 'نگاشت ذخیره‌شده نامعتبر بود؛ پیش‌فرض‌ها نمایش داده می‌شوند'; }
    else st.textContent = m.isDefault ? 'نگاشت پیش‌فرض (هنوز ذخیره نشده است).' : 'آخرین ذخیره: ' + (m.updatedBy || '') + (m.updatedAt ? ' — ' + when(m.updatedAt) : '');
    $('#cs-map').innerHTML = m.methods.map(function (row, i) {
      var boxes = m.channels.map(function (c) {
        var on = row.channels.indexOf(c.id) >= 0;
        return edit
          ? '<label class="chk" style="display:inline-flex;margin-left:10px"><input type="checkbox" data-mi="' + i + '" data-ch="' + c.id + '"' + (on ? ' checked' : '') + '> ' + esc(c.title) + '</label>'
          : (on ? '<span class="cs-ch">' + esc(c.title) + '</span> ' : '');
      }).join('');
      var none = row.channels.length ? '' : '<small class="muted">بدون کانال</small>';
      return '<tr><td>' + esc(row.title) + (row.seen ? '' : ' <small class="muted">(هنوز در داده دیده نشده)</small>') + (!row.configured ? ' <small class="muted">(تازه)</small>' : '') +
        '</td><td>' + boxes + (edit ? '' : none) + '</td><td>' + (row.lastSeen ? esc(J.isoToJ(row.lastSeen)) : '—') + '</td></tr>';
    }).join('');
    document.querySelector('#v-chsales [data-csw]').hidden = !edit;
  }

  async function saveMap() {
    if (!canEdit() || !S.map) return;
    var methods = S.map.methods.map(function (row, i) {
      var ch = [].map.call(document.querySelectorAll('#cs-map input[data-mi="' + i + '"]:checked'), function (x) { return +x.dataset.ch; });
      return { title: row.title, channels: ch, keep: row.configured || ch.length > 0 };
    }).filter(function (x) { return x.keep; }).map(function (x) { return { title: x.title, channels: x.channels }; });
    var btn = $('#cs-map-save'); btn.disabled = true;
    var r = await App.put(API + '/map', { methods: methods });
    btn.disabled = false;
    if (!r.ok) { toast((r.data && r.data.message) || 'ذخیره‌ی نگاشت ناموفق بود.', 1); return; }
    S.map = r.data; renderMap();
    toast('نگاشت کانال‌ها ذخیره شد.');
    if (S.data) load();
  }

  function init() {
    S.inited = true;
    var mr = J.jRange('month');
    J.setJ($('#cs-from'), mr[0]); J.setJ($('#cs-to'), S.today);
    $('#cs-go').addEventListener('click', load);
    $('#cs-branch').addEventListener('change', load);
    $('#cs-map-save').addEventListener('click', saveMap);
    var mt = $('#cs-methods');
    function pick(e) {
      var tr = e.target.closest('tr[data-i]'); if (!tr || !S.data) return;
      var m = S.data.methods[+tr.dataset.i];
      showItems(S.sel === m.title ? null : m);
    }
    mt.addEventListener('click', pick);
    mt.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(e); } });
  }

  w.ChannelSalesView = {
    open: function (o) {
      S.role = o.role; S.currency = o.currency || 'ریال'; S.today = o.today || J.todayTehran();
      if (!S.inited) init();
      load();
      loadMap();
    }
  };
})(window);
