using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations;

public sealed partial class AddSupplierOfferMutationOutcomes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SupplierOfferMutationOutcomes", schema: "dbo",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                SupplierId = table.Column<int>(type: "int", nullable: false),
                OperationType = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ResourceScope = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                RequestFingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                HttpStatusCode = table.Column<int>(type: "int", nullable: false),
                ResultPayload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                OfferId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            }, constraints: table =>
            {
                table.PrimaryKey("PK_SupplierOfferMutationOutcomes", x => x.Id);
                table.ForeignKey(name: "FK_SupplierOfferMutationOutcomes_Suppliers_SupplierId", column: x => x.SupplierId,
                    principalTable: "Suppliers", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "UX_SupplierOfferMutationOutcomes_Supplier_Operation_Key",
            schema: "dbo",
            table: "SupplierOfferMutationOutcomes",
            columns: new[] { "SupplierId", "OperationType", "IdempotencyKey" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "SupplierOfferMutationOutcomes", schema: "dbo");
}
