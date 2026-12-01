using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class ConsumptionVarianceErpStockBasis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ErpClosingQty",
                schema: "branch",
                table: "ConsumptionVarianceLines",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ErpStockReadAt",
                schema: "branch",
                table: "ConsumptionVarianceDays",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ErpClosingQty",
                schema: "branch",
                table: "ConsumptionVarianceLines");

            migrationBuilder.DropColumn(
                name: "ErpStockReadAt",
                schema: "branch",
                table: "ConsumptionVarianceDays");
        }
    }
}
