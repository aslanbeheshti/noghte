using NSShemroonPricingApp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace NSShemroonPricingApp.Infrastructure.Persistence
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<AppUser> AppUsers => Set<AppUser>();
        public DbSet<UserSession> UserSessions => Set<UserSession>();
        public DbSet<AppSetting> AppSettings => Set<AppSetting>();
        public DbSet<PriceSnapshot> PriceSnapshots => Set<PriceSnapshot>();
        public DbSet<PriceSnapshotItem> PriceSnapshotItems => Set<PriceSnapshotItem>();
        public DbSet<OpeningBalance> OpeningBalances => Set<OpeningBalance>();
        public DbSet<PurchaseInvoiceCache> PurchaseInvoiceCaches => Set<PurchaseInvoiceCache>();
        public DbSet<PurchaseInvoiceCacheLine> PurchaseInvoiceCacheLines => Set<PurchaseInvoiceCacheLine>();
        public DbSet<Branch> Branches => Set<Branch>();
        public DbSet<Invoice> Invoices => Set<Invoice>();
        public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
        public DbSet<SepidzDailySale> SepidzDailySales => Set<SepidzDailySale>();
        public DbSet<SepidzBranchMap> SepidzBranchMaps => Set<SepidzBranchMap>();
        public DbSet<ManualItemPrice> ManualItemPrices => Set<ManualItemPrice>();
        public DbSet<HifoRun> HifoRuns => Set<HifoRun>();
        public DbSet<HifoRunItem> HifoRunItems => Set<HifoRunItem>();
        public DbSet<SepidzItemSale> SepidzItemSales => Set<SepidzItemSale>();
        public DbSet<SepidzItemMap> SepidzItemMaps => Set<SepidzItemMap>();
        public DbSet<SepidzItemChannelSale> SepidzItemChannelSales => Set<SepidzItemChannelSale>();
        public DbSet<HifoBrand> HifoBrands => Set<HifoBrand>();
        public DbSet<HifoMenu> HifoMenus => Set<HifoMenu>();
        public DbSet<HifoMenuAssignment> HifoMenuAssignments => Set<HifoMenuAssignment>();
        public DbSet<InvoicePeriodApproval> InvoicePeriodApprovals => Set<InvoicePeriodApproval>();
        public DbSet<InvoicePeriodApprovalLog> InvoicePeriodApprovalLogs => Set<InvoicePeriodApprovalLog>();
        public DbSet<ConsolidatedInvoice> ConsolidatedInvoices => Set<ConsolidatedInvoice>();
        public DbSet<ConsolidatedInvoiceLine> ConsolidatedInvoiceLines => Set<ConsolidatedInvoiceLine>();
        public DbSet<ConsolidatedInvoiceMember> ConsolidatedInvoiceMembers => Set<ConsolidatedInvoiceMember>();
        public DbSet<ErpStatusReport> ErpStatusReports => Set<ErpStatusReport>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // «گزارش وضعیت ERP»: یک ردیف برای هر دوره (افزودنی)
            modelBuilder.Entity<ErpStatusReport>(entity =>
            {
                entity.HasKey(r => r.Id);
                entity.HasIndex(r => new { r.PeriodType, r.PeriodFrom, r.PeriodTo }).IsUnique();
                entity.Property(r => r.PeriodType).HasMaxLength(10).IsRequired();
                entity.Property(r => r.Status).HasMaxLength(10).IsRequired();
                entity.Property(r => r.ComputedBy).HasMaxLength(100);
                entity.Property(r => r.StartedBy).HasMaxLength(100);
                entity.Property(r => r.Error).HasMaxLength(1000);
                entity.ToTable(t =>
                {
                    t.HasCheckConstraint("CK_ErpStatusReports_PeriodType", "[PeriodType] IN ('month', 'range')");
                    t.HasCheckConstraint("CK_ErpStatusReports_Status", "[Status] IN ('running', 'done', 'failed')");
                });
            });

            modelBuilder.Entity<AppUser>(entity =>
            {
                entity.HasKey(u => u.Id);
                entity.HasIndex(u => u.Username).IsUnique();
                entity.Property(u => u.Username).HasMaxLength(100).IsRequired();
                entity.Property(u => u.DisplayName).HasMaxLength(200);
                entity.Property(u => u.PasswordHash).HasMaxLength(200).IsRequired();
                entity.Property(u => u.PricingRole).HasMaxLength(20);            });

            modelBuilder.Entity<UserSession>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.HasIndex(s => s.Token).IsUnique();
                entity.Property(s => s.Token).HasMaxLength(200).IsRequired();
                entity.Property(s => s.Module).HasMaxLength(20).IsRequired().HasDefaultValue(AppModules.Pricing);
                entity.HasOne<AppUser>().WithMany().HasForeignKey(s => s.AppUserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AppSetting>(entity =>
            {
                entity.HasKey(s => s.Key);
                entity.Property(s => s.Key).HasMaxLength(100);
                entity.Property(s => s.UpdatedBy).HasMaxLength(100);
            });

            modelBuilder.Entity<PriceSnapshot>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.HasIndex(s => s.PriceDate).IsUnique();
                entity.Property(s => s.PeriodTitle).HasMaxLength(200);
                entity.Property(s => s.FacilityTitle).HasMaxLength(200);
                entity.Property(s => s.MultiVariantRule).HasMaxLength(10);
                entity.Property(s => s.Source).HasMaxLength(20).IsRequired();
                entity.Property(s => s.CreatedBy).HasMaxLength(100);
                entity.HasMany(s => s.Items).WithOne().HasForeignKey(i => i.PriceSnapshotId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<PriceSnapshotItem>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.HasIndex(i => new { i.PriceSnapshotId, i.PfaId }).IsUnique();
                entity.HasIndex(i => i.PfaId);
                entity.Property(i => i.Code).HasMaxLength(100);
                entity.Property(i => i.Title).HasMaxLength(300);
                entity.Property(i => i.Kind).HasMaxLength(10);
                entity.Property(i => i.Unit).HasMaxLength(100);
                entity.Property(i => i.LastPrice).HasPrecision(18, 2);
                entity.Property(i => i.AvgPrice).HasPrecision(18, 2);
                entity.Property(i => i.Waste).HasPrecision(18, 2);
                entity.Property(i => i.Overhead).HasPrecision(18, 2);
                entity.Property(i => i.Labor).HasPrecision(18, 2);
            });

            modelBuilder.Entity<OpeningBalance>(entity =>
            {
                entity.HasKey(o => o.Id);
                entity.HasIndex(o => new { o.FacilityId, o.PfaId }).IsUnique();
                entity.Property(o => o.ProductCode).HasMaxLength(100);
                entity.Property(o => o.ProductTitle).HasMaxLength(300);
                entity.Property(o => o.Fee).HasPrecision(18, 2);
                entity.Property(o => o.ImportedBy).HasMaxLength(100);
            });

            modelBuilder.Entity<PurchaseInvoiceCache>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.Property(i => i.Id).ValueGeneratedNever();
                entity.Property(i => i.Signature).HasMaxLength(300);
                entity.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.PurchaseInvoiceCacheId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<PurchaseInvoiceCacheLine>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.HasIndex(l => l.PfaId);
                entity.Property(l => l.Qty).HasPrecision(18, 6);
                entity.Property(l => l.Fee).HasPrecision(18, 4);
            });

            modelBuilder.Entity<Branch>(entity =>
            {
                entity.HasKey(b => b.Id);
                entity.Property(b => b.Title).HasMaxLength(200).IsRequired();
                // هر انبار ERP حداکثر یک‌بار به‌عنوان شعبه
                entity.HasIndex(b => b.ErpFacilityId).IsUnique().HasFilter("[ErpFacilityId] IS NOT NULL");
            });

            modelBuilder.Entity<Invoice>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.HasIndex(i => i.Number).IsUnique();
                entity.HasIndex(i => i.SendDate);
                entity.HasIndex(i => i.BranchId);
                entity.Property(i => i.Number).HasMaxLength(20).IsRequired();
                entity.Property(i => i.BranchTitle).HasMaxLength(200);
                entity.Property(i => i.Method).HasMaxLength(10).IsRequired();
                entity.Property(i => i.Note).HasMaxLength(1000);
                entity.Property(i => i.Total).HasPrecision(18, 2);
                entity.Property(i => i.Status).HasMaxLength(20).IsRequired();
                entity.Property(i => i.CreatedBy).HasMaxLength(100);
                entity.Property(i => i.CancelledBy).HasMaxLength(100);
                entity.Property(i => i.CancelReason).HasMaxLength(500);
                entity.Property(i => i.Source).HasMaxLength(20).IsRequired().HasDefaultValue(InvoiceSources.Manual);
                // goods / staff_meal؛ فاکتورهای قبلی = goods
                entity.Property(i => i.Kind).HasMaxLength(20).IsRequired().HasDefaultValue(InvoiceKinds.Goods);
                entity.Property(i => i.ErpReferenceNo).HasMaxLength(100);
                entity.Property(i => i.PriceWarning).HasMaxLength(500);
                entity.Property(i => i.ErpStatusDrift).HasMaxLength(200);
                entity.HasIndex(i => i.ErpSourceFacilityId);
                // هر حواله‌ی ERP حداکثر یک فاکتور فعال (اجرای دوباره‌ی شبانه/دستی تکرار نمی‌سازد؛ باطل‌شده دوباره صادر می‌شود)
                entity.HasIndex(i => i.ErpIssuanceId).IsUnique()
                    .HasFilter("[ErpIssuanceId] IS NOT NULL AND [Status] = 'Active'")
                    .HasDatabaseName("IX_Invoices_ErpIssuanceId_Active");
                // شعبه حذف نمی‌شود (غیرفعال می‌شود)؛ PriceSnapshotId عمداً کلید خارجی ندارد
                entity.HasOne<Branch>().WithMany().HasForeignKey(i => i.BranchId).OnDelete(DeleteBehavior.Restrict);
                entity.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<InvoiceLine>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.Property(l => l.Code).HasMaxLength(100);
                entity.Property(l => l.Title).HasMaxLength(300);
                entity.Property(l => l.Kind).HasMaxLength(10);
                entity.Property(l => l.Unit).HasMaxLength(100);
                entity.Property(l => l.Qty).HasPrecision(18, 3);
                entity.Property(l => l.UnitPrice).HasPrecision(18, 2);
                entity.Property(l => l.BaseUnitPrice).HasPrecision(18, 2);
                entity.Property(l => l.MarkupPct).HasPrecision(9, 3);
                entity.Property(l => l.LineTotal).HasPrecision(18, 2);
                entity.Property(l => l.StockAtIssue).HasPrecision(18, 3);
                entity.Property(l => l.PriceSource).HasMaxLength(20);
            });

            // «فاکتور تجمیعی»: سند جدا (افزودنی)؛ Invoices دست نمی‌خورد و گزارش‌ها این جدول‌ها را نمی‌خوانند
            modelBuilder.Entity<ConsolidatedInvoice>(entity =>
            {
                entity.HasKey(c => c.Id);
                entity.HasIndex(c => c.Number).IsUnique();
                entity.HasIndex(c => new { c.BranchId, c.PeriodFrom });
                entity.Property(c => c.Number).HasMaxLength(20).IsRequired();
                entity.Property(c => c.BranchTitle).HasMaxLength(200);
                entity.Property(c => c.Kind).HasMaxLength(20).IsRequired();
                entity.Property(c => c.PeriodType).HasMaxLength(10).IsRequired();
                entity.Property(c => c.Total).HasPrecision(18, 2);
                entity.Property(c => c.Status).HasMaxLength(20).IsRequired();
                entity.Property(c => c.CreatedBy).HasMaxLength(100);
                entity.Property(c => c.CancelledBy).HasMaxLength(100);
                entity.Property(c => c.CancelReason).HasMaxLength(500);
                entity.HasOne<Branch>().WithMany().HasForeignKey(c => c.BranchId).OnDelete(DeleteBehavior.Restrict);
                entity.HasMany(c => c.Lines).WithOne().HasForeignKey(l => l.ConsolidatedInvoiceId).OnDelete(DeleteBehavior.Cascade);
                entity.HasMany(c => c.Members).WithOne().HasForeignKey(m => m.ConsolidatedInvoiceId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ConsolidatedInvoiceLine>(entity =>
            {
                entity.HasKey(l => l.Id);
                entity.Property(l => l.Code).HasMaxLength(100);
                entity.Property(l => l.Title).HasMaxLength(300);
                entity.Property(l => l.Kind).HasMaxLength(10);
                entity.Property(l => l.Unit).HasMaxLength(100);
                entity.Property(l => l.Qty).HasPrecision(18, 3);
                entity.Property(l => l.UnitPrice).HasPrecision(18, 2);
                entity.Property(l => l.LineTotal).HasPrecision(18, 2);
                entity.Property(l => l.BaseUnitPrice).HasPrecision(18, 2);
                entity.Property(l => l.MarkupPct).HasPrecision(9, 3);
            });

            modelBuilder.Entity<ConsolidatedInvoiceMember>(entity =>
            {
                entity.HasKey(m => m.Id);
                entity.Property(m => m.InvoiceNumber).HasMaxLength(20);
                entity.Property(m => m.InvoiceTotal).HasPrecision(18, 2);
                entity.Property(m => m.ErpReferenceNo).HasMaxLength(100);
                entity.Property(m => m.PeriodType).IsRequired().HasMaxLength(10);
                // فقط day/week/month (مقدار خالی از ایندکس یکتای هر نوع عبور می‌کرد)
                entity.ToTable(t => t.HasCheckConstraint("CK_ConsolidatedInvoiceMembers_PeriodType", "[PeriodType] IN ('day', 'week', 'month')"));
                // هر فاکتور حداکثر در یک فاکتور تجمیعیِ فعال از هر نوع دوره (روزانه/هفتگی/ماهانه؛ دو صدور هم‌زمانِ هم‌نوع: دومی 409)؛
                // بعد از ابطال تجمیعی دوباره آزاد است. جایگزین IX_ConsolidatedInvoiceMembers_InvoiceId_Active (مایگریشن ConsolidatedMemberPeriodType)
                entity.HasIndex(m => new { m.InvoiceId, m.PeriodType }).IsUnique()
                    .HasFilter("[IsActive] = 1")
                    .HasDatabaseName("IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active");
                entity.HasIndex(m => m.ConsolidatedInvoiceId);
                entity.HasOne<Invoice>().WithMany().HasForeignKey(m => m.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            });

            // «قیمت دستی» کالا: فقط افزودنی؛ تغییر = ردیف جدید، حذف = غیرفعال (بدون کلید خارجی)
            modelBuilder.Entity<ManualItemPrice>(entity =>
            {
                entity.HasKey(m => m.Id);
                entity.HasIndex(m => new { m.PfaId, m.EffectiveFrom });
                entity.Property(m => m.Code).HasMaxLength(100);
                entity.Property(m => m.Title).HasMaxLength(300);
                entity.Property(m => m.Unit).HasMaxLength(100);
                entity.Property(m => m.UnitPrice).HasPrecision(18, 2);
                entity.Property(m => m.Note).HasMaxLength(500);
                entity.Property(m => m.CreatedBy).HasMaxLength(100);
                entity.Property(m => m.DeactivatedBy).HasMaxLength(100);
            });

            // ماژول «بهای تمام‌شده HIFO»: جدول‌های خودش (افزودنی؛ به snapshot و فاکتورها وصل نیست)
            modelBuilder.Entity<HifoRun>(entity =>
            {
                entity.HasKey(r => r.Id);
                entity.HasIndex(r => r.RunDate).IsUnique();
                entity.Property(r => r.PeriodTitle).HasMaxLength(200);
                entity.Property(r => r.FacilityTitle).HasMaxLength(200);
                entity.Property(r => r.MultiVariantRule).HasMaxLength(10);
                entity.Property(r => r.SavedBy).HasMaxLength(100);
                entity.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.HifoRunId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<HifoRunItem>(entity =>
            {
                entity.HasKey(i => i.Id);
                entity.HasIndex(i => new { i.HifoRunId, i.PfaId }).IsUnique();
                entity.Property(i => i.Code).HasMaxLength(100);
                entity.Property(i => i.Title).HasMaxLength(300);
                entity.Property(i => i.Kind).HasMaxLength(10);
                entity.Property(i => i.Unit).HasMaxLength(100);
                entity.Property(i => i.LastPrice).HasPrecision(18, 2);
                entity.Property(i => i.AvgPrice).HasPrecision(18, 2);
                entity.Property(i => i.Last3Price).HasPrecision(18, 2);
                entity.Property(i => i.HifoPrice).HasPrecision(18, 2);
                entity.Property(i => i.HifoSource).HasMaxLength(10);
            });

            // فروش روزانه‌ی شعب از سپیدز (فقط خواندن از سپیدز)
            modelBuilder.Entity<SepidzDailySale>(entity =>
            {
                entity.HasKey(s => s.Id);
                // هر روز × شعبه‌ی سپیدز یک ردیف؛ دریافت دوباره = به‌روزرسانی
                entity.HasIndex(s => new { s.SaleDate, s.SepidzBranchId }).IsUnique();
                entity.HasIndex(s => new { s.BranchId, s.SaleDate });
                entity.Property(s => s.SepidzBranchTitle).HasMaxLength(200);
                entity.Property(s => s.PayableTotal).HasPrecision(18, 2);
                entity.Property(s => s.TotalTax).HasPrecision(18, 2);
                entity.Property(s => s.TotalShippingCost).HasPrecision(18, 2);
                entity.Property(s => s.TotalDiscount).HasPrecision(18, 2);
                entity.Property(s => s.TotalDebit).HasPrecision(18, 2);
                // فروش خالص = جمع قابل پرداخت − مالیات − کرایه
                entity.Property(s => s.NetSales).HasPrecision(18, 2)
                    .HasComputedColumnSql(SepidzDailySale.NetSalesSql, stored: true);
                entity.Property(s => s.FetchedBy).HasMaxLength(100);
                entity.HasOne<Branch>().WithMany().HasForeignKey(s => s.BranchId).OnDelete(DeleteBehavior.Restrict);
            });

            // فروش کالا به کالای سپیدز (فقط خواندن از سپیدز) و اتصال کالای سپیدز → PFA؛ برای «فودکاست ٪» ماژول HIFO
            modelBuilder.Entity<SepidzItemSale>(entity =>
            {
                entity.HasKey(s => s.Id);
                // هر روز × شعبه‌ی سپیدز × کالا یک ردیف؛ دریافت دوباره = به‌روزرسانی
                entity.HasIndex(s => new { s.SaleDate, s.SepidzBranchId, s.ItemNumber }).IsUnique();
                entity.HasIndex(s => new { s.ItemNumber, s.SaleDate });
                entity.Property(s => s.ItemTitle).HasMaxLength(200);
                entity.Property(s => s.GoodsCode).HasMaxLength(50);
                entity.Property(s => s.Quantity).HasPrecision(18, 3);
                entity.Property(s => s.GrossTotal).HasPrecision(18, 2);
                entity.Property(s => s.TotalDiscount).HasPrecision(18, 2);
                entity.Property(s => s.TotalTax).HasPrecision(18, 2);
                entity.Property(s => s.TotalService).HasPrecision(18, 2);
                entity.Property(s => s.NetSales).HasPrecision(18, 2);
                entity.Property(s => s.FetchedBy).HasMaxLength(100);
            });

            // فروش کالای سپیدز به تفکیک روش فروش (کانال)، از «مرور فروش» (فاز A هزینه‌ی کانال؛ افزودنی، جدا از SepidzItemSales)
            modelBuilder.Entity<SepidzItemChannelSale>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.HasIndex(s => new { s.SaleDate, s.SepidzBranchId, s.ItemNumber, s.SaleMethodTitle }).IsUnique();
                entity.HasIndex(s => new { s.SaleMethodTitle, s.SaleDate });
                entity.Property(s => s.ItemTitle).HasMaxLength(200);
                entity.Property(s => s.GoodsCode).HasMaxLength(50);
                entity.Property(s => s.SaleMethodTitle).HasMaxLength(100).IsRequired();
                entity.Property(s => s.Quantity).HasPrecision(18, 3);
                entity.Property(s => s.GrossTotal).HasPrecision(18, 2);
                entity.Property(s => s.TotalDiscount).HasPrecision(18, 2);
                entity.Property(s => s.TotalTax).HasPrecision(18, 2);
                entity.Property(s => s.TotalService).HasPrecision(18, 2);
                entity.Property(s => s.NetSales).HasPrecision(18, 2);
                entity.Property(s => s.FetchedBy).HasMaxLength(100);
            });

            modelBuilder.Entity<SepidzItemMap>(entity =>
            {
                entity.HasKey(m => m.ItemNumber);
                entity.Property(m => m.ItemNumber).ValueGeneratedNever();
                entity.HasIndex(m => m.PfaId);
                entity.Property(m => m.ItemTitle).HasMaxLength(200);
                entity.Property(m => m.GoodsCode).HasMaxLength(50);
                entity.Property(m => m.PfaCode).HasMaxLength(100);
                entity.Property(m => m.PfaTitle).HasMaxLength(300);
                entity.Property(m => m.Source).HasMaxLength(20).IsRequired();
                entity.Property(m => m.UpdatedBy).HasMaxLength(100);
            });

            // تب «برند و منو» ماژول HIFO: برند → منو → تخصیص غذا با تاریخ اعتبار (افزودنی)
            modelBuilder.Entity<HifoBrand>(entity =>
            {
                entity.HasKey(b => b.Id);
                entity.HasIndex(b => b.Title).IsUnique();
                entity.Property(b => b.Title).HasMaxLength(200).IsRequired();
                entity.Property(b => b.FoodCostRedlinePct).HasPrecision(5, 2);
                entity.Property(b => b.CreatedBy).HasMaxLength(100);
                entity.Property(b => b.UpdatedBy).HasMaxLength(100);
            });

            modelBuilder.Entity<HifoMenu>(entity =>
            {
                entity.HasKey(m => m.Id);
                entity.HasIndex(m => new { m.BrandId, m.Title }).IsUnique();
                entity.Property(m => m.Title).HasMaxLength(200).IsRequired();
                entity.Property(m => m.CreatedBy).HasMaxLength(100);
                entity.Property(m => m.UpdatedBy).HasMaxLength(100);
                entity.HasOne<HifoBrand>().WithMany().HasForeignKey(m => m.BrandId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<HifoMenuAssignment>(entity =>
            {
                entity.HasKey(a => a.Id);
                // هر غذا در هر تاریخ اعتبار یک ردیف؛ جابه‌جایی در همان تاریخ جایگزین می‌شود
                entity.HasIndex(a => new { a.PfaId, a.EffectiveFrom }).IsUnique();
                entity.HasIndex(a => a.MenuId);
                entity.Property(a => a.CreatedBy).HasMaxLength(100);
                entity.HasOne<HifoMenu>().WithMany().HasForeignKey(a => a.MenuId).OnDelete(DeleteBehavior.Restrict);
            });

            // «تأیید نهایی فاکتورها»: هر شعبه × ماه شمسی یک ردیف
            modelBuilder.Entity<InvoicePeriodApproval>(entity =>
            {
                entity.HasKey(a => a.Id);
                entity.HasIndex(a => new { a.BranchId, a.JalaliYear, a.JalaliMonth }).IsUnique();
                entity.Property(a => a.ApprovedBy).HasMaxLength(100).IsRequired();
                entity.Property(a => a.ApprovedNetSales).HasPrecision(18, 2);
                entity.Property(a => a.ApprovedShippedGoods).HasPrecision(18, 2);
                entity.Property(a => a.ApprovedShippedStaffMeal).HasPrecision(18, 2);
                entity.HasOne<Branch>().WithMany().HasForeignKey(a => a.BranchId).OnDelete(DeleteBehavior.Restrict);
            });

            // سابقه‌ی تأیید/لغو تأیید نهایی (هرگز حذف نمی‌شود)
            modelBuilder.Entity<InvoicePeriodApprovalLog>(entity =>
            {
                entity.HasKey(a => a.Id);
                entity.HasIndex(a => new { a.BranchId, a.JalaliYear, a.JalaliMonth });
                entity.Property(a => a.Action).HasMaxLength(20).IsRequired();
                entity.Property(a => a.By).HasMaxLength(100).IsRequired();
                entity.Property(a => a.NetSales).HasPrecision(18, 2);
                entity.Property(a => a.ShippedGoods).HasPrecision(18, 2);
                entity.Property(a => a.ShippedStaffMeal).HasPrecision(18, 2);
                entity.HasOne<Branch>().WithMany().HasForeignKey(a => a.BranchId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<SepidzBranchMap>(entity =>
            {
                entity.HasKey(m => m.SepidzBranchId);
                entity.Property(m => m.SepidzBranchId).ValueGeneratedNever();
                entity.Property(m => m.SepidzTitle).HasMaxLength(200);
                entity.Property(m => m.Source).HasMaxLength(20).IsRequired();
                entity.Property(m => m.UpdatedBy).HasMaxLength(100);
                entity.HasOne<Branch>().WithMany().HasForeignKey(m => m.BranchId).OnDelete(DeleteBehavior.Restrict);
            });
        }
    }
}
