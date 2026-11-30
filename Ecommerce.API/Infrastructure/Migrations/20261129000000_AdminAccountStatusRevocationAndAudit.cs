using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AdminAccountStatusRevocationAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "TokenVersion",
                table: "AspNetUsers",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_TokenVersion_Nonnegative",
                table: "AspNetUsers",
                sql: "[TokenVersion] >= 0");

            migrationBuilder.CreateTable(
                name: "AdminAccountStatusAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NewIsActive = table.Column<bool>(type: "bit", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PreviousIsActive = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    TargetUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminAccountStatusAudits", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminAccountStatusAudits_TargetUserId_OccurredAtUtc",
                schema: "dbo",
                table: "AdminAccountStatusAudits",
                columns: new[] { "TargetUserId", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AdminAccountStatusAudits", schema: "dbo");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_TokenVersion_Nonnegative", table: "AspNetUsers");

            migrationBuilder.DropColumn(name: "TokenVersion", table: "AspNetUsers");
        }
    }
}
