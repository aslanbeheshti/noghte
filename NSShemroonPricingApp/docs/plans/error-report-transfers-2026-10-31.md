# گزارش خطا — «حواله انتقال و صدور فاکتور» روی سرور اصلی

**سرور:** https://nsshemroon-pricingapp.snappkitchen.ir
**تاریخ بررسی:** ۱۴۰۵/۰۸/۰۹ (2026-10-31)، با حساب ادمین و فقط با درخواست‌های خواندنی (GET)
**نسخه‌ی نصب‌شده:** برنامه‌ی بسته‌ی **NSShemroon-unified-handoff-2026-10-25**. دستیار هوشمند که در همین بسته اضافه شده روی سرور کار می‌کند.

## خلاصه
در «حواله انتقال و صدور فاکتور»، حواله‌های **کالا** بارگذاری نمی‌شوند. صفحه‌ی «قیمت دستی» هم بارگذاری نمی‌شود. هر دو درخواست با **HTTP 500** و **بدنه‌ی خالی** برمی‌گردند. چون برنامه در حالت Production است، متن کامل خطا فقط در لاگ سرور ثبت می‌شود.

**علت محتمل:** فایل‌های برنامه‌ی بسته‌ی ۱۰-۲۵ نصب شده‌اند، اما **`db/schema.sql` همان بسته روی دیتابیس اجرا نشده است**. برای همین جدول `dbo.ManualItemPrices` و ستون‌های جدید `InvoiceLines` در دیتابیس نیستند.

## درخواست‌ها و پاسخ‌ها

| # | درخواست (GET) | وضعیت | زمان پاسخ | بدنه‌ی پاسخ |
|---|---|---|---|---|
| ۱ | `/api/transfers?from=2026-10-25&to=2026-10-31&method=avg&kind=goods` | **500 Internal Server Error** | ~۶۵۰ میلی‌ثانیه | خالی |
| ۲ | `/api/transfers?from=2026-10-25&to=2026-10-31&method=last&kind=goods` | **500 Internal Server Error** | ~۶۰۰ میلی‌ثانیه | خالی |
| ۳ | `/api/transfers?from=2026-10-25&to=2026-10-25&method=avg&kind=goods` | **500 Internal Server Error** | ~۵۱۰ میلی‌ثانیه | خالی |
| ۴ | `/api/manual-prices` | **500 Internal Server Error** | ~۵۰ میلی‌ثانیه | خالی |
| ۵ | `/api/transfers?from=2026-10-01&to=2026-10-31&method=avg&kind=staff_meal` | 200 OK | ~۱۳۰ میلی‌ثانیه | داده‌ی عادی |
| ۶ | `/api/invoices?from=2026-10-25&to=2026-10-31` | 200 OK | — | داده‌ی عادی |
| ۷ | `/api/dashboard` | 200 OK | — | داده‌ی عادی |
| ۸ | `/api/settings` | 200 OK | — | اتصال ERP تنظیم شده؛ انبار مبنا ۱۰۴۴ «انبار مرکزی» |
| ۹ | `/api/assistant/status` | 200 OK | — | (قابلیت بسته‌ی ۱۰-۲۵) |

**نکته‌ها:**
- **خطای ۴ به ERP ربطی ندارد.** `/api/manual-prices` هیچ تماسی با ERP ندارد و فقط جدول `dbo.ManualItemPrices` را می‌خواند، و در ۵۰ میلی‌ثانیه ۵۰۰ می‌دهد.
- **خطاهای ۱ تا ۳ هم بعد از خواندن ERP رخ می‌دهند.** در کد بسته‌ی ۱۰-۲۵ (`Application/Invoices/TransferInvoiceService.cs`، خط ۸۷۲)، سرویس بعد از خواندن حواله‌ها از ERP این را صدا می‌زند: `ManualPriceService.ActiveRowsAsync(_db, …)`. این متد مستقیم جدول `ManualItemPrices` را می‌خواند (`ManualPriceService.cs`، خط ۱۳۸). نبودن جدول، خطای SQL و در نتیجه ۵۰۰ می‌دهد.
- **حواله‌های غذای پرسنلی (ردیف ۵) سالم‌اند،** احتمالاً چون در آن بازه کالایی برای خواندن قیمت دستی نداشتند.

## خطای مورد انتظار در لاگ سرور
در لاگ اپ (stdout در IIS، یا Event Viewer ← Application) باید خطایی شبیه این دیده شود:

```
Microsoft.Data.SqlClient.SqlException: Invalid object name 'ManualItemPrices'.
```

یا برای ستون‌های جدید:

```
Invalid column name 'PriceSource'. / Invalid column name 'ManualPriceId'.
```

## بررسی روی دیتابیس (فقط خواندنی)

```sql
SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261024093111_ManualItemPrices';
SELECT OBJECT_ID(N'dbo.ManualItemPrices') AS ManualItemPricesTable;
SELECT COL_LENGTH(N'dbo.InvoiceLines', N'PriceSource') AS PriceSourceCol, COL_LENGTH(N'dbo.InvoiceLines', N'ManualPriceId') AS ManualPriceIdCol;
```

اگر نتیجه‌ی اول خالی و بقیه NULL باشند، علت تأیید می‌شود.

## راه حل
طبق بند ۱۲ `DEPLOY.md` بسته‌ی ۲۰۲۶-۱۰-۲۵، «ارتقای نصب موجود از بسته‌ی ۲۰۲۶-۱۰-۲۲»:
1. از دیتابیس پشتیبان بگیرید.
2. `db/schema.sql` **همین بسته** را روی دیتابیس اجرا کنید:

   ```
   sqlcmd -S <server> -d <db> -I -f 65001 -i db/schema.sql
   ```

   - اسکریپت را می‌شود چند بار اجرا کرد: migrationهای قبلی رد می‌شوند و فقط `20261024093111_ManualItemPrices` اعمال می‌شود.
   - این migration فقط جدول `dbo.ManualItemPrices` و دو ستون nullable `PriceSource` و `ManualPriceId` را در `dbo.InvoiceLines` اضافه می‌کند. هیچ تغییر نام یا حذفی ندارد.
3. App Pool را Recycle کنید.

بعد از اجرا، «حواله انتقال و صدور فاکتور» و «قیمت دستی» باید بدون خطا بارگذاری شوند.
