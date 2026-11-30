using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuthSessions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastActivityAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IdleExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AbsoluteExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevocationReason = table.Column<byte>(type: "tinyint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuthSessions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AuthRefreshTokens",
                schema: "dbo",
                columns: table => new
                {
                    TokenHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ConsumedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthRefreshTokens", x => x.TokenHash);
                    table.ForeignKey(
                        name: "FK_AuthRefreshTokens_AuthSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "dbo",
                        principalTable: "AuthSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthRefreshTokens_SessionId",
                schema: "dbo",
                table: "AuthRefreshTokens",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "UX_AuthRefreshTokens_UnconsumedSession",
                schema: "dbo",
                table: "AuthRefreshTokens",
                column: "SessionId",
                unique: true,
                filter: "[ConsumedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_AbsoluteExpiresAtUtc",
                schema: "dbo",
                table: "AuthSessions",
                column: "AbsoluteExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_IdleExpiresAtUtc",
                schema: "dbo",
                table: "AuthSessions",
                column: "IdleExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_RevokedAtUtc",
                schema: "dbo",
                table: "AuthSessions",
                column: "RevokedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_UserId",
                schema: "dbo",
                table: "AuthSessions",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthRefreshTokens",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AuthSessions",
                schema: "dbo");
        }
    }
}
