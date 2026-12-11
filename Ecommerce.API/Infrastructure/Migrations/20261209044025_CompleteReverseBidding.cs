using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CompleteReverseBidding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderId_ProductId",
                schema: "dbo",
                table: "Reviews");

            migrationBuilder.DropPrimaryKey(
                name: "PK_OrderItems",
                schema: "dbo",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_NotificationType",
                schema: "dbo",
                table: "Notifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_RelatedEntity",
                schema: "dbo",
                table: "Notifications");

            migrationBuilder.AddColumn<int>(
                name: "OrderLineNumber",
                schema: "dbo",
                table: "Reviews",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "LineNumber",
                schema: "dbo",
                table: "OrderItems",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiredAtUtc",
                schema: "dbo",
                table: "BiddingRequests",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_OrderItems",
                schema: "dbo",
                table: "OrderItems",
                columns: new[] { "OrderId", "ProductId", "LineNumber" });

            migrationBuilder.CreateTable(
                name: "BiddingAwards",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    AwardedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AwardedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    MerchandiseTotal = table.Column<decimal>(type: "decimal(20,2)", precision: 20, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingAwards", x => x.Id);
                    table.CheckConstraint("CK_BiddingAwards_Total", "[MerchandiseTotal] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingAwards_AspNetUsers_AwardedByUserId",
                        column: x => x.AwardedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwards_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingLifecycleWork",
                schema: "dbo",
                columns: table => new
                {
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    NextAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OpeningHandled = table.Column<bool>(type: "bit", nullable: false),
                    ClosureHandled = table.Column<bool>(type: "bit", nullable: false),
                    RemindedDeadlineUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingLifecycleWork", x => x.BiddingRequestId);
                    table.ForeignKey(
                        name: "FK_BiddingLifecycleWork_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingAwardItems",
                schema: "dbo",
                columns: table => new
                {
                    BiddingAwardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierBidId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierBidItemId = table.Column<long>(type: "bigint", nullable: false),
                    RevisionNumber = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingAwardItems", x => new { x.BiddingAwardId, x.BiddingRequestItemId });
                    table.CheckConstraint("CK_BiddingAwardItems_Amounts", "[Quantity] > 0 AND [UnitPrice] > 0 AND [LineTotal] = [Quantity] * [UnitPrice] AND [RevisionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingAwards_BiddingAwardId",
                        column: x => x.BiddingAwardId,
                        principalSchema: "dbo",
                        principalTable: "BiddingAwards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingRequestItems_BiddingRequestItemId",
                        column: x => x.BiddingRequestItemId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequestItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_SupplierBidItems_SupplierBidItemId",
                        column: x => x.SupplierBidItemId,
                        principalSchema: "dbo",
                        principalTable: "SupplierBidItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_SupplierBids_SupplierBidId",
                        column: x => x.SupplierBidId,
                        principalSchema: "dbo",
                        principalTable: "SupplierBids",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingOrderLinks",
                schema: "dbo",
                columns: table => new
                {
                    BiddingAwardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    SupplierBusinessName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOrderLinks", x => new { x.BiddingAwardId, x.SupplierId });
                    table.ForeignKey(
                        name: "FK_BiddingOrderLinks_BiddingAwards_BiddingAwardId",
                        column: x => x.BiddingAwardId,
                        principalSchema: "dbo",
                        principalTable: "BiddingAwards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingOrderLinks_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingOrderLinks_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderId_ProductId_OrderLineNumber",
                schema: "dbo",
                table: "Reviews",
                columns: new[] { "OrderId", "ProductId", "OrderLineNumber" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderItems_LineNumber",
                schema: "dbo",
                table: "OrderItems",
                sql: "[LineNumber] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_NotificationType",
                schema: "dbo",
                table: "Notifications",
                sql: "[NotificationType] BETWEEN 1 AND 9");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_RelatedEntity",
                schema: "dbo",
                table: "Notifications",
                sql: "([RelatedEntityType] IS NULL AND [RelatedEntityId] IS NULL) OR ([RelatedEntityType] IS NOT NULL AND [RelatedEntityType] BETWEEN 1 AND 4 AND [RelatedEntityId] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BiddingRequests_Expiration",
                schema: "dbo",
                table: "BiddingRequests",
                sql: "[ExpiredAtUtc] IS NULL OR ([Status] = 6 AND [EndAtUtc] IS NOT NULL AND [ExpiredAtUtc] >= [EndAtUtc])");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingAwardItems",
                column: "BiddingRequestItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_ProductId",
                schema: "dbo",
                table: "BiddingAwardItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_SupplierBidId",
                schema: "dbo",
                table: "BiddingAwardItems",
                column: "SupplierBidId");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_SupplierBidItemId",
                schema: "dbo",
                table: "BiddingAwardItems",
                column: "SupplierBidItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_SupplierId",
                schema: "dbo",
                table: "BiddingAwardItems",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwards_AwardedByUserId",
                schema: "dbo",
                table: "BiddingAwards",
                column: "AwardedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwards_BiddingRequestId",
                schema: "dbo",
                table: "BiddingAwards",
                column: "BiddingRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingLifecycleWork_NextAtUtc_BiddingRequestId",
                schema: "dbo",
                table: "BiddingLifecycleWork",
                columns: new[] { "NextAtUtc", "BiddingRequestId" },
                filter: "[NextAtUtc] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOrderLinks_OrderId",
                schema: "dbo",
                table: "BiddingOrderLinks",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOrderLinks_SupplierId",
                schema: "dbo",
                table: "BiddingOrderLinks",
                column: "SupplierId");

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderId_ProductId_OrderLineNumber",
                schema: "dbo",
                table: "Reviews",
                columns: new[] { "OrderId", "ProductId", "OrderLineNumber" },
                principalSchema: "dbo",
                principalTable: "OrderItems",
                principalColumns: new[] { "OrderId", "ProductId", "LineNumber" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                INSERT dbo.BiddingLifecycleWork (BiddingRequestId, NextAtUtc, OpeningHandled, ClosureHandled, RemindedDeadlineUtc)
                SELECT Id, StartAtUtc, 0, 0, NULL
                FROM dbo.BiddingRequests WHERE Status IN (1, 2, 3);
                """);

            foreach (var table in new[] { "BiddingAwards", "BiddingAwardItems", "BiddingOrderLinks" })
                migrationBuilder.Sql($"""
                    EXEC(N'CREATE TRIGGER [dbo].[TR_{table}_Immutable] ON [dbo].[{table}]
                        AFTER UPDATE, DELETE AS
                        BEGIN
                            SET NOCOUNT ON;
                            IF EXISTS (SELECT 1 FROM deleted)
                                THROW 51004, ''Bidding award history is immutable.'', 1;
                        END');
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.BiddingAwards WITH (TABLOCKX, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM dbo.BiddingRequests WITH (TABLOCKX, HOLDLOCK) WHERE ExpiredAtUtc IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM dbo.OrderItems WITH (TABLOCKX, HOLDLOCK) WHERE LineNumber <> 0)
                    THROW 51005, 'Cannot downgrade while bidding award or expiration history exists.', 1;
                IF EXISTS (SELECT 1 FROM dbo.Notifications WITH (TABLOCKX, HOLDLOCK)
                    WHERE NotificationType = 9 OR RelatedEntityType = 4)
                    THROW 51006, 'Cannot downgrade while bidding notifications exist.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderId_ProductId_OrderLineNumber",
                schema: "dbo",
                table: "Reviews");

            migrationBuilder.DropTable(
                name: "BiddingAwardItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingLifecycleWork",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingOrderLinks",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingAwards",
                schema: "dbo");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderId_ProductId_OrderLineNumber",
                schema: "dbo",
                table: "Reviews");

            migrationBuilder.DropPrimaryKey(
                name: "PK_OrderItems",
                schema: "dbo",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderItems_LineNumber",
                schema: "dbo",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_NotificationType",
                schema: "dbo",
                table: "Notifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Notifications_RelatedEntity",
                schema: "dbo",
                table: "Notifications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BiddingRequests_Expiration",
                schema: "dbo",
                table: "BiddingRequests");

            migrationBuilder.DropColumn(
                name: "OrderLineNumber",
                schema: "dbo",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "LineNumber",
                schema: "dbo",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "ExpiredAtUtc",
                schema: "dbo",
                table: "BiddingRequests");

            migrationBuilder.AddPrimaryKey(
                name: "PK_OrderItems",
                schema: "dbo",
                table: "OrderItems",
                columns: new[] { "OrderId", "ProductId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_NotificationType",
                schema: "dbo",
                table: "Notifications",
                sql: "[NotificationType] BETWEEN 1 AND 8");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Notifications_RelatedEntity",
                schema: "dbo",
                table: "Notifications",
                sql: "([RelatedEntityType] IS NULL AND [RelatedEntityId] IS NULL) OR ([RelatedEntityType] IS NOT NULL AND [RelatedEntityType] BETWEEN 1 AND 3 AND [RelatedEntityId] IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderId_ProductId",
                schema: "dbo",
                table: "Reviews",
                columns: new[] { "OrderId", "ProductId" },
                principalSchema: "dbo",
                principalTable: "OrderItems",
                principalColumns: new[] { "OrderId", "ProductId" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
