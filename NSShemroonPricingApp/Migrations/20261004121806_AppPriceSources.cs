using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class AppPriceSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ردیف‌های قبلی «موجودی ابتدای دوره» (مقدار + فی به ازای دوره و کالا) به کلید جدید (انبار، PFA) قابل نگاشت نیستند؛
            // بدون این حذف، rename زیر شناسه‌ی دوره را شناسه‌ی PFA می‌کرد. بعد از به‌روزرسانی، قالب جدید را دوباره ایمپورت کنید.
            migrationBuilder.Sql("DELETE FROM [OpeningBalances];");

            migrationBuilder.DropIndex(
                name: "IX_OpeningBalances_PeriodId_FacilityId_ProductId",
                table: "OpeningBalances");

            migrationBuilder.DropColumn(
                name: "Qty",
                table: "OpeningBalances");

            migrationBuilder.RenameColumn(
                name: "PeriodId",
                table: "OpeningBalances",
                newName: "PfaId");

            migrationBuilder.CreateTable(
                name: "PurchaseInvoiceCaches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Signature = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ReferenceNos = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoiceCaches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseInvoiceCacheLines",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PurchaseInvoiceCacheId = table.Column<int>(type: "int", nullable: false),
                    PfaId = table.Column<int>(type: "int", nullable: false),
                    Qty = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    UnitId = table.Column<int>(type: "int", nullable: false),
                    Fee = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoiceCacheLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceCacheLines_PurchaseInvoiceCaches_PurchaseInvoiceCacheId",
                        column: x => x.PurchaseInvoiceCacheId,
                        principalTable: "PurchaseInvoiceCaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_FacilityId_PfaId",
                table: "OpeningBalances",
                columns: new[] { "FacilityId", "PfaId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceCacheLines_PfaId",
                table: "PurchaseInvoiceCacheLines",
                column: "PfaId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceCacheLines_PurchaseInvoiceCacheId",
                table: "PurchaseInvoiceCacheLines",
                column: "PurchaseInvoiceCacheId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // فی‌های به ازای PFA به «موجودی ابتدای دوره» (دوره، کالا، مقدار) قابل برگشت نیستند
            migrationBuilder.Sql("DELETE FROM [OpeningBalances];");

            migrationBuilder.DropTable(
                name: "PurchaseInvoiceCacheLines");

            migrationBuilder.DropTable(
                name: "PurchaseInvoiceCaches");

            migrationBuilder.DropIndex(
                name: "IX_OpeningBalances_FacilityId_PfaId",
                table: "OpeningBalances");

            migrationBuilder.RenameColumn(
                name: "PfaId",
                table: "OpeningBalances",
                newName: "PeriodId");

            migrationBuilder.AddColumn<decimal>(
                name: "Qty",
                table: "OpeningBalances",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_PeriodId_FacilityId_ProductId",
                table: "OpeningBalances",
                columns: new[] { "PeriodId", "FacilityId", "ProductId" },
                unique: true);
        }
    }
}
