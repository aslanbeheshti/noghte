namespace NSSemroonBranchApp.Application.Common
{
    /// <summary>
    /// بدنه‌ی اختیاری صدور/ارسال حواله‌ی انتقال (MRP، سفارش‌گذاری، نیازمندی خودکار؛ افزوده‌ی ۲۰۲۶-۱۱-۱۶):
    /// { "dryGoods": true } = تگ «سفارش‌گذاری بار خشک» → description ثابت روی حواله‌ی ERP.
    /// بدنه‌ی خالی، {}، false یا null = بدون تگ (nullable تا {"dryGoods":null} ۴۰۰ خودکار نشود)؛ بدنه‌ی ERP دقیقاً مثل قبل.
    /// </summary>
    public class DryGoodsTagRequest
    {
        public bool? DryGoods { get; set; }
    }
}
