using NSSemroonBranchApp.Application.Common;

namespace NSSemroonBranchApp.Application.Interfaces
{
    /// <summary>
    /// برای عملیاتی که باید بدون یک کاربر لاگین‌شده‌ی خاص، روی یک شعبه‌ی مشخص با ERP کار کنند
    /// (snapshot شبانه، نمای «همه‌ی شعب» ادمین): یک BranchUser فعال با اطلاعات ERP آن شعبه پیدا
    /// می‌کند و یک CurrentUserInfo مصنوعی برای فراخوانی سرویس‌های موجود می‌سازد.
    /// </summary>
    public interface IFacilityErpCredentialResolver
    {
        Task<CurrentUserInfo?> ResolveAsync(int facilityId);
    }
}
