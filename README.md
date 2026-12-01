# شمرون — تحلیل تغییر فودکست

مخزن کاری برای ساخت داشبورد «تحلیل تغییر فودکست» روی سامانهٔ `NSSemroonBranchApp`.

## ساختار

| مسیر | چیست |
|---|---|
| `NSSemroonBranchApp/src/` | اسکلت سورس .NET رسیده از آرشیو (فقط `Program.cs` و تنظیمات) |
| `NSSemroonBranchApp/docs/` | انبوردینگ معماری و طرح تحلیل واریانس |
| `NSSemroonBranchApp/preview/` | داشبورد نمونه (HTML مستقل) — همین روی Pages منتشر می‌شود |
| `.github/workflows/pages.yml` | انتشار خودکار `preview/` روی GitHub Pages |

## پیش‌نمایش زنده

آدرس فعلی (بدون نیاز به تنظیم، از CDN گیت‌هاب):
`https://raw.githack.com/aslanbeheshti/Noghte/main/NSSemroonBranchApp/preview/index.html`

با هر push روی `main` به‌روز می‌شود. اگر تغییر را فوری ندیدی، چند دقیقه صبر کن (کش CDN) یا `?v=2` به آخر لینک اضافه کن.

اگر GitHub Pages را فعال کنی (Settings → Pages → Source: GitHub Actions)، آدرس ثابت
`https://aslanbeheshti.github.io/Noghte/` هم اضافه می‌شود و workflow خودکار منتشر می‌کند.

## وضعیت سورس

آرشیو اولیه فقط اسکلت بود: پوشه‌های `Controllers`, `Application`, `Domain`,
`Infrastructure`, `Migrations`, `wwwroot` خالی بودند. جزئیات در
`NSSemroonBranchApp/docs/ONBOARDING.md`.

## اجرای محلی پیش‌نمایش

```bash
cd NSSemroonBranchApp/preview
python3 -m http.server 8080
```

بعد `http://localhost:8080` را باز کن.

## رابط واقعی (real-ui)

نسخهٔ استاتیک رابط کاربری واقعی پروژه، برای دیدن بدون سرور:
`real-ui/` — همان `wwwroot` سورس، با دو تغییر:
- مسیرهای مطلق (`/shared/...`) به نسبی تبدیل شده تا روی هر میزبانی کار کند.
- فایل `demo-stub.js` نشست را شبیه‌سازی و پاسخ `/api/*` را خالی می‌کند؛ جدول‌ها خالی‌اند و هیچ دادهٔ واقعی در کار نیست.

ورود: `real-ui/index.html` · پنل مرکزی: `real-ui/pricing/index.html` · پنل شعبه: `real-ui/branch/dashboard.html`
