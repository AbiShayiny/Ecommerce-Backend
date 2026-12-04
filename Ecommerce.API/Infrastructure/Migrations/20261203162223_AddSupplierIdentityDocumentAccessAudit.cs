using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierIdentityDocumentAccessAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplierIdentityDocumentAccessAudit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    AccessedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierIdentityDocumentAccessAudit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocumentAccessAudit_AspNetUsers_AccessedByAdminId",
                        column: x => x.AccessedByAdminId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocumentAccessAudit_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentAccessAudit_AccessedByAdminId_AccessedAtUtc",
                table: "SupplierIdentityDocumentAccessAudit",
                columns: new[] { "AccessedByAdminId", "AccessedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentAccessAudit_SupplierId_AccessedAtUtc",
                table: "SupplierIdentityDocumentAccessAudit",
                columns: new[] { "SupplierId", "AccessedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierIdentityDocumentAccessAudit");
        }
    }
}
