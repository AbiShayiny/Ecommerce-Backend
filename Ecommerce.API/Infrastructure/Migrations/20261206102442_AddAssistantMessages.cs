using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "LastMessageSequence",
                schema: "dbo",
                table: "AssistantConversations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessingLeaseExpiresAtUtc",
                schema: "dbo",
                table: "AssistantConversations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProcessingLeaseId",
                schema: "dbo",
                table: "AssistantConversations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AssistantMessages",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SequenceNumber = table.Column<long>(type: "bigint", nullable: false),
                    Role = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssistantMessages", x => x.Id);
                    table.CheckConstraint("CK_AssistantMessages_Content", "LEN(LTRIM(RTRIM([Content]))) > 0");
                    table.CheckConstraint("CK_AssistantMessages_Role", "[Role] IN ('Buyer', 'Assistant')");
                    table.CheckConstraint("CK_AssistantMessages_SequenceNumber", "[SequenceNumber] > 0");
                    table.ForeignKey(
                        name: "FK_AssistantMessages_AssistantConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "dbo",
                        principalTable: "AssistantConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AssistantConversations_LastMessageSequence",
                schema: "dbo",
                table: "AssistantConversations",
                sql: "[LastMessageSequence] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AssistantConversations_ProcessingLeasePair",
                schema: "dbo",
                table: "AssistantConversations",
                sql: "([ProcessingLeaseId] IS NULL AND [ProcessingLeaseExpiresAtUtc] IS NULL) OR ([ProcessingLeaseId] IS NOT NULL AND [ProcessingLeaseExpiresAtUtc] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_AssistantMessages_ConversationId_SequenceNumber",
                schema: "dbo",
                table: "AssistantMessages",
                columns: new[] { "ConversationId", "SequenceNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssistantMessages",
                schema: "dbo");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AssistantConversations_LastMessageSequence",
                schema: "dbo",
                table: "AssistantConversations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AssistantConversations_ProcessingLeasePair",
                schema: "dbo",
                table: "AssistantConversations");

            migrationBuilder.DropColumn(
                name: "LastMessageSequence",
                schema: "dbo",
                table: "AssistantConversations");

            migrationBuilder.DropColumn(
                name: "ProcessingLeaseExpiresAtUtc",
                schema: "dbo",
                table: "AssistantConversations");

            migrationBuilder.DropColumn(
                name: "ProcessingLeaseId",
                schema: "dbo",
                table: "AssistantConversations");
        }
    }
}
