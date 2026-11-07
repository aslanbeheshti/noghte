using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // برآورد ریالی مصرف پرسنلی مرکز (Kind = center_consumption) شعبه ندارد: BranchId اختیاری می‌شود
            migrationBuilder.AlterColumn<int>(
                name: "BranchId",
                table: "Invoices",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Invoices",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "goods");

            // همه‌ی فاکتورهای موجود «کالا» هستند (غذای پرسنلی و مصرف مرکز از این نسخه به بعد صادر می‌شوند)
            // (EXEC: در اسکریپت SQL هم‌دسته با ALTER، ستون تازه هنگام کامپایل دسته شناخته نمی‌شود)
            migrationBuilder.Sql("EXEC(N'UPDATE [Invoices] SET [Kind] = N''goods'' WHERE [Kind] IS NULL OR [Kind] = N'''';');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // برگشت فقط وقتی ممکن است که سند «مصرف مرکز» (BranchId = null) وجود نداشته باشد
            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Invoices");

            migrationBuilder.AlterColumn<int>(
                name: "BranchId",
                table: "Invoices",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
