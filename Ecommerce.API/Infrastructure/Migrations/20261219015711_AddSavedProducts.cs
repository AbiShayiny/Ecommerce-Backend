using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSavedProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SavedProducts",
                schema: "dbo",
                columns: table => new
                {
                    BuyerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    SavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedProducts", x => new { x.BuyerUserId, x.ProductId });
                    table.ForeignKey(
                        name: "FK_SavedProducts_AspNetUsers_BuyerUserId",
                        column: x => x.BuyerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SavedProducts_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // The initial ReverseBiddingSettingsVersions row (Id 1) is already inserted by
            // AddBiddingIntegration via SQL; only the model snapshot was missing it.

            migrationBuilder.CreateIndex(
                name: "IX_SavedProducts_BuyerUserId_SavedAtUtc",
                schema: "dbo",
                table: "SavedProducts",
                columns: new[] { "BuyerUserId", "SavedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SavedProducts_ProductId",
                schema: "dbo",
                table: "SavedProducts",
                column: "ProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SavedProducts",
                schema: "dbo");
        }
    }
}
