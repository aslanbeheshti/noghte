using NSSemroonBranchApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Infrastructure.Persistence
{
    /// <summary>
    /// دیتابیس ماژول شعبه: همان دیتابیس واحد، ولی schema جدای "branch" با جدول تاریخچه‌ی مایگریشن خودش.
    /// کاربر و نشست در dbo (AppDbContext) هستند؛ اینجا فقط پروفایل شعبه‌ی هر کاربر (BranchProfiles).
    /// </summary>
    public class BranchDbContext : DbContext
    {
        public const string Schema = "branch";

        public BranchDbContext(DbContextOptions<BranchDbContext> options) : base(options)
        {
        }

        public DbSet<BranchProfile> BranchProfiles => Set<BranchProfile>();
        public DbSet<AdminFacilityAccess> AdminFacilityAccesses => Set<AdminFacilityAccess>();
        public DbSet<SalesForecastEntry> SalesForecastEntries => Set<SalesForecastEntry>();
        public DbSet<RequirementCalculation> RequirementCalculations => Set<RequirementCalculation>();
        public DbSet<RequirementCalculationItem> RequirementCalculationItems => Set<RequirementCalculationItem>();
        public DbSet<SafetyStockItem> SafetyStockItems => Set<SafetyStockItem>();
        public DbSet<InventoryCountEntry> InventoryCountEntries => Set<InventoryCountEntry>();
        public DbSet<InventoryCountClass> InventoryCountClasses => Set<InventoryCountClass>();
        public DbSet<MonthlyCountEntry> MonthlyCountEntries => Set<MonthlyCountEntry>();

        public DbSet<MonthlyConfirmationLog> MonthlyConfirmationLogs => Set<MonthlyConfirmationLog>();

        public DbSet<MrpCalculation> MrpCalculations => Set<MrpCalculation>();
        public DbSet<MrpCalculationItem> MrpCalculationItems => Set<MrpCalculationItem>();

        public DbSet<SalesActualEntry> SalesActualEntries => Set<SalesActualEntry>();
        public DbSet<SalesConsumptionEntry> SalesConsumptionEntries => Set<SalesConsumptionEntry>();
        public DbSet<DailyInventoryLedgerEntry> DailyInventoryLedgerEntries => Set<DailyInventoryLedgerEntry>();
        public DbSet<DayClosureRecord> DayClosureRecords => Set<DayClosureRecord>();

        public DbSet<BranchOrderItemListEntry> BranchOrderItemListEntries => Set<BranchOrderItemListEntry>();
        public DbSet<BranchOrder> BranchOrders => Set<BranchOrder>();
        public DbSet<BranchOrderLine> BranchOrderLines => Set<BranchOrderLine>();

        public DbSet<StaffMealMenuItem> StaffMealMenuItems => Set<StaffMealMenuItem>();
        public DbSet<StaffMealOrder> StaffMealOrders => Set<StaffMealOrder>();
        public DbSet<StaffMealOrderLine> StaffMealOrderLines => Set<StaffMealOrderLine>();
        public DbSet<TransferReceiptDraft> TransferReceiptDrafts => Set<TransferReceiptDraft>();

        public DbSet<ItemLotSize> ItemLotSizes => Set<ItemLotSize>();

        public DbSet<ConsumptionVarianceDay> ConsumptionVarianceDays => Set<ConsumptionVarianceDay>();
        public DbSet<ConsumptionVarianceLine> ConsumptionVarianceLines => Set<ConsumptionVarianceLine>();
        public DbSet<ConsumptionVarianceIssuance> ConsumptionVarianceIssuances => Set<ConsumptionVarianceIssuance>();
        public DbSet<ConsumptionVarianceItemClosure> ConsumptionVarianceItemClosures => Set<ConsumptionVarianceItemClosure>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.HasDefaultSchema(Schema);

            modelBuilder.Entity<TransferReceiptDraft>(entity =>
            {
                entity.HasKey(draft => draft.IssuanceId);
                entity.Property(draft => draft.IssuanceId).ValueGeneratedNever();
                entity.Property(draft => draft.SourceFacilityTitle).HasMaxLength(200);
                entity.Property(draft => draft.DestinationFacilityTitle).HasMaxLength(200);
                entity.Property(draft => draft.ReferenceNo).HasMaxLength(100);
                entity.Property(draft => draft.ReceiptReferenceNo).HasMaxLength(100);
                entity.Property(draft => draft.SubmittedBy).HasMaxLength(200);
                entity.Property(draft => draft.ApprovedBy).HasMaxLength(200);
                entity.HasIndex(draft => new { draft.DestinationFacilityId, draft.ApprovedAtUtc });
            });

            modelBuilder.Entity<BranchProfile>(entity =>
            {
                // کلید اصلی = شناسه‌ی کاربر واحد؛ کلید خارجی به dbo.AppUsers در مایگریشن با SQL خام
                entity.HasKey(p => p.AppUserId);
                entity.Property(p => p.AppUserId).ValueGeneratedNever();
                entity.Property(p => p.BranchRole).HasMaxLength(20).IsRequired();
                entity.Property(p => p.FacilityName).HasMaxLength(200);
                entity.Property(p => p.ErpUsername).HasMaxLength(200);
                entity.Property(p => p.ErpPasswordEncrypted).IsRequired();
                // پیش‌فرض روشن: ردیف‌های موجود و پروفایل‌های تازه بدون تغییر رفتار (اجازه‌ی ثبت اصلاحات رسید).
                // Sentinel=true: مقدار false در درج صریح فرستاده می‌شود (وگرنه پیش‌فرض دیتابیس آن را true می‌کرد).
                entity.Property(p => p.CanEditReceipts).HasDefaultValue(true).HasSentinel(true);
                // «دسترسی انحراف مصرف»: پیش‌فرض خاموش برای ردیف‌های موجود و تازه (migration ConsumptionVariance)
                entity.Property(p => p.CanUseConsumptionVariance).HasDefaultValue(false);
                entity.HasIndex(p => p.FacilityId);
            });

            modelBuilder.Entity<AdminFacilityAccess>(entity =>
            {
                entity.HasKey(a => a.Id);
                entity.HasIndex(a => new { a.AppUserId, a.FacilityId }).IsUnique();
                entity.HasOne<BranchProfile>().WithMany().HasForeignKey(a => a.AppUserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<SalesForecastEntry>(entity =>
            {
                entity.HasKey(f => f.Id);
                entity.Property(f => f.ItemName).HasMaxLength(300);
                entity.Property(f => f.Quantity).HasColumnType("decimal(18,3)");
                entity.HasIndex(f => new { f.FacilityId, f.ItemId, f.ForecastDate }).IsUnique();
            });

            modelBuilder.Entity<RequirementCalculation>(entity =>
            {
                entity.HasKey(r => r.Id);
                entity.Property(r => r.IssuanceReferenceNo).HasMaxLength(500);
                entity.Property(r => r.IssuanceMode).HasMaxLength(30);
                entity.Property(r => r.SemiFinishedIssuanceReferenceNo).HasMaxLength(200);

                entity.HasMany(r => r.Items)
                      .WithOne()
                      .HasForeignKey(i => i.RequirementCalculationId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<RequirementCalculationItem>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.Property(i => i.ItemName).HasMaxLength(300);
                entity.Property(i => i.RequiredQty).HasColumnType("decimal(18,3)");
                entity.Property(i => i.OnHandQty).HasColumnType("decimal(18,3)");
                entity.Property(i => i.ShortageQty).HasColumnType("decimal(18,3)");
            });

            modelBuilder.Entity<SafetyStockItem>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.Property(s => s.ItemName).HasMaxLength(300);
                entity.Property(s => s.MinimumQty).HasColumnType("decimal(18,3)");
                // یکتای کامل (بدون فیلتر IsActive): هر کالا در هر شعبه فقط یک ردیف دارد و «پاک‌کردن» همان ردیف را
                // غیرفعال/دوباره فعال می‌کند. فیلتر روی IsActive=1 این قید را ضعیف‌تر می‌کرد (چند ردیف غیرفعال مجاز می‌شد).
                entity.HasIndex(s => new { s.FacilityId, s.ItemId }).IsUnique();
            });

            modelBuilder.Entity<InventoryCountEntry>(entity =>
            {
                entity.HasKey(c => c.Id);
                entity.Property(c => c.ItemName).HasMaxLength(300);
                entity.Property(c => c.CountedQty).HasColumnType("decimal(18,3)");
                entity.HasIndex(c => new { c.FacilityId, c.WorkingDate, c.ItemId }).IsUnique();
            });

            modelBuilder.Entity<InventoryCountClass>(entity =>
            {
                entity.ToTable(t => t.HasCheckConstraint("CK_InventoryCountClasses_CountClass", "CountClass BETWEEN 1 AND 3"));
                entity.HasKey(c => new { c.FacilityId, c.ItemId });
                entity.Property(c => c.ItemName).HasMaxLength(300);
            });

            modelBuilder.Entity<MonthlyCountEntry>(entity =>
            {
                entity.HasKey(c => c.Id);
                entity.Property(c => c.ItemName).HasMaxLength(300);
                entity.Property(c => c.CountedQty).HasColumnType("decimal(18,3)");
                entity.HasIndex(c => new { c.FacilityId, c.WorkingDate, c.ItemId }).IsUnique();
            });

            modelBuilder.Entity<MonthlyConfirmationLog>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.Property(l => l.ReferenceNo).HasMaxLength(200);
            });

            modelBuilder.Entity<MrpCalculation>(entity =>
            {
                entity.HasKey(r => r.Id);
                entity.Property(r => r.IssuanceReferenceNo).HasMaxLength(500);
                entity.Property(r => r.IssuanceMode).HasMaxLength(30);

                entity.HasMany(r => r.Items)
                      .WithOne()
                      .HasForeignKey(i => i.MrpCalculationId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MrpCalculationItem>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.Property(i => i.ItemName).HasMaxLength(300);
                entity.Property(i => i.SafetyStockQty).HasColumnType("decimal(18,3)");
                entity.Property(i => i.OnHandQty).HasColumnType("decimal(18,3)");
                entity.Property(i => i.ShortageQty).HasColumnType("decimal(18,3)");
            });

            modelBuilder.Entity<SalesActualEntry>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.Property(s => s.ItemName).HasMaxLength(300);
                entity.Property(s => s.QtySold).HasColumnType("decimal(18,3)");
                entity.Property(s => s.Price).HasColumnType("decimal(18,2)");
                entity.Property(s => s.UnitTitle).HasMaxLength(100);
                entity.Property(s => s.CategoryTitle).HasMaxLength(300);
                entity.Property(s => s.ProductTitle).HasMaxLength(300);
                entity.HasIndex(s => new { s.FacilityId, s.ItemId, s.SaleDate }).IsUnique();
            });

            modelBuilder.Entity<SalesConsumptionEntry>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.Property(s => s.ItemName).HasMaxLength(300);
                entity.Property(s => s.ConsumedQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.UnitTitle).HasMaxLength(100);
                entity.Property(s => s.CategoryTitle).HasMaxLength(300);
                entity.Property(s => s.ProductTitle).HasMaxLength(300);
                entity.HasIndex(s => new { s.FacilityId, s.ItemId, s.ConsumptionDate }).IsUnique();
            });

            modelBuilder.Entity<DailyInventoryLedgerEntry>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.Property(s => s.ItemName).HasMaxLength(300);
                entity.Property(s => s.OpeningQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.ReceiptsQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.ConsumptionQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.IssuancesQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.ClosingQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.ActualClosingQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.VarianceQty).HasColumnType("decimal(18,3)");
                entity.Property(s => s.UnitTitle).HasMaxLength(100);
                entity.Property(s => s.CategoryTitle).HasMaxLength(300);
                entity.Property(s => s.ProductTitle).HasMaxLength(300);
                entity.HasIndex(s => new { s.FacilityId, s.ItemId, s.LedgerDate }).IsUnique();
            });

            modelBuilder.Entity<DayClosureRecord>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.HasIndex(s => new { s.FacilityId, s.LedgerDate }).IsUnique();
            });

            // سفارش‌گذاری شعبه: لیست کالای هر شعبه + سفارش‌ها (پیش‌نویس → تأیید → ارسال به ERP)
            modelBuilder.Entity<BranchOrderItemListEntry>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ItemName).HasMaxLength(300);
                entity.Property(e => e.UnitTitle).HasMaxLength(100);
                entity.Property(e => e.CategoryTitle).HasMaxLength(200);
                entity.Property(e => e.ProductTypeTitle).HasMaxLength(100);
                entity.HasIndex(e => new { e.FacilityId, e.ItemId }).IsUnique();
            });

            modelBuilder.Entity<BranchOrder>(entity =>
            {
                entity.HasKey(o => o.Id);
                entity.Property(o => o.ErpReferenceNo).HasMaxLength(500);
                // افزوده‌ی ۲۰۲۶-۱۱-۰۴: ردیف‌های موجود با پیش‌فرض 'list' پر می‌شوند
                entity.Property(o => o.Source).HasMaxLength(16).IsRequired().HasDefaultValue(BranchOrderSources.List);
                entity.HasIndex(o => new { o.FacilityId, o.CreatedAt });

                entity.HasMany(o => o.Lines)
                      .WithOne()
                      .HasForeignKey(l => l.BranchOrderId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<BranchOrderLine>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.Property(l => l.ItemName).HasMaxLength(300);
                entity.Property(l => l.UnitTitle).HasMaxLength(100);
                entity.Property(l => l.Qty).HasColumnType("decimal(18,3)");
                entity.Property(l => l.RequestedQty).HasColumnType("decimal(18,3)");
            });

            // «سفارش غذای پرسنلی» (۲۰۲۶-۱۱-۰۷): تقویم هفتگی غذا + سفارش هر شعبه برای هر روز (یک حواله‌ی پیش‌نویس)
            modelBuilder.Entity<StaffMealMenuItem>(entity =>
            {
                entity.HasKey(m => m.Id);
                entity.Property(m => m.ItemName).HasMaxLength(300);
                entity.Property(m => m.UnitTitle).HasMaxLength(100);
                entity.HasIndex(m => new { m.Date, m.ItemId }).IsUnique();
            });

            modelBuilder.Entity<StaffMealOrder>(entity =>
            {
                entity.HasKey(o => o.Id);
                entity.Property(o => o.ErpReferenceNo).HasMaxLength(500);
                // هر سفارش (یک حواله) یک Seq در روزِ شعبه؛ قبل از POST ساخته می‌شود (سفارش تکمیلی = Seq بعدی).
                // ستون Seq در migration StaffMealOrderSeq با پیش‌فرض ۱ اضافه شد (ردیف‌های قبلی = ۱).
                entity.Property(o => o.Seq).HasDefaultValue(1);
                entity.HasIndex(o => new { o.FacilityId, o.Date, o.Seq }).IsUnique();
                entity.HasIndex(o => o.Date);

                entity.HasMany(o => o.Lines)
                      .WithOne()
                      .HasForeignKey(l => l.StaffMealOrderId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<StaffMealOrderLine>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.Property(l => l.ItemName).HasMaxLength(300);
                entity.Property(l => l.UnitTitle).HasMaxLength(100);
                entity.Property(l => l.Qty).HasColumnType("decimal(18,3)");
            });

            // «لات سایز کالاها» (۲۰۲۶-۱۱-۰۹): یک لات برای هر کالا در همه‌ی شعب؛ سفارش شعبه فقط مضرب آن
            modelBuilder.Entity<ItemLotSize>(entity =>
            {
                entity.ToTable("ItemLotSizes", t => t.HasCheckConstraint("CK_ItemLotSizes_LotSize_Positive", "[LotSize] > 0"));
                entity.HasKey(l => l.ItemId);
                entity.Property(l => l.ItemId).ValueGeneratedNever();
                entity.Property(l => l.LotSize).HasColumnType("decimal(18,3)");
            });

            // «انحراف مصرف روزانه» (۲۰۲۶-۱۱-۲۲): یک ردیف برای هر شعبه و روز؛ یکتایی جلوی دو حواله‌ی فروش را هم می‌گیرد
            modelBuilder.Entity<ConsumptionVarianceDay>(entity =>
            {
                entity.HasKey(d => d.Id);
                entity.HasIndex(d => new { d.FacilityId, d.Date }).IsUnique();
                entity.Property(d => d.SalesIssuanceReferenceNo).HasMaxLength(500);
                entity.Property(d => d.SalesLinesHash).HasMaxLength(100);
                entity.Property(d => d.SalesFetchedBy).HasMaxLength(100);
                entity.Property(d => d.ComputedBy).HasMaxLength(100);
                entity.Property(d => d.ClosedBy).HasMaxLength(100);
                entity.Property(d => d.ReopenedBy).HasMaxLength(100);
                // حواله‌ی مرحله‌ای (migration ConsumptionVarianceIssuanceStages): ستون‌های nullable تازه
                entity.Property(d => d.SalesLinesFrozenBy).HasMaxLength(100);
                entity.Property(d => d.ComputedStagesHash).HasMaxLength(100);

                entity.HasMany(d => d.Lines)
                      .WithOne()
                      .HasForeignKey(l => l.ConsumptionVarianceDayId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ConsumptionVarianceLine>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.HasIndex(l => new { l.ConsumptionVarianceDayId, l.ItemId }).IsUnique();
                entity.Property(l => l.ItemName).HasMaxLength(300);
                entity.Property(l => l.UnitTitle).HasMaxLength(100);
                entity.Property(l => l.OpeningQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.ReceiptsQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.IssuancesQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.SalesQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.ComputedClosingQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.CountedQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.VarianceQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.UnitPrice).HasColumnType("decimal(18,2)");
                entity.Property(l => l.VarianceAmount).HasColumnType("decimal(18,2)");
                // حواله‌ی مرحله‌ای (migration ConsumptionVarianceIssuanceStages): ستون‌های nullable تازه
                entity.Property(l => l.RequiredSalesQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.IssuedSalesQty).HasColumnType("decimal(18,4)");
                entity.Property(l => l.NotIssuedQty).HasColumnType("decimal(18,4)");
                // مبنای ERP (migration ConsumptionVarianceErpStockBasis): موجودی زنده‌ی ERP لحظه‌ی محاسبه
                entity.Property(l => l.ErpClosingQty).HasColumnType("decimal(18,3)");
            });

            // «انحراف مصرف روزانه»: مرحله‌های حواله‌ی فروش (یکتا روی روز + مرحله) و «بستن بدون حواله» (۲۰۲۶-۱۱-۲۳)
            modelBuilder.Entity<ConsumptionVarianceIssuance>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.HasIndex(i => new { i.ConsumptionVarianceDayId, i.StageNo }).IsUnique();
                entity.Property(i => i.ReferenceNo).HasMaxLength(500);
                entity.Property(i => i.LinesHash).HasMaxLength(100);
                entity.Property(i => i.CreatedBy).HasMaxLength(100);
                entity.Property(i => i.AcceptedBy).HasMaxLength(100);
                entity.HasOne<ConsumptionVarianceDay>().WithMany().HasForeignKey(i => i.ConsumptionVarianceDayId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ConsumptionVarianceItemClosure>(entity =>
            {
                entity.HasKey(c => c.Id);
                entity.HasIndex(c => new { c.ConsumptionVarianceDayId, c.ItemId });
                entity.Property(c => c.ItemName).HasMaxLength(300);
                entity.Property(c => c.UnitTitle).HasMaxLength(100);
                entity.Property(c => c.ClosedQty).HasColumnType("decimal(18,4)");
                entity.Property(c => c.Reason).HasMaxLength(500);
                entity.Property(c => c.ClosedBy).HasMaxLength(100);
                entity.Property(c => c.UndoneBy).HasMaxLength(100);
                entity.HasOne<ConsumptionVarianceDay>().WithMany().HasForeignKey(c => c.ConsumptionVarianceDayId).OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}
