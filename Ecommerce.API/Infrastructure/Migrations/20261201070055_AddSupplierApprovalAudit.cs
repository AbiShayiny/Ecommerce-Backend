using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierApprovalAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplierApprovalAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousStatus = table.Column<int>(type: "int", nullable: false),
                    NewStatus = table.Column<int>(type: "int", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierApprovalAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierApprovalAudits_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierApprovalAudits_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierApprovalAudits_ActorUserId",
                schema: "dbo",
                table: "SupplierApprovalAudits",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierApprovalAudits_SupplierId",
                schema: "dbo",
                table: "SupplierApprovalAudits",
                column: "SupplierId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF @@TRANCOUNT = 0
                    THROW 51000, 'Supplier approval audit rollback requires a transaction.', 1;

                IF EXISTS (SELECT 1 FROM [dbo].[SupplierApprovalAudits] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51001, 'Rollback blocked because supplier approval audit records exist.', 1;

                DROP TABLE [dbo].[SupplierApprovalAudits];
                """);
        }
    }
}
