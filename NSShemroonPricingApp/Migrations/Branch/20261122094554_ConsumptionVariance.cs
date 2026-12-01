using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class ConsumptionVariance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanUseConsumptionVariance",
                schema: "branch",
                table: "BranchProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ConsumptionVarianceDays",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SalesIssuanceStatus = table.Column<int>(type: "int", nullable: false),
                    SalesIssuanceErpId = table.Column<int>(type: "int", nullable: true),
                    SalesIssuanceReferenceNo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SalesLinesHash = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SalesLinesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SalesIssuanceAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SalesIssuanceByUserId = table.Column<int>(type: "int", nullable: true),
                    SalesIssuanceUpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SalesFetchedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SalesFetchedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ComputedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ComputedByUserId = table.Column<int>(type: "int", nullable: true),
                    ComputedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CountedExists = table.Column<bool>(type: "bit", nullable: false),
                    WarningsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ComputedSalesStatus = table.Column<int>(type: "int", nullable: true),
                    ComputedCountRows = table.Column<int>(type: "int", nullable: false),
                    ComputedCountUpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SkippedJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClosedByUserId = table.Column<int>(type: "int", nullable: true),
                    ClosedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReopenedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReopenedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReopenedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumptionVarianceDays", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConsumptionVarianceLines",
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
                    OpeningQty = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    ReceiptsQty = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    IssuancesQty = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    IssuancesByPurposeJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SalesQty = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    ComputedClosingQty = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    HasUnconvertedUnits = table.Column<bool>(type: "bit", nullable: false),
                    CountedQty = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    VarianceQty = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    VarianceAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumptionVarianceLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConsumptionVarianceLines_ConsumptionVarianceDays_ConsumptionVarianceDayId",
                        column: x => x.ConsumptionVarianceDayId,
                        principalSchema: "branch",
                        principalTable: "ConsumptionVarianceDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionVarianceDays_FacilityId_Date",
                schema: "branch",
                table: "ConsumptionVarianceDays",
                columns: new[] { "FacilityId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionVarianceLines_ConsumptionVarianceDayId_ItemId",
                schema: "branch",
                table: "ConsumptionVarianceLines",
                columns: new[] { "ConsumptionVarianceDayId", "ItemId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConsumptionVarianceLines",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "ConsumptionVarianceDays",
                schema: "branch");

            migrationBuilder.DropColumn(
                name: "CanUseConsumptionVariance",
                schema: "branch",
                table: "BranchProfiles");
        }
    }
}
