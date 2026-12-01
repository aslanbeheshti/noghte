using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class ErpStatusReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ErpStatusReports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PeriodType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ComputedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ComputedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PreviousPayload = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PreviousComputedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    StartedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErpStatusReports", x => x.Id);
                    table.CheckConstraint("CK_ErpStatusReports_PeriodType", "[PeriodType] IN ('month', 'range')");
                    table.CheckConstraint("CK_ErpStatusReports_Status", "[Status] IN ('running', 'done', 'failed')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ErpStatusReports_PeriodType_PeriodFrom_PeriodTo",
                table: "ErpStatusReports",
                columns: new[] { "PeriodType", "PeriodFrom", "PeriodTo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ErpStatusReports");
        }
    }
}
