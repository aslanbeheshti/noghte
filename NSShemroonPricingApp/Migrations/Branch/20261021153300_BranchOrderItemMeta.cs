using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations.Branch
{
    /// <inheritdoc />
    public partial class BranchOrderItemMeta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CategoryTitle",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MetaFetchedAt",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductType",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductTypeTitle",
                schema: "branch",
                table: "BranchOrderItemListEntries",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CategoryId",
                schema: "branch",
                table: "BranchOrderItemListEntries");

            migrationBuilder.DropColumn(
                name: "CategoryTitle",
                schema: "branch",
                table: "BranchOrderItemListEntries");

            migrationBuilder.DropColumn(
                name: "MetaFetchedAt",
                schema: "branch",
                table: "BranchOrderItemListEntries");

            migrationBuilder.DropColumn(
                name: "ProductType",
                schema: "branch",
                table: "BranchOrderItemListEntries");

            migrationBuilder.DropColumn(
                name: "ProductTypeTitle",
                schema: "branch",
                table: "BranchOrderItemListEntries");
        }
    }
}
