using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierBids : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplierBids",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Terms = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WithdrawnAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CurrentRevisionNumber = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierBids", x => x.Id);
                    table.CheckConstraint("CK_SupplierBids_Amounts", "[TotalAmount] > 0 AND [CurrentRevisionNumber] > 0");
                    table.CheckConstraint("CK_SupplierBids_Withdrawal", "([Status] = 0 AND [WithdrawnAtUtc] IS NULL AND [WithdrawalReason] IS NULL)\nOR ([Status] = 1 AND [WithdrawnAtUtc] IS NOT NULL AND [WithdrawnAtUtc] >= [CreatedAtUtc]\n    AND [WithdrawalReason] IS NOT NULL AND LEN(LTRIM(RTRIM([WithdrawalReason]))) > 0)");
                    table.ForeignKey(
                        name: "FK_SupplierBids_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierBids_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BidRevisions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierBidId = table.Column<long>(type: "bigint", nullable: false),
                    RevisionNumber = table.Column<int>(type: "int", nullable: false),
                    RevisedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Snapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BidRevisions", x => x.Id);
                    table.CheckConstraint("CK_BidRevisions_Number", "[RevisionNumber] > 0");
                    table.CheckConstraint("CK_BidRevisions_Snapshot", "ISJSON([Snapshot]) = 1");
                    table.ForeignKey(
                        name: "FK_BidRevisions_SupplierBids_SupplierBidId",
                        column: x => x.SupplierBidId,
                        principalSchema: "dbo",
                        principalTable: "SupplierBids",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierBidItems",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierBidId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    WarrantyMonths = table.Column<int>(type: "int", nullable: false),
                    DeliveryDays = table.Column<int>(type: "int", nullable: false),
                    Specifications = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Terms = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierBidItems", x => x.Id);
                    table.CheckConstraint("CK_SupplierBidItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_SupplierBidItems_Delivery", "[DeliveryDays] BETWEEN 1 AND 365");
                    table.CheckConstraint("CK_SupplierBidItems_Warranty", "[WarrantyMonths] BETWEEN 0 AND 120");
                    table.ForeignKey(
                        name: "FK_SupplierBidItems_BiddingRequestItems_BiddingRequestItemId",
                        column: x => x.BiddingRequestItemId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequestItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierBidItems_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierBidItems_SupplierBids_SupplierBidId",
                        column: x => x.SupplierBidId,
                        principalSchema: "dbo",
                        principalTable: "SupplierBids",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BidRevisions_SupplierBidId_RevisionNumber",
                schema: "dbo",
                table: "BidRevisions",
                columns: new[] { "SupplierBidId", "RevisionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBidItems_BiddingRequestItemId",
                schema: "dbo",
                table: "SupplierBidItems",
                column: "BiddingRequestItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBidItems_ProductId",
                schema: "dbo",
                table: "SupplierBidItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBidItems_SupplierBidId_BiddingRequestItemId",
                schema: "dbo",
                table: "SupplierBidItems",
                columns: new[] { "SupplierBidId", "BiddingRequestItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBids_BiddingRequestId_Status",
                schema: "dbo",
                table: "SupplierBids",
                columns: new[] { "BiddingRequestId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBids_BiddingRequestId_SupplierId",
                schema: "dbo",
                table: "SupplierBids",
                columns: new[] { "BiddingRequestId", "SupplierId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBids_SupplierId_CreatedAtUtc_Id",
                schema: "dbo",
                table: "SupplierBids",
                columns: new[] { "SupplierId", "CreatedAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingRequests_Status_EndAtUtc_Id",
                schema: "dbo",
                table: "BiddingRequests",
                columns: new[] { "Status", "EndAtUtc", "Id" });

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [dbo].[TR_BidRevisions_Immutable]
                ON [dbo].[BidRevisions]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51001, ''Quotation revisions are immutable.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BiddingRequests_Status_EndAtUtc_Id",
                schema: "dbo",
                table: "BiddingRequests");

            migrationBuilder.DropTable(
                name: "BidRevisions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SupplierBidItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SupplierBids",
                schema: "dbo");
        }
    }
}
