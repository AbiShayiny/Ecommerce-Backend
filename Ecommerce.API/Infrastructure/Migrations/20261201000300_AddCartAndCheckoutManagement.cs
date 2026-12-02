using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCartAndCheckoutManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_BuyerUserId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.AddColumn<Guid>(
                name: "CheckoutKey",
                schema: "dbo",
                table: "Orders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Carts",
                schema: "dbo",
                columns: table => new
                {
                    BuyerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Carts", x => x.BuyerUserId);
                    table.ForeignKey(
                        name: "FK_Carts_AspNetUsers_BuyerUserId",
                        column: x => x.BuyerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OrderItems",
                schema: "dbo",
                columns: table => new
                {
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderItems", x => new { x.OrderId, x.ProductId });
                    table.CheckConstraint("CK_OrderItems_PositiveQuantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_OrderItems_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrderItems_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CartItems",
                schema: "dbo",
                columns: table => new
                {
                    BuyerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CartItems", x => new { x.BuyerUserId, x.ProductId });
                    table.CheckConstraint("CK_CartItems_PositiveQuantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_CartItems_Carts_BuyerUserId",
                        column: x => x.BuyerUserId,
                        principalSchema: "dbo",
                        principalTable: "Carts",
                        principalColumn: "BuyerUserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CartItems_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_BuyerUserId_CheckoutKey_SupplierId",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "BuyerUserId", "CheckoutKey", "SupplierId" },
                unique: true,
                filter: "[CheckoutKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CartItems_ProductId",
                schema: "dbo",
                table: "CartItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_ProductId",
                schema: "dbo",
                table: "OrderItems",
                column: "ProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [dbo].[Orders] WITH (TABLOCKX, HOLDLOCK) WHERE [CheckoutKey] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [dbo].[Carts] WITH (TABLOCKX, HOLDLOCK))
                   OR EXISTS (SELECT 1 FROM [dbo].[CartItems] WITH (TABLOCKX, HOLDLOCK))
                   OR EXISTS (SELECT 1 FROM [dbo].[OrderItems] WITH (TABLOCKX, HOLDLOCK))
                BEGIN
                    THROW 51003, 'Checkout rollback requires empty cart and order item tables and no stored checkout keys.', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CartItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "OrderItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Carts",
                schema: "dbo");

            migrationBuilder.DropIndex(
                name: "IX_Orders_BuyerUserId_CheckoutKey_SupplierId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CheckoutKey",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_BuyerUserId",
                schema: "dbo",
                table: "Orders",
                column: "BuyerUserId");
        }
    }
}
