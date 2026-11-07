using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class StaffMealCalendar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StaffMealMenuItems",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    UnitTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffMealMenuItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StaffMealOrders",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacilityId = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SourceFacilityId = table.Column<int>(type: "int", nullable: false),
                    ErpReferenceNo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IssuedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffMealOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StaffMealOrderLines",
                schema: "branch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StaffMealOrderId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    UnitTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Qty = table.Column<decimal>(type: "decimal(18,3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffMealOrderLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StaffMealOrderLines_StaffMealOrders_StaffMealOrderId",
                        column: x => x.StaffMealOrderId,
                        principalSchema: "branch",
                        principalTable: "StaffMealOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StaffMealMenuItems_Date_ItemId",
                schema: "branch",
                table: "StaffMealMenuItems",
                columns: new[] { "Date", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffMealOrderLines_StaffMealOrderId",
                schema: "branch",
                table: "StaffMealOrderLines",
                column: "StaffMealOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_StaffMealOrders_Date",
                schema: "branch",
                table: "StaffMealOrders",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_StaffMealOrders_FacilityId_Date",
                schema: "branch",
                table: "StaffMealOrders",
                columns: new[] { "FacilityId", "Date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StaffMealMenuItems",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "StaffMealOrderLines",
                schema: "branch");

            migrationBuilder.DropTable(
                name: "StaffMealOrders",
                schema: "branch");
        }
    }
}
