using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Settlements",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    OrderAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CommissionAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: false),
                    ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    RejectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    PaidAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", precision: 7, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settlements", x => x.Id);
                    table.CheckConstraint("CK_Settlements_Amounts", "[OrderAmount] >= 0 AND [CommissionAmount] >= 0 AND [NetAmount] >= 0");
                    table.CheckConstraint("CK_Settlements_Commission", "[CommissionAmount] = ROUND([OrderAmount] * 0.05, 2) AND [NetAmount] = [OrderAmount] - [CommissionAmount]");
                    table.CheckConstraint("CK_Settlements_Status", "[Status] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_Settlements_StatusDates", "([Status] = 1 AND [ApprovedAtUtc] IS NULL AND [RejectedAtUtc] IS NULL AND [PaidAtUtc] IS NULL) OR ([Status] = 2 AND [ApprovedAtUtc] IS NOT NULL AND [RejectedAtUtc] IS NULL AND [PaidAtUtc] IS NULL) OR ([Status] = 3 AND [ApprovedAtUtc] IS NOT NULL AND [RejectedAtUtc] IS NULL AND [PaidAtUtc] IS NOT NULL) OR ([Status] = 4 AND [ApprovedAtUtc] IS NULL AND [RejectedAtUtc] IS NOT NULL AND [PaidAtUtc] IS NULL)");
                    table.ForeignKey(
                        name: "FK_Settlements_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Settlements_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Settlements_OrderId",
                schema: "dbo",
                table: "Settlements",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Settlements_SupplierId_Status",
                schema: "dbo",
                table: "Settlements",
                columns: new[] { "SupplierId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Settlements",
                schema: "dbo");
        }
    }
}
