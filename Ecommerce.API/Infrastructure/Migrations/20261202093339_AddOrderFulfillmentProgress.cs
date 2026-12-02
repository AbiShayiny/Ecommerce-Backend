using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderFulfillmentProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                schema: "dbo",
                table: "Orders",
                type: "datetimeoffset(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PreparingAtUtc",
                schema: "dbo",
                table: "Orders",
                type: "datetimeoffset(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_FulfillmentTimestamps",
                schema: "dbo",
                table: "Orders",
                sql: "([PreparingAtUtc] IS NULL OR ([IsPickupEnrolled] = 1\n    AND ([CreatedAtUtc] IS NULL OR [PreparingAtUtc] >= [CreatedAtUtc])\n    AND ([ReadyAtUtc] IS NULL OR [ReadyAtUtc] >= [PreparingAtUtc])))\nAND ([CreatedAtUtc] IS NULL OR [ReadyAtUtc] IS NULL OR [ReadyAtUtc] >= [CreatedAtUtc])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF @@TRANCOUNT = 0 OR XACT_STATE() <> 1
                    THROW 51000, 'Fulfillment rollback requires an active, committable transaction.', 1;

                IF EXISTS (
                    SELECT 1 FROM [dbo].[Orders] WITH (TABLOCKX, HOLDLOCK)
                    WHERE [CreatedAtUtc] IS NOT NULL OR [PreparingAtUtc] IS NOT NULL
                )
                    THROW 51001, 'Rollback blocked because Orders contain recorded fulfillment timestamps.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_FulfillmentTimestamps",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PreparingAtUtc",
                schema: "dbo",
                table: "Orders");
        }
    }
}
