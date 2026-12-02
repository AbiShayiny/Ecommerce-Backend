using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierCollectionInformation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CollectionAddress",
                schema: "dbo",
                table: "Suppliers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CollectionDetailsAttestedAtUtc",
                schema: "dbo",
                table: "Suppliers",
                type: "datetimeoffset(7)",
                precision: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CollectionDistrict",
                schema: "dbo",
                table: "Suppliers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CollectionInstructions",
                schema: "dbo",
                table: "Suppliers",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suppliers_CollectionAttestation",
                schema: "dbo",
                table: "Suppliers",
                sql: "([CollectionAddress] IS NULL AND [CollectionDistrict] IS NULL AND [CollectionDetailsAttestedAtUtc] IS NULL)\r\nOR ([CollectionAddress] IS NOT NULL AND [CollectionDistrict] IS NOT NULL AND [CollectionDetailsAttestedAtUtc] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suppliers_CollectionInstructions",
                schema: "dbo",
                table: "Suppliers",
                sql: "[CollectionInstructions] IS NULL OR ([CollectionAddress] IS NOT NULL AND [CollectionDistrict] IS NOT NULL AND [CollectionDetailsAttestedAtUtc] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF @@TRANCOUNT = 0 OR XACT_STATE() <> 1
                    THROW 51000, 'Supplier collection information rollback requires an active, committable transaction.', 1;

                IF EXISTS (
                    SELECT 1
                    FROM [dbo].[Suppliers] WITH (TABLOCKX, HOLDLOCK)
                    WHERE [CollectionAddress] IS NOT NULL
                       OR [CollectionDistrict] IS NOT NULL
                       OR [CollectionInstructions] IS NOT NULL
                       OR [CollectionDetailsAttestedAtUtc] IS NOT NULL
                )
                    THROW 51001, 'Rollback blocked because dropping the collection columns would delete Supplier collection information.', 1;
                """,
                suppressTransaction: false);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suppliers_CollectionAttestation",
                schema: "dbo",
                table: "Suppliers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suppliers_CollectionInstructions",
                schema: "dbo",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CollectionAddress",
                schema: "dbo",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CollectionDetailsAttestedAtUtc",
                schema: "dbo",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CollectionDistrict",
                schema: "dbo",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "CollectionInstructions",
                schema: "dbo",
                table: "Suppliers");
        }
    }
}
