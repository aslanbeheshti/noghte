/* نشست از /shared/js/session.js (کلیدهای مشترک دو ماژول؛ فقط توکن و نام/نقش برای نمایش — هیچ داده‌ی کسب‌وکاری)،
   همه‌ی درخواست‌ها با Bearer و برگشت به صفحه‌ی ورود مشترک (/) روی 401. توکن باید مال ماژول قیمت‌گذاری باشد. */
(function (w) {
  'use strict';
  var S = w.Session;

  function getToken() { return S.token() || null; }
  function getRole() { return S.get('role'); }
  function saveSession(s) { S.save(s); }
  function clearSession() { S.clear(); }
  function toLogin() { S.toLogin(); }
  function requireLogin() { return S.requireModule('pricing'); }

  function headers(json) {
    var h = { 'Authorization': 'Bearer ' + getToken() };
    if (json) h['Content-Type'] = 'application/json';
    return h;
  }

  /** درخواست JSON. خروجی: {ok, status, data}. روی 401 به صفحه‌ی ورود می‌رود. */
  async function api(method, path, body) {
    var res;
    try {
      res = await fetch(path, { method: method, headers: headers(body !== undefined), body: body !== undefined ? JSON.stringify(body) : undefined });
    } catch (e) {
      return { ok: false, status: 0, data: { message: 'ارتباط با سرور برقرار نشد.' } };
    }
    if (res.status === 401) { toLogin(); return { ok: false, status: 401, data: null }; }
    var data = null;
    try { data = await res.json(); } catch (e) { }
    return { ok: res.ok, status: res.status, data: data };
  }

  /** ارسال multipart (FormData) — Content-Type را مرورگر با boundary می‌گذارد. خروجی مثل api. */
  async function upload(path, formData) {
    var res;
    try {
      res = await fetch(path, { method: 'POST', headers: headers(false), body: formData });
    } catch (e) {
      return { ok: false, status: 0, data: { message: 'ارتباط با سرور برقرار نشد.' } };
    }
    if (res.status === 401) { toLogin(); return { ok: false, status: 401, data: null }; }
    var data = null;
    try { data = await res.json(); } catch (e) { }
    return { ok: res.ok, status: res.status, data: data };
  }

  /** دانلود فایل (اکسل) با هدر Authorization. */
  async function download(path, fallbackName) {
    var res;
    try { res = await fetch(path, { headers: headers(false) }); }
    catch (e) { toast('ارتباط با سرور برقرار نشد.', 1); return; }
    if (res.status === 401) { toLogin(); return; }
    if (!res.ok) {
      var msg = 'دریافت فایل ناموفق بود.';
      try { var j = await res.json(); if (j && j.message) msg = j.message; } catch (e) { }
      toast(msg, 1); return;
    }
    var name = fallbackName;
    var cd = res.headers.get('Content-Disposition') || '';
    var m = /filename\*=UTF-8''([^;]+)/i.exec(cd) || /filename="?([^";]+)"?/i.exec(cd);
    if (m) { try { name = decodeURIComponent(m[1]); } catch (e) { name = m[1]; } }
    var blob = await res.blob();
    var url = URL.createObjectURL(blob);
    var a = document.createElement('a');
    a.href = url; a.download = name || 'export.xlsx';
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 2000);
  }

  function $(s) { return document.querySelector(s); }
  function $$(s) { return Array.prototype.slice.call(document.querySelectorAll(s)); }
  function fa(n) { return (n == null || isNaN(n)) ? '—' : Math.round(n).toLocaleString('fa-IR'); }
  function fa2(n) { return (n == null || isNaN(n)) ? '—' : Number(n).toLocaleString('fa-IR', { maximumFractionDigits: 2 }); }
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function toast(msg, err) {
    if (w.UI && w.UI.toast) return w.UI.toast(msg, err); // اعلان درون‌برنامه‌ای (/shared/js/ui.js)
    // بدون /shared/js/ui.js: خطا نباید گم شود → alert؛ پیام موفقیت فقط در کنسول
    if (err) alert(msg); else if (w.console) console.log(msg);
  }

  w.App = {
    getToken: getToken, getRole: getRole, saveSession: saveSession, clearSession: clearSession,
    toLogin: toLogin, requireLogin: requireLogin,
    api: api,
    get: function (p) { return api('GET', p); },
    post: function (p, b) { return api('POST', p, b === undefined ? {} : b); },
    put: function (p, b) { return api('PUT', p, b === undefined ? {} : b); },
    del: function (p) { return api('DELETE', p); },
    upload: upload,
    download: download,
    $: $, $$: $$, fa: fa, fa2: fa2, esc: esc, toast: toast
  };
})(window);
