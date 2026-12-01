using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class TransferInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ErpIssuanceId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErpReferenceNo",
                table: "Invoices",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErpStatusDrift",
                table: "Invoices",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PriceWarning",
                table: "Invoices",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Invoices",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "manual");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ErpIssuanceId_Active",
                table: "Invoices",
                column: "ErpIssuanceId",
                unique: true,
                filter: "[ErpIssuanceId] IS NOT NULL AND [Status] = 'Active'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoices_ErpIssuanceId_Active",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ErpIssuanceId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ErpReferenceNo",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ErpStatusDrift",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "PriceWarning",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Invoices");
        }
    }
}
