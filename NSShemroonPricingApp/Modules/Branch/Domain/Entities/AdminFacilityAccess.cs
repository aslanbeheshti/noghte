namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// یک ردیف یعنی «این ادمین (AppUserId) به این شعبه (FacilityId) دسترسی ورود به‌جای کاربر را دارد».
    /// فقط برای پروفایل‌های BranchRole=SuperAdmin که HasAllFacilityAccess=false دارند معنا دارد.
    /// </summary>
    public class AdminFacilityAccess
    {
        public int Id { get; set; }

        /// <summary>شناسه‌ی کاربر واحد (dbo.AppUsers.Id = branch.BranchProfiles.AppUserId)</summary>
        public int AppUserId { get; set; }

        public int FacilityId { get; set; }
    }
}
