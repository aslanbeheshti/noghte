namespace NSSemroonBranchApp.Domain.Entities
{
    /// <summary>
    /// کاردکس روزانه‌ی یک کالا در یک شعبه: موجودی ابتدا/رسید/مصرف/حواله/پایان، به‌همراه
    /// تطبیق با موجودی واقعی ERP. «موجودی ابتدا» و «موجودی واقعی پایان روز قبل» هر دو
    /// از یک snapshot شبانه‌ی خودکار (بعد از نیمه‌شب) پر می‌شوند، نه از محاسبه‌ی خودمان —
    /// تا خطای محاسبه روز به روز روی هم انباشته نشود.
    /// </summary>
    public class DailyInventoryLedgerEntry
    {
        public int Id { get; set; }

        public int FacilityId { get; set; }

        public int ItemId { get; set; }

        public string ItemName { get; set; } = string.Empty;

        public int UnitId { get; set; }

        /// <summary>نام واحد اندازه‌گیری (از ERP)</summary>
        public string UnitTitle { get; set; } = string.Empty;

        /// <summary>شناسه‌ی دسته‌بندی کالا در ERP (گروه کالا)</summary>
        public int? CategoryId { get; set; }

        /// <summary>نام دسته‌بندی کالا</summary>
        public string? CategoryTitle { get; set; }

        /// <summary>شناسه‌ی محصول در ERP (دسته کالا)</summary>
        public int? ProductId { get; set; }

        /// <summary>نام محصول در ERP</summary>
        public string? ProductTitle { get; set; }

        public DateOnly LedgerDate { get; set; }

        /// <summary>موجودی ابتدای روز؛ همیشه از snapshot شبانه‌ی موجودی واقعی ERP پر می‌شود</summary>
        public decimal OpeningQty { get; set; }

        /// <summary>جمع تمام رسیدهای این کالا در این روز (هر نوع رسیدی)</summary>
        public decimal ReceiptsQty { get; set; }

        /// <summary>مصرف این کالا بابت فروش همان روز (حاصل شکست BOM)</summary>
        public decimal ConsumptionQty { get; set; }

        /// <summary>جمع حواله‌های خروجی این کالا در این روز</summary>
        public decimal IssuancesQty { get; set; }

        /// <summary>موجودی پایان روز محاسبه‌شده = Opening + Receipts - Consumption - Issuances</summary>
        public decimal ClosingQty { get; set; }

        /// <summary>موجودی واقعی پایان روز، از snapshot شبانه‌ی ERP (تا وقتی snapshot نخورده، خالی است)</summary>
        public decimal? ActualClosingQty { get; set; }

        /// <summary>انحراف = ActualClosingQty - ClosingQty</summary>
        public decimal? VarianceQty { get; set; }

        /// <summary>زمانی که موجودی ابتدای این ردیف از snapshot شبانه گرفته شد</summary>
        public DateTime? OpeningSourcedFromSnapshotAt { get; set; }

        /// <summary>زمانی که این ردیف با موجودی واقعی تطبیق داده شد</summary>
        public DateTime? ReconciledAt { get; set; }

        public DateTime CalculatedAt { get; set; } = DateTime.UtcNow;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
