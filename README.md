# سمرون — تحلیل تغییر فودکست

مخزن کاری برای ساخت داشبورد «تحلیل تغییر فودکست» روی سامانهٔ `NSSemroonBranchApp`.

## ساختار

| مسیر | چیست |
|---|---|
| `NSSemroonBranchApp/src/` | اسکلت سورس .NET رسیده از آرشیو (فقط `Program.cs` و تنظیمات) |
| `NSSemroonBranchApp/docs/` | انبوردینگ معماری و طرح تحلیل واریانس |
| `NSSemroonBranchApp/preview/` | داشبورد نمونه (HTML مستقل) — همین روی Pages منتشر می‌شود |
| `.github/workflows/pages.yml` | انتشار خودکار `preview/` روی GitHub Pages |

## پیش‌نمایش زنده

بعد از فعال‌سازی Pages، آدرس سایت:
`https://<username>.github.io/<repo>/`

با هر push روی `main` که `preview/` را تغییر دهد، سایت خودکار به‌روز می‌شود.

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
