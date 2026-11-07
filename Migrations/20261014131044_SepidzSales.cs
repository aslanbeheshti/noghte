using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class SepidzSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SepidzBranchMaps",
                columns: table => new
                {
                    SepidzBranchId = table.Column<int>(type: "int", nullable: false),
                    SepidzTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BranchId = table.Column<int>(type: "int", nullable: true),
                    Ignored = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SepidzBranchMaps", x => x.SepidzBranchId);
                    table.ForeignKey(
                        name: "FK_SepidzBranchMaps_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SepidzDailySales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SaleDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SepidzBranchId = table.Column<int>(type: "int", nullable: false),
                    SepidzBranchTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BranchId = table.Column<int>(type: "int", nullable: true),
                    PayableTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalTax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalShippingCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalDiscount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalDebit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    InvoiceCount = table.Column<int>(type: "int", nullable: false),
                    NetSales = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, computedColumnSql: "[PayableTotal] - [TotalTax] - [TotalShippingCost]", stored: true),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FetchedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SepidzDailySales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SepidzDailySales_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SepidzBranchMaps_BranchId",
                table: "SepidzBranchMaps",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_SepidzDailySales_BranchId_SaleDate",
                table: "SepidzDailySales",
                columns: new[] { "BranchId", "SaleDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SepidzDailySales_SaleDate_SepidzBranchId",
                table: "SepidzDailySales",
                columns: new[] { "SaleDate", "SepidzBranchId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SepidzBranchMaps");

            migrationBuilder.DropTable(
                name: "SepidzDailySales");
        }
    }
}
