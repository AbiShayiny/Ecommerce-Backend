using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierCategoryManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Category",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CI_AS_SC"),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ParentCategoryId = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Category", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Category_Category_ParentCategoryId",
                        column: x => x.ParentCategoryId,
                        principalTable: "Category",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Supplier",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApplicationUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BusinessName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerContactName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    District = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CompanyDescription = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    BusinessRegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    BusinessType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BusinessOfficialMail = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BusinessAddress = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CityOrTown = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerResidentialAddress = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerNicNumber = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerMobileNumber = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ApprovalStatus = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Supplier", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Supplier_AspNetUsers_ApplicationUserId",
                        column: x => x.ApplicationUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierCategory",
                columns: table => new
                {
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierCategory", x => new { x.SupplierId, x.CategoryId });
                    table.ForeignKey(
                        name: "FK_SupplierCategory_Category_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Category",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierCategory_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierIdentityDocument",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetectedContentType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ScanStatus = table.Column<int>(type: "int", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierIdentityDocument", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierIdentityDocument_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierRegistrationOperation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastActivityAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierRegistrationOperation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierRegistrationOperation_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierRegistrationOperationDocument",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ContentLengthBytes = table.Column<long>(type: "bigint", nullable: true),
                    ContentSha256 = table.Column<string>(type: "nvarchar(64)", nullable: true),
                    DetectedContentType = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierRegistrationOperationDocument", x => new { x.OperationId, x.DocumentType });
                    table.CheckConstraint("CK_SupplierRegistrationOperationDocument_CompletionAllOrNone", "([ContentLengthBytes] IS NULL AND [ContentSha256] IS NULL\n AND [DetectedContentType] IS NULL AND [CompletedAtUtc] IS NULL)\nOR\n([ContentLengthBytes] IS NOT NULL AND [ContentSha256] IS NOT NULL\n AND [DetectedContentType] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_SupplierRegistrationOperationDocument_ContentLengthBytes", "[ContentLengthBytes] IS NULL OR ([ContentLengthBytes] > 0 AND [ContentLengthBytes] <= 5242880)");
                    table.CheckConstraint("CK_SupplierRegistrationOperationDocument_ContentSha256", "[ContentSha256] IS NULL OR\n(DATALENGTH([ContentSha256]) = 128\n AND [ContentSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Fa-f]%')");
                    table.CheckConstraint("CK_SupplierRegistrationOperationDocument_DetectedContentType", "[DetectedContentType] IS NULL OR\n(([DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/jpeg'\n  AND DATALENGTH([DetectedContentType]) = DATALENGTH(N'image/jpeg'))\n OR ([DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/png'\n     AND DATALENGTH([DetectedContentType]) = DATALENGTH(N'image/png')))");
                    table.ForeignKey(
                        name: "FK_SupplierRegistrationOperationDocument_SupplierRegistrationOperation_OperationId",
                        column: x => x.OperationId,
                        principalTable: "SupplierRegistrationOperation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Category_Name",
                table: "Category",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Category_ParentCategoryId",
                table: "Category",
                column: "ParentCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Supplier_ApplicationUserId",
                table: "Supplier",
                column: "ApplicationUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Supplier_BusinessRegistrationNumber",
                table: "Supplier",
                column: "BusinessRegistrationNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierCategory_CategoryId",
                table: "SupplierCategory",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierIdentityDocument_SupplierId_DocumentType",
                table: "SupplierIdentityDocument",
                columns: new[] { "SupplierId", "DocumentType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierRegistrationOperation_Status_LastActivityAtUtc",
                table: "SupplierRegistrationOperation",
                columns: new[] { "Status", "LastActivityAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierRegistrationOperation_SupplierId",
                table: "SupplierRegistrationOperation",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierRegistrationOperationDocument_StorageKey",
                table: "SupplierRegistrationOperationDocument",
                column: "StorageKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierCategory");

            migrationBuilder.DropTable(
                name: "SupplierIdentityDocument");

            migrationBuilder.DropTable(
                name: "SupplierRegistrationOperationDocument");

            migrationBuilder.DropTable(
                name: "Category");

            migrationBuilder.DropTable(
                name: "SupplierRegistrationOperation");

            migrationBuilder.DropTable(
                name: "Supplier");
        }
    }
}
