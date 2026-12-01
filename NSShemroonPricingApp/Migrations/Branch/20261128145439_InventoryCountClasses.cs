using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class InventoryCountClasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InventoryCountClasses",
                schema: "branch",
                columns: table => new
                {
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    CountClass = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryCountClasses", x => new { x.FacilityId, x.ItemId });
                    table.CheckConstraint("CK_InventoryCountClasses_CountClass", "CountClass BETWEEN 1 AND 3");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryCountClasses",
                schema: "branch");
        }
    }
}
