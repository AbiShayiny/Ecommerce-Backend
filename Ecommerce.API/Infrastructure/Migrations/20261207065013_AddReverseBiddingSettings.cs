using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddReverseBiddingSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReverseBiddingSettingsVersions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PreviousVersionId = table.Column<long>(type: "bigint", nullable: true),
                    MinimumDurationMinutes = table.Column<int>(type: "int", nullable: false),
                    MaximumDurationMinutes = table.Column<int>(type: "int", nullable: false),
                    DefaultDurationMinutes = table.Column<int>(type: "int", nullable: false),
                    AwardWindowMinutes = table.Column<int>(type: "int", nullable: false),
                    AllowScheduledBidding = table.Column<bool>(type: "bit", nullable: false),
                    AllowExtensions = table.Column<bool>(type: "bit", nullable: false),
                    MaximumExtensions = table.Column<int>(type: "int", nullable: false),
                    MaximumExtensionMinutes = table.Column<int>(type: "int", nullable: false),
                    EnableDeadlineReminders = table.Column<bool>(type: "bit", nullable: false),
                    ReminderBeforeMinutes = table.Column<int>(type: "int", nullable: false),
                    EffectiveAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    ChangedByAdminUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ChangeReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReverseBiddingSettingsVersions", x => x.Id);
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_ChangeReason", "LEN(LTRIM(RTRIM([ChangeReason]))) > 0");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_Durations", "[MinimumDurationMinutes] > 0 AND [MinimumDurationMinutes] <= [DefaultDurationMinutes]\nAND [DefaultDurationMinutes] <= [MaximumDurationMinutes]\nAND [MaximumDurationMinutes] <= 525600\nAND [AwardWindowMinutes] BETWEEN 1 AND 525600");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_Extensions", "[MaximumExtensions] BETWEEN 0 AND 1000\nAND [MaximumExtensionMinutes] BETWEEN 0 AND [MaximumDurationMinutes]\nAND ([AllowExtensions] = 0 OR ([MaximumExtensions] > 0 AND [MaximumExtensionMinutes] > 0))");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_History", "([Id] = 1 AND [PreviousVersionId] IS NULL AND [ChangedByAdminUserId] IS NULL)\nOR ([PreviousVersionId] IS NOT NULL AND [PreviousVersionId] < [Id]\n    AND [ChangedByAdminUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_Reminders", "[ReminderBeforeMinutes] BETWEEN 0 AND 525600\nAND ([EnableDeadlineReminders] = 0 OR\n    ([ReminderBeforeMinutes] > 0 AND [ReminderBeforeMinutes] < [MinimumDurationMinutes]))");
                    table.ForeignKey(
                        name: "FK_ReverseBiddingSettingsVersions_AspNetUsers_ChangedByAdminUserId",
                        column: x => x.ChangedByAdminUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReverseBiddingSettingsVersions_ReverseBiddingSettingsVersions_PreviousVersionId",
                        column: x => x.PreviousVersionId,
                        principalSchema: "dbo",
                        principalTable: "ReverseBiddingSettingsVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "dbo",
                table: "ReverseBiddingSettingsVersions",
                columns: new[] { "Id", "AllowExtensions", "AllowScheduledBidding", "AwardWindowMinutes", "ChangeReason", "ChangedByAdminUserId", "DefaultDurationMinutes", "EffectiveAtUtc", "EnableDeadlineReminders", "MaximumDurationMinutes", "MaximumExtensionMinutes", "MaximumExtensions", "MinimumDurationMinutes", "PreviousVersionId", "ReminderBeforeMinutes" },
                values: new object[] { 1L, true, true, 2880, "Initial system configuration", null, 1440, new DateTimeOffset(new DateTime(2026, 12, 7, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, 10080, 1440, 1, 60, null, 30 });

            migrationBuilder.CreateIndex(
                name: "IX_ReverseBiddingSettingsVersions_ChangedByAdminUserId",
                schema: "dbo",
                table: "ReverseBiddingSettingsVersions",
                column: "ChangedByAdminUserId");

            migrationBuilder.CreateIndex(
                name: "UX_ReverseBiddingSettingsVersions_PreviousVersionId",
                schema: "dbo",
                table: "ReverseBiddingSettingsVersions",
                column: "PreviousVersionId",
                unique: true,
                filter: "[PreviousVersionId] IS NOT NULL");

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [dbo].[TR_ReverseBiddingSettingsVersions_Immutable]
                ON [dbo].[ReverseBiddingSettingsVersions]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51000, ''Bidding settings versions are immutable.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReverseBiddingSettingsVersions",
                schema: "dbo");
        }
    }
}
