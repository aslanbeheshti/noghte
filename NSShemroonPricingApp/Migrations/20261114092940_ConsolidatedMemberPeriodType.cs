using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NSShemroonPricingApp.Migrations
{
    /// <inheritdoc />
    public partial class ConsolidatedMemberPeriodType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // «یک تجمیعی فعال در هر نوع دوره»: ایندکس یکتای قدیمی (InvoiceId) جای خود را به (InvoiceId, PeriodType) می‌دهد
            migrationBuilder.DropIndex(
                name: "IX_ConsolidatedInvoiceMembers_InvoiceId_Active",
                table: "ConsolidatedInvoiceMembers");

            migrationBuilder.AddColumn<string>(
                name: "PeriodType",
                table: "ConsolidatedInvoiceMembers",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            // پر کردن اعضای موجود از سرفاکتور (EXEC: ستون تازه در همان batch اسکریپت idempotent کامپایل نمی‌شود)
            migrationBuilder.Sql(
                "EXEC(N'UPDATE m SET m.PeriodType = c.PeriodType FROM [ConsolidatedInvoiceMembers] AS m " +
                "INNER JOIN [ConsolidatedInvoices] AS c ON c.[Id] = m.[ConsolidatedInvoiceId]');");

            // پیش‌فرض موقت '' فقط برای ردیف‌های موجود بود؛ حذف می‌شود تا درج خام بدون نوع دوره شکست بخورد
            migrationBuilder.Sql(
                "EXEC(N'DECLARE @dc sysname; SELECT @dc = d.[name] FROM sys.default_constraints AS d " +
                "INNER JOIN sys.columns AS col ON col.[object_id] = d.[parent_object_id] AND col.[column_id] = d.[parent_column_id] " +
                "WHERE d.[parent_object_id] = OBJECT_ID(N''[ConsolidatedInvoiceMembers]'') AND col.[name] = N''PeriodType''; " +
                "IF @dc IS NOT NULL EXEC(N''ALTER TABLE [ConsolidatedInvoiceMembers] DROP CONSTRAINT ['' + @dc + N'']'');');");

            // فقط day/week/month (هم‌سو با HasCheckConstraint در AppDbContext)
            migrationBuilder.Sql(
                "EXEC(N'ALTER TABLE [ConsolidatedInvoiceMembers] ADD CONSTRAINT [CK_ConsolidatedInvoiceMembers_PeriodType] " +
                "CHECK ([PeriodType] IN (''day'', ''week'', ''month''))');");

            migrationBuilder.CreateIndex(
                name: "IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active",
                table: "ConsolidatedInvoiceMembers",
                columns: new[] { "InvoiceId", "PeriodType" },
                unique: true,
                filter: "[IsActive] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // پیش از هر حذفی: ایندکس قدیمی (یک عضو فعال برای هر فاکتور) با تجمیعی‌های فعالِ چند نوع ساخته نمی‌شود
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [ConsolidatedInvoiceMembers] WHERE [IsActive] = 1 GROUP BY [InvoiceId] HAVING COUNT(*) > 1) " +
                "BEGIN; THROW 50000, N'Cannot revert ConsolidatedMemberPeriodType: some invoices are in more than one active consolidated invoice (different period types). Cancel the extra consolidated invoices first.', 1; END;");

            migrationBuilder.DropIndex(
                name: "IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active",
                table: "ConsolidatedInvoiceMembers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ConsolidatedInvoiceMembers_PeriodType",
                table: "ConsolidatedInvoiceMembers");

            migrationBuilder.DropColumn(
                name: "PeriodType",
                table: "ConsolidatedInvoiceMembers");

            migrationBuilder.CreateIndex(
                name: "IX_ConsolidatedInvoiceMembers_InvoiceId_Active",
                table: "ConsolidatedInvoiceMembers",
                column: "InvoiceId",
                unique: true,
                filter: "[IsActive] = 1");
        }
    }
}
