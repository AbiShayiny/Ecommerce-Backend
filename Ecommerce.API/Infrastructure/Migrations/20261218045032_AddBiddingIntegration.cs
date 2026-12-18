using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBiddingIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "BiddingAwardId",
                schema: "dbo",
                table: "Orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "BiddingAwardKey",
                schema: "dbo",
                table: "Orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Orders_Id_SupplierId",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "Id", "SupplierId" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Orders_Id_SupplierId_BiddingAwardKey",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "Id", "SupplierId", "BiddingAwardKey" });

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
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_Durations", "[MinimumDurationMinutes] > 0 AND [MinimumDurationMinutes] <= [DefaultDurationMinutes]\r\nAND [DefaultDurationMinutes] <= [MaximumDurationMinutes]\r\nAND [MaximumDurationMinutes] <= 525600\r\nAND [AwardWindowMinutes] BETWEEN 1 AND 525600");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_Extensions", "[MaximumExtensions] BETWEEN 0 AND 1000\r\nAND [MaximumExtensionMinutes] BETWEEN 0 AND [MaximumDurationMinutes]\r\nAND ([AllowExtensions] = 0 OR ([MaximumExtensions] > 0 AND [MaximumExtensionMinutes] > 0))");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_History", "([Id] = 1 AND [PreviousVersionId] IS NULL AND [ChangedByAdminUserId] IS NULL)\r\nOR ([PreviousVersionId] IS NOT NULL AND [PreviousVersionId] < [Id]\r\n    AND [ChangedByAdminUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_ReverseBiddingSettingsVersions_Reminders", "[ReminderBeforeMinutes] BETWEEN 0 AND 525600\r\nAND ([EnableDeadlineReminders] = 0 OR\r\n    ([ReminderBeforeMinutes] > 0 AND [ReminderBeforeMinutes] < [MinimumDurationMinutes]))");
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
                    ExtensionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    TotalExtensionMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingRequests", x => x.Id);
                    table.CheckConstraint("CK_BiddingRequests_Budget", "[TargetBudget] IS NULL OR [TargetBudget] > 0");
                    table.CheckConstraint("CK_BiddingRequests_Cancellation", "([Status] = 4 AND [CancelledAtUtc] IS NOT NULL AND [CancelledAtUtc] >= [PublishedAtUtc]\r\n    AND [CancellationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancellationReason]))) > 0)\r\nOR ([Status] <> 4 AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL)");
                    table.CheckConstraint("CK_BiddingRequests_Duration", "[DurationMinutes] IS NULL OR [DurationMinutes] BETWEEN 1 AND 525600");
                    table.CheckConstraint("CK_BiddingRequests_Extensions", "[ExtensionCount] >= 0 AND [TotalExtensionMinutes] >= 0 AND [ExtensionCount] <= [TotalExtensionMinutes]");
                    table.CheckConstraint("CK_BiddingRequests_Publication", "([Status] = 0 AND [SettingsVersionId] IS NULL AND [StartAtUtc] IS NULL\r\n    AND [EndAtUtc] IS NULL AND [PublishedAtUtc] IS NULL)\r\nOR ([Status] BETWEEN 1 AND 6 AND [SettingsVersionId] IS NOT NULL\r\n    AND [DurationMinutes] IS NOT NULL AND [StartAtUtc] IS NOT NULL\r\n    AND [EndAtUtc] IS NOT NULL AND [PublishedAtUtc] IS NOT NULL\r\n    AND [StartAtUtc] >= [PublishedAtUtc] AND [EndAtUtc] > [StartAtUtc])");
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
                name: "BiddingAwards",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AwardedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingAwards", x => x.Id);
                    table.UniqueConstraint("AK_BiddingAwards_Id_BiddingRequestId", x => new { x.Id, x.BiddingRequestId });
                    table.CheckConstraint("CK_BiddingAwards_Currency", "LEN([Currency]) = 3");
                    table.CheckConstraint("CK_BiddingAwards_TotalAmount", "[TotalAmount] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingAwards_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingOffers",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOffers", x => x.Id);
                    table.UniqueConstraint("AK_BiddingOffers_Id_BiddingRequestId", x => new { x.Id, x.BiddingRequestId });
                    table.UniqueConstraint("AK_BiddingOffers_Id_BiddingRequestId_SupplierId", x => new { x.Id, x.BiddingRequestId, x.SupplierId });
                    table.CheckConstraint("CK_BiddingOffers_Currency", "LEN([Currency]) = 3");
                    table.CheckConstraint("CK_BiddingOffers_Status", "[Status] IN (1, 2)");
                    table.CheckConstraint("CK_BiddingOffers_Timestamps", "[UpdatedAtUtc] >= [CreatedAtUtc]");
                    table.CheckConstraint("CK_BiddingOffers_TotalAmount", "[TotalAmount] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingOffers_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingOffers_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingRequestExtensions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    ExtensionNumber = table.Column<int>(type: "int", nullable: false),
                    ExtensionMinutes = table.Column<int>(type: "int", nullable: false),
                    PreviousEndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    NewEndAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingRequestExtensions", x => x.Id);
                    table.CheckConstraint("CK_BiddingRequestExtensions_Deadline", "[NewEndAtUtc] > [PreviousEndAtUtc]");
                    table.CheckConstraint("CK_BiddingRequestExtensions_Duration", "DATEDIFF_BIG(SECOND, [PreviousEndAtUtc], [NewEndAtUtc]) = CONVERT(bigint, [ExtensionMinutes]) * 60");
                    table.CheckConstraint("CK_BiddingRequestExtensions_Minutes", "[ExtensionMinutes] > 0");
                    table.CheckConstraint("CK_BiddingRequestExtensions_Number", "[ExtensionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingRequestExtensions_BiddingRequests_BiddingRequestId",
                        column: x => x.BiddingRequestId,
                        principalSchema: "dbo",
                        principalTable: "BiddingRequests",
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
                    table.UniqueConstraint("AK_BiddingRequestItems_BiddingRequestId_Id", x => new { x.BiddingRequestId, x.Id });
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

            migrationBuilder.CreateTable(
                name: "BiddingOfferItems",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingOfferId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOfferItems", x => x.Id);
                    table.UniqueConstraint("AK_BiddingOfferItems_BiddingOfferId_BiddingRequestId_BiddingRequestItemId", x => new { x.BiddingOfferId, x.BiddingRequestId, x.BiddingRequestItemId });
                    table.CheckConstraint("CK_BiddingOfferItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_BiddingOfferItems_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_BiddingOfferItems_UnitPrice", "[UnitPrice] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingOfferItems_BiddingOffers_BiddingOfferId_BiddingRequestId",
                        columns: x => new { x.BiddingOfferId, x.BiddingRequestId },
                        principalSchema: "dbo",
                        principalTable: "BiddingOffers",
                        principalColumns: new[] { "Id", "BiddingRequestId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BiddingOfferItems_BiddingRequestItems_BiddingRequestId_BiddingRequestItemId",
                        columns: x => new { x.BiddingRequestId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingRequestItems",
                        principalColumns: new[] { "BiddingRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingAwardItems",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BiddingAwardId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingOfferId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingAwardItems", x => x.Id);
                    table.UniqueConstraint("AK_BiddingAwardItems_Id_BiddingAwardId_SupplierId_BiddingOfferId_BiddingRequestItemId", x => new { x.Id, x.BiddingAwardId, x.SupplierId, x.BiddingOfferId, x.BiddingRequestItemId });
                    table.CheckConstraint("CK_BiddingAwardItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_BiddingAwardItems_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_BiddingAwardItems_UnitPrice", "[UnitPrice] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingAwards_BiddingAwardId_BiddingRequestId",
                        columns: x => new { x.BiddingAwardId, x.BiddingRequestId },
                        principalSchema: "dbo",
                        principalTable: "BiddingAwards",
                        principalColumns: new[] { "Id", "BiddingRequestId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingOfferItems_BiddingOfferId_BiddingRequestId_BiddingRequestItemId",
                        columns: x => new { x.BiddingOfferId, x.BiddingRequestId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingOfferItems",
                        principalColumns: new[] { "BiddingOfferId", "BiddingRequestId", "BiddingRequestItemId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingOffers_BiddingOfferId_BiddingRequestId_SupplierId",
                        columns: x => new { x.BiddingOfferId, x.BiddingRequestId, x.SupplierId },
                        principalSchema: "dbo",
                        principalTable: "BiddingOffers",
                        principalColumns: new[] { "Id", "BiddingRequestId", "SupplierId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingAwardItems_BiddingRequestItems_BiddingRequestId_BiddingRequestItemId",
                        columns: x => new { x.BiddingRequestId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingRequestItems",
                        principalColumns: new[] { "BiddingRequestId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BiddingOrderItems",
                schema: "dbo",
                columns: table => new
                {
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BiddingAwardItemId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingAwardId = table.Column<long>(type: "bigint", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    BiddingOfferId = table.Column<long>(type: "bigint", nullable: false),
                    BiddingRequestItemId = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BiddingOrderItems", x => new { x.OrderId, x.BiddingAwardItemId });
                    table.CheckConstraint("CK_BiddingOrderItems_Award", "[BiddingAwardId] > 0");
                    table.CheckConstraint("CK_BiddingOrderItems_LineTotal", "[LineTotal] > 0 AND [LineTotal] = [UnitPrice] * [Quantity]");
                    table.CheckConstraint("CK_BiddingOrderItems_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_BiddingOrderItems_UnitPrice", "[UnitPrice] > 0");
                    table.ForeignKey(
                        name: "FK_BiddingOrderItems_BiddingAwardItems_BiddingAwardItemId_BiddingAwardId_SupplierId_BiddingOfferId_BiddingRequestItemId",
                        columns: x => new { x.BiddingAwardItemId, x.BiddingAwardId, x.SupplierId, x.BiddingOfferId, x.BiddingRequestItemId },
                        principalSchema: "dbo",
                        principalTable: "BiddingAwardItems",
                        principalColumns: new[] { "Id", "BiddingAwardId", "SupplierId", "BiddingOfferId", "BiddingRequestItemId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BiddingOrderItems_Orders_Order_Supplier_Award",
                        columns: x => new { x.OrderId, x.SupplierId, x.BiddingAwardId },
                        principalSchema: "dbo",
                        principalTable: "Orders",
                        principalColumns: new[] { "Id", "SupplierId", "BiddingAwardKey" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "dbo",
                table: "ReverseBiddingSettingsVersions",
                columns: new[] { "Id", "AllowExtensions", "AllowScheduledBidding", "AwardWindowMinutes", "ChangeReason", "ChangedByAdminUserId", "DefaultDurationMinutes", "EffectiveAtUtc", "EnableDeadlineReminders", "MaximumDurationMinutes", "MaximumExtensionMinutes", "MaximumExtensions", "MinimumDurationMinutes", "PreviousVersionId", "ReminderBeforeMinutes" },
                values: new object[] { 1L, true, true, 2880, "Initial system configuration", null, 1440, new DateTimeOffset(new DateTime(2026, 12, 7, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, 10080, 1440, 1, 60, null, 30 });

            migrationBuilder.CreateIndex(
                name: "UX_Orders_BiddingAward_Supplier",
                schema: "dbo",
                table: "Orders",
                columns: new[] { "BiddingAwardId", "SupplierId" },
                unique: true,
                filter: "[BiddingAwardId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_BiddingAwardKey",
                schema: "dbo",
                table: "Orders",
                sql: "[BiddingAwardKey] = ISNULL([BiddingAwardId], CONVERT(bigint, 0))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_BiddingSource",
                schema: "dbo",
                table: "Orders",
                sql: "[BiddingAwardId] IS NULL OR ([BiddingAwardId] > 0 AND [CheckoutKey] IS NULL AND [IsPickupEnrolled] = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingAwardId_BiddingRequestId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingAwardId", "BiddingRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingOfferId_BiddingRequestId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingOfferId", "BiddingRequestId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingOfferId_BiddingRequestId_SupplierId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingOfferId", "BiddingRequestId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingAwardItems_BiddingRequestId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingRequestId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "UX_BiddingAwardItems_Award_RequestItem",
                schema: "dbo",
                table: "BiddingAwardItems",
                columns: new[] { "BiddingAwardId", "BiddingRequestItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_BiddingAwards_BiddingRequestId",
                schema: "dbo",
                table: "BiddingAwards",
                column: "BiddingRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOfferItems_BiddingRequestId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingOfferItems",
                columns: new[] { "BiddingRequestId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "UX_BiddingOfferItems_Offer_RequestItem",
                schema: "dbo",
                table: "BiddingOfferItems",
                columns: new[] { "BiddingOfferId", "BiddingRequestItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOffers_SupplierId",
                schema: "dbo",
                table: "BiddingOffers",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "UX_BiddingOffers_BiddingRequestId_SupplierId",
                schema: "dbo",
                table: "BiddingOffers",
                columns: new[] { "BiddingRequestId", "SupplierId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOrderItems_BiddingAwardItemId_BiddingAwardId_SupplierId_BiddingOfferId_BiddingRequestItemId",
                schema: "dbo",
                table: "BiddingOrderItems",
                columns: new[] { "BiddingAwardItemId", "BiddingAwardId", "SupplierId", "BiddingOfferId", "BiddingRequestItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_BiddingOrderItems_OrderId_SupplierId_BiddingAwardId",
                schema: "dbo",
                table: "BiddingOrderItems",
                columns: new[] { "OrderId", "SupplierId", "BiddingAwardId" });

            migrationBuilder.CreateIndex(
                name: "UX_BiddingOrderItems_BiddingAwardItemId",
                schema: "dbo",
                table: "BiddingOrderItems",
                column: "BiddingAwardItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_BiddingRequestExtensions_Request_Number",
                schema: "dbo",
                table: "BiddingRequestExtensions",
                columns: new[] { "BiddingRequestId", "ExtensionNumber" },
                unique: true);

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

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_BiddingAwards_BiddingAwardId",
                schema: "dbo",
                table: "Orders",
                column: "BiddingAwardId",
                principalSchema: "dbo",
                principalTable: "BiddingAwards",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_BiddingAwards_BiddingAwardId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropTable(
                name: "BiddingOrderItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingRequestExtensions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingAwardItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingAwards",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingOfferItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingOffers",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingRequestItems",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "BiddingRequests",
                schema: "dbo");

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [dbo].[TR_ReverseBiddingSettingsVersions_Immutable]");

            migrationBuilder.DropTable(
                name: "ReverseBiddingSettingsVersions",
                schema: "dbo");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Orders_Id_SupplierId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Orders_Id_SupplierId_BiddingAwardKey",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "UX_Orders_BiddingAward_Supplier",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_BiddingAwardKey",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_BiddingSource",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "BiddingAwardId",
                schema: "dbo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "BiddingAwardKey",
                schema: "dbo",
                table: "Orders");
        }
    }
}
