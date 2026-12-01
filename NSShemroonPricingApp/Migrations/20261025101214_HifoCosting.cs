using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class HifoCosting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HifoRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodId = table.Column<int>(type: "int", nullable: true),
                    PeriodTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FacilityId = table.Column<int>(type: "int", nullable: true),
                    FacilityTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    MultiVariantRule = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RunWarnings = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SavedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SavedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HifoRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HifoRunItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    HifoRunId = table.Column<int>(type: "int", nullable: false),
                    PfaId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LastPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    AvgPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Last3Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Last3Count = table.Column<int>(type: "int", nullable: true),
                    HifoPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    HifoSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    Incomplete = table.Column<bool>(type: "bit", nullable: false),
                    Warnings = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HifoRunItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HifoRunItems_HifoRuns_HifoRunId",
                        column: x => x.HifoRunId,
                        principalTable: "HifoRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HifoRunItems_HifoRunId_PfaId",
                table: "HifoRunItems",
                columns: new[] { "HifoRunId", "PfaId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HifoRuns_RunDate",
                table: "HifoRuns",
                column: "RunDate",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HifoRunItems");

            migrationBuilder.DropTable(
                name: "HifoRuns");
        }
    }
}
