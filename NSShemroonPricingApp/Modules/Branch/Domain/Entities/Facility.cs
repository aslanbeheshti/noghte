namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// تنظیمات شعب ماژول شعبه، از appsettings خوانده می‌شود (بخش "Branch:Facilities").
    /// IDهای ERP شمرون عمداً در کد ثابت نشده‌اند تا بدون بیلد مجدد روی سرور قابل تغییر باشند.
    /// </summary>
    public class FacilitySettings
    {
        /// <summary>انبار مرکزی اصلی (مبدأ حواله‌ها و منبع لیست کالاهای فعال)</summary>
        public int CentralWarehouseFacilityId { get; set; }

        /// <summary>انبار نیمه‌ساخته (مبدأ حواله‌ی کالاهای نیمه‌ساخته برای شعبه‌ی خاص). در شمرون همان انبار مرکزی است؛ 0 = تنظیم‌نشده</summary>
        public int SemiFinishedWarehouseFacilityId { get; set; }

        /// <summary>
        /// شعبه‌ای که کالاهای نیمه‌ساخته‌اش شکسته نمی‌شوند و جدا از انبار نیمه‌ساخته حواله می‌گیرد
        /// (منطق قدیمی فلای‌لند). null یا 0 یعنی این منطق برای هیچ شعبه‌ای فعال نیست (شمرون: خاموش).
        /// </summary>
        public int? SplitSemiFinishedBranchFacilityId { get; set; }

        /// <summary>دسته‌کالای «نیمه‌ساخته» در ERP؛ 0 = تنظیم‌نشده (فقط وقتی شعبه‌ی جداکننده فعال است لازم می‌شود)</summary>
        public int SemiFinishedCategoryId { get; set; }

        public List<Facility> List { get; set; } = new();
    }

    /// <summary>
    /// شناسه‌های شعبه (facility) در ERP. یک‌بار هنگام شروع برنامه از FacilitySettings مقداردهی می‌شوند.
    /// </summary>
    public static class FacilityIds
    {
        public static int CentralWarehouse { get; private set; }
        public static int SemiFinished { get; private set; }
        public static int? SplitSemiFinishedBranch { get; private set; }
        public static int SemiFinishedCategoryId { get; private set; }

        /// <summary>
        /// مقداردهی از تنظیمات. تنظیمات ناقص شعبه جلوی بالا آمدن برنامه را نمی‌گیرد (ماژول قیمت‌گذاری مستقل است)؛
        /// به‌جایش هشدارها برگردانده می‌شوند و فقط همان قابلیتی که به مقدار نیاز دارد خطای روشن می‌دهد.
        /// </summary>
        public static List<string> Configure(FacilitySettings settings)
        {
            var warnings = new List<string>();
            if (settings.List.Count == 0)
                warnings.Add("لیست شعب (Branch:Facilities:List) خالی است؛ ماژول شعبه کار نمی‌کند.");
            if (settings.CentralWarehouseFacilityId <= 0)
                warnings.Add("Branch:Facilities:CentralWarehouseFacilityId تنظیم نشده؛ حواله و BOM ماژول شعبه کار نمی‌کند.");

            CentralWarehouse = settings.CentralWarehouseFacilityId;
            SemiFinished = settings.SemiFinishedWarehouseFacilityId;
            // 0 هم یعنی خاموش (وگرنه FacilityId=0 ادمین کل با آن برابر می‌شد)
            SplitSemiFinishedBranch = settings.SplitSemiFinishedBranchFacilityId is > 0 ? settings.SplitSemiFinishedBranchFacilityId : null;
            SemiFinishedCategoryId = settings.SemiFinishedCategoryId;
            Facility.All = settings.List;

            if (SplitSemiFinishedBranch != null && SemiFinished <= 0)
                warnings.Add("SplitSemiFinishedBranchFacilityId فعال است ولی SemiFinishedWarehouseFacilityId تنظیم نشده؛ حواله‌ی نیمه‌ساخته‌ی آن شعبه از انبار مرکزی صادر می‌شود.");
            return warnings;
        }

        /// <summary>آیا منطق «نیمه‌ساخته شکسته نشود» برای این شعبه فعال است؟ (خاموش = همیشه false)</summary>
        public static bool IsSplitSemiFinishedBranch(int facilityId)
            => SplitSemiFinishedBranch is int id && id > 0 && facilityId == id;

        /// <summary>
        /// حواله‌ی نیمه‌ساخته جدا از انبار نیمه‌ساخته صادر شود؟ فقط اگر آن انبار تنظیم شده و با انبار مرکزی فرق دارد؛
        /// اگر یکی باشند (شمرون: 1044) یک حواله‌ی واحد از انبار مرکزی کافی است (بدون حواله‌ی تکراری).
        /// </summary>
        public static bool HasSeparateSemiFinishedWarehouse => SemiFinished > 0 && SemiFinished != CentralWarehouse;
    }

    /// <summary>
    /// نمایانگر یک شعبه، برای استفاده در دراپ‌داون انتخاب شعبه و منطق کسب‌وکار.
    /// </summary>
    public class Facility
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        public static List<Facility> All { get; internal set; } = new();
    }
}
