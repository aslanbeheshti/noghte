using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class ConsumptionVarianceIssuanceStages : Migration
    {
        /// <summary>
        /// کپی افزودنی (۲۰۲۶-۱۱-۲۳): هر روزی که حواله‌ی فروش تکِ قدیمی دارد (SalesIssuanceStatus ≠ None) مرحله‌ی ۱ می‌شود، با همان
        /// وضعیت، شناسه‌ی ERP، شماره‌ی سند، ردیف‌ها، هش و زمان‌ها. فیلدهای روز دست نمی‌خورند (خلاصه می‌مانند). تکرار بی‌اثر است (NOT EXISTS).
        /// همان نگاشت ConsumptionVarianceService.LegacyStage (تست روی SQLite با حذف پیشوند [branch].).
        /// </summary>
        public const string LegacyStageCopySql = @"INSERT INTO [branch].[ConsumptionVarianceIssuances]
    ([ConsumptionVarianceDayId], [StageNo], [Status], [ErpId], [ReferenceNo], [LinesJson], [LinesHash],
     [CreatedAt], [CreatedByUserId], [CreatedBy], [UpdatedAt], [AcceptedAt], [AcceptedByUserId], [AcceptedBy])
SELECT d.[Id], 1, d.[SalesIssuanceStatus], d.[SalesIssuanceErpId], d.[SalesIssuanceReferenceNo], d.[SalesLinesJson], d.[SalesLinesHash],
       COALESCE(d.[SalesIssuanceUpdatedAt], d.[CreatedAt]), d.[SalesIssuanceByUserId], NULL,
       COALESCE(d.[SalesIssuanceUpdatedAt], d.[UpdatedAt]), d.[SalesIssuanceAt],
       CASE WHEN d.[SalesIssuanceStatus] = 4 THEN d.[SalesIssuanceByUserId] ELSE NULL END, NULL
FROM [branch].[ConsumptionVarianceDays] d
WHERE d.[SalesIssuanceStatus] <> 0
  AND NOT EXISTS (SELECT 1 FROM [branch].[ConsumptionVarianceIssuances] i WHERE i.[ConsumptionVarianceDayId] = d.[Id]);";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "IssuedSalesQty",
                schema: "branch",
                table: "ConsumptionVarianceLines",
                type: "decimal(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NotIssuedQty",
                schema: "branch",
                table: "ConsumptionVarianceLines",
                type: "decimal(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RequiredSalesQty",
                schema: "branch",
                table: "ConsumptionVarianceLines",
                type: "decimal(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComputedStagesHash",
                schema: "branch",
                table: "ConsumptionVarianceDays",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SalesLinesFrozenAt",
                schema: "branch",
                table: "ConsumptionVarianceDays",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalesLinesFrozenBy",
                schema: "branch",
                table: "ConsumptionVarianceDays",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ConsumptionVarianceIssuances",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConsumptionVarianceDayId = table.Column<int>(type: "int", nullable: false),
                    StageNo = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ErpId = table.Column<int>(type: "int", nullable: true),
                    ReferenceNo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    LinesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LinesHash = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AcceptedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AcceptedByUserId = table.Column<int>(type: "int", nullable: true),
                    AcceptedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumptionVarianceIssuances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConsumptionVarianceIssuances_ConsumptionVarianceDays_ConsumptionVarianceDayId",
                        column: x => x.ConsumptionVarianceDayId,
                        principalSchema: "branch",
                        principalTable: "ConsumptionVarianceDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConsumptionVarianceItemClosures",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConsumptionVarianceDayId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    UnitTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ClosedQty = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ClosedByUserId = table.Column<int>(type: "int", nullable: true),
                    ClosedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Undone = table.Column<bool>(type: "bit", nullable: false),
                    UndoneAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UndoneByUserId = table.Column<int>(type: "int", nullable: true),
                    UndoneBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumptionVarianceItemClosures", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConsumptionVarianceItemClosures_ConsumptionVarianceDays_ConsumptionVarianceDayId",
                        column: x => x.ConsumptionVarianceDayId,
                        principalSchema: "branch",
                        principalTable: "ConsumptionVarianceDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionVarianceIssuances_ConsumptionVarianceDayId_StageNo",
                schema: "branch",
                table: "ConsumptionVarianceIssuances",
                columns: new[] { "ConsumptionVarianceDayId", "StageNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionVarianceItemClosures_ConsumptionVarianceDayId_ItemId",
                schema: "branch",
                table: "ConsumptionVarianceItemClosures",
                columns: new[] { "ConsumptionVarianceDayId", "ItemId" });

            // روزهای قدیمی با یک حواله‌ی فروش = مرحله‌ی ۱
            migrationBuilder.Sql(LegacyStageCopySql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConsumptionVarianceIssuances",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "ConsumptionVarianceItemClosures",
                schema: "branch");

            migrationBuilder.DropColumn(
                name: "IssuedSalesQty",
                schema: "branch",
                table: "ConsumptionVarianceLines");

            migrationBuilder.DropColumn(
                name: "NotIssuedQty",
                schema: "branch",
                table: "ConsumptionVarianceLines");

            migrationBuilder.DropColumn(
                name: "RequiredSalesQty",
                schema: "branch",
                table: "ConsumptionVarianceLines");

            migrationBuilder.DropColumn(
                name: "ComputedStagesHash",
                schema: "branch",
                table: "ConsumptionVarianceDays");

            migrationBuilder.DropColumn(
                name: "SalesLinesFrozenAt",
                schema: "branch",
                table: "ConsumptionVarianceDays");

            migrationBuilder.DropColumn(
                name: "SalesLinesFrozenBy",
                schema: "branch",
                table: "ConsumptionVarianceDays");
        }
    }
}
