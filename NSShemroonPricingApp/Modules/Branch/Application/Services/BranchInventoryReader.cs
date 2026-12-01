using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// خواندن کامل موجودی انبار یک شعبه از ERP (GET inventory-items) با صفحه‌بندی تا آخرین صفحه.
    /// قاعده‌ی توقف مثل ErpReader قیمت‌گذاری: صفحه‌ی خالی؛ رسیدن به totalItems؛ بدون totalItems صفحه‌ی ناقص؛
    /// آرایه‌ی خام (بدون پوسته‌ی صفحه = صفحه‌بندی نشده)؛ و صفحه‌ای که هیچ کالای تازه‌ای ندارد (ERP که PageNo را نادیده بگیرد).
    /// تکرار یک PFA: اولین ردیف می‌ماند (همان رفتار قبلی MRP با FirstOrDefault).
    /// فقط GET؛ هیچ مسیر نوشتنی ERP اینجا صدا زده نمی‌شود.
    /// </summary>
    public static class BranchInventoryReader
    {
        public const int PageSize = 500;
        public const int MaxPages = ErpPagedReader.MaxPages;

        public static async Task<List<ErpInventoryItemDto>> ReadAllAsync(IErpClient erpClient, int facilityId)
        {
            var page = await ErpPagedReader.ReadAllAsync(
                erpClient,
                InventoryItemsPath(facilityId),
                ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
                new ErpPagedReader.Options { PageSize = PageSize });

            var result = new List<ErpInventoryItemDto>();
            var seen = new HashSet<int>();
            foreach (var el in page.Rows)
            {
                var item = ParseItem(el);
                if (item == null) continue;
                if (seen.Add(item.ItemId)) result.Add(item);
            }
            return result;
        }

        /// <summary>مسیر پایه‌ی موجودی انبار یک شعبه (بدون PageNo/PageSize).</summary>
        public static string InventoryItemsPath(int facilityId)
            => "inventory-items?FacilityId=" + facilityId.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// همه‌ی ردیف‌های خام موجودی انبار شعبه (همه‌ی صفحه‌ها) برای فراخواننده‌هایی که فیلدهای بیشتری
        /// (دسته، محصول، ...) را خودشان پارس می‌کنند. succeeded=false مثل کد قدیمی آن‌ها خطا نمی‌دهد
        /// (فهرست تا همان‌جا برمی‌گردد). ردیف‌ها به همان ترتیب ERP؛ تکرار درون یک صفحه دست نمی‌خورد.
        /// </summary>
        public static async Task<List<JsonElement>> ReadAllRowsAsync(IErpClient erpClient, int facilityId)
            => (await ReadAllRowsWithStatusAsync(erpClient, facilityId)).Rows;

        /// <summary>
        /// مثل ReadAllRowsAsync ولی با وضعیت کامل بودن (Result.Complete): فراخواننده‌ای که می‌نویسد نباید روی
        /// فهرست ناقص بنویسد، و نمایش/خروجی‌ها باید هشدار ErpPagedReader.IncompleteWarning را نشان دهند.
        /// </summary>
        public static Task<ErpPagedReader.Result> ReadAllRowsWithStatusAsync(IErpClient erpClient, int facilityId)
            => ErpPagedReader.ReadAllAsync(
                    erpClient,
                    InventoryItemsPath(facilityId),
                    ErpPagedReader.KeyOf("productFeatureApplicabilityId"),
                    new ErpPagedReader.Options { PageSize = PageSize, ThrowOnFailure = false });

        /// <summary>
        /// اگر فهرست موجودی کامل خوانده نشده، یک برگه‌ی «هشدار» بعد از برگه‌ی اصلی به فایل اکسل اضافه می‌کند.
        /// برگه‌ی اول دست نمی‌خورد تا ورود دوباره‌ی همین فایل (که برگه‌ی اول را می‌خواند) مثل قبل کار کند.
        /// </summary>
        public static void AddIncompleteWarningSheet(XLWorkbook workbook, ErpPagedReader.Result read)
        {
            if (read.Complete) return;
            var note = workbook.Worksheets.Add("هشدار");
            note.RightToLeft = true;
            note.Cell(1, 1).Value = ErpPagedReader.IncompleteWarning;
            note.Cell(1, 1).Style.Font.Bold = true;
            if (!string.IsNullOrEmpty(read.IncompleteReason)) note.Cell(2, 1).Value = read.IncompleteReason;
            note.Column(1).AdjustToContents();
        }

        /// <summary>مسیر پایه‌ی کالاهای فعال یک انبار (همان endpoint قانون توقف BOM).</summary>
        public static string ActiveItemsPath(int facilityId)
            => "facilities/" + facilityId.ToString(CultureInfo.InvariantCulture) + "/active-items";

        /// <summary>
        /// کالاهای فعال یک انبار (انبار مرکزی) با نام و واحد، برای ویرایشگر لیست سفارش شعبه. همه‌ی صفحه‌ها؛ خطا/فهرست ناقص = استثنا
        /// (تصمیم نوشتنی نباید روی فهرست ناقص گرفته شود). نمونه‌های موجود active-items فقط productFeatureApplicabilityId را
        /// تضمین می‌کنند؛ اگر نام یا واحد در خود ردیف نبود، از inventory-items همان انبار (productTitle/unitId/unitTitle) پر می‌شود.
        /// کالایی که آخر سر واحد ندارد برگردانده نمی‌شود (حواله بدون unitId ممکن نیست). فقط GET.
        /// </summary>
        public static async Task<List<ErpInventoryItemDto>> ReadActiveItemsAsync(IErpClient erpClient, int facilityId)
            => (await ReadActiveItemsWithMetaAsync(erpClient, facilityId)).Items;

        /// <summary>
        /// مثل ReadActiveItemsAsync، به‌علاوه‌ی گروه/نوع کالا (categoryId/categoryTitle/productType/productTypeTitle) از همان ردیف،
        /// وگرنه از inventory-items همان انبار. خواندن inventory-items فقط برای گروه/نوع «بهترین تلاش» است: اگر ناموفق بود
        /// فهرست مثل قبل برمی‌گردد و MetaComplete=false. (اگر نام/واحد هم کم بود، همان رفتار قبلی: خطا بالا می‌رود.)
        /// </summary>
        public static async Task<(List<ErpInventoryItemDto> Items, bool MetaComplete)> ReadActiveItemsWithMetaAsync(IErpClient erpClient, int facilityId)
        {
            var read = await ErpPagedReader.ReadAllAsync(
                erpClient,
                ActiveItemsPath(facilityId),
                ErpPagedReader.KeyOf("productFeatureApplicabilityId"));

            var items = new List<ErpInventoryItemDto>();
            var seen = new HashSet<int>();
            foreach (var el in read.Rows)
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp) || idProp.ValueKind != JsonValueKind.Number) continue;
                var id = idProp.GetInt32();
                if (!seen.Add(id)) continue;
                var dto = new ErpInventoryItemDto
                {
                    ItemId = id,
                    ItemName = FirstStr(el, "productTitle", "productFeatureApplicabilityTitle", "title"),
                    UnitId = el.TryGetProperty("unitId", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : 0,
                    UnitTitle = Str(el, "unitTitle")
                };
                ReadMeta(el, dto);
                items.Add(dto);
            }

            var metaComplete = true;
            Dictionary<int, ErpInventoryItemDto>? inventory = null;
            if (items.Any(i => i.UnitId <= 0 || string.IsNullOrWhiteSpace(i.ItemName)))
            {
                // رفتار قبلی: بدون نام/واحد فهرست قابل استفاده نیست → خطا بالا می‌رود
                inventory = ToDictionaryFirst(await ReadAllAsync(erpClient, facilityId));
            }
            else if (items.Any(i => i.CategoryId == null && string.IsNullOrEmpty(i.CategoryTitle)))
            {
                try
                {
                    inventory = ToDictionaryFirst(await ReadAllAsync(erpClient, facilityId));
                }
                catch (Exception ex) when (MrpPreconditions.IsErpReadFailure(ex))
                {
                    Console.WriteLine("[BranchOrder] هشدار: گروه کالاهای انبار " + facilityId.ToString(CultureInfo.InvariantCulture) + " خوانده نشد: " + ex.Message);
                    metaComplete = false;
                }
            }

            if (inventory != null)
            {
                foreach (var item in items)
                {
                    if (!inventory.TryGetValue(item.ItemId, out var inv)) continue;
                    if (item.UnitId <= 0)
                    {
                        item.UnitId = inv.UnitId;
                        item.UnitTitle = inv.UnitTitle;
                    }
                    if (string.IsNullOrWhiteSpace(item.UnitTitle)) item.UnitTitle = inv.UnitTitle;
                    if (string.IsNullOrWhiteSpace(item.ItemName)) item.ItemName = inv.ItemName;
                    if (item.CategoryId == null && string.IsNullOrEmpty(item.CategoryTitle))
                    {
                        item.CategoryId = inv.CategoryId;
                        item.CategoryTitle = inv.CategoryTitle;
                    }
                    if (item.ProductType == null)
                    {
                        item.ProductType = inv.ProductType;
                        item.ProductTypeTitle = inv.ProductTypeTitle;
                    }
                }
            }

            return (items.Where(i => i.UnitId > 0).ToList(), metaComplete);
        }

        private static Dictionary<int, ErpInventoryItemDto> ToDictionaryFirst(List<ErpInventoryItemDto> list)
        {
            var d = new Dictionary<int, ErpInventoryItemDto>();
            foreach (var i in list) d.TryAdd(i.ItemId, i);
            return d;
        }

        /// <summary>
        /// گروه و نوع کالا از یک ردیف ERP (اگر بود): categoryId/categoryTitle (همان فیلدهای ItemMetadataLookupService)،
        /// productType/productTypeTitle (در نمونه‌های موجود ردیف inventory-items دیده نشده؛ اگر ERP فرستاد استفاده می‌شود).
        /// </summary>
        internal static void ReadMeta(JsonElement el, ErpInventoryItemDto dto)
        {
            dto.CategoryId = IntOrNull(el, "categoryId");
            var cat = Str(el, "categoryTitle");
            dto.CategoryTitle = string.IsNullOrWhiteSpace(cat) ? null : cat.Trim();
            dto.ProductType = IntOrNull(el, "productType");
            var typeTitle = Str(el, "productTypeTitle");
            dto.ProductTypeTitle = string.IsNullOrWhiteSpace(typeTitle) ? null : typeTitle.Trim();
        }

        private static int? IntOrNull(JsonElement el, string name)
            => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v) ? v : null;

        private static string FirstStr(JsonElement el, params string[] names)
        {
            foreach (var n in names)
            {
                var v = Str(el, n);
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return "";
        }

        internal static ErpInventoryItemDto? ParseItem(JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            if (!el.TryGetProperty("productFeatureApplicabilityId", out var idProp) || idProp.ValueKind != JsonValueKind.Number)
                return null;

            var dto = new ErpInventoryItemDto
            {
                ItemId = idProp.GetInt32(),
                ItemName = Str(el, "productTitle"),
                UnitTitle = Str(el, "unitTitle"),
                UnitId = el.TryGetProperty("unitId", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : 0,
                OnHandQty = el.TryGetProperty("onHandQty", out var q) && q.ValueKind == JsonValueKind.Number ? q.GetDecimal() : 0
            };
            ReadMeta(el, dto);
            return dto;
        }

        private static string Str(JsonElement el, string name)
            => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "") : "";
    }

    /// <summary>
    /// پیش‌شرط‌های کار با MRP / Safety Stock که به انبار شعبه و ERP نیاز دارند، با پیام فارسی (نه ۵۰۰).
    /// </summary>
    public static class MrpPreconditions
    {
        public const string NoFacilityMessage = "برای کار با MRP به‌جای یک شعبه وارد شوید.";
        public const string NoErpCredentialsMessage = "نام کاربری یا رمز ERP برای حساب شما تنظیم نشده است؛ از مدیر سیستم بخواهید آن را در صفحه‌ی کاربران ثبت کند.";
        public const string ErpUnavailablePrefix = "خواندن اطلاعات از ERP ناموفق بود: ";

        /// <summary>null = مشکلی نیست؛ وگرنه (کد، پیام).</summary>
        public static (string Code, string Message)? Check(CurrentUserInfo user, bool needsErp = true)
        {
            if (user.FacilityId <= 0) return ("no_facility", NoFacilityMessage);
            if (needsErp && (string.IsNullOrWhiteSpace(user.ErpUsername) || string.IsNullOrEmpty(user.ErpPasswordDecrypted)))
                return ("no_erp_credentials", NoErpCredentialsMessage);
            return null;
        }

        /// <summary>پیام فارسی برای خطای ERP؛ جزئیات شبکه (آدرس سرور) نشان داده نمی‌شود.</summary>
        public static string ErpFailureMessage(Exception ex)
        {
            if (ex is ErpRequestFailedException || ex is Infrastructure.ErpClient.ErpException)
                return ErpUnavailablePrefix + ex.Message;
            if (ex is JsonException)
                return ErpUnavailablePrefix + "پاسخ ERP قابل خواندن نبود.";
            return ErpUnavailablePrefix + "ERP در دسترس نیست. کمی بعد دوباره تلاش کنید.";
        }

        /// <summary>
        /// خطاهای خواندن از ERP (در دسترس نبودن، احراز هویت، پاسخ نامعتبر، فهرست ناقص/ردشده) که باید پیام روشن بدهند.
        /// TaskCanceledException = تایم‌اوت HttpClient؛ لغو درخواست کاربر (OperationCanceledException دیگر) و
        /// خطاهای غیر ERP (دیتابیس، باگ) عمداً این‌جا نیستند تا به هندلر سراسری برسند.
        /// </summary>
        public static bool IsErpReadFailure(Exception ex)
            => ex is HttpRequestException
               || ex is TaskCanceledException
               || ex is JsonException
               || ex is ErpRequestFailedException
               || ex is ErpIncompleteListException
               || ex is UriFormatException
               || ex is Infrastructure.ErpClient.ErpException;
    }
}
