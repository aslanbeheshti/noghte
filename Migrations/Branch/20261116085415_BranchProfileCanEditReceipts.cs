using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class BranchProfileCanEditReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanEditReceipts",
                schema: "branch",
                table: "BranchProfiles",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CanEditReceipts",
                schema: "branch",
                table: "BranchProfiles");
        }
    }
}
