(function (w) {
  'use strict';
  var $ = App.$, esc = App.esc, fa = App.fa, fa2 = App.fa2;
  var api = '/api/purchase-cost-variance';
  var monthNames = ['فروردین', 'اردیبهشت', 'خرداد', 'تیر', 'مرداد', 'شهریور', 'مهر', 'آبان', 'آذر', 'دی', 'بهمن', 'اسفند'];
  var state = { ready: false, busy: false, currency: 'ریال', matches: [], selected: new Map(), max: 20,
    request: 0, searchRequest: 0 };

  function monthName(period) { return monthNames[period.month - 1] + ' ' + fa(period.year).replace(/٬/g, ''); }
  function money(n) {
    return n == null ? '—' : fa2(state.currency === 'تومان' ? n / 10 : n) + ' ' + esc(state.currency);
  }
  function delta(n) { return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n)); }
  function date(iso) {
    if (!iso) return '—';
    var time = iso.length > 10 ? ' · ' + J.faD(iso.slice(11, 16)) : '';
    return esc(J.isoToJ(iso.slice(0, 10)) + time);
  }
  function kilograms(q) { return q == null ? '—' : fa2(q) + ' کیلوگرم'; }
  function signedKilograms(q) { return (q > 0 ? '+' : q < 0 ? '−' : '') + kilograms(Math.abs(q)); }
  function problem(r, fallback) { return r.data?.message || fallback; }
  function status(message) { $('#pcv-status').textContent = message; }
  function invalidate() {
    state.request++;
    state.result = null;
    $('#pcv-result').hidden = true;
    status('');
  }
  function monthOptions(today) {
    var ymd = J.jParts(today), year = ymd[0], month = ymd[1];
    var options = [];
    for (var i = 0; i < 24; i++) {
      if (--month < 1) { month = 12; year--; }
      options.push('<option value="' + year + '-' + month + '">' + monthName({year: year, month: month}) + '</option>');
    }
    $('#pcv-month').innerHTML = options.join('');
  }
  function controls() {
    $('#pcv-run').disabled = state.busy || state.selected.size === 0;
    $('#pcv-picker-label').textContent = state.selected.size ? 'انتخاب کالا (' + fa(state.selected.size) + ')' : 'انتخاب کالا';
    $('#pcv-items').querySelectorAll('input').forEach(function (cb) {
      cb.checked = state.selected.has(Number(cb.value));
      cb.disabled = !cb.checked && state.selected.size >= state.max;
    });
    $('#pcv-selected').innerHTML = Array.from(state.selected.values()).map(function (item) {
      return '<button type="button" class="btn ghost sm" data-pcv-remove="' + item.pfaId +
        '" aria-label="حذف ' + esc(item.title) + '">' + esc(item.title) + ' ×</button>';
    }).join('');
  }
  async function search(reveal) {
    var q = $('#pcv-search').value.trim(), seq = ++state.searchRequest;
    var message = $('#pcv-search-status');
    $('#pcv-items').innerHTML = '';
    state.matches = [];
    if (!q) { message.textContent = 'نام یا کد کالا را وارد کنید.'; return; }
    message.textContent = 'در حال دریافت کالاها…';
    var r = await App.get(api + '/items?q=' + encodeURIComponent(q));
    if (seq !== state.searchRequest) return;
    if (!r.ok || !r.data) { message.textContent = problem(r, 'دریافت فهرست کالا ناموفق بود.'); return; }
    state.max = r.data.maxSelection || state.max;
    state.matches = r.data.items || [];
    message.textContent = r.data.truncated ? (state.matches.length ? 'بخشی از نتایج در دسترس است.' :
      'فهرست ERP کامل خوانده نشد و در بخش خوانده‌شده کالایی پیدا نشد.') : state.matches.length ? '' : 'کالایی پیدا نشد.';
    $('#pcv-items').innerHTML = state.matches.map(function (item) {
      return '<li><label><input type="checkbox" value="' + item.pfaId + '"><span>' + esc(item.title) +
        '</span><small class="muted"><bdi>' + esc(item.code) + '</bdi></small></label></li>';
    }).join('');
    if (reveal && state.matches.length) $('#pcv-picker').open = true;
    controls();
  }
  function metrics(period, knownKg) {
    var qty = period.convertedLines > 0 || period.validLines === 0 ? kilograms(knownKg) : '—';
    return '<article class="card"><span class="muted">' + monthName(period) + '</span><strong>' +
      money(period.netAmount) + '</strong><small class="muted">' + qty +
      (period.unconvertedLines > 0 ? ' · فقط سطرهای قابل تبدیل' : '') + '</small></article>';
  }
  function effectParts(e) {
    return [
      ['اثر تغییر نرخ', e.rate], ['اثر مقدار سبد مشترک', e.quantity], ['اثر ترکیب خرید', e.mix],
      ['گروه‌های جدید', e.newGroups], ['گروه‌های حذف‌شده', e.removedGroups], ['گروه‌های غیرقابل مقایسه', e.incomparable]
    ];
  }
  function effects(parts, start) {
    var levels = [start];
    parts.forEach(function (p) { levels.push(levels[levels.length - 1] + p[1]); });
    var min = Math.min.apply(null, levels), span = Math.max.apply(null, levels) - min || 1;
    return '<table class="pcv-effects" aria-label="پل مبلغ از ماه قبل تا ماه گزارش"><thead><tr><th scope="col">عامل</th>' +
      '<th scope="col">اثر تجمعی</th><th scope="col">سهم در اختلاف</th></tr></thead><tbody>' + parts.map(function (p, i) {
      var left = (Math.min(levels[i], levels[i + 1]) - min) / span * 100;
      var width = Math.abs(p[1]) / span * 100;
      return '<tr><th scope="row">' + p[0] + '</th><td><span class="pcv-meter" aria-hidden="true"><i class="' +
        (p[1] < 0 ? 'pcv-negative' : '') + '" style="left:' + left + '%;width:' + width + '%"></i></span></td>' +
        '<td class="pcv-effect-amount"><bdi>' + delta(p[1]) + '</bdi></td></tr>';
    }).join('') + '</tbody></table>';
  }
  function documentNumber(d) { return d.number || '#' + d.invoiceId; }
  function rate(d) { return d.rate == null ? '—' : money(d.rate) + ' / کیلو'; }
  function supplier(d) { return esc(d.supplierName || (d.supplierId > 0 ? '#' + d.supplierId : 'نامشخص')); }
  function pricePair(d, label) {
    return '<div><small class="muted">' + label + '</small><strong>' + rate(d) + '</strong>' +
      '<span>فاکتور <bdi>' + esc(documentNumber(d)) + '</bdi></span><br><small class="muted">تاریخ سند ' +
      date(d.date) + '<br>ثبت ' + date(d.createdAt) + '<br>تأیید ' + date(d.firstApprovedAt) + '</small></div>';
  }
  function firstIncrease(rows, items) {
    if (!rows.length) return '<p class="muted">فاکتور گران‌تر با مبنای مقایسهٔ معتبر در این ماه پیدا نشد.</p>';
    var x = rows[0];
    return '<strong class="pcv-doc-title">' + esc(items.get(x.pfaId) || '#' + x.pfaId) + ' · ' + supplier(x.first) + '</strong>' +
      '<div class="pcv-pair">' + pricePair(x.baseline, 'آخرین فاکتور قابل‌مقایسهٔ ماه قبل') +
      pricePair(x.first, 'اولین افزایش') + '</div>' + increaseList(rows, items);
  }
  function increaseList(rows, items) {
    if (rows.length <= 1) return '';
    return '<details class="pcv-details pcv-increases"><summary>اولین افزایش به تفکیک کالا و تأمین‌کننده (' +
      fa(rows.length) + ')</summary><div class="tbl-wrap"><table><thead><tr><th>کالا و تأمین‌کننده</th>' +
      '<th>فاکتور مبنا</th><th>فاکتور افزایش</th></tr></thead><tbody>' + rows.map(function (x) {
        return '<tr><td>' + esc(items.get(x.pfaId) || '#' + x.pfaId) + '<br><small class="muted">' + supplier(x.first) +
          '</small></td><td>' + esc(documentNumber(x.baseline)) + '<br>' + rate(x.baseline) +
          '</td><td>' + esc(documentNumber(x.first)) + '<br>' + rate(x.first) + '<br><small class="muted">' +
          date(x.first.date) + '</small></td></tr>';
      }).join('') + '</tbody></table></div></details>';
  }
  function documentList(list, items) {
    if (!list.length) return '';
    return '<details class="card pcv-details"><summary>اسناد خرید (' + fa(list.length) + ')</summary>' +
      '<div class="tbl-wrap"><table><thead><tr><th>کالا و تأمین‌کننده</th><th>دوره</th><th>فاکتور</th><th>تاریخ سند</th><th>تاریخ ثبت</th>' +
      '<th>اولین تأیید</th><th>مقدار</th><th>نرخ خالص</th><th>مبلغ خالص</th></tr></thead><tbody>' +
      list.map(function (d) {
        var tag = d.isFirstIncrease ? 'اولین افزایش' : d.isBaseline ? 'مبنای مقایسه' : '';
        return '<tr><td>' + esc(items.get(d.pfaId) || '#' + d.pfaId) + '<br><small class="muted">' + supplier(d) +
          '</small></td><td>' + (d.isPrevious ? 'ماه قبل' : 'ماه گزارش') + '</td><td><bdi>' + esc(documentNumber(d)) + '</bdi>' + (tag ? '<br><small>' + tag : '') +
          (tag ? '</small>' : '') + '</td><td>' + date(d.date) + '</td><td>' + date(d.createdAt) +
          '</td><td>' + date(d.firstApprovedAt) + '</td><td>' + kilograms(d.kilograms) +
          '</td><td>' + rate(d) + '</td><td>' + money(d.netAmount) + '</td></tr>';
      }).join('') + '</tbody></table></div></details>';
  }
  function coverage(period) {
    var issues = [
      ['فاکتور بدون جزئیات', period.unreadInvoices], ['سند بدون تاریخ', period.undatedInvoices],
      ['تاریخ نامعتبر', period.invalidDates], ['فهرست کوتاه‌شده', period.truncatedLists],
      ['فاکتور خارج از پوشش', period.omittedInvoices], ['سطر نامعتبر', period.invalidLines],
      ['رکورد نامعتبر کاتالوگ', period.invalidCatalogRecords],
      ['سطر بدون تبدیل به کیلوگرم', period.unconvertedLines], ['سطر با تأمین‌کنندهٔ نامشخص', period.unknownSupplierLines]
    ].filter(function (x) { return typeof x[1] === 'number' && x[1] > 0; });
    return issues.length ? '<li>' + monthName(period) + ' · ' + issues.map(function (x) {
      return fa(x[1]) + ' ' + x[0];
    }).join('، ') + '</li>' : '';
  }
  function render(r) {
    var items = new Map((r.items || []).map(function (item) { return [item.pfaId, item.title]; }));
    var increases = r.firstIncreases || [];
    var issues = coverage(r.previous) + coverage(r.current);
    var change = r.effects.change;
    var parts = effectParts(r.effects);
    var completeWeight = !r.incomplete && !r.previous.unconvertedLines && !r.current.unconvertedLines;
    var largest = parts.reduce(function (winner, part) {
      return Math.sign(part[1]) === Math.sign(change) && Math.abs(part[1]) > (winner ? Math.abs(winner[1]) : 0) ? part : winner;
    }, null);
    $('#pcv-result').innerHTML = '<div class="pcv-result">' +
      (r.incomplete ? '<div class="card" role="status"><strong>مقایسه با دادهٔ ناقص</strong><p>مبالغ بر اساس اسناد قابل خواندن محاسبه شده‌اند.</p>' +
        (issues ? '<ul>' + issues + '</ul>' : '') + '</div>' : (issues ? '<div class="card"><ul>' + issues + '</ul></div>' : '')) +
      (r.kilogramUnitFound === false ? '<div class="card">واحد کیلوگرم در ERP شناسایی نشد. پوشش وزنی گزارش کامل نیست.</div>' : '') +
      '<div class="pcv-summary"><article class="card"><span class="muted">اختلاف خرید خالص</span><strong><bdi>' + delta(change) +
      '</bdi></strong><small class="muted">' + (r.incomplete ? 'اختلاف اسناد در دسترس' :
        largest ? 'بیشترین سهم · ' + largest[0] : 'نسبت به ماه قبل') + '</small>' +
      (completeWeight ? '<br><small class="muted">تغییر وزن خرید · <bdi>' +
        signedKilograms(r.current.kilograms - r.previous.kilograms) + '</bdi></small>' : '') + '</article>' +
      metrics(r.current, r.current.kilograms) + metrics(r.previous, r.previous.kilograms) + '</div>' +
      '<div class="pcv-panels"><article class="card"><h2>سهم عوامل در اختلاف مبلغ</h2>' + effects(parts, r.previous.netAmount) +
      '<small class="muted">مبالغ نمایشی تا سه رقم اعشار گرد شده‌اند.</small></article>' +
      '<article class="card"><h2>اولین فاکتور گران‌ترِ قابل‌مقایسه</h2>' + firstIncrease(increases, items) +
      (increases.length ? '<small class="muted">ترتیب بر اساس تاریخ سند، زمان ثبتِ موجود و شناسهٔ ERP است.</small>' : '') + '</article></div>' +
      documentList(r.documents || [], items) + '</div>';
    $('#pcv-result').hidden = false;
  }
  async function report() {
    if (state.busy || !state.selected.size) return;
    var month = $('#pcv-month').value.split('-'), seq = ++state.request;
    var query = new URLSearchParams({ year: month[0], month: month[1] });
    state.selected.forEach(function (_, id) { query.append('pfaIds', String(id)); });
    state.busy = true;
    state.result = null;
    controls();
    $('#pcv-result').hidden = true;
    status('در حال خواندن فاکتورهای تأییدشده ERP…');
    var r = await App.get(api + '/report?' + query);
    state.busy = false;
    controls();
    if (seq !== state.request) return;
    if (!r.ok || !r.data) { status(problem(r, 'دریافت گزارش ناموفق بود.')); return; }
    status(r.data.documents?.length ? '' : 'برای کالاهای انتخاب‌شده سند خرید قابل‌نمایش پیدا نشد.');
    state.result = r.data;
    render(state.result);
  }
  w.PurchaseVarianceView = {
    open: function (options) {
      state.currency = options.currency;
      if (state.ready) {
        if (state.result) render(state.result);
        return;
      }
      state.ready = true;
      monthOptions(options.today);
      var picker = $('#pcv-picker');
      $('#pcv-search-form').addEventListener('submit', function (e) { e.preventDefault(); search(true); });
      document.addEventListener('click', function (e) {
        if (picker.open && !picker.contains(e.target)) picker.open = false;
      });
      picker.addEventListener('keydown', function (e) {
        if (e.key === 'Escape' && picker.open) {
          picker.open = false;
          $('#pcv-picker-trigger').focus();
        }
      });
      $('#pcv-run-form').addEventListener('submit', function (e) { e.preventDefault(); report(); });
      $('#pcv-month').addEventListener('change', invalidate);
      $('#pcv-items').addEventListener('change', function (e) {
        var cb = e.target, id = Number(cb.value);
        if (!cb.checked) state.selected.delete(id);
        else if (state.selected.size < state.max) {
          var item = state.matches.find(function (x) { return x.pfaId === id; });
          if (item) state.selected.set(id, item);
        }
        invalidate();
        controls();
      });
      $('#pcv-selected').addEventListener('click', function (e) {
        var button = e.target.closest('[data-pcv-remove]');
        if (button) { state.selected.delete(Number(button.dataset.pcvRemove)); invalidate(); controls(); }
      });
      search();
    }
  };
})(window);
