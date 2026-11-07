using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <summary>
    /// خط پایه‌ی ماژول شعبه در دیتابیس واحد (schema "branch"، تاریخچه‌ی مایگریشن جدا: [branch].[__EFMigrationsHistory]).
    /// مایگریشن‌های قدیمی اپ شعبه کنار گذاشته شدند (داده‌ی واقعی نداشت). باید بعد از مایگریشن‌های AppDbContext اجرا شود.
    /// </summary>
    public partial class Branch_Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "branch");

            migrationBuilder.CreateTable(
                name: "BranchProfiles",
                schema: "branch",
                columns: table => new
                {
                    AppUserId = table.Column<int>(type: "int", nullable: false),
                    BranchRole = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    FacilityName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ErpUsername = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ErpPasswordEncrypted = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    HasAllFacilityAccess = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BranchProfiles", x => x.AppUserId);
                });

            migrationBuilder.CreateTable(
                name: "DailyInventoryLedgerEntries",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    UnitTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: true),
                    CategoryTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    ProductTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    LedgerDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OpeningQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ReceiptsQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ConsumptionQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IssuancesQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ClosingQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ActualClosingQty = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    VarianceQty = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    OpeningSourcedFromSnapshotAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReconciledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CalculatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyInventoryLedgerEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DayClosureRecords",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    LedgerDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsClosed = table.Column<bool>(type: "bit", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClosedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReopenedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReopenedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayClosureRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InventoryCountEntries",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    WorkingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    CountedQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IsConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryCountEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MonthlyConfirmationLogs",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    WorkingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ReferenceNo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ItemCount = table.Column<int>(type: "int", nullable: false),
                    ConfirmedByUserId = table.Column<int>(type: "int", nullable: true),
                    ConfirmedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonthlyConfirmationLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MonthlyCountEntries",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    WorkingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    CountedQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IsConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonthlyCountEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MrpCalculations",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    WorkingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    IssuanceReferenceNo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IssuanceMode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MrpCalculations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RequirementCalculations",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    WorkingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    IssuanceReferenceNo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IssuanceMode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequirementCalculations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SafetyStockItems",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    MinimumQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SafetyStockItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesActualEntries",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    SaleDate = table.Column<DateOnly>(type: "date", nullable: false),
                    QtySold = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    UnitTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: true),
                    CategoryTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    ProductTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesActualEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesConsumptionEntries",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    UnitTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: true),
                    CategoryTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    ProductTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ConsumptionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ConsumedQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IsSemiFinishedException = table.Column<bool>(type: "bit", nullable: false),
                    CalculatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesConsumptionEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesForecastEntries",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ForecastDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesForecastEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdminFacilityAccesses",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AppUserId = table.Column<int>(type: "int", nullable: false),
                    FacilityId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminFacilityAccesses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminFacilityAccesses_BranchProfiles_AppUserId",
                        column: x => x.AppUserId,
                        principalSchema: "branch",
                        principalTable: "BranchProfiles",
                        principalColumn: "AppUserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MrpCalculationItems",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MrpCalculationId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    SafetyStockQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    OnHandQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ShortageQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MrpCalculationItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MrpCalculationItems_MrpCalculations_MrpCalculationId",
                        column: x => x.MrpCalculationId,
                        principalSchema: "branch",
                        principalTable: "MrpCalculations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RequirementCalculationItems",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequirementCalculationId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    RequiredQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    OnHandQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ShortageQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IncludedInIssuance = table.Column<bool>(type: "bit", nullable: false),
                    IsSemiFinishedItem = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequirementCalculationItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RequirementCalculationItems_RequirementCalculations_RequirementCalculationId",
                        column: x => x.RequirementCalculationId,
                        principalSchema: "branch",
                        principalTable: "RequirementCalculations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminFacilityAccesses_AppUserId_FacilityId",
                schema: "branch",
                table: "AdminFacilityAccesses",
                columns: new[] { "AppUserId", "FacilityId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BranchProfiles_FacilityId",
                schema: "branch",
                table: "BranchProfiles",
                column: "FacilityId");

            migrationBuilder.CreateIndex(
                name: "IX_DailyInventoryLedgerEntries_FacilityId_ItemId_LedgerDate",
                schema: "branch",
                table: "DailyInventoryLedgerEntries",
                columns: new[] { "FacilityId", "ItemId", "LedgerDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DayClosureRecords_FacilityId_LedgerDate",
                schema: "branch",
                table: "DayClosureRecords",
                columns: new[] { "FacilityId", "LedgerDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryCountEntries_FacilityId_WorkingDate_ItemId",
                schema: "branch",
                table: "InventoryCountEntries",
                columns: new[] { "FacilityId", "WorkingDate", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyCountEntries_FacilityId_WorkingDate_ItemId",
                schema: "branch",
                table: "MonthlyCountEntries",
                columns: new[] { "FacilityId", "WorkingDate", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MrpCalculationItems_MrpCalculationId",
                schema: "branch",
                table: "MrpCalculationItems",
                column: "MrpCalculationId");

            migrationBuilder.CreateIndex(
                name: "IX_RequirementCalculationItems_RequirementCalculationId",
                schema: "branch",
                table: "RequirementCalculationItems",
                column: "RequirementCalculationId");

            migrationBuilder.CreateIndex(
                name: "IX_SafetyStockItems_FacilityId_ItemId",
                schema: "branch",
                table: "SafetyStockItems",
                columns: new[] { "FacilityId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesActualEntries_FacilityId_ItemId_SaleDate",
                schema: "branch",
                table: "SalesActualEntries",
                columns: new[] { "FacilityId", "ItemId", "SaleDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesConsumptionEntries_FacilityId_ItemId_ConsumptionDate",
                schema: "branch",
                table: "SalesConsumptionEntries",
                columns: new[] { "FacilityId", "ItemId", "ConsumptionDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesForecastEntries_FacilityId_ItemId_ForecastDate",
                schema: "branch",
                table: "SalesForecastEntries",
                columns: new[] { "FacilityId", "ItemId", "ForecastDate" },
                unique: true);

            // پروفایل شعبه به کاربر واحد (dbo.AppUsers) در schema دیگر وصل است؛ AppDbContext این کلید را نمی‌شناسد → SQL خام.
            // حذف کاربر → حذف پروفایل (و دسترسی‌های AdminFacilityAccess با cascade خودش).
            migrationBuilder.Sql(@"ALTER TABLE [branch].[BranchProfiles] WITH CHECK
    ADD CONSTRAINT [FK_BranchProfiles_AppUsers_AppUserId] FOREIGN KEY ([AppUserId]) REFERENCES [dbo].[AppUsers] ([Id]) ON DELETE CASCADE;");

            // ادمین‌های فعال قیمت‌گذاری = ادمین کل شعبه با دسترسی همه‌ی شعب (فقط اگر پروفایل ندارند).
            // ستون نقش بسته به ترتیب اجرای مایگریشن‌ها PricingRole (بعد از UnifiedIdentity) یا Role است.
            migrationBuilder.Sql(@"
DECLARE @col sysname = CASE WHEN COL_LENGTH('dbo.AppUsers', 'PricingRole') IS NOT NULL THEN N'PricingRole' ELSE N'Role' END;
DECLARE @sql nvarchar(max) = N'
INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
SELECT u.[Id], N''SuperAdmin'', 0, N''ادمین کل'', N'''', N'''', 1, 1, SYSUTCDATETIME()
FROM [dbo].[AppUsers] u
WHERE u.' + QUOTENAME(@col) + N' = N''Admin'' AND u.[IsActive] = 1
  AND NOT EXISTS (SELECT 1 FROM [branch].[BranchProfiles] p WHERE p.[AppUserId] = u.[Id]);';
EXEC sp_executesql @sql;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminFacilityAccesses",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "DailyInventoryLedgerEntries",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "DayClosureRecords",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "InventoryCountEntries",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "MonthlyConfirmationLogs",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "MonthlyCountEntries",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "MrpCalculationItems",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "RequirementCalculationItems",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "SafetyStockItems",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "SalesActualEntries",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "SalesConsumptionEntries",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "SalesForecastEntries",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "BranchProfiles",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "MrpCalculations",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "RequirementCalculations",
                schema: "branch");
        }
    }
}
