using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierIdentityDocumentScanJobsAndContentHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContentSha256",
                table: "SupplierIdentityDocument",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SupplierIdentityDocumentScanJob",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierIdentityDocumentId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    AttemptCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastFailureCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierIdentityDocumentScanJob", x => x.Id);
                    table.CheckConstraint("CK_SupplierIdentityDocumentScanJob_AttemptCount", "[AttemptCount] >= 0");
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocumentScanJob_SupplierIdentityDocument_SupplierIdentityDocumentId",
                        column: x => x.SupplierIdentityDocumentId,
                        principalTable: "SupplierIdentityDocument",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_SupplierIdentityDocument_ContentSha256",
                table: "SupplierIdentityDocument",
                sql: "[ContentSha256] IS NULL OR\r\n(DATALENGTH([ContentSha256]) = 128\r\n AND [ContentSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Fa-f]%')");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentScanJob_Status_LeaseExpiresAtUtc",
                table: "SupplierIdentityDocumentScanJob",
                columns: new[] { "Status", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentScanJob_Status_NextAttemptAtUtc",
                table: "SupplierIdentityDocumentScanJob",
                columns: new[] { "Status", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_SupplierIdentityDocumentScanJob_SupplierIdentityDocumentId",
                table: "SupplierIdentityDocumentScanJob",
                column: "SupplierIdentityDocumentId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierIdentityDocumentScanJob");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SupplierIdentityDocument_ContentSha256",
                table: "SupplierIdentityDocument");

            migrationBuilder.DropColumn(
                name: "ContentSha256",
                table: "SupplierIdentityDocument");
        }
    }
}
