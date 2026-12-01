# شمرون — تحلیل تغییر فودکست

## سایت لایو

**https://aslanbeheshti.github.io/noghte/**

آدرس را با حروف کوچک بزن. GitHub Pages در مسیر، به بزرگی و کوچکی حروف حساس است؛
`/Noghte/` و `/Noqte/` و ریشهٔ دامنه هم به همین آدرس هدایت می‌شوند.

منبع انتشار: شاخهٔ `main`، پوشهٔ `docs/`. هر push سایت را به‌روز می‌کند.

صفحه‌ها:
- ورود: ریشهٔ سایت
- پنل مرکزی: `/noghte/pricing/index.html` (شامل کارت «تحلیل تغییر فودکست»)
- پنل شعبه: `/noghte/branch/dashboard.html` و ۱۴ صفحهٔ دیگر
- فهرست همهٔ صفحات: `/noghte/pages.html`

دادهٔ نمونه است؛ هیچ دادهٔ واقعی در کار نیست.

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

## سورس واقعی

`NSShemroonPricingApp/` — سورس کامل برنامه (ASP.NET Core + `wwwroot`) از بستهٔ تحویل ۱۴۰۵-۰۹-۰۸.
مستندات تحویل در `NSShemroonPricingApp/docs-handoff/`.

## کارت «تحلیل تغییر فودکست» (جدید)

زیر کارت «بهای تمام‌شده و فودکاست» در داشبورد پنل مرکزی:

| فایل | نقش |
|---|---|
| `Application/Hifo/FoodCostChangeService.cs` | تفکیک تغییر: حجم، نرخ مواد، ترکیب منو، ترکیب×نرخ، اثر متقابل |
| `Controllers/FoodCostChangeController.cs` | `GET /api/hifo/food-cost-change` |
| `wwwroot/pricing/js/fc-change.js` | فیلترها، کارت‌های KPI، نمودار پل، جدول غذاها |
| `wwwroot/pricing/js/app.js` | ثبت کارت با کلید `fcchange` |
| `wwwroot/pricing/index.html` | مارک‌آپ کارت |

پیش‌نمایش استاتیک (دادهٔ نمونه): `real-ui/pricing/index.html` → بخش داشبورد.

## رابط واقعی (real-ui)

نسخهٔ استاتیک رابط کاربری واقعی پروژه، برای دیدن بدون سرور:
`real-ui/` — همان `wwwroot` سورس، با دو تغییر:
- مسیرهای مطلق (`/shared/...`) به نسبی تبدیل شده تا روی هر میزبانی کار کند.
- فایل `demo-stub.js` نشست را شبیه‌سازی و پاسخ `/api/*` را خالی می‌کند؛ جدول‌ها خالی‌اند و هیچ دادهٔ واقعی در کار نیست.

ورود: `real-ui/index.html` · پنل مرکزی: `real-ui/pricing/index.html` · پنل شعبه: `real-ui/branch/dashboard.html`

## دیدن بدون اینترنت

اگر لینک‌های CDN در شبکه‌ات باز نمی‌شوند، این دو فایل را از پنل پروژه دانلود کن و دوبار کلیک:

| فایل | چیست |
|---|---|
| `shomron-dashboard.html` | کل پنل مرکزی با کارت تازه، همه‌چیز داخل یک فایل (~۱ مگابایت) |
| `foodcost-card-standalone.html` | فقط کارت «تحلیل تغییر فودکست» (~۱۶۵ کیلوبایت) |

هیچ سرور و اینترنتی لازم نیست؛ دادهٔ نمونه داخل خودشان است.
