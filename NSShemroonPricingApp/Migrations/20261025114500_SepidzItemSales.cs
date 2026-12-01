using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class SepidzItemSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SepidzItemMaps",
                columns: table => new
                {
                    ItemNumber = table.Column<long>(type: "bigint", nullable: false),
                    ItemTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    GoodsCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PfaId = table.Column<int>(type: "int", nullable: true),
                    PfaCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PfaTitle = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Confirmed = table.Column<bool>(type: "bit", nullable: false),
                    Ignored = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SepidzItemMaps", x => x.ItemNumber);
                });

            migrationBuilder.CreateTable(
                name: "SepidzItemSales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SaleDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SepidzBranchId = table.Column<int>(type: "int", nullable: false),
                    ItemNumber = table.Column<long>(type: "bigint", nullable: false),
                    ItemTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    GoodsCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    GrossTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalDiscount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalTax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalService = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    NetSales = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FetchedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SepidzItemSales", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SepidzItemMaps_PfaId",
                table: "SepidzItemMaps",
                column: "PfaId");

            migrationBuilder.CreateIndex(
                name: "IX_SepidzItemSales_ItemNumber_SaleDate",
                table: "SepidzItemSales",
                columns: new[] { "ItemNumber", "SaleDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SepidzItemSales_SaleDate_SepidzBranchId_ItemNumber",
                table: "SepidzItemSales",
                columns: new[] { "SaleDate", "SepidzBranchId", "ItemNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SepidzItemMaps");

            migrationBuilder.DropTable(
                name: "SepidzItemSales");
        }
    }
}
