using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierBiddingOperationReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SupplierUserId",
                table: "BiddingOperationReceipts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOperationReceipts_SupplierUserId_BiddingRequestId",
                table: "BiddingOperationReceipts",
                columns: new[] { "SupplierUserId", "BiddingRequestId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BiddingOperationReceipts_SupplierUserId_BiddingRequestId",
                table: "BiddingOperationReceipts");

            migrationBuilder.DropColumn(
                name: "SupplierUserId",
                table: "BiddingOperationReceipts");
        }
    }
}
