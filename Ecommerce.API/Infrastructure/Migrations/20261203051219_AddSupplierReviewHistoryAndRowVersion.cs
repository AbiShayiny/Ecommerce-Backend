using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierReviewHistoryAndRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Supplier",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateTable(
                name: "SupplierReviewHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    PreviousApprovalStatus = table.Column<int>(type: "int", nullable: false),
                    ResultingApprovalStatus = table.Column<int>(type: "int", nullable: false),
                    RejectionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReviewedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierReviewHistory", x => x.Id);
                    table.CheckConstraint("CK_SupplierReviewHistory_ValidTransition", "([PreviousApprovalStatus] = 1 AND [ResultingApprovalStatus] = 2 AND [RejectionReason] IS NULL)\nOR\n([PreviousApprovalStatus] = 1 AND [ResultingApprovalStatus] = 3\n    AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0)\nOR\n([PreviousApprovalStatus] = 3 AND [ResultingApprovalStatus] = 2 AND [RejectionReason] IS NULL)");
                    table.ForeignKey(
                        name: "FK_SupplierReviewHistory_AspNetUsers_ReviewedByAdminId",
                        column: x => x.ReviewedByAdminId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierReviewHistory_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReviewHistory_ReviewedByAdminId",
                table: "SupplierReviewHistory",
                column: "ReviewedByAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReviewHistory_SupplierId_ReviewedAtUtc",
                table: "SupplierReviewHistory",
                columns: new[] { "SupplierId", "ReviewedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierReviewHistory");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Supplier");
        }
    }
}
