/* «دستیار هوشمند» پنل مرکزی: گربه‌ی رباتی پایین-راست و پنل گفتگو (فقط پنل مرکزی؛ ماژول شعبه این فایل را ندارد).
   سرور: GET /api/assistant/status و POST /api/assistant/chat. کلید API هرگز به مرورگر نمی‌آید.
   متن مدل همیشه به شکل متن (textContent) نمایش داده می‌شود، هرگز innerHTML. تاریخچه فقط در sessionStorage همین زبانه. */
(function (w, d) {
  'use strict';
  if (!w.App) return;

  // کلید تاریخچه به کاربر بسته است: بعد از خروج/ورود کاربر دیگر در همین زبانه، گفتگوی قبلی دیده یا فرستاده نمی‌شود
  var STORE = 'ns-assistant-history:' + ((w.Session && w.Session.get && w.Session.get('username')) || '');
  var MAX_LEN = 1000, MAX_TURNS = 20, MAX_KEEP = 40;
  // gen با «پاک کردن گفتگو» زیاد می‌شود تا پاسخ دیررسِ درخواست قبلی در تاریخچه‌ی پاک‌شده ننشیند
  var state = { open: false, busy: false, status: null, history: load(), gen: 0 };

  function load() {
    try { var h = JSON.parse(w.sessionStorage.getItem(STORE) || '[]'); return Array.isArray(h) ? h.filter(valid).slice(-MAX_KEEP) : []; }
    catch (e) { return []; }
  }
  function valid(t) { return t && (t.role === 'user' || t.role === 'model' || t.role === 'error') && typeof t.text === 'string'; }
  function save() {
    try { w.sessionStorage.setItem(STORE, JSON.stringify(state.history.slice(-MAX_KEEP))); } catch (e) { }
  }

  /* ---------- ماسکوت: گربه‌ی رباتی (SVG خودمان) ---------- */
  function mascot(cls) {
    return '<svg class="as-cat ' + (cls || '') + '" viewBox="0 0 64 64" aria-hidden="true" focusable="false">' +
      '<rect class="as-head" x="8" y="16" width="48" height="40" rx="17"/>' +
      '<rect class="as-visor" x="14" y="26" width="36" height="17" rx="8.5"/>' +
      '<g class="as-eyes"><ellipse class="as-eye" cx="25" cy="34.5" rx="3.6" ry="4.2"/><ellipse class="as-eye" cx="39" cy="34.5" rx="3.6" ry="4.2"/></g>' +
      '<path class="as-mouth" d="M28.5 48 Q32 51 35.5 48"/>' +
      '<path class="as-whisk" d="M4 40 H11 M4 45 L11 43.5 M60 40 H53 M60 45 L53 43.5"/>' +
      '</svg>';
  }

  /* ---------- DOM ---------- */
  var fab = d.createElement('button');
  fab.type = 'button';
  fab.className = 'as-fab';
  fab.id = 'as-fab';
  fab.setAttribute('aria-label', 'دستیار هوشمند');
  fab.setAttribute('aria-expanded', 'false');
  fab.setAttribute('aria-controls', 'as-panel');
  fab.title = 'دستیار هوشمند';
  fab.innerHTML = mascot('as-float');

  var panel = d.createElement('section');
  panel.className = 'as-panel';
  panel.id = 'as-panel';
  panel.hidden = true;
  panel.setAttribute('role', 'dialog');
  panel.setAttribute('aria-modal', 'false');
  panel.setAttribute('aria-labelledby', 'as-title');
  panel.innerHTML =
    '<header class="as-head-bar">' + mascot('as-mini') +
    '<div class="as-ttl"><h2 id="as-title">دستیار هوشمند</h2><span>راهنما و پاسخ از داده‌های پنل مرکزی</span></div>' +
    '<button type="button" class="as-ic" id="as-clear-chat" title="پاک کردن گفتگو" aria-label="پاک کردن گفتگو"><i class="ti ti-trash" aria-hidden="true"></i><span class="ifb">پاک</span></button>' +
    '<button type="button" class="as-ic" id="as-close" title="بستن" aria-label="بستن دستیار"><i class="ti ti-x" aria-hidden="true"></i><span class="ifb">×</span></button>' +
    '</header>' +
    '<div class="as-msgs" id="as-msgs" aria-live="polite" aria-relevant="additions" tabindex="0" aria-label="پیام‌های گفتگو"></div>' +
    '<div class="as-typing" id="as-typing" hidden><span></span><span></span><span></span><em class="sr-only">دستیار در حال نوشتن است</em></div>' +
    '<form class="as-form" id="as-form" autocomplete="off">' +
    '<label class="sr-only" for="as-input">پیام شما</label>' +
    '<textarea id="as-input" rows="2" maxlength="' + MAX_LEN + '" placeholder="سؤالتان را بنویسید… (Enter ارسال، Shift+Enter خط جدید)"></textarea>' +
    '<button type="submit" class="as-send" id="as-send" aria-label="ارسال"><i class="ti ti-send" aria-hidden="true"></i><span class="ifb">ارسال</span></button>' +
    '</form>' +
    '<p class="as-disc">پاسخ‌ها را هوش مصنوعی می‌سازد و ممکن است اشتباه باشند؛ اعداد مهم را در صفحه‌ی مربوط بررسی کنید. دستیار چیزی را تغییر نمی‌دهد.</p>';

  d.body.appendChild(panel);
  d.body.appendChild(fab);

  var msgs = d.getElementById('as-msgs'), input = d.getElementById('as-input'), typing = d.getElementById('as-typing'),
    form = d.getElementById('as-form'), sendBtn = d.getElementById('as-send');

  /* ---------- نمایش پیام (فقط متن) ---------- */
  function cleanModel(text) {
    // Markdown ساده‌ی مدل به متن ساده: ستاره‌های پررنگ حذف، بولت‌ها «•»
    return String(text).replace(/\*\*(.+?)\*\*/g, '$1').replace(/^\s*[*-]\s+/gm, '• ').replace(/^#+\s*/gm, '');
  }
  function bubble(role, text, extra) {
    var el = d.createElement('div');
    el.className = 'as-msg as-' + role;
    var body = d.createElement('div');
    body.className = 'as-txt';
    var lines = (role === 'model' ? cleanModel(text) : String(text)).split('\n');
    lines.forEach(function (line, i) {
      if (i) body.appendChild(d.createElement('br'));
      body.appendChild(d.createTextNode(line));
    });
    el.appendChild(body);
    if (extra) {
      var x = d.createElement('div');
      x.className = 'as-extra';
      x.textContent = extra;
      el.appendChild(x);
    }
    msgs.appendChild(el);
    msgs.scrollTop = msgs.scrollHeight;
    return el;
  }
  function welcome() {
    var role = App.getRole();
    var tip = role === 'Viewer' ? 'مثلاً: «آخرین قیمت ذخیره‌شده‌ی برنج چقدر است؟»'
      : role === 'Warehouse' ? 'مثلاً: «حواله‌های مسدود این ماه کدامند؟»'
        : 'مثلاً: «جمع فاکتورهای مهر شعبه تجریش چقدر است؟»';
    bubble('model', 'سلام! من دستیار پنل مرکزی هستم. درباره‌ی نحوه‌ی کار با برنامه یا داده‌هایی که نقش شما می‌بیند بپرسید.\n' + tip);
  }
  function render() {
    msgs.textContent = '';
    if (!state.history.length) welcome();
    state.history.forEach(function (t) { bubble(t.role, t.text); });
    renderStatus();
  }
  function renderStatus() {
    var s = state.status, off = s && !s.configured;
    input.disabled = !!off || state.busy;
    sendBtn.disabled = !!off || state.busy;
    var old = d.getElementById('as-off');
    if (old) old.remove();
    if (off) {
      var el = bubble('error', s.message || 'دستیار هوشمند هنوز راه‌اندازی نشده است.', s.hint || '');
      el.id = 'as-off';
    }
  }

  /* ---------- وضعیت ---------- */
  async function refreshStatus() {
    var r = await App.get('/api/assistant/status');
    if (r.ok && r.data) state.status = r.data;
    else if (!state.status) state.status = { configured: true }; // خطای شبکه: اجازه‌ی تلاش؛ خطای واقعی هنگام ارسال نمایش داده می‌شود
    fab.classList.toggle('is-off', !!(state.status && !state.status.configured));
    if (state.open) renderStatus();
  }

  /* ---------- باز و بسته ---------- */
  function open() {
    if (state.open) return;
    state.open = true;
    panel.hidden = false;
    fab.setAttribute('aria-expanded', 'true');
    fab.classList.add('is-open');
    render();
    refreshStatus();
    setTimeout(function () { (input.disabled ? d.getElementById('as-close') : input).focus(); }, 30);
  }
  function close() {
    if (!state.open) return;
    state.open = false;
    panel.hidden = true;
    fab.setAttribute('aria-expanded', 'false');
    fab.classList.remove('is-open');
    fab.focus();
  }
  fab.addEventListener('click', function () { state.open ? close() : open(); });
  d.getElementById('as-close').addEventListener('click', close);
  d.getElementById('as-clear-chat').addEventListener('click', function () {
    state.gen++; // پاسخ درخواست در جریان نادیده گرفته می‌شود
    state.busy = false; typing.hidden = true;
    state.history = []; save(); render(); input.focus();
  });
  panel.addEventListener('keydown', function (e) {
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); }
  });

  /* ---------- ارسال ---------- */
  input.addEventListener('keydown', function (e) {
    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); }
  });
  form.addEventListener('submit', function (e) { e.preventDefault(); send(); });

  async function send() {
    if (state.busy) return;
    var text = input.value.trim();
    if (!text) return;
    if (text.length > MAX_LEN) { bubble('error', 'پیام حداکثر ' + MAX_LEN.toLocaleString('fa-IR') + ' نویسه می‌تواند باشد.'); return; }
    var history = state.history.filter(function (t) { return t.role === 'user' || t.role === 'model'; }).slice(-MAX_TURNS);
    if (!state.history.length) msgs.textContent = '';
    state.history.push({ role: 'user', text: text });
    save();
    bubble('user', text);
    input.value = '';
    state.busy = true; typing.hidden = false; renderStatus();
    var gen = state.gen;
    var r = await App.post('/api/assistant/chat', { message: text, history: history });
    if (gen !== state.gen) return; // گفتگو در این فاصله پاک شد: پاسخ دیررس کنار گذاشته می‌شود
    state.busy = false; typing.hidden = true;
    if (r.ok && r.data && r.data.configured === false) {
      state.history.pop(); // پیام کاربر بی‌پاسخ نماند در تاریخچه
      save();
      state.status = { configured: false, message: r.data.reply, hint: r.data.hint };
      fab.classList.add('is-off');
      renderStatus();
      return;
    }
    if (r.ok && r.data) {
      state.history.push({ role: 'model', text: r.data.reply || '' });
      save();
      bubble('model', r.data.reply || '');
    } else if (r.status !== 401) {
      var msg = (r.data && r.data.message) || 'دستیار پاسخ نداد؛ دوباره امتحان کنید.';
      state.history.push({ role: 'error', text: msg });
      save();
      bubble('error', msg);
      if (!input.value) input.value = text; // متن نوشته‌شده گم نشود؛ کاربر می‌تواند دوباره بفرستد
    }
    renderStatus();
    if (state.open && !input.disabled) input.focus();
  }

  refreshStatus();
  w.Assistant = { open: open, close: close, refresh: refreshStatus };
})(window, document);
