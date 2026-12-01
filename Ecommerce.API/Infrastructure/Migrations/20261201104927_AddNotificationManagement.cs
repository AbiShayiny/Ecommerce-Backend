using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Notifications",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecipientUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NotificationType = table.Column<short>(type: "smallint", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    IsRead = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    ReadAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    RelatedEntityType = table.Column<short>(type: "smallint", nullable: true),
                    RelatedEntityId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: true),
                    EventKey = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notifications", x => x.Id);
                    table.CheckConstraint("CK_Notifications_NotificationType", "[NotificationType] BETWEEN 1 AND 8");
                    table.CheckConstraint("CK_Notifications_ReadState", "([IsRead] = 0 AND [ReadAtUtc] IS NULL) OR ([IsRead] = 1 AND [ReadAtUtc] IS NOT NULL AND [ReadAtUtc] >= [CreatedAtUtc])");
                    table.CheckConstraint("CK_Notifications_RelatedEntity", "([RelatedEntityType] IS NULL AND [RelatedEntityId] IS NULL) OR ([RelatedEntityType] IS NOT NULL AND [RelatedEntityType] BETWEEN 1 AND 3 AND [RelatedEntityId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Notifications_AspNetUsers_RecipientUserId",
                        column: x => x.RecipientUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_Inbox",
                schema: "dbo",
                table: "Notifications",
                columns: new[] { "RecipientUserId", "CreatedAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RecipientUserId_NotificationType_EventKey",
                schema: "dbo",
                table: "Notifications",
                columns: new[] { "RecipientUserId", "NotificationType", "EventKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_Unread",
                schema: "dbo",
                table: "Notifications",
                columns: new[] { "RecipientUserId", "CreatedAtUtc", "Id" },
                descending: new[] { false, true, true },
                filter: "[IsRead] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF @@TRANCOUNT = 0
                    THROW 51000, 'Notifications rollback requires a transaction.', 1;

                IF EXISTS (SELECT 1 FROM [dbo].[Notifications] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51001, 'Rollback blocked because dropping Notifications would delete notification history.', 1;

                DROP TABLE [dbo].[Notifications];
                """);
        }
    }
}
