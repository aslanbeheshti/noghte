using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class ItemLotSizes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ItemLotSizes",
                schema: "branch",
                columns: table => new
                {
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    LotSize = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemLotSizes", x => x.ItemId);
                    table.CheckConstraint("CK_ItemLotSizes_LotSize_Positive", "[LotSize] > 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItemLotSizes",
                schema: "branch");
        }
    }
}
