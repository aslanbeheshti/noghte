# NSSemroonBranchApp

سامانه‌ی شعبه/انبار سمرون — ASP.NET Core (net10.0) + EF Core (SQL Server) + ClosedXML.
یک API + فرانت استاتیک به‌هم‌ریخته که با ERP بیرونی (REST) کار می‌کند.

## وضعیت مخزن (مهم)
آرشیوی که کاربر داده فقط اسکلت است: `src/` تنها شامل `Program.cs`، csproj/slnx، appsettings و چند فایل تنظیمی است.
پوشه‌های `Controllers/`, `Application/`, `Domain/`, `Infrastructure/`, `Migrations/`, `wwwroot/` و `deploy/` در آرشیو **خالی** بودند.
یعنی سرویس‌ها، کنترلرها، موجودیت‌ها، فرانت و مایگریشن‌ها در دسترس نیستند. تا زمانی که کاربر سورس کامل ندهد،
هرگونه تغییر به‌صورت «کدسازگار با قراردادِ Program.cs» نوشته می‌شود، نه ویرایش کد موجود.

## معماری (از روی Program.cs)
- لایه‌بندی: `Controllers` → `Application/Services` (اینترفیس‌ها در `Application/Interfaces`) → `Infrastructure`.
- DB: `AppDbContext` روی SQL Server؛ موجودیت‌ها در `Domain/Entities` (مثلاً `BranchUser`).
- ERP: `IErpClientFactory`/`ErpClientFactory` با `HttpClient` به نام `ErpClient`؛ تنظیمات `ErpSettings`
  (`BaseUrl` اجباری، `ApiVersion`, `AcceptLanguage=fa`, `TokenCacheMinutes=20`).
- چند-کارخانه/چند-شعبه: `Facilities` (انبار مرکزی، نیمه‌ساخته، دسته‌ی نیمه‌ساخته) و `FacilityIds.Configure`.
- رمزنگاری اعتبارنامه‌ی ERP: `ErpCredentialProtector` با کلید `Security:ErpCredentialEncryptionKey`.
- احراز هویت و نقش‌ها سبک دستی است: `AuthService` + `CurrentUserService`؛ نقش `SuperAdmin` با `HasAllFacilityAccess`.
  Bootstrap اولین ادمین از `Bootstrap:SuperAdminUsername/Password` (بعد از اجرا باید از تنظیمات پاک شود).
- در Development مسیرهای `/api/dev/*` فعال‌اند و در Production با middleware 404 می‌شوند.
- سرویس پس‌زمینه: `DailyInventorySnapshotService` (Hosted Service).
- فرانت: `UseDefaultFiles` + `UseStaticFiles` روی `wwwroot` (در این آرشیو موجود نیست).

## دامنه‌ی کاری سرویس‌ها (برای مسیر «تحلیل تغییر فودکست»)
MRP، اصلاح موجودی، انفجار BOM، محاسبه‌ی نیاز، ایمپورت فروش پیش‌بینی‌شده و فروش واقعی،
محاسبه‌ی مصرف فروش، موجودی ایمنی (Excel)، شمارش انبار، موجودی ماهانه، انتقال، حواله/صدور،
دفتر روزانه‌ی چند-کارخانه، بستن روز، متادیتای کالا، تجمیع کمبود برای ادمین.
هیچ سرویسی با نام FoodCost/BOM-Cost در DI نیست؛ تحلیل تغییر بهای تمام‌شده باید روی
«مصرف فروش + BOM + قیمت کالا از ERP» ساخته شود، نه روی سرویس موجود.

## قواعد توسعه
- کامنت‌ها و پیام‌های خطا فارسی، شناسه‌های کد انگلیسی.
- کلیدها/رمزها از تنظیمات و env خوانده می‌شوند؛ مقدار محرمانه چاپ یا کامیت نمی‌شود.
- بیلد سنگین .NET داخل کانتینر ممنوع است؛ روی سرور SSH (به `../.noqte/context/build.md` رجوع کن).
- ورودی `dotnet publish`/deploy در `deploy/publish` و `bin/obj` کامیت نمی‌شود.
