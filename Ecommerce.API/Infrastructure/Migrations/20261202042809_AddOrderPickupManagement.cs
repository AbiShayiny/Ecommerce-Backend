using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderPickupManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CollectedAtUtc",
                schema: "dbo",
                table: "Orders",
                type: "datetimeoffset(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPickupEnrolled",
                schema: "dbo",
                table: "Orders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PickupCollectionAddress",
                schema: "dbo",
                table: "Orders",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PickupCollectionDistrict",
                schema: "dbo",
                table: "Orders",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PickupCollectionInstructions",
                schema: "dbo",
                table: "Orders",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReadyAtUtc",
                schema: "dbo",
                table: "Orders",
                type: "datetimeoffset(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_PickupEnrollment",
                schema: "dbo",
                table: "Orders",
                sql: "[IsPickupEnrolled] = 1\r\nOR ([PickupCollectionAddress] IS NULL AND [PickupCollectionDistrict] IS NULL\r\n    AND [PickupCollectionInstructions] IS NULL AND [ReadyAtUtc] IS NULL AND [CollectedAtUtc] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_PickupSnapshot",
                schema: "dbo",
                table: "Orders",
                sql: "([PickupCollectionAddress] IS NOT NULL AND [PickupCollectionDistrict] IS NOT NULL)\r\nOR ([PickupCollectionAddress] IS NULL AND [PickupCollectionDistrict] IS NULL\r\n    AND [PickupCollectionInstructions] IS NULL AND [ReadyAtUtc] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_PickupTimestamps",
                schema: "dbo",
                table: "Orders",
                sql: "[CollectedAtUtc] IS NULL OR ([ReadyAtUtc] IS NOT NULL AND [CollectedAtUtc] >= [ReadyAtUtc])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF @@TRANCOUNT = 0 OR XACT_STATE() <> 1
                    THROW 51000, 'Order pickup rollback requires an active, committable transaction.', 1;

                IF EXISTS (
                    SELECT 1
                    FROM [dbo].[Orders] WITH (TABLOCKX, HOLDLOCK)
                    WHERE [IsPickupEnrolled] = 1
                       OR [PickupCollectionAddress] IS NOT NULL
                       OR [PickupCollectionDistrict] IS NOT NULL
                       OR [PickupCollectionInstructions] IS NOT NULL
                       OR [ReadyAtUtc] IS NOT NULL
                       OR [CollectedAtUtc] IS NOT NULL
                )
                    THROW 51001, 'Rollback blocked because dropping the pickup columns would delete Order pickup information.', 1;
                """,
                suppressTransaction: false);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_PickupEnrollment",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_PickupSnapshot",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_PickupTimestamps",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CollectedAtUtc",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "IsPickupEnrolled",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PickupCollectionAddress",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PickupCollectionDistrict",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PickupCollectionInstructions",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ReadyAtUtc",
                schema: "dbo",
                table: "Orders");
        }
    }
}
