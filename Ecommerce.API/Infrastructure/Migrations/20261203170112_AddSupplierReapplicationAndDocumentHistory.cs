using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierReapplicationAndDocumentHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplierIdentityDocumentHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    SupplierIdentityDocumentId = table.Column<int>(type: "int", nullable: false),
                    ReapplicationOperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DetectedContentType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ScanStatus = table.Column<int>(type: "int", nullable: false),
                    ScanJobStatus = table.Column<int>(type: "int", nullable: true),
                    ScanAttemptCount = table.Column<int>(type: "int", nullable: true),
                    ScanFailureCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SupersededAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierIdentityDocumentHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocumentHistory_SupplierIdentityDocument_SupplierIdentityDocumentId",
                        column: x => x.SupplierIdentityDocumentId,
                        principalTable: "SupplierIdentityDocument",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocumentHistory_SupplierRegistrationOperation_ReapplicationOperationId",
                        column: x => x.ReapplicationOperationId,
                        principalTable: "SupplierRegistrationOperation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocumentHistory_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierReapplicationHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousApprovalStatus = table.Column<int>(type: "int", nullable: false),
                    ResultingApprovalStatus = table.Column<int>(type: "int", nullable: false),
                    PreviousRejectionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReappliedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierReapplicationHistory", x => x.Id);
                    table.CheckConstraint("CK_SupplierReapplicationHistory_RejectedToPending", "[PreviousApprovalStatus] = 3 AND [ResultingApprovalStatus] = 1");
                    table.ForeignKey(
                        name: "FK_SupplierReapplicationHistory_SupplierRegistrationOperation_OperationId",
                        column: x => x.OperationId,
                        principalTable: "SupplierRegistrationOperation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierReapplicationHistory_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentHistory_ReapplicationOperationId_DocumentType",
                table: "SupplierIdentityDocumentHistory",
                columns: new[] { "ReapplicationOperationId", "DocumentType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentHistory_SupplierId",
                table: "SupplierIdentityDocumentHistory",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocumentHistory_SupplierIdentityDocumentId_SupersededAtUtc",
                table: "SupplierIdentityDocumentHistory",
                columns: new[] { "SupplierIdentityDocumentId", "SupersededAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReapplicationHistory_OperationId",
                table: "SupplierReapplicationHistory",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReapplicationHistory_SupplierId_ReappliedAtUtc",
                table: "SupplierReapplicationHistory",
                columns: new[] { "SupplierId", "ReappliedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierIdentityDocumentHistory");

            migrationBuilder.DropTable(
                name: "SupplierReapplicationHistory");
        }
    }
}
