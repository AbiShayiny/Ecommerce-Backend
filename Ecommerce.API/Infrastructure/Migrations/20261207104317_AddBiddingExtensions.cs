using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBiddingExtensions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BiddingExtensions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    ExtensionNumber = table.Column<int>(type: "int", nullable: false),
                    PreviousEndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    NewEndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExtensionMinutes = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ExtendedByBuyerId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingExtensions", x => x.Id);
                    table.CheckConstraint("CK_BiddingExtensions_Duration", "[ExtensionMinutes] BETWEEN 1 AND 525600\nAND [NewEndAtUtc] > [PreviousEndAtUtc]\nAND [NewEndAtUtc] = DATEADD(minute, [ExtensionMinutes], [PreviousEndAtUtc])\nAND [CreatedAtUtc] < [PreviousEndAtUtc]");
                    table.CheckConstraint("CK_BiddingExtensions_Number", "[ExtensionNumber] > 0");
                    table.CheckConstraint("CK_BiddingExtensions_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_BiddingExtensions_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingExtensions_Buyers_ExtendedByBuyerId",
                        column: x => x.ExtendedByBuyerId,
                        principalTable: "Buyers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingExtensions_BiddingRequestId_ExtensionNumber",
                schema: "dbo",
                table: "BiddingExtensions",
                columns: new[] { "BiddingRequestId", "ExtensionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingExtensions_ExtendedByBuyerId",
                schema: "dbo",
                table: "BiddingExtensions",
                column: "ExtendedByBuyerId");

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [dbo].[TR_BiddingExtensions_Immutable]
                ON [dbo].[BiddingExtensions]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51002, ''Bidding extensions are immutable.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [dbo].[BiddingExtensions] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51003, 'Cannot remove bidding extension history while extended deadlines are in use.', 1;
                """);

            migrationBuilder.DropTable(
                name: "BiddingExtensions",
                schema: "dbo");
        }
    }
}
