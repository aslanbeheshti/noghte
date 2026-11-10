using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class HifoBrandFoodCostRedline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "FoodCostRedlinePct",
                table: "HifoBrands",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FoodCostRedlinePct",
                table: "HifoBrands");
        }
    }
}
