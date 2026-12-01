# انبوردینگ پروژه — NSSemroonBranchApp

تاریخ: 2026-12-01
منبع: `uploads/NSSemroonBranchApp-20261201T105432Z-1-001.zip`

## ۱. آنچه واقعاً از آرشیو رسیده است
آرشیو ۷۵ ورودی دارد اما فقط **۹ فایل واقعی** (جمعاً ~۱۶ کیلوبایت) در آن هست؛ بقیه فقط نام پوشه‌اند:

| فایل | نقش |
|---|---|
| `Program.cs` | کل پیکربندی و ترکیب سرویس‌ها (تنها منبع معماری) |
| `NSSemroonBranchApp.csproj` | net10.0، EF Core SqlServer، ClosedXML |
| `NSSemroonBranchApp.slnx` / `.http` / `.user` | اسکلت VS و فایل تست HTTP |
| `appsettings*.json` | قالب تنظیمات؛ همه‌ی مقادیر حساس خالی‌اند |
| `local-test-login.txt` | یادداشت ورود تست محلی (محرمانه — استفاده نمی‌شود) |
| `skills-lock.json` | فهرست مهارت‌های BMAD پروژه |

پوشه‌های `Application/`, `Controllers/`, `Domain/`, `Infrastructure/`, `Migrations/`, `Properties/`,
`wwwroot/`, `deploy/`, `bin/`, `obj/` **همگی خالی‌اند**. یعنی سورس واقعی (کنترلر، سرویس، موجودیت، فرانت، مایگریشن) در بسته نیست.

نتیجه: این یک انبوردینگِ «قراردادی» است — همه‌ی فهم ما از قراردادهای کد و ساختار درونی از `Program.cs` می‌آید.

## ۲. معماری استخراج‌شده (از `Program.cs`)
- **چیدمان لایه‌ها:** `Controllers` → `Application/Services` + `Application/Interfaces` + `Application/Common` → `Infrastructure` (`Persistence`, `ErpClient`, `Auth`, `BackgroundJobs`) → `Domain` (`Entities`, `Enums`).
- **پایگاه‌داده:** `AppDbContext` + EF Core + SQL Server. نمونه‌ی موجودیت: `BranchUser`
  (`Username`, `PasswordHash`, `FacilityId`, `FacilityName`, `Role`, `HasAllFacilityAccess`, `IsActive`).
- **ERP بیرونی:** کلاینت REST با `IHttpClientFactory` (کلاینت نام‌دار `ErpClient`)، تنظیمات `ErpSettings`
  (`BaseUrl` اجباری، `ApiVersion`, `AcceptLanguage=fa`, `TokenCacheMinutes=20`). `IErpClientFactory` اعتبارنامه‌ی هر کارخانه را جدا می‌سازد.
- **چند کارخانه/شعبه:** `FacilitySettings` و `FacilityIds.Configure` (انبار مرکزی، انبار نیمه‌ساخته، شعبه‌ی نیمه‌ساخته‌ی جدا، دسته‌ی نیمه‌ساخته).
- **امنیت:** هش رمز محلی (`PasswordHasher`)، رمزنگاری اعتبارنامه‌ی ERP (`ErpCredentialProtector` + `Security:ErpCredentialEncryptionKey`)،
  نقش `SuperAdmin` با دسترسی به همه‌ی کارخانه‌ها، و Bootstrap اولین ادمین از `Bootstrap:SuperAdmin*` (بعد از اجرا باید پاک شود).
- **محیط:** در Development مسیر `/api/dev/*` (DevSeed) باز است و در Production با middleware صریحاً ۴۰۴ می‌شود.
- **پس‌زمینه:** `DailyInventorySnapshotService` به‌صورت Hosted Service.
- **فرانت:** SPA/استاتیک ساده روی `wwwroot` با `UseDefaultFiles`+`UseStaticFiles`؛ API با `MapControllers`.
- هیچ `UseAuthentication` یا JWT در پایپ‌لاین نیست؛ احراز هویت ظاهراً سبکِ دستی است (`AuthService` + `CurrentUserService`) — با سورس کامل باید تأیید شود.

## ۳. نقشه‌ی سرویس‌ها و جای «فودکست»
سرویس‌های ثبت‌شده: MRP، اصلاح موجودی، انفجار BOM، محاسبه‌ی نیاز، ایمپورت پیش‌بینی/واقعی فروش،
محاسبه‌ی مصرف فروش، موجودی ایمنی (Excel)، شمارش انبار، موجودی ماهانه، مدیریت کاربر، انتقال، صدور،
دفتر روزانه‌ی چند-کارخانه، بستن روز، متادیتای کالا، تجمیع کمبود.

**هیچ سرویس یا کنترلری مخصوص بهای تمام‌شده/فودکست در این فهرست نیست.** نزدیک‌ترین قطعات قابل ترکیب برای «تحلیل تغییر فودکست»:

| قطعه | نقش در فودکست |
|---|---|
| `ISalesConsumptionCalculationService` | تبدیل فروش به مصرف مواد (مقدار مصرف) |
| `ISalesActualImportService` / `ISalesForecastImportService` | فروش واقعی و پیش‌بینی‌شده در دو دوره |
| `IBomExplosionService` | انفجار رسپی/BOM به مواد اولیه |
| `IMonthlyInventoryService` / `IDailyLedgerService` | جریان موجودی و ارزش ریالی برای محاسبه‌ی هزینه |
| `IItemMetadataLookupService` + ERP | قیمت واحد کالا در هر دوره |
| `IAdminShortageAggregationService` | کمبودها که بر هزینه/خرید اثر می‌گذارد |

پس تحلیل تغییر باید **جدید** ساخته شود (یا در نسخه‌ای از سورس که ما نداریم وجود دارد).

## ۴. قدم بعدی
جزئیات طرح تحلیل و داشبورد در `docs/food-cost-analysis.md`.
برای ادامه‌ی واقعی لازم است کاربر سورس کامل (حداقل `Controllers/`, `Application/`, `Domain/`, `Infrastructure/`, `wwwroot/`, `Migrations/`) را بدهد؛
تا آن موقع فقط می‌توان قراردادها و طرح را ساخت.
