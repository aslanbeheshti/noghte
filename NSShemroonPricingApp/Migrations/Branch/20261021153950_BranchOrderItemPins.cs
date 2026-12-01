using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class BranchOrderItemPins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPinned",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PinOrder",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPinned",
                schema: "branch",
                table: "BranchOrderItemListEntries");

            migrationBuilder.DropColumn(
                name: "PinOrder",
                schema: "branch",
                table: "BranchOrderItemListEntries");
        }
    }
}
