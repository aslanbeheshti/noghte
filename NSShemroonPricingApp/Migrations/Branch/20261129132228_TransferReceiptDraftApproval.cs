using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class TransferReceiptDraftApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransferReceiptDrafts",
                schema: "branch",
                columns: table => new
                {
                    IssuanceId = table.Column<int>(type: "int", nullable: false),
                    SourceFacilityId = table.Column<int>(type: "int", nullable: false),
                    SourceFacilityTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DestinationFacilityId = table.Column<int>(type: "int", nullable: false),
                    DestinationFacilityTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ReferenceNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OccuredOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OriginalItemsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProposedItemsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SubmittedByUserId = table.Column<int>(type: "int", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SubmittedByImpersonatorUserId = table.Column<int>(type: "int", nullable: true),
                    CreationAttempted = table.Column<bool>(type: "bit", nullable: false),
                    ApprovedByUserId = table.Column<int>(type: "int", nullable: true),
                    ApprovedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReceiptId = table.Column<int>(type: "int", nullable: true),
                    ReceiptReferenceNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferReceiptDrafts", x => x.IssuanceId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransferReceiptDrafts_DestinationFacilityId_ApprovedAtUtc",
                schema: "branch",
                table: "TransferReceiptDrafts",
                columns: new[] { "DestinationFacilityId", "ApprovedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TransferReceiptDrafts",
                schema: "branch");
        }
    }
}
