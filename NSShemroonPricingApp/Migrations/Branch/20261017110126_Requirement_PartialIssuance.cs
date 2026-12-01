using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class Requirement_PartialIssuance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SemiFinishedIssuanceReferenceNo",
                schema: "branch",
                table: "RequirementCalculations",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SemiFinishedIssuanceReferenceNo",
                schema: "branch",
                table: "RequirementCalculations");
        }
    }
}
