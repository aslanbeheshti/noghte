# برنامه‌ها و گزارش‌های پروژه‌ی نگین سلامت شمرون

این پوشه **کپی** برنامه‌های ساخت (BMAD) و گزارش‌های پروژه است. منبع اصلی آن‌ها پوشه‌ی کاری
`FlylandBranchApp/_bmad-output` است. فایل‌ها هر چند وقت یک بار از آن‌جا به‌روز می‌شوند.

- `plan-ns-shemroon-*.md`: برنامه‌ی هر قابلیت. شامل هدف، تصمیم‌های کاربر، فایل‌های درگیر، تست‌ها و نتیجه‌ی بازبینی.
- `deferred-work.md`: کارهای عقب‌افتاده یا منتظر تصمیم. تخصیص یک غذا به چند برند و ویرایش سفارش غذای پرسنلی هم در این فهرست‌اند.
- `error-report-transfers-2026-10-31.md`: گزارش خطای حواله‌ها روی سرور اصلی.

قابلیت‌های جدید، به ترتیب زمان:

| تاریخ | قابلیت | برنامه |
|---|---|---|
| 2026-11-03 | محاسبه‌ی بازه‌ای قیمت مواد اولیه در HIFO | `plan-ns-shemroon-hifo-range-base-date.md` |
| 2026-11-04 | نمودار داشبورد «بهای تمام‌شده و فودکاست» | `plan-ns-shemroon-dashboard-cost-foodcost-chart.md` |
| 2026-11-04 | سفارش از انبار مرکزی در اپ شعبه | `plan-ns-shemroon-branch-order-from-central-list.md` |
| 2026-11-07 | سفارش غذای پرسنلی با تقویم هفتگی | `plan-ns-shemroon-branch-staff-meal-calendar.md` |
| 2026-11-07 | تکرار منوی هفته تا آخر سال | `plan-ns-shemroon-staff-meal-repeat-week.md` |
| 2026-11-07 | سفارش تکمیلی غذای پرسنلی | `plan-ns-shemroon-staff-meal-supplementary-orders.md` |
| 2026-11-09 | خلوت‌سازی رابط «پنل مرکزی» | `plan-ns-shemroon-pricing-ui-declutter.md` |
| 2026-11-09 | لات سایز کالاها (سفارش شعبه فقط مضرب لات) | `plan-ns-shemroon-branch-order-lot-size.md` |
| 2026-11-09 | داشبورد شعبه «فروش در برابر مواد ارسالی از مرکز» و «تأیید نهایی فاکتورها» | `plan-ns-shemroon-branch-dashboard-sales-vs-shipped.md` |
| 2026-11-10 | «مقدار سفارش شعبه» و «مقدار سفارش» گردشده به لات (حواله با مقدار گردشده) | `plan-ns-shemroon-branch-order-requested-vs-lot-qty.md` |
| 2026-11-10 | «ردلاین فودکاست» برندهای HIFO و نمودار «فودکاست ٪ برندها» | `plan-ns-shemroon-brand-foodcost-redline.md` |
| 2026-11-10 | «فاکتور تجمیعی» روزانه و هفتگی از فاکتورهای صادرشده | `plan-ns-shemroon-consolidated-invoices.md` |
| 2026-11-14 | تجمیع چندسطحی: یک فاکتور در یک تجمیعی فعال از هر نوع (روزانه، هفتگی، ماهانه) | `plan-ns-shemroon-consolidated-invoices-multi-level.md` |
| 2026-11-14 | «گزارش وضعیت ERP» فاز ۱ (کاشی‌ها و بخش‌های ۳ و ۸ تا ۱۳، ذخیره برای هر ماه/بازه) | `plan-ns-shemroon-erp-status-report-phase1.md` |
| 2026-11-14 | «گزارش وضعیت ERP» فاز ۲ (بخش‌های ۱، ۷ و ۱۴: پیوند اسناد و گپ، گپ فرایندها، نکات خودکار) | `plan-ns-shemroon-erp-status-report-phase2.md` |
| 2026-11-14 | «گزارش وضعیت ERP» فاز ۳ (بخش‌های ۲، ۴، ۵ و ۶: فلو تراکنش‌ها، ماتریس برنامه تا شعب، فلوهای هدف، ماژول فروش؛ قاعده‌ی انبار رسید فلو؛ تنظیم فلوها) | `plan-ns-shemroon-erp-status-report-phase3.md` |
| 2026-11-16 | «مرکز هزینه» اجباری برای حواله‌ی پرسنلی و ملزومات مصرفی (از ERP) | `plan-ns-shemroon-branch-issuance-cost-center.md` |
| 2026-11-16 | دسترسی دوحالته‌ی «ثبت اصلاحات رسید» برای هر شعبه (ادمین همیشه مجاز) | `plan-ns-shemroon-branch-receipt-corrections-permission.md` |
| 2026-11-16 | تگ «سفارش‌گذاری بار خشک» روی حواله‌ی انتقال (MRP، سفارش‌گذاری، نیازمندی خودکار) → «توضیحات» حواله در ERP | `plan-ns-shemroon-branch-dry-goods-tag.md` |
| 2026-11-17 | «فروش کالا به تفکیک کانال» (فاز A هزینه‌ی کانال): فروش کالای سپیدز به تفکیک روش فروش از «مرور فروش» و نگاشت روش فروش → کانال ERP | `plan-ns-shemroon-sepidz-channel-sales.md` |
| 2026-11-17 | «فودکاست به تفکیک کانال» (فاز B هزینه‌ی کانال): بهای غذا و بسته‌بندی هر کانال از BOM پکیج فروش، فودکاست ٪ با/بدون بسته‌بندی، مدل ۱ و ۲ | `plan-ns-shemroon-channel-food-cost.md` |
| 2026-11-21 | فیلتر «برند» و «منو» در «فودکاست به تفکیک کانال» (منوی روز فروش با تخصیص تاریخ‌دار) | `plan-ns-shemroon-channel-food-cost-brand-menu-filter.md` |
| 2026-11-21 | «محاسبات بهای تمام‌شده» (نام تازه‌ی «بهای تمام‌شده HIFO») و صفحه‌ی اول کارت بخش‌ها با نشانی `#hifo/<tab>` (فقط رابط کاربری) | `plan-ns-shemroon-cost-module-landing.md` |
| 2026-11-22 | «انحراف مصرف روزانه» شعبه (فاز ۱): فروش سپیدز شعبه-روز، شکستن لایه‌ی ۱ BOM فروش با کانال، یک حواله‌ی فروش purpose 9 تأییدشده در روز، انحراف = شمارش − محاسبه | `plan-ns-shemroon-branch-consumption-variance.md` |
| 2026-11-22 | «جمع‌بندی انحراف مصرف شعب» (فاز ۲ انحراف مصرف): صفحه‌ی ادمین کل، جمع snapshotهای ذخیره‌شده‌ی شعب تیک‌خورده برای یک روز یا بازه (حداکثر ۹۳ روز)، بدون ERP، اکسل ۳ برگه | `plan-ns-shemroon-branch-consumption-variance-phase2.md` |
| 2026-11-22 | «محاسبات فروش ← فروش واقعی»: دکمه‌ی «دریافت از سپیدز» (جایگزینی کامل روز با تأیید، فقط نگاشت تأییدشده)، اکسل به‌عنوان روش جایگزین؛ «محاسبه مصرف» روز را کامل از نو می‌سازد | `plan-ns-shemroon-branch-sales-actual-sepidz.md` |
| 2026-11-23 | «محاسبات فروش ← مصرف مواد (BOM)»: کانال فروش (سهم کانال‌های سپیدز ذخیره‌شده) روی لایه‌ی ۱ BOM کالای فروخته‌شده اعمال می‌شود؛ بدون داده‌ی کانال = همه‌ی ردیف‌ها؛ MRP بدون تغییر | `plan-ns-shemroon-branch-sales-consumption-channels.md` |
| 2026-11-23 | ماژول شعبه‌ی «محاسبات فروش و انحراف مصرف»: یک گزینه‌ی منو و صفحه‌ی مراحل (۱–۸ + ردیف ادمین) با پیوند به «محاسبات فروش» و «انحراف مصرف روزانه» (فقط رابط کاربری؛ آدرس‌های قبلی می‌مانند) | `plan-ns-shemroon-branch-sales-variance-hub.md` |
| 2026-11-23 | تنظیم «کالاهای حذف‌شده از BOM» (پیش‌فرض آب شرب 1012001): ردیف BOM در همه‌ی لایه‌ها در قیمت‌گذاری/HIFO/کاردکس قیمت، محاسبات فروش، MRP/نیازمندی و انحراف مصرف (حواله‌ی فروش) حذف می‌شود؛ BOM تماماً حذف‌شده = هزینه‌ی صفر کامل | `plan-ns-shemroon-bom-excluded-codes.md` |
| 2026-11-23 | جدول «فروش واقعی روز»: ستون‌های «کد ERP» و «کد سپیدز»، جست‌وجو (نام/کدها) و «خروجی اکسل» (`GET SalesActual/export`) | `plan-ns-shemroon-branch-sales-actual-table-tools.md` |
| 2026-11-23 | «انحراف مصرف روزانه» مرحله‌ی ۲: ستون‌های «موجودی ERP» (لحظه‌ی پیش‌نمایش) و «اختلاف» (کسری قرمز) + «خروجی اکسل» پیش‌نمایش حواله (`GET preview/excel`)؛ فقط GET، هش حواله بدون تغییر | `plan-ns-shemroon-branch-variance-issuance-stock.md` |
| 2026-11-23 | حواله‌ی فروش «انحراف مصرف روزانه»: ردیف‌های لایه‌ی ۱ با تگ «بسته‌بندی» تا آخرین لایه شکسته می‌شوند (کانال فقط لایه‌ی ۱، حذف BOM همه‌ی لایه‌ها، ضریب واحد هر BOM یک بار)؛ بقیه‌ی ردیف‌ها لایه‌ی ۱ | `plan-ns-shemroon-branch-variance-packaging-deep.md` |
| 2026-11-23 | «انحراف مصرف روزانه»: حواله‌ی فروش چندمرحله‌ای (مرحله‌ی ۱ تا سقف موجودی، «ناقص» با مرحله‌ی بعد یا «بستن بدون حواله»، «تثبیت مصرف بدون حواله»)، انحراف بر پایه‌ی مصرف طبق فروش؛ migration `ConsumptionVarianceIssuanceStages` | `plan-ns-shemroon-branch-variance-staged-issuance.md` |
| 2026-11-24 | «انحراف مصرف روزانه»: انحراف = موجودی لحظه‌ای ERP − پایان روز محاسبه‌شده؛ شمارش اختیاری و فقط نمایشی؛ migration `ConsumptionVarianceErpStockBasis` | `plan-ns-shemroon-branch-variance-erp-stock-basis.md` |
| 2026-11-28 | قیمت واحد خالص صورتحساب خرید ERP | `plan-ns-shemroon-net-purchase-unit-price.md` |
| 2026-11-28 | قیمت فروش استاندارد، بهای واحد و فودکاست واحد در جزئیات غذا | `plan-ns-shemroon-channel-food-cost-unit-detail.md` |
| 2026-11-28 | علت تغییر هزینه خرید و اولین فاکتور گران‌تر | `plan-ns-shemroon-purchase-cost-variance.md` |
| 2026-11-28 | طبقه‌بندی A، B و C کالاهای شمارش به تفکیک شعبه و انتخاب محدوده برای شمارش، اکسل و تأیید | `plan-ns-shemroon-branch-inventory-count-classes.md` |
| 2026-11-29 | پیش‌نویس اصلاح رسید شعبه و تأیید ادمین برای ارسال به ERP | `plan-ns-shemroon-branch-receipt-draft-approval.md` |
| 2026-11-29 | انتخاب ریزعلت‌های مجاز حوالهٔ ضایعات برای شعب از صفحهٔ ثبت حواله | `plan-ns-shemroon-branch-waste-reasons.md` |
| 2026-11-29 | مرکز هزینهٔ اختصاصی هر شعبه برای حوالهٔ پرسنلی و ملزومات مصرفی | `plan-ns-shemroon-branch-issuance-facility-cost-center.md` |
