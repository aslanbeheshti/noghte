using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <summary>
    /// هویت واحد دو ماژول: AppUsers.Role → PricingRole (nullable؛ null = بدون دسترسی قیمت‌گذاری).
    /// ستون تغییر نام می‌دهد (نه حذف/ساخت) تا نقش کاربران موجود حفظ شود.
    /// UserSessions: Module (نشست‌های موجود = pricing) و ImpersonatorUserId.
    /// </summary>
    public partial class UnifiedIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Role",
                table: "AppUsers",
                newName: "PricingRole");

            migrationBuilder.AlterColumn<string>(
                name: "PricingRole",
                table: "AppUsers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AddColumn<int>(
                name: "ImpersonatorUserId",
                table: "UserSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Module",
                table: "UserSessions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "pricing");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImpersonatorUserId",
                table: "UserSessions");

            migrationBuilder.DropColumn(
                name: "Module",
                table: "UserSessions");

            // کاربران فقط-شعبه (PricingRole=null) در بازگشت، Viewer می‌شوند
            migrationBuilder.Sql("UPDATE [AppUsers] SET [PricingRole] = N'Viewer' WHERE [PricingRole] IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "PricingRole",
                table: "AppUsers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.RenameColumn(
                name: "PricingRole",
                table: "AppUsers",
                newName: "Role");
        }
    }
}
