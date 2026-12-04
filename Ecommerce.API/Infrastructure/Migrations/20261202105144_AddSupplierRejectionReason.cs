using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierRejectionReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "Supplier",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Supplier_RejectionReason_ApprovalStatus",
                table: "Supplier",
                sql: "([ApprovalStatus] = 3 AND [RejectionReason] IS NOT NULL\r\n    AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0)\r\nOR\r\n([ApprovalStatus] <> 3 AND [RejectionReason] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Supplier_RejectionReason_ApprovalStatus",
                table: "Supplier");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "Supplier");
        }
    }
}
