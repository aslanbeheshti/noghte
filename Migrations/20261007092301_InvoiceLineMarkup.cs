using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceLineMarkup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "BaseUnitPrice",
                table: "InvoiceLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MarkupPct",
                table: "InvoiceLines",
                type: "decimal(9,3)",
                precision: 9,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            // اقلام فاکتورهای موجود بدون افزایش صادر شده‌اند: بهای پایه = بهای واحد، درصد = ۰
            // (EXEC: در اسکریپت SQL هم‌دسته با ALTER، ستون تازه هنگام کامپایل دسته شناخته نمی‌شود)
            migrationBuilder.Sql("EXEC(N'UPDATE [InvoiceLines] SET [BaseUnitPrice] = [UnitPrice], [MarkupPct] = 0;');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BaseUnitPrice",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "MarkupPct",
                table: "InvoiceLines");
        }
    }
}
