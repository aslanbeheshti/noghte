using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class SepidzItemChannelSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SepidzItemChannelSales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SaleDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SepidzBranchId = table.Column<int>(type: "int", nullable: false),
                    ItemNumber = table.Column<long>(type: "bigint", nullable: false),
                    GoodsCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ItemTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SaleMethodTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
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
                    table.PrimaryKey("PK_SepidzItemChannelSales", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SepidzItemChannelSales_SaleMethodTitle_SaleDate",
                table: "SepidzItemChannelSales",
                columns: new[] { "SaleMethodTitle", "SaleDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SepidzItemChannelSales_SaleDate_SepidzBranchId_ItemNumber_SaleMethodTitle",
                table: "SepidzItemChannelSales",
                columns: new[] { "SaleDate", "SepidzBranchId", "ItemNumber", "SaleMethodTitle" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SepidzItemChannelSales");
        }
    }
}
