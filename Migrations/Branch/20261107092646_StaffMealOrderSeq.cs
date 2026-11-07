using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class StaffMealOrderSeq : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StaffMealOrders_FacilityId_Date",
                schema: "branch",
                table: "StaffMealOrders");

            migrationBuilder.AddColumn<int>(
                name: "Seq",
                schema: "branch",
                table: "StaffMealOrders",
                type: "int",
                nullable: false,
                defaultValue: 1); // ردیف‌های موجود = سفارش اول (Seq 1)

            migrationBuilder.CreateIndex(
                name: "IX_StaffMealOrders_FacilityId_Date_Seq",
                schema: "branch",
                table: "StaffMealOrders",
                columns: new[] { "FacilityId", "Date", "Seq" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // با سفارش تکمیلی (Seq > 1) یکتای قدیمی (FacilityId, Date) ساختنی نیست؛ زود و روشن خطا بده، داده حذف نمی‌شود
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [branch].[StaffMealOrders] WHERE [Seq] > 1) " +
                "THROW 50000, N'Cannot roll back StaffMealOrderSeq: supplementary staff-meal orders (Seq > 1) exist; the old unique index (FacilityId, Date) cannot be recreated. Resolve those rows manually first.', 1;");

            migrationBuilder.DropIndex(
                name: "IX_StaffMealOrders_FacilityId_Date_Seq",
                schema: "branch",
                table: "StaffMealOrders");

            migrationBuilder.DropColumn(
                name: "Seq",
                schema: "branch",
                table: "StaffMealOrders");

            migrationBuilder.CreateIndex(
                name: "IX_StaffMealOrders_FacilityId_Date",
                schema: "branch",
                table: "StaffMealOrders",
                columns: new[] { "FacilityId", "Date" },
                unique: true);
        }
    }
}
