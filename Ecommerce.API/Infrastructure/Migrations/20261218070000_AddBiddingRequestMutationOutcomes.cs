using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations;

public sealed partial class AddBiddingRequestMutationOutcomes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BiddingRequestMutationOutcomes", schema: "dbo",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                BuyerId = table.Column<int>(type: "int", nullable: false),
                OperationType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ResourceScope = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                RequestFingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                HttpStatusCode = table.Column<int>(type: "int", nullable: false),
                ResultPayload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ResourceId = table.Column<long>(type: "bigint", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            }, constraints: table =>
            {
                table.PrimaryKey("PK_BiddingRequestMutationOutcomes", x => x.Id);
                table.ForeignKey(name: "FK_BiddingRequestMutationOutcomes_Buyers_BuyerId", column: x => x.BuyerId,
                    principalTable: "Buyers", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "UX_BiddingRequestMutationOutcomes_Buyer_Operation_Key",
            schema: "dbo",
            table: "BiddingRequestMutationOutcomes",
            columns: new[] { "BuyerId", "OperationType", "IdempotencyKey" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "BiddingRequestMutationOutcomes", schema: "dbo");
}
