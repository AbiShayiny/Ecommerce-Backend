using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBuyerBiddingRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BiddingRequests",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BuyerId = table.Column<int>(type: "int", nullable: false),
                    SettingsVersionId = table.Column<long>(type: "bigint", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DeliveryLocation = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    TargetBudget = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: true),
                    RequestedStartAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    StartAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingRequests", x => x.Id);
                    table.CheckConstraint("CK_BiddingRequests_Budget", "[TargetBudget] IS NULL OR [TargetBudget] > 0");
                    table.CheckConstraint("CK_BiddingRequests_Cancellation", "([Status] = 4 AND [CancelledAtUtc] IS NOT NULL AND [CancelledAtUtc] >= [PublishedAtUtc]\n    AND [CancellationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancellationReason]))) > 0)\nOR ([Status] <> 4 AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL)");
                    table.CheckConstraint("CK_BiddingRequests_Duration", "[DurationMinutes] IS NULL OR [DurationMinutes] BETWEEN 1 AND 525600");
                    table.CheckConstraint("CK_BiddingRequests_Publication", "([Status] = 0 AND [SettingsVersionId] IS NULL AND [StartAtUtc] IS NULL\n    AND [EndAtUtc] IS NULL AND [PublishedAtUtc] IS NULL)\nOR ([Status] BETWEEN 1 AND 6 AND [SettingsVersionId] IS NOT NULL\n    AND [DurationMinutes] IS NOT NULL AND [StartAtUtc] IS NOT NULL\n    AND [EndAtUtc] IS NOT NULL AND [PublishedAtUtc] IS NOT NULL\n    AND [StartAtUtc] >= [PublishedAtUtc] AND [EndAtUtc] > [StartAtUtc])");
                    table.ForeignKey(
                        name: "FK_BiddingRequests_Buyers_BuyerId",
                        column: x => x.BuyerId,
                        principalTable: "Buyers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingRequests_ReverseBiddingSettingsVersions_SettingsVersionId",
                        column: x => x.SettingsVersionId,
                        principalSchema: "dbo",
                        principalTable: "ReverseBiddingSettingsVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingRequestItems",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    ReferenceProductId = table.Column<int>(type: "int", nullable: true),
                    ProductName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Specifications = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    TargetBudget = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingRequestItems", x => x.Id);
                    table.CheckConstraint("CK_BiddingRequestItems_Budget", "[TargetBudget] IS NULL OR [TargetBudget] > 0");
                    table.CheckConstraint("CK_BiddingRequestItems_Order", "[DisplayOrder] BETWEEN 0 AND 24");
                    table.CheckConstraint("CK_BiddingRequestItems_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingRequestItems_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BiddingRequestItems_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingRequestItems_Product_ReferenceProductId",
                        column: x => x.ReferenceProductId,
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingRequestItems_BiddingRequestId_DisplayOrder",
                schema: "dbo",
                table: "BiddingRequestItems",
                columns: new[] { "BiddingRequestId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingRequestItems_CategoryId",
                schema: "dbo",
                table: "BiddingRequestItems",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingRequestItems_ReferenceProductId",
                schema: "dbo",
                table: "BiddingRequestItems",
                column: "ReferenceProductId");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingRequests_BuyerId_CreatedAtUtc_Id",
                schema: "dbo",
                table: "BiddingRequests",
                columns: new[] { "BuyerId", "CreatedAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingRequests_SettingsVersionId",
                schema: "dbo",
                table: "BiddingRequests",
                column: "SettingsVersionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BiddingRequestItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingRequests",
                schema: "dbo");
        }
    }
}
