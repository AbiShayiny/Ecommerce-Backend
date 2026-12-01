using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProductModerationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProductModerationAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousStatus = table.Column<int>(type: "int", nullable: false),
                    NewStatus = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductModerationAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductModerationAudits_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductModerationAudits_Product_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductModerationAudits_ActorUserId",
                schema: "dbo",
                table: "ProductModerationAudits",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductModerationAudits_ProductId",
                schema: "dbo",
                table: "ProductModerationAudits",
                column: "ProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF @@TRANCOUNT = 0
                    THROW 51000, 'Product moderation audit rollback requires a transaction.', 1;

                IF EXISTS (SELECT 1 FROM [dbo].[ProductModerationAudits] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51001, 'Rollback blocked because product moderation audit records exist.', 1;

                DROP TABLE [dbo].[ProductModerationAudits];
                """);
        }
    }
}
