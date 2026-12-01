using NSShemroonPricingApp.Domain.Entities;

namespace NSShemroonPricingApp.Application.Common
{
    /// <summary>
    /// نگاشت انبار ERP → ردیف dbo.Branches (ErpFacilityId). اگر چند ردیف یک انبار را دارند: ردیف فعال مقدم، سپس کوچک‌ترین Id.
    /// فاکتورهای انتقال (TransferInvoiceService) و داشبورد شعبه («فروش در برابر مواد ارسالی از مرکز») هر دو همین را به کار می‌برند
    /// تا یک انبار همیشه به همان BranchId برسد.
    /// </summary>
    public static class BranchFacilityMap
    {
        public static Dictionary<int, Branch> Build(IEnumerable<Branch> branches)
            => branches.Where(b => b.ErpFacilityId != null)
                .GroupBy(b => b.ErpFacilityId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.IsActive).ThenBy(b => b.Id).First());
    }
}
