using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBiddingOffersExtensionsAwardsAndOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "BiddingAwardId",
                schema: "dbo",
                table: "Orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "BiddingAwardKey",
                schema: "dbo",
                table: "Orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "ExtensionCount",
                schema: "dbo",
                table: "BiddingRequests",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TotalExtensionMinutes",
                schema: "dbo",
                table: "BiddingRequests",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Orders_Id_SupplierId",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "Id", "SupplierId" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Orders_Id_SupplierId_BiddingAwardKey",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "Id", "SupplierId", "BiddingAwardKey" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_BiddingRequestItems_BiddingRequestId_Id",
                schema: "dbo",
                table: "BiddingRequestItems",
                columns: new[] { "BiddingRequestId", "Id" });

            migrationBuilder.CreateTable(
                name: "BiddingAwards",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AwardedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingAwards", x => x.Id);
                    table.UniqueConstraint("AK_BiddingAwards_Id_BiddingRequestId", x => new { x.Id, x.BiddingRequestId });
                    table.CheckConstraint("CK_BiddingAwards_Currency", "LEN([Currency]) = 3");
                    table.CheckConstraint("CK_BiddingAwards_TotalAmount", "[TotalAmount] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingAwards_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingOffers",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOffers", x => x.Id);
                    table.UniqueConstraint("AK_BiddingOffers_Id_BiddingRequestId", x => new { x.Id, x.BiddingRequestId });
                    table.UniqueConstraint("AK_BiddingOffers_Id_BiddingRequestId_SupplierId", x => new { x.Id, x.BiddingRequestId, x.SupplierId });
                    table.CheckConstraint("CK_BiddingOffers_Currency", "LEN([Currency]) = 3");
                    table.CheckConstraint("CK_BiddingOffers_Status", "[Status] IN (1, 2)");
                    table.CheckConstraint("CK_BiddingOffers_Timestamps", "[UpdatedAtUtc] >= [CreatedAtUtc]");
                    table.CheckConstraint("CK_BiddingOffers_TotalAmount", "[TotalAmount] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingOffers_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingOffers_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingRequestExtensions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    ExtensionNumber = table.Column<int>(type: "int", nullable: false),
                    ExtensionMinutes = table.Column<int>(type: "int", nullable: false),
                    PreviousEndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    NewEndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingRequestExtensions", x => x.Id);
                    table.CheckConstraint("CK_BiddingRequestExtensions_Deadline", "[NewEndAtUtc] > [PreviousEndAtUtc]");
                    table.CheckConstraint("CK_BiddingRequestExtensions_Duration", "DATEDIFF_BIG(SECOND, [PreviousEndAtUtc], [NewEndAtUtc]) = CONVERT(bigint, [ExtensionMinutes]) * 60");
                    table.CheckConstraint("CK_BiddingRequestExtensions_Minutes", "[ExtensionMinutes] > 0");
                    table.CheckConstraint("CK_BiddingRequestExtensions_Number", "[ExtensionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingRequestExtensions_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingOfferItems",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingOfferId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOfferItems", x => x.Id);
                    table.UniqueConstraint("AK_BiddingOfferItems_BiddingOfferId_BiddingRequestId_BiddingRequestItemId", x => new { x.BiddingOfferId, x.BiddingRequestId, x.BiddingRequestItemId });
                    table.CheckConstraint("CK_BiddingOfferItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_BiddingOfferItems_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_BiddingOfferItems_UnitPrice", "[UnitPrice] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingOfferItems_BiddingOffers_BiddingOfferId_BiddingRequestId",
                        columns: x => new { x.BiddingOfferId, x.BiddingRequestId },
                        principalSchema: "dbo",
                        principalTable: "BiddingOffers",
                        principalColumns: new[] { "Id", "BiddingRequestId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BiddingOfferItems_BiddingRequestItems_BiddingRequestId_BiddingRequestItemId",
                        columns: x => new { x.BiddingRequestId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingRequestItems",
                        principalColumns: new[] { "BiddingRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingAwardItems",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingAwardId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingOfferId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingAwardItems", x => x.Id);
                    table.UniqueConstraint("AK_BiddingAwardItems_Id_BiddingAwardId_SupplierId_BiddingOfferId_BiddingRequestItemId", x => new { x.Id, x.BiddingAwardId, x.SupplierId, x.BiddingOfferId, x.BiddingRequestItemId });
                    table.CheckConstraint("CK_BiddingAwardItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_BiddingAwardItems_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_BiddingAwardItems_UnitPrice", "[UnitPrice] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingAwards_BiddingAwardId_BiddingRequestId",
                        columns: x => new { x.BiddingAwardId, x.BiddingRequestId },
                        principalSchema: "dbo",
                        principalTable: "BiddingAwards",
                        principalColumns: new[] { "Id", "BiddingRequestId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingOfferItems_BiddingOfferId_BiddingRequestId_BiddingRequestItemId",
                        columns: x => new { x.BiddingOfferId, x.BiddingRequestId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingOfferItems",
                        principalColumns: new[] { "BiddingOfferId", "BiddingRequestId", "BiddingRequestItemId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingOffers_BiddingOfferId_BiddingRequestId_SupplierId",
                        columns: x => new { x.BiddingOfferId, x.BiddingRequestId, x.SupplierId },
                        principalSchema: "dbo",
                        principalTable: "BiddingOffers",
                        principalColumns: new[] { "Id", "BiddingRequestId", "SupplierId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingRequestItems_BiddingRequestId_BiddingRequestItemId",
                        columns: x => new { x.BiddingRequestId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingRequestItems",
                        principalColumns: new[] { "BiddingRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingOrderItems",
                schema: "dbo",
                columns: table => new
                {
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BiddingAwardItemId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingAwardId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    BiddingOfferId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOrderItems", x => new { x.OrderId, x.BiddingAwardItemId });
                    table.CheckConstraint("CK_BiddingOrderItems_Award", "[BiddingAwardId] > 0");
                    table.CheckConstraint("CK_BiddingOrderItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_BiddingOrderItems_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_BiddingOrderItems_UnitPrice", "[UnitPrice] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingOrderItems_BiddingAwardItems_BiddingAwardItemId_BiddingAwardId_SupplierId_BiddingOfferId_BiddingRequestItemId",
                        columns: x => new { x.BiddingAwardItemId, x.BiddingAwardId, x.SupplierId, x.BiddingOfferId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingAwardItems",
                        principalColumns: new[] { "Id", "BiddingAwardId", "SupplierId", "BiddingOfferId", "BiddingRequestItemId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingOrderItems_Orders_Order_Supplier_Award",
                        columns: x => new { x.OrderId, x.SupplierId, x.BiddingAwardId },
                        principalSchema: "dbo",
                        principalTable: "Orders",
                        principalColumns: new[] { "Id", "SupplierId", "BiddingAwardKey" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Orders_BiddingAward_Supplier",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "BiddingAwardId", "SupplierId" },
                unique: true,
                filter: "[BiddingAwardId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_BiddingAwardKey",
                schema: "dbo",
                table: "Orders",
                sql: "[BiddingAwardKey] = ISNULL([BiddingAwardId], CONVERT(bigint, 0))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_BiddingSource",
                schema: "dbo",
                table: "Orders",
                sql: "[BiddingAwardId] IS NULL OR ([BiddingAwardId] > 0 AND [CheckoutKey] IS NULL AND [IsPickupEnrolled] = 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BiddingRequests_Extensions",
                schema: "dbo",
                table: "BiddingRequests",
                sql: "[ExtensionCount] >= 0 AND [TotalExtensionMinutes] >= 0 AND [ExtensionCount] <= [TotalExtensionMinutes]");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingAwardId_BiddingRequestId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingAwardId", "BiddingRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingOfferId_BiddingRequestId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingOfferId", "BiddingRequestId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingOfferId_BiddingRequestId_SupplierId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingOfferId", "BiddingRequestId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingRequestId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingRequestId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "UX_BiddingAwardItems_Award_RequestItem",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingAwardId", "BiddingRequestItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_BiddingAwards_BiddingRequestId",
                schema: "dbo",
                table: "BiddingAwards",
                column: "BiddingRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOfferItems_BiddingRequestId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingOfferItems",
                columns: new[] { "BiddingRequestId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "UX_BiddingOfferItems_Offer_RequestItem",
                schema: "dbo",
                table: "BiddingOfferItems",
                columns: new[] { "BiddingOfferId", "BiddingRequestItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOffers_SupplierId",
                schema: "dbo",
                table: "BiddingOffers",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "UX_BiddingOffers_BiddingRequestId_SupplierId",
                schema: "dbo",
                table: "BiddingOffers",
                columns: new[] { "BiddingRequestId", "SupplierId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOrderItems_BiddingAwardItemId_BiddingAwardId_SupplierId_BiddingOfferId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingOrderItems",
                columns: new[] { "BiddingAwardItemId", "BiddingAwardId", "SupplierId", "BiddingOfferId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOrderItems_OrderId_SupplierId_BiddingAwardId",
                schema: "dbo",
                table: "BiddingOrderItems",
                columns: new[] { "OrderId", "SupplierId", "BiddingAwardId" });

            migrationBuilder.CreateIndex(
                name: "UX_BiddingOrderItems_BiddingAwardItemId",
                schema: "dbo",
                table: "BiddingOrderItems",
                column: "BiddingAwardItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_BiddingRequestExtensions_Request_Number",
                schema: "dbo",
                table: "BiddingRequestExtensions",
                columns: new[] { "BiddingRequestId", "ExtensionNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_BiddingAwards_BiddingAwardId",
                schema: "dbo",
                table: "Orders",
                column: "BiddingAwardId",
                principalSchema: "dbo",
                principalTable: "BiddingAwards",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_BiddingAwards_BiddingAwardId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropTable(
                name: "BiddingOrderItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingRequestExtensions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingAwardItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingAwards",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingOfferItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingOffers",
                schema: "dbo");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Orders_Id_SupplierId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Orders_Id_SupplierId_BiddingAwardKey",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "UX_Orders_BiddingAward_Supplier",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_BiddingAwardKey",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_BiddingSource",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BiddingRequests_Extensions",
                schema: "dbo",
                table: "BiddingRequests");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_BiddingRequestItems_BiddingRequestId_Id",
                schema: "dbo",
                table: "BiddingRequestItems");

            migrationBuilder.DropColumn(
                name: "BiddingAwardId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "BiddingAwardKey",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ExtensionCount",
                schema: "dbo",
                table: "BiddingRequests");

            migrationBuilder.DropColumn(
                name: "TotalExtensionMinutes",
                schema: "dbo",
                table: "BiddingRequests");
        }
    }
}
